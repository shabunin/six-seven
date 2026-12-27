using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>The chapters of a report.</summary>
[Flags]
public enum Chapters { None = 0, Devices = 1, Buildings = 2, Addresses = 4, Objects = 8, Parameters = 16, AllParameters = 32 }

/// <summary>A project on paper: what is in it, as a document that can be looked at and printed.</summary>
internal sealed class Report : Sheets
{
    private readonly ProjectWorkspace _model;

    private Report(ProjectWorkspace model, Size page) : base(page) => _model = model;

    /// <param name="only">The devices whose objects and parameters are wanted, or nothing for all.</param>
    public static FlowDocument Of(ProjectWorkspace model, Chapters what, Size page, IReadOnlyCollection<Device>? only = null)
    {
        var r = new Report(model, page);
        r.Title();
        var several = model.Project.Installations.Count > 1;
        foreach (var i in model.Project.Installations.Of<Installation>())
        {
            if (several) r.Head(i.Name.Length > 0 ? i.Name : "Installation", 0);
            if (what.HasFlag(Chapters.Devices)) r.Devices(i);
            if (what.HasFlag(Chapters.Buildings)) r.Buildings(i);
            if (what.HasFlag(Chapters.Addresses)) r.Addresses(i);
            if ((what & (Chapters.Objects | Chapters.Parameters)) == 0) continue;
            r.Head("Devices in detail", 1);
            foreach (var d in i.AllDevices.Of<Device>().OrderBy(d => d.IndividualAddress)) if (only == null || only.Contains(d)) r.Details(d, what);
        }
        return r.Document;
    }

    // ------------------------------------------------------------ the chapters

    private void Title()
    {
        var p = _model.Project;
        Head(p.Name, 0);
        var devices = p.Installations.Of<Installation>().Sum(i => i.AllDevices.Count);
        static int Count(GroupRange r) => r.GroupAddresses.Count + r.GroupRanges.Of<GroupRange>().Sum(Count);
        var addresses = p.Installations.Of<Installation>().SelectMany(i => i.GroupRanges.Of<GroupRange>()).Sum(Count);
        Table([1, 4], null,
        [
            .. new[] { ("Project number", p.ProjectNumber), ("Contract number", p.ContractNumber), ("Comment", p.Comment) }.Where(l => !string.IsNullOrWhiteSpace(l.Item2)).Select(l => new[] { l.Item1, l.Item2 }),
            ["Contents", $"{Workbench.Some(devices, "device")}, {Workbench.Some(addresses, "group address", "group addresses")}"],
            ["Printed", DateTime.Now.ToString("g", CultureInfo.CurrentCulture)],
        ]);
    }

    private void Devices(Installation i)
    {
        Head("Devices", 1);
        double[] widths = [.7, 2, 2, 1.3, 1.4, 1.2];
        string[] heads = ["Address", "Name", "Product", "Order number", "Manufacturer", "Room"];
        static string[] Cells(Device d) => [d.IndividualAddressString, d.Name, d.Product?.Text ?? "", d.Product?.OrderNumber ?? "", Workbench.ManufacturerOf(d), d.Building?.Name ?? ""];
        foreach (var l in i.Areas.Of<Area>().OrderBy(a => a.Address).SelectMany(a => a.Lines.Of<Line>().OrderBy(l => l.Address)))
        {
            var all = l.AllDevicesInLine.Of<Device>().OrderBy(d => d.IndividualAddress).ToList();
            if (all.Count == 0) continue;
            Head($"{l.Parent.Address}.{l.Address}  {l.Name}", 2);
            Table(widths, heads, all.Select(Cells));
        }
        if (i.UnassignedDevices.Count == 0) return;
        Head("Without a line", 2);
        Table(widths, heads, i.UnassignedDevices.Of<Device>().Select(Cells));
    }

