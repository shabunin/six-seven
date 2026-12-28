using System.IO.Compression;
using System.Xml;
using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>The project as a whole: its file, its password, and sessions that open a project by themselves.</summary>
public sealed partial class SessionServer
{
    // ------------------------------------------------------------ a session in the background

    /// <summary>A project is being opened here just now.</summary>
    private bool _isOpening;

    /// <summary>
    /// An agent wants to work on a file that nobody has open. The session opens it itself, and the agent comes in after that like
    /// everybody else.
    /// </summary>
    private void Open(Guest g, BinaryReader r)
    {
        var (path, password) = (r.ReadString(), r.ReadOptional());
        BeginAlone(g, () => KnxProject.Open(Path.GetFullPath(path), password));
    }

    /// <summary>An agent wants a new project. It has no file before somebody saves it.</summary>
    private void Make(Guest g, BinaryReader r)
    {
        var (name, style, backbone, line, master) = (r.ReadString(), r.ReadString(), r.ReadString(), r.ReadOptional(), r.ReadSome());
        BeginAlone(g, () => KnxProject.Create(name, master, style, backbone, line));
    }

    private void BeginAlone(Guest g, Func<KnxProject> open)
    {
        if (_own != null || SessionStore.SessionOf(Name) != null) { No(g, "Drafts are created from the project of the session."); return; }
        _isOpening = true;
        _ = Run(async () =>
        {
            (BookNote Note, byte[] Data)? project = null;
            Message? answer = null;
            try { project = await Task.Run(Read); }
            catch (PasswordException) { answer = Message.Of(Say.Key, w => w.WriteOptional(null)); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or NotSupportedException or ArgumentException) { answer = Message.Of(Say.No, w => w.Write(e.Message)); }
            lock (_lock)
            {
                _isOpening = false;
                if (_stopping) return;
                if (project is var (note, data))
                    try
                    {
                        (_started, _isBackground) = (DateTime.Now, true);
                        _book = SessionBook.New(_store.FilesOf(Name), note, data, []);
                        Keep(note);
                        WaitForSomebody();
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _book?.Dispose(); _book = null; answer = Message.Of(Say.No, w => w.Write(e.Message)); }
                g.Line.Send(answer ?? Message.Of(Say.Opened, w => w.Write(Name)));
            }
        });

        // The password is forgotten here together with the project.
        (BookNote, byte[]) Read()
        {
            using var file = open();
            var all = new MemoryStream();
            file.Archive.Save(all, CompressionLevel.Fastest);
            return (new(file.Name, file.Path, file.Path == null, file.Highest(), file.Password == null ? null : SessionSeal.NewSalt()), all.ToArray());
        }
    }

    // ------------------------------------------------------------ its file

    /// <summary>Somebody has saved the project on this computer.</summary>
    private void Save(Guest g, SessionStore.Seat p, BinaryReader r, SessionBook book)
    {
        var (number, path, project, highest) = (r.ReadInt64(), r.ReadString(), r.ReadString(), r.ReadString());
        // Somebody else has saved more than that already. What is in the file now has to be the newest.
        if (number < book.Note.Saved) { g.Line.Send(Message.Of(Say.Save)); return; }
        // For an agent the session writes the file.
        if (number > book.Safe || p.IsAgent || p.Right != Right.Work || _own != null) return;
        // Who saves knows all that was in the steps, so nothing of it is lost with them.
        book.Take(r.ReadSome(), number, book.Note with { Project = project, Path = path, IsChanged = false, Highest = highest }, _store.MostKept, Keep);
        ToAll(Message.Of(Say.Saved, w => { w.Write(p.Name); w.Write(path); w.Write(number); }), g);
    }

