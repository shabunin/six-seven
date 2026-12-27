using System.Windows;
using System.Windows.Controls;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    [Fact]
    public void Chrome_shows_breadcrumbs_overview_and_sidebar() => With(() =>
    {
        var model = Open();
        var devices = model.Project.DefaultInstallation.AllDevices.Of<Knx.Ets.Sdk.Project.Device>().ToArray();
        devices[0].IndividualAddressLoaded = true;
        devices[0].ApplicationProgramLoaded = true;
        devices[1].IndividualAddressLoaded = true;
        devices[1].ApplicationProgramLoaded = true;
        devices[1].ParametersLoaded = true;
        devices[1].CommunicationPartLoaded = true;
        _frame.Width = 1440;
        _frame.Height = 860;
        Settle();

        // The menu bar stays hidden until it is toggled.
        Assert.False(_window.Bar.IsVisible);
        Click(_window.MenuButton);
        Settle();
        Assert.True(_window.Bar.IsVisible);
        Click(_window.MenuButton);
        Settle();
        Assert.False(_window.Bar.IsVisible);

        // Selecting deeper nodes builds clickable breadcrumbs and Back/Forward history.
        Select("1.1  ");
        Select("1.1.2");
        Assert.Contains("›", _window.Breadcrumb.Text);
        Assert.Contains("1.1.2", _window.Breadcrumb.Text);
        Assert.True(_window.BackButton.IsEnabled);
        CaptureDemo(_frame, "chrome-device");

        // Parameters toolbar: Context Help and Highlight Changes.
        Page("rameters");
        Settle();
        Click(_window.Parameters.HighlightToggle);
        Settle();
        CaptureDemo(_frame, "chrome-parameters");

        // Back button returns to the previous node (1.1 line).
        Click(_window.BackButton);
        Settle();
        Assert.Contains("1.1", (string)_window.TablePage.ToolTip);
        Assert.True(_window.ForwardButton.IsEnabled);
        CaptureDemo(_frame, "chrome-workplace");

        // Right sidebar Properties sub-tabs (Settings / Comments / Info).
        // A line has its medium only among the settings, and its status not among the comments.
        Assert.Contains("Medium", Text);
        Click(_window.PropCommentsTab);
        Settle();
        Assert.DoesNotContain("Medium", Text);
        Assert.DoesNotContain("Status", Text);
        Click(_window.PropInfoTab);
        Settle();
        Assert.DoesNotContain("Medium", Text);
        Assert.Contains("Status", Text);
        Click(_window.PropSettingsTab);
        Settle();
        Assert.Contains("Medium", Text);

        // Right sidebar Accordion drawers (Groups, Undo History, Workspaces) and collapsed icon rail.
        Click(_window.SidebarGroupsBtn);
        Settle();
        Assert.True(_window.GroupsDrawer.IsVisible);
        Assert.Equal(["0 Light", "0/0 Switching", "0/0/1  Kitchen", "0/0/2  Hall", "2 Central", "2/1 All", "2/1/1  Everything off"], _window.SidebarGroups.List.Items.Cast<GroupLine>().Select(l => l.Text));
        CaptureDemo(_frame, "chrome-sidebar-groups");

        Click(_window.SidebarHistoryBtn);
        Settle();
        Assert.True(_window.HistoryDrawer.IsVisible);

        Press(0x73); // F4 collapses sidebar to the icon rail.
        Settle();
        Assert.False(_window.PropertiesPanel.IsVisible);
        Assert.True(_window.CollapsedRail.IsVisible);
        Press(0x73); // F4 expands sidebar again.
        Settle();
        Assert.True(_window.PropertiesPanel.IsVisible);
        Assert.False(_window.CollapsedRail.IsVisible);

        // Persistent Overview overlay while keeping the project open.
        Click(_window.BrandButton);
        Settle();
        Assert.True(_window.IsOverviewOpen);
        Assert.True(_window.OverviewHost.IsVisible);
        CaptureDemo(_frame, "chrome-overview");
        Click(_window.BrandButton);
        Settle();
        Assert.False(_window.IsOverviewOpen);
        Assert.False(_window.OverviewHost.IsVisible);
    });

    // The left Alt key, as a keyboard sends it.
    private const int EscapeKey = 0x1B, TabKey = 9, AltKey = 0xA4, LeftKey = 0x25, DownKey = 0x28, F4Key = 0x73;

    [Fact]
    public void Undo_history_drawer_names_the_steps() => With(() =>
    {
        Open();
        Second.Name = "Renamed";
        Settle();
        Click(_window.SidebarHistoryBtn);
        Settle();
        var step = _window.Model!.File.History.Undoable[^1].Description;
        Assert.NotEqual("", step);
        Assert.Equal("✓ " + step, _window.SidebarHistoryList.Items[0]);
    });

    [Fact]
    public void Escape_ends_a_cell_edit_and_hides_the_menu_bar_only_from_the_menu() => With(() =>
    {
        Open();
        Select("1.1  ");
        bool Editing() => Below(_window.Table).OfType<DataGridCell>().Any(c => c.IsEditing);
        Click(_window.MenuButton);
        Settle();
        _window.Table.Focus();
        _window.Table.SelectedIndex = 0;
        _window.Table.CurrentCell = new DataGridCellInfo(_window.Table.Items[0], _window.Table.Columns[1]);
        _window.Table.BeginEdit();
        Settle();
        Assert.True(Editing());
        Press(EscapeKey);
        Assert.False(Editing());
        Assert.True(_window.Bar.IsVisible);

        // In the menu Esc first closes the menu that is open, and then hides the bar.
        Click(_window.MenuButton);
        Settle();
        Press(AltKey);
        Assert.True(_window.Bar.IsKeyboardFocusWithin);
        Press(DownKey);
        Assert.Contains(_window.Bar.Items.OfType<MenuItem>(), m => m.IsSubmenuOpen);
        Press(EscapeKey);
        Assert.DoesNotContain(_window.Bar.Items.OfType<MenuItem>(), m => m.IsSubmenuOpen);
        Assert.True(_window.Bar.IsVisible);
        Press(EscapeKey);
        Assert.False(_window.Bar.IsVisible);
    });

    [Fact]
    public void Alt_alone_opens_the_menu_bar_and_with_another_key_it_is_a_shortcut() => With(() =>
    {
        Open();
        Select("1.1  ");
        Select("1.1.2");
        _window.Tree.Focus();
        Portable.Windows.Window.Key(AltKey, true);
        Press(LeftKey);
        Portable.Windows.Window.Key(AltKey, false);
        Settle();
        Assert.StartsWith("1.1  ", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text, StringComparison.Ordinal);
        Assert.False(_window.Bar.IsVisible);

        Press(AltKey);
        Assert.True(_window.Bar.IsVisible);
        Assert.True(_window.Bar.IsKeyboardFocusWithin);
        Press(EscapeKey);
        Assert.False(_window.Bar.IsVisible);
    });

    [Fact]
    public void A_panel_that_changes_its_kind_keeps_its_place_and_renames_its_tab() => With(() =>
    {
        Open();
        var first = _window.AddPanelTab("Topology");
        var second = _window.OpenPanel("Group Addresses", Dock.Bottom);
        Settle();
        _window.SwitchPanelKind(first, "Diagnostics");
        Settle();
        Assert.Equal(["Diagnostics", "Group Addresses"], _window.WorkPanels.Select(p => p.Kind));
        Assert.Equal("Diagnostics", Assert.IsAssignableFrom<TabItem>(_window.WorkPanels[0].Body.Parent).Header);
        Assert.Null(first.Body.Parent);

        _window.SwitchPanelKind(second, "Line Scan");
        Settle();
        Assert.Equal(["Diagnostics", "Line Scan"], _window.WorkPanels.Select(p => p.Kind));
        Assert.NotNull(_window.WorkPanels[1].Body.Parent);
        Assert.Null(second.Body.Parent);
    });

    [Fact]
    public void The_section_of_the_project_tree_is_kept_across_views_and_saved_workspaces() => With(() =>
    {
        Open();
        string[] Roots() => [.. _window.Tree.Items.Cast<ProjectNode>().Where(n => n.Key is Place).Select(n => n.Text)];
        _window.SetTreePart(Part.Buildings);
        Settle();
        Assert.Equal(["Buildings"], Roots());
        _window.NewWorkTab();
        Settle();
        _window.SwitchWorkTab(0);
        Settle();
        Assert.Equal("Buildings", _window.TreeTitle.Text);
        Assert.Equal(["Buildings"], Roots());

        _window.SaveLayout();
        _window.SetTreePart(null);
        Assert.True(Roots().Length > 1);
        _window.LoadLayout();
        Settle();
        Assert.Equal("Buildings", _window.TreeTitle.Text);
        Assert.Equal(["Buildings"], Roots());

        // A file of an older version has only the mark for the topology.
        Assert.Equal(Part.Topology, new SavedWorkspace(new("Project"), [], TopologyOnly: true).Section);
        Assert.Null(new SavedWorkspace(new("Project"), []).Section);
    });

    [Fact]
    public void The_overview_keeps_keys_and_focus_away_from_the_project_under_it() => With(() =>
    {
        Open();
        Select("1.1  ");
        _window.PropertiesColumn.Width = new GridLength(377);
        // It is not open, so nothing changes, also not the width of the properties.
        _window.SetOverview(false);
        Assert.Equal(377, _window.PropertiesColumn.Width.Value);

        Click(_window.BrandButton);
        Settle();
        Assert.True(_window.IsOverviewOpen);
        for (var i = 0; i < 30; i++)
        {
            Press(TabKey);
            Assert.False(_window.DockRoot.IsKeyboardFocusWithin);
        }
        Press(F4Key);
        Assert.True(_window.IsOverviewOpen);
        Assert.False(_window.PropertiesPanel.IsVisible);

        // Whoever asks for the diagnostics wants to see them, so the overview goes.
        Press('B', true);
        Settle();
        Assert.False(_window.IsOverviewOpen);
        Assert.True(Assert.Single(_window.WorkPanels).Diagnostics!.IsVisible);
        _window.ResetPanels();
        Settle();
        Assert.True(_window.PropertiesPanel.IsVisible);
        Assert.Equal(377, _window.PropertiesColumn.Width.Value);

        Click(_window.BrandButton);
        Settle();
        Press(EscapeKey);
        Assert.False(_window.IsOverviewOpen);
        Assert.True(_window.DockRoot.IsEnabled);
        Assert.True(_window.Tree.IsKeyboardFocusWithin);
    });

    [Fact]
    public void The_row_of_tabs_holds_what_belongs_to_the_chosen_thing() => With(() =>
    {
        // The other tables of a place have tabs too, and are not meant here.
        TabItem[] Tabs() => [.. _window.Pages.Items.OfType<TabItem>().Where(tab => tab.IsVisible && tab.DataContext is not Table)];
        // The start page needs no tab. The catalog brings its own, and one for the way back.
        Assert.True(_window.StartPage.IsSelected);
        Assert.Empty(Tabs());
        Press('K', true);
        Settle();
        Assert.Equal(new[] { _window.StartPage, _window.CatalogPage }, Tabs());
        Click(_window.StartPage);
        Settle();
        Assert.True(_window.StartPage.IsSelected);
        Assert.Empty(Tabs());

        Open();
        Select("1.1  ");
        Assert.Equal(new[] { _window.TablePage }, Tabs());
        CaptureDemo(_frame, "tabs-line");

        // The search of the table stands in the same row, at its end.
        Assert.True(_window.FindRows.IsVisible);
        var (tab, box) = (_window.TablePage.PointToScreen(new()), _window.FindRows.PointToScreen(new()));
        Assert.InRange(box.Y, tab.Y, tab.Y + _window.TablePage.ActualHeight);
        Assert.True(box.X > tab.X + _window.TablePage.ActualWidth);
        Assert.False(_window.ClearRows.IsVisible);
        Click(_window.FindRows);
        Type("two");
        Settle();
        Assert.Equal("two", _window.FindRows.Text);
        Assert.Single(_window.Table.Items);
        // The picture is taken when the last letter has been drawn.
        Settle(300);
        CaptureDemo(_frame, "tabs-search");
        Click(_window.ClearRows);
        Settle();
        Assert.Equal("", _window.FindRows.Text);
        Assert.Equal(2, _window.Table.Items.Count);
        Assert.False(_window.ClearRows.IsVisible);

        // A device has its objects and its parameters.
        Select("1.1.2");
        Assert.Equal(new[] { _window.TablePage, _window.ParametersPage }, Tabs());
        CaptureDemo(_frame, "tabs-device");
        Select("1.1  ");
        // What is for the whole project or the program is not in this row. It has panels.
        Menu("View", "Messages");
        Press('K', true);
        Settle();
        Assert.Equal(new[] { _window.TablePage }, Tabs());
        Assert.Equal(["Messages", "Catalog"], _window.WorkPanels.Select(p => p.Kind));

        // With the project closed the start page is back, again with no tab.
        Assert.True(_window.CloseProject());
        Settle();
        Assert.True(_window.StartPage.IsSelected);
        Assert.Empty(Tabs());
    });
}
