using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>The files of a project (.knxproj) or of a product database (.knxprod), read when they are first asked for.</summary>
public sealed class KnxArchive : IDisposable
{
    private readonly Lock _lock = new();
    private readonly ZipArchive? _zip;
    /// <summary>The file as it was read, and what was in the protected part of it. Neither ever changes.</summary>
    private readonly byte[]? _source;
    private readonly Dictionary<string, byte[]> _inner = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<Stream>> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XDocument> _documents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]?> _changed = new(StringComparer.OrdinalIgnoreCase); // null: deleted

    private KnxArchive(string? path, byte[]? source, string? password = null)
    {
        (Path, _source, _zip) = (path, source, source == null ? null : Unpack(source));
        foreach (var e in _zip?.Entries ?? (IEnumerable<ZipArchiveEntry>)[])
        {
            var name = NameOf(e);
            // Products can be read without the password, so it is only asked for where the project itself is wanted.
            if (IsProtected(name) && password != null)
            {
                using var s = e.Open();
                var m = new MemoryStream();
                s.CopyTo(m);
                foreach (var (inner, data) in ProtectedZip.Read(m.ToArray(), password))
                {
                    _inner[$"{name[..^4]}/{inner}"] = data;
                    _entries[$"{name[..^4]}/{inner}"] = () => new MemoryStream(data, false);
                }
                Password = password;
            }
            else if (!name.EndsWith('/')) _entries[name] = e.Open;
        }
    }

    private static ZipArchive Unpack(byte[] source) => new(new MemoryStream(source, false), ZipArchiveMode.Read);
    private static string NameOf(ZipArchiveEntry e) => e.FullName.Replace('\\', '/').TrimStart('/');

    /// <summary>The data of a project with a password are an archive in the archive, P-0123.zip.</summary>
    internal static bool IsProtected(string name) => name.StartsWith("P-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !name.Contains('/');

    /// <summary>The identifier of the project in a file that is protected, which can be read without its password.</summary>
    public static string? ProtectedProject(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.Select(e => e.FullName).FirstOrDefault(IsProtected)?[..^".zip".Length];
    }

    /// <summary>What the data of the project are protected with when it is saved, null for nothing.</summary>
    public string? Password { get; set; }

    public string? Path { get; internal set; }
    public IEnumerable<string> Names
    {
        get { lock (_lock) return [.. _entries.Keys.Concat(_changed.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Where(HasUnlocked)]; }
    }

    /// <summary>A free name beside a file, for a copy of what is in it before it is written over.</summary>
    public static string NameBefore(string path)
    {
        for (var n = 1; ; n++)
        {
            var name = $"{System.IO.Path.ChangeExtension(path, null)}.before-{DateTime.Now:yyyy-MM-dd}{(n == 1 ? "" : $"-{n}")}{System.IO.Path.GetExtension(path)}";
            if (!File.Exists(name)) return name;
        }
    }

    /// <summary>The file is read into memory, so that it can be written again under the same name.</summary>
    /// <exception cref="PasswordException">The password is another one.</exception>
    public static KnxArchive Open(string path, string? password = null) => new(System.IO.Path.GetFullPath(path), File.ReadAllBytes(path), password);
    /// <summary>An archive without any file.</summary>
    public static KnxArchive New() => new(null, null);
    public static KnxArchive Open(Stream s, string? password = null)
    {
        var m = new MemoryStream();
        s.CopyTo(m);
        return new(null, m.ToArray(), password);
    }

    private bool HasUnlocked(string name) => _changed.TryGetValue(name, out var c) ? c != null : _entries.ContainsKey(name);

    public bool Has(string name) { lock (_lock) return HasUnlocked(name); }

    public byte[]? Read(string name)
    {
        lock (_lock)
        {
            if (_changed.TryGetValue(name, out var c))
            {
                if (c == null || !_documents.TryGetValue(name, out var changed)) return c;
                var written = new MemoryStream();
                Write(changed, written);
                return written.ToArray();
            }
            if (!_entries.TryGetValue(name, out var e)) return null;
            using var s = e();
            var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
    }

    /// <summary>A file of XML, always the same object, so that changes to it are kept and saved.</summary>
    public XDocument? Document(string name)
    {
        lock (_lock)
        {
            if (_documents.TryGetValue(name, out var d)) return d;
            if (_changed.TryGetValue(name, out var c) && c == null || c == null && !_entries.ContainsKey(name)) return null;
            using var s = c != null ? new MemoryStream(c, false) : _entries[name]();
            return _documents[name] = Read(s);
        }
    }

    internal static XDocument Read(Stream s)
    {
        using var r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true });
        return XDocument.Load(r);
    }

    /// <summary>The attributes of the first element of a name. Only the beginning of the file is read, because a program may have many megabytes.</summary>
    /// <returns>Null when there is no such file, or no such element.</returns>
    public IReadOnlyDictionary<string, string>? Attributes(string name, string element)
    {
        lock (_lock)
        {
            if (_documents.ContainsKey(name) || _changed.ContainsKey(name))
                return Document(name)?.Descendants().FirstOrDefault(e => e.Name.LocalName == element)?.Attributes().Where(a => !a.IsNamespaceDeclaration).ToDictionary(a => a.Name.LocalName, a => a.Value);
            if (!_entries.TryGetValue(name, out var open)) return null;
            using var s = open();
            using var r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true });
            while (r.Read())
            {
                if (r.NodeType != XmlNodeType.Element || r.LocalName != element) continue;
                var all = new Dictionary<string, string>();
                while (r.MoveToNextAttribute()) if (r.Prefix != "xmlns" && r.Name != "xmlns") all[r.LocalName] = r.Value;
                return all;
            }
            return null;
        }
    }

    /// <summary>Raised when a file has come, gone or got other contents as a whole: its name, and the document that was read from it.</summary>
    public event Action<string, XDocument?>? Replaced;

    public void Write(string name, byte[] data)
    {
        XDocument? old;
        lock (_lock) { _documents.Remove(name, out old); _changed[name] = data; }
        Replaced?.Invoke(name, old);
    }

    public void Write(string name, XDocument d)
    {
        XDocument? old;
        lock (_lock) { _documents.TryGetValue(name, out old); _documents[name] = d; _changed[name] = []; }
        Replaced?.Invoke(name, old);
    }

    public void Delete(string name)
    {
        XDocument? old;
        lock (_lock) { _documents.Remove(name, out old); _changed[name] = null; }
        Replaced?.Invoke(name, old);
    }

    /// <summary>The name of the file that a document was read from.</summary>
    public string? NameOf(XDocument d) { lock (_lock) return _documents.FirstOrDefault(n => n.Value == d).Key; }
    /// <summary>Tells that a document was changed and has to be written anew.</summary>
    public void Touch(string name) { lock (_lock) if (_documents.ContainsKey(name)) _changed[name] = []; }

    public static void Write(XDocument d, Stream to)
    {
        // Lines end as they do in the files of ETS, on any system. Line ends inside of texts stay what they are.
        using var w = XmlWriter.Create(to, new XmlWriterSettings { Indent = true, NewLineChars = "\r\n", NewLineHandling = NewLineHandling.Entitize, Encoding = new System.Text.UTF8Encoding(true) });
        XmlText.Clean(d).Save(w);
    }

    /// <param name="keep">Whether the archive belongs to that file from now on.</param>
    public void Save(string path, bool keep = true)
    {
        var temp = path + ".new";
        using (var to = File.Create(temp)) Save(to, CompressionLevel.Optimal);
        SharedFile.Replace(path, temp);
        if (keep) Path = System.IO.Path.GetFullPath(path);
    }

    public void Save(Stream to, CompressionLevel level)
    {
        lock (_lock)
            Pack(to, level, Names, Password, IsNew, (name, s) =>
            {
                if (_changed.TryGetValue(name, out var data))
                {
                    if (_documents.TryGetValue(name, out var d)) Write(d, s); else s.Write(data);
                }
                else { using var from = _entries[name](); from.CopyTo(s); }
            });
    }

    /// <summary>Which way of protecting ETS expects depends on the version that the project is for.</summary>
    private bool IsNew(string project) => Document(project + "/project.xml") is not { Root: { } r } || !int.TryParse(r.Name.NamespaceName.Split('/')[^1], out var version) || version >= 21;

    private static void Pack(Stream to, CompressionLevel level, IEnumerable<string> names, string? password, Func<string, bool> isNew, Action<string, Stream> copy)
    {
        using var z = new ZipArchive(to, ZipArchiveMode.Create, true);
        var hidden = new List<string>();
        foreach (var name in names)
        {
            if (!string.IsNullOrEmpty(password) && name.StartsWith("P-", StringComparison.OrdinalIgnoreCase) && name.Contains('/')) { hidden.Add(name); continue; }
            using var s = z.CreateEntry(name, level).Open();
            copy(name, s);
        }
        foreach (var project in hidden.GroupBy(n => n[..n.IndexOf('/')]))
        {
            byte[] Whole(string name)
            {
                var m = new MemoryStream();
                copy(name, m);
                return m.ToArray();
            }
            using var s = z.CreateEntry(project.Key + ".zip", CompressionLevel.NoCompression).Open();
            s.Write(ProtectedZip.Write(project.Select(n => (n[(project.Key.Length + 1)..], Whole(n))), password!, isNew(project.Key)));
        }
    }

    /// <summary>All files as they are now. Only what has changed is copied, so it is quick, and what is slow can be done on another thread while the work goes on.</summary>
    /// <returns>Writes the archive as it was at this moment to a file. That file is there as a whole or not at all.</returns>
    public Action<string> Snapshot()
    {
        lock (_lock)
        {
            // A document that nobody has touched since it was read is the same as its data, which are here already.
            byte[]? Now(string name) => _changed.TryGetValue(name, out var c) ? c is { Length: > 0 } ? c : Read(name) : _inner.GetValueOrDefault(name);
            var files = Names.ToDictionary(n => n, Now, StringComparer.OrdinalIgnoreCase);
            var password = Password;
            var old = string.IsNullOrEmpty(password) ? [] : files.Keys.Where(n => n.Contains('/')).Select(n => n[..n.IndexOf('/')]).Distinct().Where(p => p.StartsWith("P-", StringComparison.OrdinalIgnoreCase) && !IsNew(p)).ToHashSet();
            return path =>
            {
                using (var zip = _source == null ? null : Unpack(_source))
                using (var to = File.Create(path + ".new"))
                {
                    var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                    foreach (var e in zip?.Entries ?? (IEnumerable<ZipArchiveEntry>)[]) entries[NameOf(e)] = e;
                    Pack(to, CompressionLevel.Fastest, files.Keys, password, p => !old.Contains(p), (name, s) =>
                    {
                        if (files[name] is { } data) s.Write(data);
                        else { using var from = entries[name].Open(); from.CopyTo(s); }
                    });
                }
                SharedFile.Replace(path, path + ".new");
            };
        }
    }

    public void Dispose() { lock (_lock) _zip?.Dispose(); }
}
