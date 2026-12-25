using Mono.Cecil;
using Mono.Cecil.Cil;

// DrawingPatch <folder with System.Drawing.Common> <SixSeven.Drawing.dll> <folder for the new ones>
//
// System.Drawing of Microsoft is a thin layer over functions of Windows. Each of these functions gets a body that goes to Windows, where
// there is one, and else to the function of the same name in our library. Everything above them stays the work of Microsoft.
// One more call is led elsewhere: whoever draws in a color of the system wants to hear when it changes, and .NET throws where there is no Windows.

var (from, ours, to) = (args[0], args[1], args[2]);
string[] files = ["System.Private.Windows.Core.dll", "System.Private.Windows.GdiPlus.dll", "System.Drawing.Common.dll"];

var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(from);
resolver.AddSearchDirectory(Path.GetDirectoryName(ours)!);
resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location)!);

using var mine = AssemblyDefinition.ReadAssembly(ours, new() { AssemblyResolver = resolver });
var functions = mine.MainModule.GetType("Portable.Drawing.Flat").Methods.Where(m => m.IsPublic && m.IsStatic && !m.IsConstructor).ToDictionary(m => m.Name);
var own = mine.MainModule.GetType("Portable.Drawing.Own");
var (isOn, missing, hear) = (own.Methods.Single(m => m.Name == "get_IsOn"), own.Methods.Single(m => m.Name == "Missing"), own.Methods.Single(m => m.Name == "Hear"));

Directory.CreateDirectory(to);
var (wrong, absent, used, heard) = (new List<string>(), new SortedSet<string>(StringComparer.Ordinal), new HashSet<string>(), 0);
foreach (var file in files)
{
    using var a = AssemblyDefinition.ReadAssembly(Path.Combine(from, file), new() { AssemblyResolver = resolver, InMemory = true });
    foreach (var type in a.MainModule.GetTypes().ToList())
        foreach (var m in type.Methods.Where(m => m.IsPInvokeImpl).ToList()) Change(a.MainModule, m);
    foreach (var i in a.MainModule.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions))
        if (i.Operand is MethodReference { Name: "add_UserPreferenceChanged", DeclaringType.FullName: "Microsoft.Win32.SystemEvents" }) (i.Operand, heard) = (a.MainModule.ImportReference(hear), heard + 1);
    a.Write(Path.Combine(to, file));
}
if (heard == 0) wrong.Add("Nobody wants to hear of the colors of the system any more.");
wrong.AddRange(functions.Keys.Where(f => !used.Contains(f)).Select(f => $"{f} is asked for by nobody."));
foreach (var w in wrong) Console.Error.WriteLine($"DrawingPatch : error : {w}");
File.WriteAllLines(Path.Combine(to, "absent.txt"), absent);
Console.WriteLine($"{used.Count} functions of Windows have a double, {absent.Count} have none.");
return wrong.Count == 0 ? 0 : 1;

