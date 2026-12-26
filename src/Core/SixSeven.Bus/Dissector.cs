using System.Buffers.Binary;
using System.Text;

namespace SixSeven.Bus;

/// <summary>A part of a frame: what it is called, what is in it, and which bytes it has.</summary>
/// <param name="Start">The first of them in the frame.</param>
/// <param name="Length">How many they are. None for what does not stand there, such as the data type, which only the project knows.</param>
public sealed record FrameField(string Name, string Value, int Start = 0, int Length = 0)
{
    /// <summary>The bits that belong to it, when it does not have all of these bytes: 0x0FFF for the last 12 bits of two.</summary>
    public int Mask { get; init; }
    /// <summary>It is a key. Neither its value nor its bytes are to be shown.</summary>
    public bool IsSecret { get; init; }
    public IReadOnlyList<FrameField> Parts { get; init; } = [];

    /// <summary>Its bits, with points for those of others, like "..00 11..". Empty for whole bytes.</summary>
    public string BitsIn(ReadOnlySpan<byte> frame)
    {
        var bits = new StringBuilder();
        for (var i = Mask == 0 ? -1 : 8 * Length - 1; i >= 0; i--)
        {
            bits.Append((Mask >> i & 1) == 0 ? '.' : (char)('0' + (frame[Start + Length - 1 - i / 8] >> i % 8 & 1)));
            if (i % 4 == 0 && i > 0) bits.Append(' ');
        }
        return bits.ToString();
    }

    /// <summary>Whether something of it stands in this byte.</summary>
    internal bool Has(int index) => index >= Start && index < Start + Length && (Mask == 0 || (Mask >> 8 * (Start + Length - 1 - index) & 0xFF) != 0);
}

/// <summary>What the addresses and the values of a frame are called in a project. Whatever it does not know is empty.</summary>
public interface IFrameNames
{
    string NameOfDevice(ushort address);
    string NameOfGroup(ushort address);
    /// <summary>A group address as it is written in the project.</summary>
    string Text(ushort group);
    /// <summary>The data type of what is sent to a group address, in words.</summary>
    string TypeOfValue(ushort group);
    /// <summary>The value in a telegram to a group address, with its unit.</summary>
    string Value(Telegram t);
}

/// <summary>
/// Takes a frame apart: the common form of the interface (cEMI), the data link layer, the transport layer and the application layer, with
/// what each of their bytes and bits means. All that is in the frame is told, also when it makes no sense or was cut off.
/// </summary>
public static class Dissector
{
    private sealed class NoNames : IFrameNames
    {
        public string NameOfDevice(ushort address) => "";
        public string NameOfGroup(ushort address) => "";
        public string Text(ushort group) => KnxAddress.Group(group);
        public string TypeOfValue(ushort group) => "";
        public string Value(Telegram t) => "";
    }
    private static readonly NoNames Unknown = new();

    /// <summary>The layers of a frame, from the outside to the inside.</summary>
    public static IReadOnlyList<FrameField> Of(Heard h, IFrameNames? names = null)
    {
        names ??= Unknown;
        var f = h.Frame;
        var isOnLine = f[0] == BusmonFrame.Code;
        var all = new List<FrameField> { Common(f) };
        var at = 2 + f[1];
        if (!isOnLine)
        {
            // What was opened is told in the form that it would have had without a key.
            if (h.Telegram is { IsSecure: true, Service: not Service.Secure }) all.Insert(0, new("Data Secure", "decrypted"));
            all.Add(Link(f, at, names));
            Inside(all, f, at + 7, f.Length, Between(f, at + 2, (f[at + 1] & 0x80) != 0, at + 7, f.Length), names);
            return all;
        }
        if (h.Monitor!.Telegram == null)
        {
            var isAnswer = f.Length == at + 1;
            var said = isAnswer ? f[at] switch { 0xCC => "Ack", 0x0C => "Nack", 0xC0 => "Busy", 0x00 => "Nack, busy", _ => "unknown" } : "incomplete frame";
            FrameField what = isAnswer ? new("Acknowledgement", $"${f[at]:X2}, {said}", at, 1) : new("Data", Hex(f[at..]), at, f.Length - at);
            all.Add(new("Data link layer", said, at, f.Length - at) { Parts = [what] });
            return all;
        }
        var isStandard = (f[at] & 0x80) != 0;
        var (from, addresses) = isStandard ? (at + 6, at + 1) : (at + 7, at + 2);
        all.Add(Line(f, at, isStandard, names));
        Inside(all, f, from, f.Length - 1, Between(f, addresses, (f[isStandard ? at + 5 : at + 1] & 0x80) != 0, from, f.Length - 1), names);
        // The frame is as it was on the line, also when somebody has opened it.
        if (h.Telegram is { IsSecure: true, Service: not (null or Service.Secure) } opened) all.Add(Placeless(Application(opened, opened.Content, 0, opened.Content.Length, names)));
        return all;
    }

