using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Knx.Ets.Sdk.Project;
using Microsoft.Win32;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

internal sealed record CommissionRow(Device? Device, ushort? Number, string Name, string? Issue,
    string Expected, bool Checked, FoundDevice? Found, DeviceReport? Info, bool Local, bool ReadFailed)
{
    public string Address => Number is ushort a ? KnxAddress.Individual(a) : "—";
    public string Room => Device?.Building?.Name ?? "";
    public string Mask => Info?.Mask.ToString("X4") ?? Found?.Mask?.ToString("X4") ?? "";
    public string Fact(string name) => Info?.Facts.FirstOrDefault(f => f.Name == name)?.Value ?? "";
    public string Serial => Fact("Serial number");
    public string Manufacturer => Fact("Manufacturer");
    public string Application => Fact("Application program");
    public string Hops => Found?.Hops?.ToString() ?? "";
    /// <summary>A tick for one that has answered, and a cross for one of the project that has not.</summary>
    public string Sign => Responded ? "✓" : Result == "No response" ? "×" : "";
    public string Flags => Device == null ? "" : Device.ApplicationProgramLoaded && Device.ParametersLoaded &&
        Device.CommunicationPartLoaded ? "Loaded" : "Pending";
    /// <summary>Whether it has the serial number that the project has. Null while one of them is not known.</summary>
    private bool? HasSerial => Serial.Length > 0 && Device?.SerialNumber is { Length: 6 } expected && expected.Any(b => b != 0) ?
        Serial.Replace(":", "").Equals(Convert.ToHexString(expected), StringComparison.OrdinalIgnoreCase) : null;
    internal bool WrongSerial => HasSerial == false;
    private bool HasMask => Expected.Length > 0 && Mask == Expected;
    public string Result => Local ? "Local interface" : ReadFailed ? "Info read failed" : Issue ?? (Device == null ? "Outside project" :
        WrongSerial ? "Serial mismatch" : !Responded ? Checked ? "No response" : "Not checked" :
        Mask.Length == 0 ? Found?.Error ?? "Mask unavailable" : Expected.Length == 0 ? "Unknown target mask" :
        !HasMask ? "Mask mismatch" : HasSerial == true ? "Serial matched" : "Mask matched");
    internal bool Reviewable => Device != null && !Local && Issue == null && !WrongSerial && !ReadFailed && (Responded ? HasMask : !Checked);
    internal bool Responded => Found != null || Info != null;
    /// <summary>The same place in the table, whatever is known of it now.</summary>
    internal bool IsSame(CommissionRow other) => Device == other.Device && Number == other.Number;
}

/// <summary>A line of the project that can be looked through.</summary>
/// <param name="Address">That of the coupler above it.</param>
internal sealed record LineChoice(ushort Address, string Title)
{
    public string Range => TextOf(Address);
    /// <summary>The line that an address is in, as one writes it.</summary>
    internal static string TextOf(ushort address) => $"{address >> 12}.{address >> 8 & 15}";
    internal static LineChoice Of(Line l) { var a = (ushort)(l.Area.Address << 12 | l.Address << 8); return new(a, $"{TextOf(a)} {l.Name}".TrimEnd()); }
    internal static List<LineChoice> AllOf(Installation? site) => site?.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>()).Select(Of).OrderBy(l => l.Address).ToList() ?? [];
}

public partial class CommissioningCenter : UserControl, IWorkingPage
{
    internal Action? Connect;
    internal Action<Knx.Ets.Sdk.DomObject>? Visit;
    internal Action<IReadOnlyList<Device>>? Review;
    // Without a project there is only what the bus tells.
    private Installation? _site;
    private ProjectWorkspace? _model;
    private int _version = -1;
    private IBusStation? _bus;
    private BusLink? _link;
    private ushort? _local;
    // The interface that told what is known of the bus.
    private BusWay? _way;
    private CancellationTokenSource? _work;
    private HashSet<ushort> _checked = [];
    private Dictionary<ushort, FoundDevice> _found = [];
    private readonly Dictionary<ushort, DeviceReport> _info = [];
    private readonly HashSet<ushort> _readErrors = [];
    internal CommissionRow[] Rows { get; private set; } = [];
    // What the table shows of them. It keeps its place and its order while more and more is known.
    private readonly ObservableCollection<CommissionRow> _shown = [];

