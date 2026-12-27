using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace SixSeven.Bus.Tests;

/// <summary>A device that is only here in the tests.</summary>
internal sealed class VirtualDevice(ushort address)
{
    /// <summary>It acknowledges what it hears, and says nothing: its program hangs.</summary>
    public bool IsMute { get; init; }
    /// <summary>It knows no properties, as the first devices: it acknowledges the question and says nothing to it.</summary>
    public bool HasNoProperties { get; init; }
    public ushort Address { get; private set; } = address;
    public ushort Mask { get; init; } = 0x07B0;
    public byte[] Memory { get; } = new byte[0x10000];
    public byte[] UserMemory { get; } = new byte[0x100000];
    public byte[] FilterMemory { get; } = new byte[0x10000];
    public byte[] SlaveMemory { get; } = new byte[0x10000];
    public bool FilterTableOpened { get; private set; }
    public Dictionary<(byte Object, byte Id), (byte Type, int Size, byte[] Data)> Properties { get; } = [];
    public Dictionary<ushort, byte[]> Groups { get; } = [];
    public Dictionary<ushort, byte[]> GroupKeys { get; } = [];
    public byte[]? ToolKey { get; set; }
    /// <summary>With the security mode off it takes plain telegrams too, except for what is of its security.</summary>
    public bool IsSecured { get; set; } = true;
    /// <summary>It is secured, and tells its mask to everybody all the same.</summary>
    public bool TellsItsMask { get; init; }
    /// <summary>The security object, by its properties: how long one element is, and all of them.</summary>
    public Dictionary<int, (int Size, byte[] Data)> Security { get; } = new() { [5] = (1, [0]), [53] = (18, []), [54] = (8, []), [56] = (16, []), [59] = (6, []), [61] = (1, []) };
    /// <summary>The load states that its security object has gone through.</summary>
    public List<byte> SecurityStates { get; } = [];
    /// <summary>The last number of its own that it has used.</summary>
    public ulong LastSequence => _secOut;
    /// <summary>The last number of the tool that it has accepted.</summary>
    public ulong LastToolSequence => _secIn;
    /// <summary>When set, the device is a PL110 (2 bytes) or RF (6 bytes) device answering DomainAddressSelectiveRead.</summary>
    public byte[]? DomainAddress { get; set; }
    public bool IsProgramming { get; set; }
    public uint? Key { get; init; }
    /// <summary>What it says when it has taken something with the services for memory beyond 64 KB.</summary>
    public byte TakenCode { get; set; }
    /// <summary>How many telegrams it says nothing to, as if they were lost.</summary>
    public int Deaf { get; set; }
    /// <summary>How many it hears before that. A device that does not even answer the first one is taken for absent.</summary>
    public int Hears { get; set; }
    public int Connections { get; private set; }
    public int Restarts { get; private set; }
    /// <summary>What it was asked to put back to what it was when it was made, and in which channel.</summary>
    public (int What, int Channel) LastReset { get; private set; }
    /// <summary>How long it says that takes, in seconds.</summary>
    public byte ResetTime { get; set; } = 5;
    /// <summary>How long it takes to start again, in milliseconds. Until then it hears nothing.</summary>
    public int StartTime { get; set; }
    /// <summary>How long it hears nothing when a connection is closed, in milliseconds. Some only write down then what they were told.</summary>
    public int RestTime { get; set; }
    public bool IsStarting => Environment.TickCount64 < _awake;
    private long _awake;
    /// <summary>How long it takes until it takes an address after its programming mode was turned on from afar, in milliseconds. It says at once that it is in it.</summary>
    public int ProgrammingTime { get; set; }
    private long _programmable;
    /// <summary>It is no longer in programming mode when it has got its address.</summary>
    public bool IsProgrammedOnce { get; set; }
    /// <summary>In programming mode it takes any address but 15.15.255, which it gets only by its serial number.</summary>
    public bool KeepsAnAddress { get; set; }
    /// <summary>It tells its serial number, but does not hear what is said to that number.</summary>
    public bool IgnoresItsSerial { get; set; }
    /// <summary>The next thing for a load state machine ends in an error.</summary>
    public bool IsBroken { get; set; }
    /// <summary>It puts what is loaded next somewhere else than before.</summary>
    public bool IsMoving { get; set; }
    /// <summary>What it can do: the code and the data that it answers with.</summary>
    public Dictionary<(byte Object, byte Id), Func<byte[], byte[]>> Functions { get; } = [];
    /// <summary>What it answers when it is only asked about a function, where that is something else.</summary>
    public Dictionary<(byte Object, byte Id), Func<byte[], byte[]>> FunctionStates { get; } = [];

    private ushort? _peer;
    private int _in, _out, _level = 15;
    /// <summary>The level of access of everybody who does not know its key. It is the last one that it has, and some have only four.</summary>
    public int LastLevel { get; init; } = 15;
    /// <summary>The key is only for those who write.</summary>
    public bool IsReadable { get; init; }
    private ulong _secOut = 10, _secIn;
    private long _synced = -10_000;

