using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Channels;
using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>
/// A session: it holds a project, and goes on when nobody looks at it. It knows the project as it was at some
/// time, and all that was done since, in order; those who come do it once more.
/// </summary>
public sealed partial class SessionServer : IDisposable
{
    /// <summary>So many can be there at once, with those whose line is broken. Each counts new things in steps of their own.</summary>
    internal const int Lanes = 16;
    /// <summary>So many drafts can be there at once: each is a process of its own. What has become of so many others is kept.</summary>
    private const int MostDrafts = 16, MostOver = 20;
    /// <summary>After so many times that others were faster, they wait for someone.</summary>
    private const int Patience = 3;
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(3);

    private sealed class Guest(Line line)
    {
        public readonly Line Line = line;
        public SessionStore.Seat? Seat;
        public string At = "", Where = "";
        public IReadOnlyList<string> Selected = [];
        /// <summary>How many of all steps they have been told of.</summary>
        public long Told;
        /// <summary>How often others were faster, one time after the other.</summary>
        public int Lates;
        /// <summary>They have heard that they may not change the project, and all that they had done before that has arrived.</summary>
        public bool KnowsRight;
        /// <summary>In a draft: what its session says of them. Null when it does not know them.</summary>
        public Known? Known;
        /// <summary>In a draft: its session could not be asked just now.</summary>
        public bool IsAway;
        /// <summary>What an agent may do, as it was looked at last.</summary>
        public AgentLevel May;
        /// <summary>What an agent was allowed to do on the bus and has not done yet.</summary>
        public readonly List<Grant> Grants = [];
        /// <summary>The turn in which they work with devices now.</summary>
        public DeviceTurn? Turn;
        /// <summary>The drafts that they decide on just now, by their numbers. Nothing is done in them meanwhile.</summary>
        public readonly Dictionary<int, Line> Holds = [];
        /// <summary>This is no one of them, but an app that an agent works in. In a draft only the session of the draft knows more of it.</summary>
        public bool IsApp;
        public App? App;
        /// <summary>When they have last said something.</summary>
        public long Used;
    }

    private readonly SessionStore _store;
    private readonly Socket _socket;
    private readonly FileStream _held;
    private readonly Lock _lock = new();
    private readonly List<Guest> _guests = [];
    /// <summary>The places of those whose line is broken. They come back, or their place is needed for another one.</summary>
    private readonly List<SessionStore.Seat> _lost = [];
    private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Tells that there are new steps to be written out.</summary>
    private readonly Channel<bool> _new = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    // The connection to the bus is here, once for all of them, and goes on when nobody looks.
    private readonly BusStation _bus = new();
    /// <summary>Tells those who come back whether the process is still the same.</summary>
    private readonly long _run = Random.Shared.NextInt64();
    private SessionBook? _book;
    private DateTime _started;
    private int _lastNumber;
    private volatile bool _stopping;
    /// <summary>When the program was put on the disk that this process runs.</summary>
    private readonly DateTime _program;
    private readonly Action<int>? _quit;

    // Others wait for someone who was too slow for them again and again.
    private Guest? _first;
    private int _turn;
    private readonly List<(Guest Guest, Message Message)> _waiting = [];

    /// <summary>Looks for interfaces to the bus. Tests have another one, so that they send nothing into the network.</summary>
    internal Func<Task<IReadOnlyList<BusChoice>>> Search { get; set; } = () => BusChoice.Search();

