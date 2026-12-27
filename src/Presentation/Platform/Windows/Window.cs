using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Portable.Windows;

public delegate nint WindowProc(nint window, int message, nint w, nint l);

/// <summary>A rectangle in points of the screen.</summary>
public readonly record struct Box(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public static Box Of(int x, int y, int width, int height) => new(x, y, x + width, y + height);
    public Box Move(int x, int y) => new(Left + x, Top + y, Right + x, Bottom + y);
    public bool Has(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
    public bool Meets(Box b) => b.Left < Right && Left < b.Right && b.Top < Bottom && Top < b.Bottom;
}

/// <summary>
/// A window as the code above knows it from Windows: a number, a procedure that gets messages, styles, a place.
/// A window that stands by itself gets a real one from the host once it is shown; all others live here only.
/// </summary>
public sealed unsafe partial class Window
{
    public static readonly object Lock = new();
    private static readonly ConcurrentDictionary<nint, Window> All = [];
    /// <summary>Those on the same desktop that stand by themselves, the uppermost first.</summary>
    private List<Window> Order => Queue.Desktop.Order;
    private static long _last = 0x10010;

    /// <summary>The number of the real window where the system has such numbers, for an app may call Windows itself with it.</summary>
    public nint Handle { get; private set; }
    public MessageQueue Queue { get; }
    public WindowClass Class { get; }
    public string Text { get; set; }
    public int Style { get; set; }
    public int ExStyle { get; set; }
    public Window? Parent { get; private set; }
    public Window? Owner { get; private set; }
    public bool IsMessageOnly { get; }
    public bool IsDestroyed { get; private set; }
    public Box Bounds { get; private set; }
    public nint UserData { get; set; }
    public Delegate? ProcedureGiven { get; private set; }
    public WindowProc Procedure { get; private set; }
    public Dictionary<string, nint> Props { get; } = [];
    public HostWindow? Host { get; private set; }
    /// <summary>The last content that was drawn for it.</summary>
    public SKPicture? Content { get; private set; }
    /// <summary>The same on a screen made of cells.</summary>
    public CellSheet? Sheet { get; private set; }

    public bool IsChild => (Style & WS.Child) != 0;
    public bool IsVisible => (Style & WS.Visible) != 0 && (Parent == null || Parent.IsVisible);
    public bool IsEnabled => (Style & WS.Disabled) == 0;
    public bool IsMinimized => (Style & WS.Minimize) != 0;
    public bool IsMaximized => (Style & WS.Maximize) != 0;
    public bool IsLayered => (ExStyle & WS.Layered) != 0;
    public bool HasFrame => !IsChild && !IsLayered && (Style & WS.Caption) == WS.Caption && !NoFrame;
    /// <summary>The program draws the frame itself, as it can say when Windows asks for the size of the inside.</summary>
    public bool NoFrame { get; private set; }
    /// <summary>A window with a title that the program draws. The system still moves it, sizes it and gives it a shadow.</summary>
    public bool HasOwnTitle => NoFrame && !IsChild && !IsLayered && (Style & WS.Caption) == WS.Caption;
    /// <summary>The glass of the frame reaches into the inside from above. The buttons of the system are seen on it, also when the program draws the title.</summary>
    public bool HasGlassTitle { get; private set; }

    public void SetGlass(int top)
    {
        if (HasGlassTitle == top > 0) return;
        HasGlassTitle = top > 0;
        Host?.UpdateStyle();
    }

    private Window(nint handle, WindowClass c, string text, int style, int exStyle, Box bounds, Window? parent, Window? owner, bool messageOnly)
    {
        (Handle, Queue, Class, Text, Style, ExStyle, Bounds, Parent, Owner, IsMessageOnly) = (handle, MessageQueue.Current, c, text, style, exStyle, bounds, parent, owner, messageOnly);
        (Procedure, ProcedureGiven) = (c.Procedure, c.ProcedureGiven);
    }

    public static Window? Find(nint handle) => handle != 0 && All.TryGetValue(handle, out var w) ? w : null;
    public static IEnumerable<Window> Everyone => All.Values;

    public const int MessageOnly = -3, UseDefault = unchecked((int)0x80000000);

    public static Window? Create(string className, string? text, int style, int exStyle, int x, int y, int width, int height, nint parent)
    {
        var c = WindowClass.Find(className);
        if (c == null) return null;
        var over = Find(parent);
        var child = (style & WS.Child) != 0;
        if (!child && parent != MessageOnly)
        {
            var area = Screen.Primary.Work;
            if (width == UseDefault) (width, height) = (area.Width * 3 / 4, area.Height * 3 / 4);
            if (height == UseDefault) height = area.Height * 3 / 4;
            if (x == UseDefault)
            {
                // One after the other goes a little further down and to the right, as Windows does it.
                var n = Desktop.Current.Order.Count % 8;
                var (right, down) = Cells.On ? (2, 1) : (26, 26);
                (x, y) = (area.Left + right * (n + 1), area.Top + down * (n + 1));
            }
            else if (y == UseDefault) y = area.Top + (Cells.On ? 1 : 26);
        }
        else if (x == UseDefault) (x, y, width, height) = (0, 0, 0, 0);
        var visible = (style & WS.Visible) != 0;
        var w = new Window((nint)Interlocked.Add(ref _last, 2), c, text ?? "", style & ~WS.Visible, exStyle, Box.Of(x, y, Math.Max(width, 0), Math.Max(height, 0)), child ? over : null, child ? null : over?.Root, parent == MessageOnly);
        // WPF has some that are never shown: they have no style at all.
        if (!child && !w.IsMessageOnly && style != 0 && Portable.Windows.Host.Current.GivesHandles)
        {
            w.Host = Portable.Windows.Host.Current.Create(w);
            if (w.Host.Handle is not 0 and var real && !All.ContainsKey(real)) w.Handle = real;
        }
        All[w.Handle] = w;
        if (!child && !w.IsMessageOnly) lock (Lock) w.Order.Insert(0, w);
        w.Send(WM.NcCreate, 0, 0);
        w.AskFrame();
        if (w.Send(WM.Create, 0, 0) == -1)
        {
            w.Destroy();
            return null;
        }
        // One that begins over the whole screen has that place from the start.
        if (!child && w.IsMaximized) (w.Normal, w.Bounds) = (w.Bounds, w.Largest());
        if (visible) w.Show(SW.Show);
        return w;
    }

    /// <summary>The window that stands by itself and holds this one.</summary>
    public Window Root { get { var w = this; while (w.Parent != null) w = w.Parent; return w; } }

    public void SetParent(Window? parent)
    {
        Parent = parent;
        if (parent != null) lock (Lock) Order.Remove(this);
        else lock (Lock) if (!Order.Contains(this) && !IsMessageOnly) Order.Insert(0, this);
        Root.Redraw();
    }

    public void SetOwner(Window? owner)
    {
        Owner = owner;
        Host?.SetOwner(owner);
    }

    public void SetProcedure(Delegate given, WindowProc call) => (ProcedureGiven, Procedure) = (given, call);

    public bool IsWithin(Window other)
    {
        for (var w = Parent; w != null; w = w.Parent)
            if (w == other) return true;
        return false;
    }

    public static Window? At(int x, int y)
    {
        lock (Lock)
            foreach (var w in Desktop.Current.Order)
                if (w.IsVisible && !w.IsMinimized && (w.ExStyle & WS.Transparent) == 0 && w.Bounds.Has(x, y)) return w.Deepest(x, y);
        return null;
    }

    private Window Deepest(int x, int y)
    {
        foreach (var c in Children)
            if (c.IsVisible && c.OnScreen.Has(x, y)) return c.Deepest(x, y);
        return this;
    }

    public IEnumerable<Window> Children => All.Values.Where(w => w.Parent == this).OrderByDescending(w => w.Handle);
    public static Window[] Standing => StandingOn(Desktop.Current);
    internal static Window[] StandingOn(Desktop desktop) { lock (Lock) return [.. desktop.Order]; }

    // Messages.

    public nint Send(int message, nint w, nint l)
    {
        if (Queue != MessageQueue.Current) return Queue.SendFromOutside(this, message, w, l);
        return Procedure(Handle, message, w, l);
    }

    /// <summary>
    /// The same for news that needs no answer, such as that another window is active now. When the windows are on two threads, Windows does
    /// not wait for the other one, and neither do we: that one may be waiting for this one just now.
    /// </summary>
    internal void Tell(int message, nint w, nint l)
    {
        if (Queue == MessageQueue.Current) Procedure(Handle, message, w, l);
        else Queue.Later(() => { if (!IsDestroyed) Procedure(Handle, message, w, l); });
    }
    public void Post(int message, nint w, nint l) => Queue.Post(new(Handle, message, w, l));
    internal void Post(int message, nint w, nint l, int change, int? at = null) => Queue.Post(new(Handle, message, w, l) { Change = change }, at);

    // The place.

    /// <summary>Left, top, right and bottom of the frame that the host draws around the inside.</summary>
    public static Box FrameOf(int style, int exStyle) =>
        (style & WS.Child) != 0 || (exStyle & WS.Layered) != 0 || (style & WS.Caption) != WS.Caption ? default : Portable.Windows.Host.Current.FrameOf(style, exStyle);

    // Others than its own thread ask as well, when they draw.
    private Box Frame => HasFrame ? Queue.Desktop.Host.FrameOf(Style, ExStyle) : default;

    /// <summary>The inside, from its own corner.</summary>
    public Box Client
    {
        get { var f = Frame; return new(0, 0, Math.Max(0, Bounds.Width - f.Left - f.Right), Math.Max(0, Bounds.Height - f.Top - f.Bottom)); }
    }

    /// <summary>Where the corner of the inside lies on the screen.</summary>
    public (int X, int Y) Origin
    {
        get
        {
            var f = Frame;
            var (x, y) = (Bounds.Left + f.Left, Bounds.Top + f.Top);
            if (Parent == null) return (x, y);
            var (px, py) = Parent.Origin;
            return (x + px, y + py);
        }
    }

    public Box OnScreen
    {
        get
        {
            if (Parent == null) return Bounds;
            var (x, y) = Parent.Origin;
            return Bounds.Move(x, y);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place { public nint Window, After; public int X, Y, Width, Height, Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits { public int ReservedX, ReservedY, MaxWidth, MaxHeight, MaxX, MaxY, LeastWidth, LeastHeight, MostWidth, MostHeight; }

    private Limits AskLimits()
    {
        var s = Screen.Of(Bounds);
        var l = new Limits { MaxWidth = s.Work.Width, MaxHeight = s.Work.Height, MaxX = s.Work.Left - s.Bounds.Left, MaxY = s.Work.Top - s.Bounds.Top, MostWidth = 32767, MostHeight = 32767 };
        if (HasFrame) (l.LeastWidth, l.LeastHeight) = Cells.On ? (12, 3) : (136, 39);
        Send(WM.GetMinMaxInfo, 0, (nint)(&l));
        return l;
    }

    /// <summary>Asks the program whether it wants a frame.</summary>
    private void AskFrame()
    {
        if (IsChild || IsMessageOnly || (Style & WS.Caption) != WS.Caption) return;
        var all = stackalloc int[16];
        (all[0], all[1], all[2], all[3]) = (Bounds.Left, Bounds.Top, Bounds.Right, Bounds.Bottom);
        Send(WM.NcCalcSize, 1, (nint)all);
        // Windows takes its frame away when it handles the question. If the program answers itself, the top stays where it was.
        var none = all[1] == Bounds.Top;
        if (none == NoFrame) return;
        NoFrame = none;
        Host?.UpdateStyle();
    }

    public bool SetPlace(nint after, int x, int y, int width, int height, int flags)
    {
        var place = new Place { Window = Handle, After = after, X = x, Y = y, Width = width, Height = height, Flags = flags };
        if ((flags & SWP.NoMove) != 0) (place.X, place.Y) = (Bounds.Left, Bounds.Top);
        if ((flags & SWP.NoSize) != 0) (place.Width, place.Height) = (Bounds.Width, Bounds.Height);
        if ((flags & SWP.NoSendChanging) == 0) Send(WM.WindowPosChanging, 0, (nint)(&place));
        if ((place.Flags & SWP.NoSize) == 0 && !IsChild && !IsMessageOnly && !IsMinimized && !IsMaximized)
        {
            var l = AskLimits();
            (place.Width, place.Height) = (Math.Clamp(place.Width, Math.Max(l.LeastWidth, 0), Math.Max(l.MostWidth, l.LeastWidth)), Math.Clamp(place.Height, Math.Max(l.LeastHeight, 0), Math.Max(l.MostHeight, l.LeastHeight)));
        }
        (place.Width, place.Height) = (Math.Max(place.Width, 0), Math.Max(place.Height, 0));
        if ((flags & SWP.FrameChanged) != 0) AskFrame();
        if (!IsChild && !IsMessageOnly && (place.Flags & (SWP.NoMove | SWP.NoSize)) != (SWP.NoMove | SWP.NoSize))
        {
            var fit = Queue.Desktop.Host.PlaceOf(this, Box.Of(place.X, place.Y, place.Width, place.Height));
            if (fit != Box.Of(place.X, place.Y, place.Width, place.Height))
            {
                (place.X, place.Y, place.Width, place.Height) = (fit.Left, fit.Top, fit.Width, fit.Height);
                place.Flags &= ~(SWP.NoMove | SWP.NoSize);
            }
        }

        var old = Bounds;
        Bounds = Box.Of((place.Flags & SWP.NoMove) != 0 ? old.Left : place.X, (place.Flags & SWP.NoMove) != 0 ? old.Top : place.Y, (place.Flags & SWP.NoSize) != 0 ? old.Width : place.Width, (place.Flags & SWP.NoSize) != 0 ? old.Height : place.Height);
        if ((place.Flags & SWP.NoZOrder) == 0 && !IsChild) SetOrder(place.After);
        var show = (place.Flags & SWP.ShowWindow) != 0 && (Style & WS.Visible) == 0;
        var hide = (place.Flags & SWP.HideWindow) != 0 && (Style & WS.Visible) != 0;
        if (show || hide) Send(WM.ShowWindow, show ? 1 : 0, 0);
        if (show) Style |= WS.Visible;
        if (hide) Style &= ~WS.Visible;
        if (Bounds == old) place.Flags |= SWP.NoMove | SWP.NoSize;
        ToHost(show, hide, (place.Flags & SWP.NoActivate) == 0);
        (place.X, place.Y, place.Width, place.Height) = (Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height);
        Send(WM.WindowPosChanged, 0, (nint)(&place));
        if (Bounds.Left != old.Left || Bounds.Top != old.Top) Mouse.Carried(this);
        if (show && (place.Flags & SWP.NoActivate) == 0) Activate();
        if (hide) Leave();
        if (IsChild) Root.Redraw();
        return !IsDestroyed;
    }

    /// <summary>What Windows itself does when nobody answers the news about a new place.</summary>
    private void Moved(Place* p)
    {
        if ((p->Flags & SWP.NoMove) == 0)
        {
            var (x, y) = Parent == null ? Origin : (Origin.X - Parent.Origin.X, Origin.Y - Parent.Origin.Y);
            Send(WM.Move, 0, Pair(x, y));
        }
        if ((p->Flags & SWP.NoSize) == 0 || (p->Flags & SWP.StateChanged) != 0)
            Send(WM.Size, IsMinimized ? 1 : IsMaximized ? 2 : 0, Pair(Client.Width, Client.Height));
    }

    public static nint Pair(int low, int high) => (nint)(int)((uint)(ushort)low | (uint)(ushort)high << 16);

    private void SetOrder(nint after)
    {
        lock (Lock)
        {
            if (!Order.Remove(this)) return;
            if (after == -1) ExStyle |= WS.Topmost;
            else if (after == -2) ExStyle &= ~WS.Topmost;
            var at = after == 1 ? Order.Count : after > 1 && Order.FindIndex(w => w.Handle == after) is var i and >= 0 ? i + 1 : 0;
            if ((ExStyle & WS.Topmost) == 0) at = Math.Max(at, Order.FindLastIndex(static w => (w.ExStyle & WS.Topmost) != 0) + 1);
            Order.Insert(Math.Min(at, Order.Count), this);
        }
        if (after == 0) Raise();
        Host?.SetTopmost((ExStyle & WS.Topmost) != 0);
        if (after == 1) Host?.ToBack();
        else if (after == 0) Host?.ToFront();
    }

    /// <summary>
    /// Brings it before the others, with the windows that it owns before it, and its owner behind it. The windows that are always on
    /// top stay there. The host does the same on the screen; here it is known for whoever asks which window is at a point.
    /// </summary>
    private void Raise()
    {
        lock (Lock)
        {
            if (!Order.Contains(this)) return;
            static bool IsOf(Window? w, Window owner) { for (; w != null; w = w.Owner) if (w == owner) return true; return false; }
            var first = this;
            while (first.Owner is { } owner) first = owner;
            List<Window> all = [.. Order.OrderBy(w => (w.ExStyle & WS.Topmost) != 0 ? 0 : IsOf(w, this) ? 1 : IsOf(w, first) ? 2 : 3)];
            Order.Clear();
            Order.AddRange(all);
        }
    }

    public int ShowState => IsMinimized ? SW.ShowMinimized : IsMaximized ? SW.ShowMaximized : SW.ShowNormal;
    /// <summary>The place it returns to from being maximised or minimised.</summary>
    public Box Normal { get; set; }
    private bool _wasMaximized;

    public bool Show(int how)
    {
        var was = (Style & WS.Visible) != 0;
        switch (how)
        {
            case SW.Hide:
                if (was) SetPlace(0, 0, 0, 0, 0, SWP.HideWindow | SWP.NoMove | SWP.NoSize | SWP.NoZOrder | SWP.NoActivate);
                break;
            case SW.ShowMaximized:
                SetState(WS.Maximize);
                Appear(true);
                break;
            case SW.ShowMinimized or SW.Minimize or SW.ShowMinNoActive or SW.ForceMinimize:
                _wasMaximized = IsMaximized;
                SetState(WS.Minimize);
                Appear(false);
                break;
            case SW.Restore or SW.ShowNormal:
                SetState(how == SW.Restore && IsMinimized && _wasMaximized ? WS.Maximize : 0);
                Appear(true);
                break;
            default:
                Appear(how is SW.Show or SW.ShowDefault);
                break;
        }
        return was;
    }

    private void Appear(bool activate)
    {
        if ((Style & WS.Visible) != 0)
        {
            if (activate) Activate();
            return;
        }
        SetPlace(0, 0, 0, 0, 0, SWP.ShowWindow | SWP.NoMove | SWP.NoSize | (activate ? 0 : SWP.NoActivate | SWP.NoZOrder));
        // The size is told once more: a window that was hidden may not know it yet.
        Send(WM.Size, IsMinimized ? 1 : IsMaximized ? 2 : 0, Pair(Client.Width, Client.Height));
    }

    /// <summary>Maximised, minimised, or neither.</summary>
    /// <summary>The place over the whole screen.</summary>
    private Box Largest()
    {
        var l = AskLimits();
        var s = Screen.Of(Bounds);
        return Box.Of(s.Bounds.Left + l.MaxX, s.Bounds.Top + l.MaxY, l.MaxWidth, l.MaxHeight);
    }

    private void SetState(int state)
    {
        if ((Style & (WS.Maximize | WS.Minimize)) == state) return;
        if ((Style & (WS.Maximize | WS.Minimize)) == 0) Normal = Bounds;
        var to = Normal;
        if (state == WS.Maximize) to = Largest();
        Style = Style & ~(WS.Maximize | WS.Minimize) | state;
        Host?.SetState(state == WS.Maximize ? 2 : state == WS.Minimize ? 1 : 0);
        if (state == WS.Minimize) to = Bounds;
        var old = Bounds;
        Bounds = to;
        if (Host != null && state != WS.Minimize) Host.SetBounds(Bounds);
        var place = new Place { Window = Handle, X = to.Left, Y = to.Top, Width = to.Width, Height = to.Height, Flags = SWP.StateChanged | SWP.NoZOrder | (to == old ? SWP.NoMove | SWP.NoSize : 0) };
        Send(WM.WindowPosChanged, 0, (nint)(&place));
    }

    // The host.

    private void ToHost(bool show, bool hide, bool activate)
    {
        if (IsChild || IsMessageOnly) return;
        if (hide) { Host?.Hide(); return; }
        if ((Style & WS.Visible) == 0) return;
        Host ??= Queue.Desktop.Host.Create(this);
        Host.SetBounds(Bounds);
        if (!show) return;
        Host.Show(activate && (ExStyle & WS.NoActivate) == 0);
        if (Content != null) Host.Draw(Content);
        if (Sheet != null) Redraw();
    }

    /// <summary>The style changed. Parts of it are up to the host.</summary>
    public void StyleChanged() => Host?.UpdateStyle();
    public void TextChanged() => Host?.UpdateText();

    /// <summary>How many points of the screen a unit has.</summary>
    public double Scale => Screen.Primary.Scale;

    private nint _icon, _bigIcon;
    public void SetIcon(bool big, nint icon)
    {
        if (big) _bigIcon = icon; else _icon = icon;
        Host?.SetIcon(Icon);
    }
    public SKImage? Icon => (Handles.Find<Cursor>(_bigIcon) ?? Handles.Find<Cursor>(_icon))?.Picture;

    /// <summary>The host tells that the user moved or sized the window.</summary>
    public void HostMoved(Box bounds)
    {
        if (bounds == Bounds) return;
        var old = Bounds;
        Bounds = bounds;
        var place = new Place { Window = Handle, X = bounds.Left, Y = bounds.Top, Width = bounds.Width, Height = bounds.Height, Flags = SWP.NoZOrder | SWP.NoActivate };
        if (old.Width == bounds.Width && old.Height == bounds.Height) place.Flags |= SWP.NoSize;
        if (old.Left == bounds.Left && old.Top == bounds.Top) place.Flags |= SWP.NoMove;
        Send(WM.WindowPosChanged, 0, (nint)(&place));
    }

    /// <summary>The host found out that its frame is another one than it thought: there is more or less room inside.</summary>
    public void HostFramed()
    {
        var place = new Place { Window = Handle, X = Bounds.Left, Y = Bounds.Top, Width = Bounds.Width, Height = Bounds.Height, Flags = SWP.NoZOrder | SWP.NoActivate | SWP.NoMove };
        Send(WM.WindowPosChanged, 0, (nint)(&place));
    }

    /// <summary>The host tells that the user maximised the window, made it an icon or brought it back.</summary>
    public void HostState(int state, Box bounds)
    {
        var bits = state == 2 ? WS.Maximize : state == 1 ? WS.Minimize : 0;
        if ((Style & (WS.Maximize | WS.Minimize)) == bits) { HostMoved(bounds); return; }
        if ((Style & (WS.Maximize | WS.Minimize)) == 0) Normal = Bounds;
        Style = Style & ~(WS.Maximize | WS.Minimize) | bits;
        if (state != 1) Bounds = bounds;
        var place = new Place { Window = Handle, X = Bounds.Left, Y = Bounds.Top, Width = Bounds.Width, Height = Bounds.Height, Flags = SWP.StateChanged | SWP.NoZOrder | SWP.NoActivate };
        Send(WM.WindowPosChanged, 0, (nint)(&place));
    }

    public void Show(SKPicture content)
    {
        lock (Root._redrawing)
        {
            Content = content;
            Root.Redraw();
        }
    }

    public void Show(CellSheet content)
    {
        lock (Root._redrawing)
        {
            Sheet = content;
            Root.Redraw();
        }
    }
    // A picture may come from another thread while this one draws the last again, and the older of them must not be the one that stays.
    private readonly Lock _redrawing = new();

    private CellSheet SheetWithInside()
    {
        var all = new CellSheet(Math.Max(Client.Width, 1), Math.Max(Client.Height, 1));
        if (Sheet != null) all.Put(Sheet, 0, 0, all.Bounds);
        foreach (var c in Children.Reverse())
            if (c.IsVisible) all.Put(c.SheetWithInside(), c.Bounds.Left, c.Bounds.Top, c.Bounds);
        return all;
    }

    /// <summary>Puts the windows inside on top of the content and gives it to the host.</summary>
    private void Redraw()
    {
        lock (_redrawing) DrawAgain();
    }
    private void DrawAgain()
    {
        if (Cells.On)
        {
            if (Sheet != null) Host?.Draw(Children.Any(static c => c.IsVisible) ? SheetWithInside() : Sheet);
            return;
        }
        if (Content == null) return;
        var picture = Content;
        var inside = Children.Where(static c => c.IsVisible).ToArray();
        if (inside.Length > 0)
        {
            using var r = new SKPictureRecorder();
            var canvas = r.BeginRecording(new SKRect(0, 0, Math.Max(Client.Width, 1), Math.Max(Client.Height, 1)));
            DrawWithInside(canvas);
            picture = r.EndRecording();
        }
        Host?.Draw(picture);
    }

    public void DrawWithInside(SKCanvas canvas)
    {
        if (Content != null) canvas.DrawPicture(Content);
        foreach (var c in Children.Reverse())
        {
            if (!c.IsVisible) continue;
            canvas.Save();
            canvas.Translate(c.Bounds.Left, c.Bounds.Top);
            canvas.ClipRect(new(0, 0, c.Bounds.Width, c.Bounds.Height));
            c.DrawWithInside(canvas);
            canvas.Restore();
        }
    }

    public void Destroy()
    {
        if (IsDestroyed) return;
        // A window goes on its own thread, as in Windows: it may belong to a window of another one, and goes with that. Only
        // there its procedure hears of it. When its thread is gone, nobody is left to hear, and the window is only taken away.
        if (Queue != MessageQueue.Current && Queue.DoFromOutside(() => { Destroy(); return 1; }) != 0) return;
        foreach (var w in All.Values.Where(w => w.Owner == this || w.Parent == this).ToArray()) w.Destroy();
        if (IsDestroyed) return;
        if ((Style & WS.Visible) != 0) SetPlace(0, 0, 0, 0, 0, SWP.HideWindow | SWP.NoMove | SWP.NoSize | SWP.NoZOrder | SWP.NoActivate);
        IsDestroyed = true;
        Leave();
        Send(WM.Destroy, 0, 0);
        Send(WM.NcDestroy, 0, 0);
        Queue.Forget(this);
        All.TryRemove(Handle, out _);
        lock (Lock) Order.Remove(this);
        Host?.Close();
        Host = null;
        if (Parent != null) Root.Redraw();
    }

    // What Windows does with a message nobody wanted.

    public nint Default(int message, nint w, nint l)
    {
        switch (message)
        {
            case WM.NcCreate or WM.QueryOpen or WM.EraseBackground:
                return 1;
            case WM.WindowPosChanged:
                Moved((Place*)l);
                return 0;
            case WM.Close:
                Destroy();
                return 0;
            case WM.Activate:
                if (((int)w & 0xFFFF) != 0 && !IsMinimized) Focus();
                return 0;
            case WM.NcActivate:
                return 1;
            case WM.GetTextLength:
                return Text.Length;
            case WM.SetText:
                Text = Marshal.PtrToStringUni(l) ?? "";
                TextChanged();
                return 1;
            case WM.NcHitTest:
                return 1;
            case WM.MouseActivate:
                return Parent != null && (Parent.Send(message, w, l) is var answer and not 0) ? answer : 1;
            case WM.SysCommand:
                SystemCommand((int)w);
                return 0;
            case WM.SysKeyDown when (int)w == 0x73 && Keys.IsDown(0x12):
                Root.Post(WM.SysCommand, SC.Close, 0);
                return 0;
            case WM.MouseWheel or WM.MouseHWheel:
                return Parent?.Send(message, w, l) ?? 0;
            case WM.NcCalcSize:
                if (l != 0 && (Style & WS.Caption) == WS.Caption && !IsChild)
                {
                    var r = (int*)l;
                    var f = FrameOf(Style, ExStyle);
                    (r[0], r[1], r[2], r[3]) = (r[0] + f.Left, r[1] + Math.Max(f.Top, 1), r[2] - f.Right, r[3] - f.Bottom);
                }
                return 0;
            case WM.SetCursor:
                if (Parent != null && Parent.Send(message, w, l) != 0) return 1;
                Cursor.Set(((int)l & 0xFFFF) switch { 10 or 11 => 32644, 12 or 15 => 32645, 13 or 17 => 32642, 14 or 16 => 32643, _ => Cursor.Arrow });
                return 0;
            // The program said that this part of the window is a title or an edge.
            case WM.NcLeftDown when (int)w == 2:
                SystemCommand(SC.Move + 2);
                return 0;
            case WM.NcLeftDown when (int)w is >= 10 and <= 17 && !IsMaximized:
                SystemCommand(SC.Size + (int)w - 9);
                return 0;
            case WM.NcLeftTwice when (int)w == 2 && (Style & WS.MaximizeBox) != 0:
                SystemCommand(IsMaximized ? SC.Restore : SC.Maximize);
                return 0;
            case WM.NcLeftUp when (int)w is 8 or 9 or 20:
                SystemCommand((int)w == 8 ? SC.Minimize : (int)w == 20 ? SC.Close : IsMaximized ? SC.Restore : SC.Maximize);
                return 0;
            case WM.ContextMenu:
                return Parent?.Send(message, w, l) ?? 0;
        }
        return 0;
    }

    private void SystemCommand(int command)
    {
        // The last digit tells the edge by which the user takes the window.
        switch (command & 0xFFF0)
        {
            case SC.Close: Send(WM.Close, 0, 0); break;
            case SC.Minimize: Show(SW.Minimize); break;
            case SC.Maximize: Show(SW.ShowMaximized); break;
            case SC.Restore: Show(SW.Restore); break;
            case SC.Move: Host?.DragMove(); break;
            case SC.Size: Host?.DragSize(command & 15); break;
        }
    }
}

/// <summary>What windows of one kind have in common.</summary>
public sealed class WindowClass(string name, ushort atom, Delegate? given, WindowProc procedure)
{
    private static readonly ConcurrentDictionary<string, WindowClass> All = new(StringComparer.OrdinalIgnoreCase);
    private static int _last = 0xC000;

    public string Name { get; } = name;
    public ushort Atom { get; } = atom;
    public Delegate? ProcedureGiven { get; } = given;
    public WindowProc Procedure { get; } = procedure;

    public static WindowClass Register(string name, Delegate? given, WindowProc procedure)
    {
        var c = new WindowClass(name, (ushort)(0xC000 | Interlocked.Increment(ref _last) & 0x3FFF), given, procedure);
        All[name] = c;
        return c;
    }
    public static WindowClass? Find(string name) => All.GetValueOrDefault(name) ??
        (name.Equals("static", StringComparison.OrdinalIgnoreCase) || name.Equals("button", StringComparison.OrdinalIgnoreCase) ? Register(name, null, static (h, m, w, l) => Window.Find(h)?.Default(m, w, l) ?? 0) : null);
    public static bool Unregister(nint atom)
    {
        foreach (var c in All.Values)
            if (c.Atom == atom) return All.TryRemove(c.Name, out _);
        return false;
    }
}
