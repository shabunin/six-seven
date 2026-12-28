using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace SixSeven.Bus;

/// <summary>Something is wrong with the bus, with the way to it, or with what a device has answered.</summary>
public class BusException(string message, Exception? inner = null) : IOException(message, inner)
{
    /// <summary>True when the bus itself cannot be reached, and not just one device.</summary>
    public bool IsNoBus { get; init; }
    /// <summary>True when a device has refused what was loaded into it.</summary>
    public bool IsLoadError { get; init; }
}

/// <summary>A telegram was held back here, so nothing is known of the device that it was for.</summary>
public sealed class NotSentException(string message) : BusException(message)
{
    /// <summary>Somebody else talks to the device just now, and that will be over. Otherwise it may not be sent at all.</summary>
    public bool IsBusy { get; init; }
}

/// <summary>The addresses of the bus as people write them.</summary>
public static class KnxAddress
{
    public static string Individual(ushort a) => $"{a >> 12}.{a >> 8 & 15}.{a & 255}";
    public static string Group(ushort a) => $"{a >> 11}/{a >> 8 & 7}/{a & 255}";

    public static bool TryIndividual(string text, out ushort address)
    {
        address = 0;
        var parts = text.Trim().Split('.');
        if (parts.Length != 3 || !byte.TryParse(parts[0], out var a) || !byte.TryParse(parts[1], out var l) || !byte.TryParse(parts[2], out var d) || a > 15 || l > 15) return false;
        address = (ushort)(a << 12 | l << 8 | d);
        return true;
    }

    /// <summary>Reads a group address of three levels, of two, or a plain number.</summary>
    public static bool TryGroup(string text, out ushort address)
    {
        address = 0;
        var parts = text.Trim().Split('/');
        var n = new ushort[parts.Length];
        for (var i = 0; i < n.Length; i++) if (!ushort.TryParse(parts[i], out n[i])) return false;
        int? made = n switch
        {
            [<= 31, <= 7, <= 255] => n[0] << 11 | n[1] << 8 | n[2],
            [<= 31, <= 2047] => n[0] << 11 | n[1],
            [_] => n[0],
            _ => null,
        };
        address = (ushort)(made ?? 0);
        return made != null;
    }
}

public enum Priority : byte { System, Normal, Urgent, Low }

/// <summary>What a telegram is in the transport layer.</summary>
public enum TransportKind : byte { Data, NumberedData, Connect, Disconnect, Ack, Nak }

/// <summary>What a telegram does to those who get it.</summary>
public enum TelegramEffect
{
    /// <summary>It only asks something, or a connection needs it to live.</summary>
    Reads,
    /// <summary>It sends a value to a group address.</summary>
    Writes,
    /// <summary>It changes something in a device, or may do that.</summary>
    Changes,
    /// <summary>It is protected with KNX Data Secure. Who has no keys cannot see what it does.</summary>
    Hidden,
}

