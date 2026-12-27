using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using Microsoft.Win32;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

// The bus: one connection for the window, for the apps, and for all who are in the session.
public sealed partial class ProjectView
{
    private BusStation _ownBus => _runtime.Bus;
    private BusInfo _busWas = BusInfo.None;
    private Monitors? _usedMonitors;
    private bool _hasAsked;

    /// <summary>The connection to the bus: that of the session, or else one of this window.</summary>
    internal IBusStation Bus => _session?.Bus ?? (IBusStation)_ownBus;
    /// <summary>How interfaces are found. Tests have no network.</summary>
    internal InterfaceSearch? SearchInterfaces { get; set; }
    /// <summary>What was heard on the bus. The panels only show it.</summary>
    internal Monitors Monitors => _together.Monitors;
    /// <summary>What the addresses on the bus are called in the project.</summary>
    private BusNames Names => Monitors.Names;

    private void BeginBus()
    {
        BusMenu.SubmenuOpened += (_, e) => { if (e.OriginalSource == BusMenu) FillBusMenu(); };
        FillBusMenu();
        Equip(Diagnosis);
        if (Preferences.Current.ListenOnly) _ownBus.ListenOnly(true);
        UseBus();
        Closed += (_, _) =>
        {
            // The interface is told, or it would keep the place for a while.
            if (_usedBus != null) _usedBus.Changed -= BusChanged;
            Monitors.Use(null, goesOn: false);
            EndFollowing();
            _runtime.Dispose();
        };
    }

    /// <summary>Gives a page of diagnostics what it needs from the window.</summary>
    private void Equip(DiagnosticsView d)
    {
        d.Equip = view =>
        {
            Equip(view);
            (view.Starting, view.Stopping, view.Choosing) = (() => StartMonitor(view.Mode), () => StopMonitor(view.Mode), button => ShowInterfaces(button, PlacementMode.Top));
            (view.Opening, view.Listening) = (OpenTelegrams, ListenOnly);
            view.Picked = () => ApplyProperties(_inspected);
            // The menu can save it also when its panel is closed.
            view.IsVisibleChanged += (_, _) => { if (view.IsVisible) _lastSeen = view.Mode; };
        };
        d.Link = () => Bus.Link;
        (d.ReadDevice, d.WatchProgramming, d.CheckDevice) = (DeviceWork, ProgrammingWork, CheckWork);
        d.Lines = () => LineChoice.AllOf(_site);
        d.Suggested = () => DeviceOf(d.Monitor) ?? ((CurrentDevice ?? Selection.FirstOrDefault() as Device)?.IndividualAddress is { } a ? (ushort)a : null);
        (d.MakeValues, d.MakeScanner, d.Leave) = (MakeValues, MakeScanner, values => Monitors.Received -= values.Observe);
        d.Changed = () => { if (_model != null) ApplyProperties(_inspected); };
    }

