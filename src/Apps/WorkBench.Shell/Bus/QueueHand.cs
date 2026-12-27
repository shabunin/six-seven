using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WorkBench.Extended;

namespace SixSeven.Host;

/// <summary>
/// The user puts what waits for a device into another order: with the mouse, with the keys or with a menu. What is seen is the queue
/// itself at any moment, for the next one may begin while somebody holds it.
/// </summary>
internal sealed class QueueHand
{
    /// <summary>How near to the edge of the list the mouse makes it scroll.</summary>
    private const double Edge = 20;

    private readonly FrameworkElement _view;
    private readonly ItemsControl _list;
    private readonly Func<JobList?> _jobs;
    private readonly DispatcherTimer _scroll = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(80) };

    private Point _from;
    private JobLine? _pressed;
    private List<JobLine> _held = [];
    /// <summary>The order that was there before something was dragged. Null when nothing is.</summary>
    private IReadOnlyList<JobLine>? _before;

    /// <param name="view">What is around the list. It has the mouse during a drag, for a row that goes to another place is made anew.</param>
    /// <param name="list">Cards, or a list in which several rows can be chosen.</param>
    public QueueHand(FrameworkElement view, ItemsControl list, Func<JobList?> jobs)
    {
        (_view, _list, _jobs) = (view, list, jobs);
        _scroll.Tick += (_, _) => Scroll();
        view.PreviewMouseLeftButtonDown += Press;
        view.PreviewMouseMove += Move;
        view.PreviewMouseLeftButtonUp += (_, e) => { e.Handled |= _before != null; LetGo(); };
        // Something else took the mouse in the middle of it.
        view.LostMouseCapture += (_, _) => { if (_before != null && !view.IsMouseCaptured) GiveUp(); };
        view.PreviewKeyDown += TakeKey;
        view.ContextMenuOpening += ShowMenu;
    }

    /// <summary>Shows what has come out of one.</summary>
    public Action<JobLine>? Open { get; init; }

    // ------------------------------------------------------------ the lines

    private IReadOnlyList<JobLine> Waiting => _jobs()?.Waiting ?? [];

    /// <summary>What the keys and the menu are about: the rows that are chosen, or the card with the keyboard.</summary>
    private IReadOnlyList<JobLine> Chosen => _list is ListBox rows ? [.. rows.SelectedItems.OfType<JobLine>()] : LineOf(Keyboard.FocusedElement) is { } one ? [one] : [];

    private JobLine? LineOf(object? what) =>
        what is DependencyObject d && ItemsControl.ContainerFromElement(_list, d) is { } row ? _list.ItemContainerGenerator.ItemFromContainer(row) as JobLine : null;

    /// <summary>The row or card of a line. Null when it is so far away that there is none.</summary>
    private FrameworkElement? RowOf(JobLine line) => _list.ItemContainerGenerator.ContainerFromItem(line) as FrameworkElement;

    /// <summary>Chooses lines and gives the keyboard to one of them, wherever that is now.</summary>
    private void Choose(IReadOnlyList<JobLine> lines, JobLine to)
    {
        if (_list is ListBox rows)
        {
            if (!rows.SelectedItems.OfType<JobLine>().ToHashSet().SetEquals(lines))
            {
                rows.SelectedItems.Clear();
                foreach (var l in lines) rows.SelectedItems.Add(l);
            }
            rows.ScrollIntoView(to);
        }
        _view.UpdateLayout();
        if (RowOf(to) is not { } row) return;
        var seat = row.Focusable ? row : VisualTreeHelper.GetChildrenCount(row) > 0 ? VisualTreeHelper.GetChild(row, 0) as FrameworkElement : null;
        seat?.Focus();
        seat?.BringIntoView();
    }

    // ------------------------------------------------------------ the order

    /// <summary>What can be done with some of those that wait.</summary>
    private static List<JobLine> First(IReadOnlyList<JobLine> all, ICollection<JobLine> some) => [.. all.Where(some.Contains), .. all.Where(l => !some.Contains(l))];
    private static List<JobLine> Last(IReadOnlyList<JobLine> all, ICollection<JobLine> some) => [.. all.Where(l => !some.Contains(l)), .. all.Where(some.Contains)];
    private static List<JobLine> Up(IReadOnlyList<JobLine> all, ICollection<JobLine> some) => Step(all, some);
    private static List<JobLine> Down(IReadOnlyList<JobLine> all, ICollection<JobLine> some) { var order = Step(all.Reverse(), some); order.Reverse(); return order; }

    /// <summary>Each goes one place to the front. The first one stays there, and the others may come up to it.</summary>
    private static List<JobLine> Step(IEnumerable<JobLine> all, ICollection<JobLine> some)
    {
        var order = all.ToList();
        for (var i = 1; i < order.Count; i++) if (some.Contains(order[i]) && !some.Contains(order[i - 1])) (order[i - 1], order[i]) = (order[i], order[i - 1]);
        return order;
    }

    private delegate List<JobLine> Order(IReadOnlyList<JobLine> all, ICollection<JobLine> some);

    private bool Can(Order order, IReadOnlyList<JobLine> some) => Waiting is { Count: > 1 } all && !order(all, [.. some]).SequenceEqual(all);

    private void Put(Order order, IReadOnlyList<JobLine> some)
    {
        // The keyboard goes with the one that has it, also when several are moved.
        var to = LineOf(Keyboard.FocusedElement) is { } at && some.Contains(at) ? at : some.FirstOrDefault(l => l.IsWaiting);
        if (to == null) return;
        Arrange(order(Waiting, [.. some]));
        Choose(some, to);
    }

    private void Arrange(IReadOnlyList<JobLine> order)
    {
        if (!order.SequenceEqual(Waiting)) _jobs()?.Arrange?.Invoke(order);
    }

    // The last one first, or the next would begin in between.
    private void Cancel(IReadOnlyList<JobLine> some) { if (_jobs() is { } jobs) foreach (var l in jobs.Lines.Where(l => !l.IsOver && some.Contains(l)).Reverse().ToList()) jobs.Stop?.Invoke(l); }

    // ------------------------------------------------------------ the mouse

    private void Press(object sender, MouseButtonEventArgs e)
    {
        LetGo();
        if (LineOf(e.OriginalSource) is not { } line || IsForItself(e.OriginalSource)) return;
        // A card is no control, so nothing else gives it the keyboard.
        if (_list is not ListBox) Choose([line], line);
        if (!line.IsWaiting) return;
        // Pressing on one of several chosen rows leaves only that one chosen, so they are kept for the dragging.
        var held = Keyboard.Modifiers == ModifierKeys.None && Chosen is { Count: > 1 } some && some.Contains(line) ? some : [line];
        (_from, _pressed, _held) = (e.GetPosition(_view), line, [.. held]);
    }

    /// <summary>A button or something else on a card that does something of its own.</summary>
    private bool IsForItself(object what) => TableGrid.Around<ButtonBase>(what) is { } button && _list.IsAncestorOf(button);

    private void Move(object sender, MouseEventArgs e)
    {
        if (_pressed is not { } line) return;
        if (e.LeftButton != MouseButtonState.Pressed) { LetGo(); return; }
        if (_before == null)
        {
            if ((e.GetPosition(_view) - _from).Length < 5) return;
            var waiting = Waiting;
            _held.RemoveAll(l => !waiting.Contains(l));
            if (_held.Count == 0 || _held.Count == waiting.Count || !_view.CaptureMouse()) { LetGo(); return; }
            _before = waiting;
            foreach (var l in _held) l.IsHeld = true;
            Choose([.. _held], line);
            _view.Cursor = Cursors.SizeNS;
            _scroll.Start();
        }
        e.Handled = true;
        Follow();
    }

    /// <summary>What is held goes to where the mouse is: behind all those whose middle is above it.</summary>
    private void Follow()
    {
        var y = Mouse.GetPosition(_view).Y;
        var (held, others) = (Waiting.Where(_held.Contains).ToList(), Waiting.Where(l => !_held.Contains(l)).ToList());
        // It has begun in the meantime.
        if (held.Count == 0) { LetGo(); return; }
        // Those that are far away have no row, and the mouse is not there.
        var to = -1;
        for (var i = 0; i < others.Count; i++)
        {
            if (RowOf(others[i]) is not { } row) continue;
            var isBelow = row.TranslatePoint(new(0, row.ActualHeight / 2), _view).Y > y;
            to = isBelow ? i : i + 1;
            if (isBelow) break;
        }
        if (to < 0) return;
        Arrange([.. others.Take(to), .. held, .. others.Skip(to)]);
        _view.UpdateLayout();
    }

    private void Scroll()
    {
        if (Viewer() is not { } v) return;
        var y = Mouse.GetPosition(v).Y;
        if (y < Edge) v.LineUp(); else if (y > v.ActualHeight - Edge) v.LineDown(); else return;
        _view.UpdateLayout();
        Follow();
    }

    private ScrollViewer? Viewer()
    {
        for (DependencyObject? d = _list; d != null; d = VisualTreeHelper.GetChildrenCount(d) > 0 ? VisualTreeHelper.GetChild(d, 0) : null) if (d is ScrollViewer inside) return inside;
        return TableGrid.Around<ScrollViewer>(_list);
    }

    /// <summary>The order that is seen is meant.</summary>
    private void LetGo()
    {
        var isDragged = _before != null;
        foreach (var l in _held) l.IsHeld = false;
        (_pressed, _before, _held) = (null, null, []);
        if (!isDragged) return;
        _scroll.Stop();
        _view.ClearValue(FrameworkElement.CursorProperty);
        _view.ReleaseMouseCapture();
    }

    /// <summary>It was not meant. All that still waits goes back to its place.</summary>
    private void GiveUp()
    {
        var (before, held, line) = (_before, _held, _pressed);
        LetGo();
        if (before == null) return;
        Arrange([.. before.Where(l => l.IsWaiting), .. Waiting.Except(before)]);
        if (line != null) Choose(held, line);
    }

    // ------------------------------------------------------------ the keys and the menu

    private void TakeKey(object sender, KeyEventArgs e)
    {
        var some = _list.IsKeyboardFocusWithin ? Chosen : [];
        if (_before != null) { if (e.Key != Key.Escape) return; GiveUp(); }
        else if (some.Count == 0) return;
        else if ((e.Key, Keyboard.Modifiers) == (Key.Up, ModifierKeys.Control)) Put(Up, some);
        else if ((e.Key, Keyboard.Modifiers) == (Key.Down, ModifierKeys.Control)) Put(Down, some);
        // What goes on now is not ended by a key alone.
        else if ((e.Key, Keyboard.Modifiers) == (Key.Delete, ModifierKeys.None) && some.Any(l => l.IsWaiting)) { var next = Next(some); Cancel([.. some.Where(l => l.IsWaiting)]); if (next != null) Choose([next], next); }
        else if (_list is not ListBox && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Up or Key.Down && Beside(some[0], e.Key == Key.Up ? -1 : 1) is { } beside) Choose([beside], beside);
        else return;
        e.Handled = true;
    }

    /// <summary>The line that has the place of these when they are gone.</summary>
    private JobLine? Next(IReadOnlyList<JobLine> some)
    {
        var all = _list.Items.OfType<JobLine>().ToList();
        var last = some.Max(all.IndexOf);
        return all.Skip(last + 1).FirstOrDefault() ?? all.Take(last).LastOrDefault(l => !some.Contains(l));
    }

    private JobLine? Beside(JobLine line, int by) => _list.Items.IndexOf(line) + by is var at && at >= 0 && at < _list.Items.Count ? _list.Items[at] as JobLine : null;

    private void ShowMenu(object sender, ContextMenuEventArgs e)
    {
        if (LineOf(e.OriginalSource) is not { } line) return;
        if (_list is not ListBox) Choose([line], line);
        var some = Chosen.Contains(line) ? Chosen : [line];
        var menu = new ContextMenu { PlacementTarget = RowOf(line), Placement = e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint };
        void Add(string header, string keys, bool isPossible, Action work)
        {
            var item = new MenuItem { Header = header, InputGestureText = keys, IsEnabled = isPossible };
            item.Click += (_, _) => work();
            menu.Items.Add(item);
        }
        if (some.Any(l => !l.IsOver))
        {
            foreach (var (header, keys, order) in new (string, string, Order)[] { ("Move to _Top", "", First), ("Move _Up", "Ctrl+Up", Up), ("Move _Down", "Ctrl+Down", Down), ("Move to _Bottom", "", Last) })
                Add(header, keys, Can(order, some), () => Put(order, some));
            menu.Items.Add(new Separator());
            Add("_Cancel", some.Any(l => l.IsWaiting) ? "Del" : "", true, () => Cancel(some));
        }
        else if (some is [{ HasResult: true }]) Add("_Open Result", "", true, () => Open?.Invoke(line));
        else return;
        e.Handled = true;
        menu.IsOpen = true;
    }
}