    /// <summary>Tells the numbers to whom has the key, but not twice within a second.</summary>
    private Telegram? Sync(byte[] key, Telegram t, int? outSeq)
    {
        if (Environment.TickCount64 - _synced < 1000 || !DataSecure.TryOpenSyncRequest(key, t, out var next, out var serial, out var challenge, out var scf) || !scf.IsTool) return null;
        if (serial.Any(b => b != 0) ? !(Properties.TryGetValue((0, 11), out var own) && own.Data.SequenceEqual(serial)) : t.IsGroup) return null;
        _synced = Environment.TickCount64;
        if (next > 0) _secIn = Math.Max(_secIn, next - 1);
        return DataSecure.MakeSyncResponse(key, Address, t.IsGroup ? (ushort)0 : t.Source, t.IsGroup, _secOut + 1, _secIn + 1, challenge, RandomNumberGenerator.GetBytes(6), numberedSequence: outSeq);
    }

    /// <summary>Whether the load state of its security object can only be written as a property.</summary>
    public bool OnlyProperties { get; set; }

    private byte Load(byte what)
    {
        var state = (what, Security[5].Data[0]) switch { (4, _) => (byte)0, (1, _) => (byte)2, (2, 2) => (byte)1, _ => (byte)3 };
        Security[5] = (1, [state]);
        SecurityStates.Add(state);
        return state;
    }

    /// <summary>What secure routing needs; null for a device that does not know it.</summary>
    public (byte[] Key, byte Version)? SecureRouting { get; set; }

    /// <summary>The key can only be written, and both only with the tool key.</summary>
    private Telegram AnswerIpSecurity(Telegram t, byte[] d, bool isTool)
    {
        Telegram Say(Service s, params byte[] data) => Telegram.To(t.Source, s, 0, [.. d[..5], .. data]);
        if (t.Service == Service.PropertyExtValueWriteConfirmed)
        {
            var isTaken = isTool && d[4] == 91 && d.Length == 24 && SecureRouting != null;
            if (isTaken) SecureRouting = (d[8..], SecureRouting!.Value.Version);
            return Say(Service.PropertyExtValueWriteResponse, d[5], d[6], d[7], (byte)(isTaken ? 0 : 0xFC));
        }
        if (t.Service == Service.PropertyExtValueRead) return Say(Service.PropertyExtValueResponse, 0, d[6], d[7]);
        if (d[4] != 94 || !isTool || SecureRouting is not { } now) return Say(Service.FunctionPropertyExtResponse, 0xFC, 0);
        if (t.Service == Service.FunctionPropertyExtState && d[5..] is [0, 0, 5]) return Say(Service.FunctionPropertyExtResponse, 0, 0, 5, now.Version);
        if (t.Service != Service.FunctionPropertyExtCommand || d[5..] is not [0, 0, 5, <= 1 and var version]) return Say(Service.FunctionPropertyExtResponse, 0xF8, 0);
        SecureRouting = (now.Key, version);
        return Say(Service.FunctionPropertyExtResponse, 0, 0);
    }

    /// <summary>The newer services for properties, by the kind of the object. Only the security object is here, and what secures routing.</summary>
    private Telegram? AnswerSecurity(Telegram t, bool isTool)
    {
        var d = t.Data.ToArray();
        if (d.Length >= 5 && d[..4] is [0, 11, 0, 0x10]) return AnswerIpSecurity(t, d, isTool);
        if (d.Length < 5 || d[..4] is not [0, 17, 0, 0x10]) return null;
        Telegram Say(Service s, params byte[] data) => Telegram.To(t.Source, s, 0, [.. d[..5], .. data]);
        switch (t.Service)
        {
            case Service.FunctionPropertyExtState when d[4] == 51: return Say(Service.FunctionPropertyExtResponse, 0, 0, (byte)(IsSecured ? 1 : 0));
            case Service.FunctionPropertyExtState when d[4] == 5 && isTool: return Say(Service.FunctionPropertyExtResponse, 0, Security[5].Data[0]);
            case Service.FunctionPropertyExtCommand when d[4] == 5 && isTool && d.Length == 15 && !OnlyProperties: return Say(Service.FunctionPropertyExtResponse, 0, Load(d[5]));
            case Service.FunctionPropertyExtCommand when d[4] == 5: return Say(Service.FunctionPropertyExtResponse, 0xFE);
            case Service.FunctionPropertyExtCommand when d[4] == 51:
                if (!isTool || d[5..] is not [0, 0, var on]) return Say(Service.FunctionPropertyExtResponse, 0xFC, 0);
                IsSecured = on == 1;
                return Say(Service.FunctionPropertyExtResponse, 0, 0);
        }
        if (d.Length < 8) return null;
        var (count, start) = (d[5], d[6] << 8 | d[7]);
        var isKnown = isTool && Security.TryGetValue(d[4], out _);
        if (t.Service == Service.PropertyExtValueRead) return isKnown && d[4] != 56 ? Say(Service.PropertyExtValueResponse, [.. d[5..8], .. Security[d[4]].Data]) : Say(Service.PropertyExtValueResponse, 0, d[6], d[7]);
        if (t.Service != Service.PropertyExtValueWriteConfirmed) return null;
        Telegram Done(byte code) => Say(Service.PropertyExtValueWriteResponse, d[5], d[6], d[7], code);
        if (!isKnown) return Done(0xFC);
        var (size, now) = Security[d[4]];
        var value = d[8..];
        switch (d[4])
        {
            case 5:
                Load(value[0]);
                return Done(0);
            case 56: ToolKey = value; return Done(0);
            case 59: _secOut = value.Aggregate(0UL, (n, b) => n << 8 | b) - 1; return Done(0);
        }
        // Tables are taken only while it is loaded.
        if (Security[5].Data[0] != 2) return Done(0xF9);
        if (start == 0) { Security[d[4]] = (size, []); return Done(0); }
        if (value.Length != count * size || now.Length != (start - 1) * size) return Done(0xF8);
        Security[d[4]] = (size, [.. now, .. value]);
        return Done(0);
    }

