using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace SixSeven.Host;

/// <summary>
/// The title of a window is a bar of ours, as in a browser. Its empty places move the window, two clicks make it as large as the
/// screen, and the buttons of the window are at its end. The system does the moving and the sizing itself, so a window goes to the
/// edges of the screen as any other. Windows and macOS also keep their edges and their shadow. On Linux both are ours.
/// The window of a panel has the edges only.
/// </summary>
internal sealed class OwnTitle
{
    /// <summary>How near to its edge a window is taken by it.</summary>
    private const double Reach = 5;

    private readonly Window _window;
    private readonly Func<(FrameworkElement Bar, WindowButtons Buttons)?>? _now;
    private readonly Action? _menu;
    private readonly WindowChrome _chrome;
    private readonly Border? _edges, _outline;

    /// <param name="all">Holds all that is in the window.</param>
    /// <param name="now">The bar that is the title now, with the buttons on it. Null: the window has no title.</param>
    /// <param name="menu">Shows the menu of the window.</param>
    /// <returns>Null in a terminal. The program has the whole screen there, and no window to move.</returns>
    internal static OwnTitle? Take(Window window, Panel all, Func<(FrameworkElement Bar, WindowButtons Buttons)?>? now = null, Action? menu = null) =>
        Portable.Windows.Cells.On ? null : new(window, all, now, menu);

    private OwnTitle(Window window, Panel all, Func<(FrameworkElement Bar, WindowButtons Buttons)?>? now, Action? menu)
    {
        (_window, _now, _menu) = (window, now, menu);
        // The system shows its buttons on glass. Only macOS has buttons that we leave to it.
        _chrome = new() { CornerRadius = default, UseAeroCaptionButtons = false, GlassFrameThickness = OperatingSystem.IsMacOS() && now != null ? new(0, 28, 0, 0) : new(0, 0, 0, 1) };
        if (OperatingSystem.IsLinux())
        {
            // They lie over all else: a button in the corner must not take the edge away.
            _outline = new() { BorderThickness = new(1), IsHitTestVisible = false };
            _outline.SetResourceReference(Border.BorderBrushProperty, "Theme.Edge");
            _edges = new() { BorderThickness = new(Reach), BorderBrush = Brushes.Transparent };
            foreach (var over in new[] { _outline, _edges })
            {
                Panel.SetZIndex(over, 1);
                all.Children.Add(over);
            }
        }
        Fit();
        WindowChrome.SetWindowChrome(window, _chrome);
        window.StateChanged += (_, _) => Fit();
        window.Activated += (_, _) => _now?.Invoke()?.Buttons.Light();
        window.Deactivated += (_, _) => _now?.Invoke()?.Buttons.Light();
        window.SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook(Hear);
    }

    /// <summary>The title is as high as the bar is now. A window as large as the screen has no edges, so its tabs reach the edge of the screen.</summary>
    internal void Fit()
    {
        var isWhole = _window.WindowState == WindowState.Maximized;
        var reach = _edges == null || isWhole ? 0 : Reach;
        var now = _now?.Invoke();
        _chrome.ResizeBorderThickness = new(reach);
        _chrome.CaptionHeight = Math.Max(0, (now?.Bar.ActualHeight ?? 0) - reach);
        if (_edges != null) _edges.Visibility = _outline!.Visibility = isWhole ? Visibility.Collapsed : Visibility.Visible;
        now?.Buttons.Show(isWhole);
    }

    /// <summary>The right button on the title. What lies there is no part of the inside, so it is not heard of in another way.</summary>
    private nint Hear(nint window, int message, nint w, nint l, ref bool handled)
    {
        const int rightUp = 0xA5, title = 2;
        if (message != rightUp || w != title || _menu == null) return 0;
        handled = true;
        _menu();
        return 0;
    }

    internal static void ToggleSize(Window window) => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}

/// <summary>
/// The three buttons of a window on its bar, in the form and at the side that the theme has for them. macOS shows buttons of its own,
/// and only the place for those is kept.
/// </summary>
internal sealed class WindowButtons : StackPanel
{
    internal WindowButton Minimize { get; } = Make(WindowDeed.Minimize, "Minimize");
    internal WindowButton Maximize { get; } = Make(WindowDeed.Maximize, "Maximize");
    internal WindowButton Close { get; } = Make(WindowDeed.Close, "Close");

