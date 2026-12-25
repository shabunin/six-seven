using System.Globalization;
using Portable.Fonts;
using SkiaSharp;

namespace Portable.Drawing;

/// <summary>A family of fonts under the name that the app asked for: another one may stand in for it.</summary>
internal sealed record GpFamily(Family Family, string Name)
{
    public const int Bold = 1, Italic = 2, Underline = 4, Strikeout = 8;

    public static GpFamily? Find(FontSet set, string name)
    {
        // Windows takes a name with @ for the same font, turned for writing downwards.
        if (name.StartsWith('@')) name = name[1..];
        return set.Find(name) is { } f ? new(f, name) : null;
    }
    public static GpFamily Any(params string[] names)
    {
        foreach (var n in names) if (Find(FontSet.Installed, n) is { } f) return f;
        var first = FontSet.Installed.Families.FirstOrDefault(f => f.Name.Contains("Sans", StringComparison.OrdinalIgnoreCase)) ?? FontSet.Installed.Families.FirstOrDefault();
        return first != null ? new(first, first.Name) : throw new ArgumentException("There is no font on this system.");
    }
    public FamilyFont Of(int style) => Family.Matching((style & Bold) != 0 ? 700 : 400, 5, (style & Italic) != 0 ? 2 : 0).First();
}

internal sealed class GpFontCollection
{
    private readonly List<Func<FontBytes>> _files = [];
    private FontSet? _set;
    public bool IsInstalled { get; init; }
    public FontSet Set => IsInstalled ? FontSet.Installed : _set ??= new(_files, false, false);
    public void Add(Func<FontBytes> file) { _files.Add(file); _set = null; }
}

internal sealed record GpFont(GpFamily Family, float Size, int Style, int Unit)
{
    /// <summary>How many points of the screen it is high.</summary>
    public float Pixels(float dpi) => Unit is 0 or 1 or 2 ? Size : Size * GpGraphics.PerInch(Unit, dpi);
    public float LineHeight(float em) { var f = Family.Of(Style).Face; return (f.Ascent + f.Descent + f.LineGap) * em / f.UnitsPerEm; }
}

internal sealed class GpFormat
{
    public const int RightToLeft = 1, Vertical = 2, ShowsTrailing = 0x800, NoWrap = 0x1000, LineLimit = 0x2000, NoClip = 0x4000;
    public int Flags, Align, LineAlign, Trimming = 1, Hotkey, Digits;
    public ushort Language, DigitLanguage;
    public float FirstTab;
    public float[] Tabs = [];
    public (int First, int Length)[] Ranges = [];
    /// <summary>The usual one leaves a sixth of the letter's height free on each side and lets the letters stand wider.</summary>
    public bool IsPlain;
    public GpFormat Clone() => (GpFormat)MemberwiseClone();

    public static readonly GpFormat Usual = new();
    public static GpFormat Typographic => new() { Flags = 4 | LineLimit | NoClip, Trimming = 0, IsPlain = true };
}

/// <summary>A text that has found its places.</summary>
internal sealed class TextLayout
{
    private const ushort Nothing = 0xFFFF;
    private sealed record Letter(int At, Face Face, bool Bold, bool Oblique, ushort Glyph, float X, float Across, float Up, float Advance);
    private sealed record Row(int From, int To, float Width, List<Letter> Letters, float X, float Top);

    private readonly List<Row> _rows = [];
    private readonly FamilyFont _font;
    private readonly GpFont _asked;
    private readonly float _em;
    private readonly int _underlined = -1;
    private readonly int[] _where = [];

    public RectF Box { get; private set; }
    public int Lines => _rows.Count;
    /// <summary>How many characters of the text there was room for.</summary>
    public int Fitted { get; private set; }
    private float Ascent => _font.Face.Ascent * _em / _font.Face.UnitsPerEm;
    private float Cell => (_font.Face.Ascent + _font.Face.Descent) * _em / _font.Face.UnitsPerEm;

