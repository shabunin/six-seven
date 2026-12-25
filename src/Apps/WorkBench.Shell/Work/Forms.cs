using System.Globalization;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Something that can be added to a project.</summary>
/// <param name="Name">How it is called where the menu <b>Add</b> does not stand around it.</param>
/// <param name="Of">The kinds of things that it is mostly added to.</param>
internal sealed record Addition(string Header, string Name, Thing Of, Func<ProjectWorkspace, object?, Form?> Make)
{
    /// <summary>What it comes into, when it does not stand by itself.</summary>
    public Func<ProjectWorkspace, object?, DomObject?>? Into { get; init; }
    /// <summary>Why it cannot be added there, or null.</summary>
    public Func<ProjectWorkspace, object?, string?>? Lacks { get; init; }
    /// <summary>What there is then.</summary>
    public required Thing Makes { get; init; }
    /// <summary>How many can be made at once.</summary>
    public int Most { get; init; } = 1;
}

/// <summary>The questions of the program before it adds or copies something.</summary>
internal static class Forms
{
    private const int MostLines = 16, MostGroups = 32, MostAddresses = 2048, MostParts = 255;
    private static string Where(string text, object? of) => of == null ? text : $"{text} {of}";

    /// <summary>What can be added, in the order of the menu; null is a line between.</summary>
    public static readonly Addition?[] Adding =
    [
        new("_Area…", "Add area…", Thing.Topology, Area) { Makes = Thing.Area, Most = MostLines },
        new("_Line…", "Add line…", Thing.Area, Line) { Makes = Thing.Line, Most = MostLines, Into = AreaFor },
        new("_Segment…", "Add segment…", Thing.Line, Segment) { Makes = Thing.Segment, Into = (m, to) => Workbench.LineFor(to, m), Lacks = (m, _) => m.File.SchemaVersion < 21 ? "Projects of ETS 5 have no segments" : null },
        null,
        new("_Main group…", "Add main group…", Thing.GroupAddresses, MainGroup) { Makes = Thing.MainGroup, Most = MostGroups },
        new("M_iddle group…", "Add middle group…", Thing.MainGroup | Thing.GroupRange, MiddleGroup)
        {
            Makes = Thing.MiddleGroup, Most = MostGroups, Into = MainGroupFor,
            Lacks = (m, to) => m.Project.GroupAddressStyle == GroupAddressStyle.TwoLevel ? "The project has group addresses of two levels, without middle groups" : MainGroupFor(m, to) == null ? "Choose the main group first" : null,
        },
        new("_Group addresses…", "Add group addresses…", Thing.MiddleGroup | Thing.GroupRange, GroupAddresses) { Makes = Thing.GroupAddress, Most = MostAddresses, Into = GroupFor },
        null,
        new("_Part of a building…", "Add part of a building…", Thing.Buildings | Thing.BuildingPart, BuildingPart) { Makes = Thing.BuildingPart, Most = MostParts, Into = (_, to) => Workbench.Near<BuildingPart>(to) },
        new("_Function…", "Add function…", Thing.BuildingPart, Function) { Makes = Thing.Function, Into = (_, to) => Workbench.Near<BuildingPart>(to), Lacks = (_, to) => Workbench.Near<BuildingPart>(to) == null ? "Choose the room of the function first" : null },
        new("_Trade…", "Add trade…", Thing.Trades | Thing.Trade, Trade) { Makes = Thing.Trade, Most = MostParts, Into = (_, to) => Workbench.Near<Trade>(to) },
    ];

    private static Area? AreaFor(ProjectWorkspace m, object? target)
    {
        var areas = Workbench.InstallationOf(target, m).Areas.Of<Area>().OrderBy(a => a.Address).ToList();
        return Workbench.Near<Area>(target) ?? areas.Find(a => a.Address > 0) ?? areas.FirstOrDefault();
    }

    /// <summary>The range that middle groups are added to.</summary>
    private static GroupRange? MainGroupFor(ProjectWorkspace m, object? target)
    {
        var near = Workbench.Near<GroupRange>(target);
        return m.Project.GroupAddressStyle == GroupAddressStyle.ThreeLevel ? near?.ParentRange ?? near : near;
    }

