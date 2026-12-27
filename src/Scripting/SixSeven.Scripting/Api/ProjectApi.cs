using System.Globalization;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

[Doc("Current project. device(), address() and similar functions stop the script with an error message if the object does not exist; find… returns the first match or null instead, ensure… creates it.")]
internal sealed class ProjectApi(Scope scope, Project dom) : ApiObject<Project>(scope, dom)
{
    private Installation Here => Scope.Installation;
    public override string ToString() => Dom.Name;

    [Doc("Name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("Comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("Project number.")]
    public string Number { get => Dom.ProjectNumber; set => Change("number", Dom.ProjectNumber, value ?? "", () => Dom.ProjectNumber = value ?? ""); }
    [Doc("Contract number.")]
    public string Contract { get => Dom.ContractNumber; set => Change("contract", Dom.ContractNumber, value ?? "", () => Dom.ContractNumber = value ?? ""); }
    [Doc("Completion status.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("Building type.")]
    public ProjectType Type { get => Dom.ProjectType; set => Change("type", Dom.ProjectType, value, () => Dom.ProjectType = value); }
    [Doc("Start date of the project, or null.")]
    public DateTime StartDate { get => Dom.ProjectStart; set => Change("start date", Dom.ProjectStart, value, () => Dom.ProjectStart = value); }
    [Doc("End date of the project, or null.")]
    public DateTime EndDate { get => Dom.ProjectEnd; set => Change("end date", Dom.ProjectEnd, value, () => Dom.ProjectEnd = value); }
    [Doc("Group address style: 2/515 (two levels), 2/2/3 (three levels) or 4611 (free).")]
    public GroupAddressStyle GroupAddressStyle => Dom.GroupAddressStyle;
    [Doc("Time of the last change.")]
    public DateTime LastModified => Dom.LastModified;

    [Doc("Names of the installations. Most projects have only one.")]
    public string[] Installations => [.. Dom.Installations.Of<Installation>().Select(i => i.ToString()!)];
    [Doc("Name of the current installation, to which all functions apply. Set another name to switch.")]
    public string Installation
    {
        get => Here.ToString()!;
        set => Scope.Installation = Dom.Installations.Of<Installation>().FirstOrDefault(i => i.ToString() == value) ?? throw new ScriptMistake($"Installation \"{value}\" does not exist. Available: {Near.Some(Installations)}.");
    }

    [Doc("Multicast address of the IP backbone, for example \"224.0.23.12\".")]
    public string MulticastAddress
    {
        get => Here.RoutingMulticastAddress.ToString();
        set => Change("multicast address", MulticastAddress, value, () => Here.RoutingMulticastAddress = LineApi.Multicast(value).MulticastAddress);
    }

    // ------------------------------------------------------------ topology

    [Doc("All areas.")]
    public AreaApi[] Areas => Scope.All<AreaApi>(Here.Areas);
    [Doc("All lines.")]
    public LineApi[] Lines => Scope.All<LineApi>(Here.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>()));
    [Doc("All devices, including those without a line.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Here.AllDevices);
    [Doc("Devices without a line.")]
    public DeviceApi[] UnassignedDevices => Scope.All<DeviceApi>(Here.UnassignedDevices);
    [Doc("Products in the project, from which devices can be added.")]
    public ProductApi[] Products => Scope.All<ProductApi>(Scope.ProductsOf(Dom).Union(Scope.Brought));

    [Doc("Area with this number or name.")]
    public AreaApi Area([Accepts("string | number")] string address) => FindArea(address) ?? throw new ScriptMistake($"Area \"{address}\" does not exist. Available: {Near.Some(Areas.Select(a => a.ToString()))}.");
    [Doc("Area with this number or name, or null if it does not exist.")]
    public AreaApi? FindArea([Accepts("string | number")] string address) => Areas.FirstOrDefault(a => a.Address == address) ?? Areas.FirstOrDefault(a => a.Name.Length > 0 && a.Name.Equals(address, StringComparison.OrdinalIgnoreCase));
    [Doc("Line with this address, for example \"1.1\", or with this name.")]
    public LineApi Line(string address) => FindLine(address) ?? throw new ScriptMistake($"Line \"{address}\" does not exist. Available: {Near.Some(Lines.Select(l => l.ToString()), 12)}.");
    [Doc("Line with this address or name, or null if it does not exist.")]
    public LineApi? FindLine(string address) => Lines.FirstOrDefault(l => l.Address == address) ?? Lines.FirstOrDefault(l => l.Name.Length > 0 && l.Name.Equals(address, StringComparison.OrdinalIgnoreCase));
    [Doc("Device with this address, for example \"1.1.5\", or with this name if it is unique.")]
    public DeviceApi Device(string address)
    {
        if (Scope.Devices.TryGetValue(address, out var d)) return Scope.Of<DeviceApi>(d);
        if (Parts(address) is [var a, var l, _])
            throw new ScriptMistake(FindLine($"{a}.{l}") is { } line ? $"Device {address} does not exist. Devices on line {line}: {Near.Some(line.Devices.Select(o => o.ToString()), 12)}." : $"Device {address} and line {a}.{l} do not exist.");
        return Scope.Only([.. Devices.Where(o => o.Name.Equals(address, StringComparison.OrdinalIgnoreCase) || o.Id == address)], "device", address, () => Devices.Select(o => o.Name));
    }
    [Doc("Device with this address, or the first one with this name; null if there is none.")]
    public DeviceApi? FindDevice(string address) => Scope.Devices.TryGetValue(address, out var d) ? Scope.Of<DeviceApi>(d) : Devices.FirstOrDefault(o => address.Length > 0 && (o.Name.Equals(address, StringComparison.OrdinalIgnoreCase) || o.Id == address));

    [Doc("Adds an area. With null, the first free number is used.")]
    public AreaApi AddArea(int? number, string name)
    {
        Named(name);
        if (number is { } n) LineApi.CheckNumber("area", n, Here.Areas.Of<Area>().Select(a => (int)a.Address));
        var made = Here.Areas.Add(name, 1, number == null ? AddressAllocations.FirstFree : AddressAllocations.StartWith, (ushort)(number ?? 0)).First();
        if (name.Length > 0 && made.Name != name) made.Name = name;
        var api = Scope.Of<AreaApi>(made);
        Scope.Note(ChangeKind.Add, api.Label);
        return api;
    }
    [Doc("Line with this address. The line and its area are created if they do not exist.")]
    public LineApi EnsureLine(string address, string name = "", string? medium = null)
    {
        if (Lines.FirstOrDefault(l => l.Address == address) is { } known) return known;
        if (Parts(address) is not [var a, var l]) throw new ScriptMistake($"\"{address}\" is not a valid line address, for example \"1.1\".");
        return (Areas.FirstOrDefault(o => o.Number == a) ?? AddArea(a, "")).AddLine(l, name, medium);
    }

    internal static int[] Parts(string address)
    {
        var parts = address.Split('.', '/');
        return parts.All(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)) ? [.. parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture))] : [];
    }

    [Doc("Product of the project with this order number or catalog name.")]
    public ProductApi Product(string name) => Products.Where(p => p.OrderNumber == name || p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || p.Id == name).ToArray() switch
    {
        [var one] => one,
        // The same product may be there with several versions of its program.
        [var first, ..] all when all.All(p => p.OrderNumber == first.OrderNumber) => all.OrderByDescending(p => p.ProgramVersion, StringComparer.Ordinal).First(),
        var all => Scope.Only(all, "product", name, () => Products.SelectMany(p => new[] { p.Name, p.OrderNumber }), " Only products of the project are searched. Use addProduct() to add one from the catalog."),
    };
    [Doc("Adds a product from the catalog to the project, by order number or catalog ID. Nothing is changed if the project already contains it.")]
    public ProductApi AddProduct(string name)
    {
        name = name.Trim();
        if (Inside.Product(Dom, name) is { } known) return Scope.Of<ProductApi>(known);
        var library = Dom.Root.Host?.Library ?? [];
        var fits = library.Where(e => e.Id == name).ToList();
        if (fits.Count == 0) fits = [.. library.Where(e => e.OrderNumber.Equals(name, StringComparison.OrdinalIgnoreCase)).DistinctBy(e => e.Id)];
        var entry = fits switch
        {
            [var one] => one,
            [] => throw new ScriptMistake($"Product \"{name}\" is missing in the catalog."),
            _ => throw new ScriptMistake($"{fits.Count} products have the order number {name}. Specify the id: {string.Join(", ", fits.Take(8).Select(e => $"{e.Id} ({e.Name}, program {e.Program})"))}."),
        };
        if (Inside.Product(Dom, entry.Id) is { } there) return Scope.Of<ProductApi>(there);
        if (!File.Exists(entry.File)) throw new ScriptMistake($"The file {Path.GetFileName(entry.File)} of {entry.Name} no longer exists.");
        Inside.Import(Dom, entry);
        var made = Inside.Product(Dom, entry.Id) ?? throw new ScriptMistake($"{entry.Name} could not be added to the project.");
        Scope.Brought.Add(made);
        Scope.Note(ChangeKind.Add, $"Product {entry.Name}", $"{entry.Manufacturer} {entry.OrderNumber}");
        return Scope.Of<ProductApi>(made);
    }

    // ------------------------------------------------------------ group addresses

    [Doc("Main groups.")]
    public GroupApi[] Groups => Scope.All<GroupApi>(Here.GroupRanges);
    [Doc("All main and middle groups.")]
    public GroupApi[] AllGroups => Scope.All<GroupApi>(Here.AllGroupRanges);
    [Doc("All group addresses.")]
    public GroupAddressApi[] Addresses => Scope.All<GroupAddressApi>(Here.AllGroupAddresses);

    [Doc("Group with this address, for example \"2\" or \"2/1\", or with this path, for example \"Light/Switching\".")]
    public GroupApi Group(string address) => FindGroup(address) ?? throw new ScriptMistake($"Group \"{address}\" does not exist.{Near.Suggest(address, AllGroups.SelectMany(g => new[] { g.Path, g.Name }))} Available: {Near.Some(Groups.Select(g => g.ToString()), 12)}.");
    [Doc("Group with this address or path, or null if it does not exist.")]
    public GroupApi? FindGroup(string address) => AllGroups.FirstOrDefault(g => g.Address == address) ?? AllGroups.FirstOrDefault(g => g.Path.Equals(address, StringComparison.OrdinalIgnoreCase)) ?? AllGroups.FirstOrDefault(g => g.Id == address);
    [Doc("Adds a main group. With null, the first free number is used.")]
    public GroupApi AddGroup(int? number, string name) => GroupApi.Make(Scope, Here.GroupRanges, null, number, name);
    [Doc("Group with this address, \"2\" or \"2/1\". The group and its main group are created if they do not exist. An existing group keeps its name.")]
    public GroupApi EnsureGroup(string address, string name = "")
    {
        if (AllGroups.FirstOrDefault(g => g.Address == address) is { } known) return known;
        if (Dom.GroupAddressStyle == GroupAddressStyle.Free) throw new ScriptMistake("Groups have no addresses in a project with the group address style Free. Use addGroup().");
        return Parts(address) switch
        {
            [var main] => AddGroup(main, name),
            [var main, var middle] when Dom.GroupAddressStyle == GroupAddressStyle.ThreeLevel => EnsureGroup($"{main}").AddGroup(middle, name),
            _ => throw new ScriptMistake($"\"{address}\" is not a valid group{(Dom.GroupAddressStyle == GroupAddressStyle.TwoLevel ? ": the project has main groups only" : ", for example \"2\" or \"2/1\"")}."),
        };
    }

