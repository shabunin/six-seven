using System.Runtime.CompilerServices;

namespace Portable.Imaging;

/// <summary>How the points of a picture lie in memory. The numbers are those of Windows, where every layout has an identifier that differs in its last byte only.</summary>
public enum PixelLayout
{
    Default = 0,
    Indexed1 = 1, Indexed2 = 2, Indexed4 = 3, Indexed8 = 4,
    BlackWhite = 5, Gray2 = 6, Gray4 = 7, Gray8 = 8,
    Bgr555 = 9, Bgr565 = 0xA, Gray16 = 0xB,
    Bgr24 = 0xC, Rgb24 = 0xD, Bgr32 = 0xE, Bgra32 = 0xF, Pbgra32 = 0x10,
    Gray32Float = 0x11, Bgr101010 = 0x14, Rgb48 = 0x15, Rgba64 = 0x16, Prgba64 = 0x17,
    Rgba128Float = 0x19, Prgba128Float = 0x1A, Rgb128Float = 0x1B, Cmyk32 = 0x1C,
}

public static unsafe class PixelLayouts
{
    private static readonly byte[] Family = new Guid(0x6fddc324, 0x4e03, 0x4bfe, 0xb1, 0x85, 0x3d, 0x77, 0x76, 0x8d, 0xc9, 0).ToByteArray();

    public static Guid Id(this PixelLayout layout)
    {
        var b = (byte[])Family.Clone();
        b[15] = (byte)layout;
        return new(b);
    }

    public static PixelLayout Of(in Guid id)
    {
        var b = id.ToByteArray();
        var last = b[15];
        b[15] = 0;
        return b.AsSpan().SequenceEqual(Family) && Enum.IsDefined((PixelLayout)last) ? (PixelLayout)last : PixelLayout.Default;
    }

    public static int Bits(this PixelLayout layout) => layout switch
    {
        PixelLayout.Indexed1 or PixelLayout.BlackWhite => 1,
        PixelLayout.Indexed2 or PixelLayout.Gray2 => 2,
        PixelLayout.Indexed4 or PixelLayout.Gray4 => 4,
        PixelLayout.Indexed8 or PixelLayout.Gray8 => 8,
        PixelLayout.Bgr555 or PixelLayout.Bgr565 or PixelLayout.Gray16 => 16,
        PixelLayout.Bgr24 or PixelLayout.Rgb24 => 24,
        PixelLayout.Rgb48 => 48,
        PixelLayout.Rgba64 or PixelLayout.Prgba64 => 64,
        PixelLayout.Rgba128Float or PixelLayout.Prgba128Float or PixelLayout.Rgb128Float => 128,
        _ => 32,
    };

    public static int Channels(this PixelLayout layout) => layout switch
    {
        <= PixelLayout.Gray8 or PixelLayout.Gray16 or PixelLayout.Gray32Float => 1,
        PixelLayout.Bgra32 or PixelLayout.Pbgra32 or PixelLayout.Rgba64 or PixelLayout.Prgba64 or PixelLayout.Rgba128Float or PixelLayout.Prgba128Float or PixelLayout.Cmyk32 => 4,
        _ => 3,
    };

    public static bool HasAlpha(this PixelLayout layout) => layout is PixelLayout.Bgra32 or PixelLayout.Pbgra32 or PixelLayout.Rgba64 or PixelLayout.Prgba64 or PixelLayout.Rgba128Float or PixelLayout.Prgba128Float;
    public static bool IsPremultiplied(this PixelLayout layout) => layout is PixelLayout.Pbgra32 or PixelLayout.Prgba64 or PixelLayout.Prgba128Float;
    public static bool IsIndexed(this PixelLayout layout) => layout is >= PixelLayout.Indexed1 and <= PixelLayout.Indexed8;

    public static int Stride(this PixelLayout layout, int width) => (int)(((long)width * layout.Bits() + 7) / 8);

