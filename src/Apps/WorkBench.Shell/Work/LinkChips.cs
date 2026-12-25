using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

/// <summary>The column with the group addresses of an object: chips to look at and to work with, and a line of text to write in (F2).</summary>
internal sealed class LinksColumn : DataGridTextColumn
{
    protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem) => new LinkChips();

    /// <summary>The chips in the cell that has the keyboard.</summary>
    public static LinkChips? Focused => Keyboard.FocusedElement is DataGridCell { Column: LinksColumn, Content: LinkChips { Chips.Count: > 0 } chips } ? chips : null;
}

/// <summary>Somebody wants to see a group address.</summary>
internal sealed class VisitEventArgs(GroupAddress group) : RoutedEventArgs(LinkChips.VisitEvent)
{
    public GroupAddress Group => group;
}

/// <summary>
/// The group addresses of a group object side by side. Each can be unlinked for itself, and moved: the first one is the one that
/// the object sends to. What does not fit is behind a last chip, +3, that opens all of them as a list.
/// </summary>
internal sealed class LinkChips : Panel
{
    public static readonly RoutedEvent VisitEvent = EventManager.RegisterRoutedEvent("Visit", RoutingStrategy.Bubble, typeof(EventHandler<VisitEventArgs>), typeof(LinkChips));
    private static readonly DependencyProperty LinksProperty = DependencyProperty.Register("Links", typeof(IReadOnlyList<GroupAddress>), typeof(LinkChips), new PropertyMetadata(null, static (d, _) => ((LinkChips)d).Follow()));

    private const double Gap = 3;
    /// <summary>The chips in the order in which they are seen: another one while one of them is dragged.</summary>
    private readonly List<LinkChip> _chips = [];
    private readonly LinkChips? _short;
    private Border? _more;
    private Popup? _popup;
    private int _seen;
    private bool _isPressed, _isFilling;
    private IReadOnlyList<GroupAddress> _links = [];

    /// <param name="shortOne">For the list of all: the chips in the table that it was opened from.</param>
    public LinkChips(LinkChips? shortOne = null)
    {
        _short = shortOne;
        ClipToBounds = true;
        // Not the text of the cell: after somebody has written into it WPF tells the new text before the object has the links.
        SetBinding(LinksProperty, new Binding(nameof(GroupObjectRow.LinkedGroups)) { Mode = BindingMode.OneWay });
    }

    public bool IsList => _short != null;
    public IReadOnlyList<LinkChip> Chips => _chips;
    /// <summary>The list with all addresses, while it is open.</summary>
    public LinkChips? All { get; private set; }
    private GroupObjectRow? Row => DataContext as GroupObjectRow;

    /// <summary>All rows are told when something in the project has changed. Most of them still have the same links.</summary>
    private void Follow()
    {
        var now = (IReadOnlyList<GroupAddress>?)GetValue(LinksProperty) ?? [];
        if (!IsList && now.SequenceEqual(_chips.Exists(c => c.IsDragged) ? _links : _chips.Select(c => c.Group))) return;
        _links = now;
        Fill();
    }

    private void Fill()
    {
        // A chip that is taken away in the middle of a drag gives the mouse back, and wants the old order again.
        if (_isFilling) return;
        _isFilling = true;
        try { Build(); }
        finally { _isFilling = false; }
    }

    private void Build()
    {
        // The keyboard stays with the address where it was, or with the one that has its place now.
        var at = _chips.FindIndex(c => c.IsKeyboardFocusWithin);
        var kept = at < 0 ? null : _chips[at].Group;
        var hadKeys = at >= 0;
        Children.Clear();
        _chips.Clear();
        _more = null;
        for (var i = 0; i < _links.Count; i++) _chips.Add(new(this, _links[i], i == 0 && _links.Count > 1));
        foreach (var c in _chips) Children.Add(c);
        if (!IsList && _links.Count > 1) Children.Add(_more = MakeMore());
        if (!hadKeys) return;
        if (_chips.Count == 0) { if (_short != null) _short.CloseAll(); else Around<DataGridCell>(this)?.Focus(); return; }
        UpdateLayout();
        Pick(_chips.FindIndex(c => c.Group == kept) is >= 0 and var there ? there : Math.Min(at, _chips.Count - 1));
    }

