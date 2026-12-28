using System.IO.Compression;
using System.Text.RegularExpressions;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace VirtualDevices.Tests;

/// <summary>
/// The project of a small house, made up for the tests. A push button and a sensor are in rooms. A dimmer and an actuator for a blind are
/// in a cabinet. One device is of an old kind that cannot be here, one is not used yet, and one has no program.
/// </summary>
internal static class House
{
    /// <summary>The numbers of the devices in the project.</summary>
    public const int Button = 101, Dimmer = 102, Blind = 103, Sensor = 104, Old = 105, New = 106, Bare = 107;
    /// <summary>The numbers of its rooms.</summary>
    public const int Kitchen = 203, Living = 204, Cabinet = 205;

    /// <summary>The same switch in another colour.</summary>
    public const string Black = "M-00FA_H-1-1_P-SW3";

    private const string A = "M-00FA_A-0001-10-ABCD";

    /// <summary>What the one program can be: the first parameter tells which of these channels there are.</summary>
    private static readonly (int Kind, int Channel, string Text, (int Number, string Text, string Size, string Flags, string Type)[] Objects)[] Channels =
    [
        (1, 1, "Button 1", [(1, "On/off", "1 Bit", "T", "1-1"), (2, "Dimming", "4 Bit", "T", "3-7")]),
        (1, 2, "Button 2", [(3, "Up/down", "1 Bit", "T", "1-8"), (4, "Stop", "1 Bit", "T", "1-7")]),
        (2, 3, "Output A", [(5, "On/off", "1 Bit", "W", "1-1"), (6, "Dimming", "4 Bit", "W", "3-7"), (7, "Value", "1 Byte", "W", "5-1"), (8, "Status", "1 Byte", "RT", "5-1")]),
        (3, 4, "Drive A", [(9, "Up/down", "1 Bit", "W", "1-8"), (10, "Stop", "1 Bit", "W", "1-7"), (11, "Position", "1 Byte", "W", "5-1"), (12, "Position status", "1 Byte", "RT", "5-1")]),
        (4, 5, "Measured values", [(13, "Temperature", "2 Bytes", "RT", "9-1"), (14, "Window", "1 Bit", "RT", "1-19"), (15, "Counter", "2 Bytes", "RT", "7-1")]),
    ];

    private static string Is(string flags, char which) => flags.Contains(which) ? "Enabled" : "Disabled";

