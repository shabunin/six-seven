#nullable enable
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using MS.Internal.Interop;
using MS.Utility;
using MS.Win32;
using Portable.Windows;
using MSG = System.Windows.Interop.MSG;
using N = MS.Win32.NativeMethods;

namespace Portable.Native;

/// <summary>Windows gives the procedure of a window as a number, the code above wants it as a delegate at times.</summary>
internal readonly struct Procedure(Delegate? given, nint number)
{
    public static implicit operator IntPtr(Procedure p) => p._number;
    public static implicit operator int(Procedure p) => (int)p._number;
    public static implicit operator N.WndProc?(Procedure p) => p._given as N.WndProc;
    private readonly Delegate? _given = given;
    private readonly nint _number = number;
}

internal static class Procedures
{
    private static readonly N.WndProc Default = static (h, m, w, l) => Window.Find(h)?.Default(m, w, l) ?? 0;
    public static nint DefaultNumber { get; } = Marshal.GetFunctionPointerForDelegate(Default);

    public static nint Number(Delegate? d) => d == null ? 0 : Marshal.GetFunctionPointerForDelegate(d);
    public static N.WndProc Of(nint number) => number == DefaultNumber || number == 0 ? Default : Marshal.GetDelegateForFunctionPointer<N.WndProc>(number);
    public static WindowProc Call(N.WndProc p) => (h, m, w, l) => p(h, m, w, l);
}

internal static unsafe class User32
{
    private static Window? W(HandleRef h) => Window.Find(h.Handle);
    private static nint H(Window? w) => w?.Handle ?? 0;
    private static N.RECT R(Box b) => new(b.Left, b.Top, b.Right, b.Bottom);

    // Windows.

    public static ushort RegisterClassEx(N.WNDCLASSEX_D c) => WindowClass.Register(c.lpszClassName, c.lpfnWndProc, Procedures.Call(c.lpfnWndProc)).Atom;
    public static int UnregisterClass(IntPtr atom, IntPtr instance) => WindowClass.Unregister(atom) ? 1 : 0;

