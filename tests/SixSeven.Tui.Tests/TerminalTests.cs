using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;

namespace SixSeven.Tui.Tests;

/// <summary>A terminal made of nothing: what is written is kept, and what is typed is given.</summary>
internal sealed class FakeBackend : TerminalBackend
{
    private readonly BlockingCollection<(ReadResult, byte[])> _input = [];
    private readonly StringBuilder _output = new();

    public (int, int) Size = (20, 5);
    public bool Raw, Disposed, Broken;
    public int Restored;
    public string? Reason;

    public void Type(string s) => _input.Add((ReadResult.Data, Encoding.UTF8.GetBytes(s)));

    public void Hangup() => _input.Add((ReadResult.Closed, []));

    /// <summary>What was written since the last time.</summary>
    public string Written()
    {
        lock (_output)
        {
            string s = _output.ToString();
            _output.Clear();
            return s;
        }
    }

    public override string? WhyNotInteractive() => Reason;
    public override (int Cols, int Rows) GetSize() => Size;
    public override void EnterRawMode() => Raw = true;

    public override void RestoreMode()
    {
        Raw = false;
        Restored++;
    }

    public override ReadResult Read(Span<byte> buffer, int timeoutMs, out int count)
    {
        count = 0;
        if (!_input.TryTake(out var item, timeoutMs))
            return ReadResult.Timeout;
        item.Item2.CopyTo(buffer);
        count = item.Item2.Length;
        return item.Item1;
    }

    public override void Wake() => _input.Add((ReadResult.Woken, []));

    public override void Write(ReadOnlySpan<char> text)
    {
        if (Broken)
            throw new IOException("gone");
        lock (_output)
            _output.Append(text);
    }

    public override void Dispose() => Disposed = true;
}

[Collection("globals")]
public sealed class TerminalTests : IDisposable
{
    private const int Long = 5000;

    private readonly bool _undercurl = Ansi.Undercurl, _trueColor = Ansi.TrueColor;
    private readonly FakeBackend _backend = new();
    private readonly Terminal _terminal;

    public TerminalTests() => _terminal = new Terminal(_backend);

    public void Dispose()
    {
        _terminal.Dispose();
        (Ansi.Undercurl, Ansi.TrueColor) = (_undercurl, _trueColor);
    }

    private InputEvent Next()
    {
        Assert.True(_terminal.TryRead(out var ev, Long));
        return ev;
    }

    [Fact]
    public void TheTerminalIsGivenBackAsItWas()
    {
        _terminal.Start();
        Assert.True(_backend.Raw);
        string entered = _backend.Written();
        Assert.StartsWith("\e[?1049h", entered);
        _terminal.Dispose();
        string left = _backend.Written();
        Assert.EndsWith("\e[?1049l", left);
        foreach (string mode in new[] { "?1049", "?1002", "?1006", "?2004" })
        {
            Assert.Contains($"\e[{mode}h", entered);
            Assert.Contains($"\e[{mode}l", left);
        }
        foreach (string mode in new[] { "?25", "?7" })
        {
            Assert.Contains($"\e[{mode}l", entered);
            Assert.Contains($"\e[{mode}h", left);
        }
        Assert.DoesNotContain("?1003h", entered);
        Assert.False(_backend.Raw);
        Assert.True(_backend.Disposed);

        _terminal.Dispose();
        Assert.Equal("", _backend.Written());
        Assert.Equal(1, _backend.Restored);
        Assert.Throws<ObjectDisposedException>(_terminal.Start);
    }

    [Fact]
    public void WithoutATerminalItDoesNotStart()
    {
        _backend.Reason = "there is none";
        Assert.Equal("there is none", Assert.Throws<InvalidOperationException>(_terminal.Start).Message);
        _terminal.Present(new Canvas(20, 5));
        _terminal.SetCursor(1, 1, true);
        _terminal.Dispose();
        Assert.Equal("", _backend.Written());
        Assert.Equal(0, _backend.Restored);
    }

