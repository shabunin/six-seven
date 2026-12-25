using System.Windows.Interop;
using SixSeven.Core.Sessions;
using WorkPage = SixSeven.Host.ProjectView.WorkPage;
using WorkPanel = SixSeven.Host.ProjectView.WorkPanel;

namespace SixSeven.Host.Tests;

// Panels in windows of their own, and the way from there to the tabs in the header.
public sealed partial class WindowTests
{
    private static Portable.Windows.Window NativeOf(Window w) => Portable.Windows.Window.Find(new WindowInteropHelper(w).Handle)!;

    private static void Point(Window w, Point at)
    {
        Portable.Windows.Mouse.Move(NativeOf(w), (int)at.X, (int)at.Y);
        Settle();
    }

    private static bool IsTipOpen => Roots().Any(r => Below(r).OfType<ToolTip>().Any(t => t.IsOpen));

    /// <summary>What Windows calls the part of a window at this point, see <see cref="PartAt(FrameworkElement, double, double)"/>.</summary>
    private static int PartOf(FrameworkElement of, double x, double y)
    {
        var at = of.PointToScreen(new(x, y));
        return (int)NativeOf(Window.GetWindow(of)!).Send(HitTest, 0, Portable.Windows.Window.Pair((int)at.X, (int)at.Y));
    }
    private static int PartOf(FrameworkElement of) => PartOf(of, of.ActualWidth / 2, of.ActualHeight / 2);

    /// <summary>A panel in a window of its own that covers nothing of the header.</summary>
    private WorkPanel Float(string kind)
    {
        var panel = _window.OpenPanel(kind);
        _window.FloatOrDock(panel);
        (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left + 150, _frame.Top + 130);
        Settle();
        return panel;
    }

    /// <summary>Where a panel in a window of its own is held: the free part of its heading.</summary>
    private Point Handle(WorkPanel panel) => panel.Head.PointToScreen(new(panel.Head.ActualWidth / 2 + 12 * (_grips++ % 4), panel.Head.ActualHeight / 2));
    /// <summary>Each time it is held at another point, for two quick presses at the same one are a double click.</summary>
    private int _grips;
    private static Point MiddleOf(WorkPage page) => Place(TabOf(page));
    /// <summary>One of the marks that show where the panel in the hand can be put.</summary>
    private Point Mark(string arrow) => Place(Below(_window.Hints).OfType<TextBlock>().First(t => t.Text == arrow));
    private static ToolButton HeadButton(WorkPanel panel, string tip) => Below(panel.Head).OfType<ToolButton>().First(b => (b.ToolTip as string)?.StartsWith(tip, StringComparison.Ordinal) == true);

    /// <summary>
    /// The panel goes back into the main window, and with it what the tip belongs to. The tip still knew only the window that was closed,
    /// asked it where the mouse is, and the user read "Success" in a box for errors.
    /// </summary>
    [Fact]
    public void A_tooltip_does_not_ask_a_window_that_is_closed() => With(() =>
    {
        Open();
        var panel = _window.OpenPanel("Catalog");
        _window.FloatOrDock(panel);
        Settle();
        var window = panel.Floating!;
        Point(window, Place(panel.Grip!));
        Until(() => IsTipOpen);
        window.Close();
        Settle();
        Assert.Null(panel.Floating);
        for (var i = 0; i < 4; i++) Point(_frame, _frame.PointToScreen(new(500 + 20 * i, 400)));
        Assert.False(IsTipOpen);
    });

