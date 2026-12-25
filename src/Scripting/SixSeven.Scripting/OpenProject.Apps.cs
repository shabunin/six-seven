using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting;

/// <summary>
/// Apps that this one works in as an agent. They run in the window of its owner. Each of them has a place of its own in the
/// session, so what is done there comes here like the steps of somebody else, and counts as done by this one all the same.
/// </summary>
public sealed partial class OpenProject
{
    /// <summary>The last step before this one came. What an app did with the same name before that was not begun here.</summary>
    private long _before = -1;

    /// <summary>The apps that this one has open, or has asked for.</summary>
    public IReadOnlyList<AgentApp> Apps => (_of ?? this)._session is { Me: { } me } s ? [.. s.Apps.Where(a => a.By == me.Name && a.State != AgentAppState.Taken)] : [];
    /// <summary>The number of the one that was used last. When it is not open any more, the session knows why.</summary>
    public int LastApp { get; set; }
    /// <summary>It stands otherwise with an app of the session. It is raised on the thread of the project.</summary>
    public event Action? AppsChanged;

    /// <summary>Wants something of an app. That can take long: a person may have to say yes, and the app may be slow.</summary>
    /// <returns>What has come of it.</returns>
    /// <exception cref="NotAllowedException">It was not done, and why.</exception>
    public async Task<string?> ForApp(AppOrder order)
    {
        var p = _of ?? this;
        return await await p.Do(() =>
        {
            p.Check();
            return (p._session ?? throw new ScriptMistake("Apps run in the program with its windows. A project that is open in none has no apps.")).ForApp(order);
        });
    }

    /// <summary>Waits until all is here that was done in the session before that. After this a script finds what was done in an app.</summary>
    public Task CatchUp() => Do(() =>
    {
        // Without the session there is nothing to wait for. Whatever is done next tells that.
        try { if (!IsOver) _session?.CatchUp(); } catch (IOException) { }
        return true;
    });

    /// <summary>In a proposal: the apps that work in it, also those that the user has taken over.</summary>
    private IReadOnlyList<AgentApp> AppsHere => _of?._session is { } s && Draft is { IsOfAgent: true } d ? [.. s.Apps.Where(a => a.Draft == d.Number)] : [];
    /// <summary>The apps that were known here, and whether the user had taken them over. An app has worked here at some time.</summary>
    private HashSet<(int Number, bool IsTaken)> _apps = [];
    private bool _hadApps;

    /// <summary>When an app in a proposal is closed, or is with the user now, somebody can decide on what was done there.</summary>
    private void HearOfApps() => Post(() =>
    {
        var (before, now) = (_apps, AppsHere.Select(a => (a.Number, a.State == AgentAppState.Taken)).ToHashSet());
        (_apps, _hadApps) = (now, _hadApps || now.Count > 0);
        if (before.IsSubsetOf(now) || IsOver || _session is not { } s || Draft is not { IsOfAgent: true } d || !(_of?.IsOwn(d) ?? false)) return;
        // Whatever is in the way is told with the next thing that is done here.
        try { Propose(s, false); } catch (Exception e) when (e is IOException or NotAllowedException) { }
    });

    /// <summary>Whoever works here goes. When an app is still at work in a proposal, somebody can decide on what it has done so far.</summary>
    public Task Leave() => IsOver || !AppsHere.Any(a => a.State != AgentAppState.Taken) ? Task.CompletedTask : InDraft(s => Propose(s, true));

    /// <summary>Whether this one has done a step, by itself or in an app.</summary>
    private bool IsOwn(SessionStep step) => _session is { } s && (step.Person == s.Number || step.Number > _before && s.Me is { } me && step.By == me.Name);

    /// <summary>The steps of this one that stand, the newest first.</summary>
    private IEnumerable<SessionStep> OwnSteps => _session is { } s ? s.Steps.Reverse().Where(p => IsOwn(p) && p.IsStanding) : [];

    /// <summary>
    /// Takes back the newest step when it was done in an app. The history here does not have it. This is also the way for the steps
    /// before that: after it the newest one in the history is that which has taken the first one back.
    /// </summary>
    /// <returns>Null when the history here can do it.</returns>
    private (string? What, bool IsDone)? UndoOfApp()
    {
        if (_session is not { } s) return null;
        var isWay = _file.History.Undoable is [.., var newest] && _ways.Contains(newest);
        // What has only taken something back is not taken back itself.
        if (OwnSteps.FirstOrDefault() is not { } last) return isWay ? (null, false) : null;
        if (last.Person == s.Number && !isWay) return null;
        var isDone = s.TakeBack([last]);
        if (isDone && _file.History.Undoable is [.., var way]) _ways.Add(way);
        Send();
        return (last.Description, isDone);
    }
    /// <summary>The steps that only took back what was done in an app.</summary>
    private readonly HashSet<HistoryStep> _ways = [];
}
