using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Xml;

namespace SixSeven.Core;

/// <summary>What has come out of reading product databases.</summary>
/// <param name="Files">How many files there are at the places that were asked for.</param>
/// <param name="Products">How many products are in them.</param>
/// <param name="Failed">The files that cannot be used, and why.</param>
public sealed record LibraryNews(int Files, int Products, IReadOnlyList<(string File, string Why)> Failed);

/// <summary>
/// The product databases that the user has told of, files and folders with them. What is in them is noted in a file
/// of its own, because reading some thousand of them takes a while. Several programs may use the same notes at the
/// same time: each of them writes only what it has changed itself, and nobody sees a file that is half written.
/// </summary>
public sealed class ProductLibrary
{
    /// <param name="Form">What was noted about a product: files whose notes know less are read again.</param>
    /// <param name="Language">The language that its texts were read in.</param>
    /// <param name="Error">Why it cannot be read.</param>
    private sealed record Known(long Size, DateTime Time, List<CatalogEntry> Entries, int Form = 0, string Language = "", string? Error = null);
    private const int Form = 2;
    private static string Language => CultureInfo.CurrentUICulture.Name;
    private sealed class Notes { public List<string> Places { get; set; } = []; public Dictionary<string, Known> Files { get; set; } = []; public List<string> Used { get; set; } = []; }
    private const int MostUsed = 50;

    private readonly IReadOnlyList<string> _kinds;
    private readonly string _folder;
    private readonly Lock _lock = new();
    // What was changed here and is not in the file yet.
    private readonly List<Action<Notes>> _changes = [];
    private Notes _notes = new();
    private (long Size, DateTime Time) _stamp;
    private IReadOnlyList<CatalogEntry> _entries = [];

    /// <param name="folder">Where the notes are kept.</param>
    /// <param name="isWithProjects">Project files have products in them too, and these are read as well.</param>
    public ProductLibrary(string folder, bool isWithProjects = true)
    {
        (_folder, _kinds) = (Path.GetFullPath(folder), isWithProjects ? [".knxprod", ".knxproj"] : [".knxprod"]);
        Look();
    }

