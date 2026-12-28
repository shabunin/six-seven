using System.Text;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>Sessions on another computer. Here that is another folder.</summary>
public sealed class OtherComputerTests : SeveralPeople
{
    private const string There = PipeRoad.There;
    /// <summary>The sessions as somebody has them who sits somewhere else.</summary>
    private readonly SessionStore _here;
    private readonly PipeRoad _road;

    public OtherComputerTests()
    {
        _store!.Starter = name => { if (!_store.IsRunning(name)) Serve(name); };
        _road = new(_store);
        _here = new(At("here")) { Road = _road.Call, Pauses = [0.05, 0.1, 0.2] };
    }

    /// <summary>Somebody who comes from the other computer.</summary>
    private Someone Far(string name = "Boris", string session = "house", string ui = "window", string? password = null, string? pass = null) => new(Keep(SessionClient.Attach(_here, $"{session}@{There}", name, ui, _ => { }, password, pass)));

    [Fact]
    public void One_works_there_as_here()
    {
        Serve();
        var a = Begin(model: new Model(Saved("house.knxproj")));
        var b = Far();
        Assert.Equal(("house@there", There, "house", null), (b.Client.Name, b.Client.Computer, a.Client.Name, a.Client.Computer));
        // The file is there, and not here.
        Assert.Equal((At("house.knxproj"), At("house.knxproj"), null, At("house.knxproj")), (a.File.Path, a.Client.FilePath, b.File.Path, b.Client.FilePath));
        a.Device(0).Name = "From Anna";
        b.Device(1).Name = "From Boris";
        a.Group.GroupAddresses.Add("New from Anna", 1);
        b.Group.GroupAddresses.Add("New from Boris", 1);
        Same(a, b);
        Assert.Equal(("From Boris", "From Anna"), (a.Device(1).Name, b.Device(0).Name));
        Assert.Contains("Boris", a.Client.Others.Select(p => p.Name));
        Assert.True(b.Client.TakeBack([b.Client.Steps.Single(s => s.Description == "Change name of device" && s.By == "Anna")]));
        Same(a, b);
        Assert.NotEqual("From Anna", a.Device(0).Name);
        // Whoever goes is not away, but gone.
        b.Client.Dispose();
        a.Wait(() => a.Client.People.Count == 1);
        Assert.Equal(1, _road.Calls);
    }

    /// <summary>The sample, out of a file.</summary>
    private KnxProject Saved(string name, string? password = null)
    {
        using (var model = Sample.Open().File) { model.Password = password; model.Save(At(name)); }
        return KnxProject.Open(At(name), password);
    }

    private string? NameIn(string path, string? password = null)
    {
        using var file = KnxProject.Open(path, password);
        return new Model(file).Project.DefaultInstallation.AllDevices.Of<Device>().First().Name;
    }

    [Fact]
    public void What_is_saved_is_written_there()
    {
        Serve();
        var (a, b) = (Begin(), Far());
        Assert.Equal((null, false), (b.Client.FilePath, b.File.IsChanged));
        Assert.Equal("The project has no file yet.", Assert.Throws<IOException>(() => b.Client.SaveThere()).Message);
        b.Device(0).Name = "First";
        // The ending is added when somebody leaves it out.
        Assert.Equal(At("house.knxproj"), b.Client.SaveThere(At("house")).Path);
        Assert.Equal(("First", At("house.knxproj"), false, null), (NameIn(At("house.knxproj")), b.Client.FilePath, b.File.IsChanged, b.File.Path));
        a.Wait(() => a.Heard.Contains("Boris saved house.knxproj"));
        Assert.Equal((At("house.knxproj"), false), (a.File.Path, a.File.IsChanged));

        // Nobody has to say where it is a second time, and what others have done is in it.
        a.Device(0).Name = "Second";
        Same(a, b);
        Assert.True(b.File.IsChanged);
        b.Client.SaveThere();
        Assert.Equal(("Second", false), (NameIn(At("house.knxproj")), b.File.IsChanged));
        // Anna is there, and writes the file herself.
        a.Device(0).Name = "Third";
        a.Client.Save(At("house.knxproj"));
        b.Wait(() => b.Heard.Contains("Anna saved house.knxproj"));
        Assert.Equal(("Third", false), (NameIn(At("house.knxproj")), b.File.IsChanged));

        // Another file is not written over by mistake.
        File.WriteAllText(At("other.knxproj"), "somebody's");
        Assert.Contains("already exists", Assert.Throws<FileIsThereException>(() => b.Client.SaveThere(At("other.knxproj"))).Message, StringComparison.Ordinal);
        Assert.Equal(("somebody's", At("house.knxproj")), (File.ReadAllText(At("other.knxproj")), b.Client.FilePath));
        b.Client.SaveThere(At("other.knxproj"), true);
        Assert.Equal(("Third", At("other.knxproj")), (NameIn(At("other.knxproj")), b.Client.FilePath));
        a.Wait(() => a.File.Path == At("other.knxproj"));
        // Without a folder it is in that of the user, and there has to be such a folder.
        Assert.Equal($"Folder {Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "no-such-folder")} does not exist.",
            Assert.Throws<IOException>(() => b.Client.SaveThere("no-such-folder/house")).Message);
        Assert.Empty(Directory.EnumerateFiles(_folder, "*.new"));

        // A copy on this computer is only that.
        b.Device(0).Name = "Fourth";
        b.Client.Save(At("copy.knxproj"));
        Assert.Equal(("Fourth", At("other.knxproj"), true), (NameIn(At("copy.knxproj")), b.Client.FilePath, b.File.IsChanged));
        Same(a, b);
    }

