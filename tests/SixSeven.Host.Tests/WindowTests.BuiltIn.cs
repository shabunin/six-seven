using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host.Tests;

// The project that comes with the program, on the start page of a fresh installation.
public sealed partial class WindowTests
{
    private static string BuiltIn => Path.Combine(AppContext.BaseDirectory, "built-in");
    private string SettingsFolder => Path.Combine(_folder, "settings");

    /// <summary>Starts the program as a user does: with its own apps and projects, and with what the last start has left.</summary>
    private void WithProgram(Action<Action> test, int seconds = 120) => On(() =>
    {
        const string devices = "SixSeven.VirtualDevices";
        var before = AppContext.GetData(devices);
        AppContext.SetData(devices, Path.Combine(_folder, "virtual-devices"));
        Passwords.Default = _vault;
        void Launch()
        {
            if (_frame != null) LeaveAll();
            BuiltInProjects.Put(SettingsFolder, BuiltIn);
            _frame = new MainWindow(new Settings(SettingsFolder), Path.Combine(_folder, "cache"));
            _frame.Show();
            _frame.Desk.OwnApps.Add(_window.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../VirtualDevices/debug/VirtualDevices.etsapp")))!.Folder);
            Settle();
        }
        try
        {
            Launch();
            test(Launch);
        }
        finally
        {
            if (_frame != null) LeaveAll();
            AppContext.SetData(devices, before);
        }
    }, seconds);

    [Fact]
    public void A_fresh_installation_has_a_project_that_opens_with_its_app() => WithProgram(launch =>
    {
        var card = (ProjectView.RecentProject)Assert.Single(_window.RecentFiles.Items)!;
        Assert.Equal(("Virtual devices", "17 devices", false), (card.Name, card.Contents, card.IsMissing));
        Assert.StartsWith(_folder, card.Path, StringComparison.OrdinalIgnoreCase);
        CaptureDemo(_frame, "built-in-start");
        _window.OpenRecent(card, false);
        Settle();
        Assert.Equal(card.Devices, _window.Model!.Project.Installations.Cast<Installation>().Sum(i => i.AllDevices.Count));
        var page = Assert.Single(_window.WorkPanels).App!;
        Assert.False(page.IsWaiting || page.HasFailed, string.Join("\n", Logged));
        Assert.True(page.IsShown && _window.Primary.IsVisible);
        Until(() => TextIn(page.UI!).Contains("No address", StringComparison.Ordinal));
        CaptureDemo(_frame, "built-in-open");
        // Looking at it changes nothing.
        Assert.False(_window.Model.File.IsChanged);

        // It is the user's now: it is not replaced, and whoever takes it off the list does not get it again.
        _window.Model.Project.Name = "Mine";
        _window.Model.File.Save(card.Path);
        launch();
        _window.OpenRecent((ProjectView.RecentProject)Assert.Single(_window.RecentFiles.Items)!, false);
        Settle();
        Assert.Equal("Mine", _window.Model!.Project.Name);
        Assert.NotNull(Assert.Single(_window.WorkPanels).App!.UI);
        Assert.True(_window.CloseProject());
        _window.ClearRecent();
        launch();
        Assert.Empty(_window.RecentFiles.Items);
        Assert.True(File.Exists(card.Path));
    });

    private static bool KeepsPictures => Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS") is { Length: > 0 };

    /// <summary>The pictures of the help have twice as many dots as the window, so that they can be looked at closely.</summary>
    private const int Closer = 2;
    /// <summary>Writes a picture for the help. Pictures of windows get smallest without a filter.</summary>
    private static void KeepForHelp(string name, SkiaSharp.SKBitmap picture)
    {
        using var file = File.Create(Path.Combine(Directory.CreateDirectory(Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS")!).FullName, $"help-{name}.png"));
        using var dots = picture.PeekPixels();
        Assert.True(dots.Encode(file, new SkiaSharp.SKPngEncoderOptions(SkiaSharp.SKPngEncoderFilterFlags.None, 9)));
    }

    /// <summary>Keeps a part of the window for the help of the app, with the menu that is open over it.</summary>
    private void CaptureHelp(string name, int x, int y, int width, int height)
    {
        if (!KeepsPictures) return;
        Still(_frame);
        using var all = SkiaSharp.SKBitmap.Decode(Picture(_frame, Closer));
        using (var c = new SkiaSharp.SKCanvas(all))
            foreach (var menu in Roots().SelectMany(Below).OfType<ContextMenu>().Where(m => m.IsOpen))
            {
                using var over = SkiaSharp.SKBitmap.Decode(Picture(menu, Closer));
                var at = ((Visual)PresentationSource.FromVisual(menu)!.RootVisual!).PointToScreen(new()) - _frame.PointToScreen(new());
                c.DrawBitmap(over, (float)at.X * Closer, (float)at.Y * Closer);
            }
        using var part = new SkiaSharp.SKBitmap();
        Assert.True(all.ExtractSubset(part, SkiaSharp.SKRectI.Create(x * Closer, y * Closer, width * Closer, height * Closer)));
        KeepForHelp(name, part);
    }
    /// <summary>Keeps all of a window that has come up.</summary>
    private static void CaptureHelp(string name, Window box)
    {
        if (!KeepsPictures) return;
        using var all = SkiaSharp.SKBitmap.Decode(Picture(box, Closer));
        KeepForHelp(name, all);
    }

    /// <summary>Somebody who reads the help of the app and does in the window what it tells.</summary>
    private sealed class HelpReader(WindowTests t)
    {
        private readonly HashSet<string> _seen = [];
        private ProjectView Window => t._window;
        public FrameworkElement App { get; private set; } = null!;
        private string _file = "";
        public string Help { get; private set; } = "";
        /// <summary>Where the interface of the app is.</summary>
        public string Interface => ((TextBlock)App.FindName("Interface")).Text;

        /// <summary>Remembers what is on the screen. Menus have a sign before the letter that is their key, and some names a colon behind them.</summary>
        public void See() => _seen.UnionWith(Text.Replace("_", "", StringComparison.Ordinal).Split('\n').Select(l => l.TrimEnd(' ', ':')));
        /// <summary>A text with parts of its own too.</summary>
        public static TextBlock? In(DependencyObject where, string text) => Below(where).OfType<TextBlock>().FirstOrDefault(b => b.IsVisible && new TextRange(b.ContentStart, b.ContentEnd).Text.Trim() == text);
        public UIElement Cell(string text) => Below(Window.Table).OfType<TextBlock>().First(b => b.IsVisible && b.Text == text);
        /// <summary>Shows all devices, and selects one of them.</summary>
        public void Device(string address) { Click("Topology"); Settle(); Click(Cell(address)); Settle(); }
        public void Choose(string first, string last) { Click(Cell(first)); Hold(0xA0, () => Click(Cell(last))); Settle(); }
        public void Both(string one, string other) { Click(Cell(one)); Hold(0xA2, () => Click(Cell(other))); Settle(); }
        public bool Says(string text) => TextIn(App).Contains(text, StringComparison.Ordinal);

        /// <summary>Goes to the end or to the beginning of the list in the app. There is not room for all devices.</summary>
        public void Scroll(bool isDown)
        {
            var list = Below((ListBox)App.FindName("Devices")).OfType<ScrollViewer>().First();
            if (isDown) list.ScrollToEnd(); else list.ScrollToTop();
            Settle();
        }

        /// <summary>Presses the programming button of the device that the list calls so.</summary>
        public void Prog(string device) => t.PressProg(App, device);

        /// <summary>Clicks a button of a tile. It works a moment after its device was loaded, and may be further down.</summary>
        public void Push(string name)
        {
            Wait(() => Below(App).OfType<Button>().Any(b => b is { IsVisible: true, IsEnabled: true } && System.Windows.Automation.AutomationProperties.GetName(b) == name), name);
            var button = ButtonIn(App, name);
            button.BringIntoView();
            Settle();
            Click(button);
        }

        public void UntilSays(string text) => Wait(() => Says(text), text);
        /// <summary>Waits until a device has what the project has for it, and works.</summary>
        public void UntilRuns(string device) => Wait(() => Regex.IsMatch(TextIn(App), $"^{Regex.Escape(device)}\nRunning\n(?!Differs)", RegexOptions.Multiline), $"{device} running");

        /// <summary>Waits until Pending Operations says this of a download.</summary>
        public void UntilIs(string state) => Wait(() => Window.Jobs.Lines.Any(l => l.State == state), state);

        /// <summary>Waits until so many downloads are over.</summary>
        public void WaitFor(int jobs, int seconds = 40) => Wait(() => Window.Jobs.Lines.Count(l => l.IsOver) == jobs, $"{jobs} downloads", seconds);

        private void Wait(Func<bool> what, string name, int seconds = 20)
        {
            var clock = Stopwatch.StartNew();
            while (!what() && clock.Elapsed.TotalSeconds < seconds) { Thread.Sleep(5); Settle(); }
            Assert.True(what(), $"There is no {name}:\n{TextIn(App)}\n{string.Join(" / ", Window.Jobs.Lines.Select(l => $"{l.Address} {l.State}"))}");
            Settle();
        }

        /// <summary>Opens the project from the start page.</summary>
        public void Open()
        {
            See();
            Click(Below(Window.RecentFiles).OfType<TextBlock>().First(b => b.IsVisible && b.Text == "Virtual devices"));
            Until(() => Window.WorkPanels.Count == 1);
            Again();
            UntilSays("No address");
            See();
        }

        /// <summary>The project was opened, and the app with it.</summary>
        public void Again()
        {
            var page = Assert.Single(Window.WorkPanels).App!;
            App = (FrameworkElement)page.UI!;
            Until(() => Interface != "");
            Help = File.ReadAllText(_file = page.Package.HelpFile!);
        }

        public void Connect()
        {
            t.Find(Answers("Virtual devices", int.Parse(Interface.Split(':')[1])));
            t.ShowInterfaces();
            Until(() => Offered.Contains("Virtual devices"));
            t.CaptureHelp("connect", 930, 0, 390, 136);
            See();
            // One that was used before is in the list too, at its former place.
            Click(ListNow.Items.OfType<MenuItem>().Single(i => WordOf(i) == "Virtual devices" && i.InputGestureText.Contains(Interface, StringComparison.Ordinal)));
            Settle();
            Until(() => Window.BusQuick.Content is "Bus connected" && Says("1 client"));
            // The devices here start at once.
            Window.Bus.Link!.StartTime = TimeSpan.Zero;
            See();
        }

        /// <summary>Does something that asks a question first, and clicks OK in its window.</summary>
        /// <returns>The question.</returns>
        public string Agree(Action what, string title = "Download", string? picture = null)
        {
            var question = "";
            Portable.Windows.HiddenHost.ShowsQuestions = true;
            try
            {
                InWindow<Window>(what, box =>
                {
                    Settle(200);
                    See();
                    question = Below(box).OfType<TextBlock>().First(b => b.IsVisible).Text;
                    if (picture != null) CaptureHelp(picture, box);
                    Click(Below(box).OfType<Button>().Single(b => b.Content is "OK"));
                }, title);
            }
            finally { Portable.Windows.HiddenHost.ShowsQuestions = false; }
            return question;
        }

        /// <summary>Clicks Download, and waits until it is over.</summary>
        /// <returns>How it has ended for each device.</returns>
        public string[] Download(int count = 1)
        {
            // It is grey after a click in the app.
            Assert.True(Window.DownloadQuick.IsEnabled);
            var before = Window.Jobs.Lines.ToHashSet();
            var over = Window.Jobs.Lines.Count(l => l.IsOver);
            // One device is loaded without a question.
            if (count > 1) Agree(() => Click(Window.DownloadQuick)); else Assert.Empty(Answer(_ => true, () => Click(Window.DownloadQuick)));
            WaitFor(over + count);
            return [.. Window.Jobs.Lines.Where(l => !before.Contains(l)).Select(l => l.State)];
        }

        /// <summary>Opens the parameters of a device, by the right mouse button.</summary>
        public void Parameters(string device)
        {
            Device(device);
            Click(Cell(device), button: 1);
            Settle(200);
            See();
            TakeOffered("Edit Parameters");
            Settle(200);
        }

        /// <summary>Goes to a page of the parameters, and finds one of them that is a choice.</summary>
        public ChoiceLine Parameter(string page, string label)
        {
            Window.Parameters.PageTree.Items.Cast<PageNode>().SelectMany(p => p.All).First(p => p.Title == page).IsSelected = true;
            Settle(200);
            See();
            return Below(Window.Parameters).OfType<LinesView>().Where(v => v.IsVisible).SelectMany(v => v.Items.OfType<ChoiceLine>()).Single(l => l.Label.TrimEnd(' ', ':') == label);
        }

        public void Set(string page, string label, string value)
        {
            var line = Parameter(page, label);
            Below(Window.Parameters).OfType<ComboBox>().Single(b => b.IsVisible && b.DataContext == line).SelectedItem = line.Choices.Single(c => c.Text == value);
            Settle(200);
            See();
        }

        /// <summary>Puts the push button into a room that is not there yet.</summary>
        public void PutIntoRoom()
        {
            Device("1.0.2");
            Click(Cell("1.0.2"), button: 1);
            Settle(200);
            See();
            TakeOffered("Put into Room…");
            Settle(200);
            Type("Living room");
            Settle(200);
            Assert.Equal("New room “Living room”", ChosenOf(t.QuickNow));
            Press(Enter);
            Settle(300);
            Click((ButtonBase)App.FindName("ByRoom"));
            Until(() => In(App, "Living room") != null);
            ((ScrollViewer)App.FindName("Area")).ScrollToTop();
            See();
        }

        /// <summary>Links a group object of the table that is open.</summary>
        public void Link(string number, string group)
        {
            Click(Cell(number));
            Assert.Equal("Add Links", Window.AddQuick.Content);
            Click(Window.AddQuick);
            Settle(200);
            Type(group);
            Settle(200);
            See();
        }

        /// <summary>The cells of the tables in a chapter, without their tags.</summary>
        public List<string[]> Rows(string chapter) =>
            [.. Regex.Matches(Part(chapter), "<tr>(.+?)</tr>").Select(r => Regex.Matches(r.Groups[1].Value, "<t[dh][^>]*>(.*?)</t[dh]>").Select(c => Regex.Replace(c.Groups[1].Value.Replace("<br>", "\n", StringComparison.Ordinal), "<.+?>", "")).ToArray())];

        private string Part(string chapter)
        {
            var at = Help.IndexOf($" id=\"{chapter}\"", StringComparison.Ordinal);
            Assert.True(at > 0, chapter);
            var level = Help[at - 1];
            var end = Regex.Match(Help[at..], level == '2' ? "<h2|</main>" : "<h[23]|</main>").Index;
            return Help.Substring(at, end);
        }

        /// <summary>What the help calls by its name in these chapters, or in all others, has been seen.</summary>
        /// <param name="except">What does not come up here.</param>
        public void CheckWords(string[] chapters, bool isOnlyThese, params string[] except)
        {
            var parts = chapters.Select(Part).ToList();
            var text = isOnlyThese ? string.Concat(parts) : parts.Aggregate(Help, (all, part) => all.Replace(part, "", StringComparison.Ordinal));
            var words = Regex.Matches(text, "<b>(.+?)</b>").Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.True(words.Count >= 10);
            Assert.DoesNotContain(words.Except(except), w => !_seen.Any(s => s == w || s.StartsWith(w + ":", StringComparison.Ordinal)));
        }

        public void CheckFiles()
        {
            var folder = Path.GetDirectoryName(_file)!;
            var named = Regex.Matches(Help, "(?:src|href)=\"([^#\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
            Assert.All(named, n => Assert.True(File.Exists(Path.Combine(folder, n)), n));
            // And there is no picture that nobody sees.
            Assert.Empty(Directory.GetFiles(folder, "*.png").Select(f => Path.GetFileName(f)!).Except(named));
            // Each one is shown as large as it was in the window.
            var pictures = Regex.Matches(Help, "<img src=\"(.+?)\" width=\"(.+?)\" height=\"(.+?)\" alt=\".+?\">");
            Assert.Equal(Regex.Count(Help, "<img "), pictures.Count);
            Assert.All(pictures, m =>
            {
                var size = SkiaSharp.SKBitmap.DecodeBounds(Path.Combine(folder, m.Groups[1].Value));
                Assert.Equal($"{size.Width / Closer} x {size.Height / Closer}", $"{m.Groups[2]} x {m.Groups[3]}");
            });
            // Every link within the page has its place.
            Assert.All(Regex.Matches(Help, "href=\"#(.+?)\""), m => Assert.Contains($" id=\"{m.Groups[1].Value}\"", Help));
        }
    }

    /// <summary>
    /// The way from devices as they come out of the box to lamps that are on. The pictures of the help are made here too: they are the
    /// files that begin with "help-", and they show all devices loaded. Without pictures there are only as many as it takes.
    /// </summary>
    [Fact]
    public void The_first_steps_are_as_the_help_of_the_app_tells_them() => WithProgram(_ =>
    {
        var you = new HelpReader(this);

        // 1. Open the project
        you.Open();
        var app = you.App;
        CaptureHelp("open", 0, 0, 1320, 780);
        Click(_window.Panels);
        Settle(300);
        you.See();
        Press(27);

        // 2. Connect to the bus
        you.Connect();

        // 3. Load the first two devices
        void Topology() { Click(HelpReader.In(_window.Tree, "Topology")!); Settle(); }
        // The first two devices in the app, and Pending Operations with room for both.
        void CaptureStep(int number)
        {
            CaptureHelp($"list-{number}", 458, 131, 230, 95);
            CaptureHelp($"pending-{number}", 1016, 251, 304, 257);
        }
        Topology();
        you.Both("1.0.1", "1.0.2");
        CaptureHelp("select", 0, 41, 890, 330);
        Assert.Equal("2 devices, 1.0.1 – 1.0.2: the project data will be written and the devices restarted.", you.Agree(() => Click(_window.DownloadQuick), picture: "question"));
        var link = _window.Bus.Link!;
        you.UntilIs("Press the programming button of device 1.0.1");
        Assert.True(you.Says("SA.tp (D7)\nNo address"));
        CaptureHelp("request", 457, 78, 863, 420);
        CaptureStep(1);
        you.See();
        // For its pictures the device has as long to start again as it has for a user.
        if (KeepsPictures) link.StartTime = TimeSpan.FromSeconds(3);
        you.Prog("SA.tp (D7)");
        you.UntilIs("1 device in programming mode");
        Assert.True(you.Says("SA.tp (D7)\nProgramming mode"));
        CaptureStep(2);
        if (KeepsPictures)
        {
            you.UntilIs("Individual address 1.0.1 assigned, restarting the device");
            you.UntilSays("1.0.1 SA.tp (D7)\nNot loaded");
            CaptureStep(3);
            link.StartTime = TimeSpan.Zero;
        }
        you.UntilIs("Press the programming button of device 1.0.2");
        you.UntilRuns("1.0.1 SA.tp (D7)");
        Assert.True(you.Says("KX.tp (D4)\nNo address"));
        CaptureStep(4);
        you.See();
        you.Prog("KX.tp (D4)");
        you.WaitFor(2);
        Assert.All(_window.Jobs.Lines, l => Assert.Equal("Loaded", l.State));
        you.UntilRuns("1.0.2 KX.tp (D4)");
        you.See();

        // 4. Switch the light
        you.Push("Lamp, up");
        you.UntilSays("Lamp state");
        you.UntilSays("Lamp\nOn");
        CaptureHelp("light", 457, 78, 556, 590);
        you.See();

        // 5. Load all the others
        Click((CheckBox)app.FindName("Automatic"));
        var count = KeepsPictures ? 17 : 3;
        Click(you.Cell("1.0.1"));
        Press(A, true);
        Assert.Equal(17, _window.Table.SelectedItems.Count);
        if (!KeepsPictures) you.Choose("1.0.1", "1.0.3");
        Assert.Equal($"{count} devices, 1.0.1 – {(KeepsPictures ? "1.1.16" : "1.0.3")}: the project data will be written and the devices restarted.", you.Agree(() => Click(_window.DownloadQuick)));
        if (KeepsPictures)
        {
            // In the middle of it: some are loaded, the app has pressed the button of the next one, and the others wait.
            you.WaitFor(2 + 5, 120);
            you.UntilSays("Programming mode");
            CaptureHelp("all", 0, 41, 1320, 529);
        }
        you.WaitFor(2 + count, 400);
        Assert.Equal(2, _window.Jobs.Lines.Count(l => l.State == "Nothing has changed since the last download"));
        Assert.Equal(count, _window.Jobs.Lines.Count(l => l.State == "Loaded"));

        // 6. Change the project
        Click(you.Cell("1.0.2"));
        Press(Enter);
        you.See();
        you.Link("31", "1/1/3");
        CaptureHelp("link", 325, 45, 670, 146);
        Press(Enter);
        you.UntilSays("Differs from project: group addresses");
        you.See();
        Assert.Equal("Group addresses loaded", Assert.Single(you.Download()));
        you.Push("Lamp 2 switch, up");
        you.UntilSays("Lamp 2 switch\nOn");
        CaptureHelp("second", 457, 78, 556, 480);
        you.See();
        if (KeepsPictures)
        {
            // The whole app at work, without the sidebar beside it.
            Press(F4Key);
            you.Push("Dimmer, up");
            var (native, at) = (Portable.Windows.Window.Find(new WindowInteropHelper(_frame).Handle)!, Place(ButtonIn(app, "Blind, down")));
            void Push(bool isDown) { Portable.Windows.Mouse.Press(native, 0, isDown, (int)at.X, (int)at.Y, Clock); Settle(); }
            Portable.Windows.Mouse.Move(native, (int)at.X, (int)at.Y);
            Push(true);
            you.UntilSays("↓ 20 %");
            Push(false);
            you.Push("Blind, down");
            you.UntilSays("Blind state");
            Click(Below(app).OfType<TextBlock>().First(b => b.IsVisible && b.Text == "Dimmer"));
            Settle(300);
            CaptureHelp("window", 580, 103, 706, 653);
            Press(F4Key);
            // This one is for a later chapter, where not all of them are loaded.
            you.PutIntoRoom();
            CaptureHelp("rooms", 457, 78, 556, 480);
            Click((ButtonBase)app.FindName("ByDevice"));
        }

        // 7. Begin again
        Topology();
        you.Choose("1.0.1", "1.0.3");
        Click(_window.DownloadList);
        Settle(300);
        CaptureHelp("commands", 767, 41, 355, 417);
        you.See();
        Assert.StartsWith("3 devices, 1.0.1 – 1.0.3: ", you.Agree(() => TakeOffered("Unload Application and Address…"), "Unload application and address"));
        you.WaitFor(6 + count);
        Assert.Equal(3, _window.Jobs.Lines.Count(l => l.State == "Application and individual address unloaded"));
        you.UntilSays("SA.tp (D7)\nNo address");
        Assert.False(you.Says("1.0.1 SA.tp (D7)"));

        // What the help calls by its name is there.
        you.CheckWords(["first"], true);
        you.CheckFiles();
    }, 600);

    /// <summary>The other chapters: what a download does, what each command is for, and the examples for the setup.</summary>
    [Fact]
    public void Downloads_and_setup_are_as_the_help_of_the_app_tells_them() => WithProgram(_ =>
    {
        var you = new HelpReader(this);
        you.Open();
        var app = you.App;
        Click(_window.Panels);
        Settle(300);
        you.See();
        Press(27);

        // What is set already, and nothing else on these pages.
        foreach (var page in you.Rows("set").Where(r => r.Length == 5).Skip(1).GroupBy(r => (Device: r[0], Title: r[1])))
        {
            you.Parameters(page.Key.Device);
            Assert.All(page, r => Assert.Equal(r[3], you.Parameter(r[1], r[2]).Chosen?.Text));
            Assert.Equal($"{page.Count()} modified", _window.Parameters.ModifiedCount.Text);
        }
        you.Connect();

        // A new device, step by step. The help has what the list of operations and the app say, in this order.
        var (said, told) = (new List<string>(), new List<string>());
        void Listen()
        {
            var now = TextIn(app).Split('\n').SkipWhile(l => !l.EndsWith("SA.tp (D7)", StringComparison.Ordinal)).Skip(1).First();
            if (told.LastOrDefault() == now) return;
            told.Add(now);
            you.See();
        }
        you.Device("1.0.1");
        _window.Jobs.Lines.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not [JobLine { Address: "1.0.1" } line] || said.Count > 0) return;
            said.Add(line.State);
            line.PropertyChanged += (_, p) => { if (p.PropertyName != nameof(JobLine.State)) return; said.Add(line.State); Listen(); };
        };
        Listen();
        Assert.Empty(Answer(_ => true, () => Click(_window.DownloadQuick)));
        you.UntilIs("Press the programming button of device 1.0.1");
        you.See();
        you.Prog("SA.tp (D7)");
        Until(() => { Listen(); return _window.Jobs.Lines.Count(l => l.IsOver) == 1; }, 2000);
        Until(() => { Listen(); return told[^1] == "Running"; });
        var steps = you.Rows("steps").Where(r => r.Length == 4 && r[0] != "").ToList();
        Assert.Equal(Enumerable.Range(1, 11).Select(n => $"{n}"), steps.Select(r => r[0]));
        static void AreInOrder(IEnumerable<string> words, List<string> all)
        {
            var at = 0;
            foreach (var word in words) Assert.True((at = all.FindIndex(at, l => l.StartsWith(word, StringComparison.Ordinal))) >= 0, $"{word}: {string.Join(" / ", all)}");
        }
        AreInOrder(steps.SelectMany(r => r[2].Split('\n')).Where(w => w != "The same").Select(w => w.TrimEnd(' ', '…')), said);
        // How much is loaded goes by too fast to be seen here.
        AreInOrder(steps.Select(r => r[3].Split(',')[0]).Where(w => w != "The same" && !w.StartsWith("Loading", StringComparison.Ordinal)), told);

        // Where it is seen
        you.See();
        Click("Properties");
        Settle(300);
        you.See();

        // The next download: nothing, a parameter, a link, a parameter that brings another group object, and the address.
        var results = you.Rows("next").Where(r => r.Length == 5).Skip(1).Select(r => r[2]).ToList();
        you.Device("1.0.1");
        Assert.Equal(results[0], Assert.Single(you.Download()));
        Click((Button)app.FindName("Fast"));
        you.Parameters("1.0.1");
        you.Set("Config CH-1", "Staircase Timeout", "3 seconds");
        you.UntilSays("Differs from project: parameters");
        if (KeepsPictures)
        {
            Press(F4Key);
            CaptureHelp("parameters", 193, 78, 386, 290);
            Press(F4Key);
        }
        Assert.Equal(results[1], Assert.Single(you.Download()));
        you.UntilRuns("1.0.1 SA.tp (D7)");

        // A second button for the same lamp. It goes off by itself now.
        Click((CheckBox)app.FindName("Automatic"));
        you.Scroll(true);
        you.Device("1.1.16");
        Assert.Equal(results[5], Assert.Single(you.Download()));
        you.Device("1.1.16");
        Press(Enter);
        Settle(200);
        you.Link("1", "1/1/1");
        Press(Enter);
        you.UntilSays("Differs from project: group addresses");
        Assert.Equal(results[2], Assert.Single(you.Download()));
        you.UntilRuns("1.1.16 6-fold Push Button");
        // Ten times faster the three seconds are so short that nobody may see the lamp.
        Click((Button)app.FindName("Slow"));
        you.Push("Lamp switch, up");
        you.UntilSays("Lamp\nOn");
        you.UntilSays("Lamp\nOff");
        Click((Button)app.FindName("Fast"));
        you.See();

        // A new group address. With another function the device has another group object.
        you.Parameters("1.1.15");
        you.Set("Config CH-1", "Function", "Only Heating");
        Click("Group Objects");
        Settle(200);
        you.Link("1", "1/4/1 Valve position");
        Assert.Equal("New group address 1/4/1 “Valve position”", ChosenOf(QuickNow));
        Press(Enter);
        Settle(200);
        you.Device("1.1.5");
        Press(Enter);
        Settle(200);
        you.Link("4", "1/4/1");
        Press(Enter);
        Settle(200);
        Click("Topology");
        Settle();
        you.Both("1.1.5", "1.1.15");
        Assert.All(you.Download(2), s => Assert.Equal(results[5], s));
        you.UntilSays("Valve position\n0 %");
        you.See();
        Below(app).OfType<Slider>().First(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b) == "Valve position").Value = 40;
        // In both tiles and in the telegram.
        Until(() => TextIn(app).Split("Valve position\n40 %").Length == 4);
        // The function was changed before the first download. In a device that is loaded this needs both parts.
        you.Parameters("1.0.1");
        you.Set("Config CH-2", "Feedback", "Info OnOff");
        Assert.Equal(results[3], Assert.Single(you.Download()));

        // Another address
        you.Device("1.1.16");
        Click(Below(_window).OfType<ButtonBase>().First(b => b.IsVisible && b is ContentControl { Content: "Properties" }));
        Settle(300);
        you.See();
        Write(BoxOf("Address"), "1.1.20");
        Press(Enter);
        // The device has its old one until it is loaded.
        you.UntilSays("1.1.16 6-fold Push Button\nRunning\nDiffers from project: address");
        you.See();
        you.Device("1.1.20");
        Assert.Equal(results[4], Assert.Single(you.Download()));
        you.UntilRuns("1.1.20 6-fold Push Button");

        // If it is stopped
        you.Scroll(false);
        Click((CheckBox)app.FindName("Automatic"));
        you.Device("1.0.3");
        Assert.Empty(Answer(_ => true, () => Click(_window.DownloadQuick)));
        you.UntilIs("Press the programming button of device 1.0.3");
        you.See();
        Click("Cancel All");
        Until(() => _window.Jobs.Lines[^1].IsOver);
        Assert.Equal("Stopped", _window.Jobs.Lines[^1].State);
        Assert.True(you.Says("BS.tp (D2)\nNo address"));

        you.PutIntoRoom();

        // A new device
        Click(HelpReader.In(_window.Tree, "1.0")!);
        Settle(200);
        Assert.Equal("Add Devices", _window.AddQuick.Content);
        Click(_window.AddQuick);
        Settle(500);
        Click(HelpReader.In(Catalog, "6-fold Push Button")!);
        Settle(200);
        you.See();
        Click(Catalog.AddButton);
        you.UntilSays("6-fold Push Button\nNo address");

        // All commands, with their keys
        you.Device("1.0.1");
        Click(_window.DownloadList);
        Settle(300);
        you.See();
        Assert.Equal(ListNow.Items.OfType<MenuItem>().Select(i => $"{WordOf(i)} {i.InputGestureText}"), you.Rows("commands").Select(r => $"{r[0]} {r[1]}"));
        Press(27);

        // These are in windows that do not come up here.
        you.CheckWords(["first", "watch", "mistakes"], false, "New", "Open here", "Open Working Copy…");
        you.CheckFiles();
    }, 600);

    [Fact]
    public void A_built_in_project_does_not_get_in_the_way_of_anything()
    {
        string[] Recent() => JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(SettingsFolder, "recent-projects.json")))!;
        // A program without projects starts as before.
        BuiltInProjects.Put(SettingsFolder, Path.Combine(_folder, "nothing"));
        Assert.False(Directory.Exists(SettingsFolder));
        // One that cannot be read is told in the messages.
        var broken = Directory.CreateDirectory(Path.Combine(_folder, "broken")).FullName;
        foreach (var list in new[] { "{", """[{ "File": "missing.knxproj", "Devices": 1, "Workspace": {} }]""" })
        {
            var told = Log.Lines.Count;
            File.WriteAllText(Path.Combine(broken, "projects.json"), list);
            BuiltInProjects.Put(SettingsFolder, broken);
            Assert.StartsWith("Built-in projects not available: ", Log.Lines.Skip(told).Single(l => l.Source == "Projects").Text);
            Assert.False(File.Exists(Path.Combine(SettingsFolder, "recent-projects.json")));
        }
        // The one beside the program may be read-only, and the copy is still the user's.
        var given = Directory.CreateDirectory(Path.Combine(_folder, "given")).FullName;
        foreach (var file in Directory.GetFiles(BuiltIn)) File.Copy(file, Path.Combine(given, Path.GetFileName(file)));
        var original = new FileInfo(Path.Combine(given, "Virtual devices.knxproj")) { IsReadOnly = true };
        BuiltInProjects.Put(SettingsFolder, given);
        original.IsReadOnly = false;
        var copy = Assert.Single(Recent());
        Assert.False(new FileInfo(copy).IsReadOnly);
        Assert.Equal(File.ReadAllBytes(original.FullName), File.ReadAllBytes(copy));
        // A list that is there is left alone, also when it is empty.
        File.WriteAllText(Path.Combine(SettingsFolder, "recent-projects.json"), "[]");
        BuiltInProjects.Put(SettingsFolder, given);
        Assert.Empty(Recent());
    }
}