    public TextLayout(string text, GpFont font, float em, RectF box, GpFormat format)
    {
        (_asked, _em, _font) = (font, em, font.Family.Of(font.Style));
        var line = font.LineHeight(em);
        var (margin, wider) = format.IsPlain ? (0f, 1f) : (em / 6, 1.03f);
        var width = box.Width > 0 ? Math.Max(box.Width - 2 * margin, 0) : float.PositiveInfinity;

        // What is written: without the marks for the keys, and with a number for each place in the text as it was.
        var (clean, where) = (new System.Text.StringBuilder(), new List<int>());
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') continue;
            if (format.Hotkey != 0 && text[i] == '&' && i + 1 < text.Length)
            {
                i++;
                if (text[i] != '&' && format.Hotkey == 1 && _underlined < 0) _underlined = clean.Length;
            }
            clean.Append(text[i] == '\r' ? '\n' : text[i]);
            where.Add(i);
        }
        where.Add(text.Length);
        _where = [.. where];
        var s = clean.ToString();

        var top = 0f;
        var most = box.Height > 0 ? box.Height : float.PositiveInfinity;
        var rtl = (format.Flags & GpFormat.RightToLeft) != 0;
        // A quarter of a line has to be there for it to be begun, or all of it.
        bool Fits(float at) => at + ((format.Flags & GpFormat.LineLimit) != 0 ? line : line / 4) <= most + .01f;
        var full = false;
        for (var start = 0; start <= s.Length && !full;)
        {
            var end = s.IndexOf('\n', start);
            if (end < 0) end = s.Length;
            if (start == s.Length && start > 0) break;
            var all = Shape(s, start, end, wider, rtl, format);
            var from = start;
            do
            {
                if (_rows.Count > 0 && !Fits(top)) { full = true; break; }
                var to = Break(s, all, start, from, end, width, (format.Flags & GpFormat.NoWrap) != 0, format.Trimming);
                // The last one there is room for, and more would come.
                var isLast = to < end && !Fits(top + line) || to < end && (format.Flags & GpFormat.NoWrap) != 0;
                // The last line is filled up to the edge.
                if (isLast && format.Trimming == 1) to = Break(s, all, start, from, end, width, true, 1);
                var shown = isLast && format.Trimming >= 3 ? Shortened(s, all, start, from, end, width, wider, format.Trimming) : null;
                Put(s, all, start, from, to, rtl, (format.Flags & GpFormat.ShowsTrailing) != 0, shown, top);
                top += line;
                from = to;
                while (from < end && s[from] == ' ' && from > start && to < end) from++;
                if ((format.Flags & GpFormat.NoWrap) != 0) { full = to < end; from = end; }
            } while (from < end);
            start = end + 1;
        }

