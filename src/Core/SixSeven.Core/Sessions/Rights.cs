using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>
/// What somebody may do in a session with the project. That is there against mistakes, and is no lock: all who can reach a
/// session are the same user of the computer.
/// </summary>
public enum Right
{
    /// <summary>Only look at the project, and listen to the bus.</summary>
    Look,
    /// <summary>Not change the project itself, but make drafts of it.</summary>
    Draft,
    /// <summary>Change the project.</summary>
    Work,
}

/// <summary>What an agent may do on the bus of a session. For people that follows from what they may do with the project.</summary>
public enum BusRight : byte
{
    /// <summary>Nothing. It does not even hear what goes over the bus.</summary>
    None,
    /// <summary>It listens and asks devices. A person is asked before it sends a value, changes a device or changes the connection.</summary>
    Ask,
    /// <summary>All of that without a question.</summary>
    Free,
}

/// <summary>How much an agent may do: with the project, and on the bus. Both can be set apart from each other.</summary>
public readonly record struct AgentLevel(Right Project, BusRight Bus)
{
    /// <summary>It reads, and each change is a proposal that a person has to accept. This is what every agent begins with.</summary>
    public static AgentLevel Minimal => new(Right.Draft, BusRight.None);
    /// <summary>It changes and saves the project without a question.</summary>
    public static AgentLevel ProjectOnly => new(Right.Work, BusRight.None);
    /// <summary>The same, and it reads from the bus. It asks before it writes anything there.</summary>
    public static AgentLevel ProjectAndBus => new(Right.Work, BusRight.Ask);
    /// <summary>It is not asked anything.</summary>
    public static AgentLevel Full => new(Right.Work, BusRight.Free);
    /// <summary>Those that have a name, the smallest one first.</summary>
    public static IReadOnlyList<AgentLevel> Usual { get; } = [Minimal, ProjectOnly, ProjectAndBus, Full];

    /// <summary>The most that the agent of somebody can have who may do that.</summary>
    internal static AgentLevel Of(Right owner) => new(owner, owner == Right.Look ? BusRight.None : BusRight.Free);

    /// <summary>What both allow.</summary>
    public AgentLevel AtMost(AgentLevel other) => new((Right)Math.Min((int)Project, (int)other.Project), (BusRight)Math.Min((byte)Bus, (byte)other.Bus));
    /// <summary>What one of both allows.</summary>
    internal AgentLevel AtLeast(AgentLevel other) => new((Right)Math.Max((int)Project, (int)other.Project), (BusRight)Math.Max((byte)Bus, (byte)other.Bus));
    /// <summary>Whether it allows nothing that the other one does not allow.</summary>
    public bool IsWithin(AgentLevel other) => Project <= other.Project && Bus <= other.Bus;
    internal bool IsKnown => Enum.IsDefined(Project) && Enum.IsDefined(Bus);

    /// <summary>What it is called.</summary>
    public string Name => this switch
    {
        (Right.Draft, BusRight.None) => "Minimal",
        (Right.Work, BusRight.None) => "Project",
        (Right.Work, BusRight.Ask) => "Project and bus",
        (Right.Work, BusRight.Free) => "Full",
        (Right.Draft, BusRight.Ask) => "Proposals and bus",
        (Right.Draft, BusRight.Free) => "Proposals and full bus",
        (Right.Look, BusRight.Ask) => "Read-only and bus",
        (Right.Look, BusRight.Free) => "Read-only and full bus",
        _ => "Read-only",
    };

    /// <summary>What it means, in two sentences.</summary>
    public string Text => $"{Project switch
    {
        Right.Look => "Reads the project. No changes.",
        Right.Draft => "Reads the project. Changes are proposals that require approval.",
        _ => "Changes and saves the project without confirmation.",
    }} {Bus switch
    {
        BusRight.None => "No access to the bus.",
        BusRight.Ask => "Reads from the bus. Writing and downloads require confirmation.",
        _ => "Reads, writes and downloads on the bus without confirmation.",
    }}";
}

/// <summary>Something was refused because of the right of the one who wanted it.</summary>
public sealed class NotAllowedException(string why) : ValueException(why);

internal static class Rights
{
    public const string NoBus = "You may not use the bus in this session.";

    /// <summary>What an agent says when it wants to change the connection. The session compares it with what is done then.</summary>
    public static string Connecting(BusWay way) => $"connect the session to the bus through {way.Name}{(way.Host.Length > 0 && !way.Name.Contains(way.Host, StringComparison.Ordinal) ? $" ({way.Host})" : "")}";
    public const string Disconnecting = "end the connection of the session to the bus";

    /// <summary>Why a person may not do something on the bus. Null when they may.</summary>
    /// <param name="isDraft">It is in a draft, where nobody can.</param>
    public static string? OnBus(Right right, BusDeed deed, bool isDraft) => right switch
    {
        _ when isDraft => "A draft has no connection to the bus.",
        Right.Look => "Read-only access to this session: only listening to the bus is possible.",
        // What is loaded is noted in the project.
        Right.Draft when deed is BusDeed.Load or BusDeed.Reset or BusDeed.App => "Drafts only: loading and restarting devices requires full access to the project.",
        _ => null,
    };

