using System.Globalization;

namespace SixSeven.Virtual;

/// <summary>The type of a value, such as 1.001. It is 0.000 when the project does not tell it, and 1.000 when it tells only the first part.</summary>
public readonly record struct DataType(int Main, int Sub = 0)
{
    /// <summary>A type for what is only known by its size.</summary>
    public static DataType OfSize(int code) => code switch { 0 => new(1), 1 => new(2), 3 => new(3), 7 => new(5), 8 => new(9), 10 => new(14), 14 => new(16), _ => default };

    /// <summary>Whether values of this type have the size that a table has for an object. One that is not known here may have any.</summary>
    internal bool Fits(int code) => Main switch
    {
        1 => code == 0, 2 or 23 => code == 1, 3 => code == 3, 4 or 5 or 6 or 17 or 18 or 20 or 21 => code == 7, 7 or 8 or 9 or 22 => code == 8,
        10 or 11 => code == 9, 12 or 13 or 14 => code == 10, 16 => code == 14, 19 => code == 12, _ => true,
    };

    // ------------------------------------------------------------ words

    /// <summary>What 0 and 1 mean.</summary>
    private (string Zero, string One) Two => (Main, Sub) switch
    {
        (1, 2) => ("False", "True"), (1, 3) => ("Disable", "Enable"), (1, 5) => ("No alarm", "Alarm"), (1, 6) => ("Low", "High"), (1, 7) => ("Step up", "Step down"), (1, 8) => ("Up", "Down"),
        (1, 9) => ("Open", "Closed"), (1, 10) => ("Stop", "Start"), (1, 11) => ("Inactive", "Active"), (1, 17) => ("Trigger", "Trigger"),
        (1, 18) => ("Not occupied", "Occupied"), (1, 19) => ("Closed", "Open"), (1, 24) => ("Day", "Night"), (1, 100) => ("Cooling", "Heating"),
        _ => ("Off", "On"),
    };

    /// <summary>What stands behind a number.</summary>
    public string Unit => (Main, Sub) switch
    {
        (5 or 6, 1) => "%", (5, 3) => "°",
        (7, 5) or (9, 10) => "s", (7, 6) => "min", (7, 7) => "h", (7, 12) or (9, 21) => "mA", (7, 13) => "lx", (7, 600) => "K",
        (9, 1) => "°C", (9, 2) => "K", (9, 4) => "lx", (9, 5) => "m/s", (9, 6) => "Pa", (9, 7) => "%", (9, 8) => "ppm", (9, 11) => "ms", (9, 20) => "mV",
        (9, 22) => "W/m²", (9, 24) => "kW", (9, 25) => "l/h", (9, 26) => "l/m²", (9, 27) => "°F", (9, 28) => "km/h",
        (13, 10) => "Wh", (13, 13) => "kWh", (14, 19) => "A", (14, 27) => "V", (14, 33) => "Hz", (14, 56) => "W", (14, 68) => "°C",
        _ => "",
    };

    private string With(string number) => Unit switch { "" => number, "°" => $"{number}°", var u => $"{number} {u}" };

    /// <summary>The value in words.</summary>
    public string Show(byte[] v) => (Main, v.Length) switch
    {
        (1, 1) => v[0] == 0 ? Two.Zero : Two.One,
        // The step is told when it is not all the way.
        (3, 1) => (v[0] & 7) == 0 ? "Stop" : $"{((v[0] & 8) != 0, Sub == 8) switch { (true, true) => "Down", (_, true) => "Up", (true, _) => "Brighter", _ => "Darker" }}{((v[0] & 7) == 1 ? "" : $" {100.0 / (1 << (v[0] & 7) - 1):0.#} %")}",
        (17 or 18, 1) => $"{((v[0] & 0x80) != 0 ? "Learn scene" : "Scene")} {(v[0] & 0x3F) + 1}",
        (10, 3) => $"{(v[0] >> 5 is > 0 and var day ? CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)(day % 7)) + " " : "")}{v[0] & 31:00}:{v[1] & 63:00}:{v[2] & 63:00}",
        // Two digits for the year: those from 90 on are of the last century.
        (11, 3) => $"{(v[2] & 127) + ((v[2] & 127) < 90 ? 2000 : 1900)}-{v[1] & 15:00}-{v[0] & 31:00}",
        (16, 14) => new string([.. v.TakeWhile(b => b != 0).Select(b => (char)b)]),
        _ => ToNumber(v) is { } n ? With(n.ToString(Main is 9 ? "0.##" : Main is 14 ? "0.###" : "0", CultureInfo.CurrentCulture)) : v.Length == 1 ? $"{v[0]}" : BitConverter.ToString(v).Replace("-", " "),
    };

    /// <summary>Reads what somebody has typed.</summary>
    /// <param name="size">How many bytes the value has.</param>
    /// <returns>Null when it is no value of this type.</returns>
    public byte[]? Read(string text, int size)
    {
        text = text.Trim();
        bool Is(string word) => text.Equals(word, StringComparison.OrdinalIgnoreCase);
        if (Main == 1) return text == "1" || Is(Two.One) || Is("On") ? [1] : text == "0" || Is(Two.Zero) || Is("Off") ? [0] : null;
        if (Main == 16) return text.Length <= size && text.All(c => c < 256) ? [.. text.PadRight(size, '\0').Select(c => (byte)c)] : null;
        if (Main == 10) return TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var time) && time >= TimeSpan.Zero && time.Days == 0 ? [(byte)time.Hours, (byte)time.Minutes, (byte)time.Seconds] : null;
        if (Main == 11) return DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var date) && date.Year is >= 1990 and < 2090 ? [(byte)date.Day, (byte)date.Month, (byte)(date.Year % 100)] : null;
        // The unit may stand there, and the number may have the point of any country.
        if (Unit != "" && text.EndsWith(Unit, StringComparison.OrdinalIgnoreCase)) text = text.Substring(0, text.Length - Unit.Length).TrimEnd();
        if (double.TryParse(text.Replace(',', '.').Replace('−', '-'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && OfNumber(n, size) is { } bytes) return bytes;
        // What is not known here is written as it is on the bus.
        text = text.Replace(" ", "");
        return Main is 0 or > 18 && text.Length == 2 * size && text.All(Uri.IsHexDigit) ? [.. Enumerable.Range(0, size).Select(i => Convert.ToByte(text.Substring(2 * i, 2), 16))] : null;
    }

    // ------------------------------------------------------------ numbers

    /// <summary>The value as a number, in its unit. Null when it is none.</summary>
    public double? ToNumber(byte[] v) => (Main, Sub, v.Length) switch
    {
        (5, 1, 1) => Math.Round(v[0] / 2.55),
        (5, 3, 1) => Math.Round(v[0] * 360 / 255.0),
        (17 or 18, _, 1) => (v[0] & 0x3F) + 1,
        (6, _, 1) => (sbyte)v[0],
        (1 or 2 or 3 or 5 or 20, _, 1) => v[0],
        (7, _, 2) => v[0] << 8 | v[1],
        (8, _, 2) => (short)(v[0] << 8 | v[1]),
        (9, _, 2) => ToDouble(v),
        (12, _, 4) => (uint)(v[0] << 24 | v[1] << 16 | v[2] << 8 | v[3]),
        (13, _, 4) => v[0] << 24 | v[1] << 16 | v[2] << 8 | v[3],
        (14, _, 4) => BitConverter.ToSingle([v[3], v[2], v[1], v[0]], 0),
        _ => null,
    };

    /// <summary>The value for a number in its unit. Null when it is too big or too small, or when the type has no numbers.</summary>
    public byte[]? OfNumber(double n, int size)
    {
        byte[]? Whole(double x, double least, double most) => Math.Round(x, MidpointRounding.AwayFromZero) is var r && r >= least && r <= most ? [.. Enumerable.Range(0, size).Select(i => (byte)((long)r >> 8 * (size - 1 - i)))] : null;
        return (Main, Sub, size) switch
        {
            (1, _, 1) => Whole(n, 0, 1),
            (2, _, 1) => Whole(n, 0, 3),
            (3, _, 1) => Whole(n, 0, 15),
            (5, 1, 1) => Whole(n * 255 / 100, 0, 255),
            (5, 3, 1) => Whole(n * 255 / 360, 0, 255),
            (5 or 20, _, 1) => Whole(n, 0, 255),
            (17 or 18, _, 1) => Whole(n - 1, 0, 63),
            (6, _, 1) => Whole(n, sbyte.MinValue, sbyte.MaxValue),
            (7, _, 2) => Whole(n, 0, ushort.MaxValue),
            (8, _, 2) => Whole(n, short.MinValue, short.MaxValue),
            (9, _, 2) => n is >= -671088.64 and <= 670433.28 ? OfDouble(n) : null,
            (12, _, 4) => Whole(n, 0, uint.MaxValue),
            (13, _, 4) => Whole(n, int.MinValue, int.MaxValue),
            (14, _, 4) => [.. BitConverter.GetBytes((float)n).Reverse()],
            _ => null,
        };
    }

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
