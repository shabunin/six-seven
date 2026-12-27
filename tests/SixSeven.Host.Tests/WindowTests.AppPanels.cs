using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host.Tests;

// An app that works with the whole project is a panel. An app for devices follows the selection, so it stays a tab beside it.
public sealed partial class WindowTests
{
    private const int SKey = 0x53, WKey = 0x57, EnterKey = 0x0D;
    private int Ended => Logged.Count(l => l == "INFO Dispose");

    /// <summary>Starts the app of the tests, and forgets the instance that only hears of the project.</summary>
    private (AppPackage App, AppPage Page, ProjectView.WorkPanel Panel) StartApp()
    {
        var app = App();
        var page = _window.Start(app)!;
        Settle();
        return (app, page, Assert.IsType<ProjectView.WorkPanel>(page.Panel));
    }

    [Fact]
    public void An_app_opens_as_a_panel_and_an_app_for_devices_as_a_page() => With(() =>
    {
        Open();
        var pages = _window.Pages.Items.Count;
        var (_, page, panel) = StartApp();
        Assert.Equal(pages, _window.Pages.Items.Count);
        Assert.Null(page.Tab);
        Assert.Same(panel, Assert.Single(_window.WorkPanels));
        Assert.True(page.UI!.IsVisible);
        Assert.True(_window.Primary.IsVisible);
        // Its name is on it, and it is the one that is used.
        Assert.Contains(Below(panel.Body).OfType<TextBlock>(), t => t.IsVisible && t.Text == "Test app");
        Assert.Equal("Test app, Project", OpenPanels);
        Assert.True(panel.Body.IsKeyboardFocusWithin);
        CaptureDemo(_frame, "app-panel");
        Select("1.1.1");
        var dca = _window.Start(App("dca", "M-00FA_A-0001-10-ABCD"))!;
        Settle();
        Assert.Null(dca.Panel);
        Assert.Contains(dca.Tab, _window.Pages.Items.Cast<TabItem>());
        Assert.True(dca.IsShown);
        Assert.Single(_window.WorkPanels);
    });

    [Fact]
    public void An_app_is_started_once_and_found_in_any_view() => With(() =>
    {
        Open();
        var (app, page, panel) = StartApp();
        _window.Tree.Focus();
        Assert.Same(page, _window.Start(app));
        Settle();
        Assert.True(panel.Body.IsKeyboardFocusWithin);
        _window.NewWorkTab();
        Settle();
        Assert.False(page.IsShown);
        Assert.Empty(_window.WorkPanels);
        Assert.Same(page, _window.Start(app));
        Settle();
        Assert.Equal(0, _window.WorkIndex);
        Assert.True(page.IsShown);
        Assert.True(panel.Body.IsKeyboardFocusWithin);
        // Its window comes too.
        _window.FloatOrDock(panel);
        _window.SwitchWorkTab(1);
        Settle();
        Assert.False(panel.Floating!.IsVisible);
        _window.Start(app);
        Settle();
        Assert.True(panel.Floating.IsVisible);
        Assert.True(panel.Body.IsKeyboardFocusWithin);
    });

    [Fact]
    public void An_app_keeps_its_state_wherever_its_panel_goes() => With(() =>
    {
        Open();
        var (_, page, panel) = StartApp();
        var (app, ui) = (page.App, page.UI);
        var ended = Ended;
        void Same()
        {
            Settle();
            Assert.Same(app, page.App);
            Assert.Same(ui, page.UI);
            Assert.True(ui!.IsVisible);
            Assert.Equal(ended, Ended);
        }
        Select("1.1.2");
        _window.FloatOrDock(panel);
        Same();
        Assert.StartsWith("Test app", panel.Floating!.Title);
        // What is selected comes to it there too.
        Assert.Contains(Below(ui!).OfType<TextBlock>(), t => t.Text.Contains("1.1.2 Two channels"));
        CaptureDemo(panel.Floating, "app-window");
        panel.Floating.Close();
        Same();
        Assert.True(panel.IsDocked);
        var topology = _window.OpenPanel("Topology", Dock.Top);
        Settle();
        Drag(Place(panel.Grip), Place(topology.Body));
        Same();
        var group = Assert.IsAssignableFrom<TabControl>(PanelDock.Group(panel.Body));
        Assert.Contains("Test app", group.Items.Cast<TabItem>().Select(t => t.Header));
        _window.ResetPanels();
        Settle();
        Assert.Equal(ended + 1, Ended);
        Assert.False(page.IsOpen);
    });

