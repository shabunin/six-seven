using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using SixSeven.Bus;
using static SixSeven.Virtual.Tests.Bench;

namespace SixSeven.Virtual.Tests;

/// <summary>The way to a virtual line over the network, as those see it who come that way.</summary>
public sealed class IpInterfaceTests : IDisposable
{
    private readonly Bench _bench = new();
    private readonly IpInterface _door;
    private readonly List<Guest> _guests = [];

    public IpInterfaceTests() => _door = new(_bench.Line, [0x11FF, 0x11FD], port: 0) { Name = "Test line" };

    public void Dispose()
    {
        _door.Dispose();
        _bench.Clock.Go();
        foreach (var g in _guests) g.Dispose();
    }

    private static string Hex(byte[] data) => BitConverter.ToString(data).Replace('-', ' ');

    private Guest Come()
    {
        var g = new Guest(_bench.Clock, _door.Port);
        _guests.Add(g);
        return g;
    }

    /// <summary>A program that speaks KNXnet/IP.</summary>
    private sealed class Guest : IDisposable
    {
        private readonly HandClock _clock;
        private readonly UdpClient _udp;
        private readonly IPAddress _at;
        private readonly int _port;
        private byte _number;

        /// <param name="at">The address of this computer where it wants its answers.</param>
        public Guest(HandClock clock, int port, IPAddress? at = null)
        {
            (_clock, _port, _at) = (clock, port, at ?? IPAddress.Loopback);
            _udp = new(new IPEndPoint(at == null ? IPAddress.Loopback : IPAddress.Any, 0));
        }

        public void Dispose() => _udp.Dispose();

        public byte Channel { get; private set; }
        public ushort Address { get; private set; }
        /// <summary>Where it wants its answers.</summary>
        private byte[] Here => [8, 1, .. _at.GetAddressBytes(), .. Two(((IPEndPoint)_udp.Client.LocalEndPoint!).Port)];

        public void Send(int what, params byte[] body)
        {
            byte[] p = [6, 0x10, .. Two(what), .. Two(6 + body.Length), .. body];
            _udp.Send(p, p.Length, new IPEndPoint(IPAddress.Loopback, _port));
        }

        /// <summary>The next packet, as text: what it is, and what it has.</summary>
        /// <param name="isBusy">The clock has no time now.</param>
        public string Next(bool isBusy = false)
        {
            for (var i = 0; i < 1000; i++)
            {
                if (!isBusy) _clock.Go();
                if (_udp.Available > 0)
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    var p = _udp.Receive(ref from);
                    return $"{p[2] << 8 | p[3]:X3} {BitConverter.ToString(p, 6).Replace('-', ' ')}";
                }
                Thread.Sleep(5);
            }
            return "nothing";
        }

        public string Ask(int what, params byte[] body) { Send(what, body); return Next(); }
        public string Search() => Ask(0x201, Here);
        public string Describe(bool isBusy = false) { Send(0x203, Here); return Next(isBusy); }

        /// <param name="kind">4 is a tunnel, and 3 only asks the interface about itself.</param>
        /// <param name="layer">2 is the usual one, and 0x80 is a bus monitor.</param>
        public string Connect(byte kind = 4, byte layer = 2)
        {
            var said = Ask(0x205, [.. Here, .. Here, .. kind == 4 ? new byte[] { 4, kind, layer, 0 } : [2, kind]]);
            var b = said.Split(' ').Skip(1).Select(x => Convert.ToByte(x, 16)).ToArray();
            if (b[1] == 0) (Channel, Address, _number) = (b[0], kind == 4 ? (ushort)(b[^2] << 8 | b[^1]) : (ushort)0, 0);
            return said;
        }

        public string IsConnected() => Ask(0x207, [Channel, 0, .. Here]);
        public string Leave() => Ask(0x209, [Channel, 0, .. Here]);

        /// <summary>Says a telegram on the line, and takes the acknowledgement and the confirmation.</summary>
        /// <returns>Whether somebody has heard it.</returns>
        public bool Say(Frame f)
        {
            Send(0x420, [4, Channel, _number, 0, .. f.ToCemi(Frame.Request)]);
            Assert.Equal($"421 04 {Channel:X2} {_number++:X2} 00", Next());
            var told = Hear()!;
            Assert.Equal(Address, told.From);
            return !_isFailed;
        }