    /// <summary>The field that a byte belongs to. One that has all of the byte comes before those that have only some of its bits.</summary>
    /// <returns>Null when there is no such byte.</returns>
    public static FrameField? At(IReadOnlyList<FrameField> layers, int index) =>
        Below(layers.SelectMany(l => l.Parts)).Where(f => f.Has(index)).OrderBy(f => f.Mask != 0).ThenBy(f => f.Length).FirstOrDefault();

    /// <summary>The places of the bytes in a frame that are a key, and are not to be shown.</summary>
    public static IReadOnlySet<int> SecretsOf(Heard h) => h.Telegram.Service is Service.AuthorizeRequest or Service.KeyWrite || DeviceTalk.HasKeys(h.Telegram)
        ? Below(Of(h)).Where(f => f.IsSecret).SelectMany(f => Enumerable.Range(f.Start, f.Length)).ToHashSet() : None;
    private static readonly HashSet<int> None = [];

    /// <summary>These fields with all that is in them, each before its parts.</summary>
    public static IEnumerable<FrameField> Below(IEnumerable<FrameField> fields) => fields.SelectMany(f => Below(f.Parts).Prepend(f));

    /// <summary>What the common form calls a message.</summary>
    public static string NameOfCode(byte code) => code switch { Telegram.Request => "L_Data.req", Telegram.Confirmation => "L_Data.con", BusmonFrame.Code => "L_Busmon.ind", _ => "L_Data.ind" };

    /// <summary>What the specification calls a service, such as "A_GroupValue_Write".</summary>
    public static string NameOf(Service service)
    {
        var name = $"{service}";
        return service switch
        {
            _ when !Enum.IsDefined(service) => "unknown",
            Service.AdcRead => "A_ADC_Read",
            Service.AdcResponse => "A_ADC_Response",
            Service.PropertyExtValueWriteConfirmed => "A_PropertyExtValue_WriteCon",
            Service.PropertyExtValueWriteResponse => "A_PropertyExtValue_WriteConRes",
            Service.PropertyExtValueWriteUnconfirmed => "A_PropertyExtValue_WriteUnCon",
            Service.FunctionPropertyState => "A_FunctionPropertyState_Read",
            Service.FunctionPropertyResponse => "A_FunctionPropertyState_Response",
            Service.FunctionPropertyExtState => "A_FunctionPropertyExtState_Read",
            Service.FunctionPropertyExtResponse => "A_FunctionPropertyExtState_Response",
            Service.MemoryExtRead => "A_MemoryExtended_Read",
            Service.MemoryExtResponse => "A_MemoryExtended_ReadResponse",
            Service.MemoryExtWrite => "A_MemoryExtended_Write",
            Service.MemoryExtWriteResponse => "A_MemoryExtended_WriteResponse",
            Service.Secure => "Secure Service",
            // They have other names there, but only old couplers know them.
            >= Service.RoutingTableOpen and <= Service.RouterMemoryWrite => name,
            _ => $"A_{(new[] { "Read", "Response", "Write", "Request" }.FirstOrDefault(name.EndsWith) is { } verb ? $"{name[..^verb.Length]}_{verb}" : name)}",
        };
    }

    // ------------------------------------------------------------ the common form

