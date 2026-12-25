namespace SixSeven.Tui.Tests;

// Ansi.Undercurl and Ansi.TrueColor are of the whole process: what changes them does not run beside the rest.
[Collection("globals")]
public sealed class CanvasTests : IDisposable
{
    private readonly bool _undercurl = Ansi.Undercurl;

    public void Dispose() => Ansi.Undercurl = _undercurl;

    [Fact]
    public void BlitIsCutToItsRectAndAFloatingOneCoversIt()
    {
        var c = new Canvas(20, 6);
        c.Blit(new Rect(0, 0, 10, 6), ["LEFT-00000EXTRA", "LEFT-11111"]);
        c.Blit(new Rect(10, 0, 10, 6), ["RIGHT-0000", "RIGHT-1111"]);
        Assert.Equal("LEFT-00000RIGHT-0000", c.RowText(0));

        c.Blit(new Rect(5, 0, 10, 1), ["[FLOAT]"], "\e[48;5;234m");
        Assert.Equal("LEFT-[FLOAT]   -0000", c.RowText(0));
        Assert.Equal(CellColor.Ansi256(234), c[6, 0].Style.Bg);
        Assert.Equal(CellColor.Ansi256(234), c[14, 0].Style.Bg);
        Assert.True(c[15, 0].Style.Bg.IsDefault);
    }

    [Fact]
    public void DiffWritesOnlyWhatHasChanged()
    {
        string[] lines =
        [
            "\e[1;3;38;2;120;200;255mRGBHello\e[0m",
            "\e[4;38;5;214;48;5;236mStatus\e[0m 日本",
            "RowThree",
        ];
        var all = new Rect(0, 0, 24, 5);
        var before = new Canvas(24, 5);
        var after = new Canvas(24, 5);
        before.Blit(all, lines);
        after.Blit(all, lines);
        Assert.Equal("", after.Diff(before));

        after.Reset(24, 5);
        after.Blit(all, [lines[0], "\e[4;38;5;214;48;5;236mUpdated\e[0m 日本", lines[2]]);
        string diff = after.Diff(before);
        Assert.StartsWith("\e[2;1H", diff);
        Assert.DoesNotContain("\e[1;", diff.Replace("\e[1;48", ""));
        Assert.DoesNotContain("\e[3;", diff);
        Assert.Contains("Updated 日本", Ansi.Strip(diff));

        string full = string.Concat(before.ToAnsiRows());
        Assert.Contains("38;2;120;200;255", full);
        Assert.Contains("38;5;214", full);
    }

    [Fact]
    public void DiffOfOneCellIsTheCell()
    {
        var before = new Canvas(80, 25);
        before.Put(0, 10, "the quick brown fox jumps over the lazy dog", default);
        var after = new Canvas(80, 25);
        after.CopyFrom(before);
        after.Put(16, 10, "b", default);
        Assert.Equal("\e[11;17Hb", after.Diff(before));

        // A row that becomes empty is cleared, not written over.
        after.Reset(80, 25);
        Assert.Equal("\e[11;1H\e[K", after.Diff(before));
    }

    [Fact]
    public void DiffWithAnotherSizeClearsTheTerminal()
    {
        var c = new Canvas(10, 2);
        c.Put(1, 1, "x", default);
        Assert.Equal("\e[0m\e[2J\e[2;2Hx", c.Diff(null));
        Assert.Equal("\e[0m\e[2J\e[2;2Hx", c.Diff(new Canvas(11, 2)));
    }

    // Frames that are drawn at random follow one another: a terminal that is given the differences
    // shows each of them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DiffTurnsAFrameIntoTheNext(bool undercurl)
    {
        Ansi.Undercurl = undercurl;
        string[] texts = ["plain", "日本語", "é⚡", "a\u0301b\u0301", "   ", "█▄░", "🙂", "x", "long text that goes over the edge of things"];
        for (int seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            int cols = random.Next(1, 40), rows = random.Next(1, 8);
            var terminal = new TinyTerminal(cols, rows);
            Canvas? shown = null;
            for (int frame = 0; frame < 12; frame++)
            {
                var c = new Canvas(cols, rows);
                if (shown is not null && random.Next(3) > 0)
                    c.CopyFrom(shown);
                for (int i = random.Next(6); i > 0; i--)
                {
                    int x = random.Next(-5, cols + 2), y = random.Next(-1, rows + 1);
                    string text = texts[random.Next(texts.Length)];
                    var style = RandomStyle(random);
                    bool clip = random.Next(4) == 0;
                    if (clip)
                        c.PushClip(new Rect(random.Next(cols), random.Next(rows), random.Next(cols), random.Next(rows)));
                    switch (random.Next(4))
                    {
                        case 0: c.FillRect(new Rect(x, y, random.Next(cols), random.Next(rows)), style); break;
                        case 1: c.Blit(x, y, random.Next(cols + 3), $"{style.ToAnsi()}{text}\e[0m{text}", RandomStyle(random).ToAnsi()); break;
                        default: c.Put(x, y, text, style); break;
                    }
                    if (clip)
                        c.PopClip();
                }
                terminal.Write(c.Diff(shown));
                terminal.AssertShows(c);
                Assert.Equal(default, terminal.Style);
                shown = c;
            }
        }
    }

