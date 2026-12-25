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
        _window.SearchInterfaces = _ => Task.FromResult<IReadOnlyList<BusChoice>>([new(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port }, "Lab", $"127.0.0.1:{at.Port}", "1.1.0", "Tunnels")]);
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
        Until(() => _window.Bus.Info.IsOn);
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
    public void An_interface_keeps_its_name_when_only_its_address_is_typed()
    {
        var file = Path.Combine(_folder, "ways.json");
        ConnectWindow.Remember(file, new(BusKind.Tunnel, "Lab") { Host = "10.0.0.7" });
        ConnectWindow.Remember(file, ConnectWindow.WayTo("10.0.0.8"));
        ConnectWindow.Remember(file, ConnectWindow.WayTo("10.0.0.7"));
        Assert.Equal(["Lab", "10.0.0.8"], ConnectWindow.Remembered(file).Select(w => w.Name));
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
        Until(() => _window.Bus.Info.IsOn);
        Watch();
        Assert.True(_window.Bus.Info.ListensOnly);
        Assert.Equal("Listen only", _window.BusQuick.Content);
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
        Assert.Contains("Turn off Listen only", _window.Word.Text);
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
        Settle();
        Assert.Equal("Bus connected", _window.BusQuick.Content);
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
        Telegrams.Telegrams.SelectedIndex = 0;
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
        _window.Save(xml, _window.Bus.Last);
        _window.Save(csv, _window.Bus.Last);
        Assert.Contains(";1.1.1;Switch 2-fold;0/0/1;Pantry;Response;On;1;", File.ReadAllText(csv));
        Assert.Contains("RawData=\"2900", File.ReadAllText(xml));
        var record = _window.ShowTelegrams(xml);
        Settle();
        Assert.Equal(Telegrams.Lines.Select(l => string.Join("|", l.Cells)), ((BusView)record.Content).Lines.Select(l => string.Join("|", l.Cells)));
        record.Close();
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
        Until(() => Text.Contains("0/0/1 Kitchen: Off was written", StringComparison.Ordinal));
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

    [Fact]
    public void Devices_tell_what_they_are() => WithBus((bus, at) =>
    {
        Select("1.1.1");
        InWindow<FormWindow>(() => Menu("Bus", "Device info by _address…"), w => { Assert.Contains("1.1.1", Text); Press(Enter); });
        var info = Result(w => w.IsOver);
        Assert.Equal(
        [
            "1.1.1 Switch 2-fold", "Mask version\t07B0 (7.B0)", "Manufacturer\tTest maker (00FA)", "Serial number\t00FA:01020304",
            "Object 1 Channel A: Switch\t0/0/1  (in the project: 0/0/1, 2/1/1)", "Object 9\t0/0/2  (in the project: none)",
        ], LinesOf(info));
        Assert.Equal("2 group objects have other group addresses in the project", info.State);
        Press(27);
        Assert.Empty(Application.Current.Windows.OfType<BusWindow>());

        // What is typed takes the place of what is proposed.
        InWindow<FormWindow>(() => Menu("Bus", "Find devices…"), w => { Type("1"); Press(0xBE); Type("1"); Assert.Equal("11", Below(w).OfType<TextBox>().First().Text.Replace(".", "", StringComparison.Ordinal)); Below(w).OfType<TextBox>().First().Text = "1.1.1 - 1.1.9"; Press(Enter); });
        var found = Result(w => w.IsOver);
        Assert.Equal(["Devices 1.1.1 – 1.1.9", "1.1.1\tSwitch 2-fold\t07B0 (7.B0)", "1.1.2\tTwo channels\t– no answer –", "1.1.7\t– not there –\t07B0 (7.B0)"], LinesOf(found));
        Assert.Equal("2 devices have answered, 1 of the 2 in the project", found.State);
        found.Close();
        Assert.Empty(bus.Changes);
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
            "DeviceInfo 2 Running", "DeviceInfo 2 Failed 1.1.2 does not answer: there is no such device on the bus, or it is off.",
            "ResetDevice 1 Running", "ResetDevice 1 Finished",
        ], events);
        Assert.Equal(2, Application.Current.Windows.OfType<BusWindow>().Count());
        Assert.StartsWith("1.1.1 Switch 2-fold | Restart device | 100 | ", Jobs);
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
        _window.Save(xml, _window.Bus.Last);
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
        Assert.Contains("There is no connection to Nowhere: 127.0.0.1:1 cannot be reached", told);
        Assert.Contains("No connection to the bus", Text);
    }, false);
}
