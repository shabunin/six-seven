using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SixSeven.Core.Sessions;

/// <summary>Somebody has ended the session, or it goes on without the one who was away. It cannot be come back to.</summary>
public sealed class SessionOverException(string why) : IOException(why);

/// <summary>When the process of a session is started that does not run.</summary>
internal enum Waking : byte
{
    Never,
    /// <summary>When it was interrupted, and there is something to go on with.</summary>
    WhenInterrupted,
    /// <summary>Also when nobody has brought a project yet.</summary>
    Always,
}

/// <summary>
/// The sessions of this user on this computer. They are reached through a socket in a folder that only this user
/// may enter. There is no port in the network: who comes from elsewhere comes through ssh, as this user. So those on
/// another computer can be reached from here too, with a name such as "house@computer".
/// </summary>
public sealed partial class SessionStore(string folder)
{
    // The older version of the program has "json" for the same, and cannot read the new files. So it does not see them.
    private const string NoteKind = "session", OldKind = "json";
    private const string ErrorKind = "error";

    /// <summary>A place in a session. It is kept for someone whose line is broken.</summary>
    /// <param name="Token">Tells that it is the same one who comes back.</param>
    /// <param name="Lane">In which steps new things are counted there, see <see cref="KnxProject.Lane"/>.</param>
    /// <param name="Left">Since when nobody is there.</param>
    /// <param name="Right">What this one may do, and who has said so. For an agent that is in its <see cref="AgentNote"/>, but a draft has it here.</param>
    internal sealed record Seat(string Token, int Number, string Name, string Ui, int Lane, DateTime? Left = null, Right Right = Right.Work, string? RightBy = null)
    {
        /// <summary>What they call themselves.</summary>
        public string Own { get; init; } = "";
        /// <summary>For an agent: which one of those that the session knows.</summary>
        public int Agent { get; init; }
        /// <summary>In a draft: who that is in the session of the draft.</summary>
        public string? There { get; init; }

        [JsonIgnore] public bool IsAgent => Person.IsAgentAt(Ui);
        /// <summary>Whether this one may say what others may do, and end the session.</summary>
        [JsonIgnore] public bool CanAllow => Right == Right.Work && !IsAgent;
    }

    /// <summary>An agent as its session knows it. One that has no name yet is an invitation that nobody has used.</summary>
    /// <param name="Code">Who comes with that is this agent, also after its program was started again. Null when nobody has invited it.</param>
    /// <param name="Owner">The person who has invited it, or has taken it over. Null when it has none.</param>
    /// <param name="Level">What its owner has set.</param>
    internal sealed record AgentNote(int Id, string? Code, string? Owner, AgentLevel Level)
    {
        /// <summary>What its program calls itself, with a number when it is not the only one of its owner.</summary>
        public string Name { get; init; } = "";
        /// <summary>Who has set the level. Null as long as it is that of the invitation.</summary>
        public string? LevelBy { get; init; }
        /// <summary>It need not ask before each download.</summary>
        public bool LoadsFreely { get; init; }
        /// <summary>It has begun to load a device, and what has become of that is still to be noted in the project.</summary>
        public bool HasToNote { get; init; }
        /// <summary>The apps that its owner lets it use.</summary>
        public IReadOnlyList<AppNote> Apps { get; init; } = [];
        /// <summary>What its owner may do themselves. When they are not there, it is what they could do last.</summary>
        public Right OwnerMay { get; init; } = Right.Work;
        /// <summary>What it may do: the lower of both.</summary>
        [JsonIgnore] public AgentLevel May => Level.AtMost(AgentLevel.Of(OwnerMay));
        [JsonIgnore] public string FullName => $"{Name} ({Owner ?? Person.NoOwner})";
    }

    /// <summary>An app that an agent may use.</summary>
    /// <param name="Id">The identifier of the app.</param>
    /// <param name="Folder">Where the agent chooses files for it. Its owner has read that before they said yes, so another folder is asked again.</param>
    internal sealed record AppNote(string Id, string Folder);

    /// <summary>A person who may do less than change the project. That still counts when they go and come again.</summary>
    internal sealed record LoweredNote(string Name, Right Right, string? By);

