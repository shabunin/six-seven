using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    [Fact]
    public void Panels_split_resize_float_restore_and_close_with_the_project() => With(() =>
    {
        var model = Open();
        _frame.Width = 1570;
        _frame.Height = 992;
        Settle();
        Select("1.1.2");
        _window.ArrangePanels(true);
        Settle();
        Assert.Equal(2, _window.WorkPanels.Count);
        Assert.Equal("Topology", _window.TreeTitle.Text);
        Assert.Single(_window.Tree.Items.Cast<ProjectNode>(), n => n.Key is Place);
        Assert.Contains("1.1.2", (string)_window.TablePage.ToolTip);
        var groups = _window.WorkPanels[0];
        var pane = groups.Project!;
        Assert.Equal(3, pane.List.Items.Count);
        Assert.True(pane.List.IsVisible);
        Assert.True(_window.Table.IsVisible);
        Assert.True(_window.WorkPanels[1].Monitor!.IsVisible);
        CaptureDemo(_frame, "workplace");
        pane.Query.Text = "Kitchen";
        Settle();
        Assert.Single(pane.List.Items.Cast<GroupAddressRow>());
        _window.FloatOrDock(groups);
        Settle();
        Assert.True(groups.Floating!.IsVisible);
        Assert.Equal("Kitchen", pane.Query.Text);
        CaptureDemo(groups.Floating, "floating");
        groups.Floating.Close();
        Settle();
        Assert.Null(groups.Floating);
        Assert.True(pane.List.IsVisible);
        Assert.Equal("Kitchen", pane.Query.Text);
        var aux = _window.OpenPanel("Buildings", Dock.Right, groups);
        Settle();
        Assert.True(aux.Project!.IsVisible);
        _window.FloatOrDock(aux);
        Settle();
        _window.SaveLayout();
        _window.ResetPanels();
        Settle();
        Assert.Empty(_window.WorkPanels);
        Assert.Null(aux.Floating);
        Assert.True(_window.Primary.IsVisible);
        Assert.Equal(4, _window.Tree.Items.Cast<ProjectNode>().Count(n => n.Key is Place));
        _window.LoadLayout();
        Settle();
        Assert.Equal(3, _window.WorkPanels.Count);
        Assert.Single(_window.Tree.Items.Cast<ProjectNode>(), n => n.Key is Place);
        var group = model.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().First();
        Assert.True(_window.GoTo(group));
        Settle();
        Assert.Equal(4, _window.Tree.Items.Cast<ProjectNode>().Count(n => n.Key is Place));
        Assert.Same(group, ((ProjectNode)_window.Tree.SelectedItem).Target);
        var restored = _window.WorkPanels.Single(p => p.Kind == "Buildings");
        Assert.True(restored.Floating?.IsVisible);
        Assert.False(model.File.IsChanged);
        Assert.True(_window.CloseProject());
        Settle();
        Assert.Null(restored.Floating);
        Assert.Empty(_window.WorkPanels);
        Assert.True(_window.StartPage.IsSelected);
    });

    [Fact]
    public void Panels_quick_menu_filters_with_the_keyboard_and_keeps_navigation_available() => With(() =>
    {
        Open();
        Press(32, true);
        Type("buildings");
        Assert.Equal("Buildings", ChosenOf(_frame.QuickMenu));
        Press(Enter);
        Settle();
        Assert.Equal("Buildings", Assert.Single(_window.WorkPanels).Kind);
        Press('F', true);
        Settle();
        Assert.True(_window.WorkPanels[0].Project!.Query.IsKeyboardFocusWithin);
        Press(0x75);
        Settle();
        Assert.True(_window.Tree.IsKeyboardFocusWithin);
        Press(0x75);
        Settle();
        Assert.True(_window.WorkPanels[0].Body.IsKeyboardFocusWithin);
        Press('W', true);
        Settle();
        Assert.Empty(_window.WorkPanels);
        Assert.NotNull(_window.Model);
        Click(_window.Quick);
        Type("group");
        CaptureDemo(_frame, "commands");
        Press(EscapeKey);
        Assert.False(_frame.QuickMenu.IsOpen);
    });

    [Fact]
    public void Panels_keep_nested_splits_and_keyboard_resize_when_restored() => With(() =>
    {
        Open();
        var upper = _window.OpenPanel("Group Addresses", Dock.Top);
        _window.OpenPanel("Trades", Dock.Right, upper);
        Settle();
        var across = Assert.IsType<Grid>(upper.Body.Parent);
        var bar = Assert.Single(across.Children.OfType<GridSplitter>());
        Assert.True(bar.Focus());
        var before = upper.Body.ActualWidth;
        Press(0x27); // Right arrow
        Settle();
        var after = upper.Body.ActualWidth;
        Assert.True(after > before);
        _window.SaveLayout();
        _window.ResetPanels();
        Settle();
        _window.LoadLayout();
        Settle();
        var groups = _window.WorkPanels.Single(p => p.Kind == "Group Addresses");
        var trades = _window.WorkPanels.Single(p => p.Kind == "Trades");
        Assert.Same(groups.Body.Parent, trades.Body.Parent);
        Assert.Equal(0, Grid.GetColumn(groups.Body));
        Assert.Equal(2, Grid.GetColumn(trades.Body));
        Assert.InRange(groups.Body.ActualWidth, after - 2, after + 2);
    });

    [Fact]
    public void Panels_drag_links_across_topology_and_address_panels_and_undo_updates_both() => With(() =>
    {
        var m = Open();
        var group = Workbench.GroupAddressOf(m.Project.DefaultInstallation, 20, "Light A");
        Settle();
        Select("1.1.2");
        _window.ArrangePanels(false);
        Settle();
        var groups = _window.WorkPanels.Single().Project!;
        groups.Query.Text = "Light A";
        Settle();
        Assert.Single(groups.List.Items.Cast<GroupAddressRow>());
        var source = (DataGridRow)groups.List.ItemContainerGenerator.ContainerFromIndex(0);
        var target = (DataGridRow)_window.Table.ItemContainerGenerator.ContainerFromIndex(0);
        Assert.NotNull(source);
        Assert.NotNull(target);
        Drag(Place(source), Place(target));
        Settle();
        Assert.True(group.IsConnected, _window.Word.Text);
        Assert.Contains("0/0/20", ((GroupObjectRow)_window.Table.Items[0]).Groups);
        m.Project.UndoManager.Undo();
        Settle();
        Assert.False(group.IsConnected);
        Assert.Equal("", ((GroupAddressRow)groups.List.Items[0]).Links);
    });

    /// <summary>What can be done with the buttons at the top now.</summary>
    private string Buttons => string.Join(", ", new[] { _window.AddQuick, _window.DeleteQuick, _window.DownloadQuick, _window.CheckQuick }.Where(b => b.IsEnabled).Select(b => b.Content));
    private static void ClickLine(Visual list, string text)
    {
        Click(Below(list).OfType<TextBlock>().First(b => b.IsVisible && b.Text.StartsWith(text, StringComparison.Ordinal)));
        Settle();
    }

    [Theory, InlineData("Topology", "Topology", "1  ", "1.1  ", "1.1.2"), InlineData("Buildings", "Buildings", "House", "Kitchen", "1.1.1"), InlineData("Group Addresses", "Group addresses", "0  ", "0/0")]
    public void Panels_with_a_tree_have_the_same_buttons_as_the_project(string kind, params string[] lines) => With(() =>
    {
        Open();
        var pane = _window.OpenPanel(kind, Dock.Top).Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        foreach (var line in lines.Append(lines[0]))
        {
            _window.FocusPanel(null);
            Select(line);
            var there = Buttons;
            Assert.StartsWith("Add ", there);
            // Something else is chosen there now.
            Select(line == lines[0] ? lines[^1] : lines[0]);
            ClickLine(pane.Outline, line);
            Assert.Equal((line, there), (line, Buttons));
            Assert.True(_window.AddMenu.IsEnabled);
        }
    });

    [Fact]
    public void Panels_with_a_tree_do_with_the_buttons_what_is_chosen_there() => With(() =>
    {
        var m = Open();
        Select("1.1.1");
        var pane = _window.OpenPanel("Topology", Dock.Top).Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        ClickLine(pane.Outline, "1.1  ");
        Click(_window.AddQuick);
        Settle();
        Assert.Contains("Add to 1.1 Living", Text);
        ClickLine(pane.Outline, "1.1.2");
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.1"], AddressesOfDevices);
        ClickLine(pane.Outline, "Topology");
        InWindow<FormWindow>(() => Click(_window.AddQuick), w => { Assert.Equal("Add areas", w.Title); w.Accept(); });
        Settle();
        Assert.Contains(NodesOf(pane.Outline), n => n.Target is Area { Address: 2 });
    });

    [Fact]
    public void Panels_with_a_tree_tell_the_buttons_of_each_choice() => With(() =>
    {
        Open();
        Select("1.1.1");
        var pane = _window.OpenPanel("Topology", Dock.Top).Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        Settle();
        ClickLine(pane.Outline, "1.1.2");
        Assert.Equal("Add Devices", _window.AddQuick.Content);
        var clicks = 0;
        void ClickRow()
        {
            // Two quick clicks at the same point would be a double click.
            var row = Below(pane.List).OfType<DataGridRow>().First();
            ClickAt(row.PointToScreen(new(60 + 20 * clicks++, row.ActualHeight / 2)));
            Settle();
        }
        ClickRow();
        Assert.Equal("Add Links", _window.AddQuick.Content);
        // The row is chosen no more: once by the user, and once because it is not there.
        Hold(ControlKey, ClickRow);
        Assert.Equal("Add Devices", _window.AddQuick.Content);
        ClickRow();
        Assert.Equal("Add Links", _window.AddQuick.Content);
        pane.Query.Text = "nothing has this name";
        Settle();
        Assert.Equal("Add Devices", _window.AddQuick.Content);
        pane.Query.Text = "";
        Settle();
        ClickRow();
        Assert.Equal("Add Links", _window.AddQuick.Content);
        // The parameters are those of the device.
        Click(pane.ParametersPage);
        Settle();
        Assert.Equal("Add Devices", _window.AddQuick.Content);
    });

    [Fact]
    public void Panels_with_a_tree_give_their_objects_to_the_button_that_links() => With(() =>
    {
        Open();
        Select("1.1.1");
        Click(_window.SidebarGroupsBtn);
        var pane = _window.OpenPanel("Topology", Dock.Top).Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        Settle();
        var o = ObjectsOf(2)[1];
        Workbench.Unlink([o]);
        Settle();
        _window.SidebarGroups.List.SelectedItem = _window.SidebarGroups.List.Items.Cast<GroupLine>().Single(l => l.Text.StartsWith("0/0/1", StringComparison.Ordinal));
        ClickLine(pane.Outline, "1.1.2");
        Assert.False(_window.SidebarLinkBtn.IsEnabled);
        Click(Below(pane.List).OfType<DataGridRow>().First(r => r.Item is Row row && row.Of == o));
        Settle();
        Assert.True(_window.SidebarLinkBtn.IsEnabled);
        Click(_window.SidebarLinkBtn);
        Settle();
        Assert.Equal(["0/0/1"], LinksOf(o));
    });

    [Fact]
    public void Panels_multiple_independent_views_share_the_bus_and_release_it_when_closed() => WithBus((bus, port) =>
    {
        var addresses = _window.OpenPanel("Group Addresses", Dock.Top).Project!;
        var scan = _window.OpenPanel("Line Scan", Dock.Top);
        var live = _window.OpenPanel("Group Values", Dock.Right, scan);
        Settle();
        _window.FloatOrDock(live);
        Settle();
        Assert.True(scan.Scan!.ScanButton.IsEnabled);
        TellGroup(port, 1, 0, 0x81);
        Until(() => live.Live!.Latest(1) == "On");
        Assert.Contains(addresses.List.Items.Cast<GroupAddressRow>(), row => row.Live == "On");
        _window.RemovePanel(live);
        Settle();
        Assert.Null(live.Floating);
        Assert.Empty(live.Live!.Groups.Items);
        Assert.True(_window.Bus.Info.IsOn);
        _window.ResetPanels();
        Assert.True(_window.Bus.Info.IsOn);
    });
}
