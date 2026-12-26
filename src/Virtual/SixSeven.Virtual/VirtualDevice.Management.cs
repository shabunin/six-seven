namespace SixSeven.Virtual;

/// <summary>What a part of the memory of a device is, with the numbers that the standard has for it.</summary>
public enum LoadState : byte { Unloaded, Loaded, Loading, Error }

public sealed partial class VirtualDevice
{
    public const ushort Mask = 0x07B0;
    /// <summary>How long the telegrams may be that it takes. The byte of the transport layer does not count.</summary>
    public const int MaxApdu = 254;

    /// <summary>A part of the memory that is loaded for itself.</summary>
    private sealed class Part(int place, int room)
    {
        /// <summary>Where it lies. That is the business of the device, and who loads it has to ask.</summary>
        public int Place => place;
        public int Room => room;
        public int Size { get; set; }
        public LoadState State { get; set; }
        /// <summary>Which program it was loaded with.</summary>
        public byte[] Program { get; set; } = new byte[5];
    }

    // The group addresses, the links, the group objects, the program with its parameters, and a second program that nobody has.
    private readonly Part[] _parts = [new(0, 0), new(0x1000, 0x2000), new(0x3000, 0x4000), new(0x7000, 0x2000), new(0x9000, 0x7000), new(0, 0)];
    private readonly byte[] _memory = new byte[0x10000];
    // Everybody may read. The first three levels of access may write, and each can have a key.
    private readonly uint[] _keys = [Open, Open, Open];
    private const uint Open = 0xFFFFFFFF;
    // It tells after each write what it has then. Real ones do that when they are told to.
    private const byte Verifies = 4;
    private byte _control = Verifies;

    private int Word(int part, int index) => _memory[_parts[part].Place + 2 * index] << 8 | _memory[_parts[part].Place + 2 * index + 1];

    /// <summary>What a parameter has in the memory, or null when the program is not that of the project.</summary>
    internal long? Read(ParameterInfo p)
    {
        if (!_parts[4].Program.SequenceEqual(Info.Program) || p.Size is < 1 or > 32 || p.Bit + p.Size > 8 * _parts[4].Size) return null;
        var value = 0L;
        for (var b = p.Bit; b < p.Bit + p.Size; b++) value = value << 1 | (uint)(_memory[_parts[4].Place + b / 8] >> 7 - b % 8 & 1);
        return value;
    }

    public LoadState State(int part) => _parts[part].State;

    // ------------------------------------------------------------ telegrams to everyone

    // The device object, its property 11, and which of the questions about it this is.
    private static readonly byte[] SerialOfPressed = [0, 0, 0, 0xB0, 1];

    private void Tell(Service s, params byte[] data) => Line.Say(new(Address, 0, true, Frame.Pack(s, 0, data)), this);

    private void HearAll(Frame f)
    {
        var d = f.Data;
        switch (f.Service)
        {
            case Service.AddressRead when IsProgramming: Tell(Service.AddressResponse); break;
            case Service.AddressWrite when IsProgramming && d.Length == 2: Move(d[0] << 8 | d[1]); break;
            case Service.SerialRead when d.SequenceEqual(Info.Serial): Tell(Service.SerialResponse, [.. d, 0, 0, 0, 0]); break;
            case Service.SerialWrite when d.Length >= 8 && d.Take(6).SequenceEqual(Info.Serial): Move(d[6] << 8 | d[7]); break;
            // Who is in programming mode? It is asked for the serial number of the device object.
            case Service.SystemParameterRead when IsProgramming && d.SequenceEqual(SerialOfPressed): Tell(Service.SystemParameterResponse, [.. d, .. Info.Serial]); break;
        }
    }

    private void Move(int address)
    {
        Leave();
        Address = (ushort)address;
        Changed?.Invoke(this);
    }

