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

    /// <summary>One panel has a window of its own, and one stays in the main window. In that one 1.1.1 was chosen, and then 1.1.2 in the other one.</summary>
    /// <param name="isProject">It is the panel of the project that has the window of its own.</param>
    /// <param name="work">Gets the panel in its own window and the tree in the main window.</param>
    private void WithOneAlone(bool isProject, Action<ProjectView.WorkPanel, TreeView> work) => With(() =>
    {
        Open();
        OneAlone(isProject, work);
    });
    private void OneAlone(bool isProject, Action<ProjectView.WorkPanel, TreeView> work)
    {
        _frame.Height = 1000;
        Select("1.1  ");
        Select("1.1.1");
        Click(_window.MenuButton);
        var panel = _window.OpenPanel("Topology", Dock.Top);
        var pane = panel.Project!.Outline;
        foreach (var n in NodesOf(pane)) n.IsExpanded = true;
        var alone = isProject ? _window.ProjectPanel : panel;
        _window.FloatOrDock(alone);
        Settle();
        (alone.Floating!.Left, alone.Floating.Top) = (_frame.Left + _frame.ActualWidth, _frame.Top);
        Settle();
        var (there, here) = isProject ? (_window.Tree, pane) : (pane, _window.Tree);
        ClickLine(here, "1.1.1");
        ClickLine(there, "1.1.2");
        work(alone, here);
    }

    /// <summary>The devices that a review is for.</summary>
    private static string[] AddressesIn(DeviceReview w) => [.. Below(w).OfType<TextBlock>().Where(t => t.Text.StartsWith("1.1.", StringComparison.Ordinal)).Select(t => t.Text[..5]).Distinct()];

    /// <summary>A click in the main window gives the keyboard back to where it was there. But what is clicked on is for the device that was chosen last.</summary>
    [Theory, InlineData("button", false), InlineData("button", true), InlineData("keys", false), InlineData("keys", true), InlineData("busy", false), InlineData("finger", false), InlineData("menu", false), InlineData("menu", true),
        InlineData("menu with keys", false), InlineData("menu and back", false), InlineData("menu with Alt", false), InlineData("menu with F10", false), InlineData("menu with Alt and a letter", false),
        InlineData("quick", false), InlineData("dialog", false), InlineData("dialog", true), InlineData("window", false), InlineData("window", true), InlineData("field", false), InlineData("undo", false)]
    public void Panels_in_a_window_of_their_own_keep_what_the_main_window_is_for(string way, bool isProject) => WithOneAlone(isProject, (alone, here) =>
    {
        switch (way)
        {
            // The device was found with the arrows, so no click came before that on the button.
            case "keys": Press(UpKey); Press(DownKey); break;
            case "busy": ClickAtOnce(_window.DeleteQuick, true); break;
            case "finger": ClickAtOnce(_window.DeleteQuick, false); break;
            case "menu": Menu("Edit", "_Delete"); break;
            case "menu with keys" or "menu and back" or "menu with Alt" or "menu with F10" or "menu with Alt and a letter":
                var edit = _window.EditMenu;
                if (way is "menu with keys" or "menu and back") Click(edit);
                else
                {
                    // The keyboard is in the tree of the main window. The path at the top tells the panel that was used last.
                    OpenAndCloseAList();
                    Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, here.IsKeyboardFocusWithin));
                    if (way == "menu with Alt and a letter") Chord('E', AltKey);
                    else { Press(way == "menu with Alt" ? AltKey : F10Key); Type("e"); }
                    Assert.True(edit.IsSubmenuOpen);
                }
                Settle(300);
                if (way == "menu and back") { Press(EscapeKey); Press(EscapeKey); Assert.True(here.IsKeyboardFocusWithin); break; }
                var line = edit.Items.OfType<MenuItem>().Single(i => i.Header is "_Delete");
                for (var i = 0; i < 40 && !line.IsHighlighted; i++) Press(DownKey);
                Press(Enter);
                break;
            case "quick":
                Click(_window.Quick);
                Settle();
                Type("delete");
                Assert.Equal("Delete", ChosenOf(QuickNow));
                Press(Enter);
                break;
            case "dialog":
                InWindow<DeviceReview>(() => { Click(_window.DownloadList); Settle(300); TakeOffered("Check Devices…"); }, w =>
                {
                    Assert.Equal(["1.1.2"], AddressesIn(w));
                    Press(EscapeKey);
                });
                break;
            case "field":
                Click(Below(_window.PropertiesBody).OfType<TextBox>().First(t => t.IsVisible && t.Text == "Two channels"));
                Press(A, true);
                Type("kitchen");
                Press(Enter);
                Assert.Equal(["", "kitchen"], _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().OrderBy(d => d.Address).Select(d => d.Name));
                break;
            case "window":
                // It stays open beside the main window, and that one gets the keyboard when it is closed.
                var compared = new CompareWindow(_frame, [Second]);
                compared.Show();
                Settle();
                Click(compared.CloseButton);
                Settle(300);
                Assert.True(here.IsKeyboardFocusWithin);
                break;
            case "undo":
                // These keys are for the whole project.
                OpenAndCloseAList();
                Assert.True(here.IsKeyboardFocusWithin);
                foreach (var key in "SZY") Press(key, true);
                break;
        }
        Settle();
        if (way == "menu and back" || way is not ("busy" or "finger" or "quick") && !way.StartsWith("menu", StringComparison.Ordinal)) Click(_window.DeleteQuick);
        // Nothing that comes a little later changes it.
        Settle(300);
        Assert.Equal(["1.1.1"], AddressesOfDevices);
        // It is still the one in its own window that is used. The path at the top tells it.
        if (isProject) Assert.Contains(" › ", _window.Breadcrumb.Text); else Assert.Equal("Topology", _window.Breadcrumb.Text);
    });

    /// <summary>A click with no way of the mouse to it that the window has heard of.</summary>
    /// <param name="isBusy">The computer is busy, and the window hears of the way and the press at once. Otherwise it is a finger, and there is no way.</param>
    private static void ClickAtOnce(UIElement e, bool isBusy)
    {
        var (at, clock) = (Place(e), Environment.TickCount);
        var (x, y) = ((int)at.X, (int)at.Y);
        var window = Portable.Windows.Window.At(x, y)!.Root;
        if (isBusy) Portable.Windows.Mouse.Move(window, x, y);
        Portable.Windows.Mouse.Press(window, 0, true, x, y, clock);
        Settle();
        Portable.Windows.Mouse.Press(window, 0, false, x, y, clock + 40);
        Settle();
    }

    [Theory, InlineData("line"), InlineData("title"), InlineData("window"), InlineData("window with the mouse in it"), InlineData("arrow"), InlineData("copy"), InlineData("key"), InlineData("smaller"), InlineData("back"), InlineData("group")]
    public void Panels_in_a_window_of_their_own_are_left_by_going_to_the_main_window(string way) => WithOneAlone(false, (alone, here) =>
    {
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        switch (way)
        {
            case "line": ClickLine(here, "1.1.1"); break;
            case "title": ClickAt(Place(_window.StateRoom)); break;
            case "window":
                // As with the keys that go from one window to the next, wherever the mouse is.
                Point(_frame, Place(_window.WorkplaceBar));
                Press(ControlKey);
                _frame.Activate();
                break;
            case "window with the mouse in it":
                Point(_frame, Place(here));
                _frame.Activate();
                break;
            case "arrow" or "copy" or "key":
                OpenAndCloseAList();
                Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, here.IsKeyboardFocusWithin));
                if (way == "arrow") { Press(UpKey); Press(DownKey); }
                else if (way == "copy") { Press('C', true); Assert.Equal("Device copied", _window.Word.Text); }
                else
                {
                    // Until now the path at the top has told another device. So the first press only goes to the panel that has the keyboard.
                    Press(Delete);
                    Assert.Contains("1.1.1", _window.Breadcrumb.Text);
                    Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);
                    Press(Delete);
                }
                break;
            case "smaller":
                alone.Floating!.WindowState = WindowState.Minimized;
                Point(_frame, Place(_window.WorkplaceBar));
                _frame.Activate();
                break;
            case "back": Click(_window.BackButton); break;
            case "group":
                Click(_window.SidebarGroupsBtn);
                Settle();
                Click(HeadOfLine("0/0/1"), 2);
                break;
        }
        // A click may come right after the window.
        Settle(300);
        if (way == "back") { Assert.EndsWith("1.1  Living", _window.Breadcrumb.Text); return; }
        if (way == "group") { Assert.Contains("0/0/1", _window.Breadcrumb.Text); Assert.Equal([Group("0/0/1")], _window.Selection); return; }
        if (way != "key")
        {
            Assert.Contains("1.1.1", _window.Breadcrumb.Text);
            Click(_window.DeleteQuick);
            Settle();
        }
        Assert.Equal(["1.1.2"], AddressesOfDevices);
    });

    /// <summary>The key that closes a panel is for the one that has the keyboard, and not for the view with all of them. First the path at the top tells it.</summary>
    [Fact]
    public void Panels_are_closed_by_the_key_where_the_keyboard_is() => WithOneAlone(true, (alone, here) =>
    {
        OpenAndCloseAList();
        Assert.True(here.IsKeyboardFocusWithin);
        Press('W', true);
        Settle();
        Assert.Single(_window.WorkPanels);
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        Press('W', true);
        Settle();
        Assert.Empty(_window.WorkPanels);
        Assert.NotNull(_window.Model);
    });

    /// <summary>A click on the heading of a column leaves the keyboard in the panel beside it. But the user works in the one with the heading.</summary>
    [Theory, InlineData("button"), InlineData("menu"), InlineData("key"), InlineData("window")]
    public void Panels_that_are_used_without_the_keyboard_keep_what_the_main_window_is_for(string way) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Select("1.1  ");
        Select("1.1.1");
        Click(_window.MenuButton);
        var pane = _window.OpenPanel("Topology", Dock.Top).Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        Settle();
        ClickLine(pane.Outline, "1.1.2");
        ClickLine(_window.Tree, "1.1.1");
        Click(Below(pane.List).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>().First(h => h is { IsVisible: true, Column: not null }));
        Settle();
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, _window.Tree.IsKeyboardFocusWithin));
        switch (way)
        {
            case "button": Click(_window.DeleteQuick); break;
            case "menu": Menu("Edit", "_Delete"); break;
            case "key": Press(Delete); break;
            case "window":
                // The user looks at something else, and comes back.
                var other = new Window { Width = 200, Height = 100 };
                other.Show();
                other.Activate();
                Settle();
                _frame.Activate();
                Settle(300);
                Assert.True(_window.Tree.IsKeyboardFocusWithin);
                Click(_window.DeleteQuick);
                break;
        }
        Settle();
        Assert.Equal(["1.1.1"], AddressesOfDevices);
        Assert.Equal("Topology", _window.Breadcrumb.Text);
    });

    [Fact]
    public void Panels_are_used_again_by_a_click_on_their_tab() => WithOneAlone(false, (alone, here) =>
    {
        _window.AddPanelTab("Buildings", _window.ProjectPanel);
        var tab = PanelDock.Group(_window.Primary)!.Items.OfType<PageTab>().Single(t => t.Content == _window.Primary);
        Click(tab);
        Settle();
        ClickLine(alone.Project!.Outline, "1.1.2");
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        // It is in front already.
        Click(tab);
        Settle();
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.2"], AddressesOfDevices);
    });

    /// <summary>An app can have tabs too. None of them is the tab of a panel.</summary>
    [Fact]
    public void Panels_with_tabs_inside_are_not_taken_for_the_one_of_the_project() => WithOneAlone(false, (alone, here) =>
    {
        // The panel of the project is still seen below these two.
        var panel = _window.AddPanelTab("Messages", _window.OpenPanel("Buildings", Dock.Top));
        PageTab first = new() { Header = "First", Content = new Grid() }, second = new() { Header = "Second", Content = new Grid() };
        panel.Messages!.Content = new PageTabs { Items = { first, second } };
        Settle();
        ClickLine(alone.Project!.Outline, "1.1.2");
        Assert.True(_window.DeleteQuick.IsEnabled);
        Click(first);
        Settle();
        Assert.Equal("Messages", _window.Breadcrumb.Text);
        // The tree that was used last is the one in the other window, and not that of the project. There is nothing for the button here.
        Assert.False(_window.DeleteQuick.IsEnabled);
    });

    /// <summary>The keyboard is where it was in the main window then.</summary>
    private void OpenAndCloseAList()
    {
        Click(_window.DownloadList);
        Settle(300);
        Press(EscapeKey);
        Settle();
    }
    private UIElement HeadOfLine(string group) => Below(SideLine(group)).OfType<TextBlock>().First(t => t.IsVisible && t.Text.Length > 0);

    [Fact]
    public void Panels_with_a_search_in_a_window_of_its_own_keep_the_check_for_what_was_found() => With(() =>
    {
        Open();
        _frame.Height = 1000;
        ClickLine(_window.Tree, "Topology");
        Select("1.1.1");
        var panel = _window.ShowTool("Project Search");
        var search = panel.Search!;
        search.Find("two channels", SearchView.Everything);
        _window.FloatOrDock(panel);
        Settle();
        (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left + _frame.ActualWidth, _frame.Top);
        Settle();
        ClickLine(_window.Tree, "1.1.1");
        ClickLine(search.Results, "1.1.2");
        InWindow<DeviceReview>(() => Click(_window.CheckQuick), w => Assert.Equal(["1.1.2"], AddressesIn(w)));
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

    /// <summary>The button at the top is for the device again, and the properties tell it.</summary>
    [Fact]
    public void Panels_with_a_tree_show_the_properties_of_what_is_still_chosen() => With(() =>
    {
        Open();
        Select("1.1.1");
        var pane = _window.OpenPanel("Topology", Dock.Top).Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        Settle();
        ClickLine(pane.Outline, "1.1.2");
        Assert.Equal("Device", _window.PropertiesTitle.Text);
        var row = Below(pane.List).OfType<DataGridRow>().First();
        ClickAt(row.PointToScreen(new(60, row.ActualHeight / 2)));
        Settle();
        Assert.Equal("Group object", _window.PropertiesTitle.Text);
        Hold(ControlKey, () => ClickAt(row.PointToScreen(new(80, row.ActualHeight / 2))));
        Settle();
        Assert.Equal("Device", _window.PropertiesTitle.Text);
    });

    /// <summary>They are for the same things as the buttons, as with the tree and the table of the project.</summary>
    [Fact]
    public void Panels_with_a_tree_show_the_properties_of_all_that_is_chosen() => With(() =>
    {
        Open();
        Select("1.1.1");
        var pane = _window.OpenPanel("Topology", Dock.Top).Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        Settle();
        ClickLine(pane.Outline, "1.1  ");
        Assert.Equal("Line", _window.PropertiesTitle.Text);
        var rows = Below(pane.List).OfType<DataGridRow>().ToList();
        Click(rows[0]);
        Settle();
        Assert.Equal("Device", _window.PropertiesTitle.Text);
        Hold(ControlKey, () => Click(rows[1]));
        Settle();
        Assert.Equal("Device ×2", _window.PropertiesTitle.Text);
        // The table is filled again after a change, and the same two are chosen in it.
        Second.Name = "New";
        Settle();
        Assert.Equal(("Device ×2", 2), (_window.PropertiesTitle.Text, pane.List.SelectedItems.Count));
        // The two are in the table of this line too, but the line is meant now. It is no thing, and the tree of the project shows the project then.
        ClickLine(pane.Outline, "Topology");
        Assert.Equal(("Project", false), (_window.PropertiesTitle.Text, _window.DeleteQuick.IsEnabled));
        Second.Name = "Changed";
        Settle();
        Assert.Equal(("Topology", "Project"), (_window.Breadcrumb.Text, _window.PropertiesTitle.Text));
    });

    /// <summary>An object is taken from the group address that is chosen in the panel, and stays with the others. What is chosen then is the address itself.</summary>
    [Fact]
    public void Panels_with_a_tree_take_an_object_from_one_address() => With(() =>
    {
        Open();
        Select("1.1.1");
        var o = ObjectsOf(2)[1];
        Workbench.Unlink([o]);
        Workbench.Link([o], [Group("0/0/1"), Group("0/0/2")]);
        var pane = _window.OpenPanel("Group Addresses", Dock.Top).Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        Settle();
        ClickLine(pane.Outline, "0/0/1");
        Click(Below(pane.List).OfType<DataGridRow>().First(r => r.Item is Row row && row.Of == o));
        Settle();
        Assert.Equal("Group object", _window.PropertiesTitle.Text);
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["0/0/2"], LinksOf(o));
        Assert.Equal("Group address", _window.PropertiesTitle.Text);
        Click(_window.DeleteQuick);
        Settle();
        Assert.DoesNotContain(_window.Model!.Project.DefaultInstallation.AllGroupAddresses.OfType<GroupAddress>(), g => g.AddressString == "0/0/1");
    });

    /// <summary>An app for devices is a page of the project, so the project shows the device first.</summary>
    [Theory, InlineData("menu", true), InlineData("menu", false), InlineData("quick", true), InlineData("rows", false), InlineData("rows, and one was looked for in the project", false),
        InlineData("rows, and both were looked for in the project", false), InlineData("rows, and the panel of the project is closed", false)]
    public void Panels_with_a_tree_give_their_devices_to_an_app(string way, bool hasOwnWindow) => With(() =>
    {
        _frame.Height = 1000;
        App("dca", "M-00FA_A-1234-56-7890");
        Open("1234-56-7890");
        Click(_window.MenuButton);
        // Nothing is chosen that an app could be for.
        Select("1.1  ");
        var areRows = way.StartsWith("rows", StringComparison.Ordinal);
        var wanted = way.Contains("one was", StringComparison.Ordinal) ? "1.1.2" : way.Contains("both", StringComparison.Ordinal) ? "1.1." : "";
        _window.FindRows.Text = wanted;
        var panel = _window.OpenPanel("Topology", Dock.Top);
        if (way.EndsWith("closed", StringComparison.Ordinal)) _window.RemovePanel(_window.ProjectPanel);
        if (hasOwnWindow)
        {
            _window.FloatOrDock(panel);
            Settle();
            (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left + _frame.ActualWidth, _frame.Top);
        }
        var pane = panel.Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        Settle();
        if (areRows)
        {
            ClickLine(pane.Outline, "1.1  ");
            var rows = Below(pane.List).OfType<DataGridRow>().ToList();
            Click(rows[0]);
            Hold(ControlKey, () => Click(rows[1]));
            Settle();
        }
        else ClickLine(pane.Outline, "1.1.2");
        Assert.DoesNotContain("Set up", Text);
        if (way == "quick")
        {
            Click(_window.Quick);
            Settle();
            Type("test app");
            Assert.Equal("Test app", ChosenOf(QuickNow));
            Press(Enter);
        }
        else Menu("Apps", "Test app");
        Settle();
        Assert.Contains(areRows ? "Set up 1.1.1, 1.1.2" : "Set up 1.1.2", Text);
        Assert.NotEqual("Topology", _window.Breadcrumb.Text);
        // What was looked for goes only when it hides one of them.
        Assert.Equal(wanted == "1.1." ? wanted : "", _window.FindRows.Text);
    });

    /// <summary>As with the button Check, what is highlighted in the results is meant. When there are none, it is the choice of the project.</summary>
    [Theory, InlineData("two channels"), InlineData("nothing has this name")]
    public void Panels_with_a_search_give_the_highlighted_device_to_an_app(string text) => With(() =>
    {
        _frame.Height = 1000;
        App("dca", "M-00FA_A-1234-56-7890");
        Open("1234-56-7890");
        Click(_window.MenuButton);
        Select("1.1  ");
        Click(Below(_window.Table).OfType<DataGridRow>().ToList()[text == "two channels" ? 0 : 1]);
        var search = _window.ShowTool("Project Search").Search!;
        search.Find(text, SearchView.Everything);
        Settle();
        if (search.Results.Items.Count > 0) ClickLine(search.Results, "1.1.2");
        Assert.Equal("Project Search", _window.Breadcrumb.Text);
        Assert.DoesNotContain("Set up", Text);
        Assert.Empty(Answer(_ => true, () => Menu("Apps", "Test app")));
        Assert.Contains("Set up 1.1.2", Text);
    });

    /// <summary>In that panel nothing can be chosen for an app, so the choice of the project stays as it is.</summary>
    [Fact]
    public void Panels_without_a_choice_leave_all_devices_of_the_project_to_an_app() => With(() =>
    {
        _frame.Height = 1000;
        App("dca", "M-00FA_A-1234-56-7890");
        Open("1234-56-7890");
        Click(_window.MenuButton);
        Select("1.1  ");
        var rows = Below(_window.Table).OfType<DataGridRow>().ToList();
        Click(rows[0]);
        Hold(ControlKey, () => Click(rows[1]));
        Settle();
        var topology = _window.OpenPanel("Topology", Dock.Top);
        foreach (var n in NodesOf(topology.Project!.Outline)) n.IsExpanded = true;
        Settle();
        ClickLine(topology.Project.Outline, "1.1  ");
        _window.FocusPanel(_window.OpenPanel("Messages", Dock.Top));
        Settle();
        Assert.Equal("Messages", _window.Breadcrumb.Text);
        Menu("Apps", "Test app");
        Settle();
        Assert.Contains("Set up 1.1.1, 1.1.2", Text);
        // It is in the panel of the project, and the user goes there with it.
        Assert.StartsWith("Topology › ", _window.Breadcrumb.Text);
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
