using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

// The panel of the project is a panel like the others.
public sealed partial class WindowTests
{
    private void HeadingMenu(string item)
    {
        Click(_window.PanelSwitchButton);
        Settle(300);
        Click(OpenItem(item));
        Settle();
    }

    [Fact]
    public void The_project_panel_can_be_closed_and_comes_back() => With(() =>
    {
        Open();
        Select("1.1.2");
        var topology = _window.OpenPanel("Topology", Dock.Top);
        Settle();
        Click(_window.ProjectControls.Children[1]);
        Settle();
        // The other one has all of the place, and the keys.
        Assert.False(_window.Primary.IsVisible);
        Assert.Same(_window.DockRoot, topology.Body.Parent);
        Assert.True(topology.Body.IsKeyboardFocusWithin);
        Assert.Equal("Topology", OpenPanels);
        // F6 has only one panel to go to.
        _window.Primary.Focus();
        Chord(0x75);
        Assert.True(topology.Body.IsKeyboardFocusWithin);

        // A command that shows something in it opens it again, with what was selected. The catalog is not in it.
        Press('K', true);
        Settle();
        Assert.False(_window.Primary.IsVisible);
        _window.RemovePanel(_window.WorkPanels.Single(p => p.Catalog != null));
        _window.FocusPanel(null);
        Settle();
        Assert.True(_window.Primary.IsVisible);
        Assert.Contains("1.1.2", (string)_window.TablePage.ToolTip);
        Assert.Equal(2, Grid.GetRow(_window.Primary));

        // The last one can be closed too. Then the window says what there is.
        _window.RemovePanel(topology);
        _window.Pages.SelectedItem = _window.TablePage;
        Settle();
        Assert.Same(_window.DockRoot, _window.Primary.Parent);
        _window.Tree.Focus();
        Chord(F4Key, ControlKey, ShiftKey);
        Settle();
        Assert.Empty(_window.DockRoot.Children);
        Assert.True(_window.NoPanels.IsVisible);
        Assert.True(_window.NoPanelProject.IsKeyboardFocused);
        CaptureDemo(_frame, "no-panels");
        // Nothing is done with a selection that is not seen.
        Assert.False(_window.AddQuick.IsEnabled);
        Assert.False(_window.DeleteQuick.IsEnabled);
        Assert.False(_window.AddMenu.IsEnabled);
        Click("Group Addresses");
        Settle();
        Assert.False(_window.NoPanels.IsVisible);
        Assert.Same(_window.DockRoot, Assert.Single(_window.WorkPanels).Body.Parent);
        _window.RemovePanel(_window.WorkPanels[0]);
        Settle();
        Click(_window.NoPanelProject);
        Settle();
        Assert.True(_window.Primary.IsVisible);
        Assert.False(_window.NoPanels.IsVisible);
        Assert.True(_window.AddQuick.IsEnabled);
        Assert.Contains("1.1.2", (string)_window.TablePage.ToolTip);
        Assert.NotNull(_window.Model);
    });

    [Fact]
    public void The_project_panel_makes_room_for_another_one() => With(() =>
    {
        Open();
        // A section stays in it: there it has all that can be done with a device.
        HeadingMenu("Topology");
        Assert.Equal("Topology", _window.TreeTitle.Text);
        Assert.True(_window.Primary.IsVisible);
        HeadingMenu("Diagnostics");
        var panel = Assert.Single(_window.WorkPanels);
        Assert.Equal("Diagnostics", panel.Kind);
        Assert.Same(_window.DockRoot, panel.Body.Parent);
        Assert.False(_window.Primary.IsVisible);
        // And back, in the same place.
        var beside = _window.OpenPanel("Group Addresses", Dock.Left);
        Settle();
        _window.SwitchPanelKind(panel, "Project");
        Settle();
        Assert.Same(beside, Assert.Single(_window.WorkPanels));
        Assert.Equal((0, 2), (Grid.GetColumn(beside.Body), Grid.GetColumn(_window.Primary)));
        CaptureDemo(_frame, "project-beside");
        // There is only one of it, so it comes from where it is.
        _window.SwitchPanelKind(beside, "Project");
        Settle();
        Assert.Empty(_window.WorkPanels);
        Assert.Same(_window.DockRoot, _window.Primary.Parent);
        Assert.True(_window.Primary.IsVisible);
        // In a group of tabs the tab has its name.
        var tab = _window.AddPanelTab("Buildings");
        _window.SwitchPanelKind(_window.ProjectPanel, "Trades");
        Settle();
        Assert.Equal(["Trades", "Buildings"], PanelDock.Group(tab.Body)!.Items.Cast<TabItem>().Select(t => t.Header));
    });

