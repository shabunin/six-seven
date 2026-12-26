using System.Windows.Media;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>One thing that an extended copy will make.</summary>
internal sealed class CopyItem
{
    public required CopyLevel Level { get; init; }
    public required DomObject Source { get; init; }
    /// <summary>What it goes into: another item, something that is there already, or nothing for the top.</summary>
    public required object? Into { get; init; }
    /// <summary>The number of the copy that it belongs to, from 1 on.</summary>
    public required int Copy { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>The number in what it goes into, and the one that the settings asked for.</summary>
    public int? Number { get; init; }
    public int? Wanted { get; init; }
    /// <summary>The wanted number was taken, or there is none like that.</summary>
    public bool IsMoved => Number != Wanted;
    /// <summary>The group addresses in a range, or the one of a group address.</summary>
    public (int First, int Last) Range { get; init; }
    /// <summary>Where a device will be: an item, or something that is there already.</summary>
    public object? Room { get; init; }
    public object? Trade { get; init; }
    /// <summary>How often the offset of a device counts.</summary>
    public int Times { get; init; } = 1;
    public IReadOnlyList<int> Tunnels { get; set; } = [];
    public XElement? Made { get; set; }
}

/// <summary>A line of the preview.</summary>
internal sealed record CopyNode(ImageSource Icon, string Text, bool IsMoved, bool IsThere, IReadOnlyList<CopyNode> Items)
{
    public bool IsExpanded { get; set; } = true;
    public object Ink => IsMoved ? Palette.AccentText : IsThere ? Palette.Dim : Palette.Text;
    /// <summary>The same on paper, which is always white.</summary>
    public Brush PrintInk => IsMoved ? Moved : IsThere ? There : Brushes.Black;
    /// <summary>What the colour says, in words.</summary>
    public string Mark => IsMoved ? "next free one" : IsThere ? "there already" : "";
    public string? Tip => IsMoved ? "The wanted address is in use, so this is the next one that is free." : IsThere ? "This is there already." : null;
    private static readonly Brush Moved = Frozen(214, 110, 0), There = Frozen(110, 110, 110);
    private static Brush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
}

/// <summary>
/// All that an extended copy will make, with the addresses and names that it will have. The project is not changed
/// before Make.
/// </summary>
internal sealed class CopyPlan
{
    /// <summary>The numbers in an area, a line or a group, and what has them.</summary>
    /// <param name="least">The first one that is given to something that did not ask for it: 0 is for couplers and main lines.</param>
    private sealed class Space(int first, int last, int least, string name)
    {
        private readonly Dictionary<int, object?> _taken = [];
        private int _given;

        public void Take(int number, object? by) => _taken[number] = by;
        public bool IsFree(int number) => number >= first && number <= last && !_taken.ContainsKey(number);
        public object? At(int number) => _taken.GetValueOrDefault(number);

        /// <param name="times">How often the offset counts.</param>
        public int Wanted(CopyRule rule, int? source, int times) => rule.Address switch
        {
            CopyAddress.Append => Math.Max(least, _taken.Keys.DefaultIfEmpty(least - 1).Max() + 1),
            CopyAddress.StartWith => rule.Number + _given++,
            CopyAddress.Fixed => rule.Number,
            CopyAddress.Offset when source is { } s => s + rule.Number * times,
            _ => Least(),
        };

        public int Settle(CopyRule rule, int wanted)
        {
            if (IsFree(wanted)) return wanted;
            if (rule.Address == CopyAddress.StartWith) for (var n = Math.Max(wanted, first); n <= last; n++) if (IsFree(n)) return n;
            return Least();
        }

        public int Least()
        {
            for (var n = least; n <= last; n++) if (!_taken.ContainsKey(n)) return n;
            throw new ValueException($"There is no free address left in {name}.");
        }
    }

    private readonly ExtendedCopy _copy;
    private readonly List<CopyItem> _items = [], _tops = [];
    private readonly Dictionary<object, Space> _spaces = [];
    private readonly Dictionary<object, List<(int First, int Last, object Of)>> _free = [];
    /// <summary>The group addresses that this copy has given away, when the ranges are free. Such ranges lie in each other, and each gives addresses by itself.</summary>
    private readonly HashSet<int> _planned = [];
    private readonly Dictionary<(CopyLevel, object?), int> _series = [];
    /// <summary>What there is of a source in a copy.</summary>
    private readonly Dictionary<(string Id, int Copy), object> _made = [];
    private readonly object _topology = new(), _addresses = new();
    private readonly HashSet<BuildingPart> _rooms = [];