    /// <summary>Somebody wants the project in its file, and the session writes it: for those on another computer, and for agents.</summary>
    private void Write(Guest g, SessionStore.Seat p, BinaryReader r, SessionBook book)
    {
        var (number, wanted, isReplacing, keepsBefore, project, highest) = (r.ReadInt64(), r.ReadOptional(), r.ReadBoolean(), r.ReadBoolean(), r.ReadString(), r.ReadString());
        void Not(string why, bool isThere = false) => g.Line.Send(Message.Of(Say.NotWritten, w => { w.Write(isThere); w.Write(why); }));
        if (_own != null) { Not("A draft has no file."); return; }
        if (RightOf(p) != Right.Work) { Not(p.IsAgent ? $"{p.Name} may not save the project. Its changes are proposals, and who accepts them saves." : $"Changing the project of session {Name} requires full access."); return; }
        if ((wanted ?? book.Note.Path) is not { Length: > 0 } name) { Not("The project has no file yet."); return; }
        try
        {
            var path = PathOf(name);
            if (Path.GetDirectoryName(path) is not { } folder || !Directory.Exists(folder)) { Not($"Folder {Path.GetDirectoryName(path)} does not exist."); return; }
            var isOwn = string.Equals(path, book.Note.Path, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            // What is in the file has the former password, and nobody has saved it since.
            if (number < book.Note.Saved && book.Note.IsChanged) { Not("The password of the project was changed at the same time. Save it again."); return; }
            // Somebody else has saved more than that already. What is in the file now has to be the newest.
            if (number < book.Note.Saved && !isOwn || number > book.Safe) { Not("The project was saved by another member at the same time. Save it again."); return; }
            // An agent does not write over other projects, whatever it says.
            if (!isOwn && (!isReplacing || p.IsAgent) && File.Exists(path)) { Not($"File {path} already exists.", true); return; }
            string? before = null;
            if (number >= book.Note.Saved)
            {
                var data = r.ReadSome();
                if (keepsBefore && File.Exists(path)) File.Copy(path, before = KnxArchive.NameBefore(path));
                // Nobody finds half of a project there.
                var part = path + ".new";
                try { SessionBook.Write(part, data); SharedFile.Replace(path, part); }
                catch { try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } throw; }
                book.Take(data, number, book.Note with { Project = project, Path = path, IsChanged = false, Highest = highest }, _store.MostKept, Keep);
                ToAll(Message.Of(Say.Saved, w => { w.Write(p.Name); w.Write(path); w.Write(number); }), g);
            }
            g.Line.Send(Message.Of(Say.Written, w => { w.Write(path); w.Write(book.Note.Saved); w.WriteOptional(before); }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Not(e.Message); }
    }

    /// <summary>The file of a project that somebody has given a name. Without a folder it is in that of the user here.</summary>
    private static string PathOf(string name)
    {
        if (name.StartsWith("~/", StringComparison.Ordinal) || name.StartsWith("~\\", StringComparison.Ordinal)) name = name[2..];
        var path = Path.GetFullPath(name, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        return path.EndsWith(".knxproj", StringComparison.OrdinalIgnoreCase) ? path : path + ".knxproj";
    }

    private void Lock(Guest g, SessionStore.Seat p, BinaryReader r, SessionBook book)
    {
        var (turn, known) = (r.ReadInt32(), r.ReadInt64());
        if (known != book.Count) { Late(g, turn, book); return; }
        // No agent has to do with passwords.
        if (p.IsAgent || p.Right != Right.Work || _own != null) return;
        var (salt, highest, project, secret) = (r.ReadOptional(), r.ReadString(), r.ReadSome(), r.ReadSome());
        // All that was before has to be told now, for it is not there any more afterwards.
        RandomAccess.FlushToDisk(book.Written.File);
        book.Keep(book.Count);
        foreach (var one in _guests) Tell(one, book);
        var step = Entry.Of(EntryKind.Lock, DateTime.UtcNow, p.Number, p.Name, secret);
        // The others open another password with the one that they know. A first one comes as anybody can read it, for
        // nothing was sealed before. The log would have it so for as long as it is kept. So the log only says then that
        // there is a password now, and those who are here are told which. Who was away comes in again, and has to know it.
        var isFirst = book.Note.Salt == null && salt != null;
        book.Lock(project, isFirst ? step.Silent() : step, book.Note with { Salt = salt, Highest = highest }, Keep);
        foreach (var one in _guests)
        {
            if (isFirst && one.Seat!.Number != p.Number) { one.Line.Send(new(Say.Came, step.All)); one.Told++; }
            Tell(one, book);
        }
        g.Lates = 0;
        if (_first == g) GoOn();
    }

    // ------------------------------------------------------------ steps of agents

    /// <summary>
    /// Why the steps of an agent are not taken. Null when they are. What a download has left in a device has to be noted in the
    /// project, also when all other changes of the agent are proposals.
    /// </summary>
    private string? WhyNotStep(Guest g, SessionStore.Seat p, IEnumerable<Entry> steps)
    {
        if (_own != null) return g.Known == null ? $"{p.Name} is no longer in session {_own.Session}." : p.Right == Right.Work ? null : NotYours;
        // An app of an agent that a person has now.
        if (!p.IsAgent) return p.Right == Right.Work ? null : $"{p.Name} has no permission to change the project of session {Name}.";
        if (NoteOf(p) is not { } note) return $"{p.Name} is not a member of session {Name}.";
        if (MayOf(g, note).Project == Right.Work) return null;
        // What is sealed cannot be looked into here.
        if (note.HasToNote && steps.All(e => e.Kind == EntryKind.Sealed || e.Kind == EntryKind.Step && Batch.Of(e.Contents.ToArray()).IsOfLoading)) return null;
        return note.May.Project == Right.Look ? $"{p.Name} can only look in this session." : $"{p.Name} may not change the project itself. Its changes are proposals.";
    }
}