    public static IntPtr CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int width, int height, HandleRef parent, HandleRef menu, HandleRef instance, object more) =>
        H(Window.Create(className, name, style, exStyle, x, y, width, height, parent.Handle));
    public static bool DestroyWindow(HandleRef h)
    {
        if (W(h) is not { } w) return false;
        w.Destroy();
        return true;
    }

    public static bool IsWindow(HandleRef h) => W(h) is { IsDestroyed: false };
    public static bool IsWindowEnabled(HandleRef h) => W(h)?.IsEnabled ?? false;
    public static bool IsWindowVisible(HandleRef h) => W(h)?.IsVisible ?? false;
    public static bool IsWindowUnicode(HandleRef h) => true;
    public static bool IsIconic(IntPtr h) => Window.Find(h)?.IsMinimized ?? false;
    public static bool IsChild(HandleRef parent, HandleRef h) => W(h) is { } w && W(parent) is { } p && w.IsWithin(p);
    public static bool ShowWindow(HandleRef h, int how) => W(h)?.Show(how) ?? false;
    public static bool ShowWindowAsync(HandleRef h, int how) => W(h)?.Show(how) ?? false;
    public static bool SetWindowPos(HandleRef h, HandleRef after, int x, int y, int width, int height, int flags) => W(h)?.SetPlace(after.Handle, x, y, width, height, flags) ?? false;

    public static bool GetClientRect(HandleRef h, ref N.RECT r)
    {
        if (W(h) is not { } w) return false;
        r = R(w.Client);
        return true;
    }
    public static bool GetWindowRect(HandleRef h, ref N.RECT r)
    {
        if (W(h) is not { } w) return false;
        r = R(w.OnScreen);
        return true;
    }
    public static int ClientToScreen(HandleRef h, ref N.POINT p)
    {
        if (W(h) is not { } w) return 0;
        var (x, y) = w.Origin;
        (p.x, p.y) = (p.x + x, p.y + y);
        return 1;
    }
    public static int ScreenToClient(HandleRef h, ref N.POINT p)
    {
        if (W(h) is not { } w) return 0;
        var (x, y) = w.Origin;
        (p.x, p.y) = (p.x - x, p.y - y);
        return 1;
    }
    public static bool AdjustWindowRectEx(ref N.RECT r, int style, bool menu, int exStyle)
    {
        var f = Window.FrameOf(style, exStyle);
        (r.left, r.top, r.right, r.bottom) = (r.left - f.Left, r.top - f.Top, r.right + f.Right, r.bottom + f.Bottom);
        return true;
    }

    public static bool GetWindowPlacement(HandleRef h, ref N.WINDOWPLACEMENT p)
    {
        if (W(h) is not { } w) return false;
        var b = w.IsMaximized || w.IsMinimized ? w.Normal : w.Bounds;
        p.showCmd = w.ShowState;
        (p.ptMinPosition_x, p.ptMinPosition_y, p.ptMaxPosition_x, p.ptMaxPosition_y) = (-1, -1, -1, -1);
        (p.rcNormalPosition_left, p.rcNormalPosition_top, p.rcNormalPosition_right, p.rcNormalPosition_bottom) = (b.Left, b.Top, b.Right, b.Bottom);
        return true;
    }
    public static bool SetWindowPlacement(HandleRef h, ref N.WINDOWPLACEMENT p)
    {
        if (W(h) is not { } w) return false;
        var b = new Box(p.rcNormalPosition_left, p.rcNormalPosition_top, p.rcNormalPosition_right, p.rcNormalPosition_bottom);
        if (w.IsMaximized || w.IsMinimized) w.Normal = b;
        else w.SetPlace(0, b.Left, b.Top, b.Width, b.Height, SWP.NoZOrder | SWP.NoActivate);
        w.Show(p.showCmd);
        return true;
    }

    public static bool SetWindowText(HandleRef h, string text)
    {
        if (W(h) is not { } w) return false;
        fixed (char* t = (text ?? "") + "\0") w.Send(WM.SetText, 0, (nint)t);
        return true;
    }
    public static int GetClassName(HandleRef h, StringBuilder to, int most)
    {
        var name = W(h)?.Class.Name ?? "";
        if (name.Length >= most) name = name[..(most - 1)];
        to.Append(name);
        return name.Length;
    }

    public static IntPtr SetParent(HandleRef h, HandleRef parent)
    {
        if (W(h) is not { } w) return 0;
        var old = H(w.Parent);
        w.SetParent(W(parent));
        return old;
    }
    public static IntPtr GetAncestor(HandleRef h, int which) => PresentationNative.GetAncestorWrapper(h.Handle, which);
    public static IntPtr GetWindow(HandleRef h, int which) => PresentationNative.GetWindowWrapper(h.Handle, which);
    public static IntPtr GetDesktopWindow() => 2;
    public static bool SetProp(HandleRef h, string name, HandleRef data)
    {
        if (W(h) is not { } w) return false;
        w.Props[name] = data.Handle;
        return true;
    }
    public static int GetWindowThreadProcessId(HandleRef h, out int process)
    {
        process = Environment.ProcessId;
        return W(h)?.Queue.ThreadId ?? 0;
    }
    public static bool EnumThreadWindows(int thread, N.EnumThreadWindowsCallback tell, HandleRef more)
    {
        foreach (var w in Window.Standing)
            if (w.Queue.ThreadId == thread && !tell(w.Handle, more.Handle)) return false;
        return true;
    }
    public static IntPtr WindowFromPoint(UnsafeNativeMethods.POINT p) => H(Window.At(p.x, p.y));

    public static bool InvalidateRect(HandleRef h, IntPtr r, bool erase) => true;
    public static bool RedrawWindow(HandleRef h, IntPtr r, IntPtr region, int flags) => true;
    public static bool PrintWindow(HandleRef h, HandleRef to, int flags) => false;
    public static IntPtr BeginPaint(HandleRef h, ref N.PAINTSTRUCT p)
    {
        if (W(h) is { } w) (p.rcPaint_right, p.rcPaint_bottom) = (w.Client.Width, w.Client.Height);
        return p.hdc = GetDC(h);
    }
    public static bool EndPaint(HandleRef h, ref N.PAINTSTRUCT p) => true;
    public static bool GetLayeredWindowAttributes(HandleRef h, IntPtr key, IntPtr alpha, IntPtr flags) => false;
    public static bool UpdateLayeredWindow(IntPtr h, IntPtr to, N.POINT* at, N.POINT* size, IntPtr from, N.POINT* fromAt, int key, ref N.BLENDFUNCTION blend, int flags)
    {
        if (Window.Find(h) is not { } w || Gdi32.BitmapIn(from) is not { } b) return false;
        if (at != null || size != null) w.SetPlace(0, at != null ? at->x : 0, at != null ? at->y : 0, size != null ? size->x : 0, size != null ? size->y : 0, SWP.NoZOrder | SWP.NoActivate | (at == null ? SWP.NoMove : 0) | (size == null ? SWP.NoSize : 0));
        w.Show(Gdi32.Drawn(b));
        return true;
    }
    public static int FillRect(IntPtr to, ref N.RECT r, IntPtr brush) => 1;

    // Focus, keys and the mouse.

    public static IntPtr GetActiveWindow() => H(Window.Active);
    public static IntPtr GetForegroundWindow() => H(Window.Active);
    public static IntPtr GetFocus() => H(Window.Focused);
    public static IntPtr SetActiveWindow(HandleRef h)
    {
        var old = H(Window.Active);
        W(h)?.Activate();
        return old;
    }
    public static bool SetForegroundWindow(HandleRef h) => W(h)?.Activate() ?? false;
    public static IntPtr GetCapture() => H(Mouse.Captured);
    public static IntPtr SetCapture(HandleRef h) => H(Mouse.Capture(W(h)));
    public static bool ReleaseCapture() { Mouse.Capture(null); return true; }
    public static bool GetCursorPos(ref N.POINT p) { (p.x, p.y) = Mouse.Position; return true; }
    public static int GetDoubleClickTime() => Metrics.DoubleClickTime;
    public static int GetCaretBlinkTime() => Metrics.CaretBlinkTime;
    public static bool CreateCaret(HandleRef h, N.BitmapHandle bitmap, int width, int height) => true;
    public static bool DestroyCaret() { Host.Current.ShowCaret(null, 0, 0); return true; }
    public static bool HideCaret(HandleRef h) => true;
    public static bool ShowCaret(HandleRef h) => true;
    public static bool SetCaretPos(int x, int y) { Host.Current.ShowCaret(Window.Focused, x, y); return true; }
    public static short GetKeyState(int key) => Keys.Get(key);
    public static int MapVirtualKey(int code, int how) => how switch
    {
        0 or 4 => Keys.ScanOf(code) & 0xFF,
        1 or 3 => Keys.OfScan(code),
        2 => code is >= 0x30 and <= 0x5A or 0x20 ? code : 0,
        _ => 0,
    };
    public static IntPtr GetKeyboardLayout(int thread) => 0x04090409;
    public static IntPtr ActivateKeyboardLayout(HandleRef layout, int flags) => 0x04090409;
    public static bool TrackMouseEvent(N.TRACKMOUSEEVENT e)
    {
        if ((e.dwFlags & 2) != 0 && Window.Find(e.hwndTrack) is { } w) Mouse.TellLeave(w, (e.dwFlags & unchecked((int)0x80000000)) != 0);
        return true;
    }
    public static int GetMouseMovePointsEx(uint size, ref N.MOUSEMOVEPOINT from, N.MOUSEMOVEPOINT[] to, int most, uint resolution)
    {
        if (to.Length == 0) return 0;
        to[0] = from;
        return 1;
    }
    public static uint GetRawInputDeviceList(N.RAWINPUTDEVICELIST[] to, ref uint count, uint size) { count = 0; return 0; }
    public static uint GetRawInputDeviceInfo(IntPtr device, uint command, ref N.RID_DEVICE_INFO info, ref uint size) => 0;

    // Pointers and icons.

    public static N.CursorHandle LoadCursor(HandleRef instance, IntPtr id) => Owned(Cursor.Load((int)id));
    public static N.CursorHandle LoadImage(IntPtr instance, string name, int type, int width, int height, int flags) =>
        Cursors.Open(name) is { } c ? Owned(Handles.Add(c)) : N.CursorHandle.GetInvalidCursor();
    private static N.CursorHandle Owned(nint handle)
    {
        var h = N.CursorHandle.GetInvalidCursor();
        Marshal.InitHandle(h, handle);
        return h;
    }
    public static IntPtr SetCursor(SafeHandle h) => Cursor.Set(h == null || h.IsInvalid ? 0 : h.DangerousGetHandle());
    public static IntPtr GetCursor() => Cursor.Now;
    public static int ShowCursor(bool show) => Cursor.Show(show);
    public static bool DestroyCursor(IntPtr h) { Handles.Release(h); return true; }
    public static bool DestroyIcon(IntPtr h) { Handles.Release(h); return true; }
    public static N.IconHandle CreateIconIndirect(N.ICONINFO i)
    {
        var made = N.IconHandle.GetInvalidIcon();
        var picture = Handles.Find<Imaging.Bitmap>(i.hbmColor is { IsInvalid: false } c ? c.DangerousGetHandle() : i.hbmMask.DangerousGetHandle());
        if (picture != null) Marshal.InitHandle(made, Handles.Add(new Cursor { Picture = picture.ToImage(), HotX = i.xHotspot, HotY = i.yHotspot }));
        return made;
    }
    public static bool GetIconInfo(HandleRef h, UnsafeNativeMethods.ICONINFO_IMPL i)
    {
        if (Handles.Find<Cursor>(h.Handle) is not { } c) return false;
        (i.xHotspot, i.yHotspot) = (c.HotX, c.HotY);
        (i.hbmColor, i.hbmMask) = (Handles.Add(Cursors.Points(c)), Handles.Add(new Imaging.Bitmap(Cursors.Points(c).Width, Cursors.Points(c).Height, Imaging.PixelLayout.BlackWhite)));
        return true;
    }

    // Messages.

    private static readonly ConcurrentDictionary<string, int> Names = new(StringComparer.OrdinalIgnoreCase);
    private static int _lastName = 0xC000;
    public static WindowMessage RegisterWindowMessage(string name) => (WindowMessage)Names.GetOrAdd(name, static _ => System.Threading.Interlocked.Increment(ref _lastName));

    private static MSG Of(in Message m) => new(m.Window, m.Kind, m.W, m.L, m.Time, m.X, m.Y);
    private static Message Of(in MSG m) => new(m.hwnd, m.message, m.wParam, m.lParam, m.time, m.pt_x, m.pt_y);

    public static int GetMessageW(ref MSG to, HandleRef h, int from, int till)
    {
        var more = MessageQueue.Current.Get(out var m, h.Handle, from, till);
        to = Of(m);
        return more ? 1 : 0;
    }
    public static bool PeekMessage(ref MSG to, HandleRef h, WindowMessage from, WindowMessage till, int remove)
    {
        if (!MessageQueue.Current.Peek(out var m, h.Handle, (int)from, (int)till, (remove & 1) != 0)) return false;
        to = Of(m);
        return true;
    }
    public static bool TranslateMessage(ref MSG m) => MessageQueue.Current.Translate(Of(m));
    public static IntPtr DispatchMessage(ref MSG m) => MessageQueue.Current.Dispatch(Of(m));
    public static bool PostMessage(HandleRef h, WindowMessage m, IntPtr w, IntPtr l)
    {
        if (h.Handle == 0) { MessageQueue.Current.Post(new(0, (int)m, w, l)); return true; }
        if (W(h) is not { IsDestroyed: false } to) return false;
        to.Post((int)m, w, l);
        return true;
    }
    public static IntPtr SendMessage(IntPtr h, WindowMessage m, IntPtr w, IntPtr l) => Window.Find(h)?.Send((int)m, w, l) ?? 0;
    public static IntPtr SendMessage(HandleRef h, WindowMessage m, IntPtr w, N.IconHandle icon)
    {
        if (m == WindowMessage.WM_SETICON && W(h) is { } to)
        {
            to.SetIcon((int)w != 0, icon is { IsInvalid: false } ? icon.DangerousGetHandle() : 0);
            return 0;
        }
        return W(h)?.Send((int)m, w, icon?.DangerousGetHandle() ?? 0) ?? 0;
    }
    public static IntPtr CallWindowProc(IntPtr procedure, IntPtr h, int m, IntPtr w, IntPtr l) => Procedures.Of(procedure)(h, m, w, l);
    public static int GetMessageTime() => MessageQueue.Current.Last.Time;
    public static int GetMessagePos() => (int)Window.Pair(MessageQueue.Current.Last.X, MessageQueue.Current.Last.Y);
    public static IntPtr GetMessageExtraInfo() => MessageQueue.Current.Extra;
    public static IntPtr SetMessageExtraInfo(IntPtr to) { var old = MessageQueue.Current.Extra; MessageQueue.Current.Extra = to; return old; }
    public static bool ChangeWindowMessageFilter(WindowMessage m, MSGFLT how) => true;
    public static bool ChangeWindowMessageFilterEx(IntPtr h, WindowMessage m, MSGFLT how, ref CHANGEFILTERSTRUCT result) => true;

    public static int MsgWaitForMultipleObjectsEx(int count, IntPtr[] handles, int milliseconds, int wake, int flags)
    {
        const int TimeOut = 258;
        var q = MessageQueue.Current;
        if (count > 0) throw Missing.Call("User32", "MsgWaitForMultipleObjectsEx with handles");
        if (q.HasInput) return 0;
        if (milliseconds == 0) return TimeOut;
        q.Wait(milliseconds);
        return q.HasWork ? 0 : TimeOut;
    }

    public static IntPtr SetTimer(HandleRef h, int id, int every, N.TimerProc call) =>
        // Its messages come to the thread of the window, whoever sets it: a dispatcher is given work from other threads too.
        (W(h)?.Queue ?? MessageQueue.Current).SetTimer(h.Handle, id, every, call == null ? null : (w, m, i, t) => call(w, m, i, t));
    public static bool KillTimer(HandleRef h, int id) => (W(h)?.Queue ?? MessageQueue.Current).KillTimer(h.Handle, id);

    // Screens and settings.

    private static N.POINT _origin;
    public static IntPtr MonitorFromPoint(N.POINT p, int flags) => Monitor(Box.Of(p.x, p.y, 1, 1), flags);
    public static IntPtr MonitorFromRect(ref N.RECT r, int flags) => Monitor(new(r.left, r.top, r.right, r.bottom), flags);
    public static IntPtr MonitorFromWindow(HandleRef h, int flags) => W(h) is { } w ? Monitor(w.OnScreen, flags) : flags == 0 ? 0 : Screen.Primary.Handle;
    private static nint Monitor(Box b, int flags)
    {
        var s = Screen.Of(b);
        return flags == 0 && !s.Bounds.Meets(b) ? 0 : flags == 1 && !s.Bounds.Meets(b) ? Screen.Primary.Handle : s.Handle;
    }
    public static bool GetMonitorInfo(HandleRef h, N.MONITORINFOEX to)
    {
        if (Screen.Find(h.Handle) is not { } s) return false;
        (to.rcMonitor, to.rcWork, to.dwFlags) = (R(s.Bounds), R(s.Work), s == Screen.Primary ? 1 : 0);
        $@"\\.\DISPLAY{s.Handle}".CopyTo(to.szDevice);
        return true;
    }
    public static bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, N.MonitorEnumProc tell, IntPtr more)
    {
        foreach (var s in Host.Current.Screens)
        {
            var r = R(s.Bounds);
            if (!tell(s.Handle, 0, ref r, more)) break;
        }
        return true;
    }
    public static int GetSystemMetrics(SM what) => Metrics.Get((int)what);
    public static int GetSysColor(int what) => Metrics.Color(what);

    public static uint GetDpiForSystem() => Cells.On ? 96 / Cells.Width : (uint)Math.Round(96 * Screen.Primary.Scale);
    public static uint GetDpiForWindow(HandleRef h) => W(h) is { } w ? (uint)Math.Round(96 * w.Scale) : GetDpiForSystem();
    public static bool EnableNonClientDpiScaling(HandleRef h) => true;
    public static bool IsProcessDPIAware() => true;
    public static void SetProcessDPIAware() { }
    public static N.DPI_HOSTING_BEHAVIOR GetThreadDpiHostingBehavior() => N.DPI_HOSTING_BEHAVIOR.DPI_HOSTING_BEHAVIOR_DEFAULT;
    public static DpiAwarenessContextHandle GetWindowDpiAwarenessContext(IntPtr h) => new(Dpi.Context);
    public static DpiAwarenessContextHandle SetThreadDpiAwarenessContext(DpiAwarenessContextHandle to) => new(Dpi.Context);
    public static bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b) => a == b;

    private static N.LOGFONT Font(double? size = null) => new()
    {
        lfHeight = Cells.On ? -(int)Cells.FontSize / Cells.Width : -(int)Math.Round((size ?? Look.Now.FontSize) * Screen.Primary.Scale),
        lfWeight = 400,
        lfCharSet = 1,
        lfQuality = 5,
        lfFaceName = Look.Now.Font,
    };
    public static bool SystemParametersInfo(int what, int n, N.NONCLIENTMETRICS m, int update)
    {
        (m.iBorderWidth, m.iScrollWidth, m.iScrollHeight, m.iCaptionWidth, m.iCaptionHeight) = (1, Metrics.Get(2), Metrics.Get(3), Metrics.Get(30), Metrics.Get(31));
        (m.iSmCaptionWidth, m.iSmCaptionHeight, m.iMenuWidth, m.iMenuHeight) = (Metrics.Get(52), Metrics.Get(53), Metrics.Get(54), Metrics.Get(55));
        (m.lfCaptionFont, m.lfSmCaptionFont, m.lfMenuFont, m.lfStatusFont, m.lfMessageFont) = (Font(), Font(), Font(), Font(), Font());
        return true;
    }
    public static bool SystemParametersInfo(int what, int n, N.ICONMETRICS m, int update)
    {
        (m.iHorzSpacing, m.iVertSpacing, m.iTitleWrap, m.lfFont) = (Metrics.Get(38), Metrics.Get(39), 1, Font());
        return true;
    }
    public static bool SystemParametersInfo(int what, int n, N.ANIMATIONINFO a, int update) { a.iMinAnimate = 1; return true; }
    public static bool SystemParametersInfo(int what, int n, ref N.HIGHCONTRAST_I c, int update) { c.dwFlags = 0x7E; return true; }
    public static bool SystemParametersInfo(int what, int n, ref N.RECT r, int update) 
    {
        r = R(Screen.OfProgram.Work);
        if (Cells.On) (r.top, r.bottom) = (2 * r.top, 2 * r.bottom);
        return true;
    }
    public static bool SystemParametersInfo(int what, int n, ref bool to, int ignore)
    {
        // Off are: a mouse that jumps to buttons, one that hides while typing, underlined keys, menus on the left and a preference for the keyboard.
        to = what is not (0x5F or 0x1020 or 0x100A or 0x1B or 0x44 or 0x1006 or 0x46);
        return true;
    }
    public static bool SystemParametersInfo(int what, int n, ref int to, int ignore)
    {
        to = what switch
        {
            0x05 => 1, 0x0A => 31, 0x16 => 1, 0x62 or 0x64 => 4, 0x66 => 400, 0x6A => 400, 0x68 or 0x6C => 3,
            0x2004 => 7, 0x2006 => 1, 0x200A => 2, 0x200C => 1400, 0x200E or 0x2010 => 1, 0x2012 => 1,
            _ => 0,
        };
        return true;
    }
    public static IntPtr RegisterPowerSettingNotification(IntPtr to, Guid* what, int flags) => 1;
    public static IntPtr UnregisterPowerSettingNotification(IntPtr h) => 1;

    public static IntPtr GetDC(HandleRef h) => 1;
    public static int ReleaseDC(HandleRef h, HandleRef dc) => 1;

    // Readers of the screen.

    public static void NotifyWinEvent(int e, HandleRef h, int kind, int id) { }
    public static bool IsWinEventHookInstalled(int e) => false;
    public static IntPtr SetWinEventHook(int from, int to, IntPtr module, N.WinEventProcDef call, uint process, uint thread, int flags) => 1;
    public static bool UnhookWinEvent(IntPtr h) => true;

    public static int MessageBeep(int kind) { Host.Current.Beep(); return 1; }
    public static int MessageBox(HandleRef h, string text, string title, int kind) => Desktop.ForCaller(() =>
        Host.Current.Ask(W(h) ?? Window.Active, text ?? "", title ?? "", kind) ?? Host.AskAbove?.Invoke(W(h) ?? Window.Active, text ?? "", title ?? "", kind) ?? Host.DefaultAnswer(kind));
}