        private bool _isFailed;

        /// <summary>The next packet with something from the line, which is acknowledged.</summary>
        private byte[] Take()
        {
            var b = Next().Split(' ').Skip(1).Select(x => Convert.ToByte(x, 16)).ToArray();
            Send(0x421, 4, Channel, b[2], 0);
            return b;
        }

        /// <summary>The next telegram.</summary>
        public Frame? Hear()
        {
            var b = Take();
            _isFailed = (b[6] & 1) != 0;
            return Frame.FromCemi(b, 4);
        }

        /// <summary>What a bus monitor is told next: when, which one it is, and the bytes on the line.</summary>
        public string Watch()
        {
            var b = Take();
            // The additional information is the status with the number, and the time.
            Assert.Equal("2B 07 03 01 04 02", Hex([b[4], b[5], b[6], b[7], b[9], b[10]]));
            return $"{(b[11] << 8 | b[12]) / 1000.0:0.0} {b[8]}: {Hex(b[13..])}";
        }

        public string AskItself(byte property) => Ask(0x310, 4, Channel, _number++, 0, 0xFC, 0, 0, 1, property, 0x10, 1);
        public void Acknowledge(int what, byte number) => Send(what, 4, Channel, number, 0);
    }

    [Fact]
    public void Who_searches_learns_where_it_is_and_what_it_can()
    {
        var g = Come();
        var here = BitConverter.ToString([8, 1, 127, 0, 0, 1, .. Two(_door.Port)]).Replace('-', ' ');
        var name = BitConverter.ToString(Encoding.Latin1.GetBytes("Test line".PadRight(30, '\0'))).Replace('-', ' ');
        var found = g.Search();
        Assert.StartsWith($"202 {here} 36 01 02 00 11 FF", found);
        Assert.Contains(name, found);
        Assert.Equal("204" + found[(3 + here.Length + 1)..], g.Describe());
        // It is at a port where nobody searches.
        Assert.False(_door.IsFound);
    }

    [Fact]
    public void Each_guest_has_an_address_of_its_own_and_hears_the_other()
    {
        _bench.Load([new(1, "W", Switch, G1)]);
        var (a, b) = (Come(), Come());
        var clients = new List<int>();
        _door.Changed += () => clients.Add(_door.Clients);
        a.Connect();
        b.Connect();
        Assert.Equal((0x11FF, 0x11FD, 2), (a.Address, b.Address, _door.Clients));
        // Whoever pretends to have another address is heard with the own one.
        Assert.True(a.Say(new(0x1234, G1, true, Frame.Pack(Service.GroupWrite, 1), Priority.Low)));
        Assert.Equal("1.1.255 → 1/1/1 GroupWrite 01", b.Hear()!.ToString());
        // No device has this one. The other guest hears it too, but only devices acknowledge such telegrams.
        Assert.False(a.Say(new(0, G2, true, Frame.Pack(Service.GroupWrite, 1), Priority.Low)));
        Assert.Equal("1.1.255 → 1/1/2 GroupWrite 01", b.Hear()!.ToString());
        Assert.Equal(["0.00 1/1/1 01", "0.00 1/1/2 01"], _bench.Said);
        // What is for one of them only the other one does not get.
        Assert.True(b.Say(new(0, 0x11FF, false, Frame.Pack(Service.DescriptorRead, 0))));
        Assert.Equal("1.1.253 → 1.1.255 DescriptorRead 00", a.Hear()!.ToString());
        Assert.False(b.Say(new(0, 0x1177, false, Frame.Control(Transport.Connect))));
        Assert.Equal($"208 {a.Channel:X2} 00", a.IsConnected());
        Assert.Equal($"20A {a.Channel:X2} 00", a.Leave());
        Assert.Equal($"208 {a.Channel:X2} 21", a.IsConnected());
        Assert.Equal([1, 2, 1], clients);
    }

    [Fact]
    public void A_bus_monitor_sees_every_frame_and_what_was_answered_to_it()
    {
        _bench.Load([new(1, "W", Switch, G1)]);
        _bench.Clock.Go(1);
        var (a, m) = (Come(), Come());
        a.Connect();
        m.Connect(layer: 0x80);
        Assert.Equal(2, _door.Clients);
        Assert.True(a.Say(new(0, G1, true, Frame.Pack(Service.GroupWrite, 1), Priority.Low)));
        Assert.Equal(["1.0 0: BC 11 FF 09 01 E1 00 81 C5", "1.0 1: CC"], [m.Watch(), m.Watch()]);
        // What nobody acknowledges is said three times more, and a bit tells that. Whoever has asked for it hears only that it has failed.
        _bench.Clock.Go(2);
        Assert.False(a.Say(new(0, 0x1177, false, Frame.Control(Transport.Connect))));
        Assert.Equal(["3.0 2: B0 11 FF 11 77 60 80 27", .. Enumerable.Range(3, 3).Select(n => $"3.0 {n}: 90 11 FF 11 77 60 80 07")], [m.Watch(), m.Watch(), m.Watch(), m.Watch()]);
        // The telegrams between two others are there too, and long ones have another form.
        var question = Frame.Pack(Service.PropertyWrite, 0, [0, 54, 0x10, 1, .. new byte[14]]);
        _bench.Say(question);
        Assert.Equal($"3.0 6: 30 60 11 FE 11 02 13 {Hex(question)} B3", m.Watch());
        Assert.Equal("3.0 7: CC", m.Watch());
        Assert.StartsWith("3.0 0: B0 11 02 11 FE 66 03 D6 00 36 10 01 00 27", m.Watch());
        Assert.Equal("3.0 1: CC", m.Watch());
        // It cannot say anything.
        m.Send(0x420, [4, m.Channel, 0, 0, .. new Frame(0, G1, true, Frame.Pack(Service.GroupWrite, 0)).ToCemi(Frame.Request)]);
        Assert.Equal($"421 04 {m.Channel:X2} 00 00", m.Next());
        Assert.Single(_bench.Said);
        Assert.Equal($"20A {m.Channel:X2} 00", m.Leave());
        Assert.Equal(1, _door.Clients);
    }

    /// <summary>An interface is a device on the line too. What is for all is for it as well, and what is for a group is not.</summary>
    [Fact]
    public void The_interface_acknowledges_what_is_for_all()
    {
        var line = new VirtualLine(_bench.Clock);
        using var door = new IpInterface(line, [0x11FF], port: 0);
        using var a = new Guest(_bench.Clock, door.Port);
        var told = new List<bool>();
        line.Said += (_, isHeard) => told.Add(isHeard);
        a.Connect();
        line.Say(new(0x1101, 0, true, Frame.Pack(Service.AddressResponse, 0)), _bench);
        line.Say(new(0x1101, G1, true, Frame.Pack(Service.GroupWrite, 0)), _bench);
        Assert.Equal([true, false], told);
    }

    [Fact]
    public void Who_cannot_come_is_told_why()
    {
        Assert.StartsWith("206 01 00", Come().Connect());
        // The raw layer.
        Assert.Equal("206 00 29", Come().Connect(layer: 4));
        Assert.Equal("206 00 22", Come().Connect(kind: 7));
        Assert.StartsWith("206 02 00", Come().Connect());
        Assert.Equal("206 00 24", Come().Connect());
        // Who only asks the interface about itself needs no address, nor does a bus monitor.
        Assert.StartsWith("206 03 00", Come().Connect(kind: 3));
        Assert.StartsWith("206 04 00", Come().Connect(layer: 0x80));
    }

    /// <summary>All 256 addresses of the line may be in use.</summary>
    [Fact]
    public void Without_a_free_address_nobody_can_come()
    {
        using (var door = new IpInterface(_bench.Line, [], port: 0))
        {
            using var g = new Guest(_bench.Clock, door.Port);
            Assert.StartsWith("204 ", g.Describe());
            Assert.StartsWith("204 ", g.Describe(isBusy: true));
            Assert.Equal("206 00 24", g.Ask(0x205, 8, 1, 0, 0, 0, 0, 0, 0, 8, 1, 0, 0, 0, 0, 0, 0, 4, 4, 2, 0));
        }
        _bench.Clock.Go();
    }

    [Fact]
    public void It_tells_how_long_telegrams_may_be()
    {
        var g = Come();
        g.Connect(kind: 3);
        Assert.Equal("311 04 01 00 00", g.AskItself(56));
        Assert.Equal("310 04 01 00 00 FB 00 00 01 38 10 01 00 FE", g.Next());
        g.Acknowledge(0x311, 0);
        g.AskItself(99);
        Assert.Equal("310 04 01 01 00 FB 00 00 01 63 00 01 07", g.Next());
    }

    [Fact]
    public void What_was_not_acknowledged_comes_once_more_and_then_the_guest_is_put_out()
    {
        var g = Come();
        g.Connect();
        _bench.Write(G1, 1);
        var said = g.Next();
        Assert.StartsWith("420 04 01 00 00 29", said);
        _bench.Clock.Go(1);
        Assert.Equal(said, g.Next());
        // What comes meanwhile has to wait.
        _bench.Write(G1, 0);
        Assert.Equal(1, _door.Clients);
        _bench.Clock.Go(1);
        Assert.StartsWith("209 01 00", g.Next());
        Assert.Equal(0, _door.Clients);
    }

    [Fact]
    public void What_comes_twice_is_said_once()
    {
        var g = Come();
        g.Connect();
        byte[] packet = [4, g.Channel, 0, 0, .. new Frame(0, G1, true, Frame.Pack(Service.GroupWrite, 1)).ToCemi(Frame.Request)];
        Assert.StartsWith("421 04 01 00 00", g.Ask(0x420, packet));
        Assert.StartsWith("420 04 01 00 00 2E", g.Next());
        g.Acknowledge(0x421, 0);
        // Its acknowledgement was lost.
        Assert.StartsWith("421 04 01 00 00", g.Ask(0x420, packet));
        Assert.Equal(["0.00 1/1/1 01"], _bench.Said);
    }

    [Fact]
    public void A_guest_that_says_nothing_for_two_minutes_is_forgotten()
    {
        var (a, b) = (Come(), Come());
        a.Connect();
        b.Connect();
        _bench.Clock.Go(100);
        Assert.Equal($"208 {b.Channel:X2} 00", b.IsConnected());
        _bench.Clock.Go(100);
        Assert.StartsWith($"209 {a.Channel:X2} 00", a.Next());
        Assert.Equal(1, _door.Clients);
        // At the end it says goodbye to the others.
        _door.Dispose();
        Assert.StartsWith($"209 {b.Channel:X2} 00", b.Next());
    }

    [Fact]
    public void A_guest_is_forgotten_also_when_there_is_no_way_to_it_any_more()
    {
        // It wants to be told at an address that no network has. So it is when a network is gone after somebody has come from there.
        Come().Send(0x205, 8, 1, 0, 0, 0, 1, 0x0E, 0x57, 8, 1, 127, 0, 0, 1, 0x0E, 0x58, 4, 4, 2, 0);
        for (var i = 0; i < 1000 && _door.Clients == 0; i++) { _bench.Clock.Go(); Thread.Sleep(5); }
        Assert.Equal(1, _door.Clients);
        _bench.Clock.Go(120);
        Assert.Equal(0, _door.Clients);
    }

    /// <summary>A program that speaks with the routers of the network listens at this port too.</summary>
    [Fact]
    public async Task Routing_is_possible_while_it_is_open()
    {
        using (var door = new IpInterface(_bench.Line, [0x11F0]))
        {
            Assert.SkipUnless(door.IsFound, "Another program uses the port 3671.");
            await using var link = RoutingLink.Open(0x11FE, local: IPAddress.Loopback);
        }
        _bench.Clock.Go();
        await using var routing = RoutingLink.Open(0x11FE, local: IPAddress.Loopback);
        using (var later = new IpInterface(_bench.Line, [0x11F0])) Assert.True(later.IsFound);
        _bench.Clock.Go();
    }

    [Fact]
    public async Task Programs_find_it_when_they_search()
    {
        Assert.SkipUnless(NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up && n.SupportsMulticast), "This computer is in no network.");
        using var door = new IpInterface(_bench.Line, [0x11F0]) { Name = "Found" };
        Assert.SkipUnless(door.IsFound, "Another program uses the port 3671.");
        IReadOnlyList<SixSeven.Bus.IpInterface> found = [];
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var search = SixSeven.Bus.IpInterface.Search(TimeSpan.FromSeconds(5), all => { found = [.. all.Where(i => i.Name == "Found")]; if (found.Count > 0) enough.Cancel(); }, enough.Token);
        for (; !search.IsCompleted; await Task.Delay(5, TestContext.Current.CancellationToken)) _bench.Clock.Go();
        Assert.Equal($"{IPAddress.Loopback}:{IpInterface.UsualPort}", $"{Assert.Single(found).Endpoint}");
    }

    /// <summary>Another one that starts asks for that, to see whether somebody has the port. It does not wait for long.</summary>
    [Fact]
    public void It_tells_what_it_is_also_while_the_clock_is_busy() => Assert.StartsWith("204 ", Come().Describe(isBusy: true));

    /// <summary>Somebody who only listens at the port says nothing, so both would find it free. Then the clients of one would come to the other.</summary>
    [Fact]
    public async Task Of_two_that_start_together_one_gets_the_usual_port()
    {
        await using (RoutingLink.Open(0x11FE, local: IPAddress.Loopback))
        {
            var two = await Task.WhenAll(Task.Run(() => new IpInterface(_bench.Line, [0x11F0])), Task.Run(() => new IpInterface(_bench.Line, [0x11F1])));
            try
            {
                Assert.SkipUnless(two.Any(d => d.IsFound), "Another program uses the port 3671.");
                Assert.Single(two, d => d.IsFound);
                Assert.Single(two, d => d.Port == IpInterface.UsualPort);
            }
            finally { foreach (var d in two) d.Dispose(); }
            _bench.Clock.Go();
        }
        // The next one gets it again.
        using (var next = new IpInterface(_bench.Line, [0x11F0])) Assert.True(next.IsFound);
        _bench.Clock.Go();
    }

    [Fact]
    public void Only_another_one_with_the_file_keeps_it_from_the_usual_port()
    {
        var folder = Directory.CreateTempSubdirectory("interface-").FullName;
        Assert.True(IpInterface.IsFirst(folder, out var file));
        using (file) Assert.False(IpInterface.IsFirst(folder, out _));
        Assert.True(IpInterface.IsFirst(folder, out file));
        file!.Dispose();
        Directory.Delete(folder, true);
        // The folder for temporary files has gone, so there can be no such file.
        Assert.True(IpInterface.IsFirst(folder, out file));
        Assert.Null(file);
    }

    /// <summary>Another simulator is there already. Whoever wants that one must not come here.</summary>
    [Fact]
    public void Another_interface_keeps_its_port()
    {
        using var other = new UdpClient(AddressFamily.InterNetwork);
        other.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        try { other.Client.Bind(new IPEndPoint(IPAddress.Any, IpInterface.UsualPort)); } catch (SocketException) { Assert.Skip("Another program uses the port 3671."); }
        using var over = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        _ = Task.Run(async () => { var asked = await other.ReceiveAsync(over.Token); await other.SendAsync(new byte[] { 6, 0x10, 2, 4, 0, 6 }, asked.RemoteEndPoint, over.Token); }, over.Token);
        using (var door = new IpInterface(_bench.Line, [0x11F0])) Assert.Equal((false, true), (door.IsFound, door.Port != IpInterface.UsualPort));
        _bench.Clock.Go();
        over.Cancel();
    }

    /// <summary>ETS gives the address that the computer has in the network, also when the interface is at 127.0.0.1.</summary>
    [Fact]
    public void A_program_can_have_its_answers_at_another_address_of_this_computer()
    {
        var own = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        Assert.SkipWhen(own == null, "This computer is in no network.");
        using (var door = new IpInterface(_bench.Line, [0x11F0]))
        {
            Assert.SkipUnless(door.IsFound, "Another program uses the port 3671.");
            using var g = new Guest(_bench.Clock, door.Port, own);
            Assert.StartsWith("204 ", g.Describe());
            g.Connect();
            Assert.Equal(0x11F0, g.Address);
        }
        _bench.Clock.Go();
    }

    [Fact]
    public void Broken_packets_do_no_harm()
    {
        var g = Come();
        g.Connect();
        g.Send(0x420, 4, 1, 0, 0);
        g.Send(0x420, 4, 1, 0, 0, 0x11);
        g.Send(0x205, 1, 2, 3);
        g.Send(0x420);
        g.Send(0x421, 4);
        // The packet with one byte of a telegram counts as one, and is acknowledged.
        Assert.Equal("421 04 01 00 00", g.Next());
        Assert.StartsWith("204 ", g.Describe());
    }
}
