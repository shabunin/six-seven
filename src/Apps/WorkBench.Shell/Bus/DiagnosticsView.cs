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


    private readonly Dictionary<string, ToolButton> _entries = [];
    private readonly Dictionary<string, FrameworkElement> _pages = [];
    private readonly Border _place = new();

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
        Heading("Individual Addresses", 6);
        foreach (var page in new[] { Programming, Check, Scan }) Entry(page, 12);

        var side = new Relief { Ground = Palette.Side, Rim = Palette.ListEdge, IsSunken = true, Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } };
        side.SetResourceReference(Relief.BorderThicknessProperty, Palette.Prefix + "WellEdges");
        var all = new Grid { ColumnDefinitions = { new() { MinWidth = 60 }, new() { Width = GridLength.Auto }, new() { MinWidth = 200 } } };
        SizeExtension.Set(all.ColumnDefinitions[0], ColumnDefinition.WidthProperty, 172);
        foreach (var part in new FrameworkElement[] { side, new Splitter(), _place }) { Grid.SetColumn(part, all.Children.Count); all.Children.Add(part); }
        Children.Add(all);
        foreach (var page in new[] { GroupMonitor, BusMonitor, Activity }) _pages[page] = Monitor;
        Show(GroupMonitor);
    }

    internal BusView Monitor { get; } = new();
    internal LiveDiagnostics? Live => _pages.GetValueOrDefault(Values) as LiveDiagnostics;
    internal CommissioningCenter? Scanner => _pages.GetValueOrDefault(Scan) as CommissioningCenter;
    internal string Page { get; private set; } = "";
    /// <summary>The page with answers that is seen, null for another one.</summary>
    internal DiagnosticPage? Answers => _place.Child as DiagnosticPage;

    // ------------------------------------------------------------ what the window does for it

    internal Func<BusLink?> Link { get; set; } = () => null;
    internal Func<ushort, bool, DeviceReading> ReadDevice { get; set; } = (_, _) => throw new NotSupportedException();
    /// <summary>Watches for devices in programming mode. The number tells how many couplers the question goes through.</summary>
    internal Func<byte, BusWork> WatchProgramming { get; set; } = _ => throw new NotSupportedException();
    internal Func<ushort, Lamp, BusWork> CheckDevice { get; set; } = (_, _) => throw new NotSupportedException();
    /// <summary>The device that the user is likely to ask about.</summary>
    internal Func<ushort?> Suggested { get; set; } = () => null;
    /// <summary>Makes the pages that are tools of their own; null while there is no project for them.</summary>
    internal Func<LiveDiagnostics?> MakeValues { get; set; } = () => null;
    internal Func<CommissioningCenter?> MakeScanner { get; set; } = () => null;
    internal Action<LiveDiagnostics>? Leave { get; set; }
    /// <summary>Told when another page is seen.</summary>
    internal Action? Changed { get; set; }

    // ------------------------------------------------------------ the pages

    internal bool Has(string? page) => page != null && _entries.ContainsKey(page);

    internal void Show(string page)
    {
        if (!_pages.TryGetValue(page, out var content))
        {
            content = Make(page);
            // Without a project it is asked for again the next time.
            if (content is not TextBlock) _pages[page] = content;
        }
        Page = page;
        if (content == Monitor) Monitor.Mode = page switch { BusMonitor => MonitorMode.Bus, Activity => MonitorMode.Own, _ => MonitorMode.Groups };
        if (_place.Child != content) _place.Child = content;
        foreach (var (name, b) in _entries) b.IsOn = name == page;
        if (content is DiagnosticPage { Tag: TextBox { Text.Length: 0 } box } && Suggested() is { } device) box.Text = KnxAddress.Individual(device);
        Changed?.Invoke();
    }

    private FrameworkElement Make(string page) => page switch
    {
        Values => MakeValues() ?? NoProject(),
        Scan => MakeScanner() ?? NoProject(),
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
        var p = new DiagnosticPage("Device Info", "", ("Property", 1), ("Value", 2.4)) { Link = () => Link() };
        TextBox box = null!;
        CheckBox groups = null!;
        BusWork Work()
        {
            var read = ReadDevice(Device(box), groups.IsChecked == true);
            return async (to, link, cancel) =>
            {
                var answer = await read(link, new Told(to.Tell), cancel);
                foreach (var (name, value) in answer.Parts.SelectMany(p => p.Lines)) to.Add(name, value);
                return answer.Groups;
            };
        }
        box = AddressBox(p, () => p.Start(Work));
        groups = p.Ask("", new CheckBox { Content = "With its group addresses", IsChecked = true });
        p.Offer("Read", Icons.Info, Work);
        p.OfferStop();
        return p;
    }

    private DiagnosticPage MakeProgramming()
    {
        var p = new DiagnosticPage("Programming Mode", "Shows the devices whose programming button is pressed, until it is stopped.", ("Address", .6), ("In the project", 1.6), ("Seen", .7)) { Link = () => Link() };
        var where = p.Ask("Look in:", new ComboBox { MinWidth = Looks.Grow(190), ItemsSource = new[] { "The whole installation", "The line of the interface" }, SelectedIndex = 0 });
        p.Offer("Start", Icons.Play, () => WatchProgramming(where.SelectedIndex == 1 ? (byte)0 : (byte)6));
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
        foreach (var p in _pages.Values.OfType<DiagnosticPage>()) { p.Cancel(); p.Lines.Clear(); }
        Monitor.StopSending();
        if (Live is { } live) { Leave?.Invoke(live); live.Clear(); }
        Scanner?.Clear();
        _pages.Remove(Values);
        _pages.Remove(Scan);
        if (Page is Values or Scan) Show(GroupMonitor);
    }

    /// <summary>Is not needed any more.</summary>
    internal void Close() { Clear(); Monitor.Station = null; }
}