    public CopyPlan(ExtendedCopy copy)
    {
        _copy = copy;
        var devices = ModeOf(CopyLevel.Devices) == CopyMode.Create ? copy.Sources.SelectMany(DevicesIn).Distinct().ToList() : [];
        if (ModeOf(CopyLevel.BuildingParts) == CopyMode.Create) _rooms = [.. devices.Select(d => d.Building).Where(b => b != null)];
        List<GroupAddress> groups = [];
        if (ModeOf(CopyLevel.Associations) == CopyMode.Create)
            groups = [.. devices.SelectMany(LinksOf).SelectMany(l => l.Groups).Concat(copy.Sources.SelectMany(s => Refs(s.Element())).Select(r => r.GroupAddress))
                .Where(g => g != null && !(copy.KeepsCentral && g.Central)).Distinct().OrderBy(g => g.Address)];
        for (var n = 1; n <= copy.Count; n++)
        {
            foreach (var s in copy.Sources.OrderBy(s => (s as Device)?.IndividualAddress ?? (s as GroupAddress)?.Address ?? 0)) Add(s, n);
            foreach (var g in groups) AddLinked(g, n);
        }
        GiveTunnels();
    }

    /// <summary>What will be made, always after what it goes into.</summary>
    public IReadOnlyList<CopyItem> Items => _items;
    /// <summary>The copies of what was chosen.</summary>
    public IReadOnlyList<CopyItem> Tops => _tops;

    private Installation Installation => _copy.Installation;
    private bool IsFree => _copy.Style == GroupAddressStyle.Free;
    private CopyMode ModeOf(CopyLevel level) => _copy.ModeOf(level);

    private static IEnumerable<Device> DevicesIn(DomObject o) => o switch
    {
        Device d => [d],
        BuildingPart b => b.Devices.Of<Device>().Concat(b.BuildingParts.Of<BuildingPart>().SelectMany(DevicesIn)),
        Trade t => t.Devices.Of<Device>().Concat(t.Trades.Of<Trade>().SelectMany(DevicesIn)),
        Area or Line or Segment => o.DevicesBelow(),
        _ => [],
    };

    /// <summary>The group objects of a device that have links.</summary>
    private static IEnumerable<(ComObjectInstanceRef Object, List<GroupAddress> Groups)> LinksOf(Device d) =>
        d.ComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => (o, o.Connectors.Of<Connector>().Select(c => c.GroupAddress).Where(g => g != null).ToList())).Where(l => l.Item2.Count > 0);

    private IEnumerable<GroupAddressRef> Refs(XElement e) => e.DescendantsAndSelf().Where(r => r.Name.LocalName == "GroupAddressRef").Select(r => _copy.Model.Wrap<GroupAddressRef>(r));

    /// <summary>The group address that a copy has in place of another, or nothing.</summary>
    private object? For(GroupAddress g, int n) => ModeOf(CopyLevel.Associations) switch
    {
        CopyMode.Keep => g,
        CopyMode.Lose => null,
        _ => _made.GetValueOrDefault((g.Id, n), g),
    };

    // ------------------------------------------------------------ names and numbers

    private string Named(CopyLevel level, string name, object? into, int n, bool isFirst)
    {
        var rule = _copy[level];
        if (isFirst) return rule.Named(name, n, n - 1);
        var key = (level, rule.StartsOver ? into ?? _topology : null);
        return rule.Named(name, n, _series[key] = _series.GetValueOrDefault(key, -1) + 1);
    }

    private static string NameOf(DomObject o) => o.Read("Name") ?? "";

    private Space SpaceOf(object key, Func<Space> make) => _spaces.TryGetValue(key, out var s) ? s : _spaces[key] = make();

    private static Space Filled(Space s, IEnumerable<(int Number, object? By)> all) { foreach (var (number, by) in all) s.Take(number, by); return s; }

    private CopyItem Take(CopyItem item, bool isTop)
    {
        _items.Add(item);
        if (isTop) _tops.Add(item);
        _made[(item.Source.Id, item.Copy)] = item;
        return item;
    }

    // ------------------------------------------------------------ one source

    private void Add(DomObject source, int n)
    {
        var target = _copy.Target;
        switch (source)
        {
            case Area a: AddArea(a, n); break;
            case Line l: AddLine(l, Workbench.Near<Area>(target) ?? l.Parent, n, true); break;
            case Segment s: AddSegment(s, Workbench.Near<Line>(target) ?? s.Parent, n, true); break;
            case Device d:
                if (target is Place { Part: Part.WithoutLine }) { AddDevice(d, null, null, n, true, null, null); break; }
                if (target is not (Line or Segment)) { AddDevice(d, PlaceOf(d), d.Line, n, true, null, null); break; }
                var line = Workbench.Near<Line>(target)!;
                var into = ModeOf(CopyLevel.Segments) == CopyMode.Create && _copy.Pages.Contains(CopyLevel.Segments) && PlaceOf(d) is Segment own
                    ? _made.GetValueOrDefault((own.Id, n)) ?? AddSegment(own, line, n, false, true) : target as Segment ?? PlaceIn(line);
                AddDevice(d, into, line, n, true, null, null);
                break;
            case GroupRange r:
                var above = r.Type == GroupRange.GroupRangeType.ThreeLevelMiddleGroup ? Workbench.Near<GroupRange>(target) is { } near ? near.ParentRange ?? near : r.ParentRange
                    : IsFree ? target as GroupRange ?? (target == null ? r.ParentRange : null) : null;
                AddRange(r, above, n, true, true);
                break;
            case GroupAddress g: AddGroup(g, Workbench.Near<GroupRange>(target) ?? g.Parent, n, true, true); break;
            case BuildingPart b: AddPart(b, Workbench.Near<BuildingPart>(target) ?? (target == null ? b.ParentBuildingPart : null), n, true); break;
            case BuildingFunction f:
                Take(new() { Level = CopyLevel.BuildingParts, Source = f, Into = Workbench.Near<BuildingPart>(target) ?? f.ParentBuildingPart, Copy = n, Name = Named(CopyLevel.BuildingParts, f.Name, null, n, true) }, true);
                break;
            case Trade t: AddTrade(t, Workbench.Near<Trade>(target) ?? (target == null ? t.ParentTrade : null), n, true); break;
        }
    }

