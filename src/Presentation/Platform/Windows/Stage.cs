using Portable.Imaging;
using SkiaSharp;

namespace Portable.Windows;

/// <summary>
/// A desktop that nobody sees by itself: all its windows are drawn into one picture, and that is shown in a page of the program.
/// So an app can be worked with by somebody else than the user, on a thread of its own, while the user goes on with their work.
/// </summary>
/// <remarks>
/// The window that comes first fills the view, or is larger when that is very small or when it needs more room. What opens over it may
/// be larger than there is room as well: then everything is shown smaller, and in a terminal the part that matters.
/// </remarks>
public sealed class Stage : Host
{
    // Not every panel is as large as the windows of an app need it.
    private static readonly (int Width, int Height) Least = (800, 600), LeastCells = (80, 25);
    // Where hardly anything has room, nobody can work either.
    private static readonly (int Width, int Height) LeastFirst = (560, 400), LeastFirstCells = (40, 12);
    /// <summary>It does not get larger than so many times the least. In what is drawn even smaller nobody sees anything.</summary>
    private const int MostTimes = 3;
    private const int EveryMs = 33;

    private readonly object _lock = new();
    private readonly Timer _timer;
    private int _isDue;
    private long _shown;
    private (int Width, int Height) _view, _whole, _most;
    /// <summary>What the first window has turned out to need, and the largest of the others.</summary>
    private (int Width, int Height) _needed, _largest;
    private volatile IReadOnlyList<Screen> _screens = [];
    private Window? _first;
    private bool _isOver;

    /// <param name="width">The size of the view in points of the screen.</param>
    /// <param name="height">The same.</param>
    public Stage(int width, int height)
    {
        Desktop = new(this);
        _timer = new(_ => Show());
        Measure(width, height);
        Desktop.Open();
    }

    public Desktop Desktop { get; }
    /// <summary>Who works here, for the log.</summary>
    public string Name { get; init; } = "";
    /// <summary>What is seen of it now.</summary>
    public LivePicture Picture { get; } = new();
    /// <summary>Whether the mouse of whoever works here is drawn as well, once it has moved.</summary>
    public bool ShowsMouse { get; set { field = value; Changed(); } }
    private volatile bool _hasMoved;
    private bool HasMouse => ShowsMouse && _hasMoved;
    /// <summary>The user works here now: files are chosen and links opened as in their own windows.</summary>
    public bool IsForUser { get; set { field = value; Changed(); } }
    /// <summary>What anybody else than the user may choose files from here. With nothing of it there are no files for them.</summary>
    public Reach? Files { get; set; }
    /// <summary>Told what an app wanted to do that reaches out of here, and that is not done for anybody but the user: "open https://…".</summary>
    public event Action<string>? KeptBack;
    /// <summary>The pointer that the mouse has here now, by its number.</summary>
    public nint Cursor => Desktop.Cursor;
    /// <summary>Told from any thread when the mouse gets another one.</summary>
    public event Action? CursorChanged;
    /// <summary>In a terminal: the cell of the view that the next letter goes to. The terminal shows its own cursor there when the user works here.</summary>
    public (int X, int Y)? Caret { get; private set; }
    /// <summary>Told from any thread when that is another one.</summary>
    public event Action? CaretMoved;

    /// <summary>Those that stand here now, the uppermost first.</summary>
    public Window[] Windows => [.. Window.StandingOn(Desktop).Where(static w => w.IsVisible && !w.IsMinimized)];
    public Window? Active => Desktop.Active;
    /// <summary>The one that has all of the view.</summary>
    public Window? First { get { lock (_lock) return _first; } }
    public (int X, int Y) MouseAt => Desktop.MouseAt;

    // The view.

