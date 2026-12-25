using System.IO.Compression;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>
/// The sample with two DALI gateways, 1.1.20 and 1.1.21. There is no such device: it is made up for the app in tests/GatewayApp, which
/// sets it up.
/// </summary>
internal static class GatewaySample
{
    public const string ProgramId = "M-00FA_A-0020-10-DA11";

    private static string Fade(int group) =>
        $"""<Parameter Id="~_P-1{group}" Name="fade{group}" ParameterType="~_PT-Fade" Text="Fade time of group {group}" SuffixText="s" Value="2"><Memory CodeSegment="~_RS-04-00000" Offset="{30 + group}" BitOffset="0" /></Parameter>""";
    private static string Switch(int number, string text) =>
        $"""<ComObject Id="~_O-{number}" Name="switch {number}" Text="{text}" Number="{number}" FunctionText="Switch" ObjectSize="1 Bit" ReadFlag="Disabled" WriteFlag="Enabled" CommunicationFlag="Enabled" TransmitFlag="Disabled" UpdateFlag="Disabled" ReadOnInitFlag="Disabled" DatapointType="DPST-1-1" />""";
    private static string Each(IEnumerable<int> all, Func<int, string> make) => string.Join("\n", all.Select(make));
    private static readonly int[] Groups = [1, 2, 3, 4];

    /// <summary>The operation is a choice whose bytes for the device are named apart. The lamps are not here: the app asks the gateway for them.</summary>
    public static string Program => $$"""
        <ManufacturerData><Manufacturer RefId="M-00FA"><ApplicationPrograms>
          <ApplicationProgram Id="~" ApplicationNumber="32" ApplicationVersion="16" ProgramType="ApplicationProgram" MaskVersion="MV-07B0" Name="DALI gateway 64" LoadProcedureStyle="MergedProcedure" PeiType="0" DefaultLanguage="en-US">
            <Static>
              <Code><RelativeSegment Id="~_RS-04-00000" Name="Parameters" Offset="0" Size="40" LoadStateMachine="4" /></Code>
              <ParameterTypes>
                <ParameterType Id="~_PT-Name" Name="Name"><TypeText SizeInBit="160" /></ParameterType>
                <ParameterType Id="~_PT-Operation" Name="Operation"><TypeRestriction Base="BinaryValue" SizeInBit="8"><Enumeration Text="All lamps together" Value="0" Id="~_PT-Operation_EN-0" BinaryValue="AA==" /><Enumeration Text="In groups" Value="1" Id="~_PT-Operation_EN-1" BinaryValue="EA==" /></TypeRestriction></ParameterType>
                <ParameterType Id="~_PT-Light" Name="Light"><TypeColor Space="RGB" /></ParameterType>
                <ParameterType Id="~_PT-YesNo" Name="YesNo"><TypeRestriction Base="Value" SizeInBit="8"><Enumeration Text="No" Value="0" Id="~_PT-YesNo_EN-0" /><Enumeration Text="Yes" Value="1" Id="~_PT-YesNo_EN-1" /></TypeRestriction></ParameterType>
                <ParameterType Id="~_PT-Lamps" Name="Lamps"><TypeNumber SizeInBit="8" Type="unsignedInt" minInclusive="0" maxInclusive="64" /></ParameterType>
                <ParameterType Id="~_PT-Fade" Name="Fade"><TypeNumber SizeInBit="8" Type="unsignedInt" minInclusive="0" maxInclusive="90" /></ParameterType>
              </ParameterTypes>
              <Parameters>
                <Parameter Id="~_P-1" Name="name" ParameterType="~_PT-Name" Text="Name" Value="Gateway"><Memory CodeSegment="~_RS-04-00000" Offset="0" BitOffset="0" /></Parameter>
                <Parameter Id="~_P-2" Name="operation" ParameterType="~_PT-Operation" Text="Operation" Value="0"><Memory CodeSegment="~_RS-04-00000" Offset="20" BitOffset="0" /></Parameter>
                <Parameter Id="~_P-3" Name="light" ParameterType="~_PT-Light" Text="Colour of the status light" Value="#00CC66"><Memory CodeSegment="~_RS-04-00000" Offset="21" BitOffset="0" /></Parameter>
                <Parameter Id="~_P-4" Name="emergency" ParameterType="~_PT-YesNo" Text="Emergency lamps" Value="0"><Memory CodeSegment="~_RS-04-00000" Offset="24" BitOffset="0" /></Parameter>
                <Parameter Id="~_P-5" Name="lamps" ParameterType="~_PT-Lamps" Text="Number of lamps" Value="0"><Memory CodeSegment="~_RS-04-00000" Offset="25" BitOffset="0" /></Parameter>
                {{Each(Groups, Fade)}}
              </Parameters>
              <ParameterRefs>
                {{Each([1, 2, 3, 4, 5, 11, 12, 13, 14], p => $"""<ParameterRef Id="~_P-{p}_R-{p}" RefId="~_P-{p}" />""")}}
              </ParameterRefs>
              <ComObjectTable>
                {{Switch(1, "All lamps")}}
                {{Each(Groups, g => Switch(10 + g, $"Group {g}"))}}
              </ComObjectTable>
              <ComObjectRefs>
                {{Each([1, 11, 12, 13, 14], o => $"""<ComObjectRef Id="~_O-{o}_R-{o}" RefId="~_O-{o}" />""")}}
              </ComObjectRefs>
              <LoadProcedures>
                <LoadProcedure MergeId="2"><LdCtrlCompareProp ObjIdx="0" PropId="78" InlineData="0000000020DA" /><LdCtrlRelSegment LsmIdx="4" Size="40" Mode="1" Fill="255" AppliesTo="full" /><LdCtrlRelSegment LsmIdx="4" Size="40" Mode="0" Fill="0" AppliesTo="par" /></LoadProcedure>
                <LoadProcedure MergeId="4"><LdCtrlWriteRelMem ObjIdx="4" Offset="0" Size="40" Verify="true" AppliesTo="full,par" /></LoadProcedure>
              </LoadProcedures>
            </Static>
            <Dynamic>
              <ChannelIndependentBlock><ParameterBlock Id="~_PB-1" Name="general" Text="General">{{Each([1, 2, 3, 4, 5], p => $"""<ParameterRefRef RefId="~_P-{p}_R-{p}" />""")}}</ParameterBlock><ComObjectRefRef RefId="~_O-1_R-1" /></ChannelIndependentBlock>
              <choose ParamRefId="~_P-2_R-2"><when test="1">
                {{Each(Groups, g => $"""<Channel Id="~_CH-{g}" Name="G{g}" Number="{g}" Text="Group {g}"><ParameterBlock Id="~_PB-1{g}" Name="g{g}" Text="Group {g}"><ParameterRefRef RefId="~_P-1{g}_R-1{g}" /></ParameterBlock><ComObjectRefRef RefId="~_O-1{g}_R-1{g}" /></Channel>""")}}
              </when></choose>
            </Dynamic>
          </ApplicationProgram>
        </ApplicationPrograms></Manufacturer></ManufacturerData>
        """.Replace("~", ProgramId, StringComparison.Ordinal);

