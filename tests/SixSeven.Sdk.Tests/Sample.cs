using System.IO.Compression;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using Line = Knx.Ets.Sdk.Project.Line;

namespace SixSeven.Sdk.Tests;

/// <summary>A small project, made up for the tests, in the form that ETS 6 writes.</summary>
internal static class Sample
{
    public const string Ns = "http://knx.org/xml/project/23";
    internal static string File(string body) => $"""<?xml version="1.0" encoding="utf-8"?><KNX xmlns="{Ns}" CreatedBy="Tests">{body}</KNX>""";

    public const string Master = """
        <MasterData Version="1" Signature="">
          <DatapointTypes>
            <DatapointType Id="DPT-1" Number="1" Name="1.xxx" Text="1-bit" SizeInBit="1">
              <DatapointSubtypes>
                <DatapointSubtype Id="DPST-1-1" Number="1" Name="DPT_Switch" Text="switch" Default="true"><Format><Bit Id="DPST-1-1_F-1" Cleared="Off" Set="On" /></Format></DatapointSubtype>
                <DatapointSubtype Id="DPST-1-8" Number="8" Name="DPT_UpDown" Text="up/down" />
              </DatapointSubtypes>
            </DatapointType>
            <DatapointType Id="DPT-5" Number="5" Name="5.xxx" Text="8-bit unsigned value" SizeInBit="8">
              <DatapointSubtypes><DatapointSubtype Id="DPST-5-1" Number="1" Name="DPT_Scaling" Text="percentage (0..100%)"><Format><UnsignedInteger Id="DPST-5-1_F-1" Width="8" MinInclusive="0" MaxInclusive="100" Unit="%" Coefficient="0.3921566" /></Format></DatapointSubtype></DatapointSubtypes>
            </DatapointType>
          </DatapointTypes>
          <MediumTypes><MediumType Id="MT-0" Number="0" Name="TP" Text="Twisted Pair" DomainAddressLength="0" /><MediumType Id="MT-5" Number="5" Name="IP" Text="IP" DomainAddressLength="0" /></MediumTypes>
          <MaskVersions><MaskVersion Id="MV-07B0" MaskVersion="1968" MgmtDescriptor01="0" Name="7.B0" ManagementModel="SystemB" MediumTypeRefId="MT-0">
            <HawkConfigurationData><Features><Feature Name="VerifyMode" Value="1" /><Feature Name="AuthorizeLevels" Value="4" /></Features><Resources>
              <Resource Name="ProgrammingMode" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="0" PropertyID="54" StartAddress="0" /><ResourceType Length="1" Flavour="ProgrammingMode_Prop" /></Resource>
              <Resource Name="DeviceManufacturerId" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="0" PropertyID="12" StartAddress="0" /><ResourceType Length="2" /></Resource>
              <Resource Name="DeviceSerialNumber" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="0" PropertyID="11" StartAddress="0" /><ResourceType Length="6" /></Resource>
              <Resource Name="ApplicationId" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="3" PropertyID="13" StartAddress="0" /><ResourceType Length="5" /></Resource>
              <Resource Name="GroupAddressTable" Access="remote local2"><Location AddressSpace="RelativeMemory" InterfaceObjectRef="1" PropertyID="7" StartAddress="0" /><ResourceType Length="2" Flavour="AddressTable_SystemB" /></Resource>
              <Resource Name="GroupAssociationTable" Access="remote local2"><Location AddressSpace="RelativeMemory" InterfaceObjectRef="2" PropertyID="7" StartAddress="0" /><ResourceType Length="2" Flavour="AssociationTable_SystemB" /></Resource>
            </Resources><Procedures>
              <Procedure ProcedureType="Load" ProcedureSubType="ap1"><LdCtrlConnect />
                <LdCtrlUnload LsmIdx="4" /><LdCtrlUnload LsmIdx="3" /><LdCtrlUnload LsmIdx="2" /><LdCtrlUnload LsmIdx="1" />
                <LdCtrlLoad LsmIdx="4" /><LdCtrlMerge MergeId="2" />
                <LdCtrlLoad LsmIdx="3" /><LdCtrlRelSegment LsmIdx="3" Size="2" Mode="0" Fill="0" /><LdCtrlLoad LsmIdx="2" /><LdCtrlRelSegment LsmIdx="2" Size="2" Mode="0" Fill="0" /><LdCtrlLoad LsmIdx="1" /><LdCtrlRelSegment LsmIdx="1" Size="2" Mode="0" Fill="0" />
                <LdCtrlMerge MergeId="4" />
                <LdCtrlWriteRelMem ObjIdx="3" Offset="0" Size="1000" Verify="true" /><LdCtrlWriteRelMem ObjIdx="2" Offset="0" Size="1000" Verify="true" /><LdCtrlWriteRelMem ObjIdx="1" Offset="0" Size="1000" Verify="true" />
                <LdCtrlWriteProp ObjIdx="4" PropId="13" Verify="true" InlineData="0000000000" />
                <LdCtrlLoadCompleted LsmIdx="4" /><LdCtrlLoadCompleted LsmIdx="3" /><LdCtrlLoadCompleted LsmIdx="2" /><LdCtrlLoadCompleted LsmIdx="1" />
                <LdCtrlRestart /></Procedure>
              <Procedure ProcedureType="Load" ProcedureSubType="par"><LdCtrlConnect /><LdCtrlLoadImageProp ObjIdx="4" PropId="7" /><LdCtrlUnload LsmIdx="4" />
                <LdCtrlLoad LsmIdx="4" /><LdCtrlMerge MergeId="2" /><LdCtrlCompareProp ObjIdx="4" PropId="7" /><LdCtrlMerge MergeId="4" /><LdCtrlWriteProp ObjIdx="4" PropId="13" Verify="true" InlineData="0000000000" /><LdCtrlLoadCompleted LsmIdx="4" /><LdCtrlRestart /></Procedure>
              <Procedure ProcedureType="Load" ProcedureSubType="par,grp"><LdCtrlConnect /><LdCtrlLoadImageProp ObjIdx="4" PropId="7" /><LdCtrlUnload LsmIdx="4" />
                <LdCtrlLoad LsmIdx="4" /><LdCtrlMerge MergeId="2" /><LdCtrlCompareProp ObjIdx="4" PropId="7" />
                <LdCtrlLoad LsmIdx="3" /><LdCtrlRelSegment LsmIdx="3" Size="2" Mode="0" Fill="0" /><LdCtrlLoad LsmIdx="2" /><LdCtrlRelSegment LsmIdx="2" Size="2" Mode="0" Fill="0" /><LdCtrlLoad LsmIdx="1" /><LdCtrlRelSegment LsmIdx="1" Size="2" Mode="0" Fill="0" />
                <LdCtrlMerge MergeId="4" /><LdCtrlWriteRelMem ObjIdx="3" Offset="0" Size="1000" Verify="true" /><LdCtrlWriteRelMem ObjIdx="2" Offset="0" Size="1000" Verify="true" /><LdCtrlWriteRelMem ObjIdx="1" Offset="0" Size="1000" Verify="true" />
                <LdCtrlLoadCompleted LsmIdx="4" /><LdCtrlLoadCompleted LsmIdx="3" /><LdCtrlLoadCompleted LsmIdx="2" /><LdCtrlLoadCompleted LsmIdx="1" /><LdCtrlRestart /></Procedure>
              <Procedure ProcedureType="Load" ProcedureSubType="grp"><LdCtrlConnect />
                <LdCtrlLoad LsmIdx="3" /><LdCtrlRelSegment LsmIdx="3" Size="2" Mode="0" Fill="0" /><LdCtrlLoad LsmIdx="2" /><LdCtrlRelSegment LsmIdx="2" Size="2" Mode="0" Fill="0" /><LdCtrlLoad LsmIdx="1" /><LdCtrlRelSegment LsmIdx="1" Size="2" Mode="0" Fill="0" />
                <LdCtrlWriteRelMem ObjIdx="3" Offset="0" Size="1000" Verify="true" /><LdCtrlWriteRelMem ObjIdx="2" Offset="0" Size="1000" Verify="true" /><LdCtrlWriteRelMem ObjIdx="1" Offset="0" Size="1000" Verify="true" />
                <LdCtrlLoadCompleted LsmIdx="3" /><LdCtrlLoadCompleted LsmIdx="2" /><LdCtrlLoadCompleted LsmIdx="1" /><LdCtrlRestart /></Procedure>
              <Procedure ProcedureType="Unload" ProcedureSubType="all"><LdCtrlConnect /><LdCtrlUnload LsmIdx="4" /><LdCtrlUnload LsmIdx="3" /><LdCtrlUnload LsmIdx="2" /><LdCtrlUnload LsmIdx="1" /><LdCtrlDisconnect /></Procedure>
            </Procedures></HawkConfigurationData></MaskVersion></MaskVersions>
          <InterfaceObjectProperties><InterfaceObjectProperty Id="PID-G-27" Number="27" Name="PID_MCB_TABLE" PDT="PDT-24" Array="true" /></InterfaceObjectProperties>
          <PropertyDataTypes><PropertyDataType Id="PDT-24" Number="24" Name="PDT_GENERIC_08" Size="8" /></PropertyDataTypes>
          <SpaceUsages><SpaceUsage Id="SU-1" Number="1" Text="Kitchen" /></SpaceUsages>
          <FunctionTypes><FunctionType Id="FT-1" Number="1" Text="switchable light" /></FunctionTypes>
          <Manufacturers><Manufacturer Id="M-00FA" KnxManufacturerId="250" Name="Test maker" /></Manufacturers>
        </MasterData>
        """;

