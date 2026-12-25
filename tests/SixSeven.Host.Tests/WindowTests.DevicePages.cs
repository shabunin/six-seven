using System.Windows;
using System.Windows.Controls;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    [Fact]
    public void DevicePages_keep_two_tabs() => With(() =>
    {
        Open();
        // The other tables of a place have tabs too, and are not meant here.
        TabItem[] VisiblePages() => [.. _window.Pages.Items.OfType<TabItem>().Where(tab => tab.IsVisible && tab.DataContext is not Table)];
        Select("1.1.2");
        Assert.Equal(new[] { _window.TablePage, _window.ParametersPage }, VisiblePages());
        CaptureDemo(_frame, "device-orange");
        Page("rameters");
        Assert.True(_window.ParametersPage.IsSelected);
        Assert.Equal("1.1.2", _window.Parameters.Device!.IndividualAddressString);
        // A search for the whole project adds none, and the page stays as it is.
        Click(_window.SearchQuick);
        Settle();
        Assert.True(_window.ParametersPage.IsSelected);
        Assert.Equal(new[] { _window.TablePage, _window.ParametersPage }, VisiblePages());
        // Other things have their table only.
        Select("Topology");
        Assert.True(_window.TablePage.IsSelected);
        Assert.Equal(new[] { _window.TablePage }, VisiblePages());
    });

    [Fact]
    public void DevicePages_floating_topology_edits_its_own_device_and_restores_the_parameter_tab() => With(() =>
    {
        var model = Open();
        Select("1.1.2");
        var panel = _window.OpenPanel("Topology", Dock.Top);
        _window.FloatOrDock(panel);
        Settle();
        var pane = panel.Project!;
        Assert.False(pane.ParametersPage.IsVisible);
        var nodes = NodesOf(pane.Outline);
        var first = nodes.Single(n => n.Text.StartsWith("1.1.1 ", StringComparison.Ordinal));
        var second = nodes.Single(n => n.Text.StartsWith("1.1.2 ", StringComparison.Ordinal));
        nodes.Single(n => n.Children.Contains(first)).IsExpanded = true;
        Settle();
        first.IsSelected = true;
        Settle();
        Assert.True(pane.ObjectsPage.IsSelected);
        Assert.Single(pane.List.Items.Cast<GroupObjectRow>());
        Assert.True(pane.ParametersPage.IsVisible);
        Click(pane.ParametersPage);
        Settle();
        var editor = Assert.IsType<ParameterView>(pane.ParametersPage.Content);
        Assert.True(editor.IsVisible);
        Assert.Same(first.Target, editor.Device);
        Assert.Contains("1.1.2", (string)_window.TablePage.ToolTip);
        CaptureDemo(panel.Floating!, "topology-parameters");
        var channels = Below(editor).OfType<LinesView>().Single(v => v.IsVisible).Items.OfType<ChoiceLine>().Single(l => l.Label == "Channels");
        channels.Chosen = channels.Choices.Single(c => c.Text == "two");
        Settle();
        Assert.Equal(2, pane.List.Items.Count);
        Assert.Equal(2, _window.Table.Items.Count);
        model.Project.UndoManager.Undo();
        Settle();
        Assert.Single(pane.List.Items.Cast<GroupObjectRow>());
        second.IsSelected = true;
        Settle();
        Assert.Same(second.Target, editor.Device);
        _window.SaveLayout();
        _window.LoadLayout();
        Settle();
        panel = Assert.Single(_window.WorkPanels);
        pane = panel.Project!;
        Assert.True(panel.Floating!.IsVisible);
        Assert.True(pane.ParametersPage.IsSelected);
        Assert.Equal("1.1.2", Assert.IsType<ParameterView>(pane.ParametersPage.Content).Device!.IndividualAddressString);
        _window.FloatOrDock(panel);
        Settle();
        Assert.True(pane.ParametersPage.IsSelected);
        pane.Outline.Items.Cast<ProjectNode>().First(n => n.Key is Place).IsSelected = true;
        Settle();
        Assert.False(pane.ParametersPage.IsVisible);
        Assert.True(pane.List.IsVisible);
        Assert.Equal(2, pane.List.Items.Count);
    });
}
