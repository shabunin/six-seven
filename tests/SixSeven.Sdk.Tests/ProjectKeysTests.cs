using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>The keys of KNX Data Secure in the connections follow the project, whatever is done in it and by whom.</summary>
public sealed class ProjectKeysTests : SeveralPeople
{
    private static byte[] Key(byte seed) => [.. Enumerable.Range(0, 16).Select(i => (byte)(seed + i))];
    private static readonly byte[] Serial = [0x00, 0xFA, 1, 2, 3, 4], Other = [0x00, 0xFA, 1, 2, 3, 5];

    /// <summary>The device 1.1.2 has the key 20 and the group address 0/0/1 the key 30. There is the certificate of a device with the key 40. That of 1.1.1 is missing.</summary>
    private static Model House()
    {
        var m = Sample.Open();
        Device(m, 2).Xml.Add(new XElement(m.File.Ns + "Security", new XAttribute("ToolKey", Convert.ToBase64String(Key(0x20)))));
        Device(m, 1).SerialNumber = Other;
        Group(m, 1).Xml.SetAttributeValue("Key", Convert.ToBase64String(Key(0x30)));
        m.Project.DeviceCertifcates.Add(Sample.Certificate(Serial, Key(0x40)));
        m.File.History.Clear();
        return m;
    }