    public const string Hardware = """
        <ManufacturerData><Manufacturer RefId="M-00FA"><Hardware>
          <Hardware Id="M-00FA_H-1-1" Name="Switch" SerialNumber="1" VersionNumber="1" BusCurrent="5" HasIndividualAddress="true" HasApplicationProgram="true">
            <Products><Product Id="M-00FA_H-1-1_P-SW2" Text="Switch 2-fold" OrderNumber="SW2" IsRailMounted="true" DefaultLanguage="en-US" /></Products>
            <Hardware2Programs><Hardware2Program Id="M-00FA_H-1-1_HP-0001-10-ABCD" MediumTypes="MT-0"><ApplicationProgramRef RefId="M-00FA_A-0001-10-ABCD" /></Hardware2Program></Hardware2Programs>
          </Hardware>
        </Hardware></Manufacturer></ManufacturerData>
        """;

    public const string Catalog = """
        <ManufacturerData><Manufacturer RefId="M-00FA"><Catalog><CatalogSection Id="M-00FA_CS-1" Name="Switches" Number="1">
          <CatalogItem Id="M-00FA_H-1-1_HP-0001-10-ABCD_CI-SW2-1" Name="Switch 2-fold" Number="1" ProductRefId="M-00FA_H-1-1_P-SW2" Hardware2ProgramRefId="M-00FA_H-1-1_HP-0001-10-ABCD" />
        </CatalogSection></Catalog></Manufacturer></ManufacturerData>
        """;

