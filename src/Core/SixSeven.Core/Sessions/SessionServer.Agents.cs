using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>Who may do what: people, and agents with their owners.</summary>
public sealed partial class SessionServer
{
    private const int LongestProgram = 40;

    /// <summary>The agents that the session knows, with the invitations that nobody has used yet.</summary>
    private readonly List<SessionStore.AgentNote> _agents = [];
    private int _lastAgent;
    private readonly List<SessionStore.LoweredNote> _lowered = [];

    private SessionStore.AgentNote? AgentOf(int id) => id == 0 ? null : _agents.Find(a => a.Id == id);
    private SessionStore.AgentNote? NoteOf(SessionStore.Seat s) => AgentOf(s.Agent);
    private SessionStore.AgentNote Put(SessionStore.AgentNote now)
    {
        if (_agents.FindIndex(a => a.Id == now.Id) is >= 0 and var at) _agents[at] = now; else _agents.Add(now);
        return now;
    }

    /// <summary>What somebody may do with the project now.</summary>
    private Right RightOf(SessionStore.Seat s) => NoteOf(s)?.May.Project ?? s.Right;

    /// <summary>Those who are here, and those whose line has not been broken for long.</summary>
    private IEnumerable<SessionStore.Seat> Seats => Members.Select(g => g.Seat!).Concat(_lost.Where(IsRecent));

    // ------------------------------------------------------------ names