    // ------------------------------------------------------------ topology

    /// <summary>In older files a line has the devices itself.</summary>
    private static bool HasSegments(Line l) => l.Element().Elements().Any(e => e.Name.LocalName == "Segment");
    private static DomObject PlaceIn(Line l) => HasSegments(l) ? l.FirstSegment() : l;
    private static DomObject? PlaceOf(Device d) => d.Line is not { } l ? null : HasSegments(l) ? d.Segment : l;
    private static object LineOf(object place) => place switch { CopyItem { Level: CopyLevel.Segments } s => s.Into!, Segment s => s.Parent, _ => place };

    private void AddArea(Area a, int n)
    {
        var space = SpaceOf(_topology, () => Filled(new(0, 15, 1, "the topology"), Installation.Areas.Of<Area>().Select(x => ((int)x.Address, (object?)x))));
        var rule = _copy[CopyLevel.Areas];
        var wanted = space.Wanted(rule, a.Address, n);
        var item = Take(new() { Level = CopyLevel.Areas, Source = a, Into = null, Copy = n, Wanted = wanted, Number = space.Settle(rule, wanted), Name = Named(CopyLevel.Areas, a.Name, null, n, true) }, true);
        space.Take(item.Number!.Value, item);
        foreach (var l in a.Lines.Of<Line>().OrderBy(l => l.Address)) AddLine(l, item, n, false);
    }

    private void AddLine(Line l, object area, int n, bool isTop)
    {
        var space = SpaceOf(area, () => area is Area there && there.Lines.Of<Line>().ToList() is { Count: > 0 } lines
            ? Filled(new(0, 15, 1, $"area {there.Address}"), lines.Select(x => ((int)x.Address, (object?)x))) : new(0, 15, 0, "the area"));
        var rule = _copy[CopyLevel.Lines];
        // The main line of an area stays that.
        var wanted = !isTop && l.Address == 0 && space.IsFree(0) ? 0 : space.Wanted(rule, l.Address, isTop ? n : 1);
        var item = Take(new() { Level = CopyLevel.Lines, Source = l, Into = area, Copy = n, Wanted = wanted, Number = space.Settle(rule, wanted), Name = Named(CopyLevel.Lines, l.Name, area, n, isTop) }, isTop);
        space.Take(item.Number!.Value, item);
        if (HasSegments(l)) foreach (var s in l.Segments.Of<Segment>().OrderBy(s => s.Number)) AddSegment(s, item, n, false);
        else foreach (var d in Sorted(l.AllDevicesInLine)) AddDevice(d, item, item, n, false, null, null);
    }

    private static IEnumerable<Device> Sorted(DomCollectionBase devices) => devices.Of<Device>().OrderBy(d => d.Address ?? 256);

    private CopyItem AddSegment(Segment s, object line, int n, bool isTop, bool isEmpty = false)
    {
        var used = SpaceOf((line, "segments"), () => Filled(new(0, 255, 0, "the line"), line is Line there ? there.Segments.Of<Segment>().Select(x => (x.Number, (object?)x)) : []));
        var number = used.IsFree(s.Number) ? s.Number : used.Least();
        var item = Take(new() { Level = CopyLevel.Segments, Source = s, Into = line, Copy = n, Number = number, Wanted = number, Name = Named(CopyLevel.Segments, NameOf(s), line, n, isTop || isEmpty) }, isTop);
        used.Take(number, item);
        if (!isEmpty) foreach (var d in Sorted(s.Devices)) AddDevice(d, item, line, n, isTop, null, null, false);
        return item;
    }

