using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>What becomes of the links that a device has already.</summary>
public enum LinkRule { None, Add, Replace }

/// <summary>Gives what one device has to others that are there already: its parameters, the texts and flags of its group objects, and its links.</summary>
internal sealed class PasteOnto
{
    /// <summary>Where the values of the parameters are, and what follows from them.</summary>
    private static readonly string[] Parts = ["ParameterInstanceRefs", "ModuleInstances", "GroupObjectTree", "BinaryData"];
    private static readonly string[] Settings = ["Text", "FunctionText", "Description", "Priority", "DatapointType", "ReadFlag", "WriteFlag", "CommunicationFlag", "TransmitFlag", "UpdateFlag", "ReadOnInitFlag"];

    public required Device From { get; init; }
    public required IReadOnlyList<Device> To { get; init; }
    public bool Parameters { get; init; }
    public bool Texts { get; init; }
    public LinkRule Links { get; init; }

    public static bool CanPaste(IReadOnlyList<DomObject> from, IReadOnlyList<DomObject> to) =>
        from is [Device d] && d.IsInProject() && to.Count > 0 && to.All(t => t is Device o && o != d && o.Installation == d.Installation);

    public static bool IsSame(Device a, Device b) => a.Hardware2Program?.ApplicationProgram is { } p && p.Id == b.Hardware2Program?.ApplicationProgram?.Id;

    /// <returns>How many links were made, and how many had no group object to go to.</returns>
    public (int Made, int Left) Make() => From.Edit("Paste onto devices", () =>
    {
        if (Parameters && To.FirstOrDefault(d => !IsSame(From, d)) is { } other)
            throw new ValueException($"{other.IndividualAddressString} {ProjectTree.NameOf(other)} has another application program. Only links and texts can be pasted onto it.");
        var (made, left) = (0, 0);
        foreach (var d in To)
        {
            if (Parameters) Configure(d);
            var isSame = IsSame(From, d);
            var objects = d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().ToList();
            foreach (var o in From.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().ToList())
            {
                var groups = o.Connectors.Of<Connector>().Select(c => c.GroupAddress).ToList();
                if (objects.Find(t => (isSame ? t.ReferenceId() == o.ReferenceId() : t.Number == o.Number) && t.ObjectSize == o.ObjectSize) is not { } to)
                {
                    if (Links != LinkRule.None) left += groups.Count;
                    continue;
                }
                if (Texts)
                    foreach (var name in Settings)
                        if ((string?)o.Element().Attribute(name) is var value && value != (string?)to.Element().Attribute(name)) to.Set(name, value);
                if (Links == LinkRule.None) continue;
                var had = to.Connectors.Of<Connector>().Select(c => c.GroupAddress).ToList();
                if (Links == LinkRule.Replace && !had.SequenceEqual(groups))
                {
                    if (had.Count > 0) to.Unlink(had);
                    had.Clear();
                }
                var missing = groups.Except(had).ToList();
                if (missing.Count > 0) to.Link(missing);
                made += missing.Count;
            }
        }
        return (made, left);
    });

    private void Configure(Device d)
    {
        var model = d.Workspace();
        HashSet<string> Objects() => model.File.Configuration(d.Element())?.Shown().ObjectSet ?? [];
        var objects = Objects();
        var installation = d.Element().Ancestors().First(e => e.Name.LocalName == "Installation");
        foreach (var name in Parts)
        {
            var (old, wanted) = (d.Element().Element(model.Ns + name), From.Element().Element(model.Ns + name));
            if (old == null && wanted == null || old != null && wanted != null && XNode.DeepEquals(old, wanted)) continue;
            // The data of apps have files too, which go with them.
            if (old != null && name == "BinaryData") model.Remove(old.Elements());
            old?.Remove();
            if (wanted == null) continue;
            var copy = model.Copy(wanted, installation, (From.Id, d.Id));
            var place = model.Container(d.Element(), name);
            foreach (var a in copy.Attributes()) place.SetAttributeValue(a.Name, a.Value);
            place.Add(copy.Nodes());
        }
        d.Begin();
        KnxProject.Changed(d.Element(), "ParametersLoaded");
        if (!objects.SetEquals(Objects())) KnxProject.Changed(d.Element(), "CommunicationPartLoaded");
    }
}
