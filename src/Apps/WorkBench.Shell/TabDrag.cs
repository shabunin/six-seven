using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using WorkPage = SixSeven.Host.ProjectView.WorkPage;

namespace SixSeven.Host;

// The tabs in the header are moved as in a browser: along the bar, into the bar of another window, and out into a window of their own.
public sealed partial class MainWindow
{
    private sealed class TabDrag(WorkPage page, Point start, Point grip)
    {
        internal WorkPage Page => page;
        /// <summary>Where the mouse was pressed in the window.</summary>
        internal Point Start => start;
        /// <summary>Where the mouse was pressed within the tab.</summary>
        internal Point Grip => grip;
        internal bool HasBegun { get; set; }
        internal bool IsMoving { get; set; }
        internal double Width { get; set; }
        internal List<WorkPage> Before { get; set; } = [];
        /// <summary>The window with the bar that the tab would go into, null when it would get a window of its own.</summary>
        internal MainWindow? Over { get; set; }
        internal int Index { get; set; }
        internal Popup? Picture { get; set; }
    }

    private readonly List<WorkPage> _order = [];
    private TabDrag? _drag;

    /// <summary>The tabs of all projects from left to right.</summary>
    internal List<WorkPage> Strip
    {
        get
        {
            var all = _tabs.Where(t => t.Model != null).SelectMany(t => t.Work).ToList();
            _order.RemoveAll(p => !all.Contains(p));
            // A new view stands behind the others of its project, and a new project behind all others.
            foreach (var p in all.Except(_order).ToList())
            {
                var last = _order.FindLastIndex(o => o.View == p.View);
                _order.Insert(last < 0 ? _order.Count : last + 1, p);
            }
            return [.. _order];
        }
    }

    /// <summary>Brings a tab to the front.</summary>
    /// <returns>False when what is written now cannot be left.</returns>
    internal bool Choose(WorkPage page)
    {
        Switch(page.View);
        page.View.Choose(page);
        return Current == page.View && page.View.Work[page.View.WorkIndex] == page;
    }

    /// <summary>Gives a tab another place in the bar.</summary>
    internal void Put(WorkPage page, int index)
    {
        var strip = Strip;
        if (!strip.Remove(page)) return;
        strip.Insert(Math.Clamp(index, 0, strip.Count), page);
        SetOrder(strip);
    }

    private void SetOrder(List<WorkPage> strip)
    {
        _order.Clear();
        _order.AddRange(strip);
        foreach (var v in _tabs) v.Arrange(strip);
        RefreshHeader();
    }

    // ------------------------------------------------------------ from window to window

    /// <summary>Moves a tab into another window. If that one shows the project already, the tab becomes a view of it.</summary>
    /// <returns>False when it has to stay.</returns>
    internal bool Move(WorkPage page, MainWindow to, int index)
    {
        if (to == this) { Put(page, index); return true; }
        if (!Choose(page)) return false;
        var view = page.View;
        var there = view.In(to);
        if (there == null && view.WorkCount == 1)
        {
            // The whole project goes, with its apps and with what is being done with devices.
            Give(view);
            view.MoveTo(to);
            to.Receive(view);
        }
        else
        {
            var (state, number) = (view.StateOf(page), page.Number);
            WorkPage? copy;
            if (there != null) copy = there.AddWorkTab(state, number);
            else
            {
                there = view.Twin(to);
                to.Receive(there);
                copy = there.Begin(state, number);
            }
            if (copy == null) return false;
            var isLast = view.WorkCount == 1;
            if (!isLast) view.Close(page, true);
            if (isLast ? !CloseTab(view, false) : view.Work.Contains(page))
            {
                there.Close(copy);
                return false;
            }
            page = copy;
        }
        to.Put(page, index);
        to.Choose(page);
        if (_tabs.All(t => t.Model == null) && Desk.Windows.Count > 1)
        {
            // Results of devices and the like stay open.
            foreach (var window in OwnedWindows.Cast<Window>().ToList()) window.Owner = to;
            Close();
        }
        to.Activate();
        return true;
    }

