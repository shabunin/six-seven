namespace SixSeven.Virtual;

/// <summary>
/// A device as it comes out of its box: it has a serial number, a programming button and an empty memory. What it does it knows from
/// what is loaded into it. It is one of System B on twisted pair, as most new devices are (mask 07B0).
/// </summary>
/// <remarks>Loading it, asking it and restarting it are in the other half of the class. It knows nothing of Data Secure.</remarks>
public sealed partial class VirtualDevice : IOnTheLine
{
    /// <summary>What a device has for an address before it gets one.</summary>
    public const ushort NoAddress = 0xFFFF;

    // Null while it does not work.
    private DeviceProgram? _program, _planned;
    // What the project has told when it was loaded. The project can be another one after that, and the device stays what it is.
    private DeviceInfo _loadedWith;
    // Something was loaded since it has begun to work.
    private bool _isNew;
    private Difference? _differences;

    /// <summary>Puts a new device on a line.</summary>
    /// <param name="info">What the project tells of it. Without that it can be loaded too, but nothing has a name.</param>
    /// <param name="serial">The serial number that it had before. A new one, or one whose number another device has, gets one that nobody has.</param>
    public VirtualDevice(VirtualLine line, DeviceInfo info, byte[]? serial = null)
    {
        (Line, Info, _loadedWith) = (line, info, info);
        Serial = serial is { Length: 6 } && serial.Any(b => b != 0) && IsFree(serial) ? serial : NewNumber();
        line.Add(this);
    }

    private bool IsFree(byte[] number) => Line.Devices.All(d => !d.Serial.SequenceEqual(number));
    private byte[] NumberOf(int id) => [Info.Program[0], Info.Program[1], (byte)(id >> 24), .. Two(id >> 8), (byte)id];

    private byte[] NewNumber()
    {
        for (var id = Info.Id; ; id += 1 << 24) if (NumberOf(id) is var number && IsFree(number)) return number;
    }

    /// <summary>Whether a new device in its place gets the same serial number. It does not after two devices have changed their places.</summary>
    public bool HasUsualNumber => Serial.SequenceEqual(NumberOf(Info.Id));

    public VirtualLine Line { get; }
    /// <summary>Its manufacturer has given it this number, and nobody can change it. The first two bytes are the manufacturer.</summary>
    public byte[] Serial { get; }
    /// <summary>What the project tells of it now.</summary>
    public DeviceInfo Info { get; private set; }
    public ushort Address { get; private set; } = NoAddress;

    /// <summary>The red light beside the programming button.</summary>
    public bool IsProgramming { get; private set; }
    public void PressProgrammingButton() => LightUp(!IsProgramming);
    private void LightUp(bool isOn)
    {
        if (IsProgramming == isOn) return;
        IsProgramming = isOn;
        Changed?.Invoke(this);
    }

    /// <summary>Whether its program works. It does when all is loaded, and stands still while something is.</summary>
    public bool IsRunning => _program != null;
    /// <summary>The group objects of the loaded program. There are none while it does not run.</summary>
    public IEnumerable<GroupObject> Objects => _program?.Objects.Values ?? Enumerable.Empty<GroupObject>();
    /// <summary>What people see of it: its lamps, blinds and buttons.</summary>
    public IReadOnlyList<Thing> Things => _program?.Things ?? [];
    /// <summary>What people will see of it after a download of the project as it is now. They do nothing yet.</summary>
    public IReadOnlyList<Thing> Planned => Plan?.Things ?? [];
    private DeviceProgram? Plan => _planned ??= Enumerable.Range(1, 3).All(Info.Parts.ContainsKey) ? new(this, Info, p => Info.Parts.TryGetValue(p, out var part) ? part.Data : []) : null;

    /// <summary>What can be seen of it from outside has changed: its address, its light, its names, or what is loaded.</summary>
    public event Action<VirtualDevice>? Changed;

    /// <summary>The project tells something else of it now, or it is another device of the project. Its names change at once, and all others when somebody loads it.</summary>
    public void Learn(DeviceInfo info)
    {
        (Info, _planned, _differences) = (info, null, null);
        var known = info.Objects.GroupBy(o => o.Number).ToDictionary(g => g.Key, g => g.First());
        foreach (var o in Objects) if (known.TryGetValue(o.Number, out var i)) o.Learn(i);
        Changed?.Invoke(this);
    }

    /// <summary>In what it is otherwise than the project has it. A download makes it the same. One that does not run can have the address or the program of another device.</summary>
    public Difference Differences => _differences ??= Compare();

    private Difference Compare()
    {
        // One without an address is not wrong, as long as nothing works in it.
        var all = Address == Info.Address || _program == null && Address == NoAddress ? Difference.None : Difference.Address;
        // Who loads it need not say which program that is.
        if (_parts[4].Program.Any(b => b != 0) && !_parts[4].Program.SequenceEqual(Info.Program)) return all | Difference.Program;
        if (_program == null) return all;
        if (Plan is { } plan && !plan.IsSame(_program)) all |= Difference.Groups;
        if (Info.Parts.TryGetValue(4, out var p) && !IsSame(p, _parts[4].Data)) all |= Difference.Parameters;
        return all;
    }

