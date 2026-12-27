using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>The values that go over the bus, as the datapoint types of the project describe them.</summary>
/// <param name="master">The element MasterData of the project.</param>
public sealed class BusValues(XElement master)
{
    /// <param name="Name">What it is called within the type.</param>
    private sealed record Part(string Kind, int Width, string Name, XElement Element);
    private sealed record Shape(int Number, int Bits, IReadOnlyList<Part> Parts);

    private readonly XNamespace _ns = master.Name.Namespace;
    private readonly Dictionary<string, Shape?> _known = [];
    private Dictionary<string, XElement>? _parts;

    private static string? Read(XElement e, string name) => (string?)e.Attribute(name);
    private static double? Number(XElement e, string name) => double.TryParse(Read(e, name), CultureInfo.InvariantCulture, out var n) ? n : null;

    private Shape? Find(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        lock (_known)
        {
            if (_known.TryGetValue(id, out var known)) return known;
            var types = master.Element(_ns + "DatapointTypes")?.Elements() ?? [];
            // DPST-9-1 is the first of type 9; with DPT-9 alone the usual one of them is taken.
            var number = id.Split('-') is [_, var n, ..] ? n : "";
            var type = types.FirstOrDefault(t => Read(t, "Number") == number);
            var all = type?.Element(_ns + "DatapointSubtypes")?.Elements().ToList() ?? [];
            var sub = all.FirstOrDefault(s => Read(s, "Id") == id) ?? all.FirstOrDefault(s => Read(s, "Default") == "true") ?? all.FirstOrDefault();
            return _known[id] = type == null || sub == null ? null : new(int.Parse(number), (int)(Number(type, "SizeInBit") ?? 0), [.. (sub.Element(_ns + "Format")?.Elements() ?? []).Select(Of)]);
        }
    }

    private Part Of(XElement e)
    {
        if (e.Name.LocalName == "RefType")
        {
            _parts ??= master.Element(_ns + "DatapointTypes")!.Descendants(_ns + "Format").Elements().Where(p => Read(p, "Id") != null).DistinctBy(p => Read(p, "Id")).ToDictionary(p => Read(p, "Id")!);
            if (_parts.TryGetValue(Read(e, "RefId") ?? "", out var other) && other.Name.LocalName != "RefType") return Of(other);
        }
        return new(e.Name.LocalName, e.Name.LocalName == "Bit" ? 1 : (int)(Number(e, "Width") ?? 0), Read(e, "Name") ?? "", e);
    }

    // ------------------------------------------------------------ from the bus

    /// <summary>The value as a person reads it. When the type is not known, or does not fit, it is shown as it came.</summary>
    /// <param name="type">The id of the datapoint type.</param>
    /// <param name="isShort">True when it came within 6 bits.</param>
    public string Text(string? type, byte[] value, bool isShort)
    {
        if (Find(type) is not { } shape || !Fits(shape, value, isShort)) return isShort ? $"{value[0]}" : $"${Convert.ToHexString(value)}";
        var c = CultureInfo.CurrentCulture;
        switch (shape.Number)
        {
            case 10 when value.Length == 3:
                var day = value[0] >> 5;
                return $"{(day == 0 ? "" : c.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)(day % 7)) + " ")}{value[0] & 31:00}:{value[1] & 63:00}:{value[2] & 63:00}";
            case 11 when value.Length == 3 && Date((value[2] & 127) is var year and < 90 ? 2000 + year : 1900 + (value[2] & 127), value[1] & 15, value[0] & 31) is { } d: return d.ToString("d", c);
            case 19 when value.Length == 8 && (value[6] & 0x1A) == 0 && Date(1900 + value[0], value[1] & 15, value[2] & 31) is { } d: return $"{d.ToString("d", c)} {value[3] & 31:00}:{value[4] & 63:00}:{value[5] & 63:00}";
        }
        if (shape.Parts.All(p => p.Kind == "String")) return string.Concat(shape.Parts.Select((p, i) => i == 0 ? Letters(p, value) : ""));
        // The last bit of it is the last bit of the value.
        var bits = new Bits(value, value.Length * 8 - shape.Bits);
        var all = new List<string>();
        foreach (var p in shape.Parts)
        {
            if (p.Kind == "Reserved") { bits.Take(p.Width); continue; }
            if (p.Kind == "String") { all.Add(Letters(p, bits.Bytes(p.Width / 8))); continue; }
            var one = One(p, bits.Take(p.Width));
            all.Add(shape.Parts.Count > 2 && p.Name.Length > 0 ? $"{p.Name}: {one}" : one);
        }
        return string.Join(", ", all);
    }

