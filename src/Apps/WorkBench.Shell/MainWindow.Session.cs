using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Knx.Ets.Sdk;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

// Sessions: a project that goes on without a window, and that several people can work in at once.
public sealed partial class ProjectView
{
    internal SessionClient? Session => _session;
    /// <summary>The sessions of this user.</summary>
    internal SessionStore Sessions => _runtime.Sessions;
    /// <summary>The name that the others see.</summary>
    internal string Person { get; set; } = Environment.UserName;
    /// <summary>What this is, for the others: a window or a terminal.</summary>
    internal string Ui
    {
        get;
        set
        {
            field = value;
            bool terminal = value == "terminal";
            BrandTitle.Width = terminal ? 184 : double.NaN;
            ProjectState.MaxWidth = terminal ? 360 : 280;
        }
    } = "window";
    /// <summary>Starts the process of a session. Tests have it here instead.</summary>
    internal Action<SessionStore, string> StartSession
    {
        get;
        set
        {
            field = value;
            Sessions.Starter = name => value(Sessions, name);
        }
    } = SessionStarter.Start;

    private void BeginSessions()
    {
        SessionMenu.SubmenuOpened += (_, e) => { if (e.OriginalSource == SessionMenu) FillSessionMenu(); };
        FillSessionMenu();
        foreach (var e in new[] { TreeViewItem.ExpandedEvent, TreeViewItem.CollapsedEvent }) Tree.AddHandler(e, new RoutedEventHandler((_, _) => { if (_session != null) ShowPeople(); }));
        if (Read() is { Length: > 0 } name) Person = name;
        Loaded += (_, _) => Task.Run(() => (All: Sessions.All(), Left: Frame.Desk.HasOffered ? [] : Sessions.Left())).ContinueWith(all => Dispatcher.BeginInvoke(() =>
        {
            if (!all.IsCompletedSuccessfully) return;
            if (!Frame.Desk.HasOffered) { Frame.Desk.HasOffered = true; Frame.Current.OfferLeft(all.Result.Left); }
            if (_model == null && _session == null && all.Result.All is { Count: > 0 } those) Word.Text = $"Available sessions: {string.Join(", ", those.Select(s => s.Name))}";
        }), TaskScheduler.Default);
    }

    private string PersonFile => Path.Combine(_settings.Folder, "person.txt");
    private string? Read() { try { return File.Exists(PersonFile) ? File.ReadAllText(PersonFile).Trim() : null; } catch (IOException) { return null; } }

    private void Remember(string person)
    {
        if (person.Trim().Length == 0) throw new Core.ValueException("Your name is required.");
        if (Person == person.Trim()) return;
        Person = person.Trim();
        Directory.CreateDirectory(_settings.Folder);
        File.WriteAllText(PersonFile, Person);
    }

    // ------------------------------------------------------------ the menu

    private void FillSessionMenu() => Refill(SessionMenu, PutSessionMenu);

