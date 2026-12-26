using System.Text;
using System.Windows;
using System.Windows.Controls;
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
    public string Application => Fact("Application program");
    public string Flags => Device == null ? "" : Device.ApplicationProgramLoaded && Device.ParametersLoaded &&
        Device.CommunicationPartLoaded ? "Loaded" : "Pending";
    internal bool WrongSerial => Serial.Length > 0 && Device?.SerialNumber is { Length: 6 } expected &&
        expected.Any(b => b != 0) && !Serial.Replace(":", "").Equals(Convert.ToHexString(expected), StringComparison.OrdinalIgnoreCase);
    public string Result => Local ? "Local interface" : ReadFailed ? "Info read failed" : Issue ?? (Device == null ? "Outside project" :
        WrongSerial ? "Serial mismatch" : !Checked ? "Not checked" : Found == null && Info == null ? "No response" :
        Mask.Length == 0 ? Found?.Error ?? "Mask unavailable" : Expected.Length == 0 ? "Unknown target mask" :
        Mask == Expected ? "Mask matched" : "Mask mismatch");
    internal bool Reviewable => Device != null && !Local && Issue == null && !WrongSerial && !ReadFailed &&
        (!Checked || Result == "Mask matched");
    internal bool Responded => Found != null || Info != null;
}

public partial class CommissioningCenter : UserControl
{
    internal Action? Connect;
    internal Action<Knx.Ets.Sdk.DomObject>? Visit;
    internal Action<IReadOnlyList<Device>>? Review;
    private Installation? _site;
    private ProjectWorkspace? _model;
    private int _version;
    private IBusStation? _bus;
    private BusLink? _link;
    private ushort? _local;
    private CancellationTokenSource? _work;
    private HashSet<ushort> _checked = [];
    private Dictionary<ushort, FoundDevice> _found = [];
    private readonly Dictionary<ushort, DeviceReport> _info = [];
    private readonly HashSet<ushort> _readErrors = [];
    internal CommissionRow[] Rows { get; private set; } = [];

    public CommissioningCenter() => InitializeComponent();

