using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using SixSeven.Core.Sessions;

namespace SixSeven.Host.Tests;

// An AI agent is invited into the project, and the user hears when it comes.
public sealed partial class WindowTests
{
    private const string InviteItem = "_Invite an AI agent…";

    /// <summary>What the panel and the notices call an agent of Anna.</summary>
    private const string Claude = "Claude (Anna)";

    /// <summary>An agent of Anna comes as its program does it, and she has read that.</summary>
    private SessionClient Come(string name = "Claude", AgentLevel? level = null)
    {
        var agent = Join("sample", name, "agent", _window.Session!.Invite(level ?? AgentLevel.Minimal));
        Until(() => NoticesNow.Any(n => n.StartsWith($"Good: {name} (Anna) joined the session", StringComparison.Ordinal)));
        _window.Notices.CloseAll();
        return agent;
    }

    private string[] Actions => [.. _window.Notices[0].Actions.Select(a => a.Name)];

    /// <summary>What an invitation says to the program for agents.</summary>
    private static string[] Arguments(string settings)
    {
        var knx = JsonDocument.Parse(settings).RootElement.GetProperty("mcpServers").GetProperty("knx");
        Assert.StartsWith("SixSeven.Scripts", Path.GetFileName(knx.GetProperty("command").GetString()));
        return [.. knx.GetProperty("args").EnumerateArray().Select(a => a.GetString()!)];
    }

    /// <summary>The window is without a session, and one can begin.</summary>
    private void BeforeSession(Action test) => With(() =>
    {
        _window.StartSession = Serve;
        _window.Person = "Anna";
        try { test(); }
        finally { _server?.Dispose(); }
    });

    [Fact]
    public void An_agent_is_invited_and_the_session_begins_by_itself() => BeforeSession(() =>
    {
        var path = Save("house.knxproj");
        Assert.True(_window.Open(path));
        Settle();
        InWindow<InviteWindow>(() => Menu("Session", InviteItem), w =>
        {
            // The careful choice comes first.
            Assert.Equal((AgentLevel.Minimal, true), (w.Level, w.Minimal.IsChecked));
            Assert.Contains("The session sample is started for the project.", w.About.Text);
            Assert.Contains("Only the owner can extend its rights.", w.About.Text);
            Assert.Contains("Changes are proposals that require approval. No access to the bus.", Text);
            Click(w.ProjectAndBus);
            Assert.Equal((AgentLevel.ProjectAndBus, 2, 1), (w.Level, w.InProject.SelectedIndex, w.OnBus.SelectedIndex));
            Click(w.Full);
            Assert.Equal((AgentLevel.Full, 2, 2), (w.Level, w.InProject.SelectedIndex, w.OnBus.SelectedIndex));
            // The project and the bus can be set apart from each other. Then it is none of the four.
            w.InProject.SelectedIndex = 1;
            Settle();
            Assert.Equal("Proposals and full bus", w.Level.Name);
            Assert.DoesNotContain(new[] { w.Minimal, w.ProjectOnly, w.ProjectAndBus, w.Full }, b => b.IsChecked == true);
            Click(w.Minimal);
            Assert.Equal((AgentLevel.Minimal, 1, 0), (w.Level, w.InProject.SelectedIndex, w.OnBus.SelectedIndex));
            Assert.Null(_window.Session);
            Click(w.CopyLine);
        });
        Settle();
        Assert.Equal("sample", _window.Session?.Name);
        var line = Clipboard.GetText();
        string Kept(int n) => Path.Combine(_window.Sessions.Folder, "agents", "sample", $"{n}.json");
        Assert.Equal($"claude --mcp-config {AgentProgram.Quoted(Kept(1))}", line);
        var with = Arguments(File.ReadAllText(Kept(1)));
        var code = with[4];
        Assert.Equal(["mcp", "--session", "sample", "--invitation", code, "--folder", Path.GetDirectoryName(path)!, "--sessions-in", _window.Sessions.Folder], with[..9]);
        Assert.Equal(["News: Command copied. Run it in a terminal to add the agent to session sample."], NoticesNow);
        // Whoever has the code is this agent, so it stands nowhere else.
        Assert.DoesNotContain(Logged, l => l.Contains(code, StringComparison.Ordinal));
        Clipboard.SetText("something else");
        Answer("Copy Again");
        Assert.Equal(line, Clipboard.GetText());

        using (var agent = Join("sample", "Claude Code", "agent", code))
        {
            Until(() => NoticesNow is ["Good: Claude Code (Anna) joined the session. Reads the project. Changes are proposals that require approval. No access to the bus."]);
            Assert.Equal(("Claude Code (Anna)", AgentLevel.Minimal), (agent.Me!.Name, agent.May));
            Answer("Show");
            var view = _window.WorkPanels.Single(p => p.Session != null).Session!;
            Assert.Contains("Claude Code (Anna), AI agent, Minimal", Folk(view));
            // Another one gets the same choice again, and an invitation of its own.
            InWindow<InviteWindow>(() => Menu("Session", InviteItem), w =>
            {
                Assert.Equal(AgentLevel.Minimal, w.Level);
                Assert.DoesNotContain("is started for the project", w.About.Text);
                Click(w.ProjectOnly);
                Click(w.CopyLine);
            });
            var next = Arguments(File.ReadAllText(Kept(2)))[4];
            Assert.NotEqual(code, next);
            using var second = Join("sample", "Claude Code", "agent", next);
            Until(() => Folk(view).Contains("Claude Code 2 (Anna), AI agent, Project"));
            Assert.DoesNotContain(NoticesNow, n => n.StartsWith("News: Command copied", StringComparison.Ordinal));
        }
        // What was written down for agents goes with the session.
        Answer(true, () => Menu("Session", "_End the session…"));
        Assert.Null(_window.Session);
        Assert.False(File.Exists(Kept(1)) || File.Exists(Kept(2)));
        Assert.Empty(NoticesNow);
    });

