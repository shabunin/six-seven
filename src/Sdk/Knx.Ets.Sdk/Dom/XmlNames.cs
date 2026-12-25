using SixSeven.Core;
using System.Collections;
using System.Drawing;
using System.Globalization;
using System.Net;
using System.Xml.Linq;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;

namespace Knx.Ets.Sdk;

/// <summary>Which class stands for which element, and where the collections have their elements (from xml-map.txt).</summary>
internal static partial class XmlNames
{
    private static readonly Dictionary<string, Type> Types, ParameterTypes;
    private static readonly ILookup<(Type, string), string> Properties;

    // Not at the fields: the tables are in another file, and their fields may be set later than the ones here.
    static XmlNames()
    {
        Types = All.ToDictionary(a => a.Element, a => a.Type);
        Properties = Renamed.ToLookup(r => (r.Owner, r.Attribute[(r.Attribute.LastIndexOf('/') + 1)..]), r => r.Property);
        ParameterTypes = typeof(ParameterType).Assembly.GetTypes().Where(t => t.BaseType == typeof(ParameterType)).ToDictionary(t => t.Name["Parameter".Length..]);
        ParameterTypes["TypeRawData"] = typeof(ParameterTypeRaw);
    }

    public static Type? TypeOf(XElement e)
    {
        var name = e.Name.LocalName;
        bool Has(XElement? x, string child) => x?.Elements().Any(c => c.Name.LocalName == child) == true;
        switch (name)
        {
            case "Parameter":
                if (e.Parent?.Name.LocalName == "Union") return Has(e.Parent, "Property") ? typeof(UnionPropertyParameter) : typeof(UnionMemoryParameter);
                return Has(e, "Memory") ? typeof(MemoryParameter) : Has(e, "Property") ? typeof(PropertyParameter) : typeof(Parameter);
            case "ParameterType": return e.Elements().Select(c => ParameterTypes.GetValueOrDefault(c.Name.LocalName)).FirstOrDefault(t => t != null) ?? typeof(ParameterTypeNone);
            case "Baggage": return e.Parent?.Parent?.Name.LocalName == "Product" ? typeof(ProductBaggage) : typeof(Baggage);
            case "BinaryData": return e.Parent?.Parent?.Name.LocalName == "Static" ? typeof(ApplicationBinaryData) : typeof(DeviceBinaryData);
            case "Address": return typeof(AdditionalDeviceAddressInfo);
            case "Connector" when e.Parent?.Parent?.Name.LocalName == "BusInterface": return typeof(BusInterfaceConnector);
            case "BusInterface" when e.Parent?.Parent?.Name.LocalName == "DeviceInstance": return typeof(BusInterface);
            case "Slot": return typeof(RfFastAckSlot);
            case "Project": return typeof(Project.Project);
            default: return Types.GetValueOrDefault(name);
        }
    }

    /// <summary>The property of a class that shows an attribute.</summary>
    public static IEnumerable<string> PropertiesOf(Type type, string attribute)
    {
        var found = Properties[(type, attribute)];
        return found.Any() ? found : [attribute];
    }

    /// <summary>The first collection of a class that is wanted, and where it has its elements.</summary>
    public static (Type Collection, string Path)? PlaceOf(Type owner, Func<Type, bool> wanted)
    {
        foreach (var p in Places) if (p.Owner == owner && wanted(p.Collection)) return (p.Collection, p.Path);
        return null;
    }

    /// <summary>The elements at A/B//C, or at one of several such paths with | between them.</summary>
    public static IEnumerable<XElement> Select(XElement from, string path) => path.Split('|').SelectMany(p =>
    {
        IEnumerable<XElement> here = [from];
        var deep = false;
        foreach (var step in p.Split('/'))
        {
            if (step.Length == 0) { deep = true; continue; }
            var all = deep;
            here = here.SelectMany(e => (all ? e.Descendants() : e.Elements()).Where(c => c.Name.LocalName == step));
            deep = false;
        }
        return here;
    });
}

/// <summary>Values as the files of ETS write them.</summary>
internal static class XmlValue
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static T Parse<T>(string text, T absent) => Parse(text, typeof(T)) is { } v ? (T)v : absent;

    public static object? Parse(string text, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return text;
        if (type == typeof(bool)) return text is "true" or "1" or "Enabled";
        if (type.IsEnum) return ParseEnum(text, type);
        if (text.Length == 0) return type == typeof(byte[]) ? Array.Empty<byte>() : null;
        try
        {
            return type.Name switch
            {
                nameof(DateTime) => DateTime.Parse(text, Inv, DateTimeStyles.RoundtripKind),
                nameof(Guid) => Guid.Parse(text),
                "Byte[]" => Convert.FromBase64String(text),
                nameof(CultureInfo) => CultureInfo.GetCultureInfo(text),
                nameof(IPAddress) => IPAddress.Parse(text),
                nameof(Version) => Version.Parse(text),
                nameof(Color) => text is ['#', _, _, _, _, _, _] ? Color.FromArgb(0xFF, Color.FromArgb(int.Parse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, Inv))) : null,
                _ => Convert.ChangeType(text, type, Inv),
            };
        }
        catch (Exception e) when (e is FormatException or OverflowException or CultureNotFoundException) { return null; }
    }

    // "14 Bytes" is Size14Bytes, and "DPT 11" is DPT11.
    private static object? ParseEnum(string text, Type type) =>
        Enum.TryParse(type, text.Replace(" ", "").Replace('-', '_'), true, out var v) && (Enum.IsDefined(type, v) || type.IsDefined(typeof(FlagsAttribute), false)) ? v
        : Enum.TryParse(type, "Size" + text.Replace(" ", ""), true, out v) ? v : null;

    public static string? Format(object? value, string name = "") => value switch
    {
        null => null,
        string s => XmlText.Clean(s),
        bool b when name.EndsWith("Flag", StringComparison.Ordinal) => b ? "Enabled" : "Disabled",
        bool b => b ? "true" : "false",
        DateTime t => t.ToString("o", Inv),
        byte[] b => Convert.ToBase64String(b),
        CultureInfo c => c.Name,
        Color c => $"#{c.R:X2}{c.G:X2}{c.B:X2}",
        IFormattable f when !value.GetType().IsEnum => f.ToString(null, Inv),
        _ => value.ToString(),
    };
}
