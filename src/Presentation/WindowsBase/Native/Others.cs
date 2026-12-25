#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using MS.Internal.Interop;
using MS.Win32;
using Portable.Windows;
using N = MS.Win32.NativeMethods;
using U = MS.Win32.UnsafeNativeMethods;

namespace Portable.Native;

/// <summary>Reports for the tracing of Windows. Nobody listens.</summary>
internal static unsafe class Advapi32
{
    public static uint EventRegister(ref Guid id, MS.Win32.ManifestEtw.EtwEnableCallback call, void* context, ref ulong handle) { handle = 1; return 0; }
    public static uint EventUnregister(ulong handle) => 0;
    public static uint EventWrite(ulong handle, ref MS.Win32.ManifestEtw.EventDescriptor what, uint count, MS.Utility.EventData* data) => 0;
}

/// <summary>Ways to type that need more than keys. The host takes care of them and hands over finished text.</summary>
internal static class Imm32
{
    public static IntPtr ImmGetContext(HandleRef h) => 0;
    public static bool ImmReleaseContext(HandleRef h, HandleRef c) => true;
    public static IntPtr ImmAssociateContext(HandleRef h, HandleRef c) => 0;
    public static IntPtr ImmGetDefaultIMEWnd(HandleRef h) => 0;
    public static bool ImmGetOpenStatus(HandleRef c) => false;
    public static bool ImmSetOpenStatus(HandleRef c, bool open) => true;
    public static bool ImmGetConversionStatus(HandleRef c, ref int conversion, ref int sentence) => false;
    public static bool ImmSetConversionStatus(HandleRef c, int conversion, int sentence) => true;
    public static int ImmGetProperty(HandleRef layout, int flags) => 0;
    public static bool ImmNotifyIME(HandleRef c, int action, int index, int value) => true;
    public static int ImmSetCandidateWindow(HandleRef c, ref N.CANDIDATEFORM place) => 1;
    public static int ImmSetCompositionWindow(HandleRef c, ref N.COMPOSITIONFORM place) => 1;
    public static int ImmGetCompositionString(HandleRef c, int index, byte[] to, int length) => 0;
    public static int ImmGetCompositionString(HandleRef c, int index, char[] to, int length) => 0;
    public static int ImmGetCompositionString(HandleRef c, int index, int[] to, int length) => 0;
    public static int ImmGetCompositionString(HandleRef c, int index, IntPtr to, int length) => 0;
}

internal static unsafe class Shcore
{
    public static uint GetDpiForMonitor(HandleRef h, N.MONITOR_DPI_TYPE type, out uint x, out uint y)
    {
        x = y = (uint)Math.Round(96 * (Screen.Find(h.Handle) ?? Screen.Primary).Scale);
        return 0;
    }
    /// <summary>The program knows the scale of the first screen and of no other.</summary>
    public static uint GetProcessDpiAwareness(HandleRef process, out IntPtr awareness) { awareness = 1; return 0; }
}

internal static class UxTheme
{
    public static int IsThemeActive() => global::Portable.Look.Now.Theme.Length > 0 ? 1 : 0;
    public static int GetCurrentThemeName(StringBuilder name, int nameLength, StringBuilder color, int colorLength, StringBuilder size, int sizeLength)
    {
        var look = global::Portable.Look.Now;
        name?.Append($@"C:\Windows\resources\themes\{look.Theme}\{look.Theme}.msstyles".Replace('\\', System.IO.Path.DirectorySeparatorChar));
        color?.Append(look.Colour);
        size?.Append("NormalSize");
        return 0;
    }
    public static int SetWindowTheme(HandleRef h, string app, string ids) => 0;
    public static bool BeginPanningFeedback(HandleRef h) => true;
    public static bool EndPanningFeedback(HandleRef h, bool animate) => true;
    public static bool UpdatePanningFeedback(HandleRef h, int x, int y, bool inertia) => true;
}

internal static unsafe class Wtsapi32
{
    public static bool WTSRegisterSessionNotification(IntPtr h, uint flags) => true;
    public static bool WTSUnRegisterSessionNotification(IntPtr h) => true;
    public static bool WTSFreeMemory(IntPtr p) => true;
    public static bool WTSQuerySessionInformation(IntPtr server, int session, N.WTS_INFO_CLASS what, out IntPtr to, out int size) { (to, size) = (0, 0); return false; }
}

internal static class Winmm
{
    public static bool PlaySound(string name, IntPtr module, SafeNativeMethods.PlaySoundFlags flags) => true;
}

internal static partial class Urlmon
{
    public static int CoInternetSetFeatureEnabled(int feature, int flags, bool on) => 0;
}

internal static class Shell32
{
    public static int ExtractIconEx(string file, int index, out N.IconHandle large, out N.IconHandle small, int count)
    {
        (large, small) = (N.IconHandle.GetInvalidIcon(), N.IconHandle.GetInvalidIcon());
        return 0;
    }
    public static IntPtr ShellExecute(HandleRef h, string verb, string file, string arguments, string folder, int show)
    {
        Open(file);
        return 42;
    }
    public static bool ShellExecuteEx(U.ShellExecuteInfo i)
    {
        Open(i.lpFile);
        return true;
    }
    private static void Open(string what) => Desktop.ForCaller(() => { Host.Current.Open(what); return true; });
}

