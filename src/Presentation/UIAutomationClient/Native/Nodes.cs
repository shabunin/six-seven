#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Provider;
using MS.Internal.Automation;
using Portable.Windows;

namespace Portable.Automation;

/// <summary>
/// One element as those see it who ask: the screen (no window and no provider), a window with what it has at its top, or
/// something inside. Only the windows of this program are there.
/// </summary>
internal sealed class Node
{
    public static readonly Node Screen = new(null, 0);

    public readonly IRawElementProviderSimple? Provider;
    public readonly nint Handle;

    private Node(IRawElementProviderSimple? provider, nint window) => (Provider, Handle) = (provider, window);

    public static Node Of(IRawElementProviderSimple provider) => new(provider, (provider.HostRawElementProvider as HostProvider)?.Window ?? 0);
    public static Node? Of(nint window) => Window.Find(window) is { IsDestroyed: false } ? new(Bridge.Top(window), window) : null;
    private static Node? Of(IRawElementProviderFragment? f) => f == null ? null : Of((IRawElementProviderSimple)f);

    private bool IsScreen => Provider == null && Handle == 0;
    private Window? Its => Window.Find(Handle);
    private IRawElementProviderFragment? Fragment => Provider as IRawElementProviderFragment;

    // The tree. A window that belongs to another stands in it, as the lists of menus and boxes do.

    private static IEnumerable<Node> Windows(nint owner) =>
        Window.Standing.Where(w => w is { Parent: null, IsVisible: true, IsDestroyed: false, IsMessageOnly: false } && (Shown(w.Owner)?.Handle ?? 0) == owner).Select(w => Of(w.Handle)).OfType<Node>();
    private static Window? Shown(Window? w) { while (w is { IsVisible: false }) w = w.Owner; return w; }

    public Node? Parent()
    {
        if (IsScreen) return null;
        if (Handle == 0) return Of(Fragment?.Navigate(NavigateDirection.Parent));
        return Its == null ? null : Its.Parent is { } p ? Of(p.Handle) : Shown(Its.Owner) is { } o ? Of(o.Handle) : Screen;
    }

    public IEnumerable<Node> Children()
    {
        if (IsScreen || Handle != 0) foreach (var w in Windows(Handle)) yield return w;
        for (var c = Of(Fragment?.Navigate(NavigateDirection.FirstChild)); c != null; c = Of(c.Fragment?.Navigate(NavigateDirection.NextSibling))) yield return c;
    }

    // The tree as somebody wants to see it: what does not meet the condition is not there, and what is in it moves up.

    public IEnumerable<Node> Children(Condition view) => Children().SelectMany(c => c.Meets(view) ? [c] : c.Children(view));

    private Node? Parent(Condition view)
    {
        var p = Parent();
        while (p is { IsScreen: false } && !p.Meets(view)) p = p.Parent();
        return p;
    }

    public Node? Go(NavigateDirection direction, Condition view)
    {
        if (direction == NavigateDirection.Parent) return Parent(view);
        if (direction == NavigateDirection.FirstChild) return Children(view).FirstOrDefault();
        if (direction == NavigateDirection.LastChild) return Children(view).LastOrDefault();
        if (Parent(view) is not { } parent) return null;
        Node? before = null;
        var found = false;
        foreach (var c in parent.Children(view))
        {
            if (found) return c;
            if (c.Same(this)) { if (direction == NavigateDirection.PreviousSibling) return before; found = true; }
            before = c;
        }
        return null;
    }

    /// <summary>The element, or what is around it and can be seen.</summary>
    public Node? Nearest(Condition view)
    {
        var n = this;
        while (n is { IsScreen: false } && !n.Meets(view)) n = n.Parent();
        return n;
    }

    public IEnumerable<(Node Node, int Depth)> Below(Condition view, int depth) =>
        depth == 0 ? [] : Children(view).SelectMany(c => c.Below(view, depth - 1).Select(b => (b.Node, b.Depth + 1)).Prepend((c, 1)));

