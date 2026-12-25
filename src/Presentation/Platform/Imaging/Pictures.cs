using System.Runtime.InteropServices;
using SkiaSharp;

namespace Portable.Imaging;

public readonly record struct Area(int X, int Y, int Width, int Height);

/// <summary>The colours that the numbers of an indexed picture stand for.</summary>
public sealed class Palette
{
    public uint[] Colors { get; set; } = [];
    /// <summary>The kind as Windows counts them, 0 for one of its own.</summary>
    public int Kind { get; set; }
    public bool HasAlpha => Array.Exists(Colors, c => c >> 24 != 255);

    public static Palette Made(int kind, bool transparent)
    {
        uint Of(int r, int g, int b) => 0xFF000000 | (uint)(r << 16 | g << 8 | b);
        IEnumerable<uint> Cube(int n) => from r in Enumerable.Range(0, n) from g in Enumerable.Range(0, n) from b in Enumerable.Range(0, n) select Of(r * 255 / (n - 1), g * 255 / (n - 1), b * 255 / (n - 1));
        IEnumerable<uint> Grays(int n) => Enumerable.Range(0, n).Select(i => Of(i * 255 / (n - 1), i * 255 / (n - 1), i * 255 / (n - 1)));
        var colors = kind switch
        {
            2 => [Of(0, 0, 0), Of(255, 255, 255)],
            3 => Cube(2), 4 => Cube(3), 5 => Cube(4), 6 => Cube(5), 7 => Cube(6),
            8 or 9 => Cube(6).Concat(Grays(kind == 8 ? 36 : 40)).Distinct(),
            10 => Grays(4), 11 => Grays(16), 12 => Grays(256),
            _ => (IEnumerable<uint>)[],
        };
        var all = colors.Take(transparent ? 255 : 256).ToList();
        if (transparent) all.Add(0);
        return new() { Kind = kind, Colors = [.. all] };
    }

    /// <summary>The most frequent colours of a picture.</summary>
    public static unsafe Palette From(Picture picture, int count, bool transparent)
    {
        var seen = new Dictionary<uint, int>();
        var row = new uint[picture.Width];
        fixed (uint* r = row)
            for (var y = 0; y < picture.Height; y++)
            {
                picture.Read(0, y, picture.Width, r);
                foreach (var p in row)
                {
                    // Near ones count as one, for a photo has more colours than would fit.
                    var key = picture.Width * picture.Height > 65536 ? p & 0xF0F0F0F0 : p;
                    CollectionsMarshal.GetValueRefOrAddDefault(seen, key, out _)++;
                }
            }
        var colors = seen.OrderByDescending(s => s.Value).Select(s => s.Key).Take(transparent ? count - 1 : count).ToList();
        if (transparent) colors.Add(0);
        return new() { Kind = 1, Colors = [.. colors] };
    }
}

/// <summary>Points in rows, wherever they come from.</summary>
public abstract unsafe class Picture
{
    public abstract int Width { get; }
    public abstract int Height { get; }
    public abstract PixelLayout Layout { get; }
    public virtual double DpiX => 96;
    public virtual double DpiY => 96;
    public virtual Palette? Palette => null;

    /// <summary>Puts a part of the picture at the address, in its own layout.</summary>
    public abstract void Copy(Area part, int stride, byte* to);

    /// <summary>A part of one row as blue, green, red, alpha, not multiplied.</summary>
    public virtual void Read(int x, int y, int count, uint* to)
    {
        var size = Layout.Stride(count) + 8;
        var buffer = (byte*)NativeMemory.Alloc((nuint)size);
        try
        {
            Copy(new(x, y, count, 1), size, buffer);
            Layout.Read(buffer, to, count, Palette?.Colors);
        }
        finally { NativeMemory.Free(buffer); }
    }

