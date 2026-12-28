using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

// Linking and moving with the mouse, the groups beside the tables, and the bar at the side.
public sealed partial class WindowTests
{
    private ComObjectInstanceRef[] ObjectsOf(ushort address) =>
        [.. _window.Model!.Project.DefaultInstallation.AllDevices.OfType<Device>().Single(d => d.Address == address).ActiveComObjectInstanceRefs.OfType<ComObjectInstanceRef>().OrderBy(o => o.Number)];
    private GroupAddress Group(string address) => _window.Model!.Project.DefaultInstallation.AllGroupAddresses.OfType<GroupAddress>().Single(g => g.AddressString == address);
    private static string[] LinksOf(ComObjectInstanceRef o) => [.. o.Connectors.OfType<Connector>().Select(c => c.GroupAddress.AddressString).Order()];

    private ListBoxItem SideLine(string text) => Below(_window.SidebarGroups.List).OfType<ListBoxItem>().First(i => ((GroupLine)i.DataContext).Text.StartsWith(text, StringComparison.Ordinal));
    private DataGridRow RowOf(DomObject o) => Below(_window.Table).OfType<DataGridRow>().First(r => r.Item is Row row && row.Of == o);
    private TreeViewItem TreeLine(string text) => Below(_window.Tree).OfType<TreeViewItem>().First(i => i.DataContext is ProjectNode n && n.Text.StartsWith(text, StringComparison.Ordinal));
    private static UIElement HeadOf(TreeViewItem i) => Below(i).OfType<TextBlock>().First(t => t.Text == ((ProjectNode)i.DataContext).Text);

    [Fact]
    public void Groups_beside_the_tables_are_linked_with_the_mouse_and_in_order() => With(() =>
    {
        Open();
        Select("1.1.2");
        Click(_window.SidebarGroupsBtn);
        Settle();
        var (one, two) = (ObjectsOf(2)[0], ObjectsOf(2)[1]);
        Workbench.Unlink([one, two]);
        Settle();

        // One address on one object, with a word about it before.
        Drag(Place(SideLine("0/0/1")), Place(RowOf(one)));
        Settle();
        Assert.Equal(["0/0/1"], LinksOf(one));
        Assert.Contains("Link 0/0/1 Kitchen with", _window.Word.Text);
        Assert.Null(Dragging.Said);
        _window.Model!.File.History.Undo();
        Settle();
        Assert.Empty(LinksOf(one));

        // A list chooses what the mouse comes over with the button down. What is dragged stays chosen.
        Drag(Place(SideLine("0/0/2")), Place(SideLine("0/0/1")), 1);
        Settle();
        Assert.StartsWith("0/0/2", ((GroupLine)Assert.Single(_window.SidebarGroups.List.SelectedItems.Cast<object>())).Text);

        // Several of them: with the button each object gets one.
        _window.SidebarGroups.List.SelectedItems.Clear();
        foreach (var l in _window.SidebarGroups.List.Items.Cast<GroupLine>().Where(l => l.Level == 2 && l.Text.StartsWith("0/0/", StringComparison.Ordinal))) _window.SidebarGroups.List.SelectedItems.Add(l);
        _window.SelectRows([one, two]);
        Settle();
        CaptureDemo(_frame, "sidebar-groups");
        Click(_window.SidebarLinkBtn);
        Settle();
        Assert.Equal((new[] { "0/0/1" }, new[] { "0/0/2" }), (LinksOf(one), LinksOf(two)), Same);
        // It is one step.
        _window.Model!.File.History.Undo();
        Settle();
        Assert.Empty(LinksOf(one).Concat(LinksOf(two)));

        // As many as there are objects, or it is not known which belongs to which.
        _window.SelectRows([one]);
        Settle();
        Assert.Contains("(selected: 2 and 1)", Answer(true, () => Click(_window.SidebarLinkBtn)));

        // What was linked last, and what the rooms have.
        Assert.Equal(["0/0/2", "0/0/1"], RecentGroups.Of(_window.Model!).Select(g => g.AddressString));
        Click(_window.SidebarGroups.RecentButton);
        Settle();
        Assert.Equal(2, _window.SidebarGroups.List.Items.Count);
        Click(_window.SidebarGroups.BuildingsButton);
        Settle();
        Assert.All(_window.SidebarGroups.List.Items.Cast<GroupLine>().Where(l => l.Level == 0), l => Assert.IsType<BuildingPart>(l.Target));
        Click(_window.SidebarGroups.AddressesButton);
        _window.SidebarGroups.Filter.Text = "hall";
        Settle();
        Assert.Equal(["0 Light", "0/0 Switching", "0/0/2  Hall"], _window.SidebarGroups.List.Items.Cast<GroupLine>().Select(l => l.Text));
    });

