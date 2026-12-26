using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Portable.Imaging;
using SkiaSharp;

namespace Portable.Drawing;

/// <summary>The numbers that System.Drawing has for the ways a point is kept.</summary>
internal static class Formats
{
    public const int Indexed1 = 0x30101, Indexed4 = 0x30402, Indexed8 = 0x30803, Gray16 = 0x101004, Rgb555 = 0x21005, Rgb565 = 0x21006, Argb1555 = 0x61007, Rgb24 = 0x21808, Rgb32 = 0x22009,
        Argb32 = 0x26200A, PArgb32 = 0xE200B, Rgb48 = 0x10300C, Argb64 = 0x34400D, PArgb64 = 0x1A400E;

    public static PixelLayout Layout(int format) => format switch
    {
        Indexed1 => PixelLayout.Indexed1, Indexed4 => PixelLayout.Indexed4, Indexed8 => PixelLayout.Indexed8, Gray16 => PixelLayout.Gray16, Rgb555 or Argb1555 => PixelLayout.Bgr555, Rgb565 => PixelLayout.Bgr565,
        Rgb24 => PixelLayout.Bgr24, Rgb32 => PixelLayout.Bgr32, Argb32 => PixelLayout.Bgra32, PArgb32 => PixelLayout.Pbgra32, Rgb48 => PixelLayout.Rgb48, Argb64 => PixelLayout.Rgba64, PArgb64 => PixelLayout.Prgba64,
        _ => throw Maths.Wrong(),
    };
    public static int Of(PixelLayout layout) => layout switch
    {
        PixelLayout.Indexed1 or PixelLayout.BlackWhite => Indexed1, PixelLayout.Indexed2 or PixelLayout.Indexed4 or PixelLayout.Gray2 or PixelLayout.Gray4 => Indexed4, PixelLayout.Indexed8 or PixelLayout.Gray8 => Indexed8,
        PixelLayout.Bgr555 => Rgb555, PixelLayout.Bgr565 => Rgb565, PixelLayout.Gray16 => Rgb24, PixelLayout.Bgr24 or PixelLayout.Rgb24 => Rgb24, PixelLayout.Pbgra32 => PArgb32,
        _ => layout.HasAlpha() ? Argb32 : Rgb32,
    };

    private static readonly uint[] Sixteen = [0xFF000000, 0xFF800000, 0xFF008000, 0xFF808000, 0xFF000080, 0xFF800080, 0xFF008080, 0xFF808080, 0xFFC0C0C0, 0xFFFF0000, 0xFF00FF00, 0xFFFFFF00, 0xFF0000FF, 0xFFFF00FF, 0xFF00FFFF, 0xFFFFFFFF];
    /// <summary>The colors that a new picture with a palette has.</summary>
    public static uint[]? Usual(PixelLayout layout) => layout switch { PixelLayout.Indexed1 => [0xFF000000, 0xFFFFFFFF], PixelLayout.Indexed4 => Sixteen, PixelLayout.Indexed8 => Palette.Made(8, true).Colors, _ => null };
}

/// <summary>What stands beside the points in a picture file. The numbers are those of TIFF.</summary>
internal sealed record Property(int Id, short Type, byte[] Value);

internal sealed unsafe class GpBitmap : Picture, IGround, IDisposable
{
    // The places where another part of the same picture is.
    public static readonly Guid Time = new("6aedbd6d-3fb5-418a-83a6-7f45229dc872"), Resolution = new("84236f7b-3bd3-428f-8dab-4ea1439ca315"), Page = new("7462dc86-6180-4c7e-8e3f-ee7333a7a483");
    public static readonly Guid MemoryBmp = new("b96b3caa-0728-11d3-9d7b-0000f81ef32e");

    private byte* _bits;
    /// <summary>Also goes away with the picture.</summary>
    public byte* Memory;
    private readonly bool _own;
    private SKSurface? _surface;
    private byte* _shadow;
    private bool _isDrawn;
    private Kept? _image;

    public override int Width { get; }
    public override int Height { get; }
    public override PixelLayout Layout { get; }
    public int Format { get; }
    public int Stride { get; }
    public byte* Scan0 => _bits;
    public (double X, double Y) Dpi = (96, 96);
    public override double DpiX => Dpi.X;
    public override double DpiY => Dpi.Y;
    public uint[]? Colors;
    public override Palette? Palette => Colors == null ? null : new() { Colors = Colors };
    public Guid Raw = MemoryBmp;
    public List<Property> Properties = [];
    private Decoder? _file;
    private int _frame;

