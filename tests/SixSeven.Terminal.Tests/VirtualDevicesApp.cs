using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using SixSeven.Bus;
using SixSeven.Host;
using SixSeven.Sdk.Tests;
using VirtualHouse = VirtualDevices.Tests.House;

namespace SixSeven.Terminal.Tests;

/// <summary>The app Virtual devices in a terminal, as it comes with the program.</summary>
public sealed class VirtualDevicesApp : IDisposable
{
    /// <summary>Where the app keeps what is loaded. This is what --data does.</summary>
    private const string Place = "SixSeven.VirtualDevices";

    private readonly Terminal _terminal;
    private readonly string _folder = Directory.CreateTempSubdirectory("six-terminal-").FullName;
    private readonly object? _before = AppContext.GetData(Place);
    private readonly MainWindow _frame;

    public VirtualDevicesApp(Terminal terminal)
    {
        _terminal = terminal;
        AppContext.SetData(Place, Path.Combine(_folder, "virtual-devices"));
        terminal.Screen.Resize(140, 50);
        _frame = terminal.Get(() =>
        {
            var frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache")) { WindowState = WindowState.Maximized };
            frame.Show();
            frame.Current.Show(ProjectWorkspace.Of(VirtualHouse.Open()));
            frame.Current.Start(frame.Current.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../VirtualDevices/debug/VirtualDevices.etsapp")))!);
            return frame;
        });
    }

    public void Dispose()
    {
        // Nobody is there to be asked. Neither about a download that a failed test has left behind…
        _terminal.Do(() => ((IShellCallbacks)_frame.Current).CancelOperations());
        for (var i = 0; i < 250 && _terminal.Get(() => _frame.Current.Jobs.Lines.Any(l => !l.IsOver)); i++) Thread.Sleep(20);
        _terminal.Do(() =>
        {
            // …nor about the view, which is a setting that the project keeps.
            _frame.Current.Model!.File.Save(Path.Combine(_folder, "house.knxproj"));
            _frame.Close();
        });
        AppContext.SetData(Place, _before);
        _terminal.Screen.Resize(Terminal.Columns, Terminal.Rows);
        TestFolder.Delete(_folder);
    }

    [Fact]
    public void Devices_are_loaded_and_then_seen_in_rooms_and_side_by_side()
    {
        // New ones have nothing but their product, and that is the same for all of them here.
        _terminal.Until("No devices loaded");
        _terminal.Until("○ Switch 2-fold");
        var way = Regex.Match(string.Join('\n', _terminal.Until("127.0.0.1:")), @"127\.0\.0\.1:(\d+)");
        _terminal.Do(() => _frame.Current.Bus.Open(new(BusKind.Tunnel, "Virtual devices") { Host = "127.0.0.1", Port = int.Parse(way.Groups[1].Value) }));
        _terminal.Until("Bus connected");
        // The devices here start at once.
        _terminal.Do(() => _frame.Current.Bus.Link!.StartTime = TimeSpan.Zero);
        _terminal.Until("1 client");
        foreach (var (address, name) in new[] { ("1.1.1", "Push button"), ("1.1.2", "Dimmer") })
        {
            _terminal.Click($"{address}  ");
            _terminal.Click("Download");
            // There is room for one line of it only.
            _terminal.Until("Press the programming button of");
            _terminal.Until($"device {address}");
            // The button of the first one that is still new.
            var y = _terminal.Find("○ Switch 2-fold").Y;
            _terminal.Click(_terminal.Until("○ Switch 2-fold")[y].IndexOf("Prog", StringComparison.Ordinal), y);
            _terminal.Until("● Switch 2-fold");
            _terminal.Until("Programming mode");
            _terminal.Until(rows => rows.Any(r => r.Contains($"○ {address} {name}")), $"{name} with its address", 30);
        }
        _terminal.Until("▲     ▼");

        // First there are rooms, and then the devices side by side.
        _terminal.Click("Devices");
        _terminal.Until(rows => rows.Any(r => r.Contains("1.1.1 Push button") && r.Contains("1.1.2 Dimmer")), "Two devices side by side");
        _terminal.Click("Worktop");
        _terminal.Until("Group objects 1.1.1 Push button");
        _terminal.Until("1/1/1");
    }
}
