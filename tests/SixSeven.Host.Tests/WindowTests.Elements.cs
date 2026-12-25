using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SkiaSharp;

namespace SixSeven.Host.Tests;

// The library with the elements on its own: one page with all of them, in every theme. The page is in an app for .NET Framework.
public sealed partial class WindowTests
{
    private static readonly Lazy<Assembly> ExtendedPages = new(() =>
    {
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../..", "ExtendedPages", "debug"));
        var app = Directory.CreateTempSubdirectory("six-elements-").FullName;
        foreach (var f in Directory.GetFiles(folder, "*.dll")) File.Copy(f, Path.Combine(app, Path.GetFileName(f)));
        File.WriteAllText(Path.Combine(app, "AddInManifest.xml"), """<Knxapp AppId="ExtendedPages" AddInAssembly="ExtendedPages.dll" />""");
        var package = AppPackage.Open(app);
        OldFramework.Prepare(package);
        return new AppLoadContext(package).LoadFromAssemblyPath(package.Assembly);
    });

    /// <summary>The points of an element as they are on the screen.</summary>
    private static SKBitmap PointsOf(FrameworkElement e, Window w)
    {
        using var all = SKBitmap.Decode(Picture(w));
        var at = e.TranslatePoint(new Point(), (UIElement)w.Content);
        // The size need not be a whole number: that depends on the font of the system. Each edge is drawn at the point that is nearest.
        var (left, top) = ((int)Math.Round(at.X), (int)Math.Round(at.Y));
        var part = new SKBitmap((int)Math.Round(at.X + e.ActualWidth) - left, (int)Math.Round(at.Y + e.ActualHeight) - top);
        for (var y = 0; y < part.Height; y++)
            for (var x = 0; x < part.Width; x++) part.SetPixel(x, y, all.GetPixel(left + x, top + y));
        return part;
    }

