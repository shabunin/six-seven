using System.Xml.Linq;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A thing of a project that has an identifier, such as a device or a room, apart from the things in it.</summary>
internal sealed class ProjectThing(string id, XElement xml, ProjectThing? parent, string place)
{
    public string Id { get; } = id;
    public string Kind => Xml.Name.LocalName;
    public XElement Xml { get; } = xml;
    public ProjectThing? Parent { get; } = parent;
    /// <summary>The names of the elements between it and its parent.</summary>
    public string Place { get; } = place;
    public List<ProjectThing> Children { get; } = [];
    /// <summary>What it consists of. The first is the thing itself, and has no path.</summary>
    public Dictionary<string, ProjectPart> Parts { get; } = [];
    public IEnumerable<ProjectThing> Self() => Children.SelectMany(c => c.Self()).Prepend(this);
}

/// <summary>An element that belongs to a thing, with its attributes. Text in it goes under an empty name.</summary>
internal sealed record ProjectPart(string Path, XElement Xml, IReadOnlyDictionary<string, string> Values);

/// <summary>A project taken to pieces, so that two states of it can be compared piece by piece.</summary>
internal sealed class ProjectState
{
    /// <summary>The place of a thing, as if it were an attribute.</summary>
    public const string Above = "^";
    /// <summary>What is in the file of something that an app keeps with a device.</summary>
    public const string FileHash = "#";
    /// <summary>Stands for the project itself, which has no identifier among the things in it.</summary>
    public const string Itself = "P";
    /// <summary>Under this, as if it were an identifier, the files are asked for that the user keeps in the project.</summary>
    public const string UserFiles = "UserFiles/";
    /// <summary>With this begins what the data of an app are known by.</summary>
    public const string DataOfApp = "D-";

    private static readonly HashSet<string> Kinds = ["Area", "Line", "Segment", "DeviceInstance", "Space", "BuildingPart", "Function", "Trade", "GroupRange", "GroupAddress"];
    // The first follows from the parameters, so it is made anew. The second says what was done to the project there.
    private static readonly HashSet<string> Made = ["GroupObjectTree", "ProjectTraces"];
    /// <summary>What parts of the project itself are known by.</summary>
    private static readonly Dictionary<string, string[]> Keys = new() { ["ToDoItem"] = ["Description"], ["HistoryEntry"] = ["Date", "Text"], ["Tag"] = ["Text"], ["UserFile"] = ["Filename"], ["DeviceCertificate"] = ["SerialNumber"], ["AddinData"] = ["AddinId", "Name"] };

    private readonly Func<string, string?> _hashOf;
    private readonly List<ProjectThing> _all = [];
    private readonly Dictionary<string, ProjectThing> _byId = [];

    /// <param name="hashOf">Tells what is in the file of an identifier, null for no file.</param>
    /// <param name="information">What is known of the project itself. Without it that is left out.</param>
    public ProjectState(XElement project, Func<string, string?> hashOf, XElement? information = null)
    {
        _hashOf = hashOf;
        if (information != null) Read(information, Itself, null, "");
        foreach (var i in project.Descendants().Where(e => e.Name.LocalName == "Installation").ToList()) Read(i, $"I-{(string?)i.Attribute("InstallationId") ?? "0"}", null, "");
    }

    private ProjectState(Func<string, string?> hashOf) => _hashOf = hashOf;

    /// <summary>Two states put together: some things are as they are in the second one, and all others as in the first.</summary>
    public ProjectState(ProjectState most, ProjectState other, IReadOnlySet<string> some) : this(most._hashOf)
    {
        foreach (var t in most._all.Where(t => !some.Contains(t.Id)).Concat(other._all.Where(t => some.Contains(t.Id)))) if (_byId.TryAdd(t.Id, t)) _all.Add(t);
    }

    /// <summary>One thing alone, as it is now.</summary>
    public static ProjectThing Of(XElement thing, Func<string, string?> hashOf)
    {
        var state = new ProjectState(hashOf);
        state.Read(thing, IdOf(thing)!, null, "");
        return state._all[0];
    }

    /// <summary>All things, those above before those below.</summary>
    public IReadOnlyList<ProjectThing> All => _all;
    public ProjectThing? this[string id] => _byId.GetValueOrDefault(id);

    /// <summary>What a thing is known by. Null for what is only a part of one.</summary>
    public static string? IdOf(XElement e) => Kinds.Contains(e.Name.LocalName) ? (string?)e.Attribute("Id")
        // Each piece can be taken by itself, but it has only a name, and only within its app.
        : AppData.Is(e) && !AppData.IsNote(e) ? $"{DataOfApp}{AppData.AppOf(e)}|{AppData.NameOf(e)}" : null;
    public static bool IsThing(XElement e) => IdOf(e) != null;
    /// <summary>The thing that an element belongs to.</summary>
    public static XElement? ThingOf(XElement e) => e.AncestorsAndSelf().FirstOrDefault(IsThing);

    private void Read(XElement xml, string id, ProjectThing? parent, string place)
    {
        var thing = new ProjectThing(id, xml, parent, place);
        // Two with the same identifier are an error of the file. The first one counts.
        if (!_byId.TryAdd(id, thing)) return;
        _all.Add(thing);
        parent?.Children.Add(thing);
        var values = ValuesOf(xml);
        if (parent != null) values[Above] = $"{parent.Id}|{place}";
        thing.Parts[""] = new("", xml, values);
        Below(xml, "", "");

        void Below(XElement around, string path, string names)
        {
            foreach (var e in around.Elements())
            {
                var name = names.Length == 0 ? e.Name.LocalName : $"{names}/{e.Name.LocalName}";
                if (IdOf(e) is { } its) { Read(e, its, thing, names); continue; }
                if (Made.Contains(e.Name.LocalName) || AppData.IsNote(e)) continue;
                var own = $"{path}/{KeyOf(e)}";
                var values = ValuesOf(e);
                if (values.Count > 0)
                {
                    var (first, n) = (own, 1);
                    while (thing.Parts.ContainsKey(own)) own = $"{first}#{++n}";
                    thing.Parts[own] = new(own, e, values);
                }
                Below(e, own, name);
            }
        }
    }

    private Dictionary<string, string> ValuesOf(XElement e)
    {
        var values = e.Attributes().Where(a => !a.IsNamespaceDeclaration).ToDictionary(a => a.Name.LocalName, a => a.Value);
        if (!e.HasElements && e.Value.Length > 0) values[""] = e.Value;
        if (FileOf(e) is { } file && _hashOf(file) is { } hash) values[FileHash] = hash;
        return values;
    }

    /// <summary>What the file is asked for with that belongs to an element. Null when none does.</summary>
    public static string? FileOf(XElement e) => e.Name.LocalName switch { "BinaryData" => (string?)e.Attribute("Id"), "UserFile" => UserFiles + (string?)e.Attribute("Filename"), _ => null };

    /// <summary>What an element is known by among its neighbours.</summary>
    public static string KeyOf(XElement e)
    {
        if (Keys.TryGetValue(e.Name.LocalName, out var keys)) return $"{e.Name.LocalName}[{string.Join(' ', keys.Select(k => (string?)e.Attribute(k)))}]";
        foreach (var name in new[] { "Id", "RefId", "GroupAddressRefId", "Address", "Name" }) if ((string?)e.Attribute(name) is { } value) return $"{e.Name.LocalName}[{value}]";
        return e.Name.LocalName;
    }
}
