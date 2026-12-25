using System.IO.Compression;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>What follows when a parameter is set, products that are brought in, and new projects.</summary>
public sealed class EngineTests
{
    /// <summary>A program that has all that can follow from a parameter; ~ stands for its identifier.</summary>
    private const string Body = """
        <ManufacturerData><Manufacturer RefId="M-00FA"><ApplicationPrograms>
          <ApplicationProgram Id="~" ApplicationNumber="1" ApplicationVersion="16" MaskVersion="MV-07B0" Name="Rules" DefaultLanguage="en-US">
            <Static>
              <ParameterTypes>
                <ParameterType Id="~_PT-Mode" Name="Mode"><TypeRestriction Base="Value" SizeInBit="8"><Enumeration Text="off" Value="0" Id="~_PT-Mode_EN-0" /><Enumeration Text="light" Value="1" Id="~_PT-Mode_EN-1" /><Enumeration Text="blind" Value="2" Id="~_PT-Mode_EN-2" /></TypeRestriction></ParameterType>
                <ParameterType Id="~_PT-Byte" Name="Byte"><TypeNumber SizeInBit="16" Type="unsignedInt" minInclusive="0" maxInclusive="1000" /></ParameterType>
                <ParameterType Id="~_PT-Tenth" Name="Tenth"><TypeFloat Encoding="DPT 9" minInclusive="0" maxInclusive="50" /></ParameterType>
                <ParameterType Id="~_PT-Time" Name="Time"><TypeTime SizeInBit="16" Unit="Seconds" minInclusive="0" maxInclusive="36000" UIHint="Time_hhmmss" /></ParameterType>
                <ParameterType Id="~_PT-Text" Name="Text"><TypeText SizeInBit="80" /></ParameterType>
                <ParameterType Id="~_PT-Raw" Name="Bytes"><TypeRawData MaxSize="3" /></ParameterType>
              </ParameterTypes>
              <Parameters>
                <Parameter Id="~_P-1" Name="mode" ParameterType="~_PT-Mode" Text="Function" Value="0" />
                <Parameter Id="~_P-2" Name="lamps" ParameterType="~_PT-Byte" Text="Lamps" SuffixText="pcs" Value="1" />
                <Parameter Id="~_P-3" Name="watts" ParameterType="~_PT-Byte" Text="Power" SuffixText="W" Value="10" />
                <Parameter Id="~_P-4" Name="hidden" ParameterType="~_PT-Byte" Text="" Access="None" Value="0" />
                <Parameter Id="~_P-5" Name="warm" ParameterType="~_PT-Tenth" Text="Warm" Value="2.100000000000000E+001" />
                <Parameter Id="~_P-6" Name="time" ParameterType="~_PT-Time" Text="Time" Value="90" />
                <Parameter Id="~_P-7" Name="title" ParameterType="~_PT-Text" Text="Title" Value="" />
                <Parameter Id="~_P-8" Name="Old" ParameterType="~_PT-Byte" Text="Old" Value="300" />
                <Parameter Id="~_P-9" Name="Image" ParameterType="~_PT-Byte" Text="" Access="None" Value="0" />
                <Parameter Id="~_P-10" Name="bytes" ParameterType="~_PT-Raw" Access="None" Value="" />
              </Parameters>
              <ParameterRefs>
                <ParameterRef Id="~_P-1_R-1" RefId="~_P-1" /><ParameterRef Id="~_P-2_R-2" RefId="~_P-2" /><ParameterRef Id="~_P-3_R-3" RefId="~_P-3" /><ParameterRef Id="~_P-4_R-4" RefId="~_P-4" /><ParameterRef Id="~_P-5_R-5" RefId="~_P-5" />
                <ParameterRef Id="~_P-6_R-6" RefId="~_P-6" /><ParameterRef Id="~_P-7_R-7" RefId="~_P-7" /><ParameterRef Id="~_P-8_R-8" RefId="~_P-8" /><ParameterRef Id="~_P-9_R-9" RefId="~_P-9" />
                <ParameterRef Id="~_P-10_R-10" RefId="~_P-10" />
              </ParameterRefs>
              <ParameterCalculations>
                <ParameterCalculation Id="~_PC-1" Language="JavaScript" Name="power"><LRTransformation>watts = lamps * 10;</LRTransformation><RLTransformation>lamps = Math.floor(watts / 10)</RLTransformation>
                  <LParameters><ParameterRefRef RefId="~_P-2_R-2" AliasName="lamps" /></LParameters><RParameters><ParameterRefRef RefId="~_P-3_R-3" AliasName="watts" /></RParameters></ParameterCalculation>
                <ParameterCalculation Id="~_PC-2" Language="VBScript" Name="old"><LRTransformation>Dim F, I
            I = 0
            F = old / 5
            While F > 127 And I &lt; 24 ' as older programs do
              I = I + 1
              F = Old / (5*2^I)
            Wend
            image = I * 2^8 + CInt(F)</LRTransformation><RLTransformation></RLTransformation>
                  <LParameters><ParameterRefRef RefId="~_P-8_R-8" /></LParameters><RParameters><ParameterRefRef RefId="~_P-9_R-9" /></RParameters></ParameterCalculation>
              </ParameterCalculations>
              <ParameterValidations><ParameterValidation Id="~_PV-1" Name="not both" ValidationFunc="fits" ValidationParameters="{ most: 500 }"><Parameters><ParameterRefRef RefId="~_P-3_R-3" AliasName="watts" /></Parameters></ParameterValidation></ParameterValidations>
              <ComObjectTable><ComObject Id="~_O-1" Name="o" Text="{{0:Lamp}}" Number="1" FunctionText="Switch" ObjectSize="1 Bit" DatapointType="DPST-1-1" /></ComObjectTable>
              <ComObjectRefs><ComObjectRef Id="~_O-1_R-1" RefId="~_O-1" TextParameterRefId="~_P-7_R-7" /></ComObjectRefs>
              <Allocators><Allocator Id="~_L-1" Name="objects" Start="10" maxInclusive="90" /></Allocators>
              <Script>function fits(input, changed, previous, context) { return input.watts &lt;= context.most; }
                function reset(device, online, progress, context) { device.getParameterByName("lamps").value = context.lamps; }</Script>
            </Static>
            <ModuleDefs><ModuleDef Id="~_MD-1" Name="Output">
              <Arguments><Argument Id="~_MD-1_A-1" Name="First" Allocates="5" /><Argument Id="~_MD-1_A-2" Name="Nr" Type="Text" /></Arguments>
              <Static>
                <Parameters>
                  <Parameter Id="~_MD-1_P-1" Name="kind" ParameterType="~_PT-Mode" Text="Output {{Nr}}" Value="0" />
                  <Parameter Id="~_MD-1_P-2" Name="count" ParameterType="~_PT-Byte" Access="None" Value="0" />
                </Parameters>
                <ParameterRefs>
                  <ParameterRef Id="~_MD-1_P-1_R-1" RefId="~_MD-1_P-1" />
                  <ParameterRef Id="~_MD-1_P-2_R-2" RefId="~_MD-1_P-2" />
                </ParameterRefs>
                <ComObjects><ComObject Id="~_MD-1_O-1" Name="m" Text="Output" Number="1" BaseNumber="~_MD-1_A-1" ObjectSize="1 Bit" /></ComObjects><ComObjectRefs><ComObjectRef Id="~_MD-1_O-1_R-1" RefId="~_MD-1_O-1" /></ComObjectRefs>
              </Static>
              <Dynamic><Channel Id="~_MD-1_CH-1" Name="c" Number="{{Nr}}" Text="Output {{Nr}}"><ParameterBlock Id="~_MD-1_PB-1" Name="p" Text="Settings"><ParameterRefRef RefId="~_MD-1_P-1_R-1" /></ParameterBlock><ComObjectRefRef RefId="~_MD-1_O-1_R-1" /></Channel></Dynamic>
            </ModuleDef></ModuleDefs>
            <Dynamic>
              <ChannelIndependentBlock><ParameterBlock Id="~_PB-1" Name="general" Text="General">
                <ParameterRefRef RefId="~_P-1_R-1" /><ParameterSeparator Id="~_PS-1" Text="Light" UIHint="Headline" /><ParameterRefRef RefId="~_P-8_R-8" />
                <choose ParamRefId="~_P-1_R-1"><when test="1"><ParameterRefRef RefId="~_P-2_R-2" IndentLevel="1" /><ParameterRefRef RefId="~_P-3_R-3" /><ParameterRefRef RefId="~_P-4_R-4" /><ParameterRefRef RefId="~_P-7_R-7" /><Button Id="~_B-1" Text="Reset" EventHandler="reset" EventHandlerParameters="{ lamps: 3 }" /><ComObjectRefRef RefId="~_O-1_R-1" /></when></choose>
                <choose ParamRefId="~_P-1_R-1"><when test="2"><Assign TargetParamRefRef="~_P-5_R-5" Value="25" /></when></choose>
                <ParameterRefRef RefId="~_P-5_R-5" /><ParameterRefRef RefId="~_P-6_R-6" />
              </ParameterBlock></ChannelIndependentBlock>
              <choose ParamRefId="~_P-1_R-1"><when test="2">
                <Module Id="~_MD-1_M-1" RefId="~_MD-1"><NumericArg RefId="~_MD-1_A-1" AllocatorRefId="~_L-1" /><TextArg RefId="~_MD-1_A-2" Value="A" /></Module>
                <Module Id="~_MD-1_M-2" RefId="~_MD-1"><NumericArg RefId="~_MD-1_A-1" AllocatorRefId="~_L-1" /><TextArg RefId="~_MD-1_A-2" Value="B" /></Module>
              </when></choose>
            </Dynamic>
          </ApplicationProgram>
        </ApplicationPrograms></Manufacturer></ManufacturerData>
        """;

