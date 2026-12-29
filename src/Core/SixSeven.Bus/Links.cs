using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace SixSeven.Bus;

/// <summary>A way to the bus that telegrams go through.</summary>
public abstract class BusLink : IAsyncDisposable
{
    private readonly Lock _ending = new();
    private bool _isLost;
    private BusException? _why;
    private Action<BusException?>? _lost;

    /// <summary>Who talks to which device: there can be one connection to each.</summary>
    internal readonly System.Collections.Concurrent.ConcurrentDictionary<ushort, BusDevice> Talking = new();

    /// <summary>When a device has last answered to a sync of KNX Data Secure: for a second after that it says nothing to another one.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ushort, long> _synced = new();
    internal void NoteSync(ushort device) { _synced[device] = Environment.TickCount64; WithoutKey.TryRemove(device, out _); }
    internal Task BeforeSync(ushort device, CancellationToken cancel) =>
        _synced.TryGetValue(device, out var at) && at + 1100 - Environment.TickCount64 is > 0 and var rest ? Task.Delay((int)rest, cancel) : Task.CompletedTask;

    /// <summary>Until when devices start again. Before that they hear nothing.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ushort, long> _starting = new();
    /// <summary>How long a device gets to start again, before something is sent to it. ETS waits as long.</summary>
    public TimeSpan StartTime { get; set; } = TimeSpan.FromSeconds(3);
    internal void NoteStart(ushort device, TimeSpan time) => _starting[device] = Environment.TickCount64 + (long)time.TotalMilliseconds;
    internal Task BeforeStart(ushort device, CancellationToken cancel) =>
        _starting.TryGetValue(device, out var until) && until - Environment.TickCount64 is > 0 and var rest ? Task.Delay((int)rest, cancel) : Task.CompletedTask;

    /// <summary>Until when nobody asks who is in programming mode.</summary>
    private long _unasked;
    /// <summary>
    /// ETS looks for a device and asks right after that who is in programming mode, when it wants the button of this device. Our virtual devices go by
    /// that. Here the one has nothing to do with the other, so there is some time between them. There is as much between two of these
    /// questions, for the answers to the first one are not for the second.
    /// </summary>
    internal Task BeforeQuestion(Telegram t, CancellationToken cancel) =>
        t.Service == Service.IndividualAddressRead && _unasked - Environment.TickCount64 is > 0 and var rest ? Task.Delay((int)rest, cancel) : Task.CompletedTask;
    private protected void NoteQuestion(Telegram t) { if (t.Kind == TransportKind.Connect || t.Service == Service.IndividualAddressRead) _unasked = Environment.TickCount64 + 500; }

    /// <summary>Who has answered only without the key that is known for it. It takes seconds until that is found out, so the next time it is asked without the key first.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<ushort, bool> WithoutKey { get; } = new();

    /// <summary>What it is called for people.</summary>
    public string Name { get; init; } = "";
    /// <summary>The address that telegrams are sent with.</summary>
    public ushort Address { get; protected set; }
    /// <summary>How long a telegram may be.</summary>
    public int MaxApdu { get; protected set; } = 15;
    /// <summary>Optional KNX Data Secure keys for transparent group encryption and decryption.</summary>
    public virtual SecurityRing? Security { get; set; }
    /// <summary>True when connected in passive raw TP1 bus monitor mode (L_Busmon.ind, 0x2B).</summary>
    public bool IsBusMonitor { get; protected set; }
    /// <summary>True when Send reports Layer-2 bus acknowledgement (USB and IP tunnels, unlike multicast routing).</summary>
    public virtual bool IsConfirming => false;
    /// <summary>Whether the lines acknowledge telegrams to addresses that nobody has, as far as that is known.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<byte, bool> AcknowledgesAll { get; } = new();
    /// <summary>The local domain address of the interface (2 bytes for PL110, 6 bytes for RF), empty for TP1/IP.</summary>
    public byte[] DomainAddress { get; protected set; } = [];
    public bool IsLost => _isLost;

