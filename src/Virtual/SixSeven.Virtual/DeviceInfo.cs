namespace SixSeven.Virtual;

/// <summary>
/// What a project tells of a device. A device itself has only numbers in its memory. The names, and what its group objects and
/// parameters are for, stand in the project.
/// </summary>
public sealed class DeviceInfo
{
    public string Name { get; init; } = "";
    /// <summary>The address that the project has for it. The device gets it when it is loaded.</summary>
    public ushort Address { get; init; }
    /// <summary>The first two bytes are the manufacturer.</summary>
    public byte[] Serial { get; init; } = new byte[6];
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
    public IReadOnlyDictionary<string, string> Channels { get; init; } = new Dictionary<string, string>();
}

/// <summary>What a group object is for.</summary>
/// <param name="Channel">Which part of the device it belongs to; empty for one of the whole device.</param>
public sealed record ObjectInfo(int Number, string Channel, string Text, DataType Type);

/// <summary>A parameter, with its place in the memory of the program.</summary>
/// <param name="Bit">Where it begins, counted in bits from the highest one of the first byte.</param>
/// <param name="Size">How many bits it has.</param>
/// <param name="Choices">What its values mean, when there are only some.</param>
public sealed record ParameterInfo(string Channel, string Name, int Bit, int Size, IReadOnlyDictionary<long, string>? Choices = null);

/// <summary>The type of a value, such as 1.001. It is 0.000 when the project does not tell it, and 1.000 when it tells only the first part.</summary>
public readonly record struct DataType(int Main, int Sub = 0)
{
    /// <summary>A type for what is only known by its size.</summary>
    public static DataType OfSize(int code) => code switch { 0 => new(1), 1 => new(2), 3 => new(3), 7 => new(5), 8 => new(9), 10 => new(14), 14 => new(16), _ => default };

    /// <summary>The value in words.</summary>
    public string Show(byte[] v) => (Main, Sub, v.Length) switch
    {
        (1, 8, 1) => v[0] == 0 ? "up" : "down",
        (1, 7, 1) => v[0] == 0 ? "step up" : "step down",
        (1, _, 1) => v[0] == 0 ? "off" : "on",
        (3, _, 1) => (v[0] & 7) == 0 ? "stop" : $"{((v[0] & 8) != 0 ? "+" : "−")}{100.0 / (1 << (v[0] & 7) - 1):0.#} %",
        (5, 1, 1) => $"{v[0] / 2.55:0} %",
        (5, 3, 1) => $"{v[0] * 360 / 255.0:0}°",
        (17 or 18, _, 1) => $"{((v[0] & 0x80) != 0 ? "learn " : "")}scene {(v[0] & 0x3F) + 1}",
        (6, _, 1) => $"{(sbyte)v[0]}",
        (7, _, 2) => $"{v[0] << 8 | v[1]}",
        (8, _, 2) => $"{(short)(v[0] << 8 | v[1])}",
        (9, _, 2) => $"{ToDouble(v):0.##}",
        (12, _, 4) => $"{(uint)(v[0] << 24 | v[1] << 16 | v[2] << 8 | v[3])}",
        (13, _, 4) => $"{v[0] << 24 | v[1] << 16 | v[2] << 8 | v[3]}",
        (14, _, 4) => $"{BitConverter.ToSingle([v[3], v[2], v[1], v[0]], 0):0.###}",
        (16, _, 14) => new string([.. v.TakeWhile(b => b != 0).Select(b => (char)b)]),
        (_, _, 1) => $"{v[0]}",
        _ => BitConverter.ToString(v).Replace("-", " "),
    };

    /// <summary>A number of two bytes, as temperatures have: an exponent and a mantissa, in steps of 0.01.</summary>
    public static double ToDouble(byte[] v) => (((v[0] & 0x80) != 0 ? -2048 : 0) + ((v[0] & 7) << 8 | v[1])) * (1 << (v[0] >> 3 & 15)) / 100.0;
    public static byte[] OfDouble(double value)
    {
        var (steps, exponent) = (value * 100, 0);
        while (Math.Round(steps) is < -2048 or > 2047 && exponent < 15) (steps, exponent) = (steps / 2, exponent + 1);
        var m = (int)Math.Max(-2048, Math.Min(2047, Math.Round(steps)));
        return [(byte)((m < 0 ? 0x80 : 0) | exponent << 3 | m >> 8 & 7), (byte)m];
    }

    public override string ToString() => Main == 0 ? "" : $"{Main}.{Sub:000}";
}
