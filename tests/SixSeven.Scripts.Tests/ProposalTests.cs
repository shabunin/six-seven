using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts.Tests;

/// <summary>An agent at the level Minimal proposes its changes, and a person decides on them in the window.</summary>
public sealed class ProposalTests : IDisposable
{
    private const string Blinds = "Blinds on the first floor", Proposal = "house+1";
    private const string Rename = "project.device('1.1.2').name = 'Blind drive'", Name = "project.device('1.1.2').name";

    private readonly House _house = new();
    public void Dispose() => _house.Dispose();
    private SessionClient Anna => _house.Anna;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Task<Agent> Start() => _house.Invite(AgentLevel.Minimal);
    private static Task<string> Propose(Agent a, string code, string about = Blinds, string mode = "apply") => a.Do("run_script", new { code, about, mode });
    private string? NameSeen(SessionClient? at = null) => (string?)(at ?? Anna).File.Find("P-0001-0_DI-2")!.Attribute("Name");

    /// <summary>The only proposal that waits for Anna, with all that she has to see of it.</summary>
    private async Task<Draft> Waits(string words)
    {
        await _house.Until(() => Anna.Drafts is [{ State: DraftState.Ready } d] && d.Words == words);
        return Anna.Drafts[0];
    }

    [Fact]
    public async Task What_it_changes_waits_for_the_user()
    {
        await using var a = await Start();
        Assert.Contains("You are Claude (Anna). Your level is “Minimal”", await a.Do("describe_project"));
        var before = NameSeen();
        var said = await Propose(a, Rename);
        Assert.Contains("1 change applied", said);
        Assert.Contains($"This is in your proposal {Proposal}, “{Blinds}”, and not in the project itself. The user is told in the window of the program, and decides there.", said);
        var d = await Waits(Blinds);
        Assert.Equal((Blinds, "Claude (Anna)", "Anna", true, true), (d.About, d.By, d.Owner, d.IsProposal, Anna.IsAsked(d)));
        Assert.Equal((before, 0), (NameSeen(), Anna.Steps.Count));

        // It goes on in it without naming it, and sees there what it has done.
        Assert.Equal("Blind drive", await a.Look(Name));
        await Propose(a, "project.device('1.1.1').name = 'Lamp'", "A lamp too");
        Assert.Single(Anna.Drafts);
        await Waits($"{Blinds}; A lamp too");
        var about = await a.Do("describe_project");
        Assert.Contains($"{Proposal}: proposal “{Blinds}”, waits for the user since ", about);
        Assert.Contains(" of yours. What you do in house goes into it.", about);
        Assert.Contains($"This is {Proposal}, the proposal “{Blinds}” of Claude (Anna). Nothing of it is in house itself before the user accepts it.", await a.Do("describe_project", new { project = Proposal }));
        Assert.Contains("The user saves the project, when they have accepted what you propose.", await a.Fail("save_project", new { project = Proposal }));

        // It is over with the answer of the user, and the agent hears of it with whatever it does next.
        Anna.HasTaken(d, "All of it.");
        var news = await a.Hear("News: ");
        Assert.Contains($"Your proposal “{Blinds}” ({Proposal}): Anna has accepted it: All of it.", news);
        Assert.Contains($"The proposal “{Blinds}” is closed. Anna has accepted it: All of it.", await a.Fail("run_script", new { code = Rename, mode = "apply", project = Proposal }));
        // The next one has another number.
        Assert.Contains("house+2", await Propose(a, Rename, "Again"));
    }

    [Fact]
    public async Task It_hears_why_it_was_rejected()
    {
        await using var a = await Start();
        await Propose(a, Rename);
        Anna.ThrowAway(await Waits(Blinds), "Blinds get their names from the electrician.");
        var news = await a.Hear("News: ", () => a.Do("changes"));
        Assert.Contains("Blinds get their names from the electrician.", news);
        Assert.Contains($"Your proposal “{Blinds}” ({Proposal}): Anna", news);
        Assert.NotEqual("Blind drive", await a.Look(Name));
        Assert.DoesNotContain("News", await a.Do("changes"));
    }

    [Fact]
    public async Task It_goes_on_when_a_part_was_accepted()
    {
        await using var a = await Start();
        await Propose(a, Rename);
        Anna.HasTaken(await Waits(Blinds), "1 of 2 changes. Not taken: Device 1.1.1.", false);
        await a.Hear($"News: Your proposal “{Blinds}” ({Proposal}): Anna has accepted it in part, it stays open: 1 of 2 changes. Not taken: Device 1.1.1.");
        await Propose(a, "project.device('1.1.1').name = 'Lamp'", "The lamp in another way");
        await Waits($"{Blinds}; The lamp in another way");
    }