    [Fact]
    public void Who_does_not_go_on_with_an_invitation_has_no_session() => BeforeSession(() =>
    {
        Open();
        Menu("View", "_Session");
        var view = _window.WorkPanels.Single(p => p.Session != null).Session!;
        InWindow<InviteWindow>(() => Click(view.InviteFirst), w => Click(w.CancelButton));
        Assert.Null(_window.Session);
        Assert.Empty(_window.Sessions.All());
        // For another program there are settings instead of a line.
        InWindow<InviteWindow>(() => Click(view.InviteFirst), w => { Click(w.Full); Click(w.CopySettings); });
        Assert.Equal("sample", _window.Session?.Name);
        Assert.Equal(["mcp", "--session", "sample", "--invitation"], Arguments(Clipboard.GetText())[..4]);
        Assert.StartsWith("News: Settings copied.", Assert.Single(NoticesNow));
        Assert.True(view.InviteButton.IsVisible && view.InviteButton.IsEnabled);
        using var agent = Join("sample", "Codex", "agent", Arguments(Clipboard.GetText())[4]);
        Until(() => Folk(view).Contains("Codex (Anna), AI agent, Full"));
    });

    [Fact]
    public void An_agent_without_an_invitation_has_no_owner_until_somebody_takes_it_over() => InSession((m, other) =>
    {
        using var agent = Join("sample", "Claude", "agent");
        Until(() => NoticesNow is ["Good: Claude (no owner) joined the session. Reads the project. Changes are proposals that require approval. No access to the bus."]);
        Assert.Equal(["Take Ownership", "Show"], Actions);
        var view = SessionPanel();
        // It can be held to less, and nobody can give it more before it belongs to somebody.
        Assert.Equal(["Take ownership", "✓ Minimal", "(Project)", "(Project and bus)", "(Full)", "Project: read-only", "✓ Project: proposals only", "(Project: edit and save)",
            "✓ Bus: no access", "(Bus: read, write with confirmation)", "(Bus: read and write without confirmation)", "(Download without confirmation)"], MenuOf(view, "Claude (no owner)")[3..]);
        Assert.Equal("Claude (no owner) has no owner and is limited to proposals. Take ownership first.",
            Refused(() => _window.Session!.WantAnyway(_window.Session.People.Single(p => p.IsAgent), AgentLevel.Full, false)));
        view.Folk.ContextMenu.IsOpen = false;
        Answer("Take Ownership");
        Until(() => Folk(view).Contains("Claude (Anna), AI agent, Minimal"));
        Assert.Empty(NoticesNow);
        MenuOf(view, Claude);
        Pick(view, "Project");
        Arrive(agent, () => agent.May == AgentLevel.ProjectOnly);
        Assert.Equal(Claude, agent.Me!.Name);
        // A script from the command line comes and goes, and is no news. Neither is a person.
        using (Join("sample", "Script", "script")) using (Join("sample", "Carla", "window")) Settle();
        Assert.Empty(NoticesNow);
        // Who only looks has nobody to invite, and takes nobody over.
        using var next = Join("sample", "Codex", "agent");
        Arrive(other, () => other.People.Any(p => p.Name == "Anna"));
        other.Allow(other.People.Single(p => p.Name == "Anna"), Right.Look);
        Until(() => _window.Session!.Right == Right.Look);
        Assert.Equal("(Take ownership)", MenuOf(view, "Codex (no owner)")[3]);
        view.Folk.ContextMenu.IsOpen = false;
        _window.Notices.CloseAll();
        _window.SessionMenu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, _window.SessionMenu));
        Assert.False(Item(_window.SessionMenu, InviteItem[1..]).IsEnabled);
        Assert.False(view.InviteButton.IsEnabled);
    });

    [Fact]
    public void Agents_who_were_there_before_the_window_are_no_news() => InSession((m, other) =>
    {
        using var agent = Come();
        Menu("Session", "_Detach");
        Assert.Null(_window.Session);
        _window.Attach("sample");
        Until(() => _window.Session!.Others.Count() == 2);
        Assert.Empty(NoticesNow);
        using var second = Join("sample", "Codex", "agent");
        Until(() => NoticesNow is [{ } one] && one.StartsWith("Good: Codex (no owner) joined the session.", StringComparison.Ordinal));
    });

    [Fact]
    public void An_agent_is_let_in_when_the_project_has_a_password() => InSession((m, other) =>
    {
        _window.Model!.File.Password = "attic";
        Arrive(other, () => other.File.Password == "attic");
        // The dialog says beforehand how that goes.
        InWindow<InviteWindow>(() => Menu("Session", InviteItem), w => { Assert.Contains("The access of the agent has to be allowed here.", w.About.Text); Press(27); });
        var asked = SessionClient.Knock(_window.Sessions, "sample", "Claude Code");
        Until(() => NoticesNow is ["Warning: Claude Code (no owner) requests permission to join the session. Its program requires the project password. The password is not disclosed to the agent."]);
        Answer("Deny");
        Until(() => asked.IsFaulted);
        Assert.Equal("Anna does not want that now.", asked.Exception!.InnerException!.Message);
        Until(() => NoticesNow.Length == 0);

        // The program of one that was invited has the name of its owner, and that one is asked.
        asked = SessionClient.Knock(_window.Sessions, "sample", "Claude Code", other.Invite(AgentLevel.Minimal));
        Until(() => NoticesNow is ["News: Claude Code (Boris) requests permission to join the session. Boris is in the session and decides on Claude Code (Boris)."]);
        Assert.Empty(Actions);
        Arrive(other, () => other.Questions.Count == 1);
        other.Answer(other.Questions[0], false);
        Until(() => asked.IsFaulted && NoticesNow.Length == 0);

        asked = SessionClient.Knock(_window.Sessions, "sample", "Claude Code", _window.Session!.Invite(AgentLevel.Minimal));
        Until(() => NoticesNow.Length == 1);
        Answer("Allow");
        Until(() => asked.IsCompletedSuccessfully);
        Assert.Equal("attic", asked.Result);
        Until(() => NoticesNow.Length == 0);
    });
}
