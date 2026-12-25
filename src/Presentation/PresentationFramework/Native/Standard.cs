#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using WindowMessage = MS.Internal.Interop.WindowMessage;
using Window = Portable.Windows.Window;
using WindowClass = Portable.Windows.WindowClass;
using Region = Portable.Windows.Region;
using global::Standard;
using N = MS.Win32.NativeMethods;
using Real = Portable.Native;

// The windows' chrome of WPF has its own names for what Windows has. Here they lead to the same functions as the others.
namespace Portable.Standard;

internal static class User32
{
    private static HandleRef H(nint h) => new(null, h);

    public static bool AdjustWindowRectEx(ref RECT r, WS style, bool menu, WS_EX exStyle) => Real.User32.AdjustWindowRectEx(ref Unsafe.As<RECT, N.RECT>(ref r), (int)style, menu, (int)exStyle);
    public static bool ChangeWindowMessageFilter(WM m, global::Standard.MSGFLT how) => true;
    public static bool ChangeWindowMessageFilterEx(IntPtr h, WM m, global::Standard.MSGFLT how, ref global::Standard.CHANGEFILTERSTRUCT result) => true;
    public static IntPtr CreateWindowExW(WS_EX exStyle, string className, string name, WS style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr more) =>
        Window.Create(className, name, (int)style, (int)exStyle, x, y, width, height, parent)?.Handle ?? 0;
    public static short RegisterClassExW(ref WNDCLASSEX c)
    {
        var p = c.lpfnWndProc;
        return (short)WindowClass.Register(c.lpszClassName, p, (h, m, w, l) => p(h, (WM)m, w, l)).Atom;
    }
    public static bool UnregisterClass(IntPtr atom, IntPtr instance) => WindowClass.Unregister(atom);
    public static bool UnregisterClass(string name, IntPtr instance) => WindowClass.Find(name) is { } c && WindowClass.Unregister(c.Atom);
    public static IntPtr DefWindowProcW(IntPtr h, WM m, IntPtr w, IntPtr l) => Window.Find(h)?.Default((int)m, w, l) ?? 0;
    public static bool DestroyIcon(IntPtr h) => Real.User32.DestroyIcon(h);
    public static bool DestroyWindow(IntPtr h) => Real.User32.DestroyWindow(H(h));
    public static bool IsWindow(IntPtr h) => Real.User32.IsWindow(H(h));
    public static bool IsWindowVisible(IntPtr h) => Real.User32.IsWindowVisible(H(h));
    public static bool GetClientRect(IntPtr h, out RECT r)
    {
        r = default;
        return Real.User32.GetClientRect(H(h), ref Unsafe.As<RECT, N.RECT>(ref r));
    }
    public static bool GetWindowRect(IntPtr h, out RECT r)
    {
        r = default;
        return Real.User32.GetWindowRect(H(h), ref Unsafe.As<RECT, N.RECT>(ref r));
    }
    public static bool GetWindowPlacement(IntPtr h, WINDOWPLACEMENT to)
    {
        var p = new N.WINDOWPLACEMENT();
        if (!Real.User32.GetWindowPlacement(H(h), ref p)) return false;
        (to.flags, to.showCmd) = (p.flags, (SW)p.showCmd);
        (to.ptMinPosition, to.ptMaxPosition) = (new() { x = p.ptMinPosition_x, y = p.ptMinPosition_y }, new() { x = p.ptMaxPosition_x, y = p.ptMaxPosition_y });
        to.rcNormalPosition = new() { Left = p.rcNormalPosition_left, Top = p.rcNormalPosition_top, Right = p.rcNormalPosition_right, Bottom = p.rcNormalPosition_bottom };
        return true;
    }
    public static IntPtr MonitorFromWindow(IntPtr h, uint flags) => Real.User32.MonitorFromWindow(H(h), (int)flags);
    public static bool GetMonitorInfo(IntPtr h, MONITORINFO to)
    {
        var m = new N.MONITORINFOEX();
        if (!Real.User32.GetMonitorInfo(H(h), m)) return false;
        (to.rcMonitor, to.rcWork, to.dwFlags) = (Unsafe.As<N.RECT, RECT>(ref m.rcMonitor), Unsafe.As<N.RECT, RECT>(ref m.rcWork), m.dwFlags);
        return true;
    }
    public static bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int width, int height, SWP flags) => Real.User32.SetWindowPos(H(h), H(after), x, y, width, height, (int)flags);
    public static bool ShowWindow(IntPtr h, SW how) => Real.User32.ShowWindow(H(h), (int)how);
    public static IntPtr SetActiveWindow(IntPtr h) => Real.User32.SetActiveWindow(H(h));
    public static int SetWindowRgn(IntPtr h, IntPtr region, bool redraw)
    {
        if (Window.Find(h) is not { } w) return 0;
        w.SetRegion(region, redraw);
        return 1;
    }
    public static int SetClassLong(IntPtr h, GCLP what, int to) => 0;
    public static IntPtr SetClassLongPtr(IntPtr h, GCLP what, IntPtr to) => 0;

    public static bool PostMessage(IntPtr h, WM m, IntPtr w, IntPtr l) => Real.User32.PostMessage(H(h), (WindowMessage)(int)m, w, l);
    public static IntPtr SendMessage(IntPtr h, WM m, IntPtr w, IntPtr l) => Real.User32.SendMessage(h, (WindowMessage)(int)m, w, l);
    public static uint RegisterWindowMessage(string name) => (uint)Real.User32.RegisterWindowMessage(name);
    public static int SendInput(int count, ref INPUT inputs, int size) => 0;

    // The menu of the window belongs to the host.
    public static IntPtr GetSystemMenu(IntPtr h, bool revert) => 0;
    public static int EnableMenuItem(IntPtr menu, SC item, MF how) => -1;
    public static bool RemoveMenu(IntPtr menu, uint at, uint flags) => true;
    public static bool DrawMenuBar(IntPtr h) => true;
    public static uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr h, IntPtr more) => 0;

    public static int GetSystemMetrics(global::Standard.SM what) => Real.User32.GetSystemMetrics((MS.Internal.Interop.SM)(int)what);
    public static bool SystemParametersInfoW(SPI what, int n, ref HIGHCONTRAST c, SPIF update) { c.dwFlags = (HCF)0x7E; return true; }
    public static bool SystemParametersInfoW(SPI what, int n, ref NONCLIENTMETRICS m, SPIF update)
    {
        var from = new N.NONCLIENTMETRICS();
        Real.User32.SystemParametersInfo((int)what, n, from, (int)update);
        (m.iBorderWidth, m.iScrollWidth, m.iScrollHeight, m.iCaptionWidth, m.iCaptionHeight) = (from.iBorderWidth, from.iScrollWidth, from.iScrollHeight, from.iCaptionWidth, from.iCaptionHeight);
        (m.iSmCaptionWidth, m.iSmCaptionHeight, m.iMenuWidth, m.iMenuHeight) = (from.iSmCaptionWidth, from.iSmCaptionHeight, from.iMenuWidth, from.iMenuHeight);
        m.lfCaptionFont = m.lfSmCaptionFont = m.lfMenuFont = m.lfStatusFont = m.lfMessageFont = new() { lfHeight = from.lfMessageFont.lfHeight, lfWeight = from.lfMessageFont.lfWeight, lfFaceName = from.lfMessageFont.lfFaceName };
        return true;
    }
    public static bool SystemParametersInfoW(SPI what, int n, string to, SPIF update) => false;

    public static SafeDC GetDC(IntPtr h) => Gdi32.Dc(1);
    public static int ReleaseDC(IntPtr h, IntPtr dc) => 1;
    public static unsafe bool UpdateLayeredWindow(IntPtr h, IntPtr to, IntPtr at, IntPtr size, IntPtr from, IntPtr fromAt, int key, ref BLENDFUNCTION blend, ULW flags) =>
        Real.User32.UpdateLayeredWindow(h, to, (N.POINT*)at, (N.POINT*)size, from, (N.POINT*)fromAt, key, ref Unsafe.As<BLENDFUNCTION, N.BLENDFUNCTION>(ref blend), (int)flags);
    public static unsafe bool UpdateLayeredWindow(IntPtr h, SafeDC to, ref POINT at, ref SIZE size, SafeDC from, ref POINT fromAt, int key, ref BLENDFUNCTION blend, ULW flags)
    {
        fixed (POINT* p = &at, f = &fromAt) fixed (SIZE* s = &size)
            return Real.User32.UpdateLayeredWindow(h, to?.DangerousGetHandle() ?? 0, (N.POINT*)p, (N.POINT*)s, from?.DangerousGetHandle() ?? 0, (N.POINT*)f, key, ref Unsafe.As<BLENDFUNCTION, N.BLENDFUNCTION>(ref blend), (int)flags);
    }
}