    /// <summary>Tells each telegram in its order, those sent from here too. Whoever listens must not wait for anything.</summary>
    public event Action<Telegram>? Received;
    /// <summary>Tells each raw TP1 bus monitor frame (L_Busmon.ind, 0x2B) when connected in bus monitor mode.</summary>
    public event Action<BusmonFrame>? Monitored;
    /// <summary>
    /// Tells once that this is over, with the reason if it was not closed on purpose. Whoever begins to listen after that is told at once:
    /// a link can be lost while it is still being opened.
    /// </summary>
    public event Action<BusException?>? Lost
    {
        add
        {
            lock (_ending) if (!_isLost) { _lost += value; return; }
            value?.Invoke(_why);
        }
        remove { lock (_ending) _lost -= value; }
    }

    /// <summary>Sends it and waits until it was on the bus.</summary>
    /// <returns>False when nobody on the bus has acknowledged it.</returns>
    public Task<bool> Send(Telegram t, CancellationToken cancel = default)
    {
        if (IsBusMonitor) throw new BusException("Cannot send telegrams in bus monitor mode.");
        if (IsLost) throw new BusException("No connection to the bus.") { IsNoBus = true };
        if (Security is { } ring && t.IsGroup && t.Destination != 0 && t.Service != Service.Secure)
            t = ring.WrapIfSecured(t, Address);
        return Transmit(t, cancel);
    }

    protected abstract Task<bool> Transmit(Telegram t, CancellationToken cancel);
    public abstract ValueTask DisposeAsync();

    protected void Tell(Telegram t)
    {
        if (Security is { } ring && t.IsGroup && t.Service == Service.Secure && ring.TryUnwrap(t, out var plain))
            t = plain;
        foreach (var one in Received?.GetInvocationList() ?? [])
            // One that fails must not keep the others from hearing it.
            try { ((Action<Telegram>)one)(t); } catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.WriteLine(e); }
    }

    protected void Tell(BusmonFrame frame)
    {
        if (Security is { } ring && frame.Telegram is { IsGroup: true, Service: Service.Secure } t && ring.TryUnwrap(t, out var plain))
            frame = frame with { Telegram = plain };
        foreach (var one in Monitored?.GetInvocationList() ?? [])
            try { ((Action<BusmonFrame>)one)(frame); } catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.WriteLine(e); }
    }

    protected bool End(BusException? why)
    {
        lock (_ending)
        {
            if (_isLost) return false;
            (_isLost, _why) = (true, why);
        }
        _lost?.Invoke(why);
        return true;
    }
}

/// <summary>Sends one after the other, and waits for each to be confirmed.</summary>
public abstract class ConfirmingLink : BusLink
{
    private readonly SemaphoreSlim _order = new(1);
    private readonly object _gate = new();
    private Telegram? _pending;
    private TaskCompletionSource<bool>? _confirmed;

    protected static readonly TimeSpan ConfirmTime = TimeSpan.FromSeconds(3);
    public override bool IsConfirming => true;

    /// <summary>Hands it to the interface.</summary>
    protected abstract Task Hand(Telegram t, CancellationToken cancel);

