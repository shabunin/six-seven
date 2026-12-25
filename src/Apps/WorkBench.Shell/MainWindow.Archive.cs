using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

// Copies of project files: the archive of the user, and what files were before they were saved. And the settings.
public sealed partial class ProjectView : ISettingsSource
{
    private string ArchiveFolder => Preferences.Current.ArchiveFolder is { Length: > 0 } own ? own : Path.Combine(_settings.Folder, "archive");
    private ProjectArchive Archive => new(ArchiveFolder, Preferences.Current.ArchiveVersions);
    private ProjectArchive RestorePoints => new(Path.Combine(_settings.Folder, "restore-points"), Preferences.Current.RestorePoints);

    internal static bool IsSamePath(string a, string b) => Paths.Equals(a, b);
    internal IReadOnlyList<ProjectArchive.Entry> Archived() => Archive.Projects();

    /// <summary>Keeps what is in a file before something else is written there. A failure does not stop the work: the user wants the project to be saved.</summary>
    private void KeepRestorePoint(string path)
    {
        if (!Preferences.Current.KeepRestorePoints || !File.Exists(path)) return;
        try { RestorePoints.Keep(path, "", Frame.Desk.Devices.GetValueOrDefault(Path.GetFullPath(path))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Archive", "WARN", $"There is no restore point of {path}: {e.Message}"); }
    }

    /// <summary>Puts a project that is in the archive there again, when it is closed.</summary>
    private void ArchiveClosed(string? path)
    {
        if (path == null || !Preferences.Current.ArchiveOnClose || !File.Exists(path)) return;
        try
        {
            if (Archive.Find(path) != null) Archive.Keep(path, "", Frame.Desk.Devices.GetValueOrDefault(Path.GetFullPath(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Archive", "WARN", $"{path} was not archived: {e.Message}"); }
    }

    /// <summary>Asks for a comment, and puts the file as it is on the disk into the archive.</summary>
    internal void BackUp(string path, Window? owner = null)
    {
        path = Path.GetFullPath(path);
        var comment = Form.Text("Comment", "", "For example what is done, or what comes next. A copy with a comment is never taken away by itself.");
        var isChanged = Frame.OpenAt(path)?.Model?.File.IsChanged == true;
        List<FormLine> lines = [comment];
        if (isChanged) lines.Insert(0, Form.Note("The project has changes that are not saved. The copy is of the file as it was saved last."));
        var form = new FormWindow(owner ?? Frame, new($"Back up {Path.GetFileNameWithoutExtension(path)} to the archive", "Back Up", lines, () =>
        {
            Archive.Keep(path, comment.Value.Trim(), Frame.Desk.Devices.GetValueOrDefault(path));
            return [];
        }));
        if (form.ShowDialog() != true) return;
        Word.Text = $"{Path.GetFileNameWithoutExtension(path)} is in the archive";
        RenewProjects();
    }

    private void BackUpProject(object sender, RoutedEventArgs e)
    {
        if (_model?.File.Path is { } path) BackUp(path);
    }

    /// <summary>Shows what is known about a project file, and its copies.</summary>
    internal void ShowDetails(string path)
    {
        var facts = new List<(string, string)> { ("File", path) };
        if (File.Exists(path))
        {
            var file = new FileInfo(path);
            facts.Add(("Modified", string.Create(CultureInfo.CurrentCulture, $"{file.LastWriteTime:F}")));
            facts.Add(("Size", ProjectArchive.SizeOf(file.Length)));
        }
        else facts.Add(("Modified", "File not found"));
        if (Frame.Desk.Devices.TryGetValue(path, out var devices)) facts.Add(("Devices", $"{devices}"));
        if (Frame.Desk.Tags.GetValueOrDefault(path) is { Length: > 0 } tags) facts.Add(("Tags", tags));
        if (Frame.OpenAt(path)?.Model is { } open)
        {
            facts.Add(("Now", open.File.IsChanged ? "Open, with changes that are not saved" : "Open"));
            facts.Add(("Group addresses", $"{open.Project.Installations.Of<Installation>().Sum(i => i.AllGroupAddresses.Count)}"));
        }
        ProjectWindow window = null!;
        window = new ProjectWindow(Frame, path, facts, () => (Archive.Find(path), RestorePoints.Find(path)), () => BackUp(path, window));
        window.ShowDialog();
        RenewProjects();
        if (window.OpenedCopy is { } copy)
        {
            SetOverview(false);
            OpenCopy(copy.Entry.PathOf(copy.Copy));
        }
        else if (window.Restored is { } back) Restore(back.Entry, back.Copy);
    }

    /// <summary>Writes a copy to a file that the user chooses, and opens it. What was in this file is kept as a restore point.</summary>
    internal void Restore(ProjectArchive.Entry entry, ProjectArchive.Copy copy)
    {
        var ask = new SaveFileDialog { Filter = "KNX project (*.knxproj)|*.knxproj", FileName = Path.GetFileName(entry.Source), Title = $"Restore the state of {copy.Time.ToString("g", CultureInfo.CurrentCulture)}" };
        if (Path.GetDirectoryName(entry.Source) is { } folder && Directory.Exists(folder)) ask.InitialDirectory = folder;
        if (ask.ShowDialog(Frame) != true) return;
        try
        {
            var to = Path.GetFullPath(ask.FileName);
            if (Frame.OpenAt(to) != null) throw new IOException("This file is open in a project tab. Close it first, or choose another file.");
            KeepRestorePoint(to);
            File.Copy(entry.PathOf(copy), to, true);
            File.SetLastWriteTime(to, DateTime.Now);
            if (copy.Devices > 0) Frame.Desk.Devices[to] = copy.Devices;
            SetOverview(false);
            OpenFile(to, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show(Frame, e.Message, "The project was not restored", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ------------------------------------------------------------ the settings

    private void ShowSettings(object sender, RoutedEventArgs e) => ShowSettings();
    private void ShowAbout(object sender, RoutedEventArgs e) => new AboutWindow(Frame).ShowDialog();

    internal void ShowSettings(string page = "Presentation")
    {
        var window = new SettingsWindow(Frame, this);
        Dress(window);
        window.Show(page);
        window.ShowDialog();
        RenewProjects();
    }

    string ISettingsSource.DataFolder => _settings.Folder;
    string ISettingsSource.ArchiveFolder => ArchiveFolder;
    Passwords ISettingsSource.Passwords => _passwords;
    IReadOnlyList<AppPackage> ISettingsSource.Apps => _runtime.Packages;
    IReadOnlyList<string> ISettingsSource.ProductPlaces => _library.Places;
    void ISettingsSource.InstallApp() => AddApp(this, new());
    void ISettingsSource.ForgetApp(AppPackage app) { if (Preferences.Current.Apps.Remove(app.Source)) Preferences.Current.Save(); }

    /// <summary>All keys of the workplace: those that the menus tell, and those that have no line in a menu.</summary>
    IReadOnlyList<KeyLine> ISettingsSource.Keys
    {
        get
        {
            var all = new List<KeyLine>();
            foreach (var menu in Bar.Items.OfType<MenuItem>()) Read(Plain(menu.Header), menu.Items);
            all.AddRange(_others.Where(a => a.Gesture.Length > 0 && !all.Exists(k => k.Keys == a.Gesture)).Select(a => new KeyLine("Workplace", a.Name.TrimEnd('…'), a.Gesture)));
            (string, string)[] others =
            [
                ("Quick menu", "Ctrl+Space"), ("Back", "Alt+Left"), ("Forward", "Alt+Right"), ("Find in the table", "Ctrl+F"), ("Menu bar", "Alt"),
                ("Next project tab", "Ctrl+Tab"), ("Project tab by its number", "Ctrl+1 … Ctrl+9"), ("Choose one more line of the tree", "Ctrl+Click"), ("Choose lines of the tree up to this one", "Shift+Click"),
                ("Link in order while dragging", "Alt"), ("Copy while dragging", "Ctrl"), ("Properties", "Alt+Enter"), ("Buildings", "Ctrl+F7"), ("Topology", "Ctrl+F8"), ("Group addresses", "Ctrl+F10"),
                ("Pending operations", "Ctrl+Shift+F7"), ("Workspaces", "Ctrl+Shift+F5"),
                ("Group addresses and topology side by side", "Ctrl+Alt+G"), ("The same with diagnostics", "Ctrl+Alt+D"),
            ];
            all.AddRange(others.Where(o => !all.Exists(k => k.Keys == o.Item2 && k.What == o.Item1)).Select(o => new KeyLine("Workplace", o.Item1, o.Item2)));
            return all;

            void Read(string group, ItemCollection items)
            {
                foreach (var i in items.OfType<MenuItem>())
                {
                    if (i.InputGestureText is { Length: > 0 } keys && !all.Exists(k => k.Group == group && k.Keys == keys)) all.Add(new(group, Plain(i.Header).TrimEnd('…'), keys));
                    Read(group, i.Items);
                }
            }
        }
    }
}
