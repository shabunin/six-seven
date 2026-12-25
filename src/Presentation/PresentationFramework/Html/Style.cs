#nullable enable
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace Portable.Html;

/// <summary>How an element looks. The first part goes on to what is in it, the second does not.</summary>
internal sealed record Style
{
    public string Font { get; init; } = "Times New Roman";
    public double Size { get; init; } = 16;
    public int Weight { get; init; } = 400;
    public bool IsItalic { get; init; }
    public bool IsUnderlined { get; init; }
    public bool IsStruck { get; init; }
    public Color Color { get; init; } = Colors.Black;
    public TextAlignment Align { get; init; }
    public bool KeepsSpaces { get; init; }
    public bool KeepsCase { get; init; } = true;
    public string ListMarks { get; init; } = "";
    public double? Line { get; init; }
    public BaselineAlignment Baseline { get; init; } = BaselineAlignment.Baseline;

    public string Display { get; init; } = "";
    public Color? Background { get; init; }
    public Thickness Margin { get; init; }
    public Thickness Padding { get; init; }
    public Thickness Border { get; init; }
    public Color? BorderColor { get; init; }
    public string? Width { get; init; }
    public string? Height { get; init; }

    public Style Inner => this with { Display = "", Background = null, Margin = default, Padding = default, Border = default, BorderColor = null, Width = null, Height = null };
    public bool HasBox => Background != null || Padding != default || Border != default;

    // ------------------------------------------------------------ measures

    /// <summary>In points of the screen. Null for what depends on something that is not known.</summary>
    public double? Length(string? text, double whole = double.NaN)
    {
        if (text == null || Regex.Match(text.Trim(), @"^([-+]?[0-9]*\.?[0-9]+)\s*([a-z%]*)", RegexOptions.IgnoreCase) is not { Success: true, Groups: var g } || !double.TryParse(g[1].Value, CultureInfo.InvariantCulture, out var n)) return null;
        return g[2].Value.ToLowerInvariant() switch
        {
            "" or "px" => n, "pt" => n * 4 / 3, "pc" => n * 16, "in" => n * 96, "cm" => n * 96 / 2.54, "mm" => n * 96 / 25.4, "em" => n * Size, "rem" => n * 16, "ex" => n * Size / 2,
            "%" when !double.IsNaN(whole) => n * whole / 100, _ => null,
        };
    }

    private static readonly double[] Sizes = [10, 13, 16, 18, 24, 32, 48];
    private double SizeOf(string text) => text.ToLowerInvariant() switch
    {
        "xx-small" => 9, "x-small" => 10, "small" => 13, "medium" => 16, "large" => 18, "x-large" => 24, "xx-large" => 32, "smaller" => Size / 1.2, "larger" => Size * 1.2,
        _ => Length(text, Size) is > 0 and < 1000 and var n ? n : Size,
    };
    /// <summary>1 to 7, or so many more or less than usual.</summary>
    public static double OldSize(string text) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? Sizes[Math.Clamp(text[0] is '+' or '-' ? 3 + n : n, 1, 7) - 1] : 16;

