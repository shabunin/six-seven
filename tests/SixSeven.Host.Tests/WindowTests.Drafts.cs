using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host.Tests;

// Drafts: somebody works in a copy of the project, and the user takes over what they want of it.
public sealed partial class WindowTests
{
    private const string Blinds = "Blinds on the first floor";

    private static string[] DraftsIn(SessionView v) => [.. v.Drafts.Items.Cast<DraftLine>().Select(d => $"{d.Name}: {d.About}")];
    private static GroupAddress NewGroup(Model m, string name) => ((GroupRange)m.Find("P-0001-0_GR-2")!).GroupAddresses.Add(name, 1).Single();
    private static string[] Taking(MergeWindow w) => [.. w.Merge.Items.Select(i => $"{i.Name}: {i.Take}")];

    /// <summary>An agent that has begun a draft, and works in it.</summary>
    private (SessionClient Agent, SessionClient There, Model Its) Drafting(string about = Blinds, string name = "Claude")
    {
        var agent = Come(name);
        var draft = agent.BeginDraft(about);
        var there = SessionClient.Attach(_window.Sessions, draft.Name, name, "agent", _ => { }, pass: agent.Pass);
        Until(() => _window.Session!.Drafts.Any(d => d.About == about));
        return (agent, there, new(there.File));
    }

    [Fact]
    public void A_draft_is_begun_and_taken_over() => InSession((m, other) =>
    {
        var project = _window;
        var view = SessionPanel();
        Assert.True(view.NoDrafts.IsVisible);
        Assert.False(view.LookButton.IsVisible);
        InWindow<FormWindow>(() => Click(view.NewDraft), w =>
        {
            Assert.Contains("while the project stays as it is", Text);
            // It has to tell what it is for.
            Press(Enter);
            Assert.Contains("Say in a few words", Text);
            Type(Blinds);
            CaptureDemo(w, "draft-begin");
            Press(Enter);
        });
        Settle();
        var draft = _window;
        Assert.NotSame(project, draft);
        Assert.Equal((Blinds, "Anna"), (draft.OwnDraft?.About, draft.OwnDraft?.By));
        Assert.StartsWith($"Draft: {Blinds} [sample]", _frame.Title, StringComparison.Ordinal);
        Assert.Contains($"This is your draft “{Blinds}” in the session sample. The project itself stays as it is until this is taken over.", Text);
        Assert.Contains("Draft of sample: only you", Text);
        Assert.Equal((true, false), (draft.DraftBar.IsVisible, project.OwnDraft != null));
        // It has no file, no bus and no password of its own.
        Assert.False(draft.PasswordItem.IsEnabled);
        _window.BusMenu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, _window.BusMenu));
        Assert.False(Item(_window.BusMenu, "Connect…").IsEnabled);
        ((Device)draft.Model!.Find("P-0001-0_DI-1")!).Name = "In the draft";
        NewGroup(new Model(draft.Model.File), "Blind");
        Settle();
        Assert.False(draft.SaveItem.IsEnabled || draft.SaveQuick.IsEnabled);
        Assert.StartsWith($"Draft: {Blinds} [sample]", _frame.Title, StringComparison.Ordinal);

        _frame.Switch(project);
        Settle();
        Assert.Equal([$"{Blinds}: yours, at work"], DraftsIn(view));
        Assert.Equal((false, true), (view.NoDrafts.IsVisible, view.LookButton.IsEnabled));
        Assert.Equal(("", 3), (DeviceOf(m, 0).Name ?? "", m.Project.DefaultInstallation.AllGroupAddresses.Count));
        DeviceOf(m, 1).Description = "Of the project";
        var steps = m.File.History.Undoable.Count;

