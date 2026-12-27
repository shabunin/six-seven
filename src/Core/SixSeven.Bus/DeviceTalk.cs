using System.Buffers.Binary;

namespace SixSeven.Bus;

/// <summary>Tells what a telegram to or from a device is about: which property or which memory, how much of it, and what is in it.</summary>
public static class DeviceTalk
{
    /// <returns>Empty when the service says all. Keys are left out.</returns>
    public static string Of(Telegram t) => HasKeys(t) ? PlaceOf(t) : All(t);

    private static string All(Telegram t)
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
            Service.PropertyDescriptionRead when d.Length >= 3 => d[1] == 0 ? $"object {d[0]}, property index {d[2]}" : Property(d[0], d[1]),
            Service.PropertyDescriptionResponse when d.Length >= 7 => (Word(d[4..]) & 0xFFF, d[3] & 0x3F) is (0, 0) ? $"object {d[0]}: no such property"
                : $"{Property(d[0], d[1])}: type {In(d[3] & 0x3F, NameOfDataType(d[3] & 0x3F))}, max. {Some(Word(d[4..]) & 0xFFF, "element")}, read level {d[6] >> 4}, {((d[3] & 0x80) != 0 ? $"write level {d[6] & 15}" : "read only")}",
            Service.PropertyExtValueRead or Service.PropertyExtValueWriteConfirmed or Service.PropertyExtValueWriteUnconfirmed when d.Length >= 8 => With(Extended(d, d[5], Word(d[6..])), d[8..]),
            Service.PropertyExtValueResponse or Service.PropertyExtValueWriteResponse when d.Length >= 8 => With(d[5] == 0 ? $"{Extended(d)}: refused" : Extended(d, d[5], Word(d[6..])), d[8..]),
            Service.PropertyExtDescriptionRead or Service.PropertyExtDescriptionResponse when d.Length >= 5 => With(Extended(d), d[5..]),
            Service.FunctionPropertyCommand or Service.FunctionPropertyState or Service.FunctionPropertyResponse when d.Length >= 2 => With(Property(d[0], d[1]), d[2..]),
            Service.FunctionPropertyExtCommand or Service.FunctionPropertyExtState or Service.FunctionPropertyExtResponse when d.Length >= 5 => With(Extended(d), d[5..]),
            Service.MemoryRead or Service.MemoryWrite when d.Length >= 2 => With($"${Word(d):X4}, {Bytes(t.Short)}", d[2..]),
            Service.MemoryResponse when d.Length >= 2 => t.Short == 0 ? $"${Word(d):X4}: refused" : With($"${Word(d):X4}, {Bytes(t.Short)}", d[2..]),
            Service.MemoryExtRead or Service.MemoryExtWrite when d.Length >= 4 => With($"${Convert.ToHexString(d[1..4])}, {Bytes(d[0])}", d[4..]),
            // A code comes first here, and the usual one says that all is well.
            Service.MemoryExtResponse or Service.MemoryExtWriteResponse when d.Length >= 4 => With($"${Convert.ToHexString(d[1..4])}{(d[0] == 0 ? "" : $", return code ${d[0]:X2}")}", d[4..]),
            Service.UserMemoryRead or Service.UserMemoryWrite when d.Length >= 3 => With($"${User(d):X5}, {Bytes(d[0] & 15)}", d[3..]),
            Service.UserMemoryResponse when d.Length >= 3 => (d[0] & 15) == 0 ? $"${User(d):X5}: refused" : With($"${User(d):X5}, {Bytes(d[0] & 15)}", d[3..]),
            Service.AuthorizeRequest when d.Length >= 5 => d[1..5].ContainsAnyExcept((byte)0xFF) ? "with key" : "without key",
            Service.AuthorizeResponse when d.Length >= 1 => $"level {d[0]}",
            Service.KeyWrite when d.Length >= 1 => $"level {d[0]}",
            Service.KeyResponse when d.Length >= 1 => d[0] == 0xFF ? "refused" : $"level {d[0]}",
            Service.Restart when (t.Short & 1) == 0 => "",
            Service.Restart when (t.Short & 0x20) == 0 && d.Length >= 2 => $"erase code {In(d[0], NameOfReset(d[0]))}, channel {d[1]}",
            Service.Restart when d.Length >= 3 => $"{(d[0] == 0 ? NameOfResetError(0) : $"error code {In(d[0], NameOfResetError(d[0]))}")}, process time {Word(d[1..])} s",
            Service.AdcRead when d.Length >= 1 => $"channel {t.Short}, read count {d[0]}",
            Service.AdcResponse when d.Length >= 1 => With($"channel {t.Short}, read count {d[0]}", d[1..]),
            Service.NetworkParameterRead or Service.NetworkParameterResponse or Service.NetworkParameterWrite when d.Length >= 3 => With($"object type {Word(d)}, {Name(d[2], Word(d) == 0)}", d[3..]),
            Service.SystemNetworkParameterRead or Service.SystemNetworkParameterResponse or Service.SystemNetworkParameterWrite when d.Length >= 4 => With($"object type {Word(d)}, {Name(Word(d[2..]) >> 4, Word(d) == 0)}", d[4..]),
            Service.Secure => "",
            _ => d.Length > 0 ? $"${Convert.ToHexString(d)}" : "",
        };
    }

    /// <summary>The same without what is written or read there. That may be a key too.</summary>
    public static string PlaceOf(Telegram t) => All(t) is var all && all.IndexOf(": $", StringComparison.Ordinal) is >= 0 and var end ? all[..end] : all;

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
    private static string Some(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";
    private static string Bytes(int count) => Some(count, "byte");
    /// <summary>The maker and the number, as it stands on the device.</summary>
    internal static string Serial(ReadOnlySpan<byte> d) => $"{Convert.ToHexString(d[..2])}:{Convert.ToHexString(d[2..6])}";
    private static int User(ReadOnlySpan<byte> d) => (d[0] & 0xF0) << 12 | Word(d[1..]);

    private static string Property(int index, int id) => $"object {index}, {Name(id, index == 0)}";
    private static string Property(int index, int id, int count, int start) => Property(index, id) + Elements(count, start);
    /// <summary>The object by its type and which of them it is. The ID has 12 bits here.</summary>
    private static string Extended(ReadOnlySpan<byte> d) => $"object type {Word(d)}{((d[2] << 4 | d[3] >> 4) is > 1 and var n ? $", instance {n}" : "")}, {Name((d[3] & 15) << 8 | d[4], Word(d) == 0)}";
    private static string Extended(ReadOnlySpan<byte> d, int count, int start) => Extended(d) + Elements(count, start);
    // Most have one element, and nobody has to be told that.
    private static string Elements(int count, int start) => (count, start) switch { (1, 1) => "", (_, 0) => ", number of elements", (1, _) => $", element {start}", _ => $", elements {start} to {start + count - 1}" };

    private static string Name(int id, bool isOfDevice) => $"property {In(id, NameOfProperty(id, isOfDevice))}";
    private static string In(int number, string name) => name.Length > 0 ? $"{number} ({name})" : $"{number}";

    // ------------------------------------------------------------ the numbers that the specification has names for

    /// <summary>What a property is for, empty when it is not known.</summary>
    /// <param name="isOfDevice">It is in the object of the device itself. From 51 on the IDs have another meaning in each type.</param>
    internal static string NameOfProperty(int id, bool isOfDevice) => id switch
    {
        1 => "object type",
        5 => "load state",
        6 => "run state",
        7 => "table reference",
        8 => "service control",
        9 => "firmware revision",
        11 => "serial number",
        12 => "manufacturer ID",
        13 => "program version",
        14 => "device control",
        15 => "order info",
        16 => "PEI type",
        23 => "table",
        25 => "version",
        27 => "memory control table",
        28 => "error code",
        54 when isOfDevice => "programming mode",
        56 when isOfDevice => "max. APDU length",
        57 when isOfDevice => "subnetwork address",
        58 when isOfDevice => "device address",
        70 when isOfDevice => "domain address",
        71 when isOfDevice => "interface object list",
        78 when isOfDevice => "hardware type",
        _ => "",
    };

    /// <summary>A type of interface objects, empty when it is not known.</summary>
    internal static string NameOfObject(int type) => type switch
    {
        0 => "device object",
        1 => "address table object",
        2 => "association table object",
        3 => "application program object",
        4 => "interface program object",
        5 => "KNX object association table object",
        6 => "router object",
        7 => "LTE address routing table object",
        8 => "cEMI server object",
        9 => "group object table object",
        10 => "polling master",
        11 => "KNXnet/IP parameter object",
        13 => "file server object",
        17 => "security object",
        19 => "RF medium object",
        _ => "",
    };

    /// <summary>The type of what is in a property, empty when it is not known.</summary>
    internal static string NameOfDataType(int type) => type switch
    {
        0 => "PDT_CONTROL",
        1 => "PDT_CHAR",
        2 => "PDT_UNSIGNED_CHAR",
        3 => "PDT_INT",
        4 => "PDT_UNSIGNED_INT",
        5 => "PDT_KNX_FLOAT",
        6 => "PDT_DATE",
        7 => "PDT_TIME",
        8 => "PDT_LONG",
        9 => "PDT_UNSIGNED_LONG",
        10 => "PDT_FLOAT",
        11 => "PDT_DOUBLE",
        12 => "PDT_CHAR_BLOCK",
        13 => "PDT_POLL_GROUP_SETTING",
        14 => "PDT_SHORT_CHAR_BLOCK",
        15 => "PDT_DATE_TIME",
        16 => "PDT_VARIABLE_LENGTH",
        >= 17 and <= 36 => $"PDT_GENERIC_{type - 16:00}",
        47 => "PDT_UTF-8",
        48 => "PDT_VERSION",
        49 => "PDT_ALARM_INFO",
        50 => "PDT_BINARY_INFORMATION",
        51 => "PDT_BITSET8",
        52 => "PDT_BITSET16",
        53 => "PDT_ENUM8",
        54 => "PDT_SCALING",
        60 => "PDT_NE_VL",
        61 => "PDT_NE_FL",
        62 => "PDT_FUNCTION",
        63 => "PDT_ESCAPE",
        _ => "",
    };

    /// <summary>What a master reset takes out of a device.</summary>
    internal static string NameOfReset(int code) => code switch
    {
        BusDevice.ConfirmedRestart => "confirmed restart",
        BusDevice.FactoryReset => "factory reset",
        3 => "reset individual address",
        4 => "reset application program",
        5 => "reset parameters",
        6 => "reset links",
        7 => "factory reset without individual address",
        _ => "",
    };
    /// <summary>What a device says to a master reset.</summary>
    internal static string NameOfResetError(int code) => code switch { 0 => "no error", 1 => "access denied", 2 => "unsupported erase code", 3 => "invalid channel number", _ => "" };

    /// <summary>What is in some of the properties, where the bytes say little. Empty for the others.</summary>
    /// <param name="property">One that means the same in every object, or one of the device itself.</param>
    /// <param name="isWritten">It is on its way to the device: to a load state one tells what is to be done, and not what is.</param>
    internal static string Meaning(int property, ReadOnlySpan<byte> d, bool isWritten) => property switch
    {
        1 when d.Length == 2 => NameOfObject(Word(d)),
        5 when d.Length > 0 && !isWritten => Loader.NameOf(d[0]),
        5 when d.Length > 0 => (LoadEvent)d[0] switch { LoadEvent.Load => "start loading", LoadEvent.Completed => "load completed", LoadEvent.Additional => "additional load controls", LoadEvent.Unload => "unload", _ => "" },
        11 when d.Length == 6 => Serial(d),
        54 when d.Length == 1 => (d[0] & 1) != 0 ? "on" : "off",
        56 when d.Length == 2 => $"{Word(d)} bytes",
        57 when d.Length == 1 => $"{d[0] >> 4}.{d[0] & 15}",
        58 when d.Length == 1 => $"{d[0]}",
        _ => "",
    };
}
