using System.Buffers.Binary;

namespace SixSeven.Bus;

/// <summary>A device has answered that it does not have something, or does not give it.</summary>
public sealed class RefusedException(string message) : BusException(message);

/// <summary>Nobody has said anything at the address.</summary>
public sealed class SilentException(string message) : BusException(message);

/// <summary>What a device tells of one of its properties.</summary>
public sealed record PropertyFacts(byte Object, byte Id, byte Index, byte Type, int Most, byte ReadLevel, byte WriteLevel, bool IsWritable);

/// <summary>How long to wait for a device, and how often to try.</summary>
public sealed record Patience(TimeSpan Ack, int Repeats, TimeSpan Answer)
{
    /// <summary>The same for a device that has not said anything yet. It may not be there at all.</summary>
    public int FirstRepeats { get; init; } = Repeats;
    /// <summary>As the standard has it. A device that has never answered is asked once, as in ETS.</summary>
    public static readonly Patience Usual = new(TimeSpan.FromSeconds(3), 3, TimeSpan.FromSeconds(6)) { FirstRepeats = 0 };
    /// <summary>For finding out whether there is somebody.</summary>
    public static readonly Patience Short = new(TimeSpan.FromSeconds(1), 1, TimeSpan.FromSeconds(2));
}

/// <summary>One device that is talked to, with a connection to it or without.</summary>
public sealed class BusDevice : IAsyncDisposable
{
    // The device forgets the connection after 6 seconds in which nothing was said.
    private const long Forgotten = 5000;
    private readonly BusLink _link;
    private readonly Patience _patience;
    private readonly SemaphoreSlim _order = new(1);
    private readonly object _gate = new();
    private byte[]? _toolKey, _nextKey;
    private readonly SecurityRing _ownRing = new();
    private bool _isOpen;
    private bool _isSynced;
    private ulong _peerSeq;
    private int _out, _in;
    private long _last;
    private TaskCompletionSource<bool>? _ack;
    private (Func<Telegram, bool> Is, TaskCompletionSource<Telegram> Answer)? _asked;
    private int? _maxApdu;

    public ushort Address { get; }
    /// <summary>True to ask without a connection, which newer devices understand.</summary>
    public bool IsConnectionless { get; }
    /// <summary>The 16-byte tool key (or FDSK) for KNX Data Secure device management, null for plain management.</summary>
    public byte[]? ToolKey
    {
        get => _toolKey;
        set
        {
            if (value != null && value.Length != 16) throw new ArgumentException("A tool key must be 16 bytes.", nameof(value));
            (_toolKey, _nextKey) = (value?.ToArray(), null);
            _isSynced = false;
            _maxApdu = null;
        }
    }
    /// <summary>Optional shared security ring to coordinate sequence numbers across connections.</summary>
    public SecurityRing? Security { get; set; }
    public bool IsSecure => _toolKey != null;
    /// <summary>The key that opens what the device keeps closed; it is told again with each new connection.</summary>
    public uint? Key { get; private set; }
    /// <summary>What the key has opened: 0 is everything.</summary>
    public int Level { get; private set; } = 15;
    /// <summary>True while there is a connection to it; without connections, as long as the bus is there.</summary>
    public bool IsOpen => IsConnectionless ? !_link.IsLost : _isOpen;
    /// <summary>True once a transport connection was acknowledged on Layer 2 by the remote device.</summary>
    internal bool WasConnected { get; private set; }
    /// <summary>True once it has said anything, also when that was only an acknowledgement of its transport layer.</summary>
    internal bool HasAnswered { get; private set; }
    /// <summary>How long telegrams with it may be, when it is to be less than it could.</summary>
    public int? MostApdu { get; set; }
    /// <summary>True for a device that wants the newer services for all of its memory, and not only beyond 64 KB.</summary>
    public bool HasExtendedMemory { get; set; }
    /// <summary>True while the device answers with what it has in its memory whenever something is written there.</summary>
    public bool IsVerifying { get; private set; }
    /// <summary>It did so before anybody here has asked for it, and goes on with it.</summary>
    private bool _alwaysVerifies;
    /// <summary>The last it has said.</summary>
    public Telegram? Last { get; private set; }
    public BusLink Link => _link;

    private string Who => KnxAddress.Individual(Address);

    public BusDevice(BusLink link, ushort address, bool isConnectionless = false, Patience? patience = null, byte[]? toolKey = null)
    {
        (_link, Address, IsConnectionless, _patience) = (link, address, isConnectionless, patience ?? Patience.Usual);
        Security = link.Security;
        ToolKey = toolKey;
        _link.Received += Hear;
        _link.Lost += Over;
    }

    // ------------------------------------------------------------ the connection

    /// <summary>Connects to the device. It is done by itself too when something is asked.</summary>
    public async Task Open(CancellationToken cancel = default)
    {
        await _order.WaitAsync(cancel);
        try { if (!IsConnectionless) await Connect(cancel); }
        finally { _order.Release(); }
    }

