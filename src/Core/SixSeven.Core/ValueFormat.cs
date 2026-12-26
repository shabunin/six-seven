using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SixSeven.Core;

public enum ValueKind { Unknown, None, Choice, Number, Float, Time, Text, Address, Color, Date, Picture, Raw }

/// <summary>One of the values that a parameter can take.</summary>
public sealed record Choice(string Value, string Text);

/// <summary>A value that a parameter cannot take, or something else that is refused, with the reason for the user.</summary>
public class ValueException(string message) : Exception(message);

/// <summary>The type of a parameter: which values it takes, how the file writes them and how the user sees them.</summary>
public sealed partial class ValueFormat
{
    private readonly double? _min, _max;
    private readonly double _factor, _offset;
    private readonly string _unit = "";
    private readonly uint? _maxBytes;
    private readonly Encoding _encoding;

    /// <param name="type">The element ParameterType of a program.</param>
    /// <param name="encoding">How the program writes its texts into the device. Without it they are counted as UTF-8.</param>
    public ValueFormat(XElement? type, Translations? texts = null, Encoding? encoding = null)
    {
        _encoding = encoding ?? Encoding.UTF8;
        var t = type?.Elements().FirstOrDefault();
        string? Read(string name) => (string?)t?.Attribute(name);
        double? Number(string name) => double.TryParse(Read(name), CultureInfo.InvariantCulture, out var n) ? n : null;
        Hint = Read("UIHint") ?? "";
        (_min, _max, _factor, _offset) = (Number("minInclusive"), Number("maxInclusive"), Number("DisplayFactor") ?? 1, Number("DisplayOffset") ?? 0);
        Step = Number("Increment") ?? 1;
        Bits = (int?)Number("SizeInBit") ?? 0;
        Kind = t?.Name.LocalName switch
        {
            "TypeRestriction" => ValueKind.Choice,
            "TypeNumber" when Read("Type") == "float" => ValueKind.Float,
            "TypeNumber" => ValueKind.Number,
            "TypeFloat" => ValueKind.Float,
            "TypeTime" => ValueKind.Time,
            "TypeText" => ValueKind.Text,
            "TypeIPAddress" => ValueKind.Address,
            "TypeColor" => ValueKind.Color,
            "TypeDate" => ValueKind.Date,
            "TypePicture" => ValueKind.Picture,
            "TypeRawData" or "TypeRaw" => ValueKind.Raw,
            "TypeNone" => ValueKind.None,
            _ => ValueKind.Unknown,
        };
        if (Kind == ValueKind.Choice) Choices = [.. t!.Elements().Where(e => e.Name.LocalName == "Enumeration").Select(e => new Choice((string?)e.Attribute("Value") ?? "", texts?.Read(e, "Text") ?? (string?)e.Attribute("Text") ?? ""))];
        if (Kind == ValueKind.Choice) IsNumeric = Read("Base") is null or "Value";
        if (Kind == ValueKind.Time) _unit = Read("Unit") ?? "Seconds";
        Pattern = Read("Pattern");
        Picture = Kind == ValueKind.Picture ? Read("RefId") : null;
        if (Kind == ValueKind.Raw) _maxBytes = (uint?)t!.Attribute("MaxSize");
    }

    public ValueKind Kind { get; }
    /// <summary>How the manufacturer wants the value to be edited: CheckBox, Slider, Buttons, Time_hhmmss.</summary>
    public string Hint { get; }
    public IReadOnlyList<Choice> Choices { get; } = [];
    public int Bits { get; }
    public double Step { get; }
    public string? Pattern { get; }
    /// <summary>The identifier of the file of a picture.</summary>
    public string? Picture { get; }
    /// <summary>Whether scripts see the choices as numbers.</summary>
    private bool IsNumeric { get; }
    /// <summary>A number that is only 0 or 1.</summary>
    public bool IsCheckBox => Kind == ValueKind.Number && Hint == "CheckBox";
    /// <summary>The limits as the user sees them.</summary>
    public string? Minimum => _min is { } m && Kind is not ValueKind.Text ? Show(Plain(m)) : null;
    public string? Maximum => _max is { } m && Kind is not ValueKind.Text ? Show(Plain(m)) : null;
    public double? Smallest => _min * _factor + _offset;
    public double? Largest => _max * _factor + _offset;

