using System.Buffers.Binary;
using SkiaSharp;

namespace Portable.Imaging;

/// <summary>A kind of picture file, with the identifiers Windows gives it.</summary>
public sealed record FileKind(string Name, Guid Container, Guid Decoder, Guid Encoder, string Extensions, string MimeTypes, bool Frames, bool Lossless)
{
    public static readonly FileKind Bmp = new("BMP", new("0af1d87e-fcfe-4188-bdeb-a7906471cbe3"), new("6b462062-7cbf-400d-9fdb-813dd10f2778"), new("69be8bb4-d66d-47c8-865a-ed1589433782"), ".bmp,.dib,.rle", "image/bmp", false, true);
    public static readonly FileKind Png = new("PNG", new("1b7cfaf4-713f-473c-bbcd-6137425faeaf"), new("389ea17b-5078-4cde-b6ef-25c15175c751"), new("27949969-876a-41d7-9447-568f6a35a4dc"), ".png", "image/png", false, true);
    public static readonly FileKind Jpeg = new("JPEG", new("19e4a5aa-5662-4fc5-a0c0-1758028e1057"), new("9456a480-e88b-43ea-9e73-0b2d9b71b1ca"), new("1a34f5c1-4a5a-46dc-b644-1f4567e7a676"), ".jpeg,.jpe,.jpg,.jfif,.exif", "image/jpeg,image/jpe,image/jpg", false, false);
    public static readonly FileKind Gif = new("GIF", new("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5"), new("381dda3c-9ce9-4834-a23e-1f98f8fc52be"), new("114f5598-0b22-40a0-86a1-c83ea495adbd"), ".gif", "image/gif", true, true);
    public static readonly FileKind Tiff = new("TIFF", new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3"), new("b54e85d9-fe23-499f-8b88-6acea713752b"), new("0131be10-2001-4c5f-a9b0-cc88fab64ce8"), ".tiff,.tif", "image/tiff,image/tif", true, true);
    public static readonly FileKind Wmp = new("WMPhoto", new("57a37caa-367a-4540-916b-f183c5093a4b"), new("a26cec36-234c-4950-ae16-e34aace71d0d"), new("ac4ce3cb-e1c1-44cd-8215-5a1665509ec2"), ".wdp,.jxr", "image/vnd.ms-photo", false, true);
    public static readonly FileKind Ico = new("ICO", new("a3a860c4-338f-4c17-919a-fba4b5628f21"), new("c61bfcdf-2e0f-4aad-a8d7-e06bafebcdfe"), default, ".ico,.icon", "image/ico,image/x-icon", true, true);
    public static readonly FileKind Webp = new("WebP", new("e094b0e2-67f2-45b3-b0ea-115337ca7cf3"), new("7693e886-51c9-4070-8419-9f70738ec8fa"), default, ".webp", "image/webp", false, false);

    public static readonly FileKind[] All = [Bmp, Png, Jpeg, Gif, Tiff, Wmp, Ico, Webp];

    public static FileKind? Of(ReadOnlySpan<byte> b) =>
        b.Length < 8 ? null :
        b.StartsWith("BM"u8) ? Bmp :
        b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' ? Png :
        b[0] == 0xFF && b[1] == 0xD8 ? Jpeg :
        b.StartsWith("GIF8"u8) ? Gif :
        b.StartsWith("II*\0"u8) || b.StartsWith("MM\0*"u8) ? Tiff :
        b[0] == 'I' && b[1] == 'I' && b[2] == 0xBC ? Wmp :
        b[0] == 0 && b[1] == 0 && b[2] is 1 or 2 && b[3] == 0 && b[4] > 0 && b[5] == 0 ? Ico :
        b.StartsWith("RIFF"u8) && b.Length > 12 && b.Slice(8, 4).SequenceEqual("WEBP"u8) ? Webp : null;
}

/// <summary>A picture file that was opened. The points of a frame are read when somebody asks for them.</summary>
public sealed class Decoder
{
    public FileKind Kind { get; }
    public IReadOnlyList<Frame> Frames { get; }

    private Decoder(FileKind kind, List<Frame> frames) => (Kind, Frames) = (kind, frames);

    public static Decoder? Open(byte[] file)
    {
        var kind = FileKind.Of(file);
        var frames = new List<Frame>();
        if (kind == null) return null;
        if (kind == FileKind.Tiff) frames.AddRange(Tiff.Read(file));
        else if (kind == FileKind.Ico) ReadIcons(file, frames);
        else if (kind != FileKind.Wmp)
        {
            using var codec = SKCodec.Create(SKData.CreateCopy(file));
            if (codec == null) return null;
            var dpi = Resolution(kind, file);
            for (var i = 0; i < Math.Max(codec.FrameCount, 1); i++) frames.Add(new(file, i, codec.Info, kind, dpi));
        }
        return frames.Count == 0 ? null : new(kind, frames);
    }