    private static string Program => $"""
        <ManufacturerData><Manufacturer RefId="M-00FA"><ApplicationPrograms>
          <ApplicationProgram Id="{A}" ApplicationNumber="1" ApplicationVersion="16" ProgramType="ApplicationProgram" MaskVersion="MV-07B0" Name="House" LoadProcedureStyle="MergedProcedure" PeiType="0" DefaultLanguage="en-US">
            <Static>
              <Code><RelativeSegment Id="{A}_RS-04-00000" Name="Parameters" Offset="0" Size="8" LoadStateMachine="4" /></Code>
              <ParameterTypes>
                <ParameterType Id="{A}_PT-Kind" Name="Kind"><TypeRestriction Base="Value" SizeInBit="8">{string.Concat(new[] { "push button", "dimmer", "blind actuator", "sensor" }.Select((t, i) => $"""<Enumeration Text="{t}" Value="{i + 1}" Id="{A}_PT-Kind_EN-{i + 1}" />"""))}</TypeRestriction></ParameterType>
                <ParameterType Id="{A}_PT-Delay" Name="Delay"><TypeNumber SizeInBit="8" Type="unsignedInt" minInclusive="0" maxInclusive="60" /></ParameterType>
              </ParameterTypes>
              <Parameters>
                <Parameter Id="{A}_P-1" Name="kind" ParameterType="{A}_PT-Kind" Text="Kind" Value="1"><Memory CodeSegment="{A}_RS-04-00000" Offset="0" BitOffset="0" /></Parameter>
                <Parameter Id="{A}_P-2" Name="delay" ParameterType="{A}_PT-Delay" Text="Delay" SuffixText="s" Value="5"><Memory CodeSegment="{A}_RS-04-00000" Offset="1" BitOffset="0" /></Parameter>
              </Parameters>
              <ParameterRefs><ParameterRef Id="{A}_P-1_R-1" RefId="{A}_P-1" /><ParameterRef Id="{A}_P-2_R-2" RefId="{A}_P-2" /></ParameterRefs>
              <ComObjectTable>{string.Concat(Channels.SelectMany(c => c.Objects.Select(o => $"""<ComObject Id="{A}_O-{o.Number}" Name="o{o.Number}" Text="{c.Text}" Number="{o.Number}" FunctionText="{o.Text}" ObjectSize="{o.Size}" ReadFlag="{Is(o.Flags, 'R')}" WriteFlag="{Is(o.Flags, 'W')}" CommunicationFlag="Enabled" TransmitFlag="{Is(o.Flags, 'T')}" UpdateFlag="Disabled" ReadOnInitFlag="Disabled" DatapointType="DPST-{o.Type}" />""")))}</ComObjectTable>
              <ComObjectRefs>{string.Concat(Channels.SelectMany(c => c.Objects.Select(o => $"""<ComObjectRef Id="{A}_O-{o.Number}_R-{o.Number}" RefId="{A}_O-{o.Number}" />""")))}</ComObjectRefs>
              <LoadProcedures>
                <LoadProcedure MergeId="2"><LdCtrlRelSegment LsmIdx="4" Size="8" Mode="1" Fill="255" AppliesTo="full" /><LdCtrlRelSegment LsmIdx="4" Size="8" Mode="0" Fill="0" AppliesTo="par" /></LoadProcedure>
                <LoadProcedure MergeId="4"><LdCtrlWriteRelMem ObjIdx="4" Offset="0" Size="8" Verify="true" AppliesTo="full,par" /></LoadProcedure>
              </LoadProcedures>
            </Static>
            <Dynamic>
              <ChannelIndependentBlock><ParameterBlock Id="{A}_PB-1" Name="general" Text="General"><ParameterRefRef RefId="{A}_P-1_R-1" /><ParameterRefRef RefId="{A}_P-2_R-2" /></ParameterBlock></ChannelIndependentBlock>
              <choose ParamRefId="{A}_P-1_R-1">{string.Concat(Channels.GroupBy(c => c.Kind).Select(k => $"""<when test="{k.Key}">{string.Concat(k.Select(c => $"""<Channel Id="{A}_CH-{c.Channel}" Name="c{c.Channel}" Number="{c.Channel}" Text="{c.Text}">{string.Concat(c.Objects.Select(o => $"""<ComObjectRefRef RefId="{A}_O-{o.Number}_R-{o.Number}" />"""))}</Channel>"""))}</when>"""))}</choose>
            </Dynamic>
          </ApplicationProgram>
        </ApplicationPrograms></Manufacturer></ManufacturerData>
        """;

    private const string OldProgram = """
        <ManufacturerData><Manufacturer RefId="M-00FA"><ApplicationPrograms>
          <ApplicationProgram Id="M-00FA_A-0002-10-ABCD" ApplicationNumber="2" ApplicationVersion="16" ProgramType="ApplicationProgram" MaskVersion="MV-0701" Name="Old switch" LoadProcedureStyle="DefaultProcedure" PeiType="0" DefaultLanguage="en-US"><Static /><Dynamic /></ApplicationProgram>
        </ApplicationPrograms></Manufacturer></ManufacturerData>
        """;

    private static readonly (string Address, string Name, string Type)[] Groups =
    [
        ("1/1/1", "Worktop, on/off", "1-1"), ("1/1/2", "Worktop, dimming", "3-7"), ("1/1/3", "Worktop, status", "5-1"),
        ("2/1/1", "Terrace, up/down", "1-8"), ("2/1/2", "Terrace, stop", "1-7"), ("2/1/3", "Terrace, position", "5-1"),
        ("3/1/1", "Temperature", "9-1"), ("3/1/2", "Terrace door", "1-19"), ("3/1/3", "", "7-1"),
    ];

    private static int Number(string address) => address.Split('/').Select(int.Parse).ToArray() is [var a, var b, var c] ? a << 11 | b << 8 | c : 0;

    private static string Device(int id, int? address, string name, int kind, params (int Object, int[] Groups)[] links) => $"""
        <DeviceInstance Id="P-0001-0_DI-{id - 100}" {(address == null ? "" : $"Address=\"{address}\"")} Name="{name}" ProductRefId="M-00FA_H-1-1_P-SW2" Hardware2ProgramRefId="M-00FA_H-1-1_HP-0001-10-ABCD" Puid="{id}">
          <ParameterInstanceRefs><ParameterInstanceRef RefId="{A}_P-1_R-1" Value="{kind}" /></ParameterInstanceRefs>
          <ComObjectInstanceRefs>{string.Concat(links.Select(l => $"""<ComObjectInstanceRef RefId="O-{l.Object}_R-{l.Object}" Links="{string.Join(' ', l.Groups.Select(g => $"GA-{g}"))}" />"""))}</ComObjectInstanceRefs>
        </DeviceInstance>
        """;

