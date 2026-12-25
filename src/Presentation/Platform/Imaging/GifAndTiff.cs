using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Portable.Imaging;

internal static unsafe class Gif
{
    public static void Write(IReadOnlyList<Picture> frames, Stream to)
    {
        using var w = new BinaryWriter(to, Encoding.Latin1, true);
        w.Write("GIF89a"u8);
        w.Write((ushort)frames.Max(f => f.Width)); w.Write((ushort)frames.Max(f => f.Height)); w.Write((byte)0x70); w.Write((ushort)0);
        if (frames.Count > 1) { w.Write([0x21, 0xFF, 11]); w.Write("NETSCAPE2.0"u8); w.Write([3, 1, 0, 0, 0]); }
        foreach (var f in frames)
        {
            var alpha = f.Layout.HasAlpha() || f.Palette?.HasAlpha == true;
            var palette = f.Palette is { Colors.Length: <= 256 } own ? own : Palette.From(f, 256, alpha);
            var clear = Array.FindIndex(palette.Colors, c => c >> 24 < 128);
            w.Write([0x21, 0xF9, 4, (byte)(clear >= 0 ? 9 : 8), (byte)(frames.Count > 1 ? 10 : 0), 0, (byte)Math.Max(clear, 0), 0]);
            w.Write([0x2C, 0, 0, 0, 0]); w.Write((ushort)f.Width); w.Write((ushort)f.Height); w.Write((byte)0x87);
            for (var i = 0; i < 256; i++) { var c = i < palette.Colors.Length ? palette.Colors[i] : 0; w.Write([(byte)(c >> 16), (byte)(c >> 8), (byte)c]); }
            var points = new byte[f.Width * f.Height];
            fixed (byte* p = points) new Converted(f, PixelLayout.Indexed8, palette).Copy(new(0, 0, f.Width, f.Height), f.Width, p);
            Squeeze(points, w);
        }
        w.Write((byte)0x3B);
    }

    private static void Squeeze(byte[] points, BinaryWriter w)
    {
        w.Write((byte)8);
        var block = new List<byte>(255);
        var (bits, have, size) = (0, 0, 9);
        var table = new Dictionary<int, int>();
        var next = 258;
        void Put(int code)
        {
            bits |= code << have;
            for (have += size; have >= 8; have -= 8, bits >>= 8) Byte((byte)bits);
        }
        void Byte(byte b)
        {
            block.Add(b);
            if (block.Count == 255) Flush();
        }
        void Flush()
        {
            if (block.Count == 0) return;
            w.Write((byte)block.Count);
            w.Write(block.ToArray());
            block.Clear();
        }
        Put(256);
        var now = points.Length > 0 ? points[0] : 0;
        for (var i = 1; i < points.Length; i++)
        {
            var key = now << 8 | points[i];
            if (table.TryGetValue(key, out var code)) { now = code; continue; }
            Put(now);
            if (next < 4096)
            {
                if (next == 1 << size && size < 12) size++;
                table[key] = next++;
            }
            else
            {
                Put(256);
                table.Clear();
                (next, size) = (258, 9);
            }
            now = points[i];
        }
        Put(now);
        Put(257);
        if (have > 0) Byte((byte)bits);
        Flush();
        w.Write((byte)0);
    }
}

