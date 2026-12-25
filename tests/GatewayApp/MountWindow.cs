using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GatewayApp;

/// <summary>
/// What the app wants to know of a new gateway. It asks that before its panel is there. As with many apps this lies over all of the window
/// of the program, so it takes its size from there.
/// </summary>
internal sealed class MountWindow : Window
{
    private readonly RadioButton _isLying = new() { Content = "Lying", Margin = new(0, 4, 0, 12) };

    public MountWindow()
    {
        Owner = Application.Current.MainWindow!;
        (Title, WindowStyle, AllowsTransparency, Background) = ("New gateway", WindowStyle.None, true, new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)));
        var whole = (FrameworkElement)Owner.Content;
        (Width, Height, WindowStartupLocation) = (whole.ActualWidth, whole.ActualHeight, WindowStartupLocation.CenterOwner);
        var (ok, cancel) = (new Button { Content = "OK", IsDefault = true, Padding = new(8, 2, 8, 2) }, new Button { Content = "Cancel", IsCancel = true, Padding = new(8, 2, 8, 2), Margin = new(4, 0, 0, 0) });
        ok.Click += (_, _) => DialogResult = true;
        Content = new Border
        {
            Background = SystemColors.WindowBrush, Padding = new(12), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "How is the gateway mounted?", Margin = new(0, 0, 0, 8) }, new RadioButton { Content = "Upright", IsChecked = true }, _isLying,
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { ok, cancel } },
                },
            },
        };
    }

    public string How => _isLying.IsChecked == true ? "lying" : "upright";
}