    /// <param name="into">The segment, or the line of an older file.</param>
    /// <param name="isFirst">The copies are counted on the devices, so an offset is once more for each.</param>
    private void AddDevice(Device d, object? into, object? line, int n, bool isFirst, object? room, object? trade, bool? isTop = null)
    {
        var rule = _copy[CopyLevel.Devices];
        int? wanted = null, number = null;
        if (line != null)
        {
            var space = LineSpace(line);
            // The coupler of a line stays that.
            wanted = d.Address == 0 && space.IsFree(0) ? 0 : space.Wanted(rule, d.Address, isFirst ? n : 1);
            number = space.Settle(rule, wanted.Value);
        }
        // A device without a name is known by its description, and one without both by its product.
        var (name, description) = (NameOf(d), d.Read("Description") ?? "");
        var isNamed = name.Length > 0 || description.Length == 0;
        var known = isNamed ? name.Length > 0 || rule.Extension == CopyExtension.None ? name : ProjectTree.NameOf(d) : description;
        var full = Named(CopyLevel.Devices, known, line, n, isTop ?? isFirst);
        var item = Take(new()
        {
            Level = CopyLevel.Devices, Source = d, Into = into, Copy = n, Times = isFirst ? n : 1, Wanted = wanted, Number = number,
            Name = isNamed ? full : "", Description = isNamed ? rule.Renamed(description, n) : full,
            Room = room ?? _copy.TargetRoom ?? RoomFor(d, n), Trade = trade ?? _copy.TargetTrade ?? (ModeOf(CopyLevel.Trades) == CopyMode.Keep ? d.Trade : null),
        }, isTop ?? isFirst);
        if (line != null) LineSpace(line).Take(number!.Value, item);
    }

    private Space LineSpace(object line) => SpaceOf((line, "devices"), () => Filled(new(0, 255, 1, line is Line l ? $"line {l.AddressString}" : "the line"),
        line is Line there ? there.AllDevicesInLine.Of<Device>().SelectMany(d => TunnelsOf(d).Select(a => a.Address & 0xFF).Append(d.Address ?? -1).Where(a => a >= 0).Select(a => (a, (object?)d))) : []));

    private static IEnumerable<AdditionalDeviceAddressInfo> TunnelsOf(Device d) => d.AdditionalAddressInfos.Of<AdditionalDeviceAddressInfo>();

    /// <summary>The tunnels come last, so that they do not take what a device wants.</summary>
    private void GiveTunnels()
    {
        var rule = _copy[CopyLevel.Devices];
        foreach (var item in _items.Where(i => i.Level == CopyLevel.Devices && i.Number != null))
        {
            var all = TunnelsOf((Device)item.Source).ToList();
            if (all.Count == 0) continue;
            var space = LineSpace(LineOf(item.Into!));
            item.Tunnels = [.. all.Select(t =>
            {
                var wanted = (t.Address & 0xFF) + (rule.Address == CopyAddress.Offset ? rule.Number * item.Times : 0);
                var number = space.IsFree(wanted) ? wanted : space.Least();
                space.Take(number, item);
                return number;
            })];
        }
    }

    // ------------------------------------------------------------ buildings and trades

    private object? RoomFor(Device d, int n) => ModeOf(CopyLevel.BuildingParts) switch
    {
        CopyMode.Keep => d.Building,
        CopyMode.Create when d.Building is { } b => RoomCopy(b, n),
        _ => null,
    };

    /// <summary>The copy of a room that a device is in. One in a room with other copied devices is in the copy of that.</summary>
    private object RoomCopy(BuildingPart b, int n)
    {
        if (_made.TryGetValue((b.Id, n), out var known)) return known;
        var up = b.ParentBuildingPart;
        var isWithin = false;
        for (var p = up; p != null; p = p.ParentBuildingPart) isWithin |= _rooms.Contains(p);
        var into = isWithin ? RoomCopy(up!, n) : up;
        return Take(new() { Level = CopyLevel.BuildingParts, Source = b, Into = into, Copy = n, Name = Named(CopyLevel.BuildingParts, b.Name, into, n, !isWithin) }, false);
    }

    private void AddPart(BuildingPart b, object? into, int n, bool isTop)
    {
        var item = Take(new() { Level = CopyLevel.BuildingParts, Source = b, Into = into, Copy = n, Name = Named(CopyLevel.BuildingParts, b.Name, into, n, isTop) }, isTop);
        AddHeld(b.Devices, n, item, null);
        foreach (var p in b.BuildingParts.Of<BuildingPart>()) AddPart(p, item, n, false);
    }

    private void AddTrade(Trade t, object? into, int n, bool isTop)
    {
        var item = Take(new() { Level = CopyLevel.Trades, Source = t, Into = into, Copy = n, Name = Named(CopyLevel.Trades, t.Name, into, n, isTop) }, isTop);
        AddHeld(t.Devices, n, null, item);
        foreach (var p in t.Trades.Of<Trade>()) AddTrade(p, item, n, false);
    }

    /// <summary>A device is in one place only, so the copy of a room gets copies of its devices. They stay on their lines.</summary>
    private void AddHeld(DomCollectionBase devices, int n, object? room, object? trade)
    {
        if (ModeOf(CopyLevel.Devices) != CopyMode.Create) return;
        // The lines are not copied, so the offset is counted on the devices here.
        foreach (var d in devices.Of<Device>().OrderBy(d => d.IndividualAddress ?? 0x10000)) AddDevice(d, PlaceOf(d), d.Line, n, true, room, trade, false);
    }

    // ------------------------------------------------------------ groups

    private static int Width(CopyLevel level) => level == CopyLevel.MiddleGroups ? 256 : 2048;