    internal bool IsBusy => _work != null;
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
        Status.Text = "Scan one line or a range of up to 256 addresses. Only a separate review can start a download.";
    }

    internal void Clear()
    {
        ResetChecks();
        _model = null;
        _site = null;
        _bus = null;
        _link = null;
        _local = null;
        Rows = [];
        Devices.ItemsSource = null;
        Find.Clear();
        Scope.SelectedIndex = 0;
    }

    internal void Bind(ProjectWorkspace model, Installation site, object? target)
    {
        if (_site == site && _version == model.Version) return;
        if (_site != site)
        {
            var line = Workbench.Near<Line>(target) ?? Workbench.Near<Device>(target)?.Line;
            if (line == null || Workbench.InstallationOf(line, model) != site)
                line = site.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>()).FirstOrDefault();
            Range.Text = line == null ? "" : $"{line.Area.Address}.{line.Address}";
        }
        (_site, _model, _version) = (site, model, model.Version);
        ResetChecks();
        Rebuild();
    }

    internal void Connection(IBusStation station)
    {
        var local = station.Info.IsOn ? station.Info.Address : (ushort?)null;
        if (_link != station.Link || _bus != station || local != _local)
        {
            (_bus, _link, _local) = (station, station.Link, local);
            ResetChecks();
            Rebuild();
        }
        State.Text = BusView.TextOf(station.Info);
        ConnectButton.Visibility = station.Info.IsOn ? Visibility.Collapsed : Visibility.Visible;
        Buttons();
    }

    private void Rebuild()
    {
        if (_site == null) return;
        var devices = _site.AllDevices.Of<Device>().ToArray();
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
            rows.Add(new(null, a, "—", null, "", true, found, _info.GetValueOrDefault(a), false, _readErrors.Contains(a)));
        Rows = [.. rows.OrderBy(r => r.Number)];
        Total.Text = devices.Length.ToString();
        Responded.Text = _checked.Count == 0 ? "—" : Rows.Where(r => r.Responded).Select(r => r.Number).Distinct().Count().ToString();
        Missing.Text = _checked.Count == 0 ? "—" : Rows.Count(r => r.Result == "No response").ToString();
        Extra.Text = _checked.Count == 0 ? "—" : Rows.Count(r => r.Device == null).ToString();
        Filter(this, new());
    }

    private void Filter(object sender, RoutedEventArgs e)
    {
        if (_site == null) return;
        var previous = Picked.Select(r => (r.Device, r.Number)).ToHashSet();
        var text = Find.Text.Trim();
        var shown = Rows.Where(r => Scope.SelectedIndex switch
        {
            1 => r.Checked,
            2 => !r.Local && !r.Reviewable,
            3 => r.Device == null,
            4 => r.Result == "No response",
            5 => r.Flags == "Pending",
            _ => true
        }).Where(r => text.Length == 0 || $"{r.Address} {r.Name} {r.Room} {r.Result} {r.Serial} {r.Application} {r.Mask}"
            .Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        Devices.ItemsSource = shown;
        foreach (var row in shown.Where(r => previous.Contains((r.Device, r.Number)))) Devices.SelectedItems.Add(row);
        Buttons();
    }

    private void Selected(object sender, SelectionChangedEventArgs e) => Buttons();

    private void Buttons()
    {
        var selection = Picked;
        var busy = _work != null;
        Range.IsEnabled = !busy;
        ScanButton.Content = busy ? "Stop" : "Scan line";
        ScanButton.IsEnabled = busy || Online;
        Inspect.IsEnabled = !busy && Online && selection.Length > 0 && selection.All(r => r.Number != null && !r.Local && r.Issue != "Duplicate address");
        Go.IsEnabled = selection is [{ Device: not null }];
        Download.IsEnabled = !busy && selection.Length > 0 && selection.All(r => r.Reviewable);
        Details.Text = selection is [var row] ? string.Join("    /    ", new[] { row.Address, row.Name, row.Result,
            row.Fact("Manufacturer"), row.Fact("Order number"), row.Fact("Firmware version"), row.Application }.Where(t => t.Length > 0)) :
            $"{Devices.Items.Count} shown    /    {selection.Length} selected    /    Ctrl-click to select multiple devices";
    }

    private async void Run(Func<BusLink, CancellationToken, Task<string>> action)
    {
        if (_work != null) { _work.Cancel(); return; }
        if (!Online || _model == null || _version != _model.Version) return;
        using var run = _work = new();
        Buttons();
        try
        {
            var text = await action(_link!, run.Token);
            if (run == _work) Status.Text = text;
        }
        catch (OperationCanceledException) { if (run == _work) Status.Text = "Stopped. An incomplete scan cannot establish missing devices."; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (run == _work) Status.Text = ex.Message; }
        finally { if (run == _work) { _work = null; Rebuild(); } }
    }

    private void Scan(object sender, RoutedEventArgs e)
    {
        if (_work != null) { _work.Cancel(); return; }
        var range = Range.Text.Trim();
        if (BusNetwork.Addresses(range) is not { Count: > 0 and <= 256 } addresses || addresses[0] >> 8 != addresses[^1] >> 8)
        {
            Status.Text = "Enter one line such as 1.1 or a range such as 1.1.1 - 1.1.20.";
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
            var progress = new Progress<int>(n =>
            {
                if (_work?.Token == token && !token.IsCancellationRequested) Status.Text = $"Scanning {range}    /    {n} of {addresses.Count}";
            });
            var found = await link.Scan(addresses, progress: progress, cancel: token);
            token.ThrowIfCancellationRequested();
            _checked = addresses.Where(a => a != link.Address).ToHashSet();
            _found = found.ToDictionary(f => f.Address);
            return $"{range}    /    {_checked.Count} addresses checked    /    {found.Count} responded. A matching mask alone cannot identify a device.";
        });
    }

    private void ReadInfo(object sender, RoutedEventArgs e)
    {
        var targets = Picked;
        if (!Inspect.IsEnabled || _model == null || _site == null) return;
        var master = _model.File.Master;
        var key = uint.TryParse(_site.Read("BCUKey"), out var k) && k != uint.MaxValue ? k : (uint?)null;
        Run(async (link, token) =>
        {
            int read = 0;
            var errors = new List<string>();
            foreach (var row in targets)
            {
                token.ThrowIfCancellationRequested();
                var a = row.Number!.Value;
                Status.Text = $"Reading {row.Address}…";
                try
                {
                    await using var d = new BusDevice(link, a, toolKey: link.Security?.ToolKey(a));
                    if (key != null && row.Device != null && row.Reviewable) await d.Authorize(key.Value, token);
                    var report = await DeviceReader.Report(master, d, false, cancel: token);
                    token.ThrowIfCancellationRequested();
                    _readErrors.Remove(a);
                    _info[a] = report;
                    _checked.Add(a);
                    read++;
                }
                catch (Exception ex) when (ex is BusException or TimeoutException)
                {
                    token.ThrowIfCancellationRequested();
                    _info.Remove(a);
                    _readErrors.Add(a);
                    errors.Add($"{row.Address}  {ex.Message}");
                }
            }
            return $"Read {read} of {targets.Length} devices. " + string.Join("  /  ", errors.Take(3));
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
            r.Result, r.Expected, r.Mask, r.Serial, r.Fact("Manufacturer"), r.Fact("Firmware version"), r.Application, r.Flags }.Select(Cell)))
            .Prepend("Address\tDevice\tRoom\tBus check\tExpected mask\tObserved mask\tSerial\tManufacturer\tFirmware\tApplication\tLoad flags"));
    }

    private void Export(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Tab-separated report (*.tsv)|*.tsv", FileName = "Commissioning.tsv" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, Report(), new UTF8Encoding(true)); Status.Text = "Report saved."; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { Status.Text = ex.Message; }
    }
}
