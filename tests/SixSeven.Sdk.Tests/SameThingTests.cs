using System.IO.Compression;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using Line = Knx.Ets.Sdk.Project.Line;

namespace SixSeven.Sdk.Tests;

/// <summary>Two people have the same thing in their hands. What each of them has done stays, and nothing is there twice.</summary>
public sealed class SameThingTests : SeveralPeople
{
    private const string Channels = "M-00FA_A-0001-10-ABCD_P-1_R-1", Delay = "M-00FA_A-0001-10-ABCD_P-2_R-2";

    /// <summary>How they come together: at the same moment, or one after the other.</summary>
    public static TheoryData<bool, int> Ways => new() { { true, 23 }, { false, 23 }, { true, 20 }, { false, 20 }, { true, 11 }, { false, 11 } };

    private (Someone A, Someone B) Two(int schema = 23)
    {
        Serve();
        var (a, b) = (Begin(model: schema == 23 ? null : Sample.Old(schema)), Attach());
        InOrder(a, b);
        return (a, b);
    }

    private static void Set(Someone s, int device, string parameter, string value) => s.File.Configuration(s.Device(device).Xml)!.Set([new(parameter, value)], true);
    private static string Values(Someone s, int device) => string.Join(' ', s.File.Configuration(s.Device(device).Xml)!.Values().OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key[^3..]}={v.Value}"));
    private static GroupAddress Address(Someone s, string name) => s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == name);
    private static ComObjectInstanceRef First(Someone s, int device) => s.Device(device).ComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
    private static string Links(Someone s, int device) => string.Join(", ", First(s, device).Links.Select(id => s.Model.Find(id)).Cast<GroupAddress>().Select(g => g.Name));

    // ------------------------------------------------------------ parameters

    [Theory, MemberData(nameof(Ways))]
    public void The_first_parameters_of_a_device(bool isAtOnce, int schema)
    {
        var (a, b) = Two(schema);
        Set(a, 0, Channels, "2");
        if (!isAtOnce) Same(a, b);
        Set(b, 0, Delay, "7");
        Same(a, b);
        Assert.Equal("R-1=2 R-2=7", Values(a, 0));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("R-2=7", Values(b, 0));
        a.File.History.Redo();
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal("R-1=2", Values(b, 0));
    }

    /// <summary>
    /// Two steps go back and come again, and between them somebody else has set another parameter of the same device. What follows
    /// from the parameters is worked out anew by the first of them then, and the second one has to go on from that.
    /// </summary>
    [Theory, InlineData(23), InlineData(20)]
    public void Steps_go_back_and_come_again_around_that_of_another(int schema)
    {
        var (a, b) = Two(schema);
        Set(a, 1, Channels, "1");
        Same(a, b);
        Set(b, 1, Delay, "7");
        Same(a, b);
        Set(a, 1, Channels, "2");
        Same(a, b);
        var history = a.File.History;
        var (first, last) = (history.Undoable[^2], history.Undoable[^1]);
        for (var i = 0; i < 3; i++)
        {
            history.UndoTo(first);
            Same(a, b);
            Assert.Equal("R-1=2 R-2=7", Values(b, 1));
            history.RedoTo(last);
            Same(a, b);
            Assert.Equal("R-1=2 R-2=7", Values(b, 1));
            history.Undo();
            Same(a, b);
            Assert.Equal("R-2=7", Values(b, 1));
            history.Redo();
            Same(a, b);
        }
    }

    /// <summary>The last value goes, and with it what is around the values. Somebody else has put another one there.</summary>
    [Theory, MemberData(nameof(Ways))]
    public void The_last_parameter_goes_and_another_one_comes(bool isAtOnce, int schema)
    {
        var (a, b) = Two(schema);
        Set(a, 1, Channels, "1");
        if (!isAtOnce) Same(a, b);
        Set(b, 1, Delay, "9");
        Same(a, b);
        Assert.Equal("R-2=9", Values(a, 1));
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal("", Values(a, 1));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("R-1=2", Values(b, 1));
    }

    [Fact]
    public void Both_set_the_same_parameter()
    {
        var (a, b) = Two();
        Set(a, 0, Delay, "7");
        Set(b, 0, Delay, "9");
        Same(a, b);
        Assert.Equal("R-2=9", Values(a, 0));
        // What was there before the last one was that of the other.
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal("R-2=7", Values(a, 0));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("", Values(b, 0));
    }

    // ------------------------------------------------------------ links

    [Theory, MemberData(nameof(Ways))]
    public void Both_link_the_same_object(bool isAtOnce, int schema)
    {
        var (a, b) = Two(schema);
        b.Group.GroupAddresses.Add("From Boris", 1);
        Same(a, b);
        First(a, 0).Link(Address(a, "Hall"));
        if (!isAtOnce) Same(a, b);
        First(b, 0).Link(Address(b, "From Boris"));
        Same(a, b);
        Assert.Equal("Kitchen, Everything off, Hall, From Boris", Links(a, 0));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("Kitchen, Everything off, From Boris", Links(b, 0));
        b.File.History.Undo();
        a.File.History.Redo();
        Same(a, b);
        Assert.Equal("Kitchen, Everything off, Hall", Links(b, 0));
    }

    [Theory, MemberData(nameof(Ways))]
    public void One_unlinks_and_the_other_links(bool isAtOnce, int schema)
    {
        var (a, b) = Two(schema);
        First(a, 0).Unlink(Address(a, "Kitchen"));
        if (!isAtOnce) Same(a, b);
        First(b, 0).Link(Address(b, "Hall"));
        Same(a, b);
        Assert.Equal("Everything off, Hall", Links(a, 0));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("Kitchen, Everything off, Hall", Links(b, 0));
    }

    /// <summary>Nothing is linked yet, so both make the first link.</summary>
    [Theory, MemberData(nameof(Ways))]
    public void Both_make_the_first_link(bool isAtOnce, int schema)
    {
        var (a, b) = Two(schema);
        First(a, 1).Link(Address(a, "Kitchen"));
        if (!isAtOnce) Same(a, b);
        First(b, 1).Link(Address(b, "Hall"));
        Same(a, b);
        Assert.Equal("Kitchen, Hall", Links(b, 1));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("Hall", Links(b, 1));
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal("", Links(a, 1));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void One_links_what_the_other_deletes(bool isLinkFirst)
    {
        var (a, b) = Two();
        // The one who is first is who has it in the log first.
        if (isLinkFirst) { First(a, 1).Link(Address(a, "Hall")); b.Delete(Address(b, "Hall")); }
        else { a.Delete(Address(a, "Hall")); First(b, 1).Link(Address(b, "Hall")); }
        Same(a, b);
        // Who links it needs it. But what is gone cannot be linked.
        Assert.Equal((isLinkFirst ? "Hall" : "", isLinkFirst), (Links(a, 1), a.Groups.Contains("Hall")));
        Assert.Contains(b.Heard, h => h.StartsWith(isLinkFirst ? "gone Delete: Group address 0/0/2 Hall is not deleted. Anna " : "gone Link group object: Group address 0/0/2 Hall no longer exists. Anna ", StringComparison.Ordinal));
        Assert.Empty(b.File.History.Undoable);
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal(("", true), (Links(a, 1), a.Groups.Contains("Hall")));
    }

    // ------------------------------------------------------------ devices

    private static Line Added(Someone s, string name) => (Line)s.All.Areas.Of<Area>().First().Lines.Add(name, 1).Single();
    private static Line LineOf(Someone s, string name) => s.All.Areas.Of<Area>().SelectMany(x => x.Lines.Of<Line>()).Single(l => l.Name == name);

    [Theory, InlineData(true), InlineData(false)]
    public void One_moves_a_device_and_the_other_works_with_it(bool isMoveFirst)
    {
        var (a, b) = Two();
        Added(a, "Cellar");
        // Its address is taken there, so it gets another one.
        LineOf(a, "Cellar").Link([a.Device(0)]);
        LineOf(a, "Cellar").AllDevicesInLine.Of<Device>().Single().Address = 2;
        Same(a, b);
        const string id = "P-0001-0_DI-2";
        void Move() => LineOf(a, "Cellar").Link([(Device)a.Model.Find(id)!]);
        var device = (Device)b.Model.Find(id)!;
        void Work()
        {
            device.Name = "From Boris";
            b.File.Configuration(device.Xml)!.Set([new(Delay, "9")], true);
            device.ComObjectInstanceRefs.Of<ComObjectInstanceRef>().ElementAt(1).Link(Address(b, "Kitchen"));
        }
        if (isMoveFirst) { Move(); Work(); } else { Work(); Move(); }
        Same(a, b);
        var there = (Device)a.Model.Find(id)!;
        Assert.Equal(("From Boris", "Cellar", 2), (there.Name, there.Line.Name, there.ComObjectInstanceRefs.Of<ComObjectInstanceRef>().ElementAt(1).Links.Count));
        Assert.Equal("9", a.File.Configuration(there.Xml)!.Values()[Delay]);
        // It is still the same for who has it open.
        Assert.Same(device, b.Model.Find(id));
        b.File.History.UndoTo(b.File.History.Undoable[0]);
        Same(a, b);
        Assert.Equal(("Two channels", "Cellar"), (there.Name, there.Line.Name));
    }

    [Fact]
    public void Both_move_a_device_into_another_line()
    {
        var (a, b) = Two();
        Added(a, "Cellar");
        Added(a, "Roof");
        Same(a, b);
        LineOf(a, "Cellar").Link([a.Device(0)]);
        LineOf(b, "Roof").Link([b.Device(0)]);
        Same(a, b);
        Assert.Equal("Roof", ((Device)a.Model.Find("P-0001-0_DI-1")!).Line.Name);
        Assert.Equal(2, a.All.AllDevices.Count);
    }

    [Theory, MemberData(nameof(Ways))]
    public void Both_put_a_device_into_a_room(bool isAtOnce, int schema)
    {
        var (a, b) = Two(schema);
        BuildingPart Room(Someone s, string name) => s.All.Buildings.Of<BuildingPart>().Single(p => p.Name == name);
        a.All.Buildings.Add("Garage", BuildingPartType.Building);
        a.All.Buildings.Add("Shed", BuildingPartType.Building);
        Same(a, b);
        Room(a, "Garage").Link(a.Device(1));
        if (!isAtOnce) Same(a, b);
        Room(b, "Shed").Link(b.Device(1));
        Same(a, b);
        Assert.Equal((0, 1), (Room(a, "Garage").Devices.Count, Room(a, "Shed").Devices.Count));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal((0, 1), (Room(a, "Garage").Devices.Count, Room(a, "Shed").Devices.Count));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void One_puts_a_device_into_a_room_that_the_other_deletes(bool isDeviceFirst)
    {
        var (a, b) = Two();
        if (isDeviceFirst) { a.All.Buildings.Of<BuildingPart>().First().Link(a.Device(1)); b.Delete(b.Device(1)); }
        else { a.Delete(a.Device(1)); b.All.Buildings.Of<BuildingPart>().First().Link(b.Device(1)); }
        Same(a, b);
        Assert.Equal(isDeviceFirst ? (1, 2) : (0, 1), (a.All.Buildings.Of<BuildingPart>().First().Devices.Count, a.All.AllDevices.Count));
    }

    /// <summary>The address was deleted while the device was not there, so the step knows of no links.</summary>
    /// <summary>
    /// One takes something out of a place and deletes the place, all in one step. The place where it should go has been deleted by the
    /// other one. It has to stay where it is, and so the old place stays too. Else it would go with that.
    /// </summary>
    [Theory, InlineData("line"), InlineData("area"), InlineData("house"), InlineData("group")]
    public void Nothing_goes_with_the_place_that_it_should_have_left(string what)
    {
        var (a, b) = Two();
        Area Of(Someone s, string name) => s.All.Areas.Of<Area>().Single(x => x.Name == name);
        Line In(Someone s, string area, string name) => Of(s, area).Lines.Of<Line>().Single(x => x.Name == name);
        BuildingPart House(Someone s, string name) => s.All.Buildings.Of<BuildingPart>().Single(x => x.Name == name);
        GroupRange Group(Someone s, string name) => s.All.GroupRanges.At<GroupRange>(0).GroupRanges.Of<GroupRange>().Single(x => x.Name == name);
        foreach (var name in new[] { "Old", "New" })
        {
            a.All.Areas.Add(name, 1).Single().Lines.Add(name, 1);
            a.All.Buildings.Add(name, BuildingPartType.Building);
            a.All.GroupRanges.At<GroupRange>(0).GroupRanges.Add(name, 1);
        }
        In(a, "Old", "Old").Link([a.Device(0)]);
        House(a, "Old").BuildingParts.Add("Room", BuildingPartType.Room);
        Group(a, "Old").Move(Address(a, "Hall"), AddressAllocations.FirstFree);
        Same(a, b);
        void Leave(DomObject old, Action move) => old.Edit("Several", () => { move(); b.Model.Remove([old.Xml]); });
        // Anna is faster.
        a.Delete(what switch { "line" => In(a, "New", "New"), "area" => Of(a, "New"), "house" => House(a, "New"), _ => Group(a, "New") });
        switch (what)
        {
            case "line": Leave(In(b, "Old", "Old"), () => In(b, "New", "New").Link([(Device)b.Model.Find("P-0001-0_DI-1")!])); break;
            case "area": Leave(Of(b, "Old"), () => Of(b, "New").Move(In(b, "Old", "Old"), AddressAllocations.FirstFree)); break;
            case "house": Leave(House(b, "Old"), () => House(b, "New").Move(House(b, "Old").BuildingParts.Of<BuildingPart>().Single())); break;
            default: Leave(Group(b, "Old"), () => Group(b, "New").Move(Address(b, "Hall"), AddressAllocations.FirstFree)); break;
        }
        Same(a, b);
        var stays = what switch
        {
            "line" => $"{((Device)a.Model.Find("P-0001-0_DI-1")!).Line.Name}: {In(a, "Old", "Old").Devices.Count}",
            "area" => $"{((Device)a.Model.Find("P-0001-0_DI-1")!).Line.Area.Name}: {Of(a, "Old").Lines.Count}",
            "house" => $"{House(a, "Old").Name}: {House(a, "Old").BuildingParts.Count}",
            _ => $"{Address(a, "Hall").GroupRange.Name}: {Group(a, "Old").GroupAddresses.Count}",
        };
        Assert.Equal("Old: 1", stays);
        Assert.Contains(b.Heard, h => h.Contains("is not deleted, it contains", StringComparison.Ordinal));
        // Nobody has worked on them since, so it can be done again.
        a.File.History.Undo();
        Same(a, b);
        b.Delete(what switch { "line" => In(b, "Old", "Old"), "area" => Of(b, "Old"), "house" => House(b, "Old"), _ => Group(b, "Old") });
        Same(a, b);
    }

    [Fact]
    public void What_goes_again_leaves_no_link()
    {
        var (a, b) = Two();
        a.Delete(a.Device(0));
        a.Delete(Address(a, "Everything off"));
        a.File.History.UndoTo(a.File.History.Undoable[0]);
        Same(a, b);
        b.Device(0).Name = "From Boris";
        Same(a, b);
        a.File.History.RedoTo(a.File.History.Redoable[0]);
        Same(a, b);
        Assert.Equal(("From Boris", "Kitchen", false), (b.Device(0).Name, Links(b, 0), b.Groups.Contains("Everything off")));
    }

    /// <summary>Somebody has worked on what the other takes back, and has taken that back too. Then nothing is in the way.</summary>
    [Fact]
    public void What_was_only_tried_is_not_in_the_way()
    {
        var (a, b) = Two();
        Added(a, "Cellar");
        a.Group.GroupAddresses.Add("New", 1);
        Same(a, b);
        LineOf(b, "Cellar").Link([b.Device(0)]);
        First(b, 1).Link(Address(b, "New"));
        Same(a, b);
        b.File.History.UndoTo(b.File.History.Undoable[0]);
        Same(a, b);
        a.File.History.UndoTo(a.File.History.Undoable[0]);
        Same(a, b);
        Assert.Equal((1, false), (b.All.Areas.Of<Area>().First().Lines.Count, b.Groups.Contains("New")));
        // And it does not go into a line that is not there.
        b.File.History.RedoTo(b.File.History.Redoable[0]);
        Same(a, b);
        Assert.Equal("Living", b.Device(0).Line.Name);
        Assert.Equal("", Links(b, 1));
    }

    // ------------------------------------------------------------ the same address

    [Fact]
    public void Both_take_the_same_address()
    {
        var (a, b) = Two();
        foreach (var s in new[] { a, b })
        {
            var who = s == a ? "Anna" : "Boris";
            s.All.Areas.Add($"Area of {who}", 1);
            Added(s, $"Line of {who}");
            s.All.AllDevices.Copy([s.Device(0)], 1).Single().Name = $"Device of {who}";
            s.Group.GroupAddresses.Add($"Address of {who}", 1);
            var main = s.All.GroupRanges.Add($"Main group of {who}", 1).Single();
            main.GroupRanges.Add("Middle group", 1).Single().GroupAddresses.Add($"Address in the group of {who}", 1);
            s.All.GroupRanges.At<GroupRange>(0).GroupRanges.Add($"Middle group of {who}", 1);
        }
        Same(a, b);
        // Whoever comes second hears what is called otherwise now. It is the earlier number that was in use, not the new one.
        void Heard(string text) => Assert.Contains(b.Heard, h => h.Contains(text, StringComparison.Ordinal));
        Heard("Device 1.1.3 Switch 2-fold is now Device 1.1.4 Switch 2-fold. The previous address is already in use.");
        Heard("Line 1.2 Line of Boris is now Line 1.3 Line of Boris. The previous number is already in use.");
        Heard("Group address 0/0/3 Address of Boris is now Group address 0/0/4 Address of Boris. The previous address is already in use.");
        Assert.Equal(["1 Ground floor", "2 Area of Anna", "3 Area of Boris"], a.All.Areas.Of<Area>().Select(x => $"{x}"));
        Assert.Equal(["1.1 Living", "1.2 Line of Anna", "1.3 Line of Boris"], a.All.Areas.Of<Area>().First().Lines.Of<Line>().Select(x => $"{x}"));
        Assert.Equal(["1.1.3 Device of Anna", "1.1.4 Device of Boris"], a.All.AllDevices.Of<Device>().Select(d => $"{d}").Where(d => d.Contains(" of ", StringComparison.Ordinal)));
        Assert.Equal(["0/0/3 Address of Anna", "0/0/4 Address of Boris", "1/0/0 Address in the group of Anna", "3/0/0 Address in the group of Boris"],
            a.All.AllGroupAddresses.Of<GroupAddress>().Select(g => $"{g}").Where(g => g.Contains(" of ", StringComparison.Ordinal)).Order());
        Assert.Equal(["0 Light", "1 Main group of Anna", "2 Central", "3 Main group of Boris"], a.All.GroupRanges.Of<GroupRange>().Select(r => $"{r}").Order());
        Assert.Equal(["0 Switching", "1 Middle group of Anna", "2 Middle group of Boris"], a.All.GroupRanges.At<GroupRange>(0).GroupRanges.Of<GroupRange>().Select(r => $"{r}").Order());
        // Taken back, all of it is gone.
        b.File.History.UndoTo(b.File.History.Undoable[0]);
        a.File.History.UndoTo(a.File.History.Undoable[0]);
        Same(a, b);
        Assert.Equal((1, 2, 3), (a.All.Areas.Count, a.All.AllDevices.Count, a.All.AllGroupAddresses.Count));
    }

    /// <summary>Boris gives an address that Anna's thing has got at the same moment. His own keeps the one that it had.</summary>
    [Fact]
    public void Another_address_that_is_taken_now()
    {
        var (a, b) = Two();
        a.All.AllDevices.Copy([a.Device(0)], 1).Single().Name = "New";
        b.Device(1).Address = 3;
        a.Group.GroupAddresses.Add("New", 1);
        Address(b, "Hall").Address = 3;
        Same(a, b);
        Assert.Equal(["1.1.1 Switch 2-fold", "1.1.2 Two channels", "1.1.3 New"], a.All.AllDevices.Of<Device>().Select(d => $"{d}").Order());
        Assert.Equal(["0/0/1 Kitchen", "0/0/2 Hall", "0/0/3 New", "2/1/1 Everything off"], a.All.AllGroupAddresses.Of<GroupAddress>().Select(d => $"{d}").Order());
    }

    /// <summary>Something comes back, and somebody else has its address now.</summary>
    [Fact]
    public void An_address_was_given_away_in_the_meantime()
    {
        var (a, b) = Two();
        a.Delete(a.Device(1));
        a.Delete(Address(a, "Hall"));
        Same(a, b);
        b.All.AllDevices.Copy([b.Device(0)], 1).Single().Name = "New";
        b.Group.GroupAddresses.Add("New", 1);
        Same(a, b);
        a.File.History.UndoTo(a.File.History.Undoable[0]);
        Same(a, b);
        Assert.Equal(["1.1.1 Switch 2-fold", "1.1.2 New", "1.1.3 Two channels"], b.All.AllDevices.Of<Device>().Select(d => $"{d}").Order());
        Assert.Equal(["0/0/1 Kitchen", "0/0/2 New", "0/0/3 Hall", "2/1/1 Everything off"], b.All.AllGroupAddresses.Of<GroupAddress>().Select(d => $"{d}").Order());
    }

    // ------------------------------------------------------------ products

    private static KnxArchive Products(string hardware = "1", string program = "0001-10-ABCD") => Sample.Products(hardware, program);
    private static Device Add(Someone s, KnxArchive from) => Sample.Add(s.Model, from, s.All.Areas.Of<Area>().ElementAt(1).Lines.Of<Line>().First());

    private static IEnumerable<string> Things(Someone s) => s.All.AllDevices.Of<Device>().Select(d => $"{d.Address} {d.Product?.Text} {d.Hardware2Program?.ApplicationProgram?.Name}").Order();

    /// <summary>The project has no products yet.</summary>
    [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public void Both_bring_in_products(bool isSame, bool isAtOnce)
    {
        using var master = Products();
        using var other = isSame ? Products() : Products("2", "0002-10-ABCD");
        Serve();
        var (a, b) = (Begin(model: new Model(KnxProject.Create("My house", master.Read("knx_master.xml")!)) { Language = new("en-US") }), Attach());
        InOrder(a, b);
        Add(a, master);
        if (!isAtOnce) Same(a, b);
        Add(b, other);
        Same(a, b);
        string[] all = isSame ? ["1 Switch 1 Switch 1", "2 Switch 1 Switch 1"] : ["1 Switch 1 Switch 1", "2 Switch 2 Switch 2"];
        Assert.Equal(all, Things(a));
        Assert.Equal(all, Things(b));
        // Hers goes, and his has all that it needs.
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal(all[1..], Things(b));
        a.File.History.Redo();
        Same(a, b);
        Assert.Equal(all, Things(b));
        a.File.History.Undo();
        b.File.History.Undo();
        Same(a, b);
        Assert.Empty(Things(b));
        a.File.History.Redo();
        b.File.History.Redo();
        Same(a, b);
        Assert.Equal(all, Things(a));
    }

    /// <summary>Alone, all goes back and comes again as it was: the second product was written into the file that the first one had brought.</summary>
    [Fact]
    public void Products_come_again_in_a_project_of_ones_own()
    {
        using var master = Products();
        var own = new Model(KnxProject.Create("My house", master.Read("knx_master.xml")!)) { Language = new("en-US") };
        var (history, all) = (own.File.History, own.Project.DefaultInstallation);
        string[] Now() => [.. all.AllDevices.Of<Device>().Select(d => $"{d.Address} {d.Product?.Text} {d.Hardware2Program?.ApplicationProgram?.Name}").Order()];
        var stages = new List<(string[] Things, string Contents)> { (Now(), Whims.Contents(own.File)) };
        foreach (var (hardware, program) in new[] { ("1", "0001-10-ABCD"), ("2", "0002-10-ABCD"), ("3", "0003-10-ABCD") })
        {
            using var from = Products(hardware, program);
            Sample.Add(own, from, all.Areas.Of<Area>().ElementAt(1).Lines.Of<Line>().First());
            stages.Add((Now(), Whims.Contents(own.File)));
        }
        Assert.Equal(["1 Switch 1 Switch 1", "2 Switch 2 Switch 2", "3 Switch 3 Switch 3"], Now());
        for (var turn = 0; turn < 2; turn++)
        {
            for (var i = 2; i >= 0; i--) { history.Undo(); Assert.Equal(stages[i].Things, Now()); }
            for (var i = 1; i <= 3; i++)
            {
                history.Redo();
                Assert.Equal(stages[i].Things, Now());
                Assert.Equal(stages[i].Contents, Whims.Contents(own.File));
                Assert.Empty(Whims.Twice(own.File));
            }
        }
    }

    [Fact]
    public void A_copy_of_somebody_else_keeps_its_product()
    {
        using var master = Products();
        Serve();
        var (a, b) = (Begin(model: new Model(KnxProject.Create("My house", master.Read("knx_master.xml")!)) { Language = new("en-US") }), Attach());
        Add(a, master);
        Same(a, b);
        b.All.AllDevices.Copy([b.Device(0)], 1);
        Same(a, b);
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal(["2 Switch 1 Switch 1"], Things(a));
    }
}