    /// <summary>The addresses that a range has. The first one is counted with 0, which no group address has.</summary>
    private (int First, int Last) RangeOf(object? range) => range switch
    {
        CopyItem i => i.Range,
        GroupRange r => (IsFree ? r.RangeStart : r.RangeStart / 256 * 256, r.RangeEnd),
        _ => (IsFree ? 1 : 0, 65535),
    };

    private IEnumerable<GroupRange> RangesIn(object? into) => into switch { null => Installation.GroupRanges.Of<GroupRange>(), GroupRange r => r.GroupRanges.Of<GroupRange>(), _ => [] };

    /// <param name="isFirst">It is the first of the levels that are made, so the copies are counted on it.</param>
    /// <param name="isEmpty">Without the groups and addresses that are in it.</param>
    /// <returns>The copy, or the range that is there already and is to be used again.</returns>
    private object AddRange(GroupRange r, object? into, int n, bool isTop, bool isFirst, bool isEmpty = false)
    {
        var level = into == null || IsFree ? CopyLevel.MainGroups : CopyLevel.MiddleGroups;
        var rule = _copy[level];
        object made;
        if (IsFree) made = FreeRange(r, into, n, isTop, isFirst);
        else
        {
            var space = SpaceOf(into ?? _addresses, () => Filled(new(0, _copy.MostOf(level), 0, into == null ? "the main groups" : "the main group"), RangesIn(into).Select(x => ((int)x.Address!, (object?)x))));
            var wanted = space.Wanted(rule, r.Address, isFirst ? n : 1);
            if (rule.Reuses && space.At(wanted) is { } there) made = there;
            else
            {
                var number = space.Settle(rule, wanted);
                var first = RangeOf(into).First + number * Width(level);
                made = Take(new() { Level = level, Source = r, Into = into, Copy = n, Wanted = wanted, Number = number, Range = (first, first + Width(level) - 1), Name = Named(level, r.Name, into, n, isFirst) }, isTop);
                space.Take(number, made);
            }
        }
        if (isEmpty) return made;
        foreach (var x in r.GroupRanges.Of<GroupRange>().OrderBy(x => x.RangeStart)) AddRange(x, made, n, false, false);
        foreach (var g in r.GroupAddresses.Of<GroupAddress>().OrderBy(g => g.Address)) AddGroup(g, made, n, false, false);
        return made;
    }

    /// <summary>
    /// Free ranges are anywhere, as long as they do not overlap. What is in one stays where it is in it. A range may hold
    /// addresses beside its ranges: they are in the way as a range is, so that a copy is empty where it begins.
    /// </summary>
    private object FreeRange(GroupRange r, object? into, int n, bool isTop, bool isFirst)
    {
        var rule = _copy[CopyLevel.MainGroups];
        var (least, most) = RangeOf(into);
        var width = r.RangeEnd - r.RangeStart;
        if (!_free.TryGetValue(into ?? _addresses, out var taken))
        {
            _free[into ?? _addresses] = taken = [.. RangesIn(into).Select(x => ((int)x.RangeStart, (int)x.RangeEnd, (object)x))];
            taken.AddRange(Installation.GroupAddressesByNumber().Where(a => a.Key >= least && a.Key <= most && !taken.Exists(t => t.First <= a.Key && a.Key <= t.Last)).Select(a => ((int)a.Key, (int)a.Key, (object)a.Value)).ToList());
        }
        bool Fits(int first) => first >= least && first + width <= most && !taken.Any(t => t.First <= first + width && first <= t.Last);
        int Next(int from)
        {
            foreach (var t in taken.OrderBy(t => t.First)) if (t.First <= from + width && from <= t.Last) from = t.Last + 1;
            return Fits(from) ? from : throw new ValueException($"There is no room for the {width + 1} addresses of {r}.");
        }
        var wanted = !isFirst ? least + r.RangeStart - RangeOf(r.ParentRange).First : rule.Address switch
        {
            CopyAddress.FillUp => Next(least),
            CopyAddress.Append => taken.Select(t => t.Last + 1).DefaultIfEmpty(least).Max(),
            CopyAddress.StartWith => Fits(rule.Number) || rule.Number < least ? rule.Number : Next(rule.Number),
            CopyAddress.Fixed => rule.Number,
            _ => r.RangeStart + rule.Number * n,
        };
        if (rule.Reuses && taken.Find(t => t.Of is not GroupAddress && t.First <= wanted && wanted <= t.Last).Of is { } same) return same;
        var number = Fits(wanted) ? wanted : Next(least);
        var name = isFirst ? Named(CopyLevel.MainGroups, r.Name, into, n, true) : rule.Renamed(r.Name, n);
        var made = Take(new() { Level = CopyLevel.MainGroups, Source = r, Into = into, Copy = n, Wanted = wanted, Number = number, Range = (number, number + width), Name = name }, isTop);
        taken.Add((number, number + width, made));
        return made;
    }