    /// <summary>Makes it one that can be loaded, with nothing in it.</summary>
    public VirtualDevice Empty(params byte[] serial)
    {
        Set(0, 11, 22, 6, serial);
        Set(0, 12, 4, 2, serial[0], serial[1]);
        Set(0, 14, 5, 1, 0);
        Set(0, 54, 2, 1, 0);
        for (byte i = 1; i <= 4; i++)
        {
            Set(i, 5, 2, 1, 0);
            Set(i, 7, 9, 4, 0, 0, 0, 0);
            Set(i, 13, 17, 5, 0, 0, 0, 0, 0);
            Set(i, 27, 25, 8, 0, 0, 0, 0, 0, 0, 0, 0);
        }
        return this;
    }

    /// <summary>What is loaded for an object.</summary>
    public Span<byte> Loaded(byte index, int size) => Memory.AsSpan(Place(index), size);
    private int Place(byte index) => Properties.TryGetValue((index, 7), out var p) ? p.Data[2] << 8 | p.Data[3] : 0;

    /// <summary>How long it takes to unload something and to complete it, in milliseconds.</summary>
    public int Slowness { get; set; }

    /// <summary>What a load state machine is told: the event, and for more the type, the size, whether it is cleared, and with what.</summary>
    private void Tell(byte index, byte[] d)
    {
        var (state, at) = (Properties[(index, 5)].Data, Properties[(index, 7)].Data);
        if (IsBroken) { state[0] = 3; IsBroken = false; return; }
        switch (d[0])
        {
            case 1: state[0] = 2; break;
            // One that is loaded already stays so.
            case 2: state[0] = (byte)(state[0] is 1 or 2 ? 1 : 3); break;
            case 3 when d[1] == 0x0B && state[0] == 2:
                at[2] = (byte)(index * 0x10 + (IsMoving ? 8 : 0));
                if (d[6] != 0) Memory.AsSpan(Place(index), d[4] << 8 | d[5]).Fill(d[7]);
                break;
            // Room at an address, where the program begins and the like: BCU 2 is told so.
            case 3 when state[0] == 2: break;
            case 4: (state[0], at[2]) = (0, 0); break;
            default: state[0] = 3; break;
        }
        if (Slowness == 0 || d[0] is not (2 or 4) || state[0] == 3) return;
        // Until then it says that it is unloading, or completing.
        var then = state[0];
        state[0] = (byte)(d[0] == 2 ? 5 : 4);
        _ = Task.Delay(Slowness).ContinueWith(_ => state[0] = then, TaskScheduler.Default);
    }

    public void Set(byte index, byte id, byte type, int size, params byte[] data) => Properties[(index, id)] = (type, size, data);

