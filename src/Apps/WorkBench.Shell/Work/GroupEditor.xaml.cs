using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

internal sealed record AddressItem(GroupAddress Group, string Address, string Name, string Type, int Count, string Links);
internal sealed record ObjectItem(ComObjectInstanceRef Object, string Device, int Number, string Name, string Type, string Groups, string Room);
internal sealed record ProposedGroup(ushort Number, string Address, string Name);

internal static class AddressPlan
{
    internal static ProposedGroup[] Make(Installation site, string first, string pattern, string amount, bool pairs)
    {
        if (!int.TryParse(amount, out int count) || count is < 1 or > 500)
            throw new ValueException("Enter a count from 1 to 500.");
        if (string.IsNullOrWhiteSpace(pattern)) throw new ValueException("Enter a name. Use {n} for the sequence number.");
        int number = Workbench.ReadGroupAddress(first);
        var taken = site.GroupAddressesByNumber();
        var result = new List<ProposedGroup>();
        void Add(string name)
        {
            while (number <= ushort.MaxValue && taken.ContainsKey((ushort)number)) number++;
            if (number > ushort.MaxValue) throw new ValueException("There are too few free addresses after this number.");
            var next = (ushort)number++;
            result.Add(new(next, new GroupAddressValue(next).FormatAddress(site.Parent.GroupAddressStyle), name));
        }
        for (int n = 1; n <= count; n++)
        {
            var name = pattern.Trim().Replace("{n}", n.ToString());
            if (count > 1 && !pattern.Contains("{n}")) name += $" {n}";
            if (pairs) { Add(name + " · Command"); Add(name + " · Status"); }
            else Add(name);
        }
        return [.. result];
    }

    private static bool Accepts(DomObject a, DomObject b) => a.Id == b.Id ||
        a is DatapointType main && b is DatapointSubtype sub && sub.Parent?.Id == main.Id ||
        b is DatapointType other && a is DatapointSubtype part && part.Parent?.Id == other.Id;

    internal static (string? Error, DomObject? Type) Check(GroupAddress g, IReadOnlyList<ComObjectInstanceRef> objects)
    {
        if (objects.Count == 0) return ("Select an object", null);
        var size = g.ObjectSize ?? objects[0].ObjectSize;
        if (objects.Any(o => o.Parent.Installation != g.ParentInstallation)) return ("Different installations", null);
        if (objects.Any(o => o.ObjectSize != size)) return ("Size mismatch", null);
        return CommonType(g, objects);
    }

    // Some projects store the type on the linked objects alone.
    internal static (string? Error, DomObject? Type) CommonType(GroupAddress g, IEnumerable<ComObjectInstanceRef> objects)
    {
        var sets = objects.Concat(g.Connectors.Of<Connector>().Select(c => c.Parent)).Distinct()
            .Select(o => o.DatapointTypes.Of<DomObject>().ToArray()).Where(set => set.Length > 0).ToList();
        if (g.DatapointType.Of<DomObject>().ToArray() is { Length: > 0 } declared) sets.Add(declared);
        if (sets.Count == 0) return (null, null);
        var common = sets.SelectMany(set => set).DistinctBy(t => t.Id).OrderByDescending(t => t is DatapointSubtype)
            .FirstOrDefault(t => sets.All(set => set.Any(other => Accepts(t, other))) &&
                (t is DatapointSubtype || sets.All(set => set.Any(other => other.Id == t.Id))));
        return common == null ? ("DPT mismatch", null) : (null, common);
    }

    internal static void Connect(GroupAddress group, IReadOnlyList<ComObjectInstanceRef> objects)
    {
        var (error, type) = Check(group, objects);
        if (error != null) throw new ValueException(error);
        var newLinks = objects.Where(o => !o.Connectors.Of<Connector>().Any(c => c.GroupAddress == group)).ToArray();
        if (newLinks.Length == 0) throw new ValueException("The selected objects already use this address.");
        group.Edit("Link group objects", () =>
        {
            if (group.DatapointTypeObject == null && type != null) group.DatapointTypeObject = type;
            Workbench.Link(newLinks, [group]);
        });
    }
}