    protected override async Task<bool> Transmit(Telegram t, CancellationToken cancel)
    {
        await _order.WaitAsync(cancel);
        try
        {
            await BeforeQuestion(t, cancel);
            if (IsLost) throw new BusException("Bus connection lost.") { IsNoBus = true };
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate) (_pending, _confirmed) = (t, done);
            // Once it is on its way it is waited for, whoever has lost interest: the next would be taken for this one else.
            await Hand(t, default);
            try { return await done.Task.WaitAsync(ConfirmTime, CancellationToken.None); }
            catch (TimeoutException) { throw new BusException("The interface did not confirm the telegram."); }
            finally { NoteQuestion(t); }
        }
        finally
        {
            lock (_gate) (_pending, _confirmed) = (null, null);
            _order.Release();
        }
    }

    /// <summary>Takes what the interface has got from the bus, or has confirmed.</summary>
    protected void Take(ReadOnlySpan<byte> frame)
    {
        if (frame.Length > 0 && frame[0] == BusmonFrame.Code)
        {
            if (BusmonFrame.TryRead(frame, out var bm)) Tell(bm);
            return;
        }
        if (!Telegram.TryRead(frame, out var t)) return;
        TaskCompletionSource<bool>? confirmed = null;
        if (t.IsOwn)
            lock (_gate)
                // An interface may fill in the rest anew, but it goes to where it was sent.
                if (_pending is { } p && p.Destination == t.Destination && p.IsGroup == t.IsGroup)
                {
                    var isWhole = t.Source != 0 && t.Content.AsSpan().SequenceEqual(p.Content);
                    (t, confirmed, _pending) = (p.AsSent(t.Source == 0 ? Address : t.Source, t.IsFailed, isWhole ? t.Frame : null), _confirmed, null);
                }
        Tell(t);
        confirmed?.TrySetResult(!t.IsFailed);
    }

    protected new bool End(BusException? why)
    {
        if (!base.End(why)) return false;
        lock (_gate) _confirmed?.TrySetException(why ?? new BusException("Bus connection closed.") { IsNoBus = true });
        return true;
    }
}

/// <summary>How to come to an interface in the network.</summary>
public sealed record TunnelOptions(string Host, int Port = Packet.Port)
{
    public bool IsTcp { get; init; }
    /// <summary>With a password the connection is a secure one.</summary>
    public string? Password { get; init; }
    /// <summary>The number of the user that the password belongs to: the first tunnel has 2.</summary>
    public byte User { get; init; } = 2;
    public string? Code { get; init; }
    /// <summary>The address of the tunnel to take, when it has to be a certain one.</summary>
    public ushort? Tunnel { get; init; }
    public override string ToString() => $"{Host}:{Port}";
    /// <summary>How long telegrams the interface takes. With 15, what every one takes, it is asked for more.</summary>
    public int MaxApdu { get; init; } = 15;
    public string Name { get; init; } = "";
    /// <summary>How often the interface is asked whether the connection lives. It ends it after two minutes of silence.</summary>
    internal TimeSpan StateEach { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>When true, requests KNXnet/IP TUNNEL_BUSMONITOR (0x80) for passive raw TP1 capture.</summary>
    public bool IsBusMonitor { get; init; }
}

/// <summary>A tunnel of an interface or a router in the network.</summary>
public sealed class TunnelLink : ConfirmingLink
{
    private static readonly TimeSpan AckTime = TimeSpan.FromSeconds(1), StateTime = TimeSpan.FromSeconds(10);
    private TimeSpan _stateEach;
    private readonly Wire _wire;
    private readonly CancellationTokenSource _over = new();
    private readonly byte _channel;
    private byte _out, _in;
    /// <summary>The frame that came last.</summary>
    private byte[] _last = [];
    private TaskCompletionSource<byte>? _ack, _state;
    private TaskCompletionSource? _closed;
    /// <summary>Gets what is not for the tunnel, while somebody waits for it.</summary>
    private Channel<Packet>? _others;
    private Task _listening = Task.CompletedTask;

    private TunnelLink(Wire wire, byte channel, ushort address, int maxApdu) => (_wire, _channel, Address, MaxApdu) = (wire, channel, address, maxApdu);

