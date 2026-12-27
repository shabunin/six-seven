using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting;

/// <summary>Where a project was saved.</summary>
/// <param name="Backup">A copy of what was in the file before; null when it is a new file, or when there is a copy already.</param>
/// <param name="HasLostSignature">ETS had signed the project, and the saved file has no signature.</param>
public sealed record SavedProject(string Path, string? Backup, bool HasLostSignature);

/// <summary>What has changed in a project, one line for each step.</summary>
/// <param name="Last">The number of the last step that was looked at. The next time it is gone on from there.</param>
/// <param name="More">So many more there are after that.</param>
public sealed record ProjectNews(IReadOnlyList<string> Steps, long Last, int More);

/// <summary>
/// A project that is open for scripts and has no window. It comes from a session, where others work in it at the same time, or
/// from its file. Everything is done on one thread of its own, one thing after the other.
/// </summary>
public sealed partial class OpenProject : IDisposable
{
    /// <summary>So much of what there is to know is kept until somebody asks for it.</summary>
    private const int MostNews = 200;

    private readonly BlockingCollection<Action> _work = [];
    private readonly List<Func<string>> _news = [];
    private readonly HashSet<string> _kept = [];
    private KnxProject _file = null!;
    private Project _project = null!;
    private ScriptRunner _runner = null!;
    private SavedScripts _scripts = null!;
    private SessionClient? _session;
    /// <summary>For a draft: the project of its session. The bus is there, and what may be done on it.</summary>
    private OpenProject? _of;
    /// <summary>Why the session has not taken something that was done here.</summary>
    private string? _refused;
    /// <summary>The last step of the others that was looked at here, and the last one that it was told of.</summary>
    private long _seen = -1, _counted = -1;
    private TaskCompletionSource _came = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private OpenProject(ScriptLibrary? library, Func<IReadOnlyList<CatalogEntry>>? products, Func<OpenProject, IBusStation?> open)
    {
        new Thread(Loop) { IsBackground = true, Name = "Project for scripts" }.Start();
        try
        {
            Do(() =>
            {
                var bus = Bus = open(this);
                // Without the keys of the project nothing can be understood that is sent securely.
                bus?.Security.Add(SecurityKeys.FromProject(_file));
                var language = CultureInfo.CurrentUICulture;
                _project = new Model(_file) { Language = new(language.Name.Length == 0 ? "en-US" : language.Name) }.Project;
                _project.Root.Host = new Host(bus, products);
                (_runner, _scripts) = (new(_project, library), new(_project, library));
                return true;
            }).GetAwaiter().GetResult();
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Opens the file of a project. That is for scripts that a person starts by hand, and not for agents.</summary>
    /// <param name="bus">The connection that scripts may use, if there is one. It is not closed with the project.</param>
    /// <param name="products">The products that scripts can bring into the project.</param>
    /// <exception cref="PasswordException">It needs a password, or another one.</exception>
    public static OpenProject Open(string path, string? password = null, ScriptLibrary? library = null, IBusStation? bus = null, Func<IReadOnlyList<CatalogEntry>>? products = null) => new(library, products, p =>
    {
        p._file = KnxProject.Open(path, password);
        return bus;
    });

    /// <summary>
    /// Joins a session as an agent. The others see what is done here at once. Scripts see the bus that the session is connected
    /// to. What they may do there, and with the project, is said in the session.
    /// </summary>
    /// <param name="person">What the program calls itself. The session makes the name of it that the others see.</param>
    /// <param name="ui">What they see it as: "script", or "agent" for an AI agent.</param>
    /// <param name="pass">The invitation of the agent, when it has one.</param>
    /// <param name="of">For a draft: the same agent in its session.</param>
    /// <param name="products">The products that scripts can bring into the project.</param>
    /// <exception cref="PasswordException">It needs a password, or another one.</exception>
    public static OpenProject Join(SessionStore store, string session, string person, string? password = null, ScriptLibrary? library = null, string ui = "script", string? pass = null, OpenProject? of = null,
        Func<IReadOnlyList<CatalogEntry>>? products = null, CancellationToken cancel = default) => new(library, products, p =>
    {
        using var arrival = SessionClient.Come(store, session, person, ui, password, of?._session?.Pass ?? pass, cancel);
        var s = p._session = arrival.Enter(p.Post);
        (p._file, p._of) = (s.File, of);
        p._seen = p._counted = p._before = s.Steps.Count > 0 ? s.Steps[^1].Number : -1;
        s.Changed += _ => p.Come();
        s.AppsChanged += () => p.AppsChanged?.Invoke();
        s.Saved += (who, path) => p.Note(() => $"{who} has saved the project as {path}.");
        s.Met += news => p.Note(() => news.Text);
        s.Crossed += same => p.Note(() => same.Text);
        s.Refused += why => p._refused = why;
        string? missing = null;
        s.StateChanged += () => { if (s.Missing != missing) { missing = s.Missing; p.Note(() => s.Missing!); } };
        if (s.Draft == null)
        {
            s.RightChanged += () => { var may = s.May; p.Note(() => $"What you may do has changed. {LevelOf(may)}"); };
            var (isKnown, owner) = (s.Me != null, s.Me?.Owner);
            s.PeopleChanged += () =>
            {
                if (s.Me is not { } me) return;
                // Whose it is from the beginning is no news.
                var isNew = isKnown && me.Owner != owner;
                (isKnown, owner) = (true, me.Owner);
                if (isNew) p.Note(() => $"You belong to {me.Owner} now, and are called {me.Name}.");
            };
            p.HearOfDrafts(s);
        }
        if (of != null) of.AppsChanged += p.HearOfApps;
        s.Ended += why => { (p._why, p.IsOver) = (why, true); p.Note(() => s.Lost == 0 ? why : $"{why} {Steps(s.Lost)} of yours had not arrived there, and {(s.Lost == 1 ? "is" : "are")} lost."); };
        return of?.Bus ?? s.Bus;
    });

    /// <summary>What an agent may do, in words.</summary>
    private static string LevelOf(AgentLevel may) => $"Your level is “{may.Name}”: {may.Text}";

    /// <summary>The proposals that were withdrawn here, so that is no news. And what was told of others.</summary>
    private readonly ConcurrentDictionary<string, bool> _withdrawn = new(StringComparer.Ordinal);
    private readonly HashSet<(string Draft, DateTime Since)> _decided = [];

    /// <summary>Notes what becomes of the proposals that were made here. Somebody may also decide on a part of one, and then it goes on.</summary>
    private void HearOfDrafts(SessionClient s) => s.DraftsChanged += changed =>
    {
        foreach (var d in changed.Where(d => IsOwn(d) && (d.IsOver || d is { State: DraftState.Open, Words.Length: > 0 }) && !_withdrawn.ContainsKey(d.Name) && _decided.Add((d.Name, d.Since)))) Note(() => $"Your proposal “{d.About}” ({d.Name}): {d.Words}");
    };

    /// <summary>What somebody has done, with the first of what it has changed.</summary>
    private string Told(SessionStep step)
    {
        const int Most = 5;
        var all = step.Report(out var more);
        var rest = all.Count - Most + more;
        return $"{step.Number + 1} {(IsOwn(step) ? "You" : step.By)}: {step.Description}{(all.Count == 0 ? "" : $" ({string.Join("; ", all.Take(Most).Select(t => t.Text))}{(rest > 0 ? $"; and {rest} more" : "")})")}";
    }

    private static string Steps(int count) => count == 1 ? "1 step" : $"{count} steps";

    private void Note(Func<string> what)
    {
        _news.Add(what);
        if (_news.Count > MostNews) _news.RemoveAt(0);
        Come();
    }
    private void Come() => Interlocked.Exchange(ref _came, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

    /// <summary>The connection to the bus that this project uses; null when it was opened without one.</summary>
    public IBusStation? Bus { get; private set; }
    /// <summary>What this one may do in the session with the project and on the bus.</summary>
    public AgentLevel May => (_of ?? this)._session?.May ?? AgentLevel.Full;
    /// <summary>The same in words.</summary>
    public string Level => LevelOf(May);
    /// <summary>Why nothing may be changed here now; null when it may.</summary>
    public string? Forbidden => _session?.Forbidden;
    /// <summary>The same for the bus of the session. A person may have to be asked there first, all the same.</summary>
    public string? ForbiddenOnBus(BusDeed deed) => (_of ?? this)._session?.ForbiddenOnBus(deed);
    /// <summary>The name that the others in the session know this one by.</summary>
    public string? Me => _session?.Me?.Name;
    /// <summary>The person whose agent this is.</summary>
    public string? Owner => _session?.Me?.Owner;

    /// <summary>The session has ended or cannot be reached. What is done here would reach nobody.</summary>
    public bool IsOver { get; private set; }
    private string _why = "";
    /// <summary>What there is to say about that; null as long as it is not so.</summary>
    public string? WhyOver => !IsOver ? null : Draft is { } d ? $"The {(d.IsOfAgent ? "proposal" : "draft")} “{d.About}” is over. {(d.IsOver && d.Words.Length > 0 ? d.Words : _why)}" : $"The session {Session} has ended. {_why}";

    /// <summary>What this is a draft of, and how far it is. Null when it is the project itself.</summary>
    public Draft? Draft => _session?.Draft;
    /// <summary>The drafts of this project that are not over. One that was withdrawn here is over, also when the session does not know it yet.</summary>
    public IReadOnlyList<Draft> Drafts => _session?.Drafts is not { } all ? [] : _withdrawn.IsEmpty ? all : [.. all.Where(d => !_withdrawn.ContainsKey(d.Name))];
    private bool IsOwn(Draft d) => d.IsOfAgent && (d.Person == _session?.Number || d.By == Me);
    /// <summary>What this one proposes, and nobody has decided on yet. It has no more than one of them.</summary>
    public Draft? Proposal => Drafts.FirstOrDefault(IsOwn);
    /// <summary>The name of the session that it is in.</summary>
    public string? Session => _session?.Name;
    public string Name => _file.Name;
    /// <summary>The computer that it is on, in a session there. Null when it is this one.</summary>
    public string? Computer => _session?.Computer;
    /// <summary>Its file, on whatever computer that is. Null when it has none yet.</summary>
    public string? FilePath => _session is { IsOpen: true } s ? s.FilePath : _file.Path;
    /// <summary>What the project is protected by. It is for the program only: no script and no tool may tell it to an agent.</summary>
    public string? Password => _file.Password;
    /// <summary>There are changes that are not in the file yet.</summary>
    public bool IsChanged => _file.IsChanged;
    /// <summary>The others in the session.</summary>
    public IReadOnlyList<string> Others => _session is { } s ? [.. s.Others.Select(p => p.Name)] : [];

    /// <summary>
    /// What there is to know for whoever works here, since this was asked for last. Of what others have changed it only tells
    /// how much that is. In a draft it is also told what there is to know of the project itself.
    /// </summary>
    public async Task<IReadOnlyList<string>> News() => _of == null ? await Own() : [.. await _of.News(), .. await Own()];

    private Task<IReadOnlyList<string>> Own() => Do<IReadOnlyList<string>>(() =>
    {
        List<string> all = [.. _news.Select(n => n())];
        _news.Clear();
        if (Since(Math.Max(_seen, _counted), false).ToList() is { Count: > 0 } steps)
        {
            _counted = steps[^1].Number;
            all.Add($"{string.Join(" and ", steps.Select(s => s.By).Distinct().Take(3))} changed something: {(steps.Count == 1 ? $"step {steps[0].Number + 1}, {steps[0].Description}" : $"steps {steps[0].Number + 1} to {_counted + 1}")}.");
        }
        if (Trouble() is { } trouble) all.Add(trouble);
        return all;
    });

    /// <summary>The steps after one of them that have a name.</summary>
    private IEnumerable<SessionStep> Since(long after, bool isWithOwn) => _session is { } s ? s.Steps.SkipWhile(p => p.Number <= after).Where(p => p.Description.Length > 0 && (isWithOwn || !IsOwn(p))) : [];

    /// <summary>What was changed in the session, the first first.</summary>
    /// <param name="after">After the step with that number, with what was done here. Null for what the others have done and nobody has looked at here yet.</param>
    public Task<ProjectNews> Changes(long? after, int most) => Do(() =>
    {
        var all = Since(after - 1 ?? _seen, after != null).ToList();
        var shown = all.Take(most).ToList();
        var last = shown.Count < all.Count ? shown[^1].Number : _session?.Steps is [.., var newest] ? newest.Number : -1;
        _seen = Math.Max(_seen, last);
        return new ProjectNews([.. shown.Select(Told)], last + 1, all.Count - shown.Count);
    });

    /// <summary>All that is in the project now was looked at.</summary>
    public Task HaveSeen() => Do(() => { if (_session?.Steps is [.., var newest]) _seen = Math.Max(_seen, newest.Number); return true; });

    /// <summary>Waits until there is something that was not told here yet.</summary>
    /// <returns>False when nothing has come in that time.</returns>
    public async Task<bool> Wait(TimeSpan most, CancellationToken cancel)
    {
        for (var time = Stopwatch.StartNew(); ;)
        {
            // Taken before looking, so that nothing is missed in between.
            var next = _came.Task;
            if (IsOver || await Do(() => _news.Count > 0 || Since(_seen, false).Any())) return true;
            if (most - time.Elapsed is var left && left <= TimeSpan.Zero) return false;
            try { await next.WaitAsync(left, cancel); } catch (TimeoutException) { }
        }
    }

    /// <summary>Puts something among the news that whoever works here has to know.</summary>
    public void Tell(string what) => Post(() => Note(() => what));

    /// <summary>Why what was done here is not in the session yet; null when all is well.</summary>
    private string? Trouble()
    {
        if (_session is not { IsOpen: true } s || s.IsConnected && s.Trouble == null) return null;
        var waiting = s.Waiting == 0 ? "" : $" {Steps(s.Waiting)} of yours {(s.Waiting == 1 ? "waits" : "wait")} here, and {(s.Waiting == 1 ? "arrives" : "arrive")} there by {(s.Waiting == 1 ? "itself" : "themselves")} later.";
        return s.Trouble is { } why ? $"The session does not take changes now: {why}{waiting}" : $"The session cannot be reached since {s.Away:t}.{(s.AwayBecause is { } because ? $" {because}" : "")} It is tried again and again.{waiting}";
    }

    /// <summary>Waits until what was done here is in the session, before all this is closed.</summary>
    /// <returns>Why it is not; null when nothing is missing there.</returns>
    public async Task<string?> Arrive(TimeSpan patience)
    {
        for (var time = Stopwatch.StartNew(); ; await Task.Delay(100))
        {
            var (isThere, why) = await Do(() => (Send(), _session is { Lost: > 0 } ? "The session has ended before all of it was there." : Trouble()));
            if (isThere || IsOver || time.Elapsed > patience) return isThere ? null : why;
        }
    }

    /// <summary>What was done here should be there before anything else is done.</summary>
    /// <returns>True when nothing of it waits.</returns>
    private bool Send()
    {
        if (_session is not { } s) return true;
        if (s.Waiting > 0) s.Arrive(TimeSpan.FromSeconds(5));
        return s.Waiting + s.Lost == 0;
    }

    /// <summary>
    /// Runs a script. In a session its rights on the bus are those of this agent, and it sees what the user has selected. Where
    /// nothing may be changed it fails with the first change, so one that only does something on the bus can still run.
    /// </summary>
    public Task<ScriptResult> Run(ScriptRequest request) => Do(() =>
    {
        Check();
        if (_session != null)
            request = request with
            {
                Bus = May.Bus == BusRight.None ? BusAccess.None : BusAccess.Write, WhyNoBus = ForbiddenOnBus(BusDeed.Look),
                Asking = May.Bus == BusRight.Ask ? request.Asking ?? new([]) : null, Selection = Selected(),
            };
        _refused = null;
        ScriptResult r;
        try { r = _runner.Run(request); } finally { Send(); }
        // Its rights may have changed while it ran. Then nothing of it stays, here either.
        return _refused is { } why && r.IsOk ? r with { Error = new(ScriptErrorKind.Failed, $"The session has not taken the changes. {why}") } : r;
    }, request.Cancellation);

    /// <summary>What the user has selected in the window, for whoever wants to know what they mean. Null when that is nothing.</summary>
    public Task<IReadOnlyList<string>> Selection() => Do<IReadOnlyList<string>>(() => _session == null ? [] : [.. Selected().Select(new Api.Scope(_project).Of).OfType<Api.ApiObject>().Select(o => o.Label)]);

    /// <summary>What the owner of this agent has selected in the window; without an owner there, what the only person has.</summary>
    private List<DomObject> Selected()
    {
        var people = (_of ?? this)._session!.People.Where(p => p is { IsAgent: false, Away: null }).ToList();
        var who = people.Where(p => p.Own == (_of ?? this).Owner).OrderByDescending(p => p.Selected.Count).FirstOrDefault() ?? (people is [var one] ? one : null);
        return who == null ? [] : [.. who.Selected.Select(Find).OfType<DomObject>()];
    }

    /// <summary>Something by its identifier. That of a group object is not in the file: it begins with the one of its device.</summary>
    private DomObject? Find(string id)
    {
        if (_project.Model.Find(id) is { } there) return there;
        for (var at = id.LastIndexOf('_'); at > 0; at = id.LastIndexOf('_', at - 1))
            if (_project.Model.Find(id[..at]) is Device d) return d.ComObjectInstanceRefs.OfType<ComObjectInstanceRef>().FirstOrDefault(o => o.Id == id);
        return null;
    }

    /// <summary>Does something with the project, on its thread and after all that was asked for before.</summary>
    /// <remarks>What is changed is one step that can be undone when it is within a marker of the project.</remarks>
    public Task<T> Use<T>(Func<Project, KnxProject, T> what, CancellationToken cancel = default) => Do(() =>
    {
        Check();
        _refused = null;
        T made;
        try { made = what(_project, _file); } finally { Send(); }
        return _refused is { } why ? throw new ScriptMistake($"The session has not taken the changes. {why}") : made;
    }, cancel);

    /// <summary>Does something with the saved scripts. Those that are kept in the project are among them.</summary>
    public Task<T> Scripts<T>(Func<SavedScripts, T> what, CancellationToken cancel = default) => Use((_, _) => what(_scripts), cancel);

    /// <summary>The steps that can be undone here, the newest first. In a session they are only the own ones, and those that were done in an app.</summary>
    public Task<IReadOnlyList<string>> Steps() => Do<IReadOnlyList<string>>(() => [.. OwnSteps.Any(s => s.Person != _session!.Number) ? OwnSteps.Select(s => s.Description) : _project.UndoManager.UndoMarkers.Select(m => m.Description)]);

    /// <summary>Takes the last step back.</summary>
    /// <returns>What it was, null when there is none; and whether it is taken back. In a session the others can be in the way, and then the news tell why.</returns>
    public Task<(string? What, bool IsDone)> Undo() => Do<(string?, bool)>(() =>
    {
        Check(true);
        if (UndoOfApp() is { } done) return done;
        if (_file.History.Undoable is not [.., var last]) return (null, false);
        _project.UndoManager.Undo();
        var isDone = !_file.History.Undoable.Contains(last);
        Send();
        return (last.Description, isDone);
    });

    /// <summary>Makes a draft of the project as it is now. It is joined like a session. When an agent has made it, it is a proposal.</summary>
    /// <param name="about">What it is for, in a few words.</param>
    public Task<Draft> BeginDraft(string about) => Do(() =>
    {
        Check();
        return (_session ?? throw new ScriptMistake("Only a project that is open in a session can have drafts.")).BeginDraft(about);
    });

    /// <summary>So many steps of a proposal are named to whoever decides on it.</summary>
    private const int MostNamed = 20;

    /// <summary>
    /// Says of a proposal that somebody can decide on it, with the names of all that was done there and stands. When nothing of
    /// it is left there is nothing to decide on, and it is withdrawn.
    /// </summary>
    /// <returns>Whether it is still there.</returns>
    public Task<bool> Propose() => Do(() => !_isWithdrawn && Propose(TheDraft, false));
    /// <summary>There was nothing left of it. That can turn out by itself, when an app in it is closed.</summary>
    private bool _isWithdrawn;

    /// <param name="isLast">Nothing more comes from this one, also when an app of it is still open there.</param>
    private bool Propose(SessionClient s, bool isLast)
    {
        var apps = AppsHere;
        // When it is closed, this is done by itself.
        if (!isLast && apps.Any(a => a.State != AgentAppState.Taken)) return true;
        // An app is somebody else on the line, and what it has done last may still be on its way.
        if (_hadApps) s.CatchUp();
        var all = s.Steps.Where(p => p.IsStanding).Select(p => ScriptRunner.NameOf(p.Description)).Distinct().ToList();
        if (all.Count == 0 && !s.IsCut)
        {
            // The user has taken over an app there, and goes on in it.
            if (apps.Any(a => a.State == AgentAppState.Taken)) return true;
            Withdraw(s);
            return false;
        }
        var last = s.Steps is [.., var newest] ? newest.Number : -1;
        // Whoever was asked already is not asked again for the same.
        if (_proposed == last && s.Draft is { State: DraftState.Ready }) return true;
        s.SetReady(true, string.Join("; ", all.TakeLast(MostNamed)));
        _proposed = last;
        return true;
    }
    /// <summary>The last step when somebody was told that they can decide.</summary>
    private long? _proposed;

    /// <summary>The proposal is not wanted any more by the agent that has made it.</summary>
    public Task Withdraw() => InDraft(s => { Withdraw(s); return true; });

    private void Withdraw(SessionClient s)
    {
        _isWithdrawn = true;
        // The project itself hears of it a moment later, and the agent may go on before that.
        _of?._withdrawn.TryAdd(s.Name, true);
        s.End();
    }

    private Task<T> InDraft<T>(Func<SessionClient, T> what) => Do(() => what(TheDraft));
    private SessionClient TheDraft
    {
        get
        {
            Check();
            return _session is { Draft: not null } s ? s : throw new ScriptMistake("This is not a draft, but the project itself.");
        }
    }

    /// <summary>Why a project cannot be saved as this file. Null when nothing is known that speaks against it.</summary>
    public static string? WhyNotSaveAs(string path, bool isReplacing) =>
        !isReplacing && File.Exists(path) ? $"There is a file {System.IO.Path.GetFileName(path)} already."
        : Directory.Exists(path) ? $"{path} is a folder."
        : System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)) is { } folder && !Directory.Exists(folder) ? $"There is no folder {folder}." : null;

    /// <summary>Saves the project; in a session for all.</summary>
    /// <param name="path">Another file, which the project belongs to from now on. Null for its own.</param>
    /// <param name="isReplacing">Whether a file that is there may be written over. A copy of it is kept. In a session that is only its own one.</param>
    public Task<SavedProject> Save(string? path = null, bool isReplacing = false) => Do(() =>
    {
        Check(true);
        if (Draft != null) throw new ScriptMistake("A draft has no file. Who accepts it saves the project.");
        path = path ?? FilePath ?? throw new ScriptMistake("The project has no file yet. Give it a name.");
        var hasLostSignature = _file.LosesSignature;
        if (_session is { } s)
        {
            // The session writes the file, also on its own computer.
            var saved = s.SaveThere(path == FilePath ? null : path, false, !_kept.Contains(path));
            _kept.Add(saved.Path);
            return new SavedProject(s.Computer is { } computer ? $"{saved.Path} on {computer}" : saved.Path, saved.Before, hasLostSignature);
        }
        path = System.IO.Path.GetFullPath(path);
        string? backup = null;
        if (WhyNotSaveAs(path, isReplacing) is { } why) throw new ScriptMistake(why);
        if (File.Exists(path) && _kept.Add(path)) File.Copy(path, backup = KnxArchive.NameBefore(path));
        // After that the file is one that was made here, and what was in it before is kept or was not there.
        _kept.Add(path);
        _file.Save(path);
        return new SavedProject(path, backup, hasLostSignature);
    });

    /// <param name="isChange">The project, or its file, will be another one after that.</param>
    private void Check(bool isChange = false)
    {
        if (WhyOver is { } over) throw new ScriptMistake(over);
        if (isChange && Forbidden is { } why) throw new ScriptMistake(why);
    }

    // ------------------------------------------------------------ the thread

    private void Loop() { foreach (var one in _work.GetConsumingEnumerable()) one(); }

    /// <summary>What comes from the session.</summary>
    private void Post(Action what)
    {
        try { _work.Add(what); }
        // It has just been closed.
        catch (InvalidOperationException) { }
    }

    private Task<T> Do<T>(Func<T> what, CancellationToken cancel = default)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() =>
        {
            if (cancel.IsCancellationRequested) { done.TrySetCanceled(cancel); return; }
            try { done.TrySetResult(what()); }
            catch (Exception e) { done.TrySetException(e); }
        }, CancellationToken.None);
        return done.Task;
    }

    /// <summary>Closes the project when what is running is done. Changes that were not saved are lost, but not those in a session.</summary>
    public void Dispose()
    {
        if (_work.IsAddingCompleted) return;
        _of?.AppsChanged -= HearOfApps;
        Post(() => { _session?.Dispose(); _file?.Dispose(); });
        _work.CompleteAdding();
    }

    /// <summary>What the project asks the program for. There is no window, so there is only the bus.</summary>
    private sealed class Host(IBusStation? bus, Func<IReadOnlyList<CatalogEntry>>? products) : IHost
    {
        private const string Missing = "This needs the program with its windows.";
        public IBusStation? Bus => bus;
        public bool Navigate(DomObject to) => false;
        public void Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from, Action<OnlineOperationState, string?> state, Action<uint> percent) => throw new NotSupportedException(Missing);
        public void CancelOperations() { }
        public void ShowTelegrams(string path, bool isReused, bool isReplaced) => throw new NotSupportedException(Missing);
        public IEnumerable<Model> Others => [];
        public IReadOnlyList<CatalogEntry> Library => products?.Invoke() ?? [];
        public Model Products(string file) => throw new NotSupportedException(Missing);
        public bool AddProducts(IReadOnlyList<string> files) => throw new NotSupportedException(Missing);
    }
}
