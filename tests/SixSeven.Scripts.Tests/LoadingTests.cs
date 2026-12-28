using System.Diagnostics;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core.Sessions;

namespace SixSeven.Scripts.Tests;

/// <summary>Devices that an agent looks for, compares, loads and resets. All of them are virtual ones. What it may do of that is in PermissionTests.</summary>
public sealed class LoadingTests : IDisposable
{
    private readonly House _house = new();
    private readonly VirtualBus _bus = new();
    private readonly VirtualDevice _two = new VirtualDevice(0x1102).Empty(0, 0xFA, 1, 2, 3, 4);
    private readonly VirtualInterface _way;

    public LoadingTests()
    {
        _bus.Devices.Add(_two);
        _way = new(_bus);
    }
    public void Dispose() { _house.Dispose(); _way.Dispose(); }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private async Task<Agent> Start()
    {
        await _house.Connect(_way);
        return await _house.Invite(AgentLevel.Full);
    }

    private static object For(string device, string? what = null) => new { devices = new[] { device }, what };
    private static Task<string> Try(Agent a, string device, string? what = null, string? from = null) => a.Do("change_devices", new { devices = new[] { device }, what, @try = true, from_address = from });
    private static Task<string> Stopped(Agent a, string device, string? what = null) => a.Fail("change_devices", new { devices = new[] { device }, what, @try = true });
    private static Task<string> Load(Agent a, string device, string? what = null) => a.Do("change_devices", For(device, what));
    private static Task<string> Compare(Agent a, string device) => a.Do("ask_devices", new { what = "compare", devices = new[] { device } });
    /// <summary>Something that goes on by itself, because the tool does not wait for it.</summary>
    private static async Task<string> Begin(Agent a, string device, string? what = null)
    {
        a.Projects.Patience = TimeSpan.FromMilliseconds(1);
        try { return await Load(a, device, what); } finally { a.Projects.Patience = TimeSpan.FromSeconds(30); }
    }

