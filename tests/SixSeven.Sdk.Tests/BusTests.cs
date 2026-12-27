using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>The bus together with a project: values by their types, what devices tell, and a session for several people.</summary>
public sealed class BusTests(ITestOutputHelper output) : IDisposable
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private readonly string _folder = Directory.CreateTempSubdirectory("six-bus-").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    // ------------------------------------------------------------ values

    private const string Types = """
        <MasterData xmlns="http://knx.org/xml/project/23"><DatapointTypes>
          <DatapointType Id="DPT-1" Number="1" SizeInBit="1"><DatapointSubtypes>
            <DatapointSubtype Id="DPST-1-8" Number="8"><Format><Bit Cleared="Up" Set="Down" /></Format></DatapointSubtype>
            <DatapointSubtype Id="DPST-1-1" Number="1" Default="true"><Format><Bit Id="F-1" Cleared="Off" Set="On" /></Format></DatapointSubtype>
          </DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-2" Number="2" SizeInBit="2"><DatapointSubtypes><DatapointSubtype Id="DPST-2-1" Number="1"><Format><Bit Cleared="No control" Set="Control" /><RefType RefId="F-1" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-3" Number="3" SizeInBit="4"><DatapointSubtypes><DatapointSubtype Id="DPST-3-7" Number="7"><Format><Bit Cleared="Decrease" Set="Increase" /><UnsignedInteger Name="StepCode" Width="3" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-5" Number="5" SizeInBit="8"><DatapointSubtypes><DatapointSubtype Id="DPST-5-1" Number="1"><Format><UnsignedInteger Width="8" Unit="%" Coefficient="0.3921566" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-6" Number="6" SizeInBit="8"><DatapointSubtypes><DatapointSubtype Id="DPST-6-10" Number="10"><Format><SignedInteger Width="8" Unit="pulses" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-9" Number="9" SizeInBit="16"><DatapointSubtypes><DatapointSubtype Id="DPST-9-1" Number="1"><Format><Float Width="16" Unit="°C" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-10" Number="10" SizeInBit="24"><DatapointSubtypes><DatapointSubtype Id="DPST-10-1" Number="1"><Format><Reserved Width="24" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-11" Number="11" SizeInBit="24"><DatapointSubtypes><DatapointSubtype Id="DPST-11-1" Number="1"><Format><Reserved Width="24" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-13" Number="13" SizeInBit="32"><DatapointSubtypes><DatapointSubtype Id="DPST-13-10" Number="10"><Format><SignedInteger Width="32" Unit="Wh" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-14" Number="14" SizeInBit="32"><DatapointSubtypes><DatapointSubtype Id="DPST-14-56" Number="56"><Format><Float Width="32" Unit="W" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-16" Number="16" SizeInBit="112"><DatapointSubtypes><DatapointSubtype Id="DPST-16-1" Number="1"><Format><String Width="112" Encoding="iso-8859-1" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-20" Number="20" SizeInBit="8"><DatapointSubtypes><DatapointSubtype Id="DPST-20-102" Number="102"><Format><Enumeration Width="8"><EnumValue Value="0" Text="Auto" /><EnumValue Value="1" Text="Comfort" /></Enumeration></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
          <DatapointType Id="DPT-232" Number="232" SizeInBit="24"><DatapointSubtypes><DatapointSubtype Id="DPST-232-600" Number="600"><Format><UnsignedInteger Width="8" Name="R" /><UnsignedInteger Width="8" Name="G" /><UnsignedInteger Width="8" Name="B" /></Format></DatapointSubtype></DatapointSubtypes></DatapointType>
        </DatapointTypes></MasterData>
        """;

    [Theory]
    [InlineData("DPST-1-1", "1", "On")] [InlineData("DPT-1", "0", "Off")] [InlineData("DPST-1-8", "1", "Down")]
    [InlineData("DPST-2-1", "3", "Control, On")] [InlineData("DPST-3-7", "11", "Increase, 3")]
    [InlineData("DPST-5-1", "$FF", "100 %")] [InlineData("DPST-5-1", "$80", "50.2 %")] [InlineData("DPST-6-10", "$FE", "-2 pulses")]
    [InlineData("DPST-9-1", "$0C1A", "21 °C")] [InlineData("DPST-9-1", "$8A24", "-30 °C")] [InlineData("DPST-9-1", "$7FFF", "invalid")]
    [InlineData("DPST-10-1", "$8C1E05", "Thu 12:30:05")] [InlineData("DPST-11-1", "$110C1A", "12/17/2026")]
    [InlineData("DPST-13-10", "$FFFFFFFF", "-1 Wh")] [InlineData("DPST-14-56", "$43660000", "230 W")] [InlineData("DPST-16-1", "$47FC746500000000000000000000", "Güte")]
    [InlineData("DPST-20-102", "$01", "Comfort")] [InlineData("DPST-20-102", "$09", "9")] [InlineData("DPST-232-600", "$FF8000", "R: 255, G: 128, B: 0")]
    // Without a type, with one that is not known, and with one that does not fit.
    [InlineData(null, "5", "5")] [InlineData(null, "$0C1A", "$0C1A")] [InlineData("DPST-99-1", "$01", "$01")] [InlineData("DPST-9-1", "$01", "$01")] [InlineData("DPST-1-1", "$01", "$01")]
    public void Values_are_shown_by_their_types(string? type, string raw, string text)
    {
        CultureInfo.CurrentCulture = new("en-US");
        var (value, isShort) = raw[0] == '$' ? (Convert.FromHexString(raw[1..]), false) : (new[] { byte.Parse(raw) }, true);
        var values = new BusValues(XElement.Parse(Types));
        Assert.Equal(text, values.Text(type, value, isShort));
        // And the other way, where the text says it all.
        if (text == "invalid" || text[0] == '$' || type == "DPST-10-1") return;
        var (back, isBackShort) = values.Value(type, text);
        Assert.Equal((raw, isShort), (isBackShort ? $"{back[0]}" : "$" + Convert.ToHexString(back), isBackShort));
    }

    [Theory]
    [InlineData("DPST-1-1", "perhaps")] [InlineData("DPST-5-1", "101")] [InlineData("DPST-5-1", "-1")] [InlineData("DPST-9-1", "warm")] [InlineData("DPST-9-1", "700000")]
    [InlineData("DPST-232-600", "1, 2")] [InlineData(null, "64")] [InlineData(null, "$0")] [InlineData("DPST-16-1", "far too long for this")]
    public void What_is_no_value_is_refused(string? type, string text) => Assert.Throws<ValueException>(() => new BusValues(XElement.Parse(Types)).Value(type, text));

    public static TheoryData<string> Files() => LocalProjects.Files();

    /// <summary>All types that a real project knows, with many values.</summary>
    [Theory, MemberData(nameof(Files))]
    public void All_types_of_a_real_project_can_be_shown(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        CultureInfo.CurrentCulture = new("en-US");
        var master = KnxProject.Open(path).Master;
        var values = new BusValues(master);
        var (random, same, others) = (new Random(1), 0, new SortedSet<string>());
        foreach (var type in master.Element(master.Name.Namespace + "DatapointTypes")!.Elements())
            foreach (var sub in type.Elements().Single().Elements())
                for (var i = 0; i < 20; i++)
                {
                    var (id, bits) = ((string)sub.Attribute("Id")!, (int)type.Attribute("SizeInBit")!);
                    var value = new byte[Math.Max(1, (bits + 7) / 8)];
                    random.NextBytes(value);
                    if (bits < 8) value[0] &= (byte)((1 << bits) - 1);
                    var text = values.Text(id, value, bits <= 6);
                    try { if (values.Value(id, text).Value.AsSpan().SequenceEqual(value)) same++; else others.Add(id); }
                    catch (ValueException) { others.Add(id); }
                }
        output.WriteLine($"{same} the same both ways; with rests, limits or rounding: {string.Join(" ", others)}");
        Assert.True(same > 2000);
    }

    // ------------------------------------------------------------ what a device tells

    private const string Masks = """
        <MasterData xmlns="http://knx.org/xml/project/23">
          <Manufacturers><Manufacturer Id="M-00FA" Name="Test maker" /></Manufacturers>
          <MaskVersions>
            <MaskVersion Id="MV-07B0" Name="System B" ManagementModel="SystemB"><HawkConfigurationData><Resources>
              <Resource Name="DeviceManufacturerId" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="0" PropertyID="12" StartAddress="0" /><ResourceType Length="2" /></Resource>
              <Resource Name="DeviceSerialNumber" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="0" PropertyID="11" StartAddress="0" /><ResourceType Length="6" /></Resource>
              <Resource Name="DeviceOrderId" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="0" PropertyID="15" StartAddress="0" /><ResourceType Length="10" /></Resource>
              <Resource Name="ApplicationId" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="3" PropertyID="13" StartAddress="0" /><ResourceType Length="5" /></Resource>
              <Resource Name="ApplicationLoadStatus" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="3" PropertyID="5" StartAddress="0" /><ResourceType Length="1" Flavour="LoadControl_Bcu2" /></Resource>
              <Resource Name="HardwareType" Access="remote local2"><Location AddressSpace="SystemProperty" InterfaceObjectRef="0" PropertyID="78" StartAddress="0" /><ResourceType Length="6" /></Resource>
              <Resource Name="GroupAddressTable" Access="remote local2"><Location AddressSpace="RelativeMemory" InterfaceObjectRef="1" PropertyID="7" StartAddress="0" /><ResourceType Length="2" Flavour="AddressTable_SystemB" /></Resource>
              <Resource Name="GroupAssociationTable" Access="remote local2"><Location AddressSpace="RelativeMemory" InterfaceObjectRef="2" PropertyID="7" StartAddress="0" /><ResourceType Length="2" Flavour="AssociationTable_SystemB" /></Resource>
            </Resources></HawkConfigurationData></MaskVersion>
            <MaskVersion Id="MV-0012" Name="1.2" ManagementModel="Bcu1"><HawkConfigurationData><Resources>
              <Resource Name="ApplicationId" Access="remote local1"><Location AddressSpace="StandardMemory" StartAddress="260" /><ResourceType Length="4" /></Resource>
              <Resource Name="GroupAddressTable" Access="remote local1"><Location AddressSpace="StandardMemory" StartAddress="278" /><ResourceType Length="1" Flavour="AddressTable_Bcu1" /></Resource>
              <Resource Name="GroupAssociationTablePtr" Access="remote local1"><Location AddressSpace="StandardMemory" StartAddress="273" /><ResourceType Length="1" Flavour="Ptr_StandardMemory100" /></Resource>
              <Resource Name="GroupAssociationTable" Access="remote local1"><Location AddressSpace="Pointer" PtrResource="GroupAssociationTablePtr" /><ResourceType Length="1" Flavour="AssociationTable_Bcu1" /></Resource>
            </Resources></HawkConfigurationData></MaskVersion>
          </MaskVersions>
        </MasterData>
        """;

    private static VirtualBus House()
    {
        var b = new VirtualDevice(0x1105);
        b.Set(0, 11, 22, 6, 0, 0xFA, 1, 2, 3, 4);
        b.Set(0, 12, 4, 2, 0, 0xFA);
        b.Set(0, 15, 17, 1, "SW-2.16"u8.ToArray().Concat(new byte[3]).ToArray());
        b.Set(3, 13, 21, 5, 0, 0xFA, 0, 1, 0x10);
        b.Set(3, 5, 0, 1, 1);
        b.Set(1, 7, 9, 4, 0, 0, 0x40, 0);
        b.Set(2, 7, 9, 4, 0, 0, 0x41, 0);
        new byte[] { 0, 3, 0x08, 1, 0x08, 2, 0x09, 5 }.CopyTo(b.Memory, 0x4000);
        new byte[] { 0, 4, 0, 1, 0, 1, 0, 2, 0, 1, 0, 3, 0, 7, 0, 9, 0, 8 }.CopyTo(b.Memory, 0x4100);
        b.Groups[0x0801] = [1];
        var old = new VirtualDevice(0x1106) { Mask = 0x0012 };
        new byte[] { 0xFA, 0x12, 0x34, 0x21 }.CopyTo(old.Memory, 260);
        old.Memory[273] = 0x20;
        new byte[] { 3, 0x11, 0x06, 0x08, 1, 0x08, 2 }.CopyTo(old.Memory, 278);
        new byte[] { 2, 1, 0, 2, 4 }.CopyTo(old.Memory, 0x120);
        return new() { Devices = { b, old } };
    }

    [Fact]
    public async Task A_device_tells_what_it_is()
    {
        await using var link = new VirtualLink(House());
        async Task<string> Report(ushort address)
        {
            await using var d = new BusDevice(link, address);
            var r = await DeviceReader.Report(XElement.Parse(Masks), d, true, null, null, Cancel);
            return string.Join("\n", [.. r.Facts.Select(f => $"{f.Name}: {f.Value}"), .. r.Groups!.Select(g => $"{g.Object}: {string.Join(" ", g.Addresses.Select(KnxAddress.Group))}")]).ReplaceLineEndings("\n");
        }
        Assert.Equal("""
            Mask version: 07B0 (System B)
            Manufacturer: Test maker (00FA)
            Serial number: 00FA:01020304
            Order number: SW-2.16
            Application program: M-00FA, 0001 V1.0
            Application: Loaded
            1: 1/0/1 1/0/2
            7: 1/1/5
            """.ReplaceLineEndings("\n"), await Report(0x1105));
        Assert.Equal("""
            Mask version: 0012 (1.2)
            Application program: M-00FA, 1234 V2.1
            0: 1/0/1
            4: 1/0/2
            """.ReplaceLineEndings("\n"), await Report(0x1106));
    }

    /// <summary>A device has only the numbers of its program. The project knows how it is called.</summary>
    [Fact]
    public async Task A_program_has_its_name_from_the_project()
    {
        var project = Sample.Open().File;
        await using var link = new VirtualLink(House());
        await using var d = new BusDevice(link, 0x1105);
        Assert.Equal("Switch 2-fold (M-00FA, 0001 V1.0)", (await DeviceReader.Report(project, d, false, null, Cancel)).Facts.Single(f => f.Name == "Application program").Value);
        // To know it again needs only these.
        Assert.Equal(["Mask version: 07B0 (7.B0)", "Manufacturer: Test maker (00FA)", "Serial number: 00FA:01020304", "Application program: Switch 2-fold (M-00FA, 0001 V1.0)"],
            (await DeviceReader.Identity(project, d, 0x07B0, Cancel)).Facts.Select(f => $"{f.Name}: {f.Value}"));
        Assert.Null(project.NameOfProgram(0xFA, 1, 0x11));
    }

    // ------------------------------------------------------------ in a session

    private static Task Until(Func<bool> what, string why) => Until(what, () => why);

    /// <param name="why">Is asked at the end, so it tells what there was then.</param>
    private static async Task Until(Func<bool> what, Func<string> why)
    {
        for (var time = Stopwatch.StartNew(); !what(); await Task.Delay(5)) if (time.Elapsed > TimeSpan.FromSeconds(10)) Assert.Fail(why());
    }

    [Fact]
    public async Task All_in_a_session_have_one_connection_to_the_bus()
    {
        var bus = House();
        using var at = new VirtualInterface(bus);
        var store = new SessionStore(Path.Combine(_folder, "sessions"));
        using var server = new SessionServer(store, "house");
        using var a = SessionClient.Begin(store, "house", Sample.Open().File, "Anna", "window", _ => { });
        using var b = SessionClient.Attach(store, "house", "Boris", "console", _ => { });
        a.Bus.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        await Until(() => a.Bus.Info.IsOn && b.Bus.Info.IsOn, $"{a.Bus.Info}");
        Assert.Equal(("Lab", (ushort)0x11FA, "Anna"), (b.Bus.Info.Way!.Name, b.Bus.Info.Address, b.Bus.Info.By));

        // Everyone hears what one of them asks, and who it was.
        Assert.Equal([1], (await b.Bus.Link!.ReadGroup(0x0801, cancel: Cancel))!.Value!);
        await Until(() => a.Bus.Last.Count >= 2, "The telegrams have not come.");
        Assert.Equal(["Boris: 1.1.250 → 1/0/1 Read", ": 1.1.5 → 1/0/1 Response 01"], a.Bus.Last.Take(2).Select(h => $"{h.Telegram.Who}: {h.Telegram}"));

        // Everyone can write.
        Assert.True(await a.Bus.Link!.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [0], true), Cancel));
        Assert.Equal([0], bus.Devices[0].Groups[0x0801]);
        Assert.True(await b.Bus.Link!.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [1], true), Cancel));
        Assert.Equal([1], bus.Devices[0].Groups[0x0801]);

        // One talks to a device at a time.
        await using (var one = new BusDevice(a.Bus.Link!, 0x1105))
        {
            Assert.Equal(0x07B0, await one.Descriptor(Cancel));
            await using var other = new BusDevice(b.Bus.Link!, 0x1105);
            Assert.Contains("1.1.5 is in use by Anna", (await Assert.ThrowsAsync<NotSentException>(() => other.Descriptor(Cancel))).Message);
            await using var third = new BusDevice(b.Bus.Link!, 0x1106);
            Assert.Equal(0x0012, await third.Descriptor(Cancel));
            // Who only wants to know whether it is there waits for that, and does not take its address for a free one.
            var ping = b.Bus.Link!.Ping(0x1105, Cancel);
            await Task.Delay(150, Cancel);
            Assert.False(ping.IsCompleted);
            await one.Close();
            Assert.Equal((int?)0x07B0, (await ping)!.Mask);
        }
        await using (var other = new BusDevice(b.Bus.Link!, 0x1105)) Assert.Equal(0x07B0, await other.Descriptor(Cancel));

        // A device that starts again has forgotten who has talked to it, and nobody has to wait for that.
        using (await a.Bus.Begin(BusDeed.Reset, "Restart 1.1.5", [0x1105], Cancel))
        {
            await Until(() => b.Bus.Work != null, "Nobody says who works with devices.");
            await using var one = new BusDevice(a.Bus.Link!, 0x1105);
            await one.Descriptor(Cancel);
            await one.Restart(Cancel);
        }
        await Until(() => b.Bus.Work == null, "It is not over.");
        await using (var other = new BusDevice(b.Bus.Link!, 0x1105)) Assert.Equal(0x07B0, await other.Descriptor(Cancel));
        // Nobody is there, so nobody talks to it.
        Assert.Null(await a.Bus.Link!.Ping(0x1163, Cancel));
        await using (var none = new BusDevice(b.Bus.Link!, 0x1163)) await Assert.ThrowsAsync<SilentException>(() => none.Descriptor(Cancel));

        // It goes on when nobody looks, and who comes later sees what was.
        var count = a.Bus.Last.Count;
        a.Dispose();
        b.Dispose();
        Assert.False(a.Bus.Info.IsOn);
        await at.Tell(Telegram.ToGroup(Service.GroupValueWrite, 0x0803, [5]).ToFrame(Telegram.Indication));
        await Task.Delay(100, Cancel);
        using var c = SessionClient.Attach(store, "house", "Clara", "window", _ => { });
        await Until(() => c.Bus.Info.IsOn && c.Bus.Last.Count > count, "What was before is not there.");
        Assert.Equal("0.0.0 → 1/0/3 Write 05", $"{c.Bus.Last[^1].Telegram}");

        // When the interface goes, everyone hears of it.
        await at.Throw();
        await Until(() => c.Bus.Info.State == BusState.Lost, $"{c.Bus.Info}");
        Assert.Null(c.Bus.Link);
        Assert.NotNull(c.Bus.Info.Error);
        c.Bus.Close();
        await Until(() => c.Bus.Info.State == BusState.Off, $"{c.Bus.Info}");
    }

    [Fact]
    public async Task In_a_session_one_works_with_devices_at_a_time()
    {
        var store = new SessionStore(Path.Combine(_folder, "sessions"));
        using var server = new SessionServer(store, "house");
        using var a = SessionClient.Begin(store, "house", Sample.Open().File, "Anna", "window", _ => { });
        using var b = SessionClient.Attach(store, "house", "Boris", "console", _ => { });
        var changes = 0;
        b.Bus.WorkChanged += () => Interlocked.Increment(ref changes);

        var turn = await a.Bus.Begin(BusDeed.Load, "Download 1.1.5", Cancel);
        await Until(() => b.Bus.Work != null, "Boris does not know of it.");
        Assert.Equal(new BusWork("Anna", "Download 1.1.5"), b.Bus.Work);
        Assert.Contains("Devices are in use by Anna: Download 1.1.5", (await Assert.ThrowsAsync<BusException>(() => b.Bus.Begin(BusDeed.Load, "Unload 1.1.5", Cancel))).Message);
        // Not twice for the same person either: these may be two programs of the same kind.
        await Assert.ThrowsAsync<BusException>(() => a.Bus.Begin(BusDeed.Load, "Unload 1.1.6", Cancel));
        // Who comes later knows it too.
        using (var c = SessionClient.Attach(store, "house", "Clara", "window", _ => { })) await Until(() => c.Bus.Work?.Who == "Anna", "Clara does not know of it.");

        turn.Dispose();
        await Until(() => b.Bus.Work == null, "It has not ended.");
        Assert.Equal(2, changes);
        // To end it twice does not end what another one does.
        using (await b.Bus.Begin(BusDeed.Load, "Unload 1.1.5", Cancel))
        {
            turn.Dispose();
            await Assert.ThrowsAsync<BusException>(() => a.Bus.Begin(BusDeed.Load, "Download 1.1.5", Cancel));
        }

        // Whoever is gone does not keep the devices.
        _ = await b.Bus.Begin(BusDeed.Load, "Download 1.1.6", Cancel);
        b.Dispose();
        await Until(() => a.Bus.Work == null, "The devices are still those of Boris.");
        (await a.Bus.Begin(BusDeed.Load, "Download 1.1.5", Cancel)).Dispose();
        await Assert.ThrowsAnyAsync<IOException>(() => b.Bus.Begin(BusDeed.Load, "Download 1.1.5", Cancel));
    }

    [Fact]
    public async Task Without_a_session_too_one_works_with_devices_at_a_time()
    {
        await using var station = new BusStation { Who = "Anna" };
        using (await station.Begin(BusDeed.Load, "Download 1.1.5", Cancel))
            Assert.Contains("Devices are in use by Anna", (await Assert.ThrowsAsync<BusException>(() => station.Begin(BusDeed.Load, "Unload 1.1.5", Cancel))).Message);
        Assert.Null(station.Work);
        (await station.Begin(BusDeed.Load, "Unload 1.1.5", Cancel)).Dispose();
    }

    [Fact]
    public async Task A_connection_that_is_lost_at_once_says_so_too()
    {
        using var at = new VirtualInterface(House());
        await using var station = new BusStation();
        // On a busy computer news is told late: by then the connection may be another one already.
        using var late = new ManualResetEventSlim();
        station.Changed += i => { if (i.State == BusState.Connecting) late.Wait(TimeSpan.FromSeconds(20)); };
        station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        await Until(() => station.Info.IsOn, () => $"{station.Info}");
        var first = station.Link!;
        var lost = false;
        first.Lost += _ => lost = true;
        await at.Throw();
        // For a moment there is no link any more, and the state does not say so yet.
        await Until(() => station.Link is { } now && now != first && station.Info.IsOn, () => $"{station.Info}");
        late.Set();
        await Until(() => lost, "Who waits for an answer over the first one was never told.");
        Assert.False(station.Link!.IsLost);
        Assert.NotNull(await station.Link!.ReadGroup(0x0801, cancel: Cancel));
    }

    [Fact]
    public async Task Who_only_listens_sends_nothing()
    {
        var bus = House();
        using var at = new VirtualInterface(bus);
        await using var station = new BusStation();
        // It is on before there is a connection.
        station.ListenOnly(true);
        station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        await Until(() => station.Info.IsOn, $"{station.Info}");
        Assert.True(station.Info is { ListensOnly: true, CanSend: false });

        var link = station.Link!;
        async Task Refused(Func<Task> what)
        {
            var e = await Assert.ThrowsAsync<BusException>(what);
            Assert.Contains("Listen only is on", e.Message);
            // Or it would be taken for a device that is not there.
            Assert.True(e.IsNoBus);
        }
        await Refused(() => link.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [0], true), Cancel));
        await Refused(() => link.ReadGroup(0x0801, cancel: Cancel));
        await Refused(() => link.Ping(0x1105, Cancel));
        await Refused(() => link.Programming(Cancel));
        Assert.Empty(bus.Said);

        // What others say is heard.
        await at.Tell(Telegram.ToGroup(Service.GroupValueWrite, 0x0803, [5]).ToFrame(Telegram.Indication));
        await Until(() => station.Last.Count == 1, "Nothing was heard.");

        // It stays when the connection is lost and made again, and when it is closed and opened by hand.
        await at.Throw();
        await Until(() => station.Link is { } again && again != link && station.Info.IsOn, () => $"{station.Info}");
        await Refused(() => station.Link!.ReadGroup(0x0801, cancel: Cancel));
        station.Close();
        Assert.True(station.Info.ListensOnly);
        await station.Closing;
        station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        await Until(() => station.Info.IsOn, () => $"{station.Info}");
        await Refused(() => station.Link!.ReadGroup(0x0801, cancel: Cancel));
        Assert.Empty(bus.Said);

        station.ListenOnly(false);
        Assert.True(station.Info.CanSend);
        Assert.NotNull(await station.Link!.ReadGroup(0x0801, cancel: Cancel));
        // A download is not cut off in the middle.
        using (await station.Begin(BusDeed.Load, "Download 1.1.5", Cancel))
        {
            Assert.Contains("Download 1.1.5", Assert.Throws<BusException>(() => station.ListenOnly(true)).Message);
            Assert.False(station.Info.ListensOnly);
        }
    }

    [Fact]
    public async Task In_a_session_all_only_listen_when_one_of_them_wants_it()
    {
        var bus = House();
        using var at = new VirtualInterface(bus);
        var store = new SessionStore(Path.Combine(_folder, "sessions"));
        using var server = new SessionServer(store, "house");
        using var a = SessionClient.Begin(store, "house", Sample.Open().File, "Anna", "window", _ => { });
        using var b = SessionClient.Attach(store, "house", "Boris", "console", _ => { });
        a.Bus.ListenOnly(true);
        a.Bus.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        await Until(() => a.Bus.Info.IsOn && b.Bus.Info.IsOn, () => $"{a.Bus.Info}");
        foreach (var one in new[] { a, b })
        {
            Assert.True(one.Bus.Info is { ListensOnly: true, CanSend: false });
            Assert.True((await Assert.ThrowsAsync<BusException>(() => one.Bus.Link!.ReadGroup(0x0801, cancel: Cancel))).IsNoBus);
        }
        // To want it once more is nothing new, whoever works with devices.
        using (await a.Bus.Begin(BusDeed.Load, "Download 1.1.5", Cancel))
        {
            await Until(() => b.Bus.Work != null, "Boris does not know of it.");
            b.Bus.ListenOnly(true);
            // With this answer the wish has arrived too. Anna speaks over another line, which could be faster.
            Assert.Contains("Devices are in use by Anna", (await Assert.ThrowsAsync<BusException>(() => b.Bus.Begin(BusDeed.Load, "Download 1.1.6", Cancel))).Message);
        }
        // The last wish counts, also when it comes before the answer to the one before.
        a.Bus.ListenOnly(false); a.Bus.ListenOnly(true); a.Bus.ListenOnly(false);
        await Until(() => !a.Bus.Info.ListensOnly && !b.Bus.Info.ListensOnly, () => $"{a.Bus.Info} {b.Bus.Info}");
        await Task.Delay(100, Cancel);
        Assert.False(a.Bus.Info.ListensOnly);
        b.Bus.ListenOnly(true);
        await Until(() => a.Bus.Info.ListensOnly && b.Bus.Info.ListensOnly, () => $"{a.Bus.Info} {b.Bus.Info}");
        // Who comes later is told too.
        using (var c = SessionClient.Attach(store, "house", "Clara", "window", _ => { })) await Until(() => c.Bus.Info is { IsOn: true, ListensOnly: true }, "Clara does not know of it.");
        Assert.Empty(bus.Said);

        b.Bus.ListenOnly(false);
        await Until(() => a.Bus.Info.CanSend && b.Bus.Info.CanSend, () => $"{a.Bus.Info}");
        Assert.NotNull(await a.Bus.Link!.ReadGroup(0x0801, cancel: Cancel));

        using (await a.Bus.Begin(BusDeed.Load, "Download 1.1.5", Cancel))
        {
            await Until(() => b.Bus.Work != null, "Boris does not know of it.");
            Assert.Contains("Devices are in use by Anna", Assert.Throws<BusException>(() => b.Bus.ListenOnly(true)).Message);
        }
        Assert.True(a.Bus.Info.CanSend);
    }

    [Fact]
    public async Task A_connection_that_is_lost_is_made_again()
    {
        using var at = new VirtualInterface(House());
        await using var station = new BusStation();
        var states = new List<string>();
        station.Changed += i => { lock (states) states.Add($"{i.State}"); };
        station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port, Password = null });
        await Until(() => station.Info.IsOn, $"{station.Info}");
        var first = station.Link!;
        var lost = false;
        first.Lost += _ => lost = true;
        await at.Throw();
        await Until(() => lost && station.Link is { } now && now != first && station.Info.IsOn, () => $"Lost: {lost}. {string.Join(" ", states)}. {station.Info}");
        Assert.NotNull(await station.Link!.ReadGroup(0x0801, cancel: Cancel));
        station.Close();
        await Until(() => { lock (states) return states.Count == 5; }, string.Join(" ", states));
        Assert.Equal(["Connecting", "On", "Lost", "On", "Off"], states);
        Assert.Throws<BusException>(() => { _ = station.Send(Telegram.ToGroup(Service.GroupValueRead, 1), 0, Cancel); });
    }
}