    private void Measure(int width, int height)
    {
        var scale = Desktop.Main.Host.Screens is { Count: > 0 } all ? all[0].Scale : 1;
        _view = (Math.Max(width, 1), Math.Max(height, 1));
        (int Width, int Height) Scaled((int Width, int Height) size) => ((int)(size.Width * scale), (int)(size.Height * scale));
        var (least, first) = Cells.On ? (LeastCells, LeastFirstCells) : (Scaled(Least), Scaled(LeastFirst));
        _most = (MostTimes * least.Width, MostTimes * least.Height);
        (int Width, int Height) Larger((int Width, int Height) one, (int Width, int Height) other) => (Math.Max(one.Width, other.Width), Math.Max(one.Height, other.Height));
        _whole = Larger(_view, Larger(first, _needed));
        if (!Cells.On)
        {
            // Where one side is too short, all is shown smaller, and the other side has room for more then. That does not go on without end.
            var share = Math.Max(_whole.Width / (double)_view.Width, _whole.Height / (double)_view.Height);
            _whole = Larger(_whole, ((int)Math.Min(_view.Width * share, _most.Width), (int)Math.Min(_view.Height * share, _most.Height)));
        }
        var size = Larger(Larger(_whole, least), _largest);
        Box whole = new(0, 0, size.Width, size.Height);
        _screens = [new(1, whole, whole, scale)];
    }

    /// <summary>
    /// Gives the first window at least so much room, in points of the desktop, for an app that does not show all of itself in less. A person would make
    /// the window larger then. Here everything is shown smaller.
    /// </summary>
    /// <returns>False when it has so much already, or gets no more.</returns>
    public bool Enlarge(int width, int height)
    {
        lock (_lock)
        {
            var before = _whole;
            _needed = (Math.Clamp(width, _needed.Width, _most.Width), Math.Clamp(height, _needed.Height, _most.Height));
            Measure(_view.Width, _view.Height);
            if (_whole == before) return false;
        }
        Fit();
        return true;
    }

    /// <summary>The first window hears how large it is now.</summary>
    private void Fit()
    {
        Window? first;
        Box place;
        lock (_lock) (first, place) = (_first, Whole);
        first?.Queue.Later(() => { if (!first.IsDestroyed) first.HostMoved(place); });
        Changed();
    }

    /// <summary>Whoever shows it has that much room for it now, in points of the screen.</summary>
    public void Resize(int width, int height)
    {
        lock (_lock)
        {
            if (_view == (width, height) || width < 1 || height < 1) return;
            Measure(width, height);
        }
        Fit();
    }

    public (int Width, int Height) View { get { lock (_lock) return _view; } }
    /// <summary>What the first window has.</summary>
    private Box Whole => Box.Of(0, 0, _whole.Width, _whole.Height);

    public override IReadOnlyList<Screen> Screens => _screens;
    public override int FrameRate => 1000 / EveryMs;
    public override bool IsDark => Desktop.Main.Host.IsDark;
    public override uint Accent => Desktop.Main.Host.Accent;
    public override bool GivesHandles => Stub.IsPossible;
    private static double Scale => Desktop.Main.Host.Screens is { Count: > 0 } all ? all[0].Scale : 1;

    public override Box FrameOf(int style, int exStyle)
    {
        if (Cells.On) return (style & WS.Maximize) != 0 ? new(0, 1, 0, 0) : new(1, 1, 1, 1);
        var edge = Math.Max(1, (int)Math.Round(Scale));
        return new(edge, (int)Math.Round(28 * Scale), edge, edge);
    }

    /// <summary>The first window has all of the view, and what opens over it stays within it if there is room.</summary>
    public override Box PlaceOf(Window window, Box wanted)
    {
        lock (_lock)
        {
            if (window == _first || _first == null && !window.HasFrame && window.Owner == null && !window.IsLayered && (window.ExStyle & (WS.NoActivate | WS.ToolWindow)) == 0) return Whole;
            if (!window.HasFrame || window.IsMaximized) return wanted;
            var all = _screens[0].Bounds;
            if (wanted.Width > all.Width || wanted.Height > all.Height)
            {
                // The desktop grows with it. What is cut off could not be reached by anybody.
                _largest = (Math.Clamp(wanted.Width, _largest.Width, Math.Max(_most.Width, _largest.Width)), Math.Clamp(wanted.Height, _largest.Height, Math.Max(_most.Height, _largest.Height)));
                Measure(_view.Width, _view.Height);
                all = _screens[0].Bounds;
            }
            var (width, height) = (Math.Min(wanted.Width, all.Width), Math.Min(wanted.Height, all.Height));
            var (right, bottom) = (width <= _view.Width ? _view.Width : all.Width, height <= _view.Height ? _view.Height : all.Height);
            return Box.Of(Math.Clamp(wanted.Left, 0, right - width), Math.Clamp(wanted.Top, 0, bottom - height), width, height);
        }
    }