    // ------------------------------------------------------------ a connection

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3), Idle = TimeSpan.FromSeconds(6);

    private ushort? _peer;
    private int _in, _out, _level, _tries;
    /// <summary>What it has said and nobody has acknowledged yet, and what it is going to say after that.</summary>
    private readonly Queue<byte[]> _answers = new();
    private IDisposable? _repeats, _leaves;

    private void SayTo(ushort who, byte[] content) => Line.Say(new(Address, who, false, content), this);

    private void Talk(Frame f)
    {
        switch (f.Transport)
        {
            case Transport.Connect when _peer == null || _peer == f.From:
                Leave();
                _peer = f.From;
                _level = LevelOf(Open);
                Stay();
                break;
            // It talks with one only.
            case Transport.Connect: SayTo(f.From, Frame.Control(Transport.Disconnect)); break;
            case Transport.Data:
                // Without a connection nobody can have told a key.
                var level = _level;
                _level = LevelOf(Open);
                if (Answer(f) is { } a) SayTo(f.From, a);
                _level = level;
                break;
            case var _ when _peer != f.From: break;
            case Transport.Disconnect: Leave(); break;
            case Transport.Numbered:
                Stay();
                var isNew = f.Number == _in;
                // One that it had already comes again when its acknowledgement was lost.
                if (!isNew && f.Number != (_in + 15 & 15)) { SayTo(f.From, Frame.Control(Transport.Nak, f.Number)); break; }
                SayTo(f.From, Frame.Control(Transport.Ack, f.Number));
                if (!isNew) break;
                _in = _in + 1 & 15;
                if (Answer(f) is not { } answer || _peer != f.From) break;
                _answers.Enqueue(answer);
                if (_answers.Count == 1) Speak(1);
                break;
            case Transport.Ack when _answers.Count > 0 && f.Number == _out:
                Stay();
                _repeats?.Dispose();
                _answers.Dequeue();
                _out = _out + 1 & 15;
                if (_answers.Count > 0) Speak(1);
                break;
            case Transport.Nak when _answers.Count > 0 && f.Number == _out: Speak(_tries + 1); break;
        }
    }

    private void Speak(int tries)
    {
        _repeats?.Dispose();
        if (tries > 4) { HangUp(); return; }
        _tries = tries;
        Stay();
        SayTo(_peer!.Value, Frame.Numbered(_answers.Peek(), _out));
        _repeats = Line.Clock.After(Patience, () => Speak(tries + 1));
    }

    private void Stay()
    {
        _leaves?.Dispose();
        _leaves = Line.Clock.After(Idle, HangUp);
    }

    private void HangUp()
    {
        if (_peer is { } peer) SayTo(peer, Frame.Control(Transport.Disconnect));
        Leave();
    }

    private void Leave()
    {
        _repeats?.Dispose();
        _leaves?.Dispose();
        _answers.Clear();
        (_peer, _in, _out) = (null, 0, 0);
    }

    // ------------------------------------------------------------ questions

    private int LevelOf(uint key) => Array.IndexOf(_keys, key) is >= 0 and var level ? level : _keys.Length;
    private bool MayWrite => _level < _keys.Length;
    private static uint Number(byte[] d, int at) => (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]);

    private byte[]? Answer(Frame f)
    {
        var d = f.Data;
        switch (f.Service)
        {
            case Service.DescriptorRead: return f.Small == 0 ? Frame.Pack(Service.DescriptorResponse, 0, Mask >> 8, Mask & 0xFF) : Frame.Pack(Service.DescriptorResponse, 0x3F);
            case Service.PropertyRead when d.Length == 4: return ReadProperty(d);
            case Service.PropertyWrite when d.Length > 4: return WriteProperty(d);
            case Service.DescriptionRead when d.Length == 3: return Describe(d);
            case Service.MemoryRead when d.Length == 2:
                var from = d[0] << 8 | d[1];
                return IsLoaded(from, f.Small) ? Frame.Pack(Service.MemoryResponse, f.Small, [.. d, .. _memory.Skip(from).Take(f.Small)]) : Frame.Pack(Service.MemoryResponse, 0, d);
            case Service.MemoryWrite when d.Length > 2 && d.Length == 2 + f.Small:
                var at = d[0] << 8 | d[1];
                // Only what is being loaded can be written.
                var isTaken = MayWrite && IsLoaded(at, f.Small) && _parts.Any(p => p.State == LoadState.Loading && at >= p.Place && at < p.Place + p.Size);
                if (isTaken) d.Skip(2).ToArray().CopyTo(_memory, at);
                return (_control & Verifies) == 0 ? null : isTaken ? Frame.Pack(Service.MemoryResponse, f.Small, d) : Frame.Pack(Service.MemoryResponse, 0, d[0], d[1]);
            case Service.Authorize when d.Length == 5:
                _level = LevelOf(Number(d, 1));
                return Frame.Pack(Service.AuthorizeResponse, 0, (byte)_level);
            case Service.KeyWrite when d.Length == 5:
                // Nobody can give a key to a level above their own.
                if (d[0] >= _keys.Length || d[0] < _level) return Frame.Pack(Service.KeyResponse, 0, 0xFF);
                _keys[d[0]] = Number(d, 1);
                return Frame.Pack(Service.KeyResponse, 0, d[0]);
            // It measures nothing.
            case Service.AdcRead: return Frame.Pack(Service.AdcResponse, f.Small, 0, 0, 0);
            case Service.Restart when (f.Small & 1) == 0: Restart(); return null;
            case Service.Restart when d.Length == 2 && (f.Small & 0x20) == 0:
                // It is over at once.
                var error = !MayWrite ? 1 : !Reset(d[0]) ? 2 : 0;
                if (error == 0) Line.Clock.Post(Restart);
                return Frame.Pack(Service.Restart, 0x21, (byte)error, 0, 0);
            default: return null;
        }
    }

    /// <summary>Whether all of this lies in one part that has got its room.</summary>
    private bool IsLoaded(int at, int count) => _parts.Any(p => at >= p.Place && at + count <= p.Place + p.Size);

    // ------------------------------------------------------------ properties

    // The kinds of data, with the numbers of the standard.
    private const byte Control = 0x00, Byte = 0x02, UInt = 0x04, ULong = 0x09, Generic2 = 0x12, Generic4 = 0x14, Generic5 = 0x15, Generic6 = 0x16, Generic10 = 0x1A, Version = 0x30, Bits = 0x33;

    private static byte[] Two(int n) => [(byte)(n >> 8), (byte)n];
    /// <summary>The kind of data that only has a size.</summary>
    private static byte Generic(int size) => (byte)(0x10 + size);

    /// <summary>What a property has: the kind of its data, how many bytes an element has, and all of them.</summary>
    private (byte Kind, int Size, byte[] Data)? Property(int o, int id) => (o, id) switch
    {
        // Its program knows best which device it is for. Such values are asked for in one piece.
        _ when Info.Expected.TryGetValue((o, id), out var expected) => (Generic(expected.Length), expected.Length, expected),
        (>= 0 and < 6, 1) => (UInt, 2, Two(o switch { 3 => 9, 4 => 3, 5 => 4, _ => o })),
        (0, 11) => (Generic6, 6, Info.Serial),
        (0, 12) => (UInt, 2, [Info.Serial[0], Info.Serial[1]]),
        (0, 14) => (Bits, 1, [_control]),
        (0, 15) => (Generic10, 10, [.. Info.Order.PadRight(10, '\0').Take(10).Select(c => (byte)c)]),
        (0, 25) => (Version, 2, [8, 0]),
        (0, 54) => (Bits, 1, [(byte)(IsProgramming ? 1 : 0)]),
        (0, 56) => (UInt, 2, Two(MaxApdu)),
        (0, 57) => (Byte, 1, [(byte)(Address >> 8)]),
        (0, 58) => (Byte, 1, [(byte)Address]),
        (0, 78) => (Generic6, 6, new byte[6]),
        (0, 83) => (Generic2, 2, Two(Mask)),
        (> 0 and < 6, 5) => (Control, 1, [(byte)_parts[o].State]),
        (4 or 5, 6) => (Control, 1, [(byte)(_parts[o].State == LoadState.Loaded ? 1 : 0)]),
        (> 0 and < 6, 7) => (ULong, 4, [0, 0, .. Two(_parts[o].State == LoadState.Unloaded ? 0 : _parts[o].Place)]),
        (4 or 5, 13) => (Generic5, 5, _parts[o].Program),
        (1 or 3, 23) => (Generic2, 2, Table(o, 2)),
        (2, 23) => (Generic4, 4, Table(o, 4)),
        _ => null,
    };

    /// <summary>A table without the word that tells how long it is.</summary>
    private byte[] Table(int part, int size) => _memory.Skip(_parts[part].Place + 2).Take(Math.Min(size * Word(part, 0), Math.Max(0, _parts[part].Size - 2))).ToArray();

    private byte[] ReadProperty(byte[] d)
    {
        var (count, start) = (d[2] >> 4, (d[2] & 15) << 8 | d[3]);
        byte[]? found = null;
        if (Property(d[0], d[1]) is var (_, size, data))
            // The element 0 tells how many there are.
            if (start == 0) found = count == 1 ? Two(data.Length / size) : null;
            else if (count > 0 && (start - 1 + count) * size <= data.Length) found = data.Skip((start - 1) * size).Take(count * size).ToArray();
        return found == null ? Frame.Pack(Service.PropertyResponse, 0, d[0], d[1], (byte)(d[2] & 15), d[3]) : Frame.Pack(Service.PropertyResponse, 0, [.. d, .. found]);
    }

    private byte[] WriteProperty(byte[] d)
    {
        var value = d.Skip(4).ToArray();
        var isTaken = MayWrite && d[2] == 0x10 && d[3] == 1;
        if (isTaken)
            switch (d[0], d[1])
            {
                case (> 0 and < 6, 5): Load(d[0], value); break;
                case (0, 14): _control = value[0]; break;
                case (0, 54): LightUp((value[0] & 1) != 0); break;
                case (4 or 5, 13) when value.Length == 5: _parts[d[0]].Program = value; break;
                default: isTaken = false; break;
            }
        // It tells what it has now, which may be something else.
        return isTaken ? ReadProperty([d[0], d[1], d[2], d[3]]) : Frame.Pack(Service.PropertyResponse, 0, d[0], d[1], (byte)(d[2] & 15), d[3]);
    }

    private byte[] Describe(byte[] d)
    {
        var all = Enumerable.Range(1, 255).Where(id => Property(d[0], id) != null).ToList();
        // It is asked for by its number, or else by its place.
        var id = d[1] != 0 ? d[1] : d[2] < all.Count ? all[d[2]] : 0;
        if (Property(d[0], id) is not var (kind, size, data)) return Frame.Pack(Service.DescriptionResponse, 0, d[0], d[1], d[2], 0, 0, 0, 0);
        var most = id == 23 ? (_parts[d[0]].Room - 2) / size : data.Length / size;
        var isWritable = id is 5 or 13 or 14 or 54;
        // Everybody may read, and the third level may write.
        return Frame.Pack(Service.DescriptionResponse, 0, [d[0], (byte)id, (byte)all.IndexOf(id), (byte)((isWritable ? 0x80 : 0) | kind), .. Two(most), 0x32]);
    }

    // ------------------------------------------------------------ loading

    /// <summary>Tells one of the parts what is going to be done with it.</summary>
    private void Load(int part, byte[] what)
    {
        var p = _parts[part];
        // While something is loaded, the program does not work.
        if (what[0] != 0 && IsRunning) { Stop(); Changed?.Invoke(this); }
        switch (what[0])
        {
            case 0: break;
            case 1: p.State = p.State == LoadState.Error ? LoadState.Error : LoadState.Loading; break;
            case 2: p.State = p.State is LoadState.Loading or LoadState.Loaded ? LoadState.Loaded : LoadState.Error; break;
            // So many bytes are needed, and the device looks for a place.
            case 3 when p.State == LoadState.Loading && what.Length >= 8 && what[1] == 0x0B && Number(what, 2) is var size && size <= p.Room:
                p.Size = (int)size;
                if ((what[6] & 1) != 0) for (var i = 0; i < p.Size; i++) _memory[p.Place + i] = what[7];
                break;
            case 4: Unload(p); break;
            default: p.State = LoadState.Error; break;
        }
    }

    private void Unload(Part p)
    {
        Array.Clear(_memory, p.Place, p.Room);
        (p.State, p.Size, p.Program) = (LoadState.Unloaded, 0, new byte[5]);
    }

    /// <summary>Puts something back to what it was in the box.</summary>
    /// <returns>Whether it knows how to do that.</returns>
    private bool Reset(byte what)
    {
        switch (what)
        {
            case 1: return true;
            case 2 or 7:
                Stop();
                foreach (var p in _parts) Unload(p);
                for (var i = 0; i < _keys.Length; i++) _keys[i] = Open;
                if (what == 2) Address = NoAddress;
                return true;
            case 3: Address = NoAddress; return true;
            // The program is in the middle of a download when this comes: it keeps its room and its state, and gets its data after that.
            case 4 or 5: Array.Clear(_memory, _parts[4].Place, _parts[4].Room); return true;
            case 6: foreach (var p in _parts.Skip(1).Take(2)) Array.Clear(_memory, p.Place, p.Room); return true;
            default: return false;
        }
    }

    /// <summary>Begins anew, as after a power failure. What is loaded stays.</summary>
    public void Restart()
    {
        Leave();
        (_control, IsProgramming) = (Verifies, false);
        Start();
        Changed?.Invoke(this);
    }
}
