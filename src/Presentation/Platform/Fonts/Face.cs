using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using HarfBuzzSharp;
using SkiaSharp;

namespace Portable.Fonts;

/// <summary>What a font says about one of its glyphs, in its own units. The box is measured from the origin, up is positive.</summary>
public readonly record struct GlyphBox(int Advance, int Left, int Top, int Width, int Height);

/// <summary>A font the way it is drawn. The renderer knows it by a number, as it did with the fonts of DirectWrite.</summary>
public sealed record Cut(Face Face, bool Bold, bool Oblique)
{
    private static readonly ConcurrentDictionary<Cut, nint> Numbers = [];
    private static readonly ConcurrentDictionary<nint, Cut> All = [];

    public nint Handle => Numbers.GetOrAdd(this, static c =>
    {
        lock (All)
        {
            var n = All.Count + 1;
            All[n] = c;
            return n;
        }
    });
    public static Cut? Find(nint handle) => All.GetValueOrDefault(handle);
}

/// <summary>One font of a file: what stands in its tables, read once.</summary>
public sealed unsafe class Face
{
    private readonly Dictionary<uint, (int Offset, int Length)> _tables = [];
    private readonly Lazy<HarfBuzzSharp.Font> _shaper;
    private readonly Lazy<SKTypeface> _typeface;
    private readonly ConcurrentDictionary<uint, ushort> _glyphs = [];
    private List<(int Id, CultureInfo Culture, string Text)>? _names;
    private readonly int _varied;

    public FontBytes Bytes { get; }
    public int Index { get; }

    public int UnitsPerEm { get; }
    public int Ascent { get; }
    public int Descent { get; }
    public int LineGap { get; }
    public int CapHeight { get; }
    public int XHeight { get; }
    public int UnderlinePosition { get; }
    public int UnderlineThickness { get; }
    public int StrikePosition { get; }
    public int StrikeThickness { get; }
    public int GlyphCount { get; }
    /// <summary>As CSS counts them: 100 to 950, and 1 to 9 for the width.</summary>
    public int Weight { get; } = 400;
    public int Stretch { get; } = 5;
    public bool IsItalic { get; }
    public bool IsOblique { get; }
    public bool IsSymbol { get; }
    public ushort EmbeddingRights { get; }
    public double Version { get; }
    public bool IsCff => _tables.ContainsKey(Tag("CFF ")) || _tables.ContainsKey(Tag("CFF2"));

    /// <summary>The same font under another name, in which some characters stand for others.</summary>
    internal Face(Face from, string name, Dictionary<int, int> signs) : this(from.Bytes, from.Index, from._varied)
    {
        Signs = signs;
        IsSymbol = true;
        _names = [(1, CultureInfo.GetCultureInfo("en-US"), name)];
    }

    /// <summary>The font of a terminal: see <see cref="CellFont"/>.</summary>
    internal Face(string name, Dictionary<int, int>? signs)
    {
        Bytes = new(new Uri(Path.GetFullPath(name + ".ttf")).AbsoluteUri, true);
        (Signs, IsSymbol, IsCells) = (signs, signs != null, true);
        (UnitsPerEm, Ascent, Descent, CapHeight, XHeight, GlyphCount) = (CellFont.UnitsPerEm, CellFont.Ascent, CellFont.Descent, CellFont.Ascent * 3 / 4, CellFont.Ascent / 2, ushort.MaxValue);
        // Below the line the letters stand on, and through their middle: so a line is known for what it is when it is drawn.
        (UnderlinePosition, UnderlineThickness, StrikePosition, StrikeThickness) = (-CellFont.UnitsPerEm / 16, CellFont.UnitsPerEm / 16, CellFont.UnitsPerEm / 4, CellFont.UnitsPerEm / 16);
        _names = [(1, CultureInfo.GetCultureInfo("en-US"), name), (2, CultureInfo.GetCultureInfo("en-US"), "Regular")];
        _shaper = new(static () => throw new NotSupportedException("The font of a terminal has no shapes."));
        _typeface = new(static () => SKTypeface.Default);
    }
    public bool IsCells { get; }