    public GpBitmap(int width, int height, int format, int stride = 0, byte* bits = null)
    {
        (Layout, Format) = (Formats.Layout(format), format);
        if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4) throw Maths.Wrong();
        (Width, Height) = (width, height);
        _own = bits == null;
        Stride = _own ? Layout.Stride(width) + 3 & ~3 : stride;
        _bits = _own ? (byte*)NativeMemory.AllocZeroed((nuint)((long)Stride * height)) : bits;
        Colors = Formats.Usual(Layout);
    }

    /// <summary>The same points, in another form if one is asked for.</summary>
    public static GpBitmap Of(Picture from, int format = 0)
    {
        if (format == 0) format = Formats.Of(from.Layout);
        var to = new GpBitmap(from.Width, from.Height, format) { Dpi = (from.DpiX, from.DpiY) };
        if (from.Palette is { } p && to.Layout.IsIndexed()) to.Colors = p.Colors;
        else if (to.Layout == PixelLayout.Indexed8 && from.Layout == PixelLayout.Gray8) to.Colors = [.. Enumerable.Range(0, 256).Select(i => 0xFF000000 | (uint)(i * 0x10101))];
        if (from.Layout == to.Layout || from.Layout == PixelLayout.Gray8 && to.Layout == PixelLayout.Indexed8) from.Copy(new(0, 0, to.Width, to.Height), to.Stride, to._bits);
        else
        {
            var row = new uint[to.Width];
            fixed (uint* r = row)
                for (var y = 0; y < to.Height; y++) { from.Read(0, y, to.Width, r); to.Layout.Write(r, to.Row(y), to.Width, to.Colors); }
        }
        return to;
    }

    public static GpBitmap Open(byte[] file)
    {
        var d = Decoder.Open(file) ?? throw Maths.Wrong();
        var b = Frame(d, d.Kind == FileKind.Ico ? Largest(d) : 0);
        if (d.Kind == FileKind.Gif) b = b.Counted();
        (b._file, b.Raw) = (d, RawOf(d.Kind));
        if (d.Kind == FileKind.Jpeg) b.Properties = Exif.Read(file);
        if (d.Kind == FileKind.Gif && d.Frames.Count > 1)
        {
            using var codec = SKCodec.Create(SKData.CreateCopy(file));
            var times = new byte[4 * d.Frames.Count];
            for (var i = 0; i < d.Frames.Count; i++) BinaryPrimitives.WriteInt32LittleEndian(times.AsSpan(4 * i), codec.FrameInfo[i].Duration / 10);
            b.Properties = [new(0x5100, 4, times), new(0x5101, 3, BitConverter.GetBytes((short)Math.Max(0, codec.RepetitionCount)))];
        }
        return b;
    }
    private static int Largest(Decoder d) => Enumerable.Range(0, d.Frames.Count).MaxBy(i => d.Frames[i].Width * d.Frames[i].Height);
    private static GpBitmap Frame(Decoder d, int n)
    {
        var f = d.Frames[n];
        // The way through the codec makes 32 bits of everything; a file without holes has 24.
        return Of(f, f.Layout == PixelLayout.Bgr32 && d.Kind != FileKind.Bmp ? Formats.Rgb24 : 0);
    }
    /// <summary>With a number for each colour, if there are not too many.</summary>
    private GpBitmap Counted()
    {
        var (all, row) = (new Dictionary<uint, byte>(), new uint[Width]);
        var to = new GpBitmap(Width, Height, Formats.Indexed8) { Dpi = Dpi };
        fixed (uint* r = row)
            for (var y = 0; y < Height; y++)
            {
                Read(0, y, Width, r);
                for (var x = 0; x < Width; x++)
                {
                    var c = r[x] >> 24 == 0 ? 0xFFFFFF : r[x];
                    if (!all.TryGetValue(c, out var n))
                    {
                        if (all.Count == 256) { to.Dispose(); return this; }
                        all[c] = n = (byte)all.Count;
                    }
                    to.Row(y)[x] = n;
                }
            }
        to.Colors = [.. all.Keys.Concat(Enumerable.Repeat(0xFF000000, 256 - all.Count))];
        Dispose();
        return to;
    }
    private static Guid RawOf(FileKind k) => new(0xb96b3c00 | (uint)(k == FileKind.Bmp ? 0xab : k == FileKind.Jpeg ? 0xae : k == FileKind.Png ? 0xaf : k == FileKind.Gif ? 0xb0 : k == FileKind.Tiff ? 0xb1 : k == FileKind.Ico ? 0xb5 : 0xb7), 0x0728, 0x11d3, 0x9d, 0x7b, 0, 0, 0xf8, 0x1e, 0xf3, 0x2e);

    public Picture Clone() => new GpBitmap(this);
    private GpBitmap(GpBitmap from) : this(from.Width, from.Height, from.Format)
    {
        from.Copy(new(0, 0, Width, Height), Stride, _bits);
        (Dpi, Colors, Raw, Properties, _file, _frame) = (from.Dpi, from.Colors, from.Raw, [.. from.Properties], from._file, from._frame);
    }

    public Guid Dimension => _file?.Kind == FileKind.Gif ? Time : Page;
    public int FrameCount => _file?.Frames.Count ?? 1;
    /// <summary>This picture with another part of the file, or a new one where that has another size.</summary>
    public GpBitmap Select(int frame)
    {
        if (frame < 0 || frame >= FrameCount) throw Maths.Wrong();
        if (frame == _frame || _file == null) return this;
        _frame = frame;
        var f = Frame(_file, frame);
        if (_file.Kind == FileKind.Gif) f = f.Counted();
        if (f.Width != Width || f.Height != Height || f.Format != Format)
        {
            (f._file, f._frame, f.Raw, f.Properties) = (_file, frame, Raw, Properties);
            return f;
        }
        f.Copy(new(0, 0, Width, Height), Stride, _bits);
        if (f.Colors != null) Colors = f.Colors;
        f.Dispose();
        Touched();
        return this;
    }

    public byte* Row(int y) => _bits + (long)y * Stride;

    public override void Copy(Area part, int stride, byte* to)
    {
        Sync();
        var bits = Layout.Bits();
        var (first, shift, bytes) = (part.X * bits / 8, part.X * bits % 8, Layout.Stride(part.Width));
        for (var y = 0; y < part.Height; y++, to += stride)
        {
            var from = Row(part.Y + y) + first;
            if (shift == 0) Buffer.MemoryCopy(from, to, bytes, bytes);
            else for (var i = 0; i < bytes; i++) to[i] = (byte)(from[i] << shift | (first + i + 1 < Math.Abs(Stride) ? from[i + 1] >> 8 - shift : 0));
        }
    }

    public uint this[int x, int y]
    {
        get { uint c; if (x < 0 || y < 0 || x >= Width || y >= Height) throw Maths.Wrong(); Read(x, y, 1, &c); return c; }
        set
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height || Layout.IsIndexed()) throw Maths.Wrong();
            Sync();
            Layout.Write(&value, Row(y) + (long)x * Layout.Bits() / 8, 1, Colors);
            Touched();
        }
    }

    // Skia draws on points that are multiplied with their alpha, in 32 bits. A picture of that kind is drawn on as it is, others have a double
    // for that, and what was drawn there goes back when somebody looks at the picture.

    private bool IsDirect => Layout is PixelLayout.Pbgra32 or PixelLayout.Bgr32 && Stride > 0;

    public SKCanvas Canvas
    {
        get
        {
            if (_surface != null) return _surface.Canvas;
            if (Layout.IsIndexed()) throw new InvalidOperationException("A Graphics object cannot be created from an image that has an indexed pixel format.");
            var info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, Layout.HasAlpha() || Format == Formats.Argb1555 ? SKAlphaType.Premul : SKAlphaType.Opaque);
            if (IsDirect) _surface = SKSurface.Create(info, (nint)_bits, Stride);
            else
            {
                _shadow = (byte*)NativeMemory.Alloc((nuint)info.BytesSize64);
                Load();
                _surface = SKSurface.Create(info, (nint)_shadow, info.RowBytes);
            }
            return _surface.Canvas;
        }
    }
    private void Load()
    {
        for (var y = 0; y < Height; y++)
        {
            var row = (uint*)_shadow + (long)y * Width;
            Layout.Read(Row(y), row, Width, Colors);
            if (Layout.HasAlpha()) for (var x = 0; x < Width; x++) row[x] = PixelLayouts.Premultiply(row[x]);
        }
    }

    /// <summary>Somebody has drawn on it.</summary>
    public void Drawn() { _isDrawn = true; Forget(); }
    private void Forget() { _image?.Release(); _image = null; }

    public void Sync()
    {
        if (!_isDrawn || _surface == null) return;
        _surface.Flush();
        _isDrawn = false;
        if (_shadow == null) return;
        var was = new uint[Width];
        fixed (uint* r = was)
            for (var y = 0; y < Height; y++)
            {
                var row = (uint*)_shadow + (long)y * Width;
                Layout.Read(Row(y), r, Width, Colors);
                var changed = false;
                // What nobody has drawn on stays as it was: on the way through the alpha the last bits would get lost.
                for (var x = 0; x < Width; x++)
                    if (row[x] != (Layout.HasAlpha() ? PixelLayouts.Premultiply(r[x]) : r[x])) { r[x] = PixelLayouts.Unmultiply(row[x]); changed = true; }
                if (changed) Layout.Write(r, Row(y), Width, Colors);
            }
    }

    /// <summary>Somebody has written to the points.</summary>
    public void Touched()
    {
        Forget();
        if (_shadow == null) return;
        _surface!.Flush();
        Load();
        _surface.Canvas.Discard();
    }

    public override SKImage ToImage()
    {
        if (!_own) return base.ToImage();
        // The one who asks puts it away after use. What was drawn with it may still look into it then.
        return (_image ??= new(base.ToImage())).Lend();
    }

    /// <summary>
    /// The points of a bitmap as they were at one moment, in the form of the renderer. Images look into them without a
    /// copy. The points stay until the last of these images is gone, and not only until the bitmap changes or is put
    /// away: a page for a printer is drawn later, and an icon lives longer than the bitmap that it was made of.
    /// </summary>
    private sealed class Kept(SKImage points)
    {
        // The bitmap itself is the first that holds them.
        private int _holders = 1;

        /// <summary>An image that looks into the points, and holds them as long as it or a drawing with it is there.</summary>
        public SKImage Lend()
        {
            using var at = points.PeekPixels();
            Interlocked.Increment(ref _holders);
            var lent = SKImage.FromPixels(at, (_, _) => Release());
            // Skia makes no image of what it takes for wrong, and then it never says that it is done with the points.
            if (lent == null) Release();
            return lent!;
        }

        public void Release()
        {
            if (Interlocked.Decrement(ref _holders) == 0) points.Dispose();
        }
    }

    public void Dispose()
    {
        Forget();
        // The memory belongs to somebody who wants to see in it what was drawn.
        if (!_own) Sync();
        _surface?.Dispose();
        _surface = null;
        GC.SuppressFinalize(this);
        Free();
    }
    ~GpBitmap() => Free();
    private void Free()
    {
        if (_shadow != null) NativeMemory.Free(_shadow);
        if (_own && _bits != null) NativeMemory.Free(_bits);
        if (Memory != null) NativeMemory.Free(Memory);
        _shadow = _bits = Memory = null;
    }

    public int Flags => (Layout.HasAlpha() || Colors is { } c && Array.Exists(c, x => x >> 24 != 255) ? 2 : 0) | (_file == null ? 0 : 0x13000 | (Layout == PixelLayout.Indexed8 && _file.Kind == FileKind.Jpeg ? 0x40 : 0x10));

    // Files that get one page after the other.

    private (FileKind Kind, Func<Stream> To, int Quality, List<Picture> Frames)? _saving;

    public void Save(FileKind kind, Func<Stream> to, int quality, bool more)
    {
        Sync();
        using (var s = to()) Encoder.Write(kind, [this], s, quality);
        _saving = more ? (kind, to, quality, [Clone()]) : null;
    }
    public void SaveMore(GpBitmap? next)
    {
        if (_saving is not var (kind, to, quality, frames)) throw Maths.Wrong();
        frames.Add((next ?? this).Clone());
        using var s = to();
        Encoder.Write(kind, frames, s, quality);
    }
    public void SaveEnd() => _saving = null;
}

