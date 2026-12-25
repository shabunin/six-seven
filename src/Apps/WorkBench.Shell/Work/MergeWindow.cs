using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace SixSeven.Host;

/// <summary>Shows what is not the same in a split project or in a draft, and asks what to take over from it.</summary>
internal sealed class MergeWindow : DialogWindow
{
    private readonly ListCollectionView _shown;
    private readonly string? _forbidden;
    /// <summary>An agent has made it.</summary>
    private readonly bool _isProposal;
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBox _details = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new(1), Padding = new(6) };

    /// <summary>Something has changed since the user has looked at it.</summary>
    internal const string Again = "Something was changed meanwhile, so please look at it once more. What you had chosen is still chosen where nothing is different.";

    /// <summary>Somebody wanted all of a proposal, and that is not possible without a look at it.</summary>
    internal const string Crossed = "The project was changed at the same places since this was begun. Those lines are red: choose what stays, and then accept it.";

    /// <param name="note">What the user should see before the rest.</param>
    /// <param name="forbidden">Why this one can only look. Null when they can take something over.</param>
    public MergeWindow(Window? owner, ProjectMerge merge, string? note = null, string? forbidden = null)
    {
        (Merge, _forbidden) = (merge, forbidden);
        var isDraft = merge.Draft != null;
        _isProposal = merge.Draft?.IsOfAgent == true;
        Resources.MergedDictionaries.Add(ListLooks.Framed);
        (Title, Owner, Width, Height, MinWidth, MinHeight, WindowStartupLocation, ShowInTaskbar) = (_isProposal ? "Accept a Proposal" : isDraft ? "Take Over a Draft" : "Merge Split Project", owner, Looks.Grow(1040), Looks.Grow(640), Looks.Grow(700), Looks.Grow(420), WindowStartupLocation.CenterOwner, false);

        var head = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8), Text = merge.About };
        var said = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8), FontWeight = FontWeights.SemiBold, Ink = Palette.Warning, Text = note ?? "" };
        if (note == null) said.Visibility = Visibility.Collapsed;

        _shown = new(merge.Items.ToList()) { Filter = o => IsShown((MergeItem)o) };
        List.ItemsSource = _shown;
        var view = new GridView();
        view.Columns.Add(new() { Header = "Take Over", Width = Looks.Grow(190), CellTemplate = Chooser() });
        foreach (var (name, path, width) in new[] { ("What", nameof(MergeItem.What), 70.0), ("Object", nameof(MergeItem.Name), 250), ("In the Part", nameof(MergeItem.Part), 75), ("In This Project", nameof(MergeItem.Here), 180), ("Details", nameof(MergeItem.Summary), 200) })
            if (path != nameof(MergeItem.Part) || merge.Base?.Parts != null) view.Columns.Add(new() { Header = name, Width = Looks.Grow(width), DisplayMemberBinding = new Binding(path) });
        List.View = view;
        ListLooks.FillLast(List, view);
        var row = new Style(typeof(ListViewItem), TryFindResource(typeof(ListViewItem)) as Style);
        row.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        var red = new DataTrigger { Binding = new Binding(nameof(MergeItem.IsConflict)), Value = true };
        red.Setters.Add(new Setter(ForegroundProperty, Named.By(Palette.Error)));
        row.Triggers.Add(red);
        List.ItemContainerStyle = row;
        List.SelectionChanged += (_, _) => Tell(List.SelectedItem as MergeItem);
        var menu = new ContextMenu();
        foreach (var (text, take) in new[] { ("_Take over", MergeTake.Theirs), (isDraft ? "_Leave out" : "_Keep ours", MergeTake.Nothing) })
        {
            var line = new MenuItem { Header = text };
            line.Click += (_, _) => { foreach (var i in List.SelectedItems.OfType<MergeItem>()) i.Take = take; };
            menu.Items.Add(line);
        }
        List.ContextMenu = menu;

        var bar = new WrapPanel { Margin = new(0, 0, 0, 6) };
        foreach (var b in new[] { All, Conflicts, Outside })
        {
            (b.GroupName, b.Margin, b.Style) = ("Shown", new(0, 0, 16, 0), null);
            b.Checked += (_, _) => _shown.Refresh();
            bar.Children.Add(b);
        }
        All.Content = $"All ({merge.Items.Count})";
        Conflicts.Content = $"Conflicts ({merge.Items.Count(i => i.IsConflict)})";
        Outside.Content = $"Outside the part ({merge.Items.Count(i => i.IsInPart == false)})";
        Outside.Visibility = merge.Base?.Parts == null ? Visibility.Collapsed : Visibility.Visible;
        All.IsChecked = true;

        var bottom = new DockPanel { Margin = new(0, 8, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { Ok, RejectButton, CancelButton }) { (b.MinWidth, b.Margin) = (90, new(8, 0, 0, 0)); buttons.Children.Add(b); }
        CancelButton.IsCancel = true;
        if (isDraft) Ok.Content = "_Take Over";
        if (_isProposal) (Ends.Content, Ends.ToolTip) = ("Then _close the proposal", "When it stays open, the agent can go on with it, and more can be accepted later");
        RejectButton.Visibility = _isProposal && forbidden == null ? Visibility.Visible : Visibility.Collapsed;
        RejectButton.Click += (_, _) => { IsRejected = true; DialogResult = false; };
        Ends.Visibility = isDraft && forbidden == null ? Visibility.Visible : Visibility.Collapsed;
        DockPanel.SetDock(Ends, Dock.Right);
        Ok.Click += (_, _) => DialogResult = true;
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(Ends);
        bottom.Children.Add(_count);

        var middle = new Grid();
        middle.RowDefinitions.Add(new() { Height = new(4, GridUnitType.Star), MinHeight = 120 });
        middle.RowDefinitions.Add(new() { Height = GridLength.Auto });
        // Whoever takes a script wants to read it first.
        middle.RowDefinitions.Add(new() { Height = new(merge.Items.Any(i => i.Code != null) ? 5 : 1, GridUnitType.Star), MinHeight = 70 });
        var splitter = new Splitter { IsAcross = true, Height = 8, Background = Brushes.Transparent };
        Grid.SetRow(splitter, 1);
        Grid.SetRow(_details, 2);
        foreach (UIElement e in new UIElement[] { List, splitter, _details }) middle.Children.Add(e);

        var all = new DockPanel { Margin = new(12) };
        foreach (var (e, dock) in new (UIElement, Dock)[] { (head, Dock.Top), (said, Dock.Top), (bar, Dock.Top), (bottom, Dock.Bottom) }) { DockPanel.SetDock(e, dock); all.Children.Add(e); }
        all.Children.Add(middle);
        Content = all;
        foreach (var i in merge.Items) i.PropertyChanged += Chosen;
        Count();
        // Those that need a look come first.
        List.SelectedItem = merge.Items.FirstOrDefault(i => i.IsConflict) ?? merge.Items.FirstOrDefault();
        if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
    }

    /// <summary>Tells all about one of them. The lines of a script stay as they were written.</summary>
    private void Tell(MergeItem? i)
    {
        var words = i == null ? "" : string.Join("\n", i.Details.Prepend(i.Name + (i.Here.Length > 0 ? $" — in this project: {i.Here}" : "")));
        _details.Text = i?.Code is { } code ? $"{words}\n\n{code}" : words;
        _details.TextWrapping = i?.Code == null ? TextWrapping.Wrap : TextWrapping.NoWrap;
        if (i?.Code != null) _details.SetResourceReference(FontFamilyProperty, Letters.CodeFont); else _details.ClearValue(FontFamilyProperty);
        _details.ScrollToHome();
    }

    internal ProjectMerge Merge { get; }
    /// <summary>What is told about the chosen one.</summary>
    internal string Details => _details.Text;
    internal ListView List { get; } = new() { SelectionMode = SelectionMode.Extended };
    internal RadioButton All { get; } = new();
    internal RadioButton Conflicts { get; } = new();
    internal RadioButton Outside { get; } = new() { ToolTip = "Things that do not belong to the lines, rooms or trades that the project was split for" };
    /// <summary>Whether the draft is over when that is done.</summary>
    internal CheckBox Ends { get; } = new() { Content = "Then _close the draft", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 8, 0), ToolTip = "When it stays open, the work in it can go on, and more can be taken over later" };
    internal Button Ok { get; } = new PushButton { Content = "_Merge", IsDefault = true };
    internal Button CancelButton { get; } = new PushButton { Content = "Cancel" };
    /// <summary>Nothing of a proposal is wanted. The reason is asked for next.</summary>
    internal Button RejectButton { get; } = new PushButton { Content = "_Reject…", ToolTip = "The project stays as it is, and the agent gets to read why" };
    internal bool IsRejected { get; private set; }

    private bool IsShown(MergeItem i) => Conflicts.IsChecked == true ? i.IsConflict : Outside.IsChecked != true || i.IsInPart == false;

    private void Chosen(object? sender, PropertyChangedEventArgs e) => Count();
    private void Count()
    {
        var n = Merge.Items.Count(i => i.Take != MergeTake.Nothing);
        var all = Merge.Items.Count;
        _count.Text = all == 0 ? _isProposal ? "There is nothing different: all of it is in the project already." : "There is nothing to take over: both have the same."
            : _forbidden ?? $"{n} of {all} will be {(_isProposal ? "accepted" : "taken over")}";
        // The button says how much that is.
        if (_isProposal) Ok.Content = all == 0 || Merge.Items.Any(i => i.Take == MergeTake.Ours) ? "_Accept" : n == all ? "_Accept All" : $"_Accept {n} of {all}";
        // Who wants nothing of a draft throws it away.
        Ok.IsEnabled = _forbidden == null && (all == 0 ? _isProposal : Merge.Draft == null || n > 0);
    }

    private static DataTemplate Chooser()
    {
        var box = new FrameworkElementFactory(typeof(ComboBox));
        box.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(MergeItem.Choices)));
        box.SetValue(ItemsControl.DisplayMemberPathProperty, nameof(MergeChoice.Text));
        box.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(MergeItem.Choice)) { Mode = BindingMode.TwoWay });
        box.SetValue(MarginProperty, new Thickness(0, 1, 0, 1));
        return new() { VisualTree = box };
    }
}
