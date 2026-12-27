using System.Net;
using System.Xml.Linq;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>What devices in an IP network get from the project besides their program.</summary>
public sealed class IpSettingsTests : IDisposable
{
    private const byte Ip = 5;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly KnxProject _file = KnxProject.Open(Sample.Zip());
    private readonly VirtualBus _bus = new();
    private readonly VirtualDevice _device = new VirtualDevice(0x1102).Empty([0, 0xFA, 1, 2, 3, 4]);
    private readonly VirtualLink _link;

    public IpSettingsTests()
    {
        _bus.Devices.Add(_device);
        _link = new(_bus);
        Make(_device, Ip);
        _device.Set(0, 71, 4, 2, 0, 0, 0, 1, 0, 2, 0, 9, 0, 3, 0, 11);
        Allow(_file, Two, tunnels: 2);
    }

    public void Dispose() => _file.Dispose();

    /// <summary>Gives a device the object for KNXnet/IP, as it comes from the factory.</summary>
    internal static void Make(VirtualDevice device, byte at, byte ways = 6)
    {
        device.Set(at, 1, 4, 2, 0, 11);
        device.Set(at, 51, 4, 2, 0, 0);
        device.Set(at, 53, 4, 2, 0xFF, 0xFF, 0xFF, 0xFF);
        device.Set(at, 55, 17, 1, 4);
        device.Set(at, 56, 17, 1, ways);
        foreach (var id in new byte[] { 60, 61, 62 }) device.Set(at, id, 20, 4, 0, 0, 0, 0);
        device.Set(at, 66, 20, 4, 224, 0, 23, 12);
        device.Set(at, 67, 17, 1, 16);
        device.Set(at, 76, 2, 1, new byte[30]);
    }

    /// <summary>Lets the product data say that a device belongs to the IP network.</summary>
    internal static void Allow(KnxProject file, XElement device, int? tunnels = null)
    {
        file.FindProduct((string?)device.Attribute("ProductRefId"))!.Ancestors().First(e => e.Name.LocalName == "Hardware" && e.Attribute("Id") != null).SetAttributeValue("IsIPEnabled", "true");
        file.ProgramOf(device)!.Xml.SetAttributeValue("AdditionalAddressesCount", tunnels);
    }