    private static string Zero => $"""
        <Project Id="P-0001"><Installations><Installation Name="" BCUKey="4294967295" DefaultLine="P-0001-0_L-1">
          <Topology>
            <Area Id="P-0001-0_A-1" Address="1" Name="House" Puid="1">
              <Line Id="P-0001-0_L-1" Address="1" Name="Line" Puid="2"><Segment Id="P-0001-0_S-1" Number="0" MediumTypeRefId="MT-0" Puid="3">
                {Device(Button, 1, "Push button", 1, (1, [1]), (2, [2]), (3, [4]), (4, [5]))}
                {Device(Dimmer, 2, "Dimmer", 2, (5, [1]), (6, [2]), (8, [3]))}
                {Device(Blind, 3, "Blind actuator", 3, (9, [4]), (10, [5]), (12, [6]))}
                {Device(Sensor, 4, "Sensor", 4, (13, [7]), (14, [8]), (15, [9]))}
                <DeviceInstance Id="P-0001-0_DI-5" Address="5" Name="Old switch" ProductRefId="M-00FA_H-2-1_P-OLD" Hardware2ProgramRefId="M-00FA_H-2-1_HP-0002-10-ABCD" Puid="{Old}" />
                {Device(New, null, "Spare", 1)}
                <DeviceInstance Id="P-0001-0_DI-7" Address="7" Name="Power supply" ProductRefId="M-00FA_H-2-1_P-OLD" Puid="{Bare}" />
              </Segment></Line>
            </Area>
            <UnassignedDevices />
          </Topology>
          <Locations>
            <Space Type="Building" Id="P-0001-0_BP-1" Name="House" Puid="201"><Space Type="Floor" Id="P-0001-0_BP-2" Name="Ground floor" Puid="202">
              <Space Type="Room" Id="P-0001-0_BP-3" Name="Kitchen" Puid="{Kitchen}"><DeviceInstanceRef RefId="P-0001-0_DI-1" />
                <Function Id="P-0001-0_F-1" Name="Worktop light" Type="FT-1" Puid="301">{string.Concat(new[] { 1, 2, 3 }.Select(g => $"""<GroupAddressRef Id="P-0001-0_GF-{g}" RefId="P-0001-0_GA-{g}" Name="" Puid="{310 + g}" />"""))}</Function></Space>
              <Space Type="Room" Id="P-0001-0_BP-4" Name="Living room" Puid="{Living}"><DeviceInstanceRef RefId="P-0001-0_DI-4" /></Space>
              <Space Type="DistributionBoard" Id="P-0001-0_BP-5" Name="Cabinet" Puid="{Cabinet}"><DeviceInstanceRef RefId="P-0001-0_DI-2" /><DeviceInstanceRef RefId="P-0001-0_DI-3" /></Space>
            </Space></Space>
          </Locations>
          <GroupAddresses><GroupRanges>{string.Concat(Groups.Select((g, i) => (g.Address, Xml: $"""<GroupAddress Id="P-0001-0_GA-{i + 1}" Address="{Number(g.Address)}" Name="{g.Name}" DatapointType="DPST-{g.Type}" Puid="{401 + i}" />""")).GroupBy(g => Number(g.Address) >> 8).Select((r, i) => $"""
            <GroupRange Id="P-0001-0_GR-{2 * i + 1}" RangeStart="{r.Key >> 3 << 11}" RangeEnd="{(r.Key >> 3 << 11) + 2047}" Name="Main {r.Key >> 3}" Puid="{501 + 2 * i}"><GroupRange Id="P-0001-0_GR-{2 * i + 2}" RangeStart="{r.Key << 8}" RangeEnd="{(r.Key << 8) + 255}" Name="Middle" Puid="{502 + 2 * i}">{string.Concat(r.Select(g => g.Xml))}</GroupRange></GroupRange>
            """))}</GroupRanges></GroupAddresses>
          <Trades />
        </Installation></Installations></Project>
        """;