    private void AddGroup(GroupAddress g, object range, int n, bool isTop, bool isFirst)
    {
        var (first, last) = RangeOf(range);
        // Nothing has the address 0.
        var least = first == 0 ? 1 : 0;
        var space = SpaceOf((range, "addresses"), () => Filled(new(least, last - first, least, range is GroupRange there ? $"“{there}”" : "the group"),
            range is CopyItem ? [] : Installation.GroupAddressesByNumber().Where(a => a.Key >= first && a.Key <= last).Select(a => (a.Key - first, (object?)a.Value))));
        var rule = _copy[CopyLevel.SubGroups];
        var wanted = space.Wanted(rule, g.Address - RangeOf(g.Parent).First, isFirst ? n : 1);
        // Free addresses are written as a whole.
        if (IsFree && rule.Address is CopyAddress.StartWith or CopyAddress.Fixed && rule.Number >= first) wanted -= first;
        var number = space.Settle(rule, wanted);
        // A range and an address beside it may be copied together. Then both look for room in the same addresses.
        while (IsFree && _planned.Contains(first + number)) { space.Take(number, null); number = space.Settle(rule, rule.Address == CopyAddress.Append ? number + 1 : number); }
        if (IsFree) _planned.Add(first + number);
        var item = Take(new() { Level = CopyLevel.SubGroups, Source = g, Into = range, Copy = n, Wanted = wanted, Number = number, Range = (first + number, first + number), Name = Named(CopyLevel.SubGroups, g.Name, range, n, isFirst) }, isTop);
        space.Take(number, item);
    }

    /// <summary>A new group address for the copied devices. The groups that it is in are new too where that is wanted.</summary>
    private void AddLinked(GroupAddress g, int n)
    {
        if (_made.ContainsKey((g.Id, n))) return;
        object range = g.Parent;
        var isFirst = true;
        if (_copy.Style == GroupAddressStyle.ThreeLevel)
        {
            object? main = g.Parent.ParentRange;
            if (ModeOf(CopyLevel.MainGroups) == CopyMode.Create && main is GroupRange m) (main, isFirst) = (Known(m, null, true), false);
            if (ModeOf(CopyLevel.MiddleGroups) == CopyMode.Create) (range, isFirst) = (Known(g.Parent, main, isFirst), false);
        }
        else if (ModeOf(CopyLevel.MainGroups) == CopyMode.Create) (range, isFirst) = (Known(g.Parent, g.Parent.ParentRange, true), false);
        AddGroup(g, range, n, false, isFirst);

        object Known(GroupRange r, object? into, bool isFirst) => _made.TryGetValue((r.Id, n), out var known) ? known : _made[(r.Id, n)] = AddRange(r, into, n, false, isFirst, true);
    }

    // ------------------------------------------------------------ making

    /// <summary>What is an item of its own, and so is not copied with what it is in.</summary>
    private static readonly HashSet<string> Parts = ["Area", "Line", "Segment", "DeviceInstance", "GroupRange", "Space", "BuildingPart", "DeviceInstanceRef", "Trade"];

    private static bool IsPart(CopyLevel level, XElement e) => Parts.Contains(e.Name.LocalName) || e.Name.LocalName == "GroupAddress" && level is CopyLevel.MainGroups or CopyLevel.MiddleGroups;

    internal IReadOnlyList<DomObject> Make()
    {
        var m = _copy.Model;
        foreach (var item in _items) item.Made = Make(item);
        DomObject? Object(object? o) => o is CopyItem i ? m.Wrap(i.Made) : o as DomObject;
        foreach (var item in _items.Where(i => i.Level == CopyLevel.Devices))
        {
            var d = m.Wrap<Device>(item.Made!);
            (Object(item.Room) as BuildingPart)?.Link(d);
            (Object(item.Trade) as Trade)?.Link(d);
            if (ModeOf(CopyLevel.Associations) == CopyMode.Keep) continue;
            foreach (var (o, old) in LinksOf(d).ToList())
            {
                var now = old.Select(g => Object(For(g, item.Copy))).OfType<GroupAddress>().ToList();
                if (now.SequenceEqual(old)) continue;
                o.Unlink(old);
                if (now.Count > 0) o.Link(now);
            }
        }
        if (ModeOf(CopyLevel.Associations) != CopyMode.Keep)
            foreach (var item in _items.Where(i => i.Level == CopyLevel.BuildingParts))
                foreach (var r in Refs(item.Made!).ToList())
                    if (r.GroupAddress is { } g && Object(For(g, item.Copy)) is GroupAddress now) r.GroupAddress = now; else r.Element().Remove();
        return [.. (_tops.Count > 0 ? _tops : _items.Where(i => i.Into is not CopyItem)).Select(i => m.Wrap(i.Made)!)];
    }