/// <summary>The services of the application layer, with their numbers of 10 bits. Those of 4 bits have zeros in the rest.</summary>
public enum Service : ushort
{
    GroupValueRead = 0x000, GroupValueResponse = 0x040, GroupValueWrite = 0x080,
    IndividualAddressWrite = 0x0C0, IndividualAddressRead = 0x100, IndividualAddressResponse = 0x140,
    AdcRead = 0x180, AdcResponse = 0x1C0,
    SystemNetworkParameterRead = 0x1C8, SystemNetworkParameterResponse = 0x1C9, SystemNetworkParameterWrite = 0x1CA,
    PropertyExtValueRead = 0x1CC, PropertyExtValueResponse = 0x1CD, PropertyExtValueWriteConfirmed = 0x1CE, PropertyExtValueWriteResponse = 0x1CF,
    PropertyExtValueWriteUnconfirmed = 0x1D0, PropertyExtDescriptionRead = 0x1D2, PropertyExtDescriptionResponse = 0x1D3,
    FunctionPropertyExtCommand = 0x1D4, FunctionPropertyExtState = 0x1D5, FunctionPropertyExtResponse = 0x1D6,
    MemoryExtWrite = 0x1FB, MemoryExtWriteResponse = 0x1FC, MemoryExtRead = 0x1FD, MemoryExtResponse = 0x1FE,
    MemoryRead = 0x200, MemoryResponse = 0x240, MemoryWrite = 0x280,
    UserMemoryRead = 0x2C0, UserMemoryResponse = 0x2C1, UserMemoryWrite = 0x2C2, UserManufacturerInfoRead = 0x2C5, UserManufacturerInfoResponse = 0x2C6,
    FunctionPropertyCommand = 0x2C7, FunctionPropertyState = 0x2C8, FunctionPropertyResponse = 0x2C9,
    DeviceDescriptorRead = 0x300, DeviceDescriptorResponse = 0x340, Restart = 0x380,
    RoutingTableOpen = 0x3C0, RoutingTableRead = 0x3C1, RoutingTableResponse = 0x3C2, RoutingTableWrite = 0x3C3,
    RouterMemoryRead = 0x3C8, RouterMemoryResponse = 0x3C9, RouterMemoryWrite = 0x3CA,
    AuthorizeRequest = 0x3D1, AuthorizeResponse = 0x3D2, KeyWrite = 0x3D3, KeyResponse = 0x3D4,
    PropertyValueRead = 0x3D5, PropertyValueResponse = 0x3D6, PropertyValueWrite = 0x3D7, PropertyDescriptionRead = 0x3D8, PropertyDescriptionResponse = 0x3D9,
    NetworkParameterRead = 0x3DA, NetworkParameterResponse = 0x3DB,
    IndividualAddressSerialNumberRead = 0x3DC, IndividualAddressSerialNumberResponse = 0x3DD, IndividualAddressSerialNumberWrite = 0x3DE,
    DomainAddressWrite = 0x3E0, DomainAddressRead = 0x3E1, DomainAddressResponse = 0x3E2, DomainAddressSelectiveRead = 0x3E3, NetworkParameterWrite = 0x3E4,
    DomainAddressSerialNumberRead = 0x3EC, DomainAddressSerialNumberResponse = 0x3ED, DomainAddressSerialNumberWrite = 0x3EE,
    Secure = 0x3F1,
}

/// <summary>A telegram of the data link layer, with what is in it.</summary>
public sealed class Telegram
{
    public ushort Source { get; init; }
    public ushort Destination { get; init; }
    /// <summary>True when the destination is a group address, or everyone.</summary>
    public bool IsGroup { get; init; }
    public Priority Priority { get; init; } = Priority.Low;
    public byte Hops { get; init; } = 6;
    public bool IsRepeated { get; init; }
    /// <summary>True for one that was sent by this connection, as the bus has confirmed it.</summary>
    public bool IsOwn { get; init; }
    /// <summary>True when nobody has acknowledged it.</summary>
    public bool IsFailed { get; init; }
    /// <summary>True when this telegram was protected with KNX Data Secure.</summary>
    public bool IsSecure { get; init; }
    /// <summary>Who of those at the project has sent it, when that is known.</summary>
    public string? Who { get; init; }
    /// <summary>The frame in the common form as the interface has passed it on. Null for one that was made here, or that was opened.</summary>
    public byte[]? Frame { get; init; }
    /// <summary>The transport and the application layer: the first byte has the transport and 2 bits of the service, then come the rest of it and the data.</summary>
    public byte[] Content { get; init; } = [0];

    public bool IsBroadcast => IsGroup && Destination == 0;

    public TransportKind Kind => (Content[0] & 0xC0) switch
    {
        0x80 => (Content[0] & 1) == 0 ? TransportKind.Connect : TransportKind.Disconnect,
        0xC0 => (Content[0] & 1) == 0 ? TransportKind.Ack : TransportKind.Nak,
        0x40 => TransportKind.NumberedData,
        _ => TransportKind.Data,
    };

    /// <summary>The number within a connection.</summary>
    public int Sequence => Content[0] >> 2 & 15;

