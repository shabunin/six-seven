using SixSeven.Virtual;

namespace VirtualDevices;

// What the window gets to see. The devices work on the thread of their line, and these are what they were like at one moment. Nothing of
// it changes after that. Words are made of it by the window, because it knows the language of the user.

/// <summary>What a channel is shown as.</summary>
internal enum Look { Lamp, Blind, Button, Values }

/// <summary>A group object.</summary>
/// <param name="Addresses">The first one is where it sends to.</param>
/// <param name="Flags">As they are usually written: C, R, W, T and U.</param>
/// <param name="IsGiven">The device has the value from somewhere else than from the bus, as from a sensor. So a person can give it one.</param>
internal sealed record ObjectPicture(int Number, string Text, DataType Type, IReadOnlyList<ushort> Addresses, string Flags, byte[] Value, bool Sends, bool IsGiven)
{
    public string Shown => Type.Show(Value);
}

/// <summary>What people see of a channel.</summary>
/// <param name="OwnName">What somebody has called it in the project; empty when nobody has.</param>
/// <param name="Text">What its manufacturer calls it.</param>
internal sealed record ThingPicture(string Channel, string OwnName, string Text, Look Look, IReadOnlyList<ObjectPicture> Objects)
{
    /// <summary>How bright a lamp is, or how far a blind is down, from 0 to 1.</summary>
    public double Level { get; init; }
    public bool IsDimmable { get; init; }
    /// <summary>How the slats of a blind are turned, from open to shut. Null when it has none.</summary>
    public double? Slats { get; init; }
    /// <summary>1 while a blind goes down, -1 while it goes up.</summary>
    public int Direction { get; init; }
    /// <summary>The light of a button. Null when it has none.</summary>
    public bool? IsLit { get; init; }
    /// <summary>Whether the two sides of a button do something else.</summary>
    public bool HasSides { get; init; }
    /// <summary>The scene that a button calls.</summary>
    public int? Scene { get; init; }
    /// <summary>How many telegrams it has heard since the device works.</summary>
    public int Heard { get; init; }
}

/// <summary>A device, with what it has itself. What the project has for it can be something else.</summary>
/// <param name="Place">Where it stands in the list: at the place of this device of the project. It stays there whatever becomes of it.</param>
/// <param name="Id">The device of the project that it is now. It is another one when somebody has pressed its button for that one.</param>
/// <param name="IsRunning">Its program works.</param>
/// <param name="IsRefused">It was given something that is not for it, so nothing works.</param>
/// <param name="Percent">How much of a download is done; null when there is none.</param>
/// <param name="IsSeen">Its things are there: its program works, or has worked until the download that goes on now. Otherwise they are those that it will have after a download.</param>
internal sealed record DevicePicture(int Place, int Id, byte[] Serial, ushort Address, bool IsProgramming, bool IsRunning, bool IsRefused, int? Percent, Difference Differences, bool IsSeen, IReadOnlyList<ThingPicture> Things);

/// <summary>A telegram to a group address.</summary>
/// <param name="IsShort">Its value has 6 bits at most.</param>
/// <param name="IsHeard">Whether somebody has acknowledged it.</param>
internal sealed record Telegram(DateTime Time, ushort From, ushort To, Service Service, byte[] Value, bool IsShort, bool IsHeard);

/// <summary>What the line is like.</summary>
/// <param name="Port">Where the interface is; null while it is not open.</param>
/// <param name="IsFound">Whether programs find the interface when they search.</param>
/// <param name="IsAutomatic">Programming buttons are pressed without anybody.</param>
internal sealed record LinePicture(int? Port, bool IsFound, int Clients, bool IsAutomatic, double Pace);

/// <summary>What is different since the last time. Devices that are not in it are as they were.</summary>
internal sealed record News(IReadOnlyList<DevicePicture> Devices, IReadOnlyList<Telegram> Telegrams, LinePicture Line);
