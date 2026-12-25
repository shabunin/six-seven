using System.IO;
using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Host;
using SixSeven.Sdk.Tests;
using SixSeven.Tui;
using Key = SixSeven.Tui.Key;

namespace SixSeven.Terminal.Tests;

/// <summary>The program itself in a terminal: a session in which agents work, and all that a person decides there.</summary>
public sealed class Agents(Terminal terminal) : InSession(terminal, () => Sample.Open())
{
    private const string Blinds = "Blinds on the first floor";

    // ------------------------------------------------------------ what the tests do

    /// <summary>The name of the first device, as the project of the user has it.</summary>
    private string NameHere => _terminal.Get(() => First(new Model(_frame.Current.Model!.File)).Name ?? "");
    private static Device First(Model m) => m.Project.DefaultInstallation.AllDevices.Of<Device>().First();

    private SessionClient Come(string code, string session = "sample") => SessionClient.Attach(Store, session, "Claude", "agent", _ => { }, pass: code);

    /// <summary>An agent of Anna with this level, and she has read that it is there.</summary>
    private SessionClient Come(AgentLevel level)
    {
        var agent = Come(_terminal.Get(() => _frame.Current.Session!.Invite(level)));
        _terminal.Until($"{Claude} is in the session now");
        _terminal.Do(() => _frame.Current.Notices.CloseAll());
        _terminal.Gone($"{Claude} is in the session now");
        return agent;
    }

    /// <summary>The agent makes a proposal: another name for the first device.</summary>
    private SessionClient Propose(SessionClient agent, string words)
    {
        var there = Come(agent.Pass!, agent.BeginDraft(Blinds).Name);
        First(new(there.File)).Name = "Blind drive";
        there.SetReady(true, words);
        _terminal.Until($"{Claude} proposes: {Blinds}.");
        return there;
    }

    private static void Arrive(SessionClient client, Func<bool> what)
    {
        for (var i = 0; i < 400 && !what(); i++) { Thread.Sleep(10); client.Pump(); }
        Assert.True(what());
    }

    private static string WhyNot(Task asked)
    {
        for (var i = 0; i < 400 && !asked.IsCompleted; i++) Thread.Sleep(10);
        return Assert.IsAssignableFrom<Exception>(asked.Exception?.InnerException).Message;
    }

    private static void IsAllowed(Task asked)
    {
        for (var i = 0; i < 400 && !asked.IsCompleted; i++) Thread.Sleep(10);
        Assert.True(asked.IsCompletedSuccessfully, asked.Exception?.Message);
    }

    private static BusPart Lamp(int number, string what = "the parameters") => new((ushort)(0x1100 + number), false, $"Lamp {number}", what);

    // ------------------------------------------------------------