    public WindowButtons()
    {
        Orientation = Orientation.Horizontal;
        // They come with the title. In a terminal there is none.
        Visibility = Visibility.Collapsed;
        if (OperatingSystem.IsMacOS())
        {
            Width = 76;
            DockPanel.SetDock(this, Dock.Left);
            return;
        }
        Minimize.Click += (_, _) => Its.WindowState = WindowState.Minimized;
        Maximize.Click += (_, _) => OwnTitle.ToggleSize(Its);
        Close.Click += (_, _) => Its.Close();
        foreach (var one in new[] { Minimize, Maximize, Close }) Children.Add(one);
        Place();
        Looks.Follow(this, _ => Place());
        MouseEnter += (_, _) => Light();
        MouseLeave += (_, _) => Light();
    }

    private Window Its => Window.GetWindow(this)!;

    private static WindowButton Make(WindowDeed deed, string name)
    {
        var button = new WindowButton { Deed = deed, ToolTip = name };
        AutomationProperties.SetName(button, name);
        return button;
    }

    /// <param name="isWhole">The window is as large as the screen.</param>
    internal void Show(bool isWhole)
    {
        Visibility = Visibility.Visible;
        var name = isWhole ? "Restore" : "Maximize";
        (Maximize.Deed, Maximize.ToolTip) = (isWhole ? WindowDeed.Restore : WindowDeed.Maximize, name);
        AutomationProperties.SetName(Maximize, name);
    }

    /// <summary>The three lights are at the left side, and the one that closes comes first. All other buttons are at the right side.</summary>
    private void Place()
    {
        var form = WindowButton.Form;
        var isLeft = form == WindowForm.Lights;
        DockPanel.SetDock(this, isLeft ? Dock.Left : Dock.Right);
        Margin = isLeft ? new(8, 0, 2, 0) : new(6, 0, form == WindowForm.Plain ? 0 : 5, 0);
        if (isLeft != (Children[0] == Close))
        {
            Children.Remove(Close);
            Children.Insert(isLeft ? 0 : 2, Close);
        }
        Light();
    }

    /// <summary>All three show their signs while the mouse is near one of them, and lose their colours while another window is used.</summary>
    internal void Light()
    {
        foreach (UIElement one in Children) one.InvalidateVisual();
    }
}

public sealed partial class MainWindow
{
    private OwnTitle? _title;
    internal bool HasOwnTitle => _title != null;

    private void TakeTitle() => _title = OwnTitle.Take(this, _stack, () => Current is { } c ? (c.TabBar, c.WindowButtons) : null, () => Current?.ShowWindowMenu());

    /// <summary>Each project has a bar of its own.</summary>
    internal void FitTitle() => _title?.Fit();
}

public sealed partial class ProjectView
{
    /// <summary>In a narrow window the tabs and the buttons count more than the name of the program.</summary>
    private void FitBar()
    {
        Frame.FitTitle();
        // However many tabs there are, some of the bar is left to move the window by.
        if (Frame.HasOwnTitle) TabsRoom.Margin = new(0, 0, 40, 0);
        if (!IsInTerminal) BrandTitle.Visibility = ActualWidth < 900 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A few letters of the state tell nothing.</summary>
    private void FitState(object sender, SizeChangedEventArgs e) => ProjectState.Visibility = StateRoom.ActualWidth < 120 ? Visibility.Hidden : Visibility.Visible;

    /// <summary>The menu of the main window, at the mouse.</summary>
    internal void ShowWindowMenu()
    {
        var window = Frame;
        var isWhole = window.WindowState == WindowState.Maximized;
        var menu = new ContextMenu { PlacementTarget = window, Placement = PlacementMode.MousePoint };
        FillMenu(menu.Items,
        [
            new("_Restore", () => isWhole, () => OwnTitle.ToggleSize(window)),
            new("_Minimize", () => true, () => window.WindowState = WindowState.Minimized),
            new("Ma_ximize", () => !isWhole, () => OwnTitle.ToggleSize(window)),
            null,
            new("_Close", () => true, window.Close, "Alt+F4"),
        ]);
        Check(menu.Items);
        menu.IsOpen = true;
    }
}
