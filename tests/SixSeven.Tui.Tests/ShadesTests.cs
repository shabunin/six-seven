namespace SixSeven.Tui.Tests;

public class ShadesTests
{
    [Theory]
    [InlineData(60, 28)] // Pale letters on a dark ground.
    [InlineData(28, 28)]
    [InlineData(200, 230)] // And on a light one.
    [InlineData(230, 230)]
    public void LettersThatAreHardlySeenBecomeReadableAndStayPale(byte letters, byte ground)
    {
        var (from, on) = (CellColor.Rgb(letters, letters, letters), CellColor.Rgb(ground, ground, ground));
        double Contrast(CellColor c) => Shades.Contrast(Shades.Luminance(c), Shades.Luminance(on));
        Assert.True(Contrast(from) < 2);
        Assert.InRange(Contrast(Shades.Readable(from, on, 2)), 2, 3.5);
    }

    [Fact]
    public void LettersThatCanBeReadStayAsTheyAre()
    {
        var (letters, ground) = (CellColor.Rgb(180, 60, 60), CellColor.Rgb(20, 20, 20));
        Assert.Equal(letters, Shades.Readable(letters, ground, 2));
    }
}
