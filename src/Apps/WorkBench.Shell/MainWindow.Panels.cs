using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

public sealed partial class ProjectView
{
    internal class WorkPanel(string kind, FrameworkElement body)
    {
        internal string Kind { get; } = kind;
        /// <summary>What stands in its heading and on its tab.</summary>
        internal string Title => App?.Package.Name ?? Agent?.Title ?? Kind;
        /// <summary>The app in it, if it is the panel of one.</summary>
        internal AppPage? App;
        /// <summary>The same when an agent works in the app.</summary>
        internal AgentPanel? Agent;
        /// <summary>It goes on when the view is laid out anew, and it is not opened again with the project.</summary>
        internal bool IsOfApp => App != null || Agent != null;
        /// <summary>Where the keys were in it.</summary>
        internal IInputElement? LastFocus;
        internal virtual FrameworkElement Body => body;
        /// <summary>It is in the window, or has a window of its own.</summary>
        internal bool IsOpen => Body.Parent != null;
        internal bool IsDocked => IsOpen && Floating == null;
        internal PanelWindow? Floating;
        /// <summary>The quick menu in the window of its own.</summary>
        internal QuickMenu? Quick => Floating?.Quick;
        /// <summary>Its heading, with its name and its buttons. In a window of its own it is the title of that.</summary>
        internal virtual Band Head { get; set; } = null!;
        internal FrameworkElement Grip = null!;
        /// <summary>The button in the heading that has its title.</summary>
        internal ToolButton? Switcher;
        internal bool Moving;
        internal ProjectPane? Project;
        internal PanelState? PendingState;
        internal DiagnosticsView? Diagnostics;
        internal BusView? Monitor => Diagnostics?.Monitor;
        internal CommissioningCenter? Scan;
        internal GroupEditor? Editor;
        internal LiveDiagnostics? Live;
        /// <summary>What needs the bus in it just now, null when nothing does.</summary>
        internal string? Busy => Diagnostics?.Busy ?? (Scan is { IsBusy: true } || Live is { IsBusy: true } ? Kind : null);
        internal TracingView? Tracing;
        internal CatalogView? Catalog;
        internal SearchView? Search;
        internal JobsView? Jobs;
        internal MessagesView? Messages;
        internal SessionView? Session;
        /// <summary>Where one types to find something in it. The keys go there first.</summary>
        internal TextBox? Find => Catalog?.Search ?? Search?.Query;
    }

    /// <summary>The panel with the tree and the pages of the project. There is one editor for all views, and it stands in the one that is shown.</summary>
    private sealed class MainPanel(WorkPage page) : WorkPanel(ProjectKind, page.Slot)
    {
        internal override FrameworkElement Body => page.IsCurrent ? page.View.Primary : base.Body;
        internal override Band Head => page.View.ProjectHead;
    }

    internal const string ProjectKind = "Project";
    private const string AppKind = "App";
    /// <summary>What an empty layout has in the file.</summary>
    internal const string NoKind = "Empty";
    private const string CatalogKind = "Catalog", SearchKind = "Project Search", JobsKind = "Pending Operations", MessagesKind = "Messages", SessionKind = "Session";
    /// <summary>The kinds of the other panels.</summary>
    private static readonly string[] Kinds = ["Group Addresses", "Topology", "Buildings", "Trades", CatalogKind, SearchKind, "Diagnostics", "Line Scan", "Group Editor", "Group Values", JobsKind, "Project Tracing", SessionKind, MessagesKind];
    /// <summary>A second panel of this kind would show the same, so the menus go to the one that is open.</summary>
    private static bool IsOneEnough(string kind) => kind is CatalogKind or SearchKind or JobsKind or MessagesKind or SessionKind or "Project Tracing";
    private List<WorkPanel> _panels => _work[_workIndex].Panels;
    /// <summary>The panels besides that of the project.</summary>
    internal IReadOnlyList<WorkPanel> WorkPanels => _panels;
    internal WorkPanel ProjectPanel => _work[_workIndex].Main;
    /// <summary>The panel that is used. Null: that of the project, or none when that is closed.</summary>
    private WorkPanel? _activePanel;
    /// <summary>It stands beside the project, and there is nothing of the project to choose in it.</summary>
    private static bool IsBeside(WorkPanel panel) => panel.Kind is CatalogKind or JobsKind or MessagesKind or SessionKind;
    /// <summary>
    /// The commands are for what is chosen in the panel of the project. The user works there, or did before going to the catalog,
    /// for example, and still sees it.
    /// </summary>
    private bool OnProject => ProjectPanel.IsOpen && (_activePanel == null || LastTree == null && IsBeside(_activePanel) && Primary.IsVisible);
    /// <summary>Something new can be added to what is chosen: in the panel of the project, or in one with a tree of its own.</summary>
    private bool CanAdd => OnProject || _activePanel?.Project != null;
    /// <summary>The panel that is used, that of the project too.</summary>
    private WorkPanel? ActivePanel => _activePanel ?? (ProjectPanel.IsOpen ? ProjectPanel : null);
    private bool _restoring;
    private string LayoutFile => Path.Combine(_settings.Folder, "workspace.json");

    private string? ProjectLayout => Known is { } known ? LayoutOf(_settings.Folder, known) : null;

