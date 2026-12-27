using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>One who works in the session.</summary>
internal sealed class Someone
{
    public Someone(SessionClient client, Model? model = null)
    {
        (Client, Model) = (client, model ?? new Model(client.File));
        _twice = Whims.Twice(File);
        client.Changed += step => Heard.Add($"{step.By}: {step.Description}");
        client.Met += news => Heard.Add($"{(news.IsGone ? "gone" : "met")} {news.Description}: {string.Join(" ", news.Texts)}");
        client.Crossed += Crossed.Add;
        client.Ended += Heard.Add;
        client.Refused += why => Heard.Add($"refused: {why}");
        var isThere = true;
        client.StateChanged += () => { if (client.IsConnected == isThere) return; isThere = client.IsConnected; if (isThere) Backs++; };
        client.Saved += (by, path) => Heard.Add($"{by} saved {Path.GetFileName(path)}");
        File.History.Remade += Compare;
        File.History.Settled += m => Tell(m.Description, m.Done());
        File.History.Remade += (_, now, _) => Tell("once more", now);
        client.Changed += step => { if (step.Done?.Invoke() is { } d) Tell($"{step.By}: {step.Description}", d); };
        void Tell(string what, Done d) => Trail.Add($"{d.Number} {what}: {string.Join("; ", d.Edits.Select(Whims.Text))}");
    }

    /// <summary>All steps in the order in which they have come into this project, with their changes. That shows how something wrong has come about.</summary>
    public List<string> Trail { get; } = [];

    /// <summary>What a step that is done once more takes away, it has to have taken away the first time too. Otherwise somebody loses something that nobody wanted to delete.</summary>
    private void Compare(Done before, Done now, bool isTurn)
    {
        var (first, again) = (string.Join("; ", before.Edits.Select(Whims.Text)), string.Join("; ", now.Edits.Select(Whims.Text)));
        if (first != again) Again.Add($"  first: {first}\n  now: {again}");
        void Lose(string what) => Lost.Add($"{what} has gone, and had not the first time. {string.Join(" | ", Heard.TakeLast(4))}\n  first: {first}\n  now: {again}");
        static IEnumerable<XElement> Out(Done d) => d.Edits.OfType<PartEdit>().Where(p => !p.HasCome).Select(p => p.Part).OfType<XElement>().SelectMany(e => e.DescendantsAndSelf());
        static string? Id(XElement e) => (string?)e.Attribute("Id");
        // Taking back, undo and redo may do more the next time, when others have taken back what was in the way.
        if (now.IsWork && !isTurn)
        {
            var gone = Out(before).Select(Id).ToHashSet();
            foreach (var e in Out(now)) if (Id(e) is { } id && !gone.Contains(id) && File.Find(id) == null) Lose(id);
        }
        // Nor may a device drop out of its room. An undo leads to where the device was before, and that may be nowhere when somebody else had taken it out by then.
        if (now.Edits.All(e => e.IsQuiet)) return;
        static IEnumerable<string> Dropped(Done d)
        {
            var parts = d.Edits.OfType<PartEdit>().ToList();
            foreach (var name in parts.GroupBy(p => p.Part is XElement { Name.LocalName: "DeviceInstanceRef" } e ? (string?)e.Attribute("RefId") : null))
            {
                if (name.Key == null) continue;
                var last = name.Last();
                // It may have come into a room that goes in the same step.
                if (!last.HasCome || parts.Skip(parts.IndexOf(last)).Any(p => !p.HasCome && last.Around.AncestorsAndSelf().Contains(p.Part))) yield return name.Key;
            }
        }
        // To take back that somebody has put it into a room takes it out again, also when it had come with the room, and when not all of that step can go.
        var back = Client.Steps.Select(s => s.Done?.Invoke()).OfType<Done>().Where(d => now.Taken.Back.Contains(d.Number) || !now.IsWork && _asked.Contains(d.Number)).SelectMany(d => d.Edits).OfType<PartEdit>().ToList();
        bool WasPut(string name) => back.Exists(p => p.HasCome && (p.Part as XElement)?.DescendantsAndSelf().Any(e => e.Name.LocalName == "DeviceInstanceRef" && (string?)e.Attribute("RefId") == name) == true);
        foreach (var name in Dropped(now).Except(Dropped(before)))
            if (File.Find(name) != null && !WasPut(name) && !File.Data.Descendants(File.Ns + "DeviceInstanceRef").Any(r => (string?)r.Attribute("RefId") == name)) Lose($"The name of {name}");
    }

