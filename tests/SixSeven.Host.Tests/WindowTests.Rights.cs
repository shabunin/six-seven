using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core.Sessions;
using WorkBench.Extended;

namespace SixSeven.Host.Tests;

// What somebody may do in a session, and what agents ask before they do it.
public sealed partial class WindowTests
{
    private const string OnlyLook = "You can only look in this session, and the project stays as it is.";

    /// <summary>Opens the menu of somebody in the panel, and gives its lines: those that are on have a sign, and those that cannot be used are in brackets.</summary>
    private static string[] MenuOf(SessionView v, string name)
    {
        v.Folk.ContextMenu.IsOpen = false;
        Settle();
        Click(FolkItem(v, name), 1, 1);
        Settle();
        return [.. v.Folk.ContextMenu.Items.OfType<MenuItem>().Select(i => $"{(i.IsChecked ? "✓ " : "")}{(i.IsEnabled ? $"{i.Header}" : $"({i.Header})")}".Replace("_", "", StringComparison.Ordinal))];
    }

    private static void Pick(SessionView v, string line)
    {
        Click(v.Folk.ContextMenu.Items.OfType<MenuItem>().Single(i => $"{i.Header}".Replace("_", "", StringComparison.Ordinal) == line));
        Settle();
    }

    [Fact]
    public void What_somebody_may_do_is_set_in_the_panel() => InSession((m, other) =>
    {
        var view = SessionPanel();
        // Nobody changes their own.
        Assert.Equal(["(Go there)", "Show only what they have done", "(Take back all 0 steps of theirs)"], MenuOf(view, "Anna"));
        Assert.Equal(["(Go there)", "Show only what they have done", "(Take back all 0 steps of theirs)", "✓ May change the project", "May make drafts only", "May only look"], MenuOf(view, "Boris"));
        Pick(view, "May only look");
        Until(() => Folk(view)[2] == "Boris, terminal, only looks");
        Arrive(other, () => other.Right == Right.Look);
        Assert.Equal("Anna", other.Me!.RightBy);
        Assert.Throws<NotAllowedException>(() => DeviceOf(new Model(other.File), 0).Name = "x");
        Assert.Equal("✓ May only look", MenuOf(view, "Boris")[^1]);
        Pick(view, "May make drafts only");
        Until(() => Folk(view)[2] == "Boris, terminal, makes drafts");
        MenuOf(view, "Boris");
        Pick(view, "May change the project");
        Until(() => Folk(view)[2] == "Boris, terminal");

        // There is no setting for all agents. Each of them has a level of its own.
        Assert.Equal(["Invite an AI agent…"], MenuOf(view, "Everyone"));
        using var agent = Come();
        Until(() => Folk(view)[3] == $"{Claude}, AI agent, Minimal");
        Assert.Equal(["✓ Minimal", "Project", "Project and bus", "Full", "Project: only look", "✓ Project: make proposals", "Project: change and save it",
            "✓ Bus: nothing", "Bus: read, and ask before each write", "Bus: read and write without a question", "(Loads devices without a question)"], MenuOf(view, Claude)[3..]);
        Pick(view, "Project and bus");
        Until(() => Folk(view)[3] == $"{Claude}, AI agent, Project and bus");
        Arrive(agent, () => agent.May == AgentLevel.ProjectAndBus);
        MenuOf(view, Claude);
        Pick(view, "Loads devices without a question");
        Until(() => _window.Session!.People.Single(p => p.IsAgent).LoadsFreely);
        Assert.Equal("✓ Loads devices without a question", MenuOf(view, Claude)[^1]);
        // The project and the bus can be set apart from each other.
        Pick(view, "Project: make proposals");
        Until(() => Folk(view)[3] == $"{Claude}, AI agent, Proposals and bus");
        Arrive(agent, () => agent.Right == Right.Draft);
        view.Folk.ContextMenu.IsOpen = false;
    });