internal static class Dpi
{
    /// <summary>The program knows the scale of the first screen and of no other.</summary>
    public static nint Context => -2;
}

internal static class Cursors
{
    public static unsafe Cursor? Open(string file)
    {
        byte[] b;
        try { b = System.IO.File.ReadAllBytes(file); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return null; }
        if (b.Length < 22 || b[0] != 0 || b[2] != 2) return null;
        // Where to point with it is in the list of pictures. The first one is taken.
        using var codec = SkiaSharp.SKCodec.Create(new SkiaSharp.SKMemoryStream(b));
        if (codec == null) return null;
        using var points = SkiaSharp.SKBitmap.Decode(codec);
        return points == null ? null : new() { Picture = SkiaSharp.SKImage.FromBitmap(points), HotX = b[10] | b[11] << 8, HotY = b[12] | b[13] << 8 };
    }

    public static unsafe Imaging.Bitmap Points(Cursor c)
    {
        var b = new Imaging.Bitmap(c.Picture?.Width ?? 32, c.Picture?.Height ?? 32, Imaging.PixelLayout.Pbgra32);
        c.Picture?.ReadPixels(new SkiaSharp.SKImageInfo(b.Width, b.Height, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Premul), (nint)b.Bits, b.Stride);
        return b;
    }
}
