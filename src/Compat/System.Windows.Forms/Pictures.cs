using System.Buffers.Binary;
using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace System.Windows.Forms;

using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

/// <summary>Pictures of one size for those who show one beside each of their texts. One is found by its number or by its name.</summary>
public sealed class ImageList : Component
{
    private ImageListStreamer? _stream;
    public ImageList() => Images = new(this);
    public ImageList(IContainer container) : this() => container.Add(this);
    public ImageCollection Images { get; }
    public ColorDepth ColorDepth { get; set; } = ColorDepth.Depth8Bit;
    public Size ImageSize { get; set { if (value.Width is <= 0 or > 256 || value.Height is <= 0 or > 256) throw new ArgumentOutOfRangeException(nameof(value)); field = value; Again(); } } = new(16, 16);
    /// <summary>What has this color in a picture is not seen.</summary>
    public Color TransparentColor { get; set { field = value; Again(); } } = Color.Transparent;
    public object? Tag { get; set; }
    public ImageListStreamer? ImageStream
    {
        get => _stream;
        set
        {
            _stream = value;
            Images.Clear();
            if (value == null) return;
            ImageSize = value.Size;
            foreach (var p in value.Pictures) Images.Add(p);
        }
    }
    public event EventHandler? RecreateHandle;
    private void Again() { if (Images == null) return; Images.Again(); RecreateHandle?.Invoke(this, EventArgs.Empty); }
    public void Draw(Graphics g, Point pt, int index) => Draw(g, pt.X, pt.Y, index);
    public void Draw(Graphics g, int x, int y, int index) => Draw(g, x, y, ImageSize.Width, ImageSize.Height, index);
    public void Draw(Graphics g, int x, int y, int width, int height, int index) => g.DrawImage(Images.At(index).Ready, x, y, width, height);
    public override string ToString() => $"{GetType()} Images.Count: {Images.Count}, ImageSize: {ImageSize}";

    /// <summary>The picture with this name or, when there is no name, with this number.</summary>
    internal Picture? Find(int index, string key) => key != "" ? Images.Of(key) : index >= 0 && index < Images.Count ? Images.At(index) : null;

    /// <summary>One picture as it was given, and as it is shown.</summary>
    internal sealed class Picture(ImageList of, Image its)
    {
        private Bitmap? _ready;
        private Media.ImageSource? _source;
        public string Key = "";
        public Bitmap Ready => _ready ??= Prepare();
        public Media.ImageSource Source => _source ??= Looks.Of(Ready)!;
        public void Again() => (_ready, _source) = (null, null);
        private Bitmap Prepare()
        {
            var to = new Bitmap(of.ImageSize.Width, of.ImageSize.Height, PixelFormat.Format32bppArgb);
            using var from = new Bitmap(its);
            if (of.TransparentColor is { IsEmpty: false, A: > 0 } c) from.MakeTransparent(c);
            using var g = Graphics.FromImage(to);
            g.DrawImage(from, new Rectangle(default, to.Size), 0, 0, from.Width, from.Height, GraphicsUnit.Pixel);
            return to;
        }
    }

    public sealed class ImageCollection : IList
    {
        private readonly ImageList _of;
        private readonly List<Picture> _all = [];
        internal ImageCollection(ImageList of) => _of = of;
        internal Picture At(int index) => _all[index];
        internal Picture? Of(string? key) => IndexOfKey(key) is var i and >= 0 ? _all[i] : null;
        internal void Again() => _all.ForEach(p => p.Again());
        public int Count => _all.Count;
        public bool Empty => Count == 0;
        public bool IsReadOnly => false;
        public StringCollection Keys { get { var k = new StringCollection(); k.AddRange([.. _all.Select(p => p.Key)]); return k; } }
        public Image this[int index] { get => new Bitmap(At(index).Ready); set => _all[index] = new(_of, value) { Key = _all[index].Key }; }
        public Image? this[string key] => Of(key) is { } p ? new Bitmap(p.Ready) : null;
        public void Add(Image value) => _all.Add(new(_of, value));
        public void Add(Icon value) => Add(value.ToBitmap());
        public void Add(string? key, Image image) => _all.Add(new(_of, image) { Key = key ?? "" });
        public void Add(string? key, Icon icon) => Add(key, icon.ToBitmap());
        public int Add(Image value, Color transparentColor) { var b = new Bitmap(value); b.MakeTransparent(transparentColor); Add(b); return Count - 1; }
        public void AddRange(params Image[] images) { foreach (var i in images) Add(i); }
        /// <summary>One wide picture that has all of them side by side.</summary>
        public int AddStrip(Image value)
        {
            var size = _of.ImageSize;
            if (value.Width == 0 || value.Width % size.Width != 0 || value.Height != size.Height) throw new ArgumentException("The strip does not hold pictures of the size of this list.", nameof(value));
            var first = Count;
            using var all = new Bitmap(value);
            for (var x = 0; x < value.Width; x += size.Width) Add(all.Clone(new Rectangle(x, 0, size.Width, size.Height), PixelFormat.Format32bppArgb));
            return first;
        }
        public void Clear() => _all.Clear();
        public bool ContainsKey(string? key) => IndexOfKey(key) >= 0;
        public int IndexOfKey(string? key) => string.IsNullOrEmpty(key) ? -1 : _all.FindIndex(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
        public void SetKeyName(int index, string? name) => _all[index].Key = name ?? "";
        public void RemoveAt(int index) => _all.RemoveAt(index);
        public void RemoveByKey(string? key) { if (IndexOfKey(key) is var i and >= 0) RemoveAt(i); }
        public IEnumerator GetEnumerator() => Enumerable.Range(0, Count).Select(i => this[i]).ToArray().GetEnumerator();
        // What is given out is a copy: none of them can be found again.
        public bool Contains(Image image) => throw new NotSupportedException();
        public int IndexOf(Image image) => throw new NotSupportedException();
        public void Remove(Image image) => throw new NotSupportedException();
        bool IList.IsFixedSize => false;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        object? IList.this[int index] { get => this[index]; set => this[index] = (Image)value!; }
        int IList.Add(object? value) { Add((Image)value!); return Count - 1; }
        bool IList.Contains(object? value) => throw new NotSupportedException();
        int IList.IndexOf(object? value) => throw new NotSupportedException();
        void IList.Insert(int index, object? value) => throw new NotSupportedException();
        void IList.Remove(object? value) => throw new NotSupportedException();
        void ICollection.CopyTo(Array array, int index) { for (var i = 0; i < Count; i++) array.SetValue(this[i], index + i); }
    }
}

/// <summary>
/// The pictures of a list, the way they lie in the resources of an app: after a mark pairs of how often and what byte,
/// and in them a short head, a bitmap with all pictures, and one that says where they are not seen.
/// </summary>
[Serializable]
public sealed class ImageListStreamer : ISerializable, IDisposable
{
    private readonly byte[] _data;
    internal Size Size { get; }
    internal List<Bitmap> Pictures { get; } = [];

