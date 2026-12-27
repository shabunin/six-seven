namespace SixSeven.Virtual;

/// <summary>
/// What the memory of a device makes of it: its group objects, which of them hear which group address, and what people see of them. The
/// memory can be that of a device, or the one that a project wants it to have.
/// </summary>
internal sealed class DeviceProgram
{
    private readonly DeviceInfo _info;
    private readonly Func<int, byte[]> _part;

    /// <param name="info">What was known of the device when this memory was made.</param>
    /// <param name="part">Gives a part of the memory by its number.</param>
    public DeviceProgram(VirtualDevice device, DeviceInfo info, Func<int, byte[]> part)
    {
        (_info, _part) = (info, part);
        var known = info.Objects.GroupBy(o => o.Number).ToDictionary(g => g.Key, g => g.First());
        for (int n = 1, all = Count(3, 2); n <= all; n++)
            if (Word(3, n) is not 0 and var word) Objects[n] = new(device, n, word, known.TryGetValue(n, out var i) ? i : null);
        for (int n = 0, all = Count(2, 4), addresses = Count(1, 2); n < all; n++)
        {
            // An entry has the place of a group address in the other table, and the number of an object.
            var (place, number) = (Word(2, 1 + 2 * n), Word(2, 2 + 2 * n));
            if (place < 1 || place > addresses || !Objects.TryGetValue(number, out var o)) continue;
            var address = (ushort)Word(1, place);
            o.Link(address);
            if (!Links.TryGetValue(address, out var some)) Links[address] = some = [];
            some.Add(o);
        }
        Things = [.. Objects.Values.GroupBy(o => o.Channel).Select(c => Thing.Of(new Channel(device, this, c.Key, [.. c])))];
    }

    public SortedDictionary<int, GroupObject> Objects { get; } = [];
    public Dictionary<ushort, List<GroupObject>> Links { get; } = [];
    public IReadOnlyList<Thing> Things { get; }

    private int Word(int part, int index) => _part(part) is var p && 2 * index + 1 < p.Length ? p[2 * index] << 8 | p[2 * index + 1] : 0;
    // The first word of a table tells how much is in it. It may be wrong, but it does not reach beyond the table.
    private int Count(int part, int size) => Math.Min(Word(part, 0), Math.Max(0, _part(part).Length - 2) / size);

    /// <summary>What is known of the parameters of a channel, each with the value that it has in the memory.</summary>
    public IEnumerable<(ParameterInfo Info, long Value)> Parameters(string channel)
    {
        var data = _part(4);
        foreach (var p in _info.Parameters)
        {
            if (p.Channel != channel || p.Size is < 1 or > 32 || p.Bit + p.Size > 8L * data.Length) continue;
            var value = 0L;
            for (var b = p.Bit; b < p.Bit + p.Size; b++) value = value << 1 | (uint)(data[b / 8] >> 7 - b % 8 & 1);
            yield return (p, value);
        }
    }

    public ChannelInfo? NameOf(string channel) => _info.Channels.TryGetValue(channel, out var name) ? name : null;

    /// <summary>
    /// Whether the group objects do the same on the bus. The tables need not be the same for that: the order of the group addresses is the
    /// business of who makes them, and an object without any does nothing.
    /// </summary>
    public bool IsSame(DeviceProgram other)
    {
        static Dictionary<int, GroupObject> Linked(DeviceProgram p) => p.Objects.Values.Where(o => o.Addresses.Count > 0).ToDictionary(o => o.Number);
        var (one, two) = (Linked(this), Linked(other));
        return one.Count == two.Count && one.All(o => two.TryGetValue(o.Key, out var same) && same.IsSame(o.Value));
    }
}