    public IEnumerable<Telegram> Hear(Telegram t)
    {
        if (IsStarting) yield break;
        if (t.IsGroup && t.Destination == 0 && ToolKey is { } toolKey)
        {
            if (Sync(toolKey, t, null) is { } numbers) { yield return numbers; yield break; }
            if (DataSecure.Open(toolKey, t, out var scf, out var number) is { } opened && scf.IsTool && number > _secIn) (t, _secIn) = (opened, number);
            // Once it is secured nobody gives it another address without the key.
            else if (IsSecured && t.Service is Service.IndividualAddressWrite or Service.IndividualAddressSerialNumberWrite) yield break;
        }
        if (t.IsGroup && IsProgramming && t.Service == Service.SystemNetworkParameterRead && t.Data is [0, 0, 0, 0xB0, 1] && Properties.TryGetValue((0, 11), out var mine))
            yield return From(Telegram.ToAll(Service.SystemNetworkParameterResponse, [.. t.Data, .. mine.Data]));
        if (t.IsGroup)
        {
            if (GroupKeys.TryGetValue(t.Destination, out var gk))
            {
                if (t.Service != Service.Secure || DataSecure.Open(gk, t, out _, out var seq) is not { } plain || seq <= _secIn) yield break;
                _secIn = seq;
                if (plain.Service == Service.GroupValueRead && Groups.TryGetValue(plain.Destination, out var sv))
                    yield return DataSecure.Seal(gk, From(Telegram.ToGroup(Service.GroupValueResponse, plain.Destination, sv, sv.Length == 1 && sv[0] < 64)), ++_secOut, isTool: false);
                if (plain.Service == Service.GroupValueWrite && Groups.ContainsKey(plain.Destination)) Groups[plain.Destination] = plain.Value!;
                yield break;
            }
            if (t.Service == Service.GroupValueRead && Groups.TryGetValue(t.Destination, out var v)) yield return From(Telegram.ToGroup(Service.GroupValueResponse, t.Destination, v, v.Length == 1 && v[0] < 64));
            if (t.Service == Service.GroupValueWrite && Groups.ContainsKey(t.Destination)) Groups[t.Destination] = t.Value!;
            if (t.Service == Service.IndividualAddressRead && IsProgramming) yield return From(Telegram.ToAll(Service.IndividualAddressResponse));
            if (t.Service == Service.IndividualAddressWrite && IsProgramming && Environment.TickCount64 >= _programmable && !(KeepsAnAddress && t.Data is [0xFF, 0xFF])) (Address, IsProgramming) = ((ushort)(t.Data[0] << 8 | t.Data[1]), !IsProgrammedOnce);
            var isMeant = !IgnoresItsSerial && t.Service is Service.IndividualAddressSerialNumberRead or Service.IndividualAddressSerialNumberWrite && Properties.TryGetValue((0, 11), out var serial) && t.Data.StartsWith(serial.Data);
            if (isMeant && t.Service == Service.IndividualAddressSerialNumberWrite) Address = (ushort)(t.Data[6] << 8 | t.Data[7]);
            else if (isMeant) yield return From(Telegram.ToAll(Service.IndividualAddressSerialNumberResponse, [.. t.Data[..6], 0, 0, 0, 0]));
            // It has the serial number that is asked for with the operand 1.
            if (t.Service == Service.NetworkParameterRead && Properties.ContainsKey((0, t.Data[2]))) yield return From(Telegram.ToAll(Service.NetworkParameterResponse, [.. t.Data, (byte)Address]));
            if (t.Service == Service.DomainAddressSelectiveRead && DomainAddress is { Length: 2 or 6 } dom)
            {
                var matchesPl = dom.Length == 2 && t.Data.Length == 5 && t.Data[..2].SequenceEqual(dom);
                var matchesRf = dom.Length == 6 && t.Data.Length == 10 && t.Data[0] == 0 && t.Data[1..7].SequenceEqual(dom);
                if (matchesPl || matchesRf)
                {
                    var off = matchesRf ? 7 : 2;
                    var start = (ushort)(t.Data[off] << 8 | t.Data[off + 1]);
                    var range = t.Data[off + 2];
                    if (Address >= start && Address <= start + range)
                        yield return From(Telegram.ToAll(Service.DomainAddressResponse, dom));
                }
            }
            yield break;
        }
        if (t.Destination != Address) yield break;
        if (Deaf > 0 && t.Kind == TransportKind.NumberedData && Hears-- <= 0) { (Hears, Deaf) = (0, Deaf - 1); yield break; }
        switch (t.Kind)
        {
            case TransportKind.Connect: (_peer, _in, _out, _level) = (t.Source, 0, 0, Key == null ? 0 : LastLevel); Connections++; break;
            case TransportKind.Disconnect: _peer = null; if (RestTime > 0) _awake = Environment.TickCount64 + RestTime; break;
            case TransportKind.NumberedData when _peer == t.Source:
                yield return From(Telegram.Control(t.Source, TransportKind.Ack, t.Sequence));
                if (t.Sequence != _in) break;
                _in = _in + 1 & 15;
                if (HandleIndividual(t, _out) is { } a) { yield return a; _out = _out + 1 & 15; }
                break;
            case TransportKind.Data: if (HandleIndividual(t, null) is { } b) yield return b; break;
        }
    }

    private Telegram? HandleIndividual(Telegram t, int? outSeq)
    {
        if (ToolKey is { } key)
        {
            if (t.Service != Service.Secure) return IsSecured && !(TellsItsMask && t.Service == Service.DeviceDescriptorRead) ? null : (AnswerSecurity(t, false) ?? Answer(t)) is { } open ? From(outSeq is { } openSeq ? open.Numbered(openSeq) : open) : null;
            if (Sync(key, t, outSeq) is { } numbers) return numbers;
            if (DataSecure.Open(key, t, out _, out var seq) is not { } plain || seq <= _secIn) return null;
            _secIn = seq;
            if ((AnswerSecurity(plain, true) ?? Answer(plain)) is not { } reply) return null;
            var framed = outSeq is { } secSeq ? From(reply.Numbered(secSeq)) : From(reply);
            // A new key and a new number of its own count at once.
            return DataSecure.Seal(ToolKey ?? key, framed, ++_secOut, isTool: true, isConfidential: true);
        }
        return Answer(t) is { } r ? From(outSeq is { } plainSeq ? r.Numbered(plainSeq) : r) : null;
    }

    private Telegram From(Telegram t) => new() { Source = Address, Destination = t.Destination, IsGroup = t.IsGroup, Priority = t.Priority, Content = t.Content };