    private const string Id = "M-00FA_A-0001-10-ABCD";
    private static string At(string part) => $"{Id}_{part}";

    private static Model Open() => new(KnxProject.Open(Sample.Zip(body: Body.Replace("~", Id, StringComparison.Ordinal)))) { Language = new("en-US") };
    private static Device First(Model m) => m.Project.DefaultInstallation.AllDevices.Of<Device>().First(d => d.Address == 1);
    private static KeyValuePair<string, string> To(string reference, string value) => new(At(reference), value);

    private static (Model Model, Device Device, DeviceConfiguration Config) Start()
    {
        var m = Open();
        var d = First(m);
        return (m, d, m.File.Configuration(d.Xml)!);
    }

    private static IEnumerable<string> Lines(IEnumerable<ParameterPage> pages) => pages.SelectMany(p => new[] { $"# {p.Title}" }.Concat(p.Items.Select(i => i switch
    {
        ParameterItem x => $"{new string('>', x.Indent)}{x.Label}={x.Format.Show(x.Value)}{x.Unit}",
        TextItem t => $"{t.Kind} {t.Text}",
        ButtonItem b => $"[{b.Text}]",
        _ => i.GetType().Name,
    })).Concat(Lines(p.Pages)));

    [Theory]
    [InlineData("Read")]
    [InlineData("None")]
    public void The_module_argument_sets_the_default_number_for_each_instance(string access)
    {
        var body = Body.Replace("Name=\"count\" ParameterType=\"~_PT-Byte\" Access=\"None\" Value=\"0\" />",
            $"Name=\"count\" ParameterType=\"~_PT-Byte\" Access=\"{access}\" Value=\"0\" BaseValue=\"~_MD-1_A-1\" />", StringComparison.Ordinal);
        using var file = KnxProject.Open(Sample.Zip(body: body.Replace("~", Id, StringComparison.Ordinal)));
        var device = First(new Model(file));
        file.Configuration(device.Xml)!.Set([To("P-1_R-1", "2")]);
        static void Check(Device d)
        {
            var a = d.ModuleInstances[0].ParameterInstanceRefs.FindByName("count");
            var b = d.ModuleInstances[1].ParameterInstanceRefs.FindByName("count");
            Assert.Equal(10L, a.Value);
            Assert.Equal(15L, b.Value);
            Assert.True(a.IsDefault && b.IsDefault);
            Assert.Equal(0L, a.ParameterRef.Value);
        }
        Check(device);
        var saved = Path.GetTempFileName();
        try
        {
            file.Save(saved);
            using var reopened = KnxProject.Open(saved);
            Check(First(new Model(reopened)));
        }
        finally { File.Delete(saved); }
    }

