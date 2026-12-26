using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

// The steps of the quick menu that ask one more question: which product, which name, which group address, which room.
public sealed partial class WindowTests
{
    /// <summary>Opens the quick menu, takes the line with this name, and gives the lines of the step that follows.</summary>
    private string[] StepTo(string name)
    {
        if (!QuickNow.IsOpen) Press(32, true);
        Press(A, true);
        Type(name.TrimEnd('…'));
        Assert.Equal(name, ChosenOf(QuickNow));
        Press(EnterKey);
        Settle();
        return LinesOf(QuickNow);
    }

    /// <summary>Types something into the step that is open.</summary>
    private string[] Now(string text)
    {
        Press(A, true);
        if (text.Length > 0) Type(text); else Press(Delete);
        return LinesOf(QuickNow);
    }

    /// <summary>Takes the chosen line, or stays with Ctrl.</summary>
    private void Take(bool stays = false)
    {
        if (stays) Chord(EnterKey, ControlKey); else Press(EnterKey);
        Settle();
        Assert.Equal(stays, QuickNow.IsOpen);
    }

    /// <summary>Goes down to a line.</summary>
    private void GoTo(string line)
    {
        for (var i = 0; i < 40 && ChosenOf(QuickNow) != line; i++) Press(DownKey);
        Assert.Equal(line, ChosenOf(QuickNow));
    }

    private void CloseQuick()
    {
        for (var i = 0; i < 9 && QuickNow.IsOpen; i++) Press(EscapeKey);
        Assert.False(QuickNow.IsOpen);
    }

    /// <summary>A line of the step that is open: its details, its note, and why it cannot be chosen.</summary>
    private (string? Details, string? Note, string? Off) Told(string name)
    {
        QuickNow.Finish();
        var line = QuickNow.Rows.First(r => !r.IsHead && r.Line!.Name == name).Line!;
        return (line.Details, line.Note, line.Off);
    }