    private static readonly (string Old, string New)[] More =
    [
        // Data types
        ("""<DatapointSubtype Id="DPST-1-8" """, """<DatapointSubtype Id="DPST-1-7" Number="7" Name="DPT_Step" Text="step" /><DatapointSubtype Id="DPST-1-19" Number="19" Name="DPT_Window_Door" Text="window/door" /><DatapointSubtype Id="DPST-1-8" """),
        ("</DatapointTypes>", """
            <DatapointType Id="DPT-3" Number="3" Name="3.xxx" Text="3-bit controlled" SizeInBit="4"><DatapointSubtypes><DatapointSubtype Id="DPST-3-7" Number="7" Name="DPT_Control_Dimming" Text="dimming control" /></DatapointSubtypes></DatapointType>
            <DatapointType Id="DPT-7" Number="7" Name="7.xxx" Text="2-byte unsigned value" SizeInBit="16"><DatapointSubtypes><DatapointSubtype Id="DPST-7-1" Number="1" Name="DPT_Value_2_Ucount" Text="pulses" /></DatapointSubtypes></DatapointType>
            <DatapointType Id="DPT-9" Number="9" Name="9.xxx" Text="2-byte float value" SizeInBit="16"><DatapointSubtypes><DatapointSubtype Id="DPST-9-1" Number="1" Name="DPT_Value_Temp" Text="temperature (°C)" /></DatapointSubtypes></DatapointType>
            </DatapointTypes>
            """),
        // The product of the old device
        ("</Hardware>\n</Hardware>", "</Hardware></Hardware>"),
    ];

    private const string OldHardware = """
        <Hardware Id="M-00FA_H-2-1" Name="Old switch" SerialNumber="2" VersionNumber="1" BusCurrent="5" HasIndividualAddress="true" HasApplicationProgram="true">
          <Products><Product Id="M-00FA_H-2-1_P-OLD" Text="Old switch" OrderNumber="OLD" IsRailMounted="true" DefaultLanguage="en-US" /></Products>
          <Hardware2Programs><Hardware2Program Id="M-00FA_H-2-1_HP-0002-10-ABCD" MediumTypes="MT-0"><ApplicationProgramRef RefId="M-00FA_A-0002-10-ABCD" /></Hardware2Program></Hardware2Programs>
        </Hardware>
        """;

    /// <param name="isOld">As ETS 4 has it: nothing has a number of its own then.</param>
    public static MemoryStream Zip(bool isOld = false)
    {
        var to = new MemoryStream();
        using (var from = new ZipArchive(Sample.Zip(body: Program, masks: """<MaskVersion Id="MV-0701" MaskVersion="1793" MgmtDescriptor01="0" Name="7.1" ManagementModel="BimM112" MediumTypeRefId="MT-0" />""")))
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
        {
            void Add(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(isOld ? Regex.Replace(text.Replace("project/23", "project/11", StringComparison.Ordinal), " (Puid|LastUsedPuid)=\"[0-9]+\"", "") : text);
            }
            foreach (var e in from.Entries)
            {
                using var r = new StreamReader(e.Open());
                var text = r.ReadToEnd();
                Add(e.FullName, e.Name switch
                {
                    "0.xml" => Sample.File(Zero),
                    "project.xml" => text.Replace("LastUsedPuid=\"26\"", "LastUsedPuid=\"600\"", StringComparison.Ordinal).Replace("Name=\"Sample\"", "Name=\"House\"", StringComparison.Ordinal),
                    "knx_master.xml" => More.Aggregate(text, (t, m) => t.Replace(m.Old, m.New, StringComparison.Ordinal)),
                    "Hardware.xml" => text.Insert(text.LastIndexOf("</Hardware>", StringComparison.Ordinal), OldHardware).Insert(text.IndexOf("</Products>", StringComparison.Ordinal), $"""<Product Id="{Black}" Text="Switch 2-fold, black" OrderNumber="SW3" IsRailMounted="true" DefaultLanguage="en-US" />"""),
                    _ => text,
                });
            }
            Add("M-00FA/M-00FA_A-0002-10-ABCD.xml", Sample.File(OldProgram));
        }
        to.Position = 0;
        return to;
    }

    public static Model Open(bool isOld = false) => new(KnxProject.Open(Zip(isOld))) { Language = new("en-US") };

    public static Device Find(Model m, int id) => m.Project.DefaultInstallation.AllDevices.Cast<Device>().Single(d => d.Puid == id);
}