    [Fact]
    public void Only_what_is_not_the_default_is_stored()
    {
        var (_, d, c) = Start();
        d.ParametersLoaded = true;
        c.Set([To("P-1_R-1", "1")]);
        Assert.Equal(new Dictionary<string, string> { [At("P-1_R-1")] = "1" }, c.Values());
        Assert.False(d.ParametersLoaded);
        Assert.Contains("O-1_R-1", d.Read("GroupObjectTree/GroupObjectInstances"));
        c.Set([To("P-1_R-1", "0")]);
        Assert.Empty(c.Values());
        Assert.Null(d.Xml.Element(d.Xml.Name.Namespace + "ParameterInstanceRefs"));
    }

    [Fact]
    public void A_parameter_that_is_not_shown_cannot_be_set()
    {
        var (m, _, c) = Start();
        Assert.Contains("Lamps", Assert.Throws<ValueException>(() => c.Set([To("P-2_R-2", "4")])).Message);
        Assert.Throws<ValueException>(() => c.Set([To("P-1_R-1", "7")]));
        Assert.Empty(m.File.History.Undoable);
        c.Set([To("P-1_R-1", "1"), To("P-2_R-2", "4")]);
        Assert.Equal("4", c.Values()[At("P-2_R-2")]);
    }

    [Fact]
    public void Calculations_go_both_ways()
    {
        var (m, _, c) = Start();
        c.Set([To("P-1_R-1", "1")]);
        c.Set([To("P-2_R-2", "4")]);
        Assert.Equal("40", c.Values()[At("P-3_R-3")]);
        c.Set([To("P-3_R-3", "75")]);
        Assert.Equal("7", c.Values()[At("P-2_R-2")]);
        Assert.Equal("75", c.Values()[At("P-3_R-3")]);
        m.File.History.Undo();
        Assert.Equal("4", c.Values()[At("P-2_R-2")]);
    }

