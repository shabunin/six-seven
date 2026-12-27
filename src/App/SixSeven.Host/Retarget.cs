using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using SixSeven.Core;
using ModuleDefinition = Mono.Cecil.ModuleDefinition;
using GenericParameter = Mono.Cecil.GenericParameter;
using MethodImplAttributes = System.Reflection.MethodImplAttributes;
using TypeReference = Mono.Cecil.TypeReference;

namespace SixSeven.Host;

/// <summary>
/// Makes an app call <see cref="Instead"/> where .NET would do something else than .NET Framework, and <see cref="WindowsPaths"/> for names
/// of files where there is no Windows. An assembly of ours that stands in for one of theirs cannot do that: these are methods of types that
/// the app shares with everyone. Only the unpacked copy of an app is changed, never the file that the user has.
/// </summary>
internal static partial class Retarget
{
    private static readonly Dictionary<string, MethodInfo> Methods = typeof(Instead).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Select(m => (Method: m, Of: m.GetCustomAttribute<InsteadOfAttribute>())).Where(m => m.Of != null)
        .ToDictionary(m => NameOf(m.Of!.Type.FullName!, m.Of.IsMade ? ".ctor" : m.Of.Name ?? m.Method.Name, m.Method.GetParameters().Skip(m.Of.OfObject ? 1 : 0).Select(p => p.ParameterType.FullName!)), m => m.Method);

