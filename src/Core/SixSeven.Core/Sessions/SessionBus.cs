using System.Collections.Concurrent;
using System.Text.Json;
using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>The bus as someone in a session sees it: the connection itself is in the session, one for all.</summary>
public sealed class SessionBus : BusMemory, IBusStation
{
    /// <summary>The line to the session; null while it is broken.</summary>
    private volatile Line? _line;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<bool>> _sent = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<BusWork?>> _asked = new();
    private readonly ConcurrentDictionary<int, (TaskCompletionSource Done, Action? IsAsked)> _may = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<IReadOnlyList<BusChoice>>> _finding = new();
    private readonly ManualResetEventSlim _isKnown = new();
    private Seat? _seat;
    private int _last;
    private long _heard;
    private long _known, _run;

    /// <summary>Goes on over another line.</summary>
    /// <param name="run">Which process there is at its other end. A new one begins to count anew.</param>
    internal void Use(Line line, long run)
    {
        if (_run != run) (_run, _known) = (run, 0);
        _line = line;
    }

    /// <summary>Whoever has just come waits until they know whether there is a connection.</summary>
    internal void Await(TimeSpan patience) => _isKnown.Wait(patience);
    /// <summary>Nothing more comes over the line, so nobody has to wait for it.</summary>
    internal void Over() => _isKnown.Set();

    private void Send(Message m) => _line?.Send(m);
    private const string Gone = "The session cannot be reached now.";

    public BusInfo Info { get; private set; } = BusInfo.None;
    public BusLink? Link => _seat;
    public SecurityRing Security { get; } = new();
    /// <summary>How many telegrams have gone from here to the bus. What was held back in the session is not among them.</summary>
    public int Sent => Volatile.Read(ref _count);
    private int _count;
    /// <summary>Some of them are on their way, or wait in the session until a person has answered.</summary>
    public bool IsSending => !_sent.IsEmpty;
    /// <summary>How long it is since the last one of them was done with. Very long when there was none.</summary>
    public TimeSpan Silence => Interlocked.Read(ref _heard) is > 0 and var at ? TimeSpan.FromMilliseconds(Environment.TickCount64 - at) : TimeSpan.MaxValue;
    public event Action<BusInfo>? Changed;

    public void Open(BusWay way)
    {
        if (_line == null) Set(new(BusState.Off, way, Error: Gone)); else Send(Message.Of(Say.BusOpen, w => w.Write(JsonSerializer.Serialize(way))));
    }
    public void Close() => Send(Message.Of(Say.BusClose));
    public void ListenOnly(bool on)
    {
        if (on && !Info.ListensOnly && Work is { } work) throw new BusException($"{work}");
        Send(Message.Of(Say.BusListen, w => w.Write(on)));
    }

    public BusWork? Work { get; private set; }
    public event Action? WorkChanged;