/// <summary>What a camera writes beside the picture.</summary>
internal static class Exif
{
    public static List<Property> Read(byte[] f)
    {
        var all = new List<Property>();
        for (var at = 2; at + 10 <= f.Length && f[at] == 0xFF && f[at + 1] != 0xDA; at += 2 + BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(at + 2)))
            if (f[at + 1] == 0xE1 && f.AsSpan(at + 4, 4).SequenceEqual("Exif"u8))
            {
                try { Directory(f.AsSpan(at + 10, Math.Min(BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(at + 2)) - 8, f.Length - at - 10)), -1, all, 0); }
                catch (ArgumentOutOfRangeException) { /* Cut off: what came before counts. */ }
                break;
            }
        return all;
    }
    private static void Directory(ReadOnlySpan<byte> t, int at, List<Property> to, int depth)
    {
        var big = t[0] == 'M';
        int Short(ReadOnlySpan<byte> s, int i) => big ? BinaryPrimitives.ReadUInt16BigEndian(s[i..]) : BinaryPrimitives.ReadUInt16LittleEndian(s[i..]);
        int Int(ReadOnlySpan<byte> s, int i) => big ? BinaryPrimitives.ReadInt32BigEndian(s[i..]) : BinaryPrimitives.ReadInt32LittleEndian(s[i..]);
        if (at < 0) at = Int(t, 4);
        var count = Short(t, at);
        for (var i = 0; i < count; i++)
        {
            var e = at + 2 + 12 * i;
            var (id, type, n) = (Short(t, e), Short(t, e + 2), Int(t, e + 4));
            if (type is < 1 or > 12 || n is < 0 or > 1 << 20) continue;
            var size = type is 1 or 2 or 6 or 7 ? 1 : type is 3 or 8 ? 2 : type is 5 or 10 or 12 ? 8 : 4;
            var from = size * n <= 4 ? e + 8 : Int(t, e + 8);
            if (from < 0 || from + size * n > t.Length) continue;
            var value = t.Slice(from, size * n).ToArray();
            // System.Drawing gives numbers as the machine has them.
            var unit = size == 8 && type != 12 ? 4 : size;
            if (big && unit > 1) for (var k = 0; k + unit <= value.Length; k += unit) Array.Reverse(value, k, unit);
            if (id is 0x8769 or 0x8825 && depth == 0) Directory(t, BitConverter.ToInt32(value), to, 1);
            else to.Add(new(id, (short)(type is 6 ? 1 : type is 8 ? 3 : type), value));
        }
    }
}

