using System.Text.RegularExpressions;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>Steps of a download that only some manufacturers use.</summary>
public sealed partial class LoadStepTests
{
    private const string Id = "M-00FA_A-0001-10-ABCD";
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [GeneratedRegex("<LoadProcedures>.*?</LoadProcedures>", RegexOptions.Singleline)] private static partial Regex Procedures();

    /// <summary>A project with the sample program and other steps in it, and a device that knows what the steps are about.</summary>
    private sealed class Bench : IDisposable
    {
        private readonly VirtualBus _bus = new();

        /// <param name="code">What the manufacturer has in the memory of the program, where no parameter says something else.</param>
        public Bench(string steps, bool isOwn = false, string parameters = "", string types = "", byte[]? code = null)
        {
            var body = Procedures().Replace(Sample.Program, $"<LoadProcedures>{steps}</LoadProcedures>")
                .Replace("</LoadProcedures>", $"</LoadProcedures><Messages><Message Id=\"{Id}_M-1\" Text=\"Wrong device\" /><Message Id=\"{Id}_M-2\" Text=\"Too old\" /></Messages>", StringComparison.Ordinal)
                .Replace("</Parameters>", parameters + "</Parameters>", StringComparison.Ordinal).Replace("</ParameterTypes>", types + "</ParameterTypes>", StringComparison.Ordinal);
            if (isOwn) body = body.Replace("MergedProcedure", "ProductProcedure", StringComparison.Ordinal);
            if (code != null) body = body.Replace("Size=\"8\" LoadStateMachine=\"4\" />", $"Size=\"{code.Length}\" LoadStateMachine=\"4\"><Data>{Convert.ToBase64String(code)}</Data></RelativeSegment>", StringComparison.Ordinal);
            File = KnxProject.Open(Sample.Zip(body: body));
            Device = new VirtualDevice(0x1102).Empty(0, 0xFA, 1, 2, 3, 4);
            // Its objects: itself, the four that are loaded, one more, and one of the manufacturer's own.
            foreach (var (i, kind) in new ushort[] { 0, 1, 2, 9, 3, 6, 50010 }.Index()) Device.Set((byte)i, 1, 4, 2, (byte)(kind >> 8), (byte)kind);
            _bus.Devices.Add(Device);
            Link = new(_bus);
        }

        public VirtualLink Link { get; }

