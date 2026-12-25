using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Knx.Ets.Sdk;

namespace SixSeven.Host;

/// <summary>Shows what a file with group addresses would do to the project, before it does.</summary>
internal sealed class GroupImportWindow : DialogWindow
{
    private readonly GroupImport _import;
    private readonly TextBlock _error = new() { Ink = Palette.Error, TextWrapping = TextWrapping.Wrap };
    private readonly Button _ok = new PushButton { Content = "Import", IsDefault = true, MinWidth = 90 };

    public GroupImportWindow(Window? owner, string file, GroupImport import)
    {
        (Title, Owner, Width, Height, WindowStartupLocation, ShowInTaskbar) = ($"Import group addresses from {file}", owner, Looks.Grow(820), Looks.Grow(540), WindowStartupLocation.CenterOwner, false);
        _import = import;
        Resources.MergedDictionaries.Add(ListLooks.Framed);
        var panel = new DockPanel { Margin = new Thickness(8) };
        void Put(UIElement e, Dock where) { DockPanel.SetDock(e, where); panel.Children.Add(e); }

        Summary.Text = $"{import.Count(GroupChange.New)} new, {import.Count(GroupChange.Changed)} to change, {import.Count(GroupChange.Same)} without a change, {import.Count(GroupChange.Refused) + import.Problems.Count} left out. Nothing is deleted.";
        Put(Summary, Dock.Top);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        _ok.Click += (_, _) => Accept();
        buttons.Children.Add(_ok);
        buttons.Children.Add(new PushButton { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) });
        Put(buttons, Dock.Bottom);
        Put(_error, Dock.Bottom);
        Put(Changes, Dock.Bottom);
        if (import.Problems.Count > 0)
            Put(new TextBox { Text = string.Join(Environment.NewLine, import.Problems), IsReadOnly = true, MaxHeight = 90, Margin = new Thickness(0, 6, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Dock.Bottom);

        var view = new GridView();
        foreach (var (header, path, width) in new[] { ("Address", "Address", 80), ("Name in the file", "Name", 240), ("What", "State", 90), ("Details", "What", 350) })
            view.Columns.Add(new GridViewColumn { Header = header, Width = Looks.Grow(width), DisplayMemberBinding = new Binding(path) });
        List.View = view;
        // What needs a look comes first.
        List.ItemsSource = import.Groups.OrderBy(g => g.Change switch { GroupChange.Refused => 0, GroupChange.Changed => 1, GroupChange.New => 2, _ => 3 }).ToList();
        panel.Children.Add(List);
        Content = panel;
        Changes.IsEnabled = import.Count(GroupChange.Changed) > 0 || import.HasOldRanges;
        Changes.IsChecked = Changes.IsEnabled;
        Changes.Click += (_, _) => Check();
        Check();
    }

    public TextBlock Summary { get; } = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    public ListView List { get; } = new();
    public CheckBox Changes { get; } = new() { Content = "Also _change addresses and groups that are there already", Margin = new Thickness(0, 8, 0, 0) };
    /// <summary>What was made or changed.</summary>
    public IReadOnlyList<DomObject> Made { get; private set; } = [];

    private void Check() => _ok.IsEnabled = _import.Count(GroupChange.New) > 0 || _import.HasNewRanges || Changes.IsChecked == true;

    internal void Accept()
    {
        try { Made = _import.Do(Changes.IsChecked == true); }
        catch (Exception e) when (ValueLine.IsRefusal(e)) { _error.Text = e.Message; return; }
        DialogResult = true;
    }
}