    /// <summary>In a font of signs: which character is drawn instead.</summary>
    internal Dictionary<int, int>? Signs { get; }
    internal int SignOf(int character) => Signs!.GetValueOrDefault(character is >= 0xF000 and < 0xF100 ? character - 0xF000 : character, character == ' ' ? ' ' : 0);

    /// <param name="weight">Of a font that can be made lighter and bolder: how it is wanted. 0 leaves it as it is.</param>
    public Face(FontBytes bytes, int index, int weight = 0)
    {
        (Bytes, Index, _varied) = (bytes, index, weight);
        var at = bytes.Directory(index);
        var all = bytes.Span;
        int count = BinaryPrimitives.ReadUInt16BigEndian(all[(at + 4)..]);
        for (var i = 0; i < count; i++)
        {
            var r = all.Slice(at + 12 + 16 * i, 16);
            var (offset, length) = ((int)BinaryPrimitives.ReadUInt32BigEndian(r[8..]), (int)BinaryPrimitives.ReadUInt32BigEndian(r[12..]));
            if (offset >= 0 && length > 0 && offset + (long)length <= all.Length) _tables[BinaryPrimitives.ReadUInt32BigEndian(r)] = (offset, length);
        }

        var head = Table("head");
        var hhea = Table("hhea");
        if (head.Length < 54 || hhea.Length < 36) throw new InvalidDataException($"{bytes.Source} is not a font that can be used.");
        UnitsPerEm = Math.Max((int)U16(head, 18), 1);
        Version = Math.Round(BinaryPrimitives.ReadInt32BigEndian(head[4..]) / 65536.0, 3);
        GlyphCount = U16(Table("maxp"), 4);
        var (up, down, gap) = ((int)S16(hhea, 4), -(int)S16(hhea, 6), (int)S16(hhea, 8));
        var mac = U16(head, 44);
        var os2 = Table("OS/2");
        if (os2.Length >= 78)
        {
            Weight = weight > 0 ? weight : Math.Clamp((int)U16(os2, 4), 1, 999);
            if (Weight < 10) Weight *= 100;
            Stretch = Math.Clamp((int)U16(os2, 6), 1, 9);
            EmbeddingRights = U16(os2, 8);
            (StrikeThickness, StrikePosition) = (S16(os2, 26), S16(os2, 28));
            var selection = U16(os2, 62);
            (IsItalic, IsOblique) = ((selection & 1) != 0, (selection & 0x200) != 0);
            if ((selection & 0x80) != 0) (Ascent, Descent, LineGap) = (S16(os2, 68), -S16(os2, 70), S16(os2, 72));
            else
            {
                // As GDI counts it: the lines stand as far from each other as the outer table says, and the rest is the gap.
                (Ascent, Descent) = (U16(os2, 74), U16(os2, 76));
                LineGap = Math.Max(0, gap - (Ascent + Descent - (up + down)));
            }
            if (U16(os2, 0) >= 2 && os2.Length >= 90) (XHeight, CapHeight) = (S16(os2, 86), S16(os2, 88));
        }
        else
        {
            (Ascent, Descent, LineGap) = (up, down, gap);
            (IsItalic, Weight) = ((mac & 2) != 0, (mac & 1) != 0 ? 700 : 400);
            (StrikeThickness, StrikePosition) = (UnitsPerEm / 20, UnitsPerEm / 4);
        }
        if (Ascent + Descent == 0) (Ascent, Descent, LineGap) = (up, down, gap);
        var post = Table("post");
        if (post.Length >= 12) (UnderlinePosition, UnderlineThickness) = (S16(post, 8), S16(post, 10));
        if (UnderlineThickness == 0) (UnderlinePosition, UnderlineThickness) = (-UnitsPerEm / 10, UnitsPerEm / 20);
        IsSymbol = FindSymbolMap();

        _shaper = new(() =>
        {
            var blob = new Blob((nint)bytes.Data, bytes.Length, MemoryMode.ReadOnly);
            var f = new HarfBuzzSharp.Font(new HarfBuzzSharp.Face(blob, index));
            f.SetScale(UnitsPerEm, UnitsPerEm);
            f.SetFunctionsOpenType();
            if (_varied > 0 && Typeface.FontWeight == _varied)
            {
                var v = new Variation { Tag = Tag("wght"), Value = _varied };
                SetVariations(f.Handle, &v, 1);
            }
            return f;
        });
        _typeface = new(() =>
        {
            if (_varied > 0 && Installed() is { } one) return one;
            // On macOS Skia finds only the first font of a file.
            var isAlone = index > 0 && OperatingSystem.IsMacOS();
            using var data = isAlone ? Alone() : SKData.Create((nint)bytes.Data, bytes.Length);
            return SKTypeface.FromData(data, isAlone ? 0 : index) ?? SKTypeface.Default;
        });
        if (XHeight == 0) XHeight = GlyphOf('x') is var x and > 0 ? BoxOf(x).Top : UnitsPerEm / 2;
        if (CapHeight == 0) CapHeight = GlyphOf('H') is var h and > 0 ? BoxOf(h).Top : UnitsPerEm * 7 / 10;
    }

