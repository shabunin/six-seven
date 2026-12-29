using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

// What is for the whole project or for the program has panels: the catalog, the search, the downloads and the messages.
public sealed partial class WindowTests
{
    private CatalogView Catalog => _window.WorkPanels.LastOrDefault(p => p.Catalog != null)?.Catalog ?? _window.Catalog;
    private SearchView Search => _window.WorkPanels.Last(p => p.Search != null).Search!;
    /// <summary>What the tab of the view tells.</summary>
    private string OpenPanels => _window.PanelsOf(_window.Work[_window.WorkIndex]);
    private Rect PlaceOf(UIElement e) => new(e.TranslatePoint(new(), _frame), e.RenderSize);

    [Fact]
    public void What_is_for_the_whole_project_splits_the_window() => With(() =>
    {
        Open();
        Select("1.1.2");
        Page("rameters");
        TabItem[] Tabs() => [.. _window.Pages.Items.OfType<TabItem>().Where(t => t.IsVisible)];
        var tabs = Tabs();
        (Action Open, string Kind)[] ways =
        [
            (() => Press('K', true), "Catalog"), (() => Menu("View", "_Catalog"), "Catalog"),
            (() => { Click(_window.Panels); Settle(300); Click(OpenItem("Catalog")); }, "Catalog"),
            (() => Click(_window.SearchQuick), "Project Search"), (() => Chord('F', ControlKey, ShiftKey), "Project Search"),
            (() => Menu("View", "_Messages"), "Messages"), (() => Menu("View", "Pending O_perations"), "Pending Operations"),
        ];
        foreach (var (open, kind) in ways)
        {
            _window.ResetPanels();
            _window.Pages.SelectedItem = _window.ParametersPage;
            Settle();
            open();
            Settle();
            var one = Assert.Single(_window.WorkPanels);
            Assert.Equal(kind, one.Kind);
            // Both are seen, and the panel of the project is as it was.
            Assert.True(one.Body.IsVisible && one.Body.IsKeyboardFocusWithin, kind);
            Assert.True(_window.ParametersPage.IsSelected && _window.Explorer.IsVisible, kind);
            Assert.Equal(tabs, Tabs());
            Assert.True(PlaceOf(one.Body).Bottom <= PlaceOf(_window.Primary).Top, kind);
            Assert.Equal($"{kind}, Project", OpenPanels);
            // The keys go to where one types, when there is such a place.
            if (one.Find != null) Assert.True(one.Find.IsKeyboardFocused, kind);
            // It is not opened twice.
            _window.FocusPanel(null);
            open();
            Settle();
            Assert.Same(one, Assert.Single(_window.WorkPanels));
            Assert.True(one.Body.IsKeyboardFocusWithin, kind);
        }
    });

    [Fact]
    public void The_keys_go_back_to_the_project_when_a_panel_is_closed() => With(() =>
    {
        Open();
        Select("1.1  ");
        foreach (var kind in new[] { "Catalog", "Project Search", "Pending Operations", "Messages", "Diagnostics", "Buildings" })
        {
            foreach (var close in new Action<ProjectView.WorkPanel>[] { _ => Press('W', true), p => Click(Below(p.Body).OfType<Button>().First(b => "Close panel".Equals(b.ToolTip))) })
            {
                var panel = _window.ShowTool(kind);
                Settle();
                Assert.True(panel.Body.IsKeyboardFocusWithin, kind);
                close(panel);
                Settle();
                Assert.Empty(_window.WorkPanels);
                Assert.True(_window.Primary.IsKeyboardFocusWithin, $"{kind}: the keys go to {Keyboard.FocusedElement}");
                Assert.Equal("Project", OpenPanels);
            }
        }
    });

    [Fact]
    public void New_panels_go_where_there_is_room() => With(() =>
    {
        Open();
        Press('K', true);
        Settle();
        Chord('F', ControlKey, ShiftKey);
        Menu("View", "_Messages");
        Settle();
        // Three of them and the project, and still each can be used.
        var places = _window.WorkPanels.Select(p => p.Body).Append(_window.Primary).ToList();
        CaptureDemo(_frame, "panels-with-room");
        // The tab of the table is seen beside the search, also in a narrow panel.
        var (tab, strip) = (PlaceOf(_window.TablePage), PlaceOf(_window.Pages));
        Assert.True(strip.Width < 300 && tab.Width > 40 && tab.Left >= strip.Left && tab.Left + 40 < PlaceOf(_window.FindRows).Left, $"{tab} {strip}");
        foreach (var p in places.Where(p => p.IsVisible)) Assert.True(p.ActualHeight >= 200 && p.ActualWidth >= 400, $"{p.ActualWidth} x {p.ActualHeight}");
        // However many come, none gets smaller than that. The rest become tabs.
        foreach (var kind in AllPanels) _window.OpenPanel(kind);
        Settle();
        Assert.Equal(AllPanels.Length + 3, _window.WorkPanels.Count);
        Assert.All(_window.WorkPanels, p => Assert.True(p.IsDocked));
        foreach (var p in _window.WorkPanels.Select(p => p.Body).Append(_window.Primary).Where(p => p.IsVisible))
            Assert.True(p.ActualHeight >= 180 && p.ActualWidth >= 400, $"{p.ActualWidth} x {p.ActualHeight}");
    });