        Fitted = _rows.Count == 0 ? 0 : _where[Math.Min(_rows[^1].To, s.Length)];
        var wide = _rows.Count == 0 ? 0 : _rows.Max(r => r.Width);
        var high = _rows.Count == 0 ? 0 : _rows.Count == 1 ? Cell : _rows.Count * line;
        if (s.Length == 0) { Box = new(box.X, box.Y, 0, 0); return; }
        // Near is where the reading begins.
        float Across(float w)
        {
            var near = format.Align == 1 ? .5f : format.Align == 0 != rtl ? 0 : 1;
            return box.Width > 0 ? box.X + margin + (box.Width - 2 * margin - w) * near : box.X - (w + 2 * margin) * near + margin;
        }
        var all_ = high + (format.IsPlain ? 0 : em / 8);
        var down = format.LineAlign switch { 1 => box.Height > 0 ? (box.Height - all_) / 2 : -all_ / 2, 2 => box.Height > 0 ? box.Height - all_ : -all_, _ => 0 };
        for (var i = 0; i < _rows.Count; i++) _rows[i] = _rows[i] with { X = Across(_rows[i].Width), Top = box.Y + down + _rows[i].Top };
        Box = new(Across(wide) - margin, box.Y + down, wide + 2 * margin, box.Height > 0 && (format.Flags & GpFormat.NoClip) == 0 ? Math.Min(all_, Math.Max(box.Height, 0)) : all_);
    }

    /// <summary>The letters of a paragraph with their widths, each at 0.</summary>
    private List<Letter> Shape(string s, int from, int to, float wider, bool rtl, GpFormat format)
    {
        var letters = new List<Letter>();
        var tabs = 0f;
        for (var i = from; i < to;)
        {
            if (s[i] == '\t')
            {
                letters.Add(new(i, _font.Face, false, false, Nothing, 0, 0, 0, NextTab(letters.Sum(l => l.Advance), format, ref tabs)));
                i++;
                continue;
            }
            // As long as one font has the signs and they belong to one script.
            var (font, script) = (FontFor(s, i), ScriptAt(s, i));
            var end = i;
            while (end < to && s[end] != '\t' && FontFor(s, end) == font && ScriptAt(s, end) is var next && (next == script || next == 0 || script == 0))
            {
                if (script == 0) script = next;
                end += char.IsHighSurrogate(s[end]) && end + 1 < to ? 2 : 1;
            }
            var back = IsBackwards(script);
            // Windows sets Latin letters one beside the other here, without drawing pairs together.
            (uint, uint, uint, uint)[] features = IsJoined(script) ? [] : [(Face.Tag("kern"), 0, 0, uint.MaxValue), (Face.Tag("liga"), 0, 0, uint.MaxValue), (Face.Tag("clig"), 0, 0, uint.MaxValue), (Face.Tag("calt"), 0, 0, uint.MaxValue)];
            var glyphs = Shaping.Shape(font.Face, s.AsSpan(i, end - i), back, script == 0 ? Shaping.Common : script, "", features);
            var scale = _em / font.Face.UnitsPerEm;
            foreach (var g in glyphs) letters.Add(new(i + g.Cluster, font.Face, font.MadeBold, font.MadeOblique, g.Glyph, 0, g.AcrossOffset * scale, g.UpOffset * scale, g.Advance * scale * wider));
            i = end;
        }
        return letters;
    }
    private float NextTab(float now, GpFormat format, ref float at)
    {
        if (format.Tabs.Length == 0) { var step = 4 * _em; return step - now % step; }
        at = format.FirstTab;
        for (var i = 0; at <= now + .01f && i < 1000; i++) at += Math.Max(format.Tabs[Math.Min(i, format.Tabs.Length - 1)], .1f);
        return at - now;
    }

    private FamilyFont FontFor(string s, int i)
    {
        var c = char.IsHighSurrogate(s[i]) && i + 1 < s.Length ? char.ConvertToUtf32(s[i], s[i + 1]) : s[i];
        if (c <= ' ' || _font.Face.Has(c) || char.IsControl(s[i])) return _font;
        return FontSet.Installed.Covering(c, CultureInfo.CurrentUICulture)?.Matching((_asked.Style & GpFamily.Bold) != 0 ? 700 : 400, 5, (_asked.Style & GpFamily.Italic) != 0 ? 2 : 0).First() ?? _font;
    }
    private static uint ScriptAt(string s, int i)
    {
        var script = Shaping.ScriptOf(char.IsHighSurrogate(s[i]) && i + 1 < s.Length ? char.ConvertToUtf32(s[i], s[i + 1]) : s[i]);
        return script == Shaping.Common || script == Shaping.Inherited || script == Shaping.Unknown ? 0 : script;
    }
    private static readonly uint[] Backwards = [.. new[] { "Arab", "Hebr", "Syrc", "Thaa", "Nkoo" }.Select(Face.Tag)], Simple = [.. new[] { "Latn", "Cyrl", "Grek", "Hani", "Hira", "Kana", "Hang", "Armn", "Geor" }.Select(Face.Tag)];
    private static bool IsBackwards(uint script) => Backwards.Contains(script);
    private static bool IsJoined(uint script) => script != 0 && !Simple.Contains(script);

    private static float WidthOf(List<Letter> all, int from, int to) { var w = 0f; foreach (var l in all) if (l.At >= from && l.At < to) w += l.Advance; return w; }

    private int Break(string s, List<Letter> all, int start, int from, int end, float width, bool never, int trimming)
    {
        if (float.IsInfinity(width) || never && trimming == 0) return end;
        float w = 0;
        var (good, at) = (-1, from);
        foreach (var l in all.Where(l => l.At >= from).OrderBy(l => l.At))
        {
            // A blank may hang over the edge, and after it the line may end.
            if (s[l.At] != ' ' && w + l.Advance > width + .017f * _em)
            {
                at = l.At;
                if (never && trimming is 1 or 3) return Math.Max(at, from + 1);
                return good > from ? good : Math.Max(at, from + (char.IsHighSurrogate(s[from]) ? 2 : 1));
            }
            w += l.Advance;
            var next = l.At + (char.IsHighSurrogate(s[l.At]) ? 2 : 1);
            if (s[l.At] is ' ' or '\t' or '-' || s[l.At] >= 0x2E80 && !char.IsSurrogate(s[l.At]) || next < end && s[next] >= 0x2E80 && !char.IsSurrogate(s[next])) good = next;
        }
        return end;
    }

    private (string Text, int To)? Shortened(string s, List<Letter> all, int start, int from, int end, float width, float wider, int trimming)
    {
        const string dots = "…";
        var room = width - Shape(dots, 0, 1, wider, false, GpFormat.Usual).Sum(l => l.Advance);
        // In the middle of a path: its last part stays.
        if (trimming == 5 && s.LastIndexOfAny(['\\', '/'], end - 1, end - from) is var slash and > 0)
        {
            var tail = WidthOf(all, slash, end);
            if (tail < room)
            {
                var head = from;
                while (head < slash && WidthOf(all, from, head + 1) + tail <= room) head++;
                return (s[from..head] + dots + s[slash..end], end);
            }
        }
        var to = from;
        while (to < end && WidthOf(all, from, to + 1) <= room) to++;
        if (trimming == 4 && to < end && to > from && s.LastIndexOf(' ', to - 1, to - from) is var blank and > 0) to = blank;
        return (s[from..to].TrimEnd(' ') + dots, to);
    }

    private void Put(string s, List<Letter> all, int start, int from, int to, bool rtl, bool trailing, (string Text, int To)? shown, float top)
    {
        IEnumerable<Letter> mine;
        if (shown is var (text, until)) { mine = Shape(text, 0, text.Length, 1.03f, rtl, GpFormat.Usual).Select(l => l with { At = from + l.At }); to = until; }
        else
        {
            var end = to;
            if (!trailing) while (end > from && s[end - 1] == ' ') end--;
            mine = all.Where(l => l.At >= from && l.At < end);
        }
        // Pieces that are read backwards stand backwards, and if the whole is, the pieces do too.
        var runs = new List<List<Letter>>();
        foreach (var l in mine)
        {
            if (runs.Count == 0 || Back(runs[^1][^1]) != Back(l)) runs.Add([]);
            runs[^1].Add(l);
        }
        bool Back(Letter l) => l.At < s.Length && IsBackwards(ScriptAt(s, l.At));
        if (rtl) runs.Reverse();
        var (x, row) = (0f, new List<Letter>());
        foreach (var run in runs)
            foreach (var l in Back(run[0]) ? Enumerable.Reverse(run) : run) { row.Add(l with { X = x }); x += l.Advance; }
        _rows.Add(new(from, to, x, row, 0, top));
    }

    private SKFont FontOf(Letter l, SKFontEdging edging, bool hinted) => new(l.Face.Typeface, _em)
    {
        Edging = edging, Subpixel = edging != SKFontEdging.Alias, Hinting = hinted ? SKFontHinting.Normal : SKFontHinting.None, Embolden = l.Bold, SkewX = l.Oblique ? -.25f : 0, LinearMetrics = true,
    };

    public void Draw(SKCanvas canvas, SKPaint paint, SKFontEdging edging)
    {
        foreach (var row in _rows)
        {
            foreach (var run in Runs(row))
            {
                using var font = FontOf(run[0], edging, edging == SKFontEdging.Alias);
                using var builder = new SKTextBlobBuilder();
                builder.AddPositionedRun([.. run.Select(l => l.Glyph)], font, [.. run.Select(l => new SKPoint(row.X + l.X + l.Across, row.Top + Ascent - l.Up))]);
                using var blob = builder.Build();
                if (blob != null) canvas.DrawText(blob, 0, 0, paint);
            }
            foreach (var r in Rules(row)) canvas.DrawRect(r, paint);
        }
    }
    private static IEnumerable<List<Letter>> Runs(Row row)
    {
        List<Letter>? run = null;
        foreach (var l in row.Letters)
        {
            if (l.Glyph == Nothing) continue;
            if (run != null && (run[0].Face != l.Face || run[0].Bold != l.Bold)) { yield return run; run = null; }
            (run ??= []).Add(l);
        }
        if (run != null) yield return run;
    }
    /// <summary>The lines under the text and through it.</summary>
    private IEnumerable<SKRect> Rules(Row row)
    {
        var (f, scale, baseline) = (_font.Face, _em / _font.Face.UnitsPerEm, row.Top + Ascent);
        var under = new SKRect(0, baseline - f.UnderlinePosition * scale, 0, baseline + (f.UnderlineThickness - f.UnderlinePosition) * scale);
        if ((_asked.Style & GpFamily.Underline) != 0) yield return under with { Left = row.X, Right = row.X + row.Width };
        else if (_underlined >= 0 && row.Letters.Find(l => l.At == _underlined) is { } key) yield return under with { Left = row.X + key.X, Right = row.X + key.X + key.Advance };
        if ((_asked.Style & GpFamily.Strikeout) != 0) yield return new(row.X, baseline - f.StrikePosition * scale, row.X + row.Width, baseline + (f.StrikeThickness - f.StrikePosition) * scale);
    }

    public SKPath Outline()
    {
        var to = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var row in _rows)
        {
            foreach (var run in Runs(row))
            {
                using var font = FontOf(run[0], SKFontEdging.Antialias, false);
                foreach (var l in run)
                    using (var p = font.GetGlyphPath(l.Glyph)) if (p != null) to.AddPath(p, row.X + l.X + l.Across, row.Top + Ascent - l.Up);
            }
            foreach (var r in Rules(row)) to.AddRect(r);
        }
        return to;
    }

    /// <summary>What a part of the text covers, a rectangle for each line.</summary>
    public SKPath Cover(int first, int length)
    {
        var to = new SKPath();
        var line = _asked.LineHeight(_em);
        foreach (var row in _rows)
        {
            var mine = row.Letters.Where(l => _where[Math.Min(l.At, _where.Length - 1)] is var at && at >= first && at < first + length).ToList();
            if (mine.Count > 0) to.AddRect(new(row.X + mine.Min(l => l.X), row.Top, row.X + mine.Max(l => l.X + l.Advance), row.Top + (_rows.Count == 1 ? Cell : line)));
        }
        return to;
    }
}

