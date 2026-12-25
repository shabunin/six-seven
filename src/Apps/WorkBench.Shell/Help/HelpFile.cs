using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Net;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace SixSeven.Host.Help;

/// <summary>An entry of the contents: a page, a chapter with others in it, or both.</summary>
public sealed record Topic(string Title, string? Page, IReadOnlyList<Topic> Topics)
{
    public override string ToString() => Title;
    public IEnumerable<Topic> All => Topics.SelectMany(t => t.All).Prepend(this);
}

/// <summary>
/// A .chm file: pages and pictures in one packed file, as nearly every app of ETS has its help. Windows shows them with a program of its own;
/// the others have nothing for it, and neither has a terminal.
/// </summary>
public sealed class HelpFile
{
    private sealed record Entry(string Name, int Section, long Start, long Length);

    private const string Packed = "::DataSpace/Storage/MSCompressed/";
    private readonly byte[] _file;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly long _content;

    // How the packed part is divided: after so much the packer began anew.
    private readonly long[] _frames = [];
    private readonly long _size;
    private readonly int _step, _window;
    private readonly Dictionary<long, byte[]> _pieces = [];
    private readonly Encoding _letters;

    public string Title { get; private set; } = "";
    /// <summary>The page that comes first.</summary>
    public string? Home { get; private set; }
    public IReadOnlyList<Topic> Topics { get; } = [];

    /// <exception cref="InvalidDataException">It is no help file, or a damaged one.</exception>
    public HelpFile(string path) : this(File.ReadAllBytes(path)) { if (Title.Length == 0) Title = Path.GetFileNameWithoutExtension(path); }

    public HelpFile(byte[] file)
    {
        _file = file;
        _letters = Letters(0);
        try
        {
            if (file.Length < 0x60 || !"ITSF"u8.SequenceEqual(file.AsSpan(0, 4))) throw Wrong();
            var directory = Long(file, 0x48);
            _content = Int(file, 4) >= 3 ? Long(file, 0x58) : directory + Long(file, 0x50);
            if (!"ITSP"u8.SequenceEqual(Part(directory, 4))) throw Wrong();
            var (head, chunk, count) = (Int(file, directory + 8), Int(file, directory + 0x10), Int(file, directory + 0x2C));
            for (var i = 0; i < count; i++) ReadNames(Part(directory + head + (long)i * chunk, chunk));

            if (_entries.TryGetValue(Packed + "ControlData", out var c) && _entries.Keys.FirstOrDefault(k => k.StartsWith(Packed, StringComparison.OrdinalIgnoreCase) && k.EndsWith("/ResetTable", StringComparison.OrdinalIgnoreCase)) is { } table)
            {
                var control = Read(c);
                var unit = Int(control, 8) == 2 ? Lzx.Frame : 1;
                _step = Math.Max(1, Int(control, 0xC) * unit / Lzx.Frame);
                _window = BitOperations.Log2((uint)(Int(control, 0x10) * unit));
                var resets = Read(_entries[table]);
                _size = Long(resets, 0x10);
                _frames = new long[Int(resets, 4)];
                for (var i = 0; i < _frames.Length; i++) _frames[i] = Long(resets, Int(resets, 0xC) + 8 * i);
            }
            var contents = ReadSystem(ref _letters);
            contents ??= _entries.Keys.FirstOrDefault(k => k.EndsWith(".hhc", StringComparison.OrdinalIgnoreCase));
            if (contents != null && Read(contents) is { } list) Topics = TopicsOf(_letters.GetString(list));
        }
        catch (Exception e) when (IsDamage(e)) { throw new InvalidDataException(Wrong().Message, e); }
        // Without a list of contents the names of the pages are better than nothing.
        if (Topics.Count == 0) Topics = [.. Pages.Select(p => new Topic(p.TrimStart('/'), p.TrimStart('/'), []))];
        Home ??= Topics.SelectMany(t => t.All).FirstOrDefault(t => t.Page != null)?.Page;
    }

