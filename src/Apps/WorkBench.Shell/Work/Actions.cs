using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

/// <summary>What something in a project is, as far as it matters for what can be done with it.</summary>
[Flags]
internal enum Thing
{
    None = 0,
    Area = 1, Line = 1 << 1, Segment = 1 << 2, Device = 1 << 3, GroupObject = 1 << 4,
    /// <summary>It has middle groups, and no addresses of its own.</summary>
    MainGroup = 1 << 5,
    /// <summary>It has addresses: a middle group, or a main group in a project without middle groups.</summary>
    MiddleGroup = 1 << 6,
    /// <summary>A range in a project with free addresses. It has ranges and addresses.</summary>
    GroupRange = 1 << 7,
    GroupAddress = 1 << 8,
    BuildingPart = 1 << 9, Function = 1 << 10, FunctionAddress = 1 << 11, Trade = 1 << 12,

    // The parts of the tree that all the others are in.
    Topology = 1 << 13, WithoutLine = 1 << 14, GroupAddresses = 1 << 15, Buildings = 1 << 16, Trades = 1 << 17,
    /// <summary>A search folder that has found devices.</summary>
    DeviceFolder = 1 << 18,

    Groups = MainGroup | MiddleGroup | GroupRange,
    /// <summary>Devices, and all that can have devices in it.</summary>
    WithDevices = Area | Line | Segment | Device | BuildingPart | Trade,
    Things = WithDevices | GroupObject | Groups | GroupAddress | Function | FunctionAddress,
    Places = Topology | WithoutLine | GroupAddresses | Buildings | Trades | DeviceFolder,
    Everything = Things | Places,
}

/// <summary>What the user has chosen: things of the project, which can be of different kinds, or a part of the tree that is no thing itself.</summary>
/// <param name="place">The part of the tree, when there are no things.</param>
/// <param name="name">What the tree calls it.</param>
internal sealed class Chosen(IReadOnlyList<DomObject> things, object? place = null, string? name = null)
{
    public static readonly Chosen Nothing = new([]);

    public IReadOnlyList<DomObject> Things { get; } = things;
    /// <summary>Where something new goes.</summary>
    public object? Target => Things is [var first, ..] ? first : place;
    /// <summary>All kinds that are among them.</summary>
    public Thing Kinds { get; } = things.Count > 0 ? things.Aggregate(Thing.None, (all, t) => all | KindOf(t)) : KindOf(place);
    public bool IsOne => Things.Count == 1 || Things.Count == 0 && place != null;

    /// <summary>For rows of a panel with a tree of its own: the line of the tree that the table is of, as <see cref="ProjectNode.Key"/>.</summary>
    public object? Within { get; init; }

    /// <summary>Those that are of some kinds.</summary>
    public Chosen Only(Thing kinds) => Things.Count == 0 ? (Kinds & kinds) != 0 ? this : Nothing : With(Things.Where(t => (KindOf(t) & kinds) != 0));
    /// <summary>Each kind for itself.</summary>
    public IReadOnlyList<Chosen> Parts => [.. Things.GroupBy(KindOf).Select(With)];
    private Chosen With(IEnumerable<DomObject> some) => new([.. some]) { Within = Within };

    /// <summary>The devices among them and in them, by their address. For a part of the tree they are those that its table lists.</summary>
    public IReadOnlyList<Device> Devices => _devices ??= [.. (Things.Count > 0 ? Things.SelectMany(DevicesOf).Distinct() : Listed?.Invoke() ?? []).OrderBy(d => d.IndividualAddress)];
    private IReadOnlyList<Device>? _devices;
    public Func<IEnumerable<Device>>? Listed { get; init; }

    private static IEnumerable<Device> DevicesOf(DomObject o) => o switch
    {
        Device d => [d],
        ComObjectInstanceRef c => [c.Parent],
        _ => o.Element().Descendants().Where(e => e.Name.LocalName is "DeviceInstance" or "DeviceInstanceRef")
            .Select(e => o.Workspace().Find((string?)e.Attribute(e.Name.LocalName == "DeviceInstance" ? "Id" : "RefId") ?? "")).OfType<Device>(),
    };

    /// <summary>How it is told to the user: the name of one thing, or how many there are of each kind.</summary>
    public string Text => Things.Count switch { 0 => name ?? "", 1 => NameOf(Things[0]), _ => Count(Things) };

