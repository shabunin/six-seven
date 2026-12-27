using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

internal sealed class ReviewRow(Device device) : Observable
{
    internal Device Device { get; } = device;
    internal ushort? Target { get; } = device.IndividualAddress;
    internal ushort? Expected { get; private set; }
    internal bool Matched { get; private set; }
    internal bool CanProbe { get; private set; }
    internal string? Problem { get; private set; }
    public string Address { get; } = device.IndividualAddressString;
    public string Name { get; } = ProjectTree.NameOf(device);
    public string Plan { get; private set; } = "Preparing";
    public string Mask => Expected?.ToString("X4") ?? "—";
    private bool? _passed;
    public bool? Passed { get => _passed; private set => Set(ref _passed, value); }
    private string _result = "Not checked";
    public string Result { get => _result; private set => Set(ref _result, value); }

    internal void Prepare(ProjectWorkspace model, HashSet<ushort> duplicates, ushort? local)
    {
        Problem = SearchHit.Issue(Device, duplicates);
        if (Target != null && Target == local) Problem = "Address used by this interface";
        CanProbe = Target != null && Target != local && !duplicates.Contains(Target.Value);
        if (Problem == null)
        {
            try
            {
                var job = new DeviceJob(model.File, Device.Element(), DeviceTask.Partial);
                var plan = job.Plan ?? throw new DownloadException("No download plan available.");
                Expected = plan.Options.Mask;
                Plan = job.HasNothingToDo ? "Nothing to load" : plan.Kind switch
                {
                    DownloadKind.Full => "Full program",
                    DownloadKind.Groups => "Group addresses",
                    DownloadKind.Parameters => "Parameters",
                    _ => "Parameters and groups"
                };
            }
            catch (Exception e) when (e is not OutOfMemoryException) { Problem = e.Message; }
        }
        if (Problem != null) Plan = Problem;
        if (!CanProbe) Result = "Skipped";
        Raise("");
    }

    internal void ClearCheck()
    {
        Passed = null;
        Matched = false;
        Result = CanProbe ? "Not checked" : "Skipped";
    }

    internal async Task Probe(BusLink link, CancellationToken token)
    {
        Result = "Reading…";
        try
        {
            var found = await link.Ping(Target!.Value, token);
            token.ThrowIfCancellationRequested();
            Matched = found?.Mask is { } mask && mask == Expected;
            Result = found switch
            {
                null => "No response",
                { Mask: null } => found.Error ?? "Mask unavailable",
                _ when Expected == null => $"Read {found.Mask:X4}",
                _ when Matched => $"Match  {found.Mask:X4}",
                _ => $"Mask mismatch  {found.Mask:X4}"
            };
        }
        catch (OperationCanceledException) { Result = "Stopped"; throw; }
        catch (Exception e) when (e is not OutOfMemoryException) { Result = e.Message; }
        Passed = Matched;
    }
}

/// <summary>Review one fixed selection. Only a separate confirmation in the shell can start a write.</summary>
public partial class DeviceReview : DialogWindow
{
    private readonly ProjectWorkspace _workspace;
    private readonly int _version;
    private readonly IBusStation _station;
    private readonly BusLink? _link;
    private readonly ushort _local;
    private CancellationTokenSource? _checking;
    private bool _ready, _closed, _connectionChanged;
    internal ReviewRow[] Rows { get; }
    internal DeviceTask? Requested { get; private set; }

    internal DeviceReview(Window owner, ProjectWorkspace workspace, IBusStation station, IReadOnlyList<Device> devices)
    {
        (_workspace, _version, _station, _link, _local) = (workspace, workspace.Version, station, station.Link, station.Info.Address);
        Rows = [.. devices.Select(d => new ReviewRow(d))];
        InitializeComponent();
        Owner = owner;
        Devices.ItemsSource = Rows;
        Devices.SelectedIndex = 0;
        Loaded += Prepare;
        Closed += (_, _) =>
        {
            _closed = true;
            _checking?.Cancel();
            _station.Changed -= Changed;
            _workspace.File.History.Changed -= Update;
        };
    }

