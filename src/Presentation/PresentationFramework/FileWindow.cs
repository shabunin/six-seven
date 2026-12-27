using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Portable.Framework;

/// <summary>The window in which files and folders are chosen, where the host has none of its own.</summary>
internal sealed class FileWindow : Window
{
    private sealed record Entry(string Name, string Path, bool IsFolder, string Size = "", string Changed = "")
    {
        // Typing the first letters in the list looks for it.
        public override string ToString() => Name;
    }

    private readonly Portable.Windows.Pick _what;
    private readonly TextBox _place = new() { Padding = SystemWindow.FieldRoom, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ListView _list = new() { MinHeight = 160 };
    private readonly TextBox _name = new() { Padding = SystemWindow.FieldRoom, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _filter = new() { MinWidth = 160, Margin = new Thickness(8, 0, 0, 0) };
    private string _folder;
    private string[] _chosen = [];

    [ModuleInitializer]
    internal static void Offer() => Portable.Windows.Host.PickAbove = static (owner, what) =>
    {
        if (Portable.Apartment.Of(System.Threading.Thread.CurrentThread) != System.Threading.ApartmentState.STA) return [];
        var w = new FileWindow(what);
        if (owner != null)
        {
            new WindowInteropHelper(w).Owner = owner.Root.Handle;
            w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        w.ShowDialog();
        return w._chosen;
    };

    private FileWindow(Portable.Windows.Pick what)
    {
        _what = what;
        SystemWindow.Dress(this);
        Title = what.Title is { Length: > 0 } t ? t : what.Folder ? "Select folder" : what.Save ? "Save as" : "Open";
        (Width, Height, MinWidth, MinHeight) = (720, 480, 400, 320);
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var up = new Button { Content = "_Up", MinWidth = 48, Margin = new Thickness(8, 0, 0, 8) };
        up.Click += (_, _) => Up();
        _place.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(_place.Text); } };
        var top = Row(_place, up);

        var ok = SystemWindow.Button(what.Folder ? "_Select" : what.Save ? "_Save" : "_Open", isDefault: true);
        ok.Click += (_, _) => Accept();
        var cancel = SystemWindow.Button("Cancel", isCancel: true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { ok, cancel } };

        foreach (var (name, patterns) in what.Filters ?? []) _filter.Items.Add(new ComboBoxItem { Content = name, Tag = patterns });
        _filter.SelectedIndex = Math.Clamp(what.Filter - 1, 0, Math.Max(0, _filter.Items.Count - 1));
        _filter.SelectionChanged += (_, _) => Fill();
        _filter.Visibility = _filter.Items.Count == 0 || what.Folder ? Visibility.Collapsed : Visibility.Visible;
        var label = new Label { Content = what.Folder ? "_Folder:" : "File _name:", Target = _name, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(label, Dock.Left);
        var names = Row(_name, _filter);
        names.Children.Insert(0, label);
        names.Margin = new Thickness(0, 10, 0, 0);

        _list.SelectionMode = what.Many ? SelectionMode.Extended : SelectionMode.Single;
        _list.View = new GridView
        {
            Columns =
            {
                new GridViewColumn { Header = "Name", Width = 400, DisplayMemberBinding = new System.Windows.Data.Binding(nameof(Entry.Name)) },
                new GridViewColumn { Header = "Size", Width = 96, DisplayMemberBinding = new System.Windows.Data.Binding(nameof(Entry.Size)) },
                new GridViewColumn { Header = "Modified", Width = 144, DisplayMemberBinding = new System.Windows.Data.Binding(nameof(Entry.Changed)) },
            },
        };
        TextSearch.SetTextPath(_list, nameof(Entry.Name));
        _list.SelectionChanged += (_, _) =>
        {
            var files = _list.SelectedItems.Cast<Entry>().Where(e => e.IsFolder == what.Folder && e.Name != "..").Select(static e => e.Name).ToList();
            if (files.Count > 0) _name.Text = files.Count == 1 ? files[0] : string.Join(" ", files.Select(static n => $"\"{n}\""));
        };
        _list.MouseDoubleClick += (_, e) => { if (_list.SelectedItem is Entry entry && e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(_list, o) != null) Take(entry); };
        _list.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Back) Up();
            else if (e.Key == Key.Enter && _list.SelectedItem is Entry { IsFolder: true } entry) Take(entry);
            else return;
            e.Handled = true;
        };

        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(names, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(12), Children = { top, buttons, names, _list } };

        var start = what.Start;
        _name.Text = what.Name ?? "";
        if (Path.IsPathRooted(_name.Text)) (start, _name.Text) = (Path.GetDirectoryName(_name.Text), Path.GetFileName(_name.Text));
        _folder = Directory.Exists(start) ? Path.GetFullPath(start) : Directory.GetCurrentDirectory();
        if (what.Within is { } within && !within.Has(_folder)) _folder = within.Folder;
        Fill();
        // Nothing is written beside these. Whoever cannot see them hears what they are.
        foreach (var (part, name) in new (UIElement, string)[] { (_place, "Location"), (_list, "Files"), (_filter, "File type") }) System.Windows.Automation.AutomationProperties.SetName(part, name);
        Loaded += (_, _) =>
        {
            if (!what.Save) { _list.Focus(); return; }
            _name.Focus();
            _name.Select(0, Path.GetFileNameWithoutExtension(_name.Text).Length);
        };
    }

