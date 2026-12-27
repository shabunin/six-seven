using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>Devices with BCU 1 and BCU 2: tables in the memory of the program, one byte for each pointer.</summary>
public sealed class OldDeviceTests : IDisposable
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>BCU 1 has no load state machines: its memory is written as its mask version says.</summary>
    private const string Masks = """
        <MaskVersion Id="MV-0012" MaskVersion="18" Name="1.2" ManagementModel="Bcu1" MediumTypeRefId="MT-0"><HawkConfigurationData><Procedures>
          <Procedure ProcedureType="Load" ProcedureSubType="all"><LdCtrlConnect /><LdCtrlSetControlVariable Name="EnableVerifyOnWriteDirect" Value="true" />
            <LdCtrlWriteMem Address="269" Size="1" Verify="true" InlineData="00" /><LdCtrlLoadImageMem Address="278" Size="1" /><LdCtrlWriteMem Address="278" Size="1" Verify="true" InlineData="01" />
            <LdCtrlWriteMem Address="256" Size="1" Verify="true" /><LdCtrlWriteMem Address="260" Size="9" Verify="true" /><LdCtrlWriteMem Address="270" Size="8" Verify="true" /><LdCtrlWriteMem Address="281" Size="230" Verify="true" />
            <LdCtrlWriteMem Address="206" Size="9" Verify="true" InlineData="000000000000000000" /><LdCtrlWriteMem Address="278" Size="1" Verify="true" /><LdCtrlWriteMem Address="269" Size="1" Verify="true" InlineData="FF" /><LdCtrlRestart /></Procedure>
          <Procedure ProcedureType="Unload" ProcedureSubType="all"><LdCtrlConnect /><LdCtrlSetControlVariable Name="EnableVerifyOnWriteDirect" Value="true" />
            <LdCtrlWriteMem Address="269" Size="1" Verify="true" InlineData="00" /><LdCtrlWriteMem Address="278" Size="1" Verify="true" InlineData="01" /><LdCtrlWriteMem Address="261" Size="3" Verify="true" InlineData="000000" /><LdCtrlDisconnect /></Procedure>
        </Procedures></HawkConfigurationData></MaskVersion>
        <MaskVersion Id="MV-0025" MaskVersion="37" Name="2.5" ManagementModel="Bcu2" MediumTypeRefId="MT-0"><HawkConfigurationData><Procedures>
          <Procedure ProcedureType="Unload" ProcedureSubType="all"><LdCtrlConnect /><LdCtrlUnload LsmIdx="1" /><LdCtrlUnload LsmIdx="2" /><LdCtrlUnload LsmIdx="3" /><LdCtrlDisconnect /></Procedure>
        </Procedures></HawkConfigurationData></MaskVersion>
        """;

    /// <summary>The usual program, with what an old one has in place of the relative segment and the merged procedures.</summary>
    private static string Program(string mask, string style, string code, string tables, string procedure = "") => Sample.Program
        .Replace("MaskVersion=\"MV-07B0\"", $"MaskVersion=\"{mask}\"", StringComparison.Ordinal)
        .Replace("LoadProcedureStyle=\"MergedProcedure\"", $"LoadProcedureStyle=\"{style}\"", StringComparison.Ordinal)
        .Replace("""<RelativeSegment Id="M-00FA_A-0001-10-ABCD_RS-04-00000" Name="Parameters" Offset="0" Size="8" LoadStateMachine="4" />""", code, StringComparison.Ordinal)
        .Replace("RS-04-00000\" Offset=\"0\"", "AS-PARAMETERS\" Offset=\"96\"", StringComparison.Ordinal).Replace("RS-04-00000\" Offset=\"1\"", "AS-PARAMETERS\" Offset=\"97\"", StringComparison.Ordinal)
        .Replace("<ComObjectTable>", $"<ComObjectTable CodeSegment=\"M-00FA_A-0001-10-ABCD_AS-OBJECTS\" Offset=\"{(mask == "MV-0012" ? 64 : 0)}\">", StringComparison.Ordinal)
        .Replace("Number=\"1\" FunctionText", "Number=\"0\" FunctionText", StringComparison.Ordinal).Replace("Number=\"2\" FunctionText", "Number=\"1\" FunctionText", StringComparison.Ordinal)
        .Replace("</ComObjectRefs>", "</ComObjectRefs>" + tables, StringComparison.Ordinal)
        .Replace(Between(Sample.Program, "<LoadProcedures>", "</LoadProcedures>"), procedure, StringComparison.Ordinal);

    private static string Between(string text, string from, string to) => text[text.IndexOf(from, StringComparison.Ordinal)..(text.IndexOf(to, StringComparison.Ordinal) + to.Length)];

    private static string Segment(string id, int address, byte[] data, params int[] unknown)
    {
        var mask = Enumerable.Repeat((byte)0xFF, data.Length).ToArray();
        foreach (var i in unknown) mask[i] = 0;
        return $"""<AbsoluteSegment Id="M-00FA_A-0001-10-ABCD_AS-{id}" Address="{address}" Size="{data.Length}"><Data>{Convert.ToBase64String(data)}</Data><Mask>{Convert.ToBase64String(mask)}</Mask></AbsoluteSegment>""";
    }

    /// <summary>Two objects, their flags at CE in the memory that forgets, their values at D0 and D1.</summary>
    private static byte[] Objects => [2, 0xCE, 0xD0, 0, 0, 0xD1, 0, 0];

    /// <summary>The memory from 100 of a BCU 1: what the manufacturer has there, the tables, a little code and the parameters at 160.</summary>
    private static string Bcu1()
    {
        var b = Enumerable.Repeat((byte)0xFF, 256).ToArray();
        b.AsSpan(1, 3).Clear();
        new byte[] { 0xFA, 0, 1, 0x10, 0xFF, 0, 0xC9, 0, 0 }.CopyTo(b, 4);
        new byte[] { 0xE0, 0x63, 0xE8, 0x2B, 0x40, 0x50, 0x52, 0x54, 1 }.CopyTo(b, 0x0E);
        b[0x2B] = 0;
        Objects.CopyTo(b, 0x40);
        for (var i = 0x50; i < 0x60; i++) b[i] = (byte)i;
        (b[0x60], b[0x61]) = (1, 5);
        var code = Segment("PARAMETERS", 0x100, b, 1, 2, 3, 0x17, 0x18).Replace("AS-PARAMETERS", "AS-0100", StringComparison.Ordinal);
        return Program("MV-0012", "DefaultProcedure", code, """
            <AddressTable CodeSegment="M-00FA_A-0001-10-ABCD_AS-0100" Offset="22" MaxEntries="8" /><AssociationTable CodeSegment="M-00FA_A-0001-10-ABCD_AS-0100" Offset="43" MaxEntries="8" />
            """).Replace("AS-PARAMETERS", "AS-0100", StringComparison.Ordinal).Replace("AS-OBJECTS", "AS-0100", StringComparison.Ordinal);
    }

    /// <summary>BCU 2 has load state machines in properties, and the program tells what they get.</summary>
    private static string Bcu2()
    {
        byte[] addresses = [1, 0xFF, 0xFF, .. Enumerable.Repeat((byte)0xFF, 16)], links = [0, .. Enumerable.Repeat((byte)0xFF, 16)], program = [.. Objects, .. Enumerable.Range(8, 88).Select(i => (byte)i), 1, 5];
        var code = Segment("0116", 0x116, addresses, 1, 2) + Segment("0140", 0x140, links) + Segment("PARAMETERS", 0x200, program);
        return Program("MV-0025", "ProductProcedure", code, """
            <AddressTable CodeSegment="M-00FA_A-0001-10-ABCD_AS-0116" Offset="0" MaxEntries="8" /><AssociationTable CodeSegment="M-00FA_A-0001-10-ABCD_AS-0140" Offset="0" MaxEntries="8" />
            """, """
            <LoadProcedures><LoadProcedure><LdCtrlConnect /><LdCtrlCompareProp ObjIdx="0" PropId="78" InlineData="000000002500" />
              <LdCtrlUnload LsmIdx="1" /><LdCtrlUnload LsmIdx="2" /><LdCtrlUnload LsmIdx="3" />
              <LdCtrlLoad LsmIdx="1" /><LdCtrlAbsSegment LsmIdx="1" SegType="0" Address="278" Size="19" Access="51" MemType="3" SegFlags="0" /><LdCtrlTaskSegment LsmIdx="1" Address="278" />
              <LdCtrlLoad LsmIdx="2" /><LdCtrlAbsSegment LsmIdx="2" SegType="0" Address="320" Size="17" Access="51" MemType="3" SegFlags="0" /><LdCtrlTaskSegment LsmIdx="2" Address="320" />
              <LdCtrlLoad LsmIdx="3" /><LdCtrlAbsSegment LsmIdx="3" SegType="0" Address="512" Size="98" Access="51" MemType="3" SegFlags="0" /><LdCtrlTaskSegment LsmIdx="3" Address="520" />
              <LdCtrlTaskCtrl2 LsmIdx="3" Callback="0" Address="520" Seg0="0" Seg1="0" />
              <LdCtrlLoadCompleted LsmIdx="1" /><LdCtrlLoadCompleted LsmIdx="2" /><LdCtrlLoadCompleted LsmIdx="3" /><LdCtrlDisconnect /></LoadProcedure></LoadProcedures>
            """).Replace("AS-OBJECTS", "AS-PARAMETERS", StringComparison.Ordinal);
    }

    private KnxProject _file = KnxProject.Open(Sample.Zip(body: Bcu1(), masks: Masks));
    private readonly VirtualBus _bus = new();
    private readonly VirtualLink _link;

    public OldDeviceTests() => _link = new(_bus);

    public void Dispose() => _file.Dispose();

    private System.Xml.Linq.XElement Two => _file.Data.Descendants(_file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");
    private Task<string> Do(DeviceTask task) => new DeviceJob(_file, Two, task).Run(_link, cancel: Cancel);
    private string Untried => string.Join("\n", UntriedLoading.Of(new DeviceJob(_file, Two, DeviceTask.Program), null));
    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes);

    [Fact]
    public async Task A_BCU_1_is_written_as_its_mask_version_says()
    {
        var device = new VirtualDevice(0x1102) { Mask = 0x0012 };
        _bus.Devices.Add(device);
        var plan = DownloadPlan.Of(_file, Two);
        Assert.Equal("Bcu1", plan.Image.Model);
        Assert.Contains("BCU 1 devices was tested with virtual devices only", Untried, StringComparison.Ordinal);
        Assert.Equal("Loaded", await Do(DeviceTask.Program));

        var m = device.Memory;
        // Its own address stays; one group address, linked to the second object. The first has none, so it does not communicate.
        Assert.Equal(("0200000002", "010101", "02CED01300D11700", "0205"), (Hex(m.AsSpan(0x116, 5)), Hex(m.AsSpan(0x12B, 3)), Hex(m.AsSpan(0x140, 8)), Hex(m.AsSpan(0x160, 2))));
        Assert.Equal(("FA000110", 0xFF, 1), (Hex(m.AsSpan(0x104, 4)), m[0x10D], device.Restarts));
        // The program is stopped first, and the group addresses are kept away until the end.
        var writes = _bus.All.Where(t => t.Service == Service.MemoryWrite).Select(t => Hex(t.Data)).ToList();
        Assert.Equal(["010D00", "011601"], writes[..2]);
        Assert.Equal(["011602", "010DFF"], writes[^2..]);
        _bus.All.Clear();
        Assert.Equal("No differences", await Do(DeviceTask.Compare));
        m[0x161] = 7;
        Assert.Equal("1 byte differs: the parameters", await Do(DeviceTask.Compare));
        // The second object is told to be read too, and it is linked no more.
        (m[0x161], m[0x146], m[0x12B]) = (5, 0x1F, 0);
        var job = new DeviceJob(_file, Two, DeviceTask.Compare);
        await job.Run(_link, cancel: Cancel);
        // These master data do not tell where the tables are, so the links are told as bytes.
        Assert.Equal(["Flags: C-W--- | CRW---", "The tables: byte 299: 01 | 00", "The tables: byte 326: 17 | 1F"], job.Comparison().Findings.Select(f => $"{f.Name}: {f.Wanted} | {f.Got}"));
        Assert.Empty(_bus.Changes);

        Assert.Equal("Application unloaded", await Do(DeviceTask.Unload));
        Assert.Equal(("00", "01", "000000"), (Hex(m.AsSpan(0x10D, 1)), Hex(m.AsSpan(0x116, 1)), Hex(m.AsSpan(0x105, 3))));
    }

    /// <summary>
    /// A program need not tell how many entries its tables may hold. Then nobody knows where a table ends. What lies behind
    /// its last entry in the same memory is loaded as it is: here the links, the objects and the parameters.
    /// </summary>
    [Fact]
    public async Task What_lies_behind_a_table_of_unknown_size_is_loaded()
    {
        _file.Dispose();
        _file = KnxProject.Open(Sample.Zip(body: Bcu1().Replace(" MaxEntries=\"8\"", "", StringComparison.Ordinal), masks: Masks));
        var device = new VirtualDevice(0x1102) { Mask = 0x0012 };
        _bus.Devices.Add(device);
        Assert.Equal("Loaded", await Do(DeviceTask.Program));
        var m = device.Memory;
        Assert.Equal(("0200000002", "010101", "02CED01300D11700", "0205"), (Hex(m.AsSpan(0x116, 5)), Hex(m.AsSpan(0x12B, 3)), Hex(m.AsSpan(0x140, 8)), Hex(m.AsSpan(0x160, 2))));
        Assert.Equal("No differences", await Do(DeviceTask.Compare));
    }

    [Fact]
    public async Task A_BCU_2_is_loaded_as_its_program_says()
    {
        _file.Dispose();
        _file = KnxProject.Open(Sample.Zip(body: Bcu2(), masks: Masks));
        var device = new VirtualDevice(0x1102) { Mask = 0x0025 }.Empty(0, 0xFA, 1, 2, 3, 4);
        device.Set(0, 78, 0, 6, 0, 0, 0, 0, 0x25, 0);
        _bus.Devices.Add(device);
        Assert.Contains("BCU 2 devices was tested with virtual devices only", Untried, StringComparison.Ordinal);
        Assert.Equal("Loaded", await Do(DeviceTask.Program));

        var m = device.Memory;
        Assert.Equal(("0200000002", "010101", "02CED01300D11700", "0205"), (Hex(m.AsSpan(0x116, 5)), Hex(m.AsSpan(0x140, 3)), Hex(m.AsSpan(0x200, 8)), Hex(m.AsSpan(0x260, 2))));
        Assert.All(Enumerable.Range(1, 3), i => Assert.Equal(1, device.Properties[((byte)i, 5)].Data[0]));
        _bus.All.Clear();
        Assert.Equal("No differences", await Do(DeviceTask.Compare));
        Assert.Empty(_bus.Changes);

        // Another kind of hardware is not loaded.
        device.Set(0, 78, 0, 6, 0, 0, 0, 0, 0x26, 0);
        Assert.Contains("does not match the device type in the project", (await Assert.ThrowsAsync<BusException>(() => Do(DeviceTask.Program))).Message, StringComparison.Ordinal);
    }
}
