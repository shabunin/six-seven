using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A group object of the present device with the one that takes its place.</summary>
internal sealed class ReplaceRow(ReplacedObject present, DeviceReplacement all) : Observable
{
    public ReplacedObject Present { get; } = present;
    public string Title => Present.Title;
    public string Size => Workbench.NameOf(Present.Size);
    public string Groups => string.Join(", ", Present.Groups);
    public ReplacedObject? New => all.Of(Present);
    public string NewTitle => New?.Title ?? "Not assigned yet";
    public string How => all.HowSure(Present) switch { ReplacementMatch.Sure => "Same", ReplacementMatch.Guessed => "Similar", ReplacementMatch.Chosen => "Chosen", _ => "" };
    public object Ink => all.HowSure(Present) switch { ReplacementMatch.Sure or ReplacementMatch.Chosen => Palette.Good, ReplacementMatch.Guessed => Palette.Warning, _ => Palette.Error };
    public void Renew() => Raise("");
}

/// <summary>A group object of the new device.</summary>
/// <param name="For">The present object that has it already.</param>
internal sealed record ReplaceTarget(ReplacedObject Object, string For)
{
    public string Title => Object.Title;
}

/// <summary>Before a device with another program takes the place of others: which of its group objects gets which links.</summary>
internal sealed class ReplaceWindow : DialogWindow
{
    private const string Kind = "Object assignments (*.json)|*.json";

