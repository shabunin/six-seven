using System.Text.Json;
using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>The only connection to the bus, and the questions of agents about it.</summary>
public sealed partial class SessionServer
{
    /// <summary>What an agent was allowed to do one time.</summary>
    /// <param name="turn">The number of its question.</param>
    private sealed class Grant(int turn, SessionQuestion q)
    {
        public readonly int Turn = turn;
        public readonly BusDeed Deed = q.Deed;
        public readonly string What = q.What;
        /// <summary>What is not done yet of it.</summary>
        public readonly List<BusPart> Left = [.. q.Parts];
    }

    /// <summary>The time in which somebody has the devices for themselves.</summary>
    /// <param name="Devices">Those that something is done to.</param>
    /// <param name="IsAllowed">A person has seen this list, or no question is needed. Then protected telegrams go to these devices too, though nobody can look into them.</param>
    private sealed record DeviceTurn(int Number, BusDeed Deed, IReadOnlySet<ushort> Devices, bool IsAllowed)
    {
        /// <summary>Something is changed in the devices, and to stop in the middle would leave them half done.</summary>
        public bool IsWork => Deed is BusDeed.Load or BusDeed.Reset;
    }

    private sealed record Asked(SessionQuestion Question, Guest By, int Turn)
    {
        /// <summary>The app that it is about.</summary>
        public App? Of { get; init; }
        /// <summary>What is done when it is answered. It gets why not, or null for a yes. Without it the agent itself waits for the answer.</summary>
        public Action<string?>? Then { get; init; }
    }
    private readonly List<Asked> _questions = [];
    private int _lastQuestion;

    // ------------------------------------------------------------ what may be done

    /// <summary>Why somebody may not do something on the bus at all. Null when they may, or when they have to ask first.</summary>
    private string? WhyNotOnBus(Guest g, BusDeed deed)
    {
        if (NoteOf(g.Seat!) is not { } note) return Rights.OnBus(g.Seat!.Right, deed, _own != null);
        return Rights.OnBus(note.OwnerMay, deed, _own != null) ?? (MayOf(g, note).Bus == BusRight.None ? Rights.NoBus : null);
    }

    /// <summary>Whether an agent needs a yes for that each time.</summary>
    /// <param name="isHidden">It goes to protected devices, and nobody can see what it does there.</param>
    private bool HasToAsk(Guest g, BusDeed deed, bool isHidden = false) => NoteOf(g.Seat!) is { } note && MayOf(g, note).Bus != BusRight.Free && (deed != BusDeed.Look || isHidden) && !(deed == BusDeed.Load && note.LoadsFreely);
    private bool HasToAsk(Asked q) => q.Question.App != null ? NoteOf(q.By.Seat!) is { } note && note.May != AgentLevel.Full : HasToAsk(q.By, q.Question.Deed, q.Question.Parts.Count > 0);

    /// <summary>Whoever may do nothing on the bus does not hear it either. Only what was begun with a device is brought to its end, and that needs its answers.</summary>
    private bool MayHear(Guest g) => !g.Seat!.IsAgent || g.Turn is { IsWork: true } || WhyNotOnBus(g, BusDeed.Look) == null;

    /// <summary>Who comes sees what was heard before, and then all that comes after.</summary>
    private void TellHeard(Guest g)
    {
        var last = _bus.Last;
        if (last.Count > 0 && MayHear(g)) g.Line.Send(Message.Of(Say.BusHeard, w => { w.Write(last.Count); foreach (var h in last) w.WriteHeard(h); }));
    }

    /// <summary>What an agent was allowed to do, when it was that.</summary>
    /// <param name="fits">Whether it is about the same.</param>
    private static Grant? GrantOf(Guest g, BusDeed deed, Func<Grant, bool> fits) => g.Grants.Find(a => a.Deed == deed && fits(a));

    /// <summary>Notes that this was done, so that it is not done twice with one yes.</summary>
    private static void Use(Guest g, Grant grant, Func<BusPart, bool> part)
    {
        if (grant.Left.FindIndex(p => part(p)) is >= 0 and var at) grant.Left.RemoveAt(at);
        if (grant.Left.Count == 0) g.Grants.Remove(grant);
    }

    private const string NotAsked = "Nobody was asked whether this may be done.";

    // ------------------------------------------------------------ questions

