using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace SixSeven.SdkGen;

public sealed record Result(string Assembly, int Types, int Members, int Implemented, List<string> Problems);

/// <summary>
/// Writes a partial declaration of every type of the SDK. A member that the other source files of the
/// project declare is left to them; the rest throws, and says which member is missing.
/// </summary>
public static partial class SourceGenerator
{
    private const string Folder = "Generated";

    /// <summary>
    /// The documentation does not say how wide an enum is, but an app that was compiled with one knows: in an attribute a value has as many
    /// bytes as its type, and .NET cannot read the attribute when they are not the same. These two are in the attributes and constants of apps.
    /// </summary>
    private static readonly Dictionary<string, string> Narrow = new() { ["CompletionStatus"] = "byte", ["GroupAddressStyle"] = "byte" };

    public static IEnumerable<Result> Generate(ApiModel api, string sdkFolder)
    {
        var map = XmlMap.Read(Path.Combine(sdkFolder, "xml-map.txt"));
        var bases = api.Types.GroupBy(t => t.Name).ToDictionary(g => g.Key, g => Regex.Match(Clean(g.First().Declaration), @" : (\w+)").Groups[1].Value);
        bool Is(string type, string ancestor)
        {
            for (var t = type; !string.IsNullOrEmpty(t); t = bases.GetValueOrDefault(t)) if (t == ancestor) return true;
            return false;
        }
        var used = new HashSet<(string, string)>();
        foreach (var assembly in api.Types.GroupBy(t => t.Assembly))
        {
            var project = Path.Combine(sdkFolder, assembly.Key);
            Directory.CreateDirectory(project);
            var byHand = HandWritten.Read(project);
            var output = Path.Combine(project, Folder);
            if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
            Directory.CreateDirectory(output);

            var problems = new List<string>();
            int members = 0, implemented = 0;
            var nested = api.Types.Where(t => t.Outer != null).ToLookup(t => t.Outer!);
            foreach (var ns in assembly.Where(t => t.Outer == null).GroupBy(t => t.Namespace))
            {
                var b = new StringBuilder(Header);
                b.Append("namespace ").Append(ns.Key).Append("\n{\n");
                foreach (var u in Usings(api, assembly.Key, ns.Key)) b.Append("    ").Append(u).Append('\n');
                foreach (var type in ns)
                {
                    b.Append('\n');
                    Write(b, type, "    ");
                }
                b.Append("}\n");
                File.WriteAllText(Path.Combine(output, ns.Key + ".g.cs"), b.ToString());
            }
            if (assembly.Key == "Knx.Ets.Sdk")
            {
                var b = new StringBuilder(Header);
                b.Append("namespace Knx.Ets.Sdk;\n\ninternal static partial class XmlNames\n{\n    private static readonly (string Element, global::System.Type Type)[] All =\n    [\n");
                foreach (var (element, name) in map.Elements) b.Append($"        (\"{element}\", typeof(global::{api.Types.Find(t => t.Name == name)?.Id ?? throw new InvalidDataException($"xml-map.txt: there is no type {name}")})),\n");
                b.Append("    ];\n\n    private static readonly (global::System.Type Owner, string Property, string Attribute)[] Renamed =\n    [\n");
                foreach (var (name, property, attribute) in map.Renamed) b.Append($"        (typeof(global::{api.Types.Find(t => t.Name == name)!.Id}), \"{property}\", \"{attribute}\"),\n");
                b.Append("    ];\n\n    private static readonly (global::System.Type Owner, global::System.Type Collection, string Path)[] Places =\n    [\n");
                foreach (var (name, property, path) in map.Places)
                {
                    var owner = api.Types.Find(t => t.Name == name)!;
                    var collection = Regex.Match(owner.Members.Find(m => Regex.IsMatch(m, $@" {property} \{{")) ?? throw new InvalidDataException($"xml-map.txt: {name} has no {property}"), $@"(\w+) {property} \{{").Groups[1].Value;
                    b.Append($"        (typeof(global::{owner.Id}), typeof(global::{api.Types.Find(t => t.Name == collection)!.Id}), \"{path}\"),\n");
                }
                b.Append("    ];\n}\n");
                File.WriteAllText(Path.Combine(output, "XmlNames.g.cs"), b.ToString());
                problems.AddRange(map.All.Where(k => !used.Contains(k)).Select(k => $"xml-map.txt: {k.Type}.{k.Property} is not a member that is left to the generator"));
            }
            yield return new Result(assembly.Key, assembly.Count(), members, implemented, problems);

            void Write(StringBuilder b, ApiType type, string indent)
            {
                var declaration = Clean(type.Declaration);
                if (EnumHead().IsMatch(declaration))
                {
                    b.Append(indent).Append(declaration).Append(Narrow.TryGetValue(type.Name, out var width) ? " : " + width : "").Append('\n').Append(indent).Append("{\n");
                    foreach (var v in type.EnumValues)
                        b.Append(indent).Append("    ").Append(v.Name).Append(v.Value == null ? "" : " = " + v.Value).Append(",\n");
                    b.Append(indent).Append("}\n");
                    return;
                }
                if (declaration.Contains(" delegate "))
                {
                    b.Append(indent).Append(declaration).Append(";\n");
                    return;
                }

                var isInterface = declaration.Contains("interface ");
                var isStruct = declaration.Contains("struct ");
                b.Append(indent).Append(TypeHead().Replace(declaration, "partial $1 ", 1)).Append('\n').Append(indent).Append("{\n");
                var hand = byHand.GetValueOrDefault(type.Id) ?? [];
                var keys = new HashSet<string>();
                var baseHasCtor = false;
                var exception = ExceptionWriter.For(type, Is(type.Name, "Exception"), type.Members.Select(Clean));
                foreach (var signature in type.Members)
                {
                    members++;
                    var text = Clean(signature);
                    // Knx.Ets.Sdk.Project is a namespace for the types of Knx.Ets.Sdk, and a class in it.
                    foreach (var name in new[] { "Project", "Product", "LoadControls", "Usage" })
                        if (IsNamespace(api, type.Namespace + "." + name)) text = Regex.Replace(text, $@"(?<![\w.]){name}(?= \w|\?|>|,)", $"global::{type.Namespace}.{name}.{name}");
                    var member = exception?.Constructor(text) is { } whole ? SyntaxFactory.ParseMemberDeclaration(whole)
                        : exception?.Set.Contains(PropertyName().Match(text).Groups[1].Value) == true ? SyntaxFactory.ParseMemberDeclaration(text.Replace("{ get; }", "{ get; internal init; }"))
                        : Parse(text, type, isInterface, Mapped);
                    if (member == null || member.ContainsDiagnostics)
                    {
                        problems.Add($"{type.Id}: cannot parse: {text}");
                        continue;
                    }
                    var key = HandWritten.Key(member);
                    keys.Add(key);
                    if (member is ConstructorDeclarationSyntax { ParameterList.Parameters.Count: 0 }) baseHasCtor = true;
                    if (hand.Contains(key)) { implemented++; continue; }
                    b.Append(indent).Append("    ").Append(member.NormalizeWhitespace(" ", " ").ToFullString().Trim()).Append('\n');
                }
                // What the type is made of: an attribute, an element, or the place in the tree.
                string? Mapped(string name, string signature)
                {
                    var isCollection = Is(type.Name, "DomCollectionBase");
                    if (name == "GetEnumerator") return isCollection && type.Name != "DomCollectionBase" ? $"Each<{Regex.Match(signature, @"IEnumerator<([\w.:]+)>").Groups[1].Value}>()" : null;
                    if (name == "Item")
                    {
                        if (!isCollection) return null;
                        var m = Regex.Match(signature, @"([\w.:]+) this\[\s*([\w\[\]]+) (\w+)\s*\]");
                        return m.Groups[3].Value == "index" ? $"At<{m.Groups[1].Value}>({m.Groups[3].Value})" : $"Keyed<{m.Groups[1].Value}>(\"{m.Groups[3].Value}\", {m.Groups[3].Value})";
                    }
                    if (signature.Contains(" static ")) return Regex.IsMatch(name, "^Max(imum)?(Name|Number)Length$") ? name.Contains("Name") ? "255" : "20" : null;
                    if (name == "ToString") return Is(type.Name, "DomObject") && signature.EndsWith("()") ? "base.ToString()" : null;
                    if (name == "Delete") return isCollection ? $"Remove({Regex.Match(signature, @"(\w+)\s*\)$").Groups[1].Value})" : null;
                    var value = Regex.Match(signature, $@"([\w.:<>?\[\]]+) {name} \{{").Groups[1].Value;
                    if (map.Body(type, name, value, isCollection, Is(type.Name, "DomObject")) is not { } body) return null;
                    used.Add((type.Name, name));
                    return body.Get + "\n" + body.Set;
                }

                if (!isInterface && !isStruct && !baseHasCtor && !declaration.Contains("static class") && !hand.Contains(type.Name + "()"))
                    b.Append(indent).Append("    internal ").Append(type.Name).Append("() { }\n");
                // Not in the documentation, as it is not public: the enumerator without a type.
                if (!isInterface && keys.Contains("GetEnumerator()") && EnumerableOnly().IsMatch(declaration) && !hand.Contains("IEnumerable.GetEnumerator()"))
                    b.Append(indent).Append("    global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();\n");
                foreach (var inner in nested[type.Id]) Write(b, inner, indent + "    ");
                b.Append(indent).Append("}\n");
            }
        }
    }

    private static MemberDeclarationSyntax? Parse(string signature, ApiType type, bool isInterface, Func<string, string, string?> mapped)
    {
        var missing = $"throw global::Knx.Ets.Common.Types.SdkGap.Missing(\"{type.Name}.{{0}}\")";
        string text;
        if (signature.EndsWith('}')) // a property or an indexer
        {
            var name = signature.Contains(" this[") ? "Item" : PropertyName().Match(signature).Groups[1].Value;
            var body = string.Format(missing, name);
            var own = isInterface ? null : mapped(name, signature)?.Split('\n');
            text = isInterface ? signature : AccessorEnd().Replace(signature, m => $"{m.Groups[1].Value} => {(own == null ? body : m.Groups[1].Value == "get" ? own[0] : own.Length > 1 && own[1].Length > 0 ? own[1] : body)};");
            if (!isInterface && signature.Contains(" abstract ")) text = signature;
        }
        else if (signature.Contains(" event ") || signature.StartsWith("event ")) text = signature + ";";
        else if (!signature.EndsWith(')')) text = signature + ";"; // a field
        else if (isInterface || signature.Contains(" abstract ")) text = signature + ";";
        else if (Constructor(signature, type.Name)) text = signature + " { }";
        else
        {
            var name = MethodName().Match(signature).Groups[1].Value;
            text = signature + " => " + ((name is "GetEnumerator" or "ToString" or "Delete" ? mapped(name, signature) : null) ?? string.Format(missing, name)) + ";";
        }
        return SyntaxFactory.ParseMemberDeclaration(text);
    }

    private static bool Constructor(string signature, string type) =>
        Regex.IsMatch(signature, $@"^(\[.*?\] )?(public|protected) {type}\(");

    // Sandcastle writes Object for object, and loses the names in some tuples.
    private static string Clean(string s)
    {
        s = Blank().Replace(s, " ").Replace("( ", "(").Replace(" )", ")").Replace("[ int", "[int");
        s = UnnamedTupleItem().Replace(s, "$1 Data)>");
        // WPF has an Expression too.
        s = s.Replace(" Expression<", " global::System.Linq.Expressions.Expression<").Replace("(Expression<", "(global::System.Linq.Expressions.Expression<");
        return ObsoleteName().Replace(s, "global::System.$1");
    }

    private static bool IsNamespace(ApiModel api, string name) => api.Types.Exists(t => t.Namespace == name);

    // Each assembly, and the ones it refers to.
    private static bool Sees(string assembly, string other) =>
        assembly == other || assembly.EndsWith(".AddInViews", StringComparison.Ordinal) || assembly == "Knx.Ets.Sdk" && other == "Knx.Ets.Common.Types";

    private static IEnumerable<string> Usings(ApiModel api, string assembly, string here)
    {
        var types = api.Types.Where(t => Sees(assembly, t.Assembly)).ToList();
        foreach (var u in new[]
                 {
                     "System", "System.Collections", "System.Collections.Generic", "System.Collections.ObjectModel", "System.Collections.Specialized", "System.ComponentModel",
                     "System.Drawing", "System.Globalization", "System.IO", "System.Net", "System.Runtime.Serialization", "System.Threading",
                     "System.Threading.Tasks", "System.Windows", "System.Windows.Controls", "System.Windows.Documents", "System.Windows.Markup",
                     "System.Windows.Media", "System.Xml", "Microsoft.Win32",
                 })
            yield return $"using {u};";
        foreach (var ns in types.Select(t => t.Namespace).Distinct().Order(StringComparer.Ordinal)) yield return $"using {ns};";
        // Names that other libraries have too, or that are also the last part of a namespace.
        var known = types.Where(t => t.Outer == null).ToDictionary(t => t.Name, t => t.Id);
        foreach (var name in new[] { "Project", "Product", "LoadControls", "Usage", "Range", "PropertyDescriptor", "PropertyDescriptorCollection", "Binding", "Parameter", "Switch", "Trigger", "HorizontalAlignment", "VerticalAlignment" })
            if (known.TryGetValue(name, out var full) && full != here + "." + name && !IsNamespace(api, here + "." + name)) yield return $"using {name} = global::{full};";
        yield return "using Brush = global::System.Windows.Media.Brush;";
        yield return "using Color = global::System.Drawing.Color;";
        yield return "using FontStyle = global::System.Windows.FontStyle;";
    }

    private const string Header = """
        // <auto-generated>
        // Written by tools/SdkGen from src/Sdk/ets-sdk-api.json. Do not edit: declare a member in another
        // file of the project to implement it, and run the generator again.
        // </auto-generated>
        #nullable disable
        #pragma warning disable CS0067, CS0108, CS0114, CS0169, CS0612, CS0618, CS0649, CS0660, CS0661, CS8632, SYSLIB0051

        """;

    [GeneratedRegex(@"\b(class|interface|struct) ")] private static partial Regex TypeHead();
    [GeneratedRegex(@"\benum \w+")] private static partial Regex EnumHead();
    [GeneratedRegex(@"\b(get|set);")] private static partial Regex AccessorEnd();
    [GeneratedRegex(@"(\w+) \{")] private static partial Regex PropertyName();
    [GeneratedRegex(@"([\w=!<>]+)\(")] private static partial Regex MethodName();
    [GeneratedRegex(@"\bIEnumerable(,|$| )")] private static partial Regex EnumerableOnly();
    [GeneratedRegex(@"\s+")] private static partial Regex Blank();
    [GeneratedRegex(@"(, byte\[\])\s?\)>")] private static partial Regex UnnamedTupleItem();
    [GeneratedRegex(@"\b(ObsoleteAttribute|SerializableAttribute|FlagsAttribute)\b")] private static partial Regex ObsoleteName();
}

