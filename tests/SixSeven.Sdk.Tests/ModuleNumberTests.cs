using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>A made-up gateway whose groups and devices are instances of one module. Each instance is told by its arguments which one it is, as gateways for DALI do it.</summary>
public sealed class ModuleNumberTests
{
    /// <summary>~ stands for the identifier of the program.</summary>
    private const string Body = """
        <ManufacturerData><Manufacturer RefId="M-00FA"><ApplicationPrograms>
          <ApplicationProgram Id="~" ApplicationNumber="1" ApplicationVersion="16" MaskVersion="MV-07B0" Name="Gateway" DefaultLanguage="en-US">
            <Static>
              <Code><RelativeSegment Id="~_RS-04-00000" Name="Parameters" Offset="0" Size="8" LoadStateMachine="4" /></Code>
              <ParameterTypes>
                <ParameterType Id="~_PT-Count" Name="Count"><TypeNumber SizeInBit="8" Type="unsignedInt" minInclusive="0" maxInclusive="4" /></ParameterType>
                <ParameterType Id="~_PT-Nr" Name="Nr"><TypeNumber SizeInBit="8" Type="unsignedInt" minInclusive="1" maxInclusive="4" /></ParameterType>
                <ParameterType Id="~_PT-Place" Name="Place"><TypeNumber SizeInBit="7" Type="unsignedInt" minInclusive="0" maxInclusive="64" /></ParameterType>
                <ParameterType Id="~_PT-Kind" Name="Kind"><TypeRestriction Base="Value" SizeInBit="1"><Enumeration Text="Group" Value="0" Id="~_PT-Kind_EN-0" /><Enumeration Text="Device" Value="1" Id="~_PT-Kind_EN-1" /></TypeRestriction></ParameterType>
                <ParameterType Id="~_PT-Text" Name="Text"><TypeText SizeInBit="80" /></ParameterType>
              </ParameterTypes>
              <Parameters>
                <Parameter Id="~_P-1" Name="groups" ParameterType="~_PT-Count" Text="Groups" Value="0" />
                <Parameter Id="~_P-2" Name="devices" ParameterType="~_PT-Count" Text="Devices" Value="0" />
                <Parameter Id="~_P-3" Name="group 1" ParameterType="~_PT-Text" Text="Group 1" Value="Kitchen" />
                <Parameter Id="~_P-4" Name="group 2" ParameterType="~_PT-Text" Text="Group 2" Value="Hall" />
                <Parameter Id="~_P-5" Name="device 1" ParameterType="~_PT-Text" Text="Device 1" Value="Lamp" />
                <Parameter Id="~_P-6" Name="device 2" ParameterType="~_PT-Text" Text="Device 2" Value="Door" />
              </Parameters>
              <ParameterRefs>
                <ParameterRef Id="~_P-1_R-1" RefId="~_P-1" /><ParameterRef Id="~_P-2_R-2" RefId="~_P-2" /><ParameterRef Id="~_P-3_R-3" RefId="~_P-3" />
                <ParameterRef Id="~_P-4_R-4" RefId="~_P-4" /><ParameterRef Id="~_P-5_R-5" RefId="~_P-5" /><ParameterRef Id="~_P-6_R-6" RefId="~_P-6" />
              </ParameterRefs>
              <Allocators><Allocator Id="~_L-1" Name="groups" Start="1" maxInclusive="5" /><Allocator Id="~_L-2" Name="devices" Start="1" maxInclusive="5" /><Allocator Id="~_L-3" Name="places" Start="0" maxInclusive="7" /></Allocators>
            </Static>
            <ModuleDefs><ModuleDef Id="~_MD-1" Name="Channel">
              <Arguments><Argument Id="~_MD-1_A-1" Name="Number" Allocates="1" /><Argument Id="~_MD-1_A-2" Name="Kind" /><Argument Id="~_MD-1_A-3" Name="Place" Allocates="1" /></Arguments>
              <Static>
                <Parameters>
                  <Parameter Id="~_MD-1_P-1" Name="number" ParameterType="~_PT-Nr" Text="Number" Access="Read" Value="1" BaseValue="~_MD-1_A-1" />
                  <Parameter Id="~_MD-1_P-2" Name="kind" ParameterType="~_PT-Kind" Text="" Access="None" Value="0" BaseValue="~_MD-1_A-2"><Memory CodeSegment="~_RS-04-00000" Offset="0" BitOffset="0" BaseOffset="~_MD-1_A-3" /></Parameter>
                  <Parameter Id="~_MD-1_P-3" Name="place" ParameterType="~_PT-Place" Text="" Access="None" Value="0" BaseValue="~_MD-1_A-1"><Memory CodeSegment="~_RS-04-00000" Offset="0" BitOffset="1" BaseOffset="~_MD-1_A-3" /></Parameter>
                  <Parameter Id="~_MD-1_P-4" Name="name" ParameterType="~_PT-Text" Text="Name" Access="Read" Value="" />
                </Parameters>
                <ParameterRefs>
                  <ParameterRef Id="~_MD-1_P-1_R-1" RefId="~_MD-1_P-1" /><ParameterRef Id="~_MD-1_P-2_R-2" RefId="~_MD-1_P-2" /><ParameterRef Id="~_MD-1_P-3_R-3" RefId="~_MD-1_P-3" /><ParameterRef Id="~_MD-1_P-4_R-4" RefId="~_MD-1_P-4" />
                </ParameterRefs>
              </Static>
              <Dynamic><Channel Id="~_MD-1_CH-1" Name="c" Number="1" Text="Channel"><ParameterBlock Id="~_MD-1_PB-1" Name="p" Text="Channel">
                <ParameterRefRef RefId="~_MD-1_P-1_R-1" /><ParameterRefRef RefId="~_MD-1_P-2_R-2" /><ParameterRefRef RefId="~_MD-1_P-3_R-3" /><ParameterRefRef RefId="~_MD-1_P-4_R-4" />
                <choose ParamRefId="~_MD-1_P-2_R-2">
                  <when test="0"><choose ParamRefId="~_MD-1_P-1_R-1"><when test="1"><Assign TargetParamRefRef="~_MD-1_P-4_R-4" SourceParamRefRef="~_P-3_R-3" /></when><when test="2"><Assign TargetParamRefRef="~_MD-1_P-4_R-4" SourceParamRefRef="~_P-4_R-4" /></when></choose></when>
                  <when test="1"><choose ParamRefId="~_MD-1_P-1_R-1"><when test="1"><Assign TargetParamRefRef="~_MD-1_P-4_R-4" SourceParamRefRef="~_P-5_R-5" /></when><when test="2"><Assign TargetParamRefRef="~_MD-1_P-4_R-4" SourceParamRefRef="~_P-6_R-6" /></when></choose></when>
                </choose>
              </ParameterBlock></Channel></Dynamic>
            </ModuleDef></ModuleDefs>
            <Dynamic>
              <ChannelIndependentBlock><ParameterBlock Id="~_PB-1" Name="general" Text="General"><ParameterRefRef RefId="~_P-1_R-1" /><ParameterRefRef RefId="~_P-2_R-2" /></ParameterBlock></ChannelIndependentBlock>
              <Repeat Id="~_X-1" Name="groups" ParameterRefId="~_P-1_R-1"><Module Id="~_MD-1_M-1" RefId="~_MD-1"><NumericArg RefId="~_MD-1_A-1" AllocatorRefId="~_L-1" /><NumericArg RefId="~_MD-1_A-2" Value="0" /><NumericArg RefId="~_MD-1_A-3" AllocatorRefId="~_L-3" /></Module></Repeat>
              <Repeat Id="~_X-2" Name="devices" ParameterRefId="~_P-2_R-2"><Module Id="~_MD-1_M-2" RefId="~_MD-1"><NumericArg RefId="~_MD-1_A-1" AllocatorRefId="~_L-2" /><NumericArg RefId="~_MD-1_A-2" Value="1" /><NumericArg RefId="~_MD-1_A-3" AllocatorRefId="~_L-3" /></Module></Repeat>
            </Dynamic>
          </ApplicationProgram>
        </ApplicationPrograms></Manufacturer></ManufacturerData>
        """;