    /// <summary>The service, null when there is none, as in what only opens or keeps a connection.</summary>
    public Service? Service
    {
        get
        {
            if (Kind is not (TransportKind.Data or TransportKind.NumberedData) || Content.Length < 2) return null;
            var all = (Content[0] & 3) << 8 | Content[1];
            return (Service)(HasTenBits(all) ? all : all & 0x3C0);
        }
    }

    /// <summary>Whether the number of a service has all of the 10 bits. Otherwise the last 6 of them are for something small.</summary>
    internal static bool HasTenBits(int number) => (number & 0x3C0) is 0x2C0 or 0x3C0 || number is >= 0x1C8 and < 0x200;

    /// <summary>What it does. This is a list of what is known to be harmless: what is not in it changes something, or might.</summary>
    public TelegramEffect Effect => Service switch
    {
        null => TelegramEffect.Reads,
        Bus.Service.GroupValueRead or Bus.Service.IndividualAddressRead or Bus.Service.AdcRead or Bus.Service.DeviceDescriptorRead or Bus.Service.AuthorizeRequest
            or Bus.Service.PropertyValueRead or Bus.Service.PropertyDescriptionRead or Bus.Service.PropertyExtValueRead or Bus.Service.PropertyExtDescriptionRead
            or Bus.Service.FunctionPropertyState or Bus.Service.FunctionPropertyExtState
            or Bus.Service.MemoryRead or Bus.Service.MemoryExtRead or Bus.Service.UserMemoryRead or Bus.Service.UserManufacturerInfoRead or Bus.Service.RoutingTableRead or Bus.Service.RouterMemoryRead
            or Bus.Service.NetworkParameterRead or Bus.Service.SystemNetworkParameterRead or Bus.Service.IndividualAddressSerialNumberRead
            or Bus.Service.DomainAddressRead or Bus.Service.DomainAddressSelectiveRead or Bus.Service.DomainAddressSerialNumberRead => TelegramEffect.Reads,
        Bus.Service.GroupValueWrite or Bus.Service.GroupValueResponse when IsGroup => TelegramEffect.Writes,
        Bus.Service.Secure => TelegramEffect.Hidden,
        _ => TelegramEffect.Changes,
    };

    /// <summary>The 6 bits that small values and counts are in.</summary>
    public int Short => Content.Length < 2 ? 0 : Content[1] & 0x3F;
    /// <summary>What comes after the service.</summary>
    public ReadOnlySpan<byte> Data => Content.Length <= 2 ? [] : Content.AsSpan(2);

    public bool IsGroupValue => IsGroup && Destination != 0 && Service is Bus.Service.GroupValueRead or Bus.Service.GroupValueResponse or Bus.Service.GroupValueWrite;
    /// <summary>True when a value of 6 bits or less is within the byte of the service.</summary>
    public bool IsShortValue => Content.Length == 2;
    /// <summary>The value that is sent to a group address, null when there is none.</summary>
    public byte[]? Value => Service is Bus.Service.GroupValueResponse or Bus.Service.GroupValueWrite ? IsShortValue ? [(byte)Short] : Data.ToArray() : null;

    // ------------------------------------------------------------ making

    private static byte[] Pack(Service service, int small, ReadOnlySpan<byte> data)
    {
        var content = new byte[2 + data.Length];
        BinaryPrimitives.WriteUInt16BigEndian(content, (ushort)((int)service | small & 0x3F));
        data.CopyTo(content.AsSpan(2));
        return content;
    }

    public static Telegram ToGroup(Service service, ushort address, ReadOnlySpan<byte> value = default, bool isShort = false) =>
        new() { Destination = address, IsGroup = true, Content = isShort && value.Length == 1 ? Pack(service, value[0], []) : Pack(service, 0, value) };

    public static Telegram ToAll(Service service, ReadOnlySpan<byte> data = default, byte hops = 6) =>
        new() { IsGroup = true, Priority = Priority.System, Hops = hops, Content = Pack(service, 0, data) };