    /// <summary>The numbers of all that this one has wanted to take back.</summary>
    private readonly HashSet<int> _asked = [];
    private readonly Queue<long> _times = [];

    /// <summary>Some of it was decided a while ago, as when somebody types a text.</summary>
    private string Work(Whims whims)
    {
        _times.Enqueue(File.History.Time);
        var began = _times.Count > 4 ? _times.Dequeue() : _times.Peek();
        if (whims.Next(4) != 0) return whims.Do(Model);
        var done = "";
        File.History.Late(began, () => done = whims.Do(Model));
        return done;
    }

    /// <summary>What the steps have done that came out different when they were done once more.</summary>
    public List<string> Again { get; } = [];
    /// <summary>What a step has deleted when it was done once more, though not the first time. Nobody has wanted that.</summary>
    public List<string> Lost { get; } = [];

    /// <summary>How often this one was away and has come back.</summary>
    public int Backs { get; private set; }

    public SessionClient Client { get; }
    public Model Model { get; }
    public List<string> Heard { get; } = [];
    /// <summary>The values that somebody else has set at the same moment.</summary>
    public List<SameValues> Crossed { get; } = [];
    /// <summary>What was there twice already when this one came, as in some real projects.</summary>
    private readonly List<string> _twice;
    public IEnumerable<string> Twice => Whims.Twice(File).Except(_twice);
    public KnxProject File => Client.File;
    public Installation All => Model.Project.DefaultInstallation;
    public Device Device(int n) => All.AllDevices.Of<Device>().ElementAt(n);
    public GroupRange Group => All.GroupRanges.At<GroupRange>(0).GroupRanges.At<GroupRange>(0);
    public IEnumerable<string> Groups => All.AllGroupAddresses.Of<GroupAddress>().Select(g => g.Name).Order();
    /// <summary>The group address with the highest identifier.</summary>
    public GroupAddress Newest => All.AllGroupAddresses.Of<GroupAddress>().MaxBy(g => int.Parse(g.Id[(g.Id.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture))!;
    public int Counter => (int)File.Information.Attribute("LastUsedPuid")!;

    public void Delete(DomObject o) => o.Edit("Delete", () => Model.Remove([o.Xml]));

    public void Wait(Func<bool> what)
    {
        for (var time = Stopwatch.StartNew(); !what(); Nap(time))
        {
            Client.Pump();
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(10), "Nothing has come: " + string.Join(" | ", Heard));
        }
    }

    /// <summary>Most of what a test waits for comes at once, and on Windows the shortest sleep takes 15 ms.</summary>
    internal static void Nap(Stopwatch since) { if (since.ElapsedMilliseconds < 5) Thread.Yield(); else Thread.Sleep(1); }

    public string Contents => Whims.Contents(File);

    /// <summary>Does whatever comes to mind, and now and then takes back what anybody has done some time ago, or takes the value of another.</summary>
    /// <param name="isSteady">Nothing that has to do with the comment of the project, for that is what others change meanwhile.</param>
    public string Do(Whims whims, bool isSteady = false)
    {
        // What one has done for a while comes all at once, after much that the others have done.
        if (!isSteady && whims.Next(8) == 0) Client.IsSlow = !Client.IsSlow;
        if (Crossed.Count > 0 && whims.Next(3) == 0)
        {
            var same = Crossed[whims.Next(Crossed.Count)];
            Crossed.Remove(same);
            return $"the other value of {string.Join("/", same.Values.Select(v => v.What))}: {same.Turn()}";
        }
        if (whims.Next(isSteady ? 6 : 15) != 0 || Client.Steps.Where(s => s.CanTakeBack && !(isSteady && s.Description.Contains("Change comment of project", StringComparison.Ordinal))).TakeLast(40).ToList() is not { Count: > 0 } all) return Work(whims);
        // Some from here and there, or several one after the other: these have more to do with each other.
        var some = whims.Next(2) == 0 ? Enumerable.Range(0, 1 + whims.Next(4)).Select(_ => all[whims.Next(all.Count)]).Distinct().ToList() : all.Skip(whims.Next(all.Count)).Take(2 + whims.Next(7)).ToList();
        _asked.UnionWith(some.Select(s => s.Done!().Number));
        return $"take back {string.Join("/", some.Select(s => $"{s.Number} {s.By} {s.Description}"))}: {Client.TakeBack(some)}";
    }
}

/// <summary>A session in a folder of its own, for tests with several people.</summary>
public abstract class SeveralPeople : IDisposable
{
    protected readonly string _folder = Directory.CreateTempSubdirectory("six-session-").FullName;
    private readonly List<IDisposable> _open = [];

