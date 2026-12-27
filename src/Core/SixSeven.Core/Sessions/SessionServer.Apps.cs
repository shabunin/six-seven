using System.Text.Json;
using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>
/// Apps that agents work in. Each of them runs in a window of the agent's owner and comes into the session by itself, with the
/// name and the rights of the agent. Here it is decided who may open one, what it reaches, and when it is over.
/// </summary>
public sealed partial class SessionServer
{
    /// <summary>So many can be open for agents at once: each has a copy of the project. Of so many others it is known why they are over.</summary>
    private const int MostApps = 6, MostFormer = 20;
    /// <summary>So long an app may go on by itself with what the agent has begun there and may not do any more.</summary>
    private static readonly TimeSpan MostAfter = TimeSpan.FromMinutes(5);
    /// <summary>So long it is waited for the window: until it has closed an app, and until it has found one.</summary>
    private static readonly TimeSpan MostClosing = TimeSpan.FromSeconds(10), MostFinding = TimeSpan.FromSeconds(20);

    private sealed class App(int number, int agent, Guest window, AppFound what, int draft)
    {
        public readonly int Number = number, Agent = agent, Draft = draft;
        public readonly Guest Window = window;
        public readonly AppFound What = what;
        /// <summary>By that it is known when it comes into the session, or into a draft.</summary>
        public readonly string Token = NewToken();
        public string Mark { get; init; } = "";
        /// <summary>Its place in this session. Null before it has come, and when it works in a draft.</summary>
        public Guest? There;
        public AgentAppState State;
        public string Words = "";
        public DateTime Since = DateTime.UtcNow;
        /// <summary>What the agent could do when it began with what it does there. That comes to its end, also when it may do less by now.</summary>
        public AgentLevel Level;
        /// <summary>Since when it may do less.</summary>
        public DateTime? Lowered;
        /// <summary>When something was last done there, and when it has last sent something.</summary>
        public DateTime Did, Sent;
        /// <summary>The devices and group addresses that a person has said yes to; and those they have said no to, until the agent wants something new.</summary>
        public readonly HashSet<(ushort Address, bool IsGroup)> Allowed = [];
        public readonly Dictionary<(ushort Address, bool IsGroup), string> Refused = [];
        /// <summary>What it has sent and what waits for the answer of a person.</summary>
        public readonly List<(int Id, Telegram Telegram)> Held = [];
        /// <summary>Those who wait until it is gone.</summary>
        public Action? Gone;
        public bool IsWithAgent => State is not (AgentAppState.Lent or AgentAppState.Taken);
    }

    /// <summary>Something that a window is to do.</summary>
    /// <param name="Then">Gets why it was not done, or what has come of it.</param>
    private sealed record Order(Guest To, App? App, Action<string?, string?> Then);

    private readonly List<App> _apps = [];
    private readonly List<(int Number, int Agent, string Words)> _former = [];
    private readonly Dictionary<int, Order> _orders = [];
    private int _lastApp, _lastOrder;

    /// <summary>The people and the agents. An app of an agent is none of them, though it has a place too.</summary>
    private IEnumerable<Guest> Members => _guests.Where(g => !g.IsApp);

    // ------------------------------------------------------------ who may do what there

    /// <summary>Something goes on there: what the agent wants, or what has come of it.</summary>
    private bool IsBusy(App a) => a.State is AgentAppState.Opening or AgentAppState.Working || a.Did > DateTime.UtcNow - _store.Calm && !(a.Lowered < DateTime.UtcNow - MostAfter);
    private bool IsOnBus(App a) => a.Sent > DateTime.UtcNow - _store.Calm;

    private AgentLevel MayOf(App a, SessionStore.AgentNote note) => IsBusy(a) ? note.May.AtLeast(a.Level) : note.May;
    /// <summary>What an agent may do, or an app of it.</summary>
    private AgentLevel MayOf(Guest? g, SessionStore.AgentNote note) => g?.App is { } a ? MayOf(a, note) : note.May;

