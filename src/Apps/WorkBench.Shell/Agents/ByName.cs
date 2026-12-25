using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Finds things of a project by what an agent calls them: an address, a name, or the identifier that a script has told it.</summary>
internal static class ByName
{
    private const int MostNamed = 12;

    public static string NameOf(DomObject o) => Chosen.NameOf(o);

    /// <exception cref="ValueException">There is none, or several have that name.</exception>
    public static DomObject Find(ProjectWorkspace project, string name)
    {
        name = name.Trim();
        if (project.Find(name) is { } known) return known;
        var devices = project.Project.DevicesBelow();
        if (KnxAddress.TryIndividual(name, out var at) && name.Contains('.', StringComparison.Ordinal))
            return devices.FirstOrDefault(d => d.IndividualAddress is { } its && (ushort)its == at) ?? throw new ValueException($"There is no device {name} in the project.");
        var groups = project.Project.Installations.Of<Installation>().SelectMany(i => i.GroupAddressesByNumber().Values);
        if (KnxAddress.TryGroup(name, out var group) && name.Contains('/', StringComparison.Ordinal))
            return groups.FirstOrDefault(g => (ushort)g.Address == group) ?? throw new ValueException($"There is no group address {name} in the project.");
        return One(name, [.. devices.Where(d => IsCalled(d, name)), .. groups.Where(g => PanelThing.IsSame(g.Name ?? "", name))]);
    }

    /// <summary>The same for a device.</summary>
    /// <exception cref="ValueException">There is none, or several have that name.</exception>
    public static Device Device(ProjectWorkspace project, string name)
    {
        var devices = project.Project.DevicesBelow().Where(d => IsCalled(d, name.Trim())).ToList<DomObject>();
        return (devices.Count > 0 ? One(name, devices) : Find(project, name)) as Device ?? throw new ValueException($"{name} is no device.");
    }

    private static bool IsCalled(Device d, string name) => PanelThing.IsSame(d.Name ?? "", name) || PanelThing.IsSame(ProjectTree.NameOf(d), name) || PanelThing.IsSame(NameOf(d), name);

    private static DomObject One(string name, List<DomObject> all) => all.Count switch
    {
        1 => all[0],
        0 => throw new ValueException($"There is no \"{name}\" in the project."),
        _ => throw new ValueException($"\"{name}\" is there {all.Count} times: {string.Join(", ", all.Take(MostNamed).Select(NameOf))}{(all.Count > MostNamed ? " and more" : "")}. Say by its address which one."),
    };
}
