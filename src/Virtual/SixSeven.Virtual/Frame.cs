namespace SixSeven.Virtual;

/// <summary>The services of the application layer that are known here, with their numbers of 10 bits. Those of 4 bits have zeros in the rest.</summary>
public enum Service
{
    GroupRead = 0x000, GroupResponse = 0x040, GroupWrite = 0x080,
    AddressWrite = 0x0C0, AddressRead = 0x100, AddressResponse = 0x140,
    AdcRead = 0x180, AdcResponse = 0x1C0,
    SystemParameterRead = 0x1C8, SystemParameterResponse = 0x1C9,
    FarMemoryWrite = 0x1FB, FarMemoryWritten = 0x1FC, FarMemoryRead = 0x1FD, FarMemoryResponse = 0x1FE,
    MemoryRead = 0x200, MemoryResponse = 0x240, MemoryWrite = 0x280,
    DescriptorRead = 0x300, DescriptorResponse = 0x340, Restart = 0x380,
    Authorize = 0x3D1, AuthorizeResponse = 0x3D2, KeyWrite = 0x3D3, KeyResponse = 0x3D4,
    PropertyRead = 0x3D5, PropertyResponse = 0x3D6, PropertyWrite = 0x3D7, DescriptionRead = 0x3D8, DescriptionResponse = 0x3D9,
    SerialRead = 0x3DC, SerialResponse = 0x3DD, SerialWrite = 0x3DE,
}

/// <summary>What a telegram is in the transport layer.</summary>
public enum Transport { Data, Numbered, Connect, Disconnect, Ack, Nak }

public enum Priority { System, Normal, Urgent, Low }

/// <summary>A telegram.</summary>
/// <param name="From">The address of who sends it.</param>
/// <param name="To">A group address or the address of a device; 0 with <paramref name="IsGroup"/> is for everyone.</param>
/// <param name="Content">The first byte has the transport and 2 bits of the service. Then come the rest of the service and the data.</param>
public sealed record Frame(ushort From, ushort To, bool IsGroup, byte[] Content, Priority Priority = Priority.System, int Hops = 6)
{
    public Transport Transport => (Content[0] & 0xC0) switch
    {
        0x80 => (Content[0] & 1) == 0 ? Transport.Connect : Transport.Disconnect,
        0xC0 => (Content[0] & 1) == 0 ? Transport.Ack : Transport.Nak,
        0x40 => Transport.Numbered,
        _ => Transport.Data,
    };

    /// <summary>The number within a connection.</summary>
    public int Number => Content[0] >> 2 & 15;

    /// <summary>Null when it only opens or keeps a connection.</summary>
    public Service? Service
    {
        get
        {
            if (Transport is not (Transport.Data or Transport.Numbered) || Content.Length < 2) return null;
            var all = (Content[0] & 3) << 8 | Content[1];
            return (Service)((all & 0x3C0) is 0x2C0 or 0x3C0 || all is >= 0x1C8 and < 0x200 ? all : all & 0x3C0);
        }
    }

    /// <summary>The 6 bits beside a short service: a small value or a count.</summary>
    public int Small => Content.Length < 2 ? 0 : Content[1] & 0x3F;
    /// <summary>What comes after the service.</summary>
    public byte[] Data => Content.Skip(2).ToArray();
    /// <summary>The value of a group telegram. One of up to 6 bits is within the byte of the service.</summary>
    public byte[] Value => Content.Length == 2 ? [(byte)Small] : Data;

    // ------------------------------------------------------------ making

    public static byte[] Pack(Service service, int small, params byte[] data) => [(byte)((int)service >> 8), (byte)((int)service | small & 0x3F), .. data];
    /// <summary>The same content within a connection.</summary>
    public static byte[] Numbered(byte[] content, int number) => [(byte)(content[0] & 3 | 0x40 | (number & 15) << 2), .. content.Skip(1)];
    public static byte[] Control(Transport what, int number = 0) =>
    [
        what switch
        {
            Transport.Connect => 0x80,
            Transport.Disconnect => 0x81,
            Transport.Ack => (byte)(0xC2 | (number & 15) << 2),
            Transport.Nak => (byte)(0xC3 | (number & 15) << 2),
            _ => throw new ArgumentOutOfRangeException(nameof(what)),
        },
    ];

    // ------------------------------------------------------------ the common form (cEMI), in which interfaces pass them on

    public const byte Request = 0x11, Indication = 0x29, Confirmation = 0x2E;

    /// <param name="code">Whether it is asked for, comes from the line, or was sent.</param>
    /// <param name="isFailed">Nobody has acknowledged it.</param>
    public byte[] ToCemi(byte code, bool isFailed = false) =>
    [
        code, 0,
        // A longer one has another form on the line. The other bits: it is not a repetition, and no system broadcast.
        (byte)((Content.Length <= 16 ? 0x80 : 0) | 0x30 | (int)Priority << 2 | (isFailed ? 1 : 0)),
        (byte)((IsGroup ? 0x80 : 0) | (Hops & 7) << 4),
        (byte)(From >> 8), (byte)From, (byte)(To >> 8), (byte)To,
        (byte)(Content.Length - 1), .. Content,
    ];

    // ------------------------------------------------------------ on the line

    /// <summary>What a device answers on the line to a frame that it has got.</summary>
    public const byte Acknowledged = 0xCC;

    /// <summary>The bytes that go over a twisted pair (TP1), with the checksum at the end. A long one has another form.</summary>
    /// <param name="isRepeated">It was said before, and nobody has acknowledged it.</param>
    public byte[] ToLine(bool isRepeated = false)
    {
        var control = 0x10 | (isRepeated ? 0 : 0x20) | (int)Priority << 2;
        var way = (IsGroup ? 0x80 : 0) | (Hops & 7) << 4;
        byte[] who = [(byte)(From >> 8), (byte)From, (byte)(To >> 8), (byte)To];
        byte[] all = Content.Length <= 16
            ? [(byte)(control | 0x80), .. who, (byte)(way | Content.Length - 1), .. Content]
            : [(byte)control, (byte)way, .. who, (byte)(Content.Length - 1), .. Content];
        return [.. all, (byte)~all.Aggregate(0, (sum, b) => sum ^ b)];
    }

    /// <summary>Null when it is none, or is broken.</summary>
    public static Frame? FromCemi(byte[] all, int at)
    {
        if (all.Length < at + 2 || all[at] is not (Request or Indication or Confirmation)) return null;
        // What an interface adds, such as the time, is skipped.
        var f = at + 2 + all[at + 1];
        if (all.Length < f + 8 || all.Length != f + 8 + all[f + 6]) return null;
        ushort Word(int i) => (ushort)(all[f + i] << 8 | all[f + i + 1]);
        return new(Word(2), Word(4), (all[f + 1] & 0x80) != 0, all.Skip(f + 7).ToArray(), (Priority)(all[f] >> 2 & 3), all[f + 1] >> 4 & 7);
    }

    public override string ToString()
    {
        var to = !IsGroup ? Address.Individual(To) : To == 0 ? "all" : Address.Group(To);
        return $"{Address.Individual(From)} → {to} {(Service is { } s ? $"{s}" : Transport is Transport.Ack or Transport.Nak ? $"{Transport} {Number}" : $"{Transport}")}{(Content.Length > 1 ? $" {BitConverter.ToString(Value)}" : "")}";
    }
}

/// <summary>Addresses as people write them.</summary>
public static class Address
{
    public static string Individual(int a) => $"{a >> 12}.{a >> 8 & 15}.{a & 255}";
    public static string Group(int a) => $"{a >> 11}/{a >> 8 & 7}/{a & 255}";
}
