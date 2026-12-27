using System.Windows.Interop;
using System.Windows.Media;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using WorkPage = SixSeven.Host.ProjectView.WorkPage;

namespace SixSeven.Host.Tests;

// The tabs in the header: moved along the bar, pulled out into windows of their own, and put back.
public sealed partial class WindowTests
{
    private static string[] TabNames(MainWindow w) => [.. w.Strip.Select(p => p.View.NameOf(p))];

    /// <summary>What is seen of a tab in the bar of its window.</summary>
    private static Relief TabOf(WorkPage page) =>
        page.View.Frame.Current.ProjectBar.Children.OfType<Relief>().Last(b => b.Child is DockPanel d && d.Children.OfType<Button>().Any(x => x.Content is StackPanel s && s.Children.OfType<TextBlock>().First().Text == page.View.NameOf(page)));
    /// <summary>A point in the left part of a tab, on the screen.</summary>
    private static Point Grip(WorkPage page) => TabOf(page).PointToScreen(new Point(20, 15));

    /// <summary>Presses the mouse and holds it, so that a test can look at what is seen meanwhile.</summary>
    private static Action<Point> Hold(Window w, Point from)
    {
        var native = Portable.Windows.Window.Find(new WindowInteropHelper(w).Handle)!;
        Portable.Windows.Mouse.Move(native, (int)from.X, (int)from.Y);
        Settle();
        Portable.Windows.Mouse.Press(native, 0, true, (int)from.X, (int)from.Y, Clock);
        Settle();
        return to =>
        {
            for (var i = 1; i <= 4; i++)
            {
                var at = from + (to - from) * i / 4;
                Portable.Windows.Mouse.Move(native, (int)at.X, (int)at.Y);
                Settle(10);
            }
            from = to;
        };
    }

    private static void LetGo(Window w, Point at)
    {
        Portable.Windows.Mouse.Press(Portable.Windows.Window.Find(new WindowInteropHelper(w).Handle)!, 0, false, (int)at.X, (int)at.Y, Clock);
        Settle(200);
    }

    /// <summary>Drags a tab to a point on the screen.</summary>
    private static void DragTab(WorkPage page, Point to)
    {
        var w = page.View.Frame;
        Hold(w, Grip(page))(to);
        LetGo(w, to);
    }

    private MainWindow Pull(WorkPage page)
    {
        var before = _frame.Desk.Windows.ToList();
        DragTab(page, page.View.Frame.PointToScreen(new Point(500, 420)));
        return Assert.Single(_frame.Desk.Windows.Except(before));
    }

    [Fact]
    public void Tabs_are_dragged_along_the_bar_and_a_click_still_chooses() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        _window.NewWorkTab();
        _window.NewWorkTab();
        Assert.True(_frame.Open(ExampleFile("Workshop")));
        Settle();
        Assert.Equal(["Office  (1)", "Office  (2)", "Office  (3)", "Workshop"], TabNames(_frame));
        var (first, last) = (_frame.Strip[0], _frame.Strip[3]);
        // A click, and a hand that is not quite steady.
        var press = Hold(_frame, Grip(first));
        LetGo(_frame, Grip(first) + new Vector(3, 1));
        Assert.Same(first.View, _frame.Current);
        Assert.Equal(0, first.View.WorkIndex);

        // Behind the second one. It takes its project to the front, and the others make room at once.
        press = Hold(_frame, Grip(first));
        var there = TabOf(_frame.Strip[1]).PointToScreen(new Point(60, 15));
        press(there);
        Assert.Equal(["Office  (2)", "Office  (1)", "Office  (3)", "Workshop"], TabNames(_frame));
        CaptureDemo(_frame, "tabs-order");
        LetGo(_frame, there);
        Assert.Equal(["Office  (2)", "Office  (1)", "Office  (3)", "Workshop"], TabNames(_frame));
        Assert.Same(first, first.View.Work[1]);
        Assert.Equal(1, first.View.WorkIndex);

        // The tab of another project may stand between them.
        DragTab(last, Grip(_frame.Strip[0]) - new Vector(15, 0));
        Assert.Equal(["Workshop", "Office  (2)", "Office  (1)", "Office  (3)"], TabNames(_frame));
        Assert.Same(last.View, _frame.Current);
        Press('2', true);
        Assert.Equal(0, _window.WorkIndex);
        Assert.Equal("Office", _window.Model!.File.Name);

