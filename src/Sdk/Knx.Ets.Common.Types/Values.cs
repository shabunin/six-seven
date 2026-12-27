// Addresses and other small values of KNX.

using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Knx.Ets.Common.Types.Enumerations;

namespace Knx.Ets.Common.Types
{
    internal static partial class AddressText
    {
        /// <summary>A number, plain or with one of the prefixes of hexadecimal ones.</summary>
        public static bool Number(string s, out ushort n)
        {
            s = s.Trim();
            var hex = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s.StartsWith('$') ? s[1..] : null;
            return hex != null ? ushort.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n) : ushort.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n);
        }

        /// <summary>The numbers between the delimiters of 1/2/3.</summary>
        public static int[]? Parts(string? s, int count)
        {
            var m = Split().Split(s?.Trim() ?? "");
            return m.Length == count && m.All(p => p.Length is > 0 and < 6 && p.All(char.IsAsciiDigit)) ? [.. m.Select(p => int.Parse(p, CultureInfo.InvariantCulture))] : null;
        }

        [GeneratedRegex(@"\s*[/.,;:\-\\ ]\s*")] private static partial Regex Split();

        public static string Hex(ushort n, string prefix, bool upper) => prefix + n.ToString(upper ? "X4" : "x4", CultureInfo.InvariantCulture);
    }

    public partial struct GroupAddressValue
    {
        private readonly ushort _address;

        public GroupAddressValue(ushort address) => _address = address;
        public GroupAddressValue(ushort mainPart, ushort subPart)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(mainPart, (ushort)31);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(subPart, (ushort)2047);
            _address = (ushort)(mainPart << 11 | subPart);
        }
        public GroupAddressValue(ushort mainPart, ushort middlePart, ushort subPart)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(mainPart, (ushort)31);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(middlePart, (ushort)7);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(subPart, (ushort)255);
            _address = (ushort)(mainPart << 11 | middlePart << 8 | subPart);
        }
        public GroupAddressValue(string addressString) => _address = Parse(addressString)._address;

        public static string DefaultFormatProvider { get; set; } = "G3";
        private static char _prefix = '$';
        public static char DefaultHexPrefix { get => _prefix; set => _prefix = value is '$' or 'x' or 'X' ? value : throw new ArgumentException("The prefix is not valid.", nameof(value)); }
        public static GroupAddressValue Empty => default;

        public ushort Address => _address;
        public ushort MainGroupAddress => (ushort)(_address >> 11);
        public ushort MiddleGroupAddress => (ushort)(_address >> 8 & 7);
        public ushort ThreeLevelSubGroupAddress => (ushort)(_address & 255);
        public ushort TwoLevelSubGroupAddress => (ushort)(_address & 2047);
        public string ThreeLevelString => $"{MainGroupAddress}/{MiddleGroupAddress}/{ThreeLevelSubGroupAddress}";
        public string TwoLevelString => $"{MainGroupAddress}/{TwoLevelSubGroupAddress}";
        public string NumericString => _address.ToString(CultureInfo.InvariantCulture);
        public string UpperCaseHexString => AddressText.Hex(_address, "", true);
        public string LowerCaseHexString => AddressText.Hex(_address, "", false);

        /// <summary>The last part of the address in that style.</summary>
        public ushort AddressValue(GroupAddressStyle style) => style switch
        {
            GroupAddressStyle.ThreeLevel => ThreeLevelSubGroupAddress,
            GroupAddressStyle.TwoLevel => TwoLevelSubGroupAddress,
            _ => _address,
        };

        internal string ToString(GroupAddressStyle style) => ToString(style switch { GroupAddressStyle.ThreeLevel => "G3", GroupAddressStyle.TwoLevel => "G2", _ => "G1" });
        public override string ToString() => ToString(DefaultFormatProvider);
        public string ToString(string? format) => format switch
        {
            null or "" or "G1" or "G" => NumericString,
            "G2" => TwoLevelString,
            "G3" => ThreeLevelString,
            "X" => UpperCaseHexString,
            "x" => LowerCaseHexString,
            _ => throw new FormatException($"“{format}” is not a valid group address format."),
        };
        public string ToString(string? format, IFormatProvider? formatProvider) => ToString(format);

        public static bool TryParse(string? addressString, out GroupAddressValue result)
        {
            result = default;
            if (addressString == null) return false;
            if (AddressText.Number(addressString, out var n)) result = new(n);
            else if (AddressText.Parts(addressString, 3) is [var a and < 32, var b and < 8, var c and < 256]) result = new((ushort)a, (ushort)b, (ushort)c);
            else if (AddressText.Parts(addressString, 2) is [var m and < 32, var s and < 2048]) result = new((ushort)m, (ushort)s);
            // 0 is no group address, it means everybody.
            return result._address != 0;
        }

        public static GroupAddressValue Parse(string addressString) => TryParse(addressString, out var r) ? r : throw new ArgumentOutOfRangeException(nameof(addressString), addressString, $"“{addressString}” is not a valid group address.");
        public bool IsThreeLevelGroupAddressString(string addressString) => AddressText.Parts(addressString, 3) is [< 32, < 8, < 256];
        public bool IsTwoLevelGroupAddressString(string addressString) => AddressText.Parts(addressString, 2) is [< 32, < 2048];
        public bool IsInRange(ushort start, ushort end) => _address >= start && _address <= end;
        public bool Equals(GroupAddressValue other) => _address == other._address;
        public override bool Equals(object? obj) => obj is GroupAddressValue g && Equals(g);
        public override int GetHashCode() => _address;
        public static bool operator ==(GroupAddressValue left, GroupAddressValue right) => left._address == right._address;
        public static bool operator !=(GroupAddressValue left, GroupAddressValue right) => left._address != right._address;
        public static bool operator <(GroupAddressValue left, GroupAddressValue right) => left._address < right._address;
        public static bool operator >(GroupAddressValue left, GroupAddressValue right) => left._address > right._address;
        public static bool operator <=(GroupAddressValue left, GroupAddressValue right) => left._address <= right._address;
        public static bool operator >=(GroupAddressValue left, GroupAddressValue right) => left._address >= right._address;
    }

    public partial struct IndividualAddressValue
    {
        private readonly ushort? _address;
        public IndividualAddressValue(ushort? individualAddress) => _address = individualAddress;
        public IndividualAddressValue(ushort areaAddress, ushort lineAddress, ushort deviceAddress) => _address = (ushort)(areaAddress << 12 | lineAddress << 8 | deviceAddress);
        public IndividualAddressValue(ushort? areaAddress, ushort? lineAddress, ushort? deviceAddress) =>
            _address = areaAddress is { } a && lineAddress is { } l && deviceAddress is { } d ? (ushort)(a << 12 | l << 8 | d) : null;

        public bool HasAddress => _address != null;
        public ushort Address => _address ?? throw new NotSupportedException("No individual address is assigned.");
        public ushort AreaAddress => (ushort)(Address >> 12);
        public ushort LineAddress => (ushort)(Address >> 8 & 15);
        public ushort AreaAndLineAddress => (ushort)(Address >> 8);
        public ushort DeviceAddress => (ushort)(Address & 255);
        public override string ToString() => HasAddress ? $"{AreaAddress}.{LineAddress}.{DeviceAddress}" : "-.-.-";
    }

    public partial struct Range
    {
        private readonly ushort _start, _end;

        public Range(ushort start, ushort end)
        {
            if (end < start) throw new ArgumentOutOfRangeException(nameof(end), "The end of the range is lower than the start.");
            (_start, _end) = (start, end);
        }
        public Range(byte mainAddress)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(mainAddress, (byte)31);
            (_start, _end) = ((ushort)(mainAddress << 11), (ushort)(mainAddress << 11 | 2047));
        }
        public Range(byte mainAddress, byte middleAddress)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(mainAddress, (byte)31);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(middleAddress, (byte)7);
            var start = mainAddress << 11 | middleAddress << 8;
            (_start, _end) = ((ushort)start, (ushort)(start | 255));
        }
        public Range(string rangeString) => this = Parse(rangeString);

        public static string DefaultFormatProvider { get; set; } = "[D...D]";
        public static string DefaultHexPrefix { get; set; } = "$";
        public static Range Empty => default;

        public ushort Start => _start;
        public ushort End => _end;
        public bool IsEmpty => _start == 0 && _end == 0;
        public ushort Width => IsEmpty ? (ushort)0 : (ushort)Math.Min(ushort.MaxValue, _end - _start + 1);
        // Nothing has the address 0, so the first range may begin with 1.
        private int First => _start == 1 ? 0 : _start;
        public bool IsMainGroupCompliant => First % 2048 == 0 && _end == First + 2047;
        public bool IsMiddleGroupCompliant => First % 256 == 0 && _end == First + 255;
        public ushort MainGroupAddress => (ushort)(_start >> 11);
        public ushort MiddleGroupAddress => (ushort)(_start >> 8 & 7);

        public bool IsInRange(ushort address) => !IsEmpty && address >= _start && address <= _end;
        public bool IsAddressInRange(ushort address) => IsInRange(address);
        public bool Includes(Range thisRange) => _start <= thisRange._start && _end >= thisRange._end;
        public bool OverlapsWith(Range other) => _start <= other._end && other._start <= _end;
        public bool IsNextToLeft(Range range) => _end + 1 == range._start;
        public bool IsNextToRight(Range range) => range._end + 1 == _start;
        public Range Combine(Range other) => IsEmpty ? other : other.IsEmpty ? this : new(Math.Min(_start, other._start), Math.Max(_end, other._end));
        public Range NextToRight(ushort width, out bool overflow) => FromStartAndWidth((ushort)Math.Min(ushort.MaxValue, _end + 1), width, out overflow);
        public static Range FromStartAndWidth(ushort start, ushort width, out bool overflow)
        {
            var end = start + Math.Max((ushort)1, width) - 1;
            overflow = end > ushort.MaxValue;
            return new(start, (ushort)Math.Min(end, ushort.MaxValue));
        }

        public static bool TryParse(string? rangeString, out Range result)
        {
            result = default;
            var s = rangeString?.Trim().Trim('[', ']', '<', '>', '(', ')') ?? "";
            if (AddressText.Parts(s, 2) is [var main and < 32, var middle and < 8] && s.Contains('/')) result = new((byte)main, (byte)middle);
            else if (Regex.Match(s, @"^(\S+?)\s*(?:\.\.\.|-)\s*(\S+)$") is { Success: true } m && AddressText.Number(m.Groups[1].Value, out var a) && AddressText.Number(m.Groups[2].Value, out var b) && a <= b) result = new(a, b);
            else if (AddressText.Number(s, out var only) && only < 32) result = new((byte)only);
            else return false;
            return true;
        }
        public static Range Parse(string rangeString) => TryParse(rangeString, out var r) ? r : throw new ArgumentOutOfRangeException(nameof(rangeString), rangeString, $"“{rangeString}” is not a valid range.");

        public override string ToString() => $"{_start}-{_end}";
        public string ToString(string? format, IFormatProvider? formatProvider) => ToString(format);
        public string ToString(string? format)
        {
            if (string.IsNullOrEmpty(format)) format = DefaultFormatProvider;
            if (format is "E3" or "B")
            {
                if (IsMainGroupCompliant) return $"{MainGroupAddress}";
                if (IsMiddleGroupCompliant) return $"{MainGroupAddress}/{MiddleGroupAddress}";
                format = DefaultFormatProvider;
            }
            var prefix = format.StartsWith('$') ? "$" : format.StartsWith("0x", StringComparison.Ordinal) ? "0x" : DefaultHexPrefix;
            if (format.StartsWith(prefix, StringComparison.Ordinal)) format = format[prefix.Length..];
            var values = new Queue<ushort>([_start, _end]);
            return Regex.Replace(format, "[DXx]", m => !values.TryDequeue(out var v) ? m.Value : m.Value == "D" ? v.ToString(CultureInfo.InvariantCulture) : AddressText.Hex(v, prefix, m.Value == "X"));
        }

        public bool Equals(Range other) => _start == other._start && _end == other._end;
        public override bool Equals(object? obj) => obj is Range r && Equals(r);
        public override int GetHashCode() => _start << 16 | _end;
        public static bool operator ==(Range left, Range right) => left.Equals(right);
        public static bool operator !=(Range left, Range right) => !left.Equals(right);
        public static bool operator <(Range left, Range right) => left._end < right._start;
        public static bool operator >(Range left, Range right) => left._start > right._end;
    }

    public partial struct MacAddress
    {
        private readonly long _value;
        public MacAddress(byte[] macAddressBytes)
        {
            if (macAddressBytes.Length != 6) throw new ArgumentException("A MAC address must have 6 bytes.", nameof(macAddressBytes));
            foreach (var b in macAddressBytes) _value = _value << 8 | b;
        }
        public MacAddress(string macAddressString) => _value = Parse(macAddressString)._value;
        public static MacAddress None => default;
        public long AddressValue => _value;
        public byte[] AddressBytes { get { var v = _value; return [.. Enumerable.Range(0, 6).Select(i => (byte)(v >> (40 - 8 * i)))]; } }
        public static bool TryParse(string? macAddressString, out MacAddress macAddress)
        {
            macAddress = default;
            var parts = (macAddressString ?? "").Split(':', '-');
            if (parts.Length != 6 || parts.Any(p => p.Length != 2 || !p.All(char.IsAsciiHexDigit))) return false;
            macAddress = new([.. parts.Select(p => Convert.ToByte(p, 16))]);
            return true;
        }
        public static MacAddress Parse(string macAddressString) => TryParse(macAddressString, out var m) ? m : throw new FormatException($"“{macAddressString}” is not a valid MAC address.");
        public override string ToString() => string.Join(':', AddressBytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
        public bool Equals(MacAddress other) => _value == other._value;
        public override bool Equals(object? obj) => obj is MacAddress m && Equals(m);
        public override int GetHashCode() => _value.GetHashCode();
        public static bool operator ==(MacAddress lhs, MacAddress rhs) => lhs._value == rhs._value;
        public static bool operator !=(MacAddress lhs, MacAddress rhs) => lhs._value != rhs._value;
    }

    public partial struct IPConfig
    {
        public IPConfig(IpConfigAssignments assign, IPAddress ipAddress, IPAddress subnetMask, IPAddress defaultGateway, MacAddress macAddress) =>
            (Assign, IpAddress, SubnetMask, DefaultGateway, MacAddress) = (assign, ipAddress, subnetMask, defaultGateway, macAddress);
        public static IPConfig None { get; } = new(default, IPAddress.None, IPAddress.None, IPAddress.None, MacAddress.None);
        public IpConfigAssignments Assign { get; }
        public IPAddress IpAddress { get; }
        public IPAddress SubnetMask { get; }
        public IPAddress DefaultGateway { get; }
        public MacAddress MacAddress { get; }
        private (IpConfigAssignments, IPAddress, IPAddress, IPAddress, MacAddress) All => (Assign, IpAddress, SubnetMask, DefaultGateway, MacAddress);
        public bool Equals(IPConfig other) => All.Equals(other.All);
        public override bool Equals(object? obj) => obj is IPConfig c && Equals(c);
        public override int GetHashCode() => All.GetHashCode();
        public static bool operator ==(IPConfig lhs, IPConfig rhs) => lhs.Equals(rhs);
        public static bool operator !=(IPConfig lhs, IPConfig rhs) => !lhs.Equals(rhs);
    }

    public partial struct LabelValuePair
    {
        public LabelValuePair(string label, object value) => (Label, Value) = (label, value);
        public string Label { get; }
        public object Value { get; }
        public string ValueAsString => Convert.ToString(Value, CultureInfo.CurrentUICulture) ?? "";
        public bool Equals(LabelValuePair other) => Label == other.Label && Equals(Value, other.Value);
        public override bool Equals(object? obj) => obj is LabelValuePair p && Equals(p);
        public override int GetHashCode() => HashCode.Combine(Label, Value);
        public static bool operator ==(LabelValuePair one, LabelValuePair other) => one.Equals(other);
        public static bool operator !=(LabelValuePair one, LabelValuePair other) => !one.Equals(other);
    }

    public static partial class PropTypeExtension
    {
        // From the list of property data types in the KNX standard.
        private static int Bytes(PropType t, bool write) => t switch
        {
            PropType.PDT_CONTROL => write ? 10 : 1,
            PropType.PDT_CHAR or PropType.PDT_UNSIGNED_CHAR or PropType.PDT_BINARY_INFORMATION or PropType.PDT_BITSET8 or PropType.PDT_ENUM8 or PropType.PDT_SCALING => 1,
            PropType.PDT_INT or PropType.PDT_UNSIGNED_INT or PropType.PDT_KNX_FLOAT or PropType.PDT_VERSION or PropType.PDT_BITSET16 => 2,
            PropType.PDT_DATE or PropType.PDT_TIME => 3,
            PropType.PDT_LONG or PropType.PDT_UNSIGNED_LONG or PropType.PDT_FLOAT => 4,
            PropType.PDT_DOUBLE or PropType.PDT_DATE_TIME => 8,
            PropType.PDT_CHAR_BLOCK => 10,
            PropType.PDT_POLL_GROUP_SETTINGS or PropType.PDT_SHORT_CHAR_BLOCK => 5,
            PropType.PDT_ALARM_INFO => 6,
            >= PropType.PDT_GENERIC_01 and <= PropType.PDT_GENERIC_20 => t - PropType.PDT_GENERIC_01 + 1,
            _ => 0,
        };
        public static bool HasByteCount(this PropType propertyType) => Bytes(propertyType, false) > 0;
        public static byte GetByteCount(this PropType propertyType, bool forWriteAccess) =>
            Bytes(propertyType, forWriteAccess) is > 0 and var n ? (byte)n : throw new Exceptions.InvalidArgumentException { Text = $"{propertyType} has no fixed length." };
        public static byte GetByteCountForReadAccess(this PropType propertyType) => propertyType.GetByteCount(false);
        public static byte GetByteCountForWriteAccess(this PropType propertyType) => propertyType.GetByteCount(true);
    }

    public abstract partial class UndoableOperation
    {
        /// <summary>An app makes operations of its own from it.</summary>
        protected UndoableOperation() { }
        public virtual DateTime Timestamp { get; set; } = DateTime.Now;
    }
}
