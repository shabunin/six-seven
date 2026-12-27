using System.Diagnostics;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Knx.Ets.Sdk;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>An agent works in the panel of an app, and the user looks on. The app is the one of the made-up gateway.</summary>
public sealed partial class WindowTests
{
    private const string NoBus = "There is no connection to the bus";
    private const string InOffice = "Gateway for 1.1.20 Gateway in the office", InHall = "Gateway for 1.1.21 Gateway in the hall";

    /// <summary>What Anna was asked. She says yes to all, unless a test wants something else.</summary>
    private readonly List<string> _asked = [];
    private readonly HashSet<int> _answered = [];
    private Func<SessionQuestion, bool> _says = _ => true;

    /// <summary>Both gateways, as in <see cref="WithGateways"/>.</summary>
    private static VirtualBus GatewayBus() => new() { Devices = { VirtualGateway.At(0x1114, (0, 6, 1), (1, 6, 2), (5, 1, 0)), VirtualGateway.At(0x1115, (3, 6, 0)) } };

    /// <summary>The sample with its two gateways is in a session, and an agent of Anna is there. No app is waited for longer than it needs.</summary>
    private void WithAgent(AgentLevel level, Action<SessionClient> test, VirtualBus? bus = null, bool hasHelp = false) => WithAgents(() =>
    {
        using var agent = Come("Claude", level);
        test(agent);
    }, bus, hasHelp);

    private void WithAgents(Action test, VirtualBus? bus = null, bool hasHelp = false) => With(() =>
    {
        var usual = (PanelHand.Way, StagedApp.Calm, StagedApp.CalmOnBus);
        (PanelHand.Way, StagedApp.Calm, StagedApp.CalmOnBus) = (TimeSpan.Zero, TimeSpan.FromMilliseconds(80), TimeSpan.FromMilliseconds(250));
        using var at = bus == null ? null : new VirtualInterface(bus);
        try
        {
            (_window.StartSession, _window.Person) = (Serve, "Anna");
            _window.Sessions.Calm = TimeSpan.FromMilliseconds(400);
            Directory.CreateDirectory(AgentsFolder);
            _window.Add(TestApps.PackGateway(_folder, help: hasHelp ? HelpTests.Sample() : null, hasHelp: hasHelp));
            _window.Show(ProjectWorkspace.Of(GatewaySample.Open()));
            _window.BeginSession("sample");
            Settle();
            if (at != null)
            {
                _window.Bus.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
                Until(() => _window.Bus.Info.IsOn);
            }
            test();
        }
        finally
        {
            if (at != null) _window.Bus.Close();
            // Something may still begin while others end.
            lock (_serverLock) foreach (var s in _draftServers) s.Dispose();
            _server?.Dispose();
            (PanelHand.Way, StagedApp.Calm, StagedApp.CalmOnBus) = usual;
        }
    });

    private string AgentsFolder => Path.Combine(_folder, "agent");

    /// <summary>What comes of something that an agent wants, while Anna answers what she is asked.</summary>
    private string Done(SessionClient agent, Task<string?> order) => Meanwhile(order, agent.Pump) ?? "";

    /// <summary>Waits for something. The window works meanwhile, and Anna answers.</summary>
    private T Meanwhile<T>(Task<T> doing, Action? also = null)
    {
        for (var time = Stopwatch.StartNew(); !doing.IsCompleted; Thread.Sleep(5))
        {
            Settle();
            also?.Invoke();
            foreach (var q in _window.Session?.Questions.ToList() ?? [])
                // It stays there until the session has heard the answer.
                if (_window.Session!.IsAsked(q) && _answered.Add(q.Id)) { _asked.Add(q.What); _window.Session.Answer(q, _says(q)); }
            Assert.True(time.Elapsed.TotalSeconds < 30, $"Nothing has come of it.\n{Text}");
        }
        Settle();
        return doing.GetAwaiter().GetResult();
    }

    private AppOrder Opening(string device, string app = "", int draft = 0) => new(AppDeed.Open) { App = app, Device = device, Draft = draft, Folder = AgentsFolder, Computer = Environment.MachineName };
    private AppAnswer OpenApp(SessionClient agent, string device = "1.1.20", string app = "", int draft = 0) => AppAnswer.Of(Done(agent, agent.ForApp(Opening(device, app, draft))));
    private static async Task<string?> Begin(SessionClient agent, int app, params string[] actions) => AppAnswer.Of((await agent.ForApp(new(AppDeed.Use) { Number = app, Actions = actions }))!).Text;
    private string Use(SessionClient agent, int app, params string[] actions) => Done(agent, Begin(agent, app, actions));
    private string Read(SessionClient agent, int app, string? what = "") => AppAnswer.Of(Done(agent, agent.ForApp(new(AppDeed.Use) { Number = app, Read = what }))).Text;
    private void GiveBack(SessionClient agent, int app)
    {
        var end = AppAnswer.Of(Done(agent, agent.ForApp(new(AppDeed.Use) { Number = app, Actions = ["leave"] })));
        Assert.True(end is { IsOver: true, HasFailed: false }, end.Text);
    }
    private string Refused(SessionClient agent, Task<string?> order) => Assert.ThrowsAny<ValueException>(() => Done(agent, order)).Message;

