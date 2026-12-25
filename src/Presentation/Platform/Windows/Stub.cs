using System.Runtime.InteropServices;

namespace Portable.Windows;

/// <summary>
/// A window of Windows that nobody sees, for one that is no window of the system: an app may call Windows itself with the number of
/// its window, and gets an answer then. What it changes that way does not show. Everywhere else the number is 0, for none.
/// </summary>
public static partial class Stub
{
    private const nint MessageOnly = -3;

    [LibraryImport("user32", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(int exStyle, string type, string? name, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint more);
    [LibraryImport("user32")]
    private static partial int DestroyWindow(nint window);

    public static bool IsPossible => OperatingSystem.IsWindows();
    public static nint Make() => IsPossible ? CreateWindowEx(0, "STATIC", null, 0, 0, 0, 100, 100, MessageOnly, 0, 0, 0) : 0;
    public static void Drop(nint handle) { if (handle != 0) _ = DestroyWindow(handle); }
}
