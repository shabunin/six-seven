using System.Buffers;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// XML cannot hold every character. Texts from other programs bring some that it cannot, like the line break inside a cell
/// of a table. One of them would be enough to make a whole project impossible to save.
/// </summary>
public static class XmlText
{
    private static readonly SearchValues<char> Bad = SearchValues.Create([.. Enumerable.Range(0, 32).Select(c => (char)c).Where(c => c is not ('\t' or '\n' or '\r')), '\uFFFE', '\uFFFF']);

    private static bool IsGood(ReadOnlySpan<char> text)
    {
        if (text.ContainsAny(Bad)) return false;
        // Two of these make one character; one alone is none.
        for (var i = text.IndexOfAnyInRange('\uD800', '\uDFFF'); i >= 0 && i < text.Length; i++)
            if (char.IsSurrogate(text[i]) && !(i + 1 < text.Length && char.IsSurrogatePair(text[i], text[++i]))) return false;
        return true;
    }

    /// <summary>The text without what XML cannot hold. The old signs for a new line and a new page become a space.</summary>
    public static string Clean(string text)
    {
        if (IsGood(text)) return text;
        var to = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
            if (i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1])) to.Append(text[i]).Append(text[++i]);
            else if (text[i] is '\v' or '\f') to.Append(' ');
            else if (XmlConvert.IsXmlChar(text[i])) to.Append(text[i]);
        return to.ToString();
    }

    /// <summary>The same document when all of it can be written, or else a copy that can.</summary>
    public static XDocument Clean(XDocument d)
    {
        if (d.Descendants().All(e => e.Attributes().All(a => IsGood(a.Value)) && e.Nodes().OfType<XText>().All(t => IsGood(t.Value)))) return d;
        d = new(d);
        foreach (var e in d.Descendants())
        {
            foreach (var a in e.Attributes()) a.Value = Clean(a.Value);
            foreach (var t in e.Nodes().OfType<XText>()) t.Value = Clean(t.Value);
        }
        return d;
    }
}