    private Telegram? Answer(Telegram t)
    {
        var d = t.Data.ToArray();
        Telegram Say(Service s, int small, params byte[] data) => Telegram.To(t.Source, s, small, data);
        switch (t.Service)
        {
            case Service.PropertyValueRead or Service.PropertyValueWrite or Service.PropertyDescriptionRead when HasNoProperties: return null;
            case Service.DeviceDescriptorRead: return Say(Service.DeviceDescriptorResponse, 0, (byte)(Mask >> 8), (byte)Mask);
            case Service.AuthorizeRequest:
                _level = Key == null || BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(1)) == Key ? 0 : LastLevel;
                return Say(Service.AuthorizeResponse, 0, (byte)_level);
            case Service.MemoryRead:
                var at = d[0] << 8 | d[1];
                return Key != null && _level > 0 && !IsReadable ? Say(Service.MemoryResponse, 0, d) : Say(Service.MemoryResponse, t.Short, [.. d, .. Memory.AsSpan(at, t.Short)]);
            case Service.MemoryExtRead: return Say(Service.MemoryExtResponse, 0, [0, .. d[1..4], .. Memory.AsSpan(d[1] << 16 | d[2] << 8 | d[3], d[0])]);
            case Service.MemoryExtWrite:
                d.AsSpan(4).CopyTo(Memory.AsSpan(d[1] << 16 | d[2] << 8 | d[3]));
                return Say(Service.MemoryExtWriteResponse, 0, [TakenCode, .. d[1..4]]);
            case Service.UserMemoryRead: return Say(Service.UserMemoryResponse, 0, [.. d, .. UserMemory.AsSpan((d[0] & 0xF0) << 12 | d[1] << 8 | d[2], d[0] & 15)]);
            case Service.UserMemoryWrite: d.AsSpan(3).CopyTo(UserMemory.AsSpan((d[0] & 0xF0) << 12 | d[1] << 8 | d[2])); return null;
            case Service.FunctionPropertyState when FunctionStates.TryGetValue((d[0], d[1]), out var asked): return Say(Service.FunctionPropertyResponse, 0, [d[0], d[1], .. asked(d[2..])]);
            case Service.FunctionPropertyCommand or Service.FunctionPropertyState: return Say(Service.FunctionPropertyResponse, 0, [d[0], d[1], .. Functions.TryGetValue((d[0], d[1]), out var f) ? f(d[2..]) : []]);
            case Service.Restart:
                if ((t.Short & 1) != 0) LastReset = (d[0], d[1]);
                Restarts++;
                (_peer, IsProgramming, _awake) = (null, false, Environment.TickCount64 + StartTime);
                if (Properties.TryGetValue((0, 54), out var mode)) mode.Data[0] = 0;
                // Nor does it verify any more.
                if (Properties.TryGetValue((0, 14), out var usual)) usual.Data[0] &= 0xFB;
                return (t.Short & 1) != 0 ? Say(Service.Restart, 0x21, 0, 0, ResetTime) : null;
            case Service.MemoryWrite:
                d.AsSpan(2).CopyTo(Memory.AsSpan(d[0] << 8 | d[1]));
                // The machines of BIM M112: which one and what is in one byte, and its state is elsewhere.
                if (Mask >> 8 == 7 && Mask != 0x07B0 && d is [1, 4, var told, ..]) Memory[0xB6EA + (told >> 4) - 1] = (byte)((told & 15) switch { 4 => 0, 2 => 1, _ => 2 });
                // In the mode that verifies it tells what it has now.
                return Properties.TryGetValue((0, 14), out var control) && (control.Data[0] & 4) != 0 ? Say(Service.MemoryResponse, t.Short, d) : null;
            case Service.PropertyValueRead:
                var (count, start) = (d[2] >> 4, (d[2] & 15) << 8 | d[3]);
                if (!Properties.TryGetValue((d[0], d[1]), out var p) || (start + count - 1) * p.Size > p.Data.Length) return Say(Service.PropertyValueResponse, 0, d[0], d[1], (byte)(d[2] & 15), d[3]);
                var n = p.Data.Length / p.Size;
                return Say(Service.PropertyValueResponse, 0, [.. d, .. start == 0 ? [(byte)(n >> 8), (byte)n] : p.Data.AsSpan((start - 1) * p.Size, count * p.Size)]);
            case Service.PropertyValueWrite:
                if (!Properties.TryGetValue((d[0], d[1]), out var w)) return Say(Service.PropertyValueResponse, 0, d[0], d[1], 0, d[3]);
                if (d[1] == 5 && d.Length == 14) { Tell(d[0], d[4..]); return Say(Service.PropertyValueResponse, 0, [.. d[..4], w.Data[0]]); }
                // It takes nothing of what is longer than the elements that are told.
                if (d.Length - 4 > (d[2] >> 4) * w.Size) return Say(Service.PropertyValueResponse, 0, d[0], d[1], 0, d[3]);
                d.AsSpan(4).CopyTo(w.Data.AsSpan((d[3] - 1) * w.Size));
                if ((d[0], d[1]) == (0, 54)) (IsProgramming, _programmable) = ((d[4] & 1) != 0, Environment.TickCount64 + ProgrammingTime);
                return Say(Service.PropertyValueResponse, 0, d);
            case Service.RoutingTableOpen:
                FilterTableOpened = true;
                return null;
            case Service.RoutingTableRead or Service.RoutingTableWrite when !FilterTableOpened: return null;
            case Service.RoutingTableRead:
                return Say(Service.RoutingTableResponse, 0, [d[0], d[1], d[2], .. FilterMemory.AsSpan(d[1] << 8 | d[2], d[0])]);
            case Service.RoutingTableWrite:
                d.AsSpan(3).CopyTo(FilterMemory.AsSpan(d[1] << 8 | d[2]));
                return null;
            case Service.RouterMemoryRead:
                return Say(Service.RouterMemoryResponse, 0, [d[0], d[1], d[2], .. SlaveMemory.AsSpan(d[1] << 8 | d[2], d[0])]);
            case Service.RouterMemoryWrite:
                d.AsSpan(3).CopyTo(SlaveMemory.AsSpan(d[1] << 8 | d[2]));
                return null;
            case Service.PropertyDescriptionRead:
                var all = Properties.Where(x => x.Key.Object == d[0]).Select(x => (x.Key.Id, x.Value.Type, Most: x.Value.Data.Length / x.Value.Size)).ToList();
                var i = d[1] != 0 ? all.FindIndex(x => x.Id == d[1]) : d[2];
                return i < 0 || i >= all.Count ? Say(Service.PropertyDescriptionResponse, 0, d[0], d[1], d[2], 0, 0, 0, 0)
                    : Say(Service.PropertyDescriptionResponse, 0, d[0], all[i].Id, (byte)i, all[i].Type, (byte)(all[i].Most >> 8), (byte)all[i].Most, 0x3F);
            default: return null;
        }
    }
}