    /// <summary>The place of an app belongs to whoever has the app now.</summary>
    private SessionStore.Seat SeatOf(App a, SessionStore.Seat seat) => !a.IsWithAgent && a.Window.Seat is { } user ? seat with { Name = user.Name, Own = user.Own, Ui = user.Ui, Agent = 0, Right = user.Right, RightBy = user.RightBy }
        : AgentOf(a.Agent) is { } note ? seat with { Name = note.FullName, Own = note.Name, Ui = "agent", Agent = note.Id, Right = Right.Work, RightBy = null } : seat;

    private void Hand(App a)
    {
        if (a.There is not { } g || SeatOf(a, g.Seat!) is var now && now == g.Seat) return;
        g.Seat = now;
        g.Grants.Clear();
        TellPeople(g);
    }

    /// <summary>Who has an app now.</summary>
    private string NameOf(App a) => a.IsWithAgent ? AgentOf(a.Agent)?.FullName ?? "" : a.Window.Seat!.Name;

    private bool IsHere(int agent) => Members.Any(g => g.Seat!.Agent == agent) || _lost.Exists(s => s.Agent == agent && s.Left > DateTime.UtcNow - _store.MostAlone);

    /// <summary>Why an app may not stay open for an agent. Null when it may.</summary>
    private string? WhyNotGoOn(App a, SessionStore.AgentNote note) => note.May.Project == Right.Look ? $"{note.FullName} can only look in this session now."
        : a.Draft == 0 && note.May.Project != Right.Work ? $"{note.FullName} may not change the project itself. When the app is opened again, it works in a proposal."
        : IsHere(note.Id) ? null : $"{note.FullName} has left.";

    /// <summary>
    /// What an agent may do can have changed. What runs in an app comes to its end. Then the new level counts there, and what may not
    /// stay open is closed.
    /// </summary>
    private void SettleApps()
    {
        if (_own != null) return;
        var hasToWait = false;
        foreach (var a in _apps.ToList())
        {
            Hand(a);
            if (!a.IsWithAgent || a.State == AgentAppState.Closing) continue;
            if (AgentOf(a.Agent) is not { } note) { Close(a, "The agent has left."); continue; }
            // Nobody waits for the answer any more.
            if (a.State == AgentAppState.Asked) { if (!_questions.Exists(q => q.Of == a)) Forget(a, $"{note.FullName} has left."); continue; }
            var (why, isThere) = (WhyNotGoOn(a, note), Members.Any(g => g.Seat!.Agent == note.Id));
            a.Lowered = a.Level.IsWithin(note.May) ? null : a.Lowered ?? DateTime.UtcNow;
            if (why == null && a.Level == note.May && isThere) continue;
            if (IsBusy(a)) hasToWait = true; else if (why != null) Close(a, why); else { Renew(a, note); hasToWait |= !isThere; }
        }
        if (!hasToWait || _isSettling) return;
        _isSettling = true;
        _ = Run(async () =>
        {
            await Task.Delay(_store.Calm / 6).ConfigureAwait(false);
            lock (_lock) { _isSettling = false; if (!_stopping) SettleApps(); }
        });
    }
    private bool _isSettling;

    private void Renew(App a, SessionStore.AgentNote note)
    {
        if (a.Level == note.May) return;
        if (a.Level.Bus != note.May.Bus) a.Allowed.Clear();
        (a.Level, a.Lowered) = (note.May, null);
        if (a.There is { } g) TellPeople(g);
    }

    // ------------------------------------------------------------ what agents want

    /// <summary>An agent wants something of an app.</summary>
    /// <param name="id">It hears by that what has come of it.</param>
    private void Apply(Guest g, SessionStore.Seat p, int id, AppOrder o)
    {
        if (_own != null) throw new NotAllowedException($"This is a draft. Apps are opened through the session {_own.Session}.");
        if (g.IsApp || !p.IsAgent || NoteOf(p) is not { } note) throw new NotAllowedException("Only an agent asks for that. A person opens apps in the window.");
        switch (o.Deed)
        {
            case AppDeed.List: Bid(WindowOf(note), null, o, (why, value) => Result(g, id, why, value)); break;
            case AppDeed.Open:
                if (note.May.Project == Right.Look) throw new NotAllowedException($"{note.FullName} can only look in this session, and apps change the project.");
                var window = WindowOf(note);
                Bid(window, null, o with { Deed = AppDeed.Find }, (why, value) =>
                {
                    try { if (why != null) Result(g, id, why); else Open(g, id, o, window, Binary.JsonOf<AppFound>(value)); }
                    catch (NotAllowedException e) { Result(g, id, e.Message); }
                });
                break;
            case AppDeed.Use: Use(g, id, AppOf(note, o.Number), note, o); break;
            case AppDeed.Rest:
                var a = AppOf(note, o.Number);
                if (a.State == AgentAppState.Asked) Forget(a, $"{note.FullName} does not want it any more.");
                else if (a.State is AgentAppState.Opening or AgentAppState.Working or AgentAppState.Lent) Bid(a.Window, null, o, (_, _) => { });
                Result(g, id, null);
                break;
            default: throw new NotAllowedException("An agent cannot do that with an app.");
        }
    }