    /// <summary>Gives a tab a window of its own. The only tab of a window has one already, and takes it along.</summary>
    /// <param name="corner">Where the window is put.</param>
    internal MainWindow? Detach(WorkPage page, Point? corner)
    {
        if (!Choose(page)) return null;
        var own = WindowPlacement.Of(this) ?? new(Left, Top, Width, Height, false);
        var at = corner ?? new(own.Left + 40, own.Top + 40);
        // The bar must stay in reach.
        at.Y = Math.Max(at.Y, SystemParameters.VirtualScreenTop);
        if (Strip.Count < 2)
        {
            if (corner == null) return this;
            WindowState = WindowState.Normal;
            (Left, Top) = (at.X, at.Y);
            return this;
        }
        var window = new MainWindow(Desk, _windowFile)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = at.X, Top = at.Y, Width = own.Width, Height = own.Height,
        };
        // Windows of its panels need one that is shown already.
        window.Show();
        if (!Move(page, window, 0)) { window.Close(); return null; }
        return window;
    }

    /// <summary>Lets a project go, which is to be shown in another window.</summary>
    private void Give(ProjectView view)
    {
        var next = Beside(view);
        _tabs.Remove(view);
        if (next != null) Switch(next);
        else
        {
            view.SetTabVisible(false);
            Current = null!;
        }
        _stack.Children.Remove(view);
    }

    private void Receive(ProjectView view)
    {
        var empty = _tabs.Count == 1 && Current.Model == null ? Current : null;
        _tabs.Add(view);
        _stack.Children.Add(view);
        Switch(view);
        if (empty == null) return;
        _tabs.Remove(empty);
        _stack.Children.Remove(empty);
        empty.Release();
    }

    /// <summary>The project whose tab stands beside those of another one.</summary>
    private ProjectView? Beside(ProjectView view)
    {
        var strip = Strip;
        var at = strip.FindIndex(p => p.View == view);
        return strip.Skip(at + 1).FirstOrDefault(p => p.View != view)?.View ?? strip.LastOrDefault(p => p.View != view)?.View ?? _tabs.Find(t => t != view);
    }

    // ------------------------------------------------------------ the hand

    /// <summary>The tab is pulled out of the bar just now.</summary>
    internal bool IsOut(WorkPage page) => _drag is { IsMoving: true } d && d.Page == page && d.Over != this;

    internal void EnableTabDrag(WorkPage page, FrameworkElement tab, UIElement close)
    {
        tab.PreviewMouseLeftButtonDown += (_, e) => { if (!close.IsMouseOver) _drag = new(page, e.GetPosition(this), e.GetPosition(tab)); };
        tab.MouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            page.View.Close(page);
        };
    }

    /// <summary>While a tab is dragged, the keys are for that.</summary>
    private bool DragKey(KeyEventArgs e)
    {
        if (_drag is not { IsMoving: true }) return false;
        e.Handled = true;
        if (e.Key == Key.Escape) EndTabDrag(false);
        return true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_drag is not { } d) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndTabDrag(false); return; }
        var at = e.GetPosition(this);
        if (!d.IsMoving && ((at - d.Start).Length < 6 || !BeginTabDrag(d))) return;
        e.Handled = true;
        var over = Current.IsInTerminal ? this : BarAt(PointToScreen(at));
        if (over != d.Over)
        {
            if (d.Over != this) d.Over?.Current.ShowGuest(null);
            d.Over = over;
            Current.HideTab(d.Page, over != this);
        }
        if (over == this) Slide(d, at);
        else if (over != null)
        {
            var left = over.Current.InBar(over.PointFromScreen(PointToScreen(at))) - d.Grip.X;
            d.Index = over.Current.IndexAt(left, null);
            over.Current.ShowGuest(d.Page.View.NameOf(d.Page), d.Width, d.Index);
        }
        ShowPicture(d, over == null ? at : null);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (_drag is not { IsMoving: true }) { _drag = null; return; }
        e.Handled = true;
        EndTabDrag(true, e.GetPosition(this));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (e.OriginalSource == this && _drag is { IsMoving: true }) EndTabDrag(false);
    }

    private bool BeginTabDrag(TabDrag d)
    {
        // Whoever takes the mouse hears at once that it moves, and this must not begin a second time.
        if (d.HasBegun) return false;
        d.HasBegun = true;
        // The tab that is pressed comes to the front, as with a click.
        if (!Strip.Contains(d.Page) || !Choose(d.Page)) { _drag = null; return false; }
        UpdateLayout();
        (d.Over, d.Before, d.Width) = (this, Strip, Current.WidthOf(d.Page));
        if (!CaptureMouse()) { _drag = null; return false; }
        return d.IsMoving = true;
    }

    /// <summary>The tab follows the mouse along the bar, and the others make room.</summary>
    private void Slide(TabDrag d, Point at)
    {
        Current.ScrollNear(at);
        var left = Current.InBar(at) - d.Grip.X;
        var index = Current.IndexAt(left, d.Page);
        if (Strip.IndexOf(d.Page) != index)
        {
            var was = Current.Places();
            Put(d.Page, index);
            UpdateLayout();
            Current.Glide(was, d.Page);
        }
        Current.Hold(d.Page, left);
    }

    private void EndTabDrag(bool isDropped, Point at = default)
    {
        if (_drag is not { } d) return;
        _drag = null;
        if (!d.IsMoving) return;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (d.Picture != null) d.Picture.IsOpen = false;
        if (d.Over != this) d.Over?.Current.ShowGuest(null);
        Current.Redraw();
        SetOrder(isDropped ? Strip : d.Before);
        if (!isDropped || d.Over == this) return;
        if (d.Over is { } other) { Move(d.Page, other, d.Index); return; }
        // The tab stays under the mouse: the new window has its bar at the same place.
        var toUnits = PresentationSource.FromVisual(this)!.CompositionTarget!.TransformFromDevice;
        var frame = WindowState == WindowState.Normal ? toUnits.Transform(PointToScreen(default)) - new Point(Left, Top) : default;
        Detach(d.Page, toUnits.Transform(PointToScreen(at)) - frame - (Vector)Current.TabScroll.TranslatePoint(d.Grip + Current.FirstTab, this));
    }

    /// <summary>The window whose bar is under the mouse. What another window covers does not count.</summary>
    internal MainWindow? BarAt(Point screen)
    {
        foreach (var w in Desk.Windows)
        {
            if (!w.IsVisible || w.WindowState == WindowState.Minimized || w.Current == null) continue;
            var at = w.PointFromScreen(screen);
            var bar = new Rect(w.Current.TabBar.TranslatePoint(default, w), w.Current.TabBar.RenderSize);
            // The hand is not that steady.
            bar.Inflate(0, 14);
            if (bar.Contains(at)) return w;
            if (new Rect(w.RenderSize).Contains(at)) return null;
        }
        return null;
    }

    /// <summary>A tab that is out of the bar is seen as a small window at the mouse.</summary>
    private void ShowPicture(TabDrag d, Point? at)
    {
        if (at is not { } p) { if (d.Picture != null) d.Picture.IsOpen = false; return; }
        d.Picture ??= new()
        {
            AllowsTransparency = true, IsHitTestVisible = false, Placement = PlacementMode.Relative, PlacementTarget = this,
            Child = ProjectView.PictureOf(Current, d.Page.View.NameOf(d.Page), d.Width),
        };
        // Beside the mouse, so that the window under it is still seen.
        (d.Picture.HorizontalOffset, d.Picture.VerticalOffset) = (p.X + 12, p.Y + 14);
        d.Picture.IsOpen = true;
    }

    /// <summary>What is seen at the mouse, for tests.</summary>
    internal Popup? DraggedPicture => _drag?.Picture is { IsOpen: true } p ? p : null;
}