    public static Telegram To(ushort device, Service service, int small = 0, ReadOnlySpan<byte> data = default) =>
        new() { Destination = device, Priority = Priority.System, Content = Pack(service, small, data) };

    /// <summary>The same within a connection.</summary>
    public Telegram Numbered(int sequence)
    {
        var content = (byte[])Content.Clone();
        content[0] = (byte)(content[0] & 3 | 0x40 | (sequence & 15) << 2);
        return new() { Destination = Destination, Priority = Priority, Hops = Hops, Content = content, Who = Who };
    }

    public static Telegram Control(ushort device, TransportKind kind, int sequence = 0) => new()
    {
        Destination = device,
        Priority = Priority.System,
        Content = [(byte)(kind switch
        {
            TransportKind.Connect => 0x80,
            TransportKind.Disconnect => 0x81,
            TransportKind.Ack => 0xC2 | (sequence & 15) << 2,
            TransportKind.Nak => 0xC3 | (sequence & 15) << 2,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        })],
    };

    // ------------------------------------------------------------ the common form (cEMI)

    public const byte Request = 0x11, Indication = 0x29, Confirmation = 0x2E;

    /// <summary>Writes it as an interface wants it.</summary>
    public byte[] ToFrame(byte code)
    {
        var f = new byte[9 + Content.Length];
        f[0] = code;
        // No repetition of it that the bus does not need, and no system broadcast.
        f[2] = (byte)((Content.Length <= 16 ? 0x80 : 0) | (IsRepeated ? 0 : 0x20) | 0x10 | (int)Priority << 2 | (IsFailed ? 1 : 0));
        f[3] = (byte)((IsGroup ? 0x80 : 0) | (Hops & 7) << 4);
        BinaryPrimitives.WriteUInt16BigEndian(f.AsSpan(4), Source);
        BinaryPrimitives.WriteUInt16BigEndian(f.AsSpan(6), Destination);
        f[8] = (byte)(Content.Length - 1);
        Content.CopyTo(f, 9);
        return f;
    }

    /// <summary>Reads one that came from the bus, or that was confirmed; anything else is none.</summary>
    public static bool TryRead(ReadOnlySpan<byte> frame, [NotNullWhen(true)] out Telegram? telegram)
    {
        telegram = null;
        if (frame.Length < 2 || frame[0] is not (Request or Indication or Confirmation)) return false;
        var code = frame[0];
        if (frame.Length < 2 + frame[1]) return false;
        var f = frame[(2 + frame[1])..];
        if (f.Length < 8 || f.Length < 8 + f[6]) return false;
        telegram = new()
        {
            Source = BinaryPrimitives.ReadUInt16BigEndian(f[2..]),
            Destination = BinaryPrimitives.ReadUInt16BigEndian(f[4..]),
            IsGroup = (f[1] & 0x80) != 0,
            Hops = (byte)(f[1] >> 4 & 7),
            Priority = (Priority)(f[0] >> 2 & 3),
            IsRepeated = code == Indication && (f[0] & 0x20) == 0,
            IsOwn = code != Indication,
            IsFailed = code == Confirmation && (f[0] & 1) != 0,
            Content = f.Slice(7, f[6] + 1).ToArray(),
            Frame = frame[..(2 + frame[1] + 8 + f[6])].ToArray(),
        };
        return true;
    }

    /// <summary>The same as it comes back when it was sent.</summary>
    /// <param name="frame">What the interface has confirmed it with.</param>
    public Telegram AsSent(ushort source, bool isFailed, byte[]? frame = null) => new() { Source = source, Destination = Destination, IsGroup = IsGroup, Priority = Priority, Hops = Hops, Content = Content, IsOwn = true, IsFailed = isFailed, IsSecure = IsSecure, Who = Who, Frame = frame };
    public Telegram By(string? who) => new() { Source = Source, Destination = Destination, IsGroup = IsGroup, Priority = Priority, Hops = Hops, Content = Content, IsOwn = IsOwn, IsFailed = IsFailed, IsRepeated = IsRepeated, IsSecure = IsSecure, Who = who, Frame = Frame };

