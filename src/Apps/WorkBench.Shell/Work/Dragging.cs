using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>
/// Objects of the project that are dragged from one tree, table or list to another one. A group address on a group
/// object makes a link, and a device on a room, a line or a trade goes there. While the mouse is over something, a
/// small text tells what letting go would do.
/// </summary>
internal static class Dragging
{
    /// <param name="Product">A product of the catalog. It is no object of the project yet, so there are no items then.</param>
    private sealed record Load(object Scope, IReadOnlyList<DomObject> Items, int Version, Product? Product = null);

    /// <summary>A product that is dragged, by its name, and what makes devices of it in a place.</summary>
    internal sealed record Product(string Name, Action<object> Add);

    /// <summary>What letting go would do, in words, and how it is done.</summary>
    internal sealed record Drop(string Hint, Action Do);

    // Each window thread drags for itself.
    [ThreadStatic] private static Load? _now;
    [ThreadStatic] private static Popup? _hint;
    [ThreadStatic] private static (object Item, long Since) _over;

    /// <summary>How long the mouse rests on a closed line of a tree until it opens.</summary>
    private const int OpensAfter = 700;

    /// <summary>Lets the user drag things out of a view, and drop things on it.</summary>
    /// <param name="scope">What the view belongs to. Things are not dragged from one project to another.</param>
    /// <param name="chosen">The lines that are chosen together, where the view itself does not know that.</param>
    public static void Attach(ItemsControl view, object scope, Func<ProjectWorkspace?> model, Action<string> tell, Func<IEnumerable<object>>? chosen = null)
    {
        Point from = default;
        object? pressed = null;
        List<object> held = [];
        IEnumerable<object> Chosen() => chosen?.Invoke() ?? view switch
        {
            MultiSelector m => m.SelectedItems.Cast<object>(),
            ListBox l => l.SelectedItems.Cast<object>(),
            TreeView t => t.SelectedItem is { } one ? [one] : [],
            _ => [],
        };

        view.AllowDrop = true;
        view.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // A chip with a group address is moved within its row, and not the row.
            (from, pressed) = (e.GetPosition(view), LinkChips.Around<LinkChip>(e.OriginalSource) != null ? null : LineAt(e.OriginalSource, view));
            // Pressing on one of several chosen lines leaves only that one chosen, so they are kept for the dragging.
            held = pressed != null && Keyboard.Modifiers == ModifierKeys.None && Chosen().ToList() is { Count: > 1 } all && all.Contains(pressed) ? all : pressed == null ? [] : [pressed];
        };
        view.PreviewMouseMove += (_, e) =>
        {
            if (pressed == null || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(view) - from).Length < 6 || model() is not { } m) return;
            if (Keyboard.FocusedElement is TextBoxBase text && view.IsAncestorOf((DependencyObject)text)) return;
            // In the list of groups a range or a function stands for the addresses in it.
            var items = held.SelectMany<object, object?>(l => l is GroupLine g ? GroupsList.In(g.Target) : [Real(KeyOf(l))]).OfType<DomObject>().Where(CanDrag).Distinct().ToList();
            pressed = null;
            if (items.Count == 0) return;
            if (held.Count > 1 || view is ListBox) Choose(view, held);
            e.Handled = true;
            _now = new(scope, items, m.Version);
            try { DragDrop.DoDragDrop(view, new DataObject(DataFormats.UnicodeText, Fields.Title(items)), DragDropEffects.Link | DragDropEffects.Move | DragDropEffects.Copy); }
            finally { (_now, _over) = (null, default); Hint(null, view, default); }
        };
        view.PreviewMouseLeftButtonUp += (_, _) => pressed = null;
        view.DragOver += (_, e) => Over(e, false);
        view.Drop += (_, e) => Over(e, true);
        view.DragLeave += (_, _) => Hint(null, view, default);

        void Over(DragEventArgs e, bool isDrop)
        {
            if (_now is not { } load) return;
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            var line = LineAt(e.OriginalSource, view);
            if (!isDrop) OpenAfterAWhile(line);
            var locked = model()?.File.Forbidden;
            var drop = locked == null && line != null && load.Scope == scope && model() is { } m && load.Version == m.Version
                ? load.Product is { } product ? For(product, KeyOf(line)) : For(load.Items, KeyOf(line), Following(view, line, [.. Chosen()]), e.KeyStates.HasFlag(DragDropKeyStates.AltKey), e.KeyStates.HasFlag(DragDropKeyStates.ControlKey)) : null;
            Hint(isDrop ? null : locked ?? drop?.Hint, view, e.GetPosition(view));
            if (drop == null) return;
            e.Effects = DragDropEffects.Link;
            if (!isDrop) return;
            try { drop.Do(); tell(drop.Hint + "  ✓"); }
            catch (Exception ex) when (ValueLine.IsRefusal(ex) || ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                tell(ex.Message);
                e.Effects = DragDropEffects.None;
            }
        }
    }

    /// <summary>Lets the user drag products out of the catalog onto a line, a room or a trade.</summary>
    /// <param name="made">What is dragged when it is this product.</param>
    public static void AttachProducts(ListView view, object scope, Func<ProjectWorkspace?> model, Func<CatalogEntry, Product> made)
    {
        Point from = default;
        CatalogEntry? pressed = null;
        view.PreviewMouseLeftButtonDown += (_, e) => (from, pressed) = (e.GetPosition(view), LineAt(e.OriginalSource, view) as CatalogEntry);
        view.PreviewMouseLeftButtonUp += (_, _) => pressed = null;
        view.PreviewMouseMove += (_, e) =>
        {
            if (pressed is not { } product || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(view) - from).Length < 6 || model() is not { } m) return;
            pressed = null;
            e.Handled = true;
            Choose(view, [product]);
            _now = new(scope, [], m.Version, made(product));
            try { DragDrop.DoDragDrop(view, new DataObject(DataFormats.UnicodeText, product.Name), DragDropEffects.Link | DragDropEffects.Copy); }
            finally { (_now, _over) = (null, default); Hint(null, view, default); }
        };
    }

    // ------------------------------------------------------------ what it would do

    /// <summary>What it does when a product is let go on something; null when no device can be made there.</summary>
    internal static Drop? For(Product product, object? target) =>
        target is Line or Segment or BuildingPart or BuildingFunction or Trade ? new($"Add {product.Name} to {Where(target)}", () => product.Add(target)) : null;

    private static string Where(object? target) =>
        target is not DomObject place ? "the top" : Fields.Title([place]) is var kind && $"{place}" is { Length: > 0 } name ? $"{kind.ToLower(System.Globalization.CultureInfo.CurrentCulture)} {name}" : kind;

    /// <summary>What it does when things are let go on something; null when that means nothing.</summary>
    /// <param name="following">The lines from the target on, or those that are chosen when the target is one of them.</param>
    /// <param name="isInOrder">Links the first with the first, the second with the second and so on.</param>
    public static Drop? For(IReadOnlyList<DomObject> items, object? target, IReadOnlyList<object?> following, bool isInOrder, bool isCopy)
    {
        target = Real(target);
        var (groups, objects) = (items.OfType<GroupAddress>().ToList(), items.OfType<ComObjectInstanceRef>().ToList());
        if (groups.Count == items.Count && target is ComObjectInstanceRef o)
        {
            if (!isInOrder || groups.Count == 1) return new($"Link {Say(groups)} with {NameOf(o)}", () => Workbench.LinkAll([o], groups));
            var to = following.OfType<ComObjectInstanceRef>().Take(groups.Count).ToList();
            return to.Count < groups.Count ? null : new($"Link {groups.Count} group addresses in order with {NameOf(to[0])} – {NameOf(to[^1])}", () => Workbench.LinkInOrder(to, groups));
        }
        if (objects.Count == items.Count && target is GroupAddress g)
        {
            if (!isInOrder || objects.Count == 1) return new($"Link {Say(objects)} with {g}", () => Workbench.LinkAll(objects, [g]));
            var to = following.Select(Real).OfType<GroupAddress>().Take(objects.Count).ToList();
            return to.Count < objects.Count ? null : new($"Link {objects.Count} group objects in order with {to[0]} – {to[^1]}", () => Workbench.LinkInOrder(objects, to));
        }
        // A device on a device says nothing of a place.
        if (objects.Count > 0 || target is Device || !Workbench.CanPaste(items, target)) return null;
        if (target is DomObject t && items.Any(i => t.Element().AncestorsAndSelf().Contains(i.Element()))) return null;
        if (!isCopy && items.All(i => IsThere(i, target))) return null;
        var where = Where(target);
        if (target is BuildingFunction f && groups.Count > 0) return new($"Put {Say(groups)} into {f.Name}", () => Workbench.Paste(items, target, false));
        return new($"{(isCopy ? "Copy" : "Move")} {Say(items)} to {(target is Place { Part: Part.WithoutLine } ? "the devices without a line" : where)}", () => Workbench.Paste(items, target, !isCopy));
    }

    /// <summary>Whether something can be dragged. Areas and main groups have no other place to go to.</summary>
    private static bool CanDrag(DomObject o) => o is ComObjectInstanceRef or Device or GroupAddress or Segment or Line or BuildingPart or BuildingFunction or Trade or GroupRange { ParentRange: not null };

    private static bool IsThere(DomObject o, object? target) => o switch
    {
        Device d when target is BuildingPart or BuildingFunction => d.Building == Workbench.Near<BuildingPart>(target),
        Device d when target is Trade t => d.Trade == t,
        Device d when target is Place => d.Up<Line>() == null,
        Device d => (Workbench.Near<Segment>(target) as DomObject ?? Workbench.Near<Line>(target)) is { } line && d.Element().Ancestors().Contains(line.Element()),
        GroupAddress g when target is BuildingFunction f => Functions.Of(g).Any(u => u.Function == f),
        GroupAddress g => g.Parent == Workbench.Near<GroupRange>(target),
        Segment s => s.Parent == Workbench.Near<Line>(target),
        Line l => l.Parent == Workbench.Near<Area>(target),
        GroupRange r => target is DomObject to && (r.ParentRange == to || r.ParentRange == (to as GroupRange)?.ParentRange),
        BuildingPart b => target is Place ? b.ParentBuildingPart == null : b.ParentBuildingPart == target,
        BuildingFunction f => f.Up<BuildingPart>() == Workbench.Near<BuildingPart>(target),
        Trade t => target is Place ? t.Up<Trade>() == null : t.Up<Trade>() == target,
        _ => false,
    };

    private static string NameOf(ComObjectInstanceRef o) => $"{o.Number}: {string.Join(" - ", new[] { o.Text, o.FunctionText }.Where(t => t.Length > 0))}";

    private static string Say(IReadOnlyList<DomObject> all) => all is [var one]
        ? one switch { ComObjectInstanceRef o => $"{o.Parent.IndividualAddressString} {NameOf(o)}", Device d => $"{d.IndividualAddressString} {ProjectTree.NameOf(d)}".TrimEnd(), _ => $"{one}" }
        : all[0] switch { GroupAddress => $"{all.Count} group addresses", ComObjectInstanceRef => $"{all.Count} group objects", Device => $"{all.Count} devices", _ => $"{all.Count} objects" };

    // ------------------------------------------------------------ the lines of a view

    /// <summary>In a function stand references to group addresses. Whoever drags one means the address.</summary>
    private static object? Real(object? key) => key is GroupAddressRef r ? r.GroupAddress : key;

    private static object? KeyOf(object? line) => line switch { Row r => r.Of, ProjectNode n => n.Key, GroupLine g => g.Target, _ => null };

    private static object? LineAt(object? source, ItemsControl view)
    {
        for (var v = source as DependencyObject; v != null && v != view; v = v is Visual ? VisualTreeHelper.GetParent(v) : LogicalTreeHelper.GetParent(v))
            if (v is DataGridRow or TreeViewItem or ListBoxItem) return ((FrameworkElement)v).DataContext;
            // The bars and the small arrows have uses of their own.
            else if (v is ScrollBar or Thumb or ToggleButton { IsHitTestVisible: true }) return null;
        return null;
    }

    private static List<object?> Following(ItemsControl view, object line, List<object> chosen)
    {
        if (view is TreeView) return [KeyOf(line)];
        var all = view.Items.Cast<object>().ToList();
        var those = chosen.Count > 1 && chosen.Contains(line) ? all.Where(chosen.Contains) : all.Skip(all.IndexOf(line));
        return [.. those.Select(KeyOf)];
    }

    /// <summary>Chooses what is dragged. A list also chooses the lines that the mouse comes over before the dragging begins.</summary>
    private static void Choose(ItemsControl view, List<object> lines)
    {
        if (view is ListBox { SelectionMode: SelectionMode.Single } one) { one.SelectedItem = lines[0]; return; }
        var selected = view switch { MultiSelector m => m.SelectedItems, ListBox l => l.SelectedItems, _ => null };
        if (selected == null) return;
        foreach (var l in selected.Cast<object>().Except(lines).ToList()) selected.Remove(l);
        foreach (var l in lines) if (!selected.Contains(l)) selected.Add(l);
    }

    private static void OpenAfterAWhile(object? line)
    {
        if (line == null) { _over = default; return; }
        if (_over.Item != line) { _over = (line, Environment.TickCount64); return; }
        if (Environment.TickCount64 - _over.Since > OpensAfter && line is ProjectNode { IsExpanded: false, Children.Count: > 0 } node) node.IsExpanded = true;
    }

    // ------------------------------------------------------------ the text beside the mouse

    private static void Hint(string? text, UIElement view, Point at)
    {
        if (text == null) { if (_hint != null) _hint.IsOpen = false; return; }
        _hint ??= new()
        {
            Placement = PlacementMode.Relative, IsHitTestVisible = false,
            Child = new Relief { Ground = Palette.Popup, Rim = Palette.AccentOver, Padding = new(7, 3, 7, 3), Child = new TextBlock { MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis } },
        };
        ((TextBlock)((Relief)_hint.Child).Child).Text = text;
        // Not under the mouse, or it would be what the things are dropped on.
        (_hint.PlacementTarget, _hint.HorizontalOffset, _hint.VerticalOffset) = (view, at.X + 16, at.Y + 20);
        _hint.IsOpen = true;
    }

    /// <summary>What the text beside the mouse says now.</summary>
    internal static string? Said => _hint is { IsOpen: true } h ? ((TextBlock)((Relief)h.Child).Child).Text : null;
}
