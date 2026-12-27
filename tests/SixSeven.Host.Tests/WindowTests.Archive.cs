using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

// Copies of projects, the overview with them, the settings and the tree of the catalog.
public sealed partial class WindowTests
{
    private static string FileOf(string path) { using var p = KnxProject.Open(path); return ProjectNameOf(p); }
    private static string ProjectNameOf(KnxProject p) => new ProjectWorkspace(p).Project.DefaultInstallation.AllDevices.OfType<Knx.Ets.Sdk.Project.Device>().Single(d => d.Address == 2).Name;

    [Fact]
    public void What_a_file_was_before_it_is_saved_can_be_brought_back() => With(() =>
    {
        var path = Save("House.knxproj");
        Assert.True(_window.Open(path));
        var first = Second.Name;
        foreach (var name in new[] { "Lights of the hall", "Lights of the office" })
        {
            Second.Name = name;
            Settle();
            Click(_window.SaveQuick);
            Settle();
        }
        Assert.Equal("Lights of the office", FileOf(path));
        Assert.True(_window.CloseProject());
        Settle();
        Assert.Contains("2 devices", Text);

        // The two states before are there, the last one first. The older one is opened without touching the file.
        Assert.Equal(2, CopiesOf(() => CardMenu(_window.RecentFiles, "House", "Details…"), w =>
        {
            CaptureDemo(w, "project-details");
            Assert.All(w.Copies.Items.Cast<CopyLine>(), c => Assert.Equal(("Restore point", "2"), (c.Kind, c.Devices)));
            w.Copies.SelectedIndex = 1;
            Settle();
            Click(w.OpenButton);
        }));
        Assert.Equal((first, null), (Second.Name, _window.Model!.File.Path));
        Assert.Equal("Lights of the office", FileOf(path));
        Assert.True(_window.CloseProject());
        Settle();

        // Or it is written back, and what was there until now is kept as well.
        Portable.Windows.HiddenHost.Picker = _ => [path];
        try
        {
            CopiesOf(() => CardMenu(_window.RecentFiles, "House", "Details…"), w =>
            {
                w.Copies.SelectedIndex = 0;
                Settle();
                Click(w.RestoreButton);
            });
        }
        finally { Portable.Windows.HiddenHost.Picker = null; }
        Assert.Equal(("Lights of the hall", path), (Second.Name, _window.Model!.File.Path));
        Assert.True(_window.CloseProject());
        Settle();
        Assert.Equal(3, CopiesOf(() => CardMenu(_window.RecentFiles, "House", "Details…"), w => w.Close()));
    });

    private int CopiesOf(Action open, Action<ProjectWindow> work)
    {
        var count = 0;
        InWindow<ProjectWindow>(open, w => { count = w.Copies.Items.Count; work(w); });
        Settle();
        return count;
    }

    [Fact]
    public void A_project_is_put_into_the_archive_and_follows_when_it_is_closed() => With(() =>
    {
        var path = Save("House.knxproj");
        Assert.True(_window.Open(path));
        Assert.False(Directory.Exists(Path.Combine(_folder, "settings", "archive")));
        InWindow<FormWindow>(() => Menu("File", "_Back up to archive…"), _ => { Type("Ready for the customer"); Press(Enter); });
        Settle();
        Assert.Contains("House archived", Text);

        // It is there already, so the changed file goes there too when it is closed. What did not change does not.
        Second.Name = "Lights";
        Settle();
        Click(_window.SaveQuick);
        Assert.True(_window.CloseProject());
        Settle();
        Assert.True(_window.Open(path));
        Assert.True(_window.CloseProject());
        Settle();
        var entry = Assert.Single(_window.Archived());
        Assert.Equal(["Ready for the customer", ""], entry.Copies.Select(c => c.Comment));
        Assert.Equal(("House", path, 2), (entry.Name, entry.Source, entry.Newest.Devices));
        Assert.Equal("Lights", FileOf(entry.PathOf(entry.Newest)));
        Assert.Contains("In archive", Text);
        Assert.Contains("2 copies", Text);
        CaptureDemo(_frame, "start-archive");

        // The file has gone, and the archive still has it.
        File.Delete(path);
        Portable.Windows.HiddenHost.Picker = _ => [path];
        try { Click("Restore…"); }
        finally { Portable.Windows.HiddenHost.Picker = null; }
        Settle();
        Assert.Equal(("Lights", path), (Second.Name, _window.Model!.File.Path));

        // One copy after the other is deleted, but only when that is wanted.
        Click(_window.BrandButton);
        Settle();
        CaptureDemo(_frame, "overview-archive");
        var details = Below(_window.OverviewHost.Archived).OfType<Button>().Single(b => Equals(b.Content, "Details"));
        details.BringIntoView();
        Settle();
        CopiesOf(() => Click(details), w =>
        {
            Assert.Equal(["Archive", "Archive", "Restore point"], w.Copies.Items.Cast<CopyLine>().Select(c => c.Kind).Order());
            w.Copies.SelectedItem = w.Copies.Items.Cast<CopyLine>().Single(c => c.Comment.Length > 0);
            Settle();
            Assert.Contains("(Ready for the customer)", Answer(false, () => Click(w.DeleteButton)));
            Assert.Equal(3, w.Copies.Items.Count);
            Answer(true, () => Click(w.DeleteButton));
            Assert.Equal(2, w.Copies.Items.Count);
            w.Close();
        });
        Assert.Contains("1 copy", Text);
    });