    // The windows.

    public override HostWindow Create(Window window) => new StageWindow(this, window);

    internal void Came(Window window)
    {
        Box view;
        lock (_lock)
        {
            if (_first is null or { IsDestroyed: true } && window.Owner == null) _first = window;
            view = Whole;
        }
        if (window == _first) window.HostMoved(view);
        Changed();
    }

    /// <summary>Where the letters go that are typed. Only a terminal has to be told: elsewhere WPF draws it itself.</summary>
    private (Window Window, int X, int Y)? _caret;
    public override void ShowCaret(Window? window, int x, int y)
    {
        _caret = window == null ? null : (window, x, y);
        if (Cells.On) Changed();
    }

    public override void ShowCursor(Cursor cursor)
    {
        CursorChanged?.Invoke();
        if (ShowsMouse) Changed();
    }
    public override void Beep() { if (IsForUser) Desktop.Main.Host.Beep(); }
    public override void Open(string what)
    {
        if (IsForUser) Desktop.Main.Host.Open(what);
        else KeptBack?.Invoke("open " + what);
    }
    public override int? Ask(Window? owner, string text, string title, int kind) => null;
    public override string[]? Pick(Window? owner, Pick what)
    {
        // The user chooses as in the program itself. The dialog does not know this window, so it stands alone.
        if (IsForUser) return Desktop.Main.Host.Pick(null, what);
        if (Files is { } files) return PickAbove?.Invoke(owner, what with { Within = files }) ?? [];
        KeptBack?.Invoke(what.Save ? "ask where to save a file" : what.Folder ? "ask for a folder" : "ask for a file");
        return [];
    }

    // The picture.

    /// <summary>Something looks different now. The picture follows soon, and several changes make one.</summary>
    internal void Changed()
    {
        if (_isOver || Interlocked.Exchange(ref _isDue, 1) != 0) return;
        _timer.Change(Math.Clamp(EveryMs - (Environment.TickCount64 - Interlocked.Read(ref _shown)), 0, EveryMs), Timeout.Infinite);
    }

    private void Show()
    {
        Interlocked.Exchange(ref _shown, Environment.TickCount64);
        Interlocked.Exchange(ref _isDue, 0);
        var caret = Caret;
        lock (_lock)
        {
            if (_isOver) return;
            var windows = Windows;
            Array.Reverse(windows);
            if (Cells.On) Show(windows, new CellSheet(_view.Width, _view.Height));
            else Show(windows);
        }
        Picture.Tell();
        if (Caret != caret) CaretMoved?.Invoke();
    }

    /// <summary>How far the picture is smaller than the desktop, and by how many cells it is moved in a terminal.</summary>
    private (double Scale, int Left, int Top) _shows = (1, 0, 0);

    private void Show(Window[] windows)
    {
        var (right, bottom) = (_view.Width, _view.Height);
        foreach (var w in windows) (right, bottom) = (Math.Max(right, w.Bounds.Right), Math.Max(bottom, w.Bounds.Bottom));
        var scale = Math.Min(_view.Width / (double)right, _view.Height / (double)bottom);
        _shows = (scale, 0, 0);
        using var r = new SKPictureRecorder();
        var canvas = r.BeginRecording(new(0, 0, _view.Width, _view.Height));
        canvas.Scale((float)scale);
        foreach (var w in windows) (w.Host as StageWindow)?.Draw(canvas, w == Desktop.Active);
        if (HasMouse) Pointer.Draw(canvas, Desktop.MouseAt, Desktop.Real[1] >= 0x80, (float)Scale, Accent);
        Picture.Set(r.EndRecording(), null, _view.Width, _view.Height);
    }