    [Fact]
    public void The_project_panel_can_have_a_window_of_its_own() => With(() =>
    {
        Open();
        Select("1.1.2");
        _window.Tree.Focus();
        Chord(0x0D, ControlKey, ShiftKey);
        Settle();
        var window = _window.ProjectPanel.Floating;
        Assert.NotNull(window);
        Assert.StartsWith("Project", window.Title);
        Assert.Same(window, Window.GetWindow(_window.Tree));
        Assert.True(_window.NoPanels.IsVisible);
        Assert.True(_window.AddQuick.IsEnabled);
        CaptureDemo(window, "project-window");
        // It has its looks and its keys there.
        Assert.True(_window.TablePage.ActualHeight > 15);
        Assert.NotNull(_window.Tree.TryFindResource("Theme.Accent"));
        Second.Name = "Changed";
        Settle();
        window.Activate();
        _window.Tree.Focus();
        Settle();
        Chord('Z', ControlKey);
        Settle();
        Assert.Equal("Two channels", Second.Name);
        // Another view has the project in the window, and this one keeps its place.
        _window.NewWorkTab();
        Settle();
        Assert.False(window.IsVisible);
        Assert.True(_window.Primary.IsVisible);
        Assert.Same(_frame, Window.GetWindow(_window.Tree));
        _window.SwitchWorkTab(0);
        Settle();
        Assert.True(window.IsVisible);
        Assert.Same(window, Window.GetWindow(_window.Tree));
        Assert.Empty(_window.DockRoot.Children);
        // Its own close button docks it, as with the others.
        window.Close();
        Settle();
        Assert.Null(_window.ProjectPanel.Floating);
        Assert.Same(_window.DockRoot, _window.Primary.Parent);
        Assert.Contains("1.1.2", (string)_window.TablePage.ToolTip);
        // A view that is closed takes its window along.
        _window.FloatOrDock(_window.ProjectPanel);
        Settle();
        window = _window.ProjectPanel.Floating!;
        _window.CloseWorkTab(0);
        Settle();
        Assert.False(window.IsVisible);
        Assert.Equal(1, _window.WorkCount);
        Assert.True(_window.Primary.IsVisible);
        Assert.Same(_frame, Window.GetWindow(_window.Tree));
    });

    [Fact]
    public void The_project_panel_is_dragged_by_its_heading() => With(() =>
    {
        Open();
        _frame.Width = 1540;
        _frame.Height = 880;
        var panel = _window.OpenPanel("Group Addresses", Dock.Top);
        Settle();
        Assert.Equal(2, Grid.GetRow(_window.Primary));
        // By the name in it, which is also a button.
        Drag(Place(_window.TreeTitle), panel.Body.PointToScreen(new Point(30, panel.Body.ActualHeight / 2)));
        Settle();
        Assert.Equal((0, 0), (Grid.GetRow(_window.Primary), Grid.GetColumn(_window.Primary)));
        Assert.Equal(2, Grid.GetColumn(panel.Body));
        Assert.False(_window.DockHints.IsVisible);
        // Into one group.
        Drag(Place(_window.ProjectGrip), panel.Body.PointToScreen(new Point(panel.Body.ActualWidth / 2, panel.Body.ActualHeight / 2)));
        Settle();
        var group = PanelDock.Group(_window.Primary);
        Assert.NotNull(group);
        Assert.Same(group, PanelDock.Group(panel.Body));
        Assert.True(_window.Primary.IsVisible);
        // Out of the window.
        Drag(Place(_window.ProjectGrip), _frame.PointToScreen(new Point(_frame.ActualWidth + 32, 215)));
        Settle();
        Assert.True(_window.ProjectPanel.Floating?.IsVisible);
        Assert.Same(_window.DockRoot, panel.Body.Parent);
        // Pressed without a move the name still opens the menu.
        _window.FloatOrDock(_window.ProjectPanel);
        Settle();
        HeadingMenu("Buildings");
        Assert.Equal("Buildings", _window.TreeTitle.Text);
    });