    [Fact]
    public async Task A_script_for_the_project_is_proposed()
    {
        await using var a = await Start();
        // For what cannot be kept no proposal begins.
        Assert.Contains("is not a valid script name", await a.Fail("saved_scripts", new { name = "project:a/b", code = "log(1)" }));
        Assert.Contains("cannot be read", await a.Fail("saved_scripts", new { name = "project:rooms", code = "let = ;" }));
        Assert.Equal(1, _house.Shop.Starts);
        var said = await a.Do("saved_scripts", new { name = "project:rooms", code = "log('Rooms')" });
        Assert.StartsWith("Saved as \"project:rooms\".", said);
        Assert.Contains($"This is in your proposal {Proposal}, “Script rooms”, and not in the project itself.", said);
        var d = await Waits("Add script “rooms”");
        Assert.Equal(("Script rooms", 0), (d.About, ProjectScripts.In(Anna.File).Count));
        // The agent has it there, and goes on.
        Assert.Contains("Rooms", await a.Do("run_script", new { script = "project:rooms" }));
        await a.Do("saved_scripts", new { name = "project:halls", code = "log('Halls')" });
        await Waits("Add script “rooms”; Add script “halls”");
        // The files of the user are no part of the project. A new one is kept at once, also under a name that the project has.
        await a.Do("saved_scripts", new { name = "halls", code = "log(2)" });
        await a.Do("undo");
        await Waits("Add script “rooms”");
        await a.Do("undo");
        await _house.Until(() => Anna.Drafts.Count == 0);
    }

    [Fact]
    public async Task It_takes_its_steps_back_and_withdraws_it()
    {
        await using var a = await Start();
        await Propose(a, Rename);
        await Propose(a, "project.device('1.1.1').name = 'Lamp'", "A lamp too");
        await Waits($"{Blinds}; A lamp too");
        Assert.Equal("Taken back: Script: A lamp too", await a.Do("undo"));
        // Whoever decides reads what is still in it.
        await Waits(Blinds);
        // Nobody has to decide on something that is empty.
        Assert.Equal($"Taken back: Script: {Blinds}. Nothing is left in your proposal “{Blinds}”, so it is withdrawn.", await a.Do("undo"));
        await _house.Until(() => Anna.Drafts.Count == 0);
        await Propose(a, Rename, "Once more");
        Assert.Equal("Your proposal “Once more” is withdrawn.", await a.Do("undo", new { all = true }));
        await _house.Until(() => Anna.Drafts.Count == 0);
        Assert.Contains("You have no proposal here.", await a.Fail("undo", new { all = true }));
        // A script that has changed nothing, or that has failed, makes none.
        var starts = _house.Shop.Starts;
        Assert.DoesNotContain("proposal", await Propose(a, "project.device('1.1.2').name"));
        await a.Fail("run_script", new { code = $"{Rename}; project.device('7.7.7')", mode = "apply" });
        await a.Fail("run_script", new { code = "let = ;", mode = "apply" });
        Assert.Equal(starts, _house.Shop.Starts);
        Anna.Pump();
        Assert.Empty(Anna.Drafts);
    }

    /// <summary>Who may change the project can still ask first. Then the project is there beside it.</summary>
    [Fact]
    public async Task One_with_more_rights_can_propose_too()
    {
        await using var a = await _house.Invite(AgentLevel.ProjectOnly);
        await Propose(a, Rename, mode: "propose");
        await Waits(Blinds);
        Assert.NotEqual("Blind drive", await a.Look(Name));
        Assert.Equal("Blind drive", await a.Look(Name, Proposal));
        await a.Apply("project.device('1.1.1').name = 'Lamp'");
        await _house.Until(() => Anna.Steps.Count == 1);
        Assert.Contains($"{Proposal}: proposal “{Blinds}”", await a.Do("describe_project"));
        // It is saved with the project, and not by itself.
        await a.Do("save_project", new { project = Proposal });
        Assert.NotEqual("Blind drive", _house.Shop.Ask("house.knxproj", Name));
        Assert.Equal("Lamp", _house.Shop.Ask("house.knxproj", "project.device('1.1.1').name"));
    }