    private void Show(Window[] windows, CellSheet view)
    {
        // A terminal has one size of letters. The window on top is what matters, and of a large one the part where somebody else than the user is at work.
        var all = _screens[0].Bounds;
        var (left, top) = (0, 0);
        static int From(int start, int end, int room, int at) => end <= room ? 0 : end - start <= room ? end - room : Math.Clamp(at - room / 2, start, end - room);
        if (windows is [.., var last])
        {
            var its = last.Bounds;
            var (mx, my) = HasMouse ? Desktop.MouseAt : (its.Left, its.Top);
            (left, top) = (From(its.Left, its.Right, view.Width, mx), From(its.Top, its.Bottom, view.Height, my));
        }
        _shows = (1, left, top);
        var whole = new CellSheet(all.Width, all.Height);
        foreach (var w in windows) (w.Host as StageWindow)?.Draw(whole, w == Desktop.Active);
        void Turn(int x, int y)
        {
            if (!whole.Bounds.Has(x, y)) return;
            ref var c = ref whole[x, y];
            (c.Ground, c.Ink) = (c.Ink.Alpha == 0 ? new SKColor(0x80, 0x80, 0x80) : c.Ink.WithAlpha(255), c.Ground.WithAlpha(255));
        }
        (int X, int Y)? caret = null;
        if (_caret is var (at, cx, cy) && !at.IsDestroyed && at == Desktop.Focused && at.Origin is var (ox, oy) && windows is [.., var highest] && highest == at.Root) caret = (ox + cx, oy + cy);
        Caret = caret is var (x, y) && view.Bounds.Has(x - left, y - top) ? (x - left, y - top) : null;
        // The user has the cursor of the terminal for that.
        if (caret is var (tx, ty) && !IsForUser) Turn(tx, ty);
        if (HasMouse) Turn(Desktop.MouseAt.X, Desktop.MouseAt.Y);
        view.Put(whole, -left, -top, view.Bounds);
        Picture.Set(null, view, _view.Width, _view.Height);
    }

    /// <summary>The point of the desktop that is seen at this one of the view.</summary>
    public (int X, int Y) FromView(double x, double y)
    {
        lock (_lock) return Cells.On ? ((int)Math.Floor(x) + _shows.Left, (int)Math.Floor(y) + _shows.Top) : ((int)(x / _shows.Scale), (int)(y / _shows.Scale));
    }

    // The mouse and the keyboard. It may be told from any thread, and nobody waits until it is done.

    private StageWindow? _dragged;
    private (int Edges, int X, int Y, Box From) _drag;
    private Window? _over;
    /// <summary>By how much the clock of the presses goes ahead. A press that belongs to none before it is told that way: WPF counts clicks by their times.</summary>
    private int _ahead;

    private Window? At(int x, int y) => Windows.FirstOrDefault(w => (w.ExStyle & WS.Transparent) == 0 && w.Bounds.Has(x, y));
    private static void Tell(Window window, Action what) => window.Queue.Later(() => { if (!window.IsDestroyed) what(); });

    /// <summary>The mouse moves to this point.</summary>
    public void MoveMouse(int x, int y) => Hear(x, y, static (w, x, y) => Mouse.Move(w, x, y));

    /// <summary>A button of the mouse goes down or up: 0 left, 1 right, 2 middle, 3 and 4 at the side.</summary>
    /// <param name="isNew">It has nothing to do with the click before, however soon it comes after that.</param>
    public void PressMouse(int button, bool down, int x, int y, bool isNew = false)
    {
        if (isNew) _ahead += Metrics.DoubleClickTime + 1;
        var now = MessageQueue.Now + _ahead;
        if (_dragged != null && !down) { _dragged = null; return; }
        if (down && Desktop.Captured == null && At(x, y) is { Host: StageWindow it } w && it.PartAt(x, y) is var part and not 0)
        {
            if (button != 0) return;
            if (!w.IsEnabled) { Tell(w, w.HostActivated); return; }
            Tell(w, () => w.Activate());
            if (part == StageWindow.CloseButton) w.Post(WM.SysCommand, SC.Close, 0);
            else if (part > 0 && !w.IsMaximized) (_dragged, _drag) = (it, (part, x, y, w.Bounds));
            return;
        }
        Hear(x, y, (w, x, y) =>
        {
            // A window that waits for another shows that one, as everywhere.
            if (down && !w.IsEnabled) { w.HostActivated(); return; }
            Mouse.Move(w, x, y);
            Mouse.Press(w, button, down, x, y, now);
            Changed();
        });
    }

    public void TurnWheel(int by, bool sideways, int x, int y) => Hear(x, y, (w, x, y) => Mouse.Wheel(w, by, sideways, x, y));

