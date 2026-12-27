using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>Drafts: copies of the project of a session that somebody works in alone.</summary>
public sealed class DraftTests : SeveralPeople
{
    public DraftTests() => ServeWhenNeeded();

    /// <summary>Anna at a window, and an agent of hers. Its changes are proposals.</summary>
    private (Someone Anna, Someone Claude) Two()
    {
        Serve();
        var a = Begin();
        var c = Invited(a, AgentLevel.Minimal);
        Know(a, c);
        return (a, c);
    }

    /// <summary>The same, and Boris with one of his own.</summary>
    private (Someone Anna, Someone Claude, Someone Boris, Someone Other) Four()
    {
        var (a, c) = Two();
        var b = Enter("Boris");
        var o = Invited(b, AgentLevel.Minimal, "Other");
        Know(a, c, b, o);
        return (a, c, b, o);
    }

    private static Draft Only(Someone s, DraftState state)
    {
        s.Wait(() => s.Client.Drafts.Concat(s.Client.FormerDrafts).Any(d => d.State == state));
        return s.Client.Drafts.Concat(s.Client.FormerDrafts).Single(d => d.State == state);
    }

    private string[] Files(string name) => [.. Directory.EnumerateFiles(_store.Folder, name + ".*").Select(f => Path.GetFileName(f)!)];

    [Fact]
    public void A_draft_leaves_the_project_as_it_is()
    {
        var (a, c) = Two();
        var changed = new List<Draft>();
        a.Client.DraftsChanged += changed.AddRange;
        a.Device(0).Name = "Before the draft";
        Same(a, c);
        var draft = c.Client.BeginDraft("  Blinds on the ground floor ");
        Assert.Equal((1, "house+1", "house", "Claude (Anna)", "Blinds on the ground floor", DraftState.Open), (draft.Number, draft.Name, draft.Session, draft.By, draft.About, draft.State));
        Assert.True(draft.IsOfAgent);
        Assert.Equal(draft, Only(a, DraftState.Open));

        var d = Into(c, draft);
        Assert.Equal((draft, null, false), (d.Client.Draft, c.Client.Draft, d.Client.Drafts.Any()));
        Assert.Equal(a.Contents, d.Contents);
        d.Device(0).Name = "In the draft";
        d.Group.GroupAddresses.Add("Blind", 1);
        a.Device(1).Name = "In the project";
        Same(a, c);
        Same(d);
        Assert.Equal(("Before the draft", "In the draft", "Two channels"), (a.Device(0).Name, d.Device(0).Name, d.Device(1).Name));

        // Whoever looks at it has it now and as it was, and it goes on.
        using (var copy = SessionClient.Look(_store, draft, "Anna", "window", cancel: TestContext.Current.CancellationToken))
        {
            Assert.Equal((2, "Blinds on the ground floor"), (copy.Steps, copy.Draft.About));
            var (before, now) = (new Model(copy.Before), new Model(copy.Now));
            Assert.Equal(("Before the draft", "In the draft"), (NameOf(before), NameOf(now)));
            Assert.Equal(1, now.Project.DefaultInstallation.AllGroupAddresses.Count - before.Project.DefaultInstallation.AllGroupAddresses.Count);
            // Both belong to whoever has asked for them.
            now.Project.DefaultInstallation.AllDevices.Of<Device>().First().Name = "Only here";
        }
        Same(d);
        Assert.Equal("In the draft", d.Device(0).Name);
        // And as it was between.
        using (var copy = SessionClient.Look(_store, draft, "Anna", "window", null, [2, 1, 0], null, TestContext.Current.CancellationToken))
            Assert.Equal([("In the draft", 4), ("In the draft", 3), ("Before the draft", 3)], copy.Then.Select(p => new Model(p)).Select(m => (NameOf(m), m.Project.DefaultInstallation.AllGroupAddresses.Count)));

        d.Client.SetReady(true, " 4 blinds, each with up and down. ");
        var ready = Only(a, DraftState.Ready);
        Assert.Equal(("4 blinds, each with up and down.", 1), (ready.Words, a.Client.Drafts.Count));
        d.Wait(() => d.Client.Draft == ready);
        Assert.Equal([DraftState.Open, DraftState.Ready], changed.Select(x => x.State));
        // Who comes now sees it too.
        Assert.Equal(ready, Only(Enter("Boris"), DraftState.Ready));

        a.Client.HasTaken(ready, "all 2 changes.");
        d.Wait(() => !d.Client.IsOpen);
        Assert.Contains("Anna has accepted it: all 2 changes.", d.Heard);
        var over = Only(a, DraftState.Taken);
        Assert.Equal(("Anna has accepted it: all 2 changes.", 0), (over.Words, a.Client.Drafts.Count));
        Assert.Empty(Files("house+1"));
        Assert.Null(_store.Find("house+1"));
        // What is in the project is up to those in it.
        Assert.Equal(("Before the draft", 0, 0), (a.Device(0).Name, a.Client.Lost, d.Client.Lost));

        static string NameOf(Model m) => m.Project.DefaultInstallation.AllDevices.Of<Device>().First().Name;
    }

