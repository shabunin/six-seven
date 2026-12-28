using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// A project as ETS saves it. The documents of XML are the model themselves: what is not understood stays as it
/// is, and every change goes through the history.
/// </summary>
public sealed partial class KnxProject : IDisposable
{
    private readonly Dictionary<XDocument, Dictionary<string, XElement>> _ids = [];
    private KnxProject(KnxArchive archive)
    {
        Archive = archive;
        var zero = archive.Names.FirstOrDefault(n => n.StartsWith("P-", StringComparison.OrdinalIgnoreCase) && n.EndsWith("/0.xml", StringComparison.OrdinalIgnoreCase));
        if (zero == null) throw archive.Names.Any(KnxArchive.IsProtected) ? new PasswordException(false) : new InvalidDataException("The file contains no project.");
        var folder = zero[..^"0.xml".Length];
        var data = archive.Document(zero)!;
        var info = archive.Document(folder + "project.xml") ?? throw new InvalidDataException("The file project.xml is missing.");
        Ns = data.Root!.Name.Namespace;
        Data = data.Root.Element(Ns + "Project") ?? throw new InvalidDataException("The file 0.xml contains no project.");
        Information = info.Root!.Element(info.Root.Name.Namespace + "Project")?.Element(info.Root.Name.Namespace + "ProjectInformation") ?? throw new InvalidDataException("The file project.xml contains no project information.");
        (_data, _information, SavedPassword) = (data, info, archive.Password);
        foreach (var d in new[] { data, info }) Watch(d);
        _ = new Meeting(this);
        TableWatch.Of(this);
        IpSettings.Watch(this);
        Marks = new(this);
        Tracing = new(this);
        Keys = new(this);
        History.Edited += (x, around, change) =>
        {
            IsChanged = true;
            if ((x.Document ?? around?.Document) is { } d && Archive.NameOf(d) is { } name) Archive.Touch(name);
            Reindex(x, around, change);
        };
        History.Turned += CountOn;
        // What was read from a file is worth nothing when another takes its place.
        Archive.Replaced += (name, old) =>
        {
            IsChanged = true;
            if (name == "knx_master.xml") _master = null;
            if (old == null) return;
            _ids.Remove(old);
            _texts.Remove(old);
            _watched.Remove(old);
            foreach (var p in _programs.Keys.Where(p => p.Document == old).ToList()) _programs.Remove(p);
            old.RemoveAnnotations<FormerFile>();
            old.AddAnnotation(new FormerFile(name));
        };
    }

    private readonly XDocument _data, _information;

    private readonly HashSet<XDocument> _watched = [];

    /// <summary>Has the history record the changes of a document.</summary>
    public void Watch(XDocument d) { if (_watched.Add(d)) History.Watch(d); }

    /// <exception cref="PasswordException">It needs a password, or another one.</exception>
    public static KnxProject Open(string path, string? password = null) => new(KnxArchive.Open(path, password));
    public static KnxProject Open(Stream s, string? password = null) => new(KnxArchive.Open(s, password));

    /// <summary>Opens a copy of work that was not saved. The project belongs to its own file again, and the changes are still to be saved there.</summary>
    /// <param name="path">The file of the project; null when it never had one.</param>
    /// <exception cref="PasswordException">It needs a password, or another one.</exception>
    public static KnxProject Recover(string copy, string? path, string? password = null)
    {
        using var s = File.OpenRead(copy);
        var p = Open(s, password);
        p.Mark(true, path == null ? null : System.IO.Path.GetFullPath(path));
        p.LookAtFile();
        return p;
    }

