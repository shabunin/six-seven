using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// What the parts of a project are among those around them. Most are things with an identifier, and two of them are two
/// things. Of others there is only one in each place, such as what holds the parameters of a device, or what the project
/// says of one of its group objects. When two people make one of these at the same moment, it is the same one.
/// </summary>
internal static class ProjectParts
{
    /// <summary>The note of the group objects of a device. It follows from the parameters, so it is never put together from two.</summary>
    public const string Tree = "GroupObjectTree";

    /// <summary>What people make, name and look for.</summary>
    private static readonly HashSet<string> Things = ["Area", "Line", "Segment", "DeviceInstance", "GroupRange", "GroupAddress", "Space", "BuildingPart", "Function", "Trade"];

    /// <summary>They hold other parts, or say something of what they are in. Such a part is made when it is needed for the first time.</summary>
    private static readonly HashSet<string> Holders = ["Topology", "Locations", "Buildings", "GroupAddresses", "GroupRanges", "Trades", "BusAccess", "SplitInfos",
        "ParameterInstanceRefs", "ComObjectInstanceRefs", "AdditionalAddresses", "ChannelInstances", "ModuleInstances", "Arguments", Tree, "BusInterfaces", "Connectors", "IPConfig", "Security", "RfFastAckSlots",
        "UnassignedDevices", "AdditionalGroupAddresses", "ProjectTraces", "HistoryEntries", "ToDoItems", "UserFiles", "DeviceCertificates", "Tags"];

    private static readonly string[][] Orders =
    [
        ["Topology", "Locations", "Buildings", "GroupAddresses", "Trades", "BusAccess", "SplitInfos"],
        ["ParameterInstanceRefs", "ComObjectInstanceRefs", "AdditionalAddresses", "ChannelInstances", "ModuleInstances", Tree, "BinaryData", "IPConfig", "Security", "RfFastAckSlots"],
        ["Area", "UnassignedDevices"],
        ["DeviceInstance", "BusAccess", "AdditionalGroupAddresses"],
        ["ProjectTraces", "HistoryEntries", "ToDoItems", "UserFiles", "AddinData", "DeviceCertificates", "Tags"],
    ];

    public static bool IsThing(XElement e) => Things.Contains(e.Name.LocalName);

    /// <summary>Whether a part only holds others, or says something of what it is in. It comes when it is needed.</summary>
    public static bool IsHolder(XElement e) => Holders.Contains(e.Name.LocalName) || e.Name.LocalName switch
    {
        // What is in these has the same name.
        "AddinData" => e.Attribute("AddinId") == null,
        "BinaryData" => e.Attribute("Id") == null,
        _ => false,
    };

    /// <summary>The thing that something belongs to, or that it is itself.</summary>
    public static XElement? ThingOf(XElement e) => e.AncestorsAndSelf().FirstOrDefault(IsThing);

    // ------------------------------------------------------------ places

    /// <summary>Puts a new part in where the schema has it.</summary>
    public static void Place(XElement to, XElement part)
    {
        if (Follower(to, part) is { } next) next.AddBeforeSelf(part); else to.Add(part);
    }

    /// <summary>What a new part has to stand before; null for the end.</summary>
    public static XElement? Follower(XElement around, XElement part)
    {
        var order = Orders.FirstOrDefault(o => o.Contains(part.Name.LocalName));
        if (order?.Skip(Array.IndexOf(order, part.Name.LocalName) + 1).ToArray() is { Length: > 0 } after) return around.Elements().FirstOrDefault(e => after.Contains(e.Name.LocalName));
        // In the files of products the languages stand behind the rest.
        return part.Name.LocalName != "Languages" && IsOfProducts(around) ? around.Elements().FirstOrDefault(e => e.Name.LocalName == "Languages") : null;
    }

    // ------------------------------------------------------------ what is the same

    private static readonly string[] ProductKeys = ["Id", "RefId", "Identifier", "AttributeName"];

    /// <summary>What an element is known by in the files of products.</summary>
    public static string? ProductKey(XElement e) => ProductKeys.Select(k => (string?)e.Attribute(k)).FirstOrDefault(v => v != null);

    /// <summary>Whether it lies in a file that a manufacturer has made.</summary>
    public static bool IsOfProducts(XElement e) => e.AncestorsAndSelf().Any(a => a.Name.LocalName == "ManufacturerData");

    /// <summary>The attributes that tell a part from the others in the same place. None when there is only one; null when each of them is a thing of its own.</summary>
    private static string[]? KeysOf(XElement e, XElement around) => e.Name.LocalName switch
    {
        "ParameterInstanceRef" or "ComObjectInstanceRef" or "ChannelInstance" or "BusInterface" or "Argument" or "DeviceInstanceRef" => ["RefId"],
        "Send" or "Receive" or "Connector" or "Slot" => ["GroupAddressRefId"],
        "ModuleInstance" => ["Id"],
        "DeviceCertificate" => ["SerialNumber"],
        "UserFile" => ["Filename"],
        // What holds them has the same name.
        "AddinData" => around.Name == e.Name ? ["AddinId", "Name"] : [],
        "BinaryData" => around.Name == e.Name ? ["Id"] : [],
        "ManufacturerData" => [],
        var name when Holders.Contains(name) => [],
        _ => IsOfProducts(around) ? ProductKeys.Where(k => e.Attribute(k) != null).Take(1).ToArray() : null,
    };