    private static FrameField Common(byte[] f)
    {
        var (code, end) = (f[0], 2 + f[1]);
        var more = new List<FrameField>();
        var i = 2;
        for (; i + 2 <= end && i + 2 + f[i + 1] <= end; i += 2 + f[i + 1])
        {
            var (type, count) = (f[i], f[i + 1]);
            var name = type switch
            {
                1 => "PL domain address",
                2 => "RF information",
                3 => "Busmonitor status",
                4 => "Relative timestamp",
                5 => "Time delay until sending",
                6 => "Extended relative timestamp",
                7 => "BiBat information",
                8 => "RF Multi information",
                9 => "Preamble and postamble",
                10 => "RF Fast Ack information",
                0xFE => "Manufacturer specific data",
                _ => "Unknown type",
            };
            more.Add(new(name, count == 0 ? "empty" : Hex(f[(i + 2)..(i + 2 + count)]), i, 2 + count)
            {
                Parts = [new("Type ID", $"${type:X2}", i, 1), new("Length", $"{count}", i + 1, 1), .. type == 3 && count == 1 ? State(f, i + 2) : []],
            });
        }
        if (i < end) more.Add(new("Data", Hex(f[i..end]), i, end - i));
        return new("cEMI", $"{NameOfCode(code)}{(code == Telegram.Confirmation && (f[end] & 1) != 0 ? ", not confirmed" : "")}", 0, end)
        {
            Parts =
            [
                new("Message code", $"${code:X2}, {NameOfCode(code)}", 0, 1),
                new("Additional information", end == 2 ? "none" : f[1] == 1 ? "1 byte" : $"{f[1]} bytes", 1, end - 1) { Parts = more },
            ],
        };
    }

    private static FrameField[] State(byte[] f, int at) =>
    [
        Flag(f, at, 0x80, "Frame error"), Flag(f, at, 0x40, "Bit error"), Flag(f, at, 0x20, "Parity error"), Flag(f, at, 0x08, "Lost"), Bits(f, at, 0x07, "Sequence number"),
    ];

    // ------------------------------------------------------------ the data link layer

    /// <summary>As the interface passes it on.</summary>
    private static FrameField Link(byte[] f, int at, IFrameNames names)
    {
        var isAnswered = f[0] != Telegram.Indication;
        return new("Data link layer", Summary(f, at, at + 2, (f[at + 1] & 0x80) != 0, !isAnswered, names), at, 7)
        {
            Parts =
            [
                new("Control field 1", $"${f[at]:X2}", at, 1)
                {
                    Parts =
                    [
                        FrameType(f, at), isAnswered ? Flag(f, at, 0x20, "Repeat on error") : Repetition(f, at),
                        Bit(f, at, 0x10, "System broadcast", "no", "yes"), Priority(f, at),
                        Flag(f, at, 0x02, "Acknowledge request"), Bit(f, at, 0x01, "Confirm", "error", "no error"),
                    ],
                },
                new("Control field 2", $"${f[at + 1]:X2}", at + 1, 1) { Parts = Routing(f, at + 1) },
                Source(f, at + 2, names), Destination(f, at + 4, (f[at + 1] & 0x80) != 0, names),
                new("Length", $"{f[at + 6]}", at + 6, 1),
            ],
        };
    }

    /// <summary>As it is on a twisted pair line.</summary>
    private static FrameField Line(byte[] f, int at, bool isStandard, IFrameNames names)
    {
        var last = f.Length - 1;
        byte sum = 0;
        for (var i = at; i < last; i++) sum ^= f[i];
        sum = (byte)~sum;
        var (addresses, length) = isStandard ? (at + 1, at + 5) : (at + 2, at + 6);
        var isGroup = (f[isStandard ? length : at + 1] & 0x80) != 0;
        FrameField control = new("Control field", $"${f[at]:X2}", at, 1) { Parts = [FrameType(f, at), Repetition(f, at), Priority(f, at)] };
        FrameField checksum = new("Checksum", $"${f[last]:X2}, {(f[last] == sum ? "correct" : $"incorrect (expected ${sum:X2})")}", last, 1);
        return new("Data link layer", $"{Summary(f, at, addresses, isGroup, true, names)}{(f[last] == sum ? "" : ", checksum error")}", at, length + 1 - at)
        {
            Parts = isStandard
                ?
                [
                    control, Source(f, addresses, names), Destination(f, addresses + 2, isGroup, names),
                    new("NPCI, length", $"${f[length]:X2}", length, 1) { Parts = [AddressType(f, length), Hops(f, length), Bits(f, length, 0x0F, "Length")] }, checksum,
                ]
                :
                [
                    control, new("Extended control field", $"${f[at + 1]:X2}", at + 1, 1) { Parts = Routing(f, at + 1) }, Source(f, addresses, names), Destination(f, addresses + 2, isGroup, names),
                    new("Length", $"{f[length]}", length, 1), checksum,
                ],
        };
    }

