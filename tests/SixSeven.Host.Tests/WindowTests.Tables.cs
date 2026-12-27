using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

// The tables of a place in the project, their columns, and several places together.
public sealed partial class WindowTests
{
    private TabItem TabOf(string title) => _window.Pages.Items.OfType<TabItem>().Single(t => t.IsVisible && t.Header is string h && h.StartsWith(title + " (", StringComparison.Ordinal));
    private string[] TableTabs => [.. _window.Pages.Items.OfType<TabItem>().Where(t => t.IsVisible && (t == _window.TablePage || t.DataContext is Table)).Select(t => (string)t.Header)];
    private string[] ColumnsNow => [.. ((Column[])_window.Table.Tag).Select(c => c.Header)];
    private ProjectNode NodeOf(string text) => _window.Tree.Items.Cast<ProjectNode>().OrderBy(r => r.Key is SearchFolders).SelectMany(r => r.All).First(n => n.Text.StartsWith(text, StringComparison.Ordinal));

    [Fact]
    public void A_place_has_a_tab_for_each_kind_of_thing_in_it() => With(() =>
    {
        Open();
        Select("Topology");
        Assert.Equal(["Areas (1)", "Lines (1)", "Devices (2)"], TableTabs);
        Assert.Equal("Devices (2)", _window.TablePage.Header);
        Click(TabOf("Lines"));
        Settle();
        Assert.Equal("Lines (1)", _window.TablePage.Header);
        Assert.IsType<Line>(((Row)Assert.Single(_window.Table.Items)!).Of);
        // The tabs stay where they are, only another one is chosen.
        Assert.Equal(["Areas (1)", "Lines (1)", "Devices (2)"], TableTabs);
        Assert.True(_window.TablePage.IsSelected);
        CaptureDemo(_frame, "table-tabs");
        // A place opens with the table that was looked at last, and places of another kind do not.
        Select("1  ");
        Assert.Equal(("Devices (2)", 2), (_window.TablePage.Header, TableTabs.Length));
        Select("Topology");
        Assert.Equal("Lines (1)", _window.TablePage.Header);
        Select("House");
        Assert.Equal(3, TableTabs.Length);
        Select("1.1.2");
        Assert.Equal(["Group Objects (2)"], TableTabs);
    });

    [Fact]
    public void Columns_are_chosen_for_each_table_and_kept() => With(() =>
    {
        Open();
        Select("1.1  ");
        var usual = ColumnsNow;
        var menu = new MenuItem();
        void Fill() => GridColumns.FillChooser(menu.Items, (Table)_window.CurrentTable!, () => _window.ShowTable("Devices"));
        void Choose(string header)
        {
            var item = menu.Items.OfType<MenuItem>().First(i => ((string)i.Header).Split(':')[0] == header);
            item.IsChecked = !item.IsChecked;
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Settle();
        }
        Fill();
        var hidden = menu.Items.OfType<MenuItem>().First(i => i is { IsCheckable: true, IsChecked: false });
        Choose(((string)hidden.Header).Split(':')[0]);
        Assert.Equal(usual.Length + 1, ColumnsNow.Length);
        Choose(usual[^1]);
        Assert.DoesNotContain(usual[^1], ColumnsNow);
        var now = ColumnsNow;
        // The objects of a device have columns of their own.
        Select("1.1.2");
        Assert.NotEqual(now, ColumnsNow);
        Select("1.1  ");
        Assert.Equal(now, ColumnsNow);
        Assert.Contains("\"Devices\"", File.ReadAllText(Path.Combine(_folder, "settings", "workbench.json")));
        // One column always stays.
        foreach (var c in now) { Fill(); Choose(c); }
        Assert.Single(ColumnsNow);
        Choose("_Default columns");
        Assert.Equal(usual, ColumnsNow);
    });

