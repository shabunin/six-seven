using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Xunit;

namespace SixSeven.Presentation.Tests;

public class Controls
{
    [Fact]
    public void TheAccentColorIsThatOfTheSystem() => Program.Do(() =>
    {
        static uint Argb(Color c) => (uint)c.A << 24 | (uint)c.R << 16 | (uint)c.G << 8 | c.B;
        Assert.Equal(Portable.Accent.Of(5), Argb(SystemColors.AccentColor));
        Assert.Equal(Portable.Accent.Of(8), Argb(SystemColors.AccentColorLight3));
        Assert.Equal(Portable.Accent.Of(2), Argb(SystemColors.AccentColorDark3));
        if (!OperatingSystem.IsWindows()) Assert.Equal(0xFF0078D4u, Argb(SystemColors.AccentColor));
    });

    /// <summary>What Typography turns off is off, although fonts have it on by themselves.</summary>
    [Fact]
    public void LettersStandAsTypographySays() => Program.Do(() =>
    {
        static double Wide(FontFamily font, string text, Action<TextBlock>? how = null)
        {
            var t = new TextBlock { Text = text, FontFamily = font, FontSize = 100 };
            how?.Invoke(t);
            t.Measure(new(9999, 999));
            return t.DesiredSize.Width;
        }
        // Which fonts are there differs from one computer to the next. One that moves A and V together is on each of them.
        var fonts = Fonts.SystemFontFamilies.Where(f => Wide(f, "AVAVAV") < Wide(f, "AAA") + Wide(f, "VVV") - 5).ToList();
        Assert.NotEmpty(fonts);
        foreach (var f in fonts)
            Assert.True(Wide(f, "AVAVAV", t => System.Windows.Documents.Typography.SetKerning(t, false)) > Wide(f, "AVAVAV"), f.Source);
        // Digits for tables, in the fonts that have them.
        foreach (var f in Fonts.SystemFontFamilies.Where(f => f.Source is "Cantarell" or "Adwaita Sans" or "Inter" or "Montserrat"))
            Assert.Equal(Wide(f, "0000", Straight), Wide(f, "1111", Straight), 0.5);
        static void Straight(TextBlock t)
        {
            System.Windows.Documents.Typography.SetKerning(t, false);
            System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        }
    });

    [Fact]
    public void AButtonIsClicked() => Program.Do(() =>
    {
        var clicks = 0;
        var b = new Button { Content = "Go", Width = 80, Height = 30 };
        b.Click += (_, _) => clicks++;
        using var r = new Robot(b);
        Assert.True(r.Window.IsActive);
        var before = r.At(b, 5, 5);
        r.Move(b);
        Assert.True(b.IsMouseOver);
        Robot.Wait(400);
        Assert.NotEqual(before, r.At(b, 5, 5));
        r.Click(b);
        r.Key(Robot.Enter).Key(0x20);
        Assert.Equal(3, clicks);
        b.IsEnabled = false;
        r.Click(b);
        Assert.Equal(3, clicks);
    });

    [Fact]
    public void TextIsTypedSelectedAndCopied() => Program.Do(() =>
    {
        var a = new TextBox { Width = 200 };
        var b = new TextBox { Width = 200, AcceptsReturn = true, Height = 60 };
        using var r = new Robot(new StackPanel { Children = { a, b } });
        r.Click(a).Type("Hello worlt").Key(Robot.Back).Type("d");
        Assert.Equal("Hello world", a.Text);
        Assert.Equal(11, a.CaretIndex);
        r.Hold(Robot.Shift, r => r.Hold(Robot.Ctrl, r => r.Key(Robot.Left)));
        Assert.Equal("world", a.SelectedText);
        r.Key(Robot.Ctrl, 'C').Key(Robot.Tab);
        Assert.True(b.IsKeyboardFocused);
        r.Key(Robot.Ctrl, 'V').Key(Robot.Enter).Key(Robot.Ctrl, 'V');
        Assert.Equal("world\r\nworld", b.Text);
        r.Key(Robot.Ctrl, 'Z');
        Assert.Equal("world\r\n", b.Text);
        r.DoubleClick(a, 10, 8);
        Assert.Equal("Hello ", a.SelectedText);
        r.Type("Привет, ");
        Assert.Equal("Привет, world", a.Text);
    });