    [Fact]
    public void AFrameIsWrittenAsWhatHasChanged()
    {
        _terminal.Start();
        _backend.Written();
        var canvas = new Canvas(20, 5);
        canvas.Put(0, 0, "hello", default);
        _terminal.Present(canvas);
        Assert.Equal("\e[?2026h\e[0m\e[2J\e[1;1Hhello\e[?2026l", _backend.Written());

        _terminal.Present(canvas);
        Assert.Equal("", _backend.Written());

        canvas.Put(4, 0, "!", default); // the canvas is the caller's again after Present
        _terminal.Present(canvas);
        Assert.Equal("\e[?2026h\e[1;5H!\e[?2026l", _backend.Written());

        _terminal.Invalidate();
        _terminal.Present(canvas);
        Assert.Contains("\e[2J", _backend.Written());
    }

    [Fact]
    public void TheCursorStaysThroughFrames()
    {
        _terminal.Start();
        _backend.Written();
        _terminal.SetCursor(3, 2, true);
        Assert.Equal("\e[3;4H\e[?25h", _backend.Written());
        _terminal.SetCursor(3, 2, true);
        Assert.Equal("", _backend.Written());

        var canvas = new Canvas(20, 5);
        canvas.Put(0, 0, "x", default);
        _terminal.Present(canvas);
        string frame = _backend.Written();
        Assert.StartsWith("\e[?2026h\e[?25l", frame);
        Assert.EndsWith("\e[3;4H\e[?25h\e[?2026l", frame);

        _terminal.SetCursor(3, 2, false);
        Assert.Equal("\e[?25l", _backend.Written());
    }

    [Fact]
    public void EventsComeInOrder()
    {
        _terminal.Start();
        _backend.Type("a\e[");
        _backend.Type("A\e[200~text\e[201~\e[<0;1;1M");
        Assert.Equal(new KeyEvent(Key.Char, "a"), Next());
        Assert.Equal(new KeyEvent(Key.Up), Next());
        Assert.Equal(new PasteEvent("text"), Next());
        Assert.Equal(new MouseEvent(MouseKind.Down, 0, 0, MouseButton.Left), Next());
        Assert.False(_terminal.TryRead(out _));

        _backend.Type("\e"); // alone: the key, after a pause
        Assert.Equal(new KeyEvent(Key.Escape), Next());
    }

    [Fact]
    public void TheMouseOnItsWayIsTakenOnce()
    {
        _terminal.Start();
        _backend.Type("\e[<32;1;1M\e[<32;2;1M\e[<32;3;1M\e[<0;3;1m\e[<64;3;1M\e[<64;3;1M");
        Assert.Equal(new MouseEvent(MouseKind.Drag, 2, 0, MouseButton.Left), Next());
        Assert.Equal(new MouseEvent(MouseKind.Up, 2, 0, MouseButton.Left), Next());
        Assert.Equal(1, Assert.IsType<MouseEvent>(Next()).WheelDelta);
        Assert.Equal(1, Assert.IsType<MouseEvent>(Next()).WheelDelta); // each step of the wheel counts
    }

    [Fact]
    public void AnotherSizeHasTheScreenDrawnAgain()
    {
        _terminal.Start();
        Assert.Equal((20, 5), _terminal.Size);
        var canvas = new Canvas(20, 5);
        _terminal.Present(canvas);
        _backend.Wake(); // the size is the same
        _backend.Size = (30, 6);
        _backend.Wake();
        Assert.Equal(new ResizeEvent(30, 6), Next());
        Assert.Equal((30, 6), _terminal.Size);
        Assert.False(_terminal.TryRead(out _));
        _backend.Written();
        _terminal.Present(canvas);
        Assert.Contains("\e[2J", _backend.Written());
    }