    public HarfBuzzSharp.Font Shaper => _shaper.Value;
    public SKTypeface Typeface => _typeface.Value;

    private struct Variation { public uint Tag; public float Value; }
    [DllImport("libHarfBuzzSharp", EntryPoint = "hb_font_set_variations")] private static extern void SetVariations(nint font, Variation* variations, uint count);

    /// <summary>Skia can be told no weight for the bytes of a font, but the system knows each of its own by the weight.</summary>
    private SKTypeface? Installed()
    {
        var names = ReadNames();
        var name = (names.Find(n => n.Id == 16) is { Text: not null } n ? n : names.Find(n => n.Id == 1)).Text;
        var t = name == null ? null : SKFontManager.Default.MatchFamily(name, new SKFontStyle(_varied, Stretch, IsItalic ? SKFontStyleSlant.Italic : IsOblique ? SKFontStyleSlant.Oblique : SKFontStyleSlant.Upright));
        return t != null && t.FontWeight == _varied && t.UnitsPerEm == UnitsPerEm && t.GlyphCount == GlyphCount ? t : null;
    }

    /// <summary>The same font in a file of its own.</summary>
    private SKData Alone()
    {
        var from = Bytes.Span[Bytes.Directory(Index)..];
        int count = U16(from, 4), at = 12 + 16 * count;
        var data = SKData.Create(at + _tables.Values.Sum(t => (t.Length + 3) & ~3));
        var to = new Span<byte>((void*)data.Data, (int)data.Size);
        to.Clear();
        from[..at].CopyTo(to);
        for (var i = 0; i < count; i++)
        {
            var r = to.Slice(12 + 16 * i, 16);
            var table = Table(BinaryPrimitives.ReadUInt32BigEndian(r));
            BinaryPrimitives.WriteInt32BigEndian(r[8..], at);
            BinaryPrimitives.WriteInt32BigEndian(r[12..], table.Length);
            table.CopyTo(to[at..]);
            at += (table.Length + 3) & ~3;
        }
        return data;
    }

    /// <summary>From the lightest to the boldest that the font can be; none where it is as it is.</summary>
    public (int From, int To)? Weights
    {
        get
        {
            var t = Table("fvar");
            int at = U16(t, 4), count = U16(t, 8), size = U16(t, 10);
            for (var i = 0; i < count; i++)
                if (at + size * i + 16 <= t.Length && BinaryPrimitives.ReadUInt32BigEndian(t[(at + size * i)..]) == Tag("wght")) return (S16(t, at + size * i + 4), S16(t, at + size * i + 12));
            return null;
        }
    }

    public bool Has(int character) => GlyphOf((uint)character) != 0;

    public static uint Tag(string s) => (uint)(s[0] << 24 | s[1] << 16 | s[2] << 8 | s[3]);
    public ReadOnlySpan<byte> Table(string tag) => Table(Tag(tag));
    public ReadOnlySpan<byte> Table(uint tag) => _tables.TryGetValue(tag, out var t) ? Bytes.Span.Slice(t.Offset, t.Length) : default;