    public bool IsIn(Node other, TreeScope scope)
    {
        if ((scope & TreeScope.Element) != 0 && Same(other)) return true;
        if ((scope & (TreeScope.Children | TreeScope.Descendants)) == 0) return false;
        if ((scope & TreeScope.Descendants) != 0 && other.IsScreen) return true;
        for (var p = Parent(); p != null; p = p.Parent())
        {
            if (p.Same(other)) return true;
            if ((scope & TreeScope.Descendants) == 0) return false;
        }
        return false;
    }

    public bool Same(Node other) => ReferenceEquals(this, other) || Id.AsSpan().SequenceEqual(other.Id);

    private int[]? _id;
    public int[] Id => _id ??= IsScreen ? [UiaCoreApi.UiaHwndRuntimeIdBase, 0] : Handle != 0 ? [UiaCoreApi.UiaHwndRuntimeIdBase, (int)Handle] : Fragment?.GetRuntimeId() ?? [];

    // What it says about itself.

    private static readonly object NotSupported = AutomationElement.NotSupported;

    public object Property(int id)
    {
        if (id == AutomationElement.RuntimeIdProperty.Id) return Id;
        if (id == AutomationElement.ProcessIdProperty.Id) return Environment.ProcessId;
        if (id == AutomationElement.BoundingRectangleProperty.Id) { var r = Place; return new[] { r.Left, r.Top, Math.Max(0, r.Width), Math.Max(0, r.Height) }; }
        if (id == AutomationElement.ClickablePointProperty.Id && Provider?.GetPropertyValue(id) is not double[]) { var r = Place; return r.IsEmpty ? NotSupported : new[] { r.Left + r.Width / 2, r.Top + r.Height / 2 }; }
        if (id == AutomationElement.NativeWindowHandleProperty.Id) return (int)Handle;
        if (Available.TryGetValue(id, out var pattern)) return Pattern(pattern) != null;
        if (OfPatterns.TryGetValue(id, out var of)) return Pattern(of.Pattern) is { } p ? of.Get(p) ?? NotSupported : NotSupported;
        return Provider?.GetPropertyValue(id) ?? Own(id) ?? NotSupported;
    }

    private Rect Place
    {
        get
        {
            if (Fragment?.BoundingRectangle is { } r && (!r.IsEmpty || Its == null)) return r;
            var b = IsScreen ? Portable.Windows.Screen.Primary.Bounds : Its?.OnScreen ?? default;
            return new(b.Left, b.Top, b.Width, b.Height);
        }
    }

    /// <summary>What a window says for the one at its top, or if there is none.</summary>
    private object? Own(int id) =>
        IsScreen ? id == AutomationElement.NameProperty.Id ? "Desktop" : id == AutomationElement.ControlTypeProperty.Id ? ControlType.Pane.Id : id == AutomationElement.ClassNameProperty.Id ? "#32769" : id == AutomationElement.IsEnabledProperty.Id ? true : null
        : Its is not { } w ? null
        : id == AutomationElement.NameProperty.Id ? w.Text : id == AutomationElement.ControlTypeProperty.Id ? (w.IsChild ? ControlType.Pane : ControlType.Window).Id
        : id == AutomationElement.ClassNameProperty.Id ? w.Class.Name : id == AutomationElement.IsEnabledProperty.Id ? w.IsEnabled : id == AutomationElement.IsOffscreenProperty.Id ? !w.IsVisible : null;

    public object? Pattern(int id) => Provider?.GetPatternProvider(id) ?? Frame.Pattern(Its, id);

    public bool Meets(Condition c) => c switch
    {
        AndCondition a => a.GetConditions().All(Meets),
        OrCondition o => o.GetConditions().Any(Meets),
        NotCondition n => !Meets(n.Condition),
        PropertyCondition p => Meets(p),
        _ => ReferenceEquals(c, Condition.TrueCondition),
    };

