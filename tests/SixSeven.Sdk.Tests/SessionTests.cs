using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using Line = Knx.Ets.Sdk.Project.Line;

namespace SixSeven.Sdk.Tests;

/// <summary>Several people in one project, each with a copy that has to stay the same as that of the others.</summary>
public sealed partial class SessionTests(ITestOutputHelper output) : SeveralPeople
{
    [Fact]
    public void The_log_of_the_project_is_that_of_everyone()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.File.Tracing.Level = SixSeven.Core.TraceLevel.Detailed;
        b.Wait(() => b.File.Tracing.Level == SixSeven.Core.TraceLevel.Detailed);
        for (var i = 0; i < 5; i++)
        {
            // At the same time, before either knows of the other.
            a.Device(0).Name = $"Anna {i}";
            b.Device(1).Name = $"Boris {i}";
        }
        a.File.History.Undo();
        Same(a, b);
        var texts = a.File.Tracing.Entries.Select(e => e.Detail).ToList();
        foreach (var i in Enumerable.Range(0, 5)) { Assert.Single(texts, t => t.EndsWith($"= Anna {i}", StringComparison.Ordinal)); Assert.Single(texts, t => t.EndsWith($"= Boris {i}", StringComparison.Ordinal)); }
        // Nobody writes down what somebody else has done.
        Assert.Equal(12, texts.Count);
    }

    [Fact]
    public void What_one_does_the_other_has()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        a.Wait(() => a.Client.People.Count == 2);
        Assert.Equal(["Anna with window", "Boris with console"], a.Client.People.Select(p => $"{p.Name} with {p.Ui}"));
        Assert.Equal("Boris", Assert.Single(a.Client.Others).Name);

        a.Device(0).Name = "Pantry";
        b.Wait(() => b.Heard.Count == 1);
        Assert.Equal("Pantry", b.Device(0).Name);
        Assert.StartsWith("Anna: ", b.Heard[0], StringComparison.Ordinal);

        b.All.Areas.Add("Upstairs", 1);
        b.Group.GroupAddresses.Add("New", 2);
        a.Delete(a.Device(1));
        Same(a, b);
        Assert.Equal(["Ground floor", "Upstairs"], a.All.Areas.Of<Area>().Select(x => x.Name));
        Assert.Equal(1, b.All.AllDevices.Count);
        Assert.Equal(4, b.Group.GroupAddresses.Count);
    }

    [Fact]
    public void Objects_hear_of_what_others_do()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        var (device, heard) = (b.Device(1), new List<string?>());
        device.PropertyChanged += (_, e) => heard.Add(e.PropertyName);
        var count = b.All.AllDevices.Count;
        a.Device(1).Description = "From far";
        Same(a, b);
        Assert.Contains("Description", heard);
        // The same device when it goes and comes back.
        a.Delete(a.Device(1));
        Same(a, b);
        Assert.Equal(count - 1, b.All.AllDevices.Count);
        a.File.History.Undo();
        Same(a, b);
        Assert.Same(device, b.Device(1));
    }

    [Fact]
    public void Both_at_once_lose_nothing()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        // Nobody has heard of the other yet.
        a.Device(0).Name = "From Anna";
        b.Device(1).Name = "From Boris";
        a.Device(1).Description = "From Anna too";
        b.Device(0).Description = "From Boris too";
        Same(a, b);
        Assert.Equal(("From Anna", "From Boris too", "From Boris", "From Anna too"), (a.Device(0).Name, a.Device(0).Description, a.Device(1).Name, a.Device(1).Description));
        // Each takes back only what was done by them.
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal(("From Anna", ""), (a.Device(0).Name, a.Device(0).Description ?? ""));
        a.File.History.Undo();
        a.File.History.Undo();
        b.File.History.Redo();
        Same(a, b);
        Assert.Equal(("Kitchen switch", "From Boris too", "From Boris"), (a.Device(0).Name is "From Anna" ? "" : "Kitchen switch", a.Device(0).Description, b.Device(1).Name));
    }

    /// <summary>Nothing has a number in a project of ETS 4.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void Two_new_things_at_once_are_not_mixed_up(bool isOld)
    {
        using var server = Serve();
        var (a, b) = (Begin(model: isOld ? Sample.Old(11) : null), Attach());
        a.File.Tracing.Level = SixSeven.Core.TraceLevel.Operations;
        Same(a, b);
        InOrder(a, b);
        a.All.Areas.Add("From Anna", 1);
        b.All.Areas.Add("From Boris", 1);
        Same(a, b);
        // Both are there, and each has a number of its own.
        Assert.Equal(["Ground floor 1", "From Anna 2", "From Boris 3"], b.All.Areas.Of<Area>().Select(x => $"{x.Name} {x.Address}"));
        Assert.Equal((0, 1), (a.Heard.Count(h => h.StartsWith("met ", StringComparison.Ordinal)), b.Heard.Count(h => h.StartsWith("met ", StringComparison.Ordinal))));
        Assert.Equal(2, b.File.Tracing.Entries.Count(e => e.Text == "Add area"));
        // Each can take back what is theirs.
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal(["Ground floor", "From Anna"], a.All.Areas.Of<Area>().Select(x => x.Name));
    }

    /// <summary>One deletes what was made last, the other makes something new, and then the first thing comes back.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void What_is_gone_keeps_its_identifier(bool isOld)
    {
        using var server = Serve();
        var (a, b) = (Begin(model: isOld ? Sample.Old(11) : null), Attach());
        a.Delete(a.Newest);
        Same(a, b);
        b.Group.GroupAddresses.Add("From Boris", 1);
        Same(a, b);
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal(["Everything off", "From Boris", "Hall", "Kitchen"], b.Groups);
        // The same with something new that was taken back.
        a.Group.GroupAddresses.Add("From Anna", 1);
        a.File.History.Undo();
        Same(a, b);
        b.Group.GroupAddresses.Add("Another", 1);
        Same(a, b);
        a.File.History.Redo();
        Same(a, b);
        Assert.Equal(["Another", "Everything off", "From Anna", "From Boris", "Hall", "Kitchen"], b.Groups);
    }

    /// <summary>When one takes back what was made, others may have counted on already. Everyone counts in steps of 16.</summary>
    [Fact]
    public void The_counter_never_goes_down_while_others_are_there()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.Group.GroupAddresses.Add("One", 1);
        Same(a, b);
        b.Group.GroupAddresses.Add("Two", 1);
        Same(a, b);
        Assert.Equal((33, 33), (a.Counter, b.Counter));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal(33, b.Counter);
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal(33, a.Counter);
        a.File.History.Redo();
        a.Group.GroupAddresses.Add("Three", 1);
        Same(a, b);
        Assert.Equal(48, b.Counter);
        // What is only tried is not told, so it leaves nothing.
        var step = a.File.History.Begin("In vain");
        a.Group.GroupAddresses.Add("Four", 1);
        a.File.History.Discard(step);
        Same(a, b);
        Assert.Equal((48, 2), (a.Counter, b.Heard.Count(h => h == "Anna: Add group address")));
    }

    /// <summary>Alone everything goes back as it was, the counter too.</summary>
    [Fact]
    public void Nobody_else_is_there_and_nothing_is_kept_of_what_was_taken_back()
    {
        var m = Sample.Open();
        var before = Whims.Contents(m.File);
        m.Project.DefaultInstallation.Areas.Add("New", 1);
        m.File.History.Undo();
        Assert.Equal(before, Whims.Contents(m.File));
    }

    /// <summary>What was saved for all begins the log anew. Who comes then has not seen what went before.</summary>
    [Fact]
    public void Who_comes_later_knows_what_is_gone()
    {
        using var server = Serve();
        var a = Begin();
        a.Delete(a.Newest);
        a.Group.GroupAddresses.Add("From Anna", 1);
        a.File.History.Undo();
        a.Client.Save(Path.Combine(_folder, "house.knxproj"));
        var b = Attach();
        Same(a, b);
        b.Group.GroupAddresses.Add("From Boris", 1);
        Same(a, b);
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal(["Everything off", "From Boris", "Hall", "Kitchen"], b.Groups);
    }

    /// <summary>What was done alone can still be taken back, or done again, when the others have come.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void What_was_gone_before_the_session_is_known_to_all(bool isTakenBack)
    {
        using var server = Serve();
        var m = Sample.Open();
        var groups = m.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().ToList();
        if (isTakenBack) { groups[0].GroupRange.GroupAddresses.Add("From Anna", 1); m.File.History.Undo(); }
        else groups[^1].Edit("Delete", () => m.Remove([groups[^1].Xml]));
        var (a, b) = (Begin(model: m), Attach());
        b.Group.GroupAddresses.Add("From Boris", 1);
        Same(a, b);
        if (isTakenBack) a.File.History.Redo(); else a.File.History.Undo();
        Same(a, b);
        Assert.Contains(isTakenBack ? "From Anna" : "Everything off", b.Groups);
        Assert.Contains("From Boris", a.Groups);
    }

    /// <summary>What is taken from elsewhere, as from a split project, brings its own identifiers. One of them may be of something that was here before.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void Nothing_comes_back_while_something_else_has_its_identifier(bool isAtOnce)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.File.Tracing.Level = SixSeven.Core.TraceLevel.Operations;
        var id = a.Newest.Id;
        a.Delete(a.Newest);
        Same(a, b);
        InOrder(a, b);
        b.File.History.Do("Merge", () => b.Group.Xml.Add(new XElement(b.File.Ns + "GroupAddress", new XAttribute("Id", id), new XAttribute("Address", 9), new XAttribute("Name", "From elsewhere"), new XAttribute("Puid", 99))));
        if (!isAtOnce) Same(a, b);
        a.File.History.Undo();
        Same(a, b);
        Assert.Contains($"gone Undo Delete: Something else has the identifier {id} now.", a.Heard);
        Assert.Equal("From elsewhere", (string?)a.File.Find(id)!.Attribute("Name"));
        Assert.Equal(("Delete", 0), (a.File.History.Undoable[^1].Description, a.File.History.Redoable.Count));
        Assert.Equal(["Delete", "Merge"], b.File.Tracing.Entries.Skip(1).Select(e => e.Text));
        // There is room again.
        b.File.History.Undo();
        Same(a, b);
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("Everything off", (string?)b.File.Find(id)!.Attribute("Name"));
    }

    [Fact]
    public void What_is_taken_back_at_the_same_moment_is_not_in_the_way()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        b.Group.GroupAddresses.Add("From Boris", 1);
        Same(a, b);
        a.All.Areas.Add("From Anna", 1);
        b.File.History.Undo();
        Same(a, b);
        Assert.DoesNotContain("From Boris", a.Groups);
        a.File.History.Undo();
        b.File.History.Redo();
        Same(a, b);
        Assert.DoesNotContain(a.Heard.Concat(b.Heard), h => h.StartsWith("gone ", StringComparison.Ordinal) || h.StartsWith("met ", StringComparison.Ordinal));
        Assert.Contains("From Boris", a.Groups);
    }

    /// <summary>What has become of something that met the work of others.</summary>
    private static string Told(Someone s) => Assert.Single(s.Heard, h => h.StartsWith("gone ", StringComparison.Ordinal) || h.StartsWith("met ", StringComparison.Ordinal));
    private static Line Line(Someone s, string name) => s.All.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>()).Single(l => l.Name == name);
    private static Line NewLine(Someone s, string name) => (Line)s.All.Areas.Of<Area>().First().Lines.Add(name, 1).Single();
    private static Device? Two(Someone s) => s.All.AllDevices.Of<Device>().SingleOrDefault(d => d.Id == "P-0001-0_DI-2");

    /// <summary>When others were faster, all is turned back for a moment. That has to lead to what was there before, also in a line that is not there any more.</summary>
    [Fact]
    public void A_device_that_has_gone_with_a_line_is_there_again_when_the_line_is()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        NewLine(a, "First");
        Line(a, "First").Link([Two(a)!]);
        NewLine(a, "Second");
        Same(a, b);
        Line(b, "Second").Link([Two(b)!]);
        Same(a, b);
        Two(b)!.Name = "From Boris";
        // Both the last line and the way into the first one. But now it is where somebody else has put it.
        a.File.History.UndoTo(a.File.History.Undoable[^2]);
        Same(a, b);
        Assert.Equal(("Second", "From Boris"), (Two(b)!.Line.Name, Two(b)!.Name));
        Assert.Equal("gone Undo Add line: Line 1.3 Second stays. Boris has worked on it since. Device 1.3.2 Two channels stays where it is. Boris has moved it.", Told(a));
        Assert.Equal(["Add line"], a.File.History.Undoable.Select(s => s.Description));
    }

    [Fact]
    public void A_device_does_not_go_into_a_line_that_is_gone()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        NewLine(b, "First");
        Same(a, b);
        Line(a, "First").Link([Two(a)!]);
        a.File.History.Undo();
        Same(a, b);
        b.File.History.Undo();
        Same(a, b);
        Two(b)!.Name = "From Boris";
        a.File.History.Redo();
        Same(a, b);
        Assert.Equal(("Living", "From Boris"), (Two(b)!.Line.Name, Two(b)!.Name));
        Assert.Equal("gone Redo Move devices to line: Line 1.2 First is not there any more. Boris has deleted it. Device 1.1.2 Two channels stays where it is.", Told(a));
        Assert.Empty(a.File.History.Undoable.Concat(a.File.History.Redoable));
    }

    [Fact]
    public void Nothing_comes_into_the_middle_of_a_step()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        var step = b.File.History.Begin("A long one");
        b.Device(0).Name = "Half";
        a.Device(1).Name = "From Anna";
        Thread.Sleep(100);
        b.Client.Pump();
        Assert.Empty(b.Heard);
        b.Device(0).Description = "done";
        b.File.History.Commit(step);
        Same(a, b);
        Assert.Equal(("Half", "done", "From Anna"), (a.Device(0).Name, a.Device(0).Description, b.Device(1).Name));
        // What is given up is never told.
        step = b.File.History.Begin("In vain");
        b.Device(0).Name = "Nothing";
        b.File.History.Discard(step);
        Same(a, b);
        Assert.Equal(["Boris: A long one"], a.Heard);
    }

    [Fact]
    public void Saving_is_for_all()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.Device(0).Name = "Saved";
        Same(a, b);
        Assert.True(b.File.IsChanged);
        var path = Path.Combine(_folder, "house.knxproj");
        a.Client.Save(path);
        b.Wait(() => b.Heard.Contains("Anna saved house.knxproj"));
        Assert.Equal((false, path, false), (b.File.IsChanged, b.File.Path, a.File.IsChanged));
        Assert.False(_store.Find("house")!.IsChanged);
        using (var again = KnxProject.Open(path)) Assert.Contains(again.Data.Descendants(), e => (string?)e.Attribute("Name") == "Saved");
        b.Device(0).Name = "Later";
        b.Client.Arrive();
        var c = Attach("Boris");
        Assert.Equal("Later", c.Device(0).Name);
        Same(a, b, c);
        Assert.Equal("Boris 2", c.Client.Me!.Name);
        Assert.True(c.File.IsChanged);
    }

    [Fact]
    public void A_session_goes_on_without_anyone()
    {
        using var server = Serve();
        var a = Begin();
        a.Device(0).Name = "Left here";
        a.Client.Dispose();
        Assert.Equal((false, false), (a.Client.IsOpen, a.Client.IsConnected));
        // The copy here is one by itself now.
        a.Device(0).Name = "Elsewhere";
        var info = Assert.Single(_store.All());
        Assert.Equal(("house", true, true, 0), (info.Name, info.IsRunning, info.IsChanged, info.People.Count));
        Assert.Equal("Left here", Attach().Device(0).Name);
    }

    [Fact]
    public void Suspending_an_idle_server_keeps_edits_and_rechecks_clients()
    {
        using var server = Serve();
        Assert.False(server.TrySuspend());
        var a = Begin();
        a.Device(0).Name = "Unsaved change";
        Assert.False(server.CanSuspend);
        Assert.False(server.TrySuspend());
        a.Client.Dispose();
        Assert.True(SpinWait.SpinUntil(() => server.CanSuspend, TimeSpan.FromSeconds(5)));
        var b = Attach();
        Assert.False(server.TrySuspend());
        Assert.True(b.Client.IsConnected);
        b.Client.Dispose();
        Assert.True(SpinWait.SpinUntil(() => server.CanSuspend, TimeSpan.FromSeconds(5)));
        Assert.True(server.TrySuspend());
        Assert.True(server.End.IsCompleted);
        Assert.False(server.TrySuspend());
        Assert.True(_store.Find("house") is { IsRunning: false, IsChanged: true });
        using var resumed = Serve();
        Assert.Equal("Unsaved change", Attach().Device(0).Name);
    }

    [Fact]
    public void A_session_survives_its_process()
    {
        var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.Device(0).Name = "One";
        b.Device(1).Name = "Two";
        Same(a, b);
        var said = b.Heard.Count;
        server.Dispose();
        a.Wait(() => !a.Client.IsConnected);
        b.Wait(() => !b.Client.IsConnected);
        Assert.Equal((true, true, said), (b.Client.IsOpen, b.Client.Away != null, b.Heard.Count));
        var info = _store.Find("house")!;
        Assert.Equal((false, true), (info.IsRunning, info.IsChanged));
        Assert.Throws<IOException>(() => Attach());
        // Half of something that was not written to its end.
        using (var log = new FileStream(Directory.GetFiles(_store.Folder, "*.log").Single(), FileMode.Append)) log.Write([99, 0, 0, 0, 1, 2, 3, 4, 5]);
        // Both go on in the meantime, and with the same device.
        a.Device(0).Description = "Anna, alone";
        a.Device(1).Name = "Anna's";
        b.Device(1).Name = "Boris'";
        b.All.Areas.Add("Upstairs", 1);

        using var next = Serve();
        Same(a, b, Attach("Clara"));
        Assert.Equal(("One", "Anna, alone", 2), (b.Device(0).Name, b.Device(0).Description, a.All.Areas.Count));
        Assert.Contains(a.Device(1).Name, new[] { "Anna's", "Boris'" });
        Assert.Equal((null, null, "Anna", "Boris"), (a.Client.Away, b.Client.Away, a.Client.Me!.Name, b.Client.Me!.Name));
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal(1, a.All.Areas.Count);
    }

    [Fact]
    public async Task The_end_of_a_session_leaves_the_project_with_all()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        b.Device(0).Name = "Mine";
        Same(a, b);
        a.Client.End();
        await server.End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        b.Wait(() => !b.Client.IsOpen);
        Assert.Equal("Anna has ended the session.", b.Heard[^1]);
        Assert.Equal(("Mine", true), (b.Device(0).Name, b.File.IsChanged));
        Assert.Empty(_store.All());
        Assert.Empty(Directory.GetFiles(_store.Folder));
    }

    [Fact]
    public void Products_come_to_all()
    {
        using var server = Serve();
        using var products = new ProductDatabase(KnxArchive.Open(Sample.Zip()));
        using var master = KnxArchive.Open(Sample.Zip());
        var (a, b) = (Begin(model: new Model(KnxProject.Create("My house", master.Read("knx_master.xml")!))), Attach());
        var names = a.File.Archive.Names.Count();
        var entry = Assert.Single(products.Entries());
        a.File.Import(products.Archive, entry.Id);
        // And one more into the same files.
        Assert.NotNull(a.File.FindProduct(entry.Id));
        Same(a, b);
        var all = a.File.Archive.Names.Count();
        Assert.True(all > names);
        // Somebody else may be using it just now, so it stays.
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal(all, b.File.Archive.Names.Count());
        Assert.NotNull(b.File.FindProduct(entry.Id));
    }

    [Theory]
    [InlineData("a b", false)]
    [InlineData("../up", false)]
    [InlineData("", false)]
    [InlineData(".x", false)]
    [InlineData("Haus-3_neu.1", true)]
    public void Names_are_names_of_files(string name, bool isGood)
    {
        Assert.Equal(isGood, SessionStore.IsName(name));
        if (!isGood) { Assert.Null(_store.Find(name)); Assert.Throws<ArgumentException>(() => new SessionServer(_store, name)); }
    }

    [Fact]
    public void A_free_name_is_made_from_the_project()
    {
        Assert.Equal("my-house-2", _store.NameFor("My house (2)"));
        using var server = Serve();
        Begin();
        Assert.Equal("house-2", _store.NameFor("House"));
        Assert.Equal("session", _store.NameFor("???"));
    }

    /// <summary>The environment variable SIXSEVEN_SEEDS asks for others, such as "101-200".</summary>
    public static TheoryData<int> Seeds()
    {
        var wanted = (Environment.GetEnvironmentVariable("SIXSEVEN_SEEDS") is { Length: > 0 } text ? text : "1-12").Split('-').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToList();
        return new(Enumerable.Range(wanted[0], wanted[^1] - wanted[0] + 1));
    }

    /// <summary>
    /// Whoever was not fast enough has their steps done once more, after those of the others. When these had nothing to do with
    /// them, the same has to come out. A mark may be off then, for what was done first is not known in all cases.
    /// </summary>
    [Theory, MemberData(nameof(Seeds))]
    public void What_waits_comes_out_the_same(int seed)
    {
        using var server = Serve();
        var (a, b, whims, done) = (Begin(), Attach(), new Whims(seed), new List<string>());
        static Dictionary<string, string> Marks(Someone s) => s.File.Data.Descendants(s.File.Ns + "DeviceInstance").ToDictionary(d => (string)d.Attribute("Id")!, VirtualHouse.Marks);
        static string[] Contents(Someone s)
        {
            var all = new XElement(s.File.Data);
            foreach (var e in all.Descendants()) e.Attributes().Where(x => x.Name.LocalName is "Comment" && e.Name.LocalName == "ProjectInformation" || x.Name.LocalName == "LastModified" || VirtualHouse.IsMark(x)).Remove();
            // A record that says nothing may come or not.
            foreach (var e in all.Descendants().Reverse().ToList()) if (ProjectParts.IsEmpty(e, e.Parent!)) e.Remove();
            return Whims.Written(all).ToString().Split('\n');
        }
        for (var n = 1; n <= 40; n++)
        {
            for (var i = whims.Next(4); i > 0; i--) { var isAnna = whims.Next(2) == 0; done.Add($"{(isAnna ? "Anna" : "Boris")}: {(isAnna ? a : b).Do(whims, true)}"); }
            Same(done, a, b);
            b.Client.IsSlow = true;
            b.Again.Clear();
            for (var i = 1 + whims.Next(4); i > 0; i--) done.Add($"Boris waits: {b.Do(whims, true)}");
            var (before, marks) = (Contents(b), Marks(b));
            a.Model.Project.Comment = $"Round {n}";
            a.Client.Arrive();
            var last = a.Client.Steps[^1].Number;
            b.Wait(() => b.Client.Steps.Any(s => s.Number == last));
            var (now, marksNow) = (Contents(b), Marks(b));
            var wrong = now.Except(before).Select(l => $"+{l.Trim()}").Concat(before.Except(now).Select(l => $"-{l.Trim()}"))
                .Concat(marksNow.Where(m => marks.TryGetValue(m.Key, out var was) && m.Value.Where((c, i) => c != '-' && was[i] == '-').Any()).Select(m => $"{m.Key} was {marks[m.Key]} and is {m.Value}")).ToList();
            // Several that come back to one place at once may stand there in another order.
            if (wrong.Count > 0 || !now.Order().SequenceEqual(before.Order()))
            {
                output.WriteLine(string.Join("; ", done.TakeLast(12)));
                foreach (var line in wrong.Take(40)) output.WriteLine(line.Length > 400 ? line[..400] : line);
                foreach (var step in b.Again) output.WriteLine(step);
                foreach (var id in wrong.SelectMany(l => IdsIn().Matches(l).Select(m => m.Value)).Distinct()) foreach (var line in Course(b, id)) output.WriteLine(line);
                Assert.Fail($"{n}: {wrong.Count} lines are others. {string.Join(" | ", b.Heard.TakeLast(3))}");
            }
            b.Client.IsSlow = false;
        }
        Same(done, a, b);
    }

    /// <summary>Compares, and prints what was done last when something is wrong, with all that was done to the things that it is about.</summary>
    private void Same(List<string> done, params Someone[] all)
    {
        try { Same(all); }
        catch
        {
            Tell(done, all[0], all[0].Twice.Concat(all.SelectMany(s => s.Lost)));
            throw;
        }
    }

    /// <summary>Nothing may be wrong in between either, for one would see it, and go on from there.</summary>
    private void Look(List<string> done, Someone s, string after)
    {
        done.Add(after);
        if (s.Twice.ToList() is not { Count: > 0 } faults) return;
        Tell(done, s, faults);
        Assert.Fail($"After “{after}”: {string.Join("; ", faults)}");
    }

    private void Tell(List<string> done, Someone s, IEnumerable<string> faults)
    {
        output.WriteLine(string.Join("; ", done.TakeLast(60)));
        foreach (var step in s.Trail.TakeLast(20)) output.WriteLine(step);
        foreach (var id in faults.SelectMany(f => IdsIn().Matches(f).Select(m => m.Value).Take(1)).Distinct()) foreach (var line in Course(s, id)) output.WriteLine(line);
    }

    /// <summary>
    /// One has worked beside somebody else for a while, and all of it is taken back at once, as one would do with an agent. Nothing
    /// may be missing then that was there before or is from the other one, and what only this one has moved is back in its place.
    /// </summary>
    [Theory, MemberData(nameof(Seeds))]
    public void All_that_one_has_done_is_taken_back(int seed)
    {
        using var server = Serve();
        var (a, b, whims, done) = (Begin(), Attach(), new Whims(seed), new List<string>());
        static string? Id(XObject? e) => (string?)(e as XElement)?.Attribute("Id");
        var first = a.File.Data.Descendants().Where(ProjectParts.IsThing).ToDictionary(e => Id(e)!, e => Id(e.Parent));
        for (var n = whims.Next(60); n >= 0; n--)
        {
            var one = whims.Next(3) == 0 ? a : b;
            done.Add($"{(one == a ? "Anna" : "Boris")}: {(seed % 2 == 0 ? whims.Do(one.Model) : one.Do(whims, true))} [{one.Client.Steps.Count}+{one.Client.Waiting}]");
            if (whims.Next(3) == 0) { All(); done.Add("All look"); }
        }
        All();
        // Who has made something, and has had a hand in where it is or in that it is gone.
        var (made, moved, inside) = (new Dictionary<string, string>(), new Dictionary<string, HashSet<string>>(), new Dictionary<string, List<string>>());
        foreach (var s in a.Client.Steps)
            foreach (var p in s.Done!().Edits.OfType<PartEdit>())
            {
                if (p.Part is not XElement e || !ProjectParts.IsThing(e)) continue;
                foreach (var id in e.DescendantsAndSelf().Where(ProjectParts.IsThing).Select(x => Id(x)!))
                {
                    if (p.HasCome) made.TryAdd(id, s.By);
                    (moved.TryGetValue(id, out var who) ? who : moved[id] = []).Add(s.By);
                }
            }
        var all = a.Client.Steps.Where(s => s.By == "Boris").ToList();
        if (!all.Exists(s => s.CanTakeBack)) return;
        var isDone = a.Client.TakeBack(all);
        var wrong = new List<string>();
        foreach (var (id, place) in first)
        {
            var now = a.File.Find(id);
            if (moved.TryGetValue(id, out var who) && who.Contains("Anna")) continue;
            // When Anna has taken away the place, there is none to come back to. Nor when she has put it into the very thing.
            if (place != null && (a.File.Find(place) is not { } to || now != null && to.Ancestors().Contains(now))) continue;
            if (now == null) wrong.Add($"{id} is missing");
            else if (Id(now.Parent) != place) wrong.Add($"{id} is in {Id(now.Parent)} and was in {place}");
        }
        foreach (var (id, who) in made) if (who == "Anna" && !moved[id].Contains("Boris") && a.File.Find(id) == null && b.File.Find(id) != null) wrong.Add($"{id} of Anna is missing");
        if (wrong.Count > 0)
        {
            foreach (var d in done) output.WriteLine(d);
            foreach (var id in wrong.SelectMany(w => w.Split(' ')).Where(w => w.StartsWith("P-", StringComparison.Ordinal)).Distinct()) foreach (var line in Course(a, id)) output.WriteLine($"{id}: {line}");
            Assert.Fail($"{isDone}, {all.Count} of {a.Client.Steps.Count} steps: {string.Join("; ", wrong)}. {string.Join(" | ", a.Heard.TakeLast(2))}");
        }
        All();

        void All()
        {
            try { Same(a, b); }
            catch
            {
                foreach (var d in done) output.WriteLine(d);
                foreach (var s in new[] { a, b }) foreach (var lost in s.Lost) output.WriteLine($"{(s == a ? "Anna" : "Boris")} lost {lost}");
                throw;
            }
        }
    }

    /// <summary>Three people have the same few devices in their hands: they set parameters, copy and delete them, and take back what they or others have done.</summary>
    [Theory, MemberData(nameof(Seeds))]
    public void Everybody_works_at_the_same_devices(int seed)
    {
        using var server = Serve();
        Someone[] all = [Begin(), Attach(), Attach("Clara")];
        var (whims, done) = (new Whims(seed) { Only = [4, 5, 5, 6, 7, 8, 11, 11, 11, 11, 15, 16, 17] }, new List<string>());
        for (var n = 1; n <= 200; n++)
        {
            var s = all[whims.Next(3)];
            Look(done, s, $"{s.Client.Me?.Name}: {s.Do(whims)} [{s.Client.Steps.Count}+{s.Client.Waiting}]");
            if (whims.Next(4) == 0) { s.Client.Pump(); Look(done, s, $"{s.Client.Me?.Name} looks"); }
            if (n % 10 == 0) Same(done, all);
        }
    }

    /// <summary>Three people do whatever comes into their minds, without looking at each other. Now and then one saves, one leaves, and somebody comes who has not seen what was before.</summary>
    [Theory, MemberData(nameof(Seeds))]
    public void Whatever_happens_all_have_the_same(int seed)
    {
        using var server = Serve();
        // Some work in a project of ETS 4, where nothing has a number.
        Someone[] all = [Begin(model: seed % 3 == 0 ? Sample.Old(11) : null), Attach(), Attach("Clara")];
        var (whims, done) = (new Whims(seed), new List<string>());
        for (var n = 1; n <= 300; n++)
        {
            var who = whims.Next(3);
            var s = all[who];
            Look(done, s, $"{who}: {s.Do(whims)} [{s.Client.Steps.Count}+{s.Client.Waiting}]");
            if (whims.Next(4) == 0) { s.Client.Pump(); Look(done, s, $"{who} looks"); }
            if (n % 25 == 0)
            {
                Same(done, all);
                done.Add("All look");
            }
            if (n % 100 != 0) continue;
            all[whims.Next(3)].Client.Save(Path.Combine(_folder, "house.knxproj"));
            var one = whims.Next(3);
            all[one].Client.Dispose();
            all[one] = Attach($"Number {n}");
        }
        Same([.. all, Attach("Late")]);
    }

    // ------------------------------------------------------------ what was loaded

    private static string Marks(Someone s) => VirtualHouse.Marks(s.File.Find("P-0001-0_DI-2")!);
    private static void SetDelay(Someone s, string value) => s.File.Configuration(s.File.Find("P-0001-0_DI-2")!)!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", value)]);
    private static Task Load(VirtualHouse house, Someone s, DeviceTask? task = null, int until = int.MaxValue) => house.Load(s.File, s.File.Find("P-0001-0_DI-2")!, task, until);

    /// <summary>One changes something, another one loads it, and the first one takes it back.</summary>
    [Theory, InlineData("after it"), InlineData("before it is heard of"), InlineData("before it is over")]
    public async Task A_step_is_taken_back_that_somebody_else_has_loaded(string when)
    {
        using var server = Serve();
        var (a, b, house) = (Begin(model: Sample.Noted()), Attach(), new VirtualHouse());
        await Load(house, a);
        SetDelay(a, "7");
        Same(a, b);
        if (when == "before it is over") a.File.History.Undo();
        await Load(house, b);
        if (when == "after it") Same(a, b);
        if (when != "before it is over") a.File.History.Undo();
        Same(a, b);
        Assert.Equal("AP-", Marks(a)[..3]);
        Assert.Empty(await house.Wrong(b.File));

        await Load(house, b);
        Same(a, b);
        Assert.Equal("APpg", Marks(a));
        a.File.History.Redo();
        Same(a, b);
        Assert.Equal("AP-g", Marks(b));
    }

    [Fact]
    public async Task A_download_of_somebody_else_counts_too_that_broke_off()
    {
        using var server = Serve();
        var (a, b, house) = (Begin(model: Sample.Noted()), Attach(), new VirtualHouse());
        await Load(house, a);
        SetDelay(a, "7");
        Same(a, b);
        var before = b.Contents;
        await Load(house, b, DeviceTask.Parameters, until: 1);
        // The mark was off before, so nothing in the project tells of it.
        Assert.Equal(before, b.Contents);
        Same(a, b);
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("AP-g", Marks(b));
        Assert.Empty(await house.Wrong(a.File));
    }

    /// <summary>A mark says that a device has all that is in the project, and not only what one of them has put there.</summary>
    [Fact]
    public async Task A_step_is_taken_back_after_others_have_changed_the_same_device()
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        GroupAddress Address(Someone s, int n) => s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Id.EndsWith($"GA-{n}", StringComparison.Ordinal));
        void Link(Someone s, int n) => s.Device(1).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First().Link(Address(s, n));
        await Load(house, a);
        Link(a, 1);
        Same(a, b);
        Link(b, 3);
        Same(a, b);
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("APp-", Marks(a));
        Assert.Empty(await house.Wrong(a.File));

        // Or something that it has to do with, while it was not there.
        await Load(house, a);
        a.Delete(a.Device(1));
        Same(a, b);
        Address(b, 2).Edit("Number", () => Address(b, 2).Address = 10);
        Same(a, b);
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("APp-", Marks(a));
        Assert.Empty(await house.Wrong(a.File));
    }

    /// <summary>Boris deletes a device, Anna one of its group addresses, and the device comes back without that link. So it does not matter to it when the address comes back too.</summary>
    [Fact]
    public async Task A_group_address_comes_back_while_a_device_is_loaded()
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        await Load(house, a);
        Same(a, b);
        b.Delete(b.Device(1));
        Same(a, b);
        a.Delete(a.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Id == "P-0001-0_GA-2"));
        Same(a, b);
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal(("APp-", 0), (Marks(a), a.Device(1).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Sum(o => o.Links.Count)));
        await house.Load(a.File, a.File.Find("P-0001-0_DI-2")!, meanwhile: a.File.History.Undo);
        Same(a, b);
        Assert.Contains("Hall", b.Groups);
        Assert.Equal("APpg", Marks(a));
        Assert.Empty(await house.Wrong(a.File));
    }

    /// <summary>In another line it has another address, though its own number stays.</summary>
    [Fact]
    public async Task A_device_is_moved_while_somebody_else_loads_it()
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        NewLine(a, "Second");
        Same(a, b);
        await house.Load(b.File, Two(b)!.Xml, meanwhile: () => Line(a, "Second").Link([Two(a)!]));
        Same(a, b);
        Assert.Equal(("Second", true, "-Ppg"), (Two(b)!.Line.Name, Two(b)!.Address is 2, Marks(b)));
        Assert.Empty(await house.Wrong(a.File));
    }

    /// <summary>All of Anna's steps are taken back at once. The first of them takes the device out with a line, and the last one brings it back.</summary>
    [Fact]
    public async Task What_a_device_has_got_is_not_forgotten_while_it_is_not_there()
    {
        using var server = Serve();
        var (a, b, house) = (Begin(model: Sample.Noted()), Attach(), new VirtualHouse());
        NewLine(a, "First");
        Line(a, "First").Link([Two(a)!]);
        SetDelay(a, "7");
        NewLine(a, "Second");
        Same(a, b);
        Line(b, "Second").Link([Two(b)!]);
        await Load(house, b);
        Same(a, b);
        Assert.Equal("APpg", Marks(a));
        a.File.History.UndoTo(a.File.History.Undoable[^3]);
        Same(a, b);
        // It has another parameter in the project now, and is still where Boris has put it.
        Assert.Equal(("Second", "AP-g"), (Two(a)!.Line.Name, Marks(b)));
        Assert.Empty(await house.Wrong(b.File));
    }

    /// <summary>Anna deletes a device and brings it back. Meanwhile Boris has begun to load it, and it broke off, or he has put it back to what it was when it was made.</summary>
    [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public async Task A_device_goes_and_comes_back_while_somebody_works_with_it(bool isLoaded, bool isSeenBetween)
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        await Load(house, a);
        Same(a, b);
        b.Client.IsSlow = true;
        if (isLoaded) await Load(house, b, DeviceTask.Parameters, until: 1); else house.Reset(b.File, Two(b)!.Xml);
        a.Delete(Two(a)!);
        if (isSeenBetween) b.Wait(() => Two(b) == null);
        a.File.History.Undo();
        Same(a, b);
        Assert.Empty(await house.Wrong(a.File));
        Assert.Equal((Marks(a), true), (Marks(b), Marks(a) != "APpg"));
    }

    /// <summary>Boris makes a line, puts a device into it and loads the device. Then it comes out that Anna has made a line with the same number just before.</summary>
    [Fact]
    public async Task A_line_gets_another_number_after_a_device_in_it_was_loaded()
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        b.Client.IsSlow = true;
        NewLine(b, "Second");
        Line(b, "Second").Link([Two(b)!]);
        await Load(house, b);
        Assert.Equal("2 APpg", $"{Two(b)!.Line.Address} {Marks(b)}");
        NewLine(a, "First");
        b.Wait(() => b.All.Areas.Of<Area>().SelectMany(x => x.Lines.Of<Line>()).Any(l => l.Name == "First"));
        Same(a, b);
        Assert.Equal("2, 3 with a device -Ppg", $"{Line(a, "First").Address}, {Line(a, "Second").Address} {(Two(a)!.Line.Name == "Second" ? "with a device" : "")} {Marks(a)}");
        Assert.Empty(await house.Wrong(a.File));
    }

    /// <summary>
    /// A device is loaded, and somebody deletes it. While it is away its group address or its line gets another number, and that
    /// arrives just after somebody has brought the device back. So it has something else than the project now.
    /// </summary>
    [Theory, InlineData("group"), InlineData("line"), InlineData("undo"), InlineData("name")]
    public async Task A_device_is_brought_back_just_before_something_else_changes(string what)
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        GroupAddress Hall() => a.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == "Hall");
        if (what == "undo") Hall().Address = 9;
        await Load(house, a);
        Same(a, b);
        b.Delete(Two(b)!);
        Same(a, b);
        a.Client.IsSlow = true;
        switch (what)
        {
            case "group": Hall().Address = 9; break;
            case "line": Line(a, "Living").Address = 9; break;
            case "undo": a.File.History.Undo(); break;
            default: Hall().Name = "Corridor"; break;
        }
        b.File.History.Undo();
        a.Wait(() => Two(a) != null);
        Same(a, b);
        Assert.Empty(await house.Wrong(a.File));
        Assert.Equal(what switch { "line" => "-Ppg", "name" => "APpg", _ => "APp-" }, Marks(b));
    }

    /// <summary>
    /// One step that moves a device and gives its group address another number. The new place of the device has gone meanwhile, but
    /// the number counts, and the device does not know it.
    /// </summary>
    [Theory, InlineData("number"), InlineData("group"), InlineData("line"), InlineData("nothing")]
    public async Task A_mark_goes_off_for_the_part_that_is_done(string what)
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        NewLine(a, "Second");
        await Load(house, a);
        Same(a, b);
        b.Client.IsSlow = true;
        b.All.Edit("Several", () =>
        {
            Line(b, "Second").Link([Two(b)!]);
            var hall = b.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == "Hall");
            if (what == "number") hall.Address = 9;
            if (what == "group") hall.GroupRange.Address = 5;
            if (what == "line") b.All.Areas.Of<Area>().SelectMany(x => x.Lines.Of<Line>()).Single(l => l.Name == "Living").Address = 9;
        });
        Assert.Equal(what is "number" or "group" ? "-Pp-" : "-Ppg", Marks(b));
        a.Delete(Line(a, "Second"));
        b.Wait(() => b.All.Areas.Of<Area>().SelectMany(x => x.Lines.Of<Line>()).All(l => l.Name != "Second"));
        Same(a, b);
        Assert.Equal("Living", Two(a)!.Line.Name);
        Assert.Empty(await house.Wrong(a.File));
        // It has not moved, so it keeps its address, and nobody has to press a button.
        Assert.Equal(what switch { "nothing" => "APpg", "line" => "-Ppg", _ => "APp-" }, Marks(a));
    }

    /// <summary>
    /// The first of two steps takes a mark off, so the second one finds nothing to take off. Then the first one comes to nothing,
    /// because the group where it brings an address is not there any more. The mark has to go off for the second one.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public async Task A_mark_goes_off_for_the_second_step_when_the_first_is_nothing(bool isUnlinked)
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        GroupAddress Hall(Someone s) => s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == "Hall");
        GroupRange Other(Someone s) => s.All.GroupRanges.At<GroupRange>(0).GroupRanges.Of<GroupRange>().Single(g => g.Name == "Other");
        a.All.GroupRanges.At<GroupRange>(0).GroupRanges.Add("Other", 1);
        await Load(house, a);
        Same(a, b);
        b.Client.IsSlow = true;
        Other(b).Move(Hall(b), AddressAllocations.FirstFree);
        Assert.Equal("APp-", Marks(b));
        if (isUnlinked) Hall(b).Connectors.Of<Connector>().Single().Parent.Unlink(Hall(b)); else Hall(b).Name = "Corridor";
        a.Delete(Other(a));
        b.Wait(() => b.All.GroupRanges.At<GroupRange>(0).GroupRanges.Of<GroupRange>().All(g => g.Name != "Other"));
        Same(a, b);
        Assert.Equal((isUnlinked ? "Hall" : "Corridor", "Switching"), (a.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Id.EndsWith("GA-2", StringComparison.Ordinal)).Name, a.Group.Name));
        Assert.Empty(await house.Wrong(a.File));
        Assert.Equal(isUnlinked ? "APp-" : "APpg", Marks(a));
    }

    /// <summary>The same with the couplers, which have to let through what is linked on two lines.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void A_coupler_is_marked_for_the_second_step_when_the_first_is_nothing(bool isLinked)
    {
        using var server = Serve();
        using var house = new CouplerTests.House(0x0912);
        XElement Find(Someone s, string id) => s.File.Find($"P-0001-0_{id}")!;
        XElement Links(Someone s, int device) => Find(s, $"DI-{device}").Descendants(s.File.Ns + "ComObjectInstanceRef").Single();
        void Link(Someone s, int device, string group) => s.File.History.Do("Link", () => Links(s, device).SetAttributeValue("Links", $"{(string?)Links(s, device).Attribute("Links")} {group}"));
        string Marked(Someone s) => string.Join(" ", house.Couplers.Keys.Where(c => (string?)Find(s, $"DI-{c}").Attribute("CommunicationPartLoaded") == "true").Select(c => $"{c >> 12}.{c >> 8 & 15}"));
        // One more that is used on one line only.
        var ten = house.File.Find("P-0001-0_GA-10")!;
        var group = new XElement(ten);
        group.SetAttributeValue("Id", "P-0001-0_GA-20");
        group.SetAttributeValue("Address", 20);
        ten.AddAfterSelf(group);
        var (a, b) = (Begin(model: new(house.File)), Attach());
        Link(a, 0x1105, "GA-20");
        a.File.History.Quietly(() => { foreach (var c in house.Couplers.Keys) Find(a, $"DI-{c}").SetAttributeValue("CommunicationPartLoaded", "true"); });
        Same(a, b);
        Assert.Equal("1.0 1.1 1.2 2.0 2.1", Marked(b));
        b.Client.IsSlow = true;
        Link(b, 0x1201, "GA-10");
        Assert.Equal("1.0 2.0 2.1", Marked(b));
        if (isLinked) Link(b, 0x1201, "GA-20"); else b.File.History.Do("Name", () => Find(b, "GA-20").SetAttributeValue("Name", "Another"));
        a.File.History.Do("Delete", () => a.Model.Remove([Find(a, "GA-10")]));
        b.Wait(() => b.File.Find("P-0001-0_GA-10") == null);
        Same(a, b);
        Assert.Equal(isLinked ? "1.0 2.0 2.1" : "1.0 1.1 1.2 2.0 2.1", Marked(a));
        Assert.Equal(isLinked, ((string?)Links(a, 0x1201).Attribute("Links"))!.EndsWith("GA-20", StringComparison.Ordinal));
    }

    /// <summary>
    /// All that Boris does is on its way for a while, and is done once more whenever something comes from Anna. Taking back that
    /// he has moved a device loses its mark the first time, and keeps it the next time. What he does after that was done without it.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_mark_that_was_off_when_something_was_done_may_be_on_the_next_time(bool isMoved)
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        NewLine(a, "Second");
        NewLine(a, "Third");
        await Load(house, a);
        Same(a, b);
        b.Client.IsSlow = true;
        Line(b, "Second").Link([Two(b)!]);
        // Anna has given this number there to another device just before.
        Line(a, "Second").Link([a.Device(0)]);
        a.All.AllDevices.Of<Device>().Single(d => d.Line.Name == "Second").Address = 2;
        a.Client.Arrive();
        b.Wait(() => b.File.Find("P-0001-0_DI-1") is { } d && (string?)d.Attribute("Address") == "2");
        Assert.Equal("Second False -Ppg", $"{Two(b)!.Line.Name} {Two(b)!.Address is 2} {Marks(b)}");
        b.File.History.Undo();
        Assert.Equal("Living 2 -Ppg", $"{Two(b)!.Line.Name} {Two(b)!.Address} {Marks(b)}");
        if (isMoved) Line(b, "Third").Link([Two(b)!]); else Two(b)!.Address = 20;
        a.Newest.Name = "Another";
        b.Wait(() => b.Newest.Name == "Another");
        Same(a, b);
        Assert.Equal(isMoved ? "Third 2 -Ppg" : "Living 20 -Ppg", $"{Two(a)!.Line.Name} {Two(a)!.Address} {Marks(a)}");
        Assert.Empty(await house.Wrong(a.File));
    }

    /// <summary>Three people work in one house. Each changes something, takes it back and loads devices, without looking at the others.</summary>
    [Theory, MemberData(nameof(Seeds))]
    public async Task Whatever_happens_nobody_takes_a_device_for_loaded_that_is_not(int seed)
    {
        using var server = Serve();
        Someone[] all = [Begin(model: seed % 2 == 0 ? Sample.Noted() : null), Attach(), Attach("Clara")];
        var (whims, house, done) = (new Whims(seed), new VirtualHouse(), new List<string>());
        void Do(int who) => done.Add($"{who}: {all[who].Do(whims)}");
        for (var n = 1; n <= 200; n++)
        {
            var who = whims.Next(3);
            if (whims.Next(4) == 0) done.Add($"{who}: {await house.Visit(all[who].File, whims, () => Do(whims.Next(3)))}"); else Do(who);
            done[^1] += $" [{all[who].Client.Steps.Count}+{all[who].Client.Waiting}]";
            if (whims.Next(4) == 0) { all[who].Client.Pump(); done.Add($"{who} looks"); }
            if (n % 10 != 0) continue;
            Same(done, all);
            done.Add("All look");
            if (await house.Wrong(all[who].File) is not { Count: > 0 } wrong) continue;
            Tell(done, all[who], wrong);
            Assert.Fail($"{n}: {string.Join("; ", wrong)}");
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"P-\w+-\d+_[A-Z]+-\d+")]
    private static partial System.Text.RegularExpressions.Regex IdsIn();

    /// <summary>What the last steps in the session have done to a device.</summary>
    private static IEnumerable<string> Course(Someone s, string id)
    {
        bool IsIt(XElement? e) => e?.AncestorsAndSelf().Any(a => (string?)a.Attribute("Id") == id || a.Name.LocalName == "DeviceInstanceRef" && (string?)a.Attribute("RefId") == id) == true;
        foreach (var step in s.Client.Steps.TakeLast(120))
            foreach (var e in step.Done!().Edits)
                if (e is ValueEdit v && IsIt(v.Of)) yield return $"{step.Number} {step.By} {step.Description}: {v.Of.Name.LocalName} {v.Name.LocalName} {v.From ?? "-"} > {v.To ?? "-"}";
                else if (e is PartEdit p && (IsIt(p.Around) || (p.Copy as XElement ?? p.Part as XElement)?.DescendantsAndSelf().Any(IsIt) == true)) yield return $"{step.Number} {step.By} {step.Description}: {(p.HasCome ? "come" : "gone")} {(p.Part as XElement)?.Name.LocalName ?? "text"} {(string?)((p.Part as XElement)?.Attribute("Id") ?? (p.Part as XElement)?.Attribute("RefId"))} in {(string?)p.Around.Attribute("Id")}";
                else if (e is ForeignEdit) yield return $"{step.Number} {step.By} {step.Description}: {e}";
    }

    /// <summary>The same with real projects, see <see cref="LocalProjects"/>.</summary>
    [Theory, MemberData(nameof(LocalProjects.Files), MemberType = typeof(LocalProjects))]
    public void Two_in_a_real_project(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        using var server = Serve();
        var time = Stopwatch.StartNew();
        var a = Begin(model: new Model(KnxProject.Open(path)));
        var begun = time.ElapsedMilliseconds;
        time.Restart();
        var b = Attach();
        output.WriteLine($"begun in {begun} ms, attached in {time.ElapsedMilliseconds} ms");
        var (whims, done) = (new Whims(7), new Dictionary<string, (int Count, double Time)>());
        for (var n = 0; n < 200; n++)
        {
            var s = whims.Next(2) == 0 ? a : b;
            time.Restart();
            var what = whims.Do(s.Model).Split(':')[0];
            done[what] = done.GetValueOrDefault(what) is var (count, sum) ? (count + 1, sum + time.Elapsed.TotalMilliseconds) : default;
            if (whims.Next(3) == 0) s.Client.Pump();
        }
        output.WriteLine(string.Join(", ", done.Select(d => $"{d.Key} {d.Value.Count}x {d.Value.Time / d.Value.Count:0.0} ms")));
        Same(a, b, Attach("Late"));
    }
}
