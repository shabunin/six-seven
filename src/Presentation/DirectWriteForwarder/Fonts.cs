using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using Portable.Fonts;

namespace MS.Internal.Text.TextInterface;

internal static class Files
{
    private static readonly ConcurrentDictionary<string, FontBytes> Read = [];

    /// <summary>The bytes of a font of an app: from the disk, or from its resources.</summary>
    internal static FontBytes Of(IFontSource source) => Read.GetOrAdd(source.Uri.AbsoluteUri, static (uri, s) =>
    {
        if (s.Uri.IsFile && File.Exists(s.Uri.LocalPath)) return new FontBytes(s.Uri.LocalPath, uri);
        using var stream = s.GetUnmanagedStream();
        return new FontBytes(stream, uri);
    }, source);
}

internal sealed class FontFile : IDisposable
{
    private readonly FontBytes _bytes;
    internal FontFile(FontBytes bytes) => _bytes = bytes;
    internal string GetUriPath() => _bytes.Path ?? _bytes.Source;
    public void Dispose() { }
}

internal sealed unsafe class FontFace : IDisposable
{
    internal Cut Cut { get; }
    private Face Face => Cut.Face;
    private FontMetrics? _metrics;

    internal FontFace(Cut cut) => Cut = cut;
    internal static FontFace Open(IFontSource source, uint index, FontSimulations simulations)
    {
        if (CellFont.OfSource(source.Uri.AbsoluteUri) is { } cells) return new(new Cut(cells, (simulations & FontSimulations.Bold) != 0, (simulations & FontSimulations.Oblique) != 0));
        FontBytes bytes;
        try { bytes = Files.Of(source); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { source.TestFileOpenable(); throw; }
        if (bytes.Count == 0) throw new FileFormatException(source.Uri);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, (uint)bytes.Count);
        try { return new(new Cut(new Face(bytes, (int)index), (simulations & FontSimulations.Bold) != 0, (simulations & FontSimulations.Oblique) != 0)); }
        catch (InvalidDataException e) { throw new FileFormatException(source.Uri, e); }
    }

    /// <summary>The number under which the renderer finds the font.</summary>
    internal nint DWriteFontFaceAddRef => Cut.Handle;
    internal FontFaceType Type => Face.Bytes.IsCollection ? FontFaceType.TrueTypeCollection : Face.IsCff ? FontFaceType.CFF : FontFaceType.TrueType;
    internal uint Index => (uint)Face.Index;
    internal FontSimulations SimulationFlags => (Cut.Bold ? FontSimulations.Bold : 0) | (Cut.Oblique ? FontSimulations.Oblique : 0);
    internal bool IsSymbolFont => Face.IsSymbol;
    internal FontMetrics Metrics => _metrics ??= MetricsOf(Face);
    internal ushort GlyphCount => (ushort)Face.GlyphCount;
    internal FontFile GetFileZero() => new(Face.Bytes);
    internal void AddRef() { }
    internal void Release() { }
    public void Dispose() { }

    internal static FontMetrics MetricsOf(Face f, double toPixels = 0)
    {
        if (f.IsCells) toPixels = 0;
        // Where the text is measured in whole pixels, so are the lines.
        int Fit(int v) => toPixels == 0 ? v : (int)Math.Round(Math.Round(v * toPixels) / toPixels);
        return new()
        {
            DesignUnitsPerEm = (ushort)f.UnitsPerEm, Ascent = (ushort)Fit(f.Ascent), Descent = (ushort)Fit(f.Descent), LineGap = (short)Fit(f.LineGap),
            CapHeight = (ushort)Fit(f.CapHeight), XHeight = (ushort)Fit(f.XHeight), UnderlinePosition = (short)f.UnderlinePosition, UnderlineThickness = (ushort)Math.Max(f.UnderlineThickness, 0),
            StrikethroughPosition = (short)f.StrikePosition, StrikethroughThickness = (ushort)Math.Max(f.StrikeThickness, 0),
        };
    }