    private ImageListStreamer(SerializationInfo info, StreamingContext context)
    {
        _data = (byte[]?)info.GetValue("Data", typeof(byte[])) ?? [];
        var d = Unpack(_data);
        if (d is not [(byte)'I', (byte)'L', ..] || d.Length < 28) throw new InvalidDataException("This is no list of pictures.");
        int Word(int at) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at));
        var (count, flags) = (Word(4), Word(18));
        Size = new(Word(10), Word(12));
        var at = 28;
        var colors = new Dots(d, ref at);
        var hidden = (flags & 1) != 0 && at < d.Length ? new Dots(d, ref at) : null;
        var (w, h, across) = (Size.Width, Size.Height, Math.Max(1, colors.Width / Size.Width));
        for (var i = 0; i < count; i++)
        {
            var (x, y, to) = (i % across * w, i / across * h, new int[w * h]);
            for (var n = 0; n < to.Length; n++) to[n] = colors[x + n % w, y + n / w];
            // Where the colors do not say themselves how much is seen of them, the second bitmap does.
            if (colors.Bits != 32 || Array.TrueForAll(to, c => c >>> 24 == 0))
                for (var n = 0; n < to.Length; n++) to[n] = hidden != null && (hidden[x + n % w, y + n / w] & 0xFFFFFF) != 0 ? 0 : to[n] | unchecked((int)0xFF000000);
            var picture = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var all = picture.LockBits(new(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            for (var row = 0; row < h; row++) Marshal.Copy(to, row * w, all.Scan0 + row * all.Stride, w);
            picture.UnlockBits(all);
            Pictures.Add(picture);
        }
    }

    private static byte[] Unpack(byte[] d)
    {
        if (!d.AsSpan().StartsWith("MSFt"u8)) return d;
        var to = new MemoryStream();
        for (var i = 4; i + 1 < d.Length; i += 2) for (var n = d[i]; n > 0; n--) to.WriteByte(d[i + 1]);
        return to.ToArray();
    }

    public void GetObjectData(SerializationInfo si, StreamingContext context) => si.AddValue("Data", _data);
    public void Dispose() { }

    /// <summary>A bitmap as it lies in a file. Its rows go from below to above.</summary>
    private sealed class Dots
    {
        private readonly byte[] _in;
        private readonly int _palette, _bits, _row;
        private readonly bool _isDown;
        public readonly int Width, Height, Bits;

        public Dots(byte[] d, ref int at)
        {
            int Int(int from) => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(from));
            if (d[at] != 'B' || d[at + 1] != 'M') throw new InvalidDataException("There is no bitmap where one should be.");
            (_in, _palette, _bits) = (d, at + 14 + Int(at + 14), at + Int(at + 10));
            (Width, Height, Bits) = (Int(at + 18), Math.Abs(Int(at + 22)), BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at + 28)));
            _isDown = Int(at + 22) < 0;
            if (Int(at + 30) != 0 || Bits is not (1 or 4 or 8 or 16 or 24 or 32)) throw new NotSupportedException($"Pictures with {Bits} bits for each dot, written in the way {Int(at + 30)}, are not read.");
            _row = (Width * Bits + 31) / 32 * 4;
            at = _bits + _row * Height;
        }

        /// <summary>The color of a dot. What stands in its highest byte counts with 32 bits only.</summary>
        public int this[int x, int y]
        {
            get
            {
                var row = _bits + (_isDown ? y : Height - 1 - y) * _row;
                var at = row + x * Bits / 8;
                if (Bits <= 8) return BinaryPrimitives.ReadInt32LittleEndian(_in.AsSpan(_palette + 4 * (_in[at] >> 8 - Bits - x * Bits % 8 & (1 << Bits) - 1))) & 0xFFFFFF;
                if (Bits == 32) return BinaryPrimitives.ReadInt32LittleEndian(_in.AsSpan(at));
                if (Bits == 24) return _in[at] | _in[at + 1] << 8 | _in[at + 2] << 16;
                var c = BinaryPrimitives.ReadUInt16LittleEndian(_in.AsSpan(at));
                static int Whole(int five) => five << 3 | five >> 2;
                return Whole(c & 31) | Whole(c >> 5 & 31) << 8 | Whole(c >> 10 & 31) << 16;
            }
        }
    }
}
