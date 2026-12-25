using System.Text;

namespace SixSeven.Tui.Tests;

public sealed class InputDecoderTests
{
    private const string PasteStart = "\e[200~", PasteEnd = "\e[201~";

    private static List<InputEvent> Feed(InputDecoder d, string s) => d.Feed(Encoding.UTF8.GetBytes(s));

    /// <summary>Decodes a text in pieces of a size, and what is held back at the end.</summary>
    private static List<InputEvent> Decode(string s, int size = int.MaxValue)
    {
        var d = new InputDecoder();
        var events = new List<InputEvent>();
        foreach (byte[] piece in Encoding.UTF8.GetBytes(s).Chunk(size))
            events.AddRange(d.Feed(piece));
        events.AddRange(d.Flush());
        return events;
    }

    private static KeyEvent Char(string text, KeyMods mods = KeyMods.None) => new(Key.Char, text, mods);

    [Fact]
    public void ALargePasteIsOneEvent()
    {
        string body = string.Concat(Enumerable.Repeat("привіт dd :q! код\n", 20000));
        foreach (int size in new[] { 7, 1024, 4096 })
            Assert.Equal([new PasteEvent(body), Char("x")], Decode(PasteStart + body + PasteEnd + "x", size));
    }

    [Fact]
    public void EventsSurviveAnySplit()
    {
        const string Input = $"aї\e[A\e[<0;10;5M\eOP日🙂{PasteStart}p\e[Aq{PasteEnd}z";
        InputEvent[] want =
        [
            Char("a"), Char("ї"), new KeyEvent(Key.Up), new MouseEvent(MouseKind.Down, 9, 4, MouseButton.Left),
            new KeyEvent(Key.F1), Char("日"), Char("🙂"), new PasteEvent("p\e[Aq"), Char("z"),
        ];
        for (int size = 1; size <= Encoding.UTF8.GetByteCount(Input); size++)
            Assert.Equal(want, Decode(Input, size));
    }

    [Fact]
    public void ALoneEscIsAKeyAfterAPause()
    {
        var d = new InputDecoder();
        Assert.Empty(Feed(d, "\e"));
        Assert.True(d.Waiting);
        Assert.False(d.Pasting);
        Assert.Equal([new KeyEvent(Key.Escape)], d.Flush());
        Assert.False(d.Waiting);
        Assert.Empty(d.Flush());

        Assert.Equal([Char("j", KeyMods.Alt)], Feed(d, "\ej"));
        Assert.Equal([new KeyEvent(Key.Escape)], Feed(d, "\e\e")); // the second one may begin a sequence
        Assert.Equal([new KeyEvent(Key.Left)], Feed(d, "[D"));

        // These two begin sequences: alone, they are keys with Alt.
        Assert.Empty(Feed(d, "\eO"));
        Assert.Equal([Char("O", KeyMods.Alt)], d.Flush());
        Assert.Empty(Feed(d, "\e["));
        Assert.Equal([Char("[", KeyMods.Alt)], d.Flush());
        Assert.Equal([Char("O", KeyMods.Alt), new PasteEvent("a")], Feed(d, $"\eO{PasteStart}a{PasteEnd}"));
    }

    [Fact]
    public void APasteWithNoEndIsTakenAfterAPause()
    {
        var d = new InputDecoder();
        Assert.Empty(Feed(d, PasteStart + "abc\e[20"));
        Assert.True(d.Pasting);
        Assert.Equal([new PasteEvent("abc\e[20")], d.Flush());
        Assert.False(d.Pasting);
        Assert.Equal([Char("x")], Feed(d, "x"));
    }

    [Fact]
    public void LinesOfAPasteEndTheSameWay()
    {
        Assert.Equal([new PasteEvent("a\nb\nc\n\nd")], Decode($"{PasteStart}a\r\nb\rc\n\r\nd{PasteEnd}"));
        Assert.Equal([new PasteEvent("")], Decode(PasteStart + PasteEnd));
    }

