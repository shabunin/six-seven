using System.Text.Json;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Scripts.Tests;

/// <summary>
/// An agent works in apps with its tool. The window is made up here, and its apps can do no more than give devices other names.
/// What happens in a real panel is tried in the tests of the window.
/// </summary>
public sealed class AppTests : IDisposable
{
    private const string Lamps = "DALI gateway for 1.1.1 Lamps", Blinds = "DALI gateway for 1.1.2 Blinds", Panel = "1 field \"Name\"", Guide = "# In the panel of an app";
    private readonly House _house = new();
    private readonly Dictionary<int, OpenProject> _apps = [];
    private readonly List<AppOrder> _heard = [];
    private readonly List<string> _asked = [];
    private readonly HashSet<int> _answered = [];
    /// <summary>What Anna says when she is asked. Null when she does not answer.</summary>
    private Func<SessionQuestion, bool?> _says = _ => true;
    /// <summary>What an app is busy with, or waits for.</summary>
    private TaskCompletionSource<string> _work = new();

    public AppTests()
    {
        _house.Shop.Sessions.Calm = TimeSpan.FromMilliseconds(60);
        Anna.AppHost = Do;
    }

    public void Dispose()
    {
        foreach (var a in _apps.Values) a.Dispose();
        _house.Dispose();
    }

    private SessionClient Anna => _house.Anna;

    // ------------------------------------------------------------ a window with apps

    private static readonly AppFound[] Shop =
    [
        new("DALI", "DALI gateway") { Device = "one", Address = 0x1101, DeviceName = "Lamps" },
        new("DALI", "DALI gateway") { Device = "two", Address = 0x1102, DeviceName = "Blinds" },
        new("LIST", "Lists"),
    ];

    private async Task<string?> Do(AppOrder o)
    {
        _heard.Add(o);
        switch (o.Deed)
        {
            case AppDeed.List: return string.Join('\n', Shop.Select(a => $"- {a}"));
            case AppDeed.Find:
                return JsonSerializer.Serialize(Shop.FirstOrDefault(a => (o.App.Length == 0 || a.Name == o.App) && (o.Device.Length == 0 || a.DeviceText.StartsWith(o.Device, StringComparison.Ordinal)))
                    ?? throw new ValueException($"No app \"{o.App}\" is installed."));
            case AppDeed.Open:
                _apps[o.Number] = OpenProject.Join(_house.Shop.Sessions, o.Draft == 0 ? House.Name : SessionStore.NameOfDraft(House.Name, o.Draft), "App", ui: "agent", pass: o.Pass);
                return new AppAnswer(o.GoesOn ? "" : Panel).ToText();
            case AppDeed.Use: return await Use(o);
            case AppDeed.Rest: _work.TrySetResult("stopped"); return null;
            default: if (_apps.Remove(o.Number, out var app)) app.Dispose(); return null;
        }
    }

    /// <summary>What an app does: "set 1.1.1 = Lamp", "ask …", "work …" until the test says that it is done, "send 3", "leave".</summary>
    private async Task<string?> Use(AppOrder o)
    {
        var text = new List<string>();
        foreach (var action in o.Actions)
        {
            var (verb, rest) = action.Split(' ', 2) is [var v, var r] ? (v, r) : (action, "");
            switch (verb)
            {
                case "leave": return new AppAnswer(string.Join('\n', text)) { IsOver = true }.ToText();
                case "set" when rest.Split(" = ") is [var device, var name]:
                    var done = _apps[o.Number].Run(new($"project.device('{device}').name = '{name}'") { Name = $"Rename {device}", Mode = ScriptMode.Apply }).GetAwaiter().GetResult();
                    if (!done.IsOk) return new AppAnswer($"{done.Error}") { HasFailed = true }.ToText();
                    text.Add($"{device} is {name} now.");
                    break;
                case "send": return new AppAnswer($"{rest} telegrams were sent.") { Sent = int.Parse(rest) }.ToText();
                case "ask" or "work":
                    Anna.Note(o.Number, verb == "ask" ? AgentAppState.Lent : AgentAppState.Working, rest);
                    if (await _work.Task is "stopped") return new AppAnswer("It was stopped.") { HasFailed = true }.ToText();
                    // With that the agent has it again.
                    await Anna.Next(o.Number, "goes on");
                    text.Add($"{rest}: done.");
                    break;
                default: return new AppAnswer($"{action} cannot be done.") { HasFailed = true }.ToText();
            }
        }
        if (o.Read != null) text.Add(o.Read == "" ? Panel : $"read {o.Read}");
        return new AppAnswer(text.Count > 0 ? string.Join('\n', text) : "Nothing has changed.").ToText();
    }