    /// <summary>
    /// Whether somebody is the one who decides what an agent asks or proposes. That is its owner. When the owner is not there, or
    /// may not change the project themselves, it is everybody who may.
    /// </summary>
    /// <param name="owner">Null when the agent has none.</param>
    /// <param name="all">All who are in the session now.</param>
    public static bool Decides(Person who, string? owner, IEnumerable<Person> all) => IsWorking(who) && (who.Own == owner || owner == null || !all.Any(p => p.Own == owner && IsWorking(p)));

    /// <summary>Why somebody cannot decide on something of an agent. Null when they can.</summary>
    /// <param name="what">What it is about: the agent, or something that it wants.</param>
    public static string? WhyNotDecide(Person who, string? owner, IReadOnlyCollection<Person> all, string what) => who.IsAgent ? "An agent cannot decide this. A person does that in the window."
        : who.Right != Right.Work ? "This decision requires full access to the project."
        : Decides(who, owner, all) ? null : $"{owner} is in the session and decides on {what}.";

    /// <summary>
    /// Why somebody cannot answer a question of an agent. Null when they can. An app is foreign code and runs in a window of the
    /// agent's owner. So nobody else can say that it may.
    /// </summary>
    public static string? WhyNotDecide(Person who, SessionQuestion q, IReadOnlyCollection<Person> all) => q.App == null ? WhyNotDecide(who, q.Owner, all, q.By)
        : who.IsAgent ? "An agent cannot decide this. A person does that in the window."
        : who.Own == q.Owner ? null : $"The app runs in the window of {q.Owner}. Only {q.Owner} can decide.";

    /// <summary>Why somebody cannot give an agent of theirs a level. Null when they can. The smallest one can always be given.</summary>
    public static string? WhyNotGive(Right owner, AgentLevel level) => !level.IsKnown ? "There is no such level."
        : level == AgentLevel.Minimal || level.IsWithin(AgentLevel.Of(owner)) ? null : "An agent cannot have more rights than you have in this session.";

    /// <summary>Why somebody cannot say of another one that they may do that. Null when they can.</summary>
    /// <param name="level">For a person only what it says of the project counts.</param>
    public static string? WhyNotAllow(Person by, Person who, AgentLevel level, bool loadsFreely)
    {
        if (!level.IsKnown) return "There is no such level.";
        if (by.IsAgent) return "An agent cannot say what others may do. A person does that in the window.";
        // So there is always somebody left who may change it.
        if (by.Number == who.Number) return "Your own access can only be changed by another member of the session.";
        const string NotWorking = "Changing the access of members requires full access to the project.";
        if (!who.IsAgent) return by.Right != Right.Work ? NotWorking : null;
        var isMore = !level.IsWithin(who.Level) || loadsFreely && !who.LoadsFreely && who.Level.Bus != BusRight.Free;
        if (who.Owner == null) return isMore ? $"{who.Name} has no owner and is limited to proposals. Take ownership first." : by.Right != Right.Work ? NotWorking : null;
        if (by.Own == who.Owner) return isMore ? WhyNotGive(by.Right, level) : null;
        return by.Right != Right.Work ? NotWorking : isMore ? $"Only {who.Owner} can extend the rights of {who.Name}. You can reduce them." : null;
    }

    /// <summary>A person who is there and may change the project.</summary>
    private static bool IsWorking(Person p) => p is { IsAgent: false, Right: Right.Work, Away: null };
}

/// <summary>What an agent wants to do on the bus, and a person has to say whether it may. Or it wants to come in.</summary>
/// <param name="Person">The number of the agent.</param>
/// <param name="By">The name of the agent, with that of its owner.</param>
/// <param name="What">What it wants to do, in a few words.</param>
/// <param name="Note">What else there is to know for whoever decides it.</param>
public sealed record SessionQuestion(int Id, int Person, string By, BusDeed Deed, string What, string? Note = null)
{
    /// <summary>
    /// It is not in the session yet, and has nobody's number. The project has a password, and its program needs that. Who says
    /// yes gives it. The agent itself does not see it.
    /// </summary>
    public bool IsAtDoor { get; init; }
    /// <summary>Whose agent it is. That is who is asked, see <see cref="SessionClient.IsAsked(SessionQuestion)"/>. Null when it has no owner.</summary>
    public string? Owner { get; init; }
    /// <summary>Since when it waits.</summary>
    public DateTime Time { get; init; }
    /// <summary>All that would be done: the devices, or the values.</summary>
    public IReadOnlyList<BusPart> Parts { get; init; } = [];
    /// <summary>The name of the app, when it is about whether the agent may use that at all. The yes is for this agent and this app.</summary>
    public string? App { get; init; }
}
