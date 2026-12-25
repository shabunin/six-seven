using System.Collections.Concurrent;
using System.Windows.Media;
using Knx.Ets.Common.Resources;
using Knx.Ets.Common.Resources.Enumerations;

namespace SixSeven.Host;

/// <summary>
/// The pictures and brushes that apps ask ETS for. The pictures are our own, drawn with a few lines each. They change with the theme,
/// and what can change belongs to the thread that has made it, so each thread with windows has its own.
/// </summary>
internal sealed class EtsResources : IEtsResources
{
    [ThreadStatic] private static EtsResources? _here;
    /// <summary>Those of this thread.</summary>
    public static EtsResources Here => _here ??= new();
    private readonly ConcurrentDictionary<EtsImageResource, ImageSource> _made = [];

    // An app keeps the pictures and brushes that it was given, so they change their colour themselves when the theme does.
    private readonly SolidColorBrush _blue = Of(0x2F6FAF), _green = Of(0x3A8A4A), _orange = Of(0xC7721E), _red = Of(0xC0392B), _gray = Of(0x6B7580), _violet = Of(0x7A4F9E),
        _chosen = Of(0xCCE0F2), _quiet = Of(0xF0F2F4);

    private static Color Rgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static SolidColorBrush Of(uint rgb) => new(Rgb(rgb));

    /// <summary>Gives them the colours of a theme.</summary>
    internal void Recolour(Dictionary<string, Color> theme, bool isDark)
    {
        (_blue.Color, _green.Color, _orange.Color) = isDark ? (Rgb(0x7DB2F0), Rgb(0x6CC780), Rgb(0xF0A050)) : (Rgb(0x2F6FAF), Rgb(0x3A8A4A), Rgb(0xC7721E));
        (_red.Color, _gray.Color, _violet.Color) = isDark ? (Rgb(0xF28B82), Rgb(0xA5ADB8), Rgb(0xC79BE6)) : (Rgb(0xC0392B), Rgb(0x6B7580), Rgb(0x7A4F9E));
        (_chosen.Color, _quiet.Color) = isDark ? (theme["Chosen"], theme["Soft"]) : (Rgb(0xCCE0F2), Rgb(0xF0F2F4));
    }

    private const string Device = "M2,3 H14 V13 H2 Z M4,5 V8 H12 V5 Z M4,10 V11 H6 V10 Z", Tree = "M2,2 H7 V5 H5 V7 H9 V6 H14 V9 H9 V8 H5 V12 H9 V11 H14 V14 H9 V13 H4 V5 H2 Z",
        House = "M8,2 L15,8 H13 V14 H9 V10 H7 V14 H3 V8 H1 Z", Door = "M3,14 V2 H11 L13,4 V14 Z M9,8 V9 H10 V8 Z", Arrows = "M1,6 L5,2 V5 H11 V7 H5 V10 Z M15,10 L11,14 V11 H5 V9 H11 V6 Z",
        Wire = "M1,7 H4 V4 H7 V7 H9 V4 H12 V7 H15 V9 H12 V12 H9 V9 H7 V12 H4 V9 H1 Z", Plus = "M7,2 H9 V7 H14 V9 H9 V14 H7 V9 H2 V7 H7 Z", Cross = "M3,4 L4,3 L8,7 L12,3 L13,4 L9,8 L13,12 L12,13 L8,9 L4,13 L3,12 L7,8 Z",
        Down = "M7,2 H9 V8 H12 L8,12 L4,8 H7 Z M2,13 H14 V14 H2 Z", Up = "M7,12 H9 V6 H12 L8,2 L4,6 H7 Z M2,13 H14 V14 H2 Z", Back = "M6,3 V6 H10 L14,10 V13 L12,9 H6 V12 L1,7.5 Z", Forth = "M10,3 V6 H6 L2,10 V13 L4,9 H10 V12 L15,7.5 Z",
        Sheet = "M3,1 H10 L13,4 V15 H3 Z M5,6 V7 H11 V6 Z M5,9 V10 H11 V9 Z M5,12 V13 H9 V12 Z", Box = "M2,4 H7 L8,6 H14 V13 H2 Z", Stairs = "M2,14 V11 H5 V8 H8 V5 H11 V2 H14 V14 Z",
        Info = "M7,2 H9 V4 H7 Z M6,6 H9 V12 H11 V14 H5 V12 H7 V8 H6 Z", Circle = "M8,2 C16,2 16,14 8,14 C0,14 0,2 8,2 Z";