    [Fact]
    public void An_app_stays_when_the_project_panel_goes() => With(() =>
    {
        Open();
        Select("1.1.2");
        var (_, page, panel) = StartApp();
        var ended = Ended;
        _window.RemovePanel(_window.ProjectPanel);
        Settle();
        Assert.False(_window.Primary.IsVisible);
        Assert.True(page.IsShown);
        Assert.Same(_window.DockRoot, panel.Body.Parent);
        Assert.Equal(ended, Ended);
        Assert.Contains("selected: 1.1.2", string.Join("\n", Below(page.UI!).OfType<TextBlock>().Select(t => t.Text)));
        // Neither a new panel nor a command that needs the project ends it.
        Press('K', true);
        Settle();
        Assert.False(_window.Primary.IsVisible);
        Assert.True(page.IsShown && Catalog.IsVisible);
        _window.FocusPanel(null);
        Settle();
        Assert.True(_window.Primary.IsVisible);
        Assert.True(page.IsShown);
        Assert.Equal(ended, Ended);
    });

    [Fact]
    public void An_app_ends_with_its_panel_its_view_or_the_project() => With(() =>
    {
        Open();
        var (app, page, panel) = StartApp();
        var ended = Ended;
        _window.RemovePanel(panel);
        Settle();
        Assert.Equal(ended + 1, Ended);
        Assert.False(page.IsOpen);
        Assert.Empty(_window.WorkPanels);
        // Another panel in its place.
        page = _window.Start(app)!;
        Settle();
        Assert.NotSame(panel, page.Panel);
        _window.SwitchPanelKind(page.Panel!, "Trades");
        Settle();
        Assert.Equal(ended + 2, Ended);
        Assert.Equal("Trades", Assert.Single(_window.WorkPanels).Kind);
        // Its view, from another one.
        _window.NewWorkTab();
        page = _window.Start(app)!;
        Settle();
        _window.SwitchWorkTab(0);
        _window.CloseWorkTab(1);
        Settle();
        Assert.Equal(ended + 3, Ended);
        Assert.Equal(1, _window.WorkCount);
        // The project.
        page = _window.Start(app)!;
        _window.FloatOrDock(page.Panel!);
        Settle();
        var window = page.Panel!.Floating!;
        Assert.True(_window.CloseProject());
        Settle();
        Assert.False(window.IsVisible);
        // The instance that hears of the project ends as well.
        Assert.Equal(ended + 5, Ended);
        Assert.False(page.IsOpen);
    });

    [Fact]
    public void The_menu_of_a_panel_has_the_apps_and_puts_one_in_its_place() => With(() =>
    {
        Open();
        var app = App();
        var groups = _window.OpenPanel("Group Addresses", Dock.Top);
        var topology = _window.OpenPanel("Topology", Dock.Top);
        Settle();
        MenuItem Apps(FrameworkElement heading)
        {
            Click(heading);
            Settle(300);
            var apps = OpenItem("Apps");
            apps.IsSubmenuOpen = true;
            Settle(300);
            return apps;
        }
        Button Heading(ProjectView.WorkPanel panel) => Below(panel.Body).OfType<Button>().First(b => b.ToolTip is "Switch panel type or move panel");
        Assert.Equal(["Test app", "-", "Add app…"], Headers(Apps(Heading(groups))));
        CaptureDemo(_frame, "panel-apps");
        Click(OpenItem("Test app"));
        Settle();
        // It is where the other one was, also for F6.
        Assert.False(groups.IsOpen);
        Assert.Equal(["App", "Topology"], _window.WorkPanels.Select(p => p.Kind));
        var page = _window.WorkPanels[0].App!;
        Assert.True(page.UI!.IsVisible);
        Assert.True(_window.Primary.IsVisible);
        // An app that is open is only shown, and the panel stays.
        Apps(Heading(topology));
        Click(OpenItem("Test app"));
        Settle();
        Assert.True(topology.IsOpen);
        Assert.Same(page, _window.WorkPanels[0].App);
        Assert.True(page.Panel!.Body.IsKeyboardFocusWithin);
        // An app makes room for another panel, and the panel of the project for an app.
        _window.RemovePanel(topology);
        _window.RemovePanel(page.Panel);
        Settle();
        Assert.NotNull(_window.Start(app, _window.ProjectPanel));
        Settle();
        Assert.False(_window.ProjectPanel.IsOpen);
        Assert.Same(_window.DockRoot, Assert.Single(_window.WorkPanels).Body.Parent);
        // With no panel at all the page in the window has them too.
        _window.RemovePanel(_window.WorkPanels[0]);
        Settle();
        Assert.True(_window.NoPanels.IsVisible);
        Click(_window.NoPanelApps);
        Settle(300);
        CaptureDemo(_frame, "no-panels-apps");
        Click(OpenItem("Test app"));
        Settle();
        Assert.False(_window.NoPanels.IsVisible);
        Assert.Equal("App", Assert.Single(_window.WorkPanels).Kind);
        Assert.False(_window.ProjectPanel.IsOpen);
    });