    [Fact]
    public void A_draft_has_no_file_and_no_bus_and_no_password_of_its_own()
    {
        var (a, _) = Two();
        var draft = a.Client.BeginDraft("Try something");
        var d = Into(a, draft);
        Assert.All(Enum.GetValues<BusDeed>(), deed => Assert.Contains("draft", d.Client.ForbiddenOnBus(deed)));
        var station = (IBusStation)d.Client.Bus;
        Assert.Contains("draft", Assert.Throws<BusException>(() => { using var _ = station.Begin(BusDeed.Look, "Look", TestContext.Current.CancellationToken).GetAwaiter().GetResult(); }).Message);
        Assert.Contains("draft", Assert.Throws<BusException>(() => station.Ask(BusDeed.Load, "Load", cancel: TestContext.Current.CancellationToken).GetAwaiter().GetResult()).Message);

        d.Device(0).Name = "Only a copy";
        var path = Path.Combine(_folder, "copy.knxproj");
        d.Client.Save(path);
        Assert.True(File.Exists(path));
        Assert.Null(d.File.Path);
        Assert.True(d.File.IsChanged);

        // Neither here nor there the password can be another one now.
        Assert.Contains("set in the project, not in a draft", Assert.Throws<NotAllowedException>(() => d.File.Password = "secret").Message);
        a.Wait(() => a.Client.Drafts.Count == 1);
        Assert.Contains("Merge or discard all drafts", Assert.Throws<NotAllowedException>(() => a.File.Password = "secret").Message);
        Assert.Contains("already a draft", Assert.Throws<ValueException>(() => d.Client.BeginDraft("One more")).Message);
        Assert.Equal((null, null), (d.File.Password, a.File.Password));
        // It can be ended from within too.
        d.Client.End();
        Assert.Equal("Anna has discarded the draft.", Only(a, DraftState.Gone).Words);
        a.File.Password = "secret";
        Same(a);
    }

