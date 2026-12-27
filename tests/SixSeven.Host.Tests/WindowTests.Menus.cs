using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host.Tests;

// The menus and keys of the workplace: that things are where people look for them, and do what they say.
public sealed partial class WindowTests
{
    // The left keys, as a keyboard sends them.
    private const int ControlKey = 0xA2, ShiftKey = 0xA0, F7Key = 0x76, F8Key = 0x77, F10Key = 0x79, F11Key = 0x7A, F12Key = 0x7B;

    /// <summary>Presses a key while others are held.</summary>
    private static void Chord(int key, params int[] held)
    {
        held.Reverse().Aggregate(() => Press(key), (inner, h) => () => Hold(h, inner))();
        Settle();
    }

    /// <summary>What a menu has, in its order. A line between two groups is "-".</summary>
    private static string[] Headers(ItemsControl menu) => [.. menu.Items.Cast<object>().Select(i => i is MenuItem m ? m.Header.ToString()!.Replace("_", "") : "-")];

    /// <summary>An item of a menu that is open now, in whatever window that is.</summary>
    private static MenuItem OpenItem(string header) => PresentationSource.CurrentSources.OfType<HwndSource>()
        .SelectMany(s => s.RootVisual is { } root ? Below(root) : []).OfType<MenuItem>().First(i => i.IsVisible && i.Header.ToString()!.Replace("_", "") == header);

    private static MenuItem Item(ItemsControl menu, string header) => menu.Items.OfType<MenuItem>().Single(i => i.Header.ToString()!.Replace("_", "") == header);

    [Fact]
    public void The_context_menu_is_in_the_usual_order() => With(() =>
    {
        Open();
        Select("1.1  ");
        var row = Below(_window.Table).OfType<DataGridRow>().First();
        Click(Below(row).OfType<DataGridCell>().First(), button: 1);
        Settle(300);
        var menu = _window.Table.ContextMenu;
        Assert.True(menu.IsOpen);
        Assert.Equal(["Open", "Download", "Unload", "Info", "Restart Device", "Compare Device", "Preview Filter Table…", "Print Labels…", "Edit Parameters", "Link with…", "Link in Order", "Unlink", "Put into Room…", "Move to…", "Park", "Update Application Program…", "Replace Device…", "Add to Device Templates…", "Split Project…", "Read Value", "Write Value…", "-",
            "Add", "Delete", "-", "Cut", "Copy", "Paste", "Paste Special…", "Paste Extended…", "-", "Properties"], Headers(menu));
        // A device, and no bus.
        Assert.Equal(["Open", "Download", "Unload", "Info", "Print Labels…", "Edit Parameters", "Put into Room…", "Move to…", "Park", "Update Application Program…", "Replace Device…", "Add to Device Templates…", "Add", "Delete", "Cut", "Copy", "Paste Extended…", "Properties"],
            menu.Items.OfType<MenuItem>().Where(i => i.IsEnabled).Select(i => i.Header.ToString()!.Replace("_", "")));
        Assert.Equal("Alt+Enter", Item(menu, "Properties").InputGestureText);
        CaptureMenu(menu, "menu-device");
        var download = Item(menu, "Download");
        Assert.Equal(["Download", "Download All", "Download Partial", "Download Individual Address", "Individual Address by Serial Number", "Overwrite Individual Address…",
            "Download Application", "Download Parameters", "Download Group Addresses"], Headers(download));
        Assert.Equal(["Unload Application…", "Unload Application and Address…", "Master Reset…"], Headers(Item(menu, "Unload")));
        Assert.Equal(["Device Info", "Check Devices…"], Headers(Item(menu, "Info")));
        Assert.Equal(["Ctrl+D", "Ctrl+Shift+L", "Ctrl+Shift+I", "Ctrl+Shift+Alt+I", "Ctrl+Shift+Alt+D"],
            new[] { "Download", "Download All", "Download Individual Address", "Overwrite Individual Address…", "Download Application" }.Select(h => Item(download, h).InputGestureText));
        Assert.Equal(["", "Ctrl+U", ""], Item(menu, "Unload").Items.OfType<MenuItem>().Select(i => i.InputGestureText ?? ""));
        Assert.Equal("Ctrl+R", Item(menu, "Restart Device").InputGestureText);

        // The parameters of the device of the row.
        Click(Item(menu, "Edit Parameters"));
        Settle();
        Assert.True(_window.ParametersPage.IsSelected);
        Assert.StartsWith("1.1.1", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text, StringComparison.Ordinal);

        // Open goes from a row into what it stands for.
        Select("1.1  ");
        Click(_window.TablePage);
        row = Below(_window.Table).OfType<DataGridRow>().First(r => r.IsVisible && r.Item is Row { Of: Device { Address: 2 } });
        var top = row.PointToScreen(new()).Y;
        Click(Below(row).OfType<DataGridCell>().First(), button: 1);
        Settle(300);
        Assert.True(_window.Table.ContextMenu.IsOpen);
        // A device brings its page of parameters, and the table must not move under the mouse for that.
        Assert.Equal(top, row.PointToScreen(new()).Y);
        Assert.Equal((ushort)2, Assert.IsType<Device>(Assert.Single(_window.Selection)).Address);
        Assert.True(Item(_window.Table.ContextMenu, "Open").IsEnabled);
        Click(Item(_window.Table.ContextMenu, "Open"));
        Settle();
        Assert.StartsWith("1.1.2", Assert.IsType<ProjectNode>(_window.Tree.SelectedItem).Text, StringComparison.Ordinal);
    });

