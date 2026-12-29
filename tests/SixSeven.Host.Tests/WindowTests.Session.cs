using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core.Sessions;
using WorkBench.Extended;

namespace SixSeven.Host.Tests;

// Who is in a session, what they do, and what the window tells of it.
public sealed partial class WindowTests
{
    private static Device DeviceOf(Model m, int n) => m.Project.DefaultInstallation.AllDevices.Of<Device>().ElementAt(n);
    private static GroupAddress GroupOf(Model m, int n) => m.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().ElementAt(n);

    /// <summary>The panel Session, opened as a user does.</summary>
    private SessionView SessionPanel()
    {
        Click(_window.PeopleButton);
        Settle();
        return _window.WorkPanels.Single(p => p.Session != null).Session!;
    }

    private static List<StepLine> Lines(SessionView v) => [.. v.Steps.Items.Cast<StepLine>()];
    private static string[] Shown(SessionView v) => [.. Lines(v).Select(l => $"{l.By}: {l.What}")];
    private static string[] Folk(SessionView v) => [.. v.Folk.Items.Cast<FolkLine>().Select(f => $"{f.Name}, {f.About}{(f.IsSomewhere ? $", {f.Where}" : "")}")];
    private static ListBoxItem FolkItem(SessionView v, string name) => (ListBoxItem)v.Folk.ItemContainerGenerator.ContainerFromItem(v.Folk.Items.Cast<FolkLine>().Single(f => f.Name == name));
    private static DataGridRow RowOf(SessionView v, StepLine line)
    {
        v.Steps.ScrollIntoView(line);
        Settle();
        return (DataGridRow)v.Steps.ItemContainerGenerator.ContainerFromItem(line);
    }

    /// <summary>Waits until the session has all that was done in it.</summary>
    private static void Arrive(SessionClient other, Func<bool> what)
    {
        for (var i = 0; i < 400 && !what(); i++) { Thread.Sleep(5); Settle(); other.Pump(); }
        Assert.True(what());
        Settle();
    }

    private string[] NoticesNow => [.. _window.Notices.Select(n => $"{n.Kind}: {n.Text}")];
    private void Answer(string action) => Click(Below(_window.NoticeBar).OfType<ButtonBase>().First(b => b.IsVisible && b.DataContext is NoticeAction a && a.Name == action));

    [Fact]
    public void Without_a_session_the_panel_tells_how_to_begin_one() => With(() =>
    {
        SessionServer? server = null;
        _window.StartSession = (store, name) => server ??= new(store, name);
        _window.Person = "Anna";
        Open();
        Assert.False(_window.PeopleButton.IsVisible);
        Menu("View", "_Session");
        var view = _window.WorkPanels.Single(p => p.Session != null).Session!;
        Assert.True(view.Alone.IsVisible);
        Assert.False(view.Together.IsVisible);
        InWindow<FormWindow>(() => Click(view.BeginButton), _ => Press(Enter));
        using (server)
        {
            Settle();
            Assert.True(view.Together.IsVisible);
            Assert.False(view.Alone.IsVisible);
            Assert.Equal(["Everyone, ", "Anna, you"], Folk(view));
            Assert.Contains("Session sample", Text);
            Assert.Contains("only you", Text);
            Assert.Contains("No steps", Text);
            // Another tab of the same place shows it as well when it is asked for once more, and there is only one.
            Click(_window.PeopleButton);
            Assert.Single(_window.WorkPanels);
            Click(view.DetachButton);
            Settle();
            Assert.Null(_window.Session);
        }
    });

    [Fact]
    public void The_panel_tells_who_is_there_and_what_was_done() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        var view = SessionPanel();
        Assert.Equal(["Everyone, ", "Anna, you", "Boris, terminal"], Folk(view));
        Assert.Contains("you and 1 other", Text);
        DeviceOf(theirs, 1).Name = "Theirs";
        Until(() => view.Steps.Items.Count == 1);
        DeviceOf(m, 0).Name = "Mine";
        Until(() => view.Steps.Items.Count == 2);
        // The newest is the first.
        Assert.Equal(["Anna: Change name of device", "Boris: Change name of device"], Shown(view));
        Assert.Contains("Theirs", Lines(view)[1].Changes);
        Assert.Contains("Mine", Lines(view)[0].Changes);
        // Each of them has a colour, and it is the same everywhere.
        Assert.Equal([1, 2], view.Folk.Items.Cast<FolkLine>().Skip(1).Select(f => f.Marks.Single().Number));
        Assert.Equal([1, 2], Lines(view).Select(l => l.Marks.Single().Number));

        // What they have chosen is told, and one can go there.
        other.Look(DeviceOf(theirs, 1).Id, "1.1.2 Theirs");
        Until(() => Folk(view)[2] == "Boris, terminal, 1.1.2 Theirs");
        var go = Below(FolkItem(view, "Boris")).OfType<ToolButton>().Single();
        Assert.True(go.IsVisible);
        Assert.False(Below(FolkItem(view, "Anna")).OfType<ToolButton>().Single().IsVisible);
        Select("1.1.1");
        Click(go);
        Settle();
        Assert.Equal(DeviceOf(m, 1), _window.Tree.SelectedItem is ProjectNode n ? n.Target : null);