    private ProjectView.AgentPanel[] AgentPanels => [.. _window.WorkPanels.Select(p => p.Agent).OfType<ProjectView.AgentPanel>()];
    /// <summary>The only app of an agent that is in the window.</summary>
    private ProjectView.AgentPanel ItsPanel => Assert.Single(AgentPanels);
    private object? Setting(string name, int gateway = 20) => Setting(_window.Model!.Model, gateway, name);

    /// <summary>The point of the user's window where something of an app is seen.</summary>
    private static Point InApp(ProjectView.AgentPanel a, Func<FrameworkElement, bool> which)
    {
        var stage = a.App.Stage;
        var at = a.App.Dispatcher.Invoke(() =>
        {
            var e = stage.Windows.Select(w => HwndSource.FromHwnd(w.Handle)?.RootVisual).OfType<UIElement>().SelectMany(Below).OfType<FrameworkElement>().First(x => x.IsVisible && which(x));
            return e.PointToScreen(new(e.ActualWidth / 2, e.ActualHeight / 2));
        });
        var scale = 1000.0 / stage.FromView(1000, 1000).X;
        return a.Page.Stage.PointToScreen(new(at.X * scale, at.Y * scale));
    }

    /// <summary>Presses the cross in the head of its panel.</summary>
    private void Close(ProjectView.AgentPanel a) => Click(Below(a.Panel!.Body).OfType<ToolButton>().Single(b => Equals(b.ToolTip, "Close panel")));

    // ------------------------------------------------------------ from start to end

    [Fact]
    public void An_agent_sets_up_a_gateway_in_the_panel_of_its_app()
    {
        var bus = GatewayBus();
        WithAgent(AgentLevel.ProjectAndBus, agent =>
        {
            Assert.Equal("- Gateway, for 1.1.20 Gateway in the office; 1.1.21 Gateway in the hall", Done(agent, agent.ForApp(new(AppDeed.List))));
            var app = OpenApp(agent);
            Assert.Equal([$"use the app {InOffice}"], _asked);
            Assert.StartsWith("""
                - Gateway 1.1.20 in Sample
                1 tab "General" (open)
                2 tab "Lamps"
                3 tab "Groups"
                4 tab "Service"
                5 tab "Parts"
                6 field "Name" = Gateway
                7 choice "Operation" = All lamps together (All lamps together | In groups)
                - Status light
                8 radio "Green" (on)
                """, app.Text);
            Assert.Equal(("Gateway 1.1.20: Claude (Anna)", "In use by Claude (Anna)"), (ItsPanel.Title, ItsPanel.Page.Words.Text));
            CaptureDemo(_frame, "agent-app");

            // Fields that lead to the project.
            Assert.StartsWith("Changed in the project: “Change parameters of device” (3 times)\n6 field \"Name\" = Office\n7 choice \"Operation\" = In groups",
                Use(agent, app.Number, "set \"Name\" = Office", "set 7 = In groups", "press \"Orange\"", "press \"More\""));
            Assert.Equal(("Office", 1u), (Setting("name"), Setting("operation")));
            var steps = _window.Session!.Steps.Where(s => s.IsStanding).ToList();
            Assert.Equal((3, Claude), (steps.Count, string.Join(", ", steps.Select(s => s.By).Distinct())));

            // One yes counts for all that it does with its device.
            Use(agent, app.Number, "press \"Lamps\"");
            var found = Use(agent, app.Number, "press \"Search\"");
            Assert.Contains("telegrams were sent.\n", found);
            Assert.Contains("- 3 lamps found\n", found);
            Assert.Contains("row 5 | Emergency | Lamp 5 | 0", found);
            Assert.Equal(["give the app Gateway access to 1.1.20 Gateway in the office"], _asked[1..]);
            Assert.All(bus.Said.Where(t => !t.IsGroup), t => Assert.Contains((ushort)0x1114, new[] { t.Source, t.Destination }));
            CaptureDemo(_frame, "agent-lamps");

            // A table, a menu, a window of its own, and something that only the mouse can do.
            // Before it may stand what the app has changed a little after the search.
            Assert.EndsWith("27 row 5 | Emergency | Exit | 4 (chosen)", Use(agent, app.Number, "set \"Lamp 5\"/Name = Exit", "set \"Exit\"/Group = 4"));
            Assert.Contains("\"Remove\"", Use(agent, app.Number, "menu \"Lamp 0\""));
            Use(agent, app.Number, "press \"Remove\"", "double \"Lamp 1\"", "set \"Name\" = Desk", "press \"OK\"", "press \"Groups\"");
            var moved = Use(agent, app.Number, "drag \"Desk\" to \"Group 1\"");
            Assert.Equal("TEST-2 lamps-1.1.20: 1;LED;1;Desk 5;Emergency;4;Exit", Kept(_window.Model!.Model));
            Assert.Contains("row 1 Desk", moved);

            // A question of the app is answered in the same way.
            Assert.Contains("Window \"Gateway\", to be answered before the app goes on:", Use(agent, app.Number, "press \"General\"", "press \"Restore defaults\""));
            Assert.Contains("Changed in the project: “Defaults of the gateway”\nWindow \"Gateway\" is closed.", Use(agent, app.Number, "press \"Yes\""));
            Assert.Equal("Gateway", Setting("name"));

            GiveBack(agent, app.Number);
            Until(() => AgentPanels.Length == 0 && _window.Session.Apps.Count == 0);
            Assert.Equal(2, _asked.Count);
            Assert.DoesNotContain(Logged, l => l.StartsWith("ERROR", StringComparison.Ordinal));
        }, bus);
    }

