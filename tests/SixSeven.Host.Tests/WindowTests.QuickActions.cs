using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Sdk.Project;
using Quick = WorkBench.Extended.QuickMenu;

namespace SixSeven.Host.Tests;

// The quick menu of the program: what it offers for what is chosen, and that all there is can be found with it.
public sealed partial class WindowTests
{
    private Quick QuickNow => _frame.QuickMenu;

    /// <summary>Chooses lines of the tree, as somebody does who holds Ctrl. The rooms have the names of group addresses, so a kind can be told too.</summary>
    private void Choose(params string[] lines)
    {
        Select(lines[0]);
        foreach (var n in NodesOf(_window.Tree)) n.IsExpanded = true;
        Settle();
        foreach (var line in lines.Skip(1)) _window.Mark(NodesOf(_window.Tree).First(n => n.Text.StartsWith(line, StringComparison.Ordinal)));
        Settle();
    }

    /// <summary>What stands under a heading, without the line that leads on.</summary>
    private static string[] Under(string head, string[] lines) =>
        [.. lines.SkipWhile(l => !l.StartsWith(head + ":", StringComparison.Ordinal)).Skip(1).TakeWhile(l => !l.Contains(": all") && !l.EndsWith(':')).Select(l => l.TrimStart('*'))];

    /// <summary>Everything that the quick menu has for what is chosen: what can be done now, and what cannot.</summary>
    private (string Head, string[] Can, string[] Cannot) ActionsNow()
    {
        Press(32, true);
        QuickNow.Finish();
        var head = QuickNow.Rows[0];
        Assert.True(head.IsHead);
        // Over the first line is the heading, and that one leads to all of them.
        if (head.All > 0) { Press(UpKey); Press(EnterKey); QuickNow.Finish(); }
        var lines = QuickNow.Rows.Where(r => !r.IsHead).Select(r => r.Line!).ToList();
        Press(EscapeKey);
        if (QuickNow.IsOpen) Press(EscapeKey);
        Assert.False(QuickNow.IsOpen);
        return (head.Head, [.. lines.Where(l => l.Off == null).Select(l => l.Name)], [.. lines.Where(l => l.Off != null).Select(l => l.Name)]);
    }

    [Fact]
    public void Quick_begins_with_what_can_be_done_with_what_is_chosen() => With(() =>
    {
        Open();
        void Has(string[] chosen, string head, params string[] first)
        {
            Choose(chosen);
            Press(32, true);
            var lines = LinesOf(QuickNow);
            Assert.StartsWith(head + ":", lines[0]);
            Assert.Equal(first, Under(head, lines).Take(first.Length));
            Assert.Equal(first[0], ChosenOf(QuickNow));
            Press(EscapeKey);
        }
        // What each kind of thing is mostly there for comes first. New devices go to lines and rooms, and to nothing else.
        Has(["Topology"], "Topology", "Add area…");
        Has(["1  "], "1 Ground floor", "Add line…", "Open", "Download", "Copy", "Delete", "Properties");
        Has(["1.1  "], "1.1 Living", "Add device…", "Add segment…", "Open", "Download", "Copy", "Delete", "Properties");
        Has(["1.1.1"], "1.1.1 Switch 2-fold", "Edit Parameters", "Download", "Put into Room…", "Copy", "Delete", "Properties");
        Has(["Group addresses"], "Group addresses", "Add main group…");
        Has(["0  "], "0 Light", "Add middle group…", "Open", "Copy", "Delete", "Properties");
        Has(["0/0  "], "0/0 Switching", "Add group addresses…", "Open", "Copy", "Delete", "Properties");
        Has(["0/0/1"], "0/0/1 Kitchen", "Link with…", "Copy", "Delete", "Properties");
        Has(["Buildings"], "Buildings", "Add part of a building…");
        Has(["House"], "House", "Add part of a building…", "Add device…");
        Has(["Trades"], "Trades", "Add trade…");
        // Several of a kind have less, and different kinds only what each of them has. Then each kind can be taken for itself.
        Has(["1.1.1", "1.1.2"], "2 devices", "Download", "Put into Room…", "Copy", "Delete", "Properties");
        Has(["0/0/1", "0/0/2"], "2 group addresses", "Copy", "Delete", "Properties");
        Has(["1.1.1", "0/0/1"], "1 device, 1 group address", "Copy", "Delete", "Only 1.1.1 Switch 2-fold", "Only 0/0/1 Kitchen");
        Has(["1.1.1", "1.1.2", "0/0/1"], "2 devices, 1 group address", "Copy", "Delete", "Only the 2 devices", "Only 0/0/1 Kitchen");
        Has(["1.1  ", "House"], "1 line, 1 building", "Download", "Copy", "Delete", "Only 1.1 Living", "Only House");
        // Group objects are chosen in the table.
        Select("1.1.2");
        Click(Below(_window.Table).OfType<DataGridRow>().First());
        Settle();
        var (head, can, _) = ActionsNow();
        Assert.StartsWith("1: ", head);
        Assert.Equal(["Edit Parameters", "Link with…", "Open", "Download", "Copy", "Delete", "Properties"], can.Take(7));
        Assert.DoesNotContain("Cut", can);
    });