    /// <summary>The range that group addresses are added to. A main group has no addresses of its own.</summary>
    private static GroupRange? GroupFor(ProjectWorkspace m, object? target) =>
        Workbench.Near<GroupRange>(target) is { Type: GroupRange.GroupRangeType.ThreeLevelMainGroup } main ? main.GroupRanges.Of<GroupRange>().FirstOrDefault() : Workbench.Near<GroupRange>(target);

    public static Form Area(ProjectWorkspace m, object? target)
    {
        var (name, count, i) = (Form.Text("Name"), Form.Number("Count", 1), Workbench.InstallationOf(target, m));
        return new("Add areas", "Add", [name, count], () => [.. i.Areas.Add(name.Value, (ushort)Form.Read(count, 1, MostLines))]);
    }

    public static Form Line(ProjectWorkspace m, object? target)
    {
        var areas = Workbench.InstallationOf(target, m).Areas.Of<Area>().OrderBy(a => a.Address).ToList();
        if (AreaFor(m, target) is not { } into) return Area(m, target);
        var area = Form.Choice("In area", [.. areas.Select(a => new Choice(a.Id, a.ToString()))], into.Id);
        var (name, medium, count) = (Form.Text("Name"), Form.Choice("Medium", Workbench.Media(m)), Form.Number("Count", 1));
        return new("Add lines", "Add", [area, name, medium, count], () => [.. ((Area)m.Find(area.Value)!).Lines.Add(name.Value, (ushort)Form.Read(count, 1, MostLines), (MediumType)m.Find(medium.Value)!)]);
    }

    public static Form? Segment(ProjectWorkspace m, object? target)
    {
        if (m.File.SchemaVersion < 21) throw new ValueException("Projects of ETS 5 have no segments.");
        var line = Workbench.LineFor(target, m);
        var (name, medium) = (Form.Text("Name"), Form.Choice("Medium", Workbench.Media(m)));
        return new(Where("Add a segment to", line), "Add", [name, medium], () => [.. line.Segments.Add([name.Value], 1, 0, (MediumType)m.Find(medium.Value)!)]);
    }

    private static (Func<GroupRangeCollection, IReadOnlyList<DomObject>> Add, FormLine[] Lines) Ranges(ProjectWorkspace m)
    {
        var (name, count, start) = (Form.Text("Name"), Form.Number("Count", 1), Form.Text("First number", "", "Empty for the next that is free"));
        var isFree = m.Project.GroupAddressStyle == GroupAddressStyle.Free;
        var width = Form.Number("Addresses in each", 500);
        return (to =>
        {
            var first = start.Value.Trim().Length == 0 ? (int?)null : Form.Read(start, 0, 65535);
            return [.. to.Add(name.Value, (ushort)Form.Read(count, 1, MostGroups), first == null ? AddressAllocations.FirstFree : AddressAllocations.StartWith, (ushort)(first ?? 0), (ushort)(isFree ? Form.Read(width, 1, 65535) : 500))];
        }, isFree ? [name, count, start, width] : [name, count, start]);
    }

    public static Form MainGroup(ProjectWorkspace m, object? target)
    {
        var (add, lines) = Ranges(m);
        return new(m.Project.GroupAddressStyle == GroupAddressStyle.Free ? "Add group ranges" : "Add main groups", "Add", lines, () => add(Workbench.InstallationOf(target, m).GroupRanges));
    }

    public static Form MiddleGroup(ProjectWorkspace m, object? target)
    {
        if (m.Project.GroupAddressStyle == GroupAddressStyle.TwoLevel) throw new ValueException("The project has group addresses of two levels, without middle groups.");
        var above = MainGroupFor(m, target) ?? throw new ValueException("Select the main group first.");
        var (add, lines) = Ranges(m);
        return new(Where("Add middle groups to", above), "Add", lines, () => add(above.GroupRanges));
    }

