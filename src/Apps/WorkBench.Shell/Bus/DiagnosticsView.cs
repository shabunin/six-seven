using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>What the lamp of a device is to do, so that it can be found in the house.</summary>
internal enum Lamp { AsItIs, Flash, On, Off }

/// <summary>All that is there to watch the bus and to look for what is wrong: a list on the left, and beside it the page that is chosen.</summary>
public sealed class DiagnosticsView : DockPanel
{
    internal const string GroupMonitor = "Group Monitor", BusMonitor = "Bus Monitor", Activity = "Bus Activity", Values = "Group Values",
        DeviceInfo = "Device Info", Programming = "Programming Mode", Check = "Address Check", Scan = "Line Scan";

    private readonly Dictionary<MonitorMode, BusView> _monitors = [];
    private Monitors? _recorded;
    /// <summary>The monitor that was seen last.</summary>
    internal MonitorMode LastSeen { get; private set; }
    private readonly Dictionary<string, ToolButton> _entries = [];
    private readonly Dictionary<string, FrameworkElement> _pages = [];
    private readonly Border _place = new();
    // What devices have told of themselves. Each has an entry below that of the page where they were asked.
    private readonly List<(ushort Address, ToolButton Entry, SheetsPage Page)> _told = [];
    private readonly StackPanel _toldList = new();