    /// <summary>The mouse is somewhere else now.</summary>
    public void LeaveMouse()
    {
        if (_over is not { } last) return;
        _over = null;
        Tell(last, () => Mouse.Leave(last));
    }

    private void Hear(int x, int y, Action<Window, int, int> what)
    {
        if (_dragged is { } dragged)
        {
            dragged.Drag(_drag.Edges, _drag.From, x - _drag.X, y - _drag.Y, _screens[0].Bounds);
            return;
        }
        if ((Desktop.Captured ?? At(x, y)) is not { } to) { LeaveMouse(); return; }
        if (_over != null && _over != to && _over is var old) Tell(old, () => Mouse.Leave(old));
        _over = to;
        Tell(to, () =>
        {
            what(to, x, y);
            _hasMoved = true;
            if (ShowsMouse) Changed();
        });
    }

    /// <summary>A key goes down or up, by its number in Windows.</summary>
    public void PressKey(int key, bool down)
    {
        // On a keyboard Shift, Ctrl and Alt are always the left or the right one, and programs ask for these.
        key = key switch { 0x10 => 0xA0, 0x11 => 0xA2, 0x12 => 0xA4, _ => key };
        if ((Desktop.Focused ?? Desktop.Active) is { } w) Tell(w, () => Window.Key(key, down));
    }

    /// <summary>What a key writes. It comes after the key itself.</summary>
    public void Type(string text)
    {
        if ((Desktop.Focused ?? Desktop.Active) is { } w) Tell(w, () => Window.Type(text));
    }

    /// <summary>Lets go all keys and buttons that are down: whoever held them is gone.</summary>
    public void LetGo()
    {
        _dragged = null;
        for (var k = 1; k < 255; k++)
            if ((Desktop.Real[k] & 0x80) != 0 && k is not (0x10 or 0x11 or 0x12))
            {
                if (k is 1 or 2 or 4 or 5 or 6) PressMouse(k switch { 1 => 0, 2 => 1, 4 => 2, 5 => 3, _ => 4 }, false, Desktop.MouseAt.X, Desktop.MouseAt.Y);
                else PressKey(k, false);
            }
    }

    internal void BeginDrag(StageWindow w, int edges)
    {
        var (x, y) = Desktop.MouseAt;
        (_dragged, _drag) = (w, (edges, x, y, w.Window.Bounds));
        Keys.Release(1);
    }

    /// <summary>Nothing is drawn any more, and no app is at home here.</summary>
    public void End()
    {
        lock (_lock)
        {
            if (_isOver) return;
            _isOver = true;
        }
        _timer.Dispose();
        Desktop.Close();
    }
}

/// <summary>One window of a stage, with the frame that a desktop would give it.</summary>
internal sealed class StageWindow(Stage stage, Window window) : HostWindow
{
    private volatile SKPicture? _content;
    private volatile CellSheet? _cells;

    public Window Window { get; } = window;
    public override nint Handle { get; } = Stub.Make();

    public override void Draw(SKPicture content) { _content = content; stage.Changed(); }
    public override void Draw(CellSheet content) { _cells = content; stage.Changed(); }
    public override void SetBounds(Box bounds) => stage.Changed();
    public override void Show(bool activate) => stage.Came(Window);
    public override void Hide() => stage.Changed();
    public override void Close()
    {
        stage.Changed();
        Stub.Drop(Handle);
    }
    public override void Activate() => stage.Changed();
    public override void ToFront() => stage.Changed();
    public override void ToBack() => stage.Changed();
    public override void SetTopmost(bool on) => stage.Changed();
    public override void SetState(int state)
    {
        // There is no place for icons: the window comes back at once.
        if (state == 1) Window.Queue.Later(() => { if (!Window.IsDestroyed) Window.Show(SW.Restore); });
        stage.Changed();
    }
    public override void UpdateStyle() => stage.Changed();
    public override void UpdateText() => stage.Changed();
    public override void SetRegion(Region? region) => stage.Changed();
    public override void DragMove() => stage.BeginDrag(this, Title);
    public override void DragSize(int edge) => stage.BeginDrag(this, edge switch { 1 => 1, 2 => 2, 3 => 4, 4 => 5, 5 => 6, 6 => 8, 7 => 9, _ => 10 });

