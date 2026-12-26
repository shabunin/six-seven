using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>
/// Drafts, and the proposals of agents, which are drafts too. Each is a session of its own with its own process. Who may do
/// what in it, and what becomes of it, is said by the session that it belongs to. Both know a key that nobody else knows.
/// </summary>
public sealed partial class SessionServer
{
    /// <summary>What a session says to its draft of somebody who has come there.</summary>
    /// <param name="Token">By that the draft asks for them again.</param>
    /// <param name="Agent">Which agent of the session it is, 0 for a person.</param>
    /// <param name="Key">What a new draft and its session know each other by.</param>
    /// <param name="IsApp">It is an app that an agent works in. When the agent has lent it to a person, it counts as that person here.</param>
    private sealed record Known(string Token, string Name, string Own, string Ui, string? Owner, Right Right, int Agent, string? Key, bool IsApp)
    {
        /// <summary>
        /// What they may do in a draft. An agent whose changes are proposals works in its own ones, and in what its owner has begun.
        /// </summary>
        public Right In(Draft draft) => Right == Right.Look ? Right.Look
            : Right == Right.Work || Agent == 0 || draft.Agent == Agent || draft.Agent == 0 && Owner != null && draft.Owner == Owner ? Right.Work : Right.Look;
    }

    /// <summary>What this is a draft of, and how far it is. Null when it is none.</summary>
    private Draft? _own;
    /// <summary>The one for whom nothing is done in this draft just now.</summary>
    private Guest? _hold;
    /// <summary>The session that this is a draft of is told one thing after the other.</summary>
    private Task _telling = Task.CompletedTask;
    /// <summary>The drafts that belong to this session, and what has become of the last ones that are over.</summary>
    private readonly List<Draft> _drafts = [], _over = [];
    private int _lastDraft;
    /// <summary>The keys of the drafts, by their numbers. A draft has only its own one.</summary>
    private Dictionary<int, string> _keys = [];
    /// <summary>Those whose process has not asked for its key yet, and the number of who has begun them. It gets that once.</summary>
    private readonly Dictionary<int, int> _keyless = [];
    private string? Key => _own is { } d ? _keys.GetValueOrDefault(d.Number) : null;

    private string CannotAsk => $"The session {SessionStore.SessionOf(Name)} cannot be asked now who that is.";
    private const string NotYours = "You may not change this draft. An agent works in its own proposals and in the drafts of its owner.";

    /// <summary>Whether a draft is one of this session, and not of an older one with the same name.</summary>
    private bool IsOwn(Draft d) => _own == null && d.Session == Name && d.Begun == _started.Ticks;

    // ------------------------------------------------------------ in a draft

