using System.Text.RegularExpressions;

namespace SixSeven.SdkGen;

/// <summary>
/// Says which properties of the SDK are attributes and elements of the files of a project (xml-map.txt), so that
/// their bodies can be written by the generator. What needs thought is written by hand instead.
/// </summary>
public sealed class XmlMap
{
    private readonly Dictionary<(string Type, string Property), string> _bodies = [];

    /// <summary>Which class stands for which element.</summary>
    public List<(string Element, string Type)> Elements { get; } = [];
    public IEnumerable<(string Type, string Property)> All => _bodies.Keys;
    /// <summary>The properties that have another name than their attribute.</summary>
    public IEnumerable<(string Type, string Property, string Attribute)> Renamed => Entries('@').Select(e => (e.Type, e.Property, e.Text.Split('=')[0])).Concat(Entries('>'));
    /// <summary>The collections, and where their elements are.</summary>
    public IEnumerable<(string Type, string Property, string Path)> Places => Entries('<');

    private IEnumerable<(string Type, string Property, string Text)> Entries(char sign) =>
        _bodies.Where(b => b.Value[b.Key.Property.Length..].StartsWith(sign)).Select(b => (b.Key.Type, b.Key.Property, b.Value[(b.Key.Property.Length + 1)..]));

    private XmlMap(IEnumerable<string> lines)
    {
        string? type = null;
        foreach (var raw in lines)
        {
            var line = raw.Split('#')[0];
            if (line.Trim().Length == 0) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!char.IsWhiteSpace(line[0]))
            {
                type = parts[0];
                foreach (var e in parts.Skip(1)) Elements.Add((e, type));
                continue;
            }
            foreach (var p in parts) _bodies[(type!, Regex.Match(p, @"^\w+").Value)] = p;
        }
    }

    public static XmlMap Read(string file) => new(File.Exists(file) ? File.ReadAllLines(file) : []);

    /// <summary>The bodies of the getter and of the setter, or null where the map does not know the property.</summary>
    public (string Get, string Set)? Body(ApiType type, string property, string valueType, bool isCollection, bool isObject)
    {
        if (_bodies.TryGetValue((type.Name, property), out var entry))
        {
            var rest = entry[property.Length..];
            if (rest.StartsWith('<')) return ($"Items<{valueType}>(\"{rest[1..]}\")", "");
            if (rest.StartsWith('>')) return ($"Ref<{valueType}>(\"{rest[1..]}\")", $"SetRef(\"{rest[1..]}\", value)");
            var equals = rest.IndexOf('=');
            var absent = equals < 0 ? "" : ", " + rest[(equals + 1)..];
            var name = equals < 0 ? rest : rest[..equals];
            name = name.StartsWith('@') ? name[1..] : property;
            return ($"Get<{valueType}>(\"{name}\"{absent})", $"Set(\"{name}\", value)");
        }
        if (!isCollection && !isObject) return null;
        if (property == "ParentCollection") return ($"Within<{valueType}>()", "");
        if (property.StartsWith("Parent", StringComparison.Ordinal) && char.IsUpper(valueType[0]) && !valueType.StartsWith("IGroup", StringComparison.Ordinal)) return ($"Up<{valueType}>()", "");
        return null;
    }
}