    /// <summary>2 devices, 3 group addresses.</summary>
    public static string Count(IReadOnlyList<DomObject> things)
    {
        var kinds = things.GroupBy(WordOf).Select(g => $"{g.Count()} {(g.Count() == 1 ? g.Key.One : g.Key.Many)}").ToList();
        return kinds.Count <= 3 ? string.Join(", ", kinds) : $"{things.Count} objects";
    }

    public static string NameOf(DomObject o) => o switch
    {
        Device d => $"{d.IndividualAddressString} {ProjectTree.NameOf(d)}".Trim(),
        ComObjectInstanceRef c => $"{c.Number}: {Workbench.NameFor(c)}",
        GroupRange { ParentRange: { } up } r => $"{up.Address}/{r}",
        GroupAddressRef { GroupAddress: { } g } => $"{g}",
        _ => $"{o}",
    };

    public static Thing KindOf(object? what) => what switch
    {
        Device => Thing.Device,
        GroupAddress => Thing.GroupAddress,
        ComObjectInstanceRef => Thing.GroupObject,
        Area => Thing.Area,
        Line => Thing.Line,
        Segment => Thing.Segment,
        GroupRange r => r.Type switch
        {
            GroupRange.GroupRangeType.ThreeLevelMainGroup => Thing.MainGroup,
            GroupRange.GroupRangeType.Free => Thing.GroupRange,
            _ => Thing.MiddleGroup,
        },
        BuildingPart => Thing.BuildingPart,
        BuildingFunction => Thing.Function,
        GroupAddressRef => Thing.FunctionAddress,
        Trade => Thing.Trade,
        Place p => p.Part switch
        {
            Part.Topology => Thing.Topology,
            Part.WithoutLine => Thing.WithoutLine,
            Part.GroupAddresses => Thing.GroupAddresses,
            Part.Buildings => Thing.Buildings,
            Part.Trades => Thing.Trades,
            _ => Thing.None,
        },
        SearchFolder { IsForGroups: false } => Thing.DeviceFolder,
        _ => Thing.None,
    };

    /// <summary>What a thing is called, for one and for several.</summary>
    public static (string One, string Many) WordOf(DomObject o)
    {
        if (o is BuildingPart b) return Some(Workbench.KindOf(b).ToLowerInvariant());
        if (o is GroupRange { Type: GroupRange.GroupRangeType.TwoLevelMainGroup }) return Some("main group");
        return KindOf(o) is var kind and not Thing.None ? WordOf(kind) : Some(Fields.Words(o.GetType().Name).ToLowerInvariant());
        static (string, string) Some(string word) => (word, $"{word}s");
    }

    public static (string One, string Many) WordOf(Thing kind) => kind switch
    {
        Thing.Area => ("area", "areas"),
        Thing.Line => ("line", "lines"),
        Thing.Segment => ("segment", "segments"),
        Thing.Device => ("device", "devices"),
        Thing.GroupObject => ("group object", "group objects"),
        Thing.MainGroup => ("main group", "main groups"),
        Thing.MiddleGroup => ("middle group", "middle groups"),
        Thing.GroupRange => ("group range", "group ranges"),
        Thing.GroupAddress => ("group address", "group addresses"),
        Thing.BuildingPart => ("building part", "building parts"),
        Thing.Function => ("function", "functions"),
        Thing.FunctionAddress => ("group address of a function", "group addresses of functions"),
        Thing.Trade => ("trade", "trades"),
        _ => ("object", "objects"),
    };
}

/// <summary>
/// Something that can be done. Most of it is done with what is chosen, and then it says itself what that can be. So the menus,
/// the keys, the toolbar and the quick menu all ask here, and a choice of different kinds has what is there for each of them.
/// </summary>
internal sealed class Act(string header, Action<Chosen> work, string gesture = "", Key key = Key.None, ModifierKeys modifiers = ModifierKeys.None)
{
    /// <summary>Something that has nothing to do with what is chosen.</summary>
    public Act(string header, Func<bool> can, Action work, string gesture = "") : this(header, _ => work(), gesture) => Lacks = _ => can() ? null : "";

