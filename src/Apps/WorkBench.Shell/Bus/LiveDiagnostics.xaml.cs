using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

internal sealed record Observation(DateTime At, string Source, string Service, string Value);

internal sealed record ActiveSource(string Source, string Name, int Count)
{
    public double Rate => Count / 10.0;
}

internal sealed class LiveRow(GroupAddress group, DomObject? type) : Observable
{
    internal GroupAddress Group => group;
    internal ushort Number { get; } = group.Address;
    internal string? Dpt { get; } = type?.Id;
    internal bool HasFormat { get; } = type?.Element().Descendants().Any(e => e.Name.LocalName == "Format" && e.HasElements) == true;
    public string Address { get; } = group.AddressString;
    public string Name { get; } = group.Name;
    public string Type { get; } = Tables.NameOf(type);
    public string Code => Type.Split(' ')[0];
    public string Value => Last?.Value ?? "—";
    public string Time => Last?.At.ToString("HH:mm:ss") ?? "";
    private int _count;
    public int Count { get => _count; internal set => Set(ref _count, value); }
    public Observation? Last { get; private set; }

    internal void Update(Observation? value)
    {
        Last = value;
        Raise(nameof(Value));
        Raise(nameof(Time));
        Raise(nameof(Last));
    }
}

public partial class LiveDiagnostics : UserControl, IWorkingPage
{
    internal Action? Connect;
    internal Action<DomObject>? Visit;
    internal Action<ushort, string>? ShowValue;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly HashSet<string> _watched;
    private readonly Queue<(DateTime At, ushort Source, ushort? Group)> _traffic = new();
    private Dictionary<ushort, LiveRow> _rows = [];
    private Dictionary<ushort, string> _names = [];
    private Installation? _site;
    private ProjectWorkspace? _model;
    private int _version;
    private BusValues? _values;
    private IBusStation? _bus;
    private BusLink? _link;
    private CancellationTokenSource? _operation;
    public bool IsBusy => _operation != null;
    Action? IWorkingPage.WorkChanged { get => _workChanged; set => _workChanged = value; }
    private Action? _workChanged;
    private bool _wasBusy;
    private LiveRow? CurrentRow => Groups.SelectedItem as LiveRow;
    private bool _visible, _dirty;
    private DateTime _since;

    public LiveDiagnostics() : this([]) { }

    /// <param name="watched">The group addresses to watch, by their IDs. Whoever gives them keeps them.</param>
    internal LiveDiagnostics(HashSet<string> watched)
    {
        _watched = watched;
        InitializeComponent();
        _tick.Tick += (_, _) => Render();
        IsVisibleChanged += (_, _) => _tick.IsEnabled = _visible && IsVisible;
    }

    internal void Clear()
    {
        _tick.Stop();
        _visible = false;
        _model = null;
        _site = null;
        _bus = null;
        _link = null;
        _values = null;
        _rows.Clear();
        _names.Clear();
        Groups.ItemsSource = null;
        Watched.IsChecked = false;
        Find.Clear();
        ResetValues();
    }

    private void ResetValues()
    {
        _operation?.Cancel();
        _operation = null;
        _since = DateTime.Now;
        _traffic.Clear();
        foreach (var row in _rows.Values.Where(r => r.Last != null || r.Count > 0))
        {
            row.Update(null);
            row.Count = 0;
            ShowValue?.Invoke(row.Number, "");
        }
        Talkers.ItemsSource = null;
        Status.Text = "Monitoring only. Read requests and writes are sent on demand.";
        _dirty = true;
        Render();
        Buttons();
    }

