using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Scripting.Tests;

/// <summary>Scripts on a bus with two devices, which lies behind an interface in the network of this computer.</summary>
public sealed class BusTests : IAsyncLifetime
{
    private readonly Desk _desk = new();
    private readonly VirtualBus _bus = new();
    private readonly BusStation _station = new();
    private readonly VirtualInterface _interface;

    public BusTests()
    {
        var light = new VirtualDevice(0x1101).Empty(0, 0xFA, 1, 2, 3, 4);
        light.Groups[0x0001] = [1];
        _bus.Devices.AddRange([light, new VirtualDevice(0x1109).Empty(0, 0xFA, 9, 9, 9, 9)]);
        _interface = new(_bus);
    }

    public async ValueTask InitializeAsync()
    {
        _station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = _interface.Port });
        for (var i = 0; i < 200 && !_station.Info.IsOn; i++) await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.True(_station.Info.IsOn);
        _desk.Model.Project.Root.Host = new Host(_station);
    }

    public async ValueTask DisposeAsync()
    {
        await _station.DisposeAsync();
        _interface.Dispose();
        _desk.Dispose();
    }

    private ScriptResult Run(string code, BusAccess bus = BusAccess.Read, ScriptMode mode = ScriptMode.Apply, ScriptLimits? limits = null, CancellationToken cancel = default) =>
        _desk.Runner.Run(new(code) { Mode = mode, Bus = bus, Limits = limits ?? new(), Cancellation = cancel });
    private string? Value(string code, BusAccess bus = BusAccess.Read)
    {
        var r = Run(code, bus);
        Assert.True(r.IsOk, $"{r.Error}\n{r.Error?.Excerpt}");
        return r.Value;
    }
    private IEnumerable<Telegram> Written => _bus.Said.Where(t => t.Service == Service.GroupValueWrite);

    [Theory]
    [InlineData("bus.isConnected", "true")]
    [InlineData("bus.connection", "Lab")]
    [InlineData("bus.read('0/0/1')", "true")]
    [InlineData("bus.read(project.address('Kitchen'))", "true")]
    [InlineData("`${bus.ping('1.1.1').device}`", "1.1.1 Switch 2-fold")]
    [InlineData("bus.ping('1.1.9').device", null)]
    [InlineData("bus.scan(['1.1.1', '1.1.2', '1.1.9']).map(f => f.address)", "[\"1.1.1\", \"1.1.9\"]")]
    [InlineData("bus.findSerial('00FA:09090909')", "1.1.9")]
    [InlineData("bus.findSerial('00FA00000000')", null)]
    [InlineData("bus.programmingMode()", "[]")]
    [InlineData("bus.info('1.1.1').facts['Serial number']", "00FA:01020304")]
    [InlineData("bus.readProperty('1.1.1', 0, 11)", "00FA01020304")]
    [InlineData("bus.readMemory('1.1.1', 0x4000, 2).length", "4")]
    public void Reads(string code, string? value)
    {
        Assert.Equal(value, Value(code));
        Assert.Empty(_bus.Changes);
    }

    [Theory]
    [InlineData("bus.write('0/0/1', false)", "1 bit", new byte[] { 0 })]
    [InlineData("bus.write('0/0/1', 'on')", "1 bit", new byte[] { 1 })]
    [InlineData("bus.write('5/0/1', 21.5, '9.001')", "2 bytes", new byte[] { 0x0C, 0x33 })]
    public void Writes_values(string code, string _, byte[] bytes)
    {
        Value(code, BusAccess.Write);
        Assert.Equal(bytes, Assert.Single(Written).Value);
    }

    [Fact]
    public void Sends_nothing_in_a_trial()
    {
        var r = Run("bus.write('0/0/1', false); bus.restart('1.1.1'); bus.setProgrammingMode('1.1.1', true)", BusAccess.Write, ScriptMode.Trial, cancel: TestContext.Current.CancellationToken);
        Assert.True(r.IsOk, $"{r.Error}");
        Assert.Equal((0, 3), (r.ChangeCount, r.SentCount));
        Assert.Equal("send GroupAddress 0/0/1 Kitchen: Off", r.Changes[0].ToString());
        Assert.Empty(_bus.Changes);
    }

    private const string Several = "bus.write('0/0/1', false); bus.restart('1.1.1'); bus.setProgrammingMode('1.1.9', true)";

    [Fact]
    public void Tells_what_would_go_to_the_bus()
    {
        var all = Run(Several, BusAccess.Write, ScriptMode.Trial, cancel: TestContext.Current.CancellationToken).ToBus;
        Assert.Equal([(BusDeed.Write, "0/0/1 Kitchen: Off"), (BusDeed.Reset, "1.1.1 Switch 2-fold: restart"), (BusDeed.Reset, "1.1.9: programming mode on")], all.Select(w => (w.Deed, $"{w.Part}")));
        Assert.Equal([0], all[0].Part.Value);
    }

    /// <summary>Runs a script that has to ask before it changes something on the bus.</summary>
    private (ScriptResult Result, IReadOnlyList<string> Asked) Asking(string code, Func<string, bool> may, params IReadOnlyList<BusWish> allowed)
    {
        var station = new AskingStation(_station, may);
        _desk.Model.Project.Root.Host = new Host(station);
        return (_desk.Runner.Run(new(code) { Mode = ScriptMode.Apply, Bus = BusAccess.Write, Asking = new(allowed), Cancellation = TestContext.Current.CancellationToken }), station.Asked);
    }

    [Fact]
    public void Asks_before_each_change_on_the_bus()
    {
        var (r, asked) = Asking($"bus.read('0/0/1'); {Several}", _ => true);
        Assert.True(r.IsOk, $"{r.Error}");
        Assert.Equal(["Send Off to 0/0/1 Kitchen", "Restart 1.1.1 Switch 2-fold", "Turn on programming mode of 1.1.9"], asked);
        Assert.Single(Written);
        Assert.Equal(1, _bus.Devices[0].Restarts);
    }

    [Fact]
    public void Sends_nothing_that_was_refused()
    {
        var (r, asked) = Asking(Several, what => !what.StartsWith("Restart"));
        Assert.Contains("Anna says no", r.Error?.Message);
        Assert.Equal(2, asked.Count);
        Assert.Single(Written);
        Assert.Equal(0, _bus.Devices[0].Restarts);
    }

    [Fact]
    public void What_was_allowed_before_is_good_for_one_time()
    {
        var before = Run(Several, BusAccess.Write, ScriptMode.Trial, cancel: TestContext.Current.CancellationToken).ToBus;
        Assert.Empty(Asking(Several, _ => false, before).Asked);
        // Another value is something else, and so is the same once more.
        Assert.Equal(["Send On to 0/0/1 Kitchen"], Asking("bus.write('0/0/1', true)", _ => false, before).Asked);
        Assert.Equal(["Send Off to 0/0/1 Kitchen"], Asking("bus.write('0/0/1', false); bus.write('0/0/1', false)", _ => false, before).Asked);
    }

    [Theory]
    [InlineData("bus.read('0/0/1')", BusAccess.None, "has no access to the bus")]
    [InlineData("bus.write('0/0/1', true)", BusAccess.Read, "has read-only access to the bus")]
    [InlineData("bus.restart('1.1.1')", BusAccess.Read, "has read-only access to the bus")]
    [InlineData("bus.write('0/0/1', 'blue')", BusAccess.Write, "The value must be Off or On")]
    [InlineData("bus.write('5/0/1', 300)", BusAccess.Write, "Specify the data type")]
    [InlineData("bus.info('1.1.7')", BusAccess.Read, "1.1.7")]
    [InlineData("bus.scan('1.1.1')", BusAccess.Read, "is not a valid line address")]
    [InlineData("bus.findSerial('12')", BusAccess.Read, "is not a valid serial number")]
    [InlineData("wait(-1)", BusAccess.None, "between 0 and 3600")]
    public void Refuses(string code, BusAccess bus, string message)
    {
        Assert.Contains(message, Run(code, bus, cancel: TestContext.Current.CancellationToken).Error?.Message);
        Assert.Empty(_bus.Changes);
    }

    [Fact]
    public void Switches_the_programming_mode_and_restarts()
    {
        Assert.Equal("[\"1.1.9\"]", Value("bus.setProgrammingMode('1.1.9', true); bus.programmingMode()", BusAccess.Write));
        Value("bus.restart('1.1.9')", BusAccess.Write);
        Assert.Equal(1, _bus.Devices[1].Restarts);
    }

    /// <summary>The project has a key for it that was not loaded yet, and it answers only without one.</summary>
    [Fact]
    public void Reaches_a_device_that_has_not_got_its_key_yet()
    {
        _station.Security.SetToolKey(0x1109, new byte[16]);
        Assert.Equal("00FA:09090909", Value("bus.info('1.1.9').facts['Serial number']"));
        Assert.Equal("[\"1.1.9\"]", Value("bus.setProgrammingMode('1.1.9', true); bus.programmingMode()", BusAccess.Write));
        Value("bus.restart('1.1.9')", BusAccess.Write);
        Assert.Equal(1, _bus.Devices[1].Restarts);
    }

    /// <summary>All that a script changes is one step, and that is not over yet when it asks the device. What is only tried leaves nothing behind.</summary>
    [Fact]
    public async Task A_device_is_asked_with_its_key_right_after_it_has_got_another_address()
    {
        var (path, key, cancel) = (Path.Combine(_desk.Folder, "house.knxproj"), new byte[16], TestContext.Current.CancellationToken);
        var file = _desk.Model.File;
        file.Data.Descendants(file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2")
            .Add(new System.Xml.Linq.XElement(file.Ns + "Security", new System.Xml.Linq.XAttribute("ToolKey", Convert.ToBase64String(key))));
        file.Save(path);
        _bus.Devices.Add(new VirtualDevice(0x1108) { ToolKey = key }.Empty(0, 0xFA, 8, 8, 8, 8));
        // Secured telegrams are long.
        using var at = new VirtualInterface(_bus) { MaxApdu = 55 };
        await using var station = new BusStation();
        station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        for (var i = 0; i < 200 && !station.Info.IsOn; i++) await Task.Delay(20, cancel);
        using var project = OpenProject.Open(path, bus: station);
        string Known() => string.Join(", ", new ushort[] { 0x1102, 0x1108 }.Where(a => station.Security.ToolKey(a) != null).Select(KnxAddress.Individual));
        foreach (var mode in new[] { ScriptMode.Trial, ScriptMode.Apply })
        {
            Assert.Equal("1.1.2", Known());
            var r = await project.Run(new("project.device('1.1.2').number = 8; bus.info('1.1.8').facts['Serial number']") { Mode = mode, Bus = BusAccess.Read, Cancellation = cancel });
            Assert.Equal((null, "00FA:08080808"), (r.Error, r.Value));
        }
        Assert.Equal("1.1.8", Known());
    }

    [Fact]
    public void Samples_ask_the_devices()
    {
        string? Sample(string name, params (string Name, object? Value)[] with)
        {
            var r = _desk.Runner.Run(new(_desk.Library.Find(name)!.Code) { Bus = BusAccess.Read, Parameters = with.ToDictionary(p => p.Name, p => p.Value) });
            Assert.True(r.IsOk, $"{r.Error}\n{r.Error?.Excerpt}");
            return $"{r.Value} {string.Join(' ', r.Lines.Where(l => l.Kind == LineKind.Warning).Select(l => l.Text))}".Trim();
        }
        // It comes first: the last telegram of a sample may still be on its way to those who listen when the next one begins.
        Assert.Equal("No telegrams received.", Sample("bus-traffic", ("seconds", 0.2)));
        Assert.Equal("Responding: 1, not responding: 1, not in the project: 0. 1.1.2 Two channels does not respond.", Sample("bus-line-check"));
        Assert.Equal("1 of 2 group addresses responded.", Sample("bus-values", ("group", "0/0")));
        Assert.Contains("1.1.2 Two channels", Sample("bus-device-report"));
        Assert.Empty(_bus.Changes);
    }

    /// <summary>Somebody who presses a switch each 50 ms.</summary>
    private async Task Talk(CancellationToken cancel)
    {
        for (byte n = 0; !cancel.IsCancellationRequested; n++)
        {
            await _interface.Tell(new Telegram { Source = 0x1101, Destination = 0x0001, IsGroup = true, Content = [0, (byte)(0x80 | n & 1)] }.ToFrame(Telegram.Indication));
            await Task.Delay(50, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Listens()
    {
        using var over = new CancellationTokenSource();
        var talk = Talk(over.Token);
        try
        {
            Assert.Equal("[2, \"write\", \"1.1.1 Switch 2-fold\", \"Kitchen\", \"boolean\"]",
                Value("let n = 0; const all = bus.listen(20, t => ++n < 2); const t = all[0]; [all.length, t.kind, `${t.device}`, t.address.name, typeof t.value]"));
            Assert.Equal("0/0/1", Value("bus.waitFor('0/0/1', 20).destination"));
            Assert.Null(Value("bus.waitFor('7/7/7', 0.2)"));
            Assert.Equal("true", Value("bus.history(2).length === 2"));
        }
        finally { over.Cancel(); await talk; }
    }

    [Fact]
    public void Waiting_is_not_counted_and_can_be_stopped()
    {
        // The first script waits for the engine too, and on a busy computer that takes longer than all the rest.
        Assert.True(Run("wait(0.01)", BusAccess.None, cancel: TestContext.Current.CancellationToken).IsOk);
        var limits = new ScriptLimits { Time = TimeSpan.FromSeconds(1), Waiting = TimeSpan.FromSeconds(2) };
        Assert.True(Run("wait(1.2)", BusAccess.None, limits: limits, cancel: TestContext.Current.CancellationToken).IsOk);
        Assert.Equal(ScriptErrorKind.Limit, Run("wait(5)", BusAccess.None, limits: limits, cancel: TestContext.Current.CancellationToken).Error?.Kind);
        using var stop = new CancellationTokenSource(200);
        Assert.Equal(ScriptErrorKind.Stopped, Run("bus.listen(20)", cancel: stop.Token).Error?.Kind);
    }

    /// <summary>The connection as somebody has it who must ask Anna.</summary>
    private sealed class AskingStation(BusStation bus, Func<string, bool> may) : IBusStation
    {
        public List<string> Asked { get; } = [];
        public Task Ask(BusDeed deed, string what, IReadOnlyList<BusPart>? parts, string? note, Action? isAsked, CancellationToken cancel)
        {
            Asked.Add(what);
            Assert.Single(parts!);
            return may(what) ? Task.CompletedTask : throw new BusException("Anna says no.");
        }

        public BusInfo Info => bus.Info;
        public BusLink? Link => bus.Link;
        public SecurityRing Security => bus.Security;
        public IReadOnlyList<Heard> Last => bus.Last;
        public BusWork? Work => bus.Work;
        public event Action<BusInfo>? Changed { add => bus.Changed += value; remove => bus.Changed -= value; }
        public event Action<Heard>? Heard { add => bus.Heard += value; remove => bus.Heard -= value; }
        public event Action? WorkChanged { add => bus.WorkChanged += value; remove => bus.WorkChanged -= value; }
        public void Open(BusWay way) => bus.Open(way);
        public void Close() => bus.Close();
        public void ListenOnly(bool on) => bus.ListenOnly(on);
        public Task<IDisposable> Begin(BusDeed deed, string what, IReadOnlyList<ushort> devices, CancellationToken cancel) => bus.Begin(deed, what, devices, cancel);
    }

}

/// <summary>What a project finds around it: a connection to the bus, and the catalog of the program.</summary>
internal sealed class Host(IBusStation? bus, IReadOnlyList<CatalogEntry>? library = null) : IHost
{
    public IBusStation? Bus => bus;
    public bool Navigate(DomObject to) => false;
    public void Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from, Action<OnlineOperationState, string?> state, Action<uint> percent) { }
    public void CancelOperations() { }
    public void ShowTelegrams(string path, bool isReused, bool isReplaced) { }
    public IEnumerable<Model> Others => [];
    public IReadOnlyList<CatalogEntry> Library => library ?? [];
    public Model Products(string file) => throw new NotSupportedException();
    public bool AddProducts(IReadOnlyList<string> files) => false;
}
