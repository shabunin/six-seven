using System.Xml.Linq;

namespace SixSeven.Core.Sessions;

public enum EditKind : byte
{
    Attribute, Text, Insert, Remove, File,
    /// <summary>Changes nothing. It says that something was written into the device with this identifier, and where: addresses and a serial number.</summary>
    Written,
}

/// <summary>One change in the files of a project, in a form that another copy of the project can take in.</summary>
/// <param name="File">The file of the archive.</param>
/// <param name="Path">The way from the root of the document to the element: at each step its place among the elements there.</param>
/// <param name="Name">The name of an attribute.</param>
/// <param name="Value">The value of an attribute or the text of an element, null when it goes; the XML of a new element.</param>
/// <param name="Data">The contents of a whole file, null when it goes.</param>
public sealed record Edit(EditKind Kind, string File, int[] Path, string Name = "", string? Value = null, byte[]? Data = null)
{
    /// <summary>It takes the place of a value that somebody else has set at the same moment.</summary>
    internal bool IsOver { get; init; }
    /// <summary>The round that it was done in, when several things were taken back at once.</summary>
    internal int Round { get; init; }
}

/// <summary>Changes that belong together, with what the user has done.</summary>
public sealed record Batch(string Description, IReadOnlyList<Edit> Edits)
{
    /// <summary>What who has made it calls it. Each has numbers of their own.</summary>
    internal int Number { get; init; }
    /// <summary>It is not only the way back from something, or to it again.</summary>
    internal bool IsWork { get; init; } = true;
    /// <summary>What was taken back with it, and what counts again: who has made that, and the number there.</summary>
    internal IReadOnlyList<(int Person, int Number)> Back { get; init; } = [];
    internal IReadOnlyList<(int Person, int Number)> Again { get; init; } = [];

    /// <summary>What is noted in the project when a device was loaded. That is no change of the project itself.</summary>
    private static readonly HashSet<string> MarksOfLoading = ["IndividualAddressLoaded", "ApplicationProgramLoaded", "MediumConfigLoaded", "ParametersLoaded", "CommunicationPartLoaded", "LoadedImage", "CheckSums", "SerialNumber", "LastDownload"];
    /// <summary>It only notes what has become of a device that was loaded, and maybe an entry in the log of the project.</summary>
    internal bool IsOfLoading => Description.Length == 0 && Edits.Count > 0 && Edits.All(e => e.Kind switch
    {
        EditKind.Written => true,
        EditKind.Attribute => MarksOfLoading.Contains(e.Name),
        EditKind.Insert => e.Value!.StartsWith("<ProjectTrace", StringComparison.Ordinal),
        _ => false,
    });

