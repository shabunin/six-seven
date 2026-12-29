using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SixSeven.Bus;
using VirtualHouse = VirtualDevices.Tests.House;

namespace SixSeven.Host.Tests;

// The app Virtual devices as it comes with the program. Its devices are loaded over the network like all others.
public sealed partial class WindowTests
{
    /// <summary>Opens the project of a small house, and the app with its devices. What is loaded goes into the folder of the test.</summary>
    private void WithVirtualDevices(Action<FrameworkElement> test) => With(() =>
    {
        const string folder = "SixSeven.VirtualDevices";
        var before = AppContext.GetData(folder);
        AppContext.SetData(folder, Path.Combine(_folder, "virtual-devices"));
        try
        {
            _window.Show(ProjectWorkspace.Of(VirtualHouse.Open()));
            var page = _window.Start(_window.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../VirtualDevices/debug/VirtualDevices.etsapp")))!)!;
            Settle();
            Assert.False(page.HasFailed, string.Join("\n", Logged));
            test((FrameworkElement)page.UI!);
        }
        finally
        {
            _window.Bus.Close();
            AppContext.SetData(folder, before);
        }
    }, 120);

    private static string TextIn(FrameworkElement app) => string.Join("\n", Below(app).OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));
    private static Button ButtonIn(FrameworkElement app, string name) => Below(app).OfType<Button>().Single(b => b.IsVisible && AutomationProperties.GetName(b) == name);
    /// <summary>Presses the programming button of the first device that the list calls so. A new device has its serial number in the name too.</summary>
    private void PressProg(FrameworkElement app, string device)
    {
        var name = $"Programming button of {device}";
        Button? Find() => Below(app).OfType<Button>().FirstOrDefault(b => b.IsVisible && $"{AutomationProperties.GetName(b)}," is var n && n.StartsWith(name + ",", StringComparison.Ordinal));
        // The list makes the rows that there is no room for only when it has time, or when somebody scrolls to them.
        var list = (ListBox)app.FindName("Devices");
        for (var i = 0; i < list.Items.Count && Find() == null; i++) { list.ScrollIntoView(list.Items[i]); Settle(); }
        var button = Find();
        Assert.True(button != null, $"There is no {name}:\n{TextIn(app)}");
        button.BringIntoView();
        Settle();
        Click(button);
    }

    [Fact]
    public void The_settings_of_an_app_are_something_to_save() => WithVirtualDevices(app =>
    {
        Assert.False(_window.Model!.File.IsChanged || _window.SaveItem.IsEnabled);
        Click((Button)app.FindName("Fast"));
        Settle();
        // They are in the project, and no step tells of it.
        Assert.True(_window.Model.File.IsChanged && _window.SaveItem.IsEnabled);
        Assert.False(_window.UndoItem.IsEnabled);
        Assert.Contains(" *", _window.Title);
    });

    [Fact]
    public void Virtual_devices_are_loaded_by_the_program_and_work() => WithVirtualDevices(app =>
    {
        // Another program may have the usual port. The app shows which one it has got.
        var at = "";
        Until(() => (at = ((TextBlock)app.FindName("Interface")).Text) != "");
        _window.SearchInterfaces = (_, _) => Task.FromResult<IReadOnlyList<BusChoice>>([new(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = int.Parse(at.Split(':')[1]) }, "Lab", at, "1.1.255", "Tunnels")]);
        Connect();
        Until(() => TextIn(app).Contains("1 client", StringComparison.Ordinal));
        CaptureDemo(_frame, "virtual-devices-new");

        // The program says which device it waits for, and somebody has to know its button. All of them look the same here.
        Load("1.1.1");
        Until(() => _window.Jobs.Lines[^1].State == "Press the programming button of device 1.1.1", 2000);
        Assert.DoesNotContain("1.1.1", TextIn(app));
        CaptureDemo(_frame, "virtual-devices-request");
        PressProg(app, "Switch 2-fold");
        UntilOver(1);
        Until(() => TextIn(app).Contains("1.1.1 Push button\nRunning", StringComparison.Ordinal));
        // Without anybody.
        Click((CheckBox)app.FindName("Automatic"));
        Load("1.1.2");
        UntilOver(2);
        Assert.All(_window.Jobs.Lines, l => Assert.Equal("Loaded", l.State));
        CaptureDemo(_frame, "virtual-devices-loaded");

        Click(ButtonIn(app, "Worktop light, up"));
        Until(() => TextIn(app).Contains("100 %", StringComparison.Ordinal));
        CaptureDemo(_frame, "virtual-devices-on");
        // The program finds nothing that is otherwise.
        _window.FocusPanel(null);
        Menu("Download", "_Compare Device");
        UntilOver(3);
        var compared = Application.Current.Windows.OfType<CompareWindow>().Single();
        Assert.Equal("No differences", compared.Rows.Single().State);
        compared.Close();
        Assert.DoesNotContain(Logged, l => l.StartsWith("WARN", StringComparison.Ordinal) || l.StartsWith("ERROR", StringComparison.Ordinal));

        // All of it can be read in every theme: what is loaded and what is not, a light, a tile that is selected, and its values.
        _frame.Height = 1000;
        PressProg(app, "Switch 2-fold");
        Click(Below(app).OfType<Button>().Last(b => b.IsVisible && AutomationProperties.GetName(b) == "Worktop light"));
        Until(() => TextIn(app).Contains("Programming mode", StringComparison.Ordinal) && TextIn(app).Contains("Worktop, status", StringComparison.Ordinal));
        var reader = new Reader();
        foreach (var skin in Skin.All)
            foreach (var shade in new[] { "", Taste.Dark })
            {
                Wear(skin.Id, shade);
                Keep(_frame, $"{NameOf(skin.Id, shade)}-virtual-devices");
                reader.Read(app, NameOf(skin.Id, shade));
            }
        Assert.True(reader.Found.Count == 0, string.Join("\n", reader.Found.Take(40)));

        void Load(string device)
        {
            _window.FocusPanel(null);
            Select(device);
            Menu("Download", "Download _All");
        }
    });
}