    [Fact]
    public void Chips_tell_what_of_a_device_is_loaded() => With(() =>
    {
        Open();
        var first = _window.Model!.Project.DefaultInstallation.AllDevices.OfType<Device>().Single(d => d.Address == 1);
        foreach (var d in new[] { first, Second }) (d.IndividualAddressLoaded, d.ApplicationProgramLoaded, d.ParametersLoaded, d.CommunicationPartLoaded, d.MediumConfigLoaded) = (true, true, false, false, true);
        Second.ParametersLoaded = true;
        Select("1.1  ");
        string[] Green(Device o) => [.. Below(RowOf(o)).OfType<Border>().Where(b => b.ToolTip is string t && t.EndsWith(": loaded", StringComparison.Ordinal)).Select(b => ((TextBlock)b.Child).Text)];
        string[] Grey(Device o) => [.. Below(RowOf(o)).OfType<Border>().Where(b => b.ToolTip is string t && t.EndsWith(": not loaded", StringComparison.Ordinal)).Select(b => ((TextBlock)b.Child).Text)];
        Assert.Contains("Download", ColumnsNow);
        Assert.Equal(["ADR", "PRG", "CFG"], Green(first));
        Assert.Equal(["PAR", "GRP"], Grey(first));
        Assert.Equal(["ADR", "PRG", "PAR", "CFG"], Green(Second));
        CaptureDemo(_frame, "download-chips");
        // They follow the project, and the search finds devices by them.
        Second.CommunicationPartLoaded = true;
        Settle();
        Assert.Empty(Grey(Second));
        _window.FindRows.Text = "grp";
        Settle();
        Assert.Same(Second, ((Row)Assert.Single(_window.Table.Items)!).Of);
    });

    [Fact]
    public void Several_lines_of_the_tree_are_shown_together() => With(() =>
    {
        Open();
        Select("0  Light");
        Select("1.1.1");
        var alone = _window.Table.Items.Count;
        _window.Mark(NodeOf("1.1.2"));
        Settle();
        Assert.Equal(alone + 2, _window.Table.Items.Count);
        Assert.All(new[] { "1.1.1", "1.1.2" }, t => Assert.True(NodeOf(t).IsMarked));
        Assert.Equal(2, Below(_window.Table).OfType<GroupItem>().Count());
        CaptureDemo(_frame, "tree-several");
        // What a command does, it does for all of them.
        Assert.Equal(["1.1.1", "1.1.2"], _window.Selection.OfType<Device>().Select(d => d.IndividualAddressString).Order());
        _window.Tree.Focus();
        Press(0x1B);
        Settle();
        Assert.Equal(alone, _window.Table.Items.Count);
        Assert.False(NodeOf("1.1.2").IsMarked);
    });

    [Fact]
    public void Search_folders_follow_the_project() => With(() =>
    {
        var m = Open();
        string CountOf(string folder) => $"{NodeOf(folder).Count}";
        Assert.Equal(("1", "0", "0"), (CountOf("Not assigned to a room"), CountOf("Not assigned to a line"), CountOf("Addresses marked with comments")));
        var kitchen = Group("0/0/1");
        m.Edit("Comment", () => kitchen.Comment = "Ask the customer");
        Dragging.For([Second], m.Project.DefaultInstallation.Buildings.OfType<BuildingPart>().First(), [], false, false)!.Do();
        Settle();
        Assert.Equal(("0", "1"), (CountOf("Not assigned to a room"), CountOf("Addresses marked with comments")));
        NodeOf("Addresses marked").IsSelected = true;
        Settle();
        Assert.Same(kitchen, ((Row)Assert.Single(_window.Table.Items)!).Of);
        Workbench.Unlink([.. ObjectsOf(1), .. ObjectsOf(2)]);
        Settle();
        Assert.Equal((NodeOf("0/0/1") != null, "0", "3"), (true, CountOf("Groups Used"), CountOf("Addresses not assigned")));
    });

    [Fact]
    public void What_an_object_is_linked_with_is_told_with_its_groups_when_wanted() => With(() =>
    {
        Open();
        Workbench.Unlink([ObjectsOf(2)[0]]);
        Workbench.Link([ObjectsOf(2)[0]], [Group("0/0/1")]);
        Select("1.1.2");
        string Linked() => Below(RowOf(ObjectsOf(2)[0])).OfType<TextBlock>().Select(t => t.Text).First(t => t.Contains("Kitchen", StringComparison.Ordinal));
        Assert.Equal("Kitchen", Linked());
        Preferences.Current.ShowGroupsOfLinks = true;
        Preferences.Current.Save();
        Settle();
        Assert.Contains("Light", Linked());
        Assert.Contains("Switching", Linked());
    });
}
