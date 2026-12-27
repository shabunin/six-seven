using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A part of an installation, such as its topology.</summary>
public sealed record Place(Installation Installation, Part Part);

/// <summary>
/// What the user does with a project, without any window: addresses as he writes them, links, adding, deleting,
/// copying. All goes through the SDK, so each of it is one step of the history. What cannot be done is told with a
/// ValueException.
/// </summary>
internal static class Workbench
{
    public static string Style(GroupAddressStyle s, int address) => new GroupAddressValue((ushort)address).FormatAddress(s);

    // ------------------------------------------------------------ choices

    private sealed class Known { public IReadOnlyList<Choice>? Types, Media, Functions; }
    private static readonly ConditionalWeakTable<ProjectWorkspace, Known> Choices = [];
    private static KnxMasterData Master(ProjectWorkspace m) => m.Root.KnxMasterData;

    /// <summary>All datapoint types with their subtypes.</summary>
    public static IReadOnlyList<Choice> Types(ProjectWorkspace m) => Choices.GetOrCreateValue(m).Types ??= [new("", "(none)"),
        .. Master(m).DatapointTypes.Of<DatapointType>().SelectMany(t => t.DatapointSubtypes.Of<DatapointSubtype>().Select(s => new Choice(s.Id, Tables.NameOf(s))).Prepend(new Choice(t.Id, Tables.NameOf(t))))];

    public static IReadOnlyList<Choice> Media(ProjectWorkspace m) => Choices.GetOrCreateValue(m).Media ??= [.. Master(m).MediumTypes.Of<MediumType>().Select(t => new Choice(t.Id, t.Text.Length > 0 ? t.Text : t.Name))];

    public static IReadOnlyList<Choice> FunctionTypes(ProjectWorkspace m) => Choices.GetOrCreateValue(m).Functions ??= [.. Master(m).AllFunctionTypes.Of<FunctionType>().Select(t => new Choice(t.Id, t.Text)).Prepend(new Choice("FT-0", "Own")).DistinctBy(c => c.Value)];

    /// <summary>All rooms and other parts of buildings, with the way to them.</summary>
    public static IReadOnlyList<Choice> Rooms(Project p)
    {
        var all = new List<Choice> { new("", "(none)") };
        void Add(BuildingPart b, string before)
        {
            all.Add(new(b.Id, before + b.Name));
            foreach (var c in b.BuildingParts.Of<BuildingPart>()) Add(c, $"{before}{b.Name} / ");
        }
        foreach (var b in p.Installations.Of<Installation>().SelectMany(i => i.Buildings.Of<BuildingPart>())) Add(b, "");
        return all;
    }

    public static IReadOnlyList<Choice> Lines(Project p) => [new("", "(none)"), .. p.Installations.Of<Installation>().SelectMany(LinesOf).Select(l => new Choice(l.Id, l.ToString()))];
    private static IEnumerable<Line> LinesOf(Installation i) => i.Areas.Of<Area>().OrderBy(a => a.Address).SelectMany(a => a.Lines.Of<Line>().OrderBy(l => l.Address));

    // ------------------------------------------------------------ names

    public static string ManufacturerOf(Device d) => d.Product?.Parent?.Parent?.Name ?? "";
    public static string ProgramOf(Device d) => d.Hardware2Program?.ApplicationProgram is { } p ? $"{p.Name} {p.ApplicationVersion >> 4}.{p.ApplicationVersion & 15}" : "";

    public static string SerialOf(Device d) => d.SerialNumber is { Length: > 0 } s ? Convert.ToHexString(s) : "";

    /// <summary>The kinds of parts that a building has, as they are named to the user.</summary>
    public static readonly (BuildingPartType Type, string Text)[] Kinds = [(BuildingPartType.Building, "Building"), (BuildingPartType.BuildingPart, "Building Part"), (BuildingPartType.Floor, "Floor"), (BuildingPartType.Stairway, "Stairway"), (BuildingPartType.Corridor, "Corridor"), (BuildingPartType.Room, "Room"), (BuildingPartType.DistributionBoard, "Cabinet")];
    public static string KindOf(BuildingPart b) => Kinds.FirstOrDefault(k => k.Type == b.Type).Text ?? Fields.Words(b.Type.ToString());

