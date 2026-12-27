using System.Collections.Concurrent;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts;

/// <summary>
/// The projects that are used here. Each one is open in a session, and this program is one of those who are in it. It opens no
/// file itself. A project is asked for by the name of its session, "house", of a proposal there, "house+1", or of a file in the
/// folder, "house.knxproj".
/// </summary>
internal sealed class Projects : IAsyncDisposable
{
    private const string Extension = ".knxproj";
    private const int Most = 200;

    private readonly Dictionary<string, OpenProject> _open = [];
    /// <summary>The sessions of the files that were asked for here.</summary>
    private readonly Dictionary<string, string> _files = new(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
    /// <summary>What has become of the proposals that were open here.</summary>
    private readonly Dictionary<string, string> _over = [];
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Settings _settings;
    private readonly string _usual;
    private readonly SessionStore _sessions;

    public Projects(Settings settings, string person)
    {
        (_settings, _usual) = (settings, person);
        _sessions = new(settings.Sessions ?? SessionStore.DefaultFolder);
        // The process of a session may end by itself, and there need not be a window that starts it again.
        _sessions.Starter = name => Starting(_sessions, name);
        _folder = new(settings.Folder);
        Library = new(settings.Scripts);
        Journal = new(settings.Journal, () => Person);
        _catalog = new(() => Watched(new(_settings.Catalog ?? ProductLibrary.DefaultFolder)));
        // A project is opened by its session only, also when nothing but its products is wanted.
        _own = new(() => Watched(new(Directory.CreateTempSubdirectory("six-products-").FullName, false)));
    }

    /// <summary>What the program of the agent calls itself, as soon as that is known.</summary>
    internal string? Client { get; set; }
    /// <summary>What it is called in a session. The name of its owner is added there.</summary>
    internal string Person => _settings.Person ?? Client ?? _usual;
    /// <summary>The name of an agent, where it has got no other.</summary>
    public const string Me = "AI agent";

    private readonly AgentFolder _folder;
    public string Folder => _folder.Folder;
    public ScriptLibrary Library { get; }
    public Journal Journal { get; }
    /// <summary>What was begun here and may take long.</summary>
    public Jobs Jobs { get; } = new();
    /// <summary>Starts the process of a session or of a draft. Tests have it in their own process.</summary>
    internal Action<SessionStore, string> Starting { get; set; } = SessionStarter.Start;
    /// <summary>So long a tool waits before it says that something goes on by itself. Programs for agents do not wait much longer for a tool.</summary>
    internal TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(45);
    /// <summary>So long it waits for the answer of a person before it says that they are asked: they may not look at the window.</summary>
    internal TimeSpan ForAnswer { get; set; } = TimeSpan.FromSeconds(20);

    // ------------------------------------------------------------ products

    private readonly Lazy<ProductLibrary> _catalog, _own;
    private static ProductLibrary Watched(ProductLibrary l) { l.Warned += Console.Error.WriteLine; return l; }

    /// <summary>The products that can be brought into a project: those that the user has in the program, and those that were read here.</summary>
    public IReadOnlyList<CatalogEntry> Products
    {
        get
        {
            _catalog.Value.Look();
            return !_own.IsValueCreated ? _catalog.Value.Entries : [.. _own.Value.Entries.Concat(_catalog.Value.Entries).DistinctBy(e => e.Id)];
        }
    }
    /// <summary>Reads product files for as long as this program runs. What the user has in the program stays as it is.</summary>
    public Task<LibraryNews> Read(string path, CancellationToken cancel) => _own.Value.AddOnly([path], cancel);
    /// <summary>The master data of KNX for a new project. Each product file has them. Null when there is none yet.</summary>
    private byte[]? Master => (_own.IsValueCreated ? _own.Value.Master : null) ?? _catalog.Value.Master;

    // ------------------------------------------------------------ what there is

    /// <summary>The computer of the only session that can be used here. Null when that is this one.</summary>
    private string? Computer => _settings.Session is { } s ? SessionStore.ComputerOf(s) : null;

    /// <summary>The sessions that can be used here, also those that were interrupted, and their drafts.</summary>
    /// <exception cref="IOException">They are on another computer, and that cannot be reached.</exception>
    public (IReadOnlyList<SessionInfo> Sessions, IReadOnlyList<Draft> Drafts) InSessions()
    {
        var (all, drafts) = Computer is { } there ? _sessions.On(there) : (_sessions.All(), _sessions.Drafts());
        if (_settings.Session is { } only) all = [.. all.Where(s => s.Name == (SessionStore.SessionOf(only) ?? only))];
        return (all, [.. drafts.Where(d => all.Any(s => s.Name == d.Session && s.Started.Ticks == d.Begun))]);
    }

    /// <summary>The projects in the folder, without the copies that were kept. It is not looked for them very deep.</summary>
    /// <param name="sessions">What is open in one of these is left out.</param>
    public IReadOnlyList<string> Files(IReadOnlyList<SessionInfo> sessions)
    {
        if (_settings.Session != null || !Directory.Exists(Folder)) return [];
        var known = sessions.Where(s => s.Path != null).Select(s => SessionStore.RealPath(s.Path!)).ToHashSet(_files.Comparer);
        return [.. Directory.EnumerateFiles(Folder, "*" + Extension, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive })
            .Where(f => !f.Contains(".before-", StringComparison.Ordinal) && !known.Contains(SessionStore.RealPath(f))).Take(Most).Select(f => Path.GetRelativePath(Folder, f).Replace('\\', '/')).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>All that can be meant when no project is named.</summary>
    public IReadOnlyList<string> Usable
    {
        get
        {
            if (_settings.Session is { } only) return [only];
            var all = InSessions().Sessions;
            return [.. all.Select(s => s.Name), .. Files(all)];
        }
    }

    public IReadOnlyDictionary<string, OpenProject> Opened { get { lock (_open) return new Dictionary<string, OpenProject>(_open); } }

    /// <summary>The path of a project in the folder.</summary>
    public string PathOf(string name) => Within(name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? name : name + Extension);

    /// <summary>The path of something in the folder.</summary>
    public string Within(string name) => _folder.Find(name) ?? throw new ScriptMistake($"{name} is not in the folder {Folder}. Only what is there can be opened and saved.");

    // ------------------------------------------------------------ going there

    /// <summary>The project with a name, or a proposal. When there is only one that can be meant, the name is not needed.</summary>
    public Task<OpenProject> Get(string? name, CancellationToken cancel) => Get(name, Patience, cancel);

    /// <summary>The project itself, also when a proposal in it is named. The bus is there.</summary>
    public Task<OpenProject> GetItself(string? name, CancellationToken cancel)
    {
        name = string.IsNullOrWhiteSpace(name) ? TheOnlyOne() : name.Trim();
        return Get(SessionStore.SessionOf(name) ?? name, Patience, cancel);
    }

    /// <summary>Where a script of this agent works that only looks: its own changes are to be seen there too.</summary>
    public async Task<OpenProject> GetToLook(string? name, CancellationToken cancel) =>
        await Get(name, cancel) is var p && p is { Draft: null, May.Project: Right.Draft, Proposal: { } own } ? await Get(own.Name, cancel) : p;

    /// <summary>
    /// Runs a script that may change something: in the project itself, or in a proposal when the level of this agent says so. One
    /// that is there already is gone on with. A new one is only begun when it is known that there is something to propose.
    /// </summary>
    /// <param name="p">Where it is to run.</param>
    /// <param name="isProposal">A proposal is wanted in any case.</param>
    /// <param name="about">What a new proposal is for.</param>
    /// <param name="ask">Asks for what the script does on the bus, when it is known what that is, and adds what was allowed.</param>
    /// <returns>Where it was run, and what came of it.</returns>
    public async Task<(OpenProject In, ScriptResult Result)> Apply(OpenProject p, ScriptRequest request, bool isProposal, string about, Func<ScriptResult, Task<ScriptAsking>>? ask, CancellationToken cancel)
    {
        var isNew = p.Draft == null && (isProposal || p.May.Project == Right.Draft);
        if (isNew && p.Proposal is { } own) (p, isNew) = (await Get(own.Name, cancel), false);
        var trialChanges = 0;
        if (isNew || ask != null)
        {
            // It is tried first, and nobody sees that.
            var trial = await p.Run(request with { Mode = ScriptMode.Trial, Written = null, Debug = null });
            if (!trial.IsOk) return (p, trial);
            if (ask != null) request = request with { Asking = await ask(trial) };
            trialChanges = trial.ChangeCount;
            if (isNew && trialChanges > 0) p = await Get((await p.BeginDraft(about)).Name, cancel);
        }
        var result = await p.Run(request with { Mode = ScriptMode.Apply });
        // One that was just begun is withdrawn when nothing has come of it.
        if (p.Draft is { IsOfAgent: true } && (result.IsApplied || isNew && trialChanges > 0)) await p.Propose();
        return (p, result);
    }

    /// <summary>Changes something: in the project itself, or in a proposal when the level of this agent says so.</summary>
    /// <param name="about">What a new proposal is for.</param>
    /// <returns>Where it was done, and what came of it.</returns>
    public async Task<(OpenProject In, T Made)> Change<T>(OpenProject p, string about, Func<OpenProject, Task<T>> work, CancellationToken cancel)
    {
        if (p.Draft == null && p.May.Project == Right.Draft) p = await Get((p.Proposal ?? await p.BeginDraft(about)).Name, cancel);
        try { return (p, await work(p)); }
        // This withdraws one in which there is nothing.
        finally { if (p.Draft is { IsOfAgent: true }) await p.Propose(); }
    }

    /// <summary>The project with a name, to look at it. Without a name, the only one in which this agent is already.</summary>
    public async Task<OpenProject?> Present(string? name, CancellationToken cancel) =>
        !string.IsNullOrWhiteSpace(name) ? await GetToLook(name, cancel) : Opened.Keys.Where(k => SessionStore.SessionOf(k) == null).ToList() is [var one] ? await GetToLook(one, cancel) : null;

    /// <param name="patience">So long it is waited for a person to let the agent in, when the project has a password.</param>
    private async Task<OpenProject> Get(string? name, TimeSpan patience, CancellationToken cancel)
    {
        await _gate.WaitAsync(cancel);
        try
        {
            _left.Token.ThrowIfCancellationRequested();
            name = await SessionOf(string.IsNullOrWhiteSpace(name) ? TheOnlyOne() : name.Trim(), cancel);
            return SessionStore.SessionOf(name) is not { } main ? await Enter(name, null, patience, cancel) : await Enter(name, await Enter(main, null, patience, cancel), patience, cancel);
        }
        finally { _gate.Release(); }
    }

    private string TheOnlyOne() => Usable switch
    {
        [var one] => one,
        [] => throw new ScriptMistake($"There is no project. The user can open one in the program, or put a {Extension} file into {Folder}. create_project makes a new one."),
        var all => throw new ScriptMistake($"Say which project is meant: {string.Join(", ", all.Take(20))}{(all.Count > 20 ? ", …" : "")}."),
    };

    /// <summary>The session that is meant with a name. A file gets one when it has none.</summary>
    private async Task<string> SessionOf(string name, CancellationToken cancel)
    {
        if (_settings.Session is { } only) return name == only || SessionStore.SessionOf(name) == only || SessionStore.SessionOf(only) == name ? name : throw new ScriptMistake($"Only the session {only} can be used here.");
        if (!name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
        {
            // Which computers are gone to is for the user to say, and not for the agent.
            if (SessionStore.ComputerOf(name) != null) throw new ScriptMistake($"Only sessions on this computer can be used here. For one on another computer the user has to start this program with --session {name}.");
            var main = SessionStore.SessionOf(name) ?? name;
            if (Opened.ContainsKey(main) || InSessions().Sessions.Any(s => s.Name == main)) return name;
        }
        var path = PathOf(name);
        if (_files.GetValueOrDefault(path) is { } its && Opened.GetValueOrDefault(its) is { IsOver: false }) return its;
        if (!File.Exists(path)) throw new ScriptMistake($"There is no project {name}. {(Usable is { Count: > 0 } all ? $"There are {string.Join(", ", all.Take(20))}{(all.Count > 20 ? ", …" : "")}." : "There is none at all.")}");
        try { return _files[path] = await Task.Run(() => _sessions.SessionFor(path, Settings.ProjectPassword, cancel), cancel); }
        catch (PasswordException)
        {
            throw new ScriptMistake(Settings.ProjectPassword is { Length: > 0 } ? $"The password in KNX_PROJECT_PASSWORD is not that of {name}."
                : $"{name} has a password. The user can open it in the program, and let you in there. Or they give the password in the environment variable KNX_PROJECT_PASSWORD of this program. Do not ask them for it.");
        }
    }

    private async Task<OpenProject> Enter(string session, OpenProject? of, TimeSpan patience, CancellationToken cancel)
    {
        if (Opened.GetValueOrDefault(session) is { } known)
        {
            if (!known.IsOver) return known;
            if (known is { Draft: not null, WhyOver: { } end }) _over[session] = end;
            // The session itself may have been begun again since then.
            Close(session);
        }
        if (_over.GetValueOrDefault(session) is { } why) throw new ScriptMistake(why);
        var project = await Join(session, of, patience, cancel);
        lock (_open) _open[session] = project;
        return project;
    }

    private void Close(string session)
    {
        lock (_open)
        {
            // Its proposals ask there what may be done.
            foreach (var key in _open.Keys.Where(k => k == session || SessionStore.SessionOf(k) == session).ToList()) if (_open.Remove(key, out var p)) p.Dispose();
        }
    }

    /// <summary>
    /// Goes into the only session that can be used here. There is no doubt then where the agent is going to work, and the
    /// others see it before it has done anything.
    /// </summary>
    public async Task Come()
    {
        if (_settings.Session is not { } session) return;
        try
        {
            try { await Get(session, TimeSpan.Zero, _left.Token); }
            catch (ScriptMistake) when (_keys.GetValueOrDefault(SessionStore.SessionOf(session) ?? session) is { IsCompleted: false } asked)
            {
                // Somebody has to let it in first. No tool has to wait for that.
                await asked;
                await Get(session, TimeSpan.Zero, _left.Token);
            }
        }
        catch (OperationCanceledException) when (_left.IsCancellationRequested) { }
        // The first tool that needs the session says it to the agent.
        catch (Exception e) { Console.Error.WriteLine($"{session}: {e.Message}"); }
    }

    /// <summary>What people at the windows were asked for: the passwords of projects. No tool shows them to the agent.</summary>
    private readonly ConcurrentDictionary<string, Task<string>> _keys = new();
    private readonly CancellationTokenSource _left = new();

    /// <param name="of">For a draft: the project itself, which has the same password.</param>
    private async Task<OpenProject> Join(string session, OpenProject? of, TimeSpan patience, CancellationToken cancel)
    {
        string?[] known = [null, of?.Password, _keys.GetValueOrDefault(session) is { IsCompletedSuccessfully: true } given ? given.Result : null, Settings.ProjectPassword];
        foreach (var password in known.Where((p, i) => i == 0 || p is { Length: > 0 }).Distinct())
            try { return await Task.Run(() => Join(session, of, password, cancel), cancel); }
            catch (PasswordException) { }
        var key = await KeyOf(session, patience, cancel);
        try { return await Task.Run(() => Join(session, of, key, cancel), cancel); }
        catch (PasswordException) { throw new ScriptMistake($"The password of {session} has just changed. Try it again."); }
    }

    /// <summary>Asks those at a window of a session whether the agent may come in, and waits some time for the answer.</summary>
    private async Task<string> KeyOf(string session, TimeSpan patience, CancellationToken cancel)
    {
        if (_keys.GetValueOrDefault(session) is not { IsCompleted: false } asked) asked = _keys[session] = Task.Run(() => SessionClient.Knock(_sessions, session, Person, _settings.Invitation, _left.Token), cancel);
        if (await Task.WhenAny(asked, Task.Delay(patience, cancel)) != asked)
        {
            cancel.ThrowIfCancellationRequested();
            throw new ScriptMistake($"The project of {session} has a password. The user is asked in the window of the program whether you may come in, and has not answered yet. Tell them, and try it again when they have answered.");
        }
        try { return await asked; }
        catch (IOException e) { throw new ScriptMistake($"The project of {session} has a password. {e.Message}"); }
    }

    private OpenProject Join(string session, OpenProject? of, string? password, CancellationToken cancel)
    {
        if (of != null && Computer == null && _sessions.Drafts(of.Session!).All(d => d.Name != session)) throw new ScriptMistake($"There is no draft or proposal {session}, or it is over.");
        try { return OpenProject.Join(_sessions, session, Person, password, Library, _settings.Command == "mcp" ? "agent" : "script", _settings.Invitation, of, () => Products, cancel); }
        catch (SessionOverException)
        {
            throw new ScriptMistake(Computer is { } there && of == null ? $"There is no session {session[..^(there.Length + 1)]} on {there}. SixSeven --sessions {there} shows those that there are." : $"The session {session} has ended.");
        }
    }

    /// <summary>A new project, in a session of its own in the background. It has no file before it is saved.</summary>
    public async Task<OpenProject> Create(string project, string style, string backbone, string? line, CancellationToken cancel)
    {
        if (_settings.Session is { } only) throw new ScriptMistake($"Only the session {only} can be used here, so there can be no new project.");
        var master = Master ?? throw new ScriptMistake("There are no master data of KNX yet, and a project cannot be made without them. Read any product file (.knxprod) with products first: it has them.");
        return await Get(await Task.Run(() => _sessions.SessionForNew(project, master, style, backbone, line, cancel), cancel), cancel);
    }

    public async ValueTask DisposeAsync()
    {
        await _left.CancelAsync();
        // Whoever is on the way into a session turns back now, or is there. Later nobody would take them out again.
        if (await _gate.WaitAsync(TimeSpan.FromSeconds(5))) _gate.Release();
        // What a device has got must still be noted in its project.
        await Jobs.DisposeAsync();
        // An app may be open yet in a proposal, and nobody will say any more that it is done.
        await Task.WhenAny(Task.WhenAll(Opened.Values.Select(p => p.Leave())), Task.Delay(TimeSpan.FromSeconds(5)));
        foreach (var key in Opened.Keys) Close(key);
        if (_own.IsValueCreated) try { Directory.Delete(_own.Value.Folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