    private async Task Connect(CancellationToken cancel)
    {
        lock (_gate) if (_isOpen && Environment.TickCount64 - _last < Forgotten) return;
        if (_isOpen) await Hang(cancel);
        await _link.BeforeStart(Address, cancel);
        // Another part of the program that holds a connection lets go of it when it has its answer.
        while (_link.Talking.GetOrAdd(Address, this) is var other && other != this) await other.Close();
        if (!await _link.Send(Telegram.Control(Address, TransportKind.Connect), cancel)) throw Absent();
        lock (_gate) (_isOpen, WasConnected, _out, _in, _last, Level) = (true, true, 0, 0, Environment.TickCount64, 15);
        if (_toolKey != null && !_isSynced) await SyncNow(cancel);
        if (Key is { } key) await Say(key, cancel);
    }

    private SecurityRing Ring => Security ?? _link.Security ?? _ownRing;

    /// <summary>Synchronizes KNX Data Secure sequence numbers with the device via S-A_Sync.</summary>
    public async Task Sync(CancellationToken cancel = default)
    {
        if (_toolKey == null) return;
        await _order.WaitAsync(cancel);
        try
        {
            _isSynced = false;
            // To connect does it already, unless the connection is there.
            if (!IsConnectionless) await Connect(cancel);
            if (!_isSynced) await SyncNow(cancel);
        }
        finally { _order.Release(); }
    }

    private async Task SyncNow(CancellationToken cancel)
    {
        if (_toolKey is not { } key) return;
        // The question itself has 24 bytes.
        if (_link.MaxApdu < 24) throw new BusException($"{Who} uses KNX Data Secure, which requires extended frames. The interface does not support them, or its maximum APDU length is unknown. Select it from the list of found interfaces, or select another one.");
        await _link.BeforeSync(Address, cancel);
        var challenge = System.Security.Cryptography.RandomNumberGenerator.GetBytes(6);
        int? seq;
        lock (_gate) seq = IsConnectionless ? null : _out;
        Ring.AdvanceOwnSequence(SecurityRing.Now);
        var (peerSeq, expectedOwn) = (0UL, 0UL);
        var req = DataSecure.MakeSyncRequest(key, _link.Address, Address, isGroup: false, Ring.OwnSequence, challenge, isTool: true, numberedSequence: seq);
        // What is not signed with the key may come from anybody.
        await AskInternal(req, t => DataSecure.TryOpenSyncResponse(key, t, challenge, out peerSeq, out expectedOwn), cancel, raw: true, "does not respond to the synchronization request of Data Secure. The tool key may not match.");
        _link.NoteSync(Address);
        // It tells what it uses next.
        _peerSeq = peerSeq == 0 ? 0 : peerSeq - 1;
        Ring.RememberPeerSequence(Address, _peerSeq);
        Ring.AdvanceOwnSequence(expectedOwn);
        _isSynced = true;
    }

    /// <summary>The number that the device has used last, as far as is known.</summary>
    public ulong PeerSequence => _peerSeq;

    /// <summary>Gives the device another tool key and goes on with it: the device answers with the new one already.</summary>
    public async Task ChangeToolKey(byte[] key, CancellationToken cancel = default)
    {
        if (_toolKey == null) throw new InvalidOperationException("A tool key can only be changed over a secured connection.");
        if (key.Length != 16) throw new ArgumentException("A tool key must be 16 bytes.", nameof(key));
        try
        {
            _nextKey = key.ToArray();
            await WritePropertyOf(SecurityObject, 1, 56, 1, 1, key, cancel);
            _toolKey = _nextKey;
        }
        // It may have taken it all the same: then the next sync tells.
        catch { _isSynced = false; throw; }
        finally { _nextKey = null; }
    }

    /// <summary>The kind of the interface object that has the keys.</summary>
    public const ushort SecurityObject = 17;

    private SilentException Absent() => new($"{Who} does not respond. The device is not connected, has no power or has another individual address.");
    /// <summary>One that has answered before is there, and what it was told last may be the reason: another device than the one of the project, for example.</summary>
    private SilentException Absent(Telegram told) => Last == null ? Absent() : new($"{Who} stopped responding. Last request: {told.Text}{(DeviceTalk.PlaceOf(told) is { Length: > 0 } place ? $", {place}" : "")}.");

    private async Task Hang(CancellationToken cancel)
    {
        _isOpen = false;
        try { await _link.Send(Telegram.Control(Address, TransportKind.Disconnect), cancel); } catch (BusException) { }
        finally { _link.Talking.TryRemove(new(Address, this)); }
    }

