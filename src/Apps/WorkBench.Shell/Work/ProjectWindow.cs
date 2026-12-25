using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SixSeven.Host;

/// <summary>A copy of a project in the list of its window.</summary>
internal sealed record CopyLine(ProjectArchive.Entry Entry, ProjectArchive.Copy Copy, bool IsArchive)
{
    public string When => Copy.Time.ToString("G", CultureInfo.CurrentCulture);
    public string Kind => IsArchive ? "Archive" : "Before it was saved";
    public string Comment => Copy.Comment;
    public string Devices => Copy.Devices > 0 ? $"{Copy.Devices}" : "";
    public string Size => ProjectArchive.SizeOf(Copy.Size);
}

/// <summary>What is known about a project file, and all copies of it: those in the archive, and what it was before it was saved.</summary>
internal sealed class ProjectWindow : DialogWindow
{
    private readonly Func<(ProjectArchive.Entry? Archive, ProjectArchive.Entry? Points)> _read;
    private readonly TextBlock _none = new() { Text = "There are no copies of this project yet.", Margin = new(4, 8, 4, 8), Ink = Palette.Dim };

    /// <param name="facts">Lines about the file.</param>
    /// <param name="read">Reads which copies there are now.</param>
    /// <param name="keep">Puts the file into the archive.</param>
    public ProjectWindow(Window owner, string path, IReadOnlyList<(string Name, string Value)> facts, Func<(ProjectArchive.Entry? Archive, ProjectArchive.Entry? Points)> read, Action keep)
    {
        _read = read;
        Resources.MergedDictionaries.Add(ListLooks.Framed);
        (Title, Owner, Width, Height, MinWidth, MinHeight, WindowStartupLocation, ShowInTaskbar) =
            ($"Details of {Path.GetFileNameWithoutExtension(path)}", owner, Looks.Grow(720), Looks.Grow(480), Looks.Grow(480), Looks.Grow(320), WindowStartupLocation.CenterOwner, false);

        var about = new Grid { Margin = new(0, 0, 0, 12) };
        about.ColumnDefinitions.Add(new() { Width = new(130) });
        about.ColumnDefinitions.Add(new());
        foreach (var (name, value) in facts)
        {
            about.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var (label, text) = (new TextBlock { Text = name, Ink = Palette.Dim, Margin = new(0, 2, 8, 2) },
                new TextBox { Text = value, IsReadOnly = true, BorderThickness = default, Background = System.Windows.Media.Brushes.Transparent, TextWrapping = TextWrapping.Wrap, Margin = new(0, 2, 0, 2), Padding = default });
            Grid.SetColumn(text, 1);
            Grid.SetRow(label, about.RowDefinitions.Count - 1);
            Grid.SetRow(text, about.RowDefinitions.Count - 1);
            about.Children.Add(label);
            about.Children.Add(text);
        }

        var view = new GridView();
        foreach (var (header, property, width) in new[] { ("Time", "When", 150.0), ("Kind", "Kind", 130), ("Comment", "Comment", 210), ("Devices", "Devices", 60), ("Size", "Size", 80) })
            view.Columns.Add(new() { Header = header, Width = width, DisplayMemberBinding = new Binding(property) });
        Copies.View = view;
        Copies.SelectionMode = SelectionMode.Single;
        Copies.ItemsSource = _lines;
        Copies.SelectionChanged += (_, _) => Look();
        Copies.MouseDoubleClick += (_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is CopyLine) End(OpenedCopy = Chosen); };

        KeepButton = Button("_Back Up to Archive…", () => { keep(); Fill(); });
        KeepButton.IsEnabled = File.Exists(path);
        OpenButton = Button("_Open as Working Copy", () => End(OpenedCopy = Chosen));
        RestoreButton = Button("_Restore…", () => End(Restored = Chosen));
        DeleteButton = Button("_Delete Copy…", DeleteCopy);
        var buttons = new DockPanel { Margin = new(0, 10, 0, 0) };
        var close = new PushButton { Content = "Close", IsCancel = true, MinWidth = 84 };
        DockPanel.SetDock(close, Dock.Right);
        buttons.Children.Add(close);
        buttons.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { KeepButton, OpenButton, RestoreButton, DeleteButton } });

        var all = new DockPanel { Margin = new(14) };
        DockPanel.SetDock(about, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        all.Children.Add(about);
        all.Children.Add(buttons);
        all.Children.Add(new Grid { Children = { Copies, new Grid { Children = { _none }, Margin = new(0, 26, 0, 0), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false } } });
        Content = all;
        Fill();
    }

    private readonly ObservableCollection<CopyLine> _lines = [];
    internal ListView Copies { get; } = new();
    internal Button KeepButton { get; }
    internal Button OpenButton { get; }
    internal Button RestoreButton { get; }
    internal Button DeleteButton { get; }
    private CopyLine? Chosen => Copies.SelectedItem as CopyLine;

    /// <summary>The copy that is to be opened, or written back, when the window is closed.</summary>
    internal CopyLine? OpenedCopy { get; private set; }
    internal CopyLine? Restored { get; private set; }

    private static Button Button(string text, Action work)
    {
        var b = new PushButton { Content = text, Margin = new(0, 0, 8, 0) };
        b.Click += (_, _) => work();
        return b;
    }

    private void End(CopyLine? chosen) { if (chosen != null) DialogResult = true; }

    private void Fill()
    {
        var (archive, points) = _read();
        _lines.Clear();
        foreach (var l in (archive?.Copies.Select(c => new CopyLine(archive, c, true)) ?? []).Concat(points?.Copies.Select(c => new CopyLine(points, c, false)) ?? []).OrderByDescending(l => l.Copy.Time)) _lines.Add(l);
        _none.Visibility = _lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Look();
    }

    private void Look() => OpenButton.IsEnabled = RestoreButton.IsEnabled = DeleteButton.IsEnabled = Chosen != null;

    private void DeleteCopy()
    {
        if (Chosen is not { } c) return;
        if (MessageBox.Show(this, $"Delete the copy of {c.When}{(c.Comment.Length > 0 ? $" ({c.Comment})" : "")}? The project file stays. The copy cannot be brought back.", "Delete a copy", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try { ProjectArchive.Delete(c.Entry, c.Copy); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, e.Message, "The copy was not deleted", MessageBoxButton.OK, MessageBoxImage.Error); }
        Fill();
    }
}