    internal void Bind(ProjectWorkspace model, Installation site, bool visible)
    {
        // Avoid indexing unrelated groups when a project is only being edited offline.
        if (_site == null && !visible && _bus?.Info.IsOn != true) return;
        var first = _site != site;
        var changed = first || _version != model.Version;
        var entering = visible && !_visible;
        _visible = visible;
        if (changed)
        {
            _operation?.Cancel();
            _operation = null;
            (_site, _model, _version) = (site, model, model.Version);
            if (first) _values = new(model.File.Master);
            _names = [];
            foreach (var d in site.AllDevices.Of<Device>())
                if (d.IndividualAddress is { } a) _names.TryAdd(a, ProjectTree.NameOf(d));
            var previous = _rows;
            _rows = [];
            foreach (var g in site.AllGroupAddresses.Of<GroupAddress>())
            {
                var (_, type) = AddressPlan.CommonType(g, []);
                var row = new LiveRow(g, type);
                if (previous.TryGetValue(row.Number, out var old) && old.Group == g && old.Dpt == row.Dpt)
                    row.Update(old.Last);
                _rows.TryAdd(row.Number, row);
            }
            Filter(CurrentRow?.Group);
        }
        if (entering || changed) { _dirty = true; Render(); }
        _tick.IsEnabled = visible && IsVisible;
    }

    internal void Connection(IBusStation station)
    {
        var changed = _bus != station || _link != station.Link;
        (_bus, _link) = (station, station.Link);
        if (changed) ResetValues();
        if (station.Info.IsOn) State.Text = BusView.TextOf(station.Info);
        else State.Text = "Offline   /   Connect to observe group telegrams";
        Buttons();
    }

    private void Buttons()
    {
        var online = _bus?.Info is { CanSend: true } && _link != null;
        var row = CurrentRow;
        ConnectButton.Visibility = _bus?.Info.IsOn == true ? Visibility.Collapsed : Visibility.Visible;
        Go.IsEnabled = Pin.IsEnabled = row != null;
        Pin.Content = row != null && _watched.Contains(row.Group.Id) ? "Unwatch" : "Watch";
        ReadButton.IsEnabled = row != null && online && _operation == null;
        WriteButton.IsEnabled = ReadButton.IsEnabled && row?.HasFormat == true;
        WriteButton.ToolTip = row?.HasFormat == true ? "Confirm this write to the selected group." :
            "Select a group address with a compatible datapoint type and value format.";
        if (_wasBusy == IsBusy) return;
        _wasBusy = IsBusy;
        _workChanged?.Invoke();
    }

    private void Filter(GroupAddress? group)
    {
        var query = Find.Text.Trim();
        var rows = _rows.Values.Where(r => (Watched.IsChecked != true || _watched.Contains(r.Group.Id)) &&
            (query.Length == 0 || $"{r.Address} {r.Name} {r.Type}".Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(r => r.Number).ToArray();
        Groups.ItemsSource = rows;
        Groups.SelectedItem = rows.FirstOrDefault(r => r.Group == group) ?? rows.FirstOrDefault();
    }

    private void FindChanged(object sender, RoutedEventArgs e)
    {
        if (_site != null) Filter(CurrentRow?.Group);
    }

    internal void Watch(GroupAddress group)
    {
        if (group.ParentInstallation != _site) return;
        _watched.Add(group.Id);
        Find.Clear();
        Watched.IsChecked = true;
        Filter(group);
        if (CurrentRow != null) Groups.ScrollIntoView(CurrentRow);
    }

    private void Toggle(object sender, RoutedEventArgs e)
    {
        if (CurrentRow is not { } row) return;
        if (!_watched.Add(row.Group.Id)) _watched.Remove(row.Group.Id);
        Filter(row.Group);
        Buttons();
    }

    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Input == null) return;
        Input.ItemsSource = _values?.Choices(CurrentRow?.Dpt);
        Input.Text = "";
        _dirty = true;
        Buttons();
        Render();
    }

    /// <summary>Takes over the last values that another one has.</summary>
    internal void TakeFrom(LiveDiagnostics other)
    {
        if (other._site != _site) return;
        foreach (var (number, row) in _rows)
            if (other._rows.GetValueOrDefault(number)?.Last is { } last) row.Update(last);
        _dirty = true;
        Render();
    }

    internal bool For(Installation installation) => _site == installation;
    internal string Latest(ushort address) => _rows.GetValueOrDefault(address)?.Last?.Value ?? "";