    private Installation Site => _window.Model!.Project.DefaultInstallation;
    private string[] AddressesOfDevices => [.. Site.AllDevices.Of<Device>().Select(d => d.IndividualAddressString).Order(StringComparer.Ordinal)];
    private Device DeviceAt(string address) => Site.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == address);
    private GroupAddress GroupAt(string address) => Site.AllGroupAddresses.Of<GroupAddress>().Single(g => g.AddressString == address);
    private IEnumerable<BuildingPart> AllParts
    {
        get
        {
            return Site.Buildings.Of<BuildingPart>().SelectMany(In);
            static IEnumerable<BuildingPart> In(BuildingPart b) => b.BuildingParts.Of<BuildingPart>().SelectMany(In).Prepend(b);
        }
    }
    private BuildingPart RoomOf(string name) => AllParts.Single(b => b.Name == name);
    private void Undo() { _window.Model!.File.History.Undo(); Settle(); }

    /// <summary>Closes the project and saves nothing.</summary>
    private void Drop()
    {
        Portable.Windows.HiddenHost.Answer = text => text.StartsWith("Save the changes", StringComparison.Ordinal) ? 7 : 1;
        try { Assert.True(_window.CloseProject()); Settle(); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
    }

    // ------------------------------------------------------------ devices

    [Theory]
    [InlineData("3x switch", 3, "switch")]
    [InlineData("3 x switch", 3, "switch")]
    [InlineData(" 12x  dimmer 4-fold", 12, "dimmer 4-fold")]
    [InlineData("3x", 3, "")]
    [InlineData("2× relay", 2, "relay")]
    // The key for x writes this one on a Russian keyboard.
    [InlineData("3х реле", 3, "реле")]
    // These are names.
    [InlineData("8x16a", 1, "8x16a")]
    [InlineData("0x switch", 1, "0x switch")]
    [InlineData("switch 3x", 1, "switch 3x")]
    [InlineData("12345x switch", 1, "12345x switch")]
    public void Several_things_are_asked_for_with_a_number(string typed, int count, string rest) => Assert.Equal((count, rest), ProjectView.Several(typed));

    [Fact]
    public void Quick_adds_devices_of_a_product() => With(() =>
    {
        var m = Open();
        Select("1.1  ");
        // First come the products that the project has, and then all others.
        Assert.Equal(["In this project:", "*Switch 2-fold"], StepTo("Add device…"));
        Assert.Contains("Add device to 1.1 Living", Text);
        Assert.Equal(("Test maker · SW2 · 0001 V1.0", "2 devices", null), Told("Switch 2-fold"));
        // One sees the address before the device is there.
        Assert.StartsWith("Enter  add as 1.1.3 ", QuickNow.Keys);
        Take();
        Assert.Equal(["1.1.1", "1.1.2", "1.1.3"], AddressesOfDevices);
        // It is chosen now, so its parameters can be edited at once.
        Assert.Equal(DeviceAt("1.1.3"), Assert.Single(_window.Selection));
        Undo();
        Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);

        Select("1.1  ");
        StepTo("Add device…");
        Assert.Equal(["In this project:", "*Switch 2-fold"], Now("3x sw2"));
        Assert.StartsWith("Enter  add 3, from 1.1.3 ", QuickNow.Keys);
        Take();
        Assert.Equal(["1.1.1", "1.1.2", "1.1.3", "1.1.4", "1.1.5"], AddressesOfDevices);
        // All three are one step.
        Undo();
        Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);

        // With Ctrl it stays, and the next one gets the next address.
        Select("1.1  ");
        StepTo("Add device…");
        Take(stays: true);
        Assert.StartsWith("Enter  add as 1.1.4 ", QuickNow.Keys);
        Take(stays: true);
        Assert.Equal(["1.1.1", "1.1.2", "1.1.3", "1.1.4"], AddressesOfDevices);
        // Nothing fits: the makers give more products away.
        Assert.Equal(["Nothing fits “zzz”:", "Products:", "*Add product databases…"], Now("zzz"));
        CloseQuick();
        Assert.Equal(2, m.File.History.Undoable.Count);
    });

    [Fact]
    public void Quick_adds_a_device_somewhere_else() => With(() =>
    {
        Open();
        Select("1.1  ");
        StepTo("Add device…");
        // A room is found here too. Then the product is asked for this room.
        Assert.Equal(["Somewhere else:", "*Kitchen"], Now("kitchen"));
        Press(EnterKey);
        Assert.Contains("Add device to Kitchen (1.1)", Text);
        Take();
        Assert.Equal("Kitchen", DeviceAt("1.1.3").Building?.Name);
        // The other way round: the product first, and then the place.
        ToTheLine();
        StepTo("Add device…");
        Now("2x sw");
        Press(TabKey);
        Settle();
        Assert.Equal(["Product:", "*Add 2 to 1.1 Living", "Show it in the catalog", "Add 2 somewhere else:", "House", "Kitchen"], LinesOf(QuickNow));
        Assert.Equal("as 1.1.4 and so on", Told("Add 2 to 1.1 Living").Details);
        GoTo("House");
        Take();
        Assert.Equal("House", DeviceAt("1.1.4").Building?.Name);
        Assert.Equal("House", DeviceAt("1.1.5").Building?.Name);
        // In the first step the products are found as well, and Enter tells where they go to.
        ToTheLine();
        Look("fold");
        Assert.Contains("Catalog:", LinesOf(QuickNow));
        GoTo("Switch 2-fold");
        Assert.StartsWith("↑ ↓  choose     Enter  add to 1.1 Living ", QuickNow.Keys);
        Take();
        Assert.Equal(6, AddressesOfDevices.Length);
        // The new device is chosen in the table then, and the tree has the line all the time.
        void ToTheLine() { Assert.True(_window.GoTo(Site.Areas.Of<Area>().First().Lines.Of<Line>().First())); Settle(); Assert.IsType<Line>(Assert.Single(_window.Selection)); }
    });

    [Fact]
    public void Quick_adds_a_device_with_the_address_that_was_typed() => With(() =>
    {
        Open();
        Select("Buildings");
        Assert.Equal(["New:", "*Add device 1.1.7"], Look("1.1.7 switch"));
        Assert.Equal("to 1.1  Living", Told("Add device 1.1.7").Details);
        Press(EnterKey);
        Settle();
        // The rest of the text looks for the product. It is marked, so the next letter begins anew.
        Assert.Equal("switch", ((TextBox)QuickNow.Field!).Text);
        Assert.Equal(["In this project:", "*Switch 2-fold"], LinesOf(QuickNow));
        Assert.StartsWith("Enter  add as 1.1.7 ", QuickNow.Keys);
        Take(stays: true);
        // The next one follows it, though 1.1.3 is free.
        Assert.StartsWith("Enter  add as 1.1.8 ", QuickNow.Keys);
        CloseQuick();
        Assert.Equal(["1.1.1", "1.1.2", "1.1.7"], AddressesOfDevices);
        // An address that is in use leads to the device that has it.
        Assert.Equal(["Devices:", "*1.1.2  Two channels"], Look("1.1.2"));
        CloseQuick();
    });

    [Fact]
    public void Quick_adds_a_line_where_there_is_none_for_a_device() => With(() =>
    {
        var m = Open();
        Workbench.Delete([.. Site.Areas.Of<Area>()]);
        Settle();
        Select("Topology");
        Assert.Equal(["*The project has no line for a device yet"], StepTo("Add device…"));
        Press(EnterKey);
        Settle();
        // An area comes with it.
        Assert.Contains(LinesOf(QuickNow), l => l.StartsWith("*New line", StringComparison.Ordinal));
        Now("1.2 Garden");
        Take();
        Assert.Equal("1.2", Assert.Single(Site.Areas.Of<Area>().Single().Lines.Of<Line>()).AddressString);
    });

    // ------------------------------------------------------------ new things with a name

    [Fact]
    public void Quick_adds_things_by_their_names() => With(() =>
    {
        var m = Open();
        void Add(string where, string what, string typed, string line, Func<string> made, string result)
        {
            Select(where);
            StepTo(what);
            Assert.Contains("*" + line, Now(typed));
            Take();
            Assert.Equal(result, made());
            Undo();
        }
        string Names<T>(IEnumerable<T> all, Func<T, string> name) => string.Join(", ", all.Select(name));
        Add("Topology", "Add area…", "Garden", "New area “Garden”", () => Names(Site.Areas.Of<Area>(), a => $"{a.Address} {a.Name}"), "1 Ground floor, 2 Garden");
        Add("Topology", "Add area…", "2x Garden", "2 new areas “Garden”", () => Names(Site.Areas.Of<Area>(), a => $"{a.Address} {a.Name}"), "1 Ground floor, 2 Garden 1, 3 Garden 2");
        Add("1  Ground", "Add line…", "Garden", "New line “Garden”", () => Names(Site.Areas.Of<Area>().Single().Lines.Of<Line>(), l => $"{l.AddressString} {l.Name} {l.MediumType.Text}"), "1.1 Living Twisted Pair, 1.2 Garden Twisted Pair");
        Add("Group addresses", "Add main group…", "Blinds", "New main group “Blinds”", () => Names(Site.GroupRanges.Of<GroupRange>(), r => $"{r.RangeStart >> 11} {r.Name}"), "0 Light, 2 Central, 1 Blinds");
        Add("0  Light", "Add middle group…", "Dimming", "New middle group “Dimming”", () => Names(Site.GroupRanges.Of<GroupRange>().First().GroupRanges.Of<GroupRange>(), r => $"{r.RangeStart >> 8 & 7} {r.Name}"), "0 Switching, 1 Dimming");
        Add("0/0  Switching", "Add group addresses…", "3x Garden", "3 new group addresses “Garden”", () => Names(Site.AllGroupAddresses.Of<GroupAddress>().Where(g => g.Name.StartsWith("Garden", StringComparison.Ordinal)), g => $"{g.AddressString} {g.Name}"), "0/0/3 Garden, 0/0/4 Garden 1, 0/0/5 Garden 2");
        Add("House", "Add part of a building…", "Cellar", "New floor “Cellar”", () => Names(AllParts, b => $"{b.Name} {b.Type}"), "House Building, Kitchen Room, Cellar Floor");
        Add("Kitchen", "Add function…", "Ceiling light", "New function “Ceiling light”", () => Names(RoomOf("Kitchen").BuildingFunctions.Of<BuildingFunction>(), f => f.Name), "Ceiling light");
        Add("Trades", "Add trade…", "Electric", "New trade “Electric”", () => Names(Site.Trades.Of<Trade>(), t => t.Name), "Electric");
        Assert.Empty(m.File.History.Undoable);
        // What is made is shown.
        Select("Topology");
        StepTo("Add area…");
        Now("Garden");
        Take();
        Assert.Equal("Garden", Assert.IsType<Area>(Assert.Single(_window.Selection)).Name);
    });

    [Fact]
    public void Quick_adds_things_at_a_typed_address() => With(() =>
    {
        var m = Open();
        // In the step that is for them.
        Select("1  Ground");
        StepTo("Add line…");
        Assert.Contains("*New line 1.7 “Garden”", Now("1.7 Garden"));
        Assert.Equal("in 1  Ground floor", Told("New line 1.7 “Garden”").Details);
        Now("1.1 Garden");
        Assert.Equal("It is in use: 1.1  Living", Told("1.1").Off);
        Now("3.2 Attic");
        Assert.Equal("with a new area for it", Told("New line 3.2 “Attic”").Details);
        Take();
        Assert.Equal("3.2", Site.Areas.Of<Area>().Single(a => a.Address == 3).Lines.Of<Line>().Single().AddressString);
        Undo();
        Assert.Single(Site.Areas.Of<Area>());
        // And in the first step, for whoever knows the address.
        Assert.Equal(["New:", "*New group address 0/0/9 “Garden, path”"], Look("0/0/9 Garden, path"));
        Take(stays: true);
        Assert.Equal("Garden, path", GroupAt("0/0/9").Name);
        CloseQuick();
        Assert.Contains("*New group address 4/2/7 “Pump”", Look("4/2/7 Pump"));
        Assert.Equal("with a new group for it", Told("New group address 4/2/7 “Pump”").Details);
        Take();
        Assert.Equal("Pump", GroupAt("4/2/7").Name);
        Undo();
        // What may be the beginning of a longer address comes after what is found.
        Assert.Equal(["Main and middle groups:", "*0/0  Switching"], Look("0/0").Take(2));
        CloseQuick();
        Assert.Contains("New middle group 0/3 “Blinds”", Look("0/3 Blinds").Select(l => l.TrimStart('*')));
        CloseQuick();
        Assert.Single(m.File.History.Undoable);
    });

    [Fact]
    public void Quick_adds_things_with_more_than_a_name() => With(() =>
    {
        Open();
        Select("0/0  Switching");
        StepTo("Add group addresses…");
        Assert.Equal(["New:", "*New group address 0/0/3 “Garden”", "More:", "With all questions…"], Now("Garden"));
        // To the right: the data type, another group, or the window with all that can be told.
        Press(TabKey);
        Settle();
        Assert.Contains("Somewhere else:", LinesOf(QuickNow));
        Assert.Contains("With all questions…", LinesOf(QuickNow));
        Now("5.001");
        Assert.StartsWith("5.001 ", ChosenOf(QuickNow));
        Take();
        Assert.Equal(("Garden", "DPST-5-1"), (GroupAt("0/0/3").Name, GroupAt("0/0/3").Read("DatapointType")));
        Select("0/0  Switching");
        StepTo("Add group addresses…");
        Now("2x Terrace");
        Press(TabKey);
        Settle();
        Now("all");
        GoTo("2/1  All");
        Take();
        Assert.Equal(["2/1/0 Terrace", "2/1/2 Terrace 1"], Site.AllGroupAddresses.Of<GroupAddress>().Where(g => g.Name.StartsWith("Terrace", StringComparison.Ordinal)).Select(g => $"{g.AddressString} {g.Name}"));
        // The window has what was typed so far.
        Select("0/0  Switching");
        StepTo("Add group addresses…");
        Now("4x Balcony");
        GoTo("With all questions…");
        InWindow<FormWindow>(() => Press(EnterKey), w =>
        {
            Assert.Equal(("Balcony", "4"), (((ValueLine)w.Form.Lines.First(l => l.Label == "Name")).Value, ((ValueLine)w.Form.Lines.First(l => l.Label == "Count")).Value));
            w.Close();
        });
        Assert.DoesNotContain(Site.AllGroupAddresses.Of<GroupAddress>(), g => g.Name.StartsWith("Balcony", StringComparison.Ordinal));
        // Why something cannot be added is told where it is chosen.
        Select("Group addresses");
        Press(32, true);
        Type("Add middle group");
        Assert.Equal(("Add middle group…", "Choose the main group first"), (ChosenOf(QuickNow), QuickNow.Chosen!.Line!.Off));
        CloseQuick();
        Select("1.1  ");
        StepTo("Add segment…");
        Now("3x Garden");
        Assert.Equal("Only one at a time", QuickNow.Rows.First(r => !r.IsHead).Line!.Off);
        CloseQuick();
    });

    [Fact]
    public void Quick_offers_to_make_what_it_does_not_find() => With(() =>
    {
        Open();
        Select("0/0  Switching");
        var lines = Look("Conservatory");
        Assert.Equal(["Nothing fits “Conservatory”:", "Elsewhere:"], lines.Where(l => l.EndsWith(':')).Take(2));
        GoTo("New group address 0/0/3 “Conservatory”");
        Take();
        Assert.Equal("Conservatory", GroupAt("0/0/3").Name);
        // What is chosen tells what can be new there.
        Select("House");
        Assert.Equal(["New floor “Winter garden”", "New function “Winter garden”"], Look("Winter garden").TakeLast(2));
        CloseQuick();
    });

    [Fact]
    public void Quick_closes_with_the_project() => With(() =>
    {
        // Each step that needs the project, while somebody closes it with the mouse.
        foreach (var (where, step) in new[] { ("0/0  Switching", "Add group addresses…"), ("1.1  ", "Add device…"), ("1.1.2", "Put into Room…"), ("1.1.2", "Move to…"), ("1.1.2", "Replace Device…"), ("0/0/1", "Link with…") })
        {
            Open();
            Select(where);
            StepTo(step);
            if (step.StartsWith("Add", StringComparison.Ordinal)) { Now(step == "Add device…" ? "sw" : "Garden"); Press(TabKey); Settle(); }
            Assert.True(QuickNow.IsOpen);
            Answer(true, () => Assert.True(_window.CloseProject()));
            Assert.False(QuickNow.IsOpen);
            // Without a project it goes on with what there is then.
            Press(32, true);
            Assert.Contains("New project…", LinesOf(QuickNow).Select(l => l.TrimStart('*')));
            CloseQuick();
        }
    });

    // ------------------------------------------------------------ links

    private ComObjectInstanceRef ObjectOf(string device, int number) => DeviceAt(device).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Single(o => o.Number == number);

    [Fact]
    public void Quick_links_a_group_object() => With(() =>
    {
        var m = Open();
        Select("1.1.2");
        Assert.True(_window.SelectRows([ObjectOf("1.1.2", 1)]));
        // An address of another size cannot be linked. It says so, and is not among the others.
        Site.AllGroupAddresses.Of<GroupAddress>().First(g => g.AddressString == "2/1/1").Element().SetAttributeValue("DatapointType", "DPST-5-1");
        m.File.History.Do("Address", () => Site.GroupRanges.Of<GroupRange>().First().GroupRanges.Of<GroupRange>().First().GroupAddresses.Add("Kitchen dimmer", 1));
        Settle();
        _window.Table.Focus();
        Press('L', true);
        Assert.Contains("Link 1: Channel A, Switch", Text);
        Assert.Equal(["New:", "*New group address 0/0/4 “Channel A, Switch”", "Group addresses:", "0/0/1  Kitchen", "0/0/2  Hall", "0/0/3  Kitchen dimmer"], LinesOf(QuickNow));
        Assert.Equal(["New:", "*New group address 0/0/4 “everything”", "Of another size:", "2/1/1  Everything off"], Now("everything"));
        Assert.Equal("1 byte, and here it is 1 bit", Told("2/1/1  Everything off").Off);
        // With Ctrl it stays: an object can have several addresses.
        Now("kitchen");
        Take(stays: true);
        Assert.Equal("0/0/1", Workbench.LinksOf(ObjectOf("1.1.2", 1)));
        Assert.Equal("It is linked already", Told("0/0/1  Kitchen").Off);
        // The next one after the last is what mostly follows, when no other object has it yet.
        Assert.DoesNotContain("Suggested:", Now(""));
        Now("hall");
        Take(stays: true);
        Assert.Equal(["Suggested:", "*0/0/3  Kitchen dimmer"], Now("").Take(2));
        // A new one with the name that was typed, in the group of the last one or in another.
        Now("Ceiling");
        Assert.Contains("*New group address 0/0/4 “Ceiling”", LinesOf(QuickNow));
        Press(TabKey);
        Settle();
        Assert.Equal(["*0/0  Switching", "2/1  All"], LinesOf(QuickNow));
        Assert.Equal("2/1/0", Told("2/1  All").Note);
        GoTo("2/1  All");
        Take();
        Assert.Equal("0/0/1, 0/0/2, 2/1/0", Workbench.LinksOf(ObjectOf("1.1.2", 1)));
        Assert.Equal("Ceiling", GroupAt("2/1/0").Name);
        // The object is still the chosen one, and the new address and its link are one step.
        Assert.Equal(ObjectOf("1.1.2", 1), Assert.Single(_window.Selection));
        Undo();
        Assert.Equal("0/0/1, 0/0/2", Workbench.LinksOf(ObjectOf("1.1.2", 1)));
        Assert.DoesNotContain(Site.AllGroupAddresses.Of<GroupAddress>(), g => g.Name == "Ceiling");
    });

    [Fact]
    public void Quick_suggests_the_address_that_an_object_is_for() => With(() =>
    {
        var m = Open();
        var switching = Site.GroupRanges.Of<GroupRange>().First().GroupRanges.Of<GroupRange>().First();
        switching.GroupAddresses.Add("Terrace, wall lamp", 1);
        switching.GroupAddresses.Add("Terrace, pump", 1);
        switching.GroupAddresses.Add("Attic", 1);
        var second = DeviceAt("1.1.2");
        second.Description = "terrace";
        Settle();
        Select("1.1.2");
        Assert.True(_window.SelectRows([ObjectOf("1.1.2", 1)]));
        _window.Table.Focus();
        Press('L', true);
        Assert.Equal(["Suggested:", "*0/0/3  Terrace, wall lamp", "0/0/4  Terrace, pump", "New:"], LinesOf(QuickNow).Take(4));
        CloseQuick();
        // The other way round: an address gets the objects of the devices that are where its name says.
        Select("0/0/4");
        Assert.Equal(["Suggested:", "*1.1.2  1: Channel A, Switch", "1.1.2  2: Channel B, Switch too", "Group objects:"], StepTo("Link with…").Take(4));
        Assert.Equal(("Two channels · terrace", "", null), Told("1.1.2  1: Channel A, Switch"));
        Take(stays: true);
        Assert.Equal("0/0/4", Workbench.LinksOf(ObjectOf("1.1.2", 1)));
        Assert.Equal(["Suggested:", "*1.1.2  2: Channel B, Switch too", "Group objects:"], LinesOf(QuickNow).Take(3));
        Assert.Contains("0/0/4 Terrace, pump linked with 1.1.2 Two channels, 1: Channel A, Switch", _window.Word.Text);
        CloseQuick();
        Assert.Equal(GroupAt("0/0/4"), Assert.Single(_window.Selection));
    });

    [Fact]
    public void Quick_links_several_objects_at_once() => With(() =>
    {
        Open();
        Select("1.1.2");
        Assert.True(_window.SelectRows([ObjectOf("1.1.2", 1), ObjectOf("1.1.2", 2)]));
        StepTo("Link with…");
        Assert.Contains("Link 2 group objects", Text);
        // One of them has it already, and the other one gets it.
        Now("hall");
        Assert.Null(Told("0/0/2  Hall").Off);
        Take();
        Assert.Equal(("0/0/2", "0/0/2"), (Workbench.LinksOf(ObjectOf("1.1.2", 1)), Workbench.LinksOf(ObjectOf("1.1.2", 2))));
        Assert.Equal(2, _window.Selection.Count);
    });

    // ------------------------------------------------------------ rooms and other places

    [Fact]
    public void Quick_puts_devices_into_rooms() => With(() =>
    {
        Open();
        Select("1.1.2");
        Assert.Equal(["Rooms and other parts of buildings:", "*Kitchen", "House"], StepTo("Put into Room…"));
        Take();
        Assert.Equal("Kitchen", DeviceAt("1.1.2").Building?.Name);
        Assert.Equal("1.1.2 Two channels: in Kitchen now", _window.Word.Text);
        // The device stays the chosen one, so the next question can follow.
        Assert.Equal(DeviceAt("1.1.2"), Assert.Single(_window.Selection));
        StepTo("Put into Room…");
        Assert.Equal("now", Told("Kitchen").Note);
        // A new room comes beside the one of now.
        Assert.Equal(["New:", "*New room “Bath”"], Now("Bath"));
        Assert.Equal("in House", Told("New room “Bath”").Details);
        Take();
        Assert.Equal(("Bath", BuildingPartType.Room, "House"), (DeviceAt("1.1.2").Building?.Name, DeviceAt("1.1.2").Building?.Type, DeviceAt("1.1.2").Building?.ParentBuildingPart?.Name));
        Undo();
        Assert.Equal("Kitchen", DeviceAt("1.1.2").Building?.Name);
        Assert.DoesNotContain(AllParts, b => b.Name == "Bath");
        // Or anywhere else.
        StepTo("Put into Room…");
        Now("Lamp store");
        Press(TabKey);
        Settle();
        Assert.Equal(["*House", "Kitchen"], LinesOf(QuickNow));
        GoTo("Kitchen");
        Take();
        Assert.Equal("Kitchen", RoomOf("Lamp store").ParentBuildingPart?.Name);
        // The rooms of before are the first ones.
        Select("1.1.1");
        Assert.Equal(["Used last:", "*Lamp store"], StepTo("Put into Room…").Take(2));
        // Out of it.
        GoTo("In no room");
        Take();
        Assert.Null(DeviceAt("1.1.1").Building);
        // Without a room there is nothing to take it out of.
        Assert.DoesNotContain("In no room", StepTo("Put into Room…"));
        CloseQuick();
    });

    [Fact]
    public void Quick_moves_things_to_another_place() => With(() =>
    {
        Open();
        Select("1.1.2");
        Assert.Equal(["There is no other place for it."], StepTo("Move to…"));
        CloseQuick();
        var line = Site.Areas.Of<Area>().First().Lines.Add("Garden", 1).First();
        Settle();
        // One sees the address before. The device keeps its number where it is free, and gets another one where it is not.
        Move("1.1.2", "1.2  Garden", "1.2.2");
        Assert.Equal("Two channels", DeviceAt("1.2.2").Name);
        Assert.Equal(DeviceAt("1.2.2"), Assert.Single(_window.Selection));
        Assert.Equal("1.2.2 Two channels: in 1.2 Garden now", _window.Word.Text);
        Undo();
        line.Workspace().Project.DefaultInstallation.AllDevices.Copy([DeviceAt("1.1.2")], line, 1);
        Settle();
        DeviceAt("1.2.1").Address = 2;
        Settle();
        Move("1.1.2", "1.2  Garden", "1.2.1");
        Assert.Equal(["1.1.1", "1.2.1", "1.2.2"], AddressesOfDevices);
        Undo();

        // A line to another area, a group address to another group, a room into another building.
        Site.Areas.Add("Upper floor", 1);
        Site.Buildings.Add("Garage", 1, BuildingPartType.Building);
        Settle();
        Move("1.1  ", "2  Upper floor", null);
        Assert.Equal("Upper floor", Site.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>()).Single(l => l.Name == "Living").Parent.Name);
        Undo();
        Move("0/0/2", "2/1  All", "2/1/0");
        Assert.Equal("Hall", GroupAt("2/1/0").Name);
        Undo();
        Move("0/0  Switching", "2  Central", null);
        Assert.Equal("Central", Site.AllGroupRanges.Of<GroupRange>().Single(r => r.Name == "Switching").ParentRange.Name);
        Undo();
        Move("Kitchen", "Garage", null);
        Assert.Equal("Garage", RoomOf("Kitchen").ParentBuildingPart?.Name);
        // Something in another one can stand by itself too.
        Move("Kitchen", "In none of them", null);
        Assert.Null(RoomOf("Kitchen").ParentBuildingPart);
        Undo();
        // Nothing goes into itself, or into what is in it.
        Select("Garage");
        Assert.Equal(["House"], StepTo("Move to…").Select(l => l.TrimStart('*')).Where(l => !l.EndsWith(':')).Distinct());
        CloseQuick();

        void Move(string what, string to, string? note)
        {
            Select(what);
            StepTo("Move to…");
            GoTo(to);
            Assert.Equal(note, Told(to).Note);
            Take();
        }
    });

    // ------------------------------------------------------------ the bus

    private bool IsWritten(byte[] value, VirtualBus bus) => bus.Devices[0].Groups[1].AsSpan().SequenceEqual(value);

    [Fact]
    public void Quick_writes_a_value() => WithBus((bus, at) =>
    {
        Select("0/0/1");
        // The names of the values are the lines.
        Assert.Equal(["Value:", "*On", "Off"], StepTo("Write Value…"));
        Assert.Contains("Write to 0/0/1 Kitchen", Text);
        Now("off");
        // It stays, so one can switch a lamp on and off.
        Take(stays: true);
        Until(() => IsWritten([0], bus));
        Until(() => _window.Word.Text == "0/0/1 Kitchen: Off (sent)");
        Now("on");
        Take();
        Until(() => IsWritten([1], bus));
        // Another type has too many values for a list. What is typed is shown as it will be read: one byte has no 50 % exactly.
        GroupAt("0/0/2").Element().SetAttributeValue("DatapointType", "DPST-5-1");
        _window.Model!.File.History.Do("Type", () => GroupAt("0/0/2").Name = "Hall dimmer");
        Settle();
        Select("0/0/2");
        Assert.Empty(StepTo("Write Value…"));
        Assert.Equal(["Value:", "*50.2 %"], Now("50").Select(l => l.Replace('\u00A0', ' ')));
        Now("150");
        Assert.NotNull(QuickNow.Chosen!.Line!.Off);
        Press(EnterKey);
        Assert.True(QuickNow.IsOpen);
        CloseQuick();
        // An object may have several addresses. Then the address is asked first.
        Select("1.1.1");
        Assert.True(_window.SelectRows([ObjectOf("1.1.1", 1)]));
        Assert.Equal(["*0/0/1  Kitchen", "2/1/1  Everything off"], StepTo("Write Value…"));
        Press(EnterKey);
        Settle();
        Assert.Equal(["Value:", "*On", "Off"], LinesOf(QuickNow));
        CloseQuick();
    });

    [Fact]
    public void Quick_connects_to_the_bus() => WithBus((bus, at) =>
    {
        // Without a project too: one may only want to look at the bus.
        _window.Bus.Close();
        Settle();
        Press(32, true);
        Type("connect");
        Assert.Equal("Connect…", ChosenOf(QuickNow));
        Press(EnterKey);
        Until(() => LinesOf(QuickNow).Contains("*Lab"));
        Assert.Equal(["Interfaces:", "*Lab", "More:", "Connection settings…", "Listen only"], LinesOf(QuickNow));
        Assert.Equal($"127.0.0.1:{at.Port} · 1.1.0 · Tunnels", Told("Lab").Details);
        Take();
        Until(() => _window.Bus.Info.IsOn);
        _window.Bus.Close();
        Settle();
        // An address is taken as it is typed. The one before is there at once, also when nothing answers any more.
        _window.SearchInterfaces = (_, _) => Task.FromResult<IReadOnlyList<BusChoice>>([]);
        Assert.Contains("*Lab", StepTo("Connect…"));
        Assert.Equal(["Address:", "*The interface at 127.0.0.1:1"], Now("127.0.0.1:1"));
        Now("127.0.0.1:99999");
        Assert.Equal("99999 is not a valid port.", QuickNow.Chosen!.Line!.Off);
        // One that is known is there with its name.
        Assert.Equal(["Interfaces:", "*Lab"], Now($"127.0.0.1:{at.Port}"));
        Assert.Contains($"*The interface at localhost:{at.Port}", Now($"localhost:{at.Port}"));
        Take();
        Until(() => _window.Bus.Info.IsOn);
        _window.Bus.Close();
        Settle();
        // Whoever only wants to listen says so before.
        StepTo("Connect…");
        GoTo("Listen only");
        Assert.Equal("off", Told("Listen only").Note);
        Take(stays: true);
        Assert.Equal("on", Told("Listen only").Note);
        Now("Lab");
        Take();
        Until(() => _window.Bus.Info.IsOn);
        Assert.True(_window.Bus.Info.ListensOnly);
    }, isOpen: false);

    [Fact]
    public void Quick_leaves_passwords_to_the_window() => With(() =>
    {
        // The secret of an interface is typed into a field that hides it, and never into this menu.
        _window.SearchInterfaces = (_, _) => Task.FromResult<IReadOnlyList<BusChoice>>([new(new(BusKind.Tunnel, "Vault") { Host = "127.0.0.1", Port = 3671, IsTcp = true }, "Vault", "127.0.0.1:3671", "1.1.0", "Secure tunnels") { IsSecure = true }]);
        StepTo("Connect…");
        Until(() => LinesOf(QuickNow).Contains("*Vault"));
        Assert.Equal("password…", Told("Vault").Note);
        InWindow<ConnectWindow>(() => Press(EnterKey), w =>
        {
            Assert.Equal("Vault", ((BusChoice)w.Found.SelectedItem).Name);
            Assert.IsType<PasswordBox>(Keyboard.FocusedElement);
            w.Close();
        });
        Assert.False(_window.Bus.Info.IsOn);
    });

    [Fact]
    public void Quick_tells_what_is_not_loaded() => WithBus((bus, at) =>
    {
        var first = DeviceAt("1.1.1");
        (first.IndividualAddressLoaded, first.ApplicationProgramLoaded, first.ParametersLoaded, first.CommunicationPartLoaded) = (true, true, false, true);
        Settle();
        Select("1.1.1");
        void Step()
        {
            Press(32, true);
            Type("download");
            Assert.Equal("Download", ChosenOf(QuickNow));
            Press(TabKey);
            Settle();
        }
        Step();
        Assert.Equal(("not loaded: parameters", "not loaded", null, null), (Told("Download").Details, Told("Download Parameters").Details, Told("Download Application").Details, Told("Download Group Addresses").Details));
        CloseQuick();
        // Of the two devices of the line the other one has nothing yet.
        Select("1.1  ");
        Step();
        Assert.Equal(("not loaded", "not loaded", "1 of 2 not loaded"), (Told("Download").Details, Told("Download Parameters").Details, Told("Download Individual Address").Details));
        CloseQuick();
        first.ParametersLoaded = true;
        Settle();
        Select("1.1.1");
        Step();
        Assert.Equal("all is loaded", Told("Download").Details);
        CloseQuick();
    });

    // ------------------------------------------------------------ another product

    private static string DelayOf(Device d) => d.Workspace().File.Configuration(d.Element())!.Values().Single(v => v.Key.EndsWith("_P-2_R-2", StringComparison.Ordinal)).Value;
    private void SetDelay(string device, string value)
    {
        var file = _window.Model!.File;
        file.History.Do("Delay", () => file.Configuration(DeviceAt(device).Element())!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", value)]));
        Settle();
    }

    /// <summary>The catalog knows these files. None of them is in the project.</summary>
    private void Know(params string[] files)
    {
        var read = _window.Catalog.Library.Add(files);
        Until(() => read.IsCompleted);
        Settle();
    }

    [Fact]
    public void Quick_replaces_a_device_by_one_with_the_same_program() => With(() =>
    {
        Open();
        SetDelay("1.1.2", "9");
        Assert.Single(DeviceAt("1.1.1").ActiveComObjectInstanceRefs);
        // All parameters are those of the other device then, and it has the same group objects. The links stay, and nothing has to be looked at first.
        Select("1.1.1  ");
        StepTo("Replace Device…");
        GoTo("1.1.2  Two channels");
        Take();
        Assert.Equal(2, DeviceAt("1.1.1").ActiveComObjectInstanceRefs.Count);
        Assert.Equal(("9", "0/0/1, 2/1/1", ""), (DelayOf(DeviceAt("1.1.1")), Workbench.LinksOf(ObjectOf("1.1.1", 1)), Workbench.LinksOf(ObjectOf("1.1.1", 2))));
        Assert.StartsWith("1.1.1 is replaced. Download it", _window.Word.Text);
        Undo();
        Assert.Single(DeviceAt("1.1.1").ActiveComObjectInstanceRefs);
        // A template is such a device too, kept for all projects.
        Select("1.1.2  ");
        InWindow<FormWindow>(() => _window.KeepAsTemplates(), w => Click(Below(w).OfType<Button>().Single(b => b.IsDefault)));
        Settle();
        Select("1.1.1  ");
        Assert.Equal(["In this project:", "Switch 2-fold", "Device templates:", "*Two channels"], StepTo("Replace Device…").Take(4));
        Assert.Equal("template", Told("Two channels").Note);
        Take();
        Assert.Equal(("9", "0/0/1, 2/1/1"), (DelayOf(DeviceAt("1.1.1")), Workbench.LinksOf(ObjectOf("1.1.1", 1))));
        Undo();
        // The other way round an object with a link is gone then. That is asked about.
        Select("1.1.2  ");
        StepTo("Replace Device…");
        GoTo("1.1.1  Switch 2-fold");
        InWindow<ReplaceWindow>(() => Take(), w =>
        {
            Click(w.CancelButton);
            Settle();
        });
        Assert.Equal(("9", "0/0/2"), (DelayOf(DeviceAt("1.1.2")), Workbench.LinksOf(ObjectOf("1.1.2", 2))));
    });

    [Fact]
    public void Quick_takes_products_from_the_files_of_the_makers() => With(() =>
    {
        Open();
        Know(DeviceReplacementTests.Database(_folder), ProgramUpdateTests.Database(_folder));
        Select("1.1  ");
        Assert.Equal(["In this project:", "*Switch 2-fold", "Catalog:", "Relay 2-fold", "Switch 2-fold"], StepTo("Add device…"));
        Now("relay");
        Take();
        Assert.Equal("Relay 2-fold", DeviceAt("1.1.3").Product.Text);
        Undo();
        // It is not in the project any more, but one has used it before.
        Select("1.1.2  ");
        Assert.Equal(["In this project:", "Switch 2-fold", "Used before:", "*Relay 2-fold"], StepTo("Replace Device…").Take(4));
        CloseQuick();
        // The same product with the next version of its program: nothing is lost, so nothing is asked.
        SetDelay("1.1.2", "9");
        Select("1.1.2  ");
        Assert.Equal(["Versions:", "*1.1  Switch 2-fold"], StepTo("Update Application Program…"));
        Assert.Equal(("takes the place of 1.0", "catalog"), (Told("1.1  Switch 2-fold").Details!.Split(" · ")[^1], Told("1.1  Switch 2-fold").Note));
        Take();
        Assert.Equal(ProgramUpdateTests.New, DeviceAt("1.1.2").Hardware2Program.ApplicationProgram.Id);
        Assert.StartsWith("1.1.2 Two channels: the program is version 1.1 now, and nothing is lost. Download it", _window.Word.Text);
        Assert.Equal(("9", "0/0/2"), (DelayOf(DeviceAt("1.1.2")), Workbench.LinksOf(ObjectOf("1.1.2", 2))));
        Select("1.1.2  ");
        Assert.Equal(["Versions:", "*1.0  Switch 2-fold"], StepTo("Update Application Program…"));
        CloseQuick();
    });

    [Fact]
    public void Quick_shows_products_without_a_project() => With(() =>
    {
        Know(DeviceReplacementTests.Database(_folder));
        Press(32, true);
        Assert.Contains("*Relay 2-fold", Look("relay"));
        // There is nothing to add it to, so it is shown in the catalog.
        Take();
        Assert.True(_window.Catalog.IsVisible);
        Assert.Equal("Relay 2-fold", ((CatalogEntry)_window.Catalog.Products.SelectedItem).Name);
    });

    // ------------------------------------------------------------ while the project changes, and with the mouse

    [Fact]
    public void Quick_tells_when_a_thing_is_gone() => With(() =>
    {
        // Somebody else in the session may delete it while one still thinks about it.
        foreach (var (where, step) in new[] { ("1.1.2  ", "Move to…"), ("1.1.2  ", "Put into Room…"), ("1.1.2  ", "Replace Device…"), ("1.1  ", "Add device…"), ("0/0/1", "Link with…"), ("0/0  ", "Add group addresses…") })
        {
            var m = Open();
            Select(where);
            var thing = Assert.Single(_window.Selection);
            StepTo(step);
            m.File.History.Do("Somebody else", () => Workbench.Delete([thing]));
            Settle();
            Assert.Equal(["It is not there any more."], LinesOf(QuickNow));
            // Enter does nothing with it, and the way back is open.
            Press(EnterKey);
            Assert.True(QuickNow.IsOpen);
            Press(EscapeKey);
            Settle();
            Assert.DoesNotContain("It is not there any more.", LinesOf(QuickNow));
            CloseQuick();
            Drop();
        }
    });

    [Fact]
    public void What_is_gone_with_its_line_cannot_be_pasted() => With(() =>
    {
        var m = Open();
        Site.Areas.Of<Area>().Single().Lines.Add("Garden", 1);
        Settle();
        Select("1.1.2  ");
        _window.Tree.Focus();
        Press('C', true);
        Select("1.2  ");
        Press(32, true);
        Look("paste");
        Assert.Equal((true, null), (Told("Paste").Details!.Contains("1 device", StringComparison.Ordinal), Told("Paste").Off));
        // The device goes with the line that it is in.
        m.File.History.Do("Somebody else", () => Workbench.Delete([Site.Areas.Of<Area>().Single().Lines.Of<Line>().First()]));
        Settle();
        Assert.Equal("What was copied is not there any more", Told("Paste").Off);
        CloseQuick();
        _window.Tree.Focus();
        Press('V', true);
        Assert.Empty(AddressesOfDevices);
    });

    [Fact]
    public void Quick_steps_with_the_mouse() => With(() =>
    {
        Open();
        Select("1.1  ");
        StepTo("Add device…");
        QuickRowView Line(string name) => Below(QuickNow.List).OfType<QuickRowView>().Single(r => r.Row?.Line?.Name == name);
        // On the sign at its end one goes on: a product, and then where it goes.
        Click(Line("Switch 2-fold"), button: 1);
        Settle();
        Assert.Contains("Switch 2-fold", QuickNow.Steps.Last());
        Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);
        Press(EscapeKey);
        Settle();
        Click(Line("Switch 2-fold"));
        Settle();
        Assert.False(QuickNow.IsOpen);
        Assert.Equal(["1.1.1", "1.1.2", "1.1.3"], AddressesOfDevices);
        // Beside it is a press that closes it, and nothing below gets it.
        StepTo("Move to…");
        var at = _window.Tree.SelectedItem;
        ClickAt(_window.Table.PointToScreen(new(12, _window.Table.ActualHeight - 12)));
        Settle();
        Assert.False(QuickNow.IsOpen);
        Assert.Same(at, _window.Tree.SelectedItem);
    });

    [Fact]
    public void Quick_finds_the_address_for_the_monitor() => WithBus((bus, at) =>
    {
        _window.OpenPanel("Diagnostics").Diagnostics!.Show(DiagnosticsView.GroupMonitor);
        Settle();
        var view = _window.WorkPanels.Single(p => p.Diagnostics != null).Monitor!;
        Click(view.PickButton);
        Settle();
        Assert.Contains("0/0/2  Hall", LinesOf(QuickNow));
        Now("hall");
        Take();
        Assert.Equal("0/0/2", view.Address.Text.Split(' ')[0]);
        Assert.True(HasKeys(view.Address));
    });

    // ------------------------------------------------------------ where the steps are opened from

    [Fact]
    public void Steps_work_in_the_window_of_a_panel() => With(() =>
    {
        Open();
        var panel = _window.OpenPanel("Topology");
        _window.FloatOrDock(panel);
        Settle();
        var tree = panel.Project!.Outline;
        foreach (var n in NodesOf(tree)) n.IsExpanded = true;
        NodesOf(tree).First(n => n.Target is Line { Name: "Living" }).IsSelected = true;
        tree.Focus();
        Settle();
        // The menu opens where one is looking, for what is chosen there.
        Press(32, true);
        var menu = panel.Quick!;
        Assert.True(menu.IsOpen);
        Assert.False(QuickNow.IsOpen);
        Type("add device");
        Assert.Equal("Add device…", ChosenOf(menu));
        Press(EnterKey);
        Settle();
        Assert.Equal(["In this project:", "*Switch 2-fold"], LinesOf(menu));
        Press(EnterKey);
        Settle();
        Assert.False(menu.IsOpen);
        Assert.Equal(["1.1.1", "1.1.2", "1.1.3"], AddressesOfDevices);
    });

    [Fact]
    public void Steps_open_from_the_menus_and_go_back_to_the_window() => With(() =>
    {
        Open();
        Select("1.1.2");
        _window.Tree.Focus();
        Settle();
        var before = Keyboard.FocusedElement;
        // From the menu bar, the menu of a row, and by a key.
        Menu("Edit", "Put _into Room…");
        Assert.Contains("Put 1.1.2 Two channels into", Text);
        Press(EscapeKey);
        // There is no step before it, so this closes it, and the keyboard is where it was.
        Assert.False(QuickNow.IsOpen);
        Settle();
        Assert.Same(before, Keyboard.FocusedElement);
        Click(Below(_window.Tree).OfType<TextBlock>().First(b => b.Text.StartsWith("1.1.2  ", StringComparison.Ordinal)), button: 1);
        Settle();
        Click("Mo_ve to…");
        Settle();
        Assert.True(QuickNow.IsOpen);
        Assert.Contains("Move 1.1.2 Two channels to", Text);
        CloseQuick();
        Menu("Session", "Attach to a session…");
        Assert.Equal(["There are no sessions here. Open a project to begin one.", "*On another computer…"], LinesOf(QuickNow));
        CloseQuick();
    });
}
