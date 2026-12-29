using System.Windows.Threading;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

// What the user should know while they work, such as what others have done to the same. It stands at the bottom of the window. A box
// that waits for an answer would take the keyboard away from them at any moment.
public sealed partial class ProjectView
{
    private const string AwayTopic = "away", BackTopic = "back", TroubleTopic = "trouble", RightTopic = "right", QuestionTopic = "question ", InterfaceTopic = "interface";
    /// <summary>Nobody is told of a line that is there again so soon.</summary>
    internal static TimeSpan Soon { get; set; } = TimeSpan.FromSeconds(3);

    private DispatcherTimer? _awayTimer;

    /// <summary>The notices of the project. All its windows show the same.</summary>
    internal NoticeList Notices => _together.Notices;

    private void Tell(string text, NoticeKind kind, params NoticeAction[] actions) => Notices.Tell(new(text, actions) { Kind = kind });

    private static string Steps(int count) => count == 1 ? "1 step" : $"{count} steps";

    // ------------------------------------------------------------ the interface to the bus

    /// <summary>
    /// The interface has an address of a line that the project does not have. Routers are asked by all lines, and it does not matter there.
    /// </summary>
    private bool IsInNoLine(BusInfo info) => info is { IsOn: true, Way.Kind: not BusKind.Routing } && _model != null
        && _model.Project.Installations.Of<Installation>().SelectMany(LineChoice.AllOf).Select(l => (int)l.Address).ToHashSet() is { Count: > 0 } lines && !lines.Contains(info.Address & 0xFF00);

    /// <summary>
    /// Devices answer to the address of the interface. When that is not of the line where it is connected, a coupler leads the answers
    /// elsewhere, and the devices seem not to be there. Often it works all the same, so this is only said, and once.
    /// </summary>
    private void TellOfInterface()
    {
        var info = Bus.Info;
        if (!IsInNoLine(info) || _together.InterfaceTold is { } told && told.Address == info.Address && told.Way.IsLike(info.Way!)) return;
        _together.InterfaceTold = (info.Address, info.Way!);
        NoticeAction[] ways = _session == null && _ownBus.ActiveUsb != null ? [new("Set USB Address…", AskUsbAddress)] : NoConnection == null ? [new("Connection Settings…", () => AskToConnect())] : [];
        Notices.Tell(new($"Interface address {KnxAddress.Individual(info.Address)}: line {LineChoice.TextOf(info.Address)} is not in the project. If devices do not respond, assign a free individual address of the connected line to the interface.", ways)
            { Kind = NoticeKind.Warning, Topic = InterfaceTopic });
    }

    // ------------------------------------------------------------ the line to the session

    private void ShowState()
    {
        ShowPeople();
        TellState();
    }

    /// <summary>Tells whether the session can be reached. While it cannot, the notice counts what waits.</summary>
    private void TellState()
    {
        if (!IsFirst || _session is not { } s) return;
        if (s.Trouble is { } why)
        {
            var text = $"{why} Changes are kept and sent again.";
            if (Notices.Find(TroubleTopic) is { } there) there.Text = text;
            else Notices.Tell(new(text, new NoticeAction("Save a Copy…", () => Save(null)) { Stays = true }) { Kind = NoticeKind.Error, Topic = TroubleTopic, CanClose = false });
        }
        else Notices.Close(TroubleTopic);
        if (s.Missing is { } missing && _together.MissingTold != missing)
        {
            _together.MissingTold = missing;
            Log.Write("Session", "ERROR", missing);
            Notices.Tell(new(missing) { Kind = NoticeKind.Error, Topic = "missing" });
        }
        if (s.Away is { } since)
        {
            if (since + Soon - DateTime.Now is var wait && wait > TimeSpan.Zero)
            {
                _awayTimer ??= new(DispatcherPriority.Background, Dispatcher);
                _awayTimer.Tick -= LookAgain;
                _awayTimer.Tick += LookAgain;
                _awayTimer.Interval = wait;
                _awayTimer.Start();
                return;
            }
            var text = $"Session {s.Name} unavailable since {since:t}. {(s.AwayBecause is { } because ? $"{because} " : "")}Changes are kept and sent after reconnection{(s.Waiting == 0 ? "" : $" ({Steps(s.Waiting)} pending)")}.";
            if (Notices.Find(AwayTopic) is { } there) there.Text = text;
            // Who has closed it does not want to hear it again.
            else if (_together.AwayTold != since) Notices.Tell(new(text) { Kind = NoticeKind.Warning, Topic = AwayTopic });
            _together.AwayTold = since;
            Notices.Close(BackTopic);
        }
        else if (s.Waiting == 0 && Notices.Find(AwayTopic) != null)
        {
            Notices.Close(AwayTopic);
            Notices.Tell(new($"Session {s.Name} reconnected. All changes sent.") { Kind = NoticeKind.Good, Topic = BackTopic, Time = TimeSpan.FromSeconds(6) });
        }
    }

    private void LookAgain(object? sender, EventArgs e)
    {
        _awayTimer!.Stop();
        TellState();
    }

