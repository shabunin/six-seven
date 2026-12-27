using System.Text.Json;
using System.Windows;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host.Tests;

// The project that comes with the program, on the start page of a fresh installation.
public sealed partial class WindowTests
{
    private static string BuiltIn => Path.Combine(AppContext.BaseDirectory, "built-in");
    private string SettingsFolder => Path.Combine(_folder, "settings");

    /// <summary>Starts the program as a user does: with its own apps and projects, and with what the last start has left.</summary>
    private void WithProgram(Action<Action> test) => On(() =>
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
    }, 120);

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