    public static Color? ColorOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (Regex.Match(text, @"^rgba?\(\s*([\d.]+%?)[\s,]+([\d.]+%?)[\s,]+([\d.]+%?)(?:[\s,/]+([\d.]+%?))?\s*\)", RegexOptions.IgnoreCase) is { Success: true } m)
        {
            byte Part(int i, double whole) => (byte)Math.Clamp(Math.Round(m.Groups[i].Value is [.. var p, '%'] ? double.Parse(p, CultureInfo.InvariantCulture) * 2.55 : double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) * whole), 0, 255);
            return Color.FromArgb(m.Groups[4].Success ? Part(4, 255) : (byte)255, Part(1, 1), Part(2, 1), Part(3, 1));
        }
        if (text.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return Colors.Transparent;
        // Old pages leave the mark out.
        if (Regex.IsMatch(text, "^[0-9a-f]{6}$", RegexOptions.IgnoreCase)) text = "#" + text;
        try { return ColorConverter.ConvertFromString(text) as Color?; }
        catch (FormatException) { return null; }
    }

    // ------------------------------------------------------------ what a rule says

    /// <param name="parent">Sizes in percent are parts of this one's.</param>
    public Style With(string property, string value, Style parent)
    {
        value = value.Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim();
        var word = value.ToLowerInvariant();
        switch (property)
        {
            case "color": return ColorOf(value) is { } c ? this with { Color = c } : this;
            case "background-color": return this with { Background = ColorOf(value) is { A: > 0 } b ? b : null };
            case "background": return Split(value).Select(ColorOf).FirstOrDefault(x => x != null) is { A: > 0 } any ? this with { Background = any } : this;
            case "font-size": return this with { Size = parent.SizeOf(value) };
            case "font-family": return this with { Font = FontsOf(value) };
            case "font-weight": return this with { Weight = word switch { "bold" => 700, "normal" => 400, "bolder" => Math.Min(parent.Weight + 300, 900), "lighter" => 300, _ => int.TryParse(word, out var w) && w is >= 1 and <= 999 ? w : Weight } };
            case "font-style": return this with { IsItalic = word is "italic" or "oblique" };
            case "font":
                if (Regex.Match(value, @"^(.*?)([\d.]+(?:px|pt|em|rem|%)|(?:xx?-)?(?:small|large)|medium)(?:/([\w.%]+))?\s+(.+)$", RegexOptions.IgnoreCase) is not { Success: true } f) return this;
                var all = this with { IsItalic = f.Groups[1].Value.Contains("italic"), Weight = f.Groups[1].Value.Contains("bold") ? 700 : 400, Size = parent.SizeOf(f.Groups[2].Value), Font = FontsOf(f.Groups[4].Value) };
                return f.Groups[3].Success ? all.With("line-height", f.Groups[3].Value, parent) : all;
            case "text-decoration" or "text-decoration-line": return this with { IsUnderlined = word.Contains("underline"), IsStruck = word.Contains("line-through") };
            case "text-align": return this with { Align = AlignOf(word) ?? Align };
            case "text-transform": return this with { KeepsCase = word != "uppercase" };
            case "white-space": return this with { KeepsSpaces = word.StartsWith("pre", StringComparison.Ordinal) };
            case "line-height": return this with { Line = double.TryParse(word, CultureInfo.InvariantCulture, out var times) ? times * Size : Length(word, Size) };
            case "vertical-align": return this with { Baseline = word switch { "sub" => BaselineAlignment.Subscript, "super" => BaselineAlignment.Superscript, "top" or "text-top" => BaselineAlignment.Top, "middle" => BaselineAlignment.Center, "bottom" or "text-bottom" => BaselineAlignment.Bottom, _ => BaselineAlignment.Baseline } };
            case "list-style" or "list-style-type": return this with { ListMarks = Split(word).FirstOrDefault() ?? "" };
            case "display": return this with { Display = word };
            case "visibility" when word == "hidden": return this with { Display = "none" };
            case "width": return this with { Width = value };
            case "height": return this with { Height = value };
            case "margin": return this with { Margin = Sides(value, Margin) };
            case "padding": return this with { Padding = Sides(value, Padding) };
            case "border" or "border-top" or "border-bottom" or "border-left" or "border-right": return Edge(property, value);
            case "border-width": return this with { Border = Sides(value, Border) };
            case "border-color": return this with { BorderColor = ColorOf(Split(value).FirstOrDefault()) ?? BorderColor };
            case "border-style": return word is "none" or "hidden" ? this with { Border = default } : Border == default ? this with { Border = new(3) } : this;
            case "margin-top" or "margin-bottom" or "margin-left" or "margin-right": return this with { Margin = Side(Margin, property[7..], Length(word, 0)) };
            case "padding-top" or "padding-bottom" or "padding-left" or "padding-right": return this with { Padding = Side(Padding, property[8..], Length(word, 0)) };
            case "border-top-width" or "border-bottom-width" or "border-left-width" or "border-right-width": return this with { Border = Side(Border, property.Split('-')[1], Length(word, 0)) };
            default: return this;
        }
    }

    public static TextAlignment? AlignOf(string? word) => word?.ToLowerInvariant() switch { "left" or "start" => TextAlignment.Left, "right" or "end" => TextAlignment.Right, "center" or "middle" => TextAlignment.Center, "justify" => TextAlignment.Justify, _ => null };

    private static string[] Split(string value) => Regex.Matches(value, @"[^\s(]+\([^)]*\)|\S+").Select(m => m.Value).ToArray();
    private static string FontsOf(string value) => string.Join(", ", value.Split(',').Select(f => f.Trim(' ', '"', '\'')).Select(f => f.ToLowerInvariant() switch
    {
        "serif" => "Times New Roman", "sans-serif" or "system-ui" => "Arial", "monospace" => "Courier New", "cursive" => "Comic Sans MS", "fantasy" => "Impact", _ => f,
    }).Where(f => f.Length > 0));

    private Thickness Sides(string value, Thickness was)
    {
        // What does not say how much is nothing: a page in the middle has the width of the window here.
        var all = Split(value).Select(v => v.ToLowerInvariant() switch { "thin" => 1, "medium" => 3, "thick" => 5, "auto" => 0, _ => Math.Clamp(Length(v, 0) ?? 0, 0, 2000) }).ToArray();
        return all switch { [var a] => new(a), [var v, var h] => new(h, v, h, v), [var t, var h, var b] => new(h, t, h, b), [var t, var r, var b, var l, ..] => new(l, t, r, b), _ => was };
    }

    private static Thickness Side(Thickness of, string side, double? to)
    {
        // Text does not go over other text here.
        var n = Math.Clamp(to ?? 0, 0, 2000);
        switch (side) { case "top": of.Top = n; break; case "bottom": of.Bottom = n; break; case "left": of.Left = n; break; default: of.Right = n; break; }
        return of;
    }

    private Style Edge(string property, string value)
    {
        var parts = Split(value.ToLowerInvariant());
        var width = parts.Contains("none") || parts.Contains("hidden") ? 0 : parts.Select(p => p switch { "thin" => 1, "medium" => 3, "thick" => 5, _ => char.IsAsciiDigit(p[0]) ? Length(p, 0) : null }).FirstOrDefault(w => w != null) ?? 3;
        return this with { Border = property == "border" ? new(width) : Side(Border, property[7..], width), BorderColor = parts.Select(ColorOf).FirstOrDefault(c => c != null) ?? BorderColor };
    }

    public Style With(string declarations, Style parent)
    {
        var s = this;
        foreach (var d in Regex.Split(declarations, @";(?![^(]*\))"))
            if (d.IndexOf(':') is > 0 and var at) s = s.With(d[..at].Trim().ToLowerInvariant(), d[(at + 1)..], parent);
        return s;
    }
}