public static unsafe partial class Flat
{
    private static GpFamily FamilyOf(nint f) => Of<GpFamily>(f);
    private static GpFont FontOf(nint f) => Of<GpFont>(f);
    private static GpFormat Format(nint f) => If<GpFormat>(f) ?? GpFormat.Usual;

    public static void GdipNewInstalledFontCollection(nint* to) => Put(to, new GpFontCollection { IsInstalled = true });
    public static void GdipNewPrivateFontCollection(nint* to) => Put(to, new GpFontCollection());
    public static void GdipDeletePrivateFontCollection(nint* c) { Handles.Release(*c); *c = 0; }
    public static void GdipPrivateAddFontFile(nint c, char* name) { var path = new string(name); if (!File.Exists(path)) throw new FileNotFoundException(path); Of<GpFontCollection>(c).Add(() => new FontBytes(path)); }
    public static void GdipPrivateAddMemoryFont(nint c, byte* data, int size) { var copy = new ReadOnlySpan<byte>(data, size).ToArray(); Of<GpFontCollection>(c).Add(() => new FontBytes(new MemoryStream(copy), "memory")); }
    public static void GdipGetFontCollectionFamilyCount(nint c, int* to) => *to = Of<GpFontCollection>(c).Set.Families.Count;
    public static void GdipGetFontCollectionFamilyList(nint c, int most, nint* to, int* count)
    {
        var all = Of<GpFontCollection>(c).Set.Families;
        *count = Math.Min(most, all.Count);
        for (var i = 0; i < *count; i++) Put(to + i, new GpFamily(all[i], all[i].Name));
    }

