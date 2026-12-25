using System.Text.Json;
using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>How it stands with an app that an agent works in.</summary>
public enum AgentAppState : byte
{
    /// <summary>The owner of the agent is asked whether it may use the app.</summary>
    Asked,
    /// <summary>The app is being opened.</summary>
    Opening,
    /// <summary>The agent has it, and does nothing there just now.</summary>
    Ready,
    /// <summary>The agent does something there.</summary>
    Working,
    /// <summary>The user does a part for the agent. What the app does in that time counts as done by the user.</summary>
    Lent,
    /// <summary>The user has taken it over, and the agent has nothing to do with it any more.</summary>
    Taken,
    /// <summary>It is being closed.</summary>
    Closing,
}

/// <summary>
/// An app that an agent works in. It runs in a window of the agent's owner. What it does counts as done by the agent: the app has
/// a place of its own in the session, with the name and the rights of the agent.
/// </summary>
/// <param name="Number">Which one it is. No other one gets that number as long as the process of the session runs.</param>
/// <param name="By">The name of the agent, with that of its owner.</param>
/// <param name="What">Which app, and for which device.</param>
public sealed record AgentApp(int Number, string By, AppFound What)
{
    /// <summary>The number of the agent among the people. 0 when it has gone just now.</summary>
    public int Person { get; init; }
    public string? Owner { get; init; }
    /// <summary>The number of the person in whose window it runs.</summary>
    public int Window { get; init; }
    /// <summary>The number of the proposal that it works in. 0 for the project itself.</summary>
    public int Draft { get; init; }
    public AgentAppState State { get; init; }
    /// <summary>What is done there now, in a few words.</summary>
    public string Words { get; init; } = "";
    /// <summary>Since when that is so.</summary>
    public DateTime Since { get; init; }
    /// <summary>A person is asked something about it, and it waits for the answer.</summary>
    public bool IsAsked { get; init; }
    /// <summary>What the order had by which it was opened.</summary>
    public string Mark { get; init; } = "";
    /// <summary>The agent has it. Otherwise the user does.</summary>
    public bool IsWithAgent => State is not (AgentAppState.Lent or AgentAppState.Taken);
}

/// <summary>An app in a window, and the device that it is for.</summary>
/// <param name="App">The identifier that the maker has given it.</param>
/// <param name="Name">What it is called.</param>
public sealed record AppFound(string App, string Name)
{
    /// <summary>The identifier of the device in the project. Empty for an app that is for none.</summary>
    public string Device { get; init; } = "";
    /// <summary>The address of the device. Null when it has none, or when there is no device.</summary>
    public ushort? Address { get; init; }
    public string DeviceName { get; init; } = "";
    /// <summary>Its maker says that it may be open only once.</summary>
    public bool IsSingle { get; init; }

    /// <summary>The same app for the same device.</summary>
    internal bool IsSame(AppFound other) => App == other.App && Device == other.Device;
    /// <summary>The device in words: "1.1.20 Gateway in the office". Empty when there is none.</summary>
    public string DeviceText => $"{(Address is { } a ? KnxAddress.Individual(a) : "")} {DeviceName}".Trim();
    public override string ToString() => DeviceText is { Length: > 0 } device ? $"{Name} for {device}" : Name;
}

/// <summary>What is wanted of an app.</summary>
public enum AppDeed : byte
{
    /// <summary>To know which apps there are, and for which devices.</summary>
    List,
    /// <summary>To know which app and which device are meant. The session asks that before it asks a person.</summary>
    Find,
    Open,
    /// <summary>To do something in it, or only to read it.</summary>
    Use,
    /// <summary>What is being done there ends as soon as it can.</summary>
    Rest,
    Close,
}

/// <summary>What an agent wants of an app. It goes to the session, which looks whether that may be, and from there to the window that has the app.</summary>
public sealed record AppOrder(AppDeed Deed)
{
    /// <summary>Which of the open ones.</summary>
    public int Number { get; init; }
    /// <summary>The app that is to be opened. The agent gives a name, the session the identifier.</summary>
    public string App { get; init; } = "";
    /// <summary>The device that it is to be opened for: an address, a name or an identifier.</summary>
    public string Device { get; init; } = "";
    /// <summary>The number of the proposal that it is to work in. 0 for the project itself.</summary>
    public int Draft { get; init; }
    /// <summary>What is to be done, one after the other.</summary>
    public IReadOnlyList<string> Actions { get; init; } = [];
    /// <summary>With an app that is opened: the agent does something there at once, so it is not told yet what is to be seen.</summary>
    public bool GoesOn { get; init; }
    /// <summary>By this the program of the agent finds the app that it has asked for, before it knows its number.</summary>
    public string Mark { get; init; } = "";
    /// <summary>What is to be read. Null for only what has changed, empty for all.</summary>
    public string? Read { get; init; }
    /// <summary>The folder of the agent, and the computer that it is on. The app reads and writes files only there.</summary>
    public string Folder { get; init; } = "";
    public string Computer { get; init; } = "";

    // The session says these to the window.
    /// <summary>With that the app comes into the session, or into the proposal.</summary>
    public string? Pass { get; init; }
    /// <summary>The name of the agent.</summary>
    public string By { get; init; } = "";

    internal string ToText() => JsonSerializer.Serialize(this);
    internal static AppOrder Of(string text) => JsonSerializer.Deserialize<AppOrder>(text) ?? throw new InvalidDataException("This is no order for an app.");
}

/// <summary>What an agent gets when it has opened an app, or has done something there.</summary>
/// <param name="Text">What has happened, and what can be seen there.</param>
public sealed record AppAnswer(string Text)
{
    /// <summary>The number that the app has now. 0 when it was not opened, for the agent only makes proposals and has to begin one before.</summary>
    public int Number { get; init; }
    /// <summary>Which app it is, and for which device.</summary>
    public string Name { get; init; } = "";
    /// <summary>The agent had it open already.</summary>
    public bool WasOpen { get; init; }
    /// <summary>Not all of it was done. The text says why.</summary>
    public bool HasFailed { get; init; }
    /// <summary>The agent has given it back, and it is closed.</summary>
    public bool IsOver { get; init; }
    /// <summary>So many telegrams the app has sent.</summary>
    public int Sent { get; init; }

    public string ToText() => JsonSerializer.Serialize(this);
    public static AppAnswer Of(string text) => JsonSerializer.Deserialize<AppAnswer>(text) ?? throw new InvalidDataException("This does not say what has come of it.");
}
