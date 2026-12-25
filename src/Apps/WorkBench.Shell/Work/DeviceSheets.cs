using System.Windows;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Sheets about devices: what a coupler lets through, and labels to put on the devices.</summary>
internal static class DeviceSheets
{
    /// <summary>The filter table that a coupler gets with its download, as a sheet to read before that.</summary>
    public static SheetsWindow Filter(Window owner, ProjectWorkspace m, Device coupler)
    {
        var routed = FilterTable.Of(m.File, coupler.Element()).RoutedAddresses;
        var known = coupler.Installation.GroupAddressesByNumber();
        var style = m.Project.GroupAddressStyle;
        var line = coupler.Up<Line>()!;
        var (inside, outside) = line.Address == 0 ? ($"area {line.Parent.Address}", "the other areas") : ($"line {line.AddressString}", "the other lines");
        var name = $"Filter table of {coupler.IndividualAddressString} {ProjectTree.NameOf(coupler)}".TrimEnd();
        return new(owner, name, page =>
        {
            var s = new Sheets(page);
            s.Head(name, 0);
            s.Text($"The coupler lets {(routed.Count == 1 ? "1 group address" : $"{routed.Count} group addresses")} through between {inside} and {outside}. All others stay on their side.");
            s.Text("An address goes through when group objects on both sides have it, or when it is set to go through couplers always. A device that works as a repeater has no filter table.");
            if (routed.Count > 0)
                s.Table([1, 3, 2, 2], ["Address", "Name", "Data type", "Why"], routed.Select(a => known.TryGetValue(a, out var g)
                    ? new[] { g.AddressString, g.Name, Tables.NameOf(g.DatapointTypeObject), g.Read("Unfiltered") is "true" or "1" ? "Always goes through" : "Used on both sides" }
                    : [Workbench.Style(style, a), "", "", ""]));
            return s.Document;
        });
    }

    /// <summary>Labels for devices, three beside each other: address, name, place and product.</summary>
    public static SheetsWindow Labels(Window owner, IReadOnlyList<Device> devices) => new(owner, "Labels", page =>
    {
        var s = new Sheets(page);
        s.Cells(3, devices.OrderBy(d => d.IndividualAddress).Select(d => (d.IndividualAddress == null ? "–" : d.IndividualAddressString, new[] { ProjectTree.NameOf(d), d.Building?.Name ?? "", d.Read("Description") ?? "" }.Where(t => t.Length > 0).ToArray())));
        return s.Document;
    });
}