    [Fact]
    public void The_heading_of_a_detached_panel_is_the_title_of_its_window() => With(() =>
    {
        Open();
        var panel = _window.OpenPanel("Catalog");
        Settle();
        var (home, usual, low) = ((Panel)panel.Head.Parent, panel.Head.Background, panel.Head.ActualHeight);
        _window.FloatOrDock(panel);
        Settle();
        var window = panel.Floating!;
        var (head, native) = (panel.Head, NativeOf(window));
        CaptureDemo(window, "detached");
        // There is nothing above it, neither of the system nor of ours. It goes over all of the window, and is as high as that of any panel.
        Assert.True(native.HasOwnTitle);
        Assert.Equal(window.Corner, head.PointToScreen(new()));
        Assert.Equal((window.All.ActualWidth, _window.ProjectHead.ActualHeight), (head.ActualWidth, head.ActualHeight));
        Assert.Equal("Catalog  —  Sample", window.Title);
        // It has the colours of the title of the main window.
        Assert.Same(_window.TabBar.Background, head.Background);
        var name = Below(head).OfType<TextBlock>().First(t => t.Text == "Catalog");
        Assert.Same(_window.BrandTitle.Foreground, name.Foreground);
        // No part of it is for the system, and the window is sized by its edges.
        Assert.Equal([1, 1, 1], new[] { PartOf(head), PartOf(name), PartOf(HeadButton(panel, "Close panel")) });
        var (w, h) = (window.All.ActualWidth, window.All.ActualHeight);
        if (OperatingSystem.IsLinux())
            Assert.Equal([10, 11, 12, 13, 14, 15, 16, 17],
                new[] { PartOf(window.All, 1, h / 2), PartOf(window.All, w - 1, h / 2), PartOf(window.All, w / 2, 1), PartOf(window.All, 1, 1), PartOf(window.All, w - 1, 1), PartOf(window.All, w / 2, h - 1), PartOf(window.All, 1, h - 1), PartOf(window.All, w - 1, h - 1) });
        // Its button puts it back, and it is as it was.
        Click(HeadButton(panel, "Float or dock"));
        Settle();
        Assert.True(panel.IsDocked && panel.Body.IsVisible);
        Assert.False(window.IsVisible);
        Assert.Same(head, home.Children[0]);
        Assert.Equal((usual, low), (head.Background, head.ActualHeight));
        Assert.Same(_window.TryFindResource("Theme.OnPanelHead"), name.Foreground);
        // So do two clicks, and they take it out as well.
        ClickAt(Place(panel.Grip), 2);
        Settle();
        window = panel.Floating!;
        Assert.True(window.IsVisible);
        ClickAt(Handle(panel), 2);
        Settle();
        Assert.True(panel.IsDocked);
        // Who closes the window goes on in the panel. The cross closes the panel.
        _window.FloatOrDock(panel);
        Settle();
        panel.Floating!.Close();
        Settle();
        Assert.True(panel.IsDocked && panel.Body.IsVisible && panel.Body.IsKeyboardFocusWithin);
        Assert.Same(head, home.Children[0]);
        _window.FloatOrDock(panel);
        Settle();
        window = panel.Floating!;
        Click(HeadButton(panel, "Close panel"));
        Settle();
        Assert.False(window.IsVisible);
        Assert.Empty(_window.WorkPanels);
    });

    [Fact]
    public void The_icons_of_a_title_have_its_colour_and_those_of_its_menu_do_not() => With(() =>
    {
        Open();
        var panel = _window.OpenPanel("Catalog");
        Settle();
        static System.Windows.Media.ImageSource Seen(Glyph icon) => ((Image)icon.Child!).Source;
        Glyph[] OfHead() => [.. Below(panel.Head).OfType<Glyph>().Where(g => g.IsVisible)];
        Glyph[] OfMenu(Point at)
        {
            ClickAt(at, button: 1);
            Settle(300);
            Glyph[] all = [.. Roots().SelectMany(Below).OfType<ContextMenu>().SelectMany(Below).OfType<Glyph>().Where(g => g.IsVisible)];
            Press(27);
            Settle();
            Assert.NotEmpty(all);
            return all;
        }
        Assert.All(OfHead(), g => Assert.Same(Icons.Seen(g.Source!), Seen(g)));
        Assert.All(OfMenu(Place(panel.Grip)), g => Assert.Same(Icons.Seen(g.Source!), Seen(g)));
        _window.FloatOrDock(panel);
        Settle();
        // Its name, the arrow beside it, and the buttons.
        Assert.True(OfHead().Length >= 4);
        Assert.All(OfHead(), g => Assert.Same(Icons.Seen(g.Source!, GlyphLook.OnTop), Seen(g)));
        Assert.All(OfMenu(Handle(panel)), g => Assert.Same(Icons.Seen(g.Source!), Seen(g)));
        _window.FloatOrDock(panel);
        Settle();
        Assert.All(OfHead(), g => Assert.Same(Icons.Seen(g.Source!), Seen(g)));
    });