    /// <summary>What the window says when the session has refused something.</summary>
    private static string Refused(Action what)
    {
        string? said = null;
        Answer(t => { said = t; return true; }, () => { what(); Until(() => said != null); });
        return said!;
    }

    [Fact]
    public void Only_its_owner_gives_an_agent_more_and_it_falls_with_them() => InSession((m, other) =>
    {
        const string Codex = "Codex (Boris)";
        using var own = Come(level: AgentLevel.ProjectOnly);
        using var agent = Join("sample", "Codex", "agent", other.Invite(AgentLevel.ProjectOnly));
        var view = SessionPanel();
        Until(() => Folk(view).Contains($"{Codex}, AI agent, Project"));
        // Everybody who may change the project can take something from it.
        Assert.Equal(["Minimal", "✓ Project", "(Project and bus)", "(Full)", "Project: only look", "Project: make proposals", "✓ Project: change and save it",
            "✓ Bus: nothing", "(Bus: read, and ask before each write)", "(Bus: read and write without a question)", "(Loads devices without a question)"], MenuOf(view, Codex)[3..]);
        // The session says the same to whoever goes around the menu.
        Assert.Equal("Only Boris can give Codex (Boris) more rights. You can take some from it.",
            Refused(() => _window.Session!.WantAnyway(_window.Session.People.Single(p => p.Name == Codex), AgentLevel.Full, false)));
        Arrive(agent, () => true);
        Assert.Equal(AgentLevel.ProjectOnly, agent.May);

        // When Boris may do less, so may the agent, and Claude goes on as before.
        MenuOf(view, "Boris");
        Pick(view, "May only look");
        Until(() => Folk(view).Contains($"{Codex}, AI agent, Only looks"));
        Arrive(agent, () => agent.Right == Right.Look);
        Assert.Contains($"{Claude}, AI agent, Project", Folk(view));
        MenuOf(view, "Boris");
        Pick(view, "May change the project");
        Until(() => Folk(view).Contains($"{Codex}, AI agent, Project"));
        Arrive(agent, () => agent.May == AgentLevel.ProjectOnly);

        MenuOf(view, Codex);
        Pick(view, "Minimal");
        Until(() => Folk(view).Contains($"{Codex}, AI agent, Minimal"));
        Assert.Equal(["✓ Minimal", "(Project)"], MenuOf(view, Codex)[3..5]);
        view.Folk.ContextMenu.IsOpen = false;
        Arrive(other, () => other.People.Any(p => p.Name == Codex && p.Level == AgentLevel.Minimal));
        other.Allow(other.People.Single(p => p.Name == Codex), AgentLevel.Full);
        Until(() => Folk(view).Contains($"{Codex}, AI agent, Full"));
    });

