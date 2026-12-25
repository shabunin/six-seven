using System.Reflection;
using System.Reflection.Metadata;
using System.Text.Json;

namespace SixSeven.AppCheck;

/// <summary>All that was found, as a file for other tools.</summary>
internal sealed class Report
{
    public sealed record Part(string Name, string Version, string Framework, bool IsOwn);
    /// <param name="Own">Whether the maker of the app uses it, and not only a library that came along.</param>
    public sealed record Use(string Assembly, string Type, string Member, string State, bool Own, string Parts, string Home);
    public sealed record Import(string Library, string Function, bool Own, string Part);

    public sealed class App
    {
        public string Name { get; init; } = "";
        public List<Part> Parts { get; } = [];
        public List<string> Native { get; } = [];
        public List<Use> Uses { get; } = [];
        public List<Import> Imports { get; } = [];
        /// <summary>How many names of each state are used.</summary>
        public Dictionary<string, int> Counts { get; } = [];
    }

    public List<App> Apps { get; } = [];
    /// <summary>What is in .NET by its name, but is not what it was in .NET Framework; null if there is nothing to say.</summary>
    public static string? ChangeOf(string type, string member, string signature) => (type, member) switch
    {
        ("System.Runtime.Serialization.Formatters.Binary.BinaryFormatter", _) => "BinaryFormatter throws",
        ("System.AppDomain", "CreateDomain" or "Unload" or "CreateInstanceAndUnwrap") => "there is one AppDomain only",
        ("System.Threading.Thread", "Abort" or "Suspend" or "Resume" or "ResetAbort") => "a thread cannot be stopped",
        ("System.CodeDom.Compiler.CodeDomProvider", "CompileAssemblyFromSource" or "CompileAssemblyFromFile" or "CompileAssemblyFromDom") => "CodeDom does not compile",
        ("System.Diagnostics.Process", "Start") when signature.Contains("(String)") || signature.Contains("(String, String)") => "Process.Start(text) opens programs only, no documents and no links",
        ("System.Diagnostics.ProcessStartInfo", ".ctor") => "UseShellExecute is off unless it is set",
        ("System.Reflection.Assembly", "ReflectionOnlyLoad" or "ReflectionOnlyLoadFrom") => "no loading for reflection only",
        ("System.Reflection.Assembly", "get_CodeBase" or "get_EscapedCodeBase" or "get_GlobalAssemblyCache") => "Assembly.CodeBase",
        ("System.Reflection.Assembly", "GetEntryAssembly") => "another program is the entry",
        ("System.Net.ServicePointManager", _) => "ServicePointManager is not looked at by HttpClient",
        ("System.Text.Encoding", "GetEncoding" or "get_Default") => "code pages must be registered, and the default is UTF-8",
        ("System.Configuration.ApplicationSettingsBase", _) => "settings of an app go to a file of our program",
        ("System.Windows.Interop.WindowInteropHelper" or "System.Windows.Interop.HwndSource", _) => "handle of a window",
        (_, "BeginInvoke" or "EndInvoke") when signature.Contains("IAsyncResult") && (type.StartsWith("System.Func") || type.StartsWith("System.Action") || type.EndsWith("Handler")) => "a delegate has no BeginInvoke",
        _ when type.StartsWith("Microsoft.Win32.Registry") => "the registry is there on Windows only",
        _ when type.StartsWith("System.Runtime.InteropServices.ComTypes") || (type, member) is ("System.Type", "GetTypeFromProgID" or "GetTypeFromCLSID") => "COM is there on Windows only",
        _ when type.StartsWith("System.Security.Cryptography.ProtectedData") => "ProtectedData is there on Windows only",
        _ when type.StartsWith("System.Security.AccessControl") || type.StartsWith("System.Security.Principal.Windows") => "rights of Windows",
        _ => null,
    };

    /// <summary>All public members of the SDK, by namespace and by state.</summary>
    public Dictionary<string, Dictionary<string, List<string>>> Sdk { get; } = [];

