using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SixSeven.Host;

// A panel is held by its heading. It goes where it is let go: to a side of another panel or onto it, to a tab in the header, or out of
// the window. When it is held over a tab for a moment, the view of that opens, so the panel can have an exact place there too. A panel
// in a window of its own takes the window along. That one can be put anywhere, so it goes into the main window only by a mark there.
public sealed partial class ProjectView
{
    /// <param name="IsAimed">It would go there now. Else only the marks are seen that it can be put on.</param>
    private sealed record DropZone(FrameworkElement Target, Dock? Edge, Rect Bounds, bool IsAimed = true);

    /// <summary>Where a panel goes when it is let go.</summary>
    /// <param name="View">The project in the window under the mouse. Null: there is none, and the panel gets a window at that place.</param>
    /// <param name="Tab">The view whose tab is under the mouse.</param>
    /// <param name="Zone">The place in the view that is seen.</param>
    private sealed record Goal(ProjectView? View, WorkPage? Tab = null, DropZone? Zone = null)
    {
        /// <summary>The mouse is on the free part of the header, and the panel gets a view of its own.</summary>
        internal bool IsNew => View != null && Tab == null && Zone == null;
        /// <summary>It gets a window where it is, or keeps the one that it has.</summary>
        internal bool IsFree => View == null || Zone is { IsAimed: false };
    }

    private sealed class Held(WorkPanel panel, Window by, Point start, WorkPage from)
    {
        internal WorkPanel Panel => panel;
        /// <summary>The window that has the mouse meanwhile. The heading cannot have it: its view may make room for another one.</summary>
        internal Window By => by;
        /// <summary>Where the mouse was pressed on the screen.</summary>
        internal Point Start { get; } = start;
        /// <summary>The view that the panel was taken from.</summary>
        internal WorkPage From => from;
        internal bool IsMain => panel == from.Main;
        /// <summary>The window of the panel, which goes with the mouse. Null: it stands in the main window, and its name is seen at the mouse.</summary>
        internal PanelWindow? Own { get; } = by is PanelWindow own && !Portable.Windows.Cells.On ? own : null;
        /// <summary>From the corner of that window to the mouse.</summary>
        internal Vector Grip { get; set; }
        /// <summary>Where that window was, for Esc.</summary>
        internal (Point Corner, bool IsWhole) Was { get; set; }
        internal bool IsMoving { get; set; }
        /// <summary>The button is up already.</summary>
        internal bool IsUp { get; set; }
        /// <summary>Where the mouse is on the screen.</summary>
        internal Point At { get; set; }
        internal Goal? Goal { get; set; }
        internal Popup? Picture { get; set; }
        internal DispatcherTimer Wait { get; } = new() { Interval = TimeSpan.FromMilliseconds(500) };
        /// <summary>The view under the mouse opens just now, and the panel is still held.</summary>
        internal bool IsOpening { get; set; }
    }

    private Held? _dragging;
    private DropZone? _zone;
    /// <summary>The panel was moved with the last press. The next one at the same place in it begins anew, and is no double click.</summary>
    private bool _wasMoved;

    // ------------------------------------------------------------ the hand

    /// <summary>
    /// Where the mouse is on the screen. A window that goes with it is no measure for it: what an event says was right for the place
    /// that the window had.
    /// </summary>
    private static Point Hand { get { var (x, y) = Portable.Windows.Mouse.Position; return new(x, y); } }

