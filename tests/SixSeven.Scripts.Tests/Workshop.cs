using System.Diagnostics;
using ModelContextProtocol.Protocol;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Tests;
using SixSeven.Sdk.Tests;

namespace SixSeven.Scripts.Tests;

/// <summary>A folder with a project in it, and what the program says about it.</summary>
internal sealed class Workshop : IDisposable
{
    private readonly List<SessionServer> _servers = [];
    public string Folder { get; } = Directory.CreateTempSubdirectory("six-scripts-").FullName;
    public string Project => PathOf("house.knxproj");
    public string PathOf(string name) => Path.GetFullPath(name, Folder);

    /// <param name="isEmpty">There is no project in the folder yet.</param>
    public Workshop(string? password = null, bool isEmpty = false)
    {
        Sessions = Store("sessions");
        if (isEmpty) return;
        var model = Desk.Open();
        using var file = model.File;
        file.Password = password;
        // The types that were added to the sample are in a file that no program changes, so it would not be saved.
        var master = new MemoryStream();
        file.Master.Document!.Save(master);
        file.Archive.Write("knx_master.xml", master.ToArray());
        file.Save(Project);
    }

    public void Dispose()
    {
        lock (_servers) foreach (var s in _servers) s.Dispose();
        TestFolder.Delete(Folder);
    }

    // ------------------------------------------------------------ sessions

    /// <summary>The sessions that the windows and agents of a test come to.</summary>
    public SessionStore Sessions { get; }

    public SessionStore Store(string folder)
    {
        SessionStore store = null!;
        return store = new(PathOf(folder)) { Starter = name => Serve(store, name) };
    }

    /// <summary>How often a session or a draft was started.</summary>
    public int Starts { get { lock (_servers) return _servers.Count; } }

    /// <summary>What is a process of its own in the program runs in this one.</summary>
    public void Serve(SessionStore store, string name) { lock (_servers) if (!store.IsRunning(name)) _servers.Add(new(store, name)); }

    public SessionServer Server(string name) { lock (_servers) return _servers.Last(s => s.Name == name); }

    /// <summary>The process of a session ends, as when the computer is turned off.</summary>
    public void Stop(string name)
    {
        lock (_servers) foreach (var s in _servers.Where(s => s.Name == name)) s.Dispose();
        Assert.False(Sessions.IsRunning(name));
    }

    // ------------------------------------------------------------ the program

    /// <summary>Runs the program with a command line.</summary>
    public (int Code, string Out, string Errors) Run(params string[] args)
    {
        var (to, errors) = (new StringWriter(), new StringWriter());
        try { return (Program.Run(Settings.Read(["run", .. args, "--scripts", PathOf("scripts")]), to, errors, CancellationToken.None, Serve).GetAwaiter().GetResult(), to.ToString(), errors.ToString()); }
        catch (UsageException e) { return (2, "", e.Message); }
    }

    /// <summary>What a script says about a project, without changing it.</summary>
    public string? Ask(string project, string code)
    {
        using var p = OpenProject.Open(PathOf(project));
        var r = p.Run(new(code)).GetAwaiter().GetResult();
        Assert.True(r.IsOk, $"{r.Error}");
        return r.Value;
    }

    public string Script(string name, string code) { File.WriteAllText(PathOf(name), code); return PathOf(name); }

    public Task<Agent> Agent(params string[] args) => Agent(null, args);

    /// <param name="client">What the program of the agent calls itself.</param>
    public Task<Agent> Agent(Implementation? client, params string[] args) => Agent(client, null, args);

    /// <param name="version">The version of the protocol that it speaks.</param>
    public Task<Agent> Agent(Implementation? client, string? version, string[] args) => Tests.Agent.Start([.. Own, .. args], Serve, client, version);

    /// <summary>With these the program stays in this folder. Without them it would see the sessions of whoever runs the tests, and write into their journal.</summary>
    public string[] Own => ["--folder", Folder, "--scripts", PathOf("scripts"), "--sessions-in", PathOf("sessions"), "--catalog", PathOf("catalog"), "--journal", PathOf("journal")];

    /// <summary>What was written down of the work on the bus.</summary>
    public string Journal => Directory.Exists(PathOf("journal")) ? string.Concat(Directory.GetFiles(PathOf("journal")).Select(File.ReadAllText)) : "";
}

/// <summary>A project that is open in the session "house". Anna sits at a window there, and invites agents.</summary>
internal sealed class House : IDisposable
{
    public const string Name = "house";
    private readonly List<SessionClient> _windows = [];