    private void PutSessionMenu()
    {
        var items = SessionMenu.Items;
        void Put(string header, bool can, Action work, Func<QuickStep>? asks = null)
        {
            var i = new MenuItem { Header = header, IsEnabled = can, Tag = asks };
            i.Click += (_, _) => Try(work);
            items.Add(i);
        }
        Put("_Start a session…", _model != null && _session == null, AskToBegin);
        Put("_Attach to a session…", true, () => ShowStep(AttachStep), AttachStep);
        if (OwnDraft is { } own)
        {
            Put(own.IsOfAgent ? "_Accept the proposal…" : "_Merge the draft…", true, () => TakeOver(own));
            if (!own.IsOfAgent) Put(own.State == DraftState.Ready ? "_Resume the draft" : "Mark the draft as _ready…", true, SayReady);
            Put("_Detach", true, LeaveSession);
            Put(own.IsOfAgent ? "_Reject the proposal…" : "D_iscard the draft…", true, () => ThrowAway(own));
        }
        else
        {
            Put("_Detach", _session != null, LeaveSession);
            Put("_End the session…", _session is { Forbidden: null }, AskToEnd);
            Put("New d_raft…", NoDraft == null, AskForDraft);
            Put("_Invite an AI agent…", NoInvitation == null, InviteAgent);
        }
        // The quick menu has a line for the panel itself.
        items.Add(new Separator());
        Put("Members and _history", _model != null, () => ShowTool(SessionKind));
        ((MenuItem)items[^1]!).Tag = SessionKind;
        if (_session is not { } s) return;
        if (OwnDraft is { } of)
        {
            items.Add(new Separator());
            Put($"Go to the _project of session {of.Session.Replace("_", "__", StringComparison.Ordinal)}", true, () => OpenProjectOf(of));
        }
        else if (s.Drafts.Count > 0)
        {
            items.Add(new Separator());
            foreach (var d in s.Drafts) Put($"Review “{d.About}” of {d.By}{(d.State != DraftState.Ready ? "" : d.IsOfAgent ? " (pending)" : " (ready)")}…".Replace("_", "__", StringComparison.Ordinal), true, () => TakeOver(d));
        }
        items.Add(new Separator());
        foreach (var p in s.People)
        {
            var isMe = p == s.Me;
            Put($"{p.Name} ({(isMe ? "you, " : "")}{p.Ui}){(p.Where.Length > 0 && !isMe ? $": {p.Where}" : "")}".Replace("_", "__", StringComparison.Ordinal), !isMe && p.At.Length > 0, () => GoToPerson(p));
        }
    }

    private void LeaveSession()
    {
        foreach (var other in Beside.ToList()) if (!other.CloseProject()) return;
        CloseProject();
    }

    private void AskToBegin() => new FormWindow(Frame, BeginForm()).ShowDialog();

    internal Form BeginForm()
    {
        var name = Form.Text("Session name", Sessions.NameFor(_model!.File.Name));
        var person = Form.Text("Your name", Person, "Shown to the other members");
        return new("Start Session", "Start",
        [
            Form.Note("A session continues when this window is closed. Several users can attach to it at the same time, from a window or from a terminal over ssh."),
            Form.Note("For a session on another computer (ssh), enter name@computer."),
            name, person,
        ], () => { Remember(person.Value); BeginSession(name.Value.Trim()); return []; });
    }

    /// <summary>What state a session is in, in words.</summary>
    public static string StateOf(SessionInfo s) => SessionProcess.StateOf(s);

