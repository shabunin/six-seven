namespace SixSeven.Bus.Tests;

/// <summary>
/// A coupler between two lines, which lets through what the specification says (Resources 4.5, Network Layer 2.4): by its
/// own address, by its settings, and by its filter table, but only while that is loaded.
/// </summary>
internal sealed class VirtualCoupler
{
    public const ushort Router = 6;
    private const int TableStart = 0x0200;
    /// <summary>The router object that has the filter table; null for the old couplers, which have no such objects.</summary>
    private readonly byte? _router;

    public VirtualDevice Device { get; }
    /// <summary>The line above: the main line for a line coupler, the backbone for an area coupler.</summary>
    public VirtualBus Main { get; }
    public VirtualBus Sub { get; }

    /// <summary>Puts one between two lines. It is as it comes from the factory: loaded, with nothing in its table, or with <paramref name="rest"/> of an earlier project.</summary>
    /// <param name="mask">0910 and 0911, 0912 and 091A, or 2920.</param>
    public VirtualCoupler(ushort mask, ushort address, VirtualBus main, VirtualBus sub, params ushort[] rest)
    {
        (Device, Main, Sub) = (new VirtualDevice(address) { Mask = mask }, main, sub);
        main.Couplers.Add(this);
        sub.Couplers.Add(this);
        Device.Set(0, 1, 4, 2, 0, 0);
        Device.Set(0, 11, 22, 6, 0, 0xFA, 9, 9, 9, 9);
        Device.Set(0, 12, 4, 2, 0, 0xFA);
        Device.Set(0, 14, 5, 1, 0);
        Device.Set(0, 54, 2, 1, 0);
        switch (mask)
        {
            case 0x0912 or 0x091A:
                _router = 1;
                foreach (var (id, value) in new (byte, byte)[] { (52, 0x77), (53, 0x77), (54, 0x17), (55, 0x17) }) Device.Set(1, id, 17, 1, value);
                break;
            case 0x2920:
                _router = 2;
                Machine(0);
                Device.Set(1, 1, 4, 2, 0, (byte)Router);
                Device.Set(1, 61, 4, 2, 0, 6);
                Device.Set(2, 27, 25, 8, 0, 0, 0, 0, 0, 0, 0, 0);
                Device.Set(2, 67, 50, 1, 0);
                break;
        }
        if (_router is { } r)
        {
            Device.Set(r, 1, 4, 2, 0, (byte)Router);
            Machine(r);
            if (mask == 0x2920) Device.Properties[(r, 7)].Data[2] = 0x20;
            Device.Functions[(r, 56)] = d =>
            {
                if (d is not [0, 1]) return [0xFF, d[1]];
                Table.Clear();
                Clears++;
                return [0, 1];
            };
            Device.FunctionStates[(r, 56)] = d => [(byte)(Table.IndexOfAnyExcept((byte)0) < 0 ? 0 : 0xFF), d[1]];
        }
        foreach (var g in rest) Table[g >> 3] |= (byte)(1 << (g & 7));

        void Machine(byte index)
        {
            Device.Set(index, 5, 2, 1, 1);
            Device.Set(index, 7, 9, 4, 0, 0, 0, 0);
        }
    }

    /// <summary>How often its table was cleared by the function for that.</summary>
    public int Clears { get; private set; }
    public byte State(byte index) => Device.Properties[(index, 5)].Data[0];
    public string Property(byte index, byte id) => Convert.ToHexString(Device.Properties[(index, id)].Data);

    /// <summary>A bit for each group address; the old ones have it up to 13/7/255 only.</summary>
    public Span<byte> Table => Device.Mask == 0x2920 ? Device.Loaded(2, 0x2000) : Device.FilterMemory.AsSpan(TableStart, _router == null ? 0x0E00 : 0x2000);
    public bool IsInTable(ushort group) => group >> 3 < Table.Length && (Table[group >> 3] & 1 << (group & 7)) != 0;
    public IEnumerable<ushort> InTable => Enumerable.Range(0, 0x10000).Select(g => (ushort)g).Where(IsInTable);

    /// <summary>What comes out at the other side.</summary>
    public Telegram? Pass(Telegram t, bool isFromMain)
    {
        if (t.Hops == 0 || !Goes(t, isFromMain)) return null;
        return new() { Source = t.Source, Destination = t.Destination, IsGroup = t.IsGroup, Priority = t.Priority, Hops = (byte)(t.Hops == 7 ? 7 : t.Hops - 1), Content = t.Content };
    }

    private bool Goes(Telegram t, bool isFromMain)
    {
        // There is a setting for each direction, by the side that a telegram comes from.
        int Setting(byte forMain, int usual) => _router is { } r && Device.Properties.TryGetValue((r, (byte)(isFromMain ? forMain : forMain + 1)), out var p) ? p.Data[0] : usual;
        if (t.IsGroup && t.Destination == 0) return (Setting(52, 0x77) & 8) == 0;
        if (t.IsGroup)
        {
            if (Device.Mask == 0x2920 && Device.Properties[(2, 67)].Data[0] == 0) return true;
            var setting = Setting(54, Device.Mask == 0x2920 ? 0x1F : 0x17);
            return (t.Destination <= 0x6FFF ? setting & 3 : setting >> 2 & 3) switch { 1 => true, 3 => (_router is not { } r || State(r) == 1) && IsInTable(t.Destination), _ => false };
        }
        if (t.Destination == Device.Address) return false;
        var behind = Device.Address & ((Device.Address & 0x0F00) == 0 ? 0xF000 : 0xFF00);
        var isInside = (t.Destination & ((Device.Address & 0x0F00) == 0 ? 0xF000 : 0xFF00)) == behind;
        return (Setting(52, 0x77) & 3) switch { 1 => true, 3 => isFromMain == isInside, _ => false };
    }
}