    /// <summary>The project gets a key for 1.1.2. The device has not got it yet, and answers only without one.</summary>
    private async Task<Agent> StartWithKey(AgentLevel? level = null)
    {
        await _house.Connect(_way);
        var file = _house.Anna.File;
        file.Data.Descendants(file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2")
            .Add(new System.Xml.Linq.XElement(file.Ns + "Security", new System.Xml.Linq.XAttribute("ToolKey", Convert.ToBase64String(new byte[16]))));
        // The copy that the agent gets has it already.
        Assert.True(_house.Anna.Arrive(TimeSpan.FromSeconds(10)));
        return await _house.Invite(level ?? AgentLevel.Full);
    }

    [Fact]
    public async Task Reaches_a_device_that_has_not_got_its_key_yet()
    {
        await using var a = await StartWithKey();
        Assert.Contains("Serial number: 00FA:01020304", await a.Do("ask_devices", For("1.1.2", "info")));
        Assert.Equal("1.1.2: Device restarted.", await Load(a, "1.1.2", "restart"));
        Assert.Equal(1, _two.Restarts);
    }

    /// <summary>The project gets the key while the agent is there, and later the agent gives the device another address.</summary>
    [Fact]
    public async Task Asks_with_the_keys_that_the_project_has_now()
    {
        // Secured telegrams are long.
        _way.MaxApdu = 55;
        await using var a = await Start();
        var (file, key) = (_house.Anna.File, new byte[16]);
        file.History.Do("Secure", () => file.Data.Descendants(file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2")
            .Add(new System.Xml.Linq.XElement(file.Ns + "Security", new System.Xml.Linq.XAttribute("ToolKey", Convert.ToBase64String(key)))));
        Assert.Contains("Anna: Secure", await a.Do("changes", new { wait_seconds = 30 }));
        _two.ToolKey = key;
        Assert.Contains("Serial number: 00FA:01020304", await a.Do("ask_devices", For("1.1.2", "info")));

        await a.Apply("project.device('1.1.2').number = 3");
        _bus.Devices.Add(new VirtualDevice(0x1103) { ToolKey = key }.Empty(0, 0xFA, 1, 2, 3, 5));
        Assert.Contains("Serial number: 00FA:01020305", await a.Do("ask_devices", For("1.1.3", "info")));
    }

    /// <summary>The project has its key at the new address, and the device is still at the old one.</summary>
    [Fact]
    public async Task Gives_a_secured_device_the_address_that_it_has_in_the_project()
    {
        _way.MaxApdu = 55;
        await using var a = await StartWithKey();
        _two.ToolKey = new byte[16];
        await a.Apply("project.device('1.1.2').number = 3");
        Assert.Contains("answers, mask version 07B0", await Try(a, "1.1.3", "overwrite", "1.1.2"));
        Assert.Equal(0x1102, _two.Address);
        await a.Do("change_devices", new { devices = new[] { "1.1.3" }, what = "overwrite", from_address = "1.1.2" });
        Assert.Equal(0x1103, _two.Address);
    }

    /// <summary>What goes to a secured device is protected. So it is asked nothing before somebody has allowed that, not even whether it is there.</summary>
    [Fact]
    public async Task Loads_a_secured_device_when_the_user_allows_it()
    {
        _way.MaxApdu = 55;
        await using var a = await StartWithKey(AgentLevel.ProjectAndBus);
        _two.ToolKey = new byte[16];
        await a.Apply("project.device('1.1.2').number = 3");
        const string note = "Its telegrams are encrypted, so the device is checked only when the download starts.";
        var plan = await Try(a, "1.1.3", "overwrite", "1.1.2");
        Assert.Contains("; not checked yet\n", plan);
        Assert.Contains($"\n  Warning: {note}", plan);
        Assert.DoesNotContain(_bus.All, t => t.Destination == 0x1102 && t.Service == Service.Secure);
        var load = a.Do("change_devices", new { devices = new[] { "1.1.3" }, what = "overwrite", from_address = "1.1.2" });
        // Whoever says yes has to know that nobody has looked yet.
        Assert.Contains(note, (await _house.Answer("Load: ", true)).Note);
        var said = await load;
        Assert.StartsWith("1.1.3: ", said);
        Assert.Contains(note, said);
        Assert.Equal(0x1103, _two.Address);
    }

    /// <summary>The window tells its user the same.</summary>
    [Fact]
    public async Task Tells_what_was_never_tried_on_real_devices()
    {
        await using var a = await StartWithKey();
        var plan = await Try(a, "1.1.2", "program");
        Assert.Contains("answers, mask version 07B0", plan);
        Assert.Contains("\n  Warning: Loading of KNX Data Secure devices was tested with virtual devices only.", plan);
        Assert.Empty(_bus.Changes);
    }

    [Fact]
    public async Task Loads_what_has_changed()
    {
        await using var a = await Start();
        var plan = await Try(a, "1.1.2", "program");
        Assert.Contains("This would be done, in this order. Nothing was written yet.\n1.1.2 Two channels – program: application, parameters, group addresses; answers, mask version 07B0", plan);
        // To try is to write nothing. All of a usual device was loaded in the lab, so there is nothing to warn of.
        Assert.Empty(_bus.Changes);
        Assert.DoesNotContain("Warning", plan);
        var done = await Load(a, "1.1.2", "program");
        Assert.StartsWith("1.1.2: Loaded.", done);
        Assert.DoesNotContain("Warning", done);
        Assert.EndsWith("What is loaded is noted in the project, and save_project keeps that.", done);
        Assert.Equal("0205", Convert.ToHexString(_two.Loaded(4, 2)));

        await a.Apply("project.device('1.1.2').set('delay', 9)");
        Assert.Contains("\n  parameters, ", await Compare(a, "1.1.2"));
        Assert.Contains(": the project has \"9\", the device \"5\"", await Compare(a, "1.1.2"));
        plan = await Try(a, "1.1.2");
        Assert.Contains("1.1.2 Two channels – partial: ", plan);
        Assert.Contains("Changed: the parameters are other ones than those loaded last", plan);
        await Load(a, "1.1.2");
        Assert.Equal("0209", Convert.ToHexString(_two.Loaded(4, 2)));
        Assert.Equal("The same as in the project: 1.1.2", await Compare(a, "1.1.2"));
        plan = await Try(a, "1.1.2");
        Assert.Contains("1.1.2 Two channels – partial: no changes; answers", plan);
        Assert.Contains("Nothing has changed since the last download, so nothing will be written.", plan);
        Assert.StartsWith("1.1.2: Nothing has changed since the last download.", await Load(a, "1.1.2"));
        // Loading is nothing that undo takes back: only the change of the parameter is. The device keeps what it has, so it is not up to date any more.
        await a.Do("undo");
        Assert.Contains("the parameters are other ones", await Try(a, "1.1.2"));
        Assert.Equal("There is no step of yours to take back.", await a.Do("undo"));
    }

    [Fact]
    public async Task Says_all_that_stands_against_it()
    {
        await using var a = await Start();
        // 1.1.1 is not there, and has the interface's own address after that.
        Assert.Contains("STOPS IT: 1.1.1 does not answer. Check the connection, or load its address first with the task address.", await Stopped(a, "1.1.1", "parameters"));
        Assert.StartsWith("Nothing was done. Something stands against it for it.", await a.Fail("change_devices", For("1.1.1", "parameters")));
        Assert.Contains("programming button", await Try(a, "1.1.1", "address"));
        await a.Apply("project.device('1.1.1').number = 250");
        Assert.Contains("The interface itself has this address", await Stopped(a, "1.1.250"));

        Assert.Contains("There is no device 1.1.9 in the project", await a.Fail("change_devices", For("1.1.9")));
        Assert.Contains("There is no task \"everything\". There are partial, all, program, parameters, groups, address, address_by_serial, overwrite, unload, unload_all, restart, master_reset.", await a.Fail("change_devices", For("1.1.2", "everything")));
        Assert.Contains("The project has no devices with an address at 3.3.", await a.Fail("change_devices", For("3.3")));
        Assert.Contains("Give in from_address", await Stopped(a, "1.1.2", "overwrite"));
        Assert.Contains("is only for the task overwrite", await a.Fail("change_devices", new { devices = new[] { "1.1.2" }, from_address = "1.1.9" }));
        Assert.Contains("is the address of the interface itself. It is not touched.", await a.Fail("change_devices", For("1.1.250", "restart")));
        Assert.Empty(_bus.Changes);
    }

    [Fact]
    public async Task A_device_of_another_kind_is_not_loaded()
    {
        _bus.Devices.Clear();
        _bus.Devices.Add(new VirtualDevice(0x1102) { Mask = 0x0701 }.Empty(0, 0xFA, 1, 2, 3, 4));
        await using var a = await Start();
        Assert.Contains("STOPS IT: 1.1.2 has the mask version 0701, and its program in the project is for 07B0", await a.Fail("change_devices", For("1.1.2", "program")));
        Assert.Empty(_bus.Changes);
    }

    [Fact]
    public async Task Another_device_at_the_address_is_not_touched()
    {
        await using var a = await Start();
        await Load(a, "1.1.2", "program");
        // Somebody has put another one of the same kind there.
        _bus.Devices.Clear();
        _bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 9, 9, 9, 9));
        await a.Apply("project.device('1.1.2').set('delay', 9)");
        lock (_bus.All) _bus.All.Clear();
        Assert.Contains("The serial number of 1.1.2 does not match the project (00FA:09090909 instead of", await a.Fail("change_devices", For("1.1.2")));
        Assert.DoesNotContain(_bus.Changes, t => t.Service is Service.MemoryWrite or Service.PropertyValueWrite);
    }