    [Fact]
    public void Quick_actions_for_different_things_are_there_for_each_of_them() => With(() =>
    {
        var m = Open();
        m.Project.DefaultInstallation.Trades.Add("Shading", 1);
        Settle();
        string[] things = ["1  ", "1.1  ", "1.1.1", "0  ", "0/0  ", "0/0/1", "House", "Shading"];
        var one = things.ToDictionary(t => t, t => { Choose(t); return ActionsNow(); });
        // Only for one thing at a time, or only for things of one kind.
        string[] alone = ["Open", "Properties", "Split Project…", "Move to…", "Add device…", "Add part of a building…"];
        foreach (var a in things)
            foreach (var b in things.SkipWhile(t => t != a).Skip(1))
            {
                Choose(a, b);
                var (head, can, _) = ActionsNow();
                var both = can.Where(l => !l.StartsWith("Only ", StringComparison.Ordinal)).ToArray();
                Assert.Contains(", ", head);
                Assert.Contains("Copy", both);
                Assert.Contains("Delete", both);
                Assert.Equal(2, can.Length - both.Length);
                // What cannot be done now with one of them alone may be possible with both: a trade without devices has nothing to download.
                Assert.Empty(both.Except(one[a].Can).Except(one[a].Cannot));
                Assert.Empty(both.Except(one[b].Can).Except(one[b].Cannot));
                Assert.Empty(one[a].Can.Intersect(one[b].Can).Except(both).Except(alone));
            }
    });

    [Fact]
    public void Quick_does_it_with_the_chosen_things_or_with_a_part_of_them() => With(() =>
    {
        var m = Open();
        Choose("1.1.1", "1.1.2", "0/0/1");
        Press(32, true);
        // Copy, Delete, and then the two kinds.
        Press(DownKey); Press(DownKey);
        Assert.Equal("Only the 2 devices", ChosenOf(QuickNow));
        CaptureDemo(_frame, "quick-mixed");
        Press(EnterKey);
        Assert.Equal(["*Download", "Put into Room…", "Copy", "Delete", "Properties"], LinesOf(QuickNow).Take(5));
        Press(DownKey);
        Press(EnterKey);
        Assert.Contains("Put the 2 devices into", Text);
        Press(EscapeKey); Press(EscapeKey); Press(EscapeKey);
        Assert.False(QuickNow.IsOpen);
        // What is typed finds for a mixed choice what is only for a part of it, and says so.
        Press(32, true);
        Type("replace dev");
        Assert.Equal(("Replace Device…", "only the 2 devices"), (ChosenOf(QuickNow), QuickNow.Chosen!.Line!.Details));
        Press(A, true);
        Type("delete");
        Assert.Equal(("Delete", "2 devices, 1 group address"), (ChosenOf(QuickNow), QuickNow.Chosen!.Line!.Details));
        Answer(true, () => Press(EnterKey));
        Settle();
        Assert.Empty(m.Project.DefaultInstallation.AllDevices.Of<Device>());
        Assert.Equal(2, m.Project.DefaultInstallation.AllGroupAddresses.Count);
        _window.UndoItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Settle();
        Assert.Equal(2, m.Project.DefaultInstallation.AllDevices.Count);
        // Of the devices of a line the table shows which one is meant, and the next one is chosen when it is gone.
        Select("1.1  ");
        Click(Below(_window.Table).OfType<DataGridRow>().First());
        Settle();
        Press(32, true);
        Type("del");
        Press(EnterKey);
        Settle();
        Assert.Equal("1.1.2", Assert.Single(m.Project.DefaultInstallation.AllDevices.Of<Device>()).IndividualAddressString);
        Assert.Equal("1.1.2", Assert.IsType<Device>(Assert.Single(_window.Selection)).IndividualAddressString);
    });

