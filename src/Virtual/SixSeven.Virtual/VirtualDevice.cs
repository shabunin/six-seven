namespace SixSeven.Virtual;

/// <summary>
/// A device as it comes out of its box: it has a serial number, a programming button and an empty memory. What it does it knows from
/// what is loaded into it. It is one of System B on twisted pair, as most new devices are (mask 07B0).
/// </summary>
/// <remarks>
/// Loading it, asking it and restarting it are in the other half of the class. It knows nothing of Data Secure, and has no more memory
/// than 64 KB.
/// </remarks>
public sealed partial class VirtualDevice : IOnTheLine
{
    /// <summary>What a device has for an address before it gets one.</summary>
    public const ushort NoAddress = 0xFFFF;

    private readonly Dictionary<ushort, List<GroupObject>> _links = [];
    private readonly SortedDictionary<int, GroupObject> _objects = [];
    private readonly List<Thing> _things = [];

    /// <summary>Puts a new device on a line.</summary>
    /// <param name="info">What the project tells of it. Without that it can be loaded too, but nothing has a name.</param>
    public VirtualDevice(VirtualLine line, DeviceInfo info)
    {
        (Line, Info) = (line, info);
        line.Add(this);
    }

    public VirtualLine Line { get; }
    public DeviceInfo Info { get; }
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
    public bool IsRunning { get; private set; }
    /// <summary>The group objects of the loaded program. There are none while it does not run.</summary>
    public IEnumerable<GroupObject> Objects => _objects.Values;
    /// <summary>What people see of it: its lamps, blinds and buttons.</summary>
    public IReadOnlyList<Thing> Things => _things;

    /// <summary>What can be seen of it from outside has changed: its address, its light, or what is loaded.</summary>
    public event Action<VirtualDevice>? Changed;

    // ------------------------------------------------------------ the program

    /// <summary>Begins to work with what is loaded.</summary>
    private void Start()
    {
        Stop();
        if (Enumerable.Range(1, 4).Any(p => _parts[p].State != LoadState.Loaded)) return;
        IsRunning = true;
        // The first word of a table tells how much is in it. It may be wrong, but it does not reach beyond the table.
        int Count(int part, int size) => Math.Min(Word(part, 0), Math.Max(0, _parts[part].Size - 2) / size);
        var known = Info.Objects.GroupBy(o => o.Number).ToDictionary(g => g.Key, g => g.First());
        for (int n = 1, all = Count(3, 2); n <= all; n++)
            if (Word(3, n) is not 0 and var word) _objects[n] = new(this, n, word, known.TryGetValue(n, out var i) ? i : null);
        for (int n = 0, all = Count(2, 4), addresses = Count(1, 2); n < all; n++)
        {
            // An entry has the place of a group address in the other table, and the number of an object.
            var (place, number) = (Word(2, 1 + 2 * n), Word(2, 2 + 2 * n));
            if (place < 1 || place > addresses || !_objects.TryGetValue(number, out var o)) continue;
            var address = (ushort)Word(1, place);
            o.Link(address);
            if (!_links.TryGetValue(address, out var some)) _links[address] = some = [];
            some.Add(o);
        }
        foreach (var c in _objects.Values.GroupBy(o => o.Channel)) _things.Add(Thing.Of(new Channel(this, c.Key, [.. c])));
        foreach (var o in _objects.Values.Where(o => o.Talks && o.AsksAtStart && o.Addresses.Count > 0)) Line.Say(new(Address, o.Addresses[0], true, Frame.Pack(Service.GroupRead, 0), o.Priority), this);
    }

    private void Stop()
    {
        foreach (var t in _things) t.Stop();
        _things.Clear();
        _objects.Clear();
        _links.Clear();
        IsRunning = false;
    }

    // ------------------------------------------------------------ telegrams

    bool IOnTheLine.IsMeant(Frame f) => !f.IsGroup ? f.To == Address : f.To == 0 || _links.ContainsKey(f.To);

    void IOnTheLine.Hear(Frame f)
    {
        if (!f.IsGroup) { if (f.To == Address) Talk(f); }
        else if (f.To == 0) HearAll(f);
        else HearGroup(f, null);
    }

    private void HearGroup(Frame f, GroupObject? sender)
    {
        if (!_links.TryGetValue(f.To, out var linked)) return;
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
        if (!IsRunning || !o.Talks || !o.Transmits || o.Addresses.Count == 0) return;
        var f = new Frame(Address, o.Addresses[0], true, o.Pack(Service.GroupWrite), o.Priority);
        Line.Say(f, this);
        // Other objects of the same device can have the same group address.
        HearGroup(f, o);
    }

    public override string ToString() => $"{(Address == NoAddress ? "–" : Virtual.Address.Individual(Address))} {Info.Name}";
}
