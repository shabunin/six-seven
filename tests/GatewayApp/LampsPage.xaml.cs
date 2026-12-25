using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace GatewayApp;

/// <summary>The lamps that the gateway has found, with their names and groups.</summary>
public partial class LampsPage : UserControl
{
    private const string Files = "Lamps (*.lamps)|*.lamps";

    private readonly App _app = null!;
    private readonly Line _line = null!;
    private CancellationTokenSource? _stop;

    public LampsPage() => InitializeComponent();
    internal LampsPage(App app, Line line) : this()
    {
        (_app, _line, DataContext) = (app, line, line);
        GroupColumn.ItemsSource = Enumerable.Range(0, 5);
        Short.IsChecked = app.AreNamesShort;
        if (line.Lamps.Count > 0) Status.Text = $"{line.Lamps.Count} lamps kept";
    }

    private Lamp? Chosen => Table.SelectedItem as Lamp;

    private async void Search(object sender, RoutedEventArgs e)
    {
        _stop = new();
        (SearchButton.IsEnabled, StopButton.IsEnabled, Status.Text) = (false, true, "Connecting…");
        Status.Text = await _line.Search(n => (Progress.Value, Status.Text) = (n, $"Lamp {n}"), _stop.Token);
        (SearchButton.IsEnabled, StopButton.IsEnabled) = (true, false);
    }

    private void Stop(object sender, RoutedEventArgs e) => _stop?.Cancel();

    private void Import(object sender, RoutedEventArgs e)
    {
        var ask = new OpenFileDialog { Title = "Import lamps", Filter = Files };
        if (ask.ShowDialog() != true) return;
        try
        {
            _line.Import(ask.FileName);
            Status.Text = $"{_line.Lamps.Count} lamps imported";
        }
        catch (Exception x) when (x is InvalidDataException or FormatException) { MessageBox.Show(x.Message, "Gateway", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Export(object sender, RoutedEventArgs e)
    {
        var ask = new SaveFileDialog { Title = "Export lamps", Filter = Files, FileName = "gateway.lamps" };
        if (ask.ShowDialog() != true) return;
        _line.Export(ask.FileName);
        Status.Text = $"{_line.Lamps.Count} lamps exported";
    }

    private void Clear(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Remove all lamps from the list?", "Gateway", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        _line.Clear();
        Status.Text = "No lamps";
    }

    private void SetShort(object sender, RoutedEventArgs e) => _app.AreNamesShort = Short.IsChecked == true;
    private void Open(object sender, MouseButtonEventArgs e) { if (Chosen is { } lamp) new LampWindow(_line, lamp) { Owner = Window.GetWindow(this) }.ShowDialog(); }
    private async void Blink(object sender, RoutedEventArgs e) { if (Chosen is { } lamp) Status.Text = await _line.Blink(lamp.Group); }
    private void Remove(object sender, RoutedEventArgs e)
    {
        if (Chosen is not { } lamp) return;
        _line.Remove(lamp);
        Status.Text = $"Lamp {lamp.Number} removed";
    }
}