public partial class GroupEditor : UserControl
{
    internal Action<BuildingPart>? CopyRoom;
    internal Action<DomObject>? Visit;
    internal Action<GroupAddress>? Watch;
    private Installation? _site;
    private ProjectWorkspace? _model;
    private int _version;
    /// <summary>Why the project cannot be changed here, or null.</summary>
    private string? _locked;
    private AddressItem[] _groups = [];
    private ObjectItem[] _objects = [];
    private bool _updating;
    private GroupAddress? Selected => (Addresses.SelectedItem as AddressItem)?.Group;
    private ComObjectInstanceRef[] Picked => [.. Objects.SelectedItems.Cast<ObjectItem>().Select(o => o.Object)];

    public GroupEditor()
    {
        InitializeComponent();
        void Fit() => All.Height = Math.Max(Looks.Grow(330), Around.ActualHeight);
        Around.SizeChanged += (_, _) => Fit();
        Looks.Follow(this, _ => Fit());
    }


    internal void Clear()
    {
        _site = null;
        _model = null;
        _groups = [];
        _objects = [];
        Addresses.ItemsSource = Objects.ItemsSource = Rooms.ItemsSource = Type.ItemsSource = null;
        FindAddress.Clear();
        DeviceScope.ItemsSource = null;
        DeviceLinks.IsChecked = false;
        FindObject.Clear();
        OnlyLinked.IsChecked = Pairs.IsChecked = false;
        Pattern.Text = "Light {n}";
        Amount.Text = "1";
        Feedback.Text = "";
    }