/// <summary>The rules of a page. Of the ways to choose elements it knows names, classes, numbers and what they are in.</summary>
internal sealed class Rules
{
    private sealed record Rule((string Name, string? Id, string[] Classes)[] Path, int Weight, int Order, string Declarations);
    private readonly List<Rule> _all = [];

    public void Add(string css)
    {
        css = Regex.Replace(css, @"/\*.*?\*/|<!--|-->", "", RegexOptions.Singleline);
        for (var i = 0; i < css.Length;)
        {
            var open = css.IndexOf('{', i);
            if (open < 0) return;
            var head = css[i..open].Trim();
            // Orders without a block before it.
            if (head.LastIndexOf(';') is >= 0 and var semicolon) head = head[(semicolon + 1)..].Trim();
            var end = open + 1;
            for (var depth = 1; end < css.Length && depth > 0; end++) depth += css[end] == '{' ? 1 : css[end] == '}' ? -1 : 0;
            var body = css[(open + 1)..Math.Max(open + 1, end - 1)];
            i = end;
            if (head.StartsWith('@'))
            {
                if (head.StartsWith("@media", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(head, @"\b(screen|all)\b", RegexOptions.IgnoreCase) && !head.Contains('(')) Add(body);
                continue;
            }
            foreach (var selector in head.Split(',')) if (PathOf(selector) is { } path) _all.Add(new(path, path.Sum(p => (p.Id != null ? 100 : 0) + 10 * p.Classes.Length + (p.Name.Length > 0 ? 1 : 0)), _all.Count, body));
        }
    }

    private static (string Name, string? Id, string[] Classes)[]? PathOf(string selector)
    {
        selector = Regex.Replace(selector.Trim().ToLowerInvariant(), ":(link|visited|root)", "").Replace(">", " ");
        if (selector.Length == 0 || selector.IndexOfAny([':', '[', '+', '~']) >= 0) return null;
        return [.. selector.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => (Regex.Match(p, @"^[\w-]*").Value, Regex.Match(p, @"#([\w-]+)") is { Success: true } id ? id.Groups[1].Value : null, Regex.Matches(p, @"\.([\w-]+)").Select(m => m.Groups[1].Value).ToArray()))];
    }

    public Style For(Node element, Style style, Style parent)
    {
        foreach (var r in _all.Where(r => Fits(r.Path, r.Path.Length - 1, element)).OrderBy(r => r.Weight).ThenBy(r => r.Order)) style = style.With(r.Declarations, parent);
        return element["style"] is { } own ? style.With(own, parent) : style;
    }

    private static bool Fits((string Name, string? Id, string[] Classes)[] path, int i, Node element)
    {
        var p = path[i];
        if (p.Name.Length > 0 && p.Name != element.Name || p.Id != null && !p.Id.Equals(element["id"], StringComparison.OrdinalIgnoreCase) || !p.Classes.All(c => element.Classes.Contains(c, StringComparer.OrdinalIgnoreCase))) return false;
        if (i == 0) return true;
        for (var n = element.Parent; n != null; n = n.Parent) if (Fits(path, i - 1, n)) return true;
        return false;
    }
}