    public async Task Close()
    {
        await _order.WaitAsync();
        try { if (_isOpen) await Hang(default); else _link.Talking.TryRemove(new(Address, this)); }
        finally { _order.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await Close();
        _link.Received -= Hear;
        _link.Lost -= Over;
    }

    private void Over(BusException? why) => Break(why ?? new BusException("Bus connection closed.") { IsNoBus = true });

    private void Break(BusException why)
    {
        lock (_gate)
        {
            _isOpen = false;
            _ack?.TrySetException(why);
            _asked?.Answer.TrySetException(why);
        }
    }

    private void Hear(Telegram t)
    {
        if (t.IsOwn || t.IsGroup || t.Source != Address || t.Destination != _link.Address) return;
        HasAnswered = true;
        // What comes after it was forgotten belongs to someone else who talks to it now.
        if (_isOpen && Environment.TickCount64 - _last > 6000) _isOpen = false;
        switch (t.Kind)
        {
            case TransportKind.Data when IsConnectionless:
                DeliverIncoming(t);
                break;
            case TransportKind.Disconnect when _isOpen: Break(new($"{Who} closed the connection.")); break;
            case TransportKind.Ack or TransportKind.Nak when _isOpen:
                lock (_gate)
                {
                    _last = Environment.TickCount64;
                    if (t.Sequence == _out) _ack?.TrySetResult(t.Kind == TransportKind.Ack);
                }
                break;
            case TransportKind.NumberedData when _isOpen:
                bool isNew, isAgain;
                lock (_gate)
                {
                    _last = Environment.TickCount64;
                    (isNew, isAgain) = (t.Sequence == _in, t.Sequence == (_in - 1 & 15));
                    if (isNew) _in = _in + 1 & 15;
                }
                _ = Quietly(Telegram.Control(Address, isNew || isAgain ? TransportKind.Ack : TransportKind.Nak, t.Sequence));
                if (!isNew) break;
                DeliverIncoming(t);
                break;
        }
    }

    private void DeliverIncoming(Telegram t)
    {
        if (_toolKey is { } key && t.Service == Service.Secure && t.Content.Length >= 3)
        {
            var scf = new SecurityControlField(t.Content[2]);
            if (scf.Service == SecureService.Data)
            {
                // The tool key goes with nothing less than encryption.
                if (!scf.IsTool || !scf.IsConfidential) return;
                var seq = 0UL;
                if ((DataSecure.Open(key, t, out _, out seq) ?? (_nextKey is { } next ? DataSecure.Open(next, t, out _, out seq) : null)) is not { } plain || seq <= _peerSeq) return;
                _peerSeq = seq;
                Ring.RememberPeerSequence(Address, seq);
                t = plain;
            }
        }
        Last = t;
        // What comes without the key is no answer to what was asked with it.
        if (_toolKey != null && !t.IsSecure && t.Service != Service.Secure) return;
        lock (_gate) if (_asked is { } q && q.Is(t)) q.Answer.TrySetResult(t);
    }

    private async Task Quietly(Telegram t) { try { await _link.Send(t); } catch (BusException) { } }

    /// <param name="isLast">After this the device may be gone before it can say that it has understood.</param>
    private async Task Deliver(Telegram t, CancellationToken cancel, bool isLast = false, bool raw = false)
    {
        Telegram Prepare(Telegram frame)
        {
            if (raw || _toolKey is not { } key || frame.Service == Service.Secure) return frame;
            var withSource = new Telegram { Source = _link.Address, Destination = frame.Destination, IsGroup = frame.IsGroup, Priority = frame.Priority, Hops = frame.Hops, Content = frame.Content, Who = frame.Who };
            return DataSecure.Seal(key, withSource, Ring.NextSequence(), isTool: true, isConfidential: true);
        }
        if (IsConnectionless)
        {
            if (!await _link.Send(Prepare(t), cancel)) throw Absent(t);
            return;
        }
        // What is repeated is the same telegram, also when it is secured.
        Telegram? ready = null;
        for (var i = 0; i <= (HasAnswered ? _patience.Repeats : _patience.FirstRepeats); i++)
        {
            if (!_isOpen) throw new BusException($"{Who} closed the connection.");
            TaskCompletionSource<bool> ack;
            lock (_gate) (ack, _last) = (_ack = new(TaskCreationOptions.RunContinuationsAsynchronously), Environment.TickCount64);
            ready ??= raw && t.Kind == TransportKind.NumberedData ? t : Prepare(t.Numbered(_out));
            if (!await _link.Send(ready, cancel) && i > 0) break;
            try
            {
                if (!await ack.Task.WaitAsync(isLast ? TimeSpan.FromSeconds(1) : _patience.Ack, cancel)) continue;
                lock (_gate) _out = _out + 1 & 15;
                return;
            }
            catch (TimeoutException) when (isLast) { return; }
            catch (TimeoutException) { }
        }
        await Hang(cancel);
        throw Absent(t);
    }

    /// <summary>Sends something that needs no answer.</summary>
    public Task Tell(Telegram t, CancellationToken cancel = default) => Tell(t, false, cancel);
    private async Task Tell(Telegram t, bool isLast, CancellationToken cancel)
    {
        await _order.WaitAsync(cancel);
        try
        {
            if (!IsConnectionless) await Connect(cancel);
            if (_toolKey != null && !_isSynced) await SyncNow(cancel);
            await Deliver(t, cancel, isLast);
        }
        finally { _order.Release(); }
    }

    /// <summary>Asks something and waits for the answer.</summary>
    public async Task<Telegram> Ask(Telegram t, Func<Telegram, bool> isAnswer, CancellationToken cancel = default)
    {
        await _order.WaitAsync(cancel);
        try
        {
            if (!IsConnectionless) await Connect(cancel);
            if (_toolKey != null && !_isSynced) await SyncNow(cancel);
            return await AskNow(t, isAnswer, cancel);
        }
        finally { _order.Release(); }
    }

    private Task<Telegram> AskNow(Telegram t, Func<Telegram, bool> isAnswer, CancellationToken cancel) => AskInternal(t, isAnswer, cancel, raw: false);

    private async Task<Telegram> AskInternal(Telegram t, Func<Telegram, bool> isAnswer, CancellationToken cancel, bool raw, string? silent = null)
    {
        var tries = IsConnectionless ? 1 + _patience.Repeats : 1;
        var answer = new TaskCompletionSource<Telegram>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) _asked = (isAnswer, answer);
        try
        {
            while (true)
            {
                await Deliver(t, cancel, raw: raw);
                try { return await answer.Task.WaitAsync(IsConnectionless ? _patience.Ack : _patience.Answer, cancel); }
                catch (TimeoutException) when (--tries > 0) { }
                catch (TimeoutException)
                {
                    // It says nothing to a number that it does not expect: the next time they are told anew.
                    _isSynced = false;
                    throw new BusException($"{Who} {silent ?? $"does not respond to {t.Text}."}");
                }
            }
        }
        finally { lock (_gate) _asked = null; }
    }

