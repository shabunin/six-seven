using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>Shows what a monitor has recorded in a table. That for group addresses can read and write one of them too.</summary>
public sealed partial class BusView : UserControl
{
    private readonly Recording _recording;
    private ColumnSet _set;
    private readonly Monitors? _monitors;
    // What the filter lets through.
    private readonly ObservableCollection<BusLine> _shown = [];
    private readonly HashSet<DataGridRow> _rows = [];
    private string[] _words = [];
    // The telegrams among those that are shown.
    private int _count;
    private bool _isMore, _hidesFunctions;

    /// <param name="monitors">Null for telegrams that are from a file: with them there is nothing to do on the bus.</param>
    internal BusView(Recording recording, Monitors? monitors = null)
    {
        (_recording, _monitors, _set) = (recording, monitors, ColumnsOf(recording));
        InitializeComponent();
        ShowColumns();
        GridColumns.ChooseColumnsAtHeadings(Telegrams, () => _set, ShowColumns);
        // The settings outlive the window, so they must not hold it.
        Preferences? settings = null;
        Loaded += (_, _) =>
        {
            if (settings != null) settings.Changed -= Restyle;
            (settings = Preferences.Current).Changed += Restyle;
            Restyle();
            // A table that nobody sees does not roll, and its telegrams go on.
            ShowLast();
        };
        Unloaded += (_, _) => { if (settings != null) settings.Changed -= Restyle; settings = null; };
        Looks.Follow(this, _ => { GridColumns.Resize(Telegrams); Restyle(); });
        recording.Added += Take;
        recording.Answered += Renew;
        recording.Cleared += Sift;
        if (monitors != null) { monitors.Changed += Follows; monitors.Renamed += Rename; }
        if (Mode == MonitorMode.Bus)
        {
            // When nothing comes any more, that has to be seen too.
            var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            clock.Tick += (_, _) => ShowLoad();
            Loaded += (_, _) => clock.Start();
            Unloaded += (_, _) => clock.Stop();
        }
        ShowMode();
        Sift();
        ShowState();
    }

    /// <summary>It is not needed any more. The recording goes on.</summary>
    internal void Close()
    {
        StopSending();
        _recording.Added -= Take;
        _recording.Answered -= Renew;
        _recording.Cleared -= Sift;
        if (_monitors != null) { _monitors.Changed -= Follows; _monitors.Renamed -= Rename; }
        Followed?.Leave();
    }

    /// <summary>The columns for what a recording has.</summary>
    private static ColumnSet ColumnsOf(Recording r)
    {
        var (title, columns) = (r as Conversation)?.Communication switch
        {
            CommunicationMode.Connection => ("Connection", BusLine.ConnectionColumns),
            CommunicationMode.Connectionless => ("Connectionless", BusLine.ConnectionlessColumns),
            CommunicationMode.Group or CommunicationMode.Broadcast => ("Group Address", BusLine.GroupColumns),
            _ => ("", BusLine.Columns),
        };
        return r.Mode == MonitorMode.Bus || r.Lines.Any(l => l.Heard.Monitor != null) ? new($"{title} Frames".TrimStart(), BusLine.WithAck(columns)) : new(title.Length > 0 ? title : "Telegrams", columns);
    }

    internal MonitorMode Mode => _recording.Mode;
    internal BusNames Names => _recording.Names;
    internal Recording Recording => _recording;
    /// <summary>What belongs together, when this is a window for that alone.</summary>
    private Conversation? Followed => _recording as Conversation;
    private bool IsFile => Mode == MonitorMode.File;
    /// <summary>It records what comes from the bus, and has not got it from elsewhere.</summary>
    private bool IsMonitor => Mode is MonitorMode.Groups or MonitorMode.Bus or MonitorMode.Own;
    private BusInfo Info => _monitors?.Info ?? BusInfo.None;
    internal IReadOnlyList<BusLine> Selected => [.. Telegrams.SelectedItems.Cast<BusLine>().OrderBy(l => l.Number)];
    /// <summary>The telegrams that are seen now.</summary>
    internal IReadOnlyList<BusLine> Lines => [.. _shown.Where(l => l.Cut == null)];