    [Fact]
    public async Task Can_be_stopped_in_the_middle()
    {
        _two.Slowness = 700;
        await using var a = await Start();
        await Load(a, "1.1.2", "program");
        Assert.StartsWith("Job 2, Download application 1.1.2 Two channels, ", await Begin(a, "1.1.2", "program"));
        await a.Hear("Two channels – is at 1", () => a.Do("job"));
        // The next one waits for it.
        a.Projects.Patience = TimeSpan.FromMilliseconds(1);
        Assert.Contains("Job 3, Read 1.1.2, waits for the one before it.", await a.Do("ask_devices", new { what = "info", devices = new[] { "1.1.2" } }));
        a.Projects.Patience = TimeSpan.FromSeconds(30);
        Assert.StartsWith("It was stopped.", await a.Fail("job", new { id = 2, stop = "now" }));
        // The project knows that the program is not whole.
        Assert.Contains("Changed: the program was not loaded yet", await Try(a, "1.1.2", "program"));
        Assert.StartsWith("It was stopped.", await a.Fail("job", new { id = 2, stop = "now" }));
        _two.Slowness = 0;
        await Load(a, "1.1.2", "program");
        Assert.Contains("\"result\":\"Download application: Stopped\"", _house.Shop.Journal);
    }

    /// <summary>What is just being loaded is brought to its end, so that no device stays without a program.</summary>
    [Fact]
    public async Task Is_brought_to_its_end_when_the_agent_leaves()
    {
        _two.Slowness = 100;
        var a = await Start();
        await a.Do("describe_project");
        await Begin(a, "1.1.2", "program");
        await a.Hear("Two channels – is at 1", () => a.Do("job"));
        await a.DisposeAsync();
        Assert.Contains("\"result\":\"Download application: Loaded\"", _house.Shop.Journal);
        Assert.Equal(1, _two.Restarts);
        // The project has it too, and nobody works with devices any more.
        await _house.Until(() => (string?)_house.Anna.File.Find("P-0001-0_DI-2")!.Attribute("ApplicationProgramLoaded") is "1" or "true" && _house.Anna.Bus.Work == null);
        Assert.True(_house.Anna.Bus.Info.IsOn);
    }