    /// <summary>The picture as the renderer wants it.</summary>
    public virtual SKImage ToImage()
    {
        var info = new SKImageInfo(Math.Max(Width, 1), Math.Max(Height, 1), SKColorType.Bgra8888, Layout.HasAlpha() || Palette?.HasAlpha == true ? SKAlphaType.Premul : SKAlphaType.Opaque);
        using var data = SKData.Create(info.BytesSize);
        var to = (byte*)data.Data;
        if (Layout is PixelLayout.Pbgra32 or PixelLayout.Bgr32)
        {
            Copy(new(0, 0, Width, Height), info.RowBytes, to);
            // The fourth byte means nothing there, but whoever draws would take it for a hole in the window.
            if (Layout == PixelLayout.Bgr32) foreach (ref var p in new Span<uint>(to, Width * Height)) p |= 0xFF000000;
        }
        else
            for (var y = 0; y < Height; y++)
            {
                var row = (uint*)(to + (long)y * info.RowBytes);
                Read(0, y, Width, row);
                if (info.AlphaType == SKAlphaType.Premul)
                    for (var x = 0; x < Width; x++) row[x] = PixelLayouts.Premultiply(row[x]);
            }
        return SKImage.FromPixels(info, data, info.RowBytes);
    }
}

/// <summary>A picture in memory that can be drawn into.</summary>
public sealed unsafe class Bitmap : Picture
{
    private readonly bool _own;
    private byte* _bits;

    public override int Width { get; }
    public override int Height { get; }
    public override PixelLayout Layout { get; }
    public override double DpiX => Resolution.X;
    public override double DpiY => Resolution.Y;
    public override Palette? Palette => Colors;
    public (double X, double Y) Resolution { get; set; } = (96, 96);
    public Palette? Colors { get; set; }
    public int Stride { get; }
    public byte* Bits => _bits;
    public long Size => (long)Stride * Height;

    public Bitmap(int width, int height, PixelLayout layout, int stride = 0, byte* bits = null)
    {
        (Width, Height, Layout) = (width, height, layout);
        Stride = stride > 0 ? stride : layout.Stride(width) + 3 & ~3;
        _own = bits == null;
        _bits = _own ? (byte*)NativeMemory.AllocZeroed((nuint)Math.Max(Size, 1)) : bits;
        if (_own) GC.AddMemoryPressure(Math.Max(Size, 1));
    }

    public static Bitmap Of(Picture from)
    {
        var b = new Bitmap(from.Width, from.Height, from.Layout) { Resolution = (from.DpiX, from.DpiY), Colors = from.Palette };
        from.Copy(new(0, 0, b.Width, b.Height), b.Stride, b._bits);
        return b;
    }

    public override void Copy(Area part, int stride, byte* to)
    {
        var bits = Layout.Bits();
        var first = part.X * bits / 8;
        var shift = part.X * bits % 8;
        var from = _bits + (long)part.Y * Stride + first;
        var bytes = Layout.Stride(part.Width);
        for (var y = 0; y < part.Height; y++, from += Stride, to += stride)
            if (shift == 0) Buffer.MemoryCopy(from, to, bytes, bytes);
            else
                for (var i = 0; i < bytes; i++) to[i] = (byte)(from[i] << shift | (first + i + 1 < Stride ? from[i + 1] >> 8 - shift : 0));
    }

    // Others may look at the points as long as they know the bitmap, so nobody but the collector lets go of them.
    ~Bitmap()
    {
        if (_bits != null && _own)
        {
            NativeMemory.Free(_bits);
            GC.RemoveMemoryPressure(Math.Max(Size, 1));
        }
        _bits = null;
    }
}

/// <summary>The same picture in another layout.</summary>
public sealed unsafe class Converted(Picture from, PixelLayout layout, Palette? palette) : Picture
{
    public override int Width => from.Width;
    public override int Height => from.Height;
    public override PixelLayout Layout => layout;
    public override double DpiX => from.DpiX;
    public override double DpiY => from.DpiY;
    public override Palette? Palette => layout.IsIndexed() ? palette : null;