    /// <summary>The file with the views of a project.</summary>
    /// <param name="settings">The folder with the settings.</param>
    /// <param name="known">What the project is known by, see <see cref="Known"/>.</param>
    internal static string LayoutOf(string settings, string known)
    {
        if (OperatingSystem.IsWindows()) known = known.ToUpperInvariant();
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(known));
        return Path.Combine(settings, "workspaces", Convert.ToHexString(hash) + ".json");
    }

    private void BeginPanels()
    {
        Primary.PreviewMouseDown += (_, _) => ActivatePanel(null);
        Primary.GotKeyboardFocus += (_, e) => TakeKeys(null, Primary, e);
        // In a window of its own it still finds its parts by their names.
        NameScope.SetNameScope(Primary, NameScope.GetNameScope(this));
        ProjectControls.Children.Add(HeadButton(Icons.Detach, () => FloatOrDock(ProjectPanel), "Float or dock (Ctrl+Shift+Enter)"));
        ProjectControls.Children.Add(HeadButton(Icons.Close, () => RemovePanel(ProjectPanel), "Close panel (Ctrl+Shift+F4)"));
        EnableDockDrag(() => ProjectPanel, ProjectGrip);
        EnableDockDrag(() => ProjectPanel, ProjectRest);
        DragBy(PanelSwitchButton, () => ProjectPanel);
        void Say(string text) => Word.Text = text;
        Dragging.Attach(Table, this, () => _model, Say);
        Dragging.Attach(Tree, this, () => _model, Say, () => Nodes);
        Dragging.Attach(SidebarGroups.List, this, () => _model, Say);
        SidebarGroups.Visited = VisitFromPanel;
        SidebarGroups.Changed = UpdateSidebarLink;
    }

    private void ActivatePanel(WorkPanel? panel)
    {
        // The window of a panel can still tell that it is used while it closes.
        if (_activePanel == panel || panel != null && !_panels.Contains(panel)) return;
        // The properties show another thing in a moment. What is being written there is for the one that they show now.
        if (_model != null && !_restoring) EndEdit();
        _activePanel = panel;
        if (panel == null || panel.Project != null) _lastTree = panel;
        if (IsWorkedIn(panel)) _workedIn = panel;
        PanelActivated();
    }

    /// <summary>The panel that the user has worked in last, and has not only looked at. Null: that of the project.</summary>
    private WorkPanel? _workedIn;
    /// <summary>
    /// The user works in the panels of the main window, and wherever something of the project can be chosen. A monitor or an app in a window of its own is
    /// only looked at: the buttons at the top are not for it.
    /// </summary>
    private bool IsWorkedIn(WorkPanel? panel) => panel == null || panel.Project != null || panel.Search != null || WindowOf(panel) == Frame;

    /// <summary>
    /// The keyboard has come into a panel, and mostly the user has gone there. But a button at the top, a menu and a dialog only give it back to
    /// where it was in the main window. What is chosen in the panel that was used last is still meant then: the path at the top and the
    /// properties are for that one, and so is the button that is pressed.
    /// </summary>
    private void TakeKeys(WorkPanel? panel, UIElement body, KeyboardFocusChangedEventArgs e)
    {
        // Whoever comes to the window of a panel comes to that panel.
        if (ActivePanel is not { } used || Window.GetWindow(body) != Frame) { ActivatePanel(panel); return; }
        if (e.OldFocus is MenuItem or MenuBase || Around<QuickMenu>(e.OldFocus) != null || ComponentDispatcher.IsThreadModal) return;
        var before = e.OldFocus as DependencyObject;
        var from = before == null ? null : PresentationSource.FromDependencyObject(before)?.RootVisual;
        if (from == Frame)
        {
            // Within the panel the keyboard only follows something that moves there, and the window itself can have it for a moment. The mouse and the
            // keys of the user tell it before that.
            var old = PanelAround(before);
            if (old == null ? before != Frame && InputManager.Current.MostRecentInputDevice is KeyboardDevice : old.Body != body) ActivatePanel(panel);
            return;
        }
        // The panel that is used can stand in this window too. It is still the one, as before the user has looked at something else.
        if (WindowOf(used) == Frame) return;
        GoBack(panel);
        // Nobody has come when the line that had the keyboard is no longer there, or when a list or a window has closed.
        if (WindowOf(ActivePanel!) != Frame && (before == null || from != null)) Arrive(panel, body);
    }

    /// <summary>The keyboard has come to something in the main window. That can be beside the panels too, such as a field of the properties.</summary>
    internal void TakeKeys(object? at)
    {
        if (!IsWorkedIn(_activePanel) && PanelAround(at as DependencyObject) == null) GoBack(_activePanel);
    }

    /// <summary>After a look at something in another window the user is where they were before that, and so are the buttons, if it is still seen.</summary>
    /// <param name="orElse">The panel that is used when it is not.</param>
    private void GoBack(WorkPanel? orElse) => ActivatePanel(new[] { _workedIn, LastTree }.FirstOrDefault(p => IsWorkedIn(p) && (p ?? ProjectPanel).Body.IsVisible, orElse));

    /// <summary>The panel that something is in. Null: it stands beside the panels.</summary>
    private WorkPanel? PanelAround(DependencyObject? what)
    {
        for (; what != null; what = what is Visual ? VisualTreeHelper.GetParent(what) : LogicalTreeHelper.GetParent(what))
            if (AllPanels.FirstOrDefault(p => p.Body == what) is { } panel) return panel;
        return null;
    }

    private DispatcherTimer? _arriving;
    /// <summary>In this time after a window has come to the front the press of the same click comes, also on a busy computer.</summary>
    internal static TimeSpan PressTime { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The user has come to the main window from another one, and it is not clear yet what for. A click on a button brings the window to the front
    /// first, and the press comes right after that. The button is for the panel that they come from. Without a press, as after a click
    /// on the title, they go on in the panel that has the keyboard here.
    /// </summary>
    private void Arrive(WorkPanel? panel, UIElement body)
    {
        EndArrival();
        var windows = Frame.OwnedWindows.Count;
        _arriving = new(DispatcherPriority.Background) { Interval = PressTime };
        _arriving.Tick += (_, _) =>
        {
            EndArrival();
            // When a window of the program closes, the main window comes to the front by itself.
            if (body.IsKeyboardFocusWithin && Frame.OwnedWindows.Count >= windows) ActivatePanel(panel);
        };
        _arriving.Start();
    }

    /// <summary>Something is pressed in the main window. That tells where the user is.</summary>
    internal void EndArrival()
    {
        _arriving?.Stop();
        _arriving = null;
    }

    /// <summary>
    /// A key is for the panel that has the keyboard, and that is not always the one that was used last. When that one has a window of its own,
    /// the path at the top has told another thing until now. So a key that would change, load or close something only goes to the panel.
    /// </summary>
    /// <returns>True when the key has done its work with that.</returns>
    internal bool TakeKey(KeyEventArgs e)
    {
        var (key, modifiers) = (e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        // While it is held it comes again and again.
        if (e.IsRepeat && key == _takenKey) return e.Handled = true;
        _takenKey = null;
        if (IsForNoPanel(key, modifiers) || AllPanels.FirstOrDefault(p => p.Body.IsKeyboardFocusWithin) is not { } panel) return false;
        if (ActivePanel is { } used && WindowOf(used) == WindowOf(panel))
        {
            // The last click was in that one, and has left the keyboard where it was: a click on the heading of a column does. Commands are for
            // there, unless an app has the keyboard. It has keys of its own.
            if (!panel.IsOfApp && (key is Key.F4 or Key.F6 or Key.F8 || (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0 || ActWith(key, modifiers) != null)) return false;
            ActivatePanel(panel == ProjectPanel ? null : panel);
            return false;
        }
        // These are for the whole project, or for the properties. But an app can have them for itself.
        if (!panel.IsOfApp && (modifiers.HasFlag(ModifierKeys.Control) && key is Key.S or Key.Z or Key.Y or Key.N or Key.O or Key.P || modifiers == ModifierKeys.None && key is Key.F4 or Key.F8)) return false;
        var act = ActOf(key, modifiers);
        ActivatePanel(panel == ProjectPanel ? null : panel);
        e.Handled = act != null && (act.Changes || _loading.Contains(act)) || panel == ProjectPanel && (key, modifiers) == (Key.A, ModifierKeys.Control | ModifierKeys.Shift)
            || !panel.IsOfApp && (key, modifiers) is (Key.W or Key.F4, ModifierKeys.Control) or (Key.F4, ModifierKeys.Control | ModifierKeys.Shift);
        if (e.Handled) _takenKey = key;
        return e.Handled;
    }

    /// <summary>The key that has only gone to a panel.</summary>
    private Key? _takenKey;

    /// <summary>
    /// Nobody goes to a panel with these: keys that are held with others, locks, those for sound and the like, and Esc. Those that open the menu do
    /// not go to one either. The menu is for the panel that the path at the top tells, as after a click.
    /// </summary>
    private static bool IsForNoPanel(Key key, ModifierKeys modifiers) => (key, modifiers) is (Key.F10, ModifierKeys.None) or ( >= Key.A and <= Key.Z, ModifierKeys.Alt) || key is >= Key.LeftShift and <= Key.RightAlt or Key.LWin or Key.RWin or Key.Capital or Key.NumLock or Key.Scroll or Key.Snapshot or Key.Pause or Key.Sleep or Key.Escape
        or >= Key.BrowserBack and <= Key.LaunchApplication2;

    private void PanelActivated()
    {
        var panel = _activePanel;
        ShowSite();
        UpdateActions();
        if (_model == null || _restoring) return;
        ActivateApp();
        UpdateBreadcrumbs();
        Frame.RefreshHeader();
        if (panel == null) ShowSelection();
        else
        {
            ApplyProperties(ToInspect);
            TellCatalogs();
            TellOthers();
        }
    }

    /// <summary>Another row or line is chosen in the panel with a tree that was used last, or the one that was chosen is gone.</summary>
    private void PanelChoiceChanged()
    {
        if (_model != null && !_restoring)
        {
            // Its table is also filled again after each change in the project, and that is no other choice.
            var now = ToInspect;
            if (!now.SequenceEqual(_inspected)) ApplyProperties(now);
            TellCatalogs();
            TellOthers();
        }
        UpdateActions();
    }

    private void ReturnToSelection(object sender, RoutedEventArgs e)
    {
        if (_model == null) return;
        if (_activePanel == null) ShowTab(TablePage);
        FocusPanel(_activePanel);
    }

    private void VisitFromPanel(DomObject item)
    {
        GoToProject();
        GoTo(item);
    }
    private void GoToProject()
    {
        ShowTab(TablePage);
        ActivatePanel(null);
    }

    /// <summary>A small button in the head of a panel.</summary>
    internal static ToolButton HeadButton(ImageSource icon, Action run, string tip)
    {
        var b = new ToolButton { Icon = icon, Padding = new(6, 3, 6, 3), ToolTip = tip };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => run();
        return b;
    }

    private FrameworkElement ContentOf(WorkPanel panel)
    {
        var kind = panel.Kind;
        if (kind == "Diagnostics")
        {
            var d = panel.Diagnostics = new();
            Equip(d);
            d.Monitors = Monitors;
            return d;
        }
        if (kind == "Group Editor")
        {
            panel.Editor = new() { Visit = VisitFromPanel, Watch = WatchGroup, CopyRoom = room => CopyWide([room]) };
            panel.Editor.Bind(_model!, _site!, Target);
            return panel.Editor;
        }
        if (kind == "Group Values") return panel.Live = MakeValues()!;
        if (kind == "Line Scan") return panel.Scan = MakeScanner();
        if (kind == "Project Tracing") return panel.Tracing = new(_model!.File);
        if (kind == CatalogKind)
        {
            Equip(panel.Catalog = new());
            return panel.Catalog;
        }
        if (kind == SearchKind) return panel.Search = MakeSearch();
        if (kind == MessagesKind) return panel.Messages = new() { Lines = _messages };
        if (kind == SessionKind) return panel.Session = MakeSessionView();
        if (kind == JobsKind)
        {
            (panel.Jobs = new() { Open = ShowAnswer }).Show(Jobs);
            return panel.Jobs;
        }
        var part = kind switch { "Topology" => Part.Topology, "Buildings" => Part.Buildings, "Trades" => Part.Trades, _ => Part.GroupAddresses };
        var project = panel.Project = new ProjectPane(Tree, _model!, part, kind, LiveTool,
            VisitFromPanel, message => Word.Text = message, this)
        {
            ChoiceChanged = () => { if (LastTree == panel) PanelChoiceChanged(); },
        };
        project.Options.Click += (_, _) => ShowPanelHeaderMenu(project.Options, panel);
        return project;
    }

    private WorkPanel CreatePanel(string kind)
    {
        var body = new Sheet { Focusable = true };
        var panel = new WorkPanel(kind, body);
        return Furnish(panel, body, ContentOf(panel));
    }

    private WorkPanel CreatePanel(AppPage app)
    {
        var body = new Sheet { Focusable = true };
        var panel = app.Panel = new WorkPanel(AppKind, body) { App = app };
        body.GotKeyboardFocus += (_, e) => panel.LastFocus = e.NewFocus;
        return Furnish(panel, body, app.Content);
    }

    /// <summary>Gives a panel its heading and what is under it.</summary>
    private WorkPanel Furnish(WorkPanel panel, Sheet body, FrameworkElement content)
    {
        var bar = new DockPanel();
        var head = panel.Head = panel.Project?.Head ?? new() { Kind = BandKind.Head, MinHeight = Looks.Grow(26), Child = bar };
        DockPanel.SetDock(head, Dock.Top);
        var close = HeadButton(Icons.Close, () => RemovePanel(panel), "Close panel");
        var detach = HeadButton(Icons.Detach, () => FloatOrDock(panel), "Float or dock (Ctrl+Shift+Enter)");
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(detach, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(detach);
        if (panel.App is { } app)
        {
            DockPanel.SetDock(app.HeadButtons, Dock.Right);
            bar.Children.Add(app.HeadButtons);
        }
        if (panel.Project == null)
        {
            var switcher = new ToolButton
            {
                HasList = true,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new(8, 2, 8, 2),
                ToolTip = "Switch panel type or move panel",
                Icon = IconOf(panel),
                Content = panel.Title,
                FontWeight = FontWeights.SemiBold
            };
            panel.Switcher = switcher;
            switcher.Click += (_, _) => ShowPanelHeaderMenu(switcher, panel);
            DockPanel.SetDock(switcher, Dock.Left);
            bar.Children.Add(switcher);
            DragBy(switcher, () => panel);
            var grip = new Grid { Background = Brushes.Transparent };
            bar.Children.Add(grip);
            panel.Grip = grip;
            EnableDockDrag(() => panel, grip);
            body.Children.Add(head);
        }
        else
        {
            // The two halves of it are sheets of their own.
            body.IsBare = true;
            bar.Children.Clear();
            panel.Project.Controls.Children.Add(detach);
            panel.Project.Controls.Children.Add(close);
            panel.Grip = panel.Project.Grip;
            DragBy(panel.Project.Options, () => panel);
            EnableDockDrag(() => panel, panel.Project.Grip);
            EnableDockDrag(() => panel, panel.Project.Rest);
        }
        body.Children.Add(content);
        body.PreviewMouseDown += (_, _) => ActivatePanel(panel);
        body.GotKeyboardFocus += (_, e) => TakeKeys(panel, body, e);
        _panels.Add(panel);
        return panel;
    }

    /// <summary>A panel has another title now.</summary>
    private void TellTitle(WorkPanel panel)
    {
        panel.Switcher?.Content = panel.Title;
        if (panel.Body.Parent is PageTab tab) tab.Header = panel.Title;
        UpdateBreadcrumbs();
        PanelsChanged();
    }

    internal WorkPanel OpenPanel(string kind, Dock side, WorkPanel? relative = null)
    {
        if (_model == null || _site == null || !Kinds.Contains(kind)) throw new InvalidOperationException("Open a project first.");
        var panel = CreatePanel(kind);
        PutIn(panel, side, relative);
        if (!_restoring) FocusPanel(panel);
        return panel;
    }

    /// <summary>Splits the window for a new panel, where there is room for it.</summary>
    internal WorkPanel OpenPanel(string kind)
    {
        if (_model == null || _site == null || !Kinds.Contains(kind)) throw new InvalidOperationException("Open a project first.");
        SetOverview(false);
        var panel = CreatePanel(kind);
        PutWhereRoom(panel);
        FocusPanel(panel);
        return panel;
    }

    /// <summary>What a menu does with a kind of panel.</summary>
    private void Show(string kind)
    {
        if (IsOneEnough(kind)) ShowTool(kind);
        else OpenPanel(kind);
    }

    /// <summary>The least that each half has to have when a panel is split.</summary>
    private static readonly Size Room = new(420, 220);
    /// <summary>The same when the window has only one panel yet. Below this it is a small terminal, and half of that is of no use.</summary>
    private static readonly Size LeastRoom = new(240, 150);

    /// <summary>
    /// Gives a new panel the half of the one that is used. When that is too small for two, the panel with the most room is split,
    /// and also to the side that is not the usual one. When there is no room anywhere, it becomes a tab beside the one that is used.
    /// </summary>
    private void PutWhereRoom(WorkPanel panel)
    {
        DockRoot.UpdateLayout();
        static FrameworkElement Place(WorkPanel p) => PanelDock.Group(p.Body) ?? p.Body;
        var seen = _panels.Prepend(ProjectPanel).Where(p => p != panel && p.IsDocked && p.Body.IsVisible).ToList();
        var used = ActivePanel is { } active && seen.Contains(active) ? active : seen.FirstOrDefault();
        bool Fits(WorkPanel p, Dock side)
        {
            var (place, least) = (Place(p), Place(p).Parent == DockRoot && side == SplitSide ? LeastRoom : Room);
            return side is Dock.Top or Dock.Bottom ? place.ActualHeight >= 2 * least.Height * Looks.Scale : place.ActualWidth >= 2 * least.Width * Looks.Scale;
        }
        if (used == null) { PutIn(panel, SplitSide); return; }
        var other = SplitSide == Dock.Top ? Dock.Right : Dock.Top;
        foreach (var beside in new[] { used, seen.MaxBy(p => Place(p).ActualWidth * Place(p).ActualHeight)! })
            foreach (var side in new[] { SplitSide, other })
                if (Fits(beside, side)) { PutIn(panel, side, beside); return; }
        JoinPanel(used.Body, panel);
        PanelsChanged();
    }

    /// <summary>The same for one that the user has not asked for just now. They go on with what they do: no tab changes in front of them, and the keys stay where they are.</summary>
    private void PutQuietly(WorkPanel panel)
    {
        var chosen = _panels.Prepend(ProjectPanel).Where(p => p != panel && p.IsDocked && p.Body.IsVisible).Select(p => p.Body).ToList();
        Quietly(() =>
        {
            PutWhereRoom(panel);
            foreach (var body in chosen) PanelDock.Select(body);
        });
    }

    /// <summary>Does something by which another tab can come to the front, and nobody goes to its panel with that.</summary>
    private void Quietly(Action work)
    {
        _isQuiet = true;
        try { work(); }
        finally { _isQuiet = false; }
    }
    private bool _isQuiet;

    /// <summary>Puts a panel that is nowhere to a side of another one: of that of the project, or else of all that are docked.</summary>
    private void PutIn(WorkPanel panel, Dock side, WorkPanel? beside = null)
    {
        var target = beside is { IsDocked: true } ? beside.Body : panel != ProjectPanel && ProjectPanel.IsDocked ? Primary : DockRoot.Children.Count > 0 ? (FrameworkElement)DockRoot.Children[0] : null;
        if (target == null) DockRoot.Children.Add(panel.Body);
        else
        {
            // The tree and the table may get lower for it. What is chosen in them stays in sight.
            var chosen = Primary.IsVisible ? ChosenItem(Tree) : null;
            PanelDock.Split(target, panel.Body, side);
            if (!_restoring)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    chosen?.BringIntoView();
                    if (_isTableUsed && Table.SelectedItem is { } row) Table.ScrollIntoView(row);
                });
        }
        PanelsChanged();
    }

    /// <summary>The item of the chosen line. Null when that is far out of sight: such lines have none.</summary>
    private static TreeViewItem? ChosenItem(DependencyObject at)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var c = VisualTreeHelper.GetChild(at, i);
            if (c is TreeViewItem { IsSelected: true } item) return item;
            if (ChosenItem(c) is { } below) return below;
        }
        return null;
    }

    /// <summary>When no panel is left in the window, it says how to open one.</summary>
    private void PanelsChanged()
    {
        NoPanels.Visibility = _model != null && DockRoot.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // The tab of the view tells what is open in it.
        if (_model != null && !_restoring) Frame.RefreshHeader();
    }

    private void OpenKind(object sender, RoutedEventArgs e)
    {
        if (_model == null) return;
        var kind = (string)((Button)sender).Content;
        if (kind == ProjectKind) FocusPanel(null);
        else Show(kind);
    }

    /// <summary>The apps, for the page that is there when no panel is open.</summary>
    private void ShowApps(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        FillApps(menu.Items, null);
        menu.IsOpen = true;
    }

    /// <summary>Opens the panel of the project again, when it is closed.</summary>
    private void OpenProjectPanel()
    {
        if (ProjectPanel.IsOpen) return;
        PutIn(ProjectPanel, Dock.Bottom);
        // No panel was used until now, and that looks the same as this one.
        if (_activePanel == null) PanelActivated();
    }

    /// <summary>Shows a page of the panel of the project. What a command shows is to be seen, so the panel comes back for it.</summary>
    private void ShowTab(TabItem page)
    {
        if (_model != null && !_restoring && !Primary.IsVisible)
        {
            if (!ProjectPanel.IsOpen)
            {
                OpenProjectPanel();
                ActivatePanel(null);
            }
            PanelDock.Select(Primary);
        }
        Pages.SelectedItem = page;
        if (!_restoring) ProjectPanel.Floating?.Activate();
    }

    /// <summary>Goes to a panel that is there, when the one that was used is not.</summary>
    private void FocusNext()
    {
        // What is seen stays as it is: a tab that is chosen, for example.
        var next = Primary.IsVisible ? ProjectPanel : _panels.FirstOrDefault(p => p.Body.IsVisible) ?? (ProjectPanel.IsOpen ? ProjectPanel : _panels.FirstOrDefault());
        if (next != null) FocusPanel(next);
        else
        {
            _activePanel = null;
            PanelActivated();
            NoPanelProject.Focus();
        }
    }

    private Window WindowOf(WorkPanel panel) => panel.Floating is { } own ? own : Frame;

    internal void FocusPanel(WorkPanel? panel)
    {
        if (panel == ProjectPanel) panel = null;
        SetOverview(false);
        if (panel == null) OpenProjectPanel();
        PanelDock.Select(panel == null ? Primary : panel.Body);
        ActivatePanel(panel);
        if (panel == null)
        {
            WindowOf(ProjectPanel).Activate();
            if (Tree.IsVisible) Tree.Focus();
            else Pages.Focus();
            return;
        }
        WindowOf(panel).Activate();
        // What is in a new panel cannot have the keys before it has its place.
        panel.Body.UpdateLayout();
        // An app goes on where it was left.
        if (panel.LastFocus is UIElement { IsVisible: true } last && panel.Body.IsAncestorOf(last)) last.Focus();
        else panel.Body.Focus();
        if (panel.Project != null) panel.Project.Outline.Focus();
        if (panel.Find is { } find)
        {
            find.Focus();
            find.SelectAll();
        }
    }

    private void PopOut(WorkPanel panel, WindowPlacement? position = null, bool takesKeys = true)
    {
        TakeOut(panel);
        var isProject = panel == ProjectPanel;
        var window = panel.Floating = new() { Owner = Frame, ShowActivated = takesKeys };
        Dress(window);
        // The editor of the project uses all of them, and an app has always had them around it.
        if (isProject || panel.App != null) window.Resources.MergedDictionaries.Add(Resources);
        position?.Apply(window);
        window.Take(panel.Body, panel.Head);
        NameWindows();
        PanelsChanged();
        window.Activated += (_, _) =>
        {
            ActivatePanel(isProject ? null : panel);
            ComeToFront(window);
        };
        void Press(KeyEventArgs e)
        {
            if (MainWindow.IsForQuick(panel.Quick, e) || Frame.ProjectKey(e)) return;
            if (isProject) Shortcut(window, e);
            else PanelKey(e);
        }
        window.PreviewKeyDown += (_, e) => { if (!TakeKey(e) && !IsAppFirst) Press(e); };
        window.KeyDown += (_, e) => { if (IsAppFirst) Press(e); };
        window.Closed += (_, _) =>
        {
            window.Release();
            panel.Floating = null;
            if (panel.Moving || _restoring || _model == null || !isProject && !_panels.Contains(panel)) return;
            PutIn(panel, isProject ? Dock.Bottom : Dock.Top);
            // Whoever closes the window goes on in the panel.
            FocusPanel(panel);
        };
        // The close button on a background project can select its next view, and an app of an agent may stand in a view that is not shown.
        if (Frame.Current == this && !_work.Any(w => !w.IsCurrent && w.Panels.Contains(panel))) window.Show();
    }

    /// <summary>The windows of panels tell what is in them, and the project and the view that they belong to.</summary>
    internal void NameWindows()
    {
        foreach (var page in _work)
            foreach (var panel in page.AllPanels)
            {
                if (panel.Floating is not { } window) continue;
                var title = panel == page.Main ? TitleOf(page.IsCurrent ? _treePart : page.State?.Section) : panel.Title;
                window.Title = $"{title}  —  {NameOf(page)}";
            }
    }

    /// <summary>Gives a window of its own the looks of this one.</summary>
    private void Dress(Window window) => window.Resources["TreeRow"] = Resources["TreeRow"];

    internal void FloatOrDock(WorkPanel panel)
    {
        if (panel.Floating != null) panel.Floating.Close();
        else if (panel != ProjectPanel || EndEdit()) PopOut(panel);
        FocusPanel(panel);
    }

    /// <summary>
    /// Takes what is being written in a field or in the table, as leaving it does. A key such as Ctrl+S does not leave it, and neither
    /// does a menu or another window. It is false when the text was refused. The reason is shown then, and what was wanted next waits.
    /// </summary>
    /// <param name="but">The window that the user is in. What is written there is not finished yet.</param>
    internal bool EndEdit(Window? but = null)
    {
        var isTaken = true;
        void Note(string why) => isTaken = false;
        Row.Refused += Note;
        try
        {
            var windows = AllPanels.Select(WindowOf).Append(Frame).Distinct().Where(w => w != but);
            foreach (var box in windows.Select(FocusManager.GetFocusedElement).Append(but == null ? Keyboard.FocusedElement : null).OfType<TextBox>().Distinct())
            {
                if (!Table.IsAncestorOf(box) && TakeText(box) && box.DataContext is ValueLine { Error: not null }) isTaken = false;
            }
            if (but != null && Window.GetWindow(Table) == but) return isTaken;
            return Table.CommitEdit(DataGridEditingUnit.Cell, true) && Table.CommitEdit(DataGridEditingUnit.Row, true) && isTaken;
        }
        finally { Row.Refused -= Note; }
    }

    /// <summary>Takes what is typed in a field, as leaving it does.</summary>
    /// <returns>False when nothing new is there.</returns>
    private static bool TakeText(TextBox box)
    {
        if (box.GetBindingExpression(TextBox.TextProperty) is not { IsDirty: true, ParentBinding.UpdateSourceTrigger: not UpdateSourceTrigger.Explicit } text) return false;
        text.UpdateSource();
        return true;
    }

    /// <summary>Closes the window of a panel that does not go back into the project by itself.</summary>
    private static void CloseWindow(WorkPanel panel)
    {
        if (panel.Floating == null) return;
        panel.Moving = true;
        try { panel.Floating.Close(); }
        finally { panel.Moving = false; }
    }

    /// <summary>Takes a panel from its place or closes its window. It is nowhere then.</summary>
    /// <param name="goesOn">The tab beside it comes to the front, and the user goes on in that one.</param>
    private void TakeOut(WorkPanel panel, bool goesOn = false)
    {
        if (panel.Floating != null) CloseWindow(panel);
        else if (goesOn) PanelDock.Remove(panel.Body);
        else Quietly(() => PanelDock.Remove(panel.Body));
    }

    internal void RemovePanel(WorkPanel panel)
    {
        if (panel == ProjectPanel)
        {
            // What is selected and which page is shown stays for when it is opened again.
            if (!panel.IsOpen || !EndEdit()) return;
            if (_dragging?.Panel == panel) EndDockDrag();
            var wasActive = _activePanel == null;
            TakeOut(panel, wasActive);
            PanelsChanged();
            if (wasActive) FocusNext();
            return;
        }
        if (!_work.Any(w => w.Panels.Contains(panel))) return;
        // It goes when the app has ended, and not when the app wants to stay.
        if (panel.App is { } app) { CloseApp(app.Package); return; }
        if (panel.Agent is { Ending: null } agent) { ClosePanel(agent); return; }
        panel.Diagnostics?.Close();
        if (panel.Live != null) { Monitors.Received -= panel.Live.Observe; panel.Live.Clear(); }
        panel.Scan?.Clear();
        panel.Editor?.Clear();
        panel.Tracing?.Clear();
        panel.Catalog?.Close();
        panel.Jobs?.Show(null);
        panel.Session?.Show(null);
        Discard(panel);
    }

    /// <summary>Takes a panel out of its view for good.</summary>
    private void Discard(WorkPanel panel)
    {
        if (_work.Find(w => w.Panels.Remove(panel)) is not { } from) return;
        if (_dragging?.Panel == panel) EndDockDrag();
        // The app of an agent can end while the user is somewhere else.
        TakeOut(panel, _activePanel == panel);
        // That view was written down with the panel in it.
        if (from is { IsCurrent: false, IsBuilt: true, State: { } state }) from.State = PanelsIn(from, state);
        PanelsChanged();
        if (_activePanel != panel) return;
        if (_restoring) ActivatePanel(null);
        // The keys were in it, and would go nowhere now.
        else FocusNext();
    }

    /// <summary>Takes the apps out of a view before it is laid out anew or closed. They go on with what they do.</summary>
    private static List<WorkPanel> TakeApps(WorkPage page)
    {
        var apps = page.Panels.Where(p => p.IsOfApp).ToList();
        foreach (var panel in apps)
        {
            page.Panels.Remove(panel);
            if (panel.IsDocked) PanelDock.Remove(panel.Body);
        }
        return apps;
    }

    /// <summary>Puts apps into the view that is shown.</summary>
    private void PutBack(List<WorkPanel> apps)
    {
        foreach (var panel in apps)
        {
            _panels.Add(panel);
            if (panel.Floating == null) PutIn(panel, SplitSide);
            else if (Frame.Current == this) panel.Floating.Show();
        }
    }

    internal void ResetPanels()
    {
        _restoring = true;
        try
        {
            foreach (var panel in _panels.ToArray()) RemovePanel(panel);
            DockProject();
        }
        finally { _restoring = false; }
        PanelActivated();
        ShowTopologyOnly(false);
        if (_model != null && TablePage.Visibility == Visibility.Visible) Pages.SelectedItem = TablePage;
    }

    /// <summary>Brings the panel of the project back into the window, wherever it is.</summary>
    private void DockProject()
    {
        CloseWindow(ProjectPanel);
        OpenProjectPanel();
    }

    private void ShowTopologyOnly(bool enabled) => SetTreePart(enabled ? Part.Topology : null);

    private void ConnectPanels()
    {
        foreach (var panel in _panels)
        {
            panel.Scan?.Connection(Bus);
            panel.Live?.Connection(Bus);
        }
        foreach (var d in _diagnostics)
        {
            d.Scanner?.Connection(Bus);
            d.Live?.Connection(Bus);
        }
    }

    /// <summary>The diagnostics that are there without a project, and those in panels.</summary>
    private IEnumerable<DiagnosticsView> _diagnostics => _panels.Select(p => p.Diagnostics).OfType<DiagnosticsView>().Prepend(Diagnosis);

    private LiveDiagnostics? MakeValues()
    {
        if (_model == null || _site == null) return null;
        var values = new LiveDiagnostics(_watched) { Visit = VisitFromPanel, Connect = AskToConnect };
        values.Connection(Bus);
        values.Bind(_model, _site, true);
        // What came before the page was opened is there too.
        values.TakeFrom(LiveTool);
        Monitors.Received += values.Observe;
        return values;
    }

    /// <summary>Whoever has no project can look for devices too, and sees their addresses and what kind they are.</summary>
    private CommissioningCenter MakeScanner()
    {
        var scanner = new CommissioningCenter { Connect = AskToConnect, Visit = VisitFromPanel, Review = devices => { if (_model is { } m) ReviewDevices(m, devices); } };
        scanner.Connection(Bus);
        scanner.Bind(_model, _model == null ? null : _site, Target);
        return scanner;
    }

    private void RefreshPanels()
    {
        if (_model == null || _site == null || _restoring) return;
        foreach (var panel in _panels.ToArray())
        {
            panel.Project?.Refresh();
            panel.Scan?.Bind(_model, _site, Target);
            panel.Editor?.Bind(_model, _site, Target);
            panel.Live?.Bind(_model, _site, true);
        }
        foreach (var d in _diagnostics)
        {
            d.Scanner?.Bind(_model, _site, Target);
            d.Live?.Bind(_model, _site, true);
        }
    }

    internal void ArrangePanels(bool diagnostics)
    {
        var apps = TakeApps(_work[_workIndex]);
        ResetPanels();
        ShowTopologyOnly(true);
        var addresses = OpenPanel("Group Addresses", Dock.Top);
        if (diagnostics)
        {
            OpenPanel("Diagnostics", Dock.Top, addresses);
            if (Primary.Parent is Grid parent) parent.RowDefinitions[0].Height = new(2, GridUnitType.Star);
            if (Primary.Parent is Grid bottom) bottom.RowDefinitions[2].Height = new(1, GridUnitType.Star);
        }
        PutBack(apps);
        FocusPanel(null);
    }

    /// <summary>An app brings a picture of its own.</summary>
    private static ImageSource IconOf(WorkPanel panel) => Pictures.Of((panel.App?.Package ?? panel.Agent?.Package)?.Icon)?.Source ?? (panel.Agent != null ? Icons.Agent : IconOf(panel.Kind));
    private static ImageSource IconOf(string kind) => kind switch
    {
        "Buildings" => Icons.Home,
        "Group Addresses" => Icons.Groups,
        "Topology" => Icons.Topology,
        "Diagnostics" => Icons.Monitor,
        "Trades" => Icons.Catalog,
        "Group Editor" => Icons.Groups,
        "Line Scan" => Icons.Search,
        "Group Values" => Icons.Monitor,
        CatalogKind => Icons.Catalog,
        SearchKind => Icons.Search,
        JobsKind => Icons.Jobs,
        MessagesKind => Icons.Messages,
        SessionKind => Icons.People,
        "Project Tracing" => Icons.History,
        ProjectKind => Icons.Project,
        _ => Icons.Panels
    };

    /// <summary>Puts a panel of another kind where this one is: in its split, its tab or its window.</summary>
    internal void SwitchPanelKind(WorkPanel current, string kind)
    {
        if (current.Kind == kind || kind == ProjectKind && !EndEdit() || !CanReplace(current)) return;
        WorkPanel next;
        if (kind == ProjectKind)
        {
            // There is one of it, so it comes from where it is now.
            next = ProjectPanel;
            TakeOut(next);
        }
        else
        {
            next = CreatePanel(kind);
            TakeTurn(next, current);
        }
        Replace(current, next);
    }

    /// <summary>Asks a panel to make room for another one. An app in it ends with this, if it does not want to stay. That of an agent stays until the agent is done.</summary>
    private bool CanReplace(WorkPanel panel) => _model != null && panel.IsOpen && (panel == ProjectPanel ? EndEdit() : _work.Exists(w => w.Panels.Contains(panel)))
        && (panel.App is not { } app || _runtime.Close(app.Package)) && panel.Agent is not { Ending: null };

    /// <summary>A panel that takes the place of another one is in the same view, and has its place in the order that F6 goes through.</summary>
    private void TakeTurn(WorkPanel panel, WorkPanel from)
    {
        _panels.Remove(panel);
        var there = _work.Find(w => w.Panels.Contains(from))?.Panels ?? _panels;
        there.Insert(Math.Max(there.IndexOf(from), 0), panel);
    }

    /// <param name="takesKeys">The user goes on in the new one.</param>
    private void Replace(WorkPanel current, WorkPanel next, bool takesKeys = true)
    {
        if (current.Floating is { } floating)
        {
            var bounds = WindowPlacement.Of(floating);
            if (current == ProjectPanel) TakeOut(current);
            else RemovePanel(current);
            PopOut(next, bounds, takesKeys);
        }
        else
        {
            var hadKeys = current.Body.IsKeyboardFocusWithin;
            PanelDock.Replace(current.Body, next.Body);
            // A tab of a group is named after its panel.
            if (next.Body.Parent is PageTab tab) (tab.Header, tab.Icon) = (next.Title, IconOf(next));
            // The old one is in no place by now, so this only ends what it listens to.
            if (current != ProjectPanel) RemovePanel(current);
            // They would go nowhere now.
            takesKeys |= hadKeys;
        }
        if (takesKeys) FocusPanel(next);
    }

    private void MovePanel(WorkPanel panel, Dock side)
    {
        if (panel == ProjectPanel && !EndEdit()) return;
        TakeOut(panel);
        PutIn(panel, side);
        FocusPanel(panel);
    }

    /// <param name="isAtMouse">The right button asked for it, and not the button with the name.</param>
    private void ShowPanelHeaderMenu(FrameworkElement owner, WorkPanel panel, bool isAtMouse = false)
    {
        if (_model == null) return;
        var menu = new ContextMenu { PlacementTarget = owner, Placement = isAtMouse ? PlacementMode.MousePoint : PlacementMode.Bottom };
        MenuItem Entry(string title, Action run, ImageSource? icon = null, bool enabled = true, string key = "")
        {
            var item = new MenuItem
            {
                Header = title, IsEnabled = enabled, InputGestureText = key,
                Icon = icon == null ? null : new Glyph { Source = icon, Width = 15, Height = 15 }
            };
            item.Click += (_, _) => run();
            return item;
        }
        var isProject = panel == ProjectPanel;
        // The panel of the project keeps its tree to a section. It makes room for all else, as every panel does.
        void Switch(string kind)
        {
            if (!isProject || SectionOf(kind) is not { } part) { SwitchPanelKind(panel, kind); return; }
            SetTreePart(part);
            ShowTab(TablePage);
        }
        // The one that an agent works in does not make room for another one.
        var makesRoom = panel.Agent == null;
        if (!isProject && makesRoom) menu.Items.Add(Entry(ProjectKind, () => Switch(ProjectKind), IconOf(ProjectKind)));
        if (makesRoom)
        {
            foreach (var kind in new[] { "Buildings", "Group Addresses", "Topology", CatalogKind, "Diagnostics" })
                menu.Items.Add(Entry(kind, () => Switch(kind), IconOf(kind)));
            // An app takes the place of this panel as well.
            menu.Items.Add(AppsEntry(panel));
        }
        var all = new MenuItem { Header = "All Panels" };
        if (isProject) all.Items.Add(Entry("All sections", () => SetTreePart(null), IconOf(ProjectKind)));
        foreach (var kind in OtherKinds) all.Items.Add(Entry(kind, () => Switch(kind), IconOf(kind)));
        all.Items.Add(new Separator());
        var split = new MenuItem { Header = "Split Panel" };
        foreach (var side in new[] { Dock.Top, Dock.Bottom, Dock.Left, Dock.Right })
        {
            var s = new MenuItem { Header = side.ToString() };
            foreach (var kind in Kinds) s.Items.Add(Entry(kind, () => OpenPanel(kind, side, panel), IconOf(kind)));
            split.Items.Add(s);
        }
        if (panel.Floating == null)
        {
            var asTab = new MenuItem { Header = "As Tab" };
            foreach (var kind in Kinds) asTab.Items.Add(Entry(kind, () => AddPanelTab(kind, panel), IconOf(kind)));
            split.Items.Add(asTab);
        }
        if (makesRoom) all.Items.Add(split);
        menu.Items.Add(makesRoom ? all : split);
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("Open as New Tab", NewWorkTab, Icons.Panels, key: "Ctrl+T"));
        menu.Items.Add(Entry(panel.Floating == null ? "Open as New Window" : "Dock in Project", () => FloatOrDock(panel), Icons.Project, key: "Ctrl+Shift+Enter"));
        menu.Items.Add(ToView(panel));
        if (panel.Floating is { } window && !IsInTerminal)
        {
            menu.Items.Add(Entry("Minimize", () => window.WindowState = WindowState.Minimized));
            menu.Items.Add(Entry(window.IsWhole ? "Restore" : "Maximize", () => OwnTitle.ToggleSize(window)));
        }
        // Alone in the window it has nowhere to go.
        var moves = panel.IsDocked && DockRoot.Children[0] != panel.Body;
        menu.Items.Add(Entry("Move Up", () => MovePanel(panel, Dock.Top), Icons.Back, enabled: moves));
        menu.Items.Add(Entry("Move Down", () => MovePanel(panel, Dock.Bottom), Icons.Forward, enabled: moves));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("Close Panel", () => RemovePanel(panel), Icons.Close, key: "Ctrl+Shift+F4"));
        menu.IsOpen = true;
    }

    /// <summary>What the panel of the project is called while its tree is kept to a section.</summary>
    private static string TitleOf(Part? part) => part switch
    {
        Part.Topology => "Topology", Part.Buildings => "Buildings", Part.GroupAddresses => "Group Addresses", Part.Trades => "Trades", _ => ProjectKind
    };

    private static Part? SectionOf(string kind) => kind switch
    {
        "Topology" => Part.Topology, "Buildings" => Part.Buildings, "Trades" => Part.Trades, "Group Addresses" => Part.GroupAddresses, _ => null
    };

    private void ShowProjectMenu(object sender, RoutedEventArgs e) => ShowPanelHeaderMenu((FrameworkElement)sender, ProjectPanel);

    private void HideProperties(object sender, RoutedEventArgs e) => ToggleProperties(sender, e);
    private void OpenGroups(object sender, RoutedEventArgs e) => OpenPanel("Group Addresses");
    private void OpenOperations(object sender, RoutedEventArgs e) => ShowTool(JobsKind);
    private void PanelMenu(object sender, RoutedEventArgs e) => ShowPanelMenu((FrameworkElement)sender, _activePanel);

    private bool _splitsSideways;

    /// <summary>The side of the others on which a new panel is put.</summary>
    private Dock SplitSide => _splitsSideways ? Dock.Right : Dock.Top;

    private void SplitSideways(bool sideways)
    {
        _splitsSideways = sideways;
        Word.Text = sideways ? "New panels are placed side by side." : "New panels are placed one above the other.";
    }

    /// <summary>The kinds that the menus have under All Panels.</summary>
    private static readonly string[] OtherKinds = ["Trades", "Group Editor", "Line Scan", "Group Values", SearchKind, JobsKind, "Project Tracing", SessionKind, MessagesKind];

    private static string KeyOf(string kind) => kind switch { CatalogKind => "Ctrl+K", SearchKind => "Ctrl+Shift+F", _ => "" };

    private void ShowPanelMenu(FrameworkElement owner, WorkPanel? target)
    {
        if (_model == null) return;
        var menu = new ContextMenu { PlacementTarget = owner, Placement = PlacementMode.Bottom };
        MenuItem Item(string title, Action run, ImageSource? icon = null, string key = "")
        {
            var item = new MenuItem
            {
                Header = title, InputGestureText = key,
                Icon = icon == null ? null : new Glyph { Source = icon, Width = 15, Height = 15 }
            };
            item.Click += (_, _) => run();
            return item;
        }
        menu.Items.Add(Item(ProjectKind, () => FocusPanel(null), IconOf(ProjectKind)));
        // The order is the one that people know from other KNX tools.
        foreach (var kind in new[] { "Topology", CatalogKind, "Buildings", "Group Addresses", "Diagnostics" })
            menu.Items.Add(Item(kind, () => Show(kind), IconOf(kind), KeyOf(kind)));
        menu.Items.Add(AppsEntry(null));
        var all = new MenuItem { Header = "All Panels" };
        foreach (var kind in OtherKinds) all.Items.Add(Item(kind, () => Show(kind), IconOf(kind), KeyOf(kind)));
        if (target?.Floating == null)
        {
            all.Items.Add(new Separator());
            var asTab = new MenuItem { Header = "Add as Tab" };
            foreach (var kind in Kinds) asTab.Items.Add(Item(kind, () => AddPanelTab(kind, target), IconOf(kind)));
            all.Items.Add(asTab);
        }
        menu.Items.Add(all);
        menu.Items.Add(new Separator());
        // Where the next panel goes: under the others, or beside them.
        var flat = Item("Split Panels Horizontally", () => SplitSideways(false));
        var sideways = Item("Split Panels Vertically", () => SplitSideways(true), key: "Ctrl+Shift+F12");
        (flat.IsChecked, sideways.IsChecked) = (!_splitsSideways, _splitsSideways);
        menu.Items.Add(flat);
        menu.Items.Add(sideways);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Open as New Tab", NewWorkTab, Icons.Panels, "Ctrl+T"));
        var separate = new MenuItem { Header = "Open as New Window", Icon = new Glyph { Source = Icons.Project, Width = 15, Height = 15 } };
        foreach (var kind in Kinds) separate.Items.Add(Item(kind, () => PopOut(CreatePanel(kind)), IconOf(kind)));
        menu.Items.Add(separate);
        menu.Items.Add(new Separator());
        var workspaces = new MenuItem { Header = "Workspaces" };
        workspaces.Items.Add(Item("Group Addresses + Topology", () => ArrangePanels(false), key: "Ctrl+Alt+G"));
        workspaces.Items.Add(Item("Diagnostics + Group Addresses + Topology", () => ArrangePanels(true), key: "Ctrl+Alt+D"));
        workspaces.Items.Add(Item("Project only", ResetPanels));
        workspaces.Items.Add(new Separator());
        workspaces.Items.Add(Item("Save workspace", SaveLayout));
        workspaces.Items.Add(Item("Restore workspace", LoadLayout));
        menu.Items.Add(workspaces);
        menu.IsOpen = true;
    }

    private void Cycle(int direction)
    {
        List<WorkPanel> all = [.. ProjectPanel.IsOpen ? new[] { ProjectPanel } : [], .. _panels];
        if (all.Count == 0) { NoticeBar.Reach(); return; }
        // The notices come after the last panel.
        var stops = all.Count + (NoticeBar.IsVisible ? 1 : 0);
        var index = NoticeBar.IsKeyboardFocusWithin ? all.Count : ActivePanel is { } active ? all.IndexOf(active) : 0;
        var next = (index + stops + direction) % stops;
        if (next == all.Count) { if (NoticeBar.Reach()) return; next = direction > 0 ? 0 : all.Count - 1; }
        FocusPanel(all[next]);
    }

    /// <summary>
    /// The keys go to the app in the active panel before the program looks at them, so its Ctrl+S can save what the app has.
    /// The program gets those that the app does not use.
    /// </summary>
    internal bool IsAppFirst => (_activePanel?.App?.Content ?? _activePanel?.Agent?.Page.Stage)?.IsKeyboardFocusWithin == true && _dragging == null && !_overviewOpen;

    private bool PanelKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_dragging != null && key == Key.Escape) { EndDockDrag(true); e.Handled = true; return true; }
        var mod = Keyboard.Modifiers;
        Action? command = (key, mod) switch
        {
            // It is here and not among the keys of the project, for those do not work in the window of another panel.
            (Key.P, ModifierKeys.Control | ModifierKeys.Shift) when !_overviewOpen && DeviceAtHand is { } device => () => EditParameters(new([device])),
            (Key.Space, ModifierKeys.Control) or (Key.P, ModifierKeys.Control | ModifierKeys.Shift) => () => ShowQuick(this, e),
            // The overview covers the panels.
            _ when _model == null || _overviewOpen => null,
            (Key.G, ModifierKeys.Control | ModifierKeys.Alt) => () => ArrangePanels(false),
            (Key.D, ModifierKeys.Control | ModifierKeys.Alt) => () => ArrangePanels(true),
            (Key.F6, ModifierKeys.None) => () => Cycle(1),
            (Key.F6, ModifierKeys.Shift) => () => Cycle(-1),
            // In the panel of the project Ctrl+W closes the view, as in a browser.
            (Key.W, ModifierKeys.Control) when _activePanel != null => () => RemovePanel(_activePanel),
            (Key.F4, ModifierKeys.Control) when _activePanel is { IsOfApp: true } => () => RemovePanel(_activePanel),
            (Key.F4, ModifierKeys.Control | ModifierKeys.Shift) when ActivePanel is { } active => () => RemovePanel(active),
            (Key.Enter, ModifierKeys.Control | ModifierKeys.Shift) when ActivePanel is { } active => () => FloatOrDock(active),
            (Key.F, ModifierKeys.Control) when _activePanel?.Project is { } project =>
                project.FindRows,
            (Key.F, ModifierKeys.Control) when _activePanel?.Find != null => () => FocusPanel(_activePanel),
            _ => null
        };
        if (command == null) return false;
        e.Handled = true;
        // A key does not leave the field that is being written in. When the text there is refused, the user is told why, and nothing else happens.
        if (EndEdit()) command();
        return true;
    }
}
