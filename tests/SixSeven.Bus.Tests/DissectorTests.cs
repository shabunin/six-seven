using SixSeven.Bus;
using Xunit;

namespace SixSeven.Bus.Tests;

/// <summary>A frame taken apart: which bytes and bits are what, layer by layer.</summary>
public sealed class DissectorTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));

    private static Heard Heard(string frame, bool isSecure = false) => Heard(Hex(frame), isSecure);
    private static Heard Heard(byte[] frame, bool isSecure = false) =>
        BusmonFrame.TryRead(frame, out var bm) ? Bus.Heard.FromMonitor(1, default, bm)
        : Telegram.TryRead(frame, out var t) ? new(1, default, isSecure ? new() { Source = t.Source, Destination = t.Destination, IsGroup = t.IsGroup, Content = t.Content, IsSecure = true } : t)
        : throw new InvalidDataException(Convert.ToHexString(frame));

    private sealed class House : IFrameNames
    {
        public string NameOfDevice(ushort address) => address == 0x1105 ? "Weather station" : "";
        public string NameOfGroup(ushort address) => address == 0x0803 ? "Temperature outside" : "";
        public string Text(ushort group) => KnxAddress.Group(group);
        public string TypeOfValue(ushort group) => group == 0x0803 ? "temperature (°C)" : "";
        public string Value(Telegram t) => t.Destination == 0x0803 ? "21 °C" : "";
    }

    /// <summary>All fields as lines: the bits, the name, the value, and behind it the first byte and how many there are.</summary>
    private static string Lines(Heard h, IFrameNames? names = null)
    {
        var lines = new List<string>();
        void Go(FrameField f, int depth)
        {
            var bits = f.BitsIn(h.Frame);
            lines.Add($"{new string(' ', 2 * depth)}{(bits.Length > 0 ? $"{bits} " : "")}{f.Name}: {f.Value}{(f.Length > 0 ? $" @{f.Start}+{f.Length}" : "")}");
            foreach (var p in f.Parts) Go(p, depth + 1);
        }
        foreach (var layer in Dissector.Of(h, names)) Go(layer, 0);
        return string.Join('\n', lines);
    }

    private static string Text(string expected) => expected.ReplaceLineEndings("\n");

    [Fact]
    public void A_value_for_a_group_is_told_layer_by_layer() => Assert.Equal(Text("""
        cEMI: L_Data.ind @0+2
          Message code: $29, L_Data.ind @0+1
          Additional information: none @1+1
        Data link layer: 1.1.5 → 1/0/3, low priority @2+7
          Control field 1: $BC @2+1
            1... .... Frame type: standard @2+1
            ..1. .... Repeat: not repeated @2+1
            ...1 .... System broadcast: no @2+1
            .... 11.. Priority: low @2+1
            .... ..0. Acknowledge request: no @2+1
            .... ...0 Confirm: no error @2+1
          Control field 2: $E0 @3+1
            1... .... Address type: group address @3+1
            .110 .... Hop count: 6 @3+1
            .... 0000 Extended frame format: 0 @3+1
          Source: 1.1.5 Weather station @4+2
          Destination: 1/0/3 Temperature outside @6+2
          Length: 3 @8+1
        Transport layer: T_Data_Group @9+1
          0000 00.. TPCI: T_Data_Group @9+1
        Application layer: Write: 21 °C @9+4
          .... ..00 10.. .... APCI: $080, A_GroupValue_Write @9+2
          Value: $0C1A | 21 °C @11+2
          Data type: temperature (°C)
        """), Lines(Heard("29 00 BC E0 11 05 08 03 03 00 80 0C 1A"), new House()));

    /// <summary>A small value has no bytes of its own. Without a project there are no names.</summary>
    [Fact]
    public void A_small_value_stands_beside_the_service() => Assert.Equal(
        ["Application layer: Response: $01 @9+2", "  .... ..00 01.. .... APCI: $040, A_GroupValue_Response @9+2", "  ..00 0001 Value: $01 @10+1"],
        Lines(Heard("29 00 BC E0 11 05 08 04 01 00 41")).Split('\n')[^3..]);

    [Theory]
    [InlineData("29 00 9C E0 11 05 08 03 01 00 81", "cEMI: L_Data.ind", "Data link layer: 1.1.5 → 1/0/3, low priority, repeated", "Repeat: repeated")]
    [InlineData("2E 00 BD E0 11 FA 08 03 01 00 81", "cEMI: L_Data.con, not confirmed", "Data link layer: 1.1.250 → 1/0/3, low priority", "Confirm: error")]
    [InlineData("2E 00 B0 60 11 FA 11 05 00 80", "cEMI: L_Data.con", "Data link layer: 1.1.250 → 1.1.5, system priority", "Repeat on error: yes")]
    [InlineData("11 00 A4 E0 00 00 00 00 01 01 00", "cEMI: L_Data.req", "Data link layer: 0.0.0 → broadcast, normal priority", "System broadcast: yes")]
    [InlineData("29 0A 02 08 05 00 FA 01 02 03 04 FF BC E0 11 05 08 03 01 00 81", "cEMI: L_Data.ind", "Data link layer: 1.1.5 → 1/0/3, low priority", "RF information: $0500FA01020304FF")]
    [InlineData("29 00 3C E0 11 05 08 03 01 00 81", "cEMI: L_Data.ind", "Data link layer: 1.1.5 → 1/0/3, low priority", "Frame type: extended")]
    public void The_bits_of_the_control_fields_are_told(string frame, string cemi, string link, string field)
    {
        var lines = Lines(Heard(frame)).Split('\n').Select(l => l.Split(" @")[0]).ToList();
        Assert.Contains(cemi, lines);
        Assert.Contains(link, lines);
        Assert.Contains(lines, l => l.EndsWith(field, StringComparison.Ordinal));
    }

    /// <summary>A frame of the line: the time and the state are from the interface, and at the end there is a checksum.</summary>
    [Fact]
    public void A_frame_of_the_line_is_told_layer_by_layer() => Assert.Equal(Text("""
        cEMI: L_Busmon.ind @0+9
          Message code: $2B, L_Busmon.ind @0+1
          Additional information: 7 bytes @1+8
            Busmonitor status: $02 @2+3
              Type ID: $03 @2+1
              Length: 1 @3+1
              0... .... Frame error: no @4+1
              .0.. .... Bit error: no @4+1
              ..0. .... Parity error: no @4+1
              .... 0... Lost: no @4+1
              .... .010 Sequence number: 2 @4+1
            Relative timestamp: $1020 @5+4
              Type ID: $04 @5+1
              Length: 2 @6+1
        Data link layer: 1.1.5 → 1/0/1, low priority @9+6
          Control field: $BC @9+1
            1... .... Frame type: standard @9+1
            ..1. .... Repeat: not repeated @9+1
            .... 11.. Priority: low @9+1
          Source: 1.1.5 @10+2
          Destination: 1/0/1 @12+2
          NPCI, length: $E1 @14+1
            1... .... Address type: group address @14+1
            .110 .... Hop count: 6 @14+1
            .... 0001 Length: 1 @14+1
          Checksum: $3E, correct @17+1
        Transport layer: T_Data_Group @15+1
          0000 00.. TPCI: T_Data_Group @15+1
        Application layer: Write: $01 @15+2
          .... ..00 10.. .... APCI: $080, A_GroupValue_Write @15+2
          ..00 0001 Value: $01 @16+1
        """), Lines(Heard("2B 07 03 01 02 04 02 10 20 BC 11 05 08 01 E1 00 81 3E")));

    [Theory]
    [InlineData("2B 03 03 01 05 CC", "  Acknowledgement: $CC, Ack @5+1")]
    [InlineData("2B 03 03 01 05 0C", "  Acknowledgement: $0C, Nack @5+1")]
    [InlineData("2B 03 03 01 05 C0", "Data link layer: Busy @5+1")]
    [InlineData("2B 03 03 01 05 77", "  Acknowledgement: $77, unknown @5+1")]
    [InlineData("2B 03 03 01 85 BC 11 05", "Data link layer: incomplete frame @5+3")]
    [InlineData("2B 03 03 01 85 BC 11 05", "  Data: $BC1105 @5+3")]
    [InlineData("2B 03 03 01 00 BC 11 05 08 01 E1 00 81 08", "  Checksum: $08, incorrect (expected $3E) @13+1")]
    [InlineData("2B 03 03 01 00 BC 11 05 08 01 E1 00 81 08", "Data link layer: 1.1.5 → 1/0/1, low priority, checksum error @5+6")]
    [InlineData("2B 03 03 01 00 3C E0 11 05 08 01 01 00 81 D4", "  Extended control field: $E0 @6+1")]
    public void What_else_is_on_the_line_is_told_too(string frame, string line) => Assert.Contains(line, Lines(Heard(frame)).Split('\n'));

    /// <param name="content">The transport and the application layer.</param>
    [Theory]
    [InlineData("80", "Transport layer: T_Connect @9+1|  TPCI: T_Connect @9+1")]
    [InlineData("81", "Transport layer: T_Disconnect @9+1|  TPCI: T_Disconnect @9+1")]
    [InlineData("CE", "Transport layer: T_ACK, sequence number 3 @9+1|  11.. ..10 TPCI: T_ACK @9+1|  ..00 11.. Sequence number: 3 @9+1")]
    [InlineData("C3", "Transport layer: T_NAK, sequence number 0 @9+1|  11.. ..11 TPCI: T_NAK @9+1|  ..00 00.. Sequence number: 0 @9+1")]
    [InlineData("4F D5 00 38 10 01", "Transport layer: T_Data_Connected, sequence number 3 @9+1|  01.. .... TPCI: T_Data_Connected @9+1|  ..00 11.. Sequence number: 3 @9+1"
        + "|Application layer: Property value read: object 0, property 56 (max. APDU length) @9+6|  .... ..11 1101 0101 APCI: $3D5, A_PropertyValue_Read @9+2|  Object index: 0, device object @11+1"
        + "|  Property ID: 56, max. APDU length @12+1|  0001 .... .... .... Number of elements: 1 @13+2|  .... 0000 0000 0001 Start index: 1 @13+2")]
    [InlineData("03 D6 03 05 10 01 01", "Transport layer: T_Data_Individual @9+1|  0000 00.. TPCI: T_Data_Individual @9+1"
        + "|Application layer: Property value response: object 3, property 5 (load state): $01 @9+7|  .... ..11 1101 0110 APCI: $3D6, A_PropertyValue_Response @9+2|  Object index: 3 @11+1"
        + "|  Property ID: 5, load state @12+1|  0001 .... .... .... Number of elements: 1 @13+2|  .... 0000 0000 0001 Start index: 1 @13+2|  Data: $01, loaded @15+1")]
    [InlineData("42 84 40 10 DEADBEEF", "Transport layer: T_Data_Connected, sequence number 0 @9+1|  01.. .... TPCI: T_Data_Connected @9+1|  ..00 00.. Sequence number: 0 @9+1"
        + "|Application layer: Memory write: $4010, 4 bytes: $DEADBEEF @9+8|  .... ..10 10.. .... APCI: $280, A_Memory_Write @9+2|  ..00 0100 Number of bytes: 4 @10+1|  Memory address: $4010 @11+2|  Data: $DEADBEEF @13+4")]
    [InlineData("03 40 07 B0", "Transport layer: T_Data_Individual @9+1|  0000 00.. TPCI: T_Data_Individual @9+1"
        + "|Application layer: Device descriptor response: mask 07B0 @9+4|  .... ..11 01.. .... APCI: $340, A_DeviceDescriptor_Response @9+2|  ..00 0000 Descriptor type: 0 @10+1|  Mask version: $07B0 @11+2")]
    [InlineData("03 81 02 00", "Transport layer: T_Data_Individual @9+1|  0000 00.. TPCI: T_Data_Individual @9+1"
        + "|Application layer: Master reset: erase code 2 (factory reset), channel 0 @9+4|  .... ..11 10.. .... APCI: $380, A_Restart @9+2|  ..0. .... Response: no @10+1|  .... ...1 Restart type: master reset @10+1|  Erase code: 2, factory reset @11+1|  Channel: 0 @12+1")]
    [InlineData("01 CE 00 11 00 10 36 01 00 02 1106000000000001", "Transport layer: T_Data_Individual @9+1|  0000 00.. TPCI: T_Data_Individual @9+1"
        + "|Application layer: Property ext value write confirmed: object type 17, property 54, element 2: $1106000000000001 @9+18|  .... ..01 1100 1110 APCI: $1CE, A_PropertyExtValue_WriteCon @9+2"
        + "|  Object type: 17, security object @11+2|  0000 0000 0001 .... Object instance: 1 @13+2|  .... 0000 0011 0110 Property ID: 54 @14+2|  Number of elements: 1 @16+1|  Start index: 2 @17+2|  Data: $1106000000000001 @19+8")]
    // A service that has no name, and one with fewer bytes than it should have.
    [InlineData("02 F0 01 02", "Transport layer: T_Data_Individual @9+1|  0000 00.. TPCI: T_Data_Individual @9+1"
        + "|Application layer: Service $2F0: $0102 @9+4|  .... ..10 1111 0000 APCI: $2F0, unknown @9+2|  Data: $0102 @11+2")]
    [InlineData("03 D5 00 38 10", "Transport layer: T_Data_Individual @9+1|  0000 00.. TPCI: T_Data_Individual @9+1"
        + "|Application layer: Property value read: $003810 @9+5|  .... ..11 1101 0101 APCI: $3D5, A_PropertyValue_Read @9+2|  Object index: 0, device object @11+1|  Property ID: 56, max. APDU length @12+1|  Data: $10 @13+1")]
    public void Services_are_told_field_by_field(string content, string expected)
    {
        var bytes = Hex(content);
        var lines = Lines(Heard([0x29, 0, 0xB0, 0x60, 0x11, 0x05, 0x11, 0xFA, (byte)(bytes.Length - 1), .. bytes])).Split('\n');
        Assert.Equal(expected.Replace("|", "\n", StringComparison.Ordinal), string.Join('\n', lines.SkipWhile(l => !l.StartsWith("Transport", StringComparison.Ordinal))));
    }

    /// <summary>Numbers that the specification has names for.</summary>
    [Theory]
    [InlineData("03 D6 02 01 10 01 0002", "Data: $0002, association table object")]
    [InlineData("03 D7 04 05 10 01 01000000000000000000", "Data: $01000000000000000000, start loading")]
    [InlineData("03 D5 00 0B 00 00", "Start index: 0, number of elements")]
    [InlineData("03 D9 00 38 07 84 0001 30", "Write enable: yes|Property data type: 4, PDT_UNSIGNED_INT|Max. number of elements: 1|Read level: 3|Write level: 0")]
    [InlineData("03 D9 03 0D 04 15 0001 3F", "Property data type: 21, PDT_GENERIC_05")]
    [InlineData("03 A1 00 0005", "Response: yes|Error code: 0, no error|Process time: 5 s")]
    [InlineData("03 A1 02 0000", "Error code: 2, unsupported erase code")]
    [InlineData("03 81 07 00", "Erase code: 7, factory reset without individual address")]
    [InlineData("03 D4 FF", "Access level: 255, access denied")]
    [InlineData("01 FC 00 004010", "Return code: $00, success|Memory address: $004010")]
    [InlineData("02 C1 12 4010 AABB", "Address extension: $1|Number of bytes: 2|Memory address: $4010")]
    [InlineData("01 C8 0000 00B0 01", "Object type: 0, device object")]
    public void Numbers_have_their_names(string content, string expected)
    {
        var bytes = Hex(content);
        var lines = Dissector.Below(Dissector.Of(Heard([0x29, 0, 0xB0, 0x60, 0x11, 0x05, 0x11, 0xFA, (byte)(bytes.Length - 1), .. bytes]))).Select(f => $"{f.Name}: {f.Value}").ToList();
        foreach (var e in expected.Split('|')) Assert.Contains(e, lines);
    }

    /// <summary>Services are called as in the specification.</summary>
    [Theory]
    [InlineData(Service.AdcRead, "A_ADC_Read")]
    [InlineData(Service.IndividualAddressSerialNumberWrite, "A_IndividualAddressSerialNumber_Write")]
    [InlineData(Service.FunctionPropertyCommand, "A_FunctionPropertyCommand")]
    [InlineData(Service.FunctionPropertyState, "A_FunctionPropertyState_Read")]
    [InlineData(Service.FunctionPropertyExtResponse, "A_FunctionPropertyExtState_Response")]
    [InlineData(Service.MemoryExtResponse, "A_MemoryExtended_ReadResponse")]
    [InlineData(Service.AuthorizeRequest, "A_Authorize_Request")]
    [InlineData(Service.RouterMemoryRead, "RouterMemoryRead")]
    [InlineData((Service)0x2F0, "unknown")]
    public void Services_have_the_names_of_the_specification(Service service, string name) => Assert.Equal(name, Dissector.NameOf(service));

    /// <summary>It stands there which bytes are a key, and not what is in them.</summary>
    [Theory]
    [InlineData("03 D1 00 11223344", "Key: hidden @12+4", true)]
    [InlineData("03 D1 00 FFFFFFFF", "Key: $FFFFFFFF, no key @12+4", false)]
    [InlineData("03 D3 02 11223344", "Key: hidden @12+4", true)]
    [InlineData("01 CE 00 11 00 10 38 01 00 01 00112233445566778899AABBCCDDEEFF", "Data: hidden @19+16", true)]
    public void Keys_are_not_told(string content, string line, bool isSecret)
    {
        var bytes = Hex(content);
        var h = Heard([0x29, 0, 0xB0, 0x60, 0x11, 0x05, 0x11, 0xFA, (byte)(bytes.Length - 1), .. bytes]);
        var all = Lines(h);
        Assert.Contains($"  {line}", all.Split('\n'));
        if (isSecret) Assert.DoesNotContain("112233", all, StringComparison.Ordinal);
        Assert.Equal(isSecret, All(Dissector.Of(h)).Any(f => f.IsSecret));
    }

    [Fact]
    public void What_is_secured_is_told_as_far_as_it_can_be_read() => Assert.Equal(Text("""
        Data Secure: S-A_Data, encrypted, sequence number 4 @9+19
          .... ..11 1111 0001 APCI: $3F1, Secure Service @9+2
          Security control field: $90 @11+1
            1... .... Tool access: yes @11+1
            .001 .... Algorithm: authentication and confidentiality @11+1
            .... 0... System broadcast: no @11+1
            .... .000 Service: S-A_Data @11+1
          Sequence number: 4 @12+6
          Data: $6767242A2308, encrypted @18+6
          MAC: $CA76A117 @24+4
        """), Lines(Heard("29 00 30 60 FF 67 FF 00 12 03 F1 90 000000000004 6767242A2308 CA76A117")).Split("TPCI: T_Data_Individual @9+1\n")[1]);

    [Theory]
    [InlineData("92 000000000007 00FA01020304 A1A2A3A4A5A6 01020304", "S-A_Sync_Req|Sequence number: 7 @12+6|Serial number: 00FA:01020304 @18+6|Challenge: $A1A2A3A4A5A6, encrypted @24+6|MAC: $01020304 @30+4")]
    [InlineData("93 B1B2B3B4B5B6 C1C2C3C4C5C6C7C8C9CACBCC 01020304", "S-A_Sync_Res|Challenge: $B1B2B3B4B5B6 @12+6|Sequence numbers: $C1C2C3C4C5C6C7C8C9CACBCC, encrypted @18+12|MAC: $01020304 @30+4")]
    [InlineData("80 000000000009 0080 0C1A 01020304", "S-A_Data, authenticated, sequence number 9|Sequence number: 9 @12+6|Data: $00800C1A @18+4|MAC: $01020304 @22+4")]
    public void The_kinds_of_secured_telegrams_are_told_apart(string content, string expected)
    {
        var bytes = Hex($"03F1{content}");
        var lines = Lines(Heard([0x29, 0, 0xB0, 0x60, 0x11, 0x05, 0x11, 0xFA, (byte)(bytes.Length - 1), .. bytes])).Split('\n').Select(l => l.Trim()).ToList();
        var parts = expected.Split('|');
        Assert.Contains(lines, l => l.StartsWith($"Data Secure: {parts[0]} @", StringComparison.Ordinal));
        foreach (var p in parts[1..]) Assert.Contains(p, lines);
    }

    /// <summary>A telegram that was opened came in another form than it is shown.</summary>
    [Fact]
    public void An_opened_telegram_tells_that_it_was_secured()
    {
        Assert.Equal("Data Secure: decrypted", Lines(Heard("29 00 BC E0 11 05 08 03 03 00 80 0C 1A", isSecure: true)).Split('\n')[0]);
        // The Bus Monitor has the frame as it was on the line, so what was in it comes after it.
        var bm = Heard("2B 03 03 01 00 BC 11 05 08 03 EF 03 F1 10 000000000005 A1A2 01020304 00").Monitor!;
        var opened = Bus.Heard.FromMonitor(1, default, bm with { Telegram = new() { Source = 0x1105, Destination = 0x0803, IsGroup = true, IsSecure = true, Content = [0, 0x80, 0x0C, 0x1A] } });
        var lines = Lines(opened, new House()).Split('\n');
        Assert.Contains(lines, l => l.StartsWith("Data Secure: S-A_Data, encrypted, sequence number 5 @", StringComparison.Ordinal));
        Assert.Equal(["Application layer: Write: 21 °C", "  APCI: $080, A_GroupValue_Write", "  Value: $0C1A | 21 °C", "  Data type: temperature (°C)"], lines[^4..]);
    }

    private static IEnumerable<FrameField> All(IEnumerable<FrameField> fields) => fields.SelectMany(f => All(f.Parts).Prepend(f));

    /// <summary>Whatever comes, each byte belongs to something, and nothing goes beyond the end.</summary>
    [Fact]
    public void Every_byte_belongs_to_a_field()
    {
        var random = new Random(7);
        var services = Enum.GetValues<Service>();
        for (var n = 0; n < 6000; n++)
        {
            var content = new byte[1 + random.Next(0, 24)];
            random.NextBytes(content);
            if (content.Length > 1 && n % 4 != 0)
            {
                var service = (int)services[random.Next(services.Length)];
                (content[0], content[1]) = ((byte)(content[0] & 0x7C | service >> 8), (byte)((service & 0xFF) | (Telegram.HasTenBits(service) ? 0 : content[1] & 0x3F)));
            }
            byte[] rest = [(byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)];
            var length = (byte)(content.Length - 1);
            byte[] frame = (n % 5) switch
            {
                0 when length < 16 => [0x2B, 0x07, 0x03, 0x01, (byte)n, 0x04, 0x02, 1, 2, 0xBC, .. rest, (byte)(random.Next(16) << 4 | length), .. content, (byte)n],
                1 => [0x2B, 0x03, 0x03, 0x01, (byte)n, 0x3C, (byte)random.Next(256), .. rest, length, .. content, (byte)n],
                2 => [0x2B, 0x03, 0x03, 0x01, (byte)n, .. content],
                3 => [0x29, 0x04, 0xFE, 0x02, 7, 7, (byte)random.Next(256), (byte)random.Next(256), .. rest, length, .. content],
                _ => [0x2E, 0x00, (byte)random.Next(256), (byte)random.Next(256), .. rest, length, .. content],
            };
            var h = Heard(frame);
            var layers = Dissector.Of(h);
            var text = Convert.ToHexString(frame);
            for (var i = 0; i < frame.Length; i++) Assert.True(All(layers.SelectMany(l => l.Parts)).Any(f => f.Start <= i && i < f.Start + f.Length), $"{text}: byte {i}");
            foreach (var f in All(layers)) Assert.True(f.Start >= 0 && f.Start + f.Length <= frame.Length && f.Name.Length > 0, $"{text}: {f.Name}");
        }
    }

    /// <summary>A click on a byte finds the field that it is in, and the byte before its bits.</summary>
    [Fact]
    public void A_byte_leads_to_its_field()
    {
        var group = Dissector.Of(Heard("29 00 BC E0 11 05 08 03 01 00 81"));
        Assert.Equal(["Message code", "Additional information", "Control field 1", "Control field 2", "Source", "Source", "Destination", "Destination", "Length", "TPCI", "Value"],
            Enumerable.Range(0, 11).Select(i => Dissector.At(group, i)!.Name));
        var property = Dissector.Of(Heard("29 00 B0 60 11 05 11 FA 05 03 D5 00 38 10 01"));
        Assert.Equal(["TPCI", "APCI", "Object index", "Property ID", "Number of elements", "Start index"], Enumerable.Range(9, 6).Select(i => Dissector.At(property, i)!.Name));
        var line = Dissector.Of(Heard("2B 07 03 01 02 04 02 10 20 BC 11 05 08 01 E1 00 81 3E"));
        Assert.Equal(["Busmonitor status", "Relative timestamp", "Checksum"], new[] { 4, 7, 17 }.Select(i => Dissector.At(line, i)!.Name));
        Assert.Null(Dissector.At(group, 11));
        Assert.Null(Dissector.At(group, -1));
    }
}
