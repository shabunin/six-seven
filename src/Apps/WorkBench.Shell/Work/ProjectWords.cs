using System.Diagnostics;
using System.Windows.Threading;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>
/// Things of one kind, and the words that each of them is found by. The search reads them on a thread of its own, so none of this is
/// ever changed: when the project was changed there is a new one.
/// </summary>
/// <param name="Homes">What each thing is in: the line of a device, the device of a group object.</param>
internal sealed record Shelf(IReadOnlyList<DomObject> Things, IReadOnlyList<Words> Words, IReadOnlyList<DomObject?> Homes)
{
    public static readonly Shelf Empty = new([], [], []);
    private Dictionary<DomObject, int>? _numbers;

    /// <summary>The number of a thing, or -1.</summary>
    public int IndexOf(DomObject thing)
    {
        if (_numbers == null)
        {
            _numbers = new(Things.Count);
            for (var i = 0; i < Things.Count; i++) _numbers.TryAdd(Things[i], i);
        }
        return _numbers.TryGetValue(thing, out var at) ? at : -1;
    }
}

/// <summary>A parameter of a device as it is now, and the page that it is on.</summary>
/// <param name="Path">The titles of the pages that lead to it.</param>
internal sealed record PlacedParameter(Device Device, string Path, ParameterItem Item);

/// <summary>What the quick menu tells apart in a project.</summary>
internal enum ShelfOf { Devices, GroupAddresses, Lines, Ranges, Buildings, GroupObjects }

/// <summary>
/// The words of all that is in a project. A project can only be read on the thread of its window, and there may be tens of thousands of
/// things in it. So they are looked at a few at a time, in between, and for what is still as it was the words are not made again.
/// </summary>
/// <param name="changed">Called when there is something new that was not ready at once.</param>
internal sealed class ProjectWords(ProjectWorkspace m, Dispatcher window, Action changed)
{
    /// <summary>For so long nobody notices that the window does something else.</summary>
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(8);

    /// <summary>What a thing is found by. An address is as good as the name, and so are the order number of a device and the number of a room. The rest counts less and less.</summary>
    private readonly record struct Text(string? Name, string? Address = null, string? Code = null, string? Number = null, string? Place = null, string? Kind = null, string? More = null)
    {
        public Words Words => new(Name ?? "", (Address, 1), (Code, 1), (Number, 0.7), (Place, 0.6), (Kind, 0.5), (More, 0.4));
    }

    private readonly Dictionary<DomObject, (Text Text, Words Words)> _known = [];
    private readonly Shelf[] _shelves = [.. Enum.GetValues<ShelfOf>().Select(_ => Shelf.Empty)];
    private IEnumerator<bool>? _work;
    private int _version = -1, _read = -1;
    private Device? _device;
    private bool _isWaiting, _isNew;

    public ProjectWorkspace Project => m;
    public Shelf this[ShelfOf kind] => _shelves[(int)kind];

    /// <summary>The device whose parameters are here too.</summary>
    public Device? Device { get; private set; }
    public IReadOnlyList<PlacedParameter> Parameters { get; private set; } = [];
    public IReadOnlyList<Words> ParameterWords { get; private set; } = [];

    /// <summary>The products that are in the project, those with the most devices first.</summary>
    public Products Products { get; private set; } = Products.None;
    /// <summary>How many devices there are of each of them, by the identifier of the product.</summary>
    public IReadOnlyDictionary<string, int> Counts { get; private set; } = new Dictionary<string, int>();

    /// <summary>All of it is as the project is now.</summary>
    public bool IsReady => _work == null && _version == m.Version;

    /// <summary>Makes all of it be as the project is now. What is not ready in time follows a little later.</summary>
    /// <param name="device">The device that the user works with. Of all others the parameters are not looked at.</param>
    /// <param name="time">How long it may take at once.</param>
    public void Renew(Device? device, TimeSpan time)
    {
        if (_version != m.Version || _device != device) (_version, _device, _work) = (m.Version, device, Read().GetEnumerator());
        if (_work != null) Go(time);
        // Who asks sees what is there now.
        _isNew = false;
    }

