using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>What people may do in a session. For agents see <see cref="LevelTests"/> and <see cref="OwnerTests"/>.</summary>
public sealed class RightsTests : SeveralPeople
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Anna sits at a window, and Boris at another one.</summary>
    private (Someone A, Someone B) Two()
    {
        Serve();
        var (a, b) = (Begin(), Attach());
        Know(a, b);
        return (a, b);
    }

    // ------------------------------------------------------------ coming in

    [Fact]
    public void Who_does_not_know_the_password_is_not_seen()
    {
        var (a, b) = Two();
        a.File.Password = "attic";
        b.Wait(() => b.File.Password == "attic");
        var seen = 0;
        a.Client.PeopleChanged += () => seen++;
        for (var i = 0; i < 3; i++) Assert.False(Assert.Throws<PasswordException>(() => Attach("Carla")).IsWrong);
        var c = new Someone(Keep(SessionClient.Attach(_store, "house", "Carla", "window", _ => { }, "attic")));
        a.Wait(() => a.Client.People.Count == 3);
        // Nobody had a place for a moment.
        Assert.Equal((3, 1), (c.Client.Number, seen));
    }

    [Fact]
    public async Task An_agent_at_the_door_gets_the_password_from_its_owner()
    {
        Serve();
        var a = Begin();
        a.File.Password = "attic";
        a.Client.Arrive();
        var (b, c) = (Enter("Boris", password: "attic"), Enter("Carla", password: "attic"));
        Know(a, b, c);
        Give(a, c, Right.Look);
        var pass = a.Client.Invite(AgentLevel.Minimal);
        Task<string> Knock(string? pass, CancellationToken cancel) => SessionClient.Knock(_store, "house", "Claude Code", pass, cancel);

        var knock = Knock(pass, Cancel);
        var q = Asked(b);
        Assert.Equal((true, 0, "Claude Code (Anna)", "Anna", null), (q.IsAtDoor, q.Person, q.By, q.Owner, q.Note));
        // All see it, and one is asked.
        Assert.Equal((true, false, false), (a.Client.IsAsked(Asked(a)), b.Client.IsAsked(q), c.Client.IsAsked(Asked(c))));
        b.Client.Answer(q, true);
        b.Wait(() => b.Heard.Contains("refused: Anna is in the session and decides on Claude Code (Anna)."));
        Assert.False(knock.IsCompleted);
        a.Client.Answer(q, true);
        Assert.Equal("attic", await knock);
        foreach (var one in new[] { a, b, c }) one.Wait(() => one.Client.Questions.Count == 0);

        // Without an invitation it has no owner, and everybody who may change the project can answer.
        knock = Knock(null, Cancel);
        q = Asked(a);
        Assert.Equal(("Claude Code (no owner)", null), (q.By, q.Owner));
        Assert.Equal((true, true, false), (a.Client.IsAsked(q), b.Client.IsAsked(Asked(b)), c.Client.IsAsked(Asked(c))));
        b.Client.Answer(q, false, words: "Not today.");
        Assert.Equal("Boris does not want that: Not today.", (await Assert.ThrowsAsync<IOException>(() => knock)).Message);
        a.Wait(() => a.Client.Questions.Count == 0);

        // Nobody has to answer somebody who has gone.
        using (var gone = new CancellationTokenSource())
        {
            knock = Knock(pass, gone.Token);
            Asked(a);
            await gone.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => knock);
            a.Wait(() => a.Client.Questions.Count == 0);
        }

        // It waits when all have left, and is never let in by itself.
        knock = Knock(pass, Cancel);
        Asked(a);
        foreach (var one in new[] { a, b, c }) one.Client.Dispose();
        await Task.Delay(100, Cancel);
        Assert.False(knock.IsCompleted);
        var d = Enter("Dora", password: "attic");
        q = Asked(d);
        Assert.True(d.Client.IsAsked(q));
        d.Client.Answer(q, true);
        Assert.Equal("attic", await knock);
    }

    // ------------------------------------------------------------ the project

    [Theory, InlineData(Right.Look, "Read-only access to this session: the project cannot be changed."), InlineData(Right.Draft, "Drafts only: the project itself cannot be changed in this session.")]
    public void Who_may_not_change_the_project_does_not(Right right, string why)
    {
        var (a, b) = Two();
        b.Device(0).Name = "Before";
        a.Device(1).Name = "Of Anna";
        Same(a, b);
        var changes = 0;
        b.Client.RightChanged += () => changes++;
        Give(a, b, right);
        Assert.Equal((1, right, why, "Anna"), (changes, b.Client.Right, b.Client.Forbidden, b.Client.Me!.RightBy));
        var (before, history) = (b.Contents, b.File.History);

        void Refused(Action what) => Assert.Equal(why, Assert.Throws<NotAllowedException>(what).Message);
        Refused(() => b.Device(0).Name = "After");
        Refused(() => b.Delete(b.Device(0)));
        Refused(() => b.All.Buildings.Add("House", Knx.Ets.Common.Types.Enumerations.BuildingPartType.Building));
        Refused(history.Undo);
        Refused(() => b.Client.TakeBack([b.Client.Steps.Single(s => s.By == "Anna")]));
        Refused(() => b.File.Password = "secret");
        Assert.Null(b.File.Password);
        // What the program would note by itself does not stay here alone.
        history.Quietly(() => b.Device(0).Xml.SetAttributeValue("Comment", "quiet"));
        Assert.Equal((before, 0), (b.Contents, b.Client.Waiting));

        // The file belongs to those who work, and a copy to anybody.
        a.Client.Save(At("house.knxproj"));
        b.Wait(() => b.Heard.Contains("Anna saved house.knxproj"));
        Assert.StartsWith(why, Assert.Throws<NotAllowedException>(() => b.Client.Save(At("house.knxproj"))).Message);
        b.Client.Save(At("copy.knxproj"));
        Assert.True(File.Exists(At("copy.knxproj")));
        Assert.Equal((At("house.knxproj"), At("house.knxproj")), (a.File.Path, b.File.Path));

        // They see all that the others do, and can do it themselves when they may again.
        a.Device(0).Description = "Seen";
        Same(a, b);
        Assert.Equal("Seen", b.Device(0).Description);
        Give(a, b, Right.Work);
        Assert.Equal((2, null), (changes, b.Client.Forbidden));
        history.Undo();
        Same(a, b);
        Assert.Equal("", a.Device(0).Name);
    }

    /// <summary>Nothing gets lost that was done before one could know of it.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void What_was_done_before_still_arrives(bool isAway)
    {
        var (a, b) = Two();
        if (isAway)
        {
            b.Client.Cut();
            b.Wait(() => !b.Client.IsConnected);
            a.Wait(() => Of(a, b).Away != null);
        }
        else b.Client.IsSlow = true;
        b.Device(0).Name = "On its way";
        b.Device(1).Name = "This too";
        a.Client.Allow(Of(a, b), Right.Look);
        b.Wait(() => b.Client.Right == Right.Look);
        Assert.Throws<NotAllowedException>(() => b.Device(0).Description = "Too late");
        Same(a, b);
        Assert.Equal(("On its way", "This too", 0), (a.Device(0).Name, a.Device(1).Name, b.Lost.Count));
        // From here on the session does not take anything from there, whatever the program there does.
        b.File.History.Forbids = null;
        a.Wait(() => a.Client.Steps.Count == 2);
        b.Client.ForgetRight();
        b.Device(0).Name = "Not allowed";
        b.Wait(() => !b.Client.IsOpen);
        Assert.Contains("Changing the project of session house requires full access.", b.Heard);
        a.Client.Pump();
        Assert.Equal("On its way", a.Device(0).Name);
    }

    [Fact]
    public void There_is_always_somebody_who_may_change_that()
    {
        var (a, b) = Two();
        var agent = Invited(a, AgentLevel.Full);
        Know(a, b, agent);
        Assert.Contains("Your own access can only be changed by another member", Assert.Throws<NotAllowedException>(() => a.Client.Allow(a.Client.Me!, Right.Look)).Message);
        // An agent gives no rights, and does not end the session, whatever it may do with the project.
        Assert.True(agent.Client.Me!.IsAgent);
        Assert.Throws<NotAllowedException>(() => agent.Client.Allow(Of(agent, b), Right.Look));
        Assert.Throws<NotAllowedException>(agent.Client.End);
        Give(a, b, Right.Draft);
        Assert.Throws<NotAllowedException>(() => b.Client.Allow(Of(b, a), Right.Look));
        Assert.Throws<NotAllowedException>(b.Client.End);
        Assert.True(a.Client.IsOpen && b.Client.IsOpen && agent.Client.IsOpen);
        // Out of the session the project is one's own.
        b.Client.Dispose();
        b.Device(0).Name = "Mine";
        a.Client.End();
        agent.Wait(() => !agent.Client.IsOpen);
        agent.Device(0).Name = "Mine";
    }

    /// <summary>Or to go and to come again would be a way around it.</summary>
    [Fact]
    public void Who_may_do_less_still_does_when_coming_again()
    {
        var (a, b) = Two();
        Give(a, b, Right.Look);
        b.Client.Dispose();
        b = Attach();
        Assert.Equal((Right.Look, "Anna"), (b.Client.Right, b.Client.Me!.RightBy));
        // Another window of the same person too.
        var other = Enter("Boris");
        Assert.Equal((Right.Look, "Boris 2", "Boris"), (other.Client.Right, other.Client.Me!.Name, other.Client.Me.Own));
        // When one of them may do more again, that is what counts for the next one.
        a.Wait(() => a.Client.People.Count == 3);
        Give(a, other, Right.Work);
        Assert.Equal(Right.Work, Attach().Client.Right);
    }

    [Fact]
    public void Somebody_can_always_work()
    {
        var (a, b) = Two();
        Give(a, b, Right.Look);
        b.Client.Dispose();
        a.Client.Dispose();
        Empty();
        // Anna has left for good, and nobody else could say anything about it.
        Assert.Equal(Right.Work, Attach().Client.Right);
    }

    [Fact]
    public void Rights_stay_when_the_process_was_away()
    {
        var server = Serve();
        var (a, b) = (Begin(), Attach());
        Know(a, b);
        Give(a, b, Right.Look);
        server.Dispose();
        a.Wait(() => !a.Client.IsConnected);
        b.Wait(() => !b.Client.IsConnected);
        Serve();
        a.Wait(() => a.Client.IsConnected && a.Client.People.Count == 2 && a.Client.People.All(p => p.Away == null));
        b.Wait(() => b.Client.IsConnected && b.Client.People.Count == 2);
        Assert.Equal((Right.Look, Right.Look, "Anna"), (b.Client.Right, Of(a, b).Right, Of(a, b).RightBy));
        b.Client.Dispose();
        Assert.Equal(Right.Look, Attach().Client.Right);
    }

    // ------------------------------------------------------------ the bus

    [Fact]
    public async Task Who_only_looks_only_listens()
    {
        var bus = new VirtualBus();
        bus.Devices.Add(new(0x1105) { Groups = { [0x0801] = [1] } });
        using var at = new VirtualInterface(bus);
        var (a, b) = Two();
        a.Client.Bus.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        b.Wait(() => b.Client.Bus.Info.IsOn);
        Give(a, b, Right.Look);
        const string why = "Read-only access to this session: only listening to the bus is possible.";
        Assert.Equal(why, (await Assert.ThrowsAsync<NotSentException>(() => b.Client.Bus.Link!.Send(Telegram.ToGroup(Service.GroupValueWrite, 0x0801, [0], true), Cancel))).Message);
        Assert.Equal(why, (await Assert.ThrowsAsync<BusException>(() => b.Client.Bus.Begin(BusDeed.Load, "Download 1.1.5", Cancel))).Message);
        b.Client.Bus.Close();
        b.Wait(() => b.Client.Bus.Info.Error == why);
        b.Client.Bus.ListenOnly(true);
        Assert.Equal([1], (await a.Client.Bus.Link!.ReadGroup(0x0801, cancel: Cancel))!.Value!);
        b.Wait(() => b.Client.Bus.Last.Count >= 2);
        Assert.Equal((true, false), (a.Client.Bus.Info.IsOn, a.Client.Bus.Info.ListensOnly));
    }

    /// <summary>What is loaded is noted in the project, so who may not change that loads nothing.</summary>
    [Fact]
    public async Task Who_makes_drafts_loads_nothing()
    {
        var bus = new VirtualBus();
        bus.Devices.Add(new(0x1105) { Groups = { [0x0801] = [1] } });
        using var at = new VirtualInterface(bus);
        var (a, b) = Two();
        Give(a, b, Right.Draft);
        b.Client.Bus.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        b.Wait(() => b.Client.Bus.Info.IsOn);
        Assert.Equal([1], (await b.Client.Bus.Link!.ReadGroup(0x0801, cancel: Cancel))!.Value!);
        const string why = "Drafts only: loading and restarting devices requires full access to the project.";
        foreach (var deed in new[] { BusDeed.Load, BusDeed.Reset }) Assert.Equal(why, (await Assert.ThrowsAsync<BusException>(() => b.Client.Bus.Begin(deed, "1.1.5", Cancel))).Message);
        await using var d = new BusDevice(b.Client.Bus.Link!, 0x1105);
        Assert.Equal(why, (await Assert.ThrowsAsync<NotSentException>(() => d.Restart(Cancel))).Message);
        (await b.Client.Bus.Begin(BusDeed.Look, "Compare 1.1.5", Cancel)).Dispose();
    }
}