public sealed partial class ProjectView
{
    /// <summary>The place that is kept for a tab of another window, as long as it is held here.</summary>
    private Relief? _guest;

    /// <summary>A terminal has one screen, and no place for a second window.</summary>
    internal bool IsInTerminal => Ui == "terminal";
    private bool CanLeave(WorkPage page) => !IsInTerminal && Frame.Strip is { Count: > 1 } strip && strip.Contains(page);

    internal double InBar(Point inWindow) => Frame.TranslatePoint(inWindow, ProjectBar).X;
    private static double Wide(FrameworkElement e) => e.ActualWidth + e.Margin.Left + e.Margin.Right;
    internal double WidthOf(WorkPage page) => _tabOf.TryGetValue(page, out var tab) ? tab.ActualWidth : 0;
    /// <summary>Where the first tab is in the bar.</summary>
    internal Vector FirstTab => _headers.Length > 0 && _tabOf[_headers[0].Page].Margin is var m ? new(m.Left, m.Top) : default;
    /// <summary>The tabs begin behind the one of the overview.</summary>
    private double Lead => _overviewOpen && ProjectBar.Children.Count > 0 ? Wide((FrameworkElement)ProjectBar.Children[0]) : 0;

    /// <summary>The place that a tab gets which is held with its left side here: a tab is passed when half of it is.</summary>
    internal int IndexAt(double left, WorkPage? without)
    {
        var (x, index) = (Lead, 0);
        foreach (var (page, _, _, _, _) in _headers)
        {
            if (page == without) continue;
            var wide = Wide(_tabOf[page]);
            if (left <= x + wide / 2) break;
            x += wide;
            index++;
        }
        return index;
    }

