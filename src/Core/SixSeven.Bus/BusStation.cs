using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace SixSeven.Bus;

public enum BusKind { Tunnel, Routing, Usb }

/// <summary>Which interface to take, and how.</summary>
public sealed record BusWay(BusKind Kind, string Name)
{
    /// <summary>The interface in the network, or the group of the routers.</summary>
    public string Host { get; init; } = "";
    public int Port { get; init; } = Packet.Port;
    public bool IsTcp { get; init; }
    public byte User { get; init; } = 2;
    public string? Password { get; init; }
    public string? Code { get; init; }
    /// <summary>Base64-encoded 16-byte backbone key for KNX IP Secure Routing.</summary>
    public string? BackboneKey { get; init; }
    /// <summary>Latency tolerance in milliseconds for KNX IP Secure Routing.</summary>
    public int LatencyTolerance { get; init; } = 2000;
    /// <summary>The address of the tunnel to take, or the one to send with among the routers.</summary>
    public ushort? Address { get; init; }
    /// <summary>The address of this computer in the network to take.</summary>
    public string? Local { get; init; }
    public int MaxApdu { get; init; } = 15;
    /// <summary>Where it is plugged in.</summary>
    public string Path { get; init; } = "";
    /// <summary>What a USB interface calls itself. By this it is found again at another port, whatever name the user has given to the connection.</summary>
    public string Product { get; init; } = "";
    /// <summary>When true, connects in passive raw TP1 bus monitor mode (USB or IP tunnel).</summary>
    public bool IsBusMonitor { get; init; }

    /// <summary>The address to send with among the routers, when none was chosen.</summary>
    public const ushort UsualAddress = 0xFFFA;

    /// <summary>It was used with a password or a key, and does not work without. These are not in here when it is written down.</summary>
    public bool WasSecure { get; init; }
    /// <summary>The name under which the system of the user keeps its password and its keys. Null when they are asked for each time.</summary>
    public string? Secret { get; init; }
    /// <summary>The user has set it up under its name. So it stays until the user removes it.</summary>
    public bool IsKept { get; init; }

    /// <summary>The same without what nobody else has to know.</summary>
    public BusWay WithoutSecrets() => this with { Password = null, Code = null, BackboneKey = null, WasSecure = WasSecure || IsSecure };
    // It must not tell them in a log either.
    public override string ToString() => $"{Kind} {Name}";
    [JsonIgnore] public bool IsSecure => !string.IsNullOrEmpty(Password) || !string.IsNullOrEmpty(BackboneKey);
    /// <summary>What a USB interface calls itself, also when it was written down before that was kept apart from the name.</summary>
    [JsonIgnore] public string Model => Product.Length > 0 ? Product : Name;
    /// <summary>Whether two lead to the same interface.</summary>
    public bool IsLike(BusWay other) => (Kind, Kind == BusKind.Usb ? Path : Host, Port) == (other.Kind, other.Kind == BusKind.Usb ? other.Path : other.Host, other.Port);

    public async Task<BusLink> Connect(CancellationToken cancel = default) => Kind switch
    {
        BusKind.Tunnel => await TunnelLink.Open(new(Host, Port) { IsTcp = IsTcp || !string.IsNullOrEmpty(Password), User = User, Password = Password, Code = Code, Tunnel = Address, MaxApdu = MaxApdu, Name = Name, IsBusMonitor = IsBusMonitor }, cancel),
        BusKind.Routing => IsBusMonitor ? throw new BusException("Routers have no bus monitor. An interface at USB or with tunnels may have one.") { IsNoBus = true } : await Route(cancel),
        _ => await UsbLink.Open(UsbInterface.All().FirstOrDefault(u => u.Path == Path) ?? UsbInterface.All().FirstOrDefault(u => u.Name == Model) ?? throw new BusException($"{Name} is not plugged in.") { IsNoBus = true }, IsBusMonitor, cancel),
    };

    private async Task<RoutingLink> Route(CancellationToken cancel)
    {
        var link = RoutingLink.Open(Address ?? UsualAddress, Host.Length == 0 ? null : IPAddress.Parse(Host), Local == null ? null : IPAddress.Parse(Local), Name, Port, ParseKey(BackboneKey), LatencyTolerance);
        try { await link.BeReady(cancel); return link; }
        catch { await link.DisposeAsync(); throw; }
    }