internal enum ImageAdjust { Default, Bitmap, Brush, Pen, Text }

/// <summary>How the colors of a picture change while it is drawn.</summary>
internal sealed unsafe class GpAttributes
{
    private sealed class Change
    {
        public float[]? Matrix, Gray;
        public int MatrixFlags, Channel = -1;
        public float? Gamma, Threshold;
        public (uint Low, uint High)? Keys;
        public (uint From, uint To)[]? Table;
        public bool IsOff;
        public bool IsNothing => IsOff || Matrix == null && Gamma == null && Threshold == null && Keys == null && Table == null && Channel < 0;
        public Change Clone() => (Change)MemberwiseClone();
    }
    private Change?[] _changes = new Change?[5];
    public int Wrap = 4;
    public uint Outside;

    public GpAttributes Clone() => new() { _changes = [.. _changes.Select(c => c?.Clone())], Wrap = Wrap, Outside = Outside };
    private Change At(int type) => _changes[type is >= 0 and < 5 ? type : throw Maths.Wrong()] ??= new();

    public void Matrix(int type, float[]? matrix, float[]? gray, int flags) { var c = At(type); (c.Matrix, c.Gray, c.MatrixFlags) = (matrix, gray, flags); }
    public void Gamma(int type, float? to) => At(type).Gamma = to;
    public void Threshold(int type, float? to) => At(type).Threshold = to;
    public void Keys(int type, (uint, uint)? to) => At(type).Keys = to;
    public void Table(int type, (uint, uint)[]? to) => At(type).Table = to;
    public void Off(int type, bool to) => At(type).IsOff = to;
    public void Channel(int type, int to) => At(type).Channel = to;

    public bool Changes(ImageAdjust what) => Of(what) is { IsNothing: false };
    private Change? Of(ImageAdjust what) => _changes[(int)what] ?? _changes[0];

    public uint[] Apply(uint[] colors, ImageAdjust what)
    {
        var to = (uint[])colors.Clone();
        if (Of(what) is { IsNothing: false } c) fixed (uint* p = to) Apply(c, p, to.Length);
        return to;
    }
    public GpBitmap Apply(GpBitmap from, ImageAdjust what)
    {
        if (Of(what) is not { IsNothing: false } c) return from;
        var to = GpBitmap.Of(from, Formats.Argb32);
        for (var y = 0; y < to.Height; y++) Apply(c, (uint*)to.Row(y), to.Width);
        return to;
    }
    private static void Apply(Change c, uint* p, int count)
    {
        static float Part(uint v, int shift) => (v >> shift & 255) / 255f;
        static uint Whole(float f) => (uint)Math.Clamp(f * 255 + .5f, 0, 255);
        var gamma = c.Gamma is { } g ? Enumerable.Range(0, 256).Select(i => (uint)Math.Clamp(Math.Pow(i / 255.0, g) * 255 + .5, 0, 255)).ToArray() : null;
        for (var i = 0; i < count; i++)
        {
            var v = p[i];
            if (c.Table != null) foreach (var (from, to) in c.Table) if (v == from) { v = to; break; }
            if (c.Keys is var (low, high))
            {
                bool In(int s) => (v >> s & 255) >= (low >> s & 255) && (v >> s & 255) <= (high >> s & 255);
                if (In(0) && In(8) && In(16)) { p[i] = 0; continue; }
            }
            var m = c.Matrix;
            if (m != null && c.MatrixFlags != 0 && (v & 255) == (v >> 8 & 255) && (v & 255) == (v >> 16 & 255)) m = c.MatrixFlags == 2 ? c.Gray : null;
            if (m != null)
            {
                var (r, gr, b, a) = (Part(v, 16), Part(v, 8), Part(v, 0), Part(v, 24));
                float Row(int k) => r * m[k] + gr * m[5 + k] + b * m[10 + k] + a * m[15 + k] + m[20 + k];
                v = Whole(Row(2)) | Whole(Row(1)) << 8 | Whole(Row(0)) << 16 | Whole(Row(3)) << 24;
            }
            if (gamma != null) v = gamma[v & 255] | gamma[v >> 8 & 255] << 8 | gamma[v >> 16 & 255] << 16 | v & 0xFF000000;
            if (c.Threshold is { } t) v = (Part(v, 0) > t ? 255u : 0) | (Part(v, 8) > t ? 255u : 0) << 8 | (Part(v, 16) > t ? 255u : 0) << 16 | v & 0xFF000000;
            if (c.Channel >= 0)
            {
                // Cyan, magenta and yellow are what is missing to white, and black what all three have.
                var (cy, ma, ye) = (255 - (v >> 16 & 255), 255 - (v >> 8 & 255), 255 - (v & 255));
                var k = Math.Min(cy, Math.Min(ma, ye));
                var one = 255 - (c.Channel switch { 0 => cy - k, 1 => ma - k, 2 => ye - k, _ => k });
                v = one | one << 8 | one << 16 | v & 0xFF000000;
            }
            p[i] = v;
        }
    }
}