    /// <summary>Begins to listen. A session that was there before goes on; another one waits for someone who brings a project.</summary>
    /// <param name="quit">Ends the process when it cannot go on. Without it only the session does not run any more, as in tests, which have more than that in one process.</param>
    public SessionServer(SessionStore store, string name, Action<int>? quit = null)
    {
        if (!SessionStore.CanBe(name)) throw new ArgumentException($"{name} is not a valid session name. Allowed are letters, digits, '-', '_' and '.'.");
        (_store, Name, _quit, _program) = (store, name, quit, store.Program());
        (_socket, _held) = store.Listen(name);
        _bus.Changed += i => { lock (_lock) ToAll(StateOf(i)); };
        _bus.Heard += h => { lock (_lock) { var m = Message.Of(Say.BusHeard, w => { w.Write(1); w.WriteHeard(h); }); foreach (var g in _guests.Where(MayHear)) g.Line.Send(m); } };
        _bus.WorkChanged += () => { lock (_lock) ToAll(WorkOf(_bus.Work)); };
        try
        {
            if (store.Resume(name) is var (note, book))
            {
                (_book, _started, _lastNumber, _own, _lastDraft, _lastAgent, _isBackground) = (book, note.Started, note.LastNumber, note.Draft, note.LastDraft, note.LastAgent, note.IsBackground);
                _agents.AddRange(note.Invited);
                _lowered.AddRange(note.Lowered);
                _keys = note.Keys.ToDictionary();
                // They may have gone on while this did not run, or be over.
                _drafts.AddRange(store.Drafts(name).Where(IsOwn));
                _over.AddRange(note.Over ?? []);
                // Whoever was there when it was interrupted may come back. An older version of the program did not know whose an agent is.
                _lost.AddRange(note.Seats.Where(s => _own != null || !s.IsAgent || _agents.Exists(a => a.Id == s.Agent)).Select(s => s with { Left = s.Left ?? DateTime.UtcNow, Own = s.Own.Length > 0 ? s.Own : s.Name }));
                // Whoever wants to come in does so in a moment.
                WaitForSomebody();
            }
        }
        catch { _socket.Dispose(); _held.Dispose(); throw; }
        _ = Task.Run(() => Run(Accept));
        _ = Task.Run(() => Run(WriteOut));
    }

    /// <summary>
    /// Does a part of the work here. What goes wrong there in a way that nobody has thought of ends the process: it may be a mistake
    /// in here, or other files were put in the place of those of the program while it was running. All that anybody was told of is on
    /// the disk. So those who are here only miss the session for a moment, and start another process, which reads it anew.
    /// </summary>
    private async Task Run(Func<Task> part)
    {
        try { await part(); }
        catch when (_stopping) { }
        catch (Exception e)
        {
            // With other files not even this has to work.
            try { _store.Report(Name, e); Dispose(); } finally { _quit?.Invoke(1); }
        }
    }

    public string Name { get; }
    /// <summary>Is over when the session is.</summary>
    public Task End => _end.Task;
    public bool HasProject { get { lock (_lock) return _book != null; } }
    public bool CanSuspend { get { lock (_lock) return !_stopping && _book != null && _guests.Count == 0; } }

    private SessionStore.Note NoteWith(BookNote main) => new(_started, _lastNumber, [.. Members.Select(g => g.Seat!), .. _lost], main, _own, _lastDraft, _over)
    {
        Invited = _agents, LastAgent = _lastAgent, Lowered = _lowered, IsBackground = _isBackground, Keys = _keys,
    };
    private void Keep(BookNote main) => _store.Write(Name, NoteWith(main));