    private static CellStyle RandomStyle(Random random)
    {
        CellColor Color() => random.Next(5) switch
        {
            0 => CellColor.Ansi256((byte)random.Next(256)),
            1 => CellColor.Rgb((byte)random.Next(256), 0, 255),
            2 => CellColor.Basic(new[] { 31, 97, 44, 101 }[random.Next(4)]),
            _ => default,
        };
        var style = new CellStyle(Color(), Color(), random.Next(2) == 0 ? default : (CellAttributes)random.Next(32));
        if (random.Next(4) == 0)
            style.Wavy = true;
        if (style.Underlined && random.Next(2) == 0)
            style.Underline = CellColor.Ansi256(203);
        return style;
    }

    [Fact]
    public void RowsWithEscapeSequencesGiveTheSameCanvasAgain()
    {
        Ansi.Undercurl = true;
        for (int seed = 0; seed < 50; seed++)
        {
            var random = new Random(seed);
            var c = new Canvas(30, 4);
            for (int i = 0; i < 10; i++)
                c.Put(random.Next(-3, 30), random.Next(4), "ab日e\u0301 ", RandomStyle(random));
            var again = new Canvas(30, 4);
            again.Blit(new Rect(0, 0, 30, 4), c.ToAnsiRows());
            Assert.Equal("", again.Diff(c));
        }
    }

    // An accent that is a character of its own is drawn over the letter before it, and takes no cell.
    [Fact]
    public void CombiningMarksStayWithTheirLetter()
    {
        var c = new Canvas(12, 2);
        c.Blit(new Rect(0, 0, 12, 2), ["cafe\u0301 \e[1me\e[0m\u0301|", "\u0301x"]);
        Assert.Equal("cafe\u0301 e\u0301|", c.RowText(0).TrimEnd());
        Assert.Equal(0x301, c[3, 0].Mark.Value);
        Assert.Equal("x", c.RowText(1).TrimEnd()); // a mark with no letter before it is left out

        c.Blit(new Rect(0, 0, 12, 1), ["cafe"]); // written again without the accent, the row does not keep it
        Assert.Equal("cafe", c.RowText(0).TrimEnd());
    }

    [Fact]
    public void AWideCharacterIsDrawnWholeOrNotAtAll()
    {
        var c = new Canvas(6, 1);
        c.Put(0, 0, "日本語", default);
        Assert.Equal((2, 0), (c[0, 0].Width, c[1, 0].Width));
        c.Put(1, 0, "x", default); // over its second half
        Assert.Equal(" x本語", c.RowText(0));
        c.Put(2, 0, "y", default); // over its first half
        Assert.Equal(" xy 語", c.RowText(0));

        c.Put(5, 0, "日", default); // half of it is past the edge
        Assert.Equal(" xy   ", c.RowText(0));
        c.Put(-1, 0, "日z", default);
        Assert.Equal(" zy   ", c.RowText(0));
        c.Blit(0, 0, 3, "a日本"); // there is no room for the last one
        Assert.Equal("a日   ", c.RowText(0));
    }

    [Fact]
    public void PutTellsHowManyCellsItTook()
    {
        var c = new Canvas(10, 1);
        Assert.Equal(5, c.Put(0, 0, "hello", default));
        Assert.Equal(3, c.Put(0, 0, "hello", default, 3));
        Assert.Equal(4, c.Put(0, 0, "日本", default));
        Assert.Equal(2, c.Put(0, 0, "日本", default, 3));
        Assert.Equal(2, c.Put(8, 0, "hello", default)); // to the edge
        Assert.Equal(1, c.Put(9, 0, "日", default));
        Assert.Equal(0, c.Put(10, 0, "hello", default));
        Assert.Equal(5, c.Put(-2, 0, "hello", default)); // what follows goes after it
        Assert.Equal("llo", c.RowText(0)[..3]);
        Assert.Equal(2, c.Put(0, 0, "a\tb\e", default)); // no control character gets to the terminal
        Assert.Equal("ab", c.RowText(0)[..2]);
    }

