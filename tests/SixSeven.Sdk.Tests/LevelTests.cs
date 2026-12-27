using System.Collections.Concurrent;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using Line = SixSeven.Core.Sessions.Line;

namespace SixSeven.Sdk.Tests;

/// <summary>What an agent may do at each level. The session decides that, whatever the program of the agent does or says.</summary>
public sealed class LevelTests : SeveralPeople
{
    private const ushort Kitchen = 0x0801, Switch = 0x1105, Dimmer = 0x1106;
    private readonly VirtualBus _bus = new();
    private readonly VirtualInterface _at;

    public LevelTests()
    {
        ServeWhenNeeded();
        _bus.Devices.Add(new(Switch) { Groups = { [Kitchen] = [1] } });
        _bus.Devices.Add(new(Dimmer));
        _at = Keep(new VirtualInterface(_bus));
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);
    private BusWay Lab => new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = _at.Port };

    /// <summary>All that can be set, also what has no name.</summary>
    public static TheoryData<Right, BusRight> All => [.. from p in Enum.GetValues<Right>() from b in Enum.GetValues<BusRight>() select (p, b)];

    /// <summary>Anna at a window, with the bus.</summary>
    private Someone Anna()
    {
        Serve();
        var a = Begin();
        a.Client.Bus.Open(Lab);
        a.Wait(() => a.Client.Bus.Info.IsOn);
        return a;
    }

    /// <summary>The same, and an agent of hers.</summary>
    private (Someone Anna, Someone Agent) With(AgentLevel level)
    {
        var a = Anna();
        var agent = Invited(a, level);
        Know(a, agent);
        return (a, agent);
    }

    private static async Task<string> Refused(Func<Task> what) => (await Assert.ThrowsAnyAsync<BusException>(what)).Message;

    // ------------------------------------------------------------ the project

    [Fact]
    public void The_levels_have_names()
    {
        Assert.Equal(["Minimal", "Project", "Project and bus", "Full"], AgentLevel.Usual.Select(l => l.Name));
        // The list of the members shows the name and no more. One that may use the bus is not called like one that may not.
        Assert.Equal(["Read-only", "Read-only and bus", "Read-only and full bus"], Enum.GetValues<BusRight>().Select(b => new AgentLevel(Right.Look, b).Name));
        Assert.Equal(9, Enum.GetValues<Right>().SelectMany(p => Enum.GetValues<BusRight>().Select(b => new AgentLevel(p, b).Name)).Distinct().Count());
        Assert.Equal([(Right.Draft, BusRight.None), (Right.Work, BusRight.None), (Right.Work, BusRight.Ask), (Right.Work, BusRight.Free)], AgentLevel.Usual.Select(l => (l.Project, l.Bus)));
        Assert.Equal(new AgentLevel(Right.Draft, BusRight.Ask), new AgentLevel(Right.Work, BusRight.Ask).AtMost(new(Right.Draft, BusRight.Free)));
        Assert.False(new AgentLevel(Right.Draft, BusRight.Ask).IsWithin(AgentLevel.ProjectOnly));
    }

    [Theory, MemberData(nameof(All))]
    public void The_project_at_each_level(Right project, BusRight bus)
    {
        var (a, agent) = With(new(project, bus));
        Assert.Equal((new AgentLevel(project, bus), project), (agent.Client.May, agent.Client.Right));
        // No agent has to do with the password, and none writes files itself.
        Assert.Throws<NotAllowedException>(() => agent.File.Password = "secret");
        Assert.Throws<NotAllowedException>(() => agent.Client.Save(At("copy.knxproj")));
        var (name, before) = (a.Device(0).Name, a.Contents);
        if (project == Right.Work)
        {
            agent.Device(0).Name = "Of the agent";
            Same(a, agent);
            // Each change can be undone, by itself and by everybody who may change the project.
            a.Client.TakeBack([a.Client.Steps.Single()]);
            Same(a, agent);
            Assert.Equal(name, agent.Device(0).Name);
            Assert.Equal(At("house.knxproj"), agent.Client.SaveThere(At("house.knxproj")).Path);
            a.Wait(() => a.Heard.Contains("Claude (Anna) saved house.knxproj"));
            Assert.Equal(At("house.knxproj"), a.Client.FilePath);
            // It never writes over something else.
            File.WriteAllText(At("other.knxproj"), "Mine");
            Assert.ThrowsAny<IOException>(() => agent.Client.SaveThere(At("other.knxproj"), true));
            Assert.Equal("Mine", File.ReadAllText(At("other.knxproj")));
            return;
        }
        Assert.Throws<NotAllowedException>(() => agent.Device(0).Name = "No");
        // Its program thinks that it may.
        agent.Client.ForgetRight();
        agent.File.History.Forbids = null;
        agent.Device(0).Name = "All the same";
        agent.Wait(() => agent.Heard.Contains(project == Right.Look ? "refused: Claude (Anna) can only look in this session." : "refused: Claude (Anna) may not change the project itself. Its changes are proposals."));
        Assert.ThrowsAny<Exception>(() => agent.Client.SaveThere(At("house.knxproj")));
        Same(a, agent);
        Assert.Equal((before, 0, false), (a.Contents, a.Client.Steps.Count, File.Exists(At("house.knxproj"))));
        // A proposal is another thing.
        if (project == Right.Look) Assert.Throws<ValueException>(() => agent.Client.BeginDraft("Blinds"));
        else Assert.Equal("Claude (Anna)", agent.Client.BeginDraft("Blinds").By);
    }

    // ------------------------------------------------------------ the bus

    /// <summary>Something that is asked for and then done.</summary>
    private sealed record Deed(BusDeed Kind, string What, BusPart[] Parts, Func<IBusStation, Task> Do);

    private static async Task Restart(IBusStation bus, ushort device)
    {
        await using var d = new BusDevice(bus.Link!, device);
        await d.Restart(Cancel);
    }

    private static async Task Disconnect(IBusStation bus)
    {
        var told = new TaskCompletionSource<BusInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Hear(BusInfo i) => told.TrySetResult(i);
        bus.Changed += Hear;
        bus.Close();
        try { if ((await told.Task.WaitAsync(Soon, Cancel)).Error is { } why) throw new BusException(why); }
        finally { bus.Changed -= Hear; }
    }

    private static Telegram Off => Telegram.ToGroup(Service.GroupValueWrite, Kitchen, [0], true);
    private static BusPart ToOff => new(Kitchen, true, "Kitchen", "Off") { Value = [0], IsShort = true };

    private static readonly Deed[] Deeds =
    [
        new(BusDeed.Write, "send a value", [ToOff], bus => bus.Link!.Send(Off, Cancel)),
        new(BusDeed.Load, "download a device", [new(Switch, false, "Two channels", "the parameters")], async bus => { using (await bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel)) await Restart(bus, Switch); }),
        new(BusDeed.Reset, "restart a device", [new(Switch, false, "Two channels", "a restart")], async bus => { using (await bus.Begin(BusDeed.Reset, "Restart 1.1.5", [Switch], Cancel)) await Restart(bus, Switch); }),
        // This one is last, for then there is no bus any more.
        new(BusDeed.Connect, Rights.Disconnecting, [], Disconnect),
    ];

    [Theory, MemberData(nameof(All))]
    public async Task The_bus_at_each_level(Right project, BusRight right)
    {
        var (a, agent) = With(new(project, right));
        IBusStation bus = agent.Client.Bus;
        Assert.True(bus.Info.IsOn);
        Assert.Equal([1], (await a.Client.Bus.Link!.ReadGroup(Kitchen, cancel: Cancel))!.Value!);
        // It never stops others from sending, and never lets them again.
        bus.ListenOnly(true);
        if (right == BusRight.None)
        {
            Assert.Equal(Rights.NoBus, await Refused(() => bus.Link!.ReadGroup(Kitchen, cancel: Cancel)));
            Assert.Equal(Rights.NoBus, await Refused(() => bus.Begin(BusDeed.Look, "Look for devices at 1.1", Cancel)));
            foreach (var deed in Deeds)
            {
                Assert.Equal(Rights.NoBus, await Refused(() => bus.Ask(deed.Kind, deed.What, deed.Parts, cancel: Cancel)));
                Assert.Equal(Rights.NoBus, await Refused(() => deed.Do(bus)));
            }
            Assert.Empty(bus.Last);
            Assert.Empty(a.Client.Questions);
            Assert.True(a.Client.Bus.Info is { IsOn: true, CanSend: true });
            Assert.Empty(_bus.Changes);
            return;
        }
        Assert.Equal([1], (await bus.Link!.ReadGroup(Kitchen, cancel: Cancel))!.Value!);
        using (await bus.Begin(BusDeed.Look, "Look for devices at 1.1", Cancel))
            await using (var d = new BusDevice(bus.Link!, Switch)) Assert.Equal(0x07B0, await d.Descriptor(Cancel));
        Assert.Empty(_bus.Changes);
        foreach (var deed in Deeds)
        {
            var isAsked = false;
            Task Ask() => bus.Ask(deed.Kind, deed.What, deed.Parts, "It is dark.", () => isAsked = true, Cancel).WaitAsync(Soon, Cancel);
            if (right == BusRight.Free)
            {
                await Ask();
                Assert.False(isAsked);
                await deed.Do(bus);
                if (deed.Kind != BusDeed.Connect) { Assert.NotEmpty(_bus.Changes); await deed.Do(bus); }
                continue;
            }
            var done = _bus.Changes.Count;
            Assert.Contains("Nobody was asked", await Refused(() => deed.Do(bus)));
            var asking = Ask();
            var q = Asked(a);
            Assert.Equal(("Claude (Anna)", "Anna", deed.Kind, deed.What, "It is dark.", false), (q.By, q.Owner, q.Deed, q.What, q.Note, q.IsAtDoor));
            Assert.Equal(deed.Parts.Select(p => $"{p}"), q.Parts.Select(p => $"{p}"));
            Assert.True(a.Client.IsAsked(q));
            // The agent is told on a line of its own.
            a.Wait(() => isAsked);
            Assert.False(asking.IsCompleted);
            a.Client.Answer(q, false, words: "Not now.");
            Assert.Equal("Anna does not want that: Not now.", await Refused(() => asking));
            a.Wait(() => a.Client.Questions.Count == 0);
            Assert.Contains("Nobody was asked", await Refused(() => deed.Do(bus)));
            Assert.Equal(done, _bus.Changes.Count);

            asking = Ask();
            a.Client.Answer(Asked(a), true);
            await asking;
            a.Wait(() => a.Client.Questions.Count == 0);
            await deed.Do(bus);
            if (deed.Kind == BusDeed.Connect) continue;
            Assert.True(_bus.Changes.Count > done);
            // That was good for one time.
            Assert.Contains("Nobody was asked", await Refused(() => deed.Do(bus)));
        }
        a.Wait(() => a.Client.Bus.Info is { State: BusState.Off, ListensOnly: false });
    }

    /// <summary>The user sees what is written, and nothing else is.</summary>
    [Fact]
    public async Task A_yes_is_for_what_was_shown()
    {
        var (a, agent) = With(AgentLevel.ProjectAndBus);
        IBusStation bus = agent.Client.Bus;
        async Task Allowed(BusDeed deed, string what, params BusPart[] parts)
        {
            var asking = bus.Ask(deed, what, parts, cancel: Cancel);
            a.Client.Answer(Asked(a), true);
            await asking.WaitAsync(Soon, Cancel);
            a.Wait(() => a.Client.Questions.Count == 0);
        }
        // Who does not say what would be done cannot be answered.
        Assert.Equal("Say one by one what would be done.", await Refused(() => bus.Ask(BusDeed.Load, "Download something", cancel: Cancel)));

        await Allowed(BusDeed.Write, "send 2 values", ToOff, new(0x0802, true, "Hall", "50 %") { Value = [0x80] });
        Telegram Value(ushort to, byte value, bool isShort = false) => Telegram.ToGroup(Service.GroupValueWrite, to, [value], isShort);
        foreach (var other in new[] { Value(Kitchen, 1, true), Value(0x0802, 0x81), Value(0x0803, 0), Value(0x0802, 0, true) }) Assert.Contains("Nobody was asked", await Refused(() => bus.Link!.Send(other, Cancel)));
        await bus.Link!.Send(Value(0x0802, 0x80), Cancel);
        await bus.Link!.Send(Off, Cancel);
        Assert.Contains("Nobody was asked", await Refused(() => bus.Link!.Send(Off, Cancel)));

        await Allowed(BusDeed.Load, "download 1.1.5", new BusPart(Switch, false, "Two channels", "the program"));
        Assert.Contains("Nobody was asked", await Refused(() => bus.Begin(BusDeed.Load, "Download 1.1.6", [Dimmer], Cancel)));
        Assert.Contains("Nobody was asked", await Refused(() => bus.Begin(BusDeed.Load, "Download both", [Switch, Dimmer], Cancel)));
        Assert.Contains("Nobody was asked", await Refused(() => bus.Begin(BusDeed.Reset, "Restart 1.1.5", [Switch], Cancel)));
        Assert.Equal("Say which devices something is done to.", await Refused(() => bus.Begin(BusDeed.Load, "Download 1.1.5", Cancel)));
        using (await bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel))
        {
            // As often as it needs, and only there.
            await Restart(bus, Switch);
            await Restart(bus, Switch);
            Assert.Contains("which device", await Refused(() => Restart(bus, Dimmer)));
            Assert.Contains("Nobody was asked", await Refused(() => bus.Link!.Send(Off, Cancel)));
        }
        Assert.Contains("which device", await Refused(() => Restart(bus, Switch)));
        // It says that it only looks.
        using (await bus.Begin(BusDeed.Look, "Look at 1.1.5", [Switch], Cancel)) Assert.Contains("which device", await Refused(() => Restart(bus, Switch)));

        // More than one device with one yes: each has its own time, so that it can be stopped in between.
        await Allowed(BusDeed.Load, "download 2 devices", new(Switch, false, "", "the program"), new(Dimmer, false, "", "the program"));
        foreach (var d in new[] { Dimmer, Switch }) (await bus.Begin(BusDeed.Load, "Download", [d], Cancel)).Dispose();
        Assert.Contains("Nobody was asked", await Refused(() => bus.Begin(BusDeed.Load, "Download", [Switch], Cancel)));

        // What is not wanted any more is not asked any more.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var waiting = bus.Ask(BusDeed.Load, "download 1.1.5", [new(Switch, false, "", "the program")], cancel: stop.Token);
        Asked(a);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        a.Wait(() => a.Client.Questions.Count == 0);
        // The other way to connect is another question.
        await Allowed(BusDeed.Connect, Rights.Connecting(Lab));
        Assert.Contains("Nobody was asked", await Refused(() => Disconnect(bus)));
    }

    /// <summary>Nobody can look into protected telegrams, so a person has to know that they go somewhere.</summary>
    [Fact]
    public async Task What_is_protected_needs_a_yes()
    {
        var (a, agent) = With(AgentLevel.ProjectAndBus);
        IBusStation bus = agent.Client.Bus;
        var (toGroup, toDevice) = (Telegram.ToGroup(Service.Secure, Kitchen, [1, 2, 3]), Telegram.To(Switch, Service.Secure, 0, [1, 2, 3]));
        Assert.Contains("is protected", await Refused(() => bus.Link!.Send(toGroup, Cancel)));
        Assert.Contains("is protected", await Refused(() => bus.Link!.Send(toDevice, Cancel)));
        using (await bus.Begin(BusDeed.Look, "Look at 1.1.5", [Switch], Cancel)) Assert.Contains("is protected", await Refused(() => bus.Link!.Send(toDevice, Cancel)));

        var asking = bus.Ask(BusDeed.Look, "look at a protected device", [new(Switch, false, "", "is read")], cancel: Cancel);
        a.Client.Answer(Asked(a), true);
        await asking.WaitAsync(Soon, Cancel);
        using (await bus.Begin(BusDeed.Look, "Look at 1.1.5", [Switch], Cancel))
        {
            await bus.Link!.Send(toDevice, Cancel);
            Assert.Contains("is protected", await Refused(() => bus.Link!.Send(Telegram.To(Dimmer, Service.Secure, 0, [1, 2, 3]), Cancel)));
        }
        a.Wait(() => a.Client.Questions.Count == 0);
        asking = bus.Ask(BusDeed.Write, "send a protected value", [ToOff], cancel: Cancel);
        a.Client.Answer(Asked(a), true);
        await asking.WaitAsync(Soon, Cancel);
        await bus.Link!.Send(toGroup, Cancel);
        Assert.Contains("is protected", await Refused(() => bus.Link!.Send(toGroup, Cancel)));

        Give(a, agent, AgentLevel.Full);
        await bus.Link!.Send(toGroup, Cancel);
        await bus.Link!.Send(toDevice, Cancel);
    }

    // ------------------------------------------------------------ a level that changes

    /// <summary>What changes the connection is over when it is changed, or when it is known why not.</summary>
    [Fact]
    public async Task The_connection_is_changed_with_a_yes()
    {
        var (a, agent) = With(AgentLevel.ProjectAndBus);
        var (bus, waits) = (agent.Client.Bus, new ConcurrentQueue<bool>());
        async Task<string?> Do(Func<Task> what, string question, bool isYes)
        {
            var doing = what();
            var q = Asked(a);
            Assert.Equal((BusDeed.Connect, question), (q.Deed, q.What));
            a.Client.Answer(q, isYes, false, isYes ? "" : "I still need it.");
            a.Wait(() => a.Client.Questions.Count == 0);
            try { await doing.WaitAsync(Soon, Cancel); return null; } catch (BusException e) { return e.Message; }
        }
        Assert.Contains("I still need it.", await Do(() => bus.Disconnect(waits.Enqueue, Cancel), "end the connection of the session to the bus", false));
        Assert.True(bus.Info.IsOn);
        Assert.Null(await Do(() => bus.Disconnect(waits.Enqueue, Cancel), "end the connection of the session to the bus", true));
        Assert.Equal(BusState.Off, bus.Info.State);
        Assert.Null(await Do(() => bus.Connect(Lab, waits.Enqueue, Cancel), "connect the session to the bus through Lab (127.0.0.1)", true));
        Assert.Equal((true, "Claude (Anna)"), (bus.Info.IsOn, bus.Info.By));
        Assert.Equal([true, false, true, false, true, false], waits);

        // With full access nobody is asked.
        Give(a, agent, AgentLevel.Full);
        await bus.Disconnect(null, Cancel).WaitAsync(Soon, Cancel);
        await bus.Connect(Lab, null, Cancel).WaitAsync(Soon, Cancel);
        await bus.Disconnect(null, Cancel).WaitAsync(Soon, Cancel);
        Assert.Contains("127.0.0.1", await Refused(() => bus.Connect(new(BusKind.Tunnel, "Attic") { Host = "127.0.0.1", Port = 1, IsTcp = true }, null, Cancel).WaitAsync(Soon, Cancel)));
        a.Wait(() => a.Client.Bus.Info.State == BusState.Off);
        Assert.Empty(a.Client.Questions);
        Give(a, agent, AgentLevel.ProjectOnly);
        Assert.Equal(Rights.NoBus, await Refused(() => bus.Connect(Lab, null, Cancel)));
    }

    private static void NoteLoaded(Someone who, int device) => who.File.History.Quietly(() => who.Device(device).Xml.SetAttributeValue("IndividualAddressLoaded", "1"));

    /// <summary>A device is not left half loaded, and what is in it now is noted. The next one is not begun.</summary>
    [Fact]
    public async Task A_job_stops_at_the_next_safe_point()
    {
        var (a, agent) = With(AgentLevel.Full);
        IBusStation bus = agent.Client.Bus;
        using (await bus.Begin(BusDeed.Load, "Download 1.1.5", [Switch], Cancel))
        {
            Give(a, agent, AgentLevel.Minimal);
            // It still hears what its device answers, or nobody could go on with it.
            Assert.NotNull(await bus.Link!.Ping(Switch, Cancel));
            await Restart(bus, Switch);
            Assert.Equal(1, _bus.Devices[0].Restarts);
            Assert.Equal(Rights.NoBus, await Refused(() => Restart(bus, Dimmer)));
            Assert.Equal(Rights.NoBus, await Refused(() => bus.Link!.Send(Off, Cancel)));
            Assert.Throws<NotAllowedException>(() => agent.Device(0).Name = "No");
            NoteLoaded(agent, 0);
            Same(a, agent);
            Assert.Equal("1", (string?)a.Device(0).Xml.Attribute("IndividualAddressLoaded"));
        }
        // That is known here at once, and after that it hears nothing any more.
        Assert.Null(bus.Work);
        var heard = bus.Last.Count;
        a.Wait(() => a.Client.Bus.Work == null);
        Assert.Equal([1], (await a.Client.Bus.Link!.ReadGroup(Kitchen, cancel: Cancel))!.Value!);
        await Task.Delay(50, Cancel);
        Assert.Equal(heard, bus.Last.Count);
        Assert.Equal(Rights.NoBus, await Refused(() => bus.Begin(BusDeed.Load, "Download 1.1.6", [Dimmer], Cancel)));
        // Nothing is loaded now, so there is nothing to note.
        NoteLoaded(agent, 1);
        agent.Wait(() => agent.Heard.Any(h => h.StartsWith("refused: ", StringComparison.Ordinal)));
        Same(a, agent);
        Assert.Null(a.Device(1).Xml.Attribute("IndividualAddressLoaded"));
    }

    /// <summary>For an agent it counts at once, also for what is on its way.</summary>
    [Fact]
    public void Steps_that_come_too_late_are_taken_back_there()
    {
        var (a, agent) = With(AgentLevel.ProjectOnly);
        var before = agent.Contents;
        agent.Client.IsSlow = true;
        agent.Device(0).Name = "One";
        agent.Device(1).Name = "Two";
        Give(a, agent, AgentLevel.Minimal);
        a.Device(0).Description = "Of Anna";
        agent.Client.IsSlow = false;
        agent.Wait(() => agent.Heard.Contains("refused: Claude (Anna) may not change the project itself. Its changes are proposals."));
        Same(a, agent);
        a.Client.TakeBack([a.Client.Steps.Single()]);
        Same(a, agent);
        Assert.Equal((before, 0), (agent.Contents, agent.Client.Waiting));
    }

    [Fact]
    public async Task A_question_follows_the_level()
    {
        var (a, agent) = With(AgentLevel.ProjectAndBus);
        IBusStation bus = agent.Client.Bus;
        Task Ask() => bus.Ask(BusDeed.Write, "send a value", [ToOff], cancel: Cancel).WaitAsync(Soon, Cancel);
        var asking = Ask();
        Asked(a);
        Give(a, agent, AgentLevel.ProjectOnly);
        Assert.Equal(Rights.NoBus, await Refused(() => asking));
        a.Wait(() => a.Client.Questions.Count == 0);

        Give(a, agent, AgentLevel.ProjectAndBus);
        // What it has not heard meanwhile it hears now.
        Assert.Equal([1], (await a.Client.Bus.Link!.ReadGroup(Kitchen, cancel: Cancel))!.Value!);
        asking = Ask();
        Asked(a);
        Give(a, agent, AgentLevel.Full);
        await asking;
        a.Wait(() => a.Client.Questions.Count == 0);
        // What was allowed at one level is not taken along to another one.
        Give(a, agent, AgentLevel.ProjectAndBus);
        asking = Ask();
        a.Client.Answer(Asked(a), true);
        await asking;
        Give(a, agent, AgentLevel.ProjectOnly);
        Give(a, agent, AgentLevel.ProjectAndBus);
        Assert.Contains("Nobody was asked", await Refused(() => bus.Link!.Send(Off, Cancel)));
    }

    [Fact]
    public async Task What_was_heard_before_comes_with_the_level()
    {
        var (a, agent) = With(AgentLevel.Minimal);
        Assert.Equal([1], (await a.Client.Bus.Link!.ReadGroup(Kitchen, cancel: Cancel))!.Value!);
        a.Wait(() => a.Client.Bus.Last.Count == 2);
        Assert.Empty(agent.Client.Bus.Last);
        Give(a, agent, AgentLevel.ProjectAndBus);
        agent.Wait(() => agent.Client.Bus.Last.Count == 2);
        Give(a, agent, AgentLevel.ProjectOnly);
        Assert.Equal([1], (await a.Client.Bus.Link!.ReadGroup(Kitchen, cancel: Cancel))!.Value!);
        a.Wait(() => a.Client.Bus.Last.Count == 4);
        await Task.Delay(50, Cancel);
        Assert.Equal(2, agent.Client.Bus.Last.Count);
    }

    // ------------------------------------------------------------ around the window

    /// <summary>Somebody who talks to a session without the client of this program, and says whatever they want.</summary>
    private sealed class Raw : IDisposable
    {
        private readonly Line _line;
        private readonly BlockingCollection<Message> _come = [];
        public int Number { get; }

        public Raw(SessionStore store, string name, string ui, string? pass)
        {
            _line = store.Connect("house")!;
            _ = Task.Run(async () => { while (await _line.Read() is { } m) _come.Add(m); _come.CompleteAdding(); });
            Send(Say.Attach, w => { w.Write(Message.Version); w.Write(name); w.Write(ui); w.Write(false); w.WriteOptional(pass); });
            using var r = Next(Say.Welcome).Open();
            Number = r.ReadInt32();
        }

        public void Send(Say kind, Action<BinaryWriter>? write = null) => _line.Send(Message.Of(kind, write));

        /// <summary>The next message of that kind. What else has come is skipped.</summary>
        public Message Next(Say kind)
        {
            for (var until = DateTime.UtcNow + Soon; until - DateTime.UtcNow is { Ticks: > 0 } left && _come.TryTake(out var m, left);) if (m.Kind == kind) return m;
            throw new TimeoutException($"There was no {kind}.");
        }

        private int _id;
        /// <summary>Wants something, and gives the reason why not. Null when it was done.</summary>
        public string? Want(Say kind, Action<BinaryWriter> write)
        {
            var id = ++_id;
            Send(kind, w => { w.Write(id); write(w); });
            using var r = Next(Say.Result).Open();
            Assert.Equal(id, r.ReadInt32());
            return r.ReadOptional();
        }

        public (bool IsHeard, string? Why) Send(Telegram t)
        {
            Send(Say.BusSend, w => { w.Write(++_id); w.WriteData(t.ToFrame(Telegram.Request)); });
            using var r = Next(Say.BusSent).Open();
            Assert.Equal(_id, r.ReadInt32());
            var isHeard = r.ReadBoolean();
            r.ReadBoolean();
            return (isHeard, r.ReadOptional());
        }

        public string? Take(BusDeed deed, params ushort[] devices)
        {
            Send(Say.BusTake, w => { w.Write(++_id); w.Write((byte)deed); w.Write("Something"); w.Write(devices.Length); foreach (var d in devices) w.Write(d); });
            using var r = Next(Say.BusTaken).Open();
            Assert.Equal(_id, r.ReadInt32());
            r.ReadWork();
            return r.ReadOptional();
        }
        public void Rest() => Send(Say.BusRest, w => w.Write(_id));

        public string? Ask(BusDeed deed, params BusPart[] parts)
        {
            Send(Say.BusAsk, w => { w.Write(++_id); w.Write((byte)deed); w.Write("Something"); w.WriteOptional(null); w.WriteParts(parts); });
            using var r = Next(Say.BusMay).Open();
            Assert.Equal(_id, r.ReadInt32());
            return r.ReadBoolean() ? "asked" : r.ReadOptional();
        }

        public void Dispose() => _line.Dispose();
    }

    private static void Level(BinaryWriter w, AgentLevel l) => w.WriteLevel(l);

    private const string Project = "P-0001/0.xml";
    /// <summary>No line has so many parts.</summary>
    private static readonly Edit Nowhere = new(EditKind.Attribute, Project, [0, 0, 0, 0, 77], "Name", "x");
    private static byte[] Step(params Edit[] edits) => new Batch("Something", edits).ToBytes();
    /// <summary>What a program says that hands in some steps. It knows of none yet.</summary>
    private static void Steps(BinaryWriter w, params byte[][] steps)
    {
        w.Write(1); w.Write(0L); w.Write(steps.Length);
        foreach (var s in steps) { w.Write((byte)EntryKind.Step); w.WriteData(s); }
    }

    /// <summary>The client in the program of the agent refuses most by itself. Here it is not asked.</summary>
    [Theory, MemberData(nameof(All))]
    public void Nobody_gets_around_the_session(Right project, BusRight right)
    {
        var a = Anna();
        using var agent = new Raw(_store, "Claude", "agent", a.Client.Invite(new(project, right)));
        a.Wait(() => a.Client.People.Count == 2);
        var before = a.Contents;
        Person Now() => a.Client.People.Single(p => p.Number == agent.Number);

        // It cannot raise itself, nor bring in another one, nor choose an owner, nor decide for a person.
        Assert.NotNull(agent.Want(Say.Allow, w => { w.Write(agent.Number); Level(w, AgentLevel.Full); w.Write(true); }));
        Assert.NotNull(agent.Want(Say.Allow, w => { w.Write(a.Client.Number); Level(w, AgentLevel.Minimal); w.Write(false); }));
        Assert.NotNull(agent.Want(Say.Invite, w => Level(w, AgentLevel.Minimal)));
        Assert.NotNull(agent.Want(Say.TakeOver, w => w.Write(agent.Number)));
        Assert.NotNull(agent.Want(Say.End, _ => { }));
        agent.Send(Say.NewDraft, w => w.Write("Mine"));
        using (var r = agent.Next(Say.MayDraft).Open()) Assert.Equal(project == Right.Look, r.ReadOptional() != null);
        // Neither a password nor a file that it says it has written.
        agent.Send(Say.Lock, w => { w.Write(1); w.Write(0L); w.WriteOptional("salt"); w.Write(""); w.WriteData([1]); w.WriteData([2]); });
        agent.Send(Say.Save, w => { w.Write(0L); w.Write(At("mine.knxproj")); w.Write("Mine"); w.Write(""); w.WriteData([1]); });
        agent.Send(Say.Write, w => { w.Write(0L); w.WriteOptional(At("mine.knxproj")); w.Write(true); w.Write(false); w.Write("Mine"); w.Write(""); w.WriteData([1, 2, 3]); });
        if (project == Right.Work) agent.Next(Say.Written); else using (var r = agent.Next(Say.NotWritten).Open()) { r.ReadBoolean(); Assert.StartsWith("Claude (Anna) may not save the project.", r.ReadString()); }
        Assert.Equal(project == Right.Work, File.Exists(At("mine.knxproj")));

        // The bus: nothing is changed without a yes, unless that is what the level says.
        var isFree = right == BusRight.Free;
        Assert.Equal(right == BusRight.None, agent.Take(BusDeed.Look) != null);
        agent.Rest();
        Assert.Equal(!isFree, agent.Send(Off).Why != null);
        foreach (var t in new[]
        {
            Telegram.To(Switch, Service.Restart), Telegram.To(Switch, Service.PropertyValueWrite, 0, [0, 1, 0x10, 1, 0]), Telegram.To(Switch, Service.MemoryWrite, 1, [0, 1, 0]),
            Telegram.ToAll(Service.IndividualAddressWrite, [0x11, 0x07]),
        }) Assert.NotNull(agent.Send(t).Why);
        Assert.Equal(!isFree, agent.Send(Telegram.To(Switch, Service.Secure, 0, [1, 2, 3])).Why != null);
        foreach (var deed in new[] { BusDeed.Load, BusDeed.Reset })
        {
            Assert.NotNull(agent.Take(deed));
            Assert.Equal(!isFree, agent.Take(deed, Switch) != null);
            agent.Rest();
        }
        Assert.Equal(right == BusRight.None ? Rights.NoBus : isFree ? null : "asked", agent.Ask(BusDeed.Load, new BusPart(Switch, false, "", "the program")));
        if (right == BusRight.Ask)
        {
            // Not even its own question.
            var q = Asked(a);
            Assert.NotNull(agent.Want(Say.Answer, w => { w.Write(q.Id); w.Write(true); w.Write(true); w.WriteOptional(null); w.Write(""); }));
            Assert.NotNull(agent.Take(BusDeed.Load, Switch));
        }
        agent.Send(Say.BusListen, w => w.Write(true));
        agent.Send(Say.BusOpen, w => w.Write(System.Text.Json.JsonSerializer.Serialize(new BusWay(BusKind.Tunnel, "Elsewhere") { Host = "127.0.0.1", Port = 1 })));
        agent.Send(Say.BusClose);
        if (!isFree)
        {
            // This one is answered after all that was before it.
            Assert.NotNull(agent.Send(Off).Why);
            a.Client.Pump();
            Assert.True(a.Client.Bus.Info is { IsOn: true, CanSend: true, Way.Name: "Lab" });
            Assert.Empty(_bus.Changes);
        }
        Same(a);
        a.Wait(() => a.Client.People.Count == 2);
        Assert.Equal((new AgentLevel(project, right), "Anna", false), (Now().Level, Now().Owner, Now().LoadsFreely));
        Assert.Equal((before, null, true), (a.Contents, a.File.Password, a.Client.IsOpen));
    }

    /// <summary>What cannot be read is a mistake of the one who has said it. For the others the session goes on, and so does the connection to the bus.</summary>
    [Fact]
    public void What_nobody_can_read_ends_it_only_for_the_one_who_says_it()
    {
        var server = Serve();
        var a = Begin();
        a.Client.Bus.Open(Lab);
        a.Wait(() => a.Client.Bus.Info.IsOn);
        var all = new (string What, Say Kind, Action<BinaryWriter> Write)[]
        {
            ("nothing", Say.Submit, _ => { }),
            ("more steps than there can be", Say.Submit, w => { w.Write(1); w.Write(0L); w.Write(int.MaxValue); }),
            ("a step that is longer than the message", Say.Submit, w => { w.Write(1); w.Write(0L); w.Write(1); w.Write((byte)EntryKind.Step); w.Write(int.MaxValue); }),
            ("a text that is longer than the message", Say.NewDraft, w => w.Write((byte)200)),
            ("a text without an end", Say.NewDraft, w => w.Write(new byte[] { 255, 255, 255, 255, 255, 255 })),
            ("no interface", Say.BusOpen, w => w.Write("{")),
            ("an interface without an address", Say.BusOpen, w => w.Write("""{"Kind":0,"Name":"Lab","Host":null}""")),
            ("an interface without a name", Say.BusOpen, w => w.Write("""{"Kind":0,"Host":"lab"}""")),
            ("a project without anything in it", Say.Save, w => { w.Write(0L); w.Write("house.knxproj"); w.Write("House"); w.Write(""); w.WriteData(null); }),
            ("a password without a project", Say.Lock, w => { w.Write(1); w.Write(0L); w.WriteOptional(null); w.Write(""); w.WriteData(null); w.WriteData(null); }),
            ("a step that is too short", Say.Submit, w => Steps(w, [5])),
            ("a new element without anything in it", Say.Submit, w => Steps(w, Step(new Edit(EditKind.Insert, Project, [0])))),
            ("an attribute without a name", Say.Submit, w => Steps(w, Step(new Edit(EditKind.Attribute, Project, [0], Value: "x")))),
            ("a file that loses its outermost element", Say.Submit, w => Steps(w, Step(new Edit(EditKind.Remove, Project, [])))),
            ("a file that loses all that is in it", Say.Submit, w => Steps(w, Step(new Edit(EditKind.Remove, Project, [0])))),
            ("a file with nothing but a text", Say.Submit, w => Steps(w, Step(new Edit(EditKind.Text, Project, [], Value: "x")))),
            ("an element beside the outermost one", Say.Submit, w => Steps(w, Step(new Edit(EditKind.Insert, Project, [], Value: "<a/>")))),
            ("another file in the place of the project", Say.Submit, w => Steps(w, Step(new Edit(EditKind.File, Project, [], Data: [1, 2, 3])))),
        };
        var said = new List<string>();
        foreach (var (what, kind, write) in all)
        {
            using var odd = new Raw(_store, "Odd", "console", null);
            // Fewer than none are none.
            odd.Send(Say.Submit, w => { w.Write(1); w.Write(0L); w.Write(-1); });
            odd.Send(kind, write);
            using var r = odd.Next(Say.No).Open();
            said.Add(r.ReadString());
            Assert.StartsWith("Session house received unreadable data: ", said[^1]);
            Assert.False(server.End.IsCompleted, what);
        }
        Assert.Contains("Session house received unreadable data: Incomplete or invalid message.", said);
        a.Wait(() => a.Client.People.Count(p => p.Away == null) == 1);
        Assert.True(a.Client.Bus.Info.IsOn);
        a.Device(0).Name = "After it";
        Assert.True(a.Client.Arrive());
        // Whoever comes now does all steps that the session has.
        Assert.Equal("After it", Attach().Device(0).Name);
        Assert.Single(_servers);
    }

    /// <summary>There is no project yet, and the first one brings nothing that the session can open. The next one can begin in it all the same.</summary>
    [Theory]
    [InlineData("a project without anything in it")]
    [InlineData("a new project of nothing")]
    [InlineData("a file that cannot have such a name")]
    public void Nor_does_it_end_a_session_that_waits_for_its_project(string what)
    {
        var server = Serve();
        using (var line = _store.Connect("house", Cancel)!)
        {
            line.Send(what switch
            {
                "a project without anything in it" => Message.Of(Say.Begin, w =>
                {
                    w.Write(Message.Version); w.Write("Boris"); w.Write("window"); w.WriteOptional(null);
                    w.Write("House"); w.WriteOptional(null); w.Write(false); w.Write(""); w.WriteOptional(null); w.WriteData(null); w.Write(false);
                }),
                "a new project of nothing" => Message.Of(Say.Make, w => { w.Write(Message.Version); w.Write("House"); w.Write("ThreeLevel"); w.Write("TP"); w.WriteOptional(null); w.WriteData(null); }),
                _ => Message.Of(Say.Open, w => { w.Write(Message.Version); w.Write("\0"); w.WriteOptional(null); }),
            });
            Assert.Equal(Say.No, line.Answer(Soon)?.Kind);
        }
        Assert.False(server.End.IsCompleted);
        Assert.True(Begin().Client.IsOpen);
    }

    /// <summary>A window says what has become of an app that an agent wants. When nobody can read that, the agent hears it too, and does not wait for ever.</summary>
    [Theory, InlineData(null), InlineData("{}")]
    public void An_agent_hears_that_an_answer_cannot_be_read(string? answer)
    {
        Serve();
        var a = Begin();
        a.Client.AppHost = _ => Task.FromResult(answer);
        using var agent = new Raw(_store, "Claude", "agent", a.Client.Invite(AgentLevel.Full));
        agent.Send(Say.App, w => { w.Write(1); w.Write(new AppOrder(AppDeed.Open) { App = "DALI" }.ToText()); });
        a.Wait(() => !a.Client.IsOpen);
        using var r = agent.Next(Say.Result).Open();
        Assert.Equal((1, "The window returned an unreadable answer."), (r.ReadInt32(), r.ReadOptional()));
    }

    /// <summary>An app that an agent works in has a place in the session too, but it is none of those who are asked.</summary>
    [Fact]
    public void An_app_decides_nothing()
    {
        var a = Anna();
        string? pass = null;
        a.Client.AppHost = o =>
        {
            pass ??= o.Pass;
            return Task.FromResult<string?>(o.Deed == AppDeed.Find ? System.Text.Json.JsonSerializer.Serialize(new AppFound("DALI", "DALI gateway")) : new AppAnswer("It is open.").ToText());
        };
        using var other = new Raw(_store, "Codex", "agent", a.Client.Invite(new(Right.Look, BusRight.Ask)));
        Assert.Equal("asked", other.Ask(BusDeed.Load, new BusPart(Dimmer, false, "", "")));
        var (question, draft) = (Asked(a).Id, a.Client.BeginDraft("Blinds").Number);
        using var agent = new Raw(_store, "Claude", "agent", a.Client.Invite(AgentLevel.Full));
        agent.Send(Say.App, w => { w.Write(1); w.Write(new AppOrder(AppDeed.Open) { App = "DALI" }.ToText()); });
        a.Wait(() => pass != null);
        using var app = new Raw(_store, "DALI", "agent", pass);
        const string Not = "An app cannot decide this. A person does that in the window.";
        Assert.Equal(Not, app.Want(Say.Answer, w => { w.Write(question); w.Write(true); w.Write(false); w.WriteOptional(null); w.Write(""); }));
        Assert.Equal(Not, app.Want(Say.Hold, w => { w.Write(draft); w.Write(true); }));
        Assert.Equal(Not, app.Want(Say.Decide, w => { w.Write(draft); w.Write((byte)DraftState.Taken); w.Write(""); }));
        Assert.All(_servers, s => Assert.False(s.End.IsCompleted));
        Assert.Single(a.Client.Questions);
    }

    /// <summary>What a download has left in a device an agent may note, also when it only makes proposals. So the session looks into its steps then, and there can be anything in them.</summary>
    [Theory]
    // A length that is no number, more names than there can be, a change that is named and not there, and a new element without anything in it.
    [InlineData("00 01000000 01 00 FFFFFFFFFF")]
    [InlineData("00 00000000 01000000 01 FFFFFF7F")]
    [InlineData("00 00000000 01000000 01 00000000 00000000 01000000 05000000 00000000")]
    [InlineData("00 01000000 02 00 00 00 00 FFFFFFFF")]
    public void A_step_that_cannot_be_ends_it_only_for_the_agent_that_says_it(string step)
    {
        var a = Anna();
        using var agent = new Raw(_store, "Claude", "agent", a.Client.Invite(new(Right.Draft, BusRight.Free)));
        Assert.Null(agent.Take(BusDeed.Load, Switch));
        agent.Send(Say.Submit, w => { w.Write(1); w.Write(0L); w.Write(1); w.Write((byte)EntryKind.Step); w.WriteData(Convert.FromHexString(step.Replace(" ", "", StringComparison.Ordinal))); });
        using var r = agent.Next(Say.No).Open();
        Assert.StartsWith("Session house received unreadable data: ", r.ReadString());
        Assert.False(Assert.Single(_servers).End.IsCompleted);
        Assert.True(a.Client.Bus.Info.IsOn);
        a.Device(0).Name = "After it";
        Assert.True(a.Client.Arrive());
    }

    /// <summary>Whoever comes to a draft is looked for in its session first, and even that needs something to be read.</summary>
    [Fact]
    public void Nor_does_it_end_a_draft_for_the_others()
    {
        var a = Anna();
        var draft = a.Client.BeginDraft("Blinds");
        using var line = _store.Connect(draft.Name, Cancel)!;
        line.Send(new(Say.Attach, []));
        var answer = line.Answer(Soon);
        Assert.True(_store.IsRunning(draft.Name));
        Assert.Equal(Say.No, answer?.Kind);
        Assert.StartsWith($"Session {draft.Name} received unreadable data: ", answer!.Open().ReadString());
    }

    /// <summary>
    /// The session does not know the project, and cannot look into a password. So the others may get something that cannot be done in
    /// their copy. They leave the session in good order then: nothing of such a step is in the copy. What was done there and had not
    /// arrived yet still is, as the window says.
    /// </summary>
    [Theory]
    [InlineData("something is changed that is not there")]
    [InlineData("only the first half of it can be done")]
    [InlineData("a password that ends too early")]
    [InlineData("a password with a salt that is none")]
    public void Who_cannot_take_in_a_step_leaves_in_good_order(string what)
    {
        Serve();
        var a = Begin();
        a.Client.IsSlow = true;
        a.Device(0).Name = "Mine";
        var before = a.Contents;
        using var odd = new Raw(_store, "Odd", "console", null);
        void Lock(params byte[] secret) => odd.Send(Say.Lock, w => { w.Write(1); w.Write(0L); w.WriteOptional(null); w.Write(""); w.WriteData([1]); w.WriteData(secret); });
        switch (what)
        {
            case "something is changed that is not there": odd.Send(Say.Submit, w => Steps(w, Step(Nowhere))); break;
            // The line goes with all its devices. What others have brought of the products stays, for nobody has kept what was there before.
            case "only the first half of it can be done":
                const string Products = "M-00FA/Hardware.xml";
                odd.Send(Say.Submit, w => Steps(w, Step(new Edit(EditKind.Remove, Project, [0, 0, 0, 0, 0, 0]), new Edit(EditKind.File, Products, [], Data: a.File.Archive.Read(Products)), Nowhere)));
                break;
            case "a password that ends too early": Lock(1); break;
            default: Lock(1, 1, (byte)'x', 1, 1, (byte)'p'); break;
        }
        a.Wait(() => !a.Client.IsOpen);
        Assert.StartsWith("The local project no longer matches the session: ", a.Heard[^1]);
        Assert.Equal(1, a.Client.Lost);
        Assert.Equal(before, a.Contents);
    }

    /// <summary>Whoever comes in does all that was done before. A step that cannot be done there keeps them out too, and they hear why.</summary>
    [Fact]
    public void Who_comes_after_such_a_step_hears_why_it_cannot_be()
    {
        Serve();
        var a = Begin();
        using var odd = new Raw(_store, "Odd", "console", null);
        odd.Send(Say.Submit, w => Steps(w, Step(Nowhere)));
        a.Wait(() => !a.Client.IsOpen);
        const string Why = "The element is missing in P-0001/0.xml.";
        Assert.Equal($"The local project no longer matches the session: {Why}", a.Heard[^1]);
        Assert.Equal($"Session house cannot be opened: {Why}", Assert.Throws<InvalidDataException>(() => Attach()).Message);
    }

    /// <summary>What was deleted here is deleted in the copy that is left too. It would stay if the other one still counted for somebody who had just changed it.</summary>
    [Fact]
    public void Half_of_a_step_leaves_no_trace()
    {
        Serve();
        var a = Begin();
        a.Client.IsSlow = true;
        var way = new Stack<int>();
        for (var n = a.Device(0).Xml; n.Parent != null; n = n.Parent) way.Push(n.ElementsBeforeSelf().Count());
        a.Delete(a.Device(0));
        var before = a.Contents;
        using var odd = new Raw(_store, "Odd", "console", null);
        odd.Send(Say.Submit, w => Steps(w, Step(new Edit(EditKind.Attribute, Project, [.. way], "Description", "Of Odd"), Nowhere)));
        a.Wait(() => !a.Client.IsOpen);
        Assert.Equal(1, a.Client.Lost);
        Assert.Equal(before, a.Contents);
    }

    /// <summary>The first step takes away what was changed here, and the next one cannot be done. What has become of the own change is told as always.</summary>
    [Fact]
    public void Who_leaves_hears_what_has_come_to_nothing()
    {
        Serve();
        var a = Begin();
        a.Client.IsSlow = true;
        a.Device(0).Name = "Mine";
        // Nothing is taken in while a step is open. So both of them are there when it is over, and not one after the other.
        var open = a.File.History.Begin("Open");
        using var odd = new Raw(_store, "Odd", "console", null);
        odd.Send(Say.Submit, w => Steps(w, Step(new Edit(EditKind.Remove, Project, [0, 0, 0, 0, 0, 0])), Step(Nowhere)));
        odd.Next(Say.Done);
        Thread.Sleep(200);
        a.File.History.Discard(open);
        a.Wait(() => !a.Client.IsOpen);
        Assert.StartsWith("gone Change name of device: ", a.Heard[^2]);
        Assert.StartsWith("The local project no longer matches the session: ", a.Heard[^1]);
    }

    /// <summary>Some agents say that they are something else, or come from an older time.</summary>
    [Fact]
    public void An_agent_brings_no_project()
    {
        Serve();
        using var line = _store.Connect("house", Cancel)!;
        line.Send(Message.Of(Say.Begin, w =>
        {
            w.Write(Message.Version); w.Write("Claude"); w.Write("agent"); w.WriteOptional(null);
            w.Write("House"); w.WriteOptional(null); w.Write(false); w.Write(""); w.WriteOptional(null); w.WriteData([1]); w.Write(false);
        }));
        var answer = line.Answer(Soon)!;
        Assert.Equal((Say.No, "An agent cannot bring a project. The session opens the file itself."), (answer.Kind, answer.Open().ReadString()));
    }
}