    [Fact]
    public void An_app_that_wants_to_stay_keeps_its_panel() => With(() =>
    {
        Open();
        var (_, page, panel) = StartApp();
        _window.NewWorkTab();
        _window.SwitchWorkTab(0);
        Settle();
        var ended = Ended;
        Environment.SetEnvironmentVariable("SIXSEVEN_TEST_STAYS", "1");
        try
        {
            _window.RemovePanel(panel);
            _window.SwitchPanelKind(panel, "Topology");
            _window.CloseWorkTab(0);
            Assert.False(_window.CloseProject());
            Settle();
            Assert.Equal(ended, Ended);
            Assert.Equal(2, _window.WorkCount);
            Assert.Same(panel, Assert.Single(_window.WorkPanels));
            Assert.True(page.IsShown);
            Assert.NotNull(_window.Model);
        }
        finally { Environment.SetEnvironmentVariable("SIXSEVEN_TEST_STAYS", null); }
        _window.RemovePanel(panel);
        Assert.Equal(ended + 1, Ended);
    });

    /// <summary>What is in a layout: (tabs) and [halves].</summary>
    private static string Kinds(PaneLayout n) => n.Tabs is { } tabs ? $"({string.Join(" ", tabs.Select(Kinds))})" : n.First != null ? $"[{Kinds(n.First)} {Kinds(n.Second!)}]" : n.Kind;
    private SavedWorkspace Saved() => _window.StateOf(_window.Work[_window.WorkIndex]);

    [Fact]
    public void A_layout_is_saved_without_the_apps_in_it() => With(() =>
    {
        Open();
        var groups = _window.OpenPanel("Trades", Dock.Top);
        var (_, page, panel) = StartApp();
        var ended = Ended;
        Assert.Equal(["Project", "Trades"], Kinds(Saved().Root!).Trim('[', ']').Split(' ', 2).Order());
        // In a group of two only the other one is left, and it is no group any more.
        Drag(Place(panel.Grip), Place(groups.Body));
        Settle();
        Assert.NotNull(PanelDock.Group(panel.Body));
        Assert.DoesNotContain("(", Kinds(Saved().Root!));
        // It goes on beside what comes back.
        var file = Path.Combine(_folder, "layout.json");
        File.WriteAllText(file, JsonSerializer.Serialize(Saved()));
        _window.RemovePanel(groups);
        _window.LoadLayout(file, true);
        Settle();
        Assert.Equal("Workspace restored.", _window.Word.Text);
        Assert.Equal(["App", "Trades"], _window.WorkPanels.Select(p => p.Kind).Order());
        Assert.True(page.IsShown);
        Assert.Equal(ended, Ended);
        // Alone and in a window of its own it leaves the panel of the project.
        foreach (var other in _window.WorkPanels.Where(p => p != panel).ToList()) _window.RemovePanel(other);
        _window.RemovePanel(_window.ProjectPanel);
        Settle();
        Assert.Equal("Project", Saved().Root!.Kind);
        _window.FloatOrDock(panel);
        Settle();
        Assert.Empty(Saved().Floating);
        File.WriteAllText(file, JsonSerializer.Serialize(Saved()));
        _window.LoadLayout(file, true);
        Settle();
        Assert.Equal("Workspace restored.", _window.Word.Text);
        Assert.True(panel.Floating!.IsVisible);
        Assert.Equal(ended, Ended);
    });

    /// <summary>Loads the app of the tests as one that comes with the program.</summary>
    private AppPackage OwnApp()
    {
        var file = Path.Combine(_folder, "app.etsapp");
        var app = File.Exists(file) ? _window.Add(file)! : App();
        _frame.Desk.OwnApps.Add(app.Folder);
        return app;
    }

