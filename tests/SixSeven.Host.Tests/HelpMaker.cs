using System.Buffers.Binary;
using System.Text;

namespace SixSeven.Host.Tests;

/// <summary>Makes help files, for there is none that belongs to nobody. Packs badly, but uses everything that LZX has.</summary>
internal static class HelpMaker
{
    private const int Frame = 0x8000, Window = 16, Slots = 32;

    // ------------------------------------------------------------ LZX

    private sealed class Bits
    {
        private readonly List<byte> _all = [];
        private uint _word;
        private int _count;
        public int Length => _all.Count;
        public int Count => _count;
        public byte[] All => [.. _all];
        public void Write(int value, int n)
        {
            for (var i = n - 1; i >= 0; i--)
            {
                _word = _word << 1 | (uint)(value >> i & 1);
                if (++_count < 16) continue;
                _all.Add((byte)_word);
                _all.Add((byte)(_word >> 8));
                (_word, _count) = (0, 0);
            }
        }
        public void Align() { if (_count > 0) Write(0, 16 - _count); }
        public void Raw(ReadOnlySpan<byte> bytes) => _all.AddRange(bytes);
    }

    /// <summary>The codes to lengths, the shortest first.</summary>
    private static int[] Codes(byte[] lengths)
    {
        var codes = new int[lengths.Length];
        var code = 0;
        for (var l = 1; l <= 16; l++, code <<= 1) for (var s = 0; s < lengths.Length; s++) if (lengths[s] == l) codes[s] = code++;
        return codes;
    }

    private static int Extra(int slot) => slot < 4 ? 0 : slot / 2 - 1;
    private static int Base(int slot) => Enumerable.Range(0, slot).Sum(s => 1 << Extra(s));

    /// <summary>Tells the lengths by how they differ from those before, with runs where there are some.</summary>
    private static void Lengths(Bits bits, ReadOnlySpan<byte> before, ReadOnlySpan<byte> now)
    {
        byte[] own = [.. Enumerable.Range(0, 20).Select(i => (byte)(i < 12 ? 4 : 5))];
        var codes = Codes(own);
        foreach (var l in own) bits.Write(l, 4);
        for (var i = 0; i < now.Length;)
        {
            var same = 1;
            while (i + same < now.Length && now[i + same] == now[i] && same < 51) same++;
            if (now[i] == 0 && same >= 20) { bits.Write(codes[18], own[18]); bits.Write(same - 20, 5); i += same; continue; }
            if (now[i] == 0 && same >= 4) { same = Math.Min(same, 19); bits.Write(codes[17], own[17]); bits.Write(same - 4, 4); i += same; continue; }
            var differs = (before[i] - now[i] + 17) % 17;
            if (same >= 4) { same = Math.Min(same, 5); bits.Write(codes[19], own[19]); bits.Write(same - 4, 1); }
            else same = 1;
            bits.Write(codes[differs], own[differs]);
            i += same;
        }
    }