    /// <summary>The window in which apps run for an agent: the one that its owner has used last.</summary>
    private Guest WindowOf(SessionStore.AgentNote note)
    {
        if (note.Owner is not { } owner) throw new NotAllowedException($"An app runs in a window of the owner, and {note.Name} has no owner. A person can take it over in the program, in the panel Session.");
        return Members.Where(o => !o.Seat!.IsAgent && o.Seat.Own == owner).MaxBy(o => o.Used)
            ?? throw new NotAllowedException($"An app runs in a window of {owner}, and none is open in the session {Name} now. Ask {owner} to open the project in the program.");
    }

    private App AppOf(SessionStore.AgentNote note, int number) => _apps.Find(a => a.Number == number && a.Agent == note.Id && a.State != AgentAppState.Taken)
        ?? throw new NotAllowedException(_former.FindLast(f => f.Number == number && f.Agent == note.Id).Words is { } words ? $"The app {number} is not open any more. {words}" : $"No app {number} is open for {note.FullName}.");

    private void Open(Guest g, int id, AppOrder o, Guest window, AppFound what)
    {
        // Something may have changed while the window was looking for it.
        if (!_guests.Contains(g) || NoteOf(g.Seat!) is not { } note) return;
        if (!_guests.Contains(window)) throw new NotAllowedException("The window was closed.");
        if (o.Draft != 0 && _drafts.Find(d => d.Number == o.Draft) is var draft && (draft == null || draft.Agent != note.Id && (draft.IsOfAgent || draft.Owner != note.Owner)))
            throw new NotAllowedException($"{note.FullName} has no proposal {o.Draft}.");
        var isProposal = o.Draft != 0 || note.May.Project != Right.Work;
        if (_apps.Find(a => a.Agent == note.Id && a.What.IsSame(what) && a.Draft == o.Draft && a.State is AgentAppState.Ready or AgentAppState.Working or AgentAppState.Lent) is { } own)
        {
            // It has that one already, and only looks at it again, or goes on there.
            if (o.GoesOn) Result(g, id, null, Told(own, null).ToText());
            else Use(g, id, own, note, new(AppDeed.Use) { Number = own.Number, Read = "" });
            return;
        }
        // In a proposal it works on another copy of the project, and does not meet the others there.
        if (_apps.Find(a => a.What.App == what.App && (what.IsSingle || a.What.Device == what.Device && a.Draft == o.Draft && (o.Draft != 0 || !isProposal))) is { } other)
            throw new NotAllowedException($"{NameOf(other)} works in the app {other.What} now, and only one can do that at a time.");
        if (_apps.Count >= MostApps) throw new NotAllowedException($"There are {MostApps} apps open for agents already. One of them has to be given back first.");
        var a = new App(++_lastApp, note.Id, window, what, o.Draft) { Mark = o.Mark };
        _apps.Add(a);
        var allowed = new SessionStore.AppNote(what.App, o.Folder);
        if (note.May == AgentLevel.Full || note.Apps.Contains(allowed)) { Begin(g, id, a, note, o); return; }
        var files = o.Folder.Length > 0 ? $"The agent can only select files in {o.Folder}." : "The agent cannot select files.";
        var once = what.IsSingle ? " Only one instance is possible: if the app is open in your window, it is closed until the agent has finished." : "";
        AskPeople(new(new(++_lastQuestion, g.Seat!.Number, note.FullName, BusDeed.App, $"use the app {what}", $"The app is a third-party program with access to files and the network. {files}{once} The permission applies to this agent and this app.")
        {
            Owner = note.Owner, Time = DateTime.UtcNow, App = what.Name,
        }, g, 0)
        {
            Of = a,
            Then = why =>
            {
                if (why != null || AgentOf(a.Agent) is not { } now) { Forget(a, why ?? "The agent has left."); Result(g, id, why); return; }
                // With full access nobody has said yes to this app. So that is asked when it has less again.
                if (now.May != AgentLevel.Full) { now = Put(now with { Apps = [.. now.Apps.Where(one => one.Id != allowed.Id), allowed] }); KeepSeats(); }
                Begin(g, id, a, now, o);
            },
        });
        TellApps();
    }