    /// <summary>The computer was turned off, or the agent was started again. A proposal waits all the same, and it is still the agent's own.</summary>
    [Fact]
    public async Task It_waits_until_somebody_decides()
    {
        var invitation = Anna.Invite(AgentLevel.Minimal);
        await using (var a = await _house.Enter(invitation)) await Propose(a, Rename);
        await Waits(Blinds);
        _house.Shop.Stop(Proposal);
        var starts = _house.Shop.Starts;
        await using var b = await _house.Enter(invitation);
        Assert.Contains($"{Proposal}: proposal “{Blinds}”, waits for the user since ", await b.Do("describe_project"));
        Assert.Equal("Blind drive", await b.Look(Name));
        Assert.Equal(starts + 1, _house.Shop.Starts);
        await Propose(b, "project.device('1.1.1').name = 'Lamp'", "A lamp too");
        await Waits($"{Blinds}; A lamp too");
        // What was proposed before the restart is not lost when the agent takes back what it has done since.
        Assert.Equal("Taken back: Script: A lamp too", await b.Do("undo"));
        await Propose(b, "project.device('1.1.2').name");
        Anna.HasTaken(await Waits(Blinds), "All of it.");
        await b.Hear("All of it.");
    }

    [Fact]
    public async Task Another_agent_leaves_it_alone()
    {
        await using var a = await Start();
        await using var b = await Start();
        await Propose(a, Rename);
        await Waits(Blinds);
        // The second one has its own, also for the same thing.
        await Propose(b, "project.device('1.1.2').name = 'Awning'", "An awning");
        await _house.Until(() => Anna.Drafts.Count == 2);
        Assert.Equal(["Claude (Anna)", "Claude 2 (Anna)"], Anna.Drafts.Select(d => d.By));
        Assert.Equal("Awning", await b.Look(Name));
        // It can look at the other one, and change nothing there.
        Assert.Equal("Blind drive", await b.Look(Name, Proposal));
        await b.Fail("run_script", new { code = "project.device('1.1.2').name = 'Mine'", mode = "apply", project = Proposal });
        Assert.Equal("Blind drive", await a.Look(Name));
        await b.Fail("undo", new { all = true, project = Proposal });
        await _house.Until(() => Anna.Drafts.Count == 2);
    }

    /// <summary>Anna makes a draft for herself, and the agent may help there.</summary>
    [Fact]
    public async Task It_can_look_at_the_draft_of_a_person()
    {
        await using var a = await Start();
        var draft = Anna.BeginDraft("Lamps");
        Assert.Contains($"{draft.Name}: draft “Lamps”, at work since ", await a.Hear("Lamps", () => a.Do("describe_project")));
        Assert.Contains("This is house+1, the draft “Lamps” of Anna.", await a.Do("describe_project", new { project = draft.Name }));
        Assert.Contains("Draft or proposal house+7 does not exist or is closed.", await a.Fail("describe_project", new { project = "house+7" }));
        Assert.Equal("Only the session house can be used here.", await a.Fail("describe_project", new { project = "other+1" }));
    }

    /// <summary>A script that a person starts on the command line is no person for the session: it has no owner, unless it was invited.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(Right.Draft)]
    [InlineData(Right.Work)]
    public async Task A_script_of_the_command_line_works_the_same_way(Right? right)
    {
        var shop = _house.Shop;
        string[] invited = right is { } r ? ["--invitation", Anna.Invite(new(r, BusRight.None))] : [];
        var (code, text, errors) = await Task.Run(() => shop.Run([shop.Script("name.js", Rename), "--session", "house", "--apply", "--sessions-in", shop.PathOf("sessions"), .. invited]), Cancel);
        Assert.True(code == 0, errors + text);
        Assert.Contains("1 change applied as one undo step.", text);
        if (right == Right.Work) { await _house.Until(() => NameSeen() == "Blind drive"); Assert.Equal("Script (Anna)", Anna.Steps[^1].By); return; }
        Assert.Contains($"The changes are in the proposal {Proposal}. They are applied to the project when the proposal is accepted in the window.", text);
        var d = await Waits("name");
        Assert.Equal((right == null ? "Script (no owner)" : "Script (Anna)", true), (d.By, Anna.IsAsked(d)));
        Assert.NotEqual("Blind drive", NameSeen());
        using var there = SessionClient.Attach(shop.Sessions, d.Name, "Anna", "window", _ => { });
        Assert.Equal("Blind drive", NameSeen(there));
        // One that changes nothing leaves nothing to decide on.
        (code, text, errors) = await Task.Run(() => shop.Run(shop.Script("look.js", "return 5"), "--session", "house", "--apply", "--sessions-in", shop.PathOf("sessions")), Cancel);
        Assert.True(code == 0, errors + text);
        await _house.Until(() => Anna.Drafts.Count == 1);
    }

    [Fact]
    public void Without_a_session_there_are_none() => Assert.Equal("The session garage has ended.", Assert.Throws<ScriptMistake>(() => _house.Shop.Run(_house.Shop.Script("name.js", Rename), "--session", "garage", "--apply", "--sessions-in", _house.Shop.PathOf("sessions"))).Message);
}
