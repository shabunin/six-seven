using System.Runtime.CompilerServices;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

/// <summary>Where group addresses are used in functions of rooms. The project keeps that at the functions, and here it can be asked for an address.</summary>
internal static class Functions
{
    internal sealed record Use(BuildingPart Part, BuildingFunction Function, GroupAddressRef Reference);

    private sealed class Index { public int Version = -1; public ILookup<string, Use>? Uses; }
    private static readonly ConditionalWeakTable<ProjectWorkspace, Index> Known = [];

    /// <summary>The functions that an address is in.</summary>
    public static IEnumerable<Use> Of(GroupAddress g)
    {
        var m = g.Workspace();
        var index = Known.GetOrCreateValue(m);
        if (index.Version != m.Version || index.Uses == null)
            (index.Uses, index.Version) = (m.Project.Installations.Of<Installation>().SelectMany(i => i.Buildings.Of<BuildingPart>()).SelectMany(Uses).ToLookup(u => u.Id, u => u.Use), m.Version);
        return index.Uses[g.Id];

        static IEnumerable<(string Id, Use Use)> Uses(BuildingPart b) =>
            b.BuildingFunctions.Of<BuildingFunction>().SelectMany(f => f.GroupAddressRefs.Of<GroupAddressRef>().Where(r => r.GroupAddress != null).Select(r => (r.GroupAddress.Id, new Use(b, f, r))))
                .Concat(b.BuildingParts.Of<BuildingPart>().SelectMany(Uses));
    }

    /// <summary>What a group address is called where it is linked: the way to its function when it has one, or else its own name.</summary>
    public static string NameOf(GroupAddress g) =>
        Of(g).FirstOrDefault() is { } use ? $"{use.Part.Name} › {use.Function.Name} › {(string.IsNullOrEmpty(use.Reference.Role) ? g.Name : use.Reference.Role)}" :
        !Preferences.ShowsGroups || g.Parent is not { } range ? g.Name :
        string.Join(" › ", new[] { range.ParentRange?.Name, range.Name, g.Name }.Where(n => !string.IsNullOrEmpty(n)));
}
