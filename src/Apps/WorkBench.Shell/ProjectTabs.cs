using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

// A native window with the tabs of projects. A project keeps its own controls, SDK callbacks, apps and bus while hidden.
public sealed partial class MainWindow : Window
{
    private readonly string _windowFile;
    private readonly Grid _stack = new();
    private readonly List<ProjectView> _tabs = [];
    internal IReadOnlyList<ProjectView> Tabs => _tabs;
    /// <summary>All windows of the program, and what they have in common.</summary>
    internal OpenWindows Desk { get; }
    /// <summary>The project that is seen. There is none only while a window is made, and when its last tab has gone to another window.</summary>
    internal ProjectView Current { get; private set; } = null!;

    public MainWindow(Settings? settings = null, string? cache = null) : this(new EngineeringRuntime(settings, cache)) { }

    internal MainWindow(IShellServices runtime) : this(Dressed(runtime.Settings.Folder), Path.Combine(runtime.Settings.Folder, "window.json"))
    {
        WindowPlacement.Remember(this, _windowFile, false);
        AddView(runtime);
    }

    /// <summary>The theme comes before the first window: a window asks for some of its colours as soon as it is made.</summary>
    private static OpenWindows Dressed(string folder)
    {
        Theme.Use(Preferences.Load(folder));
        return new();
    }

