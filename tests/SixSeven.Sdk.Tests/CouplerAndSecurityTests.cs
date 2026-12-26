using System.Xml.Linq;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>Tests for KNX Data Secure Object 17 commissioning and line/area coupler filter tables.</summary>
public sealed class CouplerAndSecurityTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static byte[] Key(byte seed) => [.. Enumerable.Range(0, 16).Select(i => (byte)(seed + i))];

    /// <summary>
    /// The certificate of a device is among what is told of the project, and not among its devices: an app puts it there
    /// through the SDK, and other KNX tools look for it there. The key to take the device into service comes from there.
    /// </summary>
    [Fact]
    public void The_key_of_a_device_is_that_of_its_certificate()
    {
        var model = Sample.Open();
        using var file = model.File;
        byte[] serial = [0x00, 0xFA, 1, 2, 3, 4];
        var device = model.Project.DefaultInstallation.AllDevices.Of<Device>().First(d => d.IndividualAddress == 0x1101);
        device.SerialNumber = serial;
        Assert.Null(SecurityPlan.Of(file, device.Xml).Fdsk);
        model.Project.DeviceCertifcates.Add(Sample.Certificate(serial, Key(0x10)));
        Assert.Equal(Key(0x10), SecurityPlan.Of(file, device.Xml).Fdsk);
        Assert.Equal(Key(0x10), SecurityPlan.FdskOf(file, serial));
        // The keys for the bus are the same ones.
        var known = Assert.Single(SecurityKeys.FromProject(file).Devices);
        Assert.Equal(0x1101, known.Address);
        Assert.Equal(Key(0x10), known.Fdsk);
    }

    [Fact]
    public async Task Data_secure_commissioning_switches_from_fdsk_to_tool_key_and_loads_tables()
    {
        var model = Sample.Open();
        using var file = model.File;
        var ns = file.Ns;
        var fdsk = Key(0x10);
        var toolKey = Key(0x20);
        var groupKey = Key(0x30);

        // Configure device 1.1.1 with serial, FDSK certificate, ToolKey, and a secured GroupAddress.
        var dev1 = model.Project.DefaultInstallation.AllDevices.Of<Device>().First(d => d.IndividualAddress == 0x1101);
        var serial = new byte[] { 0x00, 0xFA, 1, 2, 3, 4 };
        dev1.Xml.SetAttributeValue("SerialNumber", Convert.ToBase64String(serial));
        dev1.Xml.Add(new XElement(ns + "Security", new XAttribute("ToolKey", Convert.ToBase64String(toolKey))));
        model.Project.DeviceCertifcates.Add(Sample.Certificate(serial, fdsk));

        // Mark group address 0/0/1 (linked to 1.1.1 and 1.1.2) as secured.
        var dev2 = model.Project.DefaultInstallation.AllDevices.Of<Device>().First(d => d.IndividualAddress == 0x1102);
        dev2.Xml.Descendants(ns + "ComObjectInstanceRef").First().SetAttributeValue("Links", "GA-1 GA-2");
        var ga = file.Data.Descendants(ns + "GroupAddress").First(g => (string?)g.Attribute("Address") == "1");
        ga.SetAttributeValue("Key", Convert.ToBase64String(groupKey));

        var plan = SecurityPlan.Of(file, dev1.Xml);
        Assert.True(plan.IsSecure);
        Assert.Equal(toolKey, plan.ToolKey);
        Assert.Equal(fdsk, plan.Fdsk);
        Assert.Equal(groupKey, Assert.Single(plan.GroupKeys).Value);
        Assert.Equal([(ushort)0x1102], plan.Senders);

        // The key goes with the place of its group address, the device with the number it has used last.
        var image = new DeviceImage(file, dev1.Xml);
        var tables = plan.Tables(image, a => a == 0x1102 ? 0x010203040506UL : 0);
        Assert.Equal([0, 1, .. groupKey], tables.GroupKeys);
        Assert.Equal([0x11, 0x02, 1, 2, 3, 4, 5, 6], tables.Senders);
        Assert.Equal([3, 0], tables.Flags);

        // It comes with the key of its certificate, and with the security mode off; its address is another one yet.
        var vdev = new VirtualDevice(0xFFFF) { ToolKey = fdsk, IsSecured = false }.Empty(serial);
        vdev.Set(0, 56, 4, 2, 0, 220);
        vdev.Security[53] = (18, new byte[36]);
        var bus = new VirtualBus { Devices = { vdev } };
        await using var link = new VirtualLink(bus, 220);

        Assert.Equal("Loaded", await new DeviceJob(file, dev1.Xml, DeviceTask.All).Run(link, cancel: Cancel));
        Assert.Equal((0x1101, true), (vdev.Address, vdev.IsSecured));
        Assert.Equal(toolKey, vdev.ToolKey);
        Assert.Equal([(byte)0, 2, 1], vdev.SecurityStates);
        Assert.Equal([0, 1, .. groupKey], vdev.Security[53].Data);
        Assert.Equal([0x11, 0x02, 0, 0, 0, 0, 0, 0], vdev.Security[54].Data);
        Assert.Equal([3, 0], vdev.Security[61].Data);
        // Its own number was small, and is one of today now.
        Assert.InRange(vdev.LastSequence, 280_000_000_000UL, SecurityRing.Now + 1000);
        // Nobody can read the new key on the bus, and no address was given without a key.
        Assert.DoesNotContain(bus.All, t => t.Content.AsSpan().IndexOf(toolKey) >= 0 || t.Content.AsSpan().IndexOf(groupKey) >= 0);
        Assert.DoesNotContain(bus.All, t => t.Service is Service.IndividualAddressWrite or Service.IndividualAddressSerialNumberWrite);

        // Now it is secured: a part is loaded, and another address is given with its key.
        vdev.OnlyProperties = true;
        await new DeviceJob(file, dev1.Xml, DeviceTask.Groups).Run(link, cancel: Cancel);
        Assert.Equal([(byte)0, 2, 1, 0, 2, 1], vdev.SecurityStates);
        await link.Send(Telegram.ToAll(Service.IndividualAddressSerialNumberWrite, [.. serial, 0x11, 0x33, 0, 0, 0, 0]), Cancel);
        Assert.Equal(0x1101, vdev.Address);
        dev1.Xml.SetAttributeValue("Address", "9");
        await new DeviceJob(file, dev1.Xml, DeviceTask.AddressBySerial).Run(link, cancel: Cancel);
        Assert.Equal(0x1109, vdev.Address);

        // Also by its button, when the project does not know the serial number: the device tells it.
        dev1.Xml.SetAttributeValue("SerialNumber", null);
        dev1.Xml.SetAttributeValue("Address", "8");
        vdev.IsProgramming = true;
        await new DeviceJob(file, dev1.Xml, DeviceTask.Address).Run(link, cancel: Cancel);
        Assert.Equal(0x1108, vdev.Address);
        dev1.Xml.SetAttributeValue("SerialNumber", Convert.ToBase64String(serial));
        dev1.Xml.SetAttributeValue("Address", "9");
        await new DeviceJob(file, dev1.Xml, DeviceTask.AddressBySerial).Run(link, cancel: Cancel);

        // One with the key of another project stays as it is.
        vdev.ToolKey = Key(0x70);
        dev1.Xml.SetAttributeValue("Address", "1");
        await Assert.ThrowsAsync<BusException>(() => new DeviceJob(file, dev1.Xml, DeviceTask.AddressBySerial).Run(link, cancel: Cancel));
        Assert.Equal(0x1109, vdev.Address);
    }

    [Fact]
    public async Task Filter_table_computes_cross_line_and_cross_area_routes_and_loads_coupler()
    {
        var model = Sample.Open();
        using var file = model.File;
        var ns = file.Ns;
        var installation = file.Data.Element(ns + "Installations")!.Element(ns + "Installation")!;
        var topology = installation.Element(ns + "Topology")!;
        var groupRanges = installation.Element(ns + "GroupAddresses")!.Element(ns + "GroupRanges")!.Element(ns + "GroupRange")!;

        // Add four explicit group addresses:
        // GA-10 (addr 10): only on line 1.1 -> NOT routed
        // GA-11 (addr 11): line 1.1 + line 1.2 -> routed by line 1.1 coupler, NOT by area 1 backbone coupler
        // GA-12 (addr 12): line 1.1 + line 2.1 -> routed by BOTH line 1.1 coupler AND area 1 backbone coupler
        // GA-13 (addr 13): Unfiltered=true -> routed by both even without links
        groupRanges.Add(
            new XElement(ns + "GroupAddress", new XAttribute("Id", "P-1-0_GA-10"), new XAttribute("Address", "10"), new XAttribute("Name", "Local")),
            new XElement(ns + "GroupAddress", new XAttribute("Id", "P-1-0_GA-11"), new XAttribute("Address", "11"), new XAttribute("Name", "CrossLine")),
            new XElement(ns + "GroupAddress", new XAttribute("Id", "P-1-0_GA-12"), new XAttribute("Address", "12"), new XAttribute("Name", "CrossArea")),
            new XElement(ns + "GroupAddress", new XAttribute("Id", "P-1-0_GA-13"), new XAttribute("Address", "13"), new XAttribute("Name", "Unfiltered"), new XAttribute("Unfiltered", "true")));

        static XElement MakeDevice(XNamespace ns, string id, int address, params string[] gaIds) =>
            new(ns + "DeviceInstance", new XAttribute("Id", id), new XAttribute("Address", address),
                new XElement(ns + "ComObjectInstanceRefs",
                    new XElement(ns + "ComObjectInstanceRef", new XAttribute("RefId", "O-1"),
                        new XElement(ns + "Connectors", gaIds.Select(g => new XElement(ns + "Send", new XAttribute("GroupAddressRefId", g)))))));

        var area1 = topology.Element(ns + "Area")!;
        var line11 = area1.Element(ns + "Line")!;
        var coupler11 = new XElement(ns + "DeviceInstance", new XAttribute("Id", "P-1-0_DI-C11"), new XAttribute("Address", "0"));
        line11.Add(coupler11);
        line11.Add(MakeDevice(ns, "P-1-0_DI-115", 5, "P-1-0_GA-10", "P-1-0_GA-11", "P-1-0_GA-12"));

        // Area 1 backbone line 1.0 with area coupler 1.0.0, and line 1.2 with device 1.2.1.
        var coupler10 = new XElement(ns + "DeviceInstance", new XAttribute("Id", "P-1-0_DI-C10"), new XAttribute("Address", "0"));
        area1.Add(
            new XElement(ns + "Line", new XAttribute("Id", "P-1-0_L-10"), new XAttribute("Address", "0"), coupler10),
            new XElement(ns + "Line", new XAttribute("Id", "P-1-0_L-12"), new XAttribute("Address", "2"),
                MakeDevice(ns, "P-1-0_DI-121", 1, "P-1-0_GA-11")));

        // Area 2, line 2.1 with device 2.1.1 linked to GA-12.
        topology.Add(
            new XElement(ns + "Area", new XAttribute("Id", "P-1-0_A-2"), new XAttribute("Address", "2"),
                new XElement(ns + "Line", new XAttribute("Id", "P-1-0_L-21"), new XAttribute("Address", "1"),
                    MakeDevice(ns, "P-1-0_DI-211", 1, "P-1-0_GA-12"))));

        var ft11 = FilterTable.Of(file, coupler11);
        Assert.False(ft11.Routes(10));
        Assert.True(ft11.Routes(11));
        Assert.True(ft11.Routes(12));
        Assert.True(ft11.Routes(13));

        var ft10 = FilterTable.Of(file, coupler10);
        Assert.False(ft10.Routes(10));
        Assert.False(ft10.Routes(11));
        Assert.True(ft10.Routes(12));
        Assert.True(ft10.Routes(13));

        // Verify SDK WriteMemory(LCFilterMemory) and WriteMemory(LCSlaveMemory) work end-to-end (no SdkGap!).
        var vcoupler = new VirtualDevice(0x1100) { Mask = 0x0912 };
        var bus = new VirtualBus { Devices = { vcoupler } };
        var station = new BusStation();
        // Use a direct VirtualInterface via BusStation to test through SDK Root.
        using var iface = new VirtualInterface(bus);
        station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = iface.Port });
        for (var i = 0; i < 100 && !station.Info.IsOn; i++) await Task.Delay(20, Cancel);
        model.Project.Root.Host = new SimpleHost(station);

        await using var dm = await model.Project.Root.CreateDeviceManagementAsync(0x1100, uint.MaxValue, false);
        await dm.ConnectAsync(Cancel);
        var compact = ft11.Compact(16);
        await dm.WriteMemoryAsync(ResourceAddressSpace.LCFilterMemory, 0, compact, null!, WriteOptions.Verify, null!, Cancel);
        Assert.Equal(compact, vcoupler.FilterMemory[..compact.Length]);
        await dm.WriteMemoryAsync(ResourceAddressSpace.LCSlaveMemory, 0x04, [0x11, 0x22], null!, WriteOptions.Verify, null!, Cancel);
        Assert.Equal([0x11, 0x22], vcoupler.SlaveMemory[0x04..0x06]);
        await station.DisposeAsync();
    }

    [Fact]
    public void Tags_of_a_project_can_be_read_again()
    {
        var model = Sample.Open();
        using var file = model.File;
        var tags = model.Project.Tags;
        tags.Add("Urgent", System.Drawing.Color.FromArgb(0xFF, 0x88, 0x00));
        var tag = Assert.Single(tags.Cast<Tag>());
        Assert.Equal(("Urgent", "#FF8800"), (tag.Label, tag.Color));
        tags.Delete(tag);
        Assert.Empty(tags.Cast<Tag>());
    }

    [Fact]
    public async Task Sdk_domain_address_scan_works_sync_and_async()
    {
        var model = Sample.Open();
        using var file = model.File;
        var bus = new VirtualBus
        {
            Devices =
            {
                new VirtualDevice(0x1103) { DomainAddress = [0xAB, 0xCD] },
                new VirtualDevice(0x1107) { DomainAddress = [0xAB, 0xCD] },
                new VirtualDevice(0x1108) { DomainAddress = [0x11, 0x11] },
            },
        };
        var station = new BusStation();
        using var iface = new VirtualInterface(bus);
        station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = iface.Port });
        for (var i = 0; i < 100 && !station.Info.IsOn; i++) await Task.Delay(20, Cancel);
        model.Project.Root.Host = new SimpleHost(station);

        var line = model.Project.DefaultInstallation.Areas.Of<Area>().First().Lines.Of<Line>().First();
        await using var nm = model.Project.Root.CreateNetworkManagement(line);

        var syncFound = nm.DomainAddressScan(0xABCD, () => false, line).ToArray();
        Assert.Equal([0x1103u, 0x1107u], syncFound);

        var asyncFound = new List<ushort>();
        await foreach (var addr in nm.DomainAddressScanAsync(null!, 0xABCD, 0x1100, 0x11FF, null!, Cancel))
            asyncFound.Add(addr);
        Assert.Equal([0x1103, 0x1107], asyncFound);

        await station.DisposeAsync();
    }

    private sealed class SimpleHost(IBusStation bus) : IHost
    {
        public IBusStation? Bus => bus;
        public bool Navigate(DomObject to) => false;
        public void Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from, Action<OnlineOperationState, string?> state, Action<uint> percent) { }
        public void CancelOperations() { }
        public void ShowTelegrams(string path, bool isReused, bool isReplaced) { }
        public IEnumerable<Model> Others => [];
        public IReadOnlyList<CatalogEntry> Library => [];
        public Model Products(string file) => throw new NotSupportedException();
        public bool AddProducts(IReadOnlyList<string> files) => false;
    }
}
