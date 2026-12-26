using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Portable.Imaging;
using Portable.Windows;
using SkiaSharp;

namespace Portable.Drawing;

/// <summary>What older functions of Windows draw on.</summary>
internal sealed class Dc(GpBitmap? bitmap) : IDisposable
{
    public GpBitmap? Bitmap = bitmap;
    /// <summary>For a printer: what it prints.</summary>
    public Pages? Pages;
    public IGround? Ground => Bitmap ?? (IGround?)Pages;
    public bool IsMemory;
    public SKPointI Origin, Window;
    public GpRegion Clip = new();
    public uint Text, Back = 0xFFFFFF;
    public int Opaque = 2, Map = 1, Mix = 13;
    /// <summary>By what they are: the numbers of what is chosen.</summary>
    public Dictionary<Type, nint> Chosen = [];
    private readonly List<(SKPointI, SKPointI, GpRegion, Dictionary<Type, nint>)> _kept = [];

    public GpFont? Font => Chosen.TryGetValue(typeof(GdiFont), out var f) && Handles.Find<GdiFont>(f) is { } g ? Flat.FontOf(g.Log) : null;

    public int Keep() { _kept.Add((Origin, Window, Clip.Clone(), new(Chosen))); return _kept.Count; }
    public bool Back_(int to)
    {
        // Below 0 it counts from the last one.
        if (to < 0) to += _kept.Count + 1;
        if (to < 1 || to > _kept.Count) return false;
        (Origin, Window, Clip, Chosen) = _kept[to - 1];
        _kept.RemoveRange(to - 1, _kept.Count - to + 1);
        return true;
    }
    public void Draw(Action<GpGraphics> draw) { if (Ground != null) draw(new(this)); }
    public void Dispose() => Bitmap?.Sync();
}

