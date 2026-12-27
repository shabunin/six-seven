using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SixSeven.Tui;
using Key = SixSeven.Tui.Key;

namespace SixSeven.Terminal.Tests;

public sealed class Elements(Terminal terminal)
{
    [Fact]
    public void ALetterIsACell()
    {
        var (one, wide, high) = terminal.Get(() =>
        {
            FormattedText Of(string s, double size) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, Brushes.Black, .125);
            return (Of("abcde", 11).Width, Of("漢字", 30).Width, Of("abcde", 40).Height);
        });
        Assert.Equal(5 * 8, one);
        Assert.Equal(4 * 8, wide);
        Assert.Equal(16, high);
    }

    /// <summary>Whatever size is asked for, and in whatever way, a letter takes one cell. Otherwise the next element stands on the end of the text.</summary>
    [Fact]
    public void TextOfAnySizeTakesACellForEachLetter()
    {
        TextBlock[] all = null!;
        var w = terminal.Show(() =>
        {
            var style = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.FontSizeProperty, 11.0) } };
            var named = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.FontSizeProperty, new DynamicResourceExtension("Small")) } };
            var direct = new TextBlock();
            direct.SetResourceReference(TextBlock.FontSizeProperty, "Small");
            all = [new(), new() { FontSize = 12 }, new() { FontSize = 30 }, new() { Style = style }, new() { Style = named }, direct];
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Resources = { ["Small"] = 10.0 } };
            foreach (var t in all) { t.Text = "Download required"; t.HorizontalAlignment = HorizontalAlignment.Left; panel.Children.Add(t); }
            var inherited = new TextBlock { Text = "Download required", HorizontalAlignment = HorizontalAlignment.Left };
            all = [.. all, inherited];
            panel.Children.Add(new ContentControl { FontSize = 12, Content = inherited });
            return panel;
        });
        terminal.Until("Download required");
        var widths = terminal.Get(() => all.Select(t => (t.FontSize, t.ActualWidth)).ToArray());
        terminal.Close(w);
        Assert.All(widths, t => Assert.Equal((16, 17 * 8), t));
    }

    [Fact]
    public void ElementsStandOnWholeCells()
    {
        var w = terminal.Show(() => new StackPanel
        {
            Margin = new(3, 5, 7, 9),
            Children =
            {
                new TextBlock { Text = "One", Margin = new(5) }, new Button { Content = "Two", Padding = new(3), Margin = new(13, 11, 2, 1), HorizontalAlignment = HorizontalAlignment.Left },
                new Border { BorderThickness = new(1), BorderBrush = Brushes.Gray, Padding = new(6), Child = new TextBox { Text = "Three" } },
            },
        });
        terminal.Until("Three");
        var off = terminal.Get(() =>
        {
            var found = new List<string>();
            void Look(DependencyObject o)
            {
                if (o is FrameworkElement { IsVisible: true } e && e.TranslatePoint(default, w) is var p && (Math.Abs(p.X % 8) > .01 || Math.Abs(p.Y % 16) > .01)) found.Add($"{e.GetType().Name} at {p}");
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Look(VisualTreeHelper.GetChild(o, i));
            }
            Look(w);
            return found;
        });
        terminal.Close(w);
        Assert.Empty(off);
    }

    [Fact]
    public void LightProgramsAreDark()
    {
        var w = terminal.Show(static () => new TextBlock { Text = "Letters", Background = Brushes.White, Foreground = Brushes.Black });
        var (x, y) = terminal.Find("Letters");
        var cell = terminal.Screen.Canvas[x, y];
        var (ground, ink) = (Shades.Rgb(cell.Style.Bg), Shades.Rgb(cell.Style.Fg));
        terminal.Close(w);
        Assert.True(Shades.Luminance(ground.R, ground.G, ground.B) < .1 && Shades.Luminance(ink.R, ink.G, ink.B) > .6, $"{ink} on {ground}");
    }

    /// <summary>A program with a dark look of its own is not turned around, and its colours take the place of those of the theme.</summary>
    [Fact]
    public void DarkProgramsStayAsTheyAre()
    {
        var key = new ComponentResourceKey(typeof(Control), "T.Button");
        var w = terminal.Show(() => new Button { Content = "Go", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        var (x, y) = terminal.Find("Go");
        try
        {
            terminal.Do(() =>
            {
                Application.Current.Resources[key] = new SolidColorBrush(Color.FromRgb(0x00, 0x5F, 0x87));
                Portable.Look.Set(new() { IsLight = false, Colours = new Dictionary<int, int> { [5] = 0x221F1E, [8] = 0xE0DCDA } });
            });
            // One of the colours that a terminal with 256 of them has.
            terminal.Until(_ => Shades.Rgb(terminal.Screen.Canvas[x, y].Style.Bg) is { R: 0x00, G: 0x5F, B: 0x87 }, "The dark button");
        }
        finally
        {
            terminal.Do(() => { Application.Current.Resources.Remove(key); Portable.Look.Set(new()); });
            terminal.Close(w);
        }
    }

    [Fact]
    public void BoxesAreTickedWithTheMouse()
    {
        CheckBox box = null!;
        RadioButton dim = null!;
        var w = terminal.Show(() => new StackPanel { Children = { (box = new CheckBox { Content = "Active" }), new RadioButton { Content = "Switch", IsChecked = true }, (dim = new RadioButton { Content = "Dim" }) } });
        terminal.Until("[ ] Active");
        terminal.Until("(•) Switch");
        terminal.Click("Active");
        terminal.Click("( ) Dim");
        terminal.Until("[✓] Active");
        terminal.Until("(•) Dim");
        terminal.Until("( ) Switch");
        Assert.True(terminal.Get(() => box.IsChecked == true && dim.IsChecked == true));
        terminal.Close(w);
    }

    /// <summary>Two clicks on the same cell are one double click. On the cell beside it that is another click.</summary>
    [Fact]
    public void ADoubleClickIsHeard()
    {
        var heard = 0;
        ListBox list = null!;
        var w = terminal.Show(() =>
        {
            list = new ListBox { Items = { "Kitchen", "Hall" } };
            list.MouseDoubleClick += (_, _) => heard++;
            return list;
        });
        terminal.Until("Hall");
        terminal.Click("Hall");
        terminal.Click("Hall");
        terminal.Until(_ => terminal.Get(() => heard) == 1, "The double click");
        Assert.Equal("Hall", terminal.Get(() => list.SelectedItem));
        terminal.Click("Kitchen");
        terminal.Click("Kitchen", 2);
        terminal.Until(_ => terminal.Get(() => Equals(list.SelectedItem, "Kitchen")), "The other line");
        Assert.Equal(1, terminal.Get(() => heard));
        terminal.Close(w);
    }

    [Fact]
    public void TextIsTypedWhereTheCursorIs()
    {
        TextBox box = null!;
        var w = terminal.Show(() => new StackPanel { Children = { (box = new TextBox { Text = "Kitchen", Width = 160, HorizontalAlignment = HorizontalAlignment.Left }) } });
        // The cursor goes before the letter that is clicked.
        terminal.Click("Kitchen", 4);
        terminal.Until(_ => terminal.Screen.Cursor == (4, 1), "The cursor");
        terminal.Type("e-");
        terminal.Until("Kitce-hen");
        terminal.Press(Key.End);
        terminal.Press(Key.Backspace);
        terminal.Until("Kitce-he");
        terminal.Screen.Send(new KeyEvent(Key.Char, "a", KeyMods.Ctrl));
        terminal.Type("Я");
        terminal.Until(static rows => rows[1].Trim() == "Я", "The new text");
        // Letters of other alphabets are on no key, and the Russian ones on the keys of the English ones.
        terminal.Type("ß");
        terminal.Until("Яß");
        Assert.Equal("Яß", terminal.Get(() => box.Text));
        terminal.Screen.Send(new KeyEvent(Key.Char, "ф", KeyMods.Ctrl));
        terminal.Screen.Send(new KeyEvent(Key.Char, "с", KeyMods.Ctrl));
        terminal.Until(_ => terminal.Screen.Copied == "Яß", "The copied text");
        terminal.Close(w);
    }

    [Fact]
    public void AMenuOpensBelowItsName()
    {
        var chosen = "";
        var w = terminal.Show(() =>
        {
            var open = new MenuItem { Header = "_Open…", InputGestureText = "Ctrl+O" };
            open.Click += (_, _) => chosen = "open";
            var kinds = new MenuItem { Header = "_Kind", Items = { new MenuItem { Header = "Table", IsChecked = true }, new MenuItem { Header = "List" } } };
            return new DockPanel { LastChildFill = false, Children = { new Menu { VerticalAlignment = VerticalAlignment.Top, Items = { new MenuItem { Header = "_File", Items = { open, new Separator(), kinds } } } } } };
        });
        var (_, bar) = terminal.Find("File");
        terminal.Click("File");
        var (x, y) = terminal.Find("Open…");
        Assert.Equal(bar + 1, y);
        Assert.Contains("───", terminal.Screen.Text.Split('\n')[y + 1]);
        terminal.Click("Kind");
        var (right, beside) = terminal.Find("✓ Table");
        Assert.True(right > x && beside == terminal.Find("Kind").Y);
        terminal.Click("Open…");
        terminal.Gone("Open…");
        Assert.Equal("open", terminal.Get(() => chosen));
        terminal.Close(w);
    }

    [Fact]
    public void ATableHasItsHeadsAboveTheCells()
    {
        DataGrid grid = null!;
        var w = terminal.Show(() => grid = new DataGrid
        {
            AutoGenerateColumns = false, CanUserAddRows = false, ItemsSource = Enumerable.Range(1, 60).Select(static i => new { Address = $"1.1.{i}", Name = $"Dimmer {i}", Room = $"Room {i}" }).ToList(),
            Columns =
            {
                new DataGridTextColumn { Header = "Address", Binding = new System.Windows.Data.Binding("Address") }, new DataGridTextColumn { Header = "Name", Binding = new System.Windows.Data.Binding("Name"), Width = new(1, DataGridLengthUnitType.Star) },
                new DataGridTextColumn { Header = "Room", Binding = new System.Windows.Data.Binding("Room"), Width = 77 },
            },
        });
        // The widths are found step by step.
        terminal.Until(static rows => rows[1].IndexOf("Name", StringComparison.Ordinal) is > 8 and var name && name == rows[2].IndexOf("Dimmer 1", StringComparison.Ordinal)
            && rows[1].IndexOf("Room", StringComparison.Ordinal) is > 60 and var room && room == rows[2].IndexOf("Room 1", StringComparison.Ordinal), "The heads above the cells");
        terminal.Click("Dimmer 3");
        terminal.Screen.Send(new MouseEvent(MouseKind.Wheel, 20, 10, WheelDelta: -3));
        terminal.Gone("Dimmer 1 ");
        terminal.Press(Key.End, KeyMods.Ctrl);
        terminal.Until("Dimmer 60");
        Assert.Equal(59, terminal.Get(() => grid.SelectedIndex));
        terminal.Close(w);
    }

    /// <summary>A column has whole cells, so it is a little wider than it has to be. When a longer text comes, it gets wider all the same.</summary>
    [Fact]
    public void AColumnGrowsWithItsCells()
    {
        var rows = new ObservableCollection<string[]>();
        var w = terminal.Show(() =>
        {
            static DataGridTextColumn Column(int at, DataGridLength width) => new() { Header = $"{at}", Binding = new Binding($"[{at}]"), Width = width };
            return new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, ItemsSource = rows, Columns = { Column(0, DataGridLength.SizeToCells), Column(1, DataGridLength.Auto), Column(2, new(1, DataGridLengthUnitType.Star)) } };
        });
        // The columns have their first widths before there is anything in them.
        terminal.Until(static r => r[1].Contains('2'), "The heads");
        foreach (var row in new string[][] { ["12:30", "1/1/2", "Lamp"], ["12:30:15", "11/7/255", "Blind"] })
        {
            terminal.Do(() => rows.Add(row));
            terminal.Until(r => r.Any(line => row.All(line.Contains)), string.Join(", ", row));
        }
        terminal.Close(w);
    }

    [Fact]
    public void PicturesHaveFourPointsInACell()
    {
        var w = terminal.Show(static () =>
        {
            // Left red and right blue, two cells wide and one high.
            var points = new byte[16 * 16 * 4];
            for (var i = 0; i < points.Length; i += 4) (points[i + (i / 4 % 16 < 4 ? 2 : 0)], points[i + 3]) = (255, 255);
            return new Image { Source = BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgra32, null, points, 64), Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        });
        var rows = terminal.Until(static rows => rows[1].Length > 0 && rows[1][0] is '▌' or '▐', "Half a cell");
        var cell = terminal.Screen.Canvas[0, 1];
        var (a, b) = (Shades.Rgb(cell.Style.Fg), Shades.Rgb(cell.Style.Bg));
        terminal.Close(w);
        var (left, right) = rows[1][0] == '▌' ? (a, b) : (b, a);
        Assert.True(left.R > 200 && left.B < 60 && right.B > 200 && right.R < 60, $"{left} and {right}");
    }

    [Fact]
    public void AFrameHasLines()
    {
        var w = terminal.Show(static () => new GroupBox { Header = "Device", Width = 160, Height = 80, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Content = new TextBlock { Text = "Inside" } });
        var rows = terminal.Until("Inside");
        terminal.Close(w);
        Assert.Equal("┌─Device───────────┐", rows[1]);
        Assert.Equal("│Inside            │", rows[2]);
        Assert.Equal("└──────────────────┘", rows[5]);
    }
}