    [Fact]
    public async Task Tells_how_far_it_is()
    {
        _two.Slowness = 700;
        await using var a = await Start();
        await Begin(a, "1.1.2", "program");
        var told = new List<string?>();
        await a.Client.CallToolAsync("job", new Dictionary<string, object?> { ["id"] = 1, ["wait_seconds"] = 20 }, new Told(told), cancellationToken: Cancel);
        lock (told) Assert.NotEmpty(told.Where(t => t?.Length > 0).Distinct());
        Assert.Contains("1.1.2: Loaded.", await a.Do("job", new { id = 1, wait_seconds = 20 }));
    }

    private sealed class Told(List<string?> all) : IProgress<ModelContextProtocol.ProgressNotificationValue>
    {
        public void Report(ModelContextProtocol.ProgressNotificationValue value) { lock (all) all.Add(value.Message); }
    }

    [Fact]
    public async Task Stops_at_the_first_that_fails()
    {
        var one = new VirtualDevice(0x1101) { IsBroken = true }.Empty(0, 0xFA, 5, 5, 5, 5);
        _bus.Devices.Add(one);
        await using var a = await Start();
        var said = await a.Fail("change_devices", For("1.1", "program"));
        Assert.StartsWith("1.1.1: ", said);
        Assert.Contains("The other one was not begun.\nfailed", said);
        Assert.EndsWith(": 1.1.1\nnot begun: 1.1.2", said);
        Assert.Equal(0, _two.Restarts);
    }

    /// <summary>Two agents, and Anna at her window. Whoever is first is not disturbed, and the others are told who it is.</summary>
    [Fact]
    public async Task Only_one_works_with_devices_at_a_time()
    {
        _two.Slowness = 700;
        await using var a = await Start();
        await using var b = await _house.Invite(AgentLevel.Full);
        await b.Do("describe_project");
        await Begin(a, "1.1.2", "program");
        await _house.Until(() => _house.Anna.Bus.Work != null);
        const string busy = "Devices are in use by Claude (Anna): Download application: 1.1.2 Two channels. Wait until this operation is finished.";
        Assert.Contains(busy, await b.Fail("change_devices", For("1.1.2", "program")));
        Assert.Contains(busy, await b.Fail("ask_devices", new { what = "info", devices = new[] { "1.1.2" } }));
        Assert.Contains(busy, await b.Do("connection"));
        Assert.Contains(busy, (await Assert.ThrowsAsync<BusException>(() => _house.Anna.Bus.Begin(BusDeed.Load, "Download 1.1.2", Cancel))).Message);
        Assert.Contains("1.1.2: Loaded.", await a.Do("job", new { id = 1, wait_seconds = 30 }));
        await _house.Until(() => _house.Anna.Bus.Work == null);
        (await _house.Anna.Bus.Begin(BusDeed.Load, "Download 1.1.2", Cancel)).Dispose();
    }