    public static async Task<TunnelLink> Open(TunnelOptions o, CancellationToken cancel = default)
    {
        var at = await IpInterface.Resolve(o.Host, o.Port, cancel);
        var wire = await Wire.Open(at, o.IsTcp, cancel);
        try
        {
            if (!string.IsNullOrEmpty(o.Password)) wire = await SecureWire.Open(wire, o.User, o.Password, string.IsNullOrEmpty(o.Code) ? null : o.Code, cancel);
            var layer = (byte)(o.IsBusMonitor ? 0x80 : 0x02);
            byte[] wanted = o.Tunnel is { } a ? [6, 4, layer, 0, (byte)(a >> 8), (byte)a] : [4, 4, layer, 0];
            var request = Packet.Make(IpService.ConnectRequest, wire.Here, wire.Here, wanted);
            using var time = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            time.CancelAfter(TimeSpan.FromSeconds(10));
            byte[] b;
            try
            {
                await wire.Send(request, time.Token);
                while (true)
                {
                    if (await wire.Read(time.Token) is not { } p) throw new BusException($"{at} closed the connection.") { IsNoBus = true };
                    if (p.Service == IpService.ConnectResponse && p.Body.Length >= 2) { b = p.Body; break; }
                }
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new BusException($"{at} does not respond.") { IsNoBus = true }; }
            catch (SocketException e) { throw new BusException($"{at} cannot be reached: {e.Message}", e) { IsNoBus = true }; }
            // Over TCP it is the stream that tells of the network.
            catch (IOException e) when (e is not BusException) { throw new BusException($"{at} closed the connection: {(e.InnerException ?? e).Message}", e) { IsNoBus = true }; }
            if (b[1] != 0 || b.Length < 14)
                throw new BusException(b[1] switch
                {
                    // A secure interface answers so to a tunnel without a password.
                    0x22 when string.IsNullOrEmpty(o.Password) => "No tunnel available. A KNX IP Secure interface requires a password.",
                    0x22 or 0x23 or 0x29 => o.IsBusMonitor ? "The interface does not support bus monitor mode." : "The interface does not support this type of tunnel.",
                    0x24 => "All tunnels of the interface are in use.",
                    0x25 or 0x2E => "The tunnel is in use.",
                    0x28 => "The interface requires a password.",
                    0x2D => "The interface has no tunnel with this address.",
                    0x26 => "The interface reports an error of its data connection.",
                    0x27 => "The interface is not connected to the bus.",
                    var e => $"The interface refused the tunnel (error {e:X2}).",
                }) { IsNoBus = true };
            wire.Telegrams = To(b, at);
            var link = new TunnelLink(wire, b[0], BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(12)), Math.Clamp(o.MaxApdu, 15, 254)) { Name = o.Name.Length > 0 ? o.Name : $"{at}", IsBusMonitor = o.IsBusMonitor, _stateEach = o.StateEach };
            link._listening = Task.Run(link.Listen);
            _ = Task.Run(link.Live);
            // The management of a secure one is not for those who may use its tunnels. ETS asks it when the tunnel is open, and one was seen that says nothing before that.
            if (link.MaxApdu == 15 && !o.IsBusMonitor && string.IsNullOrEmpty(o.Password))
                try { await link.AskMaxApdu(at, cancel); }
                catch { await link.DisposeAsync(); throw; }
            return link;
        }
        catch { wire.Dispose(); throw; }
    }