    private static string Summary(byte[] f, int control, int addresses, bool isGroup, bool tellsRepetition, IFrameNames names) =>
        $"{KnxAddress.Individual(Word(f, addresses))} → {To(Word(f, addresses + 2), isGroup, names)}, {NameOf((Priority)(f[control] >> 2 & 3))} priority{(tellsRepetition && (f[control] & 0x20) == 0 ? ", repeated" : "")}";

    private static string To(ushort address, bool isGroup, IFrameNames names) => !isGroup ? KnxAddress.Individual(address) : address == 0 ? "broadcast" : names.Text(address);
    private static string NameOf(Priority p) => $"{p}".ToLowerInvariant();

    private static FrameField FrameType(byte[] f, int at) => Bit(f, at, 0x80, "Frame type", "standard", "extended");
    private static FrameField Repetition(byte[] f, int at) => Bit(f, at, 0x20, "Repeat", "not repeated", "repeated");
    private static FrameField Priority(byte[] f, int at) => Bits(f, at, 0x0C, "Priority", n => NameOf((Priority)n));
    private static FrameField AddressType(byte[] f, int at) => Bit(f, at, 0x80, "Address type", "group address", "individual address");
    private static FrameField Hops(byte[] f, int at) => Bits(f, at, 0x70, "Hop count", n => n == 7 ? "7, unlimited" : $"{n}");
    private static FrameField[] Routing(byte[] f, int at) => [AddressType(f, at), Hops(f, at), Bits(f, at, 0x0F, "Extended frame format")];
    private static FrameField Source(byte[] f, int at, IFrameNames names) => new("Source", $"{KnxAddress.Individual(Word(f, at))} {names.NameOfDevice(Word(f, at))}".TrimEnd(), at, 2);
    private static FrameField Destination(byte[] f, int at, bool isGroup, IFrameNames names)
    {
        var a = Word(f, at);
        return new("Destination", isGroup && a == 0 ? $"{KnxAddress.Group(a)}, broadcast" : $"{To(a, isGroup, names)} {(isGroup ? names.NameOfGroup(a) : names.NameOfDevice(a))}".TrimEnd(), at, 2);
    }

    // ------------------------------------------------------------ what is inside

    /// <summary>The telegram that stands between two places of the frame.</summary>
    private static Telegram Between(byte[] f, int addresses, bool isGroup, int from, int end) =>
        new() { Source = Word(f, addresses), Destination = Word(f, addresses + 2), IsGroup = isGroup, Content = f[from..end] };

