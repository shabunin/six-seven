using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace Knx.Ets.Sdk;

/// <summary>Ties the objects of the SDK to the elements of an opened project: one object for each element.</summary>
internal sealed class Model
{
    private sealed class Faces : List<DomObject>;

    private static readonly ConcurrentDictionary<Type, ConstructorInfo> Constructors = [];
    private readonly List<DomCollectionBase> _watched = [];
    // Different views can build the same device references on worker threads.
    // Use one reentrant lock for nested materialization within a project.
    internal Lock CollectionGate { get; } = new();

    public Model(KnxProject file)
    {
        File = file;
        Root = Wrap<Root>(file.Master.Document!.Root!);
        Project = Wrap<Project.Project>(file.Data);
        file.History.Edited += Edited;
        // The files of products are exchanged as a whole, which is no edit of an element.
        file.History.Changed += Renew;
    }

    public KnxProject File { get; }
    public Root Root { get; }
    public Project.Project Project { get; }
    /// <summary>Grows with every change; what was worked out for an older one has to be worked out anew.</summary>
    public int Version { get; private set; }
    /// <summary>Something has changed that is no part of the project.</summary>
    internal void Renew() => Version++;

    /// <summary>The language of the texts of products and of KNX itself.</summary>
    public CultureInfo Language { get => File.Language; set => File.Language = value; }
    /// <summary>The identifier of the app that works with the project now.</summary>
    public string CurrentApp { get; set; } = "";

    // ------------------------------------------------------------ what refers to what

    private ILookup<string, XElement>? _links;
    private readonly Dictionary<string, IReadOnlyList<ComObjectInstanceRef>> _linked = [];
    private ILookup<string, DomObject>? _holders;

    /// <summary>The group objects that are linked to a group address.</summary>
    public IReadOnlyList<ComObjectInstanceRef> LinksTo(string groupAddressId)
    {
        var all = Links[groupAddressId];
        if (_linked.TryGetValue(groupAddressId, out var known)) return known;
        return _linked[groupAddressId] = [.. all.Select(e => Wrap(e.Ancestors().First(d => d.Name.LocalName == "DeviceInstance")) is Device d ? d.Object((string)e.Attribute("RefId")!) : null).OfType<ComObjectInstanceRef>()];
    }

    public bool IsLinked(string groupAddressId) => Links.Contains(groupAddressId);

    /// <summary>The elements that name each group address. The objects for them are made when someone asks, as each needs the program of its device.</summary>
    private ILookup<string, XElement> Links
    {
        get
        {
            if (_links != null) return _links;
            _linked.Clear();
            return _links = XmlNames.Select(File.Data, "/ComObjectInstanceRef").Where(e => e.Attribute("Links") != null || e.HasElements)
                .SelectMany(e => ComObjectInstanceRef.LinksOf(e).Select(FindElement).OfType<XElement>().Select(g => (string)g.Attribute("Id")!).Distinct().Select(id => (id, e))).ToLookup(l => l.id, l => l.e);
        }
    }

    /// <summary>The building part and the trade that name a device.</summary>
    public IEnumerable<DomObject> HolderOf(string deviceId) =>
        (_holders ??= XmlNames.Select(File.Data, "/DeviceInstanceRef").ToLookup(e => (string?)e.Attribute("RefId") ?? "", e => Wrap(e.Parent)!))[deviceId];

    public bool IsLive(XElement e) => e.Document is not { } d || d == File.Data.Document || d == File.Information.Document;

    // ------------------------------------------------------------ objects for elements

    public T Wrap<T>(XElement e) where T : DomObject => (T)Wrap(e, typeof(T));
    public DomObject? Wrap(XElement? e) => e == null || XmlNames.TypeOf(e) is not { } t ? null : Wrap(e, t);

    private DomObject Wrap(XElement e, Type type)
    {
        // project.xml has an element Project too.
        if (type == typeof(Project.Project)) e = File.Data;
        // In the files of products the manufacturer is only named.
        if (type == typeof(Product.Manufacturer) && (string?)e.Attribute("RefId") is { } id && File.FindProduct(id) is { } real) e = real;
        lock (_watched)
        {
            var faces = e.Annotation<Faces>();
            if (faces?.Find(f => f.GetType() == type) is { } known) return known;
            if (faces == null) e.AddAnnotation(faces = []);
            var made = Create(type, e, null);
            faces.Add(made);
            return made;
        }
    }

    /// <summary>An object for something that has no element, or that needs to know who made it.</summary>
    public T Create<T>(XElement e, DomObject? owner) where T : DomObject => (T)Create(typeof(T), e, owner);