    [Fact]
    public void The_tip_and_the_menu_of_a_name_are_not_written_as_strongly_as_the_name() => With(() =>
    {
        Open();
        var panel = _window.OpenPanel("Catalog");
        Settle();
        var name = Below(panel.Head).OfType<ToolButton>().First(b => b.HasList);
        Assert.Equal(FontWeights.SemiBold, name.FontWeight);
        Point(_frame, Place(name));
        Until(() => IsTipOpen);
        Assert.All(Roots().SelectMany(Below).OfType<ToolTip>().Where(t => t.IsOpen), t => Assert.Equal(FontWeights.Normal, t.FontWeight));
        Click(name);
        Settle(300);
        Assert.Equal(FontWeights.Normal, Roots().SelectMany(Below).OfType<ContextMenu>().Single(m => m.IsOpen).FontWeight);
        Press(27);
    });

    [Fact]
    public void The_menu_of_a_heading_has_what_a_window_can_do() => With(() =>
    {
        Open();
        var panel = Float("Catalog");
        var window = panel.Floating!;
        void Choose(string name)
        {
            ClickAt(Handle(panel), button: 1);
            Settle(300);
            Click(OpenItem(name));
            Settle();
        }
        Choose("Maximize");
        Assert.Equal(WindowState.Maximized, window.WindowState);
        Choose("Restore");
        Assert.Equal(WindowState.Normal, window.WindowState);
        Choose("Minimize");
        Assert.Equal(WindowState.Minimized, window.WindowState);
        window.WindowState = WindowState.Normal;
        Settle();
        Choose("Dock in Project");
        Assert.True(panel.IsDocked);
        // It stands in the main window now, and that has buttons for this.
        ClickAt(Place(panel.Grip), button: 1);
        Settle(300);
        Assert.DoesNotContain(Roots().SelectMany(Below).OfType<MenuItem>(), m => m is { IsVisible: true, Header: "Maximize" or "Minimize" });
        Click(OpenItem("Close Panel"));
        Settle();
        Assert.Empty(_window.WorkPanels);
    });

    [Theory, InlineData("Project"), InlineData("Topology")]
    public void The_heading_of_a_panel_with_a_tree_goes_over_its_table_too(string kind) => With(() =>
    {
        Open();
        var panel = kind == "Project" ? _window.ProjectPanel : _window.OpenPanel(kind);
        Settle();
        var (home, docked) = ((Panel)panel.Head.Parent, panel.Head.ActualWidth);
        _window.FloatOrDock(panel);
        Settle();
        var window = panel.Floating!;
        CaptureDemo(window, "detached-" + kind);
        Assert.True(docked < 400);
        Assert.Equal(window.All.ActualWidth, panel.Head.ActualWidth);
        // The button with the name is no longer than its name.
        Assert.InRange(Below(panel.Head).OfType<ToolButton>().First(b => b.HasList).ActualWidth, 40, 200);
        // It is not cut off where the sheet had its end.
        Assert.Null(panel.Head.Clip);
        Assert.Equal(1, PartOf(panel.Head));
        ClickAt(Handle(panel), 2);
        Settle();
        Assert.True(panel.IsDocked);
        Assert.Same(panel.Head, home.Children[0]);
        Assert.Equal(docked, panel.Head.ActualWidth);
    });

    [Fact]
    public void The_name_of_the_window_of_a_panel_tells_its_view_and_its_section() => With(() =>
    {
        Open();
        var panel = Float("Catalog");
        _window.FloatOrDock(_window.ProjectPanel);
        Settle();
        var project = _window.ProjectPanel.Floating!;
        Assert.Equal("Project  —  Sample", project.Title);
        _window.SetTreePart(Part.Topology);
        Settle();
        Assert.Equal("Topology  —  Sample", project.Title);
        // Another view gives this one a number.
        _window.NewWorkTab();
        Settle();
        Assert.Equal(("Catalog  —  Sample  (1)", "Topology  —  Sample  (1)"), (panel.Floating!.Title, project.Title));
    });

