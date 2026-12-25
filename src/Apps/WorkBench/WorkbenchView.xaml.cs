using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.AddIns.AddInViews;
using Knx.Ets.Sdk.Project;

namespace WorkBench;

public partial class WorkbenchView : UserControl
{
    private readonly IInitializationContext _context;
    private List<Row> _rows = new();
    private List<Wanted> _roots = new();
    private TableKind? _kind;
    private bool _sync;
    private Row? _edit;
    private Wanted? Current => (Topology.SelectedItem as TreeViewItem)?.Tag as Wanted;

    public WorkbenchView(IInitializationContext context)
    {
        _context = context;
        InitializeComponent();
        Run(LoadProject);
    }

    private void Run(Action action)
    {
        if (_sync) return;
        _sync = true;
        try { action(); }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _sync = false; }
    }

    private static bool Same(object a, object b) =>
        Equals(a, b) ||
        a is DomObject x && b is DomObject y && x.GetType() == y.GetType() && !string.IsNullOrEmpty(x.Id) && x.Id == y.Id;

    private static IEnumerable<TreeViewItem> Children(ItemsControl parent) => parent.Items.OfType<TreeViewItem>();

    private static IEnumerable<object> Expanded(ItemsControl parent)
    {
        foreach (var child in Children(parent))
        {
            if (child.IsExpanded) yield return ((Wanted)child.Tag).Key;
            foreach (var key in Expanded(child)) yield return key;
        }
    }

    // Only make WPF controls for branches the user expands.
    private TreeViewItem Node(Wanted node, HashSet<object>? expanded)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new Image { Source = _context.Resources.GetImage(node.Icon), Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0) });
        header.Children.Add(new TextBlock { Text = node.Text, VerticalAlignment = VerticalAlignment.Center });
        var item = new TreeViewItem { Tag = node, Header = header, ToolTip = node.Text };
        if (node.Children.Count > 0)
        {
            item.Items.Add("");
            item.Expanded += (_, e) =>
            {
                if (e.OriginalSource == item) Populate(item, null);
            };
            if (expanded == null ? node.Key is Place { Part: Part.Topology } or Area : expanded.Contains(node.Key))
            {
                Populate(item, expanded);
                item.IsExpanded = true;
            }
        }
        return item;
    }

    private void Populate(TreeViewItem item, HashSet<object>? expanded)
    {
        if (item.Items.Count != 1 || item.Items[0] is not string) return;
        item.Items.Clear();
        foreach (var child in ((Wanted)item.Tag).Children) item.Items.Add(Node(child, expanded));
    }

    private void LoadProject()
    {
        var before = (Objects.SelectedItem as Row)?.Item;
        var scope = Current;
        var root = _roots.FindIndex(r => r.All.Any(n => n == scope));
        var expanded = _roots.Count == 0 ? null : new HashSet<object>(Expanded(Topology));
        _roots = ProjectTree.Of(_context.Project);
        Topology.Items.Clear();
        Title.Text = _context.Project.Name;
        foreach (var node in _roots) Topology.Items.Add(Node(node, expanded));
        if (_roots.Count == 0) { Show(null, null); return; }
        var branch = root >= 0 && root < _roots.Count ? _roots[root] : _roots[0];
        var active = scope == null ? branch : branch.All.FirstOrDefault(n => Same(n.Key, scope.Key)) ?? branch;
        Select(active, before);
    }

    private void Select(Wanted node, DomObject? selected = null)
    {
        var path = new Stack<Wanted>();
        bool Find(Wanted n)
        {
            if (node != n && !n.Children.Any(Find)) return false;
            path.Push(n);
            return true;
        }
        if (!_roots.Any(Find)) return;
        ItemsControl parent = Topology;
        while (path.Count > 0)
        {
            var next = path.Pop();
            var item = Children(parent).First(c => c.Tag == next);
            if (path.Count == 0)
            {
                item.IsSelected = true;
                item.BringIntoView();
            }
            else
            {
                Populate(item, null);
                item.IsExpanded = true;
                parent = item;
            }
        }
        Show(node, selected);
    }

    private void Columns(TableKind kind)
    {
        if (kind == _kind) return;
        Objects.Columns.Clear();
        void Add(string header, string field, double width = 100) => Objects.Columns.Add(new DataGridTextColumn
        {
            Header = header, Binding = new Binding(field) { Mode = BindingMode.OneWay },
            Width = new DataGridLength(width, DataGridLengthUnitType.Star), SortMemberPath = field
        });
        if (kind == TableKind.Links) Add("Device", nameof(Row.DeviceName), 150);
        Add(kind is TableKind.Objects or TableKind.Links ? "Number" : "Address", nameof(Row.Address), 78);
        Add("Name", nameof(Row.Name), 155);
        switch (kind)
        {
            case TableKind.Devices:
                Add("Product", nameof(Row.Product), 145);
                Add("Order number", nameof(Row.OrderNumber), 105);
                Add("Application", nameof(Row.Application), 150);
                Add("Room", nameof(Row.Room));
                Add("Description", nameof(Row.Description), 180);
                break;
            case TableKind.Groups:
            case TableKind.Function:
                if (kind == TableKind.Function) Add("Role", nameof(Row.Role));
                else Add("Description", nameof(Row.Description), 140);
                Add("Type", nameof(Row.Type), 115);
                Add("Size", nameof(Row.Size), 70);
                Add("Group objects", nameof(Row.Links), 240);
                break;
            default:
                Add("Function", nameof(Row.Function), 135);
                Add("Group addresses", nameof(Row.Links), 145);
                Add("Description", nameof(Row.Description), 140);
                Add("Size", nameof(Row.Size), 70);
                Add("Flags", nameof(Row.Flags), 75);
                Add("Type", nameof(Row.Type), 125);
                break;
        }
        _kind = kind;
    }

    private void Show(Wanted? node, DomObject? selected)
    {
        Objects.ItemsSource = null;
        _rows.Clear();
        if (node == null) { Heading.Text = "No installation"; FilterRows(null); return; }
        var (kind, rows) = Row.For(node);
        _rows = rows;
        Columns(kind);
        var label = kind switch
        {
            TableKind.Devices => "Devices",
            TableKind.Groups => "Group addresses",
            TableKind.Function => "Function addresses",
            _ => "Group objects"
        };
        Heading.Text = $"{label}   /   {node.Text}";
        FilterRows(selected);
    }

    private void FilterRows(DomObject? selected)
    {
        var term = Search.Text.Trim();
        var shown = _rows.Where(r => r.Matches(term)).ToList();
        Count.Text = $"{shown.Count} of {_rows.Count}";
        Objects.ItemsSource = shown;
        if (selected != null && shown.Find(r => Same(r.Item, selected)) is { } row)
        {
            Objects.SelectedItem = row;
            Objects.ScrollIntoView(row);
        }
        Details();
    }

    private void Details()
    {
        _edit = Objects.SelectedItem as Row;
        if (_edit == null && Current?.Key is DomObject item && item is Device or GroupAddress) _edit = new Row(item);
        var canEdit = _edit?.Item is Device or GroupAddress;
        Editor.IsEnabled = Description.IsEnabled = canEdit;
        AddressName.Visibility = Address.Visibility = _edit?.Item is Device ? Visibility.Visible : Visibility.Collapsed;
        Address.Text = _edit?.Address ?? "";
        Editor.Text = _edit?.Name ?? "";
        Description.Text = _edit?.Description ?? "";
        ApplyName.IsEnabled = false;
        Detail.Text = _edit == null ? "Select a row to inspect it" : _edit.Item switch
        {
            Device => "Device  " + _edit.Address,
            GroupAddress => "Group address  " + _edit.Address,
            GroupAddressRef => "Function address  " + _edit.Address,
            _ => "Group object  " + _edit.Address
        };
        Status.Text = "";
    }

    internal void Follow(DomObject? item) => Run(() =>
    {
        if (item == null) return;
        var target = item is ComObjectInstanceRef o ? o.Parent : item is GroupAddressRef r ? r.Parent : item;
        foreach (var root in _roots)
        {
            var found = root.All.FirstOrDefault(n => Same(n.Key, target));
            if (found == null) continue;
            Search.Clear();
            if (item is Device or GroupAddress)
                Select(root.All.First(n => n.Children.Contains(found)), item);
            else Select(found, item);
            break;
        }
    });

    private void OpenRow()
    {
        if (Objects.SelectedItem is not Row row || Current == null) return;
        var node = Current.All.FirstOrDefault(n => Same(n.Key, row.Item));
        if (node == null) return;
        Search.Clear();
        Select(node);
    }

    private void DrillDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin && ItemsControl.ContainerFromElement(Objects, origin) is DataGridRow)
            Run(OpenRow);
    }

    private void Navigate(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; Run(OpenRow); }
    }

    internal void ProjectChanged()
    {
        if (!ApplyName.IsEnabled) Run(LoadProject);
    }

    private void NotifySelection()
    {
        var target = (Objects.SelectedItem as Row)?.Item ?? Current?.Key;
        _context.HostNotification.SelectionChanged(target switch
        {
            Place place => new object[] { place.Installation, place.Part.ToString() },
            DomObject item => new object[] { item },
            _ => Array.Empty<object>()
        });
    }

    private void Refresh(object sender, RoutedEventArgs e) => Run(() => { LoadProject(); NotifySelection(); });
    private void Browse(object sender, RoutedPropertyChangedEventArgs<object> e) => Run(() =>
    {
        if (e.NewValue is not TreeViewItem { Tag: Wanted node }) return;
        Search.Clear();
        Show(node, null);
        NotifySelection();
    });

    private void Filter(object sender, TextChangedEventArgs e) => Run(() =>
    {
        var selected = (Objects.SelectedItem as Row)?.Item;
        FilterRows(selected);
        if (selected != null && Objects.SelectedItem == null) NotifySelection();
    });
    private void Inspect(object sender, SelectionChangedEventArgs e) => Run(() =>
    {
        Details();
        NotifySelection();
    });

    private void Changed(object sender, TextChangedEventArgs e)
    {
        if (!_sync && _edit != null)
            ApplyName.IsEnabled = Editor.IsEnabled && (Editor.Text != _edit.Name || Address.Text != _edit.Address || Description.Text != _edit.Description);
    }

    private void Apply(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (_edit == null || !ApplyName.IsEnabled) return;
        _edit.Apply(_context.Project, Address.Text, Editor.Text, Description.Text);
        LoadProject();
        Status.Text = "Changes applied. Use the project’s Undo command to reverse this change.";
    });
}
