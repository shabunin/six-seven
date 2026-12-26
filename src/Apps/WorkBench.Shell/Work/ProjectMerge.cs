using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>What becomes of a difference.</summary>
internal enum MergeTake
{
    /// <summary>It becomes as it is in the split project.</summary>
    Theirs,
    /// <summary>What only the split project has changed is taken, and what both have changed stays as it is here.</summary>
    Ours,
    Nothing,
}

internal enum MergeKind { New, Changed, Gone, Back }

internal sealed record MergeChoice(string Text, MergeTake Take);

/// <summary>What both states of a project were before they went different ways.</summary>
/// <param name="Data">The element Project as it was then. It is changed here, so nobody else can use it.</param>
/// <param name="HashOf">Tells what was in the file of an identifier.</param>
/// <param name="Mark">Under this number the project keeps what was taken over until now.</param>
internal sealed record MergeBase(XElement Data, Func<string, string?> HashOf, Guid Mark)
{
    /// <summary>What new things of the other one are called here since something was taken over before. They are not new any more.</summary>
    public IReadOnlyDictionary<string, string> Names { get; init; } = new Dictionary<string, string>();
    /// <summary>The other one as it was then, the last time first. Whatever was taken is compared with that, and not with the beginning.</summary>
    public IReadOnlyList<(KnxProject Project, TakenTime Time)> Then { get; init; } = [];
    /// <summary>The identifiers of the parts that somebody else was to work on. Null when that was not said.</summary>
    public IReadOnlyList<string>? Parts { get; init; }
    /// <summary>What was known of the project itself. Null when that is not compared.</summary>
    public XElement? Information { get; init; }
}

/// <summary>A thing that is not the same in the split project, and what to do about it.</summary>
internal sealed class MergeItem(string id, MergeKind kind, string name, bool? isInPart) : INotifyPropertyChanged
{
    private MergeChoice? _choice;
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; } = id;
    public MergeKind Kind { get; } = kind;
    public string Name { get; } = name;
    /// <summary>Whether it is in the part that the project was split for. Null when that is not known.</summary>
    public bool? IsInPart { get; } = isInPart;
    public string What => Kind switch { MergeKind.New => "New", MergeKind.Gone => "Deleted", MergeKind.Back => "Changed", _ => "Changed" };
    public string Part => IsInPart switch { true => "Yes", false => "No", _ => "" };
    /// <summary>What has happened to it in this project.</summary>
    public string Here { get; internal set; } = "";
    public bool IsConflict { get; internal set; }
    public List<string> Details { get; } = [];
    public string Summary => string.Join("; ", Details);
    /// <summary>Of a script, its code; when there is one here too, the lines that are different. Null for everything else.</summary>
    public string? Code { get; internal set; }
    public IReadOnlyList<MergeChoice> Choices { get; internal set; } = [];
    public MergeChoice? Choice { get => _choice; set { if (value == null || value == _choice) return; _choice = value; PropertyChanged?.Invoke(this, new(nameof(Choice))); } }
    public MergeTake Take { get => Choice?.Take ?? MergeTake.Nothing; set => Choice = Choices.FirstOrDefault(c => c.Take == value) ?? Choice; }

    /// <summary>What lies in it and goes the same way.</summary>
    internal List<string> With { get; } = [];
    internal List<MergeEdit> Edits { get; } = [];
    /// <summary>The program is another one, so that its settings can only be taken as a whole.</summary>
    internal bool IsWhole { get; set; }
    /// <summary>Another group address that has the same address here.</summary>
    internal string? Rival { get; set; }
    /// <summary>The identifier that it has where it comes from.</summary>
    internal string Origin { get; set; } = id;
    /// <summary>Stands for all that comes with it, also for what the details do not tell.</summary>
    internal string Print { get; set; } = "";
}

/// <summary>A single difference within a thing.</summary>
/// <param name="Part">Where it is in the split project; for something that is not there any more, where it was before.</param>
/// <param name="Attribute">The value that is different, null for the whole part.</param>
/// <param name="IsQuiet">Nobody needs to know of it.</param>
internal sealed record MergeEdit(ProjectPart Part, string? Attribute, bool IsGone, bool IsConflict, bool IsQuiet);

/// <summary>
/// Brings the work in a split project back, or in a draft. Three states are compared: this project, the other one, and
/// what both were when it was made. What only one of them has changed needs no question.
/// </summary>
internal sealed class ProjectMerge
{
    private const int MostDetails = 40;
    // They change along with everything else.
    private static readonly HashSet<string> Quiet = ["LastModified", "Puid", "LastUsedPuid", "LastUsedAPDULength", "ReadMaxAPDULength", "ReadMaxRoutingAPDULength", "IsActivityCalculated"];
    // What the devices have, not what they are to have.
    private static readonly HashSet<string> Marks = ["ApplicationProgramLoaded", "CommunicationPartLoaded", "IndividualAddressLoaded", "MediumConfigLoaded", "ParametersLoaded"];

    private readonly KnxProject _theirs;
    private readonly ProjectWorkspace _model;
    private readonly ProjectState _before, _here;
    private readonly ProjectState _there;
    /// <summary>For each identifier that has another name now: which file has the data that belong to it.</summary>
    private readonly Dictionary<string, string> _files = [], _filesBefore = [];
    /// <summary>What the new things of the split project are called here, by their names there.</summary>
    private readonly Dictionary<string, string> _names = [];
    private readonly Dictionary<string, MergeItem> _byId = [];

    /// <param name="theirs">The split project. It is changed in memory, so nobody may save it afterwards.</param>
    /// <exception cref="ValueException">The two do not belong together.</exception>
    public ProjectMerge(ProjectWorkspace model, KnxProject theirs) : this(model, theirs, BaseOf(ProjectSplit.NoteOf(theirs), model.File))
    {
        Note = ProjectSplit.NoteOf(theirs);
        Name = theirs.Name;
        About = Note is { } n ? $"“{Name}” was split from “{n.Master}” by {n.User} on {n.Time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}, to work on: {n.PartNames}."
            : $"“{Name}” is a copy of this project and does not tell when it was made. So nobody knows which side has changed something, and nothing is taken unless you choose it.";
        Step = $"Merge {Name}";
    }

    /// <param name="draft">It is changed in memory too.</param>
    public ProjectMerge(ProjectWorkspace model, DraftCopy draft) : this(model, draft.Now, BaseOf(draft, model.File))
    {
        (Draft, _steps) = (draft.Draft, draft.Steps);
        Name = Draft.About;
        About = $"{(Draft.IsOfAgent ? $"{Draft.By} proposes “{Name}”. It was begun on" : $"“{Name}” was begun by {Draft.By} on")} {Draft.Started.ToString("g", CultureInfo.CurrentCulture)}, as a copy of this project.{(Draft.Words.Length > 0 ? $"\n{Draft.Words}" : "")}";
        Step = $"{(Draft.IsOfAgent ? "Accept" : "Take over")} “{Name}” of {Draft.By}";
    }