    [Fact]
    public void A_detached_panel_goes_to_the_tab_of_another_view() => With(() =>
    {
        Open();
        var first = _window.Work[0];
        _window.NewWorkTab();
        var second = _window.Work[1];
        _window.SwitchWorkTab(0);
        Settle();
        var panel = Float("Catalog");
        panel.Catalog!.Search.Text = "switch";
        var window = panel.Floating!;
        var press = Hold(window, Handle(panel));
        press(MiddleOf(second));
        // Its window is in the hand, and the tab shows that it would go there. The window lies below the header, so the tabs are seen.
        Assert.Null(_window.HeldPicture);
        Assert.True(window.IsVisible);
        Assert.Equal(_window.TabBar.PointToScreen(new(0, _window.TabBar.ActualHeight)).Y, window.Corner.Y, 1.0);
        Assert.NotNull(TabOf(second).Inner);
        Assert.Null(TabOf(first).Inner);
        CaptureDemo(_frame, "detached-over-tab");
        LetGo(window, MiddleOf(second));
        Assert.Null(TabOf(second).Inner);
        Assert.Equal(1, _window.WorkIndex);
        Assert.False(window.IsVisible);
        Assert.True(panel.IsDocked && panel.Body.IsVisible);
        Assert.Same(panel, Assert.Single(second.Panels));
        Assert.Empty(first.Panels);
        Assert.Equal("switch", panel.Catalog.Search.Text);
        Assert.True(panel.Body.IsKeyboardFocusWithin);
        Assert.Equal(("Project", "Catalog, Project"), (_window.PanelsOf(first), _window.PanelsOf(second)));
        // On the tab of its own view it goes into the main window there.
        _window.FloatOrDock(panel);
        (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left + 150, _frame.Top + 130);
        Settle();
        window = panel.Floating;
        Hold(window, Handle(panel))(MiddleOf(second));
        LetGo(window, MiddleOf(second));
        Assert.True(panel.IsDocked && panel.Body.IsVisible);
        Assert.Equal(1, _window.WorkIndex);
    });

    [Fact]
    public void A_panel_gets_a_view_of_its_own_beside_the_tabs() => With(() =>
    {
        Open();
        var panel = Float("Diagnostics");
        var window = panel.Floating!;
        var free = _window.NewTabButton.PointToScreen(new(_window.NewTabButton.ActualWidth + 90, 14));
        var tabs = _window.ProjectBar.Children.Count;
        Hold(window, Handle(panel))(free);
        Assert.Equal(tabs + 1, _window.ProjectBar.Children.Count);
        CaptureDemo(_frame, "detached-new-view");
        LetGo(window, free);
        Assert.Equal(2, _window.WorkCount);
        Assert.Equal(1, _window.WorkIndex);
        Assert.Equal("Diagnostics", _window.PanelsOf(_window.Work[1]));
        Assert.Same(_window.DockRoot, panel.Body.Parent);
        Assert.Equal(2, _window.ProjectBar.Children.Count);
        // One that stands in the main window goes the same way.
        _window.SwitchWorkTab(0);
        var docked = _window.OpenPanel("Catalog");
        Settle();
        free = _window.NewTabButton.PointToScreen(new(_window.NewTabButton.ActualWidth + 90, 14));
        Drag(Place(docked.Grip), free);
        Settle();
        Assert.Equal(3, _window.WorkCount);
        Assert.Equal(["Project", "Diagnostics", "Catalog"], _window.Work.Select(_window.PanelsOf));
        Assert.Same(docked, Assert.Single(_window.WorkPanels));
    });