    /// <summary>How much the upper half of an element differs from the lower one. An element is flat when they are the same, with a frame or without.</summary>
    private static int RiseOf(FrameworkElement e, Window w, int left = 5)
    {
        using var points = PointsOf(e, w);
        int Far(int y)
        {
            var (a, b) = (points.GetPixel(left, y), points.GetPixel(left, points.Height - 1 - y));
            return Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue);
        }
        return Enumerable.Range(0, points.Height / 2).Max(Far);
    }

    /// <summary>What is a button looks like one: in one theme either all of them stand out or none does.</summary>
    private static void AreAlike(UserControl page, Window w)
    {
        FrameworkElement Part(string name) => (FrameworkElement)page.FindName(name);
        bool StandsOut(FrameworkElement e, int left = 5) => RiseOf(e, w, left) > 30;
        var (plain, ok, choice, arrow) = (Part("Plain"), Part("Ok"), Part("Choice"), Below(Part("Count")).OfType<RepeatButton>().First());

        // The buttons of the library are the ones of the theme.
        Assert.Equal(plain.ActualHeight, ok.ActualHeight);
        Assert.InRange(Math.Abs(RiseOf(plain, w) - RiseOf(ok, w)), 0, 25);
        // A box to choose from is one too, or it is a field that has such a button at its end.
        Assert.Equal(StandsOut(plain), StandsOut(choice) || StandsOut(Below(choice).OfType<Relief>().Single(r => r.Name == "O"), 3));
        Assert.Equal(StandsOut(plain), StandsOut(arrow, 3));

        // One sees what is on, what cannot be used and what is chosen.
        Assert.True(Unlike(Part("Try"), Part("Mode"), w), "A tool that is on looks like one that is off");
        Color Ink(FrameworkElement e) => ((SolidColorBrush)Below(e).OfType<TextBlock>().First().Foreground).Color;
        Assert.NotEqual(Ink(ok), Ink(Part("Faded")));

        // What stands in one row is of one height.
        Assert.Equal(Part("Empty").ActualHeight, Part("Count").ActualHeight);
        foreach (var name in new[] { "Try", "Mode", "Off" }) Assert.Equal(Part("Try").ActualHeight, Part(name).ActualHeight);
    }

    /// <summary>Whether two elements have other grounds, looked at beside their frames, where there is no text.</summary>
    private static bool Unlike(FrameworkElement a, FrameworkElement b, Window w)
    {
        using var one = PointsOf(a, w);
        using var other = PointsOf(b, w);
        return Enumerable.Range(0, Math.Min(one.Height, other.Height)).Any(y => one.GetPixel(4, y) is var p && other.GetPixel(4, y) is var q
            && Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue) > 12);
    }

    /// <summary>A page of the app with the elements, in a window over the program.</summary>
    private void OnPage(string name, Action<UserControl, Window> work)
    {
        var page = (UserControl)Activator.CreateInstance(ExtendedPages.Value.GetType("ExtendedPages." + name, true)!)!;
        var w = new Window { Content = page, SizeToContent = SizeToContent.WidthAndHeight, Owner = _frame, Left = 40, Top = 40 };
        w.Show();
        Settle();
        try { work(page, w); }
        finally { w.Close(); }
    }

    [Theory, MemberData(nameof(EveryTheme))]
    public void Every_theme_dresses_all_elements(string skin, string shade)
    {
        Prefer(("Theme", skin), ("Shade", shade));
        With(() => OnPage("Everything", (page, w) => Reading(NameOf(skin, shade), seen =>
        {
            seen(w, "elements");
            AreAlike(page, w);
            ((TabControl)page.FindName("Pages")).SelectedIndex = 1;
            Settle();
            seen(w, "elements-table");
            ((ButtonBase)page.FindName("News")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
            var notices = (WorkBench.Extended.NoticeBar)page.FindName("Notices");
            Assert.Equal((4, 4), (notices.Notices!.Count, notices.Shown.Count));
            seen(w, "elements-notices");
            notices.Notices.CloseAll();
            var quick = (Control)page.FindName("Quick");
            ((ButtonBase)page.FindName("Anything")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
            Assert.Equal(Visibility.Visible, quick.Visibility);
            seen(w, "elements-quick");
        })));
    }

    /// <summary>The same for the elements of WPF alone: apps that know nothing of our library are made of them.</summary>
    [Theory, MemberData(nameof(EveryTheme))]
    public void Every_theme_dresses_the_usual_elements(string skin, string shade)
    {
        Prefer(("Theme", skin), ("Shade", shade));
        With(() => OnPage("Usual", (page, w) => Reading(NameOf(skin, shade), seen =>
        {
            var tabs = (TabControl)page.FindName("Pages");
            foreach (var (tab, name) in new[] { (0, "usual"), (1, "usual-list"), (2, "usual-date") })
            {
                tabs.SelectedIndex = tab;
                Settle();
                seen(w, name);
            }
            FrameworkElement Part(string name) => (FrameworkElement)page.FindName(name);

            // All buttons are of one kind. The shades of two differ a little when one is a point higher.
            foreach (var name in new[] { "Up", "Again" }) Assert.InRange(Math.Abs(RiseOf(Part("Push"), w) - RiseOf(Part(name), w)), 0, 30);
            Assert.True(Unlike(Part("Up"), Part("Down"), w), "A button that is down looks like one that is up");

            // What stands in a toolbar is on one line.
            var bar = Below(page).OfType<ToolBar>().First();
            var middles = Below(bar).Where(e => e is TextBlock or TextBoxBase).Cast<FrameworkElement>().Where(e => e.IsVisible)
                .Select(e => (Text: e is TextBlock t ? t.Text : ((TextBox)e).Text, Middle: MiddleOf(e))).ToList();
            Assert.Equal(["Bold", "Delete", "Grid", "New", "Slanted", "Something", "100 %"], middles.Select(m => m.Text).Order(StringComparer.OrdinalIgnoreCase).OrderBy(t => t.StartsWith('1')));
            Assert.True(middles.Max(m => m.Middle) - middles.Min(m => m.Middle) <= 1.5, string.Join(", ", middles));
            double MiddleOf(FrameworkElement e)
            {
                var line = e is TextBox box ? new Rect(box.GetRectFromCharacterIndex(0).TopLeft, box.GetRectFromCharacterIndex(0).BottomRight) : new Rect(e.RenderSize);
                return e.TranslatePoint(new Point(0, line.Top + line.Height / 2), bar).Y;
            }

            // A page is of one colour, however its tab shines, and it is the one that the text of the page was made for.
            using var all = PointsOf(tabs, w);
            var ground = Enumerable.Range(0, 20).Select(i => all.GetPixel(all.Width - 12, all.Height - 12 - 20 * i)).Distinct().ToList();
            Assert.Single(ground);
        })));
    }

    /// <summary>In one theme the tab that is seen is dark. Its name and its icon are light then, and nothing else is, for the letters of a tab go down to its page.</summary>
    [Fact]
    public void A_dark_tab_has_light_letters_and_its_page_has_not()
    {
        Prefer(("Theme", "droplet"));
        With(() =>
        {
            static (TabItem Tab, TextBlock Name, WorkBench.Extended.Glyph Icon, TextBlock Page) One(string name)
            {
                var (word, icon, page) = (new TextBlock { Text = name }, new WorkBench.Extended.Glyph { Source = WorkBench.Extended.Icons.Device, Width = 15, Height = 15 }, new TextBlock { Text = "Words of the page" });
                return (new TabItem { Header = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, word } }, Content = page }, word, icon, page);
            }
            var (first, second) = (One("First"), One("Second"));
            var tabs = new TabControl { Width = 300, Height = 200, Items = { first.Tab, second.Tab } };
            var w = new Window { Content = tabs, SizeToContent = SizeToContent.WidthAndHeight, Owner = _frame, Left = 40, Top = 40 };
            w.Show();
            Settle();
            static Color Ink(TextBlock of) => ((SolidColorBrush)of.Foreground).Color;
            static Color Line(WorkBench.Extended.Glyph of) => ((SolidColorBrush)((DrawingGroup)((DrawingImage)((Image)of.Child).Source).Drawing).Children.OfType<GeometryDrawing>().First(d => d.Pen != null).Pen.Brush).Color;
            var text = Theme.Colours["Text"];
            Assert.Equal((Colors.White, Colors.White, text), (Ink(first.Name), Line(first.Icon), Ink(first.Page)));
            Assert.NotEqual(Colors.White, Ink(second.Name));
            Assert.NotEqual(Colors.White, Line(second.Icon));

            tabs.SelectedIndex = 1;
            Settle();
            Assert.Equal((Colors.White, Colors.White, text), (Ink(second.Name), Line(second.Icon), Ink(second.Page)));
            Assert.NotEqual(Colors.White, Ink(first.Name));
            Assert.NotEqual(Colors.White, Line(first.Icon));

            // Another theme has pale tabs, and there all is as usual again.
            Wear("pearl", "Light");
            Assert.Equal((Theme.Colours["Text"], Theme.Colours["Text"]), (Ink(second.Name), Ink(second.Page)));
            Assert.NotEqual(Colors.White, Line(second.Icon));
            w.Close();
        });
    }

    /// <summary>The two arrows beside a number are one round button in that theme. They do what they do everywhere.</summary>
    [Theory, InlineData("droplet"), InlineData("workbench")]
    public void The_arrows_beside_a_number_count(string skin)
    {
        Prefer(("Theme", skin));
        With(() => OnPage("Everything", (page, w) =>
        {
            var count = (WorkBench.Extended.NumberBox)page.FindName("Count");
            var (more, less) = (Below(count).OfType<RepeatButton>().First(), Below(count).OfType<RepeatButton>().Last());
            count.Value = 5;
            Settle();
            Click(more);
            Assert.Equal(6, count.Value);
            Click(less);
            Click(less);
            Assert.Equal(4, count.Value);
            // Both are seen, one above the other, and the box is as wide as it was.
            Assert.True(more.ActualWidth >= 10 && more.ActualHeight >= 8 && less.TranslatePoint(new Point(), count).Y > more.TranslatePoint(new Point(), count).Y);
            Assert.True(Below(count).OfType<TextBox>().Single().ActualWidth > 40);
        }));
    }
}