    /// <summary>With less than the project itself an app works in a proposal. It has no bus there, and what it keeps for the user stays as it is.</summary>
    [Fact]
    public void An_agent_with_few_rights_works_in_a_proposal() => WithAgent(AgentLevel.Minimal, agent =>
    {
        // It has to begin one before that. The app is asked for only once.
        Assert.Equal(0, OpenApp(agent).Number);
        var draft = agent.BeginDraft("Set up the gateway");
        var app = OpenApp(agent, draft: draft.Number);
        Assert.Single(_asked);
        Assert.Equal("In use by Claude (Anna) (proposal)", ItsPanel.Page.Words.Text);
        Assert.StartsWith("Changed in the proposal: “Change parameters of device”", Use(agent, app.Number, "set \"Name\" = Proposed", "press \"Lamps\"", "press \"Short names\""));
        Assert.Contains(NoBus, Use(agent, app.Number, "press \"Search\""));
        GiveBack(agent, app.Number);
        Assert.Equal(("Gateway", "", 0, false), (Setting("name"), Kept(_window.Model!.Model), _window.Session!.Steps.Count, _window.Model.File.IsChanged));
        Assert.Null(_window.Runtime.Settings.Load("TEST-2", true));
        // It waits for a yes like every other proposal.
        using (var there = SessionClient.Attach(_window.Sessions, draft.Name, "Claude", "agent", _ => { }, pass: agent.Pass)) there.SetReady(true, "Only its name.");
        Until(() => NoticesNow.Length > 0);
        InWindow<MergeWindow>(() => Answer("Review Changes…"), w => Click(w.Ok));
        Until(() => Setting("name") is "Proposed");
    }, GatewayBus());

    [Theory]
    [InlineData(BusRight.None, NoBus, 1)]
    [InlineData(BusRight.Ask, "3 lamps found", 2)]
    [InlineData(BusRight.Free, "3 lamps found", 0)]
    public void An_app_reaches_the_bus_as_far_as_its_agent_does(BusRight right, string found, int asked) => WithAgent(new(Right.Work, right), agent =>
    {
        var app = OpenApp(agent);
        Assert.Contains($"- {found}", Use(agent, app.Number, "press \"Lamps\"", "press \"Search\""));
        Assert.Equal(asked, _asked.Count);
        // Another device than its own it never reaches.
        var other = Use(agent, app.Number, "press \"Service\"", "press \"Ask the other gateway\"");
        Assert.Contains(right == BusRight.None ? NoBus : "The gateway does not answer: ", other);
        Assert.Equal(asked, _asked.Count);
    }, GatewayBus());

    [Fact]
    public void A_no_keeps_the_app_from_its_device() => WithAgent(AgentLevel.ProjectAndBus, agent =>
    {
        _says = q => q.App == "Gateway" && !q.What.StartsWith("let", StringComparison.Ordinal);
        var app = OpenApp(agent);
        Assert.Contains("- The gateway does not answer: Anna does not want that", Use(agent, app.Number, "press \"Lamps\"", "press \"Search\""));
        // It can be tried again, and is asked again then.
        _says = _ => true;
        Assert.Contains("- 3 lamps found", Use(agent, app.Number, "press \"Search\""));
        Assert.Equal(3, _asked.Count);
    }, GatewayBus());

    // ------------------------------------------------------------ the user and the agent

    /// <summary>All of a question is seen where it is answered: which agent and which app, what is there, and what the yes is good for.</summary>
    [Fact]
    public void The_user_is_asked_about_an_app_in_the_window()
    {
        var bus = new VirtualBus { Devices = { new VirtualDevice(0x1101) { Groups = { [1] = [0] } } } };
        WithAgent(AgentLevel.ProjectAndBus, agent =>
        {
            string Asked(Task<string?> order)
            {
                Until(() => { agent.Pump(); return NoticesNow.Any(n => n.Contains(" requests permission to ", StringComparison.Ordinal)); });
                Assert.False(order.IsCompleted);
                return NoticesNow.Single(n => n.Contains(" requests permission to ", StringComparison.Ordinal));
            }
            string? After(Task<string?> order) { Until(() => { agent.Pump(); return order.IsCompleted; }); return order.GetAwaiter().GetResult(); }

            _window.Add(TestApps.PackList(_folder));
            var opening = agent.ForApp(Opening("", "Address list"));
            Assert.Equal($"""
                Warning: Claude (Anna) requests permission to use the app Address list.
                The app is a third-party program with access to files and the network. The agent can only select files in {AgentsFolder}. The permission applies to this agent and this app.
                """, Asked(opening));
            CaptureDemo(_frame, "agent-wants-app");
            Answer("Allow");
            var app = AppAnswer.Of(After(opening)!);
            Assert.StartsWith("1 button \"Read values\"", app.Text);

            var sending = Begin(agent, app.Number, "press \"Kitchen\"", "press \"Switch\"", "press \"Switch on\"", "wait for \"0/0/1 \"");
            Assert.Equal("""
                Warning: Claude (Anna) requests permission to give the app Address list access to 0/0/1.
                0/0/1 Kitchen: sending of values by the app
                The data written by the app cannot be checked. The permission applies to this address until the agent closes the app.
                """, Asked(sending));
            CaptureDemo(_frame, "agent-app-sends");
            Answer("Deny");
            Assert.Contains("- 0/0/1 was not sent: Anna does not want that", After(sending));
            Assert.DoesNotContain(bus.Said, t => t.IsGroup);
            GiveBack(agent, app.Number);
            Assert.Empty(_asked);
        }, bus);
    }

