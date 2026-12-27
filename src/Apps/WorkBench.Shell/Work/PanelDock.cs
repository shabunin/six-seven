using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SixSeven.Host;

// Split a leaf in place so unaffected panels keep their controls, focus and scroll positions.
internal static class PanelDock
{
    internal static TabControl? Group(FrameworkElement item) =>
        item.Parent is TabItem tab ? tab.Parent as TabControl : null;

    internal static void Select(FrameworkElement item)
    {
        if (item.Parent is TabItem tab) tab.IsSelected = true;
    }

    // Replace a leaf without disturbing the other cells or the selected tab.
    internal static void Replace(FrameworkElement old, FrameworkElement replacement)
    {
        if (old.Parent is TabItem tab) { tab.Content = replacement; return; }
        if (old.Parent is Window window) { window.Content = replacement; return; }
        var parent = (Grid)old.Parent;
        var index = parent.Children.IndexOf(old);
        Grid.SetRow(replacement, Grid.GetRow(old));
        Grid.SetColumn(replacement, Grid.GetColumn(old));
        parent.Children.RemoveAt(index);
        parent.Children.Insert(index, replacement);
        Grid.SetRow(old, 0);
        Grid.SetColumn(old, 0);
    }

    internal static void Split(FrameworkElement target, FrameworkElement added, Dock side, double portion = 0.5)
    {
        target = Group(target) ?? target;
        var parent = (Grid)target.Parent;
        var index = parent.Children.IndexOf(target);
        var rows = side is Dock.Top or Dock.Bottom;
        var before = side is Dock.Left or Dock.Top;
        var split = new Grid { Tag = side };
        var first = new GridLength(Math.Clamp(portion, 0.08, 0.92), GridUnitType.Star);
        var last = new GridLength(1 - first.Value, GridUnitType.Star);
        var bar = new Splitter
        {
            IsAcross = rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            ResizeDirection = rows ? GridResizeDirection.Rows : GridResizeDirection.Columns,
            Cursor = rows ? Cursors.SizeNS : Cursors.SizeWE,
            KeyboardIncrement = 12
        };
        parent.Children.Remove(target);
        Grid.SetRow(split, Grid.GetRow(target));
        Grid.SetColumn(split, Grid.GetColumn(target));
        parent.Children.Insert(index, split);
        var a = before ? added : target;
        var b = before ? target : added;
        Grid.SetColumn(a, 0);
        Grid.SetRow(a, 0);
        Grid.SetColumn(b, rows ? 0 : 2);
        Grid.SetRow(b, rows ? 2 : 0);
        if (rows)
        {
            split.RowDefinitions.Add(new() { Height = first, MinHeight = 75 });
            split.RowDefinitions.Add(new() { Height = GridLength.Auto });
            split.RowDefinitions.Add(new() { Height = last, MinHeight = 75 });
            Grid.SetRow(bar, 1);
        }
        else
        {
            split.ColumnDefinitions.Add(new() { Width = first, MinWidth = 144 });
            split.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            split.ColumnDefinitions.Add(new() { Width = last, MinWidth = 144 });
            Grid.SetColumn(bar, 1);
        }
        split.Children.Add(a);
        split.Children.Add(bar);
        split.Children.Add(b);
    }

    internal static void Remove(FrameworkElement element)
    {
        if (Group(element) is { } group && element.Parent is TabItem tab)
        {
            tab.Content = null;
            group.Items.Remove(tab);
            if (group.Items.Count == 1)
            {
                var last = (TabItem)group.Items[0];
                var remainingPanel = (FrameworkElement)last.Content;
                last.Content = null;
                Replace(group, remainingPanel);
            }
            return;
        }
        if (element.Parent is not Grid split) return;
        // It was the only one.
        if (split.Tag is not Dock) { split.Children.Remove(element); return; }
        if (split.Parent is not Grid parent) return;
        var index = parent.Children.IndexOf(split);
        var remaining = (FrameworkElement)split.Children[split.Children[0] == element ? 2 : 0];
        split.Children.Clear();
        parent.Children.RemoveAt(index);
        Grid.SetColumn(remaining, Grid.GetColumn(split));
        Grid.SetRow(remaining, Grid.GetRow(split));
        parent.Children.Insert(index, remaining);
        Grid.SetColumn(element, 0);
        Grid.SetRow(element, 0);
    }
}

internal sealed record PaneLayout(string Kind, double Ratio = 0, PaneLayout? First = null, PaneLayout? Second = null,
    PaneLayout[]? Tabs = null, int Selected = 0, PanelState? State = null)
{
    /// <summary>The same without the panels of some kinds. Null when nothing is left.</summary>
    internal PaneLayout? Without(Func<string, bool> goes)
    {
        if (Kind == "Tabs")
        {
            var left = Tabs!.Select((t, i) => (Pane: t.Without(goes), IsSelected: i == Selected)).Where(t => t.Pane != null).ToList();
            return left.Count < 2 ? left.FirstOrDefault().Pane : this with { Tabs = [.. left.Select(t => t.Pane!)], Selected = Math.Max(0, left.FindIndex(t => t.IsSelected)) };
        }
        if (Kind is not ("Rows" or "Columns")) return goes(Kind) ? null : this;
        var (first, second) = (First!.Without(goes), Second!.Without(goes));
        return first == null || second == null ? first ?? second : this with { First = first, Second = second };
    }
}
/// <param name="TopologyOnly">Older files have only this for the section that the project tree is kept to.</param>
/// <param name="TreePart">The section that the project tree is kept to, by its name. None: the whole tree.</param>
internal sealed record SavedWorkspace(PaneLayout Root, string[] Floating, bool TopologyOnly = false,
    WindowPlacement?[]? Bounds = null, WindowPlacement? Main = null, ViewState? View = null, PanelState?[]? FloatingState = null,
    string? TreePart = null)
{
    internal Part? Section => Enum.TryParse<Part>(TreePart, out var part) && Enum.IsDefined(part) ? part : TopologyOnly ? Part.Topology : (Part?)null;

    /// <summary>The same without the panels of some kinds. When none is left of what was open, it has that of the project.</summary>
    internal SavedWorkspace Without(Func<string, bool> goes)
    {
        var root = Root.Kind == ProjectView.NoKind ? null : Root.Without(goes);
        var left = Enumerable.Range(0, Floating.Length).Where(i => !goes(Floating[i])).ToArray();
        T[]? Left<T>(T[]? all) => all == null ? null : [.. left.Select(i => all.ElementAtOrDefault(i)!)];
        var hadPanels = Root.Kind != ProjectView.NoKind || Floating.Length > 0;
        return this with
        {
            Root = root ?? new(hadPanels && left.Length == 0 ? ProjectView.ProjectKind : ProjectView.NoKind),
            Floating = Left(Floating)!, Bounds = Left(Bounds), FloatingState = Left(FloatingState),
        };
    }
}
