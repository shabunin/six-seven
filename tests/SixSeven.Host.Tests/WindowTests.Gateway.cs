using System.Windows.Controls.Primitives;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>The app of a made-up DALI gateway, with the gateway on the virtual bus: what apps for devices do, as far as we have seen it.</summary>
public sealed partial class WindowTests
{
    /// <summary>The sample with its two gateways is open, and both are on the bus. The first one has three lamps, the other one has one.</summary>
    private void WithGateways(Action<VirtualBus> test) => With(() =>
    {
        var bus = new VirtualBus { Devices = { VirtualGateway.At(0x1114, (0, 6, 1), (1, 6, 2), (5, 1, 0)), VirtualGateway.At(0x1115, (3, 6, 0)) } };
        using var at = new VirtualInterface(bus);
        _window.Add(TestApps.PackGateway(_folder, help: HelpTests.Sample()));
        _window.Show(ProjectWorkspace.Of(GatewaySample.Open()));
        _window.Bus.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = at.Port });
        Until(() => _window.Bus.Info.IsOn);
        try { test(bus); }
        finally { _window.Bus.Close(); }
    });

    [Fact]
    public void The_app_of_a_gateway_finds_its_lamps_on_the_bus() => WithGateways(bus =>
    {
        Gateway("1.1.20");
        Click("Lamps");
        // It reads a choice as a number, although the choice has other bytes for the device.
        Press("Search");
        Until(() => Text.Contains("3 lamps found", StringComparison.Ordinal));
        Assert.Contains("Emergency", Text);
        Assert.Contains("Lamp 5", Text);
        Assert.DoesNotContain("Lamp 3", Text);
        Assert.All(bus.Said.Where(t => !t.IsGroup), t => Assert.Contains((ushort)0x1114, new[] { t.Source, t.Destination }));
    });

    [Fact]
    public void A_page_that_takes_its_signs_out_of_a_library_of_ETS_is_whole() => WithGateways(_ =>
    {
        var panel = Gateway("1.1.20").UI!;
        var fold = Below(panel).OfType<ToggleButton>().Single(b => b.Content as string == "More");
        string Sign() => ((System.Windows.Media.ImageBrush)Below(fold).OfType<Border>().First().Background).ImageSource.ToString()!;
        Assert.Contains("More", Text);
        Assert.EndsWith("plus.png", Sign());
        Assert.DoesNotContain("Emergency lamps", Text);
        Press("More");
        Assert.EndsWith("minus.png", Sign());
        Assert.Contains("Emergency lamps", Text);
        Assert.DoesNotContain(Logged, l => l.StartsWith("ERROR", StringComparison.Ordinal));
    });

    [Fact]
    public void An_app_has_a_window_of_Windows_Forms() => WithGateways(_ =>
    {
        Gateway("1.1.20");
        Press("More");
        var gateway = GatewaySample.Gateway(_window.Model!.Model, 20);
        object? Setting(string name) => gateway.ParameterInstanceRefs.FindByName(name).Value;
        InWindow<Window>(() => Press("Groups…"), w =>
        {
            CaptureDemo(w, "groups");
            Assert.Equal(4, Below(w).OfType<DataGridRow>().Count());
            Assert.Equal(2, Below(w).OfType<Image>().Count(i => i.Source is System.Windows.Media.Imaging.BitmapSource { PixelWidth: 16 }));
            // A button in a row.
            Click("Blink", 1);
            Until(() => Text.Contains("Group 2 blinks", StringComparison.Ordinal));
            Click("Blink", 3);
            Until(() => Text.Contains("Group 4 has no lamps", StringComparison.Ordinal));
            // A list in a row, and one that the app draws.
            Click("▾", 1);
            Settle(100);
            CaptureDemo(w, "groups-list");
            Click("10 s");
            Click(Below(w).OfType<ComboBox>().Single(b => b.Items.Count == 3));
            Settle(100);
            CaptureDemo(w, "groups-light");
            Press(Down);
            Press(Down);
            Press(Enter);
            InWindow<Help.HelpWindow>(() => Click("Help"), help =>
            {
                Until(() => new System.Windows.Documents.TextRange(help.Page.Viewer.Document.ContentStart, help.Page.Viewer.Document.ContentEnd).Text.Contains("Вторая страница", StringComparison.Ordinal));
            });
            Click("OK");
        }, "Groups");
        Assert.Equal((2, 10, 2, "ff3366ff"), (Convert.ToInt32(Setting("fade1")), Convert.ToInt32(Setting("fade2")), Convert.ToInt32(Setting("fade3")), ((System.Drawing.Color)Setting("light")!).Name));
        // All of it was one step.
        _window.Model!.Project.UndoManager.Undo();
        Assert.Equal((2, "ff00cc66"), (Convert.ToInt32(Setting("fade2")), ((System.Drawing.Color)Setting("light")!).Name));
        Assert.DoesNotContain(Logged, l => l.StartsWith("ERROR", StringComparison.Ordinal));
    });
    private const int Down = 0x28;
}
