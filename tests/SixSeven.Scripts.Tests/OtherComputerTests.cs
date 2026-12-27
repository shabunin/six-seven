using System.Diagnostics;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Binding;
using SixSeven.Sdk.Tests;

namespace SixSeven.Scripts.Tests;

/// <summary>A script and an agent in a session on another computer. Here that is another folder.</summary>
public sealed class OtherComputerTests : IDisposable
{
    private const string Rename = "project.device('1.1.2').name = 'Blind drive'", Name = "project.device('1.1.2').name";

    private readonly Workshop _shop = new();
    private readonly PipeRoad _road;
    /// <summary>The window of the user, on the computer of the session.</summary>
    private readonly SessionClient _anna;

    public OtherComputerTests()
    {
        var there = _shop.Store("there");
        _road = new(there);
        _shop.Serve(there, "house");
        _anna = SessionClient.Begin(there, "house", Core.KnxProject.Open(_shop.Project), "Anna", "window", _ => { });
        // Nobody else goes to another computer in these tests.
        SessionStore.UsualRoad = _road.Call;
    }

    public void Dispose()
    {
        _anna.Dispose();
        _shop.Dispose();
    }

    private async Task Until(Func<bool> isIt)
    {
        for (var time = Stopwatch.StartNew(); ; await Task.Delay(5, TestContext.Current.CancellationToken))
        {
            _anna.Pump();
            if (isIt()) return;
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(15), string.Join(", ", _anna.Others));
        }
    }

    private Task<Agent> Invite(AgentLevel level) => _shop.Agent("--session", "house@there", "--invitation", _anna.Invite(level));
    private static string? NameOf(SessionClient c) => (string?)c.File.Data.Descendants(c.File.Ns + "DeviceInstance").ElementAt(1).Attribute("Name");

    [Fact]
    public async Task An_agent_works_there_as_here()
    {
        await using var agent = await Invite(AgentLevel.ProjectOnly);
        // It comes by itself.
        await Until(() => _anna.Others.Any());
        Assert.Contains("This is the session house@there.", await agent.Do("describe_project"));
        var calls = _road.Calls;
        await agent.Apply(Rename);
        await Until(() => NameOf(_anna) == "Blind drive");
        // It is in the session already, and no tool has to go there once more.
        Assert.Equal(calls, _road.Calls);

        Assert.Contains("house+1@there", await agent.Do("run_script", new { code = "project.device('1.1.2').name = 'Only a try'", mode = "propose", about = "Lights" }));
        await Until(() => _anna.Drafts is [{ State: DraftState.Ready, About: "Lights" }]);
        Assert.Equal("Blind drive", NameOf(_anna));
        Assert.Equal("Only a try", await agent.Look(Name, "house+1@there"));

        // The project is saved there, and a copy of what was in the file before stays there too.
        Assert.Contains("Only the user can choose another file there.", await agent.Fail("save_project", new { file = "other" }));
        var saved = await agent.Do("save_project");
        Assert.StartsWith($"Saved: {_shop.Project} on there", saved);
        Assert.Contains("house.before-", saved);
        Assert.Equal("Blind drive", _shop.Ask("house.knxproj", Name));
        await agent.Do("save_project");
        Assert.Single(Directory.GetFiles(_shop.Folder, "house.before-*"));
    }

    [Fact]
    public async Task An_agent_does_not_go_to_other_computers_by_itself()
    {
        await using var free = await _shop.Agent();
        var calls = _road.Calls;
        Assert.Contains("the user has to start this program with --session house@there", await free.Fail("describe_project", new { project = "house@there" }));
        Assert.Equal(calls, _road.Calls);
        await using var bound = await Invite(AgentLevel.Minimal);
        Assert.Contains("Only the session house@there can be used here.", await bound.Fail("describe_project", new { project = "house@cellar" }));
    }

    [Fact]
    public async Task It_is_said_why_the_computer_cannot_be_reached()
    {
        var invitation = _anna.Invite(AgentLevel.Minimal);
        _road.Trouble = "there does not let you in without a password.";
        await using var agent = await _shop.Agent("--session", "house@there", "--invitation", invitation);
        Assert.Contains(_road.Trouble, await agent.Fail("describe_project"));
        _road.Trouble = null;
        Assert.Contains("1.1.2", await agent.Do("describe_project"));
    }

    [Fact]
    public async Task A_script_runs_there()
    {
        var (code, text, errors) = _shop.Run(_shop.Script("rename.js", Rename), "--session", "house@there", "--apply", "--invitation", _anna.Invite(AgentLevel.ProjectOnly));
        Assert.Equal((0, ""), (code, errors));
        Assert.Contains("Blind drive", text);
        await Until(() => NameOf(_anna) == "Blind drive");
        Assert.StartsWith("Session garage does not exist on there.", Assert.Throws<ScriptMistake>(() => _shop.Run(_shop.Script("rename.js", Rename), "--session", "garage@there", "--apply")).Message);
    }
}