/// <summary>A stream of COM, as System.Drawing makes one of every stream of .NET.</summary>
internal sealed unsafe class ComStream(nint at) : Stream
{
    private readonly nint* _table = *(nint**)at;
    private static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }

    public static byte[] All(nint at)
    {
        using var s = new ComStream(at);
        s.Position = 0;
        using var to = new MemoryStream();
        s.CopyTo(to);
        return to.ToArray();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        uint read = 0;
        if (count > 0) fixed (byte* b = &buffer[offset]) Check(((delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)_table[3])(at, b, (uint)count, &read));
        return (int)read;
    }
    public override void Write(byte[] buffer, int offset, int count)
    {
        uint written = 0;
        if (count > 0) fixed (byte* b = &buffer[offset]) Check(((delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)_table[4])(at, b, (uint)count, &written));
    }
    public override long Seek(long offset, SeekOrigin origin)
    {
        ulong now = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, long, uint, ulong*, int>)_table[5])(at, offset, (uint)origin, &now));
        return (long)now;
    }
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => true;
    public override long Length { get { var now = Position; var end = Seek(0, SeekOrigin.End); Position = now; return end; } }
    public override long Position { get => Seek(0, SeekOrigin.Current); set => Seek(value, SeekOrigin.Begin); }
    public override void SetLength(long value) => Check(((delegate* unmanaged[Stdcall]<nint, ulong, int>)_table[6])(at, (ulong)value));
    public override void Flush() { }
}

public static unsafe partial class Flat
{
    private static GpBitmap Bits(nint image) => Of<GpBitmap>(image);

    private static byte[] FileAt(char* name)
    {
        var path = new string(name);
        // What System.Drawing has always said when there is no such file.
        return File.Exists(path) ? File.ReadAllBytes(path) : throw new FileNotFoundException(path);
    }
    public static void GdipCreateBitmapFromFile(char* name, nint* to) => Put(to, GpBitmap.Open(FileAt(name)));
    public static void GdipCreateBitmapFromFileICM(char* name, nint* to) => Put(to, GpBitmap.Open(FileAt(name)));
    public static void GdipLoadImageFromFile(char* name, nint* to) => Put(to, GpBitmap.Open(FileAt(name)));
    public static void GdipLoadImageFromFileICM(char* name, nint* to) => Put(to, GpBitmap.Open(FileAt(name)));
    public static void GdipCreateBitmapFromStream(nint s, nint* to) => Put(to, GpBitmap.Open(ComStream.All(s)));
    public static void GdipCreateBitmapFromStreamICM(nint s, nint* to) => Put(to, GpBitmap.Open(ComStream.All(s)));
    public static void GdipLoadImageFromStream(nint s, nint* to) => Put(to, GpBitmap.Open(ComStream.All(s)));
    public static void GdipLoadImageFromStreamICM(nint s, nint* to) => Put(to, GpBitmap.Open(ComStream.All(s)));
    public static void GdipCreateBitmapFromScan0(int width, int height, int stride, int format, byte* scan0, nint* to) => Put(to, new GpBitmap(width, height, format, stride, scan0));
    public static void GdipCreateBitmapFromGraphics(int width, int height, nint g, nint* to) => Put(to, new GpBitmap(width, height, Formats.PArgb32) { Dpi = (Canvas(g).DpiX, Canvas(g).DpiY) });
    public static void GdipCloneImage(nint image, nint* to) => Put(to, Bits(image).Clone());
    public static void GdipDisposeImage(nint image) => Handles.Release(image);
    public static void GdipCloneBitmapArea(float x, float y, float w, float h, int format, nint image, nint* to) => GdipCloneBitmapAreaI((int)x, (int)y, (int)w, (int)h, format, image, to);
    public static void GdipCloneBitmapAreaI(int x, int y, int w, int h, int format, nint image, nint* to)
    {
        var b = Bits(image);
        if (w <= 0 || h <= 0 || x < 0 || y < 0 || x + w > b.Width || y + h > b.Height) throw new OutOfMemoryException();
        var made = GpBitmap.Of(new Clipped(b, new(x, y, w, h)), format);
        made.Raw = b.Raw;
        Put(to, made);
    }
    public static void GdipBitmapConvertFormat(nint image, int format, int dither, int kind, uint* palette, float threshold) => throw new NotImplementedException();

    public static void GdipBitmapGetPixel(nint image, int x, int y, uint* to) => *to = Bits(image)[x, y];
    public static void GdipBitmapSetPixel(nint image, int x, int y, uint to) => Bits(image)[x, y] = to;
    public static void GdipBitmapSetResolution(nint image, float x, float y) => Bits(image).Dpi = x > 0 && y > 0 ? (x, y) : throw Maths.Wrong();

    public struct LockedData { internal int Width, Height, Stride, Format; internal byte* Scan0; internal nint Reserved; }
    /// <summary>1 for reading, 2 for writing, 4 for memory that the app brings.</summary>
    private sealed record Locked(int X, int Y, int How, bool IsDirect, bool IsTheirs);

