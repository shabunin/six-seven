using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

// Each view owns its selection and filter. Only the project model and the undo stack are shared.
public partial class ProjectPane : UserControl
{
    private readonly ObservableCollection<ProjectNode> _roots = [];
    private readonly Part _part;
    private readonly ProjectWorkspace _workspace;
    private readonly LiveDiagnostics _live;
    private readonly Action<DomObject> _visit;
    private readonly Action<DomObject> _inspect;
    private Table? _table;
    private readonly Dictionary<ushort, GroupAddressRow> _visible = [];
    private Device? SelectedDevice => (Outline.SelectedItem as ProjectNode)?.Target as Device;
    internal DomObject? Current => ParametersPage.IsSelected ? SelectedDevice :
        (List.SelectedItem as Row)?.Of ?? (Outline.SelectedItem as ProjectNode)?.Target;
    /// <summary>Where something new goes: the row that is chosen, or else the line of the tree, which can be a whole part of the project.</summary>
    internal object? Target => (List.SelectedItem as Row)?.Of ?? (Outline.SelectedItem as ProjectNode)?.Key;
    /// <summary>What can be worked with here: the rows that are chosen, or else the line of the tree.</summary>
    internal Chosen Chosen => ParametersPage.IsSelected && SelectedDevice is { } device ? new([device])
        : List.SelectedItems.Count > 0 ? new([.. List.SelectedItems.OfType<Row>().Select(r => r.Of)])
        : Outline.SelectedItem is ProjectNode n ? new(n.Target is { } target ? [target] : [], n.Key, n.Text) { Listed = () => List.Items.OfType<DeviceRow>().Select(r => (Device)r.Of).Distinct() } : Chosen.Nothing;
    /// <summary>Something else can be chosen now, or nothing.</summary>
    internal Action? ChoiceChanged { get; init; }
    private int _version = -1;
    private bool _fitting;
    internal ProjectPane(TreeView tree, ProjectWorkspace workspace, Part part, string title, LiveDiagnostics live,
        Action<DomObject> visit, Action<DomObject> inspect, Action<string> status, object scope)
    {
        (_workspace, _part, _live, _visit, _inspect) = (workspace, part, live, visit, inspect);
        InitializeComponent();
        Outline.ItemContainerStyle = tree.ItemContainerStyle;
        Outline.ItemTemplate = tree.ItemTemplate;
        Title.Text = title;
        Options.Icon = part switch
        {
            Part.Topology => Icons.Topology,
            Part.Buildings => Icons.Home,
            Part.Trades => Icons.Catalog,
            _ => Icons.Groups
        };
        Outline.ItemsSource = _roots;
        foreach (var e in new[] { TreeViewItem.ExpandedEvent, TreeViewItem.CollapsedEvent }) Outline.AddHandler(e, new RoutedEventHandler((_, _) => { if (_there != null) ProjectNode.Show(_roots, _there); }));
        List.RowStyle = GridColumns.VisitedRow;
        GridColumns.ChooseColumnsAtHeadings(List, () => _table, ApplyFilter);
        Looks.Follow(this, _ => GridColumns.Resize(List));
        Dragging.Attach(List, scope, () => _workspace, status);
        Dragging.Attach(Outline, scope, () => _workspace, status);
        Refresh();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                FindRows();
                e.Handled = true;
            }
        };
    }

    internal void FindRows()
    {
        ObjectsPage.IsSelected = true;
        Query.Focus();
        Query.SelectAll();
    }

    internal void Refresh()
    {
        if (_workspace.Version == _version) return;
        _version = _workspace.Version;
        _fitting = true;
        var first = _roots.Count == 0;
        ProjectTree.Fit(_roots, [.. ProjectTree.WithFolders(_workspace.Project, _part).Where(n => n.Key is SearchFolders || n.Key is Place p && p.Part == _part)]);
        if (first)
        {
            foreach (var root in _roots.Where(r => r.Key is Place))
            {
                root.IsExpanded = true;
                foreach (var child in root.Children) child.IsExpanded = true;
            }
            if (_roots.FirstOrDefault(r => r.Key is Place) is { } place) place.IsSelected = true;
        }
        _fitting = false;
        Populate();
    }

    private ILookup<string, Person>? _there;
    /// <summary>Shows who else in the session is where.</summary>
    internal void Show(ILookup<string, Person>? there)
    {
        _there = there;
        ProjectNode.Show(_roots, there);
        Row.Show(List.ItemsSource, there);
    }

    /// <summary>The user has chosen other columns.</summary>
    internal void Renew() => ApplyFilter();

    private void NodeChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_fitting) return;
        Populate();
        if (Outline.IsKeyboardFocusWithin && e.NewValue is ProjectNode { Target: { } target }) _inspect(target);
    }

    private void Populate()
    {
        var node = Outline.SelectedItem as ProjectNode ?? _roots.FirstOrDefault(r => r.Key is Place);
        _table = Tables.For(node);
        bool device = SelectedDevice != null;
        if (!device) ObjectsPage.IsSelected = true;
        // A single page needs no tab.
        ObjectsPage.Visibility = ParametersPage.Visibility = device ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilter();
        if (ParametersPage.IsSelected) ShowParameters();
        ChoiceChanged?.Invoke();
    }

    private void SectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Sections || ParametersPage == null) return;
        TableSearch.Visibility = ParametersPage.IsSelected ? Visibility.Collapsed : Visibility.Visible;
        if (ParametersPage.IsSelected) ShowParameters();
        if (Current is { } current && IsVisible) _inspect(current);
        ChoiceChanged?.Invoke();
    }

    private void ShowParameters()
    {
        if (SelectedDevice is not { } device) return;
        if (ParametersPage.Content is not ParameterView editor) ParametersPage.Content = editor = new();
        editor.Show(device);
    }

    private void Filter(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void ApplyFilter()
    {
        _visible.Clear();
        if (_table == null) { List.ItemsSource = null; Heading.Text = ""; return; }
        var query = Query.Text.Trim();
        var target = (List.SelectedItem as Row)?.Of;
        GridColumns.Fill(List, _table, canEdit: false);
        var rows = _table.With(query, (Column[])List.Tag);
        Row.Show(rows, _there);
        List.ItemsSource = rows;
        RefreshValues();
        List.SelectedItem = rows.FirstOrDefault(r => r.Of == target);
        if (SelectedDevice != null)
        {
            ObjectsPage.Header = $"{_table.Title} ({rows.Count})";
            Heading.Text = ((ProjectNode)Outline.SelectedItem).Text;
        }
        else Heading.Text = $"{_table.Title}   {rows.Count}";
    }

    internal void RefreshValues()
    {
        _visible.Clear();
        if (List.Items.Count == 0 || List.Items[0] is not GroupAddressRow) return;
        foreach (var row in List.Items.OfType<GroupAddressRow>())
        {
            var group = (GroupAddress)row.Of;
            if (!_live.For(group.ParentInstallation)) { row.Live = ""; continue; }
            _visible[group.Address] = row;
            row.Live = _live.Latest(group.Address);
        }
    }

    internal void UpdateValue(ushort number, string value)
    {
        if (_visible.TryGetValue(number, out var row)) row.Live = value;
    }

    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is Row r && !_fitting && IsVisible) _inspect(r.Of);
        ChoiceChanged?.Invoke();
    }

    private void Go(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e.OriginalSource) is { } row) _visit(row.Of);
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || List.SelectedItem is not Row row) return;
        e.Handled = true;
        _visit(row.Of);
    }

    private static Row? RowAt(object source) => TableGrid.Around<DataGridRow>(source)?.Item as Row;
}
