using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace SixSeven.Bus;

/// <summary>The services of KNXnet/IP.</summary>
internal enum IpService : ushort
{
    SearchRequest = 0x201, SearchResponse = 0x202, DescriptionRequest = 0x203, DescriptionResponse = 0x204,
    ConnectRequest = 0x205, ConnectResponse = 0x206, StateRequest = 0x207, StateResponse = 0x208, DisconnectRequest = 0x209, DisconnectResponse = 0x20A,
    ExtendedSearchRequest = 0x20B, ExtendedSearchResponse = 0x20C,
    ManagementRequest = 0x310, ManagementAck = 0x311,
    TunnellingRequest = 0x420, TunnellingAck = 0x421,
    RoutingIndication = 0x530, RoutingLost = 0x531, RoutingBusy = 0x532,
    SecureWrapper = 0x950, SessionRequest = 0x951, SessionResponse = 0x952, SessionAuthenticate = 0x953, SessionStatus = 0x954, TimerNotify = 0x955,
}

/// <summary>A packet of KNXnet/IP.</summary>
internal readonly record struct Packet(IpService Service, byte[] Body)
{
    public const int Port = 3671;
    public static readonly IPAddress Group = IPAddress.Parse("224.0.23.12");

    public static byte[] Make(IpService service, params ReadOnlySpan<byte[]> parts)
    {
        var length = 6;
        foreach (var p in parts) length += p.Length;
        var all = new byte[length];
        (all[0], all[1]) = (6, 0x10);
        BinaryPrimitives.WriteUInt16BigEndian(all.AsSpan(2), (ushort)service);
        BinaryPrimitives.WriteUInt16BigEndian(all.AsSpan(4), (ushort)length);
        var at = 6;
        foreach (var p in parts) { p.CopyTo(all, at); at += p.Length; }
        return all;
    }

    public static Packet? Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6 || data[0] != 6 || data[1] != 0x10) return null;
        var length = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
        return length < 6 || length > data.Length ? null : new((IpService)BinaryPrimitives.ReadUInt16BigEndian(data[2..]), data[6..length].ToArray());
    }

    /// <summary>Where to send the answer. Without an address it is where the question came from, which works behind a router too.</summary>
    public static byte[] Endpoint(bool isTcp = false, IPEndPoint? at = null)
    {
        var e = new byte[8];
        (e[0], e[1]) = (8, (byte)(isTcp ? 2 : 1));
        if (at == null) return e;
        at.Address.GetAddressBytes().CopyTo(e, 2);
        BinaryPrimitives.WriteUInt16BigEndian(e.AsSpan(6), (ushort)at.Port);
        return e;
    }

    public static IPEndPoint? EndpointOf(ReadOnlySpan<byte> e) =>
        e.Length < 8 || e[0] != 8 || e[2..8].IndexOfAnyExcept((byte)0) < 0 ? null : new(new IPAddress(e[2..6]), BinaryPrimitives.ReadUInt16BigEndian(e[6..]));
}

/// <summary>What an interface in the network tells of itself.</summary>
public sealed record IpInterface
{
    public IPEndPoint Endpoint { get; init; } = new(IPAddress.Any, 0);
    public string Name { get; init; } = "";
    public ushort Address { get; init; }
    public byte Medium { get; init; }
    public bool IsInProgrammingMode { get; init; }
    public byte[] SerialNumber { get; init; } = [];
    public IPAddress Multicast { get; init; } = IPAddress.Any;
    /// <summary>The numbers of the service families, with the versions.</summary>
    public IReadOnlyDictionary<byte, byte> Families { get; init; } = new Dictionary<byte, byte>();
    /// <summary>The families that can only be used with a password.</summary>
    public IReadOnlySet<byte> Secured { get; init; } = new HashSet<byte>();
    /// <summary>The longest telegram it takes, 0 when it does not tell.</summary>
    public int MaxApdu { get; init; }
    public ushort Mask { get; init; }
    /// <summary>The tunnels with their addresses, and whether they are free.</summary>
    public IReadOnlyList<(ushort Address, bool IsFree)> Tunnels { get; init; } = [];
    /// <summary>The address of this computer in the network where it was found.</summary>
    public IPAddress? Local { get; init; }

