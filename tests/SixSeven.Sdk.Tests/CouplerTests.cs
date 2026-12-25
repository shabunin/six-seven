using System.Xml.Linq;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>Loads couplers in a small installation, and looks where the telegrams of its devices get to afterwards.</summary>
public sealed partial class CouplerTests
{
    private const string Id = "M-00FA_A-0001-10-ABCD";
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------ what the master data and a program have

    private static string Mask(ushort mask, string model, string sets) => $"""<MaskVersion Id="MV-{mask:X4}" MaskVersion="{mask}" Name="Coupler {mask:X4}" ManagementModel="{model}" MediumTypeRefId="MT-0">{sets}</MaskVersion>""";
    private static string Set(string features, string procedures, string about = "") => $"<HawkConfigurationData{about}><Features>{string.Concat(features.Split(' ').Select(f => $"<Feature Name=\"{f}\" Value=\"1\" />"))}</Features><Procedures>{procedures}</Procedures></HawkConfigurationData>";
    private static string Procedure(string part, string steps, string type = "Load") => $"<Procedure ProcedureType=\"{type}\" ProcedureSubType=\"{part}\"><LdCtrlConnect />{steps}</Procedure>";
    private static string Merge(int n) => $"<LdCtrlMerge MergeId=\"{n}\" />";

    /// <summary>The old way: memory for two processors, and a table for the addresses up to 13/7/255.</summary>
    private static string Old(string about = "")
    {
        const string memory = """
            <LdCtrlSetControlVariable Name="EnableVerifyOnWriteDirect" Value="true" /><LdCtrlWriteMem Address="270" Size="8" Verify="true" /><LdCtrlWriteMem Address="282" Size="229" Verify="true" />
            <LdCtrlWriteMem AddressSpace="LcSlave" Address="270" Size="8" Verify="true" /><LdCtrlWriteMem AddressSpace="LcSlave" Address="282" Size="229" Verify="true" />
            <LdCtrlWriteMem Address="269" Size="1" Verify="true" InlineData="FF" /><LdCtrlWriteMem AddressSpace="LcSlave" Address="269" Size="1" Verify="true" InlineData="FF" />
            """;
        return Set("VerifyMode", Procedure("all", memory + "<LdCtrlClearLCFilterTable /><LdCtrlWriteMem AddressSpace=\"LcFilter\" Address=\"512\" Size=\"3584\" Verify=\"true\" /><LdCtrlDisconnect /><LdCtrlDelay MilliSeconds=\"40\" />") + Procedure("par", memory + "<LdCtrlDisconnect />"), about);
    }

    /// <summary>The new way for 0912 and 091A: a router object with settings, and a table for all addresses.</summary>
    private static string New(string end)
    {
        const string load = "<LdCtrlLoad ObjType=\"6\" />", unload = "<LdCtrlUnload ObjType=\"6\" />", done = "<LdCtrlLoadCompleted ObjType=\"6\" />", clear = "<LdCtrlClearLCFilterTable UseFunctionProp=\"true\" />";
        const string table = clear + "<LdCtrlWriteMem AddressSpace=\"LcFilter\" Address=\"512\" Size=\"8192\" Verify=\"true\" />";
        var settings = string.Concat(new[] { (52, "77"), (53, "77"), (54, "17"), (55, "17") }.Select(p => $"<LdCtrlWriteProp ObjType=\"6\" PropId=\"{p.Item1}\" InlineData=\"{p.Item2}\" Verify=\"true\" />"));
        return Set("PropertyMappedLsms VerifyMode",
            Procedure("all", Merge(1) + unload + Merge(2) + load + settings + Merge(3) + table + done + Merge(4) + end) + Procedure("par", Merge(1) + load + settings + Merge(3) + done + Merge(4) + end)
            + Procedure("grp", Merge(1) + load + table + done + "<LdCtrlDisconnect />") + Procedure("all", Merge(5) + unload + Merge(6) + load + settings + Merge(7) + clear + done + unload + Merge(8) + "<LdCtrlDisconnect />", "Unload"));
    }

    /// <summary>The coupler model 2.0: two router objects, a load state for the whole device, and the table in ordinary memory.</summary>
    private static string Model20()
    {
        const string start = "<LdCtrlUnload LsmIdx=\"0\" /><LdCtrlMerge MergeId=\"2\" /><LdCtrlLoad LsmIdx=\"0\" />", end = "<LdCtrlLoadCompleted LsmIdx=\"0\" />", table = """
            <LdCtrlUnload ObjType="6" Occurrence="1" /><LdCtrlLoad ObjType="6" Occurrence="1" /><LdCtrlClearLCFilterTable UseFunctionProp="true" />
            <LdCtrlRelSegment ObjType="6" Occurrence="1" Size="8192" Mode="0" Fill="0" /><LdCtrlWriteRelMem ObjType="6" Occurrence="1" Offset="0" Size="8192" Verify="true" />
            """, settings = "<LdCtrlWriteProp ObjType=\"6\" Occurrence=\"1\" PropId=\"67\" InlineData=\"01\" Verify=\"true\" /><LdCtrlWriteProp ObjType=\"6\" PropId=\"61\" InlineData=\"0005\" Verify=\"true\" /><LdCtrlMerge MergeId=\"3\" />",
            done = "<LdCtrlLoadCompleted ObjType=\"6\" Occurrence=\"1\" />", keep = "<LdCtrlLoadImageProp ObjType=\"6\" Occurrence=\"1\" PropId=\"27\" /><LdCtrlDisconnect />";
        return Set("PropertyMappedLsms VerifyMode", Procedure("all", Merge(1) + start + table + settings + done + end + keep) + Procedure("par", start + settings + end + "<LdCtrlDisconnect />") + Procedure("grp", table + done + keep)
            + Procedure("all", "<LdCtrlMasterReset EraseCode=\"7\" ChannelNumber=\"0\" /><LdCtrlDisconnect />", "Unload"));
    }

    private static readonly string Masks = Mask(0x0911, "Bcu1", Old()) + Mask(0x0912, "Bcu1", New("<LdCtrlDisconnect />") + Old(" LegacyVersion=\"1\""))
        + Mask(0x091A, "Bcu1", Old(" LegacyVersion=\"1\"") + New("<LdCtrlRestart />")) + Mask(0x2920, "SystemB", Model20());

    private static string Parameter(int n, int bits, int value, string place) => $"""
        <Parameter Id="{Id}_P-{n}" Name="p{n}" ParameterType="{Id}_PT-{bits}" Text="{n}" Value="{value}">{place}</Parameter>
        """;

    private static string Program(ushort mask, bool isNew, string style, string code, string parameters, string own)
    {
        var numbers = System.Text.RegularExpressions.Regex.Matches(parameters, "_P-(\\d+)\"").Select(m => m.Groups[1].Value).ToList();
        return $"""
            <ManufacturerData><Manufacturer RefId="M-00FA"><ApplicationPrograms>
              <ApplicationProgram Id="{Id}" ApplicationNumber="1" ApplicationVersion="16" ProgramType="ApplicationProgram" MaskVersion="MV-{mask:X4}" Name="Coupler" LoadProcedureStyle="{style}" PeiType="0" DefaultLanguage="en-US" DynamicTableManagement="false" Linkable="false">
                <Static><Code>{code}</Code>
                  <ParameterTypes>{string.Concat(new[] { 1, 2, 8 }.Select(b => $"<ParameterType Id=\"{Id}_PT-{b}\" Name=\"T{b}\"><TypeNumber SizeInBit=\"{b}\" Type=\"unsignedInt\" minInclusive=\"0\" maxInclusive=\"{(1 << b) - 1}\" /></ParameterType>"))}</ParameterTypes>
                  <Parameters>{parameters}</Parameters>
                  <ParameterRefs>{string.Concat(numbers.Select(n => $"<ParameterRef Id=\"{Id}_P-{n}_R-{n}\" RefId=\"{Id}_P-{n}\" />"))}</ParameterRefs>
                  <LoadProcedures>{own}</LoadProcedures>{(isNew ? "<Options LineCoupler0912NewProgrammingStyle=\"true\" />" : "")}
                </Static>
                <Dynamic><ChannelIndependentBlock><ParameterBlock Id="{Id}_PB-1" Name="g" Text="General">{string.Concat(numbers.Select(n => $"<ParameterRefRef RefId=\"{Id}_P-{n}_R-{n}\" />"))}</ParameterBlock></ChannelIndependentBlock></Dynamic>
              </ApplicationProgram>
            </ApplicationPrograms></Manufacturer></ManufacturerData>
            """;
    }

    private static readonly string Segment = $"<AbsoluteSegment Id=\"{Id}_AS-0100\" Address=\"256\" Size=\"256\"><Data>{Convert.ToBase64String([.. Enumerable.Range(0, 256).Select(i => (byte)i)])}</Data></AbsoluteSegment>";
    private static string InMemory(int offset) => $"<Memory CodeSegment=\"{Id}_AS-0100\" Offset=\"{offset}\" BitOffset=\"0\" />";

    // ------------------------------------------------------------ the installation

    /// <summary>Two areas: 1 with its main line and two lines below, and 2 with one line. All couplers have the same program.</summary>
    internal sealed class House : IDisposable
    {
        // Where the group addresses are used.
        public static readonly Dictionary<ushort, ushort[]> Uses = new()
        {
            [10] = [0x1105, 0x1106],            // within line 1.1
            [11] = [0x1105, 0x1201],            // line 1.1 and 1.2
            [12] = [0x1105, 0x2101],            // two areas
            [13] = [0x1005, 0x2101],            // the main line of area 1, and area 2
            [14] = [0x1005, 0x1201],            // the main line and a line below it
            [0x3000] = [0x1201, 0x2101],        // 6/0/0
            [0x6FFF] = [0x1105, 0x1201, 0x2101], // 13/7/255, the last one in the old tables
            [0x7801] = [0x1105, 0x2101],        // 15/0/1, which the old couplers let through always
        };
        private readonly Dictionary<int, VirtualBus> _lines = [];
        public KnxProject File { get; }
        public Dictionary<ushort, VirtualCoupler> Couplers { get; } = [];
        /// <summary>At the main line of area 1.</summary>
        public VirtualLink Link { get; }

        public House(ushort mask, bool isNew = true, string style = "MergedProcedure", string code = "", string parameters = "", string own = "", ushort[]? rest = null)
        {
            File = KnxProject.Open(Sample.Zip(body: Program(mask, isNew, style, code, parameters, own), masks: Masks));
            var ns = File.Ns;
            var topology = File.Data.Descendants(ns + "Topology").Single();
            topology.Elements(ns + "Area").Remove();
            var range = File.Data.Descendants(ns + "GroupRange").First();
            range.Elements().Remove();
            foreach (var g in Uses.Keys) range.Add(new XElement(ns + "GroupAddress", new XAttribute("Id", $"P-0001-0_GA-{g}"), new XAttribute("Address", g), new XAttribute("Name", $"{g}")));
            _lines[0] = new(); // the backbone
            foreach (var (area, line) in new[] { (1, 0), (1, 1), (1, 2), (2, 0), (2, 1) })
            {
                var (at, address) = (new VirtualBus(), (ushort)(area << 12 | line << 8));
                _lines[address] = at;
                Couplers[address] = new(mask, address, _lines[line == 0 ? 0 : area << 12], at, rest ?? [1, 2, 10, 0x2345]);
                if (topology.Elements(ns + "Area").FirstOrDefault(a => (int)a.Attribute("Address")! == area) is not { } areaXml)
                    topology.Add(areaXml = new(ns + "Area", new XAttribute("Id", $"P-0001-0_A-{area}"), new XAttribute("Address", area), new XAttribute("Name", "")));
                var lineXml = new XElement(ns + "Line", new XAttribute("Id", $"P-0001-0_L-{area}{line}"), new XAttribute("Address", line), new XAttribute("Name", ""),
                    new XElement(ns + "DeviceInstance", new XAttribute("Id", $"P-0001-0_DI-{address}"), new XAttribute("Address", 0), new XAttribute("ProductRefId", "M-00FA_H-1-1_P-SW2"), new XAttribute("Hardware2ProgramRefId", "M-00FA_H-1-1_HP-0001-10-ABCD")));
                areaXml.Add(lineXml);
                foreach (var device in Uses.Values.SelectMany(d => d).Distinct().Where(d => (d & 0xFF00) == address))
                    lineXml.Add(new XElement(ns + "DeviceInstance", new XAttribute("Id", $"P-0001-0_DI-{device}"), new XAttribute("Address", device & 0xFF), new XElement(ns + "ComObjectInstanceRefs",
                        new XElement(ns + "ComObjectInstanceRef", new XAttribute("RefId", "O-1"), new XAttribute("Links", string.Join(' ', Uses.Where(u => u.Value.Contains(device)).Select(u => $"GA-{u.Key}")))))));
            }
            Link = new(_lines[0x1000], address: 0x10FA);
        }

        public XElement Element(ushort address) => File.Data.Descendants(File.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Id") == $"P-0001-0_DI-{address}");
        public DeviceJob Job(ushort address, DeviceTask task) => new(File, Element(address), task);
        public DownloadPlan Plan(ushort address, DownloadKind kind = DownloadKind.Full) => DownloadPlan.Of(File, Element(address), kind);
        /// <summary>From the main line of area 1 all of them can be reached once those on the way are loaded: a coupler lets through what is for its line in any case.</summary>
        public async Task Load(params ushort[] which) { foreach (var a in which.Length > 0 ? which : [.. Couplers.Keys]) await Job(a, DeviceTask.Program).Run(Link, cancel: Cancel); }

        /// <summary>The couplers that are marked as loaded.</summary>
        public string Marked => string.Join(" ", Couplers.Keys.Where(a => (string?)Element(a).Attribute("CommunicationPartLoaded") == "true").Select(a => KnxAddress.Individual(a)));

        /// <summary>The lines that a telegram of a device comes to, by the address of their coupler; the backbone is 0.</summary>
        public int[] Reach(ushort from, ushort group)
        {
            // The last telegrams of a connection may still come.
            foreach (var l in _lines.Values) lock (l.All) l.All.Clear();
            _lines[from & 0xFF00].Hear(new() { Source = from, Destination = group, IsGroup = true, Content = Telegram.ToGroup(Service.GroupValueWrite, group, [1], true).Content });
            return [.. _lines.Where(l => l.Value.Said.Any(t => t.Destination == group && t.IsGroup)).Select(l => l.Key).Order()];
        }

        /// <summary>Every device hears what it is linked with, wherever it comes from, and no line hears what is not for it.</summary>
        public void CheckTraffic(bool areHighFree = false)
        {
            foreach (var (group, users) in Uses)
                foreach (var from in users)
                {
                    var reached = Reach(from, group);
                    foreach (var user in users) Assert.True(reached.Contains(user & 0xFF00), $"{KnxAddress.Individual(from)} is not heard by {KnxAddress.Individual(user)} at {group}.");
                    if (areHighFree && group > 0x6FFF) { Assert.Equal(_lines.Count, reached.Length); continue; }
                    // All the lines that have it, and the lines between them.
                    var lines = users.Select(u => u & 0xFF00).ToHashSet();
                    if (lines.Count > 1) foreach (var l in lines.Where(l => (l & 0x0F00) != 0).ToList()) lines.Add(l & 0xF000);
                    if (users.Select(u => u & 0xF000).Distinct().Count() > 1) { lines.Add(0); }
                    Assert.Equal(lines.Order(), reached);
                }
        }

        public void Dispose() => File.Dispose();
    }

    public static TheoryData<int, bool> Kinds => new() { { 0x0911, false }, { 0x0912, false }, { 0x0912, true }, { 0x091A, false }, { 0x091A, true }, { 0x2920, true } };

    // ------------------------------------------------------------ the tests

    [Theory, MemberData(nameof(Kinds))]
    public async Task After_loading_the_couplers_every_telegram_gets_where_it_is_needed_and_no_further(int mask, bool isNew)
    {
        var isOld = !isNew;
        using var house = new House((ushort)mask, isNew, isOld ? "DefaultProcedure" : "MergedProcedure", isOld ? Segment : "", isOld ? Parameter(1, 8, 0xA5, InMemory(14)) : "");
        Assert.StartsWith("Loading a coupler was never tried on real devices", UntriedLoading.Of(house.Job(0x1100, DeviceTask.Program), null)[0], StringComparison.Ordinal);
        await house.Load();
        house.CheckTraffic(areHighFree: mask != 0x2920);
        // What was in the tables of an earlier project is gone, and nothing else has come.
        foreach (var (address, coupler) in house.Couplers)
            Assert.Equal(FilterTable.Of(house.File, house.Element(address)).RoutedAddresses.Where(g => !isOld || g <= 0x6FFF), coupler.InTable);
    }

    [Fact]
    public void The_main_line_of_an_area_is_inside_its_coupler()
    {
        using var house = new House(0x0912);
        // 13 is used at 1.0.5 and in area 2; 14 at 1.0.5 and 1.2.1, so that it stays in the area.
        var table = FilterTable.Of(house.File, house.Element(0x1000));
        Assert.True(table.Routes(13));
        Assert.False(table.Routes(14));
        Assert.True(FilterTable.Of(house.File, house.Element(0x1200)).Routes(14));
    }

    [Theory, InlineData(0x0912), InlineData(0x091A)]
    public async Task Settings_share_their_properties_and_keep_the_usual_bits(int mask)
    {
        static string At(int property, int bit) => $"<Property ObjectType=\"6\" PropertyId=\"{property}\" Offset=\"0\" BitOffset=\"{bit}\" />";
        using var house = new House((ushort)mask, parameters: Parameter(1, 2, 3, At(54, 4)) + Parameter(2, 2, 1, At(54, 6)) + Parameter(3, 1, 1, At(53, 4)) + Parameter(4, 2, 2, At(53, 6)));
        var coupler = house.Couplers[0x1100];
        await house.Load(0x1100);
        Assert.Equal(["77", "7E", "1D", "17"], new byte[] { 52, 53, 54, 55 }.Select(p => coupler.Property(1, p)));
        Assert.Equal((1, 1), (coupler.State(1), coupler.Clears));
        // 0912 goes on by itself, and an IP router has to begin again.
        Assert.Equal(mask == 0x091A ? 1 : 0, coupler.Device.Restarts);
    }

    [Fact]
    public async Task The_new_model_has_its_table_at_the_lower_side_and_the_hops_at_the_upper()
    {
        using var house = new House(0x2920);
        await house.Load(0x1000, 0x1100);
        var (area, line) = (house.Couplers[0x1000], house.Couplers[0x1100]);
        Assert.Equal(("0004", "0005"), (area.Property(1, 61), line.Property(1, 61)));
        Assert.Equal("01", line.Property(2, 67));
        Assert.Equal((1, 1), (line.State(0), line.State(2)));
        // The table has got its room after it was cleared, and there the old entries were still in it.
        Assert.Equal(2, line.Clears);
        Assert.False(line.Device.FilterTableOpened);
    }

    [Fact]
    public async Task A_coupler_that_does_not_use_its_table_gets_none()
    {
        using var house = new House(0x2920, parameters: Parameter(1, 8, 0, "<Property ObjectType=\"6\" Occurrence=\"1\" PropertyId=\"67\" Offset=\"0\" BitOffset=\"0\" />"));
        await house.Load(0x1100);
        Assert.Equal("00", house.Couplers[0x1100].Property(2, 67));
        Assert.Empty(house.Couplers[0x1100].InTable);
        await house.Job(0x1100, DeviceTask.Compare).Run(house.Link, cancel: Cancel);
    }

    [Theory, InlineData(0x0912), InlineData(0x091A), InlineData(0x2920)]
    public async Task A_part_of_it_leaves_the_rest_alone(int mask)
    {
        var setting = mask == 0x2920 ? (Object: (byte)1, Id: (byte)61) : (Object: (byte)1, Id: (byte)54);
        using var house = new House((ushort)mask);
        var coupler = house.Couplers[0x1100];
        var router = (byte)(mask == 0x2920 ? 2 : 1);
        await house.Load(0x1100);
        // An address more in the table stays when only the parameters are loaded.
        coupler.Table[0x100] = 1;
        coupler.Device.Properties[setting].Data[0] = 0x7F;
        Assert.Equal("The parameters are loaded", await house.Job(0x1100, DeviceTask.Parameters).Run(house.Link, cancel: Cancel));
        Assert.True(coupler.IsInTable(0x800));
        Assert.NotEqual(0x7F, coupler.Device.Properties[setting].Data[0]);
        coupler.Device.Properties[setting].Data[0] = 0x7F;
        Assert.Equal("The group addresses are loaded", await house.Job(0x1100, DeviceTask.Groups).Run(house.Link, cancel: Cancel));
        Assert.False(coupler.IsInTable(0x800));
        Assert.Equal(0x7F, coupler.Device.Properties[setting].Data[0]);
        // One that is not loaded gets everything.
        coupler.Device.Properties[(router, 5)].Data[0] = 0;
        Assert.StartsWith("Loaded completely", await house.Job(0x1100, DeviceTask.Groups).Run(house.Link, cancel: Cancel), StringComparison.Ordinal);
        Assert.NotEqual(0x7F, coupler.Device.Properties[setting].Data[0]);
        Assert.Equal(1, coupler.State(router));
        Assert.Equal(FilterTable.Of(house.File, house.Element(0x1100)).RoutedAddresses, coupler.InTable);
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task Comparing_sees_every_address_and_changes_nothing(int mask, bool isNew)
    {
        using var house = new House((ushort)mask, isNew, isNew ? "MergedProcedure" : "DefaultProcedure", isNew ? "" : Segment, isNew ? "" : Parameter(1, 8, 0xA5, InMemory(14)));
        await house.Load(0x1100);
        var coupler = house.Couplers[0x1100];
        async Task<DeviceJob> Compare() { var job = house.Job(0x1100, DeviceTask.Compare); await job.Run(house.Link, cancel: Cancel); return job; }
        Assert.Empty((await Compare()).Differences);
        // One that nobody needs, far behind the last one that is needed.
        coupler.Table[0xD00] = 0x10;
        var difference = Assert.Single((await Compare()).Differences);
        Assert.Equal(("the filter table", 0xD00), (difference.Part.Name, Assert.Single(difference.Places)));
        var told = Assert.Single((await Compare()).Comparison().Findings);
        Assert.Equal(("Filter table", "", "only here: 13/0/4"), (told.Name, told.Wanted, told.Got));
        if (!isNew) return;
        // An unloaded one is told as such, and stays unloaded.
        var router = (byte)(mask == 0x2920 ? 2 : 1);
        coupler.Device.Properties[(router, 5)].Data[0] = 0;
        await Compare();
        Assert.Equal(0, coupler.State(router));
    }

    [Fact]
    public async Task The_old_way_fills_both_processors_and_the_whole_table()
    {
        using var house = new House(0x0912, isNew: false, "DefaultProcedure", Segment, Parameter(1, 8, 0xA5, InMemory(14)));
        var device = house.Couplers[0x1100].Device;
        await house.Load(0x1100);
        foreach (var memory in new[] { device.Memory, device.SlaveMemory })
        {
            Assert.Equal([0xFF, 0xA5, 0x0F, 0x10], memory[269..273]);
            Assert.Equal((0x1A, 0xFE), (memory[282], memory[510]));
            // What lies between belongs to the coupler.
            Assert.Equal([0, 0, 0, 0], memory[278..282]);
        }
        Assert.Equal(0, house.Couplers[0x1100].Clears);
        Assert.Equal("The parameters are loaded", await house.Job(0x1100, DeviceTask.Parameters).Run(house.Link, cancel: Cancel));
    }

    [Fact]
    public async Task A_program_may_have_steps_of_its_own_between_the_usual_ones()
    {
        const string own = """
            <LoadProcedure MergeId="1"><LdCtrlCompareProp ObjIdx="0" PropId="12" InlineData="00FA" /></LoadProcedure>
            <LoadProcedure MergeId="4"><LdCtrlWriteMem Address="264" Size="248" Verify="true" /></LoadProcedure>
            """;
        using var house = new House(0x091A, code: Segment, parameters: Parameter(1, 8, 0xA5, InMemory(14)), own: own);
        await house.Load(0x1100);
        var device = house.Couplers[0x1100].Device;
        Assert.Equal([0, 8, 9], device.Memory[263..266]);
        Assert.Equal(0xA5, device.Memory[270]);
        // The program is for another maker: nothing has been touched then.
        house.Couplers[0x1200].Device.Set(0, 12, 4, 2, 0, 0x99);
        await Assert.ThrowsAsync<BusException>(() => house.Load(0x1200));
        Assert.Equal((0, 1), (house.Couplers[0x1200].Clears, house.Couplers[0x1200].State(1)));
    }

    [Fact]
    public async Task Unloading_leaves_an_empty_table_and_the_usual_settings()
    {
        using var house = new House(0x0912, parameters: Parameter(1, 2, 1, "<Property ObjectType=\"6\" PropertyId=\"54\" Offset=\"0\" BitOffset=\"6\" />"));
        var coupler = house.Couplers[0x1100];
        await house.Load(0x1100);
        Assert.Equal("15", coupler.Property(1, 54));
        await house.Job(0x1100, DeviceTask.Unload).Run(house.Link, cancel: Cancel);
        Assert.Equal((0, "17"), (coupler.State(1), coupler.Property(1, 54)));
        Assert.Empty(coupler.InTable);
        Assert.Throws<DownloadException>(() => { using var old = new House(0x0911, isNew: false, "DefaultProcedure", Segment); old.Job(0x1100, DeviceTask.Unload); });
    }

    [Fact]
    public async Task The_new_model_is_unloaded_by_a_reset()
    {
        using var house = new House(0x2920);
        await house.Load(0x1100);
        await house.Job(0x1100, DeviceTask.Unload).Run(house.Link, cancel: Cancel);
        Assert.Equal((7, 0), house.Couplers[0x1100].Device.LastReset);
    }

    /// <summary>Whoever links a device on one line may need the couplers of others for it.</summary>
    [Fact]
    public async Task Couplers_that_lack_an_address_are_marked()
    {
        using var house = new House(0x0912);
        var (history, ns) = (house.File.History, house.File.Ns);
        const string all = "1.0.0 1.1.0 1.2.0 2.0.0 2.1.0";
        XElement Object(ushort device) => house.Element(device).Descendants(ns + "ComObjectInstanceRef").Single();
        void Link(ushort device, string group) => Object(device).SetAttributeValue("Links", (string?)Object(device).Attribute("Links") + " " + group);
        void Loaded() => history.Quietly(() => { foreach (var a in house.Couplers.Keys) house.Element(a).SetAttributeValue("CommunicationPartLoaded", "true"); });
        Assert.Equal("", house.Marked);
        history.Do("Before any is loaded", () => Link(0x1201, "GA-10"));
        history.Undo();
        Loaded();
        Assert.Equal(all, house.Marked);

        // It was used within line 1.1 only, and is now on 1.2 too. Nothing goes to the other area.
        history.Do("Link", () => Link(0x1201, "GA-10"));
        Assert.Equal("1.0.0 2.0.0 2.1.0", house.Marked);
        // It belongs to the step, so it goes with it.
        history.Undo();
        Assert.Equal(all, house.Marked);
        history.Redo();
        Assert.Equal("1.0.0 2.0.0 2.1.0", house.Marked);
        Loaded();

        // These let through what they did.
        history.Do("Names", () => house.Element(0x1105).SetAttributeValue("Name", "Lamp"));
        history.Do("The same line", () => Link(0x1106, "GA-11"));
        Assert.Equal(all, house.Marked);
        // Given up, it has never been.
        var step = history.Begin("Given up");
        Link(0x2101, "GA-10");
        history.Discard(step);
        Assert.Equal(all, house.Marked);
        history.Do("The other area", () => Link(0x2101, "GA-10"));
        Assert.Equal("1.1.0 1.2.0", house.Marked);
        Loaded();
        history.Do("Everywhere", () => house.File.Data.Descendants(ns + "GroupAddress").Single(g => (string?)g.Attribute("Address") == "14").SetAttributeValue("Unfiltered", "true"));
        // 1.2.0 has let it through before.
        Assert.Equal("1.2.0", house.Marked);

        // While it is loaded somebody links something: it does not have that yet.
        var job = house.Job(0x1100, DeviceTask.Program);
        history.Do("Meanwhile", () => Link(0x1201, "GA-14 GA-13"));
        history.Do("Meanwhile", () => Link(0x1105, "GA-13"));
        await job.Run(house.Link, cancel: Cancel);
        job.Note();
        Assert.DoesNotContain("1.1.0", house.Marked);
        job = house.Job(0x1100, DeviceTask.Partial);
        await job.Run(house.Link, cancel: Cancel);
        job.Note();
        Assert.Contains("1.1.0", house.Marked);
    }

    /// <summary>The table that a coupler was loaded with since then is not the one from before the step.</summary>
    [Fact]
    public void Couplers_that_were_loaded_since_a_step_are_marked_when_it_is_taken_back()
    {
        using var house = new House(0x0912);
        var (history, ns) = (house.File.History, house.File.Ns);
        const string all = "1.0.0 1.1.0 1.2.0 2.0.0 2.1.0", others = "1.0.0 2.0.0 2.1.0";
        void Link(ushort device, string group) { var o = house.Element(device).Descendants(ns + "ComObjectInstanceRef").Single(); o.SetAttributeValue("Links", (string?)o.Attribute("Links") + " " + group); }
        void Loaded(params ushort[] which) => history.Quietly(() => { foreach (var a in which) house.Element(a).SetAttributeValue("CommunicationPartLoaded", "true"); });
        ushort[] couplers = [.. house.Couplers.Keys];

        // The first time they had never been loaded, so the step has marked none of them.
        history.Do("Link", () => Link(0x1201, "GA-10"));
        Loaded(couplers);
        history.Undo();
        Assert.Equal(others, house.Marked);
        Loaded(couplers);
        history.Redo();
        Assert.Equal(others, house.Marked);
        // Then it has.
        Loaded(couplers);
        history.Undo();
        Loaded(couplers);
        history.Do("Link once more", () => Link(0x1201, "GA-10"));
        Assert.Equal(others, house.Marked);
        Loaded(0x1100);
        history.Undo();
        // 1.2.0 still has what it had before, and 1.1.0 lets the address through now.
        Assert.Equal("1.0.0 1.2.0 2.0.0 2.1.0", house.Marked);

        // Something else that was loaded is nothing to them.
        Loaded(couplers);
        history.Do("Link once more", () => Link(0x1201, "GA-10"));
        Loaded(0x1105);
        history.Undo();
        Assert.Equal(all, house.Marked);
        // Given up after some were loaded, it leaves others behind than it has found.
        var step = history.Begin("Given up");
        Link(0x1201, "GA-10");
        Loaded(couplers);
        history.Discard(step);
        Assert.Equal(others, house.Marked);
    }

    [Fact]
    public async Task A_repeater_has_no_table_and_an_ordinary_device_neither()
    {
        using var house = new House(0x0912);
        house.Element(0x1100).SetAttributeValue("Address", 7);
        Assert.DoesNotContain(house.Plan(0x1100).Steps, s => s is RouterMemoryStep);
        Assert.Contains(house.Plan(0x1200).Steps, s => s is RouterMemoryStep { Address: >= 0x200 });

        // Something else than a coupler may have the number 0 as well.
        using var file = KnxProject.Open(Sample.Zip());
        var device = file.Data.Descendants(file.Ns + "DeviceInstance").First();
        device.SetAttributeValue("Address", 0);
        var plan = DownloadPlan.Of(file, device);
        Assert.Null(plan.Filter);
        Assert.DoesNotContain(plan.Steps, s => s is RouterMemoryStep);
        await Task.CompletedTask;
    }
}
