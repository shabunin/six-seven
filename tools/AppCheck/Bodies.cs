using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;

namespace SixSeven.AppCheck;

/// <summary>What there is behind a name of our own assemblies.</summary>
internal enum State
{
    /// <summary>There is code, which says nothing about how well it does its work.</summary>
    Code,
    /// <summary>Throws, and tells the name.</summary>
    Throws,
    /// <summary>A method without a body, or one that always gives the same.</summary>
    Empty,
    /// <summary>A property that keeps what it is given, and that nobody looks at.</summary>
    Kept,
    /// <summary>An event that nobody raises.</summary>
    Silent,
}

/// <summary>Reads the code of our own assemblies, to tell the names that do something from those that are only there. That of others is never read.</summary>
internal sealed class Bodies
{
    private sealed class Body
    {
        public readonly List<(OpCode Op, string? Name)> Steps = [];
        public bool IsTrivial => Steps.TrueForAll(s => s.Op.Name is "nop" or "ret" or "ldarg.0" or "pop" || s.Op.Name!.StartsWith("ldc.") || s.Op.Name is "ldnull" or "conv.r8" or "conv.i8"
            || s is { Op.Name: "ldstr" } || s.Op.Name is "ldsfld" && s.Name is { } n && (n.EndsWith(".Empty") || n.EndsWith(".UnsetValue")));
    }

    private readonly Dictionary<string, Body> _methods = [];            // by "type.method", overloads after each other with #n
    private readonly Dictionary<string, List<string>> _overloads = [];
    private readonly Dictionary<string, HashSet<string>> _users = [];   // who names a field or calls a method
    private readonly Dictionary<string, string> _bases = [];
    private readonly HashSet<string> _strings = [];
    private readonly HashSet<string> _watched = [];                     // dependency properties that come with a method to call when they change
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    /// <exception cref="ForeignCodeException">One of them was not built here, whatever its name says. Then none is read.</exception>
    public Bodies(IReadOnlyList<Library> ours)
    {
        if (ours.Where(l => !l.IsOurs).ToList() is { Count: > 0 } others) throw new ForeignCodeException(others);
        foreach (var l in ours)
        {
            var r = l.Reader;
            foreach (var th in r.TypeDefinitions)
            {
                var type = Names.Of(r, th);
                var t = r.GetTypeDefinition(th);
                if (!t.BaseType.IsNil && NameOf(l, t.BaseType) is { } up) _bases[type] = up;
                foreach (var mh in t.GetMethods())
                {
                    var m = r.GetMethodDefinition(mh);
                    if (m.RelativeVirtualAddress == 0) continue;
                    var key = type + "." + r.GetString(m.Name);
                    if (!_overloads.TryGetValue(key, out var all)) _overloads[key] = all = [];
                    var own = all.Count == 0 ? key : key + "#" + all.Count;
                    all.Add(Signatures.Of(m.DecodeSignature(Signatures.Writer, null)));
                    _methods[own] = Read(l, m.RelativeVirtualAddress, key);
                }
            }
        }
    }