    public override void Copy(Area part, int stride, byte* to)
    {
        if (layout == from.Layout && !layout.IsIndexed())
        {
            from.Copy(part, stride, to);
            return;
        }
        var row = new uint[part.Width];
        fixed (uint* r = row)
            for (var y = 0; y < part.Height; y++)
            {
                from.Read(part.X, part.Y + y, part.Width, r);
                layout.Write(r, to + (long)y * stride, part.Width, palette?.Colors);
            }
    }
}

public sealed unsafe class Clipped(Picture from, Area area) : Picture
{
    public override int Width => area.Width;
    public override int Height => area.Height;
    public override PixelLayout Layout => from.Layout;
    public override double DpiX => from.DpiX;
    public override double DpiY => from.DpiY;
    public override Palette? Palette => from.Palette;
    public override void Copy(Area part, int stride, byte* to) => from.Copy(new(area.X + part.X, area.Y + part.Y, part.Width, part.Height), stride, to);
}

/// <summary>Turned by quarters, then mirrored.</summary>
public sealed unsafe class Turned(Picture from, int quarters, bool mirrorX, bool mirrorY) : Picture
{
    private Bitmap? _done;
    public override int Width => quarters % 2 == 0 ? from.Width : from.Height;
    public override int Height => quarters % 2 == 0 ? from.Height : from.Width;
    public override PixelLayout Layout => from.Layout;
    public override double DpiX => quarters % 2 == 0 ? from.DpiX : from.DpiY;
    public override double DpiY => quarters % 2 == 0 ? from.DpiY : from.DpiX;
    public override Palette? Palette => from.Palette;

    public override void Copy(Area part, int stride, byte* to)
    {
        lock (this) _done ??= Turn();
        _done.Copy(part, stride, to);
    }

    private Bitmap Turn()
    {
        var done = new Bitmap(Width, Height, Layout);
        var (w, h) = (from.Width, from.Height);
        var all = new uint[w * h];
        var row = new uint[Width];
        fixed (uint* a = all)
        fixed (uint* r = row)
        {
            for (var y = 0; y < h; y++) from.Read(0, y, w, a + y * w);
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    var (u, v) = (mirrorX ? Width - 1 - x : x, mirrorY ? Height - 1 - y : y);
                    var (p, q) = quarters switch { 1 => (v, h - 1 - u), 2 => (w - 1 - u, h - 1 - v), 3 => (w - 1 - v, u), _ => (u, v) };
                    r[x] = a[q * w + p];
                }
                Layout.Write(r, done.Bits + (long)y * done.Stride, Width, Palette?.Colors);
            }
        }
        return done;
    }
}

public sealed unsafe class Scaled(Picture from, int width, int height, int quality) : Picture
{
    private Bitmap? _done;
    public override int Width => width;
    public override int Height => height;
    public override PixelLayout Layout => from.Layout.IsIndexed() || from.Layout.Bits() < 8 ? PixelLayout.Pbgra32 : from.Layout;
    public override double DpiX => from.DpiX;
    public override double DpiY => from.DpiY;

    public override void Copy(Area part, int stride, byte* to)
    {
        lock (this) _done ??= Scale();
        if (Layout == PixelLayout.Pbgra32) _done.Copy(part, stride, to);
        else new Converted(_done, Layout, null).Copy(part, stride, to);
    }

    private Bitmap Scale()
    {
        var done = new Bitmap(width, height, PixelLayout.Pbgra32);
        using var image = from.ToImage();
        using var map = new SKPixmap(new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), (nint)done.Bits, done.Stride);
        image.ScalePixels(map, quality switch
        {
            0 => new SKSamplingOptions(SKFilterMode.Nearest),
            2 => new(SKCubicResampler.CatmullRom),
            _ => new(SKFilterMode.Linear, width < from.Width || height < from.Height ? SKMipmapMode.Linear : SKMipmapMode.None),
        });
        return done;
    }
}
