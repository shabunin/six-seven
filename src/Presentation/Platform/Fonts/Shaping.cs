using System.Globalization;
using HarfBuzzSharp;

namespace Portable.Fonts;

/// <summary>A glyph with its place. Advance and offsets are in the units of the font; those of a text from right to left count to the left.</summary>
public struct ShapedGlyph
{
    public ushort Glyph;
    public int Cluster;
    public int Advance;
    public int AcrossOffset;
    public int UpOffset;
    /// <summary>Whether the text may be cut before this glyph without its shape changing.</summary>
    public bool StandsAlone;
}

/// <summary>Turns characters into glyphs with HarfBuzz, and tells the scripts in a text.</summary>
public static class Shaping
{
    private sealed class Entry
    {
        public required Face Face;
        public required char[] Text;
        public required bool RightToLeft;
        public required uint Script;
        public required string Language;
        public required (uint Tag, uint Value, uint Start, uint End)[] Features;
        public required ShapedGlyph[] Glyphs;
    }

    // First the glyphs are asked for and then their places: HarfBuzz gives both at once, so the last answers are kept.
    [ThreadStatic] private static Entry?[]? _last;
    [ThreadStatic] private static int _next;
    [ThreadStatic] private static HarfBuzzSharp.Buffer? _buffer;

    public static uint ScriptOf(int character) => UnicodeFunctions.Default.GetScript(character);
    public static readonly uint Common = Script.Common, Inherited = Script.Inherited, Unknown = Script.Unknown;

    public static ShapedGlyph[] Shape(Face face, ReadOnlySpan<char> text, bool rightToLeft, uint script, string language, (uint Tag, uint Value, uint Start, uint End)[] features)
    {
        if (face.IsCells) return CellFont.Shape(face, text, rightToLeft);
        _last ??= new Entry?[64];
        foreach (var e in _last)
            if (e != null && e.Face == face && e.RightToLeft == rightToLeft && e.Script == script && text.SequenceEqual(e.Text) && e.Language == language && features.AsSpan().SequenceEqual(e.Features)) return e.Glyphs;

        var buffer = _buffer ??= new HarfBuzzSharp.Buffer();
        buffer.ClearContents();
        if (face.Signs == null) buffer.AddUtf16(text);
        else
        {
            var signs = new char[text.Length];
            for (var i = 0; i < signs.Length; i++) signs[i] = (char)face.SignOf(text[i]);
            buffer.AddUtf16(signs);
        }
        buffer.Direction = rightToLeft ? Direction.RightToLeft : Direction.LeftToRight;
        buffer.Script = Script.Parse(Name(script));
        if (language.Length > 0) buffer.Language = new Language(language);
        var wanted = new Feature[features.Length];
        for (var i = 0; i < wanted.Length; i++) wanted[i] = new Feature(Tag.Parse(Name(features[i].Tag)), features[i].Value, features[i].Start, features[i].End);
        lock (face.Shaper) face.Shaper.Shape(buffer, wanted);

        var infos = buffer.GetGlyphInfoSpan();
        var places = buffer.GetGlyphPositionSpan();
        var glyphs = new ShapedGlyph[infos.Length];
        for (var i = 0; i < glyphs.Length; i++)
        {
            var from = rightToLeft ? glyphs.Length - 1 - i : i;
            glyphs[i] = new()
            {
                Glyph = (ushort)infos[from].Codepoint, Cluster = (int)infos[from].Cluster, Advance = places[from].XAdvance,
                AcrossOffset = rightToLeft ? -places[from].XOffset : places[from].XOffset, UpOffset = places[from].YOffset,
                StandsAlone = (infos[from].GlyphFlags & GlyphFlags.UnsafeToBreak) == 0,
            };
        }
        _last[_next] = new() { Face = face, Text = text.ToArray(), RightToLeft = rightToLeft, Script = script, Language = language, Features = features, Glyphs = glyphs };
        _next = (_next + 1) % _last.Length;
        return glyphs;
    }

    private static string Name(uint tag) => new([(char)(tag >> 24 & 255), (char)(tag >> 16 & 255), (char)(tag >> 8 & 255), (char)(tag & 255)]);
}