    public KnxArchive Archive { get; }
    public History History { get; } = new();
    /// <summary>The log of what is done to the project.</summary>
    public ProjectTracing Tracing { get; }
    /// <summary>Keeps true what the project says of what the devices were loaded with.</summary>
    internal LoadedMarks Marks { get; }
    /// <summary>The keys of KNX Data Secure, for the connections that the project is used with.</summary>
    public ProjectKeys Keys { get; }
    /// <summary>The namespace says which version of ETS the file is for: .../project/23.</summary>
    public XNamespace Ns { get; }
    public int SchemaVersion => int.TryParse(Ns.NamespaceName.Split('/')[^1], CultureInfo.InvariantCulture, out var v) ? v : 0;
    /// <summary>The element Project of 0.xml: installations with their topology, buildings and group addresses.</summary>
    public XElement Data { get; }
    /// <summary>The element ProjectInformation of project.xml: name, dates, history.</summary>
    public XElement Information { get; }
    public string Id => (string)Data.Attribute("Id")!;
    public string Name => (string?)Information.Attribute("Name") ?? "";
    public string? Path => Archive.Path;
    /// <summary>Where the file is, for the user: the path, and the computer when it is not on this one. Null when there is none yet.</summary>
    public string? FilePlace => PlaceElsewhere ?? Path;
    internal string? PlaceElsewhere { get; set; }
    public bool IsChanged
    {
        get;
        private set
        {
            var isFirst = value && !field;
            field = value;
            if (value) Changes++;
            if (isFirst) BecameChanged?.Invoke();
        }
    }
    /// <summary>Raised when there is something to save, and there was nothing before. That can be in the middle of a step.</summary>
    public event Action? BecameChanged;
    /// <summary>Grows with each change, for those who want to know whether there was another one since they looked.</summary>
    public int Changes { get; private set; }

    private string SignatureFile => Id + ".signature";
    /// <summary>ETS has signed the file, and the signature goes with the next saving.</summary>
    public bool LosesSignature => IsChanged && Archive.Has(SignatureFile);

    /// <summary>Why nothing may be changed in it now, as in a session where the user may only look; null when they may.</summary>
    public string? Forbidden => History.Forbidden;

    /// <summary>Someone else has saved it, or has given it to us with changes that are not saved.</summary>
    internal void Mark(bool isChanged, string? path) { IsChanged = isChanged; Archive.Path = path; }

    /// <summary>The password that the file gets when it is saved, null for none. It is no part of the history.</summary>
    public string? Password
    {
        get => Archive.Password;
        set
        {
            if (string.IsNullOrEmpty(value)) value = null;
            if (value == Archive.Password) return;
            TakePassword(value);
            PasswordChanged?.Invoke();
        }
    }
    /// <summary>Raised when the password was changed here.</summary>
    internal event Action? PasswordChanged;
    /// <summary>The same, when somebody else has changed it.</summary>
    internal void TakePassword(string? password) => (Archive.Password, IsChanged) = (password, true);

    /// <summary>
    /// The password that its file has, null for none. With that one it is opened the next time, when nobody saves it. Whoever is given a project
    /// with a new password that is not saved yet does not hear of the old one, and takes the new one for it. This is seen only when there was none.
    /// </summary>
    public string? SavedPassword { get; private set; }

    /// <summary>It was given to us with changes that are not saved. Its password can be one of them.</summary>
    internal void LookAtFile()
    {
        if (Password == null || Path == null) return;
        try { if (KnxArchive.ProtectedProject(Path) == null) SavedPassword = null; }
        // Then nothing is known of it.
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }

    /// <summary>Raised before a project with changes is saved. What is written into it then goes into the file too.</summary>
    public event Action? Saving;
    /// <summary>Raised when the project is in its file. In a session somebody else may have saved it, and there can be new changes already.</summary>
    public event Action? Saved;
    internal void NoteSaved() { SavedPassword = Password; Saved?.Invoke(); }

    public void Save(string? path = null)
    {
        path ??= Path ?? throw new InvalidOperationException("The project has no file yet.");
        Stamp();
        Archive.Save(path);
        IsChanged = false;
        NoteSaved();
    }

    /// <summary>Notes in the project that it is changed. It has to be done before it is saved.</summary>
    internal void Stamp()
    {
        if (!IsChanged) return;
        Saving?.Invoke();
        // The signature of ETS is no longer true, and nobody else can make a new one.
        History.Quietly(() =>
        {
            if (Archive.Has(SignatureFile)) SetFile(SignatureFile, null);
            Information.SetAttributeValue("LastModified", Now);
            WriteInfo();
        });
    }

