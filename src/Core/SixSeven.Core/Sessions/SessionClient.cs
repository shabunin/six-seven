using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>One of the steps that were done to the project in a session.</summary>
/// <param name="Number">Which of all steps it is.</param>
/// <param name="Person">The number of who has done it.</param>
/// <param name="Description">What it was. It is empty for what the program notes by itself.</param>
public sealed record SessionStep(long Number, DateTime Time, string By, int Person, string Description)
{
    /// <summary>What it has changed here. That is not kept for ever.</summary>
    internal Func<Done>? Done { get; set; }
    internal History? History { get; init; }
    internal KnxProject? File { get; init; }
    /// <summary>What the one is called who looks at it.</summary>
    internal Func<string?>? Own { get; init; }
    /// <summary>It was done here, and has not arrived in the session yet.</summary>
    public bool IsWaiting => Number < 0;
    /// <summary>Whether it can be taken back, by whomever it was made.</summary>
    public bool CanTakeBack => Done != null && Description.Length > 0 && !IsWaiting && TakenBackBy == null;
    /// <summary>What it has done is still there: it was not taken back, and is not only the way back from another one.</summary>
    public bool IsStanding => Description.Length > 0 && TakenBackBy == null && Done?.Invoke().IsWork != false;
    /// <summary>Who has taken it back, or null when it stands.</summary>
    public string? TakenBackBy => Done is { } d && History?.TakenBackBy(d().Number) is { } by ? by == Meeting.You ? Own?.Invoke() ?? by : by : null;

    /// <summary>What it was about, and what has changed. Nothing when that is not kept any more.</summary>
    /// <param name="more">How many things there are that are not told, for there are too many.</param>
    public IReadOnlyList<StepThing> Report(out int more)
    {
        more = 0;
        return Done is { } d && File != null ? StepReport.Of(File, d().Edits, out more) : [];
    }
}

/// <summary>There is another file already where the project was to be saved.</summary>
public sealed class FileIsThereException(string words) : IOException(words);

/// <summary>What has become of a project that was saved on the computer of its session.</summary>
/// <param name="Path">Its file there.</param>
/// <param name="Before">The copy of what was in the file before, when one was wanted and there was something.</param>
public sealed record SavedThere(string Path, string? Before);

/// <summary>
/// Somebody whom a session has let in, and who has not opened the project yet. To come so far may take long when the session is
/// on another computer, and can be done on any thread. All that follows belongs to the thread of the project.
/// </summary>
public sealed class SessionArrival : IDisposable
{
    private readonly Func<Action<Action>, SessionClient> _enter;
    private Line? _line;
    internal SessionArrival(Line line, Func<Action<Action>, SessionClient> enter) => (_line, _enter) = (line, enter);

    /// <summary>Opens the project of the session.</summary>
    /// <param name="post">Does something on the thread of the project, later.</param>
    /// <exception cref="PasswordException">The project has another password.</exception>
    public SessionClient Enter(Action<Action> post)
    {
        var client = _enter(post);
        _line = null;
        return client;
    }

    /// <summary>The place there is not kept for someone who does not come in.</summary>
    public void Dispose() { if (_line is { } line) SessionClient.Bye(line); _line = null; }
}

