namespace SixSeven.Core.Sessions;

/// <summary>How far a draft is.</summary>
public enum DraftState
{
    /// <summary>It is worked on.</summary>
    Open,
    /// <summary>Whoever has made it says that it can be looked at.</summary>
    Ready,
    /// <summary>What was wanted of it is in the project now.</summary>
    Taken,
    /// <summary>It was thrown away.</summary>
    Gone,
}

/// <summary>
/// A copy of the project of a session, for somebody who works on something without changing the project itself. It is a
/// session too, with a log and with people in it, but it has no file and no bus. In the end somebody looks at what is
/// different, and takes over what is wanted.
/// </summary>
/// <param name="Number">Which of all drafts of the session it is. No other one gets that number later.</param>
/// <param name="Session">The session that it belongs to.</param>
/// <param name="Begun">When that one was begun, for another one may have its name later.</param>
/// <param name="Person">The number of who has begun it, their name there, and what they work with.</param>
/// <param name="About">What it is for.</param>
public sealed record Draft(int Number, string Session, long Begun, int Person, string By, string Ui, string About, DateTime Started)
{
    /// <summary>Whose it is: the person who has begun it, or whose agent has. Null when that was an agent without an owner.</summary>
    public string? Owner { get; init; }
    /// <summary>Which agent of the session has begun it. That stays when its program is started again. 0 when it was a person.</summary>
    public int Agent { get; init; }
    public DraftState State { get; init; }
    /// <summary>Since when that is so.</summary>
    public DateTime Since { get; init; } = Started;
    /// <summary>What whoever has made it says of it, and when it is over what has become of it.</summary>
    public string Words { get; init; } = "";
    /// <summary>What it is called as a session.</summary>
    public string Name => SessionStore.NameOfDraft(Session, Number);
    /// <summary>The same draft as somebody on another computer sees it.</summary>
    /// <param name="computer">The one that its session is on from there. Null when they are on the same.</param>
    internal Draft On(string? computer) => this with { Session = SessionStore.NameOn(computer, SessionStore.NameThere(Session)) };
    public bool IsOver => State is DraftState.Taken or DraftState.Gone;
    /// <summary>It was begun by a program and not by a person. So it is a proposal: somebody accepts it, or parts of it, or rejects it.</summary>
    public bool IsOfAgent => Sessions.Person.IsAgentAt(Ui);
    /// <summary>An agent waits for somebody to decide on it.</summary>
    public bool IsProposal => IsOfAgent && State == DraftState.Ready;
}

/// <summary>A draft as it was when it was looked at, beside the project that it was made of. Both are copies, and belong to whoever has asked for them.</summary>
/// <param name="Before">The project as it was when the draft was begun.</param>
/// <param name="Steps">How many steps were done in the draft. When there are more later, it is not the same any more.</param>
public sealed record DraftCopy(Draft Draft, KnxProject Before, KnxProject Now, long Steps) : IDisposable
{
    /// <summary>The draft as it was after some of its steps, for each number of them that was asked for.</summary>
    public IReadOnlyList<KnxProject> Then { get; init; } = [];
    public void Dispose() { Before.Dispose(); Now.Dispose(); foreach (var p in Then) p.Dispose(); }
}

/// <summary>As long as this is there, nothing is done in a draft. What somebody does there meanwhile waits.</summary>
public sealed class DraftHold : IDisposable
{
    private Action? _end;
    internal DraftHold(long steps, Action end) => (Steps, _end) = (steps, end);
    /// <summary>How many steps were done in the draft.</summary>
    public long Steps { get; }
    public void Dispose() { _end?.Invoke(); _end = null; }
}
