using SixSeven.Core.Sessions;

namespace SixSeven.Scripts.Tests;

/// <summary>An agent alone with a folder of projects. Each one that it works in gets a session in the background, and a person can come at any time.</summary>
[Collection("Environment")]
public sealed class BackgroundTests : IDisposable
{
    private const string Rename = "project.device('1.1.2').name = 'Blind drive'", Name = "project.device('1.1.2').name";
    private Workshop _shop = new();
    public void Dispose() => _shop.Dispose();
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task Until(SessionClient at, Func<bool> isIt)
    {
        for (var i = 0; !isIt(); i++) { at.Pump(); Assert.True(i < 1500, string.Join(", ", at.People)); await Task.Delay(10, Cancel); }
    }

    [Fact]
    public async Task A_file_gets_a_session()
    {
        var before = await File.ReadAllBytesAsync(_shop.Project, Cancel);
        await using var a = await _shop.Agent();
        // To list them opens none.
        File.Copy(_shop.Project, _shop.PathOf("garage.knxproj"));
        Assert.Equal("garage.knxproj\nhouse.knxproj", await a.Do("describe_project"));
        Assert.Empty(_shop.Sessions.All());
        Assert.Contains("Say which project is meant: garage.knxproj, house.knxproj.", await a.Fail("run_script", new { code = "1" }));

        var about = await a.Do("describe_project", new { project = "house.knxproj" });
        Assert.Contains("This is the session house. All is saved.\nYou are AI agent (no owner). Your level is “Minimal”", about);
        var s = Assert.Single(_shop.Sessions.All());
        Assert.Equal((true, _shop.Project), (s.IsBackground, s.Path));
        Assert.Equal("house – session of Sample, with AI agent (no owner)\ngarage.knxproj", await a.Do("describe_project"));
        // The file and the session are the same thing now.
        await a.Do("run_script", new { project = "house", code = Rename, mode = "apply", about = "A name" });
        Assert.Equal("Blind drive", await a.Look(Name, "house.knxproj"));
        // Nobody is there who could accept it, so it waits. The agent alone changes neither the project nor its file.
        Assert.Contains("The user saves the project", await a.Fail("save_project", new { project = "house" }));
        Assert.Equal(before, await File.ReadAllBytesAsync(_shop.Project, Cancel));
        Assert.DoesNotContain("Blind drive", _shop.Ask("house.knxproj", Name));

        // Somebody comes, and sees who is there and what waits.
        using var anna = SessionClient.Attach(_shop.Sessions, "house", "Anna", "window", _ => { });
        await Until(anna, () => anna.Others.Any() && anna.Drafts is [{ IsProposal: true }]);
        Assert.Equal(("AI agent (no owner)", true), (anna.Others.Single().Name, anna.IsAsked(anna.Drafts[0])));
        anna.HasTaken(anna.Drafts[0], "All of it.");
        await a.Hear("All of it.", () => a.Do("changes", new { project = "house" }));
    }

    /// <summary>One that is open in a window is the same session, whatever the agent calls it.</summary>
    [Fact]
    public async Task One_that_is_open_already_is_joined()
    {
        _shop.Serve(_shop.Sessions, "summer");
        using var anna = SessionClient.Begin(_shop.Sessions, "summer", Core.KnxProject.Open(_shop.Project), "Anna", "window", _ => { });
        await using var a = await _shop.Agent();
        Assert.Contains("This is the session summer.", await a.Do("describe_project", new { project = "house" }));
        await Until(anna, () => anna.Others.Any());
        Assert.Single(_shop.Sessions.All());
    }

    /// <summary>An agent goes into its session by itself, and nothing waits for that. So its program may end while it is on the way.</summary>
    [Fact]
    public async Task One_that_has_left_does_not_come_in_later()
    {
        var name = _shop.Sessions.SessionFor(_shop.Project, cancel: Cancel);
        _shop.Stop(name);
        // The process of the session has to be started first, and that takes a moment.
        var (onTheWay, isThere) = (new TaskCompletionSource(), false);
        var a = await Agent.Start([.. _shop.Own, "--session", name], (store, which) => { onTheWay.TrySetResult(); Thread.Sleep(300); _shop.Serve(store, which); isThere = true; });
        await onTheWay.Task.WaitAsync(TimeSpan.FromSeconds(15), Cancel);
        await a.DisposeAsync();
        // Nothing goes on behind its back.
        Assert.True(isThere);
        using var anna = SessionClient.Attach(_shop.Sessions, name, "Anna", "window", _ => { });
        Assert.Empty(anna.Others);
    }

    [Theory]
    [InlineData("../house")]
    [InlineData("/etc/house")]
    [InlineData("way/house")]
    public async Task Stays_in_its_folder(string name)
    {
        using var elsewhere = new Workshop();
        var beside = Path.Combine(Path.GetDirectoryName(_shop.Folder)!, $"house-of-tests-{Environment.ProcessId}.knxproj");
        File.Copy(_shop.Project, beside, true);
        try { Directory.CreateSymbolicLink(_shop.PathOf("way"), elsewhere.Folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need a right here."); throw; }
        try
        {
            await using var a = await _shop.Agent();
            Assert.Contains("is not in the folder", await a.Fail("describe_project", new { project = name }));
            Assert.Contains("is not in the folder", await a.Fail("run_script", new { project = name, code = "1" }));
            Assert.Contains("There is no project nothing.", await a.Fail("describe_project", new { project = "nothing" }));
        }
        finally { File.Delete(beside); }
    }

    [Fact]
    public async Task The_password_comes_from_a_person()
    {
        const string password = "attic window";
        _shop.Dispose();
        _shop = new(password);
        await using var a = await _shop.Agent();
        var said = await a.Fail("describe_project");
        Assert.Contains("house.knxproj has a password. The user can open it in the program, and let you in there.", said);
        Assert.Contains("Do not ask them for it.", said);
        Assert.Empty(_shop.Sessions.All());
        try
        {
            Environment.SetEnvironmentVariable("KNX_PROJECT_PASSWORD", "wrong");
            Assert.Contains("The password in KNX_PROJECT_PASSWORD is not that of house.knxproj.", await a.Fail("describe_project"));
            Environment.SetEnvironmentVariable("KNX_PROJECT_PASSWORD", password);
            await a.Do("describe_project");
            await a.Apply(Rename);
            Assert.Equal("Blind drive", await a.Look(Name));
        }
        finally { Environment.SetEnvironmentVariable("KNX_PROJECT_PASSWORD", null); }
        Assert.DoesNotContain(password, string.Concat(a.Told));
    }
}
