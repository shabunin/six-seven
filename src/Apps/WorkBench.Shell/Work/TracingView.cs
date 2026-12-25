using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A line of the log.</summary>
internal sealed class TracingLine(TraceEntry entry)
{
    public TraceEntry Entry { get; } = entry;
    public string Time => Entry.Time.ToString("G", CultureInfo.CurrentCulture);
    public string User => Entry.User;
    public string Text => Entry.IsForeign ? "Entry of another program that only it can read" : Entry.Text;
    public string Detail => Entry.Detail.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "   |   ", StringComparison.Ordinal);
    public string? Tip => Entry.Detail.Length > 0 ? Entry.Detail : null;
    public object Ink => Entry.IsForeign ? Palette.Faint : SystemColors.ControlTextBrushKey;
    public bool Matches(string[] words) => words.All(w => new[] { Time, User, Text, Entry.Detail }.Any(t => t.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
}

/// <summary>The log of a project: what was done to it, when, and by whom. The newest comes first.</summary>
public sealed class TracingView : UserControl
{
    private static readonly (TraceLevel Level, string Text)[] Levels = [(TraceLevel.None, "Off"), (TraceLevel.Operations, "Operations"), (TraceLevel.Detailed, "Operations with details")];

    private readonly ProjectTracing _tracing;
    private readonly string _name;
    private ObservableCollection<TracingLine> _lines = [];
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Ink = Palette.Dim, Margin = new(8, 0, 0, 0) };
    private readonly TextBlock _none = new() { TextWrapping = TextWrapping.Wrap, Margin = new(12, 40, 12, 0), Ink = Palette.Dim, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top };
    private bool _isWaiting, _isFilling;
    private string[] _words = [];

    internal TracingView(KnxProject file)
    {
        (_tracing, _name) = (file.Tracing, file.Name);
        Resources.MergedDictionaries.Add(ListLooks.Lists);
        var bar = new DockPanel();
        void Add(FrameworkElement e, Dock where, double left = 0) { DockPanel.SetDock(e, where); e.Margin = new(left, 0, where == Dock.Right ? 0 : 8, 0); e.VerticalAlignment = VerticalAlignment.Center; bar.Children.Add(e); }
        Add(new Label { Content = "Lo_g:", Target = Level, Padding = new(0) }, Dock.Left);
        Add(Level, Dock.Left);
        foreach (var b in new[] { ClearButton, ExportButton }) Add(b, Dock.Right, 8);
        Add(_count, Dock.Right, 8);
        Search.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(Search);
        Level.ItemsSource = Levels.Select(l => l.Text).ToList();
        Level.MinWidth = 160;
        Level.ToolTip = "The log is kept in the project. It tells what was done from now on, and it cannot be taken back with Undo.";
        Level.SelectionChanged += (_, _) => { if (!_isFilling && Level.SelectedIndex >= 0) _tracing.Level = Levels[Level.SelectedIndex].Level; };
        Search.TextChanged += (_, _) => { _words = Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries); (List.ItemsSource as ListCollectionView)?.Refresh(); Count(); };
        ExportButton.Click += (_, _) => Export();
        ClearButton.Click += (_, _) => Empty();

        var view = new GridView();
        foreach (var (head, path, width) in new[] { ("Time", nameof(TracingLine.Time), 135.0), ("User", nameof(TracingLine.User), 100), ("What", nameof(TracingLine.Text), 300), ("Details", nameof(TracingLine.Detail), 520) })
            {
            var column = new GridViewColumn { Header = head, DisplayMemberBinding = new Binding(path) };
            SizeExtension.Set(column, GridViewColumn.WidthProperty, width);
            view.Columns.Add(column);
        }
        List.View = view;
        var look = new Style(typeof(ListViewItem), TryFindResource(typeof(ListViewItem)) as Style);
        look.Setters.Add(new Setter(Named.TextProperty, new Binding(nameof(TracingLine.Ink))));
        look.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(TracingLine.Tip))));
        List.ItemContainerStyle = look;

        var all = new DockPanel { Ground = Palette.FormPage };
        var band = new Band { Kind = BandKind.Strap, Padding = new(8, 5, 8, 5), Child = bar };
        DockPanel.SetDock(band, Dock.Top);
        all.Children.Add(band);
        all.Children.Add(new Grid { Children = { List, _none } });
        Content = all;
        _tracing.Changed += Later;
        IsVisibleChanged += (_, _) => { if (IsVisible) Renew(); };
        Renew();
    }

    internal ComboBox Level { get; } = new();
    internal TextBox Search { get; } = new SearchBox { Hint = "Search the log" };
    internal ListView List { get; } = new();
    internal Button ExportButton { get; } = new PushButton { Content = "_Export…" };
    internal Button ClearButton { get; } = new PushButton { Content = "_Clear…" };

    /// <summary>Lets go of the project.</summary>
    internal void Clear() => _tracing.Changed -= Later;

    // Much can happen in one go.
    private void Later()
    {
        if (_isWaiting) return;
        _isWaiting = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _isWaiting = false; if (IsVisible) Renew(); });
    }

    internal void Renew()
    {
        _isFilling = true;
        Level.SelectedIndex = Array.FindIndex(Levels, l => l.Level == _tracing.Level);
        _isFilling = false;
        var more = _tracing.EntriesFrom(_lines.Count);
        // Someone has emptied it, or another project was put in its place.
        if (more.Count == 0 && _tracing.EntriesFrom(Math.Max(0, _lines.Count - 1)).Count == 0) { _lines = []; more = _tracing.Entries; }
        if (List.ItemsSource != null && _lines.Count > 0 && more.Count < 50) foreach (var e in more) _lines.Insert(0, new(e));
        else if (more.Count > 0 || List.ItemsSource == null || _lines.Count == 0)
        {
            // Large projects have some ten thousand of them.
            _lines = [.. more.Reverse().Select(e => new TracingLine(e)), .. _lines];
            List.ItemsSource = new ListCollectionView(_lines) { Filter = o => _words.Length == 0 || ((TracingLine)o).Matches(_words) };
        }
        Count();
    }

    private void Count()
    {
        var shown = List.Items.Count;
        _count.Text = _lines.Count == 0 ? "" : shown == _lines.Count ? $"{shown} entries" : $"{shown} of {_lines.Count} entries";
        _none.Text = shown > 0 ? "" : _lines.Count > 0 ? "Nothing in the log is like that." : _tracing.Level == TraceLevel.None ? "The log is off. When it is on, the project notes who has changed what, and what was loaded into the devices." : "Nothing has happened yet.";
        (ExportButton.IsEnabled, ClearButton.IsEnabled) = (shown > 0, _lines.Count > 0);
    }

    /// <summary>What is in the list, as a table for other programs.</summary>
    internal string Table()
    {
        static string Cell(string text) => text.AsSpan().IndexOfAny("\",\n\r") < 0 ? text : $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        var to = new StringBuilder("Time,User,What,Details\r\n");
        foreach (var l in List.Items.Cast<TracingLine>()) to.Append(CultureInfo.InvariantCulture, $"{l.Entry.Time:yyyy-MM-dd HH:mm:ss},{Cell(l.User)},{Cell(l.Text)},{Cell(l.Entry.Detail)}\r\n");
        return to.ToString();
    }

    private void Export()
    {
        var ask = new SaveFileDialog { Filter = "Tables (*.csv)|*.csv", FileName = $"{string.Concat(_name.Split(Path.GetInvalidFileNameChars()))} log.csv" };
        if (ask.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(ask.FileName, Table(), new UTF8Encoding(true)); _count.Text = "Exported"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(Window.GetWindow(this)!, e.Message, "The log was not exported", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Empty()
    {
        if (MessageBox.Show(Window.GetWindow(this)!, $"Delete all {_lines.Count} entries of the log? They cannot be brought back.", "Project Tracing", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK) _tracing.Clear();
    }
}
