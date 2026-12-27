using Knx.Ets.Sdk;
using ModelContextProtocol.Protocol;
using SixSeven.Core.Sessions;
using SixSeven.Sdk.Tests;

namespace SixSeven.Scripts.Tests;

/// <summary>How an agent comes into a session: with an invitation or without one, by itself, and with a password that only its program knows.</summary>
[Collection("Environment")]
public sealed class InvitedTests : IDisposable
{
    private const string Password = "attic window";
    private House _house = new();
    public void Dispose() => _house.Dispose();
    private SessionClient Anna => _house.Anna;
    private void UsePassword() { _house.Dispose(); _house = new(Password); }

    [Theory]
    [InlineData("claude-code", null, "Claude Code")]
    [InlineData("claude-code", "Claude Code (work)", "Claude Code (work)")]
    [InlineData("Cursor", "", "Cursor")]
    [InlineData("mcp-inspector_client", null, "Inspector")]
    [InlineData("mcp", null, null)]
    [InlineData("  ", " ", null)]
    [InlineData("a\nb", null, "Ab")]
    [InlineData("an agent whose name is so long that nobody would read it", null, "An Agent Whose Name Is So Long That Nobo")]
    public void A_name_of_a_program_becomes_one_for_people(string name, string? title, string? shown) => Assert.Equal(shown, AgentServer.NameOf(new() { Name = name, Title = title, Version = "1" }));

    /// <summary>It would build on something that is not there any more.</summary>
    [Fact]
    public async Task An_agent_hears_what_a_damaged_log_has_lost()
    {
        var shop = _house.Shop;
        foreach (var name in new[] { "First", "Second", "Third" }) { new Model(Anna.File).Project.Name = name; Anna.Arrive(TimeSpan.FromSeconds(10)); }
        Anna.Leave(TimeSpan.FromSeconds(10));
        shop.Stop(House.Name);
        SessionDisk.Damage(shop.Sessions, 1);
        shop.Serve(shop.Sessions, House.Name);
        await using var agent = await _house.Enter();
        var said = await agent.Do("describe_project");
        Assert.Contains("First", said);
        Assert.Contains("The log of session house is damaged. Changes after ", said);
        Assert.DoesNotContain("The log of session house is damaged", await agent.Do("describe_project"));
    }

    /// <summary>The others see it before it has done anything, and it has the name of its program and that of its owner.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("2025-06-18")]
    public async Task An_agent_comes_by_itself(string? version)
    {
        await using var one = await _house.Shop.Agent(new() { Name = "claude-code", Version = "1" }, version, ["--session", "house", "--invitation", Anna.Invite(AgentLevel.ProjectOnly)]);
        await _house.Until(() => _house.Others == "Claude Code (Anna)");
        Assert.Equal((true, "Anna", AgentLevel.ProjectOnly), (_house.Of("Claude Code (Anna)").IsAgent, _house.Of("Claude Code (Anna)").Owner, _house.Of("Claude Code (Anna)").Level));
        // There can be more of the same, and one with another name.
        await using var two = await _house.Enter(Anna.Invite(AgentLevel.ProjectOnly), "claude-code");
        await _house.Until(() => _house.Others == "Claude Code (Anna), Claude Code 2 (Anna)");
        await using var three = await _house.Shop.Agent("--session", "house", "--as", "Planner");
        await _house.Until(() => _house.Others == "Claude Code (Anna), Claude Code 2 (Anna), Planner (no owner)");
        // Each does its work under its name.
        await two.Apply("project.device('1.1.2').name = 'Dimmer'");
        await _house.Until(() => Anna.Steps.Count == 1);
        Assert.Equal("Claude Code 2 (Anna)", Anna.Steps[0].By);
        await three.Apply("project.device('1.1.2').name = 'Lamp'");
        await _house.Until(() => Anna.Drafts.Count == 1);
        Assert.Equal("Planner (no owner)", Anna.Drafts[0].By);
    }

    /// <summary>Somebody who has only heard of the session. It can look and propose, until a person makes it theirs.</summary>
    [Fact]
    public async Task One_that_was_not_invited_has_no_owner()
    {
        await using var agent = await _house.Shop.Agent(new Implementation { Name = "claude-code", Version = "1" });
        // It was not sent to a session, so it comes when it begins to work there.
        await agent.Do("products");
        Anna.Pump();
        Assert.Equal("", _house.Others);
        await agent.Do("describe_project", new { project = "house" });
        await _house.Until(() => _house.Others == "Claude Code (no owner)");
        Assert.Contains("This is in your proposal house+1", await agent.Apply("project.device('1.1.2').name = 'Dimmer'"));
        Assert.Contains("has no owner", Assert.Throws<NotAllowedException>(() => Anna.Allow(_house.Of("Claude Code (no owner)"), AgentLevel.ProjectOnly)).Message);

        Anna.TakeOver(_house.Of("Claude Code (no owner)"));
        await _house.Until(() => _house.Others == "Claude Code (Anna)");
        Assert.Contains("Your owner is now Anna, your name is Claude Code (Anna).", await agent.Hear("News: "));
        // That gives it no more rights by itself.
        Assert.Contains("Your level is “Minimal”", await agent.Do("describe_project"));
        await _house.Give("Claude Code (Anna)", AgentLevel.ProjectOnly);
        await agent.Hear("Your level is “Project”");
        await agent.Apply("project.device('1.1.1').name = 'Lamp'");
        await _house.Until(() => Anna.Steps.Count == 1);
        // What it had proposed before is still its own.
        await _house.Until(() => Anna.Drafts is [{ By: "Claude Code (Anna)" }]);
        Assert.Contains("house+1: proposal", await agent.Do("describe_project"));
    }

