using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SixSeven.Bus;

namespace SixSeven.Host.Tests;

// Two chapters of the help of the app Virtual devices: what goes wrong with a programming button, and what is seen of a download on the bus.
public sealed partial class WindowTests
{
    private const string WrongProduct = "The device may be a different product than in the project.";
    private static string InUse(string address) => $"Individual address {address} is already in use by another device.";

    /// <summary>The virtual devices do what real ones do, so whoever presses the wrong button gets what they deserve. And there is a way back from it.</summary>
    [Fact]
    public void Mistakes_are_put_right_as_the_help_of_the_app_tells_it() => WithProgram(_ =>
    {
        var you = new HelpReader(this);
        you.Open();
        you.Connect();
        // How many downloads and other commands there were.
        var count = 0;
        string Last() => _window.Jobs.Lines[^1].State;
        void Begin(string device, bool isButton = true)
        {
            you.Device(device);
            Assert.Empty(Answer(_ => true, () => Click(_window.DownloadQuick)));
            count++;
            if (isButton) you.UntilIs($"Press the programming button of device {device}");
        }
        void Over(string state) { you.WaitFor(count); Assert.EndsWith(state, Last()); you.See(); }
        void Give(string device, string address)
        {
            you.Device(device);
            Click(Below(_window).OfType<ButtonBase>().First(b => b.IsVisible && b is ContentControl { Content: "Properties" }));
            Settle(300);
            you.See();
            Write(BoxOf("Address"), address);
            Press(Enter);
            Settle();
        }

        // The wrong button
        Begin("1.0.1");
        you.See();
        you.Prog("KX.tp (D4)");
        Over(WrongProduct);
        you.UntilSays("1.0.1 KX.tp (D4)\nLoad state: Error\nDiffers from project: address, application program");
        Assert.True(you.Says("SA.tp (D7)\nNo address"));
        Assert.Contains($"“{WrongProduct}”", you.Help);
        CaptureHelp("wrong", 457, 78, 863, 420);
        you.See();
        // The same device again, and nobody is asked for a button.
        Begin("1.0.1", false);
        Over(WrongProduct);
        // The way back
        Assert.StartsWith("1.0.1 SA.tp (D7): ", you.Agree(() => { Click(_window.DownloadList); Settle(300); you.See(); TakeOffered("Unload Application and Address…"); }, "Unload application and address"));
        count++;
        Over("Application and individual address unloaded");
        you.UntilSays("KX.tp (D4)\nNo address");
        Begin("1.0.1");
        you.Prog("SA.tp (D7)");
        Over("Loaded");
        you.UntilRuns("1.0.1 SA.tp (D7)");
        you.See();

        // An address that is in use: the actuator does not know its new one yet.
        Give("1.0.1", "1.0.50");
        you.UntilSays("1.0.1 SA.tp (D7)\nRunning\nDiffers from project: address");
        you.See();
        Give("1.0.2", "1.0.1");
        Begin("1.0.1");
        you.Prog("KX.tp (D4)");
        Over(InUse("1.0.1"));
        Assert.Contains($"“{InUse("1.0.1")}”", you.Help);
        Begin("1.0.50", false);
        Over("Loaded");
        // The light is still on.
        Assert.True(you.Says("KX.tp (D4)\nProgramming mode"));
        Begin("1.0.1", false);
        Over("Loaded");
        you.UntilRuns("1.0.50 SA.tp (D7)");
        you.UntilRuns("1.0.1 KX.tp (D4)");
        // They exchange their addresses. A project has each address once too, so one of them has another meanwhile.
        Give("1.0.1", "1.0.60");
        Give("1.0.50", "1.0.1");
        Begin("1.0.1", false);
        Over(InUse("1.0.1"));
        Begin("1.0.60", false);
        Over("Loaded");
        Begin("1.0.1", false);
        Over("Loaded");
        Give("1.0.60", "1.0.2");
        Begin("1.0.2", false);
        Over("Loaded");
        you.UntilRuns("1.0.1 SA.tp (D7)");
        you.UntilRuns("1.0.2 KX.tp (D4)");

        // Two lights at once
        Begin("1.0.3");
        you.Prog("DA.tp (D0)");
        you.Prog("BS.tp (D2)");
        you.UntilIs("2 devices in programming mode, only one is allowed");
        CaptureHelp("two", 457, 78, 863, 420);
        you.See();
        you.Prog("DA.tp (D0)");
        Over("Loaded");
        you.UntilRuns("1.0.3 BS.tp (D2)");
        // A second press turns the light off.
        Begin("1.0.4");
        you.Prog("DA.tp (D0)");
        you.UntilSays("DA.tp (D0)\nProgramming mode");
        you.Prog("DA.tp (D0)");
        you.UntilSays("DA.tp (D0)\nNo address");
        Assert.False(_window.Jobs.Lines[^1].IsOver);
        you.Prog("DA.tp (D0)");
        Over("Loaded");
        // It is pressed twice, but the program has found the device before the light goes off. Nobody takes the address then.
        Begin("1.1.7");
        you.Prog("HE.tp");
        you.UntilIs("1 device in programming mode");
        you.Prog("HE.tp");
        Over("Device 15.15.255 did not accept the individual address 1.1.7.");
        Assert.Contains("“Device 15.15.255 did not accept the individual address 1.0.1.”", you.Help);
        Begin("1.1.7");
        you.Prog("HE.tp");
        Over("Loaded");
        // The second light goes on when the program has found one device. It does not ask again, and both take the address.
        Begin("1.1.5");
        you.Prog("RC.tp");
        you.UntilIs("1 device in programming mode");
        you.Prog("Thermostat");
        you.WaitFor(count);
        you.UntilSays("1.1.5 RC.tp\nLoad state: Error");
        you.UntilSays("1.1.5 Thermostat\nRunning");
        // The wrong one gets its own address, and the right one keeps this one.
        Begin("1.1.6");
        you.Prog("1.1.5 RC.tp");
        Over("Loaded");
        you.UntilRuns("1.1.6 RC.tp");
        you.UntilRuns("1.1.5 Thermostat");
        // A light that was left on. Nobody is asked, and this is the wrong device.
        you.Prog("LM.tp");
        Begin("1.0.10", false);
        Over(WrongProduct);
        you.UntilSays("1.0.10 LM.tp\nLoad state: Error");
        // The other way back: the same device gets what was meant for it.
        Begin("1.0.17");
        you.Prog("1.0.10 LM.tp");
        Over("Loaded");
        you.UntilRuns("1.0.17 LM.tp");
        Begin("1.0.10");
        you.Prog("SC.tp");
        Over("Loaded");
        you.UntilRuns("1.0.10 SC.tp");

        // A project that was not saved
        var place = you.Interface;
        Portable.Windows.HiddenHost.Answer = _ => 7; // No
        try { Assert.True(_window.CloseProject()); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        Settle();
        Click(Below(_window.RecentFiles).OfType<TextBlock>().First(b => b.IsVisible && b.Text == "Virtual devices"));
        Until(() => _window.WorkPanels.Count == 1);
        you.Again();
        you.UntilSays("1.0.1 SA.tp (D7)\nRunning");
        // The interface went with the project, and the program has waited until it is there again. It is at another place now if another program has left the usual port, or has taken it.
        if (you.Interface != place) you.Connect();
        else
        {
            you.UntilSays("1 client");
            Until(() => _window.BusQuick.Content is "Bus connected");
            _window.Bus.Link!.StartTime = TimeSpan.Zero;
        }
        count = 0;
        Begin("1.0.1");
        you.Prog("1.0.1 SA.tp (D7)");
        Over("Loaded");
        you.UntilRuns("1.0.1 SA.tp (D7)");
        Begin("1.0.2");
        you.Prog("SP.tp");
        Over(InUse("1.0.2"));

        you.CheckWords(["mistakes"], true);
    }, 600);

    /// <summary>Every step of a download is a telegram on the virtual line. The program shows them like those of a real one.</summary>
    [Fact]
    public void A_download_is_watched_as_the_help_of_the_app_tells_it() => WithProgram(_ =>
    {
        var you = new HelpReader(this);
        you.Open();
        you.Connect();
        var port = int.Parse(((TextBlock)you.App.FindName("Interface")).Text.Split(':')[1]);
        void Monitor(string page)
        {
            Click(Below(_window).OfType<ButtonBase>().First(b => b.IsVisible && b is ContentControl { Content: "Diagnostics" }));
            Settle(300);
            you.See();
            TakeOffered(page);
            Settle(300);
            you.See();
        }
        void Load(string device, string product, int jobs)
        {
            you.Device(device);
            Assert.True(_window.DownloadQuick.IsEnabled);
            Assert.Empty(Answer(_ => true, () => Click(_window.DownloadQuick)));
            you.UntilIs($"Press the programming button of device {device}");
            you.Prog(product);
            you.WaitFor(jobs);
            Assert.Equal("Loaded", _window.Jobs.Lines[^1].State);
        }
        // In a window of its own a monitor shows all columns. Such a window is always in front of the project, so it goes below it.
        Window Alone(int height)
        {
            var panel = _window.WorkPanels.Single(p => p.Diagnostics != null);
            Click(Below(panel.Head).OfType<ButtonBase>().Single(b => b.ToolTip is string tip && tip.StartsWith("Float or dock", StringComparison.Ordinal)));
            Settle(300);
            var w = panel.Floating!;
            (w.Left, w.Top, w.Width, w.Height) = (0, _frame.Height + 20, 1320, height);
            Settle();
            return w;
        }
        // What a new device gets, in this order. All of it is seen by both monitors.
        void HasAll(List<BusLine> lines)
        {
            var at = 0;
            foreach (var what in new[] { "Individual address read", "Individual address response", "Connect", "Individual address write", "Restart", "Device descriptor response", "Authorize request", "Property value write", "Memory write", "Memory response", "Restart" })
                Assert.True((at = lines.FindIndex(at, l => l.What.StartsWith(what, StringComparison.Ordinal)) + 1) > 0, what);
        }

        // The connection of the program itself
        Monitor("Group Monitor");
        var window = Alone(700);
        _frame.Activate();
        Load("1.0.1", "SA.tp (D7)", 1);
        var lines = Telegrams.Lines.ToList();
        HasAll(lines);
        Assert.Contains("these are about 240", you.Help);
        Assert.InRange(lines.Count(l => l.Cut == null), 200, 280);
        // The device answers with the address that it has just been given.
        Assert.Contains(lines, l => (l.From, l.To, l.What) == ("1.0.1", "1.0.255", "Memory response"));
        if (!Telegrams.DetailsButton.IsOn) Click(Telegrams.DetailsButton);
        Settle(300);
        Telegrams.Telegrams.ScrollIntoView(lines[0]);
        ChooseLine(lines.First(l => l.What == "Individual address write"));
        Assert.True(Details.IsVisible);
        CaptureHelp("telegrams", window);
        you.See();
        Assert.Contains("Details", TextIn(window));
        window.Close();
        Settle(300);

        // Another connection beside it
        var first = _window;
        Click(_window.BrandButton);
        Settle(300);
        you.See();
        Click(Below(_window).OfType<TextBlock>().Last(b => b.IsVisible && b.Text == "Virtual devices"), button: 1);
        Settle(300);
        you.See();
        TakeOffered("Open a working copy");
        Until(() => _window != first && _window.Model != null);
        Settle(300);
        var second = _window;
        Assert.Equal("Bus offline", second.BusQuick.Content);
        you.See();
        Find(Answers("Virtual devices", port));
        ShowInterfaces();
        Until(() => Offered.Contains("Virtual devices"));
        you.See();
        TakeOffered("Virtual devices");
        Until(() => second.BusQuick.Content is "Bus connected");
        Monitor("Bus Monitor");
        Click("Start");
        Until(() => second.Bus.Info is { IsOn: true, IsBusMonitor: true });
        first.Come();
        Settle(300);
        Assert.Same(first, _window);
        you.UntilSays("2 clients");
        Load("1.0.2", "KX.tp (D4)", 2);
        second.Come();
        Settle(300);
        lines = [.. Telegrams.Lines.Where(l => l.Cut == null)];
        HasAll(lines);
        // Nobody has the address yet, so nobody acknowledges the question for it. All else is acknowledged.
        Assert.Equal(["Connect", "Connect (repeated)", "Connect (repeated)", "Connect (repeated)"], lines.Where(l => l.Ack == "none").Select(l => l.What));
        Assert.All(lines.Where(l => l.Ack != "none"), l => Assert.Equal("Ack", l.Ack));
        window = Alone(440);
        Click(Telegrams.DetailsButton);
        Telegrams.Telegrams.ScrollIntoView(Telegrams.Lines[0]);
        Point(window, new(700, 425));
        Settle(300);
        CaptureHelp("monitor", window);
        you.See();

        you.CheckWords(["watch"], true);
    }, 300);
}