    private ProjectMerge(ProjectWorkspace model, KnxProject theirs, MergeBase? from)
    {
        (_model, _theirs, Base) = (model, theirs, from);
        if (theirs.Id != model.File.Id) throw new ValueException($"“{theirs.Name}” was not split from this project.");
        if (ProjectSplit.IsSplit(model.File)) throw new ValueException("This is a split project itself. Open the project that it was split from, and merge it there.");
        if (theirs.Ns != model.File.Ns) throw new ValueException("The two files are of different versions of the format. Save both with the same program first.");
        XElement? Itself(KnxProject of) => from?.Information == null ? null : of.Information;
        _here = new(model.File.Data, id => HashIn(model.File, id), Itself(model.File));
        // A copy that knows nothing of a split can only be compared with what is here.
        Rename(from?.Data);
        _before = from == null ? _here : new(from.Data, id => from.HashOf(_filesBefore.GetValueOrDefault(id, id)), from.Information);
        // What was left out the last time is as it was the time before.
        foreach (var (project, time) in (from?.Then ?? []).Reverse()) _before = new(new(project.Data, id => HashIn(project, _filesThen[project].GetValueOrDefault(id, id)), Itself(project)), _before, time.Left.Select(id => _names.GetValueOrDefault(id, id)).ToHashSet());
        _there = new(theirs.Data, id => HashIn(theirs, _files.GetValueOrDefault(id, id)), Itself(theirs));
        Compare();
        var origins = Origins();
        foreach (var i in _items) (i.Origin, i.Print) = (origins.GetValueOrDefault(i.Id, i.Id), PrintOf(i, origins));
        foreach (var i in _items) { i.Choices = ChoicesOf(i); i.Take = from == null ? MergeTake.Nothing : !i.IsConflict || i.IsInPart == true || i.Rival != null ? MergeTake.Theirs : i.Choices.Any(c => c.Take == MergeTake.Ours) ? MergeTake.Ours : MergeTake.Nothing; }
    }

    private static MergeBase? BaseOf(SplitNote? note, KnxProject here) => note == null ? null
        : new(note.Before(), id => note.Files.GetValueOrDefault(id), note.Cookie) { Parts = note.Parts, Names = ProjectSplit.Merged(here, note.Cookie) };

    private static MergeBase BaseOf(DraftCopy draft, KnxProject here)
    {
        var start = new MergeBase(draft.Before.Data, id => HashIn(draft.Before, id), NumberOf(draft.Draft)) { Information = draft.Before.Information };
        if (ProjectSplit.TakenOf(here, start.Mark) is not { } note) return start;
        var then = draft.Then.Zip(note.Times).ToList();
        foreach (var (project, time) in then) Without(project, time);
        return start with { Names = note.Names, Then = then };
    }

    /// <summary>Takes out what was not taken because it refers to something that was left out. So it is offered again too.</summary>
    private static void Without(KnxProject project, TakenTime time)
    {
        foreach (var of in time.Without.Select(w => w.Split(' ')).Where(w => w.Length == 2).GroupBy(w => w[0], w => w[1]))
        {
            if (project.Find(of.Key) is not { } thing) continue;
            var left = of.ToHashSet();
            bool IsLeft(string? id) => id != null && left.Contains(Short(id));
            foreach (var e in thing.Descendants().Where(e => ProjectState.ThingOf(e) == thing).ToList())
            {
                if ((string?)e.Attribute("Links") is { } links) e.SetAttributeValue("Links", string.Join(' ', links.Split(' ').Where(l => !IsLeft(l))) is { Length: > 0 } rest ? rest : null);
                else if (IsLeft(ReferenceOf(e))) e.Remove();
            }
        }
    }

    /// <summary>What an element refers to when it is there only for that.</summary>
    private static string? ReferenceOf(XElement e) => (e.Name.LocalName is "DeviceInstanceRef" or "GroupAddressRef" ? (string?)e.Attribute("RefId") : null) ?? (string?)e.Attribute("GroupAddressRefId");

    /// <summary>How many steps a draft had each time that something was taken over from it, the last time first.</summary>
    public static IReadOnlyList<long> StepsTaken(KnxProject here, Draft draft) => ProjectSplit.TakenOf(here, NumberOf(draft))?.Times.Select(t => t.Steps).ToList() ?? [];
    private readonly long _steps;
    /// <summary>What is taken without something that it refers to: the one, a space, and the other.</summary>
    private readonly List<string> _without = [];
    private readonly Dictionary<KnxProject, Dictionary<string, string>> _filesThen = [];

    /// <summary>A number that only this draft has.</summary>
    private static Guid NumberOf(Draft d) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{d.Name} {d.Begun}")).AsSpan(0, 16));

    /// <summary>Where something lies in the archive that belongs to an identifier.</summary>
    private static string FileOf(KnxProject p, string id) => id.StartsWith(ProjectState.UserFiles, StringComparison.Ordinal) ? $"{p.Id}/{id}" : p.BinaryFile(id);
    private static string? HashIn(KnxProject p, string id) => p.Archive.Read(FileOf(p, id)) is { } data ? ProjectSplit.HashOf(data) : null;

    /// <summary>What new things are called where they come from, by their names here.</summary>
    private Dictionary<string, string> Origins() => _names.GroupBy(n => n.Value).ToDictionary(n => n.Key, n => n.First().Key);

    private readonly List<MergeItem> _items = [];
    public IReadOnlyList<MergeItem> Items => _items;
    /// <summary>What both were before. Null when that is not known.</summary>
    public MergeBase? Base { get; }
    /// <summary>What the file says about its split, null when it is only a copy of the project, or a draft.</summary>
    public SplitNote? Note { get; }
    /// <summary>The draft that is taken over. Null for a file.</summary>
    public Draft? Draft { get; }
    public string Name { get; } = "";
    /// <summary>Where it comes from, in whole sentences.</summary>
    public string About { get; } = "";
    /// <summary>What it is called as a step.</summary>
    public string Step { get; } = "";

    /// <summary>Takes over what was chosen when both were compared before.</summary>
    /// <returns>True when nothing is different now, so that nobody has to look at it once more.</returns>
    public bool Follow(ProjectMerge before)
    {
        static (MergeKind, string) Key(MergeItem i) => (i.Kind, i.Origin);
        var known = before._items.ToDictionary(Key);
        var isSame = _items.Count == known.Count;
        foreach (var i in _items)
            if (known.TryGetValue(Key(i), out var old) && (old.Name, old.IsConflict, old.Here, old.Summary, old.Code, old.Print) == (i.Name, i.IsConflict, i.Here, i.Summary, i.Code, i.Print)) i.Take = old.Take;
            else isSame = false;
        return isSame;
    }

