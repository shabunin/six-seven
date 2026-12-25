using System.Globalization;
using System.Windows.Media;
using Portable.Fonts;

namespace MS.Internal.Text.TextInterface;

/// <summary>What the characters of a stretch of text have in common, so that they can be made glyphs together.</summary>
internal sealed class ItemProps
{
    internal uint Script { get; init; }
    /// <summary>Signs that are not seen: controls, line ends and the like.</summary>
    internal bool HasNoShape { get; init; }
    /// <summary>The digits of the language, where they are written instead of 0 to 9.</summary>
    internal string[]? Digits { get; init; }

    public CultureInfo? DigitCulture { get; init; }
    public bool HasExtendedCharacter { get; init; }
    public bool NeedsCaretInfo { get; init; }
    public bool IsIndic { get; init; }
    public bool IsLatin { get; init; }
    public bool HasCombiningMark { get; init; }

    public bool CanShapeTogether(ItemProps other) => Script == other.Script && HasNoShape == other.HasNoShape && ReferenceEquals(Digits, other.Digits);
}

internal sealed unsafe class TextAnalyzer
{
    internal const char CharHyphen = '-';
    private const uint TraditionalDigits = 4, NativeDigits = 3;

    private static bool IsUnseen(int c) => c < 0x20 || c is >= 0x7F and < 0xA0 || c is 0x2028 or 0x2029 or 0xFEFF || c is >= 0x200E and <= 0x200F or >= 0x202A and <= 0x202E or >= 0x2060 and <= 0x206F;

    internal static IList<Span>? Itemize(char* text, uint length, CultureInfo culture, bool isRightToLeftParagraph, CultureInfo? numberCulture, bool ignoreUserOverride, uint numberSubstitutionMethod, IClassification classification)
    {
        if (length == 0) return null;
        var n = (int)length;
        var scripts = new uint[n];
        var unseen = new bool[n];
        uint last = 0;
        for (var i = 0; i < n; i++)
        {
            var pair = char.IsHighSurrogate(text[i]) && i + 1 < n && char.IsLowSurrogate(text[i + 1]);
            var c = pair ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            unseen[i] = IsUnseen(c);
            var s = Shaping.ScriptOf(c);
            if (s == Shaping.Common || s == Shaping.Inherited || s == Shaping.Unknown) s = last;
            else if (last == 0) scripts.AsSpan(0, i).Fill(s);
            scripts[i] = last = s;
            if (pair) (scripts[i + 1], i) = (s, i + 1);
        }
        if (last == 0) scripts.AsSpan().Fill(Shaping.Common);

        string[]? digits = null;
        if (numberCulture != null && numberSubstitutionMethod is NativeDigits or TraditionalDigits)
        {
            digits = numberCulture.NumberFormat.NativeDigits;
            if (digits.Length != 10 || digits[0] == "0" || digits.Any(d => d.Length != 1)) digits = null;
        }

        var spans = new List<Span>();
        var start = 0;
        bool startIsDigit = false, combining = false, extended = false, noCaret = false, indicSeen = false;
        int strong = 0, latin = 0;
        for (var i = 0; i <= n; i++)
        {
            bool isCombining = false, needsCaretInfo = false, isIndic = false, isDigit = false, isLatin = false, isStrong = false;
            if (i < n) classification.GetCharAttribute(text[i], out isCombining, out needsCaretInfo, out isIndic, out isDigit, out isLatin, out isStrong);
            isDigit &= numberCulture != null;
            if (i > 0 && (i == n || scripts[i] != scripts[start] || unseen[i] != unseen[start] || isDigit != startIsDigit))
            {
                spans.Add(new(new ItemProps
                {
                    Script = scripts[start], HasNoShape = unseen[start], Digits = startIsDigit ? digits : null, DigitCulture = startIsDigit ? numberCulture : null,
                    HasCombiningMark = combining, HasExtendedCharacter = extended, NeedsCaretInfo = !noCaret, IsIndic = indicSeen, IsLatin = strong > 0 && strong == latin,
                }, i - start));
                (start, combining, extended, noCaret, indicSeen, strong, latin) = (i, false, false, false, false, 0, 0);
            }
            if (i == n) break;
            if (i == start) startIsDigit = isDigit;
            combining |= isCombining;
            extended |= char.IsSurrogate(text[i]);
            if (!isStrong) continue;
            strong++;
            noCaret |= !needsCaretInfo;
            if (isLatin) latin++;
            else if (isIndic) indicSeen = true;
        }
        return spans;
    }