    [Fact]
    public void The_archive_keeps_as_many_copies_as_it_should() => On(() =>
    {
        var folder = Path.Combine(_folder, "kept");
        var file = Path.Combine(Directory.CreateDirectory(_folder).FullName, "a.b.knxproj");
        var archive = new ProjectArchive(folder, 2);
        File.WriteAllText(file, "0");
        archive.Keep(file, "The first");
        for (var i = 1; i < 5; i++)
        {
            File.WriteAllText(file, $"{i}");
            var kept = archive.Keep(file);
            // The same again needs no other copy.
            Assert.Equal(kept, archive.Keep(file));
        }
        var entry = Assert.Single(archive.Projects());
        Assert.Equal(["0", "3", "4"], entry.Copies.Select(c => File.ReadAllText(entry.PathOf(c))));
        Assert.Equal(4, Directory.GetFiles(entry.Folder).Length);

        // A list that points out of its folder, or to nothing, is not believed.
        File.WriteAllText(Path.Combine(_folder, "secret.txt"), "");
        var list = Path.Combine(entry.Folder, "archive.json");
        File.WriteAllText(list, JsonSerializer.Serialize(entry with { Copies = [.. entry.Copies, new("../../secret.txt", DateTime.Now, "", 0), new("gone.knxproj", DateTime.Now, "", 0)] }));
        Assert.Equal(3, archive.Find(file)!.Copies.Count);
        File.WriteAllText(list, "{ this is no list");
        Assert.Null(archive.Find(file));
        Assert.Empty(archive.Projects());

        // Nothing is left of a project that is taken away, but for what someone else has put there.
        archive.Keep(file, "Again");
        File.WriteAllText(Path.Combine(entry.Folder, "mine.txt"), "");
        ProjectArchive.Delete(archive.Find(file)!);
        Assert.False(File.Exists(list));
        Assert.True(File.Exists(Path.Combine(entry.Folder, "mine.txt")));
    }, 30);

    [Fact]
    public void The_overview_sorts_the_projects_and_shows_them_as_a_list() => With(() =>
    {
        var time = new DateTime(2026, 1, 1);
        foreach (var name in new[] { "Villa", "School", "Office" })
        {
            var path = Save(name + ".knxproj");
            Assert.True(_window.Open(path));
            Assert.True(_window.CloseProject());
            File.SetLastWriteTime(path, time = name == "School" ? time.AddDays(9) : time.AddDays(1));
        }
        Settle();
        string[] Names() => [.. _window.RecentFiles.Items.Cast<ProjectView.RecentProject>().Select(p => p.Name)];
        Assert.Equal(["Office", "School", "Villa"], Names());
        Assert.True(_window.Open(Path.Combine(_folder, "Villa.knxproj")));
        Assert.True(_window.CloseProject());
        Settle();
        Assert.Equal(["Villa", "Office", "School"], Names());
        _window.StartProjects.Order.SelectedIndex = 1;
        Settle();
        Assert.Equal(["Office", "School", "Villa"], Names());
        _window.StartProjects.Order.SelectedIndex = 2;
        Settle();
        Assert.Equal(["Office", "School", "Villa"], Names());
        Click(_window.StartProjects.RowsButton);
        Settle();
        CaptureDemo(_frame, "start-rows");
        Assert.True(Preferences.Current.ProjectRows);
        Assert.Contains("\"ProjectOrder\": \"Modified\"", File.ReadAllText(Path.Combine(_folder, "settings", "workbench.json")));
        // Only one part of the page, and all again.
        Click(_window.StartProjects.ArchiveTitle);
        Settle();
        Assert.False(_window.RecentFiles.IsVisible);
        Click(_window.StartProjects.ArchiveTitle);
        Settle();
        Assert.True(_window.RecentFiles.IsVisible);
        CardMenu(_window.RecentFiles, "School", "Open");
        Assert.EndsWith("School.knxproj", _window.Model!.File.Path);
        Click(_window.BrandButton);
        Settle();
        Assert.Contains("✓ Open", Text);
    });