    /// <summary>What the window does for this page: it has the recording go on or end, and lets the user choose an interface below or above a button.</summary>
    internal Action? Starting { get; set; }
    internal Action? Stopping { get; set; }
    internal Action<FrameworkElement>? Choosing { get; set; }
    /// <summary>Turns on or off that nothing is sent.</summary>
    internal Func<bool, bool>? Listening { get; set; }
    /// <summary>Does something with the bus, and shows what goes wrong with it.</summary>
    internal Action<Func<BusLink, Task>> Do { get; set; } = _ => { };
    internal Action? Opening { get; set; }
    /// <summary>Asks for a file and writes telegrams into it, or into a table the rows that show them. It gives false when the user did not want to.</summary>
    internal Func<IReadOnlyList<RecordEntry>, IReadOnlyList<BusLine>, bool>? Saving { get; set; }
    /// <summary>Told when the user has chosen a telegram.</summary>
    internal Action? Picked { get; set; }

    // ------------------------------------------------------------ what it is for

    private static Visibility If(bool isSo) => isSo ? Visibility.Visible : Visibility.Collapsed;

    private void ShowMode()
    {
        var hasFunctions = Mode == MonitorMode.Groups;
        FunctionsButton.Visibility = If(hasFunctions);
        FunctionsButton.IsOn = !_hidesFunctions;
        One.Visibility = If(hasFunctions && !_hidesFunctions);
        ReplayButton.Visibility = If(hasFunctions || IsFile);
        Interfaces.Visibility = If(Mode == MonitorMode.Own);
        foreach (var e in new UIElement[] { StartButton, StopButton, ClearButton, OpenButton, InterfaceButton }) e.Visibility = If(IsMonitor);
        // The Bus Monitor sends nothing anyway.
        ListenBox.Visibility = If(IsMonitor && Mode != MonitorMode.Bus);
        State.Visibility = If(!IsFile);
    }

    private void ToggleFunctions(object sender, RoutedEventArgs e) { _hidesFunctions = !_hidesFunctions; ShowMode(); }

    // How much of the room the details have. The user can give them more or less.
    private GridLength _detailsHeight = new(4, GridUnitType.Star);

    /// <summary>Shows the details where the user wants them. As long as nobody has said so they need room for a few telegrams and for themselves.</summary>
    private void ShowDetails()
    {
        var isSeen = Preferences.Current.MonitorDetails ?? Place.ActualHeight >= Looks.Grow(280);
        DetailsButton.IsOn = isSeen;
        if (isSeen == (Details.Visibility == Visibility.Visible)) return;
        Details.Visibility = DetailsSplitter.Visibility = If(isSeen);
        if (isSeen) DetailsRow.Height = _detailsHeight; else (_detailsHeight, DetailsRow.Height) = (DetailsRow.Height, new(0));
        ShowChosen();
    }

    private void ShowChosen()
    {
        if (Details.Visibility == Visibility.Visible) Details.Show(Telegrams.SelectedItems.Count == 1 ? Telegrams.SelectedItem as BusLine : null, Names);
    }

    private void PlaceSized(object sender, SizeChangedEventArgs e) => ShowDetails();
    private void ToggleDetails(object sender, RoutedEventArgs e)
    {
        Preferences.Current.MonitorDetails = Details.Visibility != Visibility.Visible;
        Preferences.Current.Save();
    }

    /// <summary>The interface as a row, with what went through it.</summary>
    private sealed record Activity(string Name, string Address, string State, int Sent, int Received, string Last);

    private void ShowActivity()
    {
        if (Mode != MonitorMode.Own || _monitors is not { } m) return;
        var i = m.Info;
        var state = i.State switch { BusState.On => i.IsBusMonitor ? "Bus monitor" : i.ListensOnly ? "Listen only" : "Connected", BusState.Connecting => "Connecting…", _ => "Lost" };
        Interfaces.ItemsSource = i.State == BusState.Off ? null :
            new[] { new Activity(i.Way?.Name ?? "", i.IsOn ? KnxAddress.Individual(i.Address) : "", state, m.Sent, m.Got, m.Last is { } last ? last.ToString("T", CultureInfo.CurrentCulture) : "–") };
    }

    // ------------------------------------------------------------ the connection

    /// <summary>Something has come, or the connection is another one.</summary>
    private void Follows()
    {
        if (_isMore) ShowLast();
        _isMore = false;
        ShowCount();
        ShowLastValue();
        ShowState();
    }

