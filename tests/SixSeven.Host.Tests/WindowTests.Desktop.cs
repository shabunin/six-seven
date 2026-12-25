using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    private string ExampleFile(string name, Stream? of = null)
    {
        var path = Path.Combine(_folder, name + ".knxproj");
        using var project = KnxProject.Open(of ?? SixSeven.Sdk.Tests.Sample.Zip());
        project.Information.SetAttributeValue("Name", name);
        project.Save(path);
        return path;
    }

    [Fact]
    public void Desktop_project_tabs_keep_independent_edits_bus_selection_and_undo() => With(() =>
    {
        var a = ExampleFile("Office");
        var b = ExampleFile("Workshop");
        Assert.True(_frame.Open(a));
        Settle();
        var office = _window;
        Select("1.1.2");
        Second.Name = "Office light";
        Settle();
        office.ArrangePanels(false);
        var addresses = Assert.Single(office.WorkPanels);
        addresses.Project!.Query.Text = "Kitchen";
        Assert.True(_frame.Open(b));
        Settle();
        var workshop = _window;
        Assert.NotSame(workshop, office);
        Assert.NotSame(workshop.Bus, office.Bus);
        Assert.Equal(2, _frame.Tabs.Count);
        Assert.Equal("Two channels", Second.Name);
        Assert.NotNull(workshop.SaveConflict(a));
        Second.Name = "Workshop light";
        Settle();
        Assert.True(_frame.Open(a));
        Settle();
        Assert.Equal(2, _frame.Tabs.Count);
        Assert.Same(office, _window);
        Assert.Equal("Kitchen", addresses.Project.Query.Text);
        Assert.Equal("Office light", Second.Name);
        Assert.Contains("1.1.2", (string)_window.TablePage.ToolTip);
        CaptureDemo(_frame, "tabs");
        Press(9, true);
        Assert.Same(workshop, _window);
        Assert.Equal("Workshop light", Second.Name);
        workshop.Model!.Project.UndoManager.Undo();
        Settle();
        Assert.Equal("Two channels", Second.Name);
        Press('1', true);
        Assert.Same(office, _window);
        Assert.Equal("Office light", Second.Name);
        Portable.Windows.HiddenHost.Answer = _ => 2; // Cancel
        try { Assert.False(_frame.CloseProject()); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        Assert.Equal(2, _frame.Tabs.Count);
        Click(office.SaveQuick);
        Settle();
        Assert.True(_frame.CloseProject());
        Assert.Same(workshop, _window);
        Assert.Single(_frame.Tabs);
        Assert.True(_frame.Open(a));
        Settle();
        Assert.Equal("Office light", Second.Name);
        Assert.Single(_window.WorkPanels);
        Assert.True(_frame.CloseProject());
        Assert.True(_frame.CloseProject());
        Assert.True(_window.StartPage.IsSelected);
    });

    [Fact]
    public void Desktop_floating_windows_follow_their_tab_and_restore_separate_bounds() => With(() =>
    {
        var path = ExampleFile("Office");
        Assert.True(_frame.Open(path));
        Settle();
        var office = _window;
        Window Float(double left, double top, double width, double height)
        {
            var panel = office.OpenPanel("Group Addresses", Dock.Top);
            office.FloatOrDock(panel);
            var window = panel.Floating!;
            window.Left = left;
            window.Top = top;
            window.Width = width;
            window.Height = height;
            Settle();
            return window;
        }
        var a = Float(40, 50, 630, 400);
        var b = Float(370, 220, 780, 510);
        Assert.True(_frame.Open(ExampleFile("Garage")));
        Settle();
        Assert.False(a.IsVisible);
        Assert.False(b.IsVisible);
        Assert.True(_frame.CloseProject());
        Settle();
        Assert.True(a.IsVisible && b.IsVisible);
        Assert.True(_frame.CloseProject());
        Assert.True(_frame.Open(path));
        Settle();
        Assert.Equal(2, _window.WorkPanels.Count);
        var first = _window.WorkPanels[0].Floating!;
        var second = _window.WorkPanels[1].Floating!;
        Assert.InRange(first.Left, 38, 42);
        Assert.InRange(first.Top, 48, 52);
        Assert.InRange(first.ActualWidth, 628, 632);
        Assert.InRange(second.Left, 368, 372);
        Assert.InRange(second.Top, 218, 222);
        Assert.InRange(second.ActualHeight, 508, 512);
        new WindowPlacement(-100000, 90000, 700, 500, false).Apply(first);
        Settle();
        Assert.True(SystemParameters.WorkArea.Contains(new Point(first.Left + 20, first.Top + 20)));
        Assert.True(_frame.CloseProject());
    });

    [Fact]
    public void Desktop_drag_shows_four_dock_targets_and_moves_the_actual_panel() => With(() =>
    {
        Open();
        _frame.Width = 1540;
        _frame.Height = 880;
        var panel = _window.OpenPanel("Group Addresses", Dock.Top);
        panel.Project!.Query.Text = "Kitchen";
        Settle();
        var target = _window.Primary;
        var native = Portable.Windows.Window.Find(new System.Windows.Interop.WindowInteropHelper(_frame).Handle)!;
        var from = Place(panel.Grip);
        var to = target.PointToScreen(new Point(target.ActualWidth - 35, target.ActualHeight / 2));
        // Pause with the button held so the preview has to survive a rendered frame.
        Portable.Windows.Mouse.Move(native, (int)from.X, (int)from.Y);
        Settle();
        Portable.Windows.Mouse.Press(native, 0, true, (int)from.X, (int)from.Y, Clock);
        Settle();
        try
        {
            Portable.Windows.Mouse.Move(native, (int)to.X, (int)to.Y);
            Settle(100);
            Assert.True(_window.DockHints.IsVisible);
            Assert.Equal(6, _window.DockHints.Children.Count);
            var preview = Assert.IsType<Border>(_window.DockHints.Children[0]);
            Assert.InRange(preview.ActualWidth, target.ActualWidth / 2 - 1, target.ActualWidth / 2 + 1);
            CaptureDemo(_frame, "dock");
        }
        finally { Portable.Windows.Mouse.Press(native, 0, false, (int)to.X, (int)to.Y, Clock); }
        Settle();
        Assert.False(_window.DockHints.IsVisible);
        Assert.Equal(2, Grid.GetColumn(panel.Body));
        Assert.Equal(0, Grid.GetRow(panel.Body));
        Assert.Equal("Kitchen", panel.Project.Query.Text);
        Assert.Single(panel.Project.List.Items.Cast<GroupAddressRow>());
        Drag(Place(panel.Grip), _frame.PointToScreen(new Point(_frame.ActualWidth + 32, 215)));
        Settle();
        Assert.True(panel.Floating?.IsVisible);
        Drag(Place(panel.Grip), target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight - 22)));
        Settle();
        Assert.Null(panel.Floating);
        Assert.Equal(2, Grid.GetRow(panel.Body));
        Assert.Equal("Kitchen", panel.Project.Query.Text);
    });

    [Fact]
    public void Desktop_tabs_keep_distinct_running_apps_and_main_window_bounds_across_restarts() => On(() =>
    {
        MainWindow Start()
        {
            var frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache"));
            frame.Show();
            Settle();
            return frame;
        }
        _frame = Start();
        var office = ExampleFile("Office");
        var garage = ExampleFile("Garage");
        Assert.True(_frame.Open(office));
        var app = App();
        var first = _window.Start(app)!;
        Settle();
        Assert.True(_frame.Open(garage));
        Settle();
        var other = Assert.Single(_window.Runtime.Packages);
        var second = _window.Start(other)!;
        Settle();
        Assert.NotSame(first.App, second.App);
        Assert.True(second.IsShown);
        Click("Office");
        Settle();
        Assert.True(first.IsShown, $"In front is {_frame.Current.Title}.");
        Assert.False(second.IsShown);
        Assert.Same(first, _window.Start(app));
        _frame.Width = 1080;
        _frame.Height = 730;
        _frame.Left = 80;
        _frame.Top = 46;
        Settle();
        _frame.Close();
        Settle();
        Assert.False(_frame.IsVisible);
        _frame = Start();
        Assert.InRange(_frame.ActualWidth, 1078, 1082);
        Assert.InRange(_frame.Left, 78, 82);
        Assert.InRange(_frame.Top, 44, 48);
        Assert.True(_window.StartPage.IsSelected);
        _frame.Close();
    });

    [Fact]
    public void Desktop_restores_the_main_window_and_keeps_old_layout_files_readable() => With(() =>
    {
        Open();
        _frame.Left = 76;
        _frame.Top = 46;
        _frame.Width = 1150;
        _frame.Height = 700;
        Settle();
        _window.SaveLayout();
        _frame.Width = 820;
        _frame.Left = 10;
        Settle();
        _window.LoadLayout();
        Settle();
        Assert.InRange(_frame.ActualWidth, 1148, 1152);
        Assert.InRange(_frame.Left, 74, 78);
        var path = Path.Combine(_folder, "settings", "workspace.json");
        File.WriteAllText(path, """{"Root":{"Kind":"Project"},"Floating":["Diagnostics"]}""");
        _window.LoadLayout();
        Settle();
        Assert.True(Assert.Single(_window.WorkPanels).Floating!.IsVisible);
        _window.ResetPanels();
    });

    /// <summary>Who opens and closes projects for hours must not have all of them in memory, and nothing may go on working for them.</summary>
    [Fact]
    public void What_is_closed_is_let_go() => With(() =>
    {
        var (first, second) = (ExampleFile("First"), ExampleFile("Second"));
        var closed = new List<(string What, WeakReference Thing)>();
        // The only project of the window, twice. The view stays and takes the next one.
        for (var i = 0; i < 2; i++) Visit(_frame, "the only project", null);
        // One in a tab beside another. Its view goes too.
        Assert.True(_frame.Open(first));
        Visit(_frame, "the second project", "its view");
        // A whole window.
        VisitWindow();
        Settle();
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Settle(50);
        }
        Assert.Empty(closed.Where(c => c.Thing.IsAlive).Select(c => c.What));

        // What is used here must not be held by a local variable of the test itself.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void Visit(MainWindow frame, string project, string? view)
        {
            Assert.True(frame.Open(second));
            Settle();
            var w = frame.Current;
            var devices = NodesOf(w.Tree).Where(n => n.Target is Device).ToList();
            foreach (var d in devices)
            {
                Assert.True(w.GoTo(d.Target!));
                w.ParametersPage.IsSelected = true;
                Settle();
            }
            w.Pages.SelectedItem = w.TablePage;
            Settle();
            // The overview has a card for each open project.
            w.SetOverview(true);
            Settle();
            closed.Add((project, new(w.Model!.File)));
            if (view != null) closed.Add((view, new(w)));
            Assert.True(frame.CloseTab(w));
            Settle();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void VisitWindow()
        {
            var frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache"));
            frame.Show();
            Settle();
            Visit(frame, "the project of another window", "the view of another window");
            frame.Close();
            closed.Add(("another window", new(frame)));
            Settle();
        }
    });

    /// <summary>A line that was chosen before must not take the choice back when it comes into sight again: the user would change another device than the one they went to.</summary>
    [Fact]
    public void The_tree_goes_to_the_device_that_is_wanted_and_stays_there() => With(() =>
    {
        var m = Open();
        var i = m.Project.DefaultInstallation;
        var area = i.Areas.Of<Area>().First();
        var lines = Enumerable.Range(0, 4).Select(n => area.Lines.Add($"Line {n}", 1).First()).ToList();
        foreach (var l in lines) i.AllDevices.Copy([i.AllDevices.Of<Device>().First()], l, 40);
        Settle();
        foreach (var (line, at) in new[] { (1, 24), (2, 34), (3, 5), (0, 10), (1, 23), (3, 39), (0, 2), (3, 38), (1, 22) })
        {
            var d = lines[line].Devices.Of<Device>().OrderBy(d => d.Address).ElementAt(at);
            Assert.True(_window.GoTo(d));
            Settle();
            Assert.Same(d, (_window.Tree.SelectedItem as ProjectNode)?.Target);
            Assert.Same(d, Assert.Single(NodesOf(_window.Tree), n => n.IsSelected).Target);
            // The user looks at something else, and the tree gives up the items that are out of sight.
            var scroller = (ScrollViewer)_window.Tree.Template.FindName("_tv_scrollviewer_", _window.Tree);
            foreach (var away in new[] { scroller.ScrollToEnd, (Action)scroller.ScrollToHome }) { away(); Settle(400); }
        }
    });

    [Fact]
    public void Settings_that_are_made_only_inside_ETS_are_told() => With(() =>
    {
        var m = Open();
        var d = m.Project.DefaultInstallation.AllDevices.Of<Device>().First();
        Assert.True(_window.GoTo(d));
        _window.ParametersPage.IsSelected = true;
        Settle();
        Assert.False(_window.Parameters.OwnWindowNote.IsVisible);
        var program = m.File.ProgramOf(d.Element())!.Xml;
        program.Element(program.Name.Namespace + "Static")!.Add(new System.Xml.Linq.XElement(program.Name.Namespace + "Extension", new System.Xml.Linq.XAttribute("EtsUiPlugin", "{5B3A0D0E-9B52-4B38-8F0E-0D8F3A1C2B11}")));
        _window.Parameters.Show(d);
        Settle();
        Assert.True(_window.Parameters.OwnWindowNote.IsVisible);
    });
}