    /// <summary>Asks the management of the interface how long telegrams it takes. Not every one has a management, and this must not keep anybody from its tunnels.</summary>
    private async Task AskMaxApdu(IPEndPoint at, CancellationToken cancel)
    {
        const byte OfManagement = 3, PropertyRead = 0xFC, PropertyIs = 0xFB, MaxApduLength = 56;
        var others = _others = Channel.CreateUnbounded<Packet>();
        byte? open = null;
        using var time = CancellationTokenSource.CreateLinkedTokenSource(cancel, _over.Token);
        time.CancelAfter(AckTime);
        try
        {
            IPEndPoint? to = null;
            await _wire.Send(Packet.Make(IpService.ConnectRequest, _wire.Here, _wire.Here, [2, OfManagement]), time.Token);
            await foreach (var (service, b) in others.Reader.ReadAllAsync(time.Token))
                switch (service)
                {
                    case IpService.ConnectResponse when b.Length >= 2 && open == null:
                        if (b[1] != 0) return;
                        (open, to) = (b[0], To(b, at));
                        await _wire.SendTo(to, Packet.Make(IpService.ManagementRequest, [4, b[0], 0, 0], [PropertyRead, 0, 0, 1, MaxApduLength, 0x10, 1]), time.Token);
                        break;
                    case IpService.ManagementRequest when b.Length > 4 && b[1] == open:
                        if (!_wire.IsTcp) await _wire.SendTo(to, Packet.Make(IpService.ManagementAck, [4, b[1], b[2], 0]), time.Token);
                        if (b.AsSpan(4) is [PropertyIs, 0, 0, 1, MaxApduLength, 0x10, 1, var high, var low]) MaxApdu = Math.Clamp(high << 8 | low, 15, 254);
                        if (b[4] == PropertyIs) return;
                        break;
                }
        }
        // What is wrong with the interface shows with the tunnel.
        catch (Exception e) when (e is OperationCanceledException or SocketException or IOException) { }
        finally
        {
            _others = null;
            // It would stay open for two minutes.
            if (open is { } channel)
                try { await _wire.Send(Packet.Make(IpService.DisconnectRequest, [channel, 0], _wire.Here), default); }
                catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException) { }
        }
        cancel.ThrowIfCancellationRequested();
        // What is over by now must not look like an open connection.
        if (IsLost) throw new BusException($"{at} closed the connection.") { IsNoBus = true };
    }

    /// <summary>Where the telegrams of a connection go, as the answer to its beginning tells. Null when they go where the rest goes.</summary>
    private static IPEndPoint? To(byte[] answer, IPEndPoint at) =>
        answer.Length < 10 || Packet.EndpointOf(answer.AsSpan(2)) is not { } to ? null : to.Address.Equals(IPAddress.Any) ? new(at.Address, to.Port) : to;

    protected override async Task Hand(Telegram t, CancellationToken cancel)
    {
        var packet = Packet.Make(IpService.TunnellingRequest, [4, _channel, _out, 0], t.ToFrame(Telegram.Request));
        try
        {
            // What goes over TCP arrives, so nobody acknowledges it.
            if (_wire.IsTcp) { await _wire.SendTelegram(packet, _over.Token); _out++; return; }
            // It is said once more when nobody answers, and also when the answer is an error.
            byte error = 0;
            for (var i = 0; i < 2; i++)
            {
                var ack = _ack = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await _wire.SendTelegram(packet, _over.Token);
                try
                {
                    error = await ack.Task.WaitAsync(AckTime, _over.Token);
                    if (error != 0) continue;
                    _out++;
                    return;
                }
                catch (TimeoutException) { error = 0; }
            }
            await GiveUp(error == 0 ? "no response" : $"the interface refused a telegram (error {error:X2})");
            throw new BusException(error == 0 ? "The interface stopped responding." : $"The interface refused a telegram (error {error:X2}).") { IsNoBus = true };
        }
        catch (OperationCanceledException) { throw new BusException("Bus connection closed.") { IsNoBus = true }; }
        catch (Exception e) when (e is SocketException or IOException and not BusException) { Fail(e.Message); }
        throw new BusException("The interface stopped responding.") { IsNoBus = true };
    }

    /// <summary>Ends it from here. The interface is told, else the tunnel would stay taken for two minutes.</summary>
    private async Task GiveUp(string why)
    {
        if (!IsLost)
            try { await _wire.Send(Packet.Make(IpService.DisconnectRequest, [_channel, 0], _wire.Here), _over.Token).AsTask().WaitAsync(AckTime); }
            catch (Exception e) when (e is TimeoutException or SocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
        Fail(why);
    }

    private void Fail(string why)
    {
        if (End(new($"Connection to {Name} lost: {why.TrimEnd('.')}.") { IsNoBus = true })) _over.Cancel();
    }

    private async Task Listen()
    {
        try
        {
            while (await _wire.Read(_over.Token) is { Body: var b } p)
                switch (p.Service)
                {
                    // The first byte tells where the telegram begins. A packet where that is past its end is broken: it is not taken, and not acknowledged.
                    case IpService.TunnellingRequest when b.Length > 4 && b[0] >= 4 && b[0] <= b.Length && b[1] == _channel:
                        if (!_wire.IsTcp)
                        {
                            var hasLastNumber = b[2] == (byte)(_in - 1);
                            if (b[2] != _in && !hasLastNumber) break;
                            await _wire.SendTelegram(Packet.Make(IpService.TunnellingAck, [4, _channel, b[2], 0]), _over.Token);
                            // One that does not wait for the acknowledgement gives this number to the next telegram too. Only what says the same is a repeat.
                            if (hasLastNumber && (_last.Length == 0 || b.AsSpan(b[0]).SequenceEqual(_last))) break;
                        }
                        (_in, _last) = ((byte)(b[2] + 1), b[b[0]..]);
                        Take(b.AsSpan(b[0]));
                        break;
                    case IpService.TunnellingAck when b.Length >= 4 && b[1] == _channel && b[2] == _out: _ack?.TrySetResult(b[3]); break;
                    case IpService.StateResponse when b.Length >= 2 && b[0] == _channel: _state?.TrySetResult(b[1]); break;
                    case IpService.DisconnectResponse when b.Length >= 1 && b[0] == _channel: _closed?.TrySetResult(); break;
                    case IpService.DisconnectRequest when b.Length >= 1 && b[0] == _channel:
                        await _wire.Send(Packet.Make(IpService.DisconnectResponse, [_channel, 0]), _over.Token);
                        Fail("closed by the interface");
                        return;
                    default: _others?.Writer.TryWrite(p); break;
                }
            Fail("closed by the interface");
        }
        catch (OperationCanceledException) { }
        // However the listening ends, the link is lost and says so. One that hears nothing more and seems to live is worse than none.
        catch (Exception e) when (e is not OutOfMemoryException) { Fail(e.Message); }
    }

    /// <summary>Asks from time to time whether the connection lives.</summary>
    private async Task Live()
    {
        try
        {
            while (true)
            {
                await Task.Delay(_stateEach, _over.Token);
                // Once, and three times more.
                for (var i = 0; ; i++)
                {
                    string why;
                    var state = _state = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    await _wire.Send(Packet.Make(IpService.StateRequest, [_channel, 0], _wire.Here), _over.Token);
                    try
                    {
                        var answer = await state.Task.WaitAsync(StateTime, _over.Token);
                        if (answer == 0) break;
                        why = answer switch
                        {
                            0x21 => "connection ID no longer valid",
                            0x26 => "the interface reports an error of its data connection",
                            0x27 => "the interface is not connected to the bus",
                            _ => $"the interface reports error {answer:X2}",
                        };
                        await Task.Delay(AckTime, _over.Token);
                    }
                    catch (TimeoutException) { why = "no response"; }
                    if (i == 3) { await GiveUp(why); return; }
                }
            }
        }
        catch (OperationCanceledException) { }
        // Nobody would ask any more, so the link is lost here too.
        catch (Exception e) when (e is not OutOfMemoryException) { Fail(e.Message); }
    }

    public override async ValueTask DisposeAsync()
    {
        if (End(null))
            try
            {
                var closed = _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await _wire.Send(Packet.Make(IpService.DisconnectRequest, [_channel, 0], _wire.Here), _over.Token);
                await closed.Task.WaitAsync(AckTime);
            }
            catch (Exception e) when (e is TimeoutException or SocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
        _over.Cancel();
        await _listening;
        _wire.Dispose();
    }
}

/// <summary>The telegrams that the routers of a network pass on to each other, plain or with KNX IP Secure.</summary>
public sealed class RoutingLink : BusLink
{
    private static readonly TimeSpan Each = TimeSpan.FromMilliseconds(20);
    private readonly Socket _in, _out;
    private readonly IPEndPoint _group;
    private readonly CancellationTokenSource _over = new();
    private readonly SemaphoreSlim _order = new(1);
    /// <summary>An answer can be here before the sending of the question returns. It is not told until the question is.</summary>
    private readonly SemaphoreSlim _telling = new(1);
    private readonly byte[]? _backboneKey;
    /// <summary>The time of all who route with this key. Null when the telegrams go out as they are.</summary>
    private readonly GroupTimer? _timer;
    private Task _listening = Task.CompletedTask;
    private Task _timing = Task.CompletedTask;
    private long _next;

    private RoutingLink(Socket @in, Socket @out, IPEndPoint group, ushort address, byte[]? backboneKey, int latencyToleranceMs, byte[]? serial)
    {
        (_in, _out, _group, Address) = (@in, @out, group, address);
        if (backboneKey == null) return;
        _backboneKey = backboneKey.ToArray();
        _timer = new(serial is { Length: 6 } ? serial.ToArray() : System.Security.Cryptography.RandomNumberGenerator.GetBytes(6), Math.Clamp(latencyToleranceMs, 500, 60_000));
    }

    public bool IsSecure => _backboneKey != null;

    /// <param name="address">The address to send with: no other may have it.</param>
    /// <param name="local">The address of this computer in the network to take.</param>
    /// <param name="backboneKey">16-byte backbone key for KNX IP Secure Routing, or null for plain routing.</param>
    public static RoutingLink Open(ushort address, IPAddress? group = null, IPAddress? local = null, string name = "", int port = Packet.Port, byte[]? backboneKey = null, int latencyToleranceMs = 2000, byte[]? serial = null)
    {
        if (backboneKey != null && backboneKey.Length != 16) throw new BusException("The backbone key for secure routing must be 16 bytes.") { IsNoBus = true };
        group ??= Packet.Group;
        Socket? i = null, o = null;
        try
        {
            i = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            // Other programs of this computer listen here too.
            i.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            i.Bind(new IPEndPoint(IPAddress.Any, port));
            if (local != null || !JoinEverywhere(i, group)) i.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, local == null ? new MulticastOption(group) : new MulticastOption(group, local));
            o = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            o.Bind(new IPEndPoint(local ?? IPAddress.Any, 0));
            o.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 16);
            o.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, true);
            if (local != null) o.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
        }
        catch (SocketException e)
        {
            i?.Dispose();
            o?.Dispose();
            throw new BusException($"KNXnet/IP Routing is not available: {e.Message}", e) { IsNoBus = true };
        }
        var label = name.Length > 0 ? name : $"{(backboneKey != null ? "Secure routing" : "Routing")} {group}";
        var link = new RoutingLink(i, o, new(group, port), address, backboneKey, latencyToleranceMs, serial) { Name = label };
        link._listening = Task.Run(link.Listen);
        if (link._timer is { } timer) link._timing = Task.Run(() => link.TellTime(timer));
        return link;
    }

    /// <summary>Where the computer is in several networks, the routers may be in any of them: it listens in all. It sends where the system sends.</summary>
    private static bool JoinEverywhere(Socket s, IPAddress group)
    {
        var joined = 0;
        foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || !n.SupportsMulticast || n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
            foreach (var a in n.GetIPProperties().UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork)
                    try { s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(group, a.Address)); joined++; }
                    catch (SocketException) { }
        }
        return joined > 0;
    }

    /// <summary>Waits until something can be sent and heard: with a key the time of the others has to be known first.</summary>
    public async Task BeReady(CancellationToken cancel = default)
    {
        if (_timer != null && !await _timer.Known.WaitAsync(cancel)) throw new BusException("Bus connection closed.") { IsNoBus = true };
    }

    private async Task TellTime(GroupTimer timer)
    {
        async Task Say(IpSecure.Nonce n)
        {
            try { await _out.SendToAsync(IpSecure.MakeTimerNotify(_backboneKey!, n), _group, _over.Token); }
            // The network may be back when it is told the next time.
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
        }
        try
        {
            await timer.Join(Say, _over.Token);
            while (true) await Say(await timer.Next(_over.Token));
        }
        catch (OperationCanceledException) { }
    }

    protected override async Task<bool> Transmit(Telegram t, CancellationToken cancel)
    {
        var sent = t.AsSent(Address, false);
        var packet = Packet.Make(IpService.RoutingIndication, sent.ToFrame(Telegram.Indication));
        await BeReady(cancel);
        await _order.WaitAsync(cancel);
        try
        {
            await BeforeQuestion(t, cancel);
            while (Interlocked.Read(ref _next) - Environment.TickCount64 is > 0 and var wait) await Task.Delay((int)Math.Min(wait, 1000), cancel);
            await _telling.WaitAsync(cancel);
            try
            {
                // It tells the time when it goes out. While it waited for others that has gone on.
                await _out.SendToAsync(_timer == null ? packet : IpSecure.WrapRouting(_backboneKey!, _timer.Stamp(), packet), _group, cancel);
                Tell(sent);
            }
            finally { _telling.Release(); }
            NoteQuestion(t);
            Later(Each.TotalMilliseconds);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { throw new BusException($"The telegram could not be sent: {e.Message}", e) { IsNoBus = true }; }
        finally { _order.Release(); }
        // Nobody confirms here: whether it has arrived shows when a device answers.
        return true;
    }

    // Only the listening asks for it, one after the other.
    private double _busy;
    private long _lastBusy;

    /// <summary>How often the routers have asked to wait lately. The more, the further apart all begin again.</summary>
    private double CountBusy()
    {
        var since = Environment.TickCount64 - _lastBusy;
        // It is forgotten after a while: one of them every 5 ms.
        _busy = Math.Max(0, _busy - Math.Max(0, since - _busy * 100) / 5);
        if (since > 10 || _busy == 0) _busy++;
        _lastBusy += since;
        return _busy;
    }

    private void Later(double ms)
    {
        var till = Environment.TickCount64 + (long)ms;
        if (till > Interlocked.Read(ref _next)) Interlocked.Exchange(ref _next, till);
    }

    private async Task Listen()
    {
        var buffer = new byte[2048];
        var own = ((IPEndPoint)_out.LocalEndPoint!).Port;
        while (!_over.IsCancellationRequested)
            try
            {
                var r = await _in.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), _over.Token);
                var from = (IPEndPoint)r.RemoteEndPoint;
                if (from.Port == own && (IPAddress.IsLoopback(from.Address) || IpInterface.Locals().Contains(from.Address)) || Packet.Read(buffer.AsSpan(0, r.ReceivedBytes)) is not { } p) continue;
                if (_timer != null)
                {
                    if (p.Service == IpService.TimerNotify && IpSecure.VerifyTimerNotify(_backboneKey!, p.Body) is { } tn)
                    {
                        _timer.Hear(tn, isAlone: true);
                        continue;
                    }
                    if (p.Service != IpService.SecureWrapper || IpSecure.UnwrapRouting(_backboneKey!, p.Body) is not var (plain, nonce) || !_timer.Hear(nonce, isAlone: false)) continue;
                    if (Packet.Read(plain) is not { } inner) continue;
                    p = inner;
                }
                // A router that has too much to do asks everyone to wait.
                if (p is { Service: IpService.RoutingBusy, Body.Length: >= 4 }) Later(BinaryPrimitives.ReadUInt16BigEndian(p.Body.AsSpan(2)) + Random.Shared.NextDouble() * 50 * CountBusy());
                else if (p.Service == IpService.RoutingIndication && Telegram.TryRead(p.Body, out var t))
                {
                    await _telling.WaitAsync(_over.Token);
                    try { Tell(t); }
                    finally { _telling.Release(); }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { await Task.Delay(50); }
            // Here anybody in the network can say anything. Whatever goes wrong with one packet, the next ones are still heard.
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.WriteLine(e); await Task.Delay(50); }
    }

    public override async ValueTask DisposeAsync()
    {
        End(null);
        _over.Cancel();
        _timer?.Stop();
        await _timing;
        await _listening;
        _in.Dispose();
        _out.Dispose();
    }
}
