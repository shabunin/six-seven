using System.Windows.Controls;

namespace SixSeven.Host;

/// <summary>What the program and the apps have told since the start.</summary>
public sealed partial class MessagesView : UserControl
{
    private bool _isAtEnd = true;

    public MessagesView() => InitializeComponent();

    internal System.Collections.IEnumerable Lines { set => List.ItemsSource = value; }

    /// <summary>The newest line is in sight, until the user looks at others.</summary>
    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0) _isAtEnd = e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 1;
        else if (_isAtEnd) ((ScrollViewer)e.OriginalSource).ScrollToEnd();
    }
}