    private void ShowState()
    {
        if (Followed is { } talk) { State.Text = talk.State; return; }
        var info = Info;
        var (isOff, isOfBus) = (info.State == BusState.Off, info is { State: not BusState.Off, Way.IsBusMonitor: true });
        State.Text = info.State switch
        {
            BusState.On => isOfBus ? "Connected (bus monitor mode)" : $"Connected as {KnxAddress.Individual(info.Address)}{(info.ListensOnly ? ", listen only" : "")}",
            BusState.Connecting => "Connecting…",
            BusState.Lost => LostText(info),
            _ => "No connection to the bus",
        };
        State.Ink = info.State == BusState.Lost ? Palette.Error : SystemColors.ControlTextBrushKey;
        var name = isOff ? "Select interface" : info.Way?.Name;
        // A sign in its name is no key for it.
        if (InterfaceButton.Content is not TextBlock { Text: var shown } || shown != name) InterfaceButton.Content = new TextBlock { Text = name };
        var canAsk = info.CanSend;
        ListenBox.IsChecked = info.ListensOnly;
        ReadButton.IsEnabled = WriteButton.IsEnabled = canAsk;
        WriteButton.Content = _sending == null ? "_Write" : "_Stop sending";
        // The Bus Monitor runs when the interface is there for it. The others run whenever they can, unless somebody has stopped them.
        StartButton.IsEnabled = Mode == MonitorMode.Bus ? !isOfBus : isOff || isOfBus || !_recording.IsWanted;
        StopButton.IsEnabled = Mode == MonitorMode.Bus ? isOfBus : !isOff && !isOfBus && _recording.IsWanted;
        ReplayButton.IsEnabled = _replaying == null && (IsFile || canAsk);
        // There is no way to send it any more.
        if (!IsFile && !canAsk) StopSending();
        Hint.Visibility = If(Mode == MonitorMode.Bus && !isOfBus);
        ShowActivity();
        ShowLoad();
    }

    private void ShowLoad()
    {
        Load.Visibility = If(Mode == MonitorMode.Bus && _recording.IsRunning);
        if (Load.Visibility == Visibility.Visible) Load.Text = $"Bus load {Math.Round(100 * _recording.Load.At(DateTime.Now))} %";
    }

    internal static string TextOf(BusInfo i) => i.State switch
    {
        BusState.On => i.IsBusMonitor ? $"{i.Way?.Name} (bus monitor mode)" : $"{i.Way?.Name} as {KnxAddress.Individual(i.Address)}{(i.ListensOnly ? ", listen only" : "")}",
        BusState.Connecting => $"Connecting to {i.Way?.Name}…",
        BusState.Lost => LostText(i),
        _ => "No connection to the bus",
    };

    /// <summary>The error is a whole sentence: that the connection was lost, or why it could not be made again.</summary>
    private static string LostText(BusInfo i) => $"{(i.Error ?? $"Connection to {i.Way?.Name} lost").TrimEnd('.')}. Reconnecting…";

    /// <summary>Shows the telegrams of a file, after those that are there already.</summary>
    internal void ShowRecord(IReadOnlyList<RecordEntry> all, ProjectWorkspace? model)
    {
        Names.Use(model);
        AutoScroll.IsChecked = false;
        foreach (var e in all)
            if (e.Heard is { } h) _recording.Add(h);
            else if (e.Cut is { } c) _recording.Add(c.Time, new(c.IsStart, c.IsStart && c.Connection is { } name ? $"Connected to {name}" : "", c.Connection, c.IsBusMonitor));
        _set = ColumnsOf(_recording);
        ShowColumns();
        ShowCount();
    }

    // The box shows what is, and not what was wanted.
    private void ListenOnly(object sender, RoutedEventArgs e) { Listening?.Invoke(ListenBox.IsChecked == true); ShowState(); }

    private void Choose(object sender, RoutedEventArgs e) => Choosing?.Invoke(InterfaceButton);
    private void Start(object sender, RoutedEventArgs e) => Starting?.Invoke();
    private void Stop(object sender, RoutedEventArgs e) => Stopping?.Invoke();

    // ------------------------------------------------------------ telegrams

    private void Take(BusLine line, BusLine? gone)
    {
        if (gone != null && _shown.Count > 0 && _shown[0] == gone) { _shown.RemoveAt(0); if (gone.Cut == null) _count--; }
        if (line.Matches(_words)) Show(line);
        // With a monitor this comes once for many of them.
        if (Followed != null && _monitors == null) ShowCount();
    }

    private void Show(BusLine line)
    {
        _shown.Add(line);
        if (line.Cut == null) _count++;
        _isMore = true;
    }

