#nullable enable
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Portable.Html;

/// <summary>Makes a document of WPF out of a page.</summary>
internal sealed class Builder
{
    private readonly Rules _rules = new();
    private readonly Action<string, string?> _follow;
    private readonly Action<string, Image> _show;
    private readonly IReadOnlyDictionary<string, string> _styles;

    /// <summary>The places that a link of the page itself can lead to.</summary>
    public Dictionary<string, TextElement> Places { get; } = new(StringComparer.Ordinal);
    public string Title { get; private set; } = "";

    /// <param name="follow">Somebody has clicked on a link: where it leads, and in which window.</param>
    /// <param name="show">Finds a picture, soon or later.</param>
    /// <param name="styles">The files of styles that the page names.</param>
    public Builder(Action<string, string?> follow, Action<string, Image> show, IReadOnlyDictionary<string, string> styles) => (_follow, _show, _styles) = (follow, show, styles);

    public FlowDocument Build(Node page)
    {
        foreach (var s in page.All.Where(n => n.Name is "style" or "link" && (n["media"] is null or "" || n["media"]!.Contains("screen") || n["media"]!.Contains("all"))))
            _rules.Add(s.Name == "style" ? s.AllText : s["href"] is { } file ? _styles.GetValueOrDefault(file, "") : "");
        Title = page.All.FirstOrDefault(n => n.Name == "title")?.AllText.Trim() ?? "";
        var body = page.All.FirstOrDefault(n => n.Name == "body") ?? page;
        var plain = new Style();
        var html = page.All.FirstOrDefault(n => n.Name == "html") is { } h ? StyleOf(h, plain) : plain;
        var style = StyleOf(body, html.Inner with { Margin = new(8) });
        var document = new FlowDocument
        {
            PagePadding = Sum(style.Margin, style.Padding), ColumnWidth = double.PositiveInfinity, IsOptimalParagraphEnabled = false, IsHyphenationEnabled = false,
            TextAlignment = style.Align, FontFamily = new(style.Font), FontSize = style.Size, Background = new SolidColorBrush(style.Background ?? html.Background ?? Colors.White),
        };
        var flow = new Flow(document.Blocks);
        Children(body, style.Inner, flow);
        flow.End();
        return document;
    }

    private static Thickness Sum(Thickness a, Thickness b) => new(a.Left + b.Left, a.Top + b.Top, a.Right + b.Right, a.Bottom + b.Bottom);

    // ------------------------------------------------------------ where things go

    /// <summary>Blocks one after the other, and the paragraph that is being written. Words that stand beside blocks get a paragraph of their own.</summary>
    private sealed class Flow(BlockCollection blocks)
    {
        private Paragraph? _paragraph;
        private InlineCollection? _inlines;
        private bool _hasSpace = true;
        private readonly List<string> _waiting = [];

        /// <summary>Of the next paragraph.</summary>
        public Thickness Margin { get; set; }

        public void Add(Block block, Dictionary<string, TextElement> places)
        {
            End();
            blocks.Add(block);
            Arrive(block, places);
        }

        public void Add(Inline inline, Style style, Dictionary<string, TextElement> places)
        {
            if (_paragraph == null)
            {
                _paragraph = new() { Margin = Margin, TextAlignment = style.Align };
                if (style.Line is > 0 and var line) _paragraph.LineHeight = line;
                Margin = default;
                _inlines = _paragraph.Inlines;
                blocks.Add(_paragraph);
            }
            _inlines!.Add(inline);
            if (inline is not System.Windows.Documents.Run) _hasSpace = inline is LineBreak;
            Arrive(inline, places);
        }

        /// <summary>A place is where the next thing comes.</summary>
        public void Mark(string name) => _waiting.Add(name);
        private void Arrive(TextElement at, Dictionary<string, TextElement> places)
        {
            foreach (var n in _waiting) places.TryAdd(n, at);
            _waiting.Clear();
        }