    private void Buildings(Installation i)
    {
        if (i.Buildings.Count == 0) return;
        Head("Buildings", 1);
        var rows = new List<string[]>();
        void Add(BuildingPart b, int depth)
        {
            var before = new string(' ', depth);
            rows.Add([before + b.Name, b.Type.ToString(), ""]);
            foreach (var d in b.Devices.Of<Device>().OrderBy(d => d.IndividualAddress)) rows.Add(["", d.IndividualAddressString, ProjectTree.NameOf(d)]);
            foreach (var f in b.BuildingFunctions.Of<BuildingFunction>()) rows.Add(["", "Function", $"{f.Name}: {string.Join(", ", f.GroupAddressRefs.Of<GroupAddressRef>().Select(r => r.GroupAddress?.AddressString).OfType<string>())}"]);
            foreach (var c in b.BuildingParts.Of<BuildingPart>()) Add(c, depth + 1);
        }
        foreach (var b in i.Buildings.Of<BuildingPart>()) Add(b, 0);
        Table([2, 1.2, 3], ["Part", "Type or address", "Contents"], rows, r => r[0].Length > 0);
    }

    private void Addresses(Installation i)
    {
        if (i.GroupRanges.Count == 0) return;
        Head("Group addresses", 1);
        void Add(GroupRange r, int level)
        {
            var here = r.GroupAddresses.Of<GroupAddress>().OrderBy(g => g.Address).ToList();
            var below = r.GroupRanges.Of<GroupRange>().OrderBy(c => c.RangeStart).ToList();
            Head(ProjectTree.NumberOf(r, _model.Project.GroupAddressStyle) + "  " + r.Name, level);
            if (here.Count > 0)
                Table([.7, 2.2, 1.6, 3], ["Address", "Name", "Type", "Group objects"], here.Select(g =>
                {
                    var row = new GroupAddressRow(g);
                    return new[] { row.Address, g.Description is { Length: > 0 } more ? $"{row.Name}\n{more}" : row.Name, row.Type, row.Links.Replace(", ", "\n", StringComparison.Ordinal) };
                }));
            foreach (var c in below) Add(c, 3);
        }
        foreach (var r in i.GroupRanges.Of<GroupRange>().OrderBy(r => r.RangeStart)) Add(r, 2);
    }

    private void Details(Device d, Chapters what)
    {
        Head($"{d.IndividualAddressString}  {ProjectTree.NameOf(d)}", 2);
        Text(string.Join(", ", new[] { d.Product?.Text, d.Product?.OrderNumber, Workbench.ManufacturerOf(d), Workbench.ProgramOf(d) }.Where(t => !string.IsNullOrWhiteSpace(t))), Grey);
        if (d.Description is { Length: > 0 } more) Text(more);
        if (what.HasFlag(Chapters.Objects) && d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => new GroupObjectRow(o)).ToList() is { Count: > 0 } objects)
        {
            Head("Group objects", 3);
            Table([.4, 1.8, 1.8, 1.2, .7, .9, 1.6], ["No.", "Name", "Function", "Group addresses", "Size", "Flags", "Type"], objects.Select(o => new[] { $"{o.Number}", o.Name, o.Function, o.Groups, o.Size, o.Flags, o.Type }));
        }
        if (what.HasFlag(Chapters.Parameters) && _model.File.Configuration(d.Element()) is { } configuration) Parameters(configuration.Pages(), what.HasFlag(Chapters.AllParameters));
    }

    private void Parameters(IReadOnlyList<ParameterPage> pages, bool all)
    {
        var rows = new List<string[]>();
        void Add(ParameterPage p, string before)
        {
            var title = before.Length > 0 ? $"{before} / {p.Title}" : p.Title;
            static IEnumerable<ParameterItem> In(IEnumerable<PageItem> items) => items.SelectMany(i => i switch { ParameterItem x => [x], TableItem t => In(t.Items), _ => [] });
            var here = In(p.Items).Where(i => (all || !i.IsDefault) && i.Format.Kind != ValueKind.Unknown).ToList();
            if (here.Count > 0) rows.Add([title, ""]);
            foreach (var i in here)
            {
                var value = i.Format.Show(i.Value);
                rows.Add([" " + i.Label, i.Unit.Length > 0 && i.Format.Kind != ValueKind.Choice ? $"{value} {i.Unit}" : value]);
            }
            foreach (var c in p.Pages) Add(c, title);
        }
        foreach (var p in pages) Add(p, "");
        Head(all ? "Parameters" : "Changed parameters", 3);
        if (rows.Count == 0) Text(all ? "None" : "All parameters have their default values.", Grey);
        else Table([3, 2], null, rows, r => !r[0].StartsWith(' '));
    }
}
