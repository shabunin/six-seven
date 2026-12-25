using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

/// <summary>A line of the list of groups: a range, a room, a function or a group address.</summary>
public sealed class GroupLine(DomObject target, int level, string text, bool hasMore, bool isOpen)
{
    public DomObject Target => target;
    public int Level => level;
    public string Text => text;
    public bool HasMore => hasMore;
    public bool IsOpen => isOpen;
    public Thickness Indent => new(level * 13, 0, 0, 0);
    public string Arrow => !hasMore ? "" : isOpen ? "▾" : "▸";
    private GroupAddress? Group => target as GroupAddress ?? (target as GroupAddressRef)?.GroupAddress;
    public ImageSource Icon => target is BuildingPart b ? EtsIcons.Of(b.Type) : Group != null ? Icons.Groups : target is BuildingFunction ? Icons.Highlight : Icons.Open;
    /// <summary>How many group objects an address has.</summary>
    public string Mark => Group is { Connectors.Count: > 0 and var n } ? $"{n}" : "";
    public string Tip => Group is { } g ? $"{g.AddressString}  {g.Name}\n{(Tables.NameOf(g.DatapointTypeObject) is { Length: > 0 } type ? type : "No data type")}, {g.Connectors.Count} group objects" : text;
    public override string ToString() => text;
}

/// <summary>The group addresses that were linked last in a project, the newest first.</summary>
internal static class RecentGroups
{
    private const int Most = 30;
    private static readonly ConditionalWeakTable<ProjectWorkspace, List<string>> Known = [];

    public static void Note(IEnumerable<GroupAddress> all)
    {
        foreach (var g in all)
        {
            var known = Known.GetOrCreateValue(g.Workspace());
            known.Remove(g.Id);
            known.Insert(0, g.Id);
            if (known.Count > Most) known.RemoveAt(Most);
        }
    }

    public static IEnumerable<GroupAddress> Of(ProjectWorkspace m) => Known.TryGetValue(m, out var known) ? known.Select(m.Find).OfType<GroupAddress>() : [];
}

/// <summary>
/// The groups of a project beside its tables, so that they can be linked from any place: by their numbers, by the
/// functions of the rooms, or those that were linked last. Several are chosen with Ctrl and Shift.
/// </summary>
public partial class GroupsList : UserControl
{
    public enum Order { Addresses, Buildings, Recent }

    /// <summary>With few groups all of them are open at first.</summary>
    private const int FewEnough = 60;

    private ProjectWorkspace? _model;
    private int _version = -1;
    private Order _order;
    // What the user has opened or closed, by the identity of the object.
    private readonly Dictionary<string, bool> _open = [];
    private bool _opensAll;

    public GroupsList()
    {
        InitializeComponent();
        Mark();
    }

    internal Action<DomObject>? Visited { get; set; }
    /// <summary>Other lines are chosen.</summary>
    internal Action? Changed { get; set; }
    public Order By => _order;

    /// <summary>The group addresses that are chosen, in the order of the list. A range or a function stands for all that is in it.</summary>
    internal IReadOnlyList<GroupAddress> Selected => [.. List.Items.OfType<GroupLine>().Where(l => List.SelectedItems.Contains(l)).SelectMany(l => In(l.Target)).Distinct()];

    internal static IEnumerable<GroupAddress> In(DomObject o) => o switch
    {
        GroupAddress g => [g],
        GroupAddressRef r => r.GroupAddress is { } g ? [g] : [],
        GroupRange r => r.GroupRanges.Of<GroupRange>().OrderBy(b => b.RangeStart).SelectMany(In).Concat(r.GroupAddresses.Of<GroupAddress>().OrderBy(g => g.Address)),
        BuildingFunction f => f.GroupAddressRefs.Of<GroupAddressRef>().SelectMany(In),
        BuildingPart b => b.BuildingFunctions.Of<BuildingFunction>().SelectMany(In).Concat(b.BuildingParts.Of<BuildingPart>().SelectMany(In)),
        _ => [],
    };

    internal void Show(ProjectWorkspace? model)
    {
        if (_model != model)
        {
            (_model, _version) = (model, -1);
            _open.Clear();
            _opensAll = model != null && model.Project.Installations.Of<Installation>().Sum(i => i.AllGroupAddresses.Count) <= FewEnough;
        }
        if (model == null) { List.ItemsSource = null; return; }
        if (_version != model.Version) Fill();
    }