    /// <summary>How it stands in a menu, with the letter that opens it there.</summary>
    public string Header => header;
    /// <summary>How it is called where no menu stands around it.</summary>
    public string Name { get; init; } = header.Replace("__", "\0", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace('\0', '_');
    public string Gesture => gesture;
    public Key Key => key;
    public ModifierKeys Modifiers => modifiers;
    /// <summary>The picture before it in a menu.</summary>
    public ImageSource? Icon { get; init; }
    /// <summary>For something that is on or off: which of them it is now.</summary>
    public Func<bool>? IsOn { get; init; }

    /// <summary>The kinds of things that it is done with. None: it has nothing to do with what is chosen.</summary>
    public Thing Of { get; init; }
    /// <summary>The kinds of which it takes only one at a time.</summary>
    public Thing One { get; init; }
    /// <summary>For what the kind alone does not tell: only a coupler has a filter table. Where it says no, there is nothing that could be done to change that.</summary>
    public Func<Chosen, bool>? Fits { get; init; }
    /// <summary>It is done without a choice too. <see cref="Of"/> only tells what it is offered for.</summary>
    public bool IsFree { get; init; }
    /// <summary>Why it cannot be done right now, or null: there is no bus, or the devices have no address. An empty text is a reason that nobody has to be told.</summary>
    public Func<Chosen, string?>? Lacks { get; init; }
    /// <summary>It changes the project, so it is not there where nothing may be changed.</summary>
    public bool Changes { get; init; }
    /// <summary>Why nothing may be changed in the project now, or null. All that change it get this from the window.</summary>
    public Func<string?>? Locked { get; set; }
    /// <summary>What has to be chosen for it, such as "a device".</summary>
    public string? Wants { get; init; }
    /// <summary>Says for the quick menu what it does it with or where, when that is not simply what is chosen.</summary>
    public Func<Chosen, string?>? Tells { get; init; }
    /// <summary>For a download: whether a device has already what it brings.</summary>
    public Func<Device, bool>? IsLoaded { get; init; }
    /// <summary>Other words that people look for it by.</summary>
    public string? Also { get; init; }
    /// <summary>What has to be chosen before it can be done, for the quick menu. A menu and a key open a window for it, or the quick menu right at this step.</summary>
    public Func<Chosen, QuickStep>? Asks { get; init; }
    /// <summary>The panel that it only goes to. The quick menu has a line for the panel itself.</summary>
    public string? Panel { get; init; }

    /// <summary>Whether it is there for all of what is chosen.</summary>
    public bool Covers(Chosen c) => c.Kinds != Thing.None && (c.Kinds & ~Of) == Thing.None && (c.IsOne || (c.Kinds & One) == Thing.None) && Fits?.Invoke(c) != false;

    /// <summary>What it can be done with: all that is chosen, or the part of it that it is for, or nothing.</summary>
    public Chosen For(Chosen c) => Covers(c) ? c : c.Only(Of) is var some && Covers(some) ? some : Chosen.Nothing;

    /// <summary>Why it cannot be done with this now, or null.</summary>
    public string? WhyNot(Chosen c)
    {
        if (Changes && Locked?.Invoke() is { } locked) return locked;
        if (Of == Thing.None || IsFree || Covers(c)) return Lacks?.Invoke(c);
        var some = c.Only(Of);
        if (some.Kinds == Thing.None) return $"Select {Wants ?? Needed} first";
        if (!some.IsOne && (some.Kinds & One) != Thing.None) return $"Only for one {Chosen.WordOf(some.Things[0]).One} at a time";
        if (some.Things.Count < c.Things.Count) return $"Not available for {Chosen.WordOf(c.Things.First(t => (Chosen.KindOf(t) & Of) == Thing.None)).Many}";
        return Wants != null ? $"Only for {Wants}" : $"Not available for this {(some.IsOne ? some.Things is [var it] ? Chosen.WordOf(it).One : "section" : "selection")}";
    }

    public bool Can(Chosen c) => WhyNot(c) == null;

    public void Do(Chosen c) => work(c);

    /// <summary>The first of its kinds, with "a" or "an" before it.</summary>
    private string Needed
    {
        get
        {
            var word = Chosen.WordOf(Of & (Thing)(-(int)Of)).One;
            return $"{(word[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an" : "a")} {word}";
        }
    }
}