    [Fact]
    public void Quick_copies_addresses_as_text() => With(() =>
    {
        Open();
        void Copies(string text, params string[] chosen)
        {
            Choose(chosen);
            Press(32, true);
            Type("copy addr");
            Assert.Equal("Copy Address", ChosenOf(QuickNow));
            Press(EnterKey);
            Settle();
            Assert.Equal(text, Clipboard.GetText());
        }
        Copies("1.1.2", "1.1.2");
        Copies("1.1", "1.1  ");
        Copies($"1.1.1{Environment.NewLine}0/0/1", "1.1.1", "0/0/1");
        // What was only found has it too.
        Press(32, true);
        Type("0/0/2");
        Press(RightKey);
        Type("copy addr");
        Press(EnterKey);
        Settle();
        Assert.Equal("0/0/2", Clipboard.GetText());
        // A room has none.
        Choose("Kitchen");
        Press(32, true);
        Type("copy addr");
        Assert.Equal(("Copy Address", "Choose a line first"), (ChosenOf(QuickNow), QuickNow.Chosen!.Line!.Off));
    });

    [Fact]
    public void Quick_finds_each_entry_of_the_menus_once() => With(() =>
    {
        Open();
        Select("1.1.1");
        // The menus that are made when they are opened are there after this.
        Press(32, true); Press(EscapeKey);
        // These only open a panel, and the panel has a line.
        var others = new Dictionary<string, string>
        {
            ["Bus"] = "Diagnostics", ["Monitor"] = "Diagnostics", ["Find in project"] = "Project Search", ["Device from the catalog…"] = "Add device…", ["Columns"] = "Table Columns", ["Who is here, and what was done"] = "Session",
            ["Area…"] = "Add area…", ["Line…"] = "Add line…", ["Segment…"] = "Add segment…", ["Main group…"] = "Add main group…", ["Middle group…"] = "Add middle group…", ["Group addresses…"] = "Add group addresses…",
            ["Part of a building…"] = "Add part of a building…", ["Function…"] = "Add function…", ["Trade…"] = "Add trade…",
        };
        IEnumerable<string> Entries(MenuItem menu) => menu == _window.ColumnsMenu ? ["Columns"]
            : menu.Items.OfType<MenuItem>().SelectMany(i => i.Items.Count > 0 || i == _window.ColumnsMenu ? Entries(i) : [((string)i.Header).Replace("_", "", StringComparison.Ordinal)]);
        var all = _window.Bar.Items.OfType<MenuItem>().SelectMany(Entries).ToList();
        Assert.True(all.Count > 80, $"The menus have only {all.Count} entries.");
        Press(32, true);
        var wrong = new List<string>();
        foreach (var entry in all.Distinct())
        {
            var name = others.GetValueOrDefault(entry, entry);
            QuickNow.Field.Text = name.TrimEnd('…');
            QuickNow.Finish();
            // Some pages of the settings are called like the panel that they are for. The page where one types an address is called like
            // the command for the chosen devices, and that comes first.
            var found = QuickNow.Rows.Where(r => !r.IsHead && r.Line!.Name == name && r.Group!.Name != "Settings" && r.Line is not { Name: DiagnosticsView.DeviceInfo, Details: "Diagnostics" }).ToList();
            if (found.Count != 1 || QuickNow.Chosen != found[0]) wrong.Add($"{entry}: {found.Count} times, and the first is {QuickNow.Chosen?.Line?.Name}");
        }
        Assert.Empty(wrong);
        Press(EscapeKey);
    });

