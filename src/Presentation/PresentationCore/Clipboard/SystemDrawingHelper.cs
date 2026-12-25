#nullable enable
using System.IO;
using Windows.Win32.Graphics.Gdi;

namespace MS.Internal;

/// <summary>The bitmaps of System.Drawing exist on Windows only: here there are none.</summary>
internal static class SystemDrawingHelper
{
    internal static bool IsBitmap(object? data) => false;
    internal static bool IsImage(object? data) => false;
    internal static bool IsMetafile(object? data) => false;
    internal static HENHMETAFILE GetHandleFromMetafile(object? data) => default;
    internal static object? GetMetafileFromHemf(HENHMETAFILE hMetafile) => null;
    internal static object? GetBitmap(object? data) => null;
    internal static HBITMAP GetHBitmap(object? data, out int width, out int height)
    {
        width = height = 0;
        return default;
    }
    internal static HBITMAP GetHBitmapFromBitmap(object? data) => default;
    internal static HBITMAP ConvertMetafileToHBitmap(HENHMETAFILE handle) => default;
    internal static Stream? GetCommentFromGifStream(Stream stream) => null;
    internal static void SaveMetafileToImageStream(MemoryStream metafileStream, Stream imageStream) { }
    internal static object? GetBitmapFromBitmapSource(object source) => null;
}