    public async Task Ask(BusDeed deed, string what, IReadOnlyList<BusPart>? parts = null, string? note = null, Action? isAsked = null, CancellationToken cancel = default)
    {
        var (turn, done) = (Interlocked.Increment(ref _last), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _may[turn] = (done, isAsked);
        Send(Message.Of(Say.BusAsk, w => { w.Write(turn); w.Write((byte)deed); w.Write(what); w.WriteOptional(note); w.WriteParts(parts ?? []); }));
        try
        {
            if (_line == null) throw new BusException(Gone) { IsNoBus = true };
            await done.Task.WaitAsync(cancel);
        }
        // Nobody has to answer any more, and what was allowed at this moment is not wanted.
        catch (OperationCanceledException) { Rest(turn); throw; }
        finally { _may.TryRemove(turn, out _); }
    }

    /// <summary>So long it is waited for an interface.</summary>
    private static readonly TimeSpan MostConnecting = TimeSpan.FromSeconds(30);

    /// <summary>Connects the session, and waits until it is known how that went. An agent has to ask before it, when its level says so.</summary>
    /// <param name="isWaiting">Is told on any thread when a person is asked, and when they have answered.</param>
    /// <exception cref="BusException">There is no connection over this interface, and why.</exception>
    public async Task Connect(BusWay way, Action<bool>? isWaiting = null, CancellationToken cancel = default)
    {
        await AskToChange(Rights.Connecting(way), isWaiting, cancel);
        var hasBegun = false;
        // Where it is refused it never begins, and only the reason comes.
        var info = await Until(i => { if (i.State == BusState.Connecting) hasBegun = true; return i.State != BusState.Connecting && (hasBegun || i.Error != null); }, () => Open(way), cancel)
            ?? throw new BusException($"{way.Name} has not answered for {MostConnecting.TotalSeconds:0} seconds.") { IsNoBus = true };
        if (!hasBegun || !info.IsOn) throw new BusException(info.Error ?? $"There is no connection to {way.Name}.") { IsNoBus = true };
    }

    /// <summary>Ends the connection of the session, and waits for that.</summary>
    /// <exception cref="BusException">This one may not do that, and why.</exception>
    public async Task Disconnect(Action<bool>? isWaiting = null, CancellationToken cancel = default)
    {
        await AskToChange(Rights.Disconnecting, isWaiting, cancel);
        if (Info.State == BusState.Off) return;
        if (await Until(i => i.State == BusState.Off || i.Error != null, Close, cancel) is { State: not BusState.Off, Error: { } why }) throw new BusException(why);
    }

    private async Task AskToChange(string what, Action<bool>? isWaiting, CancellationToken cancel)
    {
        try { await Ask(BusDeed.Connect, what, isAsked: () => isWaiting?.Invoke(true), cancel: cancel); }
        finally { isWaiting?.Invoke(false); }
    }

    /// <returns>Null when it has not come to that in time.</returns>
    private async Task<BusInfo?> Until(Func<BusInfo, bool> isIt, Action what, CancellationToken cancel)
    {
        var done = new TaskCompletionSource<BusInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Hear(BusInfo i) { if (isIt(i)) done.TrySetResult(i); }
        Changed += Hear;
        try { what(); return await done.Task.WaitAsync(MostConnecting, cancel); }
        catch (TimeoutException) { return null; }
        finally { Changed -= Hear; }
    }

    /// <summary>Looks for interfaces that can be reached from the computer where the session is.</summary>
    /// <exception cref="BusException">The session cannot be reached, or nobody can look for them there.</exception>
    public async Task<IReadOnlyList<BusChoice>> Search(CancellationToken cancel = default)
    {
        var (id, found) = (Interlocked.Increment(ref _last), new TaskCompletionSource<IReadOnlyList<BusChoice>>(TaskCreationOptions.RunContinuationsAsynchronously));
        _finding[id] = found;
        try
        {
            Send(Message.Of(Say.BusFind, w => w.Write(id)));
            return _line == null ? throw new BusException(Gone) { IsNoBus = true } : await found.Task.WaitAsync(cancel);
        }
        finally { _finding.TryRemove(id, out _); }
    }

    private void Rest(int turn) => Send(Message.Of(Say.BusRest, w => w.Write(turn)));

    public async Task<IDisposable> Begin(BusDeed deed, string what, IReadOnlyList<ushort> devices, CancellationToken cancel = default)
    {
        var (turn, given) = (Interlocked.Increment(ref _last), new TaskCompletionSource<BusWork?>(TaskCreationOptions.RunContinuationsAsynchronously));
        _asked[turn] = given;
        Send(Message.Of(Say.BusTake, w => { w.Write(turn); w.Write((byte)deed); w.Write(what); w.Write(devices.Count); foreach (var d in devices) w.Write(d); }));
        if (_line == null) { _asked.TryRemove(turn, out _); throw new BusException(Gone) { IsNoBus = true }; }
        BusWork? other;
        try { other = await given.Task.WaitAsync(cancel); }
        // It may be given all the same.
        catch (OperationCanceledException) { _asked.TryRemove(turn, out _); if (!cancel.IsCancellationRequested) throw new BusException(Gone) { IsNoBus = true }; Rest(turn); throw; }
        return other != null ? throw new BusException($"{other}") : new BusTurn(() =>
        {
            // Nobody else can have had them until now. So it is known here at once, and not only when the session says it.
            if (Work != null) { Work = null; WorkChanged?.Invoke(); }
            Rest(turn);
        });
    }

    internal void Hear(Message m)
    {
        using var r = m.Open();
        switch (m.Kind)
        {
            case Say.BusState: Set(BusInfo.Of(r.ReadString())); break;
            case Say.BusHeard:
                for (var n = r.ReadInt32(); n > 0; n--)
                {
                    var h = r.ReadHeard();
                    // What came while the first of it was on its way comes twice.
                    if (h.Number <= _known) continue;
                    _known = h.Number;
                    Keep(h);
                    if (h.Monitor != null) _seat?.Hear(h.Monitor); else _seat?.Hear(h.Telegram);
                }
                break;
            case Say.BusSent:
                Interlocked.Exchange(ref _heard, Environment.TickCount64);
                var (id, isHeard, error) = (r.ReadInt32(), r.ReadBoolean(), r.ReadError());
                // It is counted before somebody can see that it is done.
                if (_sent.ContainsKey(id) && error is not (NotSentException or { IsNoBus: true })) Interlocked.Increment(ref _count);
                if (!_sent.TryRemove(id, out var done)) break;
                if (error != null) done.TrySetException(error); else done.TrySetResult(isHeard);
                break;
            case Say.BusTaken:
                if (!_asked.TryRemove(r.ReadInt32(), out var given)) break;
                var other = r.ReadWork();
                if (r.ReadOptional() is { } not) given.TrySetException(new BusException(not)); else given.TrySetResult(other);
                break;
            case Say.BusMay:
                if (!_may.TryGetValue(r.ReadInt32(), out var may)) break;
                if (r.ReadBoolean()) may.IsAsked?.Invoke(); else if (r.ReadOptional() is { } why) may.Done.TrySetException(new BusException(why)); else may.Done.TrySetResult();
                break;
            case Say.BusFound:
                if (!_finding.TryGetValue(r.ReadInt32(), out var finding)) break;
                if (r.ReadOptional() is { } no) finding.TrySetException(new BusException(no)); else finding.TrySetResult(JsonSerializer.Deserialize<List<BusChoice>>(r.ReadString()) ?? []);
                break;
            // This is the last of what somebody is told who comes.
            case Say.BusWork: if (r.ReadWork() is var work && work != Work) { Work = work; WorkChanged?.Invoke(); } _isKnown.Set(); break;
        }
    }

    private void Set(BusInfo info)
    {
        var old = _seat;
        // It is the same connection as long as it is not lost in between.
        if (!info.IsOn) _seat = null;
        else if (_seat == null) _seat = new(this, info);
        Info = info;
        if (old != null && old != _seat) Over(old, info.Error ?? "The connection to the bus was closed.");
        Changed?.Invoke(info);
    }

    private void Over(Seat seat, string why)
    {
        foreach (var id in _sent.Keys) if (_sent.TryRemove(id, out var done)) done.TrySetException(new BusException(why) { IsNoBus = true });
        seat.Over(new(why) { IsNoBus = true });
    }

    /// <summary>The session is left, or cannot be reached for a while: its bus cannot be seen from here.</summary>
    /// <param name="why">What to say of it, when it was not left.</param>
    internal void End(string? why = null)
    {
        _line = null;
        foreach (var turn in _asked.Keys) if (_asked.TryRemove(turn, out var given)) given.TrySetCanceled();
        foreach (var may in _may.Values) may.Done.TrySetException(new BusException(why ?? Gone) { IsNoBus = true });
        foreach (var finding in _finding.Values) finding.TrySetException(new BusException(why ?? Gone) { IsNoBus = true });
        if (Work != null) { Work = null; WorkChanged?.Invoke(); }
        if (Info.State != BusState.Off) Set(new(BusState.Off, Info.Way, Error: why));
    }

    private sealed class Seat : BusLink
    {
        private readonly SessionBus _bus;
        public Seat(SessionBus bus, BusInfo info) => (_bus, Address, MaxApdu, Name, IsBusMonitor) = (bus, info.Address, info.MaxApdu, info.Way?.Name ?? "", info.IsBusMonitor);
        public override SecurityRing? Security { get => _bus.Security; set { } }

        protected override Task<bool> Transmit(Telegram t, CancellationToken cancel)
        {
            if (_bus.Info.ListensOnly) throw BusInfo.OnlyListening();
            var (id, done) = (Interlocked.Increment(ref _bus._last), new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
            _bus._sent[id] = done;
            _bus.Send(Message.Of(Say.BusSend, w => { w.Write(id); w.WriteData(t.ToFrame(Telegram.Request)); }));
            return done.Task.WaitAsync(cancel);
        }

        public void Hear(Telegram t) => Tell(t);
        public void Hear(BusmonFrame bm) => Tell(bm);
        public void Over(BusException why) => End(why);
        public override ValueTask DisposeAsync() => default;
    }
}