    /// <summary>It has the ink of its row, so that it can be read when the row is chosen too.</summary>
    private Border MakeMore()
    {
        var more = new Border { Background = Brushes.Transparent, Padding = new(4, 0, 4, 1), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "Shows all of them", Child = new TextBlock { FontWeight = FontWeights.SemiBold } };
        more.SetResourceReference(Border.CornerRadiusProperty, Letters.Small);
        // What opens when the button goes down is closed again when it comes up. And one that comes up here after it has closed the list does not open it again.
        more.MouseLeftButtonDown += (_, e) => { (e.Handled, _isPressed) = (true, true); };
        more.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_isPressed) ShowAll(); _isPressed = false; };
        return more;
    }

    /// <summary>Opens all addresses with their names, one below the other.</summary>
    internal void ShowAll()
    {
        CloseAll();
        All = new(this) { DataContext = DataContext, Margin = new(4) };
        var popup = _popup = new Popup
        {
            PlacementTarget = this, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
            Child = new Relief
            {
                Ground = Palette.Popup, Rim = Palette.PopupEdge, BorderThickness = new(1), Padding = new(1), MinWidth = 160,
                Child = new ScrollViewer { MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = All }
            },
        };
        TextElement.SetFontFamily(popup.Child, TextElement.GetFontFamily(this));
        TextElement.SetFontSize(popup.Child, TextElement.GetFontSize(this));
        popup.Opened += (_, _) => All?.Pick(0);
        popup.Closed += (_, _) =>
        {
            // The keyboard comes back to the table.
            if (popup.Child.IsKeyboardFocusWithin || Keyboard.FocusedElement == null) Around<DataGridCell>(this)?.Focus();
            if (_popup == popup) (All, _popup) = (null, null);
        };
        popup.IsOpen = true;
    }

    internal void CloseAll() { if (_popup is { } p) p.IsOpen = false; }

    // ------------------------------------------------------------ places

    protected override Size MeasureOverride(Size room)
    {
        var endless = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (var c in _chips) c.Measure(endless);
        if (IsList) return new(_chips.Select(c => c.DesiredSize.Width).DefaultIfEmpty(0).Max(), _chips.Sum(c => c.DesiredSize.Height + Gap));
        var all = _chips.Sum(c => c.DesiredSize.Width + Gap);
        (_seen, var width) = (_chips.Count, all);
        if (_more != null)
        {
            var isShort = all - Gap > room.Width;
            ((TextBlock)_more.Child).Text = $"+{_chips.Count}";
            _more.Measure(endless);
            if (isShort)
            {
                (_seen, width) = (0, _more.DesiredSize.Width);
                while (_seen < _chips.Count && (_seen == 0 || width + _chips[_seen].DesiredSize.Width + Gap <= room.Width)) width += _chips[_seen++].DesiredSize.Width + Gap;
                ((TextBlock)_more.Child).Text = $"+{_chips.Count - _seen}";
                _more.Measure(endless);
            }
        }
        return new(Math.Min(width, room.Width), _chips.Select(c => c.DesiredSize.Height).DefaultIfEmpty(0).Max());
    }

    protected override Size ArrangeOverride(Size size)
    {
        var at = 0.0;
        for (var i = 0; i < _chips.Count; i++)
        {
            var want = _chips[i].DesiredSize;
            if (IsList) { _chips[i].Arrange(new(0, at, size.Width, want.Height)); at += want.Height + Gap; }
            else if (i < _seen) { _chips[i].Arrange(new(at, (size.Height - want.Height) / 2, want.Width, want.Height)); at += want.Width + Gap; }
            else _chips[i].Arrange(Away);
        }
        _more?.Arrange(_seen < _chips.Count ? new(at, 0, _more.DesiredSize.Width, size.Height) : Away);
        return size;
    }
    private static readonly Rect Away = new(-9999, 0, 10, 10);

    // ------------------------------------------------------------ what can be done

    /// <summary>Gives the keyboard to a chip.</summary>
    public bool Pick(int index) => index >= 0 && index < (IsList ? _chips.Count : _seen) && _chips[index].Focus();

    internal void Unlink(LinkChip chip) => Row?.Unlink(chip.Group);
    internal void Visit(LinkChip chip)
    {
        _short?.CloseAll();
        (_short ?? this).RaiseEvent(new VisitEventArgs(chip.Group));
    }
    internal int PlaceOf(LinkChip chip) => _chips.IndexOf(chip);

    /// <summary>Puts a chip to another place at once.</summary>
    internal void Move(LinkChip chip, int to)
    {
        if (to < 0 || to >= _chips.Count || to == PlaceOf(chip)) return;
        See(chip, to);
        Keep();
    }

    /// <summary>Shows a chip at another place, while it is dragged. Nothing is changed by that.</summary>
    private void See(LinkChip chip, int to)
    {
        _chips.Remove(chip);
        _chips.Insert(to, chip);
        for (var i = 0; i < _chips.Count; i++) _chips[i].IsSending = i == 0 && _chips.Count > 1;
        InvalidateMeasure();
        InvalidateArrange();
    }

    /// <summary>The chip changes places with its neighbour when the mouse has come over the middle of that one.</summary>
    internal void Drag(LinkChip chip, Point mouse)
    {
        var at = PlaceOf(chip);
        double Middle(LinkChip c) => c.TranslatePoint(IsList ? new(0, c.ActualHeight / 2) : new(c.ActualWidth / 2, 0), this) is var p && IsList ? p.Y : p.X;
        var now = IsList ? mouse.Y : mouse.X;
        var last = (IsList ? _chips.Count : _seen) - 1;
        if (at > 0 && now < Middle(_chips[at - 1])) See(chip, at - 1);
        else if (at < last && now > Middle(_chips[at + 1])) See(chip, at + 1);
        else return;
        UpdateLayout();
    }

    /// <summary>From a chip back to the cell.</summary>
    internal void Leave() { if (_short != null) _short.CloseAll(); else Around<DataGridCell>(this)?.Focus(); }

    /// <summary>The order that is seen is meant.</summary>
    internal void Keep() => Row?.Arrange([.. _chips.Select(c => c.Group)]);
    /// <summary>The order that is seen was not meant.</summary>
    internal void Forget() => Fill();

    internal static T? Around<T>(object? what) where T : DependencyObject
    {
        var d = what as DependencyObject;
        while (d is not (null or T)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}

/// <summary>One group address of a group object.</summary>
internal sealed class LinkChip : Chip
{
    /// <summary>The room at the end of a chip for the cross.</summary>
    private const double Cross = 14;

    private readonly LinkChips _all;
    private bool _isSending, _onCross;
    private Point? _from;

    public LinkChip(LinkChips all, GroupAddress group, bool isSending)
    {
        (_all, Group, _isSending) = (all, group, isSending);
        Focusable = true;
        FocusVisualStyle = null;
        Padding = new(5, 0, Cross, 1);
        Child = new TextBlock { Text = all.IsList ? $"{group.AddressString}  {group.Name}" : group.AddressString };
        ToolTip = "";
        AutomationProperties.SetName(this, $"Group address {group.AddressString}");
        Look();
    }

    public GroupAddress Group { get; }
    /// <summary>It is the first of several: the object sends to it, and only listens to the others.</summary>
    public bool IsSending { get => _isSending; set { _isSending = value; Look(); } }

    /// <summary>It is in the hand now, and may stand at another place than the project has it.</summary>
    public bool IsDragged { get; private set; }

    private void Look()
    {
        (IsOn, IsFirst) = (IsKeyboardFocused || IsDragged, _isSending);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext d)
    {
        base.OnRender(d);
        if (!IsMouseOver && !IsKeyboardFocused) return;
        var (x, y) = (ActualWidth - Cross / 2 - 0.5, ActualHeight / 2);
        // The chip has a ground of its own, also in a row that is marked strongly.
        var pen = new Pen(Named.Brush(this, Palette.OnChip), _onCross ? 1.6 : 0.9);
        d.DrawLine(pen, new(x - 2.5, y - 2.5), new(x + 2.5, y + 2.5));
        d.DrawLine(pen, new(x - 2.5, y + 2.5), new(x + 2.5, y - 2.5));
    }

    protected override void OnToolTipOpening(ToolTipEventArgs e)
    {
        var type = Tables.NameOf(Group.DatapointTypeObject);
        ToolTip = _onCross ? $"Unlink {Group.AddressString}" : string.Join('\n', new[]
        {
            $"{Group.AddressString}  {Group.Name}", type, _isSending ? "The object sends to this address." : "",
            _all.Chips.Count > 1 ? $"Drag it to another place. The first one is the one that the object sends to." : "",
        }.Where(t => t.Length > 0));
        base.OnToolTipOpening(e);
    }

    // ------------------------------------------------------------ the mouse

    private bool IsOnCross(Point p) => p.X >= ActualWidth - Cross && p.X <= ActualWidth && p.Y >= 0 && p.Y <= ActualHeight;

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Look(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _onCross = false; Look(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        // With the mouse held here the table chooses the row, but does not begin to write in it or to drag it.
        Focus();
        CaptureMouse();
        _from = e.GetPosition(_all);
        _onCross = IsOnCross(e.GetPosition(this));
        e.Handled = true;
        if (e.ClickCount != 2 || _onCross) return;
        _from = null;
        ReleaseMouseCapture();
        _all.Visit(this);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured && _from is { } from)
        {
            var now = e.GetPosition(_all);
            if (!IsDragged && (_onCross || _all.Chips.Count < 2 || (now - from).Length < 5)) return;
            if (!IsDragged) { (IsDragged, Cursor) = (true, _all.IsList ? Cursors.SizeNS : Cursors.SizeWE); Look(); }
            _all.Drag(this, now);
            return;
        }
        var on = IsOnCross(e.GetPosition(this));
        if (on == _onCross) return;
        _onCross = on;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_from == null) return;
        e.Handled = true;
        var (wasDragged, unlink) = (IsDragged, _onCross && IsOnCross(e.GetPosition(this)));
        (_from, IsDragged) = (null, false);
        ReleaseMouseCapture();
        ClearValue(CursorProperty);
        Look();
        if (wasDragged) _all.Keep(); else if (unlink) _all.Unlink(this);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // Something else took the mouse in the middle of it.
        if (IsDragged) GiveUp();
        _from = null;
    }

    private void GiveUp()
    {
        (_from, IsDragged) = (null, false);
        ReleaseMouseCapture();
        ClearValue(CursorProperty);
        _all.Forget();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) { base.OnMouseRightButtonDown(e); Focus(); }

    protected override void OnContextMenuOpening(ContextMenuEventArgs e)
    {
        e.Handled = true;
        var (at, last) = (_all.PlaceOf(this), _all.Chips.Count - 1);
        var menu = new ContextMenu { PlacementTarget = this, Placement = e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint };
        void Add(string header, string keys, bool isPossible, Action work)
        {
            var item = new MenuItem { Header = header, InputGestureText = keys, IsEnabled = isPossible };
            item.Click += (_, _) => work();
            menu.Items.Add(item);
        }
        Add($"_Unlink {Group.AddressString}", "Del", true, () => _all.Unlink(this));
        menu.Items.Add(new Separator());
        Add("_Send to this one", "", at > 0, () => _all.Move(this, 0));
        Add(_all.IsList ? "Move u_p" : "Move _left", _all.IsList ? "Ctrl+Up" : "Ctrl+Left", at > 0, () => _all.Move(this, at - 1));
        Add(_all.IsList ? "Move _down" : "Move _right", _all.IsList ? "Ctrl+Down" : "Ctrl+Right", at < last, () => _all.Move(this, at + 1));
        menu.Items.Add(new Separator());
        Add($"_Go to {Group.AddressString}", "Enter", true, () => _all.Visit(this));
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------ the keyboard

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); Look(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); Look(); }

    protected override void OnKeyDown(KeyEventArgs e) => Take(e);

    /// <summary>What a key does with this address. The window asks before it takes the key for the whole row.</summary>
    internal bool Take(KeyEventArgs e)
    {
        var (back, on) = _all.IsList ? (Key.Up, Key.Down) : (Key.Left, Key.Right);
        var at = _all.PlaceOf(this);
        var isControl = Keyboard.Modifiers == ModifierKeys.Control;
        if (Keyboard.Modifiers != ModifierKeys.None && !isControl) return false;
        if (IsDragged && e.Key == Key.Escape) GiveUp();
        else if (isControl && e.Key == back) _all.Move(this, at - 1);
        else if (isControl && e.Key == on) _all.Move(this, at + 1);
        else if (isControl) return false;
        else if (e.Key is Key.Delete or Key.Back) _all.Unlink(this);
        else if (e.Key == Key.Enter) _all.Visit(this);
        else if (e.Key == back && _all.Pick(at - 1) || e.Key == on && _all.Pick(at + 1)) { }
        else if (e.Key == Key.Escape) _all.Leave();
        else return false;
        return e.Handled = true;
    }
}