    [Fact]
    public void Older_programs_calculate_in_VBScript()
    {
        var (_, _, c) = Start();
        c.Set([To("P-8_R-8", "1000")]);
        Assert.Equal((1 * 256 + 100).ToString(), c.Values()[At("P-9_R-9")]);
    }

    [Fact]
    public void A_check_of_the_program_refuses_values()
    {
        var (m, _, c) = Start();
        c.Set([To("P-1_R-1", "1")]);
        Assert.Contains("Power", Assert.Throws<ValueException>(() => c.Set([To("P-3_R-3", "900")])).Message);
        Assert.Single(m.File.History.Undoable);
    }

    [Fact]
    public void Assignments_follow_the_choice()
    {
        var (_, _, c) = Start();
        var all = c.Set([To("P-1_R-1", "2")]);
        Assert.Equal([(At("P-1_R-1"), false), (At("P-5_R-5"), true)], all.Select(a => (a.Reference, a.IsOwn)));
        Assert.Equal("25", c.Values()[At("P-5_R-5")]);
        // The same number in another form is no change.
        c.Set([To("P-5_R-5", "21")]);
        Assert.False(c.Values().ContainsKey(At("P-5_R-5")));
    }

    [Fact]
    public void Raw_parameter_bytes_are_checked_and_round_trip_through_undo()
    {
        var (m, d, c) = Start();
        var p = d.ParameterInstanceRefs.FindByName("bytes");
        Assert.Equal(3u, Assert.IsType<Knx.Ets.Sdk.Product.ParameterTypeRaw>(p.ParameterRef.Parameter.ParameterType).MaxSize);
        Assert.Empty(Assert.IsType<byte[]>(p.Value));
        byte[] bytes = [0, 128, 255];
        p.Value = bytes;
        Assert.Equal("AID/", c.Values()[At("P-10_R-10")]);
        Assert.Throws<ArgumentException>(() => p.Value = new byte[4]);
        Assert.Throws<ArgumentException>(() => p.Value = "bad!");
        Assert.Equal(bytes, Assert.IsType<byte[]>(p.Value));
        m.Project.UndoManager.Undo();
        Assert.True(p.IsDefault);
        Assert.Empty(Assert.IsType<byte[]>(p.Value));
        m.Project.UndoManager.Redo();
        Assert.Equal(bytes, Assert.IsType<byte[]>(p.Value));
        var saved = Path.GetTempFileName();
        try
        {
            m.File.Save(saved);
            using var reopened = KnxProject.Open(saved);
            var restored = First(new Model(reopened)).ParameterInstanceRefs.FindByName("bytes");
            Assert.Equal(bytes, Assert.IsType<byte[]>(restored.Value));
            restored.Value = Array.Empty<byte>();
            Assert.True(restored.IsDefault);
        }
        finally { File.Delete(saved); }
    }

