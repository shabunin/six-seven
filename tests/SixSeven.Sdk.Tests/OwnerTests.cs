using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>Whose an agent is, and what follows from that: its name, its rights, and who is asked.</summary>
public sealed class OwnerTests : SeveralPeople
{
    private const ushort Kitchen = 0x0801, Switch = 0x1105;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    public OwnerTests() => ServeWhenNeeded();

    /// <summary>Anna and Boris, each at a window.</summary>
    private (Someone Anna, Someone Boris) Two()
    {
        Serve();
        var (a, b) = (Begin(), Enter("Boris"));
        Know(a, b);
        return (a, b);
    }

    private static string Why(Action what) => Assert.Throws<NotAllowedException>(what).Message;
    private static string[] Names(Someone who) => [.. who.Client.People.Where(p => p.IsAgent).Select(p => p.Name)];

    /// <summary>The session of the test begins to run once more, and everybody comes back.</summary>
    private void Again(params Someone[] all)
    {
        _servers.Last(s => s.Name == "house").Dispose();
        foreach (var one in all) one.Wait(() => one.Backs > 0);
        foreach (var one in all) one.Wait(() => one.Client.People.Count(p => p.Away == null) == all.Length);
    }

    // ------------------------------------------------------------ names

    [Theory]
    [InlineData("Claude Code", "Claude Code (Anna)")]
    // Nobody is taken for the agent of somebody else.
    [InlineData("Claude Code (Boris)", "Claude Code Boris (Anna)")]
    [InlineData("Claude\nCode\t\u202e(", "Claude Code (Anna)")]
    [InlineData("", "Agent (Anna)")]
    [InlineData("()", "Agent (Anna)")]
    [InlineData("A program with a very long name that goes on and on", "A program with a very long name that goe (Anna)")]
    public void The_session_makes_the_name(string program, string name)
    {
        Serve();
        var a = Begin();
        var agent = Invited(a, AgentLevel.Minimal, program);
        Assert.Equal((name, "Anna", true), (agent.Client.Me!.Name, agent.Client.Me.Owner, agent.Client.Me.IsAgent));
    }