    private static void Inside(List<FrameField> all, byte[] f, int at, int end, Telegram t, IFrameNames names)
    {
        var (name, mask) = t.Kind switch
        {
            TransportKind.Connect => ("T_Connect", 0xFF),
            TransportKind.Disconnect => ("T_Disconnect", 0xFF),
            TransportKind.Ack => ("T_ACK", 0xC3),
            TransportKind.Nak => ("T_NAK", 0xC3),
            TransportKind.NumberedData => ("T_Data_Connected", 0xC0),
            _ => (t.IsBroadcast ? "T_Data_Broadcast" : !t.IsGroup ? "T_Data_Individual" : (f[at] & 0xFC) == 0x04 ? "T_Data_Tag_Group" : "T_Data_Group", 0xFC),
        };
        var isNumbered = t.Kind is TransportKind.Ack or TransportKind.Nak or TransportKind.NumberedData;
        FrameField type = Bits(f, at, mask, "TPCI", _ => name);
        all.Add(new("Transport layer", isNumbered ? $"{name}, sequence number {t.Sequence}" : name, at, 1) { Parts = isNumbered ? [type, Bits(f, at, 0x3C, "Sequence number")] : [mask == 0xFF ? type with { Mask = 0 } : type] });
        if (t.Service == Service.Secure) all.Add(Secured(t, f, at, end));
        else if (t.Service != null) all.Add(Application(t, f, at, end, names));
        // Nothing should be there.
        else if (end > at + 1) all.Add(new("Application layer", Hex(f[(at + 1)..end]), at + 1, end - at - 1) { Parts = [new("Data", Hex(f[(at + 1)..end]), at + 1, end - at - 1)] });
    }

    private static FrameField Application(Telegram t, byte[] frame, int at, int end, IFrameNames names)
    {
        var service = t.Service!.Value;
        var f = new Fields(frame, at, end);
        f.Bits(2, (Telegram.HasTenBits((int)service) ? 0x3FF : 0x3C0, "APCI", _ => $"${(int)service:X3}, {NameOf(service)}"));
        string about;
        if (t.IsGroupValue)
        {
            about = "";
            if (t.Value is { } value)
            {
                var (hex, words) = (Hex(value), names.Value(t));
                var text = words.Length == 0 || words == hex ? hex : $"{hex} | {words}";
                if (t.IsShortValue) f.Beside(0x3F, "Value", _ => text); else f.Rest("Value", _ => text);
                if (names.TypeOfValue(t.Destination) is { Length: > 0 } type) f.All.Add(new("Data type", type));
                about = words.Length > 0 ? words : hex;
            }
        }
        else
        {
            about = DeviceTalk.Of(t);
            Read(f, t, service);
        }
        f.Remains();
        return new("Application layer", about.Length > 0 ? $"{t.Text}: {about}" : t.Text, at, end - at) { Parts = f.All };
    }

