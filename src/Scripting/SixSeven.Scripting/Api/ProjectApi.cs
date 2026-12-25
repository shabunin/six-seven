using System.Globalization;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

[Doc("The project that is open. A function named after a thing gives that thing or stops the script with a helpful message; find… gives null instead; ensure… makes it when it is not there.")]
internal sealed class ProjectApi(Scope scope, Project dom) : ApiObject<Project>(scope, dom)
{
    private Installation Here => Scope.Installation;
    public override string ToString() => Dom.Name;

    [Doc("The name.")]
    public string Name { get => Dom.Name; set => Change("name", Dom.Name, Named(value), () => Dom.Name = value); }
    [Doc("The comment.")]
    public string Comment { get => Dom.Comment; set => Change("comment", Dom.Comment, value ?? "", () => Dom.Comment = value ?? ""); }
    [Doc("The project number.")]
    public string Number { get => Dom.ProjectNumber; set => Change("number", Dom.ProjectNumber, value ?? "", () => Dom.ProjectNumber = value ?? ""); }
    [Doc("The contract number.")]
    public string Contract { get => Dom.ContractNumber; set => Change("contract", Dom.ContractNumber, value ?? "", () => Dom.ContractNumber = value ?? ""); }
    [Doc("How far the work on it is.")]
    public CompletionStatus Status { get => Dom.CompletionStatus; set => Change("status", Dom.CompletionStatus, value, () => Dom.CompletionStatus = value); }
    [Doc("What kind of building it is for.")]
    public ProjectType Type { get => Dom.ProjectType; set => Change("type", Dom.ProjectType, value, () => Dom.ProjectType = value); }
    [Doc("When the work on it began, or null.")]
    public DateTime StartDate { get => Dom.ProjectStart; set => Change("start date", Dom.ProjectStart, value, () => Dom.ProjectStart = value); }
    [Doc("When the work on it ends, or null.")]
    public DateTime EndDate { get => Dom.ProjectEnd; set => Change("end date", Dom.ProjectEnd, value, () => Dom.ProjectEnd = value); }
    [Doc("How group addresses are written: 2/515, 2/2/3 or 4611.")]
    public GroupAddressStyle GroupAddressStyle => Dom.GroupAddressStyle;
    [Doc("When it was changed last.")]
    public DateTime LastModified => Dom.LastModified;

    [Doc("The names of its installations. Most projects have only one.")]
    public string[] Installations => [.. Dom.Installations.Of<Installation>().Select(i => i.ToString()!)];
    [Doc("The installation that everything here is about. Set it to the name of another one.")]
    public string Installation
    {
        get => Here.ToString()!;
        set => Scope.Installation = Dom.Installations.Of<Installation>().FirstOrDefault(i => i.ToString() == value) ?? throw new ScriptMistake($"There is no installation \"{value}\", only {Near.Some(Installations)}.");
    }

    [Doc("The multicast address of its IP backbone: \"224.0.23.12\".")]
    public string MulticastAddress
    {
        get => Here.RoutingMulticastAddress.ToString();
        set => Change("multicast address", MulticastAddress, value, () => Here.RoutingMulticastAddress = LineApi.Multicast(value).MulticastAddress);
    }

    // ------------------------------------------------------------ topology