    [Fact]
    public void Quick_opens_and_closes_with_the_same_keys_and_keeps_all_others_to_itself() => With(() =>
    {
        var m = Open();
        Select("1.1  ");
        Click(Below(_window.Table).OfType<DataGridRow>().First());
        Settle();
        Assert.True(_window.Table.IsKeyboardFocusWithin);
        Press(32, true);
        Assert.True(QuickNow.IsOpen && QuickNow.Field.IsKeyboardFocused);
        Press(32, true);
        Assert.False(QuickNow.IsOpen);
        Assert.True(_window.Table.IsKeyboardFocusWithin);
        Click(_window.Quick);
        Assert.True(QuickNow.IsOpen);
        // None of these goes to the window: a device is chosen there, and there is a menu bar.
        Press(Delete);
        Press('X', true);
        Chord(0x75);
        Chord(AltKey);
        Chord('T', ControlKey);
        Settle();
        Assert.True(QuickNow.IsOpen && QuickNow.Field.IsKeyboardFocused);
        Assert.Equal((2, 1), (m.Project.DefaultInstallation.AllDevices.Count, _window.WorkCount));
        // Beside it one closes it, and the button does too.
        Click(_window.Quick);
        Assert.False(QuickNow.IsOpen);
        // Where no device is at hand, the keys that others know for it work as well.
        Select("Topology");
        Chord('P', ControlKey, ShiftKey);
        Assert.True(QuickNow.IsOpen);
        Chord('P', ControlKey, ShiftKey);
        Assert.False(QuickNow.IsOpen);
        // Another project has other things, so it closes when one goes there.
        Press(32, true);
        Assert.True(_frame.Open(ExampleFile("Garage")));
        Settle();
        Assert.False(QuickNow.IsOpen);
    });

    [Fact]
    public void Quick_gives_the_keyboard_back_also_after_a_dialog() => With(() =>
    {
        Open();
        Select("1.1.1");
        void Put()
        {
            Press(32, true);
            Type("templates");
            Assert.Equal("Add to Device Templates…", ChosenOf(QuickNow));
            InWindow<FormWindow>(() => Press(EnterKey), w => w.Close());
        }
        // Nothing in the window had the keyboard, and the keys work again afterwards.
        Assert.Equal(_frame, Keyboard.FocusedElement);
        Put();
        Assert.Equal(_frame, Keyboard.FocusedElement);
        Put();
        // Or something had it.
        _window.Tree.Focus();
        Settle();
        var before = Keyboard.FocusedElement;
        Assert.IsType<TreeViewItem>(before);
        Put();
        Assert.Equal(before, Keyboard.FocusedElement);
        // The window knows too who had it last, and not the field that is gone.
        Press(32, true);
        Press(EscapeKey);
        Assert.Equal(before, FocusManager.GetFocusedElement(_frame));
    });

    [Fact]
    public void Quick_opens_in_the_window_of_a_panel() => With(() =>
    {
        Open();
        var panel = _window.OpenPanel("Topology", Dock.Top);
        _window.FloatOrDock(panel);
        Settle();
        var window = panel.Floating!;
        window.Activate();
        Settle();
        Press(32, true);
        Assert.False(QuickNow.IsOpen);
        Assert.True(panel.Quick!.IsOpen && panel.Quick.Field.IsKeyboardFocused);
        CaptureDemo(window, "quick-window");
        Type("whole tree");
        Assert.Equal("Whole Project Tree", ChosenOf(panel.Quick));
        Press(EscapeKey);
        Assert.False(panel.Quick.IsOpen);
        // Back in the main window the panel is as it was, and has none of its own any more.
        _window.FloatOrDock(panel);
        Settle();
        Assert.Null(panel.Quick);
        Press(32, true);
        Assert.True(QuickNow.IsOpen);
    });