    private static readonly DWriteFontFeatureTag[] OnByThemselves = [DWriteFontFeatureTag.Kerning, DWriteFontFeatureTag.StandardLigatures, DWriteFontFeatureTag.ContextualLigatures, DWriteFontFeatureTag.ContextualAlternates];

    private static ShapedGlyph[] Shape(char* text, uint length, Font font, bool rightToLeft, CultureInfo culture, DWriteFontFeature[][]? features, uint[]? ranges, ItemProps props)
    {
        ReadOnlySpan<char> characters = new(text, (int)length);
        if (props.Digits != null)
        {
            var changed = characters.ToArray();
            for (var i = 0; i < changed.Length; i++)
                if (changed[i] is >= '0' and <= '9') changed[i] = props.Digits[changed[i] - '0'][0];
            characters = changed;
        }
        var wanted = new List<(uint, uint, uint, uint)>();
        uint at = 0;
        for (var r = 0; features != null && r < features.Length; at += ranges![r++])
        {
            foreach (var f in features[r]) wanted.Add((System.Buffers.Binary.BinaryPrimitives.ReverseEndianness((uint)f.nameTag), f.parameter, at, at + ranges![r]));
            // WPF names what is on, such as kerning. The shaper has some of it on by itself, so it has to be told what is off.
            foreach (var tag in OnByThemselves)
                if (!features[r].Any(f => f.nameTag == tag)) wanted.Add((System.Buffers.Binary.BinaryPrimitives.ReverseEndianness((uint)tag), 0, at, at + ranges![r]));
        }
        return Shaping.Shape(font.GetFontFace().Cut.Face, characters, rightToLeft, props.Script, culture.IetfLanguageTag, [.. wanted]);
    }

    internal void GetGlyphs(char* textString, uint textLength, Font font, ushort blankGlyphIndex, bool isSideways, bool isRightToLeft, CultureInfo cultureInfo, DWriteFontFeature[][]? features, uint[]? featureRangeLengths,
        uint maxGlyphCount, TextFormattingMode textFormattingMode, ItemProps itemProps, ushort* clusterMap, ushort* textProps, ushort* glyphIndices, uint* glyphProps, int* pfCanGlyphAlone, out uint actualGlyphCount)
    {
        if (itemProps.HasNoShape)
        {
            actualGlyphCount = textLength;
            if (maxGlyphCount < textLength) return;
            for (var i = 0; i < textLength; i++)
            {
                glyphIndices[i] = textString[i] == CharHyphen ? font.GetFontFace().Cut.Face.GlyphOf(CharHyphen) : blankGlyphIndex;
                clusterMap[i] = (ushort)i;
                if (pfCanGlyphAlone != null) pfCanGlyphAlone[i] = 1;
            }
            return;
        }

        var glyphs = Shape(textString, textLength, font, isRightToLeft, cultureInfo, features, featureRangeLengths, itemProps);
        actualGlyphCount = (uint)glyphs.Length;
        if (actualGlyphCount > maxGlyphCount) return;
        var g = 0;
        for (var i = 0; i < textLength; i++)
        {
            // The first glyph of the cluster to which the character belongs.
            while (g + 1 < glyphs.Length && glyphs[g + 1].Cluster <= i)
            {
                var next = g + 1;
                if (glyphs[next].Cluster == glyphs[g].Cluster)
                {
                    while (next < glyphs.Length && glyphs[next].Cluster == glyphs[g].Cluster) next++;
                    if (next == glyphs.Length || glyphs[next].Cluster > i) break;
                }
                g = next;
            }
            clusterMap[i] = (ushort)g;
            var alone = glyphs.Length > 0 && glyphs[g].StandsAlone && glyphs[g].Cluster == i;
            if (textProps != null) textProps[i] = alone ? (ushort)1 : (ushort)0;
            if (pfCanGlyphAlone != null) pfCanGlyphAlone[i] = alone ? 1 : 0;
        }
        for (var i = 0; i < glyphs.Length; i++)
        {
            glyphIndices[i] = glyphs[i].Glyph;
            if (glyphProps != null) glyphProps[i] = i == 0 || glyphs[i].Cluster != glyphs[i - 1].Cluster ? 1u << 4 : 0;
        }
    }