    /// <summary>Does all that is left of it at once.</summary>
    public void Finish() { if (_work != null) Go(TimeSpan.MaxValue); }

    /// <summary>The project is closed.</summary>
    public void Stop() => (_work, _version) = (null, -1);

    private void Go(TimeSpan time)
    {
        var clock = Stopwatch.StartNew();
        while (_work!.MoveNext())
            if (clock.Elapsed > time) { Wait(); return; }
        _work = null;
    }

    private void Wait()
    {
        if (_isWaiting) return;
        _isWaiting = true;
        // The keys and the mouse, and what is to be drawn, come before it.
        window.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _isWaiting = false;
            // The project was changed meanwhile, and whoever shows it will ask again.
            if (_work == null || _version != m.Version) return;
            Go(Slice);
            if (!_isNew) return;
            _isNew = false;
            changed();
        });
    }

    // ------------------------------------------------------------ one thing after the other

    /// <summary>Reads all of it, with a stop after each thing.</summary>
    private IEnumerable<bool> Read()
    {
        var sites = m.Project.Installations.Of<Installation>().ToList();
        // With several installations the same address can be there more than once.
        string? Site(Installation i) => sites.Count > 1 ? i.Name : null;
        if (_read != _version)
        {
            var places = new Dictionary<BuildingPart, string>();
            // The search shows things that fit the same in this order.
            foreach (var step in Fill(ShelfOf.Devices, sites.SelectMany(i => i.AllDevices.Of<Device>().OrderBy(d => d.IndividualAddress ?? ushort.MaxValue).Select(d => (d, Site(i)))), (d, site) => (TextOf(d, site, places), d.Up<Line>()))) yield return step;
            foreach (var step in Fill(ShelfOf.Lines, sites.SelectMany(i => LinesOf(i).Select(l => (l, Site(i)))), (o, site) => (TextOf(o, site), null))) yield return step;
            foreach (var step in Fill(ShelfOf.Ranges, sites.SelectMany(i => i.AllGroupRanges.Of<GroupRange>().OrderBy(r => r.RangeStart).ThenByDescending(r => r.RangeEnd).Select(r => (r, Site(i)))), (r, site) => (TextOf(r, site), r.ParentRange))) yield return step;
            foreach (var step in Fill(ShelfOf.Buildings, sites.SelectMany(i => BuildingsOf(i).Select(b => (b, Site(i)))), (o, site) => (TextOf(o, site, places), null))) yield return step;
            var ranges = new Dictionary<GroupRange, string>();
            foreach (var step in Fill(ShelfOf.GroupAddresses, sites.SelectMany(i => i.AllGroupAddresses.Of<GroupAddress>().OrderBy(g => g.Address).Select(g => (g, Site(i)))), (g, site) => (TextOf(g, site, ranges), g.Parent))) yield return step;
        }
        // Mostly somebody looks for a parameter of the device that is chosen, and rarely for a group object of all others.
        if (Device != _device || _read != _version)
        {
            var (parameters, words) = (new List<PlacedParameter>(), new List<Words>());
            if (_device is { } device)
                foreach (var p in ParametersOf(device))
                {
                    parameters.Add(p);
                    words.Add(new(p.Item.Label, (p.Path, 0.6), (p.Item.Format.Show(p.Item.Value), 0.5)));
                    yield return true;
                }
            _isNew |= Device != _device || !words.Select(w => w.Plain).SequenceEqual(ParameterWords.Select(w => w.Plain));
            (Device, Parameters, ParameterWords) = (_device, parameters, words);
        }
        if (_read == _version) yield break;
        foreach (var step in FillProducts()) yield return step;
        foreach (var step in Fill(ShelfOf.GroupObjects, this[ShelfOf.Devices].Things.Cast<Device>().SelectMany(d => ObjectsOf(d, Chosen.NameOf(d))), (o, device) => (TextOf(o, device), o.Parent))) yield return step;
        _read = _version;
        Forget();
    }

    private IEnumerable<bool> Fill<T>(ShelfOf kind, IEnumerable<(T Thing, string? Site)> all, Func<T, string?, (Text Text, DomObject? Home)> read) where T : DomObject
    {
        var (things, words, homes, before) = (new List<DomObject>(), new List<Words>(), new List<DomObject?>(), this[kind]);
        var isSame = true;
        foreach (var (thing, site) in all)
        {
            var (text, home) = read(thing, site);
            if (!_known.TryGetValue(thing, out var known) || known.Text != text) _known[thing] = known = (text, text.Words);
            isSame &= things.Count < before.Things.Count && before.Things[things.Count] == thing && before.Words[things.Count] == known.Words;
            things.Add(thing);
            words.Add(known.Words);
            homes.Add(home);
            yield return true;
        }
        if (isSame && things.Count == before.Things.Count) yield break;
        _shelves[(int)kind] = new(things, words, homes);
        _isNew = true;
    }

    private IEnumerable<bool> FillProducts()
    {
        var devices = this[ShelfOf.Devices].Things.Select(d => d.Element()).GroupBy(d => ((string?)d.Attribute("ProductRefId"), (string?)d.Attribute("Hardware2ProgramRefId"))).ToDictionary(g => g.Key, g => g.Count());
        var (found, counts) = (new List<CatalogEntry>(), new Dictionary<string, int>());
        foreach (var e in new ProductDatabase(m.File.Archive, m.Language).Entries())
        {
            // It is in the project already, so there is no file to take it from.
            found.Add(e with { File = "" });
            if (m.File.FindProduct(e.Id) is { } item && devices.TryGetValue(((string?)item.Attribute("ProductRefId"), (string?)item.Attribute("Hardware2ProgramRefId")), out var count)) counts[e.Id] = count;
            yield return true;
        }
        CatalogEntry[] all = [.. found.DistinctBy(e => e.Id).OrderByDescending(e => counts.GetValueOrDefault(e.Id)).ThenBy(e => e.Manufacturer, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];
        if (all.Select(e => (e.Id, counts.GetValueOrDefault(e.Id))).SequenceEqual(Products.All.Select(e => (e.Id, Counts.GetValueOrDefault(e.Id))))) yield break;
        (Products, Counts, _isNew) = (new(all, [.. all.Select(Products.WordsOf)]), counts, true);
    }

    /// <summary>The words of what is not in the project any more.</summary>
    private void Forget()
    {
        if (_known.Count == _shelves.Sum(s => s.Things.Count)) return;
        var there = _shelves.SelectMany(s => s.Things).ToHashSet();
        foreach (var gone in _known.Keys.Where(k => !there.Contains(k)).ToList()) _known.Remove(gone);
    }

    // ------------------------------------------------------------ what there is

    /// <summary>The areas and lines, and the segments where a line has more than one.</summary>
    private static IEnumerable<DomObject> LinesOf(Installation i) =>
        i.Areas.Of<Area>().OrderBy(a => a.Address).SelectMany(a => a.Lines.Of<Line>().OrderBy(l => l.Address)
            .SelectMany(l => (l.Segments.Count > 1 ? l.Segments.Of<Segment>() : []).Prepend<DomObject>(l)).Prepend(a));

    /// <summary>The parts of the buildings with their functions, and the trades.</summary>
    private static IEnumerable<DomObject> BuildingsOf(Installation i)
    {
        static IEnumerable<DomObject> In(BuildingPart b) => b.BuildingFunctions.Of<BuildingFunction>().Concat(b.BuildingParts.Of<BuildingPart>().SelectMany(In)).Prepend(b);
        static IEnumerable<DomObject> Below(Trade t) => t.Trades.Of<Trade>().SelectMany(Below).Prepend(t);
        return i.Buildings.Of<BuildingPart>().SelectMany(In).Concat(i.Trades.Of<Trade>().SelectMany(Below));
    }

    /// <summary>The group objects that a device has now, each with the name of the device.</summary>
    private static IEnumerable<(ComObjectInstanceRef Object, string? Device)> ObjectsOf(Device d, string name) => d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => (o, (string?)name));

    /// <summary>The parameters that the user sees now, in the order of the pages.</summary>
    internal static IEnumerable<PlacedParameter> ParametersOf(Device device)
    {
        // The program may not be in the project.
        if (device.Workspace().File.Configuration(device.Element()) is not { } configuration) return [];
        return configuration.Pages().SelectMany(p => On(p, p.Title));
        IEnumerable<PlacedParameter> On(ParameterPage page, string path) =>
            page.Items.SelectMany(Flat).Where(i => i.Label.Trim().Length > 0).Select(i => new PlacedParameter(device, path, i))
                .Concat(page.Pages.SelectMany(p => On(p, path.Length > 0 ? $"{path} / {p.Title}" : p.Title)));
        static IEnumerable<ParameterItem> Flat(PageItem item) => item is TableItem t ? t.Items.SelectMany(Flat) : item is ParameterItem p ? [p] : [];
    }

    // ------------------------------------------------------------ what each kind is found by

    private static Text TextOf(Device d, string? site, Dictionary<BuildingPart, string> places)
    {
        var (name, product) = (ProjectTree.NameOf(d), d.Product);
        return new(name, d.IndividualAddressString, product?.OrderNumber, Workbench.SerialOf(d), Join(site, d.Building is { } room ? PlaceOf(room, places) : null), product?.Text is { } text && text != name ? text : null, d.Description);
    }

    private static Text TextOf(GroupAddress g, string? site, Dictionary<GroupRange, string> ranges)
    {
        string? group = null;
        if (g.Parent is { } range && !ranges.TryGetValue(range, out group)) ranges[range] = group = NameOf(range);
        return new(g.Name, g.AddressString, Place: Join(site, group), Kind: Tables.NameOf(g.DatapointTypeObject), More: g.Description);
    }

    private static Text TextOf(DomObject o, string? site) => o switch
    {
        Area a => new(a.Name, $"{a.Address}", Place: site, Kind: "area", More: a.Description),
        Line l => new(l.Name, l.AddressString, Place: Join(site, l.Parent?.Name), Kind: "line", More: l.Description),
        Segment s => new(s.Name, $"{s.Parent?.AddressString}:{s.Number}", Place: Join(site, s.Parent?.Name), Kind: "segment", More: s.Description),
        GroupRange r => new(r.Name, ProjectTree.NumberOf(r, r.Workspace().Project.GroupAddressStyle), Place: Join(site, r.ParentRange?.Name), Kind: Chosen.WordOf(r).One, More: r.Description),
        _ => new($"{o}"),
    };

    private static Text TextOf(DomObject o, string? site, Dictionary<BuildingPart, string> places) => o switch
    {
        BuildingPart b => new(b.Name, Code: b.Number, Place: Join(site, b.ParentBuildingPart is { } above ? PlaceOf(above, places) : null), Kind: Workbench.KindOf(b), More: b.Description),
        BuildingFunction f => new(f.Name, Code: f.Number, Place: Join(site, f.ParentBuildingPart is { } room ? PlaceOf(room, places) : null), Kind: f.FunctionType?.Text, More: f.Description),
        Trade t => new(t.Name, Code: t.Number, Place: Join(site, t.ParentTrade?.Name), Kind: "trade", More: t.Description),
        _ => new($"{o}"),
    };

    /// <param name="device">The name of the device that it is in.</param>
    private static Text TextOf(ComObjectInstanceRef o, string? device) => new(Workbench.NameFor(o), Number: $"{o.Number}", Place: device, More: o.Description);

    private static string? Join(string? a, string? b) => string.IsNullOrEmpty(a) ? b : string.IsNullOrEmpty(b) ? a : $"{a} / {b}";

    /// <summary>The names of the groups that an address is in: Lights / Switch.</summary>
    public static string NameOf(GroupRange r) => Join(r.ParentRange?.Name, r.Name) ?? "";

    /// <summary>The way to a part of a building: House / Ground floor / Kitchen.</summary>
    public static string PlaceOf(BuildingPart b, Dictionary<BuildingPart, string>? known = null)
    {
        if (known != null && known.TryGetValue(b, out var place)) return place;
        place = b.ParentBuildingPart is { } above ? $"{PlaceOf(above, known)} / {b.Name}" : b.Name;
        known?.Add(b, place);
        return place;
    }
}