    /// <summary>Gives a table of telegrams its menu and its files.</summary>
    private void Equip(BusView view)
    {
        (view.Do, view.Saving) = (WithBus, SaveTelegrams);
        view.Picking = take => ShowStep(() => GroupStep(take));
        const string follow = "_Follow";
        Act?[] acts =
        [
            new("_Read this group address", () => Bus.Info is { CanSend: true } && GroupsOf(view).Count > 0, () => ReadValues(GroupsOf(view))),
            new("_Device info", () => Bus.Info is { CanSend: true } && DeviceOf(view) != null, () => DeviceInfo(DeviceOf(view)!.Value)),
            new("_Go to it in the project", () => view.Selected is [{ HasTelegram: true } l] && ObjectOf(l) != null, () => GoTo(ObjectOf(view.Selected[0])!)),
            new("_Only these", () => view.Selected is [{ HasTelegram: true, Telegram.IsGroup: true }], () => view.Filter.Text = view.Selected[0].To),
            // All that is in a window of a conversation belongs together already.
            .. view.Mode == MonitorMode.Conversation ? Array.Empty<Act>() : [new(follow, () => view.Selected is [{ HasTelegram: true }], () => { if (view.Selected is [var line]) Follow(view, line); })],
            null,
            new("_Copy", () => view.Selected.Count > 0, () => Clipboard.SetText(string.Join(Environment.NewLine, view.Selected.Select(l => string.Join('\t', l.Cells))))),
        ];
        var menu = new ContextMenu();
        FillMenu(menu.Items, acts);
        var item = menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.Tag is Act { Header: follow });
        menu.Opened += (_, _) =>
        {
            Check(menu.Items);
            item?.Header = !item.IsEnabled ? follow : $"{follow} {Conversation.ModeOf(view.Selected[0].Telegram) switch
            {
                CommunicationMode.Connection => "connection",
                CommunicationMode.Connectionless => "connectionless communication",
                CommunicationMode.Group => "group address",
                _ => "broadcast communication",
            }}";
        };
        view.Telegrams.ContextMenu = menu;
    }

    /// <summary>The windows with telegrams that belong together.</summary>
    private readonly List<(Window Window, Conversation Talk)> _following = [];

    /// <summary>Shows the telegrams that belong to this one in a window of their own. When there is one already, it goes there.</summary>
    private void Follow(BusView from, BusLine line)
    {
        // The menu gives the keys back when it closes, and only then a window can take them.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => ShowConversation(new(from.Recording, line), line, from.Mode == MonitorMode.File ? null : Monitors));
    }

    private void ShowConversation(Conversation talk, BusLine line, Monitors? monitors)
    {
        var at = _following.Find(f => f.Talk.Covers(talk));
        if (at.Window != null)
        {
            talk.Leave();
            at.Window.Activate();
        }
        else
        {
            var view = new BusView(talk, monitors);
            Equip(view);
            var window = ShowApart(view, talk.Title);
            // It does not hide the one before.
            var step = _following.Count % 8 * Looks.Grow(32);
            (window.Left, window.Top) = (window.Left + step, window.Top + step);
            void Name() => window.Title = talk.Title;
            if (monitors != null) monitors.Renamed += Name;
            _following.Add(at = (window, talk));
            window.Closed += (_, _) =>
            {
                _following.RemoveAll(f => f.Window == window);
                if (monitors != null) monitors.Renamed -= Name;
            };
        }
        // What still goes on is seen at its end.
        ((BusView)at.Window.Content).TakeKeys(at.Talk.IsOver ? at.Talk.Lines.FirstOrDefault(l => l.Of == line) : null);
    }

    /// <summary>The monitors that they are from are not those of this window any more. What is from a file stays, as the file does.</summary>
    private void EndFollowing() { foreach (var (window, talk) in _following.ToList()) if (!talk.IsWhole) window.Close(); }

    /// <summary>The telegram that is chosen where the user is now, for the properties.</summary>
    private BusLine? ChosenTelegram =>
        (_activePanel != null ? _activePanel.Diagnostics : BusPage.IsSelected ? Diagnosis : null) is { IsMonitor: true } d && d.Monitor.Selected is [{ Cut: null } line] ? line : null;
    /// <summary>The page of a monitor where the user is now, null elsewhere.</summary>
    private BusView? SeenMonitor => _activePanel != null ? _activePanel.Monitor : BusPage.IsSelected ? Diagnosis.Monitor : null;
    /// <summary>The same, or else one in a panel beside it. Null when no monitor is in sight.</summary>
    private BusView? OpenMonitor => SeenMonitor is { IsVisible: true } here ? here : _panels.FindLast(p => p.Monitor is { IsVisible: true })?.Monitor;
    /// <summary>The monitor that is meant when none is in sight: the one that was seen last, or else the first that has telegrams.</summary>
    private MonitorMode UnseenMonitor => new[] { _lastSeen, MonitorMode.Groups, MonitorMode.Bus, MonitorMode.Own }.FirstOrDefault(m => Monitors[m].Count > 0);
    private MonitorMode _lastSeen;

    /// <summary>Everything about a telegram, one under the other, and the way to the statistics.</summary>
    private void ShowTelegram(BusLine line)
    {
        PropertiesTitle.Text = $"Telegram {line.Number}";
        var view = SeenMonitor ?? Diagnosis.Monitor;
        FormLine.Fit(_properties,
        [
            .. line.Details.Select(d => new TextLine($"telegram {d.Name}") { Label = d.Name, Value = d.Value, IsReadOnly = true }),
            new ButtonLine("telegram statistics") { Label = "Statistics…", Pressed = view.ShowStatistics },
        ]);
    }

    /// <summary>
    /// Shows a page of the diagnostics. They look at the bus and not at what is selected, so they have a panel and no tab beside
    /// the parameters. It is opened when there is none. Without a project there are no panels, and they have the window.
    /// </summary>
    /// <returns>The panel, null without a project.</returns>
    internal WorkPanel? ShowDiagnostics(string page)
    {
        if (_model == null)
        {
            Diagnosis.Show(page);
            ShowTab(BusPage);
            return null;
        }
        // Someone may have opened a panel with just this page.
        var kind = _panels.All(p => p.Diagnostics == null) && _panels.Any(p => p.Kind == page) ? page : "Diagnostics";
        var panel = ShowTool(kind);
        panel.Diagnostics?.Show(page);
        return panel;
    }

    private IBusStation? _usedBus;

    /// <summary>Takes the bus of the session, or that of the window again.</summary>
    private void UseBus()
    {
        if (_usedMonitors != Monitors)
        {
            if (_usedMonitors != null) _usedMonitors.Received -= LiveTool.Observe;
            EndFollowing();
            (_usedMonitors = Monitors).Received += LiveTool.Observe;
            Diagnosis.Monitors = Monitors;
        }
        if (_usedBus == Bus) return;
        if (_usedBus != null) _usedBus.Changed -= BusChanged;
        _usedBus = Bus;
        _usedBus.Changed += BusChanged;
        _ownBus.Who = null;
        // A session is for the project that is open, and nothing of what was heard before goes with it.
        Monitors.Use(_usedBus, goesOn: _model != null);
        ShowBusState();
    }

    /// <summary>Where the project goes, its connection to the bus goes too.</summary>
    private async void HandBusOver()
    {
        if (_ownBus.Info.State == BusState.Off || _way is not { } way || _session is not { } s) return;
        _ownBus.Close();
        // An interface may have place for only one.
        await _ownBus.Closing;
        if (_session == s) s.Bus.Open(way);
    }

    private void BusChanged(BusInfo info) => Dispatcher.BeginInvoke(ShowBusState);

    private void ShowBusState()
    {
        var (was, now) = (_busWas, Bus.Info);
        _busWas = now;
        // Whoever starts the Bus Monitor from here on, here or elsewhere in the session, gives the interface back.
        if (now is { IsOn: true, IsBusMonitor: false }) _together.HadNoBus = false;
        if (!IsInNoLine(now)) Notices.Close(InterfaceTopic);
        UpdateConnection();
        BusQuick.Content = now.State switch
        {
            BusState.Connecting => "Connecting…",
            BusState.Lost => "Bus disconnected",
            BusState.On when now.IsBusMonitor => "Bus monitor",
            BusState.On when now.ListensOnly => "Listen only",
            BusState.On => "Bus connected",
            _ => "Bus offline"
        };
        BusQuick.ToolTip = now.State == BusState.Off ? "Select interface" : BusView.TextOf(now);
        BusWord.Text = now.State == BusState.Off ? "" : $"Bus: {BusView.TextOf(now)}{(_session != null && now.By is { Length: > 0 } by && by != Person ? $" ({by})" : "")}";
        BusWord.Visibility = BusWord.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (ReferenceEquals(was, now)) return;
        // Whoever has asked for it hears why it did not work, also if that went so fast that the window has not seen it begin.
        if (_hasAsked && now.State != BusState.Connecting)
        {
            _hasAsked = false;
            if (now is { State: BusState.Off, Error: { } error, Way: var way })
            {
                if (way is not { IsBusMonitor: true }) Refuse($"Connection to {way?.Name} failed: {error}");
                else
                {
                    // Everything else goes on as before, and then the user hears why this does not.
                    if (!_together.HadNoBus) OpenAgain(isBusMonitor: false);
                    Refuse($"The Bus Monitor cannot be started: {error}");
                }
            }
        }
        if (was.ListensOnly != now.ListensOnly && IsFirst) Log.Write("Bus", "INFO", now.ListensOnly ? "Listen only on." : "Listen only off.");
        if (was.State == now.State || !IsFirst) return;
        if (now.IsOn) Log.Write("Bus", "INFO", now.IsBusMonitor ? $"Connected to {now.Way?.Name} (bus monitor mode)." : $"Connected to {now.Way?.Name} as {KnxAddress.Individual(now.Address)}.");
        else if (now is { State: BusState.Lost, Error: { } why } && was.IsOn) Log.Write("Bus", "ERROR", $"Connection to {now.Way?.Name} lost: {why}");
    }

    // ------------------------------------------------------------ the menu

    /// <summary>Why the connection to the bus cannot be changed here. Null when it can.</summary>
    private string? NoConnection => _session?.ForbiddenOnBus(BusDeed.Connect);

    private void FillBusMenu()
    {
        var info = Bus.Info;
        var usb = _session == null ? _ownBus.ActiveUsb : null;
        Refill(BusMenu, () => FillMenu(BusMenu.Items,
        [
            info.State == BusState.Off ? new("_Connect…", _ => AskToConnect()) { Asks = _ => ConnectStep(), Also = "interface", Lacks = _ => NoConnection } : new("Dis_connect", _ => Disconnect()) { Lacks = _ => NoConnection },
            new("C_onnection settings…", _ => AskToConnect()) { Also = "interface name password add remove", Lacks = _ => NoConnection },
            new("_Listen only", _ => ListenOnly(!Bus.Info.ListensOnly)) { IsOn = () => Bus.Info.ListensOnly, Lacks = _ => NoConnection },
            new("USB interface _info…", _ => ShowUsbInfo()) { Lacks = _ => usb != null ? null : "Only with a USB interface" },
            new("Set USB _address…", _ => AskUsbAddress()) { Lacks = _ => usb == null ? "Only with a USB interface" : NoBus },
            null,
            new("_Monitor", () => true, () => ShowBus(this, new()), "Ctrl+B") { Panel = "Diagnostics" },
            new("Load _keyring…", () => true, LoadKeyringFile),
            new("_Save telegrams…", _ => (OpenMonitor ?? Diagnosis.MonitorFor(UnseenMonitor)).Save()) { Lacks = _ => (OpenMonitor?.Lines.Count ?? Monitors[UnseenMonitor].Count) > 0 ? null : "No telegrams" },
            new("_Open telegrams…", () => true, OpenTelegrams),
            null,
            _readValue,
            _writeValue,
            new("Device info by _address…", _ => AskFor("Device info", "Read", "Individual address", DeviceToRead is { } d ? KnxAddress.Individual(d) : "", null, t => DeviceInfo(KnxAddress.TryIndividual(t, out var a) ? a : throw new ValueException($"{t} is not a valid individual address.")))) { Lacks = _ => NoBus },
            new("_Find devices…", _ => FindDevices()) { Lacks = _ => NoBus, Also = "scan line" },
            new("Devices in _programming mode…", _ => WatchProgramming()) { Lacks = _ => NoBus, Also = "button" },
        ]));
        Check(BusMenu.Items, Here);
    }

    private void ShowUsbInfo()
    {
        if (_ownBus.ActiveUsb is not { } usb) return;
        var serial = usb.Serial.Length == 6 ? $"{Convert.ToHexString(usb.Serial[..2])}:{Convert.ToHexString(usb.Serial[2..])}" : "–";
        var maker = usb.Manufacturer != 0 ? $"0x{usb.Manufacturer:X4}" : "–";
        var mode = usb.IsBusMonitor ? "Bus monitor (raw TP1, passive)" : "Data Link Layer";
        MessageBox.Show(Frame,
            $"Interface: {usb.Name}\nProtocol: {usb.Emi}\nMode: {mode}\nLocal address: {KnxAddress.Individual(usb.Address)}\nMax APDU: {usb.MaxApdu}\nManufacturer ID: {maker}\nSerial number: {serial}",
            "USB interface info", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void AskUsbAddress()
    {
        if (_ownBus.ActiveUsb is not { IsBusMonitor: false } usb) return;
        var line = Form.Text("Local address", KnxAddress.Individual(usb.Address), "Individual address for this USB interface (e.g. 1.1.255)");
        ushort? chosen = null;
        new FormWindow(Frame, new("Set USB interface address", "Set", [line], () =>
        {
            var text = line.Value.Trim();
            if (!KnxAddress.TryIndividual(text, out var addr) || addr == 0) throw new ValueException($"{text} is not a valid individual address.");
            chosen = addr;
            return [];
        })).ShowDialog();
        if (chosen is not { } target) return;
        _ = SetUsbAddressAsync(usb, target);
    }

    private async Task SetUsbAddressAsync(UsbLink usb, ushort target)
    {
        try
        {
            await _ownBus.SetUsbAddress(target);
            Log.Write("Bus", "INFO", $"Set USB interface {usb.Name} local address to {KnxAddress.Individual(target)}.");
        }
        catch (BusException e) { Refuse(e.Message); }
    }

    internal void ShowBus(object sender, RoutedEventArgs e)
    {
        if (_model == null) ShowTab(BusPage);
        else ShowTool("Diagnostics");
    }

    /// <param name="check">Tells by an exception what is wrong. Without it an address is asked for.</param>
    private void AskFor(string title, string ok, string label, string value, string? hint, Action<string> work, Action<string>? check = null)
    {
        var line = Form.Text(label, value, hint);
        Action? then = null;
        // Not from within the dialog: what comes next has a window of its own.
        new FormWindow(Frame, new(title, ok, hint == null ? [line] : [line, Form.Note(hint)], () => { var text = line.Value.Trim(); Validate(text); then = () => work(text); return []; })).ShowDialog();
        then?.Invoke();

        void Validate(string text) { if (text.Length == 0) throw new ValueException($"{label} is required."); if (check != null) check(text); else if (BusNetwork.Addresses(text) == null) throw new ValueException($"{text} is not a valid address."); }
    }

    private void LoadKeyringFile()
    {
        var ask = new OpenFileDialog { Filter = "KNX Keyring (*.knxkeys)|*.knxkeys|All files (*.*)|*.*" };
        if (ask.ShowDialog(Frame) != true) return;
        var secret = Form.Secret("Password");
        Keyring? ring = null;
        new FormWindow(Frame, new("Open keyring", "Open", [Form.Note($"Enter the password for {Path.GetFileName(ask.FileName)}."), secret], () =>
        {
            ring = Keyring.Load(ask.FileName, secret.Value);
            return [];
        })).ShowDialog();
        if (ring == null) return;
        Bus.Security.Add(ring);
        Log.Write("Bus", "INFO", $"Loaded keyring {Path.GetFileName(ask.FileName)}: {ring.GroupAddresses.Count} group keys, {ring.Devices.Count} devices.");
    }

    /// <summary>Connects to the interface at an address. The one that is known there has a name, and maybe a password.</summary>
    internal void Connect(string address) => Try(() => { if (Bus.Info.State == BusState.Off) Connect(BusChoice.Before(Interfaces.Known.Meant(ConnectWindow.WayTo(address)))); });

    internal void Connect(BusWay way)
    {
        Interfaces.Known.Use(way with { IsBusMonitor = false });
        // Where the user keeps its password is nobody else's business.
        Open(way with { Secret = null, IsKept = false });
        // With a project everyone goes on where they are.
        if (_model == null) Pages.SelectedItem = BusPage;
    }

    private void Open(BusWay way)
    {
        // What was told before is not the answer to this.
        (_way, _hasAsked, _busWas) = (way, true, Bus.Info);
        // A session may have begun without it.
        if (Preferences.Current.ListenOnly) Bus.ListenOnly(true);
        Bus.Open(way);
    }

    /// <summary>Connects anew through the same interface: for the Bus Monitor alone, or for everything else again.</summary>
    private void OpenAgain(bool isBusMonitor)
    {
        // Somebody else in the session may have chosen another one since.
        var way = Bus.Info is { State: not BusState.Off, Way: { } now } && _way?.IsLike(now) != true ? now : _way!;
        Open(way with { IsBusMonitor = isBusMonitor });
    }

    // ------------------------------------------------------------ the monitors

    /// <summary>Has a monitor record. When there is no connection yet it is made, through the interface that was used last.</summary>
    private void StartMonitor(MonitorMode mode)
    {
        var info = Bus.Info;
        var (isOff, isOfBus) = (info.State == BusState.Off, info is { State: not BusState.Off, Way.IsBusMonitor: true });
        if (mode != MonitorMode.Bus)
        {
            if (isOfBus) { Refuse("Not possible in bus monitor mode. Stop the Bus Monitor first."); return; }
            Monitors.Want(mode, true);
            if (isOff) ConnectAgain(isBusMonitor: false);
            return;
        }
        if (isOfBus) return;
        if ((NoConnection ?? UserOfBus) is { } why) { Refuse(why); return; }
        _together.HadNoBus = isOff;
        if (isOff) ConnectAgain(isBusMonitor: true); else OpenAgain(isBusMonitor: true);
    }

    private void StopMonitor(MonitorMode mode)
    {
        if (mode != MonitorMode.Bus) { Monitors.Want(mode, false); return; }
        // Somebody else in the session may have been faster.
        if (Bus.Info is not { State: not BusState.Off, Way.IsBusMonitor: true }) return;
        if (NoConnection is { } why) Refuse(why);
        else if (_together.HadNoBus) Bus.Close();
        else OpenAgain(isBusMonitor: false);
    }

    /// <summary>Who needs the interface just now, so that nobody else can have it alone. Null when nobody does.</summary>
    private string? UserOfBus
    {
        get
        {
            if (Bus.Work is { } work) return $"{work}";
            if (_operating?.Line is { } line) return $"The interface is in use: {line.What} {line.Address}.";
            var views = _together.Views;
            return views.SelectMany(v => v._work).SelectMany(w => w.AllPanels).Select(p => p.Busy).Concat(views.Select(v => v.Diagnosis.Busy)).Concat(views.SelectMany(v => v._asking).Where(w => !w.IsOver).Select(w => w.Title))
                .FirstOrDefault(what => what != null) is { } user ? $"The interface is in use: {user}." : null;
        }
    }

    /// <summary>
    /// Turns on or off that nothing is sent to the bus. It holds for all projects of the program, and for the next start.
    /// Sessions of other projects are left as they are: they belong to others too.
    /// </summary>
    /// <returns>False when it has to stay off, because devices are being worked with.</returns>
    internal bool ListenOnly(bool on)
    {
        IBusStation[] all = [.. Frame.Desk.Tabs.Where(v => v == this || v._session == null).Select(v => v.Bus).Distinct()];
        try
        {
            if (on && all.FirstOrDefault(b => b.Work != null)?.Work is { } work) throw new BusException($"{work}");
            foreach (var b in all) b.ListenOnly(on);
        }
        catch (BusException e) { Refuse(e.Message); return false; }
        if (Preferences.Current.ListenOnly == on) return true;
        Preferences.Current.ListenOnly = on;
        Preferences.Current.Save();
        return true;
    }

    /// <summary>Does something with the bus; what goes wrong is shown.</summary>
    private async void WithBus(Func<BusLink, Task> work)
    {
        try { await work(Bus.Link ?? throw new BusException("No connection to the bus.")); }
        catch (Exception e) when (e is BusException or ValueException) { Refuse(e.Message); }
        catch (OperationCanceledException) { }
    }

    // ------------------------------------------------------------ telegrams in files

    /// <summary>Asks for a file and writes the telegrams into it, in the form of ETS or as a table.</summary>
    /// <param name="lines">The same telegrams as the monitor shows them.</param>
    private bool SaveTelegrams(IReadOnlyList<RecordEntry> all, IReadOnlyList<BusLine> lines)
    {
        var ask = new SaveFileDialog { Filter = "Telegrams (*.xml)|*.xml|Table (*.csv)|*.csv", FileName = $"telegrams {DateTime.Now:yyyy-MM-dd HH-mm}.xml" };
        if (ask.ShowDialog(Frame) != true) return false;
        var isDone = false;
        Try(() =>
        {
            if (ask.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) SaveTable(ask.FileName, lines); else BusRecord.Save(ask.FileName, all);
            isDone = true;
        });
        return isDone;
    }

    /// <summary>The rows of a monitor with what stands in them, so also with the names and the values of the project.</summary>
    internal static void SaveTable(string path, IReadOnlyList<BusLine> lines)
    {
        static string Cell(string c) => c.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? $"\"{c.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : c;
        var hasAnswers = lines.Any(l => l.Heard.Monitor != null);
        File.WriteAllLines(path, lines.Select(l => string.Join(';', (string[])[$"{l.Heard.Time:yyyy-MM-dd HH:mm:ss.fff}", .. l.Cells.Skip(1).Select(Cell), .. hasAnswers ? [l.Ack] : Array.Empty<string>()]))
            .Prepend($"Time;From;Device;To;Name;What;Value;Bytes;By{(hasAnswers ? ";Ack" : "")}"), new System.Text.UTF8Encoding(true));
    }

    private void OpenTelegrams()
    {
        var ask = new OpenFileDialog { Filter = "Telegrams (*.xml)|*.xml" };
        if (ask.ShowDialog(Frame) == true) Try(() => ShowTelegrams(ask.FileName));
    }

    internal Window ShowTelegrams(string path)
    {
        var view = RecordView();
        view.ShowRecord(BusRecord.Read(path), _model);
        return ShowApart(view, Path.GetFileName(path));
    }

    /// <summary>Shows telegrams in a window of their own.</summary>
    private Window ShowApart(BusView view, string title)
    {
        var window = new Window { Title = title, Owner = Frame, Width = Looks.Grow(1080), Height = Looks.Grow(600), WindowStartupLocation = WindowStartupLocation.CenterOwner };
        Dress(window);
        window.Content = view;
        window.Closed += (_, _) => (window.Content as BusView)?.Close();
        window.Show();
        return window;
    }

    private BusView RecordView()
    {
        var view = new BusView(new(MonitorMode.File, new()));
        Equip(view);
        return view;
    }

    // ------------------------------------------------------------ what is asked

    private static IEnumerable<GroupAddress> GroupsIn(DomObject o) => o switch
    {
        GroupAddress g => [g],
        GroupAddressRef r => [r.GroupAddress],
        ComObjectInstanceRef c => c.Connectors.Of<Connector>().Select(x => x.GroupAddress),
        GroupRange r => r.GroupAddresses.Of<GroupAddress>().Concat(r.GroupRanges.Of<GroupRange>().SelectMany(GroupsIn)),
        BuildingFunction f => f.GroupAddressRefs.Of<GroupAddressRef>().Select(r => r.GroupAddress),
        _ => [],
    };

    /// <summary>The group addresses of what is chosen.</summary>
    private static IReadOnlyList<ushort> GroupsIn(Chosen c) => [.. c.Things.SelectMany(GroupsIn).Where(g => g != null).Select(g => g.Address).Distinct()];
    private static IReadOnlyList<ushort> GroupsOf(BusView view) => [.. view.Selected.Where(l => l.HasTelegram && l.Telegram.IsGroupValue).Select(l => l.Telegram.Destination).Distinct()];
    private static ushort? DeviceOf(BusView view) => view.Selected is [{ HasTelegram: true } l] ? l.Telegram.IsOwn ? l.Telegram.IsGroup ? null : l.Telegram.Destination : l.Telegram.Source : null;
    private ushort? DeviceToRead => SeenMonitor is { } view && DeviceOf(view) is { } heard ? heard : (CurrentDevice ?? Selection.FirstOrDefault() as Device)?.IndividualAddress is { } a ? (ushort)a : null;
    /// <summary>The line that is selected, or else the one where the interface is.</summary>
    private string LineToScan => (Workbench.Near<Line>(Target) ?? Workbench.Near<Device>(Target)?.Line) is { } l ? LineChoice.Of(l).Range : LineChoice.TextOf(Bus.Info.Address);
    private DomObject? ObjectOf(BusLine l) => l.Telegram.IsGroupValue ? Names.Group(l.Telegram.Destination) : Names.Device(l.Telegram.Source) ?? Names.Device(l.Telegram.Destination);

    /// <summary>Tells what has become of a group address: below the window, and in the monitor where the user is.</summary>
    private void TellOfGroup(string text)
    {
        Word.Text = text;
        if (SeenMonitor is { } view) view.About.Text = text;
    }

    private void ReadValues(IReadOnlyList<ushort> groups)
    {
        if (groups is [var one]) { WithBus(async link => { TellOfGroup($"{Names.Title(one)}: …"); TellOfGroup(await Names.Read(link, one)); }); return; }
        var names = Names;
        var all = groups.Order().Select(g => (Address: g, Text: names.Text(g), Name: names.NameOfGroup(g), Type: names.TypeOf(g))).ToList();
        var values = names.Values!;
        Ask("Group values", 620, [("Address", 80), ("Name", 270), ("Value", 200)], async (window, link, cancel) =>
        {
            var answers = 0;
            foreach (var g in all)
            {
                window.Tell($"{g.Text} {g.Name}");
                var answer = await link.ReadGroup(g.Address, cancel: cancel);
                if (answer?.Value is { } v) { answers++; window.Add(g.Text, g.Name, values.Text(g.Type, v, answer.IsShortValue)); } else window.Add(g.Text, g.Name, "No response");
            }
            return $"{answers} of {all.Count} responded";
        });
    }

    private readonly List<BusWindow> _asking = [];

    /// <summary>Opens a window for an answer of several lines, which comes bit by bit.</summary>
    private BusWindow Ask(string title, double width, (string, double)[] columns, BusWork work)
    {
        var link = Bus.Link;
        var window = new BusWindow(Frame, title, width, columns, (w, cancel) => work(w, link ?? throw new BusException("No connection to the bus."), cancel));
        _asking.Add(window);
        window.Closed += (_, _) => _asking.Remove(window);
        window.Show();
        return window;
    }

    /// <summary>Has devices tell what they are, one after the other and behind what is to be done already.</summary>
    private void DeviceInfo(IReadOnlyList<Device> devices)
    {
        if (devices.Count == 0) return;
        foreach (var d in devices) Begin(new(d, OnlineOperationType.DeviceInfo));
        ShowProgress();
    }

    /// <summary>The same for a device of which only the address is known. The project may have it all the same.</summary>
    private void DeviceInfo(ushort address)
    {
        if (_model == null) { Refuse(NeedsProject); return; }
        Begin(new(Names.Device(address), OnlineOperationType.DeviceInfo) { Destination = address });
        ShowProgress();
    }

    private const string NeedsProject = "Open a project first. Its KNX master data are required.";

    /// <summary>The key that the devices of the project ask for, null when there is none.</summary>
    private static uint? KeyOf(ProjectWorkspace m) => uint.TryParse(m.Project.DefaultInstallation.Read("BCUKey"), out var k) && k != uint.MaxValue ? k : null;

    /// <summary>Reads what a device tells of itself, and compares its group addresses with the project.</summary>
    private DeviceReading DeviceWork(ushort address, bool isWithGroups)
    {
        if (_model is not { } m) throw new ValueException(NeedsProject);
        var names = Names;
        var device = names.Device(address);
        // What the project would have loaded into it.
        var wanted = device?.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Where(o => o.Connectors.Count > 0).DistinctBy(o => o.Number)
            .ToDictionary(o => (int)o.Number, o => (Name: string.Join(": ", new[] { o.Text, o.FunctionText }.Where(t => !string.IsNullOrEmpty(t))), Groups: o.Connectors.Of<Connector>().Select(c => c.GroupAddress.Address).ToList()));
        var (file, key) = (m.File, KeyOf(m));
        var name = names.NameOfDevice(address);
        string List(IEnumerable<ushort> groups) => string.Join(", ", groups.Select(names.Text));
        return async (link, progress, cancel) =>
        {
            await using var d = new BusDevice(link, address, toolKey: link.Security?.ToolKey(address));
            if (key is { } those) await d.Authorize(those, cancel);
            var report = await DeviceReader.Report(file, d, isWithGroups, progress, cancel);
            if (!isWithGroups) return DeviceAnswer.Of(report, name, [], "");
            if (report.Groups is not { } groups) return DeviceAnswer.Of(report, name, [], "Group addresses cannot be read");
            var there = groups.ToDictionary(g => g.Object, g => g.Addresses);
            var objects = new List<(string, string)>();
            var others = 0;
            foreach (var n in there.Keys.Concat(wanted?.Keys ?? Enumerable.Empty<int>()).Distinct().Order())
            {
                var (has, should) = (there.GetValueOrDefault(n) ?? [], wanted?.GetValueOrDefault(n));
                // Their order says only which of them is sent to.
                var isSame = wanted == null || should?.Groups is { } g && g.Order().SequenceEqual(has.Order());
                if (!isSame) others++;
                objects.Add(($"Object {n}{(should?.Name is { Length: > 0 } called ? $" {called}" : "")}", $"{(has.Count == 0 ? "none" : List(has))}{(isSame ? "" : $"  (in the project: {(should?.Groups is { Count: > 0 } p ? List(p) : "none")})")}"));
            }
            return DeviceAnswer.Of(report, name, objects, wanted == null ? "Device not in the project" : others == 0 ? "Group addresses match the project" : others == 1 ? "1 group object differs from the project" : $"{others} group objects differ from the project");
        };
    }

    /// <summary>Finds out whether there is a device, or makes its lamp show where it is.</summary>
    private BusWork CheckWork(ushort address, Lamp lamp)
    {
        var (name, master, key) = (Names.NameOfDevice(address), _model?.File.Master, _model is { } m ? KeyOf(m) : null);
        if (lamp != Lamp.AsItIs && master == null) throw new ValueException(NeedsProject);
        return async (to, link, cancel) =>
        {
            string Say(string answer) { to.Add($"{DateTime.Now:T}", KnxAddress.Individual(address), name.Length > 0 ? name : "–", answer); return answer; }
            if (lamp == Lamp.AsItIs)
            {
                to.Tell($"Checking {KnxAddress.Individual(address)}…");
                var found = await link.Ping(address, cancel);
                return Say(found == null ? "No response" : found.Mask is { } mask ? $"Device found: {DeviceReader.NameOf(master, mask)}" : found.Error ?? "Device found");
            }
            await using var d = new BusDevice(link, address, toolKey: link.Security?.ToolKey(address));
            if (key is { } those) await d.Authorize(those, cancel);
            var reader = new DeviceReader(master!, d, await d.Descriptor(cancel));
            async Task Switch(bool isOn, CancellationToken until) { if (!await reader.SetProgramming(isOn, until)) throw new BusException("The programming mode of this device cannot be switched over the bus."); }
            if (lamp != Lamp.Flash) { await Switch(lamp == Lamp.On, cancel); return Say(lamp == Lamp.On ? "Programming mode on" : "Programming mode off"); }
            to.Tell("Lamp flashing…");
            try { for (var i = 0; i < 20; i++) { await Switch(i % 2 == 0, cancel); await Task.Delay(500, cancel); } }
            // It must not stay in programming mode, also when somebody has stopped this.
            finally { await Switch(false, default); }
            return Say("Lamp flashed, programming mode off");
        };
    }

    /// <summary>The page that looks for devices, ready for the line where the user is.</summary>
    private void FindDevices()
    {
        var panel = ShowDiagnostics(DiagnosticsView.Scan);
        (panel == null ? Diagnosis.Scanner : panel.Scan ?? panel.Diagnostics?.Scanner)?.Propose(LineToScan);
    }

    /// <summary>The page that watches for devices in programming mode. It begins at once.</summary>
    private void WatchProgramming() => (ShowDiagnostics(DiagnosticsView.Programming)?.Diagnostics ?? Diagnosis).Begin(DiagnosticsView.Programming);

    /// <param name="line">The address of a line. The question goes no further than to there. Null for the whole installation.</param>
    private BusWork ProgrammingWork(ushort? line)
    {
        var names = Names;
        var known = names.Devices.ToDictionary(a => a, names.NameOfDevice);
        return async (window, link, cancel) =>
        {
            var hops = line is { } to ? BusNetwork.CouplersBetween(link.Address, to) : 6;
            // Until it is stopped, for the buttons are pressed one after the other.
            while (true)
            {
                var now = await link.InProgrammingMode(hops, cancel);
                foreach (var d in now) window.Insert(d.Address, KnxAddress.Individual(d.Address), known.GetValueOrDefault(d.Address) ?? "–", $"{d.Hops}", $"{DateTime.Now:T}");
                window.Tell(now.Count switch { 0 => "No device in programming mode", 1 => "1 device in programming mode", _ => $"{now.Count} devices in programming mode" });
            }
        };
    }
}