    [Fact]
    public void Quick_shows_what_was_used_last() => With(() =>
    {
        Open();
        Select("1.1.1");
        void Take(string text, string name)
        {
            Press(32, true);
            Type(text);
            Assert.Equal(name, ChosenOf(QuickNow));
            Press(EnterKey);
            Settle();
        }
        string[] Last()
        {
            Press(32, true);
            var last = Under("Used last", LinesOf(QuickNow));
            Press(EscapeKey);
            return last;
        }
        Assert.Empty(Last());
        Take("mess", "Messages");
        Take("copy", "Copy");
        Take("group ed", "Group Editor");
        Select("1.1.1");
        // What the first group has is not told twice.
        Assert.Equal(["Group Editor", "Messages"], Last());
        Select("Trades");
        Assert.Equal(["Group Editor", "Messages"], Last());
        Take("mess", "Messages");
        Assert.Equal(["Messages", "Group Editor"], Last());
        // It is still known when the program is started again, and a file that is broken takes nothing with it.
        var file = Path.Combine(_folder, "settings", "quick.json");
        Assert.Equal("panel:Messages", new Habits(file).Last.First());
        File.WriteAllText(file, "no json");
        Assert.Empty(new Habits(file).Last);
        Assert.Equal(["Messages", "Group Editor"], Last());
        Take("group ed", "Group Editor");
        Assert.Equal("panel:Group Editor", new Habits(file).Last.First());
        // The page of the settings is called like a panel, so it says what it is.
        InWindow<SettingsWindow>(() =>
        {
            Press(32, true);
            Type("remembered");
            Press(EnterKey);
        }, w => w.Close());
        Press(32, true);
        Assert.Equal(("Passwords", "Settings"), QuickNow.Rows.Where(r => !r.IsHead).Select(r => (r.Line!.Name, r.Line.Details)).First(l => l.Name == "Passwords"));
    });

    [Fact]
    public void Quick_tries_a_theme_on_and_puts_it_back() => With(() =>
    {
        Open();
        Wear("workbench");
        var before = Theme.Skin.Id;
        try
        {
            Press(32, true);
            Type("theme");
            Press(EnterKey);
            Assert.Equal("Workbench", ChosenOf(QuickNow));
            // Nothing happens before one goes on.
            Settle(300);
            Assert.Equal(before, Theme.Skin.Id);
            Press(DownKey); Press(DownKey);
            Settle(300);
            Assert.Equal(("pearl", "workbench"), (Theme.Skin.Id, Preferences.Current.Theme));
            CaptureDemo(_frame, "quick-theme");
            Press(EscapeKey);
            Assert.Equal(before, Theme.Skin.Id);
            Assert.True(QuickNow.IsOpen);
            // Enter keeps it, and it is there after the next start too.
            Press(EnterKey);
            Type("ridge");
            Press(EnterKey);
            Settle();
            Assert.False(QuickNow.IsOpen);
            Assert.Equal(("ridge", "ridge"), (Theme.Skin.Id, Preferences.Current.Theme));
            Press(32, true);
            Type("theme");
            Press(EnterKey);
            Assert.Equal("Ridge", ChosenOf(QuickNow));
            Press(DownKey);
            Settle(300);
            // The same when it is closed at once.
            Press(32, true);
            Assert.Equal("ridge", Theme.Skin.Id);
        }
        finally { Wear(""); }
    });

