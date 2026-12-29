using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace SixSeven.Virtual;

/// <summary>
/// The way to a virtual line over the network. It is what a KNX IP interface is for a real line (KNXnet/IP over UDP), so ETS, SixSeven
/// and all others that know such interfaces can use it.
/// </summary>
public sealed class IpInterface : IDisposable
{
    public const int UsualPort = 3671;
    // Who looks for interfaces asks this address.
    private static readonly IPAddress Everyone = IPAddress.Parse("224.0.23.12");

    private readonly VirtualLine _line;
    private readonly bool _isOpen;
    private readonly UdpClient _udp;
    /// <summary>Hears those who search. Null when they do not find this one.</summary>
    private readonly UdpClient? _searches;
    private readonly FileStream? _first;
    private readonly IReadOnlyList<ushort> _addresses;
    private readonly List<Client> _clients = [];
    private volatile bool _isOver;

    /// <param name="addresses">What its clients are called on the line. So many can be connected at the same time.</param>
    /// <param name="isOpen">Whether other computers in the network can come too. Nobody asks them who they are.</param>
    /// <param name="port">When somebody else has it, a free one is taken.</param>
    public IpInterface(VirtualLine line, IReadOnlyList<ushort> addresses, bool isOpen = false, int port = UsualPort)
    {
        (_line, _addresses, _isOpen) = (line, addresses, isOpen);
        var at = isOpen ? IPAddress.Any : IPAddress.Loopback;
        // Outside Windows nobody can have the port at one address alone while others share it at all of them.
        if (port == UsualPort && IsFirst(Path.GetTempPath(), out _first) && !IsTaken() && Bind(at, port, isShared: !isOpen && !RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) is { } usual)
        {
            // Who searches asks in the networks that this computer is in, also when the answer is only for this computer. Programs that speak
            // with the routers of a network listen there too, so the port is shared with them.
            _searches = isOpen ? usual : Bind(IPAddress.Any, port, isShared: true);
            if (_searches != null) _udp = usual; else usual.Close();
        }
        _udp ??= (port == UsualPort ? null : Bind(at, port)) ?? Bind(at, 0)!;
        Port = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        Listen(_udp);
        if (_searches == null) { _first?.Dispose(); return; }
        if (_searches != _udp) Listen(_searches);
        Join(null, EventArgs.Empty);
        NetworkChange.NetworkAddressChanged += Join;
    }

    public int Port { get; }
    /// <summary>Whether programs find it when they search. They all do that at the usual port. At another one its address must be typed.</summary>
    public bool IsFound => _searches != null;
    /// <summary>What it is called in the lists of others.</summary>
    public string Name { get; set; } = "Virtual line";
    /// <summary>How many are connected now. Only the clock of the line may ask.</summary>
    public int Clients => _clients.Count(c => c.Kind != Kind.Manager);
    /// <summary>Somebody has come or gone.</summary>
    public event Action? Changed;

    /// <summary>Says goodbye to everybody.</summary>
    public void Dispose() => _line.Clock.Post(() =>
    {
        foreach (var c in _clients.ToList()) ThrowOut(c);
        _isOver = true;
        NetworkChange.NetworkAddressChanged -= Join;
        _udp.Close();
        _searches?.Close();
        _first?.Dispose();
    });