    private bool Meets(PropertyCondition p)
    {
        var has = Property(p.Property.Id);
        if (ReferenceEquals(has, NotSupported) && !ReferenceEquals(p.Value, NotSupported) && Schema.GetPropertyInfo(p.Property, out var info)) has = info.DefaultValue is ControlType t ? t.Id : info.DefaultValue;
        if (has is IRawElementProviderSimple e) has = Of(e).Id;
        return (has, p.Value) switch
        {
            (string a, string b) => string.Equals(a, b, (p.Flags & PropertyConditionFlags.IgnoreCase) != 0 ? StringComparison.CurrentCultureIgnoreCase : StringComparison.Ordinal),
            (int[] a, int[] b) => a.AsSpan().SequenceEqual(b),
            (double[] a, double[] b) => a.AsSpan().SequenceEqual(b),
            (Enum a, _) when p.Value is Enum or int => Convert.ToInt32(a) == Convert.ToInt32(p.Value),
            var (a, b) => Equals(a, b),
        };
    }

    private static readonly Dictionary<int, int> Available = new()
    {
        [AutomationElement.IsInvokePatternAvailableProperty.Id] = InvokePattern.Pattern.Id, [AutomationElement.IsDockPatternAvailableProperty.Id] = DockPattern.Pattern.Id,
        [AutomationElement.IsExpandCollapsePatternAvailableProperty.Id] = ExpandCollapsePattern.Pattern.Id, [AutomationElement.IsGridItemPatternAvailableProperty.Id] = GridItemPattern.Pattern.Id,
        [AutomationElement.IsGridPatternAvailableProperty.Id] = GridPattern.Pattern.Id, [AutomationElement.IsMultipleViewPatternAvailableProperty.Id] = MultipleViewPattern.Pattern.Id,
        [AutomationElement.IsRangeValuePatternAvailableProperty.Id] = RangeValuePattern.Pattern.Id, [AutomationElement.IsScrollPatternAvailableProperty.Id] = ScrollPattern.Pattern.Id,
        [AutomationElement.IsVirtualizedItemPatternAvailableProperty.Id] = VirtualizedItemPattern.Pattern.Id, [AutomationElement.IsItemContainerPatternAvailableProperty.Id] = ItemContainerPattern.Pattern.Id,
        [AutomationElement.IsScrollItemPatternAvailableProperty.Id] = ScrollItemPattern.Pattern.Id, [AutomationElement.IsSelectionItemPatternAvailableProperty.Id] = SelectionItemPattern.Pattern.Id,
        [AutomationElement.IsSelectionPatternAvailableProperty.Id] = SelectionPattern.Pattern.Id, [AutomationElement.IsSynchronizedInputPatternAvailableProperty.Id] = SynchronizedInputPattern.Pattern.Id,
        [AutomationElement.IsTablePatternAvailableProperty.Id] = TablePattern.Pattern.Id, [AutomationElement.IsTableItemPatternAvailableProperty.Id] = TableItemPattern.Pattern.Id,
        [AutomationElement.IsTextPatternAvailableProperty.Id] = TextPattern.Pattern.Id, [AutomationElement.IsTogglePatternAvailableProperty.Id] = TogglePattern.Pattern.Id,
        [AutomationElement.IsTransformPatternAvailableProperty.Id] = TransformPattern.Pattern.Id, [AutomationElement.IsValuePatternAvailableProperty.Id] = ValuePattern.Pattern.Id,
        [AutomationElement.IsWindowPatternAvailableProperty.Id] = WindowPattern.Pattern.Id,
    };

    private static readonly Dictionary<int, (int Pattern, Func<object, object?> Get)> OfPatterns = Patterns();