    [Fact]
    public void A_layout_has_the_apps_that_come_with_the_program() => With(() =>
    {
        const string own = "App/TEST-1";
        Open();
        var app = OwnApp();
        var first = _window.Start(app)!;
        Settle();
        var beside = Saved();
        Assert.Equal([own, "Project"], Kinds(beside.Root).Trim('[', ']').Split(' ').Order());
        string Write(SavedWorkspace layout)
        {
            var file = Path.Combine(_folder, "layout.json");
            File.WriteAllText(file, JsonSerializer.Serialize(layout));
            return file;
        }
        void Restore(SavedWorkspace layout)
        {
            _window.LoadLayout(Write(layout), true);
            Assert.Equal("Workspace restored.", _window.Word.Text);
        }
        CloseApp(first);
        Assert.Equal("Project", Kinds(Saved().Root));

        // It has its place at once, and is started when all of the project is there. The user stays where they are.
        _window.FocusPanel(null);
        Restore(beside);
        var page = Assert.Single(_window.WorkPanels).App!;
        Assert.True(page.IsWaiting);
        Settle();
        Assert.False(page.IsWaiting || page.HasFailed);
        Assert.True(page.UI!.IsVisible);
        Assert.False(page.Panel!.Body.IsKeyboardFocusWithin);
        Assert.Equal(Kinds(beside.Root), Kinds(Saved().Root));

        // One that runs goes on, in the place that the layout has for it.
        var ended = Ended;
        _window.FloatOrDock(page.Panel);
        Settle();
        var floating = Saved();
        Assert.Equal((own, "Project"), (Assert.Single(floating.Floating), Kinds(floating.Root)));
        Restore(beside);
        Settle();
        Assert.Equal(Kinds(beside.Root), Kinds(Saved().Root));
        Restore(floating);
        Settle();
        Assert.Same(page, Assert.Single(_window.WorkPanels).App);
        Assert.True(page.Panel.Floating!.IsVisible);
        // Also when it is in another view: there it stays.
        _window.NewWorkTab();
        Settle();
        Restore(beside);
        Settle();
        Assert.Equal("Project", Kinds(Saved().Root));
        Assert.Same(page, Assert.Single(_window.Work[0].Panels).App);
        Assert.Equal(ended, Ended);

        // There are never two of it, and one that is not there leaves no gap.
        _window.LoadLayout(Write(beside with { Floating = [own] }), true);
        Assert.Equal("Invalid workspace.", _window.Word.Text);
        _window.CloseWorkTab(0);
        Settle();
        _frame.Desk.OwnApps.Clear();
        Restore(beside);
        Settle();
        Assert.Empty(_window.WorkPanels);
        Assert.True(_window.Primary.IsVisible);
    });

    [Fact]
    public void A_project_opens_with_the_app_that_it_was_closed_with() => With(() =>
    {
        void Again()
        {
            Assert.True(_window.CloseProject());
            Settle();
            Assert.True(_frame.Open(Path.Combine(_folder, "Office.knxproj")));
        }
        Assert.True(_frame.Open(ExampleFile("Office")));
        Settle();
        var first = _window.Start(OwnApp())!;
        Settle();
        Again();
        // Before it is started it can be closed, as any other.
        Assert.True(Assert.Single(_window.WorkPanels).App is { IsWaiting: true } waiting && waiting != first);
        Settle();
        Assert.True(Assert.Single(_window.WorkPanels).App is { HasFailed: false, UI.IsVisible: true });
        // In a view that is not shown it waits until that is.
        _window.NewWorkTab();
        Settle();
        Again();
        Settle();
        Assert.Equal((2, 1), (_window.WorkCount, _window.WorkIndex));
        Assert.Equal("Project, Test app", string.Join(", ", _window.PanelsOf(_window.Work[0]).Split(", ").Order()));
        Assert.Empty(_window.Work.SelectMany(w => w.Panels));
        _window.SwitchWorkTab(0);
        Settle();
        var page = Assert.Single(_window.WorkPanels).App!;
        Assert.True(page.UI!.IsVisible);
        // One that was closed does not come back, also when its view was not shown then.
        _window.SwitchWorkTab(1);
        Settle();
        _window.Close(page.Package);
        Settle();
        Again();
        _window.SwitchWorkTab(0);
        Settle();
        Assert.Empty(_window.WorkPanels);
    });