/// <summary>A bus within this program, with devices on it.</summary>
internal sealed class VirtualBus
{
    public List<VirtualDevice> Devices { get; } = [];
    /// <summary>What connects it with other lines.</summary>
    public List<VirtualCoupler> Couplers { get; } = [];
    public List<Telegram> All { get; } = [];
    /// <summary>What has been said until now. The last telegrams of a connection may still come while somebody looks.</summary>
    public List<Telegram> Said { get { lock (All) return [.. All]; } }
    /// <summary>A coupler or an interface that acknowledges whatever is sent.</summary>
    public bool AcknowledgesAll { get; set; }
    /// <summary>What the program under test has sent that changes something, or might.</summary>
    public List<Telegram> Changes => [.. Said.Where(t => t.Source == 0x11FA && !Reading.IsOnly(t))];

    /// <returns>Whether somebody has acknowledged it, and what is answered.</returns>
    public (bool IsHeard, List<Telegram> Answers) Hear(Telegram t) => Hear(t, null);

    private (bool IsHeard, List<Telegram> Answers) Hear(Telegram t, VirtualCoupler? from)
    {
        lock (All)
        {
            All.Add(t);
            var heard = AcknowledgesAll || t.IsGroup || Devices.Any(d => d.Address == t.Destination && !d.IsStarting);
            var answers = Devices.Where(d => !d.IsMute).SelectMany(d => d.Hear(t)).ToList();
            All.AddRange(answers);
            foreach (var c in Couplers.Where(c => c != from))
            {
                var isMain = c.Main == this;
                var own = c.Device.Hear(t).ToList();
                heard |= !t.IsGroup && t.Destination == c.Device.Address;
                // It acknowledges all that it lets through, whether there is such a device behind it or not.
                if (c.Pass(t, isMain) is { } passed)
                {
                    heard = true;
                    own.AddRange((isMain ? c.Sub : c.Main).Hear(passed, c).Answers.Select(a => c.Pass(a, !isMain)).OfType<Telegram>());
                }
                All.AddRange(own);
                answers.AddRange(own);
            }
            return (heard, answers);
        }
    }
}

/// <summary>A way to it without any network.</summary>
internal sealed class VirtualLink : BusLink
{
    /// <summary>True for a way among routers, where nobody tells whether a telegram was acknowledged.</summary>
    public bool IsRouting { get; init; }
    public override bool IsConfirming => !IsRouting;
    private readonly VirtualBus _bus;
    // The devices here start at once, unless a test wants something else.
    public VirtualLink(VirtualBus bus, int maxApdu = 15, ushort address = 0x11FA) => (_bus, Address, MaxApdu, Name, StartTime) = (bus, address, maxApdu, "virtual", TimeSpan.Zero);
    /// <summary>How long a device thinks before it answers. It acknowledges at once.</summary>
    public TimeSpan AnswerTime { get; init; }

    // One after the other, as over an interface. Nobody waits for an acknowledgement, and it must not come after what is sent later.
    private readonly SemaphoreSlim _order = new(1);

    protected override async Task<bool> Transmit(Telegram t, CancellationToken cancel)
    {
        await _order.WaitAsync(cancel);
        try
        {
            await Task.Yield();
            lock (_bus)
            {
                var (heard, answers) = _bus.Hear(t.AsSent(Address, false));
                Tell(t.AsSent(Address, !heard && !IsRouting));
                foreach (var a in answers) if (AnswerTime == default || a.Service == null) Tell(a); else _ = Later(a);
                return heard || IsRouting;
            }
        }
        finally { _order.Release(); }
    }

    private async Task Later(Telegram t) { await Task.Delay(AnswerTime); Tell(t); }

    public void Say(Telegram t) => Tell(t);
    public void Break() => End(new("gone") { IsNoBus = true });
    public override ValueTask DisposeAsync() { End(null); return default; }
}

/// <summary>An interface in the network of this computer, over UDP, TCP, and with a password.</summary>
internal sealed class VirtualInterface : IDisposable
{
    private readonly VirtualBus _bus;
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly TcpListener _tcp = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _over = new();
    private readonly string? _password;
    private Func<byte[], Task>? _client;
    private byte _out;

    public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
    public int TcpPort => ((IPEndPoint)_tcp.LocalEndpoint).Port;
    /// <summary>How many of the next telegrams it gets are lost.</summary>
    public int Lose { get; set; }
    public int Repeated { get; private set; }
    /// <summary>How many of the next telegrams it answers with an error.</summary>
    public int Refuse { get; set; }
    /// <summary>How many of the next questions about the connection it answers with an error, and how many it got.</summary>
    public int RefuseStates { get; set; }
    /// <summary>What it says then: it no longer knows the connection, or has a trouble of its own.</summary>
    public byte StateError { get; set; } = 0x21;
    public int StatesAsked { get; private set; }
    public bool IsClosed { get; private set; }
    /// <summary>What it makes of a confirmation. Some interfaces fill in the rest of a telegram anew.</summary>
    public Func<byte[], byte[]> Confirming { get; set; } = f => f;
    /// <summary>Whether it can pass on the frames as they are on the line.</summary>
    public bool HasBusMonitor { get; set; } = true;
    /// <summary>How long telegrams it takes, as its management tells. Null for one without management, and 0 for one that says nothing.</summary>
    public int? MaxApdu { get; set; }
    /// <summary>How many connections to its management there were, and whether the last is still open.</summary>
    public (int Count, bool IsOpen) Managed { get; private set; }
    /// <summary>It ends each connection as soon as it is open.</summary>
    public bool ThrowsOut { get; set; }
    /// <summary>What was asked for with the last connection: 0x02 for telegrams, 0x80 for the frames.</summary>
    public byte Layer { get; private set; }
    /// <summary>Over UDP it wants to be told where to answer. Without an address in the question it only tells what it is.</summary>
    public bool WantsAddress { get; set; }
    /// <summary>It is behind a router: an answer to the address that stands in the question does not arrive.</summary>
    public bool IsFarAway { get; set; }