    internal byte[] ToBytes()
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m)) Write(w);
        return m.ToArray();
    }

    internal static Batch Of(byte[] data)
    {
        using var r = new MessageReader(data);
        try { return Read(r); }
        // Numbers that cannot be.
        catch (Exception e) when (e is ArgumentException or FormatException) { throw new UnreadableException(e); }
    }

    private void Write(BinaryWriter w)
    {
        w.Write(Description);
        w.Write(Edits.Count);
        foreach (var e in Edits)
        {
            w.Write((byte)e.Kind);
            w.Write(e.File);
            w.Write7BitEncodedInt(e.Path.Length);
            foreach (var p in e.Path) w.Write7BitEncodedInt(p);
            w.Write(e.Name);
            w.WriteOptional(e.Value);
            w.WriteData(e.Data);
        }
        w.Write(Number);
        w.Write(IsWork);
        foreach (var names in new[] { Back, Again })
        {
            w.Write(names.Count);
            foreach (var (person, number) in names) { w.Write(person); w.Write(number); }
        }
        foreach (var some in new[] { Which(i => Edits[i].IsOver), Which(i => i > 0 && Edits[i].Round != Edits[i - 1].Round) })
        {
            w.Write(some.Count);
            foreach (var i in some) w.Write(i);
        }
        List<int> Which(Func<int, bool> what) => [.. Enumerable.Range(0, Edits.Count).Where(what)];
    }

    private static Batch Read(BinaryReader r)
    {
        var description = r.ReadString();
        var edits = new List<Edit>();
        for (var n = r.ReadInt32(); n > 0; n--)
        {
            var (kind, file, path) = ((EditKind)r.ReadByte(), r.ReadString(), new List<int>());
            for (var i = r.Read7BitEncodedInt(); i > 0; i--) path.Add(r.Read7BitEncodedInt());
            edits.Add(new(kind, file, [.. path], r.ReadString(), r.ReadOptional(), r.ReadData()));
            // A new element is told with all that is in it, and an attribute with its name. The outermost element of a file stays, and so does the one that all the rest is in.
            if (edits[^1] is { Kind: EditKind.Insert, Value: null } or { Kind: EditKind.Attribute, Name: "" } or { Kind: EditKind.Insert or EditKind.Text, Path: [] } or { Kind: EditKind.Remove, Path: [] or [_] }
                || kind == EditKind.File && KnxProject.IsOfProject(file)) throw new UnreadableException();
        }
        // In older versions nothing came after that.
        if (r.BaseStream.Position == r.BaseStream.Length) return new(description, edits);
        List<(int, int)> Names()
        {
            // There may be fewer than is said, so no room is made for them before.
            var names = new List<(int, int)>();
            foreach (var _ in Enumerable.Range(0, r.ReadInt32())) names.Add((r.ReadInt32(), r.ReadInt32()));
            return names;
        }
        var batch = new Batch(description, edits) { Number = r.ReadInt32(), IsWork = r.ReadBoolean(), Back = Names(), Again = Names() };
        for (var n = r.ReadInt32(); n > 0; n--) { var i = r.ReadInt32(); edits[i] = edits[i] with { IsOver = true }; }
        var (rounds, round) = (Enumerable.Range(0, r.ReadInt32()).Select(_ => r.ReadInt32()).ToHashSet(), 0);
        for (var i = 0; i < edits.Count && rounds.Count > 0; i++) edits[i] = edits[i] with { Round = rounds.Contains(i) ? ++round : round };
        return batch;
    }

    /// <summary>Does the same changes in another copy of the project. They are no part of its history.</summary>
    /// <param name="by">Who has made them.</param>
    internal Done Apply(KnxProject to, string by) => to.History.Quietly(by, () =>
    {
        var round = -1;
        foreach (var e in Edits)
        {
            if (e.Round != round) { to.History.BeginRound(); round = e.Round; }
            if (e.Kind == EditKind.Written) { to.Marks.Note(e.Name, e.Value ?? ""); continue; }
            if (e.Kind == EditKind.File)
            {
                var was = KnxProject.IsOfProducts(e.File) ? null : to.Archive.Read(e.File);
                if (e.Data == null) to.Archive.Delete(e.File); else to.Archive.Write(e.File, e.Data);
                to.History.Add("", new FileEdit(e.File, was, KnxProject.IsOfProducts(e.File) ? null : e.Data));
                continue;
            }
            var document = to.Archive.Document(e.File) ?? throw new InvalidDataException($"The file {e.File} is missing.");
            to.Watch(document);
            XElement At(ReadOnlySpan<int> path)
            {
                var n = document.Root!;
                foreach (var p in path) n = n.Elements().ElementAtOrDefault(p) ?? throw new InvalidDataException($"The element is missing in {e.File}.");
                return n;
            }
            switch (e.Kind)
            {
                case EditKind.Attribute: to.History.SetOver(At(e.Path), XName.Get(e.Name), e.Value, e.IsOver); break;
                case EditKind.Text: At(e.Path).Value = e.Value ?? ""; break;
                case EditKind.Remove: At(e.Path).Remove(); break;
                case EditKind.Insert:
                    var made = XElement.Parse(e.Value!, LoadOptions.PreserveWhitespace);
                    // The document says it already; here it stands only because the text has to be complete.
                    if (made.Name.Namespace == document.Root!.Name.Namespace) made.Attributes("xmlns").Remove();
                    made = Former(to, made);
                    var parent = At(e.Path.AsSpan(..^1));
                    if (parent.Elements().ElementAtOrDefault(e.Path[^1]) is { } next) next.AddBeforeSelf(made); else parent.Add(made);
                    break;
            }
        }
    });

    /// <summary>What was here before and comes back stays the same element, so that all that refers to it goes on with it. It is made like the one that comes.</summary>
    private static XElement Former(KnxProject to, XElement made)
    {
        // What was taken from another project may have the same identifier, and is something else.
        var was = (string?)made.Attribute("Id") is { } id && to.Removed(id) is { Document: null } e && e.Name == made.Name && (string?)e.Attribute("Puid") == (string?)made.Attribute("Puid") ? e : made;
        if (was.Parent != null && was != made) was.Remove();
        return Become(to, was, made);
    }

    private static XElement Become(KnxProject to, XElement was, XElement made)
    {
        if (was != made)
        {
            if (ProjectParts.IsSame(was, made)) return was;
            foreach (var a in was.Attributes().ToList()) if (made.Attribute(a.Name) == null) a.Remove();
            foreach (var a in made.Attributes()) if ((string?)was.Attribute(a.Name) != a.Value) was.SetAttributeValue(a.Name, a.Value);
        }
        if (!made.HasElements) { if (was.HasElements || was.Value != made.Value) was.Value = made.Value; return was; }
        var parts = made.Elements().Select(p => p.Attribute("Id") != null || was == made || ProjectParts.Find(was, p) is not { } same ? Former(to, p) : Become(to, same, p)).ToList();
        // What has a parent would be copied.
        made.RemoveNodes();
        was.RemoveNodes();
        was.Add(parts);
        return was;
    }
}

