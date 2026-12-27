using System.Windows;
using System.Windows.Controls;

namespace GatewayApp;

/// <summary>A password, and things that go wrong in apps or take long.</summary>
public partial class ServicePage : UserControl
{
    private readonly App _app = null!;
    private readonly Line _line = null!;

    public ServicePage() => InitializeComponent();
    internal ServicePage(App app, Line line) : this()
    {
        (_app, _line) = (app, line);
        Chart.Of(line);
    }

    private void SetPassword(object sender, RoutedEventArgs e) =>
        Said.Text = PasswordField.Password.Length < 4 ? "A password has at least 4 characters" : "The password is set";
    private void ShowManual(object sender, RoutedEventArgs e) => Said.Text = "There is no manual yet";

    private async void CountSlowly(object sender, RoutedEventArgs e)
    {
        for (var n = 1; n <= 20; n++)
        {
            Said.Text = $"Counting, {n} of 20";
            await Task.Delay(150);
        }
        Said.Text = "Counted";
    }

    /// <summary>The project changes when the button is long done, and from another thread.</summary>
    private void ChangeLater(object sender, RoutedEventArgs e) => Task.Run(async () =>
    {
        await Task.Delay(800);
        _line.Setting("name").Value = "Changed later";
    });

    /// <summary>Long work comes to its end on another thread, and says so there.</summary>
    private void SayLater(object sender, RoutedEventArgs e) => Task.Run(async () =>
    {
        await Task.Delay(300);
        var answer = MessageBox.Show("The gateway has started again. Look at its lamps?", "Gateway", MessageBoxButton.YesNo, MessageBoxImage.Question);
        await Dispatcher.InvokeAsync(() => Said.Text = $"The answer was {answer}");
    });

    private async void AskOther(object sender, RoutedEventArgs e) => Said.Text = await _line.AskOther();
    private void MakeMistake(object sender, RoutedEventArgs e) => throw new InvalidOperationException("The app has made a mistake.");
    /// <summary>It hangs for some seconds, or until a test has seen enough of that.</summary>
    private void Hang(object sender, RoutedEventArgs e)
    {
        if (AppContext.GetData("GatewayApp.GoesOn") is ManualResetEventSlim goesOn) goesOn.Wait(60000); else Thread.Sleep(6000);
        Said.Text = "Awake again";
    }
    private void SetFails(object sender, RoutedEventArgs e) => _app.FailsAtEnd = Fails.IsChecked == true;
}