    public static void GdipBitmapLockBits(nint image, RectI* part, uint how, int format, LockedData* to)
    {
        var b = Bits(image);
        var r = part == null ? new RectI { Width = b.Width, Height = b.Height } : *part;
        if (r.X < 0 || r.Y < 0 || r.Width <= 0 || r.Height <= 0 || r.X + r.Width > b.Width || r.Y + r.Height > b.Height) throw Maths.Wrong();
        b.Sync();
        var (layout, theirs) = (Formats.Layout(format), (how & 4) != 0);
        (to->Width, to->Height, to->Format) = (r.Width, r.Height, format);
        var direct = !theirs && format == b.Format && r.X * layout.Bits() % 8 == 0;
        to->Reserved = New(new Locked(r.X, r.Y, (int)how, direct, theirs));
        if (direct) { to->Stride = b.Stride; to->Scan0 = b.Row(r.Y) + r.X * layout.Bits() / 8; return; }
        if (!theirs)
        {
            to->Stride = layout.Stride(r.Width) + 3 & ~3;
            to->Scan0 = (byte*)NativeMemory.AllocZeroed((nuint)((long)to->Stride * r.Height));
        }
        if ((how & 1) == 0 && theirs) return;
        var row = new uint[r.Width];
        fixed (uint* p = row)
            for (var y = 0; y < r.Height; y++)
            {
                var line = to->Scan0 + (long)y * to->Stride;
                if (layout == b.Layout) { b.Copy(new(r.X, r.Y + y, r.Width, 1), 0, line); continue; }
                b.Read(r.X, r.Y + y, r.Width, p);
                layout.Write(p, line, r.Width, b.Colors ?? Formats.Usual(layout));
            }
    }
    public static void GdipBitmapUnlockBits(nint image, LockedData* data)
    {
        var b = Bits(image);
        var l = Of<Locked>(data->Reserved);
        Handles.Forget(data->Reserved);
        if ((l.How & 2) != 0)
        {
            if (!l.IsDirect)
            {
                var layout = Formats.Layout(data->Format);
                var row = new uint[data->Width];
                fixed (uint* p = row)
                    for (var y = 0; y < data->Height; y++)
                    {
                        layout.Read(data->Scan0 + (long)y * data->Stride, p, data->Width, b.Colors ?? Formats.Usual(layout));
                        b.Layout.Write(p, b.Row(l.Y + y) + (long)l.X * b.Layout.Bits() / 8, data->Width, b.Colors);
                    }
            }
            b.Touched();
        }
        if (!l.IsDirect && !l.IsTheirs) NativeMemory.Free(data->Scan0);
        data->Scan0 = null;
        data->Reserved = 0;
    }

    public static void GdipGetImageWidth(nint image, int* to) => *to = Bits(image).Width;
    public static void GdipGetImageHeight(nint image, int* to) => *to = Bits(image).Height;
    public static void GdipGetImageDimension(nint image, float* w, float* h) => (*w, *h) = (Bits(image).Width, Bits(image).Height);
    public static void GdipGetImageBounds(nint image, RectF* to, int* unit) => (*to, *unit) = (new(0, 0, Bits(image).Width, Bits(image).Height), GpGraphics.Pixel);
    public static void GdipGetImageHorizontalResolution(nint image, float* to) => *to = (float)Bits(image).DpiX;
    public static void GdipGetImageVerticalResolution(nint image, float* to) => *to = (float)Bits(image).DpiY;
    public static void GdipGetImagePixelFormat(nint image, int* to) => *to = Bits(image).Format;
    public static void GdipGetImageRawFormat(nint image, Guid* to) => *to = Bits(image).Raw;
    public static void GdipGetImageType(nint image, int* to) => *to = Told(Bits(image) != null);
    public static void GdipGetImageFlags(nint image, int* to) => *to = Bits(image).Flags;
    public static void GdipImageForceValidation(nint image) => Bits(image);
    public static void GdipImageGetFrameDimensionsCount(nint image, int* to) => *to = Told(Bits(image) != null);
    public static void GdipImageGetFrameDimensionsList(nint image, Guid* to, int count) { if (count > 0) *to = Bits(image).Dimension; }
    public static void GdipImageGetFrameCount(nint image, Guid* dimension, int* to) => *to = *dimension == Bits(image).Dimension || *dimension == GpBitmap.Page ? Bits(image).FrameCount : throw Maths.Wrong();
    public static void GdipImageSelectActiveFrame(nint image, Guid* dimension, int frame)
    {
        var b = Bits(image);
        if (b.Select(frame) is var other && other != b) { Handles.Replace(image, other); b.Dispose(); }
    }

    public static void GdipGetImagePaletteSize(nint image, int* to) => *to = 8 + 4 * (Bits(image).Colors?.Length ?? 0);
    /// <summary>First what kind of colors there are and how many, then they themselves.</summary>
    public static void GdipGetImagePalette(nint image, uint* to, int size)
    {
        var c = Bits(image).Colors ?? [];
        to[0] = (Array.Exists(c, x => x >> 24 != 255) ? 1u : 0) | (c.Length > 0 && Array.TrueForAll(c, x => (x & 255) == (x >> 8 & 255) && (x & 255) == (x >> 16 & 255)) ? 2u : 0);
        to[1] = (uint)c.Length;
        Fill(to + 2, c, (size - 8) / 4);
    }
    public static void GdipSetImagePalette(nint image, uint* from)
    {
        var b = Bits(image);
        if (!b.Layout.IsIndexed() || from[1] > 256) throw Maths.Wrong();
        b.Colors = new ReadOnlySpan<uint>(from + 2, (int)from[1]).ToArray();
        b.Touched();
    }

