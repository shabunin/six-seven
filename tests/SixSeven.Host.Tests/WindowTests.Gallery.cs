using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host.Tests;

// All windows and pages one after the other, to look at them in one go: as pictures, or for what can be measured in them.
public sealed partial class WindowTests
{
    private static readonly string[] AllPanels = ["Topology", "Group Addresses", "Buildings", "Trades", "Catalog", "Project Search", "Diagnostics", "Group Editor", "Line Scan", "Group Values", "Pending Operations", "Project Tracing", "Messages"];

    /// <summary>Goes through the main window, its pages, its panels and its menus.</summary>
    private void WalkMain(Action<Visual, string> seen)
    {
        seen(_frame, "start");
        Open("0001-10-ABCD");
        seen(_frame, "project");
        Select("1.1  ");
        seen(_frame, "devices");
        // A chosen row, in the table that has the keyboard and in the tree. In the middle of a row a press can move a wide table to the side.
        void Choose() => Click(Below(Below(_window.Table).OfType<DataGridRow>().First()).OfType<DataGridCell>().ElementAt(1));
        Choose();
        Settle();
        seen(_frame, "devices-chosen");
        Select("1.1.2");
        seen(_frame, "objects");
        Choose();
        Settle();
        seen(_frame, "objects-chosen");
        var inTree = Below(_window.Tree).OfType<TreeViewItem>().Single(t => t.IsSelected);
        ClickAt(inTree.PointToScreen(new Point(90, 8)));
        Settle();
        seen(_frame, "tree-chosen");
        _window.Pages.SelectedItem = _window.ParametersPage;
        Settle();
        seen(_frame, "parameters");
        _window.Pages.SelectedItem = _window.TablePage;
        Select("0/0 ");
        seen(_frame, "groups");
        _window.ShowCatalog(_window, new());
        Settle();
        seen(_frame, "catalog");
        _window.FindRows.Text = "";
        Press('F', true);
        Settle();
        Chord('F', ControlKey, ShiftKey);
        Type("Two");
        Settle(300);
        seen(_frame, "search");
        _window.ResetPanels();
        Settle();
        Click(_window.MenuButton);
        Settle();
        seen(_frame, "menu-bar");
        var file = _window.Bar.Items.OfType<MenuItem>().First();
        file.IsSubmenuOpen = true;
        Settle(300);
        seen((Visual)PresentationSource.FromVisual(Below(PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).First(r => r is not Window && r is UIElement { IsVisible: true })).OfType<MenuItem>().First())!.RootVisual, "menu");
        file.IsSubmenuOpen = false;
        Click(_window.MenuButton);
        _window.Pages.SelectedItem = _window.TablePage;
        Select("1.1  ");
        var row = Below(_window.Table).OfType<DataGridRow>().First();
        Click(Below(row).OfType<DataGridCell>().First(), button: 1);
        Settle(300);
        seen(_window.Table.ContextMenu, "context-menu");
        _window.Table.ContextMenu.IsOpen = false;
        Settle();
        foreach (var kind in AllPanels)
        {
            var panel = _window.OpenPanel(kind, Dock.Top);
            Settle();
            seen(_frame, $"panel-{kind.ToLowerInvariant().Replace(' ', '-')}");
            _window.RemovePanel(panel);
        }
        _window.AddPanelTab("Topology", _window.AddPanelTab("Diagnostics"));
        Settle();
        seen(_frame, "panel-tabs");
        var floating = _window.OpenPanel("Group Addresses", Dock.Top);
        _window.FloatOrDock(floating);
        Settle();
        seen(floating.Floating!, "panel-window");
        // What comes up from a heading has the usual colours, and not those of the heading.
        ClickAt(Handle(floating), button: 1);
        Settle(300);
        seen(Roots().First(r => Below(r).Any(e => e is ContextMenu)), "panel-window-menu");
        Press(27);
        Point(floating.Floating!, Place(HeadButton(floating, "Close panel")));
        Until(() => IsTipOpen);
        seen(Roots().First(r => Below(r).Any(e => e is ToolTip { IsOpen: true })), "panel-window-tip");
        _window.ResetPanels();
        Settle();
        Click(_window.BrandButton);
        Settle();
        seen(_frame, "overview");
        Click(_window.BrandButton);
        Settle();
    }

    /// <summary>Goes through the windows that open for a while.</summary>
    private void WalkDialogs(Action<Visual, string> seen)
    {
        Open();
        InWindow<SettingsWindow>(() => Click(_window.SettingsQuick), w =>
        {
            for (var i = 0; i < w.Sections.Items.Count; i++)
            {
                w.Sections.SelectedIndex = i;
                Settle();
                seen(w, $"settings-{i}");
            }
        });
        InWindow<AboutWindow>(() => Menu("Help", "About…"), w => seen(w, "about"));
        InWindow<ConnectWindow>(() => Menu("Bus", "Connect…"), w => seen(w, "connect"));
        Click(_window.Quick);
        Type("group");
        Settle();
        seen(_frame, "quick");
        Press(EscapeKey);
        Select("1.1  ");
        InWindow<FormWindow>(() => { Click(_window.AddList); Settle(300); Click("Part of a building…"); }, w => seen(w, "form"));
        Select("1.1.2");
        Click(Below(_window.Table).OfType<DataGridRow>().First());
        Press('L', true);
        Settle();
        seen(_frame, "link");
        Press(EscapeKey);
        Select("1.1.1");
        Select("1.1.2");
        InWindow<ReplaceWindow>(() => { StepTo("Replace Device…"); Now("1.1.1"); Press(EnterKey); }, w => seen(w, "replace"));
        var page = Path.Combine(_folder, "help.chm");
        File.WriteAllBytes(page, HelpTests.Sample());
        InWindow<Help.HelpWindow>(() => Help.HelpWindow.Open(page, "Help", _frame), w => seen(w, "help"));
        InWindow<SheetsWindow>(() => new SheetsWindow(_frame, "Report", size =>
        {
            var sheets = new Sheets(size);
            sheets.Head("Devices", 0);
            sheets.Table([1, 3], ["Address", "Name"], [["1.1.1", "Two channels"]]);
            return sheets.Document;
        }).ShowDialog(), w => { Settle(300); seen(w, "sheets"); });

        // Those that a system has itself elsewhere. Here they are our own, so they have to look like the others.
        void OfSystem(Action open, string name)
        {
            var before = Application.Current.Windows.Cast<Window>().ToHashSet();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.SystemIdle, () =>
            {
                var w = Application.Current.Windows.Cast<Window>().Single(w => !before.Contains(w));
                try { seen(w, name); }
                finally { Press(27); }
            });
            open();
            Settle();
        }
        OfSystem(() => Portable.Windows.Host.AskAbove!(null, "Save the changes to “Sample”?", "WorkBench", (int)MessageBoxButton.YesNoCancel | (int)MessageBoxImage.Question), "message");
        OfSystem(() => new PrintDialog { UserPageRangeEnabled = true }.ShowDialog(), "print");
        OfSystem(() => Portable.Windows.Host.PickAbove!(null, new("Open", Start: _folder, Filters: [("Projects (*.knxproj)", ["*.knxproj"]), ("All files", ["*.*"])])), "files");
    }

    [Fact]
    public void Gallery_of_the_main_window() => With(() => WalkMain(Keep), 180);

    [Fact]
    public void Gallery_of_the_dialogs() => With(() => WalkDialogs(Keep), 120);

    [Fact]
    public void Gallery_of_scripts() => WithScripts((panel, editor) =>
    {
        Write(editor, "/**\n * @name Rooms\n * Makes rooms.\n * @param {number} floors=2 - How many\n */\nlet sum = 0;\nfor (const n of [1, 2, 3]) {\n  sum += n; // add\n  log(`n is ${n}`);\n}\nproject.addGroup(\"9\", \"Nine\");\n");
        Settle(500);
        Keep(_frame, "scripts");
        Press(F5Key);
        Settle(300);
        Keep(_frame, "scripts-tried");
        _window.FloatOrDock(panel);
        Settle();
        Keep(panel.Floating!, "scripts-window");
        editor.Focus();
        Press('F', true);
        Settle(300);
        Keep(panel.Floating!, "scripts-find");
    });

    private static void Keep(Visual what, string name)
    {
        if (what is Window w) CaptureDemo(w, "g-" + name);
        else if (Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS") is { Length: > 0 } dir && Picture(what) is { } picture)
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(dir).FullName, $"g-{name}.png"), picture);
    }
}