    /// <summary>The line looks different now that the answer to it is known. It may have what is searched only since then.</summary>
    private void Renew(BusLine line)
    {
        if (_shown is not [.., var last] || last != line)
        {
            if (_words.Length > 0 && line.Matches(_words)) Show(line);
            return;
        }
        foreach (var row in _rows) if (row.Item == line) Paint(row);
        if (Telegrams.SelectedItem == line) ShowChosen();
    }

    internal static string Some(int telegrams) => telegrams == 1 ? "1 telegram" : $"{telegrams} telegrams";
    private void ShowCount() => Count.Text = _count == _recording.Count ? Some(_count) : $"{_count} of {Some(_recording.Count)}";
    /// <summary>Before the table is there it would only roll some time later, when it may be somewhere else already.</summary>
    private void ShowLast() { if (IsLoaded && AutoScroll.IsChecked == true && _shown.Count > 0) Telegrams.ScrollIntoView(_shown[^1]); }

    /// <summary>Shows what is in the filter now.</summary>
    private void Sift()
    {
        var was = Telegrams.SelectedItem;
        _shown.Clear();
        _count = 0;
        foreach (var l in _recording.Lines) if (l.Matches(_words)) Show(l);
        if (was != null && _shown.Contains(was)) Telegrams.SelectedItem = was;
        _isMore = false;
        ShowLast();
        ShowCount();
    }