    private static DockPanel Row(UIElement wide, UIElement right)
    {
        DockPanel.SetDock(right, Dock.Right);
        return new DockPanel { Children = { right, wide } };
    }

    // What is above the top of a disk of Windows: the disks.
    private const string Computer = "";

    private void Up()
    {
        if (_folder == Computer || IsTop) return;
        var from = Path.GetFileName(_folder);
        if (Path.GetDirectoryName(_folder) is { } above) Go(above);
        else if (OperatingSystem.IsWindows()) { _folder = Computer; Fill(); }
        else return;
        if (_list.Items.Cast<Entry>().FirstOrDefault(e => e.Name == from) is { } entry) Select(entry);
    }

    /// <summary>Nobody goes up from here: it is the folder that they are kept to.</summary>
    private bool IsTop => _what.Within is { } within && Path.TrimEndingDirectorySeparator(_folder) == Path.TrimEndingDirectorySeparator(within.Folder);

    private bool MayUse(string path)
    {
        if (_what.Within is not { } within || within.Has(path)) return true;
        Say($"Only files in the folder {within.Folder} can be selected.");
        return false;
    }

    private void Select(Entry entry)
    {
        _list.SelectedItem = entry;
        _list.ScrollIntoView(entry);
        _list.UpdateLayout();
        (_list.ItemContainerGenerator.ContainerFromItem(entry) as UIElement)?.Focus();
    }