    private static byte[]? ParseKey(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try { return Convert.FromBase64String(base64); }
        catch (FormatException e) { throw new BusException("The backbone key is not valid Base64.", e) { IsNoBus = true }; }
    }

    /// <summary>The ways through one that was found.</summary>
    public static IEnumerable<BusWay> To(IpInterface i)
    {
        var name = i.Name.Length > 0 ? i.Name : $"{i.Endpoint.Address}";
        if (i.HasTunnels) yield return new(BusKind.Tunnel, name) { Host = $"{i.Endpoint.Address}", Port = i.Endpoint.Port, IsTcp = i.IsSecure && i.HasTcp, MaxApdu = Math.Max(15, i.MaxApdu) };
        if (i.IsRouter) yield return new(BusKind.Routing, $"{(i.Secured.Contains(5) ? "Secure routing" : "Routing")} {i.Multicast}") { Host = $"{i.Multicast}", Port = Packet.Port, Local = i.Local?.ToString() };
    }

    public static BusWay To(UsbInterface u) => new(BusKind.Usb, u.Name) { Path = u.Path, Product = u.Name };
}

public enum BusState { Off, Connecting, On, Lost }

/// <summary>What there is to know of the connection.</summary>
/// <param name="Error">Why there is none, or why the last try has failed.</param>
/// <param name="By">Who has opened it, or has changed something last.</param>
/// <param name="ListensOnly">Nothing is sent, because somebody wants it so. It stays when the connection is another one.</param>
public sealed record BusInfo(BusState State, BusWay? Way = null, ushort Address = 0, int MaxApdu = 15, string? Error = null, string? By = null, bool IsBusMonitor = false, byte[]? DomainAddress = null, bool ListensOnly = false)
{
    public static readonly BusInfo None = new(BusState.Off);
    [JsonIgnore] public bool IsOn => State == BusState.On;
    /// <summary>There is a connection, and telegrams can go out over it.</summary>
    [JsonIgnore] public bool CanSend => IsOn && !IsBusMonitor && !ListensOnly;
    /// <summary>Why nothing goes out. It says that there is no bus, or it would be taken for a device that does not answer.</summary>
    public static BusException OnlyListening() => new("The program only listens to the bus now, and nothing was sent. To send, turn off Listen only in the menu Bus.") { IsNoBus = true };
    public string ToText() => JsonSerializer.Serialize(this);
    public static BusInfo Of(string text) => JsonSerializer.Deserialize<BusInfo>(text)!;
}

/// <summary>A telegram (or raw TP1 bus monitor frame), and when it was heard.</summary>
public sealed record Heard(long Number, DateTime Time, Telegram Telegram, BusmonFrame? Monitor = null)
{
    private static readonly Telegram EmptyMonitor = new() { Content = [0] };
    public static Heard FromMonitor(long number, DateTime time, BusmonFrame frame) => new(number, time, frame.Telegram ?? EmptyMonitor, frame);

    /// <summary>The whole frame in the common form (cEMI): as it came, or as it would have come.</summary>
    public byte[] Frame => Monitor?.ToCemi() ?? Telegram.Frame ?? Telegram.ToFrame(Telegram.IsOwn ? Bus.Telegram.Confirmation : Bus.Telegram.Indication);
}

/// <summary>Somebody works with devices.</summary>
public sealed record BusWork(string Who, string What)
{
    public override string ToString() => $"{Who} is working with devices now: {What}. Wait until that is over.";
}

/// <summary>What somebody does on the bus, as far as it matters who may do that.</summary>
public enum BusDeed
{
    /// <summary>Devices are only asked something.</summary>
    Look,
    /// <summary>The connection of all is opened, changed or closed.</summary>
    Connect,
    /// <summary>Something is loaded into devices.</summary>
    Load,
    /// <summary>A device is started again, is put into programming mode, or loses its program or all that is in it.</summary>
    Reset,
    /// <summary>A value is sent to a group address.</summary>
    Write,
    /// <summary>An app works with a device, or sends to a group address. Nobody can tell what that does there.</summary>
    App,
}