    public static int GdipCreateFontFamilyFromName(char* name, nint collection, nint* to)
    {
        *to = 0;
        if (GpFamily.Find(collection == 0 ? FontSet.Installed : Of<GpFontCollection>(collection).Set, new string(name)) is not { } f) return (int)Status.FontFamilyNotFound;
        Put(to, f);
        return 0;
    }
    public static void GdipCloneFontFamily(nint f, nint* to) => Put(to, FamilyOf(f));
    public static void GdipDeleteFontFamily(nint f) => Handles.Release(f);
    public static void GdipGetGenericFontFamilySansSerif(nint* to) => Put(to, GpFamily.Any("Microsoft Sans Serif", "Arial"));
    public static void GdipGetGenericFontFamilySerif(nint* to) => Put(to, GpFamily.Any("Times New Roman", "Georgia"));
    public static void GdipGetGenericFontFamilyMonospace(nint* to) => Put(to, GpFamily.Any("Courier New", "Consolas"));
    public static void GdipGetFamilyName(nint f, char* to, ushort language)
    {
        var n = FamilyOf(f).Name;
        if (n.Length > 31) n = n[..31];
        n.CopyTo(new Span<char>(to, 32));
        to[n.Length] = '\0';
    }
    public static void GdipIsStyleAvailable(nint f, int style, int* yes) => *yes = Told(FamilyOf(f) != null);
    public static void GdipGetEmHeight(nint f, int style, ushort* to) => *to = (ushort)FamilyOf(f).Of(style).Face.UnitsPerEm;
    public static void GdipGetCellAscent(nint f, int style, ushort* to) => *to = (ushort)FamilyOf(f).Of(style).Face.Ascent;
    public static void GdipGetCellDescent(nint f, int style, ushort* to) => *to = (ushort)FamilyOf(f).Of(style).Face.Descent;
    public static void GdipGetLineSpacing(nint f, int style, ushort* to) => *to = (ushort)(FamilyOf(f).Of(style).Face is var x ? x.Ascent + x.Descent + x.LineGap : 0);