    [Fact]
    public void Dynamic_documents_have_local_element_names_and_do_not_mutate_the_product()
    {
        var (model, device, _) = Start();
        using var file = model.File;
        var app = device.Hardware2Program.ApplicationProgram;
        var source = file.ProgramOf(device.Xml)!.Xml;
        var original = source.ToString();
        var module = app.ModuleDefs[0];
        var block = module.Dynamic.SelectSingleNode("/Dynamic/Channel/ParameterBlock");
        Assert.NotNull(block);
        Assert.Equal("Settings", block.Attributes!["Text"]!.Value);
        Assert.NotNull(app.Dynamic.SelectSingleNode("/Dynamic"));
        block.RemoveAll();
        Assert.NotNull(module.Dynamic.SelectSingleNode("/Dynamic/Channel/ParameterBlock/ParameterRefRef"));
        Assert.Equal(original, source.ToString());
    }

    [Fact]
    public void Each_module_has_typed_arguments_and_its_own_hidden_parameters()
    {
        var (_, d, c) = Start();
        c.Set([To("P-1_R-1", "2")]);
        var a = d.ModuleInstances[0];
        var b = d.ModuleInstances[1];
        Assert.Equal("First", a.ModuleArguments[0].Name);
        Assert.Equal(5L, a.ModuleArguments[0].Allocates);
        Assert.Equal("Nr", a.ModuleArguments[1].Name);
        Assert.Equal(10L, Assert.IsType<long>(a.ModuleArguments[0].Value));
        Assert.Equal("A", Assert.IsType<string>(a.ModuleArguments[1].Value));
        var p = a.ParameterInstanceRefs.FindByName("count");
        Assert.Same(a, p.ParentModuleInstance);
        Assert.False(p.IsActive);
        Assert.Equal(2, a.ParameterInstanceRefs.Count);
        Assert.Equal(1, a.ActiveParameterInstanceRefs.Count);
        p.Value = 5L;
        Assert.Equal(5L, a.ParameterInstanceRefs.FindByName("count").Value);
        Assert.Equal(0L, b.ParameterInstanceRefs.FindByName("count").Value);
        Assert.Null(d.ParameterInstanceRefs.FindByName("count"));
        Assert.DoesNotContain(d.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>(), p => p.ParentModuleInstance != null);
    }