    public static Form GroupAddresses(ProjectWorkspace m, object? target)
    {
        var i = Workbench.InstallationOf(target, m);
        var range = GroupFor(m, target);
        var types = Form.Choice("Type", Workbench.Types(m), Workbench.Near<GroupAddress>(target)?.DatapointTypeObject?.Id ?? "");
        var (name, count) = (Form.Text("Name"), Form.Number("Count", 1));
        var first = Form.Text("First address", Workbench.NextFree(i, Workbench.Near<GroupAddress>(target), range));
        return new("Add group addresses", "Add", [first, name, types, count], () => m.Edit("Add group addresses", () =>
        {
            var (number, made) = ((int)Workbench.ReadGroupAddress(first.Value), new List<DomObject>());
            for (var n = Form.Read(count, 1, MostAddresses); n > 0; n--, number++)
            {
                while (i.GroupAddressesByNumber().ContainsKey((ushort)number)) number++;
                if (number > 65535) throw new ValueException("There are no more group addresses.");
                var g = Workbench.RangeOf(i, number).GroupAddresses.Add(name.Value, 1, AddressAllocations.StartWith, (ushort)number).First();
                if (types.Value.Length > 0) g.DatapointTypeObject = m.Find(types.Value)!;
                made.Add(g);
            }
            return (IReadOnlyList<DomObject>)made;
        }));
    }

    public static Form BuildingPart(ProjectWorkspace m, object? target)
    {
        var i = Workbench.InstallationOf(target, m);
        var into = Workbench.Near<BuildingPart>(target);
        // What mostly comes below.
        var kind = into?.Type switch { null => BuildingPartType.Building, BuildingPartType.Building or BuildingPartType.BuildingPart => BuildingPartType.Floor, BuildingPartType.Room or BuildingPartType.Corridor => BuildingPartType.DistributionBoard, _ => BuildingPartType.Room };
        var place = Form.Choice("In", [new("", "(nothing)"), .. Workbench.Rooms(m.Project).Skip(1)], into?.Id ?? "");
        var type = Form.Choice("Kind", [.. Workbench.Kinds.Select(k => new Choice($"{k.Type}", k.Text))], $"{kind}");
        var (name, count) = (Form.Text("Name"), Form.Number("Count", 1));
        return new("Add to the building", "Add", [place, type, name, count], () => [.. ((m.Find(place.Value) as BuildingPart)?.BuildingParts ?? i.Buildings).Add(name.Value, (ushort)Form.Read(count, 1, MostParts), Enum.Parse<BuildingPartType>(type.Value))]);
    }

    public static Form Function(ProjectWorkspace m, object? target)
    {
        var into = Workbench.Near<BuildingPart>(target) ?? throw new ValueException("Select the room of the function first.");
        var (type, name) = (Form.Choice("Kind", Workbench.FunctionTypes(m)), Form.Text("Name"));
        return new(Where("Add a function to", into.Name), "Add", [type, name], () => m.Edit("Add function", () =>
        {
            var f = into.BuildingFunctions.Add([name.Value.Length > 0 ? name.Value : type.Chosen!.Text]).First();
            f.Set("Type", type.Value);
            return (IReadOnlyList<DomObject>)[f];
        }));
    }

    public static Form Trade(ProjectWorkspace m, object? target)
    {
        var i = Workbench.InstallationOf(target, m);
        var (into, name, count) = (Workbench.Near<Trade>(target), Form.Text("Name"), Form.Number("Count", 1));
        return new(into == null ? "Add trades" : Where("Add trades to", into.Name), "Add", [name, count], () => [.. (into?.Trades ?? i.Trades).Add(name.Value, (ushort)Form.Read(count, 1, MostParts))]);
    }

    // ------------------------------------------------------------ pasting onto devices