    /// <summary>The line for new devices of a part of a building. One without its own has that of the part around it.</summary>
    public static string CurrentLineOf(BuildingPart part)
    {
        for (var b = part; b != null; b = b.ParentBuildingPart)
            if (b.CurrentLine is { } line) return b == part ? line.ToString() : $"{line} (inherited from {b.Name})";
        return "";
    }

    /// <summary>1 bit, 4 bytes.</summary>
    public static string NameOf(ObjectSize s)
    {
        var name = s.ToString();
        var at = name.AsSpan(4).IndexOfAnyExceptInRange('0', '9');
        return at <= 0 ? name : $"{name.AsSpan(4, at)} {name[(4 + at)..].ToLowerInvariant()}";
    }

    /// <summary>The group addresses of a group object, the sending one first.</summary>
    public static string LinksOf(ComObjectInstanceRef o) => string.Join(", ", o.Connectors.Of<Connector>().Select(c => c.GroupAddress?.AddressString).OfType<string>());

    // ------------------------------------------------------------ individual addresses

    /// <summary>A number from 0 on that is not in use.</summary>
    public static ushort Free(string text, int most, DomObject of, IEnumerable<ushort> used)
    {
        if (!ushort.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > most) throw new ValueException($"The address must be between 0 and {most}.");
        return !used.Contains(n) ? n : throw new ValueException($"{of.GetType().Name} {n} already exists.");
    }

    // ------------------------------------------------------------ the IP network

    public static string NameOf(IPAddress? a) => a is null || a.Equals(IPAddress.None) ? "" : $"{a}";

    /// <summary>An IP address with all four numbers; nothing for none.</summary>
    private static IPAddress ReadIp(string text) => text.Trim() is { Length: > 0 } t
        ? t.Count(c => c == '.') == 3 && IPAddress.TryParse(t, out var a) && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? a : throw new ValueException($"“{t}” is not a valid IP address.")
        : IPAddress.None;

    public static KnxMulticastAddress? ReadMulticast(string text)
    {
        var a = ReadIp(text);
        if (a.Equals(IPAddress.None)) return null;
        try { return new(a); } catch (ArgumentOutOfRangeException) { throw new ValueException($"The routing address must be between {KnxMulticastAddress.MinValue} and {KnxMulticastAddress.MaxValue}."); }
    }

    /// <summary>Gives the routers another routing address. A key belongs to one address, so they get a new one with it.</summary>
    public static void SetRouting(Installation i, string text)
    {
        var address = ReadMulticast(text)?.MulticastAddress;
        if (i.RoutingMulticastAddress.Equals(address ?? KnxMulticastAddress.DefaultMulticastAddress)) return;
        i.Edit("Routing address", () =>
        {
            i.RoutingMulticastAddress = address!;
            if (IpSettings.KeyOf(i.Element()) != null) i.IpRoutingBackboneKey = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        });
    }

    public static void SetRoutingSecurity(Installation i, IpRoutingBackboneSecurity how)
    {
        if (how == IpRoutingBackboneSecurity.On && IpSettings.KeyOf(i.Element()) == null) throw new ValueException("The project has no backbone key for secure routing.");
        i.IpRoutingBackboneSecurity = how;
    }

    public static ushort ReadTtl(string text) => byte.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : throw new ValueException("The routing reach (TTL) must be between 1 and 255.");

    /// <summary>Changes something of the IP settings of a device, and leaves the rest.</summary>
    public static void SetIp(Device d, IpConfigAssignments? how = null, string? address = null, string? mask = null, string? gateway = null)
    {
        var now = d.IpConfig;
        IPAddress Of(string? text, IPAddress? old) => text == null ? old ?? IPAddress.None : ReadIp(text);
        d.IpConfig = new(how ?? now.Assign, Of(address, now.IpAddress), Of(mask, now.SubnetMask), Of(gateway, now.DefaultGateway), now.MacAddress);
    }

    private static string Before(Line line) => $"{line.Parent.Address}.{line.Address}.";
    public static string TunnelsOf(Device d) => string.Join(", ", d.AdditionalAddresses.Select(a => a > 0xFF ? SixSeven.Bus.KnxAddress.Individual(a) : d.Line is { } l ? $"{Before(l)}{a}" : $"{a}"));