    /// <summary>The window may open the app now.</summary>
    private void Begin(Guest g, int id, App a, SessionStore.AgentNote note, AppOrder o)
    {
        if (WhyNotGoOn(a, note) is { } not)
        {
            Forget(a, not);
            // Its program begins a proposal for it, and asks once more.
            if (a.Draft == 0 && note.May.Project == Right.Draft) Result(g, id, null, new AppAnswer("") { Name = $"{a.What}" }.ToText()); else Result(g, id, not);
            return;
        }
        a.Level = note.May;
        Set(a, AgentAppState.Opening);
        Bid(a.Window, a, o with { Number = a.Number, App = a.What.App, Device = a.What.Device, Pass = a.Token, By = note.FullName }, (why, value) =>
        {
            if (why == null) { Set(a, AgentAppState.Ready); Result(g, id, null, (Told(a, value) with { WasOpen = false }).ToText()); return; }
            if (a.State == AgentAppState.Opening) Forget(a, why);
            Result(g, id, why);
        });
    }

    /// <summary>What a window has told of an app, for the agent.</summary>
    private static AppAnswer Told(App a, string? value) => (value == null ? new("") : Binary.JsonOf<AppAnswer>(value)) with { Number = a.Number, Name = $"{a.What}", WasOpen = true };

    private void Use(Guest g, int id, App a, SessionStore.AgentNote note, AppOrder o)
    {
        if (a.State != AgentAppState.Ready) throw new NotAllowedException(a.State switch
        {
            AgentAppState.Working => "Something is being done in the app already. Wait until that is over, or stop it.",
            AgentAppState.Lent => $"{NameOf(a)} does something in the app now.",
            AgentAppState.Closing => "The app is being closed.",
            _ => "The app is not open yet.",
        });
        // Nothing new begins before that has come to its end which the agent could not begin any more.
        if (!a.Level.IsWithin(note.May) && IsBusy(a)) throw new NotAllowedException($"What {note.FullName} may do was lowered to \"{note.May.Name}\" meanwhile. What goes on in the app comes to its end first. Ask again in a few seconds.");
        if (WhyNotGoOn(a, note) is { } not) { Close(a, not); throw new NotAllowedException(not); }
        Renew(a, note);
        a.Refused.Clear();
        Set(a, AgentAppState.Working);
        Bid(a.Window, a, o, (why, value) =>
        {
            if (a.State is AgentAppState.Working or AgentAppState.Lent) Set(a, AgentAppState.Ready);
            var told = why == null ? Told(a, value) : null;
            // When the agent has given it back, all that was done there is in the session before the agent goes on.
            if (told is { IsOver: true }) Close(a, $"{note.FullName} has given it back.", () => Result(g, id, null, told.ToText()));
            else Result(g, id, why, told?.ToText());
        });
    }

    // ------------------------------------------------------------ the window that has it

    /// <summary>A window is to do something. It answers when that is done.</summary>
    private void Bid(Guest to, App? a, AppOrder o, Action<string?, string?> then)
    {
        var id = ++_lastOrder;
        _orders[id] = new(to, a, then);
        a?.Did = DateTime.UtcNow;
        to.Line.Send(Message.Of(Say.AppDo, w => { w.Write(id); w.Write(o.ToText()); }));
        if (a != null) return;
        // That is quick, unless the window hangs.
        _ = Run(async () =>
        {
            await Task.Delay(MostFinding).ConfigureAwait(false);
            lock (_lock) if (!_stopping) HasDone(id, to, $"The window of {to.Seat!.Name} does not answer.", null);
        });
    }