    // ------------------------------------------------------------ what a test does

    /// <summary>What comes of something that an agent does. The window works meanwhile, and Anna answers.</summary>
    private async Task<T> Meanwhile<T>(Task<T> doing)
    {
        await _house.Until(() =>
        {
            // It stays there until the session has heard the answer.
            foreach (var q in Anna.Questions.ToList()) if (_says(q) is { } yes && _answered.Add(q.Id)) { _asked.Add(q.What); Anna.Answer(q, yes); }
            return doing.IsCompleted;
        });
        return await doing;
    }

    private Task<string> App(Agent a, string? app = null, string? device = null, string? read = null, params string[] actions) => Meanwhile(a.Do("use_app", new { app, device, actions, read }));
    private Task<string> Not(Agent a, string? app = null, string? device = null, string? read = null, params string[] actions) => Meanwhile(a.Fail("use_app", new { app, device, actions, read }));
    private string? NameOf(int device) => (string?)Anna.File.Find($"P-0001-0_DI-{device}")!.Attribute("Name");

    // ------------------------------------------------------------ opening one, and working there

    [Fact]
    public async Task It_learns_once_what_can_be_done_there()
    {
        await using var a = await _house.Invite(AgentLevel.ProjectOnly);
        Assert.StartsWith($"- {Lamps}\n- {Blinds}\n- Lists\n\n{Guide}\n", await App(a));
        Assert.Equal($"App 1, {Lamps}, is open.\n{Panel}", await App(a, device: "1.1.1"));
        Assert.Equal([$"use the app {Lamps}"], _asked);
        Assert.Equal((_house.Shop.Folder, Environment.MachineName), (_heard[^1].Folder, _heard[^1].Computer));

        // One that opens an app without having asked before is told it with that, and never again.
        await using var b = await _house.Invite(AgentLevel.ProjectOnly);
        var first = await App(b, "DALI gateway", "1.1.2");
        Assert.StartsWith($"App 2, {Blinds}, is open.\n{Panel}\n\n{Guide}\n", first);
        Assert.DoesNotContain(Guide, await App(b, "Lists"));
        Assert.Contains(Guide, await App(b));
    }

    [Fact]
    public async Task What_is_done_there_counts_as_done_by_it()
    {
        await using var a = await _house.Invite(AgentLevel.ProjectOnly);
        await a.Apply("project.device('1.1.2').name = 'Before'");
        await App(a, device: "1.1.1");
        Assert.Equal("1.1.1 is Hall now.\n1.1.1 is Attic now.", await App(a, actions: ["set 1.1.1 = Hall", "set 1.1.1 = Attic"]));

        // The next script finds it, and it is no news.
        Assert.Equal("Attic", await a.Look("project.device('1.1.1').name"));
        var about = await a.Do("describe_project");
        Assert.Contains($"App 1 is open for you: {Lamps}.", about);
        Assert.Contains("undo takes back, the newest first: Script: Rename 1.1.1; Script: Rename 1.1.1; ", about);
        Assert.DoesNotContain("changed something", string.Concat(a.Told));
        Assert.StartsWith("No steps are new.", await a.Do("changes"));
        Assert.Contains("2 You: Script: Rename 1.1.1", await a.Do("changes", new { since = 1 }));

        // Neither has the window another name for it. An undo goes back step by step, wherever the step was done.
        await _house.Until(() => NameOf(1) == "Attic");
        Assert.All(Anna.Steps, s => Assert.Equal("Claude (Anna)", s.By));
        Assert.Equal("Taken back: Script: Rename 1.1.1", await a.Do("undo"));
        Assert.Equal("Hall", await a.Look("project.device('1.1.1').name"));
        Assert.Equal("Taken back: Script: Rename 1.1.1", await a.Do("undo"));
        await a.Do("undo");
        Assert.Contains("There is no step of yours to take back.", await a.Do("undo"));
        Assert.DoesNotContain("Before", await a.Look("project.device('1.1.2').name"));

        Assert.Equal($"The app {Lamps} is closed.", await App(a, actions: ["leave"]));
        Assert.DoesNotContain("is open for you", await a.Do("describe_project"));
    }