    /// <summary>Gives the tunnels of a device their addresses: 1.1.5, 1.1.6, or only the last parts.</summary>
    public static void SetTunnels(Device d, string text)
    {
        var all = new List<ushort>();
        foreach (var t in text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var last = d.Line is { } l && t.StartsWith(Before(l), StringComparison.Ordinal) ? t[Before(l).Length..] : t;
            if (!byte.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n == 0) throw new ValueException($"“{t}” is not a valid address on the line of the device.");
            if (all.Contains(n)) throw new ValueException($"“{t}” is entered twice.");
            if (d.Line?.AllDevicesInLine.Of<Device>().FirstOrDefault(o => o.Address == n) is { } other) throw new ValueException($"{other.IndividualAddressString} is in use: {ProjectTree.NameOf(other)}.");
            if (d.Line is { } line) CheckTunnels(line, n, d);
            all.Add(n);
        }
        if (IpSettings.Tunnels(d.Workspace().File, d.Element()) is var most && all.Count > most) throw new ValueException(most == 0 ? "The device has no tunnels with additional addresses." : $"The device has only {Some(most, "tunnel")}.");
        if (d.AdditionalAddresses.SequenceEqual(all)) return;
        d.Edit("Tunnel addresses", () =>
        {
            // What is known of a tunnel stays with it.
            var have = d.AdditionalAddressInfos.Of<AdditionalDeviceAddressInfo>().ToList();
            foreach (var (h, a) in have.Zip(all)) h.Address = a;
            foreach (var h in have.Skip(all.Count)) h.Element().Remove();
            d.AdditionalAddresses.Add(all.Skip(have.Count));
        });
    }

    private static void CheckTunnels(Line line, int last, Device? own)
    {
        if (line.AllDevicesInLine.Of<Device>().FirstOrDefault(o => o != own && o.AdditionalAddresses.Any(a => (a & 0xFF) == last)) is { } other)
            throw new ValueException($"{Before(line)}{last} is in use by a tunnel of {ProjectTree.NameOf(other)}.");
    }

    /// <summary>Gives a device another address: 1.1.5, or only the last part of it. With another line it goes there.</summary>
    public static void SetAddress(Device d, string text)
    {
        var parts = text.Trim().Split('.');
        var numbers = parts.Select(p => byte.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).ToArray();
        if (numbers.Contains(-1) || numbers.Length is not (1 or 3) || numbers.Length == 3 && (numbers[0] > 15 || numbers[1] > 15)) throw new ValueException($"“{text.Trim()}” is not a valid individual address.");
        var line = d.Line;
        if (numbers.Length == 3 && (line == null || line.Parent.Address != numbers[0] || line.Address != numbers[1]))
            line = LinesOf(d.Installation).FirstOrDefault(l => l.Parent.Address == numbers[0] && l.Address == numbers[1]) ?? throw new ValueException($"Line {numbers[0]}.{numbers[1]} does not exist.");
        if (line == null) throw new ValueException("The device is not assigned to a line. Enter the complete address, for example 1.1.5.");
        var last = numbers[^1];
        if (line.AllDevicesInLine.Of<Device>().FirstOrDefault(o => o != d && o.Address == last) is { } other) throw new ValueException($"{other.IndividualAddressString} is in use: {ProjectTree.NameOf(other)}.");
        CheckTunnels(line, last, null);
        d.Edit("Device address", () =>
        {
            d.Address = (ushort)last;
            if (line != d.Line) line.Link([d]);
        });
    }

    public static void SetRoom(Device d, string id)
    {
        if (d.Building is { } now && now.Id != id) now.Unlink(d);
        if (id.Length > 0 && d.Workspace().Find(id) is BuildingPart b && b != d.Building) b.Link(d);
    }

    // ------------------------------------------------------------ group addresses