    private const byte Core = 2, Tunnelling = 4, Routing = 5;
    public bool HasTunnels => Families.ContainsKey(Tunnelling);
    public bool IsRouter => Families.ContainsKey(Routing);
    /// <summary>True when a tunnel needs a password.</summary>
    public bool IsSecure => Secured.Contains(Tunnelling);
    public bool HasTcp => Families.GetValueOrDefault(Core) >= 2;

    internal static IpInterface Read(IPEndPoint at, ReadOnlySpan<byte> blocks)
    {
        var i = new IpInterface { Endpoint = at };
        while (blocks.Length >= 2 && blocks[0] >= 2 && blocks[0] <= blocks.Length)
        {
            var b = blocks[..blocks[0]];
            blocks = blocks[b.Length..];
            switch (b[1])
            {
                case 1 when b.Length >= 54:
                    i = i with
                    {
                        Medium = b[2],
                        IsInProgrammingMode = (b[3] & 1) != 0,
                        Address = BinaryPrimitives.ReadUInt16BigEndian(b[4..]),
                        SerialNumber = b[8..14].ToArray(),
                        Multicast = new(b[14..18]),
                        Name = Encoding.Latin1.GetString(b[24..54]).Split('\0')[0].Trim(),
                    };
                    break;
                case 2: i = i with { Families = Pairs(b) }; break;
                case 6: i = i with { Secured = Pairs(b).Keys.ToHashSet() }; break;
                case 7 when b.Length >= 4:
                    var tunnels = new List<(ushort, bool)>();
                    for (var n = 4; n + 4 <= b.Length; n += 4) tunnels.Add((BinaryPrimitives.ReadUInt16BigEndian(b[n..]), (b[n + 3] & 1) != 0));
                    i = i with { Tunnels = tunnels, MaxApdu = BinaryPrimitives.ReadUInt16BigEndian(b[2..]) };
                    break;
                case 8 when b.Length >= 8:
                    i = i with { Mask = BinaryPrimitives.ReadUInt16BigEndian(b[6..]), MaxApdu = i.MaxApdu > 0 ? i.MaxApdu : BinaryPrimitives.ReadUInt16BigEndian(b[4..]) };
                    break;
            }
        }
        return i;

        static Dictionary<byte, byte> Pairs(ReadOnlySpan<byte> b)
        {
            var all = new Dictionary<byte, byte>();
            for (var n = 2; n + 2 <= b.Length; n += 2) all[b[n]] = b[n + 1];
            return all;
        }
    }

    // Asks for the tunnels, what needs a password, and what it is.
    private static readonly byte[] Wanted = [8, 4, 1, 2, 6, 7, 8, 0];