    private SessionStore? _made;
    private protected SessionStore _store => _made ??= new(Path.Combine(_folder, "sessions"));

    public void Dispose()
    {
        foreach (var o in Enumerable.Reverse(_open)) o.Dispose();
        TestFolder.Delete(_folder);
    }

    protected T Keep<T>(T o) where T : IDisposable { lock (_open) _open.Add(o); return o; }

    private protected readonly List<SessionServer> _servers = [];
    private protected SessionServer Serve(string name = "house")
    {
        var server = Keep(new SessionServer(_store, name));
        lock (_servers) _servers.Add(server);
        return server;
    }

    /// <summary>
    /// Waits until the process of a session or a draft has gone. Those who were in it hear of the end a moment earlier, while
    /// some of its files are still there.
    /// </summary>
    private protected async Task Gone(string name = "house")
    {
        SessionServer last;
        lock (_servers) last = _servers.Last(s => s.Name == name);
        await last.End.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    /// <summary>Sessions are started when somebody needs them, as the program does it. Drafts and sessions in the background need that. Here they all run in this process.</summary>
    private protected void ServeWhenNeeded() => _store.Starter = name => { lock (_store) if (!_store.IsRunning(name)) Serve(name); };

    private protected Someone Begin(string name = "Anna", Model? model = null)
    {
        model ??= Sample.Open();
        return new(Keep(SessionClient.Begin(_store, "house", model.File, name, "window", _ => { })), model);
    }

    private protected Someone Attach(string name = "Boris") => Enter(name, "console");

    /// <summary>Somebody comes into a session, or into a draft of it.</summary>
    private protected Someone Enter(string name, string ui = "window", string? pass = null, string? password = null, string session = "house")
    {
        var one = new Someone(Keep(SessionClient.Attach(_store, session, name, ui, _ => { }, password, pass)));
        one.Wait(() => one.Client.Me != null);
        return one;
    }

    /// <summary>An agent that somebody has invited.</summary>
    private protected Someone Invited(Someone by, AgentLevel level, string name = "Claude") => Enter(name, "agent", by.Client.Invite(level));

    /// <summary>Goes into a draft from the session that it belongs to.</summary>
    private protected Someone Into(Someone who, Draft draft, string? password = null) => Enter(who.Client.Me!.Own, who.Client.Me.Ui, who.Client.Pass, password, draft.Name);

    protected string At(string name) => Path.Combine(_folder, name);

    /// <summary>Has a file of a session open, as another program would. The session may just be writing it anew, so this is tried again.</summary>
    protected static FileStream Hold(string path, FileShare share = FileShare.ReadWrite) => SharedFile.Try(() => new FileStream(path, FileMode.Open, FileAccess.Read, share));

    /// <summary>Waits until the session knows that everyone has left. Whoever comes next may be faster than that.</summary>
    private protected void Empty(string name = "house")
    {
        for (var time = Stopwatch.StartNew(); _store.All().Single(s => s.Name == name).People.Count > 0; Someone.Nap(time)) Assert.True(time.Elapsed < TimeSpan.FromSeconds(20), "Somebody is still there.");
    }

    /// <summary>Each one knows of all others.</summary>
    private protected static void Know(params Someone[] all) { foreach (var s in all) s.Wait(() => s.Client.People.Count == all.Length); }
    private protected static Person Of(Someone who, Someone seen) => who.Client.People.Single(p => p.Number == seen.Client.Number);

    private protected static void Give(Someone by, Someone to, Right right)
    {
        by.Client.Allow(Of(by, to), right);
        to.Wait(() => to.Client.Right == right);
        by.Wait(() => Of(by, to).Right == right);
    }

    private protected static void Give(Someone by, Someone to, AgentLevel level)
    {
        by.Client.Allow(Of(by, to), level);
        to.Wait(() => to.Client.Me!.Level == level);
        by.Wait(() => Of(by, to).Level == level);
    }

    /// <summary>The only question that somebody sees now.</summary>
    private protected static SessionQuestion Asked(Someone who) { who.Wait(() => who.Client.Questions.Count == 1); return who.Client.Questions[0]; }

    /// <summary>
    /// What is done first in the test is also first in the session, however busy the computer is. Whoever does something
    /// next does not know of it yet.
    /// </summary>
    private protected static void InOrder(params Someone[] all)
    {
        foreach (var one in all)
        {
            void Wait() { foreach (var other in all) if (other != one && other.Client is { IsConnected: true, Waiting: > 0 }) other.Client.Arrive(); }
            one.File.History.Beginning += Wait;
            one.File.History.Turning += Wait;
        }
    }

    /// <summary>Waits until everyone has everything, and compares. Nothing may be there twice either.</summary>
    private protected static void Same(params Someone[] all)
    {
        // All that was done has to arrive first, and whoever is away has to be back. Nobody may wait for someone else here.
        for (var time = Stopwatch.StartNew(); all.Any(s => s.Client.Waiting > 0 || !s.Client.IsConnected); Someone.Nap(time))
        {
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(20), string.Join(" | ", all.Select(s => $"{s.Client.Waiting} wait, away {s.Client.Away}, {s.Client.Trouble}: {string.Join(", ", s.Heard.TakeLast(3))}")));
            foreach (var s in all) { s.Client.Arrive(TimeSpan.Zero); s.Client.Pump(); }
        }
        // A mark that comes after everything else.
        foreach (var s in all)
        {
            var mark = $"{Guid.NewGuid()}";
            s.Client.Look(mark, "");
            foreach (var other in all) other.Wait(() => other.Client.People.Any(p => p.At == mark));
        }
        foreach (var other in all[1..])
        {
            Assert.Equal(all[0].Contents, other.Contents);
            // Everybody knows the same of what was taken back, as far as they have seen it.
            var steps = other.Client.Steps.ToDictionary(s => s.Number);
            foreach (var s in all[0].Client.Steps)
            {
                if (!steps.TryGetValue(s.Number, out var same)) continue;
                Assert.Equal((s.Number, s.Description, s.TakenBackBy == null), (same.Number, same.Description, same.TakenBackBy == null));
                if (s.Number > all[0].Client.Steps[^1].Number - 25 && s.CanTakeBack && same.CanTakeBack) Assert.Equal(Told(s), Told(same));
            }
            static string Told(SessionStep s) => $"{s.Number} {s.Description}: {string.Join(" | ", s.Report(out _).Select(t => (t with { Lines = [.. t.Lines.Order()] }).Text).Order())}";
        }
        Assert.Empty(all[0].Twice);
        foreach (var s in all) Assert.True(s.Lost.Count == 0, string.Join('\n', s.Lost));
    }
}