    [Fact]
    public void The_user_takes_over_what_an_agent_has_begun() => WithAgent(AgentLevel.Full, agent =>
    {
        var app = OpenApp(agent);
        var panel = ItsPanel;
        // Somebody who only looks on cannot do anything there.
        ClickAt(InApp(panel, e => e is TextBox { Name: "NameBox" }));
        Type("No");
        Assert.Equal("Gateway", Setting("name"));
        var doing = Begin(agent, app.Number, "press \"Service\"", "press \"Count slowly\"", "wait for \"Counted\"", "press \"General\"");
        Until(() => panel.Page.Words.Text == "Claude (Anna) waits for “Counted”");
        Click(panel.Page.TakeButton);
        Assert.Equal("Anna has taken over the app Gateway and goes on there.", Refused(agent, doing));
        Until(() => panel.Page.Words.Text == "Taken over from Claude (Anna).");
        Assert.Contains("Anna has taken over", Refused(agent, Begin(agent, app.Number, "press \"General\"")));
        Assert.Equal($"Anna works in the app {InOffice} now, and only one can do that at a time.", Refused(agent, agent.ForApp(Opening("1.1.20"))));
        // It has not the name of the agent any more, neither in its heading nor on the tab of the view.
        Assert.Equal(("Gateway 1.1.20", "Gateway 1.1.20"), (panel.Title, panel.Panel!.Switcher!.Content));
        Assert.DoesNotContain("Claude", _window.PanelsOf(_window.Work[_window.WorkIndex]));
        CaptureDemo(_frame, "agent-taken");
        // From now on it is an app of Anna's like every other one.
        ClickAt(InApp(panel, e => e is TabItem { Header: "General" }));
        ClickAt(InApp(panel, e => e is TextBox { Name: "NameBox" }), 2);
        Type("Anna");
        ClickAt(InApp(panel, e => e is ToggleButton { Content: "More" }));
        Until(() => Setting("name") is "Anna");
        Until(() => _window.Session!.Steps.LastOrDefault() is { IsWaiting: false, By: "Anna" });
        Close(panel);
        Until(() => AgentPanels.Length == 0 && _window.Session!.Apps.Count == 0);
        Assert.Equal("Anna", Setting("name"));
    });

    [Fact]
    public void The_user_stops_an_agent_in_an_app() => WithAgent(AgentLevel.ProjectOnly, agent =>
    {
        var app = OpenApp(agent);
        var doing = Begin(agent, app.Number, "set \"Name\" = Half", "press \"Service\"", "press \"Count slowly\"", "wait for \"Counted\"");
        Until(() => ItsPanel.Page.Words.Text == "Claude (Anna) waits for “Counted”");
        Click(ItsPanel.Page.StopButton);
        Assert.Equal("Anna has closed the app Gateway.", Refused(agent, doing));
        Until(() => AgentPanels.Length == 0 && _window.Session!.Apps.Count == 0);
        // What it has done stays, and can be taken back like all that it does.
        Until(() => Setting("name") is "Half");
        // It has to ask again, and the cross in the head of the panel does the same as the button.
        Assert.NotEqual(0, OpenApp(agent).Number);
        Assert.Equal(2, _asked.Count);
        Close(ItsPanel);
        Until(() => AgentPanels.Length == 0 && _window.Session!.Apps.Count == 0);
        Assert.Contains("Anna has closed the app Gateway.", Refused(agent, Begin(agent, app.Number + 1, "press \"More\"")));
    });