/// <summary>Notes every change of a project for other copies of it.</summary>
internal sealed class ChangeFeed
{
    private readonly KnxProject _file;
    private readonly List<Edit> _edits = [];
    private readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);

    public ChangeFeed(KnxProject file)
    {
        _file = file;
        file.History.IsFollowed = true;
        file.History.Edited += Edited;
        file.History.Settled += Settled;
        file.History.Discarded += Clear;
        file.Archive.Replaced += Replaced;
        file.Marks.Written += Written;
    }

    /// <summary>Raised with the changes of each step, and how it can be turned back.</summary>
    public event Action<Batch, HistoryMove>? Changed;

    public void Stop()
    {
        _file.History.IsFollowed = false;
        _file.History.Edited -= Edited;
        _file.History.Settled -= Settled;
        _file.History.Discarded -= Clear;
        _file.Archive.Replaced -= Replaced;
        _file.Marks.Written -= Written;
    }

    /// <summary>Does something that the others know already.</summary>
    public void Unseen(Action work)
    {
        _file.History.IsFollowed = false;
        try { work(); } finally { _file.History.IsFollowed = true; }
    }

    /// <summary>Does something once more, and tells what it has come to now.</summary>
    public Batch Again(HistoryMove move)
    {
        Clear();
        move.Again();
        return Take(move.Description);
    }

    private void Clear() { _edits.Clear(); _files.Clear(); }

    private Batch Take(string description)
    {
        // A file that was replaced goes as a whole, with what has changed in it since. Files come first, for elements may refer to them.
        var round = _edits.FirstOrDefault()?.Round ?? 0;
        var edits = _files.Select(f => new Edit(EditKind.File, f, [], Data: _file.Archive.Read(f)) { Round = round }).Concat(_edits.Where(e => !_files.Contains(e.File))).ToList();
        Clear();
        return new(description, edits);
    }

    private void Settled(HistoryMove move)
    {
        var batch = Take(move.Description);
        if (batch.Edits.Count > 0) Changed?.Invoke(batch, move);
    }

    private void Replaced(string name, XDocument? old) { if (_file.History.IsFollowed) _files.Add(name); }

    private void Written(string device, string places) { if (_file.History.IsFollowed) Add(new(EditKind.Written, "", [], device, places)); }
    private void Add(Edit edit) => _edits.Add(edit with { Round = _file.History.Round });

    private static int[] Path(XElement e, params ReadOnlySpan<int> last)
    {
        var path = new Stack<int>();
        foreach (var l in last) path.Push(l);
        for (var n = e; n.Parent != null; n = n.Parent) path.Push(n.ElementsBeforeSelf().Count());
        return [.. path];
    }

    private void Edited(XObject x, XElement? around, XObjectChange change)
    {
        if (!_file.History.IsFollowed || around?.Document is not { } d || _file.Archive.NameOf(d) is not { } file) return;
        switch (x)
        {
            case XAttribute a: Add(new(EditKind.Attribute, file, Path(around), a.Name.ToString(), change == XObjectChange.Remove ? null : a.Value) { IsOver = _file.History.IsOver }); break;
            case XText when !around.HasElements: Add(new(EditKind.Text, file, Path(around), Value: around.Value)); break;
            case XElement when change == XObjectChange.Remove: Add(new(EditKind.Remove, file, Path(around, _file.History.RemovedAt))); break;
            case XElement e when change == XObjectChange.Add: Add(new(EditKind.Insert, file, Path(e), Value: e.ToString(SaveOptions.DisableFormatting))); break;
        }
    }
}
