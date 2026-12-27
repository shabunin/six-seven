using System.Numerics;
using Microsoft.Win32.SafeHandles;

namespace SixSeven.Core.Sessions;

internal enum EntryKind : byte
{
    /// <summary>What somebody has done.</summary>
    Step,
    /// <summary>The same, for those who know the password of the project.</summary>
    Sealed,
    /// <summary>The project has got another password, or has none any more.</summary>
    Lock,
}

/// <summary>One step in the log of a session: who has done it and when, and what it is. It lies on the disk as it goes over the line.</summary>
internal sealed class Entry
{
    private readonly int _at;

    public Entry(byte[] all)
    {
        using var r = new BinaryReader(new MemoryStream(all, false));
        (All, Kind, Time, Person, By) = (all, (EntryKind)r.ReadByte(), new(r.ReadInt64(), DateTimeKind.Utc), r.ReadInt32(), r.ReadString());
        _at = (int)r.BaseStream.Position;
    }

    /// <param name="person">The number of who has done it. Names may be given again.</param>
    public static Entry Of(EntryKind kind, DateTime time, int person, string by, ReadOnlySpan<byte> contents)
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m))
        {
            w.Write((byte)kind);
            w.Write(time.Ticks);
            w.Write(person);
            w.Write(by);
            w.Write(contents);
        }
        return new(m.ToArray());
    }

    public byte[] All { get; }
    public EntryKind Kind { get; }
    /// <summary>By the clock of the whole world.</summary>
    public DateTime Time { get; }
    public int Person { get; }
    public string By { get; }
    public ReadOnlySpan<byte> Contents => All.AsSpan(_at);
    /// <summary>It says that the project has got a password, and not which one. See <see cref="Silent"/>.</summary>
    public bool IsSilent => Kind == EntryKind.Lock && _at == All.Length;

    /// <summary>The same step without what it tells, for a log that anybody can read.</summary>
    public Entry Silent() => Of(Kind, Time, Person, By, []);
}

/// <summary>What is known of a project in a session, besides the steps.</summary>
/// <param name="Project">Its name.</param>
/// <param name="Path">Its file, and whether it was changed since then when it came.</param>
/// <param name="Saved">How many of all steps are in that file already.</param>
/// <param name="Part">The number of the copy of the project that is kept here.</param>
/// <param name="Base">How many of all steps are in that copy already.</param>
/// <param name="Log">The number of the file with the steps, and which of all steps is the first there.</param>
/// <param name="Highest">The highest identifiers that were given before, see <see cref="KnxProject.Highest"/>. The files do not have what is gone.</param>
/// <param name="Salt">What the key of the steps is made with, besides the password. Null when they are not sealed.</param>
internal sealed record BookNote(string Project, string? Path, bool IsChanged, string? Highest, string? Salt = null, int Part = 1, long Base = 0, int Log = 1, long First = 0, long Saved = 0);

/// <summary>A log could not be read to its end.</summary>
/// <param name="Since">What was done later than that is missing.</param>
/// <param name="Kept">The file with all that was in it.</param>
/// <param name="Newer">The file of the project, when it was saved later than that and has more. It does not count as the file of the session any more.</param>
internal sealed record Damage(DateTime Since, string Kept, string? Newer);

/// <summary>A file with steps. New ones are only added at the end.</summary>
internal sealed class StepFile : IDisposable
{
    private const int Head = 8;

    private readonly List<Entry> _steps = [];

    private StepFile(string path, FileMode mode) => (Path, Handle) = (path, File.OpenHandle(path, mode, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete));

    public string Path { get; }
    public SafeFileHandle Handle { get; }
    public IReadOnlyList<Entry> Steps => _steps;
    public long Length { get; private set; }

    /// <summary>A new file, which is on the disk when this comes back.</summary>
    public static StepFile New(string path, IReadOnlyList<Entry> steps)
    {
        var f = new StepFile(path, FileMode.Create);
        f.Add(steps);
        RandomAccess.FlushToDisk(f.Handle);
        return f;
    }

    /// <summary>One that was there. Its last step is cut off when it was not written to its end: nobody was told that it is there.</summary>
    /// <param name="kept">Where the whole file is kept when a step in it cannot be read though it was written to its end. What comes after it is of no use here.</param>
    public static StepFile Open(string path, string kept)
    {
        var f = new StepFile(path, FileMode.OpenOrCreate);
        foreach (var e in Read(f.Handle)) { f._steps.Add(e); f.Length += Head + e.All.Length; }
        var (all, head) = (RandomAccess.GetLength(f.Handle), new byte[Head]);
        if (RandomAccess.Read(f.Handle, head, f.Length) == Head && BitConverter.ToInt32(head) <= all - f.Length - Head)
        {
            using (var to = File.Create(kept))
            {
                var part = new byte[1 << 20];
                for (var at = 0L; RandomAccess.Read(f.Handle, part, at) is > 0 and var n; at += n) to.Write(part, 0, n);
                to.Flush(true);
            }
            f.IsDamaged = true;
        }
        RandomAccess.SetLength(f.Handle, f.Length);
        return f;
    }

