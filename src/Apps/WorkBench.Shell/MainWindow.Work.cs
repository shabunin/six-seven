using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

// The workplace: tables, parameters, properties and the catalog, and what the menus do with the project.
public sealed partial class ProjectView
{
    private sealed record Taken(IReadOnlyList<DomObject> Objects, bool IsCut);

    private readonly ObservableCollection<FormLine> _properties = [];
    private Taken? _clip;
    private bool _isTableUsed;
    private GroupAddress? _lastLinked;

    private void BeginWork()
    {
        Properties.ItemsSource = _properties;
        Equip(Catalog);
        BeginTables();
        Row.Refused += Refuse;
        Closed += (_, _) => Row.Refused -= Refuse;
        Table.PreparingCellForEdit += (_, e) =>
        {
            if (e is { EditingElement: TextBox box, Row.Item: Row row, Column: DataGridBoundColumn { Binding: System.Windows.Data.Binding { Path.Path: { } property } } }) row.Open(property, box);
        };
        BeginActions();
        // A menu has the keyboard for itself, and the field below would not know that the user has left it.
        MenuRibbon.IsKeyboardFocusWithinChanged += (_, e) => { if ((bool)e.NewValue) EndEdit(); };
        Table.AddHandler(LinkChips.VisitEvent, new EventHandler<VisitEventArgs>((_, e) => GoTo(e.Group)));
        // Whatever the mouse is used on is what the menus and the properties are for. The right button selects too, or the menu would be for something else.
        Tree.PreviewMouseDown += (_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is ProjectNode) Use(false); };
        Table.PreviewMouseDown += (_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is Row) Use(true); };
        // It takes the keyboard too, for a menu gives it back to where it was when it closes.
        Tree.PreviewMouseRightButtonDown += (_, e) => Around<TreeViewItem>(e.OriginalSource)?.Focus();
        Table.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (Around<DataGridRow>(e.OriginalSource)?.Item is not Row r) return;
            if (!Table.SelectedItems.Contains(r)) Table.SelectedItem = r;
            if (!Table.IsKeyboardFocusWithin && Around<LinkChip>(e.OriginalSource) == null) Around<DataGridCell>(e.OriginalSource)?.Focus();
        };
    }

    private static T? Around<T>(object? what) where T : DependencyObject
    {
        var d = what as DependencyObject;
        while (d is not (null or T)) d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    private void Refuse(string why)
    {
        // What was asked before the last window was closed may still end.
        if (Frame.Current == this && Frame.Desk.Windows is [var first, ..] && first == Frame) Dispatcher.BeginInvoke(() => MessageBox.Show(Frame, why, "Not possible", MessageBoxButton.OK, MessageBoxImage.Warning));
    }

    /// <summary>Does something that may be refused.</summary>
    private void Try(Action work)
    {
        try { work(); }
        catch (Exception e) when (ValueLine.IsRefusal(e) || e is IOException or UnauthorizedAccessException or InvalidDataException) { Refuse(e.Message); }
    }

    // ------------------------------------------------------------ what is shown

    /// <summary>Where something new goes: what is selected, or the part of the tree.</summary>
    internal object? Target => Selection is [var first, ..] ? first : Node?.Key;

    /// <summary>The device whose parameters can be seen.</summary>
    private Device? CurrentDevice => Selection is [Device d] ? d : Node?.Target as Device;

    /// <summary>
    /// The row of tabs holds what belongs to the chosen thing: its table, the parameters of a device and the apps for it.
    /// All that is for the whole project or for the program has a panel: the catalog, the search, the bus, the downloads and
    /// the messages. Without a project there are no panels. Then the catalog, the bus and the messages have the window for
    /// themselves, and a tab while they are open.
    /// </summary>
    private void UpdatePageTabs()
    {
        foreach (var page in new[] { CatalogPage, BusPage, MessagesPage })
            page.Visibility = page.IsSelected ? Visibility.Visible : Visibility.Collapsed;
        // The search is for the rows of the table, so it is there with the table only.
        TableTools.Visibility = TablePage.IsSelected && TablePage.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        // With no project the start page is all there is. It gets a tab as the way back when something else is open.
        StartPage.Visibility = !_hasWorkplace && !StartPage.IsSelected ? Visibility.Visible : Visibility.Collapsed;
    }
    private bool _hasWorkplace;

    /// <summary>What is chosen in the panel with a tree that was used last, also while the user is at the catalog, for example.</summary>
    private Chosen LastChoice => LastTree?.Project is { } pane ? pane.Chosen : InProject;

    /// <summary>The device whose parameters are at hand, for the key that shows them and for the quick menu. Both can be used where nothing is chosen.</summary>
    private Device? DeviceAtHand
    {
        get
        {
            var c = Here is { Things.Count: > 0 } here ? here : LastChoice;
            // What stands in the table of a device can be something without parameters.
            return _editParameters.Covers(c) ? c.Devices[0] : _activePanel?.Search?.Target != null ? null : LastTree?.Project is { } pane ? pane.SelectedDevice : CurrentDevice;
        }
    }

    /// <summary>What the properties are for: what is chosen, or else the project.</summary>
    private IReadOnlyList<DomObject> ToInspect
    {
        get
        {
            if (_model == null || ActivePanel == null) return [];
            var c = LastChoice;
            return c.Things.Count > 0 ? c.Things
                // With one installation its settings are among those of the project.
                : c.Target is Place { Part: Part.Topology } place && _model.Project.Installations.Count > 1 ? [place.Installation] : [_model.Project];
        }
    }

    /// <summary>Shows what is known of the selected objects.</summary>
    private void ShowSelection()
    {
        ParametersPage.Visibility = CurrentDevice == null ? Visibility.Collapsed : Visibility.Visible;
        UpdatePageTabs();
        // Someone who looks at an app or at the parameters is not taken away from there.
        // The start page has no tab of its own, and it is the right page all the same while there is no project.
        bool isLost = Pages.SelectedItem == StartPage ? _hasWorkplace : Pages.SelectedItem is not TabItem { Visibility: Visibility.Visible };
        if (isLost) Pages.SelectedItem = _hasWorkplace ? TablePage : StartPage;
        ApplyProperties(ToInspect);
        ShowPage();
        TellApps();
        TellOthers();
        UpdateActions();
        RefreshSidebarDrawers();
    }

    /// <summary>Fills the page that is seen; the others wait until they are.</summary>
    private void ShowPage()
    {
        if (ParametersPage.IsSelected) Parameters.Show(CurrentDevice);
        TellCatalogs();
    }

    private void FilterChanged(object sender, TextChangedEventArgs e)
    {
        ClearRows.Visibility = FindRows.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowTable();
    }
    private void ClearFilter(object sender, RoutedEventArgs e) => FindRows.Clear();

    private void VisitRow(object sender, MouseButtonEventArgs e)
    {
        if (Around<DataGridCell>(e.OriginalSource) is { IsReadOnly: true, DataContext: Row row }
            && row.Of is Device or GroupAddress) GoTo(row.Of);
    }

    private void RowsSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Table || !Table.IsKeyboardFocusWithin && !_isTableUsed) return;
        _isTableUsed = true;
        ShowSelection();
    }

    private void TableUsed(object sender, KeyboardFocusChangedEventArgs e) { if (Table.SelectedItems.Count > 0) Use(true); }
    private void TreeUsed(object sender, KeyboardFocusChangedEventArgs e) => Use(false);

    /// <summary>The user works in the table now, or in the tree.</summary>
    private void Use(bool isTable)
    {
        if (_isTableUsed == isTable) return;
        _isTableUsed = isTable;
        ShowSelection();
    }

    /// <summary>Selects an object in the tree, and what is in a device or a function in its table.</summary>
    internal bool GoTo(DomObject target)
    {
        if (_isRefreshWanted) RefreshNow();
        var place = target switch { ComObjectInstanceRef o => o.Parent, ParameterInstanceRef p => p.Parent, GroupAddressRef r => r.ParentBuildingFunction, _ => target };
        if (!SelectNode(n => n.Target == place)) return false;
        // When the tree had it before, only a row of the table was chosen since then.
        Use(false);
        switch (target)
        {
            case ParameterInstanceRef p:
                Pages.SelectedItem = ParametersPage;
                ShowPage();
                Parameters.GoTo(p.ReferenceId());
                break;
            case ComObjectInstanceRef or GroupAddressRef:
                Pages.SelectedItem = TablePage;
                SelectRows([target]);
                break;
        }
        return true;
    }

    /// <summary>Goes to the panel of the project, and chooses there what is chosen in another one.</summary>
    private void ChooseInProject(Chosen c)
    {
        GoToProject();
        if (c.Within is not { } within) { GoTo(c.Things[0]); return; }
        // The tree of the project can be kept to a part that has no such line.
        if (!SelectNode(IsLine)) { SetTreePart(null); SelectNode(IsLine); }
        // The table of the project can be another one of this line, or some rows are not in it because of what was looked for there.
        if (!c.Things.All(Table.Items.OfType<Row>().Select(r => r.Of).Contains)) ShowTable(Tables.Usual(_tables)!.Title);
        SelectRows(c.Things);
        bool IsLine(ProjectNode n) => n.Key.Equals(within);
    }

    /// <summary>The height of the tree while a line is looked for: about two lines.</summary>
    private const double LowTree = 60;

    /// <summary>Selects a line. Those that are not in sight have no item in the tree, so it is brought into sight step by step.</summary>
    internal bool SelectNode(Func<ProjectNode, bool> isWanted, bool reveal = true)
    {
        if (Find(Tree.Items.Cast<ProjectNode>()) is not { } way)
        {
            if (!reveal || Tree.Items.Filter == null || Find(Tree.ItemsSource.Cast<ProjectNode>()) == null) return false;
            ShowTopologyOnly(false);
            return SelectNode(isWanted, reveal: false);
        }
        // Every step on the way fills what is seen of the tree with lines, and only those of the last step are wanted.
        // So the tree is low on the way: two lines are much less work than thirty.
        var most = Tree.MaxHeight;
        if (!IsAtHand()) Tree.MaxHeight = LowTree;
        ItemsControl at = Tree;
        try
        {
            foreach (var n in way)
            {
                at.UpdateLayout();
                if (at.ItemContainerGenerator.ContainerFromItem(n) is not TreeViewItem item)
                {
                    // A line that is marked as selected would be selected while the tree makes its item. What follows a
                    // choice may lay out the window, and the tree cannot do that then. It is selected at the end.
                    n.IsSelected = false;
                    if (PanelOf(at) is { } panel && at.Items.IndexOf(n) is >= 0 and var i) panel.BringIndexIntoViewPublic(i);
                    at.UpdateLayout();
                    // A window that is not shown yet has none at all. They take it from the line later.
                    if (at.ItemContainerGenerator.ContainerFromItem(n) is not TreeViewItem now) { way[^1].IsSelected = true; return true; }
                    item = now;
                }
                at = item;
            }
        }
        finally { Tree.MaxHeight = most; }
        // It is the one that is wanted, and not the others that were marked with it.
        if (_marked.Count > 0 && way[^1] == Node) { ClearMarks(); MarksChanged(); }
        ((TreeViewItem)at).IsSelected = true;
        ((TreeViewItem)at).BringIntoView();
        return true;

        // Whether all lines on the way have their items already.
        bool IsAtHand()
        {
            ItemsControl here = Tree;
            foreach (var n in way)
            {
                if (here.ItemContainerGenerator.ContainerFromItem(n) is not TreeViewItem item) return false;
                here = item;
            }
            return true;
        }

        List<ProjectNode>? Find(IEnumerable<ProjectNode> all)
        {
            // What is in a search folder stands in the project too, and that is the place it belongs to.
            foreach (var n in all.OrderBy(n => n.Key is SearchFolders))
            {
                if (isWanted(n)) return [n];
                if (Find(n.Children) is not { } found) continue;
                n.IsExpanded = true;
                return [n, .. found];
            }
            return null;
        }

        static VirtualizingPanel? PanelOf(DependencyObject d)
        {
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
                if (c is VirtualizingPanel { IsItemsHost: true } p) return p;
                if (PanelOf(c) is { } below) return below;
            }
            return null;
        }
    }

    internal bool SelectRows(IEnumerable<DomObject> objects)
    {
        var wanted = objects.ToHashSet();
        var rows = Table.Items.OfType<Row>().Where(r => wanted.Contains(r.Of)).ToList();
        if (rows.Count == 0) return false;
        _isTableUsed = true;
        Table.Choose(rows);
        Table.ScrollIntoView(rows[0]);
        ShowSelection();
        return true;
    }

    /// <summary>Shows what was just made: in the table where it is seen there, or else in the tree.</summary>
    private void ShowMade(IReadOnlyList<DomObject> made)
    {
        if (made.Count == 0) return;
        // Who adds one after the other from a list beside it goes on in that list.
        var at = Keyboard.FocusedElement ?? FocusManager.GetFocusedElement(Window.GetWindow(Tree) ?? Frame);
        var isHere = at is null or Window || Tree.IsKeyboardFocusWithin || Table.IsKeyboardFocusWithin || QuickIn(Tree).IsKeyboardFocusWithin;
        if (_isRefreshWanted) RefreshNow();
        if (!(TablePage.IsSelected && SelectRows(made) || GoTo(made[0])) || !isHere) return;
        // The user goes there with the keyboard, also from a panel in another window. The next command is for what was made.
        if (Primary.IsVisible) ActivatePanel(null);
        FocusChosen();
    }

    /// <summary>Gives the keyboard to the row or the line that is chosen, so the arrows go on from there.</summary>
    private void FocusChosen()
    {
        if (!_isTableUsed || Table.SelectedItem is not { } first) { Tree.Focus(); return; }
        Table.UpdateLayout();
        Table.CurrentCell = new(first, Table.CurrentColumn ?? Table.ColumnFromDisplayIndex(0));
        if (Table.ItemContainerGenerator.ContainerFromItem(first) is DataGridRow row && Around<DataGridCell>(Table.CurrentColumn!.GetCellContent(row)) is { } cell) cell.Focus();
        else Table.Focus();
    }

    // ------------------------------------------------------------ what is done

    private void Ask(Func<Form?> make) => Try(() =>
    {
        if (make() is not { } form) return;
        var window = new FormWindow(Frame, form);
        if (window.ShowDialog() == true) ShowMade(window.Made);
    });

    private void Take(Chosen c, bool isCut)
    {
        _clip = new(isCut ? [.. c.Things.Where(Workbench.CanDelete)] : c.Things, isCut);
        Word.Text = $"{Fields.Title(_clip.Objects)} {(isCut ? "cut" : "copied")}";
    }

    private static bool CanLink(Taken taken, Chosen with) => with.Kinds == Thing.GroupObject && taken.Objects.Count > 0 && taken.Objects.All(o => o is GroupAddress && o.IsInProject());

    private void Paste(Chosen c)
    {
        if (_clip is not { } clip) return;
        Try(() =>
        {
            if (CanLink(clip, c)) { Workbench.Link([.. c.Things.Cast<ComObjectInstanceRef>()], [.. clip.Objects.Cast<GroupAddress>()]); return; }
            var made = Workbench.Paste(clip.Objects, c.Target, clip.IsCut);
            if (clip.IsCut) _clip = null;
            ShowMade(made);
        });
    }

    private void Delete(Chosen c)
    {
        // What was only found somewhere takes nothing out of the tree or the table that the user is in.
        var isChosen = IsChosen(c);
        if (c.Kinds == Thing.GroupObject) { if (isChosen && _isTableUsed) TakeRows(() => UnlinkObjects(c)); else UnlinkObjects(c); return; }
        var all = c.Things.Where(Workbench.CanDelete).ToList();
        var (devices, groups) = Workbench.Within(all);
        if (Preferences.Current.WarnOnDelete && devices + groups > 1 || Preferences.Current.WarnOnDelete && devices + groups > 0 && all[0] is not (Device or GroupAddress))
        {
            var what = string.Join(" and ", new[] { (devices, "device"), (groups, "group address") }.Where(w => w.Item1 > 0).Select(w => $"{w.Item1} {w.Item2}{(w.Item1 == 1 ? "" : w.Item2[^1] == 's' ? "es" : "s")}"));
            if (MessageBox.Show(Frame, $"{what} will be deleted. This can be undone.", "Delete", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        }
        if (isChosen && _isTableUsed) { TakeRows(() => Try(() => Workbench.Delete(all))); return; }
        var next = isChosen ? Neighbour((ObservableCollection<ProjectNode>)Tree.ItemsSource!, null) : null;
        Try(() => Workbench.Delete(all));
        RefreshNow();
        if (next != null) SelectNode(n => n == next);
    }

    /// <summary>Does something that takes the chosen rows out of the table. The next one is chosen then, as the next line is in the tree.</summary>
    private void TakeRows(Action take)
    {
        var chosen = Table.SelectedItems.Cast<object>().ToHashSet();
        var at = Table.Items.Cast<object>().TakeWhile(r => !chosen.Contains(r)).Count();
        take();
        RefreshNow();
        if (Table.SelectedItems.Count == 0 && Table.Items.Count > 0) Table.SelectedIndex = Math.Min(at, Table.Items.Count - 1);
    }

    /// <summary>What is selected when the selected line of the tree goes: the next one, the one before, or the one above.</summary>
    private ProjectNode? Neighbour(ObservableCollection<ProjectNode> lines, ProjectNode? above)
    {
        if (Node is not { } node) return null;
        var at = lines.IndexOf(node);
        if (at >= 0) return at + 1 < lines.Count ? lines[at + 1] : at > 0 ? lines[at - 1] : above;
        return lines.Select(l => Neighbour(l.Children, l)).FirstOrDefault(n => n != null);
    }

    /// <summary>Goes into what is selected: a row of the table is found in the tree, and a line of the tree shows what is under it.</summary>
    private void OpenSelected(Chosen c)
    {
        if (!IsChosen(c)) { VisitFromPanel(c.Things[0]); return; }
        if (_isTableUsed) { GoTo(c.Things[0] is GroupAddressRef r ? r.GroupAddress : c.Things[0]); return; }
        if (Node is not { } node) return;
        node.IsExpanded = true;
        if (TablePage.Visibility == Visibility.Visible) Pages.SelectedItem = TablePage;
    }

    /// <summary>Shows the parameters of the device, or of the one that the group objects are in.</summary>
    private void EditParameters(Chosen c)
    {
        if (c.Devices is not [var device]) return;
        if (!OnProject) VisitFromPanel(device);
        if (Node?.Target != device && !GoTo(device)) return;
        ShowTab(ParametersPage);
        ShowPage();
    }

    /// <summary>Brings the properties into sight, and the keyboard to the first of them.</summary>
    private void ShowProperties(Chosen c)
    {
        if (c.Things is [var found] && !IsChosen(c) && _activePanel?.Project?.Current != found) VisitFromPanel(found);
        EnsureSidebarExpanded(SidebarSection.Properties);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Properties.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
    }

    /// <summary>What an extended copy is made of: what was copied and is still there, or else what is chosen.</summary>
    private IReadOnlyList<DomObject> ToCopyWide(Chosen c) => _clip is { IsCut: false, Objects.Count: > 0 } clip && clip.Objects.All(o => o.IsInProject()) ? clip.Objects : c.Things;

    internal void PasteExtended() => PasteExtended(Here);
    private void PasteExtended(Chosen c)
    {
        var sources = ToCopyWide(c);
        // What was copied goes to where the user is now, when copies of it can be there.
        CopyWide(sources, sources == c.Things ? null : c.Target);
    }

    /// <param name="near">Where the copies are wanted, when that is known.</param>
    private void CopyWide(IReadOnlyList<DomObject> sources, object? near = null) => Try(() =>
    {
        var window = new ExtendedCopyWindow(Frame, sources, near);
        if (window.ShowDialog() == true) ShowMade(window.Made);
    });

    /// <summary>Takes devices out of their lines. They keep all the rest, and wait for a new line.</summary>
    private void Park(Chosen c) => Try(() => Workbench.Paste(c.Things, new Place(((Device)c.Things[0]).Installation, Part.WithoutLine), true));

    /// <summary>In the table of a group address only the links to this one go.</summary>
    private void UnlinkObjects(Chosen c) => Try(() => Workbench.Unlink([.. c.Things.OfType<ComObjectInstanceRef>()], (IsChosen(c) ? Node?.Target : c.Within) is GroupAddress g ? [g] : null));

    /// <summary>Keeps the selected devices with their parameters for other projects.</summary>
    internal void KeepAsTemplates() => KeepAsTemplates(Here);
    private void KeepAsTemplates(Chosen c) => Try(() =>
    {
        var devices = c.Things.Cast<Device>().ToList();
        if (new FormWindow(Frame, Forms.Template(devices, _templates)).ShowDialog() == true) Word.Text = $"{(devices.Count == 1 ? "Device" : $"{devices.Count} devices")} added to Device Templates in the catalog.";
    });

    private static T Waiting<T>(Func<T> work)
    {
        Mouse.OverrideCursor = Cursors.Wait;
        try { return work(); }
        finally { Mouse.OverrideCursor = null; }
    }

    /// <param name="target">Where they go: what is chosen in a tree, or what a product was dropped on.</param>
    /// <param name="from">The first address that is wanted, as its last part. 0 for the first that is free.</param>
    private IReadOnlyList<Device> AddDevices(CatalogEntry product, int count, object? target, int from = 0) => Waiting(() =>
    {
        var made = DeviceTemplate.Is(product) ? TemplateLibrary.AddDevices(_model!, product.File, target, count, from) : Workbench.AddDevices(_model!, product, target, count, from);
        Word.Text = $"Added {made[0].IndividualAddressString}{(made.Count > 1 ? $" – {made[^1].IndividualAddressString}" : "")} {product.Name}";
        return made;
    });

    // ------------------------------------------------------------ the menu

    internal void NewProject(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (_library.Master is not { } master)
        {
            MessageBox.Show(Frame, "The KNX master data are required to create a project. Select any .knxproj or .knxprod file to load them. This is needed only once.", "New project", MessageBoxButton.OK, MessageBoxImage.Information);
            var ask = new OpenFileDialog { Filter = "Projects and product databases (*.knxproj, *.knxprod)|*.knxproj;*.knxprod" };
            if (ask.ShowDialog(Frame) != true) return;
            using (var from = KnxArchive.Open(ask.FileName)) _library.KeepMaster(from);
            master = _library.Master ?? throw new ValueException("The file contains no KNX master data.");
        }
        new FormWindow(Frame, Forms.NewProject(master, file => { Frame.Destination().Show(new ProjectWorkspace(file)); })).ShowDialog();
    });

    internal void ShowCatalog(object sender, RoutedEventArgs e)
    {
        if (_model != null) { ShowTool(CatalogKind); return; }
        ShowTab(CatalogPage);
        TellCatalogs();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Catalog.Search.Focus());
    }

    private void ShowMessages(object sender, RoutedEventArgs e)
    {
        if (_model == null) ShowTab(MessagesPage);
        else ShowTool(MessagesKind);
    }

    private void ShowJobs(object sender, RoutedEventArgs e) => ShowTool(JobsKind);

    private void ToggleProperties(object sender, RoutedEventArgs e)
    {
        // The overview hides the panel. The menu item has changed its own mark, and that is used when the overview closes.
        if (_overviewOpen) return;
        var seen = PropertiesPanel.Visibility != Visibility.Visible;
        PropertiesItem.IsChecked = seen;
        PropertiesPanel.Visibility = PropertiesSplitter.Visibility = seen ? Visibility.Visible : Visibility.Collapsed;
        CollapsedRail.Visibility = _model != null && !seen ? Visibility.Visible : Visibility.Collapsed;
        if (!seen) _propertiesWidth = PropertiesColumn.Width;
        PropertiesColumn.Width = seen ? _propertiesWidth : new GridLength(0);
    }
    private GridLength _propertiesWidth;

    /// <summary>What a key does with the things that are chosen in the project. In an app these keys belong to it, and where one writes they do too.</summary>
    private Act? ActOf(Key key, ModifierKeys modifiers) => IsWriting || !Tree.IsKeyboardFocusWithin && !Table.IsKeyboardFocusWithin ? null : ActWith(key, modifiers);
    private Act? ActWith(Key key, ModifierKeys modifiers) => Array.Find([.. _acts, .. _loading], a => a != null && a.Key != Key.None && a.Key == key && a.Modifiers == modifiers);
    private static bool IsWriting => Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase;

    internal void Shortcut(object sender, KeyEventArgs e)
    {
        // Del on an address means that address, and not all of them.
        if (Keyboard.FocusedElement is LinkChip chip && chip.Take(e)) return;
        if (PanelKey(e)) return;
        var (key, modifiers) = (e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        // Text boxes have an undo of their own.
        var isText = IsWriting;
        // Esc hides the menu bar only from the bar itself, with no menu open. Elsewhere the key belongs to what
        // has the focus, such as an edit in a cell. The menu gets the key first, so that it gives the focus back.
        if (key == Key.Escape && MenuRibbon.IsKeyboardFocusWithin && !Bar.Items.OfType<MenuItem>().Any(m => m.IsSubmenuOpen))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => MenuRibbon.Visibility = Visibility.Collapsed);
            return;
        }
        if (_overviewOpen && (key == Key.Escape || (key, modifiers) == (Key.W, ModifierKeys.Control))) { SetOverview(false); e.Handled = true; return; }
        Action? what = (key, modifiers) switch
        {
            (Key.Left, ModifierKeys.Alt) when _model != null && _back.Count > 0 => () => NavigateBack(this, e),
            (Key.Right, ModifierKeys.Alt) when _model != null && _forward.Count > 0 => () => NavigateForward(this, e),
            (Key.Down, ModifierKeys.Alt) when LinksColumn.Focused is { } chips => chips.ShowAll,
            (Key.F, ModifierKeys.Control) when TablePage.IsSelected && _activePanel is not { IsOfApp: true } => () => { FindRows.Focus(); FindRows.SelectAll(); },
            (Key.Enter, ModifierKeys.None) when !isText && Table.IsKeyboardFocusWithin &&
                Table.SelectedItem is Row row && row.Of is Device or GroupAddress => () => GoTo(row.Of),
            (Key.F, ModifierKeys.Control | ModifierKeys.Shift) when _model != null => () => FindProject(this, e),
            (Key.S, ModifierKeys.Control | ModifierKeys.Shift) when _model != null => () => SaveProjectAs(this, e),
            (Key.W, ModifierKeys.Control) when _model != null && !IsOnDeviceApp => () => CloseWorkTab(_workIndex),
            (Key.N, ModifierKeys.Control) or (Key.N, ModifierKeys.Control | ModifierKeys.Shift) => () => NewProject(this, e),
            (Key.O, ModifierKeys.Control) => () => OpenProject(this, e),
            (Key.P, ModifierKeys.Control) => () => PrintProject(this, e),
            (Key.S, ModifierKeys.Control) when _model != null => () => { if ((Locked ?? NoFile) is { } locked) Word.Text = locked; else if (_model.File.IsChanged || UnsavedCopy) SaveProject(this, e); },
            (Key.K, ModifierKeys.Control) => () => ShowCatalog(this, e),
            (Key.B, ModifierKeys.Control) when !isText => () => ShowBus(this, e),
            (Key.Z, ModifierKeys.Control) when !isText => () => Undo(this, e),
            (Key.Y, ModifierKeys.Control) when !isText => () => Redo(this, e),
            (Key.F4, ModifierKeys.None) or (Key.F8, ModifierKeys.None) when _model != null && !_overviewOpen => () => ToggleProperties(this, e),
            // The keys below are those of other KNX tools, for those who know them by hand.
            (Key.Enter, ModifierKeys.Alt) when _model != null && !_overviewOpen => () => ShowProperties(Here),
            (Key.F4, ModifierKeys.Shift) when _model != null => () => CloseCurrent(this, e),
            (Key.F4, ModifierKeys.Control) when _model != null && !IsOnDeviceApp => () => CloseWorkTab(_workIndex),
            (Key.A, ModifierKeys.Control | ModifierKeys.Shift) when !isText && AddQuick.IsEnabled => () => AddUsual(this, e),
            (Key.A, ModifierKeys.Control | ModifierKeys.Alt) when !isText && AddQuick.IsEnabled => () => ShowAddMenu(this, e),
            (Key.M, ModifierKeys.Control) when _model != null && !isText => () => ShowDiagnostics(DiagnosticsView.BusMonitor),
            (Key.M, ModifierKeys.Control | ModifierKeys.Shift) when _model != null && !isText => () => ShowDiagnostics(DiagnosticsView.GroupMonitor),
            (Key.F7, ModifierKeys.Control) when _model != null => () => ShowSection(Part.Buildings),
            (Key.F8, ModifierKeys.Control) or (Key.F12, ModifierKeys.Control) when _model != null => () => ShowSection(Part.Topology),
            (Key.F9, ModifierKeys.Control) when _model != null => () => PrintProject(this, e),
            (Key.F10, ModifierKeys.Control) when _model != null => () => ShowSection(Part.GroupAddresses),
            (Key.F11, ModifierKeys.Control) when _model != null => () => ShowSection(null),
            (Key.F7, ModifierKeys.Control | ModifierKeys.Shift) when _model != null => () => EnsureSidebarExpanded(SidebarSection.Operations),
            (Key.F5, ModifierKeys.Control | ModifierKeys.Shift) when _model != null => () => EnsureSidebarExpanded(SidebarSection.Workspaces),
            (Key.W, ModifierKeys.Control | ModifierKeys.Shift) when _model != null => ResetPanels,
            (Key.F12, ModifierKeys.Control | ModifierKeys.Shift) when _model != null => () => SplitSideways(true),
            // Nobody who works in the table means the line of the tree by this.
            (Key.Delete, ModifierKeys.None) or (Key.X, ModifierKeys.Control) when Table.IsKeyboardFocusWithin && Table.SelectedItems.Count == 0 => null,
            _ when ActOf(key, modifiers) is { } act && Here is var here && act.Can(here) => () => act.Do(here),
            _ => null,
        };
        if (what == null) return;
        e.Handled = true;
        // A key that works on the project brings the project back first. New, open, save and print do not need it.
        if (!(modifiers.HasFlag(ModifierKeys.Control) && key is Key.N or Key.O or Key.S or Key.P)) SetOverview(false);
        EndEdit();
        what();
    }
}
