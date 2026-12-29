using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core.Sessions;

namespace SixSeven.Host.Tests;

// Several panels have a choice of their own. These tests ask for which of them the properties, the buttons and the keys are.
public sealed partial class WindowTests
{
    /// <summary>A panel with a tree stands above that of the project, and all its lines are open.</summary>
    private ProjectPane OpenTree(string kind)
    {
        var pane = _window.OpenPanel(kind, Dock.Top).Project!;
        // The search folders at the top stay closed.
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        Settle();
        return pane;
    }

    /// <summary>A panel in a window of its own that covers no other one.</summary>
    private Window OpenInWindow(string kind)
    {
        var panel = _window.OpenPanel(kind, Dock.Top);
        _window.FloatOrDock(panel);
        Settle();
        (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left, _frame.Top + _frame.ActualHeight);
        Settle();
        return panel.Floating;
    }

    /// <summary>The panel Topology stands above that of the project. 1.1.1 was chosen in the project, and then 1.1.2 in the panel.</summary>
    private void WithTwoTrees(Action<ProjectPane> work) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Select("1.1  ");
        Select("1.1.1");
        Click(_window.MenuButton);
        var pane = OpenTree("Topology");
        ClickLine(_window.Tree, "1.1.1");
        ClickLine(pane.Outline, "1.1.2");
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        work(pane);
    });

    private static TreeViewItem ItemOf(TreeView tree, string text) => Below(tree).OfType<TreeViewItem>().First(i => i.DataContext is ProjectNode n && n.Text.StartsWith(text, StringComparison.Ordinal));
    private static DataGridRow RowWith(DataGrid list, DomObject of) => Below(list).OfType<DataGridRow>().First(r => r.Item is Row row && row.Of == of);
    private string[] NamesOfDevices => [.. Site.AllDevices.Of<Device>().OrderBy(d => d.Address).Select(d => d.Name)];
    private TextBox PropertyWith(string text) => Below(_window.PropertiesBody).OfType<TextBox>().First(t => t.IsVisible && t.Text == text);

    /// <summary>The user is at the messages when the device goes, so its panel is not the one that is used.</summary>
    [Fact]
    public void Properties_do_not_stay_at_a_device_that_is_gone() => WithTwoTrees(pane =>
    {
        _window.FocusPanel(_window.OpenPanel("Messages", Dock.Top));
        Settle();
        Assert.Equal(("Messages", "Device"), (_window.Breadcrumb.Text, _window.PropertiesTitle.Text));
        Workbench.Delete([Second]);
        Settle();
        Assert.Equal(("Messages", "Line"), (_window.Breadcrumb.Text, _window.PropertiesTitle.Text));
    });

    /// <summary>The keyboard stays in the app. What it has led to is what the user looks at.</summary>
    [Theory, InlineData("1.1.1"), InlineData("1.1.2")]
    public void Properties_are_for_the_device_that_an_app_has_led_to(string before) => WithTwoTrees(pane =>
    {
        ClickLine(_window.Tree, before);
        ClickLine(pane.Outline, "1.1.2");
        Second.Name = "Second";
        _window.FocusPanel(_window.OpenPanel("Messages", Dock.Top));
        Settle();
        Assert.Equal("Second", PropertyWith("Second").Text);
        var first = Site.AllDevices.Of<Device>().Single(d => d.Address == 1);
        first.Name = "First";
        Assert.True(_window.Model!.Project.Root.NavigateToDevice(first));
        Settle();
        Assert.Equal("First", PropertyWith("First").Text);
        Assert.Equal("Messages", _window.Breadcrumb.Text);
    });

    /// <summary>
    /// The app has a window of its own, as the messages here. What it has led to is chosen in the project, and the properties show it. So the button at
    /// the top is for that too, and not for what was chosen somewhere else before.
    /// </summary>
    [Theory, InlineData("Topology"), InlineData("Project Search")]
    public void The_buttons_are_for_the_device_that_an_app_has_led_to(string before) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Select("1.1  ");
        Select("1.1.2");
        Click(_window.MenuButton);
        var app = OpenInWindow("Messages");
        if (before == "Topology") ClickLine(OpenTree(before).Outline, "1.1.2");
        else
        {
            var search = _window.ShowTool(before).Search!;
            search.Find("two channels", SearchView.Everything);
            Settle();
            ClickLine(search.Results, "1.1.2");
        }
        Assert.Equal(before, _window.Breadcrumb.Text);
        app.Activate();
        Settle();
        Assert.True(_window.Model!.Project.Root.NavigateToDevice(Site.AllDevices.Of<Device>().Single(d => d.Address == 1)));
        Settle();
        Click(_window.DeleteQuick);
        Settle(300);
        Assert.Equal(["1.1.2"], AddressesOfDevices);
    });

    /// <summary>Who works in a panel with a tree goes on with what is chosen there, whatever an app does meanwhile.</summary>
    [Fact]
    public void Properties_stay_when_an_app_goes_somewhere_beside() => WithTwoTrees(pane =>
    {
        Second.Name = "Second";
        Assert.True(_window.Model!.Project.Root.NavigateToDevice(Site.AllDevices.Of<Device>().Single(d => d.Address == 1)));
        Settle();
        Assert.Equal(("Topology", "Second"), (_window.Breadcrumb.Text, PropertyWith("Second").Text));
    });

    /// <summary>The panel of the project is closed, so nobody sees where the app has led to. The user looks at the other tree.</summary>
    [Fact]
    public void Properties_stay_when_an_app_goes_somewhere_that_is_not_seen() => WithTwoTrees(pane =>
    {
        Second.Name = "Second";
        _window.RemovePanel(_window.ProjectPanel);
        _window.OpenPanel("Messages", Dock.Top);
        Settle();
        _window.Model!.Project.Root.NavigateToDevice(Site.AllDevices.Of<Device>().Single(d => d.Address == 1));
        Settle();
        Assert.Equal(("Messages", "Second"), (_window.Breadcrumb.Text, PropertyWith("Second").Text));
    });

    /// <summary>The user goes on in the app of an agent, and it leads somewhere too. It runs on a thread of its own, and has its own copy of the project.</summary>
    [Fact]
    public void Properties_are_for_the_address_that_an_app_of_an_agent_has_led_to() => WithAgent(AgentLevel.Full, agent =>
    {
        _window.Add(TestApps.PackList(_folder));
        _frame.Height = 1000;
        var pane = OpenTree("Topology");
        ClickLine(pane.Outline, "1.1.21");
        OpenApp(agent, "", "Address list");
        var app = ItsPanel;
        Click(app.Page.TakeButton);
        Until(() => app.Page.Words.Text == "Taken over from Claude (Anna).");
        ClickAt(InApp(app, e => e is TextBlock { Text: "Hall" }));
        Assert.Equal(("Address list", "Device"), (_window.Breadcrumb.Text, _window.PropertiesTitle.Text));
        ClickAt(InApp(app, e => e is TextBlock { Text: "Show in the project" }));
        Until(() => _window.PropertiesTitle.Text != "Device");
        Assert.Equal(("Address list", "Group address"), (_window.Breadcrumb.Text, _window.PropertiesTitle.Text));
    });

    /// <summary>The project is behind the tab of the catalog or of the messages. An app goes somewhere there, and the user still sees the room that they have chosen.</summary>
    [Theory, InlineData("Catalog"), InlineData("Messages")]
    public void What_is_chosen_stays_when_an_app_goes_somewhere_behind_a_tab(string kind) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Click(_window.MenuButton);
        Select("0/0");
        var pane = OpenTree("Buildings");
        ClickLine(pane.Outline, "Kitchen");
        var front = _window.AddPanelTab(kind, _window.ProjectPanel);
        Settle();
        Assert.False(_window.Primary.IsVisible);
        Assert.True(_window.Model!.Project.Root.NavigateToDevice(Second));
        Settle();
        Assert.Equal((kind, "Building part"), (_window.Breadcrumb.Text, _window.PropertiesTitle.Text));
        if (kind == "Catalog") Assert.Contains(Below(front.Body).OfType<ButtonBase>(), b => b.IsVisible && b.Content is string text && text.Contains("Kitchen", StringComparison.Ordinal));
        // It has gone there all the same.
        _window.FocusPanel(null);
        Settle();
        Assert.Contains("1.1.2", _window.Breadcrumb.Text);
    });

    /// <summary>
    /// A device is chosen in the table of a room, and then the user goes back to the room in the tree, which has been chosen all the time. The room is
    /// meant then, and Delete must not take the device. The other way it is the device again.
    /// </summary>
    [Theory, InlineData(true, "mouse"), InlineData(true, "keys"), InlineData(false, "mouse"), InlineData(false, "keys")]
    public void The_line_of_the_tree_is_meant_when_the_user_goes_back_to_it(bool isInPanel, string way) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Click(_window.MenuButton);
        Select("0/0");
        var (tree, list) = isInPanel && OpenTree("Buildings") is { } pane ? (pane.Outline, pane.List) : (_window.Tree, _window.Table);
        foreach (var n in NodesOf(tree)) n.IsExpanded = true;
        Settle();
        ClickLine(tree, "Kitchen");
        var first = Below(list).OfType<DataGridRow>().First();
        Click(first);
        Settle();
        Assert.Equal("Device", _window.PropertiesTitle.Text);
        if (way == "mouse") ClickLine(tree, "Kitchen"); else ItemOf(tree, "Kitchen").Focus();
        Settle();
        Assert.Equal(("Building part", 1), (_window.PropertiesTitle.Text, list.SelectedItems.Count));
        if (way == "mouse") Click(first); else Below(first).OfType<DataGridCell>().First().Focus();
        Settle();
        Assert.Equal("Device", _window.PropertiesTitle.Text);
        ClickLine(tree, "Kitchen");
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);
        Assert.DoesNotContain(AllParts, p => p.Name == "Kitchen");
    });

    /// <summary>A name is typed for a device, and the next click chooses something else. Nobody has to press Enter in between, also with panels in several windows.</summary>
    [Theory]
    [InlineData(true, false, "line"), InlineData(true, false, "row"), InlineData(true, false, "its line"), InlineData(true, true, "line"), InlineData(true, true, "row"), InlineData(true, true, "its line")]
    [InlineData(false, false, "line"), InlineData(false, false, "row"), InlineData(false, false, "its line"), InlineData(false, true, "line"), InlineData(false, true, "row"), InlineData(false, true, "its line")]
    public void What_is_typed_in_a_property_counts_when_something_else_is_chosen(bool isInPanel, bool isAlone, string next)
    {
        if (isAlone) WithOneAlone(!isInPanel, (alone, here) => Look(isInPanel ? alone.Project : null));
        else WithTwoTrees(pane => Look(isInPanel ? pane : null));
        void Look(ProjectPane? pane)
        {
            var (tree, list) = pane != null ? (pane.Outline, pane.List) : (_window.Tree, _window.Table);
            var first = Site.AllDevices.Of<Device>().Single(d => d.Address == 1);
            if (next == "line") ClickLine(tree, "1.1.2");
            else
            {
                ClickLine(tree, "1.1  ");
                Click(RowWith(list, Second));
                Settle();
            }
            Click(PropertyWith("Two channels"));
            Press(A, true);
            Type("kitchen");
            if (next == "line") ClickLine(tree, "1.1.1");
            else if (next == "row") Click(RowWith(list, first));
            else ClickLine(tree, "1.1  ");
            Settle();
            Assert.Equal(["", "kitchen"], NamesOfDevices);
            Assert.Equal(next == "its line" ? "Line" : "Device", _window.PropertiesTitle.Text);
        }
    }

    /// <summary>Nobody has to press Enter in a field. To leave it is enough, also with a click that goes to another panel.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void What_is_typed_in_a_property_counts_when_the_next_click_is_in_another_panel(bool isInProject) => WithTwoTrees(pane =>
    {
        var (here, there) = isInProject ? (_window.Tree, pane.Outline) : (pane.Outline, _window.Tree);
        ClickLine(there, "1.1.1");
        ClickLine(here, "1.1.2");
        Click(PropertyWith("Two channels"));
        Press(A, true);
        Type("kitchen");
        ClickLine(there, "1.1.1");
        Assert.Equal(["", "kitchen"], NamesOfDevices);
    });

    /// <summary>Each row that is chosen again could be a change of its own. With thousands of rows the window would stand still after each step in the project.</summary>
    [Fact]
    public void Many_chosen_rows_stay_chosen_in_a_panel_without_much_work() => With(() =>
    {
        var m = Open();
        _frame.Height = 1000;
        var range = Site.GroupRanges.Of<GroupRange>().First().GroupRanges.Of<GroupRange>().First();
        range.GroupAddresses.Add("Lamp", 200);
        Settle();
        var pane = OpenTree("Group Addresses");
        ClickLine(pane.Outline, "0/0");
        Click(Below(pane.List).OfType<DataGridRow>().First());
        Press(A, true);
        var all = pane.List.Items.Count;
        Assert.Equal((true, all), (all > 200, pane.List.SelectedItems.Count));
        var changes = 0;
        pane.List.SelectionChanged += (_, _) => changes++;
        Group("0/0/1").Name = "Changed";
        Settle();
        Assert.Equal(all, pane.List.SelectedItems.Count);
        Assert.InRange(changes, 0, 3);
        Assert.Equal($"Group address ×{all}", _window.PropertiesTitle.Text);
        // Those that are not found are not chosen any more, and the others are.
        pane.Query.Text = "Lamp";
        Settle();
        Assert.Equal((200, 200), (pane.List.Items.Count, pane.List.SelectedItems.Count));
        Assert.InRange(changes, 0, 6);
    });

    /// <summary>The project may show another table of the room, or not have the line at all in what it shows of the tree, or be closed.</summary>
    [Theory, InlineData("other table"), InlineData("other part"), InlineData("closed")]
    public void An_app_gets_all_devices_that_are_chosen_in_a_panel(string way) => With(() =>
    {
        _frame.Height = 1000;
        App("dca", "M-00FA_A-1234-56-7890");
        Open("1234-56-7890");
        Click(_window.MenuButton);
        var devices = Site.AllDevices.Of<Device>().ToList();
        if (way == "other table")
        {
            RoomOf("Kitchen").Link(devices);
            Settle();
            Select("Kitchen");
            _window.ShowTable("Functions");
        }
        else
        {
            foreach (var d in devices) d.Building?.Unlink(d);
            Settle();
            _window.SetTreePart(Part.Topology);
            // Nor are the devices in the table.
            Select("1.1.1");
        }
        Settle();
        var pane = OpenTree("Buildings");
        if (way == "closed") _window.RemovePanel(_window.ProjectPanel);
        foreach (var folders in pane.Outline.Items.Cast<ProjectNode>()) folders.IsExpanded = true;
        Settle();
        ClickLine(pane.Outline, way == "other table" ? "Kitchen" : "Not assigned to a room");
        var rows = Below(pane.List).OfType<DataGridRow>().ToList();
        Click(rows[0]);
        Hold(ControlKey, () => Click(rows[1]));
        Settle();
        Assert.Equal("Device ×2", _window.PropertiesTitle.Text);
        Menu("Apps", "Test app");
        Settle();
        Assert.Contains("Set up 1.1.1, 1.1.2", Text);
    });

    /// <summary>In a terminal the tree has items only for the lines in sight. One that comes back must not say that it is chosen because it was so before.</summary>
    [Fact]
    public void A_panel_with_a_tree_stays_at_the_line_that_was_chosen_last() => With(() =>
    {
        Open();
        var area = Site.Areas.Of<Area>().First();
        var lines = Enumerable.Range(0, 3).Select(n => area.Lines.Add($"Line {n}", 1).First()).ToList();
        foreach (var l in lines) Site.AllDevices.Copy([Site.AllDevices.Of<Device>().First()], l, 40);
        Settle();
        var pane = OpenTree("Topology");
        var scroller = (ScrollViewer)pane.Outline.Template.FindName("_tv_scrollviewer_", pane.Outline);
        (pane.Outline.ItemsPanel, scroller.CanContentScroll) = (new(new(typeof(VirtualizingStackPanel))), true);
        scroller.ScrollToHome();
        Settle(300);
        ClickLine(pane.Outline, "1.1.1");
        // The item with the keyboard would stay.
        Click(Below(pane.List).OfType<DataGridRow>().First());
        scroller.ScrollToEnd();
        Until(() => !Below(pane.Outline).OfType<TextBlock>().Any(t => t.Text.StartsWith("1.1.1 ", StringComparison.Ordinal)));
        var last = $"{lines[^1].AddressString}.40";
        ClickLine(pane.Outline, last);
        Assert.StartsWith(last, pane.Line!.Text);
        scroller.ScrollToHome();
        Until(() => Below(pane.Outline).OfType<TextBlock>().Any(t => t.Text.StartsWith("1.1.1 ", StringComparison.Ordinal)));
        Assert.StartsWith(last, pane.Line!.Text);
        Assert.StartsWith(last, Assert.Single(NodesOf(pane.Outline), n => n.IsSelected).Text);
    });

    /// <summary>
    /// Another device gets an address, and the lines of the tree change their places. What is chosen is still the group object in the table, and not
    /// its device: Delete takes the links of the object away then, and must not delete the device.
    /// </summary>
    [Theory, InlineData(true, "button"), InlineData(true, "typing"), InlineData(false, "button"), InlineData(false, "key"), InlineData(false, "typing")]
    public void A_row_stays_chosen_when_the_lines_of_the_tree_move(bool isInPanel, string way) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        var first = Site.AllDevices.Of<Device>().Single(d => d.Address == 1);
        var linked = Second.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First(o => o.Connectors.Count > 0);
        Select("1.1  ");
        Click(_window.MenuButton);
        var (tree, list) = isInPanel && OpenTree("Topology") is { } pane ? (pane.Outline, pane.List) : (_window.Tree, _window.Table);
        foreach (var n in NodesOf(tree)) n.IsExpanded = true;
        Settle();
        ClickLine(tree, "1.1.2");
        Click(RowWith(list, linked));
        Settle();
        Assert.Equal(("Group object", 1), (_window.PropertiesTitle.Text, list.SelectedItems.Count));
        if (way == "typing")
        {
            Click(Below(_window.PropertiesBody).OfType<TextBox>().First(t => t.IsVisible && t.DataContext is FormLine { Label: "Description" }));
            Type("lamp in ");
        }
        first.Address = 77;
        Settle();
        Assert.Equal(("Group object", 1), (_window.PropertiesTitle.Text, list.SelectedItems.Count));
        if (way == "typing") { Type("the hall"); Press(TabKey); }
        else if (way == "key") Press(Delete);
        else Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.2", "1.1.77"], AddressesOfDevices);
        Assert.Equal((way == "typing" ? "lamp in the hall" : "", way == "typing"), (linked.Description, linked.Connectors.Count > 0));
    });

    /// <summary>In a terminal the item of the line goes when it is out of sight, and another one comes with it later.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void A_row_stays_chosen_when_its_line_comes_back_into_sight(bool isInPanel) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Select("1.1  ");
        Click(_window.MenuButton);
        var line = Site.Areas.Of<Area>().First().Lines.Add("Hall", 1).First();
        Site.AllDevices.Copy([Site.AllDevices.Of<Device>().First()], line, 90);
        Settle();
        var (tree, list) = isInPanel && OpenTree("Topology") is { } pane ? (pane.Outline, pane.List) : (_window.Tree, _window.Table);
        foreach (var n in NodesOf(tree)) n.IsExpanded = true;
        Settle();
        var scroller = (ScrollViewer)tree.Template.FindName("_tv_scrollviewer_", tree);
        (tree.ItemsPanel, scroller.CanContentScroll) = (new(new(typeof(VirtualizingStackPanel))), true);
        scroller.ScrollToHome();
        Settle(300);
        ClickLine(tree, "1.1.1");
        Click(Below(list).OfType<DataGridRow>().First());
        Settle();
        bool IsInSight() => Below(tree).OfType<TextBlock>().Any(t => t.Text.StartsWith("1.1.1 ", StringComparison.Ordinal));
        scroller.ScrollToEnd();
        Until(() => !IsInSight());
        scroller.ScrollToHome();
        Until(IsInSight);
        Settle();
        Assert.Equal(("Group object", 1), (_window.PropertiesTitle.Text, list.SelectedItems.Count));
    });

    /// <summary>Somebody has chosen a group address of a function. That one is chosen then, and not the function with all its addresses.</summary>
    [Fact]
    public void Who_goes_to_somebody_at_an_address_of_a_function_gets_this_address() => InSession((m, other) =>
    {
        var light = RoomOf("Kitchen").BuildingFunctions.Add(["Light"]).Single();
        var at = light.Link([Group("0/0/1"), Group("0/0/2")]).Last();
        Arrive(other, () => new Model(other.File).Find(at.Id) != null);
        other.Look(at.Id, "0/0/2");
        Until(() => _window.Session!.Others.Any(p => p.Where == "0/0/2"));
        Click(_window.SessionMenu);
        Settle(300);
        Click(_window.SessionMenu.Items.OfType<MenuItem>().Single(i => i.Header is string s && s.StartsWith("Boris", StringComparison.Ordinal)));
        Settle();
        Assert.Contains("Light", _window.Breadcrumb.Text);
        Assert.Equal(at.Id, Assert.Single(_window.Selection).Id);
    });

    /// <summary>The key does the same as the line of the menu that shows it.</summary>
    [Theory, InlineData("1.1.1"), InlineData("1.1  ")]
    public void The_key_for_parameters_is_for_the_device_that_is_chosen_in_a_panel(string inProject) => WithTwoTrees(pane =>
    {
        ClickLine(_window.Tree, inProject);
        ClickLine(pane.Outline, "1.1.2");
        ParametersOf("1.1.2");
    });

    /// <summary>The parameters are in the main window. The key works all the same in the window of another panel.</summary>
    [Fact]
    public void The_key_for_parameters_works_in_a_window_of_its_own() => WithOneAlone(false, (alone, here) =>
    {
        Assert.True(alone.Floating!.IsActive);
        ParametersOf("1.1.2");
    });

    /// <summary>The key is no way out of a field, so what stands there counts before the parameters are shown.</summary>
    [Fact]
    public void The_key_for_parameters_ends_what_is_typed_in_a_property() => WithTwoTrees(pane =>
    {
        ClickLine(_window.Tree, "1.1.2");
        Click(PropertyWith("Two channels"));
        Press(A, true);
        Type("kitchen");
        ParametersOf("1.1.2");
        Assert.Equal(["", "kitchen"], NamesOfDevices);
    });

    /// <summary>These keys are no way out of a field either. They bring other panels or another view, and the properties are for something else then.</summary>
    [Theory, InlineData("Ctrl+Tab"), InlineData("Ctrl+1"), InlineData("Ctrl+T"), InlineData("Ctrl+Alt+G"), InlineData("Ctrl+Alt+D")]
    public void Keys_for_panels_and_views_end_what_is_typed_in_a_property(string keys) => WithTwoTrees(pane =>
    {
        if (keys is "Ctrl+Tab" or "Ctrl+1")
        {
            _window.NewWorkTab();
            Settle();
            ClickLine(_window.Tree, "1.1.1");
            pane = OpenTree("Topology");
        }
        ClickLine(pane.Outline, "1.1.2");
        Click(PropertyWith("Two channels"));
        Press(A, true);
        Type("kitchen");
        switch (keys)
        {
            case "Ctrl+Tab": Press(TabKey, true); break;
            case "Ctrl+1": Press('1', true); break;
            case "Ctrl+T": Press('T', true); break;
            case "Ctrl+Alt+G": Chord('G', ControlKey, AltKey); break;
            case "Ctrl+Alt+D": Chord('D', ControlKey, AltKey); break;
        }
        Settle();
        Assert.Equal(["", "kitchen"], NamesOfDevices);
    });

    /// <summary>The device is a row of a line, and its line in the tree is not chosen.</summary>
    [Fact]
    public void The_key_for_parameters_is_for_the_row_that_is_chosen_in_a_panel() => WithTwoTrees(pane =>
    {
        ClickLine(pane.Outline, "1.1  ");
        Click(RowWith(pane.List, Second));
        Settle();
        ParametersOf("1.1.2");
    });

    /// <summary>Nothing can be chosen among the messages. The key is for the tree that was used before them, as the properties are.</summary>
    [Fact]
    public void The_key_for_parameters_is_for_the_tree_that_was_used_last() => WithTwoTrees(pane =>
    {
        _window.OpenPanel("Messages", Dock.Top);
        Settle();
        Assert.Equal("Messages", _window.Breadcrumb.Text);
        ParametersOf("1.1.2");
    });

    /// <summary>In the search it is for what was found, and not for what is chosen in a tree. A group address has no parameters.</summary>
    [Theory, InlineData("two channels", "1.1.2"), InlineData("hall", "0/0/2")]
    public void The_key_for_parameters_is_for_what_was_found(string text, string line) => WithTwoTrees(pane =>
    {
        ClickLine(pane.Outline, "1.1.1");
        var search = _window.ShowTool("Project Search").Search!;
        search.Find(text, SearchView.Everything);
        Settle();
        ClickLine(search.Results, line);
        Assert.Equal("Project Search", _window.Breadcrumb.Text);
        if (line == "1.1.2") { ParametersOf(line); return; }
        Chord('P', ControlKey, ShiftKey);
        Assert.True(_frame.QuickMenu.IsOpen);
    });

    private void ParametersOf(string address)
    {
        Chord('P', ControlKey, ShiftKey);
        Assert.False(_frame.QuickMenu.IsOpen);
        Assert.True(_window.ParametersPage.IsSelected);
        Assert.Contains(address, _window.Breadcrumb.Text);
    }

    // ------------------------------------------------------------ the keyboard goes somewhere, and nobody has gone there

    /// <summary>A question stands in a window of its own. The main window comes to the front after it, and the user is still where the question came from.</summary>
    [Fact]
    public void A_question_does_not_change_which_panel_is_used() => WithOneAlone(false, (alone, here) =>
    {
        ClickLine(alone.Project!.Outline, "1.1  ");
        Portable.Windows.HiddenHost.ShowsQuestions = true;
        try
        {
            InWindow<Window>(() => Click(_window.DeleteQuick), box =>
            {
                Settle(200);
                Press(EscapeKey);
            }, "Delete");
        }
        finally { Portable.Windows.HiddenHost.ShowsQuestions = false; }
        Settle(300);
        Assert.True(here.IsKeyboardFocusWithin);
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);
    });

    /// <summary>The line that has the keyboard in the main window is deleted too, and the tree gives the keyboard to another one.</summary>
    [Theory, InlineData("delete"), InlineData("row"), InlineData("undo"), InlineData("somebody else")]
    public void A_line_that_goes_does_not_change_which_panel_is_used(string way) => WithOneAlone(false, (alone, here) =>
    {
        var first = Site.AllDevices.Of<Device>().Single(d => d.Address == 1);
        if (way == "undo") Site.AllDevices.Copy([first], Site.Areas.Of<Area>().First().Lines.Of<Knx.Ets.Sdk.Project.Line>().First(), 1);
        Settle();
        ClickLine(here, way == "undo" ? "1.1.3" : way == "row" ? "1.1  " : "1.1.1");
        if (way == "row") Click(RowWith(_window.Table, first));
        ClickLine(alone.Project!.Outline, way is "delete" or "row" ? "1.1.1" : "1.1.2");
        if (way == "undo") Click(_window.UndoQuick);
        else if (way == "somebody else")
        {
            Click(_window.SaveQuick);
            _window.Model!.File.History.Do("Somebody else", () => Workbench.Delete([first]));
        }
        else Click(_window.DeleteQuick);
        Settle(300);
        Assert.Equal(way == "undo" ? ["1.1.1", "1.1.2"] : ["1.1.2"], AddressesOfDevices);
        Assert.Equal("Topology", _window.Breadcrumb.Text);
    });

    /// <summary>What was made is chosen in the panel of the project, and the keyboard goes there. So the next click is for that, as the path tells.</summary>
    [Theory, InlineData("row"), InlineData("line")]
    public void The_project_is_used_when_something_new_is_shown_there(string at) => WithOneAlone(false, (alone, here) =>
    {
        ClickLine(here, "1  ");
        if (at == "row") Click(Below(_window.Table).OfType<DataGridRow>().First());
        ClickLine(alone.Project!.Outline, "1  ");
        InWindow<FormWindow>(() => Click(_window.AddQuick), w => { Assert.Equal("Add lines", w.Title); w.Accept(); });
        Settle(300);
        Assert.Contains("1.2", _window.Breadcrumb.Text);
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal("Living", string.Join(", ", Site.Areas.Of<Area>().First().Lines.Of<Knx.Ets.Sdk.Project.Line>().Select(l => l.Name)));
    });

    // ------------------------------------------------------------ the keyboard goes to a panel, and the user with it

    /// <summary>A screen reader gives the keyboard to a line without a key and without a click.</summary>
    [Fact]
    public void A_panel_is_used_when_a_program_gives_it_the_keyboard() => WithTwoTrees(pane =>
    {
        ItemOf(_window.Tree, "1.1.1").Focus();
        Settle();
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
    });

    [Fact]
    public void A_panel_in_its_own_window_is_used_when_a_program_gives_it_the_keyboard() => WithOneAlone(false, (alone, here) =>
    {
        // This goes to the object in the panel of the project. The window with the keyboard stays the same.
        Click(Below(alone.Project!.List).OfType<DataGridRow>().First(), 2);
        Settle();
        Assert.Contains("1.1.2", _window.Breadcrumb.Text);
        Assert.True(alone.Body.IsKeyboardFocusWithin);
        ItemOf(alone.Project.Outline, "1.1.1").Focus();
        Settle();
        Assert.Equal("Topology", _window.Breadcrumb.Text);
    });

    [Fact]
    public void A_panel_is_used_when_the_keyboard_comes_to_it_by_keys() => WithTwoTrees(pane =>
    {
        // This field is in no panel.
        Click(_window.SidebarFindBtn);
        Settle();
        Click(_window.SidebarFindBox);
        Settle();
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, _window.SidebarFindBox.IsKeyboardFocusWithin));
        for (var i = 0; i < 40 && !_window.Primary.IsKeyboardFocusWithin; i++) Hold(ShiftKey, () => Press(TabKey));
        Settle();
        Assert.True(_window.Primary.IsKeyboardFocusWithin);
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
    });

    /// <summary>The user has come to the main window, and goes on to another panel before it was clear what for.</summary>
    [Fact]
    public void A_panel_is_not_used_that_the_keyboard_has_left_again() => WithOneAlone(false, (alone, here) =>
    {
        var third = _window.OpenPanel("Buildings", Dock.Top);
        Settle();
        ClickLine(here, "1.1.1");
        ClickLine(alone.Project!.Outline, "1.1.2");
        _frame.Activate();
        Settle();
        Hold(ShiftKey, () => Press(F6));
        Settle(300);
        Assert.Equal(("Buildings", true), (_window.Breadcrumb.Text, third.Body.IsKeyboardFocusWithin));
    });
    private const int F6 = 0x75;

    [Fact]
    public void The_project_is_used_again_after_the_overview() => WithTwoTrees(pane =>
    {
        Click(_window.BrandButton);
        Settle();
        Click(_window.BrandButton);
        Settle();
        Assert.True(_window.Tree.IsKeyboardFocusWithin);
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.2"], AddressesOfDevices);
    });

    /// <summary>The panel of the project is a tab behind another one. That one is seen again after the overview, and is used again.</summary>
    [Fact]
    public void The_panel_in_front_is_used_again_after_the_overview() => With(() =>
    {
        Open();
        Select("1.1.1");
        Click(_window.MenuButton);
        var pane = _window.AddPanelTab("Topology").Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        Settle();
        ClickLine(pane.Outline, "1.1.2");
        Click(_window.BrandButton);
        Settle();
        Click(_window.BrandButton);
        Settle();
        Assert.Equal((true, "Topology", true), (pane.IsVisible, _window.Breadcrumb.Text, pane.Outline.IsKeyboardFocusWithin));
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.1"], AddressesOfDevices);
    });

    /// <summary>A click on a button brings the window to the front, and the press comes a little later. Until then nobody has gone to the panel with the keyboard.</summary>
    [Fact]
    public void A_panel_is_not_used_before_the_press_that_comes_with_the_window() => WithOneAlone(false, (alone, here) =>
    {
        var before = ProjectView.PressTime;
        ProjectView.PressTime = TimeSpan.FromHours(1);
        try
        {
            _frame.Activate();
            Settle(300);
            Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, here.IsKeyboardFocusWithin));
            Click(_window.DeleteQuick);
            Settle();
            Assert.Equal(["1.1.1"], AddressesOfDevices);
        }
        finally { ProjectView.PressTime = before; }
    });

    // ------------------------------------------------------------ a panel is used that has nothing to choose

    /// <summary>
    /// The user has looked at something in a third window. In the main window the keyboard is in another tree than the one that was used last. The
    /// properties are still for that one, and so is the button that is pressed.
    /// </summary>
    [Theory, InlineData("Messages", true, "button"), InlineData("Messages", false, "button"), InlineData("Diagnostics", true, "button"), InlineData("Diagnostics", false, "button"),
        InlineData("Messages", true, "menu"), InlineData("Messages", false, "menu"), InlineData("Diagnostics", true, "menu"), InlineData("Diagnostics", false, "menu")]
    public void The_tree_that_was_used_last_counts_after_work_in_another_window(string kind, bool isProject, string way) => WithOneAlone(isProject, (alone, here) =>
    {
        var other = OpenInWindow(kind);
        ClickLine(here, "1.1.1");
        ClickLine(isProject ? _window.Tree : alone.Project!.Outline, "1.1.2");
        other.Activate();
        Settle();
        Assert.Equal(kind, _window.Breadcrumb.Text);
        Assert.Equal("Two channels", PropertyWith("Two channels").Text);
        if (way == "menu") Menu("Edit", "_Delete");
        else
        {
            // Only while the messages are used the buttons are for the project. A grey one does nothing with the click that brings its window to the front.
            var isOn = _window.DeleteQuick.IsEnabled;
            Assert.Equal(kind == "Messages" && isProject, isOn);
            Click(_window.DeleteQuick);
            Settle(300);
            if (!isOn)
            {
                Assert.Equal((2, true), (AddressesOfDevices.Length, _window.DeleteQuick.IsEnabled));
                Click(_window.DeleteQuick);
            }
        }
        Settle();
        Assert.Equal(["1.1.1"], AddressesOfDevices);
    });

    /// <summary>Who comes to the main window for something else than a button goes on in the panel that has the keyboard there.</summary>
    [Fact]
    public void A_panel_is_used_after_work_in_another_window() => WithOneAlone(true, (alone, here) =>
    {
        var other = OpenInWindow("Messages");
        ClickLine(here, "1.1.1");
        ClickLine(_window.Tree, "1.1.2");
        other.Activate();
        Settle();
        _frame.Activate();
        Settle(300);
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, here.IsKeyboardFocusWithin));
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.2"], AddressesOfDevices);
    });

    /// <summary>The panel with the tree stands in the main window too, beside the one that has the keyboard there.</summary>
    [Fact]
    public void The_tree_that_was_used_last_counts_beside_the_one_with_the_keyboard() => WithTwoTrees(pane =>
    {
        var other = OpenInWindow("Messages");
        ClickLine(_window.Tree, "1.1.1");
        Click(Below(pane.List).OfType<DataGridColumnHeader>().First(h => h is { IsVisible: true, Column: not null }));
        other.Activate();
        Settle();
        Assert.Equal("Messages", _window.Breadcrumb.Text);
        _frame.Activate();
        Settle(300);
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, _window.Tree.IsKeyboardFocusWithin));
    });

    /// <summary>There is no tree that the buttons could be for. So it is the panel that has the keyboard.</summary>
    [Fact]
    public void A_panel_is_used_after_work_in_another_window_also_without_a_tree() => With(() =>
    {
        Open();
        var catalog = _window.ShowTool("Catalog").Catalog!;
        _window.RemovePanel(_window.ProjectPanel);
        Settle();
        var other = OpenInWindow("Diagnostics");
        Click(catalog.Search);
        Assert.Equal(("Catalog", true), (_window.Breadcrumb.Text, catalog.Search.IsKeyboardFocusWithin));
        other.Activate();
        Settle();
        Assert.Equal("Diagnostics", _window.Breadcrumb.Text);
        _frame.Activate();
        Settle(300);
        Assert.Equal("Catalog", _window.Breadcrumb.Text);
    });

    /// <summary>
    /// In the main window the keyboard is in a field of the properties, or nowhere because the panel that had it has a window of its own now. Who comes
    /// back from the monitor is at the tree that was used before.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public void The_tree_that_was_used_last_counts_also_when_no_panel_has_the_keyboard(bool isInField) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Select("1.1  ");
        Select("1.1.1");
        Click(_window.MenuButton);
        var monitor = _window.OpenPanel("Diagnostics", Dock.Top);
        if (isInField) Float();
        ClickLine(_window.Tree, "1.1.2");
        if (isInField) Click(PropertyWith("Two channels")); else { _window.FocusPanel(monitor); Settle(); Float(); }
        monitor.Floating!.Activate();
        Settle();
        Assert.Equal(("Diagnostics", false, false), (_window.Breadcrumb.Text, _window.DeleteQuick.IsEnabled, _window.DownloadQuick.IsEnabled));
        _frame.Activate();
        Settle(300);
        Assert.Contains("1.1.2", _window.Breadcrumb.Text);
        Assert.Equal((true, true), (_window.DeleteQuick.IsEnabled, _window.DownloadQuick.IsEnabled));
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.1"], AddressesOfDevices);

        void Float()
        {
            _window.FloatOrDock(monitor);
            Settle();
            // It must not cover the main window.
            (monitor.Floating!.Left, monitor.Floating.Top) = (_frame.Left + _frame.ActualWidth, _frame.Top);
            Settle();
        }
    });

    /// <summary>The buttons follow each result that is chosen, as they do in a panel with a tree.</summary>
    [Fact]
    public void The_buttons_follow_what_is_chosen_in_the_search() => With(() =>
    {
        Open();
        _frame.Height = 1000;
        var search = _window.ShowTool("Project Search").Search!;
        Settle();
        foreach (var (line, isDevice) in new[] { ("0/0/2", false), ("1.1.2", true), ("0/0/1", false) })
        {
            ClickLine(search.Results, line);
            Assert.Equal((line, isDevice, isDevice, true), (line, _window.CheckQuick.IsEnabled, _window.DownloadQuick.IsEnabled, _window.DeleteQuick.IsEnabled));
        }
    });

    /// <summary>In another view the panel of the project is used first. The path at the top tells it at once, and not the panel of the view before.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void The_path_is_for_the_view_that_is_shown(bool goesBack) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Select("1.1  ");
        Select("1.1.1");
        Click(_window.MenuButton);
        _window.NewWorkTab();
        _window.SwitchWorkTab(0);
        Settle();
        ClickLine(OpenTree("Topology").Outline, "1.1.2");
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        _window.SwitchWorkTab(1);
        if (goesBack) _window.SwitchWorkTab(0);
        Settle();
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.2"], AddressesOfDevices);
    });

    /// <summary>What was found and chosen in the search is meant again after a look at a monitor. In the tree of the project another device is chosen.</summary>
    [Theory, InlineData("Diagnostics", "title"), InlineData("Diagnostics", "button"), InlineData("Messages", "title"), InlineData("Messages", "button")]
    public void What_was_found_counts_after_a_look_at_another_window(string kind, string way) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Select("1.1  ");
        Select("1.1.1");
        Click(_window.MenuButton);
        ClickLine(_window.Tree, "1.1.1");
        var search = _window.ShowTool("Project Search").Search!;
        Settle();
        var other = OpenInWindow(kind);
        search.Find("two channels", SearchView.Everything);
        Settle();
        ClickLine(search.Results, "1.1.2");
        other.Activate();
        Settle();
        Assert.Equal(kind, _window.Breadcrumb.Text);
        // Only while the messages are used the button is on. A grey one does nothing with the click that brings its window to the front.
        if (way == "title") _frame.Activate();
        else if (!_window.DeleteQuick.IsEnabled) Click(_window.DeleteQuick);
        Settle(300);
        if (way == "title" || kind == "Diagnostics") Assert.Equal(("Project Search", true, 2), (_window.Breadcrumb.Text, search.IsKeyboardFocusWithin, AddressesOfDevices.Length));
        Click(_window.DeleteQuick);
        Settle(300);
        Assert.Equal(["1.1.1"], AddressesOfDevices);
    });

    /// <summary>The key closes the panel that has the keyboard. It must not close the project instead.</summary>
    [Theory, InlineData("Catalog", "Diagnostics"), InlineData("Catalog", "Messages"), InlineData("Project Search", "Diagnostics")]
    public void The_key_that_closes_is_for_the_same_panel_after_a_look_at_another_window(string kind, string looked) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Select("1.1.1");
        Click(_window.MenuButton);
        ClickLine(_window.Tree, "1.1.1");
        var panel = _window.ShowTool(kind);
        var other = OpenInWindow(looked);
        Click(panel.Find!);
        other.Activate();
        Settle();
        Assert.Equal(looked, _window.Breadcrumb.Text);
        _frame.Activate();
        Settle(300);
        Assert.Equal((kind, true), (_window.Breadcrumb.Text, panel.Find!.IsKeyboardFocusWithin));
        Press('W', true);
        Settle();
        Assert.Equal((false, true), (panel.IsOpen, _window.ProjectPanel.IsOpen));
        Assert.NotNull(_window.Model);
    });

    /// <summary>The panel of the project is a tab behind the catalog. Nobody sees what is chosen there, so a button at the top is not for that.</summary>
    [Theory, InlineData("Diagnostics", "title"), InlineData("Diagnostics", "button"), InlineData("Messages", "title"), InlineData("Messages", "button")]
    public void A_panel_that_is_not_seen_is_not_used_after_a_look_at_another_window(string kind, string way) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        Select("1.1.1");
        Click(_window.MenuButton);
        ClickLine(_window.Tree, "1.1.1");
        var catalog = _window.AddPanelTab("Catalog", _window.ProjectPanel);
        Settle();
        var other = OpenInWindow(kind);
        Click(catalog.Find!);
        Assert.Equal(("Catalog", false, false), (_window.Breadcrumb.Text, _window.Primary.IsVisible, _window.DeleteQuick.IsEnabled));
        other.Activate();
        Settle();
        if (way == "title") _frame.Activate(); else Click(_window.DeleteQuick);
        Settle(300);
        Assert.Equal(("Catalog", false, false), (_window.Breadcrumb.Text, _window.Primary.IsVisible, _window.DeleteQuick.IsEnabled));
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);
    });

    /// <summary>
    /// The monitor was a panel of the main window when it was used, and has a window of its own since then. No button at the top is for it, so they are
    /// for the tree that was used before. The keyboard of the main window is in the other one all the time.
    /// </summary>
    [Fact]
    public void The_tree_that_was_used_last_counts_after_a_panel_has_got_its_own_window() => WithTwoTrees(pane =>
    {
        var monitor = _window.OpenPanel("Diagnostics", Dock.Top);
        Settle();
        ClickLine(_window.Tree, "1.1.1");
        foreach (var part in new[] { pane.List, monitor.Body })
        {
            Click(Below(part).OfType<DataGridColumnHeader>().First(h => h is { IsVisible: true, Column: not null }));
            Settle();
        }
        Assert.Equal(("Diagnostics", true), (_window.Breadcrumb.Text, _window.Tree.IsKeyboardFocusWithin));
        _window.FloatOrDock(monitor);
        Settle();
        (monitor.Floating!.Left, monitor.Floating.Top) = (_frame.Left, _frame.Top + _frame.ActualHeight);
        Settle();
        Assert.Equal("Diagnostics", _window.Breadcrumb.Text);
        _frame.Activate();
        Settle(300);
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, _window.Tree.IsKeyboardFocusWithin));
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.1"], AddressesOfDevices);
    });

    /// <summary>The user looks at another program and comes back. The keyboard is in the tree, as before, and the monitor is still used.</summary>
    [Fact]
    public void A_monitor_is_still_used_after_a_look_at_another_program() => WithTwoTrees(pane =>
    {
        var monitor = _window.OpenPanel("Diagnostics", Dock.Top);
        Settle();
        ClickLine(_window.Tree, "1.1.1");
        Click(Below(monitor.Body).OfType<DataGridColumnHeader>().First(h => h is { IsVisible: true, Column: not null }));
        Settle();
        Assert.Equal(("Diagnostics", true), (_window.Breadcrumb.Text, _window.Tree.IsKeyboardFocusWithin));
        var other = new Window { Width = 200, Height = 100 };
        other.Show();
        other.Activate();
        Settle();
        _frame.Activate();
        Settle(300);
        Assert.Equal(("Diagnostics", true), (_window.Breadcrumb.Text, _window.Tree.IsKeyboardFocusWithin));
        other.Close();
    });

    /// <summary>The main window comes to the front with that, and gives the keyboard to its other tree for a moment.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void The_tree_that_was_used_last_counts_after_the_keys_for_panels(bool isProject) => WithOneAlone(isProject, (alone, here) =>
    {
        _window.OpenPanel("Messages", Dock.Top);
        Settle();
        ClickLine(here, "1.1.1");
        ClickLine(isProject ? _window.Tree : alone.Project!.Outline, "1.1.2");
        // The panels are the project, Topology and Messages.
        if (isProject) Hold(ShiftKey, () => Press(F6)); else Press(F6);
        Settle();
        Assert.Equal("Messages", _window.Breadcrumb.Text);
        Assert.Equal("Two channels", PropertyWith("Two channels").Text);
        // The buttons are for the project while the messages are used, and not for a panel.
        Assert.Equal(isProject, _window.DeleteQuick.IsEnabled);
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(isProject ? ["1.1.1"] : ["1.1.1", "1.1.2"], AddressesOfDevices);
    });

    /// <summary>The key is held a little longer, and Windows sends it again and again. It still only goes to the panel.</summary>
    [Fact]
    public void A_key_that_is_held_only_goes_to_the_panel() => WithOneAlone(false, (alone, here) =>
    {
        OpenAndCloseAList();
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, here.IsKeyboardFocusWithin));
        for (var i = 0; i < 4; i++) { Portable.Windows.Window.Key(Delete, true); Settle(); }
        Portable.Windows.Window.Key(Delete, false);
        Settle();
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);
        Press(Delete);
        Settle();
        Assert.Equal(["1.1.2"], AddressesOfDevices);
    });

    // ------------------------------------------------------------ something moves or comes by itself

    /// <summary>
    /// Another tree is used, and the keyboard is in the panel of the project. There somebody deletes what has the keyboard, or an app leads to
    /// something. The keyboard only follows that, and the button is for the device that the user has chosen.
    /// </summary>
    [Theory, InlineData(true, "table", "delete"), InlineData(true, "tree", "delete"), InlineData(false, "table", "delete"), InlineData(false, "tree", "delete"),
        InlineData(true, "table", "app"), InlineData(true, "tree", "app"), InlineData(false, "table", "app"), InlineData(false, "tree", "app")]
    public void The_keyboard_that_only_follows_something_does_not_change_which_panel_is_used(bool isAlone, string at, string way) => With(() =>
    {
        Open();
        _frame.Height = 1000;
        var first = Site.AllDevices.Of<Device>().Single(d => d.Address == 1);
        Site.AllDevices.Copy([first], first.Line, 1);
        Settle();
        var third = Site.AllDevices.Of<Device>().Single(d => d.Address == 3);
        Select("1.1  ");
        Select("1.1.1");
        Click(_window.MenuButton);
        var panel = _window.OpenPanel("Topology", Dock.Top);
        var pane = panel.Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        if (isAlone)
        {
            _window.FloatOrDock(panel);
            Settle();
            // It must not cover the main window.
            (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left + _frame.ActualWidth, _frame.Top);
        }
        Settle();
        ClickLine(pane.Outline, "1.1.2");
        ClickLine(_window.Tree, at == "tree" ? "1.1.3" : "1.1  ");
        if (at == "table") Click(Below(RowWith(_window.Table, third)).OfType<DataGridCell>().First(c => c.IsVisible));
        Settle();
        if (isAlone)
        {
            ClickLine(pane.Outline, "1.1.2");
            OpenAndCloseAList();
        }
        // This leaves the keyboard where it is.
        else Click(Below(pane.List).OfType<DataGridColumnHeader>().First(h => h is { IsVisible: true, Column: not null }));
        Settle(300);
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, _window.Primary.IsKeyboardFocusWithin));
        if (way == "delete") Workbench.Delete([third]);
        else Assert.True(_window.Model!.Project.Root.NavigateToDevice(first));
        Settle(300);
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(way == "delete" ? ["1.1.1"] : ["1.1.1", "1.1.3"], AddressesOfDevices);
    });

    /// <summary>The program chooses each new device in the project, and the app for it starts by itself. The room is still what was chosen, and the next one comes there too.</summary>
    [Fact]
    public void The_app_of_a_new_device_does_not_change_which_panel_is_used() => With(() =>
    {
        App("dca", "M-00FA_A-0001-10-ABCD");
        Open();
        _frame.Height = 1000;
        Click(_window.MenuButton);
        Select("0/0");
        var pane = OpenTree("Buildings");
        ClickLine(pane.Outline, "Kitchen");
        var before = RoomOf("Kitchen").Devices.Count;
        for (var i = 1; i <= 2; i++)
        {
            StepTo("Add device…");
            Take();
            Settle(300);
            Assert.Equal((before + i, true), (RoomOf("Kitchen").Devices.Count, _window.Breadcrumb.Text.StartsWith("Buildings", StringComparison.Ordinal)));
        }
        Assert.Contains("Set up", Text);
    });

    /// <summary>
    /// An app goes to another device while the user writes a name in the properties. The name is for the device that they have chosen. In a panel with a
    /// tree that one stays chosen, also when something else is used. In the project the other one is chosen then.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public void What_is_typed_in_a_property_is_not_lost_when_an_app_goes_somewhere(bool isInPanel) => WithTwoTrees(pane =>
    {
        if (!isInPanel) ClickLine(_window.Tree, "1.1.2");
        else
        {
            _window.OpenPanel("Messages", Dock.Top);
            Settle();
        }
        Click(PropertyWith("Two channels"));
        Press(A, true);
        Type("kitchen");
        Assert.True(_window.Model!.Project.Root.NavigateToDevice(Site.AllDevices.Of<Device>().Single(d => d.Address == 1)));
        Settle();
        if (isInPanel) { Type(" lamp"); Press(Enter); }
        Settle();
        Assert.Equal(["", isInPanel ? "kitchen lamp" : "kitchen"], NamesOfDevices);
    });

    /// <summary>Two rows were chosen from below, and something is written for both. Somebody changes something else meanwhile.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void What_is_typed_for_several_rows_is_not_lost_when_something_changes(bool isInPanel) => WithTwoTrees(pane =>
    {
        var (tree, list) = isInPanel ? (pane.Outline, pane.List) : (_window.Tree, _window.Table);
        ClickLine(tree, "1.1  ");
        Click(RowWith(list, Second));
        Hold(ControlKey, () => Click(RowWith(list, Site.AllDevices.Of<Device>().Single(d => d.Address == 1))));
        Settle();
        Click(Below(_window.PropertiesBody).OfType<TextBox>().First(t => t.IsVisible && t.DataContext is FormLine { Label: "Description" }));
        Type("by the ");
        Group("0/0/1").Name = "Changed";
        Settle();
        Type("door");
        Press(TabKey);
        Settle();
        Assert.Equal(["by the door", "by the door"], Site.AllDevices.Of<Device>().Select(d => d.Description));
    });

    /// <summary>Its app comes as a tab beside the project when there is no room, and goes again. The user is in another window, and stays there.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void The_app_of_an_agent_does_not_change_which_panel_is_used(bool hasTabs) => WithAgent(AgentLevel.Full, agent =>
    {
        if (hasTabs)
        {
            _window.AddPanelTab("Catalog", _window.ProjectPanel);
            _window.FocusPanel(null);
        }
        var panel = _window.OpenPanel("Topology", Dock.Top);
        var pane = panel.Project!;
        foreach (var n in NodesOf(pane.Outline)) n.IsExpanded = true;
        _window.FloatOrDock(panel);
        (_frame.Width, _frame.Height) = (700, 380);
        Settle();
        (panel.Floating!.Left, panel.Floating.Top) = (_frame.Left + 720, _frame.Top);
        Settle();
        ClickLine(pane.Outline, "1.1.21");
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        var app = OpenApp(agent);
        var tab = Assert.IsType<PageTab>(ItsPanel.Panel!.Body.Parent);
        Assert.Equal((false, "Topology"), (tab.IsSelected, _window.Breadcrumb.Text));
        // Somebody looks at it, and is back where they were when it ends.
        Click(tab);
        Settle();
        Assert.True(tab.IsSelected);
        ClickLine(pane.Outline, "1.1.20");
        ClickLine(pane.Outline, "1.1.21");
        GiveBack(agent, app.Number);
        Settle();
        Assert.Empty(AgentPanels);
        Assert.True(hasTabs || _window.Primary.IsVisible);
        Assert.Equal(("Topology", "Device"), (_window.Breadcrumb.Text, _window.PropertiesTitle.Text));
    });

    /// <summary>
    /// The messages stand as a tab in front of Topology, and get another place. Topology comes to the front with that, and nobody has gone there: the
    /// buttons and the properties stay for what was chosen in the project last.
    /// </summary>
    [Theory, InlineData("window"), InlineData("other side")]
    public void A_tree_that_comes_to_the_front_by_itself_is_not_the_one_that_was_used_last(string way) => WithTwoTrees(pane =>
    {
        Site.AllDevices.Of<Device>().Single(d => d.Address == 1).Name = "First";
        var messages = _window.AddPanelTab("Messages", _window.WorkPanels.Single(p => p.Project == pane));
        Settle();
        ClickLine(_window.Tree, "1.1.1");
        Click(messages.Head);
        Settle();
        Assert.Equal(("Messages", true), (_window.Breadcrumb.Text, _window.DeleteQuick.IsEnabled));
        if (way == "window") _window.FloatOrDock(messages);
        else
        {
            Click(messages.Switcher!);
            Settle();
            Click("Move Down");
        }
        Settle();
        Assert.Equal(("Messages", true), (_window.Breadcrumb.Text, pane.IsVisible));
        Assert.Equal("First", PropertyWith("First").Text);
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.2"], AddressesOfDevices);
    });

    /// <summary>The panel that is used is closed, and the tab beside it comes to the front. The user goes on there.</summary>
    [Fact]
    public void The_tab_that_comes_to_the_front_is_used_when_the_other_one_is_closed() => WithTwoTrees(pane =>
    {
        var messages = _window.AddPanelTab("Messages", _window.WorkPanels.Single());
        Settle();
        Assert.Equal(("Messages", false), (_window.Breadcrumb.Text, pane.IsVisible));
        _window.RemovePanel(messages);
        Settle();
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, pane.IsVisible));
    });

    /// <summary>Pending Operations is a tab behind another one, and comes to the front for a download. Nobody goes there with that.</summary>
    [Fact]
    public void Progress_does_not_change_which_panel_is_used() => WithBus((bus, at) =>
    {
        _frame.Height = 1000;
        Select("1.1  ");
        Select("1.1.1");
        var jobs = _window.OpenPanel("Pending Operations", Dock.Top);
        _window.AddPanelTab("Messages", jobs);
        ClickLine(_window.Tree, "1.1.1");
        Assert.False(jobs.Body.IsVisible);
        Press('D', true);
        Until(() => jobs.Body.IsVisible);
        Settle();
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        UntilOver(1);
    });

    // ------------------------------------------------------------ keys

    /// <summary>A click on the heading of a column leaves the keyboard in the panel of the project. The keys for panels go out from where the click was.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void The_keys_for_panels_are_for_the_one_that_was_used_last(bool isNext) => WithTwoTrees(pane =>
    {
        ClickLine(_window.Tree, "1.1.1");
        Click(Below(pane.List).OfType<DataGridColumnHeader>().First(h => h is { IsVisible: true, Column: not null }));
        Settle();
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, _window.Tree.IsKeyboardFocusWithin));
        if (isNext) Press(F6); else Chord(Enter, ControlKey, ShiftKey);
        Settle();
        if (isNext) Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        else Assert.Equal((true, false), (_window.WorkPanels.Single().Floating != null, _window.ProjectPanel.Floating != null));
    });

    /// <summary>They do nothing in the tree that has the keyboard. The buttons stay for the panel that they were for.</summary>
    [Theory, InlineData(EscapeKey), InlineData(CapsLock), InlineData(F4Key), InlineData(F8Key), InlineData(VolumeKey)]
    public void Keys_that_are_for_no_panel_do_not_go_to_one(int key)
    {
        WithTwoTrees(pane =>
        {
            ClickLine(_window.Tree, "1.1.1");
            Click(Below(pane.List).OfType<DataGridColumnHeader>().First(h => h is { IsVisible: true, Column: not null }));
            Settle();
            PressIt();
        });
        WithOneAlone(false, (alone, here) =>
        {
            OpenAndCloseAList();
            PressIt();
        });
        void PressIt()
        {
            Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, _window.Tree.IsKeyboardFocusWithin));
            for (var i = 0; i < 2; i++)
            {
                Press(key);
                Settle();
                Assert.Equal("Topology", _window.Breadcrumb.Text);
            }
        }
    }
    private const int CapsLock = 0x14, VolumeKey = 0xAF;

    /// <summary>A separate panel does nothing with Del, so nobody goes there with it.</summary>
    [Fact]
    public void Del_in_a_panel_that_does_not_know_it_changes_nothing() => WithTwoTrees(pane =>
    {
        Click(Below(_window.Table).OfType<DataGridColumnHeader>().First(h => h is { IsVisible: true, Column: not null }));
        Settle();
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        Assert.True(pane.Outline.IsKeyboardFocusWithin);
        Press(Delete);
        Settle();
        Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        // The arrows are for the panel with the keyboard.
        Press(UpKey);
        Settle();
        Assert.Equal("Topology", _window.Breadcrumb.Text);
    });

    /// <summary>Until now the path at the top has told another thing. So the first press only goes to the panel that has the keyboard.</summary>
    [Fact]
    public void The_key_that_adds_something_first_goes_to_the_panel() => WithOneAlone(false, (alone, here) =>
    {
        OpenAndCloseAList();
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, here.IsKeyboardFocusWithin));
        Chord(A, ControlKey, ShiftKey);
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        Assert.DoesNotContain(_window.WorkPanels, p => p.Catalog != null);
        Chord(A, ControlKey, ShiftKey);
        Assert.Contains(_window.WorkPanels, p => p.Catalog != null);
    });

    [Fact]
    public void The_key_that_loads_a_device_first_goes_to_the_panel() => WithBus((bus, at) => OneAlone(false, (alone, here) =>
    {
        OpenAndCloseAList();
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, here.IsKeyboardFocusWithin));
        Press('D', true);
        Settle();
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        Assert.Empty(_window.Jobs.Lines);
        Press('D', true);
        Until(() => _window.Jobs.Lines.Any());
        Assert.Single(_window.Jobs.Lines);
    }));

    /// <summary>In the panel of the project they close the view, and with the last one the project. That must not come as a surprise.</summary>
    [Theory, InlineData("Project", 'W', false), InlineData("Project", F4Key, false), InlineData("Project", F4Key, true), InlineData("Catalog", 'W', false), InlineData("Catalog", F4Key, true)]
    public void The_key_that_closes_something_first_goes_to_the_panel(string kind, int key, bool hasShift) => WithOneAlone(false, (alone, here) =>
    {
        var panel = _window.ProjectPanel;
        if (kind == "Catalog")
        {
            panel = _window.ShowTool(kind);
            Click(panel.Find!);
            ClickLine(alone.Project!.Outline, "1.1.2");
        }
        OpenAndCloseAList();
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, panel.Body.IsKeyboardFocusWithin));
        PressIt();
        Assert.Equal((true, true), (_window.Model != null, panel.IsOpen));
        if (kind == "Catalog") Assert.Equal(kind, _window.Breadcrumb.Text); else Assert.Contains("1.1.1", _window.Breadcrumb.Text);
        // Now the path at the top tells what is closed.
        PressIt();
        Assert.True(_window.Model == null || !panel.IsOpen);

        void PressIt()
        {
            if (hasShift) Chord(key, ControlKey, ShiftKey); else Press(key, true);
            Settle();
        }
    });

    /// <summary>The first lines of the quick menu are for what is chosen in the panel, and the parameters that it finds are too.</summary>
    [Fact]
    public void The_quick_menu_finds_the_parameters_of_the_device_that_is_chosen_in_a_panel() => WithTwoTrees(pane =>
    {
        Assert.Equal(["Parameters of 1.1.2:", "*Channels"], Look("channels").Take(2));
        // Somebody else changes something meanwhile.
        Second.Name = "Kitchen";
        Settle();
        Until(() => _window.Words is { IsReady: true });
        Assert.Equal(["Parameters of 1.1.2:", "*Channels"], LinesOf(QuickNow).Take(2));
        Press(EscapeKey);
        // A group object stands for its device, and another thing in the table of a device is beside it.
        Click(Below(pane.List).OfType<DataGridRow>().First());
        Settle();
        Assert.IsType<ComObjectInstanceRef>(Assert.Single(pane.Chosen.Things));
        Assert.Equal(["Parameters of 1.1.2:", "*Channels"], Look("channels").Take(2));
        Press(EscapeKey);
        ClickLine(pane.Outline, "1.1  ");
        Assert.DoesNotContain(Look("channels"), l => l.StartsWith("Parameters of", StringComparison.Ordinal));
    });

    // ------------------------------------------------------------ what is told of the choice

    /// <summary>The properties, the catalog and the others in a session follow the panel that is used, also when nothing new is chosen in it.</summary>
    [Fact]
    public void All_that_tells_what_is_chosen_follows_the_panel() => InSession((m, other) =>
    {
        _frame.Height = 1000;
        Site.Areas.Of<Area>().First().Lines.Add("Garden", 1);
        Settle();
        Click(_window.MenuButton);
        _window.ShowTool("Catalog");
        var pane = OpenTree("Topology");
        ClickLine(pane.Outline, "1.2  ");
        Tells("Topology", "1.2", "Garden");
        // Three panels leave little room for the tree of the project.
        ItemOf(_window.Tree, "1.1  ").BringIntoView();
        Settle();
        ClickLine(_window.Tree, "1.1  ");
        Tells("Topology › 1  Ground floor › 1.1  Living", "1.1", "Living");
        Click(pane.Rest);
        Settle();
        Tells("Topology", "1.2", "Garden");
        ClickLine(pane.Outline, "1.1  ");
        Tells("Topology", "1.1", "Living");
        ClickLine(pane.Outline, "1.2  ");
        // There is nothing to choose there. The one that was chosen last is still what they are for.
        _window.FocusPanel(_window.OpenPanel("Messages", Dock.Top));
        Settle();
        Tells("Messages", "1.2", "Garden");
        void Tells(string path, string address, string name)
        {
            Assert.Equal(path, _window.Breadcrumb.Text);
            Assert.Equal(("Line", name), (_window.PropertiesTitle.Text, PropertyWith(name).Text));
            Assert.Contains($"Add to {address} {name}", Text);
            Arrive(other, () => other.Others.Single().Where == $"{address} {name}");
        }
    });

    [Fact]
    public void Without_a_panel_nothing_has_properties() => WithTwoTrees(pane =>
    {
        _window.RemovePanel(_window.WorkPanels.Single());
        Settle();
        Assert.Equal("Device", _window.PropertiesTitle.Text);
        _window.RemovePanel(_window.ProjectPanel);
        Settle();
        Assert.Equal("", _window.PropertiesTitle.Text);
        Assert.Empty(_window.Properties.Items);
    });

    /// <summary>It is refused, as it is after a click on another line of the same panel. The device keeps its address, and the click counts all the same.</summary>
    [Fact]
    public void What_cannot_be_written_in_a_property_does_not_keep_the_user_in_a_panel() => WithTwoTrees(pane =>
    {
        var box = PropertyWith("Two channels");
        Click(box);
        Type("x");
        var address = PropertyWith("1.1.2");
        Click(address);
        Press(A, true);
        Type("999");
        ClickLine(_window.Tree, "1.1.1");
        Assert.Equal(["1.1.1", "1.1.2"], AddressesOfDevices);
        Assert.Contains("1.1.1", _window.Breadcrumb.Text);
    });

    /// <summary>The table of the panel is filled again after each change, and the row is chosen in it again. The keyboard stays in the field meanwhile.</summary>
    [Fact]
    public void A_property_of_a_row_can_be_changed_several_times() => WithTwoTrees(pane =>
    {
        ClickLine(pane.Outline, "1.1  ");
        Click(RowWith(pane.List, Second));
        Settle();
        var box = PropertyWith("Two channels");
        Click(box);
        foreach (var name in new[] { "One", "Two" })
        {
            Press(A, true);
            Type(name);
            Press(Enter);
            Settle();
            Assert.True(box.IsKeyboardFocused);
            Assert.Equal(["", name], NamesOfDevices);
        }
    });

    // ------------------------------------------------------------ apps

    /// <summary>Only the page of an app for devices is in the panel of the project. Another one opens at once, and nothing else is chosen in the project.</summary>
    [Fact]
    public void An_app_for_the_whole_project_needs_no_device() => With(() =>
    {
        _frame.Height = 1000;
        App();
        Open();
        Click(_window.MenuButton);
        Select("1.1.1");
        var pane = OpenTree("Topology");
        ClickLine(pane.Outline, "1.1  ");
        Assert.Empty(Answer(_ => true, () => Menu("Apps", "Test app")));
        Assert.Contains(_window.WorkPanels, p => p.App != null);
        Assert.Equal("1.1.1", Assert.IsType<Device>(Assert.Single(_window.Selection)).IndividualAddressString);
    });

    /// <summary>A line is chosen in the panel that is used. The device that is chosen in the project is not meant.</summary>
    [Fact]
    public void An_app_for_devices_asks_for_one_when_a_line_is_chosen() => With(() =>
    {
        _frame.Height = 1000;
        App("dca", "M-00FA_A-1234-56-7890");
        Open("1234-56-7890");
        Click(_window.MenuButton);
        Select("1.1  ");
        Click(RowWith(_window.Table, Second));
        var pane = OpenTree("Topology");
        ClickLine(pane.Outline, "1.1  ");
        Assert.Contains("Select a device first.", Assert.Single(Answer(_ => true, () => Menu("Apps", "Test app"))));
        Assert.DoesNotContain("Set up", Text);
        // It is open now, so there is something to go to.
        ClickLine(pane.Outline, "1.1.2");
        Menu("Apps", "Test app");
        Assert.Contains("Set up 1.1.2", Text);
        ClickLine(pane.Outline, "1.1  ");
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        Assert.Empty(Answer(_ => true, () => Menu("Apps", "Test app")));
        Assert.Contains("1.1.2", _window.Breadcrumb.Text);
    });
}
