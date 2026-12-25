using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Native = Portable.Windows.Window;

namespace SixSeven.Host.Tests;

// The bar with the tabs is the title of the window.
public sealed partial class WindowTests
{
    private const int HitTest = 0x84, TitleRightUp = 0xA5, TitleTwice = 0xA3;

    private Native NativeFrame => Native.Find(new WindowInteropHelper(_frame).Handle)!;

    /// <summary>What Windows calls the part of the window at this point: 1 the inside, 2 the title, 10 and more the edges.</summary>
    private int PartAt(FrameworkElement of, double x, double y)
    {
        var at = of.PointToScreen(new(x, y));
        return (int)NativeFrame.Send(HitTest, 0, Native.Pair((int)at.X, (int)at.Y));
    }
    private int PartAt(FrameworkElement of) => PartAt(of, of.ActualWidth / 2, of.ActualHeight / 2);

    [Fact]
    public void The_bar_with_the_tabs_moves_the_window() => With(() =>
    {
        Open();
        var bar = _window.TabBar;
        // There is no other title above it.
        Assert.True(NativeFrame.HasOwnTitle);
        Assert.Equal(new Point(_frame.Left, _frame.Top), bar.PointToScreen(new()));
        CaptureDemo(_frame, "title");
        // What is on the bar works as before, and all between moves the window.
        foreach (var part in new FrameworkElement[] { _window.BrandButton, (FrameworkElement)_window.ProjectBar.Children[0], _window.NewTabButton, _window.BusQuick, _window.MenuButton })
            Assert.Equal(1, PartAt(part));
        var free = _window.NewTabButton.TranslatePoint(new(_window.NewTabButton.ActualWidth + 10, 0), bar).X;
        Assert.Equal(2, PartAt(bar, free, bar.ActualHeight / 2));
        Assert.Equal(2, PartAt(bar, free, bar.ActualHeight - 1));
        Assert.Equal(2, PartAt(_window.ProjectState));
        Assert.Equal(1, PartAt(bar, free, bar.ActualHeight + 3));
        // The bar becomes higher, and the title with it.
        bar.MinHeight = 70;
        Settle();
        Assert.Equal(2, PartAt(bar, free, 66));
        bar.ClearValue(FrameworkElement.MinHeightProperty);
        // With many tabs there is still a place to take the window by.
        for (var i = 0; i < 12; i++) _window.NewWorkTab();
        Settle();
        Assert.False(_window.ProjectState.IsVisible);
        Assert.Equal(1, PartAt(_window.NewTabButton));
        Assert.Equal(2, PartAt(bar, _window.TabsRoom.TranslatePoint(new(_window.TabsRoom.ActualWidth + 20, 0), bar).X, bar.ActualHeight / 2));
        CaptureDemo(_frame, "title-tabs");
    });

    [Fact]
    public void The_window_is_sized_by_its_edges() => With(() =>
    {
        Open();
        var (w, h) = (_window.ActualWidth, _window.ActualHeight);
        // Windows and macOS do this with their own edges.
        if (!OperatingSystem.IsLinux())
        {
            Assert.Equal(1, PartAt(_window, 1, h / 2));
            return;
        }
        Assert.Equal([10, 11, 12, 13, 14, 15, 16, 17],
            new[] { PartAt(_window, 1, h / 2), PartAt(_window, w - 1, h / 2), PartAt(_window, w / 2, 1), PartAt(_window, 1, 1), PartAt(_window, w - 1, 1), PartAt(_window, w / 2, h - 1), PartAt(_window, 1, h - 1), PartAt(_window, w - 1, h - 1) });
        // As large as the screen it has none, and the tabs begin at the edge of the screen.
        _frame.WindowState = WindowState.Maximized;
        Settle();
        Assert.Equal(1, PartAt(_window, 1, 1));
        Assert.Equal(1, PartAt(_window, 1, _window.ActualHeight / 2));
    });

    [Fact]
    public void The_window_has_its_buttons_and_its_menu_on_the_bar() => With(() =>
    {
        Open();
        void Twice() { NativeFrame.Send(TitleTwice, 2, 0); Settle(); }
        MenuItem Entry(string name)
        {
            NativeFrame.Send(TitleRightUp, 2, 0);
            Settle(300);
            return OpenItem(name);
        }
        Twice();
        Assert.Equal(WindowState.Maximized, _frame.WindowState);
        Twice();
        Assert.Equal(WindowState.Normal, _frame.WindowState);
        Assert.False(Entry("Restore").IsEnabled);
        Click(OpenItem("Maximize"));
        Settle();
        Assert.Equal(WindowState.Maximized, _frame.WindowState);
        Click(Entry("Restore"));
        Settle();
        Assert.Equal(WindowState.Normal, _frame.WindowState);
        if (OperatingSystem.IsMacOS())
        {
            // The system has its own there, and only their place is kept.
            Assert.Empty(_window.WindowButtons.Children);
            Assert.Equal(76, _window.WindowButtons.ActualWidth);
            return;
        }
        foreach (var button in new[] { _window.WindowButtons.Minimize, _window.WindowButtons.Maximize, _window.WindowButtons.Close }) Assert.Equal(1, PartAt(button));
        Click(_window.WindowButtons.Maximize);
        Settle();
        Assert.Equal(WindowState.Maximized, _frame.WindowState);
        Assert.Equal("Restore", _window.WindowButtons.Maximize.ToolTip);
        CaptureDemo(_frame, "title-maximized");
        // Another tab knows it too.
        Click(_window.WindowButtons.Maximize);
        Settle();
        Assert.Equal(WindowState.Normal, _frame.WindowState);
        Assert.Equal("Maximize", _window.WindowButtons.Maximize.ToolTip);
        Click(_window.WindowButtons.Minimize);
        Settle();
        Assert.Equal(WindowState.Minimized, _frame.WindowState);
        _frame.WindowState = WindowState.Normal;
        Settle();
        // A second window has them too, and closes alone.
        _window.NewWorkTab();
        Settle();
        var other = _frame.Detach(_window.Work[1], null)!;
        Settle();
        Assert.True(Native.Find(new WindowInteropHelper(other).Handle)!.HasOwnTitle);
        Click(other.Current.WindowButtons.Close);
        Settle();
        Assert.False(other.IsVisible);
        Assert.True(_frame.IsVisible);
    });

    [Fact]
    public void A_narrow_window_keeps_its_tabs_and_its_buttons() => With(() =>
    {
        Open();
        Assert.True(_window.ProjectState.IsVisible);
        _frame.Width = _frame.MinWidth;
        Settle();
        Assert.False(_window.ProjectState.IsVisible);
        Assert.False(_window.BrandTitle.IsVisible);
        CaptureDemo(_frame, "title-narrow");
        var bar = _window.TabBar;
        Assert.True(_window.TabScroll.ActualWidth > 60, $"The tabs have {_window.TabScroll.ActualWidth}.");
        Assert.True(_window.MenuButton.TranslatePoint(new(_window.MenuButton.ActualWidth, 0), bar).X <= bar.ActualWidth);
        _frame.Width = 1320;
        Settle();
        Assert.True(_window.ProjectState.IsVisible);
        Assert.True(_window.BrandTitle.IsVisible);
    });
}