    private Task<Telegram> Ask(Service question, int small, byte[] data, Service answer, Func<Telegram, bool>? isAnswer, CancellationToken cancel) =>
        Ask(Telegram.To(Address, question, small, data), t => t.Service == answer && (isAnswer?.Invoke(t) ?? true), cancel);

    // ------------------------------------------------------------ what can be asked

    /// <summary>The mask version: which kind of system it is.</summary>
    public async Task<ushort> Descriptor(CancellationToken cancel = default)
    {
        var a = await Ask(Service.DeviceDescriptorRead, 0, [], Service.DeviceDescriptorResponse, null, cancel);
        return a.Short == 0 && a.Data.Length >= 2 ? BinaryPrimitives.ReadUInt16BigEndian(a.Data) : throw new RefusedException($"{Who} returned no device descriptor.");
    }

    /// <summary>How long telegrams with it may be.</summary>
    public async Task<int> MaxApdu(CancellationToken cancel = default) => Math.Min(MostApdu ?? int.MaxValue, await OwnMaxApdu(cancel));
    private async Task<int> OwnMaxApdu(CancellationToken cancel)
    {
        if (_maxApdu is { } known) return known;
        if (_link.MaxApdu <= 15) return (_maxApdu = 15).Value;
        byte[]? own;
        try { own = await TryProperty(0, 56, 1, 1, cancel); }
        // The first devices know no properties: they take the question and say nothing to it. So they get short telegrams.
        // With a key the silence means something else, and it is told.
        catch (BusException e) when (_toolKey == null && _isOpen && !e.IsNoBus && e is not NotSentException) { own = null; }
        var limit = Math.Min(_link.MaxApdu, own is [var high, var low] ? Math.Max(15, high << 8 | low) : 15);
        return (_maxApdu = _toolKey != null ? Math.Max(15, limit - DataSecure.Overhead) : limit).Value;
    }

    /// <summary>Tells a key to the device.</summary>
    /// <returns>The level of access that it opens.</returns>
    public async Task<int> Authorize(uint key, CancellationToken cancel = default)
    {
        await _order.WaitAsync(cancel);
        try
        {
            Key = null;
            if (!IsConnectionless) await Connect(cancel);
            await Say(key, cancel);
            Key = key;
            return Level;
        }
        finally { _order.Release(); }
    }