    [Fact]
    public async Task Unloads_and_resets_a_device()
    {
        await using var a = await Start();
        await Load(a, "1.1.2", "program");
        Assert.StartsWith("1.1.2: Application unloaded.", await Load(a, "1.1.2", "unload"));
        Assert.Contains("the program was not loaded yet", await Try(a, "1.1.2"));

        var restarts = _two.Restarts;
        Assert.Contains("This would be done. Nothing was sent yet.\n1.1.2 Two channels: restart", await Try(a, "1.1.2", "restart"));
        Assert.Equal("1.1.2: Device restarted.", await Load(a, "1.1.2", "restart"));
        Assert.Equal(restarts + 1, _two.Restarts);

        // Full access takes the questions away, and not this.
        Assert.Contains("Give its address in confirm too, \"1.1.2\", when the user really wants that.", await a.Fail("change_devices", For("1.1.2", "master_reset")));
        Assert.Contains("Give its address in confirm too", await a.Fail("change_devices", new { devices = new[] { "1.1.2" }, what = "master_reset", confirm = "1.1.3" }));
        Assert.Contains("A master reset is for one device in each call.", await a.Fail("change_devices", new { devices = new[] { "1.1" }, what = "master_reset", confirm = "1.1.2" }));
        Assert.Equal((restarts + 1, (0, 0)), (_two.Restarts, _two.LastReset));
        Assert.StartsWith("1.1.2: Reset to the ex-factory state", await a.Do("change_devices", new { devices = new[] { "1.1.2" }, what = "master_reset", confirm = "1.1.2" }));
        // A factory reset, and not only a confirmed restart, which is 1.
        Assert.Equal((2, 0), _two.LastReset);
        Assert.Contains("the program was not loaded yet", await Try(a, "1.1.2"));
        Assert.Contains("1.1.77 does not respond.", await a.Fail("change_devices", For("1.1.77", "restart")));
    }

    /// <summary>The program may be connected to another building, where other devices have the addresses of the project.</summary>
    [Fact]
    public async Task Another_device_than_that_of_the_project_is_not_reset()
    {
        await using var a = await Start();
        async Task<string> Refused(VirtualDevice there)
        {
            _bus.Devices.Clear();
            _bus.Devices.Add(there);
            var address = KnxAddress.Individual(there.Address);
            var said = await a.Fail("change_devices", new { devices = new[] { address }, what = "master_reset", confirm = address });
            Assert.Equal((0, 0), there.LastReset);
            return said;
        }
        const string user = "1.1.2 was not reset. Only the user can reset it anyway, with Master Reset in the menu Download.";
        Assert.Contains($"The device does not match the project: mask version 0012 instead of 07B0. {user}", await Refused(new VirtualDevice(0x1102) { Mask = 0x0012 }.Empty(0, 0x01, 9, 9, 9, 9)));
        // Most devices have the same mask, so that alone says little.
        Assert.Contains($"The serial number of the device is missing in the project, so it may be a different device. {user}", await Refused(new VirtualDevice(0x1102).Empty(0, 0xFA, 9, 9, 9, 9)));
        // The project gets the number with a download.
        _bus.Devices[0] = _two;
        await Load(a, "1.1.2", "program");
        Assert.Contains($"serial number 00FA:09090909 instead of 00FA:01020304. {user}", await Refused(new VirtualDevice(0x1102).Empty(0, 0xFA, 9, 9, 9, 9)));
        Assert.Contains($"The device does not report its serial number, so it may be a different device. {user}", await Refused(new VirtualDevice(0x1102)));
        Assert.Contains("There is no device 2.3.1 in the project.", await Refused(new VirtualDevice(0x2301).Empty(0, 0xFA, 7, 7, 7, 7)));
        Assert.Contains("The device does not report its serial number", _house.Shop.Journal);

        _bus.Devices[0] = _two;
        Assert.StartsWith("1.1.2: Reset to the ex-factory state", await a.Do("change_devices", new { devices = new[] { "1.1.2" }, what = "master_reset", confirm = "1.1.2" }));
        Assert.Equal((2, 0), _two.LastReset);
    }

