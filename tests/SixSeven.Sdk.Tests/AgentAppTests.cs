using System.Diagnostics;
using System.Text.Json;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>
/// Agents work in apps. The session decides who may open one, who is asked, and what the app reaches. The window here is made up: an
/// app is only its place in the session, and does what the test does with it.
/// </summary>
public sealed class AgentAppTests : SeveralPeople
{
    private const ushort Kitchen = 0x0801, Hall = 0x0802, Switch = 0x1105, Dimmer = 0x1106;
    private const string InOffice = "DALI gateway for 1.1.5 Office", InHall = "DALI gateway for 1.1.6 Hall";
    private readonly VirtualBus _bus = new();
    private readonly VirtualInterface _at;

    public AgentAppTests()
    {
        ServeWhenNeeded();
        _store.Calm = TimeSpan.FromMilliseconds(60);
        _bus.Devices.Add(new(Switch) { Groups = { [Kitchen] = [1] } });
        _bus.Devices.Add(new(Dimmer));
        _at = Keep(new VirtualInterface(_bus));
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);
    private BusWay Lab => new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = _at.Port };

    public static TheoryData<Right, BusRight> All => [.. from p in Enum.GetValues<Right>() from b in Enum.GetValues<BusRight>() select (p, b)];

    // ------------------------------------------------------------ a window with apps

    private static readonly AppFound[] Shop =
    [
        new("DALI", "DALI gateway") { Device = "office", Address = Switch, DeviceName = "Office" },
        new("DALI", "DALI gateway") { Device = "hall", Address = Dimmer, DeviceName = "Hall" },
        new("NEW", "Blinds") { Device = "new", DeviceName = "New" },
        new("LIST", "Lists"),
        new("ONE", "Scripts") { IsSingle = true },
    ];

    private sealed class Window
    {
        private readonly AgentAppTests _test;
        public Window(AgentAppTests test, Someone who) { _test = test; who.Client.AppHost = Do; }

        public List<AppOrder> Heard { get; } = [];
        public Dictionary<int, Someone> Apps { get; } = [];
        public Someone Last => Apps.MaxBy(a => a.Key).Value;
        /// <summary>What is done when an agent wants something of an app. Without this it is done at once.</summary>
        public Func<AppOrder, Task<string?>>? Work { get; set; }

        private async Task<string?> Do(AppOrder o)
        {
            Heard.Add(o);
            if (o.Deed == AppDeed.Find) return JsonSerializer.Serialize(Shop.FirstOrDefault(a => a.Name == o.App && (o.Device == a.DeviceName || o.Device.Length == 0)) ?? throw new ValueException($"There is no app {o.App} for {o.Device}."));
            if (o.Deed == AppDeed.Open) Apps[o.Number] = _test.Enter("App", "agent", o.Pass, session: o.Draft == 0 ? "house" : SessionStore.NameOfDraft("house", o.Draft));
            if (o.Deed == AppDeed.Close && Apps.Remove(o.Number, out var app)) app.Client.Dispose();
            var text = Work != null ? await Work(o) : o.Deed == AppDeed.List ? string.Join("\n", Shop.Select(a => $"{a}")) : $"{o.Deed} {string.Join(", ", o.Actions)}".TrimEnd();
            return o.Deed is AppDeed.Open or AppDeed.Use ? new AppAnswer(text ?? "") { IsOver = o.Actions.Contains("leave") }.ToText() : text;
        }
    }

    /// <summary>Anna at a window, and an agent of hers.</summary>
    private (Someone Anna, Someone Agent, Window Window) With(AgentLevel level, bool hasBus = false)
    {
        Serve();
        var a = Begin();
        if (hasBus) { a.Client.Bus.Open(Lab); a.Wait(() => a.Client.Bus.Info.IsOn); }
        var (window, agent) = (new Window(this, a), Invited(a, level));
        Know(a, agent);
        return (a, agent, window);
    }

    private static Task<string?> Open(Someone agent, string app = "DALI gateway", string device = "Office", int draft = 0, string folder = "/home/anna/work") =>
        agent.Client.ForApp(new(AppDeed.Open) { App = app, Device = device, Draft = draft, Folder = folder });
    private static async Task<string?> Use(Someone agent, int app, params string[] actions) => AppAnswer.Of((await agent.Client.ForApp(new(AppDeed.Use) { Number = app, Actions = actions }))!).Text;

    /// <summary>What has come of it. All take in meanwhile what comes to them.</summary>
    private static string? Done(Task<string?> what, params Someone[] all)
    {
        for (var time = Stopwatch.StartNew(); !what.IsCompleted; Someone.Nap(time))
        {
            foreach (var one in all) one.Client.Pump();
            Assert.True(time.Elapsed < Soon, "It is not done: " + string.Join(" | ", all.SelectMany(s => s.Heard)));
        }
        return what.GetAwaiter().GetResult();
    }
    private static async Task<string?> Nothing(Task what) { await what; return null; }
    private static string Refused(Task<string?> what, params Someone[] all) => Assert.Throws<NotAllowedException>(() => Done(what, all)).Message;
    private static AppAnswer Opened(Task<string?> what, params Someone[] all) => AppAnswer.Of(Done(what, all)!);
    private static async Task<string> Refused(Func<Task> what) => (await Assert.ThrowsAnyAsync<BusException>(what)).Message;

    /// <summary>An app that the agent works in, after all yeses that it needs.</summary>
    private static (int Number, Someone App) Ready(Someone a, Someone agent, Window window, string app = "DALI gateway", string device = "Office")
    {
        var opening = Open(agent, app, device);
        for (var time = Stopwatch.StartNew(); !opening.IsCompleted; Someone.Nap(time))
        {
            a.Client.Pump();
            agent.Client.Pump();
            foreach (var q in a.Client.Questions) a.Client.Answer(q, true);
            Assert.True(time.Elapsed < Soon, string.Join(" | ", a.Heard.Concat(agent.Heard)));
        }
        var number = Opened(opening, a, agent).Number;
        a.Wait(() => a.Client.Questions.Count == 0 && StateOf(a, number) == AgentAppState.Ready);
        return (number, window.Apps[number]);
    }

    private static AgentAppState? StateOf(Someone a, int number) => a.Client.Apps.FirstOrDefault(one => one.Number == number)?.State;

    // ------------------------------------------------------------ who may open one

    [Theory, MemberData(nameof(All))]
    public void Each_level_has_its_own_way(Right project, BusRight bus)
    {
        var level = new AgentLevel(project, bus);
        var (a, agent, window) = With(level);
        var asked = 0;
        a.Client.QuestionsChanged += () => asked += a.Client.Questions.Count;
        Assert.Equal($"{InOffice}\n{InHall}\nBlinds for New\nLists\nScripts", Done(agent.Client.ForApp(new(AppDeed.List)), a, agent));
        var opening = Open(agent);
        if (project == Right.Look)
        {
            Assert.Equal("Claude (Anna) can only look in this session, and apps change the project.", Refused(opening, a, agent));
            Assert.Empty(a.Client.Apps);
            return;
        }
        if (level != AgentLevel.Full)
        {
            var q = Asked(a);
            Assert.Equal(("Claude (Anna)", "Anna", BusDeed.App, "DALI gateway", $"use the app {InOffice}"), (q.By, q.Owner, q.Deed, q.App, q.What));
            Assert.Contains("with access to files and the network", q.Note);
            Assert.Contains("/home/anna/work", q.Note);
            a.Wait(() => a.Client.Apps.Count == 1);
            Assert.Equal((AgentAppState.Asked, true, "Claude (Anna)", "Anna"), (a.Client.Apps[0].State, a.Client.Apps[0].IsAsked, a.Client.Apps[0].By, a.Client.Apps[0].Owner));
            // Nothing is opened before the answer.
            Assert.Empty(window.Apps);
            a.Client.Answer(q, true);
        }
        var opened = Opened(opening, a, agent);
        var before = (a.Contents, a.Device(0).Name);
        if (project == Right.Draft)
        {
            // It works in a proposal, and its program has to begin that one before.
            Assert.Equal((0, 0), (opened.Number, window.Apps.Count));
            var draft = agent.Client.BeginDraft("Gateway");
            opened = Opened(Open(agent, draft: draft.Number), a, agent);
            window.Last.Device(0).Name = "Of the app";
            window.Last.Client.Arrive();
            // The proposal has it, and the project itself has not.
            var there = Into(agent, draft);
            Assert.Equal(("Of the app", "Claude (Anna)"), (there.Device(0).Name, there.Client.Steps.Single().By));
            Assert.Equal((before, 0), ((a.Contents, a.Device(0).Name), a.Client.Steps.Count));
        }
        else
        {
            window.Last.Device(0).Name = "Of the app";
            a.Wait(() => a.Client.Steps.Count == 1);
            Assert.Equal(("Of the app", "Claude (Anna)"), (a.Device(0).Name, a.Client.Steps[0].By));
            a.Client.TakeBack([a.Client.Steps[0]]);
            window.Last.Wait(() => window.Last.Device(0).Name == before.Name);
            Assert.Equal(before.Contents, a.Contents);
        }
        // It is no one of those who are here. The agent is seen where its app works.
        a.Wait(() => a.Client.Apps is [{ State: AgentAppState.Ready }]);
        Assert.Equal((opened.Number, "Open", InOffice), (a.Client.Apps[0].Number, opened.Text, $"{a.Client.Apps[0].What}"));
        agent.Client.Look("", "");
        a.Wait(() => Of(a, agent).Where == $"the app {InOffice}");
        Assert.Equal((2, "office"), (a.Client.People.Count, Of(a, agent).At));

        Assert.Equal("Use press 3, press 4", Done(Use(agent, opened.Number, "press 3", "press 4"), a, agent));
        // To open it again is only to look at it again.
        Assert.Equal(opened.Number, Opened(Open(agent, draft: a.Client.Apps[0].Draft), a, agent).Number);
        Done(Use(agent, opened.Number, "leave"), a, agent);
        a.Wait(() => a.Client.Apps.Count == 0);
        Assert.Empty(window.Apps);
        Assert.Contains("is not open any more. Claude (Anna) has given it back.", Refused(Use(agent, opened.Number, "press 3"), a, agent));
        Assert.Equal(level == AgentLevel.Full ? 0 : 1, asked);
    }

    [Fact]
    public void The_owner_says_once_for_each_agent_and_app_that_it_may()
    {
        var (a, agent, window) = With(AgentLevel.ProjectOnly);
        var b = Enter("Boris");
        var second = Invited(a, AgentLevel.ProjectOnly);
        var opening = Open(agent);
        Asked(a);
        // The app runs in the window of Anna, so nobody else can allow it.
        var q = Asked(b);
        Assert.False(b.Client.IsAsked(q));
        Assert.Equal("The app runs in the window of Anna. Only Anna can decide.", b.Client.WhyNotDecide(q));
        b.Client.Answer(q, true);
        b.Wait(() => b.Heard.Contains("refused: The app runs in the window of Anna. Only Anna can decide."));
        Assert.True(a.Client.IsAsked(Asked(a)));
        a.Client.Answer(Asked(a), false, words: "It is not mine.");
        Assert.Equal("Anna does not want that: It is not mine.", Refused(opening, a, agent));
        a.Wait(() => a.Client.Apps.Count == 0);
        // It can ask again. With a yes it is not asked again, also not for another device.
        Ready(a, agent, window);
        Assert.NotEqual(0, Opened(Open(agent, device: "Hall"), a, agent).Number);
        // Another app is another question, and so is another agent, or another folder than the one that the question has named.
        foreach (var (who, app, folder) in new[] { (agent, "Lists", "/home/anna/work"), (second, "Lists", "/home/anna/work"), (agent, "DALI gateway", "/home/anna"), (agent, "Scripts", "") })
        {
            if (app == "DALI gateway") Done(Use(agent, a.Client.Apps.Single(p => p.What.Device == "office").Number, "leave"), a, agent);
            opening = Open(who, app, app == "DALI gateway" ? "Office" : "", folder: folder);
            q = Asked(a);
            Assert.Equal((who.Client.Me!.Name, app), (q.By, q.App));
            Assert.Contains(folder.Length > 0 ? $"The agent can only select files in {folder}." : "The agent cannot select files.", q.Note);
            Assert.Equal(app == "Scripts", $"{q.Note}".Contains("Only one instance is possible: if the app is open in your window, it is closed until the agent has finished.", StringComparison.Ordinal));
            a.Client.Answer(q, false);
            Refused(opening, a, who);
            a.Wait(() => a.Client.Questions.Count == 0);
        }
        // The session remembers it when the agent comes back.
        var pass = a.Client.Invite(AgentLevel.ProjectOnly);
        for (var i = 0; i < 2; i++)
        {
            var one = Enter("Codex", "agent", pass);
            opening = Open(one, "Lists", "");
            if (i == 0) a.Client.Answer(Asked(a), true);
            Assert.NotEqual(0, Opened(opening, a, one).Number);
            one.Client.Dispose();
            a.Wait(() => a.Client.Questions.Count == 0 && a.Client.Apps.All(p => p.What.App != "LIST"));
        }
    }

    [Fact]
    public void Without_a_window_of_its_owner_there_is_no_app()
    {
        var (a, agent, _) = With(AgentLevel.ProjectOnly);
        var b = Enter("Boris");
        var alone = Enter("Codex", "agent");
        Assert.Contains("Codex has no owner", Refused(Open(alone), a, b, alone));
        // A person opens apps in the window, and in a draft the session has to do with it.
        Assert.Contains("Only an agent", Refused(Open(b), a, b));
        var draft = agent.Client.BeginDraft("Gateway");
        var there = Into(agent, draft);
        Assert.Contains("Apps are opened through the session house.", Refused(Open(there), a, there));
        // No program there that can show one.
        a.Client.AppHost = null;
        Assert.Equal("No app can be opened in this window for an agent.", Refused(Open(agent), a, agent));
        a.Client.Dispose();
        agent.Wait(() => agent.Client.People.All(p => p.Name != "Anna"));
        Assert.Equal("An app runs in a window of Anna, and none is open in the session house now. Ask Anna to open the project in the program.", Refused(Open(agent), b, agent));
    }

    [Fact]
    public void Only_one_works_in_an_app_at_a_time()
    {
        var (a, agent, window) = With(AgentLevel.ProjectOnly);
        var second = Invited(a, AgentLevel.ProjectOnly);
        var number = Ready(a, agent, window).Number;
        Assert.Equal($"Claude (Anna) works in the app {InOffice} now, and only one can do that at a time.", Refused(Open(second), a, second));
        // It is another one, though its number is known.
        Assert.Equal($"No app {number} is open for Claude 2 (Anna).", Refused(Use(second, number, "press 3"), a, second));
        Assert.Equal("An agent cannot do that with an app.", Refused(second.Client.ForApp(new(AppDeed.Close) { Number = number }), a, second));
        // Another device is free, and so is a copy of the project.
        Ready(a, second, window, device: "Hall");
        var draft = second.Client.BeginDraft("Gateway");
        Assert.NotEqual(0, Opened(Open(second, draft: draft.Number), a, second).Number);
        // An app that may be open only once is not opened for another one there either.
        Ready(a, agent, window, "Scripts", "");
        Assert.Equal("Claude (Anna) works in the app Scripts now, and only one can do that at a time.", Refused(Open(second, "Scripts", "", draft.Number), a, second));
        // The draft of somebody else is not free for it.
        Assert.Equal($"Claude (Anna) has no proposal {draft.Number}.", Refused(Open(agent, device: "Hall", draft: draft.Number), a, agent));

        // One thing after the other.
        var work = new TaskCompletionSource<string?>();
        window.Work = _ => work.Task;
        var doing = Use(agent, number, "press 3");
        a.Wait(() => StateOf(a, number) == AgentAppState.Working);
        Assert.Equal("Something is being done in the app already. Wait until that is over, or stop it.", Refused(Use(agent, number, "press 4"), a, agent));
        work.SetResult("pressed");
        Assert.Equal("pressed", Done(doing, a, agent));
    }

    /// <summary>Nobody gets around it with a program of their own.</summary>
    [Fact]
    public void An_agent_cannot_say_for_the_window_how_it_stands()
    {
        var (a, agent, window) = With(AgentLevel.ProjectOnly);
        var (number, app) = Ready(a, agent, window);
        foreach (var who in new[] { agent, app })
        {
            foreach (var state in new[] { AgentAppState.Taken, AgentAppState.Lent, AgentAppState.Closing, AgentAppState.Working }) who.Client.Note(number, state);
            who.Wait(() => who.Heard.Count(h => h == "refused: The app runs in another window.") == 4);
            Assert.Contains("Only an agent", Refused(app.Client.ForApp(new(AppDeed.List)), a, app));
            who.Client.Close(a.Client.Apps[0]);
            who.Wait(() => who.Heard.Any(h => h.StartsWith("refused: Only Anna or a member with full access to the project can close this app", StringComparison.Ordinal)));
        }
        Assert.Equal(AgentAppState.Ready, StateOf(a, number));
        // It has the name of the agent, and nothing that belongs to a person.
        Assert.Throws<NotAllowedException>(() => app.Client.Invite(AgentLevel.Full));
        app.Client.WantAnyway(Of(app, agent), AgentLevel.Full, false);
        app.Wait(() => app.Heard.Count(h => h.StartsWith("refused: ", StringComparison.Ordinal)) > 5);
        Assert.Equal(AgentLevel.ProjectOnly, Of(a, agent).Level);
    }

    // ------------------------------------------------------------ the bus

    [Theory, MemberData(nameof(All))]
    public async Task An_app_for_a_device_reaches_that_device_and_nothing_else(Right project, BusRight right)
    {
        if (project != Right.Work) return;
        var (a, agent, window) = With(new(project, right), true);
        var (number, app) = Ready(a, agent, window);
        IBusStation bus = app.Client.Bus;
        Assert.True(bus.Info.IsOn);
        async Task Restart(ushort device) { await using var d = new BusDevice(bus.Link!, device); await d.Restart(Cancel); }
        async Task<int> Look(ushort device) { await using var d = new BusDevice(bus.Link!, device); return await d.Descriptor(Cancel); }
        var refused = right == BusRight.None ? Rights.NoBus : "An app that an agent works in reaches only the device that it was opened for, and that is 1.1.5.";
        Assert.Equal(refused, await Refused(() => Look(Dimmer)));
        Assert.Equal(refused, await Refused(() => bus.Link!.ReadGroup(Kitchen, cancel: Cancel)));
        Assert.Equal(refused, await Refused(() => bus.Link!.Send(Telegram.ToGroup(Service.GroupValueWrite, Kitchen, [0], true), Cancel)));
        if (right == BusRight.None) { Assert.Equal(refused, await Refused(() => Look(Switch))); Assert.Empty(_bus.Changes); Assert.Empty(a.Client.Questions); return; }
        if (right == BusRight.Ask)
        {
            // The app waits as long as the person needs, and does not even know of it.
            var looking = Look(Switch);
            var q = Asked(a);
            Assert.Equal(("Claude (Anna)", "Anna", BusDeed.App, null, "give the app DALI gateway access to 1.1.5 Office"), (q.By, q.Owner, q.Deed, q.App, q.What));
            Assert.Contains("The data written by the app cannot be checked", q.Note);
            Assert.Equal("1.1.5 Office: access by the app", $"{q.Parts.Single()}");
            a.Wait(() => a.Client.Apps[0].IsAsked);
            Assert.False(looking.IsCompleted);
            a.Client.Answer(q, false, words: "Not now.");
            Assert.Equal("Anna does not want that: Not now.", await Refused(() => looking));
            // It is not asked for each telegram, but when the agent does something new.
            Assert.Equal("Anna does not want that: Not now.", await Refused(() => Look(Switch)));
            Assert.Empty(_bus.Changes);
            Done(Use(agent, number, "press 3"), a, agent);
            looking = Look(Switch);
            a.Client.Answer(Asked(a), true);
            Assert.Equal(0x07B0, await looking.WaitAsync(Soon, Cancel));
        }
        await Restart(Switch);
        Assert.Equal((0x07B0, 1), (await Look(Switch), _bus.Devices[0].Restarts));
        Done(Use(agent, number, "press 3"), a, agent);
        await Restart(Switch);
        Assert.Equal(refused, await Refused(() => Restart(Dimmer)));
        Assert.Equal((0, 2), (_bus.Devices[1].Restarts, _bus.Devices[0].Restarts));
        // The telegrams are told as those of the agent.
        a.Wait(() => a.Client.Bus.Last.Any(t => t.Telegram.Who == "Claude (Anna)"));
        // The connection is that of all.
        Assert.Contains("does not change the connection", await Refused(() => app.Client.Bus.Connect(Lab, null, Cancel).WaitAsync(Soon, Cancel)));
        Assert.Contains("does not load devices", await Refused(() => bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel)));

        // The yes counts until the agent gives the app back.
        Done(Use(agent, number, "leave"), a, agent);
        (_, app) = Ready(a, agent, window);
        bus = app.Client.Bus;
        var again = Look(Switch);
        if (right == BusRight.Ask) a.Client.Answer(Asked(a), true);
        Assert.Equal(0x07B0, await again.WaitAsync(Soon, Cancel));
        // Without an address there is nothing that it could reach.
        (_, app) = Ready(a, agent, window, "Blinds", "New");
        bus = app.Client.Bus;
        Assert.Equal("New has no address, so the app cannot reach it.", await Refused(() => Look(Switch)));
    }

    [Fact]
    public async Task An_ordinary_app_asks_for_each_address()
    {
        var (a, agent, window) = With(AgentLevel.ProjectAndBus, true);
        var (_, app) = Ready(a, agent, window, "Lists", "");
        IBusStation bus = app.Client.Bus;
        Task Send(ushort group, byte value) => bus.Link!.Send(Telegram.ToGroup(Service.GroupValueWrite, group, [value], true), Cancel);
        async Task<int> Look(ushort device) { await using var d = new BusDevice(bus.Link!, device); return await d.Descriptor(Cancel); }
        // Values are read freely, as by the agent itself.
        Assert.Equal([1], (await bus.Link!.ReadGroup(Kitchen, cancel: Cancel))!.Value!);
        var sending = Send(Kitchen, 0);
        var q = Asked(a);
        Assert.Equal(("give the app Lists access to 1/0/1", "1/0/1: sending of values by the app"), (q.What, $"{q.Parts.Single()}"));
        // What comes meanwhile waits too, and is asked after that.
        var looking = Look(Dimmer);
        var more = Send(Kitchen, 1);
        await Task.Delay(30, Cancel);
        a.Client.Answer(q, true);
        await sending.WaitAsync(Soon, Cancel);
        await more.WaitAsync(Soon, Cancel);
        a.Wait(() => a.Client.Questions.Count == 1 && a.Client.Questions[0].Id != q.Id);
        Assert.Equal("give the app Lists access to 1.1.6", a.Client.Questions[0].What);
        a.Client.Answer(a.Client.Questions[0], true);
        Assert.Equal(0x07B0, await looking.WaitAsync(Soon, Cancel));
        await Send(Kitchen, 0);
        sending = Send(Hall, 1);
        a.Wait(() => a.Client.Questions.Count == 1 && a.Client.Questions[0].What.EndsWith("1/0/2", StringComparison.Ordinal));
        a.Client.Answer(a.Client.Questions[0], false);
        await Refused(() => sending);
        // What goes to all of them needs more.
        var toAll = Telegram.ToAll(Service.IndividualAddressWrite, [0x11, 0x09]);
        Assert.Contains("goes to all devices", await Refused(() => bus.Link!.Send(toAll, Cancel)));
        Give(a, agent, AgentLevel.Full);
        app.Wait(() => app.Client.Me!.Level == AgentLevel.Full);
        a.Wait(() => a.Client.Questions.Count == 0);
        await Send(Hall, 1);
        await bus.Link!.Send(toAll, Cancel);
        Assert.Empty(a.Client.Questions);
    }

    [Fact]
    public async Task Only_one_works_with_devices_at_a_time()
    {
        var (a, agent, window) = With(AgentLevel.Full, true);
        _store.Calm = TimeSpan.FromMilliseconds(400);
        var second = Invited(a, AgentLevel.Full);
        var (_, app) = Ready(a, agent, window);
        async Task Look() { await using var d = new BusDevice(app.Client.Bus.Link!, Switch); await d.Descriptor(Cancel); }
        using (await second.Client.Bus.Begin(BusDeed.Load, "Download 1.1.6", [Dimmer], Cancel))
            Assert.Contains("Claude 2 (Anna) is working with devices now: Download 1.1.6.", await Refused(Look));
        app.Wait(() => app.Client.Bus.Work == null);
        await Look();
        // What an app does with its device has no beginning and no end. When it is quiet for a while, it is over.
        Assert.Contains($"Claude (Anna) is working with devices now: the app {InOffice}.", await Refused(() => second.Client.Bus.Begin(BusDeed.Load, "Download 1.1.6", [Dimmer], Cancel)));
        // A person is not held up, unless it is the same device.
        Assert.Contains($"the app {InOffice}", await Refused(() => a.Client.Bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel)));
        async Task Load(Someone who, Someone next)
        {
            using (await who.Client.Bus.Begin(BusDeed.Load, "Download 1.1.6", [Dimmer], Cancel)) next.Wait(() => next.Client.Bus.Work != null);
            next.Wait(() => next.Client.Bus.Work == null);
        }
        await Load(a, agent);
        // The agent itself may do something beside its app.
        await Load(agent, second);
        await Task.Delay(500, Cancel);
        await Load(second, a);
    }

    // ------------------------------------------------------------ a level that changes, and people who come in between

    /// <summary>What runs comes to its end, and nothing new begins.</summary>
    [Fact]
    public async Task A_lower_level_counts_from_the_next_action()
    {
        var (a, agent, window) = With(AgentLevel.ProjectAndBus, true);
        var (number, app) = Ready(a, agent, window);
        async Task Look() { await using var d = new BusDevice(app.Client.Bus.Link!, Switch); await d.Descriptor(Cancel); }
        var work = new TaskCompletionSource<string?>();
        window.Work = o => o.Deed == AppDeed.Use ? work.Task : Task.FromResult<string?>("");
        var doing = Use(agent, number, "press Search", "press 4");
        a.Wait(() => StateOf(a, number) == AgentAppState.Working);
        Done(Nothing(a.Client.Next(number, "press Search")), a);
        a.Wait(() => a.Client.Apps[0].Words == "press Search");
        var looking = Look();
        a.Client.Answer(Asked(a), true);
        await looking.WaitAsync(Soon, Cancel);

        Give(a, agent, AgentLevel.Minimal);
        // The search goes on, with what it writes into the project.
        await Look();
        app.Device(0).Name = "Found";
        a.Wait(() => a.Device(0).Name == "Found");
        // The window asks before each action.
        Assert.Equal("What Claude (Anna) may do was lowered to \"Minimal\" meanwhile.", Refused(Nothing(a.Client.Next(number, "press 4")), a));
        work.SetResult("");
        Done(doing, a, agent);
        // When it is quiet, the app is closed: at this level it would work in a proposal.
        a.Wait(() => a.Client.Apps.Count == 0);
        Assert.Empty(window.Apps);
        Assert.Equal($"The app {number} is not open any more. Claude (Anna) may not change the project itself. When the app is opened again, it works in a proposal.", Refused(Use(agent, number, "press 4"), a, agent));
        Assert.Equal(0, Opened(Open(agent), a, agent).Number);
    }

    [Fact]
    public async Task Without_the_bus_an_app_stays_open()
    {
        var (a, agent, window) = With(AgentLevel.Full, true);
        var (number, app) = Ready(a, agent, window);
        async Task Look() { await using var d = new BusDevice(app.Client.Bus.Link!, Switch); await d.Descriptor(Cancel); }
        await Look();
        Give(a, agent, AgentLevel.ProjectOnly);
        app.Wait(() => app.Client.May == AgentLevel.ProjectOnly);
        Assert.Equal(Rights.NoBus, await Refused(Look));
        app.Device(0).Name = "Of the app";
        a.Wait(() => a.Device(0).Name == "Of the app");
        Assert.Equal("Use press 3", Done(Use(agent, number, "press 3"), a, agent));
        // Nobody has said yes to this app until now, for with full access nobody is asked.
        Done(Use(agent, number, "leave"), a, agent);
        var opening = Open(agent);
        Assert.Equal("DALI gateway", Asked(a).App);
        // The question goes with the level.
        Give(a, agent, new AgentLevel(Right.Look, BusRight.None));
        Assert.Equal("Claude (Anna) can only look in this session now.", Refused(opening, a, agent));
        a.Wait(() => a.Client.Questions.Count == 0 && a.Client.Apps.Count == 0);
    }

    [Fact]
    public void Its_owner_stops_it()
    {
        var (a, agent, window) = With(AgentLevel.ProjectOnly);
        var (number, _) = Ready(a, agent, window);
        window.Work = o => o.Deed == AppDeed.Use ? new TaskCompletionSource<string?>().Task : Task.FromResult<string?>("");
        var doing = Use(agent, number, "press 3");
        a.Wait(() => StateOf(a, number) == AgentAppState.Working);
        a.Client.Close(a.Client.Apps[0], "That is the wrong one.");
        // The agent hears it at once, and what it had been allowed is over too.
        Assert.Equal("Anna has closed the app DALI gateway: That is the wrong one.", Refused(doing, a, agent));
        a.Wait(() => a.Client.Apps.Count == 0);
        Assert.Contains("That is the wrong one.", Refused(Use(agent, number, "press 3"), a, agent));
        window.Work = null;
        // Somebody else who may change the project can stop it too, but not everybody.
        Ready(a, agent, window);
        var b = Enter("Boris");
        a.Wait(() => a.Client.People.Count == 3);
        b.Wait(() => b.Client.Apps is [{ State: AgentAppState.Ready }]);
        Give(a, b, Right.Draft);
        b.Client.Close(b.Client.Apps[0]);
        b.Wait(() => b.Heard.Contains("refused: Only Anna or a member with full access to the project can close this app."));
        Give(a, b, Right.Work);
        b.Client.Close(b.Client.Apps[0]);
        a.Wait(() => a.Client.Apps.Count == 0);
    }

    [Fact]
    public async Task Its_owner_takes_it_over()
    {
        var (a, agent, window) = With(AgentLevel.ProjectAndBus, true);
        var (number, app) = Ready(a, agent, window);
        var work = new TaskCompletionSource<string?>();
        window.Work = o => o.Deed == AppDeed.Use ? work.Task : Task.FromResult<string?>("");
        var doing = Use(agent, number, "press 3");
        a.Wait(() => StateOf(a, number) == AgentAppState.Working);
        async Task<int> Look(ushort device) { await using var d = new BusDevice(app.Client.Bus.Link!, device); return await d.Descriptor(Cancel); }
        var looking = Look(Switch);
        Asked(a);
        a.Client.Note(number, AgentAppState.Taken);
        Assert.Equal("Anna has taken over the app DALI gateway and goes on there.", Refused(doing, a, agent));
        // Now it is an app of Anna like every other one. Nobody is asked any more, and all that it does is done by Anna.
        Assert.Equal(0x07B0, await looking.WaitAsync(Soon, Cancel));
        a.Wait(() => a.Client.Questions.Count == 0);
        Assert.Equal(0x07B0, await Look(Dimmer));
        app.Wait(() => app.Client.Me is { IsAgent: false });
        app.Device(0).Name = "Of Anna";
        a.Wait(() => a.Client.Steps.Count == 1);
        Assert.Equal("Anna", a.Client.Steps[0].By);
        Assert.Contains("Anna has taken over", Refused(Use(agent, number, "press 3"), a, agent));
        // The agent leaves, or may do less: that changes nothing there.
        Give(a, agent, AgentLevel.Minimal);
        agent.Client.Dispose();
        a.Wait(() => a.Client.People.Count(p => p.Away == null) == 1);
        await Task.Delay(150, Cancel);
        app.Device(1).Name = "Of Anna too";
        app.Client.Arrive();
        a.Wait(() => a.Device(1).Name == "Of Anna too");
        Assert.Equal(AgentAppState.Taken, StateOf(a, number));
        a.Client.Note(number, AgentAppState.Closing);
        a.Wait(() => a.Client.Apps.Count == 0);
    }

    /// <summary>The agent asks the user to do something that it cannot do, and goes on after that.</summary>
    [Fact]
    public void The_user_does_a_part_of_it()
    {
        var (a, agent, window) = With(AgentLevel.ProjectOnly);
        var (number, app) = Ready(a, agent, window);
        var work = new TaskCompletionSource<string?>();
        window.Work = o => o.Deed == AppDeed.Use ? work.Task : Task.FromResult<string?>("");
        var doing = Use(agent, number, "ask Type in the password");
        a.Wait(() => StateOf(a, number) == AgentAppState.Working);
        a.Client.Note(number, AgentAppState.Lent, "Type in the password");
        a.Wait(() => StateOf(a, number) == AgentAppState.Lent);
        Assert.Equal("Type in the password", a.Client.Apps[0].Words);
        app.Wait(() => app.Client.Me is { IsAgent: false });
        app.Device(0).Name = "Of Anna";
        a.Wait(() => a.Client.Steps.Count == 1);
        Assert.False(doing.IsCompleted);
        Assert.Equal("Anna does something in the app now.", Refused(Use(agent, number, "press 3"), a, agent));
        Done(Nothing(a.Client.Next(number, "")), a, agent);
        app.Wait(() => app.Client.Me is { IsAgent: true });
        app.Device(1).Name = "Of the agent";
        app.Client.Arrive();
        a.Wait(() => a.Client.Steps.Count == 2);
        Assert.Equal(["Anna", "Claude (Anna)"], a.Client.Steps.Select(s => s.By));
        work.SetResult("done");
        Assert.Equal("done", Done(doing, a, agent));
    }

    // ------------------------------------------------------------ who goes

    [Fact]
    public void Who_leaves_takes_the_app_along()
    {
        _store.MostAlone = TimeSpan.FromMilliseconds(300);
        var (a, agent, window) = With(AgentLevel.ProjectOnly);
        var (number, _) = Ready(a, agent, window);
        // The app itself, as when it has crashed.
        window.Last.Client.Dispose();
        a.Wait(() => a.Client.Apps.Count == 0);
        Assert.Equal($"The app {number} is not open any more. The app was closed in the window of Anna.", Refused(Use(agent, number, "press 3"), a, agent));

        // A line that breaks for a moment changes nothing.
        number = Ready(a, agent, window).Number;
        agent.Client.Cut();
        agent.Wait(() => agent.Backs == 1);
        Assert.Equal("Use press 3", Done(Use(agent, number, "press 3"), a, agent));
        // Its program was ended, and nobody will give the app back.
        agent.Client.Dispose();
        a.Wait(() => a.Client.Apps.Count == 0);
        Assert.Empty(window.Apps);

        // The window goes, while something is being done there.
        agent = Invited(a, AgentLevel.ProjectOnly);
        number = Ready(a, agent, window).Number;
        window.Work = _ => new TaskCompletionSource<string?>().Task;
        var doing = Use(agent, number, "press 3");
        a.Wait(() => StateOf(a, number) == AgentAppState.Working);
        a.Client.Dispose();
        Assert.Equal("The window of Anna that the app ran in was closed.", Refused(doing, agent));
        agent.Wait(() => agent.Client.Apps.Count == 0);
    }

    [Fact]
    public void An_app_goes_with_its_proposal()
    {
        var (a, agent, window) = With(AgentLevel.Minimal);
        var opening = Open(agent);
        a.Client.Answer(Asked(a), true);
        Done(opening, a, agent);
        var draft = agent.Client.BeginDraft("Gateway");
        var number = Opened(Open(agent, draft: draft.Number), a, agent).Number;
        // It works there, whatever it does in the project itself.
        Assert.Equal(draft.Number, Assert.Single(a.Client.Apps).Draft);
        window.Last.Device(0).Name = "Of the app";
        window.Last.Client.Arrive();
        // The agent does less than that now. What the app does there is refused as well.
        Give(a, agent, new AgentLevel(Right.Look, BusRight.None));
        a.Wait(() => a.Client.Apps.Count == 0);
        Give(a, agent, AgentLevel.Minimal);
        number = Opened(Open(agent, draft: draft.Number), a, agent).Number;
        Assert.Equal("Of the app", window.Last.Device(0).Name);
        a.Client.ThrowAway(a.Client.Drafts.Single(), "I do it myself.");
        a.Wait(() => a.Client.Apps.Count == 0);
        Assert.Empty(window.Apps);
        Assert.StartsWith($"The app {number} is not open any more. The proposal that the app worked in is over.", Refused(Use(agent, number, "press 3"), a, agent));
    }
}