    [Fact]
    public void The_settings_count_at_once_and_are_kept() => With(() =>
    {
        InWindow<SettingsWindow>(() => Click(_window.SettingsQuick), w =>
        {
            var names = w.Sections.Items.Cast<ListBoxItem>().Select(i => Below(i).OfType<TextBlock>().First().Text);
            Assert.Equal(["Presentation", "Appearance", "Downloads", "Data Storage", "Passwords", "Diagnostics", "Apps", "Shortcuts", "About"], names);
            foreach (var (page, i) in names.ToArray().Select((n, i) => (n, i)))
            {
                w.Sections.SelectedIndex = i;
                Settle();
                CaptureDemo(w, "settings-" + page.ToLowerInvariant().Replace(' ', '-'));
            }
            w.Show("Downloads");
            Settle();
            Assert.False(Preferences.Current.UseSerialNumbers);
            Click(Below(w.Page!).OfType<CheckBox>().Single());
            Assert.True(Preferences.Current.UseSerialNumbers);
            w.Show("Data Storage");
            Settle();
            var folder = Directory.CreateDirectory(Path.Combine(_folder, "elsewhere")).FullName;
            Portable.Windows.HiddenHost.Picker = _ => [folder];
            try { Click(Below(w.Page!).OfType<Button>().Single(b => Equals(b.Content, "Browse…"))); }
            finally { Portable.Windows.HiddenHost.Picker = null; }
            Settle();
            Assert.Equal(folder, Preferences.Current.ArchiveFolder);
            Assert.Contains(Below(w.Page!).OfType<TextBox>(), t => t.Text == folder);
            // The keys come from the menus, so that none is forgotten.
            w.Show("Shortcuts");
            Settle();
            var keys = Below(w.Page!).OfType<ListView>().Single();
            Assert.Contains(new KeyLine("File", "Save as", "Ctrl+Shift+S"), keys.Items.Cast<KeyLine>());
            Below(w.Page!).OfType<TextBox>().First().Text = "download all";
            Settle();
            Assert.Equal("Ctrl+Shift+L", Assert.IsType<KeyLine>(Assert.Single(keys.Items)).Keys);
            w.Close();
        });
        var kept = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(_folder, "settings", "workbench.json")))!;
        Assert.True(kept.UseSerialNumbers);
        Assert.EndsWith("elsewhere", kept.ArchiveFolder);
    });

    [Fact]
    public void An_installed_app_is_there_again_at_the_next_start() => With(() =>
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest());
        void Install() => InWindow<SettingsWindow>(() => Click(_window.SettingsQuick), w =>
        {
            w.Show("Apps");
            Settle();
            Portable.Windows.HiddenHost.Picker = _ => [app];
            try { Click(Below(w.Page!).OfType<Button>().Single(b => Equals(b.Content, "Install App…"))); }
            finally { Portable.Windows.HiddenHost.Picker = null; }
            Settle();
            Assert.Single(Below(w.Page!).OfType<ListView>().Single().Items);
            w.Close();
        });
        MainWindow Next(bool hasInstalled = true)
        {
            Leave(_frame);
            _frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache"));
            _frame.Show();
            _frame.LoadApps(hasInstalled);
            Settle();
            return _frame;
        }
        Install();
        Assert.Equal([app], Preferences.Current.Apps);
        Next();
        Assert.Equal(app, Assert.Single(_window.Runtime.Packages).Source);
        // In a terminal there are only the apps that come with the program.
        Next(false);
        Assert.Empty(_window.Runtime.Packages);
        Assert.Equal([app], Preferences.Current.Apps);
        Next();

        // Taken off the list, it is not there the next time. The file itself stays.
        InWindow<SettingsWindow>(() => Click(_window.SettingsQuick), w =>
        {
            w.Show("Apps");
            Settle();
            Below(w.Page!).OfType<ListView>().Single().SelectedIndex = 0;
            Click(Below(w.Page!).OfType<Button>().Single(b => Equals(b.Content, "Remove")));
            w.Close();
        });
        Next();
        Assert.Empty(_window.Runtime.Packages);
        Assert.True(File.Exists(app));

        // One that is gone from the disk is told in the messages, and the program starts all the same.
        Install();
        File.Delete(app);
        Next();
        Assert.Empty(_window.Runtime.Packages);
        Assert.Contains(Log.Lines, l => l.Text.Contains(app, StringComparison.Ordinal) && l.Text.Contains("no longer exists", StringComparison.Ordinal));
    });

    [Fact]
    public void The_catalog_has_a_tree_of_manufacturers_and_of_what_was_used() => With(() =>
    {
        var m = Open();
        Select("1.1  ");
        Press('K', true);
        Settle();
        var parts = Catalog.Parts.Items.Cast<CatalogPart>().ToArray();
        Assert.Equal(["All Products", "In this Project", "Manufacturers"], parts.Select(p => p.Name));
        Assert.True(parts[0].IsSelected);
        var maker = parts[2].Parts[0];
        maker.IsSelected = true;
        Settle();
        Assert.Equal(maker.Products.Count, Catalog.Products.Items.Count);
        Catalog.Products.SelectedIndex = 0;
        Settle();
        Click(Catalog.AddButton);
        Settle();
        Assert.Equal(3, m.Project.DefaultInstallation.AllDevices.Count);
        Press('K', true);
        Settle();
        CaptureDemo(_frame, "catalog");
        parts = [.. Catalog.Parts.Items.Cast<CatalogPart>()];
        Assert.Equal(["All Products", "In this Project", "Used Before", "Manufacturers"], parts.Select(p => p.Name));
        // The choice stays when the tree is made anew.
        Assert.Equal(maker.Key, Catalog.Part!.Key);
        Assert.Equal("1.0", ((CatalogEntry)Catalog.Products.Items[0]).Version);
    });
}