    [Fact]
    public void An_app_comes_back_in_the_window_that_it_was_in() => On(() =>
    {
        void Launch()
        {
            _frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache"));
            _frame.Show();
            Settle();
            OwnApp();
            _frame.RestorePrevious();
            Settle();
        }
        Launch();
        Assert.True(_frame.Open(ExampleFile("Office")));
        _window.NewWorkTab();
        Settle();
        var other = Pull(_frame.Strip[1]);
        // An app that runs stays in its window, wherever its view goes.
        Assert.NotNull(other.Current.Start(other.Current.Runtime.Packages.Single()));
        Settle();
        (other.Left, other.Top) = (120, 90);
        _frame.CloseAll();
        Settle();
        Launch();
        var windows = _frame.Desk.Windows.ToList();
        Assert.Equal(2, windows.Count);
        var with = Assert.Single(windows, w => w.Left is > 118 and < 122);
        Assert.True(Assert.Single(with.Current.WorkPanels).App is { IsWaiting: false, UI.IsVisible: true });
        Assert.Empty(windows.Single(w => w != with).Current.WorkPanels);
        _frame.CloseAll();
        Settle();
    });

    [Fact]
    public void A_layout_closes_the_gap_of_what_goes()
    {
        PaneLayout Of(string kind) => new(kind);
        var tabs = new PaneLayout("Tabs", Tabs: [Of("App/A"), Of("Project"), Of("Trades")], Selected: 2);
        Assert.Equal(("(Project Trades)", 1), (Kinds(tabs.Without(k => k == "App/A")!), tabs.Without(k => k == "App/A")!.Selected));
        Assert.Equal("Trades", tabs.Without(k => k != "Trades")!.Kind);
        var split = new PaneLayout("Rows", 0.3, new("Columns", 0.5, Of("App/A"), Of("App/B")), tabs);
        Assert.Equal("[App/B (Project Trades)]", Kinds(split.Without(k => k == "App/A")!));
        Assert.Null(split.Without(_ => true));
        // What was empty stays so. What has become empty shows the project.
        var none = new SavedWorkspace(Of("Empty"), []);
        Assert.Equal("Empty", none.Without(_ => true).Root.Kind);
        var alone = none with { Floating = ["App/A"], Bounds = [new(1, 2, 3, 4, false)] };
        Assert.Equal("Project", alone.Without(_ => true).Root.Kind);
        var two = alone with { Floating = ["App/A", "Trades"], Bounds = [null, new(1, 2, 3, 4, false)] };
        var left = two.Without(k => k == "App/A");
        Assert.Equal(("Empty", "Trades", 3), (left.Root.Kind, Assert.Single(left.Floating), Assert.Single(left.Bounds!)!.Width));
    }

    /// <summary>Presses the cross in the head of its panel.</summary>
    private void CloseApp(AppPage page)
    {
        Click(Below(page.Panel!.Body).OfType<ToolButton>().Single(b => Equals(b.ToolTip, "Close panel")));
        Settle();
    }

