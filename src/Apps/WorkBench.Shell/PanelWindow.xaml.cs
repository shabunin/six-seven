using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WorkBench.Extended;

namespace SixSeven.Host;

/// <summary>
/// The window of a panel that does not stand in the main window. There is nothing in it but the panel. The heading of that is the title
/// of the window, and the window is moved by it. In a terminal the frame around it is drawn by the terminal.
/// </summary>
internal sealed partial class PanelWindow : Window
{
    internal PanelWindow()
    {
        InitializeComponent();
        Panel.SetZIndex(Quick, 10);
        All.Children.Add(Quick);
        OwnTitle.Take(this, All);
    }

    /// <summary>Where the heading of the panel stands in the main window.</summary>
    private Panel? _home;

    /// <summary>Takes the panel into this window. Its heading goes over all of it and looks like a title, for there is no other one.</summary>
    internal void Take(FrameworkElement body, Band head)
    {
        // The terminal draws a title.
        if (!Portable.Windows.Cells.On)
        {
            _home = (Panel)head.Parent;
            _home.Children.Remove(head);
            head.Kind = BandKind.Title;
            Heading.Child = head;
        }
        Room.Children.Add(body);
    }

    /// <summary>Gives the panel back as it was.</summary>
    internal void Release()
    {
        Room.Children.Clear();
        if (_home == null || Heading.Child is not Band head) return;
        Heading.Child = null;
        head.Kind = BandKind.Head;
        _home.Children.Insert(0, head);
        _home = null;
    }

    /// <summary>The quick menu in this window.</summary>
    internal QuickMenu Quick { get; } = new();

    internal bool IsWhole => WindowState == WindowState.Maximized;

    /// <summary>The place of its upper left corner on the screen, in points of the screen.</summary>
    internal Point Corner
    {
        get => PointToScreen(default);
        // Both at once: with one after the other the window would go in steps.
        set => Portable.Windows.Window.Find(new WindowInteropHelper(this).Handle)?.SetPlace(0, (int)Math.Round(value.X), (int)Math.Round(value.Y), 0, 0, NoSize | NoOrder | NoActivate);
    }
    private const int NoSize = 1, NoOrder = 4, NoActivate = 16;

    /// <summary>Its size on the screen, in points of the screen.</summary>
    internal Vector Extent => Portable.Windows.Window.Find(new WindowInteropHelper(this).Handle)?.Bounds is { } b ? new(b.Width, b.Height) : default;
}
