using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;

namespace SixSeven.Tui;

/// <summary>
/// The terminal that the program runs in, taken for a screen of its own: frames are shown on it,
/// and keys, the mouse, pastes and changes of its size come as events.
/// </summary>
/// <remarks>
/// <para>
/// The terminal is given back by <see cref="Dispose"/>, and also when the program ends without it:
/// by Environment.Exit, by an exception that nothing catches, or by SIGINT, SIGTERM, SIGHUP and
/// SIGQUIT (on Windows Ctrl+Break and the closing of the window). It is not after
/// Environment.FailFast, a stack overflow or SIGKILL.
/// </para>
/// <para>
/// Ctrl+C is a key as any other while the terminal is taken. Use nothing of System.Console that
/// writes or reads then, and start no process that inherits the standard streams.
/// </para>
/// </remarks>
public sealed class Terminal : IDisposable
{
    private const int EscapeTimeoutMs = 30; // how long an Esc may still become an escape sequence
    private const int PasteTimeoutMs = 3000; // how long a paste may stall before it is taken as complete

    // The other screen, no wrapping of long lines, the mouse with its buttons held, pastes in
    // brackets, no cursor. Without wrapping the last cell of the screen can be written: nothing scrolls.
    private const string EnterScreen = "\e[?1049h\e[?7l\e[?1002h\e[?1006h\e[?2004h\e[?25l";
    private const string MouseMotionOn = "\e[?1003h";
    private const string LeaveScreen = "\e[?2026l\e[0m\e[?2004l\e[?1003l\e[?1002l\e[?1006l\e[?7h\e[?25h\e[?1049l";
    private const string BeginFrame = "\e[?2026h", EndFrame = "\e[?2026l"; // of synchronized output

    private readonly TerminalBackend _backend;

    private readonly object _output = new(); // guards what follows
    private readonly ArrayBufferWriter<char> _frame = new(4096);
    private Canvas? _shown;
    private volatile bool _running;
    private (int X, int Y, bool Visible) _cursor;

    private readonly object _input = new(); // guards what follows, and is signalled when it changes
    private readonly LinkedList<InputEvent> _events = new();
    private bool _woken;
    private bool _closed;

    private readonly List<IDisposable> _signals = [];
    private Thread? _reader;
    private bool _disposed;
    private volatile bool _screenLost;
    private (int Cols, int Rows) _size;

    public Terminal() : this(TerminalBackend.Create())
    {
    }

    internal Terminal(TerminalBackend backend) => _backend = backend;

    /// <summary>Whether the program has a terminal that a <see cref="Terminal"/> can take, or else why not, for the user to read.</summary>
    public static bool IsInteractive([NotNullWhen(false)] out string? reason)
    {
        using var backend = TerminalBackend.Create();
        reason = backend.WhyNotInteractive();
        return reason is null;
    }

    /// <summary>Has the mouse tell where it is moved with no button held too, as <see cref="MouseKind.Move"/>.</summary>
    public bool ReportMouseMotion { get; init; }

    public (int Cols, int Rows) Size
    {
        get
        {
            lock (_input)
            {
                if (_size.Cols > 0)
                    return _size;
            }
            return _backend.GetSize();
        }
    }

    /// <summary>The terminal is gone: no more events come, and nothing is shown any more. The program is to end.</summary>
    public bool IsClosed
    {
        get
        {
            lock (_input)
                return _closed;
        }
    }

    /// <summary>
    /// Is given the events, one at a time, on the thread that reads the terminal. While it has a
    /// handler, none comes from <see cref="TryRead"/>.
    /// </summary>
    public event Action<InputEvent>? Input;

    /// <summary>Takes the terminal.</summary>
    /// <exception cref="InvalidOperationException">There is none: see <see cref="IsInteractive"/>.</exception>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_reader is not null)
            throw new InvalidOperationException("the terminal is started already");
        if (_backend.WhyNotInteractive() is { } reason)
            throw new InvalidOperationException(reason);