    public VirtualInterface(VirtualBus bus, string? password = null)
    {
        (_bus, _password) = (bus, password);
        _tcp.Start();
        _ = Task.Run(async () =>
        {
            while (!_over.IsCancellationRequested)
                try
                {
                    var r = await _udp.ReceiveAsync(_over.Token);
                    if (Packet.Read(r.Buffer) is not { } p) continue;
                    // Where to answer stands at the beginning, or behind the number of the connection.
                    var told = p.Service switch
                    {
                        IpService.DescriptionRequest or IpService.ConnectRequest => Packet.EndpointOf(p.Body),
                        IpService.StateRequest or IpService.DisconnectRequest => Packet.EndpointOf(p.Body.AsSpan(2)),
                        _ => null,
                    };
                    var isOfConnection = p.Service is IpService.ConnectRequest or IpService.StateRequest or IpService.DisconnectRequest;
                    if (told == null ? isOfConnection && WantsAddress : IsFarAway) continue;
                    await Take(p, async b => await _udp.SendAsync(b, told ?? r.RemoteEndPoint), false);
                }
                catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { }
        });
        _ = Task.Run(async () =>
        {
            while (!_over.IsCancellationRequested)
                try { _ = Serve(await _tcp.AcceptTcpClientAsync(_over.Token)); }
                catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { return; }
        });
    }

