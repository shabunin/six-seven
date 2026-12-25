using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    private void Tool(TabItem tab)
    {
        tab.IsSelected = true;
        Settle();
        Assert.True(tab.IsSelected);
    }

    /// <summary>Opens one of the tools in a panel, which gets the place that it needs.</summary>
    private ProjectView.WorkPanel Engineering(string kind)
    {
        var panel = _window.ShowTool(kind);
        Settle();
        Assert.True(panel.Body.IsVisible);
        return panel;
    }

    [Fact]
    public void Engineering_groups_skip_taken_numbers_link_remove_and_undo() => With(() =>
    {
        var m = Open();
        var tool = Engineering("Group Editor").Editor!;
        Assert.Equal(3, tool.Addresses.Items.Count);
        tool.DeviceScope.SelectedIndex = 1;
        tool.DeviceLinks.IsChecked = true;
        Assert.Single(tool.Objects.Items.Cast<ObjectItem>());
        Assert.Equal(2, tool.Addresses.Items.Count);
        tool.DeviceScope.SelectedIndex = 0;
        Assert.Equal(3, tool.Addresses.Items.Count);
        tool.First.Text = "0/0/1";
        tool.Amount.Text = "2";
        tool.Pattern.Text = "Office {n}";
        tool.Pairs.IsChecked = true;
        Assert.Contains("0/0/3", tool.Preview.Text);
        Click(tool.Create);
        Settle();
        var site = m.Project.DefaultInstallation;
        Assert.Equal(7, site.AllGroupAddresses.Count);
        var added = site.GroupAddressesByNumber()[3];
        Assert.Equal("Office 1 · Command", added.Name);
        Assert.Equal("Office 2 · Status", site.GroupAddressesByNumber()[6].Name);
        tool.Objects.SelectedIndex = 0;
        Settle();
        Assert.True(tool.Link.IsEnabled, tool.Match.Text);
        Click(tool.Link);
        Settle();
        Assert.True(added.IsConnected, tool.Feedback.Text);
        Assert.Equal("DPST-1-1", added.DatapointTypeObject.Id);
        Assert.True(tool.Unlink.IsEnabled);
        CaptureDemo(_frame, "groups");
        Click(tool.Unlink);
        Settle();
        Assert.False(added.IsConnected);
        m.Project.UndoManager.Undo();
        Settle();
        Assert.True(added.IsConnected);
        m.Project.UndoManager.Undo();
        m.Project.UndoManager.Undo();
        Settle();
        Assert.Equal(3, site.AllGroupAddresses.Count);
        tool.First.Text = "31/7/255";
        Assert.False(tool.Create.IsEnabled);
        Assert.True(_window.Explorer.IsVisible);
    });

    [Fact]
    public void Engineering_rejects_equal_size_different_types_before_changing_links() => With(() =>
    {
        var m = Open();
        var site = m.Project.DefaultInstallation;
        var g = Workbench.GroupAddressOf(site, 30, "Movement");
        g.DatapointTypeObject = _window.Model!.Find("DPST-1-8")!;
        var o = Second.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
        Assert.Equal("DPT mismatch", AddressPlan.Check(g, [o]).Error);
        Assert.Throws<ValueException>(() => AddressPlan.Connect(g, [o]));
        Assert.False(g.IsConnected);
        g.DatapointTypeObject = _window.Model.Find("DPST-5-1")!;
        Assert.Equal("Size mismatch", AddressPlan.Check(g, [o]).Error);
        Assert.False(g.IsConnected);
        var existing = site.GroupAddressesByNumber()[2];
        Assert.Null(existing.DatapointTypeObject);
        o.Set("DatapointType", "DPST-1-8");
        Assert.Equal("DPT mismatch", AddressPlan.Check(existing, [o]).Error);
    });

    [Fact]
    public void Engineering_drag_between_rows_links_the_correct_object() => With(() =>
    {
        var m = Open();
        var target = Workbench.GroupAddressOf(m.Project.DefaultInstallation, 31, "Drag target");
        Settle();
        var tool = Engineering("Group Editor").Editor!;
        tool.FindAddress.Text = "Drag target";
        Settle();
        var from = (DataGridRow)tool.Objects.ItemContainerGenerator.ContainerFromIndex(0);
        var to = (DataGridRow)tool.Addresses.ItemContainerGenerator.ContainerFromIndex(0);
        Assert.NotNull(from);
        Assert.NotNull(to);
        Drag(Place(from), Place(to));
        Settle();
        Assert.True(target.IsConnected, tool.Feedback.Text);
        Assert.Equal(1, target.Connectors.Count);
    });

    [Fact]
    public void Engineering_matches_a_scan_reads_identity_and_reviews_only_the_selection() => WithBus((bus, _) =>
    {
        var panel = Engineering("Line Scan").Scan!;
        Assert.Equal(2, panel.Rows.Length);
        Assert.All(panel.Rows, r => Assert.Equal("Not checked", r.Result));
        panel.Range.Text = "1.1.1 - 1.1.7";
        Click(panel.ScanButton);
        Until(() => panel.Rows.Length == 3, 3000);
        Assert.Equal(["Mask matched", "No response", "Outside project"], panel.Rows.Select(r => r.Result));
        panel.Devices.SelectedIndex = 0;
        Settle();
        Click(panel.Inspect);
        Until(() => panel.Rows[0].Info != null, 3000);
        Assert.Contains("00FA:01020304", panel.Report());
        Assert.Contains("1.1.7", panel.Report());
        Assert.Empty(bus.Changes);
        CaptureDemo(_frame, "commission");
        InWindow<DeviceReview>(() => Click(panel.Download), review =>
        {
            Assert.Equal("1.1.1", Assert.Single(review.Rows).Address);
            Assert.False(review.Download.IsEnabled);
        });
        panel.Scope.SelectedIndex = 3;
        Assert.Single(panel.Devices.Items.Cast<CommissionRow>());
        panel.Devices.SelectedIndex = 0;
        Assert.False(panel.Download.IsEnabled);
        _window.Bus.Close();
        Until(() => panel.Rows.Length == 2 && !panel.ScanButton.IsEnabled);
        Assert.All(panel.Rows, r => Assert.Equal("Not checked", r.Result));
        Assert.All(bus.Devices, d => Assert.Equal(0, d.Restarts));
    });

    [Fact]
    public void Engineering_rejects_cross_line_scans_and_never_treats_unscanned_devices_as_missing() => WithBus((bus, _) =>
    {
        var panel = Engineering("Line Scan").Scan!;
        panel.Range.Text = "1.1.245 - 1.2.10";
        Click(panel.ScanButton);
        Settle();
        Assert.Empty(bus.All);
        panel.Range.Text = "1.1.1";
        Click(panel.ScanButton);
        Until(() => panel.Rows[0].Checked);
        Assert.Equal("Not checked", panel.Rows[1].Result);
        Assert.Equal("0", panel.Missing.Text);
        Second.Name = "Edited";
        Settle();
        Assert.False(panel.Rows[0].Checked);
    });

    [Fact]
    public void Engineering_copy_room_reopens_with_new_local_links_and_shared_central_address() => With(() =>
    {
        var m = Open();
        var tool = Engineering("Group Editor").Editor!;
        tool.Rooms.SelectedIndex = 1;
        InWindow<ExtendedCopyWindow>(() => Click(tool.Copy), dialog =>
        {
            dialog.Copy[CopyLevel.Associations].Mode = CopyMode.Create;
            dialog.Copy[CopyLevel.MiddleGroups].Mode = CopyMode.Create;
            dialog.Copy[CopyLevel.MiddleGroups].Number = 1;
            var rooms = dialog.Copy[CopyLevel.BuildingParts];
            (rooms.Renaming, rooms.From, rooms.To) = (CopyRenaming.ReplaceText, "Kitchen", "Office");
            dialog.Accept();
        });
        Settle();
        Assert.Equal(3, m.Project.DefaultInstallation.AllDevices.Count);
        var copy = Path.Combine(_folder, "Rooms.knxproj");
        m.File.Save(copy);
        Assert.True(_window.CloseProject());
        Assert.True(_window.Open(copy));
        Settle();
        var device = _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.Building?.Name == "Office");
        Assert.Equal("0/1/1, 2/1/1", Workbench.LinksOf(device.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First()));
    });

    [Fact]
    public void Engineering_tool_pages_open_local_archives_without_mutating_them()
    {
        var projects = Environment.GetEnvironmentVariable("SIXSEVEN_PROJECTS") is { Length: > 0 } dir
            ? Directory.GetFiles(dir, "*.knxproj") : [];
        Assert.SkipWhen(projects.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        With(() =>
        {
            foreach (var project in projects)
            {
                Assert.True(_window.OpenCopy(project));
                Settle();
                var site = _window.Model!.Project.DefaultInstallation;
                Assert.Equal(site.AllGroupAddresses.Count, Engineering("Group Editor").Editor!.Addresses.Items.Count);
                Assert.Equal(site.AllDevices.Count, Engineering("Line Scan").Scan!.Rows.Length);
                Assert.Equal(site.AllGroupAddresses.Count, Engineering("Group Values").Live!.Groups.Items.Count);
                _window.ResetPanels();
                Assert.False(_window.Model.File.IsChanged);
                Assert.True(_window.CloseProject());
                Settle();
            }
        }, 240);
    }

    [Fact]
    public void Engineering_failed_identity_read_blocks_a_previously_matched_device() => WithBus((bus, _) =>
    {
        var panel = Engineering("Line Scan").Scan!;
        panel.Range.Text = "1.1.1";
        Click(panel.ScanButton);
        Until(() => panel.Rows[0].Checked);
        panel.Devices.SelectedIndex = 0;
        Settle();
        Assert.True(panel.Download.IsEnabled);
        bus.Devices.RemoveAt(0);
        Click(panel.Inspect);
        Until(() => panel.ScanButton.Content.ToString() == "Scan line", 3000);
        Assert.Equal("Info read failed", panel.Rows[0].Result);
        Assert.False(panel.Download.IsEnabled);
        Assert.Empty(_window.Jobs.Lines);
    });

    [Fact]
    public void Engineering_live_writes_require_a_known_compatible_format() => WithBus((bus, _) =>
    {
        var site = _window.Model!.Project.DefaultInstallation;
        var group = Workbench.GroupAddressOf(site, 30, "Movement");
        group.DatapointTypeObject = _window.Model.Find("DPST-1-8")!;
        Settle();
        var live = Engineering("Group Values").Live!;
        live.Groups.SelectedItem = live.Groups.Items.Cast<LiveRow>().Single(r => r.Number == 30);
        Settle();
        Assert.True(live.ReadButton.IsEnabled);
        Assert.False(live.WriteButton.IsEnabled);
        Assert.Empty(bus.All);
    });

    private static void TellGroup(VirtualInterface port, ushort address, params byte[] content) =>
        port.Tell(new Telegram { Source = 0x1101, Destination = address, IsGroup = true, Content = content }
            .ToFrame(Telegram.Indication)).Wait();

    [Fact]
    public void Engineering_live_watch_uses_project_types_and_requires_confirmation_for_each_write() => WithBus((bus, port) =>
    {
        Click(Engineering("Group Editor").Editor!.Live);
        Settle();
        var live = _window.WorkPanels[^1].Diagnostics!.Live!;
        Assert.True(live.IsVisible);
        Assert.Single(live.Groups.Items.Cast<LiveRow>());
        Assert.Empty(bus.All);
        Click(live.ReadButton);
        Until(() => live.Latest(1) == "On");
        Assert.Empty(bus.Changes);
        Until(() => live.WriteButton.IsEnabled);
        live.Input.Text = "off";
        Assert.Contains("0/0/1", Answer(false, () => Click(live.WriteButton)));
        Assert.Equal([1], bus.Devices[0].Groups[1]);
        Answer(true, () => Click(live.WriteButton));
        Until(() => bus.Devices[0].Groups[1][0] == 0);
        TellGroup(port, 1, 0, 0x80);
        Until(() => live.Latest(1) == "Off");
        live.Render();
        Assert.Equal("Off", Assert.IsType<LiveRow>(live.Groups.SelectedItem).Value);
        Assert.NotEmpty(live.Talkers.Items);
        // The table of the project has it too, and one gets there from here.
        Click(live.Go);
        Settle();
        var group = (GroupAddress)((ProjectNode)_window.Tree.SelectedItem).Target!;
        Assert.Equal(1, (int)group.Address!);
        Assert.True(_window.GoTo(group.Parent));
        Settle();
        Assert.Equal("Off", _window.Table.Items.OfType<GroupAddressRow>().Single(r => r.Address == "0/0/1").Live);
        _window.Bus.Close();
        Until(() => live.Latest(1) == "");
    });

    [Fact]
    public void Engineering_group_table_tracks_scaled_values_and_resets_on_project_close() => WithBus((bus, port) =>
    {
        var site = _window.Model!.Project.DefaultInstallation;
        var group = Workbench.GroupAddressOf(site, 5, "Living room · brightness");
        group.DatapointTypeObject = _window.Model.Find("DPST-5-1")!;
        Settle();
        var live = Engineering("Group Values").Live!;
        live.Groups.SelectedItem = live.Groups.Items.Cast<LiveRow>().Single(r => r.Number == 5);
        TellGroup(port, 1, 0, 0x81);
        foreach (byte value in new byte[] { 105, 175, 140, 180, 225, 175, 190, 160, 225, 255 })
        {
            TellGroup(port, 5, 0, 0x80, value);
            Settle(30);
        }
        Until(() => live.Latest(5).Contains("100", StringComparison.Ordinal));
        live.Render();
        Settle();
        Assert.Equal(10, Assert.IsType<LiveRow>(live.Groups.SelectedItem).Count);
        Assert.Equal("On", live.Latest(1));
        CaptureDemo(_frame, "live");
        Assert.Empty(bus.Changes);
        Portable.Windows.HiddenHost.Answer = _ => 7;
        try { Assert.True(_window.CloseProject()); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        Assert.Empty(live.Groups.Items);
        Assert.Equal("", live.Latest(5));
        Assert.True(_window.StartPage.IsSelected);
    });
}
