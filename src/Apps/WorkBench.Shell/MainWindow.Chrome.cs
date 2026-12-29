using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

// Workplace chrome: persistent Overview, clickable breadcrumbs, back/forward history,
// contextual toolbar dropdowns, uniform panel switcher, and right accordion sidebar.
public sealed partial class ProjectView
{
    private enum PropTab { Settings, Comments, Info }
    private enum SidebarSection { Properties, Groups, Find, Workspaces, Todo, Operations, History }

    private PropTab _propTab = PropTab.Settings;
    private SidebarSection _sidebar = SidebarSection.Properties;
    private Part? _treePart;
    private bool _overviewOpen;
    private readonly List<object> _back = [];
    private readonly List<object> _forward = [];
    private object? _currentNav;
    private bool _navigating;
    private IReadOnlyList<DomObject> _inspected = [];


    // ------------------------------------------------------------ Overview & Top Bar

    internal bool IsOverviewOpen => _overviewOpen;

    private void ToggleOverview(object sender, RoutedEventArgs e)
    {
        if (_model == null) return;
        SetOverview(!_overviewOpen);
    }

    internal void SetOverview(bool open)
    {
        if (_model == null) open = false;
        if (open == _overviewOpen) return;
        // No edit stays open in a table that is not seen.
        if (open && (!Table.CommitEdit(DataGridEditingUnit.Cell, true) || !Table.CommitEdit(DataGridEditingUnit.Row, true))) return;
        _overviewOpen = open;
        OverviewHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        WorkplaceBar.Visibility = _model != null && !open ? Visibility.Visible : Visibility.Collapsed;
        // The project under the overview takes no keys and no focus.
        DockRoot.IsEnabled = !open;
        if (_model != null)
        {
            if (open)
            {
                if (PropertiesPanel.Visibility == Visibility.Visible) _propertiesWidth = PropertiesColumn.Width;
                PropertiesPanel.Visibility = PropertiesSplitter.Visibility = CollapsedRail.Visibility = Visibility.Collapsed;
                PropertiesColumn.Width = new GridLength(0);
            }
            else
            {
                bool showProp = PropertiesItem.IsChecked;
                PropertiesPanel.Visibility = PropertiesSplitter.Visibility = showProp ? Visibility.Visible : Visibility.Collapsed;
                CollapsedRail.Visibility = !showProp ? Visibility.Visible : Visibility.Collapsed;
                PropertiesColumn.Width = showProp ? _propertiesWidth : new GridLength(0);
            }
        }
        if (open) PopulateOverview();
        // The keys go to the project again, as after a click on it, or to what is seen in its place.
        else if (!DockRoot.IsKeyboardFocusWithin) FocusNext();
        Frame.RefreshHeader();
    }

    private void PopulateOverview()
    {
        OverviewHost.Reset();
    }

    internal IReadOnlyList<OpenCard> OpenCards() => [.. Frame.Desk.Tabs.Where(t => t.Model != null && (_together.Views.Contains(t) ? t == this : t.IsFirst)).Select(t => new OpenCard(t,
        t.ShownName(),
        t == this ? "Active" : t.OwnDraft == null && t.Model!.File.IsChanged ? "Unsaved changes" : "Open",
        t.Model!.File.FilePlace ?? t._copySource ?? (t.OwnDraft is { } d ? $"Session {d.Session}" : "In memory"), t == this))];

    private void NewTabClick(object sender, RoutedEventArgs e)
    {
        if (_model != null && !_overviewOpen) NewWorkTab();
        else OpenProject(sender, e);
    }

    private void ToggleMenuBar(object sender, RoutedEventArgs e) =>
        MenuRibbon.Visibility = MenuRibbon.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void CloseMenuBar(object sender, RoutedEventArgs e) =>
        MenuRibbon.Visibility = Visibility.Collapsed;

