using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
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
            if (_frame != null) Leave(_frame);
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
            Leave(_frame);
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

    /// <summary>Keeps a part of the window for the help of the app, with the menu that is open over it.</summary>
    private void CaptureHelp(string name, int x, int y, int width, int height)
    {
        if (!KeepsPictures) return;
        using var all = SkiaSharp.SKBitmap.Decode(Still(_frame));
        using (var c = new SkiaSharp.SKCanvas(all))
            foreach (var menu in Roots().SelectMany(Below).OfType<ContextMenu>().Where(m => m.IsOpen))
            {
                using var over = SkiaSharp.SKBitmap.Decode(Picture(menu));
                var at = ((Visual)PresentationSource.FromVisual(menu)!.RootVisual!).PointToScreen(new()) - _frame.PointToScreen(new());
                c.DrawBitmap(over, (float)at.X, (float)at.Y);
            }
        using var part = new SkiaSharp.SKBitmap();
        Assert.True(all.ExtractSubset(part, SkiaSharp.SKRectI.Create(x, y, width, height)));
        using var file = File.Create(Path.Combine(Directory.CreateDirectory(Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS")!).FullName, $"help-{name}.png"));
        part.Encode(file, SkiaSharp.SKEncodedImageFormat.Png, 100);
    }

    /// <summary>
    /// The way from devices as they come out of the box to lamps that are on. The pictures of the help are made here too: they are the
    /// files that begin with "help-", and they show all devices loaded. Without pictures there are only as many as it takes.
    /// </summary>
    [Fact]
    public void The_first_steps_are_as_the_help_of_the_app_tells_them() => WithProgram(_ =>
    {
        var seen = new HashSet<string>();
        // Menus have a sign before the letter that is their key.
        void See() => seen.UnionWith(Text.Replace("_", "", StringComparison.Ordinal).Split('\n'));
        UIElement Cell(string text) => Below(_window.Table).OfType<TextBlock>().First(t => t.IsVisible && t.Text == text);
        void Choose(string first, string last) { Click(Cell(first)); Hold(0xA0, () => Click(Cell(last))); Settle(); }
        void WaitFor(int jobs) => Until(() => _window.Jobs.Lines.Count(l => l.IsOver) == jobs, 40000);

        // 1. Open the project
        See();
        Click(Below(_window.RecentFiles).OfType<TextBlock>().First(t => t.IsVisible && t.Text == "Virtual devices"));
        Until(() => _window.WorkPanels.Count == 1);
        var page = Assert.Single(_window.WorkPanels).App!;
        var app = (FrameworkElement)page.UI!;
        var at = "";
        Until(() => (at = ((TextBlock)app.FindName("Interface")).Text) != "" && TextIn(app).Contains("No address", StringComparison.Ordinal));
        CaptureHelp("open", 0, 0, 1320, 780);
        Click(_window.Panels);
        Settle(300);
        See();
        Press(27);

        // 2. Connect to the bus
        Find(Answers("Virtual devices", int.Parse(at.Split(':')[1])));
        ShowInterfaces();
        Until(() => Offered.Contains("Virtual devices"));
        CaptureHelp("connect", 930, 0, 390, 136);
        See();
        TakeOffered("Virtual devices");
        Until(() => _window.BusQuick.Content is "Bus connected" && TextIn(app).Contains("1 client", StringComparison.Ordinal));
        // The devices here start at once.
        _window.Bus.Link!.StartTime = TimeSpan.Zero;

        // 3. Load the first two devices
        Click(Cell("1.0.1"));
        Hold(0xA2, () => Click(Cell("1.0.2")));
        Assert.StartsWith("2 devices, 1.0.1 – 1.0.2: ", Assert.Single(Answer(_ => true, () => Click(_window.DownloadQuick))));
        foreach (var device in new[] { "1.0.1", "1.0.2" })
        {
            Until(() => TextIn(app).Contains($"Programming button requested: {device} ", StringComparison.Ordinal), 4000);
            if (device == "1.0.1") CaptureHelp("request", 405, 78, 915, 420);
            See();
            Click((Button)app.FindName("PressRequested"));
        }
        WaitFor(2);
        Assert.All(_window.Jobs.Lines, l => Assert.Equal("Loaded", l.State));

        // 4. Switch the light
        Click(ButtonIn(app, "Lamp, up"));
        Until(() => TextIn(app).Contains("Lamp state", StringComparison.Ordinal));
        Assert.Contains("Lamp\nOn", TextIn(app));
        CaptureHelp("light", 405, 78, 610, 590);
        See();

        // 5. Load all the others
        Click((CheckBox)app.FindName("Automatic"));
        var (last, count) = KeepsPictures ? ("1.1.16", 17) : ("1.0.3", 3);
        Choose("1.0.1", last);
        Assert.StartsWith($"{count} devices, 1.0.1 – {last}: ", Assert.Single(Answer(_ => true, () => Click(_window.DownloadQuick))));
        WaitFor(2 + count);
        Assert.Equal(2, _window.Jobs.Lines.Count(l => l.State == "Nothing has changed since the last download"));
        Assert.Equal(count, _window.Jobs.Lines.Count(l => l.State == "Loaded"));

        // 6. Change the project
        Click(Cell("1.0.2"));
        Press(Enter);
        Click(Cell("31"));
        See();
        Assert.Equal("Add Links", _window.AddQuick.Content);
        Click(_window.AddQuick);
        Settle(200);
        Type("1/1/3");
        Settle(200);
        CaptureHelp("link", 325, 45, 670, 146);
        Press(Enter);
        Until(() => TextIn(app).Contains("Differs from project: group addresses", StringComparison.Ordinal));
        See();
        Assert.Empty(Answer(_ => true, () => Click(_window.DownloadQuick)));
        WaitFor(3 + count);
        Assert.Equal("Group addresses loaded", _window.Jobs.Lines.First(l => l.What == "Download partial" && l.State != "Nothing has changed since the last download").State);
        Click(ButtonIn(app, "Lamp 2 switch, up"));
        Until(() => TextIn(app).Contains("Lamp 2 switch\nOn", StringComparison.Ordinal));
        CaptureHelp("second", 405, 78, 610, 446);
        See();

        // 7. Begin again
        Click("Topology");
        Choose("1.0.1", "1.0.3");
        Click(_window.DownloadList);
        Settle(300);
        See();
        Assert.StartsWith("3 devices, 1.0.1 – 1.0.3: ", Assert.Single(Answer(_ => true, () => Click(ListNow.Items.OfType<MenuItem>().Single(i => WordOf(i) == "Unload Application and Address…")))));
        WaitFor(6 + count);
        Assert.Equal(3, _window.Jobs.Lines.Count(l => l.State == "Application and individual address unloaded"));
        Until(() => TextIn(app).Contains("1.0.1 SA.tp (D7)\nNo address", StringComparison.Ordinal));

        // What the help calls by its name is there. A box with a question, the settings of the connections and a second window do not come up here.
        var file = page.Package.HelpFile!;
        var help = File.ReadAllText(file);
        var words = Regex.Matches(help, "<b>(.+?)</b>").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(words.Count > 20);
        Assert.DoesNotContain(words.Except(["OK", "New", "Open here"]), w => !seen.Any(s => s == w || s.StartsWith(w + ":", StringComparison.Ordinal)));
        Assert.All(Regex.Matches(help, "(?:src|href)=\"([^#\"]+)\""), m => Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(file)!, m.Groups[1].Value)), m.Value));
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
