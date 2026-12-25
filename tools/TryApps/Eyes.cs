using System.Windows;

namespace SixSeven.TryApps;

/// <summary>Draws a window as it would be on a screen that nobody sees.</summary>
internal static class Eyes
{
    /// <summary>Look inside the vendor rectangle only. Host chrome cannot make a blank panel pass.</summary>
    public static bool HasContent(Window window, FrameworkElement panel, string path)
    {
        using var bitmap = SkiaSharp.SKBitmap.Decode(path);
        if (bitmap == null) return false;
        var at = panel.TranslatePoint(new Point(), window);
        int left = Math.Max(0, (int)at.X + 3), top = Math.Max(0, (int)at.Y + 3);
        int right = Math.Min(bitmap.Width, (int)(at.X + panel.ActualWidth) - 3);
        int bottom = Math.Min(bitmap.Height, (int)(at.Y + panel.ActualHeight) - 3);
        int edges = 0;
        for (int y = top; y < bottom; y += 2)
            for (int x = left + 2; x < right; x += 2)
            {
                var a = bitmap.GetPixel(x - 2, y);
                var b = bitmap.GetPixel(x, y);
                if (Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue) > 90 && ++edges >= 32) return true;
            }
        return false;
    }

    public static byte[]? Draw(Window w)
    {
        if (Portable.Windows.Window.Find(new System.Windows.Interop.WindowInteropHelper(w).Handle) is not { } native) return null;
        using var b = new SkiaSharp.SKBitmap(native.Client.Width, native.Client.Height);
        using (var c = new SkiaSharp.SKCanvas(b)) native.DrawWithInside(c);
        using var data = b.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
