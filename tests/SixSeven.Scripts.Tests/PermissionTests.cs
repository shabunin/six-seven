using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core.Sessions;

namespace SixSeven.Scripts.Tests;

/// <summary>What the tools do at each level, and what the user is asked in the window before it. The process of the session decides that, and not this program: see LevelTests of the core.</summary>
public sealed class PermissionTests : IDisposable
{
    private const string NoBus = "You may not use the bus in this session.", Claude = "Claude (Anna)";
    private const string Rename = "project.device('1.1.2').name = 'After'", Name = "project.device('1.1.2').name";

    private readonly House _house = new();
    private readonly VirtualBus _bus = new();
    private readonly VirtualDevice _two = new VirtualDevice(0x1102).Empty(0, 0xFA, 1, 2, 3, 4);
    private readonly VirtualInterface _way;

    public PermissionTests()
    {
        _two.Groups[1] = [1];
        _bus.Devices.Add(_two);
        _way = new(_bus);
    }

    public void Dispose()
    {
        _house.Dispose();
        _way.Dispose();
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private SessionClient Anna => _house.Anna;
    private string? NameSeen => (string?)Anna.File.Find("P-0001-0_DI-2")!.Attribute("Name");

    /// <summary>All that can be set, also what has no name.</summary>
    public static TheoryData<Right, BusRight> All => [.. from p in Enum.GetValues<Right>() from b in Enum.GetValues<BusRight>() select (p, b)];

    /// <summary>A session that is connected, and an agent of Anna there.</summary>
    private async Task<Agent> Start(AgentLevel level)
    {
        await _house.Connect(_way);
        var a = await _house.Invite(level);
        await a.Do("describe_project");
        return a;
    }

    /// <summary>What has reached the bus since then.</summary>
    private List<Telegram> Changed(Func<Telegram, bool>? isIt = null) => [.. _bus.Changes.Where(isIt ?? (_ => true))];
    private void Forget() { lock (_bus.All) _bus.All.Clear(); }

    // ------------------------------------------------------------ each level and each kind of action

    [Theory, MemberData(nameof(All))]
    public async Task The_project_at_each_level(Right project, BusRight bus)
    {
        await using var a = await _house.Invite(new(project, bus));
        Assert.Contains($"Your level is “{new AgentLevel(project, bus).Name}”", await a.Do("describe_project"));
        var before = NameSeen;
        // To look and to try is always possible.
        Assert.Equal(before, await a.Look(Name));
        Assert.Contains("After", await a.Do("run_script", new { code = Rename }));
        var (said, isOk) = await a.Call("run_script", new { code = Rename, mode = "apply" });
        switch (project)
        {
            case Right.Look:
                Assert.False(isOk);
                Assert.Contains("Read-only access to this session: the project cannot be changed.", said);
                Assert.Contains("\nWith the mode try you still see what a script would change.", said);
                Assert.Contains("Read-only access to this session", await a.Fail("run_script", new { code = Rename, mode = "propose" }));
                Assert.Contains("Read-only access to this session", await a.Fail("undo"));
                break;
            case Right.Draft:
                Assert.True(isOk, said);
                await _house.Until(() => Anna.Drafts is [{ State: DraftState.Ready }]);
                break;
            default:
                await _house.Until(() => NameSeen == "After");
                Assert.Equal(Claude, Anna.Steps.Single().By);
                await a.Do("undo");
                await _house.Until(() => NameSeen == before);
                await a.Do("save_project");
                Assert.True(File.Exists(_house.Shop.Project));
                return;
        }
        Assert.Contains("The user saves the project", await a.Fail("save_project"));
        Assert.Contains("The user saves the project", await a.Fail("save_project", new { file = "mine" }));
        Assert.False(File.Exists(_house.Shop.PathOf("mine.knxproj")));
        _house.Anna.Pump();
        Assert.Equal((before, 0), (NameSeen, Anna.Steps.Count));
    }

    /// <summary>Something that a tool does on the bus, and what the user is asked about it.</summary>
    private sealed record Deed(string Tool, object With, string Question, Func<Telegram, bool> Does);

    private static readonly Deed[] Deeds =
    [
        new("run_script", new { code = "bus.write('0/0/1', true)", mode = "apply" }, "Write: script of the AI agent [0/0/1 ", t => t.Service == Service.GroupValueWrite),
        new("run_script", new { code = "bus.restart('1.1.2')", mode = "apply", about = "Wake it up" }, "Reset: Wake it up [1.1.2 Two channels: restart]", t => t.Service == Service.Restart),
        new("change_devices", new { devices = new[] { "1.1.2" }, what = "restart" }, "Reset: Restart 1.1.2 [1.1.2 Two channels: starts again]", t => t.Service == Service.Restart),
        new("change_devices", new { devices = new[] { "1.1.2" }, what = "program" }, "Load: Download application 1.1.2 Two channels [1.1.2 Two channels: the whole program with parameters and group addresses]", t => t.Service == Service.MemoryExtWrite || t.Service == Service.MemoryWrite || t.Service == Service.PropertyValueWrite),
        new("change_devices", new { devices = new[] { "1.1.2" }, what = "unload" }, "Reset: Unload application 1.1.2 Two channels [1.1.2 Two channels: loses its program]", t => t.Service == Service.PropertyValueWrite),
    ];

    [Theory, MemberData(nameof(All))]
    public async Task The_bus_at_each_level(Right project, BusRight bus)
    {
        await using var a = await Start(new(project, bus));
        var here = $"127.0.0.1:{_way.Port}";
        Assert.Contains("Connected over Attic", await a.Do("connection"));
        if (bus == BusRight.None)
        {
            Assert.Contains(NoBus, await a.Do("connection"));
            foreach (var said in new[]
            {
                await a.Fail("telegrams"), await a.Fail("connection", new { action = "find" }), await a.Fail("connection", new { action = "connect", to = here }), await a.Fail("connection", new { action = "disconnect" }),
                await a.Fail("ask_devices", new { what = "scan", devices = new[] { "1.1.2" } }), await a.Fail("ask_devices", new { what = "info", devices = new[] { "1.1.2" } }), await a.Fail("ask_devices", new { what = "compare", devices = new[] { "1.1.2" } }),
                await a.Fail("change_devices", new { devices = new[] { "1.1.2" }, @try = true }), await a.Fail("run_script", new { code = "bus.read('0/0/1')" }), await a.Fail("run_script", new { code = "bus.history().length" }),
            }) Assert.Contains(NoBus, said);
            foreach (var d in Deeds) Assert.Contains(NoBus, await a.Fail(d.Tool, d.With));
            _house.Anna.Pump();
            Assert.Empty(Anna.Questions);
            Assert.Empty(_bus.Said);
            return;
        }
        // Whoever may use the bus listens there and asks devices without a question.
        Assert.Contains("Result: true", await a.Do("run_script", new { code = "return bus.read('0/0/1')" }));
        Assert.Contains("0/0/1", await a.Do("telegrams"));
        Assert.Contains("Serial number: 00FA", await a.Do("ask_devices", new { what = "info", devices = new[] { "1.1.2" } }));
        Assert.Contains("1 device answers", await a.Do("ask_devices", new { what = "scan", devices = new[] { "1.1.2" } }));
        Assert.Contains("Nothing was written yet.", await a.Do("change_devices", new { devices = new[] { "1.1.2" }, what = "program", @try = true }));
        Assert.Contains("1 command would go to the bus", await a.Do("run_script", new { code = "bus.write('0/0/1', true)" }));
        Assert.Empty(_bus.Changes);
        Assert.Empty(Anna.Questions);
        foreach (var d in Deeds)
        {
            Forget();
            if (bus == BusRight.Free) await a.Do(d.Tool, d.With);
            else
            {
                var no = a.Fail(d.Tool, d.With);
                await _house.Answer(d.Question, false, words: "Not in the night.");
                Assert.Contains("Anna does not want that: Not in the night.", await no);
                Assert.Empty(_bus.Changes);
                var yes = a.Do(d.Tool, d.With);
                Assert.Equal((Claude, "Anna"), (await _house.Answer(d.Question, true)) is var q ? (q.By, q.Owner) : default);
                await yes;
            }
            Assert.Contains(_bus.Changes, t => d.Does(t));
        }
        // Nothing of it is a change of the project that somebody has to accept.
        _house.Anna.Pump();
        Assert.Equal((0, 0), (Anna.Drafts.Count, Anna.Questions.Count));
        var off = a.Do("connection", new { action = "disconnect" });
        if (bus == BusRight.Ask) await _house.Answer("Connect: end the connection of the session to the bus", true);
        Assert.StartsWith("Not connected.", await off);
    }

    // ------------------------------------------------------------ the level changes

    /// <summary>The first device is loaded to its end, and the next one is not begun.</summary>
    [Fact]
    public async Task A_job_stops_when_the_level_is_lowered()
    {
        var one = new VirtualDevice(0x1101).Empty(0, 0xFA, 5, 5, 5, 5);
        _bus.Devices.Add(one);
        one.Slowness = 300;
        await using var a = await Start(AgentLevel.Full);
        var load = a.Fail("change_devices", new { devices = new[] { "1.1" }, what = "program" });
        await _house.Until(() => Anna.Bus.Work is { Who: Claude });
        await _house.Give(Claude, AgentLevel.ProjectOnly);
        var said = await load;
        Assert.Contains($"1.1.2: it was not begun. {NoBus}", said);
        Assert.Contains("\ndone, Loaded: 1.1.1\nfailed", said);
        Assert.Contains("News: What you may do has changed. Your level is “Project”", said);
        Assert.Equal((1, 0), (one.Restarts, _two.Restarts));
        // What is in the first one is noted in the project.
        await _house.Until(() => (string?)Anna.File.Find("P-0001-0_DI-1")!.Attribute("ApplicationProgramLoaded") is "1" or "true");
        Assert.Contains(NoBus, await a.Fail("change_devices", new { devices = new[] { "1.1.2" }, what = "program" }));
    }

    [Fact]
    public async Task A_new_level_counts_at_once()
    {
        await using var a = await Start(AgentLevel.ProjectOnly);
        await a.Apply("project.device('1.1.2').name = 'Before'");
        await _house.Until(() => NameSeen == "Before");
        await _house.Give(Claude, AgentLevel.Minimal);
        Assert.Contains("What you may do has changed. Your level is “Minimal”", await a.Hear("News: "));
        Assert.Contains("This is in your proposal house+1", await a.Apply(Rename));
        Assert.Equal("Before", NameSeen);
        // With more rights the proposal is still a proposal, and what comes now is done in the project.
        await _house.Give(Claude, AgentLevel.Full);
        await a.Hear("Your level is “Full”");
        await a.Apply("project.device('1.1.1').name = 'At once'");
        await _house.Until(() => Anna.Steps.Count == 2);
        Assert.Equal(("Before", 1), (NameSeen, Anna.Drafts.Count));
        Assert.Contains("0/0/1", await a.Do("run_script", new { code = "bus.write('0/0/1', false)", mode = "apply" }));
        Assert.Single(_bus.Changes);
    }

    /// <summary>No tool changes what the agent may do. It can only see it, and tell the user where that is done.</summary>
    [Fact]
    public async Task An_agent_sees_its_level_and_cannot_raise_it()
    {
        await using var a = await _house.Invite(AgentLevel.Minimal);
        Assert.Contains("You are Claude (Anna). Your level is “Minimal”: Reads the project. Changes are proposals that require approval. No access to the bus. Only Anna can give you more, in the panel Session of the program.", await a.Do("describe_project"));
        // What somebody writes into the settings of its program gives it nothing.
        await using var b = await _house.Shop.Agent("--session", "house", "--bus", "full", "--interface", $"127.0.0.1:{_way.Port}", "--as", "Claude (Anna)");
        var said = await b.Do("describe_project");
        Assert.Contains("You are Claude Anna (no owner). Your level is “Minimal”", said);
        Assert.Contains("You have no owner. Somebody can take you over in the panel Session of the program, and give you more there.", said);
        Assert.Contains(NoBus, await b.Fail("telegrams"));
    }

    /// <summary>
    /// The scripts of the user are no part of a project, so no proposal can hold a change of one. An agent whose changes are
    /// proposals adds its own to them, and leaves those that are there as they are.
    /// </summary>
    [Fact]
    public async Task Only_who_may_change_the_project_writes_over_a_script_of_the_user()
    {
        const string old = "log('of the user')", other = "log('of the agent')", rule = "You may only write over one where you may change the project without a question";
        var folder = Directory.CreateDirectory(_house.Shop.PathOf("scripts")).FullName;
        var lights = Path.Combine(folder, "lights.js");
        File.WriteAllText(lights, old);
        await using var a = await _house.Invite(AgentLevel.Minimal);
        Assert.StartsWith("Saved as \"halls\".", await a.Do("saved_scripts", new { name = "halls", code = "log('Halls')" }));
        // One that is there stays, whatever the agent says of the user. Its own stays too: the user may have read it since.
        foreach (var (name, replace) in new[] { ("lights", false), ("lights", true), ("halls", true) })
            Assert.Equal($"There is a script \"{name}\" already. {rule}, and your level is “Minimal”. Take another name, or keep it in the project as \"project:{name}\", where it is a proposal. Only Anna can give you more, in the panel Session of the program.",
                await a.Fail("saved_scripts", new { name, code = other, replace }));
        // One that comes with the program is known by its name, so nothing takes its place.
        Assert.StartsWith($"There is a script \"rooms\" already. {rule}", await a.Fail("saved_scripts", new { name = "rooms", code = other }));
        Assert.Equal((old, "log('Halls')", false), (File.ReadAllText(lights), File.ReadAllText(Path.Combine(folder, "halls.js")), File.Exists(Path.Combine(folder, "rooms.js"))));
        // What is the same already is no change.
        Assert.StartsWith("Saved as \"lights\".", await a.Do("saved_scripts", new { name = "lights", code = old }));

        // Who changes the project without a question may do this too, when the user has agreed.
        await _house.Give(Claude, AgentLevel.ProjectOnly);
        await a.Hear("Your level is “Project”");
        Assert.Contains("set replace when the user has agreed", await a.Fail("saved_scripts", new { name = "lights", code = other }));
        await a.Do("saved_scripts", new { name = "lights", code = other, replace = true });
        Assert.Equal(other, File.ReadAllText(lights));
    }

    /// <summary>What an agent may do is said in the session of a project. Where there is no project, nobody has said it.</summary>
    [Fact]
    public async Task Without_a_project_no_script_of_the_user_is_written_over()
    {
        const string old = "log('of the user')";
        using var shop = new Workshop(isEmpty: true);
        var lights = Path.Combine(Directory.CreateDirectory(shop.PathOf("scripts")).FullName, "lights.js");
        File.WriteAllText(lights, old);
        await using var a = await shop.Agent();
        // The scripts are there for it all the same, and it adds its own.
        Assert.Contains("lights", await a.Do("saved_scripts"));
        Assert.StartsWith("Saved as \"halls\".", await a.Do("saved_scripts", new { name = "halls", code = "log('Halls')" }));
        var said = await a.Fail("saved_scripts", new { name = "lights", code = "log('of the agent')", replace = true });
        Assert.StartsWith("There is a script \"lights\" already. You may only write over one where you may change the project without a question. There is no project.", said);
        Assert.EndsWith(" Or take another name.", said);
        Assert.Equal((old, 0), (File.ReadAllText(lights), shop.Starts));
    }

    // ------------------------------------------------------------ questions

    [Fact]
    public async Task One_question_shows_all_that_a_script_sends()
    {
        await using var a = await Start(AgentLevel.ProjectAndBus);
        const string code = "bus.write('0/0/1', true); bus.write('0/0/1', false); bus.restart('1.1.2')";
        var all = a.Do("run_script", new { code, mode = "apply", about = "Light test" });
        await _house.Answer("Write: Light test [0/0/1 Kitchen: On; 0/0/1 Kitchen: Off]", true);
        await _house.Answer("Reset: Light test [1.1.2 Two channels: restart]", true);
        Assert.Contains("3 commands went to the bus. That cannot be taken back.", await all);
        Assert.Equal(3, Changed().Count(t => t.Service == Service.GroupValueWrite || t.Service == Service.Restart));
        // When one of them is refused, nothing at all is sent.
        Forget();
        all = a.Fail("run_script", new { code, mode = "apply", about = "Light test" });
        await _house.Answer("Write: Light test", true);
        await _house.Answer("Reset: Light test", false);
        Assert.Contains("Anna does not want that now.", await all);
        Assert.Empty(_bus.Changes);
        Assert.Contains("\"tool\":\"run_script\"", _house.Shop.Journal);
        Assert.Contains("\"who\":\"Claude (Anna)\"", _house.Shop.Journal);
    }

    /// <summary>The user need not sit at the window. The agent is told that they are asked, and does something else meanwhile.</summary>
    [Fact]
    public async Task The_user_may_take_their_time()
    {
        await using var a = await Start(AgentLevel.ProjectAndBus);
        a.Projects.Patience = TimeSpan.FromMilliseconds(200);
        var said = await a.Do("change_devices", new { devices = new[] { "1.1.2" }, what = "program" });
        Assert.StartsWith("Job 1, Download application 1.1.2 Two channels, waits for the user.\nThe user is asked in the window of the program whether this may be done. Tell them that the question is there.\nIt goes on by itself.", said);
        Assert.Equal("1: Download application 1.1.2 Two channels – waits for the user", await a.Do("job"));
        await a.Apply(Rename);
        // Waiting for it does not take longer than it was told.
        Assert.Contains("waits for the user", await a.Do("job", new { id = 1, wait_seconds = 0.3 }));
        Assert.Empty(_bus.Changes);
        await _house.Answer("Load: Download application 1.1.2", true);
        Assert.Contains("1.1.2: Loaded.", await a.Do("job", new { id = 1, wait_seconds = 30 }));

        // A question goes with its job. The script was the second one.
        await a.Do("change_devices", new { devices = new[] { "1.1.2" }, what = "unload" });
        Assert.Contains("It does nothing any more until it is loaded again.", (await _house.Question()).Note);
        Assert.Contains("It was stopped.", await a.Fail("job", new { id = 3, stop = "soon" }));
        await _house.Until(() => Anna.Questions.Count == 0);
    }

    [Fact]
    public async Task Other_things_would_be_loaded_than_those_that_were_allowed()
    {
        await using var a = await Start(AgentLevel.ProjectAndBus);
        var load = a.Fail("change_devices", new { devices = new[] { "1.1.2" }, what = "program" });
        await _house.Question();
        // While Anna looks at the question, somebody changes a parameter.
        await a.Apply("project.device('1.1.2').set('delay', 9)");
        await _house.Answer("Load: ", true);
        Assert.Contains("The project was changed after the question", await load);
        Assert.Empty(Changed(t => t.Service == Service.MemoryWrite || t.Service == Service.MemoryExtWrite));
    }

    [Fact]
    public async Task All_downloads_can_be_allowed_to_one_agent()
    {
        await using var a = await Start(AgentLevel.ProjectAndBus);
        await using var b = await _house.Invite(AgentLevel.ProjectAndBus);
        var load = a.Do("change_devices", new { devices = new[] { "1.1.2" }, what = "program" });
        await _house.Answer("Load: Download application 1.1.2", true, isForAll: true);
        await load;
        await a.Do("change_devices", new { devices = new[] { "1.1.2" }, what = "groups" });
        // All else is still asked, and the other agent is too.
        var reset = a.Do("change_devices", new { devices = new[] { "1.1.2" }, what = "restart" });
        await _house.Answer("Reset: Restart 1.1.2", true);
        await reset;
        var unload = a.Fail("change_devices", new { devices = new[] { "1.1.2" }, what = "unload" });
        await _house.Answer("Reset: Unload application 1.1.2", false);
        await unload;
        // It hears a moment later that nobody works with devices any more.
        while ((await b.Do("connection")).Contains("is working with devices", StringComparison.Ordinal)) await Task.Delay(10, Cancel);
        load = b.Fail("change_devices", new { devices = new[] { "1.1.2" }, what = "groups" });
        Assert.Equal("Claude 2 (Anna)", (await _house.Answer("Load: Download group addresses 1.1.2", false)).By);
        await load;
    }

    // ------------------------------------------------------------ several people

    [Fact]
    public async Task Two_people_have_an_agent_each()
    {
        await _house.Connect(_way);
        var boris = _house.Window("Boris");
        await _house.Until(() => boris.Me != null && Anna.People.Count == 2);
        await using var a = await _house.Invite(AgentLevel.ProjectAndBus);
        await using var b = await _house.Invite(AgentLevel.Minimal, boris);
        await b.Do("describe_project");
        await _house.Until(() => _house.Others == "Boris, Claude (Anna), Claude (Boris)");

        // Each question goes to the owner. The other one sees it, and is not asked.
        var write = a.Do("run_script", new { code = "bus.write('0/0/1', true)", mode = "apply" });
        var q = await _house.Question(boris);
        Assert.Equal((false, true), (boris.IsAsked(q), Anna.IsAsked(q)));
        var refused = "";
        boris.Refused += why => refused = why;
        boris.Answer(q, true);
        await _house.Until(() => refused.StartsWith("Anna is in the session and decides on ", StringComparison.Ordinal));
        Assert.Empty(_bus.Changes);
        await _house.Answer("Write: ", true);
        await write;
        Assert.Contains(NoBus, await b.Fail("run_script", new { code = "bus.write('0/0/1', true)", mode = "apply" }));
        await b.Apply(Rename);
        await _house.Until(() => new[] { Anna, boris }.All(p => p.Drafts is [{ IsProposal: true }]));
        Assert.Equal((true, false), (boris.IsAsked(boris.Drafts[0]), Anna.IsAsked(Anna.Drafts[0])));

        // Nobody else raises it, and everybody with full rights can lower it.
        Assert.Contains("Only Boris can extend the rights of Claude (Boris).", Assert.Throws<NotAllowedException>(() => Anna.Allow(_house.Of("Claude (Boris)"), AgentLevel.Full)).Message);
        boris.Allow(boris.People.Single(p => p.Name == Claude), AgentLevel.ProjectOnly);
        await a.Hear("Your level is “Project”");
        Assert.Contains("Only Anna can give you more", await a.Do("describe_project"));

        // When the owner may do less, the agent may too, at once.
        await _house.Give("Claude (Boris)", AgentLevel.Full, boris);
        await b.Hear("Your level is “Full”");
        Anna.Allow(_house.Of("Boris"), Right.Look);
        await b.Hear("Your level is “Read-only”");
        Assert.Contains(NoBus, await b.Fail("telegrams"));
        Anna.Allow(_house.Of("Boris"), Right.Work);
        await b.Hear("Your level is “Full”");
    }

    /// <summary>The owner has gone home. The question waits for them, or for somebody else who may decide.</summary>
    [Fact]
    public async Task A_question_waits_for_a_person()
    {
        await _house.Connect(_way);
        var boris = _house.Window("Boris");
        await _house.Until(() => boris.Me != null);
        await using var b = await _house.Invite(AgentLevel.ProjectAndBus, boris);
        await b.Do("describe_project");
        b.Projects.Patience = TimeSpan.FromMilliseconds(200);
        await b.Do("run_script", new { code = "bus.write('0/0/1', true)", mode = "apply" });
        Assert.False(Anna.IsAsked(await _house.Question()));
        boris.Dispose();
        await _house.Until(() => Anna.IsAsked(Anna.Questions[0]));
        Assert.Empty(_bus.Changes);
        await _house.Answer("Write: ", true);
        Assert.Contains("1 command went to the bus", await b.Do("job", new { id = 1, wait_seconds = 20 }));
    }

    /// <summary>The line to the session breaks while the agent works. It goes on when it is back.</summary>
    [Fact]
    public async Task The_session_is_away_for_a_while()
    {
        await using var a = await Start(AgentLevel.ProjectAndBus);
        a.Projects.Patience = TimeSpan.FromMilliseconds(200);
        await a.Do("change_devices", new { devices = new[] { "1.1.2" }, what = "program" });
        await _house.Question();
        _house.Shop.Stop(House.Name);
        // Nobody can say yes any more, and it is not done.
        Assert.Contains("The session", await a.Fail("job", new { id = 1, wait_seconds = 20 }));
        _house.Shop.Serve(_house.Shop.Sessions, House.Name);
        await a.Apply(Rename);
        await _house.Until(() => NameSeen == "After");
        Assert.Equal(Claude, Anna.Steps[^1].By);
        Assert.Contains("You are Claude (Anna). Your level is “Project and bus”", await a.Do("describe_project"));
        Assert.Empty(_bus.Changes);
    }
}