    /// <summary>The group that an address belongs to, made when it is not there.</summary>
    internal GroupApi GroupFor(ushort address) => Dom.GroupAddressStyle switch
    {
        GroupAddressStyle.ThreeLevel => EnsureGroup($"{address >> 11}/{address >> 8 & 7}"),
        GroupAddressStyle.TwoLevel => EnsureGroup($"{address >> 11}"),
        _ => AllGroups.Where(g => g.Start <= address && g.End >= address).OrderBy(g => g.End - g.Start).FirstOrDefault() ?? throw new ScriptMistake($"No group contains the address {address}."),
    };

    [Doc("Group address with this address, for example \"2/1/5\", or with this name if it is unique.")]
    public GroupAddressApi Address(string address)
    {
        if (Scope.AddressOf(address) is { } n)
            return Scope.Addresses.TryGetValue(n, out var g) ? Scope.Of<GroupAddressApi>(g) : throw new ScriptMistake($"Group address {address} does not exist. Use project.ensureAddress(\"{address}\", name, dpt) to create it.");
        return Scope.Only([.. Addresses.Where(g => g.Name.Equals(address, StringComparison.OrdinalIgnoreCase) || g.Id == address)], "group address", address, () => Addresses.Select(g => g.Name));
    }
    [Doc("Group address with this address, or the first one with this name; null if there is none.")]
    public GroupAddressApi? FindAddress(string address) => Scope.AddressOf(address) is { } n ? Scope.Addresses.TryGetValue(n, out var g) ? Scope.Of<GroupAddressApi>(g) : null
        : Addresses.FirstOrDefault(o => address.Length > 0 && (o.Name.Equals(address, StringComparison.OrdinalIgnoreCase) || o.Id == address));
    [Doc("Adds a group address. Its groups are created if they do not exist. Stops the script if the address already exists.")]
    public GroupAddressApi AddAddress(string address, string name, string? dpt = null)
    {
        var n = Scope.AddressOf(address) ?? throw new ScriptMistake($"\"{address}\" is not a valid group address.");
        if (Scope.Addresses.TryGetValue(n, out var taken)) throw new ScriptMistake($"Group address {Scope.Text(n)} already exists: \"{taken.Name}\". Use project.ensureAddress() to get the existing one.");
        var group = GroupFor(n);
        return group.Add(Dom.GroupAddressStyle == GroupAddressStyle.Free ? n : n - group.Start / 256 * 256, name, dpt);
    }
    [Doc("Group address. It is created with this name and datapoint type if it does not exist. An existing address is not changed.")]
    public GroupAddressApi EnsureAddress(string address, string name = "", string? dpt = null) => FindAddress(Scope.AddressOf(address) is { } ? address : throw new ScriptMistake($"\"{address}\" is not a valid group address.")) ?? AddAddress(address, name, dpt);