    [Fact]
    public async Task The_owner_is_in_the_name_everywhere()
    {
        var bus = new VirtualBus();
        bus.Devices.Add(new(Switch) { Groups = { [Kitchen] = [1] } });
        using var at = new VirtualInterface(bus);
        var (a, b) = Two();
        var one = Invited(a, AgentLevel.Full, "Claude Code");
        var two = Invited(a, AgentLevel.Full, "Claude Code");
        var three = Invited(b, AgentLevel.Full, "Claude Code");
        const string name = "Claude Code 2 (Anna)";
        b.Wait(() => b.Client.People.Count == 5);
        Assert.Equal(["Claude Code (Anna)", name, "Claude Code (Boris)"], Names(b));

        // Steps, and who has taken them back.
        two.Device(0).Name = "Hall";
        Same(a, b, two);
        Assert.Equal(name, Assert.Single(b.Client.Steps).By);
        Assert.Contains(b.Heard, h => h.StartsWith($"{name}: ", StringComparison.Ordinal));
        two.File.History.Undo();
        Same(a, b, two);
        Assert.Equal(name, b.Client.Steps[0].TakenBackBy);
        // Proposals.
        Assert.Equal((name, "Anna"), two.Client.BeginDraft("Blinds") is var d ? (d.By, d.Owner) : default);
        // The connection, telegrams, and who works with devices.
        two.Client.Bus.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        foreach (var x in new[] { b, two }) x.Wait(() => x.Client.Bus.Info.IsOn);
        Assert.Equal(name, b.Client.Bus.Info.By);
        await two.Client.Bus.Link!.ReadGroup(Kitchen, cancel: Cancel);
        b.Wait(() => b.Client.Bus.Last.Count == 2);
        Assert.Equal(name, b.Client.Bus.Last[0].Telegram.Who);
        using (await two.Client.Bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel))
        {
            b.Wait(() => b.Client.Bus.Work != null);
            Assert.Equal(new BusWork(name, "Download 1.1.5"), b.Client.Bus.Work);
            // Only one works with devices at a time, and the other one is told who that is.
            foreach (var other in new[] { one, three })
                Assert.Equal($"Devices are in use by {name}: Download 1.1.5. Wait until this operation is finished.", (await Assert.ThrowsAsync<BusException>(() => other.Client.Bus.Begin(BusDeed.Load, "Download 1.1.6", [0x1106], Cancel))).Message);
        }
        // Who has saved the project.
        two.Client.SaveThere(At("house.knxproj"));
        b.Wait(() => b.Heard.Contains($"{name} saved house.knxproj"));
        // And questions.
        Give(a, two, AgentLevel.ProjectAndBus);
        _ = two.Client.Bus.Ask(BusDeed.Load, "download 1.1.5", [new(Switch, false, "", "the program")], cancel: Cancel);
        Assert.Equal((name, "Anna"), Asked(b) is var q ? (q.By, q.Owner) : default);
        Assert.Equal(name, _store.Find("house")!.People.Single(p => p.Number == two.Client.Number).Name);
    }

    // ------------------------------------------------------------ whose it is

    [Fact]
    public void Nobody_has_invited_it()
    {
        var (a, b) = Two();
        // An invitation that nobody here knows is none.
        var (one, two) = (Enter("Claude Code", "agent"), Enter("Claude Code", "agent", "0123456789abcdef"));
        foreach (var x in new[] { a, b }) x.Wait(() => x.Client.People.Count == 4);
        Assert.Equal(["Claude Code (no owner)", "Claude Code 2 (no owner)"], Names(a));
        Assert.Equal((null, AgentLevel.Minimal, AgentLevel.Minimal), (one.Client.Me!.Owner, one.Client.Me.Level, one.Client.May));
        Assert.Throws<NotAllowedException>(() => one.Device(0).Name = "No");
        // Nobody gives it more before it belongs to somebody.
        Assert.Contains("has no owner", Why(() => a.Client.Allow(Of(a, one), AgentLevel.ProjectOnly)));
        Give(a, b, Right.Draft);
        Assert.Contains("requires full access", Why(() => b.Client.TakeOver(Of(b, one))));
        Assert.Contains("requires full access", Why(() => two.Client.TakeOver(Of(two, one))));

        var draft = one.Client.BeginDraft("Blinds");
        a.Wait(() => a.Client.Drafts.Count == 1);
        Assert.Equal(("Claude Code (no owner)", null), (a.Client.Drafts[0].By, a.Client.Drafts[0].Owner));
        a.Client.TakeOver(Of(a, one));
        one.Wait(() => one.Client.Me!.Owner == "Anna");
        a.Wait(() => Of(a, one).Owner == "Anna" && a.Client.Drafts[0].Owner == "Anna");
        Assert.Equal(("Claude Code (Anna)", AgentLevel.Minimal, "Claude Code (Anna)"), (one.Client.Me!.Name, one.Client.May, a.Client.Drafts[0].By));
        Assert.Equal(["Claude Code (Anna)", "Claude Code 2 (no owner)"], Names(a));
        Give(a, one, AgentLevel.ProjectOnly);
        one.Device(0).Name = "Now it may";
        Same(a, b, one);

        // It cannot be taken away from somebody.
        Give(a, b, Right.Work);
        Assert.Equal("Claude Code (Anna) already belongs to Anna.", Why(() => b.Client.TakeOver(Of(b, one))));
        Assert.Equal("Anna is not an agent.", Why(() => b.Client.TakeOver(Of(b, a))));
    }

    [Fact]
    public void Two_agents_of_one_person_have_their_own_rights()
    {
        var (a, b) = Two();
        var (one, two) = (Invited(a, AgentLevel.ProjectOnly), Invited(a, AgentLevel.Minimal));
        Know(a, b, one, two);
        Assert.Equal(["Claude (Anna)", "Claude 2 (Anna)"], Names(a));
        one.Device(0).Name = "Of the first";
        Assert.Throws<NotAllowedException>(() => two.Device(0).Name = "No");
        Give(a, two, AgentLevel.Full);
        Assert.Equal((AgentLevel.ProjectOnly, AgentLevel.Full), (Of(a, one).Level, Of(a, two).Level));
        two.Device(1).Name = "Of the second";
        Same(a, b, one, two);
        // When the first one has gone its name is free, and the second one keeps its own.
        one.Client.Dispose();
        a.Wait(() => a.Client.People.Count == 3);
        Assert.Equal(["Claude 2 (Anna)"], Names(a));
        Assert.Equal("Claude (Anna)", Invited(a, AgentLevel.Minimal).Client.Me!.Name);
    }

    // ------------------------------------------------------------ rights

    [Fact]
    public void Only_the_owner_gives_an_agent_more()
    {
        var (a, b) = Two();
        var agent = Invited(a, AgentLevel.ProjectAndBus);
        Know(a, b, agent);
        const string why = "Only Anna can extend the rights of Claude (Anna). You can reduce them.";
        Assert.Equal(why, Why(() => b.Client.Allow(Of(b, agent), AgentLevel.Full)));
        // More of the one and less of the other is more too.
        Assert.Equal(why, Why(() => b.Client.Allow(Of(b, agent), new AgentLevel(Right.Look, BusRight.Free))));
        Assert.Equal(why, Why(() => b.Client.Allow(Of(b, agent), AgentLevel.ProjectAndBus, true)));
        // Everybody who may change the project can lower it.
        Give(b, agent, AgentLevel.ProjectOnly);
        a.Wait(() => Of(a, agent).RightBy == "Boris");
        // Now it is less, and Boris cannot give it back either.
        Assert.Equal(why, Why(() => b.Client.Allow(Of(b, agent), AgentLevel.ProjectAndBus)));
        // Around the window: the session says the same.
        b.Client.WantAnyway(Of(b, agent), AgentLevel.Full, true);
        b.Wait(() => b.Heard.Contains($"refused: {why}"));
        a.Client.Pump();
        Assert.Equal(AgentLevel.ProjectOnly, Of(a, agent).Level);
        Give(a, agent, AgentLevel.Full);
        Assert.Equal("Anna", Of(a, agent).RightBy);
        Give(a, b, Right.Draft);
        Assert.Contains("requires full access", Why(() => b.Client.Allow(Of(b, agent), AgentLevel.Minimal)));
        b.Client.WantAnyway(Of(b, agent), AgentLevel.Minimal, false);
        b.Wait(() => b.Heard.Any(h => h.StartsWith("refused: Changing the access of members requires full access to the project", StringComparison.Ordinal)));
        a.Client.Pump();
        Assert.Equal((AgentLevel.Full, false), (Of(a, agent).Level, Of(a, agent).LoadsFreely));
    }

    [Fact]
    public void Nobody_gives_more_than_they_have()
    {
        var (a, b) = Two();
        var before = b.Client.Invite(AgentLevel.Full);
        Give(a, b, Right.Draft);
        const string why = "An agent cannot have more rights than you have in this session.";
        Assert.Equal(why, Why(() => b.Client.Invite(AgentLevel.ProjectOnly)));
        var agent = Enter("Claude", "agent", b.Client.Invite(AgentLevel.Minimal));
        Know(a, b, agent);
        Assert.Equal(why, Why(() => b.Client.Allow(Of(b, agent), AgentLevel.ProjectOnly)));
        // What they may do themselves they can give.
        Give(b, agent, new AgentLevel(Right.Draft, BusRight.Ask));
        // An older invitation does not count for more either.
        var other = Enter("Other", "agent", before);
        Assert.Equal((AgentLevel.Full, new AgentLevel(Right.Draft, BusRight.Free)), (other.Client.Me!.Level, other.Client.May));
        Give(a, b, Right.Look);
        Assert.Equal(why, Why(() => b.Client.Invite(new AgentLevel(Right.Look, BusRight.Ask))));
        b.Client.Invite(AgentLevel.Minimal);
    }

    /// <summary>The lower of both counts: what is set for the agent, and what its owner may do.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task What_the_owner_may_do_counts_too(bool isAgain)
    {
        var (a, b) = Two();
        var (agent, other) = (Invited(b, AgentLevel.Full), Invited(a, AgentLevel.Full, "Other"));
        Know(a, b, agent, other);
        agent.Device(0).Name = "It may";
        void Is(Right project, BusRight bus)
        {
            agent.Wait(() => agent.Client.May == new AgentLevel(project, bus));
            // What is set stays, and the other agent has another owner.
            Assert.Equal((AgentLevel.Full, AgentLevel.Full), (agent.Client.Me!.Level, other.Client.May));
        }

        Give(a, b, Right.Draft);
        Is(Right.Draft, BusRight.Free);
        Assert.Throws<NotAllowedException>(() => agent.Device(0).Name = "No");
        Assert.Contains("loading and restarting devices requires full access to the project", (await Assert.ThrowsAsync<BusException>(() => agent.Client.Bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel))).Message);
        Give(a, b, Right.Look);
        Is(Right.Look, BusRight.None);
        if (isAgain) Again(a, b, agent, other);
        Is(Right.Look, BusRight.None);

        // Boris goes, and nothing comes back by that. Nor when Boris comes again.
        b.Client.Dispose();
        a.Wait(() => a.Client.People.Count == 3);
        Is(Right.Look, BusRight.None);
        b = Enter("Boris");
        Is(Right.Look, BusRight.None);
        a.Wait(() => a.Client.People.Count == 4);
        Give(a, b, Right.Work);
        Is(Right.Work, BusRight.Free);
        agent.Device(0).Name = "It may again";
        Same(a, b, agent, other);
    }

    /// <summary>The line of the owner is broken, and somebody lowers the owner meanwhile.</summary>
    [Fact]
    public void An_owner_who_is_away_can_be_lowered_too()
    {
        var (a, b) = Two();
        var agent = Invited(b, AgentLevel.Full);
        Know(a, b, agent);
        b.Client.Cut();
        a.Wait(() => Of(a, b).Away != null);
        a.Client.Allow(Of(a, b), Right.Draft);
        agent.Wait(() => agent.Client.May == new AgentLevel(Right.Draft, BusRight.Free));
        b.Wait(() => b.Client.IsConnected && b.Client.Right == Right.Draft);
        Assert.Equal(new AgentLevel(Right.Draft, BusRight.Free), agent.Client.May);
    }

    [Theory, InlineData(false), InlineData(true)]
    public void A_restarted_agent_gets_its_old_level_back(bool isAgain)
    {
        var (a, b) = Two();
        var pass = a.Client.Invite(AgentLevel.Full);
        var agent = Enter("Claude", "agent", pass);
        Know(a, b, agent);
        Give(b, agent, AgentLevel.Minimal);
        agent.Client.Dispose();
        a.Wait(() => a.Client.People.Count == 2);
        if (isAgain) Again(a, b);
        // Not what the invitation was made for, but what was said last.
        agent = Enter("Claude", "agent", pass);
        Assert.Equal(("Claude (Anna)", AgentLevel.Minimal, "Boris"), (agent.Client.Me!.Name, agent.Client.May, agent.Client.Me.RightBy));
        a.Wait(() => a.Client.People.Count == 3);
        Give(a, agent, AgentLevel.ProjectOnly);

        // Its program was killed, and is there again before anybody has noticed that.
        agent.Client.Cut();
        var next = Enter("Claude", "agent", pass);
        Assert.Equal(AgentLevel.ProjectOnly, next.Client.May);
        // Two that have the same invitation belong to the same owner, and none gets more than the other one has.
        a.Wait(() => a.Client.People.Count == 4 && a.Client.People.All(p => p.Away == null) || Pump(agent));
        Assert.Equal(["Claude (Anna)", "Claude 2 (Anna)"], Names(a).Order());
        Assert.Equal((AgentLevel.ProjectOnly, AgentLevel.ProjectOnly), (agent.Client.May, next.Client.May));

        static bool Pump(Someone who) { who.Client.Pump(); return false; }
    }

    // ------------------------------------------------------------ who is asked

    /// <summary>It is asked, and the task is over when somebody has answered.</summary>
    private static Task Load(Someone agent, string device = "1.1.5") => agent.Client.Bus.Ask(BusDeed.Load, $"download {device}", [new(Switch, false, "", "the program")], cancel: Cancel).WaitAsync(Soon, Cancel);

    [Fact]
    public async Task The_owner_is_asked()
    {
        var (a, b) = Two();
        var agent = Invited(a, AgentLevel.ProjectAndBus);
        Know(a, b, agent);
        var asking = Load(agent);
        var q = Asked(b);
        Assert.Equal((true, false), (a.Client.IsAsked(Asked(a)), b.Client.IsAsked(q)));
        Assert.Empty(agent.Client.Questions);
        b.Client.Answer(q, true);
        b.Wait(() => b.Heard.Contains("refused: Anna is in the session and decides on Claude (Anna)."));
        Assert.False(asking.IsCompleted);

        // Anna goes without an answer. Boris may change the project, and can answer now.
        a.Client.Dispose();
        b.Wait(() => b.Client.People.Count == 2);
        Assert.True(b.Client.IsAsked(q));
        Assert.False(asking.IsCompleted);
        // When Anna comes back, it is Anna again.
        a = Enter("Anna");
        b.Wait(() => b.Client.People.Count == 3);
        Assert.Equal((true, false), (a.Client.IsAsked(Asked(a)), b.Client.IsAsked(q)));
        // And who may not change the project does not answer, not even as the owner.
        Give(b, a, Right.Draft);
        agent.Wait(() => agent.Client.May.Project == Right.Draft);
        Assert.Contains("requires full access to the project", (await Assert.ThrowsAsync<BusException>(() => asking)).Message);
        Give(b, a, Right.Work);
        asking = Load(agent);
        a.Client.Answer(Asked(a), true);
        await asking;
    }

    /// <summary>Nobody is there who could answer, and that is no yes.</summary>
    [Fact]
    public async Task A_question_waits_for_a_person()
    {
        var (a, b) = Two();
        var agent = Invited(a, AgentLevel.ProjectAndBus);
        Know(a, b, agent);
        Give(a, b, Right.Look);
        var asking = Load(agent);
        a.Client.Dispose();
        b.Wait(() => b.Client.People.Count == 2);
        Assert.False(b.Client.IsAsked(Asked(b)));
        b.Client.Answer(Asked(b), true);
        b.Wait(() => b.Heard.Contains("refused: This decision requires full access to the project."));
        b.Client.Dispose();
        await Task.Delay(100, Cancel);
        Assert.False(asking.IsCompleted);
        var c = Enter("Clara");
        Assert.True(c.Client.IsAsked(Asked(c)));
        c.Client.Answer(Asked(c), true);
        await asking;
        // An agent that has gone does not want to know any more.
        asking = Load(agent);
        Asked(c);
        agent.Client.Dispose();
        await Assert.ThrowsAsync<BusException>(() => asking);
        c.Wait(() => c.Client.Questions.Count == 0);
    }

    [Fact]
    public async Task All_downloads_are_allowed_to_one_agent()
    {
        var (a, b) = Two();
        var (one, two) = (Invited(a, AgentLevel.ProjectAndBus), Invited(a, AgentLevel.ProjectAndBus));
        Know(a, b, one, two);
        var asking = Load(one);
        a.Client.Answer(Asked(a), true, isForAll: true);
        await asking;
        a.Wait(() => a.Client.Questions.Count == 0 && Of(a, one).LoadsFreely);
        (await one.Client.Bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel)).Dispose();
        // From now on it is not asked, but for resets it is.
        await Load(one);
        for (var i = 0; i < 2; i++) (await one.Client.Bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel)).Dispose();
        Assert.Contains("Nobody was asked", (await Assert.ThrowsAsync<BusException>(() => one.Client.Bus.Begin(BusDeed.Reset, "Restart 1.1.5", [Switch], Cancel))).Message);
        // The other one is.
        Assert.False(Of(a, two).LoadsFreely);
        Assert.Contains("Nobody was asked", (await Assert.ThrowsAsync<BusException>(() => two.Client.Bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel))).Message);

        // Boris can allow one download while Anna is not there, and not all.
        asking = Load(two);
        a.Client.Dispose();
        b.Wait(() => b.Client.People.Count == 3);
        b.Client.Answer(Asked(b), true, isForAll: true);
        b.Wait(() => b.Heard.Contains("refused: Only Anna can allow all downloads of Claude 2 (Anna). This download can be allowed."));
        Assert.False(asking.IsCompleted);
        b.Client.Answer(Asked(b), true);
        await asking;
        // Everybody who may change the project can end that.
        b.Client.Allow(Of(b, one), AgentLevel.ProjectAndBus);
        b.Wait(() => !Of(b, one).LoadsFreely);
        Assert.Contains("Nobody was asked", (await Assert.ThrowsAsync<BusException>(() => one.Client.Bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel))).Message);
    }
}
