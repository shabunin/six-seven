using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace SixSeven.AppCheck;

/// <summary>An assembly that is only read: none of its code is loaded.</summary>
internal sealed class Library : IDisposable
{
    private readonly PEReader _file;
    private readonly Dictionary<string, TypeDefinitionHandle> _types = [];
    private readonly Dictionary<string, string> _forwards = [];

    public MetadataReader Reader { get; }
    /// <summary>What is packed into it, one after the other.</summary>
    public ReadOnlySpan<byte> Resources => _file.PEHeaders.CorHeader is { } c && c.ResourcesDirectory.Size > 0 ? _file.GetSectionData(c.ResourcesDirectory.RelativeVirtualAddress).GetContent().AsSpan() : default;
    /// <exception cref="ForeignCodeException">It was not built here.</exception>
    public BlobReader Body(int address) => IsOurs ? _file.GetMethodBody(address).GetILReader() : throw new ForeignCodeException([this]);
    public string Name { get; }
    public Version Version { get; }
    /// <summary>It was built from this repository. All that is has the same copyright in its metadata, this tool too, and nobody else has that.</summary>
    public bool IsOurs { get; }
    private static readonly string? Ours = typeof(Library).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;

    private Library(PEReader file)
    {
        _file = file;
        Reader = file.GetMetadataReader();
        var a = Reader.GetAssemblyDefinition();
        Name = Reader.GetString(a.Name);
        Version = a.Version;
        IsOurs = Ours is { Length: > 0 } && a.GetCustomAttributes().Any(h => CopyrightOf(Reader.GetCustomAttribute(h)) == Ours);
        foreach (var h in Reader.TypeDefinitions) _types[Names.Of(Reader, h)] = h;
        foreach (var h in Reader.ExportedTypes)
        {
            var name = Names.Of(Reader, h, out var assembly);
            if (assembly != null) _forwards[name] = assembly;
        }
    }

    private string? CopyrightOf(CustomAttribute a)
    {
        if (a.Constructor.Kind != HandleKind.MemberReference || Reader.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent is not { Kind: HandleKind.TypeReference } type
            || Names.Of(Reader, (TypeReferenceHandle)type).Name != typeof(AssemblyCopyrightAttribute).FullName) return null;
        var value = Reader.GetBlobReader(a.Value);
        value.ReadUInt16(); // how each of them begins
        return value.ReadSerializedString();
    }

    /// <summary>Null: the file is not one of .NET.</summary>
    public static Library? Open(byte[] bytes)
    {
        var file = new PEReader(new MemoryStream(bytes));
        try
        {
            if (file.HasMetadata && file.GetMetadataReader().IsAssembly) return new Library(file);
        }
        catch (BadImageFormatException) { }
        file.Dispose();
        return null;
    }

    public bool TryType(string name, out TypeDefinitionHandle type) => _types.TryGetValue(name, out type);
    public string? ForwardOf(string name) => _forwards.GetValueOrDefault(name);
    public void Dispose() => _file.Dispose();
}

/// <summary>Something was to be read that only the code of others can tell. We do not look into that, whatever it is for: see AGENTS.md.</summary>
internal sealed class ForeignCodeException(IReadOnlyList<Library> others) : Exception(
    $"The code of {string.Join(", ", others.Select(l => l.Name))} is not read, for {(others.Count == 1 ? "it was" : "they were")} not built from this repository. Only a folder with a build of the program can be the host.");

internal static class Names
{
    public static string Of(MetadataReader r, TypeDefinitionHandle h)
    {
        var t = r.GetTypeDefinition(h);
        var up = t.GetDeclaringType();
        return up.IsNil ? Join(r.GetString(t.Namespace), r.GetString(t.Name)) : Of(r, up) + "+" + r.GetString(t.Name);
    }

