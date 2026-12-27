using System.Globalization;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

/// <summary>What all objects of one run have in common: the project, what was found in it, and what has been changed.</summary>
internal sealed class Scope
{
    private readonly Dictionary<DomObject, ApiObject> _made = [];
    private Dictionary<ushort, GroupAddress>? _addresses;
    /// <summary>Two have the same address. That must not be, but there are such files.</summary>
    private bool _hasTwins;
    private Dictionary<string, Device>? _devices;

    public Scope(Knx.Ets.Sdk.Project.Project dom)
    {
        Dom = dom;
        Installation = dom.DefaultInstallation;
        Project = new(this, dom);
        _made[dom] = Project;
    }

    public Knx.Ets.Sdk.Project.Project Dom { get; }
    public ProjectApi Project { get; }
    public KnxMasterData Master => Dom.Root.KnxMasterData;

    public Installation Installation
    {
        get;
        set { field = value; (_addresses, _devices) = (null, null); }
    }

    // ------------------------------------------------------------ what has been changed

    /// <summary>More than these are only counted.</summary>
    public const int KeptChanges = 5000;
    public List<ScriptChange> Changes { get; private set; } = [];
    public int ChangeCount { get; private set; }
    /// <summary>What went to the bus, or would have gone there. It cannot be taken back.</summary>
    public int SentCount { get; private set; }
    /// <summary>The same as somebody can be asked for it.</summary>
    public List<BusWish> ToBus { get; private set; } = [];
    /// <summary>The products that this run has brought into the project. Its own lists know them only after that.</summary>
    public List<CatalogItem> Brought { get; private set; } = [];

    /// <summary>Begins to count anew, and forgets what others may have changed meanwhile.</summary>
    public void Refresh() => (Changes, ChangeCount, SentCount, ToBus, Brought, _addresses, _devices) = ([], 0, 0, [], [], null, null);

    public void Note(ChangeKind kind, string what, string detail = "")
    {
        ChangeCount++;
        if (Changes.Count < KeptChanges) Changes.Add(new(kind, what, detail));
    }

    public void Sent(string what, BusWish wish)
    {
        SentCount++;
        if (Changes.Count < KeptChanges) Changes.Add(new(ChangeKind.Send, what, wish.Part.Text));
        if (ToBus.Count < KeptChanges) ToBus.Add(wish);
    }

    // ------------------------------------------------------------ objects

    public T Of<T>(DomObject dom) where T : ApiObject => (T)Of(dom)!;

    /// <summary>The object that scripts have for one of the project; the same one each time.</summary>
    public ApiObject? Of(DomObject? dom)
    {
        if (dom is null) return null;
        if (_made.TryGetValue(dom, out var known)) return known;
        ApiObject? made = dom switch
        {
            Device d => new DeviceApi(this, d),
            GroupAddress g => new GroupAddressApi(this, g),
            GroupRange r => new GroupApi(this, r),
            ComObjectInstanceRef o => new GroupObjectApi(this, o),
            ParameterInstanceRef p => new ParameterApi(this, p),
            ChannelInstance c => new ChannelApi(this, c),
            Area a => new AreaApi(this, a),
            Line l => new LineApi(this, l),
            Segment s => new SegmentApi(this, s),
            BuildingPart b => new SpaceApi(this, b),
            BuildingFunction f => new FunctionApi(this, f),
            Trade t => new TradeApi(this, t),
            BusInterface i => new InterfaceApi(this, i),
            CatalogItem i => new ProductApi(this, i),
            DatapointType or DatapointSubtype => new DatapointTypeApi(this, dom),
            ToDoItem t => new TodoApi(this, t),
            _ => null,
        };
        if (made != null) _made[dom] = made;
        return made;
    }

    public T[] All<T>(IEnumerable<DomObject> all) where T : ApiObject => [.. all.Select(Of<T>)];

    /// <summary>The products that a project has, and devices can be added of.</summary>
    public static IEnumerable<CatalogItem> ProductsOf(Knx.Ets.Sdk.Project.Project dom) => dom.Root.Manufacturers.Of<Manufacturer>().SelectMany(m => m.AllCatalogItems.Of<CatalogItem>());

    // ------------------------------------------------------------ finding by address

    public IReadOnlyDictionary<ushort, GroupAddress> Addresses
    {
        get
        {
            if (_addresses != null) return _addresses;
            _addresses = [];
            _hasTwins = false;
            foreach (var g in Installation.AllGroupAddresses) if (!_addresses.TryAdd(g.Address, g)) _hasTwins = true;
            return _addresses;
        }
    }

    public IReadOnlyDictionary<string, Device> Devices
    {
        get
        {
            if (_devices != null) return _devices;
            _devices = [];
            foreach (var d in Installation.AllDevices) if (d.IndividualAddress != null) _devices.TryAdd(d.IndividualAddressString, d);
            return _devices;
        }
    }