    public static void GdipImageRotateFlip(nint image, int how)
    {
        // The picture stays the same for the app, but it may get another size: so the number means another one from now on.
        var b = Bits(image);
        if (how == 0) return;
        var turned = GpBitmap.Of(new Swapped(b, how), b.Format);
        (turned.Raw, turned.Properties, turned.Colors, turned.Dpi) = (b.Raw, b.Properties, b.Colors, how % 2 == 0 ? b.Dpi : (b.Dpi.Y, b.Dpi.X));
        Handles.Replace(image, turned);
        b.Dispose();
    }
    /// <summary>First turned to the right by some quarters, and then left and right are changed.</summary>
    private sealed class Swapped(GpBitmap from, int how) : Picture
    {
        public override int Width => how % 2 == 0 ? from.Width : from.Height;
        public override int Height => how % 2 == 0 ? from.Height : from.Width;
        public override PixelLayout Layout => from.Layout;
        public override Palette? Palette => from.Palette;
        public override void Copy(Area part, int stride, byte* to)
        {
            var bits = Layout.Bits();
            from.Sync();
            for (var y = 0; y < part.Height; y++)
                for (var x = 0; x < part.Width; x++)
                {
                    var (u, v) = (part.X + x, part.Y + y);
                    if (how >= 4) u = Width - 1 - u;
                    var (p, q) = (how & 3) switch { 0 => (u, v), 1 => (v, from.Height - 1 - u), 2 => (from.Width - 1 - u, from.Height - 1 - v), _ => (from.Width - 1 - v, u) };
                    byte* source = from.Row(q) + (long)p * bits / 8, target = to + (long)y * stride + (long)x * bits / 8;
                    if (bits >= 8) { for (var i = 0; i < bits / 8; i++) target[i] = source[i]; continue; }
                    var (mask, at) = ((1 << bits) - 1, 8 - bits - x * bits % 8);
                    *target = (byte)(*target & ~(mask << at) | (*source >> 8 - bits - p * bits % 8 & mask) << at);
                }
        }
    }

