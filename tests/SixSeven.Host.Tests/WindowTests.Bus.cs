using System.Text.Json;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core.Sessions;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

// The bus in the window of the program, with an interface that is only in this process.
public sealed partial class WindowTests
{
    private static VirtualBus House()
    {
        var b = new VirtualDevice(0x1101) { IsProgramming = true };
        b.Set(0, 11, 22, 6, 0, 0xFA, 1, 2, 3, 4);
        b.Set(0, 12, 4, 2, 0, 0xFA);
        b.Set(1, 7, 9, 4, 0, 0, 0x40, 0);
        b.Set(2, 7, 9, 4, 0, 0, 0x41, 0);
        // The address 0/0/1 is on its object 1, and 0/0/2 on an object that the project does not know.
        new byte[] { 0, 2, 0, 1, 0, 2 }.CopyTo(b.Memory, 0x4000);
        new byte[] { 0, 2, 0, 1, 0, 1, 0, 2, 0, 9 }.CopyTo(b.Memory, 0x4100);
        b.Groups[1] = [1];
        return new() { Devices = { b, new VirtualDevice(0x1107) } };
    }

    private void WithBus(Action<VirtualBus, VirtualInterface> test, bool isOpen = true) => With(() =>
    {
        System.Globalization.CultureInfo.CurrentCulture = new("en-US");
        var bus = House();
        using var at = new VirtualInterface(bus);
        _window.SearchInterfaces = (_, _) => Task.FromResult<IReadOnlyList<BusChoice>>([new(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port }, "Lab", $"127.0.0.1:{at.Port}", "1.1.0", "Tunnels")]);
        if (isOpen) { Open(); Connect(); }
        try { test(bus, at); }
        finally { _window.Bus.Close(); }
    });

    private void Menu(string menu, string item)
    {
        if (!_window.Bar.IsVisible) { Click(_window.MenuButton); Settle(); }
        // The connection status button also contains "Bus". Click the actual menu header.
        var top = _window.Bar.Items.OfType<MenuItem>().Single(m => m.Header.ToString()!.Replace("_", "") == menu);
        Click(top);
        Settle(300);
        // One of the menus may have the name of a line in another one.
        if (top.Items.OfType<MenuItem>().FirstOrDefault(i => i.Header is string t && t == item) is { } line) Click(line); else Click(item);
        Settle();
    }

    private void Connect()
    {
        InWindow<ConnectWindow>(() => Menu("Bus", "Connect…"), w =>
        {
            for (var i = 0; i < 100 && w.Found.Items.Count == 0; i++) { Thread.Sleep(5); Settle(); }
            Assert.Contains("Lab", Text);
            Press(Enter);
        });
        // The window learns of it a moment later. What is said on the bus before that is not a value of now.
        Until(() => _window.BusQuick.Content is "Bus connected");
        // The devices here start at once.
        _window.Bus.Link!.StartTime = TimeSpan.Zero;
    }

    /// <summary>The diagnostics that are seen: in their panel, or without a project in the window.</summary>
    private DiagnosticsView Diagnosis => _window.WorkPanels.LastOrDefault(p => p.Diagnostics != null)?.Diagnostics ?? _window.Diagnosis;
    private BusView Telegrams => Diagnosis.Monitor;

    /// <summary>Opens the diagnostics, unless they are open.</summary>
    private void Watch()
    {
        if (_window.WorkPanels.All(p => p.Diagnostics == null)) _window.ShowDiagnostics(DiagnosticsView.GroupMonitor);
        Settle();
    }

    [Fact]
    public void Nothing_goes_out_while_the_program_only_listens() => WithBus((bus, at) =>
    {
        // It is chosen where one connects, and holds from the first moment.
        Open();
        InWindow<ConnectWindow>(() => Menu("Bus", "Connect…"), w =>
        {
            for (var i = 0; i < 100 && w.Found.Items.Count == 0; i++) { Thread.Sleep(5); Settle(); }
            Assert.False(w.ListensOnly);
            Click(w.Listen);
            CaptureDemo(w, "listen-connect");
            Press(Enter);
        });
        Until(() => _window.BusQuick.Content is "Listen only");
        Watch();
        Assert.True(_window.Bus.Info is { IsOn: true, ListensOnly: true });
        Assert.Contains("Lab as 1.1.250, listen only", Text);
        Assert.True(Telegrams.ListenBox.IsChecked);
        Assert.False(Telegrams.ReadButton.IsEnabled);
        Assert.False(Telegrams.WriteButton.IsEnabled);
        at.Tell(new Telegram { Source = 0x1102, Destination = 1, IsGroup = true, Content = [0, 0x80] }.ToFrame(Telegram.Indication)).Wait();
        Until(() => Telegrams.Lines.Count == 1);
        CaptureDemo(_frame, "listen-only");

        // Neither the button nor the keys get around it.
        _window.FocusPanel(null);
        Select("1.1.2");
        Click(_window.DownloadQuick);
        Settle();
        Assert.Contains("Listen only is on", _window.Word.Text);
        Press('I', true);
        Assert.Empty(_window.Jobs.Lines);
        Assert.Empty(bus.Said);

        // Another project does not send either, and nor does the program after the next start.
        Assert.True(_frame.Open(ExampleFile("Garage")));
        Settle();
        Assert.True(_window.Bus.Info.ListensOnly);
        Assert.True(JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(_folder, "settings", "workbench.json")))!.ListenOnly);

        // Turned off here it is off for both of them.
        Menu("Bus", "Listen only");
        Assert.All(_frame.Tabs, t => Assert.False(t.Bus.Info.ListensOnly));
        Assert.False(Preferences.Current.ListenOnly);
        _frame.Switch(_frame.Tabs[0]);
        Until(() => _window.BusQuick.Content is "Bus connected");
        _window.ShowBus(this, new());
        Settle();
        Assert.True(Telegrams.ReadButton.IsEnabled);

        // While a device is loaded it stays off, and the box shows that.
        using (_window.Bus.Begin(BusDeed.Load, "Download 1.1.5").GetAwaiter().GetResult())
        {
            Assert.Contains("Download 1.1.5", Answer(true, () => Click(Telegrams.ListenBox)));
            Assert.False(_window.Bus.Info.ListensOnly);
            Assert.False(Telegrams.ListenBox.IsChecked);
        }
        Click(Telegrams.ListenBox);
        Settle();
        Assert.True(_window.Bus.Info.ListensOnly);
        _window.ListenOnly(false);
    }, isOpen: false);

    private string Monitor => string.Join("\n", Telegrams.Lines.Select(l => string.Join(" | ", l.Cells.Skip(1))));

    [Fact]
    public void The_bus_is_seen_with_the_names_of_the_project() => WithBus((bus, at) =>
    {
        Watch();
        Assert.Contains("Lab as 1.1.250", Text);
        at.Tell(new Telegram { Source = 0x1102, Destination = 1, IsGroup = true, Content = [0, 0x80] }.ToFrame(Telegram.Indication)).Wait();
        at.Tell(new Telegram { Source = 0x1109, Destination = 4353, IsGroup = true, Content = [0, 0x80, 0x0C, 0x1A] }.ToFrame(Telegram.Indication)).Wait();
        Until(() => Telegrams.Lines.Count == 2);
        Assert.Equal("1.1.2 | Two channels | 0/0/1 | Kitchen | Write | Off | 0 | \n1.1.9 |  | 2/1/1 | Everything off | Write | $0C1A | 0C1A | ", Monitor);

        // A name of the project is another one by now.
        _window.Model!.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().First().Name = "Pantry";
        Settle();
        Assert.Contains("0/0/1 | Pantry", Monitor);
        Assert.Contains("Pantry", Text);

        // The address of the line that is selected is the one to read.
        Telegrams.Telegrams.SelectedItem = Telegrams.Lines[0];
        Settle();
        Assert.Equal("0/0/1", Telegrams.Address.Text);
        Assert.Contains("Pantry, 1.001", Text);
        Click("Read");
        Until(() => Text.Contains("0/0/1 Pantry: On", StringComparison.Ordinal));
        Assert.Contains("1.1.250 | (this connection) | 0/0/1 | Pantry | Read |  |  | ", Monitor);
        Assert.Contains("1.1.1 | Switch 2-fold | 0/0/1 | Pantry | Response | On | 1 | ", Monitor);

        // What is not wanted is only not shown.
        Telegrams.Filter.Text = "response";
        Settle();
        Assert.Single(Telegrams.Lines);
        Assert.Contains("1 of 4 telegrams", Text);
        Telegrams.Filter.Text = "";

        // Files: as ETS has them, and as a table.
        var (xml, csv) = (Path.Combine(_folder, "a.xml"), Path.Combine(_folder, "a.csv"));
        BusRecord.Save(xml, Entries(_window.Bus.Last));
        ProjectView.SaveTable(csv, Telegrams.Lines);
        Assert.Contains(";1.1.1;Switch 2-fold;0/0/1;Pantry;Response;On;1;", File.ReadAllText(csv));
        Assert.Contains("RawData=\"2900", File.ReadAllText(xml));
        var record = _window.ShowTelegrams(xml);
        Settle();
        Assert.Equal(Telegrams.Lines.Select(l => string.Join("|", l.Cells)), ((BusView)record.Content).Lines.Select(l => string.Join("|", l.Cells)));
        record.Close();
    });

    private static RecordEntry[] Entries(IEnumerable<Heard> all) => [.. all.Select(h => new RecordEntry(h))];

    /// <summary>An app may show several files in the same window, one after the other.</summary>
    [Fact]
    public void A_second_file_with_telegrams_comes_after_the_first() => WithBus((bus, at) =>
    {
        HearSome(at);
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => _window.Bus.Last.Count == 4);
        var (first, second) = (Path.Combine(_folder, "first.xml"), Path.Combine(_folder, "second.xml"));
        BusRecord.Save(first, Entries(_window.Bus.Last.Take(3)));
        BusRecord.Save(second, Entries([_window.Bus.Last[3]]));
        var root = _window.Model!.Root;
        root.DisplayMonitorFileAsync(first, true, false);
        root.DisplayMonitorFileAsync(second, true, false);
        Settle();
        var window = Application.Current.Windows.OfType<Window>().Single(w => w.Title == "second.xml");
        Assert.Equal([1, 2, 3, 4], ((BusView)window.Content).Lines.Select(l => l.Number));
        root.DisplayMonitorFileAsync(second, true, true);
        Settle();
        Assert.Single(((BusView)window.Content).Lines);
        window.Close();
    });

    [Fact]
    public void A_value_is_written() => WithBus((bus, at) =>
    {
        Watch();
        Telegrams.Address.Text = "0/0/1";
        Settle();
        Assert.True(Telegrams.WriteButton.IsEnabled);
        Assert.Equal(["On", "Off"], Telegrams.Value.Items.Cast<string>());
        Assert.Empty(bus.All);
        Telegrams.Value.Text = "off";
        Click("Write");
        Until(() => Text.Contains("0/0/1 Kitchen: Off (sent)", StringComparison.Ordinal));
        Assert.Equal([0], bus.Devices[0].Groups[1]);
        _window.Bus.Close();
        Until(() => !Telegrams.WriteButton.IsEnabled);
    });

    /// <summary>Answers the questions that something brings up. The desktop of the tests has no boxes for them.</summary>
    private static string Answer(bool yes, Action what) => string.Concat(Answer(_ => yes, what));

    /// <returns>The questions.</returns>
    private static List<string> Answer(Func<string, bool> yes, Action what)
    {
        var asked = new List<string>();
        Portable.Windows.HiddenHost.Answer = text => { asked.Add(text); return yes(text) ? 1 : 2; };
        try { what(); Settle(); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        return asked;
    }

    private static BusWindow Result(Func<BusWindow, bool> isDone)
    {
        BusWindow? w = null;
        Until(() => (w = Application.Current.Windows.OfType<BusWindow>().FirstOrDefault()) != null && isDone(w));
        return w!;
    }

    private static string[] LinesOf(BusWindow w) => w.AsText.Split(Environment.NewLine);

    /// <summary>It waits for its turn as a download does, and what became of it is kept.</summary>
    [Fact]
    public void Device_info_is_among_the_pending_operations() => WithBus((bus, at) =>
    {
        Select("1.1.1");
        _window.Tree.Focus();
        Press('I', true);
        UntilOver(1);
        Settle();
        Assert.Equal("1.1.1 Switch 2-fold | Device info | 100 | Finished", Jobs);
        // The sidebar tells of it. No window comes up, and the table is as it was.
        Assert.True(_window.TablePage.IsSelected && _window.SidebarOperations.IsVisible);
        Assert.Empty(Application.Current.Windows.OfType<BusWindow>());
        Assert.Equal("History (1)", _window.SidebarOperations.HistoryButton.Content);
        Assert.Empty(bus.Changes);

        // The card folds out, and has all that the device has told.
        var cards = _window.SidebarOperations.Cards;
        Assert.DoesNotContain("00FA:01020304", Text);
        Click(Below(cards).OfType<Fold>().Single());
        Settle();
        Assert.Contains("00FA:01020304", Text);
        Assert.Equal(
        [
            "[General]", "Individual address: 1.1.1", "Mask version: 07B0 (7.B0)", "Manufacturer: Test maker (00FA)", "Serial number: 00FA:01020304", "[Operation]", "Connection: 1.1.250 Lab", "Start", "End",
        ], _window.Jobs.Lines[0].Details.Select(d => d.IsHead ? $"[{d.Name}]" : d.Name is "Start" or "End" ? d.Name : $"{d.Name}: {d.Value}"));
        CaptureDemo(_frame, "device-info-history");
        // The same is a report, to print or to keep.
        InWindow<SheetsWindow>(() => Click(Below(cards).OfType<ToolButton>().Single(b => b.IsVisible && Equals(b.ToolTip, "Open the result"))), w =>
        {
            Settle();
            Assert.Equal("Device info of 1.1.1 Switch 2-fold", w.Title);
            var text = new System.Windows.Documents.TextRange(((System.Windows.Documents.FlowDocument)w.View.Document).ContentStart, ((System.Windows.Documents.FlowDocument)w.View.Document).ContentEnd).Text;
            Assert.StartsWith("Device info of 1.1.1 Switch 2-fold\r\nGeneral\r\nIndividual address\t1.1.1\r\nMask version\t07B0 (7.B0)", text);
            CaptureDemo(w, "device-info-report");
        });

        // Why there is no answer is kept too.
        Select("1.1.2");
        _window.Tree.Focus();
        Press('I', true);
        UntilOver(2);
        Assert.EndsWith("| 1.1.2 does not respond. The device is not connected, has no power or has another individual address.", Jobs);
        Assert.Equal((true, false), (_window.Jobs.Lines[1].IsFailed, _window.Jobs.Lines[1].HasResult));

        // A device that the project does not have is asked by its address.
        InWindow<FormWindow>(() => Menu("Bus", "Device info by _address…"), w => { Assert.Contains("1.1.2", Text); Below(w).OfType<TextBox>().First().Text = "1.1.7"; Press(Enter); });
        UntilOver(3);
        Assert.EndsWith("\n1.1.7  | Device info | 100 | Finished", Jobs);
        Assert.Empty(Application.Current.Windows.OfType<BusWindow>());

        // The panel has the same list, and opens the results too.
        Menu("View", "Pending O_perations");
        var list = Assert.Single(_window.WorkPanels, p => p.Kind == "Pending Operations").Jobs!;
        Assert.Equal("2 finished, 1 failed", list.About.Text);
        list.Jobs.SelectedIndex = 1;
        Settle();
        Assert.False(list.OpenButton.IsEnabled);
        list.Jobs.SelectedIndex = 2;
        Settle();
        InWindow<SheetsWindow>(() => Click(list.OpenButton), w => Assert.Equal("Device info of 1.1.7", w.Title));
        // Several devices are asked one after the other.
        _window.FocusPanel(null);
        Select("1.1  ");
        _window.SelectRows([.. _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>()]);
        Settle();
        Menu("Edit", "Device I_nfo");
        UntilOver(5);
        Assert.Equal(["1.1.1", "1.1.2"], _window.Jobs.Lines.Skip(3).Select(l => l.Address));
    });

    /// <summary>Whoever only looks at a device has not worked on the project.</summary>
    [Fact]
    public void To_ask_a_device_is_no_change_of_the_project() => WithBus((bus, at) =>
    {
        var file = _window.Model!.File;
        file.Tracing.Level = SixSeven.Core.TraceLevel.Detailed;
        file.Save(Path.Combine(_folder, "house.knxproj"));
        var entries = file.Tracing.Entries.Count;
        Assert.False(file.IsChanged);
        _window.Model.Root.ReadDeviceInfo(_window.Model.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.Address == 1), true);
        UntilOver(1);
        Assert.Equal((false, entries), (file.IsChanged, file.Tracing.Entries.Count));
    });

    [Fact]
    public void What_is_only_read_ends_with_the_project() => WithBus((bus, at) =>
    {
        bus.Devices[0].Deaf = 100;
        Select("1.1.1");
        _window.Tree.Focus();
        Press('I', true);
        Until(() => _window.Jobs.Lines.SingleOrDefault() is { IsRunning: true });
        var line = _window.Jobs.Lines[0];
        Assert.Equal("", Answer(false, () => Assert.True(_window.CloseProject())));
        Until(() => line.IsOver);
        // The next project begins with a list of its own.
        Assert.Empty(_window.Jobs.Lines);
    });

    /// <summary>The project is open in two windows, and devices are asked in the one that is closed then. There is one bus and one queue, so both show the same.</summary>
    [Fact]
    public void What_is_done_with_devices_is_seen_in_all_windows_of_the_project() => WithBus((bus, at) =>
    {
        _window.NewWorkTab();
        Settle();
        var (first, second) = (_window, Pull(_window.Work[1]).Current);
        Settle();
        // One question is lost and asked once more, which takes some seconds.
        (bus.Devices[0].Hears, bus.Devices[0].Deaf) = (2, 1);
        foreach (var d in first.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().OrderBy(d => d.Address)) ((IShellCallbacks)first).Operate(d, Knx.Ets.Common.Types.OnlineOperationType.DeviceInfo, false, null, null, (_, _) => { }, _ => { });
        Until(() => first.Jobs.Lines is [{ IsRunning: true }, _]);
        Click(second.SidebarOpsBtn);
        Settle();
        Assert.Equal(first.Jobs.Lines, second.SidebarOperations.Cards.Items.Cast<JobLine>());
        first.Frame.Close();
        Settle();
        Assert.Empty(first.Jobs.Lines);
        _frame = second.Frame;
        Until(() => second.Jobs.Lines is { Count: 2 } all && all.All(l => l.IsOver), 2000);
        Assert.Equal(("Finished", false, true), (second.Jobs.Lines[0].State, second.Jobs.Lines[0].IsFailed, second.Jobs.Lines[0].HasResult));
        Assert.Equal("1.1.2 does not respond. The device is not connected, has no power or has another individual address.", second.Jobs.Lines[1].State);
        // It can still be stopped there, and what was over is still known.
        bus.Devices[0].Deaf = 100;
        ((IShellCallbacks)second).Operate(second.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.Address == 1), Knx.Ets.Common.Types.OnlineOperationType.DeviceInfo, false, null, null, (_, _) => { }, _ => { });
        Until(() => second.Jobs.Lines is [_, _, { IsRunning: true }]);
        second.Jobs.StopThemAll();
        Until(() => second.Jobs.Lines[2].IsOver);
        Assert.Equal("Stopped", second.Jobs.Lines[2].State);
    });

    /// <summary>Devices answer to the address of the interface. A coupler leads the answer away when that is not of the line where the interface is.</summary>
    [Fact]
    public void An_interface_that_is_in_no_line_of_the_project_is_told_of_once() => WithBus((bus, at) =>
    {
        // The interface is 1.1.250, and there is such a line.
        void Ask(string device, int n) { Select(device); _window.Tree.Focus(); Press('I', true); UntilOver(n); Settle(); }
        Ask("1.1.1", 1);
        Assert.Empty(NoticesNow);

        _window.Model!.Project.DefaultInstallation.Areas.Of<Area>().Single().Lines.Of<Knx.Ets.Sdk.Project.Line>().Single().Address = 4;
        bus.Devices.Add(new VirtualDevice(0x1401));
        Settle();
        Ask("1.4.1", 2);
        // It is said, and nobody has to wait for the user: the device has answered.
        Assert.Equal(["Warning: Interface address 1.1.250: line 1.1 is not in the project. If devices do not respond, assign a free individual address of the connected line to the interface."], NoticesNow);
        Assert.Equal("Connection Settings…", Assert.Single(_window.Notices[0].Actions).Name);
        Assert.EndsWith("| Device info | 100 | Finished", Jobs);
        _window.Notices.CloseAll();
        Ask("1.4.1", 3);
        Assert.Empty(NoticesNow);

        // Another project may be of another house.
        Portable.Windows.HiddenHost.Answer = _ => 7;
        try { Assert.True(_window.CloseProject()); Settle(); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        Open();
        _window.Model!.Project.DefaultInstallation.Areas.Of<Area>().Single().Lines.Of<Knx.Ets.Sdk.Project.Line>().Single().Address = 4;
        Settle();
        Until(() => _window.Bus.Info.IsOn);
        Ask("1.4.1", 1);
        Assert.Single(NoticesNow);
        // It is not true any more when the interface gets another address, or the project the line.
        _window.Model.Project.DefaultInstallation.Areas.Of<Area>().Single().Lines.Add("Garden", 1);
        Settle();
        _window.Bus.Close();
        Until(() => NoticesNow.Length == 0);
    });

    /// <summary>The menu leads to the page that does it, with the line where the user is.</summary>
    [Fact]
    public void Devices_are_looked_for() => WithBus((bus, at) =>
    {
        _window.Model!.Project.DefaultInstallation.Areas.Of<Area>().Single().Lines.Add("Garden", 1);
        Settle();
        Select("1.1.1");
        Menu("Bus", "Find devices…");
        Settle();
        var scanner = Diagnosis.Scanner!;
        Assert.Equal((DiagnosticsView.Scan, "1.1"), (Diagnosis.Page, scanner.Range.Text));
        // What is typed takes the place of what is proposed.
        Type("1");
        Assert.Equal("1", scanner.Range.Text);
        scanner.Range.Text = "1.1.1 - 1.1.9";
        Press(Enter);
        Until(() => scanner.Rows.Length == 3 && !scanner.IsBusy, 3000);
        Assert.Equal(["1.1.1 Mask matched", "1.1.2 No response", "1.1.7 Outside project"], scanner.Rows.Select(r => $"{r.Address} {r.Result}"));
        Assert.Empty(bus.Changes);

        // Another line is proposed when the user is there.
        Select("1.2  Garden");
        Menu("Bus", "Find devices…");
        Settle();
        Assert.Same(scanner, Diagnosis.Scanner);
        Assert.Equal("1.2", scanner.Range.Text);
    });

    /// <summary>Apps ask the program to do something with a device, and hear how it goes on.</summary>
    [Fact]
    public void What_apps_want_is_done_one_after_the_other() => WithBus((bus, at) =>
    {
        var root = _window.Model!.Root;
        var events = new List<string>();
        _window.Model.Project.OnOnlineOperationsEvent += (_, e) => { if (e is OnlineOperationStateChangedEventArgs s) events.Add($"{s.OperationType} {s.Device.Address} {s.State} {s.ErrorMessage}".TrimEnd()); };
        var devices = _window.Model.Project.DefaultInstallation.AllDevices.Of<Device>().OrderBy(d => d.Address).ToList();
        Assert.True(root.IsConnectionAvailable(devices[0]));
        Assert.True(root.ReadDeviceInfo(devices[0], true));
        Assert.True(root.ReadDeviceInfo(devices[1], false));
        root.ResetDevice(devices[0]);
        Until(() => events.Count == 9);
        Assert.Equal(
        [
            "DeviceInfo 1 Waiting", "DeviceInfo 1 Running", "DeviceInfo 2 Waiting", "ResetDevice 1 Waiting", "DeviceInfo 1 Finished",
            "DeviceInfo 2 Running", "DeviceInfo 2 Failed 1.1.2 does not respond. The device is not connected, has no power or has another individual address.",
            "ResetDevice 1 Running", "ResetDevice 1 Finished",
        ], events);
        // All of it is in the list, also what is only read.
        Assert.Equal(["Device info | 100", "Device info | 1.1.2 does not respond. The device is not connected, has no power or has another individual address.", "Restart device | 100"], _window.Jobs.Lines.Select(l => $"{l.What} | {(l.IsFailed ? l.State : l.Percent)}"));
        Assert.Empty(Application.Current.Windows.OfType<BusWindow>());
        Assert.True(_window.SidebarOperations.IsVisible);
        // The first was asked with its group addresses, and these are compared with the project.
        Assert.Equal("2 group objects differ from the project", _window.Jobs.Lines[0].State);
        Assert.Equal(["Object 1 Channel A: Switch: 0/0/1  (in the project: 0/0/1, 2/1/1)", "Object 9: 0/0/2  (in the project: none)"],
            _window.Jobs.Lines[0].Details.SkipWhile(d => d.Name != "Group communication").Skip(1).TakeWhile(d => !d.IsHead).Select(d => $"{d.Name}: {d.Value}"));
        Assert.Equal(1, bus.Devices[0].Restarts);

        // What waits is not begun any more, and what is done now is stopped.
        events.Clear();
        bus.Devices[0].Deaf = 100;
        root.ReadDeviceInfo(devices[0], false);
        root.ReadDeviceInfo(devices[1], false);
        root.CancelPendingOperations();
        Until(() => events.Count == 6);
        Assert.Equal(["DeviceInfo 1 Waiting", "DeviceInfo 1 Running", "DeviceInfo 2 Waiting", "DeviceInfo 2 Canceled", "DeviceInfo 1 Canceling", "DeviceInfo 1 Canceled"], events);

        // A file with telegrams, in one window for all.
        var xml = Path.Combine(_folder, "app.xml");
        BusRecord.Save(xml, Entries(_window.Bus.Last));
        root.DisplayMonitorFileAsync(xml, true, true).Wait();
        root.DisplayMonitorFileAsync(xml, true, true).Wait();
        Settle();
        var shown = Assert.Single(Application.Current.Windows.OfType<Window>(), w => w.Title == "app.xml");
        Assert.Equal(_window.Bus.Last.Count, ((BusView)shown.Content).Lines.Count);
        foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w.Owner == _frame).ToList()) w.Close();
    });

    [Fact]
    public void The_bus_goes_into_the_session() => WithBus((bus, at) =>
    {
        SessionServer? server = null;
        _window.StartSession = (store, name) => server ??= new(store, name);
        _window.Person = "Anna";
        _window.BeginSession("sample");
        using (server)
        using (var other = Join("sample"))
        {
            Until(() => other.Bus.Info.IsOn && _window.Bus == _window.Session!.Bus && _window.Bus.Info.IsOn);
            Assert.Equal("Lab", other.Bus.Info.Way!.Name);
            Assert.Equal([1], Task.Run(() => other.Bus.Link!.ReadGroup(1)).Result!.Value!);
            Until(() => Telegrams.Lines.Count == 2);
            Assert.Contains("| Read |  |  | Boris", Monitor);
            // Who leaves has no bus any more, and the others still have it.
            Assert.True(_window.CloseProject());
            Settle();
            Assert.Equal(BusState.Off, _window.Bus.Info.State);
            Assert.Empty(Telegrams.Lines);
            Assert.True(other.Bus.Info.IsOn);
        }
    });

    [Fact]
    public void It_is_told_why_there_is_no_connection() => WithBus((bus, at) =>
    {
        var told = Answer(true, () =>
        {
            _window.Connect(new BusWay(BusKind.Tunnel, "Nowhere") { Host = "127.0.0.1", Port = 1, IsTcp = true });
            for (var i = 0; i < 1000 && _window.Bus.Info.State != BusState.Off; i++) { Thread.Sleep(10); Settle(); }
            // The window hears of it a moment later.
            Settle(100);
        });
        Assert.Contains("Connection to Nowhere failed: 127.0.0.1:1 cannot be reached", told);
        Assert.Contains("No connection to the bus", Text);
    }, false);
}
