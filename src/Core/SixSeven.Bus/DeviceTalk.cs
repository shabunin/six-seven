using System.Buffers.Binary;

namespace SixSeven.Bus;

/// <summary>Tells what a telegram to or from a device is about: which property or which memory, how much of it, and what is in it.</summary>
public static class DeviceTalk
{
    /// <returns>Empty when the service says all. Keys are left out.</returns>
    public static string Of(Telegram t)
    {
        if (t.Service is not { } service || t.IsGroupValue) return "";
        var d = t.Data;
        return service switch
        {
            Service.IndividualAddressWrite when d.Length >= 2 => KnxAddress.Individual(Word(d)),
            Service.IndividualAddressSerialNumberRead or Service.IndividualAddressSerialNumberResponse when d.Length >= 6 => Serial(d),
            Service.IndividualAddressSerialNumberWrite when d.Length >= 8 => $"{Serial(d)}, {KnxAddress.Individual(Word(d[6..]))}",
            Service.DeviceDescriptorRead => $"type {t.Short}",
            Service.DeviceDescriptorResponse when d.Length == 2 && t.Short == 0 => $"mask {Convert.ToHexString(d)}",
            Service.DeviceDescriptorResponse => With($"type {t.Short}", d),
            Service.PropertyValueRead or Service.PropertyValueWrite when d.Length >= 4 => With(Property(d[0], d[1], d[2] >> 4, Word(d[2..]) & 0xFFF), d[4..]),
            // Nothing came, so the device has no such property, or does not let it be used in this way.
            Service.PropertyValueResponse when d.Length >= 4 => d[2] >> 4 == 0 ? $"{Property(d[0], d[1])}: refused" : With(Property(d[0], d[1], d[2] >> 4, Word(d[2..]) & 0xFFF), d[4..]),
            Service.PropertyDescriptionRead when d.Length >= 3 => d[1] == 0 ? $"object {d[0]}, its property no. {d[2]}" : Property(d[0], d[1]),
            Service.PropertyDescriptionResponse when d.Length >= 7 => (Word(d[4..]) & 0xFFF, d[3] & 0x3F) is (0, 0) ? $"object {d[0]}: no such property"
                : $"{Property(d[0], d[1])}: type {d[3] & 0x3F}, up to {Word(d[4..]) & 0xFFF} elements, level {d[6] >> 4} to read{((d[3] & 0x80) != 0 ? $" and {d[6] & 15} to write" : "")}",
            Service.PropertyExtValueRead or Service.PropertyExtValueWriteConfirmed or Service.PropertyExtValueWriteUnconfirmed when d.Length >= 8 => With(Extended(d, d[5], Word(d[6..])), d[8..]),
            Service.PropertyExtValueResponse or Service.PropertyExtValueWriteResponse when d.Length >= 8 => With(d[5] == 0 ? $"{Extended(d)}: refused" : Extended(d, d[5], Word(d[6..])), d[8..]),
            Service.PropertyExtDescriptionRead or Service.PropertyExtDescriptionResponse when d.Length >= 5 => With(Extended(d), d[5..]),
            Service.FunctionPropertyCommand or Service.FunctionPropertyState or Service.FunctionPropertyResponse when d.Length >= 2 => With(Property(d[0], d[1]), d[2..]),
            Service.FunctionPropertyExtCommand or Service.FunctionPropertyExtState or Service.FunctionPropertyExtResponse when d.Length >= 5 => With(Extended(d), d[5..]),
            Service.MemoryRead or Service.MemoryWrite when d.Length >= 2 => With($"${Word(d):X4}, {Bytes(t.Short)}", d[2..]),
            Service.MemoryResponse when d.Length >= 2 => t.Short == 0 ? $"${Word(d):X4}: refused" : With($"${Word(d):X4}, {Bytes(t.Short)}", d[2..]),
            Service.MemoryExtRead or Service.MemoryExtWrite when d.Length >= 4 => With($"${Convert.ToHexString(d[1..4])}, {Bytes(d[0])}", d[4..]),
            // A code comes first here, and the usual one says that all is well.
            Service.MemoryExtResponse or Service.MemoryExtWriteResponse when d.Length >= 4 => With($"${Convert.ToHexString(d[1..4])}{(d[0] == 0 ? "" : $", code {d[0]:X2}")}", d[4..]),
            Service.UserMemoryRead or Service.UserMemoryWrite when d.Length >= 3 => With($"${User(d):X5}, {Bytes(d[0] & 15)}", d[3..]),
            Service.UserMemoryResponse when d.Length >= 3 => (d[0] & 15) == 0 ? $"${User(d):X5}: refused" : With($"${User(d):X5}, {Bytes(d[0] & 15)}", d[3..]),
            Service.AuthorizeRequest when d.Length >= 5 => d[1..5].ContainsAnyExcept((byte)0xFF) ? "with a key" : "without a key",
            Service.AuthorizeResponse when d.Length >= 1 => $"level {d[0]}",
            Service.KeyWrite when d.Length >= 1 => $"level {d[0]}",
            Service.KeyResponse when d.Length >= 1 => d[0] == 0xFF ? "refused" : $"level {d[0]}",
            Service.Restart when (t.Short & 1) == 0 => "",
            Service.Restart when (t.Short & 0x20) == 0 && d.Length >= 2 => $"code {d[0]}, channel {d[1]}",
            Service.Restart when d.Length >= 3 => $"{(d[0] == 0 ? "accepted" : $"refused with the code {d[0]}")}, takes {Word(d[1..])} s",
            Service.AdcRead when d.Length >= 1 => $"channel {t.Short}, {d[0]} times",
            Service.AdcResponse when d.Length >= 1 => With($"channel {t.Short}, {d[0]} times", d[1..]),
            Service.NetworkParameterRead or Service.NetworkParameterResponse or Service.NetworkParameterWrite when d.Length >= 3 => With($"object type {Word(d)}, {Name(d[2], Word(d) == 0)}", d[3..]),
            Service.SystemNetworkParameterRead or Service.SystemNetworkParameterResponse or Service.SystemNetworkParameterWrite when d.Length >= 4 => With($"object type {Word(d)}, {Name(Word(d[2..]) >> 4, Word(d) == 0)}", d[4..]),
            Service.Secure => "",
            _ => d.Length > 0 ? $"${Convert.ToHexString(d)}" : "",
        };
    }

