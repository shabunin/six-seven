#nullable enable
using System;
using System.Runtime.InteropServices;
using Own = System.Windows.Controls.Ribbon.NativeMethods;
using Shared = MS.Win32.NativeMethods;

// Ribbon has structures of its own for a few functions: these pass them on to the ones that WindowsBase has.
namespace Portable.Ribbon;

internal static class User32
{
    public static IntPtr MonitorFromRect(ref Own.RECT r, int flags)
    {
        var shared = new Shared.RECT(r.left, r.top, r.right, r.bottom);
        return Portable.Native.User32.MonitorFromRect(ref shared, flags);
    }

    public static bool GetMonitorInfo(HandleRef monitor, Own.MONITORINFOEX to)
    {
        var shared = new Shared.MONITORINFOEX();
        if (!Portable.Native.User32.GetMonitorInfo(monitor, shared)) return false;
        (to.rcMonitor, to.rcWork, to.dwFlags) = (Of(shared.rcMonitor), Of(shared.rcWork), shared.dwFlags);
        return true;
    }

    private static Own.RECT Of(Shared.RECT r) => new() { left = r.left, top = r.top, right = r.right, bottom = r.bottom };
}