    /// <summary>The view whose tab is at a place of the window.</summary>
    internal WorkPage? TabAt(Point inWindow)
    {
        var at = Frame.TranslatePoint(inWindow, TabScroll).X;
        // What is scrolled out of the bar is not there.
        if (at < 0 || at > TabScroll.ActualWidth) return null;
        var x = InBar(inWindow);
        foreach (var (page, left) in Places()) if (x >= left && x < left + Wide(_tabOf[page])) return page;
        return null;
    }

    /// <summary>Where the tabs are when they are at rest.</summary>
    internal Dictionary<WorkPage, double> Places()
    {
        var x = Lead;
        var places = new Dictionary<WorkPage, double>();
        foreach (var (page, _, _, _, _) in _headers)
        {
            places[page] = x;
            x += Wide(_tabOf[page]);
        }
        return places;
    }

    /// <summary>Lets the tabs glide from where they were to their new places.</summary>
    internal void Glide(Dictionary<WorkPage, double> was, WorkPage held)
    {
        if (IsInTerminal) return;
        foreach (var (page, now) in Places())
        {
            if (page == held || !was.TryGetValue(page, out var before) || Math.Abs(before - now) < 1) continue;
            var shift = new TranslateTransform();
            _tabOf[page].RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(before - now, 0, TimeSpan.FromMilliseconds(130)) { DecelerationRatio = 1 });
        }
    }

    /// <summary>Shows a tab where the mouse holds it.</summary>
    internal void Hold(WorkPage page, double left)
    {
        if (!_tabOf.TryGetValue(page, out var tab)) return;
        var end = Lead + _headers.Where(h => h.Page != page).Sum(h => Wide(_tabOf[h.Page]));
        tab.RenderTransform = new TranslateTransform(Math.Clamp(left, Lead, end) - Places()[page], 0);
        Panel.SetZIndex(tab, 1);
    }

    /// <summary>A tab that is pulled out of the bar leaves no gap.</summary>
    internal void HideTab(WorkPage page, bool isOut)
    {
        if (!_tabOf.TryGetValue(page, out var tab)) return;
        tab.Visibility = isOut ? Visibility.Collapsed : Visibility.Visible;
        Frame.UpdateLayout();
    }

    /// <summary>Makes room for a tab of another window, or takes the room away.</summary>
    internal void ShowGuest(string? name, double width = 0, int index = 0)
    {
        if (_guest != null) ProjectBar.Children.Remove(_guest);
        if (name == null) { _guest = null; return; }
        _guest ??= new()
        {
            Ground = Palette.TabOn, Rim = Palette.TabOnEdge, Opacity = 0.75, Padding = new(8, 0, 8, 0),
            Child = new TextBlock { Letter = Letters.BodySize, FontWeight = FontWeights.SemiBold, Ink = Palette.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        StandAsTab(_guest);
        _guest.Width = width;
        ((TextBlock)_guest.Child).Text = name;
        ProjectBar.Children.Insert(Math.Min(index + (_overviewOpen && _headers.Length > 0 ? 1 : 0), ProjectBar.Children.Count), _guest);
    }

    /// <summary>With many tabs the bar moves on when one is held at its end.</summary>
    internal void ScrollNear(Point inWindow)
    {
        var x = Frame.TranslatePoint(inWindow, TabScroll).X;
        if (TabScroll.ScrollableWidth <= 0) return;
        if (x < 30) TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset - 16);
        else if (x > TabScroll.ActualWidth - 30) TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset + 16);
    }

    /// <summary>The tabs are drawn anew the next time.</summary>
    internal void Redraw() => _headers = [];

    /// <summary>What is held in the hand: a tab with its name, and below it a small picture.</summary>
    internal static StackPanel PictureOf(FrameworkElement what, string title, double width)
    {
        const double Part = 0.3;
        var (wide, high) = (Math.Max(1, what.ActualWidth * Part), Math.Max(1, what.ActualHeight * Part));
        var picture = new RenderTargetBitmap((int)wide, (int)high, 96 * Part, 96 * Part, PixelFormats.Pbgra32);
        // It stands somewhere in its window, and is wanted from its own corner.
        var alone = new DrawingVisual();
        using (var d = alone.RenderOpen()) d.DrawRectangle(new VisualBrush(what) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new(what.RenderSize));
        picture.Render(alone);
        var name = new Border
        {
            Ground = Palette.TabOn, Rim = Palette.AccentLine, BorderThickness = new(1, 1, 1, 0), Padding = new(9, 5, 9, 5),
            Width = width, HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = title, Letter = Letters.BodySize, FontWeight = FontWeights.SemiBold, Ink = Palette.Text, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        name.SetResourceReference(Border.CornerRadiusProperty, Letters.Tab);
        return new StackPanel
        {
            Opacity = 0.9,
            Children = { name, new Border { Rim = Palette.AccentLine, BorderThickness = new(1), Child = new Image { Source = picture, Width = wide, Height = high, Stretch = Stretch.Fill } } },
        };
    }

    /// <summary>What can be done with a tab, for the right button.</summary>
    private void ShowTabMenu(WorkPage page, UIElement tab)
    {
        static string Plain(string name) => name.Replace("_", "__", StringComparison.Ordinal);
        var strip = Frame.Strip;
        var at = strip.IndexOf(page);
        var menu = new ContextMenu { PlacementTarget = tab };
        FillMenu(menu.Items,
        [
            new("New _view", () => true, () => { if (Frame.Choose(page)) page.View.NewWorkTab(); }, "Ctrl+T"),
            null,
            new("Move _left", () => at > 0, () => Frame.Put(page, at - 1), "Ctrl+Shift+PgUp"),
            new("Move _right", () => at < strip.Count - 1, () => Frame.Put(page, at + 1), "Ctrl+Shift+PgDn"),
            new("Move to a new _window", () => CanLeave(page), () => Frame.Detach(page, null)),
            .. Frame.Desk.Windows.Where(w => w != Frame).Select(w => new Act($"Move to the window of {Plain(w.Current.Model?.File.Name ?? "no project")}", () => true, () => Frame.Move(page, w, int.MaxValue))),
            null,
            new("_Close", () => true, () => page.View.Close(page), "Ctrl+W"),
            new("Close the _others", () => strip.Count > 1, () =>
            {
                foreach (var other in strip.Where(p => p != page))
                {
                    other.View.Close(other);
                    // The user wants to keep it, and has to look at it first.
                    if (Frame.Strip.Contains(other)) return;
                }
                Frame.Choose(page);
            }),
        ]);
        Check(menu.Items);
        menu.IsOpen = true;
    }
}
