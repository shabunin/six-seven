using System.Windows;

namespace GatewayApp;

/// <summary>One lamp in a window of its own.</summary>
public partial class LampWindow : Window
{
    private readonly Line _line;
    private readonly Lamp _lamp;

    internal LampWindow(Line line, Lamp lamp)
    {
        InitializeComponent();
        (_line, _lamp, Title, NameBox.Text) = (line, lamp, $"Lamp {lamp.Number}", lamp.Name);
        (GroupBox.ItemsSource, GroupBox.SelectedItem) = (Enumerable.Range(0, 5), lamp.Group);
    }

    private async void Blink(object sender, RoutedEventArgs e) => Said.Text = await _line.Blink((int)GroupBox.SelectedItem);
    private void Take(object sender, RoutedEventArgs e) => (_lamp.Name, _lamp.Group, DialogResult) = (NameBox.Text, (int)GroupBox.SelectedItem, true);
}