    /// <summary>Is the same only when all is the same that would be taken. Otherwise something would come that nobody has seen.</summary>
    /// <param name="names">What new things are called there. Here they are called as there was room for them, and that may be something else each time.</param>
    private string PrintOf(MergeItem i, Dictionary<string, string> names)
    {
        var parts = i.Kind switch
        {
            MergeKind.New or MergeKind.Back => i.With.Prepend(i.Id).Select(id => _there[id]).OfType<ProjectThing>().SelectMany(t => t.Parts.Values),
            MergeKind.Changed => i.Edits.Where(e => !e.IsQuiet).Select(e => e.Part).Distinct(),
            _ => [],
        };
        var all = new XElement("All", parts.Select(p => new XElement("Part", p.Values.Where(v => !Quiet.Contains(v.Key) && !IsState(v.Key)).Select(v => v.Key switch
        {
            "" => (XObject)new XText(v.Value),
            ProjectState.FileHash => new XAttribute("File", v.Value),
            ProjectState.Above => new XAttribute("AboveId", v.Value.Split('|')[0]),
            _ => new XAttribute(v.Key, v.Value),
        }))));
        Rename(all, names, []);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString(SaveOptions.DisableFormatting))));
    }

    /// <summary>What is taken over and what is not, for whoever has made it.</summary>
    public string Told
    {
        get
        {
            const int Most = 10;
            static string Names(List<MergeItem> of) => string.Join(", ", of.Take(Most).Select(i => $"{i.Name}{i.Kind switch { MergeKind.New => " (new)", MergeKind.Gone => " (deleted)", _ => "" }}")) + (of.Count > Most ? $" and {of.Count - Most} more" : "");
            var (left, partly) = (_items.Where(i => i.Take == MergeTake.Nothing).ToList(), _items.Where(i => i is { Take: MergeTake.Ours, Rival: null }).ToList());
            var text = left.Count > 0 ? $"{_items.Count - left.Count} of {_items.Count} changes. Not taken: {Names(left)}." : _items.Count == 1 ? "its only change." : $"all {_items.Count} changes.";
            return partly.Count == 0 ? text : $"{text} Taken only as far as the project had not been changed there too: {Names(partly)}.";
        }
    }

    private MergeChoice[] ChoicesOf(MergeItem i) => i switch
    {
        // Whoever looks at a draft of an agent does not think of two sides.
        { Rival: null, IsConflict: true, IsWhole: false, Kind: MergeKind.Changed } when Base is { Parts: null } => [new("Take", MergeTake.Theirs), new("Take, but not over ours", MergeTake.Ours), new("Leave out", MergeTake.Nothing)],
        { Rival: null, Kind: MergeKind.Changed } when Base is { Parts: null } => [new("Take", MergeTake.Theirs), new("Leave out", MergeTake.Nothing)],
        { Rival: not null } => [new("Take, with a free address", MergeTake.Theirs), new("Use the one that is here", MergeTake.Ours), new("Leave out", MergeTake.Nothing)],
        { Kind: MergeKind.New } => [new("Take", MergeTake.Theirs), new("Leave out", MergeTake.Nothing)],
        { Kind: MergeKind.Gone } => [new("Delete", MergeTake.Theirs), new("Keep", MergeTake.Nothing)],
        { Kind: MergeKind.Back } => [new("Bring back", MergeTake.Theirs), new("Leave deleted", MergeTake.Nothing)],
        { IsConflict: true, IsWhole: false } => [new("Take", MergeTake.Theirs), new("Take, but ours first", MergeTake.Ours), new("Keep ours", MergeTake.Nothing)],
        _ => [new("Take", MergeTake.Theirs), new("Keep ours", MergeTake.Nothing)],
    };

    // ------------------------------------------------------------ names

    private static string Short(string id) => id[(id.IndexOf('_') + 1)..];

    /// <summary>
    /// Both files have counted on from the same number, so new things of both have the same identifiers. Those of the
    /// split project get others, unless they are the same thing.
    /// </summary>
    private void Rename(XElement? before)
    {
        // What the project says of itself may name things too.
        void There(Dictionary<string, string> names)
        {
            Rename(_theirs.Data, names, _files);
            if (Base?.Information != null) Rename(_theirs.Information, names, []);
            foreach (var (then, _) in Base?.Then ?? [])
            {
                if (!_filesThen.TryGetValue(then, out var files)) _filesThen[then] = files = [];
                Rename(then.Data, names, files);
                Rename(then.Information, names, []);
            }
        }
        static IEnumerable<string> IdsOf(XElement of) => of.DescendantsAndSelf().Select(e => (string?)e.Attribute("Id")).OfType<string>();
        var id = _theirs.Id + "-";
        var last = new Dictionary<string, int>();
        var taken = IdsOf(before ?? _model.File.Data).Concat(IdsOf(_model.File.Data)).Concat(IdsOf(_theirs.Data)).ToHashSet();
        var renewed = new HashSet<string>();
        if (before != null)
        {
            // An identifier that has become free may be that of something else now, here or there.
            var here = Others(before, _model.File.Data).ToDictionary(i => i, Free);
            Rename(before, here, _filesBefore);
            if (Base?.Information is { } said) Rename(said, here, []);
            There(here);
            renewed = [.. Others(before, _theirs.Data)];
        }
        var known = IdsOf(before ?? _model.File.Data).ToHashSet();
        var own = IdsOf(_model.File.Data).Concat(known).ToHashSet();
        var things = new ProjectState(_theirs.Data, _ => null).All.ToDictionary(t => t.Xml);
        var merged = Base?.Names ?? new Dictionary<string, string>();

        foreach (var e in _theirs.Data.Descendants().ToList())
        {
            if ((string?)e.Attribute("Id") is not { } name || known.Contains(name) && !renewed.Contains(name) || !name.StartsWith(id, StringComparison.Ordinal)) continue;
            // What an app keeps with a device is named after the device.
            if (e.Name.LocalName == "BinaryData" || name.Count(c => c == '_') != 1) continue;
            _names[name] = merged.TryGetValue(name, out var now) && _here[now] != null ? now : things.TryGetValue(e, out var t) && SameHere(t, known) is { } same ? same : own.Contains(name) ? Free(name) : name;
        }
        // What has gone there since it was taken over is still here, with the name that it got.
        foreach (var (name, now) in merged) if (_here[now] != null) _names.TryAdd(name, now);
        There(_names);

        string Free(string name)
        {
            var stem = name[..(name.LastIndexOf('-') + 1)];
            if (!last.TryGetValue(stem, out var n))
                foreach (var t in taken) if (t.StartsWith(stem, StringComparison.Ordinal) && int.TryParse(t.AsSpan(stem.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var k)) n = Math.Max(n, k);
            last[stem] = ++n;
            return stem + n.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>The identifiers that stand for something else in another state. The number of a thing is never used twice, so it tells.</summary>
    private static List<string> Others(XElement before, XElement now)
    {
        static Dictionary<string, string> Numbers(XElement of) => of.Descendants().Where(e => ProjectState.IsThing(e) && e.Attribute("Puid") != null).DistinctBy(e => (string)e.Attribute("Id")!).ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Puid")!);
        var (a, b) = (Numbers(before), Numbers(now));
        var common = a.Keys.Where(b.ContainsKey).ToList();
        var different = common.Where(i => a[i] != b[i]).ToList();
        // When most of them are different, a program has given all of them new numbers.
        return different.Count * 2 > common.Count ? [] : different;
    }

    /// <summary>The same new thing in this project: with the same address and name at the same place.</summary>
    private string? SameHere(ProjectThing t, HashSet<string> known)
    {
        if (t.Kind is "DeviceInstance" or "Segment" || t.Parent is not { } parent) return null;
        string? Of(ProjectThing x, string name) => x.Parts[""].Values.GetValueOrDefault(name);
        var above = _names.GetValueOrDefault(parent.Id, parent.Id);
        string[] same = t.Kind == "GroupRange" ? ["RangeStart", "RangeEnd"] : ["Address", "Name", "Type"];
        return _here.All.FirstOrDefault(h => h.Kind == t.Kind && !known.Contains(h.Id) && h.Parent?.Id == above && h.Place == t.Place && same.All(a => Of(h, a) == Of(t, a)))?.Id;
    }

    /// <summary>Gives things other identifiers, wherever they are told.</summary>
    /// <param name="files">Notes how the files are called in which the data of apps are.</param>
    private static void Rename(XElement data, Dictionary<string, string> names, Dictionary<string, string> files)
    {
        if (names.All(n => n.Key == n.Value)) return;
        var all = names.Concat(names.Select(n => KeyValuePair.Create(Short(n.Key), Short(n.Value)))).ToDictionary();
        foreach (var a in data.Descendants().Attributes().ToList())
            switch (a.Name.LocalName)
            {
                case "Links":
                    var links = a.Value.Split(' ');
                    if (links.Any(all.ContainsKey)) a.Value = string.Join(' ', links.Select(l => all.GetValueOrDefault(l, l)));
                    break;
                case "Id" when a.Value.IndexOf('_') is var i and > 0 && a.Value.IndexOf('_', i + 1) is var j and > 0 && names.TryGetValue(a.Value[..j], out var device):
                    var now = device + a.Value[j..];
                    files[now] = files.GetValueOrDefault(a.Value, a.Value);
                    a.Value = now;
                    break;
                case var name when (name.EndsWith("Id", StringComparison.Ordinal) || name.StartsWith("Default", StringComparison.Ordinal) || name == "ObjectPath") && all.TryGetValue(a.Value, out var other):
                    a.Value = other;
                    break;
            }
    }

    // ------------------------------------------------------------ comparing

    private static bool IsState(string attribute) => Marks.Contains(attribute) || attribute is "LastDownload" or "LoadedImage" or "CheckSums" or "SequenceNumber" || attribute.StartsWith("Loaded", StringComparison.Ordinal);

    private void Compare()
    {
        var parts = PartIds();
        bool? IsIn(string id) => Base?.Parts == null ? null : parts.Contains(id);
        foreach (var t in _there.All)
        {
            var (b, h) = (_before[t.Id], _here[t.Id]);
            if (h == null && b == null) New(t);
            else if (h == null) WasDeleted(t, b!);
            else Changed(t, b, h);
        }
        foreach (var b in _before.All)
        {
            if (_there[b.Id] != null || _here[b.Id] is not { } h) continue;
            var isOurs = Edits(h, b, b).Any(e => !e.IsQuiet) || h.Self().Any(x => _before[x.Id] == null);
            if (b.Parent != null && _byId.TryGetValue(b.Parent.Id, out var above) && above.Kind == MergeKind.Gone)
            {
                Fold(above, h);
                if (isOurs) Conflict(above, "Something in it was changed here");
                continue;
            }
            var item = Add(b.Id, MergeKind.Gone, _model.File.Tracing.NameOf(h.Xml), IsIn(b.Id));
            item.Code = ProjectScripts.Of(h.Xml)?.Code;
            if (isOurs) Conflict(item, "Changed here");
        }

        void New(ProjectThing t)
        {
            var rival = t.Kind == "GroupAddress" && t.Xml.Attribute("Address")?.Value is { } a ? _here.All.FirstOrDefault(x => x.Kind == t.Kind && (string?)x.Xml.Attribute("Address") == a) : null;
            if (rival == null && t.Parent != null && _byId.TryGetValue(t.Parent.Id, out var above) && above.Kind is MergeKind.New or MergeKind.Back) { Fold(above, t); return; }
            var item = Add(t.Id, MergeKind.New, _theirs.Tracing.NameOf(t.Xml), IsIn(t.Id));
            if (ProjectScripts.Of(t.Xml) is { } script)
            {
                item.Code = script.Code;
                item.Details.Add(LineDifference.Of("", script.Code).More is var n && n == 1 ? "1 line" : $"{n} lines");
            }
            if (rival == null) return;
            item.Rival = rival.Id;
            Conflict(item, $"The address belongs to “{(string?)rival.Xml.Attribute("Name")}” here");
        }

        void WasDeleted(ProjectThing t, ProjectThing b)
        {
            if (t.Parent != null && _byId.TryGetValue(t.Parent.Id, out var above) && above.Kind == MergeKind.Back) { Fold(above, t); return; }
            var edits = Edits(t, b, b);
            if (edits.All(e => e.IsQuiet) && !t.Self().Skip(1).Any(x => _before[x.Id] == null)) return;
            var item = Add(t.Id, MergeKind.Back, _theirs.Tracing.NameOf(t.Xml), IsIn(t.Id));
            Tell(item, edits, t, null);
            item.Code = ProjectScripts.Of(t.Xml)?.Code;
            Conflict(item, "Deleted here");
        }

        void Changed(ProjectThing t, ProjectThing? b, ProjectThing h)
        {
            var edits = Edits(t, b, h);
            var isLoaded = t.Kind == "DeviceInstance" && b != null && StateOf(t) != StateOf(b) && StateOf(t) != StateOf(h);
            if (edits.All(e => e.IsQuiet) && !isLoaded) return;
            var item = Add(t.Id, MergeKind.Changed, _theirs.Tracing.NameOf(t.Xml), IsIn(t.Id));
            var ours = b == null ? [] : Edits(h, b, b);
            if (ours.Any(e => !e.IsQuiet)) item.Here = "Changed too";
            string? Program(ProjectThing? x) => (string?)x?.Xml.Attribute("Hardware2ProgramRefId");
            item.IsWhole = item.Here.Length > 0 && (Program(t) != Program(h) || Program(b) != Program(h));
            item.Edits.AddRange(edits);
            Tell(item, edits, t, h);
            if (ProjectScripts.Of(t.Xml) is { } script && ProjectScripts.Of(h.Xml) is { } own) item.Code = LineDifference.Of(own.Code, script.Code).Text;
            if (isLoaded) item.Details.Add("Loaded into the device");
            if (item.IsWhole) Conflict(item, "Changed too, with another program");
            else if (edits.Any(e => e.IsConflict)) Conflict(item, b == null ? "Different" : "The same was changed");
        }

        void Fold(MergeItem above, ProjectThing t)
        {
            above.With.Add(t.Id);
            _byId[t.Id] = above;
            var n = above.With.Count(w => (_there[w] ?? _here[w])?.Kind == "DeviceInstance");
            above.Details.Clear();
            above.Details.Add(n > 0 ? $"With {n} {(n == 1 ? "device" : "devices")}" : $"With {above.With.Count} more in it");
        }

        MergeItem Add(string id, MergeKind kind, string name, bool? isIn)
        {
            var item = new MergeItem(id, kind, name, isIn);
            _items.Add(item);
            return _byId[id] = item;
        }

        static void Conflict(MergeItem item, string why) => (item.IsConflict, item.Here) = (true, why);
    }

    /// <summary>Everything in the parts that the project was split for: also the devices that are only named there.</summary>
    private HashSet<string> PartIds()
    {
        var all = new HashSet<string>();
        foreach (var state in new[] { _before, _there })
            foreach (var part in Base?.Parts ?? [])
                foreach (var t in state[part]?.Self() ?? [])
                {
                    all.Add(t.Id);
                    all.UnionWith(t.Parts.Values.Where(p => p.Xml.Name.LocalName == "DeviceInstanceRef").Select(p => p.Values.GetValueOrDefault("RefId")).OfType<string>());
                }
        return all;
    }

    private static string StateOf(ProjectThing t) => string.Join("|", t.Parts.Values.Where(p => p.Path is "" or "/Security").SelectMany(p => p.Values).Where(v => IsState(v.Key)).OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={v.Value}"));

    /// <summary>What a state has otherwise than the one before, and whether it goes against a third one.</summary>
    private static List<MergeEdit> Edits(ProjectThing now, ProjectThing? before, ProjectThing here)
    {
        var all = new List<MergeEdit>();
        foreach (var (path, part) in now.Parts)
        {
            var (b, h) = (before?.Parts.GetValueOrDefault(path), here.Parts.GetValueOrDefault(path));
            // It is new, or it was deleted here.
            if (h == null) { if (b == null || !Same(part, b)) all.Add(new(part, null, false, b != null, false)); continue; }
            foreach (var name in part.Values.Keys.Union(b?.Values.Keys ?? []))
            {
                if (IsState(name)) continue;
                var (vt, vb, vh) = (part.Values.GetValueOrDefault(name), b?.Values.GetValueOrDefault(name), h.Values.GetValueOrDefault(name));
                if (vt == vh || vt == vb) continue;
                all.Add(new(part, name, vt == null, vh != vb && !Quiet.Contains(name), Quiet.Contains(name)));
            }
        }
        foreach (var (path, b) in before?.Parts ?? [])
            if (!now.Parts.ContainsKey(path) && here.Parts.GetValueOrDefault(path) is { } h) all.Add(new(b, null, true, !Same(h, b), false));
        return all;
    }

    private static bool Same(ProjectPart a, ProjectPart b) => a.Values.Keys.Union(b.Values.Keys).All(n => IsState(n) || Quiet.Contains(n) || a.Values.GetValueOrDefault(n) == b.Values.GetValueOrDefault(n));

    // ------------------------------------------------------------ words

    private void Tell(MergeItem item, List<MergeEdit> edits, ProjectThing there, ProjectThing? here)
    {
        var all = new List<string>();
        foreach (var e in edits.Where(e => !e.IsQuiet).OrderByDescending(e => e.IsConflict))
        {
            var text = e switch
            {
                { Attribute: ProjectState.Above } => $"Moved to {(there.Parent is { } p ? _theirs.Tracing.NameOf(p.Xml) : "another place")}",
                { Attribute: ProjectState.FileHash } => "Data of an app",
                { Attribute: "" } when here != null && ProjectScripts.Of(there.Xml) is { } script && ProjectScripts.Of(here.Xml) is { } own => LineDifference.Of(own.Code, script.Code).Words,
                { Attribute: { } name } => _theirs.Tracing.Said(there.Xml, e.Part.Xml, name),
                { IsGone: true } => $"Without: {Whole(_theirs, there.Xml, e.Part, true)}",
                _ => Whole(_theirs, there.Xml, e.Part, false),
            };
            if (text.Length == 0) continue;
            if (e.IsConflict && here != null)
                text += here.Parts.GetValueOrDefault(e.Part.Path) is not { } own ? " (deleted here)" : e.Attribute is null or ProjectState.FileHash or "" ? " (changed here)"
                    : e.Attribute == ProjectState.Above ? $" (here: {(here.Parent is { } at ? _model.File.Tracing.NameOf(at.Xml) : "another place")})" : $" (here: {_model.File.Tracing.Said(here.Xml, own.Xml, e.Attribute)})";
            all.Add(text);
        }
        var different = all.Distinct().ToList();
        item.Details.AddRange(different.Take(MostDetails));
        if (different.Count > MostDetails) item.Details.Add($"and {different.Count - MostDetails} more");
    }

    /// <summary>A part in words: what it refers to, or its values.</summary>
    private string Whole(KnxProject file, XElement owner, ProjectPart part, bool isGone)
    {
        if (part.Xml.Name.LocalName is "DeviceInstanceRef" or "GroupAddressRef" && (file.Find(part.Values.GetValueOrDefault("RefId")) ?? _model.File.Find(part.Values.GetValueOrDefault("RefId"))) is { } named) return (named.Document == file.Data.Document ? file : _model.File).Tracing.NameOf(named);
        if (isGone && part.Xml.Name.LocalName is "ParameterInstanceRef" or "ComObjectInstanceRef") return part.Xml.Name.LocalName == "ParameterInstanceRef" ? "a value of a parameter" : "settings of an object";
        return string.Join("; ", part.Values.Keys.Where(k => k is not ("RefId" or "Id" or ProjectState.FileHash or "") && !IsState(k) && !Quiet.Contains(k)).Select(k => file.Tracing.Said(owner, part.Xml, k)).Where(s => s.Length > 0));
    }

    // ------------------------------------------------------------ doing it

    /// <summary>Does what was chosen, as one step that can be undone.</summary>
    /// <param name="isLast">Nothing more is taken over from there later.</param>
    /// <returns>What the user should know about it.</returns>
    public IReadOnlyList<string> Do(bool isLast = false) => _model.Edit(Step, () =>
    {
        var (words, file) = (new List<string>(), _model.File);
        var chosen = _items.Where(i => i.Take != MergeTake.Nothing).ToList();

        // Links to a group address that is not taken go to the one that is here.
        var instead = chosen.Where(i => i is { Rival: not null, Take: MergeTake.Ours }).ToDictionary(i => i.Id, i => i.Rival!);
        chosen.RemoveAll(i => instead.ContainsKey(i.Id));
        Rename(_theirs.Data, instead, _files);
        foreach (var (name, now) in _names.ToList()) if (instead.TryGetValue(now, out var own)) _names[name] = own;

        var (touched, numbered) = (new List<XElement>(), new List<XElement>());
        foreach (var i in chosen.Where(i => i.Kind is MergeKind.New or MergeKind.Back))
            foreach (var id in i.With.Prepend(i.Id)) if (Insert(_there[id]!) is { } made) { touched.Add(made); numbered.Add(made); }
        foreach (var i in chosen.Where(i => i.Kind == MergeKind.Changed))
        {
            var (t, h) = (_there[i.Id]!, _here[i.Id]!);
            if (t.Xml.Attribute("ProductRefId") != null && (string?)t.Xml.Attribute("Hardware2ProgramRefId") != (string?)h.Xml.Attribute("Hardware2ProgramRefId")) DeviceSettings.Import(file, _theirs, t.Xml);
            Apply(i, t, h);
            touched.Add(h.Xml);
            // A tunnel that was added or changed there may have an address that is in use here by now.
            if (i.Edits.Any(e => e.Part.Path.Length == 0 && e.Attribute is "Address" or ProjectState.Above || e.Part.Path.StartsWith("/AdditionalAddresses", StringComparison.Ordinal))) numbered.Add(h.Xml);
        }
        Delete([.. chosen.Where(i => i.Kind == MergeKind.Gone)], words);
        Untangle(touched, words);
        foreach (var e in numbered.Where(e => e.Parent != null)) Number(e, words);
        if (Base == null) return words;
        var names = _names.Where(n => file.Find(n.Value) != null).ToDictionary();
        if (Draft == null) ProjectSplit.SetMerged(file, Base.Mark, names);
        else if (isLast) ProjectSplit.SetTaken(file, Base.Mark, null);
        else
        {
            var origins = Origins();
            var left = _items.Where(i => i.Take == MergeTake.Nothing).SelectMany(i => i.With.Prepend(i.Id)).Select(id => origins.GetValueOrDefault(id, id)).ToList();
            string There(string id) => origins.GetValueOrDefault(id, id);
            var times = new List<TakenTime> { new(_steps, left, [.. _without.Select(w => w.Split(' ')).Select(w => $"{There(w[0])} {Short(There(w[0][..(w[0].IndexOf('_') + 1)] + w[1]))}")]) };
            // An earlier time only matters for what was left out each time since then.
            var open = left.ToHashSet();
            foreach (var (_, time) in Base.Then)
            {
                if (open.Except(time.Left).Any()) times.Add(time);
                open.IntersectWith(time.Left);
            }
            ProjectSplit.SetTaken(file, Base.Mark, new(times, names));
        }
        return words;
    });

    private XElement? Find(string id) => id == ProjectState.Itself || id.StartsWith("I-", StringComparison.Ordinal) ? _here[id]?.Xml
        : id.StartsWith(ProjectState.DataOfApp, StringComparison.Ordinal) ? AppData.In(_model.File).FirstOrDefault(e => ProjectState.IdOf(e) == id) : _model.File.Find(id);

    private void CopyFile(XElement of)
    {
        if (ProjectState.FileOf(of) is { } id && _theirs.Archive.Read(FileOf(_theirs, _files.GetValueOrDefault(id, id))) is { } data) _model.File.SetFile(FileOf(_model.File, id), data);
    }

    /// <summary>Puts a thing of the split project in, without the things in it.</summary>
    private XElement? Insert(ProjectThing t)
    {
        if (Find(t.Id) != null) return null;
        if (t.Parent is not { } above) return null;
        // What it lies in may be gone here, or may be new and not chosen.
        var to = Find(above.Id) ?? Insert(above);
        if (to == null) return null;
        if (t.Kind == "DeviceInstance" && t.Xml.Attribute("ProductRefId") != null) DeviceSettings.Import(_model.File, _theirs, t.Xml);
        var copy = new XElement(t.Xml);
        foreach (var e in copy.Descendants().Where(ProjectState.IsThing).ToList()) if (e.Parent != null) e.Remove();
        foreach (var e in copy.DescendantsAndSelf())
        {
            if (e.Attribute("Puid") != null) e.SetAttributeValue("Puid", _model.File.NewPuid());
            CopyFile(e);
        }
        Put(_model.File.Container(to, t.Place), copy, t.Xml);
        return copy;
    }

    /// <summary>Puts an element between the neighbours that it has in the split project.</summary>
    private void Put(XElement to, XElement made, XElement there)
    {
        XElement? Own(XElement e) => to.Elements(e.Name).FirstOrDefault(x => ProjectState.KeyOf(x) == ProjectState.KeyOf(e));
        if (there.ElementsBeforeSelf(there.Name).Reverse().Select(Own).FirstOrDefault(e => e != null) is { } before) before.AddAfterSelf(made);
        else if (there.ElementsAfterSelf(there.Name).Select(Own).FirstOrDefault(e => e != null) is { } after) after.AddBeforeSelf(made);
        else if ((int?)made.Attribute("Address") is { } address && to.Elements(made.Name).FirstOrDefault(e => (int?)e.Attribute("Address") > address) is { } higher) higher.AddBeforeSelf(made);
        else if (there.ElementsAfterSelf().Select(e => e.Name).Distinct().Where(n => n != there.Name).Select(n => to.Element(n)).FirstOrDefault(e => e != null) is { } next) next.AddBeforeSelf(made);
        else _model.File.Place(to, made);
    }

    /// <summary>The same element in this project, made when it is missing.</summary>
    private XElement Same(XElement here, XElement there, XElement owner)
    {
        if (there == owner) return here;
        var to = Same(here, there.Parent!, owner);
        if (to.Elements(there.Name).FirstOrDefault(e => ProjectState.KeyOf(e) == ProjectState.KeyOf(there)) is { } found) return found;
        var made = new XElement(there.Name, there.Attributes(), there.HasElements ? null : there.Value.Length > 0 ? there.Value : null);
        if (made.Attribute("Puid") != null) made.SetAttributeValue("Puid", _model.File.NewPuid());
        Put(to, made, there);
        return made;
    }

    private void Apply(MergeItem i, ProjectThing t, ProjectThing h)
    {
        var own = h.Parts.ToDictionary(p => p.Key, p => new ProjectPart(p.Key, p.Value.Xml, p.Value.Values));
        var edits = i.IsWhole ? Edits(t, h, h) : i.Edits.Where(e => !e.IsConflict || i.Take == MergeTake.Theirs).ToList();
        // The parameters and the program tell which group objects a device has.
        var hasOther = h.Kind == "DeviceInstance" && edits.Any(e => e.Part.Path.StartsWith("/ParameterInstanceRefs", StringComparison.Ordinal) || e.Part.Path.StartsWith("/ModuleInstances", StringComparison.Ordinal) || e.Attribute == "Hardware2ProgramRefId");
        var objects = hasOther ? Objects(_model.File, h.Xml) : [];
        foreach (var e in edits)
        {
            if (e.Attribute == ProjectState.Above) { Move(h.Xml, t); continue; }
            if (e.Attribute == null && e.IsGone) { if (own.GetValueOrDefault(e.Part.Path)?.Xml is { Parent: not null } gone) RemovePart(gone); continue; }
            var place = Same(h.Xml, e.Part.Xml, t.Xml);
            if (e.Attribute is null or ProjectState.FileHash) { CopyFile(e.Part.Xml); continue; }
            if (e.Attribute == "Puid") continue;
            if (e.Attribute == "") { place.Value = e.Part.Xml.Value; continue; }
            place.SetAttributeValue(e.Attribute, (string?)e.Part.Xml.Attribute(e.Attribute));
        }
        if (h.Kind != "DeviceInstance") return;
        // The tree of its objects belongs to its parameters.
        if (hasOther)
        {
            h.Xml.Elements().Where(e => e.Name.LocalName == "GroupObjectTree").Remove();
            try { _model.File.Configuration(h.Xml)?.Open(); }
            catch (Exception e) when (e is ValueException or InvalidDataException or KeyNotFoundException) { Log.Write("Merge", "WARN", $"{i.Name}: {e.Message}"); }
        }
        SetState(t, h, objects);
    }

    /// <summary>The group objects that a device has with its parameters.</summary>
    private static HashSet<string> Objects(KnxProject file, XElement device)
    {
        try { return file.Configuration(device)?.Shown().ObjectSet ?? []; }
        catch (Exception e) when (e is ValueException or InvalidDataException or KeyNotFoundException) { return []; }
    }

    private void RemovePart(XElement e)
    {
        var around = e.Parent;
        e.Remove();
        // Two devices may have the same data in files that were made before the copies got their own.
        if (e.Name.LocalName == "BinaryData" && (string?)e.Attribute("Id") is { } id && _model.File.BinaryFile(id) is var name && _model.File.Archive.Has(name)
            && !_model.File.Data.Descendants(e.Name).Any(x => (string?)x.Attribute("Id") == id)) _model.File.SetFile(name, null);
        if (around is { HasElements: false, HasAttributes: false } && !ProjectState.IsThing(around)) around.Remove();
    }

    private void Move(XElement e, ProjectThing t)
    {
        if (t.Parent is not { } above || (Find(above.Id) ?? Insert(above)) is not { } to) return;
        // A room cannot go into itself, which can come from two that were moved into each other.
        if (to.AncestorsAndSelf().Contains(e)) return;
        e.Remove();
        Put(_model.File.Container(to, t.Place), e, t.Xml);
    }

    // ------------------------------------------------------------ what is loaded

    /// <summary>
    /// The one who loaded the device last knows what is in it. When the device is not to be as this one had it, the
    /// parts that are different have to be loaded again.
    /// </summary>
    /// <param name="objects">The group objects that the device had here, when its parameters are other ones now.</param>
    private void SetState(ProjectThing t, ProjectThing h, HashSet<string> objects)
    {
        static string When(ProjectThing x) => x.Parts[""].Values.GetValueOrDefault("LastDownload") ?? "";
        var (there, here) = (When(t), When(h));
        var xml = h.Xml;
        if (there == here)
        {
            foreach (var mark in Marks) if (xml.Attribute(mark) != null && !t.Parts[""].Values.ContainsKey(mark)) xml.SetAttributeValue(mark, null);
        }
        else if (string.CompareOrdinal(there, here) > 0)
        {
            Take(xml, t.Xml);
            if (t.Xml.Elements().FirstOrDefault(e => e.Name.LocalName == "Security") is { } security) Take(Same(xml, security, t.Xml), security);
        }
        var now = ProjectState.Of(xml, id => HashIn(_model.File, id));
        var above = (string?)xml.Ancestors().FirstOrDefault(ProjectState.IsThing)?.Attribute("Id");
        var loaded = string.CompareOrdinal(there, here) switch { > 0 => new[] { t }, < 0 => [h], _ => [t, h] };
        foreach (var of in loaded)
        {
            if (IsOther("/ParameterInstanceRefs", "/ModuleInstances", "/ChannelInstances", "/BinaryData", "/IPConfig")) xml.SetAttributeValue("ParametersLoaded", null);
            // Other parameters may bring other group objects.
            if (IsOther("/ComObjectInstanceRefs") || IsOther("/ParameterInstanceRefs", "/ModuleInstances") && !(of == t ? Objects(_theirs, t.Xml) : objects).SetEquals(Objects(_model.File, xml)))
                xml.SetAttributeValue("CommunicationPartLoaded", null);
            if (above != of.Parent?.Id || now.Parts[""].Values.GetValueOrDefault("Address") != of.Parts[""].Values.GetValueOrDefault("Address")) xml.SetAttributeValue("IndividualAddressLoaded", null);

            bool IsOther(params string[] places) => now.Parts.Keys.Union(of.Parts.Keys).Where(path => places.Any(p => path.StartsWith(p, StringComparison.Ordinal)))
                .Any(p => now.Parts.GetValueOrDefault(p) is not { } a || of.Parts.GetValueOrDefault(p) is not { } b || !Same(a, b));
        }

        static void Take(XElement to, XElement from)
        {
            // A device does not listen to a number that is lower than one that it has seen.
            var number = ((string?)to.Attribute("SequenceNumber"), (string?)from.Attribute("SequenceNumber"));
            foreach (var name in to.Attributes().Concat(from.Attributes()).Select(a => a.Name).Where(n => IsState(n.LocalName)).Distinct().ToList()) to.SetAttributeValue(name, (string?)from.Attribute(name));
            if (ulong.TryParse(number.Item1, out var a) && (!ulong.TryParse(number.Item2, out var b) || a > b)) to.SetAttributeValue("SequenceNumber", number.Item1);
        }
    }

    // ------------------------------------------------------------ afterwards

    private void Delete(List<MergeItem> items, List<string> words)
    {
        var ids = items.SelectMany(i => i.With.Prepend(i.Id)).ToHashSet();
        var gone = ids.Select(Find).OfType<XElement>().ToList();
        bool IsKept(XElement e) => e.Descendants().Any(d => ProjectState.IdOf(d) is { } id && !ids.Contains(id));
        foreach (var e in gone.Where(IsKept)) words.Add($"{_model.File.Tracing.NameOf(e)} stays, because something else is in it.");
        foreach (var data in gone.Where(AppData.Is)) AppData.Remove(data);
        _model.Remove(gone.Where(e => !AppData.Is(e) && !IsKept(e)));
    }

    /// <summary>Takes out what refers to things that are not here, and puts devices into one room only.</summary>
    private void Untangle(List<XElement> touched, List<string> words)
    {
        var file = _model.File;
        var n = 0;
        void Lost(XElement at, string what) { if ((string?)ProjectState.ThingOf(at)?.Attribute("Id") is { } of) _without.Add($"{of} {Short(what)}"); }
        _without.Clear();
        foreach (var e in touched.Where(e => e.Parent != null).SelectMany(e => e.Descendants().Where(d => !ProjectState.IsThing(d)).ToList()).Distinct().ToList())
        {
            if ((string?)e.Attribute("Links") is { } links)
            {
                var own = links.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var kept = own.Where(l => file.Find(l) != null).Distinct().ToList();
                if (kept.Count == own.Length) continue;
                n += own.Length - kept.Count;
                foreach (var l in own.Where(l => !kept.Contains(l))) Lost(e, l);
                e.SetAttributeValue("Links", kept.Count == 0 ? null : string.Join(' ', kept));
                if (e.Ancestors().FirstOrDefault(a => a.Name.LocalName == "DeviceInstance") is { } device) KnxProject.Changed(device, "CommunicationPartLoaded");
            }
            else if (e.Parent != null && ReferenceOf(e) is { } reference && file.Find(reference) == null) { n++; Lost(e, reference); e.Remove(); }
        }
        if (n > 0) words.Add($"{n} {(n == 1 ? "link" : "links")} to things that are not here left out.");
        foreach (var e in touched.Where(e => e.Name.LocalName is "Space" or "BuildingPart"))
            foreach (var r in e.Elements().Where(x => x.Name.LocalName == "DeviceInstanceRef").ToList())
                foreach (var other in file.Data.Descendants(r.Name).Where(x => x != r && x.Parent != e && x.Parent?.Name == e.Name && (string?)x.Attribute("RefId") == (string?)r.Attribute("RefId")).ToList())
                    // Where it was before is not where it was put.
                    if (_before[(string)other.Parent!.Attribute("Id")!]?.Parts.Values.Any(p => p.Xml.Name.LocalName == "DeviceInstanceRef" && p.Values.GetValueOrDefault("RefId") == (string?)r.Attribute("RefId")) == true) other.Remove();
    }

    /// <summary>Gives something another address when its own is in use here. The tunnels of a device have addresses in its line too.</summary>
    private void Number(XElement e, List<string> words)
    {
        Settle(e, words);
        foreach (var t in e.Elements().Where(x => x.Name.LocalName == "AdditionalAddresses").Elements().ToList()) Settle(t, words);
    }

    private void Settle(XElement e, List<string> words)
    {
        if (!int.TryParse((string?)e.Attribute("Address"), out var address)) return;
        XElement? Up(string name) => e.Ancestors().FirstOrDefault(a => a.Name.LocalName == name);
        static IEnumerable<int> Of(IEnumerable<XElement> all) => all.Select(x => (int?)x.Attribute("Address")).OfType<int>();
        IEnumerable<XElement> Below(string around, string name) => Up(around)?.Descendants().Where(x => x.Name.LocalName == name && x != e) ?? [];
        // Of a tunnel the file has the last part of its address.
        IEnumerable<int> Tunnels(bool own) => Of(Below("Line", "AdditionalAddresses").SelectMany(a => a.Elements()).Where(a => a != e && a.Ancestors().Contains(e) == own)).Select(a => a & 0xFF);
        var isTunnel = e.Parent?.Name.LocalName == "AdditionalAddresses";
        if (isTunnel) address &= 0xFF;
        var (used, first, most) = e.Name.LocalName switch
        {
            "DeviceInstance" => (Of(Below("Line", "DeviceInstance")).Concat(Tunnels(false)), 1, 255),
            "Address" when isTunnel => (Of(Below("Line", "DeviceInstance")).Concat(Tunnels(false)), 1, 255),
            "Line" => (Of(Below("Area", "Line")), 0, 15),
            "Area" => (Of(Below("Topology", "Area")), 0, 15),
            "GroupAddress" => (Of(Below("Installation", "GroupAddress")), (int?)Up("GroupRange")?.Attribute("RangeStart") ?? 1, (int?)Up("GroupRange")?.Attribute("RangeEnd") ?? 65535),
            _ => ([], 0, 0),
        };
        var taken = used.ToHashSet();
        if (!taken.Contains(address)) return;
        // A device does not go where one of its own tunnels is.
        taken.UnionWith(Tunnels(true));
        var free = Enumerable.Range(address, Math.Max(0, most - address + 1)).Concat(Enumerable.Range(first, Math.Max(0, address - first))).Where(a => !taken.Contains(a)).Cast<int?>().FirstOrDefault();
        // A tunnel has no name of its own.
        var line = $"{(string?)Up("Area")?.Attribute("Address")}.{(string?)Up("Line")?.Attribute("Address")}.";
        var before = isTunnel ? $"{_model.File.Tracing.NameOf(e.Parent!.Parent!)}, tunnel {line}{address}" : _model.File.Tracing.NameOf(e);
        if (free == null) { words.Add($"{before}: the address is in use twice, and there is no free one."); return; }
        e.SetAttributeValue("Address", free);
        words.Add($"{before}: the address is in use here, so it is {(isTunnel ? $"{line}{free}" : _model.File.Tracing.NameOf(e))} now.");
        if (e.Name.LocalName == "GroupAddress") foreach (var o in _model.LinksTo((string)e.Attribute("Id")!)) KnxProject.Changed(o.Element().Ancestors().First(a => a.Name.LocalName == "DeviceInstance"), "CommunicationPartLoaded");
        else foreach (var d in e.DescendantsAndSelf().Where(d => d.Name.LocalName == "DeviceInstance")) KnxProject.Changed(d, "IndividualAddressLoaded");
    }
}
