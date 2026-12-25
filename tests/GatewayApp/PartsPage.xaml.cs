using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Threading;
using GatewayParts;

namespace GatewayApp;

public partial class PartsPage : UserControl
{
    private const string Names = """xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" """;

    public static string Copy { get; } = Mark.Of(typeof(PartsPage));

    public PartsPage()
    {
        InitializeComponent();
        // Markup that is read while the app runs, with the name of the library and with the address that stands for it.
        Text.Content = XamlReader.Parse($$"""<StackPanel {{Names}} xmlns:p="clr-namespace:GatewayParts;assembly=GatewayParts"><p:Level Value="50" /><TextBlock Text="{x:Static p:Mark.Copy}" /></StackPanel>""");
        Address.Content = XamlReader.Load(new MemoryStream(Encoding.UTF8.GetBytes($$"""<TextBlock {{Names}} xmlns:p="http://gateway.example/parts" Text="{x:Static p:Mark.Copy}" />""")));
        Sign.Content = XamlReader.Parse($$"""<p:SignText {{Names}} xmlns:p="clr-namespace:GatewayParts;assembly=GatewayParts" Sign="on" />""");
        Plain.Content = System.Xaml.XamlServices.Parse("""<Thing xmlns="clr-namespace:GatewayParts;assembly=GatewayParts" />""");
        Page.Content = ((Page)Application.LoadComponent(new Uri("/GatewayParts;component/About.xaml", UriKind.Relative))).Content;
        // The templates of these are filled when no code of the app is on the way.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Things.ItemsSource = new[] { new Thing(), new Thing() });
    }
}

internal sealed class InnerConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Mark.Of(GetType());
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

internal static class InnerMark
{
    public static string Copy => Mark.Of(typeof(InnerMark));
}
