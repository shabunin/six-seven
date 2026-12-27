using System.Windows.Interop;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    [Fact]
    public void Views_share_project_undo_and_bus_but_keep_their_own_device_and_panel() => With(() =>
    {
        var model = Open();
        Select("1.1.2");
        var bus = _window.Bus;
        var first = _window.OpenPanel("Group Addresses", Dock.Top);
        first.Project!.Query.Text = "Kitchen";
        _window.FindRows.Text = "Channel A";
        Settle();
        Press('T', true);
        Settle();
        Assert.Equal(2, _window.WorkCount);
        Assert.Equal(1, _window.WorkIndex);
        Assert.Single(_frame.Tabs);
        Assert.Same(bus, _window.Bus);
        Assert.Empty(_window.WorkPanels);
        _window.FindRows.Clear();
        Select("1.1.1");
        Second.Name = "Edited in view 2";
        var diagnostics = _window.OpenPanel("Diagnostics", Dock.Top);
        Settle();
        Press(9, true);
        Settle();
        Assert.Equal(0, _window.WorkIndex);
        Assert.Same(first, Assert.Single(_window.WorkPanels));
        Assert.Equal("Kitchen", first.Project.Query.Text);
        Assert.Equal("Channel A", _window.FindRows.Text);
        Assert.Contains("1.1.2", (string)_window.TablePage.ToolTip);
        Assert.Equal("Edited in view 2", Second.Name);
        model.Project.UndoManager.Undo();
        Settle();
        Press('2', true);
        Settle();
        Assert.Same(diagnostics, Assert.Single(_window.WorkPanels));
        Assert.Equal("Two channels", Second.Name);
        Assert.Contains("1.1.1", (string)_window.TablePage.ToolTip);
        _window.CloseWorkTab(1);
        Settle();
        Assert.Equal(1, _window.WorkCount);
        Assert.Same(first, Assert.Single(_window.WorkPanels));
        Assert.NotNull(_window.Model);
    });

    [Fact]
    public void Views_center_drop_groups_panels_and_preserves_filters_on_float_and_unstack() => With(() =>
    {
        Open();
        var left = _window.OpenPanel("Group Addresses", Dock.Top);
        var right = _window.OpenPanel("Topology", Dock.Right, left);
        left.Project!.Query.Text = "Kitchen";
        right.Project!.Query.Text = "Two channels";
        Settle();
        var native = Portable.Windows.Window.Find(new WindowInteropHelper(_frame).Handle)!;
        var from = Place(right.Grip);
        var to = Place(left.Body);
        Portable.Windows.Mouse.Move(native, (int)from.X, (int)from.Y);
        Settle();
        Portable.Windows.Mouse.Press(native, 0, true, (int)from.X, (int)from.Y, Clock);
        Settle();
        try
        {
            Portable.Windows.Mouse.Move(native, (int)to.X, (int)to.Y);
            Settle(100);
            var hint = Assert.IsType<Border>(_window.DockHints.Children[0]);
            Assert.InRange(hint.ActualWidth, left.Body.ActualWidth - 1, left.Body.ActualWidth + 1);
            CaptureDemo(_frame, "drop-center");
        }
        finally { Portable.Windows.Mouse.Press(native, 0, false, (int)to.X, (int)to.Y, Clock); }
        Settle();
        var tabs = Assert.IsAssignableFrom<TabControl>(PanelDock.Group(left.Body));
        Assert.Same(tabs, PanelDock.Group(right.Body));
        Assert.Equal(1, tabs.SelectedIndex);
        tabs.SelectedIndex = 0;
        Settle();
        Assert.True(left.Body.IsVisible);
        Assert.False(right.Body.IsVisible);
        var third = _window.AddPanelTab("Trades", left);
        Settle();
        Assert.Equal(3, tabs.Items.Count);
        _window.RemovePanel(third);
        tabs.SelectedIndex = 1;
        Settle();
        Drag(Place(right.Grip), right.Body.PointToScreen(new Point(right.Body.ActualWidth - 22, right.Body.ActualHeight / 2)));
        Settle();
        Assert.Null(PanelDock.Group(right.Body));
        Assert.Same(left.Body.Parent, right.Body.Parent);
        Assert.Equal(2, Grid.GetColumn(right.Body));
        Drag(Place(right.Grip), Place(left.Body));
        Settle();
        Assert.NotNull(PanelDock.Group(right.Body));
        _window.FloatOrDock(right);
        Settle();
        Assert.True(right.Floating!.IsVisible);
        Assert.Null(PanelDock.Group(left.Body));
        Assert.Equal("Kitchen", left.Project.Query.Text);
        Assert.Equal("Two channels", right.Project.Query.Text);
        _window.ResetPanels();
        Assert.True(_window.Primary.IsVisible);
    });

    [Fact]
    public void Views_restore_all_files_active_view_groups_selection_and_floating_windows() => On(() =>
    {
        void Launch()
        {
            _frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache"));
            _frame.Show();
            Settle();
            _frame.RestorePrevious();
            Settle();
        }
        var a = ExampleFile("Office");
        var b = ExampleFile("Workshop");
        Launch();
        Assert.True(_frame.Open(a));
        Settle();
        Select("1.1.2");
        _window.FindRows.Text = "Channel A";
        var groups = _window.OpenPanel("Group Addresses", Dock.Top);
        groups.Project!.Query.Text = "Kitchen";
        var other = _window.AddPanelTab("Topology", groups);
        other.Project!.Query.Text = "Two channels";
        Settle();
        _window.NewWorkTab();
        Settle();
        Select("1.1.1");
        var diagnostics = _window.OpenPanel("Diagnostics", Dock.Top);
        _window.FloatOrDock(diagnostics);
        Settle();
        Assert.True(_frame.Open(b));
        Settle();
        _window.FindRows.Text = "Two channels";
        _frame.Switch(_frame.Tabs[0]);
        Settle();
        _frame.Close();
        Settle();
        Launch();
        Assert.Equal(2, _frame.Tabs.Count);
        Assert.Equal("Office", _window.Model!.File.Name);
        Assert.Equal(2, _window.WorkCount);
        Assert.Equal(1, _window.WorkIndex);
        Assert.Contains("1.1.1", (string)_window.TablePage.ToolTip);
        Assert.True(Assert.Single(_window.WorkPanels).Floating!.IsVisible);
        Assert.False(_window.Bus.Info.IsOn);
        Press('1', true);
        Settle();
        Assert.Contains("1.1.2", (string)_window.TablePage.ToolTip);
        Assert.Equal("Channel A", _window.FindRows.Text);
        Assert.Equal(2, _window.WorkPanels.Count);
        var tabs = Assert.IsAssignableFrom<TabControl>(PanelDock.Group(_window.WorkPanels[0].Body));
        Assert.Equal(1, tabs.SelectedIndex);
        Assert.Equal("Kitchen", _window.WorkPanels[0].Project!.Query.Text);
        Assert.Equal("Two channels", _window.WorkPanels[1].Project!.Query.Text);
        CaptureDemo(_frame, "workspaces");
        Press('3', true);
        Assert.Equal("Workshop", _window.Model!.File.Name);
        Assert.Equal("Two channels", _window.FindRows.Text);
        _frame.Close();
        Settle();
        File.Delete(b);
        Launch();
        Assert.Single(_frame.Tabs);
        Assert.Equal("Office", _window.Model!.File.Name);
        Assert.Contains("1 project could not be restored", _window.Word.Text);
        _frame.Close();
    });

    [Fact]
    public void Views_restore_the_table_offset_and_selected_row_after_switch_and_reopen() => With(() =>
    {
        var path = LargeFile();
        Assert.True(_frame.Open(path));
        Settle();
        Select("Group addresses");
        Assert.True(_window.Table.Items.Count > 2000);
        ScrollViewer List() => Below(_window.Table).OfType<ScrollViewer>().First();
        _window.Table.SelectedIndex = 51;
        List().ScrollToVerticalOffset(45);
        Settle();
        var offset = List().VerticalOffset;
        Assert.True(offset > 0);
        _window.NewWorkTab();
        Settle();
        Select("1.1.1");
        _window.SwitchWorkTab(0);
        Settle();
        Assert.Equal(51, _window.Table.SelectedIndex);
        Assert.Equal(offset, List().VerticalOffset, 1);
        Assert.True(_frame.CloseProject());
        Assert.True(_frame.Open(path));
        Settle();
        Assert.Equal(51, _window.Table.SelectedIndex);
        Assert.Equal(offset, List().VerticalOffset, 1);
    });

    [Fact]
    public void Views_closing_a_background_tab_keeps_its_other_windows_hidden() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        var office = _window;
        var panel = office.OpenPanel("Diagnostics", Dock.Right);
        office.FloatOrDock(panel);
        Settle();
        office.NewWorkTab();
        Settle();
        Assert.True(_frame.Open(ExampleFile("Workshop")));
        Settle();
        office.CloseWorkTab(1);
        Settle();
        Assert.NotSame(office, _window);
        Assert.False(panel.Floating!.IsVisible);
        _frame.Switch(office);
        Settle();
        Assert.True(panel.Floating.IsVisible);
        office.RemovePanel(panel);
        Assert.True(_frame.CloseProject());
    });

    [Fact]
    public void Views_keep_selection_in_a_hidden_panel_between_restarts() => With(() =>
    {
        var path = ExampleFile("Office");
        Assert.True(_frame.Open(path));
        var topology = _window.OpenPanel("Topology", Dock.Top);
        Settle();
        var tree = topology.Project!.Outline;
        var device = NodesOf(tree).First(n => n.Text.StartsWith("1.1.2", StringComparison.Ordinal));
        var line = NodesOf(tree).First(n => n.Children.Contains(device));
        line.IsExpanded = true;
        Settle();
        device.IsSelected = true;
        Settle();
        topology.Project.List.SelectedIndex = 0;
        Settle();
        Assert.Same(device, tree.SelectedItem);
        Assert.Equal(0, topology.Project.List.SelectedIndex);
        _window.AddPanelTab("Group Addresses", topology);
        Settle();
        for (int i = 0; i < 2; i++)
        {
            Assert.True(_frame.CloseProject());
            Assert.True(_frame.Open(path));
            Settle();
            topology = _window.WorkPanels.Single(p => p.Kind == "Topology");
            Assert.False(topology.Body.IsVisible);
        }
        PanelDock.Select(topology.Body);
        Settle();
        Assert.StartsWith("1.1.2", Assert.IsType<ProjectNode>(topology.Project!.Outline.SelectedItem).Text);
        Assert.Equal(0, topology.Project.List.SelectedIndex);
    });

    [Fact]
    public void Views_project_can_be_grouped_and_returns_to_one_editor() => With(() =>
    {
        Open();
        Select("1.1.2");
        var extra = _window.AddPanelTab("Buildings");
        Settle();
        Assert.False(_window.Primary.IsVisible);
        _window.NewWorkTab();
        Settle();
        Select("1.1.1");
        _window.SwitchWorkTab(0);
        Settle();
        Assert.True(extra.Body.IsVisible);
        _window.SaveLayout();
        _window.LoadLayout();
        Settle();
        Assert.False(_window.Primary.IsVisible);
        _window.RemovePanel(Assert.Single(_window.WorkPanels));
        Settle();
        Assert.Same(_window.DockRoot, _window.Primary.Parent);
        Assert.True(_window.Primary.IsVisible);
        Assert.Contains("1.1.2", (string)_window.TablePage.ToolTip);
        Assert.Single(_frame.Tabs);
        Assert.Equal(2, _window.WorkCount);
    });
}