    [Fact]
    public async Task Looks_which_devices_are_there()
    {
        _bus.Devices.Add(new VirtualDevice(0x1107).Empty(0, 0xFA, 7, 7, 7, 7));
        await _house.Connect(_way);
        // To look needs no more than that.
        await using var a = await _house.Invite(AgentLevel.ProjectAndBus);
        Assert.Equal("""
            2 devices answer at 9 addresses.
            In the project, 07B0 (7.B0): 1.1.2 Two channels
            NOT in the project, 07B0 (7.B0): 1.1.7
            In the project, but does not answer: 1.1.1 Switch 2-fold
            1.1.250 is the interface itself and was not asked.
            """.ReplaceLineEndings("\n"), await a.Do("ask_devices", new { what = "scan", devices = new[] { "1.1.1-1.1.8", "1.1.250" } }));
        Assert.Contains("Look at no more than 1024 in one go, which are 4 lines.", await a.Fail("ask_devices", new { what = "scan", devices = new[] { "1" } }));
        Assert.Contains("is no line and no address", await a.Fail("ask_devices", new { what = "scan", devices = new[] { "house" } }));
        Assert.Contains("It is scan, info, groups or compare.", await a.Fail("ask_devices", new { what = "look", devices = new[] { "1.1.2" } }));

        Assert.StartsWith("1.1.2 Two channels: ", await a.Do("ask_devices", new { what = "info", devices = new[] { "1.1.2" } }));
        Assert.Contains("1.1.1 does not answer. Check the connection and the address", await a.Fail("ask_devices", new { what = "info", devices = new[] { "1.1.1" } }));
        // One that says nothing does not stop the others, and one that the project does not have can be asked too.
        var said = await a.Do("ask_devices", new { what = "groups", devices = new[] { "1.1", "1.1.7" } });
        Assert.Contains("1.1.1 Switch 2-fold: does not respond\n1.1.2 Two channels: ", said);
        Assert.Contains("\n1.1.7 is not in the project: ", said);
        Assert.Contains("There is no device 1.1.7 in the project", await a.Fail("ask_devices", new { what = "compare", devices = new[] { "1.1.7" } }));
        Assert.Contains("1: Scan 1.1.1-1.1.8, 1.1.250 – is done", await a.Do("job"));
        Assert.Empty(_bus.Changes);
        Assert.Empty(_house.Anna.Questions);
    }

    /// <summary>What is in the devices of a line, in one call.</summary>
    [Fact]
    public async Task Compares_a_line()
    {
        _bus.Devices.Add(new VirtualDevice(0x1101).Empty(0, 0xFA, 5, 5, 5, 5));
        await using var a = await Start();
        await a.Do("change_devices", For("1.1", "program"));
        Assert.Equal("The same as in the project: 1.1.1, 1.1.2", await Compare(a, "1.1"));
        await a.Apply("project.device('1.1.2').set('delay', 9)");
        var said = await Compare(a, "1.1");
        Assert.StartsWith("The same as in the project: 1.1.1\n1.1.2 Two channels: ", said);
        Assert.Contains("the project has \"9\", the device \"5\"", said);
    }

    [Theory]
    // From 1.1: its own coupler, the one of the area, the other line of the area, another area, and a line there.
    [InlineData(1, 1, "1.1.0", 0)] [InlineData(1, 1, "1.0.0", 1)] [InlineData(1, 1, "1.2.0", 1)] [InlineData(1, 1, "2.0.0", 2)] [InlineData(1, 1, "2.1.0", 3)]
    // From the main line and from the backbone.
    [InlineData(1, 0, "1.1.0", 0)] [InlineData(1, 0, "1.0.0", 0)] [InlineData(1, 0, "2.0.0", 1)] [InlineData(0, 0, "1.0.0", 0)] [InlineData(0, 0, "1.1.0", 1)]
    public void The_nearest_coupler_is_the_first(int area, int line, string coupler, int far)
    {
        Assert.True(KnxAddress.TryIndividual(coupler, out var a));
        Assert.Equal(far, Loading.Distance((area, line), a));
    }

    [Fact]
    public async Task Couplers_come_before_the_devices_behind_them()
    {
        _bus.Devices.Add(new VirtualDevice(0x1101).Empty(0, 0xFA, 5, 5, 5, 5));
        _bus.Devices.Add(new VirtualDevice(0x1100).Empty(0, 0xFA, 6, 6, 6, 6));
        await using var a = await Start();
        await a.Apply("project.device('1.1.2').number = 0");
        var plan = await Try(a, "1.1", "program");
        Assert.True(plan.IndexOf("1.1.0 ", StringComparison.Ordinal) is > 0 and var first && first < plan.IndexOf("1.1.1 ", StringComparison.Ordinal), plan);
    }
}