        // Only what one of them has done.
        Click(FolkItem(view, "Boris"));
        Assert.Equal(["Boris: Change name of device"], Shown(view));
        Assert.Contains("1 of 2 steps", Text);
        Click(FolkItem(view, "Everyone"));
        Assert.Equal(2, view.Steps.Items.Count);
        Click(view.Query);
        Type("theirs");
        Assert.Equal(["Boris: Change name of device"], Shown(view));
        Type("x");
        Assert.Empty(Shown(view));
        Assert.Contains("No matching steps", Text);
        view.Query.Text = "";
        Settle();

        // All of a step is below the list, and it can be taken back, whoever has done it.
        Click(RowOf(view, Lines(view)[1]));
        Assert.True(view.Whole.IsVisible);
        Assert.StartsWith("Change name of device\nBoris, ", view.Whole.Text, StringComparison.Ordinal);
        Assert.Contains("Theirs", view.Whole.Text);
        Click(view.TakeButton);
        Settle();
        Assert.Equal("Two channels", DeviceOf(m, 1).Name);
        Arrive(other, () => DeviceOf(theirs, 1).Name == "Two channels" && view.Steps.Items.Count == 3);
        Assert.Equal(["Anna: Revert “Change name of device” of Boris", "Anna: Change name of device", "Boris: Change name of device – reverted by Anna"], Shown(view));
        Assert.Contains("1 step reverted. Undo restores it.", Text);
        // It is chosen still, and there is nothing to do with it now.
        Assert.Contains("Already reverted", Text);
        Assert.False(view.TakeButton.IsEnabled);
        Click(_window.UndoQuick);
        Arrive(other, () => DeviceOf(theirs, 1).Name == "Theirs");
        Assert.Equal("Theirs", DeviceOf(m, 1).Name);
        Until(() => Shown(view).Contains("Boris: Change name of device"));
        Assert.True(view.TakeButton.IsEnabled);
    });

    [Theory]
    [InlineData("Boris", "B")]
    [InlineData("Boris 2", "B2")]
    [InlineData("Dora Miller", "DM")]
    [InlineData("élan", "É")]
    [InlineData("Claude Code (Anna)", "CA")]
    [InlineData("Claude Code 2 (Anna)", "C2A")]
    [InlineData("Codex (Dora Miller)", "CD")]
    [InlineData("Claude Code (no owner)", "C")]
    [InlineData("Claude Code 2 (no owner)", "C2")]
    [InlineData("(Anna)", "A")]
    [InlineData("()", "?")]
    public void The_mark_of_an_agent_shows_whose_it_is(string name, string letters) => Assert.Equal(letters, PeopleMarks.LettersOf(name));

    [Fact]
    public void All_that_somebody_has_done_goes_from_the_panel() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        var view = SessionPanel();
        DeviceOf(theirs, 1).Name = "Theirs";
        GroupOf(theirs, 0).Name = "Changed";
        DeviceOf(theirs, 1).Description = "And more";
        Arrive(other, () => view.Steps.Items.Count == 3);
        DeviceOf(m, 0).Name = "Mine";
        Until(() => view.Steps.Items.Count == 4);
        // They leave, and what they have done can go all the same.
        other.Dispose();
        Until(() => Folk(view) is ["Everyone, ", "Anna, you", "Boris, has left"]);
        Assert.Equal(4, view.Steps.Items.Count);
        // The mouse is over the letters. Once somebody has read a text, they are a thing of their own there.
        Assert.Contains("has left", Text);
        void Ask() => Click(Below(FolkItem(view, "Boris")).OfType<TextBlock>().First(t => t.Text == "Boris"), button: 1);
        Ask();
        // To ask for the menu chooses nobody.
        Assert.Equal(4, view.Steps.Items.Count);
        Click("Revert all 3 steps of Boris");
        Settle();
        Assert.Equal(("Mine", "Two channels", "", "Kitchen"), (DeviceOf(m, 0).Name, DeviceOf(m, 1).Name, DeviceOf(m, 1).Description, GroupOf(m, 0).Name));
        Until(() => view.Steps.Items.Count == 5);
        Assert.Equal("Anna: Revert 3 steps of Boris", Shown(view)[0]);
        Assert.All(Lines(view).Where(l => l.By == "Boris"), l => Assert.True(l.IsPale));
        Assert.Contains("3 steps reverted. Undo restores them.", Text);
        // There is nothing left of theirs.
        Ask();
        var menu = view.Folk.ContextMenu!;
        Assert.Equal(["_Go to selection: False", "Show _only steps of Boris: True", "_Revert all 0 steps of Boris: False"], menu.Items.Cast<MenuItem>().Select(i => $"{i.Header}: {i.IsEnabled}"));
        menu.IsOpen = false;
        Settle();
    });

    [Fact]
    public void The_steps_stay_in_place_while_one_reads() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        for (var i = 0; i < 80; i++) DeviceOf(theirs, 1).Name = $"Name {i}";
        var view = SessionPanel();
        Arrive(other, () => view.Steps.Items.Count == 80);
        var scroll = Below(view.Steps).OfType<ScrollViewer>().First();
        scroll.ScrollToVerticalOffset(30);
        Settle();
        var at = (StepLine)view.Steps.Items[30];
        var before = PlaceOf(RowOf(view, at)).Top;
        for (var i = 0; i < 3; i++) DeviceOf(theirs, 0).Name = $"More {i}";
        Arrive(other, () => view.Steps.Items.Count == 83);
        Settle(50);
        Assert.Equal(before, PlaceOf(RowOf(view, at)).Top, 1);
        // At the top the new ones come into sight.
        scroll.ScrollToVerticalOffset(0);
        Settle();
        DeviceOf(theirs, 0).Name = "The last";
        Until(() => view.Steps.Items.Count == 84);
        Assert.Equal(0, scroll.VerticalOffset);
        Assert.Contains("The last", Lines(view)[0].Changes);
    });

    [Fact]
    public void People_are_seen_in_the_tree_and_in_the_tables() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        Select("1.1  ");
        var line = NodesOf(_window.Tree).Single(n => n.Target is Knx.Ets.Sdk.Project.Line { AddressString: "1.1" });
        line.IsExpanded = true;
        Row RowFor(Device d) => _window.Table.Items.Cast<Row>().Single(r => r.Of.Id == d.Id);
        other.Look(DeviceOf(theirs, 1).Id, "1.1.2 Two channels");
        Until(() => RowFor(DeviceOf(m, 1)).IsVisited);
        Assert.Equal("Boris", RowFor(DeviceOf(m, 1)).Visitors);
        Assert.Same(PeopleMarks.ColourOf(2), RowFor(DeviceOf(m, 1)).VisitColour);
        Assert.False(RowFor(DeviceOf(m, 0)).IsVisited);
        string Marked() => string.Join(", ", NodesOf(_window.Tree).Where(n => n.People.Count > 0).Select(n => n.Text));
        Assert.StartsWith("1.1.2", Marked(), StringComparison.Ordinal);
        // A closed line stands for what is below it.
        line.IsExpanded = false;
        Until(() => Marked().StartsWith("1.1  ", StringComparison.Ordinal));
        // A search folder does not: it has only found the device.
        Assert.DoesNotContain(NodesOf(_window.Tree), n => n.People.Count > 0 && n.Key is SearchFolders or SearchFolder);
        line.IsExpanded = true;
        Until(() => Marked().StartsWith("1.1.2", StringComparison.Ordinal));
        // The mark goes along with them.
        other.Look(DeviceOf(theirs, 0).Id, "1.1.1");
        Until(() => RowFor(DeviceOf(m, 0)).IsVisited);
        Assert.False(RowFor(DeviceOf(m, 1)).IsVisited);
        other.Dispose();
        Until(() => Marked().Length == 0);
        Assert.False(RowFor(DeviceOf(m, 0)).IsVisited);
    });

    [Theory, MemberData(nameof(EveryTheme))]
    public void Every_theme_shows_a_session(string skin, string shade)
    {
        Prefer(("Theme", skin), ("Shade", shade));
        InSession((m, other) => Reading(NameOf(skin, shade), seen =>
        {
            (_frame.Width, _frame.Height) = (1440, 900);
            var theirs = new Model(other.File);
            using var agent = SessionClient.Attach(_window.Sessions, "sample", "Claude", "agent", _ => { }, pass: _window.Session!.Invite(AgentLevel.ProjectAndBus));
            var its = new Model(agent.File);
            void All() { for (var i = 0; i < 60; i++) { Thread.Sleep(2); Settle(); other.Pump(); agent.Pump(); } }
            DeviceOf(theirs, 0).Name = "Hall light";
            All();
            DeviceOf(its, 1).Description = "Two channels for the living room";
            GroupOf(its, 1).Name = "Hall ceiling";
            All();
            DeviceOf(m, 1).Name = "Living room";
            using (var gone = SessionClient.Attach(_window.Sessions, "sample", "Dora Miller", "window", _ => { })) DeviceOf(new Model(gone.File), 0).Description = "Behind the door";
            All();
            other.Look(DeviceOf(theirs, 0).Id, "1.1.1 Hall light");
            agent.Look(GroupOf(its, 1).Id, "0/0/2 Hall ceiling");
            Select("1.1.1");
            var view = SessionPanel();
            All();
            Assert.Equal(["Everyone", "Anna", "Boris", Claude, "Dora Miller"], view.Folk.Items.Cast<FolkLine>().Select(f => f.Name));
            Click(RowOf(view, Lines(view)[^1]));
            Click(view.TakeButton);
            Settle();
            DeviceOf(m, 0).Description = "Here";
            All();
            // Two drafts: one of the agent, which is ready, and one's own.
            using var there = SessionClient.Attach(_window.Sessions, agent.BeginDraft(Blinds).Name, "Claude", "agent", _ => { }, pass: agent.Pass);
            var draft = new Model(there.File);
            DeviceOf(draft, 0).Name = "Blind drive";
            NewGroup(draft, "Blind up and down");
            there.SetReady(true, "One blind, with up and down.");
            var mine = _window.Session!.BeginDraft("Other lamps in the hall");
            for (var i = 0; i < 400 && (view.Drafts.Items.Count < 2 || !DraftsIn(view)[0].Contains("pending since", StringComparison.Ordinal)); i++) All();
            Click(RowOf(view, Lines(view)[2]));
            _window.Notices.CloseAll();
            _window.Session!.Allow(_window.Session.People.Single(p => p.Name == "Boris"), Right.Look);
            var asked = agent.Bus.Ask(BusDeed.Load, "Download application 1.1.2 Living room", [new(0x1102, false, "Living room", "the whole program with parameters and group addresses")], "Waiting for the programming button was tested with virtual devices only.");
            for (var i = 0; i < 400 && _window.Session.Questions.Count == 0; i++) All();
            _window.Notices.Tell(new("Session sample reconnected. All changes sent.") { Kind = NoticeKind.Good });
            _window.Notices.Tell(new("Boris changed Name of Device 1.1.1 to “Hall light” at the same time. Your value “Hall” was kept.", new NoticeAction("Show", () => { }), new NoticeAction("Use Theirs", () => { })));
            _window.Notices.Tell(new("The session cannot save changes: There is no space left. Changes are kept and sent again.", new NoticeAction("Save a Copy…", () => { })) { Kind = NoticeKind.Error, CanClose = false });
            _window.Notices.Tell(new("Selection deleted by Claude: Device 1.1.3 Dimmer.", new NoticeAction("Restore", () => { })) { Kind = NoticeKind.Warning });
            Settle(300);
            Assert.StartsWith($"{Claude} requests permission to access devices", _window.Notices[0].Text);
            Assert.Equal("terminal, read-only, 1.1.1 Hall light", Folk(view)[2]["Boris, ".Length..]);
            seen(_frame, "session");
            if (skin == "Workbench")
            {
                MenuOf(view, Claude);
                CaptureMenu(view.Folk.ContextMenu, $"rights-{shade}");
                view.Folk.ContextMenu.IsOpen = false;
            }
            InWindow<InviteWindow>(() => _window.InviteAgent(), w => { Click(w.ProjectAndBus); Settle(300); seen(w, "invite"); Press(27); });
            InWindow<QuestionWindow>(() => Answer("Details…"), w => { Type("Not now"); Settle(300); seen(w, "question"); Click(w.Later); });
            // What is different in a draft, with a conflict.
            DeviceOf(m, 0).Name = "Hall";
            InWindow<MergeWindow>(() => _window.TakeOver(there.Draft!), w => { Assert.Contains(w.Merge.Items, i => i.IsConflict); seen(w, "takeover"); });
            _window.OpenDraft(mine);
            Settle(300);
            Assert.True(_window.DraftBar.IsVisible);
            seen(_frame, "draft");
            // The way to another computer, which takes some time and has failed.
            InWindow<WaitWindow>(() => new WaitWindow(_frame, "Connecting to building…", new TaskCompletionSource().Task).ShowDialog(), w => { seen(w, "wait"); Press(27); });
            using var place = new OtherPlace { Trouble = "building did not accept the sign-in. A password cannot be entered here. Set up sign-in with a key: create one with “ssh-keygen” and copy it with “ssh-copy-id building”." };
            _window.Sessions.Road = SessionStore.UsualRoad;
            Preferences.Current.Computers.AddRange(["building", "garage.local"]);
            AttachLines();
            Type("on another");
            Press(Enter);
            Settle();
            seen(_frame, "computers");
            Press(Enter);
            Until(() => LinesOf(QuickNow).Contains("*Retry"));
            seen(_frame, "far");
            CloseQuick();
        }));
    }

    // ---------------------------------------------------------------- notices

    /// <summary>Everything is told at once, and not only when it has lasted for some seconds.</summary>
    private void Soon(Action test)
    {
        var (soon, patience) = (ProjectView.Soon, ProjectView.Patience);
        (ProjectView.Soon, ProjectView.Patience) = (TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(300));
        try { test(); }
        finally { (ProjectView.Soon, ProjectView.Patience) = (soon, patience); }
    }

    [Fact]
    public void A_line_that_breaks_is_told_and_heals() => InSession((m, other) => Soon(() =>
    {
        var theirs = new Model(other.File);
        var view = SessionPanel();
        LoseSession();
        Until(() => _window.Notices.Count > 0);
        Assert.Matches("^Warning: Session sample unavailable since .*\\. Changes are kept and sent after reconnection\\.$", Assert.Single(NoticesNow));
        Assert.Contains("Session sample: unavailable", Text);
        // The work goes on, and it is told how much of it waits.
        DeviceOf(m, 0).Name = "Meanwhile";
        Until(() => Assert.Single(NoticesNow).EndsWith("sent after reconnection (1 step pending).", StringComparison.Ordinal));
        Assert.Contains("Session sample: unavailable, 1 step pending", Text);
        Assert.Contains("1 step pending", view.State.Text);
        Assert.Equal(["Anna: Change name of device – pending"], Shown(view));
        Click(RowOf(view, Lines(view)[0]));
        Assert.Contains("Not yet sent to the session", Text);
        // Nobody can take back what is on its way, but it can be undone.
        Assert.False(view.TakeButton.IsEnabled);
        FindSession();
        Arrive(other, () => DeviceOf(theirs, 0).Name == "Meanwhile");
        Until(() => NoticesNow is ["Good: Session sample reconnected. All changes sent."]);
        Until(() => Shown(view) is ["Anna: Change name of device"]);
        Assert.Contains("you and 1 other", Text);
    }));

    [Fact]
    public void A_short_break_is_not_told() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        LoseSession();
        Until(() => !_window.Session!.IsConnected);
        DeviceOf(m, 0).Name = "Meanwhile";
        FindSession();
        Arrive(other, () => DeviceOf(theirs, 0).Name == "Meanwhile" && _window.Session!.IsConnected);
        Assert.Empty(NoticesNow);
    });

    [Fact]
    public void A_notice_of_the_line_does_not_come_again_when_it_was_closed() => InSession((m, _) => Soon(() =>
    {
        LoseSession();
        Until(() => _window.Notices.Count > 0);
        Click(Below(_window.NoticeBar).OfType<ButtonBase>().Single(b => b.IsVisible && b.DataContext is Notice));
        Settle();
        Assert.Empty(NoticesNow);
        DeviceOf(m, 0).Name = "Meanwhile";
        Settle(200);
        Assert.Empty(NoticesNow);
        Assert.Contains("1 step pending", Text);
        // The next time it is told again.
        FindSession();
        Until(() => _window.Session!.IsConnected && _window.Session.Waiting == 0, 1000);
        Assert.Empty(NoticesNow);
        LoseSession();
        Until(() => _window.Notices.Count > 0);
    }));

    [Fact]
    public void A_session_that_cannot_write_is_told() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        _window.Sessions.Writing = () => throw new IOException("There is no space left.");
        try
        {
            DeviceOf(m, 0).Name = "Kept here";
            Until(() => _window.Notices.Count > 0);
            Assert.Equal("Error: The session cannot save changes: There is no space left. Changes are kept and sent again.", Assert.Single(NoticesNow));
            // It stays as long as that is so.
            Assert.False(Assert.Single(_window.Notices).CanClose);
            Assert.Contains("Save a Copy…", Text);
        }
        finally { _window.Sessions.Writing = null; }
        Until(() => _window.Notices.Count == 0, 1500);
        Arrive(other, () => DeviceOf(theirs, 0).Name == "Kept here");
    });

    /// <summary>Their step is in the session, and the window has not heard of it.</summary>
    private static void Send(SessionClient other, Action what)
    {
        what();
        for (var i = 0; i < 400 && other.Waiting > 0; i++) { Thread.Sleep(5); other.Pump(); }
        Assert.Equal(0, other.Waiting);
    }

    /// <summary>A device of the project that is open.</summary>
    private Device Mine(int n) => DeviceOf(new Model(_window.Model!.File), n);

    /// <summary>The program is started, and opens what was open the last time.</summary>
    private void StartAgain()
    {
        _frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache"));
        _frame.Show();
        (_window.StartSession, _window.Person) = (Serve, "Anna");
        Settle();
        _frame.RestorePrevious();
        Settle();
    }

    /// <summary>The program is ended while a project is in a session. The session goes on, and at the next start the project is there again as the session has it, and not as the file does.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void A_project_goes_back_into_its_session(bool isOver) => With(() =>
    {
        Leave(_frame);
        StartAgain();
        try
        {
            Assert.True(_frame.Open(ExampleFile("Office")));
            Assert.True(_frame.Open(ExampleFile("Workshop")));
            Settle();
            _window.BeginSession("workshop");
            var store = _window.Sessions;
            Mine(0).Name = "Hall light";
            _window.FindRows.Text = "light";
            Until(() => _window.Session!.Waiting == 0);
            _frame.CloseAll();
            Settle();
            Assert.False(_frame.IsVisible);
            using (var other = SessionClient.Attach(store, "workshop", "Boris", "terminal", _ => { }))
            {
                Send(other, () => DeviceOf(new Model(other.File), 1).Name = "Of Boris");
                if (isOver) other.End();
            }
            StartAgain();
            Assert.Equal(["Office", "Workshop"], _frame.Tabs.Select(t => t.Model!.File.Name));
            Assert.Equal("Workshop", _window.Model!.File.Name);
            Assert.Null(_frame.Tabs[0].Session);
            Assert.Equal(isOver ? null : "workshop", _window.Session?.Name);
            Assert.Equal(isOver ? "Two channels" : "Of Boris", Mine(1).Name);
            Assert.Equal(isOver ? "" : "Hall light", Mine(0).Name);
            Assert.Equal("light", _window.FindRows.Text);
            Settle(100);
            Assert.Empty(NoticesNow);
        }
        finally { _server?.Dispose(); }
    });

    /// <summary>The file of a session is opened by itself. One hears of it, and can go there instead.</summary>
    [Fact]
    public void A_file_that_belongs_to_a_session() => With(() =>
    {
        (_window.StartSession, _window.Person) = (Serve, "Anna");
        var path = ExampleFile("Workshop");
        Assert.True(_window.Open(path));
        _window.BeginSession("workshop");
        try
        {
            using var other = Join("workshop");
            Mine(0).Name = "Hall light";
            Until(() => _window.Session!.Waiting == 0);
            Assert.True(_window.CloseProject());
            // Another file has nothing to do with it.
            Assert.True(_frame.Open(ExampleFile("Office")));
            Settle(100);
            Assert.Empty(NoticesNow);
            Assert.True(_frame.Open(path));
            Until(() => _window.Notices.Count > 0);
            Assert.Equal("Warning: This project is also open in session workshop (Boris). The session has unsaved changes. Changes made here are not part of the session. The last save overwrites the other.", Assert.Single(NoticesNow));
            Assert.Equal("", Mine(0).Name);
            Answer("Attach");
            Settle();
            Assert.Equal("workshop", _window.Session?.Name);
            Assert.Equal("Hall light", Mine(0).Name);
            Assert.Equal(["Office", "Workshop"], _frame.Tabs.Select(t => t.Model!.File.Name));
            Assert.Empty(NoticesNow);
            // The file is open here, and that is the tab with the session.
            Assert.True(_frame.Open(path));
            Assert.Equal(2, _frame.Tabs.Count);
        }
        finally { _server?.Dispose(); }
    });

    [Fact]
    public void Two_set_the_same_and_the_value_of_the_window_counts() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        Send(other, () => DeviceOf(theirs, 0).Name = "From Boris");
        DeviceOf(m, 0).Name = "From Anna";
        Until(() => _window.Notices.Count > 0);
        Assert.Equal("News: Boris changed Name of Device 1.1.1 to “From Boris” at the same time. Your value “From Anna” was kept.", Assert.Single(NoticesNow));
        Answer("Show");
        Assert.Equal(DeviceOf(m, 0), (_window.Tree.SelectedItem as ProjectNode)?.Target);
        Assert.Single(NoticesNow);
        Answer("Use Theirs");
        Settle();
        Assert.Empty(NoticesNow);
        Assert.Equal("From Boris", DeviceOf(m, 0).Name);
        Arrive(other, () => DeviceOf(theirs, 0).Name == "From Boris");
        Press('Z', true);
        Assert.Equal("From Anna", DeviceOf(m, 0).Name);
    });

    /// <summary>The project shows it, and so do the path at the top and the properties, whichever panel was used before.</summary>
    [Theory, InlineData("Show", true), InlineData("Show", false), InlineData("Restore", true), InlineData("Restore", false)]
    public void What_a_notice_leads_to_is_in_the_panel_of_the_project(string action, bool hasOwnWindow) => InSession((m, other) =>
    {
        _frame.Height = 1000;
        Select("1.1.1");
        var panel = _window.OpenPanel("Topology", Dock.Top);
        foreach (var n in NodesOf(panel.Project!.Outline)) n.IsExpanded = true;
        if (hasOwnWindow)
        {
            _window.FloatOrDock(panel);
            Settle();
            (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left + _frame.ActualWidth, _frame.Top);
        }
        Settle();
        ClickLine(panel.Project.Outline, "1.1.2");
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        var theirs = new Model(other.File);
        if (action == "Show")
        {
            Send(other, () => DeviceOf(theirs, 0).Name = "From Boris");
            DeviceOf(m, 0).Name = "From Anna";
        }
        else other.File.History.Do("Delete", () => theirs.Remove([DeviceOf(theirs, 0).Element()]));
        Until(() => _window.Notices.Count > 0);
        Answer(action);
        Settle();
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        Assert.Equal(["1.1.1"], _window.Selection!.Cast<Device>().Select(d => d.IndividualAddressString));
        Assert.Contains("1.1.1", Below(_window.PropertiesBody).OfType<TextBox>().Where(t => t.IsVisible).Select(t => t.Text));
    });

    /// <summary>The menu gives the keyboard back to where it was in the project, and the project is what one goes to.</summary>
    [Theory, InlineData("tree"), InlineData("table")]
    public void Where_somebody_is_can_be_seen_in_the_panel_of_the_project(string keyboard) => InSession((m, other) =>
    {
        _frame.Height = 1000;
        Select("1.1  ");
        var panel = _window.OpenPanel("Topology", Dock.Top);
        foreach (var n in NodesOf(panel.Project!.Outline)) n.IsExpanded = true;
        _window.FloatOrDock(panel);
        // The menu opens over this one, and not over the panel of the project.
        _window.OpenPanel("Buildings", Dock.Top);
        Settle();
        (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left + _frame.ActualWidth, _frame.Top);
        Settle();
        if (keyboard == "tree") ClickLine(_window.Tree, "1.1  "); else Click(RowOf(DeviceOf(m, 1)));
        ClickLine(panel.Project.Outline, "1.1.2");
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        other.Look(DeviceOf(new Model(other.File), 0).Id, "1.1.1");
        Until(() => _window.Session!.Others.Any(p => p.Where == "1.1.1"));
        Click(_window.SessionMenu);
        Settle(300);
        Click(_window.SessionMenu.Items.OfType<MenuItem>().Single(i => i.Header is string s && s.StartsWith("Boris", StringComparison.Ordinal)));
        Settle();
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        Assert.Equal(["1.1.1"], _window.Selection!.Cast<Device>().Select(d => d.IndividualAddressString));
    });

    [Fact]
    public void Two_set_the_same_and_that_of_the_other_counts() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        DeviceOf(m, 0).Name = "From Anna";
        Until(() => _window.Session!.Waiting == 0);
        DeviceOf(theirs, 0).Name = "From Boris";
        Arrive(other, () => _window.Notices.Count > 0);
        Assert.Equal("From Boris", DeviceOf(m, 0).Name);
        Assert.Equal("News: Boris changed Name of Device 1.1.1 to “From Boris” at the same time. Your value “From Anna” was replaced.", Assert.Single(NoticesNow));
        // They change it once more, so there is nothing that could come back.
        DeviceOf(theirs, 0).Name = "And again";
        Until(() => DeviceOf(m, 0).Name == "And again");
        Answer("Use Mine");
        Settle();
        Assert.Equal("And again", DeviceOf(m, 0).Name);
        Assert.Equal("Warning: Restore own value: no effect, all of it was changed since.", Assert.Single(NoticesNow));
    });

    [Theory, InlineData(false), InlineData(true)]
    public void What_one_has_chosen_is_deleted_by_somebody_else(bool isInPanel) => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        Select(isInPanel ? "1.1.1" : "1.1.2");
        if (isInPanel) ClickLine(TopologyBeside(), "1.1.2");
        var id = DeviceOf(m, 1).Id;
        other.File.History.Do("Delete", () => theirs.Remove([DeviceOf(theirs, 1).Element()]));
        Until(() => _window.Notices.Count > 0);
        Assert.Equal("News: Selection deleted by Boris: Device 1.1.2 Two channels.", Assert.Single(NoticesNow));
        Assert.Null(m.File.Find(id));
        Answer("Restore");
        Settle();
        Assert.NotNull(m.File.Find(id));
        Assert.Empty(NoticesNow);
        Assert.StartsWith("1.1.2", (_window.Tree.SelectedItem as ProjectNode)?.Text, StringComparison.Ordinal);
        // What nobody looks at is not told.
        other.File.History.Do("Delete", () => { });
        Arrive(other, () => other.File.Find(id) != null);
        Select("1.1.1");
        other.File.History.Do("Delete", () => theirs.Remove([DeviceOf(theirs, 1).Element()]));
        Until(() => m.File.Find(id) == null);
        Assert.Empty(NoticesNow);
    });

    [Fact]
    public void The_end_of_a_session_is_told() => InSession((m, other) =>
    {
        var view = SessionPanel();
        other.End();
        Until(() => _window.Notices.Count > 0);
        Assert.Equal("Warning: Boris has ended the session. The project stays open as a separate copy.", Assert.Single(NoticesNow));
        Assert.Contains("Save a Copy…", Text);
        Assert.Null(_window.Session);
        Assert.False(_window.PeopleButton.IsVisible);
        Assert.True(view.Alone.IsVisible);
        DeviceOf(m, 0).Name = "Alone";
        Settle();
        Assert.Contains(NodesOf(_window.Tree), n => n.Text == "1.1.1  Alone");
    });

    /// <summary>Nobody waits until somebody else has finished writing, and nobody has to begin anew.</summary>
    [Fact]
    public void What_is_typed_in_a_table_stays_while_others_work() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        var devices = theirs.Project.DefaultInstallation.AllDevices;
        Select("1.1  ");
        WriteInCell(1, "Description", "By the d");
        foreach (var (what, isThere) in new (Action, Func<bool>)[]
        {
            (() => DeviceOf(theirs, 0).Name = "Another row", () => Text.Contains("Another row", StringComparison.Ordinal)),
            (() => DeviceOf(theirs, 1).Name = "This row", () => Text.Contains("This row", StringComparison.Ordinal)),
            (() => DeviceOf(theirs, 1).Description = "Of Boris", () => DeviceOf(m, 1).Description == "Of Boris"),
            // The row goes to another place, or another one goes past it.
            (() => Workbench.SetAddress(DeviceOf(theirs, 0), "1.1.200"), () => Text.Contains("1.1.200", StringComparison.Ordinal)),
            (() => Workbench.SetAddress(DeviceOf(theirs, 1), "1.1.210"), () => Text.Contains("1.1.210", StringComparison.Ordinal)),
            (() => devices.Copy([DeviceOf(theirs, 0)], 1), () => _window.Table.Items.Count == 3),
            (() => theirs.File.History.Do("Delete", () => theirs.Remove([DeviceOf(theirs, 0).Element()])), () => _window.Table.Items.Count == 2),
        })
        {
            Send(other, what);
            Until(isThere);
            Assert.True(IsWriting);
            Assert.Equal("By the d", Assert.IsType<TextBox>(Keyboard.FocusedElement).Text);
        }
        Assert.Empty(NoticesNow);
        var heard = new List<string>();
        other.Crossed += same => heard.Add(same.Text);
        Type("oor");
        Press(Enter);
        Settle();
        Assert.False(IsWriting);
        Assert.Equal("By the door", DeviceOf(m, 0).Description);
        // Anna has not seen the value of Boris under her text, so both are told.
        Assert.Equal(["News: Boris changed Description of Device 1.1.210 This row to “Of Boris” at the same time. Your value “By the door” was kept."], NoticesNow);
        Arrive(other, () => DeviceOf(theirs, 0).Description == "By the door");
        Assert.Equal(["Anna changed Description of Device 1.1.210 This row to “By the door” at the same time. Your value “Of Boris” was replaced."], heard);
        Answer("Use Theirs");
        Settle();
        Assert.Equal("Of Boris", DeviceOf(m, 0).Description);
        Arrive(other, () => DeviceOf(theirs, 0).Description == "Of Boris");
    });

    [Fact]
    public void A_field_that_nobody_has_typed_in_shows_what_others_set() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        void Theirs(string text) { Send(other, () => DeviceOf(theirs, 1).Name = text); Until(() => DeviceOf(m, 1).Name == text); Settle(); }
        Select("1.1  ");
        WriteInCell(1, "Name", "");
        // All of it is marked, and the next letter takes its place, whatever it is by now.
        var cell = (TextBox)Keyboard.FocusedElement;
        Theirs("One");
        Assert.Equal(("One", true), (cell.Text, IsWriting));
        Theirs("Two");
        cell.SelectAll();
        Theirs("Three");
        Type("Mine");
        Assert.Equal("Mine", cell.Text);
        // Escape goes back to what is there now.
        Theirs("Four");
        Press(EscapeKey);
        Press(EscapeKey);
        Settle();
        Assert.Equal((false, "Four"), (IsWriting, DeviceOf(m, 1).Name));
        Assert.Contains("Four", Text);
        // The same in the properties.
        Select("1.1.2");
        var box = BoxOf("Name");
        Click(box);
        Press(A, true);
        Theirs("Five");
        Assert.Equal("Five", box.Text);
        Type("Mine");
        Theirs("Six");
        Assert.Equal("Mine", box.Text);
        Press(EscapeKey);
        Assert.Equal("Six", box.Text);
        // What was seen is no news.
        Press(A, true);
        Type("Mine");
        Press(Enter);
        Settle();
        Assert.Equal("Mine", DeviceOf(m, 1).Name);
        Assert.Empty(NoticesNow);
        Arrive(other, () => DeviceOf(theirs, 1).Name == "Mine");
        Type("Again");
        Theirs("Seven");
        Press(Enter);
        Settle();
        Assert.Equal("Again", DeviceOf(m, 1).Name);
        Assert.Equal(["News: Boris changed Name of Device 1.1.2 to “Seven” at the same time. Your value “Again” was kept."], NoticesNow);
    });

    /// <summary>Links are not one value: what both have done to them goes together.</summary>
    [Fact]
    public void Links_that_are_typed_go_together_with_those_of_others() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        static ComObjectInstanceRef First(Model model) => DeviceOf(model, 0).ComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
        Assert.Equal("0/0/1, 2/1/1", Workbench.LinksOf(First(m)));
        Select("1.1.1");
        WriteInCell(0, "Group Addresses", "0/0/1, 2/1/1, 5/5/5");
        Send(other, () => Workbench.SetLinks(First(theirs), "0/0/1, 0/0/2"));
        Until(() => Workbench.LinksOf(First(m)) == "0/0/1, 0/0/2");
        Assert.True(IsWriting);
        Press(Enter);
        Settle();
        // One of them has put 0/0/2 in the place of 2/1/1, and the other one has added 5/5/5.
        Assert.Equal("0/0/1, 5/5/5, 0/0/2", Workbench.LinksOf(First(m)));
        Arrive(other, () => Workbench.LinksOf(First(theirs)) == "0/0/1, 5/5/5, 0/0/2");
        Assert.Empty(NoticesNow);
    });

    [Fact]
    public void What_is_typed_for_a_parameter_stays_while_others_work() => InSession((m, other) =>
    {
        var theirs = new Model(other.File);
        static string Delay(Model model) => ProjectWords.ParametersOf(DeviceOf(model, 1)).Single(p => p.Item.Label == "Delay").Item.Value;
        Select("1.1.2");
        Page("rameters");
        _window.Parameters.PageTree.Items.Cast<PageNode>().SelectMany(p => p.All).Single(p => p.Title == "B").IsSelected = true;
        Settle();
        var box = BoxOf("Delay");
        Click(box);
        Press(A, true);
        Type("1");
        Send(other, () => DeviceOf(theirs, 1).Name = "Theirs");
        Until(() => Text.Contains("Theirs", StringComparison.Ordinal));
        Assert.Equal(("1", true), (box.Text, box.IsKeyboardFocused));
        Type("2");
        Press(Enter);
        Settle();
        Assert.Equal("12", Delay(m));
        Arrive(other, () => Delay(theirs) == "12");
    });

    [Fact]
    public void What_a_damaged_log_has_lost_is_told() => InSession((m, _) =>
    {
        foreach (var name in new[] { "First", "Second", "Third" }) DeviceOf(m, 0).Name = name;
        Until(() => _window.Session!.Waiting == 0);
        Assert.True(_window.CloseProject());
        LoseSession();
        SixSeven.Sdk.Tests.SessionDisk.Damage(_window.Sessions, 1);
        FindSession();
        Assert.True(_window.Attach("sample"));
        Until(() => _window.Notices.Count > 0);
        var told = Assert.Single(NoticesNow);
        Assert.StartsWith("Error: The log of session sample is damaged. Changes after ", told);
        Assert.Contains(" are lost. Damaged log: ", told);
        Assert.Equal("First", DeviceOf(new(_window.Model!.File), 0).Name);
        // Once is enough.
        _window.Notices.CloseAll();
        DeviceOf(new(_window.Model!.File), 0).Name = "Again";
        Until(() => _window.Session!.Waiting == 0);
        Assert.Empty(NoticesNow);
    });

    [Fact]
    public void Closing_waits_for_what_has_not_arrived() => InSession((m, _) => Soon(() =>
    {
        LoseSession();
        DeviceOf(m, 0).Name = "Meanwhile";
        Until(() => !_window.Session!.IsConnected);
        var asked = Answer(_ => false, () => Assert.False(_window.CloseProject()));
        Assert.Equal("Session sample is unavailable. 1 step not sent. Save a copy of the project?", Assert.Single(asked));
        Assert.Same(m.File, _window.Model!.File);
        // When it can be reached again nothing is asked.
        FindSession();
        ProjectView.Patience = TimeSpan.FromSeconds(10);
        Assert.Empty(Answer(_ => false, () => Assert.True(_window.CloseProject())));
        Assert.Null(_window.Model);
        Assert.Equal("Meanwhile", DeviceOf(new(Keep(SessionClient.Attach(_window.Sessions, "sample", "Clara", "terminal", _ => { })).File), 0).Name);
    }));

    private readonly List<IDisposable> _kept = [];
    private T Keep<T>(T what) where T : IDisposable { _kept.Add(what); return what; }
}