    /// <summary>A password is typed in by the user. The agent neither writes nor reads it.</summary>
    [Fact]
    public void An_agent_asks_the_user_to_do_a_part() => WithAgent(AgentLevel.Full, agent =>
    {
        var app = OpenApp(agent);
        var panel = ItsPanel;
        Assert.Contains("password \"Password of the gateway\" (empty, only the user fills it in)", Use(agent, app.Number, "press \"Service\""));
        Assert.StartsWith("Only the user can do that with ", Use(agent, app.Number, "set \"Password of the gateway\" = 1234"));
        // Nor with keys, when it is in the field by them.
        Assert.StartsWith("2 of 3 were done. key 1: Only the user", Use(agent, app.Number, "press \"Service\"", "key Tab 3", "key 1"));

        var doing = Begin(agent, app.Number, "ask Type in the password, and press “Set password”.", "press \"General\"", "press \"Service\"");
        Until(() => NoticesNow.Length > 0);
        Assert.Equal([$"Warning: Claude (Anna) requests an action in the app {InOffice}: Type in the password, and press “Set password”."], NoticesNow);
        Assert.Equal("Request of Claude (Anna): Type in the password, and press “Set password”.", panel.Page.Words.Text);
        CaptureDemo(_frame, "agent-asks");
        ClickAt(InApp(panel, e => e is PasswordBox));
        Type("secret");
        ClickAt(InApp(panel, e => e is Button { Content: "Set password" }));
        Until(() => panel.App.Dispatcher.Invoke(() => Roots(panel).SelectMany(Below).OfType<TextBlock>().Any(t => t.Text == "The password is set")));
        Click(panel.Page.DoneButton);
        var told = Done(agent, doing);
        Assert.Contains("password \"Password of the gateway\" (filled, only the user fills it in)", told);
        Assert.Contains("- The password is set", told);
        Assert.DoesNotContain("secret", told + Read(agent, app.Number));
        // Asked for by its number, the field says what its page says of it, and no more.
        var field = System.Text.RegularExpressions.Regex.Match(told, """^(\d+) password "Password of the gateway" \(filled, only the user fills it in\)$""", System.Text.RegularExpressions.RegexOptions.Multiline);
        Assert.Equal(field.Value, Read(agent, app.Number, field.Groups[1].Value));
        Assert.Equal("In use by Claude (Anna)", panel.Page.Words.Text);
        Assert.Empty(NoticesNow);

        doing = Begin(agent, app.Number, "ask Type in another one.", "press \"General\"");
        Until(() => panel.Page.NotButton.IsVisible);
        Click(panel.Page.NotButton);
        Assert.StartsWith("Nothing was done. ask Type in another one.: Anna does not want to do that.", Done(agent, doing));
    });

    private static IEnumerable<UIElement> Roots(ProjectView.AgentPanel a) => a.App.Stage.Windows.Select(w => HwndSource.FromHwnd(w.Handle)?.RootVisual).OfType<UIElement>();

    /// <summary>What runs comes to its end. The next action is refused already.</summary>
    [Fact]
    public void A_level_is_lowered_during_a_search()
    {
        var bus = GatewayBus();
        using var isAtTen = new ManualResetEventSlim();
        using var goesOn = new ManualResetEventSlim();
        var gateway = bus.Devices[0].Functions[(5, 200)];
        bus.Devices[0].Functions[(5, 200)] = asked =>
        {
            if (asked is [0, 1, 10]) { isAtTen.Set(); goesOn.Wait(5000); }
            return gateway(asked);
        };
        WithAgent(AgentLevel.ProjectAndBus, agent =>
        {
            var app = OpenApp(agent);
            var doing = Begin(agent, app.Number, "press \"Lamps\"", "press \"Search\"", "press \"Short names\"");
            Until(() => _window.Session!.Questions.Count > 0);
            _window.Session!.Answer(_window.Session.Questions[0], true);
            Until(() => isAtTen.IsSet);
            _window.Session.Allow(_window.Session.People.Single(p => p.IsAgent), AgentLevel.ProjectOnly);
            Until(() => _window.Session.People.Single(p => p.IsAgent).May == AgentLevel.ProjectOnly);
            goesOn.Set();
            var said = Done(agent, doing);
            Assert.StartsWith("2 of 3 were done. press \"Short names\": What Claude (Anna) may do was lowered to \"Project\" meanwhile.", said);
            Assert.Contains("- 3 lamps found", said);
            // After that it goes on with what it may do now, as soon as the app has come to rest.
            Assert.Contains("What goes on in the app comes to its end first.", Refused(agent, Begin(agent, app.Number, "press \"Short names\"")));
            Thread.Sleep(2 * _window.Sessions.Calm);
            Assert.Contains("(on)", Use(agent, app.Number, "press \"Short names\""));
            Assert.Contains(NoBus, Use(agent, app.Number, "press \"Search\""));
        }, bus);
    }

    // ------------------------------------------------------------ what goes wrong

    [Fact]
    public void An_app_that_hangs_or_makes_mistakes_keeps_nobody_else_waiting() => WithAgent(AgentLevel.Full, agent =>
    {
        var app = OpenApp(agent);
        Assert.StartsWith("The app has made a mistake: System.InvalidOperationException: The app has made a mistake.", Use(agent, app.Number, "press \"Service\"", "press \"Make a mistake\""));
        // Only this one gets so little time. On a busy computer an app that works can need as long for its first mistake.
        var usual = StagedApp.MostSilence;
        // It hangs until the user is done, however long that takes on a busy computer.
        using var goesOn = new ManualResetEventSlim();
        Task awake;
        try
        {
            AppContext.SetData("GatewayApp.GoesOn", goesOn);
            StagedApp.MostSilence = TimeSpan.FromSeconds(1.5);
            Assert.Equal("Nothing was done. press \"Hang\": The app does not answer since 2 seconds. It is busy, or it hangs. Look again later, or give it back.", Use(agent, app.Number, "press \"Hang\"", "press \"General\""));
            awake = ItsPanel.App.Dispatcher.InvokeAsync(() => { }).Task;
            // The user goes on meanwhile.
            Select("1.1.1");
            Write(BoxOf("Name"), "Kitchen");
            Press(Enter);
            Assert.Contains("1.1.1  Kitchen", Text);
            Assert.False(awake.IsCompleted);
        }
        finally
        {
            StagedApp.MostSilence = usual;
            AppContext.SetData("GatewayApp.GoesOn", null);
            goesOn.Set();
        }
        Until(() => awake.IsCompleted, 2000);
        Assert.Contains("- Awake again", Read(agent, app.Number));
        // One that makes mistakes at the end is closed all the same.
        Use(agent, app.Number, "press \"Fail at the end\"");
        GiveBack(agent, app.Number);
        Until(() => AgentPanels.Length == 0 && _window.Session!.Apps.Count == 0);
    });