    /// <summary>What a part is known by among those around it, for there is only one with that. Null when each of them is a thing of its own.</summary>
    public static string? KeyOf(XElement e, XElement around)
    {
        if (KeysOf(e, around) is not { } keys) return null;
        // The one that a group object sends to has another name than the rest.
        var name = e.Name.LocalName is "Send" or "Receive" ? "Connector" : e.Name.LocalName;
        return keys.Length == 0 ? name : name + " " + string.Join('|', keys.Select(k => Short((string?)e.Attribute(k) ?? "")));
    }

    /// <summary>Whether an attribute only says which one it is.</summary>
    public static bool IsKey(XElement e, XElement around, XName attribute) => attribute.LocalName == "Id" && !IsThing(e) || KeysOf(e, around)?.Contains(attribute.LocalName) == true;

    /// <summary>Notes that are made for the first thing that there is to say of something.</summary>
    private static readonly HashSet<string> Records = ["ParameterInstanceRef", "ComObjectInstanceRef", "ChannelInstance", "BusInterface"];

    /// <summary>Whether a part says nothing yet, and is only there for what will come into it.</summary>
    public static bool IsEmpty(XElement e, XElement around) => !e.HasElements && e.Value.Length == 0 && KeysOf(e, around) is { } keys && (keys.Length == 0 || Records.Contains(e.Name.LocalName))
        && e.Attributes().All(a => a.IsNamespaceDeclaration || IsKey(e, around, a.Name));

    /// <summary>What is known by the same as this one, of all that is in a place.</summary>
    public static XElement? Find(XElement around, XElement like) => KeyOf(like, around) is { } key ? around.Elements().FirstOrDefault(e => KeyOf(e, around) == key) : null;

    /// <summary>Newer files leave out the project in an identifier, and the program where it is that of the device.</summary>
    public static string Short(string id)
    {
        if (id.StartsWith("P-", StringComparison.Ordinal) && id.IndexOf('_') is var i and > 0) return id[(i + 1)..];
        return id.IndexOf("_A-", StringComparison.Ordinal) is var a and > 0 && id.IndexOf('_', a + 1) is var end and > 0 ? id[(end + 1)..] : id;
    }

    // ------------------------------------------------------------ where a part was

    /// <summary>Remembered at a part that was taken out, for what refers to it may still want to change it.</summary>
    private sealed record Home(XElement Around);

    public static void Leave(XElement part, XElement from)
    {
        if (KeysOf(part, from) == null) return;
        part.RemoveAnnotations<Home>();
        part.AddAnnotation(new Home(from));
    }

    /// <summary>What a part is in, or was in before it was taken out.</summary>
    public static XElement? HomeOf(XElement part) => part.Parent ?? part.Annotation<Home>()?.Around;

    // ------------------------------------------------------------ what refers to things

    /// <summary>The thing that a part is only a name of: a device in a room, a group address of a function.</summary>
    public static string? Named(XElement e) => e.Name.LocalName switch
    {
        "DeviceInstanceRef" or "GroupAddressRef" => (string?)e.Attribute("RefId"),
        _ => (string?)e.Attribute("GroupAddressRefId"),
    };

    /// <summary>The things that an attribute names.</summary>
    public static string[] Named(string attribute, string? value) => value is { Length: > 0 } && attribute is "Links" or "DefaultLine" or "DefaultGroupRange" ? value!.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];

    /// <summary>All things that an element names itself.</summary>
    public static IEnumerable<string> NamedBy(XElement e)
    {
        if (Named(e) is { } id) yield return id;
        for (var a = e.FirstAttribute; a != null; a = a.NextAttribute) foreach (var n in Named(a.Name.LocalName, a.Value)) yield return n;
    }

    /// <summary>All things that are named somewhere in a part.</summary>
    public static IEnumerable<string> AllNamed(XElement part) => part.DescendantsAndSelf().SelectMany(NamedBy);

    // ------------------------------------------------------------ what it was like

    /// <summary>What a part is like now. There is no copy of the things: they may be big, and what others do to them is noted by their identifiers. The files of products are only added to.</summary>
    public static XElement? CopyOf(XNode part) => part is XElement e && !IsThing(e) && e.Name.LocalName != Tree && !IsOfProducts(e) ? new(e) : null;

    /// <summary>Whether two say the same. The order of attributes does not matter.</summary>
    public static bool IsSame(XElement a, XElement b) => a.Name == b.Name && a.Attributes().Count(IsSaid) == b.Attributes().Count(IsSaid) && a.Attributes().Where(IsSaid).All(x => (string?)b.Attribute(x.Name) == x.Value)
        && (a.HasElements || b.HasElements ? a.Elements().Count() == b.Elements().Count() && a.Elements().Zip(b.Elements()).All(p => IsSame(p.First, p.Second)) : a.Value == b.Value);

    private static bool IsSaid(XAttribute a) => !a.IsNamespaceDeclaration;
}
