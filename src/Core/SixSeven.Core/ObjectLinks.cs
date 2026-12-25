using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>The links of a group object to group addresses. Newer files have them in one attribute, and older ones in elements.</summary>
internal static class ObjectLinks
{
    /// <summary>The identifiers in an attribute, in the short form.</summary>
    public static List<string> Split(string? list) => [.. (list ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ProjectParts.Short)];

    /// <summary>All links as short identifiers. The object sends to the first one.</summary>
    public static List<string> Of(XElement record) => [.. DeviceImage.Links(record).Select(ProjectParts.Short)];

    public static string Of(string? id) => ProjectParts.Short(id ?? "");

    /// <summary>The links that only one of two lists has.</summary>
    public static IEnumerable<string> Between(string? from, string? to)
    {
        var (a, b) = (Split(from), Split(to));
        return a.Except(b).Concat(b.Except(a));
    }

    public static void Set(KnxProject file, XElement record, IReadOnlyList<string> links)
    {
        if (record.Attribute("Links") != null || file.SchemaVersion >= 20 && record.Element(file.Ns + "Connectors") == null)
        {
            record.SetAttributeValue("Links", links.Count == 0 ? null : string.Join(' ', links));
            return;
        }
        // All of them are written anew, as everywhere in the program.
        var all = file.Container(record, "Connectors");
        var known = all.Elements().GroupBy(e => Of((string?)e.Attribute("GroupAddressRefId"))).ToDictionary(g => g.Key, g => g.First().Attributes().Select(a => new XAttribute(a)).ToArray());
        all.RemoveNodes();
        foreach (var (id, i) in links.Select((id, i) => (id, i)))
            all.Add(new XElement(file.Ns + (i == 0 ? "Send" : "Receive"), known.TryGetValue(id, out var said) ? said : [new XAttribute("GroupAddressRefId", (string?)file.Find(id)?.Attribute("Id") ?? id)]));
        if (links.Count == 0) all.Remove();
    }

    /// <summary>The links that an object has when somebody has changed them, and somebody else has changed them too.</summary>
    /// <param name="from">What the first one saw.</param>
    /// <param name="to">What they want.</param>
    /// <param name="now">What it is now.</param>
    /// <param name="isFirst">The object shall send to the first one that they want, also when it had no links before.</param>
    public static List<string> Meet(List<string> from, List<string> to, List<string> now, bool isFirst)
    {
        if (now.SequenceEqual(from)) return to;
        var all = now.Where(l => to.Contains(l) || !from.Contains(l)).ToList();
        for (var i = to.Count - 1; i >= 0; i--)
        {
            if (from.Contains(to[i]) || all.Contains(to[i])) continue;
            var next = to.Skip(i + 1).Select(l => all.IndexOf(l)).FirstOrDefault(n => n >= 0, -1);
            if (next < 0) all.Add(to[i]); else all.Insert(next, to[i]);
        }
        // They were put into another order.
        if (!from.Where(to.Contains).SequenceEqual(to.Where(from.Contains))) all = [.. to.Where(all.Contains), .. all.Except(to)];
        else if ((from.Count > 0 || isFirst) && to.Count > 0 && !from.Contains(to[0])) { all.Remove(to[0]); all.Insert(0, to[0]); }
        return all;
    }
}