    [Fact]
    public void Quick_without_a_project_has_the_projects() => With(() =>
    {
        Press(32, true);
        Assert.Equal(["To begin with:", "*New project…", "Open project…", "Attach to a session…"], LinesOf(QuickNow));
        // What needs a project comes only when nothing else fits better, and says what it needs.
        Type("new");
        Assert.Equal("New project…", ChosenOf(QuickNow));
        Press(A, true);
        Type("split");
        Assert.Equal(("Split Project…", "Open a project first"), (ChosenOf(QuickNow), QuickNow.Chosen!.Line!.Off));
        Press(EscapeKey);
        var file = Save("Example.knxproj");
        Assert.True(_window.Open(file));
        Assert.True(_window.CloseProject());
        Settle();
        Press(32, true);
        Assert.Equal(["Projects:", "*Example"], LinesOf(QuickNow).Take(2));
        CaptureDemo(_frame, "quick-start");
        Press(EnterKey);
        Settle();
        Assert.Equal(file, _window.Model!.File.Path);
        // An open project is a view now, and the one that one is in needs no line.
        Press(32, true);
        Type("example");
        Assert.DoesNotContain("Example", LinesOf(QuickNow));
        Press(EscapeKey);
        Assert.True(_window.CloseProject());
        File.Delete(file);
        Press(32, true);
        QuickNow.Finish();
        // Enter is for the first that can be done.
        Assert.Equal(("Example", "The file is not there any more"), (QuickNow.Rows[1].Line!.Name, QuickNow.Rows[1].Line!.Off));
        Assert.Equal("New project…", ChosenOf(QuickNow));
    });

    [Fact]
    public void Quick_goes_to_views_panels_and_settings() => With(() =>
    {
        Open();
        Select("1.1  ");
        void Take(string text, string name)
        {
            Press(32, true);
            Type(text);
            Assert.Equal(name, ChosenOf(QuickNow));
            Press(EnterKey);
            Settle();
        }
        Take("catal", "Catalog");
        Assert.Contains(_window.WorkPanels, p => p.Kind == "Catalog");
        Take("new view", "New View");
        Assert.Equal(2, _window.WorkCount);
        Press(32, true);
        Type("catalog");
        // The view that has the catalog is found by it.
        var view = Under("Open views", LinesOf(QuickNow));
        Assert.Single(view);
        Press(EscapeKey);
        InWindow<SettingsWindow>(() => Take("shortcuts", "Shortcuts"), w =>
        {
            Assert.Equal("Shortcuts", Below((ListBoxItem)w.Sections.SelectedItem).OfType<TextBlock>().First().Text);
            w.Close();
        });
        // Without a connection a download asks for one.
        Select("1.1  ");
        Press(32, true);
        Type("download");
        Assert.Equal(("Download", "2 devices, asks for the bus first"), (ChosenOf(QuickNow), QuickNow.Chosen!.Line!.Details));
        Press(EnterKey);
        Assert.Contains("Connect to", Text);
        Press(EscapeKey); Press(EscapeKey);
        // Where nothing fits, one can look elsewhere with the same words.
        Press(32, true);
        Type("zzz");
        Assert.Equal("Look for “zzz” in the whole project", ChosenOf(QuickNow));
        Press(EnterKey);
        Settle();
        Assert.Equal("zzz", _window.WorkPanels.Single(p => p.Search != null).Search!.Query.Text);
        Press(32, true);
        Type("zzz");
        Press(DownKey);
        Press(EnterKey);
        Settle();
        Assert.Equal("zzz", _window.WorkPanels.Single(p => p.Catalog != null).Catalog!.Search.Text);
    });

    [Fact]
    public void Quick_turns_columns_on_and_off() => With(() =>
    {
        Open();
        Select("1.1  ");
        Press(32, true);
        Type("columns");
        Press(EnterKey);
        var before = LinesOf(QuickNow);
        Type("product");
        var line = ChosenOf(QuickNow);
        var isShown = QuickNow.Chosen!.Line!.Note == "shown";
        Press(EnterKey, true);
        Assert.True(QuickNow.IsOpen);
        Assert.Equal((line, !isShown), (ChosenOf(QuickNow), QuickNow.Chosen!.Line!.Note == "shown"));
        Assert.NotEmpty(before);
    });
}
