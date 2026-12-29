using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.Project;
using SixSeven.Virtual;

namespace VirtualDevices;

/// <summary>A group address with its name.</summary>
/// <param name="Address">As the project writes it.</param>
/// <param name="Type">It is 0.000 when the project does not tell it.</param>
internal sealed record GroupName(string Address, string Name, DataType Type);

/// <summary>A room, or any other part of a building.</summary>
/// <param name="Around">The names of the parts that it is in, from the outside.</param>
/// <param name="IsCabinet">Devices are there, and nobody lives in it.</param>
internal sealed record Room(int Id, string Name, IReadOnlyList<string> Around, bool IsCabinet = false);

/// <summary>Something that a room has, such as its light, with the group addresses for it.</summary>
internal sealed record RoomFunction(string Name, Room Room, IReadOnlyList<ushort> Addresses);

/// <summary>
/// What a project calls things, and in which rooms they are. It is read on the thread of the project. After that it does not change,
/// so everybody may use it.
/// </summary>
internal sealed class ProjectNames
{
    public static ProjectNames None { get; } = new();

    public IReadOnlyDictionary<ushort, GroupName> Groups { get; init; } = new Dictionary<ushort, GroupName>();
    /// <summary>In the order of the building.</summary>
    public IReadOnlyList<Room> Rooms { get; init; } = [];
    public IReadOnlyList<RoomFunction> Functions { get; init; } = [];
    /// <summary>In which room each device is, by the number that it has in the project.</summary>
    public IReadOnlyDictionary<int, Room> Places { get; init; } = new Dictionary<int, Room>();

    public static ProjectNames Read(Installation from)
    {
        var groups = new Dictionary<ushort, GroupName>();
        foreach (var g in from.AllGroupAddresses.Cast<GroupAddress>()) groups[g.Address] = new(g.AddressString, g.Name ?? "", ProjectDevices.TypeOf(g.DatapointTypeObject));
        var (rooms, functions, places) = (new List<Room>(), new List<RoomFunction>(), new Dictionary<int, Room>());
        void Read(BuildingPart part, IReadOnlyList<string> around)
        {
            var name = new[] { part.Name, part.Number }.FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? $"{part.Type}";
            var room = new Room(ProjectDevices.NumberOf(part), name, around, part.Type == BuildingPartType.DistributionBoard);
            rooms.Add(room);
            foreach (var d in part.Devices) places[ProjectDevices.NumberOf(d)] = room;
            foreach (var f in part.BuildingFunctions) functions.Add(new(f.Name ?? "", room, [.. f.GroupAddressRefs.Cast<GroupAddressRef>().Select(r => r.GroupAddress).OfType<GroupAddress>().Select(g => g.Address)]));
            foreach (var p in part.BuildingParts) Read(p, [.. around, name]);
        }
        foreach (var p in from.Buildings) Read(p, []);
        return new() { Groups = groups, Rooms = rooms, Functions = functions, Places = places };
    }
}
