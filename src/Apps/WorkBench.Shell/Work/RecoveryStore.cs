using System.Text.Json;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>What is known about a copy of work that was not saved.</summary>
/// <param name="Path">The file of the project; null when it never had one.</param>
/// <param name="CopyOf">The project that this is a working copy of.</param>
/// <param name="Size">How the file was when it was opened or saved last, with the next one: somebody may change it in the meantime.</param>
internal sealed record RecoveryNote(string Name, DateTime Time, string? Path = null, string? CopyOf = null, long? Size = null, DateTime? Written = null);

/// <summary>
/// Copies of projects with changes that are not saved. They are there while the program runs, and go when a project is
/// saved or closed. Those that are left belong to a program that has ended in another way.
/// </summary>
internal sealed class RecoveryStore(string folder)
{
    /// <summary>A place for the copy of one project.</summary>
    public RecoverySlot New()
    {
        Directory.CreateDirectory(folder);
        return RecoverySlot.Take(Path.Combine(folder, Guid.NewGuid().ToString("N"))) ?? throw new IOException($"A recovery copy cannot be created in {folder}.");
    }

    /// <summary>The copies that no running program holds. Whoever asks holds them from now on.</summary>
    public IReadOnlyList<RecoverySlot> Left()
    {
        var left = new List<RecoverySlot>();
        try
        {
            if (!Directory.Exists(folder)) return left;
            foreach (var name in Directory.GetFiles(folder).Select(f => Path.GetFileName(f).Split('.')[0]).Where(n => Guid.TryParseExact(n, "N", out _)).Distinct())
            {
                if (RecoverySlot.Take(Path.Combine(folder, name)) is not { } slot) continue;
                if (slot.HasCopy) { left.Add(slot); continue; }
                // The program ended before the first copy was whole.
                slot.Drop();
                slot.Dispose();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Recovery", "WARN", e.Message); }
        return [.. left.OrderBy(s => s.Note.Time)];
    }
}

/// <summary>The copy of one project, and the right to it: a file that is held open for as long as the program runs.</summary>
internal sealed class RecoverySlot : IDisposable
{
    private readonly string _stem;
    private readonly FileStream _hold;
    private readonly Lock _gate = new();
    private int _turn;

    private RecoverySlot(string stem, FileStream hold) => (_stem, _hold) = (stem, hold);

    /// <returns>Null when another program has it.</returns>
    internal static RecoverySlot? Take(string stem)
    {
        try { return new(stem, new(stem + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)); }
        catch (IOException) { return null; }
    }

    public string Copy => _stem + ".knxproj";
    private string NoteFile => _stem + ".json";
    public bool HasCopy => File.Exists(Copy);

    public RecoveryNote Note
    {
        get
        {
            try { if (JsonSerializer.Deserialize<RecoveryNote>(File.ReadAllText(NoteFile)) is { Name: not null } n) return n; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Write("Recovery", "WARN", $"{NoteFile}: {e.Message}"); }
            // The copy is worth more than what is known about it.
            return new("Project", File.GetLastWriteTime(Copy));
        }
    }

    /// <summary>Counts how often the copy was dropped. What was taken before that must not be written after it.</summary>
    public int Turn { get { lock (_gate) return _turn; } }

    /// <summary>Puts a new copy in the place of the old one. The old one stays until the new one is whole.</summary>
    public void Write(Action<string> snapshot, RecoveryNote note, int turn)
    {
        var next = _stem + ".next";
        snapshot(next);
        lock (_gate)
        {
            if (turn != _turn) { File.Delete(next); return; }
            File.WriteAllText(NoteFile, JsonSerializer.Serialize(note));
            File.Move(next, Copy, true);
        }
    }

    /// <summary>The copy is not needed any more. The place stays.</summary>
    public void Drop()
    {
        lock (_gate)
        {
            _turn++;
            foreach (var f in new[] { Copy, NoteFile })
                try { File.Delete(f); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Recovery", "WARN", e.Message); }
        }
    }

    /// <summary>Gives the place back. A copy that was not dropped is offered at the next start.</summary>
    public void Dispose()
    {
        _hold.Dispose();
        if (HasCopy) return;
        foreach (var f in new[] { ".lock", ".json", ".next", ".next.new" })
            try { File.Delete(_stem + f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Recovery", "WARN", e.Message); }
    }
}