    [Fact]
    public void The_help_of_an_app_is_in_the_head_of_its_panel() => With(() =>
    {
        Open();
        // A help file of this kind is shown by the program itself, all others by what the desktop has for them.
        var file = TestApps.Pack(_folder, "app", TestApps.Manifest().Replace("help-en.html", "help-en.chm", StringComparison.Ordinal));
        using (var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Update))
        using (var to = zip.CreateEntry("Help/help-en.chm").Open()) to.Write(HelpTests.Sample());
        var page = _window.Start(_window.Add(file)!)!;
        Settle();
        var panel = page.Panel!;
        var help = Below(panel.Body).OfType<ToolButton>().Single(b => Equals(b.ToolTip, "Help of this app"));
        // It belongs to the panel, so it is not among what the app itself shows.
        Assert.False(page.Content.IsAncestorOf(help));
        Assert.DoesNotContain(Below(page.Content).OfType<ToolButton>(), b => b.Content is "Help" or "Close" or "Settings…");
        InWindow<Help.HelpWindow>(() => Click(help), w => Assert.True(w.IsVisible));
    });

    [Fact]
    public void An_app_that_fails_says_so_and_can_be_closed() => With(() =>
    {
        Open();
        var app = App();
        File.Delete(Directory.GetFiles(app.Folder, "*.dll", SearchOption.AllDirectories).Single(f => Path.GetFileName(f).Equals("TestApp.dll", StringComparison.OrdinalIgnoreCase)));
        var page = _window.Start(app)!;
        Settle();
        Assert.True(page.HasFailed);
        Assert.True(page.IsShown);
        CaptureDemo(_frame, "app-error");
        Assert.Contains(Below(page.Content).OfType<TextBlock>(), t => t.IsVisible && t.Text.Contains("TestApp", StringComparison.OrdinalIgnoreCase));
        CloseApp(page);
        Assert.Empty(_window.WorkPanels);
        Assert.False(page.IsOpen);
    });

    [Fact]
    public void Keys_close_the_panel_of_an_app_and_not_the_view() => With(() =>
    {
        Open();
        _window.NewWorkTab();
        var (app, _, panel) = StartApp();
        Chord(WKey, ControlKey);
        Assert.Equal(2, _window.WorkCount);
        Assert.Empty(_window.WorkPanels);
        var page = _window.Start(app)!;
        Settle();
        Chord(EnterKey, ControlKey, ShiftKey);
        Assert.NotNull(page.Panel!.Floating);
        Chord(F4Key, ControlKey);
        Assert.Equal(2, _window.WorkCount);
        Assert.False(page.IsOpen);
        _window.Tree.Focus();
        Chord(WKey, ControlKey);
        Assert.Equal(1, _window.WorkCount);
    });

    [Fact]
    public void The_app_that_is_used_is_that_of_the_active_panel() => With(() =>
    {
        var model = Open();
        var (_, page, panel) = StartApp();
        string Active() => model.CurrentApp;
        Assert.Equal(page.Package.AppId, Active());
        _window.FocusPanel(_window.ProjectPanel);
        Settle();
        Assert.Equal("", Active());
        _window.FocusPanel(panel);
        Settle();
        Assert.Equal(page.Package.AppId, Active());
        _window.NewWorkTab();
        Settle();
        Assert.Equal("", Active());
        _window.SwitchWorkTab(0);
        _window.FocusPanel(panel);
        Settle();
        Assert.Equal(page.Package.AppId, Active());
    });

    [Fact]
    public void An_app_gets_its_keys_before_the_program() => With(() =>
    {
        var model = Open();
        var (_, page, panel) = StartApp();
        var (saved, seen) = (0, 0);
        KeyEventHandler own = (_, e) => { if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { saved++; e.Handled = true; } };
        page.UI!.KeyDown += own;
        _frame.AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler((_, e) => { if (e.Key == Key.K) seen++; }), true);
        Second.Name = "Changed";
        Settle();
        Below(page.UI).OfType<Button>().First(b => b.Focusable).Focus();
        Chord(SKey, ControlKey);
        Assert.Equal(1, saved);
        Assert.True(model.File.IsChanged);
        // What it has no use for is for the program, once.
        Chord('K', ControlKey);
        Assert.Equal(1, seen);
        Assert.True(Catalog.IsVisible);
        _window.FloatOrDock(panel);
        Settle();
        Below(page.UI).OfType<Button>().First(b => b.Focusable).Focus();
        Chord(SKey, ControlKey);
        Assert.Equal(2, saved);
        Assert.True(model.File.IsChanged);
        Chord('T', ControlKey);
        Assert.Equal(2, _window.WorkCount);
    });

    [Fact]
    public void An_app_goes_on_when_its_view_goes_to_another_window() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        Settle();
        var (_, page, panel) = StartApp();
        var view = _frame.Tabs.First(t => t.Work.Any(w => w.Panels.Contains(panel)));
        // The only view of a project takes the project along.
        Assert.True(_frame.Open(ExampleFile("Garage")));
        Settle();
        var ended = Ended;
        var other = _frame.Detach(view.Work[0], null);
        Settle();
        Assert.NotNull(other);
        Assert.True(page.IsShown);
        Assert.Same(other, Window.GetWindow(page.UI!));
        Assert.Equal(ended, Ended);
        // One of several views goes alone. The app stays with the project.
        view.NewWorkTab();
        Settle();
        var third = other!.Detach(view.Work[0], null);
        Settle();
        Assert.NotNull(third);
        Assert.Equal(ended, Ended);
        Assert.True(page.IsOpen);
        Assert.Same(other, Window.GetWindow(page.UI!));
    });
}