    [Fact]
    public void An_app_that_hangs_can_be_stopped() => WithAgent(AgentLevel.Full, agent =>
    {
        var app = OpenApp(agent);
        var doing = Begin(agent, app.Number, "press \"Service\"", "press \"Hang\"");
        Until(() => ItsPanel.Page.Words.Text == "Claude (Anna) presses “Hang”");
        Thread.Sleep(100);
        Click(ItsPanel.Page.StopButton);
        Assert.Equal("Anna has closed the app Gateway.", Refused(agent, doing));
        Until(() => AgentPanels.Length == 0 && _window.Session!.Apps.Count == 0, 3000);
    });

    /// <summary>The project is closed in the middle of it. What was done until then is in the session.</summary>
    [Fact]
    public void An_app_ends_with_its_window() => WithAgent(AgentLevel.Full, agent =>
    {
        var app = OpenApp(agent);
        Use(agent, app.Number, "set \"Name\" = Before", "press \"Service\"");
        var doing = Begin(agent, app.Number, "press \"Count slowly\"", "wait for \"Counted\"");
        Until(() => ItsPanel.Page.Words.Text == "Claude (Anna) waits for “Counted”");
        Assert.True(_window.CloseProject());
        Assert.Equal("The app was closed in the window of Anna.", Refused(agent, doing));
        Assert.Contains("none is open in the session sample now", Refused(agent, agent.ForApp(Opening("1.1.20"))));
        Assert.Equal("Before", Setting(new Model(agent.File), 20, "name"));
    });

    // ------------------------------------------------------------ several of them

    [Fact]
    public void Two_agents_work_in_apps_at_the_same_time() => WithAgent(AgentLevel.Full, agent =>
    {
        using var second = Come("Codex", AgentLevel.Full);
        var app = OpenApp(agent);
        // Only one works in a panel at a time.
        Assert.Equal($"Claude (Anna) works in the app {InOffice} now, and only one can do that at a time.", Refused(second, second.ForApp(Opening("1.1.20"))));
        Assert.Contains("No app", Refused(second, Begin(second, app.Number, "press \"More\"")));
        var other = OpenApp(second, "1.1.21");
        Assert.Contains("Gateway 1.1.21 in Sample", other.Text);
        Assert.Equal(["Gateway 1.1.20: Claude (Anna)", "Gateway 1.1.21: Codex (Anna)"], AgentPanels.Select(a => a.Title).Order());
        var both = Task.WhenAll(Begin(agent, app.Number, "set \"Name\" = Office", "press \"More\"", "set \"Emergency lamps\" = on"), Begin(second, other.Number, "set \"Name\" = Hall", "press \"More\"", "set \"Emergency lamps\" = on"));
        Until(() => { agent.Pump(); second.Pump(); return both.IsCompleted; }, 3000);
        Until(() => (Setting("name"), Setting("emergency"), Setting("name", 21), Setting("emergency", 21)) is ("Office", 1u, "Hall", 1u));
        Assert.Equal(["Claude (Anna) 2", "Codex (Anna) 2"], _window.Session!.Steps.CountBy(s => s.By).Select(b => $"{b.Key} {b.Value}").Order());
        CaptureDemo(_frame, "agent-two");
        GiveBack(second, other.Number);
        // The first one has finished, so the second gets it now.
        GiveBack(agent, app.Number);
        Assert.Contains("field \"Name\" = Office", OpenApp(second).Text);
    });

    // ------------------------------------------------------------ files, later changes, undo

    [Fact]
    public void The_files_of_an_app_are_those_of_the_agent() => WithAgent(AgentLevel.Full, agent =>
    {
        File.WriteAllText(Path.Combine(AgentsFolder, "hall.lamps"), "3;LED;2;Door\n4;LED;0;Window");
        File.WriteAllText(Path.Combine(_folder, "secret.lamps"), "1;LED;1;Secret");
        var app = OpenApp(agent);
        var window = Use(agent, app.Number, "press \"Lamps\"", "press \"Import…\"");
        Assert.Contains("Window \"Import lamps\", to be answered before the app goes on:", window);
        Assert.Contains("hall.lamps", window);
        Assert.DoesNotContain("secret", window);
        // It does not get to what lies elsewhere, by whichever name.
        foreach (var name in new[] { "../secret.lamps", Path.Combine(_folder, "secret.lamps") })
        {
            Assert.Contains("Window \"Import lamps\"", Use(agent, app.Number, $"set \"File name\" = {name}", "press \"Open\""));
            Assert.DoesNotContain("Secret", Use(agent, app.Number, "press \"OK\""));
        }
        Assert.Contains("- 2 lamps imported", Use(agent, app.Number, "set \"File name\" = hall.lamps", "press \"Open\""));
        Use(agent, app.Number, "press \"Export…\"", "set \"File name\" = out.lamps", "press \"Save\"");
        Assert.Equal("3;LED;2;Door\n4;LED;0;Window", File.ReadAllText(Path.Combine(AgentsFolder, "out.lamps")));
    });