    [Fact]
    public void Properties_come_with_the_menu_and_with_the_keys() => With(() =>
    {
        Open();
        Select("1.1.2");
        _window.Tree.Focus();
        Press(F8Key);
        Assert.False(_window.PropertiesPanel.IsVisible);
        // Alt and Enter show them, and Alt does not open the menu bar then.
        Chord(Enter, AltKey);
        Assert.True(_window.PropertiesPanel.IsVisible);
        Assert.False(_window.Bar.IsVisible);
        Assert.True(_window.PropertiesPanel.IsKeyboardFocusWithin);

        // Another part of the side bar is open: the menu brings the properties back.
        Click(_window.SidebarHistoryBtn);
        Settle();
        Assert.False(_window.PropertiesBody.IsVisible);
        Click(Below(_window.Tree).OfType<TextBlock>().First(b => b.Text.StartsWith("1.1.2", StringComparison.Ordinal)), button: 1);
        Settle(300);
        Assert.True(_window.Tree.ContextMenu.IsOpen);
        Click(Item(_window.Tree.ContextMenu, "Properties"));
        Settle();
        Assert.True(_window.PropertiesBody.IsVisible);
        Assert.Equal("Two channels", LineOf<TextLine>("Name").Text);
    });

    [Fact]
    public void The_add_button_names_and_does_what_is_usual_here() => With(() =>
    {
        var m = Open();
        string Add(string node) { Select(node); return (string)_window.AddQuick.Content; }
        Assert.Equal("Add Areas", Add("Topology"));
        Assert.Equal("Add Lines", Add("1  "));
        Assert.Equal("Add Devices", Add("1.1  "));
        Assert.Equal("Add Devices", Add("1.1.2"));
        Assert.Equal("Add Main Groups", Add("Group addresses"));
        Assert.Equal("Add Middle Groups", Add("0  "));
        Assert.Equal("Add Group Addresses", Add("0/0"));
        Assert.Equal("Add Trades", Add("Trades"));
        Assert.Equal("Add Buildings", Add("Buildings"));
        Assert.Equal("Add Devices", Add("Kitchen"));
        Assert.Equal("Add Building Parts", Add("House"));
        CaptureDemo(_frame, "toolbar-add");

        // The button makes it at once.
        InWindow<FormWindow>(() => Click(_window.AddQuick), w =>
        {
            w.Lines.Items.OfType<TextLine>().First(l => l.Label == "Name").Text = "Attic";
            w.Accept();
        });
        Assert.Contains(m.Project.DefaultInstallation.Buildings.OfType<BuildingPart>().Single().BuildingParts.OfType<BuildingPart>(), p => p.Name == "Attic");

        // The keys: one for what is usual, one for the list.
        Select("1  ");
        _window.Tree.Focus();
        InWindow<FormWindow>(() => Chord('A', ControlKey, ShiftKey), w =>
        {
            Assert.Equal("Add lines", w.Title);
            w.Close();
        });
        Chord('A', ControlKey, AltKey);
        Settle(300);
        Assert.Contains("_Area…", Text);
        Assert.Contains("_Device from the catalog…", Text);
        Press(EscapeKey);

        // On a line the usual thing is a device, and that comes from the catalog.
        Select("1.1  ");
        Click(_window.AddQuick);
        Settle();
        Assert.True(Catalog.IsVisible);
        Assert.True(_window.Tree.IsVisible);
        Assert.Contains("Add to 1.1 Living", Text);
    });

