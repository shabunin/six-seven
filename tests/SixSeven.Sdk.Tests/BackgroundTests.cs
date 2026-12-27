using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>An agent comes to a file. It gets the session that has it, or one in the background that opens the file itself.</summary>
public sealed class BackgroundTests : SeveralPeople
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10), Short = TimeSpan.FromMilliseconds(300);

    public BackgroundTests()
    {
        ServeWhenNeeded();
        _store.MostAlone = Short;
    }

    /// <summary>Somebody comes to a session that nobody is in. On a busy computer that takes a moment, and the session must not end before.</summary>
    private Someone First(Func<Someone> come)
    {
        _store.MostAlone = Soon;
        try { return come(); }
        finally { _store.MostAlone = Short; }
    }

    private string Saved(string name = "house.knxproj", string? password = null)
    {
        using var file = Sample.Open().File;
        file.Password = password;
        file.Save(At(name));
        return At(name);
    }

    private static string NameIn(string path) { using var file = KnxProject.Open(path); return new Model(file).Project.DefaultInstallation.AllDevices.Of<Device>().First().Name; }

    [Fact]
    public async Task A_file_gets_a_session_in_the_background()
    {
        var path = Saved();
        Assert.Null(_store.WithFile(path));
        // It is looked at from outside first, and must not end meanwhile.
        var most = _store.MostAlone;
        _store.MostAlone = Soon;
        var name = _store.SessionFor(path, cancel: Cancel);
        Assert.Equal(("house", "Sample", path, false, true, true, 0), _store.Find(name) is { } i ? (i.Name, i.Project, i.Path, i.IsChanged, i.IsRunning, i.IsBackground, i.Waiting) : default);
        Assert.Equal(name, _store.WithFile(path)?.Name);
        // Nobody has invited the agent, so it reads and makes proposals.
        var agent = Enter("Claude", "agent", session: name);
        _store.MostAlone = most;
        Assert.Equal(("Claude (no owner)", AgentLevel.Minimal, path), (agent.Client.Me!.Name, agent.Client.May, agent.Client.FilePath));

        // The user can come at any time, and there is one session for one file.
        List<string> names = [path, Path.Combine(_folder, ".", "sessions", "..", "house.knxproj")];
        try { names.Add(File.CreateSymbolicLink(At("link.knxproj"), path).FullName); }
        // Not everybody has the right to make links there.
        catch (IOException) when (OperatingSystem.IsWindows()) { }
        foreach (var same in names) Assert.Equal(name, _store.SessionFor(same, cancel: Cancel));
        var a = Enter("Anna", session: name);
        a.Wait(() => a.Client.People.Count == 2);
        a.Client.TakeOver(Of(a, agent));
        Give(a, agent, AgentLevel.ProjectOnly);
        agent.Device(0).Name = "Of the agent";
        Same(a, agent);
        agent.Client.SaveThere();
        Assert.Equal("Of the agent", NameIn(path));
        a.Client.Dispose();
        agent.Client.Dispose();
        // All is saved, and nobody is there.
        await Gone();
        Assert.Empty(_store.All());
        Assert.Empty(_store.Left());
    }

    [Fact]
    public async Task One_file_never_gets_two_sessions()
    {
        var path = Saved();
        // It would end again before the last one has asked.
        _store.MostAlone = Soon;
        var all = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => _store.SessionFor(path), Cancel)));
        Assert.Equal(["house"], all.Distinct());
        Assert.Single(_servers);
        // Another file with the same name in another folder is another project.
        Directory.CreateDirectory(At("other"));
        File.Copy(path, Path.Combine(_folder, "other", "house.knxproj"));
        Assert.Equal("house-2", _store.SessionFor(Path.Combine(_folder, "other", "house.knxproj"), cancel: Cancel));
    }

    [Fact]
    public async Task What_is_not_saved_waits_for_a_person()
    {
        var path = Saved();
        var a = First(() => Enter("Anna", session: _store.SessionFor(path, cancel: Cancel)));
        var agent = Invited(a, AgentLevel.ProjectOnly);
        agent.Device(0).Name = "Not saved";
        Same(a, agent);
        a.Client.Dispose();
        // As long as the agent is there it goes on, and the user can join.
        Assert.Equal((true, 1), _store.Left() is [var i] ? (i.IsRunning, i.People.Count) : default);
        agent.Client.Dispose();
        await Gone();
        Assert.Equal((false, true, path), _store.Left() is [var left] ? (left.IsRunning, left.IsChanged, left.Path) : default);

        // Whoever comes to the file comes to what is not saved yet.
        a = First(() => Enter("Anna", session: _store.SessionFor(path, cancel: Cancel)));
        Assert.Equal("house", a.Client.Name);
        Assert.Empty(_store.Left());
        Assert.Equal("Not saved", a.Device(0).Name);
        a.Client.Save(path);
        a.Client.Dispose();
        await Gone();
        Assert.Empty(_store.All());
    }

    [Fact]
    public async Task A_proposal_waits_for_a_person()
    {
        var agent = First(() => Enter("Claude", "agent", session: _store.SessionFor(Saved(), cancel: Cancel)));
        var draft = agent.Client.BeginDraft("Blinds");
        var d = First(() => Into(agent, draft));
        d.Device(0).Name = "Blinds";
        d.Client.SetReady(true, "Done");
        d.Client.Dispose();
        agent.Client.Dispose();
        await Gone("house+1");
        await Gone();
        Assert.Equal((false, false, 1), _store.Left() is [var left] ? (left.IsRunning, left.IsChanged, left.Waiting) : default);

        var a = First(() => Enter("Anna"));
        a.Wait(() => a.Client.Drafts is [{ IsProposal: true }]);
        Assert.True(a.Client.IsAsked(a.Client.Drafts[0]));
        a.Client.ThrowAway(a.Client.Drafts[0], "Not now.");
        a.Client.Dispose();
        await Gone();
        Assert.Empty(_store.All());
        Assert.Empty(_store.Drafts());
    }

    /// <summary>One that a person has begun goes on, whoever has left.</summary>
    [Fact]
    public async Task A_session_of_a_person_does_not_end_by_itself()
    {
        Serve();
        var a = Begin();
        a.Client.Dispose();
        await Task.Delay(400, Cancel);
        Assert.False(_servers[0].End.IsCompleted);
        Assert.Empty(_store.Left());
        Assert.Equal(["house"], _store.All().Select(s => s.Name));
    }

    [Fact]
    public void The_password_comes_from_a_person()
    {
        var path = Saved(password: "attic");
        Assert.False(Assert.Throws<PasswordException>(() => _store.SessionFor(path, cancel: Cancel)).IsWrong);
        Assert.True(Assert.Throws<PasswordException>(() => _store.SessionFor(path, "cellar", Cancel)).IsWrong);
        Assert.Empty(_store.All());
        // It would end again before somebody comes in with the password.
        _store.MostAlone = Soon;
        var name = _store.SessionFor(path, "attic", Cancel);
        Assert.Throws<PasswordException>(() => Enter("Claude", "agent", session: name));
        var agent = Enter("Claude", "agent", password: "attic", session: name);
        var a = Enter("Anna", password: "attic", session: name);
        a.Device(0).Name = "Only for those who know it";
        Same(a, agent);
        // Nothing of it can be read in the files of the session.
        foreach (var file in Directory.EnumerateFiles(_store.Folder).Where(f => Path.GetExtension(f) is ".log" or ".project" or ".session"))
            Assert.DoesNotContain("Only for those", SharedFile.ReadText(file));
    }

    [Fact]
    public void A_file_that_cannot_be_opened_gets_no_session()
    {
        Assert.Contains("does not exist", Assert.Throws<FileNotFoundException>(() => _store.SessionFor(At("nothing.knxproj"), cancel: Cancel)).Message);
        File.WriteAllText(At("house.knxproj"), "This is no project.");
        Assert.ThrowsAny<IOException>(() => _store.SessionFor(At("house.knxproj"), cancel: Cancel));
        Assert.Empty(_store.All());
        // The same process takes the next one.
        Assert.Equal("house", _store.SessionFor(Saved(), cancel: Cancel));
    }

    [Fact]
    public async Task A_new_project_has_no_file_before_it_is_saved()
    {
        byte[] master;
        using (var sample = Sample.Open().File) master = sample.Archive.Read("knx_master.xml")!;
        var name = _store.SessionForNew("New house", master, "ThreeLevel", "MT-5", "MT-0", Cancel);
        Assert.Equal(("new-house", "New house", null, true, true), _store.Find(name) is { } i ? (i.Name, i.Project, i.Path, i.IsChanged, i.IsBackground) : default);
        var a = First(() => Enter("Anna", session: name));
        var agent = Enter("Claude", "agent", a.Client.Invite(AgentLevel.Minimal), session: name);
        Assert.Throws<NotAllowedException>(() => agent.Client.SaveThere(At("new.knxproj")));
        a.Wait(() => a.Client.People.Count == 2);
        Give(a, agent, AgentLevel.ProjectOnly);
        agent.All.Buildings.Add("House", Knx.Ets.Common.Types.Enumerations.BuildingPartType.Building);
        Assert.Contains("has no file yet", Assert.ThrowsAny<IOException>(() => agent.Client.SaveThere()).Message);
        agent.Client.SaveThere(At("new.knxproj"));
        a.Wait(() => a.Client.FilePath == At("new.knxproj"));
        using (var made = KnxProject.Open(At("new.knxproj"))) Assert.Single(new Model(made).Project.DefaultInstallation.Buildings.Of<BuildingPart>());
        foreach (var one in new[] { a, agent }) one.Client.Dispose();
        await Gone(name);
        Assert.Empty(_store.All());
    }

    [Fact]
    public async Task A_window_that_has_the_file_open_begins_the_session()
    {
        var path = Saved();
        var model = new Model(KnxProject.Open(path));
        model.Project.DefaultInstallation.AllDevices.Of<Device>().First().Name = "Not saved in the window";
        var times = 0;
        var offer = _store.Offer(path, async () =>
        {
            times++;
            await Task.Yield();
            Keep(SessionClient.Begin(_store, "from-the-window", model.File, "Anna", "window", _ => { }));
            return "from-the-window";
        })!;
        // Another window with the same file is not asked.
        Assert.Null(_store.Offer(path, () => throw new InvalidOperationException()));
        var name = await Task.Run(() => _store.SessionFor(path), Cancel);
        Assert.Equal(("from-the-window", 1, false), (name, times, _store.Find(name)!.IsBackground));
        var agent = Enter("Claude", "agent", session: name);
        Assert.Equal("Not saved in the window", agent.Device(0).Name);
        Assert.Equal(name, _store.SessionFor(path, cancel: Cancel));
        Assert.Equal(1, times);
        offer.Dispose();

        // It says why it cannot.
        var other = Saved("other.knxproj");
        using (_store.Offer(other, () => throw new IOException("A step is in progress in the project.")))
            Assert.Equal("other.knxproj is open in a window of the program, but a session could not be started: A step is in progress in the project.", Assert.Throws<IOException>(() => _store.SessionFor(other, cancel: Cancel)).Message);
        // The window is closed.
        Assert.Equal("other", _store.SessionFor(other, cancel: Cancel));
    }
}