    [Fact]
    public async Task A_restarted_agent_gets_its_old_level_back()
    {
        var invitation = Anna.Invite(AgentLevel.Full);
        await using (var agent = await _house.Enter(invitation))
        {
            Assert.Contains("Your level is “Full”", await agent.Do("describe_project"));
            await _house.Give("Claude (Anna)", AgentLevel.ProjectOnly);
            await agent.Hear("Your level is “Project”");
        }
        await _house.Until(() => _house.Others == "");
        _house.Shop.Stop(House.Name);
        _house.Shop.Serve(_house.Shop.Sessions, House.Name);
        await using var again = await _house.Enter(invitation);
        Assert.Contains("You are Claude (Anna). Your level is “Project”", await again.Do("describe_project"));
        // Whoever makes up an invitation has none.
        await using var other = await _house.Enter("AAAA-BBBB");
        Assert.Contains("You are Claude (no owner). Your level is “Minimal”", await other.Do("describe_project"));
    }

    // ------------------------------------------------------------ with a password

    [Fact]
    public async Task Somebody_lets_an_agent_in_when_the_project_has_a_password()
    {
        UsePassword();
        await using var agent = await _house.Enter(Anna.Invite(AgentLevel.ProjectOnly));
        var q = await _house.Question();
        Assert.Equal((true, 0, "Claude (Anna)", "join the session"), (q.IsAtDoor, q.Person, q.By, q.What));
        Assert.Equal("", _house.Others);
        // Until somebody has answered, the agent can tell its user why it cannot begin.
        agent.Projects.Patience = TimeSpan.FromMilliseconds(100);
        Assert.Contains("The user is asked in the window of the program whether you may come in, and has not answered yet.", await agent.Fail("describe_project"));
        Assert.Equal(q.Id, (await _house.Question()).Id);

        Anna.Answer(q, true);
        await _house.Until(() => _house.Others == "Claude (Anna)" && Anna.Questions.Count == 0);
        agent.Projects.Patience = TimeSpan.FromSeconds(20);
        await agent.Apply("project.device('1.1.2').name = 'Dimmer'");
        await _house.Until(() => Anna.Steps.Count == 1);
        // Nobody is asked for a proposal in the same project.
        await agent.Do("run_script", new { code = "project.device('1.1.1').name = 'Lamp'", mode = "propose" });
        Assert.Equal("Lamp", await agent.Look("project.device('1.1.1').name", "house+1"));
        Anna.Pump();
        Assert.Empty(Anna.Questions);
        // The password is for the program alone.
        Assert.DoesNotContain(Password, string.Concat(agent.Told));
    }

    [Fact]
    public async Task Somebody_does_not_let_an_agent_in()
    {
        UsePassword();
        var agent = await _house.Enter(Anna.Invite(AgentLevel.ProjectOnly));
        await _house.Answer("", false);
        // It is asked anew when the agent tries it again, and then it stays with the answer.
        var asked = agent.Fail("describe_project");
        await _house.Answer("", false, words: "Come back tomorrow.");
        Assert.Contains("Come back tomorrow.", await asked);
        Assert.Equal("", _house.Others);
        // Nobody has to answer an agent that has gone.
        asked = agent.Fail("describe_project");
        await _house.Question();
        await agent.DisposeAsync();
        await _house.Until(() => Anna.Questions.Count == 0);
        try { await asked; } catch (Exception e) when (e is not Xunit.Sdk.XunitException) { }
    }

    [Fact]
    public async Task Without_somebody_at_a_window_the_password_has_to_be_given()
    {
        UsePassword();
        var invitation = Anna.Invite(AgentLevel.ProjectOnly);
        Anna.Dispose();
        await using var agent = await _house.Enter(invitation);
        // The question waits for whoever comes to a window.
        agent.Projects.Patience = TimeSpan.FromMilliseconds(100);
        Assert.Contains("has not answered yet. Tell them, and try it again when they have answered.", await agent.Fail("describe_project"));
        try
        {
            Environment.SetEnvironmentVariable("KNX_PROJECT_PASSWORD", Password);
            await agent.Do("describe_project");
        }
        finally { Environment.SetEnvironmentVariable("KNX_PROJECT_PASSWORD", null); }
        Assert.DoesNotContain(Password, string.Concat(agent.Told));
    }
}
