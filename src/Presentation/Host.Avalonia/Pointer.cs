using System.Runtime.InteropServices;

namespace Portable.Windows.On;

/// <summary>
/// Where the mouse is on the screen right now, from the system itself. An event tells only where it was in its window, and that is of no
/// use while the window goes with the mouse.
/// </summary>
internal static partial class Pointer
{
    [StructLayout(LayoutKind.Sequential)] private struct Whole { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Real { public double X, Y; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out Whole to);

    private const string Graphics = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [LibraryImport(Graphics)] private static partial nint CGEventCreate(nint source);
    [LibraryImport(Graphics)] private static partial Real CGEventGetLocation(nint of);
    [LibraryImport(Foundation)] private static partial void CFRelease(nint what);

    /// <returns>Null when the system does not tell.</returns>
    internal static (int X, int Y)? Now()
    {
        if (OperatingSystem.IsLinux()) return X11.Pointer();
        if (OperatingSystem.IsWindows()) return GetCursorPos(out var p) ? (p.X, p.Y) : null;
        if (!OperatingSystem.IsMacOS() || CGEventCreate(0) is not (not 0 and var e)) return null;
        var at = CGEventGetLocation(e);
        CFRelease(e);
        return ((int)Math.Floor(at.X), (int)Math.Floor(at.Y));
    }
}