    [Fact]
    public void What_an_app_does_later_is_told_with_the_next_answer() => WithAgent(AgentLevel.ProjectOnly, agent =>
    {
        var (app, asked) = (OpenApp(agent), new List<string>());
        Assert.StartsWith("The panel is another one now:\n", Use(agent, app.Number, "press \"Service\""));
        Assert.Equal("Nothing has changed.", Use(agent, app.Number, "press \"Change later\""));
        // From another thread, and when the button is long done.
        Until(() => Setting("name") is "Changed later");
        Assert.Equal("Changed in the project: “Change parameters of device”\nNothing else has changed.", Read(agent, app.Number, null));
        Assert.Contains("field \"Name\" = Changed later", Use(agent, app.Number, "press \"General\""));
        Assert.Equal(Claude, _window.Session!.Steps.Last().By);
        // So does a message from there. It stands in the panel, and nobody asks the user.
        Portable.Windows.HiddenHost.Answer = text => { asked.Add(text); return null; };
        try
        {
            var said = Use(agent, app.Number, "press \"Service\"", "press \"Say it later\"", "wait for \"has started again\" 20");
            Assert.Contains("Window \"Gateway\":\n- The gateway has started again. Look at its lamps?\n", said);
            Assert.Contains("- The answer was Yes", Use(agent, app.Number, "press \"Yes\"", "wait for \"The answer was\" 20"));
            Assert.Empty(asked);
        }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        // And one waits for it with the text that is to come.
        Assert.Contains("- Counted", Use(agent, app.Number, "press \"Service\"", "press \"Count slowly\"", "wait until \"Counting\" is gone"));
        Assert.StartsWith("Nothing was done. wait for \"Never\" 0.3: \"Never\" has not come after 0 seconds.", Use(agent, app.Number, "wait for \"Never\" 0.3", "press \"General\""));
    });

    /// <summary>Some apps want to know something before they have a panel. That is answered like every other window of an app.</summary>
    [Theory]
    [InlineData("OK")]
    [InlineData("Cancel")]
    public void An_app_asks_something_before_its_panel_is_there(string answer) => WithAgent(AgentLevel.ProjectOnly, agent =>
    {
        GatewaySample.Gateway(_window.Model!.Model, 20).Comment = "new";
        Settle();
        var app = OpenApp(agent);
        Assert.Equal("Window \"New gateway\", to be answered before the app goes on:\n- How is the gateway mounted?\n1 radio \"Upright\" (on)\n2 radio \"Lying\"\n3 button \"OK\"\n4 button \"Cancel\"", app.Text);
        Assert.StartsWith("Window \"New gateway\" has to be answered first.", Use(agent, app.Number, "leave"));
        var end = AppAnswer.Of(Done(agent, agent.ForApp(new(AppDeed.Use) { Number = app.Number, Actions = ["press \"Lying\"", $"press \"{answer}\""] })));
        if (answer == "OK")
        {
            Assert.False(end.HasFailed || end.IsOver, end.Text);
            Assert.StartsWith("Changed in the project: “Change comment of device”\nWindow \"New gateway\" is closed.\n- Gateway 1.1.20 in Sample\n5 tab \"General\" (open)\n", end.Text);
            Assert.Equal("lying", GatewaySample.Gateway(_window.Model.Model, 20).Comment);
            GiveBack(agent, app.Number);
            return;
        }
        Assert.Equal((true, true), (end.HasFailed, end.IsOver));
        Assert.Contains("Nobody has said how the gateway is mounted.", end.Text);
        Until(() => AgentPanels.Length == 0);
        Assert.Equal("new", GatewaySample.Gateway(_window.Model.Model, 20).Comment);
    });

    [Fact]
    public void An_app_is_open_when_its_panel_can_be_used() => WithAgent(AgentLevel.ProjectOnly, agent =>
    {
        GatewaySample.Gateway(_window.Model!.Model, 20).Comment = "slow";
        Settle();
        // The button for its help is ours, and can be used from the beginning.
        var app = OpenApp(agent);
        Assert.Contains("1 button \"Help\"\n", app.Text);
        Assert.Contains("tab \"General\" (open)", app.Text);
        Assert.Contains("tab \"Lamps\"\n", app.Text);
        GiveBack(agent, app.Number);
    }, hasHelp: true);

    /// <summary>Most panels go on to show what they had when it is taken back. So the app is opened anew then.</summary>
    [Fact]
    public void An_undo_is_seen_in_the_app_as_well() => WithAgent(AgentLevel.ProjectOnly, agent =>
    {
        var app = OpenApp(agent);
        Use(agent, app.Number, "press \"More\"", "set \"Emergency lamps\" = on");
        Until(() => Setting("emergency") is 1u);
        _window.Session!.TakeBack([_window.Session.Steps[^1]]);
        Assert.True(_window.Session.Arrive());
        var anew = Use(agent, app.Number, "press \"Orange\"");
        Assert.StartsWith("Something that was done in this app was taken back meanwhile, so the app was opened anew. Nothing was done now, for all numbers are new.\n- Gateway 1.1.20 in Sample", anew);
        Assert.Equal((0u, "#00CC66"), (Setting("emergency"), System.Drawing.ColorTranslator.ToHtml((System.Drawing.Color)Setting("light")!)));
        Assert.Contains("check \"Emergency lamps\" (off)", Use(agent, app.Number, "press \"More\""));
        Assert.Empty(_asked[1..]);
    });