    public House(string? password = null)
    {
        Shop = new(password);
        Shop.Serve(Shop.Sessions, Name);
        Anna = Add(SessionClient.Begin(Shop.Sessions, Name, KnxProject.Open(Shop.Project, password), "Anna", "window", _ => { }));
    }

    public void Dispose()
    {
        foreach (var w in _windows) w.Dispose();
        Shop.Dispose();
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    public Workshop Shop { get; }
    /// <summary>The window of the user.</summary>
    public SessionClient Anna { get; }
    private SessionClient Add(SessionClient window) { _windows.Add(window); return window; }

    /// <summary>Somebody else comes to a window.</summary>
    public SessionClient Window(string person, string? password = null) => Add(SessionClient.Attach(Shop.Sessions, Name, person, "window", _ => { }, password));

    /// <summary>
    /// An agent with an invitation. It is called "Claude (Anna)", and Anna sees it in the session already. Where the project has
    /// a password, somebody has to let it in first: such a test uses <see cref="Enter"/>.
    /// </summary>
    /// <param name="by">Who invites it, when that is not Anna.</param>
    public async Task<Agent> Invite(AgentLevel level, SessionClient? by = null)
    {
        foreach (var w in _windows) w.Pump();
        var known = Anna.Others.Select(p => p.Number).ToHashSet();
        var agent = await Enter((by ?? Anna).Invite(level));
        // It comes in beside its other work. On a busy computer the test, or the next agent, would be there before it.
        await Until(() => Anna.Others.Any(p => p.IsAgent && !known.Contains(p.Number)));
        return agent;
    }

    /// <summary>An agent comes with an invitation that it has already, or without one.</summary>
    public Task<Agent> Enter(string? invitation = null, string program = "claude") =>
        Shop.Agent(new() { Name = program, Version = "1" }, ["--session", Name, .. invitation == null ? Array.Empty<string>() : ["--invitation", invitation]]);

    /// <summary>Waits until the windows know something.</summary>
    public async Task Until(Func<bool> isIt)
    {
        for (var time = Stopwatch.StartNew(); ; await Task.Delay(5, Cancel))
        {
            foreach (var w in _windows) w.Pump();
            if (isIt()) return;
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(15), $"In the session: {string.Join(", ", Anna.People)}\nQuestions: {string.Join(", ", Anna.Questions)}\nDrafts: {string.Join(", ", Anna.Drafts)}");
        }
    }

    public Person Of(string name) => Anna.People.Single(p => p.Name == name);
    public string Others => string.Join(", ", Anna.Others.Select(p => p.Name).Order(StringComparer.Ordinal));

    /// <summary>Somebody sets what an agent may do, and it holds.</summary>
    public async Task Give(string agent, AgentLevel level, SessionClient? by = null)
    {
        await Until(() => Anna.People.Any(p => p.Name == agent));
        (by ?? Anna).Allow(Of(agent), level);
        await Until(() => Of(agent).Level == level);
    }

    // ------------------------------------------------------------ the bus

    /// <summary>Connects the session. Agents know it as "Attic".</summary>
    public async Task Connect(VirtualInterface way, bool isBusMonitor = false, bool isTcp = false)
    {
        Anna.Bus.Open(new(BusKind.Tunnel, "Attic") { Host = "127.0.0.1", Port = isTcp ? way.TcpPort : way.Port, IsTcp = isTcp, IsBusMonitor = isBusMonitor });
        await Until(() => Anna.Bus.Info.IsOn);
    }

    public async Task Disconnect()
    {
        Anna.Bus.Close();
        await Until(() => Anna.Bus.Info.State == BusState.Off);
    }

    // ------------------------------------------------------------ questions

    /// <summary>What a window is asked now.</summary>
    public async Task<SessionQuestion> Question(SessionClient? at = null)
    {
        at ??= Anna;
        await Until(() => at.Questions.Count == 1);
        return at.Questions[0];
    }

    /// <summary>A question as the window shows it.</summary>
    public static string Text(SessionQuestion q) => $"{q.Deed}: {q.What} [{string.Join("; ", q.Parts)}]{(q.Note == null ? "" : $" ({q.Note})")}";

    /// <param name="question">How it has to begin.</param>
    public async Task<SessionQuestion> Answer(string question, bool isYes, bool isForAll = false, string words = "", SessionClient? by = null)
    {
        by ??= Anna;
        var q = await Question(by);
        Assert.StartsWith(question, Text(q), StringComparison.Ordinal);
        by.Answer(q, isYes, isForAll, words);
        await Until(() => by.Questions.All(o => o.Id != q.Id));
        return q;
    }
}