    private const string Id = "M-00FA_A-0001-10-ABCD";

    private static (Device Device, DeviceConfiguration Config) Start(string? body = null)
    {
        var model = new Model(KnxProject.Open(Sample.Zip(body: (body ?? Body).Replace("~", Id, StringComparison.Ordinal)))) { Language = new("en-US") };
        var device = model.Project.DefaultInstallation.AllDevices.Of<Device>().First(d => d.Address == 1);
        return (device, model.File.Configuration(device.Xml)!);
    }

    private static KeyValuePair<string, string> To(string reference, string value) => new($"{Id}_{reference}", value);

    /// <summary>What an app of the maker sees of the modules: which one it is, and the name that the program gives it.</summary>
    private static IEnumerable<string> Modules(Device d) => d.ModuleInstances.Of<ModuleInstance>().Select(m =>
    {
        object? Of(string name) => m.ParameterInstanceRefs.FindByName(name).Value;
        return $"{(Convert.ToInt32(Of("kind")) == 0 ? "Group" : "Device")} {Of("number")} {Of("name")}";
    });

    /// <summary>What the user sees of them.</summary>
    private static IEnumerable<string> Pages(DeviceConfiguration c) => c.Pages().SelectMany(p => p.All).SelectMany(p => p.Items).OfType<ParameterItem>().Where(i => i.Reference.Contains("_MI-", StringComparison.Ordinal)).Select(i => $"{i.Label}={i.Format.Show(i.Value)}");