    private static InvalidDataException Wrong() => new("This is no help file, or it is damaged.");
    private static int Int(byte[] b, long at) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(checked((int)at), 4));
    private static long Long(byte[] b, long at) => BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(checked((int)at), 8));
    private ReadOnlySpan<byte> Part(long at, long length) => _file.AsSpan(checked((int)at), checked((int)length));

    // ------------------------------------------------------------ what there is

    private void ReadNames(ReadOnlySpan<byte> chunk)
    {
        // The others are an index for a quicker search.
        if (!"PMGL"u8.SequenceEqual(chunk[..4])) return;
        var end = chunk.Length - BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
        var at = 0x14;
        while (at < end)
        {
            var length = (int)Number(chunk, ref at);
            var name = Encoding.UTF8.GetString(chunk.Slice(at, length));
            at += length;
            var entry = new Entry(name, (int)Number(chunk, ref at), Number(chunk, ref at), Number(chunk, ref at));
            _entries.TryAdd(name, entry);
        }
    }

    /// <summary>Seven bits in each byte, and the eighth says that there is more.</summary>
    private static long Number(ReadOnlySpan<byte> b, ref int at)
    {
        long n = 0;
        byte x;
        do { x = b[at++]; n = n << 7 | (uint)(x & 0x7F); } while (x >= 0x80);
        return n;
    }

    private byte[] Read(Entry e)
    {
        try { return Take(e); }
        catch (Exception x) when (IsDamage(x)) { throw new InvalidDataException(Wrong().Message, x); }
    }
    private static bool IsDamage(Exception e) => e is ArgumentException or IndexOutOfRangeException or OverflowException or KeyNotFoundException or DivideByZeroException or OutOfMemoryException;

    private byte[] Take(Entry e)
    {
        if (e.Length == 0) return [];
        if (e.Section == 0) return Part(_content + e.Start, e.Length).ToArray();
        if (e.Section != 1 || _frames.Length == 0 || e.Start + e.Length > _size) throw Wrong();
        var all = new byte[e.Length];
        long piece = (long)_step * Lzx.Frame, done = 0;
        while (done < all.Length)
        {
            var at = e.Start + done;
            var from = Piece(at / piece).AsSpan((int)(at % piece));
            var n = (int)Math.Min(from.Length, all.Length - done);
            from[..n].CopyTo(all.AsSpan((int)done));
            done += n;
        }
        return all;
    }

    private byte[] Piece(long number)
    {
        lock (_pieces)
        {
            if (_pieces.TryGetValue(number, out var known)) return known;
            var packed = _entries[Packed + "Content"];
            var from = _frames[number * _step];
            var to = (number + 1) * _step < _frames.Length ? _frames[(number + 1) * _step] : packed.Length;
            var size = (int)Math.Min((long)_step * Lzx.Frame, _size - number * _step * Lzx.Frame);
            return _pieces[number] = Lzx.Unpack(Part(_content + packed.Start + from, to - from), size, _window);
        }
    }

    public IEnumerable<string> Names => _entries.Keys;

    /// <summary>The pages, in the order of their names.</summary>
    public IEnumerable<string> Pages => _entries.Keys.Where(k => k.StartsWith('/') && Path.GetExtension(k).ToLowerInvariant() is ".htm" or ".html" or ".mht" or ".mhtml").Order(StringComparer.OrdinalIgnoreCase);

    /// <summary>A page or a picture; null when there is none of this name.</summary>
    public byte[]? Read(string name)
    {
        name = name.Replace('\\', '/');
        return _entries.TryGetValue(name.StartsWith('/') ? name : "/" + name, out var e) ? Read(e) : null;
    }

    /// <summary>How pages are written that do not say it themselves.</summary>
    public string Charset => _letters.WebName;

    // ------------------------------------------------------------ what it says about itself

    private string? ReadSystem(ref Encoding letters)
    {
        if (Read("/#SYSTEM") is not { Length: > 4 } system) return null;
        var said = new Dictionary<int, byte[]>();
        for (var at = 4; at + 4 <= system.Length;)
        {
            var (code, length) = (BitConverter.ToUInt16(system, at), BitConverter.ToUInt16(system, at + 2));
            if (at + 4 + length > system.Length) break;
            said.TryAdd(code, system[(at + 4)..(at + 4 + length)]);
            at += 4 + length;
        }
        if (said.TryGetValue(4, out var info) && info.Length >= 4) letters = Letters(BitConverter.ToInt32(info));
        var own = letters;
        string? Text(int code) => said.TryGetValue(code, out var b) && own.GetString(b).Split('\0')[0] is { Length: > 0 } t ? t : null;
        Title = Text(3) ?? "";
        Home = Text(2) is { } home ? Known(home) : null;
        return Text(0);
    }

    private static Encoding Letters(int language)
    {
        var page = 1252;
        try { if (language > 0 && CultureInfo.GetCultureInfo(language & 0xFFFF).TextInfo.ANSICodePage is > 0 and var p) page = p; }
        catch (CultureNotFoundException) { }
        return CodePagesEncodingProvider.Instance.GetEncoding(page) ?? Encoding.Latin1;
    }

    // A table of contents can use relative names such as ./en/page.htm.
    internal static string NameOf(string page) => string.Join('/', page.Split('#')[0].Replace('\\', '/')
        .Split('/', StringSplitOptions.RemoveEmptyEntries).Where(part => part != "."));

    /// <summary>Some write names as in links, others as they are.</summary>
    private string Known(string page) => _entries.ContainsKey("/" + NameOf(page)) ? page : Uri.UnescapeDataString(page);

    /// <summary>The contents are a page with lists in lists, where each entry is an object with its name and its place.</summary>
    private List<Topic> TopicsOf(string list)
    {
        var top = new List<Topic>();
        var open = new Stack<List<Topic>>([top]);
        string? title = null, page = null;
        var isEntry = false;
        foreach (Match m in Regex.Matches(list, """<\s*(/?)\s*(ul|object|param)\b((?:"[^"]*"|'[^']*'|[^>"'])*)>""", RegexOptions.IgnoreCase))
        {
            string? Of(string name) => Regex.Match(m.Groups[3].Value, $"""\b{name}\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))""", RegexOptions.IgnoreCase) is { Success: true } v ? WebUtility.HtmlDecode(v.Groups[1].Value + v.Groups[2].Value + v.Groups[3].Value) : null;
            switch (m.Groups[2].Value.ToLowerInvariant(), m.Groups[1].Value)
            {
                // A list belongs to the entry before it.
                case ("ul", ""): open.Push(open.Peek() is { Count: > 0 } before && open.Count > 1 ? (List<Topic>)before[^1].Topics : open.Count == 1 ? top : []); break;
                case ("ul", _): if (open.Count > 1) open.Pop(); break;
                case ("object", ""): (title, page, isEntry) = (null, null, Of("type")?.Contains("sitemap", StringComparison.OrdinalIgnoreCase) == true); break;
                case ("object", _): if (isEntry && title != null) open.Peek().Add(new(title, page, new List<Topic>())); isEntry = false; break;
                case ("param", ""):
                    // Where there are several names, the first is the one of the entry.
                    if (Of("name")?.ToLowerInvariant() == "name") title ??= Of("value");
                    else if (Of("name")?.ToLowerInvariant() == "local") page ??= Of("value") is { Length: > 0 } p ? Known(p) : null;
                    break;
            }
        }
        return top;
    }
}
