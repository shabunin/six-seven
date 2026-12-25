using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

/// <summary>Paragraphs of all sorts of runs made by chance, the same for the same seed, and the lines that the text formatter makes of them.</summary>
static class TextLines
{
    private sealed class Props(double size, Brush brush, string font = "Segoe UI") : TextRunProperties
    {
        public override Typeface Typeface { get; } = new(font);
        public override double FontRenderingEmSize => size;
        public override double FontHintingEmSize => size;
        public override TextDecorationCollection? TextDecorations => null;
        public override Brush ForegroundBrush => brush;
        public override Brush? BackgroundBrush => null;
        public override CultureInfo CultureInfo { get; } = CultureInfo.GetCultureInfo("en-US");
        public override TextEffectCollection? TextEffects => null;
    }

    private sealed class Paragraph(FlowDirection flow, TextAlignment alignment, TextWrapping wrapping, double height, double indent, TextRunProperties run) : TextParagraphProperties
    {
        public override FlowDirection FlowDirection => flow;
        public override TextAlignment TextAlignment => alignment;
        public override double LineHeight => height;
        public override bool FirstLineInParagraph => true;
        public override TextRunProperties DefaultTextRunProperties => run;
        public override TextWrapping TextWrapping => wrapping;
        public override TextMarkerProperties? TextMarkerProperties => null;
        public override double Indent => indent;
    }