    private XElement Make(CopyItem item)
    {
        var (m, i) = (_copy.Model, Installation);
        var from = item.Source.Element();
        var bare = new XElement(from.Name, from.Attributes(), from.Nodes().Where(x => x is not XElement e || !IsPart(item.Level, e)));
        var made = m.Copy(bare, i.Element());
        static void Write(XElement e, string name, string value) { if (value.Length > 0 || e.Attribute(name) != null) e.SetAttributeValue(name, value); }
        Write(made, "Name", item.Name);
        switch (item.Level)
        {
            case CopyLevel.Segments: made.SetAttributeValue("Number", item.Number); break;
            case CopyLevel.MainGroups or CopyLevel.MiddleGroups:
                made.SetAttributeValue("RangeStart", Math.Max(1, item.Range.First));
                made.SetAttributeValue("RangeEnd", item.Range.Last);
                break;
            case CopyLevel.SubGroups: made.SetAttributeValue("Address", item.Range.First); break;
            case CopyLevel.Areas or CopyLevel.Lines: made.SetAttributeValue("Address", item.Number); break;
            case CopyLevel.Devices:
                if (item.Number != null) made.SetAttributeValue("Address", item.Number);
                Write(made, "Description", item.Description);
                foreach (var e in made.Descendants().Where(e => e.Name.LocalName == "ComObjectInstanceRef" && e.Attribute("Description") != null)) Write(e, "Description", _copy[CopyLevel.Devices].Renamed((string)e.Attribute("Description")!, item.Copy));
                foreach (var (e, address) in made.Elements().Where(e => e.Name.LocalName == "AdditionalAddresses").Elements().Zip(item.Tunnels)) e.SetAttributeValue("Address", address);
                break;
            case CopyLevel.BuildingParts when item.Source is BuildingPart:
                foreach (var f in made.Elements().Where(e => e.Name.LocalName == "Function")) Write(f, "Name", _copy[CopyLevel.BuildingParts].Renamed((string?)f.Attribute("Name") ?? "", item.Copy));
                break;
        }
        var to = item.Into switch
        {
            CopyItem c => c.Made!,
            DomObject o => o.Element(),
            _ => item.Level switch
            {
                CopyLevel.Areas => i.Areas.Container(),
                CopyLevel.MainGroups => i.GroupRanges.Container(),
                CopyLevel.BuildingParts => i.Buildings.Container(),
                CopyLevel.Trades => i.Trades.Container(),
                _ => m.Container(i.Element(), "Topology/UnassignedDevices"),
            },
        };
        m.File.Place(to, made);
        return made;
    }

    // ------------------------------------------------------------ preview

    /// <summary>What there will be, under what is there already.</summary>
    public IReadOnlyList<CopyNode> Preview() => new CopyPreview(this, _copy, For).Nodes();

    /// <summary>What a device has links with, for the preview.</summary>
    internal static IReadOnlyList<(ComObjectInstanceRef Object, List<GroupAddress> Groups)> Linked(Device d) => [.. LinksOf(d).OrderBy(l => l.Object.Number)];

    /// <summary>The line of what a device is in.</summary>
    internal static object LineAround(object place) => LineOf(place);
}

/// <summary>Makes the tree of the preview.</summary>
internal sealed class CopyPreview(CopyPlan plan, ExtendedCopy copy, Func<GroupAddress, int, object?> groupFor)
{
    private readonly Dictionary<Device, IReadOnlyList<(ComObjectInstanceRef Object, List<GroupAddress> Groups)>> _links = [];
    private readonly Dictionary<object, List<object>> _below = [];
    private readonly HashSet<object> _seen = [];
    private readonly object _topology = new(), _bare = new(), _groups = new(), _houses = new(), _trades = new();
    private bool IsFree => copy.Style == GroupAddressStyle.Free;

    public IReadOnlyList<CopyNode> Nodes()
    {
        foreach (var i in plan.Items)
            if (!IsOnly(i) || !plan.Items.Any(d => d.Into == i))
                Hang(i, i.Level switch { CopyLevel.MainGroups or CopyLevel.MiddleGroups or CopyLevel.SubGroups => _groups, CopyLevel.BuildingParts => _houses, CopyLevel.Trades => _trades, _ => i is { Level: CopyLevel.Devices, Into: null } ? _bare : _topology });
        // In a room there are the devices too.
        foreach (var d in plan.Items.Where(i => i.Level == CopyLevel.Devices))
        {
            if (d.Room is { } room) { Hang(room, _houses); Under(room, d); }
            if (d.Trade is { } trade) { Hang(trade, _trades); Under(trade, d); }
        }
        var result = new List<CopyNode>();
        void Section(ImageSource icon, string text, object root) { if (_below.TryGetValue(root, out var all)) result.Add(new(icon, text, false, false, [.. all.OrderBy(Order).Select(o => Node(o, root == _topology || root == _bare))])); }
        Section(Icons.Topology, "Topology", _topology);
        Section(Icons.Device, "Devices without a Line", _bare);
        Section(Icons.Groups, "Group Addresses", _groups);
        Section(Icons.Home, "Buildings", _houses);
        Section(Icons.Settings, "Trades", _trades);
        return result;
    }

    /// <summary>Most lines have one segment, and nobody thinks of it.</summary>
    private static bool IsOnly(object o) => o is CopyItem { Level: CopyLevel.Segments, Source: Segment s, Into: CopyItem } ? s.Parent.Segments.Count < 2 : o is Segment t && t.Parent.Segments.Count < 2;