    [Fact]
    public async Task One_goes_on_while_it_is_saved()
    {
        Serve();
        var (a, b) = (Begin(), Far());
        b.Device(0).Name = "Saved";
        var (first, second) = (b.Client.SavingThere(At("house.knxproj")), b.Client.SavingThere());
        b.Device(0).Name = "Later";
        b.Wait(() => first.IsCompleted && second.IsCompleted);
        Assert.Equal((At("house.knxproj"), At("house.knxproj")), ((await first).Path, (await second).Path));
        Same(a, b);
        // What was done meanwhile is not in the file yet, and everybody sees that.
        Assert.Equal(("Saved", true, true), (NameIn(At("house.knxproj")), b.File.IsChanged, a.File.IsChanged));

        // The line breaks before it is written.
        var third = b.Client.SavingThere();
        b.Client.Cut();
        b.Wait(() => third.IsCompleted);
        if (third.IsFaulted) Assert.Contains("lost while saving", third.Exception.InnerException!.Message, StringComparison.Ordinal);
        Same(a, b);
        b.Client.SaveThere();
        Assert.Equal("Later", NameIn(At("house.knxproj")));
        // Whoever may only look saves nothing there.
        a.Client.Allow(a.Client.Others.Single(), Right.Look);
        b.Wait(() => b.Client.Right == Right.Look);
        Assert.Throws<NotAllowedException>(() => { b.Client.SaveThere(); });
    }

