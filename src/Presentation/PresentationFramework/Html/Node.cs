#nullable enable
using System.Linq;
using System.Net;
using System.Text;

namespace Portable.Html;

/// <summary>An element of a page, or a piece of its text. Made by a reader that takes what people really write: ends that are missing, values without quotes.</summary>
internal sealed class Node
{
    public string Name = "";
    public string Text = "";
    public Node? Parent;
    public readonly List<Node> Children = [];
    private Dictionary<string, string>? _attributes;

    public bool IsText => Name.Length == 0;
    public string? this[string attribute] => _attributes?.GetValueOrDefault(attribute);
    public string[] Classes => this["class"]?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
    public IEnumerable<Node> All => Children.SelectMany(c => c.All.Prepend(c));
    public string AllText => IsText ? Text : string.Concat(Children.Select(c => c.AllText));

    private static readonly HashSet<string> Empty = ["area", "base", "basefont", "bgsound", "br", "col", "embed", "frame", "hr", "img", "input", "keygen", "link", "meta", "param", "source", "track", "wbr"];
    /// <summary>What is no markup inside.</summary>
    private static readonly HashSet<string> Raw = ["script", "style", "textarea", "title", "xmp"];
    private static readonly HashSet<string> Blocks =
        ["address", "article", "aside", "blockquote", "center", "dir", "div", "dl", "fieldset", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "main", "menu", "nav", "ol", "p", "pre", "section", "table", "ul"];

    /// <summary>What a new element ends when nobody has: the element that is open, and where looking for it stops.</summary>
    private static (string[] Ends, string[] Within) EndsOf(string name) => name switch
    {
        "li" => (["li"], ["ul", "ol", "dir", "menu"]),
        "dt" or "dd" => (["dt", "dd"], ["dl"]),
        "tr" => (["tr", "td", "th"], ["table"]),
        "td" or "th" => (["td", "th"], ["tr", "table"]),
        "thead" or "tbody" or "tfoot" => (["thead", "tbody", "tfoot", "tr", "td", "th"], ["table"]),
        "option" => (["option"], ["select"]),
        "body" => (["head"], []),
        _ when Blocks.Contains(name) => (["p"], ["td", "th", "li", "div", "table"]),
        _ => ([], []),
    };

    public static Node Read(string html)
    {
        var root = new Node { Name = "#page" };
        var at = root;
        var i = 0;
        while (i < html.Length)
        {
            if (html[i] != '<' || i + 1 == html.Length || !(char.IsAsciiLetter(html[i + 1]) || html[i + 1] is '/' or '!' or '?'))
            {
                var next = html.IndexOf('<', i + 1);
                if (next < 0) next = html.Length;
                // One that is no markup belongs to the text before it.
                if (at.Children is [.., { IsText: true } last]) last.Text += WebUtility.HtmlDecode(html[i..next]);
                else at.Add(new() { Text = WebUtility.HtmlDecode(html[i..next]) });
                i = next;
                continue;
            }
            if (html.AsSpan(i).StartsWith("<!--")) { i = html.IndexOf("-->", i + 4, StringComparison.Ordinal) is >= 0 and var e ? e + 3 : html.Length; continue; }
            if (html[i + 1] is '!' or '?') { i = html.IndexOf('>', i) is >= 0 and var e ? e + 1 : html.Length; continue; }
            if (html[i + 1] == '/')
            {
                var end = html.IndexOf('>', i);
                if (end < 0) end = html.Length;
                var name = html[(i + 2)..end].Trim().ToLowerInvariant();
                i = Math.Min(end + 1, html.Length);
                // An end without its beginning is nothing, but for this one.
                if (name == "br") at.Add(new() { Name = "br" });
                for (var n = at; n.Parent != null; n = n.Parent)
                {
                    if (n.Name == name)
                    {
                        // Bold that ends in the middle of a paragraph: the paragraph goes on without it.
                        var open = new List<Node>();
                        if (!Blocks.Contains(name)) for (var m = at; m != n; m = m.Parent!) if (m.Name is "p" or "div" or "center") open.Add(m);
                        at = n.Parent;
                        foreach (var m in Enumerable.Reverse(open)) { var next = new Node { Name = m.Name, _attributes = m._attributes }; at.Add(next); at = next; }
                        break;
                    }
                    // A table keeps what is wrong in it to itself.
                    if (n.Name is "td" or "th" && name is not ("tr" or "table" or "tbody" or "thead" or "tfoot")) break;
                }
                continue;
            }
            var element = new Node();
            i = element.ReadTag(html, i + 1, out var isClosed);
            if (element.Name is "html" or "body" && root.All.FirstOrDefault(n => n.Name == element.Name) is { } there)
            {
                foreach (var (k, v) in element._attributes ?? []) (there._attributes ??= []).TryAdd(k, v);
                continue;
            }
            var (ends, within) = EndsOf(element.Name);
            for (var n = at; n.Parent != null && !within.Contains(n.Name); n = n.Parent) if (ends.Contains(n.Name)) at = n.Parent;
            at.Add(element);
            if (Raw.Contains(element.Name) && !isClosed)
            {
                var end = html.IndexOf("</" + element.Name, i, StringComparison.OrdinalIgnoreCase);
                if (end < 0) end = html.Length;
                element.Add(new() { Text = element.Name is "textarea" or "title" ? WebUtility.HtmlDecode(html[i..end]) : html[i..end] });
                i = html.IndexOf('>', end) is >= 0 and var e ? e + 1 : html.Length;
            }
            else if (!isClosed && !Empty.Contains(element.Name)) at = element;
        }
        return root;
    }

