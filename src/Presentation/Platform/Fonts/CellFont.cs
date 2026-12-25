using System.Globalization;
using Portable.Windows;

namespace Portable.Fonts;

/// <summary>
/// The one font of a terminal, under whatever name it is asked for. It has every character, and nobody knows what they look like:
/// a glyph only says which character it is, and takes one cell or two.
/// </summary>
public static class CellFont
{
    public const int UnitsPerEm = 2048, Advance = UnitsPerEm / 2, Ascent = UnitsPerEm * 3 / 4, Descent = UnitsPerEm / 4;

    // A glyph has 16 bits. Characters beyond them take the numbers that belong to no character.
    private const int First = 0xD800, Last = 0xDFFF;
    private static readonly Dictionary<int, ushort> Far = [];
    private static readonly int[] Numbers = new int[Last - First + 1];

    public static ushort GlyphOf(int character)
    {
        if (character < 0x10000) return (ushort)character;
        lock (Far)
        {
            if (Far.TryGetValue(character, out var g)) return g;
            if (Far.Count > Last - First) return 0xFFFD;
            g = (ushort)(First + Far.Count);
            Numbers[g - First] = character;
            return Far[character] = g;
        }
    }

    public static int CharacterOf(ushort glyph) => glyph is >= First and <= Last ? Numbers[glyph - First] : glyph;
    public static int WidthOf(ushort glyph) => Cells.WidthOf(CharacterOf(glyph)) * Advance;

    public static ShapedGlyph[] Shape(Face face, ReadOnlySpan<char> text, bool rightToLeft)
    {
        var glyphs = new List<ShapedGlyph>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var pair = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            int c = pair ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            if (rightToLeft) c = Mirror(c);
            var g = face.GlyphOf((uint)c);
            var width = WidthOf(g);
            // A mark belongs to the letter before it.
            var alone = width > 0 || glyphs.Count == 0;
            glyphs.Add(new() { Glyph = g, Cluster = alone ? i : glyphs[^1].Cluster, Advance = width, StandsAlone = alone });
            if (pair) i++;
        }
        return [.. glyphs];
    }

    private static int Mirror(int c) => c switch { '(' => ')', ')' => '(', '[' => ']', ']' => '[', '{' => '}', '}' => '{', '<' => '>', '>' => '<', '«' => '»', '»' => '«', _ => c };

    private static readonly Dictionary<string, Family> Made = new(StringComparer.OrdinalIgnoreCase);

    public static Family Named(string name)
    {
        lock (Made)
        {
            if (Made.TryGetValue(name, out var f)) return f;
            f = new Family { Name = name };
            f.Faces.Add(new Face(name, Signs.Of(name)));
            return Made[name] = f;
        }
    }

    /// <summary>
    /// The face that a terminal has given out under this file: markup names fonts by the file, which the font of a terminal does not
    /// have. Null where it is no such face.
    /// </summary>
    public static Face? OfSource(string uri)
    {
        lock (Made)
            foreach (var f in Made.Values)
                foreach (var face in f.Faces)
                    if (face.IsCells && string.Equals(face.Bytes.Source, uri, StringComparison.OrdinalIgnoreCase)) return face;
        return null;
    }

    /// <summary>What the lists of fonts show.</summary>
    public static IEnumerable<Family> Known => new[] { "Arial", "Consolas", "Courier New", "Marlett", "Segoe UI", "Segoe UI Symbol", "Symbol", "Tahoma", "Times New Roman", "Verdana", "Webdings", "Wingdings" }.Select(Named);
}