    /// <summary>What the program of an agent calls itself, without anything that could be taken for the name of an owner.</summary>
    private static string Clean(string program)
    {
        var words = new string([.. program.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or '+' or '&' or '\'' ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = string.Join(' ', words);
        if (name.Length > LongestProgram) name = name[..LongestProgram].TrimEnd();
        return name.Length == 0 ? "Agent" : name;
    }

    /// <summary>A name that no other agent of this owner has now: "Claude Code", and then "Claude Code 2".</summary>
    /// <param name="id">Whose name it is. Its own one is free for it.</param>
    private string FreeName(string program, string? owner, int id, string before = "")
    {
        // The name of who has made a proposal stands there until somebody has decided on it.
        var used = Seats.Select(s => s.Agent).Concat(_drafts.Select(d => d.Agent)).Where(a => a != id).Select(AgentOf).OfType<SessionStore.AgentNote>().Where(a => a.Owner == owner).Select(a => a.Name).ToHashSet();
        var isSame = before == program || before.StartsWith(program + " ", StringComparison.Ordinal) && before[(program.Length + 1)..].All(char.IsAsciiDigit);
        if (isSame && !used.Contains(before)) return before;
        var name = program;
        for (var n = 2; used.Contains(name); n++) name = $"{program} {n}";
        return name;
    }

    // ------------------------------------------------------------ coming

    /// <summary>
    /// An agent has come. Who comes with an invitation that was used before is the same agent again, unless that one is still here.
    /// Then it is another one of the same owner. Who comes without any, or with one that nobody here knows, has no owner.
    /// </summary>
    private SessionStore.AgentNote Arrive(string program, string? code)
    {
        program = Clean(program);
        var all = code == null ? [] : _agents.Where(a => a.Code == code).ToList();
        // Its program may just have been ended, and then its line is broken.
        var note = all.Where(a => !Members.Any(g => g.Seat!.Agent == a.Id)).OrderByDescending(a => _lost.Where(s => s.Agent == a.Id).Select(s => s.Left).Max()).FirstOrDefault()
            ?? (all.FirstOrDefault() ?? new(0, null, null, AgentLevel.Minimal)) with { Id = ++_lastAgent, Name = "" };
        // Nobody can tell which of several it is. So it never gets more than the least of them has.
        if (all.Count > 0) note = note with { Level = all.Select(a => a.Level).Aggregate((a, b) => a.AtMost(b)), LoadsFreely = all.TrueForAll(a => a.LoadsFreely), Apps = [.. note.Apps.Where(app => all.TrueForAll(a => a.Apps.Contains(app)))] };
        return Put(note with { Name = FreeName(program, note.Owner, note.Id, note.Name) });
    }

    /// <summary>The place of an agent whose line was broken. Its program may have been started again meanwhile, and then that is another agent.</summary>
    private SessionStore.Seat ComeBack(SessionStore.Seat seat)
    {
        var note = NoteOf(seat);
        if (note == null || Members.Any(g => g.Seat!.Agent == note.Id)) note = Arrive(note?.Name ?? seat.Own, note?.Code);
        else note = Put(note with { Name = FreeName(note.Name, note.Owner, note.Id, note.Name) });
        return seat with { Left = null, Agent = note.Id, Name = note.FullName, Own = note.Name };
    }

    /// <summary>What nobody can come back as is not kept.</summary>
    private void ForgetAgents() => _agents.RemoveAll(a => a.Code == null && !_guests.Exists(g => g.Seat!.Agent == a.Id) && !_lost.Exists(s => s.Agent == a.Id) && !_drafts.Exists(d => d.Agent == a.Id) && !_apps.Exists(p => p.Agent == a.Id));

    /// <summary>
    /// What was said of a person who was here before, and comes again. It still counts, or going and coming would be a way around
    /// it. When nobody is there any more who could change it, it does not: somebody has to be able to work.
    /// </summary>
    private SessionStore.LoweredNote? LoweredTo(string own)
    {
        if (_lowered.Find(l => l.Name == own) is not { } low) return null;
        if (Seats.Any(s => s.CanAllow)) return low;
        _lowered.Remove(low);
        return null;
    }

    // ------------------------------------------------------------ rights

    /// <summary>
    /// What an agent may do follows from its owner too. This is called whenever somebody comes or goes, or when something was said
    /// about somebody. What has changed for an agent counts at once.
    /// </summary>
    private void Settle()
    {
        if (_own != null) return;
        foreach (var a in _agents.ToList())
            // With more than one window it is the least. When they are not here, it stays as it was.
            if (a.Owner != null && Members.Where(g => !g.Seat!.IsAgent && g.Seat.Own == a.Owner).Select(g => (Right?)g.Seat!.Right).Min() is { } may && may != a.OwnerMay) Put(a with { OwnerMay = may });
        foreach (var g in _guests.ToList()) if (NoteOf(g.Seat!) is { } note) Settle(g, note);
        SettleApps();
    }

    private void Settle(Guest g, SessionStore.AgentNote note)
    {
        var (before, now) = (g.May, MayOf(g, note));
        g.May = now;
        if (before != now)
        {
            // What was allowed was allowed to somebody else, so to say.
            g.Grants.Clear();
            if (before.Bus == BusRight.None) TellHeard(g);
        }
        // What somebody is still asked has not begun.
        foreach (var q in _questions.Where(q => q.By == g).ToList())
        {
            var why = q.Question.App == null ? note.May.Bus == BusRight.None ? Rights.NoBus : WhyNotOnBus(g, q.Question.Deed) : note.May.Project == Right.Look ? $"{note.FullName} can only look in this session now." : null;
            if (why != null) Close(q, why); else if (!HasToAsk(q)) Allow(q);
        }
    }

    private SessionStore.Seat SeatOf(int number) => Members.Select(g => g.Seat!).Concat(_lost).FirstOrDefault(s => s.Number == number) ?? throw new NotAllowedException("They are not in the session any more.");

    /// <summary>Another place for the same one.</summary>
    private void Change(SessionStore.Seat now)
    {
        if (_guests.Find(g => g.Seat!.Number == now.Number) is { } there) there.Seat = now;
        else if (_lost.FindIndex(s => s.Number == now.Number) is >= 0 and var at) _lost[at] = now;
    }

    /// <summary>Somebody says what another one may do.</summary>
    /// <param name="level">For a person only what it says of the project counts.</param>
    private void Allow(SessionStore.Seat by, int person, AgentLevel level, bool loadsFreely)
    {
        if (_own != null) throw new NotAllowedException($"This is a draft. What somebody may do is said in the session {_own.Session}.");
        var seat = SeatOf(person);
        loadsFreely &= level.Bus == BusRight.Ask;
        if (Rights.WhyNotAllow(PersonOf(by, null), PersonOf(seat, null), level, loadsFreely) is { } why) throw new NotAllowedException(why);
        if (NoteOf(seat) is { } note) Put(note with { Level = level, LoadsFreely = loadsFreely, LevelBy = level == note.Level ? note.LevelBy : by.Name }); else AllowPerson(by, seat, level.Project);
        Settle();
        KeepSeats();
        TellPeople();
    }

    private void AllowPerson(SessionStore.Seat by, SessionStore.Seat seat, Right right)
    {
        if (_guests.Find(g => g.Seat == seat) is { } there && seat.Right != right) there.KnowsRight = false;
        Change(seat with { Right = right, RightBy = seat.Right == right ? seat.RightBy : by.Name });
        // Who has another window where they may do more has not lost anything.
        var best = Seats.Where(s => !s.IsAgent && s.Own == seat.Own).Select(s => s.Right).DefaultIfEmpty(right).Max();
        _lowered.RemoveAll(l => l.Name == seat.Own);
        if (best != Right.Work) _lowered.Add(new(seat.Own, best, by.Name));
        // Their line may be broken, and their agents are still here.
        if (!Members.Any(g => !g.Seat!.IsAgent && g.Seat.Own == seat.Own)) foreach (var a in _agents.Where(a => a.Owner == seat.Own).ToList()) Put(a with { OwnerMay = right });
    }

    /// <summary>A person invites an agent, and is its owner from then on.</summary>
    /// <returns>With that the agent comes. It is only good for this owner.</returns>
    private string Invite(SessionStore.Seat by, AgentLevel level)
    {
        if (_own != null) throw new NotAllowedException($"This is a draft. Agents are invited to the session {_own.Session}.");
        if (by.IsAgent) throw new NotAllowedException("An agent cannot invite others.");
        if (Rights.WhyNotGive(by.Right, level) is { } why) throw new NotAllowedException(why);
        var code = NewToken();
        Put(new SessionStore.AgentNote(++_lastAgent, code, by.Own, level) { OwnerMay = by.Right });
        KeepSeats();
        return code;
    }

    /// <summary>An agent that came without an invitation belongs to somebody from now on. What it may do stays the least until its owner says more.</summary>
    private void TakeOver(SessionStore.Seat by, int agent)
    {
        if (!by.CanAllow) throw new NotAllowedException("Only somebody who may change the project can take over an agent.");
        var seat = SeatOf(agent);
        if (NoteOf(seat) is not { } note) throw new NotAllowedException($"{seat.Name} is not an agent.");
        if (note.Owner is { } owner) throw new NotAllowedException($"{note.FullName} belongs to {owner} already.");
        note = Put(note with { Owner = by.Own, OwnerMay = by.Right, Level = AgentLevel.Minimal, LoadsFreely = false, Apps = [], Name = FreeName(note.Name, by.Own, note.Id, note.Name) });
        Change(seat with { Name = note.FullName, Own = note.Name });
        for (var i = 0; i < _drafts.Count; i++) _drafts[i] = Named(_drafts[i]);
        Settle();
        KeepSeats();
        TellPeople();
        ToAll(AllDrafts);
    }

    /// <summary>Tells somebody whether what they have asked for was done.</summary>
    /// <param name="why">Why not. Null when it was.</param>
    /// <param name="value">What has come of it.</param>
    private static void Result(Guest g, int id, string? why, string? value = null) => g.Line.Send(Message.Of(Say.Result, w => { w.Write(id); w.WriteOptional(why); w.WriteOptional(value); }));

    /// <summary>Does something that somebody waits for. When it may not be, they hear why, and all goes on.</summary>
    private void Do(Guest g, SessionStore.Seat p, Say kind, BinaryReader r)
    {
        var id = r.ReadInt32();
        try
        {
            string? value = null;
            switch (kind)
            {
                case Say.Allow: Allow(p, r.ReadInt32(), r.ReadLevel(), r.ReadBoolean()); break;
                case Say.Invite: value = Invite(p, r.ReadLevel()); break;
                case Say.TakeOver: TakeOver(p, r.ReadInt32()); break;
                case Say.Answer: Answer(p, r.ReadInt32(), r.ReadBoolean(), r.ReadBoolean(), r.ReadOptional(), r.ReadString()); break;
                case Say.AppIs: Is(g, r.ReadInt32(), (AgentAppState)r.ReadByte(), r.ReadString()); break;
                case Say.AppEnd: Stop(g, p, r.ReadInt32(), r.ReadString()); break;
                // The answer goes out after all that was done here before.
                case Say.Sync: break;
                case Say.Ready: SetReady(g, p, r.ReadBoolean(), r.ReadString()); break;
                // These take some time, and tell it themselves.
                case Say.App: Apply(g, p, id, AppOrder.Of(r.ReadString())); return;
                case Say.Hold: Hold(g, p, id, r.ReadInt32(), r.ReadBoolean()); return;
                case Say.Decide: Decide(g, p, id, r.ReadInt32(), (DraftState)r.ReadByte(), r.ReadString()); return;
                case Say.End: EndBy(g, p); return;
            }
            Result(g, id, null, value);
        }
        catch (NotAllowedException e) { Result(g, id, e.Message); }
        // The one who ends the session waits until it is over. So they hear at once when it cannot be now, and it goes on.
        catch (Exception e) when (kind == Say.End && e is IOException or UnauthorizedAccessException) { Result(g, id, $"The session cannot be ended now: {e.Message}"); }
    }
}