    [Theory, InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public void Every_level_does_what_it_says(int which) => InSession((m, other) =>
    {
        var level = AgentLevel.Usual[which];
        using var agent = Come(level: level);
        var view = SessionPanel();
        Until(() => Folk(view).Contains($"{Claude}, AI agent, {level.Name}"));
        var its = new Model(agent.File);
        if (level.Project == Right.Work)
        {
            DeviceOf(its, 0).Name = "Of the agent";
            Arrive(agent, () => DeviceOf(m, 0).Name == "Of the agent");
            // Everybody sees whose it was, and it can be taken back.
            Assert.Equal($"{Claude}: Change name of device", Shown(view)[0]);
            Click(RowOf(view, Lines(view)[0]));
            Click(view.TakeButton);
            Arrive(agent, () => DeviceOf(its, 0).Name is null or "");
        }
        else
        {
            Assert.Throws<NotAllowedException>(() => DeviceOf(its, 0).Name = "Of the agent");
            using var there = SessionClient.Attach(_window.Sessions, agent.BeginDraft(Blinds).Name, "Claude", "agent", _ => { }, pass: agent.Pass);
            DeviceOf(new Model(there.File), 0).Name = "Of the agent";
            there.SetReady(true, "");
            Until(() => NoticesNow is [$"Good: {Claude} proposes: {Blinds}."]);
            Assert.Equal("", DeviceOf(m, 0).Name ?? "");
            Answer("Accept All");
            Until(() => DeviceOf(m, 0).Name == "Of the agent" && NoticesNow.Length == 0);
        }
        // The same with a value for the bus.
        var answer = agent.Bus.Ask(BusDeed.Write, "Blinds up", [new(1, true, "Blind", "On") { Value = [1], IsShort = true }]);
        if (level.Bus == BusRight.None)
        {
            Until(() => answer.IsCompleted);
            Assert.StartsWith("You may not use the bus in this session.", answer.Exception!.InnerException!.Message);
        }
        else if (level.Bus == BusRight.Ask)
        {
            Until(() => NoticesNow is [$"Warning: {Claude} wants to send something on the bus: Blinds up.\n0/0/1 Blind: On"]);
            Assert.Equal((false, 3), (answer.IsCompleted, Actions.Length));
            Answer("Allow");
        }
        Until(() => answer.IsCompleted);
        Assert.Equal(level.Bus != BusRight.None, answer.IsCompletedSuccessfully);
        Until(() => NoticesNow.Length == 0);
    });

    [Fact]
    public void Who_only_looks_can_change_nothing_in_the_window() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        DeviceOf(m, 0).Description = "Of Anna";
        Arrive(other, () => DeviceOf(theirs, 0).Description == "Of Anna");
        Select("1.1.1");
        Assert.True(_window.UndoItem.IsEnabled && _window.SaveItem.IsEnabled && _window.DeleteQuick.IsEnabled && _window.AddQuick.IsEnabled);
        Assert.True(LineOf<TextLine>("Name").CanEdit);
        Assert.Contains(_window.Table.Columns, c => !c.IsReadOnly);

        other.Allow(other.People.Single(p => p.Name == "Anna"), Right.Look);
        Until(() => NoticesNow.Length == 1);
        Assert.Equal("News: Boris has set that you can only look in this session. What you had done is still in the project, and what the others do is shown to you as before.", NoticesNow[0]);
        Assert.Contains("Session sample: Boris – you can only look", Text);
        Assert.False(_window.UndoItem.IsEnabled || _window.UndoQuick.IsEnabled || _window.SaveItem.IsEnabled || _window.DeleteQuick.IsEnabled || _window.AddQuick.IsEnabled || _window.PasswordItem.IsEnabled || _window.ImportGroupsItem.IsEnabled);
        Assert.True(_window.SaveAsItem.IsEnabled && _window.ExportGroupsItem.IsEnabled);
        Assert.False(LineOf<TextLine>("Name").CanEdit);
        Assert.DoesNotContain(_window.Table.Columns, c => !c.IsReadOnly);
        // The keys do nothing either, and the menus tell why.
        Click(_window.Table);
        Press('Z', true);
        Press(Delete);
        Press('S', true);
        Settle();
        Assert.Equal((2, "Of Anna"), (m.Project.DefaultInstallation.AllDevices.Count, DeviceOf(m, 0).Description));
        Assert.Contains(OnlyLook, Text);
        Click(RowsNow[0], 1, 1);
        Settle();
        Assert.Equal((false, OnlyLook), (Item(_window.Table.ContextMenu, "Delete").IsEnabled, Item(_window.Table.ContextMenu, "Delete").ToolTip));
        Assert.True(Item(_window.Table.ContextMenu, "Copy").IsEnabled);
        _window.Table.ContextMenu.IsOpen = false;
        Settle();
        // Without a program of its own that asks, the project itself says no.
        Assert.Equal(OnlyLook, Assert.Throws<NotAllowedException>(() => DeviceOf(m, 0).Name = "x").Message);

        // The parameters of a device are there to be read.
        _window.GoTo(DeviceOf(m, 1));
        Chord('P', ControlKey, ShiftKey);
        Assert.False(LineOf<ChoiceLine>("Channels").CanEdit);
        // What the others do is seen as before.
        DeviceOf(theirs, 1).Name = "Theirs";
        Until(() => Text.Contains("1.1.2  Theirs", StringComparison.Ordinal));

        other.Allow(other.People.Single(p => p.Name == "Anna"), Right.Work);
        Until(() => NoticesNow[0].StartsWith("Good", StringComparison.Ordinal));
        Assert.Equal(["Good: Boris has set that you may change the project again."], NoticesNow);
        Assert.True(LineOf<ChoiceLine>("Channels").CanEdit);
        Assert.True(_window.UndoItem.IsEnabled && _window.UndoQuick.IsEnabled);
        Assert.DoesNotContain("you can only look", Text);
    });

    [Fact]
    public void Who_only_looks_can_read_in_the_group_editor() => InSession((m, other) =>
    {
        var editor = Engineering("Group Editor").Editor!;
        void Mark(string address, string device)
        {
            editor.Addresses.SelectedItem = editor.Addresses.Items.Cast<object>().Single(a => $"{a}".Contains($"Address = {address},", StringComparison.Ordinal));
            editor.Objects.SelectedItem = editor.Objects.Items.Cast<object>().First(o => $"{o}".Contains($"Device = {device}", StringComparison.Ordinal));
        }
        Mark("0/0/1", "1.1.1");
        Assert.True(editor.Create.IsEnabled && editor.Unlink.IsEnabled && editor.Copy.IsEnabled);

        Arrive(other, () => other.People.Any(p => p.Name == "Anna"));
        other.Allow(other.People.Single(p => p.Name == "Anna"), Right.Look);
        Until(() => !editor.Create.IsEnabled);
        Assert.Equal(OnlyLook, editor.Preview.Text);
        Assert.False(editor.Copy.IsEnabled || editor.Link.IsEnabled || editor.Unlink.IsEnabled);
        // What fits together is still told.
        Mark("0/0/1", "1.1.1");
        Assert.Equal(("Linked", false, false), (editor.Match.Text, editor.Link.IsEnabled, editor.Unlink.IsEnabled));

        other.Allow(other.People.Single(p => p.Name == "Anna"), Right.Work);
        Until(() => editor.Create.IsEnabled);
        Mark("0/0/1", "1.1.1");
        Assert.True(editor.Unlink.IsEnabled && editor.Copy.IsEnabled);
    });

    private static BusPart Lamp(int number, string what = "the parameters") => new((ushort)(0x1100 + number), false, $"Lamp {number}", what);

    [Fact]
    public void An_agent_asks_in_the_window_before_it_does_something_to_devices() => InSession((m, other) =>
    {
        using var agent = Come(level: AgentLevel.ProjectAndBus);
        var answer = agent.Bus.Ask(BusDeed.Load, "Download partial 1.1.1 Lamp 1", [Lamp(1)]);
        Until(() => NoticesNow.Length == 1);
        Assert.Equal($"Warning: {Claude} wants to work with real devices: Download partial 1.1.1 Lamp 1.\n1.1.1 Lamp 1: the parameters", NoticesNow[0]);
        Assert.Equal(["Allow", "Allow All Downloads", "Look at It…", "Do Not Allow"], Actions);
        // What comes later does not push it out of sight.
        for (var i = 0; i < 5; i++) _window.Notices.Tell(new($"News {i}"));
        Settle();
        Assert.Contains($"{Claude} wants to work with real devices", Text);
        Answer("Do Not Allow");
        Until(() => answer.IsCompleted && NoticesNow.All(n => !n.StartsWith("Warning", StringComparison.Ordinal)));
        Assert.Equal("Anna does not want that now.", answer.Exception!.InnerException!.Message);

        answer = agent.Bus.Ask(BusDeed.Reset, "Master reset 1.1.1 Lamp 1", [Lamp(1, "forgets everything")], "All in it is lost then.");
        Until(() => Text.Contains($"{Claude} wants to work with real devices: Master reset 1.1.1 Lamp 1.\n1.1.1 Lamp 1: forgets everything\nAll in it is lost then.", StringComparison.Ordinal));
        // There is no yes for all of these.
        Assert.Equal(["Allow", "Look at It…", "Do Not Allow"], Actions);
        Answer("Allow");
        Until(() => answer.IsCompletedSuccessfully);

        answer = agent.Bus.Ask(BusDeed.Connect, "connect the session to the bus through Lab");
        Until(() => Text.Contains($"{Claude} wants to change the connection to the bus, which is the one of all here: connect the session to the bus through Lab.", StringComparison.Ordinal));
        // Boris sees it too, and it is not theirs to say.
        Arrive(other, () => other.Questions.Count == 1);
        Assert.False(other.IsAsked(other.Questions[0]));
        Answer("Allow");
        Until(() => answer.IsCompletedSuccessfully);

        answer = agent.Bus.Ask(BusDeed.Load, "Download partial 1.1.2 Lamp 2", [Lamp(2)]);
        Until(() => Text.Contains("Download partial 1.1.2 Lamp 2", StringComparison.Ordinal));
        Answer("Allow All Downloads");
        Until(() => answer.IsCompletedSuccessfully);
        // The next one goes without a question.
        answer = agent.Bus.Ask(BusDeed.Load, "Download partial 1.1.1 Lamp 1", [Lamp(1)]);
        Until(() => answer.IsCompletedSuccessfully);
        var view = SessionPanel();
        Assert.Equal("✓ Loads devices without a question", MenuOf(view, Claude)[^1]);
        view.Folk.ContextMenu.IsOpen = false;
        // That was said of this one only.
        using var second = Come("Codex", AgentLevel.ProjectAndBus);
        answer = second.Bus.Ask(BusDeed.Load, "Download partial 1.1.1 Lamp 1", [Lamp(1)]);
        Until(() => Text.Contains("Codex (Anna) wants to work with real devices", StringComparison.Ordinal));

        // An agent that goes takes its question with it.
        second.Dispose();
        Until(() => !Text.Contains("Codex (Anna) wants to work with real devices", StringComparison.Ordinal));
        Assert.True(answer.IsFaulted);
    });

    [Fact]
    public void All_that_would_be_done_is_shown_before_somebody_says_yes() => InSession((m, other) =>
    {
        using var agent = Come(level: AgentLevel.ProjectAndBus);
        BusPart[] five = [.. Enumerable.Range(1, 5).Select(n => Lamp(n))];
        Task Ask() { var asked = agent.Bus.Ask(BusDeed.Load, "Download partial: 5 devices", five, "1.1.2: It is not in the hall any more."); Until(() => NoticesNow.Length == 1); return asked; }
        var answer = Ask();
        Assert.Equal($"Warning: {Claude} wants to work with real devices: Download partial: 5 devices.\n1.1.1 Lamp 1: the parameters\n1.1.2 Lamp 2: the parameters\n1.1.3 Lamp 3: the parameters\nand 2 more\n1.1.2: It is not in the hall any more.", NoticesNow[0]);
        // Nobody says yes to what they have not seen.
        Assert.Equal(["Look at It…", "Do Not Allow"], Actions);
        InWindow<QuestionWindow>(() => Answer("Look at It…"), w =>
        {
            Assert.Equal(five.Select(p => $"{p.AddressText}|{p.Name}|{p.Text}"), w.List.Items.Cast<Pick>().Select(p => $"{p[0]}|{p[1]}|{p[2]}"));
            Assert.Contains("1.1.2: It is not in the hall any more.", Text);
            Assert.True(w.Allow.IsVisible && w.AllowAll.IsVisible && w.Forbid.IsVisible);
            CaptureDemo(w, "question");
            // No key says yes by mistake.
            Press(Enter);
            Type("a d");
            Assert.Equal((true, "a d"), (w.IsVisible, w.Why.Text));
            Click(w.List);
            Type("ad");
            Press(Enter);
            Assert.True(w.IsVisible);
            Click(w.Later);
        });
        Assert.Equal((false, 1), (answer.IsCompleted, NoticesNow.Length));
        InWindow<QuestionWindow>(() => Answer("Look at It…"), w => { Click(w.Why); Type("Load 1.1.1 alone first."); Click(w.Forbid); });
        Until(() => answer.IsCompleted && NoticesNow.Length == 0);
        Assert.Equal("Anna does not want that: Load 1.1.1 alone first.", answer.Exception!.InnerException!.Message);

        answer = Ask();
        InWindow<QuestionWindow>(() => Answer("Look at It…"), w => Click(w.Allow));
        Until(() => answer.IsCompletedSuccessfully && NoticesNow.Length == 0);
        // The window goes when nobody has to answer any more.
        answer = Ask();
        InWindow<QuestionWindow>(() => Answer("Look at It…"), w => { agent.Dispose(); Until(() => !w.IsVisible); });
        Assert.Empty(NoticesNow);
    });

    [Fact]
    public void Who_is_asked_is_the_owner_of_the_agent_or_somebody_else_when_they_have_left() => InSession((m, other) =>
    {
        using var agent = Join("sample", "Codex", "agent", other.Invite(AgentLevel.ProjectAndBus));
        Until(() => NoticesNow.Length == 1);
        _window.Notices.CloseAll();
        var answer = agent.Bus.Ask(BusDeed.Write, "Blinds up", [new(1, true, "Blind", "On") { Value = [1], IsShort = true }]);
        Until(() => NoticesNow.Length == 1);
        Assert.Equal("News: Codex (Boris) wants to send something on the bus: Blinds up. Boris is here, and decides on Codex (Boris).", NoticesNow[0]);
        Assert.Equal(["Look at It…"], Actions);
        InWindow<QuestionWindow>(() => Answer("Look at It…"), w =>
        {
            Assert.Equal((false, false, false, "Close"), (w.Allow.IsVisible, w.AllowAll.IsVisible, w.Forbid.IsVisible, w.Later.Content));
            Assert.Contains("Boris is here, and decides on Codex (Boris).", Text);
            // Boris goes while Anna looks at it, and now it is hers to say.
            other.Dispose();
            Until(() => w.Allow.IsVisible);
            Assert.Equal((false, true, "Decide Later"), (w.AllowAll.IsVisible, w.Forbid.IsVisible, w.Later.Content));
        });
        Until(() => NoticesNow is [$"Warning: Codex (Boris) wants to send something on the bus: Blinds up.\n0/0/1 Blind: On"]);
        Assert.Equal(["Allow", "Look at It…", "Do Not Allow"], Actions);

        // They come back, and it is theirs again.
        using var again = Join("sample");
        Until(() => NoticesNow is [{ } one] && one.StartsWith("News", StringComparison.Ordinal));
        // Who closes that does not hear it again.
        _window.Notices.CloseAll();
        using (Join("sample", "Carla", "window")) Settle();
        Assert.Empty(NoticesNow);
        Arrive(again, () => again.Questions.Count == 1);
        again.Answer(again.Questions[0], false, words: "Not while they are asleep.");
        Until(() => answer.IsCompleted);
        Assert.Equal("Boris does not want that: Not while they are asleep.", answer.Exception!.InnerException!.Message);
    });

    private DataGridRow[] RowsNow => [.. Below(_window.Table).OfType<DataGridRow>().Where(r => r.IsVisible)];
}
