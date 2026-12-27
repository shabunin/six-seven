using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SixSeven.Host.Tests;

// What the elements of the library do, apart from their looks.
public sealed partial class WindowTests
{
    /// <summary>Shows something in a small window of its own.</summary>
    private static void Beside(FrameworkElement what, double width, double height, Action<Window> test)
    {
        var w = new Window { Content = what, Width = width, Height = height };
        w.Show();
        Settle();
        try { test(w); }
        finally { w.Close(); }
    }

    private static Rect RoomOf(FrameworkElement e, UIElement within) => e.TransformToAncestor(within).TransformBounds(new Rect(e.RenderSize));

    [Fact]
    public void A_narrow_toolbar_goes_on_in_a_second_row() => With(() =>
    {
        FrameworkElement[] tools = [new ToolButton { Content = "One", Width = 90 }, new ToolButton { Content = "Two", Width = 90 }, new SearchBox { MinWidth = 60, MaxWidth = 200 }, new ToolButton { Content = "Last", Width = 90 }];
        DockPanel.SetDock(tools[3], Dock.Right);
        var row = new ToolRow { VerticalAlignment = VerticalAlignment.Top };
        foreach (var t in tools) row.Children.Add(t);
        var room = new Border { Width = 600, HorizontalAlignment = HorizontalAlignment.Left, Child = row };
        Beside(room, 700, 300, _ =>
        {
            Rect[] At(double width) { room.Width = width; Settle(); return [.. tools.Select(t => RoomOf(t, row))]; }
            var wide = At(600);
            Assert.Equal(200, wide[2].Width);
            Assert.Equal(600, wide[3].Right);
            Assert.All(wide, r => Assert.Equal(0, r.Top));
            // The box gives its room first.
            var less = At(360);
            Assert.Equal(90, less[2].Width);
            Assert.All(less, r => Assert.Equal(0, r.Top));
            // Then what stands at the end goes below, and nothing is cut off.
            var narrow = At(250);
            Assert.True(narrow[3].Top >= narrow[0].Bottom);
            Assert.All(narrow, r => Assert.InRange(r.Right, 0, 250));
            Assert.Equal(250, narrow[3].Right);
            var least = At(100);
            Assert.All(least, r => Assert.InRange(r.Right, 0, 100));
            Assert.Equal(row.ActualHeight, least.Max(r => r.Bottom));
        });
    });