    /// <summary>The second channel and its object are there only when the parameter P-1 says 2 channels.</summary>
    public const string Program = """
        <ManufacturerData><Manufacturer RefId="M-00FA"><ApplicationPrograms>
          <ApplicationProgram Id="M-00FA_A-0001-10-ABCD" ApplicationNumber="1" ApplicationVersion="16" ProgramType="ApplicationProgram" MaskVersion="MV-07B0" Name="Switch 2-fold" LoadProcedureStyle="MergedProcedure" PeiType="0" DefaultLanguage="en-US">
            <Static>
              <Code><RelativeSegment Id="M-00FA_A-0001-10-ABCD_RS-04-00000" Name="Parameters" Offset="0" Size="8" LoadStateMachine="4" /></Code>
              <ParameterTypes>
                <ParameterType Id="M-00FA_A-0001-10-ABCD_PT-Channels" Name="Channels"><TypeRestriction Base="Value" SizeInBit="8"><Enumeration Text="one" Value="1" Id="M-00FA_A-0001-10-ABCD_PT-Channels_EN-1" /><Enumeration Text="two" Value="2" Id="M-00FA_A-0001-10-ABCD_PT-Channels_EN-2" /></TypeRestriction></ParameterType>
                <ParameterType Id="M-00FA_A-0001-10-ABCD_PT-Delay" Name="Delay"><TypeNumber SizeInBit="8" Type="unsignedInt" minInclusive="0" maxInclusive="60" /></ParameterType>
              </ParameterTypes>
              <Parameters>
                <Parameter Id="M-00FA_A-0001-10-ABCD_P-1" Name="channels" ParameterType="M-00FA_A-0001-10-ABCD_PT-Channels" Text="Channels" Value="1"><Memory CodeSegment="M-00FA_A-0001-10-ABCD_RS-04-00000" Offset="0" BitOffset="0" /></Parameter>
                <Parameter Id="M-00FA_A-0001-10-ABCD_P-2" Name="delay" ParameterType="M-00FA_A-0001-10-ABCD_PT-Delay" Text="Delay" SuffixText="s" Value="5"><Memory CodeSegment="M-00FA_A-0001-10-ABCD_RS-04-00000" Offset="1" BitOffset="0" /></Parameter>
              </Parameters>
              <ParameterRefs>
                <ParameterRef Id="M-00FA_A-0001-10-ABCD_P-1_R-1" RefId="M-00FA_A-0001-10-ABCD_P-1" />
                <ParameterRef Id="M-00FA_A-0001-10-ABCD_P-2_R-2" RefId="M-00FA_A-0001-10-ABCD_P-2" />
              </ParameterRefs>
              <ComObjectTable>
                <ComObject Id="M-00FA_A-0001-10-ABCD_O-1" Name="switch A" Text="Channel A" Number="1" FunctionText="Switch" ObjectSize="1 Bit" ReadFlag="Disabled" WriteFlag="Enabled" CommunicationFlag="Enabled" TransmitFlag="Disabled" UpdateFlag="Disabled" ReadOnInitFlag="Disabled" DatapointType="DPST-1-1" />
                <ComObject Id="M-00FA_A-0001-10-ABCD_O-2" Name="switch B" Text="Channel B" Number="2" FunctionText="Switch" ObjectSize="1 Bit" ReadFlag="Disabled" WriteFlag="Enabled" CommunicationFlag="Enabled" TransmitFlag="Disabled" UpdateFlag="Disabled" ReadOnInitFlag="Disabled" DatapointType="DPST-1-1" />
              </ComObjectTable>
              <ComObjectRefs>
                <ComObjectRef Id="M-00FA_A-0001-10-ABCD_O-1_R-1" RefId="M-00FA_A-0001-10-ABCD_O-1" />
                <ComObjectRef Id="M-00FA_A-0001-10-ABCD_O-2_R-2" RefId="M-00FA_A-0001-10-ABCD_O-2" FunctionText="Switch too" />
              </ComObjectRefs>
              <LoadProcedures>
                <LoadProcedure MergeId="2"><LdCtrlRelSegment LsmIdx="4" Size="8" Mode="1" Fill="255" AppliesTo="full" /><LdCtrlRelSegment LsmIdx="4" Size="8" Mode="0" Fill="0" AppliesTo="par" /></LoadProcedure>
                <LoadProcedure MergeId="4"><LdCtrlWriteRelMem ObjIdx="4" Offset="0" Size="8" Verify="true" AppliesTo="full,par" /></LoadProcedure>
              </LoadProcedures>
            </Static>
            <Dynamic>
              <ChannelIndependentBlock><ParameterBlock Id="M-00FA_A-0001-10-ABCD_PB-1" Name="general" Text="General"><ParameterRefRef RefId="M-00FA_A-0001-10-ABCD_P-1_R-1" /></ParameterBlock></ChannelIndependentBlock>
              <Channel Id="M-00FA_A-0001-10-ABCD_CH-1" Name="A" Number="1" Text="Channel A"><ComObjectRefRef RefId="M-00FA_A-0001-10-ABCD_O-1_R-1" /></Channel>
              <choose ParamRefId="M-00FA_A-0001-10-ABCD_P-1_R-1"><when test="2"><Channel Id="M-00FA_A-0001-10-ABCD_CH-2" Name="B" Number="2" Text="Channel B"><ParameterBlock Id="M-00FA_A-0001-10-ABCD_PB-2" Name="b" Text="B"><ParameterRefRef RefId="M-00FA_A-0001-10-ABCD_P-2_R-2" /></ParameterBlock><ComObjectRefRef RefId="M-00FA_A-0001-10-ABCD_O-2_R-2" /></Channel></when></choose>
            </Dynamic>
          </ApplicationProgram>
        </ApplicationPrograms></Manufacturer></ManufacturerData>
        """;

