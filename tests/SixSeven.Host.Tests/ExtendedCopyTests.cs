using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>Many copies at once, with settings for each level of what is copied.</summary>
public sealed class ExtendedCopyTests : IDisposable
{
    private readonly Model _model = Sample.Open();
    private readonly XElement _before;

    public ExtendedCopyTests() => _before = new(_model.File.Data);
    public void Dispose() => _model.File.Dispose();

    private Installation All => _model.Project.DefaultInstallation;
    private Device Device(int n) => All.AllDevices.Of<Device>().ElementAt(n);
    private GroupAddress Group(string address) => All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.AddressString == address);
    private GroupRange Main(int n) => All.GroupRanges.Of<GroupRange>().Single(r => r.Address == n);
    private BuildingPart Room(string name) => _model.File.Data.Descendants().Where(e => e.Name.LocalName == "Space").Select(_model.Wrap<BuildingPart>).Single(b => b.Name == name);
    private static string Links(Device d) => string.Join('|', d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(Workbench.LinksOf).Where(l => l.Length > 0));
    private static string Refused(Action work) => Assert.Throws<ValueException>(work).Message;

    /// <summary>One step of the history has done it all, and takes it all back.</summary>
    private void TakeBack()
    {
        Assert.Single(_model.File.History.Undoable);
        _model.File.History.Undo();
        Assert.Equal(_before.ToString(), _model.File.Data.ToString());
    }

    private static ExtendedCopy Of(DomObject source, int count = 1, object? target = null, params (CopyLevel Level, Action<CopyRule> Set)[] rules)
    {
        var copy = new ExtendedCopy([source], target) { Count = count };
        foreach (var (level, set) in rules) set(copy[level]);
        return copy;
    }

    [Fact]
    public void Main_groups_go_on_by_the_offset_and_what_is_in_them_moves_once()
    {
        var copy = Of(Main(0), 2, null, (CopyLevel.MainGroups, r => r.Number = 3), (CopyLevel.SubGroups, r => r.Number = 10));
        Assert.Equal([CopyLevel.MainGroups, CopyLevel.MiddleGroups, CopyLevel.SubGroups], copy.Pages);
        Assert.Equal(["3", "6"], copy.Make().Cast<GroupRange>().Select(r => $"{r.Address}"));
        Assert.Equal(["Kitchen", "Hall"], new[] { "3/0/11", "3/0/12" }.Select(a => Group(a).Name));
        Assert.Equal("Hall", Group("6/0/12").Name);
        TakeBack();
    }

    [Fact]
    public void An_address_in_use_is_never_taken()
    {
        // Without any setting all want the addresses that they had.
        var plan = Of(Main(0), 2).Plan();
        Assert.Equal([(1, 0, true), (3, 0, true)], plan.Tops.Select(t => (t.Number!.Value, t.Wanted!.Value, t.IsMoved)));
        // In a new main group the rest is free.
        Assert.All(plan.Items.Except(plan.Tops), i => Assert.False(i.IsMoved));
        Assert.Empty(_model.File.History.Undoable);
        Assert.Equal(_before.ToString(), _model.File.Data.ToString());
    }

    [Theory]
    [InlineData(CopyAddress.FillUp, 0, "1 3")]
    [InlineData(CopyAddress.Append, 0, "3 4")]
    [InlineData(CopyAddress.StartWith, 7, "7 8")]
    [InlineData(CopyAddress.StartWith, 2, "3* 4*")]
    [InlineData(CopyAddress.Fixed, 9, "9 1*")]
    [InlineData(CopyAddress.Offset, 2, "1* 4")]
    [InlineData(CopyAddress.Offset, 30, "30 1*")]
    public void The_ways_to_an_address(CopyAddress how, int number, string wanted) =>
        Assert.Equal(wanted, string.Join(' ', Of(Main(0), 2, null, (CopyLevel.MainGroups, r => (r.Address, r.Number) = (how, number))).Plan().Tops.Select(t => $"{t.Number}{(t.IsMoved ? "*" : "")}")));

    [Fact]
    public void Existing_groups_can_be_filled_further()
    {
        var copy = Of(Main(0), 2, null, (CopyLevel.MainGroups, r => (r.Address, r.Number, r.Reuses) = (CopyAddress.Fixed, 5, true)), (CopyLevel.MiddleGroups, r => r.Reuses = true), (CopyLevel.SubGroups, r => r.Address = CopyAddress.Append));
        // The first copy makes the groups, and the second one uses them.
        Assert.Single(copy.Make());
        Assert.Equal(["5/0/0", "5/0/1", "5/0/2", "5/0/3"], Main(5).AllGroupAddressesInRange.Of<GroupAddress>().Select(g => g.AddressString));
        TakeBack();
        // With nothing new above them, the new addresses are what was made.
        copy = Of(Main(0), 1, null, (CopyLevel.MainGroups, r => r.Reuses = true), (CopyLevel.MiddleGroups, r => r.Reuses = true), (CopyLevel.SubGroups, r => r.Number = 100));
        Assert.Equal(["0/0/101", "0/0/102"], copy.Make().Cast<GroupAddress>().Select(g => g.AddressString));
    }

    [Fact]
    public void Names_are_replaced_first_and_then_extended()
    {
        void Suffix(CopyRule r) => (r.Extension, r.IsAutomatic) = (CopyExtension.Suffix, true);
        var plan = Of(Main(0), 2, null, (CopyLevel.MainGroups, r => { Suffix(r); r.Series = CopySeries.Letters; }), (CopyLevel.MiddleGroups, r => (r.Renaming, r.From, r.To) = (CopyRenaming.RegularExpression, "(S)w(.*)", "$2-$1 {n:00}")),
            (CopyLevel.SubGroups, r => { Suffix(r); (r.Renaming, r.From, r.To) = (CopyRenaming.ReplaceText, "Hall", "Corridor "); })).Plan();
        Assert.Equal(["LightA", "itching-S 01", "Kitchen1", "Corridor 2", "LightB", "itching-S 02", "Kitchen1", "Corridor 2"], plan.Items.Select(i => i.Name));
        // Without starting over it goes on through all copies.
        plan = Of(Main(0), 2, null, (CopyLevel.SubGroups, r => { Suffix(r); (r.StartsOver, r.Start) = (false, "08"); })).Plan();
        Assert.Equal(["Kitchen08", "Hall09", "Kitchen10", "Hall11"], plan.Items.Where(i => i.Level == CopyLevel.SubGroups).Select(i => i.Name));
        Assert.Contains("is not a valid regular expression", Refused(() => Of(Main(0), 1, null, (CopyLevel.MainGroups, r => (r.Renaming, r.From) = (CopyRenaming.RegularExpression, "("))).Plan()));
    }

    [Theory]
    [InlineData(CopySeries.Letters, "", 0, "A")]
    [InlineData(CopySeries.Letters, "Y", 2, "AA")]
    [InlineData(CopySeries.Letters, "b", 1, "c")]
    [InlineData(CopySeries.Letters, "", 701, "ZZ")]
    [InlineData(CopySeries.Letters, "", 702, "AAA")]
    [InlineData(CopySeries.Numbers, "", 1, "2")]
    [InlineData(CopySeries.Numbers, "009", 1, "010")]
    [InlineData(CopySeries.NumbersWithPoint, "3.", 1, "4.")]
    public void The_series_go_on(CopySeries series, string start, int index, string wanted) => Assert.Equal(wanted, new CopyRule { Series = series, Start = start }.Member(index));

    [Fact]
    public void Rooms_come_with_their_devices_and_group_addresses_of_their_own()
    {
        var copy = Of(Room("Kitchen"), 2, null, (CopyLevel.Associations, r => r.Mode = CopyMode.Create), (CopyLevel.MiddleGroups, r => (r.Mode, r.Number, r.Extension, r.IsAutomatic) = (CopyMode.Create, 1, CopyExtension.Suffix, true)),
            (CopyLevel.BuildingParts, r => (r.Renaming, r.From, r.To) = (CopyRenaming.ReplaceText, "Kitchen", "Room {n:00}")));
        Assert.Equal([CopyLevel.BuildingParts, CopyLevel.Devices, CopyLevel.Associations, CopyLevel.MainGroups, CopyLevel.MiddleGroups, CopyLevel.SubGroups, CopyLevel.Trades], copy.Pages);
        var copies = copy.Make();
        Assert.Equal(["Room 01", "Room 02"], copies.Cast<BuildingPart>().Select(r => r.Name));
        var second = ((BuildingPart)copies[1]).Devices.Of<Device>().Single();
        Assert.Equal("1.1.4", second.IndividualAddressString);
        // The central address stays the same.
        Assert.Equal("0/2/1, 2/1/1", Links(second));
        Assert.Equal(("Kitchen", "Switching2", "DPST-1-1"), (Group("0/2/1").Name, Group("0/2/1").Parent.Name, Group("0/2/1").DatapointTypeObject.Id));
        TakeBack();
        copy.KeepsCentral = false;
        copy[CopyLevel.MiddleGroups].Mode = CopyMode.Keep;
        copy[CopyLevel.SubGroups].Number = 20;
        Assert.Equal(["0/0/21, 2/1/21", "0/0/41, 2/1/41"], copy.Make().Cast<BuildingPart>().Select(r => Links(r.Devices.Of<Device>().Single())));
        TakeBack();
        copy[CopyLevel.Devices].Mode = CopyMode.Lose;
        Assert.All(copy.Make().Cast<BuildingPart>(), r => Assert.Empty(r.Devices.Of<Device>()));
    }

    [Fact]
    public void A_line_comes_with_its_devices_and_their_parameters()
    {
        (Device(1).SerialNumber, Device(1).ParametersLoaded) = ([1, 2, 3, 4, 5, 6], true);
        _model.File.History.Clear();
        var copy = Of(Device(1).Line, 1, null, (CopyLevel.Lines, r => (r.Number, r.Extension, r.Text) = (3, CopyExtension.Suffix, " {n+1}")), (CopyLevel.Associations, r => r.Mode = CopyMode.Lose),
            (CopyLevel.Devices, r => (r.Number, r.Renaming, r.From, r.To) = (10, CopyRenaming.ReplaceText, "Two", "2")));
        Assert.Equal([CopyLevel.Lines, CopyLevel.Segments, CopyLevel.Devices, CopyLevel.Associations, CopyLevel.BuildingParts, CopyLevel.Trades], copy.Pages);
        var line = (Line)Assert.Single(copy.Make());
        Assert.Equal(("1.4", "Living 2"), (line.AddressString, line.Name));
        var d = line.AllDevicesInLine.Of<Device>().Last();
        Assert.Equal(("1.4.12", "2 channels", ""), (d.IndividualAddressString, d.Name, Workbench.SerialOf(d)));
        Assert.Equal(2, d.ActiveComObjectInstanceRefs.Count);
        // It is a device of its own, and nothing is loaded into it yet.
        Assert.False(d.ParametersLoaded);
        Assert.All(line.AllDevicesInLine.Of<Device>(), c => Assert.Equal("", Links(c)));
        // The copies are in the rooms of the originals.
        Assert.Equal(["1.1.1", "1.4.11"], Room("Kitchen").Devices.Of<Device>().Select(c => c.IndividualAddressString));
        Assert.Single(_model.File.History.Undoable);
    }

    [Fact]
    public void An_area_can_bring_new_rooms_with_it()
    {
        var copy = Of(All.Areas.At<Area>(0), 2, null, (CopyLevel.Areas, r => r.Address = CopyAddress.FillUp), (CopyLevel.BuildingParts, r => (r.Mode, r.Extension, r.Text) = (CopyMode.Create, CopyExtension.Suffix, " {n+1}")));
        Assert.Equal(CopyLevel.Areas, copy.Pages[0]);
        Assert.Equal(["2", "3"], copy.Make().Cast<Area>().Select(a => $"{a.Address}"));
        Assert.Equal(["Kitchen", "Kitchen 2", "Kitchen 3"], Room("House").BuildingParts.Of<BuildingPart>().Select(b => b.Name));
        Assert.Equal("2.1.1", Room("Kitchen 2").Devices.Of<Device>().Single().IndividualAddressString);
        TakeBack();
        copy[CopyLevel.BuildingParts].Mode = CopyMode.Lose;
        copy.Make();
        Assert.Equal("1.1.1", Room("Kitchen").Devices.Of<Device>().Single().IndividualAddressString);
    }

    [Fact]
    public void Devices_go_on_in_their_line_or_into_another()
    {
        var both = new ExtendedCopy([Device(0), Device(1)]) { Count = 2 };
        both[CopyLevel.Associations].Mode = CopyMode.Create;
        both[CopyLevel.Devices].Number = 10;
        Assert.DoesNotContain(CopyLevel.Segments, both.Pages);
        var copies = both.Make().Cast<Device>().ToList();
        Assert.Equal(["1.1.11", "1.1.12", "1.1.21", "1.1.22"], copies.Select(d => d.IndividualAddressString));
        // Those of the copies are the next free ones of the same group.
        Assert.Equal(["0/0/3, 2/1/1", "0/0/4", "0/0/5, 2/1/1", "0/0/6"], copies.Select(Links));
        TakeBack();
        var line = All.Areas.At<Area>(0).Lines.Add("Bedroom", 1).Single();
        var there = Of(Device(1), 1, line, (CopyLevel.Segments, r => r.Mode = CopyMode.Create));
        Assert.Equal(CopyLevel.Segments, there.Pages[0]);
        Assert.Equal(("1.2.2", 1), (((Device)there.Make()[0]).IndividualAddressString, ((Device)line.AllDevicesInLine.Of<Device>().Single()).Segment.Number));
    }

    [Fact]
    public void Couplers_and_tunnels_get_what_is_theirs()
    {
        Device(0).Address = 0;
        Device(1).AdditionalAddresses.Add([100, 101]);
        var line = (Line)Of(Device(0).Line, 1, null, (CopyLevel.Devices, r => r.Number = 5)).Make()[0];
        Assert.Equal(["1.2.0", "1.2.7"], line.AllDevicesInLine.Of<Device>().Select(d => d.IndividualAddressString));
        Assert.Equal([105, 106], line.AllDevicesInLine.Of<Device>().Last().AdditionalAddresses.Select(a => (int)a));
        // In the same line the tunnels give way too.
        var copy = (Device)Of(Device(1)).Make()[0];
        Assert.Equal(("1.1.1", "1.1.3, 1.1.4"), (copy.IndividualAddressString, Workbench.TunnelsOf(copy)));
    }

    [Fact]
    public void The_preview_shows_what_there_will_be()
    {
        var copy = Of(Device(1).Line, 1, null, (CopyLevel.Associations, r => r.Mode = CopyMode.Create), (CopyLevel.SubGroups, r => r.Number = 1));
        var text = CopyPreview.TextOf(copy.Plan().Preview()).Replace(Environment.NewLine, "\n", StringComparison.Ordinal);
        Assert.Equal("""
            Topology
            	1  Ground floor
            		1.2  Living *
            			1.2.1  Switch 2-fold
            				1: Channel A – Switch
            					0/0/3  Kitchen *
            					2/1/1  Everything off
            			1.2.2  Two channels
            				2: Channel B – Switch too
            					0/0/4  Hall *
            Group Addresses
            	0  Light
            		0/0  Switching
            			0/0/3  Kitchen *
            			0/0/4  Hall *
            Buildings
            	House
            		Kitchen
            			1.2.1  Switch 2-fold

            """.ReplaceLineEndings("\n"), text);
        copy.Make();
        Assert.Equal(["0/0/3, 2/1/1", "0/0/4"], All.Areas.At<Area>(0).Lines.At<Line>(1).AllDevicesInLine.Of<Device>().Select(Links));
    }

    [Fact]
    public void What_does_not_fit_is_refused()
    {
        Assert.Contains("between 1 and 1000", Refused(() => Of(Main(0), 0).Plan()));
        Assert.Contains("No free address in area 1", Refused(() => Of(Device(0).Line, 20).Make()));
        Assert.Contains("cannot be inserted here", Refused(() => Of(Main(0), 1, Device(0)).Plan()));
        Assert.Contains("Nothing to copy", Refused(() => Of(_model.Project)));
        Assert.Equal(_before.ToString(), _model.File.Data.ToString());
    }

    [Theory]
    [InlineData(GroupAddressStyle.TwoLevel, "0/3 0/4")]
    [InlineData(GroupAddressStyle.Free, "2048 2049")]
    public void Other_styles_of_group_addresses(GroupAddressStyle style, string wanted)
    {
        // The middle groups are gone in both.
        foreach (var main in _model.File.Data.Descendants().Where(e => e.Name.LocalName == "GroupRanges").Elements().ToList())
        {
            var below = main.Elements().ToList();
            foreach (var b in below) { b.Remove(); main.Add(b.Elements().Select(g => new XElement(g))); }
        }
        _model.File.Information.SetAttributeValue("GroupAddressStyle", style);
        var copy = new ExtendedCopy([Main2()]);
        Assert.Equal([CopyLevel.MainGroups, CopyLevel.SubGroups], copy.Pages);
        if (style == GroupAddressStyle.TwoLevel) copy[CopyLevel.MainGroups].Reuses = true;
        var made = copy.Make();
        Assert.Equal(wanted, string.Join(' ', (style == GroupAddressStyle.Free ? ((GroupRange)made[0]).GroupAddresses.Of<GroupAddress>() : made.Cast<GroupAddress>()).Select(g => g.AddressString)));
        GroupRange Main2() => All.GroupRanges.At<GroupRange>(0);
    }

    /// <summary>
    /// A free range may hold addresses beside its ranges. A copy of one of its ranges gets its room behind them, as behind
    /// the other ranges. So no address is in the project twice.
    /// </summary>
    [Fact]
    public void A_free_range_goes_by_the_addresses_beside_the_ranges()
    {
        _model.File.Information.SetAttributeValue("GroupAddressStyle", GroupAddressStyle.Free);
        var light = All.GroupRanges.Of<GroupRange>().Single(r => r.Name == "Light");
        var switching = light.GroupRanges.Of<GroupRange>().Single();
        // Switching has the addresses up to 255. Light gets three of its own right behind it.
        Assert.Equal([256, 257, 258], light.GroupAddresses.Add("Beside", 3, AddressAllocations.StartWith, 256).Select(g => (int)g.Address));
        var made = (GroupRange)Assert.Single(new ExtendedCopy([switching]).Make());
        Assert.Equal((259, 513), ((int)made.RangeStart, (int)made.RangeEnd));
        Assert.Equal([259, 260], made.GroupAddresses.Of<GroupAddress>().Select(g => (int)g.Address));
        // One that is to begin on such an address begins behind them, and behind the copy that is there now.
        var copy = new ExtendedCopy([switching]);
        (copy[CopyLevel.MainGroups].Address, copy[CopyLevel.MainGroups].Number) = (CopyAddress.StartWith, 257);
        made = (GroupRange)Assert.Single(copy.Make());
        Assert.Equal((514, 768), ((int)made.RangeStart, (int)made.RangeEnd));
        var all = All.AllGroupAddresses.Of<GroupAddress>().Select(g => g.Address).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    /// <summary>
    /// Free ranges lie in each other, and each gives addresses by itself. A range and an address beside it that are copied
    /// together look for room in the same addresses, and no address is given twice.
    /// </summary>
    [Fact]
    public void A_range_and_an_address_beside_it_get_addresses_of_their_own()
    {
        _model.File.Information.SetAttributeValue("GroupAddressStyle", GroupAddressStyle.Free);
        var light = All.GroupRanges.Of<GroupRange>().Single(r => r.Name == "Light");
        var beside = light.GroupAddresses.Add("Beside", 1, AddressAllocations.StartWith, 256).Single();
        var copy = new ExtendedCopy([light.GroupRanges.Of<GroupRange>().Single(), beside]);
        copy[CopyLevel.SubGroups].Address = CopyAddress.Append;
        copy.Make();
        // The copy of the range has 257 and 258 in it. The copy of the address goes behind them.
        Assert.Equal([1, 2, 256, 257, 258, 259], All.AllGroupAddresses.Of<GroupAddress>().Select(g => (int)g.Address).Where(a => a < 2048).Order());
    }
}
