using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    private bool _hasAsked;

    /// <summary>The connection to the bus: that of the session, or else one of this window.</summary>
    internal IBusStation Bus => _session?.Bus ?? (IBusStation)_ownBus;
    /// <summary>How interfaces are found. Tests have no network.</summary>
    internal Func<CancellationToken, Task<IReadOnlyList<BusChoice>>>? SearchInterfaces { get; set; }

    private void BeginBus()
    {
        BusMenu.SubmenuOpened += (_, e) => { if (e.OriginalSource == BusMenu) FillBusMenu(); };
        FillBusMenu();
        Equip(Diagnosis);
        Monitor.IsRecorder = true;
        if (Preferences.Current.ListenOnly) _ownBus.ListenOnly(true);
        UseBus();
        Closed += (_, _) =>
        {
            // The interface is told, or it would keep the place for a while.
            if (_usedBus != null) _usedBus.Changed -= BusChanged;
            _runtime.Dispose();
        };
    }

    /// <summary>The monitor that is always there and hears all. It is seen while no project is open; the panels have monitors of their own.</summary>
    internal BusView Monitor => Diagnosis.Monitor;

    /// <summary>Gives a page of diagnostics what it needs from the window.</summary>
    private void Equip(DiagnosticsView d)
    {
        Equip(d.Monitor);
        (d.Monitor.Connecting, d.Monitor.Opening) = (AskToConnect, OpenTelegrams);
        d.Monitor.Listening = ListenOnly;
        d.Monitor.Picked = () => ApplyProperties(_inspected);
        d.Link = () => Bus.Link;
        (d.ReadDevice, d.WatchProgramming, d.CheckDevice) = (DeviceWork, ProgrammingWork, CheckWork);
        d.Suggested = () => DeviceOf(d.Monitor) ?? ((CurrentDevice ?? Selection.FirstOrDefault() as Device)?.IndividualAddress is { } a ? (ushort)a : null);
        (d.MakeValues, d.MakeScanner, d.Leave) = (MakeValues, MakeScanner, values => Monitor.Received -= values.Observe);
        d.Changed = () => { if (_model != null) ApplyProperties(_inspected); };
    }

    /// <summary>Gives a table of telegrams its menu and its files.</summary>
    private void Equip(BusView view)
    {
        (view.Do, view.Saving) = (WithBus, SaveTelegrams);
        view.Picking = take => ShowStep(() => GroupStep(take));
        Act?[] acts =
        [
            new("_Read this group address", () => Bus.Info is { CanSend: true } && GroupsOf(view).Count > 0, () => ReadValues(GroupsOf(view))),
            new("_Device info", () => Bus.Info is { CanSend: true } && DeviceOf(view) != null, () => DeviceInfo(DeviceOf(view)!.Value)),
            new("_Go to it in the project", () => view.Selected is [{ IsRawMonitor: false } l] && ObjectOf(l) != null, () => GoTo(ObjectOf(view.Selected[0])!)),
            new("_Only these", () => view.Selected is [{ IsRawMonitor: false, Telegram.IsGroup: true }], () => view.Filter.Text = view.Selected[0].To),
            null,
            new("_Copy", () => view.Selected.Count > 0, () => Clipboard.SetText(string.Join(Environment.NewLine, view.Selected.Select(l => string.Join('\t', l.Cells))))),
        ];
        var menu = new ContextMenu();
        FillMenu(menu.Items, acts);
        menu.Opened += (_, _) => Check(menu.Items);
        view.Telegrams.ContextMenu = menu;
    }

    /// <summary>The telegram that is chosen where the user is now, for the properties.</summary>
    private BusLine? ChosenTelegram =>
        (_activePanel != null ? _activePanel.Diagnostics : BusPage.IsSelected ? Diagnosis : null) is { } d && d.Page is DiagnosticsView.GroupMonitor or DiagnosticsView.BusMonitor or DiagnosticsView.Activity && d.Monitor.Selected is [var line] ? line : null;

    /// <summary>Everything about a telegram, one under the other, and the way to the statistics.</summary>
    private void ShowTelegram(BusLine line)
    {
        PropertiesTitle.Text = $"Telegram {line.Number}";
        var view = _activePanel?.Monitor ?? Monitor;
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
        if (panel.Diagnostics is { } d && d.Page != page) d.Show(page);
        return panel;
    }

    private IBusStation? _usedBus;

    /// <summary>Takes the bus of the session, or that of the window again.</summary>
    private void UseBus()
    {
        if (_usedBus == Bus) return;
        if (_usedBus != null) _usedBus.Changed -= BusChanged;
        _usedBus = Bus;
        _usedBus.Changed += BusChanged;
        _ownBus.Who = null;
        Monitor.Station = _usedBus;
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
        UpdateConnection();
        BusQuick.Content = now.State switch
        {
            BusState.Connecting => "Connecting…",
            BusState.Lost => "Bus disconnected",
            BusState.On when now.IsBusMonitor => "Passive monitor",
            BusState.On when now.ListensOnly => "Listen only",
            BusState.On => "Bus connected",
            _ => "Bus offline"
        };
        BusWord.Text = now.State == BusState.Off ? "" : $"Bus: {BusView.TextOf(now)}{(_session != null && now.By is { Length: > 0 } by && by != Person ? $" ({by})" : "")}";
        BusWord.Visibility = BusWord.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (ReferenceEquals(was, now)) return;
        // Whoever has asked for it hears why it did not work, also if that went so fast that the window has not seen it begin.
        if (_hasAsked && now.State != BusState.Connecting)
        {
            _hasAsked = false;
            if (now is { State: BusState.Off, Error: { } error }) Refuse($"There is no connection to {now.Way?.Name}: {error}");
        }
        if (was.ListensOnly != now.ListensOnly && IsFirst) Log.Write("Bus", "INFO", now.ListensOnly ? "Listen only is on: nothing is sent to the bus." : "Listen only is off: telegrams can be sent again.");
        if (was.State == now.State || !IsFirst) return;
        if (now.IsOn) Log.Write("Bus", "INFO", $"Connected to {now.Way?.Name} as {KnxAddress.Individual(now.Address)}.");
        else if (now is { State: BusState.Lost, Error: { } why } && was.IsOn) Log.Write("Bus", "ERROR", $"The connection to {now.Way?.Name} is lost: {why}");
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
            info.State == BusState.Off ? new("_Connect…", _ => AskToConnect()) { Asks = _ => ConnectStep(), Also = "interface", Lacks = _ => NoConnection } : new("Dis_connect", _ => Bus.Close()) { Lacks = _ => NoConnection },
            new("_Listen only", _ => ListenOnly(!Bus.Info.ListensOnly)) { IsOn = () => Bus.Info.ListensOnly, Lacks = _ => NoConnection },
            new("USB interface _info…", _ => ShowUsbInfo()) { Lacks = _ => usb != null ? null : "Only with a USB interface" },
            new("Set USB _address…", _ => AskUsbAddress()) { Lacks = _ => usb is not { IsBusMonitor: false } ? "Only with a USB interface" : info.ListensOnly ? NoBus : null },
            null,
            new("_Monitor", () => true, () => ShowBus(this, new()), "Ctrl+B") { Panel = "Diagnostics" },
            new("Load _keyring…", () => true, LoadKeyringFile),
            new("_Save telegrams…", _ => SaveTelegrams(Bus.Last)) { Lacks = _ => Bus.Last.Count > 0 ? null : "There are none yet" },
            new("_Open telegrams…", () => true, OpenTelegrams),
            null,
            _readValue,
            _writeValue,
            new("Device info by _address…", _ => AskFor("Device info", "Read", "Address of the device", DeviceToRead is { } d ? KnxAddress.Individual(d) : "", null, t => DeviceInfo(KnxAddress.TryIndividual(t, out var a) ? a : throw new ValueException($"{t} is no address of a device, like 1.1.5.")))) { Lacks = _ => NoBus },
            new("_Find devices…", _ => AskFor("Find devices", "Find", "Where", LineToScan, "1.1 for a line, 1.1.1 - 1.1.20 for a part of it, 1 for an area", t => Scan(BusNetwork.Addresses(t) ?? throw new ValueException($"{t} is no line, like 1.1.")))) { Lacks = _ => NoBus, Also = "scan line" },
            new("Devices in _programming mode…", _ => Programming()) { Lacks = _ => NoBus, Also = "button" },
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
            if (!KnxAddress.TryIndividual(text, out var addr) || addr == 0) throw new ValueException($"{text} is not a valid individual address, like 1.1.255.");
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

    private void AskFor(string title, string ok, string label, string value, string? hint, Action<string> work)
    {
        var line = Form.Text(label, value, hint);
        Action? then = null;
        // Not from within the dialog: what comes next has a window of its own.
        new FormWindow(Frame, new(title, ok, hint == null ? [line] : [line, Form.Note(hint)], () => { var text = line.Value.Trim(); Validate(text); then = () => work(text); return []; })).ShowDialog();
        then?.Invoke();

        void Validate(string text) { if (text.Length == 0) throw new ValueException($"{label}: this is needed."); if (BusNetwork.Addresses(text) == null) throw new ValueException($"{text} is no such address."); }
    }

    private void AskToConnect() => AskToConnect(null);

    /// <param name="first">The interface that is wanted, when only its password is not known.</param>
    private void AskToConnect(BusChoice? first)
    {
        var ask = new ConnectWindow(Frame, ConnectWindow.Remembered(WaysFile), InterfaceSearch, Bus.Info.ListensOnly || Preferences.Current.ListenOnly, first);
        if (ask.ShowDialog() != true || !ListenOnly(ask.ListensOnly)) return;
        if (ask.LoadedKeyring is { } ring) Bus.Security.Add(ring);
        Connect(ask.Way!);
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

    internal void Connect(string address) => Try(() => { if (Bus.Info.State == BusState.Off) Connect(ConnectWindow.WayTo(address)); });

    internal void Connect(BusWay way)
    {
        ConnectWindow.Remember(WaysFile, way);
        // What was told before is not the answer to this.
        (_way, _hasAsked, _busWas) = (way, true, Bus.Info);
        // A session may have begun without it.
        if (Preferences.Current.ListenOnly) Bus.ListenOnly(true);
        Bus.Open(way);
        // Raw frames are seen in the monitor for all telegrams only.
        if (way.IsBusMonitor) ShowDiagnostics(DiagnosticsView.BusMonitor);
        // With a project everyone goes on where they are.
        else if (_model == null) Pages.SelectedItem = BusPage;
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
        try { await work(Bus.Link ?? throw new BusException("There is no connection to the bus.")); }
        catch (Exception e) when (e is BusException or ValueException) { Refuse(e.Message); }
        catch (OperationCanceledException) { }
    }

    // ------------------------------------------------------------ telegrams in files

    private bool SaveTelegrams(IReadOnlyList<Heard> all)
    {
        var ask = new SaveFileDialog { Filter = "Telegrams (*.xml)|*.xml|Table (*.csv)|*.csv", FileName = $"telegrams {DateTime.Now:yyyy-MM-dd HH-mm}.xml" };
        if (ask.ShowDialog(Frame) != true) return false;
        var isDone = false;
        Try(() => { Save(ask.FileName, all); isDone = true; });
        return isDone;
    }

    /// <summary>As ETS can read them, or as a table with the names and the values of the project.</summary>
    internal void Save(string path, IReadOnlyList<Heard> all)
    {
        if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) { BusRecord.Save(path, all); return; }
        static string Cell(string c) => c.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? $"\"{c.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : c;
        File.WriteAllLines(path, all.Select(h => new BusLine(h, Monitor.Names)).Select(l => string.Join(';', l.Cells.Skip(1).Prepend($"{l.Heard.Time:yyyy-MM-dd HH:mm:ss.fff}").Select(Cell))).Prepend("Time;From;Device;To;Name;What;Value;Bytes;By"), new System.Text.UTF8Encoding(true));
    }

    private void OpenTelegrams()
    {
        var ask = new OpenFileDialog { Filter = "Telegrams (*.xml)|*.xml" };
        if (ask.ShowDialog(Frame) == true) Try(() => ShowTelegrams(ask.FileName));
    }

    internal Window ShowTelegrams(string path)
    {
        var view = RecordView();
        view.ShowRecord(BusRecord.Load(path), _model);
        var window = new Window { Title = Path.GetFileName(path), Owner = Frame, Width = Looks.Grow(1080), Height = Looks.Grow(600), WindowStartupLocation = WindowStartupLocation.CenterOwner };
        Dress(window);
        window.Content = view;
        window.Closed += (_, _) => (window.Content as BusView)?.StopSending();
        window.Show();
        return window;
    }

    private BusView RecordView()
    {
        var view = new BusView();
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
    private static IReadOnlyList<ushort> GroupsOf(BusView view) => [.. view.Selected.Where(l => !l.IsRawMonitor && l.Telegram.IsGroupValue).Select(l => l.Telegram.Destination).Distinct()];
    private static ushort? DeviceOf(BusView view) => view.Selected is [{ IsRawMonitor: false } l] ? l.Telegram.IsOwn ? l.Telegram.IsGroup ? null : l.Telegram.Destination : l.Telegram.Source : null;
    private ushort? DeviceToRead => (_activePanel?.Monitor ?? (BusPage.IsSelected ? Monitor : null)) is { } view && DeviceOf(view) is { } heard ? heard : (CurrentDevice ?? Selection.FirstOrDefault() as Device)?.IndividualAddress is { } a ? (ushort)a : null;
    /// <summary>The line that is selected, or else the one where the interface is.</summary>
    private string LineToScan => (Workbench.Near<Line>(Target) ?? Workbench.Near<Device>(Target)?.Line) is { } l ? $"{l.Area.Address}.{l.Address}" : $"{Bus.Info.Address >> 12}.{Bus.Info.Address >> 8 & 15}";
    private DomObject? ObjectOf(BusLine l) => l.Telegram.IsGroupValue ? Monitor.Names.Group(l.Telegram.Destination) : Monitor.Names.Device(l.Telegram.Source) ?? Monitor.Names.Device(l.Telegram.Destination);

    private void ReadValues(IReadOnlyList<ushort> groups)
    {
        if (groups is [var one]) { WithBus(async link => Word.Text = Monitor.About.Text = await Monitor.ReadOne(link, one)); return; }
        var names = Monitor.Names;
        var all = groups.Order().Select(g => (Address: g, Text: names.Text(g), Name: names.NameOfGroup(g), Type: names.TypeOf(g))).ToList();
        var values = names.Values!;
        Ask("Values from the bus", 620, [("Address", 80), ("Name", 270), ("Value", 200)], async (window, link, cancel) =>
        {
            var answers = 0;
            foreach (var g in all)
            {
                window.Tell($"{g.Text} {g.Name}");
                var answer = await link.ReadGroup(g.Address, cancel: cancel);
                if (answer?.Value is { } v) { answers++; window.Add(g.Text, g.Name, values.Text(g.Type, v, answer.IsShortValue)); } else window.Add(g.Text, g.Name, "– no answer –");
            }
            return $"{answers} of {all.Count} have answered";
        });
    }

    /// <summary>Opens a window for an answer of several lines, which comes bit by bit.</summary>
    private BusWindow Ask(string title, double width, (string, double)[] columns, BusWork work)
    {
        var link = Bus.Link;
        var window = new BusWindow(Frame, title, width, columns, (w, cancel) => work(w, link ?? throw new BusException("There is no connection to the bus."), cancel));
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
        Begin(new(Monitor.Names.Device(address), OnlineOperationType.DeviceInfo) { Destination = address });
        ShowProgress();
    }

    private const string NeedsProject = "Open a project first: what is where in a device is told by the data of KNX in it.";

    /// <summary>The key that the devices of the project ask for, null when there is none.</summary>
    private static uint? KeyOf(ProjectWorkspace m) => uint.TryParse(m.Project.DefaultInstallation.Read("BCUKey"), out var k) && k != uint.MaxValue ? k : null;

    /// <summary>Reads what a device tells of itself, and compares its group addresses with the project.</summary>
    private DeviceReading DeviceWork(ushort address, bool isWithGroups)
    {
        if (_model is not { } m) throw new ValueException(NeedsProject);
        var names = Monitor.Names;
        var device = names.Device(address);
        // What the project would have loaded into it.
        var wanted = device?.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Where(o => o.Connectors.Count > 0).DistinctBy(o => o.Number)
            .ToDictionary(o => (int)o.Number, o => (Name: string.Join(": ", new[] { o.Text, o.FunctionText }.Where(t => !string.IsNullOrEmpty(t))), Groups: o.Connectors.Of<Connector>().Select(c => c.GroupAddress.Address).ToList()));
        var (master, key) = (m.File.Master, KeyOf(m));
        var name = names.NameOfDevice(address);
        string List(IEnumerable<ushort> groups) => string.Join(", ", groups.Select(names.Text));
        return async (link, progress, cancel) =>
        {
            await using var d = new BusDevice(link, address, toolKey: link.Security?.ToolKey(address));
            if (key is { } those) await d.Authorize(those, cancel);
            var report = await DeviceReader.Report(master, d, isWithGroups, progress, cancel);
            if (!isWithGroups) return DeviceAnswer.Of(report, name, [], "");
            if (report.Groups is not { } groups) return DeviceAnswer.Of(report, name, [], "It does not tell its group addresses");
            var there = groups.ToDictionary(g => g.Object, g => g.Addresses);
            var objects = new List<(string, string)>();
            var others = 0;
            foreach (var n in there.Keys.Concat(wanted?.Keys ?? Enumerable.Empty<int>()).Distinct().Order())
            {
                var (has, should) = (there.GetValueOrDefault(n) ?? [], wanted?.GetValueOrDefault(n));
                // Their order says only which of them is sent to.
                var isSame = wanted == null || should?.Groups is { } g && g.Order().SequenceEqual(has.Order());
                if (!isSame) others++;
                objects.Add(($"Object {n}{(should?.Name is { Length: > 0 } called ? $" {called}" : "")}", $"{(has.Count == 0 ? "no group address" : List(has))}{(isSame ? "" : $"  (in the project: {(should?.Groups is { Count: > 0 } p ? List(p) : "none")})")}"));
            }
            return DeviceAnswer.Of(report, name, objects, wanted == null ? "The device is not in the project" : others == 0 ? "The group addresses are those of the project" : $"{others} group objects have other group addresses in the project");
        };
    }

    /// <summary>Finds out whether there is a device, or makes its lamp show where it is.</summary>
    private BusWork CheckWork(ushort address, Lamp lamp)
    {
        var (name, master, key) = (Monitor.Names.NameOfDevice(address), _model?.File.Master, _model is { } m ? KeyOf(m) : null);
        if (lamp != Lamp.AsItIs && master == null) throw new ValueException(NeedsProject);
        return async (to, link, cancel) =>
        {
            string Say(string answer) { to.Add($"{DateTime.Now:T}", KnxAddress.Individual(address), name.Length > 0 ? name : "– not there –", answer); return answer; }
            if (lamp == Lamp.AsItIs)
            {
                to.Tell($"{KnxAddress.Individual(address)} is asked");
                var found = await link.Ping(address, cancel);
                return Say(found == null ? "– no answer –" : found.Mask is { } mask ? $"It is there: {DeviceReader.NameOf(master, mask)}" : found.Error ?? "It is there");
            }
            await using var d = new BusDevice(link, address, toolKey: link.Security?.ToolKey(address));
            if (key is { } those) await d.Authorize(those, cancel);
            var reader = new DeviceReader(master!, d, await d.Descriptor(cancel));
            async Task Switch(bool isOn, CancellationToken until) { if (!await reader.SetProgramming(isOn, until)) throw new BusException("This kind of device has no lamp that can be switched from the bus."); }
            if (lamp != Lamp.Flash) { await Switch(lamp == Lamp.On, cancel); return Say(lamp == Lamp.On ? "The lamp is on, and the device is in programming mode" : "The lamp is off"); }
            to.Tell("The lamp flashes");
            try { for (var i = 0; i < 20; i++) { await Switch(i % 2 == 0, cancel); await Task.Delay(500, cancel); } }
            // It must not stay in programming mode, also when somebody has stopped this.
            finally { await Switch(false, default); }
            return Say("The lamp has flashed, and is off");
        };
    }

    private sealed class Counted(Action<int> tell) : IProgress<int> { public void Report(int value) => tell(value); }

    private void Scan(IReadOnlyList<ushort> addresses)
    {
        var (names, master, own) = (Monitor.Names, _model?.File.Master, Bus.Info.Address);
        var known = names.Devices.Intersect(addresses).ToDictionary(a => a, names.NameOfDevice);
        var where = addresses.Count == 1 ? KnxAddress.Individual(addresses[0]) : $"{KnxAddress.Individual(addresses[0])} – {KnxAddress.Individual(addresses[^1])}";
        Ask($"Devices {where}", 640, [("Address", 80), ("In the project", 250), ("On the bus", 260)], async (window, link, cancel) =>
        {
            var found = await link.Scan(addresses, d => window.Insert(d.Address, KnxAddress.Individual(d.Address), known.GetValueOrDefault(d.Address) ?? "– not there –", d.Mask is { } mask ? DeviceReader.NameOf(master, mask) : d.Error ?? "is there"),
                new Counted(n => window.Tell($"{n} of {addresses.Count} addresses")), cancel);
            foreach (var a in known.Keys.Except(found.Select(d => d.Address)).Where(a => a != own)) window.Insert(a, KnxAddress.Individual(a), known[a], "– no answer –");
            return $"{found.Count} devices have answered{(known.Count > 0 ? $", {known.Keys.Intersect(found.Select(d => d.Address)).Count()} of the {known.Count} in the project" : "")}";
        });
    }

    private void Programming() => Ask("Devices in programming mode", 520, [("Address", 80), ("In the project", 250), ("Seen", 120)], ProgrammingWork(6));

    private BusWork ProgrammingWork(byte hops)
    {
        var names = Monitor.Names;
        var known = names.Devices.ToDictionary(a => a, names.NameOfDevice);
        return async (window, link, cancel) =>
        {
            // Until it is stopped, for the buttons are pressed one after the other.
            while (true)
            {
                var now = await link.Programming(cancel, hops);
                foreach (var a in now) window.Insert(a, KnxAddress.Individual(a), known.GetValueOrDefault(a) ?? "– not there –", $"{DateTime.Now:T}");
                window.Tell(now.Count switch { 0 => "No device is in programming mode. Press the button of one.", 1 => "One device is in programming mode", _ => $"{now.Count} devices are in programming mode" });
            }
        };
    }
}