    private async Task Say(uint key, CancellationToken cancel)
    {
        var data = new byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(1), key);
        Level = (await AskNow(Telegram.To(Address, Service.AuthorizeRequest, 0, data), t => t.Service == Service.AuthorizeResponse && t.Data.Length >= 1, cancel)).Data[0];
    }

    private static byte[] Where(byte index, byte id, int start, int count) => [index, id, (byte)(count << 4 | start >> 8 & 15), (byte)start];

    /// <summary>One telegram with elements of a property, null when the device does not give them.</summary>
    public async Task<byte[]?> TryProperty(byte index, byte id, int start, int count, CancellationToken cancel = default)
    {
        var a = await Ask(Service.PropertyValueRead, 0, Where(index, id, start, count), Service.PropertyValueResponse, t => t.Data.Length >= 4 && t.Data[0] == index && t.Data[1] == id, cancel);
        return a.Data[2] >> 4 == 0 ? null : a.Data[4..].ToArray();
    }

    /// <summary>Elements of a property, in as many telegrams as it takes. Element 0 is how many there are.</summary>
    public async Task<byte[]> Property(byte index, byte id, int start = 1, int count = 1, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        var refused = $"{Who} returned no value for property {id} of object {index}.";
        // The first tells how long one is.
        var first = await TryProperty(index, id, start, 1, cancel) ?? throw new RefusedException(refused);
        if (count <= 1 || first.Length == 0) return first;
        var most = Math.Clamp((await MaxApdu(cancel) - 5) / first.Length, 1, 15);
        var all = new List<byte>(first);
        for (var at = 1; at < count;)
        {
            var n = Math.Min(most, count - at);
            var part = await TryProperty(index, id, start + at, n, cancel);
            // Some do not give several at a time.
            if (part == null && n > 1) { most = 1; continue; }
            all.AddRange(part ?? throw new RefusedException(refused));
            at += n;
            progress?.Report(at * 100 / count);
        }
        return [.. all];
    }

    /// <summary>How many elements a property has now.</summary>
    public async Task<int> Count(byte index, byte id, CancellationToken cancel = default) =>
        await TryProperty(index, id, 0, 1, cancel) is { Length: > 0 } b ? b.Aggregate(0, (n, x) => n << 8 | x) : 0;

    /// <summary>What a property is. It is asked by its id, or with id 0 by its number in the object.</summary>
    public async Task<PropertyFacts?> Describe(byte index, byte id, byte number, CancellationToken cancel = default)
    {
        // Some answer without the id they were asked for.
        var d = (await Ask(Service.PropertyDescriptionRead, 0, [index, id, number], Service.PropertyDescriptionResponse,
            t => t.Data.Length >= 7 && t.Data[0] == index && (id == 0 ? t.Data[2] == number : t.Data[1] == id || t.Data[1] == 0), cancel)).Data.ToArray();
        var most = (d[4] & 15) << 8 | d[5];
        return most == 0 && (d[3] & 0x3F) == 0 && d[1] == 0 ? null : new(d[0], d[1] == 0 ? id : d[1], d[2], (byte)(d[3] & 0x3F), most, (byte)(d[6] >> 4), (byte)(d[6] & 15), (d[3] & 0x80) != 0);
    }

    /// <summary>The kinds of the interface objects, in their order.</summary>
    public async Task<IReadOnlyList<ushort>> Objects(CancellationToken cancel = default)
    {
        // One that has a list of them tells it in a few telegrams.
        if (await Count(0, 71, cancel) is > 0 and var n && await Property(0, 71, 1, n, null, cancel) is { } list && list.Length >= 2 * n)
            return [.. Enumerable.Range(0, n).Select(i => BinaryPrimitives.ReadUInt16BigEndian(list.AsSpan(i * 2)))];
        var all = new List<ushort>();
        for (var i = 0; i < 255 && await TryProperty((byte)i, 1, 1, 1, cancel) is { Length: >= 2 } kind; i++) all.Add(BinaryPrimitives.ReadUInt16BigEndian(kind));
        return all;
    }

    /// <summary>The place of an object of a kind among all, null when there is none.</summary>
    public async Task<byte?> Locate(ushort kind, int occurrence = 1, CancellationToken cancel = default)
    {
        var at = 0;
        foreach (var (i, o) in (await Objects(cancel)).Index()) if (o == kind && ++at == occurrence) return (byte)i;
        return null;
    }

    // The newer form: the kind of the object, which one of them, and the id, 12 bits each of the last two.
    private static byte[] Where(ushort kind, int occurrence, int id) => [(byte)(kind >> 8), (byte)kind, (byte)(occurrence >> 4), (byte)(occurrence << 4 | id >> 8 & 15), (byte)id];
    private static bool IsSame(Telegram t, byte[] where, int more = 0) => t.Data.Length >= where.Length + more && t.Data.StartsWith(where);

    public async Task<byte[]> PropertyOf(ushort kind, int occurrence, int id, int start = 1, int count = 1, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        var where = Where(kind, occurrence, id);
        var all = new List<byte>();
        for (var at = 0; at < count;)
        {
            var n = all.Count == 0 ? 1 : Math.Clamp((await MaxApdu(cancel) - 9) / Math.Max(1, all.Count / at), 1, count - at);
            var d = (await Ask(Service.PropertyExtValueRead, 0, [.. where, (byte)n, (byte)(start + at >> 8), (byte)(start + at)], Service.PropertyExtValueResponse, t => IsSame(t, where, 3), cancel)).Data.ToArray();
            if (d[5] == 0) throw new RefusedException($"{Who} returned no value for property {id} of object {kind}/{occurrence}.");
            all.AddRange(d[8..]);
            at += n;
            progress?.Report(at * 100 / count);
        }
        return [.. all];
    }

    /// <summary>Memory, in as many telegrams as it takes.</summary>
    public async Task<byte[]> Memory(uint address, int count, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        var all = new byte[count];
        var max = await MaxApdu(cancel);
        for (var at = 0; at < count;)
        {
            var from = address + (uint)at;
            byte[] got;
            if (from > 0xFFFF || HasExtendedMemory)
            {
                var n = Math.Min(Math.Min(max - 5, 250), count - at);
                byte[] place = [(byte)(from >> 16), (byte)(from >> 8), (byte)from];
                var d = (await Ask(Service.MemoryExtRead, 0, [(byte)n, .. place], Service.MemoryExtResponse, t => t.Data.Length >= 4 && t.Data[1..4].SequenceEqual(place), cancel)).Data.ToArray();
                got = d[0] == 0 ? d[4..] : [];
            }
            else
            {
                // Never over the end of what has 16 bits.
                var n = (int)Math.Min(Math.Min(Math.Min(max - 3, 63), count - at), 0x10000 - from);
                byte[] place = [(byte)(from >> 8), (byte)from];
                var a = await Ask(Service.MemoryRead, n, place, Service.MemoryResponse, t => t.Data.Length >= 2 && t.Data[..2].SequenceEqual(place), cancel);
                got = a.Short == 0 ? [] : a.Data[2..].ToArray();
            }
            if (got.Length == 0 || got.Length > count - at) throw new RefusedException($"{Who} returned no valid data for memory at {from:X4}.");
            got.CopyTo(all, at);
            at += got.Length;
            progress?.Report(at * 100 / count);
        }
        return all;
    }

    /// <summary>Memory of the program in the older devices that have it apart.</summary>
    public async Task<byte[]> UserMemory(uint address, int count, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        var all = new byte[count];
        for (var at = 0; at < count;)
        {
            var from = address + (uint)at;
            var n = Math.Min(Math.Min(await MaxApdu(cancel) - 4, 15), count - at);
            byte[] place = [(byte)((from >> 12 & 0xF0) | (uint)n), (byte)(from >> 8), (byte)from];
            var d = (await Ask(Service.UserMemoryRead, 0, place, Service.UserMemoryResponse, t => t.Data.Length >= 3 && t.Data[0] >> 4 == place[0] >> 4 && t.Data[1..3].SequenceEqual(place.AsSpan(1)), cancel)).Data.ToArray();
            if ((d[0] & 15) == 0 || d.Length - 3 is 0 || d.Length - 3 > count - at) throw new RefusedException($"{Who} returned no valid data for user memory at {from:X5}.");
            d.AsSpan(3).CopyTo(all.AsSpan(at));
            at += d.Length - 3;
            progress?.Report(at * 100 / count);
        }
        return all;
    }

    /// <summary>Tables of older couplers, which have their own services.</summary>
    public Task<byte[]> RouterMemory(bool isFilter, ushort address, int count, IProgress<int>? progress = null, CancellationToken cancel = default) => RouterMemory(isFilter, address, count, true, progress, cancel);

    private async Task<byte[]> RouterMemory(bool isFilter, ushort address, int count, bool opens, IProgress<int>? progress, CancellationToken cancel)
    {
        // The table is closed until it is opened, for reading too.
        if (isFilter && opens) await Tell(Telegram.To(Address, Service.RoutingTableOpen), cancel);
        var (question, answer) = isFilter ? (Service.RoutingTableRead, Service.RoutingTableResponse) : (Service.RouterMemoryRead, Service.RouterMemoryResponse);
        var all = new byte[count];
        for (var at = 0; at < count;)
        {
            var from = (ushort)(address + at);
            var n = Math.Min(await MaxApdu(cancel) - 4, count - at);
            byte[] place = [(byte)(from >> 8), (byte)from];
            var d = (await Ask(question, 0, [(byte)n, .. place], answer, t => t.Data.Length >= 3 && t.Data[1..3].SequenceEqual(place), cancel)).Data.ToArray();
            if (d[0] == 0 || d.Length - 3 is 0 || d.Length - 3 > count - at) throw new RefusedException($"{Who} returned no valid data for the {(isFilter ? "filter table" : "router memory")} at {from:X4}.");
            d.AsSpan(3).CopyTo(all.AsSpan(at));
            at += d.Length - 3;
            progress?.Report(at * 100 / count);
        }
        return all;
    }

    /// <summary>The sum of some measurements of a channel of its converter.</summary>
    public async Task<int> Adc(int channel, int count, CancellationToken cancel = default)
    {
        var d = (await Ask(Service.AdcRead, channel, [(byte)count], Service.AdcResponse, t => t.Short == channel && t.Data.Length >= 3, cancel)).Data.ToArray();
        return d[0] == 0 ? throw new RefusedException($"{Who} returned no ADC value for channel {channel}.") : d[1] << 8 | d[2];
    }

    /// <summary>The state of something a device can do.</summary>
    /// <returns>No code when it has no such function.</returns>
    public async Task<(byte? Code, byte[] Data)> FunctionState(byte index, byte id, byte[] data, CancellationToken cancel = default) => Function(await Ask(Service.FunctionPropertyState, 0, [index, id, .. data], Service.FunctionPropertyResponse, t => IsSame(t, [index, id]), cancel), 2);
    public async Task<(byte? Code, byte[] Data)> FunctionState(ushort kind, int occurrence, int id, byte[] data, CancellationToken cancel = default) =>
        Function(await Ask(Service.FunctionPropertyExtState, 0, [.. Where(kind, occurrence, id), .. data], Service.FunctionPropertyExtResponse, t => IsSame(t, Where(kind, occurrence, id)), cancel), 5);

    private static (byte?, byte[]) Function(Telegram t, int at) => t.Data.Length <= at ? (null, []) : (t.Data[at], t.Data[(at + 1)..].ToArray());

    // ------------------------------------------------------------ what changes something

    public async Task<(byte? Code, byte[] Data)> Function(byte index, byte id, byte[] data, CancellationToken cancel = default) => Function(await Ask(Service.FunctionPropertyCommand, 0, [index, id, .. data], Service.FunctionPropertyResponse, t => IsSame(t, [index, id]), cancel), 2);
    public async Task<(byte? Code, byte[] Data)> Function(ushort kind, int occurrence, int id, byte[] data, CancellationToken cancel = default) =>
        Function(await Ask(Service.FunctionPropertyExtCommand, 0, [.. Where(kind, occurrence, id), .. data], Service.FunctionPropertyExtResponse, t => IsSame(t, Where(kind, occurrence, id)), cancel), 5);

    /// <returns>What the device has then: it may be something else for what controls it.</returns>
    public async Task<byte[]> WriteProperty(byte index, byte id, int start, int count, byte[] data, CancellationToken cancel = default)
    {
        var a = await Ask(Service.PropertyValueWrite, 0, [.. Where(index, id, start, count), .. data], Service.PropertyValueResponse, t => t.Data.Length >= 4 && t.Data[0] == index && t.Data[1] == id, cancel);
        return a.Data[2] >> 4 == 0 ? throw new RefusedException($"{Who} did not accept the value for property {id} of object {index}.") : a.Data[4..].ToArray();
    }

    public async Task WritePropertyOf(ushort kind, int occurrence, int id, int start, int count, byte[] data, CancellationToken cancel = default)
    {
        var where = Where(kind, occurrence, id);
        var d = (await Ask(Service.PropertyExtValueWriteConfirmed, 0, [.. where, (byte)count, (byte)(start >> 8), (byte)start, .. data], Service.PropertyExtValueWriteResponse, t => IsSame(t, where, 4), cancel)).Data.ToArray();
        if (d[8] >= 0x80) throw new RefusedException($"{Who} did not accept the value for property {id} of object {kind}/{occurrence} (error {d[8]:X2}).");
    }

    /// <summary>How many bytes of the same kind in a row cost less time in a telegram than another telegram without them.</summary>
    private const int Few = 40;

    /// <summary>Writes memory that the device has filled itself before: only what is something else there.</summary>
    /// <param name="fill">What it has put everywhere.</param>
    public async Task WriteFilled(uint address, byte[] data, byte fill, bool isChecked, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        var max = await MaxApdu(cancel);
        for (var at = 0; at < data.Length; at++)
        {
            if (data[at] == fill) continue;
            var (from, last) = (address + (uint)at, at);
            var end = Math.Min(data.Length, at + MostAt(from, max));
            for (var i = at + 1; i < end && i - last - 1 <= Few; i++) if (data[i] != fill) last = i;
            await WriteMemory(from, data[at..(last + 1)], isChecked, null, cancel);
            at = last;
            progress?.Report((at + 1) * 100 / data.Length);
        }
    }

    /// <summary>How many bytes of memory go into one telegram. From where they are too far for two bytes of an address there is another service.</summary>
    private int MostAt(uint from, int max) => IsExtended(from) ? Math.Min(max - 5, 250) : (int)Math.Min(Math.Min(max - 3, 63), 0x10000 - from);
    private bool IsExtended(uint from) => from > 0xFFFF || HasExtendedMemory;

    /// <summary>Writes memory and, when told so, makes sure that the device has it: it is read again when the device has not confirmed it by itself.</summary>
    public async Task WriteMemory(uint address, byte[] data, bool isChecked, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        var max = await MaxApdu(cancel);
        for (var at = 0; at < data.Length;)
        {
            var from = address + (uint)at;
            var part = data.AsSpan(at, Math.Min(MostAt(from, max), data.Length - at)).ToArray();
            var isSame = false;
            if (IsExtended(from))
            {
                byte[] place = [(byte)(from >> 16), (byte)(from >> 8), (byte)from];
                var d = (await Ask(Service.MemoryExtWrite, 0, [(byte)part.Length, .. place, .. part], Service.MemoryExtWriteResponse, t => t.Data.Length >= 4 && t.Data[1..4].SequenceEqual(place), cancel)).Data.ToArray();
                if (d[0] >= 0x80) throw new RefusedException($"{Who} did not accept the data for memory at {from:X6} (error {d[0]:X2}).");
                // 0 says that it is written, and 1 the same with a checksum. To read all of it again takes as long as to write it.
                isSame = d[0] <= 1;
            }
            else
            {
                byte[] place = [(byte)(from >> 8), (byte)from];
                var write = Telegram.To(Address, Service.MemoryWrite, part.Length, [.. place, .. part]);
                // It tells it also when nobody wants to know, and the next question must not meet that on the way.
                if (IsVerifying)
                {
                    try { isSame = (await Ask(write, t => t.Service == Service.MemoryResponse && t.Data.Length >= 2 && t.Data[..2].SequenceEqual(place), cancel)).Data[2..].SequenceEqual(part); }
                    // It has not said it after all; then it is asked.
                    catch (BusException e) when (!e.IsNoBus && _isOpen) { IsVerifying = false; }
                }
                else await Tell(write, cancel);
            }
            if (isChecked && !isSame && !(await Memory(from, part.Length, null, cancel)).AsSpan().SequenceEqual(part)) throw new BusException($"Verification failed: memory of {Who} at {from:X4} differs from the data written.");
            at += part.Length;
            progress?.Report(at * 100 / data.Length);
        }
    }

    /// <summary>Asks the device to tell after each writing what it has then, so that nobody has to ask for it; or no longer to.</summary>
    public async Task Verify(bool does, CancellationToken cancel = default)
    {
        const byte deviceControl = 14, verify = 4;
        if (does == IsVerifying || _alwaysVerifies || await TryProperty(0, deviceControl, 1, 1, cancel) is not [var now]) return;
        if (does && (now & verify) != 0) { (IsVerifying, _alwaysVerifies) = (true, true); return; }
        IsVerifying = await WriteProperty(0, deviceControl, 1, 1, [(byte)(does ? now | verify : now & ~verify)], cancel) is [var then] && (then & verify) != 0;
    }

    /// <summary>Writes the memory of the program in the devices that have it apart.</summary>
    public async Task WriteUserMemory(uint address, byte[] data, bool isChecked, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        for (var at = 0; at < data.Length;)
        {
            var from = address + (uint)at;
            var part = data.AsSpan(at, Math.Min(Math.Min(await MaxApdu(cancel) - 4, 15), data.Length - at)).ToArray();
            await Tell(Telegram.To(Address, Service.UserMemoryWrite, 0, [(byte)((from >> 12 & 0xF0) | (uint)part.Length), (byte)(from >> 8), (byte)from, .. part]), cancel);
            if (isChecked && !(await UserMemory(from, part.Length, null, cancel)).AsSpan().SequenceEqual(part)) throw new BusException($"Verification failed: user memory of {Who} at {from:X5} differs from the data written.");
            at += part.Length;
            progress?.Report(at * 100 / data.Length);
        }
    }

    /// <summary>Writes the filter table or slave memory of a line coupler using KNX routing table/memory services.</summary>
    public async Task WriteRouterMemory(bool isFilter, ushort address, byte[] data, bool isChecked = true, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        if (isFilter) await Tell(Telegram.To(Address, Service.RoutingTableOpen), cancel);
        var service = isFilter ? Service.RoutingTableWrite : Service.RouterMemoryWrite;
        for (var at = 0; at < data.Length;)
        {
            var from = (ushort)(address + at);
            var n = Math.Min(Math.Min(await MaxApdu(cancel) - 4, 63), data.Length - at);
            var part = data.AsSpan(at, n).ToArray();
            await Tell(Telegram.To(Address, service, 0, [(byte)n, (byte)(from >> 8), (byte)from, .. part]), cancel);
            if (isChecked && !(await RouterMemory(isFilter, from, n, false, null, cancel)).AsSpan().SequenceEqual(part))
                throw new BusException($"Verification failed: {(isFilter ? "filter table" : "router memory")} of {Who} at {from:X4} differs from the data written.");
            at += n;
            progress?.Report(at * 100 / data.Length);
        }
    }

    /// <summary>Changes the key that opens a level.</summary>
    public async Task SetKey(int level, uint key, CancellationToken cancel = default)
    {
        var data = new byte[5];
        data[0] = (byte)level;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(1), key);
        if ((await Ask(Service.KeyWrite, 0, data, Service.KeyResponse, t => t.Data.Length >= 1, cancel)).Data[0] != level) throw new RefusedException($"{Who} refused the key for access level {level}.");
    }

    public async Task Restart(CancellationToken cancel = default)
    {
        (IsVerifying, _alwaysVerifies) = (false, false);
        await Tell(Telegram.To(Address, Service.Restart), true, cancel);
        _link.NoteStart(Address, _link.StartTime);
        lock (_gate) _isOpen = false;
    }

    /// <summary>What takes all out of a device, its address too: "Factory Reset" (KNX Management Procedures, table 4).</summary>
    public const byte FactoryReset = 2;
    /// <summary>Takes nothing out of it: it is only a restart that the device confirms.</summary>
    public const byte ConfirmedRestart = 1;

    /// <summary>Puts it back to what it was when it was made, or a part of that.</summary>
    /// <returns>How long it will take at most.</returns>
    public async Task<TimeSpan> Reset(byte what, byte channel, CancellationToken cancel = default)
    {
        var a = await Ask(Service.Restart, 1, [what, channel], Service.Restart, t => (t.Short & 0x20) != 0, cancel);
        // It starts again now, and knows nothing of a connection then.
        (IsVerifying, _alwaysVerifies) = (false, false);
        await Close();
        if (a.Data.Length >= 1 && a.Data[0] != 0) throw new RefusedException($"{Who} refused the reset (error {a.Data[0]:X2}).");
        var time = a.Data.Length >= 3 ? TimeSpan.FromSeconds(a.Data[1] << 8 | a.Data[2]) : TimeSpan.Zero;
        // Nobody waits for hours when that is nonsense.
        _link.NoteStart(Address, time > MostToStart ? MostToStart : time < LeastToStart ? LeastToStart : time);
        return time;
    }

    /// <summary>So long a device gets after a reset, whatever it says of the time that it needs.</summary>
    private static readonly TimeSpan LeastToStart = TimeSpan.FromSeconds(1), MostToStart = TimeSpan.FromSeconds(30);
}