    [Fact]
    public void The_layout_remembers_a_closed_project_panel() => With(() =>
    {
        Open();
        Select("1.1.2");
        _window.OpenPanel("Topology", Dock.Top);
        _window.RemovePanel(_window.ProjectPanel);
        Settle();
        _window.SaveLayout();
        // The other view of the project has its own.
        _window.NewWorkTab();
        Settle();
        Assert.True(_window.Primary.IsVisible);
        _window.SwitchWorkTab(0);
        Settle();
        Assert.False(_window.Primary.IsVisible);
        Assert.Equal("Topology", Assert.Single(_window.WorkPanels).Kind);

        _window.ResetPanels();
        Settle();
        Assert.True(_window.Primary.IsVisible);
        _window.LoadLayout();
        Settle();
        Assert.False(_window.Primary.IsVisible);
        Assert.Same(_window.DockRoot, Assert.Single(_window.WorkPanels).Body.Parent);
        Assert.Equal("Topology", OpenPanels);

        // In a window of its own, and with nothing beside it.
        _window.ResetPanels();
        _window.FloatOrDock(_window.ProjectPanel);
        Settle();
        _window.SaveLayout();
        _window.ResetPanels();
        Settle();
        Assert.Null(_window.ProjectPanel.Floating);
        _window.LoadLayout();
        Settle();
        Assert.True(_window.ProjectPanel.Floating?.IsVisible);
        Assert.Empty(_window.DockRoot.Children);

        // Nothing at all.
        _window.RemovePanel(_window.ProjectPanel);
        _window.SaveLayout();
        _window.ResetPanels();
        _window.LoadLayout();
        Settle();
        Assert.True(_window.NoPanels.IsVisible);
        // Without a project the start page is there, whatever was closed.
        Assert.True(_window.CloseDocument());
        Settle();
        Assert.True(_window.StartPage.IsSelected);
        Assert.True(_window.Pages.IsVisible);
        Assert.False(_window.NoPanels.IsVisible);
        // Two of it cannot be.
        File.WriteAllText(Path.Combine(_folder, "settings", "workspace.json"), """{"Root":{"Kind":"Project"},"Floating":["Project"]}""");
        Open();
        _window.LoadLayout();
        Assert.Equal("Invalid workspace.", _window.Word.Text);
        Assert.True(_window.Primary.IsVisible);
        // Somebody has changed the file by hand.
        foreach (var (root, floating, said) in new[] { ("""{"Kind":"Project"}""", "null", "Invalid workspace."), ("""{"Kind":"Tabs","Tabs":[{},{}]}""", "", "Invalid panel type.") })
        {
            File.WriteAllText(Path.Combine(_folder, "settings", "workspace.json"), $$"""{"Root":{{root}},"Floating":[{{floating}}]}""");
            _window.LoadLayout();
            Assert.Equal(said, _window.Word.Text);
            Assert.True(_window.Primary.IsVisible);
        }
    });

    [Fact]
    public void A_view_with_a_group_of_tabs_can_be_closed_from_another_one() => With(() =>
    {
        Open();
        _window.AddPanelTab("Buildings");
        Settle();
        _window.NewWorkTab();
        Settle();
        _window.CloseWorkTab(0);
        Settle();
        Assert.Equal(1, _window.WorkCount);
        Assert.True(_window.Primary.IsVisible);
        Assert.Empty(_window.WorkPanels);
    });
}