    [Theory, InlineData(true), InlineData(false)]
    public void A_tab_opens_when_a_panel_is_held_over_it(bool isDetached) => With(() =>
    {
        Open();
        _window.NewWorkTab();
        Settle();
        var groups = _window.OpenPanel("Group Addresses", Dock.Top);
        _window.SwitchWorkTab(0);
        Settle();
        var (first, second) = (_window.Work[0], _window.Work[1]);
        var panel = isDetached ? Float("Catalog") : _window.OpenPanel("Catalog");
        Settle();
        var by = isDetached ? panel.Floating! : (Window)_frame;
        var press = Hold(by, isDetached ? Handle(panel) : Place(panel.Grip));
        press(MiddleOf(second));
        Assert.Equal(0, _window.WorkIndex);
        Until(() => _window.WorkIndex == 1);
        Settle();
        // Now it can have an exact place there.
        Assert.True(groups.Body.IsVisible);
        Assert.Equal(isDetached, panel.Floating?.IsVisible == true);
        press(Place(groups.Body) + new Vector(60, 40));
        var right = Mark("→");
        press(right);
        Assert.True(_window.Hints.IsVisible);
        CaptureDemo(_frame, "held-over-view");
        LetGo(by, right);
        Assert.Null(panel.Floating);
        Assert.Equal(1, _window.WorkIndex);
        Assert.Equal([groups, panel], second.Panels);
        Assert.Same(groups.Body.Parent, panel.Body.Parent);
        Assert.Equal(2, Grid.GetColumn(panel.Body));
        // The other view was written down with it, and has it no more.
        Assert.Empty(first.Panels);
        _window.SwitchWorkTab(0);
        Settle();
        Assert.Same(_window.DockRoot, _window.Primary.Parent);
        Assert.Equal(("Project", "Group Addresses, Catalog, Project"), (_window.PanelsOf(first), _window.PanelsOf(second)));
    });

    [Theory, InlineData(true), InlineData(false)]
    public void Escape_brings_a_panel_back_to_its_view(bool isDetached) => With(() =>
    {
        Open();
        _window.NewWorkTab();
        _window.SwitchWorkTab(0);
        Settle();
        var panel = isDetached ? Float("Catalog") : _window.OpenPanel("Catalog");
        Settle();
        var by = isDetached ? panel.Floating! : (Window)_frame;
        var (place, corner) = (panel.Body.Parent, panel.Floating?.Corner);
        var press = Hold(by, isDetached ? Handle(panel) : Place(panel.Grip));
        press(MiddleOf(_window.Work[1]));
        Until(() => _window.WorkIndex == 1);
        Settle();
        Press(27);
        Settle();
        Assert.Equal(0, _window.WorkIndex);
        Assert.Null(_window.HeldPicture);
        Assert.False(_window.Hints.IsVisible);
        Assert.All(_window.Work, p => Assert.Null(TabOf(p).Inner));
        Assert.Same(place, panel.Body.Parent);
        Assert.Equal(corner, panel.Floating?.Corner);
        Assert.True(panel.Body.IsVisible);
        Assert.Null(System.Windows.Input.Mouse.OverrideCursor);
        LetGo(by, MiddleOf(_window.Work[1]));
        Assert.Equal(0, _window.WorkIndex);
        Assert.Same(panel, Assert.Single(_window.WorkPanels));
        if (isDetached) return;
        // Let go where nothing takes it, it goes back as well. A window can be left anywhere.
        press = Hold(by, Place(panel.Grip));
        press(MiddleOf(_window.Work[1]));
        Until(() => _window.WorkIndex == 1);
        var nowhere = Place(_window.SaveQuick);
        press(nowhere);
        LetGo(by, nowhere);
        Assert.Equal(0, _window.WorkIndex);
        Assert.Same(place, panel.Body.Parent);
    });

