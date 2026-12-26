using System.Text;
using System.Text.Json;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>What becomes of the work of everyone when a line breaks, a process ends or a disk is full.</summary>
public sealed class AwayTests : SeveralPeople
{
    [Fact]
    public void A_broken_line_is_there_again_and_nothing_is_lost()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        var isSeen = false;
        a.Client.PeopleChanged += () => isSeen |= a.Client.People.Any(p => p is { Name: "Boris", Away: not null });
        b.Client.Cut();
        b.Wait(() => !b.Client.IsConnected);
        Assert.Equal((true, true), (b.Client.IsOpen, b.Client.Away != null));
        // Both go on, also with the same things.
        b.Device(1).Name = "From Boris";
        a.Device(1).Description = "From Anna";
        a.Group.GroupAddresses.Add("New from Anna", 1);
        b.Group.GroupAddresses.Add("New from Boris", 1);
        Assert.Equal(2, b.Client.Waiting);
        a.Wait(() => isSeen);
        Same(a, b);
        Assert.Equal(("From Boris", "From Anna"), (a.Device(1).Name, b.Device(1).Description));
        Assert.Equal(["Everything off", "Hall", "Kitchen", "New from Anna", "New from Boris"], a.Groups);
        Assert.Equal((null, 0, 2), (b.Client.Away, b.Client.Waiting, a.Client.People.Count(p => p.Away == null)));
        // It is the same one who has come back, and the way back is there too.
        b.File.History.UndoTo(b.File.History.Undoable[0]);
        Same(a, b);
        Assert.Equal("Two channels", a.Device(1).Name);
    }

    /// <summary>The session has taken it, and the line breaks before that is said.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void What_has_arrived_does_not_arrive_twice(bool isBackBefore)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        using var taken = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        var calls = 0;
        _store.Writing = () => { if (Interlocked.Increment(ref calls) == 2) { taken.Set(); gate.Wait(TimeSpan.FromSeconds(10)); } };
        b.Group.GroupAddresses.Add("Once", 1);
        Assert.True(taken.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        b.Client.Cut();
        b.Wait(() => !b.Client.IsConnected);
        if (!isBackBefore) gate.Set();
        b.Wait(() => b.Client.IsConnected);
        b.Device(0).Name = "And more";
        gate.Set();
        Same(a, b);
        Assert.Single(a.Groups, "Once");
        Assert.Equal("And more", a.Device(0).Name);
    }

    [Fact]
    public void Whoever_misses_the_process_starts_it_again()
    {
        SessionServer? next = null;
        var starts = 0;
        _store.Starter = name => { lock (_store) { if (next == null) { starts++; next = new(_store, name); } } };
        var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        server.Dispose();
        a.Device(0).Name = "Meanwhile";
        Same(a, b);
        using (next) Assert.Equal((1, "Meanwhile"), (starts, b.Device(0).Name));
    }

    /// <summary>Whoever was away starts another process, unless it runs.</summary>
    private void StartAgain() => _store.Starter = name => { lock (_store) if (!_store.IsRunning(name)) Serve(name); };

    /// <summary>A mistake in the program, or files of it that were changed while it was running.</summary>
    [Theory]
    [InlineData(1)] // when a step comes
    [InlineData(2)] // when it is written out
    public async Task A_process_in_which_something_goes_wrong_is_started_anew(int time)
    {
        var calls = 0;
        _store.Writing = () => { if (Interlocked.Increment(ref calls) == time) throw new InvalidProgramException("Something else lies there."); };
        StartAgain();
        Serve();
        var (a, b) = (Begin(), Attach());
        a.Device(0).Name = "From Anna";
        b.Device(1).Name = "From Boris";
        Same(a, b);
        Assert.Equal((2, "From Anna", "From Boris"), (_servers.Count, b.Device(0).Name, a.Device(1).Name));
        Assert.True(_servers[0].End.IsCompleted);
        Assert.Equal(["Anna", "Boris"], a.Client.People.Where(p => p.Away == null).Select(p => p.Name).Order());
        // It can be looked up later what it was, as long as the session is there.
        Assert.Equal("Something else lies there.", _store.Reported("house"));
        a.Client.End();
        await _servers[1].End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Empty(Directory.GetFiles(_store.Folder));
    }

    /// <summary>What nothing can be done about any more is told to the process.</summary>
    [Fact]
    public async Task A_process_in_which_something_goes_wrong_ends()
    {
        var code = new TaskCompletionSource<int>();
        using var server = new SessionServer(_store, "house", code.SetResult);
        var a = Begin();
        _store.Writing = () => throw new InvalidProgramException();
        a.Device(0).Name = "From Anna";
        a.Wait(() => code.Task.IsCompleted);
        Assert.Equal((1, true), (await code.Task, server.End.IsCompleted));
    }

    /// <summary>Whoever puts a new version on the disk while a session runs does not see its process, and cannot end it.</summary>
    [Fact]
    public void A_renewed_program_goes_on_with_the_session()
    {
        StartAgain();
        Serve();
        var a = Begin();
        a.Device(0).Name = "From Anna";
        Same(a);
        var made = _store.Program();
        _store.Program = () => made.AddDays(1);
        // Somebody is still in it, and stays there.
        var b = Attach();
        Same(a, b);
        a.Client.Dispose();
        b.Client.Dispose();
        Assert.True(SpinWait.SpinUntil(() => _servers[0].CanSuspend, TimeSpan.FromSeconds(10)));
        Assert.Single(_servers);
        var c = Attach("Clara");
        Assert.Equal((2, "From Anna"), (_servers.Count, c.Device(0).Name));
        // The next one finds it as it is.
        Same(c, Attach("Dora"));
        Assert.Equal(2, _servers.Count);
    }

    [Fact]
    public async Task Another_version_of_the_program_is_told_what_to_do()
    {
        StartAgain();
        using var server = Serve();
        var a = Begin();
        async Task<Message?> Come(int version, Say how = Say.Attach)
        {
            using var line = _store.Connect("house")!;
            line.Send(Message.Of(how, w => { w.Write(version); w.Write("Boris"); w.Write("window"); w.Write(false); }));
            return await line.Read().WaitAsync(TimeSpan.FromSeconds(10));
        }
        foreach (var how in new[] { Say.Attach, Say.Knock })
        {
            Assert.Equal("The session house goes on in a newer version of the program.", (await Come(Message.Version - 1, how))!.Open().ReadString());
            Assert.Equal("The session house is open in an older version of the program, and Anna is in it. When nobody is any more, it can go on in this one.", (await Come(Message.Version + 1, how))!.Open().ReadString());
        }
        a.Client.Dispose();
        Assert.True(SpinWait.SpinUntil(() => server.CanSuspend, TimeSpan.FromSeconds(10)));
        Assert.Equal(Say.No, (await Come(Message.Version - 1))!.Kind);
        Assert.True(server.CanSuspend);
        // It makes room, and says nothing: another process is started then.
        Assert.Null(await Come(Message.Version + 1));
        await server.End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.False(_store.IsRunning("house"));
        Assert.True(_store.Find("house") is { IsRunning: false });
    }

    /// <summary>What was saved for all is a new beginning. Whoever was away gets the steps before it all the same.</summary>
    [Fact]
    public void Somebody_comes_back_after_others_have_saved()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        // Nobody looks at it, so it does not come back yet.
        b.Client.Cut();
        b.Device(1).Name = "From Boris";
        for (var n = 0; n < 3; n++)
        {
            a.Group.GroupAddresses.Add($"Before {n}", 1);
            a.Client.Save(At("house.knxproj"));
        }
        a.Device(0).Name = "After";
        Same(a, b, Attach("Clara"));
        Assert.Equal(("After", "From Boris"), (b.Device(0).Name, a.Device(1).Name));
        Assert.Equal((At("house.knxproj"), true, true), (b.File.Path, a.File.IsChanged, b.File.IsChanged));
        Assert.Equal(6, b.Groups.Count());
    }

    [Fact]
    public void Somebody_was_away_for_too_long()
    {
        var store = new SessionStore(At("short")) { MostKept = 0 };
        using var server = new SessionServer(store, "house");
        var model = Sample.Open();
        var a = new Someone(Keep(SessionClient.Begin(store, "house", model.File, "Anna", "window", _ => { })), model);
        var b = new Someone(Keep(SessionClient.Attach(store, "house", "Boris", "window", _ => { })));
        Same(a, b);
        b.Client.Cut();
        b.Device(1).Name = "From Boris";
        a.Device(0).Name = "From Anna";
        a.Client.Save(At("house.knxproj"));
        Same(a);
        b.Wait(() => !b.Client.IsOpen);
        Assert.Equal("The session house does not have the steps any more that were done meanwhile.", b.Heard[^1]);
        // It is a copy by itself now, with all that was done here.
        Assert.Equal(("From Boris", "", true), (b.Device(1).Name, b.Device(0).Name, b.File.IsChanged));
        b.Device(0).Name = "Alone";
        Same(a, new Someone(Keep(SessionClient.Attach(store, "house", "Boris", "window", _ => { }))));
        Assert.Equal("From Anna", a.Device(0).Name);
    }

    [Fact]
    public void Saving_while_the_session_is_away_is_for_the_file_only()
    {
        var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        server.Dispose();
        a.Wait(() => !a.Client.IsConnected);
        a.Device(0).Name = "Kept";
        a.Client.Save(At("house.knxproj"));
        Assert.False(a.File.IsChanged);
        using (var again = KnxProject.Open(At("house.knxproj"))) Assert.Contains(again.Data.Descendants(), e => (string?)e.Attribute("Name") == "Kept");
        using var next = Serve();
        Same(a, b);
        Assert.Equal(("Kept", true, true), (b.Device(0).Name, a.File.IsChanged, b.File.IsChanged));
        // It cannot be ended for all while nobody can hear it.
        next.Dispose();
        a.Wait(() => !a.Client.IsConnected);
        Assert.Contains("cannot be reached now", Assert.Throws<IOException>(a.Client.End).Message, StringComparison.Ordinal);
        Assert.True(a.Client.IsOpen);
        using var last = Serve();
        Same(a, b);
        a.Client.End();
        b.Wait(() => !b.Client.IsOpen);
        Assert.Empty(Directory.GetFiles(_store.Folder));
    }

    [Fact]
    public void The_session_ends_while_somebody_is_away()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        b.Client.Cut();
        a.Client.End();
        b.Wait(() => !b.Client.IsOpen);
        Assert.Equal("The session house has ended.", b.Heard[^1]);
        // Another one has its name when it is looked for.
        Serve();
        var (c, d) = (Begin(), Attach());
        Same(c, d);
        d.Client.Cut();
        c.Client.End();
        Serve();
        Begin("Clara");
        d.Wait(() => !d.Client.IsOpen);
        Assert.Equal("The session house has ended, and another one has its name now.", d.Heard[^1]);
    }

    /// <summary>
    /// Another program may have a file of the session just now: an agent reads its invitation, a scanner looks at the log.
    /// The session ends all the same, and its process goes. Only that file stays, and nobody reads it any more.
    /// </summary>
    [Fact]
    public async Task A_session_ends_while_another_program_has_one_of_its_files()
    {
        // Elsewhere a file that somebody has open can be removed.
        if (!OperatingSystem.IsWindows()) return;
        var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        var log = Directory.GetFiles(_store.Folder, "*.log").Single();
        using (new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            a.Client.End();
            await server.End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            b.Wait(() => !b.Client.IsOpen);
            Assert.Equal([log], Directory.GetFiles(_store.Folder));
        }
        // The name is free, and what was left does not get into the next session.
        Serve();
        var (c, d) = (Begin("Clara"), Attach("Dora"));
        Same(c, d);
        c.Client.End();
        await _servers[1].End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Empty(Directory.GetFiles(_store.Folder));
    }

    /// <summary>
    /// Without its note a session is gone for everybody. While another program has the note, the session cannot be ended:
    /// the one who asked hears that, nothing of the session is lost, and it goes on.
    /// </summary>
    [Fact]
    public async Task A_session_whose_note_another_program_has_goes_on()
    {
        // Elsewhere a file that somebody has open can be removed.
        if (!OperatingSystem.IsWindows()) return;
        var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        using (new FileStream(Path.Combine(_store.Folder, "house.session"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            Assert.StartsWith("The session cannot be ended now:", Assert.Throws<NotAllowedException>(a.Client.End).Message, StringComparison.Ordinal);
        Assert.False(server.End.IsCompleted);
        a.Device(0).Name = "Still here";
        Same(a, b);
        Assert.Equal("Still here", b.Device(0).Name);
        a.Client.End();
        await server.End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Empty(Directory.GetFiles(_store.Folder));
    }

    /// <summary>The disk is full when the steps are taken, or when they are written out.</summary>
    [Theory, InlineData(1), InlineData(2)]
    public void There_is_no_room_on_the_disk(int when)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        var (calls, isFull) = (0, true);
        _store.Writing = () => { if (Volatile.Read(ref isFull) && Interlocked.Increment(ref calls) >= when) { calls = 0; throw new IOException("There is no space left."); } };
        a.Device(0).Name = "From Anna";
        a.Wait(() => a.Client.Trouble != null);
        Assert.Equal(("The session could not write: There is no space left.", 1, true), (a.Client.Trouble, a.Client.Waiting, a.Client.IsConnected));
        // The work goes on, and saving does not wait for the session.
        a.Device(0).Description = "And more";
        b.Device(0).Name = "From Boris";
        a.Client.Save(At("house.knxproj"));
        Assert.Equal("", Attach("Clara").Device(0).Name);
        Volatile.Write(ref isFull, false);
        Same(a, b);
        Assert.Equal((null, 0, "And more"), (a.Client.Trouble, a.Client.Waiting, b.Device(0).Description));
    }

    /// <summary>Somebody with a slow line, for whom others are always faster.</summary>
    private sealed class Slow : IDisposable
    {
        private readonly Core.Sessions.Line _line;
        private int _turn;

        public Slow(SessionStore store)
        {
            _line = store.Connect("house")!;
            _line.Send(Message.Of(Say.Attach, w => { w.Write(Message.Version); w.Write("Slow"); w.Write("console"); w.Write(false); w.WriteOptional(null); }));
        }

        public void Submit(long known) => _line.Send(Message.Of(Say.Submit, w =>
        {
            w.Write(++_turn);
            w.Write(known);
            w.Write(1);
            w.Write((byte)EntryKind.Step);
            w.WriteData(new Batch("Slow", []).ToBytes());
        }));

        /// <summary>Is told that others were faster.</summary>
        /// <returns>How many steps there are.</returns>
        public async Task<long> IsLate(long known)
        {
            Submit(known);
            while (true)
            {
                var m = await _line.Read().WaitAsync(TimeSpan.FromSeconds(10)) ?? throw new IOException("The line is broken.");
                if (m.Kind != Say.Late) continue;
                using var r = m.Open();
                Assert.Equal(_turn, r.ReadInt32());
                return r.ReadInt64();
            }
        }

        public void Dispose() => _line.Dispose();
    }

    /// <summary>After the third time that others were faster, they wait for a moment.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public async Task Nobody_waits_for_ever(bool comes)
    {
        using var server = Serve();
        var a = Begin();
        using var slow = new Slow(_store);
        for (var n = 1; n <= 3; n++)
        {
            a.Device(0).Name = $"{n}";
            Assert.True(a.Client.Arrive());
            Assert.Equal(n, await slow.IsLate(n - 1));
        }
        a.Device(0).Name = "Waits";
        Assert.False(a.Client.Arrive(TimeSpan.FromSeconds(0.3)));
        if (comes) slow.Submit(3);
        // Whoever does not come is not waited for much longer.
        Assert.True(a.Client.Arrive(TimeSpan.FromSeconds(8)));
        Assert.Equal(comes, a.Client.Steps[3].By == "Slow");
        Assert.Equal((comes ? 5 : 4, "Anna"), (a.Client.Steps.Count, a.Client.Steps[^1].By));
    }

    [Fact]
    public async Task There_is_only_one_process()
    {
        using var server = Serve();
        Begin();
        Assert.Equal("There is a session house already.", Assert.Throws<IOException>(() => new SessionServer(_store, "house")).Message);
        // Also when it cannot be reached at the moment. It may be ending just then, so it is waited a little.
        foreach (var f in Directory.GetFiles(_store.Folder, "*.sock")) File.Delete(f);
        _store.MostEnding = TimeSpan.FromSeconds(0.1);
        Assert.Equal("There is a session house already.", Assert.Throws<IOException>(() => new SessionServer(_store, "house")).Message);
        _store.MostEnding = TimeSpan.FromSeconds(10);
        var next = Task.Run(() => Serve(), TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<TimeoutException>(() => next.WaitAsync(TimeSpan.FromSeconds(0.2), TestContext.Current.CancellationToken));
        server.Dispose();
        await next.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Attach();
    }

    [Fact]
    public void Sixteen_have_room()
    {
        using var server = Serve();
        List<Someone> all = [Begin()];
        for (var n = 2; n <= 16; n++) all.Add(Attach($"Number {n}"));
        Assert.Equal("There are 16 people and agents in the session house already.", Assert.Throws<IOException>(() => Attach("Number 17")).Message);
        // Each counts for itself.
        foreach (var s in all) s.Group.GroupAddresses.Add($"From {s.Client.Me?.Name}", 1);
        Same([.. all]);
        Assert.Equal(19, all[^1].Groups.Count());
        // One who has left is not waited for, and one whose line is broken only as long as nobody needs the place.
        all[4].Client.Dispose();
        Attach("Late");
        all[5].Client.Cut();
        Assert.True(SpinWait.SpinUntil(() => _store.Find("house")!.People.Count == 15, TimeSpan.FromSeconds(5)));
        Attach("Later");
        all[5].Wait(() => !all[5].Client.IsOpen);
        Assert.Equal("The session house has gone on without you for too long.", all[5].Heard[^1]);
    }

    /// <summary>A session that an older version of the program has kept goes on in this one, with all that was not saved.</summary>
    [Fact]
    public void A_session_of_an_older_version_goes_on()
    {
        var model = Sample.Open();
        Directory.CreateDirectory(_store.Folder);
        string Old(string kind) => Path.Combine(_store.Folder, "house." + kind);
        using (var project = File.Create(Old("3.project"))) model.File.Archive.Save(project, System.IO.Compression.CompressionLevel.Fastest);
        using (var log = new BinaryWriter(File.Create(Old("3.log"))))
        {
            var feed = new ChangeFeed(model.File);
            feed.Changed += (batch, _) => { var data = batch.ToBytes(); log.Write("Anna"); log.Write(data.Length); log.Write(data); };
            var device = model.Project.DefaultInstallation.AllDevices.OfType<Device>().First();
            device.Name = "Not saved";
            device.Description = "This neither";
            feed.Stop();
            // The last one was not written to its end.
            log.Write("Anna");
            log.Write(1000);
            log.Write(1);
        }
        var started = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local);
        File.WriteAllText(Old("json"), JsonSerializer.Serialize(new { Project = "My house", Path = At("house.knxproj"), IsChanged = false, Started = started, Part = 3 }));
        Assert.True(_store.Find("house") is { IsRunning: false, IsChanged: true, Project: "My house" } found && found.Started == started);
        Assert.Equal("house-2", _store.NameFor("House"));

        using var server = Serve();
        var a = Attach();
        Assert.Equal(("Not saved", "This neither", At("house.knxproj"), true), (a.Device(0).Name, a.Device(0).Description, a.File.Path, a.File.IsChanged));
        Assert.Equal([("Anna", 0), ("Anna", 1)], a.Client.Steps.Select(s => (s.By, (int)s.Number)));
        a.Device(0).Name = "New";
        Same(a, Attach("Clara"));
        Assert.DoesNotContain(Directory.GetFiles(_store.Folder), f => f.EndsWith(".json", StringComparison.Ordinal) || f.Contains(".3.", StringComparison.Ordinal));
        a.Client.End();
        Assert.Empty(_store.All());
    }

    /// <summary>Three people work while lines break, the process is started anew and somebody saves.</summary>
    [Theory, MemberData(nameof(SessionTests.Seeds), MemberType = typeof(SessionTests))]
    public void Whatever_breaks_nothing_is_lost(int seed)
    {
        var server = Serve();
        Someone[] all = [Begin(model: seed % 3 == 0 ? Sample.Old(11) : null), Attach(), Attach("Clara")];
        var whims = new Whims(seed);
        for (var n = 1; n <= 200; n++)
        {
            var s = all[whims.Next(3)];
            s.Do(whims);
            if (whims.Next(4) == 0) s.Client.Pump();
            switch (whims.Next(25))
            {
                case 0: s.Client.Cut(); break;
                case 1: server.Dispose(); server = Serve(); break;
                case 2: s.Client.Save(At("house.knxproj")); break;
                // Whoever works alone for a while has more that waits.
                case 3: s.Client.Cut(); for (var i = 0; i < 5; i++) s.Do(whims); break;
            }
            if (n % 40 == 0) Same(all);
        }
        Same([.. all, Attach("Late")]);
        // It is all on the disk.
        server.Dispose();
        using var last = Serve();
        Same([.. all, Attach("Later")]);
    }
}
