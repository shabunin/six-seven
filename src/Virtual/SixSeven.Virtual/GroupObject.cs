namespace SixSeven.Virtual;

/// <summary>A group object of a device, as the loaded tables have it: its size, its flags and its group addresses.</summary>
public sealed class GroupObject
{
    private static readonly int[] Sizes = [1, 1, 1, 1, 1, 1, 1, 1, 2, 3, 4, 6, 8, 10, 14, 5, 7, 9, 11, 12, 13];

    private readonly VirtualDevice _device;
    // The low byte tells the size. Two bits of the high one are the priority, and the others the flags.
    private readonly int _word;
    private readonly List<ushort> _addresses = [];
    private ObjectInfo? _info;

    internal GroupObject(VirtualDevice device, int number, int word, ObjectInfo? info)
    {
        (_device, Number, _word) = (device, number, word);
        // One with values of another size is not the one that the project tells of.
        _info = info?.Type.Fits(SizeCode) == true ? info : null;
        Type = _info?.Type is { Main: > 0 } told ? told : DataType.OfSize(SizeCode);
        var code = SizeCode;
        Value = new byte[code < Sizes.Length ? Sizes[code] : code - 6];
    }

    private int SizeCode => _word & 0xFF;
    internal bool IsShort => SizeCode < 7;
    internal Priority Priority => (Priority)(_word >> 8 & 3);

    public int Number { get; }
    public DataType Type { get; }
    /// <summary>Which part of the device it belongs to.</summary>
    public string Channel => _info?.Channel ?? "";
    public string Text => _info?.Text ?? $"Object {Number}";
    /// <summary>The project calls it something else now. When it is for something else there, it keeps the name that it was loaded with.</summary>
    internal void Learn(ObjectInfo now) { if (_info != null && now.Channel == _info.Channel && now.Type == _info.Type) _info = now; }

    /// <summary>Whether it takes part at all. Who loads a device sets this only for objects that have a group address.</summary>
    public bool Talks => (_word & 1 << 10) != 0;
    /// <summary>It answers when somebody asks for its value.</summary>
    public bool IsReadable => (_word & 1 << 11) != 0;
    /// <summary>It takes values from the bus.</summary>
    public bool IsWritable => (_word & 1 << 12) != 0;
    /// <summary>The device asks for its value when it starts.</summary>
    public bool AsksAtStart => (_word & 1 << 13) != 0;
    /// <summary>It sends its value when that changes in the device.</summary>
    public bool Transmits => (_word & 1 << 14) != 0;
    /// <summary>It takes a value also from an answer to somebody else.</summary>
    public bool Updates => (_word & 1 << 15) != 0;

    /// <summary>The group addresses. It sends to the first one, and hears all.</summary>
    public IReadOnlyList<ushort> Addresses => _addresses;
    internal void Link(ushort address) => _addresses.Add(address);
    /// <summary>Whether another one does the same on the bus. Which of the group addresses is the first one matters, and the order of the others does not.</summary>
    internal bool IsSame(GroupObject other) => _word == other._word && _addresses[0] == other._addresses[0] && _addresses.Count == other._addresses.Count && !_addresses.Except(other._addresses).Any();

    /// <summary>What it has now. One of less than a byte is in the low bits.</summary>
    public byte[] Value { get; private set; }
    /// <summary>The value in words.</summary>
    public string Shown => Type.Show(Value);

    /// <summary>A value has come from the bus. It may be the same as before.</summary>
    public event Action<byte[]>? Heard;
    /// <summary>It has a value, from the bus or from the device itself.</summary>
    public event Action<GroupObject>? Changed;

    /// <summary>Gives it a value from within the device, and sends it when the object does that.</summary>
    public void Send(params byte[] value)
    {
        Set(value);
        _device.Send(this);
    }

    /// <summary>Gives it a value from within the device, which others only get to know when they ask.</summary>
    public void Set(params byte[] value)
    {
        if (value.Length != Value.Length) throw new ArgumentException($"{Text} has values of {Value.Length} bytes, and not of {value.Length}.", nameof(value));
        Value = value;
        Changed?.Invoke(this);
    }

    internal void Take(Frame f)
    {
        // One of another size has another type of value.
        if (f.Value.Length != Value.Length || f.Content.Length == 2 != IsShort) return;
        Value = f.Value;
        Heard?.Invoke(Value);
        Changed?.Invoke(this);
    }

    internal byte[] Pack(Service service) => IsShort ? Frame.Pack(service, Value[0]) : Frame.Pack(service, 0, Value);

    public override string ToString() => $"{Number} {Text}: {Shown}";
}