    /// <summary>The same without what is written or read there. That may be a key too.</summary>
    public static string PlaceOf(Telegram t) => Of(t) is var all && all.IndexOf(": $", StringComparison.Ordinal) is >= 0 and var end ? all[..end] : all;

    /// <summary>
    /// Whether it has keys or passwords of KNX Secure in it, on their way to a device or from there. On the bus nobody can read them, so
    /// it is not told in plain what they are.
    /// </summary>
    public static bool HasKeys(Telegram t) =>
        t.Service is Service.PropertyExtValueWriteConfirmed or Service.PropertyExtValueWriteUnconfirmed or Service.PropertyExtValueResponse && t.Data is { Length: > 8 } d
            // Those of others, of groups and of the tool; and of an IP device that of the backbone, the code of the device, and the passwords.
            && (Word(d), (d[3] & 15) << 8 | d[4]) is (BusDevice.SecurityObject, 52 or 53 or 56) or (IpSetting.Parameters, 91 or 92 or 93)
            // The first tells only how many there are.
            && Word(d[6..]) > 0;

    private static ushort Word(ReadOnlySpan<byte> d) => BinaryPrimitives.ReadUInt16BigEndian(d);
    private static string With(string what, ReadOnlySpan<byte> data) => data.Length == 0 ? what : $"{what}: ${Convert.ToHexString(data)}";
    private static string Bytes(int count) => count == 1 ? "1 byte" : $"{count} bytes";
    /// <summary>The maker and the number, as it stands on the device.</summary>
    private static string Serial(ReadOnlySpan<byte> d) => $"{Convert.ToHexString(d[..2])}:{Convert.ToHexString(d[2..6])}";
    private static int User(ReadOnlySpan<byte> d) => (d[0] & 0xF0) << 12 | Word(d[1..]);

    private static string Property(int index, int id) => $"object {index}, {Name(id, index == 0)}";
    private static string Property(int index, int id, int count, int start) => Property(index, id) + Elements(count, start);
    /// <summary>The object by its type and which of them it is. The ID has 12 bits here.</summary>
    private static string Extended(ReadOnlySpan<byte> d) => $"object type {Word(d)}{((d[2] << 4 | d[3] >> 4) is > 1 and var n ? $" no. {n}" : "")}, {Name((d[3] & 15) << 8 | d[4], Word(d) == 0)}";
    private static string Extended(ReadOnlySpan<byte> d, int count, int start) => Extended(d) + Elements(count, start);
    // Most have one element, and nobody has to be told that.
    private static string Elements(int count, int start) => (count, start) switch { (1, 1) => "", (_, 0) => ", how many elements", (1, _) => $", element {start}", _ => $", elements {start} to {start + count - 1}" };

    /// <param name="isOfDevice">It is in the object of the device itself. From 51 on the IDs have another meaning in each type.</param>
    private static string Name(int id, bool isOfDevice)
    {
        var name = id switch
        {
            1 => "type of the object",
            5 => "load state",
            6 => "run state",
            7 => "place of the table",
            8 => "service control",
            9 => "firmware",
            11 => "serial number",
            12 => "manufacturer",
            13 => "program version",
            14 => "device control",
            15 => "order number",
            16 => "PEI type",
            23 => "table",
            25 => "version",
            27 => "checksums",
            28 => "error code",
            54 when isOfDevice => "programming mode",
            56 when isOfDevice => "longest telegram",
            57 when isOfDevice => "line of the address",
            58 when isOfDevice => "number in the line",
            70 when isOfDevice => "domain address",
            71 when isOfDevice => "list of the objects",
            78 when isOfDevice => "hardware type",
            _ => "",
        };
        return name.Length > 0 ? $"property {id} ({name})" : $"property {id}";
    }
}
