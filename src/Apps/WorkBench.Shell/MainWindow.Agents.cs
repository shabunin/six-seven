using System.IO;
using System.Windows;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

// AI agents: how one is invited into the project, and what the user hears when it comes.
public sealed partial class ProjectView
{
    private const string InviteTopic = "invite", AgentTopic = "agent ";

    /// <summary>Why no agent can be invited here; null when one can.</summary>
    private string? NoInvitation => NoProject ?? (OwnDraft != null ? "Invite it into the project itself. It can work in this draft from there"
        : _session is { CanAllow: false } ? "Only somebody who may change the project can invite an agent" : null);

    /// <summary>
    /// Asks what an agent may do, and gives the user the line that starts it. The project goes into a session for that, if it is
    /// not in one yet.
    /// </summary>
    internal void InviteAgent()
    {
        if (NoInvitation is { } no) throw new ValueException(no + ".");
        if (!EndEdit()) return;
        var name = _session?.Name ?? Sessions.NameFor(_model!.File.Name);
        var notes = string.Join(" ", new[]
        {
            $"The agent belongs to you: its name has “({Person})” in it, and only you can give it more rights later.",
            _session == null ? $"The project goes into a session, {name}. Others can come into it too, and it goes on when you close the window." : "",
            _model!.File.Password != null ? "The project has a password. You are asked here whether the agent may come in, and it does not get to see the password." : "",
        }.Where(t => t.Length > 0));
        var window = new InviteWindow(Frame, notes);
        if (window.ShowDialog() == true) Invite(name, window.Level, window.WantsSettings);
    }

    /// <param name="level">How much it may do. That is never more than whoever invites it.</param>
    /// <param name="isForOther">Copies the settings for another program, and not the line for Claude Code.</param>
    internal void Invite(string name, AgentLevel level, bool isForOther)
    {
        if (_session == null) BeginSession(name);
        var s = _session!;
        var settings = AgentProgram.Settings(WaysTo(name, s.Invite(level)));
        var line = AgentProgram.Line(Sessions.Invite(name, settings));
        var text = isForOther ? settings : line;
        Clipboard.SetText(text);
        Log.Write("Session", "INFO", $"An agent was invited into the session {name}, with the level {level.Name}. {level.Text}");
        // It comes by itself. Meanwhile the user is in another program, and the text may have gone from the clipboard.
        Notices.Tell(new(isForOther ? $"The settings are copied. As soon as the other program has them and starts, the agent is in the session {name}."
            : $"The line is copied. Paste it into a terminal, and the agent comes into the session {name}.",
            new NoticeAction("Copy Again", () => { Clipboard.SetText(text); Word.Text = "Copied"; }) { Stays = true }) { Topic = InviteTopic });
    }

    /// <summary>The command line of the program that an agent comes through.</summary>
    /// <param name="code">Its invitation. With that the session knows whose agent it is, also when it is started again.</param>
    private List<string> WaysTo(string session, string code)
    {
        List<string> with = ["mcp", "--session", session, "--invitation", code];
        // Product files are looked for there, and the files of scripts go there.
        if (_model?.File.Path is { } path && Path.GetDirectoryName(Path.GetFullPath(path)) is { } folder) with.AddRange(["--folder", folder]);
        // This window may have been told another folder for its data.
        if (Sessions.Folder != Path.GetFullPath(SessionStore.DefaultFolder)) with.AddRange(["--sessions-in", Sessions.Folder]);
        if (_library.Folder != ProductLibrary.DefaultFolder) with.AddRange(["--catalog", _library.Folder]);
        if (AppContext.GetData("SixSeven.Scripts") is string scripts) with.AddRange(["--scripts", scripts]);
        return with;
    }

    private void CloseAgentNotices()
    {
        _together.Agents = null;
        foreach (var n in Notices.Where(n => n.Topic == InviteTopic || n.Topic?.StartsWith(AgentTopic, StringComparison.Ordinal) == true).ToList()) Notices.Remove(n);
    }

    /// <summary>Tells the user that an agent has come in, and what it may do. Those that were there before this window are no news.</summary>
    private void LookForAgents()
    {
        if (!IsFirst || _session is not { Draft: null, IsConnected: true } s || s.Me == null) return;
        var here = s.Others.Where(p => p is { Ui: "agent", Away: null }).ToList();
        if (_together.Agents is not { } known) { _together.Agents = [.. here.Select(p => p.Number)]; return; }
        foreach (var p in here.Where(p => known.Add(p.Number)))
        {
            Notices.Close(InviteTopic);
            var text = $"{p.Name} is in the session now. {p.May.Text}";
            Log.Write("Session", "INFO", text);
            List<NoticeAction> actions = [new("Show", () => ShowTool(SessionKind)) { Details = "Opens the panel Session" }];
            // Nobody has invited it, so nobody can give it more rights before it has an owner.
            var isOpen = p.Owner == null && s.CanAllow;
            if (isOpen) actions.Insert(0, new("Take It Over", () => Try(() => s.TakeOver(p))) { Details = "It is your agent then, and you can give it more rights in the panel Session" });
            Notices.Tell(new(text, [.. actions]) { Kind = NoticeKind.Good, Topic = $"{AgentTopic}{p.Number}", Time = TimeSpan.FromSeconds(isOpen ? 30 : 12) });
        }
    }
}
