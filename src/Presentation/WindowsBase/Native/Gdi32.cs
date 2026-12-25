#nullable enable
using System;
using System.Runtime.InteropServices;
using MS.Win32;
using Portable.Imaging;
using Portable.Windows;
using SkiaSharp;
using N = MS.Win32.NativeMethods;

namespace Portable.Native;

/// <summary>Pictures in memory, as far as icons and pointers are made of them.</summary>
internal static unsafe class Gdi32
{
    private sealed class Context { public nint Bitmap; }

    public static IntPtr CreateCompatibleDC(HandleRef like) => Handles.Add(new Context());
    public static bool DeleteDC(HandleRef h) { Handles.Release(h.Handle); return true; }
    public static bool DeleteObject(HandleRef h) => DeleteObject(h.Handle);
    public static bool DeleteObject(IntPtr h) { Handles.Release(h); return true; }
    public static IntPtr GetStockObject(int what) => 0x100 + what;

    public static IntPtr SelectObject(HandleRef dc, IntPtr what)
    {
        if (Handles.Find<Context>(dc.Handle) is not { } c) return 0;
        var old = c.Bitmap;
        c.Bitmap = what;
        return old == 0 ? 1 : old;
    }
    public static Bitmap? BitmapIn(nint dc) => Handles.Find<Context>(dc) is { } c ? Handles.Find<Bitmap>(c.Bitmap) : null;

    public static int GetDeviceCaps(HandleRef dc, int what) => what switch
    {
        8 or 118 => Screen.Primary.Bounds.Width,
        10 or 117 => Screen.Primary.Bounds.Height,
        12 => 32,
        14 => 1,
        88 or 90 when Cells.On => 96 / Cells.Width,
        88 or 90 => (int)Math.Round(96 * Screen.Primary.Scale),
        116 => 60,
        _ => 0,
    };

    private static N.BitmapHandle Owned(Bitmap b) => N.BitmapHandle.CreateFromHandle(Handles.Add(b));

    public static N.BitmapHandle CreateBitmap(int width, int height, int planes, int bits, byte[] points)
    {
        var b = new Bitmap(width, height, bits == 1 ? PixelLayout.BlackWhite : PixelLayout.Bgra32, (width * bits + 15) / 16 * 2);
        points?.AsSpan(0, (int)Math.Min(points.Length, b.Size)).CopyTo(new(b.Bits, (int)b.Size));
        return Owned(b);
    }
    public static IntPtr CreateCompatibleBitmap(HandleRef dc, int width, int height) => Handles.Add(new Bitmap(width, height, PixelLayout.Bgr32));

    public static N.BitmapHandle CreateDIBSection(HandleRef dc, ref N.BITMAPINFO i, int use, ref IntPtr bits, UnsafeNativeMethods.SafeFileMappingHandle section, int offset)
    {
        var b = new Bitmap(i.bmiHeader_biWidth, Math.Abs(i.bmiHeader_biHeight), i.bmiHeader_biBitCount switch { 1 => PixelLayout.BlackWhite, 16 => PixelLayout.Bgr555, 24 => PixelLayout.Bgr24, _ => PixelLayout.Pbgra32 }, (i.bmiHeader_biWidth * i.bmiHeader_biBitCount + 31) / 32 * 4);
        bits = (nint)b.Bits;
        return Owned(b);
    }

    public static int GetObject(HandleRef h, int size, N.BITMAP to)
    {
        if (Handles.Find<Bitmap>(h.Handle) is not { } b) return 0;
        (to.bmWidth, to.bmHeight, to.bmWidthBytes, to.bmPlanes, to.bmBitsPixel) = (b.Width, b.Height, b.Stride, 1, (short)b.Layout.Bits());
        return size;
    }
    public static int GetBitmapBits(HandleRef h, int size, byte[] to)
    {
        if (Handles.Find<Bitmap>(h.Handle) is not { } b) return 0;
        var n = (int)Math.Min(Math.Min(size, to.Length), b.Size);
        new ReadOnlySpan<byte>(b.Bits, n).CopyTo(to);
        return n;
    }

    /// <summary>The bitmap as something to draw a window with.</summary>
    public static SKPicture Drawn(Bitmap b)
    {
        using var r = new SKPictureRecorder();
        using var i = b.ToImage();
        r.BeginRecording(new(0, 0, b.Width, b.Height)).DrawImage(i, 0, 0);
        return r.EndRecording();
    }
}
