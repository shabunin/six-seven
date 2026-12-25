using System.Collections.Concurrent;

namespace SixSeven.Core;

/// <summary>
/// What a change is called that nobody has given a name. It is made of what was called: LineCollection.Add is Add line,
/// and Device.Name is Change name of device. The user reads it in the list of steps, and so do others in a session.
/// </summary>
public static class StepNames
{
    private static readonly ConcurrentDictionary<string, string> Known = new(new Dictionary<string, string>
    {
        ["Segment.Link"] = "Move devices to line",
        ["UnassignedDevices.Move"] = "Take devices from their lines",
        ["Area.Move"] = "Move lines",
        ["Line.Move"] = "Move segments",
        ["Line.AdditionalGroupAddresses"] = "Change filter of line",
        ["BuildingPart.Link"] = "Put devices into room",
        ["BuildingPart.Unlink"] = "Take devices out of room",
        ["BuildingPart.Move"] = "Move rooms",
        ["Trade.Link"] = "Put devices into trade",
        ["Trade.Unlink"] = "Take devices out of trade",
        ["Trade.Move"] = "Move trades",
        ["GroupRange.Move"] = "Move group addresses",
        ["Connector.Send"] = "Change sending address",
    });

    /// <summary>What the SDK calls something, where people have another word for it.</summary>
    private static readonly Dictionary<string, string> Things = new()
    {
        ["ComObjectInstanceRef"] = "group object", ["Connector"] = "link", ["BuildingPart"] = "room", ["BuildingFunction"] = "function", ["ToDoItem"] = "to-do item",
        ["ProjectHistory"] = "history entry", ["ProjectTrace"] = "log entry", ["AddinData"] = "data of app", ["DeviceBinaryData"] = "data of app", ["UserFile"] = "file",
        ["BusInterface"] = "tunnel", ["AdditionalDeviceAddressInfo"] = "tunnel addresses", ["UnassignedDevices"] = "device",
    };

    public static string Of(string name) => Known.GetOrAdd(name, static n =>
    {
        // Whoever has given it a name knows best.
        if (n.Split('.') is not [{ Length: > 0 } type, { Length: > 0 } what] || n.Contains(' ')) return n;
        if (type.EndsWith("Collection", StringComparison.Ordinal)) type = type[..^10];
        var thing = Things.GetValueOrDefault(type) ?? Words(type);
        return what is "Add" or "Copy" or "Delete" or "Link" or "Unlink" or "Move" ? $"{what} {thing}" : $"Change {Words(what[(what.LastIndexOf('/') + 1)..])} of {thing}";
    });

    /// <summary>IpConfig is IP config.</summary>
    private static string Words(string name) =>
        string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]) ? $" {char.ToLowerInvariant(c)}" : $"{(i == 0 || !char.IsUpper(name[i - 1]) ? char.ToLowerInvariant(c) : c)}")).Replace("ip ", "IP ", StringComparison.Ordinal);
}