    /// <summary>An agent asks whether it may do something on the bus.</summary>
    private void Ask(Guest g, SessionStore.Seat p, int turn, BinaryReader r)
    {
        var (deed, what, note, parts) = ((BusDeed)r.ReadByte(), r.ReadString(), r.ReadOptional(), r.ReadParts());
        // Who only looks names those devices that are protected.
        var hasToAsk = HasToAsk(g, deed, parts.Count > 0);
        var why = WhyNotOnBus(g, deed) ?? (g.IsApp && p.IsAgent ? WhyNotFromApp(deed) : null) ?? (hasToAsk && parts.Count == 0 && deed != BusDeed.Connect ? "Say one by one what would be done." : null);
        if (why != null || !hasToAsk) { May(g, turn, false, why); return; }
        May(g, turn, true);
        AskPeople(new(new(++_lastQuestion, p.Number, p.Name, deed, what, note) { Owner = NoteOf(p)?.Owner, Time = DateTime.UtcNow, Parts = parts }, g, turn));
    }

    /// <summary>
    /// An agent wants to come in, and has no password for the project. Somebody at a window can give it to its program. It is waited
    /// for them, as for every other answer.
    /// </summary>
    private void Knock(Guest g, string program, string? code)
    {
        if (_own != null) { No(g, $"This is a draft. An agent comes in through the session {_own.Session}."); return; }
        if (_questions.Exists(q => q.By == g)) return;
        var owner = code == null ? null : _agents.Find(a => a.Code == code)?.Owner;
        g.Line.Send(Message.Of(Say.Key, w => w.WriteOptional(null)));
        AskPeople(new(new(++_lastQuestion, 0, $"{Clean(program)} ({owner ?? Person.NoOwner})", BusDeed.Look, "join the session") { IsAtDoor = true, Owner = owner, Time = DateTime.UtcNow }, g, 0));
    }

    /// <summary>All people see it. Who of them is asked follows from who is there, see <see cref="Rights.Decides"/>.</summary>
    private void AskPeople(Asked q)
    {
        _questions.Add(q);
        foreach (var one in _guests.Where(IsAskable)) one.Line.Send(Message.Of(Say.Question, w => w.WriteQuestion(q.Question)));
    }
    private static bool IsAskable(Guest g) => !g.IsApp && !g.Seat!.IsAgent;

    /// <param name="isAsked">Somebody was asked just now, and the answer comes later.</param>
    /// <param name="why">Why it may not be done. Null when it may.</param>
    private static void May(Guest g, int turn, bool isAsked, string? why = null) => g.Line.Send(Message.Of(Say.BusMay, w => { w.Write(turn); w.Write(isAsked); w.WriteOptional(why); }));

    /// <summary>Nobody has to answer that any more.</summary>
    /// <param name="why">Why it is not done. Without it the agent does not wait for the answer any more.</param>
    private void Close(Asked q, string? why = null)
    {
        if (!_questions.Remove(q)) return;
        ToAll(Message.Of(Say.Answered, w => w.Write(q.Question.Id)));
        if (why == null) return;
        if (q.Then != null) q.Then(why); else if (q.Question.IsAtDoor) No(q.By, why); else May(q.By, q.Turn, false, why);
    }

    private void Allow(Asked q)
    {
        if (!_questions.Contains(q)) return;
        if (q.Then != null) { Close(q); q.Then(null); return; }
        // What needs no question is not kept either.
        if (HasToAsk(q)) q.By.Grants.Add(new(q.Turn, q.Question));
        May(q.By, q.Turn, false);
        Close(q);
    }

    /// <summary>All who are here now, as the others see them.</summary>
    private List<Person> Here => [.. Members.Select(PersonOf)];

    /// <summary>The one who wants to decide something, among all who are here.</summary>
    /// <exception cref="NotAllowedException">It is an app that an agent works in. It has a place here, but nobody asks it.</exception>
    private static Person Decider(SessionStore.Seat p, List<Person> all) => all.Find(o => o.Number == p.Number) ?? throw new NotAllowedException("An app cannot decide this. A person does that in the window.");

    /// <param name="words">Why not, for the agent.</param>
    private void Answer(SessionStore.Seat p, int id, bool isYes, bool isForAll, string? password, string words)
    {
        // Somebody else may have been faster.
        if (_questions.Find(q => q.Question.Id == id) is not { } q) return;
        var all = Here;
        if (Rights.WhyNotDecide(Decider(p, all), q.Question, all) is { } not) throw new NotAllowedException(not);
        words = words.Trim();
        if (!isYes) { Close(q, words.Length == 0 ? $"{p.Name} does not want that now." : $"{p.Name} does not want that: {words}"); return; }
        if (q.Question.IsAtDoor) { q.By.Line.Send(Message.Of(Say.Key, w => w.WriteOptional(password ?? ""))); Close(q); return; }
        if (!isForAll || q.Question.Deed != BusDeed.Load || q.By.Seat is not { } seat || NoteOf(seat) is not { } note) { Allow(q); return; }
        // That is more than one yes.
        if (note.Owner != p.Own) throw new NotAllowedException($"Only {note.Owner} can allow all downloads of {note.FullName}. This download can be allowed.");
        Allow(q);
        Put(note with { LoadsFreely = true });
        // Others of the same agent need no answer any more either.
        Settle();
        KeepSeats();
        TellPeople();
    }