    private void HasDone(int id, Guest by, string? why, string? value)
    {
        if (!_orders.TryGetValue(id, out var order) || order.To != by) return;
        _orders.Remove(id);
        order.App?.Did = DateTime.UtcNow;
        try { order.Then(why, value); }
        // The agent waits for it too, and has to hear that nothing comes.
        catch (UnreadableException) { order.Then("The window returned an unreadable answer.", null); throw; }
        SettleApps();
    }

    /// <summary>The window that has an app says how it stands with it.</summary>
    private void Is(Guest g, int number, AgentAppState state, string words)
    {
        // It may be over just now, and the window will hear that.
        if (_apps.Find(a => a.Number == number) is not { } a) { if (state == AgentAppState.Working) throw new NotAllowedException("The app is not open for an agent any more."); return; }
        if (a.Window != g) throw new NotAllowedException("The app runs in another window.");
        words = words.Trim();
        switch (state)
        {
            case AgentAppState.Working or AgentAppState.Lent when a.State is AgentAppState.Working or AgentAppState.Lent:
                // What runs comes to its end when the agent may do less by now. This would be something new.
                if (state == AgentAppState.Working && AgentOf(a.Agent) is { } note && !a.Level.IsWithin(note.May)) throw new NotAllowedException($"What {note.FullName} may do was lowered to \"{note.May.Name}\" meanwhile.");
                Set(a, state, words);
                break;
            case AgentAppState.Taken when a.State is AgentAppState.Opening or AgentAppState.Ready or AgentAppState.Working or AgentAppState.Lent:
                var why = $"{g.Seat!.Name} has taken over the app {a.What.Name} and goes on there.";
                Set(a, AgentAppState.Taken, words);
                TakeBackYes(a);
                Remember(a, why);
                GiveUp(a, why);
                break;
            // It is not there any more.
            case AgentAppState.Closing: Forget(a, words.Length == 0 ? "The app was closed." : words); break;
        }
    }

    /// <summary>A person does not want an agent to go on with an app. When it wants to use the app again, that is asked again.</summary>
    private void Stop(Guest g, SessionStore.Seat p, int number, string words)
    {
        if (_apps.Find(a => a.Number == number) is not { } a) return;
        var note = AgentOf(a.Agent);
        if (a.Window != g && (p.IsAgent || g.IsApp || p.Own != note?.Owner && !p.CanAllow)) throw new NotAllowedException($"Only {note?.Owner} or a member with full access to the project can close this app.");
        TakeBackYes(a);
        words = words.Trim();
        Close(a, $"{p.Name} has closed the app {a.What.Name}{(words.Length == 0 ? "." : $": {words}")}");
    }

    private void TakeBackYes(App a)
    {
        if (AgentOf(a.Agent) is not { } note || !note.Apps.Any(one => one.Id == a.What.App)) return;
        Put(note with { Apps = [.. note.Apps.Where(one => one.Id != a.What.App)] });
        KeepSeats();
    }

    private void Set(App a, AgentAppState state, string words = "")
    {
        if (a.State == state && a.Words == words) return;
        // The agent is seen where its app works.
        var hasMoved = a.State == AgentAppState.Asked || state == AgentAppState.Taken;
        if (a.State != state) a.Since = DateTime.UtcNow;
        (a.State, a.Words) = (state, words);
        Hand(a);
        if (hasMoved) TellPeople();
        // What waited for a yes to the agent does not wait when the user has it.
        if (!a.IsWithAgent) { foreach (var q in _questions.Where(q => q.Of == a).ToList()) Close(q); Release(a); }
        TellApps();
    }

    // ------------------------------------------------------------ the end

    /// <summary>Whoever waits for something in an app hears why nothing more comes of it.</summary>
    private void GiveUp(App a, string why)
    {
        foreach (var (id, order) in _orders.Where(o => o.Value.App == a).ToList()) { _orders.Remove(id); order.Then(why, null); }
    }