    // The monitor already dispatches and deduplicates telegrams. Keep the latest value and a short window of traffic counts.
    internal void Observe(Heard heard)
    {
        if (_site == null || _model?.Version != _version || _bus?.Info.IsOn != true || _bus.Link != _link || heard.Time < _since ||
            heard.Monitor is { Telegram: null } || heard.Telegram.IsFailed) return;
        var t = heard.Telegram;
        if (_traffic.Count >= 10000) _traffic.Dequeue();
        _traffic.Enqueue((heard.Time, t.Source, t.IsGroupValue ? t.Destination : null));
        if (!t.IsGroupValue || t.Value is not { Length: > 0 } bytes || !_rows.TryGetValue(t.Destination, out var row)) return;
        string text;
        try { text = _values!.Text(row.Dpt, bytes, t.IsShortValue); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { text = "$" + Convert.ToHexString(bytes); }
        var sample = new Observation(heard.Time, KnxAddress.Individual(t.Source), t.Text, text);
        row.Update(sample);
        ShowValue?.Invoke(row.Number, text);
        if (row == CurrentRow) _dirty = true;
    }

    internal void Render()
    {
        if (!_visible) return;
        var cutoff = DateTime.Now.AddSeconds(-10);
        var expired = false;
        while (_traffic.TryPeek(out var oldest) && oldest.At < cutoff) { _traffic.Dequeue(); expired = true; }
        if (expired || _traffic.Count != 0 || _dirty)
        {
            Traffic.Text = $"{_traffic.Count / 10.0:0.0} telegrams/s";
            Talkers.ItemsSource = _traffic.GroupBy(t => t.Source).Select(g =>
                new ActiveSource(KnxAddress.Individual(g.Key), _names.GetValueOrDefault(g.Key, "—"), g.Count()))
                .OrderByDescending(t => t.Count).Take(20).ToArray();
            var counts = _traffic.Where(t => t.Group.HasValue).GroupBy(t => t.Group!.Value).ToDictionary(g => g.Key, g => g.Count());
            foreach (var row in _rows.Values) row.Count = counts.GetValueOrDefault(row.Number);
        }
        if (!_dirty) return;
        _dirty = false;
        var selected = CurrentRow;
        Title.Text = selected == null ? "Select an address" : $"{selected.Address}   {selected.Name}    /    {selected.Code}";
        Title.ToolTip = selected?.Type;
        Current.Text = selected?.Value ?? "—";
    }

    private void ConnectBus(object sender, RoutedEventArgs e) => Connect?.Invoke();
    private void GoToGroup(object sender, RoutedEventArgs e) { if (CurrentRow is { } row) Visit?.Invoke(row.Group); }
    private void Read(object sender, RoutedEventArgs e) => Request(false);
    private void Write(object sender, RoutedEventArgs e) => Request(true);

    private async void Request(bool write)
    {
        if (CurrentRow is not { } row || _link is not { } link || _operation != null || _bus == null ||
            !(write ? WriteButton : ReadButton).IsEnabled) return;
        using var run = _operation = new();
        bool Valid() => run == _operation && CurrentRow == row && _model?.Version == _version &&
            _bus?.Link == link && _bus.Info is { CanSend: true };
        Buttons();
        try
        {
            if (!Valid()) return;
            if (write)
            {
                var text = Input.Text.Trim();
                if (text.Length == 0 || text.StartsWith('$') || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    throw new ValueException("Enter a value for the selected datapoint type.");
                var (bytes, small) = _values!.Value(row.Dpt, text);
                var value = _values.Text(row.Dpt, bytes, small);
                if (MessageBox.Show(Window.GetWindow(this), $"Send {value} to {row.Address}  {row.Name} ({row.Type})?",
                    "Confirm group write", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
                if (!Valid()) { Status.Text = "Target or connection changed. Write canceled."; return; }
                var ok = await link.Send(Telegram.ToGroup(Service.GroupValueWrite, row.Number, bytes, small), run.Token);
                if (run == _operation) Status.Text = $"{row.Address}    /    {(ok ? "Write confirmed" : "No confirmation")}    /    {value}";
            }
            else
            {
                Status.Text = $"Reading {row.Address}…";
                var answer = await link.ReadGroup(row.Number, cancel: run.Token);
                if (run == _operation) Status.Text = $"{row.Address}    /    " + (answer?.Value is { } bytes
                    ? _values!.Text(row.Dpt, bytes, answer.IsShortValue) : "No response");
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (run == _operation) Status.Text = ex.Message; }
        finally { if (run == _operation) { _operation = null; Buttons(); } }
    }
}
