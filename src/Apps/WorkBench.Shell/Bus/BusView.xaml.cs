using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Which telegrams the monitor is for.</summary>
internal enum MonitorMode
{
    /// <summary>Those to group addresses.</summary>
    Groups,
    /// <summary>All of them, as they come from the interface.</summary>
    Bus,
    /// <summary>What this program does on the bus itself, and what it is told.</summary>
    Own,
}

/// <summary>The monitor of the bus: the telegrams in a table, and what can be done with one group address.</summary>
public sealed partial class BusView : UserControl
{
    private static readonly ColumnSet Set = new("Telegrams", BusLine.Columns);

    // Each station has one of its own, for the last of the former may still come when there is another already.
    private ConcurrentQueue<Heard> _new = new();
    private Action<Heard>? _hear;
    private readonly ObservableCollection<BusLine> _shown = [];
    // All that can be shown, also what the filter keeps away.
    private readonly Queue<BusLine> _all = new();
    private readonly HashSet<DataGridRow> _rows = [];
    private readonly Dictionary<ushort, BusLine> _last = [];
    private readonly List<(DateTime Time, string Text)> _changes = [];
    private DateTime? _first, _before;
    private IBusStation? _station;
    private BusState _was;
    private int _isTaking, _sent, _received;
    private long _known, _saved;
    private string[] _words = [];
    private MonitorMode _mode;
    private bool _isStopped, _isRecord, _hidesFunctions;

    public BusView()
    {
        InitializeComponent();
        ShowColumns();
        GridColumns.ChooseColumnsAtHeadings(Telegrams, () => Set, ShowColumns);
        // The settings outlive the window, so they must not hold it.
        Preferences? settings = null;
        Loaded += (_, _) =>
        {
            if (settings != null) settings.Changed -= Restyle;
            (settings = Preferences.Current).Changed += Restyle;
            Restyle();
        };
        Unloaded += (_, _) => { if (settings != null) settings.Changed -= Restyle; settings = null; };
        Looks.Follow(this, _ => { GridColumns.Resize(Telegrams); Restyle(); });
        ShowMode();
        ShowState();
    }

    internal BusNames Names { get; } = new();
    internal IReadOnlyList<BusLine> Selected => [.. Telegrams.SelectedItems.Cast<BusLine>().OrderBy(l => l.Heard.Number)];
    /// <summary>What is seen now.</summary>
    internal IReadOnlyList<BusLine> Lines => _shown;

    /// <summary>What the window does for this page.</summary>
    internal Action? Connecting { get; set; }
    internal Action? Disconnecting { get; set; }
    /// <summary>Turns on or off that nothing is sent.</summary>
    internal Func<bool, bool>? Listening { get; set; }
    /// <summary>Does something with the bus, and shows what goes wrong with it.</summary>
    internal Action<Func<BusLink, Task>> Do { get; set; } = _ => { };
    internal Action? Opening { get; set; }
    /// <summary>Asks for a file and writes telegrams into it. It gives false when the user did not want to.</summary>
    internal Func<IReadOnlyList<Heard>, bool>? Saving { get; set; }
    /// <summary>Told when the user has chosen a telegram.</summary>
    internal Action? Picked { get; set; }
    /// <summary>Whether this is the one that writes what is heard into a file. There may be several monitors, and one file is enough.</summary>
    internal bool IsRecorder { get; set; }