    public void Write(string file) => File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));

    public static string FrameworkOf(Library l)
    {
        var r = l.Reader;
        foreach (var h in r.GetAssemblyDefinition().GetCustomAttributes())
        {
            var a = r.GetCustomAttribute(h);
            if (a.Constructor.Kind != HandleKind.MemberReference) continue;
            var c = r.GetMemberReference((MemberReferenceHandle)a.Constructor);
            if (c.Parent.Kind != HandleKind.TypeReference || Names.Of(r, (TypeReferenceHandle)c.Parent).Name != "System.Runtime.Versioning.TargetFrameworkAttribute") continue;
            var b = r.GetBlobReader(a.Value);
            b.ReadUInt16();
            return b.ReadSerializedString() ?? "";
        }
        return "";
    }

    public static IEnumerable<(string Library, string Function)> ImportsOf(Library l)
    {
        var r = l.Reader;
        foreach (var h in r.MethodDefinitions)
        {
            var m = r.GetMethodDefinition(h);
            if ((m.Attributes & MethodAttributes.PinvokeImpl) == 0 || m.GetImport() is var i && i.Module.IsNil) continue;
            yield return (r.GetString(r.GetModuleReference(i.Module).Name).ToLowerInvariant(), i.Name.IsNil ? r.GetString(m.Name) : r.GetString(i.Name));
        }
    }

    /// <summary>Goes through the public members of our own assemblies with the names of the SDK.</summary>
    public void CountSdk(IEnumerable<Library> sdk, Bodies bodies)
    {
        foreach (var l in sdk)
        {
            var r = l.Reader;
            foreach (var h in r.TypeDefinitions)
            {
                var t = r.GetTypeDefinition(h);
                if ((t.Attributes & TypeAttributes.VisibilityMask) is not (TypeAttributes.Public or TypeAttributes.NestedPublic)) continue;
                var type = Names.Of(r, h);
                if (!type.StartsWith("Knx.Ets.")) continue;
                var up = t.BaseType.Kind == HandleKind.TypeReference ? Names.Of(r, (TypeReferenceHandle)t.BaseType).Name : "";
                var ns = r.GetString(t.Namespace) is { Length: > 0 } n ? n : type[..type.LastIndexOf('.')];
                if (up is "System.Enum" or "System.MulticastDelegate") { Add(ns, "Enum", type); continue; }
                var isInterface = (t.Attributes & TypeAttributes.Interface) != 0;
                void Member(string name, string signature, MethodAttributes access)
                {
                    if (!isInterface && (access & MethodAttributes.MemberAccessMask) is not (MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamORAssem)) return;
                    Add(ns, isInterface ? "Interface" : bodies.Of(type, name, signature).ToString(), $"{type}.{name}");
                }
                var inProperties = new HashSet<MethodDefinitionHandle>();
                foreach (var ph in t.GetProperties())
                {
                    var a = r.GetPropertyDefinition(ph).GetAccessors();
                    foreach (var x in new[] { a.Getter, a.Setter }) if (!x.IsNil) inProperties.Add(x);
                    One(a.Getter.IsNil ? a.Setter : a.Getter);
                    if (!a.Getter.IsNil && !a.Setter.IsNil) One(a.Setter);
                }
                foreach (var eh in t.GetEvents())
                {
                    var a = r.GetEventDefinition(eh).GetAccessors();
                    inProperties.Add(a.Adder); inProperties.Add(a.Remover);
                    One(a.Adder);
                }
                foreach (var mh in t.GetMethods()) if (!inProperties.Contains(mh) && r.GetString(r.GetMethodDefinition(mh).Name) is not ".cctor") One(mh);
                void One(MethodDefinitionHandle mh)
                {
                    var m = r.GetMethodDefinition(mh);
                    Member(r.GetString(m.Name), Signatures.Of(m.DecodeSignature(Signatures.Writer, null)), m.Attributes);
                }
            }
        }
    }

    private void Add(string ns, string state, string what)
    {
        if (!Sdk.TryGetValue(ns, out var s)) Sdk[ns] = s = [];
        if (!s.TryGetValue(state, out var l)) s[state] = l = [];
        l.Add(what);
    }
}
