using System.IO;

namespace SixSeven.Host.Help;

/// <summary>Unpacks LZX, as Microsoft describes it: a window of what was written last, and codes of different lengths for letters and repetitions.</summary>
internal ref struct Lzx
{
    /// <summary>After so much there is a new word of the input, whatever was in the one before.</summary>
    public const int Frame = 0x8000;
    private const int Lengths = 249;

    private readonly ReadOnlySpan<byte> _in;
    private readonly byte[] _out;
    private int _at, _to;
    private uint _bits;
    private int _count;

    private Lzx(ReadOnlySpan<byte> input, int size)
    {
        _in = input;
        _out = new byte[size];
    }

    /// <param name="input">From a place where the packer began anew.</param>
    /// <param name="size">How much it is when it is unpacked.</param>
    /// <param name="window">How far back a repetition can reach, as a power of two.</param>
    public static byte[] Unpack(ReadOnlySpan<byte> input, int size, int window) { var l = new Lzx(input, size); l.Run(window); return l._out; }

    private static InvalidDataException Wrong() => new("The help file is damaged.");

    // ------------------------------------------------------------ bits, the first is the highest one of a word of 16

    private void Fill(int n)
    {
        while (_count < n)
        {
            // The last codes may ask for more than there is.
            uint word = _at + 1 < _in.Length ? (uint)(_in[_at] | _in[_at + 1] << 8) : 0;
            if (_at > _in.Length + 4) throw Wrong();
            _at += 2;
            _bits |= word << (16 - _count);
            _count += 16;
        }
    }
    private int Read(int n)
    {
        if (n == 0) return 0;
        if (n > 16) { var high = Read(n - 16); return high << 16 | Read(16); }
        Fill(n);
        var value = (int)(_bits >> (32 - n));
        Skip(n);
        return value;
    }
    private void Skip(int n) { _bits <<= n; _count -= n; }
    /// <summary>Goes to the next word. One that was only looked at is read again.</summary>
    private void Align() { _at -= _count / 16 * 2; (_bits, _count) = (0, 0); }

    private int Read(Codes codes)
    {
        Fill(16);
        var (symbol, length) = codes.Find((int)(_bits >> 16));
        if (length == 0) throw Wrong();
        Skip(length);
        return symbol;
    }

    /// <summary>The shortest codes are the smallest, and among those of one length the order is the one of the symbols.</summary>
    private sealed class Codes
    {
        private const int Quick = 10;
        private readonly (short Symbol, byte Length)[] _quick = new (short, byte)[1 << Quick];
        private readonly int[] _first = new int[18], _index = new int[18];
        private readonly short[] _symbols;

        public Codes(ReadOnlySpan<byte> lengths)
        {
            Span<int> counts = stackalloc int[18];
            foreach (var l in lengths) counts[l]++;
            counts[0] = 0;
            var (code, at) = (0, 0);
            for (var l = 1; l <= 16; l++)
            {
                (_first[l], _index[l]) = (code, at);
                code = code + counts[l] << 1;
                at += counts[l];
            }
            _first[17] = int.MaxValue;
            _symbols = new short[at];
            Span<int> next = stackalloc int[18];
            _index.CopyTo(next);
            for (var s = 0; s < lengths.Length; s++)
            {
                int l = lengths[s];
                if (l == 0) continue;
                var n = next[l]++;
                _symbols[n] = (short)s;
                if (l > Quick) continue;
                var from = _first[l] + n - _index[l] << (Quick - l);
                for (var i = 0; i < 1 << (Quick - l) && from + i < _quick.Length; i++) _quick[from + i] = ((short)s, (byte)l);
            }
        }

        public (int Symbol, int Length) Find(int word)
        {
            var (symbol, length) = _quick[word >> (16 - Quick)];
            if (length > 0) return (symbol, length);
            for (var l = Quick + 1; l <= 16; l++)
            {
                var n = (word >> (16 - l)) - _first[l];
                var count = (l < 16 ? _index[l + 1] : _symbols.Length) - _index[l];
                if (n >= 0 && n < count) return (_symbols[_index[l] + n], l);
            }
            return default;
        }
    }

    /// <summary>The lengths of codes are told as how they differ from those before, with codes of their own.</summary>
    private void Read(scoped Span<byte> lengths)
    {
        Span<byte> own = stackalloc byte[20];
        for (var i = 0; i < 20; i++) own[i] = (byte)Read(4);
        var codes = new Codes(own);
        for (var i = 0; i < lengths.Length;)
        {
            var code = Read(codes);
            if (code is 17 or 18)
            {
                for (var n = code == 17 ? Read(4) + 4 : Read(5) + 20; n > 0 && i < lengths.Length; n--) lengths[i++] = 0;
                continue;
            }
            var times = 1;
            if (code == 19) { times = Read(1) + 4; code = Read(codes); }
            if (code > 16) throw Wrong();
            var length = (byte)((lengths[i] - code + 17) % 17);
            for (; times > 0 && i < lengths.Length; times--) lengths[i++] = length;
        }
    }

    // ------------------------------------------------------------ blocks

    private void Run(int window)
    {
        var slots = window switch { 15 => 30, 16 => 32, 17 => 34, 18 => 36, 19 => 38, 20 => 42, 21 => 50, _ => throw Wrong() };
        Span<byte> main = stackalloc byte[256 + 8 * slots], long_ = stackalloc byte[Lengths], aligned = stackalloc byte[8];
        main.Clear();
        long_.Clear();
        Codes? mains = null, longs = null, aligneds = null;
        var (r0, r1, r2) = (1, 1, 1);
        // Whether calls in programs were changed so that they pack better.
        var calls = Read(1) == 1 ? Read(32) : 0;
        var (type, left) = (0, 0);
        while (_to < _out.Length)
        {
            if (_to > 0) Align();
            var end = Math.Min(_out.Length, _to + Frame - _to % Frame);
            while (_to < end)
            {
                if (left == 0)
                {
                    type = Read(3);
                    left = Read(24);
                    if (left == 0) throw Wrong();
                    if (type == 2) { for (var i = 0; i < 8; i++) aligned[i] = (byte)Read(3); aligneds = new(aligned); }
                    if (type is 1 or 2)
                    {
                        Read(main[..256]);
                        Read(main[256..]);
                        mains = new(main);
                        Read(long_);
                        longs = new(long_);
                    }
                    else if (type == 3)
                    {
                        // As it is, from the next word on. If the bits end with a word, one more goes by.
                        if (_count % 16 == 0) Read(16);
                        Align();
                        (r0, r1, r2) = (Number(), Number(), Number());
                    }
                    else throw Wrong();
                }
                var stop = Math.Min(end, _to + left);
                var start = _to;
                if (type == 3)
                {
                    var n = stop - _to;
                    if (_at + n > _in.Length) throw Wrong();
                    _in.Slice(_at, n).CopyTo(_out.AsSpan(_to));
                    _at += n;
                    _to = stop;
                    left -= n;
                    if (left == 0 && (_at & 1) == 1) _at++;
                    continue;
                }
                while (_to < stop)
                {
                    var symbol = Read(mains!);
                    if (symbol < 256) { _out[_to++] = (byte)symbol; continue; }
                    symbol -= 256;
                    var length = (symbol & 7) + 2;
                    if (length == 9) length += Read(longs!);
                    var slot = symbol >> 3;
                    int back;
                    if (slot == 0) back = r0;
                    else if (slot == 1) (back, r1, r0) = (r1, r0, r1);
                    else if (slot == 2) (back, r2, r0) = (r2, r0, r2);
                    else
                    {
                        var extra = Extra(slot);
                        back = Base(slot) - 2;
                        if (type == 1 || extra < 3) back += Read(extra);
                        else back += (Read(extra - 3) << 3) + Read(aligneds!);
                        (r2, r1, r0) = (r1, r0, back);
                    }
                    if (back <= 0 || back > _to) throw Wrong();
                    // The packer fills the last part up to its full size.
                    length = Math.Min(length, _out.Length - _to);
                    for (; length > 0; length--, _to++) _out[_to] = _out[_to - back];
                }
                left -= _to - start;
                if (left < 0) throw Wrong();
            }
            if (calls != 0) Restore((_to - 1) / Frame * Frame, _to, calls);
        }
    }

    private int Number()
    {
        if (_at + 4 > _in.Length) throw Wrong();
        _at += 4;
        return BitConverter.ToInt32(_in[(_at - 4).._at]);
    }

    private static int Extra(int slot) => slot < 4 ? 0 : Math.Min(slot / 2 - 1, 17);
    private static int Base(int slot) { var b = 0; for (var i = 0; i < slot; i++) b += 1 << Extra(i); return b; }

    /// <summary>Calls were written with the place they lead to and not with the distance.</summary>
    private readonly void Restore(int from, int to, int size)
    {
        if (to - from <= 10) return;
        for (var i = from; i < to - 10; i++)
        {
            if (_out[i] != 0xE8) continue;
            var place = BitConverter.ToInt32(_out, i + 1);
            if (place >= -i && place < size) BitConverter.TryWriteBytes(_out.AsSpan(i + 1), place >= 0 ? place - i : place + size);
            i += 4;
        }
    }
}
