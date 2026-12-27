using System.Xml.Linq;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A device to take the program and the settings from. It may be in another project, or only in memory.</summary>
internal sealed class DeviceSource : IDisposable
{
    private readonly bool _isOwn;

    private DeviceSource(ProjectWorkspace model, Device device, bool isOwn) => (Model, Device, _isOwn) = (model, device, isOwn);

    public ProjectWorkspace Model { get; }
    public Device Device { get; }

    public static DeviceSource Of(Device device) => new(device.Workspace(), device, false);

    /// <summary>A new device of a product, with the usual parameters. The project itself is not touched.</summary>
    public static DeviceSource Of(ProjectWorkspace model, CatalogEntry product)
    {
        var m = Empty(model, product.Name);
        try
        {
            using var other = product.File.Length > 0 ? KnxArchive.Open(product.File) : null;
            m.File.Import(other ?? model.File.Archive, product.Id);
            var item = m.Find(product.Id) as Knx.Ets.Sdk.Product.CatalogItem ?? throw new ValueException($"{product.Name} is no longer in its product file.");
            return new(m, m.Project.DefaultInstallation.AllDevices.Add(item, 1, AddressAllocations.FirstFree).First(), true);
        }
        catch { m.File.Dispose(); throw; }
    }

    /// <summary>The device that a file of the template library has.</summary>
    public static DeviceSource Open(string file)
    {
        var m = new ProjectWorkspace(KnxProject.Open(file));
        if (m.Project.DefaultInstallation.AllDevices.Of<Device>().FirstOrDefault() is { } device) return new(m, device, true);
        m.File.Dispose();
        throw new ValueException("The file contains no device.");
    }

    /// <summary>A project with nothing in it, which speaks the language of another one and has its master data.</summary>
    public static ProjectWorkspace Empty(ProjectWorkspace like, string name) =>
        new(KnxProject.Create(name, like.File.Archive.Read("knx_master.xml") ?? throw new ValueException("The project has no master data."))) { Language = like.Language };

    public void Dispose() { if (_isOwn) Model.File.Dispose(); }
}

/// <summary>Takes the program and the settings of a device over to another one, which may be in another project.</summary>
internal static class DeviceSettings
{
    private static readonly string[] Parts = ["ParameterInstanceRefs", "ComObjectInstanceRefs", "ModuleInstances", "ChannelInstances", "GroupObjectTree", "BinaryData"];

    /// <summary>Brings the product of a device into a project, unless it is there.</summary>
    /// <returns>Its item in the catalog, or nothing when no catalog has it.</returns>
    public static string? Import(KnxProject to, KnxProject from, XElement device)
    {
        var (product, program) = ((string?)device.Attribute("ProductRefId") ?? throw new ValueException("The device has no product."), (string?)device.Attribute("Hardware2ProgramRefId"));
        var item = from.Archive.Document($"{product.Split('_')[0]}/Catalog.xml")?.Descendants().Where(e => e.Name.LocalName == "CatalogItem" && (string?)e.Attribute("ProductRefId") == product)
            .OrderBy(e => (string?)e.Attribute("Hardware2ProgramRefId") == program ? 0 : 1).Select(e => (string)e.Attribute("Id")!).FirstOrDefault();
        if (to == from) return item;
        if (item != null) to.Import(from.Archive, item);
        // The catalog may not have this version of the program, but the hardware has.
        if (to.FindProduct(product) == null || program != null && to.FindProduct(program) == null) to.ImportHardware(from.Archive, product[..product.IndexOf("_P-", StringComparison.Ordinal)]);
        return item;
    }

    /// <summary>Gives a device the program and the settings of another. Its links go, and everything that says where and which one it is stays.</summary>
    public static void Copy(ProjectWorkspace to, XElement device, KnxProject from, XElement source)
    {
        Import(to.File, from, source);
        foreach (var name in new[] { "ProductRefId", "Hardware2ProgramRefId" }) device.SetAttributeValue(name, (string?)source.Attribute(name));
        foreach (var e in device.Elements().Where(e => Parts.Contains(e.Name.LocalName)).ToList()) to.Remove([e]);
        var (old, own, installation) = ((string)source.Attribute("Id")!, (string)device.Attribute("Id")!, device.Ancestors().First(e => e.Name.LocalName == "Installation"));
        var ids = new Dictionary<string, string>();
        foreach (var part in source.Elements().Where(e => Parts.Contains(e.Name.LocalName)))
        {
            var copy = new XElement(part);
            foreach (var e in copy.DescendantsAndSelf().ToList())
            {
                e.Name = to.Ns + e.Name.LocalName;
                if (e.Name.LocalName == "Connectors") { e.Remove(); continue; }
                e.SetAttributeValue("Links", null);
                if (e.Attribute("Puid") != null) e.SetAttributeValue("Puid", to.File.NewPuid());
                if ((string?)e.Attribute("Id") is not { } id || !id.StartsWith(from.Id, StringComparison.Ordinal) && e.Name.LocalName != "BinaryData") continue;
                var last = id[(id.LastIndexOf('_') + 1)..];
                if (e.Name.LocalName != "BinaryData") ids[id] = KnxProject.NameInCopy(id, old, own) ?? to.File.NewId(installation, last[..last.IndexOf('-')]);
                else
                {
                    // What an app keeps with a device is named after it, and lies in a file of that name.
                    if ((string?)e.Attribute("DoNotCopy") is "true" or "1" || KnxProject.NameInCopy(id, old, own) is not { } named) { e.Remove(); continue; }
                    ids[id] = named;
                    if (from.Archive.Read(from.BinaryFile(id)) is { } data) to.File.SetFile(to.File.BinaryFile(ids[id]), data);
                }
                e.SetAttributeValue("Id", ids[id]);
            }
            foreach (var a in copy.DescendantsAndSelf().Attributes().Where(a => ids.ContainsKey(a.Value)).ToList()) a.Value = ids[a.Value];
            // An object of which only the links were told has nothing to tell any more.
            copy.Elements().Where(e => e.Name.LocalName == "ComObjectInstanceRef" && !e.HasElements && e.Attributes().All(a => a.Name.LocalName == "RefId")).Remove();
            if (!copy.HasElements && !copy.HasAttributes) continue;
            var place = to.Container(device, copy.Name.LocalName);
            place.ReplaceAttributes(copy.Attributes());
            place.Add(copy.Nodes());
        }
    }
}