    /// <summary>An icon file holds the same sign in several sizes. Each becomes a file with one sign only, for the codec to read.</summary>
    private static void ReadIcons(byte[] file, List<Frame> frames)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4));
        for (var i = 0; i < count && 6 + 16 * (i + 1) <= file.Length; i++)
        {
            var entry = file.AsSpan(6 + 16 * i, 16);
            var (size, at) = (BinaryPrimitives.ReadInt32LittleEndian(entry[8..]), BinaryPrimitives.ReadInt32LittleEndian(entry[12..]));
            if (size <= 0 || at < 0 || at + (long)size > file.Length) continue;
            byte[] one;
            if (file[at] == 0x89) one = file.AsSpan(at, size).ToArray();
            else
            {
                one = new byte[22 + size];
                (one[2], one[4]) = (1, 1);
                entry.CopyTo(one.AsSpan(6));
                BinaryPrimitives.WriteInt32LittleEndian(one.AsSpan(18), 22);
                file.AsSpan(at, size).CopyTo(one.AsSpan(22));
            }
            using var codec = SKCodec.Create(SKData.CreateCopy(one));
            if (codec != null) frames.Add(new(one, 0, codec.Info, FileKind.Ico, (96, 96)));
        }
    }

    private static (double, double) Resolution(FileKind kind, byte[] f)
    {
        static (double, double) Fit(double x, double y) => x > 0 && y > 0 ? (x, y) : (96, 96);
        if (kind == FileKind.Bmp && f.Length > 46)
            return Fit(Math.Round(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(38)) * .0254, 2), Math.Round(BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(42)) * .0254, 2));
        if (kind == FileKind.Png)
            for (var at = 8; at + 12 <= f.Length;)
            {
                var size = BinaryPrimitives.ReadInt32BigEndian(f.AsSpan(at));
                var name = f.AsSpan(at + 4, 4);
                if (size < 0 || name.SequenceEqual("IDAT"u8)) break;
                if (name.SequenceEqual("pHYs"u8) && size >= 9 && at + 17 <= f.Length && f[at + 16] == 1)
                    return Fit(BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(at + 8)) * .0254, BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(at + 12)) * .0254);
                at += size + 12;
            }
        if (kind == FileKind.Jpeg)
            for (var at = 2; at + 18 <= f.Length && f[at] == 0xFF && f[at + 1] != 0xDA; at += 2 + BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(at + 2)))
                if (f[at + 1] == 0xE0 && f.AsSpan(at + 4, 4).SequenceEqual("JFIF"u8) && f[at + 11] is 1 or 2)
                {
                    var by = f[at + 11] == 1 ? 1 : 2.54;
                    return Fit(BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(at + 12)) * by, BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(at + 14)) * by);
                }
        return (96, 96);
    }
}

public sealed unsafe class Frame : Picture
{
    private readonly byte[] _file;
    private readonly int _index;
    private readonly SKImageInfo _info;
    private readonly (double X, double Y) _dpi;
    private Bitmap? _done;

    public FileKind Kind { get; }
    public override int Width => _info.Width;
    public override int Height => _info.Height;
    public override double DpiX => _dpi.X;
    public override double DpiY => _dpi.Y;
    public override PixelLayout Layout { get; }
    public override Palette? Palette => _file.Length == 0 ? _done!.Palette : null;

    public Frame(byte[] file, int index, SKImageInfo info, FileKind kind, (double, double) dpi)
    {
        (_file, _index, _info, Kind, _dpi) = (file, index, info, kind, dpi);
        Layout = kind == FileKind.Gif || kind == FileKind.Ico ? PixelLayout.Bgra32 :
            info.ColorType == SKColorType.Gray8 ? PixelLayout.Gray8 :
            info.AlphaType != SKAlphaType.Opaque ? PixelLayout.Bgra32 :
            kind == FileKind.Jpeg ? PixelLayout.Bgr24 : PixelLayout.Bgr32;
    }

    public Frame(Bitmap done, FileKind kind) =>
        (_file, _info, _dpi, Kind, _done, Layout) = ([], new(done.Width, done.Height), done.Resolution, kind, done, done.Layout);

    /// <summary>All points, read from the file the first time.</summary>
    public Bitmap Points
    {
        get { lock (this) return _done ??= Read(); }
    }

    private Bitmap Read()
    {
        using var codec = SKCodec.Create(SKData.CreateCopy(_file)) ?? throw new InvalidDataException();
        var b = new Bitmap(Width, Height, Layout == PixelLayout.Bgr24 ? PixelLayout.Bgr32 : Layout);
        var info = new SKImageInfo(Width, Height, Layout == PixelLayout.Gray8 ? SKColorType.Gray8 : SKColorType.Bgra8888, Layout == PixelLayout.Bgra32 ? SKAlphaType.Unpremul : SKAlphaType.Opaque);
        codec.GetPixels(info, (nint)b.Bits, b.Stride, new SKCodecOptions(_index));
        if (Layout != b.Layout)
        {
            var raw = b;
            b = Bitmap.Of(new Converted(raw, Layout, null));
            GC.KeepAlive(raw);
        }
        b.Resolution = _dpi;
        return b;
    }

    public override void Copy(Area part, int stride, byte* to) => Points.Copy(part, stride, to);
}