    [Fact]
    public void A_draft_of_a_project_with_a_password_can_only_be_read_with_it()
    {
        Serve();
        var a = Begin();
        a.File.Password = "secret";
        var draft = a.Client.BeginDraft("Quiet");
        Assert.Throws<PasswordException>(() => Into(a, draft));
        var d = Into(a, draft, "secret");
        d.Device(0).Name = "Nobody reads this";
        Same(d);
        foreach (var file in Directory.EnumerateFiles(_store.Folder, "house+1.*").Where(f => !f.EndsWith(".sock", StringComparison.Ordinal) && !f.EndsWith(".lock", StringComparison.Ordinal)))
            Assert.DoesNotContain("Nobody reads this", Text(file));
        Assert.Throws<PasswordException>(() => SessionClient.Look(_store, draft, "Anna", "window", cancel: TestContext.Current.CancellationToken));
        using var copy = SessionClient.Look(_store, draft, "Anna", "window", "secret", cancel: TestContext.Current.CancellationToken);
        Assert.Equal("Nobody reads this", new Model(copy.Now).Project.DefaultInstallation.AllDevices.Of<Device>().First().Name);

        static string Text(string file) { using var f = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), System.Text.Encoding.UTF8); return f.ReadToEnd(); }
    }

    [Fact]
    public void Who_may_only_look_makes_no_drafts()
    {
        var (a, c) = Two();
        Give(a, c, new AgentLevel(Right.Look, BusRight.None));
        Assert.Contains("Read-only access", Assert.Throws<ValueException>(() => c.Client.BeginDraft("Blinds")).Message);
        var b = Enter("Boris");
        a.Wait(() => a.Client.People.Count == 3);
        Give(a, b, Right.Draft);
        var (own, other) = (b.Client.BeginDraft("Heating"), a.Client.BeginDraft("Blinds"));
        b.Wait(() => b.Client.Drafts.Count == 2);
        Assert.Equal((1, 2), (own.Number, other.Number));
        // Somebody who works in drafts may throw away the own ones, and no others.
        Assert.Throws<NotAllowedException>(() => b.Client.ThrowAway(other));
        Assert.Throws<NotAllowedException>(() => b.Client.HasTaken(own, "all"));
        Assert.Throws<NotAllowedException>(Into(b, other).Client.End);
        b.Client.ThrowAway(own);
        a.Client.ThrowAway(other, "Not needed.");
        a.Wait(() => a.Client.FormerDrafts.Count == 2);
        Assert.Equal(["Boris has discarded the draft.", "Anna has discarded the draft: Not needed."], a.Client.FormerDrafts.Select(d => d.Words));
        // Numbers are not given twice, so nobody takes one for another.
        Assert.Equal(3, a.Client.BeginDraft("Heating").Number);
    }

    [Fact]
    public void Nothing_is_done_in_a_draft_while_it_is_held()
    {
        var (a, c) = Two();
        var draft = c.Client.BeginDraft("Blinds");
        var d = Into(c, draft);
        d.Device(0).Name = "First";
        Same(d);
        a.Wait(() => a.Client.Drafts.Count == 1);
        using (var hold = a.Client.Hold(draft))
        {
            Assert.Equal(1, hold.Steps);
            d.Device(0).Name = "Meanwhile";
            d.Wait(() => d.Client.Trouble != null);
            Assert.Equal((1, "The draft is being reviewed."), (d.Client.Waiting, d.Client.Trouble));
        }
        Assert.Contains("already closed", Assert.Throws<NotAllowedException>(() => a.Client.Hold(draft with { Number = 7 })).Message);
        // It was not taken over, and goes on.
        Same(d);
        Assert.Equal((null, 2), (d.Client.Trouble, d.Client.Steps.Count));
        using (a.Client.Hold(draft))
        {
            d.Device(0).Name = "Too late";
            a.Client.HasTaken(draft, "all 1 changes.");
            d.Wait(() => !d.Client.IsOpen);
        }
        // Nothing is lost without a word.
        Assert.Equal(1, d.Client.Lost);
        Assert.Contains("Anna has accepted it: all 1 changes.", Assert.Throws<NotAllowedException>(() => a.Client.Hold(draft)).Message);
    }

    // ------------------------------------------------------------ proposals

    [Fact]
    public void The_owner_decides_on_a_proposal()
    {
        var (a, c, b, o) = Four();
        var draft = c.Client.BeginDraft("Blinds");
        Assert.Equal(("Anna", false), (draft.Owner, draft.IsProposal));
        // The project stays as it is, and the draft is its own.
        Assert.Throws<NotAllowedException>(() => c.Device(0).Name = "No");
        var d = Into(c, draft);
        Assert.Equal(("Claude (Anna)", Right.Work), (d.Client.Me!.Name, d.Client.Right));
        d.Device(0).Name = "Yes";
        Same(d);
        d.Client.SetReady(true, "One device has another name.");
        draft = Only(a, DraftState.Ready);
        Assert.Equal((draft, true, true, false), (Only(b, DraftState.Ready), draft.IsProposal, a.Client.IsAsked(draft), b.Client.IsAsked(draft)));

        // Boris sees it, and is not asked. An agent never decides, whoever has made it.
        const string why = "Anna is in the session and decides on proposals of Claude (Anna).";
        foreach (var what in new Action[] { () => b.Client.HasTaken(draft, "all"), () => b.Client.ThrowAway(draft), () => b.Client.Hold(draft) }) Assert.Equal(why, Assert.Throws<NotAllowedException>(what).Message);
        foreach (var agent in new[] { c, o }) Assert.Equal("An agent cannot decide this. A person does that in the window.", Assert.Throws<NotAllowedException>(() => agent.Client.HasTaken(draft, "all")).Message);
        Assert.Throws<NotAllowedException>(() => o.Client.ThrowAway(draft));

        // The reason comes back to the agent.
        a.Client.ThrowAway(draft, "  The kitchen has no blinds. ");
        d.Wait(() => !d.Client.IsOpen);
        Assert.Contains("Anna has rejected it: The kitchen has no blinds.", d.Heard);
        Assert.Equal("Anna has rejected it: The kitchen has no blinds.", Only(c, DraftState.Gone).Words);

        // It can take back what it has proposed, from here or from in there.
        c.Client.ThrowAway(c.Client.BeginDraft("Heating"));
        Into(c, c.Client.BeginDraft("Doors")).Client.End();
        a.Wait(() => a.Client.FormerDrafts.Count == 3);
        Assert.Equal(["Claude (Anna) has withdrawn it.", "Claude (Anna) has withdrawn it."], a.Client.FormerDrafts.Skip(1).Select(x => x.Words));
    }

    /// <summary>
    /// A draft is thrown away from its session. While another program has its note, that cannot be done. Then the draft
    /// stays as it is, and it can be thrown away later.
    /// </summary>
    [Fact]
    public void A_draft_that_cannot_be_removed_now_can_be_removed_later()
    {
        // Elsewhere a file that somebody has open can be removed.
        if (!OperatingSystem.IsWindows()) return;
        var (a, c) = Two();
        var draft = c.Client.BeginDraft("Heating");
        using (new FileStream(Path.Combine(_store.Folder, draft.Name + ".session"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            Assert.Throws<NotAllowedException>(() => c.Client.ThrowAway(draft));
        Assert.Contains(draft.Name + ".session", Files(draft.Name));
        c.Client.ThrowAway(draft);
        Assert.Equal("Claude (Anna) has withdrawn it.", Only(a, DraftState.Gone).Words);
        Assert.Empty(Files(draft.Name));
    }

    [Fact]
    public void An_agent_changes_only_its_own_proposals()
    {
        var (a, c, b, o) = Four();
        var draft = c.Client.BeginDraft("Blinds");
        var x = Into(o, draft);
        Assert.Equal(("Other (Boris)", Right.Look), (x.Client.Me!.Name, x.Client.Right));
        Assert.Throws<NotAllowedException>(() => x.Device(0).Name = "No");
        // Its program does it all the same.
        x.Client.ForgetRight();
        x.File.History.Forbids = null;
        x.Device(0).Name = "All the same";
        x.Wait(() => x.Heard.Any(h => h.StartsWith("refused: You may not change this draft.", StringComparison.Ordinal)));
        Assert.Contains("You may not change this draft", Assert.Throws<NotAllowedException>(() => x.Client.SetReady(true, "Done")).Message);
        Assert.Throws<NotAllowedException>(x.Client.End);
        // With people it is another thing: whoever may change the project helps.
        var y = Into(b, draft);
        y.Device(0).Name = "Of Boris";
        Same(x, y);

        // An agent works in what its owner has begun, and the agent of somebody else only looks there.
        var together = a.Client.BeginDraft("Together");
        Assert.Equal((Right.Work, Right.Look), (Into(c, together).Client.Right, Into(o, together).Client.Right));
        // One that may change the project may change every draft.
        Give(b, o, AgentLevel.ProjectOnly);
        x.Device(1).Name = "Now it may";
        x.Client.Pump();
        Assert.Equal(Right.Work, Into(o, together).Client.Right);
        // Who is not in the session is nobody in its drafts.
        Assert.Equal(Right.Look, Enter("Anna", session: draft.Name).Client.Right);
        Assert.Contains("only through the session", Assert.ThrowsAny<IOException>(() => Enter("Claude", "agent", session: draft.Name)).Message);
        Assert.Contains("only through the session", Assert.ThrowsAny<IOException>(() => Enter("Claude", "agent", "0123456789abcdef", session: draft.Name)).Message);
    }

    /// <summary>Only the session of a draft says what becomes of it, and only the draft what it is.</summary>
    [Fact]
    public void Nobody_decides_beside_the_session()
    {
        var (a, c) = Two();
        var draft = c.Client.BeginDraft("Blinds");
        a.Wait(() => a.Client.Drafts.Count == 1);
        foreach (var key in new[] { null, "0123456789abcdef" })
        {
            using var there = _store.Connect(draft.Name, TestContext.Current.CancellationToken)!;
            there.Send(Message.Of(Say.Over, w => { w.WriteOptional(key); w.Write((byte)DraftState.Taken); w.Write("I have accepted it."); }));
            there.Send(Message.Of(Say.Hold, w => w.WriteOptional(key)));
            _store.Tell("house", Message.Of(Say.DraftIs, w => { w.WriteDraft(draft with { State = DraftState.Taken, Words = "It is accepted." }); w.WriteOptional(key); }));
        }
        var d = Into(c, draft);
        d.Device(0).Name = "Still open";
        Same(d);
        Same(a, c);
        Assert.Equal((DraftState.Open, 1, 0), (a.Client.Drafts[0].State, a.Client.Drafts.Count, a.Client.FormerDrafts.Count));
    }

    /// <summary>Whoever has no place in the session puts nothing into the list, and brings nothing back that is over.</summary>
    [Fact]
    public void Nobody_makes_up_a_proposal()
    {
        var (a, c) = Two();
        var draft = c.Client.BeginDraft("Blinds");
        a.Wait(() => a.Client.Drafts.Count == 1);
        Into(c, draft).Client.End();
        a.Wait(() => a.Client.FormerDrafts.Count == 1);
        using (var line = _store.Connect("house", TestContext.Current.CancellationToken)!)
        {
            foreach (var key in new[] { null, "0123456789abcdef" })
                foreach (var number in new[] { draft.Number, draft.Number + 1, 77 })
                    foreach (var state in new[] { DraftState.Ready, DraftState.Taken })
                        line.Send(Message.Of(Say.DraftIs, w => { w.WriteDraft(draft with { Number = number, State = state, Words = "Take it" }); w.WriteOptional(key); }));
            // This is answered after all that was before it.
            line.Send(Message.Of(Say.Ask));
            using var r = line.Answer(TimeSpan.FromSeconds(20))!.Open();
            Assert.Equal(0, r.ReadMore(r.ReadInfo()).Waiting);
        }
        a.Device(0).Name = "After that";
        Same(a, c);
        Assert.Equal((0, 1, "Claude (Anna) has withdrawn it."), (a.Client.Drafts.Count, a.Client.FormerDrafts.Count, a.Client.FormerDrafts[0].Words));
    }

    /// <summary>What a draft and its session know each other by is given to the one who has begun it, and once.</summary>
    [Fact]
    public void Nobody_else_gets_the_key_of_a_draft()
    {
        var (a, c) = Two();
        string? KeyFor(Someone who)
        {
            using var line = _store.Connect("house", TestContext.Current.CancellationToken)!;
            line.Send(Message.Of(Say.Who, w => { w.Write(who.Client.Pass); w.Write(1); }));
            using var r = line.Answer(TimeSpan.FromSeconds(20))!.Open();
            Assert.Equal((true, who.Client.Me!.Name), (r.ReadBoolean(), r.ReadString()));
            r.ReadString();
            r.ReadString();
            r.ReadOptional();
            r.ReadByte();
            r.ReadInt32();
            return r.ReadOptional();
        }
        // The agent asks before the process of the draft does.
        var (start, asked) = (_store.Starter!, new List<string?>());
        _store.Starter = name => { asked.Add(KeyFor(c)); start(name); };
        var draft = a.Client.BeginDraft("Doors");
        Assert.Equal([null], asked);
        Assert.Null(KeyFor(a));
        var d = Into(a, draft);
        d.Device(0).Name = "It is there";
        Same(d);
    }

    /// <summary>They are never accepted by themselves, and never forgotten.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void Proposals_wait_for_a_person(bool isDraftGone)
    {
        var (a, c) = Two();
        var b = Enter("Boris");
        var draft = c.Client.BeginDraft("Blinds");
        var d = Into(c, draft);
        d.Device(0).Name = "Blinds";
        d.Client.SetReady(true, "Done");
        d.Client.Dispose();
        a.Wait(() => a.Client.Drafts is [{ IsProposal: true }]);
        // Everything is started again, and Anna has not come back.
        a.Client.Dispose();
        foreach (var server in _servers.ToList()) if (isDraftGone || server.Name == "house") server.Dispose();
        foreach (var one in new[] { b, c }) one.Wait(() => one.Backs > 0 && one.Client.Drafts.Count == 1);
        draft = b.Client.Drafts[0];
        Assert.Equal(("Claude (Anna)", "Anna", DraftState.Ready, "Done"), (draft.By, draft.Owner, draft.State, draft.Words));
        // Boris may change the project, and can decide while Anna is not there.
        b.Wait(() => b.Client.People.Count(p => p.Away == null) == 2);
        Assert.True(b.Client.IsAsked(draft));
        a = Enter("Anna");
        b.Wait(() => b.Client.People.Count(p => p.Away == null) == 3);
        Assert.Equal((false, true), (b.Client.IsAsked(draft), a.Client.IsAsked(draft)));
        // Its program is started again too, and it is still its own.
        var again = Into(c, draft);
        Assert.Equal(Right.Work, again.Client.Right);
        using (a.Client.Hold(draft)) a.Client.HasTaken(draft, "1 of 2 changes.", false);
        c.Wait(() => c.Client.Drafts is [{ State: DraftState.Open }]);
        Assert.Equal("Anna has accepted it in part, it stays open: 1 of 2 changes.", c.Client.Drafts[0].Words);
    }

    [Theory, InlineData(false), InlineData(true)]
    public void Drafts_go_on_after_their_processes_have_gone(bool isDraftGone)
    {
        var main = Serve();
        var a = Begin();
        var draft = a.Client.BeginDraft("Blinds");
        a.Client.BeginDraft("Heating");
        a.Wait(() => a.Client.Drafts.Count == 2);
        var d = Into(a, draft);
        d.Device(0).Name = "Kept";
        Same(d);
        main.Dispose();
        if (isDraftGone) foreach (var own in _servers.Where(s => s.Name != "house").ToList()) own.Dispose();
        // The draft has to ask who that is, and starts its session for that.
        else d.Client.SetReady(true, "Done");

        a.Wait(() => a.Backs > 0 && a.Client.Drafts.Count == 2 && a.Client.Drafts[0].State == (isDraftGone ? DraftState.Open : DraftState.Ready));
        Assert.Equal(["Blinds", "Heating"], a.Client.Drafts.Select(x => x.About));
        Assert.Equal(["house"], _store.All().Select(s => s.Name));
        Assert.Equal(["house+1", "house+2"], _store.Drafts("house").Select(x => x.Name));
        using (var copy = SessionClient.Look(_store, draft, "Anna", "window", cancel: TestContext.Current.CancellationToken)) Assert.Equal((1, "Kept"), (copy.Steps, new Model(copy.Now).Project.DefaultInstallation.AllDevices.Of<Device>().First().Name));
        // One that does not run need not be started to be thrown away.
        foreach (var own in _servers.Where(s => s.Name == "house+2").ToList()) own.Dispose();
        a.Client.ThrowAway(a.Client.Drafts[1]);
        a.Wait(() => a.Client.Drafts.Count == 1);
        Assert.Empty(Files("house+2"));
        Assert.Equal(3, a.Client.BeginDraft("Doors").Number);
    }

    /// <summary>While one program reads the note of a draft or writes it anew, Windows does not let the others have it.</summary>
    [Fact]
    public async Task A_draft_is_found_also_while_somebody_has_its_note()
    {
        var (_, c) = Two();
        var d = Into(c, c.Client.BeginDraft("Blinds"));
        var note = Path.Combine(_store.Folder, d.Client.Name + ".session");
        Task<string[]> found;
        using (new FileStream(note, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            found = Task.Run(() => _store.Drafts("house").Select(x => x.About).ToArray(), TestContext.Current.CancellationToken);
            await Task.Delay(200, TestContext.Current.CancellationToken);
        }
        Assert.Equal(["Blinds"], await found);
        Task said;
        using (new FileStream(note, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            said = Task.Run(() => d.Client.SetReady(true, "Done"), TestContext.Current.CancellationToken);
            await Task.Delay(200, TestContext.Current.CancellationToken);
        }
        await said;
        c.Wait(() => c.Client.Drafts is [{ State: DraftState.Ready }]);
        Assert.Equal(DraftState.Ready, _store.Drafts("house").Single().State);
        Assert.Null(d.Client.Trouble);
    }

    [Fact]
    public async Task Drafts_end_with_their_session()
    {
        var (a, c) = Two();
        var d = Into(c, c.Client.BeginDraft("Blinds"));
        c.Client.BeginDraft("Heating");
        d.Device(0).Name = "Lost";
        Same(d);
        a.Wait(() => a.Client.Drafts.Count == 2);
        a.Client.End();
        d.Wait(() => !d.Client.IsOpen);
        Assert.Contains("Anna has ended the session.", d.Heard);
        await _servers[0].End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal([], Directory.EnumerateFiles(_store.Folder).Select(Path.GetFileName));
        // What somebody has open stays with them.
        Assert.Equal("Lost", d.Device(0).Name);
    }

    /// <summary>Another session may get the name of one that has ended, and the drafts of the old one are none of its own.</summary>
    [Fact]
    public void A_draft_that_was_left_belongs_to_no_other_session()
    {
        var main = Serve();
        var a = Begin();
        a.Client.BeginDraft("Old");
        a.Client.Dispose();
        main.Dispose();
        // As if the session had ended, and nobody could tell its draft.
        foreach (var f in Directory.EnumerateFiles(_store.Folder, "house.*")) File.Delete(f);
        Serve();
        var b = Begin("Boris");
        Same(b);
        Assert.Empty(b.Client.Drafts);
        Assert.Equal("house+2", b.Client.BeginDraft("New").Name);
        b.Wait(() => b.Client.Drafts.Count == 1);
        Assert.Equal("New", b.Client.Drafts[0].About);
    }

    [Theory, InlineData("house", null), InlineData("house+1", "house"), InlineData("my.house+12", "my.house"), InlineData("house+", null), InlineData("house+0", null), InlineData("house+x", null), InlineData("house+1+2", null), InlineData("+1", null)]
    public void The_name_of_a_draft_tells_its_session(string name, string? session)
    {
        Assert.Equal(session, SessionStore.SessionOf(name));
        Assert.Equal(name == "house", SessionStore.IsName(name));
    }
}
