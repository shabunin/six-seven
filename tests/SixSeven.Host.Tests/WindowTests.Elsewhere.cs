using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Sdk.Tests;
using HiddenHost = Portable.Windows.HiddenHost;
using WorkBench.Extended;
using Line = SixSeven.Core.Sessions.Line;

namespace SixSeven.Host.Tests;

// Sessions on another computer. Here that is another folder.
public sealed partial class WindowTests
{
    private const string There = PipeRoad.There;

    /// <summary>What is on the other computer, and how it can be reached.</summary>
    private sealed class OtherPlace : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("six-there-").FullName;
        private readonly List<SessionServer> _servers = [];
        private readonly Func<string, CancellationToken, Line> _before = SessionStore.UsualRoad;
        private readonly string _ssh = SessionStore.SshSettings;

        public OtherPlace()
        {
            Store = new(At("sessions"));
            Store.Starter = name => { lock (_servers) if (!Store.IsRunning(name)) _servers.Add(new(Store, name) { Search = () => Task.FromResult(Interfaces) }); };
            Road = new(Store);
            SessionStore.UsualRoad = Road.Call;
            SessionStore.SshSettings = At("ssh");
            Preferences.Current.Computers.Clear();
        }

        public SessionStore Store { get; }
        public IReadOnlyList<BusChoice> Interfaces { get; set; } = [];
        private PipeRoad Road { get; }
        public string? Trouble { get => Road.Trouble; set => Road.Trouble = value; }
        public ManualResetEventSlim IsNear => Road.IsNear;
        public string At(string name) => Path.Combine(_folder, name);

        /// <summary>Somebody begins a session there, with the sample or with a file.</summary>
        public SessionClient Begin(string? file = null, string? password = null)
        {
            var project = Sample.Open().File;
            if (file != null) { project.Password = password; project.Save(At(file)); }
            return SessionClient.Begin(Store, "house", project, "Boris", "window", _ => { });
        }

        /// <summary>The process there has gone.</summary>
        public void Lose() { foreach (var s in _servers) s.Dispose(); _servers.Clear(); }

