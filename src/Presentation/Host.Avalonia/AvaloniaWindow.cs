using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Native = Portable.Windows.Window;

namespace Portable.Windows.On;

/// <summary>One real window. What the windows above ask for comes from their thread and is done on the one of Avalonia; what the user does goes back the same way.</summary>
internal sealed class AvaloniaWindow : HostWindow
{
    private readonly AvaloniaHost _host;
    private Box _bounds;
    private int _waiting;
    private bool _closing, _opened;
    private PointerPressedEventArgs? _pressed;
    /// <summary>The mouse was pressed in this window, and the program moves the window since then: it goes with the mouse.</summary>
    private bool _isPressed, _isCarried;

    public Native Window { get; }
    public global::Avalonia.Controls.Window Real { get; private set; } = null!;
    public bool IsActive => Real.IsActive;

    /// <summary>A popup: without a frame, over its owner, and the keyboard stays where it is.</summary>
    private bool IsPopup => (Window.ExStyle & (WS.NoActivate | WS.ToolWindow)) != 0 && (Window.Style & WS.Caption) != WS.Caption;

    public AvaloniaWindow(AvaloniaHost host, Native window)
    {
        (_host, Window) = (host, window);
        AvaloniaHost.Do(() =>
        {
            try { Make(); }
            finally { _made.TrySetResult(Real?.TryGetPlatformHandle()?.Handle ?? 0); }
        });
    }

    private readonly TaskCompletionSource<nint> _made = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public override nint Handle => _made.Task.Result;

    /// <summary>Tells the window above, on its thread.</summary>
    private void Tell(Action what) => Window.Queue.Later(() => { if (!Window.IsDestroyed) what(); });

    private void Make()
    {
        var w = new global::Avalonia.Controls.Window
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            SizeToContent = SizeToContent.Manual,
            Content = new Canvas(),
            Background = Window.IsLayered ? Brushes.Transparent : Brushes.White,
            Title = Window.Text,
            Cursor = _host.CursorNow,
            MinWidth = 1, MinHeight = 1,
        };
        if (Window.IsLayered) w.TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Real = w;
        Style();
        if (OperatingSystem.IsWindows() && IsPopup)
            Win32Properties.AddWindowStylesCallback(w, static (style, ex) => (style, ex | WS.NoActivate));

        if (OperatingSystem.IsWindows() && Window.IsLayered) Win32Properties.AddWndProcHookCallback(w, LetThrough);

        if (OperatingSystem.IsLinux() && IsPopup) X11.LeaveAlone(w.TryGetPlatformHandle());

        w.Opened += (_, _) => Opened();
        w.PositionChanged += (_, _) => Placed();
        w.Resized += (_, _) => { _isSizing = false; Placed(); };
        w.PropertyChanged += (_, e) => { if (e.Property == global::Avalonia.Controls.Window.WindowStateProperty) Placed(); };
        w.Activated += (_, _) =>
        {
            if ((Window.ExStyle & WS.NoActivate) == 0) Tell(Window.HostActivated);
        };
        // Another window of ours may take over in a moment, and a popup is none to take over. On Linux the focus may be taken from one
        // window some time before the other one gets it, and who has pressed the mouse on that one must not lose it.
        w.Deactivated += (_, _) => global::Avalonia.Threading.DispatcherTimer.RunOnce(() => { if (!_host.IsOneActive) Tell(() => { Keys.ReleaseAll(); Window.HostDeactivated(); }); },
            TimeSpan.FromMilliseconds(OperatingSystem.IsLinux() ? 120 : 1), global::Avalonia.Threading.DispatcherPriority.Background);
        w.Closing += (_, e) =>
        {
            // A window is asked too when its owner is to close, and its no would count for both. WPF decides that for the owner and takes the others along.
            if (_closing || e.CloseReason == WindowCloseReason.OwnerWindowClosing) return;
            e.Cancel = true;
            Tell(() => { if (Window.IsEnabled) Window.Post(WM.SysCommand, SC.Close, 0); });
        };
        w.Closed += (_, _) => _host.Forget(this);

