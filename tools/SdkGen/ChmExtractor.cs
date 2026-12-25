using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SixSeven.SdkGen;

/// <summary>Reads the reference pages that Sandcastle made for the SDK's help file.</summary>
public static partial class ChmExtractor
{
    public static ApiModel Extract(string htmlFolder)
    {
        var types = new Dictionary<string, ApiType>();
        var members = new List<(string Owner, string Key, string Syntax)>();
        var version = "";

        foreach (var file in Directory.EnumerateFiles(htmlFolder, "*.htm").Order(StringComparer.Ordinal))
        {
            var kind = Path.GetFileName(file)[..2];
            if (kind is not ("T_" or "M_" or "P_" or "E_" or "F_")) continue;

            var html = LanguageText().Replace(Encoding.UTF8.GetString(File.ReadAllBytes(file)), "$1");
            var id = HelpId().Match(html).Groups[1].Value;
            var syntax = Text(Syntax().Match(html).Groups[1].Value);
            if (id.Length < 3 || syntax.Length == 0) throw new InvalidDataException($"{file}: no id or no syntax");

            if (kind != "T_")
            {
                members.Add((Owner(id), id, syntax));
                continue;
            }

            var name = id[2..];
            var ns = Text(Namespace().Match(html).Groups[1].Value);
            var assembly = Text(Assembly().Match(html).Groups[1].Value);
            version = AssemblyVersion().Match(assembly).Groups[1].Value;
            var outer = name[..name.LastIndexOf('.')];
            types[name] = new ApiType(name, assembly.Split(' ')[0], ns, outer == ns ? null : outer, syntax)
            {
                EnumValues = [.. EnumRow().Matches(html).Select(m => new ApiEnumValue(
                    m.Groups[1].Value[(m.Groups[1].Value.LastIndexOf('.') + 1)..],
                    Text(m.Groups[2].Value) is { Length: > 0 } v && long.TryParse(v.Replace(",", ""), out var n) ? n.ToString() : null))],
            };
        }

        foreach (var (owner, _, syntax) in members.OrderBy(m => m.Key, StringComparer.Ordinal))
            types[owner].Members.Add(syntax);
        return new ApiModel(version, [.. types.Values.OrderBy(t => t.Assembly).ThenBy(t => t.Id, StringComparer.Ordinal)]);
    }

    // M:Ns.Type.Name(Params) and M:Ns.Type.#ctor: the type that the member belongs to.
    private static string Owner(string id)
    {
        var name = id[2..].Split('(')[0];
        return name[..name.LastIndexOf('.')];
    }

    private static string Text(string html) =>
        Blank().Replace(WebUtility.HtmlDecode(Tag().Replace(html, "")), " ").Trim();

    // A separator that depends on the language of the page: the one of C# is the first.
    [GeneratedRegex("""<script[^>]*>AddLanguageSpecificTextSet\("[^"]*?\?cs=([^|"]*)[^"]*"\);</script>""")]
    private static partial Regex LanguageText();

    [GeneratedRegex("""name="Microsoft\.Help\.Id" content="([^"]*)""")]
    private static partial Regex HelpId();

    [GeneratedRegex("""<pre[^>]*>(.*?)</pre>""", RegexOptions.Singleline)]
    private static partial Regex Syntax();

    [GeneratedRegex("""<strong>Namespace:</strong>(.*?)<br""", RegexOptions.Singleline)]
    private static partial Regex Namespace();

    [GeneratedRegex("""<strong>Assembly:</strong>(.*?)<(?:div|p|br)""", RegexOptions.Singleline)]
    private static partial Regex Assembly();

    [GeneratedRegex("""Version: (\d+\.\d+\.\d+)""")]
    private static partial Regex AssemblyVersion();

    [GeneratedRegex("""<td target="F:([^"]+)">.*?</td><td>(.*?)</td>""", RegexOptions.Singleline)]
    private static partial Regex EnumRow();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blank();
}