/// <summary>An icon as older parts of Windows hand it on. System.Drawing asks it for a file.</summary>
internal static unsafe class OldPicture
{
    private struct Head { public nint* Table; public nint Icon; public int Count; }
    private static readonly nint* Table = Make();
    private static nint* Make()
    {
        var t = (nint*)NativeMemory.Alloc(17, (nuint)sizeof(nint));
        for (var i = 0; i < 17; i++) t[i] = (nint)(delegate* unmanaged[Stdcall]<int>)&None;
        t[0] = (nint)(delegate* unmanaged[Stdcall]<Head*, Guid*, Head**, int>)&Query;
        t[1] = (nint)(delegate* unmanaged[Stdcall]<Head*, int>)&AddRef;
        t[2] = (nint)(delegate* unmanaged[Stdcall]<Head*, int>)&Release;
        t[3] = (nint)(delegate* unmanaged[Stdcall]<Head*, int*, int>)&Handle;
        t[5] = (nint)(delegate* unmanaged[Stdcall]<Head*, short*, int>)&Kind;
        t[15] = (nint)(delegate* unmanaged[Stdcall]<Head*, nint, int, int*, int>)&Save;
        return t;
    }
    public static nint Of(nint icon)
    {
        var h = (Head*)NativeMemory.Alloc((nuint)sizeof(Head));
        *h = new() { Table = Table, Icon = icon, Count = 1 };
        Handles.AddRef(icon);
        return (nint)h;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int None() => unchecked((int)0x80004001);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Query(Head* me, Guid* what, Head** to) { *to = me; return Interlocked.Increment(ref me->Count) > 0 ? 0 : 1; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int AddRef(Head* me) => Interlocked.Increment(ref me->Count);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Release(Head* me)
    {
        var left = Interlocked.Decrement(ref me->Count);
        if (left == 0) { Handles.Release(me->Icon); NativeMemory.Free(me); }
        return left;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Handle(Head* me, int* to) { *to = (int)me->Icon; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Kind(Head* me, short* to) { *to = 3; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Save(Head* me, nint stream, int copy, int* size)
    {
        try
        {
            if (Handles.Find<Cursor>(me->Icon)?.Picture is not { } p) return unchecked((int)0x80004005);
            var file = FileOf(p);
            new ComStream(stream).Write(file, 0, file.Length);
            if (size != null) *size = file.Length;
            return 0;
        }
        catch (Exception e) { return Marshal.GetHRForException(e); }
    }

    /// <summary>An .ico file with one picture: colours with alpha, the lowest row first, and after them the mask.</summary>
    public static byte[] FileOf(SKImage icon)
    {
        using var b = Gui.PointsOf(icon, Formats.Argb32);
        var (row, mask) = (4 * b.Width, (b.Width + 31) / 32 * 4);
        var size = 40 + (row + mask) * b.Height;
        var f = new byte[22 + size];
        void Int(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(at), value);
        (f[2], f[4], f[6], f[7], f[10], f[12]) = (1, 1, (byte)b.Width, (byte)b.Height, 1, 32);
        Int(14, size); Int(18, 22); Int(22, 40); Int(26, b.Width); Int(30, 2 * b.Height);
        (f[34], f[36]) = (1, 32);
        Int(42, (row + mask) * b.Height);
        for (var y = 0; y < b.Height; y++)
        {
            var line = new ReadOnlySpan<byte>(b.Row(b.Height - 1 - y), row);
            line.CopyTo(f.AsSpan(62 + y * row));
            for (var x = 0; x < b.Width; x++) if (line[4 * x + 3] == 0) f[62 + b.Height * row + y * mask + (x >> 3)] |= (byte)(0x80 >> (x & 7));
        }
        return f;
    }
}

internal sealed record GdiFont(Flat.LogFont Log);
internal sealed record Stock(int Kind);

/// <summary>What belongs to the system: its font, its screen, its pictures.</summary>
internal static class Gui
{
    private static readonly Dictionary<int, nint> Icons = [], Objects = [];

    public static GpFont Font { get; } = new(GpFamily.Any("Segoe UI", "Arial"), 12, 0, 0);
    public static Flat.LogFont Log(string name, int height)
    {
        var l = new Flat.LogFont { Height = -height, Weight = 400, CharSet = 1, Quality = 5 };
        unsafe { for (var i = 0; i < name.Length; i++) l.Name[i] = name[i]; }
        return l;
    }

    public static SKSizeI Screen
    {
        get
        {
            // A program without windows has no screen, and one in a terminal has cells.
            try { if (!Cells.On && Portable.Windows.Screen.Primary.Bounds is { Width: > 0 } b) return new(b.Width, b.Height); }
            catch (InvalidOperationException) { }
            return new(1920, 1080);
        }
    }

    public static nint Object(int what)
    {
        lock (Objects)
            return Objects.TryGetValue(what, out var h) ? h : Objects[what] = Handles.Add(what is >= 10 and <= 17 ? new GdiFont(Log("Microsoft Sans Serif", 11) with { CharSet = 0 }) : new Stock(what is 6 or 7 or 8 or 19 ? 1 : what == 15 ? 5 : 2));
    }

    public static nint IconOf(int what)
    {
        lock (Icons) return Icons.TryGetValue(what, out var h) ? h : Icons[what] = Handles.Add(new Cursor { Picture = Draw(what, 32) });
    }

    /// <summary>The numbers are those of Windows: 32512 program, 32513 stop, 32514 question, 32515 warning, 32516 information, 32518 shield; 0 a file.</summary>
    public static SKImage Draw(int what, int size)
    {
        using var s = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        var c = s.Canvas;
        c.Scale(size / 32f);
        using var p = new SKPaint { IsAntialias = true };
        void Fill(uint color, Action<SKPath> make) { using var path = new SKPath(); make(path); p.Style = SKPaintStyle.Fill; p.Color = color; c.DrawPath(path, p); }
        void Line(uint color, float width, params SKPoint[] at) { using var path = new SKPath(); path.AddPoly(at, false); (p.Style, p.Color, p.StrokeWidth, p.StrokeCap, p.StrokeJoin) = (SKPaintStyle.Stroke, color, width, SKStrokeCap.Round, SKStrokeJoin.Round); c.DrawPath(path, p); }
        switch (what)
        {
            case 32513:
                Fill(0xFFE81123, x => x.AddCircle(16, 16, 14.5f));
                Line(0xFFFFFFFF, 3, new(11, 11), new(21, 21));
                Line(0xFFFFFFFF, 3, new(21, 11), new(11, 21));
                break;
            case 32514:
                Fill(0xFF0078D7, x => x.AddCircle(16, 16, 14.5f));
                using (var hook = new SKPath())
                {
                    hook.MoveTo(11.5f, 12);
                    hook.CubicTo(11.5f, 6, 20.5f, 6, 20.5f, 12);
                    hook.CubicTo(20.5f, 15.5f, 16, 15.5f, 16, 19);
                    (p.Style, p.Color, p.StrokeWidth, p.StrokeCap) = (SKPaintStyle.Stroke, 0xFFFFFFFF, 2.8f, SKStrokeCap.Round);
                    c.DrawPath(hook, p);
                }
                Fill(0xFFFFFFFF, x => x.AddCircle(16, 24, 1.9f));
                break;
            case 32515:
                Fill(0xFFFFB900, x => { x.MoveTo(16, 2); x.LineTo(30.5f, 28.5f); x.LineTo(1.5f, 28.5f); x.Close(); });
                Line(0xFF000000, 3, new(16, 12), new(16, 19));
                Fill(0xFF000000, x => x.AddCircle(16, 24.2f, 1.8f));
                break;
            case 32516:
                Fill(0xFF0078D7, x => x.AddCircle(16, 16, 14.5f));
                Line(0xFFFFFFFF, 3, new(16, 15), new(16, 23));
                Fill(0xFFFFFFFF, x => x.AddCircle(16, 9.2f, 2));
                break;
            case 32518:
                Fill(0xFF0078D7, x => { x.MoveTo(16, 1.5f); x.CubicTo(20, 5, 25, 6, 29, 6); x.CubicTo(29, 18, 25, 26, 16, 30.5f); x.CubicTo(7, 26, 3, 18, 3, 6); x.CubicTo(7, 6, 12, 5, 16, 1.5f); x.Close(); });
                Fill(0xFFFFB900, x => { x.MoveTo(16, 4.5f); x.CubicTo(19, 7, 23, 8.2f, 26.5f, 8.5f); x.LineTo(26, 16); x.LineTo(16, 16); x.Close(); });
                Fill(0xFFFFB900, x => { x.MoveTo(6, 16); x.LineTo(16, 16); x.LineTo(16, 27.5f); x.CubicTo(10, 24.5f, 7, 20, 6, 16); x.Close(); });
                break;
            case 0:
                Fill(0xFF8A8A8A, x => { x.MoveTo(6, 1.5f); x.LineTo(20, 1.5f); x.LineTo(27, 8.5f); x.LineTo(27, 30.5f); x.LineTo(6, 30.5f); x.Close(); });
                Fill(0xFFFFFFFF, x => { x.MoveTo(7, 2.5f); x.LineTo(19.5f, 2.5f); x.LineTo(26, 9); x.LineTo(26, 29.5f); x.LineTo(7, 29.5f); x.Close(); });
                Line(0xFF8A8A8A, 1, new(19.5f, 2.5f), new(19.5f, 9), new(26, 9));
                break;
            default:
                Fill(0xFF6D6D6D, x => x.AddRect(new(2, 4, 30, 28)));
                Fill(0xFFFFFFFF, x => x.AddRect(new(3, 10, 29, 27)));
                Fill(0xFF0078D7, x => x.AddRect(new(3, 5, 29, 10)));
                break;
        }
        return s.Snapshot();
    }

    /// <summary>An icon with the points of a bitmap as they are now.</summary>
    public static nint IconOf(GpBitmap b)
    {
        // The image of a bitmap looks into memory that changes and goes with the bitmap. An icon lives longer, so it gets points of its own.
        using var now = b.ToImage();
        using var points = now.PeekPixels();
        return Handles.Add(new Cursor { Picture = SKImage.FromPixelCopy(points) });
    }
    /// <summary>The points of an icon, not multiplied with their alpha.</summary>
    public static unsafe GpBitmap PointsOf(SKImage icon, int format)
    {
        var b = new GpBitmap(icon.Width, icon.Height, format);
        icon.ReadPixels(new(b.Width, b.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul), (nint)b.Scan0, b.Stride, 0, 0);
        return b;
    }
    /// <summary>The same four bytes for each point, called something else.</summary>
    public static unsafe GpBitmap Called(Picture from, int format)
    {
        var b = new GpBitmap(from.Width, from.Height, format) { Dpi = (from.DpiX, from.DpiY) };
        from.Copy(new(0, 0, b.Width, b.Height), b.Stride, b.Scan0);
        return b;
    }
}

public static unsafe partial class Flat
{
    private static Cursor? IconAt(nint h) => Handles.Find<Cursor>(h);

    // Between GDI+ and what Windows had before.

    public static void GdipCreateHBITMAPFromBitmap(nint image, nint* to, uint back)
    {
        var from = Bits(image);
        var b = new GpBitmap(from.Width, from.Height, Formats.PArgb32);
        var row = new uint[b.Width];
        fixed (uint* r = row)
            for (var y = 0; y < b.Height; y++)
            {
                from.Read(0, y, b.Width, r);
                var line = (uint*)b.Row(y);
                for (var x = 0; x < b.Width; x++)
                {
                    // The colour behind shows through, but how much of it does stays in the fourth byte.
                    var (p, rest) = (PixelLayouts.Premultiply(r[x]), 255 - (r[x] >> 24));
                    uint One(int s) => (p >> s & 255) + ((back >> s & 255) * rest + 127) / 255 << s;
                    line[x] = rest == 0 ? p : p & 0xFF000000 | One(0) | One(8) | One(16);
                }
            }
        Put(to, b);
    }
    public static void GdipCreateBitmapFromHBITMAP(nint h, nint palette, nint* to)
    {
        var b = Of<Picture>(h);
        Put(to, b.Layout.Bits() == 32 ? Gui.Called(b, Formats.Rgb32) : GpBitmap.Of(b));
    }
    public static void GdipCreateHICONFromBitmap(nint image, nint* to) => *to = Gui.IconOf(Bits(image));
    public static void GdipCreateBitmapFromHICON(nint icon, nint* to) => Put(to, IconAt(icon)?.Picture is { } p ? Gui.PointsOf(p, Formats.Argb32) : throw Maths.Wrong());
    public static nint GdipCreateHalftonePalette() => Gui.Object(15);

    // Icons.

    public struct IconInfo { internal int IsIcon, X, Y; internal nint Mask, Colors; }
    public static int GetIconInfo(nint icon, IconInfo* to)
    {
        if (IconAt(icon) is not { Picture: { } p } i) return 0;
        var colors = Gui.PointsOf(p, Formats.Rgb32);
        var mask = new GpBitmap(p.Width, p.Height, Formats.Indexed1);
        for (var y = 0; y < p.Height; y++)
            for (var x = 0; x < p.Width; x++)
                if (((uint*)colors.Row(y))[x] >> 24 == 0) mask.Row(y)[x >> 3] |= (byte)(0x80 >> (x & 7));
        *to = new() { IsIcon = Told(i.HotX == 0 && i.HotY == 0), X = i.HotX, Y = i.HotY, Mask = New(mask), Colors = New(colors) };
        return 1;
    }
    public static nint CreateIconFromResourceEx(byte* bits, uint size, int isIcon, uint version, int width, int height, uint flags)
    {
        var data = new ReadOnlySpan<byte>(bits, (int)size).ToArray();
        var (x, y) = (0, 0);
        if (isIcon == 0) (x, y, data) = (BitConverter.ToInt16(data), BitConverter.ToInt16(data, 2), data[4..]);
        var file = new byte[22 + data.Length];
        // A file with one picture.
        (file[2], file[4], file[10], file[18]) = (1, 1, 1, 22);
        if (data is not [0x89, 0x50, ..] && data.Length > 16) (file[6], file[7], file[12]) = (data[4], (byte)(BitConverter.ToInt32(data, 8) / 2), data[14]);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), data.Length);
        data.CopyTo(file, 22);
        if (Decoder.Open(file)?.Frames is not { Count: > 0 } frames) return 0;
        return New(new Cursor { Picture = frames[0].ToImage(), HotX = x, HotY = y });
    }
    public struct PictureInfo { internal uint Size, Kind; internal nint Handle; }
    public static int OleCreatePictureIndirect(PictureInfo* from, Guid* what, int own, nint* to)
    {
        if (from->Kind != 3) return unchecked((int)0x80004001);
        *to = OldPicture.Of(from->Handle);
        return 0;
    }
    public static int DestroyIcon(nint icon) { Handles.Release(icon); return 1; }
    public static int DestroyCursor(nint icon) { Handles.Release(icon); return 1; }
    public static nint LoadIconW(nint module, char* name) => (nint)name is > 0 and < 0x10000 and var id ? Gui.IconOf((int)id) : 0;
    public static nint CopyImage(nint h, uint kind, int width, int height, uint flags)
    {
        if (kind == 0) return Handles.Find<GpBitmap>(h) is { } b ? New(b.Clone()) : 0;
        if (IconAt(h) is not { Picture: { } p } i) return 0;
        if (width == 0 || height == 0) (width, height) = (p.Width, p.Height);
        return New(new Cursor { Picture = Sized(p, width, height), HotX = i.HotX, HotY = i.HotY });
    }
    private static SKImage Sized(SKImage from, int width, int height)
    {
        using var s = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        s.Canvas.DrawImage(from, new SKRect(0, 0, width, height), width == from.Width && height == from.Height ? SKSamplingOptions.Default : new(SKFilterMode.Linear, SKMipmapMode.Linear));
        return s.Snapshot();
    }
    public static int DrawIconEx(nint dc, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags)
    {
        if (Handles.Find<Dc>(dc) is not { } d || IconAt(icon)?.Picture is not { } p) return 0;
        if (width == 0) width = (flags & 8) != 0 ? 32 : p.Width;
        if (height == 0) height = (flags & 8) != 0 ? 32 : p.Height;
        using var b = Gui.PointsOf(p, Formats.Argb32);
        d.Draw(g => { g.Interpolation = 7; g.Image(b, new(0, 0, b.Width, b.Height), new RectF(x, y, width, height)); });
        return 1;
    }

    private static nint IconIn(string path, int size)
    {
        if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) && File.Exists(path) && Decoder.Open(File.ReadAllBytes(path))?.Frames is { Count: > 0 } all)
        {
            using var best = all.OrderBy(f => f.Width < size).ThenBy(f => Math.Abs(f.Width - size)).First().ToImage();
            return New(new Cursor { Picture = Sized(best, size, size) });
        }
        return New(new Cursor { Picture = Gui.Draw(Path_(path) is ".exe" or ".dll" or "" ? 32512 : 0, size) });
    }
    private static string Path_(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant();
    public static nint ExtractAssociatedIconW(nint module, char* path, ushort* index) => IconIn(new string(path), 32);
    public static int SHDefExtractIconW(char* path, int index, uint flags, nint* large, nint* small, uint sizes)
    {
        var name = new string(path);
        // The stock pictures have no file here, so the name says which one it is.
        nint Of(int size) => name.StartsWith("stock:") ? New(new Cursor { Picture = Gui.Draw(index, size) }) : IconIn(name, size);
        if (large != null) *large = Of((int)(sizes & 0xFFFF) is > 0 and var l ? l : 32);
        if (small != null) *small = Of((int)(sizes >> 16) is > 0 and var s ? s : 16);
        return 0;
    }
    public struct StockIcon { internal uint Size; internal nint Icon; internal int System, Index; internal fixed char Path[260]; }
    public static int SHGetStockIconInfo(int what, uint flags, StockIcon* to)
    {
        var kind = what switch { 77 => 32518, 78 => 32515, 79 => 32516, 80 => 32513, 23 => 32514, 2 => 32512, _ => 0 };
        if ((flags & 0x100) != 0) to->Icon = New(new Cursor { Picture = Gui.Draw(kind, (flags & 1) != 0 ? 16 : 32) });
        to->Index = kind;
        "stock:\0".CopyTo(new Span<char>(to->Path, 260));
        return 0;
    }

    // What older functions draw on.

    public static nint GetDC(nint window) => New(new Dc(null));
    public static nint GetDCEx(nint window, nint region, uint flags) => New(new Dc(null));
    public static int ReleaseDC(nint window, nint dc) { Handles.Release(dc); return 1; }
    public static nint CreateCompatibleDC(nint dc) { var d = new Dc(null) { IsMemory = true }; d.Chosen[typeof(GpBitmap)] = Gui.Object(-1); return New(d); }
    public static int DeleteDC(nint dc) { Handles.Release(dc); return 1; }
    public static nint WindowFromDC(nint dc) => 0;
    public static int SaveDC(nint dc) => Handles.Find<Dc>(dc)?.Keep() ?? 0;
    public static int RestoreDC(nint dc, int to) => Told(Handles.Find<Dc>(dc)?.Back_(to) ?? false);
    public static int GetDeviceCaps(nint dc, int what) => PagesOf(dc) is { } p ? p.Say(what) : what switch
    {
        2 => 1, 4 => 508, 6 => 286, 8 or 118 => Gui.Screen.Width, 10 or 117 => Gui.Screen.Height, 12 => 32, 14 => 1, 24 => -1, 38 => 0x7E99,
        88 => (int)(Handles.Find<Dc>(dc)?.Bitmap?.DpiX ?? 96), 90 => (int)(Handles.Find<Dc>(dc)?.Bitmap?.DpiY ?? 96), _ => 0,
    };
    public static uint SetTextColor(nint dc, uint to) { if (Handles.Find<Dc>(dc) is not { } d) return uint.MaxValue; var old = d.Text; d.Text = to; return old; }
    public static uint SetBkColor(nint dc, uint to) { if (Handles.Find<Dc>(dc) is not { } d) return uint.MaxValue; var old = d.Back; d.Back = to; return old; }
    public static int SetBkMode(nint dc, int to) { if (Handles.Find<Dc>(dc) is not { } d) return 0; var old = d.Opaque; d.Opaque = to; return old; }
    public static int SetMapMode(nint dc, int to) { if (Handles.Find<Dc>(dc) is not { } d) return 0; var old = d.Map; d.Map = to; return old; }
    public static int SetROP2(nint dc, int to) { if (Handles.Find<Dc>(dc) is not { } d) return 0; var old = d.Mix; d.Mix = to; return old; }
    public static int GetViewportOrgEx(nint dc, SKPointI* to) { *to = Handles.Find<Dc>(dc)?.Origin ?? default; return 1; }
    public static int GetWindowOrgEx(nint dc, SKPointI* to) { *to = Handles.Find<Dc>(dc)?.Window ?? default; return 1; }
    public static int GetViewportExtEx(nint dc, SKSizeI* to) { *to = new(1, 1); return 1; }
    public static int OffsetViewportOrgEx(nint dc, int x, int y, SKPointI* old)
    {
        if (Handles.Find<Dc>(dc) is not { } d) return 0;
        if (old != null) *old = d.Origin;
        d.Origin = new(d.Origin.X + x, d.Origin.Y + y);
        return 1;
    }
    public static int GetWorldTransform(nint dc, float* to) { (to[0], to[1], to[2], to[3], to[4], to[5]) = (1, 0, 0, 1, 0, 0); return 1; }

    private static int KindOf(GpRegion r) => r.IsEmpty ? 1 : r.Shape?.IsRect != false ? 2 : 3;
    public static nint CreateRectRgn(int left, int top, int right, int bottom) => Portable.Windows.Region.Rectangle(left, top, right, bottom);
    public static int CombineRgn(nint to, nint a, nint b, int how) => Portable.Windows.Region.Combine(to, a, b, how);
    public static int GetClipRgn(nint dc, nint region)
    {
        if (Handles.Find<Dc>(dc) is not { } d || Handles.Find<Portable.Windows.Region>(region) is not { } r) return -1;
        if (d.Clip.Shape is not { } s) return 0;
        r.Shape.Reset();
        r.Shape.AddPath(s);
        return 1;
    }
    public static int SelectClipRgn(nint dc, nint region)
    {
        if (Handles.Find<Dc>(dc) is not { } d) return 0;
        d.Clip = region == 0 ? new() : new(new SKPath(Of<Portable.Windows.Region>(region).Shape));
        return KindOf(d.Clip);
    }
    public static int IntersectClipRect(nint dc, int left, int top, int right, int bottom)
    {
        if (Handles.Find<Dc>(dc) is not { } d) return 0;
        d.Clip.Combine(new(new SKRect(left + d.Origin.X, top + d.Origin.Y, right + d.Origin.X, bottom + d.Origin.Y)), GpRegion.Intersect);
        return KindOf(d.Clip);
    }
    public struct RegionHead { internal int Size, Type, Count, Bytes; internal SKRectI Bounds; }
    public static uint GetRegionData(nint region, uint size, RegionHead* to)
    {
        var all = new GpRegion(new SKPath(Of<Portable.Windows.Region>(region).Shape)).Pieces(SKMatrix.Identity);
        var need = (uint)(sizeof(RegionHead) + all.Length * sizeof(SKRectI));
        if (to == null || size < need) return to == null ? need : 0;
        var at = (SKRectI*)(to + 1);
        foreach (var r in all) *at++ = SKRectI.Round(r);
        *to = new() { Size = sizeof(RegionHead), Type = 1, Count = all.Length, Bytes = all.Length * sizeof(SKRectI), Bounds = SKRectI.Round(Of<Portable.Windows.Region>(region).Shape.Bounds) };
        return need;
    }

    public static nint SelectObject(nint dc, nint h)
    {
        if (Handles.Find<Dc>(dc) is not { } d || Handles.Find<object>(h) is not { } o) return 0;
        var kind = o is Stock { Kind: 7 } ? typeof(GpBitmap) : o.GetType();
        if (kind == typeof(GpBitmap)) { d.Bitmap?.Sync(); d.Bitmap = o as GpBitmap; }
        if (o is Portable.Windows.Region) return SelectClipRgn(dc, h);
        var old = d.Chosen.GetValueOrDefault(kind, Gui.Object(kind == typeof(GdiFont) ? 13 : kind == typeof(GpBitmap) ? -1 : kind == typeof(GpPen) ? 7 : 0));
        d.Chosen[kind] = h;
        return old;
    }
    // What belongs to the system stays, whoever throws it away.
    public static int DeleteObject(nint h) { if (Handles.Find<Stock>(h) == null && h != Gui.Object(17) && h != Gui.Object(13)) Handles.Release(h); return 1; }
    public static nint GetStockObject(int what) => Gui.Object(what);
    public static uint GetObjectType(nint h) => Handles.Find<object>(h) switch { GpPen => 1u, GpBrush => 2, Dc d => d.IsMemory ? 10u : 3, GdiFont => 6, GpBitmap => 7, Portable.Windows.Region => 8, Stock s => (uint)s.Kind, _ => 0 };
    public static nint CreatePen(int style, int width, uint color) => New(new GpPen(new SolidBrush(Argb(color)), Math.Max(width, 1), 0) { DashStyle = style });
    public static nint CreateSolidBrush(uint color) => New(new SolidBrush(Argb(color)));
    public static nint GetSysColorBrush(int what) => New(new SolidBrush(Argb(GetSysColor(what))));
    private static uint Argb(uint red) => 0xFF000000 | (red & 255) << 16 | red & 0xFF00 | red >> 16 & 255;
    public static int Rectangle(nint dc, int left, int top, int right, int bottom)
    {
        if (Handles.Find<Dc>(dc) is not { } d) return 0;
        using var p = new SKPath();
        p.AddRect(new(left, top, right - 1, bottom - 1));
        d.Draw(g =>
        {
            if (Handles.Find<GpBrush>(d.Chosen.GetValueOrDefault(typeof(SolidBrush))) is { } b) g.Fill(p, b);
            if (Handles.Find<GpPen>(d.Chosen.GetValueOrDefault(typeof(GpPen))) is { } pen) g.Draw(p, pen);
        });
        return 1;
    }
    public static int BitBlt(nint dc, int x, int y, int width, int height, nint from, int fx, int fy, uint how)
    {
        if (Handles.Find<Dc>(dc) is not { } d) return 0;
        if (how is 0x42 or 0xFF0062)
        {
            using var p = new SKPath();
            p.AddRect(new(x, y, x + width, y + height));
            d.Draw(g => g.Fill(p, new SolidBrush(how == 0x42 ? 0xFF000000 : 0xFFFFFFFF)));
        }
        else if (Handles.Find<Dc>(from)?.Bitmap is { } b)
            d.Draw(g => { g.Compositing = 1; g.Interpolation = 5; g.Image(b, new(fx, fy, width, height), new RectF(x, y, width, height)); });
        return 1;
    }

    // Bitmaps of old.

    public struct BitmapInfo { internal int Size, Width, Height; internal short Planes, Bits; internal int Compression, Bytes, PerMeterX, PerMeterY, Used, Important; internal uint First; }
    private static int FormatOf(int bits, uint green = 0) => bits switch { 1 => Formats.Indexed1, 4 => Formats.Indexed4, 8 => Formats.Indexed8, 16 => green == 0x7E0 ? Formats.Rgb565 : Formats.Rgb555, 24 => Formats.Rgb24, _ => Formats.Rgb32 };
    public static nint CreateBitmap(int width, int height, uint planes, uint bits, byte* from)
    {
        if (width <= 0 || height <= 0) return 0;
        var b = new GpBitmap(width, height, FormatOf((int)(planes * bits)));
        // Here the rows end on two bytes, there on four.
        var row = (int)(width * planes * bits + 15) / 16 * 2;
        if (from != null) for (var y = 0; y < height; y++) Buffer.MemoryCopy(from + (long)y * row, b.Row(y), Math.Abs(b.Stride), row);
        return New(b);
    }
    public static nint CreateCompatibleBitmap(nint dc, int width, int height) => width <= 0 || height <= 0 ? 0 : New(new GpBitmap(width, height, Handles.Find<Dc>(dc) is { IsMemory: true, Bitmap: null } ? Formats.Indexed1 : Formats.Rgb32));
    public static nint CreateDIBSection(nint dc, BitmapInfo* info, uint usage, byte** bits, nint file, uint offset)
    {
        var (width, height, up) = (info->Width, Math.Abs(info->Height), info->Height > 0);
        if (width <= 0 || height == 0 || file != 0) return 0;
        var format = FormatOf(info->Bits, info->Compression == 3 ? (&info->First)[1] : 0);
        var stride = (width * info->Bits + 31) / 32 * 4;
        var memory = (byte*)NativeMemory.AllocZeroed((nuint)((long)stride * height));
        // Usually the lowest row comes first.
        var b = new GpBitmap(width, height, format, up ? -stride : stride, up ? memory + (long)stride * (height - 1) : memory) { Memory = memory };
        if (b.Colors != null) b.Colors = [.. Enumerable.Range(0, info->Used > 0 ? info->Used : 1 << info->Bits).Select(i => 0xFF000000 | (&info->First)[i])];
        if (bits != null) *bits = memory;
        return New(b);
    }
    public static int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte* to, BitmapInfo* info, uint usage)
    {
        if (Handles.Find<Picture>(bitmap) is not { } b) return 0;
        if (to == null || info->Bits == 0)
        {
            if (info->Bits == 0) (info->Width, info->Height, info->Planes, info->Bits, info->Compression) = (b.Width, b.Height, 1, (short)b.Layout.Bits(), 0);
            info->Bytes = (b.Width * info->Bits + 31) / 32 * 4 * b.Height;
            return 1;
        }
        var (layout, stride, count) = (Formats.Layout(FormatOf(info->Bits)), (info->Width * info->Bits + 31) / 32 * 4, (int)Math.Min(lines, b.Height - start));
        if (info->Width != b.Width) return 0;
        var row = new uint[b.Width];
        fixed (uint* r = row)
            for (var i = 0; i < count; i++)
            {
                var y = info->Height > 0 ? b.Height - 1 - (int)start - i : (int)start + i;
                if (b.Layout.Bits() == 32 && info->Bits == 32) { b.Copy(new(0, y, b.Width, 1), stride, to + (long)i * stride); continue; }
                b.Read(0, y, b.Width, r);
                layout.Write(r, to + (long)i * stride, b.Width, Formats.Usual(layout));
            }
        return count;
    }
    public struct OldBitmap { internal int Type, Width, Height, Stride; internal short Planes, Bits; internal nint Points; }
    public static int GetObjectW(nint h, int size, void* to)
    {
        switch (Handles.Find<object>(h))
        {
            case GdiFont f:
                if (to != null) { var l = f.Log; Buffer.MemoryCopy(&l, to, size, Math.Min(size, sizeof(LogFont))); }
                return sizeof(LogFont);
            case GpBitmap b:
                var o = new OldBitmap { Width = b.Width, Height = b.Height, Stride = Math.Abs(b.Stride), Planes = 1, Bits = (short)b.Layout.Bits(), Points = (nint)b.Scan0 };
                if (to != null) Buffer.MemoryCopy(&o, to, size, Math.Min(size, sizeof(OldBitmap)));
                return sizeof(OldBitmap);
            default: return 0;
        }
    }
    public static nint CreateFontIndirectW(LogFont* from) => New(new GdiFont(*from));

    /// <summary>Read the selected face, or one table whose tag is in Windows byte order.</summary>
    internal static uint GetFontData(nint dc, uint table, uint offset, byte* destination, uint count)
    {
        if (Handles.Find<Dc>(dc) is not { } context) return uint.MaxValue;
        var font = context.Font ?? Gui.Font;
        var face = font.Family.Of(font.Style).Face;
        var tag = BinaryPrimitives.ReverseEndianness(table);
        var data = table == 0 || tag == 0x74746366 && face.Bytes.IsCollection
            ? face.Bytes.Span : face.Table(tag);
        if (offset >= data.Length) return uint.MaxValue;
        data = data[(int)offset..];
        if (destination == null || count == 0) return (uint)data.Length;
        var length = (int)Math.Min(count, (uint)data.Length);
        data[..length].CopyTo(new Span<byte>(destination, length));
        GC.KeepAlive(face);
        return (uint)length;
    }

    public static int AddFontResourceExW(char* name, uint flags, void* more) => 1;

    // What the system says about itself.

    public static uint GetSysColor(int what) => (uint)Metrics.Color(what);
    public static int GetSystemMetrics(int what) => what switch { 0 => Gui.Screen.Width, 1 => Gui.Screen.Height, 11 or 12 or 13 or 14 => 32, 49 or 50 => 16, _ => Cells.On ? 0 : Metrics.Get(what) };
    public static uint GetCurrentThreadId() => (uint)Environment.CurrentManagedThreadId;
    public static uint GetSystemDefaultLCID() => 1033;
    public static uint GetThreadLocale() => 1033;
    public struct WindowFonts { internal int Size, Border, ScrollWidth, ScrollHeight, CaptionWidth, CaptionHeight; internal LogFont Caption; internal int SmallWidth, SmallHeight; internal LogFont Small; internal int MenuWidth, MenuHeight; internal LogFont Menu, Status, Message; internal int Padded; }
    public static int SystemParametersInfoW(uint what, uint more, void* to, uint update)
    {
        var l = Gui.Log("Segoe UI", 12);
        switch (what)
        {
            case 0x1F: *(LogFont*)to = l; return 1;
            case 0x29:
                var f = (WindowFonts*)to;
                *f = new() { Size = f->Size, Border = 1, ScrollWidth = 17, ScrollHeight = 17, CaptionWidth = 36, CaptionHeight = 22, Caption = l, SmallWidth = 22, SmallHeight = 22, Small = l, MenuWidth = 19, MenuHeight = 19, Menu = l, Status = l, Message = l };
                return 1;
            default: return 0;
        }
    }
    public static int SystemParametersInfoForDpi(uint what, uint more, void* to, uint update, uint dpi) => SystemParametersInfoW(what, more, to, update);

    /// <summary>There are none.</summary>
}