    internal IBusStation? Station
    {
        get => _station;
        set
        {
            StopSending();
            if (_station != null) { _station.Heard -= _hear; _station.Changed -= Change; }
            _station = value;
            (_known, _saved, _isTaking, _sent, _received, _first, _before) = (0, 0, 0, 0, 0, null, null);
            _all.Clear();
            _last.Clear();
            _changes.Clear();
            EndRecord();
            var queue = _new = new();
            _was = value?.Info.State ?? BusState.Off;
            if (value != null)
            {
                value.Heard += _hear = h => { queue.Enqueue(h); if (queue == _new && Interlocked.Exchange(ref _isTaking, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, Take); };
                value.Changed += Change;
                // What comes from now on is in the queue, or in both.
                foreach (var h in value.Last) Keep(h);
            }
            Sift();
            ShowState();
        }
    }

    // ------------------------------------------------------------ what it is for

    /// <summary>Which telegrams it shows.</summary>
    internal MonitorMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            ShowMode();
            Sift();
        }
    }

    private static Visibility If(bool isSo) => isSo ? Visibility.Visible : Visibility.Collapsed;

    private void ShowMode()
    {
        var hasFunctions = _mode == MonitorMode.Groups && !_isRecord;
        FunctionsButton.Visibility = If(hasFunctions);
        FunctionsButton.IsOn = !_hidesFunctions;
        One.Visibility = If(hasFunctions && !_hidesFunctions);
        ReplayButton.Visibility = If(_mode == MonitorMode.Groups || _isRecord);
        Interfaces.Visibility = If(_mode == MonitorMode.Own);
        foreach (var e in new UIElement[] { StartButton, StopButton, ClearButton, OpenButton, ConnectButton, ListenBox, State }) e.Visibility = If(!_isRecord);
        ShowHint();
        ShowActivity();
    }

    private void ShowHint() => Hint.Visibility = If(_mode == MonitorMode.Bus && !_isRecord && _station?.Info is not { IsBusMonitor: true });

    private void ToggleFunctions(object sender, RoutedEventArgs e) { _hidesFunctions = !_hidesFunctions; ShowMode(); }

    /// <summary>The interface as a row, with what went through it.</summary>
    private sealed record Activity(string Name, string Address, string State, int Sent, int Received, string Last);

    private void ShowActivity()
    {
        if (_mode != MonitorMode.Own) return;
        var i = _station?.Info ?? BusInfo.None;
        var state = i.State switch { BusState.On => i.IsBusMonitor ? "Bus monitor" : i.ListensOnly ? "Listen only" : "Connected", BusState.Connecting => "Connecting…", _ => "Lost" };
        Interfaces.ItemsSource = i.State == BusState.Off ? null :
            new[] { new Activity(i.Way?.Name ?? "", i.IsOn ? KnxAddress.Individual(i.Address) : "", state, _sent, _received, _before is { } last ? last.ToString("T", CultureInfo.CurrentCulture) : "–") };
    }

    // ------------------------------------------------------------ the connection

    private void Change(BusInfo info) => Dispatcher.BeginInvoke(() =>
    {
        if (info.State != _was)
        {
            _was = info.State;
            var text = info.State switch
            {
                BusState.On => $"Connected to {info.Way?.Name} as {KnxAddress.Individual(info.Address)}",
                BusState.Lost => $"The connection is lost{(info.Error is { } e ? $": {e}" : "")}",
                BusState.Off => "Disconnected",
                _ => "",
            };
            if (text.Length > 0) _changes.Add((DateTime.Now, text));
        }
        ShowState();
    });

    private void ShowState()
    {
        var info = _station?.Info ?? BusInfo.None;
        State.Text = TextOf(info);
        State.Ink = info.State == BusState.Lost ? Palette.Error : SystemColors.ControlTextBrushKey;
        ConnectButton.Content = info.State == BusState.Off ? "_Connect…" : "Dis_connect";
        var canAsk = info.CanSend;
        ListenBox.IsChecked = info.ListensOnly;
        ReadButton.IsEnabled = WriteButton.IsEnabled = canAsk;
        WriteButton.Content = _sending == null ? "_Write" : "_Stop sending";
        StartButton.IsEnabled = _isStopped || info.State == BusState.Off;
        StopButton.IsEnabled = !_isStopped && info.State != BusState.Off;
        ReplayButton.IsEnabled = _replaying == null && (_isRecord || canAsk);
        // There is no way to send it any more.
        if (!_isRecord && !canAsk) StopSending();
        ShowHint();
        ShowActivity();
    }

    internal static string TextOf(BusInfo i) => i.State switch
    {
        BusState.On => i.IsBusMonitor ? $"{i.Way?.Name} (bus monitor, raw TP1)" : $"{i.Way?.Name} as {KnxAddress.Individual(i.Address)}{(i.ListensOnly ? ", listen only" : "")}",
        BusState.Connecting => $"Connecting to {i.Way?.Name}…",
        BusState.Lost => $"The connection to {i.Way?.Name} is lost, and is tried again{(i.Error is { } e ? $": {e}" : "")}",
        _ => "No connection to the bus",
    };

    /// <summary>Shows telegrams of a file, and nothing to do with the bus.</summary>
    internal void ShowRecord(IReadOnlyList<Heard> all, ProjectWorkspace? model)
    {
        Names.Use(model);
        (_isRecord, _mode) = (true, MonitorMode.Bus);
        foreach (var h in all) Keep(h);
        Follow.IsChecked = false;
        ShowMode();
        Sift();
        ShowState();
    }

    // The box shows what is, and not what was wanted.
    private void ListenOnly(object sender, RoutedEventArgs e) { Listening?.Invoke(ListenBox.IsChecked == true); ShowState(); }

    private void Connect(object sender, RoutedEventArgs e) { if (_station?.Info.State is null or BusState.Off) Connecting?.Invoke(); else Disconnecting?.Invoke(); }

    private void Start(object sender, RoutedEventArgs e)
    {
        _isStopped = false;
        Sift();
        ShowState();
        if (_station?.Info.State is null or BusState.Off) Connecting?.Invoke();
    }

    private void Stop(object sender, RoutedEventArgs e) { _isStopped = true; ShowState(); }

    // ------------------------------------------------------------ telegrams

    private BusLine? Keep(Heard h)
    {
        if (h.Number <= _known) return null;
        _known = h.Number;
        var line = new BusLine(h, Names) { First = _first ??= h.Time, Before = _before ?? h.Time };
        _before = h.Time;
        if (h.Telegram.IsOwn) _sent++; else _received++;
        if (!line.IsRawMonitor && line.Telegram is { IsGroupValue: true, IsOwn: false, Value: not null } t) _last[t.Destination] = line;
        _all.Enqueue(line);
        if (_all.Count > BusMemory.Most && _all.Dequeue() is var old && _shown.Count > 0 && _shown[0] == old) _shown.RemoveAt(0);
        return line;
    }

    internal event Action<Heard>? Received;

    private void Take()
    {
        _isTaking = 0;
        var isMore = false;
        // Not too many at once, so that the keys are still heard.
        for (var n = 0; _new.TryDequeue(out var h); n++)
        {
            if (Keep(h) is { } line)
            {
                Received?.Invoke(h);
                if (IsRecorder) Record(h);
                if (!_isStopped && IsWanted(line)) { _shown.Add(line); isMore = true; }
            }
            if (n < 500) continue;
            if (Interlocked.Exchange(ref _isTaking, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, Take);
            break;
        }
        if (isMore) ShowLast();
        ShowCount();
        ShowLastValue();
        ShowActivity();
    }

    private void ShowCount() => Count.Text = _shown.Count == _all.Count ? $"{_all.Count} telegrams" : $"{_shown.Count} of {_all.Count} telegrams";
    private void ShowLast() { if (Follow.IsChecked == true && _shown.Count > 0) Telegrams.ScrollIntoView(_shown[^1]); }

    private bool IsWanted(BusLine l) => l.Matches(_words) && _mode switch
    {
        MonitorMode.Groups => !l.IsRawMonitor && l.Telegram.IsGroupValue,
        MonitorMode.Own => !l.IsRawMonitor && (l.Telegram.IsOwn || !l.Telegram.IsGroup && l.Telegram.Destination == _station?.Info.Address),
        _ => true,
    };

    /// <summary>Shows what is in the filter now.</summary>
    private void Sift()
    {
        var was = Telegrams.SelectedItem;
        _shown.Clear();
        foreach (var l in _all) if (IsWanted(l)) _shown.Add(l);
        if (was != null && _shown.Contains(was)) Telegrams.SelectedItem = was;
        ShowLast();
        ShowCount();
    }

    private void FilterTyped(object sender, TextChangedEventArgs e) { _words = Filter.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries); Sift(); }
    private void ToggleFollow(object sender, RoutedEventArgs e) => ShowLast();

    private Window? Around => Window.GetWindow(this);
    private bool Asks(string text, string title) => MessageBox.Show(Around!, text, title, MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;

    private void Clear(object sender, RoutedEventArgs e)
    {
        var count = _all.Count(l => l.Number > _saved);
        if (count > 0 && Preferences.Current.WarnOnClear && _record == null && !Asks($"{count} telegrams are in no file yet. They go from the list now.", "Clear the telegrams")) return;
        _all.Clear();
        _shown.Clear();
        _changes.Clear();
        (_first, _before) = (null, null);
        ShowCount();
    }

    /// <summary>The project is another one, or has changed.</summary>
    internal void Renew(ProjectWorkspace? model)
    {
        if (model == null) StopSending();
        if (!Names.Use(model)) return;
        foreach (var l in _all) l.Renew();
        foreach (var row in _rows) Paint(row);
        About.Text = "";
        Describe();
    }

    private void Chosen(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Telegrams) return;
        if (Telegrams.SelectedItem is BusLine line)
        {
            // Who looks at a line does not want it to run away.
            if (line != _shown[^1]) Follow.IsChecked = false;
            if (line is { IsRawMonitor: false, Telegram.IsGroupValue: true }) Address.Text = line.To;
        }
        Picked?.Invoke();
    }

    // ------------------------------------------------------------ how they look

    private void ShowColumns()
    {
        if (GridColumns.Fill(Telegrams, Set, canEdit: false) || Telegrams.ItemsSource == null) Telegrams.ItemsSource = _shown;
    }

    /// <summary>The settings of the monitor may have changed.</summary>
    private void Restyle()
    {
        ShowColumns();
        foreach (var l in _shown) l.Renew();
        foreach (var row in _rows) Paint(row);
        if (Preferences.Current.RecordFolder.Length == 0) EndRecord();
    }

    private void RowComes(object? sender, DataGridRowEventArgs e) { _rows.Add(e.Row); Paint(e.Row); }
    private void RowGoes(object? sender, DataGridRowEventArgs e) => _rows.Remove(e.Row);

    private static void Paint(DataGridRow row)
    {
        if (row.Item is not BusLine line) return;
        if (line.Colour is { } back) row.Background = back; else row.ClearValue(BackgroundProperty);
        if (line.IsFailed) row.Ink = Palette.Error; else if (line.IsOwn) row.Ink = Palette.Own; else row.ClearValue(ForegroundProperty);
    }

    private static readonly Choice[] Times = [new("Time", "Time of day"), new("Date", "Date and time"), new("First", "Since the first telegram"), new("Before", "Since the telegram before it")];
    private static readonly Choice[] Colours =
    [
        new("", "None"), new("#FFF0A8", "Yellow"), new("#FFD9A8", "Orange"), new("#FAD7CD", "Light red"), new("#F6B9AE", "Red"),
        new("#D5EFC9", "Green"), new("#CFE4FA", "Blue"), new("#E6D7F5", "Violet"), new("#E2E2E2", "Grey"),
    ];

    private void Options(object sender, RoutedEventArgs e) => new FormWindow(Around, OptionsForm()).ShowDialog();

    internal static Form OptionsForm()
    {
        var p = Preferences.Current;
        var time = Form.Choice("Time", Times, Times.Any(t => t.Value == p.MonitorTime) ? p.MonitorTime : "Time");
        var warn = Form.Check("Ask before telegrams are cleared that are in no file", p.WarnOnClear);
        var folder = Form.Text("Record into the folder", p.RecordFolder);
        var marks = Enum.GetValues<LineMark>().Where(m => m != LineMark.None)
            .Select(m => (Mark: m, Line: Form.Choice(BusLine.TextOf(m), Colours, Colours.Any(c => c.Value == BusLine.ColourOf(m)) ? BusLine.ColourOf(m) : ""))).ToList();
        return new("Options of the monitor", "OK",
        [
            time, warn, folder, Form.Note("All that is heard is written into a file there while it comes. When the folder is empty, nothing is written."),
            Form.Note("Colours of telegrams. When several fit, the first of them counts."), .. marks.Select(m => m.Line),
        ], () =>
        {
            var path = folder.Value.Trim();
            if (path.Length > 0)
            {
                if (!Path.IsPathFullyQualified(path)) throw new ValueException($"{path} is not the whole path of a folder.");
                Directory.CreateDirectory(path);
            }
            (p.MonitorTime, p.WarnOnClear, p.RecordFolder) = (time.Value, warn.Value == warn.On, path);
            foreach (var (mark, line) in marks) if (line.Value != BusLine.ColourOf(mark)) p.MonitorColours[$"{mark}"] = line.Value;
            p.Save();
            return [];
        });
    }

    // ------------------------------------------------------------ files and paper

    private void Open(object sender, RoutedEventArgs e) => Opening?.Invoke();

    private void Save(object sender, RoutedEventArgs e)
    {
        if (_shown.Count == 0) return;
        var last = _shown[^1].Number;
        if (Saving?.Invoke([.. _shown.Select(l => l.Heard)]) == true && _shown.Count == _all.Count) _saved = Math.Max(_saved, last);
    }

    private BusRecord.Running? _record;

    /// <summary>Writes a telegram into the file of this connection, when the user wants one.</summary>
    private void Record(Heard h)
    {
        var folder = Preferences.Current.RecordFolder;
        if (folder.Length == 0) return;
        try
        {
            if (_record == null)
            {
                Directory.CreateDirectory(folder);
                var name = $"telegrams {DateTime.Now:yyyy-MM-dd HH-mm-ss}";
                var path = Path.Combine(folder, name + ".xml");
                for (var n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{name} ({n}).xml");
                _record = new(path);
                Log.Write("Bus", "INFO", $"Telegrams are written into {path}.");
            }
            _record.Add(h);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It would fail with the next one too.
            EndRecord();
            Preferences.Current.RecordFolder = "";
            Log.Write("Bus", "ERROR", $"Telegrams cannot be written into {folder} any more: {e.Message}");
        }
    }

    private void EndRecord() { _record?.Dispose(); _record = null; }

    /// <summary>What a table on paper can hold and still be read.</summary>
    private const int MostOnPaper = 2000;

    private void Print(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<BusLine> lines = Selected.Count > 1 ? Selected : [.. _shown];
        if (lines.Count > 0) new SheetsWindow(Around, "Telegrams", page => OnPaper(page, lines)).ShowDialog();
    }

    private static System.Windows.Documents.FlowDocument OnPaper(Size page, IReadOnlyList<BusLine> lines)
    {
        var s = new Sheets(page);
        s.Head("Telegrams", 0);
        s.Text($"{lines[0].Heard.Time.ToString("G", CultureInfo.CurrentCulture)} – {lines[^1].Heard.Time.ToString("G", CultureInfo.CurrentCulture)}, {lines.Count} telegrams{(lines.Count > MostOnPaper ? $". Only the last {MostOnPaper} are here." : "")}");
        s.Table([1, .8, 1.6, .8, 2, 1, 1.6], ["Time", "Source", "Name", "Destination", "Name", "Type", "Info"],
            lines.Skip(lines.Count - MostOnPaper).Select(l => new[] { l.When, l.From, l.FromName, l.To, l.ToName, l.What, l.Info }));
        return s.Document;
    }

    private void CountUp(object sender, RoutedEventArgs e) => ShowStatistics();

    /// <summary>Counts the telegrams that are shown.</summary>
    internal void ShowStatistics() => new SheetsWindow(Around, "Statistics of the telegrams", new BusStatistics([.. _shown], Names, [.. _changes]).Document).ShowDialog();

    // ------------------------------------------------------------ one group address

    private ushort? Typed => KnxAddress.TryGroup(Address.Text, out var a) && a > 0 ? a : null;
    private string Title(ushort a) => $"{Names.Text(a)} {Names.NameOfGroup(a)}".TrimEnd();
    private BusValues Values => Names.Values ?? BusNames.Raw;
    private string? _usualType;

    private void AddressTyped(object sender, TextChangedEventArgs e) { _usualType = null; Describe(); }

    private void Describe()
    {
        var types = Names.Model is { } m ? Workbench.Types(m) : [];
        if (!ReferenceEquals(Type.ItemsSource, types)) { Type.ItemsSource = types; _usualType = null; }
        // The type of the address is the usual one. What the user has chosen instead stays for as long as the address does.
        var usual = (Typed is { } a ? Names.TypeOf(a) : null) ?? "";
        if (usual != _usualType) { _usualType = usual; Type.SelectedItem = types.FirstOrDefault(t => t.Value == usual); }
        About.Text = Typed is { } b ? string.Join(", ", new[] { Names.NameOfGroup(b), Names.Group(b)?.DatapointTypeObject is { } t ? Tables.NameOf(t) : "" }.Where(x => x.Length > 0)) : "";
        ShowChoices();
    }

    private string? ChosenType => Type.SelectedItem is Choice { Value.Length: > 0 } c ? c.Value : null;
    private void TypeChosen(object sender, SelectionChangedEventArgs e) { if (e.OriginalSource == Type) ShowChoices(); }

    private void ShowChoices()
    {
        var choices = Names.Values?.Choices(ChosenType) ?? [];
        if (!choices.SequenceEqual(Value.Items.Cast<string>())) { var text = Value.Text; Value.ItemsSource = choices; Value.Text = text; }
        ShowLastValue();
    }

    private void ShowLastValue() => LastValue.Text = Typed is { } a && _last.TryGetValue(a, out var line)
        ? $"Last received: {(Hexadecimal.IsChecked == true ? $"${Convert.ToHexString(line.Telegram.Value!)}" : Names.Value(line.Telegram, ChosenType))} ({line.Time[..8]}, {line.From})" : "";

    /// <summary>Lets the user choose a group address of the project, and gives it back.</summary>
    internal Action<Action<ushort>>? Picking { get; set; }

    private void PickAddress(object sender, RoutedEventArgs e) => Picking?.Invoke(g => { Address.Text = Names.Text(g); Address.Focus(); });

    private void AddressKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && ReadButton.IsEnabled) { e.Handled = true; Read(sender, e); } }
    private void ValueKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && WriteButton.IsEnabled && _sending == null && !Value.IsDropDownOpen) { e.Handled = true; Write(sender, e); } }

    private ushort Wanted => Typed ?? throw new ValueException("Type a group address first, like 1/0/1.");
    private void Read(object sender, RoutedEventArgs e) => Do(async link => { var a = Wanted; About.Text = await ReadOne(link, a); });

    /// <summary>Reads one, and tells the answer in words.</summary>
    internal async Task<string> ReadOne(BusLink link, ushort address)
    {
        About.Text = $"{Title(address)}: …";
        var answer = await Task.Run(() => link.ReadGroup(address));
        return $"{Title(address)}: {(answer == null ? "no answer" : Names.Value(answer, address == Typed ? ChosenType : Names.TypeOf(address)))}";
    }

    /// <summary>The bytes of what is typed as a value, and whether they go within the first ones of a telegram.</summary>
    private (byte[] Value, bool IsShort) Bytes(bool isHexadecimal)
    {
        var text = Value.Text.Trim();
        if (isHexadecimal && !text.StartsWith('$') && !text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            text = text.Replace(" ", "", StringComparison.Ordinal);
            text = $"${(text.Length % 2 == 1 ? "0" : "")}{text}";
        }
        var (value, isShort) = Values.Value(ChosenType, text);
        return (value, isShort || value is [< 64] && Values.IsShort(ChosenType) == true);
    }

    private void ToggleHexadecimal(object sender, RoutedEventArgs e)
    {
        var isNow = Hexadecimal.IsChecked == true;
        if (Value.Text.Trim().Length > 0)
            try { var (bytes, isShort) = Bytes(!isNow); Value.Text = isNow ? Convert.ToHexString(bytes) : Values.Text(ChosenType, bytes, isShort); }
            catch (ValueException) { }
        if (isNow) Value.SetResourceReference(FontFamilyProperty, Letters.CodeFont); else Value.ClearValue(FontFamilyProperty);
        ShowLastValue();
    }

    // ------------------------------------------------------------ sending

    private CancellationTokenSource? _sending, _replaying;

    /// <summary>Ends what is sent again and again, or later.</summary>
    internal void StopSending() { _sending?.Cancel(); _replaying?.Cancel(); }

    private TimeSpan DelayTime => double.TryParse(Delay.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var s) && s is >= 0 and <= 86400
        ? TimeSpan.FromSeconds(s) : throw new ValueException("The delay is a number of seconds, up to 86400.");

    private void Write(object sender, RoutedEventArgs e)
    {
        if (_sending != null) { _sending.Cancel(); return; }
        Do(async link =>
        {
            var a = Wanted;
            var (value, isShort) = Bytes(Hexadecimal.IsChecked == true);
            var (delay, isAgain) = (DelayTime, Cyclic.IsChecked == true);
            if (isAgain && delay < TimeSpan.FromSeconds(1)) throw new ValueException("To send a value cyclically, give a delay of 1 second or more.");
            var t = Telegram.ToGroup(Service.GroupValueWrite, a, value, isShort);
            var name = $"{Title(a)}: {Names.Value(t, ChosenType)}";
            async Task<string> Send() => await Task.Run(() => link.Send(t)) ? $"{name} was written" : $"{Title(a)}: nobody has confirmed it";
            if (delay == TimeSpan.Zero) { About.Text = await Send(); return; }
            using var stop = _sending = new CancellationTokenSource();
            ShowState();
            try
            {
                if (!isAgain)
                {
                    About.Text = $"{name} is sent in {delay.TotalSeconds:0.#} s";
                    await Task.Delay(delay, stop.Token);
                    About.Text = await Send();
                    return;
                }
                for (var n = 1; ; n++)
                {
                    await Send();
                    About.Text = $"{name} is sent every {delay.TotalSeconds:0.#} s, {n} times so far";
                    await Task.Delay(delay, stop.Token);
                }
            }
            catch (OperationCanceledException) { About.Text = $"{name} is not sent any more"; }
            finally { _sending = null; ShowState(); }
        });
    }

    /// <summary>The telegrams that can be sent again: those with or for values, each once.</summary>
    private static List<BusLine> Repeatable(IEnumerable<BusLine> lines) =>
        [.. lines.Where(l => l is { IsRawMonitor: false, Telegram: { IsGroupValue: true, IsRepeated: false, IsFailed: false } }).OrderBy(l => l.Number)];

    private void Replay(object sender, RoutedEventArgs e)
    {
        var all = Repeatable(Selected.Count > 1 ? Selected : _shown);
        if (_replaying != null || all.Count == 0) return;
        var time = all[^1].Heard.Time - all[0].Heard.Time;
        if (!Asks($"{all.Count} telegrams are sent to the bus again, in {BusStatistics.Long(time)}. Real lights, blinds and heating do what they are told.", "Replay the telegrams")) return;
        Do(async link =>
        {
            using var stop = _replaying = new CancellationTokenSource();
            StopReplayButton.Visibility = Visibility.Visible;
            ReplayButton.IsEnabled = false;
            try
            {
                for (var i = 0; i < all.Count; i++)
                {
                    if (i > 0 && all[i].Heard.Time - all[i - 1].Heard.Time is { Ticks: > 0 } gap) await Task.Delay(gap, stop.Token);
                    stop.Token.ThrowIfCancellationRequested();
                    var t = all[i].Telegram;
                    await Task.Run(() => link.Send(Telegram.ToGroup(t.Service!.Value, t.Destination, t.Value, t.IsShortValue)));
                    StopReplayButton.Content = $"Stop Replay ({i + 1} of {all.Count})";
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                _replaying = null;
                (StopReplayButton.Visibility, StopReplayButton.Content) = (Visibility.Collapsed, "Stop Replay");
                ShowState();
            }
        });
    }

    private void StopReplay(object sender, RoutedEventArgs e) => _replaying?.Cancel();
}