    private static string Plain(double d) => d.ToString("R", CultureInfo.InvariantCulture);
    private static double? Parse(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

    // ------------------------------------------------------------ for the user

    /// <summary>A value of the file as the user sees it.</summary>
    public string Show(string value)
    {
        switch (Kind)
        {
            case ValueKind.Choice: return Choices.FirstOrDefault(c => c.Value == value)?.Text ?? value;
            case ValueKind.Number or ValueKind.Float: return Parse(value) is { } n ? Math.Round(n * _factor + _offset, 12).ToString(CultureInfo.CurrentCulture) : value;
            case ValueKind.Time: return Parse(value) is { } t ? ShowTime((decimal)t) : value;
            default: return value;
        }
    }

    /// <summary>What the user wrote, as the file has it.</summary>
    /// <exception cref="ValueException">It is no value of this type.</exception>
    public string Read(string text)
    {
        switch (Kind)
        {
            case ValueKind.Choice:
                return Choices.FirstOrDefault(c => c.Text == text)?.Value ?? Choices.FirstOrDefault(c => c.Value == text)?.Value ?? throw new ValueException($"“{text}” is none of the choices.");
            case ValueKind.Number or ValueKind.Float:
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var n) && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) throw new ValueException($"“{text}” is not a number.");
                return Check(Plain(_factor == 1 && _offset == 0 ? n : Math.Round((n - _offset) / _factor, 12)));
            case ValueKind.Time: return Check(ReadTime(text).ToString(CultureInfo.InvariantCulture));
            default: return Check(text);
        }
    }

    /// <summary>Makes sure that a value of the file is one that the type allows.</summary>
    public string Check(string value)
    {
        switch (Kind)
        {
            case ValueKind.Choice when Choices.All(c => c.Value != value): return Choices.FirstOrDefault(c => c.Text == value)?.Value ?? throw new ValueException($"“{value}” is none of the choices.");
            case ValueKind.Number or ValueKind.Float or ValueKind.Time:
                if (Parse(value) is not { } n) throw new ValueException($"“{value}” is not a number.");
                if (Kind != ValueKind.Float && n != Math.Truncate(n)) throw new ValueException($"“{Show(value)}” is not a whole number.");
                if (n < _min || n > _max) throw new ValueException($"The value has to be between {Minimum} and {Maximum}.");
                break;
            case ValueKind.Text when Bits > 0 && _encoding.GetByteCount(value) > Bits / 8: throw new ValueException($"The text is longer than {Bits / 8} bytes.");
            case ValueKind.Text when Pattern is { Length: > 0 } p && value.Length > 0 && !Fits(p, value): throw new ValueException($"The text has to look like {p}.");
            case ValueKind.Address when !System.Net.IPAddress.TryParse(value, out _): throw new ValueException($"“{value}” is not an IP address.");
            case ValueKind.Raw:
                byte[] bytes;
                try { bytes = Convert.FromBase64String(value); }
                catch (FormatException) { throw new ValueException("Raw data must be encoded as base64."); }
                if (bytes.Length > _maxBytes) throw new ValueException($"Raw data exceeds {_maxBytes} bytes.");
                return Convert.ToBase64String(bytes);
            case ValueKind.None or ValueKind.Picture or ValueKind.Unknown: throw new ValueException("This parameter has no value that can be set.");
        }
        return value;
    }

    private static bool Fits(string pattern, string value)
    {
        try { return Regex.IsMatch(value, $"^(?:{pattern})$", RegexOptions.None, TimeSpan.FromSeconds(1)); }
        // The patterns are written for another kind of expressions; what cannot be read forbids nothing.
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException) { return true; }
    }

    // ------------------------------------------------------------ times

    /// <summary>How many milliseconds one step of the value is.</summary>
    private decimal Unit => _unit switch
    {
        "Milliseconds" or "PackedSecondsAndMilliseconds" or "PackedMinutesSecondsAndMilliseconds" => 1,
        "TenMilliseconds" => 10,
        "HundredMilliseconds" => 100,
        "TenSeconds" => 10_000,
        "Minutes" => 60_000,
        "Hours" => 3_600_000,
        "Days" => 86_400_000,
        _ => 1000,
    };

    /// <summary>The parts of a time that are shown: h, m, s, f of hh:mm:ss.fff; nothing where a plain number is.</summary>
    private string TimeParts => Hint.Split('_') is [_, var p, ..] && Hint.StartsWith("Time", StringComparison.Ordinal) ? p : Hint.StartsWith("Duration:", StringComparison.Ordinal) ? Hint[9..] : _unit switch
    {
        "PackedSecondsAndMilliseconds" => "ssfff",
        "PackedMinutesSecondsAndMilliseconds" => "mmssfff",
        "PackedDaysHoursMinutesAndSeconds" => "ddhhmmss",
        _ => "",
    };

    private static readonly (char Letter, decimal Milliseconds)[] Parts = [('d', 86_400_000), ('h', 3_600_000), ('m', 60_000), ('s', 1000), ('f', 1)];

    private string ShowTime(decimal value)
    {
        var parts = Parts.Where(p => TimeParts.Contains(p.Letter)).ToArray();
        if (parts.Length == 0) return $"{value.ToString(CultureInfo.CurrentCulture)} {UnitName}";
        var rest = value * Unit;
        var b = new StringBuilder();
        for (var i = 0; i < parts.Length; i++)
        {
            var n = Math.Floor(rest / parts[i].Milliseconds);
            rest -= n * parts[i].Milliseconds;
            if (i > 0) b.Append(parts[i].Letter == 'f' ? '.' : parts[i - 1].Letter == 'd' ? ' ' : ':');
            b.Append(n.ToString(i == 0 ? "0" : parts[i].Letter == 'f' ? "000" : "00", CultureInfo.InvariantCulture));
        }
        return b.ToString();
    }

    /// <summary>What stands behind a time that is shown as a number.</summary>
    private string UnitName => _unit switch { "Milliseconds" => "ms", "TenMilliseconds" => "× 10 ms", "HundredMilliseconds" => "× 100 ms", "TenSeconds" => "× 10 s", "Minutes" => "min", "Hours" => "h", "Days" => "d", _ => "s" };

    private decimal ReadTime(string text)
    {
        text = text.Trim();
        var parts = Parts.Where(p => TimeParts.Contains(p.Letter)).ToArray();
        var numbers = Digits().Matches(text).Select(m => decimal.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
        if (numbers.Length == 0 || numbers.Length > Math.Max(1, parts.Length)) throw new ValueException($"“{text}” is not a time.");
        if (parts.Length == 0) return numbers[0];
        // Parts that are left out are those at the beginning, or the milliseconds.
        var last = parts.Length;
        if (parts[^1].Letter == 'f' && !text.Contains('.') && numbers.Length < parts.Length) last--;
        else if (parts[^1].Letter == 'f' && text.Contains('.')) numbers[^1] = decimal.Parse("0." + Digits().Matches(text)[^1].Value, CultureInfo.InvariantCulture) * 1000;
        decimal sum = 0;
        for (var i = 0; i < numbers.Length; i++) sum += numbers[i] * parts[last - numbers.Length + i].Milliseconds;
        return Math.Truncate(sum / Unit);
    }

    [GeneratedRegex(@"\d+")] private static partial Regex Digits();

    // ------------------------------------------------------------ for scripts

    /// <summary>A value as the script of a program sees it.</summary>
    internal object ToScript(string value) => Kind is ValueKind.Number or ValueKind.Float or ValueKind.Time || Kind == ValueKind.Choice && IsNumeric ? Parse(value) is { } n ? n : value : value;

    /// <summary>What a script has worked out, as the file has it.</summary>
    internal string FromScript(object? value) => value switch
    {
        bool b => b ? "1" : "0",
        double d when Kind is ValueKind.Number or ValueKind.Time or ValueKind.Choice && d != Math.Truncate(d) => Plain(Math.Round(d, MidpointRounding.AwayFromZero)),
        double d => Plain(d),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value?.ToString() ?? "",
    };
}