    [Doc("All areas.")]
    public AreaApi[] Areas => Scope.All<AreaApi>(Here.Areas);
    [Doc("All lines of all areas.")]
    public LineApi[] Lines => Scope.All<LineApi>(Here.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>()));
    [Doc("All devices, also those without a line.")]
    public DeviceApi[] Devices => Scope.All<DeviceApi>(Here.AllDevices);
    [Doc("The devices that are in no line.")]
    public DeviceApi[] UnassignedDevices => Scope.All<DeviceApi>(Here.UnassignedDevices);
    [Doc("The products that devices can be added of.")]
    public ProductApi[] Products => Scope.All<ProductApi>(Scope.ProductsOf(Dom).Union(Scope.Brought));

    [Doc("An area by its number or name.")]
    public AreaApi Area([Accepts("string | number")] string address) => FindArea(address) ?? throw new ScriptMistake($"There is no area \"{address}\". There are {Near.Some(Areas.Select(a => a.ToString()))}.");
    [Doc("The same, but null when there is none.")]
    public AreaApi? FindArea([Accepts("string | number")] string address) => Areas.FirstOrDefault(a => a.Address == address) ?? Areas.FirstOrDefault(a => a.Name.Length > 0 && a.Name.Equals(address, StringComparison.OrdinalIgnoreCase));
    [Doc("A line by its address \"1.1\" or its name.")]
    public LineApi Line(string address) => FindLine(address) ?? throw new ScriptMistake($"There is no line \"{address}\". There are {Near.Some(Lines.Select(l => l.ToString()), 12)}.");
    [Doc("The same, but null when there is none.")]
    public LineApi? FindLine(string address) => Lines.FirstOrDefault(l => l.Address == address) ?? Lines.FirstOrDefault(l => l.Name.Length > 0 && l.Name.Equals(address, StringComparison.OrdinalIgnoreCase));
    [Doc("A device by its address \"1.1.5\", or by its name when only one has it.")]
    public DeviceApi Device(string address)
    {
        if (Scope.Devices.TryGetValue(address, out var d)) return Scope.Of<DeviceApi>(d);
        if (Parts(address) is [var a, var l, _])
            throw new ScriptMistake(FindLine($"{a}.{l}") is { } line ? $"There is no device {address}. The line {line} has {Near.Some(line.Devices.Select(o => o.ToString()), 12)}." : $"There is no device {address}, and no line {a}.{l}.");
        return Scope.Only([.. Devices.Where(o => o.Name.Equals(address, StringComparison.OrdinalIgnoreCase) || o.Id == address)], "device", address, () => Devices.Select(o => o.Name));
    }
    [Doc("The same, but null when there is none.")]
    public DeviceApi? FindDevice(string address) => Scope.Devices.TryGetValue(address, out var d) ? Scope.Of<DeviceApi>(d) : Devices.FirstOrDefault(o => address.Length > 0 && (o.Name.Equals(address, StringComparison.OrdinalIgnoreCase) || o.Id == address));

    [Doc("Adds an area. null takes the first free number.")]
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
    [Doc("The line with this address. It is made, with its area, when it is not there.")]
    public LineApi EnsureLine(string address, string name = "", string? medium = null)
    {
        if (Lines.FirstOrDefault(l => l.Address == address) is { } known) return known;
        if (Parts(address) is not [var a, var l]) throw new ScriptMistake($"\"{address}\" is no address of a line. Write it as \"1.1\".");
        return (Areas.FirstOrDefault(o => o.Number == a) ?? AddArea(a, "")).AddLine(l, name, medium);
    }

    internal static int[] Parts(string address)
    {
        var parts = address.Split('.', '/');
        return parts.All(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)) ? [.. parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture))] : [];
    }

    [Doc("A product by its order number or its name in the catalog.")]
    public ProductApi Product(string name) => Products.Where(p => p.OrderNumber == name || p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || p.Id == name).ToArray() switch
    {
        [var one] => one,
        // The same product may be there with several versions of its program.
        [var first, ..] all when all.All(p => p.OrderNumber == first.OrderNumber) => all.OrderByDescending(p => p.ProgramVersion, StringComparer.Ordinal).First(),
        var all => Scope.Only(all, "product", name, () => Products.SelectMany(p => new[] { p.Name, p.OrderNumber }), " These are the products that the project has. addProduct brings another one in from the catalog of the program."),
    };
    [Doc("Brings a product from the catalog of the program into the project, by its order number or its id there. Nothing happens when the project has it already.")]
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
            [] => throw new ScriptMistake($"There is no product \"{name}\" in the catalog of the program."),
            _ => throw new ScriptMistake($"There are {fits.Count} products with the order number {name}. Name one of them by its id: {string.Join(", ", fits.Take(8).Select(e => $"{e.Id} ({e.Name}, program {e.Program})"))}."),
        };
        if (Inside.Product(Dom, entry.Id) is { } there) return Scope.Of<ProductApi>(there);
        if (!File.Exists(entry.File)) throw new ScriptMistake($"The file {Path.GetFileName(entry.File)} with {entry.Name} is not there any more.");
        Inside.Import(Dom, entry);
        var made = Inside.Product(Dom, entry.Id) ?? throw new ScriptMistake($"{entry.Name} could not be brought into the project.");
        Scope.Brought.Add(made);
        Scope.Note(ChangeKind.Add, $"Product {entry.Name}", $"{entry.Manufacturer} {entry.OrderNumber}");
        return Scope.Of<ProductApi>(made);
    }

    // ------------------------------------------------------------ group addresses

    [Doc("The main groups.")]
    public GroupApi[] Groups => Scope.All<GroupApi>(Here.GroupRanges);
    [Doc("All main and middle groups.")]
    public GroupApi[] AllGroups => Scope.All<GroupApi>(Here.AllGroupRanges);
    [Doc("All group addresses.")]
    public GroupAddressApi[] Addresses => Scope.All<GroupAddressApi>(Here.AllGroupAddresses);

    [Doc("A group by its address \"2\" or \"2/1\", or by its path \"Light/Switching\".")]
    public GroupApi Group(string address) => FindGroup(address) ?? throw new ScriptMistake($"There is no group \"{address}\".{Near.Suggest(address, AllGroups.SelectMany(g => new[] { g.Path, g.Name }))} There are {Near.Some(Groups.Select(g => g.ToString()), 12)}.");
    [Doc("The same, but null when there is none.")]
    public GroupApi? FindGroup(string address) => AllGroups.FirstOrDefault(g => g.Address == address) ?? AllGroups.FirstOrDefault(g => g.Path.Equals(address, StringComparison.OrdinalIgnoreCase)) ?? AllGroups.FirstOrDefault(g => g.Id == address);
    [Doc("Adds a main group. null takes the first free number.")]
    public GroupApi AddGroup(int? number, string name) => GroupApi.Make(Scope, Here.GroupRanges, null, number, name);
    [Doc("The group with this address, \"2\" or \"2/1\". It is made, with its main group, when it is not there. One that is there keeps its name.")]
    public GroupApi EnsureGroup(string address, string name = "")
    {
        if (AllGroups.FirstOrDefault(g => g.Address == address) is { } known) return known;
        if (Dom.GroupAddressStyle == GroupAddressStyle.Free) throw new ScriptMistake("Groups have no addresses in this project: its style is Free. Use addGroup().");
        return Parts(address) switch
        {
            [var main] => AddGroup(main, name),
            [var main, var middle] when Dom.GroupAddressStyle == GroupAddressStyle.ThreeLevel => EnsureGroup($"{main}").AddGroup(middle, name),
            _ => throw new ScriptMistake($"\"{address}\" is no address of a group{(Dom.GroupAddressStyle == GroupAddressStyle.TwoLevel ? ": this project has main groups only" : ". Write it as \"2\" or \"2/1\"")}."),
        };
    }

    /// <summary>The group that an address belongs to, made when it is not there.</summary>
    internal GroupApi GroupFor(ushort address) => Dom.GroupAddressStyle switch
    {
        GroupAddressStyle.ThreeLevel => EnsureGroup($"{address >> 11}/{address >> 8 & 7}"),
        GroupAddressStyle.TwoLevel => EnsureGroup($"{address >> 11}"),
        _ => AllGroups.Where(g => g.Start <= address && g.End >= address).OrderBy(g => g.End - g.Start).FirstOrDefault() ?? throw new ScriptMistake($"There is no group for the address {address}."),
    };

    [Doc("A group address: \"2/1/5\", or its name when only one has it.")]
    public GroupAddressApi Address(string address)
    {
        if (Scope.AddressOf(address) is { } n)
            return Scope.Addresses.TryGetValue(n, out var g) ? Scope.Of<GroupAddressApi>(g) : throw new ScriptMistake($"There is no group address {address}. Use project.ensureAddress(\"{address}\", name, dpt) to make it.");
        return Scope.Only([.. Addresses.Where(g => g.Name.Equals(address, StringComparison.OrdinalIgnoreCase) || g.Id == address)], "group address", address, () => Addresses.Select(g => g.Name));
    }
    [Doc("The same, but null when there is none.")]
    public GroupAddressApi? FindAddress(string address) => Scope.AddressOf(address) is { } n ? Scope.Addresses.TryGetValue(n, out var g) ? Scope.Of<GroupAddressApi>(g) : null
        : Addresses.FirstOrDefault(o => address.Length > 0 && (o.Name.Equals(address, StringComparison.OrdinalIgnoreCase) || o.Id == address));
    [Doc("Adds a group address, with its groups when they are not there. It stops the script when the address exists.")]
    public GroupAddressApi AddAddress(string address, string name, string? dpt = null)
    {
        var n = Scope.AddressOf(address) ?? throw new ScriptMistake($"\"{address}\" is no group address.");
        if (Scope.Addresses.TryGetValue(n, out var taken)) throw new ScriptMistake($"The group address {Scope.Text(n)} exists already: \"{taken.Name}\". Use project.ensureAddress() to take it as it is.");
        var group = GroupFor(n);
        return group.Add(Dom.GroupAddressStyle == GroupAddressStyle.Free ? n : n - group.Start / 256 * 256, name, dpt);
    }
    [Doc("The group address, made with this name and type when it is not there. One that is there stays as it is.")]
    public GroupAddressApi EnsureAddress(string address, string name = "", string? dpt = null) => FindAddress(Scope.AddressOf(address) is { } ? address : throw new ScriptMistake($"\"{address}\" is no group address.")) ?? AddAddress(address, name, dpt);

    [Doc("All datapoint types, or those with this text in the number, the name or the description.")]
    public DatapointTypeApi[] DatapointTypes(string? text = null) => [.. Scope.All<DatapointTypeApi>(Scope.Master.DatapointTypes.Of<Knx.Ets.Sdk.MasterData.DatapointType>().SelectMany(t => t.DatapointSubtypes.Of<DomObject>().Prepend(t)))
        .Where(t => text == null || new[] { t.Dpt, t.Name, t.Text }.Any(s => s.Contains(text, StringComparison.OrdinalIgnoreCase)))];

    // ------------------------------------------------------------ buildings and trades

    [Doc("The types that functions of rooms can have, as \"switchable light\". There are none in projects from ETS 4 and the first ETS 5.")]
    public string[] FunctionTypes => [.. Scope.Master.AllFunctionTypes.Of<Knx.Ets.Sdk.MasterData.FunctionType>().Select(t => t.Text).Distinct()];

    [Doc("The buildings, or what else is at the top.")]
    public SpaceApi[] Spaces => Scope.All<SpaceApi>(Here.Buildings);
    [Doc("All spaces: buildings, floors, rooms, cabinets.")]
    public SpaceApi[] AllSpaces => [.. Spaces.SelectMany(s => s.AllSpaces.Prepend(s))];
    [Doc("The trades at the top.")]
    public TradeApi[] Trades => Scope.All<TradeApi>(Here.Trades);

    [Doc("A space by its path \"House/Ground floor/Kitchen\", or by its name when only one has it.")]
    public SpaceApi Space(string path) => BySpacePath(path) ?? Scope.Only([.. AllSpaces.Where(s => s.Name.Equals(path, StringComparison.OrdinalIgnoreCase) || s.Id == path)], "space", path, () => AllSpaces.Select(s => s.Name));
    [Doc("The same, but null when there is none.")]
    public SpaceApi? FindSpace(string path) => BySpacePath(path) ?? AllSpaces.FirstOrDefault(s => s.Name.Equals(path, StringComparison.OrdinalIgnoreCase) || s.Id == path);
    private SpaceApi? BySpacePath(string path) => AllSpaces.FirstOrDefault(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
    [Doc("Adds a space at the top.")]
    public SpaceApi AddSpace(SpaceType type, string name) => SpaceApi.Make(Scope, Here.Buildings, type, name);
    [Doc("The space with this path. What is missing is made: a building at the top, floors in buildings, and the last one of the given type, or a room.")]
    public SpaceApi EnsureSpace(string path, SpaceType? type = null)
    {
        SpaceApi? at = null;
        var names = path.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0) throw new ScriptMistake("A space needs a name.");
        for (var i = 0; i < names.Length; i++)
        {
            var known = (at?.Spaces ?? Spaces).FirstOrDefault(s => s.Name.Equals(names[i], StringComparison.OrdinalIgnoreCase));
            var kind = i == names.Length - 1 ? type ?? (i == 0 ? SpaceType.Building : SpaceType.Room) : i == 0 ? SpaceType.Building : SpaceType.Floor;
            at = known ?? (at == null ? AddSpace(kind, names[i]) : at.AddSpace(kind, names[i]));
        }
        return at!;
    }
    private IEnumerable<TradeApi> AllTrades(TradeApi[] from) => from.SelectMany(t => AllTrades(t.Trades).Prepend(t));
    [Doc("A trade by its path or name.")]
    public TradeApi Trade(string path) => FindTrade(path) ?? throw new ScriptMistake($"There is no trade \"{path}\". There are {Near.Some(AllTrades(Trades).Select(t => t.Path))}.");
    [Doc("The same, but null when there is none.")]
    public TradeApi? FindTrade(string path) => AllTrades(Trades).FirstOrDefault(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) ?? AllTrades(Trades).FirstOrDefault(t => t.Name.Equals(path, StringComparison.OrdinalIgnoreCase));
    [Doc("Adds a trade at the top.")]
    public TradeApi AddTrade(string name) => TradeApi.Make(Scope, Here.Trades, name);

    // ------------------------------------------------------------ the rest

    [Doc("Notes about what is to be done.")]
    public TodoApi[] Todos => Scope.All<TodoApi>(Dom.ToDoItems);
    [Doc("Adds a note about something that is to be done. Good for what a script finds and a person has to decide.")]
    public TodoApi AddTodo(string text)
    {
        var api = Scope.Of<TodoApi>(Dom.ToDoItems.Add(text, "", ToDoItemStatus.Open));
        Scope.Note(ChangeKind.Add, api.Label);
        return api;
    }
    [Doc("What has been written into the history of the project.", Type = "{ date: string; text: string; detail: string; user: string }[]")]
    public Dictionary<string, object?>[] History => [.. Dom.ProjectHistories.Of<ProjectHistory>().Select(h => new Dictionary<string, object?> { ["date"] = h.Date, ["text"] = h.Text, ["detail"] = h.Detail, ["user"] = h.User })];
    [Doc("Adds an entry to the history of the project.")]
    public void AddHistory(string text, string detail = "")
    {
        var made = Dom.ProjectHistories.Add(text);
        if (detail.Length > 0) made.Detail = detail;
        Scope.Note(ChangeKind.Add, $"History {text}");
    }

    [Doc("Its tags, for finding it among others.")]
    public string[] Tags => [.. Dom.Tags.Of<Tag>().Select(t => t.Label)];
    [Doc("Gives it a tag, when it has none with this text. The color is written as \"#FF8800\".")]
    public void AddTag(string text, string color = "#808080")
    {
        if (Tags.Contains(text)) return;
        if (color is not ['#', _, _, _, _, _, _] || !int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) throw new ScriptMistake($"\"{color}\" is no color. Write it as \"#FF8800\".");
        Dom.Tags.Add(text, System.Drawing.Color.FromArgb(rgb >> 16, rgb >> 8 & 255, rgb & 255));
        Scope.Note(ChangeKind.Add, $"Tag {text}");
    }
    [Doc("Takes a tag away.")]
    public void RemoveTag(string text)
    {
        if (Dom.Tags.Of<Tag>().FirstOrDefault(t => t.Label == text) is not { } tag) return;
        Dom.Tags.Delete(tag);
        Scope.Note(ChangeKind.Remove, $"Tag {text}");
    }
    [Doc("The files that are kept in the project.", Type = "{ name: string; comment: string; size: number }[]")]
    public Dictionary<string, object?>[] Files => [.. Dom.UserFiles.Of<UserFile>().Select(f => new Dictionary<string, object?> { ["name"] = f.Filename, ["comment"] = f.Comment, ["size"] = f.DataLength })];

    [Doc("Any object of the project by its identifier, or null.", Type = "any")]
    public object? Find(string id) => Devices.FirstOrDefault(d => d.Id == id) ?? Addresses.FirstOrDefault(g => g.Id == id) ?? AllGroups.FirstOrDefault(g => g.Id == id) ?? (object?)AllSpaces.FirstOrDefault(s => s.Id == id)
        ?? Lines.FirstOrDefault(l => l.Id == id) ?? (object?)Areas.FirstOrDefault(a => a.Id == id);

    [Doc("Devices, group addresses, groups, lines and spaces with this text in the address, the name, the description or the product.", Type = "(Device | GroupAddress | Group | Line | Space)[]")]
    public ApiObject[] Search(string text)
    {
        bool Has(params string?[] all) => all.Any(s => s != null && s.Contains(text, StringComparison.OrdinalIgnoreCase));
        return [.. Devices.Where(d => Has(d.Address, d.Name, d.Description, d.Product, d.OrderNumber)), .. Addresses.Where(g => Has(g.Address, g.Name, g.Description)), .. AllGroups.Where(g => Has(g.Name, g.Description)),
            .. Lines.Where(l => Has(l.Name, l.Description)), .. AllSpaces.Where(s => Has(s.Name, s.Description))];
    }
}