    /// <summary>What is kept of a session, so that it can go on after its process has gone.</summary>
    /// <param name="LastNumber">The number of who has come last.</param>
    /// <param name="Draft">What it is a draft of. Null when it is none.</param>
    /// <param name="LastDraft">The number of the last draft that was made in it.</param>
    /// <param name="Over">What has become of the last ones.</param>
    internal sealed record Note(DateTime Started, int LastNumber, IReadOnlyList<Seat> Seats, BookNote Main, Draft? Draft = null, int LastDraft = 0, IReadOnlyList<Draft>? Over = null)
    {
        // Older versions had one right for all agents under the name Agents, so nothing else can have that name.
        public IReadOnlyList<AgentNote> Invited { get; init; } = [];
        public int LastAgent { get; init; }
        public IReadOnlyList<LoweredNote> Lowered { get; init; } = [];
        /// <summary>An agent has begun it.</summary>
        public bool IsBackground { get; init; }
        /// <summary>By that a draft knows its session, and the session its draft. They are kept by the numbers of the drafts; a draft has only its own.</summary>
        public IReadOnlyDictionary<int, string> Keys { get; init; } = new Dictionary<int, string>();
    }

    /// <summary>The same as an older version of the program has kept it. The files with the project and the steps have the number of the part.</summary>
    private sealed record OldNote(string Project, string? Path, bool IsChanged, DateTime Started, int Part);

    /// <summary>Starts the process of a session that was interrupted, and waits until it runs. Without it nobody here can do that.</summary>
    public Action<string>? Starter { get; set; }

    /// <summary>So many bytes of older steps are kept when a project is saved, for those who come back later.</summary>
    internal long MostKept { get; init; } = 32 << 20;
    /// <summary>So long a session that an agent has begun waits for somebody when everybody has left. A line that is broken is there again before that.</summary>
    internal TimeSpan MostAlone { get; set; } = TimeSpan.FromSeconds(15);
    /// <summary>When an app that an agent works in has sent and changed nothing for so long, it is done with what it did.</summary>
    internal TimeSpan Calm { get; set; } = TimeSpan.FromSeconds(3);
    /// <summary>So long it is waited for a process of a session that is just ending.</summary>
    internal TimeSpan MostEnding { get; set; } = TimeSpan.FromSeconds(5);
    /// <summary>When the program was put on the disk. It says something else when another version is there now.</summary>
    internal Func<DateTime> Program { get; set; } = SessionStarter.Renewed;
    /// <summary>Called before steps are written to the disk. A test can say here that there is no room.</summary>
    internal Action? Writing { get; set; }

