using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

// The table of the workplace: the tabs for the kinds of things below a line of the tree, its columns, and several
// lines of the tree that are chosen together.
public sealed partial class ProjectView
{
    private const int MostTabs = 3;
    private PageTab[] _tabsBefore = [], _tabsAfter = [];
    /// <summary>All tables of what is chosen in the tree, and the one that is seen.</summary>
    private IReadOnlyList<Table> _tables = [];
    private Table? _table;
    /// <summary>The table that the user looked at last, for each kind of line in the tree.</summary>
    private readonly Dictionary<string, string> _tableOf = [];
    private object[] _shownNodes = [];
    private readonly List<ProjectNode> _marked = [];
    private ProjectNode? _markFrom;

    /// <summary>The table that is seen now.</summary>
    internal Table? CurrentTable => _table;

    private Preferences _preferences = new();

    private void BeginTables()
    {
        Pages.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            // In a narrow panel the search gives way to the tabs.
            FindRows.MaxWidth = Math.Max(80 * Looks.Scale, e.NewSize.Width * 0.35);
            Pages.ShowTab();
        };
        _preferences = Preferences.Load(_settings.Folder);
        _preferences.Changed += PreferencesChanged;
        Closed += (_, _) => _preferences.Changed -= PreferencesChanged;
        // One page has the grid. The tabs beside it only say what else there is, and bring it into that grid.
        _tabsBefore = [.. Enumerable.Range(0, MostTabs).Select(_ => new PageTab { Visibility = Visibility.Collapsed })];
        _tabsAfter = [.. Enumerable.Range(0, MostTabs).Select(_ => new PageTab { Visibility = Visibility.Collapsed })];
        foreach (var t in _tabsBefore) Pages.Items.Insert(Pages.Items.IndexOf(TablePage), t);
        for (var i = 0; i < MostTabs; i++) Pages.Items.Insert(Pages.Items.IndexOf(TablePage) + 1 + i, _tabsAfter[i]);
        GridColumns.ChooseColumnsAtHeadings(Table, () => _table, ShowTable);
        Table.RowStyle = GridColumns.VisitedRow;
        Looks.Follow(this, Redress);
        ColumnsMenu.SubmenuOpened += (_, e) => { if (e.OriginalSource == ColumnsMenu && _table is { } t) GridColumns.FillChooser(ColumnsMenu.Items, t, ShowTable); };
        Tree.PreviewMouseLeftButtonDown += MarkByMouse;
        Tree.PreviewKeyDown += MarkByKey;
    }

    private void PreferencesChanged()
    {
        ShowTable();
        foreach (var p in _panels) p.Project?.Renew();
        Monitors.CheckFile();
        SetKeeper();
    }

    // ------------------------------------------------------------ several lines of the tree

    /// <summary>The lines of the tree that the table is for, in the order in which they stand there.</summary>
    private IReadOnlyList<ProjectNode> Nodes => _marked.Count > 1 ? _marked : Node is { } n ? [n] : [];

    private void MarkByMouse(object sender, MouseButtonEventArgs e)
    {
        if (Around<TreeViewItem>(e.OriginalSource)?.DataContext is not ProjectNode node || Around<System.Windows.Controls.Primitives.ToggleButton>(e.OriginalSource) != null) return;
        var modifiers = Keyboard.Modifiers;
        if (modifiers is ModifierKeys.Control or ModifierKeys.Shift && Node != null)
        {
            e.Handled = true;
            Mark(node, modifiers == ModifierKeys.Shift);
            Tree.Focus();
        }
        else if (_marked.Count > 0 && node == Node) { ClearMarks(); MarksChanged(); }
    }

    // Escape leaves only the line that was chosen first.
    private void MarkByKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _marked.Count > 0) { e.Handled = true; ClearMarks(); MarksChanged(); }
    }

    /// <summary>Takes a line to those that are chosen, or out of them.</summary>
    /// <param name="toHere">All lines in sight from the last one to this.</param>
    internal void Mark(ProjectNode node, bool toHere = false)
    {
        if (Node is not { } first) return;
        var seen = InSight().ToList();
        if (toHere)
        {
            var (from, to) = (seen.IndexOf(_markFrom ?? first), seen.IndexOf(node));
            if (from < 0 || to < 0) return;
            foreach (var n in _marked) n.IsMarked = false;
            _marked.Clear();
            _marked.AddRange(seen[Math.Min(from, to)..(Math.Max(from, to) + 1)]);
        }
        else
        {
            if (_marked.Count == 0) _marked.Add(first);
            _markFrom = node;
            if (!_marked.Remove(node)) _marked.Add(node);
            node.IsMarked = false;
            _marked.Sort((a, b) => seen.IndexOf(a) - seen.IndexOf(b));
        }
        if (_marked.Count < 2) ClearMarks();
        foreach (var n in _marked) n.IsMarked = true;
        MarksChanged();
    }

    private void ClearMarks()
    {
        foreach (var n in _marked) n.IsMarked = false;
        _marked.Clear();
        _markFrom = null;
    }

    private void MarksChanged()
    {
        _isTableUsed = false;
        ShowTable();
        if (_marked.Count > 1 && TablePage.Visibility == Visibility.Visible) Pages.SelectedItem = TablePage;
        ShowSelection();
    }

    /// <summary>The lines of the tree that are not in a closed one, from top to bottom.</summary>
    private IEnumerable<ProjectNode> InSight()
    {
        return Tree.Items.OfType<ProjectNode>().SelectMany(Open);
        static IEnumerable<ProjectNode> Open(ProjectNode n) => n.IsExpanded ? n.Children.SelectMany(Open).Prepend(n) : [n];
    }

    /// <summary>What went out of the project is not chosen any more.</summary>
    private void CheckMarks()
    {
        if (_marked.Count == 0) return;
        var all = Tree.Items.OfType<ProjectNode>().SelectMany(n => n.All).ToHashSet();
        foreach (var gone in _marked.Where(n => !all.Contains(n)).ToList()) { gone.IsMarked = false; _marked.Remove(gone); }
        if (_marked.Count < 2) ClearMarks();
    }

    // ------------------------------------------------------------ the table

    private static string KindOf(IReadOnlyList<ProjectNode> nodes) => string.Join(' ', nodes.Select(n => n.Key switch
    {
        Place p => $"{p.Part}",
        GroupRange { ParentRange: null } => "Main group",
        SearchFolder f => $"{f.Kind}",
        var k => k.GetType().Name,
    }).Distinct().Order());

    private void ShowTable()
    {
        var nodes = Nodes;
        _tables = Tables.All(nodes);
        var isSame = _shownNodes.SequenceEqual(nodes.Select(n => n.Key));
        _table = _tableOf.TryGetValue(KindOf(nodes), out var chosen) && _tables.FirstOrDefault(t => t.Title == chosen) is { } it ? it : Tables.Usual(_tables);
        // A project always has this page, also while nothing is chosen in it.
        TablePage.Visibility = _table == null && !_hasWorkplace ? Visibility.Collapsed : Visibility.Visible;
        Table.Visibility = _table == null ? Visibility.Hidden : Visibility.Visible;
        ShowTableTabs();
        UpdateBreadcrumbs();
        if (_table is not { } table)
        {
            (Table.ItemsSource, _shownNodes) = (null, []);
            (TablePage.Header, TablePage.ToolTip) = ("Nothing is chosen", null);
            return;
        }
        // A search is for the place where it was typed.
        if (!isSame && FindRows.Text.Length != 0)
        {
            FindRows.Clear();
            return;
        }
        // The row of places above tells where the table is from, and so does its tab to the mouse.
        TablePage.ToolTip = nodes.Count == 1 ? nodes[0].Text : $"{nodes.Count} places";
        TablePage.Icon = table.Icon;
        var isNew = GridColumns.Fill(Table, table, canEdit: Locked == null);
        var rows = table.With(FindRows.Text.Trim(), (Column[])Table.Tag);
        TablePage.Header = $"{table.Title} ({rows.Count})";
        if (isNew || Table.ItemsSource is not ObservableCollection<Row> now) Table.ItemsSource = new ObservableCollection<Row>(rows);
        else if (isSame) Row.Fit(now, rows);
        else if (CanKeepRows(table))
        {
            // Another place with the same columns. A new list would make the grid build all its rows and cells again,
            // and that is most of the time a choice in the tree takes. So the rows it has are filled anew.
            Table.UnselectAll();
            Row.Put(now, rows);
        }
        else Table.ItemsSource = new ObservableCollection<Row>(rows);
        Row.Show(Table.ItemsSource, There);
        GridColumns.Group(Table, table.IsGrouped);
        _shownNodes = [.. nodes.Select(n => n.Key)];
        UpdateLiveTable();
    }

    /// <summary>Whether the grid can show another table in the rows it has: they are in no order of the user's and under no headings, and nothing is being written into them.</summary>
    private bool CanKeepRows(Table next) => !next.IsGrouped && Table.Items.GroupDescriptions is null or { Count: 0 } && Table.Items.SortDescriptions.Count == 0
        && Table.Items is System.ComponentModel.IEditableCollectionView { IsEditingItem: false, IsAddingNew: false };

    /// <summary>Puts the names of the other tables on the tabs before and after the one with the grid.</summary>
    private void ShowTableTabs()
    {
        var at = _table == null ? 0 : Math.Max(0, _tables.ToList().IndexOf(_table));
        for (var i = 0; i < MostTabs; i++)
        {
            // Those before it stand right beside it, so the free ones are at the left end.
            Set(_tabsBefore[i], at - MostTabs + i);
            Set(_tabsAfter[i], at + 1 + i);
        }

        void Set(PageTab tab, int index)
        {
            var table = _table != null && index >= 0 && index < _tables.Count ? _tables[index] : null;
            (tab.DataContext, tab.Icon, tab.Header) = (table, table?.Icon, table == null ? null : $"{table.Title} ({table.Count})");
            tab.Visibility = table == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>A tab beside the grid was chosen: its table comes into the grid.</summary>
    private bool IsOtherTable(object? page)
    {
        if (page is not PageTab tab || !_tabsBefore.Contains(tab) && !_tabsAfter.Contains(tab)) return false;
        if (tab.DataContext is Table table) ShowTable(table.Title);
        Pages.SelectedItem = TablePage;
        TablePage.Focus();
        return true;
    }

    /// <summary>Shows one of the tables that the chosen line of the tree has.</summary>
    internal void ShowTable(string title)
    {
        if (_tables.All(t => t.Title != title)) return;
        _tableOf[KindOf(Nodes)] = title;
        _isTableUsed = false;
        FindRows.Clear();
        ShowTable();
        ShowSelection();
    }
}