    private static uint Pack(int b, int g, int r, int a) => (uint)(b | g << 8 | r << 16 | a << 24);
    private static int Clamp(float f) => (int)Math.Clamp(f * 255f + .5f, 0, 255);
    private static float ToGamma(float f) => f <= 0 ? 0 : f >= 1 ? 1 : f <= .0031308f ? f * 12.92f : 1.055f * MathF.Pow(f, 1 / 2.4f) - .055f;
    private static float ToLinear(float f) => f <= .04045f ? f / 12.92f : MathF.Pow((f + .055f) / 1.055f, 2.4f);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Times(int c, int a) { var t = c * a + 128; return t + (t >> 8) >> 8; }

    public static uint Premultiply(uint p)
    {
        var a = (int)(p >> 24);
        return a == 255 ? p : a == 0 ? 0 : Pack(Times((int)(p & 255), a), Times((int)(p >> 8 & 255), a), Times((int)(p >> 16 & 255), a), a);
    }
    public static uint Unmultiply(uint p)
    {
        var a = (int)(p >> 24);
        if (a is 0 or 255) return a == 0 ? 0 : p;
        int Part(int c) => Math.Min(255, (c * 255 + a / 2) / a);
        return Pack(Part((int)(p & 255)), Part((int)(p >> 8 & 255)), Part((int)(p >> 16 & 255)), a);
    }

    /// <summary>Reads a row as blue, green, red and alpha of eight bits each, not multiplied with the alpha.</summary>
    public static void Read(this PixelLayout layout, byte* from, uint* to, int count, uint[]? palette)
    {
        switch (layout)
        {
            case PixelLayout.Indexed1 or PixelLayout.Indexed2 or PixelLayout.Indexed4 or PixelLayout.Indexed8:
            {
                var bits = layout.Bits();
                for (var i = 0; i < count; i++)
                {
                    var n = from[i * bits / 8] >> 8 - bits - i * bits % 8 & (1 << bits) - 1;
                    to[i] = palette != null && n < palette.Length ? palette[n] : 0xFF000000;
                }
                break;
            }
            case PixelLayout.BlackWhite or PixelLayout.Gray2 or PixelLayout.Gray4 or PixelLayout.Gray8:
            {
                var bits = layout.Bits();
                for (var i = 0; i < count; i++)
                {
                    var v = (from[i * bits / 8] >> 8 - bits - i * bits % 8 & (1 << bits) - 1) * 255 / ((1 << bits) - 1);
                    to[i] = Pack(v, v, v, 255);
                }
                break;
            }
            case PixelLayout.Gray16:
                for (var i = 0; i < count; i++) { var v = ((ushort*)from)[i] >> 8; to[i] = Pack(v, v, v, 255); }
                break;
            case PixelLayout.Gray32Float:
                for (var i = 0; i < count; i++) { var v = Clamp(ToGamma(((float*)from)[i])); to[i] = Pack(v, v, v, 255); }
                break;
            case PixelLayout.Bgr555:
                for (var i = 0; i < count; i++) { var v = ((ushort*)from)[i]; to[i] = Pack((v & 31) * 255 / 31, (v >> 5 & 31) * 255 / 31, (v >> 10 & 31) * 255 / 31, 255); }
                break;
            case PixelLayout.Bgr565:
                for (var i = 0; i < count; i++) { var v = ((ushort*)from)[i]; to[i] = Pack((v & 31) * 255 / 31, (v >> 5 & 63) * 255 / 63, (v >> 11) * 255 / 31, 255); }
                break;
            case PixelLayout.Bgr24:
                for (var i = 0; i < count; i++, from += 3) to[i] = Pack(from[0], from[1], from[2], 255);
                break;
            case PixelLayout.Rgb24:
                for (var i = 0; i < count; i++, from += 3) to[i] = Pack(from[2], from[1], from[0], 255);
                break;
            case PixelLayout.Bgr32:
                for (var i = 0; i < count; i++) to[i] = ((uint*)from)[i] | 0xFF000000;
                break;
            case PixelLayout.Pbgra32:
                for (var i = 0; i < count; i++) to[i] = Unmultiply(((uint*)from)[i]);
                break;
            case PixelLayout.Bgr101010:
                for (var i = 0; i < count; i++) { var v = ((uint*)from)[i]; to[i] = Pack((int)(v >> 2 & 255), (int)(v >> 12 & 255), (int)(v >> 22 & 255), 255); }
                break;
            case PixelLayout.Rgb48:
                for (var i = 0; i < count; i++) { var v = (ushort*)from + 3 * i; to[i] = Pack(v[2] >> 8, v[1] >> 8, v[0] >> 8, 255); }
                break;
            case PixelLayout.Rgba64 or PixelLayout.Prgba64:
                for (var i = 0; i < count; i++)
                {
                    var v = (ushort*)from + 4 * i;
                    to[i] = Pack(v[2] >> 8, v[1] >> 8, v[0] >> 8, v[3] >> 8);
                    if (layout == PixelLayout.Prgba64) to[i] = Unmultiply(to[i]);
                }
                break;
            case PixelLayout.Rgba128Float or PixelLayout.Prgba128Float or PixelLayout.Rgb128Float:
                for (var i = 0; i < count; i++)
                {
                    var v = (float*)from + 4 * i;
                    var a = layout == PixelLayout.Rgb128Float ? 1 : v[3];
                    var by = layout == PixelLayout.Prgba128Float && a > 0 ? 1 / a : 1;
                    to[i] = Pack(Clamp(ToGamma(v[2] * by)), Clamp(ToGamma(v[1] * by)), Clamp(ToGamma(v[0] * by)), Clamp(a));
                }
                break;
            case PixelLayout.Cmyk32:
                for (var i = 0; i < count; i++, from += 4) { var k = 255 - from[3]; to[i] = Pack((255 - from[2]) * k / 255, (255 - from[1]) * k / 255, (255 - from[0]) * k / 255, 255); }
                break;
            default:
                Unsafe.CopyBlockUnaligned(to, from, (uint)count * 4);
                break;
        }
    }

