using System.IO;
using System.Windows;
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
        _terminal.Do(() =>
        {
            // The view is a setting that the project keeps, and nobody is there to be asked about saving it.
            _frame.Current.Model!.File.Save(Path.Combine(_folder, "house.knxproj"));
            _frame.Close();
        });
        AppContext.SetData(Place, _before);
        _terminal.Screen.Resize(Terminal.Columns, Terminal.Rows);
        TestFolder.Delete(_folder);
    }

    [Fact]
    public void Rooms_and_devices_are_seen_and_a_programming_button_is_pressed()
    {
        _terminal.Until("▲     ▼");
        _terminal.Until("○ 1.1.1 Push button");
        _terminal.Click("Prog");
        _terminal.Until("● 1.1.1 Push button");
        _terminal.Until("Programming mode");

        // First there are rooms, and then the devices side by side.
        _terminal.Click("Devices");
        _terminal.Until(rows => rows.Any(r => r.Contains("1.1.1 Push button") && r.Contains("1.1.2 Dimmer")), "Two devices side by side");
        _terminal.Click("Worktop");
        _terminal.Until("Group objects 1.1.1 Push button");
        _terminal.Until("1/1/1");
    }
}
