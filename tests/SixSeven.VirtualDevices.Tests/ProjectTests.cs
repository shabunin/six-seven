using System.Text.RegularExpressions;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Virtual;

namespace VirtualDevices.Tests;

/// <summary>What is read of a project, and where the lamps, blinds and buttons go.</summary>
public sealed class ProjectTests : IDisposable
{
    private readonly Knx.Ets.Sdk.Model _house = House.Open();
    public void Dispose() => _house.File.Dispose();

    [Fact]
    public void Rooms_functions_and_group_addresses_have_their_names()
    {
        var names = ProjectNames.Read(_house.Project.DefaultInstallation);
        Assert.Equal(["House", "Ground floor", "Kitchen", "Living room", "Cabinet"], names.Rooms.Select(r => r.Name));
        Assert.Equal(["House", "Ground floor"], names.Rooms[2].Around);
        Assert.Equal(House.Cabinet, Assert.Single(names.Rooms, r => r.IsCabinet).Id);
        Assert.Equal((House.Kitchen, House.Cabinet), (names.Places[House.Button].Id, names.Places[House.Dimmer].Id));
        var f = Assert.Single(names.Functions);
        Assert.Equal(("Worktop light", House.Kitchen, "0901 0902 0903"), (f.Name, f.Room.Id, string.Join(" ", f.Addresses.Select(a => $"{a:X4}"))));
        Assert.Equal(new GroupName("1/1/3", "Worktop, status", new(5, 1)), names.Groups[0x0903]);
        Assert.Equal(9, names.Groups.Count);
    }

    [Fact]
    public void A_device_knows_what_it_is_and_who_cannot_be_here()
    {
        var reader = new ProjectDevices();
        var d = reader.Read(House.Find(_house, House.Dimmer))!;
        Assert.Equal(("Dimmer", 0x1102, "SW2"), (d.Name, d.Address, d.Order));
        Assert.Equal(["Output A On/off", "Output A Dimming", "Output A Value", "Output A Status"], d.Objects.Select(o => o.Text));
        Assert.Equal("Output A", Assert.Single(d.Channels).Value.Text);
        Assert.Equal([null, "0701", ""], new[] { House.New, House.Old, House.Bare }.Select(id => ProjectDevices.Hindrance(House.Find(_house, id))));
        Assert.Null(reader.Read(House.Find(_house, House.Old)));
    }

