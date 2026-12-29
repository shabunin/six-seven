namespace SixSeven.Virtual;

/// <summary>
/// What a project tells of a device. A device itself has only numbers in its memory. The names, and what its group objects and
/// parameters are for, stand in the project.
/// </summary>
public sealed class DeviceInfo
{
    /// <summary>By this number the project knows it, whatever else of it is changed.</summary>
    public int Id { get; init; }
    public string Name { get; init; } = "";
    /// <summary>The address that the project has for it. The device gets it when it is loaded.</summary>
    public ushort Address { get; init; }
    /// <summary>The serial number of the device that was loaded with it the last time, as far as the project knows. Else it is empty. A new device has another one, and nobody knows it yet.</summary>
    public byte[] Serial { get; init; } = [];
    public string Order { get; init; } = "";
    /// <summary>Manufacturer, number and version of its program, as a device keeps them.</summary>
    public byte[] Program { get; init; } = new byte[5];
    /// <summary>
    /// What its program expects of some properties before it can be loaded, such as the kind of the hardware. The device has these
    /// values, so it is the right one for its program.
    /// </summary>
    public IReadOnlyDictionary<(int Object, int Property), byte[]> Expected { get; init; } = new Dictionary<(int, int), byte[]>();
    public IReadOnlyList<ObjectInfo> Objects { get; init; } = [];
    public IReadOnlyList<ParameterInfo> Parameters { get; init; } = [];
    /// <summary>The parts of the device, such as its outputs, with their names.</summary>
    public IReadOnlyDictionary<string, ChannelInfo> Channels { get; init; } = new Dictionary<string, ChannelInfo>();
    /// <summary>What a download of the project puts into the parts of the memory, by their numbers. Without it nobody can tell before a download what the device will be.</summary>
    public IReadOnlyDictionary<int, PartInfo> Parts { get; init; } = new Dictionary<int, PartInfo>();
}

/// <summary>What a group object is for.</summary>
/// <param name="Channel">Which part of the device it belongs to; empty for one of the whole device.</param>
public sealed record ObjectInfo(int Number, string Channel, string Text, DataType Type);

/// <summary>A parameter, with its place in the memory of the program.</summary>
/// <param name="Bit">Where it begins, counted in bits from the highest one of the first byte.</param>
/// <param name="Size">How many bits it has.</param>
/// <param name="Choices">What its values mean, when there are only some.</param>
public sealed record ParameterInfo(string Channel, string Name, int Bit, int Size, IReadOnlyDictionary<long, string>? Choices = null);

/// <summary>The names of a part of a device.</summary>
/// <param name="Name">What somebody has called it in the project. It is empty when nobody has.</param>
/// <param name="Text">What its manufacturer calls it.</param>
public sealed record ChannelInfo(string Name, string Text);

/// <summary>What a download puts into a part of the memory.</summary>
/// <param name="Known">Which of the bytes the project tells. The others are the business of the device. Null when it tells all.</param>
public sealed record PartInfo(byte[] Data, bool[]? Known = null);

/// <summary>What a device keeps without power: its address, its keys, and what was loaded into it, with the names that the project had for that then.</summary>
public sealed class DeviceState
{
    /// <summary>What the first packages of version 0.0.3 have kept, those of 28 December 2026, has none.</summary>
    public byte[]? Serial { get; init; }
    public ushort Address { get; init; } = VirtualDevice.NoAddress;
    public uint[] Keys { get; init; } = [];
    /// <summary>The first one is number 1.</summary>
    public PartState[] Parts { get; init; } = [];
    public ObjectInfo[] Objects { get; init; } = [];
    public ParameterInfo[] Parameters { get; init; } = [];
    public Dictionary<string, ChannelInfo> Channels { get; init; } = [];

    /// <summary>Nobody has given it an address, or loaded anything into it.</summary>
    public bool IsNew => Address == VirtualDevice.NoAddress && Parts.All(p => p.State == LoadState.Unloaded);
}

/// <summary>A part of the memory.</summary>
/// <param name="Program">Which program it was loaded with.</param>
public sealed record PartState(LoadState State, byte[] Program, byte[] Data);

/// <summary>In what a device is otherwise than the project has it.</summary>
[Flags]
public enum Difference
{
    None = 0,
    Address = 1,
    /// <summary>It has another program, and then nothing else can be compared.</summary>
    Program = 2,
    /// <summary>The group addresses, the links, or the flags of the group objects.</summary>
    Groups = 4,
    Parameters = 8,
}