    [Fact]
    public void A_toolbar_makes_room_for_a_text_that_becomes_longer() => With(() =>
    {
        TextBlock name = new() { Text = "–" }, last = new() { Text = "Last" };
        var row = new ToolRow { VerticalAlignment = VerticalAlignment.Top, Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { name } }, last } };
        Beside(row, 700, 300, _ =>
        {
            var before = RoomOf(last, row).Left;
            name.Text = "Something longer";
            Settle();
            Assert.InRange(RoomOf(last, row).Left, before + 50, 300);
            Assert.Equal(RoomOf(last, row).Left, RoomOf(name, row).Right, 1.0);
            name.Text = "–";
            Settle();
            Assert.Equal(before, RoomOf(last, row).Left);
        });
    });

    [Fact]
    public void A_column_grows_with_its_cells_wherever_it_stands() => With(() =>
    {
        DataGridTextColumn Column(string name, int at, DataGridLength width) => new() { Header = name, Binding = new Binding($"[{at}]"), Width = width };
        var rows = new ObservableCollection<string[]>();
        var (name, value) = (Column("Name", 1, new(1, DataGridLengthUnitType.Star)), Column("Value", 2, DataGridLength.SizeToCells));
        var table = new TableGrid { AutoGenerateColumns = false, IsReadOnly = true, Columns = { Column("#", 0, DataGridLength.SizeToCells), name, value }, ItemsSource = rows };
        // What a text needs, and what it has got. A text that is cut off still tells its whole width.
        void Fits(string text)
        {
            var seen = Below(table).OfType<TextBlock>().Last(t => t.Text == text);
            var whole = new TextBlock { Text = text, FontFamily = seen.FontFamily, FontSize = seen.FontSize };
            whole.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            Assert.InRange(LayoutInformation.GetLayoutSlot(seen).Width, whole.DesiredSize.Width - 1, table.ActualWidth);
            Assert.InRange(RoomOf(seen, table).Right, 0, table.ActualWidth);
        }
        Beside(table, 500, 300, w =>
        {
            rows.Add(["1", "Lamp", "On"]);
            Settle();
            Fits("On");
            var before = name.ActualWidth;
            rows.Add(["1000", "Lamp", "Something longer"]);
            Settle();
            Fits("1000");
            Fits("Something longer");
            Assert.InRange(name.ActualWidth, name.MinWidth, before - 20);
            // A scroll bar takes some of the room as well.
            for (var i = 0; i < 30; i++) rows.Add(["2", "Lamp", "On"]);
            rows.Insert(0, ["3", "Lamp", "Something longer than that"]);
            Settle();
            Fits("Something longer than that");
            // Without room it ends all the same, and the name keeps the least that it has.
            rows.Insert(0, ["4", "Lamp", new('m', 200)]);
            Settle();
            Assert.Equal(name.MinWidth, name.ActualWidth, 1.0);
            w.Width = 1500;
            Settle();
            Assert.InRange(value.ActualWidth, 900, 1500);
        });
    });

    [Fact]
    public void Pages_without_tabs_have_no_empty_row() => With(() =>
    {
        var text = new TextBlock { Text = "A page" };
        var pages = new PageTabs { Items = { new PageTab { Header = "One", Content = new Border { Child = text } }, new PageTab { Header = "Two" } } };
        Beside(pages, 400, 300, _ =>
        {
            Assert.True(pages.HasTabs);
            var before = RoomOf(text, pages).Top;
            Assert.True(before > 15);
            foreach (PageTab t in pages.Items) t.Visibility = Visibility.Collapsed;
            Settle();
            Assert.False(pages.HasTabs);
            Assert.InRange(RoomOf(text, pages).Top, 0, 4);
            ((PageTab)pages.Items[0]!).Visibility = Visibility.Visible;
            Settle();
            Assert.True(pages.HasTabs);
            Assert.Equal(before, RoomOf(text, pages).Top);
        });
    });

    [Fact]
    public void The_tip_of_a_tab_does_not_come_up_over_its_page() => With(() =>
    {
        var page = new Border { Background = Brushes.White };
        var tab = new PageTab { Header = "One", ToolTip = "What is here", Content = page };
        Beside(new PageTabs { Items = { tab, new PageTab { Header = "Two" } } }, 400, 300, w =>
        {
            Point(w, Place(page));
            Settle(1500);
            Assert.False(IsTipOpen);
            Point(w, Place(tab));
            Until(() => IsTipOpen);
        });
    });

    [Fact]
    public void No_heading_of_a_list_is_cut_off() => With(() =>
    {
        GridViewColumn narrow = new() { Header = "Application Program", Width = 20 }, wide = new() { Header = "Name", Width = 200 }, hidden = new() { Header = "Hidden", Width = 0 };
        var list = new ListView { Resources = ListLooks.Lists, View = new GridView { Columns = { narrow, wide, hidden } } };
        Beside(list, 600, 300, _ =>
        {
            var name = Below(list).OfType<TextBlock>().Single(t => t.Text == "Application Program");
            Assert.True(narrow.Width >= name.ActualWidth + 8);
            Assert.Equal((200, 0), (wide.Width, hidden.Width));
        });
    });

    [Theory]
    [InlineData(Dock.Left)]
    [InlineData(Dock.Right)]
    [InlineData(Dock.Bottom)]
    [InlineData(Dock.Top)]
    public void The_usual_tabs_stand_on_every_side(Dock side)
    {
        Prefer(("Theme", "pearl"));
        With(() =>
        {
            var inside = new Border { Background = Brushes.Red };
            var tabs = new TabControl { TabStripPlacement = side, Items = { new TabItem { Header = "One", Content = inside }, new TabItem { Header = "Two" } } };
            Beside(tabs, 420, 320, _ =>
            {
                var (page, first, second) = (RoomOf(inside, tabs), RoomOf((TabItem)tabs.Items[0]!, tabs), RoomOf((TabItem)tabs.Items[1]!, tabs));
                Assert.True(side switch { Dock.Left => first.Right <= page.Left, Dock.Right => first.Left >= page.Right, Dock.Bottom => first.Top >= page.Bottom, _ => first.Bottom <= page.Top });
                Assert.True(side is Dock.Left or Dock.Right ? second.Top >= first.Bottom : second.Left >= first.Right - 2);
                Assert.True(page.Width * page.Height > 0.6 * tabs.ActualWidth * tabs.ActualHeight);
                Click((UIElement)tabs.Items[1]!);
                Assert.Equal(1, tabs.SelectedIndex);
                // Apps hide the tabs when their pages are changed by something else.
                tabs.SelectedIndex = 0;
                foreach (TabItem t in tabs.Items) t.Visibility = Visibility.Collapsed;
                Settle();
                Assert.True(RoomOf(inside, tabs).Height > tabs.ActualHeight - 12);
            });
        });
    }

    [Fact]
    public void A_thin_splitter_is_caught_from_beside_it() => With(() =>
    {
        var splitter = new Splitter();
        var left = new Border { Background = Brushes.White };
        var both = new Grid { ColumnDefinitions = { new() { Width = new(200) }, new() { Width = GridLength.Auto }, new() }, Children = { left, splitter, new Border { Background = Brushes.White } } };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(both.Children[2], 2);
        Beside(both, 500, 300, w =>
        {
            Assert.InRange(splitter.ActualWidth, 1, 4);
            var from = splitter.PointToScreen(new Point(-1, 100));
            var native = Portable.Windows.Window.Find(new WindowInteropHelper(w).Handle)!;
            void Go(Point at) { Portable.Windows.Mouse.Move(native, (int)at.X, (int)at.Y); Settle(); }
            void Hold(bool isDown, Point at) { Portable.Windows.Mouse.Press(native, 0, isDown, (int)at.X, (int)at.Y, Clock); Settle(); }
            Go(from);
            Hold(true, from);
            Go(from + new Vector(30, 0));
            Go(from + new Vector(60, 0));
            Hold(false, from + new Vector(60, 0));
            Assert.InRange(left.ActualWidth, 255, 265);
        });
    });

    [Theory]
    [InlineData("", false)]
    [InlineData("classic", false)]
    [InlineData("harbour", false)]
    [InlineData("pearl", true)]
    [InlineData("crystal", true)]
    [InlineData("droplet", true)]
    public void The_buttons_of_the_window_stand_where_the_theme_has_them(string skin, bool isLeft)
    {
        // There the system draws them, and always in the same place.
        if (OperatingSystem.IsMacOS()) return;
        Prefer(("Theme", skin));
        With(() =>
        {
            Open();
            double Middle(FrameworkElement e) => RoomOf(e, _window).X + e.ActualWidth / 2;
            var (close, least, most) = (Middle(_window.WindowButtons.Close), Middle(_window.WindowButtons.Minimize), Middle(_window.WindowButtons.Maximize));
            Assert.Equal(isLeft, close < _window.ActualWidth / 2);
            // The one that closes is at the edge, whichever side it is.
            Assert.True(isLeft ? close < least && least < most && most < Middle(_window.BrandButton) : least < most && most < close);
            Click(_window.WindowButtons.Maximize);
            Settle();
            Assert.Equal(WindowState.Maximized, _frame.WindowState);
            Click(_window.WindowButtons.Maximize);
            Settle();
            Assert.Equal(WindowState.Normal, _frame.WindowState);
            Click(_window.WindowButtons.Minimize);
            Settle();
            Assert.Equal(WindowState.Minimized, _frame.WindowState);
        });
    }

    [Fact]
    public void The_pages_of_a_report_are_turned_below_them() => With(() =>
    {
        Open();
        InWindow<SheetsWindow>(() => new SheetsWindow(_frame, "Report", size =>
        {
            var sheets = new Sheets(size);
            for (var i = 1; i <= 120; i++) sheets.Text($"Line {i}");
            return sheets.Document;
        }).ShowDialog(), w =>
        {
            Settle(300);
            ToolButton Tool(RoutedCommand command) => Below(w.View).OfType<ToolButton>().Single(b => b.Command == command);
            var (back, on, less, more) = (Tool(NavigationCommands.PreviousPage), Tool(NavigationCommands.NextPage), Tool(NavigationCommands.DecreaseZoom), Tool(NavigationCommands.IncreaseZoom));
            var count = w.View.PageCount;
            Assert.True(count > 1);
            Assert.Equal((1, false, true), (w.View.MasterPageNumber, back.IsEnabled, on.IsEnabled));
            Click(on);
            Settle(300);
            Assert.Equal((2, true), (w.View.MasterPageNumber, back.IsEnabled));
            for (var i = 2; i < count; i++) { Click(on); Settle(200); }
            Assert.Equal((count, false), (w.View.MasterPageNumber, on.IsEnabled));
            var zoom = w.View.Zoom;
            Click(more);
            Settle(200);
            Assert.True(w.View.Zoom > zoom);
            Click(less);
            Settle(200);
            Assert.Equal(zoom, w.View.Zoom);
        });
    });
}
