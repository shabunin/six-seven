using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

public sealed partial class ProjectView
{
    /// <summary>A project file that was used here, as its card on the start page shows it.</summary>
    internal sealed record RecentProject(string Path)
    {
        public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
        public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
        /// <summary>Words of the user that help to find the project.</summary>
        public string Tags { get; set; } = "";
        // An underscore would be read as the mark of a key.
        public string TagsText => Tags.Length == 0 ? "Add tags" : Tags.Replace("_", "__", StringComparison.Ordinal);
        public bool IsMissing => !File.Exists(Path);
        public DateTime Written => IsMissing ? DateTime.MinValue : File.GetLastWriteTime(Path);
        public string Modified => IsMissing ? "File not found" : string.Create(CultureInfo.CurrentCulture, $"Modified: {Written:g}");
        /// <summary>As many as the file had when it was here last, 0 when that is not known.</summary>
        public int Devices { get; set; }
        public string Contents => Devices switch { 0 => " ", 1 => "1 device", _ => $"{Devices} devices" };
        public bool IsOpen { get; set; }
        public bool IsArchived { get; set; }

        internal bool Matches(string[] words) => words.All(w => Path.Contains(w, StringComparison.CurrentCultureIgnoreCase) || Tags.Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>A project that is open in this window, as its card in the overview shows it.</summary>
    internal sealed record OpenCard(ProjectView Tab, string Name, string State, string Place, bool IsCurrent) : System.ComponentModel.INotifyPropertyChanged
    {
        // Nothing in it changes. But WPF puts what does not tell its changes into a list of the whole program, and there
        // the card would keep the view after it is closed.
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
    }

    /// <summary>How many projects the start page keeps.</summary>
    private const int MostRecent = 60;

    private List<RecentProject> _recent => Frame.Desk.Recent;
    internal const string RecentName = "recent-projects.json", DevicesName = "project-devices.json";
    private string RecentFile => Path.Combine(_settings.Folder, RecentName);
    private string TagsFile => Path.Combine(_settings.Folder, "project-tags.json");
    private string DevicesFile => Path.Combine(_settings.Folder, DevicesName);

    internal ItemsControl RecentFiles => StartProjects.Local;
    internal TextBox ProjectQuery => StartProjects.Query;
    internal Button ForgetRecent => StartProjects.ForgetButton;
    internal ItemsControl OverviewRecent => OverviewHost.Local;
    internal TextBox OverviewQuery => OverviewHost.Query;
    internal ItemsControl OpenProjects => OverviewHost.Opened;
    private static StringComparer Paths => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private bool UnsavedCopy => _copySource != null && _model?.File.Path == null;
    private GridLength _treeWidth = new(270);

    private sealed record FileStamp(string Path, long Size, DateTime Written)
    {
        internal static FileStamp? Read(string path)
        {
            var f = new FileInfo(path);
            return f.Exists ? new(f.FullName, f.Length, f.LastWriteTimeUtc) : null;
        }
    }

    private void BeginProjects()
    {
        try
        {
            var isFirst = !Frame.Desk.IsRead;
            Frame.Desk.IsRead = true;
            if (isFirst && File.Exists(TagsFile))
                foreach (var (path, tags) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(TagsFile)) ?? [])
                    if (!string.IsNullOrWhiteSpace(tags)) Frame.Desk.Tags[path] = tags.Trim();
            if (isFirst && File.Exists(DevicesFile))
                foreach (var (path, count) in JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(DevicesFile)) ?? []) Frame.Desk.Devices[path] = count;
            if (isFirst && File.Exists(RecentFile))
                foreach (var path in (JsonSerializer.Deserialize<string[]>(File.ReadAllText(RecentFile)) ?? [])
                    .Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p) &&
                        p.EndsWith(".knxproj", StringComparison.OrdinalIgnoreCase)).Distinct(Paths).Take(MostRecent))
                    _recent.Add(Recent(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Word.Text = "Recent projects could not be read.";
        }
        StartProjects.Host = OverviewHost.Host = this;
        OverviewHost.IsOver = true;
        SetProjectLayout(false);
    }

    private RecentProject Recent(string path) => new(path) { Tags = Frame.Desk.Tags.GetValueOrDefault(path, "") };

    /// <summary>The projects that were used here, with what is known about them now.</summary>
    internal IReadOnlyList<RecentProject> LocalProjects()
    {
        foreach (var p in _recent) (p.Devices, p.IsOpen) = (Frame.Desk.Devices.GetValueOrDefault(p.Path), Frame.OpenAt(p.Path) != null);
        return _recent;
    }

    /// <summary>Shows the cards of the projects on the start page and in the overview, each with its own search.</summary>
    private void RenewProjects()
    {
        StartProjects.Renew();
        OverviewHost.Renew();
    }