    [Doc("All datapoint types, or those with this text in the number, name or description.")]
    public DatapointTypeApi[] DatapointTypes(string? text = null) => [.. Scope.All<DatapointTypeApi>(Scope.Master.DatapointTypes.Of<Knx.Ets.Sdk.MasterData.DatapointType>().SelectMany(t => t.DatapointSubtypes.Of<DomObject>().Prepend(t)))
        .Where(t => text == null || new[] { t.Dpt, t.Name, t.Text }.Any(s => s.Contains(text, StringComparison.OrdinalIgnoreCase)))];

    // ------------------------------------------------------------ buildings and trades

    [Doc("Types of room functions, for example \"switchable light\". Empty in projects of ETS 4 and early versions of ETS 5.")]
    public string[] FunctionTypes => [.. Scope.Master.AllFunctionTypes.Of<Knx.Ets.Sdk.MasterData.FunctionType>().Select(t => t.Text).Distinct()];

    [Doc("Spaces at the top level, usually buildings.")]
    public SpaceApi[] Spaces => Scope.All<SpaceApi>(Here.Buildings);
    [Doc("All spaces: buildings, floors, rooms, cabinets.")]
    public SpaceApi[] AllSpaces => [.. Spaces.SelectMany(s => s.AllSpaces.Prepend(s))];
    [Doc("Trades at the top level.")]
    public TradeApi[] Trades => Scope.All<TradeApi>(Here.Trades);