    public static void GdipGetImageThumbnail(nint image, int width, int height, nint* to, nint asked, void* data)
    {
        if (width <= 0 || height <= 0) (width, height) = (120, 120);
        var small = new GpBitmap(width, height, Formats.PArgb32);
        using (var from = Bits(image).ToImage()) small.Canvas.DrawImage(from, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        small.Drawn();
        Put(to, small);
    }

    // What stands beside the points.

    public struct Item { internal int Id, Length; internal short Type; internal byte* Value; }
    private static void Give(Property p, Item* to, byte* at)
    {
        *to = new() { Id = p.Id, Length = p.Value.Length, Type = p.Type, Value = at };
        p.Value.CopyTo(new Span<byte>(at, p.Value.Length));
    }
    private static Property Property(nint image, int id) => Bits(image).Properties.Find(p => p.Id == id) ?? throw new ArgumentException("Property cannot be found.");
    public static void GdipGetPropertyCount(nint image, int* to) => *to = Bits(image).Properties.Count;
    public static void GdipGetPropertyIdList(nint image, int count, int* to) => Fill(to, [.. Bits(image).Properties.Select(p => p.Id)], count);
    public static void GdipGetPropertyItemSize(nint image, int id, int* to) => *to = sizeof(Item) + Property(image, id).Value.Length;
    public static void GdipGetPropertyItem(nint image, int id, int size, Item* to) => Give(Property(image, id), to, (byte*)(to + 1));
    public static void GdipGetPropertySize(nint image, int* size, int* count) => (*size, *count) = (Bits(image).Properties.Sum(p => sizeof(Item) + p.Value.Length), Bits(image).Properties.Count);
    public static void GdipGetAllPropertyItems(nint image, int size, int count, Item* to)
    {
        var at = (byte*)(to + count);
        foreach (var p in Bits(image).Properties) { Give(p, to++, at); at += p.Value.Length; }
    }
    public static void GdipSetPropertyItem(nint image, Item* from)
    {
        Bits(image).Properties.RemoveAll(p => p.Id == from->Id);
        Bits(image).Properties.Add(new(from->Id, from->Type, new ReadOnlySpan<byte>(from->Value, from->Length).ToArray()));
    }
    public static void GdipRemovePropertyItem(nint image, int id) => Bits(image).Properties.Remove(Property(image, id));

    // Files.

    private sealed record Codec(FileKind? Kind, string Name, string Endings, string Mime, byte Number, byte Format, bool Writes, byte[][] Begins, byte[][] Masks)
    {
        public Guid Id => new(0x557cf400u + Number, 0x1a04, 0x11d3, 0x9a, 0x73, 0, 0, 0xf8, 0x1e, 0xf3, 0x2e);
        public Guid FormatId => new(0xb96b3c00u + Format, 0x0728, 0x11d3, 0x9d, 0x7b, 0, 0, 0xf8, 0x1e, 0xf3, 0x2e);
    }
    private static readonly Codec[] Codecs =
    [
        Known(FileKind.Bmp, "BMP", "*.BMP;*.DIB;*.RLE", "image/bmp", 0, 0xab, "BM"u8.ToArray()),
        Known(FileKind.Jpeg, "JPEG", "*.JPG;*.JPEG;*.JPE;*.JFIF", "image/jpeg", 1, 0xae, [0xFF, 0xD8]),
        Known(FileKind.Gif, "GIF", "*.GIF", "image/gif", 2, 0xb0, "GIF89a"u8.ToArray(), "GIF87a"u8.ToArray()),
        Known(FileKind.Tiff, "TIFF", "*.TIF;*.TIFF", "image/tiff", 5, 0xb1, "II"u8.ToArray(), "MM"u8.ToArray()),
        Known(FileKind.Png, "PNG", "*.PNG", "image/png", 6, 0xaf, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        Known(FileKind.Ico, "ICO", "*.ICO", "image/x-icon", 7, 0xb5, [0, 0, 1, 0]) with { Writes = false },
    ];
    private static Codec Known(FileKind kind, string name, string endings, string mime, byte number, byte format, params byte[][] begins) =>
        new(kind, name, endings, mime, number, format, true, begins, [.. begins.Select(b => Enumerable.Repeat((byte)0xFF, b.Length).ToArray())]);

    public struct CodecInfo { internal Guid Id, Format; internal char* Name, Dll, Description, Endings, Mime; internal int Flags, Version, Count, Size; internal byte* Patterns, Masks; }
    private static int SizeOf(Codec[] all) => all.Sum(c => sizeof(CodecInfo) + 2 * ($"Built-in {c.Name} Codec".Length + c.Name.Length + c.Endings.Length + c.Mime.Length + 4) + 2 * c.Begins.Sum(b => b.Length));
    private static void Give(Codec[] all, int size, CodecInfo* to)
    {
        if (size < SizeOf(all)) throw Maths.Wrong();
        var at = (byte*)(to + all.Length);
        char* Text(string s) { var p = (char*)at; s.CopyTo(new Span<char>(p, s.Length)); p[s.Length] = '\0'; at += 2 * (s.Length + 1); return p; }
        byte* Bytes(byte[][] b) { var p = at; foreach (var x in b) { x.CopyTo(new Span<byte>(at, x.Length)); at += x.Length; } return p; }
        for (var i = 0; i < all.Length; i++)
        {
            var c = all[i];
            to[i] = new()
            {
                Id = c.Id, Format = c.FormatId, Name = Text($"Built-in {c.Name} Codec"), Description = Text(c.Name), Endings = Text(c.Endings), Mime = Text(c.Mime),
                Flags = c.Writes ? 0x10007 : 0x10006, Version = 1, Count = c.Begins.Length, Size = c.Begins[0].Length,
            };
        }
        for (var i = 0; i < all.Length; i++) { to[i].Patterns = Bytes(all[i].Begins); to[i].Masks = Bytes(all[i].Masks); }
    }
    private static Codec[] Writers => [.. Codecs.Where(c => c.Writes)];
    public static void GdipGetImageDecodersSize(int* count, int* size) => (*count, *size) = (Codecs.Length, SizeOf(Codecs));
    public static void GdipGetImageDecoders(int count, int size, CodecInfo* to) => Give(Codecs, size, to);
    public static void GdipGetImageEncodersSize(int* count, int* size) => (*count, *size) = (Writers.Length, SizeOf(Writers));
    public static void GdipGetImageEncoders(int count, int size, CodecInfo* to) => Give(Writers, size, to);

    public struct Wish { internal Guid What; internal int Count, Type; internal void* Value; }
    public struct Wishes { internal int Count; internal Wish First; }
    private static readonly Guid Quality = new("1d5be4b5-fa4a-452d-9cdd-5db35105e7eb"), SaveFlag = new("292266fc-ac40-47bf-8cfc-a85b89a655de");
    private static int? Wanted(Wishes* all, in Guid what)
    {
        for (var i = 0; all != null && i < all->Count; i++)
            if ((&all->First)[i] is { Count: > 0 } w && w.What == what) return w.Type == 3 ? *(short*)w.Value : *(int*)w.Value;
        return null;
    }
    private static void Save(nint image, Guid* encoder, Wishes* wishes, Func<Stream> to)
    {
        var kind = Array.Find(Codecs, c => c.Writes && c.Id == *encoder)?.Kind ?? throw new FileNotFoundException("No codec for that.");
        Bits(image).Save(kind, to, Math.Clamp(Wanted(wishes, Quality) ?? 75, 1, 100), Wanted(wishes, SaveFlag) == 18);
    }
    public static void GdipSaveImageToFile(nint image, char* name, Guid* encoder, Wishes* wishes) { var path = new string(name); Save(image, encoder, wishes, () => File.Create(path)); }
    public static void GdipSaveImageToStream(nint image, nint stream, Guid* encoder, Wishes* wishes)
    {
        // Its place is where the picture begins, also when it is written again with one page more.
        var start = new ComStream(stream).Position;
        Save(image, encoder, wishes, () => { var s = new ComStream(stream); s.Position = start; return s; });
    }
    public static void GdipSaveAdd(nint image, Wishes* wishes) { if (Wanted(wishes, SaveFlag) == 20) Bits(image).SaveEnd(); else Bits(image).SaveMore(null); }
    public static void GdipSaveAddImage(nint image, nint next, Wishes* wishes) => Bits(image).SaveMore(Bits(next));

    // How colors change.

    private static GpAttributes Changes(nint a) => Of<GpAttributes>(a);
    public static void GdipCreateImageAttributes(nint* to) => Put(to, new GpAttributes());
    public static void GdipCloneImageAttributes(nint a, nint* to) => Put(to, Changes(a).Clone());
    public static void GdipDisposeImageAttributes(nint a) => Handles.Release(a);
    public static void GdipSetImageAttributesColorMatrix(nint a, int type, int on, float* matrix, float* gray, int flags) =>
        Changes(a).Matrix(type, on != 0 ? Floats(matrix, 25) : null, on != 0 && gray != null ? Floats(gray, 25) : null, flags);
    public static void GdipSetImageAttributesGamma(nint a, int type, int on, float to) => Changes(a).Gamma(type, on != 0 ? to : null);
    public static void GdipSetImageAttributesThreshold(nint a, int type, int on, float to) => Changes(a).Threshold(type, on != 0 ? to : null);
    public static void GdipSetImageAttributesNoOp(nint a, int type, int on) => Changes(a).Off(type, on != 0);
    public static void GdipSetImageAttributesColorKeys(nint a, int type, int on, uint low, uint high) => Changes(a).Keys(type, on != 0 ? (low, high) : null);
    public static void GdipSetImageAttributesOutputChannel(nint a, int type, int on, int channel) => Changes(a).Channel(type, on != 0 ? channel : -1);
    public static void GdipSetImageAttributesRemapTable(nint a, int type, int on, int count, uint* pairs) => Changes(a).Table(type, on != 0 ? [.. Enumerable.Range(0, count).Select(i => (pairs[2 * i], pairs[2 * i + 1]))] : null);
    public static void GdipSetImageAttributesWrapMode(nint a, int wrap, uint outside, int clamp) => (Changes(a).Wrap, Changes(a).Outside) = (wrap, outside);
    public static void GdipGetImageAttributesAdjustedPalette(nint a, uint* palette, int type)
    {
        var all = Changes(a).Apply(new ReadOnlySpan<uint>(palette + 2, (int)palette[1]).ToArray(), (ImageAdjust)type);
        Fill(palette + 2, all, all.Length);
    }

    // A picture that is drawn often.

    public static void GdipCreateCachedBitmap(nint image, nint g, nint* to) => Put(to, (GpBitmap)Bits(image).Clone());
    public static void GdipDeleteCachedBitmap(nint b) => Handles.Release(b);
}