    [Fact]
    public void Parallel_readers_share_the_same_device_references()
    {
        var (_, d, c) = Start();
        c.Set([To("P-1_R-1", "1")]);
        var readers = Enumerable.Range(0, 64).AsParallel().WithDegreeOfParallelism(4).Select(i =>
            (Group: i % 2 == 0 ? d.ComObjectInstanceRefs[0] : d.ActiveComObjectInstanceRefs[0],
             Parameter: d.ParameterInstanceRefs.FindByName("lamps"))).ToArray();
        Assert.All(readers, r =>
        {
            Assert.Same(readers[0].Group, r.Group);
            Assert.Same(readers[0].Parameter, r.Parameter);
        });
    }

    [Fact]
    public void Modules_get_numbers_of_their_own()
    {
        var (m, d, c) = Start();
        c.Set([To("P-1_R-1", "2")]);
        Assert.Equal(["MD-1_M-1_MI-1", "MD-1_M-2_MI-1"], d.Xml.Descendants(m.File.Ns + "ModuleInstance").Select(e => (string)e.Attribute("Id")!));
        Assert.Equal(["10", "A", "15", "B"], d.Xml.Descendants(m.File.Ns + "Argument").Select(e => (string)e.Attribute("Value")!));
        Assert.Equal([11u, 16u], d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => o.Number));
        Assert.Contains("# Output B", Lines(c.Pages()));
        Assert.Contains("Output A=off", Lines(c.Pages()));
        c.Set([To("MD-1_M-2_MI-1_P-1_R-1", "1")]);
        Assert.Contains("Output B=light", Lines(c.Pages()));
        Assert.Contains("Output A=off", Lines(c.Pages()));
    }

    [Fact]
    public void The_pages_are_those_of_the_program()
    {
        var (_, _, c) = Start();
        Assert.Equal(["# General", "Function=off", "Headline Light", "Old=300", "Warm=21", "Time=0:01:30"], Lines(c.Pages()));
        c.Set([To("P-1_R-1", "1")]);
        Assert.Equal(["# General", "Function=light", "Headline Light", "Old=300", ">Lamps=1pcs", "Power=10W", "Title=", "[Reset]", "Warm=21", "Time=0:01:30"], Lines(c.Pages()));
        var button = c.Pages()[0].Items.OfType<ButtonItem>().Single();
        c.Press(button.Node);
        Assert.Contains("Power=30W", Lines(c.Pages()));
    }

    [Fact]
    public void Times_can_be_written_as_they_are_shown()
    {
        var (m, d, _) = Start();
        var f = m.File.ProgramOf(d.Xml)!.Format(At("P-6_R-6"));
        Assert.Equal("3723", f.Read("1:02:03"));
        Assert.Equal("62", f.Read("1:02"));
        Assert.Equal("0:00:07", f.Show("7"));
        Assert.Throws<ValueException>(() => f.Read("soon"));
        Assert.Throws<ValueException>(() => f.Read("11:00:00"));
    }

    [Fact]
    public void The_objects_of_the_SDK_follow()
    {
        var (_, d, _) = Start();
        var mode = d.ParameterInstanceRefs.FindByName("mode");
        var lamps = d.ParameterInstanceRefs.FindByName("lamps");
        var watts = d.ParameterInstanceRefs.FindByName("watts");
        var heard = new List<string>();
        lamps.PropertyChanged += (_, e) => heard.Add("lamps " + e.PropertyName);
        watts.PropertyChanged += (_, e) => heard.Add("watts " + e.PropertyName);
        d.CommunicationPartLoaded = true;
        mode.Value = 1;
        Assert.True(lamps.IsActive);
        Assert.Contains("lamps IsActive", heard);
        Assert.True(d.HasAnyActivityChangedSinceLastCall);
        lamps.Value = 6;
        Assert.Equal(60, Convert.ToInt32(watts.Value));
        Assert.Contains("watts Value", heard);
        // Another value, but nothing has come or gone.
        Assert.False(d.HasAnyActivityChangedSinceLastCall);
        Assert.Throws<ArgumentException>(() => watts.Value = 5000);
        d.ParameterInstanceRefs.FindByName("title").Value = "Desk";
        var o = d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Single();
        Assert.Equal("Desk", o.Text);
        o.ReadFlag = true;
        Assert.False(d.CommunicationPartLoaded);
    }

    // ------------------------------------------------------------ products and new projects

    private static MemoryStream Database()
    {
        // The same files as in a project, without the project; in an older version of the schema.
        var to = new MemoryStream();
        using (var from = new ZipArchive(Sample.Zip()))
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            foreach (var e in from.Entries.Where(e => !e.FullName.StartsWith("P-", StringComparison.Ordinal)))
            {
                using var r = new StreamReader(e.Open());
                using var w = new StreamWriter(zip.CreateEntry(e.FullName).Open());
                w.Write(r.ReadToEnd().Replace("project/23", "project/13", StringComparison.Ordinal));
            }
        to.Position = 0;
        return to;
    }

    [Fact]
    public void A_catalog_tells_which_products_are_secure_without_reading_their_programs()
    {
        using var archive = KnxArchive.Open(Database());
        using var products = new ProductDatabase(archive);
        Assert.False(Assert.Single(products.Entries()).IsSecure);
        var name = archive.Names.Single(n => n.Contains("_A-", StringComparison.Ordinal));
        var id = archive.Attributes(name, "ApplicationProgram")!["Id"];
        Assert.EndsWith($"/{id}.xml", name);
        Assert.Null(archive.Attributes(name, "NoSuchElement"));
        Assert.Null(archive.Attributes("M-0001/Nothing.xml", "ApplicationProgram"));
        // A file that was changed since is told as it is now.
        var changed = new System.Xml.Linq.XDocument(archive.Document(name)!);
        changed.Descendants().First(e => e.Name.LocalName == "ApplicationProgram").SetAttributeValue("IsSecureEnabled", "true");
        archive.Write(name, changed);
        Assert.True(Assert.Single(products.Entries()).IsSecure);
    }

    [Fact]
    public void A_new_project_takes_products_in()
    {
        using var products = new ProductDatabase(KnxArchive.Open(Database()));
        var entry = Assert.Single(products.Entries());
        Assert.Equal(("Switch 2-fold", "SW2", "Test maker", "0001 V1.0", "TP"), (entry.Name, entry.OrderNumber, entry.Manufacturer, entry.Program, entry.Medium));
        Assert.True(entry.Matches(["sw2", "maker"]));
        Assert.False(entry.Matches(["sw2", "blind"]));

        using var master = KnxArchive.Open(Sample.Zip());
        var m = new Model(KnxProject.Create("My house", master.Read("knx_master.xml")!));
        Assert.Equal(("My house", 2), (m.Project.Name, m.Project.DefaultInstallation.Areas.Count));
        Assert.Empty(m.File.History.Undoable);
        m.File.Import(products.Archive, entry.Id);
        var line = m.Project.DefaultInstallation.Areas.Of<Area>().Last().Lines.Of<Line>().Single();
        var d = m.Project.DefaultInstallation.AllDevices.Add(line, (Knx.Ets.Sdk.Product.CatalogItem)m.Find(entry.Id)!, 2, Knx.Ets.Common.Types.Strategies.AddressAllocations.FirstFree).Last();
        Assert.Equal("1.1.2", d.IndividualAddressString);
        Assert.Equal("Switch 2-fold", d.Product.Text);
        Assert.Equal(1, d.ActiveComObjectInstanceRefs.Count);

        var saved = Path.GetTempFileName();
        try
        {
            m.File.Save(saved);
            using var again = KnxProject.Open(saved);
            Assert.NotNull(again.ProgramOf(again.Find(d.Id)!));
        }
        finally { File.Delete(saved); }
        while (m.File.History.Undoable.Count > 0) m.File.History.Undo();
        Assert.Null(m.File.FindProduct(entry.Id));
        m.File.History.Redo();
        Assert.NotNull(m.File.FindProduct(entry.Id));
    }
}