    public DomObject Create(Type type, XElement e, DomObject? owner)
    {
        var made = (DomObject)Constructors.GetOrAdd(type, t => t.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, []) ?? throw new MissingMethodException(t.Name, ".ctor")).Invoke(null);
        (made.Xml, made.Model, made.Owner) = (e, this, owner);
        return made;
    }

    /// <summary>Ties an object that was made with Create to its element, so that it hears of changes.</summary>
    public static void Tie(XElement e, DomObject o)
    {
        var faces = e.Annotation<Faces>();
        if (faces == null) e.AddAnnotation(faces = []);
        if (!faces.Contains(o)) faces.Add(o);
    }

    public XElement? FindElement(string? id) => string.IsNullOrEmpty(id) ? null : id.StartsWith("M-", StringComparison.Ordinal) ? File.FindProduct(id) : File.Find(id) ?? File.FindMaster(id);
    public DomObject? Find(string? id) => Wrap(FindElement(id));

    // ------------------------------------------------------------ changes

    private void Edited(XObject x, XElement? around, XObjectChange change)
    {
        Version++;
        if (x is not XAttribute { Name.LocalName: not "Links" and not "GroupAddressRefId" and not "Id" }) (_links, _holders) = (null, null);
        if (x is XAttribute a && around != null)
        {
            if (around == File.Information) Project.RaiseFor(a.Name.LocalName);
            foreach (var f in around.Annotation<Faces>()?.ToArray() ?? []) f.RaiseFor(a.Name.LocalName);
        }
        else if (x is XElement { Name.LocalName: "ParameterInstanceRef" or "ComObjectInstanceRef" } part)
            foreach (var d in around?.Parent?.Annotation<Faces>()?.OfType<Device>().ToArray() ?? []) d.PartChanged(part);
        foreach (var c in _watched.ToArray()) c.Compare();
    }

    /// <summary>All objects that stand for elements below this one and have been asked for.</summary>
    public static IEnumerable<T> Below<T>(XElement e) => e.Descendants().SelectMany(d => (IEnumerable<DomObject>?)d.Annotation<Faces>() ?? []).OfType<T>();

    public void Watch(DomCollectionBase c, bool on) { if (on) _watched.Add(c); else _watched.Remove(c); }

    public T Edit<T>(string description, Func<T> work) => File.History.Do(StepNames.Of(description), work);
    public void Edit(string description, Action work) => File.History.Do(StepNames.Of(description), work);

    // ------------------------------------------------------------ making and removing elements

    public XNamespace Ns => File.Ns;

    /// <summary>A new element with an identifier and a number of its own.</summary>
    public XElement New(string name, string kind, XElement installation, params object?[] content) =>
        new(Ns + name, new XAttribute("Id", File.NewId(installation, kind)), content, File.NumberOfNew());

    /// <summary>A copy of an element in which everything has identifiers of its own.</summary>
    /// <param name="renamed">The identifier of what the source is a part of, and that of what the copy is for, when they are not the same.</param>
    public XElement Copy(XElement source, XElement installation, (string Old, string New)? renamed = null)
    {
        var copy = new XElement(source);
        foreach (var d in copy.DescendantsAndSelf().Where(e => e.Name.LocalName == "DeviceInstance")) Forget(d);
        var around = new List<(string Old, string New)>();
        if (renamed is { } r) around.Add(r);
        foreach (var e in copy.DescendantsAndSelf().ToList())
        {
            if ((string?)e.Attribute("Id") is { } id && (id.StartsWith(File.Id, StringComparison.Ordinal) || e.Name.LocalName == "BinaryData"))
            {
                var last = id[(id.LastIndexOf('_') + 1)..];
                string now;
                var of = around.Find(a => id.StartsWith(a.Old + "_", StringComparison.Ordinal));
                if (e.Name.LocalName != "BinaryData") now = of.Old != null ? KnxProject.NameInCopy(id, of.Old, of.New)! : File.NewId(installation, last[..last.IndexOf('-')]);
                else
                {
                    // What an app keeps with a device is named after it, and lies in a file of that name.
                    if ((string?)e.Attribute("DoNotCopy") is "true" or "1") { e.Remove(); continue; }
                    now = KnxProject.NameInCopy(id, of.Old ?? id, of.New ?? "") ?? throw new InvalidOperationException($"{id} cannot be copied without its device.");
                    if (File.Archive.Read(File.BinaryFile(id)) is { } data) File.SetFile(File.BinaryFile(now), data);
                }
                around.Add((id, now));
                e.SetAttributeValue("Id", now);
            }
            if (e.Attribute("Puid") != null) e.SetAttributeValue("Puid", File.NewPuid());
        }
        return copy;
    }

    /// <summary>Takes out of a copied device what belongs to the one that it was copied from: what was loaded into it, and its key.</summary>
    public static void Forget(XElement device)
    {
        foreach (var name in new[] { "SerialNumber", "LoadedImage", "CheckSums", "LastDownload", "ApplicationProgramLoaded", "CommunicationPartLoaded", "IndividualAddressLoaded", "MediumConfigLoaded", "ParametersLoaded" }) device.SetAttributeValue(name, null);
        if (device.Elements().FirstOrDefault(e => e.Name.LocalName == "Security") is not { } security) return;
        foreach (var a in security.Attributes().Where(a => a.Name.LocalName is "SequenceNumber" || a.Name.LocalName.StartsWith("Loaded", StringComparison.Ordinal)).ToList()) a.Remove();
        // Two devices never share a key.
        if ((string?)security.Attribute("ToolKey") is { Length: > 0 }) security.SetAttributeValue("ToolKey", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)));
    }

    /// <summary>The binary data that others use as well as those that are removed. Files that we have made before may have two devices with the same.</summary>
    private HashSet<string> Kept(List<XElement> removed)
    {
        if (!removed.SelectMany(e => e.DescendantsAndSelf()).Any(e => e.Name.LocalName == "BinaryData")) return [];
        var gone = removed.SelectMany(e => e.DescendantsAndSelf()).ToHashSet();
        return [.. File.Data.Descendants().Where(e => e.Name.LocalName == "BinaryData" && !gone.Contains(e)).Select(e => (string?)e.Attribute("Id")).OfType<string>()];
    }

    /// <summary>Removes elements with all that refers to them.</summary>
    public void Remove(IEnumerable<XElement> elements)
    {
        var all = elements.Where(e => e.Parent != null).ToList();
        var ids = new HashSet<string>(all.SelectMany(e => e.DescendantsAndSelf()).Select(e => (string?)e.Attribute("Id")).OfType<string>());
        var data = all.SelectMany(e => e.DescendantsAndSelf()).Where(e => e.Name.LocalName == "BinaryData").Select(e => (string?)e.Attribute("Id")).OfType<string>().ToList();
        // What others have still is looked for in the whole project, so only when there is something to look for.
        if (data.Count > 0) foreach (var file in data.Except(Kept(all)).Select(File.BinaryFile).Where(File.Archive.Has).ToList()) File.SetFile(file, null);
        foreach (var id in ids.ToArray()) if (id.IndexOf('_') is var i and > 0) ids.Add(id[(i + 1)..]);
        foreach (var e in all) e.Remove();
        if (ids.Count == 0) return;
        // Nothing is changed before all is found: a list of all elements of a big project is long, and what refers to a few of them is not.
        var known = ids.GetAlternateLookup<ReadOnlySpan<char>>();
        bool IsNamed(ReadOnlySpan<char> list) { foreach (var part in list.Split(' ')) if (known.Contains(list[part])) return true; return false; }
        var found = new List<(XElement, XAttribute)>();
        foreach (var e in File.Data.Descendants())
            for (var a = e.FirstAttribute; a != null; a = a.NextAttribute)
            {
                var name = a.Name.LocalName;
                // Only the links are a list, and most of the attributes are none of these.
                if (name.Length is not (5 or 11 or 17) || name is not ("RefId" or "Links" or "DefaultLine" or "GroupAddressRefId" or "DefaultGroupRange")) continue;
                if (name != "Links" ? ids.Contains(a.Value) : IsNamed(a.Value)) found.Add((e, a));
            }
        foreach (var (e, a) in found)
            switch (a.Name.LocalName)
            {
                case "RefId" when e.Name.LocalName is "DeviceInstanceRef" or "GroupAddressRef" && ids.Contains(a.Value):
                    if (e.Parent != null) e.Remove();
                    break;
                // The links of older projects.
                case "GroupAddressRefId" when ids.Contains(a.Value) && e.Parent != null:
                    var of = e.Ancestors().FirstOrDefault(d => d.Name.LocalName == "DeviceInstance");
                    e.Remove();
                    if (of != null) KnxProject.Changed(of, "CommunicationPartLoaded");
                    break;
                case "Links" when a.Value.Split(' ') is var links && links.Any(ids.Contains):
                    a.Value = string.Join(' ', links.Where(l => !ids.Contains(l)));
                    if (a.Value.Length == 0) a.Remove();
                    if (e.Ancestors().FirstOrDefault(d => d.Name.LocalName == "DeviceInstance") is { } device) KnxProject.Changed(device, "CommunicationPartLoaded");
                    break;
                case "DefaultLine" or "DefaultGroupRange" when ids.Contains(a.Value):
                    a.Remove();
                    break;
            }
    }

    /// <summary>The element at a path, made where it is missing, at the place that the schema has for it.</summary>
    public XElement Container(XElement from, string path) => File.Container(from, path);
}