    public static void GdipCreateFont(nint family, float size, int style, int unit, nint* to) => Put(to, new GpFont(FamilyOf(family), size > 0 && unit != 1 ? size : throw Maths.Wrong(), style, unit));
    public static void GdipCloneFont(nint f, nint* to) => Put(to, FontOf(f));
    public static void GdipDeleteFont(nint f) => Handles.Release(f);
    public static void GdipGetFamily(nint f, nint* to) => Put(to, FontOf(f).Family);
    public static void GdipGetFontSize(nint f, float* to) => *to = FontOf(f).Size;
    public static void GdipGetFontStyle(nint f, int* to) => *to = FontOf(f).Style;
    public static void GdipGetFontUnit(nint f, int* to) => *to = FontOf(f).Unit;
    public static void GdipGetFontHeight(nint f, nint g, float* to) => *to = g == 0 ? FontOf(f).LineHeight(FontOf(f).Size) : FontOf(f).LineHeight(Canvas(g).EmOf(FontOf(f)));
    public static void GdipGetFontHeightGivenDPI(nint f, float dpi, float* to) => *to = FontOf(f).LineHeight(FontOf(f).Pixels(dpi));

    public struct LogFont { internal int Height, Width, Escapement, Orientation, Weight; internal byte Italic, Underline, StrikeOut, CharSet, OutPrecision, ClipPrecision, Quality, PitchAndFamily; internal fixed char Name[32]; }
    public static void GdipGetLogFontW(nint f, nint g, LogFont* to)
    {
        var font = FontOf(f);
        *to = LogOf(font, If<GpGraphics>(g)?.DpiY ?? 96);
    }
    internal static LogFont LogOf(GpFont font, float dpi)
    {
        var l = new LogFont
        {
            Height = -(int)MathF.Round(font.Pixels(dpi)), Weight = (font.Style & GpFamily.Bold) != 0 ? 700 : 400, CharSet = 1,
            Italic = (byte)Told((font.Style & GpFamily.Italic) != 0), Underline = (byte)Told((font.Style & GpFamily.Underline) != 0), StrikeOut = (byte)Told((font.Style & GpFamily.Strikeout) != 0),
        };
        for (var i = 0; i < Math.Min(font.Family.Name.Length, 31); i++) l.Name[i] = font.Family.Name[i];
        return l;
    }
    public static void GdipCreateFontFromLogfontW(nint dc, LogFont* from, nint* to) => Put(to, FontOf(*from));
    internal static GpFont FontOf(LogFont l)
    {
        var family = GpFamily.Find(FontSet.Installed, new string(l.Name)) ?? GpFamily.Any("Microsoft Sans Serif", "Arial");
        var style = (l.Weight >= 600 ? GpFamily.Bold : 0) | (l.Italic != 0 ? GpFamily.Italic : 0) | (l.Underline != 0 ? GpFamily.Underline : 0) | (l.StrikeOut != 0 ? GpFamily.Strikeout : 0);
        // Below 0 it is the height of the letters, above that of the whole line.
        var face = family.Of(style).Face;
        var size = l.Height < 0 ? -l.Height : l.Height == 0 ? 16 : l.Height * (float)face.UnitsPerEm / (face.Ascent + face.Descent);
        return new(family, size, style, 0);
    }
    public static void GdipCreateFontFromDC(nint dc, nint* to) => Put(to, (Handles.Find<Dc>(dc)?.Font ?? Gui.Font) is var f ? f with { Unit = 0, Size = f.Pixels(96) } : null!);

