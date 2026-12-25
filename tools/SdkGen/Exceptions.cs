using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace SixSeven.SdkGen;

/// <summary>
/// The constructors of the exceptions all do the same: they find the text, and keep what else they are given in the property that has its
/// name or its type. So they are written from their signatures.
/// </summary>
internal sealed class ExceptionWriter
{
    private readonly Dictionary<string, string> _properties;
    private readonly string _type;
    /// <summary>The properties that a constructor sets.</summary>
    public HashSet<string> Set { get; } = [];

    private ExceptionWriter(string type, Dictionary<string, string> properties) => (_type, _properties) = (type, properties);

    /// <param name="members">The signatures of all members.</param>
    public static ExceptionWriter? For(ApiType type, bool isException, IEnumerable<string> members)
    {
        if (!isException || type.Namespace != "Knx.Ets.Common.Types.Exceptions") return null;
        var w = new ExceptionWriter(type.Name, members.Select(m => Regex.Match(m, @"^public (?:override )?([\w.<>]+) (\w+) \{ get;")).Where(m => m.Success && m.Groups[2].Value != "Message").ToDictionary(m => m.Groups[2].Value, m => m.Groups[1].Value));
        foreach (var m in members) w.Constructor(m);
        return w;
    }

    /// <summary>The whole constructor, or null when this is none.</summary>
    public string? Constructor(string signature)
    {
        if (!Regex.IsMatch(signature, $@"^(public|protected) {_type}\(") || SyntaxFactory.ParseMemberDeclaration(signature + " { }") is not ConstructorDeclarationSyntax c) return null;
        string? resources = null, text = null, arguments = null, inner = null;
        var set = new List<string>();
        foreach (var p in c.ParameterList.Parameters)
        {
            var (type, name) = (p.Type!.ToString(), p.Identifier.Text);
            var own = char.ToUpperInvariant(name[0]) + name[1..];
            if (_properties.ContainsKey(own)) { set.Add($"{own} = {name};"); Set.Add(own); }
            else if (type == "Exception") inner = name;
            else if (type == "Type") resources = name;
            else if (type == "Object[]") arguments = name;
            else if (type == "string" || type.Contains("Expression<")) text ??= name;
            else if (_properties.Where(q => q.Value == type || q.Value == "Enum").Select(q => q.Key).FirstOrDefault() is { } like) { set.Add($"{like} = {name};"); Set.Add(like); text ??= $"{name}.ToString()"; }
            else text ??= $"{name}.ToString()";
        }
        // Where a name of a resource comes without a class it is the text itself.
        var isGetter = c.ParameterList.Parameters.Any(p => p.Type!.ToString().Contains("Expression<"));
        var made = text == null ? "null" : $"ExceptionText.Of({(isGetter ? "" : (resources ?? "null") + ", ")}{text}{(arguments == null ? "" : ", " + arguments)})";
        return $"{signature} : base({made}, {inner ?? "null"}) {{ {string.Join(' ', set)} }}";
    }
}