    private MainWindow(OpenWindows desk, string windowFile)
    {
        (Desk, _windowFile) = (desk, windowFile);
        desk.Windows.Add(this);
        Width = 1320;
        Height = 780;
        MinWidth = 640;
        MinHeight = 360;
        Content = _stack;
        Panel.SetZIndex(QuickMenu, 10);
        // It lies over the title too, and there a press would only move the window.
        WindowChrome.SetIsHitTestVisibleInChrome(QuickMenu, true);
        _stack.Children.Add(QuickMenu);
        TakeTitle();
        Activated += (_, _) =>
        {
            Desk.Windows.Remove(this);
            Desk.Windows.Insert(0, this);
            Current?.ComeToFront(this);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (Current == null || IsForQuick(QuickMenu, e) || DragKey(e)) return;
            _altAlone = (e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftAlt or Key.RightAlt && Keyboard.Modifiers == ModifierKeys.Alt;
            if (!Current.TakeKey(e) && !Current.IsAppFirst && !ProjectKey(e)) Current.Shortcut(this, e);
        };
        // What an app has left alone.
        KeyDown += (_, e) => { if (!QuickMenu.IsOpen && Current is { IsAppFirst: true } && !ProjectKey(e)) Current.Shortcut(this, e); };
        // Alt that is pressed and let go with no other key opens the menu bar. With another key it is a shortcut.
        PreviewKeyUp += (_, e) =>
        {
            if (_altAlone && !QuickMenu.IsOpen && (e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftAlt or Key.RightAlt) Current?.OpenMenuBar();
            _altAlone = false;
        };
        PreviewMouseDown += (_, _) =>
        {
            _altAlone = false;
            Current?.EndArrival();
        };
        GotKeyboardFocus += (_, e) => Current?.TakeKeys(e.NewFocus);
        Deactivated += (_, _) => _altAlone = false;
    }
    private bool _altAlone;

    /// <summary>The one field to go anywhere and to do anything, over all that is in the window.</summary>
    internal QuickMenu QuickMenu { get; } = new();

    /// <summary>All keys belong to the quick menu while it is open. Those that open it close it then.</summary>
    internal static bool IsForQuick(QuickMenu? menu, KeyEventArgs e)
    {
        if (menu is not { IsOpen: true }) return false;
        if ((e.Key, Keyboard.Modifiers) is (Key.Space, ModifierKeys.Control) or (Key.P, ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            menu.Close();
        }
        return true;
    }

    // Keep the entry points used by the shell loader and the app test runner.
    public bool Open(string path) => Current.Open(path);
    public bool CloseProject() => CloseTab(Current);
    public AppPackage? Add(string path) => Current.Add(path);
    public static string StateOf(SessionInfo session) => ProjectView.StateOf(session);
    internal ProjectWorkspace? Model => Current.Model;
    internal TreeView Tree => Current.Tree;
    internal IBusStation Bus => Current.Bus;
    internal void Show(ProjectWorkspace model) => Destination().Show(model);
    internal AppPage? Start(AppPackage package) => Current.Start(package);
    internal void Close(AppPackage package) => Current.Close(package);

    internal ProjectView? OpenAt(string path) => Desk.Tabs.FirstOrDefault(t => t.Model?.File.Path is { } file &&
        string.Equals(Path.GetFullPath(file), path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

    internal void SharePackage(ProjectView source, AppPackage package)
    {
        foreach (var other in Desk.Tabs.Where(t => t != source).ToList()) other.Runtime.Load(package.Folder);
    }

    private ProjectView AddView(IShellServices runtime)
    {
        var view = new ProjectView(this, runtime);
        _tabs.Add(view);
        _stack.Children.Add(view);
        Switch(view);
        return view;
    }

    internal ProjectView Destination()
    {
        if (Current.Model == null) return Current;
        var source = Current;
        var runtime = new EngineeringRuntime(source.Runtime.Settings);
        foreach (var package in source.Runtime.Packages) runtime.Load(package.Folder);
        var view = AddView(runtime);
        view.Person = source.Person;
        view.Ui = source.Ui;
        view.StartSession = source.StartSession;
        return view;
    }

    /// <param name="password">What the project is likely to be protected by, so that nobody has to be asked.</param>
    internal bool OpenSessionTab(string name, string? password = null)
    {
        var view = Destination();
        try { return view.Attach(name, password); }
        finally { if (view.Model == null) CloseTab(view); }
    }

    internal void Switch(ProjectView view)
    {
        if (!_tabs.Contains(view)) return;
        if (view != Current)
        {
            // What it shows is about the project that goes.
            QuickMenu.Close();
            Current?.SetTabVisible(false);
            Current = view;
            view.SetTabVisible(true);
            FitTitle();
        }
        RefreshHeader();
    }

    internal void RefreshHeader()
    {
        // The names of the tabs tell how many views a project has, and some may be in another window.
        foreach (var w in Desk.Windows.ToList())
        {
            if (w.Current == null) continue;
            w.Title = w.Current.Title;
            w.Current.RenderTabs(w.Strip);
            foreach (var t in w.Tabs) t.NameWindows();
        }
    }

    internal bool ProjectKey(KeyEventArgs e)
    {
        var mod = Keyboard.Modifiers;
        if (mod == ModifierKeys.Control && e.Key == Key.T && Current.Model != null)
        {
            e.Handled = true;
            Current.NewWorkTab();
            return true;
        }
        if (mod != ModifierKeys.Control && mod != (ModifierKeys.Control | ModifierKeys.Shift)) return false;
        if (mod != ModifierKeys.Control && e.Key is Key.PageUp or Key.PageDown && Current.Model != null)
        {
            e.Handled = true;
            var page = Current.Work[Current.WorkIndex];
            Put(page, Strip.IndexOf(page) + (e.Key == Key.PageUp ? -1 : 1));
            return true;
        }
        if (e.Key != Key.Tab && (e.Key < Key.D1 || e.Key > Key.D9)) return false;
        var views = Strip;
        if (views.Count < 2) return false;
        int target;
        if (e.Key == Key.Tab)
            target = (views.IndexOf(Current.Work[Current.WorkIndex]) + views.Count + (mod == ModifierKeys.Control ? 1 : -1)) % views.Count;
        else if (mod == ModifierKeys.Control && e.Key >= Key.D1 && e.Key <= Key.D9)
            target = e.Key - Key.D1;
        else return false;
        if (target >= views.Count) return false;
        e.Handled = true;
        Choose(views[target]);
        return true;
    }

    /// <param name="andWindow">A window without a tab is closed too, when there is another one.</param>
    internal bool CloseTab(ProjectView tab, bool andWindow = true)
    {
        if (!_tabs.Contains(tab)) return true;
        var previous = Current;
        Switch(tab);
        var beside = Beside(tab);
        if (!tab.CloseDocument()) return false;
        if (_tabs.Count == 1)
        {
            RefreshHeader();
            if (andWindow && !_isClosing && Desk.Windows.Count > 1) Close();
            return true;
        }
        var next = previous == tab ? beside! : previous;
        _tabs.Remove(tab);
        Switch(next);
        _stack.Children.Remove(tab);
        tab.Release();
        return true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (Desk.Windows.Count == 1 || _tabs.Any(t => t.Model != null))
        {
            var strip = Strip;
            var order = _tabs.OrderBy(t => strip.FindIndex(p => p.View == t)).ToArray();
            var active = Current;
            _isClosing = true;
            try
            {
                foreach (var tab in order.OrderByDescending(tab => tab == active))
                    if (!CloseTab(tab)) { e.Cancel = true; return; }
            }
            finally { _isClosing = false; }
            SaveSession(order, active);
            // The next start begins with the window that was used last.
            if (Desk.Leaving == null || Desk.Leaving.Windows[0].Window == this) WindowPlacement.Remember(this, _windowFile, true);
        }
        Desk.Windows.Remove(this);
        // The program ends with its last window, and not with the one that it has begun with.
        if (Desk.Windows.Count > 0 && Application.Current is { } program && program.MainWindow == this) program.MainWindow = Desk.Windows[0];
    }
    private bool _isClosing;

    /// <summary>Ends the program. The user can keep it open when something is not saved.</summary>
    internal void CloseAll()
    {
        Desk.Leaving = new(Desk.Windows);
        try
        {
            foreach (var w in Desk.Windows.ToList())
            {
                w.Close();
                if (Desk.Windows.Contains(w)) return;
            }
        }
        finally
        {
            (Desk.Leaving, Desk.LeftActive) = (null, null);
            Desk.Left.Clear();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        Current?.Release();
        base.OnClosed(e);
    }
}

public sealed partial class ProjectView
{
    private UIElement? _lastFocus;
    private (WorkPage Page, bool Active, string Text, string Subtitle, string? File)[] _headers = [];
    /// <summary>What is seen for a view in the header.</summary>
    private readonly Dictionary<WorkPage, Relief> _tabOf = [];
    /// <summary>Gives a tab its text and its colours.</summary>
    private readonly Dictionary<WorkPage, Action<bool, string, string, string?>> _dress = [];
    /// <summary>Gives a tab the colours of now.</summary>
    private readonly Dictionary<WorkPage, Action> _light = [];
    private bool _hasOverviewTab;
    /// <summary>The view whose tab a panel is held over.</summary>
    private WorkPage? _aimed;

    /// <summary>Shows on the tab of a view that the panel in the hand would go there.</summary>
    internal void Aim(WorkPage? page)
    {
        (var was, _aimed) = (_aimed, page);
        foreach (var one in new[] { was, page }) if (one != null && _light.TryGetValue(one, out var light)) light();
    }

    /// <summary>What was measured or coloured once gets the new looks.</summary>
    private void Redress(bool isResized)
    {
        GridColumns.Resize(Table);
        if (!IsVisible || _headers.Length == 0) return;
        _headers = [];
        RenderTabs(Frame.Strip);
    }

    /// <summary>The name of a tab, with a number when the project has several.</summary>
    internal string NameOf(WorkPage page) => ShownName(AllWork.Count() == 1 ? "" : $"  ({page.Number})");

    internal void RenderTabs(IEnumerable<WorkPage> strip)
    {
        var items = strip.Select(p => (Page: p, Active: p.View == this && p == _work[_workIndex] && !_overviewOpen, Text: p.View.NameOf(p),
            Subtitle: p.View.PanelsOf(p),
            File: p.View._model!.File.FilePlace ?? p.View._copySource ?? (p.View.OwnDraft is { } d ? $"Draft of {d.By} in session {d.Session}: {d.About}" : null))).ToArray();
        if (items.SequenceEqual(_headers)) return;
        var hasOverview = _overviewOpen && items.Length > 0;
        // The same tabs stay, and only what is on them changes. The one under the mouse may be pressed just now, when an app or a
        // download changes the project. A new one in its place would not hear the end of the click.
        var isSame = hasOverview == _hasOverviewTab && items.Select(i => i.Page).SequenceEqual(_headers.Select(h => h.Page));
        (_headers, _hasOverviewTab) = (items, hasOverview);
        if (isSame)
        {
            foreach (var (page, current, text, subtitle, file) in items) _dress[page](current, text, subtitle, file);
            return;
        }
        _tabOf.Clear();
        _dress.Clear();
        _light.Clear();
        ProjectBar.Children.Clear();
        if (hasOverview)
        {
            var ov = new Relief { Ground = Palette.TabOn, Rim = Palette.TabOnEdge, Padding = new(12, 0, 14, 0) };
            ov.Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new Glyph { Source = Icons.Home, Width = 14, Height = 14, Margin = new(0, 0, 6, 0) },
                    new TextBlock { Text = "Overview", FontWeight = FontWeights.SemiBold, Ink = Palette.Text, VerticalAlignment = VerticalAlignment.Center }
                }
            };
            StandAsTab(ov);
            ProjectBar.Children.Add(ov);
        }
        foreach (var (page, current, text, subtitle, file) in items)
        {
            var tab = new Relief { MinWidth = Looks.Grow(146), MaxWidth = Looks.Grow(240) };
            StandAsTab(tab);
            var dock = new DockPanel();
            var close = new ToolButton { Content = "×", Look = Looks.Key("TabCross") };
            close.Click += (_, _) => page.View.Close(page);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var (first, second) = (new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Letter = Letters.BodySize }, new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Letter = Letters.CaptionSize });
            labels.Children.Add(first);
            labels.Children.Add(second);
            var name = new ToolButton { Content = labels, Look = Looks.Key("TabName"), Padding = new(9, 2, 4, 2) };
            name.Click += (_, _) => { SetOverview(false); Frame.Choose(page); };
            var wasCurrent = false;
            // The whole tab lights up under the mouse, with the place of its cross, and the same goes for the frame that tells where the keys go.
            void Light()
            {
                // One that a panel would go to is as bright as the current one, with the frame that all such places have.
                var isAimed = page == _aimed;
                var isBright = wasCurrent || isAimed;
                tab.Ground = (isBright, tab.IsMouseOver) switch { (true, true) => Palette.TabOver, (true, _) => Palette.TabOn, (_, true) => Palette.TopTabOver, _ => Palette.TopTab };
                close.Ground = !close.IsMouseOver ? Palette.None : isBright ? Palette.Track : Palette.TopTab;
                if (tab.IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice) tab.Rim = isBright ? Palette.AccentLine : Palette.OnTop;
                else tab.Rim = isBright ? Palette.TabOnEdge : Palette.TabEdge;
                (first.Ink, second.Ink, close.Ink) = isBright ? (Palette.Text, Palette.TextSoft, Palette.TextSoft) : (Palette.OnTop, Palette.OnTopSoft, Palette.OnTop);
                if (isAimed) tab.SetResourceReference(Relief.InnerProperty, Palette.Drop);
                else tab.ClearValue(Relief.InnerProperty);
                // Only the current tab is a sheet that stands before the bar.
                tab.IsPlain = !isBright;
            }
            void Dress(bool current, string text, string subtitle, string? file)
            {
                (first.Text, first.FontWeight, second.Text) = (text, current ? FontWeights.SemiBold : FontWeights.Normal, subtitle);
                second.Visibility = string.IsNullOrEmpty(subtitle) ? Visibility.Collapsed : Visibility.Visible;
                (name.Icon, name.ToolTip) = (current ? Icons.Project : null, $"{file ?? text}\n{subtitle}");
                close.ToolTip = "Close " + text;
                if (current && !wasCurrent && tab.IsLoaded) tab.BringIntoView();
                wasCurrent = current;
                Light();
            }
            Dress(current, text, subtitle, file);
            (_dress[page], _light[page]) = (Dress, Light);
            DockPanel.SetDock(close, Dock.Right);
            dock.Children.Add(close);
            dock.Children.Add(name);
            tab.Child = dock;
            ProjectBar.Children.Add(tab);
            _tabOf[page] = tab;
            Frame.EnableTabDrag(page, tab, close);
            foreach (var part in new UIElement[] { tab, close })
            {
                part.MouseEnter += (_, _) => Light();
                part.MouseLeave += (_, _) => Light();
            }
            tab.IsKeyboardFocusWithinChanged += (_, _) => Light();
            tab.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowTabMenu(page, tab); };
            if (Frame.IsOut(page)) tab.Visibility = Visibility.Collapsed;
            if (current) tab.Loaded += (_, _) => tab.BringIntoView();
        }
    }

    /// <summary>
    /// Gives a tab its place in the bar. In most themes its frame is open below, so nothing of the bar is seen between the current tab
    /// and what belongs to it. In others the tabs hang free.
    /// </summary>
    private static void StandAsTab(Relief tab)
    {
        foreach (var (what, name) in new[] { (MarginProperty, "TopTabRoom"), (Relief.BorderThicknessProperty, "TopTabEdges"), (Relief.IsOpenBelowProperty, "IsTopTabOpen"), (Relief.CornerRadiusProperty, "RadiusTab") }) tab.SetResourceReference(what, Looks.Key(name));
    }

    private void ScrollTabs(object sender, MouseWheelEventArgs e)
    {
        TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset - Math.Sign(e.Delta) * 144);
        e.Handled = true;
    }

    internal void SetTabVisible(bool visible)
    {
        if (!visible)
        {
            EndDockDrag();
            _headers = [];
            _tabOf.Clear();
            _dress.Clear();
            _light.Clear();
            ProjectBar.Children.Clear();
            _lastFocus = DockRoot.IsKeyboardFocusWithin ? Keyboard.FocusedElement as UIElement : null;
        }
        Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        foreach (var panel in _work[_workIndex].AllPanels)
            if (panel.Floating is { } window)
            {
                if (visible) { window.ShowActivated = false; window.Show(); }
                else window.Hide();
            }
        if (visible && _model != null)
        {
            Frame.Activate();
            if (_lastFocus is { IsVisible: true } && _lastFocus.Focus()) return;
            if (!ProjectPanel.IsOpen) FocusNext();
            else if (TablePage.IsSelected && Tree.IsVisible) Tree.Focus();
            else Pages.Focus();
        }
    }
}