    /// <summary>The fields of the services that devices are asked and told with.</summary>
    private static void Read(Fields f, Telegram t, Service service)
    {
        var isKey = DeviceTalk.HasKeys(t);
        // Which object and which property. Only the first object is the same in all devices.
        int Object()
        {
            var (index, property) = (-1, 0);
            f.Number(1, "Object index", n => (index = n) == 0 ? With(0, DeviceTalk.NameOfObject(0)) : $"{n}");
            f.Number(1, "Property ID", n => Property(property = n, index == 0));
            return index == 0 || property <= 50 ? property : 0;
        }
        int ObjectByType()
        {
            var (type, property) = (-1, 0);
            f.Number(2, "Object type", n => ObjectType(type = n));
            // They share the byte in the middle.
            if (f.Left >= 3) { f.Bits(2, (0xFFF0, "Object instance", n => $"{n}")); f.Back(1); f.Bits(2, (0x0FFF, "Property ID", n => Property(property = n, type == 0))); }
            return type == 0 || property <= 50 ? property : 0;
        }
        static string With(object value, string name) => name.Length > 0 ? $"{value}, {name}" : $"{value}";
        static string ObjectType(int type) => With(type, DeviceTalk.NameOfObject(type));
        static string Property(int id, bool isOfDevice) => With(id, DeviceTalk.NameOfProperty(id, isOfDevice));
        void Elements(bool isShort)
        {
            if (isShort) { f.Bits(2, (0xF000, "Number of elements", n => $"{n}"), (0x0FFF, "Start index", First)); return; }
            f.Number(1, "Number of elements");
            f.Number(2, "Start index", First);
        }
        // There stands how many the property has.
        static string First(int n) => n == 0 ? "0, number of elements" : $"{n}";
        void Data(int property, bool isWritten) => f.Rest("Data", d => With(Hex(d), DeviceTalk.Meaning(property, d, isWritten)), isKey);
        void Code() => f.Number(1, "Return code", n => With($"${n:X2}", n == 0 ? "success" : ""));
        void Address(int count) => f.Next(count, "Memory address", Hex);
        void Serial() => f.Next(6, "Serial number", d => DeviceTalk.Serial(d));

        switch (service)
        {
            case Service.IndividualAddressWrite: f.Number(2, "New address", n => KnxAddress.Individual((ushort)n)); break;
            case Service.AdcRead or Service.AdcResponse:
                f.Beside(0x3F, "Channel");
                f.Number(1, "Read count");
                if (service == Service.AdcResponse) f.Number(2, "Sum");
                break;
            case Service.SystemNetworkParameterRead or Service.SystemNetworkParameterResponse or Service.SystemNetworkParameterWrite:
                var of = -1;
                f.Number(2, "Object type", n => ObjectType(of = n));
                f.Bits(2, (0xFFF0, "Property ID", n => Property(n, of == 0)));
                f.Rest("Test info", Hex);
                break;
            case Service.NetworkParameterRead or Service.NetworkParameterResponse or Service.NetworkParameterWrite:
                var kind = -1;
                f.Number(2, "Object type", n => ObjectType(kind = n));
                f.Number(1, "Property ID", n => Property(n, kind == 0));
                f.Rest(service == Service.NetworkParameterWrite ? "Data" : "Test info", Hex);
                break;
            case Service.PropertyExtValueRead: ObjectByType(); Elements(false); break;
            case Service.PropertyExtValueResponse or Service.PropertyExtValueWriteConfirmed or Service.PropertyExtValueWriteUnconfirmed:
                { var id = ObjectByType(); Elements(false); Data(id, service != Service.PropertyExtValueResponse); break; }
            case Service.PropertyExtValueWriteResponse: ObjectByType(); Elements(false); Code(); break;
            case Service.PropertyExtDescriptionRead or Service.PropertyExtDescriptionResponse:
                ObjectByType();
                f.Bits(2, (0xF000, "Description type", n => $"{n}"), (0x0FFF, "Property index", n => $"{n}"));
                break;
            case Service.FunctionPropertyExtCommand or Service.FunctionPropertyExtState: ObjectByType(); break;
            case Service.FunctionPropertyExtResponse: ObjectByType(); Code(); break;
            case Service.FunctionPropertyCommand or Service.FunctionPropertyState: Object(); break;
            case Service.FunctionPropertyResponse: Object(); Code(); break;
            case Service.PropertyValueRead: Object(); Elements(true); break;
            case Service.PropertyValueResponse or Service.PropertyValueWrite: { var id = Object(); Elements(true); Data(id, service == Service.PropertyValueWrite); break; }
            case Service.PropertyDescriptionRead: Object(); f.Number(1, "Property index"); break;
            case Service.PropertyDescriptionResponse:
                Object();
                f.Number(1, "Property index");
                f.Bits(1, (0x80, "Write enable", n => n == 0 ? "no" : "yes"), (0x3F, "Property data type", n => With(n, DeviceTalk.NameOfDataType(n))));
                f.Bits(2, (0x0FFF, "Max. number of elements", n => $"{n}"));
                f.Bits(1, (0xF0, "Read level", n => $"{n}"), (0x0F, "Write level", n => $"{n}"));
                break;
            case Service.MemoryRead or Service.MemoryResponse or Service.MemoryWrite: f.Beside(0x3F, "Number of bytes"); Address(2); break;
            case Service.MemoryExtRead or Service.MemoryExtWrite: f.Number(1, "Number of bytes"); Address(3); break;
            case Service.MemoryExtResponse or Service.MemoryExtWriteResponse: Code(); Address(3); break;
            case Service.UserMemoryRead or Service.UserMemoryResponse or Service.UserMemoryWrite:
                f.Bits(1, (0xF0, "Address extension", n => $"${n:X}"), (0x0F, "Number of bytes", n => $"{n}"));
                Address(2);
                break;
            case Service.UserManufacturerInfoResponse: f.Number(1, "Manufacturer ID"); break;
            case Service.DeviceDescriptorRead or Service.DeviceDescriptorResponse:
                f.Beside(0x3F, "Descriptor type");
                if (service == Service.DeviceDescriptorResponse && t.Short == 0) f.Next(2, "Mask version", Hex);
                break;
            case Service.Restart:
                f.Beside(0x20, "Response", n => n == 0 ? "no" : "yes");
                f.Beside(0x01, "Restart type", n => n == 0 ? "basic restart" : "master reset");
                if ((t.Short & 1) == 0) break;
                if ((t.Short & 0x20) == 0) { f.Number(1, "Erase code", n => With(n, DeviceTalk.NameOfReset(n))); f.Number(1, "Channel"); }
                else { f.Number(1, "Error code", n => With(n, DeviceTalk.NameOfResetError(n))); f.Number(2, "Process time", n => $"{n} s"); }
                break;
            case Service.RoutingTableRead or Service.RoutingTableResponse or Service.RoutingTableWrite or Service.RouterMemoryRead or Service.RouterMemoryResponse or Service.RouterMemoryWrite:
                f.Number(1, "Number of bytes");
                Address(2);
                break;
            case Service.AuthorizeRequest: f.Next(1, "Reserved", Hex); Key(); break;
            case Service.KeyWrite: f.Number(1, "Access level"); Key(); break;
            case Service.AuthorizeResponse or Service.KeyResponse: f.Number(1, "Access level", n => With(n, n == 0xFF ? "access denied" : "")); break;
            case Service.IndividualAddressSerialNumberRead or Service.DomainAddressSerialNumberRead: Serial(); break;
            case Service.IndividualAddressSerialNumberResponse: Serial(); f.Next(2, "Domain address", Hex); f.Rest("Reserved", Hex); break;
            case Service.IndividualAddressSerialNumberWrite: Serial(); f.Number(2, "New address", n => KnxAddress.Individual((ushort)n)); f.Rest("Reserved", Hex); break;
            case Service.DomainAddressSerialNumberResponse or Service.DomainAddressSerialNumberWrite: Serial(); f.Rest("Domain address", Hex); break;
            case Service.DomainAddressWrite or Service.DomainAddressResponse: f.Rest("Domain address", Hex); break;
        }

        // The key of all, which protects nothing, is no secret.
        void Key() { if (f.Left >= 4) f.Next(4, "Key", d => $"{Hex(d)}, no key", f.Peek(4).AsSpan().ContainsAnyExcept((byte)0xFF)); }
    }