    private void Fill()
    {
        if (_model is not { } m) return;
        _version = m.Version;
        var query = Filter.Text.Trim();
        var lines = new List<GroupLine>();
        var sites = m.Project.Installations.Of<Installation>().ToList();
        switch (_order)
        {
            case Order.Recent: foreach (var g in RecentGroups.Of(m)) Add(g, 0); break;
            case Order.Buildings: foreach (var b in sites.SelectMany(i => i.Buildings.Of<BuildingPart>())) Add(b, 0); break;
            default: foreach (var r in sites.SelectMany(i => i.GroupRanges.Of<GroupRange>().OrderBy(r => r.RangeStart))) Add(r, 0); break;
        }
        var chosen = List.SelectedItems.OfType<GroupLine>().Select(l => l.Target).ToHashSet();
        List.ItemsSource = lines;
        foreach (var l in lines.Where(l => chosen.Contains(l.Target))) List.SelectedItems.Add(l);
        Empty.Text = lines.Count > 0 ? "" : query.Length > 0 ? "No group has this in its number or name." : _order switch
        {
            Order.Recent => "Nothing was linked since the project was opened.",
            Order.Buildings => "No room has a function with group addresses yet.",
            _ => "The project has no group addresses yet.",
        };
        Hint.Text = lines.Count == 0 ? "" : "Drag groups onto group objects to link them. With Alt they are linked in order: the first with the first, the second with the second.";

        // Gives back whether there is anything of it to see.
        bool Add(DomObject o, int level)
        {
            if (o is GroupAddress or GroupAddressRef)
            {
                var g = o as GroupAddress ?? ((GroupAddressRef)o).GroupAddress;
                if (g == null || query.Length > 0 && !g.AddressString.Contains(query, StringComparison.CurrentCultureIgnoreCase) && !g.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)) return false;
                lines.Add(new(o, level, _order == Order.Recent ? $"{g.AddressString}  {Functions.NameOf(g)}" : o is GroupAddressRef { Role.Length: > 0 } r ? $"{g.AddressString}  {r.Role}" : $"{g.AddressString}  {g.Name}", false, false));
                return true;
            }
            var (at, before) = (lines.Count, lines.Count);
            // While something is searched, what was found is not hidden in closed lines.
            var isOpen = query.Length > 0 || _open.GetValueOrDefault(o.Id, _opensAll);
            lines.Add(null!);
            foreach (var c in Children(o)) Add(c, level + 1);
            var hasMore = lines.Count > at + 1;
            // An empty range is a place for new addresses. An empty room or function is of no use here.
            if (!hasMore && (query.Length > 0 || o is not GroupRange)) { lines.RemoveRange(before, lines.Count - before); return false; }
            if (!isOpen) lines.RemoveRange(at + 1, lines.Count - at - 1);
            lines[at] = new(o, level, NameOf(o), hasMore, isOpen);
            return true;
        }

        static IEnumerable<DomObject> Children(DomObject o) => o switch
        {
            GroupRange r => r.GroupRanges.Of<GroupRange>().OrderBy(b => b.RangeStart).Concat<DomObject>(r.GroupAddresses.Of<GroupAddress>().OrderBy(g => g.Address)),
            BuildingPart b => b.BuildingFunctions.Of<BuildingFunction>().Concat<DomObject>(b.BuildingParts.Of<BuildingPart>()),
            BuildingFunction f => f.GroupAddressRefs.Of<GroupAddressRef>(),
            _ => [],
        };
        static string NameOf(DomObject o) => o switch { GroupRange r => $"{(r.ParentRange is { } up ? $"{up.Address}/" : "")}{r}", BuildingPart b => b.Name, BuildingFunction f => f.Name, _ => $"{o}" };
    }

    // ------------------------------------------------------------ what the user does

    internal void SetOrder(Order by)
    {
        if (_order == by) return;
        _order = by;
        Mark();
        Fill();
    }

    private void Mark()
    {
        foreach (var (b, by) in new[] { (RecentButton, Order.Recent), (AddressesButton, Order.Addresses), (BuildingsButton, Order.Buildings) })
        {
            b.IsOn = by == _order;
            System.Windows.Automation.AutomationProperties.SetName(b, $"{by}");
        }
    }

    private void ShowRecent(object sender, RoutedEventArgs e) => SetOrder(Order.Recent);
    private void ShowAddresses(object sender, RoutedEventArgs e) => SetOrder(Order.Addresses);
    private void ShowBuildings(object sender, RoutedEventArgs e) => SetOrder(Order.Buildings);
    private void Search(object sender, TextChangedEventArgs e) => Fill();
    private void Chosen(object sender, SelectionChangedEventArgs e) => Changed?.Invoke();

    private void Open(GroupLine line, bool isOpen)
    {
        if (!line.HasMore || line.IsOpen == isOpen) return;
        _open[line.Target.Id] = isOpen;
        Fill();
    }

    private void Toggle(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GroupLine { HasMore: true } line) return;
        e.Handled = true;
        Open(line, !line.IsOpen);
    }

    private void Visit(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not GroupLine line) return;
        if (line.HasMore) Open(line, !line.IsOpen);
        else Visited?.Invoke(line.Target is GroupAddressRef { GroupAddress: { } g } ? g : line.Target);
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (List.SelectedItem is not GroupLine line || Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Right: Open(line, true); break;
            case Key.Left: Open(line, false); break;
            case Key.Enter: Visited?.Invoke(line.Target is GroupAddressRef { GroupAddress: { } g } ? g : line.Target); break;
            default: return;
        }
        e.Handled = true;
    }
}