    [Fact]
    public void AnAgentIsInvitedAndItsLevelIsChanged()
    {
        Menu("Session", "Invite an AI agent");
        var rows = _terminal.Until("How much it may do");
        Assert.Contains(rows, r => r.Contains("(•) Minimal"));
        foreach (var level in new[] { "Project", "Project and bus", "Full" }) Assert.Contains(rows, r => r.Contains($"( ) {level}"));
        _terminal.Click("( ) Project and bus");
        rows = _terminal.Until("(•) Project and bus");
        Assert.Contains(rows, r => r.Contains("Read, and ask before each write"));
        Press("Copy the Line", "Cancel");
        _terminal.Until("The line is copied. Paste it into a terminal, and the agent comes into the session sample.");
        Assert.StartsWith("claude --mcp-config ", _terminal.Screen.Copied);

        var settings = File.ReadAllText(Directory.GetFiles(Path.Combine(Store.Folder, "agents"), "*.json", SearchOption.AllDirectories).Single());
        var code = System.Text.Json.Nodes.JsonNode.Parse(settings)!["mcpServers"]!.AsObject().Single().Value!["args"]!.AsArray().Select(a => (string)a!).SkipWhile(a => a != "--invitation").ElementAt(1);
        using var agent = Come(code);
        rows = _terminal.Until($"{Claude} is in the session now.");
        Assert.Equal((Claude, AgentLevel.ProjectAndBus), (agent.Me!.Name, agent.May));
        // Its mark has its letter and that of its owner.
        Assert.Contains(rows, r => r.Contains($"CA Session sample: {Claude}"));

        // In the panel its level can be changed.
        _terminal.Click("Show");
        _terminal.Until("AI agent");
        var (x, y) = _terminal.Find("   Project and bus");
        _terminal.Click(x + 4, y, MouseButton.Right);
        rows = _terminal.Until("Loads devices without a question");
        Assert.Contains(rows, r => r.Contains("Bus: read, and ask before each write"));
        _terminal.Click("Minimal");
        _terminal.Gone("   Project and bus");
        _terminal.Until("   Minimal");
        Arrive(agent, () => agent.May == AgentLevel.Minimal);
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public void EveryLevelDoesWhatItSays(int which)
    {
        var level = AgentLevel.Usual[which];
        using var agent = Come(level);
        if (level.Project == Right.Work)
        {
            First(new(agent.File)).Name = "Blind drive";
            _terminal.Until($"{Claude}: Change name of device");
        }
        else
        {
            Assert.Throws<NotAllowedException>(() => First(new(agent.File)).Name = "Blind drive");
            using var there = Propose(agent, "One blind.");
            Assert.Equal("", NameHere);
            _terminal.Click("Accept All");
            _terminal.Gone($"{Claude} proposes");
        }
        _terminal.Until(_ => NameHere == "Blind drive", "The name of the device");
        var asked = agent.Bus.Ask(BusDeed.Write, "Blinds up", [new(1, true, "Blind", "On") { Value = [1], IsShort = true }], cancel: TestContext.Current.CancellationToken);
        if (level.Bus == BusRight.None) { Assert.StartsWith("You may not use the bus in this session.", WhyNot(asked)); return; }
        if (level.Bus == BusRight.Ask)
        {
            _terminal.Until($"{Claude} wants to send something on the bus: Blinds up.");
            _terminal.Until("0/0/1 Blind: On");
            Assert.False(asked.IsCompleted);
            _terminal.Click("Allow");
            _terminal.Gone($"{Claude} wants to send something on the bus");
        }
        IsAllowed(asked);
    }

    [Fact]
    public void AQuestionShowsAllThatWouldBeDone()
    {
        const string All = "the whole program with parameters and group addresses";
        using var agent = Come(AgentLevel.ProjectAndBus);
        Task Ask() => agent.Bus.Ask(BusDeed.Load, "Download partial: 4 devices", [Lamp(1), Lamp(2, All), Lamp(3), Lamp(4)], "1.1.2: It is not in the hall any more.", cancel: TestContext.Current.CancellationToken);
        var asked = Ask();
        var rows = _terminal.Until("and 1 more");
        Assert.Contains(rows, r => r.Contains($"1.1.2 Lamp 2: {All}"));
        // Nobody says yes to what they have not seen.
        Assert.DoesNotContain(rows, r => r.Contains(" Allow  "));
        _terminal.Click("Look at It");
        rows = _terminal.Until("An Agent Asks");
        rows = _terminal.Until("If not, why");
        foreach (var n in new[] { 1, 2, 3, 4 }) Assert.Contains(rows, r => r.Contains($"1.1.{n}") && r.Contains($"Lamp {n} "));
        // The warning is there, and nothing of a long text is cut off.
        Assert.Single(rows, r => r.Contains("│  1.1.2: It is not in the hall any more."));
        Assert.Contains(rows, r => r.Contains("addresses  "));
        _terminal.Type("Load 1.1.1 alone first.");
        _terminal.Until("Load 1.1.1 alone first.");
        Press("Do Not Allow", "Decide Later");
        _terminal.Gone("wants to work with real devices");
        Assert.Equal("Anna does not want that: Load 1.1.1 alone first.", WhyNot(asked));

        asked = Ask();
        _terminal.Click("Look at It");
        _terminal.Until("If not, why");
        Press("Allow ", "Allow All Downloads");
        _terminal.Gone("wants to work with real devices");
        IsAllowed(asked);
    }

    [Fact]
    public void AProposalIsAcceptedInPartsOrRejected()
    {
        using var agent = Come(AgentLevel.Minimal);
        using (Propose(agent, "One blind."))
        {
            _terminal.Click("Look at Changes");
            _terminal.Until("Accept a Proposal");
            var rows = _terminal.Until("Then close the proposal");
            Assert.Contains(rows, r => r.Contains($"{Claude} proposes “{Blinds}”."));
            Assert.Contains(rows, r => r.Contains("Device 1.1.1 Blind drive") && r.Contains("Name = Blind drive"));
            Press("Reject…", "Cancel");
            _terminal.Until("Reject the Proposal");
            _terminal.Type("Not that one.");
            _terminal.Until("Not that one.");
            Press("Reject ", "Cancel");
            _terminal.Gone("Reject the Proposal");
            _terminal.Gone($"{Claude} proposes");
            Arrive(agent, () => agent.FormerDrafts.Count == 1);
            Assert.Equal(("Anna has rejected it: Not that one.", ""), (agent.FormerDrafts[0].Words, NameHere));
        }
        using (var there = Come(agent.Pass!, agent.BeginDraft(Blinds).Name))
        {
            var its = new Model(there.File);
            (First(its).Name, its.Project.DefaultInstallation.AllDevices.Of<Device>().Last().Name) = ("Blind drive", "Two blinds");
            there.SetReady(true, "Two blinds.");
            _terminal.Click("Look at Changes");
            _terminal.Until("Accept a Proposal");
            // Without the second one.
            var (x, y) = _terminal.Find("Changed Device 1.1.2");
            _terminal.Click(x - 6, y);
            _terminal.Click("Leave out");
            _terminal.Click("Accept 1 of 2");
            _terminal.Gone("Accept a Proposal");
            Arrive(agent, () => agent.FormerDrafts.Count == 2);
            Assert.StartsWith("Anna has accepted it: 1 of 2 changes.", agent.FormerDrafts.Single(d => d.Words.StartsWith("Anna has accepted", StringComparison.Ordinal)).Words);
            Assert.Equal("Blind drive", NameHere);
            _terminal.Until("Two chan");
        }
    }
}