    /// <summary>A panel can be held by the free part of its heading. A click goes to the panel, and two clicks give it a window or take it back.</summary>
    /// <param name="of">The panel that the grip belongs to now. That of the project is another one in each view.</param>
    private void EnableDockDrag(Func<WorkPanel> of, FrameworkElement grip)
    {
        grip.Cursor = Cursors.SizeAll;
        grip.ToolTip = "Drag it to another place, to a tab in the header or out of the window. Double-click to float or dock.";
        grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2 && !_wasMoved) FloatOrDock(of());
            else if (Take(of(), grip, e) is { } d) d.By.CaptureMouse();
        };
        HasMenu(grip, of);
    }

    /// <summary>A button of the heading moves the panel too. Pressed without a move it stays a button.</summary>
    private void DragBy(ButtonBase button, Func<WorkPanel> of)
    {
        button.PreviewMouseLeftButtonDown += (_, e) => Take(of(), button, e);
        HasMenu(button, of);
    }

    private void HasMenu(FrameworkElement heading, Func<WorkPanel> of) => heading.MouseRightButtonUp += (_, e) =>
    {
        e.Handled = true;
        ShowPanelHeaderMenu(heading, of(), true);
    };

    private Held? Take(WorkPanel panel, UIElement place, MouseButtonEventArgs e)
    {
        EndDockDrag();
        _wasMoved = false;
        if (_model == null || Window.GetWindow(place) is not { } by) return null;
        var own = by as PanelWindow;
        var corner = own?.Corner ?? default;
        var d = _dragging = new(panel, by, Hand, _work[_workIndex]) { Was = (corner, own?.IsWhole == true), Grip = Hand - corner };
        d.Wait.Tick += (_, _) => OpenUnder(d);
        by.PreviewMouseMove += Drag;
        by.PreviewMouseLeftButtonUp += LetGo;
        by.LostMouseCapture += Lose;
        return d;
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        if (_dragging is not { } d) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            // A window that has gone with the mouse hears of a move once more, just before it hears that the button is up.
            if (!d.IsMoving || d.IsUp) EndDockDrag(true);
            d.IsUp = true;
            return;
        }
        d.At = Hand;
        if (!d.IsMoving)
        {
            if ((d.By.PointFromScreen(d.At) - d.By.PointFromScreen(d.Start)).Length < 6) return;
            d.IsMoving = _wasMoved = true;
            // A button loses the mouse with this, so it is not pressed in the end.
            if (!d.By.CaptureMouse()) EndDockDrag();
            // Whoever takes the mouse hears at once that it moves.
            if (_dragging != d) return;
            if (d.Own is { IsWhole: true } whole)
            {
                // It gets its size again, and the mouse stays at the same part of the heading.
                var part = d.Grip.X / Math.Max(1, whole.Extent.X);
                whole.WindowState = WindowState.Normal;
                (d.Was, d.Grip) = ((whole.Corner, true), new(part * whole.Extent.X, d.Grip.Y));
            }
        }
        e.Handled = true;
        if (d.Goal?.View?.Frame is { } frame && d.Goal.Zone == null) frame.Current.ScrollNear(frame.PointFromScreen(d.At));
        Carry(d);
        Show(d, GoalAt(d));
        ShowPicture(d, e.GetPosition(d.By));
    }

    /// <summary>
    /// Takes the window of the panel along. It never covers the tabs that the mouse is on, for the panel can go there: the header holds
    /// it up like the edge of a table.
    /// </summary>
    private void Carry(Held d)
    {
        if (d.Own == null) return;
        var to = d.At - d.Grip;
        if ((Frame.BarAt(d.At) ?? Frame.BarAt(to with { X = d.At.X })) is { } main && In(main) != null && d.At.Y >= main.PointToScreen(default).Y)
        {
            var bar = main.Current.TabBar;
            to.Y = Math.Max(to.Y, bar.PointToScreen(new(0, bar.ActualHeight)).Y);
        }
        d.Own.Corner = to;
    }

    private void LetGo(object sender, MouseButtonEventArgs e)
    {
        if (_dragging is not { } d) return;
        if (!d.IsMoving)
        {
            // Without a move it was a click, and that on a button is for the button.
            var isHeading = d.By.IsMouseCaptured;
            EndDockDrag();
            if (!isHeading) return;
            e.Handled = true;
            FocusPanel(d.Panel);
            return;
        }
        e.Handled = true;
        d.At = Hand;
        Carry(d);
        var goal = GoalAt(d);
        Release(d);
        if (goal == null || !Put(d, goal)) GoBack(d);
    }

    private void Lose(object sender, MouseEventArgs e)
    {
        if (_dragging is { IsOpening: false } d && e.OriginalSource == d.By) EndDockDrag(true);
    }

    /// <summary>The panel is not held any more, and stays where it was.</summary>
    /// <param name="goesBack">Its view is shown again, when another one was opened meanwhile.</param>
    private void EndDockDrag(bool goesBack = false)
    {
        if (_dragging is not { } d) return;
        Release(d);
        if (goesBack) GoBack(d);
        else if (!d.From.IsCurrent) d.Panel.Floating?.Hide();
    }

    private void Release(Held d)
    {
        _dragging = null;
        Show(d, null);
        if (d.Picture != null) d.Picture.IsOpen = false;
        if (d.IsMoving) Mouse.OverrideCursor = null;
        d.By.PreviewMouseMove -= Drag;
        d.By.PreviewMouseLeftButtonUp -= LetGo;
        d.By.LostMouseCapture -= Lose;
        if (d.By.IsMouseCaptured) d.By.ReleaseMouseCapture();
    }

    private void GoBack(Held d)
    {
        if (d is { IsMoving: true, Own: { IsVisible: true } own })
        {
            own.Corner = d.Was.Corner;
            if (d.Was.IsWhole) own.WindowState = WindowState.Maximized;
        }
        if (!d.From.IsCurrent) SwitchWorkTab(_work.IndexOf(d.From));
    }

    // ------------------------------------------------------------ where it goes

    /// <summary>Where a panel would go from the place where the mouse is. Null: it would stay where it was.</summary>
    private Goal? GoalAt(Held d)
    {
        // A window can be left anywhere.
        var none = d.Own == null ? null : new Goal(null);
        // An app runs in its own window of the program, and every window has a panel of the project.
        bool CanGo(ProjectView view) => view == this || !d.IsMain && !d.Panel.IsOfApp;
        // Tabs that lie under the window of another panel are not seen.
        if (!AllPanels.Any(p => p.Floating is { } w && w != d.By && IsOn(w, d.At)) && Frame.BarAt(d.At) is { } bar)
        {
            if (In(bar) is not { } view || !CanGo(view)) return none;
            var tab = bar.Current.TabAt(bar.PointFromScreen(d.At));
            if (tab == null) return new(view);
            // It is there already, or the tab is that of another project.
            return tab.View != view || tab == d.From && tab.IsCurrent && d.Panel.Floating == null ? none : new(view, tab);
        }
        var under = Frame.Desk.Windows.Find(w => w.Current != null && IsOn(w, d.At))?.Current;
        if (under == null || !_together.Views.Contains(under)) return new(null);
        return CanGo(under) && under.ZoneAt(d.Panel, under.DockRoot.PointFromScreen(d.At), d.Own != null) is { } zone ? new(under, Zone: zone) : none;
    }

    private static bool IsOn(Window w, Point screen) => w.IsVisible && w.WindowState != WindowState.Minimized && new Rect(w.RenderSize).Contains(w.PointFromScreen(screen));

    /// <summary>Shows where the panel would go.</summary>
    private void Show(Held d, Goal? goal)
    {
        var was = d.Goal;
        if (d.IsMoving) Mouse.OverrideCursor = goal == null ? Cursors.No : Cursors.SizeAll;
        if (goal == was) return;
        d.Goal = goal;
        if (was?.View is { } old)
        {
            if (old != goal?.View) old.ShowDockHint(null);
            if (was.Tab != null) old.Frame.Current.Aim(null);
            if (was.IsNew) old.Frame.Current.ShowGuest(null);
        }
        if (goal?.View is { } now)
        {
            now.ShowDockHint(goal.Zone, d.Own != null);
            if (goal.Tab != null) now.Frame.Current.Aim(goal.Tab);
            if (goal.IsNew) now.Frame.Current.ShowGuest(d.Panel.Title, Looks.Grow(146), now.Frame.Strip.FindLastIndex(p => p.View == now) + 1);
        }
        d.Wait.Stop();
        // The panel of the project is in every view, so there is nothing to look for a place for.
        if (goal?.Tab is { } tab && !d.IsMain && !(tab.IsCurrent && tab.View.Frame.Current == tab.View)) d.Wait.Start();
    }

    /// <summary>The panel was held over a tab for a moment.</summary>
    private void OpenUnder(Held d)
    {
        d.Wait.Stop();
        if (_dragging != d || d.Goal?.Tab is not { } tab) return;
        d.IsOpening = true;
        try { tab.View.Frame.Choose(tab); }
        finally { d.IsOpening = false; }
        if (!d.By.IsMouseCaptured && !d.By.CaptureMouse()) { EndDockDrag(true); return; }
        // The header may be that of another project now.
        Show(d, null);
        Show(d, GoalAt(d));
    }

    /// <summary>Puts a panel where it was let go.</summary>
    /// <returns>False when it stays where it was.</returns>
    private bool Put(Held d, Goal goal) => goal switch
    {
        { IsFree: true } => Float(d),
        { View: { } other } when other != this => Send(d, goal),
        { Zone: { } zone } => Bring(d.Panel, _work[_workIndex], p => PutIn(p, zone)),
        { Tab: { } tab } when tab == d.From && d.Panel.Floating == null => false,
        _ => Bring(d.Panel, goal.Tab),
    };

    private void PutIn(WorkPanel panel, DropZone zone)
    {
        if (DockRoot.Children.Count == 0) PutIn(panel, Dock.Top);
        else if (zone.Edge is { } side) PanelDock.Split(zone.Target, panel.Body, side);
        else JoinPanel(zone.Target, panel);
    }

    /// <summary>Gives a panel a window where the mouse is, or moves the one that it has.</summary>
    private bool Float(Held d)
    {
        var panel = d.Panel;
        if (d.IsMain && d.Own == null && !EndEdit()) return false;
        // Another view was opened with it, so it goes into that one.
        if (!d.From.IsCurrent) TakeOver(panel, d.From, true);
        if (d.Own == null)
        {
            var at = PresentationSource.FromVisual(Frame)!.CompositionTarget!.TransformFromDevice.Transform(d.At);
            // The window is under the mouse with its heading.
            var size = panel.Floating is { } its ? WindowPlacement.Of(its) : null;
            var bounds = new WindowPlacement(at.X - 80, at.Y - 16, size?.Width ?? 900, size?.Height ?? 540, false);
            if (panel.Floating is { } window) bounds.Apply(window);
            else PopOut(panel, bounds);
        }
        PanelsChanged();
        FocusPanel(panel);
        return true;
    }

    /// <summary>Takes a panel out of its place and into a view of the project, which is shown then.</summary>
    /// <param name="to">Null: a new view with nothing else in it.</param>
    /// <param name="put">Gives it its place there. Null: where there is room for it.</param>
    /// <returns>False when it stays where it was: something that is being written cannot be left.</returns>
    internal bool Bring(WorkPanel panel, WorkPage? to, Action<WorkPanel>? put = null)
    {
        var from = _work.First(w => w.AllPanels.Contains(panel));
        // There is one editor of the project, and it follows the view that is shown. So it leaves its place before that, and all else after it.
        var isMain = panel == from.Main;
        if (isMain)
        {
            if (!EndEdit()) return false;
            TakeOut(panel);
        }
        if (to != null) SwitchWorkTab(_work.IndexOf(to));
        else to = AddWorkTab(isMain ? new(new(ProjectKind), [], View: CaptureView(), TreePart: Tree.Items.Filter == null ? null : _treePart?.ToString()) : NothingIn(), FreeNumber);
        if (to is not { IsCurrent: true })
        {
            if (isMain) PutWhereRoom(panel);
            return false;
        }
        if (isMain) panel = to.Main;
        else TakeOver(panel, from);
        // The view may have the panel of the project already.
        if (!panel.IsOpen)
        {
            if (put != null) put(panel);
            else PutWhereRoom(panel);
        }
        PanelsChanged();
        FocusPanel(panel);
        return true;
    }

    /// <summary>Where a panel can go without the mouse: the other views, with the panels that are in them, and a new one.</summary>
    private IEnumerable<(string Name, string Panels, Action Go)> ViewsFor(WorkPanel panel) =>
        _work.Where(p => !p.IsCurrent).Select(p => (NameOf(p), PanelsOf(p), (Action)(() => Bring(panel, p)))).Append(("New View", "", () => Bring(panel, null)));

    private MenuItem ToView(WorkPanel panel)
    {
        var menu = new MenuItem { Header = "Move to View" };
        FillMenu(menu.Items, ViewsFor(panel).Select(v => new Act((v.Panels.Length == 0 ? v.Name : $"{v.Name}:  {v.Panels}").Replace("_", "__", StringComparison.Ordinal), () => true, v.Go)));
        return menu;
    }

    private QuickStep ViewStep(WorkPanel panel) => new($"Move {panel.Title} to", () =>
        [new("Views", ViewsFor(panel).Select(v => new QuickLine(v.Name, v.Go) { Icon = IconOf(ProjectKind), Details = v.Panels })) { Does = "move it there" }]) { Hint = "Which view", Help = "" };

    /// <summary>A view without panels.</summary>
    private SavedWorkspace NothingIn() => new(new(NoKind), [], View: CaptureView() with { Page = nameof(TablePage) });

    /// <summary>Takes a panel out of its place, and into the view that is shown.</summary>
    /// <param name="keepsWindow">It stays in its window, if it has one.</param>
    private void TakeOver(WorkPanel panel, WorkPage from, bool keepsWindow = false)
    {
        if (panel.Floating == null || !keepsWindow) TakeOut(panel);
        if (from.IsCurrent) return;
        from.Panels.Remove(panel);
        // That view was written down with the panel in it.
        from.State = PanelsIn(from, from.State!);
        _panels.Add(panel);
    }

    /// <summary>Gives a panel to another window with the same project. That one makes a panel of its own, which shows the same.</summary>
    private bool Send(Held d, Goal goal)
    {
        var (panel, there) = (d.Panel, goal.View!);
        GoBack(d);
        if (goal.Zone == null)
        {
            if (goal.Tab == null) there.Frame.Switch(there);
            if (goal.Tab is { } tab ? !there.Frame.Choose(tab) : there.AddWorkTab(there.NothingIn(), there.FreeNumber) == null) return false;
        }
        var state = CapturePanel(panel);
        RemovePanel(panel);
        var made = there.CreatePanel(panel.Kind);
        if (goal.Zone is { } zone) there.PutIn(made, zone);
        else there.PutWhereRoom(made);
        there.DockRoot.UpdateLayout();
        ApplyPanel(made, state);
        there.PanelsChanged();
        there.FocusPanel(made);
        return true;
    }

    // ------------------------------------------------------------ what is seen

    /// <param name="byMarks">It goes only where a mark is.</param>
    private DropZone? ZoneAt(WorkPanel source, Point point, bool byMarks)
    {
        if (!new Rect(DockRoot.RenderSize).Contains(point)) return null;
        DropZone Marked(FrameworkElement target, Rect area)
        {
            foreach (var (edge, _, x, y) in Marks) if (ReachOf(area, edge, PlaceOf(area, x, y)).Contains(point)) return new(target, edge, area);
            return new(target, null, area, false);
        }
        // With no panel left all of the place is free.
        if (DockRoot.Children.Count == 0) return byMarks ? Marked(DockRoot, new(DockRoot.RenderSize)) : new(DockRoot, null, new(DockRoot.RenderSize));
        foreach (var target in _work[_workIndex].AllPanels.Where(p => p.IsDocked).Select(p => p.Body))
        {
            if (!target.IsVisible || target.ActualWidth <= 0 || target.ActualHeight <= 0) continue;
            var area = new Rect(target.TranslatePoint(default, DockRoot), target.RenderSize);
            if (!area.Contains(point)) continue;
            if (byMarks) return Marked(target, area);
            var x = (point.X - area.X) / area.Width;
            var y = (point.Y - area.Y) / area.Height;
            var center = x is > .30 and < .70 && y is > .30 and < .70;
            if (center) return target == source.Body ? null : new(target, null, area);
            // Dropping at the edge of one's own tab group splits off the active panel.
            var anchor = target;
            if (target == source.Body)
            {
                if (PanelDock.Group(target) is not { } group) return null;
                anchor = group.Items.Cast<TabItem>().Select(t => (FrameworkElement)t.Content).First(b => b != target);
            }
            var edge = Math.Min(x, 1 - x) < Math.Min(y, 1 - y)
                ? (x < .5 ? Dock.Left : Dock.Right) : (y < .5 ? Dock.Top : Dock.Bottom);
            return new(anchor, edge, area);
        }
        return null;
    }

    /// <summary>The places that a panel can be put on, each with its mark.</summary>
    private static readonly (Dock? Edge, string Arrow, double X, double Y)[] Marks = [(Dock.Left, "←", .04, .5), (Dock.Right, "→", .96, .5), (Dock.Top, "↑", .5, .04), (Dock.Bottom, "↓", .5, .96), (null, "▤", .5, .5)];
    private static Rect PlaceOf(Rect area, double x, double y) => new(area.Left + (area.Width - 32) * x, area.Top + (area.Height - 26) * y, 32, 26);

    /// <summary>Where the mouse is on a mark. It is easily taken too far, so all from the mark to the edge beside it belongs to it.</summary>
    private static Rect ReachOf(Rect area, Dock? edge, Rect mark)
    {
        mark.Inflate(6, 6);
        return Rect.Union(mark, edge switch
        {
            Dock.Left => new Point(area.Left, mark.Top), Dock.Right => new(area.Right, mark.Top), Dock.Top => new(mark.Left, area.Top), Dock.Bottom => new(mark.Left, area.Bottom), _ => mark.TopLeft
        });
    }

    /// <summary>Lies over the panels while a window is carried over them. That window would cover the hints of the main window.</summary>
    private Window? _above;
    /// <summary>What the hints are drawn on.</summary>
    internal Canvas Hints => _above?.Content as Canvas ?? DockHints;

    /// <param name="isAbove">A window is carried, and the hints have to be seen over it.</param>
    private void ShowDockHint(DropZone? zone, bool isAbove = false)
    {
        if (_zone == zone) return;
        _zone = zone;
        if (zone == null) { _above?.Close(); _above = null; }
        else if (isAbove && _above == null)
        {
            _above = new()
            {
                Owner = Frame, Content = new Canvas(), Background = Brushes.Transparent, AllowsTransparency = true, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, Focusable = false, IsHitTestVisible = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual,
            };
            var scale = PresentationSource.FromVisual(Frame)!.CompositionTarget!.TransformFromDevice;
            var corner = scale.Transform(DockRoot.PointToScreen(default));
            (_above.Left, _above.Top, _above.Width, _above.Height) = (corner.X, corner.Y, DockRoot.ActualWidth, DockRoot.ActualHeight);
            Dress(_above);
            _above.Show();
        }
        DrawDockHint(Hints, zone);
    }

    private void DrawDockHint(Canvas on, DropZone? zone)
    {
        on.Children.Clear();
        on.Visibility = zone == null ? Visibility.Collapsed : Visibility.Visible;
        if (zone == null) return;
        var a = zone.Bounds;
        var preview = new Border
        {
            Rim = Palette.Drop, BorderThickness = new(2), CornerRadius = Looks.Of(this, "RadiusPanel") as CornerRadius? ?? default,
            Ground = Palette.DropBack,
            Width = zone.Edge is null or Dock.Top or Dock.Bottom ? a.Width : a.Width / 2,
            Height = zone.Edge is null or Dock.Left or Dock.Right ? a.Height : a.Height / 2
        };
        Canvas.SetLeft(preview, a.X + (zone.Edge == Dock.Right ? a.Width / 2 : 0));
        Canvas.SetTop(preview, a.Y + (zone.Edge == Dock.Bottom ? a.Height / 2 : 0));
        if (zone.IsAimed) on.Children.Add(preview);
        foreach (var (edge, arrow, x, y) in Marks)
        {
            var active = zone.IsAimed && zone.Edge == edge;
            var mark = new Relief
            {
                Width = 32, Height = 26, Rim = Palette.Drop, CornerRadius = Looks.Of(this, "Radius") as CornerRadius? ?? default, IsSunken = active,
                Ground = active ? Palette.Drop : Palette.Popup,
                Child = new TextBlock { Text = arrow, Ink = active ? Palette.OnAccent : Palette.Drop,
                    FontSize = Looks.Grow(17), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            var place = PlaceOf(a, x, y);
            Canvas.SetLeft(mark, place.X);
            Canvas.SetTop(mark, place.Y);
            on.Children.Add(mark);
        }
    }

    /// <summary>The panel is seen at the mouse: by its name, and by a small picture where it would get a window.</summary>
    /// <param name="at">Where the mouse is in the window that has it.</param>
    private void ShowPicture(Held d, Point at)
    {
        // A window is seen itself. And a terminal has one screen.
        if (d.Own != null || IsInTerminal) return;
        d.Picture ??= new()
        {
            AllowsTransparency = true, IsHitTestVisible = false, Placement = PlacementMode.Relative, PlacementTarget = d.By,
            Child = PictureOf(d.Panel.Body, d.Panel.Title, Looks.Grow(146)),
        };
        var isOut = d.Goal is { View: null };
        var parts = ((StackPanel)d.Picture.Child).Children;
        parts[1].Visibility = isOut ? Visibility.Visible : Visibility.Collapsed;
        ((Border)parts[0]).BorderThickness = new(1, 1, 1, isOut ? 0 : 1);
        // Beside the mouse, so that what is under it is still seen.
        (d.Picture.HorizontalOffset, d.Picture.VerticalOffset) = (at.X + 12, at.Y + 14);
        d.Picture.IsOpen = true;
    }

    /// <summary>What is seen at the mouse, for tests.</summary>
    internal Popup? HeldPicture => _dragging?.Picture is { IsOpen: true } p ? p : null;
}