/// <summary>Documents as printed pages have them, in a terminal.</summary>
public sealed class Documents(Terminal terminal)
{
    [Fact]
    public void TextInGlyphsIsShownAndFound()
    {
        DocumentViewer viewer = null!;
        var w = terminal.Show(() =>
        {
            var document = new System.Windows.Documents.FixedDocument();
            for (var n = 1; n <= 3; n++)
            {
                var page = new System.Windows.Documents.FixedPage { Width = 400, Height = 200 };
                // Markup names the font by its file; in a terminal that is the font of the terminal.
                Assert.True(new Typeface("Segoe UI").TryGetGlyphTypeface(out var face));
                page.Children.Add(new System.Windows.Documents.Glyphs { FontUri = face.FontUri, UnicodeString = $"Line 1.{n}", FontRenderingEmSize = 16, Fill = Brushes.Black, OriginX = 16, OriginY = 32 });
                var content = new System.Windows.Documents.PageContent();
                ((System.Windows.Markup.IAddChild)content).AddChild(page);
                document.Pages.Add(content);
            }
            return viewer = new DocumentViewer { Document = document, ToolTip = new TextBlock { Text = "A tip in an element" } };
        });
        terminal.Until("Line 1.1");
        terminal.Do(() => viewer.Find());
        for (var i = 0; i < 50 && !terminal.Get(() => System.Windows.Input.Keyboard.FocusedElement is TextBox); i++) Thread.Sleep(100);
        terminal.Type("Line 1.3");
        terminal.Press(Key.Enter);
        // The page shows it, above the box of the search, which has it too.
        terminal.Until(rows => rows.Take(rows.Length - 2).Any(r => r.Contains("Line 1.3")), "the third page");
        Assert.True(terminal.Get(() => viewer.MasterPageNumber) >= 2);
        // A tip that is an element: the theme of the terminal had a style for tips that WPF does not take.
        terminal.Do(() => ToolTipService.SetInitialShowDelay(viewer, 0));
        terminal.Screen.Send(new MouseEvent(MouseKind.Move, 60, 12));
        terminal.Until("A tip in an element");
        terminal.Close(w);
    }
}
