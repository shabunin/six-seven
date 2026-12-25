using System.Diagnostics.CodeAnalysis;

namespace SixSeven.Tui;

/// <summary>Where a renderer draws, and where the keys and the mouse come from.</summary>
public interface IScreen
{
    (int Cols, int Rows) Size { get; }
    /// <summary>The user is gone, and nothing more will come.</summary>
    bool IsClosed { get; }
    void Start();
    void Stop();
    void Present(Canvas canvas, (int X, int Y)? cursor);
    bool TryRead([NotNullWhen(true)] out InputEvent? ev, int timeoutMs);
    void Wake();
    void Copy(string text);
}

/// <summary>The terminal that the program was started from.</summary>
public sealed class TerminalScreen : IScreen
{
    private Terminal? _terminal;

    public (int Cols, int Rows) Size => _terminal?.Size ?? (80, 25);
    public bool IsClosed => _terminal?.IsClosed ?? false;

    public void Start()
    {
        Ansi.DetectCapabilities();
        _terminal = new Terminal { ReportMouseMotion = true };
        _terminal.Start();
    }

    public void Stop()
    {
        _terminal?.Dispose();
        _terminal = null;
    }

    public void Present(Canvas canvas, (int X, int Y)? cursor)
    {
        if (_terminal == null) return;
        _terminal.Present(canvas);
        _terminal.SetCursor(cursor?.X ?? 0, cursor?.Y ?? 0, cursor != null);
    }

    public bool TryRead([NotNullWhen(true)] out InputEvent? ev, int timeoutMs)
    {
        ev = null;
        return _terminal?.TryRead(out ev, timeoutMs) ?? false;
    }

    public void Wake() => _terminal?.Wake();
    public void Copy(string text) => _terminal?.CopyToClipboard(text);
}

/// <summary>A screen in memory, of a fixed size: for tests, and for pictures of an app.</summary>
public sealed class MemoryScreen(int cols, int rows) : IScreen
{
    private readonly Queue<InputEvent> _input = [];
    private readonly AutoResetEvent _woken = new(false);
    private readonly Canvas _last = new(cols, rows);

    /// <summary>How long a loop goes on without input and without anything to do, before it is given up.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The text in the clipboard of the terminal.</summary>
    public string Copied { get; private set; } = "";

    public (int X, int Y)? Cursor { get; private set; }
    public Canvas Canvas => _last;
    public (int Cols, int Rows) Size { get; private set; } = (cols, rows);
    bool IScreen.IsClosed => false;

    public void Resize(int cols, int rows)
    {
        Size = (cols, rows);
        Send(new ResizeEvent(cols, rows));
    }

    /// <summary>What the user will do next; it is taken by the loop that runs.</summary>
    public void Send(InputEvent ev)
    {
        lock (_input) _input.Enqueue(ev);
        _woken.Set();
    }

    public bool HasInput { get { lock (_input) return _input.Count > 0; } }

    /// <summary>The rows of the screen as they were drawn last, without the spaces at their ends. Another thread may draw the next ones, so it waits for them.</summary>
    public string Text { get { lock (_last) return string.Join('\n', Enumerable.Range(0, _last.Rows).Select(y => _last.RowText(y).TrimEnd())); } }

    void IScreen.Start() { }
    void IScreen.Stop() { }

    void IScreen.Present(Canvas canvas, (int X, int Y)? cursor)
    {
        lock (_last) _last.CopyFrom(canvas);
        Cursor = cursor;
    }

    bool IScreen.TryRead([NotNullWhen(true)] out InputEvent? ev, int timeoutMs)
    {
        for (var tries = 0; tries < 2; tries++)
        {
            lock (_input) if (_input.TryDequeue(out ev)) return true;
            if (timeoutMs == 0 || tries > 0) break;
            if (_woken.WaitOne(timeoutMs < 0 ? Patience : TimeSpan.FromMilliseconds(timeoutMs))) continue;
            if (timeoutMs < 0) throw new InvalidOperationException("The loop waits for something that nobody will do:\n" + Text);
            break;
        }
        ev = null;
        return false;
    }

    void IScreen.Wake() => _woken.Set();
    void IScreen.Copy(string text) => Copied = text;
}