    internal void GetDesignGlyphMetrics(ushort* pGlyphIndices, uint glyphCount, GlyphMetrics* pGlyphMetrics)
    {
        for (var i = 0; i < glyphCount; i++)
        {
            var b = Face.BoxOf(pGlyphIndices[i]);
            var height = Face.Ascent + Face.Descent;
            pGlyphMetrics[i] = new()
            {
                AdvanceWidth = (uint)Math.Max(b.Advance, 0), LeftSideBearing = b.Left, RightSideBearing = b.Advance - b.Left - b.Width,
                AdvanceHeight = (uint)height, VerticalOriginY = Face.Ascent, TopSideBearing = Face.Ascent - b.Top, BottomSideBearing = height - (Face.Ascent - b.Top) - b.Height,
            };
        }
    }

    internal void GetDisplayGlyphMetrics(ushort* pGlyphIndices, uint glyphCount, GlyphMetrics* pGlyphMetrics, float emSize, bool useDisplayNatural, bool isSideways, float pixelsPerDip)
    {
        GetDesignGlyphMetrics(pGlyphIndices, glyphCount, pGlyphMetrics);
        var scale = emSize * pixelsPerDip / Face.UnitsPerEm;
        if (scale <= 0 || Face.IsCells) return;
        for (var i = 0; i < glyphCount; i++)
        {
            ref var m = ref pGlyphMetrics[i];
            var whole = (int)Math.Round(Math.Round(m.AdvanceWidth * scale) / scale);
            m.RightSideBearing += whole - (int)m.AdvanceWidth;
            m.AdvanceWidth = (uint)whole;
        }
    }

    internal void GetArrayOfGlyphIndices(uint* pCodePoints, uint glyphCount, ushort* pGlyphIndices)
    {
        for (var i = 0; i < glyphCount; i++) pGlyphIndices[i] = Face.GlyphOf(pCodePoints[i]);
    }

    internal bool TryGetFontTable(OpenTypeTableTag openTypeTableTag, out byte[]? tableData)
    {
        var table = Face.Table(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness((uint)openTypeTableTag));
        tableData = table.Length == 0 ? null : table.ToArray();
        return tableData != null;
    }

    internal bool ReadFontEmbeddingRights(out ushort fsType)
    {
        fsType = Face.EmbeddingRights;
        return Face.Table("OS/2").Length >= 10;
    }
}

internal sealed class Font
{
    private readonly FamilyFont _font;
    private readonly FontFace _face;

    private Font(FamilyFont font) => (_font, _face) = (font, new(font.Cut));
    internal static Font Of(FamilyFont font) => (Font)(font.Tag ??= new Font(font));

    internal nint DWriteFontAddRef => _font.Cut.Handle;
    internal FontFamily Family => new(_font.Family);
    internal FontWeight Weight => (FontWeight)_font.Weight;
    internal FontStretch Stretch => (FontStretch)_font.Stretch;
    internal FontStyle Style => (FontStyle)_font.Style;
    internal bool IsSymbolFont => _font.Face.IsSymbol;
    internal FontSimulations SimulationFlags => _face.SimulationFlags;
    internal FontMetrics Metrics => _face.Metrics;
    internal double Version => _font.Face.Version;
    internal FontMetrics DisplayMetrics(float emSize, float pixelsPerDip) => FontFace.MetricsOf(_font.Face, emSize * pixelsPerDip / _font.Face.UnitsPerEm);
    internal static void ResetFontFaceCache() { }
    internal FontFace GetFontFace() => _face;
    internal bool HasCharacter(uint unicodeValue) => _font.Face.GlyphOf(unicodeValue) != 0;

    internal LocalizedStrings FaceNames
    {
        get
        {
            var names = _font.Face.NamesOf(17);
            if (names.Count == 0) names = _font.Face.NamesOf(2);
            if (!_font.MadeBold && !_font.MadeOblique && names.Count > 0) return new(names);
            string[] parts = [_font.MadeBold ? "Bold" : _font.Weight is 400 ? "" : Weight.ToString(), _font.Style == 1 ? "Oblique" : _font.Style == 2 ? "Italic" : ""];
            var name = string.Join(" ", parts.Where(p => p.Length > 0));
            return new(new Dictionary<CultureInfo, string> { [CultureInfo.GetCultureInfo("en-US")] = name.Length > 0 ? name : "Regular" });
        }
    }

