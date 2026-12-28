using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace SixSeven.Bus.Tests;

public class SecureTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static byte[] Key(byte seed) => [.. Enumerable.Range(0, 16).Select(i => (byte)(seed + i))];

    // ------------------------------------------------------------ .knxkeys keyring

    [Fact]
    public void A_keyring_is_written_and_read_back_with_all_secrets()
    {
        var backboneKey = Key(0x10);
        var groupKey1 = Key(0x20);
        var groupKey2 = Key(0x30);
        var toolKey = Key(0x40);
        var fdsk = Key(0x50);

        var original = new Keyring
        {
            Project = "Smart House",
            Created = "2026-12-18T10:30:00",
            CreatedBy = "SixSeven",
            Backbone = new(IPAddress.Parse("224.0.23.12"), backboneKey, 1500),
            Interfaces =
            [
                new("Tunneling", 0x1100, 0x11FA, 2, "tunnel-secret!", "auth-code-123",
                    new Dictionary<ushort, IReadOnlyList<ushort>> { [0x0801] = [0x1105, 0x1106] }),
            ],
            GroupAddresses = new Dictionary<ushort, byte[]>
            {
                [0x0801] = groupKey1,
                [0x0802] = groupKey2,
            },
            Devices =
            [
                new(0x1105, toolKey, fdsk, "mgmt-pass", "dev-auth", 42),
            ],
        };

        using var ms = new MemoryStream();
        original.Save(ms, "super-secret-password");
        var xml = Encoding.UTF8.GetString(ms.ToArray());
        // Secrets must never appear in plaintext inside .knxkeys.
        Assert.DoesNotContain("tunnel-secret!", xml);
        Assert.DoesNotContain("auth-code-123", xml);
        Assert.DoesNotContain("mgmt-pass", xml);
        Assert.DoesNotContain(Convert.ToBase64String(backboneKey), xml);

        ms.Position = 0;
        var loaded = Keyring.Load(ms, "super-secret-password");
        Assert.Equal(("Smart House", "2026-12-18T10:30:00"), (loaded.Project, loaded.Created));
        Assert.NotNull(loaded.Backbone);
        Assert.Equal((IPAddress.Parse("224.0.23.12"), 1500), (loaded.Backbone!.Multicast, loaded.Backbone.Latency));
        Assert.Equal(backboneKey, loaded.Backbone.Key);
        var iface = Assert.Single(loaded.Interfaces);
        Assert.Equal(("Tunneling", (ushort)0x1100, (ushort)0x11FA, (byte)2, "tunnel-secret!", "auth-code-123"),
            (iface.Type, iface.Host, iface.Address, iface.User, iface.Password, iface.Authentication));
        Assert.Equal([(ushort)0x1105, 0x1106], iface.Groups[0x0801]);
        Assert.Equal(groupKey1, loaded.GroupAddresses[0x0801]);
        Assert.Equal(groupKey2, loaded.GroupAddresses[0x0802]);
        var dev = Assert.Single(loaded.Devices);
        Assert.Equal(((ushort)0x1105, "mgmt-pass", "dev-auth", 42UL), (dev.Address, dev.ManagementPassword, dev.Authentication, dev.SequenceNumber));
        Assert.Equal(toolKey, dev.ToolKey);
        Assert.Equal(fdsk, dev.Fdsk);

        // Wrong password is rejected.
        ms.Position = 0;
        Assert.Throws<KeyringException>(() => Keyring.Load(ms, "wrong-password"));

        // Tampering with XML invalidates the signature.
        var tampered = xml.Replace("Smart House", "Other House");
        Assert.Throws<KeyringException>(() => Keyring.Load(new MemoryStream(Encoding.UTF8.GetBytes(tampered)), "super-secret-password"));
    }

    // ------------------------------------------------------------ KNX IP Secure Routing

    [Fact]
    public void Secure_routing_packets_and_timer_notify_verify_and_reject_tampering()
    {
        var key = Key(0xA0);
        var nonce = new IpSecure.Nonce(123_456_789UL, [1, 2, 3, 4, 5, 6], 0x1234);
        var inner = Packet.Make(IpService.RoutingIndication, Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [1], true).AsSent(0x1105, false).ToFrame(Telegram.Indication));

        var wrapped = IpSecure.WrapRouting(key, nonce, inner);
        var packet = Packet.Read(wrapped);
        Assert.NotNull(packet);
        Assert.Equal(IpService.SecureWrapper, packet!.Value.Service);

        var opened = IpSecure.UnwrapRouting(key, packet.Value.Body);
        Assert.NotNull(opened);
        Assert.Equal(inner, opened!.Value.Packet);
        Assert.Equal((123_456_789UL, (ushort)0x1234), (opened.Value.Nonce.Number, opened.Value.Nonce.Tag));

        // Wrong key or flipped byte fails MAC check.
        Assert.Null(IpSecure.UnwrapRouting(Key(0xB0), packet.Value.Body));
        var bad = (byte[])packet.Value.Body.Clone();
        bad[^1] ^= 1;
        Assert.Null(IpSecure.UnwrapRouting(key, bad));

        // TIMER_NOTIFY (0x0955) round-trip.
        var tn = IpSecure.MakeTimerNotify(key, nonce);
        var tnPacket = Packet.Read(tn);
        Assert.NotNull(tnPacket);
        Assert.Equal(IpService.TimerNotify, tnPacket!.Value.Service);
        var verified = IpSecure.VerifyTimerNotify(key, tnPacket.Value.Body);
        Assert.NotNull(verified);
        Assert.Equal(nonce.Number, verified!.Value.Number);
        Assert.Null(IpSecure.VerifyTimerNotify(Key(0xB0), tnPacket.Value.Body));
    }

    [Fact]
    public async Task Two_secure_routing_links_exchange_encrypted_telegrams()
    {
        var key = Key(0x70);
        var port = 43671 + RandomNumberGenerator.GetInt32(0, 1000);
        var local = IPAddress.Loopback;
        await using var a = RoutingLink.Open(0x11FA, Packet.Group, local, "Router A", port, backboneKey: key, latencyToleranceMs: 500);
        await using var b = RoutingLink.Open(0x11FB, Packet.Group, local, "Router B", port, backboneKey: key, latencyToleranceMs: 500);
        await using var wrong = RoutingLink.Open(0x11FC, Packet.Group, local, "Wrong", port, backboneKey: Key(0x99), latencyToleranceMs: 500);
        Assert.True(a.IsSecure);

        var gotB = new TaskCompletionSource<Telegram>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotWrong = false;
        b.Received += t => { if (!t.IsOwn && t.Destination == 0x0805) gotB.TrySetResult(t); };
        wrong.Received += t => { if (!t.IsOwn && t.Destination == 0x0805) gotWrong = true; };

        // Whoever does not know the time of the group yet believes no telegram.
        foreach (var link in new[] { a, b, wrong }) await link.BeReady(Cancel);
        await a.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0805, [0x42]), Cancel);
        var heard = await gotB.Task.WaitAsync(TimeSpan.FromSeconds(30), Cancel);
        Assert.Equal((ushort)0x11FA, heard.Source);
        Assert.Equal([0x42], heard.Value);
        await Task.Delay(100, Cancel);
        Assert.False(gotWrong);
    }

    /// <summary>A device that has been in the group for years, so its time is far ahead. It tells the time to whoever asks, and notes what it gets.</summary>
    private sealed class OldDevice : IAsyncDisposable
    {
        private readonly byte[] _key;
        private readonly IPEndPoint _group;
        private readonly Socket _in = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp), _out = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        private readonly CancellationTokenSource _over = new();
        private readonly long _since = Environment.TickCount64;
        private readonly Task _listening;

        public OldDevice(byte[] key, int port)
        {
            (_key, _group) = (key, new(Packet.Group, port));
            _in.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _in.Bind(new IPEndPoint(IPAddress.Any, port));
            _in.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Packet.Group, IPAddress.Loopback));
            _out.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            _out.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, true);
            _out.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.Loopback.GetAddressBytes());
            _listening = Task.Run(Listen);
        }

        public ulong Time => 5_000_000_000UL + (ulong)(Environment.TickCount64 - _since);
        /// <summary>What it does when somebody tells their time, before it tells its own.</summary>
        public Func<Task>? BeforeAnswer { get; set; }
        public bool IsAnswering { get; set; } = true;
        /// <summary>The time that each telegram told, and the time when it came.</summary>
        public ConcurrentQueue<(ulong Told, ulong Came)> Telegrams { get; } = new();
        public ConcurrentQueue<IpSecure.Nonce> Notes { get; } = new();

        /// <summary>A telegram as it was sent at a time.</summary>
        public Task Say(ulong time, byte value) => Send(IpSecure.WrapRouting(_key, new(time, [9, 9, 9, 9, 9, 9], value), Packet.Make(IpService.RoutingIndication, Telegram.ToGroup(Service.GroupValueWrite, 0x0805, [value]).AsSent(0x1101, false).ToFrame(Telegram.Indication))));
        public Task Tell(IpSecure.Nonce n) => Send(IpSecure.MakeTimerNotify(_key, n));
        private async Task Send(byte[] packet) => await _out.SendToAsync(packet, _group, _over.Token);

        private async Task Listen()
        {
            var buffer = new byte[2048];
            try
            {
                while (true)
                {
                    var r = await _in.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), _over.Token);
                    if (((IPEndPoint)r.RemoteEndPoint).Port == ((IPEndPoint)_out.LocalEndPoint!).Port || Packet.Read(buffer.AsSpan(0, r.ReceivedBytes)) is not { } p) continue;
                    if (p.Service == IpService.SecureWrapper && IpSecure.UnwrapRouting(_key, p.Body) is var (_, sent)) Telegrams.Enqueue((sent.Number, Time));
                    if (p.Service != IpService.TimerNotify || IpSecure.VerifyTimerNotify(_key, p.Body) is not { } n) continue;
                    Notes.Enqueue(n);
                    if (BeforeAnswer is { } first) await first();
                    if (IsAnswering && n.Number + 500 < Time) await Tell(n with { Number = Time });
                }
            }
            catch (OperationCanceledException) { }
        }

        public async ValueTask DisposeAsync()
        {
            await _over.CancelAsync();
            await _listening;
            _in.Dispose();
            _out.Dispose();
        }
    }

    private static int FreePort => 43671 + RandomNumberGenerator.GetInt32(1000, 9000);

    /// <summary>Devices throw away what is older than two seconds or so. A link that has just come does not know their time.</summary>
    [Fact]
    public async Task A_secure_link_learns_the_time_of_the_group_before_it_sends()
    {
        var (key, port) = (Key(0x71), FreePort);
        await using var device = new OldDevice(key, port);
        await using var link = RoutingLink.Open(0x11FA, Packet.Group, IPAddress.Loopback, port: port, backboneKey: key, latencyToleranceMs: 500);
        await link.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0805, [1]), Cancel);
        for (var i = 0; device.Telegrams.IsEmpty && i < 200; i++) await Task.Delay(10, Cancel);
        var (told, came) = Assert.Single(device.Telegrams);
        Assert.InRange(told, came - 400, came + 400);
    }

    /// <summary>Who has recorded a telegram has no key, and still can say it again. Nobody may take it for a new one.</summary>
    [Fact]
    public async Task A_secure_link_that_has_just_come_does_not_hear_what_was_recorded()
    {
        var (key, port) = (Key(0x72), FreePort);
        await using var device = new OldDevice(key, port);
        var recorded = device.Time - 3_600_000;
        device.BeforeAnswer = () => device.Say(recorded, 1);
        await using var link = RoutingLink.Open(0x11FA, Packet.Group, IPAddress.Loopback, port: port, backboneKey: key, latencyToleranceMs: 500);
        var heard = new ConcurrentQueue<byte>();
        link.Received += t => { if (!t.IsOwn && t.Destination == 0x0805) heard.Enqueue(t.Value![0]); };
        // What is said now is heard as soon as the link knows the time. That is when it can send.
        await link.Send(Telegram.ToGroup(Service.GroupValueRead, 0x0806, []), Cancel);
        await device.Say(recorded + 1, 2);
        await device.Say(device.Time, 3);
        for (var i = 0; !heard.Contains((byte)3) && i < 200; i++) await Task.Delay(10, Cancel);
        Assert.Equal<byte>([3], heard);
    }

    /// <summary>They go out 20 ms apart, so the last one waits for some time. It must not tell the time when it was put into the queue.</summary>
    [Fact]
    public async Task Secure_telegrams_that_wait_for_each_other_do_not_get_old()
    {
        var (key, port, count) = (Key(0x73), FreePort, 60);
        await using var device = new OldDevice(key, port);
        await using var link = RoutingLink.Open(0x11FA, Packet.Group, IPAddress.Loopback, port: port, backboneKey: key, latencyToleranceMs: 500);
        await link.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0805, [1]), Cancel);
        await Task.WhenAll(Enumerable.Range(0, count).Select(i => link.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0805, [(byte)i]), Cancel)));
        for (var i = 0; device.Telegrams.Count <= count && i < 200; i++) await Task.Delay(10, Cancel);
        Assert.Equal(count + 1, device.Telegrams.Count);
        Assert.All(device.Telegrams, t => Assert.InRange(t.Told, t.Came - 400, t.Came + 400));
    }

    /// <summary>Whoever asks for the time knows the answer by the tag of the question. Anything else may be recorded.</summary>
    [Fact]
    public async Task A_secure_link_tells_the_time_to_whoever_comes_later()
    {
        var (key, port) = (Key(0x74), FreePort);
        await using var device = new OldDevice(key, port) { IsAnswering = false };
        await using var link = RoutingLink.Open(0x11FA, Packet.Group, IPAddress.Loopback, port: port, backboneKey: key, latencyToleranceMs: 500);
        // Nobody tells it the time. So its own one counts after a while, and is more than half a second.
        await link.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0805, [1]), Cancel);
        await Task.Delay(600, Cancel);
        await device.Tell(new(1, [1, 2, 3, 4, 5, 6], 0x4711));
        for (var i = 0; device.Notes.All(n => n.Tag != 0x4711) && i < 200; i++) await Task.Delay(10, Cancel);
        var answer = Assert.Single(device.Notes, n => n.Tag == 0x4711);
        Assert.Equal([1, 2, 3, 4, 5, 6], answer.Serial);
        Assert.InRange(answer.Number, 500UL, 60_000UL);
    }

    // ------------------------------------------------------------ KNX Data Secure (AN158)

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Data_secure_seals_opens_and_detects_tampering(bool isGroup, bool isConfidential)
    {
        var key = Key(0x22);
        var plain = isGroup
            ? new Telegram { Source = 0x1105, Destination = 0x0801, IsGroup = true, Content = Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [0x0C, 0x1A]).Content }
            : new Telegram { Source = 0x11FA, Destination = 0x1105, IsGroup = false, Content = Telegram.To(0x1105, Service.MemoryRead, 4, [0x40, 0x00]).Numbered(3).Content };

        var sealedFrame = DataSecure.Seal(key, plain, 0x0000_0001_2345UL, isTool: !isGroup, isConfidential: isConfidential);
        Assert.Equal(Service.Secure, sealedFrame.Service);
        Assert.Equal(plain.Kind, sealedFrame.Kind);
        if (!isGroup) Assert.Equal(3, sealedFrame.Sequence);
        // When confidential, the plaintext APDU must not sit unencrypted in the frame.
        if (isConfidential) Assert.NotEqual(plain.Content[1], sealedFrame.Content[10]);

        var opened = DataSecure.Open(key, sealedFrame, out var scf, out var seq);
        Assert.NotNull(opened);
        Assert.True(opened!.IsSecure);
        Assert.Equal((!isGroup, isConfidential, SecureService.Data, 0x0000_0001_2345UL), (scf.IsTool, scf.IsConfidential, scf.Service, seq));
        Assert.Equal(plain.Content, opened.Content);

        // Wrong key fails.
        Assert.Null(DataSecure.Open(Key(0x33), sealedFrame, out _, out _));

        // Tampering with source address, destination, seqno, ciphertext, or MAC fails.
        Assert.Null(DataSecure.Open(key, new Telegram { Source = 0x1109, Destination = sealedFrame.Destination, IsGroup = sealedFrame.IsGroup, Content = sealedFrame.Content }, out _, out _));
        Assert.Null(DataSecure.Open(key, new Telegram { Source = sealedFrame.Source, Destination = 0x0999, IsGroup = sealedFrame.IsGroup, Content = sealedFrame.Content }, out _, out _));
        var badSeq = (byte[])sealedFrame.Content.Clone(); badSeq[8] ^= 1;
        Assert.Null(DataSecure.Open(key, new Telegram { Source = sealedFrame.Source, Destination = sealedFrame.Destination, IsGroup = sealedFrame.IsGroup, Content = badSeq }, out _, out _));
        var badMac = (byte[])sealedFrame.Content.Clone(); badMac[^1] ^= 0x80;
        Assert.Null(DataSecure.Open(key, new Telegram { Source = sealedFrame.Source, Destination = sealedFrame.Destination, IsGroup = sealedFrame.IsGroup, Content = badMac }, out _, out _));
    }

    /// <summary>
    /// The monitor opens what it has the key for, so one sees what is said to a device. What brings a device its keys stays closed, or
    /// they would stand on the screen and in every file with telegrams.
    /// </summary>
    [Fact]
    public async Task The_monitor_tells_no_keys()
    {
        var (key, group, next) = (Key(0x88), Key(0x42), Key(0x43));
        using var at = new VirtualInterface(new VirtualBus { Devices = { new VirtualDevice(0x1105) { ToolKey = key } } }) { MaxApdu = 220 };
        await using var station = new BusStation();
        station.Security.SetToolKey(0x1105, key);
        var all = new List<Heard>();
        station.Heard += h => { lock (all) all.Add(h); };
        station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        for (var i = 0; i < 300 && !station.Info.IsOn; i++) await Task.Delay(20, Cancel);
        await using (var d = new BusDevice(station.Link!, 0x1105, toolKey: key))
        {
            await d.WritePropertyOf(BusDevice.SecurityObject, 1, 5, 1, 1, [(byte)LoadEvent.Load, 0, 0, 0, 0, 0, 0, 0, 0, 0], Cancel);
            await d.WritePropertyOf(BusDevice.SecurityObject, 1, 54, 1, 1, [0x11, 0x06, 0, 0, 0, 0, 0, 1], Cancel);
            await d.WritePropertyOf(BusDevice.SecurityObject, 1, 53, 1, 1, [0, 1, .. group], Cancel);
            await d.ChangeToolKey(next, Cancel);
        }
        bool IsOver() { lock (all) return all.Any(h => h.Telegram is { IsOwn: true, Kind: TransportKind.Disconnect }); }
        for (var i = 0; i < 300 && !IsOver(); i++) await Task.Delay(20, Cancel);
        lock (all)
        {
            // Who may send is no secret.
            Assert.Contains(all, h => h.Telegram.IsSecure && DeviceTalk.Of(h.Telegram) == "object type 17, property 54: $1106000000000001");
            string[] secrets = [Convert.ToHexString(group), Convert.ToHexString(next)];
            Assert.DoesNotContain(all, h => secrets.Any(s => BusRecord.RawOf(h).Contains(s, StringComparison.Ordinal) || DeviceTalk.Of(h.Telegram).Contains(s, StringComparison.Ordinal)));
            Assert.Equal(2, all.Count(h => h.Telegram is { IsOwn: true, Service: Service.Secure } && !DataSecure.IsSync(h.Telegram, SecureService.SyncRequest, out _)));
        }
    }

    [Theory]
    [InlineData("01CE 0011 0010 35 01 0001 0001 00112233445566778899AABBCCDDEEFF", true)]
    [InlineData("01CE 0011 0010 34 01 0001 1105 00112233445566778899AABBCCDDEEFF", true)]
    [InlineData("01D0 0011 0010 38 01 0001 00112233445566778899AABBCCDDEEFF", true)]
    [InlineData("01CD 000B 0010 5B 01 0001 00112233445566778899AABBCCDDEEFF", true)]
    [InlineData("01CE 000B 0010 5D 01 0002 00112233445566778899AABBCCDDEEFF", true)]
    // How many there are, whether it was taken, a question, who may send, and the same property of another object.
    [InlineData("01CE 0011 0010 35 01 0000 0000", false)]
    [InlineData("01CF 0011 0010 38 01 0001 00", false)]
    [InlineData("01CC 0011 0010 35 01 0001", false)]
    [InlineData("01CE 0011 0010 36 01 0001 1106000000000001", false)]
    [InlineData("01CE 0006 0010 38 01 0001 00112233445566778899AABBCCDDEEFF", false)]
    public void Keys_are_known_by_their_property(string content, bool hasKeys) =>
        Assert.Equal(hasKeys, DeviceTalk.HasKeys(new() { Destination = 0x1105, Content = Hex(content.Replace(" ", "", StringComparison.Ordinal)) }));

    // ------------------------------------------------------------ the worked examples of the Application Layer, annex C.1

    private const string Example = "000102030405060708090A0B0C0D0E0F";
    private static byte[] Hex(string text) => Convert.FromHexString(text);

    /// <summary>Only these tell whether real devices understand it: everything else here talks to itself.</summary>
    [Theory]
    [InlineData(0xFF67, 0xFF00, 4UL, "03D705351001202122232425262728292A2B2C2D2E2F", "03F1900000000000046767242A2308CA76A11774214EE4CF5D94909F743D050D8FC168")]
    [InlineData(0xFF00, 0xFF67, 3UL, "03D605351001202122232425262728292A2B2C2D2E2F", "03F190000000000003706F533105503557CB2B24F1DD341B60B7E017ECD6B06849A72B")]
    public void Data_is_secured_as_in_the_examples_of_the_specification(int from, int to, ulong number, string plain, string secured)
    {
        var sent = DataSecure.Seal(Hex(Example), new Telegram { Source = (ushort)from, Destination = (ushort)to, Content = Hex(plain) }, number, isTool: true);
        Assert.Equal(secured, Convert.ToHexString(sent.Content));
        Assert.Equal(DataSecure.Overhead, sent.Content.Length - plain.Length / 2);
        var opened = DataSecure.Open(Hex(Example), new Telegram { Source = (ushort)from, Destination = (ushort)to, Content = Hex(secured) }, out var scf, out var seq);
        Assert.Equal((plain, number, true, true), (Convert.ToHexString(opened!.Content), seq, scf.IsTool, scf.IsConfidential));
    }

    [Fact]
    public void Sync_is_secured_as_in_the_examples_of_the_specification()
    {
        const string request = "43F192000000000001000000000000C1CF4506F09BD79FAB55", response = "43F193AAAAAAAAAAA99C023AD25E146470693E638D5B70CAC4";
        var challenge = Hex("000000000003");
        Assert.Equal(request, Convert.ToHexString(DataSecure.MakeSyncRequest(Hex(Example), 0xFF67, 0xFF00, false, 1, challenge, numberedSequence: 0).Content));
        Assert.Equal(response, Convert.ToHexString(DataSecure.MakeSyncResponse(Hex(Example), 0xFF00, 0xFF67, false, 3, 4, challenge, Hex("AAAAAAAAAAAA"), numberedSequence: 0).Content));
        Assert.True(DataSecure.TryOpenSyncResponse(Hex(Example), new Telegram { Source = 0xFF00, Destination = 0xFF67, Content = Hex(response) }, challenge, out var device, out var own));
        Assert.Equal((3UL, 4UL), (device, own));
    }

    [Fact]
    public void The_own_sequence_number_goes_on_and_never_begins_again()
    {
        var ring = new SecurityRing();
        // The next run of the program begins higher by itself.
        Assert.InRange(ring.OwnSequence, 1UL, SecurityRing.Now);
        Assert.True(ring.OwnSequence > 280_000_000_000UL);
        var next = ring.OwnSequence;
        Assert.Equal((next, next + 1), (ring.NextSequence(), ring.OwnSequence));
        ring.AdvanceOwnSequence(5);
        Assert.Equal(next + 1, ring.OwnSequence);
        ring.AdvanceOwnSequence(0xFFFF_FFFF_FFFF);
        Assert.Throws<BusException>(() => ring.NextSequence());
    }

    [Fact]
    public void An_old_telegram_is_refused_whatever_group_it_is_for()
    {
        var (ring, key) = (new SecurityRing(), Key(1));
        ring.SetGroupKey(1, key);
        ring.SetGroupKey(2, key);
        Telegram Of(ushort group, ulong number) => DataSecure.Seal(key, new Telegram { Source = 0x1105, Destination = group, IsGroup = true, Content = Telegram.ToGroup(Service.GroupValueWrite, group, [1], true).Content }, number);
        Assert.True(ring.TryUnwrap(Of(1, 20), out _));
        Assert.False(ring.TryUnwrap(Of(2, 20), out _));
        Assert.False(ring.TryUnwrap(Of(2, 19), out _));
        Assert.True(ring.TryUnwrap(Of(2, 21), out _));
    }

    /// <summary>A session has a connection of its own to the same interface. After it the window goes on with the one that it had before.</summary>
    [Fact]
    public void What_is_sent_is_new_also_after_another_connection_with_the_same_address()
    {
        SecurityRing With()
        {
            var r = new SecurityRing();
            r.SetGroupKey(1, Key(1));
            Thread.Sleep(20);
            return r;
        }
        var (device, window, session) = (With(), With(), With());
        bool IsTaken(SecurityRing by) { Thread.Sleep(20); return device.TryUnwrap(by.WrapIfSecured(Telegram.ToGroup(Service.GroupValueWrite, 1, [1], true), 0x11FA), out _); }
        Assert.True(IsTaken(window));
        Assert.True(IsTaken(session));
        Assert.True(IsTaken(window));
        Assert.True(IsTaken(session));
    }

    /// <summary>All programs in a session send with the address of the same interface, and the clock of another computer may be ahead.</summary>
    [Fact]
    public void What_is_sent_is_new_also_when_another_program_with_the_same_address_is_ahead()
    {
        var (device, one, other) = (new SecurityRing(), new SecurityRing(), new SecurityRing());
        foreach (var r in new[] { device, one, other }) r.SetGroupKey(1, Key(1));
        Telegram By(SecurityRing r) => r.WrapIfSecured(Telegram.ToGroup(Service.GroupValueWrite, 1, [1], true), 0x11FA);
        other.AdvanceOwnSequence(SecurityRing.Now + 60_000);
        var sent = By(other);
        Assert.True(device.TryUnwrap(sent, out _));
        // The interface tells everybody what it has sent.
        Assert.True(one.TryUnwrap(sent.AsSent(0x11FA, isFailed: false), out _));
        Assert.True(device.TryUnwrap(By(one), out _));
        // What somebody else sends with an address of their own is no reason for that.
        var next = one.OwnSequence;
        other.AdvanceOwnSequence(next + 60_000);
        Assert.True(one.TryUnwrap(other.WrapIfSecured(Telegram.ToGroup(Service.GroupValueWrite, 1, [1], true), 0x1105), out _));
        Assert.Equal(next, one.OwnSequence);
    }

    /// <summary>A project gives other keys than before. What has come from a keyring stays, and the last one counts when both have something for an address.</summary>
    [Fact]
    public void Keys_from_a_project_change_and_those_from_a_keyring_stay()
    {
        static Keyring Project(byte backbone, params (ushort Address, byte ToolKey, byte Fdsk)[] devices) => new()
        {
            Backbone = backbone == 0 ? null : new(IPAddress.Parse("224.0.23.12"), Key(backbone)),
            Devices = [.. devices.Select(d => new KeyringDevice(d.Address, d.ToolKey == 0 ? null : Key(d.ToolKey), d.Fdsk == 0 ? null : Key(d.Fdsk)))],
            GroupAddresses = devices.ToDictionary(d => (ushort)(d.Address & 0xFF), d => Key((byte)(d.ToolKey + 1))),
        };
        var ring = new SecurityRing();
        string Now() => $"{ring.Backbone?.Key[0]:X2}: " + string.Join(", ", Enumerable.Range(0x1101, 9).Select(a => (ushort)a)
            .Select(a => (Address: a, Tool: ring.ToolKey(a), Fdsk: ring.Fdsk(a), Group: ring.GroupKey((ushort)(a & 0xFF)))).Where(d => d.Tool != null || d.Fdsk != null || d.Group != null)
            .Select(d => $"{d.Address & 0xFF} {d.Tool?[0]:X2}/{d.Fdsk?[0]:X2}/{d.Group?[0]:X2}"));
        var before = Project(1, (0x1101, 0x10, 0x18), (0x1102, 0x20, 0x28), (0x1103, 0x30, 0), (0x1106, 0x60, 0x68));
        ring.Add(before);
        ring.Add(Project(2, (0x1102, 0x70, 0x78), (0x1106, 0x74, 0x7C), (0x1109, 0x90, 0x98)));
        Assert.Equal("02: 1 10/18/11, 2 70/78/71, 3 30//31, 6 74/7C/75, 9 90/98/91", Now());

        // The first has gone and the second too, but that one has another key by now. The third has another address, and a new one is there.
        (ushort, byte, byte)[] those = [(0x1104, 0x30, 0), (0x1105, 0x50, 0x58), (0x1106, 0x60, 0x68)];
        ring.Change(before, Project(1, those));
        Assert.Equal("02: 2 70/78/71, 4 30//31, 5 50/58/51, 6 74/7C/75, 9 90/98/91", Now());
        // The backbone of the project is not secured any more, and the key from the keyring is another one.
        ring.Change(Project(1, those), Project(0, those));
        Assert.Equal("02: 2 70/78/71, 4 30//31, 5 50/58/51, 6 74/7C/75, 9 90/98/91", Now());
        // What the project says anew counts.
        ring.Change(Project(0, those), Project(3, (0x1102, 0x20, 0x28), (0x1104, 0x30, 0), (0x1106, 0x64, 0x68)));
        Assert.Equal("03: 2 20/28/21, 4 30//31, 6 64/7C/65, 9 90/98/91", Now());
        // Two devices have one address for a while. The last one counts, as when the project is opened.
        ring.Change(Project(3, (0x1102, 0x20, 0x28), (0x1104, 0x30, 0), (0x1106, 0x64, 0x68)), new Keyring { Devices = [new(0x1102, Key(0x40)), new(0x1102, Key(0x41))] });
        Assert.Equal(": 2 41//, 6 /7C/, 9 90/98/91", Now());

        // Another connection to the same installation gets all of it.
        ring.SetBackbone(new(IPAddress.Parse("239.1.2.3"), Key(4), 500));
        ring.Add(new Keyring { Interfaces = [new("Tunneling", 0x1100, 0x11FA, 2, null, null, new Dictionary<ushort, IReadOnlyList<ushort>>())] });
        ring = ring.ToKeyring().ToSecurityRing();
        Assert.Equal(("04: 2 41//, 6 /7C/, 9 90/98/91", 0x11FA), (Now(), ring.Interfaces.Single().Address));
    }

    /// <summary>The numbers that a device counts its telegrams with are its own. Another one may have its address now, and begins with less.</summary>
    [Fact]
    public void Another_device_at_an_address_is_heard_from_its_first_telegram()
    {
        var (ring, key) = (new SecurityRing(), Key(1));
        ring.SetGroupKey(1, key);
        var (one, two) = (new Keyring { Devices = [new(0x1105, Key(0x10)), new(0x1106, Key(0x20))] }, new Keyring { Devices = [new(0x1105, Key(0x20)), new(0x1107, Key(0x10))] });
        ring.Add(one);
        bool Hears(ushort from, ulong number) => ring.TryUnwrap(DataSecure.Seal(key, new Telegram { Source = from, Destination = 1, IsGroup = true, Content = Telegram.ToGroup(Service.GroupValueWrite, 1, [1], true).Content }, number), out _);
        // The answers to a tool have numbers of their own.
        bool HearsTool(ushort from, ulong number) => ring.TryUnwrap(DataSecure.Seal(ring.ToolKey(from)!, new Telegram { Source = from, Destination = 0x11FA, Content = [3, 0x40, 7, 0xB0] }, number, isTool: true), out _);
        Assert.True(Hears(0x1105, 20));
        Assert.True(Hears(0x1108, 20));
        Assert.False(Hears(0x1105, 5));
        Assert.True(HearsTool(0x1105, 30));
        Assert.False(HearsTool(0x1105, 6));
        // Another connection does not take the old ones either.
        var known = ring.ToKeyring().ToSecurityRing();
        Assert.Equal((20UL, 20UL, 0UL), (known.PeerSequence(0x1105), known.PeerSequence(0x1108), known.PeerSequence(0x1106)));
        ring.Change(one, two);
        Assert.True(Hears(0x1105, 5));
        Assert.False(Hears(0x1105, 5));
        Assert.True(HearsTool(0x1105, 6));
        // Nothing has changed at this one.
        Assert.False(Hears(0x1108, 5));
    }

    [Fact]
    public async Task A_lost_telegram_is_repeated_as_it_was()
    {
        var device = new VirtualDevice(0x1105) { ToolKey = Key(0x88) };
        var bus = new VirtualBus { Devices = { device } };
        await using var link = new VirtualLink(bus, 220);
        await using var d = new BusDevice(link, 0x1105, patience: Patience.Short, toolKey: Key(0x88));
        await d.Sync(Cancel);
        bus.All.Clear();
        device.Deaf = 1;
        Assert.Equal(0x07B0, await d.Descriptor(Cancel));
        var sent = bus.All.Where(t => t.Source == 0x11FA && t.Kind == TransportKind.NumberedData).ToList();
        Assert.Equal(2, sent.Count);
        Assert.Equal(sent[0].Content, sent[1].Content);
    }

    [Fact]
    public void Sync_request_and_response_verify_challenge_and_sequence()
    {
        var key = Key(0x55);
        byte[] challenge = [0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF];
        var req = DataSecure.MakeSyncRequest(key, 0x11FA, 0x1105, false, 7, challenge, isTool: true, numberedSequence: 2);
        Assert.True(DataSecure.TryOpenSyncRequest(key, req, out var senderSeq, out var serial, out var gotChallenge, out var scf));
        Assert.Equal(new byte[6], serial);
        Assert.Equal((7UL, true, SecureService.SyncRequest), (senderSeq, scf.IsTool, scf.Service));
        Assert.Equal(challenge, gotChallenge);

        var res = DataSecure.MakeSyncResponse(key, 0x1105, 0x11FA, false, 99, 10, challenge, [9, 8, 7, 6, 5, 4], isTool: true, numberedSequence: 0);
        Assert.True(DataSecure.TryOpenSyncResponse(key, res, challenge, out var responderSeq, out var expectedOwn));
        Assert.Equal((99UL, 10UL), (responderSeq, expectedOwn));

        // Wrong challenge is rejected.
        Assert.False(DataSecure.TryOpenSyncResponse(key, res, [1, 2, 3, 4, 5, 6], out _, out _));
    }

    [Fact]
    public async Task Data_secure_group_communication_is_transparent()
    {
        var groupKey = Key(0x61);
        var device = new VirtualDevice(0x1105);
        device.Groups[0x0801] = [0x12, 0x34];
        device.GroupKeys[0x0801] = groupKey;

        var bus = new VirtualBus { Devices = { device } };
        await using var link = new VirtualLink(bus, 220);
        var ring = new SecurityRing();
        ring.SetGroupKey(0x0801, groupKey);
        link.Security = ring;

        // It travels encrypted on the wire.
        var answer = await link.ReadGroup(0x0801, cancel: Cancel);
        Assert.NotNull(answer);
        Assert.True(answer!.IsSecure);
        Assert.Equal([0x12, 0x34], answer.Value);
        Assert.All(bus.All, t => Assert.Equal(Service.Secure, t.Service));

        await link.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [0x56, 0x78]), Cancel);
        Assert.Equal([0x56, 0x78], device.Groups[0x0801]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BusDevice_talks_to_a_data_secure_device_with_tool_key(bool connectionless)
    {
        var toolKey = Key(0x88);
        var device = new VirtualDevice(0x1105) { ToolKey = toolKey };
        for (var i = 0; i < 64; i++) device.Memory[0x4000 + i] = (byte)(i * 3);
        device.Set(0, 11, 22, 6, 0, 1, 2, 3, 4, 5);
        device.Set(0, 56, 4, 2, 0, 55);

        var bus = new VirtualBus { Devices = { device } };
        await using var link = new VirtualLink(bus, 220);
        await using var d = new BusDevice(link, 0x1105, isConnectionless: connectionless, toolKey: toolKey);

        Assert.Equal(0x07B0, await d.Descriptor(Cancel));
        Assert.Equal([0, 1, 2, 3, 4, 5], await d.Property(0, 11, 1, 1, null, Cancel));
        Assert.Equal(Enumerable.Range(0, 40).Select(i => (byte)(i * 3)), await d.Memory(0x4000, 40, null, Cancel));
        await d.WriteMemory(0x4010, [0xDE, 0xAD, 0xBE, 0xEF], false, cancel: Cancel);
        Assert.Equal([0xDE, 0xAD, 0xBE, 0xEF], device.Memory[0x4010..0x4014]);
        // Every data frame on the wire was Service.Secure (0x3F1).
        Assert.All(bus.All.Where(t => t.Kind is TransportKind.Data or TransportKind.NumberedData), t => Assert.Equal(Service.Secure, t.Service));
    }

    [Fact]
    public async Task Data_secure_device_rejects_wrong_tool_key()
    {
        var device = new VirtualDevice(0x1105) { ToolKey = Key(0x88) };
        var bus = new VirtualBus { Devices = { device } };
        await using var link = new VirtualLink(bus, 220);
        await using var d = new BusDevice(link, 0x1105, patience: Patience.Short, toolKey: Key(0x99));
        var e = await Assert.ThrowsAsync<BusException>(() => d.Descriptor(Cancel));
        Assert.Equal("1.1.5 does not respond to the synchronization request of Data Secure. The tool key may not match.", e.Message);
    }

    // ------------------------------------------------------------ router memory & L_Busmon

    [Fact]
    public async Task Coupler_filter_table_and_slave_memory_are_written_and_compared()
    {
        var coupler = new VirtualDevice(0x1100) { Mask = 0x0912 };
        var bus = new VirtualBus { Devices = { coupler } };
        await using var link = new VirtualLink(bus, 55);
        await using var d = new BusDevice(link, 0x1100);

        byte[] filter = [0x01, 0x04, 0xFF, 0x80, 0x12, 0x34, 0x56, 0x78];
        await d.WriteRouterMemory(true, 0, filter, isChecked: true, cancel: Cancel);
        Assert.True(coupler.FilterTableOpened);
        Assert.Equal(filter, coupler.FilterMemory[..filter.Length]);

        byte[] slave = [0xAA, 0xBB, 0xCC, 0xDD];
        await d.WriteRouterMemory(false, 0x10, slave, isChecked: true, cancel: Cancel);
        Assert.Equal(slave, coupler.SlaveMemory[0x10..0x14]);

        // Loader supports RouterMemoryStep and compares filter tables.
        var loader = new Loader(d, new(0x0912));
        byte[] filter2 = [0x10, 0x20, 0x30, 0x40];
        await loader.Run([new ConnectStep(), new RouterMemoryStep(true, 0, filter2, true, "the filter table"), new DisconnectStep()], cancel: Cancel);
        Assert.Empty(await loader.Compare([new LoadPart("the filter table", null, 0, 0, filter2) { IsRouterFilter = true }], cancel: Cancel));
        coupler.FilterMemory[2] = 0x99;
        var diff = Assert.Single(await loader.Compare([new LoadPart("the filter table", null, 0, 0, filter2) { IsRouterFilter = true }], cancel: Cancel));
        Assert.Equal(2, Assert.Single(diff.Places));
    }

    [Fact]
    public void Raw_busmon_frames_decode_acks_and_tp1_telegrams()
    {
        // 1-byte TP1 ACK with status (seq=3) and 2-byte timestamp 0x1234.
        byte[] ackCemi = [0x2B, 0x07, 0x03, 0x01, 0x03, 0x04, 0x02, 0x12, 0x34, 0xCC];
        Assert.True(BusmonFrame.TryRead(ackCemi, out var ack));
        Assert.Equal((BusmonAck.Ack, 3, 0x1234u, true), (ack!.Ack, ack.SequenceNumber, ack.Timestamp, ack.IsChecksumValid));

        // Standard TP1 GroupValueWrite 1.1.5 -> 1/0/2 [0x0C, 0x1A].
        byte[] tp1 = [0xBC, 0x11, 0x05, 0x08, 0x02, 0xE3, 0x00, 0x80, 0x0C, 0x1A, 0x00];
        byte xor = 0;
        for (var i = 0; i < tp1.Length - 1; i++) xor ^= tp1[i];
        tp1[^1] = (byte)~xor;
        byte[] frameCemi = [0x2B, 0x00, .. tp1];
        Assert.True(BusmonFrame.TryRead(frameCemi, out var parsed));
        Assert.True(parsed!.IsChecksumValid);
        Assert.NotNull(parsed.Telegram);
        Assert.Equal(((ushort)0x1105, (ushort)0x0802, Service.GroupValueWrite), (parsed.Telegram!.Source, parsed.Telegram.Destination, parsed.Telegram.Service!.Value));
        Assert.Equal([0x0C, 0x1A], parsed.Telegram.Value);

        // Corrupt checksum is detected.
        frameCemi[^1] ^= 1;
        Assert.True(BusmonFrame.TryRead(frameCemi, out var bad));
        Assert.False(bad!.IsChecksumValid);
    }

    [Fact]
    public async Task An_acknowledgement_that_all_addresses_get_is_no_device()
    {
        var bus = new VirtualBus { AcknowledgesAll = true, Devices = { new VirtualDevice(0x1109) { Mask = 0x07B0 } } };
        await using var link = new VirtualLink(bus, 55);
        Assert.Null(await link.Ping(0x110A, Cancel));
        Assert.Equal((ushort)0x07B0, (await link.Ping(0x1109, Cancel))!.Mask);
        // It is known of this line now, and nobody else is asked.
        var asked = bus.All.Count;
        Assert.Null(await link.Ping(0x110B, Cancel));
        Assert.All(bus.All.Skip(asked), t => Assert.Equal(0x110B, t.Destination));
    }

    /// <summary>Behind a coupler every address is acknowledged, and one without a device is only known by its silence. Nobody waits for that 256 times.</summary>
    [Fact]
    public async Task Where_every_address_is_acknowledged_several_are_asked_at_the_same_time()
    {
        var bus = new VirtualBus { AcknowledgesAll = true, Devices = { new VirtualDevice(0x1109), new VirtualDevice(0x1118) } };
        await using var link = new VirtualLink(bus);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var found = await link.Scan([.. Enumerable.Range(0x1100, 32).Select(a => (ushort)a)], cancel: Cancel);
        Assert.Equal([0x1109, 0x1118], found.Select(d => (int)d.Address));
        // One after the other it takes more than a minute.
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 30);
    }

    [Fact]
    public async Task A_device_that_has_just_talked_to_another_tool_gets_its_address_too()
    {
        var (key, serial) = (Key(0x40), new byte[] { 0, 0xFA, 1, 2, 3, 4 });
        var device = new VirtualDevice(0x1109) { ToolKey = key, Properties = { [(0, 11)] = (0x11, 6, serial) } };
        var bus = new VirtualBus { Devices = { device } };
        await using (var other = new VirtualLink(bus, 55))
        await using (var d = new BusDevice(other, 0x1109, toolKey: key)) await d.Sync(Cancel);

        await using var link = new VirtualLink(bus, 55);
        var (isThere, used) = await link.GiveAddress(0x110A, serial, [key], Cancel);
        Assert.True(isThere);
        Assert.Equal(key, used);
        Assert.Equal(0x110A, device.Address);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Ping_detects_data_secure_device_with_and_without_tool_key(bool isRouting)
    {
        var toolKey = Key(0x40);
        var bus = new VirtualBus { Devices = { new VirtualDevice(0x1109) { Mask = 0x07B0, ToolKey = toolKey } } };
        await using var link = new VirtualLink(bus, 55) { IsRouting = isRouting };

        // Without tool key, the device still ACKs T_Connect on Layer 2, and the question on the transport layer: Ping must report it as present (mask unknown), not absent.
        var withoutKey = await link.Ping(0x1109, Cancel);
        Assert.NotNull(withoutKey);
        Assert.Equal(0x1109, withoutKey!.Address);
        Assert.Null(withoutKey.Mask);

        // Absent address must still return null.
        Assert.Null(await link.Ping(0x110A, Cancel));

        // With tool key in SecurityRing, Ping reads the mask version over Data Secure.
        var ring = new SecurityRing();
        ring.SetToolKey(0x1109, toolKey);
        link.Security = ring;
        var withKey = await link.Ping(0x1109, Cancel);
        Assert.NotNull(withKey);
        Assert.Equal((ushort)0x07B0, withKey!.Mask);
        Assert.Empty(link.WithoutKey);
    }

    /// <summary>The project has a key for it that was not loaded yet. It answers to those who ask without one, and must not be taken for absent.</summary>
    [Theory]
    [InlineData(55, false)] [InlineData(55, true)]
    // The interface takes no telegram that is long enough for a question with the key.
    [InlineData(15, false)] [InlineData(15, true)]
    public async Task Ping_finds_a_device_that_has_not_got_the_key_of_the_project_yet(int maxApdu, bool isRouting)
    {
        var bus = new VirtualBus { Devices = { new VirtualDevice(0x1109) { Mask = 0x07B0 } } };
        var ring = new SecurityRing();
        foreach (var address in new ushort[] { 0x1109, 0x110A }) ring.SetToolKey(address, Key(0x40));
        await using var link = new VirtualLink(bus, maxApdu) { IsRouting = isRouting, Security = ring };
        var found = await Task.WhenAll(link.Ping(0x1109, Cancel), link.Ping(0x110A, Cancel));
        Assert.Equal((ushort)0x07B0, found[0]?.Mask);
        Assert.Null(found[1]);
        // The next time it is asked so first, and nothing has to be waited for.
        var before = bus.Said.Count(t => t.Service == Service.Secure);
        Assert.Equal((ushort)0x07B0, (await link.Ping(0x1109, Cancel))?.Mask);
        Assert.Equal(before, bus.Said.Count(t => t.Service == Service.Secure));
    }

    [Fact]
    public async Task Domain_address_scan_finds_pl110_and_rf_devices_in_range()
    {
        var rfDom = new byte[] { 0x00, 0xFA, 0x11, 0x22, 0x33, 0x44 };
        var bus = new VirtualBus
        {
            Devices =
            {
                new VirtualDevice(0x1102) { DomainAddress = [0x12, 0x34] },
                new VirtualDevice(0x1109) { DomainAddress = [0x12, 0x34] },
                new VirtualDevice(0x110A) { DomainAddress = [0x99, 0x99] }, // other PL domain
                new VirtualDevice(0x1205) { DomainAddress = rfDom },
            },
        };
        await using var link = new VirtualLink(bus, 55);

        var plFound = await link.DomainAddressScan(0x1234, isRf: false, startAddress: 0x1100, endAddress: 0x11FF, window: TimeSpan.FromMilliseconds(150), cancel: Cancel);
        Assert.Equal([0x1102, 0x1109], plFound);

        var rfFound = await link.DomainAddressScan(0x00FA11223344UL, isRf: true, startAddress: 0x1200, endAddress: 0x12FF, window: TimeSpan.FromMilliseconds(150), cancel: Cancel);
        Assert.Equal([0x1205], rfFound);
    }
}