    [Fact]
    public void AProgramThatIsBusyStillHearsADoubleClick() => Program.Do(() =>
    {
        var counts = new List<int>();
        var place = new Border { Width = 200, Height = 60, Background = Brushes.White };
        place.MouseLeftButtonDown += (_, e) =>
        {
            counts.Add(e.ClickCount);
            // Longer than the two presses of a double click may be apart.
            if (counts.Count == 1) Thread.Sleep(700);
        };
        using var r = new Robot(place);
        r.DoubleClick(place);
        Assert.Equal([1, 2], counts);
        counts.Clear();
        counts.Add(0);
        r.DoubleClick(place, 20, 20, pause: 600);
        Assert.Equal([0, 1, 1], counts);
    });

    [Fact]
    public void WordsSpelledWrongAreFoundAndCorrected() => Program.Do(() =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || Portable.Spelling.Has(new System.Globalization.CultureInfo("en-US")), "no English dictionary here");
        var lexicon = Path.Combine(Path.GetTempPath(), $"own-{Environment.ProcessId}.lex");
        File.WriteAllText(lexicon, "#LID 1033\nknxgw\n");
        try
        {
            var a = new TextBox { Width = 400, Text = "This sentnce has knxgw in it.", Language = System.Windows.Markup.XmlLanguage.GetLanguage("en-US") };
            SpellCheck.SetIsEnabled(a, true);
            SpellCheck.GetCustomDictionaries(a).Add(new Uri(lexicon));
            using var r = new Robot(a);
            var first = -1;
            for (var i = 0; i < 50 && first < 0; i++)
            {
                Robot.Wait(100);
                first = a.GetNextSpellingErrorCharacterIndex(0, System.Windows.Documents.LogicalDirection.Forward);
            }
            Assert.Equal(5, first);
            Assert.Equal(-1, a.GetNextSpellingErrorCharacterIndex(12, System.Windows.Documents.LogicalDirection.Forward));
            var error = a.GetSpellingError(first)!;
            Assert.Contains("sentence", error.Suggestions);
            error.Correct("sentence");
            Assert.Equal("This sentence has knxgw in it.", a.Text);
            r.Click(a).Key(Robot.End).Type(" Anothr");
            for (var i = 0; i < 50 && a.GetNextSpellingErrorCharacterIndex(0, System.Windows.Documents.LogicalDirection.Forward) < 0; i++) Robot.Wait(100);
            Assert.Equal(31, a.GetNextSpellingErrorCharacterIndex(0, System.Windows.Documents.LogicalDirection.Forward));
            // SIXSEVEN_PICTURES names a folder for a picture of it, to look at.
            if (Environment.GetEnvironmentVariable("SIXSEVEN_PICTURES") is { Length: > 0 } folder)
            {
                Robot.Wait(300);
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)a.ActualWidth, (int)a.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(a);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(bitmap) } };
                using var f = File.Create(Path.Combine(folder, "spelling.png"));
                png.Save(f);
            }
        }
        finally { File.Delete(lexicon); }
    });

    [Fact]
    public void AListOpensAndAChoiceIsMade() => Program.Do(() =>
    {
        var c = new ComboBox { Width = 150, ItemsSource = new[] { "One", "Two", "Three" }, SelectedIndex = 0 };
        using var r = new Robot(c);
        r.Click(c);
        Assert.True(c.IsDropDownOpen);
        Robot.Wait(300); // It slides open.
        var item = (ComboBoxItem)c.ItemContainerGenerator.ContainerFromIndex(2);
        r.Click(item);
        Assert.False(c.IsDropDownOpen);
        Assert.Equal("Three", c.SelectedItem);
        r.Key(Robot.Up);
        Assert.Equal("Two", c.SelectedItem);
        r.Click(c);
        r.Key(Robot.Escape);
        Assert.False(c.IsDropDownOpen);
    });

    /// <summary>One line of a page that makes all its lines anew as soon as one of them has another value.</summary>
    public sealed class Line(Action changed, string value)
    {
        public string[] Choices { get; } = ["Monday", "Saturday", "Sunday"];
        public string Value { get; set { field = value; changed(); } } = value;
    }

    /// <summary>Some programs do that while the choice is still being made, and WPF stumbled over it.</summary>
    [Theory]
    [InlineData("SelectedItem")]
    [InlineData("SelectedValue")]
    public void AChoiceMayMakeThePageAnew(string property) => Program.Do(() =>
    {
        var lines = new System.Collections.ObjectModel.ObservableCollection<Line>();
        var chosen = "Monday";
        void Fill()
        {
            if (lines.Count > 0) chosen = lines[0].Value;
            lines.Clear();
            for (var i = 0; i < 3; i++) lines.Add(new(Fill, chosen));
        }
        Fill();
        var tree = (TreeView)System.Windows.Markup.XamlReader.Parse($$"""
            <TreeView xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ItemsSource="{Binding}">
              <TreeView.ItemTemplate><HierarchicalDataTemplate><ComboBox Width="120" ItemsSource="{Binding Choices}" {{property}}="{Binding Value}" /></HierarchicalDataTemplate></TreeView.ItemTemplate>
            </TreeView>
            """);
        tree.DataContext = lines;
        using var r = new Robot(tree);
        for (var i = 1; i < 3; i++)
        {
            var c = Robot.All<ComboBox>(tree).First();
            r.Click(c);
            Robot.Wait(300);
            r.Click((ComboBoxItem)c.ItemContainerGenerator.ContainerFromIndex(i));
            Robot.Wait(300);
            Assert.Equal(lines[0].Choices[i], chosen);
            Assert.Equal([chosen, chosen, chosen], Robot.All<ComboBox>(tree).Select(x => x.SelectedItem));
        }
    });

    [Fact]
    public void MenusOpenAndCommandsRun() => Program.Do(() =>
    {
        var said = "";
        var open = new MenuItem { Header = "_Open" };
        open.Click += (_, _) => said += "open ";
        var more = new MenuItem { Header = "_More", Items = { new MenuItem { Header = "Deep" } } };
        ((MenuItem)more.Items[0]!).Click += (_, _) => said += "deep ";
        var file = new MenuItem { Header = "_File", Items = { open, new Separator(), more } };
        var text = new TextBox();
        var panel = new DockPanel { Children = { new Menu { Items = { file } }, text } };
        DockPanel.SetDock(panel.Children[0], Dock.Top);
        using var r = new Robot(panel);
        r.Click(file);
        Assert.True(file.IsSubmenuOpen);
        r.Click(open);
        Assert.False(file.IsSubmenuOpen);
        r.Click(file).Move(more);
        Robot.Wait(600);
        Assert.True(more.IsSubmenuOpen);
        r.Click((MenuItem)more.Items[0]!);
        Assert.Equal("open deep ", said);
        r.Click(text);
        r.Hold(Robot.Alt, r => r.Key('F'));
        Assert.True(file.IsSubmenuOpen);
        r.Type("o");
        Assert.Equal("open deep open ", said);
    });

    [Fact]
    public void AContextMenuComesWithTheRightButton() => Program.Do(() =>
    {
        var said = 0;
        var item = new MenuItem { Header = "Do" };
        item.Click += (_, _) => said++;
        var b = new Border { Background = Brushes.Beige, ContextMenu = new ContextMenu { Items = { item } } };
        using var r = new Robot(b);
        r.Click(b, button: 1);
        Assert.True(b.ContextMenu!.IsOpen);
        r.Click(item);
        Assert.Equal(1, said);
        Assert.False(b.ContextMenu.IsOpen);
        r.Click(b, button: 1).Click(b, 5, 5);
        Assert.False(b.ContextMenu.IsOpen);
    });

    [Fact]
    public void SlidersAndScrollBarsAreDragged() => Program.Do(() =>
    {
        var s = new Slider { Width = 211, Maximum = 10 };
        var list = new ListBox { Height = 100, ItemsSource = Enumerable.Range(1, 100).ToArray() };
        using var r = new Robot(new StackPanel { Children = { s, list } });
        var thumb = Robot.All<Thumb>(s).First();
        r.Drag(thumb, 5, 5, 100, 0);
        Assert.Equal(5, s.Value, 1);
        r.Wheel(list, -120);
        var view = Robot.All<ScrollViewer>(list).First();
        Assert.Equal(3, view.VerticalOffset);
        r.Click((UIElement)list.ItemContainerGenerator.ContainerFromIndex(4));
        Assert.Equal(5, list.SelectedItem);
        r.Key(Robot.End);
        Assert.Equal(100, list.SelectedItem);
        Assert.Equal(100 - view.ViewportHeight, view.VerticalOffset, 1);
    });

    public class Row { public string Name { get; set; } = ""; public int Count { get; set; } public bool On { get; set; } }

    [Fact]
    public void ATableIsSortedAndEdited() => Program.Do(() =>
    {
        var rows = new System.Collections.ObjectModel.ObservableCollection<Row> { new() { Name = "b", Count = 2 }, new() { Name = "a", Count = 1 } };
        var g = new DataGrid { ItemsSource = rows, Width = 400, Height = 200 };
        using var r = new Robot(g);
        Assert.Equal(3, g.Columns.Count);
        var header = r.First<DataGridColumnHeader>(h => Equals(h.Content, "Name"));
        r.Click(header);
        Assert.Equal("a", ((Row)g.Items[0]).Name);
        var cell = r.First<DataGridCell>(c => c.Column == g.Columns[0]);
        r.Click(cell);
        Assert.True(cell.IsSelected);
        r.Key(0x71).Type("zed").Key(Robot.Enter);
        Assert.Equal("zed", rows[1].Name);
    });

    [Fact]
    public void ATreeOpens() => Program.Do(() =>
    {
        using var r = Robot.Of("""<TreeView><TreeViewItem x:Name="root" Header="Root"><TreeViewItem x:Name="child" Header="Child"/></TreeViewItem></TreeView>""");
        var root = r.First<TreeViewItem>();
        r.Click(Robot.All<ToggleButton>(root).First());
        Assert.True(root.IsExpanded);
        var child = (TreeViewItem)root.Items[0]!;
        r.Click(child, 20, 8);
        Assert.True(child.IsSelected);
        r.Key(Robot.Left).Key(Robot.Left);
        Assert.False(root.IsExpanded);
    });

    [Fact]
    public void TabsChange() => Program.Do(() =>
    {
        var t = new TabControl { Items = { new TabItem { Header = "A", Content = new TextBlock { Text = "a" } }, new TabItem { Header = "B", Content = new TextBlock { Text = "b" } } } };
        using var r = new Robot(t);
        r.Click((TabItem)t.Items[1]!);
        Assert.Equal(1, t.SelectedIndex);
        Assert.Contains(Robot.All<TextBlock>(r.Window), b => b.Text == "b" && b.IsVisible);
    });

    [Fact]
    public void DialogsAnswer() => Program.Do(() =>
    {
        using var r = new Robot(new Border());
        var ok = new Button { Content = "OK", IsDefault = true };
        var d = new Window { Content = ok, Owner = r.Window, Width = 200, Height = 100 };
        ok.Click += (_, _) => d.DialogResult = true;
        d.ContentRendered += (_, _) => d.Dispatcher.BeginInvoke(() =>
        {
            Assert.False(Portable.Windows.Window.Find(new System.Windows.Interop.WindowInteropHelper(r.Window).Handle)!.IsEnabled);
            r.Key(Robot.Enter);
        });
        Assert.True(d.ShowDialog());
        Assert.True(r.Window.IsActive);
        Assert.Equal(MessageBoxResult.OK, MessageBox.Show("Hello"));
    });

    [Fact]
    public void ThingsMove() => Program.Do(() =>
    {
        var b = new Border { Width = 10, Height = 10, Background = Brushes.Red, HorizontalAlignment = HorizontalAlignment.Left };
        using var r = new Robot(b);
        var over = false;
        var a = new DoubleAnimation(10, 110, TimeSpan.FromMilliseconds(800));
        a.Completed += (_, _) => over = true;
        b.BeginAnimation(FrameworkElement.WidthProperty, a);
        Robot.Wait(200);
        Assert.InRange(b.Width, 11, 109);
        Robot.Wait(1000);
        Assert.True(over);
        Assert.Equal(110, b.Width);
        Assert.Equal(Colors.Red, r.At(b, 100, 5));
    });

    /// <summary>While something moves, the frames are planned a little ahead. When nothing moves any more, the time does not jump back to that of now.</summary>
    [Fact]
    public void TimeDoesNotGoBack() => Program.Do(() =>
    {
        var b = new Border { Width = 10, Height = 10, Background = Brushes.Red };
        using var r = new Robot(b);
        List<TimeSpan> times = [];
        void Note(object? _, EventArgs e) => times.Add(((RenderingEventArgs)e).RenderingTime);
        void Draw() => b.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        for (var i = 1; i <= 20; i++)
        {
            CompositionTarget.Rendering += Note;
            Robot.Wait(40);
            CompositionTarget.Rendering -= Note;
            b.Width = 10 + i;
            Draw();
        }
        Assert.InRange(times.Count, 40, 2000);
        Assert.Empty(times.Zip(times.Skip(1)).Where(t => t.Second < t.First).Select(t => (t.First - t.Second).TotalMilliseconds));
    });

    [Fact]
    public void ToolTipsCome() => Program.Do(() =>
    {
        var tip = new ToolTip { Content = "What it is" };
        var b = new Button { Content = "?", ToolTip = tip, Width = 50, Height = 50 };
        ToolTipService.SetInitialShowDelay(b, 50);
        using var r = new Robot(b);
        r.Move(b);
        Robot.Wait(300);
        Assert.True(tip.IsOpen);
    });

    [Fact]
    public void ADateIsChosen() => Program.Do(() =>
    {
        var d = new DatePicker { SelectedDate = new(2026, 12, 16), Width = 150, Language = System.Windows.Markup.XmlLanguage.GetLanguage("en-US") };
        using var r = new Robot(d);
        r.Click(Robot.All<Button>(d).First());
        Assert.True(d.IsDropDownOpen);
        var calendar = (Calendar)((Popup)d.Template.FindName("PART_Popup", d)).Child;
        r.Click(Robot.All<CalendarDayButton>(calendar).First(b => Equals(b.Content, "24") && !b.IsInactive));
        Assert.Equal(new DateTime(2026, 12, 24), d.SelectedDate);
        Assert.False(d.IsDropDownOpen);
    });

    [Fact]
    public void ThingsAreDraggedAndDropped() => Program.Do(() =>
    {
        var from = new Border { Background = Brushes.LightBlue, Width = 80, Height = 80 };
        var to = new Border { Background = Brushes.LightGreen, Width = 80, Height = 80, AllowDrop = true };
        string? got = null;
        var done = DragDropEffects.None;
        from.MouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) done = DragDrop.DoDragDrop(from, "thing", DragDropEffects.Copy); };
        to.Drop += (_, e) => got = e.Data.GetData(typeof(string)) as string;
        using var r = new Robot(new StackPanel { Orientation = Orientation.Horizontal, Children = { from, to }, HorizontalAlignment = HorizontalAlignment.Left });
        var p = from.PointToScreen(new(40, 40));
        var w = Portable.Windows.Window.Find(((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(from)).Handle)!;
        var step = 0;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        t.Tick += (_, _) =>
        {
            if (++step < 10) Portable.Windows.Mouse.Move(w, (int)p.X + step * 9, (int)p.Y);
            else { Portable.Windows.Mouse.Press(w, 0, false, (int)p.X + 81, (int)p.Y); t.Stop(); }
        };
        r.Move(from).Press(from, true);
        t.Start();
        Robot.Wait(500);
        Assert.Equal("thing", got);
        Assert.Equal(DragDropEffects.Copy, done);
    });

    [Fact]
    public void BindingsAndCommandsWork() => Program.Do(() =>
    {
        using var r = Robot.Of("""<StackPanel><TextBox x:Name="a" Text="x"/><TextBlock x:Name="b" Text="{Binding Text, ElementName=a, StringFormat='[{0}]'}"/><Button x:Name="c" Content="Copy" Command="Copy"/></StackPanel>""");
        var (a, b, c) = (r.Get<TextBox>("a"), r.Get<TextBlock>("b"), r.Get<Button>("c"));
        Assert.Equal("[x]", b.Text);
        r.Click(a, 20, 5).Type("y");
        Assert.Equal("[xy]", b.Text);
        Assert.False(c.IsEnabled && a.SelectionLength > 0);
        var hit = 0;
        r.Window.InputBindings.Add(new KeyBinding(new Hit(() => hit++), Key.S, ModifierKeys.Control));
        r.Key(Robot.Ctrl, 'S');
        Assert.Equal(1, hit);
    });

    private sealed class Hit(Action what) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => what();
    }
}