        // Escape puts it back.
        press = Hold(_frame, Grip(last));
        press(Grip(_frame.Strip[3]));
        Assert.Equal("Workshop", TabNames(_frame)[^1]);
        Press(27);
        Assert.Equal("Workshop", TabNames(_frame)[0]);
        LetGo(_frame, Grip(_frame.Strip[3]));
        Assert.Equal(["Workshop", "Office  (2)", "Office  (1)", "Office  (3)"], TabNames(_frame));
        Assert.Single(_frame.Desk.Windows);
    });

    [Fact]
    public void Tabs_of_a_whole_project_go_into_a_window_and_come_back() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        Settle();
        var office = _window;
        Select("1.1.2");
        var panel = office.OpenPanel("Diagnostics", Dock.Right);
        office.FloatOrDock(panel);
        Settle();
        var file = Path.Combine(_folder, "one.xml");
        BusRecord.Save(file, [new Heard(1, DateTime.Now, new Telegram { Source = 0x1102, Destination = 1, IsGroup = true, Content = [0, 0x81] })]);
        var record = office.ShowTelegrams(file);
        Settle();
        var all = (BusView)record.Content;
        var (followed, _) = Follow(all, all.Lines[0], "_Follow group address");
        record.Close();
        Assert.True(_frame.Open(ExampleFile("Workshop")));
        Settle();
        var page = office.Work[0];
        var press = Hold(_frame, Grip(page));
        var there = _frame.PointToScreen(new Point(500, 420));
        press(there);
        // It has left the bar, and is seen at the mouse.
        Assert.NotNull(_frame.DraggedPicture);
        Assert.Equal(Visibility.Collapsed, TabOf(page).Visibility);
        LetGo(_frame, there);
        var second = Assert.Single(_frame.Desk.Windows, w => w != _frame);
        Assert.Null(_frame.DraggedPicture);
        Assert.Equal(["Workshop"], TabNames(_frame));
        Assert.Equal(["Office"], TabNames(second));
        // The same view with all that is open in it, and with its other windows.
        Assert.Same(office, second.Current);
        Assert.Same(second, office.Frame);
        Assert.Contains("1.1.2", (string)office.TablePage.ToolTip);
        Assert.Same(second, panel.Floating!.Owner);
        Assert.True(panel.Floating.IsVisible);
        Assert.Same(second, followed.Owner);
        Assert.Equal("Workshop", _frame.Current.Model!.File.Name);
        // The tab is where the mouse has let it go.
        Assert.InRange((Grip(page) - there).Length, 0, 4);

        // A file that is open in another window is shown there.
        Assert.True(_frame.Open(office.Model!.File.Path!));
        Settle();
        Assert.Equal(["Workshop"], TabNames(_frame));

        // The panel lies before the window that it belongs to, and over its tab.
        panel.Floating!.Top = second.Top + 200;
        Settle();

        // Over the bar of the first window there is room for it.
        press = Hold(second, Grip(page));
        there = _frame.Current.ProjectBar.PointToScreen(new Point(4, 15));
        press(there);
        Assert.Null(second.DraggedPicture);
        Assert.Equal(2, _frame.Current.ProjectBar.Children.Count);
        CaptureDemo(_frame, "tabs-guest");
        LetGo(second, there);
        Assert.Same(_frame, Assert.Single(_frame.Desk.Windows));
        Assert.False(second.IsVisible);
        Assert.Equal(["Office", "Workshop"], TabNames(_frame));
        Assert.Same(office, _frame.Current);
        Assert.Same(_frame, panel.Floating.Owner);
        Assert.True(panel.Floating.IsVisible);
        Assert.Same(_frame, followed.Owner);
        Assert.Contains("1.1.2", (string)office.TablePage.ToolTip);
        followed.Close();
    });

    [Fact]
    public void Tabs_one_view_of_a_project_in_a_window_of_its_own_shows_the_same_project() => With(() =>
    {
        var path = ExampleFile("Office");
        Assert.True(_frame.Open(path));
        Settle();
        Select("1.1.2");
        _window.NewWorkTab();
        Settle();
        Select("1.1.1");
        var office = _window;
        var model = office.Model!;
        var second = Pull(office.Work[1]);
        var beside = second.Current;
        Assert.NotSame(office, beside);
        Assert.Same(model, beside.Model);
        Assert.Same(office.Bus, beside.Bus);
        Assert.Equal(["Office  (1)"], TabNames(_frame));
        Assert.Equal(["Office  (2)"], TabNames(second));
        Assert.Contains("1.1.1", (string)beside.TablePage.ToolTip);
        Assert.Contains("1.1.2", (string)office.TablePage.ToolTip);

        // A change is seen in both, and can be undone in both.
        var device = Second;
        var was = device.Name;
        device.Name = "Seen in both";
        Settle(300);
        Assert.Equal(["Office  (1) *"], TabNames(_frame));
        Assert.Equal(["Office  (2) *"], TabNames(second));
        Assert.Contains(NodesOf(office.Tree), n => n.Text.Contains("Seen in both", StringComparison.Ordinal));
        Assert.Contains(NodesOf(beside.Tree), n => n.Text.Contains("Seen in both", StringComparison.Ordinal));
        Assert.True(beside.UndoItem.IsEnabled);
        model.Project.UndoManager.Undo();
        Settle(300);
        Assert.Equal(was, device.Name);
        Assert.DoesNotContain(NodesOf(office.Tree), n => n.Text.Contains("Seen in both", StringComparison.Ordinal));

        // Put back it is a view of the window again.
        DragTab(beside.Work[0], office.ProjectBar.PointToScreen(new Point(4, 15)));
        Assert.Same(_frame, Assert.Single(_frame.Desk.Windows));
        Assert.Equal(["Office  (2) *", "Office  (1) *"], TabNames(_frame));
        Assert.Same(office, Assert.Single(_frame.Tabs));
        Assert.Equal(0, office.WorkIndex);
        Assert.Contains("1.1.1", (string)office.TablePage.ToolTip);
        Assert.Same(model, office.Model);
        Assert.Equal(was, Second.Name);
    });

    [Fact]
    public void Tabs_the_project_is_asked_about_and_closed_only_with_its_last_window() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        _window.NewWorkTab();
        Settle();
        var office = _window;
        var model = office.Model!;
        var second = Pull(office.Work[1]);
        second.Current.Model!.Project.Name = "Changed";
        Settle(300);
        // The window that the program has begun with goes first. Nothing is asked, for the project is open in the other one.
        string? asked = null;
        Portable.Windows.HiddenHost.Answer = text => { asked = text; return 2; };
        try
        {
            _frame.Close();
            Settle();
            Assert.Null(asked);
            Assert.False(_frame.IsVisible);
            Assert.Same(second, Assert.Single(second.Desk.Windows));
            Assert.Equal(["Changed *"], TabNames(second));
            Assert.Equal("Changed", second.Current.Model!.Project.Name);
            // Now it is asked, and the answer is Cancel.
            second.Close();
            Settle();
            Assert.StartsWith("Save the changes", asked);
            Assert.True(second.IsVisible);
            Assert.Same(model, second.Current.Model);
        }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        _frame = second;
    });

    /// <summary>An app or a download may change the project while the mouse is pressed, and that is written on the tabs.</summary>
    [Fact]
    public void Tabs_light_up_as_a_whole() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        Settle();
        var office = _frame.Current;
        Assert.True(_frame.Open(ExampleFile("Garage")));
        Settle();
        var garage = _frame.Current;
        var native = Portable.Windows.Window.Find(new WindowInteropHelper(_frame).Handle)!;
        void MouseTo(FrameworkElement e, double part = 0.5)
        {
            var at = e.PointToScreen(new Point(e.ActualWidth * part, e.ActualHeight / 2));
            Portable.Windows.Mouse.Move(native, (int)at.X, (int)at.Y);
            Settle();
        }
        Color Of(string name) => ((SolidColorBrush)_frame.Current.FindResource(name)).Color;
        static Color On(Brush? b) => ((SolidColorBrush)b!).Color;

        foreach (var (page, usual, lit, mark) in new[] { (garage.Work[0], "Theme.TabOn", "Theme.TabOver", "Theme.Track"), (office.Work[0], "Theme.TopTab", "Theme.TopTabOver", "Theme.TopTab") })
        {
            var tab = TabOf(page);
            var parts = ((DockPanel)tab.Child).Children.OfType<Button>().ToArray();
            var (close, name) = (parts.Single(b => b.Content is "×"), parts.Single(b => b.Content is not "×"));
            MouseTo(_window.Pages);
            Assert.Equal(Of(usual), On(tab.Background));
            MouseTo(name, 0.3);
            Assert.Equal((Of(lit), Colors.Transparent, Colors.Transparent), (On(tab.Background), On(name.Background), On(close.Background)));
            CaptureDemo(_frame, page == garage.Work[0] ? "tab-lit" : "tab-lit-behind");
            // The cross has a mark of its own, and the tab stays as it is.
            MouseTo(close);
            Assert.Equal((Of(lit), Colors.Transparent, Of(mark)), (On(tab.Background), On(name.Background), On(close.Background)));
            CaptureDemo(_frame, page == garage.Work[0] ? "tab-cross" : "tab-cross-behind");
            MouseTo(_window.Pages);
            Assert.Equal((Of(usual), Colors.Transparent), (On(tab.Background), On(close.Background)));
        }
    });

    [Fact]
    public void Nothing_of_the_bar_is_seen_below_the_current_tab() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        foreach (var size in new[] { "small", "large", "" })
        {
            Wear("", size: size);
            var tab = TabOf(_frame.Current.Work[0]);
            var end = tab.TranslatePoint(new(tab.ActualWidth * 0.7, tab.ActualHeight), _frame);
            using var picture = SkiaSharp.SKBitmap.Decode(Picture(_frame));
            var colours = Enumerable.Range((int)end.Y - 4, 8).Select(y => picture.GetPixel((int)end.X, y)).Distinct().ToList();
            // Not even a part of a pixel: that would be a line in a paler colour.
            Assert.True(colours.Count == 1, $"Text size \"{size}\": {string.Join(", ", colours)}");
        }
    });

    [Fact]
    public void Tabs_hear_a_click_while_what_is_on_them_changes() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        Settle();
        var office = _frame.Current;
        Assert.True(_frame.Open(ExampleFile("Garage")));
        Settle();
        var garage = _frame.Current;

        void Press(Point at)
        {
            var w = Portable.Windows.Window.At((int)at.X, (int)at.Y)!.Root;
            Portable.Windows.Mouse.Move(w, (int)at.X, (int)at.Y);
            Settle();
            Portable.Windows.Mouse.Press(w, 0, true, (int)at.X, (int)at.Y, Clock);
            Settle();
            var names = TabNames(_frame);
            _frame.Current.Model!.Project.Name += " 2";
            Settle(100);
            Assert.NotEqual(names, TabNames(_frame));
            Portable.Windows.Mouse.Press(w, 0, false, (int)at.X, (int)at.Y, Clock);
            Settle();
        }

        Press(Grip(office.Work[0]));
        Assert.Same(office, _frame.Current);
        Press(Grip(garage.Work[0]));
        Assert.Same(garage, _frame.Current);
        // The cross of a tab in the background. What is changed there is not saved.
        Portable.Windows.HiddenHost.Answer = _ => 7;
        try { Press(Place(((DockPanel)TabOf(office.Work[0]).Child).Children.OfType<Button>().First(b => b.Content is "×"))); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        Assert.Same(garage, Assert.Single(_frame.Tabs));
    });

    [Fact]
    public void Tabs_leaving_the_program_closes_all_windows_and_the_projects_come_again() => On(() =>
    {
        void Launch()
        {
            _frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache"));
            _frame.Show();
            Settle();
            _frame.RestorePrevious();
            Settle();
        }
        var (a, b) = (ExampleFile("Office"), ExampleFile("Workshop"));
        Launch();
        Assert.True(_frame.Open(a));
        _window.NewWorkTab();
        Settle();
        Assert.True(_frame.Open(b));
        Settle();
        var office = _frame.Strip[0].View;
        var workshop = Pull(_frame.Strip[2]);
        var view = Pull(office.Work[1]);
        view.Current.FindRows.Text = "Kitchen";
        Settle();
        (workshop.Left, workshop.Top, workshop.Width) = (60, 50, 900);
        (view.Left, view.Top, view.Width) = (120, 90, 800);
        Settle();
        var places = _frame.Desk.Windows.Select(w => (w.Left, w.Top, w.ActualWidth, Names: string.Join(", ", TabNames(w)))).ToArray();
        Assert.Equal(3, places.Length);
        _frame.CloseAll();
        Settle();
        Assert.All([_frame, workshop, view], w => Assert.False(w.IsVisible));
        Assert.Empty(_frame.Desk.Windows);
        Launch();
        // Each window is there again with its tabs, at its place, and the one that was used last is in front.
        var desk = _frame.Desk;
        Assert.Equal(places.Select(p => p.Names), desk.Windows.Select(w => string.Join(", ", TabNames(w))));
        foreach (var ((left, top, width, _), w) in places.Zip(desk.Windows))
        {
            Assert.InRange(w.Left, left - 2, left + 2);
            Assert.InRange(w.Top, top - 2, top + 2);
            Assert.InRange(w.ActualWidth, width - 2, width + 2);
        }
        // What is in two windows is one project, and each of them has its own view of it.
        var both = desk.Tabs.Where(t => t.Model!.File.Name == "Office").ToList();
        Assert.Equal(2, both.Count);
        Assert.Same(both[0].Model, both[1].Model);
        Assert.Equal(["", "Kitchen"], both.Select(t => t.FindRows.Text).Order());

        // A file that is gone takes only its own window along.
        _frame.CloseAll();
        Settle();
        File.Delete(b);
        Launch();
        Assert.Equal(2, _frame.Desk.Windows.Count);
        Assert.Contains("Could not restore 1 project", _frame.Desk.Windows[0].Current.Word.Text);
        Assert.All(_frame.Desk.Tabs, t => Assert.Equal("Office", t.Model!.File.Name));
        _frame.Desk.Windows[0].CloseAll();
        Settle();

        // Windows that are closed one by one do not come again: only what the last one had.
        Launch();
        _frame.Desk.Windows[1].Close();
        Settle();
        _frame = _frame.Desk.Windows[0];
        _frame.Close();
        Settle();
        Launch();
        Assert.Single(_frame.Desk.Windows);
        Assert.Equal("Office", Assert.Single(_frame.Tabs).Model!.File.Name);
        _frame.Close();
    }, 120);

    [Fact]
    public void Tabs_of_a_session_are_in_it_in_all_windows() => InSession((m, other) =>
    {
        // Who listens to what the others do.
        static int Listeners(SessionClient c) =>
            ((Delegate?)typeof(SessionClient).GetField(nameof(SessionClient.Changed), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(c))?.GetInvocationList().Length ?? 0;
        var first = _window;
        var session = first.Session!;
        Assert.Equal(1, Listeners(session));
        first.NewWorkTab();
        Settle();
        var second = Pull(first.Work[1]);
        var beside = second.Current;
        Assert.Same(session, beside.Session);
        Assert.Same(first.Bus, beside.Bus);
        Assert.Equal(2, Listeners(session));
        new Knx.Ets.Sdk.Model(other.File).Project.DefaultInstallation.AllDevices.Of<Knx.Ets.Sdk.Project.Device>().Last().Name = "Theirs";
        Until(() => Second.Name == "Theirs");
        Assert.Contains(NodesOf(first.Tree), n => n.Text.Contains("Theirs", StringComparison.Ordinal));
        Assert.Contains(NodesOf(beside.Tree), n => n.Text.Contains("Theirs", StringComparison.Ordinal));

        // One window goes, and the other one stays in the session.
        second.Close();
        Settle();
        Assert.False(second.IsVisible);
        Assert.Same(session, first.Session);
        Assert.Equal(1, Listeners(session));

        // Whoever comes back to a session hears of each change once.
        Assert.True(first.CloseProject());
        Assert.True(_window.Attach("sample"));
        Settle();
        Assert.Equal(1, Listeners(_window.Session!));
        _window.EndSession();
        Settle();
        Assert.Null(_window.Session);
    });

    [Fact]
    public void Tabs_have_a_menu_and_keys_for_the_same() => With(() =>
    {
        Assert.True(_frame.Open(ExampleFile("Office")));
        _window.NewWorkTab();
        Assert.True(_frame.Open(ExampleFile("Workshop")));
        Settle();
        ContextMenu Menu(WorkPage page)
        {
            Settle(400);
            Click(TabOf(page), 1, 1);
            return PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<FrameworkElement>()
                .SelectMany(Below).OfType<ContextMenu>().Last(m => m.IsOpen);
        }
        void Do(WorkPage page, string what)
        {
            var item = Menu(page).Items.OfType<MenuItem>().Single(i => ((string)i.Header).Replace("_", "", StringComparison.Ordinal) == what);
            Assert.True(item.IsEnabled);
            Click(item);
            Settle(200);
        }
        var workshop = _frame.Strip[2];
        Do(workshop, "Move left");
        Assert.Equal(["Office  (1)", "Workshop", "Office  (2)"], TabNames(_frame));
        Do(_frame.Strip[2], "Move to a new window");
        var second = Assert.Single(_frame.Desk.Windows, w => w != _frame);
        Assert.Equal(["Office  (2)"], TabNames(second));
        Assert.Equal(["Office  (1)", "Workshop"], TabNames(_frame));
        // The only tab of a window has one already.
        Assert.False(Menu(second.Strip[0]).Items.OfType<MenuItem>().Single(i => (string)i.Header == "Move to a new _window").IsEnabled);
        Press(27);
        Do(second.Strip[0], $"Move to the window of {_frame.Current.Model!.File.Name}");
        Assert.Single(_frame.Desk.Windows);
        Assert.Equal(["Office  (1)", "Workshop", "Office  (2)"], TabNames(_frame));
        _frame.Choose(workshop);
        Do(workshop, "Close the others");
        Assert.Equal(["Workshop"], TabNames(_frame));
    });
}
