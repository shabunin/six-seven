using System.Windows.Media;
using Knx.Ets.Common.Resources.Enumerations;
using Knx.Ets.Common.Types.Enumerations;
using static WorkBench.Extended.Icons;

namespace SixSeven.Host;

/// <summary>Which icon a thing of a project has.</summary>
internal static class EtsIcons
{
    /// <summary>The picture of a part of a building.</summary>
    internal static ImageSource Of(BuildingPartType type) => type switch
    {
        BuildingPartType.Building => Home,
        BuildingPartType.BuildingPart => Apartment,
        BuildingPartType.Floor => Floor,
        BuildingPartType.Corridor => Corridor,
        BuildingPartType.Stairway => Stairs,
        BuildingPartType.DistributionBoard => Cabinet,
        _ => Room,
    };

    internal static ImageSource Tree(EtsImageResource kind) => kind switch
    {
        EtsImageResource.TopologyView => Topology,
        EtsImageResource.Area => Area,
        EtsImageResource.Line or EtsImageResource.Segment => Line,
        EtsImageResource.Device => Device,
        EtsImageResource.GroupAddressView => Groups,
        EtsImageResource.GroupRangeMain or EtsImageResource.GroupRangeMiddle or EtsImageResource.Folder => Folder,
        EtsImageResource.GroupAddress => Address,
        EtsImageResource.BuildingView => Project,
        EtsImageResource.Building => Home,
        EtsImageResource.Room or EtsImageResource.BuildingPart => Room,
        EtsImageResource.Trade => Catalog,
        EtsImageResource.BuildingFunction => Function,
        _ => EngineeringRuntime.Resources.GetImage(kind)
    };
}