    internal bool GetInformationalStrings(InformationalStringID informationalStringID, out LocalizedStrings informationalStrings)
    {
        var id = informationalStringID switch
        {
            InformationalStringID.CopyrightNotice => 0, InformationalStringID.VersionStrings => 5, InformationalStringID.Trademark => 7, InformationalStringID.Manufacturer => 8,
            InformationalStringID.Designer => 9, InformationalStringID.DesignerURL => 12, InformationalStringID.Description => 10, InformationalStringID.FontVendorURL => 11,
            InformationalStringID.LicenseDescription => 13, InformationalStringID.LicenseInfoURL => 14, InformationalStringID.WIN32FamilyNames => 1, InformationalStringID.Win32SubFamilyNames => 2,
            InformationalStringID.PreferredFamilyNames => 16, InformationalStringID.PreferredSubFamilyNames => 17, InformationalStringID.SampleText => 19, _ => -1,
        };
        informationalStrings = new(_font.Face.NamesOf(id));
        return informationalStrings.Count > 0;
    }
}

internal class FontList : IEnumerable<Font>
{
    private readonly IReadOnlyList<FamilyFont> _fonts;
    internal FontList(IReadOnlyList<FamilyFont> fonts) => _fonts = fonts;
    internal Font this[uint index] => Font.Of(_fonts[(int)index]);
    internal uint Count => (uint)_fonts.Count;
    public IEnumerator<Font> GetEnumerator() => _fonts.Select(Font.Of).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class FontFamily : FontList
{
    private readonly Family _family;
    internal FontFamily(Family family) : base(family.Fonts) => _family = family;

    internal LocalizedStrings FamilyNames => new(_family.Names);
    internal bool IsPhysical => true;
    internal bool IsComposite => false;
    internal string OrdinalName => _family.Name;
    private Font Regular => GetFirstMatchingFont(FontWeight.Normal, FontStretch.Normal, FontStyle.Normal);
    internal FontMetrics Metrics => Regular.Metrics;
    internal FontMetrics DisplayMetrics(float emSize, float pixelsPerDip) => Regular.DisplayMetrics(emSize, pixelsPerDip);
    internal Font GetFirstMatchingFont(FontWeight weight, FontStretch stretch, FontStyle style) => Font.Of(_family.Matching((int)weight, (int)stretch, (int)style).First());
    internal FontList GetMatchingFonts(FontWeight weight, FontStretch stretch, FontStyle style) => new([.. _family.Matching((int)weight, (int)stretch, (int)style)]);
}

internal sealed class FontCollection
{
    private readonly FontSet _set;
    internal FontCollection(FontSet set) => _set = set;
    internal FontCollection(IEnumerable<IFontSource> sources) : this(new FontSet(sources.Where(s => !s.IsComposite).ToList().Select(s => (Func<FontBytes>)(() => Files.Of(s))))) { }
    internal static FontCollection System { get; } = new(FontSet.System);

    internal uint FamilyCount => (uint)_set.Families.Count;
    internal FontFamily this[uint familyIndex] => new(_set.Families[(int)familyIndex]);
    internal FontFamily? this[string familyName] => _set.Find(familyName) is { } f ? new(f) : null;
    internal bool FindFamilyName(string familyName, out uint index)
    {
        var found = _set.Find(familyName);
        for (var i = 0; found != null && i < _set.Families.Count; i++)
            if (_set.Families[i] == found) { index = (uint)i; return true; }
        index = uint.MaxValue;
        return false;
    }

    internal Font? GetFontFromFontFace(FontFace fontFace)
    {
        var cut = fontFace.Cut;
        foreach (var exactly in new[] { true, false })
        foreach (var family in _set.Families)
            foreach (var f in family.Fonts)
                if ((!exactly || f.Face == cut.Face || f.Face.Weight == cut.Face.Weight) && f.Face.Index == cut.Face.Index && f.Face.Bytes.Source == cut.Face.Bytes.Source && f.MadeBold == cut.Bold && f.MadeOblique == cut.Oblique) return Font.Of(f);
        // The font of a terminal that markup named by its file: there is no file to make a collection of, the fonts are those of the system.
        return cut.Face.IsCells && this != System ? System.GetFontFromFontFace(fontFace) : null;
    }
}