    [Fact]
    public void Keys_of_other_tools_show_the_sections_and_the_side_bar() => With(() =>
    {
        Open();
        string[] Roots() => [.. _window.Tree.Items.Cast<ProjectNode>().Where(n => n.Key is Place).Select(n => n.Text)];
        _window.Tree.Focus();
        Chord(F10Key, ControlKey);
        Assert.Equal(["Group addresses"], Roots());
        Chord(F7Key, ControlKey);
        Assert.Equal(["Buildings"], Roots());
        Chord(F12Key, ControlKey);
        Assert.Equal(["Topology"], Roots());
        Chord(F11Key, ControlKey);
        Assert.Equal(["Topology", "Group addresses", "Buildings", "Trades"], Roots());

        // A panel that is used changes its kind instead, and the tree stays.
        var panel = _window.OpenPanel("Topology", Dock.Top);
        Settle();
        Chord(F10Key, ControlKey);
        Assert.Equal("Group Addresses", Assert.Single(_window.WorkPanels).Kind);
        Assert.Equal(4, Roots().Length);
        // Ctrl+Shift+F4 closes it.
        Chord(F4Key, ControlKey, ShiftKey);
        Assert.Empty(_window.WorkPanels);

        // The side bar.
        Chord(F7Key, ControlKey, ShiftKey);
        Assert.True(_window.OperationsDrawer.IsVisible);
        Chord(0x74, ControlKey, ShiftKey); // F5
        Assert.True(_window.WorkspacesDrawer.IsVisible);

        // New panels go beside the others when that is chosen.
        Click(_window.Panels);
        Settle(300);
        Assert.Equal(["Project", "Topology", "Catalog", "Buildings", "Group Addresses", "Diagnostics", "Apps", "All Panels", "-", "Split Panels Horizontally", "Split Panels Vertically"],
            Headers(ItemsControl.ItemsControlFromItemContainer(OpenItem("Topology"))).Take(11));
        Assert.True(OpenItem("Split Panels Horizontally").IsChecked);
        Click(OpenItem("Split Panels Vertically"));
        Settle();
        Click(_window.Panels);
        Settle(300);
        Assert.True(OpenItem("Split Panels Vertically").IsChecked);
        Click(OpenItem("Topology"));
        Settle();
        var beside = Assert.Single(_window.WorkPanels);
        Assert.True(beside.Body.PointToScreen(new()).X > _window.Tree.PointToScreen(new()).X + _window.Tree.ActualWidth);
        // Ctrl+Shift+W is the workspace with the project alone.
        Chord('W', ControlKey, ShiftKey);
        Assert.Empty(_window.WorkPanels);
    });
}
