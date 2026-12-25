using System.Text;
using Portable.Fonts;
using SkiaSharp;

namespace SixSeven.Presentation.Tests;

public class FontFiles
{
    /// <summary>A file can hold several fonts, such as the usual and the bold one of a family.</summary>
    [Fact]
    public void EveryFontOfAFileIsDrawnWithItsOwnLetters()
    {
        var all = FontSet.Installed.Families.SelectMany(f => f.Fonts).Select(f => f.Face).Distinct().Where(f => f.Index > 0).ToList();
        Assert.SkipWhen(all.Count == 0, "No file here holds several fonts");
        Assert.Empty(all.Where(f => !IsItself(f)).Select(f => $"{f.NameOf(4)} in {f.Bytes.Source}"));
    }

    /// <summary>The names for Windows count. Where the family is not among them, those for the Mac help out.</summary>
    [Fact]
    public void AFontIsFoundByItsNameForTheMac()
    {
        const int Copyright = 0, Family = 1, Style = 2, Group = 16;
        var mac = new Face(Named((Windows, Copyright, "Nobody"), (Mac, Copyright, "Somebody"), (Mac, Family, "Lamp Sans"), (Mac, Style, "Regular")), 0);
        Assert.Equal(("Nobody", "Lamp Sans", "Regular"), (mac.NameOf(Copyright), mac.NameOf(Family), mac.NameOf(Style)));
        var both = new Face(Named((Mac, Family, "Lamp"), (Mac, Group, "Lamps"), (Windows, Family, "Lamp Serif")), 0);
        Assert.Equal(("Lamp Serif", null), (both.NameOf(Family), both.NameOf(Group)));

        var set = new FontSet([() => mac.Bytes, () => both.Bytes]);
        Assert.Equal(["Lamp Sans", "Lamp Serif"], set.Families.Select(f => f.Name));
    }

    private const int Mac = 1, Windows = 3;

    /// <summary>A font with nothing in it but its names.</summary>
    private static FontBytes Named(params (int System, int Id, string Text)[] names)
    {
        static byte[] Two(int v) => [(byte)(v >> 8), (byte)v];
        static byte[] Four(int v) => [.. Two(v >> 16), .. Two(v)];
        List<byte> table = [.. Two(0), .. Two(names.Length), .. Two(6 + 12 * names.Length)], words = [];
        foreach (var (system, id, text) in names)
        {
            var (encoding, language, letters) = system == Mac ? (0, 0, Encoding.Latin1) : (1, 0x409, Encoding.BigEndianUnicode);
            var word = letters.GetBytes(text);
            table.AddRange([.. Two(system), .. Two(encoding), .. Two(language), .. Two(id), .. Two(word.Length), .. Two(words.Count)]);
            words.AddRange(word);
        }
        (string Tag, byte[] Data)[] parts = [("head", [.. new byte[18], .. Two(1000), .. new byte[34]]), ("hhea", new byte[36]), ("name", [.. table, .. words])];
        List<byte> all = [.. Four(0x10000), .. Two(parts.Length), .. new byte[6]];
        var at = all.Count + 16 * parts.Length;
        foreach (var (tag, data) in parts)
        {
            all.AddRange([.. Encoding.ASCII.GetBytes(tag), .. Four(0), .. Four(at), .. Four(data.Length)]);
            at += data.Length;
        }
        return new(new MemoryStream([.. all, .. parts.SelectMany(p => p.Data)]), "made up");
    }

    /// <summary>The letters are found and measured in the tables of the font, and drawn by Skia.</summary>
    private static bool IsItself(Face face)
    {
        using var font = new SKFont(face.Typeface, face.UnitsPerEm) { LinearMetrics = true, Hinting = SKFontHinting.None };
        return "Wm…".All(c =>
        {
            var g = face.GlyphOf(c);
            return g == 0 || font.GetGlyph(c) == g && Math.Abs(font.GetGlyphWidths(new[] { g })[0] - face.BoxOf(g).Advance) <= 1;
        });
    }
}