    public void Added(GroupAddress g) => _addresses?.TryAdd(g.Address, g);
    public void Removed(ushort address) { if (_hasTwins) _addresses = null; else _addresses?.Remove(address); }
    public void AddressesChanged() => _addresses = null;
    public void DevicesChanged() => _devices = null;

    /// <summary>The address of a group address, in whichever way it is written.</summary>
    public static ushort? AddressOf(string text) => GroupAddressValue.TryParse(text.Trim(), out var a) ? a.Address : null;
    public string Text(int address) => new GroupAddressValue((ushort)address) is var a ? Dom.GroupAddressStyle switch
    {
        GroupAddressStyle.ThreeLevel => a.ThreeLevelString,
        GroupAddressStyle.TwoLevel => a.TwoLevelString,
        _ => a.NumericString,
    } : "";

    // ------------------------------------------------------------ data types and media

    /// <summary>1.001, 1, DPT-1 and DPST-1-1 are all good.</summary>
    public DomObject? FindType(string text)
    {
        var parts = text.Trim().Replace("DPST-", "", StringComparison.OrdinalIgnoreCase).Replace("DPT-", "", StringComparison.OrdinalIgnoreCase).Replace("DPT", "", StringComparison.OrdinalIgnoreCase).Trim().Split('.', '-');
        if (parts.Length > 2 || !uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var main) || Master.DatapointTypes.Of<DatapointType>().FirstOrDefault(t => t.Number == main) is not { } type) return null;
        if (parts.Length == 1 || parts[1] is "*" or "xxx" or "x" or "") return type;
        return uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var sub) ? type.DatapointSubtypes.Of<DatapointSubtype>().FirstOrDefault(s => s.Number == sub) : null;
    }

    public DomObject TypeOf(string text) => FindType(text) ?? throw new ScriptMistake($"Unknown data type \"{text}\". Examples: \"1.001\", or \"1\" for any type with 1 bit. project.datapointTypes() returns all types.");

    public static string? NameOf(DomObject? type) => type switch
    {
        DatapointSubtype s => $"{s.Parent.Number}.{s.Number:000}",
        DatapointType t => t.Number.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    public MediumType MediumOf(string name) => Master.MediumTypes.Of<MediumType>().FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ScriptMistake($"Unknown medium \"{name}\". Available: {string.Join(", ", Master.MediumTypes.Of<MediumType>().Select(m => m.Name))}.");

    /// <summary>1 bit, 4 bits, 1 byte, 14 bytes.</summary>
    public static string NameOf(ObjectSize size)
    {
        var name = size.ToString();
        if (!name.StartsWith("Size", StringComparison.Ordinal)) return "variable";
        var n = new string([.. name.Skip(4).TakeWhile(char.IsDigit)]);
        return $"{n} {(name.Contains("Bit", StringComparison.Ordinal) ? "bit" : "byte")}{(n == "1" ? "" : "s")}";
    }

    public static int BitsOf(ObjectSize size)
    {
        var name = NameOf(size).Split(' ');
        return int.TryParse(name[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? name[1].StartsWith("bit", StringComparison.Ordinal) ? n : n * 8 : 0;
    }

    /// <summary>The only one of those that fit. A script that means one thing must not get another by chance.</summary>
    public static T Only<T>(IReadOnlyList<T> found, string what, string name, Func<IEnumerable<string>> known, string hint = "") where T : ApiObject => found.Count switch
    {
        1 => found[0],
        0 => throw new ScriptMistake($"{Near.Capital(what)} \"{name}\" does not exist.{Near.Suggest(name, known())}{hint}"),
        _ => throw new ScriptMistake($"{found.Count} matches for {what} \"{name}\": {Near.Some(found.Select(f => f.Label))}. Specify one of them exactly."),
    };
}

/// <summary>What was done to something.</summary>
public enum ChangeKind { Add, Change, Remove, Link, Unlink, Move, Send }

/// <summary>One change of a run, for a person to read.</summary>
/// <param name="What">What it was done to: GroupAddress 2/1/1 Light.</param>
/// <param name="Detail">What is another now: name: "A" → "B".</param>
public sealed record ScriptChange(ChangeKind Kind, string What, string Detail)
{
    public override string ToString() => $"{Kind.ToString().ToLowerInvariant()} {What}{(Detail.Length > 0 ? $": {Detail}" : "")}";
}

internal static class Collections
{
    /// <summary>The objects of a collection of the SDK, which is a list of its own kind and of all objects at once.</summary>
    public static IEnumerable<T> Of<T>(this System.Collections.IEnumerable all) where T : DomObject => all.OfType<T>();
}