    private static Device Device(Model m, int number) => m.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.Address == number);
    private static GroupAddress Group(Model m, int address) => m.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Address == address);

    /// <summary>All that a connection knows: the addresses, and the first byte of each key.</summary>
    private static string Keys(SecurityRing ring, int bytes = 1)
    {
        var all = ring.ToKeyring();
        string Short(byte[] key) => Convert.ToHexString(key, 0, bytes);
        return string.Join(", ", [
            .. all.Devices.Where(d => d.ToolKey != null).OrderBy(d => d.Address).Select(d => $"{KnxAddress.Individual(d.Address)} {Short(d.ToolKey!)}"),
            .. all.Devices.Where(d => d.Fdsk != null).OrderBy(d => d.Address).Select(d => $"{KnxAddress.Individual(d.Address)} made with {Short(d.Fdsk!)}"),
            .. all.GroupAddresses.OrderBy(g => g.Key).Select(g => $"{KnxAddress.Group(g.Key)} {Short(g.Value)}"),
            .. all.Backbone is { } b ? new[] { $"{b.Multicast} {b.Latency} {Short(b.Key)}" } : [],
        ]);
    }

    [Fact]
    public void A_connection_has_the_keys_that_the_project_has_now()
    {
        var m = House();
        var (ring, all) = (new SecurityRing(), m.Project.DefaultInstallation);
        m.File.Keys.Supply(ring);
        Assert.Equal("1.1.2 20, 0/0/1 30", Keys(ring));
        // Somebody loads a keyring.
        ring.Add(new Keyring { Devices = [new(0x1109, Key(0x90))], GroupAddresses = new Dictionary<ushort, byte[]> { [0x0901] = Key(0x91) } });
        void Leads(string to, Action what)
        {
            what();
            Assert.Equal(to, Keys(ring));
            m.File.History.Undo();
            Assert.Equal("1.1.2 20, 1.1.9 90, 0/0/1 30, 1/1/1 91", Keys(ring));
            m.File.History.Redo();
            Assert.Equal(to, Keys(ring));
            m.File.History.Undo();
        }
        var (device, group) = (Device(m, 2), Group(m, 1));
        Leads("1.1.5 20, 1.1.9 90, 0/0/1 30, 1/1/1 91", () => device.Address = 5);
        Leads("1.1.9 90, 1.3.2 20, 0/0/1 30, 1/1/1 91", () => device.Line.Address = 3);
        Leads("1.1.9 90, 2.1.2 20, 0/0/1 30, 1/1/1 91", () => device.Line.Area.Address = 2);
        Leads("1.1.9 90, 1.2.1 20, 0/0/1 30, 1/1/1 91", () => device.Edit("Move", () => { var line = device.Line.Area.Lines.Add("New", 1).Single(); line.Address = 2; line.Link([device]); device.Address = 1; }));
        Leads("1.1.9 90, 0/0/1 30, 1/1/1 91", () => device.Edit("Delete", () => m.Remove([device.Xml])));
        Leads("1.1.2 20, 1.1.9 90, 0/0/7 30, 1/1/1 91", () => group.Address = 7);
        Leads("1.1.2 20, 1.1.9 90, 1/1/1 91", () => group.Edit("Delete", () => m.Remove([group.Xml])));
        Leads("1.1.2 20, 1.1.9 90, 1/1/1 91", () => group.Xml.SetAttributeValue("Key", null));
        Leads("1.1.2 50, 1.1.9 90, 0/0/1 30, 1/1/1 91", () => device.Xml.Element(m.File.Ns + "Security")!.SetAttributeValue("ToolKey", Convert.ToBase64String(Key(0x50))));
        Leads("1.1.2 20, 1.1.9 90, 1.1.1 made with 40, 0/0/1 30, 1/1/1 91", () => Device(m, 1).SerialNumber = Serial);
        Leads("1.1.2 20, 1.1.9 90, 1.1.1 made with 60, 0/0/1 30, 1/1/1 91", () => m.Project.DeviceCertifcates.Add(Sample.Certificate(Other, Key(0x60))));
        Leads("1.1.2 20, 1.1.9 90, 0/0/1 30, 1/1/1 91, 224.0.23.12 2000 70", () => all.IpRoutingBackboneKey = Key(0x70));

        // A copy has a key of its own.
        all.AllDevices.Copy([device], 1);
        var copy = Device(m, 3).ToolKey;
        Assert.NotEqual(Key(0x20), copy);
        Assert.Equal($"1.1.2 20, 1.1.3 {copy[0]:X2}, 1.1.9 90, 0/0/1 30, 1/1/1 91", Keys(ring));

        // The certificate of a device was wrong.
        m.Project.DeviceCertifcates.Add(Sample.Certificate(Other, Key(0x60)));
        Assert.Contains(", 1.1.1 made with 60, ", Keys(ring));
        m.File.Information.Descendants().Single(e => (string?)e.Attribute("SerialNumber") == Convert.ToBase64String(Other)).SetAttributeValue("FDSK", Convert.ToBase64String(Key(0x61)));
        Assert.Contains(", 1.1.1 made with 61, ", Keys(ring));

        // The key of the backbone goes with its address and its latency.
        all.IpRoutingBackboneKey = Key(0x70);
        all.Xml.SetAttributeValue("IPRoutingLatencyTolerance", 500);
        Assert.EndsWith(", 224.0.23.12 500 70", Keys(ring));
        all.Xml.SetAttributeValue("IPRoutingMulticastAddress", "239.1.2.3");
        Assert.EndsWith(", 239.1.2.3 500 70", Keys(ring));
    }

    /// <summary>Older projects have no segments: the devices are in the line itself.</summary>
    [Fact]
    public void The_keys_are_found_in_a_line_without_a_segment()
    {
        var file = House().File;
        var segment = file.Data.Descendants(file.Ns + "Segment").Single();
        var line = segment.Parent!;
        segment.Remove();
        line.Add(segment.Elements());
        Assert.Equal("1.1.2 20, 0/0/1 30", Keys(SecurityKeys.FromProject(file).ToSecurityRing()));
    }

    /// <summary>What is not done to the end leaves the keys alone, unless somebody uses the bus in the middle of it.</summary>
    [Fact]
    public void The_keys_change_when_a_step_is_over()
    {
        var m = House();
        var (ring, history, device) = (new SecurityRing(), m.File.History, Device(m, 2));
        m.File.Keys.Supply(ring);
        var step = history.Begin("Try");
        device.Address = 5;
        Assert.Equal("1.1.2 20, 0/0/1 30", Keys(ring));
        m.File.Keys.Update();
        Assert.Equal("1.1.5 20, 0/0/1 30", Keys(ring));
        history.Discard(step);
        Assert.Equal("1.1.2 20, 0/0/1 30", Keys(ring));
        history.Do("Move", () => { history.Quietly(() => device.Address = 6); Assert.Equal("1.1.2 20, 0/0/1 30", Keys(ring)); });
        Assert.Equal("1.1.6 20, 0/0/1 30", Keys(ring));
        // The program notes the serial number of a device that it has loaded. That belongs to no step.
        history.Quietly(() => device.Xml.SetAttributeValue("SerialNumber", Convert.ToBase64String(Serial)));
        Assert.Equal("1.1.6 20, 1.1.6 made with 40, 0/0/1 30", Keys(ring));
        m.File.Keys.Leave(ring);
        device.Address = 7;
        Assert.Equal("1.1.6 20, 1.1.6 made with 40, 0/0/1 30", Keys(ring));
        // It can come back, with nothing in it.
        ring.Clear();
        m.File.Keys.Supply(ring);
        Assert.Equal("1.1.7 20, 1.1.7 made with 40, 0/0/1 30", Keys(ring));
        ring.Clear();
        m.File.Keys.Supply(ring);
        Assert.Equal("1.1.7 20, 1.1.7 made with 40, 0/0/1 30", Keys(ring));
    }

    [Fact]
    public void In_a_session_everybody_has_the_same_keys()
    {
        using var server = Serve();
        var a = Begin(model: House());
        var b = Attach();
        Assert.Equal(("1.1.2 20, 0/0/1 30", "1.1.2 20, 0/0/1 30"), (Keys(a.Client.Bus.Security), Keys(b.Client.Bus.Security)));
        b.Device(1).Address = 5;
        a.Wait(() => a.Device(1).Address == 5);
        Assert.Equal(("1.1.5 20, 0/0/1 30", "1.1.5 20, 0/0/1 30"), (Keys(a.Client.Bus.Security), Keys(b.Client.Bus.Security)));
        // The project goes on without the session, and the connection of the session is gone.
        a.Client.End();
        a.Device(1).Address = 6;
        Assert.Equal("1.1.5 20, 0/0/1 30", Keys(a.Client.Bus.Security));
    }

    /// <summary>What waits here is turned back and done again when others were faster. Something that is sent meanwhile needs its key all the same.</summary>
    [Fact]
    public void No_key_is_missing_while_the_steps_of_others_come_in()
    {
        using var server = Serve();
        var a = Begin(model: House());
        var b = Attach();
        b.Client.IsSlow = true;
        b.Device(0).Name = "First";
        Group(b.Model, 2).Xml.SetAttributeValue("Key", Convert.ToBase64String(Key(0x50)));
        b.Device(0).Name = "Last";
        var (ring, seen) = (b.Client.Bus.Security, new HashSet<string>());
        b.File.History.Edited += (_, _, _) => seen.Add(Keys(ring));
        b.File.History.Changed += () => seen.Add(Keys(ring));
        a.Device(1).Address = 5;
        b.Wait(() => b.Device(1).Address == 5);
        Assert.Equal("1.1.2 20, 0/0/1 30, 0/0/2 50", Assert.Single(seen));
        Assert.Equal("1.1.5 20, 0/0/1 30, 0/0/2 50", Keys(ring));
        b.Client.IsSlow = false;
        Same(a, b);
        Assert.Equal(Keys(ring), Keys(a.Client.Bus.Security));
    }

    /// <summary>What somebody may not do is turned back, and the keys with it.</summary>
    [Fact]
    public void The_keys_go_back_with_what_may_not_be_done()
    {
        using var server = Serve();
        var a = Begin(model: House());
        var b = Attach();
        Know(a, b);
        Give(a, b, Right.Look);
        // The program itself notes something for a person who may only look.
        b.File.History.Quietly(() => b.Device(1).Xml.SetAttributeValue("SerialNumber", Convert.ToBase64String(Serial)));
        Assert.Equal((null, "1.1.2 20, 0/0/1 30"), ((string?)b.Device(1).Xml.Attribute("SerialNumber"), Keys(b.Client.Bus.Security)));

        // The program of an agent thinks that it may, and the session says no.
        var agent = Invited(a, new AgentLevel(Right.Look, BusRight.None));
        agent.Client.ForgetRight();
        agent.File.History.Forbids = null;
        agent.Device(1).Address = 5;
        Assert.Equal("1.1.5 20, 0/0/1 30", Keys(agent.Client.Bus.Security));
        agent.Wait(() => agent.Device(1).Address == 2);
        Assert.Equal("1.1.2 20, 0/0/1 30", Keys(agent.Client.Bus.Security));
    }

    /// <summary>After each thing that somebody does the connections know what they would know if the project was opened now.</summary>
    [Theory, MemberData(nameof(SessionTests.Seeds), MemberType = typeof(SessionTests))]
    public void Whatever_is_done_the_connections_have_the_keys_of_the_project(int seed)
    {
        using var server = Serve();
        Someone[] all = [Begin(model: House()), Attach(), Attach("Clara")];
        var (whims, done) = (new Whims(seed), new List<string>());
        void Look(Someone who, string what)
        {
            done.Add($"{who.Client.Me!.Name}: {what}");
            var (known, right) = (Keys(who.Client.Bus.Security, 16), Keys(SecurityKeys.FromProject(who.File).ToSecurityRing(), 16));
            Assert.True(known == right, $"{string.Join("; ", done.TakeLast(6))}\n  known: {known}\n  right: {right}");
        }
        for (var n = 1; n <= 150; n++)
        {
            var s = all[whims.Next(3)];
            // There are more and more devices with keys, for a copy has one too.
            Look(s, whims.Next(12) == 0 && s.All.AllGroupAddresses.Of<GroupAddress>().FirstOrDefault(g => g.Xml.Attribute("Key") == null) is { } plain ? Secure(plain, (byte)n) : s.Do(whims));
            if (whims.Next(3) != 0) continue;
            s.Client.Pump();
            Look(s, "hears of the others");
        }
        Same(all);
        foreach (var s in all) Look(s, "at the end");
        Assert.Single(all.Select(s => Keys(s.Client.Bus.Security, 16)).Distinct());

        static string Secure(GroupAddress g, byte n) { g.Xml.SetAttributeValue("Key", Convert.ToBase64String(Key(n))); return $"key {n} for {g.Address}"; }
    }
}