    private void FilterTyped(object sender, TextChangedEventArgs e) { _words = Filter.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries); Sift(); }
    private void ToggleAutoScroll(object sender, RoutedEventArgs e) => ShowLast();

    private Window? Around => Window.GetWindow(this);
    private bool Asks(string text, string title) => MessageBox.Show(Around!, text, title, MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;

    private void Clear(object sender, RoutedEventArgs e)
    {
        if (_recording.Unsaved is > 0 and var count && Preferences.Current.WarnOnClear && _monitors is not { IsWritten: true } && !Asks($"{Some(count)} {(count == 1 ? "is" : "are")} not saved and will be deleted.", "Clear telegrams")) return;
        _recording.Clear();
    }

    private void Rename()
    {
        if (!Names.HasProject) StopSending();
        // The rows of a monitor are renewed once for all who look at it.
        if (Followed != null) foreach (var l in _shown) l.Renew();
        foreach (var row in _rows) Paint(row);
        ShowChosen();
        About.Text = "";
        Describe();
    }

    private void Chosen(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Telegrams) return;
        if (Telegrams.SelectedItem is BusLine line)
        {
            // Who looks at a line does not want it to run away.
            if (line != _shown[^1]) AutoScroll.IsChecked = false;
            if (line is { HasTelegram: true, Telegram.IsGroupValue: true }) Address.Text = line.To;
        }
        ShowChosen();
        Picked?.Invoke();
    }

    /// <summary>Has the keys go on from a row, or from the last one.</summary>
    /// <param name="line">It is chosen too, when the search lets it through.</param>
    internal void TakeKeys(BusLine? line)
    {
        if (line != null && _shown.Contains(line)) Telegrams.SelectedItem = line; else line = _shown.LastOrDefault();
        if (line is not { } at || Telegrams.Columns.Count == 0) return;
        Telegrams.ScrollIntoView(at);
        Telegrams.UpdateLayout();
        Telegrams.CurrentCell = new(at, Telegrams.ColumnFromDisplayIndex(0));
        if (Telegrams.ItemContainerGenerator.ContainerFromItem(at) is DataGridRow row && TableGrid.Around<DataGridCell>(Telegrams.CurrentColumn!.GetCellContent(row)) is { } cell) cell.Focus();
    }

    // ------------------------------------------------------------ how they look

    private void ShowColumns()
    {
        if (GridColumns.Fill(Telegrams, _set, canEdit: false) || Telegrams.ItemsSource == null) Telegrams.ItemsSource = _shown;
    }

    /// <summary>The settings of the monitor may have changed.</summary>
    private void Restyle()
    {
        ShowColumns();
        ShowDetails();
        foreach (var l in _shown) l.Renew();
        foreach (var row in _rows) Paint(row);
    }

    private void RowComes(object? sender, DataGridRowEventArgs e) { _rows.Add(e.Row); Paint(e.Row); }
    private void RowGoes(object? sender, DataGridRowEventArgs e) => _rows.Remove(e.Row);

    private static void Paint(DataGridRow row)
    {
        if (row.Item is not BusLine line) return;
        if (line.Colour is { } back) row.Background = back; else row.ClearValue(BackgroundProperty);
        if (line.Cut != null) row.Ink = Palette.Dim; else if (line.IsFailed) row.Ink = Palette.Error; else if (line.IsOwn) row.Ink = Palette.Own; else row.ClearValue(ForegroundProperty);
    }

    private static readonly Choice[] Times = [new("Time", "Time of day"), new("Date", "Date and time"), new("First", "Relative to the first telegram"), new("Before", "Relative to the previous telegram")];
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
        var warn = Form.Check("Warn before unsaved telegrams are deleted", p.WarnOnClear);
        var folder = Form.Text("Recording folder", p.RecordFolder);
        var marks = Enum.GetValues<LineMark>().Where(m => m != LineMark.None)
            .Select(m => (Mark: m, Line: Form.Choice(BusLine.TextOf(m), Colours, Colours.Any(c => c.Value == BusLine.ColourOf(m)) ? BusLine.ColourOf(m) : ""))).ToList();
        return new("Monitor options", "OK",
        [
            time, warn, folder, Form.Note("All telegrams are recorded to a file in this folder. Leave empty to disable."),
            Form.Note("Telegram colours, highest priority first"), .. marks.Select(m => m.Line),
        ], () =>
        {
            var path = folder.Value.Trim();
            if (path.Length > 0)
            {
                if (!Path.IsPathFullyQualified(path)) throw new ValueException($"{path} is not an absolute path.");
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

    private void Save(object sender, RoutedEventArgs e) => Save();

    /// <summary>Writes the telegrams that are shown into a file, or only those that are chosen when the user wants that.</summary>
    internal void Save()
    {
        // The menu can save from a page that is out of sight. What was searched or chosen there does not count then.
        IReadOnlyList<BusLine> lines = IsVisible ? Lines : [.. _recording.Lines.Where(l => l.Cut == null)];
        var chosen = IsVisible ? Selected.Where(l => l.Cut == null).ToList() : [];
        if (lines.Count == 0) return;
        // The recording goes on while the user is asked, and a full one loses its first telegrams then.
        var (isAll, all, some) = (lines.Count == _recording.Count, _recording.ForFile(lines), _recording.ForFile(chosen));
        // One is chosen soon, and only to look at it.
        if (chosen.Count > 1 && chosen.Count < lines.Count)
            switch (MessageBox.Show(Around!, $"Save only the {chosen.Count} selected telegrams? No saves all {lines.Count} that are shown.", "Save telegrams", MessageBoxButton.YesNoCancel, MessageBoxImage.Question))
            {
                case MessageBoxResult.Yes: (lines, all, isAll) = (chosen, some, false); break;
                case MessageBoxResult.No: break;
                default: return;
            }
        if (Saving?.Invoke(all, lines) == true && isAll) _recording.HasSaved(lines[^1]);
    }

    /// <summary>What a table on paper can hold and still be read.</summary>
    private const int MostOnPaper = 2000;

    private void Print(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<BusLine> lines = Selected.Count > 1 ? Selected : [.. _shown];
        var title = Followed?.Title ?? "Telegrams";
        if (lines.Count > 0) new SheetsWindow(Around, title, page => OnPaper(page, title, lines)).ShowDialog();
    }

    private static System.Windows.Documents.FlowDocument OnPaper(Size page, string title, IReadOnlyList<BusLine> lines)
    {
        var s = new Sheets(page);
        s.Head(title, 0);
        s.Text($"{lines[0].Heard.Time.ToString("G", CultureInfo.CurrentCulture)} – {lines[^1].Heard.Time.ToString("G", CultureInfo.CurrentCulture)}, {Some(lines.Count(l => l.Cut == null))}{(lines.Count > MostOnPaper ? $". Only the last {MostOnPaper} are printed." : "")}");
        s.Table([1, .8, 1.6, .8, 2, 1, 1.6], ["Time", "Source", "Name", "Destination", "Name", "Type", "Info"],
            lines.Skip(lines.Count - MostOnPaper).Select(l => new[] { l.When, l.From, l.FromName, l.To, l.ToName, l.Cut != null ? l.Direction : l.What, l.Info }));
        return s.Document;
    }

    private void CountUp(object sender, RoutedEventArgs e) => ShowStatistics();

    /// <summary>Counts the telegrams that are shown.</summary>
    internal void ShowStatistics() => new SheetsWindow(Around, "Telegram statistics", new BusStatistics(Lines, Names, [.. _shown.Where(l => l.Cut != null).Select(l => (l.Heard.Time, $"{l.Direction}: {l.Info}"))]).Document).ShowDialog();

    // ------------------------------------------------------------ one group address

    private ushort? Typed => KnxAddress.TryGroup(Address.Text, out var a) && a > 0 ? a : null;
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

    private void ShowLastValue() => LastValue.Text = Typed is { } a && _monitors?.LastOf(a) is { Telegram: var t } h
        ? $"Last received: {(Hexadecimal.IsChecked == true ? $"${Convert.ToHexString(t.Value!)}" : Names.Value(t, ChosenType))} ({h.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}, {KnxAddress.Individual(t.Source)})" : "";

    /// <summary>Lets the user choose a group address of the project, and gives it back.</summary>
    internal Action<Action<ushort>>? Picking { get; set; }

    private void PickAddress(object sender, RoutedEventArgs e) => Picking?.Invoke(g => { Address.Text = Names.Text(g); Address.Focus(); });

    private void AddressKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && ReadButton.IsEnabled) { e.Handled = true; Read(sender, e); } }
    private void ValueKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && WriteButton.IsEnabled && _sending == null && !Value.IsDropDownOpen) { e.Handled = true; Write(sender, e); } }

    private ushort Wanted => Typed ?? throw new ValueException("Enter a group address, e.g. 1/0/1.");
    private void Read(object sender, RoutedEventArgs e) => Do(async link =>
    {
        var a = Wanted;
        About.Text = $"{Names.Title(a)}: …";
        About.Text = await Names.Read(link, a, ChosenType ?? "");
    });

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

    /// <summary>It sends again and again, or will do so later.</summary>
    internal bool IsSending => _sending != null || _replaying != null;

    /// <summary>Ends what is sent again and again, or later.</summary>
    internal void StopSending() { _sending?.Cancel(); _replaying?.Cancel(); }

    private TimeSpan DelayTime => double.TryParse(Delay.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var s) && s is >= 0 and <= 86400
        ? TimeSpan.FromSeconds(s) : throw new ValueException("The delay must be between 0 and 86400 seconds.");

    private void Write(object sender, RoutedEventArgs e)
    {
        if (_sending != null) { _sending.Cancel(); return; }
        Do(async link =>
        {
            var a = Wanted;
            var (value, isShort) = Bytes(Hexadecimal.IsChecked == true);
            var (delay, isAgain) = (DelayTime, Cyclic.IsChecked == true);
            if (isAgain && delay < TimeSpan.FromSeconds(1)) throw new ValueException("Cyclic sending needs a delay of at least 1 second.");
            var t = Telegram.ToGroup(Service.GroupValueWrite, a, value, isShort);
            var name = $"{Names.Title(a)}: {Names.Value(t, ChosenType)}";
            async Task<string> Send() => await Task.Run(() => link.Send(t)) ? $"{name} (sent)" : $"{name} (not confirmed)";
            if (delay == TimeSpan.Zero) { About.Text = await Send(); return; }
            using var stop = _sending = new CancellationTokenSource();
            ShowState();
            try
            {
                if (!isAgain)
                {
                    About.Text = $"{name} (in {delay.TotalSeconds:0.#} s)";
                    await Task.Delay(delay, stop.Token);
                    About.Text = await Send();
                    return;
                }
                for (var n = 1; ; n++)
                {
                    await Send();
                    About.Text = $"{name} (every {delay.TotalSeconds:0.#} s, sent {n}×)";
                    await Task.Delay(delay, stop.Token);
                }
            }
            catch (OperationCanceledException) { About.Text = $"{name} (stopped)"; }
            finally { _sending = null; ShowState(); }
        });
    }

    /// <summary>The telegrams that can be sent again: those with or for values, each once.</summary>
    private static List<BusLine> Repeatable(IEnumerable<BusLine> lines) =>
        [.. lines.Where(l => l is { HasTelegram: true, Telegram: { IsGroupValue: true, IsRepeated: false, IsFailed: false } }).OrderBy(l => l.Number)];

    private void Replay(object sender, RoutedEventArgs e)
    {
        var all = Repeatable(Selected.Count > 1 ? Selected : _shown);
        if (_replaying != null || all.Count == 0) return;
        var time = all[^1].Heard.Time - all[0].Heard.Time;
        if (!Asks($"{Some(all.Count)} will be sent to the bus, duration {BusStatistics.Long(time)}. The devices will react to them.", "Replay telegrams")) return;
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