/// <summary>One thing that is to be done on the bus: a value for a group address, or something with a device.</summary>
/// <param name="Address">The group address, or the individual address of the device.</param>
/// <param name="Name">What it is called in the project.</param>
/// <param name="Text">What it gets, for people to read: "On", "21.5 °C", or "the parameters".</param>
public sealed record BusPart(ushort Address, bool IsGroup, string Name, string Text)
{
    /// <summary>The value as it goes over the bus. Without it only the address is meant.</summary>
    public byte[]? Value { get; init; }
    /// <summary>It is a value of 6 bits or less.</summary>
    public bool IsShort { get; init; }

    public string AddressText => IsGroup ? KnxAddress.Group(Address) : KnxAddress.Individual(Address);
    public override string ToString() => $"{AddressText}{(Name.Length == 0 ? "" : $" {Name}")}: {Text}";

    /// <summary>Whether a telegram does just that.</summary>
    public bool Is(Telegram t) => IsGroup && t.IsGroup && t.Destination == Address
        // What is protected can only be told by its address.
        && (t.Effect == TelegramEffect.Hidden || t.Effect == TelegramEffect.Writes && (Value == null || t.IsShortValue == IsShort && t.Value.AsSpan().SequenceEqual(Value)));
}

/// <summary>The one connection to the bus, for all who need it. It may be here or in a session.</summary>
public interface IBusStation
{
    BusInfo Info { get; }
    /// <summary>The way to send and to hear; null while there is no connection. After each new connection it is another one.</summary>
    BusLink? Link { get; }
    /// <summary>Active KNX Secure keys for this connection (group keys, tool keys, backbone key).</summary>
    SecurityRing Security { get; }
    /// <summary>What was heard last, also while nobody has looked.</summary>
    IReadOnlyList<Heard> Last { get; }

    /// <summary>Both may be raised on any thread; nobody may wait in them.</summary>
    event Action<BusInfo>? Changed;
    event Action<Heard>? Heard;

    void Open(BusWay way);
    void Close();

    /// <summary>
    /// Turns on or off that nothing is sent, whoever wants to send it. In a session it holds for all who are there. It
    /// stays as it is when the connection is lost, closed or another one.
    /// </summary>
    /// <exception cref="BusException">Someone works with devices, and would be cut off in the middle.</exception>
    void ListenOnly(bool on);

    /// <summary>Who works with devices now; null when nobody does.</summary>
    BusWork? Work { get; }
    /// <summary>Raised on any thread when somebody begins or ends to work with devices.</summary>
    event Action? WorkChanged;

    /// <summary>
    /// Takes the devices for one alone: two who load at the same time would come in between each other. In a session it
    /// holds for all who are there. It is over when the result is disposed, or when who has it is gone.
    /// </summary>
    /// <param name="what">What is done, for the others to read.</param>
    /// <param name="devices">The devices that something is done to. An agent can change no others in that time.</param>
    /// <exception cref="BusException">Someone has them already, and who. Or this one may not do that, and why.</exception>
    Task<IDisposable> Begin(BusDeed deed, string what, IReadOnlyList<ushort> devices, CancellationToken cancel = default);

    /// <summary>
    /// An agent asks here before it changes something on the bus. The session knows whether somebody has to be asked. Then it
    /// is waited until they have answered. What is allowed is good for one time. Without a session there is nobody to ask.
    /// </summary>
    /// <param name="what">What it wants to do, for people to read.</param>
    /// <param name="parts">All that will be done, one by one: the values, or the devices. Nothing else is allowed with the answer.</param>
    /// <param name="note">What else they have to know to decide it, in whole sentences.</param>
    /// <param name="isAsked">Called on any thread when somebody was asked, for that can take long.</param>
    /// <exception cref="BusException">It may not, and why.</exception>
    Task Ask(BusDeed deed, string what, IReadOnlyList<BusPart>? parts = null, string? note = null, Action? isAsked = null, CancellationToken cancel = default) => Task.CompletedTask;
}

public static class BusStations
{
    /// <summary>Takes the devices without a list of those that something is done to. That is enough for everybody but agents, and for those when they only look.</summary>
    public static Task<IDisposable> Begin(this IBusStation bus, BusDeed deed, string what, CancellationToken cancel = default) => bus.Begin(deed, what, [], cancel);
}

/// <summary>What Begin gives: the end of it.</summary>
public sealed class BusTurn(Action end) : IDisposable
{
    private Action? _end = end;
    public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
}

/// <summary>Keeps what was heard last, and gives it on.</summary>
public abstract class BusMemory
{
    public const int Most = 10_000;
    private readonly Queue<Heard> _last = new();