    private async Task Serve(TcpClient c)
    {
        var s = c.GetStream();
        byte[]? key = null;
        byte[] both = [];
        ulong next = 0;
        Func<byte[], Task> plain = async b => await s.WriteAsync(b);
        Func<byte[], Task> secure = async b =>
        {
            var n = new IpSecure.Nonce(next++, [1, 2, 3, 4, 5, 6], 0);
            var about = Packet.Make(IpService.SecureWrapper, [0, 7]);
            BinaryPrimitives.WriteUInt16BigEndian(about.AsSpan(4), (ushort)(b.Length + 38));
            var (data, mac) = IpSecure.Close(key!, n, about, b);
            await s.WriteAsync(Packet.Make(IpService.SecureWrapper, [0, 7], n.Block(0)[..14], data, mac));
        };
        try
        {
            var head = new byte[6];
            while (await s.ReadAtLeastAsync(head, 6, false) == 6)
            {
                var all = new byte[BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(4))];
                head.CopyTo(all, 0);
                await s.ReadExactlyAsync(all.AsMemory(6));
                var p = Packet.Read(all)!.Value;
                if (p.Service == IpService.SessionRequest && _password != null)
                {
                    var own = RandomNumberGenerator.GetBytes(32);
                    var (shown, other) = (IpSecure.PublicOf(own), p.Body[8..40]);
                    both = [.. shown.Zip(other, (a, b) => (byte)(a ^ b))];
                    key = SHA256.HashData(IpSecure.Share(own, other))[..16];
                    await plain(Packet.Make(IpService.SessionResponse, [0, 7], shown, IpSecure.Prove(IpSecure.DeviceKey("code"), [6, 0x10, 9, 0x52, 0, 0x38, 0, 7, .. both])));
                }
                else if (p.Service == IpService.SecureWrapper && key != null)
                {
                    var n = new IpSecure.Nonce(BinaryPrimitives.ReadUInt64BigEndian(p.Body.AsSpan(2)) >> 16, p.Body[8..14], 0);
                    var inner = Packet.Read(IpSecure.Open(key, n, all.AsSpan(0, 8), p.Body.AsSpan(16, p.Body.Length - 32), p.Body.AsSpan(^16..)))!.Value;
                    if (inner.Service == IpService.SessionAuthenticate)
                    {
                        var isRight = inner.Body.AsSpan(2).SequenceEqual(IpSecure.Prove(IpSecure.UserKey(_password!), [6, 0x10, 9, 0x53, 0, 0x18, .. inner.Body[..2], .. both]));
                        await secure(Packet.Make(IpService.SessionStatus, [(byte)(isRight ? 0 : 1), 0]));
                    }
                    else await Take(inner, secure, true);
                }
                else if (_password == null) await Take(p, plain, true);
                // A secure one has no tunnels for those who come without a password, and says so.
                else if (p.Service == IpService.ConnectRequest) await plain(Packet.Make(IpService.ConnectResponse, [0, 0x22]));
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        c.Dispose();
    }

    private async Task Take(Packet p, Func<byte[], Task> back, bool isTcp)
    {
        var b = p.Body;
        switch (p.Service)
        {
            case IpService.ConnectRequest when b[17] == 3:
                if (MaxApdu == 0) break;
                if (MaxApdu != null) Managed = (Managed.Count + 1, true);
                await back(MaxApdu == null ? Packet.Make(IpService.ConnectResponse, [0, 0x22]) : Packet.Make(IpService.ConnectResponse, [12, 0], Packet.Endpoint(isTcp), [2, 3]));
                break;
            // It is asked for a property of the device object. One was seen that answers to where the telegrams of its tunnel go, so it says nothing before it has one.
            case IpService.ManagementRequest when b[1] == 12 && b.AsSpan(4) is [0xFC, 0, 0, 1, var id, 0x10, 1] && _client is { } to:
                if (!isTcp) await to(Packet.Make(IpService.ManagementAck, [4, 12, b[2], 0]));
                await to(Packet.Make(IpService.ManagementRequest, [4, 12, 0, 0], id == 56 ? [0xFB, 0, 0, 1, id, 0x10, 1, (byte)(MaxApdu!.Value >> 8), (byte)MaxApdu.Value] : [0xFB, 0, 0, 1, id, 0, 1, 7]));
                break;
            case IpService.DisconnectRequest when b[0] == 12: Managed = (Managed.Count, false); await back(Packet.Make(IpService.DisconnectResponse, [12, 0])); break;
            case IpService.ConnectRequest:
                // It stands behind the two addresses of who asks.
                Layer = b[18];
                if (Layer == 0x80 && !HasBusMonitor) { await back(Packet.Make(IpService.ConnectResponse, [0, 0x29])); break; }
                (_client, _out) = (back, 0);
                await back(Packet.Make(IpService.ConnectResponse, [9, 0], Packet.Endpoint(isTcp), [4, 4, 0x11, 0xFA]));
                if (ThrowsOut) await Throw();
                break;
            case IpService.DescriptionRequest:
                var about = new byte[54];
                (about[0], about[1], about[2], about[4]) = (54, 1, 2, 0x11);
                "Virtual"u8.CopyTo(about.AsSpan(24));
                await back(Packet.Make(IpService.DescriptionResponse, about, [8, 2, 2, 1, 3, 1, 4, 1]));
                break;
            case IpService.StateRequest: StatesAsked++; await back(Packet.Make(IpService.StateResponse, [b[0], RefuseStates-- > 0 ? StateError : (byte)0])); break;
            case IpService.DisconnectRequest: IsClosed = true; await back(Packet.Make(IpService.DisconnectResponse, [b[0], 0])); break;
            case IpService.TunnellingRequest:
                if (Lose > 0) { Lose--; Repeated++; break; }
                if (Refuse > 0) { Refuse--; Repeated++; await back(Packet.Make(IpService.TunnellingAck, [4, b[1], b[2], 0x26])); break; }
                if (!isTcp) await back(Packet.Make(IpService.TunnellingAck, [4, b[1], b[2], 0]));
                Telegram.TryRead(b.AsSpan(4), out var t);
                var (heard, answers) = _bus.Hear(t!.AsSent(0x11FA, false));
                await Tell(Confirming(t.AsSent(0x11FA, !heard).ToFrame(Telegram.Confirmation)));
                foreach (var a in answers) await Tell(a.ToFrame(Telegram.Indication));
                break;
        }
    }

    public async Task Tell(byte[] frame, bool isTwice = false)
    {
        var packet = Packet.Make(IpService.TunnellingRequest, [4, 9, _out++, 0], frame);
        await _client!(packet);
        if (isTwice) await _client!(packet);
    }

    /// <summary>Gives all of them one number, as one does that has no acknowledgement yet and goes on.</summary>
    public async Task TellAtOnce(params byte[][] frames)
    {
        foreach (var f in frames) await _client!(Packet.Make(IpService.TunnellingRequest, [4, 9, _out, 0], f));
        _out++;
    }

    /// <summary>A packet that is broken: its header says that it is longer than the packet itself. It has the number of the next telegram, which still comes.</summary>
    public Task TellBroken() => _client!(Packet.Make(IpService.TunnellingRequest, [200, 9, _out, 0], [0x29, 0]));

    public Task Throw() => _client!(Packet.Make(IpService.DisconnectRequest, [9, 0], Packet.Endpoint()));

    public void Dispose() { _over.Cancel(); _udp.Dispose(); _tcp.Dispose(); }
}

/// <summary>Tells telegrams that ask from those that change something.</summary>
internal static class Reading
{
    /// <summary>True for telegrams that only ask something, or that a connection needs to live.</summary>
    /// <remarks>It is a list of what is known to be harmless: what is not in it changes something, or might.</remarks>
    public static bool IsOnly(Telegram t) => t.Service switch
    {
        null => true,
        Service.GroupValueRead or Service.IndividualAddressRead or Service.AdcRead or Service.DeviceDescriptorRead or Service.AuthorizeRequest
            or Service.PropertyValueRead or Service.PropertyDescriptionRead or Service.PropertyExtValueRead or Service.PropertyExtDescriptionRead
            or Service.FunctionPropertyState or Service.FunctionPropertyExtState
            or Service.MemoryRead or Service.MemoryExtRead or Service.UserMemoryRead or Service.UserManufacturerInfoRead or Service.RoutingTableRead or Service.RouterMemoryRead
            or Service.NetworkParameterRead or Service.SystemNetworkParameterRead or Service.IndividualAddressSerialNumberRead
            or Service.DomainAddressRead or Service.DomainAddressSelectiveRead or Service.DomainAddressSerialNumberRead => true,
        _ => false,
    };
}
