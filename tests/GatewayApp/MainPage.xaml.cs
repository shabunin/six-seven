using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk.Project;

namespace GatewayApp;

public partial class MainPage : UserControl
{
    private readonly App _app;

    internal MainPage(App app, Device device)
    {
        _app = app;
        InitializeComponent();
        Heading.Text = $"Gateway {device.IndividualAddressString} in {app.Context.Project.Name}";
        var line = new Line(app, device);
        General.Content = new GeneralPage(app, device, line);
        Lamps.Content = new LampsPage(app, line);
        Groups.Content = new GroupsPage(line);
        Service.Content = new ServicePage(app, line);
    }

    private void ShowParts(object sender, RoutedEventArgs e) => Parts.Content = new PartsPage();

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        if (VisualParent == null && _app.FailsAtEnd) throw new InvalidOperationException("The page could not go.");
    }
}