    public DiagnosticsView()
    {
        this.Ground = Palette.FormPage;
        var list = new StackPanel();
        void Heading(string text, double indent = 0)
        {
            list.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Ink = indent > 0 ? Palette.Dim : Palette.Text, Padding = new(8 + indent, indent > 0 ? 5 : 8, 3, 5) });
        }
        void Entry(string page, double indent = 0)
        {
            var b = new ToolButton { Content = page, Look = Looks.Key("ListButton"), Padding = new(14 + indent, 4, 3, 4) };
            b.Click += (_, _) => Show(page);
            _entries[page] = b;
            list.Children.Add(b);
        }
        Heading("Monitor");
        foreach (var page in new[] { GroupMonitor, BusMonitor, Activity, Values }) Entry(page);
        Heading("Diagnostics");
        Entry(DeviceInfo);
        list.Children.Add(_toldList);
        Heading("Individual Addresses", 6);
        foreach (var page in new[] { Programming, Check, Scan }) Entry(page, 12);

        var side = new Relief { Ground = Palette.Side, Rim = Palette.ListEdge, IsSunken = true, Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } };
        side.SetResourceReference(Relief.BorderThicknessProperty, Palette.Prefix + "WellEdges");
        var all = new Grid { ColumnDefinitions = { new() { MinWidth = 60 }, new() { Width = GridLength.Auto }, new() { MinWidth = 200 } } };
        SizeExtension.Set(all.ColumnDefinitions[0], ColumnDefinition.WidthProperty, 172);
        foreach (var part in new FrameworkElement[] { side, new Splitter(), _place }) { Grid.SetColumn(part, all.Children.Count); all.Children.Add(part); }
        Children.Add(all);
    }

    /// <summary>What the pages of the monitors show. It is there before any page is seen.</summary>
    internal Monitors Monitors
    {
        get => _recorded!;
        set
        {
            if (_recorded == value) return;
            LeaveMonitors();
            _monitors.Clear();
            (_recorded = value).Changed += ShowRunning;
            ShowRunning();
            if (Page.Length == 0) Show(GroupMonitor); else if (ModeOf(Page) != null) Show(Page);
        }
    }

    private void LeaveMonitors()
    {
        if (_recorded != null) _recorded.Changed -= ShowRunning;
        foreach (var m in _monitors.Values) m.Close();
    }

    private static MonitorMode? ModeOf(string page) => page switch { GroupMonitor => MonitorMode.Groups, BusMonitor => MonitorMode.Bus, Activity => MonitorMode.Own, _ => null };

    private BusView MonitorFor(MonitorMode mode)
    {
        if (_monitors.TryGetValue(mode, out var view)) return view;
        Equip(view = _monitors[mode] = new(Monitors[mode], Monitors));
        return view;
    }

    /// <summary>The page of the monitor that is seen, or was seen last.</summary>
    internal BusView Monitor => MonitorFor(LastSeen);
    /// <summary>The page of a monitor is seen.</summary>
    internal bool IsMonitor => ModeOf(Page) != null;

    /// <summary>Marks the monitors that record now, and the pages that are at work. One sees it from any page.</summary>
    private void ShowRunning()
    {
        foreach (var (page, entry) in _entries)
            entry.Sign = ModeOf(page) is { } mode ? Monitors[mode].IsRunning ? Icons.Play : null : _pages.GetValueOrDefault(page) is IWorkingPage { IsBusy: true } ? Icons.Refresh : null;
    }
    internal LiveDiagnostics? Live => _pages.GetValueOrDefault(Values) as LiveDiagnostics;
    internal CommissioningCenter? Scanner => _pages.GetValueOrDefault(Scan) as CommissioningCenter;
    internal string Page { get; private set; } = "";
    /// <summary>The page with answers that is seen, null for another one.</summary>
    internal DiagnosticPage? Answers => _place.Child as DiagnosticPage;
    /// <summary>What a device has told of itself, when that is seen.</summary>
    internal SheetsPage? Told => _place.Child as SheetsPage;
    internal IReadOnlyList<SheetsPage> AllTold => [.. _told.Select(t => t.Page)];

    // ------------------------------------------------------------ what the window does for it

    /// <summary>Gives the page of a monitor what it needs. It is made when somebody wants to see it.</summary>
    internal Action<BusView> Equip { get; set; } = _ => { };
    internal Func<BusLink?> Link { get; set; } = () => null;
    internal Func<ushort, bool, DeviceReading> ReadDevice { get; set; } = (_, _) => throw new NotSupportedException();
    /// <summary>Watches for devices in programming mode: in the whole installation, or only as far as the line with this address.</summary>
    internal Func<ushort?, BusWork> WatchProgramming { get; set; } = _ => throw new NotSupportedException();
    /// <summary>The lines of the project.</summary>
    internal Func<IReadOnlyList<LineChoice>> Lines { get; set; } = () => [];
    internal Func<ushort, Lamp, BusWork> CheckDevice { get; set; } = (_, _) => throw new NotSupportedException();
    /// <summary>The device that the user is likely to ask about.</summary>
    internal Func<ushort?> Suggested { get; set; } = () => null;
    /// <summary>Makes the pages that are tools of their own; null while there is no project for one that needs it.</summary>
    internal Func<LiveDiagnostics?> MakeValues { get; set; } = () => null;
    internal Func<CommissioningCenter> MakeScanner { get; set; } = () => throw new NotSupportedException();
    internal Action<LiveDiagnostics>? Leave { get; set; }
    /// <summary>Told when another page is seen.</summary>
    internal Action? Changed { get; set; }

    // ------------------------------------------------------------ the pages

    internal bool Has(string? page) => page != null && _entries.ContainsKey(page);

    /// <summary>The page that needs the bus just now, null when none does.</summary>
    internal string? Busy => _pages.FirstOrDefault(p => p.Value is IWorkingPage { IsBusy: true }).Key
        ?? (_monitors.Values.Any(m => m.IsSending) ? GroupMonitor : null);

    internal void Show(string page)
    {
        FrameworkElement? content;
        if (ModeOf(page) is { } mode) content = MonitorFor(LastSeen = mode);
        else if (!_pages.TryGetValue(page, out content))
        {
            content = Make(page);
            // Without a project it is asked for again the next time.
            if (content is not TextBlock) _pages[page] = content;
            if (content is IWorkingPage p) p.WorkChanged = ShowRunning;
        }
        (content as DiagnosticPage)?.Refresh();
        Page = page;
        See(content, _entries[page]);
        if (content is DiagnosticPage { Tag: TextBox { Text.Length: 0 } box } && Suggested() is { } device) box.Text = KnxAddress.Individual(device);
        Changed?.Invoke();
    }

    /// <summary>Shows a page, and has it begin what it is for.</summary>
    internal void Begin(string page)
    {
        Show(page);
        Answers?.Begin();
    }

    private void See(FrameworkElement content, ToolButton entry)
    {
        if (_place.Child != content) _place.Child = content;
        foreach (var b in _entries.Values.Concat(_told.Select(t => t.Entry))) b.IsOn = b == entry;
    }

    private FrameworkElement Make(string page) => page switch
    {
        Values => MakeValues() ?? NoProject(),
        Scan => MakeScanner(),
        DeviceInfo => MakeDeviceInfo(),
        Programming => MakeProgramming(),
        _ => MakeCheck(),
    };

    private static FrameworkElement NoProject() => new TextBlock { Text = "Open a project first.", Margin = new Thickness(12) };

    private static ushort Device(TextBox box) => KnxAddress.TryIndividual(box.Text.Trim(), out var a) ? a : throw new ValueException(box.Text.Trim().Length == 0 ? "Type the address of a device first, like 1.1.5." : $"{box.Text.Trim()} is no address of a device, like 1.1.5.");

    private static TextBox AddressBox(DiagnosticPage p, Action run)
    {
        var box = p.Ask("Individual address:", new TextBox { MinWidth = Looks.Grow(90), Padding = new Thickness(2, 1, 2, 1) });
        box.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; run(); } };
        p.Tag = box;
        return box;
    }

    private DiagnosticPage MakeDeviceInfo()
    {
        var p = new DiagnosticPage("Device Info", "Asks a device what it is. What it tells is kept in the list on the left until the project is closed.") { Link = () => Link() };
        TextBox box = null!;
        CheckBox groups = null!;
        BusWork Work()
        {
            var read = ReadDevice(Device(box), groups.IsChecked == true);
            return async (to, link, cancel) =>
            {
                var answer = await read(link, new Told(to.Tell), cancel);
                await Dispatcher.InvokeAsync(() => { if (!cancel.IsCancellationRequested) Keep(answer); });
                return "";
            };
        }
        box = AddressBox(p, () => p.Start(Work));
        groups = p.Ask("", new CheckBox { Content = "With its group addresses", IsChecked = true });
        p.Offer("Read", Icons.Info, Work);
        p.OfferStop();
        return p;
    }

    /// <summary>Gives an answer an entry of its own. What the same device has told before is not needed any more.</summary>
    private void Keep(DeviceAnswer answer)
    {
        var page = new SheetsPage(answer.Title, answer.Document, () => { Forget(answer.Address); Show(DeviceInfo); });
        // The name of a device may have an underscore, and that is no key here.
        var b = new ToolButton { Content = new TextBlock { Text = answer.Device, TextTrimming = TextTrimming.CharacterEllipsis }, ToolTip = answer.Title, Look = Looks.Key("ListButton"), Padding = new(26, 4, 3, 4) };
        b.Click += (_, _) => SeeTold();
        var at = _told.FindIndex(t => t.Address == answer.Address);
        if (at < 0) at = _told.Count; else Forget(answer.Address);
        _told.Insert(at, (answer.Address, b, page));
        _toldList.Children.Insert(at, b);
        // Whoever has gone on to another page stays there.
        if (Page == DeviceInfo) SeeTold();

        void SeeTold()
        {
            Page = DeviceInfo;
            See(page, b);
            Changed?.Invoke();
        }
    }

    private void Forget(ushort device)
    {
        var at = _told.FindIndex(t => t.Address == device);
        _told.RemoveAt(at);
        _toldList.Children.RemoveAt(at);
    }

    private DiagnosticPage MakeProgramming()
    {
        var p = new DiagnosticPage("Programming Mode", "Shows the devices whose programming button is pressed, until it is stopped.", ("Address", .6), ("In the project", 1.6), ("Hops", .4), ("Seen", .7)) { Link = () => Link() };
        var where = p.Ask("Look in:", new ComboBox { MinWidth = Looks.Grow(190) });
        IReadOnlyList<LineChoice> lines = [];
        void Fill()
        {
            var was = where.SelectedItem;
            lines = Lines();
            where.ItemsSource = (string[])["The whole installation", "The line of the interface", .. lines.Select(l => $"Also in line {l.Title}")];
            where.SelectedItem = was;
            if (where.SelectedIndex < 0) where.SelectedIndex = 0;
        }
        (p.Refresh, p.Tag) = (Fill, where);
        where.DropDownOpened += (_, _) => Fill();
        p.Offer("Start", Icons.Play, () => WatchProgramming(where.SelectedIndex switch { 0 => null, 1 => Link()?.Address, var i => lines[i - 2].Address }));
        p.OfferStop();
        return p;
    }

    private DiagnosticPage MakeCheck()
    {
        var p = new DiagnosticPage("Address Check", "Asks whether there is a device at an address. Its programming lamp shows where in the house it is.", ("Time", .5), ("Address", .5), ("In the project", 1.4), ("Answer", 1.6)) { Link = () => Link() };
        TextBox box = null!;
        BusWork Work(Lamp lamp) => CheckDevice(Device(box), lamp);
        box = AddressBox(p, () => p.Start(() => Work(Lamp.AsItIs), keeps: true));
        p.Offer("Check", Icons.Check, () => Work(Lamp.AsItIs), keeps: true);
        p.Offer("Lamp: Flash", Icons.Highlight, () => Work(Lamp.Flash), keeps: true);
        p.Offer("On", null, () => Work(Lamp.On), keeps: true);
        p.Offer("Off", null, () => Work(Lamp.Off), keeps: true);
        p.OfferStop();
        return p;
    }

    // ------------------------------------------------------------ the project and the bus

    /// <summary>Lets go of the project: the tools for it are made again with the next one.</summary>
    internal void Clear()
    {
        foreach (var p in _pages.Values.OfType<DiagnosticPage>()) { p.Cancel(); p.Lines.Clear(); p.Refresh(); }
        if (Told != null) Show(DeviceInfo);
        _told.Clear();
        _toldList.Children.Clear();
        foreach (var m in _monitors.Values) m.StopSending();
        if (Live is { } live) { Leave?.Invoke(live); live.Clear(); }
        Scanner?.Clear();
        _pages.Remove(Values);
        _pages.Remove(Scan);
        if (Page is Values or Scan) Show(GroupMonitor);
        ShowRunning();
    }

    /// <summary>Is not needed any more. What the monitors record goes on.</summary>
    internal void Close() { Clear(); LeaveMonitors(); }
}
