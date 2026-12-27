global using Range2 = Knx.Ets.Common.Types.Range;
using System.Xml.Linq;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Exceptions;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

public class ModelTests
{
    private readonly Model _model = Sample.Open();
    private Project Project => _model.Project;
    private Installation House => Project.DefaultInstallation;
    private Device First => House.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == "1.1.1");
    private Device Second => House.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == "1.1.2");

    /// <summary>Apps hold values of these in attributes: with another width .NET cannot read them.</summary>
    [Theory]
    [InlineData(typeof(CompletionStatus), typeof(byte))]
    [InlineData(typeof(GroupAddressStyle), typeof(byte))]
    public void Enumerations_are_as_wide_as_apps_know_them(Type enumeration, Type width) => Assert.Equal(width, Enum.GetUnderlyingType(enumeration));

    [Fact]
    public void Nothing_fails_when_everything_is_asked()
    {
        var w = new Walker().Walk(_model.Root);
        Assert.True(w.Errors.Count == 0, w.Report);
        Assert.True(w.Asked > 500);
    }

    [Fact]
    public void The_project_tells_its_data()
    {
        Assert.Equal("Sample", Project.Name);
        Assert.Equal(GroupAddressStyle.ThreeLevel, Project.GroupAddressStyle);
        Assert.Same(Project, _model.Root.Projects[0]);
        Assert.Same(House, Project.Installations[0]);
        Assert.Equal(["Ground floor"], House.Areas.Of<Area>().Select(a => a.Name));
        var line = House.Areas[0].Lines[0];
        Assert.Same(line, First.Line);
        Assert.Same(line, House.CurrentLine);
        Assert.Equal(2, line.Segments[0].Devices.Count);
        Assert.Equal(2, House.AllDevices.Count);
    }

    [Fact]
    public void A_device_knows_its_product_and_its_place()
    {
        Assert.Equal("Switch 2-fold", First.Product.Text);
        Assert.Equal("SW2", First.Product.OrderNumber);
        Assert.Equal("Test maker", First.Product.Parent.Parent.Name);
        Assert.Equal("Kitchen", First.Building.Name);
        Assert.Null(Second.Building);
        Assert.Equal((ushort)0x1101, First.IndividualAddress);
        Assert.Equal([First], House.Buildings[0].BuildingParts[0].Devices);
    }

    [Fact]
    public void Parameters_decide_which_group_objects_there_are()
    {
        Assert.Equal([1], First.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => (int)o.Number));
        Assert.Equal([1, 2], Second.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => (int)o.Number));
        var channels = First.ParameterInstanceRefs["Channels"];
        Assert.True(channels.IsDefault);
        channels.Value = 2;
        Assert.Equal([1, 2], First.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => (int)o.Number));
        Assert.Equal(["channels", "delay"], First.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Select(p => p.InternalName));
        Project.UndoManager.Undo();
        Assert.Equal([1], First.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => (int)o.Number));
        Assert.True(First.ParameterInstanceRefs["Channels"].IsDefault);
    }

    /// <summary>The file does not name them, but apps keep them in dictionaries by their identifiers.</summary>
    [Fact]
    public void Objects_and_parameters_of_a_device_have_identifiers_of_their_own()
    {
        var all = new[] { First, Second }.SelectMany(d => d.ComObjectInstanceRefs.Of<DomObject>().Concat(d.ParameterInstanceRefs.Of<DomObject>())).Select(o => o.Id).ToList();
        Assert.All(all, id => Assert.Matches("^P-0001-0_DI-[12]_[OP]-", id));
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void Texts_come_from_the_nearest_place()
    {
        var o = Second.ActiveComObjectInstanceRefs[1];
        Assert.Equal(("Channel B", "Switch too"), (o.Text, o.FunctionText));
        o.Text = "Lamp";
        Assert.Equal("Lamp", o.Text);
        Assert.True(o.WriteFlag);
        Assert.False(o.TransmitFlag);
        Assert.Equal(ObjectSize.Size1Bit, o.ObjectSize);
        Assert.Equal("DPST-1-1", Assert.Single(o.DatapointTypes).Id);
    }

    [Fact]
    public void Links_work_from_both_sides()
    {
        var ga = House.AllGroupAddresses[(ushort)1];
        Assert.Equal("0/0/1", ga.AddressString);
        var connector = Assert.Single(ga.Connectors.Of<Connector>());
        Assert.Same(First, connector.Parent.Parent);
        Assert.True(connector.Send);
        var o = connector.Parent;
        Assert.Equal(["Kitchen", "Everything off"], o.Connectors.Of<Connector>().Select(c => c.GroupAddress.Name));

        var hall = House.AllGroupAddresses[(ushort)2];
        o.Link(hall);
        Assert.Equal(2, hall.Connectors.Count);
        o.Unlink(ga);
        Assert.Empty(ga.Connectors);
        // The next one sends now.
        Assert.Equal("Everything off", o.Connectors.Of<Connector>().Single(c => c.Send).GroupAddress.Name);
        Project.UndoManager.Undo();
        Project.UndoManager.Undo();
        Assert.Single(ga.Connectors);
        Assert.Single(hall.Connectors);
    }

    [Fact]
    public void Links_can_be_put_into_another_order()
    {
        var (kitchen, hall) = (House.AllGroupAddresses[(ushort)1], House.AllGroupAddresses[(ushort)2]);
        var o = Assert.Single(kitchen.Connectors.Of<Connector>()).Parent;
        o.Link(hall);
        string[] Names() => [.. o.Connectors.Of<Connector>().Select(c => c.GroupAddress.Name)];
        var was = Names();
        Assert.Equal(3, was.Length);
        var off = o.Connectors.Of<Connector>().Select(c => c.GroupAddress).Single(g => g.Name == "Everything off");
        // Only two are named: a link that somebody else has made in the meantime stays, behind them.
        o.Arrange([off, kitchen]);
        Assert.Equal(["Everything off", "Kitchen", hall.Name], Names());
        Assert.Equal("Everything off", o.Connectors.Of<Connector>().Single(c => c.Send).GroupAddress.Name);
        Project.UndoManager.Undo();
        Assert.Equal(was, Names());
        // The same order is no change.
        var steps = Project.UndoManager.UndoMarkers.Count();
        o.Arrange([.. o.Connectors.Of<Connector>().Select(c => c.GroupAddress)]);
        Assert.Equal(steps, Project.UndoManager.UndoMarkers.Count());
    }

    [Fact]
    public void Group_ranges_and_addresses_are_added_where_there_is_room()
    {
        var main = House.GroupRanges.Add("Heating", 1).Single();
        Assert.Equal((ushort)1, main.Address);
        Assert.Equal((2048, 4095), (main.RangeStart, main.RangeEnd));
        var middle = main.GroupRanges.Add("Valves", 2).ToList();
        Assert.Equal(["Valves 1", "Valves 2"], middle.Select(m => m.Name));
        Assert.Equal("1/1/-", $"{middle[1].ParentRange.Address}/{middle[1].Address}/-");
        var added = middle[1].GroupAddresses.Add("Bath", 2, AddressAllocations.StartWith, 5).ToList();
        Assert.Equal(["1/1/5", "1/1/6"], added.Select(a => a.AddressString));
        Assert.Same(added[0], House.AllGroupAddresses[added[0].Address]);
        Assert.Throws<ValidationResultException>(() => middle[0].GroupRanges.Add("deeper", 1));

        var undo = Project.UndoManager;
        Assert.Equal(3, undo.UndoMarkers.Count());
        undo.UndoTo(undo.UndoMarkers.Last());
        Assert.Equal(2, House.GroupRanges.Count);
        undo.Redo();
        Assert.Equal(3, House.GroupRanges.Count);
    }

    [Fact]
    public void Groups_go_to_other_groups_with_their_addresses()
    {
        GroupRange Main(int n) => House.GroupRanges.Of<GroupRange>().Single(g => g.Address == n);
        string Of(GroupRange g) => $"{g.Parent switch { GroupRange p => $"{p.Address}/", _ => "" }}{g.Address}: {string.Join(" ", g.AllGroupAddressesInRange.Of<GroupAddress>().Select(a => a.AddressString))}";
        var second = Main(2).GroupRanges.At<GroupRange>(0);
        Assert.Equal("2/1: 2/1/1", Of(second));
        second.GroupAddresses.Add("First", 1, AddressAllocations.StartWith, 0);
        second.GroupAddresses.Add("Far", 1, AddressAllocations.StartWith, 7);
        Assert.Equal("2/1: 2/1/1 2/1/0 2/1/7", Of(second));
        // It is counted from its own number, not from that of the main group.
        Main(2).Move(second, AddressAllocations.WithOffset, 3);
        Assert.Equal("2/4: 2/4/1 2/4/0 2/4/7", Of(second));
        // There is no address 0/0/0, so that one gets the next free one.
        Main(0).GroupRanges.At<GroupRange>(0).Address = 5;
        Main(0).Move(second, AddressAllocations.FirstFree);
        Assert.Equal("0/0: 0/0/1 0/0/2 0/0/7", Of(second));
        Assert.Equal((1, 255), (second.RangeStart, second.RangeEnd));
        // A main group is larger than a middle group, and stays what it is.
        Assert.Throws<InvalidOperationException>(() => Main(0).Move(Main(2), AddressAllocations.FirstFree));
        Assert.Throws<InvalidOperationException>(() => second.Move(Main(0), AddressAllocations.FirstFree));
        Assert.Throws<InvalidOperationException>(() => House.Move(second, AddressAllocations.FirstFree));
        Assert.Equal("0/0: 0/0/1 0/0/2 0/0/7", Of(second));
        while (Project.UndoManager.UndoMarkers.Any()) Project.UndoManager.Undo();
        Assert.Equal("2/1: 2/1/1", Of(second));
    }

    /// <summary>
    /// In a project of the free style a range may be anywhere, as long as it lies over no other one. A copy gets the
    /// first room that is wide enough, and what is in it stays where it is in it. So no address is there twice.
    /// </summary>
    [Fact]
    public void A_free_range_goes_to_where_there_is_room()
    {
        _model.File.Information.SetAttributeValue("GroupAddressStyle", "Free");
        static string Of(GroupRange r) => $"{r.RangeStart}-{r.RangeEnd}: {string.Join(" ", r.AllGroupAddressesInRange.Of<GroupAddress>().Select(a => a.Address))}";
        GroupRange Top(string name) => House.GroupRanges.Of<GroupRange>().Single(r => r.Name == name);
        var (light, central) = (Top("Light"), Top("Central"));
        // Light has the addresses up to 2047, and Central begins with 4096: the first room is between them.
        var copy = House.GroupRanges.Copy([light], 1).Single();
        Assert.Equal("2048-4094: 2048 2049", Of(copy));
        Assert.Equal("2048-2302: 2048 2049", Of(copy.GroupRanges.Of<GroupRange>().Single()));
        var addresses = House.AllGroupAddresses.Of<GroupAddress>().Select(a => a.Address).ToList();
        Assert.Equal(addresses.Count, addresses.Distinct().Count());
        // One that moves gets room where it goes to, behind what is there.
        var all = central.GroupRanges.Of<GroupRange>().Single();
        Assert.Equal("4352-4607: 4353", Of(all));
        light.Move(all, AddressAllocations.FirstFree);
        Assert.Equal("256-511: 257", Of(all));
        // Where there is no room, nothing happens.
        var ranges = House.GroupRanges.Count;
        Assert.Throws<ValidationResultException>(() => all.GroupRanges.Copy([light], 1));
        Assert.Equal((ranges, 0), (House.GroupRanges.Count, all.GroupRanges.Count));
    }

    /// <summary>
    /// A free range may hold addresses beside its ranges. They are in the way of a range that comes, as the other
    /// ranges are: it gets its room behind them.
    /// </summary>
    [Fact]
    public void A_free_range_goes_by_the_addresses_that_lie_beside_the_ranges()
    {
        _model.File.Information.SetAttributeValue("GroupAddressStyle", "Free");
        static string Of(GroupRange r) => $"{r.RangeStart}-{r.RangeEnd}: {string.Join(" ", r.AllGroupAddressesInRange.Of<GroupAddress>().Select(a => a.Address))}";
        GroupRange Top(string name) => House.GroupRanges.Of<GroupRange>().Single(r => r.Name == name);
        var (light, central) = (Top("Light"), Top("Central"));
        var switching = light.GroupRanges.Of<GroupRange>().Single();
        // Switching has the addresses up to 255. Light gets three of its own right behind it.
        Assert.Equal([256, 257, 258], light.GroupAddresses.Add("Beside", 3, AddressAllocations.StartWith, 256).Select(a => (int)a.Address));
        var copy = light.GroupRanges.Copy([switching], 1).Single();
        Assert.Equal("259-513: 259 260", Of(copy));
        // One that moves here goes behind them all, and the last room is before the end.
        var all = central.GroupRanges.Of<GroupRange>().Single();
        light.Move(all, AddressAllocations.FirstFree);
        Assert.Equal("514-769: 515", Of(all));
        Assert.Equal([2047], light.GroupAddresses.Add("Last", 1, AddressAllocations.LastFree).Select(a => (int)a.Address));
        Assert.Equal("1792-2046: 1792 1793", Of(light.GroupRanges.Copy([switching], 1, AddressAllocations.LastFree).Single()));
        var addresses = House.AllGroupAddresses.Of<GroupAddress>().Select(a => a.Address).ToList();
        Assert.Equal(addresses.Count, addresses.Distinct().Count());
    }

    [Fact]
    public void An_address_belongs_to_its_range_and_is_used_once()
    {
        var ga = House.AllGroupAddresses[(ushort)2];
        ga.Address = 7;
        Assert.Equal("0/0/7", ga.AddressString);
        Assert.Throws<ValueNotUniqueException>(() => ga.Address = 1);
        Assert.Throws<ValueOutOfRangeException>(() => ga.Address = 300);
        Assert.Throws<ArgumentOutOfRangeException>(() => House.AllGroupAddresses[(ushort)2]);
    }

    [Fact]
    public void A_datapoint_type_can_be_set_and_taken_away()
    {
        var types = _model.Root.KnxMasterData.DatapointTypes;
        var updown = types.Of<DatapointType>().Single(t => t.Number == 1).DatapointSubtypes.Of<DatapointSubtype>().Single(s => s.Number == 8);
        var ga = House.AllGroupAddresses[(ushort)1];
        Assert.Equal("switch", ((DatapointSubtype)ga.DatapointTypeObject).Text);
        ga.DatapointTypeObject = updown;
        Assert.Same(updown, ga.DatapointTypeObject);
        Assert.Equal("1-bit", updown.Parent.Text);
        ga.DatapointTypeObject = null!;
        Assert.Null(ga.DatapointTypeObject);
    }

    [Fact]
    public void A_marker_makes_one_step_of_many_changes()
    {
        var undo = Project.UndoManager;
        using (var marker = undo.OpenMarker("Two names"))
        {
            House.AllGroupAddresses[(ushort)1].Name = "One";
            House.AllGroupAddresses[(ushort)2].Name = "Two";
            Assert.Throws<UndoRedoMarkerException>(undo.Undo);
            marker.Commit();
        }
        Assert.Equal("Two names", Assert.Single(undo.UndoMarkers).Description);
        using (undo.OpenMarker("Never committed")) House.AllGroupAddresses[(ushort)1].Name = "Lost";
        Assert.Equal("One", House.AllGroupAddresses[(ushort)1].Name);
        undo.Undo();
        Assert.Equal(["Kitchen", "Hall"], House.GroupRanges[0].GroupRanges[0].GroupAddresses.Of<GroupAddress>().Select(g => g.Name));
    }

    [Fact]
    public void Devices_are_made_from_the_catalog_copied_and_deleted()
    {
        var line = House.CurrentLine;
        var item = (Knx.Ets.Sdk.Product.CatalogItem)_model.Find("M-00FA_H-1-1_HP-0001-10-ABCD_CI-SW2-1")!;
        var made = House.AllDevices.Add(line, item, 2, AddressAllocations.FirstFree).ToList();
        Assert.Equal(["1.1.3", "1.1.4"], made.Select(d => d.IndividualAddressString));
        Assert.Equal("SW2", made[0].Product.OrderNumber);

        var copy = House.AllDevices.Copy([Second], line, 1, GroupAddressStrategy.Keep(), AddressAllocations.FirstFree).Single();
        Assert.Equal("1.1.5", copy.IndividualAddressString);
        Assert.Equal("2", copy.ParameterInstanceRefs["Channels"].Value?.ToString());
        Assert.Equal(2, House.AllGroupAddresses[(ushort)2].Connectors.Count);

        House.AllDevices.Delete(First);
        Assert.Empty(House.AllGroupAddresses[(ushort)1].Connectors);
        Assert.Empty(House.Buildings[0].BuildingParts[0].Devices);
        Project.UndoManager.Undo();
        Assert.Equal("Kitchen", First.Building.Name);
        Assert.Single(House.AllGroupAddresses[(ushort)1].Connectors);
    }

    [Fact]
    public void A_device_keeps_its_number_in_another_line_where_it_is_free()
    {
        var (first, device, line) = (First, Second, House.CurrentLine);
        var garden = line.Area.Lines.Add("Garden", 1).Single();
        garden.Link([device]);
        Assert.Equal("1.2.2", device.IndividualAddressString);
        line.Link([device]);
        Assert.Equal("1.1.2", device.IndividualAddressString);
        // Another device has the number by now.
        garden.Link([device]);
        first.Address = 2;
        line.Link([device]);
        Assert.Equal("1.1.1", device.IndividualAddressString);
        // A tunnel of another device has it, and that counts as well.
        garden.Link([device]);
        first.Xml.Add(new XElement(_model.Ns + "AdditionalAddresses", new XElement(_model.Ns + "Address", new XAttribute("Address", 1))));
        line.Link([device]);
        Assert.Equal("1.1.3", device.IndividualAddressString);
    }

    /// <summary>A device and each of its tunnels have an address of their own in the line. So the tunnels of a copy cannot have those of its source.</summary>
    [Fact]
    public void The_tunnels_of_a_copy_get_addresses_of_their_own()
    {
        Second.AdditionalAddresses.Add([100, 101]);
        var copies = House.AllDevices.Copy([Second], 2).ToList();
        // The devices come first, so that no tunnel takes what a device wants. Then each tunnel gets the first address that is free.
        Assert.Equal(["1.1.3", "1.1.4"], copies.Select(c => c.IndividualAddressString));
        Assert.Equal(["5 6", "7 8"], copies.Select(c => string.Join(" ", c.AdditionalAddresses)));
        Assert.Equal("100 101", string.Join(" ", Second.AdditionalAddresses));
        // In another line nothing is in their way, and they stay what they were.
        var garden = House.CurrentLine.Area.Lines.Add("Garden", 1).Single();
        var there = House.AllDevices.Copy([Second], garden, 1).Single();
        Assert.Equal(("1.2.1", "100 101"), (there.IndividualAddressString, string.Join(" ", there.AdditionalAddresses)));
    }

    /// <summary>The tunnels of a device go to another line with it. There they keep their addresses where these are free, as the device does.</summary>
    [Fact]
    public void The_tunnels_of_a_moved_device_get_addresses_that_are_free()
    {
        var device = Second;
        device.AdditionalAddresses.Add([3, 4]);
        var garden = House.CurrentLine.Area.Lines.Add("Garden", 1).Single();
        string Told() => $"{device.IndividualAddressString}: {string.Join(" ", device.AdditionalAddresses)}";
        // Nothing is in their way there.
        garden.Link([device]);
        Assert.Equal("1.2.2: 3 4", Told());
        // Here two others have the addresses of the device and of its first tunnel meanwhile.
        Assert.Equal(["1.1.2", "1.1.3"], House.AllDevices.Copy([First], 2).Select(c => c.IndividualAddressString));
        First.Line.Link([device]);
        // The device does not take what its second tunnel has. The first tunnel gets the next address that is free.
        Assert.Equal("1.1.5: 6 4", Told());
        var all = First.Line.AllDevicesInLine.Of<Device>().SelectMany(d => d.AdditionalAddresses.Select(a => (int)a).Append(d.Address ?? 0)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        // Back in the other line all three are free, and nothing changes.
        garden.Link([device]);
        Assert.Equal("1.2.5: 6 4", Told());
    }

    [Fact]
    public void Buildings_are_added_and_linked()
    {
        var floor = House.Buildings[0].BuildingParts.Add("Upper floor", BuildingPartType.Floor).Single();
        var room = floor.BuildingParts.Add("Kitchen", BuildingPartType.Room).Single();
        room.Link(First);
        Assert.Same(room, First.Building);
        Assert.Equal("Kitchen 1", floor.BuildingParts.Add("Kitchen", BuildingPartType.Room).Single().Name);
        Assert.Equal(BuildingPartType.Floor, floor.Type);
        Assert.Same(House.Buildings[0], floor.Parent);
    }

    [Fact]
    public void Changes_are_told()
    {
        var ga = House.AllGroupAddresses[(ushort)1];
        var told = new List<string?>();
        ga.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        ga.Name = "New";
        Assert.Contains("Name", told);
        var range = House.GroupRanges[0].GroupRanges[0];
        var changes = 0;
        range.GroupAddresses.CollectionChanged += (_, _) => changes++;
        range.GroupAddresses.Add("More", 1);
        Assert.True(changes > 0);
    }

    [Fact]
    public void Addin_data_stay_with_the_app()
    {
        _model.CurrentApp = "M00FA-A0002";
        Project.AddinData.Add("settings", [1, 2, 3]);
        Assert.Equal([1, 2, 3], Project.AddinData.Of<AddinData>().Single(d => d.Name == "settings").Data);
        Assert.Throws<ArgumentException>(() => Project.AddinData.Add("no spaces", []));
    }

    [Fact]
    public void A_saved_project_has_the_changes_and_no_signature()
    {
        var path = Path.Combine(Path.GetTempPath(), $"net-{Guid.NewGuid():N}.knxproj");
        try
        {
            House.AllGroupAddresses[(ushort)1].Name = "Küche";
            _model.File.Save(path);
            using var again = KnxProject.Open(path);
            Assert.Equal("Küche", new Model(again).Project.DefaultInstallation.AllGroupAddresses[(ushort)1].Name);
            Assert.DoesNotContain("P-0001.signature", again.Archive.Names);
            Assert.Contains("M-00FA/Catalog.xml", again.Archive.Names);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_project_tells_when_there_is_something_to_save_and_before_it_is_saved()
    {
        var path = Path.Combine(Path.GetTempPath(), $"net-{Guid.NewGuid():N}.knxproj");
        var said = new List<string>();
        _model.File.BecameChanged += () => said.Add("changed");
        _model.File.Saving += () =>
        {
            said.Add("saving");
            // An app writes what it has, and that is no step.
            _model.File.History.Quietly(() => AppData.Add(_model.File, "TEST", $"{said.Count}", ""));
        };
        try
        {
            // As it is, it is only copied.
            _model.File.Save(path);
            Assert.Empty(said);
            House.AllGroupAddresses[(ushort)1].Name = "First";
            House.AllGroupAddresses[(ushort)1].Name = "Second";
            Assert.Equal(["changed"], said);
            _model.File.Save(path);
            Assert.Equal(["changed", "saving"], said);
            Assert.Equal((false, 2), (_model.File.IsChanged, _model.File.History.Undoable.Count));
            using (var again = KnxProject.Open(path)) Assert.Equal("2", AppData.NameOf(Assert.Single(AppData.In(again))));
            // Data of an app count as a change too.
            _model.File.History.Quietly(() => AppData.Add(_model.File, "TEST", "0", ""));
            Assert.Equal(["changed", "saving", "changed"], said);
        }
        finally { File.Delete(path); }
    }
}

public class ValueTests
{
    [Theory]
    [InlineData("1/2/3", 0x0A03), InlineData("1.2.3", 0x0A03), InlineData("1/515", 0x0A03), InlineData("2563", 2563), InlineData("0x0A03", 2563), InlineData("$a03", 2563)]
    public void Group_addresses_are_read_in_all_forms(string text, int address)
    {
        var g = new GroupAddressValue(text);
        Assert.Equal(address, g.Address);
        Assert.Equal(("1/2/3", "1/515", "2563", "0A03", "0a03"), (g.ToString(), g.ToString("G2"), g.ToString(null), g.ToString("X"), g.LowerCaseHexString));
    }

    [Theory, InlineData("0"), InlineData("0/0/0"), InlineData("32/0/1"), InlineData("1/8/1"), InlineData("a/b/c"), InlineData(""), InlineData("1/2/3/4")]
    public void What_is_no_group_address_is_refused(string text)
    {
        Assert.False(GroupAddressValue.TryParse(text, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GroupAddressValue(text));
    }

    [Fact]
    public void Ranges_are_written_as_wanted()
    {
        var r = new Range2(1200, 1290);
        Assert.Equal(("[1200...1290]", "1200-1290", "<$04B0-$050A>", "1200-1290"), (r.ToString(null), r.ToString("D-D"), r.ToString("<X-X>"), r.ToString()));
        Assert.Equal(("1/2", "1"), (new Range2((byte)1, 2).ToString("E3"), new Range2((byte)1).ToString("B")));
        Assert.Equal(new Range2(1200, 1290), Range2.Parse("[1200...1290]"));
        Assert.True(new Range2(1, 2047).IsMainGroupCompliant);
    }

    [Fact]
    public void Other_values()
    {
        Assert.Equal("1.2.3", new IndividualAddressValue((ushort)0x1203).ToString());
        Assert.Equal("0A:AF:12:54:00:F3", new MacAddress("0a:af:12:54:00:f3").ToString());
        Assert.False(MacAddress.TryParse("0a:af", out _));
    }
}