    private void RememberProject(string path)
    {
        if (!path.EndsWith(".knxproj", StringComparison.OrdinalIgnoreCase)) return;
        path = Path.GetFullPath(path);
        _recent.RemoveAll(p => Paths.Equals(p.Path, path));
        _recent.Insert(0, Recent(path));
        if (_recent.Count > MostRecent) _recent.RemoveRange(MostRecent, _recent.Count - MostRecent);
        if (_model is { } m) Frame.Desk.Devices[path] = m.Project.Installations.Of<Installation>().Sum(i => i.AllDevices.Count);
        SaveRecent();
    }

    private void SaveRecent()
    {
        RenewProjects();
        try
        {
            Directory.CreateDirectory(_settings.Folder);
            File.WriteAllText(RecentFile, JsonSerializer.Serialize(_recent.Select(p => p.Path)));
            File.WriteAllText(DevicesFile, JsonSerializer.Serialize(Frame.Desk.Devices));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Word.Text = "Recent projects could not be saved.";
        }
    }

    internal void ClearRecent()
    {
        _recent.Clear();
        SaveRecent();
    }

    // ------------------------------------------------------------ the cards of the projects

    internal void OpenRecent(RecentProject project, bool copy)
    {
        SetOverview(false);
        OpenFile(project.Path, copy);
    }

    internal ContextMenu CardMenu(RecentProject project)
    {
        var menu = new ContextMenu();
        MenuItem Add(string header, Action run, ImageSource? icon = null)
        {
            var item = new MenuItem { Header = header, Icon = icon == null ? null : new Glyph { Source = icon, Width = 15, Height = 15 } };
            item.Click += (_, e) => { e.Handled = true; run(); };
            menu.Items.Add(item);
            return item;
        }
        Add("_Open", () => OpenRecent(project, false), Icons.Project);
        Add("Open a _working copy", () => OpenRecent(project, true));
        menu.Items.Add(new Separator());
        Add("_Details…", () => ShowDetails(project.Path), Icons.Info);
        var export = Add("_Export…", () => ExportProject(project), Icons.Save);
        var archive = Add("_Back up to archive…", () => BackUp(project.Path), Icons.Archive);
        var reveal = Add("Show in _folder", () => RevealProject(project), Icons.Folder);
        Add("Copy _path", () => Clipboard.SetText(project.Path));
        menu.Items.Add(new Separator());
        Add("Edit _tags…", () => AskForTags(project));
        Add("_Remove from the list", () => ForgetProject(project), Icons.Delete);
        // The file may have gone since the card was made.
        menu.Opened += (_, _) => (export.IsEnabled, archive.IsEnabled, reveal.IsEnabled) = (!project.IsMissing, !project.IsMissing, Desktop.IsThere && Directory.Exists(project.Folder));
        return menu;
    }