    private void Add(Node child) { child.Parent = this; Children.Add(child); }

    private int ReadTag(string html, int i, out bool isClosed)
    {
        var start = i;
        while (i < html.Length && !char.IsWhiteSpace(html[i]) && html[i] is not ('>' or '/')) i++;
        Name = html[start..i].ToLowerInvariant();
        isClosed = false;
        while (i < html.Length && html[i] != '>')
        {
            if (char.IsWhiteSpace(html[i]) || html[i] == '/') { isClosed = html[i] == '/'; i++; continue; }
            isClosed = false;
            start = i;
            while (i < html.Length && !char.IsWhiteSpace(html[i]) && html[i] is not ('>' or '=' or '/')) i++;
            // A character that fits nowhere.
            if (i == start) { i++; continue; }
            var name = html[start..i].ToLowerInvariant();
            while (i < html.Length && char.IsWhiteSpace(html[i])) i++;
            var value = "";
            if (i < html.Length && html[i] == '=')
            {
                do i++; while (i < html.Length && char.IsWhiteSpace(html[i]));
                if (i < html.Length && html[i] is '"' or '\'')
                {
                    var quote = html[i++];
                    var end = html.IndexOf(quote, i);
                    if (end < 0) end = html.Length;
                    value = html[i..end];
                    i = Math.Min(end + 1, html.Length);
                }
                else
                {
                    start = i;
                    while (i < html.Length && !char.IsWhiteSpace(html[i]) && html[i] != '>') i++;
                    value = html[start..i];
                }
            }
            (_attributes ??= []).TryAdd(name, WebUtility.HtmlDecode(value));
        }
        return Math.Min(i + 1, html.Length);
    }

    /// <summary>The letters of a page, whose own words say how it is written when nothing else does.</summary>
    /// <param name="charset">What was said about it from outside.</param>
    /// <param name="otherwise">When neither this nor the page says it, and it is no UTF-8.</param>
    public static string Decode(byte[] page, string? charset = null, string? otherwise = null)
    {
        if (page is [0xEF, 0xBB, 0xBF, ..]) return Encoding.UTF8.GetString(page, 3, page.Length - 3);
        if (page is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(page, 2, page.Length - 2);
        if (page is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(page, 2, page.Length - 2);
        var head = Encoding.Latin1.GetString(page, 0, Math.Min(page.Length, 2048));
        if (charset == null && head.IndexOf("charset", StringComparison.OrdinalIgnoreCase) is >= 0 and var at)
            charset = new string([.. head[(at + 7)..].SkipWhile(c => c is '=' or ' ' or '"' or '\'').TakeWhile(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')]);
        if (charset is { Length: > 0 } && !charset.StartsWith("utf-8", StringComparison.OrdinalIgnoreCase))
            try { return (CodePagesEncodingProvider.Instance.GetEncoding(charset) ?? Encoding.GetEncoding(charset)).GetString(page); }
            catch (ArgumentException) { }
        try { return new UTF8Encoding(false, true).GetString(page); }
        catch (DecoderFallbackException) { return (CodePagesEncodingProvider.Instance.GetEncoding(otherwise ?? "windows-1252") ?? Encoding.Latin1).GetString(page); }
    }
}