    public const string Zero = """
        <Project Id="P-0001"><Installations><Installation Name="" BCUKey="4294967295" DefaultLine="P-0001-0_L-1">
          <Topology>
            <Area Id="P-0001-0_A-1" Address="1" Name="Ground floor" Puid="1">
              <Line Id="P-0001-0_L-1" Address="1" Name="Living" Puid="2"><Segment Id="P-0001-0_S-1" Number="0" MediumTypeRefId="MT-0" Puid="3">
                <DeviceInstance Id="P-0001-0_DI-1" Address="1" Name="" ProductRefId="M-00FA_H-1-1_P-SW2" Hardware2ProgramRefId="M-00FA_H-1-1_HP-0001-10-ABCD" Puid="4">
                  <ComObjectInstanceRefs><ComObjectInstanceRef RefId="O-1_R-1" Links="GA-1 GA-3" /></ComObjectInstanceRefs>
                </DeviceInstance>
                <DeviceInstance Id="P-0001-0_DI-2" Address="2" Name="Two channels" ProductRefId="M-00FA_H-1-1_P-SW2" Hardware2ProgramRefId="M-00FA_H-1-1_HP-0001-10-ABCD" Puid="5">
                  <ParameterInstanceRefs><ParameterInstanceRef RefId="M-00FA_A-0001-10-ABCD_P-1_R-1" Value="2" /></ParameterInstanceRefs>
                  <ComObjectInstanceRefs><ComObjectInstanceRef RefId="O-2_R-2" Links="GA-2" /></ComObjectInstanceRefs>
                </DeviceInstance>
              </Segment></Line>
            </Area>
            <UnassignedDevices />
          </Topology>
          <Locations>
            <Space Type="Building" Id="P-0001-0_BP-1" Name="House" Puid="10">
              <Space Type="Room" Id="P-0001-0_BP-2" Name="Kitchen" Usage="SU-1" Puid="11"><DeviceInstanceRef RefId="P-0001-0_DI-1" /></Space>
            </Space>
          </Locations>
          <GroupAddresses><GroupRanges>
            <GroupRange Id="P-0001-0_GR-1" RangeStart="1" RangeEnd="2047" Name="Light" Puid="20">
              <GroupRange Id="P-0001-0_GR-2" RangeStart="1" RangeEnd="255" Name="Switching" Puid="21">
                <GroupAddress Id="P-0001-0_GA-1" Address="1" Name="Kitchen" DatapointType="DPST-1-1" Puid="22" />
                <GroupAddress Id="P-0001-0_GA-2" Address="2" Name="Hall" Puid="23" />
              </GroupRange>
            </GroupRange>
            <GroupRange Id="P-0001-0_GR-3" RangeStart="4096" RangeEnd="6143" Name="Central" Puid="24">
              <GroupRange Id="P-0001-0_GR-4" RangeStart="4352" RangeEnd="4607" Name="All" Puid="25"><GroupAddress Id="P-0001-0_GA-3" Address="4353" Name="Everything off" Central="true" Puid="26" /></GroupRange>
            </GroupRange>
          </GroupRanges></GroupAddresses>
          <Trades />
        </Installation></Installations></Project>
        """;