    public static TheoryData<string, Key, KeyMods> Keys => new()
    {
        { "\r", Key.Enter, KeyMods.None }, { "\n", Key.Enter, KeyMods.None }, { "\e\r", Key.Enter, KeyMods.Alt },
        { "\t", Key.Tab, KeyMods.None }, { "\e[Z", Key.BackTab, KeyMods.None }, { "\e[9;2u", Key.BackTab, KeyMods.None },
        { "\x7f", Key.Backspace, KeyMods.None }, { "\b", Key.Backspace, KeyMods.None }, { "\e\x7f", Key.Backspace, KeyMods.Alt },
        { "\e[A", Key.Up, KeyMods.None }, { "\e[1;2B", Key.Down, KeyMods.Shift }, { "\e[1;5C", Key.Right, KeyMods.Ctrl },
        { "\e[1;3D", Key.Left, KeyMods.Alt }, { "\e[1;8D", Key.Left, KeyMods.Shift | KeyMods.Alt | KeyMods.Ctrl }, { "\eOA", Key.Up, KeyMods.None },
        { "\e[H", Key.Home, KeyMods.None }, { "\e[1~", Key.Home, KeyMods.None }, { "\e[7~", Key.Home, KeyMods.None }, { "\eOH", Key.Home, KeyMods.None },
        { "\e[F", Key.End, KeyMods.None }, { "\e[4~", Key.End, KeyMods.None }, { "\e[1;5F", Key.End, KeyMods.Ctrl },
        { "\e[2~", Key.Insert, KeyMods.None }, { "\e[3~", Key.Delete, KeyMods.None }, { "\e[3;5~", Key.Delete, KeyMods.Ctrl },
        { "\e[5~", Key.PageUp, KeyMods.None }, { "\e[6;2~", Key.PageDown, KeyMods.Shift },
        { "\eOP", Key.F1, KeyMods.None }, { "\eOS", Key.F4, KeyMods.None }, { "\e[1;2P", Key.F1, KeyMods.Shift }, { "\e[11~", Key.F1, KeyMods.None },
        { "\e[[A", Key.F1, KeyMods.None }, { "\e[[E", Key.F5, KeyMods.None }, { "\e[15~", Key.F5, KeyMods.None }, { "\e[17~", Key.F6, KeyMods.None },
        { "\e[21~", Key.F10, KeyMods.None }, { "\e[23~", Key.F11, KeyMods.None }, { "\e[24;6~", Key.F12, KeyMods.Shift | KeyMods.Ctrl },
        { "\e[13;5u", Key.Enter, KeyMods.Ctrl }, { "\e[27;5;13~", Key.Enter, KeyMods.Ctrl }, { "\e[27u", Key.Escape, KeyMods.None }, { "\e", Key.Escape, KeyMods.None },
    };

    [Theory]
    [MemberData(nameof(Keys))]
    public void KeysWithNoCharacter(string input, Key key, KeyMods mods) => Assert.Equal([new KeyEvent(key, "", mods)], Decode(input));

    [Theory]
    [InlineData("A", "A", KeyMods.None)]
    [InlineData(" ", " ", KeyMods.None)]
    [InlineData("\x01", "a", KeyMods.Ctrl)]
    [InlineData("\x03", "c", KeyMods.Ctrl)]
    [InlineData("\x1a", "z", KeyMods.Ctrl)]
    [InlineData("\x1f", "_", KeyMods.Ctrl)]
    [InlineData("\0", " ", KeyMods.Ctrl)]
    [InlineData("\e\x01", "a", KeyMods.Alt | KeyMods.Ctrl)]
    [InlineData("\eж", "ж", KeyMods.Alt)]
    [InlineData("\e[97;5u", "a", KeyMods.Ctrl)]
    [InlineData("\eOj", "*", KeyMods.None)]
    [InlineData("\eOy", "9", KeyMods.None)]
    public void Characters(string input, string text, KeyMods mods) => Assert.Equal([Char(text, mods)], Decode(input));

    [Theory]
    [InlineData("\e[99~")]
    [InlineData("\e[?1;2c")] // an answer of the terminal
    [InlineData("\e[I")]
    [InlineData("\e[<0;10M")]
    [InlineData("\e[<=;1;1M")]
    [InlineData("\e[5000000000;99999999999999~")]
    [InlineData("\u0085")]
    public void WhatIsNotKnownIsNoEvent(string input) => Assert.Equal([Char("x")], Decode(input + "x"));