    /// <summary>The window closes the app. What was done there arrives before that.</summary>
    /// <param name="why">For the agent, when it wants to go on there.</param>
    private void Close(App a, string why, Action? then = null)
    {
        if (!_apps.Contains(a)) { then?.Invoke(); return; }
        a.Gone += then;
        if (a.State == AgentAppState.Closing) return;
        if (a.State == AgentAppState.Asked) { Forget(a, why); return; }
        Set(a, AgentAppState.Closing);
        GiveUp(a, why);
        Bid(a.Window, a, new(AppDeed.Close) { Number = a.Number }, (_, _) => Forget(a, why));
        // It may hang there.
        _ = Run(async () =>
        {
            await Task.Delay(MostClosing).ConfigureAwait(false);
            lock (_lock) if (!_stopping) Forget(a, why);
        });
    }

    private void Remember(App a, string why)
    {
        if (_former.Exists(f => f.Number == a.Number)) return;
        _former.Add((a.Number, a.Agent, why));
        if (_former.Count > MostFormer) _former.RemoveAt(0);
    }

    /// <summary>The app is not there any more, or nobody waits for it any more.</summary>
    private void Forget(App a, string why)
    {
        if (!_apps.Remove(a)) return;
        Remember(a, why);
        GiveUp(a, why);
        // The window may have it still.
        if (a.State is not (AgentAppState.Asked or AgentAppState.Closing)) a.Window.Line.Send(Message.Of(Say.AppDo, w => { w.Write(0); w.Write(new AppOrder(AppDeed.Close) { Number = a.Number }.ToText()); }));
        foreach (var q in _questions.Where(q => q.Of == a).ToList()) Close(q, why);
        if (a.There is { } g)
        {
            a.There = null;
            No(g, why);
            if (_guests.Remove(g)) Gone(g);
        }
        else if (a.State != AgentAppState.Asked) TellPeople();
        a.Gone?.Invoke();
        TellApps();
    }

    /// <summary>Somebody has gone, and with a window all apps that were in it.</summary>
    private void EndAppsOf(Guest g)
    {
        if (g.App is { } own) { own.There = null; if (own.State != AgentAppState.Closing) Forget(own, $"The app was closed in the window of {own.Window.Seat!.Name}."); }
        foreach (var a in _apps.Where(a => a.Window == g).ToList()) Forget(a, $"The window of {g.Seat!.Name} that the app ran in was closed.");
        foreach (var (id, order) in _orders.Where(o => o.Value.To == g).ToList()) { _orders.Remove(id); order.Then("The window was closed.", null); }
    }

    private AgentApp Shown(App a) => new(a.Number, AgentOf(a.Agent)?.FullName ?? "", a.What)
    {
        Person = Members.FirstOrDefault(g => g.Seat!.Agent == a.Agent)?.Seat!.Number ?? 0, Owner = AgentOf(a.Agent)?.Owner, Window = a.Window.Seat!.Number,
        Draft = a.Draft, State = a.State, Words = a.Words, Since = a.Since, IsAsked = _questions.Exists(q => q.Of == a), Mark = a.Mark,
    };
    private Message AllApps => Message.Of(Say.Apps, w => w.Write(JsonSerializer.Serialize(_apps.Select(Shown))));
    private void TellApps() => ToAll(AllApps);

    // ------------------------------------------------------------ the bus

    /// <summary>
    /// An app that an agent works in sends something. One for a device reaches that device and nothing else. The first time a person is
    /// asked, and until they have answered the telegram waits here. So the app need not know of it, and has no way around it.
    /// </summary>
    private void Send(App a, Guest g, SessionStore.Seat p, int id, Telegram t)
    {
        var note = NoteOf(p)!;
        if (WhyNotReach(a, g, p, note, t, out var hasToAsk) is { } why) { Sent(g, id, false, why); return; }
        if (hasToAsk) { a.Held.Add((id, t)); AskAbout(a, g, p, note); return; }
        a.Did = a.Sent = DateTime.UtcNow;
        _ = Send(g, id, t.By(p.Name), p.Number);
    }