        public void Dispose()
        {
            (SessionStore.UsualRoad, SessionStore.SshSettings) = (_before, _ssh);
            IsNear.Set();
            Lose();
            Directory.Delete(_folder, true);
        }
    }

    private void Elsewhere(Action<OtherPlace> test) => With(() =>
    {
        using var there = new OtherPlace();
        // A test waits until the window that says so has come.
        var before = ProjectView.SilentWait;
        _window.Sessions.Road = SessionStore.UsualRoad;
        _window.Person = "Anna";
        _window.StartSession = Serve;
        try { test(there); }
        finally
        {
            ProjectView.SilentWait = before;
            _window.Session?.Dispose();
            foreach (var s in _draftServers) s.Dispose();
            _server?.Dispose();
        }
    });

    private string[] AttachLines()
    {
        Menu("Session", "_Attach to a session…");
        Settle();
        return LinesOf(QuickNow);
    }

    private static void WaitsFor(string name, SessionClient other) => Until(() => { other.Pump(); return other.Others.Any(p => p.Name == name); });

    /// <summary>At the next start nobody has to wait for the other computer, and one can go back there with one click.</summary>
    [Fact]
    public void One_can_go_back_to_another_computer() => Elsewhere(there =>
    {
        using var other = there.Begin("house.knxproj");
        Leave(_frame);
        StartAgain();
        Assert.True(_window.Attach("house@there"));
        Settle();
        _frame.CloseAll();
        Settle();
        there.Trouble = "It is off.";
        StartAgain();
        Assert.Null(_window.Model);
        Assert.Equal("News: The session house@there was open last.", Assert.Single(NoticesNow));
        there.Trouble = null;
        Answer("Attach");
        Until(() => _window.Session != null);
        Assert.Equal("house@there", _window.Session?.Name);
        Assert.Empty(NoticesNow);
    });

    [Fact]
    public void One_goes_to_a_session_on_another_computer() => Elsewhere(there =>
    {
        File.WriteAllText(there.At("ssh"), "# mine\nHost there building\n  HostName 192.168.7.2\nHost *\n  User anna\nhost=garage.local\n");
        using var other = there.Begin("house.knxproj");
        Assert.Equal(["There are no sessions here. Open a project to begin one.", "*On another computer…"], AttachLines());
        Press(Enter);
        // Those that the user has told ssh about are there to choose.
        Assert.Equal(["Computers:", "*there", "building", "garage.local"], LinesOf(QuickNow));
        Type("cellar");
        Assert.Equal(["*The sessions on cellar"], LinesOf(QuickNow));
        QuickNow.Field.Text = "two words";
        Assert.Equal("This cannot be the name of a computer", Told("two words").Off);
        QuickNow.Field.Text = "ther";
        Assert.Contains("*there", LinesOf(QuickNow));
        there.IsNear.Reset();
        Press(Enter);
        Assert.Equal(["Connecting to there…"], LinesOf(QuickNow));
        there.IsNear.Set();
        Until(() => LinesOf(QuickNow).Contains("*house"));
        Assert.Contains("Sample · Boris · running", DetailsNow(QuickNow));
        Press(Enter);
        Settle();

        Assert.Equal(("house@there", There), (_window.Session?.Name, _window.Session?.Computer));
        Assert.Contains("[house@there]", _frame.Title);
        Assert.Contains("Session house@there: Boris", Text);
        Assert.Contains("Shared session   /   Saved", Text);
        Assert.Null(_window.Model!.File.Path);
        Assert.Contains($"{there.At("house.knxproj")} on there", _window.OpenCards().Single().Place);
        // Both work in it.
        var m = _window.Model;
        DeviceOf(new Model(other.File), 1).Name = "From Boris";
        Arrive(other, () => ((Device)m.Find("P-0001-0_DI-2")!).Name == "From Boris");
        ((Device)m.Find("P-0001-0_DI-1")!).Name = "From Anna";
        Arrive(other, () => DeviceOf(new Model(other.File), 0).Name == "From Anna");
        Assert.Contains("Shared session   /   Unsaved changes", Text);

        // The next time it is the first of them, and who knows the name types it at once.
        Assert.True(_window.CloseProject());
        Assert.Contains("The session house@there goes on", Text);
        Arrive(other, () => !other.Others.Any());
        AttachLines();
        Type("house@there");
        Assert.Equal(["*The session house@there"], LinesOf(QuickNow));
        QuickNow.Field.Text = "";
        Take("On another", "On another computer…");
        Assert.Equal(["Computers:", "*there", "building", "garage.local"], LinesOf(QuickNow));
        QuickNow.Close();
        Preferences.Current.Computers.Insert(0, "garage.local");
        AttachLines();
        Type("house@there");
        Press(Enter);
        Settle();
        Assert.Equal("house@there", _window.Session?.Name);
        Assert.Equal(["there", "garage.local"], Preferences.Current.Computers);
        // It is open already, and comes to the front.
        Assert.True(_window.Attach("house@there"));
        Assert.Single(_frame.Desk.Tabs);

        void Take(string text, string name) { Type(text); Assert.Equal(name, ChosenOf(QuickNow)); Press(Enter); Settle(); }
    });

    [Fact]
    public void It_says_why_another_computer_cannot_be_reached() => Elsewhere(there =>
    {
        there.Trouble = "there does not let you in without a password, and ssh cannot ask for one here. It needs a key: ssh-keygen makes one, and “ssh-copy-id there” takes it there.";
        AttachLines();
        Press(Enter);
        Assert.Equal(["Type the name of the computer. ssh has to be able to sign in there with a key."], LinesOf(QuickNow));
        Type(There);
        Press(Enter);
        Until(() => LinesOf(QuickNow).Contains("*Try again"));
        Assert.Equal([there.Trouble, "*Try again"], LinesOf(QuickNow));
        Assert.Empty(Preferences.Current.Computers);
        there.Trouble = null;
        Press(Enter);
        Until(() => LinesOf(QuickNow) is ["There are no sessions on there. Begin one there, or from here as house@there."]);
        Assert.Equal([There], Preferences.Current.Computers);
        CloseQuick();
        // Who types the name of a session gets a message.
        AttachLines();
        Type("house@there");
        Assert.Equal(["There is no session house@there."], Answer(_ => true, () => { Press(Enter); Settle(); }));
        Assert.Equal((null, null), (_window.Session, _window.Model));
        Assert.Single(_frame.Desk.Tabs);
    });

    [Fact]
    public void An_agent_is_invited_into_a_session_on_another_computer() => Elsewhere(there =>
    {
        using var other = there.Begin("house.knxproj");
        Assert.True(_window.Attach("house@there"));
        Settle();
        InWindow<InviteWindow>(() => Menu("Session", InviteItem), w => Click(w.CopySettings));
        // Its program is on this computer, and goes there by itself.
        var file = Directory.GetFiles(Path.Combine(_window.Sessions.Folder, "agents"), "*.json", SearchOption.AllDirectories).Single();
        Assert.Equal(["mcp", "--session", "house@there"], Arguments(File.ReadAllText(file))[..3]);
        Assert.Equal(Arguments(File.ReadAllText(file)), Arguments(Clipboard.GetText()));
        using (var agent = Come(_window.Sessions, "house@there", "Claude", Arguments(File.ReadAllText(file))[4]))
        {
            Until(() => { other.Pump(); return NoticesNow.Any(n => n.StartsWith("Good: Claude (Anna) is in the session now.", StringComparison.Ordinal)); });
            Assert.Equal((AgentLevel.Minimal, There), (agent.May, agent.Computer));
        }
        Assert.True(File.Exists(file));
        other.End();
        Until(() => _window.Session == null);
        Assert.False(File.Exists(file));

        static SessionClient Come(SessionStore store, string session, string name, string code) => SessionClient.Attach(store, session, name, "agent", _ => { }, pass: code);
    });

    [Fact]
    public void One_can_give_up_waiting() => Elsewhere(there =>
    {
        using var other = there.Begin("house.knxproj", "secret");
        ProjectView.SilentWait = TimeSpan.Zero;
        there.IsNear.Reset();
        InWindow<WaitWindow>(() => Assert.False(_window.Attach("house@there")), w =>
        {
            Assert.Contains("Connecting to there…", Text);
            Keep(w, "wait");
            Press(Escape);
        });
        Settle();
        Assert.Null(_window.Model);
        Assert.Single(_frame.Desk.Tabs);
        there.IsNear.Set();

        // Here it comes while the window is there, and then asks for the password.
        there.IsNear.Reset();
        InWindows<DialogWindow>(() => Assert.True(_window.Attach("house@there")), w =>
        {
            Assert.IsType<WaitWindow>(w);
            ProjectView.SilentWait = TimeSpan.FromSeconds(20);
            there.IsNear.Set();
            Until(() => !w.IsVisible);
        }, w =>
        {
            Assert.IsType<FormWindow>(w);
            Assert.Contains("The project of the session house@there is protected by a password.", Text);
            Type("wrong");
            Press(Enter);
            Until(() => Text.Contains("password", StringComparison.Ordinal));
            Press(A, true);
            Type("secret");
            Press(Enter);
        });
        Settle();
        Assert.Equal("house@there", _window.Session?.Name);
        WaitsFor("Anna", other);
        // Nobody is left there from the times before.
        Assert.Equal(["Anna", "Boris"], other.People.Select(p => p.Name).Order());
    });

    [Fact]
    public void It_is_saved_on_the_other_computer() => Elsewhere(there =>
    {
        using var other = there.Begin();
        Assert.True(_window.Attach("house@there"));
        Settle();
        Assert.Contains("Shared session   /   In memory", Text);
        var m = _window.Model!;
        ((Device)m.Find("P-0001-0_DI-1")!).Name = "First";
        Settle();
        Assert.True(_window.SaveItem.IsEnabled);
        // It has no file yet.
        InWindow<FormWindow>(() => Chord(SKey, ControlKey), w =>
        {
            Assert.Equal("Save on there", w.Title);
            Assert.Contains("Without a folder it goes into your home folder there", Text);
            CaptureDemo(w, "save-there");
            Press(A, true);
            Type(there.At("house"));
            Press(Enter);
        });
        Until(() => { other.Pump(); return Text.Contains($"Saved on there: {there.At("house.knxproj")}", StringComparison.Ordinal); });
        Assert.Contains("Shared session   /   Saved", Text);
        Assert.False(_window.SaveItem.IsEnabled);
        Assert.Equal("First", NameIn(there.At("house.knxproj")));
        // From now on nobody is asked.
        ((Device)m.Find("P-0001-0_DI-1")!).Name = "Second";
        Settle();
        Click(_window.SaveQuick);
        Until(() => !m.File.IsChanged);
        Assert.Equal("Second", NameIn(there.At("house.knxproj")));
        Assert.Empty(_window.Notices);

        // Save As makes a copy here, and what is there stays as it is.
        ((Device)m.Find("P-0001-0_DI-1")!).Name = "Third";
        Settle();
        var copy = Path.Combine(_folder, "copy.knxproj");
        HiddenHost.Picker = _ => [copy];
        try { Chord(SKey, ControlKey, ShiftKey); }
        finally { HiddenHost.Picker = null; }
        Settle();
        Assert.Equal(("Third", "Second", true), (NameIn(copy), NameIn(there.At("house.knxproj")), m.File.IsChanged));

        // The line is broken.
        there.Trouble = "there cannot be reached.";
        there.Lose();
        Until(() => !_window.Session!.IsConnected);
        Chord(SKey, ControlKey);
        Settle();
        Assert.StartsWith("Error: The project was not saved on there. ", Assert.Single(NoticesNow, n => n.StartsWith("Error", StringComparison.Ordinal)), StringComparison.Ordinal);
        there.Trouble = null;
        Until(() => _window.Session!.IsConnected, 1000);
        Answer("Save Again");
        Until(() => !m.File.IsChanged);
        Assert.Equal("Third", NameIn(there.At("house.knxproj")));
        Assert.DoesNotContain(NoticesNow, n => n.StartsWith("Error", StringComparison.Ordinal));

        static string? NameIn(string path) { using var file = KnxProject.Open(path, null); return DeviceOf(new Model(file), 0).Name; }
    });

    [Fact]
    public void Another_file_there_is_not_written_over_by_mistake() => Elsewhere(there =>
    {
        using var other = there.Begin();
        File.WriteAllText(there.At("house.knxproj"), "somebody's");
        Assert.True(_window.Attach("house@there"));
        ((Device)_window.Model!.Find("P-0001-0_DI-1")!).Name = "New";
        Settle();
        void Save() => InWindow<FormWindow>(() => Chord(SKey, ControlKey), _ => { Press(A, true); Type(there.At("house.knxproj")); Press(Enter); });
        Save();
        Until(() => _window.Notices.Count > 0);
        Assert.Contains("There is a file", Assert.Single(NoticesNow));
        Assert.EndsWith("The project is not saved yet.", NoticesNow[0], StringComparison.Ordinal);
        Assert.Equal("somebody's", File.ReadAllText(there.At("house.knxproj")));
        InWindow<FormWindow>(() => Answer("Another Name…"), _ => Press(Escape));
        Save();
        Until(() => _window.Notices.Count > 0);
        Answer("Replace It");
        Until(() => !_window.Model.File.IsChanged);
        Assert.Empty(_window.Notices);
        using var file = KnxProject.Open(there.At("house.knxproj"), null);
        Assert.Equal("New", DeviceOf(new Model(file), 0).Name);
    });

    [Fact]
    public void A_session_begins_on_another_computer() => Elsewhere(there =>
    {
        Open();
        var m = _window.Model!;
        InWindow<FormWindow>(() => Menu("Session", "_Begin a session with this project…"), w =>
        {
            Assert.Contains("Its name is house@computer then.", Text);
            foreach (var (name, why) in new[] { ("two words@there", "The name of a session has letters"), ("house@-x", "cannot be the name of a computer"), ("house@cellar", "cellar cannot be reached.") })
            {
                w.Lines.Items.OfType<TextLine>().First().Value = name;
                w.Accept();
                Assert.Contains(why, Text);
            }
            w.Lines.Items.OfType<TextLine>().First().Value = "house@there";
            w.Accept();
        });
        Settle();
        Assert.Equal("house@there", _window.Session?.Name);
        Assert.Same(m, _window.Model);
        Assert.Contains("Session house@there: only you", Text);
        // The file that it came from is here, and that of the session is not made yet.
        Assert.Contains("Shared session   /   Unsaved changes", Text);
        Assert.Equal(["house"], there.Store.All().Select(s => s.Name));
        Assert.Equal([There], Preferences.Current.Computers);
    });

    [Fact]
    public void Drafts_there_are_worked_in_and_taken_over() => Elsewhere(there =>
    {
        using var other = there.Begin();
        Assert.True(_window.Attach("house@there"));
        Settle();
        var (project, m) = (_window, _window.Model!);
        InWindow<FormWindow>(() => Menu("Session", "Begin a d_raft…"), _ => { Type(Blinds); Press(Enter); });
        Settle();
        Assert.Equal(("house+1@there", There), (_window.Session?.Name, _window.Session?.Computer));
        Assert.Contains("in the session house@there. The project itself stays as it is", Text);
        ((Device)_window.Model!.Find("P-0001-0_DI-1")!).Name = "In the draft";
        Settle();
        Assert.False(_window.SaveItem.IsEnabled);
        InWindow<MergeWindow>(() => Click(_window.TakeDraftButton), w => { Assert.Equal(["Device 1.1.1 In the draft: Theirs"], Taking(w)); Click(w.Ok); });
        Settle();
        Assert.Same(project, _window);
        Assert.Equal("In the draft", ((Device)m.Find("P-0001-0_DI-1")!).Name);
        Until(() => _window.Session!.FormerDrafts is [{ State: DraftState.Taken }]);
        Assert.Single(_frame.Desk.Tabs);
        Assert.Empty(there.Store.Drafts());
        // One of somebody else is thrown away.
        other.BeginDraft("Lights");
        Until(() => _window.Session!.Drafts.Count == 1);
        Assert.StartsWith("Throw away the draft “Lights” of Boris?", Assert.Single(Answer(_ => true, () => _window.ThrowAway(_window.Session!.Drafts[0]))), StringComparison.Ordinal);
        Until(() => _window.Session!.Drafts.Count == 0);
        Assert.Empty(there.Store.Drafts());
    });

    [Fact]
    public void Interfaces_are_looked_for_on_the_other_computer() => Elsewhere(there =>
    {
        there.Interfaces = [BusChoice.Before(new BusWay(BusKind.Tunnel, "Interface in the house") { Host = "192.168.7.10", Port = 3671 }) with { Tunnels = 4, FreeTunnels = 3 }];
        _window.SearchInterfaces = (_, _) => throw new InvalidOperationException("Not from here.");
        using var other = there.Begin();
        Assert.True(_window.Attach("house@there"));
        Settle();
        InWindow<ConnectWindow>(() => Menu("Bus", "_Connect…"), w =>
        {
            Until(() => w.Found.Items.Count == 1);
            Assert.Equal("Interface in the house", ((BusChoice)w.Found.Items[0]!).Name);
            Press(Escape);
        });
        StepTo("Connect…");
        Until(() => LinesOf(QuickNow).Contains("*Interface in the house"));
        CloseQuick();
        // What was used here before is of no use there.
        Assert.EndsWith("bus of there.json", _window.WaysFile, StringComparison.Ordinal);
    });

    [Fact]
    public void It_tells_why_the_other_computer_is_away() => Elsewhere(there =>
    {
        Soon(() =>
        {
            using var other = there.Begin();
            Assert.True(_window.Attach("house@there"));
            Settle();
            there.Trouble = "there cannot be reached: ssh: connect to host there port 22: No route to host.";
            there.Lose();
            Until(() => NoticesNow.Any(n => n.Contains("No route to host", StringComparison.Ordinal)), 1000);
            Assert.StartsWith("Warning: The session house@there cannot be reached since ", Assert.Single(NoticesNow), StringComparison.Ordinal);
            Assert.Contains("No route to host. You can go on working.", NoticesNow[0]);
            there.Trouble = null;
            Until(() => _window.Session!.IsConnected, 1000);
            Until(() => NoticesNow is [var n] && n.StartsWith("Good: The session house@there is back", StringComparison.Ordinal));
        });
    });
}