    /// <summary>Where the program keeps its catalog, unless it is told another folder for its data.</summary>
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "apps");

    /// <summary>The folder where it is kept.</summary>
    public string Folder => _folder;

    private string NotesFile => Path.Combine(_folder, "products.json");
    private string MasterFile => Path.Combine(_folder, "knx_master.xml");

    /// <summary>All products, those of one manufacturer together.</summary>
    public IReadOnlyList<CatalogEntry> Entries { get { lock (_lock) return _entries; } }
    public IReadOnlyList<string> Places { get { lock (_lock) return [.. _notes.Places]; } }
    /// <summary>The products that were put into projects, by their identifiers, the last one first.</summary>
    public IReadOnlyList<string> Used { get { lock (_lock) return [.. _notes.Used]; } }

    /// <summary>Raised when there are other products, on any thread: how many files are still to be read.</summary>
    public event Action<int>? Changed;
    /// <summary>Told when something cannot be read or written, on any thread.</summary>
    public event Action<string>? Warned;

    public void NoteUse(string id)
    {
        lock (_lock)
        {
            Change(n =>
            {
                n.Used.Remove(id);
                n.Used.Insert(0, id);
                if (n.Used.Count > MostUsed) n.Used.RemoveRange(MostUsed, n.Used.Count - MostUsed);
            });
            Keep();
        }
    }

    private void Sort() => _entries = [.. _notes.Files.SelectMany(f => f.Value.Entries).DistinctBy(e => e.Id).OrderBy(e => e.Manufacturer, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Remembers files and folders, and reads what is new at all places.</summary>
    public Task Add(IEnumerable<string> places) { Remember(places); return Refresh(); }

    private string OwnFolder => Path.Combine(_folder, "products");

    /// <summary>Keeps copies of product databases, for those who get them from somewhere and delete them again.</summary>
    /// <returns>False when one of them has no products.</returns>
    public bool Import(IReadOnlyList<string> files)
    {
        Directory.CreateDirectory(OwnFolder);
        var copies = new List<string>();
        foreach (var f in files)
        {
            if (!_kinds.Contains(Path.GetExtension(f).ToLowerInvariant())) { Warned?.Invoke($"{f}: only files of ETS 4 and newer can be read."); return false; }
            var data = File.ReadAllBytes(f);
            using var alone = Alone();
            // Another file may have had the same name.
            string copy;
            for (var n = 1; ; n++)
            {
                copy = Path.Combine(OwnFolder, n == 1 ? Path.GetFileName(f) : $"{Path.GetFileNameWithoutExtension(f)} ({n}){Path.GetExtension(f)}");
                if (!File.Exists(copy) || data.AsSpan().SequenceEqual(File.ReadAllBytes(copy))) break;
            }
            if (!File.Exists(copy)) File.WriteAllBytes(copy, data);
            copies.Add(copy);
        }
        Add([OwnFolder]).Wait();
        lock (_lock) return copies.TrueForAll(c => _notes.Files.TryGetValue(c, out var k) && k.Entries.Count > 0);
    }

    /// <summary>Remembers files and folders, and reads only them.</summary>
    public Task<LibraryNews> AddOnly(IReadOnlyList<string> places, CancellationToken cancel = default) { Remember(places); return Read([.. places.Select(Path.GetFullPath)], cancel); }

    private void Remember(IEnumerable<string> places)
    {
        var all = places.Select(Path.GetFullPath).ToList();
        lock (_lock) Change(n => n.Places.AddRange(all.Except(n.Places).ToList()));
    }

    public Task Forget()
    {
        lock (_lock) Change(n => n.Places.Clear());
        return Refresh();
    }

    /// <summary>Reads what is new or changed, and forgets what is gone.</summary>
    public Task Refresh() => Read(null, CancellationToken.None);

    private Task<LibraryNews> Read(IReadOnlyList<string>? only, CancellationToken cancel) => Task.Run(() =>
    {
        // What another program has read need not be read again.
        Look();
        IReadOnlyList<string> places, before;
        lock (_lock) (places, before) = (only ?? [.. _notes.Places], [.. _notes.Files.Keys]);
        var files = new Dictionary<string, FileInfo>();
        foreach (var place in places)
            try
            {
                foreach (var f in Directory.Exists(place) ? new DirectoryInfo(place).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }) : File.Exists(place) ? [new FileInfo(place)] : [])
                    if (_kinds.Contains(f.Extension.ToLowerInvariant())) files[f.FullName] = f;
            }
            catch (IOException e) { Warned?.Invoke($"{place}: {e.Message}"); }
        List<FileInfo> wanted;
        lock (_lock)
        {
            if (only == null)
                foreach (var gone in before.Except(files.Keys)) Change(n => n.Files.Remove(gone));
            wanted = [.. files.Values.Where(f => !_notes.Files.TryGetValue(f.FullName, out var k) || k.Size != f.Length || k.Time != f.LastWriteTimeUtc || k.Form < Form || k.Language != Language)];
            Sort();
        }
        var left = wanted.Count;
        Changed?.Invoke(left);
        try
        {
            Parallel.ForEach(Partitioner.Create(wanted, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6), CancellationToken = cancel }, f =>
            {
                List<CatalogEntry> entries = [];
                string? error = null;
                try
                {
                    using var db = ProductDatabase.Open(f.FullName);
                    entries = [.. db.Entries().Select(e => e with { File = f.FullName })];
                    KeepMaster(db.Archive);
                }
                // A file that cannot be read is noted as an empty one, or it would be tried each time.
                catch (Exception e) when (e is IOException or InvalidDataException or XmlException or NotSupportedException or UnauthorizedAccessException) { Warned?.Invoke($"{f.FullName}: {error = e.Message}"); }
                int now;
                lock (_lock)
                {
                    Change(n => n.Files[f.FullName] = new(f.Length, f.LastWriteTimeUtc, entries, Form, Language, error));
                    now = --left;
                    if (now % 200 == 0) { Keep(); Sort(); }
                }
                if (now % 200 == 0) Changed?.Invoke(now);
            });
        }
        finally
        {
            lock (_lock) { Keep(); Sort(); }
            Changed?.Invoke(0);
        }
        lock (_lock)
        {
            var known = files.Keys.Select(f => (File: f, Known: _notes.Files.GetValueOrDefault(f))).ToList();
            return new LibraryNews(files.Count, known.Sum(k => k.Known?.Entries.Count ?? 0), [.. known.Where(k => k.Known is not { Entries.Count: > 0 }).Select(k => (k.File, k.Known?.Error ?? "There are no products in it."))]);
        }
    }, cancel);

    // ------------------------------------------------------------ the notes

    /// <summary>Changes the notes here at once, and those in the file with the next Keep.</summary>
    private void Change(Action<Notes> what) { what(_notes); _changes.Add(what); }

    /// <summary>Takes in what other programs have noted since the last time.</summary>
    public void Look()
    {
        lock (_lock)
        {
            if (Stamp(NotesFile) is var now && (now == _stamp || now == default)) return;
            if (Written() is not { } notes) return;
            foreach (var c in _changes) c(notes);
            (_notes, _stamp) = (notes, now);
            Sort();
        }
    }

    private static (long, DateTime) Stamp(string file) => new FileInfo(file) is { Exists: true } f ? (f.Length, f.LastWriteTimeUtc) : default;

    /// <summary>The notes as they are in the file; null when it cannot be read.</summary>
    private Notes? Written()
    {
        try { return JsonSerializer.Deserialize<Notes>(File.ReadAllBytes(NotesFile)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Writes down what was changed here, into what the others have written.</summary>
    private void Keep()
    {
        if (_changes.Count == 0) return;
        try
        {
            using var alone = Alone();
            if (Stamp(NotesFile) != _stamp && Written() is { } notes)
            {
                foreach (var c in _changes) c(notes);
                _notes = notes;
                Sort();
            }
            Replace(NotesFile, JsonSerializer.SerializeToUtf8Bytes(_notes));
            _stamp = Stamp(NotesFile);
            _changes.Clear();
        }
        // It is kept here, and written with the next change.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Warned?.Invoke($"The catalog cannot be written: {e.Message}"); }
    }

    /// <summary>While this is held no other program writes here. It ends with the program that holds it, however that ends.</summary>
    private FileStream Alone()
    {
        Directory.CreateDirectory(_folder);
        for (var i = 0; ; i++)
            try { return new(Path.Combine(_folder, "products.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            // Writing takes a moment. When it takes this long, something else is wrong.
            catch (IOException) when (i < 500) { Thread.Sleep(20); }
    }

    private static void Replace(string file, byte[] data)
    {
        var now = $"{file}.{Environment.ProcessId}";
        File.WriteAllBytes(now, data);
        // Somebody may read the old one just now, which Windows does not like.
        for (var i = 0; ; i++)
            try { File.Move(now, file, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 50) { Thread.Sleep(20); }
    }

    // ------------------------------------------------------------ the data of KNX

    /// <summary>
    /// Keeps the newest master data of KNX that was seen. A new project needs them, and they cannot come with the
    /// program because they belong to KNX.
    /// </summary>
    public void KeepMaster(KnxArchive from)
    {
        if (from.Read("knx_master.xml") is not { } data) return;
        var version = VersionOf(data);
        lock (_lock)
        {
            if (version <= MasterVersion()) return;
            using var alone = Alone();
            // Another program may have been faster.
            if (version > MasterVersion()) Replace(MasterFile, data);
        }
    }

    private int MasterVersion()
    {
        var now = Stamp(MasterFile);
        if (now != _master.Stamp || now == default) _master = (now, Master is { } have ? VersionOf(have) : 0);
        return _master.Version;
    }
    private ((long, DateTime) Stamp, int Version) _master;

    /// <summary>Null when no project and no product database was opened yet.</summary>
    public byte[]? Master
    {
        get
        {
            // Another program may put a newer one there just now, and until it is there Windows lets nobody read.
            for (var i = 0; ; i++)
                try { return File.Exists(MasterFile) ? File.ReadAllBytes(MasterFile) : null; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 50) { Thread.Sleep(20); }
        }
    }

    /// <summary>The schema first and then the number of the data: newer files have a newer schema.</summary>
    private static int VersionOf(byte[] master)
    {
        using var r = XmlReader.Create(new MemoryStream(master));
        while (r.Read())
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "MasterData")
                return (int.TryParse(r.NamespaceURI.Split('/')[^1], out var schema) ? schema : 0) * 100000 + (int.TryParse(r.GetAttribute("Version"), out var v) ? v : 0);
        return 0;
    }
}