    private XElement Two => _file.Data.Descendants(_file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");
    private XElement Installation => _file.Data.Descendants(_file.Ns + "Installation").First();
    private string Flag => (string?)Two.Attribute("MediumConfigLoaded") ?? "";
    private string At(byte property) => Convert.ToHexString(_device.Properties[(Ip, property)].Data);
    private string Shown(byte property) => string.Join('.', _device.Properties[(Ip, property)].Data);

    private void Fix(string? address = "192.168.1.20", string? mask = "255.255.255.0", string? gateway = "192.168.1.1", string how = "Fixed")
    {
        Two.Elements(_file.Ns + "IPConfig").Remove();
        XAttribute? One(string name, string? value) => value == null ? null : new(name, value);
        Two.Add(new XElement(_file.Ns + "IPConfig", One("Assign", how), One("IPAddress", address), One("SubnetMask", mask), One("DefaultGateway", gateway)));
    }
    private void Tunnels(params int[] all)
    {
        Two.Elements(_file.Ns + "AdditionalAddresses").Remove();
        Two.Add(new XElement(_file.Ns + "AdditionalAddresses", all.Select(a => new XElement(_file.Ns + "Address", new XAttribute("Address", a)))));
    }

    private DeviceJob _job = null!;
    private async Task<string> Do(DeviceTask task)
    {
        _job = new(_file, Two, task);
        try { return await _job.Run(_link, cancel: Cancel); }
        finally { _job.Note(); }
    }
    private int Writes(byte property) => _bus.Said.Count(t => t.Service == Service.PropertyValueWrite && t.Data[0] == Ip && t.Data[1] == property);

    [Fact]
    public async Task A_fixed_address_gets_into_the_device_with_all_that_belongs_to_it()
    {
        Fix();
        Tunnels(20, 21);
        Two.SetAttributeValue("Name", "Router im Büro");
        Installation.SetAttributeValue("IPRoutingMulticastAddress", "239.1.2.3");
        Installation.SetAttributeValue("MulticastTTL", 4);
        Assert.Equal("Loaded", await Do(DeviceTask.Program));
        Assert.Equal(("01", "192.168.1.20", "255.255.255.0", "192.168.1.1"), (At(55), Shown(60), Shown(61), Shown(62)));
        Assert.Equal(("239.1.2.3", "04", "11141115"), (Shown(66), At(67), At(53)));
        Assert.Equal("Router im Büro", System.Text.Encoding.Latin1.GetString(_device.Properties[(Ip, 76)].Data).TrimEnd('\0'));
        Assert.Equal("true", Flag);
        Assert.Equal("No differences", await Do(DeviceTask.Compare));

        // What is right already is not written again: a device wears out with each time.
        _bus.All.Clear();
        await Do(DeviceTask.Program);
        Assert.DoesNotContain(_bus.Said, t => t.Service == Service.PropertyValueWrite && t.Data[0] == Ip);
    }

    [Theory, InlineData(6, 12), InlineData(2, 4), InlineData(5, 10), InlineData(0, 4)]
    public async Task An_address_from_the_network_may_come_in_every_way_the_device_knows(int ways, int method)
    {
        Make(_device, Ip, (byte)ways);
        _device.Properties[(Ip, 55)].Data[0] = 1;
        // What is noted with it is only what somebody has seen, and is not written.
        Fix("10.0.0.9", null, null, "Auto");
        await Do(DeviceTask.Program);
        Assert.Equal((method, 0), (_device.Properties[(Ip, 55)].Data[0], Writes(60)));
        // Another automatic way that somebody has chosen in the device stays.
        _device.Properties[(Ip, 55)].Data[0] = 8;
        Assert.Equal("No differences", await Do(DeviceTask.Compare));
        await Do(DeviceTask.Program);
        Assert.Equal(8, _device.Properties[(Ip, 55)].Data[0]);
    }

    [Fact]
    public async Task Comparing_tells_the_settings_in_words()
    {
        await Do(DeviceTask.Program);
        Fix();
        Tunnels(20);
        await Do(DeviceTask.Compare);
        var all = _job.Differences.SelectMany(d => _job.Plan!.Explain(d)).ToList();
        Assert.Equal([("The additional individual addresses", "1.1.20", "15.15.255"), ("The IP assignment method", "static", "automatic"), ("The IP address", "192.168.1.20", "0.0.0.0"),
            ("The subnet mask", "255.255.255.0", "0.0.0.0"), ("The gateway", "192.168.1.1", "0.0.0.0")], all);
        Assert.Equal(0, Writes(60));
    }

    [Fact]
    public async Task Only_a_part_that_has_settings_loads_them_and_begins_again_only_for_a_change()
    {
        await Do(DeviceTask.Program);
        // Without a restart of its own the plan has to add one.
        async Task<int> Restarts(LoadStep[] steps) { var before = _device.Restarts; await using var d = new BusDevice(_link, 0x1102); await new Loader(d, DownloadPlan.Of(_file, Two).Options).Run(steps, null, Cancel); return _device.Restarts - before; }
        Fix();
        LoadStep[] all = [new ConnectStep(), new IpStep(IpSettings.Of(_file, Two)!), new DisconnectStep()];
        Assert.Equal(1, await Restarts(all));
        Assert.Equal(0, await Restarts(all));

        Fix("192.168.1.30");
        await Do(DeviceTask.Groups);
        Assert.Equal("192.168.1.20", Shown(60));
        await Do(DeviceTask.Parameters);
        Assert.Equal(("192.168.1.30", "true"), (Shown(60), Flag));
    }

    [Fact]
    public async Task What_the_device_does_not_have_is_told_only_when_it_was_asked_for()
    {
        foreach (byte id in new byte[] { 67, 76, 51 }) _device.Properties.Remove((Ip, id));
        Assert.Equal("Loaded", await Do(DeviceTask.Program));
        Assert.Equal("true", Flag);
        Fix();
        _device.Properties.Remove((Ip, 62));
        Assert.Equal("Loaded, not accepted by the device: the gateway", await Do(DeviceTask.Program));
        Assert.Equal("", Flag);
        // Without the object there is nothing to write to.
        _device.Set(0, 71, 4, 2, 0, 0, 0, 1, 0, 2, 0, 9, 0, 3);
        Assert.Contains("not accepted by the device: the IP assignment method, the IP address, the subnet mask, the gateway", await Do(DeviceTask.Program), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "255.255.255.0", null, "The fixed IP address of the device is missing")]
    [InlineData("192.168.1.20", null, null, "The subnet mask of the device is missing")]
    [InlineData("192.168.1.20", "255.0.255.0", null, "is not a valid subnet mask")]
    [InlineData("192.168.1.255", "255.255.255.0", null, "is not a valid IP address for a device with the subnet mask")]
    [InlineData("192.168.1.0", "255.255.255.0", null, "is not a valid IP address for a device with the subnet mask")]
    [InlineData("224.0.0.5", "255.255.255.0", null, "is not a valid IP address for a device")]
    [InlineData("192.168.1.20", "255.255.255.0", "192.168.2.1", "is not in the subnet")]
    [InlineData("192.168.1.20", "255.255.255.0", "192.168.1.20", "have the same IP address")]
    public void Settings_that_would_cut_the_device_off_are_refused(string? address, string? mask, string? gateway, string why)
    {
        Fix(address, mask, gateway);
        Assert.Contains(why, Assert.Throws<DownloadException>(() => new DeviceJob(_file, Two, DeviceTask.Program)).Message, StringComparison.Ordinal);
        // The group addresses have nothing to do with it.
        Assert.NotNull(new DeviceJob(_file, Two, DeviceTask.Groups));
    }

    [Fact]
    public void Too_many_tunnels_and_a_wrong_routing_address_are_refused()
    {
        Tunnels(20, 21, 22);
        Assert.Contains("maximum 2", Assert.Throws<DownloadException>(() => IpSettings.Of(_file, Two)).Message, StringComparison.Ordinal);
        Tunnels();
        Installation.SetAttributeValue("IPRoutingMulticastAddress", "192.168.1.1");
        Assert.Contains("must be between 224.0.0.0 and 239.255.255.255", Assert.Throws<DownloadException>(() => IpSettings.Of(_file, Two)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Others_have_no_such_settings()
    {
        Assert.Contains(DownloadPlan.Of(_file, Two).Steps, s => s is IpStep);
        Assert.DoesNotContain(DownloadPlan.Of(_file, Two, DownloadKind.Groups).Steps, s => s is IpStep);
        Assert.DoesNotContain(DownloadPlan.Unload(_file, Two).Steps, s => s is IpStep);
        // The manufacturer does it with steps of its own.
        _file.ProgramOf(Two)!.Xml.SetAttributeValue("IPConfig", "Custom");
        Assert.Null(IpSettings.Of(_file, Two));
        using var file = KnxProject.Open(Sample.Zip());
        Assert.All(file.Data.Descendants(file.Ns + "DeviceInstance"), d => Assert.DoesNotContain(DownloadPlan.Of(file, d).Steps, s => s is IpStep));
    }

    [Fact]
    public void Keys_for_secure_routing_go_with_the_routing_address_of_the_project()
    {
        Installation.SetAttributeValue("IPRoutingBackboneKey", Convert.ToBase64String(new byte[16]));
        Installation.SetAttributeValue("IPRoutingMulticastAddress", "239.1.2.3");
        Assert.Equal("239.1.2.3", $"{SecurityKeys.FromProject(_file).Backbone!.Multicast}");
    }

    [Fact]
    public async Task A_change_marks_the_device_and_undo_takes_the_mark_back()
    {
        var history = _file.History;
        await Do(DeviceTask.Program);
        Assert.Equal("true", Flag);
        foreach (var change in new Action[] { () => Fix(), () => Tunnels(20), () => Two.SetAttributeValue("Name", "New"), () => Installation.SetAttributeValue("MulticastTTL", 3) })
        {
            history.Do("Change", change);
            Assert.Equal("", Flag);
            history.Undo();
            Assert.Equal("true", Flag);
        }
        history.Do("Comment", () => Two.SetAttributeValue("Comment", "Behind the door"));
        Assert.Equal("true", Flag);
        // All the rest is loaded, so the shortest way is with the parameters.
        history.Do("Change", () => Fix());
        await Do(DeviceTask.Partial);
        Assert.Equal(("true", "192.168.1.20"), (Flag, Shown(60)));
    }
}

public sealed partial class CouplerTests
{
    /// <summary>A router takes the routing address of the network above it, and its lines may differ.</summary>
    [Fact]
    public async Task A_router_gets_its_IP_settings_with_the_rest()
    {
        using var house = new House(0x091A);
        var (ns, router) = (house.File.Ns, house.Couplers[0x1100].Device);
        IpSettingsTests.Make(router, 2);
        IpSettingsTests.Allow(house.File, house.Element(0x1100));
        house.Element(0x1100).Add(new XElement(ns + "IPConfig", new XAttribute("Assign", "Fixed"), new XAttribute("IPAddress", "10.0.0.5"), new XAttribute("SubnetMask", "255.0.0.0")));
        var main = house.Element(0x1000).Parent!;
        main.SetAttributeValue("IPRoutingMulticastAddress", "239.0.0.1");
        IPAddress Multicast(ushort coupler) => new(IpSettings.Of(house.File, house.Element(coupler))!.Single(s => s.Property == IpSetting.Multicast).Data);
        // The main line is a cable here, so its address does not count.
        Assert.Equal("224.0.23.12", $"{Multicast(0x1100)}");
        main.SetAttributeValue("MediumTypeRefId", "MT-5");
        Assert.Equal(("239.0.0.1", "224.0.23.12", "224.0.23.12"), ($"{Multicast(0x1100)}", $"{Multicast(0x1000)}", $"{Multicast(0x2100)}"));

        await house.Load(0x1100);
        Assert.Equal([10, 0, 0, 5], router.Properties[(2, 60)].Data);
        Assert.Equal([239, 0, 0, 1], router.Properties[(2, 66)].Data);
        Assert.Equal((1, 1), (router.Restarts, house.Couplers[0x1100].State(1)));
        Assert.Equal(FilterTable.Of(house.File, house.Element(0x1100)).RoutedAddresses, house.Couplers[0x1100].InTable);
        var job = house.Job(0x1100, DeviceTask.Compare);
        await job.Run(house.Link, cancel: Cancel);
        Assert.Empty(job.Differences);
    }

    /// <summary>A house whose routers can all talk secured; the one of line 1.1 has its tool key already.</summary>
    private static (House House, VirtualDevice Router, VirtualLink Link, XElement Installation) Secured()
    {
        var house = new House(0x091A);
        var (ns, router) = (house.File.Ns, house.Couplers[0x1100].Device);
        IpSettingsTests.Make(router, 2);
        router.Set(2, 95, 4, 2, 0x07, 0xD0);
        router.Set(0, 56, 4, 2, 0, 220);
        (router.ToolKey, router.SecureRouting) = ([.. Enumerable.Range(1, 16).Select(i => (byte)i)], (new byte[16], 0));
        IpSettingsTests.Allow(house.File, house.Element(0x1100));
        // All five have the same product, and are in the IP network with it.
        foreach (var a in house.Couplers.Keys) house.Element(a).Add(new XElement(ns + "Security", new XAttribute("ToolKey", Convert.ToBase64String(router.ToolKey))));
        var installation = house.File.Data.Descendants(ns + "Installation").First();
        installation.SetAttributeValue("IPRoutingBackboneKey", Convert.ToBase64String([.. Enumerable.Range(0x40, 16).Select(i => (byte)i)]));
        installation.SetAttributeValue("IPRoutingLatencyTolerance", 1000);
        return (house, router, new(house.Couplers[0x1100].Main, 220, address: 0x10FA), installation);
    }

    [Fact]
    public async Task A_router_gets_the_key_for_secure_routing_over_its_own_secured_connection()
    {
        var (house, router, link, installation) = Secured();
        using var h = house;
        await using var l = link;
        async Task<DeviceJob> Do(DeviceTask task) { var job = house.Job(0x1100, task); await job.Run(link, cancel: Cancel); job.Note(); return job; }
        house.Couplers[0x1100].Main.All.Clear();
        await Do(DeviceTask.Program);
        Assert.Equal(IpSettings.KeyOf(installation), router.SecureRouting!.Value.Key);
        Assert.Equal(1, router.SecureRouting.Value.Version);
        Assert.Equal([0x03, 0xE8], router.Properties[(2, 95)].Data);
        Assert.Equal("true", (string?)house.Element(0x1100).Attribute("MediumConfigLoaded"));
        // Nobody on the line has seen it.
        Assert.DoesNotContain(house.Couplers[0x1100].Main.All, t => t.Data.IndexOf(new byte[] { 0x40, 0x41, 0x42, 0x43 }) >= 0);
        Assert.Empty((await Do(DeviceTask.Compare)).Differences);

        // Another one has opened it.
        router.SecureRouting = (router.SecureRouting.Value.Key, 0);
        var compared = await Do(DeviceTask.Compare);
        Assert.Equal(("Secure routing", "on", "off"), compared.Plan!.Explain(Assert.Single(compared.Differences)).Single());
        await Do(DeviceTask.Parameters);
        Assert.Equal(1, router.SecureRouting.Value.Version);
        installation.SetAttributeValue("IPRoutingBackboneSecurity", "Off");
        await Do(DeviceTask.Parameters);
        Assert.Equal(0, router.SecureRouting.Value.Version);
    }

    [Fact]
    public async Task Without_the_key_routing_is_not_secured()
    {
        var (house, router, link, _) = Secured();
        using var h = house;
        await using var l = link;
        router.SecureRouting = null;
        var job = house.Job(0x1100, DeviceTask.Program);
        Assert.Equal("Loaded, not accepted by the device: the backbone key, secure routing", await job.Run(link, cancel: Cancel));
        job.Note();
        Assert.Null(house.Element(0x1100).Attribute("MediumConfigLoaded"));
    }

    [Fact]
    public void Routers_talk_secured_only_when_all_of_them_can()
    {
        var (house, _, link, installation) = Secured();
        using var h = house;
        var (ns, history) = (house.File.Ns, house.File.History);
        byte[] Told(ushort a) => [.. IpSettings.Of(house.File, house.Element(a))!.Where(s => s.Property is 91 or 94 or 95).Select(s => s.Property)];
        void Loaded() => history.Quietly(() => { foreach (var a in house.Couplers.Keys) house.Element(a).SetAttributeValue("MediumConfigLoaded", "true"); });
        int Marked() => house.Couplers.Keys.Count(a => house.Element(a).Attribute("MediumConfigLoaded") == null);
        Assert.Equal(new byte[] { 91, 95, 94 }, Told(0x1100));

        // One loses its key: the others have to talk openly with it again.
        Loaded();
        history.Do("Open one", () => house.Element(0x2100).Element(ns + "Security")!.Remove());
        Assert.Equal(5, Marked());
        Assert.Equal(new byte[] { 94 }, Told(0x1100));
        Assert.Equal(0, IpSettings.Of(house.File, house.Element(0x1100))!.Single(s => s.Property == 94).Data[0]);
        Assert.Empty(Told(0x2100));
        history.Quietly(() => installation.SetAttributeValue("IPRoutingBackboneSecurity", "On"));
        Assert.Equal(new byte[] { 91, 95, 94 }, Told(0x1100));
        Assert.Contains("this device is not", Assert.Throws<DownloadException>(() => Told(0x2100)).Message, StringComparison.Ordinal);
        history.Undo();
        Assert.Equal(0, Marked());

        history.Do("Another key", () => installation.SetAttributeValue("IPRoutingBackboneKey", Convert.ToBase64String(new byte[16])));
        Assert.Equal(5, Marked());
        // On a line with a routing address of its own the common key must not be used.
        var main = house.Element(0x1000).Parent!;
        main.SetAttributeValue("MediumTypeRefId", "MT-5");
        main.SetAttributeValue("IPRoutingMulticastAddress", "239.0.0.1");
        Assert.Equal(new byte[] { 94 }, Told(0x1100));
        Assert.Equal(new byte[] { 91, 95, 94 }, Told(0x2100));
    }

    /// <summary>What belongs to the network goes into all devices there, and no step of one of them tells of it.</summary>
    [Fact]
    public void What_was_loaded_since_a_step_is_marked_when_it_is_taken_back()
    {
        var (house, _, link, installation) = Secured();
        using var h = house;
        var (ns, history) = (house.File.Ns, house.File.History);
        void Loaded(params IEnumerable<ushort> which) => history.Quietly(() => { foreach (var a in which) house.Element(a).SetAttributeValue("MediumConfigLoaded", "true"); });
        int Marked() => house.Couplers.Keys.Count(a => house.Element(a).Attribute("MediumConfigLoaded") == null);
        foreach (var what in new Action[]
        {
            () => installation.SetAttributeValue("IPRoutingBackboneKey", Convert.ToBase64String(new byte[16])),
            // It loses its key, and all have to talk openly with it.
            () => house.Element(0x2100).Element(ns + "Security")!.Remove(),
        })
        {
            Loaded(house.Couplers.Keys);
            history.Do("Change", what);
            Assert.Equal(5, Marked());
            history.Undo();
            Assert.Equal(0, Marked());
            history.Redo();
            Loaded(house.Couplers.Keys);
            history.Undo();
            Assert.Equal(5, Marked());
            // Only two of them are loaded, and the others still have what they had.
            Loaded(house.Couplers.Keys);
            history.Do("Change once more", what);
            Loaded(0x1100, 0x2100);
            history.Undo();
            Assert.Equal(2, Marked());
        }
        // The name of one is its own.
        Loaded(house.Couplers.Keys);
        history.Do("Name", () => house.Element(0x1100).SetAttributeValue("Name", "Router"));
        Assert.Equal(1, Marked());
        Loaded(0x1100);
        history.Undo();
        Assert.Null(house.Element(0x1100).Attribute("MediumConfigLoaded"));
        Assert.Equal(1, Marked());
    }
}