        public KnxProject File { get; }
        public VirtualDevice Device { get; }
        public IEnumerable<Telegram> Changes => _bus.Changes;
        public List<Telegram> Said => _bus.Said;
        public void Dispose() => File.Dispose();
        public DeviceJob Job(DeviceTask task) => new(File, File.Data.Descendants(File.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2"), task);
        public async Task<string> Do(DeviceTask task, IProgress<LoadProgress>? progress = null)
        {
            var job = Job(task);
            try { return await job.Run(Link, progress, Cancel); } finally { job.Note(); }
        }

        public string Data(byte index, byte id) => Convert.ToHexString(Device.Properties[(index, id)].Data);
    }

    private const string Room = "<LdCtrlRelSegment LsmIdx=\"4\" Size=\"8\" Mode=\"1\" Fill=\"255\" AppliesTo=\"full\" /><LdCtrlRelSegment LsmIdx=\"4\" Size=\"8\" Mode=\"0\" Fill=\"0\" AppliesTo=\"par\" />";
    private const string Write = "<LoadProcedure MergeId=\"4\"><LdCtrlWriteRelMem ObjIdx=\"4\" Offset=\"0\" Size=\"8\" Verify=\"true\" AppliesTo=\"full,par\" /></LoadProcedure>";

    [Fact]
    public async Task Steps_go_with_the_parameters_and_the_part_of_the_download()
    {
        using var b = new Bench($"""
            <LoadProcedure MergeId="2">{Room}
              <choose ParamRefId="{Id}_P-1_R-1">
                <when test="1"><LdCtrlWriteProp ObjIdx="0" PropId="200" InlineData="01" Verify="true" /></when>
                <when test="2"><LdCtrlWriteProp ObjIdx="0" PropId="200" InlineData="02" Verify="true" AppliesTo="all" />
                  <choose ParamRefId="{Id}_P-2_R-2"><when test="&gt;50"><LdCtrlWriteProp ObjIdx="0" PropId="201" InlineData="33" Verify="true" /></when><when default="true"><LdCtrlWriteProp ObjIdx="0" PropId="201" InlineData="44" Verify="true" /></when></choose>
                </when>
              </choose>
              <LdCtrlWriteProp ObjIdx="0" PropId="202" InlineData="55" Verify="true" AppliesTo="full" />
              <LdCtrlWriteProp ObjIdx="0" PropId="202" InlineData="66" Verify="true" AppliesTo="par" />
              <LdCtrlWriteMem Address="128" Size="1" InlineData="77" Verify="false" />
            </LoadProcedure>{Write}
            """);
        foreach (var id in new byte[] { 200, 201, 202 }) b.Device.Set(0, id, 17, 1, 0);
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
        Assert.Equal(("02", "44", "55", 0x77), (b.Data(0, 200), b.Data(0, 201), b.Data(0, 202), b.Device.Memory[128]));
        Assert.Equal("Parameters loaded", await b.Do(DeviceTask.Parameters));
        Assert.Equal("66", b.Data(0, 202));
    }

    /// <summary>A program may put the device back to what it was when it was made, and go on. The device starts again for that, so the connection is over.</summary>
    [Fact]
    public async Task The_download_goes_on_after_a_reset()
    {
        using var b = new Bench($"""<LoadProcedure MergeId="2">{Room}<LdCtrlMasterReset EraseCode="4" ChannelNumber="0" /></LoadProcedure>{Write}""");
        // It needs longer than it says.
        (b.Device.ResetTime, b.Device.StartTime, b.Link.StartTime) = (0, 1100, TimeSpan.FromSeconds(1.5));
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
        Assert.Equal((4, 0), b.Device.LastReset);
        Assert.Equal("0205FFFFFFFFFFFF", Convert.ToHexString(b.Device.Loaded(4, 8)));
        Assert.All(Enumerable.Range(1, 4), i => Assert.Equal(1, b.Device.Properties[((byte)i, 5)].Data[0]));

        // A part of it goes the same way.
        b.File.Configuration(b.File.Data.Descendants(b.File.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2"))!.Set([new($"{Id}_P-2_R-2", "6")]);
        Assert.Equal("Parameters loaded", await b.Do(DeviceTask.Partial));
        Assert.Equal(4, b.Device.Restarts);
        // It tells again too what it has in its memory, so nothing had to be read.
        Assert.DoesNotContain(b.Said, t => t.Service == Service.MemoryRead);
        Assert.Equal("No differences", await b.Do(DeviceTask.Compare));
    }

    /// <summary>Each question takes its time. The place stays the same as long as nobody makes room anew.</summary>
    [Fact]
    public async Task The_place_of_a_part_is_asked_once()
    {
        using var b = new Bench($"""<LoadProcedure MergeId="2">{Room}</LoadProcedure>{Write}""", code: [9, 9, 9, 9, 9, 9, 9, 9]);
        int Asked() => b.Said.Count(t => t.Service == Service.PropertyValueRead && t.Data[0] == 4 && t.Data[1] == 7);
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
        // The parameters and the code are written on their own.
        Assert.True(b.Said.Count(t => t.Service == Service.MemoryWrite && t.Data[0] == 0x40) > 1);
        Assert.Equal(1, Asked());
        // The next time it is somewhere else.
        b.Device.IsMoving = true;
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
        Assert.Equal(("0205090909090909", 2), (Convert.ToHexString(b.Device.Memory.AsSpan(0x4800, 8)), Asked()));
    }

    /// <summary>When a program wants it so, the device fills the memory itself as it makes the room. ETS sends only the rest then, and that is often much less.</summary>
    [Fact]
    public async Task What_the_device_fills_itself_is_not_sent()
    {
        var code = Enumerable.Repeat((byte)255, 64).ToArray();
        code.AsSpan(20, 4).Fill(9);
        var wanted = "0205" + Convert.ToHexString(code)[4..];
        async Task<string> Sent(int mode, string between = "")
        {
            using var b = new Bench($"""
                <LoadProcedure MergeId="2"><LdCtrlRelSegment LsmIdx="4" Size="64" Mode="{mode}" Fill="255" />{between}</LoadProcedure>
                <LoadProcedure MergeId="4"><LdCtrlWriteRelMem ObjIdx="4" Offset="0" Size="64" Verify="true" /></LoadProcedure>
                """, code: code);
            Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
            Assert.Equal(wanted, Convert.ToHexString(b.Device.Loaded(4, 64)));
            return string.Join(' ', b.Said.Where(t => t.Service == Service.MemoryWrite && t.Data[0] == 0x40).Select(t => $"{t.Data[1]}+{t.Data.Length - 2}"));
        }
        Assert.Equal("0+2 20+4", await Sent(1));
        const string All = "0+2 2+12 14+12 26+12 38+12 50+12 62+2";
        Assert.Equal(All, await Sent(0));
        // Nobody knows what it still has after a reset, and it is something else where a step has written before.
        Assert.Equal(All, await Sent(1, "<LdCtrlMasterReset EraseCode=\"4\" ChannelNumber=\"0\" />"));
        Assert.Equal("30+2 " + All, await Sent(1, "<LdCtrlWriteRelMem ObjIdx=\"4\" Offset=\"30\" Size=\"2\" InlineData=\"0101\" Verify=\"true\" />"));
    }

    /// <summary>With a reset the device may lose its program. The version that it had before does not tell that it is still there.</summary>
    [Fact]
    public async Task The_program_itself_is_written_after_a_reset()
    {
        const string Kept = "<LdCtrlRelSegment LsmIdx=\"4\" Size=\"8\" Mode=\"0\" Fill=\"0\" />";
        async Task<string> Again(string between)
        {
            using var b = new Bench($"""<LoadProcedure MergeId="2">{Kept}{between}</LoadProcedure>{Write}""", code: [9, 9, 9, 9, 9, 9, 9, 9]);
            Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
            Assert.Equal("0205090909090909", Convert.ToHexString(b.Device.Loaded(4, 8)));
            b.Device.Loaded(4, 8).Clear();
            Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
            return Convert.ToHexString(b.Device.Loaded(4, 8));
        }
        Assert.Equal("0205090909090909", await Again("<LdCtrlMasterReset EraseCode=\"4\" ChannelNumber=\"0\" />"));
        // This one is only a restart that is confirmed. What the device has already takes too long to write it again.
        Assert.Equal("0205000000000000", await Again("<LdCtrlMasterReset EraseCode=\"1\" ChannelNumber=\"0\" />"));
        Assert.Equal("0205000000000000", await Again(""));
    }

    [Fact]
    public async Task The_device_is_checked_with_the_words_of_the_manufacturer()
    {
        // The step is for all kinds of a download.
        using var b = new Bench($"""
            <LoadProcedure MergeId="2"><LdCtrlCompareProp AppliesTo="all" ObjType="50010" PropId="60" InlineData="04" Mask="04">
              <OnError Cause="ResourceNotFound" MessageRef="{Id}_M-2" /><OnError Cause="CompareMismatch" MessageRef="{Id}_M-1" /></LdCtrlCompareProp>{Room}</LoadProcedure>{Write}
            """);
        Assert.StartsWith("Too old (", (await Assert.ThrowsAsync<BusException>(() => b.Do(DeviceTask.Program))).Message, StringComparison.Ordinal);
        b.Device.Set(6, 60, 17, 1, 0x03);
        Assert.StartsWith("Wrong device (", (await Assert.ThrowsAsync<BusException>(() => b.Do(DeviceTask.Program))).Message, StringComparison.Ordinal);
        b.Device.Set(6, 60, 17, 1, 0x07);
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
    }

    [Fact]
    public async Task What_the_device_need_not_have_may_be_missing()
    {
        using var b = new Bench($"""
            <LoadProcedure MergeId="2"><LdCtrlCompareProp ObjType="50013" PropId="67" InlineData="02"><OnError Cause="ResourceNotFound" Ignore="true" /></LdCtrlCompareProp>{Room}</LoadProcedure>{Write}
            """);
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
    }

    [Fact]
    public async Task A_function_is_called_and_waited_for()
    {
        using var b = new Bench($"""
            <LoadProcedure MergeId="2">{Room}</LoadProcedure>{Write}
            <LoadProcedure MergeId="7"></LoadProcedure>
            """.Replace("AppliesTo=\"full,par\" />", $"""
            AppliesTo="full,par" /><LdCtrlProgressText MessageRef="{Id}_M-2" /><LdCtrlInvokeFunctionProp ObjIdx="6" PropId="52" InlineData="0012" />
            <LdCtrlCompareProp ObjIdx="6" PropId="57" InlineData="01" Invert="true" RetryInterval="100" TimeOut="100" /><LdCtrlCompareProp ObjIdx="6" PropId="57" InlineData="02"><OnError Cause="CompareMismatch" MessageRef="{Id}_M-1" /></LdCtrlCompareProp>
            """, StringComparison.Ordinal));
        // It is busy for a while, longer than the program says.
        b.Device.Set(6, 57, 17, 1, 0);
        byte end = 2;
        var called = "";
        b.Device.Functions[(6, 52)] = data =>
        {
            called = Convert.ToHexString(data);
            b.Device.Properties[(6, 57)].Data[0] = 1;
            _ = Task.Delay(600, Cancel).ContinueWith(_ => b.Device.Properties[(6, 57)].Data[0] = end, Cancel, TaskContinuationOptions.None, TaskScheduler.Default);
            return [0];
        };
        var told = new List<string>();
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program, new Telling(told)));
        Assert.Equal("0012", called);
        Assert.Contains("Too old", told);
        end = 3;
        Assert.StartsWith("Wrong device (", (await Assert.ThrowsAsync<BusException>(() => b.Do(DeviceTask.Program))).Message, StringComparison.Ordinal);
        b.Device.Functions.Clear();
        Assert.Contains("has no function 52", (await Assert.ThrowsAsync<RefusedException>(() => b.Do(DeviceTask.Program))).Message, StringComparison.Ordinal);
    }

    private sealed class Telling(List<string> to) : IProgress<LoadProgress> { public void Report(LoadProgress p) { lock (to) to.Add(p.Text); } }

    [Fact]
    public async Task A_parameter_is_spread_over_the_elements_of_a_property()
    {
        const string Type = $"<ParameterType Id=\"{Id}_PT-Raw\" Name=\"Raw\"><TypeRawData MaxSize=\"6\" /></ParameterType>";
        static string Parameter(string value) => $"<Parameter Id=\"{Id}_P-3\" Name=\"wanted\" ParameterType=\"{Id}_PT-Raw\" Text=\"\" Access=\"None\" Value=\"{value}\"><Property ObjectType=\"50010\" PropertyId=\"71\" Offset=\"0\" BitOffset=\"0\" /></Parameter>";
        const string Steps = $"""
            <LoadProcedure MergeId="2"><LdCtrlDeclarePropDesc ObjType="50010" PropId="71" PropType="PDT_GENERIC_02" MaxElements="3" Writable="true" />
              <LdCtrlWriteProp ObjType="50010" PropId="71" Verify="false" /><LdCtrlWriteProp ObjType="50010" PropId="71" StartElement="2" Verify="false" /><LdCtrlWriteProp ObjType="50010" PropId="71" StartElement="3" Verify="false" />{Room}</LoadProcedure>{Write}
            """;
        using var b = new Bench(Steps, parameters: Parameter("AQID"), types: Type);
        b.Device.Set(6, 71, 18, 2, 9, 9, 9, 9, 9, 9);
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
        // Three bytes: the third element stays as it was.
        Assert.Equal("010203000909", b.Data(6, 71));
        using var none = new Bench(Steps, parameters: Parameter(""), types: Type);
        none.Device.Set(6, 71, 18, 2, 9, 9, 9, 9, 9, 9);
        Assert.Equal("Loaded", await none.Do(DeviceTask.Program));
        Assert.Equal("090909090909", none.Data(6, 71));
        // One that cannot be written is told with its name.
        using var wrong = new Bench(Steps, parameters: Parameter("?"), types: Type);
        Assert.StartsWith("Parameter P-3 (wanted), value “?”: ", (await Assert.ThrowsAsync<DownloadException>(() => wrong.Do(DeviceTask.Program))).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// One manufacturer has ten bytes where the property has eight. A device refuses them all then, and as nobody wants to know
    /// it, its memory stayed open to more than it should.
    /// </summary>
    [Fact]
    public async Task A_property_gets_no_more_than_it_has_room_for()
    {
        using var b = new Bench($"""
            <LoadProcedure MergeId="2">{Room}<LdCtrlWriteProp ObjIdx="4" PropId="27" Verify="false" InlineData="00000008003200000000" /></LoadProcedure>{Write}
            """);
        b.Device.Set(4, 27, 24, 8, 0, 0, 0, 8, 0, 0x33, 0, 0);
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
        Assert.Equal("0000000800320000", b.Data(4, 27));
    }

    [Fact]
    public async Task A_step_may_write_several_elements_of_a_property()
    {
        using var b = new Bench($"""
            <LoadProcedure MergeId="2"><LdCtrlDeclarePropDesc ObjType="50010" PropId="71" PropType="PDT_GENERIC_02" MaxElements="3" Writable="true" />
              <LdCtrlWriteProp ObjType="50010" PropId="71" StartElement="2" Count="2" Verify="true" InlineData="01020304" />{Room}</LoadProcedure>{Write}
            """);
        b.Device.Set(6, 71, 18, 2, 9, 9, 9, 9, 9, 9);
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
        Assert.Equal("090901020304", b.Data(6, 71));
    }

    [Fact]
    public void A_program_that_breaks_off_does_so_before_the_device_is_changed()
    {
        using var b = new Bench($"""
            <LoadProcedure MergeId="2"><LdCtrlDisconnect /></LoadProcedure>
            <LoadProcedure MergeId="4"><LdCtrlWriteRelMem ObjIdx="4" Offset="1000000" Size="1" InlineData="FF" Verify="false"><OnError Cause="ResourceNotFound" MessageRef="{Id}_M-1" /></LdCtrlWriteRelMem></LoadProcedure>
            """);
        Assert.Equal("Wrong device", Assert.Throws<DownloadException>(() => b.Job(DeviceTask.Program)).Message);
        Assert.Empty(b.Changes);
    }

    private static string Tables(string part, int size) => string.Concat(new[] { 3, 2, 1 }.Select(i => $"<LdCtrlUnload AppliesTo=\"{part}\" LsmIdx=\"{i}\" />"))
        + string.Concat(new[] { 3, 2, 1 }.Select(i => $"<LdCtrlLoad AppliesTo=\"{part}\" LsmIdx=\"{i}\" /><LdCtrlRelSegment AppliesTo=\"{part}\" LsmIdx=\"{i}\" Size=\"{size}\" Mode=\"0\" Fill=\"0\" /><LdCtrlWriteRelMem AppliesTo=\"{part}\" ObjIdx=\"{i}\" Offset=\"0\" Size=\"{size}\" Verify=\"true\" /><LdCtrlLoadCompleted AppliesTo=\"{part}\" LsmIdx=\"{i}\" />"));
    private static string Program(string part) => $"<LdCtrlUnload AppliesTo=\"{part}\" LsmIdx=\"4\" /><LdCtrlLoad AppliesTo=\"{part}\" LsmIdx=\"4\" /><LdCtrlRelSegment AppliesTo=\"{part}\" LsmIdx=\"4\" Size=\"8\" Mode=\"0\" Fill=\"0\" /><LdCtrlWriteRelMem AppliesTo=\"{part}\" ObjIdx=\"4\" Offset=\"0\" Size=\"8\" Verify=\"true\" /><LdCtrlWriteProp AppliesTo=\"{part}\" ObjIdx=\"4\" PropId=\"13\" Verify=\"true\" InlineData=\"00FA000110\" /><LdCtrlLoadCompleted AppliesTo=\"{part}\" LsmIdx=\"4\" />";
    private static string All(string steps) => $"<LoadProcedure><LdCtrlConnect AppliesTo=\"all\" />{steps}<LdCtrlDisconnect AppliesTo=\"all\" /></LoadProcedure>";

    [Fact]
    public async Task A_program_may_bring_all_the_steps_itself()
    {
        using var b = new Bench(All(Program("full") + Tables("full", 40) + Program("par") + Tables("grp", 40)), isOwn: true);
        Assert.Equal("Loaded", await b.Do(DeviceTask.Program));
        Assert.Equal(("00010002", "000100010002", "0205", "00FA000110"), (Convert.ToHexString(b.Device.Loaded(1, 4)), Convert.ToHexString(b.Device.Loaded(2, 6)), Convert.ToHexString(b.Device.Loaded(4, 2)), b.Data(4, 13)));
        // It does not ask for a restart.
        Assert.Equal(0, b.Device.Restarts);
        Assert.Equal("No differences", await b.Do(DeviceTask.Compare));

        var device = b.File.Data.Descendants(b.File.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");
        b.File.Configuration(device)!.Set([new($"{Id}_P-2_R-2", "9")]);
        Assert.Equal("Parameters loaded", await b.Do(DeviceTask.Parameters));
        Assert.Equal("0209", Convert.ToHexString(b.Device.Loaded(4, 2)));
        Assert.Equal("Group addresses loaded", await b.Do(DeviceTask.Groups));
        // Its memory is somewhere else now: then a part is not enough.
        b.File.Configuration(device)!.Set([new($"{Id}_P-2_R-2", "10")]);
        b.Device.IsMoving = true;
        Assert.Equal("Loaded completely, a partial download was not possible", await b.Do(DeviceTask.Parameters));
        Assert.Equal("020A", Convert.ToHexString(b.Device.Loaded(4, 2)));
    }

    [Fact]
    public void A_program_with_all_the_steps_may_know_no_parts_and_too_little_room()
    {
        using var whole = new Bench(All(Program("full") + Tables("full", 40)), isOwn: true);
        Assert.Equal(DownloadKind.Full, whole.Job(DeviceTask.Parameters).Plan!.Kind);
        using var small = new Bench(All(Program("full") + Tables("full", 2)), isOwn: true);
        Assert.Equal("Not enough memory for the links: 6 bytes required, 2 available.", Assert.Throws<DownloadException>(() => small.Job(DeviceTask.Program)).Message);
    }
}