    [Fact]
    public void The_window_of_a_panel_goes_with_the_mouse() => With(() =>
    {
        Open();
        _window.NewWorkTab();
        _window.SwitchWorkTab(0);
        Settle();
        var panel = Float("Catalog");
        var window = panel.Floating!;
        // Beside the marks it is only put to another place. They are seen over it.
        var (corner, held) = (window.Corner, Handle(panel));
        var press = Hold(window, held);
        press(held + new Vector(40, 30));
        Assert.Equal(corner + new Vector(40, 30), window.Corner);
        Assert.NotSame(_window.DockHints, _window.Hints);
        Assert.Equal(5, _window.Hints.Children.Count);
        Assert.InRange((_window.Hints.PointToScreen(new()) - _window.DockRoot.PointToScreen(new())).Length, 0, 1);
        LetGo(window, held + new Vector(40, 30));
        Assert.Same(window, panel.Floating);
        Assert.Equal(corner + new Vector(40, 30), window.Corner);
        Assert.Same(_window.DockHints, _window.Hints);
        Assert.False(_window.DockHints.IsVisible);
        // The button with its name moves it too, and shows its menu only when it is pressed.
        var name = Below(panel.Head).OfType<ToolButton>().First(b => b.HasList);
        held = Place(name);
        press = Hold(window, held);
        press(held + new Vector(-25, 15));
        LetGo(window, held + new Vector(-25, 15));
        Assert.Equal(corner + new Vector(15, 45), window.Corner);
        Assert.DoesNotContain(Roots().SelectMany(Below), e => e is ContextMenu);
        Click(name);
        Settle(300);
        Assert.True(OpenItem("Dock in Project").IsVisible);
        Press(27);
        Settle();
        // Out of the main window as well.
        var there = _frame.PointToScreen(new(_frame.ActualWidth + 60, 300));
        held = Handle(panel);
        corner = window.Corner;
        press = Hold(window, held);
        press(there);
        Assert.Same(_window.DockHints, _window.Hints);
        LetGo(window, there);
        Assert.Same(window, panel.Floating);
        Assert.Equal(corner + (there - held), window.Corner);
        // On a mark it goes into the main window.
        press = Hold(window, Handle(panel));
        press(Place(_window.Primary) + new Vector(70, 50));
        press(Mark("←"));
        Assert.Equal(6, _window.Hints.Children.Count);
        CaptureDemo(Window.GetWindow(_window.Hints)!, "marks");
        LetGo(window, Mark("←"));
        Assert.True(panel.IsDocked && panel.Body.IsVisible);
        Assert.Equal((0, 2), (Grid.GetColumn(panel.Body), Grid.GetColumn(_window.Primary)));
        // With another view that was opened on the way it belongs to that one.
        panel = Float("Topology");
        window = panel.Floating!;
        press = Hold(window, Handle(panel));
        press(MiddleOf(_window.Work[1]));
        Until(() => _window.WorkIndex == 1);
        there += new Vector(30, 120);
        press(there);
        LetGo(window, there);
        Assert.Equal(1, _window.WorkIndex);
        Assert.Same(panel, Assert.Single(_window.WorkPanels));
        Assert.True(window.IsVisible);
        Assert.Equal(("Catalog, Project", "Project, Topology"), (_window.PanelsOf(_window.Work[0]), _window.PanelsOf(_window.Work[1])));
        _window.SwitchWorkTab(0);
        Settle();
        Assert.False(window.IsVisible);
    });

    [Fact]
    public void A_window_as_large_as_the_screen_gets_its_size_again_in_the_hand() => With(() =>
    {
        Open();
        var panel = Float("Catalog");
        var window = panel.Floating!;
        var (corner, size) = (window.Corner, window.RenderSize);
        window.WindowState = WindowState.Maximized;
        Settle();
        Assert.True(window.ActualWidth > size.Width);
        var press = Hold(window, Handle(panel));
        var there = _frame.PointToScreen(new(700, 500));
        press(there);
        Assert.Equal((WindowState.Normal, size), (window.WindowState, window.RenderSize));
        // The mouse is at the same part of its heading.
        Assert.InRange(panel.Head.PointFromScreen(there).X, panel.Head.ActualWidth * 0.45, panel.Head.ActualWidth * 0.6);
        Assert.InRange(panel.Head.PointFromScreen(there).Y, 0, panel.Head.ActualHeight);
        // Put back it is as large as before, and it still knows its place without that.
        Press(27);
        Settle();
        Assert.Equal(WindowState.Maximized, window.WindowState);
        LetGo(window, there);
        window.WindowState = WindowState.Normal;
        Settle();
        Assert.Equal((corner, size), (window.Corner, window.RenderSize));
    });