    /// <summary>Writes a copy of the file of a project to where the user wants it. The project stays as it is.</summary>
    internal void ExportProject(RecentProject project)
    {
        var ask = new SaveFileDialog { Filter = "KNX project (*.knxproj)|*.knxproj", FileName = project.Name + ".knxproj", Title = "Export Project" };
        if (ask.ShowDialog(Frame) != true) return;
        try
        {
            var to = Path.GetFullPath(ask.FileName);
            if (Paths.Equals(to, Path.GetFullPath(project.Path))) throw new IOException("The project file cannot be replaced by its own copy. Select another file.");
            if (Frame.OpenAt(to) != null) throw new IOException("This file is open in a project tab. Select another file.");
            File.Copy(project.Path, to, true);
            Word.Text = $"Exported to {to}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show(Frame, e.Message, "Project not exported", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RevealProject(RecentProject project)
    {
        try { Process.Start(new ProcessStartInfo(project.Folder) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            Word.Text = $"The folder cannot be opened: {project.Folder}";
        }
    }

    internal void AskForTags(RecentProject project)
    {
        var tags = Form.Text("Tags", project.Tags, "Keywords for the search, separated by commas");
        new FormWindow(Frame, new($"Tags of {project.Name}", "Save", [tags], () => { SetTags(project, tags.Value); return []; })).ShowDialog();
    }

    /// <summary>Keeps the tags of a project. They stay with its path, also while it is not in the list.</summary>
    internal void SetTags(RecentProject project, string tags)
    {
        project.Tags = string.Join(", ", tags.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (project.Tags.Length == 0) Frame.Desk.Tags.Remove(project.Path); else Frame.Desk.Tags[project.Path] = project.Tags;
        RenewProjects();
        try
        {
            Directory.CreateDirectory(_settings.Folder);
            File.WriteAllText(TagsFile, JsonSerializer.Serialize(Frame.Desk.Tags));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Word.Text = "The tags could not be saved.";
        }
    }

    /// <summary>Takes a project from the list. Its file stays where it is.</summary>
    internal void ForgetProject(RecentProject project)
    {
        _recent.Remove(project);
        SaveRecent();
    }

    internal void GoToOpen(ProjectView tab)
    {
        SetOverview(false);
        tab.Come();
    }

    private void CloseCurrent(object sender, RoutedEventArgs e) => CloseProject();
    internal void OpenProjectCopy(object sender, RoutedEventArgs e)
    {
        var ask = new OpenFileDialog { Filter = "KNX project (*.knxproj)|*.knxproj", Title = "Open Working Copy" };
        if (ask.ShowDialog(Frame) == true) OpenCopy(ask.FileName);
    }

    // A project opened from a stream has no default save destination.
    internal bool OpenCopy(string path) => OpenFile(path, true);

    private bool OpenFile(string path, bool copy)
    {
        KnxProject? file;
        FileStamp? stamp;
        try
        {
            path = Path.GetFullPath(path);
            if (!copy && Frame.OpenAt(path) is { } existing) { existing.Come(); return true; }
            stamp = FileStamp.Read(path);
            file = Unlock(Path.GetFileName(path), password =>
            {
                if (!copy) return KnxProject.Open(path, password);
                using var input = File.OpenRead(path);
                return KnxProject.Open(input, password);
            }, path);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException)
        {
            Log.Write("Project", "ERROR", $"{path}: {e.Message}");
            MessageBox.Show(Frame, e.Message, "Project not opened", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        if (file == null) return false;
        _library.KeepMaster(file.Archive);
        var tab = Frame.Destination();
        tab._copySource = copy ? path : null;
        tab._openedFile = copy ? null : stamp;
        tab.Show(new ProjectWorkspace(file));
        tab.RememberProject(path);
        if (!copy) tab.LookForSession(path);
        return true;
    }

    internal string? SaveConflict(string destination)
    {
        var path = Path.GetFullPath(destination);
        if (Frame.OpenAt(path) is { } other && other.Model != _model) return "This file is open in another project tab. Select another file.";
        if (_copySource != null && Paths.Equals(path, _copySource))
            return "A working copy cannot replace the original project. Use Save As to select another file.";
        if (_session == null && _openedFile is { } opened && Paths.Equals(path, opened.Path) &&
            FileStamp.Read(opened.Path) != opened)
            return "The project file was changed or removed on disk. Use Save As to save your changes to another file.";
        return null;
    }

    private void SetProjectLayout(bool open)
    {
        var visible = open ? Visibility.Visible : Visibility.Collapsed;
        // The start page is in it too.
        if (!open) DockProject();
        _overviewOpen = false;
        OverviewHost.Visibility = Visibility.Collapsed;
        DockRoot.IsEnabled = true;
        WorkplaceBar.Visibility = Actions.Visibility = ProjectBar.Visibility = Explorer.Visibility = TreeSplitter.Visibility = visible;
        TreeColumn.MinWidth = open ? 80 : 0;
        if (!open) _treeWidth = TreeColumn.Width;
        TreeColumn.Width = open ? _treeWidth : new GridLength(0);
        if (PropertiesPanel.Visibility == Visibility.Visible) _propertiesWidth = PropertiesColumn.Width;
        bool properties = open && PropertiesItem.IsChecked;
        PropertiesPanel.Visibility = PropertiesSplitter.Visibility = properties ? Visibility.Visible : Visibility.Collapsed;
        CollapsedRail.Visibility = open && !properties ? Visibility.Visible : Visibility.Collapsed;
        PropertiesColumn.Width = properties ? _propertiesWidth : new GridLength(0);
        PropertiesItem.IsEnabled = CloseItem.IsEnabled = SearchItem.IsEnabled = open;
        _hasWorkplace = open;
        // In a project the catalog, the bus and the messages have panels. So their pages go as the start page does, and the table takes their place.
        if (open) Pages.SelectedItem = StartPage;
        if (!open)
        {
            _treePart = null;
            TreeTitle.Text = "Project";
            PanelSwitchButton.Icon = Icons.Project;
            ProjectState.Text = Breadcrumb.Text = "";
            ClearNavigation();
            StartProjects.Reset();
            _openedFile = null;
            _copySource = null;
            _search = null;
            Pages.SelectedItem = StartPage;
        }
        UpdatePageTabs();
    }

    private void ProjectSummary()
    {
        if (_model is not { } m) return;
        var mode = UnsavedCopy ? "Working copy" : ProjectSplit.IsSplit(m.File) ? "Split project" : _session != null ? "Shared session" :
            m.File.FilePlace == null ? "New project" : "Project";
        ProjectState.Text = OwnDraft is { } d ? $"Draft   /   Session {d.Session}   /   Schema {m.File.SchemaVersion}" : $"{mode}   /   {(m.File.IsChanged ? "Unsaved changes" : m.File.FilePlace == null ? "In memory" : "Saved")}   /   Schema {m.File.SchemaVersion}";
        SaveQuick.IsEnabled = SaveItem.IsEnabled;
        BackUpItem.IsEnabled = m.File.Path != null;
    }
}