    /// <summary>Whether there was more in it than can be read.</summary>
    public bool IsDamaged { get; private set; }

    public static int Count(string path)
    {
        try { using var file = File.OpenHandle(path, share: FileShare.ReadWrite | FileShare.Delete); return Read(file).Count(); }
        catch (IOException) { return 0; }
    }

    private static IEnumerable<Entry> Read(SafeFileHandle file)
    {
        var (at, length, head) = (0L, RandomAccess.GetLength(file), new byte[Head]);
        while (RandomAccess.Read(file, head, at) == Head)
        {
            var size = BitConverter.ToInt32(head);
            if (size <= 0 || size > length - at - Head) yield break;
            var all = new byte[size];
            for (var n = 0; n < size;) if (RandomAccess.Read(file, all.AsSpan(n), at + Head + n) is > 0 and var read) n += read; else yield break;
            // After the power was cut a file may have its length, and nothing in it.
            if (BitConverter.ToUInt32(head, 4) != Sum(all)) yield break;
            yield return new(all);
            at += Head + size;
        }
    }

    private static uint Sum(ReadOnlySpan<byte> all)
    {
        var sum = uint.MaxValue;
        for (; all.Length >= 8; all = all[8..]) sum = BitOperations.Crc32C(sum, BitConverter.ToUInt64(all));
        foreach (var b in all) sum = BitOperations.Crc32C(sum, b);
        return ~sum;
    }

    /// <exception cref="IOException">There is no room on the disk. None of them is there then.</exception>
    public void Add(IReadOnlyList<Entry> steps)
    {
        var all = new MemoryStream();
        foreach (var e in steps)
        {
            all.Write(BitConverter.GetBytes(e.All.Length));
            all.Write(BitConverter.GetBytes(Sum(e.All)));
            all.Write(e.All);
        }
        try { RandomAccess.Write(Handle, all.GetBuffer().AsSpan(0, (int)all.Length), Length); }
        catch { Cut(); throw; }
        Length += all.Length;
        _steps.AddRange(steps);
    }

    /// <summary>Forgets all but the first ones.</summary>
    public void Leave(int count)
    {
        for (var i = count; i < _steps.Count; i++) Length -= Head + _steps[i].All.Length;
        _steps.RemoveRange(count, _steps.Count - count);
        Cut();
    }

    private void Cut() { try { RandomAccess.SetLength(Handle, Length); } catch (IOException) { } }

    public void Dispose() => Handle.Dispose();
}

/// <summary>
/// A project as a session keeps it: how it was at some time, and all that was done since, in order. Whoever comes does it
/// once more, and so knows what was done and can take it back. When that becomes too much, a newer copy is kept. The
/// steps before that stay for a while, for those who come back after their line was broken.
/// </summary>
internal sealed class SessionBook : IDisposable
{
    private readonly string _name;
    private StepFile _log;

    private SessionBook(string name, BookNote note, byte[] project, StepFile log)
    {
        (_name, Note, Project, _log) = (name, note, project, log);
        Safe = Count;
    }

    private static string ProjectFile(string name, int part) => $"{name}.{part}.project";
    private static string LogFile(string name, int log) => $"{name}.{log}.log";
    private static string DamagedFile(string name) => $"{name}.damaged";

    public BookNote Note { get; private set; }
    /// <summary>The project as it was after the step <see cref="BookNote.Base"/>.</summary>
    public byte[] Project { get; private set; }
    /// <summary>How many steps there are in all, and how many of them are on the disk for certain.</summary>
    public long Count => Note.First + _log.Steps.Count;
    public long Safe { get; private set; }
    public bool IsChanged => Note.IsChanged || Count > Note.Saved;
    public Entry this[long number] => _log.Steps[(int)(number - Note.First)];

    /// <summary>Begins with a project.</summary>
    /// <param name="name">What the names of its files begin with.</param>
    /// <param name="steps">What was done to it already.</param>
    public static SessionBook New(string name, BookNote note, byte[] project, IReadOnlyList<Entry> steps)
    {
        Write(ProjectFile(name, note.Part), project);
        return new(name, note, project, StepFile.New(LogFile(name, note.Log), steps));
    }

    /// <summary>Goes on with one that was there.</summary>
    /// <param name="keep">Writes the note down when it has to be another one now.</param>
    public static SessionBook Load(string name, BookNote note, Action<BookNote> keep)
    {
        var path = ProjectFile(name, note.Part);
        var log = StepFile.Open(LogFile(name, note.Log), DamagedFile(name));
        var book = new SessionBook(name, note, SharedFile.Read(path), log);
        if (!log.IsDamaged) return book;
        // The copy of the project may be newer than all the steps that can be read.
        book.Damage = new(book.Count > note.Base ? book[book.Count - 1].Time : File.GetLastWriteTimeUtc(path), DamagedFile(name), note.Saved > Math.Max(book.Count, note.Base) ? note.Path : null);
        // Nobody may write over a file that has more than there is here.
        if (book.Damage.Newer != null) note = note with { Path = null, IsChanged = true, Saved = 0 };
        if (book.Count < note.Base) book.Begin(note with { Log = note.Log + 1, First = note.Base }, book.Project, [], keep);
        else if (note != book.Note) book.Change(note, book.Project, null, keep);
        return book;
    }