    private readonly DeviceReplacement _replacement;
    private readonly TextBlock _error = new() { Ink = Palette.Error, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _lost = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0), Ink = Palette.Error };
    private readonly TextBlock _fitting = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 4), Ink = Palette.Dim };

    /// <param name="by">What the new device is called.</param>
    public ReplaceWindow(Window? owner, DeviceReplacement replacement, string by)
    {
        _replacement = replacement;
        var hasObjects = replacement.Present.Count > 0;
        Resources.MergedDictionaries.Add(ListLooks.Framed);
        (Title, Owner, Width, MinWidth, WindowStartupLocation, ShowInTaskbar) = ("Replace Device", owner, Looks.Grow(hasObjects ? 980 : 620), Looks.Grow(560), WindowStartupLocation.CenterOwner, false);
        if (hasObjects) (Height, MinHeight) = (Looks.Grow(620), Looks.Grow(420)); else SizeToContent = SizeToContent.Height;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { LoadButton, SaveButton, BackButton, OkButton, CancelButton }) { (b.MinWidth, b.Margin) = (90, new(8, 0, 0, 0)); buttons.Children.Add(b); }
        LoadButton.ToolTip = "Takes the assignment from a file that was saved for the same products";
        SaveButton.ToolTip = "Keeps the assignment for the same replacement in another project";
        LoadButton.Visibility = SaveButton.Visibility = hasObjects ? Visibility.Visible : Visibility.Collapsed;
        BackButton.ToolTip = "Take another product";
        (OkButton.IsDefault, CancelButton.IsCancel) = (true, true);
        LoadButton.Click += (_, _) => Try(LoadAssignment);
        SaveButton.Click += (_, _) => Try(SaveAssignment);
        BackButton.Click += (_, _) => { WantsAnother = true; Close(); };
        OkButton.Click += (_, _) => Finish();
        var bottom = new DockPanel { Margin = new(0, 10, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_error);

        var devices = replacement.Devices;
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8) };
        note.Inlines.Add(new Run($"{(devices.Count == 1 ? Chosen.NameOf(devices[0]) : $"{devices.Count} devices")} → {by}") { FontWeight = FontWeights.SemiBold });
        note.Inlines.Add(new Run(hasObjects
            ? ". Choose for each group object the one that takes over its links, flags and description. The place, the address and the name stay; the parameters are those of the new device."
            : $". {(devices.Count == 1 ? "The present device has" : "The present devices have")} no links. The place, the address and the name stay; the parameters are those of the new device."));

        var all = new DockPanel { Margin = new(16, 12, 16, 12) };
        DockPanel.SetDock(note, Dock.Top);
        foreach (var e in new UIElement[] { bottom, _lost }) DockPanel.SetDock(e, Dock.Bottom);
        foreach (var e in new UIElement[] { note, bottom, _lost }) all.Children.Add(e);
        if (hasObjects) all.Children.Add(MakeObjects());
        Content = all;
        Loaded += (_, _) => { if (hasObjects) Objects.Focus(); else OkButton.Focus(); };
    }

    internal ListView Objects { get; } = new() { SelectionMode = SelectionMode.Single };
    internal ListView Targets { get; } = new() { SelectionMode = SelectionMode.Single };
    internal Button AssignButton { get; } = new PushButton { Content = "_Assign" };
    internal Button ClearButton { get; } = new PushButton { Content = "Remove Assi_gnment" };
    internal Button LoadButton { get; } = new PushButton { Content = "_Load…" };
    internal Button SaveButton { get; } = new PushButton { Content = "_Save…" };
    internal Button BackButton { get; } = new PushButton { Content = "_Back" };
    internal Button OkButton { get; } = new PushButton { Content = "_Replace" };
    internal Button CancelButton { get; } = new PushButton { Content = "Cancel" };
    internal string Error => _error.Text;
    internal string Lost => _lost.Text;

    /// <summary>The devices are replaced.</summary>
    public bool IsDone { get; private set; }
    /// <summary>The user goes back to take another product.</summary>
    public bool WantsAnother { get; private set; }
    public IReadOnlyList<ProgramReport> Reports { get; private set; } = [];

    private static GridView Columns(params (string Head, string Path, double Width)[] all)
    {
        var view = new GridView();
        foreach (var (head, path, width) in all) view.Columns.Add(new GridViewColumn { Header = head, Width = Looks.Grow(width), DisplayMemberBinding = new Binding(path) });
        return view;
    }

    private Grid MakeObjects()
    {
        Objects.View = Columns(("Present Object", nameof(ReplaceRow.Title), 185), ("Length", nameof(ReplaceRow.Size), 58), ("Group Addresses", nameof(ReplaceRow.Groups), 120), ("New Object", nameof(ReplaceRow.NewTitle), 185), ("", nameof(ReplaceRow.How), 56));
        var ink = new Style(typeof(ListViewItem), TryFindResource(typeof(ListViewItem)) as Style);
        ink.Setters.Add(new Setter(Named.TextProperty, new Binding(nameof(ReplaceRow.Ink))));
        Objects.ItemContainerStyle = ink;
        Targets.View = Columns(("Object", nameof(ReplaceTarget.Title), 215), ("Taken By", nameof(ReplaceTarget.For), 74));

        var assigning = new Grid();
        assigning.ColumnDefinitions.Add(new() { Width = new(2, GridUnitType.Star), MinWidth = 260 });
        assigning.ColumnDefinitions.Add(new() { Width = new(12) });
        assigning.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MinWidth = 200 });
        var right = new DockPanel();
        var row = new WrapPanel { Margin = new(0, 6, 0, 0) };
        foreach (var b in new[] { AssignButton, ClearButton }) { (b.MinWidth, b.Margin) = (80, new(0, 0, 8, 0)); row.Children.Add(b); }
        DockPanel.SetDock(_fitting, Dock.Top);
        DockPanel.SetDock(row, Dock.Bottom);
        foreach (var e in new UIElement[] { _fitting, row, Targets }) right.Children.Add(e);
        Grid.SetColumn(right, 2);
        assigning.Children.Add(Objects);
        assigning.Children.Add(right);

        ReplaceRow[] rows = [.. _replacement.Present.Select(p => new ReplaceRow(p, _replacement))];
        Objects.ItemsSource = rows;
        Objects.SelectedItem = rows.FirstOrDefault(o => o.New == null) ?? rows[0];
        Objects.SelectionChanged += (_, _) => ShowTargets();
        Targets.SelectionChanged += (_, _) => AssignButton.IsEnabled = Targets.SelectedItem != null;
        Targets.MouseDoubleClick += (_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is ReplaceTarget) Assign(); };
        AssignButton.Click += (_, _) => Assign();
        ClearButton.Click += (_, _) => { if (Objects.SelectedItem is ReplaceRow r) { _replacement.Assign(r.Present, null); Renew(); } };
        Renew();
        return assigning;
    }

    private void ShowTargets()
    {
        var row = Objects.SelectedItem as ReplaceRow;
        var taken = Objects.Items.Cast<ReplaceRow>().Where(o => o.New != null).ToDictionary(o => o.New!.Id, o => $"{o.Present.Number}");
        var all = row == null ? [] : _replacement.Available.Where(a => DeviceReplacement.Fits(row.Present, a)).Select(a => new ReplaceTarget(a, taken.GetValueOrDefault(a.Id, ""))).ToList();
        Targets.ItemsSource = all;
        Targets.SelectedItem = all.Find(t => t.Object.Id == row?.New?.Id);
        AssignButton.IsEnabled = Targets.SelectedItem != null;
        ClearButton.IsEnabled = row?.New != null;
        _fitting.Text = row == null ? "" : all.Count == 0 ? $"The new device shows no object with {row.Size}." : $"Objects of the new device with {row.Size}";
    }

    private void Renew()
    {
        foreach (var o in Objects.Items.Cast<ReplaceRow>()) o.Renew();
        ShowTargets();
        var lost = _replacement.Lost;
        _lost.Text = lost.Count == 0 ? "" : $"{(lost.Count == 1 ? "1 group object is" : $"{lost.Count} group objects are")} not assigned: links to {string.Join(", ", lost.SelectMany(o => o.Groups).Distinct().Take(10))}{(lost.SelectMany(o => o.Groups).Distinct().Count() > 10 ? ", …" : "")} will be lost.";
    }

    private void Assign()
    {
        if (Objects.SelectedItem is not ReplaceRow row || Targets.SelectedItem is not ReplaceTarget to) return;
        Try(() => _replacement.Assign(row.Present, to.Object));
        Renew();
        // On to the next one that has nothing yet.
        if (Objects.Items.Cast<ReplaceRow>().SkipWhile(o => o != row).Concat(Objects.Items.Cast<ReplaceRow>()).FirstOrDefault(o => o.New == null) is { } next) { Objects.SelectedItem = next; Objects.ScrollIntoView(next); }
    }

    private void LoadAssignment()
    {
        var ask = new OpenFileDialog { Filter = Kind };
        if (ask.ShowDialog(this) != true) return;
        var n = _replacement.Load(File.ReadAllText(ask.FileName));
        Renew();
        if (n == 0) throw new ValueException("No object of this file is in these devices.");
    }

    private void SaveAssignment()
    {
        var ask = new SaveFileDialog { Filter = Kind, FileName = "assignment.json" };
        if (ask.ShowDialog(this) == true) File.WriteAllText(ask.FileName, _replacement.Save());
    }

    private void Finish() => Try(() =>
    {
        Mouse.OverrideCursor = Cursors.Wait;
        try { Reports = _replacement.Do(); }
        finally { Mouse.OverrideCursor = null; }
        IsDone = true;
        try { DialogResult = true; }
        catch (InvalidOperationException) { Close(); } // It was not opened as a dialog.
    });

    private void Try(Action work)
    {
        try { _error.Text = ""; work(); }
        catch (Exception e) when (ValueLine.IsRefusal(e) || e is IOException or InvalidDataException or UnauthorizedAccessException) { _error.Text = e.Message; }
    }
}