        Ansi.DetectCapabilities();
        // Before the modes are changed: with the first handler of a signal .NET notes the modes of
        // the terminal, and sets these again when the program ends.
        ListenForTheEnd();
        _size = _backend.GetSize();
        try
        {
            lock (_output)
            {
                _backend.EnterRawMode();
                _running = true;
                Send(EnterScreen);
                if (ReportMouseMotion)
                    Send(MouseMotionOn);
            }
        }
        catch
        {
            StopListening();
            throw;
        }
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "terminal input" };
        _reader.Start();
    }

    private void ListenForTheEnd()
    {
        AppDomain.CurrentDomain.ProcessExit += OnEnd;
        AppDomain.CurrentDomain.UnhandledException += OnEnd;
        foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT })
            _signals.Add(PosixSignalRegistration.Create(signal, _ => Restore()));
        if (OperatingSystem.IsWindows())
            return;
        _signals.Add(PosixSignalRegistration.Create(PosixSignal.SIGWINCH, _ => _backend.Wake()));
        _signals.Add(PosixSignalRegistration.Create(PosixSignal.SIGCONT, _ => TakeAgain()));
    }

    private void StopListening()
    {
        AppDomain.CurrentDomain.ProcessExit -= OnEnd;
        AppDomain.CurrentDomain.UnhandledException -= OnEnd;
        foreach (var signal in _signals)
            signal.Dispose();
        _signals.Clear();
    }

    private void OnEnd(object? sender, EventArgs e) => Restore();

    /// <summary>Gives the terminal back as it was, the first time that it is called.</summary>
    private void Restore()
    {
        // The program may be ending while a frame is stuck on its way to a terminal that takes nothing.
        bool locked = Monitor.TryEnter(_output, 1000);
        try
        {
            if (!_running)
                return;
            _running = false;
            try
            {
                _backend.Write(LeaveScreen);
            }
            catch (IOException)
            {
            }
            _backend.RestoreMode();
        }
        finally
        {
            if (locked)
                Monitor.Exit(_output);
        }
    }

    // The program was stopped and goes on: the shell has had the terminal meanwhile.
    private void TakeAgain()
    {
        lock (_output)
        {
            if (!_running)
                return;
            _backend.EnterRawMode();
            _shown = null;
            _frame.ResetWrittenCount();
            _frame.Write(EnterScreen);
            if (ReportMouseMotion)
                _frame.Write(MouseMotionOn);
            WriteCursor();
            Send(_frame.WrittenSpan);
        }
        _screenLost = true;
        _backend.Wake();
    }

    /// <summary>Gives the terminal back to whoever started the program.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Restore();
        StopListening();
        if (_reader is not null && _reader != Thread.CurrentThread)
        {
            _backend.Wake();
            if (!_reader.Join(2000))
                return; // a handler of Input does not return: what the thread still uses is left to it
        }
        _backend.Dispose();
    }

    // --- Output ---

    /// <summary>Shows a frame. Only what differs from the one before is written. The canvas may be drawn on again afterwards.</summary>
    public void Present(Canvas canvas)
    {
        lock (_output)
        {
            if (!_running)
                return;
            _frame.ResetWrittenCount();
            _frame.Write(BeginFrame);
            if (_cursor.Visible)
                _frame.Write("\e[?25l");
            int empty = _frame.WrittenCount;
            canvas.WriteDiff(_frame, _shown);
            if (_frame.WrittenCount == empty)
                return;
            if (_cursor.Visible)
                WriteCursor();
            _frame.Write(EndFrame);
            _shown ??= new Canvas(canvas.Cols, canvas.Rows);
            _shown.CopyFrom(canvas);
            Send(_frame.WrittenSpan);
        }
    }

    /// <summary>Has the next frame be drawn whole, whatever the terminal shows.</summary>
    public void Invalidate()
    {
        lock (_output)
            _shown = null;
    }

    /// <summary>Puts the cursor on a cell, or hides it. It stays so through the frames that follow. It is hidden at first.</summary>
    public void SetCursor(int x, int y, bool visible)
    {
        lock (_output)
        {
            if (_cursor == (x, y, visible))
                return;
            _cursor = (x, y, visible);
            if (!_running)
                return;
            _frame.ResetWrittenCount();
            WriteCursor();
            Send(_frame.WrittenSpan);
        }
    }

    private void WriteCursor()
    {
        if (!_cursor.Visible)
        {
            _frame.Write("\e[?25l");
            return;
        }
        _frame.Write("\e[");
        Canvas.Write(_frame, Math.Max(0, _cursor.Y) + 1);
        _frame.Write(";");
        Canvas.Write(_frame, Math.Max(0, _cursor.X) + 1);
        _frame.Write("H\e[?25h");
    }

    /// <summary>Asks the terminal to put a text on the clipboard of the machine that it runs on. Not every terminal does, and none tells.</summary>
    public void CopyToClipboard(string text)
    {
        lock (_output)
        {
            if (_running && text != "")
                Send($"\e]52;c;{Convert.ToBase64String(Encoding.UTF8.GetBytes(text))}\a");
        }
    }

    private void Send(ReadOnlySpan<char> text)
    {
        try
        {
            _backend.Write(text);
        }
        catch (IOException)
        {
            Close();
        }
    }

    // --- Input ---

    /// <summary>Takes the next event, and waits for one if there is none.</summary>
    /// <param name="timeoutMs">How long to wait: 0 for not at all, less for as long as it takes.</param>
    /// <returns>
    /// false if none came in time, if <see cref="Wake"/> was called, or at the end of the time, or
    /// at once if there is none, when the terminal is gone: see <see cref="IsClosed"/>.
    /// </returns>
    public bool TryRead([NotNullWhen(true)] out InputEvent? ev, int timeoutMs = 0)
    {
        long end = timeoutMs < 0 ? long.MaxValue : Environment.TickCount64 + timeoutMs;
        lock (_input)
        {
            while (true)
            {
                if (_events.First is { } first)
                {
                    ev = first.Value;
                    _events.RemoveFirst();
                    return true;
                }
                ev = null;
                if (_woken)
                {
                    _woken = false;
                    return false;
                }
                long left = end - Environment.TickCount64;
                if (left <= 0 || _closed && timeoutMs < 0)
                    return false;
                Monitor.Wait(_input, (int)Math.Min(left, int.MaxValue));
            }
        }
    }

    /// <summary>Has a <see cref="TryRead"/> that waits, or the next one that would, return false at once: there is something else to do. Any thread may call it.</summary>
    public void Wake()
    {
        lock (_input)
        {
            _woken = true;
            Monitor.PulseAll(_input);
        }
    }

    private void Close()
    {
        lock (_input)
        {
            _closed = true;
            Monitor.PulseAll(_input);
        }
    }

    private void ReadLoop()
    {
        var decoder = new InputDecoder();
        var buffer = new byte[32 * 1024];
        while (_running)
        {
            int timeout = decoder.Pasting ? PasteTimeoutMs : decoder.Waiting ? EscapeTimeoutMs : -1;
            switch (_backend.Read(buffer, timeout, out int count))
            {
                case ReadResult.Data:
                    Deliver(decoder.Feed(buffer.AsSpan(0, count)));
                    break;
                case ReadResult.Timeout:
                    Deliver(decoder.Flush());
                    break;
                case ReadResult.Resized or ReadResult.Woken:
                    CheckSize();
                    break;
                case ReadResult.Closed:
                    Deliver(decoder.Flush());
                    Close();
                    return;
            }
        }
    }

    private void CheckSize()
    {
        if (!_running)
            return;
        var size = _backend.GetSize();
        lock (_input)
        {
            if (size == _size && !_screenLost)
                return;
            _size = size;
            _screenLost = false;
        }
        Invalidate();
        Deliver([new ResizeEvent(size.Cols, size.Rows)]);
    }

    private void Deliver(List<InputEvent> events)
    {
        if (Input is { } handler)
        {
            foreach (var ev in events)
                handler(ev);
            return;
        }
        lock (_input)
        {
            foreach (var ev in events)
            {
                // Where the mouse has been on its way is of no interest to one who is late to read it.
                if (_events.Last is { } last && Replaces(last.Value, ev))
                    last.Value = ev;
                else
                    _events.AddLast(ev);
            }
            Monitor.PulseAll(_input);
        }
    }

    private static bool Replaces(InputEvent last, InputEvent next) => (last, next) switch
    {
        (MouseEvent { Kind: MouseKind.Move or MouseKind.Drag } a, MouseEvent b) => a.Kind == b.Kind && a.Button == b.Button && a.Mods == b.Mods,
        (ResizeEvent, ResizeEvent) => true,
        _ => false,
    };
}
