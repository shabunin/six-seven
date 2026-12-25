using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace Gallery;

public partial class MainWindow : Window
{
    private readonly Model _model = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _model;
        Pages.Items.Add(new TabItem { Header = "_Ribbon", Content = RibbonScene.Make() });
        Pages.Items.Add(new TabItem { Header = "Document _viewer", Content = new DocumentViewer { Document = Report() } });
    }

    /// <summary>Pages as a printed report has them.</summary>
    private static FixedDocument Report()
    {
        var document = new FixedDocument();
        for (var n = 1; n <= 3; n++)
        {
            var page = new FixedPage { Width = 480, Height = 320, Background = Brushes.White };
            void Put(UIElement e, double left, double top) { FixedPage.SetLeft(e, left); FixedPage.SetTop(e, top); page.Children.Add(e); }
            // A title in glyphs, as printed pages have it: that is the text that the viewer can find.
            if (new Typeface("Segoe UI").TryGetGlyphTypeface(out var face))
                page.Children.Add(new Glyphs { FontUri = face.FontUri, UnicodeString = $"Line 1.{n}", FontRenderingEmSize = 22, Fill = Brushes.Black, OriginX = 40, OriginY = 52 });
            Put(new TextBlock { Text = "Devices, group addresses and parameters of the line, as a printed report has them.", TextWrapping = TextWrapping.Wrap, Width = 400 }, 40, 80);
            Put(new Border { Width = 400, Height = 120, BorderBrush = Brushes.SteelBlue, BorderThickness = new Thickness(1), Child = new TextBlock { Text = $"Page {n} of 3", Margin = new Thickness(8) } }, 40, 140);
            var content = new PageContent();
            ((IAddChild)content).AddChild(page);
            document.Pages.Add(content);
        }
        return document;
    }

    private void NewWindow(object sender, RoutedEventArgs e) => new MainWindow { Title = "Another one" }.Show();
    private void Exit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
    private void Clear(object sender, RoutedEventArgs e) => _model.Telegrams.Clear();
    private void About(object sender, RoutedEventArgs e) => MessageBox.Show(this, "One window in the markup of WPF, drawn by: " + Program.Drawer, "About", MessageBoxButton.OK, MessageBoxImage.Information);

    private void OpenFile(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "ETS projects|*.knxproj|All files|*.*" };
        if (d.ShowDialog(this) == true) MessageBox.Show(this, d.FileName, "Chosen");
    }
}