    /// <summary>Shows the menu bar and goes into it, as Alt does with a menu that is always there.</summary>
    internal void OpenMenuBar()
    {
        if (MenuRibbon.Visibility == Visibility.Visible) return;
        MenuRibbon.Visibility = Visibility.Visible;
        MenuRibbon.UpdateLayout();
        Bar.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsEnabled)?.Focus();
    }

    // ------------------------------------------------------------ Navigation History & Breadcrumbs

    private void RecordNavigation(ProjectNode? node)
    {
        if (_navigating || _restoring || node == null) return;
        if (Equals(_currentNav, node.Key)) return;
        if (_currentNav != null)
        {
            _back.Add(_currentNav);
            if (_back.Count > 40) _back.RemoveAt(0);
            _forward.Clear();
        }
        _currentNav = node.Key;
        UpdateNavigationButtons();
    }

    private void ClearNavigation()
    {
        _back.Clear();
        _forward.Clear();
        _currentNav = null;
        UpdateNavigationButtons();
        BreadcrumbTrail.Children.Clear();
    }

    private void UpdateNavigationButtons()
    {
        if (BackButton == null || ForwardButton == null) return;
        BackButton.IsEnabled = _back.Count > 0;
        ForwardButton.IsEnabled = _forward.Count > 0;
    }

    private void NavigateBack(object sender, RoutedEventArgs e)
    {
        if (_back.Count == 0 || _model == null) return;
        var target = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        if (_currentNav != null) _forward.Add(_currentNav);
        NavigateToKey(target);
    }

    private void NavigateForward(object sender, RoutedEventArgs e)
    {
        if (_forward.Count == 0 || _model == null) return;
        var target = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        if (_currentNav != null) _back.Add(_currentNav);
        NavigateToKey(target);
    }

    private void NavigateToKey(object key)
    {
        _navigating = true;
        try
        {
            _currentNav = key;
            if (ProjectPanel.IsOpen) ActivatePanel(null);
            SelectNode(n => Equals(n.Key, key));
        }
        finally
        {
            _navigating = false;
            UpdateNavigationButtons();
        }
    }

    private void UpdateBreadcrumbs()
    {
        if (BreadcrumbTrail == null) return;
        BreadcrumbTrail.Children.Clear();
        if (_model == null) { Breadcrumb.Text = ""; return; }
        if (ActivePanel == null) { Breadcrumb.Text = ""; return; }
        if (_activePanel == null && _marked.Count > 1)
        {
            Breadcrumb.Text = $"Multiple selection ({_marked.Count})";
            BreadcrumbTrail.Children.Add(new TextBlock { Text = Breadcrumb.Text, FontWeight = FontWeights.SemiBold, Ink = Palette.Text, Margin = new(6, 3, 6, 3), VerticalAlignment = VerticalAlignment.Center });
            return;
        }

        if (_activePanel != null)
        {
            Breadcrumb.Text = _activePanel.Title;
            var btn = new ToolButton { Content = _activePanel.Title, Padding = new(7, 3, 7, 3), FontWeight = FontWeights.SemiBold };
            btn.Click += (_, _) => FocusPanel(_activePanel);
            BreadcrumbTrail.Children.Add(btn);
            return;
        }

        var path = Node != null && Tree.ItemsSource is IEnumerable<ProjectNode> roots ? FindPath(roots, Node) : null;
        if (path == null || path.Count == 0)
        {
            Breadcrumb.Text = Node?.Text ?? "";
            return;
        }

        Breadcrumb.Text = string.Join(" › ", path.Select(n => n.Text));
        for (int i = 0; i < path.Count; i++)
        {
            if (i > 0)
                BreadcrumbTrail.Children.Add(new TextBlock
                {
                    Text = "›", Ink = Palette.TextSoft,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 2, 0)
                });
            var node = path[i];
            var isLast = i == path.Count - 1;
            var seg = new ToolButton
            {
                Icon = i == 0 ? node.Icon : null,
                Content = node.Text,
                Padding = new(6, 3, 6, 3),
                FontWeight = isLast ? FontWeights.SemiBold : FontWeights.Normal,
                Ink = isLast ? Palette.Text : Palette.TextSoft
            };
            seg.Click += (_, _) =>
            {
                ActivatePanel(null);
                SelectNode(n => n == node);
                if (Pages.SelectedItem != TablePage && Pages.SelectedItem != ParametersPage)
                    Pages.SelectedItem = TablePage;
                Tree.Focus();
            };
            BreadcrumbTrail.Children.Add(seg);
        }
    }

    private static List<ProjectNode>? FindPath(IEnumerable<ProjectNode> roots, ProjectNode target)
    {
        foreach (var n in roots)
        {
            if (n == target) return [n];
            if (FindPath(n.Children, target) is { } rest) return [n, .. rest];
        }
        return null;
    }

    // ------------------------------------------------------------ Contextual Toolbar Dropdowns

    /// <summary>What is mostly added where the user is: how the button names it, and what makes it.</summary>
    private (string Things, Action Add)? UsualAdd()
    {
        if (_model is not { } m) return null;
        var c = Here;
        (string, Action) With(string things, Func<ProjectWorkspace, object?, Form?> make) => (things, () => Ask(() => make(m, c.Target)));
        (string, Action) devices = ("Devices", () => _addDevice.Do(c));
        return c.Target switch
        {
            ComObjectInstanceRef => ("Links", () => ShowStep(() => LinkStep(c))),
            Place { Part: Part.Topology } => With("Areas", Forms.Area),
            Area => With("Lines", Forms.Line),
            Place { Part: Part.WithoutLine } or Line or Segment or Device => devices,
            Place { Part: Part.GroupAddresses } => With(m.Project.GroupAddressStyle == GroupAddressStyle.Free ? "Group Ranges" : "Main Groups", Forms.MainGroup),
            GroupRange { Type: GroupRange.GroupRangeType.ThreeLevelMainGroup } => With("Middle Groups", Forms.MiddleGroup),
            GroupRange or GroupAddress => With("Group Addresses", Forms.GroupAddresses),
            Place { Part: Part.Buildings } => With("Buildings", Forms.BuildingPart),
            // A room and a cabinet mostly get devices, what is above them gets parts.
            BuildingPart { Type: BuildingPartType.Building or BuildingPartType.BuildingPart or BuildingPartType.Floor } => With("Building Parts", Forms.BuildingPart),
            BuildingPart => devices,
            BuildingFunction or GroupAddressRef => With("Functions", Forms.Function),
            Place { Part: Part.Trades } or Trade => With("Trades", Forms.Trade),
            _ => null,
        };
    }

    private void AddUsual(object sender, RoutedEventArgs e)
    {
        if (UsualAdd() is { } usual) usual.Add();
        else ShowAddMenu(sender, e);
    }

    private void ShowAddMenu(object sender, RoutedEventArgs e)
    {
        if (_model == null) return;
        var menu = new ContextMenu { PlacementTarget = AddQuick, Placement = PlacementMode.Bottom };
        FillMenu(menu.Items, _adding);
        Check(menu.Items, Here);
        menu.IsOpen = true;
    }

    private void DeleteSelected(object sender, RoutedEventArgs e)
    {
        if (_delete.Can(Here)) Delete(Here);
    }

    /// <summary>The button itself loads what the devices need. Without the bus it asks for the connection first.</summary>
    private void DownloadUsual(object sender, RoutedEventArgs e)
    {
        if (_model == null) return;
        if (!Bus.Info.IsOn) { Word.Text = "Connect to the bus, then download."; AskToConnect(); }
        else if (Bus.Info.ListensOnly) Word.Text = "Listen only is on. Turn it off in the menu Bus, then download.";
        else if (NoBusFor(BusDeed.Load) is { } why) Word.Text = $"{why.TrimEnd('.')}.";
        else if (_download.Can(Here)) _download.Do(Here);
        else Word.Text = "Select devices with an individual address.";
    }

    private void ShowDownloadMenu(object sender, RoutedEventArgs e)
    {
        if (_model == null) return;
        var menu = new ContextMenu { PlacementTarget = DownloadQuick, Placement = PlacementMode.Bottom };
        FillMenu(menu.Items, _loading);
        Check(menu.Items, Here);
        menu.IsOpen = true;
    }

    private void ShowDiagnosticsMenu(object sender, RoutedEventArgs e)
    {
        if (_model == null) return;
        var menu = new ContextMenu { PlacementTarget = (FrameworkElement)sender, Placement = PlacementMode.Bottom };
        static MenuItem Item(string title, Action run, string key = "")
        {
            var i = new MenuItem { Header = title, InputGestureText = key };
            i.Click += (_, _) => run();
            return i;
        }
        menu.Items.Add(Item(DiagnosticsView.GroupMonitor, () => ShowDiagnostics(DiagnosticsView.GroupMonitor), "Ctrl+Shift+M"));
        menu.Items.Add(Item(DiagnosticsView.BusMonitor, () => ShowDiagnostics(DiagnosticsView.BusMonitor), "Ctrl+M"));
        menu.Items.Add(Item(DiagnosticsView.Activity, () => ShowDiagnostics(DiagnosticsView.Activity)));
        menu.Items.Add(Item(DiagnosticsView.Values, () => ShowDiagnostics(DiagnosticsView.Values)));
        menu.Items.Add(new Separator());
        foreach (var page in new[] { DiagnosticsView.DeviceInfo, DiagnosticsView.Programming, DiagnosticsView.Check }) menu.Items.Add(Item(page, () => ShowDiagnostics(page)));
        menu.Items.Add(Item(DiagnosticsView.Scan, () => ShowDiagnostics(DiagnosticsView.Scan)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Open Diagnostics Panel", () => OpenPanel("Diagnostics", SplitSide, _activePanel)));
        menu.Items.Add(Item("Connect to Bus…", AskToConnect));
        menu.IsOpen = true;
    }

    /// <summary>Makes the place where the user works show one section of the project, or all of it: the panel that is used, or else the tree.</summary>
    private void ShowSection(Part? part)
    {
        // An app is no section, and it does not end because of a key for one.
        if (_activePanel is { App: null } panel)
        {
            var kind = part switch { Part.Buildings => "Buildings", Part.GroupAddresses => "Group Addresses", Part.Topology => "Topology", Part.Trades => "Trades", _ => null };
            if (kind != null) SwitchPanelKind(panel, kind);
            return;
        }
        SetTreePart(part);
        if (TablePage.Visibility == Visibility.Visible) ShowTab(TablePage);
    }

    /// <summary>The buttons are for what is chosen now, wherever that is.</summary>
    private void UpdateActions()
    {
        UpdateCheckButton();
        UpdateToolbarActions();
        UpdateSidebarLink();
    }

    private void UpdateToolbarActions()
    {
        if (DeleteQuick == null) return;
        var c = Here;
        DeleteQuick.IsEnabled = _delete.Can(c);
        AddMenu.IsEnabled = CanAdd;
        AddQuick.IsEnabled = AddList.IsEnabled = _model != null && CanAdd && Locked == null;
        // The button tells what it adds here.
        AddQuick.Content = AddQuick.IsEnabled && UsualAdd() is { } usual ? $"Add {usual.Things}" : "Add";
        DownloadQuick.IsEnabled = DownloadList.IsEnabled = c.Devices.Count > 0;
        UndoQuick.IsEnabled = UndoItem.IsEnabled;
        RedoQuick.IsEnabled = RedoItem.IsEnabled;
        if (HistoryUndoBtn != null) HistoryUndoBtn.IsEnabled = UndoItem.IsEnabled;
        if (HistoryRedoBtn != null) HistoryRedoBtn.IsEnabled = RedoItem.IsEnabled;
    }

    // ------------------------------------------------------------ Panel Type Switcher & Search Folders

    /// <summary>Keeps the project tree to one section, or shows all of it.</summary>
    internal void SetTreePart(Part? part)
    {
        if (_treePart == part && (Tree.Items.Filter != null) == (part != null)) return;
        _treePart = part;
        if (Tree.ItemsSource == null) return;
        // Other parts have other search folders.
        FitTree();
        var selected = Node;
        TreeTitle.Text = TitleOf(part);
        PanelSwitchButton.Icon = part switch
        {
            Part.Topology => Icons.Topology,
            Part.Buildings => Icons.Home,
            Part.GroupAddresses => Icons.Groups,
            Part.Trades => Icons.Catalog,
            _ => Icons.Project
        };
        Tree.Items.Filter = part == null ? null : n => n is ProjectNode { Key: SearchFolders } || n is ProjectNode { Key: Place p } && p.Part == part;
        if (part != null && (selected == null || !SelectNode(n => n == selected, reveal: false)))
            SelectNode(n => n.Key is Place p && p.Part == part, reveal: false);
        Frame.RefreshHeader();
    }

    private void SearchFolderPending(object sender, RoutedEventArgs e) => FindProject("", SearchView.NeedsDownload);
    private void SearchFolderReview(object sender, RoutedEventArgs e) => FindProject("", SearchView.NeedsReview);

    // ------------------------------------------------------------ Right Accordion Sidebar

    private void SetSidebarSection(SidebarSection section)
    {
        _sidebar = section;
        static GridLength Fill(bool active) => active ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        PropertiesBody.Visibility = section == SidebarSection.Properties ? Visibility.Visible : Visibility.Collapsed;
        GroupsDrawer.Visibility = section == SidebarSection.Groups ? Visibility.Visible : Visibility.Collapsed;
        FindDrawer.Visibility = section == SidebarSection.Find ? Visibility.Visible : Visibility.Collapsed;
        WorkspacesDrawer.Visibility = section == SidebarSection.Workspaces ? Visibility.Visible : Visibility.Collapsed;
        TodoDrawer.Visibility = section == SidebarSection.Todo ? Visibility.Visible : Visibility.Collapsed;
        OperationsDrawer.Visibility = section == SidebarSection.Operations ? Visibility.Visible : Visibility.Collapsed;
        HistoryDrawer.Visibility = section == SidebarSection.History ? Visibility.Visible : Visibility.Collapsed;

        RowPropBody.Height = Fill(section == SidebarSection.Properties);
        RowGroupsDrawer.Height = Fill(section == SidebarSection.Groups);
        RowFindDrawer.Height = Fill(section == SidebarSection.Find);
        RowWorkspacesDrawer.Height = Fill(section == SidebarSection.Workspaces);
        RowTodoDrawer.Height = Fill(section == SidebarSection.Todo);
        RowOpsDrawer.Height = Fill(section == SidebarSection.Operations);
        RowHistoryDrawer.Height = Fill(section == SidebarSection.History);

        SidebarGroupsBtn.IsOpen = section == SidebarSection.Groups;
        SidebarFindBtn.IsOpen = section == SidebarSection.Find;
        SidebarWorkspacesBtn.IsOpen = section == SidebarSection.Workspaces;
        SidebarTodoBtn.IsOpen = section == SidebarSection.Todo;
        SidebarOpsBtn.IsOpen = section == SidebarSection.Operations;
        SidebarHistoryBtn.IsOpen = section == SidebarSection.History;

        RefreshSidebarDrawers();
    }

    private void ToggleSection(SidebarSection section) =>
        SetSidebarSection(_sidebar == section ? SidebarSection.Properties : section);

    private void EnsureSidebarExpanded(SidebarSection section)
    {
        if (PropertiesPanel.Visibility != Visibility.Visible) ToggleProperties(this, new RoutedEventArgs());
        SetSidebarSection(section);
    }

    private void SelectSidebarProperties(object sender, RoutedEventArgs e) => SetSidebarSection(SidebarSection.Properties);
    private void ToggleSidebarGroups(object sender, RoutedEventArgs e) => ToggleSection(SidebarSection.Groups);
    private void ToggleSidebarFind(object sender, RoutedEventArgs e) => ToggleSection(SidebarSection.Find);
    private void ToggleSidebarWorkspaces(object sender, RoutedEventArgs e) => ToggleSection(SidebarSection.Workspaces);
    private void ToggleSidebarTodo(object sender, RoutedEventArgs e) => ToggleSection(SidebarSection.Todo);
    private void ToggleSidebarOperations(object sender, RoutedEventArgs e) => ToggleSection(SidebarSection.Operations);
    private void ToggleSidebarHistory(object sender, RoutedEventArgs e) => ToggleSection(SidebarSection.History);

    private void ExpandSidebarProperties(object sender, RoutedEventArgs e) => EnsureSidebarExpanded(SidebarSection.Properties);
    private void ExpandSidebarGroups(object sender, RoutedEventArgs e) => EnsureSidebarExpanded(SidebarSection.Groups);
    private void ExpandSidebarFind(object sender, RoutedEventArgs e) { EnsureSidebarExpanded(SidebarSection.Find); SidebarFindBox.Focus(); }
    private void ExpandSidebarWorkspaces(object sender, RoutedEventArgs e) => EnsureSidebarExpanded(SidebarSection.Workspaces);
    private void ExpandSidebarTodo(object sender, RoutedEventArgs e) => EnsureSidebarExpanded(SidebarSection.Todo);
    private void ExpandSidebarOperations(object sender, RoutedEventArgs e) => EnsureSidebarExpanded(SidebarSection.Operations);
    private void ExpandSidebarHistory(object sender, RoutedEventArgs e) => EnsureSidebarExpanded(SidebarSection.History);

    private void PropTabChosen(object sender, SelectionChangedEventArgs e)
    {
        var tab = PropTabs.SelectedItem == PropCommentsTab ? PropTab.Comments : PropTabs.SelectedItem == PropInfoTab ? PropTab.Info : PropTab.Settings;
        if (e.OriginalSource != PropTabs || tab == _propTab) return;
        _propTab = tab;
        ApplyProperties(_inspected);
    }

    private void ApplyProperties(IReadOnlyList<DomObject> all)
    {
        // What is being written there is for what they have shown until now.
        if (!all.SequenceEqual(_inspected) && _inspected.All(o => o.IsInProject()) && FocusManager.GetFocusedElement(Frame) is TextBox box && PropertiesBody.IsAncestorOf(box)) TakeText(box);
        _inspected = all;
        if (ChosenTelegram is { } telegram) { ShowTelegram(telegram); return; }
        PropertiesTitle.Text = Fields.Title(all);
        var lines = _propTab switch
        {
            PropTab.Comments => Fields.CommentLines(all),
            PropTab.Info => Fields.InfoLines(all),
            _ => Fields.Lines(all)
        };
        // The sidebar is narrow, so a value gets the whole width under its label.
        foreach (var line in lines) line.IsStacked = true;
        FormLine.Fit(_properties, lines);
    }

    private void RefreshSidebarDrawers()
    {
        if (_model == null) { SidebarGroups.Show(null); SidebarTodo.Show(null); return; }
        if (_sidebar == SidebarSection.Groups) { SidebarGroups.Show(_model); UpdateSidebarLink(); }
        if (_sidebar == SidebarSection.Todo) SidebarTodo.Show(_model);
        if (_sidebar == SidebarSection.Operations) SidebarOperations.Show(Jobs);
        if (_sidebar == SidebarSection.History)
        {
            var h = _model.File.History;
            // The step that Undo or Redo takes next comes first in its part.
            var entries = h.Undoable.Reverse().Take(25).Select(e => "✓ " + e.Description)
                .Concat(h.Redoable.Reverse().Take(10).Select(e => "↷ " + e.Description)).ToArray();
            SidebarHistoryList.ItemsSource = entries.Length == 0 ? new[] { "No changes" } : entries;
        }
    }

    /// <summary>The group addresses that are chosen beside the tables, or that were copied.</summary>
    private IReadOnlyList<GroupAddress> GroupsAtHand => _sidebar == SidebarSection.Groups && SidebarGroups.Selected is { Count: > 0 } chosen ? chosen
        : _clip is { } c && c.Objects.All(o => o is GroupAddress) ? [.. c.Objects.Cast<GroupAddress>()] : [];

    private void LinkInOrder(Chosen c) => Try(() =>
    {
        var groups = GroupsAtHand;
        Workbench.LinkInOrder([.. c.Things.Cast<ComObjectInstanceRef>()], groups);
        Word.Text = $"Linked {groups.Count} in order";
    });

    private void LinkSidebarInOrder(object sender, RoutedEventArgs e) { if (_linkInOrder.Can(Here)) LinkInOrder(Here); }
    private void UpdateSidebarLink() => SidebarLinkBtn.IsEnabled = _linkInOrder.Can(Here);

    private void SidebarFindKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        SidebarFindRun(sender, e);
    }

    private void SidebarFindRun(object sender, RoutedEventArgs e) => FindProject(SidebarFindBox.Text);

    private void WorkspacePresetDefault(object sender, RoutedEventArgs e) { if (_model != null) ResetPanels(); }
    private void WorkspacePresetGroups(object sender, RoutedEventArgs e) { if (_model != null) ArrangePanels(false); }
    private void WorkspacePresetDiagnostics(object sender, RoutedEventArgs e) { if (_model != null) ArrangePanels(true); }
    private void WorkspaceSaveClick(object sender, RoutedEventArgs e) { if (_model != null) SaveLayout(); }
    private void WorkspaceRestoreClick(object sender, RoutedEventArgs e) { if (_model != null) LoadLayout(); }
}