        /// <summary>Many spaces are one, and at the beginning of a line there is none.</summary>
        public string Trim(string text)
        {
            var b = new StringBuilder();
            foreach (var c in text)
                if (c is ' ' or '\t' or '\r' or '\n' or '\f')
                {
                    if (!_hasSpace) b.Append(' ');
                    _hasSpace = true;
                }
                else { b.Append(c); _hasSpace = false; }
            return b.ToString();
        }
        public void Kept() => _hasSpace = false;

        /// <summary>Until it is left, everything goes into the link.</summary>
        public InlineCollection? Enter(Span link) { var before = _inlines; _inlines = link.Inlines; return before; }
        public void Leave(InlineCollection? before) { if (_paragraph != null) _inlines = before; }

        public void End()
        {
            if (_paragraph?.Inlines.LastInline is Run { Text: [.. var all, ' '] } last) last.Text = all;
            (_paragraph, _inlines, _hasSpace) = (null, null, true);
        }
    }

    // ------------------------------------------------------------ looks

    private static Style Usual(Node e, Style s) => e.Name switch
    {
        "h1" => Head(s, 2, .67), "h2" => Head(s, 1.5, .83), "h3" => Head(s, 1.17, 1), "h4" => Head(s, 1, 1.33), "h5" => Head(s, .83, 1.67), "h6" => Head(s, .67, 2.33),
        "p" or "dl" => s with { Margin = new(0, s.Size, 0, s.Size) },
        "ul" or "ol" or "menu" or "dir" => s with { Margin = IsInList(e) ? default : new(0, s.Size, 0, s.Size), Padding = new(40, 0, 0, 0) },
        "dd" => s with { Margin = new(40, 0, 0, 0) },
        "blockquote" or "figure" => s with { Margin = new(40, s.Size, 40, s.Size) },
        "pre" or "xmp" or "listing" => s with { Margin = new(0, 13, 0, 13), KeepsSpaces = true, Font = "Courier New", Size = 13 },
        "code" or "kbd" or "samp" or "tt" => s with { Font = "Courier New", Size = s.Size * 13 / 16 },
        "b" or "strong" => s with { Weight = 700 },
        "th" => s with { Weight = 700, Align = TextAlignment.Center },
        "i" or "em" or "cite" or "var" or "dfn" or "address" => s with { IsItalic = true },
        "u" or "ins" => s with { IsUnderlined = true },
        "s" or "strike" or "del" => s with { IsStruck = true },
        "small" => s with { Size = s.Size / 1.2 },
        "big" => s with { Size = s.Size * 1.2 },
        "sub" => s with { Size = s.Size / 1.2, Baseline = BaselineAlignment.Subscript },
        "sup" => s with { Size = s.Size / 1.2, Baseline = BaselineAlignment.Superscript },
        "center" => s with { Align = TextAlignment.Center },
        "mark" => s with { Background = Colors.Yellow },
        "a" when e["href"] != null => s with { Color = Colors.Blue, IsUnderlined = true },
        // Tables begin anew, as pages that have no other way to say it expect.
        "table" => s with { Align = TextAlignment.Left },
        "head" or "script" or "style" or "noscript" or "template" or "object" or "map" or "title" or "link" or "meta" or "datalist" => s with { Display = "none" },
        _ => s,
    };
    private static Style Head(Style s, double times, double space) => s with { Size = s.Size * times, Weight = 700, Margin = new(0, s.Size * times * space, 0, s.Size * times * space) };
    private static bool IsInList(Node e) { for (var n = e.Parent; n != null; n = n.Parent) if (n.Name is "ul" or "ol") return true; return false; }

    private Style StyleOf(Node e, Style parent)
    {
        var s = Usual(e, e.Name == "body" ? parent : parent.Inner);
        // What was said before there were styles.
        if (e["align"] is { } align && e.Name is not ("img" or "table")) s = s with { Align = Style.AlignOf(align) ?? s.Align };
        if (Style.ColorOf(e["bgcolor"]) is { } back) s = s with { Background = back };
        if (e["width"] is { } w) s = s with { Width = w };
        if (e["height"] is { } h) s = s with { Height = h };
        if (e.Name == "font") s = s with { Color = Style.ColorOf(e["color"]) ?? s.Color, Size = e["size"] is { Length: > 0 } size ? Style.OldSize(size) : s.Size, Font = e["face"] ?? s.Font };
        if (e.Name == "body" && Style.ColorOf(e["text"]) is { } text) s = s with { Color = text };
        if (e["hidden"] != null) s = s with { Display = "none" };
        return _rules.For(e, s, parent);
    }