    private static bool Same((string[], string[]) a, (string[], string[]) b) => a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2);

    [Fact]
    public void What_a_drop_would_do_is_known_before() => With(() =>
    {
        var m = Open();
        var site = m.Project.DefaultInstallation;
        var (kitchen, hall) = (Group("0/0/1"), Group("0/0/2"));
        var (one, two) = (ObjectsOf(2)[0], ObjectsOf(2)[1]);
        Workbench.Unlink([one, two]);

        // In order they go to the lines from the target on.
        Dragging.For([kitchen, hall], one, [one, two], true, false)!.Do();
        Assert.Equal(["0/0/1"], LinksOf(one));
        Assert.Equal(["0/0/2"], LinksOf(two));
        Assert.Null(Dragging.For([kitchen, hall], two, [two], true, false));
        Assert.Equal("Already linked.", Assert.Throws<ValueException>(() => Dragging.For([kitchen], one, [one], false, false)!.Do()).Message);

        // A device goes to a room, and where it is already nothing is offered.
        var device = Second;
        var room = site.Buildings.OfType<BuildingPart>().SelectMany(b => b.BuildingParts.OfType<BuildingPart>().Prepend(b)).First(b => b.Name == "Kitchen");
        var drop = Dragging.For([device], room, [], false, false)!;
        Assert.StartsWith("Move 1.1.2 Two channels to ", drop.Hint);
        drop.Do();
        Assert.Equal(room, device.Building);
        Assert.Null(Dragging.For([device], room, [], false, false));
        Assert.Null(Dragging.For([device], device.Up<Line>(), [], false, false));
        Assert.Null(Dragging.For([device], ObjectsOf(1)[0].Parent, [], false, false));
        // Nothing goes into itself.
        Assert.Null(Dragging.For([site.Buildings.OfType<BuildingPart>().First()], room, [], false, false));

        // Without a line it is parked.
        Assert.Equal("Move 1.1.2 Two channels to devices without a line", Dragging.For([device], new Place(site, Part.WithoutLine), [], false, false)!.Hint);
    });

    [Fact]
    public void A_device_is_dragged_into_a_room_of_the_tree() => With(() =>
    {
        Open();
        Select("Kitchen");
        Select("1.1  ");
        var device = Second;
        Assert.Null(device.Building);
        Drag(Place(Below(RowOf(device)).OfType<DataGridCell>().First()), Place(HeadOf(TreeLine("Kitchen"))));
        Settle();
        Assert.Equal("Kitchen", device.Building?.Name);
        _window.Model!.File.History.Undo();
        Settle();
        Assert.Null(device.Building);
    });

    [Fact]
    public void Devices_can_be_parked_and_labels_printed() => With(() =>
    {
        var m = Open();
        Select("1.1  ");
        _window.SelectRows([Second]);
        InWindow<SheetsWindow>(() => Menu("Edit", "Print La_bels…"), w =>
        {
            CaptureDemo(w, "labels");
            var d = (System.Windows.Documents.FlowDocument)w.View.Document!;
            Assert.Contains("1.1.2", new System.Windows.Documents.TextRange(d.ContentStart, d.ContentEnd).Text);
            w.Close();
        });
        var device = Second;
        Menu("Edit", "Par_k");
        Settle();
        Assert.Same(device, Assert.Single(m.Project.DefaultInstallation.UnassignedDevices.OfType<Device>()));
        m.File.History.Undo();
        Settle();
        Assert.Empty(m.Project.DefaultInstallation.UnassignedDevices.OfType<Device>());
    });

    [Fact]
    public void The_filter_table_of_a_coupler_can_be_read_before_it_is_loaded() => With(() =>
    {
        var m = Open();
        // Another line, so that the coupler has two sides.
        var area = m.Project.DefaultInstallation.Areas.OfType<Area>().First(a => a.Lines.OfType<Line>().Any(l => l.AllDevicesInLine.Count > 0));
        var line = area.Lines.OfType<Line>().First(l => l.AllDevicesInLine.Count > 0);
        var device = line.AllDevicesInLine.OfType<Device>().First();
        device.Address = 0;
        Settle();
        InWindow<SheetsWindow>(() => { Select("1.1.0"); Menu("Edit", "Preview _Filter Table…"); }, w =>
        {
            CaptureDemo(w, "filter-table");
            var d = (System.Windows.Documents.FlowDocument)w.View.Document!;
            Assert.Contains("Routed between line 1.1 and the other lines: 0 group addresses.", new System.Windows.Documents.TextRange(d.ContentStart, d.ContentEnd).Text);
            w.Close();
        });
    });

    [Fact]
    public void What_is_to_be_done_is_kept_in_the_project() => With(() =>
    {
        var m = Open();
        Click(_window.SidebarTodoBtn);
        Settle();
        _window.SidebarTodo.What.Text = "Label the cabinet";
        Click(_window.SidebarTodo.AddButton);
        Settle();
        var item = Assert.Single(m.Project.ToDoItems.OfType<ToDoItem>());
        Assert.Equal(("Label the cabinet", ToDoItemStatus.Open), (item.Description, item.CurrentStatus));
        Click(Below(_window.SidebarTodo.List).OfType<CheckBox>().Single());
        Settle();
        Assert.Equal(ToDoItemStatus.Accomplished, item.CurrentStatus);
        CaptureDemo(_frame, "sidebar-todo");
        Click(_window.SidebarTodo.WithDone);
        Settle();
        Assert.Contains("No open items", Text);
        Click(_window.SidebarTodo.WithDone);
        Settle();
        Click(Below(_window.SidebarTodo.List).OfType<Button>().Single());
        Settle();
        Assert.Empty(m.Project.ToDoItems.OfType<ToDoItem>());
    });

    [Fact]
    public void A_group_beside_the_tables_leads_to_its_place() => With(() =>
    {
        Open();
        Select("1.1.2");
        Click(_window.SidebarGroupsBtn);
        Settle();
        _window.SidebarGroups.List.SelectedItems.Clear();
        _window.SelectRows([ObjectsOf(2)[0]]);
        Settle();
        Assert.False(_window.SidebarLinkBtn.IsEnabled);
        // The button knows of a choice in the list at once.
        _window.SidebarGroups.List.SelectedItem = _window.SidebarGroups.List.Items.Cast<GroupLine>().Single(l => l.Text.StartsWith("0/0/1", StringComparison.Ordinal));
        Assert.True(_window.SidebarLinkBtn.IsEnabled);
        SideLine("0/0/1").Focus();
        Press(Enter);
        Settle();
        Assert.Equal([Group("0/0/1")], _window.Selection);
        Assert.StartsWith("Associations (", _window.TablePage.Header as string);
    });

    [Fact]
    public void A_serial_number_does_instead_of_the_button() => WithBus((bus, at) =>
    {
        byte[] serial = [0, 0xFA, 9, 8, 7, 6];
        // Nobody has pressed a button yet.
        bus.Devices[0].IsProgramming = false;
        bus.Devices.Add(new VirtualDevice(0x11FF).Empty(serial));
        Second.SerialNumber = serial;
        Select("1.1.2");
        Click(_window.SidebarOpsBtn);
        Settle();
        Menu("Download", "Download _Individual Address");
        Until(() => _window.Jobs.Lines.SingleOrDefault() is { WaitsForButton: true, IsSerialPossible: true } l && l.State.Contains("Press the programming button", StringComparison.Ordinal));
        Settle(200);
        CaptureDemo(_frame, "sidebar-operations");
        Click("Use Serial Number");
        UntilOver(1);
        var line = _window.Jobs.Lines[0];
        Assert.Equal(("Individual address 1.1.2 assigned", false, false), (line.State, line.IsFailed, line.IsSerialPossible));
        Assert.Contains(bus.Devices, d => d.Address == 0x1102);
        // When all is over, it shows by itself how it ended.
        Settle();
        Assert.Contains("Individual address 1.1.2 assigned", Text);
        Click(_window.SidebarOperations.ActiveButton);
        Settle();
        Assert.Contains("No active operations", Text);
        Click(_window.SidebarOperations.HistoryButton);
        Settle();
        Click(_window.SidebarOperations.ClearHistoryButton);
        Settle();
        Assert.Empty(_window.Jobs.Lines);
    });
}