    /// <summary>The service in words, with what is in it apart from the value.</summary>
    public string Text
    {
        get
        {
            if (Service is not { } s) return Kind is TransportKind.Ack or TransportKind.Nak ? $"{Kind} {Sequence}" : $"{Kind}";
            return s switch
            {
                Bus.Service.GroupValueRead => "Read",
                Bus.Service.GroupValueResponse => "Response",
                Bus.Service.GroupValueWrite => "Write",
                Bus.Service.Restart when (Short & 1) != 0 => "Master reset",
                _ => Enum.IsDefined(s) ? Words($"{s}") : $"Service ${(int)s:X3}",
            };
        }
    }

    private static string Words(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? $" {char.ToLowerInvariant(c)}" : $"{c}"));

    public string Raw => Convert.ToHexString(Content);
    public override string ToString() => $"{KnxAddress.Individual(Source)} → {(IsBroadcast ? "all" : IsGroup ? KnxAddress.Group(Destination) : KnxAddress.Individual(Destination))} {Text}{(Data.Length > 0 || Value != null ? " " + Convert.ToHexString(Value ?? Data.ToArray()) : "")}";
}

/// <summary>The acknowledgement byte seen on a raw TP1 bus monitor (L_Busmon.ind, 0x2B).</summary>
public enum BusmonAck : byte { None = 0, Ack = 0xCC, Nack = 0x0C, Busy = 0xC0, NackBusy = 0x00 }