    private static bool IsSame(PartInfo plan, byte[] data)
    {
        if (plan.Data.Length != data.Length) return false;
        for (var i = 0; i < data.Length; i++) if (plan.Data[i] != data[i] && plan.Known?[i] != false) return false;
        return true;
    }

    /// <summary>What a part of it is called now, or what it was called when it was loaded.</summary>
    internal ChannelInfo? NameOf(string channel, DeviceProgram of) => Info.Channels.TryGetValue(channel, out var name) ? name : of.NameOf(channel);

    /// <summary>Takes it off its line.</summary>
    public void Remove()
    {
        Stop();
        Leave();
        _givesUp?.Dispose();
        Line.Remove(this);
    }

    // ------------------------------------------------------------ the program

    /// <summary>Begins to work with what is loaded.</summary>
    private void Start()
    {
        Stop();
        if (Enumerable.Range(1, 4).Any(p => _parts[p].State != LoadState.Loaded)) return;
        // Who loads it does that with the project as it is now.
        if (_isNew) (_loadedWith, _isNew) = (Info, false);
        EndLoading();
        _program = new(this, _loadedWith, p => _parts[p].Data);
        foreach (var o in Objects.Where(o => o.Talks && o.AsksAtStart && o.Addresses.Count > 0)) Line.Say(new(Address, o.Addresses[0], true, Frame.Pack(Service.GroupRead, 0), o.Priority), this);
    }

    private void Stop()
    {
        foreach (var t in Things) t.Stop();
        (_program, _differences) = (null, null);
    }

    // ------------------------------------------------------------ telegrams

    private List<GroupObject>? LinkedTo(ushort address) => _program?.Links.TryGetValue(address, out var some) == true ? some : null;

    bool IOnTheLine.IsMeant(Frame f) => !f.IsGroup ? f.To == Address : f.To == 0 || LinkedTo(f.To) != null;

    void IOnTheLine.Hear(Frame f)
    {
        if (!f.IsGroup) { if (f.To == Address) Talk(f); }
        else if (f.To == 0) HearAll(f);
        else HearGroup(f, null);
    }

    private void HearGroup(Frame f, GroupObject? sender)
    {
        if (LinkedTo(f.To) is not { } linked) return;
        var some = linked.Where(o => o.Talks && o != sender).ToList();
        switch (f.Service)
        {
            case Service.GroupRead:
                if (some.Find(o => o.IsReadable) is { } asked) Line.Say(new(Address, f.To, true, asked.Pack(Service.GroupResponse), asked.Priority), this);
                break;
            case Service.GroupWrite: foreach (var o in some.Where(o => o.IsWritable)) o.Take(f); break;
            case Service.GroupResponse: foreach (var o in some.Where(o => o.Updates)) o.Take(f); break;
        }
    }

    internal void Send(GroupObject o)
    {
        // What was planned is no part of what works.
        if (!Has(o) || !o.Talks || !o.Transmits || o.Addresses.Count == 0) return;
        var f = new Frame(Address, o.Addresses[0], true, o.Pack(Service.GroupWrite), o.Priority);
        Line.Say(f, this);
        // Other objects of the same device can have the same group address.
        HearGroup(f, o);
    }

    internal bool Has(GroupObject o) => _program != null && _program.Objects.TryGetValue(o.Number, out var own) && own == o;

    // ------------------------------------------------------------ without power

    /// <summary>What it keeps when the power is off.</summary>
    public DeviceState Save() => new()
    {
        Serial = [.. Serial],
        Address = Address,
        Keys = [.. _keys],
        Parts = [.. _parts.Skip(1).Select(p => new PartState(p.State, p.Program, [.. p.Data]))],
        Objects = [.. _loadedWith.Objects],
        // Nobody asks for the others.
        Parameters = [.. _loadedWith.Parameters.Where(p => Thing.Uses(p.Name))],
        Channels = _loadedWith.Channels.ToDictionary(c => c.Key, c => c.Value),
    };

    /// <summary>Gives a new device what it has kept, and lets it begin.</summary>
    /// <returns>False when that is broken. Then it stays as it came out of its box.</returns>
    public bool Restore(DeviceState state)
    {
        if (state.Keys.Length != _keys.Length || state.Parts.Length != _parts.Length - 1 || state.Parts.Where((p, i) => p.Program is not { Length: 5 } || p.Data == null || p.Data.Length > _parts[i + 1].Room).Any()) return false;
        Stop();
        Address = state.Address;
        state.Keys.CopyTo(_keys, 0);
        for (var i = 0; i < state.Parts.Length; i++) _parts[i + 1].Take(state.Parts[i]);
        _loadedWith = new() { Objects = state.Objects, Parameters = state.Parameters, Channels = state.Channels };
        _isNew = false;
        Start();
        Changed?.Invoke(this);
        return true;
    }

    public override string ToString() => $"{(Address == NoAddress ? "–" : Virtual.Address.Individual(Address))} {Info.Name}";
}