    /// <summary>Looks for the interfaces in the networks of this computer.</summary>
    /// <param name="soFar">Is told all that have answered by now, each time one of them has told something. It must not wait for anything.</param>
    public static async Task<IReadOnlyList<IpInterface>> Search(TimeSpan time, Action<IReadOnlyList<IpInterface>>? soFar = null, CancellationToken cancel = default)
    {
        var found = new Dictionary<string, IpInterface>();
        IReadOnlyList<IpInterface> InOrder() => [.. found.Values.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => $"{i.Endpoint}")];
        var sockets = new List<UdpClient>();
        foreach (var local in Locals())
            try
            {
                var u = new UdpClient(new IPEndPoint(local, 0));
                u.MulticastLoopback = true;
                u.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 16);
                u.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
                sockets.Add(u);
            }
            catch (SocketException) { }
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        over.CancelAfter(time);
        try
        {
            await Task.WhenAll(sockets.Select(async u =>
            {
                var here = Packet.Endpoint(at: (IPEndPoint)u.Client.LocalEndPoint!);
                try
                {
                    // Old ones know the first question only, new ones tell more to the second.
                    foreach (var q in new[] { Packet.Make(IpService.SearchRequest, here), Packet.Make(IpService.ExtendedSearchRequest, here, Wanted) })
                        await u.SendAsync(q, new IPEndPoint(Packet.Group, Packet.Port), over.Token);
                    while (true)
                    {
                        var r = await u.ReceiveAsync(over.Token);
                        if (Packet.Read(r.Buffer) is not { Service: IpService.SearchResponse or IpService.ExtendedSearchResponse } p || p.Body.Length < 8) continue;
                        var at = Packet.EndpointOf(p.Body) ?? r.RemoteEndPoint;
                        var i = Read(at, p.Body.AsSpan(8)) with { Local = ((IPEndPoint)u.Client.LocalEndPoint!).Address };
                        // One with several networks answers in each of them: it is one all the same.
                        var key = i.SerialNumber.AsSpan().IndexOfAnyExcept((byte)0) < 0 ? $"{at}" : $"{Convert.ToHexString(i.SerialNumber)} {at.Port}";
                        lock (found)
                            if (p.Service == IpService.ExtendedSearchResponse || !found.ContainsKey(key))
                            {
                                found[key] = i;
                                soFar?.Invoke(InOrder());
                            }
                    }
                }
                catch (Exception e) when (e is OperationCanceledException or SocketException) { }
            }));
        }
        finally { foreach (var u in sockets) u.Dispose(); }
        cancel.ThrowIfCancellationRequested();
        return InOrder();
    }

    internal static IEnumerable<IPAddress> Locals() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.SupportsMulticast)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork).Distinct();

    /// <summary>Asks one that is known for what it is; null when it does not answer.</summary>
    public static async Task<IpInterface?> Describe(IPEndPoint at, CancellationToken cancel = default)
    {
        using var wire = await Wire.Open(at, false, cancel);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        over.CancelAfter(TimeSpan.FromSeconds(2));
        IpInterface? best = null;
        try
        {
            await wire.Send(Packet.Make(IpService.DescriptionRequest, wire.Here), over.Token);
            await wire.Send(Packet.Make(IpService.ExtendedSearchRequest, wire.Here, Wanted), over.Token);
            while (true)
                switch (await wire.Read(over.Token))
                {
                    case { Service: IpService.DescriptionResponse } p:
                        best ??= Read(at, p.Body);
                        // One of the first version has nothing more to tell.
                        if (!best.HasTcp) over.CancelAfter(TimeSpan.FromMilliseconds(300));
                        break;
                    case { Service: IpService.ExtendedSearchResponse, Body.Length: >= 8 } p: return Read(at, p.Body.AsSpan(8));
                }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException) { cancel.ThrowIfCancellationRequested(); return best; }
    }

    internal static async Task<IPEndPoint> Resolve(string host, int port, CancellationToken cancel)
    {
        if (IPAddress.TryParse(host, out var ip)) return new(ip, port);
        try
        {
            var all = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, cancel);
            if (all.Length > 0) return new(all[0], port);
        }
        catch (SocketException e) { throw new BusException($"Host {host} not found: {e.Message}", e) { IsNoBus = true }; }
        throw new BusException($"Host {host} not found.") { IsNoBus = true };
    }
}

// ------------------------------------------------------------ the wires

/// <summary>Packets to one interface and back.</summary>
internal abstract class Wire : IDisposable
{
    public abstract bool IsTcp { get; }
    /// <summary>Where the answers have to go, as each question tells it.</summary>
    public virtual byte[] Here => Packet.Endpoint(IsTcp);
    public abstract ValueTask Send(byte[] packet, CancellationToken cancel);
    /// <summary>Where the telegrams go, when that is not where the rest goes.</summary>
    public virtual IPEndPoint? Telegrams { get => null; set { } }
    /// <summary>Sends to where the telegrams go.</summary>
    public virtual ValueTask SendTelegram(byte[] packet, CancellationToken cancel) => Send(packet, cancel);
    /// <summary>Sends to where the interface wants it. A stream has only one end.</summary>
    public virtual ValueTask SendTo(IPEndPoint? there, byte[] packet, CancellationToken cancel) => Send(packet, cancel);
    /// <summary>The next packet, null when there are no more.</summary>
    public abstract Task<Packet?> Read(CancellationToken cancel);
    public abstract void Dispose();

