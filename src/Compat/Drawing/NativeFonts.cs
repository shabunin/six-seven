using System.Runtime.InteropServices;

namespace Portable.Drawing;

/// <summary>Direct imports of user32 and gdi32 share the drawing library's handles.</summary>
public static unsafe class NativeFonts
{
    public static void Register() => WindowsLibraries.RegisterDrawing(typeof(User), typeof(Gdi));

    private static class User
    {
        [UnmanagedCallersOnly] public static nint GetDC(nint window) => Flat.GetDC(window);
        [UnmanagedCallersOnly] public static int ReleaseDC(nint window, nint dc) => Flat.ReleaseDC(window, dc);
    }

    private static class Gdi
    {
        [UnmanagedCallersOnly] public static nint CreateCompatibleDC(nint dc) => Flat.CreateCompatibleDC(dc);
        [UnmanagedCallersOnly] public static nint CreateDC(nint driver, nint device, nint port, nint mode) => Flat.GetDC(0);
        [UnmanagedCallersOnly] public static int DeleteDC(nint dc) => Flat.DeleteDC(dc);
        [UnmanagedCallersOnly] public static int DeleteObject(nint handle) => Flat.DeleteObject(handle);
        [UnmanagedCallersOnly] public static nint GetStockObject(int index) => Flat.GetStockObject(index);
        [UnmanagedCallersOnly] public static nint CreateFontIndirectW(Flat.LogFont* font) => font == null ? 0 : Flat.CreateFontIndirectW(font);
        [UnmanagedCallersOnly] public static nint SelectObject(nint dc, nint handle) => Flat.SelectObject(dc, handle);
        [UnmanagedCallersOnly] public static int GetDeviceCaps(nint dc, int index) => Flat.GetDeviceCaps(dc, index);
        [UnmanagedCallersOnly] public static uint GetFontData(nint dc, uint table, uint offset, byte* destination, uint size)
        {
            try { return Flat.GetFontData(dc, table, offset, destination, size); }
            catch (Exception) { return uint.MaxValue; } // No exception may cross the native boundary.
        }
    }
}