    private (string Shape, SolidColorBrush Color) Look(EtsImageResource r) => r switch
    {
        EtsImageResource.Device or EtsImageResource.DeviceView or EtsImageResource.DeviceParameter => (Device, _green),
        EtsImageResource.DeviceBroken => (Device, _red),
        EtsImageResource.DeviceObject or EtsImageResource.Channel => (Wire, _green),
        EtsImageResource.Building or EtsImageResource.BuildingView => (House, _orange),
        EtsImageResource.BuildingPart or EtsImageResource.Floor or EtsImageResource.Corridor or EtsImageResource.Room => (Door, _orange),
        EtsImageResource.Stairway => (Stairs, _orange),
        EtsImageResource.Cabinet or EtsImageResource.Folder or EtsImageResource.ProjectView => (Box, _orange),
        EtsImageResource.Trade or EtsImageResource.BuildingFunction => (Circle, _violet),
        EtsImageResource.GroupAddress or EtsImageResource.GroupAddressView => (Arrows, _blue),
        EtsImageResource.GroupRange or EtsImageResource.GroupRangeMain or EtsImageResource.GroupRangeMiddle => (Box, _blue),
        EtsImageResource.TopologyView or EtsImageResource.BackboneTp or EtsImageResource.BackboneIp => (Tree, _green),
        EtsImageResource.AreaTp or EtsImageResource.AreaIp or EtsImageResource.AreaPl or EtsImageResource.AreaRf or EtsImageResource.Area or EtsImageResource.AreaIoT => (Tree, _green),
        EtsImageResource.Line or EtsImageResource.LinePowerline or EtsImageResource.LineIp or EtsImageResource.LineTp or EtsImageResource.LineRf or EtsImageResource.LineIoT => (Wire, _green),
        EtsImageResource.Segment or EtsImageResource.SegmentIoT or EtsImageResource.SegmentRf or EtsImageResource.SegmentTp => (Wire, _gray),
        EtsImageResource.New or EtsImageResource.Add => (Plus, _green),
        EtsImageResource.Delete => (Cross, _red),
        EtsImageResource.Cut or EtsImageResource.Copy or EtsImageResource.Paste or EtsImageResource.Print or EtsImageResource.View or EtsImageResource.SidebarComments => (Sheet, _gray),
        EtsImageResource.Undo or EtsImageResource.Refresh => (Back, _blue),
        EtsImageResource.Redo => (Forth, _blue),
        EtsImageResource.Download or EtsImageResource.Import => (Down, _blue),
        EtsImageResource.Export => (Up, _blue),
        EtsImageResource.Help or EtsImageResource.SidebarInformation => (Info, _blue),
        _ => (Circle, _gray),
    };

    public ImageSource GetImage(EtsImageResource imageResource) => _made.GetOrAdd(imageResource, r =>
    {
        var (shape, color) = Look(r);
        return new DrawingImage(new GeometryDrawing { Geometry = Geometry.Parse("F0 " + shape), Brush = color });
    });

    public Brush GetBrush(EtsBrushResource brushResource) => brushResource switch
    {
        EtsBrushResource.SelectionBackground => _chosen,
        EtsBrushResource.SelectionBorder => _blue,
        _ => _quiet,
    };

    public string GetIconUriForBuildPart(string buildingPartType) => null!;
    public string GetIconUriForSpaceByUsageId(string usageId) => null!;
}
