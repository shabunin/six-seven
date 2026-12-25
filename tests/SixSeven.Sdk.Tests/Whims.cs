using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Exceptions;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>Someone who does whatever comes into their mind.</summary>
internal sealed class Whims(int seed)
{
    private readonly Random _any = new(seed);
    private int _count;

    /// <summary>Only these come to mind, by their numbers in <see cref="Do"/>. The more often one is named, the more often it comes.</summary>
    public int[]? Only { get; init; }
    /// <summary>New products come to mind too.</summary>
    public bool HasCatalog { get; init; } = seed % 2 == 0;
    private static readonly Lazy<KnxArchive>[] Catalog = [.. Enumerable.Range(2, 4).Select(n => new Lazy<KnxArchive>(() => Sample.Products($"{n}", $"000{n}-10-ABCD")))];

    public int Next(int limit) => _any.Next(limit);
    private T? One<T>(IEnumerable<T> from) where T : class { var l = from.ToList(); return l.Count == 0 ? null : l[_any.Next(l.Count)]; }

    /// <returns>What was done, or why not.</returns>
    public string Do(Model m)
    {
        var (history, all, n) = (m.File.History, m.Project.DefaultInstallation, ++_count);
        var device = One(all.AllDevices.Of<Device>());
        var address = One(all.AllGroupAddresses.Of<GroupAddress>());
        void Delete(DomObject o) => o.Edit("Delete", () => m.Remove([o.Xml]));
        IEnumerable<BuildingPart> Under(BuildingPart p) => p.BuildingParts.Of<BuildingPart>().SelectMany(Under).Prepend(p);
        List<Line> Lines() => [.. all.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>())];
        List<BuildingPart> Places() => [.. all.Buildings.Of<BuildingPart>().SelectMany(Under)];
        List<GroupRange> Groups() => [.. all.GroupRanges.Of<GroupRange>().SelectMany(g => g.GroupRanges.Of<GroupRange>())];
        try
        {
            switch (Only is { } some ? some[_any.Next(some.Length)] : _any.Next(HasCatalog ? 37 : 35))
            {
                case 0 when device != null: device.Name = $"Device {n}"; return "name";
                case 1 when address != null: address.Description = $"Address {n}"; return "description";
                case 2 when address != null: address.GroupRange.GroupAddresses.Add($"New {n}", 1); return "new address";
                case 3 when address != null && all.AllGroupAddresses.Count > 2: Delete(address); return "delete address";
                case 4 when device != null: all.AllDevices.Copy([device], 1); return "copy device";
                case 5 when device != null && all.AllDevices.Count > 2: Delete(device); return "delete device";
                case 6 or 7 when history.Undoable.Count > 0: history.Undo(); return "undo";
                case 8 when history.Redoable.Count > 0: history.Redo(); return "redo";
                case 9 when device != null && address != null && One(device.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>()) is { } o: o.Link(address); return "link";
                case 10: One(all.Areas.Of<Area>())!.Lines.Add($"Line {n}", 1); return "new line";
                case 11 or 15 when device != null && One(device.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>()) is { } p: p.Value = _any.Next(3); return "parameter";
                case 12 when device != null: One(One(all.Areas.Of<Area>())!.Lines.Of<Line>())?.Link([device]); return "to a line";
                case 13: all.Buildings.Add($"House {n}", BuildingPartType.Building); return "new house";
                case 14 when device != null: One(all.Buildings.Of<BuildingPart>())?.Link([device]); return "to a house";
                case 16 when history.Undoable.Count > 0: history.UndoTo(One(history.Undoable.TakeLast(5))!); return "undo some";
                case 17 when history.Redoable.Count > 0: history.RedoTo(One(history.Redoable.TakeLast(5))!); return "redo some";
                case 18 when address != null: address.Edit("Number", () => address.Address = (ushort)(address.GroupRange.RangeStart + _any.Next(20))); return "number";
                case 19 when device?.Line is { } line && (ushort)(1 + _any.Next(20)) is var free && line.AllDevicesInLine.Of<Device>().All(d => d.Address != free): device.Address = free; return "address";
                case 20 when One(Lines()) is { } line && all.AllDevices.Count - line.AllDevicesInLine.Count > 1: Delete(line); return "delete line";
                case 21 when One(Lines()) is { } line: One(all.Areas.Of<Area>())!.Move(line, AddressAllocations.FirstFree); return "line to an area";
                case 22 when One(Lines()) is { } line && (ushort)_any.Next(16) is var free && line.Area.Lines.Of<Line>().All(l => l.Address != free): line.Address = free; return "number of a line";
                case 23: all.Areas.Add($"Area {n}", 1); return "new area";
                case 24 when One(Places()) is { } place: Delete(place); return "delete house";
                case 25 when One(Places()) is { } place && One(Places()) is { } to && !to.Xml.AncestorsAndSelf().Contains(place.Xml): to.Move(place); return "house to a house";
                case 26 when One(Places()) is { } place: place.BuildingParts.Add($"Room {n}", BuildingPartType.Room); return "new room";
                case 27 when One(Places().Where(p => p.Devices.Count > 0)) is { } place: place.Unlink(One(place.Devices.Of<Device>())!); return "out of a house";
                case 28 when One(all.GroupRanges.Of<GroupRange>()) is { } main: main.GroupRanges.Add($"Group {n}", 1); return "new group";
                case 29 when One(Groups()) is { } group && all.AllGroupAddresses.Count - group.AllGroupAddressesInRange.Count > 1: Delete(group); return "delete group";
                case 30 when One(Groups()) is { } group: group.Address = (ushort)_any.Next(8); return "number of a group";
                case 31 when One(all.GroupRanges.Of<GroupRange>()) is { } main: main.Address = (ushort)_any.Next(8); return "number of a main group";
                case 32 when address != null && One(Groups()) is { } group: group.Move(address, AddressAllocations.FirstFree); return "address to a group";
                case 33 when One(Groups()) is { } group && One(all.GroupRanges.Of<GroupRange>()) is { } main: main.Move(group, AddressAllocations.FirstFree); return "group to a main group";
                case 34 when One(all.AllGroupAddresses.Of<GroupAddress>().Where(g => g.IsConnected)) is { } linked: One(linked.Connectors.Of<Connector>())!.Parent.Unlink(linked); return "unlink";
                case 35 or 36 when One(Lines()) is { } line: Sample.Add(m, Catalog[_any.Next(Catalog.Length)].Value, line); return "new product";
                default: return "nothing";
            }
        }
        catch (Exception e) when (e is ObjectModelException or ValueException or ArgumentException { ParamName: null or "value" }) { return $"refused: {e.Message}"; }
    }

    public static XElement Written(XElement e) => new(e.Name, e.Attributes().Where(a => !a.IsNamespaceDeclaration).OrderBy(a => a.Name.ToString(), StringComparer.Ordinal), e.HasElements ? e.Elements().Select(Written) : e.Value.Length > 0 ? e.Value : null);

    /// <summary>All that is in the project, as it would be written; the order of attributes is nothing.</summary>
    public static string Contents(KnxProject p, bool isWhole = true) => string.Join('\n', p.Archive.Names.Order(StringComparer.Ordinal).Where(n => isWhole || n.StartsWith("P-", StringComparison.Ordinal) && !n.EndsWith(".signature", StringComparison.Ordinal))
        .Select(n => $"{n}: {(n.EndsWith(".xml", StringComparison.Ordinal) ? Written(p.Archive.Document(n)!.Root!).ToString() : Convert.ToHexString(p.Archive.Read(n)!))}"));

    /// <summary>What an edit does, in short.</summary>
    public static string Text(HistoryEdit edit)
    {
        static string Name(object? e) => e is XElement x ? $"{x.Name.LocalName} {(string?)x.Attribute("Id") ?? (string?)x.Attribute("RefId")}" : $"{e}";
        return (edit.IsQuiet ? "~" : "") + edit switch
        {
            ValueEdit v => $"{Name(v.Of)}.{v.Name.LocalName}: {v.From ?? "-"} > {v.To ?? "-"}",
            PartEdit p => $"{(p.HasCome ? "+" : "-")}{Name(p.Part)} in {Name(p.Around)}",
            _ => edit.GetType().Name,
        };
    }

    // Of these there is one at most in what they are in.
    private static readonly HashSet<string> Single = ["Topology", "Locations", "Buildings", "GroupAddresses", "GroupRanges", "Trades", "ParameterInstanceRefs", "ComObjectInstanceRefs", "AdditionalAddresses", "ChannelInstances", "ModuleInstances",
        "GroupObjectTree", "IPConfig", "Security", "RfFastAckSlots", "UnassignedDevices", "AdditionalGroupAddresses", "BusInterfaces", "Connectors", "Send"];

    /// <summary>What no project should have: the same identifier, number or address for two things, something twice of which there is only one, a device in two rooms, or a name of something that is not there.</summary>
    public static List<string> Twice(KnxProject p)
    {
        var all = p.Data.Descendants().ToList();
        static string? Of(XElement e, string name) => (string?)e.Attribute(name);
        static IEnumerable<string> More<T>(string what, IEnumerable<T> from, Func<T, object?> key) => from.GroupBy(key).Where(g => g.Key != null && g.Count() > 1).Select(g => $"{what} {g.Key}");
        var faults = new List<string>();
        foreach (var n in new[] { "Id", "Puid" }) faults.AddRange(More(n, all, e => e.Name.LocalName == "ModuleInstance" ? null : Of(e, n)));
        foreach (var e in all.Where(e => e.HasElements))
        {
            faults.AddRange(More($"in {e.Name.LocalName} {Of(e, "Id")}: ", e.Elements(), c => Single.Contains(c.Name.LocalName) ? c.Name.LocalName : null));
            if (e.Name.LocalName is "ParameterInstanceRefs" or "ComObjectInstanceRefs" or "ChannelInstances" or "BusInterfaces" or "Connectors" or "Arguments" or "ModuleInstances")
                faults.AddRange(More($"in {e.Name.LocalName} of {Of(e.Parent!, "Id")}: ", e.Elements(), c => Of(c, "RefId") ?? Of(c, "GroupAddressRefId")));
            if (e.Name.LocalName is "Topology" or "Area") faults.AddRange(More($"in {Of(e, "Id")}: address", e.Elements().Where(c => c.Name.LocalName is "Area" or "Line"), c => Of(c, "Address")));
            if (e.Name.LocalName == "Line")
            {
                faults.AddRange(More($"in {Of(e, "Id")}: device", e.Descendants().Where(d => d.Name.LocalName is "DeviceInstance" || d.Name.LocalName == "Address" && d.Parent!.Name.LocalName == "AdditionalAddresses"), d => (int?)d.Attribute("Address") & 255));
                faults.AddRange(More($"in {Of(e, "Id")}: segment", e.Elements(p.Ns + "Segment"), c => Of(c, "Number")));
            }
            var ranges = e.Elements(p.Ns + "GroupRange").Select(r => (From: (int?)r.Attribute("RangeStart") ?? 0, To: (int?)r.Attribute("RangeEnd") ?? 0)).OrderBy(r => r.From).ToList();
            faults.AddRange(ranges.Zip(ranges.Skip(1)).Where(r => r.Second.From <= r.First.To).Select(r => $"range {r.Second.From} in {Of(e, "Id")}"));
        }
        foreach (var i in p.Data.Descendants(p.Ns + "Installation"))
        {
            faults.AddRange(More("group address", i.Elements(p.Ns + "GroupAddresses").Descendants(p.Ns + "GroupAddress"), g => Of(g, "Address")));
            foreach (var places in new[] { "Locations", "Buildings", "Trades" }) faults.AddRange(More($"in {places}: ", i.Elements(p.Ns + places).Descendants(p.Ns + "DeviceInstanceRef"), r => Of(r, "RefId")));
        }
        foreach (var g in p.Data.Descendants(p.Ns + "GroupAddress")) if ((int?)g.Attribute("Address") is var n && g.Parent!.Name.LocalName == "GroupRange" && (n < (int?)g.Parent.Attribute("RangeStart") || n > (int?)g.Parent.Attribute("RangeEnd"))) faults.Add($"group address {n} out of its range");
        foreach (var e in all)
            foreach (var a in e.Attributes())
                if (a.Name.LocalName is "Links" or "GroupAddressRefId" or "DefaultLine" or "DefaultGroupRange" || a.Name.LocalName == "RefId" && e.Name.LocalName is "DeviceInstanceRef" or "GroupAddressRef")
                    foreach (var id in a.Value.Split(' ')) if (p.Find(id) == null) faults.Add($"{a.Name.LocalName} {id} in {e.Name.LocalName} is nowhere");
        foreach (var v in p.Data.Descendants(p.Ns + "ParameterInstanceRef")) if (v.Attribute("Value") == null) faults.Add($"{Of(v, "RefId")} has no value");
        foreach (var d in p.Data.Descendants(p.Ns + "DeviceInstance"))
        {
            foreach (var n in new[] { "ProductRefId", "Hardware2ProgramRefId" }) if (Of(d, n) is { Length: > 0 } id && p.FindProduct(id) == null) faults.Add($"{Of(d, "Id")} has no {id}");
            // What the parameters bring up is noted in the device.
            if (d.Element(p.Ns + "GroupObjectTree") is not { } tree || p.ProgramOf(d) is not { } program || p.Configuration(d) is not { } c) continue;
            static string Text(XElement? e) => e == null ? "" : $"{Of(e, "Type")} {Of(e, "RefId")} {string.Join(' ', (Of(e, "GroupObjectInstances") ?? "").Split(' ').Order(StringComparer.Ordinal))}({string.Join(',', e.Elements().Select(Text))})";
            if (Text(tree) != Text(SixSeven.Core.GroupObjectTree.Build(c.Shown(), program.Id, p.Ns, p.SchemaVersion == 20))) faults.Add($"{Of(d, "Id")} has a tree that is not of its parameters");
        }
        return faults;
    }
}