    // ------------------------------------------------------------ what somebody may do

    /// <summary>Somebody else has changed what the user may do here.</summary>
    private void HasRight()
    {
        Refresh();
        if (!IsFirst || _session is not { } s) return;
        var who = s.Me?.RightBy ?? "Somebody";
        var text = s.Right switch
        {
            Right.Look => $"{who} has set your access to read-only. Your earlier changes are kept.",
            Right.Draft => $"{who} has set your access to drafts only. Your earlier changes are kept.",
            _ => $"{who} has granted you full access.",
        };
        Log.Write("Session", "INFO", text);
        NoticeAction[] draft = s.Right == Right.Draft && NoDraft == null ? [new("New Draft…", () => Try(AskForDraft))] : [];
        Notices.Tell(new(text, draft) { Kind = s.Right == Right.Work ? NoticeKind.Good : NoticeKind.News, Topic = RightTopic });
    }

    /// <summary>So many devices or values are told in a notice. When there are more, one has to look at all of them before one can say yes.</summary>
    private const int MostParts = 3;
    /// <summary>The same for the letters of what else there is to know.</summary>
    private const int MostNote = 400;

    /// <summary>What an agent wants, in one sentence.</summary>
    private static string WishOf(SessionQuestion q) => $"{q.By} requests permission to {(q.IsAtDoor ? "join the session" : q.Deed switch
    {
        BusDeed.App or BusDeed.Connect => "",
        BusDeed.Write => "write to the bus: ",
        BusDeed.Look => "read protected devices: ",
        _ => "access devices: ",
    } + q.What.TrimEnd('.'))}.";

    /// <summary>
    /// Agents ask before they do something to real devices. The owner of the agent is asked, or everybody who may change the project
    /// when the owner is not there. For them it stays in sight until somebody has answered it, here or in another window. The others
    /// only hear of it.
    /// </summary>
    private void ShowQuestions()
    {
        if (!IsFirst || _session is not { } s) return;
        CloseQuestions(s.Questions);
        foreach (var q in s.Questions.Where(q => !_together.Answered.Contains(q.Id)).Select(Named))
        {
            var (topic, wish, why) = ($"{QuestionTopic}{q.Id}", WishOf(q), s.WhyNotDecide(q));
            var isKnown = _together.Asked.TryGetValue(topic, out var was);
            if (isKnown && was == (why == null) && (why != null || Notices.Find(topic) != null)) continue;
            _together.Asked[topic] = why == null;
            if (!isKnown) Log.Write("Session", "INFO", string.Join("\n", q.Parts.Select(p => $"    {p}").Prepend(wish)));
            var look = new NoticeAction("Details…", () => LookAt(q)) { Stays = true, Details = why == null ? "Show the complete request, or deny it with a reason" : "Show the complete request" };
            if (why != null) { Notices.Tell(new($"{wish} {why}", q.IsAtDoor ? [] : [look]) { Topic = topic }); continue; }
            if (q.IsAtDoor)
            {
                Notices.Tell(new($"{wish} Its program requires the project password. The password is not disclosed to the agent.",
                    new NoticeAction("Allow", () => Answer(q, true)) { Details = "Pass the password to the program of the agent" }, new NoticeAction("Deny", () => Answer(q, false)) { Details = "The agent is informed" })
                    { Kind = NoticeKind.Warning, Topic = topic, CanClose = false, IsPinned = true });
                continue;
            }
            var text = string.Join("\n", q.Parts.Take(MostParts).Select(p => $"{p}").Prepend(wish));
            if (q.Parts.Count > MostParts) text += $"\nand {q.Parts.Count - MostParts} more";
            if (q.Note is { } note) text += $"\n{(note.Length > MostNote ? $"{note[..MostNote].TrimEnd()}…" : note)}";
            // Nobody says yes to something that they cannot see.
            var isWhole = q.Parts.Count <= MostParts && (q.Note?.Length ?? 0) <= MostNote;
            List<NoticeAction> actions = [look, new("Deny", () => Answer(q, false)) { Details = "The agent is informed" }];
            if (isWhole) actions.Insert(0, new("Allow", () => Answer(q, true)) { Details = q.App != null ? "For this agent and this app" : q.Deed == BusDeed.App ? "Until the agent closes the app" : "Once" });
            if (isWhole && QuestionWindow.MayAllowAll(s, q)) actions.Insert(1, new("Allow All Downloads", () => Answer(q, true, true)) { Details = $"Further downloads by {q.By} require no confirmation. This can be changed in the panel Session." });
            Notices.Tell(new(text, [.. actions]) { Kind = NoticeKind.Warning, Topic = topic, CanClose = false, IsPinned = true });
        }
    }

    /// <summary>Of what an app wants to reach the session knows only the addresses. What is there stands in the project.</summary>
    private SessionQuestion Named(SessionQuestion q)
    {
        if (q.Parts.All(p => p.Name.Length > 0)) return q;
        var names = new BusNames();
        names.Use(Model);
        return q with { Parts = [.. q.Parts.Select(p => p.Name.Length > 0 ? p : p with { Name = p.IsGroup ? names.NameOfGroup(p.Address) : names.NameOfDevice(p.Address) })] };
    }

    private void LookAt(SessionQuestion q)
    {
        if (_session is { } s && s.Questions.Any(o => o.Id == q.Id)) new QuestionWindow(Frame, s, q, WishOf(q), (isYes, isForAll, words) => Answer(q, isYes, isForAll, words)).ShowDialog();
    }

    private void Answer(SessionQuestion q, bool isYes, bool isForAll = false, string words = "")
    {
        if (_session is not { } s) return;
        _together.Answered.Add(q.Id);
        s.Answer(q, isYes, isForAll, words);
        Notices.Close($"{QuestionTopic}{q.Id}");
    }

    /// <summary>Takes away the questions that nobody has to answer any more.</summary>
    private void CloseQuestions(IReadOnlyList<SessionQuestion> open)
    {
        var topics = open.Select(q => $"{QuestionTopic}{q.Id}").ToHashSet();
        bool IsOver(string? topic) => topic?.StartsWith(QuestionTopic, StringComparison.Ordinal) == true && !topics.Contains(topic);
        foreach (var n in Notices.Where(n => IsOver(n.Topic)).ToList()) Notices.Remove(n);
        foreach (var t in _together.Asked.Keys.Where(IsOver).ToList()) _together.Asked.Remove(t);
        _together.Answered.RemoveWhere(id => open.All(q => q.Id != id));
    }

    /// <summary>Who decides depends on who is there. When the owner of an agent comes or goes, others are asked.</summary>
    private void AskAgain()
    {
        ShowQuestions();
        if (!IsFirst || _session is not { Draft: null } s) return;
        foreach (var d in s.Drafts.Where(d => d.IsProposal)) TellProposal(s, d, false);
    }

    /// <summary>The session has not done what was wanted here.</summary>
    private void HasRefused(string why)
    {
        // What was answered may still be open.
        if (IsFirst) { _together.Answered.Clear(); ShowQuestions(); }
        Refuse(why);
    }

    // ------------------------------------------------------------ two at the same thing

    /// <summary>Something that was done here is not what it would be if nobody else had been there.</summary>
    private void HasMet(HistoryNews news)
    {
        Refresh();
        if (!IsFirst) return;
        Log.Write("Session", "INFO", news.Text);
        // Who takes something back looks at what comes of it.
        Notices.Tell(new(news.Text) { Kind = news.IsGone ? NoticeKind.Warning : NoticeKind.News, Time = news.IsTurn ? TimeSpan.FromSeconds(20) : null });
    }

    /// <summary>Somebody has set the same as the user, and neither knew of the other.</summary>
    private void HaveCrossed(SameValues same)
    {
        Refresh();
        if (!IsFirst) return;
        var one = same.Values[0];
        Log.Write("Session", "INFO", same.Text);
        var turn = new NoticeAction(same.IsOwn ? "Use Theirs" : "Use Mine", () => Try(() =>
        {
            same.Turn();
            Refresh();
        })) { Details = string.Join("\n", same.Lines.Take(15)) + (same.Count > 15 ? $"\nand {same.Count - 15} more" : "") };
        var show = new NoticeAction("Show", () => { if (_model?.Find(one.Id) is { } there) VisitFromPanel(there); }) { Stays = true, Details = $"Go to {one.What[(one.What.IndexOf(" of ", StringComparison.Ordinal) + 4)..]}" };
        Tell(same.Text, NoticeKind.News, _model?.Find(one.Id) is DomObject and not Installation and not Knx.Ets.Sdk.Project.Project ? [show, turn] : [turn]);
    }

    /// <summary>Somebody else has deleted what the user has in front of them.</summary>
    private void LookForGone()
    {
        if (_session is not { } s) return;
        var gone = Selection.Concat(LastChoice.Things).Select(o => o is ComObjectInstanceRef { Parent: Device d } ? d : o).Distinct().Where(o => !o.IsInProject() && o.Id is { Length: > 0 }).ToList();
        foreach (var by in gone.Select(o => (Of: o, Step: s.WhoHasDeleted(o.Id))).Where(g => g.Step != null).GroupBy(g => g.Step!.Number))
        {
            var step = by.First().Step!;
            var topic = $"gone {step.Number}";
            if (Notices.Find(topic) != null) continue;
            var said = step.Report(out _);
            var names = by.Select(g => said.FirstOrDefault(t => t.Id == g.Of.Id)?.Name ?? Chosen.NameOf(g.Of)).ToList();
            var text = $"Selection deleted by {step.By}: {string.Join(", ", names.Take(3))}{(names.Count > 3 ? $" and {names.Count - 3} more" : "")}.";
            var first = by.First().Of.Id;
            Notices.Tell(new(text, new NoticeAction("Restore", () => Try(() =>
            {
                s.TakeBack([step]);
                Refresh();
                if (_model?.Find(first) is { } there) { RefreshNow(); VisitFromPanel(there); }
            })) { Details = $"Revert “{step.Description}” of {step.By}" }) { Topic = topic });
        }
    }
}