    private sealed class Thing(double width, double height, LineBreakCondition before, LineBreakCondition after, TextRunProperties props) : TextEmbeddedObject
    {
        public override CharacterBufferReference CharacterBufferReference { get; } = new("￼", 0);
        public override int Length => 1;
        public override TextRunProperties Properties => props;
        public override LineBreakCondition BreakBefore => before;
        public override LineBreakCondition BreakAfter => after;
        public override bool HasFixedSize => true;
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) => new(width, height, height * 0.8);
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) => new(0, 0, width, height);
        public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) { }
    }

    private sealed class Turned(TextRunProperties props, FlowDirection flow) : TextModifier
    {
        public override int Length => 1;
        public override TextRunProperties Properties => props;
        public override TextRunProperties ModifyProperties(TextRunProperties properties) => properties;
        public override bool HasDirectionalEmbedding => true;
        public override FlowDirection FlowDirection => flow;
    }

    private sealed class Source(List<(int At, TextRun Run)> runs, List<string> said) : TextSource
    {
        public override TextRun GetTextRun(int at)
        {
            foreach (var (start, run) in runs)
                if (at >= start && at < start + run.Length)
                    return at == start ? run : new TextCharacters(said[start], at - start, run.Length - at + start, run.Properties);
            return new TextEndOfParagraph(1);
        }

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int limit)
        {
            foreach (var (start, run) in runs)
                if (limit > start && limit <= start + run.Length && run is TextCharacters)
                    return new(limit - start, new(CultureInfo.GetCultureInfo("en-US"), new(said[start], 0, limit - start)));
            return new(0, new(CultureInfo.GetCultureInfo("en-US"), CharacterBufferRange.Empty));
        }

        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int at) => at;
    }

    private static readonly string[] Pieces =
    [
        "The quick ", "brown", " fox jumps ", "over", " the lazy dog", ", then ", "it rests under a tree", ". ", " ", "  ", "a", "half-done ", "half-", "wonderful", "\u00A0", "x ", "(one) ",
        "two/three ", "3.14 ", "\"so\" ", "end.", "WWWWWWWW",
    ];
    private static readonly string[] Soft = ["\u00AD", "soft\u00ADly ", "ab\u00ADcd"];

    private static string P(double d) => Math.Round(d, 2).ToString("0.00", CultureInfo.InvariantCulture);
    private static string N(double d) => Math.Round(d, 1).ToString("0.0", CultureInfo.InvariantCulture);

    private const string Signs = "\u0061\u0031\u0020\u00A0\u0009\u002D\u002F\u0022\u0027\u002E\u002C\u003A\u003B\u0021\u003F\u0028\u0029\u005B\u005D\u007B\u007D\u003C\u003E\u0025\u0024\u002B\u005C\u007C\u005F\u002A\u0026\u0040\u0023\u003D\u007E\u0060\u005E\u00AB\u00BB\u00A2\u00A3\u00B0\u00B1\u00B4\u00AD\u00D7\u00A9\u00BD\u00E9\u0301\u0410\u0391\u2010\u2011\u2012\u2013\u2014\u2018\u2019\u201C\u201D\u201A\u2022\u2026\u2030\u2032\u2039\u203A\u203C\u2044\u20AC\u2116\u2190\u2212\u2260\u25A0\u2603\u200B\u200C\u200D\u2009\u2003\u202F\u2060\uFEFF\uFFFC\u05D0\u0660\u0627\u060C\u0E01\u0E40\u0E31\u3001\u3002\u3008\u3009\u300C\u300D\u3000\u3042\u3041\u30A2\u30A1\u30FC\u30FB\u4E00\uAC00\u1100\uFF01\uFF08\uFF09\uFF0C\uFF0E\uFF11\uFF21\uFF05\uFFE5";

    /// <summary>
    /// The same next to things and to what is hidden: "#" stands for a thing with the breaks of the row, "^" for something hidden.
    /// Tells how many places go on the first line.
    /// </summary>
    public static IEnumerable<string> Around()
    {
        var props = new Props(13, Brushes.Black);
        using var formatter = TextFormatter.Create();
        const string signs = "a1-.!()%$|\"\u00A0\u00AD\u2014\u2026\u200B\u3042\u30FC\u0301\u05D0";
        foreach (var wrapping in new[] { TextWrapping.WrapWithOverflow, TextWrapping.Wrap })
        {
            var paragraph = new Paragraph(FlowDirection.LeftToRight, TextAlignment.Left, wrapping, 0, 0, props);
            foreach (var way in new[] { "x#", "#x", "x #", "# x", "x# a", "x^a", "a^x", "x ^a", "a ^x", "x^ a", "a^ x", "x ^ a", "#^x", "x^#", "#^#", "##" })
                for (var c = 0; c < (way.Contains('#') ? 16 : 1); c++)
                {
                    var counts = new List<string>();
                    foreach (var sign in signs)
                    {
                        var runs = new List<(int At, TextRun Run)>();
                        var said = new List<string>();
                        var text = "";
                        void Flush()
                        {
                            if (text == "") return;
                            runs.Add((said.Count, new TextCharacters(text, props)));
                            said.Add(text);
                            for (var i = 1; i < text.Length; i++) said.Add("");
                            text = "";
                        }
                        foreach (var t in way)
                        {
                            if (t is 'x' or 'a' or ' ') { text += t == 'x' ? sign : t; continue; }
                            Flush();
                            runs.Add((said.Count, t == '^' ? new TextHidden(1) : new Thing(10, 10, (LineBreakCondition)(c / 4), (LineBreakCondition)(c % 4), props)));
                            said.Add("");
                        }
                        Flush();
                        try
                        {
                            using var line = formatter.FormatLine(new Source(runs, said), 0, 1, paragraph, null);
                            counts.Add(line.Length.ToString());
                        }
                        catch (Exception e) when (e is not OutOfMemoryException) { counts.Add("?"); }
                    }
                    yield return $"{wrapping} {way.Replace(' ', '_')} {c / 4}{c % 4} {string.Concat(counts)}";
                }
        }
    }

    private const string Samples = "\u0061\u0031\u00A0\u002D\u002F\u0022\u002E\u0021\u0028\u0029\u0025\u0024\u007C\u00B4\u00AD\u0301\u2014\u2026\u30FC\u200B\u200C\u202F\u2060\u05D0\u0660\u0E01\u0E31\u3042\uAC00\u1100";

    /// <summary>Signs that behave alike next to the samples, from one to another.</summary>
    public static IEnumerable<string> Alike()
    {
        var props = new Props(13, Brushes.Black);
        var paragraph = new Paragraph(FlowDirection.LeftToRight, TextAlignment.Left, TextWrapping.WrapWithOverflow, 0, 0, props);
        using var formatter = TextFormatter.Create();
        char May(char a, bool space, char b)
        {
            var text = space ? $"{a} {b}" : $"{a}{b}";
            var source = new Source([(0, new TextCharacters(text, props))], [text]);
            try
            {
                using var line = formatter.FormatLine(source, 0, 1, paragraph, null);
                return line.Length < text.Length ? 'x' : '.';
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return '?'; }
        }
        var (last, from) = ("", 0);
        for (var c = 0x21; c <= 0xFFFE; c++)
        {
            var now = c is >= 0xD800 and < 0xF900 ? "" : string.Concat(Samples.Select(s => May((char)c, false, s))) + " " + string.Concat(Samples.Select(s => May((char)c, true, s)))
                + " " + string.Concat(Samples.Select(s => May(s, false, (char)c))) + " " + string.Concat(Samples.Select(s => May(s, true, (char)c)));
            if (now == last) continue;
            if (last != "") yield return $"{from:X4} {c - 1:X4} {last}";
            (last, from) = (now, c);
        }
        if (last != "") yield return $"{from:X4} FFFE {last}";
    }

    /// <summary>What the text code takes every character for.</summary>
    public static IEnumerable<string> Classes()
    {
        const System.Reflection.BindingFlags Any = (System.Reflection.BindingFlags)(-1) & ~System.Reflection.BindingFlags.DeclaredOnly & ~System.Reflection.BindingFlags.IgnoreCase
            & ~System.Reflection.BindingFlags.InvokeMethod & ~System.Reflection.BindingFlags.CreateInstance & ~System.Reflection.BindingFlags.GetField & ~System.Reflection.BindingFlags.SetField & ~System.Reflection.BindingFlags.GetProperty & ~System.Reflection.BindingFlags.SetProperty;
        var type = typeof(TextFormatter).Assembly.GetType("MS.Internal.Classification")!;
        var classOf = type.GetMethod("GetUnicodeClass", Any)!;
        var attributeOf = type.GetMethod("CharAttributeOf", Any)!;
        var kindOf = typeof(TextFormatter).Assembly.GetType("Portable.Text.LineBreaks")?.GetMethod("Of", Any, [typeof(int)]);
        for (var c = 0; c < 0x20000; c++)
        {
            var a = attributeOf.Invoke(null, [(int)(short)classOf.Invoke(null, [c])!])!;
            yield return $"{c:X4} {string.Join(" ", a.GetType().GetFields(Any).Select(f => $"{f.Name}={f.GetValue(a)}"))}{(kindOf == null ? "" : $" Kind={kindOf.Invoke(null, [c])}")}";
        }
    }

    /// <summary>For every sign: before which others a line may begin, right after it, after a space, over a seam, and over a seam after a space.</summary>
    public static IEnumerable<string> Pairs()
    {
        var props = new Props(13, Brushes.Black);
        var paragraph = new Paragraph(FlowDirection.LeftToRight, TextAlignment.Left, TextWrapping.WrapWithOverflow, 0, 0, props);
        using var formatter = TextFormatter.Create();
        int First(params string[] texts)
        {
            var runs = new List<(int At, TextRun Run)>();
            var said = new List<string>();
            var at = 0;
            foreach (var t in texts)
            {
                while (said.Count < at) said.Add("");
                said.Add(t);
                runs.Add((at, new TextCharacters(t, props)));
                at += t.Length;
            }
            try
            {
                using var line = formatter.FormatLine(new Source(runs, said), 0, 1, paragraph, null);
                return line.Length;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return -1; }
        }
        // "." never, "x" right after the first, "o" after the space too, "!" somewhere else.
        static char Mark(int n, int all) => n == 1 ? 'x' : n == all - 1 ? 'o' : n > all ? '.' : n < 0 ? '?' : '!';
        foreach (var way in new[] { "together", "space", "seam", "space seam", "two spaces" })
            foreach (var a in Signs)
                yield return $"{way} {(int)a:X4} " + string.Concat(Signs.Select(b => way switch
                {
                    "together" => Mark(First($"{a}{b}") is var n && n == 1 ? 1 : n < 0 ? n : 9, 3),
                    "space" => Mark(First($"{a} {b}"), 3),
                    "seam" => Mark(First(a.ToString(), b.ToString()) is var n && n == 1 ? 1 : n < 0 ? n : 9, 3),
                    "space seam" => Mark(First($"{a} ", b.ToString()), 3),
                    _ => Mark(First($"{a}  {b}"), 4),
                }));
    }

    /// <summary>The numbers of the lines of one paragraph.</summary>
    public static IEnumerable<string> Of(int seed)
    {
        var random = new Random(seed);
        var runs = new List<(int At, TextRun Run)>();
        var said = new List<string>();
        var at = 0;
        var what = "";
        void Add(TextRun run, string text, string name)
        {
            while (said.Count < at) said.Add("");
            said.Add(text);
            runs.Add((at, run));
            at += run.Length;
            what += name;
        }

        var sizes = new[] { 13.0, 13.0, 13.0, 18.0, 9.5 };
        var open = 0;
        var (turns, soft) = (seed % 4 == 1, seed % 4 == 2);
        for (var i = random.Next(3, 20); i > 0; i--)
        {
            var props = new Props(sizes[random.Next(sizes.Length)], Brushes.Black);
            switch (random.Next(12))
            {
                case 0: case 1: Add(new TextHidden(random.Next(1, 4)), "", "<h>"); break;
                case 2: Add(new Thing(random.Next(5, 60), random.Next(5, 30), (LineBreakCondition)random.Next(4), (LineBreakCondition)random.Next(4), props), "", "<o>"); break;
                case 3 when turns: Add(new Turned(props, random.Next(3) == 0 ? FlowDirection.LeftToRight : FlowDirection.RightToLeft), "", "<t>"); open++; break;
                case 4 when open > 0: Add(new TextEndOfSegment(1), "", "</t>"); open--; break;
                case 5 when random.Next(4) == 0: Add(new TextEndOfLine(1), "", "<br>"); break;
                default:
                    var text = string.Concat(Enumerable.Range(0, random.Next(1, 4)).Select(_ => soft && random.Next(4) == 0 ? Soft[random.Next(Soft.Length)] : Pieces[random.Next(Pieces.Length)]));
                    Add(new TextCharacters(text, props), text, $"[{text.Replace("\u00AD", "~").Replace("\u00A0", "_")}]{props.FontRenderingEmSize}");
                    break;
            }
        }
        while (open-- > 0) Add(new TextEndOfSegment(1), "", "</t>");
        var paragraph = new Paragraph(seed % 4 == 3 ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, (TextAlignment)random.Next(4),
            random.Next(5) switch { 0 => TextWrapping.WrapWithOverflow, 1 when random.Next(3) == 0 => TextWrapping.NoWrap, _ => TextWrapping.Wrap },
            random.Next(4) == 0 ? 20 : 0, random.Next(5) == 0 ? 15 : 0, new Props(13, Brushes.Black));
        var width = random.Next(20, 260) + random.Next(4) * 0.25;
        return Numbers($"{what} {paragraph.FlowDirection} {paragraph.TextAlignment} {paragraph.TextWrapping} {N(width)}", new(runs, said), at, paragraph, width);
    }

    /// <summary>
    /// The same for a paragraph that is written down: the width, then "l", "r", "c", "j" for the alignment, "R" for right to left,
    /// "o" for words that may stick out, "n" for no wrapping; then the runs: [text], [text]18 of another size, &lt;h&gt; hidden,
    /// &lt;o20,10&gt; a thing with its size and two digits for the breaks before and after it, &lt;t&gt; and &lt;T&gt; turned left and right, &lt;/t&gt;, &lt;br&gt;.
    /// </summary>
    public static IEnumerable<string> Of(string written)
    {
        var runs = new List<(int At, TextRun Run)>();
        var said = new List<string>();
        var at = 0;
        void Add(TextRun run, string text = "")
        {
            while (said.Count < at) said.Add("");
            said.Add(text);
            runs.Add((at, run));
            at += run.Length;
        }
        var head = written.Split(' ', 3);
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(head[2], @"\[(?<text>[^\]]*)\](?<size>\d*)|<(?<name>/?\w+)(,(?<height>\d+))?(,(?<breaks>\d\d))?>"))
        {
            var props = new Props(m.Groups["size"].Value is { Length: > 0 } size ? int.Parse(size) : 13, Brushes.Black);
            var name = m.Groups["name"].Value;
            var breaks = m.Groups["breaks"].Value is { Length: > 0 } b ? b : "00";
            if (name == "") Add(new TextCharacters(m.Groups["text"].Value.Replace("~", "\u00AD").Replace("_", "\u00A0"), props), m.Groups["text"].Value.Replace("~", "\u00AD").Replace("_", "\u00A0"));
            else if (name == "h") Add(new TextHidden(1));
            else if (name == "t") Add(new Turned(props, FlowDirection.RightToLeft));
            else if (name == "T") Add(new Turned(props, FlowDirection.LeftToRight));
            else if (name == "/t") Add(new TextEndOfSegment(1));
            else if (name == "br") Add(new TextEndOfLine(1));
            else Add(new Thing(int.Parse(name[1..]), int.Parse(m.Groups["height"].Value), (LineBreakCondition)(breaks[0] - '0'), (LineBreakCondition)(breaks[1] - '0'), props));
        }
        var how = head[1];
        var paragraph = new Paragraph(how.Contains('R') ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            how.Contains('r') ? TextAlignment.Right : how.Contains('c') ? TextAlignment.Center : how.Contains('j') ? TextAlignment.Justify : TextAlignment.Left,
            how.Contains('o') ? TextWrapping.WrapWithOverflow : how.Contains('n') ? TextWrapping.NoWrap : TextWrapping.Wrap, 0, 0, new Props(13, Brushes.Black));
        return Numbers(written, new(runs, said), at, paragraph, double.Parse(head[0], CultureInfo.InvariantCulture));
    }

    private static IEnumerable<string> Numbers(string what, Source source, int at, Paragraph paragraph, double width)
    {
        yield return what;
        using var formatter = TextFormatter.Create();
        var place = 0;
        TextLineBreak? last = null;
        for (var n = 0; n < 60 && place <= at; n++)
        {
            string text;
            TextLine? line = null;
            try
            {
                line = formatter.FormatLine(source, place, width, paragraph, last);
                text = $"{place}+{line.Length} nl{line.NewlineLength} sp{line.TrailingWhitespaceLength} dep{line.DependentLength} {N(line.Start)} {N(line.Width)} {N(line.WidthIncludingTrailingWhitespace)} {N(line.Height)} {N(line.Baseline)}{(line.HasOverflowed ? " over" : "")}";
                text += " |" + string.Concat(Enumerable.Range(place, line.Length).Select(c => " " + P(line.GetDistanceFromCharacterHit(new(c, 0)))));
                text += " |" + string.Concat(Enumerable.Range(0, 6).Select(k => line.GetCharacterHitFromDistance(k * width / 5)).Select(h => $" {h.FirstCharacterIndex}+{h.TrailingLength}"));
                var inside = line.Length - line.NewlineLength;
                if (inside > 2) text += " |" + string.Concat(line.GetTextBounds(place + inside / 3, Math.Max(inside / 2, 1)).Select(b => $" {N(b.Rectangle.X)}:{N(b.Rectangle.Width)}:{(b.FlowDirection == FlowDirection.LeftToRight ? "L" : "R")}"));
                if (n % 2 == 0)
                {
                    var min = formatter.FormatMinMaxParagraphWidth(source, place, paragraph);
                    text += $" | {N(min.MinWidth)} {N(min.MaxWidth)}";
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { text = $"{place}: {e.GetType().Name}"; }
            yield return text;
            if (line == null || line.Length == 0) break;
            last = line.GetTextLineBreak();
            place += line.Length;
            line.Dispose();
        }
    }
}