/// <summary>The plain sorts of TIFF: rows as they are, packed, or squeezed with LZW or Deflate.</summary>
internal static unsafe class Tiff
{
    public static IEnumerable<Frame> Read(byte[] f)
    {
        var small = f[0] == 'I';
        uint U16(long at) => at + 2 > f.Length ? 0u : small ? BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan((int)at)) : BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan((int)at));
        uint U32(long at) => at + 4 > f.Length ? 0u : small ? BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan((int)at)) : BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan((int)at));
        var seen = new HashSet<uint>();
        var found = new List<Frame>();
        for (var dir = U32(4); dir != 0 && dir + 2 <= f.Length && seen.Add(dir);)
        {
            var tags = new Dictionary<uint, uint[]>();
            var count = U16(dir);
            for (var i = 0; i < count; i++)
            {
                var at = dir + 2 + 12 * i;
                var (tag, type, n) = (U16(at), U16(at + 2), U32(at + 4));
                var size = type switch { 3 => 2, 4 => 4, 5 => 8, _ => 1 };
                var from = size * (long)n <= 4 ? at + 8 : U32(at + 8);
                if (n > 1 << 20 || from + size * (long)n > f.Length) continue;
                var v = new uint[type == 5 ? 2 * n : n];
                for (var k = 0; k < v.Length; k++) v[k] = type switch { 3 => U16(from + 2 * k), 4 or 5 => U32(from + 4 * k), _ => f[from + k] };
                tags[tag] = v;
            }
            dir = U32(dir + 2 + 12 * count);
            if (Picture(f, small, tags) is { } b) found.Add(new(b, FileKind.Tiff));
        }
        return found;
    }

    private static Bitmap? Picture(byte[] f, bool small, Dictionary<uint, uint[]> tags)
    {
        uint T(uint tag, uint or) => tags.TryGetValue(tag, out var v) && v.Length > 0 ? v[0] : or;
        var (w, h, bits, samples, photo, packing) = ((int)T(256, 0), (int)T(257, 0), (int)T(258, 1), (int)T(277, 1), T(262, 1), T(259, 1));
        if (w <= 0 || h <= 0 || (long)w * h > 1 << 28 || !tags.TryGetValue(273, out var strips) || !tags.TryGetValue(279, out var sizes) || T(284, 1) != 1) return null;
        var layout = (photo, samples, bits) switch
        {
            (2, 3, 8) => PixelLayout.Rgb24, (2, >= 4, 8) => PixelLayout.Bgra32, (2, 3, 16) => PixelLayout.Rgb48, (2, 4, 16) => PixelLayout.Rgba64,
            (0 or 1, 1, 1) => PixelLayout.BlackWhite, (0 or 1, 1, 4) => PixelLayout.Gray4, (0 or 1, 1, 8) => PixelLayout.Gray8, (0 or 1, 1, 16) => PixelLayout.Gray16,
            (3, 1, 1) => PixelLayout.Indexed1, (3, 1, 4) => PixelLayout.Indexed4, (3, 1, 8) => PixelLayout.Indexed8, (5, 4, 8) => PixelLayout.Cmyk32,
            _ => PixelLayout.Default,
        };
        if (layout == PixelLayout.Default) return null;
        var unit = T(296, 2) == 3 ? 2.54 : 1;
        double Dpi(uint tag) => tags.TryGetValue(tag, out var v) && v.Length > 1 && v[1] != 0 && v[0] != 0 ? (double)v[0] / v[1] * unit : 96;
        var b = new Bitmap(w, h, layout) { Resolution = (Dpi(282), Dpi(283)) };
        if (photo == 3 && tags.TryGetValue(320, out var map))
        {
            var n = map.Length / 3;
            b.Colors = new() { Colors = [.. Enumerable.Range(0, n).Select(i => 0xFF000000 | map[i] >> 8 << 16 | map[n + i] >> 8 << 8 | map[2 * n + i] >> 8)] };
        }
        var row = (w * bits * samples + 7) / 8;
        var perStrip = (int)Math.Min(T(278, (uint)h), (uint)h);
        for (var s = 0; s < strips.Length && s < sizes.Length; s++)
        {
            var lines = Math.Min(perStrip, h - s * perStrip);
            if (lines <= 0 || strips[s] + (long)sizes[s] > f.Length) break;
            var raw = Unpack(f.AsSpan((int)strips[s], (int)sizes[s]), packing, row * lines);
            for (var y = 0; y < lines; y++)
            {
                var line = raw.AsSpan(y * row, row);
                if (T(317, 1) == 2 && bits == 8)
                    for (var x = samples; x < row; x++) line[x] += line[x - samples];
                var to = new Span<byte>(b.Bits + (long)(s * perStrip + y) * b.Stride, b.Stride);
                if (layout == PixelLayout.Bgra32)
                    for (var x = 0; x < w; x++) (to[4 * x], to[4 * x + 1], to[4 * x + 2], to[4 * x + 3]) = (line[samples * x + 2], line[samples * x + 1], line[samples * x], line[samples * x + 3]);
                else
                {
                    line.CopyTo(to);
                    if (bits == 16 && !small) for (var x = 0; x + 1 < row; x += 2) (to[x], to[x + 1]) = (to[x + 1], to[x]);
                    if (photo == 0) for (var x = 0; x < row; x++) to[x] = (byte)~to[x];
                }
            }
        }
        return b;
    }

    private static byte[] Unpack(ReadOnlySpan<byte> from, uint packing, int size)
    {
        var to = new byte[size];
        var n = 0;
        switch (packing)
        {
            case 32773:
                for (var i = 0; i < from.Length && n < size;)
                {
                    var c = (sbyte)from[i++];
                    if (c >= 0) for (var k = 0; k <= c && i < from.Length && n < size; k++) to[n++] = from[i++];
                    else if (c != -128 && i < from.Length) { for (var k = 0; k <= -c && n < size; k++) to[n++] = from[i]; i++; }
                }
                break;
            case 8 or 32946:
                using (var z = new ZLibStream(new MemoryStream(from.ToArray()), CompressionMode.Decompress)) z.ReadAtLeast(to, size, false);
                break;
            case 5:
            {
                var table = new List<byte[]>(4096);
                void Reset() { table.Clear(); for (var i = 0; i < 258; i++) table.Add(i < 256 ? [(byte)i] : []); }
                Reset();
                var (at, bits, last) = (0, 9, (byte[]?)null);
                while (at + bits <= from.Length * 8 && n < size)
                {
                    var code = 0;
                    for (var i = 0; i < bits; i++, at++) code = code << 1 | from[at >> 3] >> 7 - (at & 7) & 1;
                    if (code == 257) break;
                    if (code == 256) { Reset(); (bits, last) = (9, null); continue; }
                    byte[] now;
                    if (code < table.Count) now = table[code];
                    else if (last != null) now = [.. last, last[0]];
                    else break;
                    if (last != null) table.Add([.. last, now[0]]);
                    now.AsSpan(0, Math.Min(now.Length, size - n)).CopyTo(to.AsSpan(n));
                    n += now.Length;
                    last = now;
                    bits = table.Count >= 2047 ? 12 : table.Count >= 1023 ? 11 : table.Count >= 511 ? 10 : 9;
                }
                break;
            }
            default:
                from[..Math.Min(size, from.Length)].CopyTo(to);
                break;
        }
        return to;
    }

    public static void Write(IReadOnlyList<Picture> frames, Stream to)
    {
        using var all = new MemoryStream();
        var w = new BinaryWriter(all);
        w.Write("II*\0"u8);
        var link = all.Position;
        w.Write(0);
        foreach (var p in frames)
        {
            var alpha = p.Layout.HasAlpha();
            var samples = alpha ? 4 : 3;
            var b = new byte[p.Width * p.Height * samples];
            var row = new uint[p.Width];
            fixed (uint* r = row)
                for (int y = 0, n = 0; y < p.Height; y++)
                {
                    p.Read(0, y, p.Width, r);
                    foreach (var c in row)
                    {
                        (b[n++], b[n++], b[n++]) = ((byte)(c >> 16), (byte)(c >> 8), (byte)c);
                        if (alpha) b[n++] = (byte)(c >> 24);
                    }
                }
            var data = (int)all.Position;
            using (var z = new ZLibStream(all, CompressionLevel.Optimal, true)) z.Write(b);
            var size = (int)all.Position - data;
            if (all.Position % 2 == 1) w.Write((byte)0);
            var extra = (int)all.Position;
            for (var i = 0; i < 4; i++) w.Write((ushort)8);
            w.Write((uint)Math.Round(p.DpiX * 1000)); w.Write(1000u); w.Write((uint)Math.Round(p.DpiY * 1000)); w.Write(1000u);
            var dir = (int)all.Position;
            all.Position = link; w.Write(dir); all.Position = dir;
            List<(int Tag, int Type, int Count, int Value)> tags =
            [
                (256, 4, 1, p.Width), (257, 4, 1, p.Height), (258, 3, samples, extra), (259, 3, 1, 8), (262, 3, 1, 2), (273, 4, 1, data), (277, 3, 1, samples),
                (278, 4, 1, p.Height), (279, 4, 1, size), (282, 5, 1, extra + 8), (283, 5, 1, extra + 16), (296, 3, 1, 2),
            ];
            if (alpha) tags.Add((338, 3, 1, 2));
            w.Write((ushort)tags.Count);
            foreach (var t in tags) { w.Write((ushort)t.Tag); w.Write((ushort)t.Type); w.Write(t.Count); w.Write(t.Value); }
            link = all.Position;
            w.Write(0);
        }
        all.WriteTo(to);
    }
}