    [Theory]
    [InlineData("\e[<0;10;5M", MouseKind.Down, MouseButton.Left, KeyMods.None, 0)]
    [InlineData("\e[<0;10;5m", MouseKind.Up, MouseButton.Left, KeyMods.None, 0)]
    [InlineData("\e[<1;10;5M", MouseKind.Down, MouseButton.Middle, KeyMods.None, 0)]
    [InlineData("\e[<2;10;5M", MouseKind.Down, MouseButton.Right, KeyMods.None, 0)]
    [InlineData("\e[<4;10;5M", MouseKind.Down, MouseButton.Left, KeyMods.Shift, 0)]
    [InlineData("\e[<8;10;5M", MouseKind.Down, MouseButton.Left, KeyMods.Alt, 0)]
    [InlineData("\e[<18;10;5M", MouseKind.Down, MouseButton.Right, KeyMods.Ctrl, 0)]
    [InlineData("\e[<32;10;5M", MouseKind.Drag, MouseButton.Left, KeyMods.None, 0)]
    [InlineData("\e[<40;10;5M", MouseKind.Drag, MouseButton.Left, KeyMods.Alt, 0)]
    [InlineData("\e[<35;10;5M", MouseKind.Move, MouseButton.None, KeyMods.None, 0)]
    [InlineData("\e[<64;10;5M", MouseKind.Wheel, MouseButton.None, KeyMods.None, 1)]
    [InlineData("\e[<65;10;5M", MouseKind.Wheel, MouseButton.None, KeyMods.None, -1)]
    [InlineData("\e[<80;10;5M", MouseKind.Wheel, MouseButton.None, KeyMods.Ctrl, 1)]
    [InlineData("\e[<67;10;5M", MouseKind.Wheel, MouseButton.None, KeyMods.Shift, -1)]
    [InlineData("\e[<128;10;5M", MouseKind.Down, MouseButton.Back, KeyMods.None, 0)]
    [InlineData("\e[<129;10;5m", MouseKind.Up, MouseButton.Forward, KeyMods.None, 0)]
    public void TheMouse(string input, MouseKind kind, MouseButton button, KeyMods mods, int wheel) =>
        Assert.Equal([new MouseEvent(kind, 9, 4, button, mods, wheel)], Decode(input));

    // The bytes come in reads cut anywhere, in the middle of a sequence, of a character or of the
    // end of a paste. What they are cut into does not depend on it, and nothing is lost or made up.
    [Fact]
    public void WhereTheBytesAreCutChangesNothing()
    {
        byte[][] parts =
        [
            .. new[]
            {
                "abc", "\e", "\e[A\e[B", "\eOP", "\e\e[C", "\ex", "日本", "\e[200~", "\e[201~", "\e[200~pasted\ntext\e[201~after", "\e[200~\e[201",
                "\e[<0;10;5M", "\e[" + new string('1', 80) + "m", "\eж", "\e[[A", "\eO", "\e[", "\r\n", "🙂",
            }.Select(Encoding.UTF8.GetBytes),
            [0xe6, 0x97], [0xff, 0xfe], [0x1b, 0xd0], [0x9b],
        ];
        for (int seed = 0; seed < 5000; seed++)
        {
            var random = new Random(seed);
            byte[] input = [.. Enumerable.Range(0, random.Next(1, 6)).SelectMany(_ => parts[random.Next(parts.Length)])];
            if (random.Next(3) == 0)
                input[random.Next(input.Length)] = (byte)random.Next(256);

            var whole = Tokens(input, []);
            var cut = Tokens(input, [.. Enumerable.Range(0, 3).Select(_ => random.Next(input.Length + 1)).Order()]);
            Assert.Equal(whole, cut);
            Assert.DoesNotContain("", whole);
            string joined = string.Concat(whole), bytes = Encoding.Latin1.GetString(input);
            Assert.True(joined == bytes || joined == bytes + PasteEnd, $"{bytes} gave {joined}");
        }
    }

    /// <summary>The console of Windows tells of each key, and gives Ctrl+Space the key that it knows for a zero.</summary>
    [Theory]
    [InlineData(0x00, 0x0, true)] // no key at all
    [InlineData(0x20, 0x8, true)] // Ctrl+Space
    [InlineData(0x20, 0x4, true)] // with the right Ctrl
    [InlineData(0x32, 0x8, true)] // Ctrl+2 types the same
    [InlineData(0xFF, 0x8, true)] // the keyboard has no key for it
    [InlineData(0x11, 0x8, false)] // Ctrl alone
    [InlineData(0x10, 0x10, false)] // Shift alone
    [InlineData(0x32, 0x0, false)]
    [InlineData(0x70, 0x8, false)] // Ctrl+F1
    public void AKeyWithoutACharacterMayTypeAZero(ushort key, uint held, bool types) => Assert.Equal(types, WindowsKeys.TypeZero(key, held));

    /// <summary>The tokens as text of which each character is a byte. A paste has its marks again.</summary>
    private static List<string> Tokens(byte[] input, int[] cuts)
    {
        var tokenizer = new InputTokenizer();
        var tokens = new List<string>();
        void Add(ReadOnlySpan<byte> token, bool isPaste)
        {
            string text = Encoding.Latin1.GetString(token);
            tokens.Add(isPaste ? PasteStart + text + PasteEnd : text);
        }
        int from = 0;
        foreach (int to in cuts.Append(input.Length))
        {
            tokenizer.Feed(input.AsSpan(from..to), Add);
            from = to;
        }
        tokenizer.Flush(Add);
        Assert.False(tokenizer.Waiting);
        return tokens;
    }
}
