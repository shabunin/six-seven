namespace SixSeven.Virtual;

/// <summary>What a part of the memory of a device is, with the numbers that the standard has for it.</summary>
public enum LoadState : byte { Unloaded, Loaded, Loading, Error }

public sealed partial class VirtualDevice
{
    public const ushort Mask = 0x07B0;
    /// <summary>How long the telegrams may be that it takes. The byte of the transport layer does not count.</summary>
    public const int MaxApdu = 254;

    /// <summary>A part of the memory that is loaded for itself.</summary>
    /// <param name="room">How much fits there.</param>
    /// <param name="far">Another place, for more than that. Services for memory have only two bytes for an address, and there are others for what is that far.</param>
    private sealed class Part(int place, int room, int far = 0, int farRoom = 0)
    {
        /// <summary>Where it lies. That is the business of the device, and who loads it has to ask.</summary>
        public int Place => Data.Length > room ? far : place;
        public int Room => Math.Max(room, farRoom);
        public byte[] Data { get; private set; } = [];
        public LoadState State { get; set; }
        /// <summary>Which program it was loaded with.</summary>
        public byte[] Program { get; set; } = new byte[5];
        /// <summary>How much of it was written since its room was given out.</summary>
        public int Written { get; set; }

        // What was in the memory before it was unloaded. It is still there, until something else is written.
        private byte[] _left = [];

        /// <param name="fill">Null: it stays as it is. A download of the parameters counts on that, for it writes nothing but these.</param>
        public void Allocate(int size, byte? fill)
        {
            var data = Data.Length > 0 ? Data : _left;
            Array.Resize(ref data, size);
            if (fill is { } f) for (var i = 0; i < size; i++) data[i] = f;
            (Data, Written) = (data, 0);
        }

        public void Unload()
        {
            if (Data.Length > 0) _left = Data;
            (State, Data, Program, Written) = (LoadState.Unloaded, [], new byte[5], 0);
        }

        /// <summary>Makes it what it was in the box.</summary>
        public void Clear()
        {
            Unload();
            _left = [];
        }

        /// <summary>Who has kept that compares it with the next one, so it stays as it is.</summary>
        public void Take(PartState s) => (State, Data, Program, Written) = (s.State, [.. s.Data], s.Program, 0);
        public bool Has(int at, int count) => at >= Place && at + count <= Place + Data.Length;
    }

    // The group addresses, the links, the group objects, the program with its parameters, and a second program that hardly anybody has.
    private readonly Part[] _parts = [new(0, 0), new(0x1000, 0x2000), new(0x3000, 0x4000), new(0x7000, 0x2000), new(0x9000, 0x7000, 0x100000, 0x700000), new(0, 0, 0x800000, 0x800000)];
    // Everybody may read. The first three levels of access may write, and each can have a key.
    private readonly uint[] _keys = [Open, Open, Open];
    private const uint Open = 0xFFFFFFFF;
    // It tells after each write what it has then. Real ones do that when they are told to.
    private const byte Verifies = 4;
    private byte _control = Verifies;

    public LoadState State(int part) => _parts[part].State;

    // What was loaded since the program has begun, and how far that was when others were told of it.
    private readonly HashSet<Part> _loading = [];
    private int? _told;
    private IDisposable? _givesUp;

    /// <summary>
    /// Whether a download goes on. It has stopped the program, and there will be another one. Whoever loads it can hang up in the middle,
    /// and has some time to come back.
    /// </summary>
    public bool IsBeingLoaded { get; private set; }

    private void EndLoading()
    {
        _givesUp?.Dispose();
        IsBeingLoaded = false;
        _loading.Clear();
    }

    /// <summary>Who has loaded it has hung up. There is no more to come when all was taken out of it, or when it has refused something.</summary>
    private void WaitForLoader()
    {
        _givesUp?.Dispose();
        if (!IsBeingLoaded) return;
        if (_parts.All(p => p.State == LoadState.Unloaded) || _parts.Any(p => p.State == LoadState.Error)) GiveUp();
        else _givesUp = Line.Clock.After(Idle, GiveUp);

        void GiveUp()
        {
            EndLoading();
            Changed?.Invoke(this);
        }
    }

    /// <summary>How far a download is, from 0 to 99. It is over when the program begins to work. Null while nobody loads anything.</summary>
    public int? Percent
    {
        get
        {
            if (_peer == null || _loading.Count == 0) return null;
            var all = _loading.Sum(p => (long)p.Data.Length);
            return all == 0 ? 0 : (int)Math.Min(99, 100 * _loading.Sum(p => (long)p.Written) / all);
        }
    }