    /// <summary>One piece that can be read alone.</summary>
    private static byte[] Pack(ReadOnlySpan<byte> data, Random random, List<long> frames, long start)
    {
        var bits = new Bits();
        bits.Write(0, 1);
        byte[] main = new byte[256 + 8 * Slots], longs = new byte[249];
        int[] mains = [], longer = [];
        var (r0, r1, r2) = (1, 1, 1);
        var last = new Dictionary<int, int>();
        var (type, left) = (0, 0);
        Span<byte> r = stackalloc byte[12];
        frames.Add(start);
        for (var at = 0; at < data.Length;)
        {
            if (at > 0 && at % Frame == 0 && (frames.Count == 0 || at / Frame >= 1) && bits.Count >= 0) { bits.Align(); frames.Add(start + bits.Length); }
            var end = Math.Min(data.Length, at + Frame);
            while (at < end)
            {
                if (left == 0)
                {
                    type = random.Next(1, 4);
                    left = Math.Min(data.Length - at, random.Next(1, 50_000));
                    bits.Write(type, 3);
                    bits.Write(left, 24);
                    if (type == 2) for (var i = 0; i < 8; i++) bits.Write(3, 3);
                    if (type < 3)
                    {
                        // All of one length, or some shorter and others longer, or the letters above 127 not at all when there are none.
                        var isText = !data.Slice(at, left).ContainsAnyInRange((byte)128, (byte)255);
                        var next = new byte[main.Length];
                        for (var i = 0; i < next.Length; i++) next[i] = (byte)(i is >= 128 and < 256 && isText ? 0 : random.Next(2) == 0 || i % 2 == 0 ? 10 : 11);
                        Lengths(bits, main.AsSpan(0, 256), next.AsSpan(0, 256));
                        Lengths(bits, main.AsSpan(256), next.AsSpan(256));
                        main = next;
                        byte[] lengths = [.. Enumerable.Range(0, 249).Select(i => (byte)(i < 7 ? 7 : 8))];
                        Lengths(bits, longs, lengths);
                        longs = lengths;
                        (mains, longer) = (Codes(main), Codes(longs));
                    }
                    else
                    {
                        if (bits.Count == 0) bits.Write(0, 16);
                        bits.Align();
                        BinaryPrimitives.WriteInt32LittleEndian(r, r0);
                        BinaryPrimitives.WriteInt32LittleEndian(r[4..], r1);
                        BinaryPrimitives.WriteInt32LittleEndian(r[8..], r2);
                        bits.Raw(r);
                    }
                }
                var stop = Math.Min(end, at + left);
                if (type == 3)
                {
                    bits.Raw(data[at..stop]);
                    left -= stop - at;
                    var isOdd = left == 0 && (bits.Length & 1) == 1;
                    if (isOdd) bits.Raw([0]);
                    at = stop;
                    continue;
                }
                while (at < stop)
                {
                    var (length, back) = (0, 0);
                    if (at + 3 <= stop)
                    {
                        var key = data[at] << 16 | data[at + 1] << 8 | data[at + 2];
                        if (last.TryGetValue(key, out var seen) && at - seen < (1 << Window) - 3)
                        {
                            back = at - seen;
                            while (length < 257 && at + length < stop && data[seen + length] == data[at + length]) length++;
                        }
                        last[key] = at;
                    }
                    if (length < 3) { bits.Write(mains[data[at]], main[data[at]]); at++; left--; continue; }
                    int slot, rest = 0;
                    if (back == r0) slot = 0;
                    else if (back == r1) (slot, r0, r1) = (1, r1, r0);
                    else if (back == r2) (slot, r0, r2) = (2, r2, r0);
                    else
                    {
                        slot = 3;
                        while (slot + 1 < Slots && Base(slot + 1) <= back + 2) slot++;
                        rest = back + 2 - Base(slot);
                        (r2, r1, r0) = (r1, r0, back);
                    }
                    var symbol = 256 + (slot << 3) + Math.Min(length - 2, 7);
                    bits.Write(mains[symbol], main[symbol]);
                    if (length - 2 >= 7) bits.Write(longer[length - 9], longs[length - 9]);
                    var extra = Extra(slot);
                    if (type == 1 || extra < 3) bits.Write(rest, extra);
                    else { bits.Write(rest >> 3, extra - 3); bits.Write(rest & 7, 3); }
                    at += length;
                    left -= length;
                }
            }
        }
        bits.Align();
        return bits.All;
    }

    // ------------------------------------------------------------ the file

    private static byte[] Number(long n)
    {
        var all = new List<byte> { (byte)(n & 0x7F) };
        while ((n >>= 7) > 0) all.Insert(0, (byte)(n & 0x7F | 0x80));
        return [.. all];
    }

    private static byte[] Words(params long[] words) => [.. words.SelectMany(w => BitConverter.GetBytes((int)w))];