    private static T Dress<T>(T block, Style s) where T : Block
    {
        block.Margin = s.Margin;
        block.Padding = s.Padding;
        if (s.Background is { } b) block.Background = new SolidColorBrush(b);
        if (s.Border != default) (block.BorderThickness, block.BorderBrush) = (s.Border, new SolidColorBrush(s.BorderColor ?? s.Color));
        block.TextAlignment = s.Align;
        return block;
    }

    // ------------------------------------------------------------ what there is

    private static bool IsBlock(Node e, Style s) => s.Display switch
    {
        "block" or "flex" or "grid" or "list-item" or "table" => true,
        "inline" or "inline-block" or "inline-flex" => false,
        _ => e.Name is "address" or "article" or "aside" or "blockquote" or "body" or "center" or "dd" or "details" or "dialog" or "div" or "dl" or "dt" or "fieldset" or "figcaption" or "figure" or "footer" or "form"
            or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "header" or "hr" or "legend" or "li" or "main" or "menu" or "dir" or "nav" or "ol" or "p" or "pre" or "section" or "summary" or "table" or "ul" or "xmp" or "listing" or "caption",
    };

    private void Children(Node e, Style style, Flow flow) { foreach (var c in e.Children) Put(c, style, flow); }

    private void Put(Node e, Style parent, Flow flow)
    {
        if (e.IsText) { Write(e.Text, parent, flow); return; }
        var s = StyleOf(e, parent);
        if (s.Display == "none") return;
        if (e["id"] is { Length: > 0 } id) flow.Mark(id);
        if (e.Name == "a" && e["name"] is { Length: > 0 } name) flow.Mark(name);

        switch (e.Name)
        {
            case "br": flow.Add(new LineBreak(), s, Places); return;
            case "hr":
                var rule = new Border { Height = Math.Max(s.Length(e["size"]) ?? 1, 1), Background = new SolidColorBrush(Style.ColorOf(e["color"]) ?? Colors.Gray) };
                flow.Add(new BlockUIContainer(rule) { Margin = new(0, 8, 0, 8) }, Places);
                return;
            case "img": Picture(e, s, flow); return;
            case "input" or "button" or "select" or "textarea": Control(e, s, flow); return;
            case "iframe" or "video" or "audio" or "canvas" or "svg" or "embed": return;
            case "table": Table(e, s, flow); return;
            case "ul" or "ol" or "menu" or "dir": Items(e, s, flow); return;
            case "a" when e["href"] is { } to: Link(e, to, s, flow); return;
        }

        if (!IsBlock(e, s)) { Children(e, s with { Margin = default, Padding = default, Border = default }, flow); return; }
        flow.End();
        if (s.HasBox || e.Children.Any(c => !c.IsText && IsBlock(c, StyleOf(c, s))))
        {
            if (!s.HasBox && s.Margin == default) { Children(e, s.Inner, flow); flow.End(); return; }
            var section = Dress(new Section(), s);
            flow.Add(section, Places);
            var inner = new Flow(section.Blocks);
            Children(e, s.Inner, inner);
            inner.End();
            return;
        }
        flow.Margin = s.Margin;
        Children(e, s.Inner, flow);
        flow.End();
        flow.Margin = default;
    }