    public CommissioningCenter()
    {
        InitializeComponent();
        ((DataGridTextColumn)Devices.Columns[0]).ElementStyle = GridColumns.InTheMiddle;
        Devices.ItemsSource = _shown;
    }

    public bool IsBusy => _work != null;
    Action? IWorkingPage.WorkChanged { get => _workChanged; set => _workChanged = value; }
    private Action? _workChanged;
    private bool _wasBusy;
    private bool Online => _link != null && _bus?.Link == _link && _bus.Info is { CanSend: true };
    private CommissionRow[] Picked => [.. Devices.SelectedItems.Cast<CommissionRow>()];

    private void ResetChecks()
    {
        _work?.Cancel();
        _work = null;
        _checked.Clear();
        _found.Clear();
        _info.Clear();
        _readErrors.Clear();
        Status.Text = "Scans a line, a range or an area and reads the identification of the devices.";
    }

    internal void Clear()
    {
        ResetChecks();
        (_model, _site, _version) = (null, null, -1);
        _bus = null;
        _link = null;
        _local = null;
        _way = null;
        Rows = [];
        _shown.Clear();
        Range.ItemsSource = null;
        Range.Text = "";
        Find.Clear();
        Scope.SelectedIndex = 0;
    }

    internal void Bind(ProjectWorkspace? model, Installation? site, object? target)
    {
        var version = model?.Version ?? 0;
        if (_site == site && _version == version) return;
        var choices = LineChoice.AllOf(site);
        // What the bus has told is as true as before when only the project has changed.
        if (_site != site) ResetChecks();
        if (_site != site || _version < 0)
        {
            var line = Workbench.Near<Line>(target) ?? Workbench.Near<Device>(target)?.Line;
            var isHere = line != null && model != null && Workbench.InstallationOf(line, model) == site;
            Range.Text = (isHere ? LineChoice.Of(line!) : choices.FirstOrDefault())?.Range ?? (_local is { } own ? LineChoice.TextOf(own) : "");
        }
        if (Range.ItemsSource is not List<LineChoice> now || !now.SequenceEqual(choices)) Keep(() => Range.ItemsSource = choices);
        (_site, _model, _version) = (site, model, version);
        Rebuild();
    }

    /// <summary>Is ready to look there. What the user types takes its place.</summary>
    internal void Propose(string range)
    {
        if (IsBusy) return;
        Range.Text = range;
        // A menu gives the keys back to where they were, and does that only now.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Range.Focus());
    }

    /// <summary>What is written in the box stays, whatever is chosen from its list.</summary>
    private void Keep(Action what)
    {
        var text = Range.Text;
        what();
        Range.Text = text;
    }