    /// <summary>Reads a group address in any of the forms: 1/2/3, 1/515, 2563.</summary>
    public static ushort ReadGroupAddress(string text)
    {
        var parts = text.Trim().Split('/').Select(p => int.TryParse(p.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).ToArray();
        var address = parts switch
        {
            [> 0 and < 65536 and var a] => a,
            [>= 0 and < 32 and var m, >= 0 and < 2048 and var s] => m << 11 | s,
            [>= 0 and < 32 and var m, >= 0 and < 8 and var k, >= 0 and < 256 and var s] => m << 11 | k << 8 | s,
            _ => 0,
        };
        return address > 0 ? (ushort)address : throw new ValueException($"“{text.Trim()}” is not a valid group address.");
    }

    /// <summary>The group range that an address belongs into, made if there is none.</summary>
    /// <param name="nameOf">The names for new ranges: for the main group, and for the one below it.</param>
    public static GroupRange RangeOf(Installation i, int address, Func<bool, string>? nameOf = null)
    {
        GroupRange Below(GroupRangeCollection all, int number) => all.Of<GroupRange>().FirstOrDefault(r => r.RangeStart <= address && address <= r.RangeEnd)
            ?? all.Add(nameOf?.Invoke(all.ContainerOwner() is not GroupRange) ?? "", 1, AddressAllocations.StartWith, (ushort)number).First();
        switch (i.Parent.GroupAddressStyle)
        {
            case GroupAddressStyle.ThreeLevel: return Below(Below(i.GroupRanges, address >> 11).GroupRanges, address >> 8 & 7);
            case GroupAddressStyle.TwoLevel: return Below(i.GroupRanges, address >> 11);
            default:
                var found = i.AllGroupRanges.Of<GroupRange>().Where(r => r.RangeStart <= address && address <= r.RangeEnd).MinBy(r => r.RangeEnd - r.RangeStart);
                if (found != null) return found;
                var next = i.GroupRanges.Of<GroupRange>().Select(r => (int)r.RangeStart).Where(s => s > address).DefaultIfEmpty(65536).Min();
                return i.GroupRanges.Add("", 1, AddressAllocations.StartWith, (ushort)address, (ushort)Math.Min(100, next - address)).First();
        }
    }

    /// <summary>A group address, made if there is none.</summary>
    public static GroupAddress GroupAddressOf(Installation i, int address, string name = "") => i.GroupAddressesByNumber().TryGetValue((ushort)address, out var g) ? g
        : RangeOf(i, address).GroupAddresses.Add(name, 1, AddressAllocations.StartWith, (ushort)address).First();

    /// <summary>Gives a group address another number; it may go into another group with that.</summary>
    public static void SetAddress(GroupAddress g, string text)
    {
        var address = ReadGroupAddress(text);
        if (address == g.Address) return;
        var i = g.ParentInstallation;
        if (i.GroupAddressesByNumber().TryGetValue(address, out var other)) throw new ValueException($"{other.AddressString} is in use: {other.Name}.");
        if (address >= g.Parent.RangeStart && address <= g.Parent.RangeEnd) { g.Address = address; return; }
        g.Edit("Group address", () =>
        {
            RangeOf(i, address).Move(g, AddressAllocations.StartWith, address);
            foreach (var o in g.Workspace().LinksTo(g.Id)) o.Touched("Links");
        });
    }

    // ------------------------------------------------------------ links

    /// <summary>Links group objects to group addresses. All objects of an address have the same size.</summary>
    public static void Link(IReadOnlyList<ComObjectInstanceRef> objects, IReadOnlyList<GroupAddress> addresses)
    {
        if (objects.Count == 0 || addresses.Count == 0) return;
        foreach (var g in addresses)
        {
            var size = g.IsConnected || g.DatapointTypeObject != null ? g.ObjectSize : objects[0].ObjectSize;
            if (objects.FirstOrDefault(o => o.ObjectSize != size) is { } o) throw new ValueException($"Size mismatch: {g.AddressString} has {NameOf(size!.Value)}, {o.Number}: {o.Text} has {NameOf(o.ObjectSize)}.");
        }
        objects[0].Edit("Link", () =>
        {
            foreach (var o in objects) o.Link(addresses);
            // An address without a type gets that of its first object.
            foreach (var g in addresses.Where(g => g.DatapointTypeObject == null))
                if (objects.SelectMany(o => o.DatapointTypes.Of<DomObject>()).FirstOrDefault() is { } type) g.DatapointTypeObject = type;
        });
        RecentGroups.Note(addresses);
    }

    private static bool IsLinked(ComObjectInstanceRef o, GroupAddress g) => o.Connectors.Of<Connector>().Any(c => c.GroupAddress == g);

    /// <summary>Links each of the objects with each of the addresses, in one step. The data types must fit too.</summary>
    /// <exception cref="ValueException">Something does not fit, or there is nothing new.</exception>
    public static void LinkAll(IReadOnlyList<ComObjectInstanceRef> objects, IReadOnlyList<GroupAddress> addresses) =>
        LinkThese(addresses.Select(g => (g, (IReadOnlyList<ComObjectInstanceRef>)[.. objects.Where(o => !IsLinked(o, g))])));

    /// <summary>Links the first object with the first address, the second with the second and so on, in one step.</summary>
    public static void LinkInOrder(IReadOnlyList<ComObjectInstanceRef> objects, IReadOnlyList<GroupAddress> addresses)
    {
        if (objects.Count == 0 || objects.Count != addresses.Count)
            throw new ValueException($"Linking in order requires equal numbers of group addresses and group objects (selected: {addresses.Count} and {objects.Count}).");
        LinkThese(addresses.Zip(objects, (g, o) => (g, (IReadOnlyList<ComObjectInstanceRef>)(IsLinked(o, g) ? [] : [o]))));
    }

    private static void LinkThese(IEnumerable<(GroupAddress Group, IReadOnlyList<ComObjectInstanceRef> Objects)> all)
    {
        var those = all.Where(p => p.Objects.Count > 0).ToList();
        if (those.Count == 0) throw new ValueException("Already linked.");
        // Looked through first, so that it says which pair does not fit.
        foreach (var (g, objects) in those)
            if (AddressPlan.Check(g, objects).Error is { } error) throw new ValueException($"{g.AddressString} {g.Name} – {objects[0].Number}: {NameFor(objects[0])}: {error}");
        those[0].Group.Edit(those.Count == 1 ? "Link" : "Link group addresses", () => { foreach (var (g, objects) in those) AddressPlan.Connect(g, objects); });
    }

    public static void Unlink(IReadOnlyList<ComObjectInstanceRef> objects, IReadOnlyList<GroupAddress>? addresses = null)
    {
        if (objects.Count > 0) objects[0].Edit("Unlink", () => { foreach (var o in objects) o.Unlink(addresses ?? [.. o.Connectors.Of<Connector>().Select(c => c.GroupAddress)]); });
    }

    /// <summary>So many of something, in words: 1 device, 2 devices.</summary>
    public static string Some(int n, string one, string? many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";

    /// <summary>A name for a group address of an object.</summary>
    public static string NameFor(ComObjectInstanceRef o) => string.Join(", ", new[] { o.Text, o.FunctionText }.Where(t => t.Length > 0));

    /// <summary>The next address that is free after another one, or else in a group.</summary>
    public static string NextFree(Installation i, GroupAddress? after, GroupRange? within = null)
    {
        var range = after?.Parent ?? within ?? i.AllGroupRanges.Of<GroupRange>().FirstOrDefault(r => r.GroupRanges.Count == 0);
        var (first, last) = range == null ? (1, 65535) : ((int)range.RangeStart, (int)range.RangeEnd);
        var number = Enumerable.Range(after?.Address + 1 ?? first, Math.Max(0, last - (after?.Address ?? first - 1))).Concat(Enumerable.Range(first, last - first + 1)).Where(a => !i.GroupAddressesByNumber().ContainsKey((ushort)a)).DefaultIfEmpty(0).First();
        return number == 0 ? "" : Style(i.Parent.GroupAddressStyle, number);
    }

    /// <summary>Links a group object to exactly these addresses, with the first as the sending one: 1/2/3, 1/2/10. Those that are not there are made.</summary>
    public static void SetLinks(ComObjectInstanceRef o, string text)
    {
        var numbers = text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(ReadGroupAddress).Distinct().ToList();
        o.Edit("Link", () =>
        {
            var i = o.Parent.Installation;
            var wanted = numbers.Select(n => GroupAddressOf(i, n, NameFor(o))).ToList();
            var have = o.Connectors.Of<Connector>().Select(c => c.GroupAddress).ToList();
            if (have.SequenceEqual(wanted)) return;
            Unlink([o], have);
            Link([o], wanted);
        });
    }

    // ------------------------------------------------------------ adding

    /// <summary>What can be added below or beside something.</summary>
    public static Installation InstallationOf(object? target, ProjectWorkspace m) => target switch
    {
        Place p => p.Installation,
        DomObject o and not Project => o as Installation ?? o.Up<Installation>() ?? m.Project.DefaultInstallation,
        _ => m.Project.DefaultInstallation,
    };

    /// <summary>The nearest of a kind from an object up: the line of a device, the group range of an address.</summary>
    public static T? Near<T>(object? target) where T : DomObject => target switch
    {
        T t => t,
        Device d when typeof(T) == typeof(BuildingPart) => d.Building as T,
        Device d when typeof(T) == typeof(Trade) => d.Trade as T,
        DomObject o => o.Up<T>(),
        _ => null,
    };

    /// <summary>The line that new devices go to when something is selected.</summary>
    public static Line LineFor(object? target, ProjectWorkspace m)
    {
        if (Near<Line>(target) is { } line) return line;
        for (var b = Near<BuildingPart>(target); b != null; b = b.ParentBuildingPart) if (b.CurrentLine is { } own) return own;
        var lines = LinesOf(InstallationOf(target, m)).ToList();
        if (Near<Area>(target) is { } area && lines.Find(l => l.Parent == area) is { } first) return first;
        // The backbone comes last.
        return lines.OrderBy(l => l.Parent.Address == 0).ThenBy(l => l.Address == 0).FirstOrDefault() ?? throw new ValueException("The project has no line for the device.");
    }

    /// <summary>The address that the next new device of a line gets, or null when all are in use. 0 is for the coupler of the line.</summary>
    /// <param name="from">The first that is wanted, as the last part of an address.</param>
    /// <param name="coming">A device that is brought to the line. It does not take the address of one of its own tunnels.</param>
    public static string? NextAddress(Line line, int from = 1, Device? coming = null)
    {
        var used = line.AllDevicesInLine.Of<Device>().SelectMany(d => d.AdditionalAddresses.Select(a => a & 0xFF).Append(d.Address ?? 0)).ToHashSet();
        if (coming != null) used.UnionWith(coming.AdditionalAddresses.Select(a => a & 0xFF));
        return Enumerable.Range(from, 256 - from).Where(n => !used.Contains(n)).Select(n => $"{Before(line)}{n}").FirstOrDefault();
    }

    /// <summary>The address that a device has after it was moved to a line, or null when all are in use there. It keeps the last part where that is free.</summary>
    public static string? AddressIn(Line line, Device d) =>
        d.Address is { } own && line.AllDevicesInLine.Of<Device>().All(o => o == d || o.Address != own && o.AdditionalAddresses.All(a => (a & 0xFF) != own)) ? $"{Before(line)}{own}" : NextAddress(line, 1, d);

    /// <summary>A new line with an address of its own, such as 1.2, and its area if there is none.</summary>
    public static Line AddLine(Installation i, int area, int line, string name) => i.Edit("Add line", () =>
        (i.Areas.Of<Area>().FirstOrDefault(a => a.Address == area) ?? i.Areas.Add("", 1, AddressAllocations.StartWith, (ushort)area).First()).Lines.Add(name, 1, AddressAllocations.StartWith, (ushort)line).First());

    /// <summary>A new middle group with an address of its own, such as 1/2, and its main group if there is none.</summary>
    public static GroupRange AddMiddleGroup(Installation i, int main, int middle, string name) => i.Edit("Add middle group", () =>
        (i.GroupRanges.Of<GroupRange>().FirstOrDefault(r => r.RangeStart >> 11 == main) ?? i.GroupRanges.Add("", 1, AddressAllocations.StartWith, (ushort)main).First()).GroupRanges.Add(name, 1, AddressAllocations.StartWith, (ushort)middle).First());

    /// <summary>Adds devices of a product to what is selected, and brings the product into the project if it is not there.</summary>
    /// <param name="from">The first address that is wanted, as its last part. 0 for the first that is free.</param>
    public static IReadOnlyList<Device> AddDevices(ProjectWorkspace m, CatalogEntry product, object? target, int count, int from = 0)
    {
        return m.Edit("Add device", () =>
        {
            if (product.File.Length > 0)
            {
                using var db = ProductDatabase.Open(product.File);
                m.File.Import(db.Archive, product.Id);
            }
            var item = m.Find(product.Id) as CatalogItem ?? throw new ValueException($"{product.Name} is not in the project.");
            return AddDevices(m, target, (all, segment) => all.Add(segment, item, (ushort)count, from > 0 ? AddressAllocations.StartWith : AddressAllocations.FirstFree, (ushort)from));
        });
    }

    /// <summary>Adds devices to what is selected: to its line, and to its room or trade.</summary>
    internal static List<Device> AddDevices(ProjectWorkspace m, object? target, Func<DeviceCollection, Segment, IEnumerable<Device>> add)
    {
        var line = LineFor(target, m);
        var made = add(InstallationOf(target, m).AllDevices, Near<Segment>(target) ?? line.FirstSegment()).ToList();
        if (target is BuildingPart or BuildingFunction) Near<BuildingPart>(target)!.Link(made);
        else if (target is Trade trade) trade.Link(made);
        return made;
    }

    // ------------------------------------------------------------ deleting

    public static bool CanDelete(DomObject o) => o is Device or GroupAddress or GroupRange or Area or Line or BuildingPart or BuildingFunction or GroupAddressRef or Trade || o is Segment s && s.Parent.Segments.Count > 1;

    public static void Delete(IReadOnlyList<DomObject> all)
    {
        var those = all.Where(CanDelete).ToList();
        if (those.Count > 0) those[0].Edit("Delete", () => those[0].Workspace().Remove(those.Select(o => o.Element())));
    }

    /// <summary>How many devices and group addresses go with the objects.</summary>
    public static (int Devices, int Groups) Within(IEnumerable<DomObject> all)
    {
        var elements = all.SelectMany(o => o.Element().DescendantsAndSelf()).Distinct().ToList();
        return (elements.Count(e => e.Name.LocalName == "DeviceInstance"), elements.Count(e => e.Name.LocalName == "GroupAddress"));
    }

    // ------------------------------------------------------------ copying and moving

    /// <summary>Whether things can be put there.</summary>
    public static bool CanPaste(IReadOnlyList<DomObject> all, object? target) => all.Count > 0 && all.All(o => o.IsInProject()) && all.All(o => o switch
    {
        Device => Near<Line>(target) != null || Near<BuildingPart>(target) != null || Near<Trade>(target) != null || target is Place { Part: Part.WithoutLine },
        Segment => Near<Line>(target) != null,
        Line => Near<Area>(target) != null,
        Area => target is Place { Part: Part.Topology } || Near<Area>(target) != null,
        GroupAddress => Near<GroupRange>(target) != null || target is ComObjectInstanceRef or BuildingFunction,
        GroupRange r => target is Place { Part: Part.GroupAddresses } ? r.ParentRange == null || r.Type == GroupRange.GroupRangeType.Free : Near<GroupRange>(target) != null,
        ComObjectInstanceRef => target is GroupAddress,
        BuildingPart or BuildingFunction => target is Place { Part: Part.Buildings } && o is BuildingPart || Near<BuildingPart>(target) != null,
        Trade => target is Place { Part: Part.Trades } || Near<Trade>(target) != null,
        _ => false,
    });

    /// <summary>Puts copies of things somewhere, or moves them there. A group address on a group object, and the other way round, makes a link.</summary>
    /// <returns>What is there now.</returns>
    public static IReadOnlyList<DomObject> Paste(IReadOnlyList<DomObject> all, object? target, bool isMove)
    {
        if (!CanPaste(all, target)) throw new ValueException("The selection cannot be inserted here.");
        var m = all[0].Workspace();
        var groups = all.OfType<GroupAddress>().ToList();
        var objects = all.OfType<ComObjectInstanceRef>().ToList();
        return m.Edit(isMove ? "Move" : "Paste", () =>
        {
            if (target is ComObjectInstanceRef to) { Link([to], groups); return [to]; }
            if (target is GroupAddress g && objects.Count > 0) { Link(objects, [g]); return objects; }
            if (target is BuildingFunction f && groups.Count > 0) return [.. f.Link(groups)];
            if (isMove) { Move(all, target, InstallationOf(target, m)); return all; }
            return Copies(all, target, AddressAllocations.FirstFree, 0);
        });
    }

    private static void Move(IReadOnlyList<DomObject> all, object? target, Installation i)
    {
        const AddressAllocations First = AddressAllocations.FirstFree;
        foreach (var kind in all.GroupBy(o => o.GetType()))
            switch (kind.First())
            {
                case Device:
                    var devices = kind.Cast<Device>().ToList();
                    if (target is Place) i.UnassignedDevices.Move(devices);
                    else if (target is BuildingPart or BuildingFunction) Near<BuildingPart>(target)!.Link(devices);
                    else if (target is Trade trade) trade.Link(devices);
                    else (Near<Segment>(target) ?? Near<Line>(target)!.FirstSegment()).Link(devices);
                    break;
                case Segment: Near<Line>(target)!.Move(kind.Cast<Segment>()); break;
                case Line: Near<Area>(target)!.Move(kind.Cast<Line>().Where(l => l.Parent != Near<Area>(target)), First); break;
                case GroupAddress: Near<GroupRange>(target)!.Move(kind.Cast<GroupAddress>().Where(g => g.Parent != Near<GroupRange>(target)), First); break;
                case GroupRange r: if (Above(r, target) is { } up) up.Move(kind.Cast<GroupRange>(), First); else i.Move(kind.Cast<GroupRange>(), First); break;
                case BuildingPart: if (Near<BuildingPart>(target) is { } part) part.Move(kind.Cast<BuildingPart>()); else MoveUp(kind, i.Buildings); break;
                case BuildingFunction: Near<BuildingPart>(target)!.Move(kind.Cast<BuildingFunction>()); break;
                case Trade: if (Near<Trade>(target) is { } other) other.Move(kind.Cast<Trade>()); else MoveUp(kind, i.Trades); break;
            }
    }

    private static void MoveUp(IEnumerable<DomObject> parts, DomCollectionBase to)
    {
        foreach (var p in parts.ToList()) { p.Element().Remove(); to.Container().Add(p.Element()); }
    }

    /// <summary>The range that another one goes into: a middle group on a middle group goes beside it.</summary>
    private static GroupRange? Above(GroupRange r, object? target) => Near<GroupRange>(target) is not { } near ? null : r.Type switch
    {
        GroupRange.GroupRangeType.ThreeLevelMiddleGroup => near.ParentRange ?? near,
        GroupRange.GroupRangeType.Free => near,
        _ => null,
    };

    /// <summary>Copies of things with all that is in them, and with the same links.</summary>
    /// <param name="target">Where they go; null for a place beside the originals.</param>
    public static IReadOnlyList<DomObject> Copies(IReadOnlyList<DomObject> all, object? target, AddressAllocations how, int start)
    {
        var keep = GroupAddressStrategy.Keep();
        var from = (ushort)start;
        var result = new List<DomObject>();
        foreach (var kind in all.GroupBy(o => (o.GetType(), Beside: target == null ? o.Up<DomObject>() : null)))
        {
            var place = target ?? kind.Key.Beside;
            var i = InstallationOf(kind.First(), kind.First().Workspace());
            result.AddRange(kind.First() switch
            {
                Device => Devices([.. kind.Cast<Device>()]),
                Segment => new ExtendedCopy([.. kind], target).Make(),
                Line => Near<Area>(place)!.Lines.Copy(kind.Cast<Line>(), 1, keep, how, from),
                Area => i.Areas.Copy(kind.Cast<Area>(), 1, keep, how, from),
                GroupAddress => Near<GroupRange>(place)!.GroupAddresses.Copy(kind.Cast<GroupAddress>(), 1, how, from),
                GroupRange r => ((target == null ? r.ParentRange : Above(r, target))?.GroupRanges ?? i.GroupRanges).Copy(kind.Cast<GroupRange>(), 1, how, from),
                BuildingPart => (Near<BuildingPart>(place)?.BuildingParts ?? i.Buildings).Copy(kind.Cast<BuildingPart>(), 1, keep),
                BuildingFunction => Near<BuildingPart>(place)!.BuildingFunctions.Copy(kind.Cast<BuildingFunction>(), 1, keep),
                Trade => (Near<Trade>(place)?.Trades ?? i.Trades).Copy(kind.Cast<Trade>(), 1, keep),
                _ => (IEnumerable<DomObject>)[],
            });

            IEnumerable<DomObject> Devices(List<Device> devices) => target switch
            {
                null or Place => i.AllDevices.Copy(devices, 1, keep, how, from),
                BuildingPart or BuildingFunction => i.AllDevices.Copy(devices, Near<BuildingPart>(target)!, 1, keep, how, from),
                Trade t => i.AllDevices.Copy(devices, t, 1, keep, how, from),
                _ => i.AllDevices.Copy(devices, Near<Segment>(target) ?? Near<Line>(target)!.FirstSegment(), 1, keep, how, from),
            };
        }
        return result;
    }
}