    /// <summary>The value for a program to go on with: yes or no, a number, or a text; for several parts the text that people read. Null when it does not fit to the type.</summary>
    public object? Plain(string? type, byte[] value, bool isShort)
    {
        if (Find(type) is not { } shape || !Fits(shape, value, isShort)) return isShort ? (double)value[0] : null;
        if (shape.Parts.All(p => p.Kind == "String") || shape.Parts.Where(p => p.Kind != "Reserved").ToList() is not [var only] || shape.Number is 10 or 11 or 19) return Text(type, value, isShort);
        var bits = new Bits(value, value.Length * 8 - shape.Bits);
        foreach (var p in shape.Parts.TakeWhile(p => p != only)) bits.Take(p.Width);
        var raw = bits.Take(only.Width);
        double Scaled(double n, int digits) => Number(only.Element, "Coefficient") is { } k ? Math.Round(n * k, digits) : n;
        return only.Kind switch
        {
            "Bit" => raw != 0,
            "Enumeration" => (double)raw,
            "UnsignedInteger" => Scaled((double)raw, 1),
            "SignedInteger" => Scaled((long)((ulong)raw << 64 - only.Width) >> 64 - only.Width, 2),
            "Float" when only.Width == 16 => raw == 0x7FFF ? null : Math.Round(Small((int)raw), 2),
            // The nearest number with as many digits as it has: 21.5, and not 21.50000001.
            "Float" => only.Width == 32 ? double.Parse(BitConverter.UInt32BitsToSingle((uint)raw).ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) : BitConverter.UInt64BitsToDouble((ulong)raw),
            _ => Text(type, value, isShort),
        };
    }

    private static DateTime? Date(int year, int month, int day)
    {
        try { return new(year, month, day); } catch (ArgumentOutOfRangeException) { return null; }
    }

    private static bool Fits(Shape s, byte[] value, bool isShort) =>
        s.Parts.Count > 0 && (s.Bits == 0 || (s.Bits <= 6 ? isShort : !isShort && value.Length * 8 == s.Bits)) && (s.Bits == 0 || s.Parts.Sum(p => p.Width) <= s.Bits);

    private static string One(Part p, UInt128 raw)
    {
        var c = CultureInfo.CurrentCulture;
        var unit = Read(p.Element, "Unit") is { Length: > 0 } u ? " " + u : "";
        switch (p.Kind)
        {
            case "Bit": return Read(p.Element, raw == 0 ? "Cleared" : "Set") is { Length: > 0 } t ? t : $"{raw}";
            case "Enumeration": return p.Element.Elements().FirstOrDefault(e => Read(e, "Value") == $"{raw}") is { } v && Read(v, "Text") is { Length: > 0 } name ? name : $"{raw}";
            case "UnsignedInteger": return (Number(p.Element, "Coefficient") is { } k ? Math.Round((double)raw * k, 1).ToString(c) : raw.ToString(c)) + unit;
            case "SignedInteger":
                var signed = (long)((ulong)raw << 64 - p.Width) >> 64 - p.Width;
                return (Number(p.Element, "Coefficient") is { } f ? Math.Round(signed * f, 2).ToString(c) : signed.ToString(c)) + unit;
            case "Float":
                if (p.Width == 16) return raw == 0x7FFF ? "invalid" : Small((int)raw).ToString("0.##", c) + unit;
                return (p.Width == 32 ? BitConverter.UInt32BitsToSingle((uint)raw).ToString("G6", c) : BitConverter.UInt64BitsToDouble((ulong)raw).ToString("G10", c)) + unit;
            default: return $"${raw:X}";
        }
    }