    private void KeepSeats()
    {
        // The work can go on without that. It is written again when somebody comes or goes.
        try { if (_book != null) Keep(_book.Note); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private async Task Accept()
    {
        while (true)
        {
            var guest = new Guest(Line.Of(await _socket.AcceptAsync()));
            // The program was renewed while this process was running. When nobody is here, whoever comes goes on with the new one.
            if (_store.Program() != _program && TrySuspend()) { guest.Line.Dispose(); return; }
            _ = Task.Run(() => Run(() => Serve(guest)));
        }
    }

    private async Task Serve(Guest g)
    {
        try
        {
            while (await g.Line.Read() is { } m)
            {
                await Learn(g, m);
                lock (_lock)
                {
                    if (_stopping) return;
                    // Nobody is too slow for ever.
                    if (m.Kind == Say.Submit && _first != null && _first != g) _waiting.Add((g, m)); else Try(g, m);
                }
            }
        }
        finally
        {
            lock (_lock)
            {
                if (_hold == g) _hold = null;
                if (!_stopping) Lose(g);
                // It does not stand at the door any more.
                if (!_stopping) foreach (var q in _questions.Where(q => q.By == g).ToList()) Close(q);
                foreach (var held in g.Holds.Values) held.Dispose();
                g.Holds.Clear();
            }
            g.Line.Dispose();
        }
    }

    private void Try(Guest g, Message m)
    {
        try { Hear(g, m); }
        // It is over for the one who has said it, and only for that one.
        catch (UnreadableException e) { No(g, $"Session {Name} received unreadable data: {(e.InnerException ?? e).Message}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var why = $"The session cannot save changes: {e.Message}";
            if (g.Seat == null) No(g, why); else g.Line.Send(Message.Of(Say.Wait, w => w.Write(why)));
        }
    }

    private static Message StateOf(BusInfo i) => Message.Of(Say.BusState, w => w.Write(i.ToText()));
    private static Message WorkOf(BusWork? work) => Message.Of(Say.BusWork, w => w.WriteWork(work));

    private void ToAll(Message m, Guest? but = null) { foreach (var g in _guests) if (g != but) g.Line.Send(m); }
    /// <summary>For those who come: they cannot. For those who are here it is over.</summary>
    private static void No(Guest g, string why) => g.Line.Send(Message.Of(Say.No, w => w.Write(why)));

    // ------------------------------------------------------------ who is there

    private void TellPeople()
    {
        var m = Message.Of(Say.People, w => w.WritePeople(Everyone));
        foreach (var g in _guests.ToList()) if (g.IsApp) TellPeople(g); else g.Line.Send(m);
    }
    private void TellPeople(Guest g) => g.Line.Send(Message.Of(Say.People, w => w.WritePeople(EveryoneFor(g))));

    /// <summary>All who are here, and those whose line was broken not long ago.</summary>
    private List<Person> Everyone
    {
        get
        {
            var all = Members.Select(PersonOf).ToList();
            // Somebody may have closed the window and come anew.
            all.AddRange(_lost.Where(s => IsRecent(s) && all.All(p => p.Name != s.Name)).Select(s => PersonOf(s, null)));
            return all;
        }
    }
    /// <summary>The same for somebody. An app of an agent sees itself there too, and so it knows what it may do. Nobody else sees it.</summary>
    private List<Person> EveryoneFor(Guest g) => g.IsApp ? [.. Everyone, PersonOf(g)] : Everyone;

    /// <summary>Their line has not been broken for so long that nobody expects them any more.</summary>
    private static bool IsRecent(SessionStore.Seat lost) => lost.Left > DateTime.UtcNow.AddHours(-1);
    private Person PersonOf(Guest g) => PersonOf(g.Seat!, g);
    private Person PersonOf(SessionStore.Seat s, Guest? g)
    {
        var p = new Person(s.Number, s.Name, s.Ui, g?.At ?? "", g?.Where ?? "") { Own = s.Own, Selected = g?.Selected ?? [], Away = s.Left, Right = s.Right, RightBy = s.RightBy };
        if (!s.IsAgent) return p;
        if (NoteOf(s) is not { } a) return p with { Owner = g?.Known?.Owner, Bus = BusRight.None, Level = new(s.Right, BusRight.None) };
        // An agent is seen where its app works.
        if (g is { IsApp: false } && _apps.FindLast(one => one.Agent == a.Id && one.IsWithAgent && one.State != AgentAppState.Asked) is { What: var what }) p = p with { At = what.Device, Where = $"the app {what}" };
        var may = MayOf(g, a);
        return p with { Owner = a.Owner, Right = may.Project, Bus = may.Bus, Level = a.Level, RightBy = a.LevelBy, LoadsFreely = a.LoadsFreely };
    }

    /// <summary>A place for one more: a lane that nobody has.</summary>
    private int? FreeLane()
    {
        for (var isLast = false; ; isLast = true)
        {
            var used = _guests.Select(g => g.Seat!.Lane).Concat(_lost.Select(s => s.Lane)).ToHashSet();
            if (Enumerable.Range(0, Lanes).Where(l => !used.Contains(l)).Select(l => (int?)l).FirstOrDefault() is { } free) return free;
            if (isLast || _lost.MinBy(s => s.Left) is not { } oldest) return null;
            _lost.Remove(oldest);
            ForgetAgents();
        }
    }

    private string FreeName(string name)
    {
        var own = name;
        for (var i = 2; Members.Any(g => g.Seat!.Name == own); i++) own = $"{name} {i}";
        return own;
    }

    private void Lose(Guest g)
    {
        if (!_guests.Remove(g)) return;
        // The window has its app no more, and nobody comes back as that.
        if (!g.IsApp) _lost.Add(g.Seat! with { Left = DateTime.UtcNow });
        Gone(g);
    }

    private void Gone(Guest g)
    {
        // Whoever was working with devices does not any more.
        _bus.Rest(g.Seat!.Number);
        _waiting.RemoveAll(w => w.Guest == g);
        if (_first == g) GoOn();
        // A question of somebody else waits, whoever goes. Those who are left see that it is up to them now.
        foreach (var q in _questions.Where(q => q.By == g).ToList()) Close(q);
        EndAppsOf(g);
        ForgetAgents();
        Settle();
        KeepSeats();
        TellPeople();
        WaitForSomebody();
    }

    /// <summary>
    /// Nobody may be here. A session that an agent has begun ends then, unless something in it waits for a person. Its process
    /// goes in any case, and so does that of a draft. Whoever comes starts it again.
    /// </summary>
    private void WaitForSomebody()
    {
        if (!_isBackground && _own == null || _guests.Count > 0 || _stopping) return;
        var now = ++_alone;
        _ = Run(async () =>
        {
            await Task.Delay(_store.MostAlone).ConfigureAwait(false);
            lock (_lock)
            {
                if (_stopping || _alone != now || !CanSuspend) return;
                // When it cannot be removed now, it only goes to sleep, as any other session does.
                if (_isBackground && !_book!.IsChanged && _drafts.Count == 0)
                    try { Finish(DraftState.Gone, "All members have left."); return; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            TrySuspend();
        });
    }
    private int _alone;
    /// <summary>An agent has begun this session, and not a person.</summary>
    private bool _isBackground;

    // ------------------------------------------------------------ what is said

    private void Hear(Guest g, Message m)
    {
        using var r = m.Open();
        if (g.Seat is { } seat) { if (_guests.Contains(g)) Hear(g, seat, m.Kind, r); return; }
        switch (m.Kind)
        {
            case Say.Ask when _book is { Note: var n } b:
                var info = new SessionInfo(Name, n.Project, n.Path, b.IsChanged, _started, [.. Members.Select(PersonOf)], true) { IsBackground = _isBackground, Waiting = _drafts.Count };
                g.Line.Send(Message.Of(Say.Info, w => { w.WriteInfo(info); w.WriteMore(info); }));
                break;
            case Say.Begin or Say.Attach or Say.Return or Say.Knock or Say.Open or Say.Make:
                var isNew = m.Kind is Say.Begin or Say.Open or Say.Make;
                if (r.ReadInt32() is var version && version != Message.Version) Differ(g, version);
                else if (g.IsAway) No(g, CannotAsk);
                else if (isNew && (_book != null || _isOpening)) No(g, $"Session {Name} already exists.");
                else if (!isNew && _book == null) No(g, $"Session {Name} has no project yet.");
                else switch (m.Kind)
                {
                    case Say.Begin: Begin(g, r); break;
                    case Say.Attach: Welcome(g, r); break;
                    case Say.Return: Return(g, r, _book!); break;
                    case Say.Knock: Knock(g, r.ReadString(), r.ReadOptional()); break;
                    case Say.Open: Open(g, r); break;
                    default: Make(g, r); break;
                }
                break;
            case Say.Who when _own == null && _book != null: TellWho(g, r); break;
            case Say.DraftIs when _own == null: Know(r.ReadDraft(), r.ReadOptional()); break;
            // Only its session says these to a draft.
            case Say.Hold when _own != null && _hold == null && r.ReadOptional() == Key:
                _hold = g;
                g.Line.Send(Message.Of(Say.Held, w => w.Write(_book!.Count)));
                break;
            case Say.Over when _own != null && r.ReadOptional() == Key:
                var (state, words) = ((DraftState)r.ReadByte(), r.ReadString());
                if (state is DraftState.Taken or DraftState.Gone) { Finish(state, words, g); break; }
                Change(_own with { State = state, Since = DateTime.Now, Words = words });
                g.Line.Send(Message.Of(Say.DraftIs, w => w.WriteDraft(_own)));
                break;
        }
    }

    /// <summary>Somebody comes with another version of the program. When it is newer, and nobody is here, the session goes on in that one.</summary>
    private void Differ(Guest g, int version)
    {
        if (version < Message.Version) { No(g, $"Session {Name} is running in a newer version of the program."); return; }
        if (_guests.Count > 0)
        {
            No(g, $"Session {Name} is running in an older version of the program and is in use by {string.Join(", ", _guests.Select(o => o.Seat!.Name))}. It can continue in this version after all members have left.");
            return;
        }
        // The connection to the bus is ended too, and what it tells then needs the lock.
        _ = Task.Run(() => Run(() => { TrySuspend(); g.Line.Dispose(); return Task.CompletedTask; }));
    }

    private void Hear(Guest g, SessionStore.Seat p, Say kind, BinaryReader r)
    {
        var book = _book!;
        g.Used = Environment.TickCount64;
        switch (kind)
        {
            case Say.Submit: Submit(g, p, r, book); break;
            case Say.Lock: Lock(g, p, r, book); break;
            case Say.Save: Save(g, p, r, book); break;
            case Say.Write: Write(g, p, r, book); break;
            case Say.Look:
                (g.At, g.Where, g.Selected) = (r.ReadString(), r.ReadString(), r.ReadNames());
                TellPeople();
                break;
            case Say.Leave:
                _guests.Remove(g);
                Gone(g);
                break;
            case Say.Known: g.KnowsRight = true; break;
            case Say.NewDraft: Begin(g, p, r.ReadString()); break;
            case Say.Allow or Say.Invite or Say.TakeOver or Say.Answer or Say.Ready or Say.Hold or Say.Decide or Say.End or Say.App or Say.AppIs or Say.AppEnd or Say.Sync: Do(g, p, kind, r); break;
            case Say.AppDone: HasDone(r.ReadInt32(), g, r.ReadOptional(), r.ReadOptional()); break;
            case >= Say.BusOpen: HearOfBus(g, p, kind, r); break;
        }
    }

    /// <param name="state">What has become of it, when it is a draft.</param>
    /// <param name="why">Who has ended it, and why.</param>
    /// <param name="by">Who has asked for that without being in it.</param>
    /// <exception cref="IOException">The session cannot be removed now. Nothing has happened to it, and it goes on.</exception>
    private void Finish(DraftState state, string why, Guest? by = null)
    {
        // Without its note the session is gone for everybody, so that goes first, while all is as it was. Behind this line
        // nothing may keep the process from going: one that has stopped half cannot be reached, and cannot be ended either.
        _store.Forget(Name);
        _stopping = true;
        _new.Writer.TryComplete();
        _book!.Dispose();
        _store.Clear(Name, NoteWith(_book.Note));
        // They have to hear it before the process is gone.
        var guests = _guests.ToList();
        if (by != null) guests.Add(by);
        var drafts = _drafts.ToList();
        foreach (var g in guests) g.Line.Send(Message.Of(Say.Ended, w => w.Write(why)));
        _guests.Clear();
        _socket.Dispose();
        _store.Release(Name, _held, true);
        if (_own != null) Tell(_own with { State = state, Since = DateTime.Now, Words = why });
        Task.Run(async () =>
        {
            foreach (var one in guests) one.Line.Finish();
            // Nobody could take them over any more.
            foreach (var d in drafts) try { _store.Close(d, _keys.GetValueOrDefault(d.Number), DraftState.Gone, why); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            await _telling;
            await _bus.DisposeAsync();
            _end.TrySetResult();
        });
    }

    // ------------------------------------------------------------ steps

    private void Submit(Guest g, SessionStore.Seat p, BinaryReader r, SessionBook book)
    {
        // The program there does not let them do it, so this is one that has gone wrong. What was done before they had heard of it still counts.
        if (!p.IsAgent && p.Right != Right.Work && g.KnowsRight) { No(g, $"Changing the project of session {Name} requires full access."); return; }
        var (turn, known, count) = (r.ReadInt32(), r.ReadInt64(), r.ReadInt32());
        var now = DateTime.UtcNow;
        var said = new List<Entry>();
        for (; count > 0; count--) said.Add(Entry.Of((EntryKind)r.ReadByte(), now, p.Number, p.Name, r.ReadData()));
        Entry[] all = [.. said];
        if (g.IsAway) { g.Line.Send(Message.Of(Say.Wait, w => w.Write(CannotAsk))); return; }
        // For an agent a new level counts at once.
        if ((p.IsAgent || g.IsApp) && WhyNotStep(g, p, all) is { } why) { g.Line.Send(Message.Of(Say.Refused, w => { w.Write(turn); w.Write(why); })); return; }
        g.App?.Did = DateTime.UtcNow;
        if (_hold != null) { g.Line.Send(Message.Of(Say.Wait, w => w.Write("The draft is being reviewed."))); return; }
        // Only what was done to the project as it is now fits to it.
        if (known != book.Count) { Late(g, turn, book); return; }
        // What a step is, the session says, and not whoever hands it in. With a password every step is sealed, and without
        // one none is: else the others could not read it, or anybody could. Another password comes its own way, where it is
        // looked at who may give one. Only one that knows the project as it is now knows which of the two it is.
        var kind = book.Note.Salt == null ? EntryKind.Step : EntryKind.Sealed;
        if (Array.Exists(all, e => e.Kind != kind)) { No(g, $"Session {Name} does not accept a step of this kind."); return; }
        // One that nobody can read would put all the others out, and nobody could come in any more. What is sealed cannot be looked into here.
        if (kind == EntryKind.Step) foreach (var e in all) Batch.Of(e.Contents.ToArray());
        _store.Writing?.Invoke();
        book.Add(all);
        g.Lates = 0;
        _new.Writer.TryWrite(true);
        if (_first == g) GoOn();
    }

    private void Late(Guest g, int turn, SessionBook book)
    {
        g.Line.Send(Message.Of(Say.Late, w => { w.Write(turn); w.Write(book.Count); }));
        if (++g.Lates < Patience || _first != null) return;
        // The next time it is taken for certain, unless it does not come at all.
        (_first, g.Lates) = (g, 0);
        var now = ++_turn;
        _ = Run(async () =>
        {
            await Task.Delay(Turn).ConfigureAwait(false);
            lock (_lock) if (_turn == now && !_stopping) GoOn();
        });
    }

    /// <summary>Nobody waits for someone any more.</summary>
    private void GoOn()
    {
        (_first, _turn) = (null, _turn + 1);
        var all = _waiting.ToList();
        _waiting.Clear();
        foreach (var (g, m) in all) Try(g, m);
    }

    /// <summary>The steps are told to the others, and to who has done them, when they are on the disk.</summary>
    private async Task WriteOut()
    {
        await foreach (var _ in _new.Reader.ReadAllAsync())
        {
            Exception? error = null;
            SessionBook book;
            Microsoft.Win32.SafeHandles.SafeFileHandle file;
            long count;
            lock (_lock)
            {
                if (_stopping) return;
                book = _book!;
                (file, count) = book.Written;
            }
            try { _store.Writing?.Invoke(); RandomAccess.FlushToDisk(file); }
            // The steps have got another file in the meantime.
            catch (ObjectDisposedException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = e; }
            lock (_lock)
            {
                if (_stopping) return;
                if (error == null) book.Keep(count);
                else
                {
                    // Nobody has heard of them. They are sent again after a while.
                    book.Drop();
                    ToAll(Message.Of(Say.Wait, w => w.Write($"The session cannot save changes: {error.Message}")));
                }
                foreach (var g in _guests) Tell(g, book);
            }
        }
    }

    /// <summary>Tells someone of all steps that are on the disk and that they do not know yet.</summary>
    private static void Tell(Guest g, SessionBook book)
    {
        while (g.Told < book.Safe)
        {
            var e = book[g.Told];
            if (e.Person != g.Seat!.Number) { g.Line.Send(new(Say.Came, e.All)); g.Told++; continue; }
            var own = 0;
            for (; g.Told < book.Safe && book[g.Told].Person == g.Seat.Number; g.Told++) own++;
            g.Line.Send(Message.Of(Say.Done, w => w.Write(own)));
        }
    }

    // ------------------------------------------------------------ coming and coming back

    /// <summary>Somebody comes into the session.</summary>
    private void Welcome(Guest g, BinaryReader r)
    {
        var (name, ui, hasPassword, code) = (r.ReadString(), r.ReadString(), r.ReadBoolean(), r.ReadOptional());
        // They come again when they know the password. Until then nobody sees them come and go.
        if (!hasPassword && _book!.Note.Salt != null) { g.Line.Send(Message.Of(Say.Key, w => w.WriteOptional(null))); return; }
        if (Lane(g) is not { } lane) return;
        if (SeatFor(g, name, ui, lane, code) is not { } seat) { No(g, "An agent comes into a draft only through the session of the draft."); return; }
        g.Told = _book!.Safe;
        Come(g, seat);
        Greet(g, _book, true);
    }

    /// <summary>Somebody is here from now on.</summary>
    private void Come(Guest g, SessionStore.Seat seat)
    {
        g.Seat = seat;
        if (g.App is { } app) app.There = g;
        g.May = NoteOf(seat) is { } note ? MayOf(g, note) : default;
        g.Used = Environment.TickCount64;
        _guests.Add(g);
        Settle();
        KeepSeats();
    }

    private int? Lane(Guest g)
    {
        if (FreeLane() is { } lane) return lane;
        No(g, $"Session {Name} already has {Lanes} members.");
        return null;
    }

    /// <summary>Somebody brings the project, or the copy of it for a draft.</summary>
    private void Begin(Guest g, BinaryReader r)
    {
        var (name, ui) = (r.ReadString(), r.ReadString());
        r.ReadOptional();
        var note = new BookNote(r.ReadString(), r.ReadOptional(), r.ReadBoolean(), r.ReadString(), r.ReadOptional());
        var project = r.ReadData()!;
        var draft = r.ReadBoolean() ? r.ReadDraft() : null;
        // Whatever an agent brings here, nobody would know where it comes from.
        if (draft == null && Person.IsAgentAt(ui)) { No(g, "An agent cannot bring a project. The session opens the file itself."); return; }
        if (draft != null && g.Known?.Key == null) { No(g, $"Session {draft.Session} has no such draft."); return; }
        if (Lane(g) is not { } lane) return;
        _started = DateTime.Now;
        if (draft != null) (_own, _keys) = (draft, new() { [draft.Number] = g.Known!.Key! });
        _book = SessionBook.New(_store.FilesOf(Name), note, project, []);
        g.Told = _book.Safe;
        Come(g, SeatFor(g, name, ui, lane, null)!);
        try { Keep(_book.Note); }
        catch { _guests.Remove(g); _book.Dispose(); (g.Seat, _book, _own) = (null, null, null); throw; }
        if (_own != null) Tell(_own);
        Greet(g, _book, false);
    }

    private static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>A place for who has just come. The session says who that is, and what they may do.</summary>
    /// <param name="code">The invitation that an agent has come with.</param>
    /// <returns>Null when it cannot be known who that is.</returns>
    private SessionStore.Seat? SeatFor(Guest g, string name, string ui, int lane, string? code)
    {
        var seat = new SessionStore.Seat(NewToken(), ++_lastNumber, "", ui, lane) { Own = name };
        if (_own is { } own && g.Known is { } known)
        {
            // An app of an agent has the name of the agent, though that is here too.
            g.IsApp = known.IsApp;
            return seat with { Name = known.IsApp ? known.Name : FreeName(known.Name), Own = known.Own, Ui = known.Ui, There = known.Token, Right = known.In(own) };
        }
        if (code != null && _apps.Find(a => a.Token == code && a.There == null && a.Draft == 0) is { } app)
        {
            (g.App, g.IsApp) = (app, true);
            return SeatOf(app, seat);
        }
        if (!seat.IsAgent)
        {
            seat = seat with { Name = FreeName(name) };
            // Who is not in the session of a draft can only look at the draft.
            if (_own != null) return seat with { Right = Right.Look };
            return LoweredTo(name) is { } low ? seat with { Right = low.Right, RightBy = low.By } : seat;
        }
        if (_own != null) return null;
        var agent = Arrive(name, code);
        return seat with { Name = agent.FullName, Own = agent.Name, Agent = agent.Id };
    }

    private void Return(Guest g, BinaryReader r, SessionBook book)
    {
        var (token, started, known) = (r.ReadString(), r.ReadInt64(), r.ReadInt64());
        if (started != _started.Ticks) { No(g, $"Session {Name} has ended. Another session now has this name."); return; }
        // The line may be broken at the other end only.
        if (_guests.Find(o => o.Seat!.Token == token) is { } same) { same.Line.Dispose(); Lose(same); }
        if (_lost.Find(s => s.Token == token) is not { } seat) { No(g, $"The connection to session {Name} was interrupted for too long."); return; }
        if (known > book.Count) { No(g, $"The log of session {Name} was damaged. The local project contains changes that are missing in the session."); return; }
        if (known < book.Note.First) { No(g, $"Session {Name} no longer has the steps made in the meantime."); return; }
        // The log does not have the first password of a project, see Lock.
        if (known < book.Count && book[known].IsSilent) { No(g, $"The project of session {Name} is now protected by a password. Attach again and enter it."); return; }
        _lost.Remove(seat);
        g.Told = known;
        Come(g, seat.IsAgent && _own == null ? ComeBack(seat) : seat with { Left = null, Name = FreeName(seat.Name) });
        g.Line.Send(Message.Of(Say.Back, w =>
        {
            w.Write(_run);
            w.Write(book.IsChanged);
            w.WriteOptional(book.Note.Path);
            w.Write(book.Safe);
        }));
        Tell(g, book);
        Greet(g);
    }

    /// <summary>Tells somebody who has come of the project, and of all the rest.</summary>
    /// <param name="hasToKnow">They have not brought the project themselves.</param>
    private void Greet(Guest g, SessionBook book, bool hasToKnow)
    {
        var (seat, may) = (g.Seat!, PersonOf(g).May);
        g.Line.Send(Message.Of(Say.Welcome, w =>
        {
            w.Write(seat.Number);
            w.Write(seat.Token);
            w.Write(seat.Lane);
            w.Write(_run);
            w.WriteLevel(may);
            w.WritePeople(EveryoneFor(g));
            w.Write(book.IsChanged);
            w.WriteOptional(book.Note.Path);
            w.Write(_started.Ticks);
            w.WriteOptional(book.Note.Salt);
            w.WriteData(hasToKnow ? book.Project : null);
            w.WriteOptional(book.Note.Highest);
            w.Write(book.Note.Base);
            w.Write((int)(book.Safe - book.Note.Base));
            for (var n = book.Note.Base; n < book.Safe; n++) w.WriteData(book[n].All);
            w.Write(_own != null);
            if (_own != null) w.WriteDraft(_own);
        }));
        Greet(g);
    }

    private void Greet(Guest g)
    {
        TellPeople();
        if (_own != null) g.Line.Send(Message.Of(Say.DraftIs, w => w.WriteDraft(_own)));
        else { g.Line.Send(AllDrafts); g.Line.Send(AllApps); }
        if (_book!.Damage is { } d) g.Line.Send(Message.Of(Say.Missing, w => { w.Write(d.Since.Ticks); w.Write(d.Kept); w.WriteOptional(d.Newer); }));
        if (IsAskable(g)) foreach (var q in _questions) g.Line.Send(Message.Of(Say.Question, w => w.WriteQuestion(q.Question)));
        TellHeard(g);
        g.Line.Send(StateOf(_bus.Info));
        g.Line.Send(WorkOf(_bus.Work));
    }

    // ------------------------------------------------------------ stopping

    /// <summary>Leave the session on disk for the next attach. Check for new clients under the same lock.</summary>
    public bool TrySuspend() => Stop(onlyIfIdle: true);

    public void Dispose() => Stop(onlyIfIdle: false);

    private bool Stop(bool onlyIfIdle)
    {
        lock (_lock)
        {
            if (_stopping || (onlyIfIdle && !CanSuspend)) return false;
            _stopping = true;
            _new.Writer.TryComplete();
            _socket.Dispose();
            foreach (var g in _guests) g.Line.Dispose();
            if (_book != null)
            {
                KeepSeats();
                try { RandomAccess.FlushToDisk(_book.Written.File); } catch (IOException) { }
                _book.Dispose();
            }
            _store.Release(Name, _held, _book == null);
        }
        _bus.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
        _end.TrySetResult();
        return true;
    }
}