    // The frame. Its edges are numbered by bits, so that a corner is two of them.

    public const int Left = 1, Right = 2, Top = 4, Bottom = 8, Title = 16, CloseButton = 33;

    private bool HasClose => (Window.Style & WS.SystemMenu) != 0;

    /// <summary>What the mouse is on: 0 for the inside.</summary>
    public int PartAt(int x, int y)
    {
        if (!Window.HasFrame) return 0;
        var (b, f) = (Window.Bounds, stage.FrameOf(Window.Style, Window.ExStyle));
        if (y < b.Top + f.Top) return !HasClose ? Title : Cells.On ? x >= b.Right - 4 && x < b.Right - 1 ? CloseButton : Title : x >= b.Right - f.Top ? CloseButton : Title;
        if (Window.IsMaximized) return 0;
        var near = Cells.On ? 1 : 4 * f.Left;
        var isOnEdge = x < b.Left + f.Left || x >= b.Right - f.Right || y >= b.Bottom - f.Bottom;
        if (!isOnEdge) return 0;
        if ((Window.Style & WS.SizeBox) == 0) return -1;
        return (x < b.Left + near ? Left : x >= b.Right - near ? Right : 0) | (y >= b.Bottom - near ? Bottom : 0);
    }

    public void Drag(int edges, Box from, int x, int y, Box screen)
    {
        var (least, low) = Cells.On ? (12, 3) : (120, 60);
        var b = edges == Title ? from.Move(x, y) : new Box(
            (edges & Left) != 0 ? Math.Min(from.Left + x, from.Right - least) : from.Left, (edges & Top) != 0 ? Math.Min(from.Top + y, from.Bottom - low) : from.Top,
            (edges & Right) != 0 ? Math.Max(from.Right + x, from.Left + least) : from.Right, (edges & Bottom) != 0 ? Math.Max(from.Bottom + y, from.Top + low) : from.Bottom);
        if (edges == Title) b = b.Move(Math.Clamp(b.Left, 0, Math.Max(0, screen.Width - b.Width)) - b.Left, Math.Clamp(b.Top, 0, Math.Max(0, screen.Height - b.Height)) - b.Top);
        Window.Queue.Later(() => { if (!Window.IsDestroyed) Window.HostMoved(b); });
        stage.Changed();
    }

    /// <summary>A colour of the system, as the program wears it now.</summary>
    private static SKColor Of(int what) => Metrics.Color(what) is var c ? new((byte)c, (byte)(c >> 8), (byte)(c >> 16)) : default;

    public void Draw(SKCanvas canvas, bool isActive)
    {
        var b = Window.Bounds;
        if (b.Width <= 0 || b.Height <= 0) return;
        canvas.Save();
        canvas.Translate(b.Left, b.Top);
        if (Window.Region is { } region) canvas.ClipPath(region.Shape, antialias: true);
        if (!Window.HasFrame)
        {
            canvas.ClipRect(new(0, 0, b.Width, b.Height));
            if (_content is { } all) canvas.DrawPicture(all);
            canvas.Restore();
            return;
        }
        var f = stage.FrameOf(Window.Style, Window.ExStyle);
        using var paint = new SKPaint { Color = Of(15) };
        canvas.DrawRect(0, 0, b.Width, b.Height, paint);
        paint.Color = isActive ? Of(18) : Of(17);
        using (var font = new SKFont(Letters.Value, f.Top * .45f))
        {
            var room = b.Width - f.Top * 1.4f;
            var text = Window.Text;
            while (text.Length > 1 && font.MeasureText(text) > room) text = text[..^Math.Min(text.Length - 1, 2)] + "…";
            canvas.DrawText(text, f.Top * .35f, f.Top * .66f, font, paint);
        }
        paint.IsStroke = true;
        paint.StrokeWidth = f.Left;
        if (HasClose)
        {
            var (x, y, half) = (b.Width - f.Top / 2f, f.Top / 2f, f.Top * .16f);
            paint.IsAntialias = true;
            canvas.DrawLine(x - half, y - half, x + half, y + half, paint);
            canvas.DrawLine(x + half, y - half, x - half, y + half, paint);
            paint.IsAntialias = false;
        }
        paint.Color = Of(16);
        canvas.DrawRect(f.Left / 2f, f.Left / 2f, b.Width - f.Left, b.Height - f.Left, paint);
        canvas.ClipRect(new(f.Left, f.Top, b.Width - f.Right, b.Height - f.Bottom));
        canvas.Translate(f.Left, f.Top);
        if (_content is { } inside) canvas.DrawPicture(inside);
        canvas.Restore();
    }

