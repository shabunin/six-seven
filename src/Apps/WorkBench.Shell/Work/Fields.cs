using System.Globalization;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Something that can be seen of an object, and mostly be set: how it is read, written, and what there is to choose from.</summary>
internal sealed record Field(string Label, Func<DomObject, string?> Get, Action<DomObject, string>? Set = null, Func<DomObject, IReadOnlyList<Choice>>? Choices = null, bool IsCheck = false, bool IsLong = false, bool IsSingle = false);

/// <summary>What the panel with the properties shows for what is selected.</summary>
internal static class Fields
{
    private static Field Text<T>(string label, Func<T, string?> get, Action<T, string>? set = null, bool isLong = false, bool isSingle = false) where T : DomObject =>
        new(label, o => get((T)o), set == null ? null : (o, v) => set((T)o, v), IsLong: isLong, IsSingle: isSingle);
    private static Field Check<T>(string label, Func<T, bool> get, Action<T, bool>? set) where T : DomObject =>
        new(label, o => get((T)o) ? "true" : "false", set == null ? null : (o, v) => set((T)o, v == "true"), IsCheck: true);
    private static Field Choose<T>(string label, Func<T, string?> get, Action<T, string> set, Func<T, IReadOnlyList<Choice>> choices) where T : DomObject =>
        new(label, o => get((T)o) ?? "", (o, v) => set((T)o, v), o => choices((T)o));
    private static Field Enumerated<T, TValue>(string label, Func<T, TValue> get, Action<T, TValue> set) where T : DomObject where TValue : struct, Enum =>
        Choose<T>(label, o => get(o).ToString(), (o, v) => set(o, Enum.Parse<TValue>(v)), _ => [.. Enum.GetValues<TValue>().Select(v => new Choice(v.ToString(), Words(v.ToString())))]);