    private bool Go(string folder)
    {
        try
        {
            if (folder.StartsWith('~')) folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + folder[1..];
            folder = Path.GetFullPath(folder, _folder == Computer ? Directory.GetCurrentDirectory() : _folder);
            if (!MayUse(folder)) return false;
            if (!Directory.Exists(folder)) { Say($"The folder {folder} does not exist."); return false; }
            var before = _folder;
            _folder = folder;
            if (Fill()) return true;
            _folder = before;
            Fill();
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { Say(e.Message); }
        return false;
    }

    private void Say(string text) => MessageBox.Show(this, text, Title, MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>Shows what is in the folder; false when one may not look into it.</summary>
    private bool Fill()
    {
        var all = new List<Entry>();
        if (_folder == Computer) all.AddRange(DriveInfo.GetDrives().Where(static d => d.IsReady).Select(static d => new Entry(d.Name, d.Name, true)));
        else
        {
            if (!IsTop && (OperatingSystem.IsWindows() || Path.GetDirectoryName(_folder) != null)) all.Add(new("..", "", true, "folder"));
            try
            {
                var here = new DirectoryInfo(_folder);
                bool IsShown(FileSystemInfo f) => (f.Attributes & FileAttributes.Hidden) == 0 && !f.Name.StartsWith('.');
                all.AddRange(here.EnumerateDirectories().Where(IsShown).OrderBy(static d => d.Name, StringComparer.CurrentCultureIgnoreCase).Select(static d => new Entry(d.Name, d.FullName, true, "folder", $"{d.LastWriteTime:g}")));
                var patterns = (_filter.SelectedItem as ComboBoxItem)?.Tag as string[] ?? [];
                if (!_what.Folder)
                    all.AddRange(here.EnumerateFiles().Where(f => IsShown(f) && (patterns.Length == 0 || patterns.Any(p => p == "*.*" || FileSystemName.MatchesSimpleExpression(p, f.Name))))
                        .OrderBy(static f => f.Name, StringComparer.CurrentCultureIgnoreCase).Select(static f => new Entry(f.Name, f.FullName, false, Size(f.Length), $"{f.LastWriteTime:g}")));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say(e.Message); return false; }
        }
        _list.ItemsSource = all;
        _place.Text = _folder;
        if (_what.Folder) _name.Text = _folder == Computer ? "" : Path.GetFileName(_folder);
        return true;
    }

    private static string Size(long bytes) => bytes < 10_000 ? $"{bytes} B" : bytes < 10_000_000 ? $"{bytes / 1024:N0} KB" : $"{bytes / 1024 / 1024:N0} MB";

    private void Take(Entry entry)
    {
        if (entry.Path.Length == 0) Up();
        else if (entry.IsFolder) { if (Go(entry.Path) && _list.Items.Count > 0) Select((Entry)_list.Items[0]); }
        else Accept();
    }

    private void Accept()
    {
        var text = _name.Text.Trim();
        if (_what.Folder)
        {
            // The name is that of the folder one is in, or of one that is in it.
            var inside = _folder == Computer ? text : _list.SelectedItem is Entry { IsFolder: true, Path.Length: > 0 } e && e.Name == text ? e.Path : text.Length == 0 || text == Path.GetFileName(_folder) ? _folder : Path.GetFullPath(text, _folder);
            if (inside.Length == 0 || !MayUse(inside)) return;
            if (!Directory.Exists(inside)) { Say($"The folder {inside} does not exist."); return; }
            Finish([inside]);
            return;
        }
        if (text.Length == 0) { if (_list.SelectedItem is Entry { IsFolder: true } f) Take(f); return; }
        var names = text.Contains('"') ? text.Split('"', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [text];
        if (names.Length > 1 && !_what.Many) names = names[..1];
        string[] paths;
        try { paths = [.. names.Select(n => Path.GetFullPath(n.StartsWith('~') ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + n[1..] : n, _folder == Computer ? Directory.GetCurrentDirectory() : _folder))]; }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { Say(e.Message); return; }
        if (!Array.TrueForAll(paths, MayUse)) return;
        if (paths.Length == 1 && Directory.Exists(paths[0])) { _name.Text = ""; Go(paths[0]); return; }

        if (_what.Extension is { Length: > 0 } extension)
            paths = [.. paths.Select(p => Path.HasExtension(p) || !_what.Save && File.Exists(p) ? p : $"{p}.{extension.TrimStart('.')}")];
        if (!_what.Save && paths.FirstOrDefault(static p => !File.Exists(p)) is { } none) { Say($"The file {none} does not exist."); return; }
        if (_what.Save && !Directory.Exists(Path.GetDirectoryName(paths[0]))) { Say($"The folder {Path.GetDirectoryName(paths[0])} does not exist."); return; }
        if (_what.Save && _what.AskBeforeReplacing && File.Exists(paths[0]) && MessageBox.Show(this, $"{Path.GetFileName(paths[0])} already exists. Replace it?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Finish(paths);
    }

    private void Finish(string[] paths)
    {
        _chosen = paths;
        Close();
    }
}