    private void Link(Node e, string to, Style s, Flow flow)
    {
        // The text says itself whether it is underlined.
        var link = new Hyperlink { Foreground = new SolidColorBrush(s.Color), TextDecorations = null, ToolTip = e["title"] is { Length: > 0 } tip ? tip : null };
        link.Click += (_, _) => _follow(to, e["target"]);
        flow.Add(link, s, Places);
        var before = flow.Enter(link);
        if (e.All.Any(n => n.Name is "table" or "ul" or "ol")) Write(e.AllText, s.Inner, flow);
        else foreach (var c in e.Children) Inside(c, s.Inner, flow);
        flow.Leave(before);
        flow.Kept();
    }

    /// <summary>In a link there are no blocks: what would be one is written as if it was none.</summary>
    private void Inside(Node e, Style parent, Flow flow)
    {
        if (e.IsText || e.Name is "img" or "br" or "button") { Put(e, parent, flow); return; }
        var s = StyleOf(e, parent);
        if (s.Display != "none") foreach (var c in e.Children) Inside(c, s.Inner, flow);
    }

    private void Write(string text, Style s, Flow flow)
    {
        if (!s.KeepsCase) text = text.ToUpper(CultureInfo.CurrentCulture);
        if (!s.KeepsSpaces)
        {
            text = flow.Trim(text);
            if (text.Length > 0) flow.Add(Run(text, s), s, Places);
            return;
        }
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) flow.Add(new LineBreak(), s, Places);
            if (lines[i].Length > 0) flow.Add(Run(lines[i].Replace("\t", "        ").Replace(' ', ' '), s), s, Places);
        }
        flow.Kept();
    }

    private static Run Run(string text, Style s)
    {
        var r = new Run(text)
        {
            FontFamily = new(s.Font), FontSize = Math.Max(s.Size, 1), FontWeight = FontWeight.FromOpenTypeWeight(s.Weight), FontStyle = s.IsItalic ? FontStyles.Italic : FontStyles.Normal,
            Foreground = new SolidColorBrush(s.Color), BaselineAlignment = s.Baseline,
        };
        if (s.Background is { } b) r.Background = new SolidColorBrush(b);
        if (s.IsUnderlined || s.IsStruck)
        {
            var lines = new TextDecorationCollection();
            if (s.IsUnderlined) lines.Add(TextDecorations.Underline);
            if (s.IsStruck) lines.Add(TextDecorations.Strikethrough);
            r.TextDecorations = lines;
        }
        return r;
    }

    private void Picture(Node e, Style s, Flow flow)
    {
        var image = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, ToolTip = (e["title"] ?? e["alt"]) is { Length: > 0 } tip ? tip : null, Margin = s.Margin };
        if (s.Length(s.Width) is > 0 and var w) (image.Width, image.StretchDirection) = (w, StretchDirection.Both);
        if (s.Length(s.Height) is > 0 and var h) (image.Height, image.StretchDirection) = (h, StretchDirection.Both);
        if (!double.IsNaN(image.Width) && !double.IsNaN(image.Height)) image.Stretch = Stretch.Fill;
        flow.Add(new InlineUIContainer(image) { BaselineAlignment = s.Baseline }, s, Places);
        if (e["src"] is { Length: > 0 } source) _show(source, image);
    }

    /// <summary>Forms can be seen, but there is nobody who would take them.</summary>
    private void Control(Node e, Style s, Flow flow)
    {
        var text = e["value"] ?? "";
        var options = e.All.Where(o => o.Name == "option").ToList();
        FrameworkElement? control = e.Name switch
        {
            "button" => new Button { Content = e.AllText.Trim() },
            "textarea" => new TextBox { Text = e.AllText, AcceptsReturn = true, MinWidth = 160, MinHeight = 40 },
            "select" => new ComboBox { ItemsSource = options.Select(o => o.AllText.Trim()).ToList(), SelectedIndex = Math.Max(0, options.FindIndex(o => o["selected"] != null)) },
            _ => e["type"]?.ToLowerInvariant() switch
            {
                "hidden" or "image" or "file" => null,
                "button" or "submit" or "reset" => new Button { Content = text },
                "checkbox" => new CheckBox { IsChecked = e["checked"] != null },
                "radio" => new RadioButton { IsChecked = e["checked"] != null },
                _ => new TextBox { Text = text, MinWidth = 120 },
            },
        };
        if (control == null) return;
        if (control is Button b) b.Padding = new(8, 1, 8, 1);
        control.IsEnabled = false;
        if (s.Length(s.Width) is > 0 and var w) control.Width = w;
        flow.Add(new InlineUIContainer(control) { BaselineAlignment = BaselineAlignment.Center }, s, Places);
    }

    private void Items(Node e, Style s, Flow flow)
    {
        var list = new List
        {
            MarkerStyle = (s.ListMarks.Length > 0 ? s.ListMarks : e["type"] ?? "") switch
            {
                "none" => TextMarkerStyle.None, "circle" => TextMarkerStyle.Circle, "square" => TextMarkerStyle.Box, "disc" => TextMarkerStyle.Disc, "decimal" or "1" => TextMarkerStyle.Decimal,
                "lower-alpha" or "lower-latin" or "a" => TextMarkerStyle.LowerLatin, "upper-alpha" or "upper-latin" or "A" => TextMarkerStyle.UpperLatin,
                "lower-roman" or "i" => TextMarkerStyle.LowerRoman, "upper-roman" or "I" => TextMarkerStyle.UpperRoman,
                _ => e.Name == "ol" ? TextMarkerStyle.Decimal : IsInList(e) ? TextMarkerStyle.Circle : TextMarkerStyle.Disc,
            },
            Margin = s.Margin, Padding = s.Padding,
            // The marks look like the text beside them.
            Foreground = new SolidColorBrush(s.Color), FontSize = s.Size, FontFamily = new(s.Font),
        };
        if (int.TryParse(e["start"], out var start) && start > 0) list.StartIndex = start;
        if (s.Background is { } b) list.Background = new SolidColorBrush(b);
        ListItem? last = null;
        foreach (var c in e.Children)
        {
            if (c.IsText && string.IsNullOrWhiteSpace(c.Text)) continue;
            var own = c.IsText ? s.Inner : StyleOf(c, s);
            if (own.Display == "none") continue;
            // Something that is no item goes to the one before it.
            if (c.Name == "li" || last == null) list.ListItems.Add(last = new() { Margin = own.Margin, Padding = own.Padding, TextAlignment = own.Align });
            var inner = new Flow(last.Blocks);
            if (c.Name == "li")
            {
                if (c["id"] is { Length: > 0 } id) Places.TryAdd(id, last);
                Children(c, own.Inner, inner);
            }
            else Put(c, s.Inner, inner);
            inner.End();
        }
        if (list.ListItems.Count > 0) flow.Add(list, Places);
    }

    // ------------------------------------------------------------ tables

    private sealed record Row(Style Style, List<(Node Node, Style Style)> Cells);

    private void Table(Node e, Style s, Flow flow)
    {
        var rows = new List<Row>();
        Find(e, s.Inner);
        if (rows.Count == 0) return;

        void Find(Node n, Style parent)
        {
            foreach (var c in n.Children.Where(c => !c.IsText))
            {
                var style = StyleOf(c, parent);
                if (style.Display == "none") continue;
                if (c.Name == "caption")
                {
                    flow.End();
                    flow.Margin = new(0, 0, 0, 2);
                    Children(c, style.Inner with { Align = TextAlignment.Center }, flow);
                    flow.End();
                }
                else if (c.Name is "thead" or "tbody" or "tfoot" or "form") Find(c, style.Inner with { Background = style.Background });
                else if (c.Name == "tr")
                    rows.Add(new(style.Background == null ? style with { Background = parent.Background } : style,
                        [.. c.Children.Where(x => x.Name is "td" or "th").Select(x => (Node: x, Style: StyleOf(x, style.Inner))).Where(x => x.Style.Display != "none")]));
            }
        }

        var border = s.Length(e["border"]) ?? (e["border"] != null ? 1 : 0);
        var padding = s.Length(e["cellpadding"]) ?? 1;
        var table = Dress(new Table { CellSpacing = s.Length(e["cellspacing"]) ?? 2 }, s);
        if (border > 0 && s.Border == default) (table.BorderThickness, table.BorderBrush) = (new(border), Brushes.Gray);
        // For each column: for how many rows a cell from above still reaches down, how much the text needs, and what the page says. Percents are negative.
        var taken = new List<int>();
        var needs = new List<double>();
        var says = new List<double?>();
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        for (var n = 0; n < rows.Count; n++)
        {
            var row = new TableRow();
            if (rows[n].Style.Background is { } back) row.Background = new SolidColorBrush(back);
            group.Rows.Add(row);
            var column = 0;
            foreach (var (cell, own) in rows[n].Cells)
            {
                while (column < taken.Count && taken[column] > 0) column++;
                var (wide, high) = (Span(cell, "colspan"), Math.Min(Span(cell, "rowspan"), rows.Count - n));
                while (taken.Count < column + wide) { taken.Add(0); needs.Add(0); says.Add(null); }
                var c = new TableCell { Padding = own.Padding == default ? new(padding) : own.Padding, TextAlignment = own.Align, ColumnSpan = wide, RowSpan = high };
                if (own.Background is { } b) c.Background = new SolidColorBrush(b);
                if (own.Border != default) (c.BorderThickness, c.BorderBrush) = (own.Border, new SolidColorBrush(own.BorderColor ?? own.Color));
                else if (border > 0) (c.BorderThickness, c.BorderBrush) = (new(1), Brushes.Gray);
                var inner = new Flow(c.Blocks);
                Children(cell, own.Inner, inner);
                inner.End();
                if (c.Blocks.Count == 0) c.Blocks.Add(new Paragraph { FontSize = 1 });
                row.Cells.Add(c);
                if (cell["id"] is { Length: > 0 } id) Places.TryAdd(id, c);
                if (wide == 1)
                {
                    needs[column] = Math.Max(needs[column], Need(cell, own));
                    if (own.Length(own.Width) is > 0 and var points) says[column] = Math.Max(says[column] ?? 0, points);
                    else if (own.Width is [.. var percent, '%'] && double.TryParse(percent, CultureInfo.InvariantCulture, out var p) && p > 0) says[column] ??= -p;
                }
                for (var i = column; i < column + wide; i++) taken[i] = high;
                column += wide;
            }
            for (var i = 0; i < taken.Count; i++) taken[i] = Math.Max(0, taken[i] - 1);
        }
        // Wide ones are made for a screen of their own: here they share what there is. Small ones are as wide as their text.
        var isWide = says.Sum(n => Math.Max(n ?? 0, 0)) > 480;
        var isSmall = s.Width == null && says.All(n => n == null) && needs.Sum() < 480;
        var shares = needs.Select((need, i) => isSmall || says[i] > 0 && !isWide ? 0 : says[i] is { } said ? said > 0 ? said : -said * 6 : Math.Clamp(need, 16, 600)).ToList();
        // In a document the stars of all columns together are never more than a hundred.
        for (var i = 0; i < needs.Count; i++)
            table.Columns.Add(new() { Width = shares[i] > 0 ? new(shares[i] * 100 / shares.Sum(), GridUnitType.Star) : new(says[i] ?? Math.Max(needs[i], 16)) });
        flow.Add(table, Places);
    }

    private static int Span(Node cell, string name) => int.TryParse(cell[name], out var n) ? Math.Clamp(n, 1, 100) : 1;

    /// <summary>About how wide the text of a cell is when nothing is broken.</summary>
    private static double Need(Node cell, Style s)
    {
        double most = 0, line = 0;
        foreach (var n in cell.All)
        {
            if (n.Name is "br" or "p" or "div" or "tr" or "li") line = 0;
            else if (n.Name == "img") line += s.Length(n["width"]) ?? 32;
            else if (n.IsText && n.Parent!.Name is not ("script" or "style" or "option")) line += n.Text.Trim().Length * Math.Max(s.Size * .55, 8);
            most = Math.Max(most, line);
        }
        return most + 2 * s.Size;
    }
}
