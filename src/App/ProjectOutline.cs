using System.Collections.Generic;
using System.Linq;
using Knx.Ets.Common.Resources.Enumerations;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.Project;

#if WORKBENCH
namespace WorkBench;
#else
namespace SixSeven.Host;
#endif

/// <summary>Sections shared by the host and the independently compiled workbench.</summary>
public enum Part { Topology, GroupAddresses, Buildings, Trades, WithoutLine }

/// <summary>The SDK object or folder and its children, before any controls are created.</summary>
internal class Wanted(object key, string text, EtsImageResource icon, List<Wanted> children)
{
    public object Key { get; } = key;
    public string Text { get; } = text;
    public EtsImageResource Icon { get; } = icon;
    public List<Wanted> Children { get; } = children;
    public IEnumerable<Wanted> All => new[] { this }.Concat(Children.SelectMany(c => c.All));
}

internal static partial class ProjectTree
{
    public static List<Wanted> Of(Project p)
    {
        var several = p.Installations.Count > 1;
        var all = new List<Wanted>();
        foreach (var i in p.Installations.OfType<Installation>())
        {
            var name = several ? $" – {i.Name}" : "";
            all.Add(new(new Place(i, Part.Topology), "Topology" + name, EtsImageResource.TopologyView, Topology(i)));
            all.Add(new(new Place(i, Part.GroupAddresses), "Group addresses" + name, EtsImageResource.GroupAddressView, [.. i.GroupRanges.OfType<GroupRange>().OrderBy(r => r.RangeStart).Select(r => Of(r, p.GroupAddressStyle))]));
            all.Add(new(new Place(i, Part.Buildings), "Buildings" + name, EtsImageResource.BuildingView, [.. i.Buildings.OfType<BuildingPart>().Select(Of)]));
            all.Add(new(new Place(i, Part.Trades), "Trades" + name, EtsImageResource.Trade, [.. i.Trades.OfType<Trade>().Select(Of)]));
        }
        return all;
    }

    private static string Join(object? number, string? name) => string.IsNullOrEmpty(name) ? $"{number}" : $"{number}  {name}";

    private static List<Wanted> Topology(Installation i)
    {
        var all = i.Areas.OfType<Area>().OrderBy(a => a.Address).Select(a => new Wanted(a, Join(a.Address, a.Name), EtsImageResource.Area,
            [.. a.Lines.OfType<Line>().OrderBy(l => l.Address).Select(l => new Wanted(l, Join($"{a.Address}.{l.Address}", l.Name), EtsImageResource.Line, Devices(l)))])).ToList();
        if (i.UnassignedDevices.Count > 0) all.Add(new(new Place(i, Part.WithoutLine), "Without a line", EtsImageResource.Folder, [.. i.UnassignedDevices.OfType<Device>().Select(Of)]));
        return all;
    }

    private static List<Wanted> Devices(Line l)
    {
        var segments = l.Segments.OfType<Segment>().ToList();
        static List<Wanted> In(Segment s) => [.. s.Devices.OfType<Device>().OrderBy(d => d.IndividualAddress).Select(Of)];
        return segments.Count == 1 ? In(segments[0]) : [.. segments.Select(s => new Wanted(s, Join($"Segment {s.Number}", s.Name), EtsImageResource.Segment, In(s)))];
    }

    private static Wanted Of(Device d) => new(d, Join(d.IndividualAddressString, NameOf(d)), EtsImageResource.Device, []);

    /// <summary>What the device is called in the project, or else in the catalog.</summary>
    public static string NameOf(Device d) => !string.IsNullOrEmpty(d.Name) ? d.Name : d.Product?.Text ?? "";

    /// <summary>1/2, or from where to where it goes when the addresses have no levels.</summary>
    public static string NumberOf(GroupRange r, GroupAddressStyle style) => style == GroupAddressStyle.Free ? $"{r.RangeStart}–{r.RangeEnd}" : r.ParentRange is { } up ? $"{up.Address}/{r.Address}" : $"{r.Address}";

    private static Wanted Of(GroupRange r, GroupAddressStyle style)
    {
        return new(r, Join(NumberOf(r, style), r.Name), r.ParentRange == null ? EtsImageResource.GroupRangeMain : EtsImageResource.GroupRangeMiddle,
            [.. r.GroupRanges.OfType<GroupRange>().OrderBy(c => c.RangeStart).Select(c => Of(c, style)), .. r.GroupAddresses.OfType<GroupAddress>().OrderBy(g => g.Address).Select(g => new Wanted(g, Join(g.AddressString, g.Name), EtsImageResource.GroupAddress, []))]);
    }

    private static Wanted Of(BuildingPart b) => new(b, b.Name, b.Type switch
    {
        BuildingPartType.Building => EtsImageResource.Building,
        BuildingPartType.Floor => EtsImageResource.Floor,
        BuildingPartType.Room => EtsImageResource.Room,
        BuildingPartType.Corridor => EtsImageResource.Corridor,
        BuildingPartType.Stairway => EtsImageResource.Stairway,
        BuildingPartType.DistributionBoard => EtsImageResource.Cabinet,
        _ => EtsImageResource.BuildingPart,
    }, [.. b.BuildingParts.OfType<BuildingPart>().Select(Of), .. b.BuildingFunctions.OfType<BuildingFunction>().Select(f => new Wanted(f, f.Name, EtsImageResource.BuildingFunction, [])), .. b.Devices.OfType<Device>().OrderBy(d => d.IndividualAddress).Select(Of)]);

    private static Wanted Of(Trade t) => new(t, t.Name, EtsImageResource.Trade, [.. t.Trades.OfType<Trade>().Select(Of), .. t.Devices.OfType<Device>().OrderBy(d => d.IndividualAddress).Select(Of)]);
}