        // From the tab of the draft one comes to the project, for there it happens.
        _frame.Switch(draft);
        Settle();
        InWindow<MergeWindow>(() => Click(draft.TakeDraftButton), w =>
        {
            Assert.Same(project, _window);
            Assert.Equal("Take Over a Draft", w.Title);
            Assert.Contains("was begun by Anna", Text);
            Assert.DoesNotContain("has not said yet", Text);
            Assert.Equal(["Device 1.1.1 In the draft: Theirs", "Group address 0/0/3 Blind: Theirs"], Taking(w));
            Assert.Equal((true, Visibility.Collapsed), (w.Ends.IsChecked, w.Outside.Visibility));
            CaptureDemo(w, "draft-take");
            // Who wants nothing of it throws it away.
            foreach (var i in w.Merge.Items) i.Take = MergeTake.Nothing;
            Assert.False(w.Ok.IsEnabled);
            foreach (var i in w.Merge.Items) i.Take = MergeTake.Theirs;
            Click(w.Ok);
        });
        Settle();
        Assert.Same(project, _window);
        Assert.Equal([project], _frame.Desk.Tabs);
        Assert.Contains($"2 changes taken over from “{Blinds}”", Text);
        Assert.Equal(("In the draft", "Of the project", 4), (DeviceOf(m, 0).Name, DeviceOf(m, 1).Description, m.Project.DefaultInstallation.AllGroupAddresses.Count));
        Assert.Equal(steps + 1, m.File.History.Undoable.Count);
        Until(() => view.Drafts.Items.Count == 0);
        Assert.Equal($"Anna: Take over “{Blinds}” of Anna", Shown(view)[0]);
        Assert.Equal("Anna has taken the draft over: all 2 changes.", Assert.Single(_window.Session!.FormerDrafts).Words);
        Assert.Empty(NoticesNow);
        Menu("Edit", "_Undo");
        Settle();
        Assert.Equal(("", 3), (DeviceOf(m, 0).Name ?? "", m.Project.DefaultInstallation.AllGroupAddresses.Count));
        Arrive(other, () => new Model(other.File).Project.DefaultInstallation.AllGroupAddresses.Count == 3);
    });

    [Fact]
    public void An_agent_works_in_a_draft_and_the_user_takes_a_part_of_it() => InSession((m, other) =>
    {
        var view = SessionPanel();
        var (agent, there, its) = Drafting();
        using (agent) using (there)
        {
            Assert.Contains($"{Claude} works on a proposal: {Blinds}", Text);
            Until(() => DraftsIn(view).SequenceEqual([$"{Blinds}: of {Claude}, at work"]));
            DeviceOf(its, 0).Name = "Blind drive";
            DeviceOf(its, 1).Name = "Lamp there";
            NewGroup(its, "Blind");
            Arrive(there, () => there.Waiting == 0);
            // It is worked on, and one can look all the same.
            InWindow<MergeWindow>(() => Click(view.LookButton), w =>
            {
                Assert.Contains($"{Claude} has not said yet that it is ready.", Text);
                Assert.Equal(3, w.Merge.Items.Count);
                Click(w.CancelButton);
            });
            Assert.Equal("", DeviceOf(m, 0).Name ?? "");

            there.SetReady(true, "One blind, with up and down.");
            Until(() => NoticesNow.Length > 0);
            Assert.Equal([$"Good: {Claude} proposes: {Blinds}. One blind, with up and down."], NoticesNow);
            Until(() => DraftsIn(view)[0].StartsWith($"{Blinds}: of {Claude}, waits since ", StringComparison.Ordinal));
            InWindows<MergeWindow>(() => Answer("Look at Changes…"), w =>
            {
                Assert.Contains("One blind, with up and down.", Text);
                Assert.Equal(("Accept a Proposal", "_Accept All"), (w.Title, w.Ok.Content));
                w.Merge.Items.Single(i => i.Name.EndsWith("Blind", StringComparison.Ordinal)).Take = MergeTake.Nothing;
                Assert.Equal("_Accept 2 of 3", w.Ok.Content);
                // Meanwhile more is done, there and here.
                DeviceOf(its, 1).Name = "Lamp in the hall";
                Arrive(there, () => there.Waiting == 0);
                DeviceOf(m, 0).Description = "Here";
                Click(w.Ok);
            }, w =>
            {
                Assert.Contains("please look at it once more", Text);
                Assert.Equal(["Device 1.1.1 Blind drive: Theirs", "Device 1.1.2 Lamp in the hall: Theirs", "Group address 0/0/3 Blind: Nothing"], Taking(w));
                // What is the same as before needs no other look.
                GroupOf(m, 0).Name = "Kitchen ceiling";
                Click(w.Ok);
            });
            Settle();
            Assert.Equal(("Blind drive", "Here", "Lamp in the hall", 3), (DeviceOf(m, 0).Name, DeviceOf(m, 0).Description, DeviceOf(m, 1).Name, m.Project.DefaultInstallation.AllGroupAddresses.Count));
            Arrive(there, () => !there.IsOpen);
            Arrive(agent, () => agent.FormerDrafts.Count == 1);
            Assert.Equal((DraftState.Taken, "Anna has accepted it: 2 of 3 changes. Not taken: Group address 0/0/3 Blind (new)."), (agent.FormerDrafts[0].State, agent.FormerDrafts[0].Words));
            Until(() => view.Drafts.Items.Count == 0);
            Assert.Empty(NoticesNow);
        }
    });

    [Fact]
    public void A_draft_that_stays_open_goes_on() => InSession((m, other) =>
    {
        var (agent, there, its) = Drafting();
        using (agent) using (there)
        {
            var view = SessionPanel();
            // Both work in the draft, and see each other there.
            Until(() => view.Drafts.Items.Count == 1);
            Click(view.OpenButton);
            Settle();
            Assert.Contains($"This is the proposal of {Claude} “{Blinds}” in the session sample.", Text);
            Assert.Equal(("Accept…", "Reject…", false), (_window.TakeDraftButton.Content, _window.ThrowDraftButton.Content, _window.ReadyButton.IsVisible));
            Until(() => Text.Contains($"Draft of sample: {Claude}", StringComparison.Ordinal));
            var draft = _window;
            var first = NewGroup(its, "First");
            Until(() => draft.Model!.Project.DefaultInstallation.AllGroupAddresses.Count == 4);
            DeviceOf(new Model(draft.Model!.File), 0).Name = "Of Anna";
            InWindow<MergeWindow>(() => Menu("Session", "_Accept the proposal…"), w =>
            {
                Assert.Equal(2, w.Merge.Items.Count);
                w.Ends.IsChecked = false;
                Click(w.Ok);
            });
            Settle();
            Assert.Equal(("Of Anna", 4), (DeviceOf(m, 0).Name, m.Project.DefaultInstallation.AllGroupAddresses.Count));
            Assert.Equal(2, _frame.Desk.Tabs.Count());
            Until(() => draft.Notices.Any());
            Assert.Equal("Anna has accepted what is wanted until now, and it goes on: all 2 changes.", Assert.Single(draft.Notices).Text);
            Assert.Equal("Anna has accepted what is wanted until now, and it goes on: all 2 changes.", there.Draft!.Words is { Length: > 0 } words ? words : Heard());
            string Heard() { Arrive(there, () => there.Draft!.Words.Length > 0); return there.Draft!.Words; }

            // What was taken is not new when more comes.
            first.Name = "First of all";
            Arrive(there, () => there.Waiting == 0);
            InWindow<MergeWindow>(() => _window.TakeOver(there.Draft!), w =>
            {
                Assert.Equal(["Group address 0/0/3 First of all: Theirs"], Taking(w));
                Click(w.Ok);
            });
            Settle();
            Assert.Equal(4, m.Project.DefaultInstallation.AllGroupAddresses.Count);
            Assert.Equal([_window], _frame.Desk.Tabs);
        }
    });

    /// <summary>Whoever takes a script into the project can read it first.</summary>
    [Fact]
    public void A_script_that_an_agent_proposes_can_be_read() => InSession((m, other) =>
    {
        m.File.History.Do("Script", () => ProjectScripts.Put(m.File, new("Rooms", "let floors = 2;\nlog(floors);\n", DateTime.UtcNow)));
        Arrive(other, () => ProjectScripts.In(other.File).Count == 1);
        var (agent, there, its) = Drafting("Scripts for the rooms");
        using (agent) using (there)
        {
            its.File.History.Do("Scripts", () =>
            {
                ProjectScripts.Put(its.File, new("Rooms", "let floors = 3;\nlog(floors);\n", DateTime.UtcNow));
                ProjectScripts.Put(its.File, new("Halls", "/** @name Halls */\nlog('A long line, so that it can be seen that nothing is broken into two: ' + project.name + ', ' + project.devices.length);\n", DateTime.UtcNow));
            });
            Arrive(there, () => there.Waiting == 0);
            there.SetReady(true, "Both.");
            Until(() => NoticesNow.Length > 0);
            InWindows<MergeWindow>(() => Answer("Look at Changes…"), w =>
            {
                Assert.Equal(["Script Rooms: Theirs", "Script Halls: Theirs"], Taking(w));
                w.List.SelectedIndex = 0;
                Settle();
                Assert.Equal("Script Rooms\n1 line changed\n\n- let floors = 2;\n+ let floors = 3;\n  log(floors);", w.Details.ReplaceLineEndings("\n"));
                CaptureDemo(w, "draft-script");
                w.List.SelectedIndex = 1;
                Settle();
                Assert.Contains("\n\n/** @name Halls */\nlog('A long line, so that", w.Details.ReplaceLineEndings("\n"));
                CaptureDemo(w, "draft-script-new");
                Click(w.Ok);
            });
            Settle();
            Assert.Equal(["Halls", "Rooms"], ProjectScripts.In(m.File).Select(s => s.Name));
            Assert.Contains("floors = 3", ProjectScripts.In(m.File)[1].Code);
            Arrive(other, () => ProjectScripts.In(other.File).Count == 2);
        }
    });

    [Fact]
    public void A_draft_is_thrown_away() => InSession((m, other) =>
    {
        // This one is of a person. What an agent has made is rejected, and it hears why.
        var theirs = other.BeginDraft(Blinds);
        using (var there = SessionClient.Attach(_window.Sessions, theirs.Name, "Boris", "terminal", _ => { }, pass: other.Pass))
        {
            var view = SessionPanel();
            Until(() => view.Drafts.Items.Count == 1);
            var asked = new List<string>();
            Answer(t => { asked.Add(t); return false; }, () => { Click(view.Drafts.ItemContainerGenerator.ContainerFromIndex(0) as UIElement ?? view.Drafts); Press(Delete); });
            Assert.Contains($"Throw away the draft “{Blinds}” of Boris? What was done in it is lost.", asked.Single());
            Assert.Single(_window.Session!.Drafts);
            Answer(true, () => Press(Delete));
            Until(() => view.Drafts.Items.Count == 0);
            Arrive(there, () => !there.IsOpen);
            Arrive(other, () => other.FormerDrafts.Count == 1);
            Assert.Equal("Anna has thrown the draft away.", other.FormerDrafts[0].Words);
            Assert.Contains("is thrown away.", Text);

            // One's own, in its own tab.
            var project = _window;
            var mine = _window.Session.BeginDraft("Try");
            _window.OpenDraft(mine);
            Settle();
            DeviceOf(new Model(_window.Model!.File), 0).Name = "Lost";
            Assert.NotSame(project, _window);
            Answer(true, () => Click(_window.ThrowDraftButton));
            Settle();
            Assert.Equal([project], _frame.Desk.Tabs);
            Until(() => project.Session!.Drafts.Count == 0);
            Assert.Equal("", DeviceOf(m, 0).Name ?? "");
        }
    });

    private void Ready(SessionClient there, string words = "") { there.SetReady(true, words); Until(() => _window.Session!.Drafts.Any(d => d.Number == there.Draft!.Number && d.IsProposal)); }
    /// <summary>What an agent hears of its own proposal in the end.</summary>
    private static string Heard(SessionClient agent)
    {
        Draft? Own() => agent.FormerDrafts.SingleOrDefault(d => d.By == agent.Me!.Name);
        Arrive(agent, () => Own() != null);
        return Own()!.Words;
    }

    [Fact]
    public void A_proposal_is_accepted_with_one_click() => InSession((m, other) =>
    {
        var (agent, there, its) = Drafting();
        using (agent) using (there)
        {
            DeviceOf(its, 0).Name = "Blind drive";
            NewGroup(its, "Blind");
            Ready(there, "One blind, with up and down.");
            Until(() => NoticesNow is [$"Good: {Claude} proposes: {Blinds}. One blind, with up and down."]);
            Assert.Equal(["Look at Changes…", "Accept All", "Reject…"], Actions);
            // The project was changed somewhere else, and that stands in nobody's way.
            DeviceOf(m, 1).Description = "Here";
            var steps = m.File.History.Undoable.Count;
            Answer("Accept All");
            Until(() => NoticesNow.Length == 0);
            Assert.Equal(("Blind drive", "Here", 4), (DeviceOf(m, 0).Name, DeviceOf(m, 1).Description, m.Project.DefaultInstallation.AllGroupAddresses.Count));
            Assert.Equal("Anna has accepted it: all 2 changes.", Heard(agent));
            // All of it is one step.
            Assert.Equal((steps + 1, $"Accept “{Blinds}” of {Claude}"), (m.File.History.Undoable.Count, m.File.History.Undoable[^1].Description));
            Menu("Edit", "_Undo");
            Settle();
            Assert.Equal(("", 3), (DeviceOf(m, 0).Name ?? "", m.Project.DefaultInstallation.AllGroupAddresses.Count));
        }
    });

    [Fact]
    public void A_proposal_is_rejected_and_the_agent_hears_why() => InSession((m, other) =>
    {
        var (agent, there, its) = Drafting();
        using (agent) using (there)
        {
            DeviceOf(its, 0).Name = "Blind drive";
            Ready(there);
            // One can also find that out while one looks at it.
            InWindows<DialogWindow>(() => Answer("Look at Changes…"), w =>
            {
                var merge = Assert.IsType<MergeWindow>(w);
                CaptureDemo(w, "proposal");
                Click(merge.RejectButton);
            }, w =>
            {
                Assert.Equal("Reject the Proposal", w.Title);
                Assert.Contains($"The proposal “{Blinds}” of {Claude} is over then. The project stays as it is.", Text);
                // Nothing is lost by a look at the question.
                Press(27);
            });
            Assert.Single(_window.Session!.Drafts);
            InWindow<FormWindow>(() => Answer("Reject…"), w => { Type("The drives are on the second floor."); w.Accept(); });
            Until(() => NoticesNow.Length == 0);
            Assert.Equal("Anna has rejected it: The drives are on the second floor.", Heard(agent));
            Arrive(there, () => !there.IsOpen);
            Assert.Equal("", DeviceOf(m, 0).Name ?? "");
            Assert.Contains($"The proposal “{Blinds}” is rejected.", Text);
        }
    });

    [Fact]
    public void The_second_of_two_proposals_about_the_same_shows_the_conflict() => InSession((m, other) =>
    {
        var (first, there, its) = Drafting();
        var (second, there2, its2) = Drafting("Other names", "Codex");
        var (third, there3, its3) = Drafting("The same once more", "Gemini");
        using (first) using (there) using (second) using (there2) using (third) using (there3)
        {
            DeviceOf(its, 0).Name = "Hall";
            DeviceOf(its2, 0).Name = "Corridor";
            DeviceOf(its2, 1).Name = "Stairs";
            DeviceOf(its3, 0).Name = "Corridor";
            Ready(there);
            Ready(there2);
            Ready(there3);
            _window.AcceptAll(there.Draft!);
            Settle();
            Assert.Equal("Hall", DeviceOf(m, 0).Name);
            // Nothing is taken over somebody else's work without a look at it.
            InWindow<MergeWindow>(() => _window.AcceptAll(there2.Draft!), w =>
            {
                Assert.Contains(MergeWindow.Crossed, Text);
                var crossed = w.Merge.Items.Single(i => i.IsConflict);
                Assert.Contains("Corridor", crossed.Name);
                Assert.Equal(2, w.Merge.Items.Count);
                CaptureDemo(w, "conflict");
                crossed.Take = MergeTake.Theirs;
                Click(w.Ok);
            });
            Settle();
            Assert.Equal(("Corridor", "Stairs"), (DeviceOf(m, 0).Name, DeviceOf(m, 1).Name));
            Assert.Equal(("Anna has accepted it: its only change.", "Anna has accepted it: all 2 changes."), (Heard(first), Heard(second)));
            // Of the last one nothing is left to do.
            _window.AcceptAll(there3.Draft!);
            Settle();
            Assert.Equal("Anna has accepted it: all of it is in the project already.", Heard(third));
            Until(() => _window.Session!.Drafts.Count == 0 && NoticesNow.Length == 0);
        }
    });

    [Fact]
    public void A_proposal_waits_for_the_owner_of_its_agent() => InSession((m, other) =>
    {
        const string Codex = "Codex (Boris)";
        using var agent = Join("sample", "Codex", "agent", other.Invite(AgentLevel.Minimal));
        using var there = SessionClient.Attach(_window.Sessions, agent.BeginDraft(Blinds).Name, "Codex", "agent", _ => { }, pass: agent.Pass);
        DeviceOf(new Model(there.File), 0).Name = "Blind drive";
        Ready(there);
        _window.Notices.Close($"agent {agent.Number}");
        Until(() => NoticesNow is [$"News: {Codex} proposes: {Blinds}. Boris is here, and decides on what {Codex} proposes."]);
        Assert.Equal(["Look at Changes…"], Actions);
        InWindow<MergeWindow>(() => Answer("Look at Changes…"), w =>
        {
            Assert.Equal((false, false, false), (w.Ok.IsEnabled, w.RejectButton.IsVisible, w.Ends.IsVisible));
            Assert.Contains($"Boris is here, and decides on what {Codex} proposes.", Text);
            Press(27);
        });
        var view = SessionPanel();
        Until(() => view.Drafts.Items.Count == 1);
        Click(view.Drafts.ItemContainerGenerator.ContainerFromIndex(0) as UIElement ?? view.Drafts, 1, 1);
        Settle();
        Assert.Equal(["Look at changes…", "(Accept all)", "Open", "(Reject…)"], view.Drafts.ContextMenu.Items.OfType<MenuItem>().Select(i => i.IsEnabled ? $"{i.Header}"[1..] : $"({$"{i.Header}"[1..]})"));
        view.Drafts.ContextMenu.IsOpen = false;
        // The session says the same to whoever goes around the window.
        Assert.Equal($"Boris is here, and decides on what {Codex} proposes.", Assert.Throws<NotAllowedException>(() => _window.Session!.HasTaken(there.Draft!, "all of it")).Message);

        // It is never accepted by itself. When Boris has left, others who may change the project can decide.
        other.Dispose();
        Until(() => NoticesNow is [$"Good: {Codex} proposes: {Blinds}."]);
        Assert.Equal(["Look at Changes…", "Accept All", "Reject…"], Actions);
        Assert.Equal("", DeviceOf(m, 0).Name ?? "");
        Answer("Accept All");
        Until(() => DeviceOf(m, 0).Name == "Blind drive");
        Assert.Equal("Anna has accepted it: its only change.", Heard(agent));
    });

    [Fact]
    public void Who_only_looks_can_look_at_drafts_too() => InSession((m, other) =>
    {
        var (agent, there, its) = Drafting();
        using (agent) using (there)
        {
            var view = SessionPanel();
            DeviceOf(its, 0).Name = "Blind drive";
            Arrive(there, () => there.Waiting == 0);
            other.Allow(_window.Session!.Me!, Right.Look);
            Until(() => _window.Session!.Right == Right.Look);
            Assert.False(view.NewDraft.IsEnabled);
            InWindow<MergeWindow>(() => Click(view.LookButton), w =>
            {
                Assert.Single(w.Merge.Items);
                Assert.Equal((false, false), (w.Ok.IsEnabled, w.Ends.IsVisible));
                Assert.Contains("You can only look in this session", Text);
                Click(w.CancelButton);
            });
            // Who works in drafts is offered one.
            other.Allow(_window.Session!.Me!, Right.Draft);
            Until(() => _window.Session!.Right == Right.Draft);
            InWindow<FormWindow>(() => Answer("Begin a Draft…"), w => { Type("Lamps"); Press(Enter); });
            Settle();
            Assert.Equal("Lamps", _window.OwnDraft?.About);
            DeviceOf(new Model(_window.Model!.File), 0).Name = "Lamp";
            // They say when it is ready, and the others hear it.
            InWindow<FormWindow>(() => Click(_window.ReadyButton), w => { Type("One lamp."); w.Accept(); });
            Arrive(other, () => other.Drafts.Any(d => d is { State: DraftState.Ready, Words: "One lamp." }));
            Until(() => $"{_window.ReadyButton.Content}" == "Go On with It");
            Assert.Contains("ready since", Text);
            Click(_window.ReadyButton);
            Arrive(other, () => other.Drafts.All(d => d.State == DraftState.Open));
        }
    });

    [Fact]
    public void Ending_a_session_tells_of_its_drafts() => InSession((m, other) =>
    {
        var (agent, there, its) = Drafting();
        using (agent) using (there)
        {
            string? asked = null;
            Answer(t => { asked = t; return true; }, () => Menu("Session", "_End the session…"));
            Assert.Contains($"A draft goes with it, with all that was done there: “{Blinds}” of {Claude}.", asked);
            Arrive(there, () => !there.IsOpen);
            Assert.Null(_window.Session);
        }
    });

    /// <summary>Whoever has the project open knows its password, and is not asked for it again.</summary>
    [Fact]
    public void A_draft_of_a_protected_project_opens_without_a_question() => InSession((m, other) =>
    {
        m.File.Password = "secret";
        var draft = _window.Session!.BeginDraft(Blinds);
        _window.OpenDraft(draft);
        Settle();
        Assert.Equal(Blinds, _window.OwnDraft?.About);
        DeviceOf(new Model(_window.Model!.File), 0).Name = "In the draft";
        InWindow<MergeWindow>(() => Click(_window.TakeDraftButton), w => Click(w.Ok));
        Settle();
        Assert.Equal("In the draft", DeviceOf(m, 0).Name);
        Assert.Equal("secret", m.File.Password);
    });

    /// <summary>Nobody is in the draft, and its process has ended. One window says that it takes a while, and then the other one comes.</summary>
    [Fact]
    public void A_draft_is_looked_at_after_a_wait() => InSession((m, other) =>
    {
        var (agent, there, its) = Drafting();
        using (agent)
        {
            using (there)
            {
                DeviceOf(its, 0).Name = "In the draft";
                Arrive(there, () => there.Waiting == 0);
            }
            foreach (var s in _draftServers) s.Dispose();
            _draftServers.Clear();
            var said = "";
            using var mayStart = new ManualResetEventSlim();
            _window.StartSession = (store, name) => { mayStart.Wait(TimeSpan.FromSeconds(20)); Serve(store, name); };
            InWindow<MergeWindow>(() =>
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.SystemIdle, () => { said = Text; mayStart.Set(); });
                _window.TakeOver(_window.Session!.Drafts.Single());
            }, w => Click(w.Ok));
            Assert.Contains($"Looking at the draft “{Blinds}”…", said);
        }
        Settle();
        Assert.Equal("In the draft", DeviceOf(m, 0).Name);
    });
}