    /// <summary>Where the program keeps them, unless it is told another folder for its data.</summary>
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "sessions");

    /// <summary>The folder where they are.</summary>
    public string Folder { get; } = Path.GetFullPath(folder);

    /// <summary>Letters, digits and a few signs: the name is a part of the names of files.</summary>
    public static bool IsName(string name) => name.Length is > 0 and <= 40 && name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.') && name[0] != '.';

    /// <summary>Stands between the name of a session and the number of a draft. Nobody can give a session a name with that.</summary>
    private const char DraftSign = '+';
    /// <summary>The name of a draft of a session.</summary>
    public static string NameOfDraft(string session, int number) => NameOn(ComputerOf(session), string.Create(CultureInfo.InvariantCulture, $"{NameThere(session)}{DraftSign}{number}"));
    /// <summary>The name of the session that a draft belongs to. Null when this is not the name of a draft.</summary>
    public static string? SessionOf(string draft) => NameThere(draft) is var own && own.LastIndexOf(DraftSign) is > 0 and var at && IsName(own[..at])
        && int.TryParse(own.AsSpan(at + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? NameOn(ComputerOf(draft), own[..at]) : null;
    /// <summary>Whether a session on this computer can have that name, or a draft.</summary>
    internal static bool CanBe(string name) => ComputerOf(name) == null && (IsName(name) || SessionOf(name) != null);

    /// <summary>Stands between the name of a session and the computer that it is on, when that is another one.</summary>
    private const char ComputerSign = '@';
    /// <summary>The computer that a session is on, as ssh knows it: "computer", or "user@computer". Null when it is this one.</summary>
    public static string? ComputerOf(string name) => name.IndexOf(ComputerSign) is > 0 and var at ? name[(at + 1)..] : null;
    /// <summary>The name that a session has on its own computer.</summary>
    internal static string NameThere(string name) => name.IndexOf(ComputerSign) is > 0 and var at ? name[..at] : name;
    /// <summary>The name that a session on a computer has here.</summary>
    /// <param name="computer">Null for this one.</param>
    internal static string NameOn(string? computer, string name) => computer == null ? name : $"{name}{ComputerSign}{computer}";

    /// <summary>A name that is free, made from that of the project.</summary>
    public string NameFor(string project)
    {
        var name = string.Join('-', new string([.. project.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > 24) name = name[..24].TrimEnd('-');
        if (name.Length == 0) name = "session";
        for (var n = 1; ; n++)
        {
            var tried = n == 1 ? name : $"{name}-{n}";
            if (!Exists(tried)) return tried;
        }
    }

    private string FileOf(string name, string kind) => Path.Combine(Folder, $"{name}.{kind}");
    /// <summary>What the names of the files of a session begin with.</summary>
    internal string FilesOf(string name) => Path.Combine(Folder, name);
    internal bool Exists(string name) => File.Exists(FileOf(name, NoteKind)) || File.Exists(FileOf(name, OldKind));

    private string SocketOf(string name) => PlaceOf(name, "sock");
    private string PlaceOf(string name, string kind)
    {
        var path = FileOf(name, kind);
        if (Encoding.UTF8.GetByteCount(path) < 100) return path;
        // The system takes no longer names for these.
        static string Short(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..12];
        var near = Path.Combine(Path.GetTempPath(), "six-" + Short(Folder + Environment.UserName));
        Guard(near);
        return Path.Combine(near, Short(name));
    }

    /// <summary>Makes the folder where they are, unless it is there.</summary>
    internal void Prepare() => Guard(Folder);

    /// <summary>Makes a folder that nobody else may look into.</summary>
    private static void Guard(string folder)
    {
        if (OperatingSystem.IsWindows()) { GuardOnWindows(folder); return; }
        const UnixFileMode Own = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(folder, Own);
        // This fails when the folder is someone else's, and that is good.
        File.SetUnixFileMode(folder, Own);
    }

    [SupportedOSPlatform("windows")]
    private static void GuardOnWindows(string folder)
    {
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(true, false);
        using var user = WindowsIdentity.GetCurrent();
        IdentityReference[] all = [user.User!, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)];
        foreach (var who in all)
            rules.AddAccessRule(new(who, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        var there = new DirectoryInfo(folder);
        if (there.Exists)
        {
            var now = there.GetAccessControl();
            if (!all.Contains(now.GetOwner(typeof(SecurityIdentifier)))) throw new UnauthorizedAccessException($"The folder {folder} belongs to somebody else.");
            if (now.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().All(r => r.AccessControlType == AccessControlType.Deny || all.Contains(r.IdentityReference))) return;
            there.SetAccessControl(rules);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        there.Create(rules);
    }

    /// <summary>Begins to listen for those who come to a session.</summary>
    /// <returns>The socket, and a file that is held as long as the session runs, so that it never runs twice.</returns>
    internal (Socket Socket, FileStream Held) Listen(string name)
    {
        Guard(Folder);
        FileStream held;
        for (var time = Stopwatch.StartNew(); ; Thread.Sleep(20))
            try { held = new(FileOf(name, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); break; }
            // Nobody listens there any more, so the one that had it may be gone in a moment.
            catch (IOException) when (time.Elapsed < MostEnding && !IsRunning(name)) { }
            catch (IOException) { throw new IOException($"There is a session {name} already."); }
        try
        {
            // Older versions of the program do not know that file.
            if (Connect(name) is { } other) { other.Dispose(); throw new IOException($"There is a session {name} already."); }
            var path = SocketOf(name);
            File.Delete(path);
            var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            s.Bind(new UnixDomainSocketEndPoint(path));
            s.Listen();
            return (s, held);
        }
        catch { held.Dispose(); throw; }
    }

    private Socket? SocketTo(string name) => To(SocketOf(name));
    private static Socket? To(string path)
    {
        if (!File.Exists(path)) return null;
        var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try { s.Connect(new UnixDomainSocketEndPoint(path)); return s; }
        catch (SocketException) { s.Dispose(); return null; }
    }

    /// <summary>The way to a session on this computer. Null when it does not run and is not to be started.</summary>
    /// <exception cref="SessionOverException">There is no such session any more.</exception>
    internal Socket? Call(string name, Waking how)
    {
        if (!CanBe(name)) throw new ArgumentException($"{name} cannot be the name of a session.");
        if (SocketTo(name) is { } s) return s;
        if (how == Waking.Never) return null;
        if (how == Waking.WhenInterrupted && !Exists(name)) throw new SessionOverException(SessionOf(name) == null ? $"The session {name} has ended." : $"The draft {name} is over.");
        Starter?.Invoke(name);
        return SocketTo(name) ?? throw new IOException($"The session {name} does not run.");
    }

    private Line? Reach(string name, Waking how, CancellationToken cancel) => ComputerOf(name) != null ? Pass(name, how, cancel) : Call(name, how) is { } s ? Line.Of(s) : null;

    /// <summary>The line to a session, null when it does not run.</summary>
    internal Line? Connect(string name, CancellationToken cancel = default) => Reach(name, Waking.Never, cancel);
    /// <summary>The line to a session. One that was interrupted is started again.</summary>
    /// <exception cref="SessionOverException">There is no such session any more.</exception>
    internal Line Reach(string name, CancellationToken cancel = default) => Reach(name, Waking.WhenInterrupted, cancel)!;
    /// <summary>The line to a session that somebody brings a project to. Its process is started, unless it runs.</summary>
    internal Line Begin(string name, CancellationToken cancel = default) => Reach(name, Waking.Always, cancel)!;

    public bool IsRunning(string name) { using var line = Connect(name); return line != null; }

    // ------------------------------------------------------------ on another computer

    /// <summary>The way to the program on another computer. Tests have one of their own.</summary>
    internal Func<string, CancellationToken, Line> Road { get; set; } = UsualRoad;
    internal static Func<string, CancellationToken, Line> UsualRoad { get; set; } = OtherComputer.Call;
    /// <summary>How long it is waited each time before another computer is tried again, in seconds. It is not asked as often as this one.</summary>
    internal double[] Pauses { get; init; } = [0.5, 2, 5, 10, 20, 30];
    /// <summary>It may have to start the process of a session first.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(40);

    /// <summary>Asks the program on another computer for something.</summary>
    /// <returns>The line that the answer has come over, and the answer. Without a line it is that something does not run there.</returns>
    /// <exception cref="IOException">It cannot be reached, or cannot do that.</exception>
    private (Line? Line, Message Answer) Ask(string computer, Message what, CancellationToken cancel)
    {
        var line = Road(computer, cancel);
        try
        {
            using var stop = cancel.Register(line.Dispose);
            line.Send(what);
            var answer = line.Answer(Patience);
            cancel.ThrowIfCancellationRequested();
            if (answer == null) throw new IOException($"The program on {computer} does not answer.");
            if (answer.Kind != Say.NotPassed) return (line, answer);
            using var r = answer.Open();
            var (why, words) = ((SessionRelay.Reason)r.ReadByte(), r.ReadString());
            line.Finish();
            return why switch
            {
                SessionRelay.Reason.DoesNotRun => (null, answer),
                SessionRelay.Reason.IsOver => throw new SessionOverException(words),
                _ => throw new IOException(words),
            };
        }
        catch { line.Dispose(); throw; }
    }

    private Line? Pass(string name, Waking how, CancellationToken cancel) =>
        Ask(ComputerOf(name)!, Message.Of(Say.Pass, w => { w.Write(NameThere(name)); w.Write((byte)how); }), cancel).Line;

    /// <summary>The sessions of the user on another computer, and their drafts, with the names that they have from here.</summary>
    /// <param name="name">Only this one, or this draft. It is the name that it has there.</param>
    /// <exception cref="IOException">The computer cannot be reached, or the program is not there.</exception>
    public (IReadOnlyList<SessionInfo> Sessions, IReadOnlyList<Draft> Drafts) On(string computer, string? name = null, CancellationToken cancel = default)
    {
        var (line, answer) = Ask(computer, Message.Of(Say.List, w => w.WriteOptional(name)), cancel);
        line?.Finish();
        using var r = answer.Open();
        var (all, drafts) = (new List<SessionInfo>(), new List<Draft>());
        for (var n = r.ReadInt32(); n > 0; n--)
        {
            var info = r.ReadInfo();
            all.Add(info with { Name = NameOn(computer, info.Name) });
        }
        for (var n = r.ReadInt32(); n > 0; n--) drafts.Add(r.ReadDraft().On(computer));
        for (var i = 0; i < all.Count; i++) all[i] = r.ReadMore(all[i]);
        return (all, drafts);
    }

    /// <summary>Whether that can be the name of a computer: as ssh takes it, with a user before it or without.</summary>
    public static bool IsComputer(string name) => OtherComputer.IsName(name);

    /// <summary>The settings of the user for ssh. Tests have others.</summary>
    internal static string SshSettings { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");

    /// <summary>The computers that the user has given names to in the settings for ssh.</summary>
    public static IReadOnlyList<string> ComputersOfSsh()
    {
        try
        {
            return !File.Exists(SshSettings) ? [] : [.. File.ReadLines(SshSettings).Select(l => l.Trim().Split([' ', '\t', '='], StringSplitOptions.RemoveEmptyEntries))
                .Where(l => l.Length > 1 && l[0].Equals("Host", StringComparison.OrdinalIgnoreCase)).SelectMany(l => l[1..]).Select(n => n.Trim('"')).Where(IsComputer).Distinct()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    // ------------------------------------------------------------ what is kept

    private T? Read<T>(string name, string kind) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(SharedFile.ReadText(FileOf(name, kind))); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    internal void Write(string name, Note note)
    {
        var temp = FileOf(name, NoteKind + ".new");
        SessionBook.Write(temp, JsonSerializer.SerializeToUtf8Bytes(note));
        SharedFile.Replace(FileOf(name, NoteKind), temp);
    }

    /// <summary>Opens what is kept of a session, to go on with it; null when there is none.</summary>
    internal (Note Note, SessionBook Book)? Resume(string name)
    {
        var files = FilesOf(name);
        if (Read<Note>(name, NoteKind) is { } note) return (note, SessionBook.Load(files, note.Main, main => Write(name, note with { Main = main })));
        if (Read<OldNote>(name, OldKind) is not { } old) return null;
        // From now on it is one of this version.
        var (project, log) = ($"{files}.{old.Part}.project", $"{files}.{old.Part}.log");
        var main = new BookNote(old.Project, old.Path, old.IsChanged, null, null, old.Part + 1, 0, old.Part + 1);
        var book = SessionBook.New(files, main, File.ReadAllBytes(project), OldSteps(log));
        Write(name, note = new(old.Started, 0, [], main));
        foreach (var f in new[] { FileOf(name, OldKind), project, log }) File.Delete(f);
        return (note, book);
    }

    /// <summary>In older versions there was only the name of who has done a step before it.</summary>
    private static List<Entry> OldSteps(string log)
    {
        var steps = new List<Entry>();
        if (!File.Exists(log)) return steps;
        var time = File.GetLastWriteTimeUtc(log);
        using var r = new BinaryReader(File.OpenRead(log));
        try
        {
            while (r.BaseStream.Position < r.BaseStream.Length)
            {
                var (by, size) = (r.ReadString(), r.ReadInt32());
                if (size < 0 || r.BaseStream.Length - r.BaseStream.Position < size) break;
                steps.Add(Entry.Of(EntryKind.Step, time, 0, by, r.ReadBytes(size)));
            }
        }
        catch (EndOfStreamException) { } // the last one was not written to its end
        return steps;
    }

    /// <summary>Where the invitations to a session are. They go when the session ends.</summary>
    internal string InvitationsTo(string session) => Path.Combine(Folder, "agents", string.Concat(session.Select(c => c is ':' or '/' or '[' or ']' or '%' ? '_' : c)));

    /// <summary>Writes down for a program for agents how one agent comes into a session.</summary>
    /// <param name="settings">As <see cref="AgentProgram.Settings"/> makes them.</param>
    /// <returns>The file. Each invitation has its own one, for it belongs to one owner.</returns>
    public string Invite(string session, string settings)
    {
        if (!IsName(NameThere(session)) || ComputerOf(session) is { } there && !OtherComputer.IsName(there)) throw new ArgumentException($"{session} is not the name of a session.");
        Guard(Folder);
        var folder = InvitationsTo(session);
        Directory.CreateDirectory(folder);
        for (var n = 1; ; n++)
        {
            var file = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{n}.json"));
            if (File.Exists(file)) continue;
            File.WriteAllText(file, settings);
            return file;
        }
    }

    /// <summary>The settings for agents are of no use any more.</summary>
    internal void Disinvite(string session)
    {
        var folder = InvitationsTo(session);
        // An older version had one file for all agents.
        if (File.Exists(folder + ".json")) File.Delete(folder + ".json");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    /// <summary>Writes down what went wrong in the process of a session. It has no window and no terminal where it could tell that.</summary>
    public void Report(string name, Exception e)
    {
        try { File.WriteAllText(FileOf(name, ErrorKind), $"{e.Message.ReplaceLineEndings(" ")}\n\n{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{e}\n"); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>What went wrong there the last time, in one line. Null when nothing did.</summary>
    internal string? Reported(string name)
    {
        try { return File.ReadLines(FileOf(name, ErrorKind)).FirstOrDefault() is { Length: > 0 } why ? why : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal void ForgetReport(string name) => File.Delete(FileOf(name, ErrorKind));

    /// <summary>
    /// Takes a session away. Its note goes first and alone: without it the session is gone for everybody, and as long as it is
    /// there nothing of the session is missing. What else is kept of it is removed with <see cref="Clear"/> then.
    /// </summary>
    /// <exception cref="IOException">Somebody else has the note just now. The session is as it was.</exception>
    internal void Forget(string name) => SharedFile.Delete(FileOf(name, NoteKind));

    /// <summary>
    /// Removes what is left of a session that is forgotten. What somebody else has just now stays on the disk: nobody reads it
    /// any more, and the one who ends a session must not wait for it.
    /// </summary>
    internal void Clear(string name, Note note)
    {
        // A note that could not be put in its place lies beside it.
        foreach (var remove in new Action[] { () => File.Delete(FileOf(name, NoteKind + ".new")), () => Disinvite(name), () => ForgetReport(name), () => SessionBook.Delete(FilesOf(name), note.Main), () => File.Delete(SocketOf(name)) })
            try { remove(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The last thing that is done when a session does not run any more. A lock file that cannot be removed is no lock any more.</summary>
    internal void Release(string name, FileStream held, bool isOver)
    {
        held.Dispose();
        if (isOver) try { SharedFile.Delete(FileOf(name, "lock")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ------------------------------------------------------------ drafts

    /// <summary>Tells a session something, when it runs. Nobody waits for an answer.</summary>
    internal void Tell(string name, Message m)
    {
        if (Connect(name) is not { } line) return;
        line.Send(m);
        line.Finish();
    }

    /// <summary>The drafts of a session, or of all, as far as they are not over.</summary>
    public IReadOnlyList<Draft> Drafts(string? session = null) => !Directory.Exists(Folder) ? []
        : [.. Directory.EnumerateFiles(Folder, $"{session ?? "*"}{DraftSign}*.{NoteKind}").Select(f => Read<Note>(Path.GetFileNameWithoutExtension(f), NoteKind)?.Draft).OfType<Draft>().OrderBy(d => d.Session, StringComparer.Ordinal).ThenBy(d => d.Number)];

    /// <summary>From now on nothing more is done in a draft, until that is given back. Its session says so, for whoever decides on it.</summary>
    /// <param name="key">What only the session and its draft know.</param>
    /// <exception cref="IOException">The draft is over, or does not answer.</exception>
    internal (Line Line, long Steps) Hold(string draft, string? key)
    {
        var line = Reach(draft);
        line.Send(Message.Of(Say.Hold, w => w.WriteOptional(key)));
        var answer = Task.Run(line.Read);
        if (answer.Wait(TimeSpan.FromSeconds(20)) && answer.Result is { Kind: Say.Held } m) return (line, m.Open().ReadInt64());
        line.Dispose();
        throw new IOException($"The draft {draft} does not answer.");
    }

    /// <summary>Ends a draft, whoever is in it, or says something of it. Only its session does that, and is told when it is done.</summary>
    /// <param name="key">What only the session and its draft know.</param>
    /// <param name="words">What has become of it.</param>
    /// <exception cref="IOException">It is just being started, or does not answer.</exception>
    internal void Close(Draft draft, string? key, DraftState state, string words)
    {
        if (Connect(draft.Name) is { } line)
            using (line)
            {
                line.Send(Message.Of(Say.Over, w => { w.WriteOptional(key); w.Write((byte)state); w.Write(words); }));
                var answer = Task.Run(line.Read);
                if (!answer.Wait(TimeSpan.FromSeconds(20)) || answer.Result is not { Kind: Say.Ended or Say.DraftIs }) throw new IOException($"The draft {draft.Name} does not answer.");
                return;
            }
        if (state is DraftState.Open or DraftState.Ready) throw new IOException($"The draft {draft.Name} does not run.");
        // It need not be started for that. Nobody else may start it meanwhile.
        if (Read<Note>(draft.Name, NoteKind) is not { } note) return;
        var held = new FileStream(FileOf(draft.Name, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        // When the draft cannot be removed now, it stays. The lock goes all the same: no process is there that anybody could wait for.
        var isGone = false;
        try { Forget(draft.Name); Clear(draft.Name, note); isGone = true; }
        finally { Release(draft.Name, held, isGone); }
        Tell(draft.Session, Message.Of(Say.DraftIs, w => { w.WriteDraft(draft with { State = state, Since = DateTime.Now, Words = words }); w.WriteOptional(key); }));
    }

    // ------------------------------------------------------------ what is there

    /// <summary>All sessions, without their drafts.</summary>
    public IReadOnlyList<SessionInfo> All() => !Directory.Exists(Folder) ? []
        : [.. new[] { NoteKind, OldKind }.SelectMany(k => Directory.EnumerateFiles(Folder, "*." + k)).Select(f => Path.GetFileNameWithoutExtension(f)!).Where(IsName).Distinct().Select(Find).OfType<SessionInfo>().OrderBy(i => i.Started)];

    /// <summary>What there is to know of a session, or of a draft. Null when there is none.</summary>
    /// <exception cref="IOException">It is on another computer, and that cannot be reached.</exception>
    public SessionInfo? Find(string name)
    {
        if (ComputerOf(name) is { } computer) return On(computer, NameThere(name)).Sessions.FirstOrDefault();
        if (!CanBe(name)) return null;
        if (Connect(name) is { } line)
            using (line)
            {
                line.Send(Message.Of(Say.Ask));
                var answer = Task.Run(line.Read);
                // One that has only just begun has no project yet, and says nothing.
                if (answer.Wait(TimeSpan.FromSeconds(2)) && answer.Result is { Kind: Say.Info } m) { using var r = m.Open(); return r.ReadMore(r.ReadInfo()); }
            }
        if (Read<Note>(name, NoteKind) is { Main: var main } note)
            return new(name, main.Project, main.Path, main.IsChanged || SessionBook.HasSteps(FilesOf(name), main), note.Started, [], false)
            {
                IsBackground = note.IsBackground, Waiting = Drafts(name).Count(d => d.Begun == note.Started.Ticks),
            };
        if (Read<OldNote>(name, OldKind) is not { } old) return null;
        var log = new FileInfo($"{FilesOf(name)}.{old.Part}.log");
        return new(name, old.Project, old.Path, old.IsChanged || log.Exists && log.Length > 0, old.Started, [], false);
    }
}