/// <summary>The members that the project declares outside of the generated folder.</summary>
public static class HandWritten
{
    public static Dictionary<string, HashSet<string>> Read(string project)
    {
        var found = new Dictionary<string, HashSet<string>>();
        foreach (var file in Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetRelativePath(project, file).StartsWith("Generated")) continue;
            foreach (var type in CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                var name = string.Join('.', type.AncestorsAndSelf().Reverse().Select(n => n switch
                {
                    BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
                    TypeDeclarationSyntax t => t.Identifier.Text,
                    _ => null,
                }).Where(s => s != null));
                if (!found.TryGetValue(name, out var keys)) found[name] = keys = [];
                foreach (var m in type.Members) keys.Add(Key(m));
            }
        }
        return found;
    }

    /// <summary>The name of a member with the types of its parameters, the same for both ways of writing it.</summary>
    public static string Key(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => (m.ExplicitInterfaceSpecifier is { } e ? Last(e.Name.ToString()) + "." : "") + m.Identifier.Text + Parameters(m.ParameterList.Parameters),
        ConstructorDeclarationSyntax c => c.Identifier.Text + Parameters(c.ParameterList.Parameters),
        IndexerDeclarationSyntax i => "this" + Parameters(i.ParameterList.Parameters),
        OperatorDeclarationSyntax o => "operator" + o.OperatorToken.Text + Parameters(o.ParameterList.Parameters),
        ConversionOperatorDeclarationSyntax v => "conversion " + v.Type + Parameters(v.ParameterList.Parameters),
        PropertyDeclarationSyntax p => p.Identifier.Text,
        EventDeclarationSyntax e => e.Identifier.Text,
        EventFieldDeclarationSyntax e => e.Declaration.Variables[0].Identifier.Text,
        FieldDeclarationSyntax f => f.Declaration.Variables[0].Identifier.Text,
        _ => member.Kind().ToString(),
    };

    private static string Parameters(IEnumerable<ParameterSyntax> list) =>
        "(" + string.Join(",", list.Select(p => Last(p.Type!.ToString().Replace("?", "").Replace(" ", "")).ToLowerInvariant())) + ")";

    private static string Last(string name) => name.Contains('<') ? name : name[(name.LastIndexOf('.') + 1)..];
}