    /// <summary>A telegram that nobody has opened. How it is secured can be read all the same.</summary>
    private static FrameField Secured(Telegram t, byte[] frame, int at, int end)
    {
        var f = new Fields(frame, at, end);
        f.Bits(2, (0x3FF, "APCI", _ => $"$3F1, {NameOf(Service.Secure)}"));
        var said = "incomplete frame";
        if (f.Left > 0)
        {
            var i = f.At;
            var scf = new SecurityControlField(frame[i]);
            f.All.Add(new("Security control field", $"${frame[i]:X2}", i, 1)
            {
                Parts =
                [
                    Flag(frame, i, 0x80, "Tool access"),
                    Bits(frame, i, 0x70, "Algorithm", n => n switch { 0 => "authentication only", 1 => "authentication and confidentiality", _ => $"{n}, unknown" }),
                    Flag(frame, i, 0x08, "System broadcast"),
                    Bits(frame, i, 0x07, "Service", n => n switch { 0 => "S-A_Data", 2 => "S-A_Sync_Req", 3 => "S-A_Sync_Res", _ => $"{n}, unknown" }),
                ],
            });
            f.Next(1);
            string Closed(byte[] d) => scf.IsConfidential ? $"{Hex(d)}, encrypted" : Hex(d);
            // What is left before the MAC.
            void Body(string name) { if (f.Left > 4) f.Next(f.Left - 4, name, Closed); }
            switch (scf.Service)
            {
                case SecureService.Data:
                    said = $"S-A_Data, {(scf.IsConfidential ? "encrypted" : "authenticated")}";
                    f.Next(6, "Sequence number", d => { said += $", sequence number {DataSecure.ReadSeq(d)}"; return $"{DataSecure.ReadSeq(d)}"; });
                    Body("Data");
                    break;
                case SecureService.SyncRequest:
                    said = "S-A_Sync_Req";
                    f.Next(6, "Sequence number", d => $"{DataSecure.ReadSeq(d)}");
                    f.Next(6, "Serial number", d => DeviceTalk.Serial(d));
                    Body("Challenge");
                    break;
                case SecureService.SyncResponse:
                    said = "S-A_Sync_Res";
                    f.Next(6, "Challenge", Hex);
                    Body("Sequence numbers");
                    break;
                default: said = "unknown service"; break;
            }
            f.Next(4, "MAC", Hex);
        }
        f.Remains();
        return new("Data Secure", said, at, end - at) { Parts = f.All };
    }