    private async void Prepare(object sender, RoutedEventArgs e)
    {
        _station.Changed += Changed;
        _workspace.File.History.Changed += Update;
        Update();
        var duplicates = Rows.Select(r => r.Device.Installation).Distinct()
            .ToDictionary(i => i, i => SearchHit.Duplicates(i.AllDevices.Of<Device>()));
        foreach (var row in Rows)
        {
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            if (_closed) return;
            row.Prepare(_workspace, duplicates[row.Device.Installation], _link == null ? null : _local);
        }
        _ready = true;
        Update();
    }

    private void Changed(BusInfo info) => Dispatcher.BeginInvoke(() =>
    {
        if (_link != null && (!info.CanSend || info.Address != _local)) _connectionChanged = true;
        Update();
    });

    internal bool Current(ProjectWorkspace? workspace, IBusStation station) =>
        workspace == _workspace && workspace.Version == _version && station == _station &&
        !_connectionChanged && station.Link == _link && station.Info.Address == _local;

    private bool Online => _link != null && _station.Info is { CanSend: true };

    private void Update()
    {
        if (_closed) return;
        var current = Current(_workspace, _station);
        var busy = _checking != null;
        var available = current && _ready && Online && !busy;
        var info = _station.Info;
        Connection.Text = info.IsOn ? BusView.TextOf(info) : "Offline   /   Project checks only";
        Probe.IsEnabled = busy || available && Rows.Any(r => r.CanProbe);
        Probe.Content = busy ? "Stop check" : "Check on bus";
        Compare.IsEnabled = available && Rows.All(r => r.Problem == null);
        Download.IsEnabled = Compare.IsEnabled && Rows.All(r => r.Matched);
        Summary.Text = !current ? "Project or connection changed. Close this review and check again." :
            !_ready ? "Preparing download plans…" :
            $"Devices  {Rows.Length}     /     Project issues  {Rows.Count(r => r.Problem != null)}     /     Matching masks  {Rows.Count(r => r.Matched)}";
        Details.Text = Devices.SelectedItem is ReviewRow row ? $"{row.Address}   {row.Name}   /   {row.Plan}   /   {row.Result}" : "";
        if (!current || !Online) _checking?.Cancel();
    }

    private void SelectedDevice(object sender, SelectionChangedEventArgs e) => Update();

    private async void CheckBus(object sender, RoutedEventArgs e)
    {
        if (_checking != null) { _checking.Cancel(); return; }
        if (!Online || !Current(_workspace, _station) || !_ready) return;
        using var run = _checking = new CancellationTokenSource();
        foreach (var row in Rows) row.ClearCheck();
        Update();
        try
        {
            foreach (var row in Rows.Where(r => r.CanProbe))
            {
                run.Token.ThrowIfCancellationRequested();
                if (!Online || !Current(_workspace, _station)) break;
                await row.Probe(_link!, run.Token);
                Update();
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        finally { _checking = null; Update(); }
    }

    private void ChooseComparison(object sender, RoutedEventArgs e) => Choose(DeviceTask.Compare);
    private void ChooseDownload(object sender, RoutedEventArgs e) => Choose(DeviceTask.Partial);

    private void Choose(DeviceTask task)
    {
        Update();
        if (!(task == DeviceTask.Compare ? Compare : Download).IsEnabled) return;
        Requested = task;
        DialogResult = true;
    }

    internal string Report()
    {
        static string Cell(string text) => text.ReplaceLineEndings(" ").Replace('\t', ' ');
        return string.Join(Environment.NewLine, Rows.Select(r =>
            string.Join("\t", Cell(r.Address), Cell(r.Name), Cell(r.Plan), r.Mask, Cell(r.Result)))
            .Prepend("Address\tDevice\tDownload plan\tExpected mask\tBus check"));
    }

    private void CopyReport(object sender, RoutedEventArgs e) => Clipboard.SetText(Report());
}