internal static class Gdi32
{
    private static HandleRef H(nint h) => new(null, h);
    public static SafeDC Dc(nint h)
    {
        var dc = (SafeDC)Activator.CreateInstance(typeof(SafeDC), nonPublic: true)!;
        Marshal.InitHandle(dc, h);
        return dc;
    }

    public static CombineRgnResult CombineRgn(IntPtr to, IntPtr a, IntPtr b, RGN how) => (CombineRgnResult)Region.Combine(to, a, b, (int)how);
    public static IntPtr CreateRectRgn(int left, int top, int right, int bottom) => Region.Rectangle(left, top, right, bottom);
    public static IntPtr CreateRectRgnIndirect(ref RECT r) => Region.Rectangle(r.Left, r.Top, r.Right, r.Bottom);
    public static IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height) => Region.Round(left, top, right, bottom, width, height);
    public static IntPtr CreateSolidBrush(int color) => Handles.Add(new Brush(color));
    private sealed record Brush(int Color);

    public static SafeDC CreateCompatibleDC(IntPtr like) => Dc(Real.Gdi32.CreateCompatibleDC(H(like)));
    public static SafeDC CreateDC(string driver, string device, IntPtr output, IntPtr more) => Dc(Real.Gdi32.CreateCompatibleDC(H(0)));
    public static bool DeleteDC(IntPtr h) => Real.Gdi32.DeleteDC(H(h));
    public static bool DeleteObject(IntPtr h) => Real.Gdi32.DeleteObject(h);
    public static int GetDeviceCaps(SafeDC dc, DeviceCap what) => Real.Gdi32.GetDeviceCaps(H(dc?.DangerousGetHandle() ?? 0), (int)what);
    public static IntPtr GetStockObject(StockObject what) => Real.Gdi32.GetStockObject((int)what);
    public static IntPtr SelectObject(SafeDC dc, IntPtr what) => Real.Gdi32.SelectObject(H(dc.DangerousGetHandle()), what);
    public static IntPtr SelectObject(SafeDC dc, SafeHBITMAP what) => Real.Gdi32.SelectObject(H(dc.DangerousGetHandle()), what.DangerousGetHandle());
}