    private const string Hardware = """
        <Hardware Id="M-00FA_H-20-1" Name="DALI gateway" SerialNumber="20" VersionNumber="1" BusCurrent="5" HasIndividualAddress="true" HasApplicationProgram="true">
          <Products><Product Id="M-00FA_H-20-1_P-DG64" Text="DALI gateway 64" OrderNumber="DG64" IsRailMounted="true" DefaultLanguage="en-US" /></Products>
          <Hardware2Programs><Hardware2Program Id="M-00FA_H-20-1_HP-0020-10-DA11" MediumTypes="MT-0"><ApplicationProgramRef RefId="M-00FA_A-0020-10-DA11" /></Hardware2Program></Hardware2Programs>
        </Hardware></Hardware>
        """;

    private const string Catalog = """
        <CatalogItem Id="M-00FA_H-20-1_HP-0020-10-DA11_CI-DG64-1" Name="DALI gateway 64" Number="2" ProductRefId="M-00FA_H-20-1_P-DG64" Hardware2ProgramRefId="M-00FA_H-20-1_HP-0020-10-DA11" /></CatalogSection>
        """;

    private const string Devices = """
        <DeviceInstance Id="P-0001-0_DI-20" Address="20" Name="Gateway in the office" ProductRefId="M-00FA_H-20-1_P-DG64" Hardware2ProgramRefId="M-00FA_H-20-1_HP-0020-10-DA11" Puid="40" />
        <DeviceInstance Id="P-0001-0_DI-21" Address="21" Name="Gateway in the hall" ProductRefId="M-00FA_H-20-1_P-DG64" Hardware2ProgramRefId="M-00FA_H-20-1_HP-0020-10-DA11" Puid="41" /></Segment>
        """;

    public static MemoryStream Zip()
    {
        var to = new MemoryStream();
        using (var from = new ZipArchive(Sample.Zip()))
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
        {
            void Write(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
            foreach (var e in from.Entries)
            {
                using var r = new StreamReader(e.Open());
                var text = r.ReadToEnd();
                Write(e.FullName, e.Name switch
                {
                    "Hardware.xml" => Last(text, "</Hardware>", Hardware),
                    "Catalog.xml" => Last(text, "</CatalogSection>", Catalog),
                    "0.xml" => Last(text, "</Segment>", Devices),
                    "project.xml" => text.Replace("LastUsedPuid=\"26\"", "LastUsedPuid=\"41\"", StringComparison.Ordinal),
                    _ => text,
                });
            }
            Write($"M-00FA/{ProgramId}.xml", Sample.File(Program));
        }
        to.Position = 0;
        return to;
    }

    private static string Last(string text, string end, string with) =>
        text.LastIndexOf(end, StringComparison.Ordinal) is var at and >= 0 ? text[..at] + with + text[(at + end.Length)..] : throw new InvalidOperationException($"There is no {end}.");

    public static Model Open() => new(KnxProject.Open(Zip())) { Language = new("en-US") };

    /// <summary>One of the gateways, by the last part of its address.</summary>
    public static Device Gateway(Model m, int number) => m.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.Address == number);
}
