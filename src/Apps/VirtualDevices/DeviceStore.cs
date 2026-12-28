using System.IO;
using System.IO.Compression;
using System.Text.Json;
using SixSeven.Core.Sessions;
using SixSeven.Virtual;

namespace VirtualDevices;

/// <summary>
/// Keeps what is loaded into the virtual devices while nobody has their project open. Each project has a folder, and each device a file in
/// it. Only one can use the folder at a time. When the project has a password, the files are encrypted with it. A project that was
/// saved has a copy of it all, for it can come from another computer.
/// </summary>
internal sealed class DeviceStore : IDisposable
{
    /// <param name="Order">The product. Another one that got the same number in the project is another device.</param>
    /// <param name="Time">When it was written down, in UTC.</param>
    private sealed record Kept(string Order, DeviceState State, DateTime Time);
    private static readonly JsonSerializerOptions Form = new() { IgnoreReadOnlyProperties = true };

    private const string Plain = ".json", Sealed = ".sealed", Unfinished = ".new";

    private readonly string? _folder;
    private readonly Guid _project;
    private readonly FileStream? _lock;
    private readonly Dictionary<int, Kept?> _known = [];
    /// <summary>Devices with a file that cannot be read now, as when the project got another password while nobody had the app open.</summary>
    private readonly HashSet<int> _unread = [];
    /// <summary>What the project has of devices that nobody has asked for yet.</summary>
    private readonly Dictionary<int, Kept> _copy;
    private Task _writing = Task.CompletedTask;
    private string? _password;
    private SessionSeal? _seal;

    private DeviceStore(string? folder, Guid project, FileStream? isMine, byte[]? copy) => (_folder, _project, _lock, _copy) = (folder, project, isMine, Unpack(copy));