    /// <summary>The floating point number of 16 bits that is only used here: a sign, 4 bits of exponent, 11 of mantissa.</summary>
    private static double Small(int raw) => ((raw & 0x7FF) - ((raw & 0x8000) != 0 ? 2048 : 0)) * 0.01 * (1 << (raw >> 11 & 15));

    private static int? Small(double n)
    {
        var m = Math.Round(n * 100);
        for (var e = 0; e < 16; e++, m = Math.Round(n * 100 / (1 << e)))
            if (m is >= -2048 and <= 2047) return ((int)m & 0x7FF) | e << 11 | (m < 0 ? 0x8000 : 0);
        return null;
    }

    private static Encoding Coding(Part p) => Read(p.Element, "Encoding") switch { "iso-8859-1" => Encoding.Latin1, "utf-8" => Encoding.UTF8, _ => Encoding.ASCII };
    private static string Letters(Part p, byte[] value) => Coding(p).GetString(value).TrimEnd('\0');

    private sealed class Bits(byte[] data, int at)
    {
        private int _at = Math.Max(0, at);
        public UInt128 Take(int width)
        {
            UInt128 n = 0;
            for (; width > 0; width--, _at++) n = n << 1 | (uint)(_at / 8 < data.Length ? data[_at / 8] >> 7 - _at % 8 & 1 : 0);
            return n;
        }
        public byte[] Bytes(int count) => [.. Enumerable.Range(0, count).Select(_ => (byte)Take(8))];
    }

    // ------------------------------------------------------------ to the bus

    /// <summary>Whether the values of a type are sent within 6 bits; null when the type is not known.</summary>
    public bool? IsShort(string? type) => Find(type) is { Bits: > 0 } shape ? shape.Bits <= 6 : null;

    /// <summary>The value for the bus of what a person has typed: as it is shown, the plain number, or $ with the bytes.</summary>
    public (byte[] Value, bool IsShort) Value(string? type, string text)
    {
        text = text.Trim();
        if (text.StartsWith('$') || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            try { return (Convert.FromHexString(text[(text[0] == '$' ? 1 : 2)..].Replace(" ", "")) is { Length: > 0 and <= 14 } b ? b : throw new FormatException(), false); }
            catch (FormatException) { throw new ValueException($"“{text}” is not a valid hexadecimal value, for example $0C1A."); }
        if (Find(type) is not { Parts.Count: > 0 } shape)
            return byte.TryParse(text, out var plain) && plain < 64 ? ([plain], true) : throw new ValueException("The group address has no data type. The value must be a number between 0 and 63 or hexadecimal, for example $0C1A.");
        if (shape.Parts.All(p => p.Kind == "String"))
        {
            var letters = Coding(shape.Parts[0]).GetBytes(text);
            if (shape.Bits > 0 && letters.Length > shape.Bits / 8) throw new ValueException($"The text must not exceed {shape.Bits / 8} characters.");
            return ([.. letters, .. new byte[Math.Max(0, shape.Bits / 8 - letters.Length)]], false);
        }
        switch (shape.Number)
        {
            case 10 when TimeSpan.TryParse(text, CultureInfo.CurrentCulture, out var t) && t >= TimeSpan.Zero && t.Days == 0: return ([(byte)t.Hours, (byte)t.Minutes, (byte)t.Seconds], false);
            case 11 when DateTime.TryParse(text, CultureInfo.CurrentCulture, out var d) && d.Year is >= 1990 and < 2090: return ([(byte)d.Day, (byte)d.Month, (byte)(d.Year % 100)], false);
            case 19 when DateTime.TryParse(text, CultureInfo.CurrentCulture, out var d) && d.Year is >= 1900 and < 2156:
                return ([(byte)(d.Year - 1900), (byte)d.Month, (byte)d.Day, (byte)((d.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)d.DayOfWeek) << 5 | d.Hour), (byte)d.Minute, (byte)d.Second, 0, 0], false);
        }
        var wanted = shape.Parts.Where(p => p.Kind != "Reserved").ToList();
        var given = wanted.Count == 1 ? [text] : text.Split([';', ','], StringSplitOptions.TrimEntries);
        if (given.Length != wanted.Count) throw new ValueException($"The value must have {wanted.Count} parts: {string.Join(", ", wanted.Select(p => p.Name.Length > 0 ? p.Name : p.Kind))}.");
        BigInteger all = 0;
        var (at, used) = (0, 0);
        foreach (var p in shape.Parts)
        {
            all = (all << p.Width) | (p.Kind == "Reserved" ? 0 : Raw(p, given[at++]));
            used += p.Width;
        }
        // What the type has more than its parts is at the beginning.
        var size = Math.Max(1, (Math.Max(shape.Bits, used) + 7) / 8);
        var value = new byte[size];
        var bytes = all.ToByteArray(true, true);
        bytes.CopyTo(value, size - bytes.Length);
        return (value, shape.Bits is > 0 and <= 6);
    }