    private static string Image(Device d) => Convert.ToHexString(new DeviceImage(d.Model.File, d.Xml).Parts.Single().Data)[..8];

    [Fact]
    public void Each_module_knows_which_one_it_is()
    {
        var (d, c) = Start();
        c.Set([To("P-1_R-1", "2"), To("P-2_R-2", "2")]);
        // Groups and devices are counted for themselves, though they are the same module.
        Assert.Equal(["Group 1 Kitchen", "Group 2 Hall", "Device 1 Lamp", "Device 2 Door"], Modules(d));
        Assert.Equal(["Number=1", "Name=Kitchen", "Number=2", "Name=Hall", "Number=1", "Name=Lamp", "Number=2", "Name=Door"], Pages(c));
        // One bit tells the device whether it is a group, and seven bits which one.
        Assert.Equal("01028182", Image(d));
        Assert.All(d.ModuleInstances.Of<ModuleInstance>(), m => Assert.True(m.ParameterInstanceRefs.FindByName("number").IsDefault));
        Assert.DoesNotContain(c.Values().Keys, k => k.Contains("_P-1_R-1", StringComparison.Ordinal) && k.Contains("_MI-", StringComparison.Ordinal));
    }

    [Fact]
    public void A_module_keeps_its_number()
    {
        var (d, c) = Start();
        c.Set([To("P-1_R-1", "1")]);
        c.Set([To("P-2_R-2", "1")]);
        c.Set([To("P-1_R-1", "2")]);
        Assert.Equal(["Group 1 Kitchen", "Device 1 Lamp", "Group 2 Hall"], Modules(d));
        Assert.Equal("018102", Image(d)[..6]);
        // Undone and done again it is the same.
        d.Model.File.History.Undo();
        Assert.Equal(["Group 1 Kitchen", "Device 1 Lamp"], Modules(d));
        d.Model.File.History.Redo();
        Assert.Equal(["Group 1 Kitchen", "Device 1 Lamp", "Group 2 Hall"], Modules(d));
    }

    [Fact]
    public void What_the_program_has_given_a_value_counts_as_active()
    {
        // Nobody sees the name any more, but the first two groups get one from the program.
        var (d, c) = Start(Body.Replace("<ParameterRefRef RefId=\"~_MD-1_P-4_R-4\" />", "", StringComparison.Ordinal));
        c.Set([To("P-1_R-1", "3")]);
        var modules = d.ModuleInstances.Of<ModuleInstance>().ToList();
        static IEnumerable<string> Names(ModuleInstance m) => m.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Select(p => p.ParameterRef.Parameter.Name);
        Assert.Equal(["number", "kind", "place", "name"], Names(modules[0]));
        Assert.Equal("Hall", modules[1].ActiveParameterInstanceRefs["Name"].Value);
        Assert.Equal(["number", "kind", "place"], Names(modules[2]));
        Assert.False(modules[2].ParameterInstanceRefs.FindByName("name").IsActive);
        Assert.False(modules[0].ParameterInstanceRefs.FindByName("name").IsShown);
        Assert.True(modules[0].ParameterInstanceRefs.FindByName("number").IsShown);
    }

    [Fact]
    public void No_number_is_written_that_nobody_knows()
    {
        // Something else than the least value of the type: no program is known that has it.
        var (d, c) = Start(Body.Replace("Access=\"None\" Value=\"0\" BaseValue=\"~_MD-1_A-1\">", "Access=\"None\" Value=\"3\" BaseValue=\"~_MD-1_A-1\">", StringComparison.Ordinal));
        c.Set([To("P-1_R-1", "1")]);
        Assert.Contains("This is not supported.", Assert.Throws<DownloadException>(() => Image(d)).Message, StringComparison.Ordinal);
        // And a project that does not tell the number of a module.
        (d, c) = Start();
        c.Set([To("P-1_R-1", "1")]);
        d.Xml.Descendants(d.Model.Ns + "Argument").First().Remove();
        Assert.Contains("no value for MD-1_A-1", Assert.Throws<DownloadException>(() => Image(d)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void There_is_only_room_for_so_many_modules()
    {
        var (d, c) = Start(Body.Replace("Name=\"groups\" Start=\"1\" maxInclusive=\"5\"", "Name=\"groups\" Start=\"1\" maxInclusive=\"2\"", StringComparison.Ordinal));
        Assert.Contains("The maximum number of modules of the application program is reached", Assert.Throws<ValueException>(() => c.Set([To("P-1_R-1", "3")])).Message, StringComparison.Ordinal);
        Assert.Empty(d.ModuleInstances.Of<ModuleInstance>());
        Assert.Empty(c.Values());
        c.Set([To("P-1_R-1", "2")]);
        Assert.Equal(["Group 1 Kitchen", "Group 2 Hall"], Modules(d));
    }
}