    [Fact]
    public async Task WakeEndsAWait()
    {
        _terminal.Start();
        var stop = TestContext.Current.CancellationToken;
        var waiting = Task.Run(() => _terminal.TryRead(out _, -1), stop);
        _terminal.Wake();
        Assert.False(await waiting.WaitAsync(TimeSpan.FromMilliseconds(Long), stop));
    }

    [Fact]
    public void ATerminalThatIsGoneEndsTheWait()
    {
        _terminal.Start();
        Assert.False(_terminal.IsClosed);
        _backend.Type("x");
        _backend.Hangup();
        Assert.Equal(new KeyEvent(Key.Char, "x"), Next());
        Assert.False(_terminal.TryRead(out _, -1));
        Assert.True(_terminal.IsClosed);
    }

    [Fact]
    public void AnOutputThatIsGoneIsNoException()
    {
        _terminal.Start();
        _backend.Broken = true;
        _terminal.Present(new Canvas(20, 5));
        Assert.True(_terminal.IsClosed);
        _terminal.Dispose();
        Assert.Equal(1, _backend.Restored);
    }

    [Fact]
    public void AHandlerIsGivenTheEvents()
    {
        var got = new BlockingCollection<InputEvent>();
        _terminal.Input += got.Add;
        _terminal.Start();
        _backend.Type("ab");
        var stop = TestContext.Current.CancellationToken;
        Assert.Equal(new KeyEvent(Key.Char, "a"), got.Take(stop));
        Assert.Equal(new KeyEvent(Key.Char, "b"), got.Take(stop));
        Assert.False(_terminal.TryRead(out _));
    }

    [Fact]
    public void TextGoesToTheClipboardInBase64()
    {
        _terminal.Start();
        _backend.Written();
        _terminal.CopyToClipboard("ї\e");
        Assert.Equal("\e]52;c;0Zcb\a", _backend.Written());
    }

    // --- termios: the fields are where the headers of the two systems have them ---

    [Fact]
    public void RawModeOfLinux()
    {
        // As a shell leaves it: icrnl ixon iutf8, opost onlcr, cs8 cread, isig icanon iexten echo echoe echok.
        byte[] termios = new byte[Termios.BufferSize];
        uint[] flags = [0x4500, 0x5, 0xbf, 0x8a3b];
        for (int i = 0; i < 4; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(termios.AsSpan(i * 4), flags[i]);
        termios[17 + 0] = 3; // VINTR
        termios[17 + 5] = 7;
        Termios.Linux.MakeRaw(termios);
        Assert.Equal([0x4000u, 0x4u, 0xbfu, 0x0a30u], Enumerable.Range(0, 4).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(termios.AsSpan(i * 4))));
        Assert.Equal((3, 1, 0), (termios[17], termios[17 + 6], termios[17 + 5]));
        Assert.Equal(0, termios.AsSpan(17 + 32).IndexOfAnyExcept((byte)0) + 1);
    }

    [Fact]
    public void RawModeOfMacOS()
    {
        // icrnl ixon ixany imaxbel iutf8 brkint, opost onlcr, cread cs8 hupcl, and the local modes of a login shell.
        byte[] termios = new byte[Termios.BufferSize];
        ulong[] flags = [0x6b02, 0x3, 0x4b00, 0x200005cb];
        for (int i = 0; i < 4; i++)
            BinaryPrimitives.WriteUInt64LittleEndian(termios.AsSpan(i * 8), flags[i]);
        termios[32 + 8] = 3; // VINTR
        Termios.MacOS.MakeRaw(termios);
        Assert.Equal([0x6800ul, 0x2ul, 0x4b00ul, 0x20000043ul], Enumerable.Range(0, 4).Select(i => BinaryPrimitives.ReadUInt64LittleEndian(termios.AsSpan(i * 8))));
        Assert.Equal((3, 1, 0), (termios[32 + 8], termios[32 + 16], termios[32 + 17]));
    }
}