    /// <summary>Whether somebody is the one who is asked.</summary>
    /// <param name="what">What it is about: an agent, or something of it.</param>
    private void CheckDecides(SessionStore.Seat p, string? owner, string what)
    {
        var all = Here;
        if (Rights.WhyNotDecide(Decider(p, all), owner, all, what) is { } why) throw new NotAllowedException(why);
    }

    // ------------------------------------------------------------ the bus itself

    private void HearOfBus(Guest g, SessionStore.Seat p, Say kind, BinaryReader r)
    {
        switch (kind)
        {
            case Say.BusAsk: Ask(g, p, r.ReadInt32(), r); break;
            case Say.BusFind: _ = Find(g, r.ReadInt32(), p.IsAgent ? g.IsApp ? WhyNotFromApp(BusDeed.Connect) : WhyNotOnBus(g, BusDeed.Connect) : null); break;
            case Say.BusOpen:
                var way = r.ReadJson<BusWay>();
                // Who may not sees that nothing has changed.
                if (WhyNotConnect(g, p, Rights.Connecting(way)) is { } why) g.Line.Send(StateOf(_bus.Info with { Error = why })); else _bus.Open(way, p.Name);
                break;
            case Say.BusClose: if (WhyNotConnect(g, p, Rights.Disconnecting) is { } not) g.Line.Send(StateOf(_bus.Info with { Error = not })); else _bus.Close(p.Name); break;
            // When devices are worked with just now it stays off, and who has asked sees that.
            case Say.BusListen: if (p.IsAgent || Rights.OnBus(p.Right, BusDeed.Connect, _own != null) != null || _bus.TryListenOnly(r.ReadBoolean()) != null) g.Line.Send(StateOf(_bus.Info)); break;
            case Say.BusSend:
                var id = r.ReadInt32();
                if (Telegram.TryRead(r.ReadData(), out var t)) SendBy(g, p, id, t);
                break;
            case Say.BusTake: Take(g, p, r.ReadInt32(), (BusDeed)r.ReadByte(), r.ReadString(), r); break;
            case Say.BusRest:
                var over = r.ReadInt32();
                if (g.Turn?.Number == over)
                {
                    // All that was to be noted of it is here by now.
                    if (g.Turn.IsWork && NoteOf(p) is { HasToNote: true } note) Put(note with { HasToNote = false });
                    g.Turn = null;
                }
                // It may also be a question that nobody has to answer any more, or a yes that is not wanted.
                g.Grants.RemoveAll(a => a.Turn == over);
                if (_questions.Find(q => q.By == g && q.Turn == over) is { } open) Close(open);
                _bus.Rest(p.Number, over);
                break;
        }
    }

    private void SendBy(Guest g, SessionStore.Seat p, int id, Telegram t)
    {
        if (g.App is { } app && p.IsAgent) Send(app, g, p, id, t);
        else if (WhyNotSend(g, p, t) is { } no) Sent(g, id, false, new NotSentException(no));
        else _ = Send(g, id, t.By(p.Name), p.Number);
    }

    /// <summary>Why the connection may not be changed now. All use it, so an agent has to say how it wants to change it.</summary>
    private string? WhyNotConnect(Guest g, SessionStore.Seat p, string what)
    {
        if (WhyNotOnBus(g, BusDeed.Connect) is { } why) return why;
        if (!p.IsAgent) return null;
        if (g.IsApp) return WhyNotFromApp(BusDeed.Connect);
        if (_bus.Work is { } work && g.Turn == null) return $"{work}";
        if (!HasToAsk(g, BusDeed.Connect)) return null;
        if (GrantOf(g, BusDeed.Connect, a => a.What == what) is not { } grant) return NotAsked;
        g.Grants.Remove(grant);
        return null;
    }