    private static Dictionary<int, (int, Func<object, object?>)> Patterns()
    {
        var all = new Dictionary<int, (int, Func<object, object?>)>();
        void Add<T>(AutomationPattern pattern, params (AutomationProperty Property, Func<T, object?> Get)[] properties)
        {
            foreach (var p in properties) all[p.Property.Id] = (pattern.Id, o => o is T t ? p.Get(t) : null);
        }
        Add<IValueProvider>(ValuePattern.Pattern, (ValuePattern.ValueProperty, p => p.Value), (ValuePattern.IsReadOnlyProperty, p => p.IsReadOnly));
        Add<IRangeValueProvider>(RangeValuePattern.Pattern, (RangeValuePattern.ValueProperty, p => p.Value), (RangeValuePattern.IsReadOnlyProperty, p => p.IsReadOnly), (RangeValuePattern.MinimumProperty, p => p.Minimum),
            (RangeValuePattern.MaximumProperty, p => p.Maximum), (RangeValuePattern.LargeChangeProperty, p => p.LargeChange), (RangeValuePattern.SmallChangeProperty, p => p.SmallChange));
        Add<IScrollProvider>(ScrollPattern.Pattern, (ScrollPattern.HorizontalScrollPercentProperty, p => p.HorizontalScrollPercent), (ScrollPattern.HorizontalViewSizeProperty, p => p.HorizontalViewSize),
            (ScrollPattern.VerticalScrollPercentProperty, p => p.VerticalScrollPercent), (ScrollPattern.VerticalViewSizeProperty, p => p.VerticalViewSize),
            (ScrollPattern.HorizontallyScrollableProperty, p => p.HorizontallyScrollable), (ScrollPattern.VerticallyScrollableProperty, p => p.VerticallyScrollable));
        Add<ISelectionProvider>(SelectionPattern.Pattern, (SelectionPattern.SelectionProperty, p => p.GetSelection()), (SelectionPattern.CanSelectMultipleProperty, p => p.CanSelectMultiple), (SelectionPattern.IsSelectionRequiredProperty, p => p.IsSelectionRequired));
        Add<ISelectionItemProvider>(SelectionItemPattern.Pattern, (SelectionItemPattern.IsSelectedProperty, p => p.IsSelected), (SelectionItemPattern.SelectionContainerProperty, p => p.SelectionContainer));
        Add<IGridProvider>(GridPattern.Pattern, (GridPattern.RowCountProperty, p => p.RowCount), (GridPattern.ColumnCountProperty, p => p.ColumnCount));
        Add<IGridItemProvider>(GridItemPattern.Pattern, (GridItemPattern.RowProperty, p => p.Row), (GridItemPattern.ColumnProperty, p => p.Column), (GridItemPattern.RowSpanProperty, p => p.RowSpan),
            (GridItemPattern.ColumnSpanProperty, p => p.ColumnSpan), (GridItemPattern.ContainingGridProperty, p => p.ContainingGrid));
        Add<IDockProvider>(DockPattern.Pattern, (DockPattern.DockPositionProperty, p => p.DockPosition));
        Add<IExpandCollapseProvider>(ExpandCollapsePattern.Pattern, (ExpandCollapsePattern.ExpandCollapseStateProperty, p => p.ExpandCollapseState));
        Add<IMultipleViewProvider>(MultipleViewPattern.Pattern, (MultipleViewPattern.CurrentViewProperty, p => p.CurrentView), (MultipleViewPattern.SupportedViewsProperty, p => p.GetSupportedViews()));
        Add<IWindowProvider>(WindowPattern.Pattern, (WindowPattern.CanMaximizeProperty, p => p.Maximizable), (WindowPattern.CanMinimizeProperty, p => p.Minimizable), (WindowPattern.WindowVisualStateProperty, p => p.VisualState),
            (WindowPattern.WindowInteractionStateProperty, p => p.InteractionState), (WindowPattern.IsModalProperty, p => p.IsModal), (WindowPattern.IsTopmostProperty, p => p.IsTopmost));
        Add<ITableProvider>(TablePattern.Pattern, (TablePattern.RowHeadersProperty, p => p.GetRowHeaders()), (TablePattern.ColumnHeadersProperty, p => p.GetColumnHeaders()), (TablePattern.RowOrColumnMajorProperty, p => p.RowOrColumnMajor));
        Add<ITableItemProvider>(TableItemPattern.Pattern, (TableItemPattern.RowHeaderItemsProperty, p => p.GetRowHeaderItems()), (TableItemPattern.ColumnHeaderItemsProperty, p => p.GetColumnHeaderItems()));
        Add<IToggleProvider>(TogglePattern.Pattern, (TogglePattern.ToggleStateProperty, p => p.ToggleState));
        Add<ITransformProvider>(TransformPattern.Pattern, (TransformPattern.CanMoveProperty, p => p.CanMove), (TransformPattern.CanResizeProperty, p => p.CanResize), (TransformPattern.CanRotateProperty, p => p.CanRotate));
        return all;
    }

    // Where it is.

