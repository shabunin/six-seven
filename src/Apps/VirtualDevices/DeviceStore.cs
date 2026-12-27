using System.IO;
using System.Text.Json;
using SixSeven.Virtual;

namespace VirtualDevices;

/// <summary>
/// Keeps what is loaded into the virtual devices while nobody has their project open. Each project has a folder, and each device a file in
/// it. Only one can use the folder at a time.
/// </summary>
internal sealed class DeviceStore : IDisposable
{
    /// <param name="Order">The product. Another one that got the same number in the project is another device.</param>
    private sealed record Kept(string Order, DeviceState State);
    private static readonly JsonSerializerOptions Form = new() { IgnoreReadOnlyProperties = true };

    private readonly string? _folder;
    private readonly FileStream? _lock;
    private readonly Dictionary<int, Kept> _known = [];
    private Task _writing = Task.CompletedTask;

    private DeviceStore(string? folder, FileStream? isMine) => (_folder, _lock) = (folder, isMine);

    /// <summary>Where the folders are when the program does not say anything else.</summary>
    public static string DefaultFolder => AppContext.GetData("SixSeven.VirtualDevices") as string
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "virtual-devices");

    /// <summary>One that forgets everything in the end.</summary>
    public static DeviceStore InMemory() => new(null, null);

    /// <summary>Opens the folder of a project.</summary>
    /// <returns>Null when somebody else uses it.</returns>
    /// <exception cref="IOException">There can be no such folder.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static DeviceStore? Open(string folder, Guid project)
    {
        folder = Path.Combine(folder, project.ToString("D"));
        Directory.CreateDirectory(folder);
        // The file stays there, and it says nothing. Only who has it open has the folder.
        try { return new(folder, new(Path.Combine(folder, "lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None)); }
        catch (IOException) { return null; }
    }

    /// <summary>A file cannot be read or written. It is told on any thread.</summary>
    public event Action<string>? Failed;

    private string FileOf(int id) => Path.Combine(_folder!, $"{id}.json");

    /// <summary>What a device was like the last time. Null when nothing is known of it.</summary>
    public DeviceState? Read(int id, string order)
    {
        if (!_known.TryGetValue(id, out var kept) && _folder != null && File.Exists(FileOf(id)))
            try { kept = JsonSerializer.Deserialize<Kept>(File.ReadAllBytes(FileOf(id)), Form); }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Failed?.Invoke($"The state of a device cannot be read: {e.Message}"); }
        return kept?.Order == order ? kept.State : null;
    }

    /// <summary>Writes it down in the background, one device after the other.</summary>
    public void Write(int id, string order, DeviceState state)
    {
        var kept = _known[id] = new(order, state);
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

    /// <summary>Waits until all is written, and lets others in.</summary>
    public void Dispose()
    {
        _writing.Wait(5000);
        _lock?.Dispose();
    }
}
