using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.TryApps;

/// <summary>Take an independent copy of the expected state before the writer sees it.</summary>
internal sealed class ProjectSnapshot
{
    internal static Dictionary<string, string> DeviceSettings(Host.ProjectWorkspace workspace) => DeviceSettings(workspace.Model);
    internal static ProjectSnapshot Take(Host.ProjectWorkspace workspace) => Take(workspace.Model);
    internal Dictionary<string, string> Entries { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);
    internal int Links { get; private set; }

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // The second process compares the project before any vendor code receives the device.
    internal string Fingerprint() => Digest(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
    {
        Entries = Entries.OrderBy(p => p.Key, StringComparer.Ordinal),
        Settings = Settings.OrderBy(p => p.Key, StringComparer.Ordinal)
    }));

    internal static Dictionary<string, string> DeviceSettings(Model model)
    {
        var device = model.Project.DefaultInstallation.AllDevices.Of<Device>().Single();
        var values = model.File.Configuration(device.Xml)!.Values().ToDictionary(p => "parameter " + p.Key, p => p.Value);
        // A DCA can edit the label on a communication object independently of its parameters.
        foreach (var obj in device.Xml.Descendants(device.Xml.Name.Namespace + "ComObjectInstanceRef"))
            if (obj.Attribute("RefId") is { } id && obj.Attribute("Text") is { } label)
                values.Add("communication object text " + id.Value, label.Value);
        foreach (var b in device.BinaryDatas.Of<DeviceBinaryData>())
            values["binary " + b.Id] = b.Data is { } data ? Digest(data) : "unset";
        foreach (var a in device.Xml.Attributes().Where(a => a.Name.LocalName is "Name" or "Description" or "Comment" or "OverwriteCustomerAdjustableParameters" or "CompletionStatus"))
            values["device " + a.Name.LocalName] = a.Value;
        return values;
    }

    private static string Xml(XDocument document, bool information)
    {
        // Materialize implicit namespace declarations just as the XML writer will.
        var xml = XDocument.Parse(document.ToString(SaveOptions.DisableFormatting));
        // Save updates this timestamp. The order of attributes has no bearing on the project.
        if (information) xml.Descendants().First(e => e.Name.LocalName == "ProjectInformation").Attribute("LastModified")?.Remove();
        foreach (var e in xml.Descendants())
        {
            var ordered = e.Attributes().OrderBy(a => a.Name.ToString(), StringComparer.Ordinal).ToArray();
            e.ReplaceAttributes(ordered);
        }
        return Digest(Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting)));
    }

    internal static ProjectSnapshot Take(Model model)
    {
        var copy = new ProjectSnapshot();
        var file = model.File;
        var installation = model.Project.DefaultInstallation;
        var device = installation.AllDevices.Of<Device>().Single();
        var data = file.Archive.NameOf(file.Data.Document!);
        var info = file.Archive.NameOf(file.Information.Document!);
        foreach (var name in file.Archive.Names)
        {
            // Generated fixtures have no ETS signature. Compare all catalog files, opaque data and attachments byte for byte.
            copy.Entries[name] = name == data ? Xml(file.Data.Document!, false)
                : name == info ? Xml(file.Information.Document!, true) : Digest(file.Archive.Read(name)!);
        }
        foreach (var p in DeviceSettings(model)) copy.Settings.Add(p.Key, p.Value);
        copy.Settings.Add("device identity", device.Id + "/" + device.Hardware2Program?.ApplicationProgram?.Id);
        foreach (var group in installation.AllGroupAddresses.Of<GroupAddress>())
        {
            copy.Settings.Add("group " + group.Address, string.Join(" ", group.Connectors.Of<Connector>()
                .Select(c => $"{c.Parent.Id}/{c.Send}").Order(StringComparer.Ordinal)));
            copy.Links++;
        }
        return copy;
    }

    internal static string[] Changes(Dictionary<string, string> expected, Dictionary<string, string> actual) =>
        expected.Keys.Union(actual.Keys).Where(k => expected.GetValueOrDefault(k) != actual.GetValueOrDefault(k)).Order(StringComparer.Ordinal).ToArray();

    internal string[] Differences(ProjectSnapshot other) => [.. Changes(Entries, other.Entries), .. Changes(Settings, other.Settings)];

    internal string[] CatalogChanges(ProjectSnapshot other) =>
        Changes(Entries, other.Entries).Where(n => !n.StartsWith("P-", StringComparison.OrdinalIgnoreCase)).ToArray();
}