    public static Node? At(double x, double y)
    {
        if (Window.At((int)x, (int)y) is not { } w) return Screen;
        for (var at = w; at != null; at = at.Parent)
            if (Of(at.Handle) is { } n) return n.Provider is IRawElementProviderFragmentRoot root && Of(root.ElementProviderFromPoint(x, y)) is { } inside ? inside : n;
        return Screen;
    }

    public static Node? Focused()
    {
        foreach (var w in Window.Standing)
            if (w is { IsDestroyed: false, IsMessageOnly: false } && w == Window.Focused?.Root && Of(w.Handle) is { } n) return n.Provider is IRawElementProviderFragmentRoot root && Of(root.GetFocus()) is { } inside ? inside : n;
        return Screen;
    }

    public void Focus() { if (Fragment is { } f) f.SetFocus(); else Its?.Focus(); }
}

/// <summary>Who wants to hear of what.</summary>
internal sealed class Listener
{
    private readonly Node _at;
    private readonly int _event;
    private readonly int[]? _properties;
    private readonly TreeScope _scope;
    private readonly UiaCoreApi.UiaEventCallback _tell;
    private readonly UiaCoreApi.UiaCacheRequest _request;
    private IRawElementProviderAdviseEvents? _told;

    public Listener(Node at, int what, UiaCoreApi.UiaEventCallback tell, TreeScope scope, int[]? properties, UiaCoreApi.UiaCacheRequest request)
    {
        (_at, _event, _tell, _scope, _properties, _request) = (at, what, tell, scope, properties, request);
        Bridge.Listen(Hear);
        // One element is enough: WPF counts for the whole program who listens to what.
        _told = at.Provider as IRawElementProviderAdviseEvents ?? at.Children().Select(c => c.Provider).OfType<IRawElementProviderAdviseEvents>().FirstOrDefault();
        _told?.AdviseEventAdded(what, properties ?? []);
    }

    public void End()
    {
        Bridge.Forget(Hear);
        _told?.AdviseEventRemoved(_event, _properties ?? []);
        _told = null;
    }

    private void Hear(IRawElementProviderSimple from, AutomationEventArgs what)
    {
        if (what.EventId.Id != _event) return;
        if (what is AutomationPropertyChangedEventArgs p && _properties != null && !_properties.Contains(p.Property.Id)) return;
        var node = Node.Of(from);
        if (!node.IsIn(_at, _scope)) return;
        var (data, tree) = Cache.Of(node, _request);
        var args = GCHandle.Alloc(what);
        try { _tell(GCHandle.ToIntPtr(args), data, tree); }
        finally { args.Free(); }
    }
}

/// <summary>What is asked for at once: a row for each element, and how they stand in each other as brackets.</summary>
internal static class Cache
{
    public static (object?[,] Data, string Tree) Of(Node node, UiaCoreApi.UiaCacheRequest request)
    {
        var rows = new List<object?[]>();
        var tree = new System.Text.StringBuilder();
        Add(node, request, (request.TreeScope & TreeScope.Element) != 0, (request.TreeScope & (TreeScope.Children | TreeScope.Descendants)) != 0, rows, tree);
        return (Table(rows, request), tree.ToString());
    }

    public static object?[,] Table(List<object?[]> rows, UiaCoreApi.UiaCacheRequest request)
    {
        var data = new object?[rows.Count, 1 + request.Properties.Length + request.Patterns.Length];
        for (var r = 0; r < rows.Count; r++) for (var c = 0; c < rows[r].Length; c++) data[r, c] = rows[r][c];
        return data;
    }

    public static void Add(Node node, UiaCoreApi.UiaCacheRequest request, bool self, bool below, List<object?[]> rows, System.Text.StringBuilder tree)
    {
        tree.Append(self ? 'P' : '(');
        if (self)
            rows.Add([request.AutomationElementMode == AutomationElementMode.Full ? node : null, .. request.Properties.Select(p => node.Property(p.Id)), .. request.Patterns.Select(p => node.Pattern(p.Id))]);
        if (below)
            foreach (var c in node.Children(request._condition))
                Add(c, request, true, (request.TreeScope & TreeScope.Descendants) != 0, rows, tree);
        tree.Append(')');
    }
}