void Change(ModuleDefinition module, MethodDefinition m)
{
    var windows = new MethodDefinition("Windows_" + m.Name, MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig | MethodAttributes.PInvokeImpl, m.ReturnType) { ImplAttributes = m.ImplAttributes };
    foreach (var p in m.Parameters) windows.Parameters.Add(new(p.Name, p.Attributes, p.ParameterType));
    windows.PInvokeInfo = new(m.PInvokeInfo.Attributes, m.PInvokeInfo.EntryPoint, m.PInvokeInfo.Module);
    // Where to look for the library: that belongs to the call into it.
    foreach (var c in m.CustomAttributes.Where(c => c.AttributeType.Name == "DefaultDllImportSearchPathsAttribute").ToList()) { m.CustomAttributes.Remove(c); windows.CustomAttributes.Add(c); }
    m.DeclaringType.Methods.Add(windows);

    var name = m.PInvokeInfo.EntryPoint;
    m.PInvokeInfo = null;
    m.Attributes &= ~MethodAttributes.PInvokeImpl;
    m.ImplAttributes = MethodImplAttributes.IL | MethodImplAttributes.Managed;
    var il = (m.Body = new(m) { InitLocals = true }).GetILProcessor();

    var other = il.Create(OpCodes.Nop);
    il.Emit(OpCodes.Call, module.ImportReference(isOn));
    il.Emit(OpCodes.Brtrue, other);
    foreach (var p in m.Parameters) il.Emit(OpCodes.Ldarg, p);
    il.Emit(OpCodes.Call, windows);
    il.Emit(OpCodes.Ret);
    il.Append(other);

    var result = KindOf(m.ReturnType);
    if (!functions.TryGetValue(name, out var mine))
    {
        absent.Add(name);
        il.Emit(OpCodes.Ldstr, name);
        il.Emit(OpCodes.Call, module.ImportReference(missing)); // 6: "not implemented" in the numbers of GDI+
        if (!name.StartsWith("Gdip", StringComparison.Ordinal) || result != "i4") { il.Emit(OpCodes.Pop); Nothing(); }
    }
    else
    {
        used.Add(name);
        var (theirs, here) = (string.Join(", ", m.Parameters.Select(p => KindOf(p.ParameterType))), string.Join(", ", mine.Parameters.Select(p => KindOf(p.ParameterType))));
        if (theirs != here) wrong.Add($"{name} takes ({theirs}) and not ({here}).");
        foreach (var p in m.Parameters)
            // A number in a wrapper of its own comes as that number.
            if (Inner(p.ParameterType) is { } n) { il.Emit(OpCodes.Ldarga, p); il.Emit(OpCodes.Ldobj, module.ImportReference(n)); }
            else il.Emit(OpCodes.Ldarg, p);
        il.Emit(OpCodes.Call, module.ImportReference(mine));
        if (mine.ReturnType.MetadataType == MetadataType.Void) Nothing();
        else if (KindOf(mine.ReturnType) != result) wrong.Add($"{name} gives {result} and not {KindOf(mine.ReturnType)}.");
        else if (Inner(m.ReturnType) is { } n)
        {
            var kept = new VariableDefinition(module.ImportReference(n));
            m.Body.Variables.Add(kept);
            il.Emit(OpCodes.Stloc, kept);
            il.Emit(OpCodes.Ldloca, kept);
            il.Emit(OpCodes.Ldobj, m.ReturnType);
        }
    }
    il.Emit(OpCodes.Ret);

    void Nothing()
    {
        if (result == "void") return;
        var zero = new VariableDefinition(m.ReturnType);
        m.Body.Variables.Add(zero);
        il.Emit(OpCodes.Ldloc, zero);
    }
}

// What lies in a structure that has nothing but one number or address, null for everything else.
TypeReference? Inner(TypeReference t)
{
    if (t is TypeSpecification || t.IsPrimitive || t.Resolve() is not { IsValueType: true, IsEnum: false } d) return null;
    var fields = d.Fields.Where(f => !f.IsStatic).Take(2).ToList();
    return fields.Count != 1 ? null : fields[0].FieldType is PointerType or FunctionPointerType ? t.Module.TypeSystem.IntPtr : fields[0].FieldType.IsPrimitive ? fields[0].FieldType : Inner(fields[0].FieldType);
}

string KindOf(TypeReference t)
{
    if (t is PointerType or FunctionPointerType or ByReferenceType) return "i";
    if (t.IsPrimitive || t.MetadataType == MetadataType.Void)
        return t.MetadataType switch
        {
            MetadataType.IntPtr or MetadataType.UIntPtr => "i",
            MetadataType.Int32 or MetadataType.UInt32 or MetadataType.Boolean => "i4",
            MetadataType.Int16 or MetadataType.UInt16 or MetadataType.Char => "i2",
            MetadataType.Void => "void",
            var other => other.ToString(),
        };
    if (t.Resolve() is { IsEnum: true } e) return KindOf(e.Fields.Single(f => f.Name == "value__").FieldType);
    return Inner(t) is { } n ? KindOf(n) : t.FullName;
}