    [Fact]
    public void An_app_goes_on_in_another_view() => With(() =>
    {
        Open();
        _window.NewWorkTab();
        _window.SwitchWorkTab(0);
        var (_, page, panel) = StartApp();
        var (app, ended) = (page.App, Ended);
        _window.FloatOrDock(panel);
        (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left + 150, _frame.Top + 130);
        Settle();
        var window = panel.Floating;
        Hold(window, Handle(panel))(MiddleOf(_window.Work[1]));
        LetGo(window, MiddleOf(_window.Work[1]));
        Assert.Equal(1, _window.WorkIndex);
        Assert.Same(panel, Assert.Single(_window.WorkPanels));
        Assert.Same(app, page.App);
        Assert.True(page.IsShown && page.UI!.IsVisible);
        Assert.Equal(ended, Ended);
    });

    [Fact]
    public void The_panel_of_the_project_goes_to_other_views_too() => With(() =>
    {
        Open();
        Select("1.1.2");
        _window.NewWorkTab();
        _window.RemovePanel(_window.ProjectPanel);
        _window.SwitchWorkTab(0);
        _window.OpenPanel("Catalog");
        _window.FloatOrDock(_window.ProjectPanel);
        Settle();
        var (first, second) = (_window.Work[0], _window.Work[1]);
        var window = _window.ProjectPanel.Floating!;
        (window.Left, window.Top) = (_frame.Left + 150, _frame.Top + 130);
        Settle();
        Hold(window, Place(_window.ProjectRest))(MiddleOf(second));
        // Every view has one, so it is not looked at first.
        Settle(700);
        Assert.Equal(0, _window.WorkIndex);
        LetGo(window, MiddleOf(second));
        Assert.Equal(1, _window.WorkIndex);
        Assert.False(first.Main.IsOpen);
        Assert.Same(_window.DockRoot, _window.Primary.Parent);
        Assert.Equal(("Catalog", "Project"), (_window.PanelsOf(first), _window.PanelsOf(second)));
        // A view that has one keeps it, and this one has it no more.
        _window.NewWorkTab();
        Settle();
        Assert.True(_window.Bring(_window.ProjectPanel, second));
        Settle();
        Assert.Equal(1, _window.WorkIndex);
        Assert.Equal(["Catalog", "Project", "No panels"], _window.Work.Select(_window.PanelsOf));
        // A new view shows what this one has shown.
        Select("1.1.1");
        Assert.True(_window.Bring(_window.ProjectPanel, null));
        Settle();
        Assert.Equal(3, _window.WorkIndex);
        Assert.Contains("1.1.1", (string)_window.TablePage.ToolTip);
        Assert.Equal(["Catalog", "No panels", "No panels", "Project"], _window.Work.Select(_window.PanelsOf));
    });