/// <summary>
/// A raw frame from cEMI L_Busmon.ind (0x2B): TP1 acknowledgements (ACK/NACK/BUSY) or full link-layer frames
/// with bus status flags, timestamp, and checksum verification.
/// </summary>
public sealed record BusmonFrame(
    byte[] Raw,
    byte Status,
    uint Timestamp,
    BusmonAck? Ack,
    Telegram? Telegram,
    bool IsChecksumValid)
{
    public const byte Code = 0x2B;
    public bool HasFrameError => (Status & 0x80) != 0;
    public bool HasBitError => (Status & 0x40) != 0;
    public bool HasParityError => (Status & 0x20) != 0;
    public bool HasLost => (Status & 0x08) != 0;
    public int SequenceNumber => Status & 0x07;
    public bool HasError => HasFrameError || HasBitError || HasParityError || HasLost || (!IsChecksumValid && Ack == null);

    /// <summary>
    /// How long the line is taken for it, in bits. A byte takes 13 with the pause after it. Before a frame the line has to be quiet for
    /// 50, and before an acknowledgement for 13.
    /// </summary>
    public int Bits => Raw.Length * 13 + (Raw.Length > 1 ? 50 : 13);
    /// <summary>How many bits a TP line carries in a second.</summary>
    public const int Speed = 9600;

    /// <summary>The frame in the common form as the interface has passed it on. Null for one that was made here.</summary>
    public byte[]? Frame { get; init; }

    /// <summary>The cEMI L_Busmon.ind (0x2B) byte array (e.g. for ETS XML logs): as it came, or made anew.</summary>
    public byte[] ToCemi()
    {
        if (Frame != null) return Frame;
        var tsLen = Timestamp > ushort.MaxValue ? 4 : 2;
        var addLen = 3 + 2 + tsLen;
        var buf = new byte[2 + addLen + Raw.Length];
        buf[0] = Code;
        buf[1] = (byte)addLen;
        buf[2] = 3; buf[3] = 1; buf[4] = Status;
        if (tsLen == 2)
        {
            buf[5] = 4; buf[6] = 2;
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(7, 2), (ushort)Timestamp);
        }
        else
        {
            buf[5] = 6; buf[6] = 4;
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(7, 4), Timestamp);
        }
        Raw.CopyTo(buf, 2 + addLen);
        return buf;
    }

    /// <summary>Human-readable flags for status errors or checksum mismatch.</summary>
    public string StatusNote
    {
        get
        {
            var flags = new List<string>(5);
            if (HasFrameError) flags.Add("frame error");
            if (HasBitError) flags.Add("bit error");
            if (HasParityError) flags.Add("parity error");
            if (HasLost) flags.Add("lost");
            if (!IsChecksumValid && Ack == null) flags.Add("bad checksum");
            return string.Join(", ", flags);
        }
    }

    /// <summary>Parses a cEMI L_Busmon.ind (0x2B) message into its status, timestamp, and decoded TP1 frame or ACK.</summary>
    public static bool TryRead(ReadOnlySpan<byte> cemi, [NotNullWhen(true)] out BusmonFrame? frame)
    {
        frame = null;
        if (cemi.Length < 3 || cemi[0] != Code) return false;
        int addLen = cemi[1];
        if (cemi.Length < 2 + addLen + 1) return false;

        byte status = 0;
        uint timestamp = 0;
        for (var i = 2; i + 2 <= 2 + addLen;)
        {
            byte id = cemi[i], len = cemi[i + 1];
            if (i + 2 + len > 2 + addLen) break;
            if (id == 3 && len >= 1) status = cemi[i + 2];
            else if (id == 4 && len == 2) timestamp = BinaryPrimitives.ReadUInt16BigEndian(cemi.Slice(i + 2, 2));
            else if (id == 6 && len == 4) timestamp = BinaryPrimitives.ReadUInt32BigEndian(cemi.Slice(i + 2, 4));
            i += 2 + len;
        }

        var raw = cemi[(2 + addLen)..];
        if (raw.Length == 1)
        {
            BusmonAck? ack = raw[0] switch
            {
                0xCC => BusmonAck.Ack,
                0x0C => BusmonAck.Nack,
                0xC0 => BusmonAck.Busy,
                0x00 => BusmonAck.NackBusy,
                _ => null,
            };
            frame = new(raw.ToArray(), status, timestamp, ack, null, ack != null) { Frame = cemi.ToArray() };
            return true;
        }

        if (raw.Length < 8)
        {
            frame = new(raw.ToArray(), status, timestamp, null, null, false) { Frame = cemi.ToArray() };
            return true;
        }
        byte xor = 0;
        for (var i = 0; i < raw.Length - 1; i++) xor ^= raw[i];
        var checksumOk = (byte)~xor == raw[^1];

        Telegram? telegram = null;
        var isStandard = (raw[0] & 0x80) != 0;
        if (isStandard && raw.Length >= 8)
        {
            int len = raw[5] & 0x0F;
            if (raw.Length == 8 + len)
            {
                telegram = new Telegram
                {
                    Source = BinaryPrimitives.ReadUInt16BigEndian(raw[1..]),
                    Destination = BinaryPrimitives.ReadUInt16BigEndian(raw[3..]),
                    IsGroup = (raw[5] & 0x80) != 0,
                    Hops = (byte)(raw[5] >> 4 & 7),
                    Priority = (Priority)(raw[0] >> 2 & 3),
                    IsRepeated = (raw[0] & 0x20) == 0,
                    Content = raw.Slice(6, len + 1).ToArray(),
                };
            }
        }
        else if (!isStandard && raw.Length >= 9)
        {
            int len = raw[6];
            if (raw.Length == 9 + len)
            {
                telegram = new Telegram
                {
                    Source = BinaryPrimitives.ReadUInt16BigEndian(raw[2..]),
                    Destination = BinaryPrimitives.ReadUInt16BigEndian(raw[4..]),
                    IsGroup = (raw[1] & 0x80) != 0,
                    Hops = (byte)(raw[1] >> 4 & 7),
                    Priority = (Priority)(raw[0] >> 2 & 3),
                    IsRepeated = (raw[0] & 0x20) == 0,
                    Content = raw.Slice(7, len + 1).ToArray(),
                };
            }
        }

        frame = new(raw.ToArray(), status, timestamp, null, telegram, checksumOk) { Frame = cemi.ToArray() };
        return true;
    }

    public override string ToString() => Ack is { } a ? $"{a}" : Telegram != null ? $"{Telegram}{(IsChecksumValid ? "" : " (bad checksum)")}" : Convert.ToHexString(Raw);
}