    private Body Read(Library l, int address, string from)
    {
        var body = new Body();
        var il = l.Body(address);
        var watch = false;
        while (il.RemainingBytes > 0)
        {
            short code = il.ReadByte();
            if (code == 0xFE) code = (short)(0xFE00 | il.ReadByte());
            var op = Codes[code];
            string? name = null;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar: il.ReadByte(); break;
                case OperandType.InlineVar: il.ReadInt16(); break;
                case OperandType.InlineI8 or OperandType.InlineR: il.ReadInt64(); break;
                case OperandType.InlineSwitch: for (var n = il.ReadInt32(); n > 0; n--) il.ReadInt32(); break;
                case OperandType.InlineString: _strings.Add(name = l.Reader.GetUserString((UserStringHandle)MetadataTokensOf(il.ReadInt32()))); break;
                case OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineTok:
                    name = NameOf(l, (EntityHandle)MetadataTokensOf(il.ReadInt32()));
                    if (name != null)
                    {
                        if (!_users.TryGetValue(name, out var by)) _users[name] = by = [];
                        // What only writes a field does not look at it.
                        if (op.Name is not ("stfld" or "stsfld")) by.Add(from);
                    }
                    break;
                default: il.ReadInt32(); break;
            }
            if (op.Name == "ldftn") watch = true;
            if (op.Name == "stsfld" && name != null && name.EndsWith("Property", StringComparison.Ordinal)) { if (watch) _watched.Add(name); watch = false; }
            body.Steps.Add((op, name));
        }
        return body;
    }

    private static Handle MetadataTokensOf(int token) => System.Reflection.Metadata.Ecma335.MetadataTokens.Handle(token);

    private static string? NameOf(Library l, EntityHandle h)
    {
        var r = l.Reader;
        switch (h.Kind)
        {
            case HandleKind.TypeDefinition: return Names.Of(r, (TypeDefinitionHandle)h);
            case HandleKind.TypeReference: return Names.Of(r, (TypeReferenceHandle)h).Name;
            case HandleKind.TypeSpecification: return World.GenericOf(l, (TypeSpecificationHandle)h) is { IsNil: false } g ? NameOf(l, g) : null;
            case HandleKind.MethodSpecification: return NameOf(l, r.GetMethodSpecification((MethodSpecificationHandle)h).Method);
            case HandleKind.MethodDefinition: var m = r.GetMethodDefinition((MethodDefinitionHandle)h); return Names.Of(r, m.GetDeclaringType()) + "." + r.GetString(m.Name);
            case HandleKind.FieldDefinition: var f = r.GetFieldDefinition((FieldDefinitionHandle)h); return Names.Of(r, f.GetDeclaringType()) + "." + r.GetString(f.Name);
            case HandleKind.MemberReference: var x = r.GetMemberReference((MemberReferenceHandle)h); return NameOf(l, x.Parent) is { } p ? p + "." + r.GetString(x.Name) : null;
            default: return null;
        }
    }

    private bool IsRelated(string a, string b)
    {
        for (var t = a; t != null; t = _bases.GetValueOrDefault(t)) if (t == b) return true;
        for (var t = b; t != null; t = _bases.GetValueOrDefault(t)) if (t == a) return true;
        return false;
    }

    private static (string Type, string Name) Split(string key)
    {
        var n = key.EndsWith("..ctor") ? key.Length - 6 : key.EndsWith("..cctor") ? key.Length - 7 : key.LastIndexOf('.');
        return (key[..n], key[(n + 1)..]);
    }

    // Who names a member of this type or of one above or below it, other than the ones that make up the member itself.
    private bool IsUsed(string type, string name, Func<string, bool> isOwn) =>
        Family(type).Any(t => _users.TryGetValue(t + "." + name, out var by) && by.Any(u => !(Split(u) is var s && IsRelated(s.Type, type) && isOwn(s.Name))));

    private readonly Dictionary<string, List<string>> _families = [];
    private List<string> Family(string type) => _families.TryGetValue(type, out var f) ? f
        : _families[type] = [.. _bases.Keys.Append(type).Distinct().Where(t => IsRelated(t, type))];

    /// <param name="type">Where the member is declared.</param>
    /// <param name="signature">Null: the first one of the name.</param>
    public State Of(string type, string name, string? signature, bool isInterface = false)
    {
        var key = type + "." + name;
        Body? body = null;
        if (_overloads.TryGetValue(key, out var all))
        {
            var n = signature == null ? 0 : Math.Max(0, all.IndexOf(signature));
            body = _methods[n == 0 ? key : key + "#" + n];
            if (body.Steps.Exists(s => s.Name is "Knx.Ets.Common.Types.SdkGap.Missing")) return State.Throws;
            if (body.Steps.Exists(s => s.Op.Name == "newobj" && s.Name is "System.NotImplementedException..ctor") && body.Steps.Count < 6) return State.Throws;
        }
        if (name.Length > 4 && name[..4] is "get_" or "set_" && PropertyOf(type, name[4..]) is { } kept) return kept;
        if (name.EndsWith("Property", StringComparison.Ordinal) && body == null && PropertyOf(type, name[..^8]) is { } k) return k;
        var what = name.StartsWith("add_", StringComparison.Ordinal) ? name[4..] : name.StartsWith("remove_", StringComparison.Ordinal) ? name[7..]
            : name.EndsWith("Event", StringComparison.Ordinal) && body == null ? name[..^5] : null;
        if (what != null) return IsRaised(type, what) ? State.Code : State.Silent;
        if (body == null || name is ".ctor" or ".cctor") return State.Code;
        if (!body.IsTrivial || name.StartsWith("On", StringComparison.Ordinal)) return State.Code;
        // Those below do it.
        return Family(type).Exists(t => t != type && _methods.GetValueOrDefault(t + "." + name) is { IsTrivial: false }) ? State.Code : State.Empty;
    }

    /// <summary>A property or an event that markup sets, looked for in the type and in those above it.</summary>
    public State OfMarkup(string type, string member)
    {
        for (var t = type; t != null; t = _bases.GetValueOrDefault(t))
        {
            if (_methods.ContainsKey($"{t}.get_{member}")) return Of(t, "get_" + member, null);
            if (_users.ContainsKey($"{t}.{member}Property")) return Of(t, member + "Property", null);
            if (_methods.ContainsKey($"{t}.add_{member}")) return Of(t, "add_" + member, null);
            if (_users.ContainsKey($"{t}.{member}Event")) return Of(t, member + "Event", null);
        }
        return State.Code;
    }

    private State? PropertyOf(string type, string p)
    {
        bool Own(string n) => n == "get_" + p || n == "set_" + p || n == "Get" + p || n == "Set" + p || n is ".cctor" or ".ctor";
        var getter = _methods.GetValueOrDefault(type + ".get_" + p);
        var field = type + "." + p + "Property";
        var isDependency = _users.ContainsKey(field);
        if (isDependency)
        {
            if (_watched.Contains(field) || IsUsed(type, p + "Property", Own) || IsUsed(type, "get_" + p, Own) || IsUsed(type, "Get" + p, Own)) return State.Code;
            // The same property under the name of another owner: TextElement.FontSize is that of TextBlock too.
            return _users.Any(u => u.Key.EndsWith("." + p + "Property", StringComparison.Ordinal) && u.Key != field && IsOwner(field, u.Key) && PropertyOf(Split(u.Key).Type, p) == State.Code) ? State.Code : State.Kept;
        }
        if (getter == null) return null;
        if (getter.Steps.Exists(s => s.Name == $"{type}.<{p}>k__BackingField"))
            return IsUsed(type, $"<{p}>k__BackingField", Own) || IsUsed(type, "get_" + p, Own) ? State.Code : _methods.ContainsKey(type + ".set_" + p) ? State.Kept : State.Code;
        return getter.IsTrivial && getter.Steps.Count > 0 ? State.Empty : null;
    }

    // One field was made from the other with AddOwner.
    private bool IsOwner(string field, string other) => _methods.GetValueOrDefault(Split(field).Type + "..cctor") is { } c
        && c.Steps.FindIndex(s => s.Name == field && s.Op.Name == "stsfld") is var at and > 0 && c.Steps[Math.Max(0, at - 12)..at].Exists(s => s.Name == other);

    private bool IsRaised(string type, string e)
    {
        bool Own(string n) => n == "add_" + e || n == "remove_" + e || n is ".cctor" || n == "Add" + e + "Handler" || n == "Remove" + e + "Handler";
        if (_methods.GetValueOrDefault(type + ".add_" + e) is { } add)
        {
            if (add.Steps.Exists(s => s.Name == type + "." + e)) return IsUsed(type, e, Own);
            if (add.Steps.FindIndex(s => s.Name is { } n && n.EndsWith("." + e + "Event")) is var at and >= 0) { var f = Split(add.Steps[at].Name!); return IsUsed(f.Type, f.Name, Own); }
            return !add.IsTrivial;
        }
        return !_users.ContainsKey(type + "." + e + "Event") || IsUsed(type, e + "Event", Own);
    }
}