/// <summary>Memory the parts of Windows hand to each other.</summary>
internal static class Oleaut32
{
    public static IntPtr SysAllocString(string s) => Marshal.StringToBSTR(s);
    public static void SysFreeString(IntPtr p) => Marshal.FreeBSTR(p);
    public static int VariantClear(IntPtr p) => 0;
}

/// <summary>Dragging things from one place to another, within the program.</summary>
internal static class Ole32
{
    private static readonly Dictionary<nint, U.IOleDropTarget> Targets = [];

    public static int OleInitialize(IntPtr reserved) => 0;
    public static int OleUninitialize() => 0;
    public static int CoInitialize(IntPtr reserved) => 0;
    public static void CoUninitialize() { }
    public static int RegisterDragDrop(HandleRef h, U.IOleDropTarget target) { lock (Targets) Targets[h.Handle] = target; return 0; }
    public static int RevokeDragDrop(HandleRef h) { lock (Targets) Targets.Remove(h.Handle); return 0; }

    private static U.IOleDropTarget? At(int x, int y)
    {
        for (var w = Window.At(x, y); w != null; w = w.Parent)
            lock (Targets) if (Targets.TryGetValue(w.Handle, out var t)) return t;
        return null;
    }

    private const int Dropped = 0x40100, Cancelled = 0x40101;

    public static void DoDragDrop(System.Runtime.InteropServices.ComTypes.IDataObject data, U.IOleDropSource source, int allowed, int[] result)
    {
        try { Drag(data, source, allowed, result); }
        finally { Desktop.Current.MayDrop = null; }
    }

    private static void Drag(System.Runtime.InteropServices.ComTypes.IDataObject data, U.IOleDropSource source, int allowed, int[] result)
    {
        static int State() => (Keys.IsDown(1) ? 1 : 0) | (Keys.IsDown(2) ? 2 : 0) | (Keys.IsDown(0x10) ? 4 : 0) | (Keys.IsDown(0x11) ? 8 : 0) | (Keys.IsDown(4) ? 16 : 0) | (Keys.IsDown(0x12) ? 32 : 0);
        static long Place() { var (x, y) = Mouse.Position; return (uint)x | (long)y << 32; }

        var queue = MessageQueue.Current;
        U.IOleDropTarget? over = null;
        var effect = 0;
        result[0] = 0;
        // While something is dragged, the window it comes from gets the mouse wherever it goes.
        var owner = Window.Find(WindowAt()) ?? Window.Active;
        var escape = 0;
        void Step()
        {
            var (x, y) = Mouse.Position;
            var now = At(x, y);
            effect = allowed;
            if (now != over)
            {
                over?.OleDragLeave();
                over = now;
                over?.OleDragEnter(data, State(), Place(), ref effect);
            }
            else over?.OleDragOver(State(), Place(), ref effect);
            if (over == null) effect = 0;
            effect &= allowed;
            Desktop.Current.MayDrop = effect != 0;
            if (source.OleGiveFeedback(effect) == 0x40102) Cursor.Set(effect == 0 ? 32648 : Cursor.Arrow);
        }
        Mouse.Capture(owner);
        Step();
        while (true)
        {
            if (!queue.Get(out var m, 0, 0, 0)) { queue.Quit((int)m.W); break; }
            var input = m.Kind is >= 0x200 and <= 0x20E or >= WM.KeyDown and <= WM.SysChar;
            if (!input)
            {
                queue.Translate(m);
                queue.Dispatch(m);
                if (Mouse.Captured != owner) { over?.OleDragLeave(); return; }
                continue;
            }
            if (m.Kind == WM.KeyDown && m.W == 0x1B) escape = 1;
            var answer = source.OleQueryContinueDrag(escape, State());
            if (answer == Cancelled) { over?.OleDragLeave(); break; }
            if (answer == Dropped)
            {
                Step();
                if (over != null && effect != 0)
                {
                    var last = allowed;
                    over.OleDrop(data, State(), Place(), ref last);
                    result[0] = last & allowed;
                }
                else over?.OleDragLeave();
                break;
            }
            Step();
        }
        if (Mouse.Captured == owner) Mouse.Capture(null);

        static nint WindowAt() { var (x, y) = Mouse.Position; return Window.At(x, y)?.Handle ?? 0; }
    }
}

// The text services of Windows (handwriting, speech, the newer input methods): WPF does without them when there is no manager.
internal static class Msctf
{
    private const int NotThere = unchecked((int)0x80004005);
    public static int TF_CreateThreadMgr(out U.ITfThreadMgr? manager) { manager = null; return NotThere; }
    public static int TF_CreateInputProcessorProfiles(out U.ITfInputProcessorProfiles? profiles) { profiles = null; return NotThere; }
    public static int TF_CreateDisplayAttributeMgr(out U.ITfDisplayAttributeMgr? manager) { manager = null; return NotThere; }
    public static int TF_CreateCategoryMgr(out U.ITfCategoryMgr? manager) { manager = null; return NotThere; }
}

internal static partial class Urlmon
{
    public static HRESULT ObtainUserAgentString(int option, StringBuilder name, ref int length)
    {
        name?.Append("Mozilla/4.0 (compatible; MSIE 7.0)");
        length = 35;
        return HRESULT.S_OK;
    }
}

/// <summary>Windows keeps cookies for all its programs. There are none here.</summary>
internal static class Wininet
{
    public static bool InternetGetCookieExW(string url, string name, StringBuilder data, ref uint size, uint flags, IntPtr reserved) { size = 0; return false; }
    public static uint InternetSetCookieExW(string url, string name, string data, uint flags, string header) => 1;
}
