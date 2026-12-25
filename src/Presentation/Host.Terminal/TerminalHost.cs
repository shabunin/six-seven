using System.Text;
using SixSeven.Tui;
using SkiaSharp;
using Native = Portable.Windows.Window;

namespace Portable.Windows.On;

/// <summary>
/// Shows the windows of a program in a terminal. The program is the same as on a desktop and so are its elements: only the points
/// of the screen are cells (see <see cref="Cells"/>). The terminal has the first thread, the windows live on theirs.
/// </summary>
public sealed class TerminalHost : Host
{
    private readonly IScreen _terminal;
    private readonly object _lock = new();
    /// <summary>Those that are shown, the uppermost last.</summary>
    private readonly List<TerminalWindow> _order = [];
    private volatile bool _dirty = true, _over;
    private (Native Window, int X, int Y)? _caret;
    private IReadOnlyList<Screen> _screens = [];

    /// <summary>Shows the colours as the program has them, dark letters on light grounds, and does not turn them around.</summary>
    public static bool IsLight { get; set; } = "light".Equals(Environment.GetEnvironmentVariable("SIXSEVEN_TERMINAL"), StringComparison.OrdinalIgnoreCase);
    /// <summary>Another place to draw than the terminal of the program, such as one in memory.</summary>
    public static IScreen? Elsewhere { get; set; }

    // A program with a dark look of its own is shown as it is on every terminal.
    private static bool IsDarkItself => Look.Now.IsLight == false;
    private static bool IsBright => IsLight && !IsDarkItself;
    private static SKColor Ground => IsBright ? new(0xD8, 0xDC, 0xE4) : new(0x12, 0x12, 0x14);
    private static SKColor Ink => IsBright ? SKColors.Black : new(0xD0, 0xD0, 0xD0);
    private static SKColor Accented => new(0x4C, 0x8B, 0xD8);

    private TerminalHost(IScreen terminal)
    {
        _terminal = terminal;
        Measure();
        Clipboard.SetText = t => { _copied = t; _terminal.Copy(t.Replace("\r\n", "\n")); };
        Clipboard.GetText = () => _copied;
    }
    // The clipboard of a terminal can be written, but not read.
    private string? _copied;