    [Fact]
    public void NothingIsDrawnOutsideOfTheClip()
    {
        var c = new Canvas(10, 5);
        var red = new CellStyle(default, CellColor.Basic(41));
        c.PushClip(new Rect(2, 1, 5, 3));
        c.PushClip(new Rect(0, 0, 4, 10)); // the two have 2,1 2x3
        Assert.Equal(new Rect(2, 1, 2, 3), c.Clip);
        c.FillRect(new Rect(0, 0, 10, 5), red);
        Assert.Equal(2 * 3, Count(c, red));
        c.PopClip();
        c.FillRect(new Rect(0, 0, 10, 5), red);
        Assert.Equal(5 * 3, Count(c, red));

        for (int y = 0; y < 5; y++)
        {
            c.Put(0, y, "0123456789", default);
            c.Blit(-3, y, 20, "\e[1mabcdefghijklmnopqrst");
        }
        c.PopClip();
        Assert.Equal("          ", c.RowText(0));
        Assert.Equal("  fghij   ", c.RowText(1));
        Assert.Equal("          ", c.RowText(4));
        Assert.Equal(new Rect(0, 0, 10, 5), c.Clip);
        Assert.Throws<InvalidOperationException>(c.PopClip);

        // A wide character across the edge of the clip leaves its half inside blank.
        c.Reset(6, 1);
        c.Put(0, 0, "......", default);
        c.PushClip(new Rect(1, 0, 4, 1));
        c.Put(0, 0, "日本語", default);
        Assert.Equal(". 本 .", c.RowText(0));

        // Where nothing is left to draw on, nothing is drawn.
        c.PushClip(new Rect(5, 0, 1, 1));
        c.FillRect(new Rect(0, 0, 6, 1), red);
        c.Blit(0, 0, 6, "......");
        Assert.Equal(". 本 .", c.RowText(0));
    }

    private static int Count(Canvas c, CellStyle style)
    {
        int n = 0;
        for (int y = 0; y < c.Rows; y++)
        {
            for (int x = 0; x < c.Cols; x++)
                n += c[x, y].Style == style ? 1 : 0;
        }
        return n;
    }

    // A wavy underline of its own colour goes through the canvas to a terminal that draws it, and
    // is a straight one for a terminal that does not.
    [Fact]
    public void TheCanvasKeepsAWavyUnderline()
    {
        var c = new Canvas(20, 1);
        c.Blit(0, 0, 20, "a\e[4:3m\e[58:5:203m\e[38;5;252mbc\e[24m\e[59md\e[0m \e[4mplain\e[0m \e[4:3;58:2::255:0:0mrgb\e[0m");

        Ansi.Undercurl = true;
        string row = c.ToAnsiRows()[0];
        Assert.Contains("\e[4:3;38;5;252;58:5:203mbc", row);
        Assert.Contains("\e[4mplain", row);
        Assert.Contains("\e[4:3;58:2::255:0:0mrgb", row);
        Assert.DoesNotContain("203md", row);
        Assert.DoesNotContain("4:3md", row);

        Ansi.Undercurl = false;
        row = c.ToAnsiRows()[0];
        Assert.DoesNotContain("4:3", row);
        Assert.DoesNotContain("58", row);
        Assert.Contains("\e[4;38;5;252mbc", row);
        Assert.Contains("\e[4mrgb", row);
    }

    [Theory]
    [InlineData("\e[1;38;5;81m", "\e[1;38;5;81m")]
    [InlineData("\e[31;104m", "\e[31;104m")]
    [InlineData("\e[38:5:9;48:2::1:2:3m", "\e[38;5;9;48;2;1;2;3m")]
    [InlineData("\e[38:2:1:2:3m", "\e[38;2;1;2;3m")]
    [InlineData("\e[1;2;3;4;7m", "\e[1;2;3;4;7m")]
    [InlineData("\e[1;3;7m\e[22;23;27;32m", "\e[32m")]
    [InlineData("\e[1;31m\e[m", "")]
    [InlineData("\e[1;31m\e[0;4m", "\e[4m")]
    [InlineData("\e[38;2;300;0;0m", "\e[38;2;255;0;0m")]
    [InlineData("\e[38;5;300;1m", "\e[1m")]
    [InlineData("\e[?25h\e[2Jtext", "")]
    [InlineData("\e[>4;2m", "")]
    [InlineData("\e[", "")]
    [InlineData("", "")]
    public void StylesAreParsedAndWritten(string ansi, string want) => Assert.Equal(want, CellStyle.Parse(ansi).ToAnsi());

    [Fact]
    public void ABasicColourIsTheSameForTextAndBehindIt()
    {
        Assert.Equal(CellColor.Basic(31), CellColor.Basic(41));
        Assert.Equal("\e[91;44m", new CellStyle(CellColor.Basic(101), CellColor.Basic(34)).ToAnsi());
        Assert.Throws<ArgumentOutOfRangeException>(() => CellColor.Basic(38));
    }

    [Fact]
    public void ACellHasNoReferences() =>
        Assert.False(System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<CanvasCell>());

    // Rows are compared as bytes: padding between the fields would make equal cells differ.
    [Fact]
    public void ACellHasNoPadding() => Assert.Equal(3 * 4 + 4 * 4, System.Runtime.CompilerServices.Unsafe.SizeOf<CanvasCell>());
}
