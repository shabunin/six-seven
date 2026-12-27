using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>What can be done with a project in the workplace, without its window.</summary>
public sealed class WorkTests : IDisposable
{
    private readonly Model _model = Sample.Open();
    private readonly XElement _before;
    private readonly string _folder = Directory.CreateTempSubdirectory("six-work-").FullName;

    public WorkTests() => _before = new(_model.File.Data);
    public void Dispose() { _model.File.Dispose(); Directory.Delete(_folder, true); }

    private Installation All => _model.Project.DefaultInstallation;
    private Device Device(int n) => All.AllDevices.Of<Device>().ElementAt(n);
    private ComObjectInstanceRef Object(int device, int n) => Device(device).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().ElementAt(n);
    private GroupAddress Group(string address) => All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.AddressString == address);
    private BuildingPart Room(string name) => _model.File.Data.Descendants().Where(e => e.Name.LocalName == "Space").Select(_model.Wrap<BuildingPart>).Single(b => b.Name == name);
    private static string Refused(Action work) => Assert.Throws<ValueException>(work).Message;

    /// <summary>One step of the history has done it all, and takes it all back.</summary>
    private void TakeBack()
    {
        Assert.Single(_model.File.History.Undoable);
        _model.File.History.Undo();
        Assert.Equal(_before.ToString(), _model.File.Data.ToString());
    }

    [Fact]
    public void A_device_gets_another_address()
    {
        Workbench.SetAddress(Device(0), "7");
        Assert.Equal("1.1.7", Device(0).IndividualAddressString);
        TakeBack();
        Assert.Contains("1.1.2 is in use: Two channels", Refused(() => Workbench.SetAddress(Device(0), "1.1.2")));
        Assert.Contains("Line 1.2 does not exist", Refused(() => Workbench.SetAddress(Device(0), "1.2.1")));
        Assert.Contains("is not a valid individual address", Refused(() => Workbench.SetAddress(Device(0), "1.1.300")));
        All.Areas.At<Area>(0).Lines.Add("Bedroom", 1);
        var d = Device(0);
        Workbench.SetAddress(d, "1.2.1");
        Assert.Equal("1.2.1", d.IndividualAddressString);
        Assert.Equal("Bedroom", d.Line.Name);
    }

    [Theory]
    [InlineData("1/2/3", 0x0A03)]
    [InlineData(" 31/7/255 ", 0xFFFF)]
    [InlineData("1/515", 0x0A03)]
    [InlineData("2563", 0x0A03)]
    public void Group_addresses_are_read_in_all_forms(string text, int address) => Assert.Equal(address, Workbench.ReadGroupAddress(text));

    [Theory]
    [InlineData("0/0/0")]
    [InlineData("32/0/0")]
    [InlineData("1/8/0")]
    [InlineData("a/b")]
    [InlineData("")]
    public void What_is_no_group_address_is_refused(string text) => Assert.Contains("is not a valid group address", Refused(() => Workbench.ReadGroupAddress(text)));

    [Fact]
    public void A_group_object_is_linked_by_writing_addresses()
    {
        var o = Object(1, 0);
        Assert.Equal("Channel A", o.Text);
        Workbench.SetLinks(o, "3/4/5, 0/0/1");
        Assert.Equal("3/4/5, 0/0/1", Workbench.LinksOf(o));
        Assert.Equal("Channel A, Switch", Group("3/4/5").Name);
        // A new address takes the type of the object.
        Assert.Equal("DPST-1-1", Group("3/4/5").DatapointTypeObject.Id);
        TakeBack();
        Workbench.SetLinks(Object(0, 0), "2/1/1; 0/0/1");
        Assert.Equal("2/1/1, 0/0/1", Workbench.LinksOf(Object(0, 0)));
        Workbench.SetLinks(Object(0, 0), "");
        Assert.Equal("", Workbench.LinksOf(Object(0, 0)));
    }

    [Fact]
    public void Objects_of_another_size_are_refused()
    {
        var g = All.GroupRanges.At<GroupRange>(0).GroupRanges.At<GroupRange>(0).GroupAddresses.Add("Level", 1).First();
        g.DatapointTypeObject = _model.Find("DPST-5-1")!;
        Assert.Equal("Size mismatch: 0/0/3 has 1 byte, 1: Channel A has 1 bit.", Refused(() => Workbench.Link([Object(0, 0)], [g])));
    }

    [Fact]
    public void A_group_address_moves_into_another_group()
    {
        var g = Group("0/0/1");
        Workbench.SetAddress(g, "5/1/9");
        Assert.Equal("5/1/9", g.AddressString);
        Assert.Equal("5/1/9, 2/1/1", Workbench.LinksOf(Object(0, 0)));
        TakeBack();
        Assert.Contains("0/0/2 is in use: Hall", Refused(() => Workbench.SetAddress(Group("0/0/1"), "0/0/2")));
    }

    [Fact]
    public void Deleting_takes_what_refers_to_it()
    {
        Assert.Equal((2, 0), Workbench.Within([All.Areas.At<Area>(0)]));
        Workbench.Delete([Group("0/0/1"), Device(1)]);
        Assert.Equal("2/1/1", Workbench.LinksOf(Object(0, 0)));
        Assert.Equal(1, All.AllDevices.Count);
        TakeBack();
    }

    [Fact]
    public void Things_are_pasted_where_they_fit()
    {
        var (d, kitchen, house) = (Device(0), Room("Kitchen"), Room("House"));
        Assert.False(Workbench.CanPaste([Group("0/0/1")], d));
        Assert.True(Workbench.CanPaste([Group("0/0/1")], Object(1, 0)));
        var copy = (Device)Assert.Single(Workbench.Paste([d], d, false));
        Assert.Equal("1.1.3", copy.IndividualAddressString);
        Assert.Equal("0/0/1, 2/1/1", Workbench.LinksOf(copy.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First()));
        Assert.Equal(kitchen, copy.Building);
        TakeBack();
        // Cutting and pasting into a room puts the device itself there.
        Workbench.Paste([d], house, true);
        Assert.Equal(house, d.Building);
        TakeBack();
        Workbench.Paste([Group("0/0/2")], Object(1, 0), false);
        Assert.Equal("0/0/2", Workbench.LinksOf(Object(1, 0)));
        TakeBack();
        Workbench.Paste([kitchen], new Place(All, Part.Buildings), true);
        Assert.Equal(["House", "Kitchen"], All.Buildings.Of<BuildingPart>().Select(b => b.Name));
        TakeBack();
        var group = (GroupRange)Assert.Single(Workbench.Paste([All.GroupRanges.At<GroupRange>(0).GroupRanges.At<GroupRange>(0)], All.GroupRanges.At<GroupRange>(1), false));
        Assert.Equal("2/0/1", group.GroupAddresses.At<GroupAddress>(0).AddressString);
    }

    [Fact]
    public void What_a_device_has_can_be_given_to_another()
    {
        var (from, to) = (Device(0), Device(1));
        // Asked for before, so that they have to hear of the change.
        var values = to.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().ToDictionary(p => p.RefId, p => p);
        var was = values.ToDictionary(v => v.Key, v => $"{v.Value.Value}");
        Assert.NotEqual(from.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Select(p => $"{p.RefId} {p.Value}"), was.Select(v => $"{v.Key} {v.Value}"));
        Assert.NotEqual(Workbench.LinksOf(Object(0, 0)), Workbench.LinksOf(Object(1, 0)));
        Assert.True(PasteOnto.CanPaste([from], [to]));
        Assert.False(PasteOnto.CanPaste([from], [from, to]));

        new PasteOnto { From = from, To = [to], Parameters = true, Texts = true, Links = LinkRule.Replace }.Make();
        Assert.Equal(from.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Select(p => $"{p.RefId} {p.Value}"), to.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Select(p => $"{p.RefId} {p.Value}"));
        Assert.Equal(from.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => $"{o.RefId} {o.Description} {Workbench.LinksOf(o)}"), to.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => $"{o.RefId} {o.Description} {Workbench.LinksOf(o)}"));
        Assert.Equal("Two channels", to.Name);
        TakeBack();
        Assert.Equal(was, values.ToDictionary(v => v.Key, v => $"{v.Value.Value}"));
    }

    [Fact]
    public void What_an_app_keeps_with_a_device_lies_in_a_file_and_goes_with_it()
    {
        string[] Files() => [.. _model.File.Archive.Names.Where(n => n.Contains("/BinaryData/")).Order(StringComparer.Ordinal)];
        var kept = Device(0).BinaryDatas.Add("Dali-Store.1");
        kept.Data = [1, 2, 3];
        // This is how ETS names them.
        Assert.Equal(["P-0001/BinaryData/P-0001-0_DI-1_Dali.2DStore.2E1.dat"], Files());
        Assert.Equal([1, 2, 3], Device(0).BinaryDatas["Dali-Store.1"].Data);

        var copy = All.AllDevices.Copy([Device(0)], 1).Single();
        Assert.Equal([1, 2, 3], copy.BinaryDatas["Dali-Store.1"].Data);
        Assert.Equal(2, Files().Length);
        _model.Remove([copy.Xml]);
        Assert.Single(Files());

        new PasteOnto { From = Device(0), To = [Device(1)], Parameters = true }.Make();
        Assert.Equal([1, 2, 3], Device(1).BinaryDatas["Dali-Store.1"].Data);
        Assert.Contains("P-0001/BinaryData/P-0001-0_DI-2_Dali.2DStore.2E1.dat", Files());
        while (_model.File.History.Undoable.Count > 0) _model.File.History.Undo();
        Assert.Empty(Files());

        Device(0).BinaryDatas.Add("Secret").DoNotCopy = true;
        Assert.Empty(All.AllDevices.Copy([Device(0)], 1).Single().BinaryDatas);
    }

    [Fact]
    public void Links_can_be_added_to_those_of_another_device()
    {
        var both = Object(0, 0).Connectors.Of<Connector>().Concat(Object(1, 0).Connectors.Of<Connector>()).Select(c => c.GroupAddress.AddressString).Distinct().Order().ToList();
        var parameters = Device(1).ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Select(p => $"{p.Value}").ToList();
        var (made, _) = new PasteOnto { From = Device(0), To = [Device(1)], Links = LinkRule.Add }.Make();
        Assert.True(made > 0);
        Assert.Equal(both, Object(1, 0).Connectors.Of<Connector>().Select(c => c.GroupAddress.AddressString).Order());
        Assert.Equal(parameters, Device(1).ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Select(p => $"{p.Value}"));
        TakeBack();
    }

    [Fact]
    public void All_forms_for_adding_work()
    {
        foreach (var form in Forms.Adding)
        {
            if (form is not { } f) continue;
            object target = f.Header switch { "_Function…" or "Building _part…" => Room("Kitchen"), "M_iddle group…" => All.GroupRanges.At<GroupRange>(1), _ => Device(0) };
            var ask = f.Make(ProjectWorkspace.Of(_model), target)!;
            foreach (var l in ask.Lines.OfType<TextLine>().Where(l => l.Label == "Name")) l.Text = "Added";
            var made = Assert.Single(ask.Do());
            Assert.Equal("Added", made.Read("Name"));
            TakeBack();
        }
    }

    [Fact]
    public void Properties_can_be_set_for_several_at_once()
    {
        var lines = Fields.Lines([Device(0), Device(1)]);
        Assert.DoesNotContain(lines, l => l.Label == "Address");
        var name = lines.OfType<TextLine>().Single(l => l.Label == "Name");
        Assert.Equal(("", "Multiple values"), (name.Text, name.Hint));
        name.Text = "Both";
        Assert.Equal(("Both", "Both"), (Device(0).Name, Device(1).Name));
        TakeBack();
        var room = Fields.Lines([Device(1)]).OfType<ChoiceLine>().Single(l => l.Label == "Room");
        Assert.Equal(["(none)", "House", "House / Kitchen"], room.Choices.Select(c => c.Text));
        room.Chosen = room.Choices[2];
        Assert.Equal("Kitchen", Device(1).Building.Name);
        TakeBack();
        var address = Fields.Lines([Device(1)]).OfType<TextLine>().Single(l => l.Label == "Address");
        address.Text = "1.1.1";
        Assert.StartsWith("1.1.1 is in use", address.Error, StringComparison.Ordinal);
        Assert.Equal("1.1.2", address.Text);
    }

    [Fact]
    public void A_device_in_an_IP_network_has_more_to_set()
    {
        TextLine Line(string label, DomObject? of = null) => Fields.Lines([of ?? Device(0)]).OfType<TextLine>().Single(l => l.Label == label);
        Assert.DoesNotContain(Fields.Lines([Device(0)]), l => l.Label == "IP address");
        Assert.True(ProjectTree.NeedsDownload(Device(0)));
        (Device(0).IndividualAddressLoaded, Device(0).ApplicationProgramLoaded, Device(0).ParametersLoaded, Device(0).CommunicationPartLoaded) = (true, true, true, true);
        Assert.False(ProjectTree.NeedsDownload(Device(0)));
        _model.File.FindProduct(Device(0).Product.Id)!.Ancestors().First(e => e.Name.LocalName == "Hardware" && e.Attribute("Id") != null).SetAttributeValue("IsIPEnabled", "true");
        Assert.True(ProjectTree.NeedsDownload(Device(0)));
        // The program tells how many tunnels there are.
        Assert.DoesNotContain(Fields.Lines([Device(0)]), l => l.Label == "Tunnel addresses");
        _model.File.ProgramOf(Device(0).Element())!.Xml.SetAttributeValue("AdditionalAddressesCount", 2);

        var from = Fields.Lines([Device(0)]).OfType<ChoiceLine>().Single(l => l.Label == "IP address from");
        Assert.Equal(["The network", "The project"], from.Choices.Select(c => c.Text));
        from.Chosen = from.Choices[1];
        Line("IP address").Text = "192.168.1.20";
        Line("Subnet mask").Text = "255.255.255.0";
        var ip = Device(0).IpConfig;
        Assert.Equal((IpConfigAssignments.Fixed, "192.168.1.20", "255.255.255.0", ""), (ip.Assign, $"{ip.IpAddress}", $"{ip.SubnetMask}", Line("Gateway").Text));
        var wrong = Line("IP address");
        wrong.Text = "192.168.1";
        Assert.StartsWith("“192.168.1” is not a valid IP address", wrong.Error, StringComparison.Ordinal);
        Line("IP address").Text = "";
        Assert.Null(Device(0).Read("IPConfig/IPAddress"));

        Line("Tunnel addresses").Text = "1.1.20, 21";
        Assert.Equal("1.1.20, 1.1.21", Line("Tunnel addresses").Text);
        Assert.Equal(["20", "21"], Device(0).Element().Descendants().Where(e => e.Parent!.Name.LocalName == "AdditionalAddresses").Select(e => (string?)e.Attribute("Address")));
        Device(0).AdditionalAddressInfos[0].Name = "Visualisation";
        Workbench.SetTunnels(Device(0), "1.1.22");
        Assert.Equal(("Visualisation", 1), (Device(0).AdditionalAddressInfos[0].Name, Device(0).AdditionalAddresses.Count));
        Assert.Contains("1.1.2 is in use", Refused(() => Workbench.SetTunnels(Device(0), "1.1.2")), StringComparison.Ordinal);
        Assert.Contains("only 2 tunnels", Refused(() => Workbench.SetTunnels(Device(0), "20 21 22")), StringComparison.Ordinal);
        Assert.Contains("is not a valid address on the line of the device", Refused(() => Workbench.SetTunnels(Device(0), "1.2.20")), StringComparison.Ordinal);
        Assert.Contains("1.1.22 is in use by a tunnel", Refused(() => Workbench.SetAddress(Device(1), "1.1.22")), StringComparison.Ordinal);

        var line = Device(0).Line;
        Assert.DoesNotContain(Fields.Lines([line]), l => l.Label == "Routing address");
        line.Element().SetAttributeValue("MediumTypeRefId", "MT-5");
        Assert.Equal("224.0.23.12", Line("Routing address", line).Text);
        Line("Routing address", All).Text = "239.1.2.3";
        Assert.Equal("239.1.2.3", Line("Routing address", line).Text);
        Line("Routing reach (TTL)", line).Text = "3";
        Assert.Equal((3, 16), (line.MulticastTtl, All.MulticastTtl));
        Line("Routing address", line).Text = "239.0.0.9";
        Line("Routing address", line).Text = "";
        Assert.Null(line.Read("IPRoutingMulticastAddress"));
        // A key belongs to one routing address.
        Assert.Contains("no backbone key", Refused(() => Workbench.SetRoutingSecurity(All, IpRoutingBackboneSecurity.On)), StringComparison.Ordinal);
        Assert.Null(All.Read("IPRoutingBackboneKey"));
        All.IpRoutingBackboneKey = new byte[16];
        Workbench.SetRouting(All, "239.1.2.3");
        Assert.Equal(new byte[16], All.IpRoutingBackboneKey);
        Workbench.SetRouting(All, "239.1.2.4");
        Assert.NotEqual(new byte[16], All.IpRoutingBackboneKey);
        var security = Fields.Lines([_model.Project]).OfType<ChoiceLine>().Single(l => l.Label == "Routing security");
        security.Chosen = security.Choices[1];
        Assert.Equal(IpRoutingBackboneSecurity.On, All.IpRoutingBackboneSecurity);
        Assert.Contains("between 224.0.23.12 and", Refused(() => Workbench.ReadMulticast("10.0.0.1")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_library_knows_the_products_of_a_folder()
    {
        File.WriteAllBytes(Path.Combine(_folder, "some.knxprod"), Sample.Zip(maker: "M-00FB").ToArray());
        File.WriteAllText(Path.Combine(_folder, "broken.knxprod"), "nothing");
        var library = new ProductLibrary(Path.Combine(_folder, "notes"));
        Assert.Null(library.Master);
        await library.Add([_folder]);
        var product = Assert.Single(library.Entries);
        Assert.NotNull(library.Master);
        // It is there at once the next time.
        Assert.Equal(product.Id, Assert.Single(new ProductLibrary(Path.Combine(_folder, "notes")).Entries).Id);

        // With the master data that it found a new project can be made.
        Model? m = null;
        var ask = Forms.NewProject(library.Master, f => m = new(f));
        ask.Do();
        var room = m!.Project.DefaultInstallation.Buildings.Add("Kitchen", BuildingPartType.Room).First();
        var made = Workbench.AddDevices(ProjectWorkspace.Of(m), product, room, 2);
        Assert.Equal(["1.1.1", "1.1.2"], made.Select(d => d.IndividualAddressString));
        Assert.All(made, d => Assert.Equal("Kitchen", d.Building.Name));
        Assert.All(made, d => Assert.Equal(1, d.ActiveComObjectInstanceRefs.Count));
        m.File.History.Undo();
        Assert.Equal((0, null), (m.Project.DefaultInstallation.AllDevices.Count, m.File.FindProduct(product.Id)));
        await library.Forget();
        Assert.Empty(library.Entries);
    }

    [Fact]
    public void One_thing_is_told_in_the_singular() =>
        Assert.Equal("0 devices, 1 device, 2 devices, 1 entry, 2 entries", string.Join(", ", Workbench.Some(0, "device"), Workbench.Some(1, "device"), Workbench.Some(2, "device"),
            Workbench.Some(1, "entry", "entries"), Workbench.Some(2, "entry", "entries")));
}