    /// <summary>What is missing here. Null when all that was written can be read.</summary>
    public Damage? Damage { get; private set; }

    /// <summary>Whether there are steps that are not in the file of the project, when nobody has the session open.</summary>
    public static bool HasSteps(string name, BookNote note) => note.First + StepFile.Count(LogFile(name, note.Log)) > note.Saved;

    /// <summary>Removes the files of a session. One that somebody else has just now does not keep the others.</summary>
    /// <exception cref="IOException">Not all of them could be removed.</exception>
    public static void Delete(string name, BookNote note)
    {
        Exception? kept = null;
        foreach (var f in new[] { ProjectFile(name, note.Part), LogFile(name, note.Log), DamagedFile(name) })
            try { SharedFile.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { kept ??= e; }
        if (kept != null) throw new IOException(kept.Message, kept);
    }

    /// <summary>A file that is on the disk when this comes back.</summary>
    internal static void Write(string path, ReadOnlySpan<byte> data)
    {
        using var f = new FileStream(path, FileMode.Create, FileAccess.Write);
        f.Write(data);
        f.Flush(true);
    }

    public void Dispose()
    {
        _log.Dispose();
        Sweep();
    }

    // ------------------------------------------------------------ steps

    /// <summary>Adds some steps at the end. They are not safe yet.</summary>
    /// <exception cref="IOException">There is no room on the disk. None of them is there then.</exception>
    public void Add(IReadOnlyList<Entry> steps) => _log.Add(steps);

    /// <summary>The file with the steps, to have it written out while others go on, and how many there are now.</summary>
    public (SafeFileHandle File, long Count) Written => (_log.Handle, Count);

    /// <summary>So many steps are on the disk now.</summary>
    public void Keep(long count) => Safe = Math.Max(Safe, count);

    /// <summary>Forgets the steps that are not safe, as they cannot be written.</summary>
    public void Drop() => _log.Leave((int)(Safe - Note.First));

    // ------------------------------------------------------------ another beginning

    /// <summary>The project was saved as it is after some of the steps.</summary>
    /// <param name="note">What is known of it now.</param>
    /// <param name="most">How much is kept of the older steps. Those who come do an eighth of that once more at the most.</param>
    /// <param name="keep">Writes the note down. From then on the new files count.</param>
    public void Take(byte[] project, long number, BookNote note, long most, Action<BookNote> keep)
    {
        if (_log.Steps.Skip((int)(Note.Base - Note.First)).Sum(e => (long)e.All.Length) <= most / 8)
        {
            Change(Note with { Project = note.Project, Path = note.Path, IsChanged = note.IsChanged, Saved = number }, Project, null, keep);
            return;
        }
        note = note with { Part = Note.Part + 1, Base = number, Log = Note.Log, First = Note.First, Saved = number };
        Write(ProjectFile(_name, note.Part), project);
        // Who comes back after a longer time has to open the project anew.
        if (_log.Length > most) Begin(note with { Log = note.Log + 1, First = number }, project, [.. _log.Steps.Skip((int)(number - Note.First))], keep);
        else Change(note, project, null, keep);
    }

    /// <summary>The project has another password. Nothing stays of what could be read with the old one, or without any.</summary>
    /// <param name="step">Tells of it.</param>
    public void Lock(byte[] project, Entry step, BookNote note, Action<BookNote> keep)
    {
        note = note with { Part = Note.Part + 1, Base = Count + 1, Saved = Count + 1, IsChanged = true, Log = Note.Log + 1, First = Count };
        Write(ProjectFile(_name, note.Part), project);
        Begin(note, project, [step], keep);
    }

    private void Begin(BookNote note, byte[] project, IReadOnlyList<Entry> steps, Action<BookNote> keep) => Change(note, project, StepFile.New(LogFile(_name, note.Log), steps), keep);

    private void Change(BookNote note, byte[] project, StepFile? log, Action<BookNote> keep)
    {
        var old = Note;
        try { keep(note); }
        catch
        {
            if (note.Part != old.Part) SharedFile.Delete(ProjectFile(_name, note.Part));
            if (log != null) { log.Dispose(); SharedFile.Delete(log.Path); }
            throw;
        }
        // From here on the new files count.
        var before = _log;
        (Note, Project, _log) = (note, project, log ?? before);
        Sweep();
        if (log != null) { Safe = Count; before.Dispose(); Leave(before.Path); }
        if (note.Part != old.Part) Leave(ProjectFile(_name, old.Part));
    }

    /// <summary>Old files that somebody still had when they were to be deleted, as a virus scanner may on Windows.</summary>
    private readonly List<string> _left = [];
    private void Leave(string file) { try { SharedFile.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _left.Add(file); } }
    private void Sweep() => _left.RemoveAll(f => { try { File.Delete(f); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } });
}