    [Fact]
    public async Task One_call_opens_an_app_and_works_there()
    {
        await using var a = await _house.Invite(AgentLevel.ProjectOnly);
        await App(a);
        Assert.Equal($"App 1, {Lamps}, is open.\n1.1.1 is Hall now.\nread all", await App(a, device: "1.1.1", actions: ["set 1.1.1 = Hall"]));
        Assert.Equal((true, "all"), (_heard.Last(o => o.Deed == AppDeed.Open).GoesOn, _heard[^1].Read));
        // The same words mean the open one, and only what has changed is told of it.
        Assert.Equal("1.1.1 is Attic now.", await App(a, device: "1.1.1", actions: ["set 1.1.1 = Attic"]));
        Assert.Equal("read all", await App(a, "DALI gateway"));
        Assert.Equal("read 30", await App(a, read: "30"));
        Assert.Equal("Nothing has changed.", await App(a, "1"));

        // Nothing comes after an action that fails, and the app stays open.
        Assert.Equal("fly cannot be done.", await Not(a, actions: ["fly", "leave"]));
        Assert.Equal($"App 2, {Blinds}, is open.\nfly cannot be done.", await Not(a, device: "1.1.2", actions: ["fly"]));
        Assert.Equal(2, Anna.Apps.Count);
        Assert.Equal("No app \"DALI Gateway 9\" is installed.", await Not(a, "DALI Gateway 9"));
        Assert.Equal($"App 3, Lists, is open.\nThe app Lists is closed.\n1.1.1 is Cellar now.", await App(a, "Lists", actions: ["set 1.1.1 = Cellar", "leave"]));
    }

    [Fact]
    public async Task It_says_which_one_it_means()
    {
        await using var a = await _house.Invite(AgentLevel.ProjectOnly);
        Assert.StartsWith("You have no app open. Say in app or device which one is to be opened.", await Not(a, actions: ["leave"]));
        await App(a, device: "1.1.1");
        await App(a, device: "1.1.2");
        Assert.Equal($"Several apps are open that could be meant: 1 {Lamps}; 2 {Blinds}. Say its number in app.", await Not(a, actions: ["leave"]));
        Assert.StartsWith("Several apps are open that could be meant: ", await Not(a, "DALI"));
        Assert.Equal($"1 is {Lamps}. To open one for 1.1.2, say its name in app and not a number, or leave app out.", await Not(a, "1", "1.1.2"));
        Assert.Equal($"The app {Lamps} is closed.", await App(a, "1", actions: ["leave"]));
        Assert.Equal("The app 1 is not open any more. Claude (Anna) has given it back.", await Not(a, "1"));
        Assert.Equal("No app 7 is open for Claude (Anna).", await Not(a, "7"));
        Assert.Equal($"The app {Blinds} is closed.", await App(a, "DALI", actions: ["leave"]));
    }

    [Fact]
    public async Task What_goes_to_a_device_is_written_down()
    {
        await using var a = await _house.Invite(AgentLevel.Full);
        await App(a, device: "1.1.1", actions: ["send 3"]);
        Assert.Empty(_asked);
        Assert.Contains($"\"who\":\"Claude (Anna)\",\"tool\":\"use_app\",\"project\":\"house\",\"device\":\"{Lamps}\",\"result\":\"3 telegrams\"", _house.Shop.Journal);
    }

    // ------------------------------------------------------------ in a proposal