    /// <summary>ETS 6 has a small file beside the project, for those who have no password for the project itself. It is kept true where it is.</summary>
    private void WriteInfo()
    {
        var name = Id + ".info";
        if (Archive.Read(name) is not { } old) return;
        try
        {
            if (JsonNode.Parse(new MemoryStream(old)) is not JsonObject info) return;
            var (isProtected, guid) = (!string.IsNullOrEmpty(Password), (string?)Information.Attribute("Guid") ?? (string?)info["ProjectGuid"]);
            if ((string?)info["ProjectName"] == Name && (bool?)info["IsPasswordProtected"] == isProtected && (string?)info["ProjectGuid"] == guid) return;
            (info["ProjectGuid"], info["ProjectName"], info["IsPasswordProtected"]) = (guid, Name, isProtected);
            SetFile(name, JsonSerializer.SerializeToUtf8Bytes(info, InfoFormat));
        }
        // It has another form than we know. Then it stays as it is.
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
    }

    private static readonly JsonSerializerOptions InfoFormat = new() { WriteIndented = true, NewLine = "\r\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public void Dispose() => Archive.Dispose();

    // ------------------------------------------------------------ finding by identifier

    private Dictionary<string, XElement> IdsOf(XDocument d)
    {
        if (_ids.TryGetValue(d, out var all)) return all;
        all = [];
        var (isOwn, twice) = (d == Data.Document, new HashSet<string>());
        foreach (var e in d.Descendants())
        {
            var id = (string?)e.Attribute("Id");
            if (id != null && !all.TryAdd(id, e)) twice.Add(id);
            if (isOwn) Note(id, (string?)e.Attribute("Puid"));
        }
        if (isOwn) (_twice, _hadTwice) = (twice, _hadTwice ?? twice);
        return _ids[d] = all;
    }

    /// <summary>The identifiers that more than one element has now, and those of which it was so when the file came.</summary>
    private HashSet<string> _twice = [];
    private HashSet<string>? _hadTwice;
    /// <summary>What was taken out, by its identifier. When somebody else brings it back it stays the same for all that refers to it.</summary>
    private readonly Dictionary<string, XElement> _removed = [];

    private void Reindex(XObject x, XElement? around, XObjectChange change)
    {
        if ((x.Document ?? around?.Document) is not { } d) return;
        if (x is XAttribute a)
        {
            if (a.Name.LocalName is "Puid" or "LastUsedPuid") Note(Number + a.Value);
            else if (a.Name.LocalName == "Id") { _ids.Remove(d); Note(a.Value); }
            return;
        }
        var isOwn = d == Data.Document;
        if (x is not XElement e || _ids.GetValueOrDefault(d) is var all && all == null && !isOwn) return;
        foreach (var part in e.DescendantsAndSelf())
        {
            var id = (string?)part.Attribute("Id");
            if (isOwn) Note(id, (string?)part.Attribute("Puid"));
            if (id == null) continue;
            if (isOwn) { if (change == XObjectChange.Remove) _removed[id] = part; else if (change == XObjectChange.Add) _removed.Remove(id); }
            if (all == null) continue;
            // Where one of them is found that is there twice, it is the first in the file, as when it is opened again.
            if (change != XObjectChange.Remove ? !all.TryAdd(id, part) && all[id] != part : isOwn && _twice.Contains(id)) { _ids.Remove(d); all = null; }
            else if (change == XObjectChange.Remove) all.Remove(id);
        }
    }

    /// <summary>Some files come with the same identifier for two things.</summary>
    internal bool CameTwice(string id)
    {
        IdsOf(_data);
        return _hadTwice!.Contains(id);
    }

    /// <summary>What had an identifier before it was taken out.</summary>
    internal XElement? Removed(string id) => _removed.GetValueOrDefault(id);

    // ------------------------------------------------------------ files that are exchanged

    /// <summary>Noted at a document in whose place there is another one now, or none.</summary>
    private sealed record FormerFile(string Name);

    internal bool IsCurrent(XDocument d) => d == _data || d == _information || Archive.NameOf(d) != null;

    /// <summary>What stands for an element of a file that was exchanged as a whole. Only those of products are.</summary>
    internal XElement? InCurrent(XElement e)
    {
        if (e.Document?.Annotation<FormerFile>() is not { } file || Archive.Document(file.Name) is not { Root: { } now } d) return null;
        Watch(d);
        foreach (var step in e.AncestorsAndSelf().Reverse().Skip(1))
        {
            if (ProjectParts.Find(now, step) is not { } next) return null;
            now = next;
        }
        return now;
    }

    // ------------------------------------------------------------ what was given once

    private const string Number = "Puid-";
    /// <summary>The highest number of each kind that was ever seen here, such as 17 for P-04B9-0_GA-. What had it may be gone, and may come back.</summary>
    private readonly Dictionary<string, int> _highest = [];

    private void Note(string? id, string? number)
    {
        if (id != null) Note(id);
        if (number != null) Note(Number + number);
    }

    private void Note(string id)
    {
        // What is named after a part of the project, such as P-04B9-0_DI-5_AA-1, has no numbers of its own.
        if (!id.StartsWith(Number, StringComparison.Ordinal) && (!id.StartsWith("P-", StringComparison.Ordinal) || id.AsSpan().Count('_') != 1)) return;
        var kind = id.AsSpan(0, id.LastIndexOf('-') + 1);
        // One that is near the end of all numbers was not counted.
        if (!int.TryParse(id.AsSpan(kind.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > int.MaxValue / 2) return;
        var highest = _highest.GetAlternateLookup<ReadOnlySpan<char>>();
        if (!highest.TryGetValue(kind, out var before) || before < n) highest[kind] = n;
    }

    /// <summary>
    /// In a session each one counts in steps of their own: with 16 lanes the third one gives the numbers 18, 34 and 50. So two
    /// who make something new at the same moment never give it the same number, and neither has to ask the other.
    /// </summary>
    internal (int Own, int Of)? Lane { get; set; }

    private int After(int n) => Lane is not { } lane ? n + 1 : n + 1 + (lane.Own - (n + 1) % lane.Of + lane.Of) % lane.Of;

    /// <summary>The highest identifiers and the highest number, for those who come later and have not seen what is gone.</summary>
    internal string Highest()
    {
        IdsOf(Data.Document!);
        return string.Join(' ', _highest.Select(h => h.Key + h.Value.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Takes in what somebody else has seen, before anything is done here.</summary>
    internal void NoteHighest(string? all)
    {
        // Now what is there twice came with the file, and later it did not.
        IdsOf(Data.Document!);
        foreach (var id in all?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? []) Note(id);
    }

    /// <summary>Others have seen the numbers that were given here, and count on from there. So the counter does not go back with a step.</summary>
    private void CountOn()
    {
        if (History.IsShared && _highest.GetValueOrDefault(Number) is var n && (int?)Information.Attribute("LastUsedPuid") < n) Information.SetAttributeValue("LastUsedPuid", n);
    }

    /// <summary>An element of the project itself, by its full identifier or by the short one that newer files write (GA-5).</summary>
    public XElement? Find(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var all = IdsOf(Data.Document!);
        if (all.TryGetValue(id, out var e)) return e;
        if (id.StartsWith("P-", StringComparison.Ordinal)) return null;
        // Not all of the project is searched for them: types of datapoints are asked for here too, once for each cell.
        foreach (var i in Data.Elements(Ns + "Installations").Elements(Ns + "Installation"))
            if (all.TryGetValue($"{Id}-{(string?)i.Attribute("InstallationId") ?? "0"}_{id}", out e)) return e;
        return null;
    }

    /// <summary>An element of the data of a manufacturer: hardware, product, program, catalog, or a part of a program.</summary>
    public XElement? FindProduct(string? id)
    {
        if (string.IsNullOrEmpty(id) || !id.StartsWith("M-", StringComparison.Ordinal)) return null;
        var parts = id.Split('_');
        if (parts.Length == 1) return Master.Element(Master.Name.Namespace + "Manufacturers")?.Elements().FirstOrDefault(m => (string?)m.Attribute("Id") == id);
        var kind = parts[1];
        var files = kind.StartsWith("A-", StringComparison.Ordinal) ? [$"{parts[0]}_{kind}.xml"]
            : kind.StartsWith("BG-", StringComparison.Ordinal) ? ["Baggages.xml"] : kind.StartsWith("CS-", StringComparison.Ordinal) || id.Contains("_CI-") ? ["Catalog.xml"] : new[] { "Hardware.xml" };
        foreach (var f in files)
            if (Archive.Document($"{parts[0]}/{f}") is { } d && IdsOf(d).TryGetValue(id, out var e)) return e;
        return null;
    }

    /// <summary>The manufacturers whose data are in the file.</summary>
    public IEnumerable<string> ManufacturerIds => Archive.Names.Select(n => n.Split('/')).Where(p => p.Length > 1 && p[0].StartsWith("M-", StringComparison.OrdinalIgnoreCase)).Select(p => p[0]).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>The data of KNX that all projects share: masks, datapoint types, media, manufacturers.</summary>
    public XElement Master => _master ??= Archive.Document("knx_master.xml")?.Root is { } r && r.Element(r.Name.Namespace + "MasterData") is { } m ? m : throw new InvalidDataException("The file knx_master.xml is missing.");
    private XElement? _master;

    public XElement? FindMaster(string? id) => id != null && IdsOf(Master.Document!).TryGetValue(id, out var e) ? e : null;

    // ------------------------------------------------------------ programs and their texts

    /// <summary>The language that the texts of products are wanted in.</summary>
    public CultureInfo Language
    {
        get => _language;
        set { _language = value; _texts.Clear(); _programs.Clear(); _help.Clear(); }
    }
    private CultureInfo _language = CultureInfo.CurrentUICulture;
    private readonly Dictionary<XDocument, Translations> _texts = [];
    private readonly Dictionary<XElement, ProgramPart> _programs = [];

    /// <summary>An attribute of an element of the products or of the master data, in the language of the user.</summary>
    public string? Text(XElement? e, string attribute)
    {
        if (e?.Document is not { } d || d == Data.Document || d == Information.Document) return (string?)e?.Attribute(attribute);
        return TextsOf(d).Read(e, attribute);
    }

    private Translations TextsOf(XDocument d)
    {
        lock (_texts) return _texts.TryGetValue(d, out var t) ? t : _texts[d] = new Translations(d, Language);
    }

    /// <summary>The file in the archive that a product brings along: a picture, or texts for its parameters.</summary>
    public string? FileOfBaggage(string? id)
    {
        if (FindProduct(id) is not { } b) return null;
        var path = string.Join('/', new[] { id!.Split('_')[0], "Baggages", ((string?)b.Attribute("TargetPath") ?? "").Replace('\\', '/').Trim('/'), (string?)b.Attribute("Name") }.Where(p => !string.IsNullOrEmpty(p)));
        return Archive.Has(path) ? path : null;
    }

    /// <summary>What the manufacturer says about the parameters of a program, in the language of the user. Null when it says nothing.</summary>
    public ParameterHelp? HelpFor(ProgramPart program)
    {
        lock (_help)
        {
            if (_help.TryGetValue(program, out var known)) return known;
            ParameterHelp? help = null;
            if (FileOfBaggage(program.Texts.Read(program.Xml, "ContextHelpFile")) is { } file && Archive.Read(file) is { } data)
                try { help = new ParameterHelp(data); }
                catch (InvalidDataException) { }
            return _help[program] = help;
        }
    }
    private readonly Dictionary<ProgramPart, ParameterHelp?> _help = [];

    /// <summary>An application program, by its identifier.</summary>
    public ProgramPart? Program(string? id)
    {
        if (FindProduct(id) is not { Name.LocalName: "ApplicationProgram" } e) return null;
        lock (_programs) return _programs.TryGetValue(e, out var p) ? p : _programs[e] = new ProgramPart(e, TextsOf(e.Document!));
    }

    /// <summary>What a program is called of which a device tells only the numbers. Null when the project does not have it.</summary>
    /// <remarks>Only the beginning of its file is read, and this may be asked from any thread.</remarks>
    public string? NameOfProgram(int manufacturer, int number, int version)
    {
        var maker = $"M-{manufacturer:X4}";
        var file = Archive.Names.FirstOrDefault(n => n.StartsWith($"{maker}/{maker}_A-{number:X4}-{version:X2}-", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        return file == null ? null : Archive.Attributes(file, "ApplicationProgram")?.GetValueOrDefault("Name");
    }

    /// <summary>The application program that a device has.</summary>
    public ProgramPart? ProgramOf(XElement device) =>
        Program((string?)FindProduct((string?)device.Attribute("Hardware2ProgramRefId"))?.Elements().FirstOrDefault(e => e.Name.LocalName == "ApplicationProgramRef")?.Attribute("RefId"));

    /// <summary>The parameters of a device, if its program is in the file.</summary>
    public DeviceConfiguration? Configuration(XElement device) => ProgramOf(device) is { } p ? new(this, device, p) : null;

    /// <summary>Notes that a device has to be loaded again.</summary>
    /// <param name="part">Which part of what it has is not the same any more, such as ParametersLoaded.</param>
    public static void Changed(XElement device, string? part = null)
    {
        if (part != null) device.SetAttributeValue(part, null);
        device.SetAttributeValue("LastModified", Now);
    }

    // ------------------------------------------------------------ places

    /// <summary>The time of a change, as ETS writes it.</summary>
    public static string Now => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    /// <summary>The element at a path, made where it is missing, at the place that the schema has for it.</summary>
    public XElement Container(XElement from, string path)
    {
        foreach (var step in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (from.Element(from.Name.Namespace + step) is not { } next) Place(from, next = new XElement(from.Name.Namespace + step));
            from = next;
        }
        return from;
    }

    /// <summary>Puts a new part in where the schema has it.</summary>
    public void Place(XElement to, XElement part) => ProjectParts.Place(to, part);

    // ------------------------------------------------------------ new things

    /// <summary>The next identifier of a kind, such as P-04B9-0_GA-17. None is given twice, also when what had it is gone.</summary>
    public string NewId(XElement installation, string kind)
    {
        var known = IdsOf(Data.Document!);
        var prefix = $"{Id}-{(string?)installation.Attribute("InstallationId") ?? "0"}_{kind}-";
        var n = _highest.GetValueOrDefault(prefix);
        do n = After(n); while (known.ContainsKey(prefix + n.ToString(CultureInfo.InvariantCulture)));
        _highest[prefix] = n;
        return prefix + n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Whether the parts of the project have numbers. Files of ETS 4 have none, and none are brought into them.</summary>
    private bool HasPuids => _hasPuids ??= SchemaVersion >= 20 || Information.Attribute("LastUsedPuid") != null || Data.Descendants().Any(e => e.Attribute("Puid") != null);
    private bool? _hasPuids;

    /// <summary>Whether devices have a note of their group objects. ETS 4 did not know it.</summary>
    internal bool HasTrees => _hasTrees ??= SchemaVersion >= 20 || Data.Descendants(Ns + "GroupObjectTree").Any();
    private bool? _hasTrees;

    /// <summary>The number of a new part of the project, or nothing in a project without them.</summary>
    public XAttribute? NumberOfNew() => HasPuids ? new("Puid", NewPuid()) : null;

    /// <summary>What a new device says of itself besides its product and its place. Each version of ETS has other words for it.</summary>
    public IEnumerable<XAttribute> NewDevice()
    {
        yield return new("Name", "");
        if (SchemaVersion >= 13)
        {
            yield return new("Description", "");
            yield return new("Comment", "");
        }
        yield return new(NotesActive ? "IsCommunicationObjectVisibilityCalculated" : "IsActivityCalculated", YesNo(true));
        yield return new("LastModified", Now);
    }

    /// <summary>Whether each group object says itself if the parameters bring it up. Since ETS 5.7 the tree of the group objects tells it.</summary>
    internal bool NotesActive => SchemaVersion < 20;

    /// <summary>ETS 4 writes 1 and 0.</summary>
    internal string YesNo(bool yes) => SchemaVersion <= 11 ? yes ? "1" : "0" : yes ? "true" : "false";

    /// <summary>
    /// The identifier that a part of a device has in a copy of the device. Most are named after the device. Data of old
    /// plug-ins may have a GUID instead, and the file with the data has the same name: so the copy needs one of its own.
    /// </summary>
    /// <returns>Nothing for a part that is named after something else in a project.</returns>
    public static string? NameInCopy(string id, string device, string copy) =>
        id.StartsWith(device + "_", StringComparison.Ordinal) ? copy + id[device.Length..] : id.StartsWith("P-", StringComparison.Ordinal) ? null : Guid.NewGuid().ToString();

    /// <summary>The next of the numbers that ETS gives to the parts of a project and never uses twice.</summary>
    public int NewPuid()
    {
        IdsOf(Data.Document!);
        var n = After(Math.Max((int?)Information.Attribute("LastUsedPuid") ?? 0, _highest.GetValueOrDefault(Number)));
        Information.SetAttributeValue("LastUsedPuid", n);
        _highest[Number] = n;
        return n;
    }
}
