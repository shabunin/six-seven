using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using Color = System.Drawing.Color;

namespace GatewayApp;

/// <summary>The settings of the gateway. Most fields lead straight to its parameters. The others only show what was there when the page opened.</summary>
public partial class GeneralPage : UserControl
{
    private readonly App _app = null!;
    private readonly Device _device = null!;
    private readonly Line _line = null!;

    public GeneralPage() => InitializeComponent();
    internal GeneralPage(App app, Device device, Line line) : this()
    {
        (_app, _device, _line) = (app, device, line);
        NameBox.DataContext = line.Setting("name");
        OperationBox.DataContext = line.Setting("operation");
        OperationBox.ItemsSource = ((ParameterTypeRestriction)line.Setting("operation").ParameterRef.Parameter.ParameterType).Enumerations;
        Fade.DataContext = line.Setting("fade1");
        Show();
    }

    private void Show()
    {
        Emergency.IsChecked = _line.Setting("emergency").Value is 1u;
        var light = ((Color)_line.Setting("light").Value!).ToArgb();
        foreach (var one in Lights.Children.Cast<RadioButton>()) one.IsChecked = ColorOf(one).ToArgb() == light;
    }

    private static Color ColorOf(RadioButton light) => System.Drawing.ColorTranslator.FromHtml((string)light.Tag);
    private void SetLight(object sender, RoutedEventArgs e)
    {
        var color = ColorOf((RadioButton)e.OriginalSource);
        if (((Color)_line.Setting("light").Value!).ToArgb() != color.ToArgb()) _line.Setting("light").Value = color;
    }

    private void SetEmergency(object sender, RoutedEventArgs e) => _line.Setting("emergency").Value = Emergency.IsChecked == true ? 1u : 0u;
    private void ShowGroups(object sender, RoutedEventArgs e) { using var w = new GroupsWindow(_app.Context.Project, _device); w.ShowDialog(); }

    private void Restore(object sender, RoutedEventArgs e)
    {
        // As some apps do, it says that it is at work, and asks something all the same.
        Mouse.OverrideCursor = Cursors.Wait;
        try { if (_app.Context.DialogService.ShowMessageBox("Restore the defaults of this gateway?", "Gateway", MessageBoxButton.YesNo, MessageBoxImage.Question, ModalScope.Application) != MessageBoxResult.Yes) return; }
        finally { Mouse.OverrideCursor = null; }
        using (var step = _app.Context.Project.UndoManager.OpenMarker("Defaults of the gateway"))
        {
            (_line.Setting("name").Value, _line.Setting("operation").Value, _line.Setting("emergency").Value) = ("Gateway", 0u, 0u);
            (_line.Setting("light").Value, _line.Setting("fade1").Value) = (Color.FromArgb(0, 0xCC, 0x66), (byte)2);
            step.Commit();
        }
        Show();
    }
}