    private void Under(object parent, object child) { if (!_below.TryGetValue(parent, out var all)) _below[parent] = all = []; all.Add(child); }

    /// <summary>Puts something into the tree with all that it is in. What is there already is shown as far as something new is in it.</summary>
    private void Hang(object o, object root)
    {
        if (!_seen.Add(o)) return;
        object? up = o switch
        {
            CopyItem i => i.Into,
            Line l => l.Parent, Segment s => s.Parent, GroupRange r => r.ParentRange, BuildingPart b => b.ParentBuildingPart, Trade t => t.ParentTrade,
            _ => null,
        };
        if (up != null && IsOnly(up)) up = CopyPlan.LineAround(up);
        if (up != null) Hang(up, root);
        Under(up ?? root, o);
    }

    private string Address(object? o) => o switch
    {
        CopyItem { Level: CopyLevel.MainGroups } i when IsFree => $"{i.Range.First}–{i.Range.Last}",
        CopyItem { Level: CopyLevel.Areas or CopyLevel.MainGroups } i => $"{i.Number}",
        CopyItem { Level: CopyLevel.Lines } i => $"{Address(i.Into)}.{i.Number}",
        CopyItem { Level: CopyLevel.Devices } i => i.Into == null ? "" : $"{Address(CopyPlan.LineAround(i.Into))}.{i.Number}",
        CopyItem { Level: CopyLevel.MiddleGroups } i => $"{Address(i.Into)}/{i.Number}",
        CopyItem { Level: CopyLevel.SubGroups } i => Workbench.Style(copy.Style, i.Range.First),
        Area a => $"{a.Address}", Line l => l.AddressString, GroupAddress g => g.AddressString,
        GroupRange r => IsFree ? $"{r.RangeStart}–{r.RangeEnd}" : r.ParentRange is { } up ? $"{up.Address}/{r.Address}" : $"{r.Address}",
        _ => "",
    };

    private string Text(object o) => $"{Address(o)}  {o switch
    {
        CopyItem { Level: CopyLevel.Devices, Name: "" } i => i.Description.Length > 0 ? i.Description : ProjectTree.NameOf((Device)i.Source),
        CopyItem { Level: CopyLevel.Segments, Name: "" } i => $"Segment {i.Number}",
        CopyItem i => i.Name,
        Segment s => string.IsNullOrEmpty(s.Read("Name")) ? $"Segment {s.Number}" : s.Read("Name"),
        DomObject d => d.Read("Name"),
        _ => "",
    }}".Trim();

    private static ImageSource Icon(object o) => (o is CopyItem i ? i.Source : o) switch
    {
        Area => Icons.Area, Line or Segment => Icons.Line, Device => Icons.Device, GroupRange => Icons.Groups, GroupAddress => Icons.Address,
        BuildingFunction => Icons.Function, Trade => Icons.Settings, _ => Icons.Room,
    };

    private static int Order(object o) => o switch
    {
        CopyItem { Level: CopyLevel.SubGroups or CopyLevel.MainGroups or CopyLevel.MiddleGroups } i => i.Range.First,
        CopyItem i => i.Number ?? 0,
        Area a => a.Address, Line l => l.Address, GroupRange r => r.RangeStart, _ => 0,
    };

    /// <param name="isFull">With the group objects of devices. They are shown once, where the devices have their addresses.</param>
    private CopyNode Node(object o, bool isFull) => new(Icon(o), Text(o), o is CopyItem { IsMoved: true }, o is not CopyItem,
        [.. isFull && o is CopyItem { Level: CopyLevel.Devices } d ? Objects(d) : [], .. _below.GetValueOrDefault(o, []).OrderBy(Order).Select(x => Node(x, isFull))]);

    private IEnumerable<CopyNode> Objects(CopyItem item)
    {
        var device = (Device)item.Source;
        if (!_links.TryGetValue(device, out var links)) _links[device] = links = CopyPlan.Linked(device);
        foreach (var (o, all) in links)
        {
            var now = all.Select(g => groupFor(g, item.Copy)).OfType<object>().ToList();
            if (now.Count == 0) continue;
            var own = copy[CopyLevel.Devices].Renamed(o.Description, item.Copy);
            yield return new(Icons.Objects, $"{o.Number}: {string.Join(" – ", new[] { own.Length > 0 ? own : o.Text, o.FunctionText }.Where(t => t.Length > 0))}", false, false,
                [.. now.Select(g => new CopyNode(Icons.Address, Text(g), g is CopyItem { IsMoved: true }, g is not CopyItem, []))]);
        }
    }

    /// <summary>The preview as text, each step in with a tab. A star is at what did not get the wanted address.</summary>
    public static string TextOf(IEnumerable<CopyNode> nodes, int depth = 0) => string.Concat(nodes.Select(n => $"{new string('\t', depth)}{n.Text}{(n.IsMoved ? " *" : "")}{Environment.NewLine}{TextOf(n.Items, depth + 1)}"));
}