/// <summary>
/// A project that is open here and in a session at once. Everyone has a copy of it. What is done here is sent as soon as
/// it is complete, and nobody waits for that; what others do comes in between. When the line breaks the work goes on, and
/// all arrives when the session can be reached again. All of it belongs to the one thread that the project is used from.
/// </summary>
public sealed partial class SessionClient : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    /// <summary>So many of the last steps can be taken back.</summary>
    private const int MostDone = 10_000;
    /// <summary>How long it waits each time before it tries to reach the session again.</summary>
    private static readonly double[] Pauses = [0.2, 1, 2, 5];
    private const string Gone = "The session is unavailable.";

    /// <summary>Something that was done here, and that the session does not have yet.</summary>
    private sealed class Step(HistoryMove move, byte[] data)
    {
        public readonly HistoryMove Move = move;
        public readonly DateTime Time = DateTime.Now;
        public byte[] Data = data;
        /// <summary>An agent has loaded a device, and this notes what has become of it.</summary>
        public bool IsOfLoading { get; init; }
    }

    private readonly SessionStore _store;
    private readonly Action<Action> _post;
    private readonly string _token;
    private readonly int _number;
    private readonly bool _isAgent;
    private readonly Queue<(Line? Line, Message? Message)> _came = new();
    private readonly CancellationTokenSource _left = new();
    private readonly List<SessionStep> _steps = [];
    /// <summary>What the others have done: who, by which number there, and which number it has here.</summary>
    private readonly Dictionary<(int Person, int Number), int> _numbers = [];
    private readonly Dictionary<int, (int Person, int Number)> _names = [];

    private Line? _line;
    private ChangeFeed? _feed;
    private SessionSeal? _seal;
    private string? _password;
    /// <summary>In a draft: the project that it was made of, and all that was done until this one came.</summary>
    private readonly byte[]? _before;
    private readonly List<Entry> _first = [];
    private bool _knowsDrafts;
    /// <summary>What a draft is to be that was asked for here, or why there can be none.</summary>
    private (Draft? Draft, string? Why)? _made;

    /// <summary>How many of all steps are known here, without those that wait.</summary>
    private long _done;
    /// <summary>What was done here since then, one after the other.</summary>
    private readonly List<Step> _waiting = [];
    /// <summary>All that waits is on its way, and there was no answer yet.</summary>
    private bool _isOnWay;
    private int _turn;
    /// <summary>The session has so many steps, and those that are not known here are on their way.</summary>
    private long _until;
    /// <summary>With so many steps the project is what is in its file. The session tells that to whoever comes back.</summary>
    private long? _saved;
    /// <summary>The session has asked to wait until then.</summary>
    private DateTime? _pause;
    /// <summary>What has met the work of others just now. It is told when all is in its place again.</summary>
    private List<HistoryNews>? _met;
    private readonly List<SameValues> _same = [];
    private bool _isLocking;

    private SessionClient(SessionStore store, string name, string ui, Line line, Action<Action> post, KnxProject? brought, Message welcome, string? password)
    {
        (_store, Name, _line, _post, Bus, _isAgent) = (store, name, line, post, new(), Person.IsAgentAt(ui));
        using var r = welcome.Open();
        (_number, _token) = (r.ReadInt32(), r.ReadString());
        var (lane, run) = (r.ReadInt32(), r.ReadInt64());
        (May, People) = (r.ReadLevel(), r.ReadPeople());
        var (isChanged, path) = (r.ReadBoolean(), r.ReadOptional());
        _started = r.ReadInt64();
        var (salt, project) = (r.ReadOptional(), r.ReadData());
        Computer = SessionStore.ComputerOf(name);
        File = brought ?? KnxProject.Open(new MemoryStream(project!, false), password);
        File.NoteHighest(r.ReadOptional());
        (_password, _seal) = (File.Password, SessionSeal.For(File.Password, salt));
        _done = r.ReadInt64();
        for (var n = r.ReadInt32(); n > 0; n--)
        {
            _first.Add(new(r.ReadData()!));
            try { Apply(_first[^1]); }
            catch (Exception e) when (IsUnfit(e)) { throw new InvalidDataException($"Session {name} cannot be opened: {e.Message}", e); }
        }
        if (r.ReadBoolean()) (Draft, _before) = (r.ReadDraft().On(Computer), project); else _first = [];
        Mark(isChanged, path);
        if (isChanged && brought == null) File.LookAtFile();
        File.Lane = (lane, SessionServer.Lanes);
        _feed = new(File);
        _feed.Changed += Keep;
        File.History.Closed += Later;
        File.History.Met += Meet;
        File.History.Forbids = () => Forbidden;
        File.History.IsNewSince = (of, name, since) => !_waiting.Exists(w => HasSet(w.Move.Done(), of, name)) && WhoHasSet(of, name) is { } last && last.Person != _number && last.Done!().Clock > since;
        File.PasswordChanged += Lock;
        File.Keys.Supply(Bus.Security);
        Bus.Use(line, run);
        _ = Task.Run(() => Read(line));
        Bus.Await(TimeSpan.FromSeconds(2));
        // It was begun by an older version of the program, which did not seal anything.
        if (File.Password != null && _seal == null) post(() => { if (IsOpen && _seal == null) Lock(); });
    }

    private readonly long _started;

    public KnxProject File { get; }
    /// <summary>The bus, which the session is connected to.</summary>
    public SessionBus Bus { get; }
    /// <summary>What it is called here. One on another computer has that computer in its name: "house@computer".</summary>
    public string Name { get; }
    /// <summary>The computer that the session is on, as ssh knows it. Null when it is this one.</summary>
    public string? Computer { get; }
    /// <summary>Where the project is saved, on the computer of the session. Null when it has no file yet.</summary>
    public string? FilePath { get; private set; }
    /// <summary>Notes whether the project is as in its file. That is no file here when the session is on another computer.</summary>
    private void Mark(bool isChanged, string? path)
    {
        FilePath = path;
        File.Mark(isChanged, Computer == null ? path : null);
        File.PlaceElsewhere = Computer == null || path == null ? null : $"{path} on {Computer}";
    }
    public DateTime Started => new(_started);
    /// <summary>Whether the project here belongs to the session. The line to it may be broken for a while.</summary>
    public bool IsOpen => _feed != null;
    /// <summary>Whether the session can be reached.</summary>
    public bool IsConnected => _line != null;
    /// <summary>Since when the session cannot be reached. It is tried again and again.</summary>
    public DateTime? Away { get; private set; }
    /// <summary>Why the other computer could not be reached the last time it was tried.</summary>
    public string? AwayBecause { get; private set; }
    /// <summary>How many steps that were done here have not arrived in the session yet.</summary>
    public int Waiting => _waiting.Count;
    /// <summary>Why the session does not take them, when it says so.</summary>
    public string? Trouble { get; private set; }
    /// <summary>What is missing in the session, when its log could not be read to the end.</summary>
    public string? Missing { get; private set; }
    /// <summary>How many of them had not arrived when the session was over for this one.</summary>
    public int Lost { get; private set; }
    /// <summary>All who are in the session, with this one.</summary>
    public IReadOnlyList<Person> People { get; private set; } = [];
    public IEnumerable<Person> Others => People.Where(p => p.Number != _number);
    public Person? Me => People.FirstOrDefault(p => p.Number == _number);
    /// <summary>What this one may do with the project. Somebody else in the session can change that.</summary>
    public Right Right => May.Project;
    /// <summary>The same with the bus. For a person that follows from the rest, see <see cref="ForbiddenOnBus"/>.</summary>
    public AgentLevel May { get; private set; } = AgentLevel.Full;
    /// <summary>Why nothing may be changed here; null when it may.</summary>
    public string? Forbidden => IsOpen ? Right switch { Right.Look => OnlyLooks, Right.Draft => OnlyDrafts, _ => null } : null;
    private const string OnlyLooks = "Read-only access to this session: the project cannot be changed.";
    /// <summary>What <see cref="Forbidden"/> says to somebody who can make a draft instead.</summary>
    public const string OnlyDrafts = "Drafts only: the project itself cannot be changed in this session.";
    /// <summary>Why something may not be done on the bus; null when it may. An agent may have to ask first all the same.</summary>
    public string? ForbiddenOnBus(BusDeed deed) => !IsOpen ? null : _isAgent && Draft == null ? May.Bus == BusRight.None ? Rights.NoBus : null : Rights.OnBus(Right, deed, Draft != null);
    /// <summary>Whether this one may say what others may do, and decide on what agents want.</summary>
    public bool CanAllow => Right == Right.Work && !_isAgent;
    /// <summary>What agents want to do on the bus, and somebody has to say whether they may. Everybody sees them, and <see cref="IsAsked(SessionQuestion)"/> tells who is asked.</summary>
    public IReadOnlyList<SessionQuestion> Questions { get; private set; } = [];
    /// <summary>What was done in the session, by all. When it is very much, those who come later do not know the first of it.</summary>
    public IReadOnlyList<SessionStep> Steps => _steps;
    /// <summary>The first of all that was done is not among the <see cref="Steps"/> any more, for it was too much.</summary>
    public bool IsCut => _steps.Count == 0 ? _done > 0 : _steps[0].Number > 0;
    /// <summary>What was done here and has not arrived in the session yet.</summary>
    public IReadOnlyList<SessionStep> Pending => [.. _waiting.Select(s => new SessionStep(-1, s.Time, Me?.Name ?? "", _number, s.Move.Description) { Own = () => Me?.Name, Done = s.Move.Done, History = File.History, File = File })];
    /// <summary>The number of this one among the people.</summary>
    public int Number => _number;
    /// <summary>What this is a draft of, and how far it is. Null when it is the project itself.</summary>
    public Draft? Draft { get; private set; }
    /// <summary>The drafts of this project that are not over.</summary>
    public IReadOnlyList<Draft> Drafts { get; private set; } = [];
    /// <summary>What has become of the last ones that are over.</summary>
    public IReadOnlyList<Draft> FormerDrafts { get; private set; } = [];

    /// <summary>Raised when the session has not done something that was wanted here: why. What was changed in the project is as it was before then.</summary>
    public event Action<string>? Refused;
    /// <summary>Raised when someone else has done something.</summary>
    public event Action<SessionStep>? Changed;
    /// <summary>Raised when someone else has saved the project: who, and where.</summary>
    public event Action<string, string>? Saved;
    public event Action? PeopleChanged;
    /// <summary>Raised when somebody has changed what this one may do.</summary>
    public event Action? RightChanged;
    /// <summary>Raised when an agent asks something, and when nobody has to answer any more.</summary>
    public event Action? QuestionsChanged;
    /// <summary>Raised when drafts have begun, are ready or are over: which. In a draft it is raised for the draft itself.</summary>
    public event Action<IReadOnlyList<Draft>>? DraftsChanged;
    /// <summary>Raised when something that was done here has become something else, or nothing, since others have worked on the same.</summary>
    public event Action<HistoryNews>? Met;
    /// <summary>Raised when somebody else has set the same values at the same moment.</summary>
    public event Action<SameValues>? Crossed;
    /// <summary>Raised when the line is broken or is there again, and when something begins to wait or nothing waits any more.</summary>
    public event Action? StateChanged;
    /// <summary>Raised when the session has ended, or cannot be come back to: why. The project stays open here.</summary>
    public event Action<string>? Ended;

    // ------------------------------------------------------------ coming and going

    /// <summary>Gives an open project to a session that has none yet. Its process is started, unless it runs.</summary>
    /// <param name="post">Does something on the thread of the project, later.</param>
    public static SessionClient Begin(SessionStore store, string name, KnxProject file, string person, string ui, Action<Action> post)
    {
        using var arrival = Bring(store, name, file, person, ui)(default);
        return arrival.Enter(post);
    }

    /// <summary>The same in two parts: this one is done with the project, and what comes back on any thread.</summary>
    public static Func<CancellationToken, SessionArrival> Bring(SessionStore store, string name, KnxProject file, string person, string ui)
    {
        var hello = Bringing(file, person, ui, null, null, SessionStore.ComputerOf(name) != null);
        return cancel => Come(store.Begin(name, cancel), store, name, ui, file, hello, null, cancel);
    }

    /// <summary>Brings a project to a session, or a copy of it to a draft.</summary>
    /// <param name="pass">What the one who makes a draft is known by in its session.</param>
    /// <param name="isFar">The session is on another computer. The file of the project is not there.</param>
    private static Message Bringing(KnxProject file, string person, string ui, Draft? draft, string? pass, bool isFar)
    {
        var project = new MemoryStream();
        file.Archive.Save(project, CompressionLevel.Fastest);
        return Message.Of(Say.Begin, w =>
        {
            w.Write(Message.Version);
            w.Write(person);
            w.Write(ui);
            w.WriteOptional(pass);
            w.Write(file.Name);
            w.WriteOptional(draft == null && !isFar ? file.Path : null);
            w.Write(draft == null && (file.IsChanged || isFar));
            w.Write(file.Highest());
            w.WriteOptional(file.Password == null ? null : SessionSeal.NewSalt());
            w.WriteData(project.ToArray());
            w.Write(draft != null);
            if (draft != null) w.WriteDraft(draft.On(null));
        });
    }

    /// <summary>Goes into a session. One that was interrupted goes on then.</summary>
    /// <param name="pass">The invitation of an agent, as <see cref="Invite"/> gives it. For a draft it is the <see cref="Pass"/> of the same one in its session.</param>
    /// <exception cref="PasswordException">The project needs a password, or another one.</exception>
    /// <exception cref="SessionOverException">There is no such session.</exception>
    public static SessionClient Attach(SessionStore store, string name, string person, string ui, Action<Action> post, string? password = null, string? pass = null)
    {
        using var arrival = Come(store, name, person, ui, password, pass);
        return arrival.Enter(post);
    }

    /// <summary>By this one is known in the drafts of the session.</summary>
    public string Pass => _token;

    /// <summary>The first part of that, which can be done on any thread.</summary>
    /// <exception cref="PasswordException">The project needs a password.</exception>
    public static SessionArrival Come(SessionStore store, string name, string person, string ui, string? password = null, string? pass = null, CancellationToken cancel = default)
    {
        for (var left = 2; ; left--)
        {
            Line line;
            try { line = store.Reach(name, cancel); }
            // Who was never in it may have typed another name.
            catch (SessionOverException) when (SessionStore.SessionOf(name) == null) { throw new SessionOverException($"Session {name} does not exist."); }
            try { return Come(line, store, name, ui, null, Message.Of(Say.Attach, w => { w.Write(Message.Version); w.Write(person); w.Write(ui); w.Write(password != null); w.WriteOptional(pass); }), password, cancel); }
            // Its process has ended just then, perhaps to make room for this version of the program. Another one is started now.
            catch (BrokenOffException) when (left > 0) { }
        }
    }

    private sealed class BrokenOffException(string why) : IOException(why);

    private static SessionArrival Come(Line line, SessionStore store, string name, string ui, KnxProject? brought, Message hello, string? password, CancellationToken cancel)
    {
        try
        {
            using var stop = cancel.Register(line.Dispose);
            line.Send(hello);
            var answer = line.Answer(Patience);
            cancel.ThrowIfCancellationRequested();
            return answer switch
            {
                { Kind: Say.Welcome } m => new(line, post => new(store, name, ui, line, post, brought, m, password)),
                { Kind: Say.No } m => throw new IOException(m.Open().ReadString()),
                { Kind: Say.Key } => throw new PasswordException(false),
                null when line.IsOver => throw new BrokenOffException($"Session {name} does not respond."),
                _ => throw new IOException($"Session {name} does not respond."),
            };
        }
        catch { Bye(line); throw; }
    }

    /// <summary>Leaves the session; it goes on without this one. What was done here arrives there first, if it can be reached.</summary>
    public void Dispose() => Leave(TimeSpan.FromSeconds(5));

    /// <param name="patience">How long it is waited for what was done here to arrive.</param>
    public void Leave(TimeSpan patience)
    {
        if (!IsOpen) return;
        Arrive(patience);
        var line = _line;
        if (Drop() && line != null) Bye(line);
    }

    internal static void Bye(Line line)
    {
        line.Send(Message.Of(Say.Leave));
        line.Finish();
    }

    /// <summary>Ends the session for all. The project stays open with everyone who has it. A draft is thrown away with that.</summary>
    /// <exception cref="NotAllowedException">Somebody else has to say that.</exception>
    /// <exception cref="IOException">It cannot be reached now.</exception>
    public void End()
    {
        if (!IsOpen) return;
        if (Draft == null && !CanAllow) throw new NotAllowedException("Ending the session requires full access to the project.");
        if (!Arrive() || _line is not { } line) throw new IOException($"{Gone} It can be ended after reconnection.");
        var done = Want(Say.End);
        // It says when it is over, so that nothing of it is there any more.
        for (var until = DateTime.UtcNow + Patience; Next(until, out var m) && m.Message is { Kind: not Say.Ended } other;)
        {
            if (other.Kind != Say.Result) continue;
            Hear(m.Line, other);
            if (done.IsFaulted) done.GetAwaiter().GetResult();
        }
        if (Drop()) line.Finish();
    }

    private bool Drop()
    {
        if (_feed == null) return false;
        _left.Cancel();
        _feed.Stop();
        File.History.Closed -= Later;
        File.Keys.Leave(Bus.Security);
        // The project is one's own from now on.
        File.History.Forbids = null;
        File.History.IsNewSince = null;
        File.PasswordChanged -= Lock;
        // It may be back just now, and nobody has looked at that yet.
        lock (_came)
        {
            foreach (var (line, m) in _came) if (m is { Kind: Say.Back }) Bye(line!);
            _came.Clear();
        }
        (_feed, _line, Away, File.Lane, Lost, File.PlaceElsewhere) = (null, null, null, null, _waiting.Count, null);
        _waiting.Clear();
        NotWritten(new IOException("The session has ended. The project was not saved."));
        NotDone(new IOException("The session has ended."));
        _seal?.Dispose();
        (People, Questions, May, Drafts, FormerDrafts, Apps) = ([], [], AgentLevel.Full, [], [], []);
        Bus.End();
        return true;
    }

    private void Lose(string why)
    {
        var line = _line;
        if (!Drop()) return;
        line?.Dispose();
        // Its own process does that for those who are on its computer.
        if (Computer != null) _store.Disinvite(Name);
        Ended?.Invoke(why);
    }

    // ------------------------------------------------------------ the line

    /// <returns>False when nobody is interested any more.</returns>
    private bool Put(Line? line, Message? m)
    {
        lock (_came)
        {
            if (_left.IsCancellationRequested) return false;
            _came.Enqueue((line, m));
            Monitor.Pulse(_came);
        }
        _post(Pump);
        return true;
    }

    /// <summary>For tests: the line breaks.</summary>
    internal void Cut() => _line?.Dispose();
    /// <summary>For tests: a program that does not know what one may do here.</summary>
    internal void ForgetRight() => May = AgentLevel.Full;
    /// <summary>For tests: what is done here takes long to arrive, and all that others do in the meantime is there before it.</summary>
    internal bool IsSlow { get; set { field = value; Send(); } }

    private async Task Read(Line line)
    {
        Message? m;
        do
        {
            m = await line.Read();
            // The bus does not wait until somebody here has time.
            if (m is { Kind: >= Say.BusOpen }) Bus.Hear(m); else if (m is { Kind: Say.AppDo }) PutToDo(line, m); else Put(line, m);
        } while (m != null);
        Bus.Over();
    }

    /// <summary>The line is broken. Whoever works here goes on, and it is tried to come back.</summary>
    private void Break()
    {
        _line!.Dispose();
        (_line, _isOnWay, _until, _pause, Trouble, Away, AwayBecause) = (null, false, 0, null, null, DateTime.Now, null);
        NotWritten(new IOException("Connection to the session lost while saving. Save again after reconnection."));
        NotDone(new IOException($"{Gone} It is unknown whether the action was completed."));
        Bus.End(Gone);
        if (Questions.Count > 0) { Questions = []; QuestionsChanged?.Invoke(); }
        // The session has closed those of this window by now.
        if (Apps.Count > 0) { Apps = []; AppsChanged?.Invoke(); }
        var done = _done;
        _ = Task.Run(() => ComeBack(done));
        StateChanged?.Invoke();
    }

    private async Task ComeBack(long done)
    {
        var pauses = Computer == null ? Pauses : _store.Pauses;
        for (var n = 0; !_left.IsCancellationRequested; n++)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(pauses[Math.Min(n, pauses.Length - 1)]), _left.Token);
                var line = _store.Reach(Name, _left.Token);
                line.Send(Message.Of(Say.Return, w => { w.Write(Message.Version); w.Write(_token); w.Write(_started); w.Write(done); }));
                var answer = line.Answer(Patience);
                if (answer is { Kind: Say.Back } && !_left.IsCancellationRequested)
                {
                    using (var r = answer.Open()) Bus.Use(line, r.ReadInt64());
                    if (Put(line, answer)) await Read(line); else Bye(line);
                    return;
                }
                line.Dispose();
                if (answer is { Kind: Say.No }) { Put(null, answer); return; }
            }
            catch (OperationCanceledException) { return; }
            catch (SessionOverException e) { Put(null, Message.Of(Say.No, w => w.Write(e.Message))); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                // On this computer there is nothing that the user could do about it.
                if (Computer != null) _post(() => { if (Away != null && AwayBecause != e.Message) { AwayBecause = e.Message; StateChanged?.Invoke(); } });
            }
        }
    }

    // ------------------------------------------------------------ what comes

    /// <summary>The next message, which is waited for.</summary>
    /// <returns>False when none has come until then.</returns>
    private bool Next(DateTime until, out (Line? Line, Message? Message) next)
    {
        lock (_came)
        {
            while (!_came.TryDequeue(out next))
                if (until - DateTime.UtcNow is var left && (left <= TimeSpan.Zero || !Monitor.Wait(_came, left))) return false;
            return true;
        }
    }

    /// <summary>What came while something was half done has waited.</summary>
    private void Later() { lock (_came) if (_came.Count == 0) return; _post(Pump); }

    /// <summary>Takes in what the others have done, when nothing is half done here.</summary>
    public void Pump()
    {
        DoWhatIsToDo();
        while (IsOpen && File.History.Current == null)
        {
            (Line? Line, Message? Message) next;
            lock (_came) if (!_came.TryDequeue(out next)) return;
            Hear(next.Line, next.Message);
        }
    }

    private void Hear(Line? line, Message? m)
    {
        if (line == null) { Lose(m!.Open().ReadString()); return; }
        if (m is { Kind: Say.Back }) (_line, Away) = (line, null);
        // It is of a line that was given up.
        if (line != _line) return;
        if (m == null) { Break(); return; }
        using var r = m.Open();
        switch (m.Kind)
        {
            case Say.Back:
                r.ReadInt64();
                var (isChanged, file) = (r.ReadBoolean(), r.ReadOptional());
                Mark(isChanged || _waiting.Count > 0, file);
                // What was sent before may have arrived all the same, and then that comes now.
                _until = r.ReadInt64();
                _saved = isChanged ? null : _until;
                WasSaved();
                if (_selected.Count + _where.Length > 0) line.Send(Looking);
                Send();
                StateChanged?.Invoke();
                break;
            case Say.Done: Arrived(r.ReadInt32()); break;
            case Say.Late:
                if (r.ReadInt32() == _turn) _isOnWay = false;
                _until = Math.Max(_until, r.ReadInt64());
                Send();
                break;
            case Say.Wait:
                (_isOnWay, _until, Trouble, _pause) = (false, 0, r.ReadString(), DateTime.UtcNow.AddSeconds(3));
                Task.Delay(TimeSpan.FromSeconds(3), _left.Token).ContinueWith(_ => _post(Resume), TaskContinuationOptions.OnlyOnRanToCompletion);
                StateChanged?.Invoke();
                break;
            case Say.Missing:
                var there = Computer == null ? "" : $" on {Computer}";
                Missing = $"The log of session {Name} is damaged. Changes after {new DateTime(r.ReadInt64(), DateTimeKind.Utc).ToLocalTime():g} are lost. Damaged log: {r.ReadString()}{there}." +
                    (r.ReadOptional() is { } newer ? $" {newer}{there} was saved later and contains more changes than the session." : "");
                StateChanged?.Invoke();
                break;
            case Say.Came:
                var all = new List<Entry> { new(m.Data) };
                // All that has come already is taken in at once.
                lock (_came) while (_came.TryPeek(out var next) && next.Line == line && next.Message is { Kind: Say.Came } more) { _came.Dequeue(); all.Add(new(more.Data)); }
                TakeIn(all);
                break;
            case Say.Refused: if (r.ReadInt32() == _turn) TurnBack(r.ReadString()); break;
            case Say.Result:
                if (!_wanted.Remove(r.ReadInt32(), out var wanted)) break;
                if (r.ReadOptional() is not { } no) wanted?.TrySetResult(r.ReadOptional());
                else if (wanted != null) wanted.TrySetException(new NotAllowedException(no));
                else Refused?.Invoke(no);
                break;
            case Say.People:
                People = r.ReadPeople();
                var isOther = Me is { } me && me.May != May;
                if (isOther) May = Me!.May;
                Obey();
                if (isOther) RightChanged?.Invoke();
                PeopleChanged?.Invoke();
                break;
            case Say.Question: Questions = [.. Questions, r.ReadQuestion()]; QuestionsChanged?.Invoke(); break;
            case Say.Answered:
                var id = r.ReadInt32();
                if (Questions.All(q => q.Id != id)) break;
                Questions = [.. Questions.Where(q => q.Id != id)];
                QuestionsChanged?.Invoke();
                break;
            case Say.Apps:
                var apps = System.Text.Json.JsonSerializer.Deserialize<List<AgentApp>>(r.ReadString()) ?? [];
                if (apps.Count == 0 && Apps.Count == 0) break;
                Apps = apps;
                AppsChanged?.Invoke();
                break;

            case Say.MayDraft: _made = r.ReadOptional() is { } not ? (null, not) : (r.ReadDraft().On(Computer), null); break;
            case Say.DraftIs:
                Draft = r.ReadDraft().On(Computer);
                DraftsChanged?.Invoke([Draft]);
                break;
            case Say.Drafts:
                var drafts = new List<Draft>();
                for (var n = r.ReadInt32(); n > 0; n--) drafts.Add(r.ReadDraft().On(Computer));
                var known = Drafts.Concat(FormerDrafts).ToHashSet();
                (Drafts, FormerDrafts) = ([.. drafts.Where(d => !d.IsOver)], [.. drafts.Where(d => d.IsOver)]);
                // What was over before this one came is no news.
                var changed = drafts.Where(d => !known.Contains(d) && (_knowsDrafts || !d.IsOver)).ToList();
                _knowsDrafts = true;
                if (changed.Count > 0) DraftsChanged?.Invoke(changed);
                break;
            case Say.Saved:
                var (who, path, number) = (r.ReadString(), r.ReadString(), r.ReadInt64());
                Mark(number != _done || _waiting.Count > 0, path);
                File.NoteSaved();
                Saved?.Invoke(who, path);
                break;
            case Say.Written:
                var written = r.ReadString();
                Mark(r.ReadInt64() != _done || _waiting.Count > 0, written);
                File.NoteSaved();
                var before = r.ReadOptional();
                if (_writing.TryDequeue(out var saver)) saver.TrySetResult(new(written, before));
                break;
            case Say.NotWritten: if (_writing.TryDequeue(out var other)) other.TrySetException(r.ReadBoolean() ? new FileIsThereException(r.ReadString()) : new IOException(r.ReadString())); break;
            // Two have saved at once, and what is in the file now may be the older one.
            case Say.Save: if (File.Path is { } own) Save(own); break;
            case Say.No: Lose(r.ReadString()); break;
            case Say.Ended: Lose(r.ReadString()); break;
        }
    }

    /// <summary>Whether a step cannot be done in this copy. The session does not know whether one fits to the project, and cannot look into a sealed one. What cannot be read is an IOException.</summary>
    private static bool IsUnfit(Exception e) => e is IOException or InvalidDataException or FormatException or OverflowException or ArgumentException or InvalidOperationException or XmlException;

    /// <summary>The others have done something. What waits here is turned back for a moment, and done once more on top of that.</summary>
    private void TakeIn(List<Entry> all)
    {
        var news = new List<SessionStep>();
        var hasWaited = _waiting.Count > 0;
        var met = _met = [];
        _same.Clear();
        try
        {
            using var keys = File.Keys.Hold();
            if (_waiting.Count > 0) _feed!.Unseen(() => { for (var i = _waiting.Count - 1; i >= 0; i--) _waiting[i].Move.Back(); });
            // What was done here comes back also when a step of the others cannot be taken in. It stays in the copy that is left.
            try { foreach (var e in all) { _feed!.Unseen(() => Apply(e)); news.Add(_steps[^1]); WasSaved(); } }
            finally { DoAgain(); }
        }
        catch (Exception e) when (IsUnfit(e))
        {
            // The steps before that one may have left nothing of what was done here. That is told as always.
            foreach (var one in met.ToList()) Met?.Invoke(one);
            Lose($"The local project no longer matches the session: {e.Message}");
            return;
        }
        finally { _met = null; }
        // The others were faster than what was on its way, so it is sent anew.
        _isOnWay = false;
        Send();
        foreach (var step in news) Changed?.Invoke(step);
        foreach (var one in met) Met?.Invoke(one);
        foreach (var one in _same.ToList()) Crossed?.Invoke(one);
        if (hasWaited && _waiting.Count == 0) StateChanged?.Invoke();
    }

    /// <summary>Somebody has saved the project while this one was away. That counts as soon as all is here that was done until then.</summary>
    private void WasSaved()
    {
        if (_done != _saved) return;
        _saved = null;
        Mark(_waiting.Count > 0, FilePath);
        File.NoteSaved();
    }

    private Batch Open(Entry e) => Batch.Of(e.Kind == EntryKind.Step ? e.Contents.ToArray() : (_seal ?? throw new InvalidDataException("A step is encrypted, but the project has no password.")).Open(e.Contents));

    /// <summary>Does here what somebody has done in the session.</summary>
    private void Apply(Entry e)
    {
        var step = new SessionStep(_done++, e.Time.ToLocalTime(), e.By, e.Person, "") { Own = () => Me?.Name, History = File.History, File = File };
        if (e.Kind == EntryKind.Lock) TakeLock(e);
        else
        {
            var batch = Open(e);
            var done = batch.Apply(File, e.By);
            if (batch.Number > 0) (_numbers[(e.Person, batch.Number)], _names[done.Number]) = (done.Number, (e.Person, batch.Number));
            var words = batch.Again.Select(n => (n, false)).Concat(batch.Back.Select(n => (n, true)));
            done = done with { IsWork = batch.IsWork, Taken = File.History.Meeting!.Note(done.Number, batch.IsWork, [.. words.Select(w => (Here(w.n), w.Item2)).Where(w => w.Item1 > 0)], e.By) };
            step = step with { Description = batch.Description, Done = () => done };
            // Whoever has done it did not know what was here.
            _same.AddRange(Cross(done.Edits.OfType<ValueEdit>().Where(v => v.IsOver).Select(v => (v.Of, v.Name)), () => done, e));
        }
        Add(step);
    }

    /// <summary>Finds what is to be told of values that somebody else has set at the same moment.</summary>
    /// <param name="keys">Those that took the place of other ones.</param>
    /// <param name="done">What has set them.</param>
    /// <param name="by">Who has done that, when it was not done here.</param>
    private IEnumerable<SameValues> Cross(IEnumerable<(XElement Of, XName Name)> keys, Func<Done> done, Entry? by = null)
    {
        foreach (var all in keys.Distinct().Select(k => (Key: k, Before: WhoHasSet(k.Of, k.Name))).GroupBy(k => k.Before?.Person).ToList())
        {
            if (by != null && (all.Key != _number || by.Person == _number)) continue;
            if (SameValues.Of(File, by?.By ?? all.First().Before?.By ?? "Somebody", by == null, done, all.Select(k => k.Key)) is { } same) yield return same;
        }
    }

    /// <summary>The last step in the session that has set a value.</summary>
    private SessionStep? WhoHasSet(XElement of, XName name)
    {
        for (var i = _steps.Count - 1; i >= 0 && _steps[i].Done is { } done; i--) if (HasSet(done(), of, name)) return _steps[i];
        return null;
    }

    private bool HasSet(Done done, XElement of, XName name)
    {
        // A value that goes may take with it what it was written into, and that has been made anew since.
        bool IsIt(XElement e) => e == of || e.Document == null && e.Name == of.Name && File.History.Meeting!.At(e) == of;
        return done.Edits.Any(e => e is ValueEdit v && v.Name == name && IsIt(v.Of) || e is PartEdit { Part: XElement part } p && (p.HasCome ? of.AncestorsAndSelf().Contains(part) : IsIt(part)));
    }

    /// <summary>The step of somebody else that has deleted a thing. Null when it is still there, or when nobody else has done it.</summary>
    public SessionStep? WhoHasDeleted(string id)
    {
        if (File.Find(id) != null) return null;
        for (var i = _steps.Count - 1; i >= 0 && _steps[i].Done is { } done; i--)
            if (done().Edits.Any(e => e is PartEdit { HasCome: false, Part: XElement part } && ProjectParts.IsThing(part) && part.DescendantsAndSelf().Any(d => (string?)d.Attribute("Id") == id))) return _steps[i].Person == _number ? null : _steps[i];
        return null;
    }

    /// <summary>The number here of something that was done by somebody; 0 when it is not known.</summary>
    private int Here((int Person, int Number) name) => name.Person == _number ? name.Number : _numbers.GetValueOrDefault(name);

    /// <summary>Tells the others too what was taken back.</summary>
    private Batch Named(Batch batch, HistoryMove move)
    {
        var done = move.Done();
        // What was done here has the same number for all, and what an older version of the program has done has none.
        List<(int, int)> Names(IEnumerable<int> numbers) => [.. numbers.Select(n => _names.TryGetValue(n, out var other) ? other : (_number, n))];
        return batch with { Number = done.Number, IsWork = done.IsWork, Back = Names(done.Taken.Back), Again = Names(done.Taken.Again) };
    }

    private void Add(SessionStep step)
    {
        _steps.Add(step);
        if (_steps.Count > MostDone) _steps[^(MostDone + 1)].Done = null;
    }

    /// <summary>Takes back some of the steps, whoever has made them. What was built on them since stays. That is one step of the one who does it.</summary>
    /// <returns>False when nothing could be taken back. <see cref="Met"/> tells why, and also what has stayed otherwise.</returns>
    public bool TakeBack(IEnumerable<SessionStep> steps)
    {
        // One that is gone already counts again when that which had taken it back is among them. Then it goes too.
        var all = steps.Where(s => s.Done != null && s.Description.Length > 0 && !s.IsWaiting).OrderByDescending(s => s.Number).ToList();
        var now = all.Where(s => s.CanTakeBack).ToList();
        if (now.Count == 0) return false;
        var what = now.Count == 1 ? $"Revert “{now[0].Description}” of {now[0].By}"
            : $"Revert {now.Count} steps{(now.Select(s => s.Person).Distinct().Count() == 1 ? $" of {now[0].By}" : "")}";
        return File.History.TakeBack(what, () => [.. all.Select(s => s.Done!())], () => _steps.Select(s => s.Done?.Invoke()).OfType<Done>());
    }

    private void DoAgain()
    {
        var all = _waiting.ToList();
        _waiting.Clear();
        var isGone = false;
        foreach (var s in all)
        {
            // It would only tell of something that is not there.
            if (s.Move.IsNote && isGone) continue;
            var over = File.History.Meeting!.Over;
            over.Clear();
            var batch = _feed!.Again(s.Move);
            if (over.Count > 0) _same.AddRange(Cross(over, s.Move.Done));
            isGone = batch.Edits.Count == 0;
            if (isGone) continue;
            s.Data = Named(batch, s.Move).ToBytes();
            _waiting.Add(s);
        }
    }

    private void Meet(HistoryNews news) { if (_met != null) _met.Add(news); else Met?.Invoke(news); }

    // ------------------------------------------------------------ what goes

    private void Keep(Batch batch, HistoryMove move)
    {
        // Something has changed the project without a step of its own, and it stays as it is. But what is in a device now has to be known.
        var isOfLoading = _isAgent && batch.IsOfLoading;
        if (Right != Right.Work && !isOfLoading) { using (File.Keys.Hold()) _feed!.Unseen(move.Back); return; }
        _waiting.Add(new(move, Named(batch, move).ToBytes()) { IsOfLoading = isOfLoading });
        Send();
        if (_waiting.Count == 1) StateChanged?.Invoke();
        // Somebody was typing while another one has set the same.
        if (move.Done().Edits.OfType<ValueEdit>().Where(v => v.IsOver).Select(v => (v.Of, v.Name)).ToList() is { Count: > 0 } over)
            foreach (var one in Cross(over, move.Done).ToList()) Crossed?.Invoke(one);
    }

    /// <summary>Sends all that waits, unless something is on its way already or the session has steps that are not known here yet.</summary>
    private void Send()
    {
        if (_line is not { } line || _isOnWay || _waiting.Count == 0 || _done < _until || _pause != null || _isLocking || IsSlow) return;
        (_isOnWay, _turn) = (true, _turn + 1);
        line.Send(Message.Of(Say.Submit, w =>
        {
            w.Write(_turn);
            w.Write(_done);
            w.Write(_waiting.Count);
            foreach (var s in _waiting)
            {
                w.Write((byte)(_seal == null ? EntryKind.Step : EntryKind.Sealed));
                w.WriteData(_seal == null ? s.Data : _seal.Close(s.Data));
            }
        }));
    }

    /// <summary>The session does not take the steps, for this one may not change the project any more. They are as if they had not been done.</summary>
    private void TurnBack(string why)
    {
        (_isOnWay, Trouble) = (false, null);
        using (File.Keys.Hold())
        {
            _feed!.Unseen(() => { for (var i = _waiting.Count - 1; i >= 0; i--) _waiting[i].Move.Back(); });
            if (_waiting.TrueForAll(w => w.IsOfLoading)) _waiting.Clear();
            else
            {
                _waiting.RemoveAll(w => !w.IsOfLoading);
                DoAgain();
                Send();
            }
        }
        Refused?.Invoke(why);
        StateChanged?.Invoke();
    }

    private void Resume()
    {
        if (_pause == null || _pause > DateTime.UtcNow.AddMilliseconds(20)) return;
        _pause = null;
        Send();
    }

    /// <summary>The session has the first of what waits.</summary>
    private void Arrived(int count)
    {
        var wasTrouble = Trouble != null;
        (_isOnWay, Trouble) = (false, null);
        if (_isLocking) { _done += count; _isLocking = false; return; }
        foreach (var s in _waiting.Take(count)) Add(new(_done++, s.Time, Me?.Name ?? "", _number, s.Move.Description) { Own = () => Me?.Name, Done = s.Move.Done, History = File.History, File = File });
        _waiting.RemoveRange(0, count);
        Send();
        Obey();
        if (_waiting.Count == 0 || wasTrouble) StateChanged?.Invoke();
    }

    /// <summary>Waits until all that was done here has arrived in the session.</summary>
    /// <returns>False when it has not in that time, or the session cannot be reached.</returns>
    public bool Arrive(TimeSpan? patience = null)
    {
        if (IsSlow) IsSlow = false;
        for (var until = DateTime.UtcNow + (patience ?? Patience); IsOpen && _waiting.Count > 0;)
        {
            // It may be long until the session is back or can write again, and nobody shall wait for that.
            Resume();
            if (File.History.Current != null || DateTime.UtcNow > until || Away < DateTime.Now.AddSeconds(-2) || Trouble != null && !_isOnWay) return false;
            lock (_came) if (_came.Count == 0) Monitor.Wait(_came, 50);
            Pump();
        }
        return IsOpen && _line != null;
    }

    /// <summary>Waits until all is here that was done in the session before that, by whomever.</summary>
    /// <exception cref="IOException">The session cannot be reached now.</exception>
    public void CatchUp() => Get(Want(Say.Sync));
    /// <summary>The same, where one can go on meanwhile.</summary>
    /// <exception cref="IOException">The session cannot be reached now.</exception>
    public Task CatchingUp() => Want(Say.Sync);

    /// <summary>Saves the project for all, in a file on this computer. When it does not belong here, this makes a copy.</summary>
    public void Save(string path)
    {
        // What it writes would be beside the session, where nobody sees it.
        if (_isAgent) throw new NotAllowedException("An agent does not write files itself. The session saves the project.");
        path = Path.GetFullPath(path);
        // A draft has no file, and that of a session on another computer is there, see SaveThere.
        if (Draft != null || Computer != null) { File.Archive.Save(path, false); return; }
        if (Right != Right.Work)
        {
            // A copy for oneself does not touch what the others have.
            if (File.Path is { } own && string.Equals(path, Path.GetFullPath(own), StringComparison.OrdinalIgnoreCase)) throw new NotAllowedException($"{Forbidden} A copy can be saved in another file.");
            File.Archive.Save(path, false);
            return;
        }
        if (IsOpen) File.Stamp();
        // What is saved while the session cannot be reached is in the file only. It counts as changed when the session is back.
        if (!Arrive()) { File.Save(path); return; }
        File.Archive.Save(path);
        Mark(false, path);
        File.NoteSaved();
        var data = System.IO.File.ReadAllBytes(path);
        _line!.Send(Message.Of(Say.Save, w => { w.Write(_done); w.Write(path); w.Write(File.Name); w.Write(File.Highest()); w.WriteData(data); }));
    }

    /// <summary>Those who wait until the project is in its file there. They are answered one after the other.</summary>
    private readonly Queue<TaskCompletionSource<SavedThere>> _writing = new();
    private void NotWritten(IOException why) { while (_writing.TryDequeue(out var one)) one.TrySetException(why); }

    /// <summary>
    /// Saves the project for all, in a file on the computer of the session. That one writes it, so one can go on meanwhile. What
    /// comes back is done when the file is there, on the thread of the project.
    /// </summary>
    /// <param name="path">Another file there, or the first one. Without a folder it goes into the home folder of the user.</param>
    /// <param name="isReplacing">Another file may be written over.</param>
    /// <param name="keepsBefore">A copy of what is in the file until now stays beside it.</param>
    /// <exception cref="NotAllowedException">This one may not change the project.</exception>
    /// <exception cref="FileIsThereException">There is another file already. It is told in what comes back, like all that goes wrong there.</exception>
    public Task<SavedThere> SavingThere(string? path = null, bool isReplacing = false, bool keepsBefore = false)
    {
        if (Draft != null) throw new InvalidOperationException("A draft has no file.");
        if (Right != Right.Work) throw new NotAllowedException(Forbidden!);
        if (IsOpen) File.Stamp();
        if (!Arrive() || _line is not { } line) throw new IOException($"{Gone} The project can be saved after reconnection.");
        var project = new MemoryStream();
        File.Archive.Save(project, CompressionLevel.Optimal);
        var done = new TaskCompletionSource<SavedThere>(TaskCreationOptions.RunContinuationsAsynchronously);
        _writing.Enqueue(done);
        line.Send(Message.Of(Say.Write, w => { w.Write(_done); w.WriteOptional(path); w.Write(isReplacing); w.Write(keepsBefore); w.Write(File.Name); w.Write(File.Highest()); w.WriteData(project.ToArray()); }));
        return done.Task;
    }

    /// <summary>The same, where nobody else takes in meanwhile what comes from the session.</summary>
    public SavedThere SaveThere(string? path = null, bool isReplacing = false, bool keepsBefore = false)
    {
        var done = SavingThere(path, isReplacing, keepsBefore);
        TakeInUntil(() => done.IsCompleted);
        return done.IsCompleted ? done.GetAwaiter().GetResult() : throw new IOException($"Session {Name} does not respond.");
    }

    /// <summary>Takes in what comes until something is so. It is waited for as long as anything goes over the line.</summary>
    private void TakeInUntil(Func<bool> isSo)
    {
        while (!isSo() && _line is { } line)
            if (Next(DateTime.UtcNow.AddSeconds(1), out var next)) Hear(next.Line, next.Message); else if (line.Quiet > Patience) return;
    }

    /// <summary>So many of the things that are selected are told to the others.</summary>
    public const int MostSelected = 200;

    /// <summary>Tells the others what is selected here.</summary>
    /// <param name="selected">The identifiers of all that is selected.</param>
    /// <param name="where">What that is, in words.</param>
    /// <param name="at">Where the others see that somebody is there. Without that it is at the first one.</param>
    public void Look(IReadOnlyList<string> selected, string where, string? at = null)
    {
        if (selected.Count > MostSelected) selected = [.. selected.Take(MostSelected)];
        at ??= selected.Count > 0 ? selected[0] : "";
        if (!IsOpen || _at == at && _where == where && _selected.SequenceEqual(selected)) return;
        (_selected, _where, _at) = (selected, where, at);
        _line?.Send(Looking);
    }
    /// <summary>The same for one thing.</summary>
    /// <param name="at">Empty when nothing is selected.</param>
    public void Look(string at, string where) => Look(at.Length == 0 ? [] : [at], where);
    private IReadOnlyList<string> _selected = [];
    private string _where = "", _at = "";
    private Message Looking => Message.Of(Say.Look, w => { w.Write(_at); w.Write(_where); w.WriteNames(_selected); });

    // ------------------------------------------------------------ what is asked for

    /// <summary>What was asked for here, and what is still to be heard of it. Null where nobody waits for that.</summary>
    private readonly Dictionary<int, TaskCompletionSource<string?>?> _wanted = [];
    private int _lastWanted;
    private void NotDone(IOException why) { foreach (var one in _wanted.Values.ToList()) one?.TrySetException(why); _wanted.Clear(); }

    /// <summary>Asks the session for something. The task is over when it was done there.</summary>
    /// <exception cref="IOException">The session cannot be reached now.</exception>
    private Task<string?> Want(Say kind, Action<BinaryWriter>? more = null)
    {
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Want(kind, more, done);
        return done.Task;
    }

    /// <summary>The same, where nobody waits for it. When it is not done, everybody here hears why, see <see cref="Refused"/>.</summary>
    private void Tell(Say kind, Action<BinaryWriter> more) => Want(kind, more, null);

    private void Want(Say kind, Action<BinaryWriter>? more, TaskCompletionSource<string?>? done)
    {
        if (_line is not { } line) throw new IOException(Gone);
        var id = ++_lastWanted;
        _wanted[id] = done;
        line.Send(Message.Of(kind, w => { w.Write(id); more?.Invoke(w); }));
    }

    /// <summary>The same, where nobody else takes in meanwhile what comes from the session.</summary>
    private string? Get(Task<string?> done)
    {
        TakeInUntil(() => done.IsCompleted);
        return done.IsCompleted ? done.GetAwaiter().GetResult() : throw new IOException($"Session {Name} does not respond.");
    }

    // ------------------------------------------------------------ what one may do

    /// <summary>Why this one cannot say of somebody else that they may do that. Null when it can.</summary>
    public string? WhyNotAllow(Person who, AgentLevel level, bool loadsFreely = false) => Draft != null ? "Access is set in the session, not in a draft."
        : Me is { } me ? Rights.WhyNotAllow(me, who, level, loadsFreely && level.Bus == BusRight.Ask) : Gone;

    /// <summary>Says what somebody else may do.</summary>
    /// <param name="level">For a person only what it says of the project counts.</param>
    /// <param name="loadsFreely">An agent that has to ask need not do that before each download.</param>
    /// <exception cref="NotAllowedException">This one may not say that.</exception>
    public void Allow(Person who, AgentLevel level, bool loadsFreely = false)
    {
        if (WhyNotAllow(who, level, loadsFreely) is { } why) throw new NotAllowedException(why);
        WantAnyway(who, level, loadsFreely);
    }
    /// <summary>The same without looking whether it may be. For tests of what the session says to it.</summary>
    internal void WantAnyway(Person who, AgentLevel level, bool loadsFreely) => Tell(Say.Allow, w => { w.Write(who.Number); w.WriteLevel(level); w.Write(loadsFreely); });
    /// <summary>Says what another person may do.</summary>
    /// <exception cref="NotAllowedException">This one may not say that.</exception>
    public void Allow(Person who, Right right) => Allow(who, AgentLevel.Of(right));

    /// <summary>Why this one cannot invite an agent with a level. Null when it can.</summary>
    public string? WhyNotInvite(AgentLevel level) => _isAgent ? "An agent cannot invite others." : Rights.WhyNotGive(Right, level);

    /// <summary>Makes an invitation for an agent. It belongs to this one from then on, and nobody else can come with it as their agent.</summary>
    /// <returns>With that the agent comes, see <see cref="Attach"/>. When its program is started again, it is the same agent with that.</returns>
    /// <exception cref="NotAllowedException">This one may do less itself.</exception>
    public string Invite(AgentLevel level) => WhyNotInvite(level) is { } why ? throw new NotAllowedException(why) : Get(Want(Say.Invite, w => w.WriteLevel(level)))!;

    /// <summary>An agent that came without an invitation belongs to this one from now on. It may not do more by that alone.</summary>
    /// <exception cref="NotAllowedException">This one may not change the project, or the agent has an owner already.</exception>
    public void TakeOver(Person agent) => Get(Want(Say.TakeOver, w => w.Write(agent.Number)));

    /// <summary>Whether this one is asked. That is the owner of the agent, or everybody who may change the project when the owner is not there.</summary>
    public bool IsAsked(SessionQuestion question) => question.App != null ? WhyNotDecide(question) == null : Me is { } me && Rights.Decides(me, question.Owner, People);
    /// <summary>Whether this one is asked what becomes of a proposal.</summary>
    public bool IsAsked(Draft draft) => draft.IsProposal && Me is { } me && Rights.Decides(me, draft.Owner, People);

    /// <summary>Why this one cannot answer a question. Null when it is asked.</summary>
    public string? WhyNotDecide(SessionQuestion question) => Me is { } me ? Rights.WhyNotDecide(me, question, People) : Gone;
    /// <summary>Why this one cannot take over a draft, or accept a proposal. Null when it can.</summary>
    public string? WhyNotDecide(Draft draft) => Me is { } me ? Rights.WhyNotDecide(me, draft.IsOfAgent ? draft.Owner : null, People, $"proposals of {draft.By}") : Gone;
    /// <summary>Whether this person can throw a draft away, or reject a proposal. One's own, and those of one's own agents, one always can.</summary>
    public bool MayThrowAway(Draft draft) => Me is { IsAgent: false } me && me.Own == draft.Owner || WhyNotDecide(draft) == null;

    /// <summary>Answers an agent.</summary>
    /// <param name="isForAll">It may do that from now on without a question. That is for downloads only, and only its owner can say that.</param>
    /// <param name="words">Why not, for the agent.</param>
    public void Answer(SessionQuestion question, bool isYes, bool isForAll = false, string words = "")
    {
        if (_line == null) return;
        Tell(Say.Answer, w => { w.Write(question.Id); w.Write(isYes); w.Write(isForAll); w.WriteOptional(isYes && question.IsAtDoor ? _password : null); w.Write(words); });
    }

    /// <summary>
    /// For an agent that has no password for the project of a session: asks those who sit at a window whether it may come in.
    /// Its program gets the password from them, and nobody has to write it down anywhere. It is waited until somebody has answered.
    /// </summary>
    /// <param name="pass">Its invitation, when it has one.</param>
    /// <param name="cancel">The agent does not wait any more, and nobody has to answer.</param>
    /// <returns>The password.</returns>
    /// <exception cref="IOException">They do not want it.</exception>
    public static async Task<string> Knock(SessionStore store, string name, string person, string? pass = null, CancellationToken cancel = default)
    {
        using var line = store.Connect(name) ?? throw new IOException($"Session {name} is not running.");
        line.Send(Message.Of(Say.Knock, w => { w.Write(Message.Version); w.Write(person); w.WriteOptional(pass); }));
        while (await line.Read().WaitAsync(cancel) is { } m)
        {
            using var r = m.Open();
            if (m.Kind == Say.No) throw new IOException(r.ReadString());
            if (m.Kind == Say.Key && r.ReadOptional() is { } password) return password;
        }
        throw new IOException($"Session {name} does not respond.");
    }

    /// <summary>What was done before one could know that it is not wanted still arrives. The session is told when that is over.</summary>
    private void Obey() { if (!_isAgent && Right != Right.Work && _waiting.Count == 0) _line?.Send(Message.Of(Say.Known)); }

    // ------------------------------------------------------------ drafts

    /// <summary>Makes a draft of the project as it is here now. This one stays in the session all the same.</summary>
    /// <param name="about">What the draft is for, in a few words.</param>
    /// <returns>The draft. It is attached to like a session.</returns>
    /// <exception cref="ValueException">There can be none now.</exception>
    /// <exception cref="IOException">The session cannot be reached, or the draft does not start.</exception>
    public Draft BeginDraft(string about)
    {
        var draft = BeginningDraft(about)(default);
        // The session hears of it from the draft itself, and only then something can be decided on it.
        TakeInUntil(() => Drafts.Any(d => d.Number == draft.Number));
        return draft;
    }

    /// <summary>The same in two parts: this one is done with the project, and what comes back on any thread.</summary>
    public Func<CancellationToken, Draft> BeginningDraft(string about)
    {
        if (string.IsNullOrWhiteSpace(about)) throw new ValueException("A title is required.");
        if (File.History.Current != null) throw new InvalidOperationException("A step is in progress in the project.");
        _made = null;
        _line?.Send(Message.Of(Say.NewDraft, w => w.Write(about.Trim())));
        for (var until = DateTime.UtcNow + Patience; _made == null && _line != null && Next(until, out var next);) Hear(next.Line, next.Message);
        if (_made is not { } made) throw new IOException(Gone);
        if (made.Draft is not { } draft) throw new ValueException(made.Why!);
        var hello = Bringing(File, draft.By, draft.Ui, draft, _token, Computer != null);
        return cancel =>
        {
            // Whoever works in it attaches to it like everybody else.
            using (Come(_store.Begin(draft.Name, cancel), _store, draft.Name, draft.Ui, File, hello, null, cancel)) return draft;
        };
    }

    /// <summary>In a draft: says whether it can be looked at.</summary>
    /// <param name="words">What was made, for whoever looks at it.</param>
    /// <exception cref="NotAllowedException">It is a draft of somebody else, and this one may not change it.</exception>
    /// <exception cref="IOException">The draft cannot be reached now.</exception>
    public void SetReady(bool isReady, string words)
    {
        if (Draft == null) throw new InvalidOperationException("This is not a draft.");
        if (!Arrive()) throw new IOException($"{Gone} Repeat after reconnection.");
        Get(Want(Say.Ready, w => { w.Write(isReady); w.Write(words.Trim()); }));
    }

    /// <summary>A draft as it is now, and as it was at the beginning.</summary>
    /// <param name="then">It is wanted as it was after so many steps too, for each of these.</param>
    /// <param name="pass">The <see cref="Pass"/> of whoever looks at it.</param>
    /// <exception cref="PasswordException">The project needs a password, or another one.</exception>
    public static DraftCopy Look(SessionStore store, Draft draft, string person, string ui, string? password = null, IReadOnlyList<long>? then = null, string? pass = null, CancellationToken cancel = default)
    {
        using var arrival = Come(store, draft.Name, person, ui, password, pass, cancel);
        using var client = arrival.Enter(_ => { });
        if (client is not { Draft: { } now, _before: { } before }) throw new IOException($"{draft.Name} is not a draft.");
        KnxProject Beginning() => KnxProject.Open(new MemoryStream(before, false), password);
        KnxProject After(long steps)
        {
            var after = Beginning();
            foreach (var e in client._first.Take((int)Math.Min(steps, int.MaxValue)).Where(e => e.Kind != EntryKind.Lock)) client.Open(e).Apply(after, e.By);
            return after;
        }
        client.Dispose();
        return new(now, Beginning(), client.File, client._done) { Then = [.. (then ?? []).Select(After)] };
    }

    /// <summary>Nothing is done in a draft from now on, so that somebody can decide on it. What comes back is disposed on the thread of the project.</summary>
    /// <exception cref="NotAllowedException">Somebody else decides on it, or it is over.</exception>
    public async Task<DraftHold> Holding(Draft draft) => HoldOf(draft, await Held(draft));
    /// <summary>The same, where nobody else takes in meanwhile what comes from the session.</summary>
    public DraftHold Hold(Draft draft) => HoldOf(draft, Get(Held(draft)));

    private Task<string?> Held(Draft draft) => Want(Say.Hold, w => { w.Write(draft.Number); w.Write(true); });
    private DraftHold HoldOf(Draft draft, string? steps) => new(long.Parse(steps!, System.Globalization.CultureInfo.InvariantCulture), () => { if (_line != null) Tell(Say.Hold, w => { w.Write(draft.Number); w.Write(false); }); });

    /// <summary>Says what becomes of a draft. Whoever works in it hears that.</summary>
    /// <param name="words">What was taken over of it, or why it is not wanted.</param>
    private Task<string?> Deciding(Draft draft, DraftState state, string words) => Want(Say.Decide, w => { w.Write(draft.Number); w.Write((byte)state); w.Write(words); });

    /// <summary>A draft is not wanted any more, or a proposal is rejected. Whoever works in it hears that.</summary>
    /// <param name="why">For whoever has made it.</param>
    /// <exception cref="NotAllowedException">It is that of somebody else, and this one may not say what becomes of it.</exception>
    public void ThrowAway(Draft draft, string why = "") => Get(Deciding(draft, DraftState.Gone, why));
    /// <summary>The same, where one can go on meanwhile.</summary>
    public Task ThrowingAway(Draft draft, string why = "") => Deciding(draft, DraftState.Gone, why);

    /// <summary>What was wanted of a draft is in the project now. Whoever works in it hears that.</summary>
    /// <param name="what">What was taken over, and what was not.</param>
    /// <param name="isOver">Without that it goes on, for something was left that may still be wanted.</param>
    /// <exception cref="NotAllowedException">This one may not change the project, or somebody else decides on it.</exception>
    public void HasTaken(Draft draft, string what, bool isOver = true) => Get(Deciding(draft, isOver ? DraftState.Taken : DraftState.Open, what));
    /// <summary>The same, where one can go on meanwhile.</summary>
    public Task TakingOver(Draft draft, string what, bool isOver = true) => Deciding(draft, isOver ? DraftState.Taken : DraftState.Open, what);

    // ------------------------------------------------------------ another password

    /// <summary>The project has got another password here. All that the session keeps is written anew with it, and the others are told.</summary>
    /// <exception cref="IOException">The session cannot be reached now, and the password stays as it was.</exception>
    private void Lock()
    {
        var password = File.Password;
        // Nobody could open a draft any more that has the old one.
        var no = _isAgent ? "An agent has nothing to do with passwords. The user changes it in the window."
            : Draft != null ? "The password is set in the project, not in a draft."
            : Drafts.Count > 0 ? "Merge or discard all drafts before changing the password." : Forbidden;
        if (no != null) { File.Archive.Password = _password; throw new NotAllowedException(no); }
        var salt = password == null ? null : SessionSeal.NewSalt();
        var secret = Message.Of(Say.Lock, w => { w.WriteOptional(salt); w.WriteOptional(password); }).Data;
        for (var left = 10; ; left--)
        {
            if (left == 0 || !Arrive())
            {
                File.Archive.Password = _password;
                throw new IOException(Trouble is { } trouble ? $"Password not changed. {trouble}" : $"{Gone} The password can be changed after reconnection.");
            }
            // Somebody else may have changed it at the same moment.
            File.Archive.Password = password;
            var project = new MemoryStream();
            File.Archive.Save(project, CompressionLevel.Fastest);
            (_isLocking, _isOnWay, _turn) = (true, true, _turn + 1);
            _line!.Send(Message.Of(Say.Lock, w =>
            {
                w.Write(_turn);
                w.Write(_done);
                w.WriteOptional(salt);
                w.Write(File.Highest());
                w.WriteData(project.ToArray());
                w.WriteData(_seal == null ? secret : _seal.Close(secret));
            }));
            TakeInUntil(() => !_isOnWay);
            if (_isLocking)
            {
                // Somebody else was faster. Their steps are told when they are on the disk, and some disks take their time.
                _isLocking = false;
                TakeInUntil(() => _done >= _until);
                continue;
            }
            _password = password;
            _seal?.Dispose();
            _seal = SessionSeal.For(password, salt);
            return;
        }
    }

    /// <summary>Somebody else has changed the password.</summary>
    private void TakeLock(Entry e)
    {
        using var r = new BinaryReader(new MemoryStream(_seal == null ? e.Contents.ToArray() : _seal.Open(e.Contents)));
        var (salt, password) = (r.ReadOptional(), r.ReadOptional());
        _seal?.Dispose();
        (_password, _seal) = (password, SessionSeal.For(password, salt));
        File.TakePassword(password);
    }
}