    public IReadOnlyList<Heard> Last { get { lock (_last) return [.. _last]; } }
    public event Action<Heard>? Heard;

    protected void Keep(Heard h)
    {
        lock (_last) { if (_last.Count >= Most) _last.Dequeue(); _last.Enqueue(h); }
        Heard?.Invoke(h);
    }
}

/// <summary>Holds the connection, finds it again when it is lost, and keeps those who use it apart.</summary>
public sealed class BusStation : BusMemory, IBusStation, IAsyncDisposable
{
    private static readonly TimeSpan Again = TimeSpan.FromSeconds(5);
    private const long Forgotten = 6000;

    private readonly Lock _gate = new();
    // News of a connection comes with whom it is for: there may be another connection by the time it is told.
    private readonly Channel<(Telegram?, BusmonFrame?, BusInfo?, BusException?, Seat?)> _queue = Channel.CreateUnbounded<(Telegram?, BusmonFrame?, BusInfo?, BusException?, Seat?)>(new() { SingleReader = true });
    private readonly Task _telling;
    // Who talks to which device, so that no other comes in between.
    private readonly Dictionary<ushort, (int Seat, string? Who, long Last)> _talks = [];
    private BusLink? _link;
    private Seat? _seat;
    private CancellationTokenSource? _over;
    // What was opened last, with its password. Nobody outside gets to see that.
    private BusWay? _open;
    private Task _working = Task.CompletedTask;
    private long _number;

    /// <summary>The name that is shown for what this program itself sends.</summary>
    public string? Who { get; set; }
    public BusInfo Info { get; private set; } = BusInfo.None;
    public BusLink? Link => _seat;
    /// <summary>The active USB link when connected via a local USB interface, or null otherwise.</summary>
    public UsbLink? ActiveUsb { get { lock (_gate) return _link as UsbLink; } }
    public SecurityRing Security { get; } = new();
    public event Action<BusInfo>? Changed;

    public BusStation() => _telling = Task.Run(TellAll);

    // ------------------------------------------------------------ the connection

    public void Open(BusWay way) => Open(way, Who);
    /// <summary>
    /// Opens a connection in the place of the one before. When it is the same one in another way, such as for the bus monitor, it needs
    /// no password: whoever asks for that has only seen the connection, and cannot know it.
    /// </summary>
    public void Open(BusWay way, string? by)
    {
        lock (_gate)
        {
            if (way is { WasSecure: true, IsSecure: false } && _open is { IsSecure: true } now && now.User == way.User && now.IsLike(way))
                way = way with { Password = now.Password, Code = now.Code, BackboneKey = now.BackboneKey };
            _open = way;
            var before = Stop();
            var over = _over = new();
            Set(new(BusState.Connecting, way.WithoutSecrets(), By: by));
            _working = Task.Run(async () => { await before; await Hold(way, by, over.Token); }, CancellationToken.None);
        }
    }

    public void Close() => Close(Who);
    public void Close(string? by)
    {
        lock (_gate)
        {
            _open = null;
            if (_over == null) return;
            _working = Stop();
            Set(new(BusState.Off, Info.Way, By: by));
        }
    }

    private bool _listens;

    public void ListenOnly(bool on) { if (TryListenOnly(on) is { } work) throw new BusException($"{work}"); }
    /// <returns>Who works with devices, and then it stays off; null when all is well.</returns>
    public BusWork? TryListenOnly(bool on)
    {
        lock (_gate)
        {
            if (on == _listens) return null;
            if (on && _work is { } now) return now.Work;
            _listens = on;
            Set(Info);
            return null;
        }
    }

    /// <summary>Updates the local individual address of an active cEMI USB interface and refreshes BusInfo.</summary>
    public async Task SetUsbAddress(ushort address, CancellationToken cancel = default)
    {
        if (ActiveUsb is not { } usb) throw new BusException("No USB interface is connected.");
        if (Info.ListensOnly) throw BusInfo.OnlyListening();
        await usb.SetLocalAddress(address, cancel);
        lock (_gate)
            if (_link == usb && Info.IsOn)
            {
                if (_seat != null) _seat.UpdateAddress(address);
                Set(Info with { Address = address });
            }
    }

    /// <summary>Is over when the last connection is really gone, so that the interface is free for another.</summary>
    public Task Closing { get { lock (_gate) return _over == null ? _working : Task.CompletedTask; } }