    /// <summary>The only proposal, when Anna can decide on it.</summary>
    private async Task<Draft> Waits(string words)
    {
        await _house.Until(() => Anna.Drafts is [{ State: DraftState.Ready } d] && d.Words == words);
        return Anna.Drafts[0];
    }

    [Fact]
    public async Task At_the_level_Minimal_an_app_works_in_a_proposal()
    {
        await using var a = await _house.Invite(AgentLevel.Minimal);
        var before = NameOf(1);
        Assert.StartsWith($"App 2, {Lamps}, is open in house+1. The project itself stays as it is, and the app has no bus there.\n{Panel}\n", await App(a, device: "1.1.1"));
        Assert.Equal([$"use the app {Lamps}"], _asked);
        await App(a, actions: ["set 1.1.1 = Hall"]);
        Assert.Equal("Hall", await a.Look("project.device('1.1.1').name"));

        // As long as the app is open there, more is to come. A script goes into the same proposal.
        await a.Apply("project.device('1.1.2').name = 'Blind drive'");
        await _house.Until(() => Anna.Drafts.Count == 1);
        Assert.Equal((DraftState.Open, Lamps, "Claude (Anna)"), (Anna.Drafts[0].State, Anna.Drafts[0].About, Anna.Drafts[0].By));
        Assert.Contains($"App 2 is open for you: {Lamps}, in your proposal.", await a.Do("describe_project"));
        Assert.Equal("read all", await App(a, device: "1.1.1"));

        Assert.StartsWith($"The app {Lamps} is closed.\nThis is in your proposal house+1, “{Lamps}”, and not in the project itself. The user is told in the window of the program", await App(a, actions: ["leave"]));
        var d = await Waits("Rename 1.1.1; script of the AI agent");
        Assert.Equal((before, 0), (NameOf(1), Anna.Steps.Count));
        Anna.HasTaken(d, "");
        await a.Hear("Anna has accepted it");
    }