    [Fact]
    public void A_panel_goes_to_another_window_with_the_same_project() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        _window.NewWorkTab();
        Settle();
        var office = _window;
        var other = _frame.Detach(office.Work[1], _frame.PointToScreen(new(0, _frame.ActualHeight + 40)))!;
        Settle();
        Assert.True(other.Open(ExampleFile("Garage")));
        Settle();
        var twin = other.Tabs[0];
        Assert.NotSame(twin, other.Current);
        _frame.Activate();
        var panel = Float("Topology");
        panel.Project!.Query.Text = "Kitchen";
        Settle();
        var window = panel.Floating!;
        var press = Hold(window, Handle(panel));
        // Another project does not take it.
        press(MiddleOf(other.Current.Work[0]));
        Settle(700);
        Assert.Null(TabOf(other.Current.Work[0]).Inner);
        press(MiddleOf(twin.Work[0]));
        Assert.NotNull(TabOf(twin.Work[0]).Inner);
        Until(() => other.Current == twin);
        LetGo(window, MiddleOf(twin.Work[0]));
        Assert.Empty(office.WorkPanels);
        var there = Assert.Single(twin.WorkPanels);
        Assert.Equal(("Topology", "Kitchen"), (there.Kind, there.Project!.Query.Text));
        Assert.True(there.IsDocked && there.Body.IsVisible);
        Assert.False(window.IsVisible);
        // And back, to a side of the other panel.
        Drag(Place(there.Grip), office.Primary.PointToScreen(new(20, office.Primary.ActualHeight / 2)));
        Settle();
        Assert.Empty(twin.WorkPanels);
        there = Assert.Single(office.WorkPanels);
        Assert.Equal("Kitchen", there.Project!.Query.Text);
        Assert.Equal(0, Grid.GetColumn(there.Body));
        other.Close();
    });

    [Fact]
    public void A_panel_that_was_moved_is_in_its_new_view_at_the_next_start() => With(() =>
    {
        var path = ExampleFile("Office");
        Assert.True(_frame.Open(path));
        _window.OpenPanel("Messages", Dock.Bottom);
        _window.NewWorkTab();
        _window.SwitchWorkTab(0);
        Settle();
        var panel = Float("Catalog");
        var window = panel.Floating!;
        var press = Hold(window, Handle(panel));
        press(MiddleOf(_window.Work[1]));
        Until(() => _window.WorkIndex == 1);
        press(Place(_window.Primary));
        LetGo(window, Place(_window.Primary));
        Assert.True(PanelDock.Group(panel.Body) == PanelDock.Group(_window.Primary) && panel.IsDocked);
        Assert.True(_frame.CloseProject());
        Assert.True(_frame.Open(path));
        Settle();
        Assert.Equal(["Project, Messages", "Project, Catalog"], _window.Work.Select(_window.PanelsOf));
        _window.SwitchWorkTab(0);
        Settle();
        Assert.Equal("Messages", Assert.Single(_window.WorkPanels).Kind);
        Assert.True(_frame.CloseProject());
    });

    [Fact]
    public void The_menu_of_a_panel_moves_it_to_another_view() => With(() =>
    {
        Open();
        _window.NewWorkTab();
        _window.SwitchWorkTab(0);
        var panel = _window.OpenPanel("Catalog");
        Settle();
        Click(Below(panel.Body).OfType<ToolButton>().First(b => b.HasList));
        Settle(300);
        var to = OpenItem("Move to View");
        to.IsSubmenuOpen = true;
        Settle(300);
        CaptureDemo(_frame, "move-to-view");
        Click(OpenItem("Sample  (2):  Project"));
        Settle();
        Assert.Equal(1, _window.WorkIndex);
        Assert.Same(panel, Assert.Single(_window.WorkPanels));
        Assert.Empty(_window.Work[0].Panels);
        // In its own window it has the same.
        _window.FloatOrDock(panel);
        Settle();
        ClickAt(Handle(panel), button: 1);
        Settle(300);
        to = OpenItem("Move to View");
        to.IsSubmenuOpen = true;
        Settle(300);
        Click(OpenItem("New View"));
        Settle();
        Assert.Equal(["Project", "Project", "Catalog"], _window.Work.Select(_window.PanelsOf));
        Assert.Equal(2, _window.WorkIndex);
        Assert.True(panel.IsDocked && panel.Body.IsVisible);
    });

    [Fact]
    public void The_quick_menu_moves_a_panel_to_another_view() => With(() =>
    {
        Open();
        _window.NewWorkTab();
        _window.OpenPanel("Topology");
        _window.SwitchWorkTab(0);
        var panel = _window.OpenPanel("Catalog");
        Settle();
        Press(32, true);
        Type("move panel");
        QuickNow.Finish();
        Assert.Equal("Move Panel to Another View", ChosenOf(QuickNow));
        Press(EnterKey);
        QuickNow.Finish();
        // Each view is named, with what is in it.
        var views = QuickNow.Rows.Where(r => !r.IsHead).Select(r => r.Line!).ToList();
        Assert.Equal([("Sample  (2)", "Topology, Project"), ("New View", "")], views.Select(v => (v.Name, v.Details ?? "")));
        Press(EnterKey);
        Settle();
        Assert.False(QuickNow.IsOpen);
        Assert.Equal(1, _window.WorkIndex);
        Assert.Contains(panel, _window.WorkPanels);
        Assert.True(panel.Body.IsKeyboardFocusWithin);
    });
}