    public const string Information = """
        <Project Id="P-0001"><ProjectInformation Name="Sample" GroupAddressStyle="ThreeLevel" ProjectStart="2026-01-02T03:04:05Z" LastModified="2026-01-02T03:04:05Z" ProjectNumber="17" LastUsedPuid="26" Guid="5b3a0d0e-9b52-4b38-8f0e-0d8f3a1c2b11" /></Project>
        """;

    /// <summary>The certificate of a device as it is printed on it: the serial number and the key that it was made with, in 36 letters and digits. The four bits that check them are not set.</summary>
    public static string Certificate(byte[] serial, byte[] key)
    {
        const string Digits = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(serial.Concat(key).Select(b => b.ToString("b8"))) + "0000";
        return string.Concat(bits.Chunk(5).Select(c => Digits[Convert.ToInt32(new string(c), 2)]));
    }

    /// <param name="program">The application program of its devices: a number, a version and a part of a hash.</param>
    /// <param name="maker">The manufacturer of its devices.</param>
    /// <param name="body">What the file of the program has, if not the usual program.</param>
    /// <param name="masks">More mask versions for the master data.</param>
    public static MemoryStream Zip(string program = "0001-10-ABCD", string maker = "M-00FA", string? body = null, string masks = "")
    {
        string Named(string text) => text.Replace("M-00FA_A-0001-10-ABCD", "M-00FA_A-" + program, StringComparison.Ordinal).Replace("M-00FA", maker, StringComparison.Ordinal);
        var to = new MemoryStream();
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            foreach (var (name, text) in new[] { ("knx_master.xml", Master.Replace("</MaskVersions>", masks + "</MaskVersions>", StringComparison.Ordinal)), ("M-00FA/Hardware.xml", Hardware), ("M-00FA/Catalog.xml", Catalog), ("M-00FA/M-00FA_A-0001-10-ABCD.xml", body ?? Program), ("P-0001/0.xml", Zero), ("P-0001/project.xml", Information), ("P-0001.signature", "") })
            {
                using var w = new StreamWriter(zip.CreateEntry(Named(name)).Open());
                w.Write(name.EndsWith(".xml", StringComparison.Ordinal) ? File(Named(text)) : "signed");
            }
        to.Position = 0;
        return to;
    }