    /// <summary>The same for what does not stand in the frame itself.</summary>
    private static FrameField Placeless(FrameField f) => f with { Start = 0, Length = 0, Mask = 0, Parts = [.. f.Parts.Select(Placeless)] };

    // ------------------------------------------------------------ bytes and bits

    private static string Hex(byte[] d) => $"${Convert.ToHexString(d)}";
    private static ushort Word(byte[] f, int at) => BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(at));

    private static FrameField Bit(byte[] f, int at, int mask, string name, string set, string clear) => Bits(f, at, mask, name, n => n != 0 ? set : clear);
    private static FrameField Flag(byte[] f, int at, int mask, string name) => Bit(f, at, mask, name, "yes", "no");
    private static FrameField Bits(byte[] f, int at, int mask, string name, Func<int, string>? tell = null) => new(name, tell != null ? tell(Within(f[at], mask)) : $"{Within(f[at], mask)}", at, 1) { Mask = mask };
    private static int Within(int number, int mask) => (number & mask) >> System.Numerics.BitOperations.TrailingZeroCount(mask);

    /// <summary>
    /// Goes through a part of the frame from field to field. When a field has not all of its bytes the frame was cut off, or it is another one
    /// than it seems. Then the ones after it are left out too, and what remains can only be told as it is.
    /// </summary>
    private sealed class Fields(byte[] frame, int at, int end)
    {
        private bool _isOver;
        public List<FrameField> All { get; } = [];
        public int At => at;
        public int Left => _isOver ? 0 : end - at;
        public byte[] Peek(int count) => frame[at..(at + count)];
        /// <summary>The next field has some of the same bytes.</summary>
        public void Back(int count) => at -= count;

        private bool Has(int count) => !(_isOver |= end - at < count);

        /// <summary>Goes on without telling them.</summary>
        public void Next(int count) { if (Has(count)) at += count; }
        public void Next(int count, string name, Func<byte[], string> tell, bool isSecret = false)
        {
            if (!Has(count)) return;
            All.Add(new(name, isSecret ? "hidden" : tell(Peek(count)), at, count) { IsSecret = isSecret });
            at += count;
        }

        public void Number(int count, string name, Func<int, string>? tell = null) => Next(count, name, d => Told(d.Aggregate(0, (n, b) => n << 8 | b), tell));

        /// <summary>Several fields that share the next bytes.</summary>
        public void Bits(int count, params (int Mask, string Name, Func<int, string> Tell)[] parts)
        {
            if (!Has(count)) return;
            var number = Peek(count).Aggregate(0, (n, b) => n << 8 | b);
            foreach (var p in parts) All.Add(new(p.Name, p.Tell(Within(number, p.Mask)), at, count) { Mask = p.Mask });
            at += count;
        }

        /// <summary>Bits in the byte that has just been taken.</summary>
        public void Beside(int mask, string name, Func<int, string>? tell = null) => All.Add(new(name, Told(Within(frame[at - 1], mask), tell), at - 1, 1) { Mask = mask });

        /// <summary>All that is left, when there is something.</summary>
        public void Rest(string name, Func<byte[], string> tell, bool isSecret = false) { if (Left > 0) Next(Left, name, tell, isSecret); }

        /// <summary>What nobody has taken.</summary>
        public void Remains() { _isOver = false; Rest("Data", Hex); }

        private static string Told(int number, Func<int, string>? tell) => tell != null ? tell(number) : $"{number}";
    }
}