    private void ShowLines(object? sender, EventArgs e) => Keep(() => Range.SelectedItem = Range.Items.OfType<LineChoice>().FirstOrDefault(l => l.Range == Range.Text.Trim()));
    private void RangeKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && _work == null) { e.Handled = true; Scan(sender, e); } }

    internal void Connection(IBusStation station)
    {
        var local = station.Info.IsOn ? station.Info.Address : (ushort?)null;
        if (_link != station.Link || _bus != station || local != _local)
        {
            (_bus, _link, _local) = (station, station.Link, local);
            if (Range.Text.Length == 0 && _site == null && local is { } own) Range.Text = LineChoice.TextOf(own);
            // Another interface may be at another bus. The same one is only connected again, or not any more.
            if (local != null && station.Info.Way is { } way && (_way == null || !_way.IsLike(way))) { ResetChecks(); _way = way; }
            Rebuild();
        }
        State.Text = BusView.TextOf(station.Info);
        ConnectButton.Visibility = station.Info.IsOn ? Visibility.Collapsed : Visibility.Visible;
        Buttons();
    }

    private void Rebuild()
    {
        var devices = _site?.AllDevices.Of<Device>().ToArray() ?? [];
        var duplicates = SearchHit.Duplicates(devices);
        var known = devices.Select(d => d.IndividualAddress).OfType<ushort>().ToHashSet();
        var rows = new List<CommissionRow>();
        foreach (var device in devices)
        {
            var a = device.IndividualAddress;
            var expected = device.Hardware2Program?.ApplicationProgram?.Read("MaskVersion") ?? "";
            if (expected.StartsWith("MV-", StringComparison.Ordinal)) expected = expected[3..].ToUpperInvariant();
            rows.Add(new(device, a, ProjectTree.NameOf(device), SearchHit.Issue(device, duplicates), expected,
                a != null && _checked.Contains(a.Value), a == null ? null : _found.GetValueOrDefault(a.Value),
                a == null ? null : _info.GetValueOrDefault(a.Value), a != null && a == _local, a != null && _readErrors.Contains(a.Value)));
        }
        foreach (var (a, found) in _found.Where(p => !known.Contains(p.Key)))
            rows.Add(new(null, a, "—", _site == null ? "Responded" : null, "", true, found, _info.GetValueOrDefault(a), false, _readErrors.Contains(a)));
        Rows = [.. rows.OrderBy(r => r.Number)];
        Total.Text = devices.Length.ToString();
        var isBegun = _checked.Count + _found.Count > 0;
        Responded.Text = !isBegun ? "—" : Rows.Where(r => r.Responded).Select(r => r.Number).Distinct().Count().ToString();
        // Who has not answered is only known at the end.
        Missing.Text = _checked.Count == 0 ? "—" : Rows.Count(r => r.Result == "No response").ToString();
        Extra.Text = !isBegun ? "—" : Rows.Count(r => r.Device == null).ToString();
        Filter(this, new());
    }

    private void Filter(object sender, RoutedEventArgs e)
    {
        // The boxes tell of themselves while the page is made.
        if (_version < 0) return;
        var previous = Picked;
        var text = Find.Text.Trim();
        var shown = Rows.Where(r => Scope.SelectedIndex switch
        {
            1 => r.Checked,
            2 => !r.Local && !r.Reviewable,
            3 => r.Device == null,
            4 => r.Result == "No response",
            5 => r.Flags == "Pending",
            _ => true
        }).Where(r => text.Length == 0 || $"{r.Address} {r.Name} {r.Room} {r.Result} {r.Serial} {r.Manufacturer} {r.Application} {r.Mask}"
            .Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        Show(shown);
        foreach (var row in shown.Where(r => previous.Any(r.IsSame) && !Devices.SelectedItems.Contains(r))) Devices.SelectedItems.Add(row);
        Buttons();
    }

    /// <summary>Puts into the table what is another row now, and leaves the others alone. So it stays where the user has scrolled to.</summary>
    private void Show(IReadOnlyList<CommissionRow> rows)
    {
        for (var i = _shown.Count - 1; i >= 0; i--) if (!rows.Any(_shown[i].IsSame)) _shown.RemoveAt(i);
        for (var i = 0; i < rows.Count; i++)
        {
            var at = i;
            while (at < _shown.Count && !_shown[at].IsSame(rows[i])) at++;
            if (at == _shown.Count) _shown.Insert(i, rows[i]);
            else
            {
                if (at != i) _shown.Move(at, i);
                if (_shown[i] != rows[i]) _shown[i] = rows[i];
            }
        }
    }

    private void Selected(object sender, SelectionChangedEventArgs e) => Buttons();

    private void Buttons()
    {
        var selection = Picked;
        var busy = _work != null;
        Range.IsEnabled = !busy;
        ScanButton.Content = busy ? "Stop" : "Scan";
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
        ScanButton.IsEnabled = busy || Online;
        PrintButton.IsEnabled = !busy && Rows.Length > 0;
        Inspect.IsEnabled = !busy && Online && _model != null && selection.Length > 0 && selection.All(r => r.Number != null && !r.Local && r.Issue != "Duplicate address");
        Go.IsEnabled = selection is [{ Device: not null }];
        Download.IsEnabled = !busy && selection.Length > 0 && selection.All(r => r.Reviewable);
        Details.Text = selection is [var row] ? string.Join("    /    ", new[] { row.Address, row.Name, row.Result,
            row.Manufacturer, row.Fact("Order number"), row.Fact("Firmware version"), row.Application }.Where(t => t.Length > 0)) :
            $"{Devices.Items.Count} shown    /    {selection.Length} selected    /    Ctrl-click to select multiple devices";
        if (_wasBusy == busy) return;
        _wasBusy = busy;
        _workChanged?.Invoke();
    }

    private async void Run(Func<BusLink, CancellationToken, Task<string>> action)
    {
        if (_work != null) { _work.Cancel(); return; }
        if (!Online) return;
        using var run = _work = new();
        Progress.Value = 0;
        Buttons();
        try
        {
            var text = await action(_link!, run.Token);
            if (run == _work) Status.Text = text;
        }
        catch (OperationCanceledException) { if (run == _work) Status.Text = _checked.Count > 0 ? "Stopped" : "Stopped, range not completed"; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (run == _work) Status.Text = ex.Message; }
        finally { if (run == _work) { _work = null; Rebuild(); } }
    }

    private void Scan(object sender, RoutedEventArgs e)
    {
        if (_work != null) { _work.Cancel(); return; }
        var range = Range.Text.Trim();
        const int area = 16 * 256;
        if (BusNetwork.Addresses(range) is not { Count: > 0 } addresses || addresses.Count != area && addresses[0] >> 8 != addresses[^1] >> 8 || addresses.Count > area)
        {
            Status.Text = "Enter a line (1.1), a range (1.1.1 - 1.1.20) or an area (1).";
            return;
        }
        Run(async (link, token) =>
        {
            _found.Clear();
            _info.Clear();
            _readErrors.Clear();
            _checked.Clear();
            Rebuild();
            Status.Text = $"Scanning {range}…";
            // What comes after the end belongs to nothing any more.
            bool IsOn() => _work?.Token == token && !token.IsCancellationRequested;
            (Progress.Maximum, Progress.Value) = (addresses.Count, 0);
            var progress = new Progress<int>(n =>
            {
                if (!IsOn() || _checked.Count > 0) return;
                (Status.Text, Progress.Value) = ($"Scanning {range}    /    {n} of {addresses.Count}    /    {_found.Count} responded", n);
            });
            // Each is seen at once: a line takes the better part of a minute.
            var found = await link.Scan(addresses, d => Dispatcher.BeginInvoke(() => { if (IsOn() && _found.TryAdd(d.Address, d)) Rebuild(); }), progress, token);
            token.ThrowIfCancellationRequested();
            _checked = addresses.Where(a => a != link.Address).ToHashSet();
            _found = found.ToDictionary(f => f.Address);
            Rebuild();
            var silent = await Identify(link, found, token);
            return $"{range}    /    {Workbench.Some(_checked.Count, "address", "addresses")} checked    /    {found.Count} responded" + (silent.Count == 0 ? "" : $"    /    {silent.Count} without identification:  {string.Join("  /  ", silent.Take(3))}");
        });
    }

    /// <summary>Asks those that have answered who has made them, for their serial number and for their program. Where these are is told by the data of KNX in the project.</summary>
    /// <returns>Why some have not told it.</returns>
    private async Task<IReadOnlyList<string>> Identify(BusLink link, IReadOnlyList<FoundDevice> found, CancellationToken token)
    {
        var errors = new List<string>();
        if (_model?.File is not { } file) return errors;
        var all = found.Where(d => d.Mask != null).ToList();
        (Progress.Maximum, Progress.Value) = (all.Count, 0);
        foreach (var d in all)
        {
            Status.Text = $"Reading {KnxAddress.Individual(d.Address)}    /    {Progress.Value + 1} of {all.Count}";
            await Ask(link, d.Address, device => DeviceReader.Identity(file, device, d.Mask!.Value, token), errors, token, d);
            Progress.Value++;
            Rebuild();
        }
        return errors;
    }

    /// <summary>Asks one device for something, and notes it or that it did not answer.</summary>
    /// <param name="found">What the scan has just told of it. Without a scan the device is asked first.</param>
    private async Task<bool> Ask(BusLink link, ushort address, Func<BusDevice, Task<DeviceReport>> question, List<string> errors, CancellationToken token, FoundDevice? found = null)
    {
        try
        {
            var toolKey = link.Security?.ToolKey(address);
            // It may not have got the key of the project yet. Then it answers only without one.
            if (toolKey != null && (found ?? await link.Ping(address, token)) is { IsWithoutKey: true }) toolKey = null;
            await using var d = new BusDevice(link, address, toolKey: toolKey);
            var key = uint.TryParse(_site!.Read("BCUKey"), out var k) && k != uint.MaxValue ? k : (uint?)null;
            // The key of the project is only for its own devices.
            if (key != null && Rows.FirstOrDefault(r => r.Number == address) is { Device: not null, Reviewable: true }) await d.Authorize(key.Value, token);
            var report = await question(d);
            token.ThrowIfCancellationRequested();
            _readErrors.Remove(address);
            _info[address] = report;
            return true;
        }
        catch (Exception ex) when (ex is BusException { IsNoBus: false } or TimeoutException)
        {
            token.ThrowIfCancellationRequested();
            _info.Remove(address);
            _readErrors.Add(address);
            errors.Add($"{KnxAddress.Individual(address)}  {ex.Message}");
            return false;
        }
    }

    private void ReadInfo(object sender, RoutedEventArgs e)
    {
        var targets = Picked;
        if (!Inspect.IsEnabled || _model?.File is not { } file || _site == null) return;
        Run(async (link, token) =>
        {
            var errors = new List<string>();
            (Progress.Maximum, Progress.Value) = (targets.Length, 0);
            foreach (var row in targets)
            {
                Status.Text = $"Reading {row.Address}…";
                if (await Ask(link, row.Number!.Value, d => DeviceReader.Report(file, d, false, cancel: token), errors, token)) _checked.Add(row.Number.Value);
                Progress.Value++;
                Rebuild();
            }
            return $"Read {targets.Length - errors.Count} of {Workbench.Some(targets.Length, "device")}. " + string.Join("  /  ", errors.Take(3));
        });
    }

    private void ConnectBus(object sender, RoutedEventArgs e) => Connect?.Invoke();
    private void GoToDevice(object sender, RoutedEventArgs e) { if (Picked is [{ Device: { } d }]) Visit?.Invoke(d); }
    private void ReviewSelected(object sender, RoutedEventArgs e)
    {
        if (Download.IsEnabled && _model?.Version == _version && _link == _bus?.Link)
            Review?.Invoke([.. Picked.Select(r => r.Device!)]);
    }

    internal string Report()
    {
        static string Cell(string text)
        {
            var clean = text.ReplaceLineEndings(" ").Replace('\t', ' ');
            return clean.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' ? "'" + clean : clean;
        }
        return string.Join(Environment.NewLine, Rows.Select(r => string.Join("\t", new[] { r.Address, r.Name, r.Room,
            r.Result, r.Expected, r.Mask, r.Serial, r.Manufacturer, r.Fact("Firmware version"), r.Application, r.Flags }.Select(Cell)))
            .Prepend("Address\tDevice\tRoom\tBus check\tExpected mask\tObserved mask\tSerial\tManufacturer\tFirmware\tApplication\tLoad flags"));
    }

    private void Print(object sender, RoutedEventArgs e)
    {
        var (rows, about) = (_shown.Select(r => new[] { r.Address, r.Name, r.Result, r.Mask, r.Serial, r.Manufacturer, r.Application }).ToList(), $"{State.Text}. {Status.Text}");
        new SheetsWindow(Window.GetWindow(this), "Line scan", page =>
        {
            var s = new Sheets(page);
            s.Head("Line scan", 0);
            s.Text(about);
            s.Table([.65, 1.6, 1.2, .6, 1.2, 1.5, 1.8], ["Address", "Project device", "Bus check", "Mask", "Serial number", "Manufacturer", "Application program"], rows);
            return s.Document;
        }).ShowDialog();
    }

    private void Export(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Tab-separated report (*.tsv)|*.tsv", FileName = "Commissioning.tsv" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, Report(), new UTF8Encoding(true)); Status.Text = "Report saved."; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { Status.Text = ex.Message; }
    }
}