    public static int Run(Func<int> program)
    {
        var terminal = Elsewhere ?? new TerminalScreen();
        Cells.Use(static c => Rune.TryCreate(c, out var r) ? Ansi.RuneWidth(r) : 1, static c =>
        {
            if (IsLight || IsDarkItself) return c;
            var (r, g, b) = Shades.Turn(c.Red, c.Green, c.Blue);
            return new(r, g, b, c.Alpha);
        });
        // What is selected in a box is drawn under the letters and not over them.
        AppContext.SetSwitch("Switch.System.Windows.Controls.Text.UseAdornerForTextboxSelectionRendering", false);
        terminal.Start();
        var host = new TerminalHost(terminal);
        Current = host;
        var code = 0;
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try { code = program(); }
            catch (Exception e) { failed = e; }
            finally { host._over = true; terminal.Wake(); }
        }) { Name = "Program" };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try { host.Loop(); }
        finally { terminal.Stop(); }
        if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
        return code;
    }

    private void Loop()
    {
        while (!_over && !_terminal.IsClosed)
        {
            if (_dirty)
            {
                _dirty = false;
                Draw();
            }
            // What comes at once is drawn at once.
            for (var wait = _dirty ? 0 : 1000; _terminal.TryRead(out var ev, wait); wait = 0) Hear(ev);
        }
        if (_over) return;
        // The user closed the terminal: the program gets the chance to save.
        foreach (var w in Shown()) w.Window.Post(WM.SysCommand, SC.Close, 0);
        for (var i = 0; i < 30 && !_over; i++) Thread.Sleep(100);
        if (!_over) Environment.Exit(1);
    }

    private TerminalWindow[] Shown() { lock (_lock) return [.. _order]; }
    internal void Changed()
    {
        _dirty = true;
        _terminal.Wake();
    }

    // The screen.

    private void Measure()
    {
        var (w, h) = _terminal.Size;
        Box all = new(0, 0, Math.Max(w, 20), Math.Max(h, 6));
        _screens = [new(1, all, all, 1)];
    }
    public override IReadOnlyList<Screen> Screens => _screens;
    public override int FrameRate => 30;
    private Box Whole => _screens[0].Bounds;

    /// <summary>A window has a title above it and lines around it; one that fills the screen has the title only.</summary>
    public override Box FrameOf(int style, int exStyle) => (style & WS.Maximize) != 0 ? new(0, 1, 0, 0) : new(1, 1, 1, 1);

    public override Box PlaceOf(Native window, Box wanted)
    {
        var all = Whole;
        if (!window.HasFrame || window.IsMaximized) return wanted;
        var (width, height) = (Math.Min(wanted.Width, all.Width), Math.Min(wanted.Height, all.Height));
        return Box.Of(Math.Clamp(wanted.Left, 0, all.Width - width), Math.Clamp(wanted.Top, 0, all.Height - height), width, height);
    }

    public override HostWindow Create(Native window) => new TerminalWindow(this, window);
    public override bool GivesHandles => Stub.IsPossible;

    internal void Add(TerminalWindow w)
    {
        lock (_lock) if (!_order.Contains(w)) _order.Add(w);
        Raise(w);
    }
    internal void Remove(TerminalWindow w)
    {
        lock (_lock) _order.Remove(w);
        Changed();
    }
    /// <summary>Puts the window above the others, and those that belong to it above it.</summary>
    internal void Raise(TerminalWindow w)
    {
        lock (_lock)
        {
            if (!_order.Contains(w)) return;
            bool Belongs(Native? x) { for (; x != null; x = x.Owner) if (x == w.Window) return true; return false; }
            var moved = _order.Where(o => Belongs(o.Window)).ToList();
            _order.RemoveAll(moved.Contains);
            _order.AddRange(moved);
            var top = _order.Where(static o => (o.Window.ExStyle & WS.Topmost) != 0).ToList();
            _order.RemoveAll(top.Contains);
            _order.AddRange(top);
        }
        Changed();
    }
    internal void Lower(TerminalWindow w)
    {
        lock (_lock) if (_order.Remove(w)) _order.Insert(0, w);
        Changed();
    }

    public override void ShowCaret(Native? window, int x, int y)
    {
        _caret = window == null ? null : (window, x, y);
        Changed();
    }

    private void Draw()
    {
        var sheet = new CellSheet(Whole.Width, Whole.Height);
        for (var y = 0; y < sheet.Height; y++)
            for (var x = 0; x < sheet.Width; x++) sheet.Fill(x, y, Ground);
        var active = Native.Active;
        var shown = Shown();
        foreach (var w in shown) w.Draw(sheet, active == w.Window);

        var canvas = new Canvas(sheet.Width, sheet.Height);
        Span<char> text = stackalloc char[4];
        for (var y = 0; y < sheet.Height; y++)
            for (var x = 0; x < sheet.Width; x++)
            {
                ref var c = ref sheet[x, y];
                if ((c.Look & CellLook.Tail) != 0) continue;
                var sign = c.Sign != 0 ? c.Sign : " ──────┴│┐┌┬│┤├┼"[c.Lines];
                if (c.Lines is >= 4 and < 8 && c.Sign == 0) sign = "│┘└┴"[c.Lines - 4];
                var style = new CellStyle(default, Of(c.Ground));
                if (sign != ' ')
                {
                    // Letters have to be read; shapes keep the colour they have.
                    style.Fg = c.Sign is 0 or >= 0x2500 and < 0x25A0 ? Of(c.Ink) : Shades.Readable(Of(c.Ink), style.Bg, 2);
                    if ((c.Look & CellLook.Bold) != 0) style.Bold = true;
                    if ((c.Look & CellLook.Italic) != 0) style.Italic = true;
                }
                else style.Fg = Of(c.Ink.Alpha == 0 ? Ink : c.Ink);
                if ((c.Look & CellLook.Underlined) != 0) style.Underlined = true;
                var n = Rune.TryCreate(sign, out var r) ? r.EncodeToUtf16(text) : 0;
                if (c.Mark != 0 && Rune.TryCreate(c.Mark, out var mark) && n + mark.Utf16SequenceLength <= text.Length) n += mark.EncodeToUtf16(text[n..]);
                canvas.Put(x, y, text[..n], style);
            }
        _terminal.Present(canvas, CaretOn(shown));
    }

    private static CellColor Of(SKColor c) => Shades.Exact(c.Red, c.Green, c.Blue);

    private (int X, int Y)? CaretOn(TerminalWindow[] shown)
    {
        if (_caret is not var (w, x, y) || w.IsDestroyed || Native.Focused != w) return null;
        var (left, top) = w.Origin;
        (x, y) = (x + left, y + top);
        var over = shown.LastOrDefault(s => s.Window.Bounds.Has(x, y));
        return over?.Window == w.Root && w.OnScreen.Has(x, y) && Whole.Has(x, y) ? (x, y) : null;
    }

    // What the user does.

    private TerminalWindow? _dragged;
    private (int Edges, int X, int Y, Box From) _drag;

    private void Hear(InputEvent ev)
    {
        switch (ev)
        {
            case ResizeEvent:
                Measure();
                foreach (var w in Shown()) w.ScreenChanged();
                Changed();
                break;
            case MouseEvent m: Mouse(m); break;
            case KeyEvent k: Press(k); break;
            case PasteEvent p:
                _copied = p.Text.Replace("\n", "\r\n");
                Press(new KeyEvent(Key.Char, "v", KeyMods.Ctrl));
                break;
        }
    }

    private static void Tell(Native window, Action what) => window.Queue.Later(() => { if (!window.IsDestroyed) what(); });

    private void Mouse(MouseEvent m)
    {
        if (_dragged is { } dragged)
        {
            if (m.Kind is MouseKind.Up) _dragged = null;
            else if (m.Kind is MouseKind.Drag or MouseKind.Move) dragged.Drag(_drag.Edges, _drag.From, m.X - _drag.X, m.Y - _drag.Y, Whole);
            return;
        }
        var captured = Windows.Mouse.Captured;
        var at = Shown().LastOrDefault(w => (w.Window.ExStyle & WS.Transparent) == 0 && w.Window.Bounds.Has(m.X, m.Y));
        if (at == null && captured == null)
        {
            if (_over1 is { } last) Tell(last, () => Windows.Mouse.Leave(last));
            _over1 = null;
            return;
        }
        if (captured == null && at!.PartAt(m.X, m.Y) is var part and not 0)
        {
            if (m.Kind != MouseKind.Down || m.Button != MouseButton.Left) return;
            var w = at.Window;
            if (!w.IsEnabled) { Tell(w, w.HostActivated); return; }
            Tell(w, () => w.Activate());
            switch (part)
            {
                case TerminalWindow.CloseButton: w.Post(WM.SysCommand, SC.Close, 0); break;
                case TerminalWindow.Grow: w.Post(WM.SysCommand, w.IsMaximized ? SC.Restore : SC.Maximize, 0); break;
                case > 0 and < 32 when !w.IsMaximized: (_dragged, _drag) = (at, (part, m.X, m.Y, w.Bounds)); break;
            }
            return;
        }
        var to = at?.Window ?? captured!;
        if (_over1 != null && _over1 != to && _over1 is var old) Tell(old, () => Windows.Mouse.Leave(old));
        _over1 = to;
        var now = MessageQueue.Now;
        Tell(to, () =>
        {
            Hold(m.Mods, true);
            switch (m.Kind)
            {
                case MouseKind.Down or MouseKind.Up:
                    Windows.Mouse.Move(to, m.X, m.Y);
                    Windows.Mouse.Press(to, m.Button switch { MouseButton.Right => 1, MouseButton.Middle => 2, MouseButton.Back => 3, MouseButton.Forward => 4, _ => 0 }, m.Kind == MouseKind.Down, m.X, m.Y, now);
                    break;
                case MouseKind.Wheel:
                    var aside = (m.Mods & KeyMods.Shift) != 0;
                    Windows.Mouse.Wheel(to, (aside ? -120 : 120) * m.WheelDelta, aside, m.X, m.Y);
                    break;
                default: Windows.Mouse.Move(to, m.X, m.Y); break;
            }
            Hold(m.Mods, false);
        });
    }
    private Native? _over1;

    internal void BeginDrag(TerminalWindow w, int edges)
    {
        var (x, y) = Windows.Mouse.Position;
        (_dragged, _drag) = (w, (edges, x, y, w.Window.Bounds));
        Keys.Release(1);
    }

    private static void Hold(KeyMods mods, bool down)
    {
        if ((mods & KeyMods.Ctrl) != 0) Native.Key(0xA2, down);
        if ((mods & KeyMods.Shift) != 0) Native.Key(0xA0, down);
        if ((mods & KeyMods.Alt) != 0) Native.Key(0xA4, down);
    }

    private void Press(KeyEvent e)
    {
        if ((Native.Focused ?? Native.Active ?? Shown().LastOrDefault()?.Window) is not { } w) return;
        var mods = e.Key == Key.BackTab ? e.Mods | KeyMods.Shift : e.Mods;
        var (key, shifted) = e.Key switch
        {
            Key.Char => KeyOf(e.Text),
            Key.Enter => (0x0D, false), Key.Escape => (0x1B, false), Key.Tab or Key.BackTab => (0x09, false), Key.Backspace => (0x08, false), Key.Delete => (0x2E, false), Key.Insert => (0x2D, false),
            Key.Up => (0x26, false), Key.Down => (0x28, false), Key.Left => (0x25, false), Key.Right => (0x27, false), Key.Home => (0x24, false), Key.End => (0x23, false), Key.PageUp => (0x21, false), Key.PageDown => (0x22, false),
            >= Key.F1 and <= Key.F12 => (0x70 + (e.Key - Key.F1), false),
            _ => (0, false),
        };
        // A letter that is on no key of that keyboard comes with the key that Windows has for them: it ends what the key before has begun.
        if (key == 0 && e.Key == Key.Char) key = 0xE7;
        if (shifted) mods |= KeyMods.Shift;
        Tell(w, () =>
        {
            Hold(mods, true);
            if (key != 0) Native.Key(key, true);
            if (e.Key == Key.Char && (mods & (KeyMods.Ctrl | KeyMods.Alt)) == 0) Native.Type(e.Text);
            if (key != 0) Native.Key(key, false);
            Hold(mods, false);
        });
    }

    /// <summary>The key that a character is on, as on an English keyboard, for shortcuts ask for keys.</summary>
    private static (int Key, bool Shifted) KeyOf(string text)
    {
        if (text.Length != 1) return (0, false);
        var c = text[0];
        // The same keys with Russian letters on them: shortcuts are the same there.
        if ("йцукенгшщзхъфывапролджэячсмитьбюё".IndexOf(char.ToLowerInvariant(c)) is >= 0 and var russian) return (KeyOf("qwertyuiop[]asdfghjkl;'zxcvbnm,.`"[russian].ToString()).Key, char.IsUpper(c));
        if (c is >= 'a' and <= 'z') return (c - 32, false);
        if (c is >= 'A' and <= 'Z') return (c, true);
        if (c is >= '0' and <= '9') return (c, false);
        if (c == ' ') return (0x20, false);
        if (")!@#$%^&*(".IndexOf(c) is >= 0 and var digit) return ('0' + digit, true);
        int[] keys = [0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xC0, 0xDB, 0xDC, 0xDD, 0xDE];
        if (";=,-./`[\\]'".IndexOf(c) is >= 0 and var plain) return (keys[plain], false);
        return ":+<_>?~{|}\"".IndexOf(c) is >= 0 and var over ? (keys[over], true) : (0, false);
    }

    // What the system has for the user: here it is made of the elements above.

    public override uint Accent => 0xFF0078D7;
    public override string[]? Pick(Native? owner, Pick what) => PickAbove?.Invoke(owner, what) ?? [];
    public override void Open(string what)
    {
        // What another program writes would go over the windows.
        var start = OperatingSystem.IsWindows() ? new System.Diagnostics.ProcessStartInfo(what) { UseShellExecute = true }
            : new(OperatingSystem.IsMacOS() ? "open" : "xdg-open", [what]) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        System.Diagnostics.Process.Start(start)?.Dispose();
    }

    internal static (SKColor Ground, SKColor Ink, SKColor Accent) Shade(bool active) =>
        IsBright ? (active ? new(0xBF, 0xCD, 0xE3) : new(0xE4, 0xE7, 0xEC), active ? SKColors.Black : new(0x60, 0x60, 0x60), Accented)
        : (active ? new(0x2A, 0x3B, 0x57) : new(0x26, 0x26, 0x2A), active ? new(0xF0, 0xF0, 0xF0) : new(0x90, 0x90, 0x90), Accented);
}