    /// <summary>The methods that take names of files, and which of their parameters do.</summary>
    private static readonly Dictionary<string, int[]> WithPaths = new[]
    {
        typeof(File), typeof(Directory), typeof(Path), typeof(FileInfo), typeof(DirectoryInfo), typeof(FileStream), typeof(StreamReader), typeof(StreamWriter), typeof(FileSystemWatcher), typeof(Uri),
        typeof(ZipFile), typeof(ZipFileExtensions), typeof(System.Net.WebClient), typeof(AssemblyName), typeof(Microsoft.VisualBasic.FileIO.TextFieldParser), typeof(Microsoft.VisualBasic.FileIO.FileSystem),
        typeof(Process), typeof(ProcessStartInfo), typeof(FileVersionInfo), typeof(XmlDocument), typeof(XDocument), typeof(XElement), typeof(XmlReader), typeof(XmlWriter),
        typeof(XmlTextReader), typeof(XmlTextWriter), typeof(System.IO.Packaging.Package), typeof(System.Windows.Xps.Packaging.XpsDocument), typeof(System.Drawing.Image),
        typeof(System.Drawing.Bitmap), typeof(System.Drawing.Icon), typeof(System.Windows.Input.Cursor), typeof(Microsoft.Win32.FileDialog), typeof(System.Windows.Forms.FileDialog),
        typeof(System.Windows.Forms.FolderBrowserDialog), typeof(System.Windows.Forms.Cursor), typeof(System.Windows.Forms.Help),
    }.Where(t => !OperatingSystem.IsWindows() || t.Namespace == "System.IO")
        .SelectMany(t => t.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy).OfType<MethodBase>().Where(m => !m.ContainsGenericParameters).Select(m => (Type: t, Method: m)))
        .Select(m => (Name: NameOf(m.Type.FullName!, m.Method.Name, m.Method.GetParameters().Select(p => p.ParameterType.FullName!)),
            // What a property is set to is always called "value": there its own name tells it.
            At: m.Method.GetParameters().Where(p => p.ParameterType == typeof(string) && Path_().IsMatch(m.Method.Name.StartsWith("set_", StringComparison.Ordinal) ? m.Method.Name : p.Name!)).Select(p => p.Position).ToArray()))
        .Where(m => m.At.Length > 0).DistinctBy(m => m.Name).ToDictionary(m => m.Name, m => m.At);

    [GeneratedRegex("path|file|dir|uri|url|source|dest", RegexOptions.IgnoreCase)] private static partial Regex Path_();

    private static readonly HashSet<string> Names = [.. Methods.Keys.Concat(WithPaths.Keys).Select(k => k[..k.IndexOf('(')])];

    // Reflection writes a nested type with +, Cecil with /.
    private static string NameOf(string type, string method, IEnumerable<string> parameters) => $"{type}::{method}({string.Join(",", parameters)})".Replace('+', '/');

    /// <summary>Stands for what is done here: an app that was unpacked with other rules has to be unpacked again.</summary>
    public static string Rules { get; } = "BeginInvoke 1\nShellFonts 1\nNone left out 1\n" + string.Join('\n', Methods.Keys.Concat(WithPaths.Keys).Order(StringComparer.Ordinal));

    /// <summary>Changes the libraries in a folder that call one of the methods.</summary>
    /// <exception cref="IOException">One of them cannot be read or written now. The folder is of no use then: some in it still call what .NET does not have.</exception>
    public static void All(string folder)
    {
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".dll" or ".exe").ToList())
            try { if (Calls(f)) Change(f); }
            // One that is not made of IL alone stays as it is, or one that ends too early. The next time it would be the same.
            catch (Exception e) when (e is BadImageFormatException or NotSupportedException or AssemblyResolutionException or EndOfStreamException or InvalidOperationException) { Log.Write("Apps", "WARN", $"{Path.GetFileName(f)} was not changed: {e.Message}"); }
    }

    private static bool Calls(string file)
    {
        using var pe = new PEReader(SharedFile.Open(file));
        if (!pe.HasMetadata) return false;
        // Made with C++ and holding machine code: Cecil can neither read all of it nor write it again.
        if ((pe.PEHeaders.CorHeader!.Flags & CorFlags.ILOnly) == 0) { Log.Write("Apps", "INFO", $"{Path.GetFileName(file)} was not changed: it contains native code."); return false; }
        var r = pe.GetMetadataReader();
        // The shell interfaces can be embedded in the caller instead of referenced.
        return r.TypeDefinitions.Select(r.GetTypeDefinition).Any(t => r.StringComparer.Equals(t.Namespace, "Shell32") && r.StringComparer.Equals(t.Name, "Folder"))
            || CallsLater(pe, r) || r.MemberReferences.Select(r.GetMemberReference).Any(m => m.Parent.Kind == HandleKind.TypeReference && r.GetTypeReference((TypeReferenceHandle)m.Parent) is var t
            && Names.Contains($"{r.GetString(t.Namespace)}.{r.GetString(t.Name)}::{r.GetString(m.Name)}"));
    }

    private static void Change(string file)
    {
        using var others = new Others(Path.GetDirectoryName(file)!);
        using var assembly = SharedFile.Try(() => Mono.Cecil.AssemblyDefinition.ReadAssembly(file, new ReaderParameters(ReadingMode.Deferred) { InMemory = true, AssemblyResolver = others }));
        var changed = false;
        foreach (var m in assembly.Modules)
            foreach (var method in m.GetTypes().SelectMany(t => t.Methods).Where(x => x.HasBody))
                changed |= Change(m, method);
        if (!changed) return;
        using var all = new MemoryStream();
        try { assembly.Write(all); }
        // Some libraries load in the runtime but cannot be written back by Cecil.
        // Keep the original file, as for other unsupported assembly formats.
        catch (NullReferenceException e) { throw new NotSupportedException("Cecil could not write the assembly.", e); }
        Replace(file, all.ToArray());
    }

    /// <summary>
    /// Where the types of other libraries are: in those of .NET and of the program, else beside the app. Not the other way round: an app may bring libraries
    /// that only say where the types of .NET have gone, and together with ours these send each other around in a circle. Cecil asks for enums in attributes.
    /// </summary>
    private sealed class Others : DefaultAssemblyResolver
    {
        private static readonly Dictionary<string, string> Shared = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).DistinctBy(Path.GetFileNameWithoutExtension).ToDictionary(f => Path.GetFileNameWithoutExtension(f)!, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Mono.Cecil.AssemblyDefinition> _known = new(StringComparer.OrdinalIgnoreCase);

        public Others(string folder) => AddSearchDirectory(folder);

        public override Mono.Cecil.AssemblyDefinition Resolve(AssemblyNameReference name)
        {
            if (_known.TryGetValue(name.Name, out var known)) return known;
            return _known[name.Name] = Shared.GetValueOrDefault(name.Name) is { } file ? Mono.Cecil.AssemblyDefinition.ReadAssembly(file, new ReaderParameters { AssemblyResolver = this }) : base.Resolve(name);
        }

        protected override void Dispose(bool disposing)
        {
            foreach (var a in _known.Values) a.Dispose();
            base.Dispose(disposing);
        }
    }

    private static bool Change(ModuleDefinition module, Mono.Cecil.MethodDefinition method)
    {
        var (changed, grown) = (false, false);
        foreach (var i in method.Body.Instructions.ToList())
        {
            if (i.OpCode.Code is not (Code.Call or Code.Callvirt or Code.Newobj) || i.Operand is not Mono.Cecil.MethodReference { DeclaringType: { } type } called || called is GenericInstanceMethod) continue;
            var name = NameOf(type.FullName, called.Name, called.Parameters.Select(p => p.ParameterType.FullName));
            // A class that is made out of another calls its constructor too, but then nothing new is made.
            if (Methods.TryGetValue(name, out var other) && (i.OpCode.Code == Code.Newobj) == (called.Name == ".ctor")
                && (other.GetCustomAttribute<InsteadOfAttribute>()!.Library is not { } library || type.Scope.Name == library))
            {
                (i.OpCode, i.Operand) = (OpCodes.Call, module.ImportReference(other));
                changed = true;
            }
            else if (name == "Shell32.Folder::CopyHere(System.Object,System.Object)" && called.HasThis && called.ReturnType.FullName == "System.Void")
            {
                (i.OpCode, i.Operand) = (OpCodes.Call, module.ImportReference(typeof(Instead).GetMethod(nameof(Instead.CopyHere))!));
                changed = true;
            }
            else if (IsLater(called) && i.Previous?.OpCode.OpCodeType != OpCodeType.Prefix)
            {
                if (!grown) method.Body.SimplifyMacros();
                Later(module, method.Body, i, called);
                (changed, grown) = (true, true);
            }
            else if (WithPaths.TryGetValue(name, out var at) && i.Previous?.OpCode.OpCodeType != OpCodeType.Prefix)
            {
                if (!grown) method.Body.SimplifyMacros(); // The code gets longer, and a short jump may not reach any more.
                Translate(module, method.Body, i, called, at);
                (changed, grown) = (true, true);
            }
        }
        if (grown) method.Body.OptimizeMacros();
        return changed;
    }

    /// <summary>Sends some of the arguments of a call through <see cref="WindowsPaths.Here"/>. Those that lie above them are put aside meanwhile.</summary>
    private static void Translate(ModuleDefinition module, Mono.Cecil.Cil.MethodBody body, Instruction call, Mono.Cecil.MethodReference called, int[] at)
    {
        var here = module.ImportReference(typeof(WindowsPaths).GetMethod(nameof(WindowsPaths.Here))!);
        var code = new List<Instruction>();
        var aside = new VariableDefinition[called.Parameters.Count];
        for (var p = called.Parameters.Count - 1; p > at[0]; p--)
        {
            body.Variables.Add(aside[p] = new(called.Parameters[p].ParameterType));
            code.Add(Instruction.Create(OpCodes.Stloc, aside[p]));
        }
        code.Add(Instruction.Create(OpCodes.Call, here));
        for (var p = at[0] + 1; p < called.Parameters.Count; p++)
        {
            code.Add(Instruction.Create(OpCodes.Ldloc, aside[p]));
            if (at.Contains(p)) code.Add(Instruction.Create(OpCodes.Call, here));
        }
        code.Add(Instruction.Create(call.OpCode, called));
        Put(body, call, code);
    }

    private static void Put(Mono.Cecil.Cil.MethodBody body, Instruction call, List<Instruction> code)
    {
        // Jumps that went to the call have to come to the first of these, so that takes its place.
        (call.OpCode, call.Operand) = (code[0].OpCode, code[0].Operand);
        var il = body.GetILProcessor();
        var after = call;
        foreach (var c in code.Skip(1)) { il.InsertAfter(after, c); after = c; }
    }

    // ------------------------------------------------------------ BeginInvoke and EndInvoke of delegates

    private const string Result = "System.IAsyncResult", Callback = "System.AsyncCallback";

    /// <summary>Whether this is the method that every delegate has, and not one of a control or a dispatcher.</summary>
    private static bool IsLater(Mono.Cecil.MethodReference m) =>
        (m.Name == "BeginInvoke" && m.ReturnType.FullName == Result && m.Parameters.Count >= 2 && m.Parameters[^2].ParameterType.FullName == Callback
            || m.Name == "EndInvoke" && m.Parameters.Count >= 1 && m.Parameters[^1].ParameterType.FullName == Result)
        && m.DeclaringType.Resolve()?.BaseType?.FullName == "System.MulticastDelegate";

    /// <summary>Puts the arguments into an array, and lets a method of ours in the stand-in for mscorlib do the rest.</summary>
    private static void Later(ModuleDefinition module, Mono.Cecil.Cil.MethodBody body, Instruction call, Mono.Cecil.MethodReference called)
    {
        var library = module.AssemblyReferences.FirstOrDefault(r => r.Name == "mscorlib");
        if (library == null) module.AssemblyReferences.Add(library = new("mscorlib", new(4, 0, 0, 0)) { PublicKeyToken = [0xb7, 0x7a, 0x5c, 0x56, 0x19, 0x34, 0xe0, 0x89] });
        TypeReference Old(string space, string name) => module.ImportReference(new TypeReference(space, name, module, library));
        var system = module.TypeSystem;
        var objects = new Mono.Cecil.ArrayType(system.Object);
        TypeReference some = Old("System", "Delegate"), result = Old("System", "IAsyncResult"), callback = Old("System", "AsyncCallback"), ours = Old("System.Runtime.Remoting.Messaging", "AsyncResult");
        var given = called.Parameters.Select(p => Known(module, p.ParameterType, called.DeclaringType)).ToList();
        var code = new List<Instruction>();
        var aside = given.Select(t => new VariableDefinition(t)).ToList();
        foreach (var v in aside) body.Variables.Add(v);
        for (var i = aside.Count - 1; i >= 0; i--) code.Add(Instruction.Create(OpCodes.Stloc, aside[i]));
        if (called.Name == "BeginInvoke")
        {
            code.Add(Instruction.Create(OpCodes.Ldc_I4, given.Count - 2));
            code.Add(Instruction.Create(OpCodes.Newarr, system.Object));
            for (var i = 0; i < given.Count - 2; i++)
            {
                code.Add(Instruction.Create(OpCodes.Dup));
                code.Add(Instruction.Create(OpCodes.Ldc_I4, i));
                code.Add(Instruction.Create(OpCodes.Ldloc, aside[i]));
                var plain = given[i] is ByReferenceType { ElementType: var e } ? e : given[i];
                if (plain != given[i]) code.Add(Instruction.Create(OpCodes.Ldobj, plain));
                code.Add(Instruction.Create(OpCodes.Box, plain));
                code.Add(Instruction.Create(OpCodes.Stelem_Ref));
            }
            code.Add(Instruction.Create(OpCodes.Ldloc, aside[^2]));
            code.Add(Instruction.Create(OpCodes.Ldloc, aside[^1]));
            var begin = new Mono.Cecil.MethodReference("Begin", result, ours);
            foreach (var t in new[] { some, objects, callback, system.Object }) begin.Parameters.Add(new(t));
            code.Add(Instruction.Create(OpCodes.Call, begin));
        }
        else
        {
            var changed = new VariableDefinition(objects);
            body.Variables.Add(changed);
            code.Add(Instruction.Create(OpCodes.Ldloc, aside[^1]));
            code.Add(Instruction.Create(OpCodes.Ldloca, changed));
            var end = new Mono.Cecil.MethodReference("End", system.Object, ours);
            foreach (var t in new[] { some, result, new ByReferenceType(objects) }) end.Parameters.Add(new(t));
            code.Add(Instruction.Create(OpCodes.Call, end));
            for (var i = 0; i < given.Count - 1; i++)
            {
                var plain = ((ByReferenceType)given[i]).ElementType;
                code.Add(Instruction.Create(OpCodes.Ldloc, aside[i]));
                code.Add(Instruction.Create(OpCodes.Ldloc, changed));
                code.Add(Instruction.Create(OpCodes.Ldc_I4, i));
                code.Add(Instruction.Create(OpCodes.Ldelem_Ref));
                code.Add(Instruction.Create(OpCodes.Unbox_Any, plain));
                code.Add(Instruction.Create(OpCodes.Stobj, plain));
            }
            code.Add(called.ReturnType.MetadataType == MetadataType.Void ? Instruction.Create(OpCodes.Pop) : Instruction.Create(OpCodes.Unbox_Any, Known(module, called.ReturnType, called.DeclaringType)));
        }
        body.InitLocals = true;
        Put(body, call, code);
    }

    /// <summary>A type of a generic delegate as it is for this one: T of Func&lt;T&gt; is int for Func&lt;int&gt;.</summary>
    private static TypeReference Known(ModuleDefinition module, TypeReference t, TypeReference of) => t switch
    {
        GenericParameter { Type: GenericParameterType.Type } p when of is GenericInstanceType g => g.GenericArguments[p.Position],
        ByReferenceType r => new ByReferenceType(Known(module, r.ElementType, of)),
        Mono.Cecil.ArrayType a => new Mono.Cecil.ArrayType(Known(module, a.ElementType, of), a.Rank),
        GenericInstanceType g => Instance(module, g, of),
        _ => module.ImportReference(t),
    };

    private static GenericInstanceType Instance(ModuleDefinition module, GenericInstanceType g, TypeReference of)
    {
        var made = new GenericInstanceType(module.ImportReference(g.ElementType));
        foreach (var a in g.GenericArguments) made.GenericArguments.Add(Known(module, a, of));
        return made;
    }

    /// <summary>Not into the file at once: what breaks off halfway would leave a piece of it. Nor over it: off Windows a library that is in use already would change under those who use it.</summary>
    private static void Replace(string file, byte[] bytes)
    {
        var made = file + ".new";
        File.WriteAllBytes(made, bytes);
        try { SharedFile.Replace(file, made); }
        catch { File.Delete(made); throw; }
    }

    /// <summary>Whether a method of a delegate in this library, or of one that it knows, is called. The compilers of old gave these methods to every delegate.</summary>
    private static bool CallsLater(PEReader pe, MetadataReader r)
    {
        static bool IsName(MetadataReader r, StringHandle h) => r.StringComparer.Equals(h, "BeginInvoke") || r.StringComparer.Equals(h, "EndInvoke");
        // One of another library, or of a generic delegate.
        if (r.MemberReferences.Select(r.GetMemberReference).Any(m => IsName(r, m.Name) && m.Parent.Kind is HandleKind.TypeReference or HandleKind.TypeSpecification)) return true;
        var own = new HashSet<int>(r.MethodDefinitions.Where(h => r.GetMethodDefinition(h) is var m && (m.ImplAttributes & MethodImplAttributes.Runtime) != 0 && IsName(r, m.Name)).Select(h => System.Reflection.Metadata.Ecma335.MetadataTokens.GetToken(h)));
        if (own.Count == 0) return false;
        foreach (var h in r.MethodDefinitions)
        {
            if (r.GetMethodDefinition(h) is not { RelativeVirtualAddress: > 0 and var at } m || (m.ImplAttributes & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL) continue;
            var code = pe.GetMethodBody(at).GetILBytes()!;
            // The bytes may mean something else here and there. Then the library is looked at for nothing.
            for (var i = 0; i + 4 < code.Length; i++) if (code[i] is 0x28 or 0x6F && own.Contains(BitConverter.ToInt32(code, i + 1))) return true;
        }
        return false;
    }
}