    [Fact]
    public void A_project_with_a_password_stays_protected()
    {
        Serve();
        var a = Begin(model: new Model(Saved("house.knxproj", "secret")));
        Assert.False(Assert.Throws<PasswordException>(() => Far()).IsWrong);
        Assert.True(Assert.Throws<PasswordException>(() => Far(password: "wrong")).IsWrong);
        a.Wait(() => a.Client.People.Count == 1);
        var b = Far(password: "secret");
        b.Device(0).Name = "Hidden";
        b.Client.SaveThere();
        Assert.Equal("Hidden", NameIn(At("house.knxproj"), "secret"));
        Assert.Throws<PasswordException>(() => NameIn(At("house.knxproj")));
        b.File.Password = "another";
        Same(a, b);
        Assert.Equal("another", a.File.Password);
        Assert.Equal("secret", b.File.SavedPassword);
        b.Client.SaveThere();
        Assert.Equal("another", b.File.SavedPassword);
        Assert.Equal("Hidden", NameIn(At("house.knxproj"), "another"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_comes_back_knows_that_it_was_saved_meanwhile(bool hasWorked)
    {
        Serve();
        var a = Begin(model: new Model(Saved("house.knxproj", "secret")));
        var b = Far(password: "secret");
        _road.Trouble = "there cannot be reached.";
        b.Client.Cut();
        b.Wait(() => !b.Client.IsConnected);
        a.File.Password = "another";
        a.Device(0).Name = "Meanwhile";
        a.Client.Save(At("house.knxproj"));
        if (hasWorked) b.Device(1).Name = "Not saved";
        _road.Trouble = null;
        b.Wait(() => b.Client.IsConnected);
        Same(a, b);
        Assert.Equal(("Meanwhile", "another", "another"), (b.Device(0).Name, b.File.Password, b.File.SavedPassword));
        Assert.Equal((hasWorked, hasWorked), (a.File.IsChanged, b.File.IsChanged));
    }

    [Fact]
    public async Task Nothing_is_called_saved_when_somebody_else_has_just_changed_the_password()
    {
        Serve();
        var a = Begin(model: new Model(Saved("house.knxproj", "secret")));
        var b = Far(password: "secret");
        Same(a, b);
        a.File.Password = "another";
        // Boris has not heard of it yet.
        var saving = b.Client.SavingThere();
        b.Wait(() => saving.IsCompleted);
        Assert.Contains("Save it again", (await Assert.ThrowsAsync<IOException>(() => saving)).Message, StringComparison.Ordinal);
        Assert.Equal((true, "secret"), (b.File.IsChanged, b.File.SavedPassword));
        Assert.Equal("Sample", KnxProject.Open(At("house.knxproj"), "secret").Name);
        b.Client.SaveThere();
        Assert.Equal((false, "another"), (b.File.IsChanged, b.File.SavedPassword));
        using var again = KnxProject.Open(At("house.knxproj"), "another");
    }

    [Fact]
    public void A_line_that_breaks_is_there_again()
    {
        var server = Serve();
        var (a, b) = (Begin(), Far());
        b.Client.Cut();
        b.Wait(() => !b.Client.IsConnected);
        b.Device(1).Name = "Done while away";
        a.Device(0).Name = "Meanwhile";
        Same(a, b);
        Assert.Equal(("Done while away", "Meanwhile"), (a.Device(1).Name, b.Device(0).Name));
        Assert.Equal(2, a.Client.People.Count(p => p.Away == null));

        // The process there has gone too, and is started again.
        a.Client.Dispose();
        b.Wait(() => b.Client.People.Count == 1);
        server.Dispose();
        b.Wait(() => !b.Client.IsConnected);
        b.Device(1).Name = "Once more";
        b.Wait(() => b.Client is { IsConnected: true, Waiting: 0 });
        Assert.Equal("Once more", Attach("Anna").Device(1).Name);

        // The computer cannot be reached for a while.
        _road.Trouble = "there cannot be reached.";
        b.Client.Cut();
        b.Wait(() => _road.Calls > 5);
        Assert.Equal((true, false), (b.Client.IsOpen, b.Client.IsConnected));
        _road.Trouble = null;
        b.Wait(() => b.Client.IsConnected);
    }

    [Fact]
    public void One_sees_what_there_is()
    {
        Assert.Empty(_here.On(There, cancel: TestContext.Current.CancellationToken).Sessions);
        Serve();
        var a = Begin(model: new Model(Saved("house.knxproj")));
        var draft = a.Client.BeginDraft("Blinds");
        a.Client.BeginDraft("Lights");
        var (all, drafts) = _here.On(There, cancel: TestContext.Current.CancellationToken);
        Assert.Equal(("house@there", "Sample", At("house.knxproj"), true), (all.Single().Name, all[0].Project, all[0].Path, all[0].IsRunning));
        Assert.Equal(["Anna"], all[0].People.Select(p => p.Name));
        Assert.Equal([("house+1@there", "house@there", "Blinds"), ("house+2@there", "house@there", "Lights")], drafts.Select(d => (d.Name, d.Session, d.About)));
        Assert.Equal(("house@there", "house+1@there", null), (_here.Find("house@there")?.Name, _here.Find(drafts[0].Name)?.Name, _here.Find("garage@there")));
        Assert.Equal(("house@there", null, "house"), (SessionStore.SessionOf(drafts[0].Name), SessionStore.SessionOf("house@there"), SessionStore.SessionOf(draft.Name)));
        // Nothing of it is among those of this computer.
        Assert.Empty(_here.All());
        Assert.Empty(_here.Drafts());

        Assert.Equal("Session garage@there does not exist.", Assert.Throws<SessionOverException>(() => Far(session: "garage")).Message);
        a.Client.End();
        Assert.Throws<SessionOverException>(() => Far());
        _road.Trouble = "there cannot be reached.";
        Assert.Equal("there cannot be reached.", Assert.Throws<IOException>(() => Far()).Message);
    }

    [Fact]
    public async Task Drafts_can_be_made_and_taken_over_from_there()
    {
        Serve();
        var (a, b) = (Begin(), Far());
        a.Device(0).Name = "Before";
        Same(a, b);
        var draft = b.Client.BeginDraft("Blinds");
        Assert.Equal(("house+1@there", "house@there"), (draft.Name, draft.Session));
        b.Wait(() => b.Client.Drafts.Count == 1);
        a.Wait(() => a.Client.Drafts.Count == 1);
        Assert.Equal((draft, "house+1"), (b.Client.Drafts[0], a.Client.Drafts[0].Name));

        var d = Far(session: "house+1", pass: b.Client.Pass);
        Assert.Equal((draft, "house+1@there", There), (d.Client.Draft, d.Client.Name, d.Client.Computer));
        d.Device(0).Name = "In the draft";
        d.Client.SetReady(true, "Done.");
        foreach (var one in new[] { a, b }) one.Wait(() => one.Client.Drafts is [{ State: DraftState.Ready }]);
        d.Wait(() => d.Client.Draft?.State == DraftState.Ready);
        Assert.Equal(b.Client.Drafts[0], d.Client.Draft);

        // Anna looks at it, and so does Boris, each from their own place.
        foreach (var (store, who) in new[] { (_store, a), (_here, b) })
        {
            using var copy = SessionClient.Look(store, who.Client.Drafts[0], "Somebody", "window", null, [0], who.Client.Pass, TestContext.Current.CancellationToken);
            Assert.Equal((who.Client.Drafts[0], 1, "In the draft", "Before"), (copy.Draft, copy.Steps, NameOf(copy.Now), NameOf(copy.Then[0])));
            using var hold = who.Client.Hold(copy.Draft);
            Assert.Equal(1, hold.Steps);
        }
        b.Client.HasTaken(b.Client.Drafts[0], "a part", false);
        a.Wait(() => a.Client.Drafts is [{ State: DraftState.Open, Words.Length: > 0 }]);
        b.Client.HasTaken(b.Client.Drafts[0], "all");
        a.Wait(() => a.Client.FormerDrafts is [{ State: DraftState.Taken }]);
        d.Wait(() => !d.Client.IsOpen);
        b.Wait(() => b.Client.Drafts.Count == 0);

        // One that does not run is thrown away all the same.
        var other = b.Client.BeginDraft("Lights");
        b.Wait(() => b.Client.Drafts.Count == 1);
        _servers[^1].Dispose();
        b.Client.ThrowAway(other);
        b.Wait(() => b.Client.FormerDrafts.Count == 2);
        foreach (var name in new[] { "house+1", "house+2" }) await Gone(name);
        Assert.DoesNotContain(Directory.EnumerateFiles(_store.Folder), f => f.Contains('+', StringComparison.Ordinal));

        static string NameOf(KnxProject file) => new Model(file).Project.DefaultInstallation.AllDevices.Of<Device>().First().Name;
    }

    /// <summary>The project is here, and the session with the bus there.</summary>
    [Fact]
    public void A_session_can_begin_there()
    {
        var model = new Model(Saved("mine.knxproj"));
        var a = new Someone(Keep(SessionClient.Begin(_here, "house@there", model.File, "Anna", "window", _ => { })), model);
        // The file that it has come from is here, and that of the session is there.
        Assert.Equal((null, null, true), (a.File.Path, a.Client.FilePath, a.File.IsChanged));
        a.Device(0).Name = "There now";
        a.Client.SaveThere(At("theirs"));
        Assert.Equal(("", "There now", false), (NameIn(At("mine.knxproj")), NameIn(At("theirs.knxproj")), a.File.IsChanged));
        var b = Attach();
        Same(a, b);
        Assert.Equal(At("theirs.knxproj"), b.File.Path);
        Assert.Contains("Session house already exists", Assert.Throws<IOException>(() => { SessionClient.Begin(_here, "house@there", Sample.Open().File, "Boris", "window", _ => { }); }).Message, StringComparison.Ordinal);
    }

    /// <summary>Interfaces are looked for where the session is, for it is from there that they are reached.</summary>
    [Fact]
    public async Task The_bus_is_that_of_the_other_computer()
    {
        var way = new BusWay(BusKind.Tunnel, "Interface in the house") { Host = "192.168.7.10", Port = 3671 };
        IReadOnlyList<BusChoice> found = [BusChoice.Before(way) with { Tunnels = 4, FreeTunnels = 3, About = "Tunnels" }];
        var isRefused = false;
        Keep(new SessionServer(_store, "house") { Search = () => isRefused ? throw new BusException("There is no network.") : Task.FromResult(found) });
        Begin();
        var b = Far();
        Assert.Equal(found, await b.Client.Bus.Search(TestContext.Current.CancellationToken));
        isRefused = true;
        Assert.Equal("There is no network.", (await Assert.ThrowsAsync<BusException>(() => b.Client.Bus.Search(TestContext.Current.CancellationToken))).Message);
        b.Client.Dispose();
        await Assert.ThrowsAsync<BusException>(() => b.Client.Bus.Search(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_agent_can_knock_there()
    {
        Serve();
        var a = Begin(model: new Model(Saved("house.knxproj", "secret")));
        var knock = SessionClient.Knock(_here, "house@there", "Claude", cancel: TestContext.Current.CancellationToken);
        a.Wait(() => a.Client.Questions.Count == 1);
        a.Client.Answer(a.Client.Questions[0], true);
        Assert.Equal("secret", await knock);
    }

    [Theory]
    [InlineData("SixSeven passes sessions on, version 1\n", 1)]
    [InlineData("Hello!\r\n> SixSeven passes sessions on, version 12\r\nmore", 12)]
    [InlineData("SixSeven passes sessions on, version 1", null)]
    [InlineData(".config/SixSeven/sessions/come\n", null)]
    [InlineData("", null)]
    public void The_program_there_says_when_it_is_ready(string said, int? version) => Assert.Equal(version, OtherComputer.Greeting(new MemoryStream(Encoding.ASCII.GetBytes(said))));

    [Theory]
    [InlineData("computer", true), InlineData("anna@computer.local", true), InlineData("ssh://anna@[fe80::1%eth0]:22", true)]
    [InlineData("", false), InlineData("-oProxyCommand=x", false), InlineData("two words", false), InlineData("a;b", false), InlineData("$(x)", false)]
    public void Not_all_can_be_the_name_of_a_computer(string name, bool can)
    {
        Assert.Equal(can, OtherComputer.IsName(name));
        if (!can) Assert.Contains("is not a valid computer name", Assert.Throws<IOException>(() => OtherComputer.Call(name, TestContext.Current.CancellationToken)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Host key verification failed.", "The host key of there is unknown")]
    [InlineData("@ WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED! @\nHost key verification failed.", "The host key of there has changed")]
    [InlineData("anna@there: Permission denied (publickey,password).", "there did not accept the sign-in")]
    // This one takes no password at all.
    [InlineData("anna@there: Permission denied (publickey).", "there did not accept the sign-in")]
    [InlineData("ssh: connect to host there port 22: Connection refused\n", "there refuses ssh connections")]
    // So it is told on Windows.
    [InlineData("banner exchange: Connection to UNKNOWN port -1: Connection refused\r\n", "there refuses ssh connections")]
    [InlineData("ssh: connect to host there port 22: Connection timed out\n", "there does not respond. It is switched off")]
    [InlineData("Connection timed out during banner exchange\nConnection to 10.0.0.1 port 22 timed out\n", "there does not respond. It is switched off")]
    [InlineData("ssh: Could not resolve hostname there: No such host is known. \r\n", "there was not found in the network")]
    [InlineData("kex_exchange_identification: Connection closed by remote host\n", "there cannot be reached: kex_exchange_identification: Connection closed by remote host.")]
    [InlineData("", "there cannot be reached.")]
    public void What_ssh_says_is_explained(string words, string told) => Assert.Contains(told, OtherComputer.Explained(There, words), StringComparison.Ordinal);

    [Fact]
    public void Ssh_asks_nothing_and_does_not_get_the_note_of_a_server()
    {
        Environment.SetEnvironmentVariable(OtherComputer.NoteOfServer, "AAAA");
        try
        {
            var ssh = OtherComputer.Ssh(There, "a command");
            Assert.Contains("BatchMode=yes", ssh.ArgumentList);
            Assert.Equal(["--", There, "a command"], ssh.ArgumentList.TakeLast(3));
            Assert.False(ssh.Environment.ContainsKey(OtherComputer.NoteOfServer));
            Assert.True(ssh.Environment.ContainsKey("PATH"));
        }
        finally { Environment.SetEnvironmentVariable(OtherComputer.NoteOfServer, null); }
    }
}