    public static string Of(MetadataReader r, ExportedTypeHandle h, out string? assembly)
    {
        var t = r.GetExportedType(h);
        switch (t.Implementation.Kind)
        {
            case HandleKind.ExportedType:
                return Of(r, (ExportedTypeHandle)t.Implementation, out assembly) + "+" + r.GetString(t.Name);
            case HandleKind.AssemblyReference:
                assembly = r.GetString(r.GetAssemblyReference((AssemblyReferenceHandle)t.Implementation).Name);
                break;
            default:
                assembly = null;
                break;
        }
        return Join(r.GetString(t.Namespace), r.GetString(t.Name));
    }

    /// <summary>The name of a type that is referred to, and the assembly that it is looked for in; null for the own one.</summary>
    public static (string Name, string? Assembly) Of(MetadataReader r, TypeReferenceHandle h, int depth = 0)
    {
        // A bad enclosing type must not stop the scan of the other references.
        if (depth > 64 || h.IsNil || System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(h) > r.TypeReferences.Count)
            return ("<invalid scope>", InvalidScope);
        var t = r.GetTypeReference(h);
        var name = Join(r.GetString(t.Namespace), r.GetString(t.Name));
        switch (t.ResolutionScope.Kind)
        {
            case HandleKind.TypeReference:
                var up = Of(r, (TypeReferenceHandle)t.ResolutionScope, depth + 1);
                return (up.Name + "+" + r.GetString(t.Name), up.Assembly);
            case HandleKind.AssemblyReference:
                return (name, r.GetString(r.GetAssemblyReference((AssemblyReferenceHandle)t.ResolutionScope).Name));
            default:
                return (name, null);
        }
    }

    internal const string InvalidScope = "<invalid scope>";
    private static string Join(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;
}

/// <summary>Writes a signature without the assemblies of its types, since these are not the same in .NET Framework and in .NET.</summary>
internal sealed class Signatures : ISignatureTypeProvider<string, object?>
{
    public static readonly Signatures Writer = new();

    public string GetArrayType(string e, ArrayShape shape) => $"{e}[{new string(',', shape.Rank - 1)}]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "method*";
    public string GetGenericInstantiation(string generic, System.Collections.Immutable.ImmutableArray<string> args) => $"{generic}<{string.Join(",", args)}>";
    public string GetGenericMethodParameter(object? context, int index) => "!!" + index;
    public string GetGenericTypeParameter(object? context, int index) => "!" + index;
    public string GetModifiedType(string modifier, string type, bool required) => type;
    public string GetPinnedType(string e) => e;
    public string GetPointerType(string e) => e + "*";
    public string GetPrimitiveType(PrimitiveTypeCode code) => code.ToString();
    public string GetSZArrayType(string e) => e + "[]";
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte raw) => Names.Of(r, h);
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte raw) => Names.Of(r, h).Name;
    public string GetTypeFromSpecification(MetadataReader r, object? context, TypeSpecificationHandle h, byte raw) => r.GetTypeSpecification(h).DecodeSignature(this, context);

    public static string Of(MethodSignature<string> s) => $"{(s.Header.IsInstance ? "" : "static ")}{s.ReturnType} `{s.GenericParameterCount}({string.Join(", ", s.ParameterTypes)})";
}

/// <summary>All assemblies that an app can find, in the order of their right of way.</summary>
internal sealed class World
{
    private readonly List<Dictionary<string, Library>> _layers = [];