    /// <summary>What can be chosen from, for a type that has names for its values.</summary>
    public IReadOnlyList<string> Choices(string? type) => Find(type)?.Parts.Where(p => p.Kind != "Reserved").ToList() switch
    {
        [{ Kind: "Bit" } p] => [One(p, 1), One(p, 0)],
        [{ Kind: "Enumeration" } p] => [.. p.Element.Elements().Select(e => Read(e, "Text") ?? "").Where(t => t.Length > 0)],
        _ => [],
    };

    private static BigInteger Raw(Part p, string text)
    {
        if (p.Name.Length > 0 && text.StartsWith(p.Name + ":", StringComparison.OrdinalIgnoreCase)) text = text[(p.Name.Length + 1)..].Trim();
        var most = (BigInteger.One << p.Width) - 1;
        if (p.Kind == "Bit")
            return Read(p.Element, "Set") is { } set && text.Equals(set, StringComparison.CurrentCultureIgnoreCase) || text is "1" || bool.TryParse(text, out var b) && b ? 1
                : Read(p.Element, "Cleared") is { } cleared && text.Equals(cleared, StringComparison.CurrentCultureIgnoreCase) || text is "0" || bool.TryParse(text, out _) ? 0
                : throw new ValueException($"The value must be {Read(p.Element, "Cleared")} or {Read(p.Element, "Set")}.");
        if (p.Kind == "Enumeration")
        {
            var one = p.Element.Elements().FirstOrDefault(e => text.Equals(Read(e, "Text"), StringComparison.CurrentCultureIgnoreCase));
            return one != null ? BigInteger.Parse(Read(one, "Value")!) : BigInteger.TryParse(text, out var n) && n >= 0 && n <= most ? n : throw new ValueException($"The value must be one of: {string.Join(", ", p.Element.Elements().Select(e => Read(e, "Text")))}.");
        }
        var unit = Read(p.Element, "Unit") ?? "";
        if (unit.Length > 0 && text.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) text = text[..^unit.Length].Trim();
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number) && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) throw new ValueException($"“{text}” is not a valid number.");
        ValueException Not(double from, double to) => new($"The value must be between {from} and {to}{(unit.Length > 0 ? " " + unit : "")}.");
        var k = Number(p.Element, "Coefficient") ?? 1;
        switch (p.Kind)
        {
            case "UnsignedInteger":
                var (low, high) = (Number(p.Element, "MinInclusive") ?? 0, Number(p.Element, "MaxInclusive") ?? (double)most * k);
                var n = Math.Round(number / k);
                return n >= 0 && n <= (double)most && number >= low - k / 2 && number <= high + k / 2 ? new(n) : throw Not(low, Math.Round(high, 1));
            case "SignedInteger":
                var half = (double)(BigInteger.One << p.Width - 1);
                var s = Math.Round(number / k);
                return s >= -half && s < half ? new BigInteger(s) & most : throw Not(-half * k, (half - 1) * k);
            case "Float" when p.Width == 16: return Small(number) is { } small && small != 0x7FFF ? small : throw Not(-671088.64, 670760.96);
            case "Float" when p.Width == 32: return BitConverter.SingleToUInt32Bits((float)number);
            case "Float": return BitConverter.DoubleToUInt64Bits(number);
            default: throw new ValueException("A value of this type must be hexadecimal, for example $0C1A.");
        }
    }
}