    [Fact]
    public void A_window_that_is_too_low_is_split_sideways_and_a_small_one_gets_tabs() => With(() =>
    {
        Open();
        _frame.Height = 380;
        Settle(200);
        Press('K', true);
        Settle();
        Assert.True(Catalog.IsVisible && _window.Primary.IsVisible);
        Assert.True(PlaceOf(_window.WorkPanels[0].Body).Left >= PlaceOf(_window.Primary).Right);
        _window.ResetPanels();
        _frame.Width = 700;
        Settle(200);
        Press('K', true);
        Settle();
        Assert.True(Catalog.IsVisible);
        Assert.False(_window.Primary.IsVisible);
        var group = Assert.IsAssignableFrom<TabControl>(PanelDock.Group(_window.WorkPanels[0].Body));
        Assert.Equal(["Catalog", "Project"], group.Items.Cast<TabItem>().Select(t => t.Header.ToString()!).Order());
        // It still knows where devices go, and the project is one click away.
        Assert.Contains("1.1 Living", Catalog.AddButton.Content.ToString());
        Click(group.Items.Cast<TabItem>().Single(t => t.Header.ToString() == "Project"));
        Settle();
        Assert.True(_window.Primary.IsVisible);
    });

    [Fact]
    public void The_catalog_beside_the_tree_adds_to_what_is_chosen_there() => With(() =>
    {
        var m = Open();
        Press('K', true);
        Settle();
        // It follows the tree, and stays where it is.
        Select("1.1  ");
        Assert.True(Catalog.IsVisible);
        Assert.Contains("1.1 Living", Catalog.AddButton.Content.ToString());
        CaptureDemo(_frame, "catalog-panel");
        // A panel with a tree of its own tells too, when that was used last.
        var rooms = _window.OpenPanel("Buildings");
        Settle();
        var room = NodesOf(rooms.Project!.Outline).First(n => n.Target is BuildingPart { Type: BuildingPartType.Room });
        foreach (var n in NodesOf(rooms.Project.Outline)) n.IsExpanded = true;
        room.IsSelected = true;
        Settle();
        Assert.Contains($"{((BuildingPart)room.Target!).Name} (1.1)", Catalog.AddButton.Content.ToString());
        Catalog.Products.SelectedIndex = 0;
        Click(Catalog.AddButton);
        Settle();
        var made = m.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == "1.1.3");
        Assert.Equal(room.Target, made.Building);
        _window.FocusPanel(null);
        Select("1.1  ");
        Assert.DoesNotContain("(1.1)", Catalog.AddButton.Content.ToString());
    });

    [Fact]
    public void The_commands_are_for_the_project_while_the_catalog_is_beside_it() => WithBus((bus, at) =>
    {
        Select("1.1.2");
        foreach (var kind in new[] { "Catalog", "Pending Operations", "Messages" })
        {
            var beside = _window.ShowTool(kind);
            Settle();
            Assert.True(beside.Body.IsKeyboardFocusWithin);
            Assert.True(_window.AddQuick.IsEnabled && _window.DownloadQuick.IsEnabled && _window.DeleteQuick.IsEnabled && _window.CheckQuick.IsEnabled, kind);
        }
        // A search has devices of its own. What is highlighted there is meant, and nothing when nothing is found.
        var search = _window.ShowTool("Project Search").Search!;
        Settle();
        Assert.False(_window.AddQuick.IsEnabled);
        Assert.Equal(search.Target is Device, _window.DownloadQuick.IsEnabled);
        search.Find("nothing has this name", SearchView.Everything);
        Settle();
        Assert.False(_window.AddQuick.IsEnabled || _window.DownloadQuick.IsEnabled || _window.DeleteQuick.IsEnabled);
        // Another tree has devices of its own too. While the user is at the catalog, it is not to be guessed what is meant.
        _window.OpenPanel("Topology");
        _window.ShowTool("Catalog");
        Settle();
        Assert.False(_window.AddQuick.IsEnabled || _window.DownloadQuick.IsEnabled || _window.DeleteQuick.IsEnabled);
        // A tree of another view does not count.
        _window.NewWorkTab();
        _window.ShowTool("Catalog");
        Settle();
        Assert.True(_window.AddQuick.IsEnabled);
        _window.CloseWorkTab(1);
        Settle();
        // Nor is anything loaded into a device that nobody sees.
        _window.ResetPanels();
        _window.FocusPanel(null);
        Settle();
        Assert.True(_window.DownloadQuick.IsEnabled);
        _window.AddPanelTab("Catalog", null);
        Settle();
        Assert.False(_window.Primary.IsVisible);
        Assert.False(_window.AddQuick.IsEnabled || _window.DownloadQuick.IsEnabled || _window.DeleteQuick.IsEnabled);
    });

    [Fact]
    public void What_is_chosen_stays_in_sight_when_the_window_is_split() => With(() =>
    {
        Open();
        Select("1.1  ");
        Press('K', true);
        Settle();
        Catalog.Products.SelectedIndex = 0;
        Catalog.Count.Text = "40";
        Click(Catalog.AddButton);
        Settle();
        _window.ResetPanels();
        Settle();
        Select("1.1.20");
        foreach (var kind in new[] { "Catalog", "Messages" })
        {
            _window.ShowTool(kind);
            Settle(200);
            Assert.Equal("1.1.20", ((Device)((ProjectNode)_window.Tree.SelectedItem).Target!).IndividualAddressString);
            var (line, tree) = (PlaceOf(HeadOf(TreeLine("1.1.20"))), PlaceOf(_window.Tree));
            Assert.True(line.Top >= tree.Top && line.Bottom <= tree.Bottom, $"{kind}: the line is at {line.Top} – {line.Bottom}, the tree at {tree.Top} – {tree.Bottom}");
        }
    });

    [Fact]
    public void A_product_is_dragged_from_the_catalog_onto_a_line() => With(() =>
    {
        var m = Open();
        using (var db = KnxArchive.Open(DeviceReplacementTests.Database(_folder))) m.File.Import(db, new ProductDatabase(db).Entries().Single().Id);
        Select("Topology");
        Press('K', true);
        Settle();
        Assert.Equal(2, Catalog.Products.Items.Count);
        var row = Below(Catalog.Products).OfType<ListViewItem>().First();
        var name = ((CatalogEntry)row.DataContext).Name;
        Catalog.Count.Text = "2";
        Drag(Place(row), Place(HeadOf(TreeLine("1.1  "))), 24);
        Settle();
        Assert.Contains($"Add {name} to line 1.1", _window.Word.Text);
        // The first step of the mouse was onto the other product. That one is not chosen for it.
        Assert.Equal(name, (Catalog.Products.SelectedItem as CatalogEntry)?.Name);
        Assert.Equal(4, m.Project.DefaultInstallation.AllDevices.Count);
        Assert.Null(Dragging.Said);
        // No device is made of it on another device, or on the project itself.
        Assert.Null(Dragging.For(new Dragging.Product(name, _ => { }), Second));
        Assert.Null(Dragging.For(new Dragging.Product(name, _ => { }), null));
        // It counts as used, as one that was added with the button.
        Assert.Contains(Catalog.Parts.Items.Cast<CatalogPart>(), p => p.Name == "Used Before");
    });

    [Fact]
    public void The_tab_of_a_view_tells_which_panels_are_open_in_it() => With(() =>
    {
        var path = Save("House.knxproj");
        Assert.True(_window.Open(path));
        Settle();
        string[] Said() => [.. _window.Work.Select(_window.PanelsOf)];
        Assert.Equal(["Project"], Said());
        Press('K', true);
        _window.AddPanelTab("Topology", _window.OpenPanel("Topology"));
        Settle();
        Assert.Equal(["Catalog, Topology ×2, Project"], Said());
        _window.NewWorkTab();
        Settle();
        _window.SetTreePart(Part.GroupAddresses);
        var floating = _window.OpenPanel("Messages");
        _window.FloatOrDock(floating);
        Settle();
        Assert.Equal(["Catalog, Topology ×2, Project", "Group Addresses, Messages"], Said());
        Assert.Contains(Below(_window.ProjectBar).OfType<TextBlock>(), t => t.Text == "Catalog, Topology ×2, Project");
        Assert.DoesNotContain(Below(_window.ProjectBar).OfType<TextBlock>(), t => t.Text.StartsWith("View", StringComparison.Ordinal));
        CaptureDemo(_frame, "tabs-with-panels");
        _window.RemovePanel(floating);
        _window.RemovePanel(_window.ProjectPanel);
        Settle();
        Assert.Equal("No panels", Said()[1]);

        // After a new start it is known for the views too that nobody has looked at yet.
        _window.FocusPanel(null);
        Settle();
        Assert.True(_window.CloseProject());
        Settle();
        Assert.True(_window.Open(path));
        Settle();
        Assert.Equal(["Catalog, Topology ×2, Project", "Group Addresses"], Said());
        _window.SwitchWorkTab(0);
        Settle();
        Assert.Equal(["Catalog, Topology ×2, Project", "Group Addresses"], Said());
    });

    [Fact]
    public void The_new_panels_come_back_with_the_layout_and_old_layouts_still_open() => With(() =>
    {
        Open();
        Press('K', true);
        Settle();
        Type("sw2");
        Catalog.Parts.Items.Cast<CatalogPart>().Single(p => p.Name == "In this Project").IsSelected = true;
        Chord('F', ControlKey, ShiftKey);
        Search.Find("kitchen", 2);
        Settle();
        _window.SaveLayout();
        _window.ResetPanels();
        Settle();
        Assert.Empty(_window.WorkPanels);
        _window.LoadLayout();
        Settle();
        Assert.Equal("Workspace restored.", _window.Word.Text);
        Assert.Equal(["Catalog", "Project Search"], _window.WorkPanels.Select(p => p.Kind).Order());
        Assert.Equal(("sw2", "In this Project"), (Catalog.Search.Text, Catalog.Part!.Name));
        Assert.Equal(("kitchen", 2), (Search.Query.Text, Search.Scope.SelectedIndex));
        Assert.Equal("Kitchen", ((SearchHit)Assert.Single(Search.Results.Items)!).Name);

        // Older versions had tabs for these, and kept the text of the search with the view.
        var file = Path.Combine(_folder, "settings", "workspace.json");
        foreach (var page in new[] { "CatalogPage", "SearchPage", "JobsPage", "MessagesPage", "BusPage" })
        {
            File.WriteAllText(file, $$$"""{"Root":{"Kind":"Project"},"Floating":[],"View":{"Project":{"Filter":""},"Page":"{{{page}}}","Search":"kitchen","Scope":2,"Properties":true,"TreeWidth":260,"PropertyWidth":300}}""");
            _window.LoadLayout();
            Settle();
            Assert.Equal("Workspace restored.", _window.Word.Text);
            Assert.True(_window.TablePage.IsSelected, page);
            Assert.Empty(_window.WorkPanels);
        }
    });

    [Fact]
    public void Without_a_project_the_catalog_and_the_messages_have_the_window() => With(() =>
    {
        foreach (var (open, page) in new (Action, TabItem)[] { (() => Press('K', true), _window.CatalogPage), (() => Menu("View", "_Messages"), _window.MessagesPage) })
        {
            open();
            Settle();
            Assert.True(page.IsSelected);
            Assert.Empty(_window.WorkPanels);
            Click(_window.StartPage);
            Settle();
            Assert.True(_window.StartPage.IsSelected);
        }
        Press('K', true);
        Settle();
        Open();
        Assert.True(_window.TablePage.IsSelected);
        Assert.False(_window.CatalogPage.IsVisible);
    });

    [Fact]
    public void Messages_that_come_are_in_the_open_panel() => With(() =>
    {
        Open();
        Menu("View", "_Messages");
        Log.Write("Test", "WARN", "one line\nand another one");
        Settle();
        var view = Assert.Single(_window.WorkPanels).Messages!;
        var line = Assert.IsType<LogLine>(view.List.Items[^1]);
        Assert.Equal("Test", line.Source);
        Assert.False(view.Whole.IsVisible);
        view.List.SelectedItem = line;
        Settle();
        Assert.True(view.Whole.IsVisible);
        Assert.Equal("one line\nand another one", view.Whole.Text);
        CaptureDemo(_frame, "messages-panel");
        // The newest is in sight, until the user goes back to an older one.
        bool IsSeen(string text) => Below(view.List).OfType<ListViewItem>().Any(i => ((LogLine)i.DataContext).Text == text && PlaceOf(i) is var at && at.Bottom <= PlaceOf(view.List).Bottom && at.Top >= PlaceOf(view.List).Top);
        for (var i = 0; i < 60; i++) Log.Write("Test", "INFO", $"line {i}");
        Settle(200);
        Assert.True(IsSeen("line 59"));
        view.List.ScrollIntoView(view.List.Items[0]);
        Settle();
        Log.Write("Test", "INFO", "the last one");
        Settle(200);
        Assert.False(IsSeen("line 59") || IsSeen("the last one"));
    });
}