    [Doc("Space with this path, for example \"House/Ground floor/Kitchen\", or with this name if it is unique.")]
    public SpaceApi Space(string path) => BySpacePath(path) ?? Scope.Only([.. AllSpaces.Where(s => s.Name.Equals(path, StringComparison.OrdinalIgnoreCase) || s.Id == path)], "space", path, () => AllSpaces.Select(s => s.Name));
    [Doc("Space with this path, or the first one with this name; null if there is none.")]
    public SpaceApi? FindSpace(string path) => BySpacePath(path) ?? AllSpaces.FirstOrDefault(s => s.Name.Equals(path, StringComparison.OrdinalIgnoreCase) || s.Id == path);
    private SpaceApi? BySpacePath(string path) => AllSpaces.FirstOrDefault(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
    [Doc("Adds a space at the top level.")]
    public SpaceApi AddSpace(SpaceType type, string name) => SpaceApi.Make(Scope, Here.Buildings, type, name);
    [Doc("Space with this path. Missing spaces are created: a building at the top level, floors below it, and the last one with the given type (default: room).")]
    public SpaceApi EnsureSpace(string path, SpaceType? type = null)
    {
        SpaceApi? at = null;
        var names = path.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0) throw new ScriptMistake("A name is required.");
        for (var i = 0; i < names.Length; i++)
        {
            var known = (at?.Spaces ?? Spaces).FirstOrDefault(s => s.Name.Equals(names[i], StringComparison.OrdinalIgnoreCase));
            var kind = i == names.Length - 1 ? type ?? (i == 0 ? SpaceType.Building : SpaceType.Room) : i == 0 ? SpaceType.Building : SpaceType.Floor;
            at = known ?? (at == null ? AddSpace(kind, names[i]) : at.AddSpace(kind, names[i]));
        }
        return at!;
    }
    private IEnumerable<TradeApi> AllTrades(TradeApi[] from) => from.SelectMany(t => AllTrades(t.Trades).Prepend(t));
    [Doc("Trade with this path or name.")]
    public TradeApi Trade(string path) => FindTrade(path) ?? throw new ScriptMistake($"Trade \"{path}\" does not exist. Available: {Near.Some(AllTrades(Trades).Select(t => t.Path))}.");
    [Doc("Trade with this path or name, or null if it does not exist.")]
    public TradeApi? FindTrade(string path) => AllTrades(Trades).FirstOrDefault(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) ?? AllTrades(Trades).FirstOrDefault(t => t.Name.Equals(path, StringComparison.OrdinalIgnoreCase));
    [Doc("Adds a trade at the top level.")]
    public TradeApi AddTrade(string name) => TradeApi.Make(Scope, Here.Trades, name);