    public void Add(IEnumerable<Library> libraries)
    {
        var d = new Dictionary<string, Library>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in libraries) d.TryAdd(l.Name, l);
        _layers.Add(d);
    }

    public Library? Find(string assembly) => _layers.Select(l => l.GetValueOrDefault(assembly)).FirstOrDefault(l => l != null);

    public (Library Library, TypeDefinitionHandle Type)? FindType(string assembly, string name)
    {
        for (var steps = 0; steps < 10; steps++)
        {
            if (Find(assembly) is not { } l) return null;
            if (l.TryType(name, out var t)) return (l, t);
            if (l.ForwardOf(name) is not { } next) return null;
            assembly = next;
        }
        return null;
    }

    /// <summary>The assembly that .NET looks for a type in, in the end: the name of a package, if it is not there.</summary>
    public string HomeOf(string assembly, string name)
    {
        for (var steps = 0; steps < 10 && Find(assembly)?.ForwardOf(name) is { } next; steps++) assembly = next;
        return assembly;
    }

    /// <summary>Follows a base type or an interface to its definition.</summary>
    private (Library Library, TypeDefinitionHandle Type)? Follow(Library from, EntityHandle h)
    {
        switch (h.Kind)
        {
            case HandleKind.TypeDefinition:
                return (from, (TypeDefinitionHandle)h);
            case HandleKind.TypeReference:
                var (name, assembly) = Names.Of(from.Reader, (TypeReferenceHandle)h);
                return FindType(assembly ?? from.Name, name);
            case HandleKind.TypeSpecification:
                return GenericOf(from, (TypeSpecificationHandle)h) is { IsNil: false } g ? Follow(from, g) : null;
            default:
                return null;
        }
    }

    /// <summary>The generic type that a specification is made of; nil for an array and such.</summary>
    public static EntityHandle GenericOf(Library l, TypeSpecificationHandle h)
    {
        var b = l.Reader.GetBlobReader(l.Reader.GetTypeSpecification(h).Signature);
        if (b.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return default;
        b.ReadSignatureTypeCode(); // class or value type
        return b.ReadTypeHandle();
    }

    public enum Fit { Exact, OtherSignature, Missing, Hidden }

    /// <summary>Looks for a method or a field in a type and in those that it comes from.</summary>
    public (Fit Fit, string? Found, string? Where) FindMember(Library l, TypeDefinitionHandle type, string name, string signature, bool field)
    {
        string? other = null;
        var hidden = false;
        var seen = new HashSet<(Library, TypeDefinitionHandle)>();
        var open = new Queue<(Library Library, TypeDefinitionHandle Type)>([(l, type)]);
        while (open.TryDequeue(out var at))
        {
            if (!seen.Add(at)) continue;
            var r = at.Library.Reader;
            var t = r.GetTypeDefinition(at.Type);
            if (field)
            {
                foreach (var h in t.GetFields())
                {
                    var f = r.GetFieldDefinition(h);
                    if (r.GetString(f.Name) != name) continue;
                    var s = f.DecodeSignature(Signatures.Writer, null);
                    if (s != signature) other ??= s;
                    else if (IsOpen((int)(f.Attributes & FieldAttributes.FieldAccessMask))) return (Fit.Exact, s, Names.Of(r, at.Type));
                    else hidden = true;
                }
            }
            else
            {
                foreach (var h in t.GetMethods())
                {
                    var m = r.GetMethodDefinition(h);
                    if (r.GetString(m.Name) != name) continue;
                    var s = Signatures.Of(m.DecodeSignature(Signatures.Writer, null));
                    if (s != signature) other ??= s;
                    else if (IsOpen((int)(m.Attributes & MethodAttributes.MemberAccessMask))) return (Fit.Exact, s, Names.Of(r, at.Type));
                    else hidden = true;
                }
                if (name == ".ctor") break;
            }
            if (!t.BaseType.IsNil && Follow(at.Library, t.BaseType) is { } up) open.Enqueue(up);
            if ((t.Attributes & TypeAttributes.Interface) != 0)
            {
                foreach (var i in t.GetInterfaceImplementations())
                    if (Follow(at.Library, r.GetInterfaceImplementation(i).Interface) is { } u) open.Enqueue(u);
                if (t.GetInterfaceImplementations().Count == 0 && FindType("System.Runtime", "System.Object") is { } o) open.Enqueue(o);
            }
        }
        return hidden ? (Fit.Hidden, null, null) : other != null ? (Fit.OtherSignature, other, null) : (Fit.Missing, null, null);
    }

    // Public, protected or protected internal: the accesses have the same numbers for methods and for fields.
    private static bool IsOpen(int access) => access is (int)MethodAttributes.Public or (int)MethodAttributes.Family or (int)MethodAttributes.FamORAssem;
}