    private void TellPercent(bool isOther = false)
    {
        var now = Percent;
        if (now == _told && !isOther) return;
        _told = now;
        Changed?.Invoke(this);
    }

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
            case Service.SerialRead when d.SequenceEqual(Serial): Tell(Service.SerialResponse, [.. d, 0, 0, 0, 0]); break;
            case Service.SerialWrite when d.Length >= 8 && d.Take(6).SequenceEqual(Serial): Move(d[6] << 8 | d[7]); break;
            // Who is in programming mode? It is asked for the serial number of the device object.
            case Service.SystemParameterRead when IsProgramming && d.SequenceEqual(SerialOfPressed): Tell(Service.SystemParameterResponse, [.. d, .. Serial]); break;
        }
    }

    private void Move(int address)
    {
        Leave();
        (Address, _differences) = ((ushort)address, null);
        if (!TakePlace()) Changed?.Invoke(this);
    }

    /// <summary>
    /// Devices of one product are all alike, and who installs them takes any of them for any place. So the one that gets an address, or that is
    /// loaded there, is the one that the project has there. The one that was to be that takes its part, unless it has the address too. When only
    /// the project gets other addresses, nothing happens to the devices.
    /// </summary>
    /// <returns>Whether it is another one now.</returns>
    private bool TakePlace()
    {
        if (Address == Info.Address || Address == NoAddress || Line.Devices.FirstOrDefault(d => d.Info.Address == Address && IsLike(d.Info) && d.Address != Address) is not { } other) return false;
        var mine = Info;
        Learn(other.Info);
        other.Learn(mine);
        return true;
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
                _givesUp?.Dispose();
                _peer = f.From;
                _level = LevelOf(Open);
                Stay();
                TellPercent();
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
        TellPercent();
        WaitForLoader();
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
                return Read(d[0] << 8 | d[1], f.Small) is { } some ? Frame.Pack(Service.MemoryResponse, f.Small, [.. d, .. some]) : Frame.Pack(Service.MemoryResponse, 0, d);
            case Service.MemoryWrite when d.Length > 2 && d.Length == 2 + f.Small:
                var isTaken = Write(d[0] << 8 | d[1], [.. d.Skip(2)]);
                return (_control & Verifies) == 0 ? null : isTaken ? Frame.Pack(Service.MemoryResponse, f.Small, d) : Frame.Pack(Service.MemoryResponse, 0, d[0], d[1]);
            // The same with three bytes for the address. These answer in any case, and with a code that says how it went.
            case Service.FarMemoryRead when d.Length == 4:
                return Read(d[1] << 16 | d[2] << 8 | d[3], d[0]) is { } far ? Frame.Pack(Service.FarMemoryResponse, 0, [0, .. d.Skip(1), .. far]) : Frame.Pack(Service.FarMemoryResponse, 0, [NoSuchMemory, .. d.Skip(1)]);
            case Service.FarMemoryWrite when d.Length > 4 && d.Length == 4 + d[0]:
                return Frame.Pack(Service.FarMemoryWritten, 0, [Write(d[1] << 16 | d[2] << 8 | d[3], [.. d.Skip(4)]) ? (byte)0 : NoSuchMemory, .. d.Skip(1).Take(3)]);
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
                var reset = Reset(d[0]);
                var error = !MayWrite ? 1 : reset == null ? 2 : 0;
                // It says yes first, from the address that it still has. After that it needs no time.
                if (error == 0) Line.Clock.Post(() => { reset!(); Restart(); });
                return Frame.Pack(Service.Restart, 0x21, (byte)error, 0, 0);
            default: return null;
        }
    }

    // ------------------------------------------------------------ memory

    private const byte NoSuchMemory = 0xF1;

    /// <returns>Null when not all of it lies in one part that has got its room.</returns>
    private byte[]? Read(int at, int count) => Array.Find(_parts, p => p.Has(at, count)) is { } part ? [.. part.Data.Skip(at - part.Place).Take(count)] : null;

    /// <summary>Only what is being loaded can be written.</summary>
    private bool Write(int at, byte[] data)
    {
        if (!MayWrite || Array.Find(_parts, p => p.State == LoadState.Loading && p.Has(at, data.Length)) is not { } part) return false;
        data.CopyTo(part.Data, at - part.Place);
        // Who loads it leaves out what the memory has already.
        part.Written = Math.Max(part.Written, at - part.Place + data.Length);
        TellPercent();
        return true;
    }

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
        (0, 11) => (Generic6, 6, Serial),
        (0, 12) => (UInt, 2, [Serial[0], Serial[1]]),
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
        (> 0 and < 6, 7) => (ULong, 4, _parts[o].State == LoadState.Unloaded ? new byte[4] : [.. Two(_parts[o].Place >> 16), .. Two(_parts[o].Place)]),
        (4 or 5, 13) => (Generic5, 5, _parts[o].Program),
        (1 or 3, 23) => (Generic2, 2, Table(o, 2)),
        (2, 23) => (Generic4, 4, Table(o, 4)),
        _ => null,
    };

    /// <summary>A table without the word that tells how long it is.</summary>
    private byte[] Table(int part, int size) => _parts[part].Data is { Length: > 2 } d ? [.. d.Skip(2).Take(size * (d[0] << 8 | d[1]))] : [];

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
        var wasRunning = IsRunning;
        // While something is loaded, the program does not work.
        if (what[0] != 0)
        {
            Stop();
            IsBeingLoaded = true;
        }
        // It may have had this address already, or it got it before the project had it there.
        if (what[0] == 1) TakePlace();
        switch (what[0])
        {
            case 0: break;
            case 1:
                p.State = p.State == LoadState.Error ? LoadState.Error : LoadState.Loading;
                _loading.Add(p);
                (p.Written, _isNew) = (0, true);
                break;
            case 2:
                p.State = p.State is LoadState.Loading or LoadState.Loaded && !IsForeign(p.Program) ? LoadState.Loaded : LoadState.Error;
                // What nobody has written has been there already.
                p.Written = p.Data.Length;
                break;
            // So many bytes are needed, and the device looks for a place.
            case 3 when p.State == LoadState.Loading && what.Length >= 8 && what[1] == 0x0B && Number(what, 2) is var size && size <= p.Room: p.Allocate((int)size, (what[6] & 1) != 0 ? what[7] : null); break;
            case 4: Unload(p); break;
            default: p.State = LoadState.Error; break;
        }
        TellPercent(wasRunning && !IsRunning);
    }

    /// <summary>
    /// Whether a program was made for another product. A device cannot do anything with that. Which program is for which product stands in the
    /// project, and one that is not there may be right. So may one that is not said to be any.
    /// </summary>
    private bool IsForeign(byte[] program)
    {
        if (program.All(b => b == 0)) return false;
        var others = Line.Devices.Select(d => d.Info).Where(i => IsSameProgram(i.Program, program)).ToList();
        return others.Count > 0 && !others.Exists(IsLike);
    }

    /// <summary>Whether it can do what a device of the project does: it is the same product, or another one with the same program, as in another colour.</summary>
    private bool IsLike(DeviceInfo other) => IsSameProgram(other.Program, Info.Program) || Info.Order != "" && other.Order == Info.Order && other.Program.Take(2).SequenceEqual(Info.Program.Take(2));

    /// <summary>The manufacturer and the number count. After them comes the version.</summary>
    private static bool IsSameProgram(byte[] one, byte[] other) => one.Take(4).SequenceEqual(other.Take(4));

    private void Unload(Part p)
    {
        p.Unload();
        _loading.Remove(p);
    }

    /// <summary>How it puts something back to what it was in the box.</summary>
    /// <returns>Null when it does not know how to do that.</returns>
    private Action? Reset(byte what)
    {
        return what switch
        {
            1 => () => { },
            2 => () => { EmptyAll(); Address = NoAddress; },
            3 => () => Address = NoAddress,
            // In the middle of a download the program only begins anew. The parameters are written after that, and the rest may be left out.
            4 or 5 => () => { if (_parts[4].State == LoadState.Loaded) Empty(_parts[4]); },
            6 => () => { foreach (var p in _parts.Skip(1).Take(2)) Empty(p); },
            7 => EmptyAll,
            _ => null,
        };
        static void Empty(Part p) => Array.Clear(p.Data, 0, p.Data.Length);
        void EmptyAll()
        {
            Stop();
            foreach (var p in _parts)
            {
                p.Clear();
                _loading.Remove(p);
            }
            for (var i = 0; i < _keys.Length; i++) _keys[i] = Open;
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
