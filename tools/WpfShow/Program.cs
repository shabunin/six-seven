using System.Windows;
using System.Windows.Controls;

// Shows the scenes of the probe in a window, on Avalonia. --close 5 closes it after that many seconds.
return Portable.Windows.On.AvaloniaHost.Run(() =>
{
    var app = new Application();
    var tabs = new TabControl();
    foreach (var (name, make) in Scenes.All)
    {
        var v = make();
        var content = v as UIElement ?? new Holder(v);
        tabs.Items.Add(new TabItem { Header = name, Content = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto } });
    }
    var w = new Window { Title = "WPF on every system", Width = 640, Height = 480, Content = tabs, WindowStartupLocation = WindowStartupLocation.CenterScreen };
    if (Array.IndexOf(args, "--close") is >= 0 and var at)
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(double.Parse(args[at + 1])) };
        timer.Tick += (_, _) => w.Close();
        timer.Start();
    }
    if (args.Contains("--say")) w.ContentRendered += (_, _) => Console.WriteLine($"{w.Left},{w.Top} {w.ActualWidth}x{w.ActualHeight}");
    return app.Run(w);
});

sealed class Holder(System.Windows.Media.Visual v) : FrameworkElement
{
    protected override int VisualChildrenCount => 1;
    protected override System.Windows.Media.Visual GetVisualChild(int index) => v;
    protected override void OnInitialized(EventArgs e) { base.OnInitialized(e); AddVisualChild(v); }
    protected override Size MeasureOverride(Size available) => new(400, 260);
}