    internal void Bind(ProjectWorkspace model, Installation site, object? target)
    {
        if (_site == site && _version == model.Version && _locked == model.File.Forbidden) return;
        var first = _site != site;
        (_site, _model, _version, _locked) = (site, model, model.Version, model.File.Forbidden);
        var old = Selected;
        if (first)
        {
            Type.ItemsSource = Workbench.Types(model);
            Type.SelectedIndex = 0;
            First.Text = Workbench.NextFree(site, null);
            if (target is GroupAddress g) old = g;
            Feedback.Text = "Create a series below. Existing numbers are skipped. Undo reverses the whole batch.";
        }
        var room = (Rooms.SelectedItem as Choice)?.Value ?? Workbench.Near<BuildingPart>(target)?.Id;
        var rooms = Workbench.Rooms(model.Project).Skip(1).Where(c => Workbench.InstallationOf(model.Find(c.Value), model) == site).ToArray();
        Rooms.ItemsSource = rooms;
        Rooms.SelectedItem = rooms.FirstOrDefault(c => c.Value == room) ?? rooms.FirstOrDefault();
        Copy.IsEnabled = _locked == null && rooms.Length > 0;
        _groups = [.. site.AllGroupAddresses.Of<GroupAddress>().OrderBy(g => g.Address).Select(g =>
            new AddressItem(g, g.AddressString, g.Name, Tables.NameOf(g.DatapointTypeObject), g.Connectors.Count, new GroupAddressRow(g).Links))];
        var devices = site.AllDevices.Of<Device>().OrderBy(d => d.IndividualAddress).ToList();
        var scope = (DeviceScope.SelectedItem as Choice)?.Value ?? Workbench.Near<Device>(target)?.Id;
        var choices = new List<Choice> { new("", "All devices") };
        choices.AddRange(devices.Select(d => new Choice(d.Id, $"{d.IndividualAddressString}  {ProjectTree.NameOf(d)}")));
        _updating = true;
        DeviceScope.ItemsSource = choices;
        DeviceScope.SelectedItem = choices.FirstOrDefault(c => c.Value == scope) ?? choices[0];
        _updating = false;
        _objects = [.. devices.SelectMany(d =>
            d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o =>
            {
                var row = new GroupObjectRow(o);
                return new ObjectItem(o, row.Device, row.Number, Workbench.NameFor(o), row.Type.Length == 0 ? row.Size : row.Type, row.Groups, d.Building?.Name ?? "");
            }))];
        ShowRows(old);
        Inputs(this, new());
    }

    private void Filter(object sender, RoutedEventArgs e)
    {
        if (_site != null && !_updating) ShowRows(Selected);
    }

    private void ShowRows(GroupAddress? group)
    {
        _updating = true;
        var chosen = Picked.ToHashSet();
        var a = FindAddress.Text.Trim();
        var b = FindObject.Text.Trim();
        var device = (DeviceScope.SelectedItem as Choice)?.Value;
        DeviceLinks.IsEnabled = !string.IsNullOrEmpty(device);
        if (!DeviceLinks.IsEnabled) DeviceLinks.IsChecked = false;
        var scoped = DeviceLinks.IsEnabled ? _objects.Where(o => o.Object.Parent.Id == device).ToArray() : _objects;
        var used = DeviceLinks.IsChecked == true ? scoped.SelectMany(o => o.Object.Connectors.Of<Connector>())
            .Select(c => c.GroupAddress).ToHashSet() : null;
        var groups = _groups.Where(g => used == null || used.Contains(g.Group)).Where(g => a.Length == 0 || $"{g.Address} {g.Name} {g.Type}".Contains(a, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        Addresses.ItemsSource = groups;
        Addresses.SelectedItem = groups.FirstOrDefault(g => g.Group == group) ?? groups.FirstOrDefault();
        var linked = OnlyLinked.IsChecked == true;
        var links = Selected?.Connectors.Of<Connector>().Select(c => c.Parent).ToHashSet();
        var objects = scoped.Where(o => (!linked || links?.Contains(o.Object) == true) && (b.Length == 0 ||
            $"{o.Device} {o.Number} {o.Name} {o.Type} {o.Room} {o.Groups}".Contains(b, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        Objects.ItemsSource = objects;
        foreach (var o in objects.Where(o => chosen.Contains(o.Object))) Objects.SelectedItems.Add(o);
        _updating = false;
        Stats.Text = $"{objects.Length} of {_objects.Length} objects    /    {groups.Length} of {_groups.Length} addresses";
        Changed();
    }

    private void Selection(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || _site == null) return;
        if (sender == Addresses && OnlyLinked.IsChecked == true) ShowRows(Selected);
        else Changed();
    }

    private void Changed()
    {
        var picked = Picked;
        var group = Selected;
        var linked = group?.Connectors.Of<Connector>().Select(c => c.Parent).ToHashSet() ?? [];
        var check = group == null ? "Select address" : AddressPlan.Check(group, picked).Error;
        var title = (Addresses.SelectedItem as AddressItem)?.Links;
        Linked.Text = string.IsNullOrEmpty(title) ? "No linked objects" : title;
        Linked.ToolTip = Linked.Text;
        Live.IsEnabled = group != null;
        var isNew = picked.Any(o => !linked.Contains(o));
        Link.IsEnabled = _locked == null && check == null && isNew;
        Unlink.IsEnabled = _locked == null && picked.Any(linked.Contains);
        Match.Text = check ?? (isNew ? "Compatible" : "Linked");
    }

    private void Inputs(object sender, RoutedEventArgs e)
    {
        if (_site == null) return;
        if (_locked != null)
        {
            Preview.Text = _locked;
            Create.IsEnabled = false;
            return;
        }
        try
        {
            var plan = Plan();
            Preview.Text = $"{plan.Length} new    /    {plan[0].Address}  {plan[0].Name}" +
                (plan.Length > 1 ? $"    →    {plan[^1].Address}  {plan[^1].Name}" : "");
            Create.IsEnabled = true;
        }
        catch (ValueException ex) { Preview.Text = ex.Message; Create.IsEnabled = false; }
    }

    private ProposedGroup[] Plan() => AddressPlan.Make(_site!, First.Text, Pattern.Text, Amount.Text, Pairs.IsChecked == true);

    private void Change(Func<string> edit)
    {
        if (_model == null || _site == null) return;
        if (_model.Version != _version) { Feedback.Text = "The project changed. Select the objects again."; return; }
        try { Feedback.Text = edit(); }
        catch (Exception e) when (ValueLine.IsRefusal(e) || e is InvalidOperationException or ArgumentException) { Feedback.Text = e.Message; }
        Bind(_model, _site, null);
    }

    private void Make(object sender, RoutedEventArgs e) => Change(() =>
    {
        var plan = Plan();
        var type = Type.SelectedItem is Choice { Value.Length: > 0 } c ? _model!.Find(c.Value) : null;
        GroupAddress? created = null;
        _model!.Edit("Create group addresses", () =>
        {
            foreach (var item in plan)
            {
                var g = Workbench.GroupAddressOf(_site!, item.Number, item.Name);
                if (type != null) g.DatapointTypeObject = type;
                created = g;
            }
        });
        First.Text = Workbench.NextFree(_site!, created);
        DeviceLinks.IsChecked = false;
        FindAddress.Clear();
        Bind(_model, _site!, null);
        Addresses.SelectedItem = _groups.FirstOrDefault(g => g.Group.Address == plan[0].Number);
        if (Addresses.SelectedItem != null) Addresses.ScrollIntoView(Addresses.SelectedItem);
        return $"Created {plan.Length} group addresses. Select an object to link it, or use Undo to remove the batch.";
    });

    private void LinkSelected(object sender, RoutedEventArgs e)
    {
        if (Selected is { } g) Change(() =>
        {
            AddressPlan.Connect(g, Picked);
            return $"Linked to {g.AddressString}  {g.Name}.";
        });
    }

    private void UnlinkSelected(object sender, RoutedEventArgs e)
    {
        if (Selected is { } g) Change(() =>
        {
            var linked = g.Connectors.Of<Connector>().Select(c => c.Parent).ToHashSet();
            Workbench.Unlink([.. Picked.Where(linked.Contains)], [g]);
            return $"Removed selected links to {g.AddressString}.";
        });
    }

    private void CopySelected(object sender, RoutedEventArgs e)
    {
        if (Rooms.SelectedItem is Choice room && _model?.Find(room.Value) is BuildingPart part) CopyRoom?.Invoke(part);
    }

    private void WatchSelected(object sender, RoutedEventArgs e) { if (Selected != null) Watch?.Invoke(Selected); }

    private static object? Item(object source)
    {
        for (var v = source as DependencyObject; v is Visual; v = VisualTreeHelper.GetParent(v))
            if (v is DataGridRow row) return row.Item;
        return null;
    }

    private void Go(object sender, MouseButtonEventArgs e)
    {
        if (Item(e.OriginalSource) is AddressItem a) Visit?.Invoke(a.Group);
        else if (Item(e.OriginalSource) is ObjectItem o) Visit?.Invoke(o.Object);
    }

    private Point _start;
    private object? _pressed, _dragging;
    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        _pressed = Item(e.OriginalSource);
        _start = e.GetPosition(this);
    }

    private void MoveDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressed == null || _dragging != null) return;
        var delta = e.GetPosition(this) - _start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragging = _pressed;
        _pressed = null;
        try { DragDrop.DoDragDrop((DataGrid)sender, new DataObject(DataFormats.UnicodeText, "Link group object"), DragDropEffects.Link); }
        finally { _dragging = null; }
    }

    private void Over(object sender, DragEventArgs e)
    {
        e.Effects = _locked == null && (_dragging, Item(e.OriginalSource)) is (AddressItem, ObjectItem) or (ObjectItem, AddressItem)
            ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private void Dropped(object sender, DragEventArgs e)
    {
        Over(sender, e);
        if (e.Effects != DragDropEffects.Link) return;
        var target = Item(e.OriginalSource);
        var a = (_dragging as AddressItem ?? target as AddressItem)!;
        var o = (_dragging as ObjectItem ?? target as ObjectItem)!;
        if (!_groups.Contains(a) || !_objects.Contains(o)) return;
        Change(() =>
        {
            AddressPlan.Connect(a.Group, [o.Object]);
            return $"Linked {o.Device}  #{o.Number} to {a.Address}.";
        });
    }
}