        const RoutingStrategies way = RoutingStrategies.Tunnel;
        w.AddHandler(InputElement.PointerMovedEvent, (_, e) => { var (x, y) = At(e); Tell(() => Mouse.Move(Window, x, y)); }, way);
        void Press(PointerEventArgs e, bool isDown)
        {
            if (ButtonOf(e.GetCurrentPoint(w).Properties.PointerUpdateKind) is not { } b) return;
            var ((x, y), now) = (At(e), MessageQueue.Now);
            Tell(() => Mouse.Press(Window, b, isDown, x, y, now));
        }
        w.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            (_pressed, _isPressed, _isCarried) = (e, true, false);
            Press(e, true);
        }, way);
        w.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            Press(e, false);
            (_isPressed, _isCarried) = (false, false);
        }, way);
        w.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) =>
        {
            var (x, y) = At(e);
            if (e.Delta.Y != 0) Tell(() => Mouse.Wheel(Window, (int)Math.Round(e.Delta.Y * 120), false, x, y));
            if (e.Delta.X != 0) Tell(() => Mouse.Wheel(Window, -(int)Math.Round(e.Delta.X * 120), true, x, y));
        }, way);
        w.PointerExited += (_, _) => Tell(() => Mouse.Leave(Window));
        w.AddHandler(InputElement.KeyDownEvent, (_, e) => { if (VirtualKeys.Of(e.Key) is > 0 and var k) Tell(() => Native.Key(k, true)); }, way);
        w.AddHandler(InputElement.KeyUpEvent, (_, e) => { if (VirtualKeys.Of(e.Key) is > 0 and var k) Tell(() => Native.Key(k, false)); }, way);
        w.AddHandler(InputElement.TextInputEvent, (_, e) => { if (e.Text is { Length: > 0 } t) Tell(() => Native.Type(t)); }, way);
    }

    private static int? ButtonOf(PointerUpdateKind kind) => kind switch
    {
        PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased => 0,
        PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => 1,
        PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => 2,
        PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton1Released => 3,
        PointerUpdateKind.XButton2Pressed or PointerUpdateKind.XButton2Released => 4,
        _ => null,
    };
    private (int, int) At(PointerEventArgs e)
    {
        if (_isCarried && Pointer.Now() is { } now) return now;
        var p = Real.PointToScreen(e.GetPosition(Real));
        return (p.X, p.Y);
    }

    // The place. Ours counts the frame in, the one of Avalonia has its size without it.

    private double Scale => _opened ? Real.RenderScaling : Screen.Of(_bounds).Scale;

    public override void SetBounds(Box bounds)
    {
        Interlocked.Increment(ref _waiting);
        Interlocked.Increment(ref _asked);
        AvaloniaHost.Do(() =>
        {
            if (_isPressed && (bounds.Left, bounds.Top) != (_bounds.Left, _bounds.Top)) _isCarried = true;
            _bounds = bounds;
            if (Interlocked.Decrement(ref _waiting) == 0) Place();
        });
    }

    private void Place()
    {
        if (Real.WindowState is WindowState.Maximized or WindowState.FullScreen) return;
        var f = Window.HasFrame ? _host.FrameOf(Window.Style, Window.ExStyle) : default;
        var (width, height) = (Math.Max(1, _bounds.Width - f.Left - f.Right), Math.Max(1, _bounds.Height - f.Top - f.Bottom));
        var (left, top) = Window.HasOwnTitle ? _edge : default;
        Real.Position = new(_bounds.Left - left, _bounds.Top - top);
        (Real.Width, Real.Height) = (width / Scale, height / Scale);
        _isSizing = Math.Abs(Real.ClientSize.Width * Scale - width) > 1 || Math.Abs(Real.ClientSize.Height * Scale - height) > 1;
        if (!OperatingSystem.IsLinux() || !_opened || IsPopup) return;
        // The manager of the windows may keep a window where it was, so that it stays on the screen. Nothing changes then, and nothing is told.
        // Without a look at it the mouse would be taken for somewhere else in the window from now on.
        _look?.Dispose();
        _look = global::Avalonia.Threading.DispatcherTimer.RunOnce(Placed, TimeSpan.FromMilliseconds(250));
    }
    private IDisposable? _look;

    /// <summary>On Linux a new size comes some time after it was asked for. Until then the window tells the old one, which nobody wants to have.</summary>
    private bool _isSizing;

    /// <summary>
    /// From the corner of the real window to that of its inside, when the program draws the title. Windows keeps edges around such a
    /// window that nobody sees, and the user takes it by them. They are none of what the window above calls its place.
    /// </summary>
    private (int Left, int Top) _edge;

    private (int Left, int Top) EdgeNow()
    {
        var corner = Real.PointToScreen(default);
        return (corner.X - Real.Position.X, corner.Y - Real.Position.Y);
    }

    private Box Now()
    {
        var f = Window.HasFrame ? _host.FrameOf(Window.Style, Window.ExStyle) : default;
        var (width, height) = ((int)Math.Round(Real.ClientSize.Width * Scale), (int)Math.Round(Real.ClientSize.Height * Scale));
        var corner = Window.HasOwnTitle ? Real.PointToScreen(default) : Real.Position;
        return _isSizing ? Box.Of(corner.X, corner.Y, _bounds.Width, _bounds.Height) : Box.Of(corner.X, corner.Y, width + f.Left + f.Right, height + f.Top + f.Bottom);
    }

    private void Placed()
    {
        if (!_opened || _closing || Volatile.Read(ref _waiting) != 0) return;
        LookAtFrame();
        var now = Now();
        var state = Real.WindowState switch { WindowState.Minimized => 1, WindowState.Maximized or WindowState.FullScreen => 2, _ => 0 };
        if (state == 1) now = _bounds;
        if (now == _bounds && state == _state) return;
        // On Linux a window that is no longer as large as the screen tells so before it has its size again. Whoever hears of the old size
        // with that would ask for it, and the window would stay that large.
        if (OperatingSystem.IsLinux() && (_state, state) == (2, 0) && (now.Width, now.Height) == (_bounds.Width, _bounds.Height) && !_isLate)
        {
            _late?.Dispose();
            _late = global::Avalonia.Threading.DispatcherTimer.RunOnce(() => { _isLate = true; Placed(); _isLate = false; }, TimeSpan.FromMilliseconds(150));
            return;
        }
        (_bounds, _state) = (now, state);
        // What was asked for meanwhile counts more than what was there before.
        var asked = Volatile.Read(ref _asked);
        Tell(() => { if (asked == Volatile.Read(ref _asked)) Window.HostState(state, now); });
    }
    private int _state, _asked;
    private IDisposable? _late;
    private bool _isLate;

    private void Opened()
    {
        _opened = true;
        // Only a window that is seen has these edges, and it was put in its place without them.
        if (Window.HasOwnTitle && Real.WindowState == WindowState.Normal && EdgeNow() is var edge && edge != _edge)
        {
            _edge = edge;
            Place();
        }
        Placed();
    }

    public void Framed() { if (Window.HasFrame) Tell(Window.HostFramed); }

    /// <summary>On Linux the frame comes after the window, and with some window managers there is none.</summary>
    private void LookAtFrame()
    {
        if (!Window.HasFrame || Real.WindowState != WindowState.Normal) return;
        var corner = Real.PointToScreen(default);
        var (left, top) = (corner.X - Real.Position.X, corner.Y - Real.Position.Y);
        var (right, below) = (0, 0);
        if (Real.FrameSize is { } size)
        {
            var client = Real.ClientSize;
            (right, below) = ((int)Math.Round((size.Width - client.Width) * Scale) - left, (int)Math.Round((size.Height - client.Height) * Scale) - top);
        }
        else if (!OperatingSystem.IsLinux() || left != 0 || top != 0) return;
        if (left >= 0 && top >= 0 && right >= 0 && below >= 0) _host.KnowFrame(new(left, top, right, below));
    }

    // What the windows above ask for.

    public override void Show(bool activate) => AvaloniaHost.Do(() =>
    {
        Real.ShowActivated = activate;
        if (Real.IsVisible) { if (activate) Real.Activate(); return; }
        // A list beside the text that is written, for example. It is no popup for WPF, but the manager of the windows would put it anywhere.
        if (OperatingSystem.IsLinux() && !activate && !Window.HasFrame && Window.Owner != null) X11.LeaveAlone(Real.TryGetPlatformHandle());
        if (OwnerWindow is { IsVisible: true } o) Real.Show(o);
        else Real.Show();
    });
    private global::Avalonia.Controls.Window? OwnerWindow => (Window.Owner?.Host as AvaloniaWindow)?.Real;

    /// <summary>A window that belongs to another one now is shown again, for only then the system learns of it.</summary>
    public override void SetOwner(Window? owner) => AvaloniaHost.Do(() =>
    {
        if (_closing || IsPopup || !Real.IsVisible || Real.Owner == OwnerWindow) return;
        Real.Hide();
        Show(false);
    });

    public override void Hide() => AvaloniaHost.Do(() => { if (!_closing) Real.Hide(); });
    public override void Close() => AvaloniaHost.Do(() =>
    {
        _closing = true;
        Real.Close();
        _host.Forget(this);
    });
    public override void Activate() => AvaloniaHost.Do(() => { if (Real.IsVisible && !Real.IsActive) Real.Activate(); });
    public override void SetTopmost(bool on) => AvaloniaHost.Do(() => Real.Topmost = on || IsPopup);
    public override void ToFront() => AvaloniaHost.Do(() => { if (Real.IsVisible && !IsPopup && Window.Owner == null) Real.Activate(); });
    public override void SetState(int state) => AvaloniaHost.Do(() =>
    {
        _state = state;
        Real.WindowState = state switch { 1 => WindowState.Minimized, 2 => WindowState.Maximized, _ => WindowState.Normal };
    });
    public override void UpdateStyle() => AvaloniaHost.Do(Style);
    public override void UpdateText() => AvaloniaHost.Do(() => Real.Title = Window.Text);
    public override void SetIcon(SKImage? icon) => AvaloniaHost.Do(() => Real.Icon = icon == null ? null : new(AvaloniaHost.Of(icon)));
    public void ShowCursor(global::Avalonia.Input.Cursor c) => Real.Cursor = c;

    private void Style()
    {
        // A title that the program draws. Windows keeps its shadow, its round corners and what it does at the edges of the screen.
        // macOS keeps its three buttons, if the program has left room for them, or else only the edges. On Linux the program draws the edges as well.
        var isMac = OperatingSystem.IsMacOS() && Window.HasOwnTitle;
        var hasButtons = isMac && Window.HasGlassTitle;
        var isExtended = hasButtons || OperatingSystem.IsWindows() && Window.HasOwnTitle;
        Real.ExtendClientAreaToDecorationsHint = isExtended;
        Real.WindowDecorations = Window.HasFrame || hasButtons ? WindowDecorations.Full : isExtended || isMac ? WindowDecorations.BorderOnly : WindowDecorations.None;
        if (OperatingSystem.IsLinux() && Window.HasOwnTitle) X11.DrawsFrame(Real.TryGetPlatformHandle());
        Real.CanResize = (Window.Style & WS.SizeBox) != 0;
        Real.CanMinimize = (Window.Style & WS.MinimizeBox) != 0;
        Real.CanMaximize = (Window.Style & WS.MaximizeBox) != 0;
        Real.ShowInTaskbar = !IsPopup && ((Window.ExStyle & WS.AppWindow) != 0 || Window.Owner == null && (Window.ExStyle & WS.ToolWindow) == 0);
        Real.Topmost = (Window.ExStyle & WS.Topmost) != 0 || IsPopup;
    }

    public override void DragMove() => Drag(e => Real.BeginMoveDrag(e));
    public override void DragSize(int edge) => Drag(e => Real.BeginResizeDrag(edge switch
    {
        1 => WindowEdge.West, 2 => WindowEdge.East, 3 => WindowEdge.North, 4 => WindowEdge.NorthWest, 5 => WindowEdge.NorthEast, 6 => WindowEdge.South, 7 => WindowEdge.SouthWest, _ => WindowEdge.SouthEast,
    }, e));
    private void Drag(Action<PointerPressedEventArgs> begin) => AvaloniaHost.Do(() =>
    {
        if (_pressed is not { } e) return;
        _pressed = null;
        begin(e);
        // The system keeps the mouse until the button is up, and nobody hears of that.
        Tell(() => Keys.Release(1));
    });

    public override void Draw(SKPicture content) => AvaloniaHost.Do(() =>
    {
        ((Canvas)Real.Content!).Show(content);
        if (!Window.IsLayered || _closing) return;
        var solid = new Solid(content, _bounds.Width, _bounds.Height);
        if (solid.IsSameAs(_solid)) return;
        _solid = solid;
        if (OperatingSystem.IsLinux()) X11.Shape(Real.TryGetPlatformHandle(), solid);
    });

    // The mouse goes through where a window with transparent places has nothing.

    private Solid? _solid;

    private nint LetThrough(nint window, uint message, nint w, nint l, ref bool handled)
    {
        const uint hitTest = 0x84;
        if (message != hitTest || _solid is not { } solid) return 0;
        var (x, y) = ((short)(l & 0xFFFF), (short)(l >> 16 & 0xFFFF));
        if (solid.At(x - Real.Position.X, y - Real.Position.Y)) return 0;
        handled = true;
        return -1; // the next window below, of ours
    }

    /// <summary>Shows the picture that was drawn last, point by point.</summary>
    private sealed class Canvas : Control
    {
        private SKPicture? _picture;

        public void Show(SKPicture picture)
        {
            _picture = picture;
            InvalidateVisual();
        }
        public override void Render(DrawingContext context)
        {
            if (_picture != null) context.Custom(new Drawing(_picture, new(Bounds.Size), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));
        }
    }

    private sealed class Drawing(SKPicture picture, Rect bounds, double scale) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            canvas.Save();
            canvas.Scale((float)(1 / scale));
            canvas.DrawPicture(picture);
            canvas.Restore();
        }
    }
}