    /// <summary>Somebody wants to work with devices. Only one does that at a time.</summary>
    private void Take(Guest g, SessionStore.Seat p, int turn, BusDeed deed, string what, BinaryReader r)
    {
        var devices = new HashSet<ushort>();
        for (var n = r.ReadInt32(); n > 0; n--) devices.Add(r.ReadUInt16());
        var (note, isFree) = (NoteOf(p), !HasToAsk(g, deed));
        bool Has(Grant a) => devices.IsSubsetOf(a.Left.Where(l => !l.IsGroup).Select(l => l.Address));
        var grant = GrantOf(g, deed, Has);
        var why = WhyNotOnBus(g, deed)
            ?? (g.IsApp && p.IsAgent ? WhyNotFromApp(deed) : null)
            ?? (note != null && deed is BusDeed.Load or BusDeed.Reset && devices.Count == 0 ? "Say which devices something is done to." : null)
            ?? (isFree || grant != null ? null : NotAsked);
        var other = why != null ? null : WorkOfApps(p, devices) ?? _bus.Take(p.Number, turn, new(p.Name, what));
        if (why == null && other == null)
        {
            if (grant != null) foreach (var d in devices) Use(g, grant, l => !l.IsGroup && l.Address == d);
            g.Turn = new(turn, deed, devices, grant != null || deed != BusDeed.Look || note?.May.Bus != BusRight.Ask);
            // Whatever becomes of its line, what was loaded has to be noted in the project.
            if (g.Turn.IsWork && note != null) { Put(note with { HasToNote = true }); KeepSeats(); }
        }
        g.Line.Send(Message.Of(Say.BusTaken, w => { w.Write(turn); w.WriteWork(other); w.WriteOptional(why); }));
    }

    /// <summary>Why a telegram does not go out. The session looks into each one, for what the program of an agent says of it may be wrong.</summary>
    private string? WhyNotSend(Guest g, SessionStore.Seat p, Telegram t)
    {
        var effect = t.Effect;
        if (NoteOf(p) is not { } note) return Rights.OnBus(p.Right, effect == TelegramEffect.Changes && g.Turn is not { IsWork: true } ? BusDeed.Reset : BusDeed.Look, _own != null);
        // What was begun is brought to its end, or a device would be left half loaded. The next one is not begun.
        var isOfTurn = g.Turn is { } turn && (t.IsBroadcast ? turn.IsWork : !t.IsGroup && turn.Devices.Contains(t.Destination));
        if (isOfTurn && g.Turn!.IsWork) return null;
        if (WhyNotOnBus(g, BusDeed.Look) is { } why) return why;
        switch (effect)
        {
            case TelegramEffect.Reads: return null;
            case TelegramEffect.Changes: return "This changes something in a device. It has to be said before which device that is.";
            case TelegramEffect.Hidden when !t.IsGroup || t.IsBroadcast:
                return isOfTurn && g.Turn!.IsAllowed ? null
                    : MayOf(g, note).Bus == BusRight.Free ? _bus.Work is { } work && g.Turn == null ? $"{work}" : null
                    : $"What goes to {(t.IsBroadcast ? "all devices" : KnxAddress.Individual(t.Destination))} is protected, so nobody can see what it does. A person has to be asked first.";
        }
        if (!HasToAsk(g, BusDeed.Write)) return null;
        var address = KnxAddress.Group(t.Destination);
        if (GrantOf(g, BusDeed.Write, a => a.Left.Exists(l => l.Is(t))) is not { } grant)
            return effect == TelegramEffect.Hidden ? $"What goes to {address} is protected, so nobody can see whether it only asks for the value. A person has to be asked first."
                : $"Nobody was asked whether this value may be sent to {address}.";
        Use(g, grant, l => l.Is(t));
        return null;
    }

    private async Task Send(Guest g, int id, Telegram t, int seat)
    {
        bool? isHeard = null;
        BusException? error = null;
        try { isHeard = await _bus.Send(t, seat); }
        catch (Exception e) { error = e as BusException ?? new(e.Message, e); }
        Sent(g, id, isHeard == true, error);
    }

    private static void Sent(Guest g, int id, bool isHeard, BusException? error) =>
        g.Line.Send(Message.Of(Say.BusSent, w => { w.Write(id); w.Write(isHeard); w.WriteError(error); }));

    /// <summary>Looks for interfaces from here, for somebody who may be somewhere else.</summary>
    private async Task Find(Guest g, int id, string? why)
    {
        IReadOnlyList<BusChoice> all = [];
        try { if (why == null) all = await Search(); }
        catch (Exception e) { why = e.Message; }
        g.Line.Send(Message.Of(Say.BusFound, w => { w.Write(id); w.WriteOptional(why); w.Write(JsonSerializer.Serialize(all)); }));
    }
}