    public static Model Open(string program = "0001-10-ABCD", string maker = "M-00FA") => new(KnxProject.Open(Zip(program, maker))) { Language = new("en-US") };

    /// <summary>The same with the lists of the group objects, which every device of a real project has.</summary>
    public static Model Noted()
    {
        var model = Open();
        model.File.History.Quietly(() => { foreach (var d in model.File.Data.Descendants(model.File.Ns + "DeviceInstance")) model.File.Configuration(d)!.Open(); });
        return model;
    }

    /// <summary>The products of the sample as a file of the manufacturer has them, or others of the same manufacturer.</summary>
    internal static KnxArchive Products(string hardware = "1", string program = "0001-10-ABCD")
    {
        var to = new MemoryStream();
        using (var from = new ZipArchive(Zip(program)))
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            foreach (var e in from.Entries)
            {
                using var r = new StreamReader(e.Open());
                using var w = new StreamWriter(zip.CreateEntry(e.FullName).Open());
                w.Write(r.ReadToEnd().Replace("_H-1-1", $"_H-{hardware}-1", StringComparison.Ordinal).Replace("Switch 2-fold", $"Switch {hardware}", StringComparison.Ordinal));
            }
        to.Position = 0;
        return KnxArchive.Open(to);
    }

    /// <summary>Brings such a product into a project and makes a device of it.</summary>
    internal static Device Add(Model m, KnxArchive products, Line line)
    {
        var id = new ProductDatabase(products).Entries().Single().Id;
        return m.File.History.Do("Add device", () =>
        {
            m.File.Import(products, id);
            return m.Project.DefaultInstallation.AllDevices.Add(line, (Knx.Ets.Sdk.Product.CatalogItem)m.Wrap(m.File.FindProduct(id)!)!, 1, AddressAllocations.FirstFree).Single();
        });
    }

    /// <summary>The project of the tests as an older version of ETS would have it.</summary>
    public static Model Old(int schema, string? body = null)
    {
        var to = new MemoryStream();
        using (var from = new ZipArchive(Zip(body: body)))
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            foreach (var e in from.Entries)
            {
                using var r = new StreamReader(e.Open());
                using var w = new StreamWriter(zip.CreateEntry(e.FullName).Open());
                var text = r.ReadToEnd().Replace("project/23", $"project/{schema}", StringComparison.Ordinal);
                w.Write(schema > 11 ? text : System.Text.RegularExpressions.Regex.Replace(text, " (Puid|LastUsedPuid)=\"[0-9]+\"", ""));
            }
        to.Position = 0;
        return new Model(KnxProject.Open(to));
    }
}