    private static readonly Lazy<SKTypeface> Letters = new(static () => Fonts.FontSet.System.Find("Segoe UI")?.Matching(400, 5, 0).FirstOrDefault()?.Face.Typeface ?? SKTypeface.Default);

    public void Draw(CellSheet sheet, bool isActive)
    {
        var b = Window.Bounds;
        if (!Window.HasFrame)
        {
            if (_cells is { } all) sheet.Put(all, b.Left, b.Top, b);
            return;
        }
        var (ground, ink) = (Cells.ColorOf(isActive ? new(0xBF, 0xCD, 0xE3) : new(0xE4, 0xE7, 0xEC)), Cells.ColorOf(isActive ? SKColors.Black : new(0x60, 0x60, 0x60)));
        var isWhole = Window.IsMaximized;
        if (_cells is { } inside) sheet.Put(inside, b.Left + (isWhole ? 0 : 1), b.Top + 1, isWhole ? b : new(b.Left + 1, b.Top + 1, b.Right - 1, b.Bottom - 1));
        void Put(int x, int y, int sign, int width = 1, CellLook look = 0, bool isLine = false)
        {
            if (!sheet.Bounds.Has(x, y) || !sheet.Bounds.Has(x + width - 1, y)) return;
            if (!isLine) for (var i = 0; i < width; i++) sheet.Fill(x + i, y, ground);
            else if (Math.Clamp(x, b.Left + 1, Math.Max(b.Left + 1, b.Right - 2)) is var near && Math.Clamp(y, b.Top + 1, Math.Max(b.Top + 1, b.Bottom - 2)) is var below && sheet.Bounds.Has(near, below)) sheet.Fill(x, y, sheet[near, below].Ground.WithAlpha(255));
            sheet.Write(x, y, sign, width, ink, look);
        }
        for (var x = b.Left; x < b.Right; x++) Put(x, b.Top, ' ');
        if (!isWhole)
        {
            for (var y = b.Top + 1; y < b.Bottom - 1; y++) { Put(b.Left, y, '│', isLine: true); Put(b.Right - 1, y, '│', isLine: true); }
            for (var x = b.Left; x < b.Right; x++) Put(x, b.Bottom - 1, x == b.Left ? '└' : x == b.Right - 1 ? '┘' : '─', isLine: true);
        }
        var at = b.Left + 1;
        foreach (var r in Window.Text.EnumerateRunes())
        {
            var width = Cells.WidthOf(r.Value);
            if (at + width > b.Right - (HasClose ? 4 : 1)) break;
            if (width == 0) continue;
            Put(at, b.Top, r.Value, width, isActive ? CellLook.Bold : 0);
            at += width;
        }
        if (HasClose) Put(b.Right - 3, b.Top, '×', 1, CellLook.Bold);
    }
}

/// <summary>The mouse of whoever works on a stage.</summary>
internal static class Pointer
{
    private static readonly SKPath Shape = SKPath.ParseSvgPathData("M0,0 L0,17 L4,13.2 L6.6,19.2 L9.2,18.1 L6.7,12.2 L12.2,12.2 Z");

    public static void Draw(SKCanvas canvas, (int X, int Y) at, bool isDown, float scale, uint accent)
    {
        canvas.Save();
        canvas.Translate(at.X, at.Y);
        canvas.Scale(scale);
        using var paint = new SKPaint { IsAntialias = true, Color = new(accent) };
        if (isDown)
        {
            paint.Color = paint.Color.WithAlpha(90);
            canvas.DrawCircle(0, 0, 14, paint);
            paint.Color = new(accent);
        }
        canvas.DrawPath(Shape, paint);
        (paint.IsStroke, paint.StrokeWidth, paint.Color) = (true, 1.2f, SKColors.White);
        canvas.DrawPath(Shape, paint);
        canvas.Restore();
    }
}