    public static void GdipCreateStringFormat(int flags, ushort language, nint* to) => Put(to, new GpFormat { Flags = flags, Language = language });
    public static void GdipStringFormatGetGenericDefault(nint* to) => Put(to, GpFormat.Usual.Clone());
    public static void GdipStringFormatGetGenericTypographic(nint* to) => Put(to, GpFormat.Typographic);
    public static void GdipCloneStringFormat(nint f, nint* to) => Put(to, Format(f).Clone());
    public static void GdipDeleteStringFormat(nint f) => Handles.Release(f);
    public static void GdipGetStringFormatFlags(nint f, int* to) => *to = Format(f).Flags;
    public static void GdipSetStringFormatFlags(nint f, int to) => Format(f).Flags = to;
    public static void GdipGetStringFormatAlign(nint f, int* to) => *to = Format(f).Align;
    public static void GdipSetStringFormatAlign(nint f, int to) => Format(f).Align = to;
    public static void GdipGetStringFormatLineAlign(nint f, int* to) => *to = Format(f).LineAlign;
    public static void GdipSetStringFormatLineAlign(nint f, int to) => Format(f).LineAlign = to;
    public static void GdipGetStringFormatTrimming(nint f, int* to) => *to = Format(f).Trimming;
    public static void GdipSetStringFormatTrimming(nint f, int to) => Format(f).Trimming = to;
    public static void GdipGetStringFormatHotkeyPrefix(nint f, int* to) => *to = Format(f).Hotkey;
    public static void GdipSetStringFormatHotkeyPrefix(nint f, int to) => Format(f).Hotkey = to;
    public static void GdipGetStringFormatDigitSubstitution(nint f, ushort* language, int* to) => (*language, *to) = (Format(f).DigitLanguage, Format(f).Digits);
    public static void GdipSetStringFormatDigitSubstitution(nint f, ushort language, int to) => (Format(f).DigitLanguage, Format(f).Digits) = (language, to);
    public static void GdipGetStringFormatTabStopCount(nint f, int* to) => *to = Format(f).Tabs.Length;
    public static void GdipGetStringFormatTabStops(nint f, int count, float* first, float* to) { *first = Format(f).FirstTab; Fill(to, Format(f).Tabs, count); }
    public static void GdipSetStringFormatTabStops(nint f, float first, int count, float* from) => (Format(f).FirstTab, Format(f).Tabs) = (first, Floats(from, count));
    public static void GdipGetStringFormatMeasurableCharacterRangeCount(nint f, int* to) => *to = Format(f).Ranges.Length;
    public static void GdipSetStringFormatMeasurableCharacterRanges(nint f, int count, int* ranges) => Format(f).Ranges = [.. Enumerable.Range(0, count).Select(i => (ranges[2 * i], ranges[2 * i + 1]))];

    private static string Text(char* s, int length) => length < 0 ? new string(s) : new string(s, 0, length);

    public static void GdipDrawString(nint g, char* s, int length, nint font, RectF* box, nint format, nint brush) => Canvas(g).Text(Text(s, length), FontOf(font), *box, Format(format), Brush(brush));
    public static void GdipMeasureString(nint g, char* s, int length, nint font, RectF* box, nint format, RectF* to, int* fitted, int* lines)
    {
        var (c, f) = (Canvas(g), Format(format));
        var vertical = (f.Flags & GpFormat.Vertical) != 0;
        var l = new TextLayout(Text(s, length), FontOf(font), c.EmOf(FontOf(font)), vertical ? new(0, 0, box->Height, box->Width) : *box, f);
        *to = vertical ? new(box->X, box->Y, l.Box.Height, l.Box.Width) : l.Box;
        if (fitted != null) *fitted = l.Fitted;
        if (lines != null) *lines = l.Lines;
    }
    public static void GdipMeasureCharacterRanges(nint g, char* s, int length, nint font, RectF* box, nint format, int count, nint* regions)
    {
        var f = Format(format);
        var l = new TextLayout(Text(s, length), FontOf(font), Canvas(g).EmOf(FontOf(font)), *box, f);
        for (var i = 0; i < count && i < f.Ranges.Length; i++) Region(regions[i]).Combine(new(l.Cover(f.Ranges[i].First, f.Ranges[i].Length)), GpRegion.Replace);
    }
    public static void GdipAddPathString(nint p, char* s, int length, nint family, int style, float em, RectF* box, nint format)
    {
        var l = new TextLayout(Text(s, length), new(FamilyOf(family), em, style, 0), em, *box, Format(format));
        using var o = l.Outline();
        Path(p).Append(o);
    }
}