    internal void GetGlyphPlacements(char* textString, ushort* clusterMap, ushort* textProps, uint textLength, ushort* glyphIndices, uint* glyphProps, uint glyphCount, Font font, double fontEmSize, double scalingFactor,
        bool isSideways, bool isRightToLeft, CultureInfo cultureInfo, DWriteFontFeature[][]? features, uint[]? featureRangeLengths, TextFormattingMode textFormattingMode, ItemProps itemProps, float pixelsPerDip,
        int* glyphAdvances, out GlyphOffset[] glyphOffsets)
    {
        glyphOffsets = new GlyphOffset[glyphCount];
        var face = font.GetFontFace().Cut.Face;
        var toUnits = fontEmSize * scalingFactor / face.UnitsPerEm;
        var display = textFormattingMode == TextFormattingMode.Display && !face.IsCells;
        int Advance(int design) => display
            ? (int)Math.Round(Math.Round(design * fontEmSize * pixelsPerDip / face.UnitsPerEm) / pixelsPerDip * scalingFactor)
            : (int)Math.Round(design * toUnits);
        if (itemProps.HasNoShape)
        {
            if (glyphCount != textLength) throw new ArgumentException(null, nameof(glyphCount));
            for (var i = 0; i < textLength; i++) glyphAdvances[i] = textString[i] == CharHyphen ? Advance(face.BoxOf(glyphIndices[i]).Advance) : 0;
            return;
        }
        var glyphs = Shape(textString, textLength, font, isRightToLeft, cultureInfo, features, featureRangeLengths, itemProps);
        if (glyphs.Length != glyphCount) throw new ArgumentException(null, nameof(glyphCount));
        for (var i = 0; i < glyphs.Length; i++)
        {
            glyphAdvances[i] = Advance(glyphs[i].Advance);
            glyphOffsets[i] = new() { du = (int)(glyphs[i].AcrossOffset * toUnits), dv = (int)(glyphs[i].UpOffset * toUnits) };
        }
    }

    internal void GetGlyphsAndTheirPlacements(char* textString, uint textLength, Font font, ushort blankGlyphIndex, bool isSideways, bool isRightToLeft, CultureInfo cultureInfo, DWriteFontFeature[][]? features, uint[]? featureRangeLengths,
        double fontEmSize, double scalingFactor, float pixelsPerDip, TextFormattingMode textFormattingMode, ItemProps itemProps, out ushort[] clusterMap, out ushort[] glyphIndices, out int[] glyphAdvances, out GlyphOffset[] glyphOffsets)
    {
        clusterMap = new ushort[textLength];
        var count = itemProps.HasNoShape ? textLength : (uint)Shape(textString, textLength, font, isRightToLeft, cultureInfo, features, featureRangeLengths, itemProps).Length;
        glyphIndices = new ushort[count];
        glyphAdvances = new int[count];
        fixed (ushort* map = clusterMap, indices = glyphIndices)
        fixed (int* advances = glyphAdvances)
        {
            GetGlyphs(textString, textLength, font, blankGlyphIndex, isSideways, isRightToLeft, cultureInfo, features, featureRangeLengths, count, textFormattingMode, itemProps, map, null, indices, null, null, out _);
            GetGlyphPlacements(textString, map, null, textLength, indices, null, count, font, fontEmSize, scalingFactor, isSideways, isRightToLeft, cultureInfo, features, featureRangeLengths, textFormattingMode, itemProps, pixelsPerDip, advances, out glyphOffsets);
        }
    }
}