    public static async Task<Wire> Open(IPEndPoint to, bool isTcp, CancellationToken cancel)
    {
        if (!isTcp)
        {
            var udp = new Udp(to);
            try { await udp.FindWayBack(cancel); return udp; }
            catch { udp.Dispose(); throw; }
        }
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        over.CancelAfter(TimeSpan.FromSeconds(10));
        try { await s.ConnectAsync(to, over.Token); return new Tcp(s); }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            s.Dispose();
            cancel.ThrowIfCancellationRequested();
            throw WhyNot(to, e);
        }
    }

    /// <summary>
    /// Why there is no connection. When the other side has taken it and closed it at once, Linux may tell so before the program knows that
    /// it was made. Windows tells that later.
    /// </summary>
    internal static BusException WhyNot(IPEndPoint to, Exception e) => new(e switch
    {
        SocketException { SocketErrorCode: SocketError.ConnectionReset or SocketError.Shutdown } => $"{to} closed the connection: {e.Message}",
        SocketException => $"{to} cannot be reached: {e.Message}",
        _ => $"{to} cannot be reached: no response",
    }, e) { IsNoBus = true };

    private sealed class Udp(IPEndPoint to) : Wire
    {
        private readonly UdpClient _client = new(0, AddressFamily.InterNetwork);
        private byte[] _here = Packet.Endpoint();
        public override bool IsTcp => false;
        public override byte[] Here => _here;

        /// <summary>
        /// Interfaces answer to the address that a question tells. Behind a router that cannot be reached. A question without an address is
        /// answered to where it came from, but not every interface opens a connection for one. So it is asked what it is, with our address. When the answer arrives, our address is told from then on.
        /// </summary>
        public async Task FindWayBack(CancellationToken cancel)
        {
            if (OwnTowards(to) is not { } own) return;
            var here = Packet.Endpoint(at: new(own, ((IPEndPoint)_client.Client.LocalEndPoint!).Port));
            using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            over.CancelAfter(TimeSpan.FromMilliseconds(500));
            try
            {
                await Send(Packet.Make(IpService.DescriptionRequest, here), over.Token);
                while (await Read(over.Token) is { Service: not IpService.DescriptionResponse }) { }
                _here = here;
            }
            // What is wrong shows with what is really wanted from it.
            catch (Exception e) when (e is OperationCanceledException or SocketException) { cancel.ThrowIfCancellationRequested(); }
        }

        /// <summary>The address of this computer in the network that leads there. Nothing is sent to find it out.</summary>
        private static IPAddress? OwnTowards(IPEndPoint to)
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try { s.Connect(to); return ((IPEndPoint)s.LocalEndPoint!).Address; }
            catch (SocketException) { return null; }
        }

        public override IPEndPoint? Telegrams { get; set; }
        public override async ValueTask Send(byte[] packet, CancellationToken cancel) => await _client.SendAsync(packet, to, cancel);
        public override ValueTask SendTelegram(byte[] packet, CancellationToken cancel) => SendTo(Telegrams, packet, cancel);
        public override async ValueTask SendTo(IPEndPoint? there, byte[] packet, CancellationToken cancel) => await _client.SendAsync(packet, there ?? to, cancel);
        public override async Task<Packet?> Read(CancellationToken cancel)
        {
            while (true)
                try
                {
                    var r = await _client.ReceiveAsync(cancel);
                    // Others have nothing to say here.
                    if ((r.RemoteEndPoint.Address.Equals(to.Address) || r.RemoteEndPoint.Address.Equals(Telegrams?.Address)) && Packet.Read(r.Buffer) is { } p) return p;
                }
                // Windows tells here that a packet before could not be delivered. Whether that is the end shows later.
                catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset) { }
        }
        public override void Dispose() => _client.Dispose();
    }

    private sealed class Tcp(Socket socket) : Wire
    {
        private readonly NetworkStream _stream = new(socket, true);
        public override bool IsTcp => true;
        public override ValueTask Send(byte[] packet, CancellationToken cancel) => _stream.WriteAsync(packet, cancel);
        public override async Task<Packet?> Read(CancellationToken cancel)
        {
            var head = new byte[6];
            if (await _stream.ReadAtLeastAsync(head, 6, false, cancel) < 6) return null;
            var length = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(4));
            if (head[0] != 6 || head[1] != 0x10 || length < 6) return null;
            var all = new byte[length];
            head.CopyTo(all, 0);
            return await _stream.ReadAtLeastAsync(all.AsMemory(6), length - 6, false, cancel) < length - 6 ? null : Packet.Read(all);
        }
        public override void Dispose() => _stream.Dispose();
    }
}
