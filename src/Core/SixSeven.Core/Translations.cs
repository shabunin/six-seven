using System.Globalization;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>The texts of the data of a manufacturer in the language of the user, where the file has them.</summary>
public sealed class Translations
{
    private readonly Dictionary<(string, string), string> _texts = [];

    /// <param name="d">A file such as Hardware.xml, Catalog.xml or that of a program.</param>
    public Translations(XDocument d, CultureInfo wanted)
    {
        var all = d.Descendants().Where(e => e.Name.LocalName == "Language" && e.Parent?.Name.LocalName == "Languages")
            .Select(e => (Xml: e, Rank: Rank((string?)e.Attribute("Identifier"), wanted))).Where(l => l.Rank < None).OrderBy(l => l.Rank).ToList();
        if (all.Count == 0) return;
        // A file may have products from several sources, each written in a language of its own.
        var written = d.Descendants().Select(e => (string?)e.Attribute("DefaultLanguage")).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var ranks = written.Count > 1 ? new Dictionary<string, int>() : null;
        if (ranks != null) Note(d.Root!, None);
        var one = Rank(written.FirstOrDefault(), wanted);
        foreach (var (language, rank) in all)
        {
            if (ranks == null && rank >= one) break;
            foreach (var e in language.Descendants())
                if (e.Name.LocalName == "Translation" && (string?)e.Parent!.Attribute("RefId") is { } id && (string?)e.Attribute("AttributeName") is { } name && (string?)e.Attribute("Text") is { Length: > 0 } text
                    && rank < (ranks?.GetValueOrDefault(id, None) ?? one))
                    _texts.TryAdd((id, name), text);
        }

        void Note(XElement e, int around)
        {
            if ((string?)e.Attribute("DefaultLanguage") is { } own) around = Rank(own, wanted);
            if ((string?)e.Attribute("Id") is { } id) ranks[id] = around;
            foreach (var c in e.Elements()) if (c.Name.LocalName != "Languages") Note(c, around);
        }
    }

    private const int None = 4;

    /// <summary>How good a language is for the user: the very same, another one of the same language, English, or none of these.</summary>
    private static int Rank(string? name, CultureInfo wanted) =>
        string.IsNullOrEmpty(name) ? None
        : string.Equals(name, wanted.Name, StringComparison.OrdinalIgnoreCase) ? 0
        : IsSame(name, wanted.Name) ? 1
        : string.Equals(name, "en-US", StringComparison.OrdinalIgnoreCase) ? 2
        : IsSame(name, "en") ? 3 : None;

    /// <summary>Whether two names are of one language, whatever the country.</summary>
    internal static bool IsSame(string a, string b) => string.Equals(a.Split('-')[0], b.Split('-')[0], StringComparison.OrdinalIgnoreCase);

    /// <summary>An attribute of an element, translated where there is a translation.</summary>
    public string? Read(XElement? e, string attribute) =>
        e == null ? null : _texts.Count > 0 && (string?)e.Attribute("Id") is { } id && _texts.TryGetValue((id, attribute), out var t) ? t : (string?)e.Attribute(attribute);
}