    /// <summary>FinishedCommissioning as a text: Finished commissioning.</summary>
    internal static string Words(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]) ? $" {char.ToLowerInvariant(c)}" : $"{c}"));

    internal static string When(DateTime t) => t == default ? "" : t.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    private static readonly Field[] OfDevice =
    [
        Text<Device>("Address", d => d.IndividualAddressString, Workbench.SetAddress, isSingle: true),
        Text<Device>("Name", d => d.Name, (d, v) => d.Name = v),
        Text<Device>("Description", d => d.Description, (d, v) => d.Description = v, true),
        Choose<Device>("Room", d => d.Building?.Id, Workbench.SetRoom, d => Workbench.Rooms(d.Workspace().Project)),
        Text<Device>("Product", d => d.Product?.Text),
        Text<Device>("Order number", d => d.Product?.OrderNumber),
        Text<Device>("Manufacturer", d => Workbench.ManufacturerOf(d)),
        Text<Device>("Application", d => Workbench.ProgramOf(d)),
        Text<Device>("Serial number", d => Workbench.SerialOf(d)),
        Text<Device>("Loaded", d => string.Join(", ", new[] { (d.IndividualAddressLoaded, "address"), (d.ApplicationProgramLoaded, "application"), (d.ParametersLoaded, "parameters"), (d.CommunicationPartLoaded, "group addresses"), (d.MediumConfigLoaded && IpSettings.IsFor(d.Workspace().File, d.Element()), "IP settings") }.Where(l => l.Item1).Select(l => l.Item2))),
        Text<Device>("Last change", d => When(d.LastModified)),
        Text<Device>("Last download", d => When(d.LastDownload)),
        Text<Device>("Comment", d => d.Comment, (d, v) => d.Comment = v, true),
        Text<Device>("Installation notes", d => d.InstallationHints, (d, v) => d.InstallationHints = v, true),
        Enumerated<Device, CompletionStatus>("Status", d => d.CompletionStatus, (d, v) => d.CompletionStatus = v),
    ];

    /// <summary>More of it for routers and other devices in an IP network.</summary>
    private static readonly Field[] OfIpDevice =
    [
        Choose<Device>("IP address from", d => $"{d.IpConfig.Assign}", (d, v) => Workbench.SetIp(d, how: Enum.Parse<IpConfigAssignments>(v)), _ => [new("Auto", "The network"), new("Fixed", "The project")]),
        Text<Device>("IP address", d => Workbench.NameOf(d.IpConfig.IpAddress), (d, v) => Workbench.SetIp(d, address: v), isSingle: true),
        Text<Device>("Subnet mask", d => Workbench.NameOf(d.IpConfig.SubnetMask), (d, v) => Workbench.SetIp(d, mask: v)),
        Text<Device>("Gateway", d => Workbench.NameOf(d.IpConfig.DefaultGateway), (d, v) => Workbench.SetIp(d, gateway: v)),
        Text<Device>("Tunnel addresses", Workbench.TunnelsOf, Workbench.SetTunnels, isSingle: true),
    ];

    private static readonly Field[] OfGroupObject =
    [
        Text<ComObjectInstanceRef>("Number", o => $"{o.Number}"),
        Text<ComObjectInstanceRef>("Name", o => o.Text),
        Text<ComObjectInstanceRef>("Function", o => o.FunctionText),
        Text<ComObjectInstanceRef>("Description", o => o.Description, (o, v) => o.Description = v, true),
        Text<ComObjectInstanceRef>("Group addresses", o => Workbench.LinksOf(o), Workbench.SetLinks),
        Text<ComObjectInstanceRef>("Size", o => Workbench.NameOf(o.ObjectSize)),
        Text<ComObjectInstanceRef>("Type", o => string.Join(", ", o.DatapointTypes.Of<DomObject>().Select(Tables.NameOf))),
        Enumerated<ComObjectInstanceRef, Priority>("Priority", o => o.Priority, (o, v) => o.Priority = v),
        Check<ComObjectInstanceRef>("Communication", o => o.CommunicationFlag, (o, v) => o.CommunicationFlag = v),
        Check<ComObjectInstanceRef>("Read", o => o.ReadFlag, (o, v) => o.ReadFlag = v),
        Check<ComObjectInstanceRef>("Write", o => o.WriteFlag, (o, v) => o.WriteFlag = v),
        Check<ComObjectInstanceRef>("Transmit", o => o.TransmitFlag, (o, v) => o.TransmitFlag = v),
        Check<ComObjectInstanceRef>("Update", o => o.UpdateFlag, (o, v) => o.UpdateFlag = v),
        Check<ComObjectInstanceRef>("Read on init", o => o.ReadOnInitFlag, (o, v) => o.ReadOnInitFlag = v),
    ];

    private static readonly Field[] OfGroupAddress =
    [
        Text<GroupAddress>("Address", g => g.AddressString, Workbench.SetAddress, isSingle: true),
        Text<GroupAddress>("Name", g => g.Name, (g, v) => g.Name = v),
        Text<GroupAddress>("Description", g => g.Description, (g, v) => g.Description = v, true),
        Choose<GroupAddress>("Type", g => g.DatapointTypeObject?.Id, (g, v) => g.DatapointTypeObject = v.Length == 0 ? null! : g.Workspace().Find(v)!, g => Workbench.Types(g.Workspace())),
        Text<GroupAddress>("Size", g => g.ObjectSize is { } s ? Workbench.NameOf(s) : ""),
        Check<GroupAddress>("Central", g => g.Central, (g, v) => g.Central = v),
        Check<GroupAddress>("Passes couplers", g => g.Unfiltered, (g, v) => g.Unfiltered = v),
        Enumerated<GroupAddress, SecurityMode>("Security", g => g.SecurityMode, (g, v) => g.SecurityMode = v),
        Text<GroupAddress>("Comment", g => g.Comment, (g, v) => g.Comment = v, true),
    ];

    private static readonly Field[] OfGroupRange =
    [
        Text<GroupRange>("Address", r => r.Address is { } a ? $"{a}" : $"{r.RangeStart}–{r.RangeEnd}", (r, v) => r.Address = ushort.Parse(v, CultureInfo.InvariantCulture), isSingle: true),
        Text<GroupRange>("Name", r => r.Name, (r, v) => r.Name = v),
        Text<GroupRange>("Description", r => r.Description, (r, v) => r.Description = v, true),
        Text<GroupRange>("Addresses", r => $"{r.AllGroupAddressesInRange.Count} of {r.RangeEnd - r.RangeStart + 1}"),
        Check<GroupRange>("Passes couplers", r => r.Unfiltered, (r, v) => r.Unfiltered = v),
        Text<GroupRange>("Comment", r => r.Comment, (r, v) => r.Comment = v, true),
    ];

    private static readonly Field[] OfArea =
    [
        Text<Area>("Address", a => $"{a.Address}", (a, v) => a.Address = Workbench.Free(v, 15, a, a.Parent.Areas.Of<Area>().Where(o => o != a).Select(o => o.Address)), isSingle: true),
        Text<Area>("Name", a => a.Name, (a, v) => a.Name = v),
        Text<Area>("Description", a => a.Description, (a, v) => a.Description = v, true),
        Enumerated<Area, CompletionStatus>("Status", a => a.CompletionStatus, (a, v) => a.CompletionStatus = v),
        Text<Area>("Comment", a => a.Comment, (a, v) => a.Comment = v, true),
    ];

    private static readonly Field[] OfLine =
    [
        Text<Line>("Address", l => $"{l.Address}", (l, v) => l.Address = Workbench.Free(v, 15, l, l.Parent.Lines.Of<Line>().Where(o => o != l).Select(o => o.Address)), isSingle: true),
        Text<Line>("Name", l => l.Name, (l, v) => l.Name = v),
        Text<Line>("Description", l => l.Description, (l, v) => l.Description = v, true),
        Choose<Line>("Medium", l => l.FirstSegment()?.MediumType?.Id, (l, v) => l.FirstSegment().ChangeMediumType((MediumType)l.Workspace().Find(v)!), l => Workbench.Media(l.Workspace())),
        Text<Line>("Devices", l => $"{l.AllDevicesInLine.Count}"),
        Enumerated<Line, CompletionStatus>("Status", l => l.CompletionStatus, (l, v) => l.CompletionStatus = v),
        Text<Line>("Comment", l => l.Comment, (l, v) => l.Comment = v, true),
    ];

    /// <summary>More of it for a line or a backbone in an IP network.</summary>
    private static readonly Field[] OfIpLine =
    [
        Text<Line>("Routing address", l => l.Read("IPRoutingMulticastAddress") is { Length: > 0 } own ? own : $"{l.Parent.Parent.RoutingMulticastAddress}", (l, v) => l.RoutingMulticastAddress = Workbench.ReadMulticast(v)!),
        Text<Line>("Routing reach (TTL)", l => l.Read("MulticastTTL") ?? $"{l.Parent.Parent.MulticastTtl}", (l, v) => l.MulticastTtl = Workbench.ReadTtl(v)),
    ];

    private static readonly Field[] OfInstallation =
    [
        Text<Installation>("Name", i => i.Name, (i, v) => i.Name = v),
        .. Routing<Installation>(i => i),
    ];

    /// <summary>How the routers of an installation talk with each other.</summary>
    private static Field[] Routing<T>(Func<T, Installation> of) where T : DomObject =>
    [
        Text<T>("Routing address", o => $"{of(o).RoutingMulticastAddress}", (o, v) => Workbench.SetRouting(of(o), v)),
        Text<T>("Routing reach (TTL)", o => $"{of(o).MulticastTtl}", (o, v) => of(o).MulticastTtl = Workbench.ReadTtl(v)),
        Choose<T>("Routing security", o => $"{of(o).IpRoutingBackboneSecurity}", (o, v) => Workbench.SetRoutingSecurity(of(o), Enum.Parse<IpRoutingBackboneSecurity>(v)), _ => [new("Auto", "When all can"), new("On", "On"), new("Off", "Off")]),
    ];

    private static readonly Field[] OfSegment =
    [
        Text<Segment>("Number", s => $"{s.Number}"),
        Text<Segment>("Name", s => s.Name, (s, v) => s.Name = v),
        Text<Segment>("Description", s => s.Description, (s, v) => s.Description = v, true),
        Choose<Segment>("Medium", s => s.MediumType?.Id, (s, v) => s.ChangeMediumType((MediumType)s.Workspace().Find(v)!), s => Workbench.Media(s.Workspace())),
    ];

    private static readonly Field[] OfBuildingPart =
    [
        Text<BuildingPart>("Kind", b => Workbench.KindOf(b)),
        Text<BuildingPart>("Name", b => b.Name, (b, v) => b.Name = v),
        Text<BuildingPart>("Number", b => b.Number, (b, v) => b.Number = v),
        Text<BuildingPart>("Description", b => b.Description, (b, v) => b.Description = v, true),
        Choose<BuildingPart>("Line for new devices", b => b.CurrentLine?.Id, (b, v) => b.CurrentLine = (v.Length == 0 ? null : (Line?)b.Workspace().Find(v))!, b => Workbench.Lines(b.Workspace().Project)),
        Enumerated<BuildingPart, CompletionStatus>("Status", b => b.CompletionStatus, (b, v) => b.CompletionStatus = v),
        Text<BuildingPart>("Comment", b => b.Comment, (b, v) => b.Comment = v, true),
    ];

    private static readonly Field[] OfFunction =
    [
        Choose<BuildingFunction>("Kind", f => f.Read("Type"), (f, v) => f.Set("Type", v), f => Workbench.FunctionTypes(f.Workspace())),
        Text<BuildingFunction>("Name", f => f.Name, (f, v) => f.Name = v),
        Text<BuildingFunction>("Number", f => f.Number, (f, v) => f.Number = v),
        Text<BuildingFunction>("Description", f => f.Description, (f, v) => f.Description = v, true),
        Text<BuildingFunction>("Comment", f => f.Comment, (f, v) => f.Comment = v, true),
    ];

    private static readonly Field[] OfAddressInFunction =
    [
        Text<GroupAddressRef>("Address", r => r.GroupAddress?.ToString()),
        Text<GroupAddressRef>("Role", r => r.Read("Role"), (r, v) => r.Set("Role", v)),
        Text<GroupAddressRef>("Name", r => r.Read("Name"), (r, v) => r.Set("Name", v)),
    ];

    private static readonly Field[] OfTrade =
    [
        Text<Trade>("Name", t => t.Name, (t, v) => t.Name = v),
        Text<Trade>("Number", t => t.Number, (t, v) => t.Number = v),
        Text<Trade>("Description", t => t.Description, (t, v) => t.Description = v, true),
        Text<Trade>("Comment", t => t.Comment, (t, v) => t.Comment = v, true),
    ];

    private static readonly Field[] OfParameter =
    [
        Text<ParameterInstanceRef>("Parameter", p => p.Name),
        Text<ParameterInstanceRef>("Value", p => p.FormattedValue()),
    ];

    private static readonly Field[] OfProject =
    [
        Text<Project>("Name", p => p.Name, (p, v) => p.Name = v),
        Text<Project>("Project number", p => p.ProjectNumber, (p, v) => p.ProjectNumber = v),
        Text<Project>("Contract number", p => p.ContractNumber, (p, v) => p.ContractNumber = v),
        Text<Project>("Comment", p => p.Comment, (p, v) => p.Comment = v, true),
        Enumerated<Project, CompletionStatus>("Status", p => p.CompletionStatus, (p, v) => p.CompletionStatus = v),
        Text<Project>("Group addresses", p => p.GroupAddressStyle switch { GroupAddressStyle.ThreeLevel => "three levels", GroupAddressStyle.TwoLevel => "two levels", _ => "free" }),
        .. Routing<Project>(p => p.DefaultInstallation),
        Text<Project>("Start", p => When(p.ProjectStart)),
        Text<Project>("Last change", p => When(p.LastModified)),
        Text<Project>("File", p => p.Workspace().File.FilePlace),
        Text<Project>("Version of the data", p => $"{p.Workspace().File.SchemaVersion}"),
    ];

    private static Field[] For(IReadOnlyList<DomObject> all) => all[0] switch
    {
        Device when all.All(o => IpSettings.IsFor(o.Workspace().File, o.Element())) => [.. OfDevice, .. OfIpDevice.Where(f => f.Label != "Tunnel addresses" || all.Any(o => o is Device d && (d.AdditionalAddresses.Count > 0 || IpSettings.Tunnels(d.Workspace().File, d.Element()) > 0)))],
        Device => OfDevice,
        ComObjectInstanceRef => OfGroupObject,
        GroupAddress => OfGroupAddress,
        GroupRange => OfGroupRange,
        Area => OfArea,
        Line when all.All(o => IpSettings.IsIp(o.Element())) => [.. OfLine, .. OfIpLine],
        Line => OfLine,
        Installation => OfInstallation,
        Segment => OfSegment,
        BuildingPart => OfBuildingPart,
        BuildingFunction => OfFunction,
        GroupAddressRef => OfAddressInFunction,
        Trade => OfTrade,
        ParameterInstanceRef => OfParameter,
        Project p => p.Installations.Count > 1 ? [.. OfProject.Where(f => !f.Label.StartsWith("Routing", StringComparison.Ordinal))] : OfProject,
        _ => [],
    };

    /// <summary>What stands above the properties.</summary>
    public static string Title(IReadOnlyList<DomObject> all) => all.Count switch
    {
        0 => "",
        1 => Kind(all[0]),
        _ when all.Any(o => Kind(o) != Kind(all[0])) => Chosen.Count(all),
        _ => $"{Kind(all[0])} ×{all.Count}",
    };

    private static string Kind(DomObject o) => o switch
    {
        ComObjectInstanceRef => "Group object",
        GroupRange { ParentRange: null } => "Main group",
        GroupRange => "Middle group",
        BuildingFunction => "Function",
        GroupAddressRef => "Group address of a function",
        ParameterInstanceRef => "Parameter",
        _ => Words(o.GetType().Name),
    };

    /// <summary>Lines for the objects. Several of one kind are set together; a value that is not the same for all is left open.</summary>
    public static IReadOnlyList<FormLine> Lines(IReadOnlyList<DomObject> all) => Lines(all, _ => true);

    /// <summary>Comment and note fields for the Comments tab of the sidebar.</summary>
    public static IReadOnlyList<FormLine> CommentLines(IReadOnlyList<DomObject> all) =>
        Lines(all, f => f.Label is "Comment" or "Installation notes" or "Description");

    /// <summary>Read-only and technical summary fields for the Info tab of the sidebar.</summary>
    public static IReadOnlyList<FormLine> InfoLines(IReadOnlyList<DomObject> all) =>
        Lines(all, f => f.Set == null || f.Label is "Status" or "Address" or "Name");

    private static IReadOnlyList<FormLine> Lines(IReadOnlyList<DomObject> all, Func<Field, bool> include)
    {
        if (all.Count == 0 || all.Any(o => o.GetType() != all[0].GetType())) return [];
        var key = all.Count == 1 ? all[0].Id + all[0].Read("RefId") : $"{all.Count} {all[0].Id}{all[0].Read("RefId")}";
        var lines = new List<FormLine>();
        var isLocked = all[0].Workspace().File.Forbidden != null;
        foreach (var f in For(all))
        {
            if (!include(f)) continue;
            if (f.IsSingle && all.Count > 1) continue;
            var value = f.Get(all[0]) ?? "";
            var isOpen = all.Skip(1).Any(o => (f.Get(o) ?? "") != value);
            if (isOpen) value = "";
            var name = $"{key} {f.Label}";
            ValueLine line;
            if (f.Choices != null)
            {
                var choices = f.Choices(all[0]);
                if (isOpen) choices = [new("", "(different)"), .. choices.Where(c => c.Value.Length > 0)];
                else if (!choices.Any(c => c.Value == value)) choices = [new(value, value), .. choices];
                line = new ChoiceLine(name) { Choices = choices };
            }
            else if (f.IsCheck) line = new CheckLine(name);
            else line = new TextLine(name) { IsLong = f.IsLong };
            (line.Label, line.Value, line.IsReadOnly, line.Of) = (f.Label, value, f.Set == null || isLocked, all[0]);
            if (isOpen && f.Choices == null) line.Hint = "Not the same for all";
            if (f.Set is { } set) line.Changed = v => all[0].Edit($"{Kind(all[0])}: {f.Label}", () => { foreach (var o in all) set(o, v); });
            lines.Add(line);
        }
        return lines;
    }
}