    /// <summary>The other way round. A colour of a palette becomes the number of the one nearest to it.</summary>
    public static void Write(this PixelLayout layout, uint* from, byte* to, int count, uint[]? palette)
    {
        static int Gray(uint p) => (int)((p & 255) * 11 + (p >> 8 & 255) * 59 + (p >> 16 & 255) * 30 + 50) / 100;
        switch (layout)
        {
            case PixelLayout.Indexed1 or PixelLayout.Indexed2 or PixelLayout.Indexed4 or PixelLayout.Indexed8 or PixelLayout.BlackWhite or PixelLayout.Gray2 or PixelLayout.Gray4 or PixelLayout.Gray8:
            {
                var bits = layout.Bits();
                var most = (1 << bits) - 1;
                new Span<byte>(to, layout.Stride(count)).Clear();
                var (last, lastAt) = (0u, -1);
                for (var i = 0; i < count; i++)
                {
                    int v;
                    if (layout.IsIndexed())
                    {
                        if (lastAt < 0 || from[i] != last) (last, lastAt) = (from[i], Nearest(from[i], palette, most + 1));
                        v = lastAt;
                    }
                    else v = (Gray(from[i]) * most + 127) / 255;
                    to[i * bits / 8] |= (byte)(v << 8 - bits - i * bits % 8);
                }
                break;
            }
            case PixelLayout.Gray16:
                for (var i = 0; i < count; i++) ((ushort*)to)[i] = (ushort)(Gray(from[i]) * 257);
                break;
            case PixelLayout.Gray32Float:
                for (var i = 0; i < count; i++) ((float*)to)[i] = ToLinear(Gray(from[i]) / 255f);
                break;
            case PixelLayout.Bgr555:
                for (var i = 0; i < count; i++) ((ushort*)to)[i] = (ushort)((from[i] & 255) >> 3 | (from[i] >> 11 & 31) << 5 | (from[i] >> 19 & 31) << 10);
                break;
            case PixelLayout.Bgr565:
                for (var i = 0; i < count; i++) ((ushort*)to)[i] = (ushort)((from[i] & 255) >> 3 | (from[i] >> 10 & 63) << 5 | (from[i] >> 19 & 31) << 11);
                break;
            case PixelLayout.Bgr24:
                for (var i = 0; i < count; i++, to += 3) (to[0], to[1], to[2]) = ((byte)from[i], (byte)(from[i] >> 8), (byte)(from[i] >> 16));
                break;
            case PixelLayout.Rgb24:
                for (var i = 0; i < count; i++, to += 3) (to[2], to[1], to[0]) = ((byte)from[i], (byte)(from[i] >> 8), (byte)(from[i] >> 16));
                break;
            case PixelLayout.Bgr32:
                for (var i = 0; i < count; i++) ((uint*)to)[i] = from[i] | 0xFF000000;
                break;
            case PixelLayout.Pbgra32:
                for (var i = 0; i < count; i++) ((uint*)to)[i] = Premultiply(from[i]);
                break;
            case PixelLayout.Bgr101010:
                for (var i = 0; i < count; i++) { var p = from[i]; ((uint*)to)[i] = (p & 255) * 1023 / 255 | (p >> 8 & 255) * 1023 / 255 << 10 | (p >> 16 & 255) * 1023 / 255 << 20; }
                break;
            case PixelLayout.Rgb48:
                for (var i = 0; i < count; i++) { var v = (ushort*)to + 3 * i; var p = from[i]; (v[2], v[1], v[0]) = ((ushort)((p & 255) * 257), (ushort)((p >> 8 & 255) * 257), (ushort)((p >> 16 & 255) * 257)); }
                break;
            case PixelLayout.Rgba64 or PixelLayout.Prgba64:
                for (var i = 0; i < count; i++)
                {
                    var v = (ushort*)to + 4 * i;
                    var p = layout == PixelLayout.Prgba64 ? Premultiply(from[i]) : from[i];
                    (v[2], v[1], v[0], v[3]) = ((ushort)((p & 255) * 257), (ushort)((p >> 8 & 255) * 257), (ushort)((p >> 16 & 255) * 257), (ushort)((p >> 24) * 257));
                }
                break;
            case PixelLayout.Rgba128Float or PixelLayout.Prgba128Float or PixelLayout.Rgb128Float:
                for (var i = 0; i < count; i++)
                {
                    var v = (float*)to + 4 * i;
                    var p = from[i];
                    var a = (p >> 24) / 255f;
                    var by = layout == PixelLayout.Prgba128Float ? a : 1;
                    (v[2], v[1], v[0], v[3]) = (ToLinear((p & 255) / 255f) * by, ToLinear((p >> 8 & 255) / 255f) * by, ToLinear((p >> 16 & 255) / 255f) * by, layout == PixelLayout.Rgb128Float ? 1 : a);
                }
                break;
            case PixelLayout.Cmyk32:
                for (var i = 0; i < count; i++, to += 4)
                {
                    var p = from[i];
                    int b = (int)(p & 255), g = (int)(p >> 8 & 255), r = (int)(p >> 16 & 255), most = Math.Max(r, Math.Max(g, b));
                    byte Part(int c) => (byte)(most == 0 ? 0 : 255 - c * 255 / most);
                    (to[0], to[1], to[2], to[3]) = (Part(r), Part(g), Part(b), (byte)(255 - most));
                }
                break;
            default:
                Unsafe.CopyBlockUnaligned(to, from, (uint)count * 4);
                break;
        }
    }

    private static int Nearest(uint p, uint[]? palette, int most)
    {
        if (palette == null) return 0;
        var (best, at) = (int.MaxValue, 0);
        for (var i = 0; i < palette.Length && i < most; i++)
        {
            var q = palette[i];
            if (q == p) return i;
            int Off(int shift) => (int)(p >> shift & 255) - (int)(q >> shift & 255);
            var d = Off(0) * Off(0) + Off(8) * Off(8) + Off(16) * Off(16) + 3 * Off(24) * Off(24);
            if (d < best) (best, at) = (d, i);
        }
        return at;
    }
}