public static unsafe class Encoder
{
    public static void Write(FileKind kind, IReadOnlyList<Picture> frames, Stream to, int quality)
    {
        if (frames.Count == 0) return;
        var first = frames[0];
        if (kind == FileKind.Tiff) Tiff.Write(frames, to);
        else if (kind == FileKind.Bmp) Bmp(first, to);
        else if (kind == FileKind.Gif) Gif.Write(frames, to);
        else if (kind == FileKind.Png) Png(first, to);
        else
        {
            using var image = first.ToImage();
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
            var bytes = data.ToArray();
            if (bytes.Length > 18 && bytes.AsSpan(6, 4).SequenceEqual("JFIF"u8))
            {
                bytes[13] = 1;
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(14), (ushort)Math.Clamp(Math.Round(first.DpiX), 1, 65535));
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(16), (ushort)Math.Clamp(Math.Round(first.DpiY), 1, 65535));
            }
            to.Write(bytes);
        }
    }

    private static void Png(Picture p, Stream to)
    {
        var alpha = p.Layout.HasAlpha() || p.Palette?.HasAlpha == true;
        var b = new Bitmap(p.Width, p.Height, alpha ? PixelLayout.Bgra32 : PixelLayout.Bgr32);
        new Converted(p, b.Layout, null).Copy(new(0, 0, b.Width, b.Height), b.Stride, b.Bits);
        using var map = new SKPixmap(new(b.Width, b.Height, SKColorType.Bgra8888, alpha ? SKAlphaType.Unpremul : SKAlphaType.Opaque), (nint)b.Bits, b.Stride);
        using var data = map.Encode(SKEncodedImageFormat.Png, 100) ?? throw new InvalidOperationException("The PNG image could not be encoded.");
        GC.KeepAlive(b);
        var bytes = data.ToArray();
        // The size of a point goes in after the first block, which is always 25 bytes long.
        to.Write(bytes, 0, 33);
        Span<byte> phys = stackalloc byte[21];
        BinaryPrimitives.WriteInt32BigEndian(phys, 9);
        "pHYs"u8.CopyTo(phys[4..]);
        BinaryPrimitives.WriteUInt32BigEndian(phys[8..], (uint)Math.Round(p.DpiX / .0254));
        BinaryPrimitives.WriteUInt32BigEndian(phys[12..], (uint)Math.Round(p.DpiY / .0254));
        phys[16] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(phys[17..], Crc(phys.Slice(4, 13)));
        to.Write(phys);
        to.Write(bytes, 33, bytes.Length - 33);
    }

    private static uint Crc(ReadOnlySpan<byte> s)
    {
        var c = 0xFFFFFFFF;
        foreach (var b in s)
        {
            c ^= b;
            for (var i = 0; i < 8; i++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1;
        }
        return ~c;
    }

    /// <summary>
    /// With the bits for a point that the picture has, where a file can have them: programs that read the file themselves count on that.
    /// Shades of grey are colours of a palette there.
    /// </summary>
    private static void Bmp(Picture p, Stream to)
    {
        var layout = p.Layout switch
        {
            PixelLayout.Indexed1 or PixelLayout.BlackWhite => PixelLayout.Indexed1,
            PixelLayout.Indexed2 or PixelLayout.Indexed4 or PixelLayout.Gray2 or PixelLayout.Gray4 => PixelLayout.Indexed4,
            PixelLayout.Indexed8 or PixelLayout.Gray8 => PixelLayout.Indexed8,
            PixelLayout.Bgr32 => PixelLayout.Bgr32,
            _ => p.Layout.HasAlpha() ? PixelLayout.Bgra32 : PixelLayout.Bgr24,
        };
        var bits = layout.Bits();
        var colors = !layout.IsIndexed() ? null : p.Palette is { Colors.Length: > 0 } own ? own : Palette.Made(bits == 1 ? 2 : bits == 4 ? 11 : 12, false);
        uint[] palette = [.. (colors?.Colors ?? []).Take(1 << Math.Min(bits, 8))];
        var stride = layout.Stride(p.Width) + 3 & ~3;
        using var w = new BinaryWriter(to, System.Text.Encoding.Latin1, true);
        var start = 54 + 4 * palette.Length;
        w.Write((ushort)0x4D42); w.Write(start + stride * p.Height); w.Write(0); w.Write(start);
        w.Write(40); w.Write(p.Width); w.Write(p.Height); w.Write((ushort)1); w.Write((ushort)bits); w.Write(0); w.Write(stride * p.Height);
        w.Write((int)Math.Round(p.DpiX / .0254)); w.Write((int)Math.Round(p.DpiY / .0254)); w.Write(palette.Length); w.Write(0);
        foreach (var c in palette) w.Write(c & 0xFFFFFF);
        var row = new byte[stride];
        var from = new Converted(p, layout, colors);
        fixed (byte* r = row)
            for (var y = p.Height - 1; y >= 0; y--)
            {
                from.Copy(new(0, y, p.Width, 1), stride, r);
                w.Write(row);
            }
    }
}