    private Task Stop()
    {
        _over?.Cancel();
        _over = null;
        return _working;
    }

    private void Set(BusInfo info) { Info = info = info with { ListensOnly = _listens }; _queue.Writer.TryWrite((null, null, info, null, _seat)); }

    private async Task Hold(BusWay way, string? by, CancellationToken over)
    {
        for (var isFirst = true; !over.IsCancellationRequested; isFirst = false)
        {
            BusLink link;
            try { link = await way.Connect(over); }
            catch (OperationCanceledException) when (over.IsCancellationRequested) { return; }
            // Whatever it is, this connection has failed. That is told, and the next one can still be tried.
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                lock (_gate)
                {
                    if (over.IsCancellationRequested) return;
                    if (isFirst) _over = null;
                    Set(new(isFirst ? BusState.Off : BusState.Lost, way.WithoutSecrets(), Error: e.Message, By: by));
                }
                if (isFirst) return;
                try { await Task.Delay(Again, over); } catch (OperationCanceledException) { return; }
                continue;
            }
            var lost = new TaskCompletionSource<BusException?>(TaskCreationOptions.RunContinuationsAsynchronously);
            link.Received += t => _queue.Writer.TryWrite((t, null, null, null, null));
            link.Monitored += bm => _queue.Writer.TryWrite((null, bm, null, null, null));
            link.Lost += e => lost.TrySetResult(e);
            lock (_gate)
            {
                link.Security = Security;
                _talks.Clear();
                if (!over.IsCancellationRequested)
                {
                    (_link, _seat) = (link, new(this, link));
                    Set(new(BusState.On, way.WithoutSecrets(), link.Address, link.MaxApdu, By: by, IsBusMonitor: link.IsBusMonitor, DomainAddress: link.DomainAddress.Length > 0 ? link.DomainAddress : null));
                }
            }
            BusException? why = null;
            try { why = await lost.Task.WaitAsync(over); } catch (OperationCanceledException) { }
            lock (_gate)
            {
                // Those who wait for an answer hear of it after all that was heard before.
                _queue.Writer.TryWrite((null, null, null, why ?? new BusException("The connection to the bus was closed.") { IsNoBus = true }, _seat));
                (_link, _seat) = (null, null);
                if (!over.IsCancellationRequested) Set(new(BusState.Lost, way.WithoutSecrets(), Error: why?.Message, By: by, IsBusMonitor: link.IsBusMonitor));
            }
            // An interface that cannot be let go of properly is gone all the same.
            try { await link.DisposeAsync(); }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.WriteLine(e); }
            if (why != null) try { await Task.Delay(TimeSpan.FromSeconds(1), over); } catch (OperationCanceledException) { }
        }
    }

    /// <summary>One after the other, in the order in which it has happened.</summary>
    private async Task TellAll()
    {
        Seat? seat = null;
        await foreach (var (t, bm, info, why, of) in _queue.Reader.ReadAllAsync())
            try
            {
                if (t != null)
                {
                    if (!t.IsOwn && !t.IsGroup) lock (_gate)
                        if (_talks.TryGetValue(t.Source, out var talk)) { if (t.Kind == TransportKind.Disconnect) _talks.Remove(t.Source); else _talks[t.Source] = talk with { Last = Environment.TickCount64 }; }
                    // What has keys in it stays closed: it would stand on the screen, in files, and with everyone in the session.
                    var shown = !t.IsGroup && t.Service == Service.Secure && Security.TryUnwrap(t, out var unwrapped, checkReplay: false) && !DeviceTalk.HasKeys(unwrapped) ? unwrapped : t;
                    Keep(new(++_number, DateTime.Now, shown));
                    (seat ?? _seat)?.Hear(t);
                }
                else if (bm != null)
                {
                    var shown = bm.Telegram is { IsGroup: true, Service: Service.Secure } st && Security.TryUnwrap(st, out var plain, checkReplay: false) ? bm with { Telegram = plain } : bm;
                    Keep(Bus.Heard.FromMonitor(++_number, DateTime.Now, shown));
                    (seat ?? _seat)?.Hear(shown);
                }
                else if (info != null) { if (info.IsOn) seat = of; Changed?.Invoke(info); }
                else { of?.Over(why); seat = null; }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.WriteLine(e); }
    }

    // ------------------------------------------------------------ one at a time with the devices

    private (int Seat, int Turn, BusWork Work)? _work;
    private int _turns;

    public BusWork? Work { get { lock (_gate) return _work?.Work; } }
    public event Action? WorkChanged;

    public Task<IDisposable> Begin(BusDeed deed, string what, IReadOnlyList<ushort> devices, CancellationToken cancel = default)
    {
        var turn = Interlocked.Increment(ref _turns);
        return Take(0, turn, new(Who ?? "This program", what)) is { } other ? throw new BusException($"{other}") : Task.FromResult<IDisposable>(new BusTurn(() => Rest(0, turn)));
    }

    /// <summary>Gives the devices to one of those who are here.</summary>
    /// <param name="turn">Tells apart what one of them does.</param>
    /// <returns>Who has them already, and then they are not given; null when all is well.</returns>
    public BusWork? Take(int seat, int turn, BusWork work)
    {
        lock (_gate)
        {
            if (_work is { } other) return other.Work;
            _work = (seat, turn, work);
        }
        WorkChanged?.Invoke();
        return null;
    }

    /// <param name="turn">Null for all that this one has: it is gone.</param>
    public void Rest(int seat, int? turn = null)
    {
        lock (_gate)
        {
            var isIts = _work is { } now && now.Seat == seat && (turn == null || now.Turn == turn);
            // Nobody hangs up on a device that has started again. So it is only known here that nobody talks to it any more.
            if (isIts || turn == null) foreach (var at in _talks.Where(t => t.Value.Seat == seat).Select(t => t.Key).ToList()) _talks.Remove(at);
            if (!isIts) return;
            _work = null;
        }
        WorkChanged?.Invoke();
    }

    // ------------------------------------------------------------ those who use it

    /// <summary>Sends something for one of those who are here.</summary>
    /// <param name="seat">Tells them apart: 0 is this program itself.</param>
    /// <exception cref="NotSentException">Somebody else talks to that device now.</exception>
    public Task<bool> Send(Telegram t, int seat, CancellationToken cancel = default)
    {
        BusLink link;
        lock (_gate)
        {
            link = _link ?? throw new BusException(Info.Error ?? "There is no connection to the bus.") { IsNoBus = true };
            if (_listens) throw BusInfo.OnlyListening();
            if (!t.IsGroup && t.Kind != TransportKind.Data)
            {
                var now = Environment.TickCount64;
                if (_talks.TryGetValue(t.Destination, out var talk) && talk.Seat != seat && now - talk.Last < Forgotten)
                    throw new NotSentException($"{talk.Who ?? "Someone else"} is talking to {KnxAddress.Individual(t.Destination)} just now.") { IsBusy = true };
                if (t.Kind == TransportKind.Disconnect) _talks.Remove(t.Destination); else _talks[t.Destination] = (seat, t.Who, now);
            }
        }
        return Send(link, t, seat, cancel);
    }

    private async Task<bool> Send(BusLink link, Telegram t, int seat, CancellationToken cancel)
    {
        if (await link.Send(t, cancel)) return true;
        // There is nobody, so nobody else has to wait for the end of that.
        if (!t.IsGroup) lock (_gate) if (_talks.TryGetValue(t.Destination, out var none) && none.Seat == seat) _talks.Remove(t.Destination);
        return false;
    }

    private sealed class Seat : BusLink
    {
        private readonly BusStation _station;
        private readonly bool _isConfirming;
        public Seat(BusStation station, BusLink link) => (_station, _isConfirming, Address, MaxApdu, Name, IsBusMonitor) = (station, link.IsConfirming, link.Address, link.MaxApdu, link.Name, link.IsBusMonitor);
        public override bool IsConfirming => _isConfirming;
        public override SecurityRing? Security { get => _station.Security; set { } }
        protected override Task<bool> Transmit(Telegram t, CancellationToken cancel) => _station.Send(t.Who == null ? t.By(_station.Who) : t, 0, cancel);
        public void Hear(Telegram t) => Tell(t);
        public void Hear(BusmonFrame bm) => Tell(bm);
        public void UpdateAddress(ushort address) => Address = address;
        public void Over(BusException? why) => End(why);
        public override ValueTask DisposeAsync() => default;
    }

    public async ValueTask DisposeAsync()
    {
        Task working;
        lock (_gate) working = Stop();
        await working;
        _queue.Writer.TryComplete();
        await _telling;
    }
}