internal static class Kernel32
{
    public static int GetModuleFileName(IntPtr module, StringBuilder to, int size)
    {
        var name = Environment.ProcessPath ?? "";
        to.Clear().Append(name);
        return name.Length;
    }
    public static IntPtr GetModuleHandleW(string name) => 1;
    public static IntPtr LocalFree(IntPtr p)
    {
        Marshal.FreeHGlobal(p);
        return 0;
    }
    public static bool SetProcessWorkingSetSize(IntPtr process, IntPtr least, IntPtr most) => true;
}

internal static class Shell32
{
    private static string? _id;
    public static HRESULT GetCurrentProcessExplicitAppUserModelID(out string? id) { id = _id; return id == null ? HRESULT.E_FAIL : HRESULT.S_OK; }
    public static void SetCurrentProcessExplicitAppUserModelID(string id) => _id = id;
    public static void SHAddToRecentDocs(SHARD how, string file) { }
    public static void SHAddToRecentDocs(SHARD how, IShellLinkW link) { }
}

// The frame that Windows makes of glass: there is none, and what asks for it draws its own. Only macOS shows its buttons on it.
internal static class DwmApi
{
    public static bool DwmIsCompositionEnabled() => true;
    public static bool DwmDefWindowProc(IntPtr h, WM m, IntPtr w, IntPtr l, out IntPtr result) { result = 0; return false; }
    public static HRESULT DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m) { Window.Find(h)?.SetGlass(m.cyTopHeight); return HRESULT.S_OK; }
    public static HRESULT DwmGetColorizationColor(out uint color, out bool opaque) { (color, opaque) = (0xC40078D7, true); return HRESULT.S_OK; }
    public static int DwmGetWindowAttribute(IntPtr h, DWMWA what, ref int value, int size) => unchecked((int)0x80070057);
    public static HRESULT DwmSetWindowAttribute(IntPtr h, DWMWA what, ref int value, int size) => HRESULT.S_OK;
    public static void DwmInvalidateIconicBitmaps(IntPtr h) { }
}

internal static class UxTheme
{
    public static bool IsThemeActive() => Real.UxTheme.IsThemeActive() != 0;
    public static HRESULT GetCurrentThemeName(StringBuilder name, int nameLength, StringBuilder color, int colorLength, StringBuilder size, int sizeLength) =>
        new((uint)Real.UxTheme.GetCurrentThemeName(name, nameLength, color, colorLength, size, sizeLength));
    public static void SetWindowThemeAttribute(IntPtr h, WINDOWTHEMEATTRIBUTETYPE what, ref WTA_OPTIONS to, uint size) { }
}