    /// <summary>
    /// A draft asks its session who somebody is, before it does what they want. That is done for each step, as what they may do can
    /// be something else by now.
    /// </summary>
    private async Task Learn(Guest g, Message m)
    {
        if (SessionStore.SessionOf(Name) is not { } session) return;
        string? token;
        lock (_lock) { if (_stopping || !(g.Seat == null ? m.Kind is Say.Begin or Say.Attach or Say.Return : m.Kind is Say.Submit or Say.Ready or Say.End)) return; token = TokenOf(g, m); }
        (g.IsAway, g.Known) = (false, null);
        if (token == null) return;
        var number = int.Parse(Name[(Name.LastIndexOf('+') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        try { g.Known = await Task.Run(() => Ask(session, token, number)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { g.IsAway = true; }
        lock (_lock)
        {
            if (_stopping || g.Known is not { } known || _own is not { } draft) return;
            // Its agent may belong to somebody now, or have another name.
            if (known.Agent != 0 && known.Agent == draft.Agent && (known.Name, known.Owner) != (draft.By, draft.Owner)) Change(draft with { By = known.Name, Owner = known.Owner });
            if (g.Seat is not { } now || (now.Right, now.Own, now.Ui) == (known.In(draft), known.Own, known.Ui)) return;
            g.Seat = now with { Right = known.In(draft), Own = known.Own, Ui = known.Ui, Name = known.Own == now.Own ? now.Name : known.Name };
            TellPeople();
        }
    }

    /// <summary>What the one who has said something is known by in the session of this draft.</summary>
    private string? TokenOf(Guest g, Message m)
    {
        if (g.Seat is { } seat) return seat.There;
        using var r = m.Open();
        try
        {
            if (r.ReadInt32() != Message.Version) return null;
            var first = r.ReadString();
            // Who comes back has a place here.
            if (m.Kind == Say.Return) return _guests.Select(o => o.Seat!).Concat(_lost).FirstOrDefault(s => s.Token == first)?.There;
            r.ReadString();
            if (m.Kind == Say.Attach) r.ReadBoolean();
            return r.ReadOptional();
        }
        // They hear of it when it is to be done.
        catch (UnreadableException) { return null; }
    }

    private Known? Ask(string session, string token, int number)
    {
        using var line = _store.Reach(session);
        line.Send(Message.Of(Say.Who, w => { w.Write(token); w.Write(number); }));
        if (line.Answer(TimeSpan.FromSeconds(20)) is not { Kind: Say.IsWho } m) throw new IOException($"The session {session} does not answer.");
        using var r = m.Open();
        return r.ReadBoolean() ? new(token, r.ReadString(), r.ReadString(), r.ReadString(), r.ReadOptional(), (Right)r.ReadByte(), r.ReadInt32(), r.ReadOptional(), r.ReadBoolean()) : null;
    }

    /// <summary>This draft is something else from now on.</summary>
    private void Change(Draft now)
    {
        _own = now;
        KeepSeats();
        ToAll(Message.Of(Say.DraftIs, w => w.WriteDraft(now)));
        Tell(now);
    }

    /// <summary>Tells the session what its draft is now. When it does not run, it looks for itself later.</summary>
    private void Tell(Draft now)
    {
        var key = Key;
        _telling = _telling.ContinueWith(_ => { try { _store.Tell(now.Session, Message.Of(Say.DraftIs, w => { w.WriteDraft(now); w.WriteOptional(key); })); } catch (IOException) { } }, TaskScheduler.Default);
    }

    private void SetReady(Guest g, SessionStore.Seat p, bool isReady, string words)
    {
        if (_own is not { } draft) throw new NotAllowedException("This is not a draft.");
        if (g.Seat!.Right != Right.Work) throw new NotAllowedException(NotYours);
        Change(draft with { State = isReady ? DraftState.Ready : DraftState.Open, Since = DateTime.Now, Words = words.Trim() });
    }

    private void EndBy(Guest g, SessionStore.Seat p)
    {
        if (_own is not { } draft)
        {
            if (!p.CanAllow) throw new NotAllowedException("Only somebody who may change the project can end the session.");
            Finish(DraftState.Gone, $"{p.Name} has ended the session.");
            return;
        }
        // From in here only one's own is thrown away. For the rest the session has to know who is asked.
        var isOwn = g.Known is { } k && (k.Agent != 0 ? k.Agent == draft.Agent : k.Own == draft.Owner || draft.Agent == 0 && k.Right == Right.Work);
        if (!isOwn) throw new NotAllowedException(g.IsAway ? CannotAsk : $"What becomes of this draft is said in the session {draft.Session}.");
        Finish(DraftState.Gone, WordsOf(draft, DraftState.Gone, p, ""));
    }

    // ------------------------------------------------------------ in the session

    /// <summary>A draft wants to know who somebody is.</summary>
    private void TellWho(Guest g, BinaryReader r)
    {
        var (token, number) = (r.ReadString(), r.ReadInt32());
        // An app that works in this draft. It asks before each step.
        var app = _apps.Find(a => a.Token == token && a.Draft == number);
        var there = _guests.Find(o => o.Seat!.Token == token);
        var seat = app != null ? SeatOf(app, new(token, 0, "", "agent", 0)) : there?.Seat ?? _lost.Find(s => s.Token == token);
        app?.Did = DateTime.UtcNow;
        g.Line.Send(Message.Of(Say.IsWho, w =>
        {
            w.Write(seat != null);
            if (seat == null) return;
            var p = PersonOf(seat, there);
            w.Write(p.Name);
            w.Write(p.Own);
            w.Write(p.Ui);
            w.WriteOptional(p.Owner);
            w.Write((byte)(app != null && NoteOf(seat) is { } note ? MayOf(app, note).Project : p.Right));
            w.Write(seat.Agent);
            w.WriteOptional(_keyless.TryGetValue(number, out var by) && by == seat.Number && _keyless.Remove(number) ? _keys.GetValueOrDefault(number) : null);
            w.Write(app != null);
        }));
    }

    /// <summary>Somebody wants to make a draft, and has the project for it.</summary>
    private void Begin(Guest g, SessionStore.Seat p, string about)
    {
        var why = _own != null ? "This is a draft already. Another one is made of the project itself."
            : RightOf(p) == Right.Look ? "You can only look in this session."
            : _drafts.Count >= MostDrafts ? $"There are {MostDrafts} drafts and proposals already. Decide on some of them first." : null;
        Draft? draft = null;
        if (why == null)
        {
            // There may be one that is left of an older session.
            do _lastDraft++; while (_store.Exists(SessionStore.NameOfDraft(Name, _lastDraft)));
            _keys[_lastDraft] = NewToken();
            _keyless[_lastDraft] = p.Number;
            draft = new(_lastDraft, Name, _started.Ticks, p.Number, p.Name, p.Ui, about, DateTime.Now) { Owner = p.IsAgent ? NoteOf(p)?.Owner : p.Own, Agent = p.Agent };
            KeepSeats();
        }
        g.Line.Send(Message.Of(Say.MayDraft, w => { w.WriteOptional(why); if (draft != null) w.WriteDraft(draft); }));
    }

    /// <summary>A draft with the name that its agent has now.</summary>
    private Draft Named(Draft d) => AgentOf(d.Agent) is { } a ? d with { By = a.FullName, Owner = a.Owner } : d;

    /// <summary>A draft tells what it is now. Nobody else can say that of it.</summary>
    private void Know(Draft d, string? key)
    {
        // Only one of an older version of the program has no key. The list has it since this process began.
        if (!IsOwn(d) || _keys.GetValueOrDefault(d.Number) != key || key == null && !_drafts.Exists(o => o.Number == d.Number)) return;
        d = Named(d);
        _drafts.RemoveAll(o => o.Number == d.Number);
        if (!d.IsOver) _drafts.Add(d);
        else
        {
            _over.Add(d);
            if (_over.Count > MostOver) _over.RemoveAt(0);
            _keys.Remove(d.Number);
            foreach (var a in _apps.Where(a => a.Draft == d.Number).ToList()) Close(a, $"The proposal that the app worked in is over. {d.Words}".TrimEnd());
            KeepSeats();
            // Nothing waits here any more.
            WaitForSomebody();
        }
        ToAll(AllDrafts);
    }

    private Message AllDrafts => Message.Of(Say.Drafts, w => { w.Write(_drafts.Count + _over.Count); foreach (var d in _drafts.OrderBy(d => d.Number).Concat(_over)) w.WriteDraft(d); });

    private Draft DraftOf(int number) => _drafts.Find(d => d.Number == number) ?? throw new NotAllowedException(_over.Find(d => d.Number == number) is { Words.Length: > 0 } over ? $"The draft {over.Name} is over. {over.Words}" : "The draft is over already.");

    /// <summary>Whether somebody may say what becomes of a draft.</summary>
    private void CheckDecides(SessionStore.Seat p, Draft d, DraftState state)
    {
        // Whoever has made it can take it away again, and so can the owner of an agent.
        if (state == DraftState.Gone && (p.IsAgent ? p.Agent == d.Agent : d.Owner == p.Own)) return;
        // What a person has made is for everybody to take over who may change the project.
        CheckDecides(p, d.IsOfAgent ? d.Owner : null, $"what {d.By} proposes");
    }

    /// <summary>Somebody looks at a draft to decide on it. Nothing more is done in it, until that is given back.</summary>
    private void Hold(Guest g, SessionStore.Seat p, int id, int number, bool isHeld)
    {
        if (g.Holds.Remove(number, out var before)) before.Dispose();
        if (!isHeld) { Result(g, id, null); return; }
        var draft = DraftOf(number);
        CheckDecides(p, draft, DraftState.Taken);
        var key = _keys.GetValueOrDefault(number);
        _ = Run(async () =>
        {
            Line? line = null;
            var (steps, why) = (0L, (string?)null);
            // It may have to be started for that.
            try { (line, steps) = await Task.Run(() => _store.Hold(draft.Name, key)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = e.Message; }
            lock (_lock)
            {
                if (line != null) { if (_stopping || !_guests.Contains(g)) { line.Dispose(); return; } g.Holds[number] = line; }
                Result(g, id, why, $"{steps}");
            }
        });
    }

    /// <summary>Somebody says what becomes of a draft. The draft does that, and tells it here.</summary>
    /// <param name="words">What was taken over of it, or why it is not wanted.</param>
    private void Decide(Guest g, SessionStore.Seat p, int id, int number, DraftState state, string words)
    {
        if (!Enum.IsDefined(state)) throw new NotAllowedException("A draft cannot be that.");
        var draft = DraftOf(number);
        CheckDecides(p, draft, state);
        var (key, said) = (_keys.GetValueOrDefault(number), WordsOf(draft, state, p, words.Trim()));
        _ = Run(async () =>
        {
            string? why = null;
            try { await Task.Run(() => _store.Close(draft, key, state, said)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = e.Message; }
            lock (_lock)
            {
                if (_stopping) return;
                if (g.Holds.Remove(number, out var held)) held.Dispose();
                // The draft tells the same in a moment. Whoever gets the answer finds it so already.
                if (why == null) Know(draft with { State = state, Since = DateTime.Now, Words = said }, key);
                Result(g, id, why);
            }
        });
    }

    /// <summary>What has become of a draft, for whoever has made it.</summary>
    private static string WordsOf(Draft d, DraftState state, SessionStore.Seat p, string words)
    {
        var more = words.Length > 0 ? $": {words}" : ".";
        return state switch
        {
            DraftState.Taken => d.IsOfAgent ? $"{p.Name} has accepted it{more}" : $"{p.Name} has taken the draft over{more}",
            DraftState.Gone when !d.IsOfAgent => $"{p.Name} has thrown the draft away{more}",
            DraftState.Gone => p.IsAgent ? $"{p.Name} has withdrawn it{more}" : $"{p.Name} has rejected it{more}",
            _ when d.IsOfAgent => $"{p.Name} has accepted what is wanted until now, and it goes on{more}",
            _ => $"{p.Name} has taken over what is wanted until now, and it goes on{more}",
        };
    }
}