    /// <param name="language">The number that Windows has for it.</param>
    public static byte[] Make(IReadOnlyDictionary<string, byte[]> files, string title, string home, string contents, int language, int seed = 1)
    {
        var random = new Random(seed);
        byte[] Said(int code, byte[] what) => [.. BitConverter.GetBytes((short)code), .. BitConverter.GetBytes((short)what.Length), .. what];
        var letters = CodePagesEncodingProvider.Instance.GetEncoding(language == 0x419 ? 1251 : 1252)!;
        byte[] system = [.. Words(3), .. Said(10, Words(0)), .. Said(4, [.. Words(language), .. new byte[32]]), .. Said(2, letters.GetBytes(home + "\0")), .. Said(3, letters.GetBytes(title + "\0")), .. Said(0, letters.GetBytes(contents + "\0"))];

        // The packed part: everything one after the other, in pieces of two frames.
        var (packed, places) = (new MemoryStream(), new List<(string Name, int Section, long At, long Length)>());
        foreach (var (name, content) in files) { places.Add(("/" + name, 1, packed.Length, content.Length)); packed.Write(content); }
        var all = packed.ToArray();
        var (content1, frames) = (new MemoryStream(), new List<long>());
        for (var at = 0; at < all.Length; at += 2 * Frame) content1.Write(Pack(all.AsSpan(at, Math.Min(2 * Frame, all.Length - at)), random, frames, content1.Length));

        const string space = "::DataSpace/Storage/MSCompressed/";
        var plain = new MemoryStream();
        void Add(string name, byte[] content) { places.Add((name, 0, plain.Length, content.Length)); plain.Write(content); }
        Add("/#SYSTEM", system);
        Add(space + "ControlData", [.. Words(6), .. "LZXC"u8, .. Words(2, 2, (1 << Window) / Frame, 1, 0)]);
        Add(space + "Transform/{7FC28940-9D31-11D0-9B27-00A0C91E9C7C}/InstanceData/ResetTable",
            [.. Words(2, frames.Count, 8, 0x28), .. BitConverter.GetBytes((long)all.Length), .. BitConverter.GetBytes(content1.Length), .. BitConverter.GetBytes((long)Frame), .. frames.SelectMany(BitConverter.GetBytes)]);
        Add(space + "Content", content1.ToArray());

        // The names in order, in as many parts as they need.
        const int size = 0x1000;
        var chunks = new List<List<byte>> { new() };
        foreach (var (name, section, at, length) in places.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var utf = Encoding.UTF8.GetBytes(name);
            byte[] entry = [.. Number(utf.Length), .. utf, .. Number(section), .. Number(at), .. Number(length)];
            if (chunks[^1].Count + entry.Length > size - 0x20) chunks.Add([]);
            chunks[^1].AddRange(entry);
        }
        var directory = new MemoryStream();
        directory.Write([.. "ITSP"u8, .. Words(1, 0x54, 10, size, 2, 1, -1, 0, chunks.Count - 1, -1, chunks.Count, language), .. new byte[16], .. Words(0x54, -1, -1, -1)]);
        for (var i = 0; i < chunks.Count; i++)
        {
            byte[] chunk = [.. "PMGL"u8, .. Words(size - 0x14 - chunks[i].Count, 0, i - 1, i + 1 < chunks.Count ? i + 1 : -1), .. chunks[i]];
            Array.Resize(ref chunk, size);
            directory.Write(chunk);
        }
        long first = 0x60, second = first + 0x18, third = second + directory.Length;
        return [.. "ITSF"u8, .. Words(3, 0x60, 1, 0, language), .. new byte[32], .. new[] { first, 0x18, second, directory.Length, third }.SelectMany(BitConverter.GetBytes),
            .. Words(0x1FE, 0), .. BitConverter.GetBytes(third + plain.Length), .. Words(0, 0), .. directory.ToArray(), .. plain.ToArray()];
    }
}
