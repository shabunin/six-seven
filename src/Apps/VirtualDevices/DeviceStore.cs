using System.IO;
using System.IO.Compression;
using System.Text.Json;
using SixSeven.Virtual;

namespace VirtualDevices;

/// <summary>
/// Keeps what is loaded into the virtual devices while nobody has their project open. Each project has a folder, and each device a file in
/// it. Only one can use the folder at a time. A project that was saved has a copy of it all, for it can come from another computer. Of a
/// project with a password there is only that copy.
/// </summary>
internal sealed class DeviceStore : IDisposable
{
    /// <param name="Order">The product. Another one that got the same number in the project is another device.</param>
    /// <param name="Time">When it was written down, in UTC.</param>
    private sealed record Kept(string Order, DeviceState State, DateTime Time);
    private static readonly JsonSerializerOptions Form = new() { IgnoreReadOnlyProperties = true };

    private readonly string? _folder;
    private readonly FileStream? _lock;
    private readonly Dictionary<int, Kept?> _known = [];
    /// <summary>What the project has of devices that nobody has asked for yet.</summary>
    private readonly Dictionary<int, Kept> _copy;
    private Task _writing = Task.CompletedTask;

    private DeviceStore(string? folder, FileStream? isMine, byte[]? copy) => (_folder, _lock, _copy) = (folder, isMine, Unpack(copy));

    /// <summary>Where the folders are when the program does not say anything else.</summary>
    public static string DefaultFolder => AppContext.GetData("SixSeven.VirtualDevices") as string
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "virtual-devices");

    /// <summary>One that forgets everything in the end.</summary>
    /// <param name="copy">What the project has, see <see cref="Pack"/>.</param>
    public static DeviceStore InMemory(byte[]? copy = null) => new(null, null, copy);

    /// <summary>Opens the folder of a project.</summary>
    /// <param name="copy">What the project has, see <see cref="Pack"/>.</param>
    /// <param name="isSecret">The project has a password. So nothing is written into the folder, and what is there from before goes.</param>
    /// <returns>Null when somebody else uses it.</returns>
    /// <exception cref="IOException">There can be no such folder.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static DeviceStore? Open(string folder, Guid project, byte[]? copy = null, bool isSecret = false)
    {
        folder = Path.Combine(folder, project.ToString("D"));
        Directory.CreateDirectory(folder);
        FileStream isMine;
        // The file stays there, and it says nothing. Only who has it open has the folder.
        try { isMine = new(Path.Combine(folder, "lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
        catch (IOException) { return null; }
        var store = new DeviceStore(isSecret ? null : folder, isMine, copy);
        if (isSecret) store.TakeAll(folder);
        return store;
    }

    /// <summary>Takes what a folder has out of it.</summary>
    private void TakeAll(string folder)
    {
        foreach (var file in Directory.GetFiles(folder, "*.json*"))
        {
            try { if (int.TryParse(Path.GetFileNameWithoutExtension(file), out var id)) _known[id] = ReadFile(file); }
            // Nobody could use it any more.
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static Kept? ReadFile(string file) => JsonSerializer.Deserialize<Kept>(File.ReadAllBytes(file), Form);

    /// <summary>A file cannot be read or written. It is told on any thread.</summary>
    public event Action<string>? Failed;

    private string FileOf(int id) => Path.Combine(_folder!, $"{id}.json");

    /// <summary>What a device was like the last time. Null when nothing is known of it.</summary>
    public DeviceState? Read(int id, string order) => Find(id, order)?.State;

    private Kept? Find(int id, string order)
    {
        if (!_known.TryGetValue(id, out var kept))
        {
            if (_folder != null && File.Exists(FileOf(id)))
                try { kept = ReadFile(FileOf(id)); }
                catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Failed?.Invoke($"The state of a device cannot be read: {e.Message}"); }
            _known[id] = kept;
        }
        if (kept?.Order != order) kept = null;
        // Somebody may have loaded it since on another computer, and have saved the project there.
        if (_copy.Remove(id, out var there) && there.Order == order && !(kept?.Time >= there.Time)) Keep(id, kept = there);
        return kept;
    }

    /// <summary>Writes it down in the background, one device after the other.</summary>
    public void Write(int id, string order, DeviceState state)
    {
        // A light that went on and off again is nothing new.
        if (Find(id, order) is { } last && JsonSerializer.SerializeToUtf8Bytes(last.State, Form).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(state, Form))) return;
        Keep(id, new(order, state, DateTime.UtcNow));
    }

    private void Keep(int id, Kept kept)
    {
        _known[id] = kept;
        if (_folder == null) return;
        _writing = _writing.ContinueWith(_ =>
        {
            var file = FileOf(id);
            try
            {
                // The old one is there until the new one is complete.
                File.WriteAllBytes(file + ".new", JsonSerializer.SerializeToUtf8Bytes(kept, Form));
                File.Move(file + ".new", file, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Failed?.Invoke($"The state of a device cannot be saved: {e.Message}"); }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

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
        _lock?.Dispose();
    }
}