    // ------------------------------------------------------------ the rest

    [Doc("To-do items of the project.")]
    public TodoApi[] Todos => Scope.All<TodoApi>(Dom.ToDoItems);
    [Doc("Adds a to-do item, for example for a decision by the user.")]
    public TodoApi AddTodo(string text)
    {
        var api = Scope.Of<TodoApi>(Dom.ToDoItems.Add(text, "", ToDoItemStatus.Open));
        Scope.Note(ChangeKind.Add, api.Label);
        return api;
    }
    [Doc("Entries of the project history.", Type = "{ date: string; text: string; detail: string; user: string }[]")]
    public Dictionary<string, object?>[] History => [.. Dom.ProjectHistories.Of<ProjectHistory>().Select(h => new Dictionary<string, object?> { ["date"] = h.Date, ["text"] = h.Text, ["detail"] = h.Detail, ["user"] = h.User })];
    [Doc("Adds an entry to the project history.")]
    public void AddHistory(string text, string detail = "")
    {
        var made = Dom.ProjectHistories.Add(text);
        if (detail.Length > 0) made.Detail = detail;
        Scope.Note(ChangeKind.Add, $"History {text}");
    }

    [Doc("Tags of the project.")]
    public string[] Tags => [.. Dom.Tags.Of<Tag>().Select(t => t.Label)];
    [Doc("Adds a tag if it does not exist. color is an RGB value, for example \"#FF8800\".")]
    public void AddTag(string text, string color = "#808080")
    {
        if (Tags.Contains(text)) return;
        if (color is not ['#', _, _, _, _, _, _] || !int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) throw new ScriptMistake($"\"{color}\" is not a valid color, for example \"#FF8800\".");
        Dom.Tags.Add(text, System.Drawing.Color.FromArgb(rgb >> 16, rgb >> 8 & 255, rgb & 255));
        Scope.Note(ChangeKind.Add, $"Tag {text}");
    }
    [Doc("Removes a tag.")]
    public void RemoveTag(string text)
    {
        if (Dom.Tags.Of<Tag>().FirstOrDefault(t => t.Label == text) is not { } tag) return;
        Dom.Tags.Delete(tag);
        Scope.Note(ChangeKind.Remove, $"Tag {text}");
    }
    [Doc("Files stored in the project.", Type = "{ name: string; comment: string; size: number }[]")]
    public Dictionary<string, object?>[] Files => [.. Dom.UserFiles.Of<UserFile>().Select(f => new Dictionary<string, object?> { ["name"] = f.Filename, ["comment"] = f.Comment, ["size"] = f.DataLength })];

    [Doc("Device, group address, group, space, line or area with this identifier, or null if it does not exist.", Type = "any")]
    public object? Find(string id) => Devices.FirstOrDefault(d => d.Id == id) ?? Addresses.FirstOrDefault(g => g.Id == id) ?? AllGroups.FirstOrDefault(g => g.Id == id) ?? (object?)AllSpaces.FirstOrDefault(s => s.Id == id)
        ?? Lines.FirstOrDefault(l => l.Id == id) ?? (object?)Areas.FirstOrDefault(a => a.Id == id);

    [Doc("Devices, group addresses, groups, lines and spaces with this text in the address, name, description, product or order number.", Type = "(Device | GroupAddress | Group | Line | Space)[]")]
    public ApiObject[] Search(string text)
    {
        bool Has(params string?[] all) => all.Any(s => s != null && s.Contains(text, StringComparison.OrdinalIgnoreCase));
        return [.. Devices.Where(d => Has(d.Address, d.Name, d.Description, d.Product, d.OrderNumber)), .. Addresses.Where(g => Has(g.Address, g.Name, g.Description)), .. AllGroups.Where(g => Has(g.Name, g.Description)),
            .. Lines.Where(l => Has(l.Name, l.Description)), .. AllSpaces.Where(s => Has(s.Name, s.Description))];
    }
}