    /// <param name="isShared">Others can have the port at this address too, if they say the same.</param>
    /// <returns>Null when somebody else has this port.</returns>
    private static UdpClient? Bind(IPAddress at, int port, bool isShared = false)
    {
        var udp = new UdpClient(AddressFamily.InterNetwork);
        if (isShared) udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        try { udp.Client.Bind(new IPEndPoint(at, port)); }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied) { udp.Close(); return null; }
        return udp;
    }

    /// <summary>
    /// Whether no other one of these has the usual port, or is about to take it. Two that start at the same time would find it free, and
    /// outside Windows the system would give it to both.
    /// </summary>
    /// <param name="folder">Where the file is.</param>
    /// <param name="file">Only one can have it open.</param>
    internal static bool IsFirst(string folder, out FileStream? file)
    {
        var path = Path.Combine(folder, $"SixSeven-{UsualPort}");
        file = null;
        try { file = new(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
        catch (IOException) when (File.Exists(path)) { return false; }
        // Another user of this computer has made it, or there is no such folder. That keeps nobody from the port.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return true;
    }

    /// <summary>
    /// Whether another interface is at the usual port of this computer, such as another simulator. The system would give the port to both of
    /// them, and then those who want the other one would come here.
    /// </summary>
    private static bool IsTaken()
    {
        using var asks = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 300 };
        try
        {
            asks.Connect(new IPEndPoint(IPAddress.Loopback, UsualPort));
            var here = ((IPEndPoint)asks.LocalEndPoint!).Port;
            asks.Send([6, 0x10, 2, 3, 0, 14, 8, 1, 127, 0, 0, 1, (byte)(here >> 8), (byte)here]);
            return asks.Receive(new byte[512]) > 0;
        }
        // Nobody is there, or somebody who only listens.
        catch (SocketException) { return false; }
    }

    /// <summary>Hears those who search, in all networks that the computer is in now.</summary>
    private void Join(object? sender, EventArgs e)
    {
        IEnumerable<IPAddress> own = [];
        try { own = NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToList(); }
        catch (NetworkInformationException) { }
        foreach (var a in own)
            // It is heard there already, or that network has no such thing.
            try { _searches!.JoinMulticastGroup(Everyone, a); } catch (Exception x) when (x is SocketException or ObjectDisposedException) { }
    }

    // ------------------------------------------------------------ packets

    private enum Packet
    {
        Search = 0x201, SearchAnswer = 0x202, Describe = 0x203, Description = 0x204, Connect = 0x205, Connected = 0x206,
        State = 0x207, StateAnswer = 0x208, Disconnect = 0x209, Disconnected = 0x20A,
        Manage = 0x310, ManageAck = 0x311, Tunnel = 0x420, TunnelAck = 0x421,
    }

    // Why something is not done, with the numbers of the standard.
    private const byte NoSuchClient = 0x21, NoSuchKind = 0x22, IsFull = 0x24, NoSuchLayer = 0x29;

    private enum Kind
    {
        /// <summary>It only asks the interface about itself.</summary>
        Manager,
        /// <summary>It has an address on the line, and says and hears telegrams.</summary>
        Tunnel,
        /// <summary>It sees all that is on the line, and says nothing.</summary>
        Monitor,
    }

    private void Listen(UdpClient udp)
    {
        // The client forgets its socket when it is closed.
        var (at, room) = (udp.Client, new byte[ushort.MaxValue]);
        new Thread(() =>
        {
            while (!_isOver)
                try
                {
                    // On a Mac nobody can break off the wait for a packet, and whoever closes the socket has to wait too. So it is never long.
                    if (!at.Poll(200_000, SelectMode.SelectRead)) continue;
                    EndPoint by = new IPEndPoint(IPAddress.Any, 0);
                    var p = room.Take(at.ReceiveFrom(room, ref by)).ToArray();
                    var from = (IPEndPoint)by;
                    if (!_isOpen && !IsHere(from.Address)) continue;
                    // What it is can be told at any time. Who wants the port asks for that, and does not wait until the clock has done with its work.
                    if (p.Length > 3 && (p[2] << 8 | p[3]) == (int)Packet.Describe) _line.Clock.Try(() => Take(p, from));
                    else _line.Clock.Post(() => Take(p, from));
                }
                // Windows tells here that somebody to whom something was sent is not there any more.
                catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset) { }
                catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; }
        }) { IsBackground = true, Name = "Virtual interface" }.Start();
    }

    /// <summary>Whether that is this computer: a socket can only have an address of its own computer.</summary>
    private static bool IsHere(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        using var own = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try { own.Bind(new IPEndPoint(address, 0)); return true; }
        catch (SocketException) { return false; }
    }

    private void Send(IPEndPoint to, Packet what, params byte[] body)
    {
        var all = 6 + body.Length;
        byte[] p = [6, 0x10, (byte)((int)what >> 8), (byte)what, (byte)(all >> 8), (byte)all, .. body];
        // From 127.0.0.1 there is only a way to the same address, and some programs want their answers at another one of this computer.
        var by = _searches == null || IPAddress.IsLoopback(to.Address) ? _udp : _searches;
        // Packets can get lost anyway, and what matters is said again.
        try { by.Send(p, p.Length, to); } catch (SocketException) { }
    }

    /// <summary>Where somebody wants to have the answer. Without an address in the packet it is where that came from.</summary>
    private static IPEndPoint Where(byte[] b, int at, IPEndPoint from)
    {
        var port = b[at + 6] << 8 | b[at + 7];
        var ip = new IPAddress([b[at + 2], b[at + 3], b[at + 4], b[at + 5]]);
        return port == 0 || ip.Equals(IPAddress.Any) ? from : new(ip, port);
    }

    /// <summary>Its own address, as the one who asks sees it.</summary>
    private byte[] Here(IPEndPoint asks)
    {
        // The system knows which way it would take. Nothing is sent for that.
        using var way = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        way.Connect(asks);
        return [8, 1, .. ((IPEndPoint)way.LocalEndPoint!).Address.GetAddressBytes(), (byte)(Port >> 8), (byte)Port];
    }

    private byte[] About() =>
    [
        // The device: on twisted pair, with the address of its first client if there can be one, and with numbers that nobody else in this
        // computer has.
        54, 1, 2, 0, (byte)(_addresses.FirstOrDefault() >> 8), (byte)_addresses.FirstOrDefault(), 0, 0,
        0, 0, 0, 0, (byte)(Port >> 8), (byte)Port, .. Everyone.GetAddressBytes(), 2, 0, 0, 0, (byte)(Port >> 8), (byte)Port,
        .. Name.PadRight(30, '\0').Take(29).Select(c => c < 256 ? (byte)c : (byte)'?'), 0,
        // What it can do: to be found, to tell about itself, and to be a tunnel.
        8, 2, 2, 1, 3, 1, 4, 1,
    ];

    private void Take(byte[] p, IPEndPoint from)
    {
        if (p.Length < 6 || p[0] != 6 || p[1] != 0x10 || (p[4] << 8 | p[5]) != p.Length) return;
        var b = p.Skip(6).ToArray();
        Client? Of(int at) => _clients.Find(c => c.Channel == b[at]);
        switch ((Packet)(p[2] << 8 | p[3]))
        {
            case Packet.Search when b.Length >= 8: Send(Where(b, 0, from), Packet.SearchAnswer, [.. Here(_isOpen ? from : new(IPAddress.Loopback, UsualPort)), .. About()]); break;
            case Packet.Describe when b.Length >= 8: Send(Where(b, 0, from), Packet.Description, About()); break;
            case Packet.Connect when b.Length >= 18: Connect(b, from); break;
            case Packet.State when b.Length >= 10:
                Of(0)?.Stay();
                Send(Where(b, 2, from), Packet.StateAnswer, b[0], Of(0) == null ? NoSuchClient : (byte)0);
                break;
            case Packet.Disconnect when b.Length >= 10:
                Send(Where(b, 2, from), Packet.Disconnected, b[0], Of(0) == null ? NoSuchClient : (byte)0);
                if (Of(0) is { } gone) Forget(gone);
                break;
            case Packet.Tunnel or Packet.Manage when b.Length > 4: Of(1)?.Take(b[2], b.Skip(4).ToArray()); break;
            case Packet.TunnelAck or Packet.ManageAck when b.Length >= 4 && b[3] == 0: Of(1)?.TakeAck(b[2]); break;
        }
    }

    private void Connect(byte[] b, IPEndPoint from)
    {
        var (control, data) = (Where(b, 0, from), Where(b, 8, from));
        void Refuse(byte why) => Send(control, Packet.Connected, 0, why);
        if (b[17] is not (3 or 4)) { Refuse(NoSuchKind); return; }
        Kind? wanted = b[17] == 3 ? Kind.Manager : b.Length < 19 ? null : b[18] switch { 2 => Kind.Tunnel, 0x80 => Kind.Monitor, _ => null };
        if (wanted is not { } kind) { Refuse(NoSuchLayer); return; }
        var free = _addresses.Where(a => _clients.All(c => c.Address != a)).ToList();
        var channel = Enumerable.Range(1, 255).FirstOrDefault(n => _clients.All(c => c.Channel != n));
        if (channel == 0 || kind == Kind.Tunnel && free.Count == 0) { Refuse(IsFull); return; }
        var client = new Client(this, kind, (byte)channel, kind == Kind.Tunnel ? free[0] : null, control, data);
        _clients.Add(client);
        if (kind == Kind.Tunnel) _line.Add(client);
        if (kind == Kind.Monitor) _line.Said += client.Watch;
        Changed?.Invoke();
        // A bus monitor is told an address too, but it does nothing with it. It is the one of the interface.
        var address = client.Address ?? _addresses.FirstOrDefault();
        Send(control, Packet.Connected, [client.Channel, 0, .. Here(from), .. kind == Kind.Manager ? new byte[] { 2, 3 } : [4, 4, (byte)(address >> 8), (byte)address]]);
    }

    private void ThrowOut(Client c)
    {
        Forget(c);
        // When its network is gone there is no way to it.
        try { Send(c.Control, Packet.Disconnect, [c.Channel, 0, .. Here(c.Control)]); } catch (SocketException) { }
    }

    private void Forget(Client c)
    {
        c.Leave();
        _clients.Remove(c);
        _line.Remove(c);
        _line.Said -= c.Watch;
        Changed?.Invoke();
    }

    // ------------------------------------------------------------ those who are connected

    private sealed class Client : IOnTheLine
    {
        private readonly IpInterface _door;
        private readonly IPEndPoint _data;
        private readonly Queue<byte[]> _waiting = new();
        private IDisposable? _repeats, _leaves;
        private byte _in, _out;
        private int _seen;

        public Client(IpInterface door, Kind kind, byte channel, ushort? address, IPEndPoint control, IPEndPoint data)
        {
            (_door, Kind, Channel, Address, Control, _data) = (door, kind, channel, address, control, data);
            Stay();
        }

        public Kind Kind { get; }
        public byte Channel { get; }
        /// <summary>What it is called on the line. Only one with a tunnel is there.</summary>
        public ushort? Address { get; }
        public IPEndPoint Control { get; }

        /// <summary>It is still there. Everybody says so once a minute, and is forgotten after two without that.</summary>
        public void Stay()
        {
            _leaves?.Dispose();
            _leaves = _door._line.Clock.After(TimeSpan.FromSeconds(120), () => _door.ThrowOut(this));
        }

        public void Leave()
        {
            _leaves?.Dispose();
            _repeats?.Dispose();
            _waiting.Clear();
        }

        // ---- from the line

        // An interface is a device too, and acknowledges what is for all.
        bool IOnTheLine.IsMeant(Frame f) => f.IsGroup ? f.To == 0 : f.To == Address;
        void IOnTheLine.Hear(Frame f) { if (f.IsGroup || f.To == Address) Tell(f.ToCemi(Frame.Indication)); }

        /// <summary>
        /// For a bus monitor: each frame with what was answered to it. One that nobody has acknowledged is on the line three times more, as a
        /// real sender does it.
        /// </summary>
        public void Watch(Frame f, bool isHeard)
        {
            for (var i = 0; i < (isHeard ? 1 : 4); i++) TellSignals(f.ToLine(isRepeated: i > 0));
            if (isHeard) TellSignals(Frame.Acknowledged);
        }

        private void TellSignals(params byte[] all)
        {
            const byte signals = 0x2B, status = 3, time = 4;
            var now = (int)_door._line.Clock.Now.TotalMilliseconds;
            // The status has no errors, only a number of three bits by which somebody can see that one is missing. The time is in milliseconds.
            Tell([signals, 7, status, 1, (byte)(_seen++ & 7), time, 2, (byte)(now >> 8), (byte)now, .. all]);
        }

        /// <summary>Sends something, after all that was said before has arrived.</summary>
        private void Tell(byte[] what)
        {
            _waiting.Enqueue(what);
            if (_waiting.Count == 1) Speak(1);
        }

        private void Speak(int tries)
        {
            var (most, patience) = Kind == Kind.Manager ? (4, 10) : (2, 1);
            if (tries > most) { _door.ThrowOut(this); return; }
            _door.Send(_data, Kind == Kind.Manager ? Packet.Manage : Packet.Tunnel, [4, Channel, _out, 0, .. _waiting.Peek()]);
            _repeats = _door._line.Clock.After(TimeSpan.FromSeconds(patience), () => Speak(tries + 1));
        }

        public void TakeAck(byte number)
        {
            if (_waiting.Count == 0 || number != _out) return;
            _repeats?.Dispose();
            _waiting.Dequeue();
            _out++;
            if (_waiting.Count > 0) Speak(1);
        }

        // ---- from the network

        public void Take(byte number, byte[] what)
        {
            // One that was here already comes again when its acknowledgement was lost. Others are out of order.
            var isNew = number == _in;
            if (!isNew && number != (byte)(_in - 1)) return;
            _door.Send(_data, Kind == Kind.Manager ? Packet.ManageAck : Packet.TunnelAck, 4, Channel, number, 0);
            if (!isNew) return;
            _in++;
            if (Kind == Kind.Manager) Answer(what);
            else if (Address is { } own && what[0] == Frame.Request && Frame.FromCemi(what, 0) is { } f)
            {
                f = f with { From = own };
                _door._line.Say(f, this, isHeard => Tell(f.ToCemi(Frame.Confirmation, !isHeard)));
            }
        }

        /// <summary>Somebody asks for a property of the interface: how long its telegrams can be, or which kind of device it is.</summary>
        private void Answer(byte[] m)
        {
            const byte read = 0xFC, answer = 0xFB, noSuchThing = 7;
            if (m.Length != 7 || m[0] != read) return;
            var isOfDevice = m[1] == 0 && m[2] == 0 && m[3] == 1 && m[5] == 0x10 && m[6] == 1;
            int? found = !isOfDevice ? null : m[4] switch { 56 => VirtualDevice.MaxApdu, 83 => VirtualDevice.Mask, _ => null };
            Tell(found is { } n ? [answer, .. m.Skip(1), (byte)(n >> 8), (byte)n] : [answer, .. m.Skip(1).Take(4), (byte)(m[5] & 15), m[6], noSuchThing]);
        }
    }
}