    private BusException? WhyNotReach(App a, Guest g, SessionStore.Seat p, SessionStore.AgentNote note, Telegram t, out bool hasToAsk)
    {
        hasToAsk = false;
        // An app understands that it cannot reach the bus. It would take anything else for a device that does not answer.
        static BusException Not(string why) => new(why) { IsNoBus = true };
        var (may, isReading) = (MayOf(a, note), t.IsGroup && t.Effect == TelegramEffect.Reads);
        if (Rights.OnBus(note.OwnerMay, isReading ? BusDeed.Look : BusDeed.App, false) is { } lacks) return Not(lacks);
        if (may.Bus == BusRight.None) return Not(Rights.NoBus);
        if (a.What.Device.Length > 0)
        {
            if (a.What.Address is not { } own) return Not($"{a.What.DeviceName} has no address, so the app cannot reach it.");
            if (t.IsGroup || t.Destination != own) return Not($"An app that an agent works in reaches only the device that it was opened for, and that is {KnxAddress.Individual(own)}.");
        }
        else
        {
            if (isReading) return null;
            if (t.IsBroadcast) return may.Bus == BusRight.Free ? null : Not("This goes to all devices and can change each of them. An agent needs full access to the bus for that.");
            // The app may have asked before for just that, as the scripts of the agent do.
            if (t.Effect != TelegramEffect.Reads && WhyNotSend(g, p, t) == null) return null;
        }
        // What has begun goes on. Something new does not come in between the work of another one.
        if (!t.IsGroup && !IsOnBus(a) && _bus.Work is { } work && !_guests.Exists(o => o.Turn != null && o.Seat!.Agent == note.Id)) return new NotSentException($"{work}") { IsBusy = true };
        var to = (t.Destination, t.IsGroup);
        if (may.Bus == BusRight.Free || a.Allowed.Contains(to)) return null;
        if (a.Refused.TryGetValue(to, out var no)) return Not(no);
        if (note.May.Bus == BusRight.None) return Not(Rights.NoBus);
        hasToAsk = true;
        return null;
    }

    private void AskAbout(App a, Guest g, SessionStore.Seat p, SessionStore.AgentNote note)
    {
        if (a.Held.Count == 0 || _questions.Exists(q => q.Of == a)) return;
        List<(ushort Address, bool IsGroup)> all = [.. a.Held.Select(h => (h.Telegram.Destination, h.Telegram.IsGroup)).Distinct()];
        List<BusPart> parts = [.. all.Select(t => new BusPart(t.Address, t.IsGroup, !t.IsGroup && t.Address == a.What.Address ? a.What.DeviceName : "", t.IsGroup ? "sending of values by the app" : "access by the app"))];
        AskPeople(new(new(++_lastQuestion, p.Number, p.Name, BusDeed.App, $"give the app {a.What.Name} access to {string.Join(", ", parts.Select(one => $"{one.AddressText} {one.Name}".TrimEnd()))}",
            $"The data written by the app cannot be checked. The permission applies to {(parts.Count == 1 ? "this address" : "these addresses")} until the agent closes the app.") { Owner = note.Owner, Time = DateTime.UtcNow, Parts = parts }, g, 0)
        {
            Of = a,
            Then = why =>
            {
                foreach (var one in all) if (why == null) a.Allowed.Add(one); else a.Refused[one] = why;
                Release(a);
                TellApps();
            },
        });
        TellApps();
    }

    /// <summary>What has waited for an answer goes out now, or it is told why not.</summary>
    private void Release(App a)
    {
        var all = a.Held.ToList();
        a.Held.Clear();
        if (a.There is { } g) foreach (var (id, t) in all) SendBy(g, g.Seat!, id, t);
    }

    /// <summary>What an app does with the bus besides sending. The connection is that of all, and devices are loaded by the agent itself, where it is seen what is loaded.</summary>
    private static string? WhyNotFromApp(BusDeed deed) => deed == BusDeed.Connect ? "An app that an agent works in does not change the connection to the bus."
        : deed == BusDeed.Load ? "An app that an agent works in does not load devices. The agent can do that itself." : null;

    /// <summary>An app of another agent works with devices now, or one of any agent works with one of these.</summary>
    private BusWork? WorkOfApps(SessionStore.Seat p, IReadOnlySet<ushort> devices) =>
        _apps.Find(a => IsOnBus(a) && a.IsWithAgent && a.There?.Seat != p && (p.IsAgent ? a.Agent != p.Agent : a.What.Address is { } at && devices.Contains(at))) is { } a ? new(NameOf(a), $"the app {a.What}") : null;
}
