using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SixSeven.Bus.Tests;

public class BusTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static byte[] Hex(string s) => Convert.FromHexString(s.Replace(" ", ""));

    /// <summary>How long to wait for what comes by itself. As a rule it is there at once, but a busy computer can stand still for seconds.</summary>
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private static async Task<bool> Soon(Func<bool> isSo)
    {
        for (var since = Environment.TickCount64; !isSo(); await Task.Delay(10, Cancel))
            if (Environment.TickCount64 - since > Long.TotalMilliseconds) return isSo();
        return true;
    }

    /// <summary>What was told, once it is that much. A link tells it from a thread of its own.</summary>
    private static async Task<string[]> Told(List<string> all, int count)
    {
        await Soon(() => { lock (all) return all.Count >= count; });
        lock (all) return [.. all];
    }

    private static (VirtualBus Bus, VirtualDevice Device) House()
    {
        var d = new VirtualDevice(0x1105) { IsProgramming = true };
        for (var i = 0; i < 256; i++) d.Memory[0x4000 + i] = (byte)i;
        d.Set(0, 1, 4, 2, 0, 0);
        d.Set(0, 11, 0x16, 6, 1, 2, 3, 4, 5, 6);
        d.Set(0, 15, 0x11, 1, Encoding.ASCII.GetBytes("0123456789ABCDEFGHIJ"));
        d.Set(0, 56, 4, 2, 0, 55);
        d.Set(1, 1, 4, 2, 0, 1);
        d.Set(1, 23, 4, 2, [.. Enumerable.Range(0, 100).Select(i => (byte)i)]);
        d.Set(2, 1, 4, 2, 0, 2);
        d.Groups[0x0801] = [1];
        d.Groups[0x0802] = [0x0C, 0x1A];
        var bus = new VirtualBus { Devices = { d, new VirtualDevice(0x110A) { Mask = 0x0012 } } };
        return (bus, d);
    }

    // ------------------------------------------------------------ telegrams

    [Fact]
    public void A_telegram_is_read_and_written()
    {
        Assert.True(Telegram.TryRead(Hex("29 00 BC E0 11 05 08 02 03 00 80 0C 1A"), out var t));
        Assert.Equal(("1.1.5 → 1/0/2 Write 0C1A", Service.GroupValueWrite, "1/0/2", 6), (t.ToString(), t.Service!.Value, KnxAddress.Group(t.Destination), t.Hops));
        Assert.Equal("29 00 BC E0 11 05 08 02 03 00 80 0C 1A", string.Join(" ", t.ToFrame(Telegram.Indication).Select(b => $"{b:X2}")));
        var small = Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [1], true);
        Assert.Equal(("0081", true, 1), (small.Raw, small.IsShortValue, small.Value![0]));
        Assert.Equal("008001", Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [1]).Raw);
        // With something more in front, and one that is longer than usual.
        Assert.True(Telegram.TryRead([.. Hex("29 02 AA BB 3C 60 11 05 11 FA 14 02 80"), .. new byte[19]], out var l));
        Assert.Equal((21, Service.MemoryWrite), (l.Content.Length, l.Service!.Value));
        Assert.Equal(0, l.ToFrame(Telegram.Request)[2] & 0x80);
        foreach (var bad in new[] { "", "29", "29 00 BC E0 11 05 08 02 03 00 80 0C", "2B 00 BC E0 11 05 08 02 01 00 80", "29 FF BC" }) Assert.False(Telegram.TryRead(Hex(bad), out _));
    }

    /// <summary>
    /// An interface may tell more than the telegram, such as how strong the signal on the radio was, or how it was sent. A file has all
    /// of it, and nothing that nobody has said.
    /// </summary>
    [Theory]
    [InlineData("29 0A 02 08 05 00 FA 01 02 03 04 FF BC E0 11 05 08 02 01 00 81", "L_Data.ind")]
    [InlineData("29 00 9E E4 11 05 08 02 01 00 81", "L_Data.ind")]
    [InlineData("2E 00 BD D0 11 05 08 02 01 00 81", "L_Data.con")]
    [InlineData("11 00 BC E0 00 00 08 02 01 00 81", "L_Data.req")]
    [InlineData("2B 09 03 01 00 06 04 00 00 12 34 BC 11 05 08 01 E1 00 81 09", "L_Busmon.ind")]
    [InlineData("2B 03 03 01 05 CC", "L_Busmon.ind")]
    public void A_telegram_is_kept_as_it_came(string frame, string service)
    {
        var came = Hex(frame);
        var heard = BusmonFrame.TryRead(came, out var bm) ? Heard.FromMonitor(1, DateTime.Now, bm) : new(1, DateTime.Now, Telegram.TryRead(came, out var t) ? t.By("Ann") : throw new InvalidDataException(frame));
        Assert.Equal(Convert.ToHexString(came), BusRecord.RawOf(heard));
        var file = Path.Combine(Path.GetTempPath(), $"came-{Guid.NewGuid():N}.xml");
        try
        {
            BusRecord.Save(file, [heard]);
            Assert.Contains($"Service=\"{service}\" FrameFormat=\"CommonEmi\" RawData=\"{Convert.ToHexString(came)}\"", File.ReadAllText(file), StringComparison.Ordinal);
            Assert.Equal(Convert.ToHexString(came), BusRecord.RawOf(Assert.Single(BusRecord.Load(file))));
        }
        finally { File.Delete(file); }
    }

    /// <summary>What the interface has made of an own telegram is what was on the bus: here it went out with one hop less.</summary>
    [Fact]
    public async Task An_own_telegram_is_kept_as_it_was_confirmed()
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus) { Confirming = f => { f[3] = 0xD0; return f; } };
        await using var link = await TunnelLink.Open(new("127.0.0.1", at.Port), Cancel);
        var all = new List<string>();
        link.Received += t => { if (t.IsOwn) lock (all) all.Add(BusRecord.RawOf(new(1, DateTime.Now, t))); };
        await link.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0803, [1], true), Cancel);
        // One that does not say who has sent it has to be asked nothing: it is this connection.
        at.Confirming = f => { (f[4], f[5]) = (0, 0); return f; };
        await link.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0803, [0], true), Cancel);
        Assert.Equal(["2E00BCD011FA0803010081", "2E00BCE011FA0803010080"], await Told(all, 2));
    }

    [Theory]
    [InlineData(0x43D5, Service.PropertyValueRead)] [InlineData(0x0200, Service.MemoryRead)] [InlineData(0x020C, Service.MemoryRead)] [InlineData(0x02C7, Service.FunctionPropertyCommand)]
    [InlineData(0x01CC, Service.PropertyExtValueRead)] [InlineData(0x01C1, Service.AdcResponse)] [InlineData(0x01FD, Service.MemoryExtRead)] [InlineData(0x0300, Service.DeviceDescriptorRead)]
    [InlineData(0x0381, Service.Restart)] [InlineData(0x03A1, Service.Restart)] [InlineData(0x03F1, Service.Secure)] [InlineData(0x0185, Service.AdcRead)]
    public void Services_are_told_apart(int content, Service service) => Assert.Equal(service, new Telegram { Destination = 1, Content = [(byte)(content >> 8), (byte)content] }.Service);

    [Fact]
    public void Transport_is_told_apart()
    {
        TransportKind[] kinds = [TransportKind.Connect, TransportKind.Disconnect, TransportKind.Ack, TransportKind.Nak];
        Assert.Equal("80 81 D6 D7", string.Join(" ", kinds.Select(k => Telegram.Control(1, k, 5).Raw)));
        foreach (var k in kinds) Assert.Equal((k, (Service?)null), (Telegram.Control(1, k, 5).Kind, Telegram.Control(1, k).Service));
        var n = Telegram.To(1, Service.DeviceDescriptorRead).Numbered(9);
        Assert.Equal(("6700", TransportKind.NumberedData, 9, Service.DeviceDescriptorRead), (n.Raw, n.Kind, n.Sequence, n.Service!.Value));
    }

    [Theory]
    [InlineData("1/2/3", 0x0A03)] [InlineData("31/7/255", 0xFFFF)] [InlineData("1/515", 0x0A03)] [InlineData("2563", 0x0A03)]
    [InlineData("32/0/0", -1)] [InlineData("1/8/0", -1)] [InlineData("1/2/3/4", -1)] [InlineData("a", -1)] [InlineData("", -1)]
    public void Group_addresses_are_read(string text, int address) => Assert.Equal(address, KnxAddress.TryGroup(text, out var a) ? a : -1);

    /// <summary>What is not known to be harmless counts as a change. Other tests use this to see that a scan or a comparison changes nothing.</summary>
    [Fact]
    public void Telegrams_that_ask_are_told_from_those_that_change()
    {
        string[] harmless = ["Read", "State", "AuthorizeRequest"];
        foreach (var s in Enum.GetValues<Service>())
            Assert.True(harmless.Any(h => $"{s}".EndsWith(h)) == Reading.IsOnly(Telegram.To(0x1105, s)), $"{s}");
        Assert.True(Reading.IsOnly(Telegram.Control(0x1105, TransportKind.Connect)));
        // Services that are not known at all.
        foreach (var raw in new[] { 0x1FF, 0x2FF, 0x3FF, 0x3C4 }) Assert.False(Reading.IsOnly(new() { Destination = 1, Content = [(byte)(raw >> 8), (byte)raw] }));
    }

    // ------------------------------------------------------------ devices

    [Fact]
    public async Task A_device_is_asked_for_everything_it_has()
    {
        var (bus, device) = House();
        await using var link = new VirtualLink(bus);
        await using (var d = new BusDevice(link, 0x1105))
        {
            Assert.Equal(0x07B0, await d.Descriptor(Cancel));
            Assert.Equal("0123456789ABCDEFGHIJ", Encoding.ASCII.GetString(await d.Property(0, 15, 1, 20, null, Cancel)));
            Assert.Equal(20, await d.Count(0, 15, Cancel));
            Assert.Equal(Enumerable.Range(0, 100).Select(i => (byte)i), await d.Property(1, 23, 1, 50, null, Cancel));
            Assert.Equal(Enumerable.Range(5, 100).Select(i => (byte)i), await d.Memory(0x4005, 100, null, Cancel));
            Assert.Equal([(ushort)0, 1, 2], await d.Objects(Cancel));
            Assert.Equal((byte)2, await d.Locate(2, 1, Cancel));
            Assert.Null(await d.Locate(6, 1, Cancel));
            Assert.Equal(new PropertyFacts(0, 11, 1, 0x16, 1, 3, 15, false), await d.Describe(0, 11, 0, Cancel));
            Assert.Equal((byte)15, (await d.Describe(0, 0, 2, Cancel))!.Id);
            Assert.Null(await d.Describe(0, 0, 9, Cancel));
            await Assert.ThrowsAsync<RefusedException>(() => d.Property(0, 99, cancel: Cancel));
            // All of this in one connection.
            Assert.Equal(1, device.Connections);
        }
        Assert.Equal(TransportKind.Disconnect, bus.All[^1].Kind);
    }

    [Fact]
    public async Task Longer_telegrams_are_used_where_both_know_them()
    {
        var (bus, _) = House();
        await using var link = new VirtualLink(bus, 220);
        await using var d = new BusDevice(link, 0x1105);
        Assert.Equal(55, await d.MaxApdu(Cancel));
        bus.All.Clear();
        Assert.Equal(Enumerable.Range(0, 104).Select(i => (byte)i), await d.Memory(0x4000, 104, null, Cancel));
        Assert.Equal(2, bus.All.Count(t => t.Service == Service.MemoryRead));
    }

    /// <summary>The first devices know no properties, so they cannot tell how long a telegram may be. They take short ones.</summary>
    [Fact]
    public async Task A_device_without_properties_gets_short_telegrams()
    {
        var device = new VirtualDevice(0x1105) { Mask = 0x0012, HasNoProperties = true };
        for (var i = 0; i < 40; i++) device.Memory[0x4000 + i] = (byte)i;
        var bus = new VirtualBus { Devices = { device } };
        // The interface could take longer ones.
        await using var link = new VirtualLink(bus, 55);
        await using var d = new BusDevice(link, 0x1105, patience: new(TimeSpan.FromMilliseconds(100), 3, TimeSpan.FromMilliseconds(300)));
        Assert.Equal(15, await d.MaxApdu(Cancel));
        Assert.Equal(Enumerable.Range(0, 40).Select(i => (byte)i), await d.Memory(0x4000, 40, null, Cancel));
        // 12 bytes at a time, and it was asked only once what it takes.
        Assert.Equal((4, 1), (bus.Said.Count(t => t.Service == Service.MemoryRead), bus.Said.Count(t => t.Service == Service.PropertyValueRead)));
    }

    [Fact]
    public async Task What_is_lost_on_the_way_is_sent_again()
    {
        var (bus, device) = House();
        device.Deaf = 1;
        await using var link = new VirtualLink(bus);
        await using var d = new BusDevice(link, 0x1105, patience: new(TimeSpan.FromMilliseconds(100), 3, TimeSpan.FromSeconds(1)));
        Assert.Equal(0x07B0, await d.Descriptor(Cancel));
        Assert.Equal(2, bus.All.Count(t => t.Service == Service.DeviceDescriptorRead));
        // Nobody has to look whether it is there at all, and what it did not like may be the reason.
        device.Deaf = 9;
        Assert.Equal("1.1.5 stopped responding. Last request: Device descriptor read, type 0.", (await Assert.ThrowsAsync<SilentException>(() => d.Descriptor(Cancel))).Message);
        await using (var none = new BusDevice(link, 0x1109))
            Assert.Equal("1.1.9 does not respond. The device is not connected, has no power or has another individual address.", (await Assert.ThrowsAsync<SilentException>(() => none.Descriptor(Cancel))).Message);
        // It tells where something was written, but not what: that may be a key.
        Assert.Equal("1.1.5 stopped responding. Last request: Property value write, object 4, property 13 (program version).", (await Assert.ThrowsAsync<SilentException>(() => d.WriteProperty(4, 13, 1, 1, [0, 0xFA, 0, 1, 0x10], Cancel))).Message);
        // And it is there again later.
        device.Deaf = 0;
        Assert.Equal(0x07B0, await d.Descriptor(Cancel));
    }

    /// <summary>A coupler or an interface may acknowledge for a device that is not there. Nobody wants to wait long for that.</summary>
    [Fact]
    public async Task A_device_that_has_never_answered_is_asked_once()
    {
        var (bus, device) = House();
        bus.AcknowledgesAll = true;
        await using var link = new VirtualLink(bus);
        var usual = Patience.Usual with { Ack = TimeSpan.FromMilliseconds(100) };
        int Asked() => bus.Said.Count(t => t.Service == Service.DeviceDescriptorRead);
        await using (var none = new BusDevice(link, 0x1109, patience: usual)) await Assert.ThrowsAsync<SilentException>(() => none.Descriptor(Cancel));
        Assert.Equal(1, Asked());
        // One that is there has all the time that the standard gives it.
        await using var d = new BusDevice(link, 0x1105, patience: usual);
        await d.Descriptor(Cancel);
        device.Deaf = 3;
        Assert.Equal(0x07B0, await d.Descriptor(Cancel));
        Assert.Equal(1 + 1 + 4, Asked());
    }

    /// <summary>It was told so by somebody else, or it always does.</summary>
    [Fact]
    public async Task A_device_that_verifies_already_is_left_so()
    {
        var (bus, device) = House();
        await using var link = new VirtualLink(bus);
        await using var d = new BusDevice(link, 0x1105);
        device.Set(0, 14, 5, 1, 4);
        await d.Verify(true, Cancel);
        Assert.True(d.IsVerifying);
        await d.Verify(false, Cancel);
        Assert.Equal((true, 4), (d.IsVerifying, device.Properties[(0, 14)].Data[0]));
        Assert.Empty(bus.Changes);
        // It starts with its usual mode, and that is asked anew. What else is set there stays.
        await d.Restart(Cancel);
        device.Set(0, 14, 5, 1, 1);
        await d.Verify(true, Cancel);
        Assert.Equal((true, 5), (d.IsVerifying, device.Properties[(0, 14)].Data[0]));
        await d.Verify(false, Cancel);
        Assert.Equal((false, 1), (d.IsVerifying, device.Properties[(0, 14)].Data[0]));
    }

    [Fact]
    public async Task A_key_is_told_again_with_each_connection()
    {
        var device = new VirtualDevice(0x1105) { Key = 0x12345678 };
        await using var link = new VirtualLink(new VirtualBus { Devices = { device } });
        await using var d = new BusDevice(link, 0x1105);
        await Assert.ThrowsAsync<RefusedException>(() => d.Memory(0x4000, 4, null, Cancel));
        Assert.Equal(0, await d.Authorize(0x12345678, Cancel));
        Assert.Equal(4, (await d.Memory(0x4000, 4, null, Cancel)).Length);
        link.Say(new() { Source = 0x1105, Destination = link.Address, Content = [0x81] });
        Assert.Equal(4, (await d.Memory(0x4000, 4, null, Cancel)).Length);
        Assert.Equal(2, device.Connections);
    }

    [Fact]
    public async Task Memory_and_groups_are_written()
    {
        var (bus, device) = House();
        await using var link = new VirtualLink(bus);
        await using var d = new BusDevice(link, 0x1105);
        await d.WriteMemory(0x4000, [.. Enumerable.Repeat((byte)9, 30)], true, null, Cancel);
        Assert.Equal((9, 9, 30), (device.Memory[0x4000], device.Memory[0x4000 + 29], device.Memory[0x4000 + 30]));
        await link.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [0], true), Cancel);
        Assert.Equal([0], device.Groups[0x0801]);
    }

    [Fact]
    public async Task The_bus_is_looked_through()
    {
        var (bus, _) = House();
        await using var link = new VirtualLink(bus);
        Assert.Equal([0x0C, 0x1A], (await link.ReadGroup(0x0802, cancel: Cancel))!.Value!);
        Assert.Null(await link.ReadGroup(0x0999, cancel: Cancel));
        Assert.Equal([(ushort)0x1105], await link.Programming(Cancel));
        Assert.Null(await link.Ping(0x1106, Cancel));
        var found = await link.Scan(BusNetwork.Line(1, 1), cancel: Cancel);
        Assert.Equal([new FoundDevice(0x1105, 0x07B0, Hops: 6), new FoundDevice(0x110A, 0x0012, Hops: 6)], found);
    }

    /// <summary>A question that may go through no coupler asks only the own line. An answer tells through how many it came.</summary>
    [Fact]
    public async Task Devices_in_programming_mode_are_looked_for_as_far_as_wanted()
    {
        var (main, sub) = (new VirtualBus(), new VirtualBus());
        _ = new VirtualCoupler(0x0912, 0x1200, main, sub);
        main.Devices.Add(new VirtualDevice(0x1005) { IsProgramming = true });
        sub.Devices.Add(new VirtualDevice(0x1207) { IsProgramming = true });
        await using var link = new VirtualLink(main, address: 0x10FA);
        Assert.Equal([(ushort)0x1005], await link.Programming(Cancel, hops: 0));
        Assert.Equal([((ushort)0x1005, 6), ((ushort)0x1207, 5)], await link.InProgrammingMode(BusNetwork.CouplersBetween(link.Address, 0x1200), Cancel));
        Assert.Equal((6, 5), ((await link.Ping(0x1005, Cancel))!.Hops, (await link.Ping(0x1207, Cancel))!.Hops));
    }

    /// <summary>A page of the program can show all the time who is in programming mode, and ETS on the same line can ask that, too. Each device answers to all of them.</summary>
    [Theory, InlineData(1), InlineData(2)]
    public async Task Devices_in_programming_mode_are_counted_right_when_others_ask_too(int count)
    {
        // New ones have all the same address.
        var bus = new VirtualBus();
        for (var i = 0; i < count; i++) bus.Devices.Add(new VirtualDevice(BusNetwork.NoAddress) { IsProgramming = true });
        await using var link = new VirtualLink(bus);
        var first = link.Programming(Cancel);
        await Task.Delay(500, Cancel);
        var second = link.Programming(Cancel);
        await Task.Delay(500, Cancel);
        var another = new Telegram { Source = 0x1104, IsGroup = true, Content = Telegram.ToAll(Service.IndividualAddressRead).Content };
        link.Say(another);
        foreach (var a in bus.Hear(another).Answers) link.Say(a);
        ushort[] all = [.. Enumerable.Repeat(BusNetwork.NoAddress, count)];
        Assert.Equal(all, await first);
        Assert.Equal(all, await second);
    }

    /// <summary>
    /// An interface can pass on the answer of a device in the network before it has confirmed the question on its line. Two devices must not be
    /// taken for one then, or both of them would get the address.
    /// </summary>
    [Fact]
    public async Task Two_devices_in_programming_mode_are_two_also_when_the_question_is_confirmed_late()
    {
        await using var link = new LateLink();
        Assert.Equal([BusNetwork.NoAddress, BusNetwork.NoAddress], await link.Programming(Cancel));
    }

    private sealed class LateLink : BusLink
    {
        protected override Task<bool> Transmit(Telegram t, CancellationToken cancel)
        {
            var answer = new Telegram { Source = BusNetwork.NoAddress, IsGroup = true, Content = Telegram.ToAll(Service.IndividualAddressResponse).Content };
            foreach (var one in new[] { answer, t.AsSent(0x11FA, false), answer }) Tell(one);
            return Task.FromResult(true);
        }
        public override ValueTask DisposeAsync() { End(null); return default; }
    }

    /// <summary>The device answers to the question of a page when somebody else has begun to listen already. That one asks only then, and gets an answer of its own.</summary>
    [Fact]
    public async Task A_late_answer_to_the_question_before_is_not_counted()
    {
        await using var link = new SlowLink();
        var first = link.Programming(Cancel);
        await Task.Delay(80, Cancel);
        Assert.Single(await link.Programming(Cancel));
        Assert.Single(await first);
    }

    /// <summary>A line with one new device in programming mode that takes its time.</summary>
    private sealed class SlowLink : ConfirmingLink
    {
        protected override Task Hand(Telegram t, CancellationToken cancel)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(20);
                Take(t.ToFrame(Telegram.Confirmation));
                await Task.Delay(150);
                Take(new Telegram { Source = BusNetwork.NoAddress, IsGroup = true, Content = Telegram.ToAll(Service.IndividualAddressResponse).Content }.ToFrame(Telegram.Indication));
            });
            return Task.CompletedTask;
        }
        public override ValueTask DisposeAsync() { End(null); return default; }
    }

    /// <summary>ETS asks who is in programming mode right after it has looked for the device whose button it wants. Here one has nothing to do with the other.</summary>
    [Fact]
    public async Task Some_time_is_between_a_look_for_a_device_and_the_question_for_the_button()
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus);
        await using var link = await TunnelLink.Open(new("127.0.0.1", at.Port), Cancel);
        async Task<long> Time(params Telegram[] all)
        {
            var time = System.Diagnostics.Stopwatch.StartNew();
            foreach (var t in all) await link.Send(t, Cancel);
            return time.ElapsedMilliseconds;
        }
        // On a busy computer anything can take long now and then, but not each time.
        async Task IsAtOnce(Func<Task> before, Telegram t)
        {
            for (var i = 0; i < 40; i++)
            {
                await before();
                if (await Time(t) < 150) return;
            }
            Assert.Fail("It has to wait");
        }
        var (look, question) = (Telegram.Control(0x1106, TransportKind.Connect), Telegram.ToAll(Service.IndividualAddressRead));
        Assert.InRange(await Time(look, question), 450, long.MaxValue);
        // It is the same between two questions, for the answers to the first one are not for the second.
        Assert.InRange(await Time(question, question), 450, long.MaxValue);
        // Nothing else has to wait, and nothing waits longer than that.
        await IsAtOnce(() => link.Send(question, Cancel), look);
        await IsAtOnce(async () =>
        {
            await Task.Delay(600, Cancel);
            await link.Send(Telegram.ToGroup(Service.GroupValueRead, 0x0999), Cancel);
        }, question);
    }

    /// <summary>Lines hang on the main line of their area, and the main lines on the backbone.</summary>
    [Theory]
    [InlineData("1.1.250", "1.1.0", 0)] [InlineData("1.1.250", "1.0.0", 1)] [InlineData("1.0.250", "1.1.0", 1)] [InlineData("1.1.250", "1.2.0", 2)] [InlineData("1.1.250", "0.0.0", 2)]
    [InlineData("1.1.250", "2.0.0", 3)] [InlineData("1.1.250", "2.1.0", 4)] [InlineData("0.0.250", "2.1.0", 2)] [InlineData("0.1.250", "1.1.0", 3)] [InlineData("0.1.250", "0.0.0", 1)]
    public void The_couplers_between_two_lines_are_known(string from, string to, int count)
    {
        static ushort Of(string text) => KnxAddress.TryIndividual(text, out var a) ? a : throw new FormatException(text);
        Assert.Equal(count, BusNetwork.CouplersBetween(Of(from), Of(to)));
    }

    // ------------------------------------------------------------ the network

    [Theory]
    [InlineData(false, null)] [InlineData(true, null)] [InlineData(true, "secret ä")]
    public async Task A_tunnel_goes_through_the_network(bool isTcp, string? password)
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus, password);
        var options = new TunnelOptions("127.0.0.1", isTcp ? at.TcpPort : at.Port) { IsTcp = isTcp, Password = password, Code = password == null ? null : "code" };
        var all = new List<string>();
        await using (var link = await TunnelLink.Open(options, Cancel))
        {
            link.Received += t => { lock (all) all.Add($"{t}"); };
            Assert.Equal(0x11FA, link.Address);
            Assert.Equal([1], (await link.ReadGroup(0x0801, cancel: Cancel))!.Value!);
            // What comes twice is told once.
            await at.Tell(Telegram.ToGroup(Service.GroupValueWrite, 0x0803, [5]).ToFrame(Telegram.Indication), !isTcp);
            await using var d = new BusDevice(link, 0x1105);
            Assert.Equal(0x07B0, await d.Descriptor(Cancel));
            Assert.Equal(40, (await d.Memory(0x4000, 40, null, Cancel)).Length);
            Assert.False(await link.Send(Telegram.Control(0x1109, TransportKind.Connect), Cancel));
        }
        Assert.Equal(["1.1.250 → 1/0/1 Read", "1.1.5 → 1/0/1 Response 01", "0.0.0 → 1/0/3 Write 05"], all.Take(3));
        Assert.Single(all, t => t.Contains("1/0/3"));
        Assert.True(await Soon(() => at.IsClosed));
        if (password == null) return;
        Assert.Contains("password", (await Assert.ThrowsAsync<BusException>(() => TunnelLink.Open(options with { Password = "wrong" }, Cancel))).Message);
        Assert.Contains("code", (await Assert.ThrowsAsync<BusException>(() => TunnelLink.Open(options with { Code = "wrong" }, Cancel))).Message);
    }

    /// <summary>On a group and a port of its own, and only within this computer: no router hears of it.</summary>
    [Fact]
    public async Task Routers_pass_on_what_each_says()
    {
        var (here, group) = (System.Net.IPAddress.Loopback, System.Net.IPAddress.Parse("239.192.23.12"));
        int port;
        using (var free = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(here, 0))) port = ((System.Net.IPEndPoint)free.Client.LocalEndPoint!).Port;
        await using var one = RoutingLink.Open(0x11FA, group, here, port: port);
        await using var other = RoutingLink.Open(0x11FB, group, here, port: port);
        var (heard, own) = (new List<string>(), new List<string>());
        one.Received += t => { lock (own) own.Add($"{(t.IsOwn ? "own " : "")}{t}"); };
        other.Received += t =>
        {
            lock (heard) heard.Add($"{(t.IsOwn ? "own " : "")}{t}");
            if (t.Service == Service.GroupValueRead) _ = other.Send(Telegram.ToGroup(Service.GroupValueResponse, t.Destination, [1], true), Cancel);
        };
        Assert.Equal([1], (await one.ReadGroup(0x0801, cancel: Cancel))!.Value!);
        Assert.Equal(["1.1.250 → 1/0/1 Read", "own 1.1.251 → 1/0/1 Response 01"], await Told(heard, 2));
        // What comes back of one's own is not told a second time.
        await Task.Delay(100, Cancel);
        Assert.Equal(["own 1.1.250 → 1/0/1 Read", "1.1.251 → 1/0/1 Response 01"], await Told(own, 2));
        // A router with too much to do asks the others to wait.
        using var router = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(here, 0));
        router.Client.SetSocketOption(System.Net.Sockets.SocketOptionLevel.IP, System.Net.Sockets.SocketOptionName.MulticastInterface, here.GetAddressBytes());
        // Half a second from here on; the clock has steps of 16 ms.
        var since = Environment.TickCount64;
        await router.SendAsync(Hex("06 10 05 32 00 0C 06 00 01 F4 00 00"), new System.Net.IPEndPoint(group, port), Cancel);
        await Task.Delay(100, Cancel);
        Assert.NotNull(await one.ReadGroup(0x0801, cancel: Cancel));
        Assert.InRange(Environment.TickCount64 - since, 480, (long)Long.TotalMilliseconds);
    }

    /// <summary>Many interfaces do not say it when they are looked for, or nobody has looked for them. Their management knows it.</summary>
    [Theory]
    [InlineData(66, false, 66), InlineData(66, true, 66), InlineData(9, false, 15), InlineData(1000, false, 254)]
    // It has no management, or says nothing to it.
    [InlineData(null, false, 15), InlineData(null, true, 15), InlineData(0, false, 15)]
    public async Task An_interface_is_asked_how_long_telegrams_it_takes(int? told, bool isTcp, int most)
    {
        using var at = new VirtualInterface(House().Bus) { MaxApdu = told };
        var way = new TunnelOptions("127.0.0.1", isTcp ? at.TcpPort : at.Port) { IsTcp = isTcp };
        await using (var link = await TunnelLink.Open(way, Cancel))
        {
            // This connection is not left open.
            SpinWait.SpinUntil(() => !at.Managed.IsOpen, Long);
            Assert.Equal((most, (told > 0 ? 1 : 0, false)), (link.MaxApdu, at.Managed));
            Assert.NotNull(await link.ReadGroup(0x0801, cancel: Cancel));
        }
        // What is known already is not asked.
        await using var known = await TunnelLink.Open(way with { MaxApdu = 100 }, Cancel);
        Assert.Equal((100, told > 0 ? 1 : 0), (known.MaxApdu, at.Managed.Count));
    }

    /// <summary>Whoever opens a connection hears of its end only when he has it. So what is over by then must not look like an open one.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_connection_that_ends_while_it_is_opened_is_none(bool isTcp)
    {
        using var at = new VirtualInterface(House().Bus) { MaxApdu = 0, ThrowsOut = true };
        var none = await Assert.ThrowsAsync<BusException>(() => TunnelLink.Open(new("127.0.0.1", isTcp ? at.TcpPort : at.Port) { IsTcp = isTcp }, Cancel).WaitAsync(Long, Cancel));
        Assert.Contains("closed", none.Message);
        Assert.True(none.IsNoBus);
    }

    [Fact]
    public async Task A_packet_that_is_lost_is_sent_again_and_the_end_is_noticed()
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus);
        await using var link = await TunnelLink.Open(new("127.0.0.1", at.Port), Cancel);
        at.Lose = 1;
        Assert.NotNull(await link.ReadGroup(0x0801, cancel: Cancel));
        Assert.Equal(1, at.Repeated);
        var lost = new TaskCompletionSource<BusException?>();
        link.Lost += lost.SetResult;
        await at.Throw();
        Assert.Contains("closed", (await lost.Task.WaitAsync(Long, Cancel))!.Message);
        Assert.True((await Assert.ThrowsAsync<BusException>(() => link.ReadGroup(0x0801, cancel: Cancel))).IsNoBus);
    }

    /// <summary>One interface gives the next telegram the same number when it has no acknowledgement yet. It is no repeat when it says something else.</summary>
    [Fact]
    public async Task Two_telegrams_with_one_number_are_both_told()
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus);
        await using var link = await TunnelLink.Open(new("127.0.0.1", at.Port), Cancel);
        var all = new List<string>();
        link.Received += t => { lock (all) all.Add($"{t}"); };
        static byte[] Frame(byte value) => Telegram.ToGroup(Service.GroupValueWrite, 0x0803, [value]).ToFrame(Telegram.Indication);
        await at.TellAtOnce(Frame(5), Frame(5), Frame(6), Frame(6));
        await at.Tell(Frame(7));
        Assert.Equal(["0.0.0 → 1/0/3 Write 05", "0.0.0 → 1/0/3 Write 06", "0.0.0 → 1/0/3 Write 07"], await Told(all, 3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_the_interface_refuses_is_said_once_more_and_then_it_ends(bool isRefused)
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus);
        await using var link = await TunnelLink.Open(new("127.0.0.1", at.Port), Cancel);
        void Next(int count) { if (isRefused) at.Refuse = count; else at.Lose = count; }
        Next(1);
        Assert.NotNull(await link.ReadGroup(0x0801, cancel: Cancel));
        Assert.Equal(1, at.Repeated);
        Assert.False(at.IsClosed);
        Next(2);
        var e = await Assert.ThrowsAsync<BusException>(() => link.ReadGroup(0x0801, cancel: Cancel));
        Assert.True(e.IsNoBus);
        Assert.Contains(isRefused ? "refused a telegram (error 26)" : "stopped responding", e.Message);
        Assert.Equal(3, at.Repeated);
        Assert.True(link.IsLost);
        // It was told, so the tunnel is free again.
        Assert.True(await Soon(() => at.IsClosed));
    }

    [Fact]
    public async Task It_asks_four_times_whether_the_connection_lives()
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus) { RefuseStates = 3 };
        await using var link = await TunnelLink.Open(new("127.0.0.1", at.Port) { StateEach = TimeSpan.FromMilliseconds(100) }, Cancel);
        var lost = new TaskCompletionSource<BusException?>();
        link.Lost += lost.SetResult;
        // The fourth answer is a good one.
        Assert.True(await Soon(() => at.StatesAsked >= 5));
        Assert.False(link.IsLost);
        at.RefuseStates = 100;
        Assert.Contains("connection ID no longer valid", (await lost.Task.WaitAsync(Long, Cancel))!.Message);
        Assert.True(await Soon(() => at.IsClosed));
    }

    /// <summary>The interface has said what is wrong. Whoever looks for the reason needs that, and not another one.</summary>
    [Theory]
    [InlineData(0x26, "the interface reports an error of its data connection")]
    [InlineData(0x27, "the interface is not connected to the bus")]
    [InlineData(0x29, "the interface reports error 29")]
    public async Task A_lost_connection_has_the_reason_of_the_interface(byte error, string why)
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus) { RefuseStates = 100, StateError = error };
        await using var link = await TunnelLink.Open(new("127.0.0.1", at.Port) { StateEach = TimeSpan.FromMilliseconds(100) }, Cancel);
        var lost = new TaskCompletionSource<BusException?>();
        link.Lost += lost.SetResult;
        Assert.Equal($"Connection to {link.Name} lost: {why}.", (await lost.Task.WaitAsync(Long, Cancel))!.Message);
    }

    /// <summary>One interface opens a connection only when it is told where to answer, and from behind a router no answer comes to our address.</summary>
    [Theory]
    [InlineData(true, false)] [InlineData(false, true)]
    public async Task It_finds_out_where_an_interface_sends_its_answers(bool wantsAddress, bool isFarAway)
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus) { WantsAddress = wantsAddress, IsFarAway = isFarAway };
        var about = await IpInterface.Describe(new(System.Net.IPAddress.Loopback, at.Port), Cancel);
        Assert.Equal(("Virtual", true), (about?.Name, about?.HasTunnels));

        var link = await TunnelLink.Open(new("127.0.0.1", at.Port) { StateEach = TimeSpan.FromMilliseconds(100) }, Cancel);
        Assert.NotNull(await link.ReadGroup(0x0801, cancel: Cancel));
        Assert.True(await Soon(() => at.StatesAsked >= 2));
        Assert.False(link.IsLost);
        await link.DisposeAsync();
        Assert.True(at.IsClosed);
    }

    [Fact]
    public async Task Where_nobody_is_it_says_so()
    {
        using var nobody = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        var port = ((System.Net.IPEndPoint)nobody.Client.LocalEndPoint!).Port;
        Assert.Contains("does not respond", (await Assert.ThrowsAsync<BusException>(() => TunnelLink.Open(new("127.0.0.1", port), Cancel))).Message);
        Assert.Null(await IpInterface.Describe(new(System.Net.IPAddress.Loopback, port), Cancel));
    }

    /// <summary>A packet may be broken on its way, or come from somebody else. What follows it is heard all the same.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task A_broken_packet_does_not_end_the_listening(bool isTcp)
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus);
        await using var link = await TunnelLink.Open(new("127.0.0.1", isTcp ? at.TcpPort : at.Port) { IsTcp = isTcp }, Cancel);
        var all = new List<string>();
        link.Received += t => { lock (all) all.Add($"{t}"); };
        await at.TellBroken();
        await at.Tell(Telegram.ToGroup(Service.GroupValueWrite, 0x0803, [5]).ToFrame(Telegram.Indication));
        Assert.Equal(["0.0.0 → 1/0/3 Write 05"], await Told(all, 1));
        Assert.False(link.IsLost);
        // And an answer still finds its way.
        Assert.Equal([1], (await link.ReadGroup(0x0801, cancel: Cancel))!.Value!);
    }

    /// <summary>Something in the network that takes a connection over TCP, and then does what a test wants.</summary>
    private sealed class Stranger : IDisposable
    {
        private readonly System.Net.Sockets.TcpListener _tcp = new(System.Net.IPAddress.Loopback, 0);
        public int Port => ((System.Net.IPEndPoint)_tcp.LocalEndpoint).Port;

        public Stranger(Func<System.Net.Sockets.TcpClient, Task> does)
        {
            _tcp.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    System.Net.Sockets.TcpClient c;
                    try { c = await _tcp.AcceptTcpClientAsync(); }
                    catch (Exception e) when (e is System.Net.Sockets.SocketException or ObjectDisposedException) { return; }
                    try { await does(c); }
                    catch (IOException) { }
                    finally { c.Dispose(); }
                }
            });
        }

        /// <summary>It closes the connection without a word, so the other side is told that it was reset.</summary>
        public static Stranger Rude() => new(c => { c.LingerState = new(true, 0); return Task.CompletedTask; });

        public void Dispose() => _tcp.Dispose();
    }

    /// <summary>Over TCP an interface can break the connection in the middle of the first words. That is said as plainly as when nobody is there.</summary>
    [Theory]
    [InlineData(null)] [InlineData("secret")]
    public async Task An_interface_that_hangs_up_at_once_is_told_in_plain_words(string? password)
    {
        using var rude = Stranger.Rude();
        var e = await Assert.ThrowsAsync<BusException>(() => TunnelLink.Open(new("127.0.0.1", rude.Port) { IsTcp = true, Password = password }, Cancel));
        Assert.True(e.IsNoBus);
        Assert.Contains("closed the connection", e.Message);
    }

    /// <summary>On Linux that can already be heard while the connection is made. So the test before this one can only see it now and then.</summary>
    [Theory]
    [InlineData(SocketError.ConnectionReset, "closed the connection")] [InlineData(SocketError.Shutdown, "closed the connection")]
    [InlineData(SocketError.ConnectionRefused, "cannot be reached")] [InlineData(SocketError.HostUnreachable, "cannot be reached")]
    public void Who_hangs_up_was_there(SocketError why, string said)
    {
        var e = Wire.WhyNot(new(IPAddress.Loopback, 3671), new SocketException((int)why));
        Assert.True(e.IsNoBus);
        Assert.StartsWith($"127.0.0.1:3671 {said}: ", e.Message);
    }

    /// <summary>The answer that opens a session has a certain length. One that is shorter opens none.</summary>
    [Fact]
    public async Task A_session_that_is_answered_too_short_is_refused()
    {
        using var odd = new Stranger(async c =>
        {
            var s = c.GetStream();
            var head = new byte[6];
            await s.ReadExactlyAsync(head, Cancel);
            await s.ReadExactlyAsync(new byte[System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(4)) - 6], Cancel);
            await s.WriteAsync(Packet.Make(IpService.SessionResponse, [0]), Cancel);
            // Until the other side has read it and is gone.
            await s.ReadAtLeastAsync(new byte[1], 1, false, Cancel);
        });
        var e = await Assert.ThrowsAsync<BusException>(() => TunnelLink.Open(new("127.0.0.1", odd.Port) { IsTcp = true, Password = "secret" }, Cancel));
        Assert.Contains("All secure sessions of the interface are in use", e.Message);
    }

    // ------------------------------------------------------------ the station

    /// <summary>Whatever goes wrong with one connection, it is told, and the next one is tried as if nothing had been.</summary>
    private static async Task GoesOnAfter(BusWay odd)
    {
        await using var station = new BusStation();
        station.Open(odd);
        Assert.True(await Soon(() => station.Info.State == BusState.Off), $"{station.Info}");
        Assert.False(string.IsNullOrEmpty(station.Info.Error));
        var (bus, _) = House();
        using var at = new VirtualInterface(bus);
        station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        Assert.True(await Soon(() => station.Info.IsOn), $"{station.Info}");
        Assert.Equal([1], (await station.Link!.ReadGroup(0x0801, cancel: Cancel))!.Value!);
    }

    /// <summary>Nothing can be made of a port that no network has. That is a failure like any other, and not the end of the station.</summary>
    [Fact]
    public Task The_station_goes_on_after_a_way_that_nothing_can_be_made_of() => GoesOnAfter(new(BusKind.Tunnel, "Typo") { Host = "127.0.0.1", Port = 70000 });

    [Fact]
    public async Task The_station_goes_on_after_an_interface_that_hangs_up()
    {
        using var rude = Stranger.Rude();
        await GoesOnAfter(new(BusKind.Tunnel, "Rude") { Host = "127.0.0.1", Port = rude.Port, IsTcp = true });
    }

    /// <summary>Nobody is told the password of a connection that is open. All the same it can become a bus monitor, and be as before again.</summary>
    [Fact]
    public async Task A_connection_is_opened_in_another_way_without_its_password()
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus, "secret");
        await using var station = new BusStation();
        station.Open(new(BusKind.Tunnel, "Attic") { Host = "127.0.0.1", Port = at.TcpPort, Password = "secret" });
        Assert.True(await Soon(() => station.Info.IsOn), $"{station.Info}");
        var way = station.Info.Way!;
        Assert.Equal((null, true, 0x02), (way.Password, way.WasSecure, at.Layer));

        station.Open(way with { IsBusMonitor = true });
        Assert.True(await Soon(() => station.Info is { IsOn: true, IsBusMonitor: true }), $"{station.Info}");
        Assert.Equal((null, 0x80), (station.Info.Way!.Password, at.Layer));
        // It is there after a failure too, or nobody could go back.
        at.HasBusMonitor = false;
        station.Open(way with { IsBusMonitor = true });
        Assert.True(await Soon(() => station.Info.State == BusState.Off), $"{station.Info}");
        station.Open(way);
        Assert.True(await Soon(() => station.Info is { IsOn: true, IsBusMonitor: false }), $"{station.Info}");

        // It is not for another tunnel, and whoever has disconnected has to know it for the next time.
        station.Open(way with { User = 3 });
        Assert.True(await Soon(() => station.Info.State == BusState.Off), $"{station.Info}");
        station.Open(new(BusKind.Tunnel, "Attic") { Host = "127.0.0.1", Port = at.TcpPort, Password = "secret" });
        Assert.True(await Soon(() => station.Info.IsOn), $"{station.Info}");
        station.Close();
        station.Open(way);
        Assert.True(await Soon(() => station.Info.State == BusState.Off), $"{station.Info}");
    }

    /// <summary>The number of an error tells nobody that it is the interface that cannot do this.</summary>
    [Fact]
    public async Task An_interface_without_a_bus_monitor_says_so()
    {
        var (bus, _) = House();
        using var at = new VirtualInterface(bus) { HasBusMonitor = false };
        var e = await Assert.ThrowsAsync<BusException>(() => TunnelLink.Open(new("127.0.0.1", at.Port) { IsBusMonitor = true }, Cancel));
        Assert.Equal("The interface does not support bus monitor mode.", e.Message);
        var reports = new FakeReports(bus, isOld: false) { HasBusMonitor = false };
        await using var link = new UsbLink(reports) { Name = "USB" };
        Assert.Equal("USB does not support bus monitor mode.", (await Assert.ThrowsAsync<BusException>(() => link.Begin(isBusMonitor: true, Cancel))).Message);
        var old = new FakeReports(bus, isOld: true);
        await using var other = new UsbLink(old) { Name = "USB" };
        Assert.Equal("Bus monitor mode of USB is not supported (EMI2 only).", (await Assert.ThrowsAsync<BusException>(() => other.Begin(isBusMonitor: true, Cancel))).Message);
    }

    /// <summary>The examples of AN159 and of RFC 7748.</summary>
    [Fact]
    public void The_cryptography_is_the_one_of_the_standard()
    {
        Assert.Equal("E158E4012047BD6CC41AAFBC5C04C1FC", Convert.ToHexString(IpSecure.DeviceKey("trustme")));
        Assert.Equal("03FCEDB66660251EC81A1A716901696A", Convert.ToHexString(IpSecure.UserKey("secret")));
        Assert.Equal("A922505AAA436163570BD5494C2DF2A3", Convert.ToHexString(IpSecure.Prove(IpSecure.DeviceKey("trustme"),
            Hex("06 10 09 52 00 38 00 01 b7 52 be 24 64 59 26 0f 6b 0c 48 01 fb d5 a6 75 99 f8 3b 40 57 b3 ef 1e 79 e4 69 ac 17 23 4e 15"))));
        Assert.Equal("C3DA55379DE9C6908E94EA4DF28D084F32ECCF03491C71F754B4075577A28552",
            Convert.ToHexString(IpSecure.Share(Hex("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4"), Hex("e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c"))));
        var (own, other) = (Enumerable.Range(1, 32).Select(i => (byte)(i * 7)).ToArray(), Enumerable.Range(1, 32).Select(i => (byte)(i * 11)).ToArray());
        Assert.Equal(IpSecure.Share(own, IpSecure.PublicOf(other)), IpSecure.Share(other, IpSecure.PublicOf(own)));
        var (n, key, about, packet) = (new IpSecure.Nonce(7, new byte[6], 0), IpSecure.UserKey("secret"), Hex("0610095000370001"), Hex("06100420 0011 04 01 00 00"));
        var (data, mac) = IpSecure.Close(key, n, about, packet);
        Assert.Equal(packet, IpSecure.Open(key, n, about, data, mac));
        data[3] ^= 1;
        Assert.Null(IpSecure.Open(key, n, about, data, mac));
    }

    // ------------------------------------------------------------ USB

    [Fact]
    public void Reports_are_split_and_joined()
    {
        var body = Enumerable.Range(0, 150).Select(i => (byte)i).ToArray();
        var reports = UsbLink.Split(1, 3, body).ToList();
        Assert.Equal((3, "01153D", "01243D"), (reports.Count, Convert.ToHexString(reports[0][..3]), Convert.ToHexString(reports[1][..3])));
        Assert.Equal(0x36, reports[2][1]);
        Assert.Equal("01130C000800040103000011223344", Convert.ToHexString(UsbLink.Split(1, 3, [0x11, 0x22, 0x33, 0x44]).Single()[..15]));
        var joiner = new UsbLink.Joiner();
        Assert.Null(joiner.Add(reports[1]));
        Assert.Null(joiner.Add(reports[0]));
        Assert.Null(joiner.Add(reports[1]));
        Assert.Equal(body, joiner.Add(reports[2])!.Value.Body);
    }

    private sealed class FakeReports(VirtualBus bus, bool isOld) : IReports
    {
        private readonly System.Threading.Channels.Channel<byte[]> _back = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        private readonly UsbLink.Joiner _joiner = new();
        public List<string> Said { get; } = [];
        public bool HasBusMonitor { get; init; } = true;
        /// <summary>It can be started again without its plug.</summary>
        public bool KnowsReset { get; init; } = true;
        /// <summary>1 is the bus monitor, and another program has left it so.</summary>
        public byte Mode { get; private set; } = 1;
        // As a real one does it: after the bus monitor has heard something, the next telegram of others is lost, unless it is started
        // again. Then it says for a while that it has no bus.
        private bool _losesOne;
        private int _starts;
        private void Say(byte protocol, byte service, byte[] body) { foreach (var r in UsbLink.Split(protocol, service, body)) _back.Writer.TryWrite(r); }

        public void Inject(byte protocol, byte service, byte[] body)
        {
            if (_losesOne && body[0] == Telegram.Indication) { _losesOne = false; return; }
            _losesOne |= body[0] == 0x2B;
            Say(protocol, service, body);
        }

        /// <summary>From now on nothing can be read from it, and this is why.</summary>
        public void Break(Exception why) => _back.Writer.TryComplete(why);

        public ValueTask Write(byte[] report, CancellationToken cancel)
        {
            if (_joiner.Add(report) is not var (protocol, service, body)) return default;
            Said.Add($"{protocol:X2}{service:X2} {Convert.ToHexString(body)}");
            switch (protocol, service, body)
            {
                case (0x0F, 1, [1]): Say(0x0F, 2, [1, 0, (byte)(isOld ? 3 : 7)]); break;
                case (0x0F, 1, [3]): Say(0x0F, 2, [3, (byte)(_starts-- > 0 ? 0 : 1)]); break;
                case (1, 3, [0xF1]) when KnowsReset:
                    (Mode, _losesOne, _starts) = (0, false, 3);
                    Say(1, 3, [0xF0]);
                    // It tells that without being asked too.
                    Say(0x0F, 4, [3, 0]);
                    break;
                case (1, 2, [0xA7]): Say(1, 2, [0xA8, 0x11, 0xFA, 1, 2, 3, 4, 5, 6]); break;
                case (1, 3, [0xFC, 0, 8, 1, 52, ..]): Say(1, 3, [0xFB, 0, 8, 1, 52, 0x10, 1, Mode]); break;
                // Nothing is written, and the last byte tells why.
                case (1, 3, [0xF6, 0, 8, 1, 52, _, _, 1]) when !HasBusMonitor: Say(1, 3, [0xF5, 0, 8, 1, 52, 0, 1, 6]); break;
                case (1, 3, [0xF6, 0, 8, 1, 52, _, _, var mode]): Mode = mode; Say(1, 3, [0xF5, 0, 8, 1, 52, 0x10, 1]); break;
                case (1, 3, [0xF6, 0, var objType, 1, var pid, ..]): Say(1, 3, [0xF5, 0, objType, 1, pid, 0x10, 1]); break;
                case (1, 3, [0xFC, 0, 0, 1, var id, ..]): Say(1, 3, [0xFB, 0, 0, 1, id, 0x10, 1, .. id switch { 11 => new byte[] { 0x00, 0xFA, 1, 2, 3, 4 }, 12 => [0x00, 0xFA], 57 => [0x11], 58 => [0xFA], _ => [0, 55] }]); break;
                case (1, _, [0x11, ..]):
                    byte[] f = isOld ? [body[0], 0, (byte)(body[1] | 0xB0), (byte)(body[6] & 0xF0), 0, 0, body[4], body[5], (byte)(body[6] & 15), .. body[7..]] : body;
                    Telegram.TryRead(f, out var t);
                    var (heard, answers) = bus.Hear(t!.AsSent(0x11FA, false));
                    foreach (var c in answers.Select(a => a.ToFrame(Telegram.Indication)).Prepend(t.AsSent(0x11FA, !heard).ToFrame(Telegram.Confirmation)))
                        Say(1, service, isOld ? [c[0], c[2], c[4], c[5], c[6], c[7], (byte)(c[3] & 0xF0 | c[8]), .. c[9..]] : c);
                    break;
            }
            return default;
        }

        public async ValueTask<int> Read(byte[] report, CancellationToken cancel)
        {
            byte[] r;
            try { r = await _back.Reader.ReadAsync(cancel); }
            catch (System.Threading.Channels.ChannelClosedException e) when (e.InnerException != null) { throw e.InnerException; }
            r.CopyTo(report, 0);
            return r.Length;
        }
        public void Dispose() { }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task An_interface_at_USB_works_in_the_new_form_and_the_old(bool isOld)
    {
        var (bus, _) = House();
        var reports = new FakeReports(bus, isOld);
        await using (var link = new UsbLink(reports) { Name = "USB" })
        {
            await link.Begin(Cancel);
            Assert.Equal((0x11FA, isOld ? 15 : 55), (link.Address, link.MaxApdu));
            Assert.Equal([0x0C, 0x1A], (await link.ReadGroup(0x0802, cancel: Cancel))!.Value!);
            await using var d = new BusDevice(link, 0x1105);
            Assert.Equal(0x07B0, await d.Descriptor(Cancel));
            Assert.Equal(100, (await d.Memory(0x4000, 100, null, Cancel)).Length);
        }
        // It is left as it was found.
        Assert.Equal(isOld ? "0102 A91E123456789A" : "0103 F600080134100101", reports.Said[^1]);
    }

    /// <summary>The bus can go before anybody listens to the link: while that is still being opened, as with a loose plug. Whoever listens then is told too, and does not take it for a good one for ever.</summary>
    [Fact]
    public async Task A_link_says_that_it_is_lost_also_to_those_who_listen_later()
    {
        var (bus, _) = House();
        var reports = new FakeReports(bus, isOld: true);
        await using var link = new UsbLink(reports) { Name = "USB" };
        await link.Begin(Cancel);
        // The interface tells by itself that it has no bus.
        reports.Inject(0x0F, 4, [3, 0]);
        Assert.True(await Soon(() => link.IsLost));
        BusException? why = null;
        link.Lost += e => why = e;
        Assert.Equal("Connection to USB lost: bus disconnected.", why?.Message);
    }

    /// <summary>However the listening ends, the link says that it is lost. One that hears nothing more and seems to live is worse than none.</summary>
    [Fact]
    public async Task A_link_that_cannot_listen_any_more_says_so()
    {
        var (bus, _) = House();
        var reports = new FakeReports(bus, isOld: false);
        await using var link = new UsbLink(reports) { Name = "USB" };
        await link.Begin(Cancel);
        var lost = new TaskCompletionSource<BusException?>();
        link.Lost += lost.SetResult;
        // Not one of the ways in which an interface is known to fail.
        reports.Break(new InvalidOperationException("The driver has had enough."));
        Assert.Contains("had enough", (await lost.Task.WaitAsync(Long, Cancel))!.Message);
        Assert.True((await Assert.ThrowsAsync<BusException>(() => link.ReadGroup(0x0802, cancel: Cancel))).IsNoBus);
    }

    [Fact]
    public void Looking_for_interfaces_at_USB_does_no_harm() => Assert.NotNull(UsbInterface.All());

    [Fact]
    public async Task Usb_bus_monitor_receives_raw_tp1_frames_blocks_sending_and_restores_mode()
    {
        var (bus, _) = House();
        var reports = new FakeReports(bus, isOld: false);
        var seen = new List<BusmonFrame>();
        var gotTwo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using (var link = new UsbLink(reports) { Name = "USB" })
        {
            link.Monitored += f => { seen.Add(f); if (seen.Count == 2) gotTwo.TrySetResult(); };
            await link.Begin(isBusMonitor: true, Cancel);
            Assert.True(link.IsBusMonitor);
            Assert.Equal("cEMI", link.Emi);
            Assert.Equal(0x00FA, link.Manufacturer);
            Assert.Equal([0x00, 0xFA, 1, 2, 3, 4], link.Serial);

            // Passive bus monitor refuses sending.
            await Assert.ThrowsAsync<BusException>(() => link.Send(Telegram.ToGroup(Service.GroupValueRead, 0x0801), Cancel));

            // Inject a standard TP1 group write frame + 1-byte ACK (0xCC).
            byte[] tp1 = [0xBC, 0x11, 0x05, 0x08, 0x01, 0xE1, 0x00, 0x81, 0x00];
            byte xor = 0;
            for (var i = 0; i < tp1.Length - 1; i++) xor ^= tp1[i];
            tp1[^1] = (byte)~xor;
            reports.Inject(1, 3, [0x2B, 0x07, 0x03, 0x01, 0x00, 0x04, 0x02, 0x10, 0x20, .. tp1]);
            reports.Inject(1, 3, [0x2B, 0x07, 0x03, 0x01, 0x01, 0x04, 0x02, 0x10, 0x25, 0xCC]);

            await gotTwo.Task.WaitAsync(Long, Cancel);
        }

        // Restores Data Link Layer mode (0) on close.
        Assert.Equal("0103 F600080134100100", reports.Said[^1]);
        Assert.Equal(2, seen.Count);
        Assert.True(seen[0].IsChecksumValid);
        Assert.Equal(0x1105, seen[0].Telegram!.Source);
        Assert.Equal(0x0801, seen[0].Telegram!.Destination);
        Assert.Equal(BusmonAck.Ack, seen[1].Ack);

        // BusRecord XML round-trip for L_Busmon.ind frames.
        var file = Path.Combine(Path.GetTempPath(), $"busmon-{Guid.NewGuid():N}.xml");
        try
        {
            var now = DateTime.Now;
            BusRecord.Save(file, [Heard.FromMonitor(1, now, seen[0]), Heard.FromMonitor(2, now.AddMilliseconds(5), seen[1])]);
            var loaded = BusRecord.Load(file);
            Assert.Equal(2, loaded.Count);
            Assert.NotNull(loaded[0].Monitor);
            Assert.Equal(0x1105, loaded[0].Monitor!.Telegram!.Source);
            Assert.Equal(BusmonAck.Ack, loaded[1].Monitor!.Ack);
        }
        finally { if (File.Exists(file)) File.Delete(file); }
    }

    /// <summary>After the bus monitor an interface may lose the telegram that comes first, which can be the answer of a device. It is started again then.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task Nothing_is_lost_after_the_bus_monitor_at_USB(bool isOurs)
    {
        var (bus, _) = House();
        var reports = new FakeReports(bus, isOld: false);
        byte[] frame = [0x2B, 0x07, 0x03, 0x01, 0x00, 0x04, 0x02, 0x10, 0x20, 0xBC, 0x11, 0x05, 0x08, 0x01, 0xE1, 0x00, 0x81, 0x09];
        if (isOurs)
            await using (var monitor = new UsbLink(reports) { Name = "USB" })
            {
                var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                monitor.Monitored += _ => heard.TrySetResult();
                await monitor.Begin(isBusMonitor: true, Cancel);
                reports.Inject(1, 3, frame);
                await heard.Task.WaitAsync(Long, Cancel);
            }
        // Another program has ended in the middle of it.
        else reports.Inject(1, 3, frame);

        await using var link = new UsbLink(reports) { Name = "USB" };
        var first = new TaskCompletionSource<Telegram>(TaskCreationOptions.RunContinuationsAsynchronously);
        link.Received += t => first.TrySetResult(t);
        await link.Begin(Cancel);
        Assert.Equal(0, reports.Mode);
        foreach (var group in new ushort[] { 0x0801, 0x0802 })
            reports.Inject(1, 3, Telegram.ToGroup(Service.GroupValueWrite, group, [1], true).AsSent(0x1105, false).ToFrame(Telegram.Indication));
        Assert.Equal(0x0801, (await first.Task.WaitAsync(Long, Cancel)).Destination);
    }

    /// <summary>One that cannot be started again works in the usual way all the same.</summary>
    [Fact]
    public async Task An_interface_at_USB_that_knows_no_reset_leaves_the_bus_monitor_too()
    {
        var (bus, _) = House();
        var reports = new FakeReports(bus, isOld: false) { KnowsReset = false };
        await using (var monitor = new UsbLink(reports) { Name = "USB" }) await monitor.Begin(isBusMonitor: true, Cancel);
        Assert.Equal(0, reports.Mode);
        await using var link = new UsbLink(reports) { Name = "USB" };
        await link.Begin(Cancel);
        Assert.Equal([0x0C, 0x1A], (await link.ReadGroup(0x0802, cancel: Cancel))!.Value!);
    }

    /// <summary>What stands in the monitor beside a telegram to a device.</summary>
    [Theory]
    [InlineData("0300", "type 0")]
    [InlineData("034007B0", "mask 07B0")]
    [InlineData("03D500381001", "object 0, property 56 (max. APDU length)")]
    [InlineData("03D60038100100FE", "object 0, property 56 (max. APDU length): $00FE")]
    [InlineData("03D600380001", "object 0, property 56 (max. APDU length): refused")]
    [InlineData("03D501174001", "object 1, property 23 (table), elements 1 to 4")]
    [InlineData("03D501171000", "object 1, property 23 (table), number of elements")]
    [InlineData("03D503361002", "object 3, property 54, element 2")]
    [InlineData("020C4000", "$4000, 12 bytes")]
    [InlineData("024240000102", "$4000, 2 bytes: $0102")]
    [InlineData("02404000", "$4000: refused")]
    [InlineData("01CC0000001038010001", "object type 0, property 56 (max. APDU length)")]
    [InlineData("01CD001100203602000301FF", "object type 17, instance 2, property 54, elements 3 to 4: $01FF")]
    // These are the keys of groups.
    [InlineData("01CD001100203502000301FF", "object type 17, instance 2, property 53, elements 3 to 4")]
    [InlineData("03D1001234ABCD", "with key")]
    [InlineData("03D100FFFFFFFF", "without key")]
    [InlineData("03D203", "level 3")]
    [InlineData("0380", "")]
    [InlineData("03810200", "erase code 2 (factory reset), channel 0")]
    [InlineData("03A1000005", "no error, process time 5 s")]
    [InlineData("03A1010000", "error code 1 (access denied), process time 0 s")]
    [InlineData("018108", "channel 1, read count 8")]
    [InlineData("03D8000003", "object 0, property index 3")]
    [InlineData("03D9000B0211000130", "object 0, property 11 (serial number): type 17 (PDT_GENERIC_01), max. 1 element, read level 3, read only")]
    [InlineData("03D903050580000A31", "object 3, property 5 (load state): type 0 (PDT_CONTROL), max. 10 elements, read level 3, write level 1")]
    [InlineData("00C01105", "1.1.5")]
    [InlineData("03DE00FA01020304110500000000", "00FA:01020304, 1.1.5")]
    [InlineData("03DB00000B00FA01020304", "object type 0, property 11 (serial number): $00FA01020304")]
    [InlineData("03F1100000000000", "")]
    // Too short for what it says to be.
    [InlineData("03D50038", "$0038")]
    [InlineData("80", "")]
    public void A_telegram_to_a_device_tells_what_it_is_about(string content, string about) =>
        Assert.Equal(about, DeviceTalk.Of(new() { Destination = 0x1105, Content = Convert.FromHexString(content) }));

    [Fact]
    public async Task Usb_local_address_can_be_changed_over_cemi()
    {
        var (bus, _) = House();
        var reports = new FakeReports(bus, isOld: false);
        await using var link = new UsbLink(reports) { Name = "USB" };
        await link.Begin(Cancel);
        Assert.Equal(0x11FA, link.Address);
        await link.SetLocalAddress(0x1205, Cancel);
        Assert.Equal(0x1205, link.Address);
        Assert.Contains("0103 F600000139100112", reports.Said);
        Assert.Contains("0103 F60000013A100105", reports.Said);
    }

    /// <summary>One that verifies tells after each writing what it has now. Also when nobody wants to check that, the next question waits for it, or the two would meet on the way.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public async Task Nobody_asks_on_before_a_device_has_told_what_it_has(bool isChecked)
    {
        var (bus, device) = House();
        device.Set(0, 14, 2, 1, 0);
        await using var link = new VirtualLink(bus) { AnswerTime = TimeSpan.FromMilliseconds(50) };
        var all = new List<Service>();
        link.Received += t => { if (t.Service is Service.MemoryWrite or Service.MemoryResponse or Service.MemoryRead) lock (all) all.Add(t.Service.Value); };
        await using var d = new BusDevice(link, 0x1105);
        await d.Verify(true, Cancel);
        await d.WriteMemory(0x4000, new byte[20], isChecked, null, Cancel);
        lock (all) Assert.Equal([Service.MemoryWrite, Service.MemoryResponse, Service.MemoryWrite, Service.MemoryResponse], all);
    }

    /// <summary>With the services for extended memory a device says that it has taken something. ETS believes it, and to read it all again takes as long as to write it.</summary>
    [Theory, InlineData(0, 0), InlineData(1, 0), InlineData(2, 2), InlineData(0xF1, 0)]
    public async Task What_a_device_has_confirmed_is_not_read_again(byte code, int readings)
    {
        var (bus, device) = House();
        device.TakenCode = code;
        await using var link = new VirtualLink(bus);
        await using var d = new BusDevice(link, 0x1105) { HasExtendedMemory = true };
        var writing = d.WriteMemory(0x4000, [.. Enumerable.Repeat((byte)9, 20)], true, null, Cancel);
        if (code >= 0x80) Assert.Equal("1.1.5 did not accept the data for memory at 004000 (error F1).", (await Assert.ThrowsAsync<RefusedException>(() => writing)).Message);
        else
        {
            await writing;
            Assert.Equal(Convert.ToHexString([.. Enumerable.Repeat((byte)9, 20)]), Convert.ToHexString(device.Memory.AsSpan(0x4000, 20)));
        }
        Assert.Equal(readings, bus.Said.Count(t => t.Service == Service.MemoryExtRead));
    }

    /// <summary>
    /// Some devices fill their memory themselves before they are loaded. Then only the rest of it is sent. No telegram begins
    /// or ends with what is there already, and none has more of it than another telegram would cost.
    /// </summary>
    [Theory]
    // 13 short pieces on their own, 100 bytes in 9 telegrams of 12, and the last two bytes.
    [InlineData(15, false, 13 + 9 + 2)]
    // Three short pieces fit into a telegram of 52 or 63 bytes.
    [InlineData(55, false, 5 + 2 + 2), InlineData(220, false, 5 + 2 + 2)]
    // Ten of them fit into 215 bytes. What comes after them is too far away.
    [InlineData(220, true, 2 + 1 + 2)]
    public async Task What_a_device_has_filled_itself_is_not_sent(int most, bool isExtended, int telegrams)
    {
        const byte Fill = 7;
        var (bus, device) = House();
        device.Set(0, 56, 4, 2, 0, (byte)most);
        var data = new byte[600];
        data.AsSpan().Fill(Fill);
        // Three bytes in each 22, as real programs have them. Then a long piece, and two bytes that are far from each other. Nothing is at both ends.
        for (var i = 22; i < 300; i++) if (i % 22 < 3) data[i] = 1;
        data.AsSpan(350, 100).Fill(2);
        (data[500], data[545]) = (3, 3);
        device.Memory.AsSpan(0x4000, data.Length).Fill(Fill);
        await using var link = new VirtualLink(bus, 254);
        await using var d = new BusDevice(link, 0x1105) { HasExtendedMemory = isExtended };
        var told = new List<int>();
        await d.WriteFilled(0x4000, data, Fill, true, new Telling<int>(told), Cancel);
        Assert.Equal(Convert.ToHexString(data), Convert.ToHexString(device.Memory.AsSpan(0x4000, data.Length)));
        var sent = bus.Said.Where(t => t.Service is Service.MemoryWrite or Service.MemoryExtWrite).Select(t => t.Data[(isExtended ? 4 : 2)..].ToArray()).ToList();
        Assert.Equal((telegrams, telegrams), (sent.Count, told.Count));
        Assert.True(told.Order().SequenceEqual(told) && told is [> 0, .., <= 100]);
        Assert.All(sent, s =>
        {
            Assert.True(s[0] != Fill && s[^1] != Fill && s.Length <= most - (isExtended ? 5 : 3));
            Assert.DoesNotContain(string.Concat(Enumerable.Repeat("07", 41)), Convert.ToHexString(s), StringComparison.Ordinal);
        });
        var before = bus.Said.Count;
        await d.WriteFilled(0x5000, [Fill, Fill], Fill, true, null, Cancel);
        Assert.Equal(before, bus.Said.Count);
    }

    /// <summary>A device that starts again hears nothing for a while. Whoever asks it something right after that waits, and others do not.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_device_gets_time_to_start_again(bool isReset)
    {
        var (bus, device) = House();
        await using var link = new VirtualLink(bus) { StartTime = TimeSpan.FromSeconds(2) };
        (device.StartTime, device.ResetTime) = (1500, 2);
        await using (var d = new BusDevice(link, 0x1105)) if (isReset) await d.Reset(1, 0, Cancel); else await d.Restart(Cancel);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await using var other = new BusDevice(link, 0x110A);
        Assert.Equal(0x0012, await other.Descriptor(Cancel));
        Assert.True(device.IsStarting && watch.ElapsedMilliseconds < 1000);
        await using var again = new BusDevice(link, 0x1105);
        Assert.Equal(0x07B0, await again.Descriptor(Cancel));
        // Once it has had its time, nobody waits any more.
        await again.Close();
        watch.Restart();
        Assert.Equal(0x07B0, await again.Descriptor(Cancel));
        Assert.True(watch.ElapsedMilliseconds < 1000);
    }

    // ------------------------------------------------------------ loading

    /// <summary>The older ones are told in their memory what to do, and not in properties.</summary>
    [Fact]
    public async Task Devices_are_loaded_through_their_memory()
    {
        var device = new VirtualDevice(0x1105) { Mask = 0x0701 };
        await using var link = new VirtualLink(new VirtualBus { Devices = { device } });
        await using var d = new BusDevice(link, 0x1105);
        var loader = new Loader(d, new(0x0701) { IsMemoryMapped = true });
        byte[] data = [.. Enumerable.Range(1, 40).Select(i => (byte)i)];
        var told = new List<LoadProgress>();
        await loader.Run(
        [
            new ConnectStep(), new MachineStep(3, LoadEvent.Unload, []), new MachineStep(3, LoadEvent.Load, []),
            new MachineStep(3, LoadEvent.Additional, [0, 0x40, 0, 0, 40, 0xFF, 3, 0x80]), new MemoryStep(null, 0x4000, data, true, "the program"),
            new MachineStep(3, LoadEvent.Completed, []) { Name = "the program" }, new RestartStep(),
            // That was for another kind of device.
            new MachineStep(4, LoadEvent.Load, []),
        ], new Telling<LoadProgress>(told), Cancel);
        Assert.Equal((1, 0), (device.Memory[0xB6EA + 2], device.Memory[0xB6EA + 3]));
        Assert.Equal(data, device.Memory.AsSpan(0x4000, 40));
        Assert.Equal((1, "Done"), (device.Restarts, told[^1].Text));
        Assert.Equal(told.Select(p => p.Percent).Order(), told.Select(p => p.Percent));

        device.Memory[0x4005] = 0xEE;
        var difference = Assert.Single(await loader.Compare([new("the program", null, 0, 0x4000, data), new("the rest", null, 0, 0x4100, new byte[4])], cancel: Cancel));
        Assert.Equal(("the program", 5), (difference.Part.Name, difference.Places.Single()));

        // A program for another kind of device does not get in.
        var other = new Loader(d, new(0x0705));
        Assert.Contains("does not match the device type in the project", (await Assert.ThrowsAsync<BusException>(() => other.Run([new ConnectStep(), new MachineStep(1, LoadEvent.Unload, [])], cancel: Cancel))).Message);
        Assert.False(other.HasBegun);
    }

    /// <summary>Some need long to complete what they got. The specification lets them have 30 seconds.</summary>
    [Fact]
    public async Task A_device_that_needs_time_gets_it()
    {
        var device = new VirtualDevice(0x1105).Empty(0, 0xFA, 1, 2, 3, 4);
        await using var link = new VirtualLink(new VirtualBus { Devices = { device } });
        await using var d = new BusDevice(link, 0x1105);
        var loader = new Loader(d, new(0x07B0));
        await loader.Run([new ConnectStep(), new MachineStep(1, LoadEvent.Unload, []), new MachineStep(1, LoadEvent.Load, [])], cancel: Cancel);
        device.Slowness = 3500;
        await loader.Run([new MachineStep(1, LoadEvent.Completed, [])], cancel: Cancel);
        Assert.Equal(1, device.Properties[(1, 5)].Data[0]);
    }

    /// <summary>Tells it at once, and not on another thread as Progress does.</summary>
    private sealed class Telling<T>(List<T> to) : IProgress<T> { public void Report(T p) => to.Add(p); }

    // ------------------------------------------------------------ with the virtual bus of tiny-knx-go

    /// <summary>
    /// Asks a virtual bus that runs beside, or an interface: SIXSEVEN_BUS is its address, SIXSEVEN_BUS_PASSWORD its password, SIXSEVEN_BUS_CODE
    /// the code of the interface, SIXSEVEN_BUS_TCP=1 asks over TCP, SIXSEVEN_BUS_LINE is the line to look through (1.1 when not given).
    /// </summary>
    [Fact]
    public async Task It_gets_on_with_a_virtual_bus_of_another_make()
    {
        var at = Environment.GetEnvironmentVariable("SIXSEVEN_BUS");
        Assert.SkipWhen(string.IsNullOrEmpty(at), "SIXSEVEN_BUS is not set.");
        var say = TestContext.Current.TestOutputHelper!;
        var (host, port) = (at!.Split(':')[0], int.Parse(at.Split(':')[1]));
        var about = await IpInterface.Describe(new(System.Net.IPAddress.Parse(host), port), Cancel);
        say.WriteLine($"{about}\n{string.Join(" ", about!.Families)} tunnels {string.Join(" ", about.Tunnels)}");
        await using var link = await TunnelLink.Open(new(host, port)
        {
            Password = Environment.GetEnvironmentVariable("SIXSEVEN_BUS_PASSWORD"), Code = Environment.GetEnvironmentVariable("SIXSEVEN_BUS_CODE"),
            IsTcp = Environment.GetEnvironmentVariable("SIXSEVEN_BUS_TCP") == "1",
        }, Cancel);
        say.WriteLine($"{link.Name} {KnxAddress.Individual(link.Address)}");
        var line = (Environment.GetEnvironmentVariable("SIXSEVEN_BUS_LINE") ?? "1.1").Split('.');
        var found = await link.Scan(BusNetwork.Line(int.Parse(line[0]), int.Parse(line[1])), cancel: Cancel);
        foreach (var f in found)
        {
            say.WriteLine($"{KnxAddress.Individual(f.Address)} {f.Mask:X4} {f.Error}");
            await using var d = new BusDevice(link, f.Address);
            var objects = await d.Objects(Cancel);
            say.WriteLine($"  objects {string.Join(" ", objects)}; serial number {Convert.ToHexString(await d.Property(0, 11, cancel: Cancel))}");
            for (byte i = 0; await d.Describe(0, 0, i, Cancel) is { } p; i++) say.WriteLine($"  {p}");
        }
        Assert.NotEmpty(found);
    }

    /// <summary>
    /// Asks the devices of a line through the routers of the network. SIXSEVEN_ROUTING is the line and the address to send with,
    /// like 1.4 1.4.240; SIXSEVEN_ROUTING_LOCAL the address of this computer in the network, where it has several.
    /// </summary>
    [Fact]
    public async Task It_gets_on_with_the_routers_of_a_network()
    {
        var what = Environment.GetEnvironmentVariable("SIXSEVEN_ROUTING")?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.SkipWhen(what is not { Length: 2 }, "SIXSEVEN_ROUTING is not set.");
        var say = TestContext.Current.TestOutputHelper!;
        Assert.True(KnxAddress.TryIndividual(what[1], out var own));
        var line = what[0].Split('.').Select(byte.Parse).ToArray();
        var local = Environment.GetEnvironmentVariable("SIXSEVEN_ROUTING_LOCAL") is { Length: > 0 } l ? System.Net.IPAddress.Parse(l) : null;
        await using var link = RoutingLink.Open(own, local: local);
        var heard = new List<Telegram>();
        link.Received += t => { lock (heard) heard.Add(t); };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var found = await link.Scan(BusNetwork.Line(line[0], line[1]), cancel: Cancel);
        say.WriteLine($"{link.Name}: {found.Count} devices in {watch.Elapsed.TotalSeconds:0.0} s");
        foreach (var f in found)
        {
            await using var d = new BusDevice(link, f.Address);
            say.WriteLine($"{KnxAddress.Individual(f.Address)} {f.Mask:X4} {f.Error} serial number {Convert.ToHexString(await d.Property(0, 11, cancel: Cancel))}");
        }
        lock (heard)
        {
            say.WriteLine($"{heard.Count} telegrams heard, {heard.Count(t => !t.IsOwn)} of others");
            foreach (var t in heard.Where(t => !t.IsOwn).Take(20)) say.WriteLine($"  {t}");
        }
        Assert.NotEmpty(found);
    }

    /// <summary>A session decides by that what an agent may send, so every telegram that is not known to be harmless has to count as a change.</summary>
    [Fact]
    public void It_is_known_what_a_telegram_does()
    {
        for (var code = 0; code < 0x400; code++)
            foreach (var isGroup in new[] { false, true })
                foreach (var kind in new[] { 0, 0x40 })
                {
                    var t = new Telegram { Destination = 0x1105, IsGroup = isGroup, Content = [(byte)(kind | code >> 8), (byte)code, 0, 0] };
                    var wanted = Reading.IsOnly(t) ? TelegramEffect.Reads
                        : t.Service == Service.Secure ? TelegramEffect.Hidden
                        : isGroup && t.Service is Service.GroupValueWrite or Service.GroupValueResponse && isGroup ? TelegramEffect.Writes : TelegramEffect.Changes;
                    Assert.True(wanted == t.Effect, $"{t.Service} {code:X3}, group {isGroup}: {t.Effect}");
                }
        foreach (var kind in new[] { TransportKind.Connect, TransportKind.Disconnect, TransportKind.Ack, TransportKind.Nak }) Assert.Equal(TelegramEffect.Reads, Telegram.Control(0x1105, kind).Effect);
    }
}