    private static ushort U16(ReadOnlySpan<byte> s, int at) => at + 2 <= s.Length ? BinaryPrimitives.ReadUInt16BigEndian(s[at..]) : (ushort)0;
    private static short S16(ReadOnlySpan<byte> s, int at) => (short)U16(s, at);

    private bool FindSymbolMap()
    {
        var cmap = Table("cmap");
        bool symbol = false, unicode = false;
        for (var i = 0; i < U16(cmap, 2); i++)
        {
            var (platform, encoding) = (U16(cmap, 4 + 8 * i), U16(cmap, 6 + 8 * i));
            if (platform == 3 && encoding == 0) symbol = true;
            if (platform == 3 && encoding is 1 or 10 || platform == 0) unicode = true;
        }
        return symbol && !unicode;
    }

    public ushort GlyphOf(uint character) => _glyphs.GetOrAdd(character, static (c, f) =>
    {
        if (f.Signs != null && (c = (uint)f.SignOf((int)c)) == 0) return (ushort)0;
        if (f.IsCells) return CellFont.GlyphOf((int)c);
        lock (f.Shaper)
        {
            if (f.Shaper.TryGetNominalGlyph(c, out var g)) return (ushort)g;
            // The signs of a symbol font stand at F000 and up.
            return f.IsSymbol && c < 0x100 && f.Shaper.TryGetNominalGlyph(c + 0xF000, out g) ? (ushort)g : (ushort)0;
        }
    }, this);

    public GlyphBox BoxOf(ushort glyph)
    {
        if (IsCells) return CellFont.WidthOf(glyph) is var w ? new(w, 0, CapHeight, w, CapHeight) : default;
        lock (Shaper)
        {
            Shaper.TryGetGlyphExtents(glyph, out var e);
            return new(Shaper.GetHorizontalGlyphAdvance(glyph), e.XBearing, e.YBearing, e.Width, -e.Height);
        }
    }

    /// <summary>The names in the font. The number says what is named: 1 the family, 2 the face, 16 and 17 the same as their maker groups them.</summary>
    public IReadOnlyList<(int Id, CultureInfo Culture, string Text)> Names => _names ??= ReadNames();

    private List<(int Id, CultureInfo Culture, string Text)> ReadNames()
    {
        var found = new List<(int Id, CultureInfo Culture, string Text)>();
        var t = Table("name");
        int count = U16(t, 2), strings = U16(t, 4);
        // Many fonts of macOS have some names for Windows, but the family only among those for the Mac.
        for (var pass = 0; pass < 2 && !found.Exists(f => f.Id == 1); pass++)
            for (var i = 0; i < count; i++)
            {
                var r = 6 + 12 * i;
                var (platform, language, id, length, offset) = (U16(t, r), U16(t, r + 4), U16(t, r + 6), U16(t, r + 8), U16(t, r + 10));
                if (strings + offset + length > t.Length || length == 0) continue;
                var bytes = t.Slice(strings + offset, length);
                if (pass == 0 && platform == 3)
                {
                    CultureInfo culture;
                    try { culture = CultureInfo.GetCultureInfo(language); } catch (CultureNotFoundException) { continue; }
                    if (culture.Name.Length == 0 || found.Exists(f => f.Id == id && f.Culture.Equals(culture))) continue;
                    found.Add((id, culture, Encoding.BigEndianUnicode.GetString(bytes).TrimEnd('\0')));
                }
                else if (pass == 1 && (platform == 0 || platform == 1 && language == 0) && !found.Exists(f => f.Id == id))
                    found.Add((id, CultureInfo.GetCultureInfo("en-US"), (platform == 0 ? Encoding.BigEndianUnicode : Encoding.Latin1).GetString(bytes).TrimEnd('\0')));
            }
        return found;
    }

    public Dictionary<CultureInfo, string> NamesOf(int id) => Names.Where(n => n.Id == id).ToDictionary(n => n.Culture, n => n.Text);
    /// <summary>The English one, or else the first.</summary>
    public string? NameOf(int id)
    {
        string? first = null;
        foreach (var n in Names)
        {
            if (n.Id != id) continue;
            if (n.Culture.Name == "en-US") return n.Text;
            first ??= n.Text;
        }
        return first;
    }
}