    /// <summary>The instructions have tables with the devices of the project that comes with the program, and with their links.</summary>
    [Fact]
    public void The_help_tells_what_is_in_the_built_in_project()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "built-in");
        var help = File.ReadAllText(Path.Combine(folder, "help.htm"));
        IEnumerable<string[]> Rows(string chapter)
        {
            var from = help.IndexOf($"<h3 id=\"{chapter}\"", StringComparison.Ordinal);
            var table = help[help.IndexOf("<tbody>", from, StringComparison.Ordinal)..help.IndexOf("</tbody>", from, StringComparison.Ordinal)];
            return Regex.Matches(table, "<tr>(.+?)</tr>").Select(r => Regex.Matches(r.Groups[1].Value, "<t[hd]>(.*?)</t[hd]>").Select(c => c.Groups[1].Value).ToArray());
        }

        var model = new Knx.Ets.Sdk.Model(KnxProject.Open(Path.Combine(folder, "Virtual devices.knxproj")));
        using var file = model.File;
        var all = model.Project.DefaultInstallation;
        Device[] devices = [.. all.AllDevices.Cast<Device>().OrderBy(d => d.IndividualAddress)];
        Assert.Equal(devices.Select(d => (d.IndividualAddressString, d.Product.Text)), Rows("devices").Select(r => (r[0], r[1])));

        var links = devices.SelectMany(d => d.ActiveComObjectInstanceRefs.Cast<ComObjectInstanceRef>().SelectMany(o => o.Connectors.Cast<Connector>().Select(c =>
            (To: c.GroupAddress.AddressString, Who: $"{d.IndividualAddressString}, object {o.Number}", Sends: o.TransmitFlag && !o.WriteFlag)))).ToList();
        string Who(string group, bool sends) => links.Where(l => l.To == group && l.Sends == sends).Select(l => l.Who).DefaultIfEmpty("nobody yet").Aggregate((a, b) => $"{a}; {b}");
        Assert.Equal(all.AllGroupAddresses.Cast<GroupAddress>().OrderBy(g => g.Address).Select(g => string.Join(" | ", g.AddressString, g.Name, Who(g.AddressString, true), Who(g.AddressString, false))),
            Rows("links").Select(r => string.Join(" | ", r[..4])));
    }

    // ------------------------------------------------------------ names and places

    private static readonly Room Hall = new(1, "Hall", ["House"]), Bath = new(2, "Bath", ["House"]), Shower = new(3, "Shower", ["House", "Bath"]), Cabinet = new(4, "Cabinet", ["House"], true);

    private static ProjectNames Names(RoomFunction[]? functions = null, Dictionary<int, Room>? places = null, params string[] groups) => new()
    {
        Rooms = [Hall, Bath, Shower, Cabinet], Functions = functions ?? [], Places = places ?? new() { [1] = Hall, [2] = Cabinet },
        // 0/0/1 and the next ones.
        Groups = groups.Select((g, i) => (Name: g, Address: (ushort)(i + 1))).ToDictionary(g => g.Address, g => new GroupName($"0/0/{g.Address}", g.Name, default)),
    };

    private static ThingPicture Thing(Look look, string name, params ushort[][] objects) =>
        new("A", name, "Channel A", look, [.. objects.Select((a, i) => new ObjectPicture(i + 1, $"Object {i + 1}", new(1, 1), a, "CWT", [0], look == Look.Button, false))]);
    private static DevicePicture Device(int id, params ThingPicture[] things) => new(id, id, [0, 0xFA, 0, 0, 0, (byte)id], 0x1101, false, true, false, null, Difference.None, true, things);

    [Fact]
    public void A_lamp_is_where_a_room_has_a_function_for_it_and_else_where_its_button_is()
    {
        var (button, lamp) = (Thing(Look.Button, "", [1]), Thing(Look.Lamp, "", [1, 5], [2]));
        DevicePicture[] all = [Device(1, button), Device(2, lamp)];
        Assert.Equal(Hall, new Places(Names(), all).RoomOf(2, lamp));
        // A room within a room is the better one.
        var functions = new[] { new RoomFunction("Bath light", Bath, [1, 2]), new RoomFunction("Shower light", Shower, [1, 2]) };
        Assert.Equal((Shower, "Shower light"), (new Places(Names(functions), all).RoomOf(2, lamp), new Places(Names(functions), all).NameOf(lamp)));
        // Button and function know nothing of it: it is where its device is.
        Assert.Equal(Cabinet, new Places(Names(), [Device(2, lamp)]).RoomOf(2, lamp));
        Assert.Null(new Places(Names(places: []), [Device(2, lamp)]).RoomOf(2, lamp));
    }

    [Fact]
    public void The_address_that_an_object_sends_to_counts_more_than_the_others()
    {
        // 0/0/9 is for the whole house and has a function of its own.
        RoomFunction[] functions = [new("All off", Hall, [9]), new("Mirror", Bath, [1])];
        Assert.Equal(Bath, new Places(Names(functions), []).RoomOf(2, Thing(Look.Lamp, "", [1, 9])));
    }

    [Fact]
    public void A_button_is_where_its_device_is_but_not_in_a_cabinet()
    {
        var button = Thing(Look.Button, "", [1]);
        var functions = new[] { new RoomFunction("Bath light", Bath, [1]) };
        Assert.Equal((Hall, Bath, Cabinet), (new Places(Names(functions), []).RoomOf(1, button), new Places(Names(functions), []).RoomOf(2, button), new Places(Names(), []).RoomOf(2, button)));
    }

    [Theory]
    [InlineData("Ceiling", "Ceiling, on/off", "Ceiling, status")]
    [InlineData("Ceiling light", "Ceiling light on/off", "Ceiling light status")]
    [InlineData("Lamp 1", "Lamp 1 (on)", "Lamp 1 (state)")]
    // Half a word is none, and one or two letters are no name.
    [InlineData("Lamp", "Lamp 11", "Lamp 12")]
    [InlineData("On/off", "On/off", "State")]
    [InlineData("L1 on", "L1 on", "L1 state")]
    [InlineData("Ceiling", "Ceiling", "Ceiling status")]
    [InlineData("Ceiling", "Ceiling", "Ceiling")]
    public void What_all_names_begin_with_is_the_name(string expected, params string[] names) => Assert.Equal(expected, Places.Beginning(names));

    [Fact]
    public void A_name_that_somebody_gave_is_the_best_one()
    {
        var places = new Places(Names([], null, "Mirror, on/off", "Mirror, status", ""), []);
        Assert.Equal(["Lamp left", "Mirror", "Channel A", "Channel A"], new[] { Thing(Look.Lamp, "Lamp left", [1]), Thing(Look.Lamp, "", [1], [2]), Thing(Look.Lamp, "", [3]), Thing(Look.Lamp, "", []) }.Select(places.NameOf));
        Assert.Equal(["Mirror, status", "Object 2"], Thing(Look.Values, "", [2], [3]).Objects.Select(places.NameOf));
    }
}