    /// <summary>Where the folders are when the program does not say anything else.</summary>
    public static string DefaultFolder => AppContext.GetData("SixSeven.VirtualDevices") as string
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "virtual-devices");

    /// <summary>One that forgets everything in the end.</summary>
    /// <param name="copy">What the project has, see <see cref="Pack"/>.</param>
    public static DeviceStore InMemory(byte[]? copy = null) => new(null, Guid.Empty, null, copy);

    /// <summary>Opens the folder of a project. When the project has a password, it needs that too, see <see cref="UsePassword"/>.</summary>
    /// <param name="copy">What the project has, see <see cref="Pack"/>.</param>
    /// <returns>Null when somebody else uses it.</returns>
    /// <exception cref="IOException">There can be no such folder.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static DeviceStore? Open(string folder, Guid project, byte[]? copy = null)
    {
        folder = Path.Combine(folder, project.ToString("D"));
        Directory.CreateDirectory(folder);
        FileStream isMine;
        // The file stays there, and it says nothing. Only who has it open has the folder.
        try { isMine = new(Path.Combine(folder, "lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
        catch (IOException) { return null; }
        return new(folder, project, isMine, copy);
    }

    /// <summary>
    /// The project has this password from now on, or none. All files are written anew, and only with it somebody can read them. One that
    /// cannot be read now stays as it is, and that is told.
    /// </summary>
    /// <returns>The devices with a file that can be read again, for it has this password.</returns>
    public IReadOnlyList<int> UsePassword(string? password)
    {
        if (string.IsNullOrEmpty(password)) password = null;
        if (_folder == null || password == _password) return [];
        var all = _known.Keys.ToHashSet();
        try
        {
            _writing.Wait(5000);
            // Somebody was stopped in the middle of writing. The file from before is still there, and nobody reads this one.
            foreach (var file in Directory.GetFiles(_folder, "*" + Unfinished))
                try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            all.UnionWith(Directory.GetFiles(_folder, "*" + Ending).Select(f => int.TryParse(Path.GetFileNameWithoutExtension(f), out var id) ? id : -1).Where(id => id >= 0));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Failed?.Invoke($"The state of the devices cannot be read: {e.Message}"); }
        foreach (var id in all) if (Known(id, out var trouble) == null && trouble != null) Failed?.Invoke(trouble);
        var (unread, found) = (_unread.ToHashSet(), new List<int>());
        _seal?.Dispose();
        // Two projects with the same password have different keys.
        (_password, _seal) = (password, password == null ? null : new(password, Convert.ToBase64String(_project.ToByteArray())));
        foreach (var id in all)
        {
            // Somebody else had a file open the last time, so it could not be deleted. There is a newer one beside it.
            if (Load(id, out _) is { } there && !(_known[id]?.Time >= there.Time))
            {
                _known[id] = there;
                if (unread.Contains(id)) found.Add(id);
            }
            // The one with the password from before has told what it has.
            if (!unread.Contains(id)) _unread.Remove(id);
            if (_known[id] is { } kept) Keep(id, kept);
        }
        return found;
    }

    /// <summary>A file cannot be read or written. It is told on any thread.</summary>
    public event Action<string>? Failed;

    private string Ending => _seal == null ? Plain : Sealed;
    private string FileOf(int id) => Path.Combine(_folder!, id + Ending);

    /// <summary>What a device was like the last time. Null when nothing is known of it.</summary>
    public DeviceState? Read(int id, string order) => Find(id, order)?.State;

    private Kept? Find(int id, string order)
    {
        var kept = Known(id, out var trouble);
        if (kept?.Order != order) kept = null;
        // Somebody may have loaded it since on another computer, and have saved the project there.
        if (_copy.Remove(id, out var there) && there.Order == order && !(kept?.Time >= there.Time))
        {
            if (Keep(id, kept = there)) trouble = null;
            else if (trouble != null) trouble += " The older one in the project is used.";
        }
        if (trouble != null) Failed?.Invoke(trouble);
        return kept;
    }

    /// <summary>What the folder has of a device. It is read only once.</summary>
    /// <param name="trouble">Why it cannot be read.</param>
    private Kept? Known(int id, out string? trouble)
    {
        trouble = null;
        return _known.TryGetValue(id, out var kept) ? kept : _known[id] = Load(id, out trouble);
    }

    private Kept? Load(int id, out string? trouble)
    {
        trouble = null;
        if (_folder == null) return null;
        try
        {
            if (File.Exists(FileOf(id)))
            {
                var data = File.ReadAllBytes(FileOf(id));
                return JsonSerializer.Deserialize<Kept>(_seal?.Open(data) ?? data, Form);
            }
            if (_seal == null && File.Exists(Path.Combine(_folder, id + Sealed))) trouble = "The state of a device is encrypted, and the project has no password.";
        }
        catch (InvalidDataException) { trouble = "The state of a device cannot be decrypted with the project password."; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { trouble = $"The state of a device cannot be read: {e.Message}"; }
        finally { if (trouble == null) _unread.Remove(id); else _unread.Add(id); }
        return null;
    }

    /// <summary>Writes it down in the background, one device after the other.</summary>
    /// <param name="isMoved">It was made for another place, so a new one would not have the same serial number.</param>
    public void Write(int id, string order, DeviceState state, bool isMoved = false)
    {
        if (Find(id, order)?.State is { } last)
        {
            // A light that went on and off again is nothing new.
            if (JsonSerializer.SerializeToUtf8Bytes(last, Form).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(state, Form))) return;
        }
        // Neither is another name for a device that nobody has loaded. Its number alone is not worth a file that cannot be read now, or what
        // was loaded into another product in its place: that one can come back.
        else if (state.IsNew && (!isMoved || _unread.Contains(id) || _known[id] != null)) return;
        Keep(id, new(order, state, DateTime.UtcNow), true);
    }

    /// <summary>Another device has the number now, and nothing of the one before is in it.</summary>
    public void Forget(int id)
    {
        _known[id] = null;
        _copy.Remove(id);
        _unread.Remove(id);
        if (_folder != null) InBackground(() => { foreach (var ending in new[] { Plain, Sealed }) File.Delete(Path.Combine(_folder, id + ending)); });
    }

    /// <param name="isNew">It was loaded just now. Otherwise a newer file that cannot be read stays, for the project may get its former password again.</param>
    /// <returns>Whether it is written down.</returns>
    private bool Keep(int id, Kept kept, bool isNew = false)
    {
        _known[id] = kept;
        if (_folder == null) return true;
        var (file, other) = (FileOf(id), Path.Combine(_folder, id + (_seal == null ? Sealed : Plain)));
        if (!isNew && _unread.Contains(id) && File.GetLastWriteTimeUtc(File.Exists(file) ? file : other) > kept.Time) return false;
        _unread.Remove(id);
        // There can be another password when its turn comes.
        var data = JsonSerializer.SerializeToUtf8Bytes(kept, Form);
        if (_seal != null) data = _seal.Close(data);
        InBackground(() =>
        {
            // The old one is there until the new one is complete.
            File.WriteAllBytes(file + Unfinished, data);
            // So everybody sees how old it is, also without the password. A project can come from anywhere, with any time in it.
            try { File.SetLastWriteTimeUtc(file + Unfinished, kept.Time); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            File.Move(file + Unfinished, file, true);
            File.Delete(other);
        });
        return true;
    }

    private void InBackground(Action work) => _writing = _writing.ContinueWith(_ =>
    {
        try { work(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Failed?.Invoke($"The state of a device cannot be saved: {e.Message}"); }
    }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

    // ------------------------------------------------------------ in the project

    /// <summary>All that is known of some devices, to be kept in the project. Null when that is nothing.</summary>
    public byte[]? Pack(IEnumerable<(int Id, string Order)> devices)
    {
        var all = new SortedDictionary<int, Kept>();
        foreach (var (id, order) in devices) if (Find(id, order) is { } kept) all[id] = kept;
        if (all.Count == 0) return null;
        var to = new MemoryStream();
        using (var zip = new GZipStream(to, CompressionLevel.SmallestSize)) JsonSerializer.Serialize(zip, all, Form);
        return to.ToArray();
    }

    /// <summary>What a project has. That is nothing when nobody can read it: the devices are new then.</summary>
    private static Dictionary<int, Kept> Unpack(byte[]? copy)
    {
        if (copy == null) return [];
        try
        {
            using var zip = new GZipStream(new MemoryStream(copy), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<Dictionary<int, Kept?>>(zip, Form)?.Where(k => k.Value != null).ToDictionary(k => k.Key, k => k.Value!) ?? [];
        }
        catch (Exception e) when (e is JsonException or InvalidDataException) { return []; }
    }

    /// <summary>Waits until all is written, and lets others in.</summary>
    public void Dispose()
    {
        _writing.Wait(5000);
        _seal?.Dispose();
        _lock?.Dispose();
    }
}