    private void AskToEnd()
    {
        var others = _session!.Others.Select(p => p.Name).ToList();
        var drafts = _session.Drafts;
        var text = $"End the session {_session.Name}? The project stays open here{(others.Count == 0 ? "" : $" and, as separate copies, for {string.Join(" and ", others)}")}.";
        if (drafts.Count > 0) text += $"\n\n{(drafts.Count == 1 ? "1 draft" : $"{drafts.Count} drafts")} will be deleted: {string.Join(", ", drafts.Take(5).Select(d => $"“{d.About}” of {d.By}"))}{(drafts.Count > 5 ? $" and {drafts.Count - 5} more" : "")}.";
        if (MessageBox.Show(Frame, text, "End Session", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK) EndSession();
    }

    // ------------------------------------------------------------ what can be done

    /// <summary>Gives the open project to a new session, and stays in it.</summary>
    internal void BeginSession(string name)
    {
        if (_model is not { } model) throw new Core.ValueException("No project is open.");
        if (_session != null) throw new Core.ValueException("The project is already in a session.");
        var computer = SessionStore.ComputerOf(name);
        if (!SessionStore.IsName(computer == null ? name : name[..^(computer.Length + 1)])) throw new Core.ValueException("A session name may contain letters, digits and - _ . (up to 40 characters).");
        if (computer != null && !SessionStore.IsComputer(computer)) throw new Core.ValueException($"“{computer}” is not a valid computer name.");
        if (computer == null && Sessions.Find(name) != null) throw new Core.ValueException($"Session {name} already exists.");
        using (var arrival = Patiently(ComingTo(name), SessionClient.Bring(Sessions, name, model.File, Person, Ui))) Enter(arrival.Enter(Post));
        RememberComputer(computer);
        // It has to hold there before there is a connection.
        if (_ownBus.Info.ListensOnly) Bus.ListenOnly(true);
        // The keys of a keyring that the user has loaded are not in the project.
        Bus.Security.Add(_ownBus.Security.ToKeyring());
        HandBusOver();
        Log.Write("Session", "INFO", $"Session {name} started.");
    }

    /// <summary>Opens the project of a session, or a draft of it.</summary>
    /// <param name="password">What it is likely to be protected by, so that nobody has to be asked.</param>
    /// <returns>False when the project that is open has to stay.</returns>
    internal bool Attach(string name, string? password = null)
    {
        if (Frame.Desk.Tabs.FirstOrDefault(t => t.Session?.Name == name) is { } existing) { existing.Come(); return true; }
        if (_model != null) return Frame.OpenSessionTab(name, password);
        var computer = SessionStore.ComputerOf(name);
        // Another computer is not asked twice.
        if (computer == null && Sessions.Find(name) == null) throw new Core.ValueException(SessionStore.SessionOf(name) != null ? "The draft no longer exists." : $"Session {name} does not exist.");
        // A draft asks its session who somebody is.
        var pass = SessionStore.SessionOf(name) is { } of ? TabOf(of)?.Session?.Pass : null;
        SessionClient? session;
        try
        {
            // It may have been interrupted, and goes on then.
            session = Unlock($"The project of session {SessionStore.SessionOf(name) ?? name}", typed =>
            {
                using var arrival = Patiently(ComingTo(name), stop => SessionClient.Come(Sessions, name, Person, Ui, typed ?? password, pass, stop));
                return arrival.Enter(Post);
            });
        }
        catch (OperationCanceledException) { return false; }
        if (session == null) return false;
        RememberComputer(computer);
        Enter(session);
        Show(new ProjectWorkspace(session.File));
        Log.Write("Session", "INFO", session.Draft is { } d ? $"Draft “{d.About}” of session {d.Session} opened." : $"Attached to session {name}.");
        return true;
    }

    internal void EndSession()
    {
        if (_session is not { } s) return;
        EndAgentApps();
        s.End();
        Forget(s);
        Refresh();
    }

    private void Post(Action work) => Dispatcher.BeginInvoke(DispatcherPriority.Normal, work);

    private void Enter(SessionClient s)
    {
        _session = s;
        // The session has all changes on the disk.
        DropKept();
        Notices.Close(AlsoThere);
        // The view that is there now may be closed by then, and another one shows the project.
        var all = _together;
        s.AppHost = order => all.Views[0].DoForAgent(order);
        foreach (var v in _together.Views) v.Listen(s);
        Log.Write("Session", "INFO", $"{Person} joined session {s.Name}.");
    }

    private void Listen(SessionClient s)
    {
        UseBus();
        s.Changed += SomeoneChanged;
        s.Saved += SomeoneSaved;
        s.PeopleChanged += ShowPeople;
        s.PeopleChanged += AskAgain;
        s.Refused += HasRefused;
        s.StateChanged += ShowState;
        s.Met += HasMet;
        s.Crossed += HaveCrossed;
        s.RightChanged += HasRight;
        s.QuestionsChanged += ShowQuestions;
        s.DraftsChanged += HaveDrafts;
        s.AppsChanged += ShowAgentApps;
        s.Ended += Ended;
        ShowState();
        ShowQuestions();
        HaveDrafts([.. s.Drafts.Where(d => d.State == DraftState.Ready)]);
        Refresh();
    }

    private void Unlisten(SessionClient s)
    {
        s.Changed -= SomeoneChanged;
        s.Saved -= SomeoneSaved;
        s.PeopleChanged -= ShowPeople;
        s.PeopleChanged -= AskAgain;
        s.Refused -= HasRefused;
        s.StateChanged -= ShowState;
        s.Met -= HasMet;
        s.Crossed -= HaveCrossed;
        s.RightChanged -= HasRight;
        s.QuestionsChanged -= ShowQuestions;
        s.DraftsChanged -= HaveDrafts;
        s.AppsChanged -= ShowAgentApps;
        s.Ended -= Ended;
    }

    private void Forget(SessionClient s)
    {
        s.AppHost = null;
        EndAgentApps();
        foreach (var v in _together.Views) v.Unlisten(s);
        _session = null;
        _ownBus.Security.Add(s.Bus.Security.ToKeyring());
        Notices.Close(AwayTopic);
        Notices.Close(TroubleTopic);
        CloseQuestions([]);
        CloseDraftNotices();
        CloseAgentNotices();
        foreach (var v in _together.Views) { v.UseBus(); v.ShowPeople(); v.ShowDraft(); v.Refresh(); }
    }

    /// <summary>So long the window waits at the end for what has not arrived in the session yet.</summary>
    internal static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>What was done here should be in the session before the project is closed here.</summary>
    /// <returns>False when the user wants to stay.</returns>
    private bool MayLeaveSession()
    {
        if (_session is not { } s) return true;
        Mouse.OverrideCursor = Cursors.Wait;
        try { s.Arrive(Patience); }
        finally { Mouse.OverrideCursor = null; }
        if (s.Waiting == 0) return true;
        return MessageBox.Show(Frame, $"Session {s.Name} is unavailable. {Steps(s.Waiting)} not sent. Save a copy of the project?", "Close Project", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning) switch
        {
            MessageBoxResult.Yes => Save(null),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    /// <summary>Goes out of the session; it goes on without this window.</summary>
    private void Detach()
    {
        if (_session is not { } s) return;
        var (isOver, draft) = (!s.IsOpen, s.Draft);
        Forget(s);
        s.Leave(TimeSpan.Zero);
        Word.Text = draft != null ? isOver ? $"Draft “{draft.About}” discarded" : $"Draft “{draft.About}” closed. It remains available in the panel Session of the project." : $"Detached from session {s.Name}. The session continues.";
        if (draft == null) LeftSession = s.Name;
    }

    /// <summary>The session that was left last.</summary>
    internal string? LeftSession { get; private set; }

    /// <summary>What the project is known by at the next start: its file, or its session when it has no file on this computer. A draft is not opened again.</summary>
    internal string? Known => _model is not { } m || OwnDraft != null ? null : Computer == null && m.File.Path is { } path ? Path.GetFullPath(path) : _session is { } s ? $"session:{s.Name}" : null;

    /// <summary>Goes into a session, and leaves the file that the same project is in.</summary>
    private void GoInto(string name)
    {
        if (Frame.OpenSessionTab(name)) CloseProject();
    }

    /// <summary>At the last end the project of a session on another computer was open.</summary>
    internal void OfferToGoBack(string name) => Tell($"Last open session: {name}.", NoticeKind.News, new NoticeAction("Attach", () => Try(() => Attach(name))));

    /// <summary>What agents have done in the background, and nobody has looked at or saved yet. It is offered once, at the start.</summary>
    private void OfferLeft(IReadOnlyList<SessionInfo> left)
    {
        foreach (var i in left.Where(i => Frame.Desk.Tabs.All(t => t.Session?.Name != i.Name)).Take(5))
        {
            var what = new[] { i.Waiting switch { 0 => null, 1 => "1 pending proposal", var n => $"{n} pending proposals" }, i.IsChanged ? "unsaved changes" : null }.OfType<string>();
            Notices.Tell(new($"An agent has worked on {i.Project} in the background. Session {i.Name}: {string.Join(", ", what)}.",
                new NoticeAction("Join", () => Try(() => Attach(i.Name))) { Details = "Open the project of the session" }) { Topic = $"left {i.Name}" });
        }
    }

    /// <summary>
    /// While a project file is open here and in no session, an agent that wants to work on it gets a session from this window, with all
    /// that is not saved yet. Without that it would begin with the file as it is on the disk, and there would be two of the project.
    /// </summary>
    private void FitOffer()
    {
        var all = _together;
        var path = _session == null && _copySource == null && _model?.File.Path is { } file ? Path.GetFullPath(file) : null;
        if (path == all.OfferedPath && (path == null || all.Offered != null || DateTime.UtcNow < all.OfferAgain)) return;
        all.Offered?.Dispose();
        (all.Offered, all.OfferedPath, all.OfferAgain) = (null, path, DateTime.UtcNow.AddSeconds(30));
        if (path == null) return;
        // The view that is there now may be closed by then, and another one shows the project.
        try { all.Offered = Sessions.Offer(path, () => Dispatcher.InvokeAsync(() => all.Views[0].BeginForAgent()).Task); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException) { Log.Write("Session", "WARN", $"The open project {path} is not available to agents: {e.Message}"); }
    }

    /// <summary>An agent wants to work on the file that is open here.</summary>
    /// <returns>The name of the session.</returns>
    private string BeginForAgent()
    {
        if (_session is { } s) return s.Name;
        if (_model is not { } m) throw new IOException("The project was closed just now. Try it again.");
        try { BeginSession(Sessions.NameFor(m.File.Name)); }
        catch (OperationCanceledException) { throw new IOException("The user did not want to wait until the session has begun."); }
        Word.Text = $"Session {_session!.Name} started for an agent";
        return _session.Name;
    }

    private const string AlsoThere = "also there";

    /// <summary>Tells when the file that was opened belongs to a session. Nobody there sees what is done here, and nobody here what is done there.</summary>
    private void LookForSession(string path)
    {
        var (model, sessions) = (_model, Sessions);
        Task.Run(() => sessions.All().FirstOrDefault(s => s.Path is { } file && IsSamePath(Path.GetFullPath(file), path))).ContinueWith(found => Dispatcher.BeginInvoke(() =>
        {
            if (!found.IsCompletedSuccessfully || found.Result is not { } s || _model != model || _session != null) return;
            var people = s.People.Select(p => p.Name).ToList();
            Notices.Tell(new($"This project is also open in session {s.Name}{(people.Count == 0 ? "" : $" ({string.Join(", ", people)})")}. {(s.IsChanged ? "The session has unsaved changes. " : "")}Changes made here are not part of the session. The last save overwrites the other.",
                new NoticeAction("Attach", () => Try(() => GoInto(s.Name)))) { Kind = NoticeKind.Warning, Topic = AlsoThere });
        }), TaskScheduler.Default);
    }

    // ------------------------------------------------------------ what the others do

    private void SomeoneChanged(SessionStep step)
    {
        Word.Text = step.Description.Length > 0 ? $"{step.By}: {step.Description}" : $"Project changed by {step.By}";
        LookForGone();
        Refresh();
    }

    private void SomeoneSaved(string who, string where)
    {
        Word.Text = $"Project saved by {who}: {where}";
        Refresh();
    }

    private void Ended(string why)
    {
        // One of the windows has told the others already.
        if (_session is not { } s) return;
        Forget(s);
        Log.Write("Session", "INFO", why);
        Tell($"{why} The project stays open as a separate copy{(s.Lost == 0 ? "" : $", including {Steps(s.Lost)} not sent to the session")}.", NoticeKind.Warning, new NoticeAction("Save a Copy…", () => Save(null)));
        Refresh();
    }

    private void GoToPerson(Person p) { if (_model!.Find(p.At) is { } there) VisitFromPanel(there); }

    /// <summary>Shows who is in the session, and where in the tree.</summary>
    private void ShowPeople()
    {
        People.Text = _session is not { } s ? "" : $"{(s.Draft is { } draft ? $"Draft of {draft.Session}" : $"Session {s.Name}")}: {(s.IsConnected ? string.Join(", ", s.Others.Select(p => p.Away == null ? p.Name : $"{p.Name} (away)").DefaultIfEmpty("only you")) : $"unavailable{(s.Waiting == 0 ? "" : $", {Steps(s.Waiting)} pending")}")}{s.Right switch { Right.Look => " – read-only", Right.Draft => " – drafts only", _ => "" }}";
        PeopleButton.Visibility = _session == null ? Visibility.Collapsed : Visibility.Visible;
        PeopleThere.People = _session is { IsConnected: true } ? [.. _session.Others] : [];
        var there = There;
        if (Tree.ItemsSource is IEnumerable<ProjectNode> tree) ProjectNode.Show(tree, there);
        Row.Show(Table.ItemsSource, there);
        foreach (var panel in AllPanels)
        {
            panel.Project?.Show(there);
            panel.Session?.Show(_session);
        }
        LookForAgents();
    }

    /// <summary>The others by what they have chosen. Null when there is no session.</summary>
    private ILookup<string, Person>? There => _session?.Others.Where(p => p.At.Length > 0).ToLookup(p => p.At);

    private void ShowSessionPanel(object sender, RoutedEventArgs e) { if (_model != null) ShowTool(SessionKind); }

    private SessionView MakeSessionView()
    {
        var view = new SessionView
        {
            Begin = () => Try(AskToBegin), Attach = () => ShowStep(AttachStep), Detach = () => Try(LeaveSession), End = () => Try(AskToEnd),
            GoToPerson = p => Try(() => GoToPerson(p)), GoToStep = GoToStep, TakeBack = TakeBack,
            Allow = (p, level, loadsFreely) => Try(() => _session?.Allow(p, level, loadsFreely)), Adopt = p => Try(() => _session?.TakeOver(p)),
            Invite = () => Try(InviteAgent), BeginDraft = () => Try(AskForDraft), LookAt = TakeOver, AcceptAll = AcceptAll, OpenDraft = d => Try(() => OpenDraft(d)), ThrowAway = ThrowAway,
        };
        view.Show(_session);
        return view;
    }

    /// <summary>Goes to the first thing of a step that is still there.</summary>
    private void GoToStep(SessionStep step)
    {
        var all = step.Report(out _);
        if (all.Select(t => _model!.Find(t.Id)).FirstOrDefault(o => o != null) is { } there) VisitFromPanel(there);
        else Word.Text = all.Count == 0 ? "The step does not refer to an object" : $"{all[0].Name} no longer exists";
    }

    /// <summary>Takes back steps, whoever has made them. A notice tells when not all of it can go.</summary>
    private void TakeBack(IReadOnlyList<SessionStep> steps) => Try(() =>
    {
        if (_session is not { } s || !EndEdit()) return;
        var count = steps.Count(t => t.CanTakeBack);
        if (s.TakeBack(steps)) Word.Text = $"{Steps(count)} reverted. Undo restores {(count == 1 ? "it" : "them")}.";
    });

    /// <summary>Tells the others what is selected here. An agent knows from that what the user means.</summary>
    private void TellOthers()
    {
        if (_session is not { } s) return;
        var (all, line) = (LastChoice.Things, LastTree?.Project is { } pane ? pane.Line : Node);
        // What is in the tree, or else the device that a group object is of, is where they can see it.
        var at = all is [var first, ..] ? first is Knx.Ets.Sdk.Project.ComObjectInstanceRef && line?.Target is Knx.Ets.Sdk.Project.Device d ? d : first : null;
        var where = at == null || at == line?.Target ? (line?.Text ?? "").Replace("  ", " ", StringComparison.Ordinal) : $"{at}";
        if (all.Count > 1) where += $" and {all.Count - 1} more";
        s.Look([.. all.Take(SessionClient.MostSelected).Select(o => o.Id).Where(id => id.Length > 0)], where, at?.Id ?? "");
    }
}
