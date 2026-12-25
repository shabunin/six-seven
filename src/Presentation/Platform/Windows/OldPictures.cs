using System.Runtime.InteropServices;
using Portable.Imaging;

namespace Portable.Windows;

/// <summary>Bitmaps and icons that a program got as a number, from System.Drawing or on Windows from Windows itself.</summary>
public static unsafe partial class OldPictures
{
    /// <param name="alpha">What the fourth byte of a point is: 0 how much one sees, 1 the same with the colours multiplied, 2 nothing.</param>
    public static Bitmap? OfBitmap(nint h, int alpha)
    {
        if (OperatingSystem.IsWindows() && GetObjectType(h) == 7) return Read(h, alpha);
        if (Handles.Find<Picture>(h) is not { } p) return null;
        return p.Layout.Bits() != 32 ? Bitmap.Of(p) : Called(p, alpha);
    }
    private static PixelLayout LayoutOf(int alpha) => alpha switch { 0 => PixelLayout.Bgra32, 1 => PixelLayout.Pbgra32, _ => PixelLayout.Bgr32 };
    private static Bitmap Called(Picture p, int alpha)
    {
        var b = new Bitmap(p.Width, p.Height, LayoutOf(alpha));
        p.Copy(new(0, 0, b.Width, b.Height), b.Stride, b.Bits);
        return b;
    }

    /// <summary>An icon of Windows. Those of ours are known as <see cref="Cursor"/>.</summary>
    public static Bitmap? OfIcon(nint h)
    {
        if (!OperatingSystem.IsWindows() || GetIconInfo(h, out var i) == 0) return null;
        try
        {
            if (Read(i.Mask, 2) is not { } mask) return null;
            if (i.Colors == 0)
            {
                // Only black and white: above what one sees through, and below it the points.
                var half = new Bitmap(mask.Width, mask.Height / 2, PixelLayout.Bgra32);
                for (var n = 0; n < half.Width * half.Height; n++) ((uint*)half.Bits)[n] = Seen(mask, n) ? ((uint*)mask.Bits)[n + half.Width * half.Height] | 0xFF000000 : 0;
                return half;
            }
            if (Read(i.Colors, 0) is not { } b) return null;
            var all = new Span<uint>(b.Bits, b.Width * b.Height);
            if (!i.HasAlpha(all) && mask.Width == b.Width && mask.Height == b.Height)
                for (var n = 0; n < all.Length; n++) all[n] = Seen(mask, n) ? all[n] | 0xFF000000 : 0;
            return b;
        }
        finally { _ = DeleteObject(i.Mask); if (i.Colors != 0) _ = DeleteObject(i.Colors); }
    }
    private static bool Seen(Bitmap mask, int n) => (((uint*)mask.Bits)[n] & 0xFFFFFF) == 0;

    private static Bitmap? Read(nint h, int alpha)
    {
        Info o;
        if (GetObjectW(h, sizeof(Info), &o) == 0 || o.Width <= 0 || o.Height <= 0) return null;
        var b = new Bitmap(o.Width, o.Height, o.Bits == 32 ? LayoutOf(alpha) : PixelLayout.Bgr32);
        var head = new Head { Size = sizeof(Head), Width = o.Width, Height = -o.Height, Planes = 1, Bits = 32 };
        var dc = GetDC(0);
        try { return GetDIBits(dc, h, 0, (uint)o.Height, b.Bits, &head, 0) == 0 ? null : b; }
        finally { _ = ReleaseDC(0, dc); }
    }

    private struct Info { public int Type, Width, Height, Stride; public short Planes, Bits; public nint Points; }
    private struct Head { public int Size, Width, Height; public short Planes, Bits; public int Compression, Bytes, X, Y, Used, Important; }
    private struct IconInfo
    {
        public int IsIcon, X, Y; public nint Mask, Colors;
        public readonly bool HasAlpha(Span<uint> all) { foreach (var p in all) if (p >> 24 != 0) return true; return false; }
    }
    [LibraryImport("gdi32")] private static partial uint GetObjectType(nint h);
    [LibraryImport("gdi32")] private static partial int GetObjectW(nint h, int size, void* to);
    [LibraryImport("gdi32")] private static partial int GetDIBits(nint dc, nint h, uint first, uint count, void* to, Head* head, uint usage);
    [LibraryImport("gdi32")] private static partial int DeleteObject(nint h);
    [LibraryImport("user32")] private static partial nint GetDC(nint window);
    [LibraryImport("user32")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("user32")] private static partial int GetIconInfo(nint h, out IconInfo to);
}