    [Fact]
    public async Task A_proposal_with_nothing_in_it_goes_with_the_app()
    {
        await using var a = await _house.Invite(AgentLevel.Minimal);
        Assert.EndsWith($"\nThe app {Lamps} is closed.\nNothing was changed there, so your proposal “{Lamps}” is withdrawn.", await App(a, device: "1.1.1", actions: ["leave"]));
        await _house.Until(() => Anna.Drafts.Count == 0);
        // What is taken back is not proposed either, and an app that is at work there does not lose its place by that.
        await App(a, device: "1.1.2", actions: ["set 1.1.1 = Hall"]);
        Assert.Equal("Taken back: Script: Rename 1.1.1", await a.Do("undo"));
        await _house.Until(() => Anna.Drafts.Count == 1);
        Assert.Contains("is withdrawn.", await App(a, actions: ["leave"]));

        // Who says no to the app is not asked about an empty proposal.
        _says = _ => false;
        Assert.Contains("Anna does not want that now.", await Not(a, "Lists"));
        await _house.Until(() => Anna.Drafts.Count == 0 && Anna.Apps.Count == 0);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task What_was_done_in_a_proposal_waits_for_the_user_however_the_app_ends(bool hasLeft)
    {
        var a = await _house.Invite(AgentLevel.Minimal);
        try
        {
            await App(a, device: "1.1.1", actions: ["set 1.1.1 = Hall"]);
            if (!hasLeft) Anna.Close(Assert.Single(Anna.Apps));
        }
        finally { if (hasLeft) await Meanwhile(End(a)); }
        await Waits("Rename 1.1.1");
        await _house.Until(() => Anna.Apps.Count == 0);
        if (hasLeft) return;
        Assert.StartsWith("The app 2 is not open any more. Anna has closed the app DALI gateway", await Not(a, "2"));
        await a.DisposeAsync();
        static async Task<bool> End(Agent a) { await a.DisposeAsync(); return true; }
    }

    [Fact]
    public async Task The_user_goes_on_in_a_proposal()
    {
        await using var a = await _house.Invite(AgentLevel.Minimal);
        await App(a, device: "1.1.1");
        var number = Assert.Single(Anna.Apps).Number;
        Anna.Note(number, AgentAppState.Taken);
        await _house.Until(() => Anna.Apps is [{ State: AgentAppState.Taken }]);
        Assert.Contains("Anna has taken over the app DALI gateway and goes on there.", await Not(a, $"{number}"));
        // Without saying which one it hears the same of the one that it used last.
        Assert.Contains("Anna has taken over the app DALI gateway and goes on there.", await a.Fail("use_app", new { actions = new[] { "press 1" } }));
        Assert.DoesNotContain("is open for you", await a.Do("describe_project"));
        // There is nothing in it yet, but the user is at work there. What they do counts as done by them.
        Assert.Single(Anna.Drafts);
        Assert.True((await _apps[number].Run(new("project.device('1.1.1').name = 'By hand'") { Name = "By hand", Mode = ScriptMode.Apply })).IsOk);
        _apps.Remove(number, out var app);
        app!.Dispose();
        Anna.Note(number, AgentAppState.Closing);
        await Waits("By hand");
    }

    // ------------------------------------------------------------ what takes time

    [Fact]
    public async Task The_user_may_take_their_time()
    {
        await using var a = await _house.Invite(AgentLevel.ProjectOnly);
        (a.Projects.Patience, _says) = (TimeSpan.FromMilliseconds(300), _ => null);
        Assert.Equal("Job 1, 1.1.1, waits for the user.\nThe user is asked in the window of the program whether this may be done. Tell them that the question is there.\nIt goes on by itself. Wait for it with the tool job.", await App(a, device: "1.1.1"));
        Assert.Equal($"{Lamps} is not open yet: the user is asked whether you may use it. Wait for it with the tool job.", await Not(a, device: "1.1.1"));
        // It is not wanted any more, and nobody has to answer.
        Assert.Contains("It was stopped.", await Meanwhile(a.Fail("job", new { id = 1, stop = "soon" })));
        await _house.Until(() => Anna.Questions.Count == 0 && Anna.Apps.Count == 0);

        await App(a, device: "1.1.1");
        _says = _ => true;
        Assert.StartsWith($"App 2, {Lamps}, is open.\n{Panel}", await Meanwhile(a.Do("job", new { id = 2, wait_seconds = 20 })));

        // The user does a part of it.
        var said = await App(a, actions: ["ask Type in the password", "set 1.1.1 = Hall"]);
        Assert.Equal($"Job 3, {Lamps}, waits for the user.\nThe user is asked in the window of the program to do this in the app: Type in the password. Tell them that the question is there.\nIt goes on by itself. Wait for it with the tool job.", said);
        _work.SetResult("");
        Assert.Equal("Type in the password: done.\n1.1.1 is Hall now.", await Meanwhile(a.Do("job", new { id = 3, wait_seconds = 20 })));

        // Long work goes on, and can be stopped.
        _work = new();
        Assert.StartsWith($"Job 4, {Lamps}, goes on: looks for lamps.\nIt goes on by itself.", await App(a, actions: ["work looks for lamps"]));
        Assert.Equal("Something is being done in the app already. Wait until that is over, or stop it.", await Not(a, "2"));
        Assert.Contains("It was stopped.", await Meanwhile(a.Fail("job", new { id = 4, stop = "soon" })));
        Assert.Equal("Nothing has changed.", await App(a, "2"));
    }

    // ------------------------------------------------------------ where there is none

    [Fact]
    public async Task An_app_needs_a_window_of_its_owner()
    {
        await using var none = await _house.Enter(program: "codex");
        Assert.Equal("An app runs in a window of the owner, and Codex has no owner. A person can take it over in the program, in the panel Session.", await Not(none));
        var boris = _house.Window("Boris");
        await using var a = await _house.Invite(AgentLevel.Full, boris);
        Assert.Equal("No app can be opened in this window for an agent.", await Not(a, "Lists"));
        boris.Dispose();
        await _house.Until(() => Anna.Others.All(p => p.Name != "Boris"));
        Assert.Equal("An app runs in a window of Boris, and none is open in the session house now. Ask Boris to open the project in the program.", await Not(a, "Lists"));
    }
}