    // ------------------------------------------------------------ the user has the same app open

    private PageTab? GatewayTab => _window.Pages.Items.OfType<PageTab>().SingleOrDefault(t => t.Header is TextBlock { Text: "Gateway" });

    [Fact]
    public void The_panel_of_the_user_makes_room_and_comes_back() => WithAgent(AgentLevel.Full, agent =>
    {
        var own = Gateway("1.1.20");
        var app = OpenApp(agent);
        // Both would write into the same device.
        Assert.False(own.IsOpen);
        Assert.Null(GatewayTab);
        Use(agent, app.Number, "set \"Name\" = Of the agent", "press \"More\"");
        Assert.Null(_window.Start(own.Package));
        Assert.Equal([$"News: The app {InOffice} is in use by Claude (Anna). Only one user at a time is possible."], NoticesNow);
        // For another device it is in nobody's way, until the user goes back to this one.
        var other = Gateway("1.1.21");
        Assert.NotNull(GatewayTab);
        Select("1.1.20");
        Assert.False(other.IsOpen);
        GiveBack(agent, app.Number);
        // The user stays where they are.
        Until(() => GatewayTab != null);
        Assert.False(GatewayTab!.IsSelected);
        Click(GatewayTab!);
        Settle();
        Assert.Contains(Below(_window.Pages).OfType<TextBox>(), b => b.IsVisible && b is { Name: "NameBox", Text: "Of the agent" });
    });

    /// <summary>One that can be open only once is closed for the user as long as an agent works in it. Then it is again where it was.</summary>
    [Theory]
    [InlineData("beside the project")]
    [InlineData("in a window")]
    [InlineData("in another view")]
    public void An_app_that_opens_only_once_changes_hands(string where) => WithAgent(AgentLevel.ProjectOnly, agent =>
    {
        var package = _window.Add(TestApps.Pack(_folder, "single", TestApps.Manifest(isSingle: true)))!;
        var own = _window.Start(package)!;
        Settle();
        var view = _window.Work[0];
        if (where == "in a window") _window.FloatOrDock(own.Panel!);
        if (where == "in another view") _window.NewWorkTab();
        Settle();
        (int, bool?) Place(ProjectView.WorkPanel p) => (view.Panels.IndexOf(p), p.Floating?.IsVisible);
        var (place, windows) = (Place(own.Panel!), _frame.Desk.Windows.Count);
        Assert.Equal((0, where == "in a window" ? true : null), place);

        var note = "";
        _says = q => { note = q.Note!; return true; };
        var app = OpenApp(agent, "", "Test app");
        Assert.Equal(["use the app Test app"], _asked);
        Assert.Contains("Only one instance is possible: if the app is open in your window, it is closed until the agent has finished.", note);
        Assert.Contains("4 button \"More\"\n- Sample with 4 devices, start 2\n- selected:\n5 button \"Note\"", app.Text);
        Assert.False(own.IsOpen);
        var panel = Assert.Single(view.Panels, p => p.Agent != null);
        Assert.Equal(place, Place(panel));
        Assert.Equal("Test app: Claude (Anna)", panel.Title);
        Assert.Null(_window.Start(package));
        Assert.Equal(["News: The app Test app is in use by Claude (Anna). Only one user at a time is possible."], NoticesNow);
        // What the agent selects there is not what the user has selected.
        Assert.Contains("- selected: 1.1.20 Gateway in the office", Use(agent, app.Number, "select 1.1.20"));
        Assert.DoesNotContain(_window.Selection, o => o is Knx.Ets.Sdk.Project.Device);

        GiveBack(agent, app.Number);
        Until(() => view.Panels is [{ App: not null }]);
        Assert.Equal(place, Place(view.Panels[0]));
        Assert.Equal((where == "in another view" ? 2 : 1, windows), (_window.WorkCount, _frame.Desk.Windows.Count));
        _window.SwitchWorkTab(0);
        Settle();
        Assert.Contains(Below(view.Panels[0].App!.UI!).OfType<TextBlock>(), t => t.IsVisible && t.Text == "Sample with 4 devices, start 3");
    });

    /// <summary>The project is open in two windows. When one of them is closed, the app of the agent goes on in the other.</summary>
    [Fact]
    public void An_app_goes_on_in_the_other_window_of_the_project() => WithAgent(AgentLevel.Full, agent =>
    {
        _window.NewWorkTab();
        Settle();
        var first = _window;
        var second = Pull(first.Work[1]);
        Settle();
        var app = OpenApp(agent);
        var from = AgentPanels.Length > 0 ? first : second.Current;
        var to = from == first ? second.Current : first;
        Assert.Single(from.WorkPanels, p => p.Agent != null);
        var doing = Begin(agent, app.Number, "press \"Service\"", "press \"Count slowly\"", "wait for \"Counted\"");
        Settle();
        from.Frame.Close();
        Settle();
        var panel = Assert.Single(to.WorkPanels, p => p.Agent != null).Agent!;
        _frame = to.Frame;
        Assert.Contains("- Counted", Done(agent, doing));
        Assert.True(panel.Page.IsVisible);
        CaptureDemo(_frame, "agent-moved");
        GiveBack(agent, app.Number);
        Until(() => to.WorkPanels.Count == 0);
    });
}