    /// <param name="tell">Told what there is to say about it.</param>
    public static Form PasteOnto(Device from, IReadOnlyList<Device> to, Action<string> tell)
    {
        var isSame = to.All(d => Host.PasteOnto.IsSame(from, d));
        var parameters = Form.Check("Parameters", isSame);
        var texts = Form.Check("Texts and flags of the group objects", isSame);
        var links = Form.Choice("Links to group addresses", [new($"{LinkRule.Replace}", "Those of the copied device instead"), new($"{LinkRule.Add}", "Those of the copied device too"), new($"{LinkRule.None}", "Stay as they are")]);
        List<FormLine> lines = isSame ? [parameters, texts, links] : [texts, links, Form.Note("Another application program: the group objects are found by number and size.")];
        return new($"Paste {from.IndividualAddressString} onto {(to is [var one] ? one.IndividualAddressString : $"{to.Count} devices")}", "Paste", lines, () =>
        {
            var (made, left) = new PasteOnto { From = from, To = to, Parameters = isSame && parameters.Value == "true", Texts = texts.Value == "true", Links = Enum.Parse<LinkRule>(links.Value) }.Make();
            tell($"{made} links made{(left > 0 ? $", {left} left out: there is no group object for them" : "")}");
            return to;
        });
    }

    /// <summary>What has become of devices that got another version of their program.</summary>
    public static Form Updated(IReadOnlyList<ProgramReport> all)
    {
        var lines = new List<FormLine>();
        foreach (var r in all)
        {
            lines.Add(Form.Note($"{r.Device.IndividualAddressString} {ProjectTree.NameOf(r.Device)}: {r.Parameters} parameters and {r.Links} links taken over{(r.Lost.Count == 0 ? ", nothing lost" : $", {r.Lost.Count} to look at:")}"));
            lines.AddRange(r.Lost.Select(l => Form.Note($"• {l}")));
            if (r.Added.Count > 0) lines.Add(Form.Note($"New parameters with their default: {string.Join("; ", r.Added.Take(20))}{(r.Added.Count > 20 ? $"; and {r.Added.Count - 20} more" : "")}"));
        }
        lines.Add(Form.Note("The devices must be downloaded completely. Cancel puts everything back as it was."));
        return new("The program was updated", "Keep", lines, () => []);
    }

    // ------------------------------------------------------------ device templates

    /// <summary>Asks how devices are to be called in the library.</summary>
    public static Form Template(IReadOnlyList<Device> devices, TemplateLibrary library)
    {
        var name = Form.Text("Name", TemplateLibrary.NameFor(devices[0]));
        var note = Form.Text("Note", "");
        List<FormLine> lines = devices.Count == 1 ? [name] : [Form.Note($"{devices.Count} devices are kept under their own names: {string.Join(", ", devices.Take(6).Select(TemplateLibrary.NameFor))}{(devices.Count > 6 ? ", …" : "")}")];
        lines.AddRange([note, Form.Note("The product, the parameters and the settings of the group objects are kept, for any project. Addresses, links and keys are not.")]);
        return new("Add to Device Templates", "Add", lines, () =>
        {
            foreach (var d in devices) library.Add(d, devices.Count == 1 ? name.Value : TemplateLibrary.NameFor(d), note.Value.Trim());
            return [];
        });
    }

    public static Form Rename(DeviceTemplate template, TemplateLibrary library)
    {
        var (name, note) = (Form.Text("Name", template.Name), Form.Text("Note", template.Note));
        return new("Device Template", "Change", [name, note], () => { library.Rename(template, name.Value, note.Value.Trim()); return []; });
    }

    // ------------------------------------------------------------ a new project

    public static Form NewProject(byte[] master, Action<KnxProject> open)
    {
        var name = Form.Text("Name", "New project");
        var backbone = Form.Choice("Backbone", [new("MT-5", "IP"), new("MT-0", "TP: twisted pair")]);
        var line = Form.Choice("Line 1.1", [new("MT-0", "TP: twisted pair"), new("MT-5", "IP"), new("MT-2", "RF: radio"), new("", "Do not make it")]);
        var style = Form.Choice("Group addresses", [new("ThreeLevel", "Three levels: 1/2/3"), new("TwoLevel", "Two levels: 1/515"), new("Free", "Free: 2563")]);
        return new("New project", "Create", [name, backbone, line, style], () =>
        {
            if (name.Value.Trim().Length == 0) throw new ValueException("The project needs a name.");
            open(KnxProject.Create(name.Value.Trim(), master, style.Value, backbone.Value, line.Value.Length == 0 ? null : line.Value));
            return [];
        });
    }
}
