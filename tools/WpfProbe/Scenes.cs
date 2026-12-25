using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

/// <summary>What is drawn, by name. The same file runs with Microsoft's WPF on Windows, so that the two can be laid side by side.</summary>
static class Scenes
{
    public static readonly Dictionary<string, Func<Visual>> All = new()
    {
        ["drawing"] = Drawing,
        ["text"] = Text,
        ["lines"] = () => Markup("""
            <StackPanel Width="380" Background="White">
              <TextBlock TextWrapping="Wrap" Margin="4" FontSize="13">The quick brown fox jumps over the lazy dog, and <Bold>then it</Bold> goes <Italic>home</Italic> — съешь ещё этих мягких французских булок, да <Run Foreground="Red" FontSize="20">выпей</Run> чаю.</TextBlock>
              <TextBlock TextWrapping="Wrap" TextAlignment="Justify" Margin="4" FontSize="13">The quick brown fox jumps over the lazy dog, and then it goes home to sleep until the next morning comes around the corner.</TextBlock>
              <TextBlock TextWrapping="Wrap" TextAlignment="Center" Margin="4" FontSize="13">Centred text that is too long for a single line of this panel, so it is broken.</TextBlock>
              <TextBlock TextWrapping="Wrap" TextAlignment="Right" Margin="4" FontSize="13" TextDecorations="Underline">Text on the right side that is too long for a single line of this panel as well.</TextBlock>
              <TextBlock TextTrimming="CharacterEllipsis" Margin="4" FontSize="13" Width="200" HorizontalAlignment="Left">This one is cut with three dots at its end.</TextBlock>
              <TextBlock TextTrimming="WordEllipsis" Margin="4" FontSize="13" Width="200" HorizontalAlignment="Left">This one is cut with three dots at its end.</TextBlock>
              <TextBlock FlowDirection="RightToLeft" TextWrapping="Wrap" Margin="4" FontSize="13">שלום עולם, this is mixed 123 טקסט ארוך מאוד שלא נכנס בשורה אחת של הלוח הזה.</TextBlock>
              <TextBlock Margin="4" FontSize="13">a&#9;bc&#9;def<LineBreak/>second line &amp; H<Run BaselineAlignment="Subscript" FontSize="9">2</Run>O</TextBlock>
            </StackPanel>
            """),
        ["shapes"] = () => Markup("""
            <Canvas Width="300" Height="200" Background="White">
              <Ellipse Canvas.Left="10" Canvas.Top="10" Width="80" Height="50" Stroke="Black" StrokeThickness="3">
                <Ellipse.Fill><RadialGradientBrush GradientOrigin="0.3,0.3"><GradientStop Color="White" Offset="0"/><GradientStop Color="Tomato" Offset="1"/></RadialGradientBrush></Ellipse.Fill>
              </Ellipse>
              <Polygon Canvas.Left="100" Canvas.Top="10" Points="0,50 40,0 80,50" Fill="Gold" Stroke="DarkOrange" StrokeThickness="4" StrokeLineJoin="Round"/>
              <Polyline Canvas.Left="200" Canvas.Top="10" Points="0,50 20,0 40,50 60,0 80,50" Stroke="Teal" StrokeThickness="5" StrokeStartLineCap="Round" StrokeEndLineCap="Triangle"/>
              <Rectangle Canvas.Left="10" Canvas.Top="80" Width="80" Height="50" Fill="SteelBlue" Opacity="0.5" RadiusX="10" RadiusY="10">
                <Rectangle.RenderTransform><RotateTransform Angle="15" CenterX="40" CenterY="25"/></Rectangle.RenderTransform>
              </Rectangle>
              <Path Canvas.Left="100" Canvas.Top="80" Fill="MediumPurple" Stroke="Indigo">
                <Path.Data><CombinedGeometry GeometryCombineMode="Exclude"><CombinedGeometry.Geometry1><EllipseGeometry Center="40,30" RadiusX="35" RadiusY="28"/></CombinedGeometry.Geometry1><CombinedGeometry.Geometry2><EllipseGeometry Center="55,30" RadiusX="25" RadiusY="18"/></CombinedGeometry.Geometry2></CombinedGeometry></Path.Data>
              </Path>
              <Border Canvas.Left="200" Canvas.Top="80" Width="80" Height="50" CornerRadius="4,20,4,20" BorderBrush="Black" BorderThickness="1,2,3,4" Background="Beige"/>
              <Rectangle Canvas.Left="10" Canvas.Top="145" Width="120" Height="45">
                <Rectangle.Fill><DrawingBrush TileMode="Tile" Viewport="0,0,15,15" ViewportUnits="Absolute"><DrawingBrush.Drawing><GeometryDrawing Brush="LightSeaGreen"><GeometryDrawing.Geometry><EllipseGeometry Center="5,5" RadiusX="5" RadiusY="5"/></GeometryDrawing.Geometry></GeometryDrawing></DrawingBrush.Drawing></DrawingBrush></Rectangle.Fill>
              </Rectangle>
              <Line Canvas.Left="150" Canvas.Top="150" X1="0" Y1="0" X2="130" Y2="30" Stroke="Crimson" StrokeThickness="4" StrokeDashArray="3,1,1,1"/>
            </Canvas>
            """),
        ["ribbon"] = RibbonScene.Make,
        ["themes"] = () => Themes("aero.normalcolor", "aero2.normalcolor", "aerolite.normalcolor", "classic", "luna.normalcolor", "luna.homestead", "luna.metallic", "royale.normalcolor"),
        ["fluent"] = () => Themes("fluent.light", "fluent.dark"),
        ["access"] = () => new StackPanel
        {
            Width = 200, Background = Brushes.White,
            Children =
            {
                new Button { Content = new AccessText { Text = "_Plain" } }, new Button { Content = new AccessText { Text = "_Middle", VerticalAlignment = VerticalAlignment.Center } },
                new CheckBox { Content = new AccessText { Text = "No key" } }, new Button { Content = "_Text" }, new AccessText { Text = "Alone _here" },
            },
        },
        ["buttons"] = () => Markup("""
            <StackPanel Width="300" Background="White">
              <Button Content="Button" Margin="5"/>
              <Button Content="Off" Margin="5" IsEnabled="False"/>
              <Button Margin="5" HorizontalAlignment="Left" Padding="20,5"><StackPanel Orientation="Horizontal"><Ellipse Width="10" Height="10" Fill="Green" Margin="0,0,5,0"/><TextBlock Text="With a picture"/></StackPanel></Button>
              <CheckBox Content="Check" Margin="5" IsChecked="True"/>
              <CheckBox Content="Third" Margin="5" IsThreeState="True" IsChecked="{x:Null}"/>
              <RadioButton Content="Radio" Margin="5" IsChecked="True"/>
              <RadioButton Content="Other" Margin="5"/>
              <ToggleButton Content="Pressed" Margin="5" IsChecked="True"/>
              <RepeatButton Content="Again" Margin="5"/>
            </StackPanel>
            """),
        ["fields"] = () => Markup("""
            <StackPanel Width="300" Background="White">
              <TextBox Text="Some text" Margin="5"/>
              <TextBox Text="Off" Margin="5" IsEnabled="False"/>
              <TextBox Text="Two lines&#10;of text that go on and on until they have to be wrapped" TextWrapping="Wrap" AcceptsReturn="True" Margin="5" Height="50" VerticalScrollBarVisibility="Visible"/>
              <PasswordBox Margin="5"/>
              <ComboBox Margin="5" SelectedIndex="1"><ComboBoxItem>One</ComboBoxItem><ComboBoxItem>Two</ComboBoxItem></ComboBox>
              <ComboBox Margin="5" IsEditable="True" Text="typed"/>
              <Slider Margin="5" Minimum="0" Maximum="10" Value="4" TickPlacement="BottomRight"/>
              <ProgressBar Margin="5" Height="16" Value="40"/>
              <Label Content="_Label" Margin="5"/>
              <DatePicker Margin="5"/>
            </StackPanel>
            """),
        ["lists"] = () => Markup("""
            <Grid Width="420" Height="300" Background="White">
              <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>
              <Grid.RowDefinitions><RowDefinition/><RowDefinition/></Grid.RowDefinitions>
              <ListBox Margin="5" SelectedIndex="1"><ListBoxItem>One</ListBoxItem><ListBoxItem>Two</ListBoxItem><ListBoxItem>Three</ListBoxItem><ListBoxItem>Four</ListBoxItem><ListBoxItem>Five</ListBoxItem><ListBoxItem>Six</ListBoxItem><ListBoxItem>Seven</ListBoxItem><ListBoxItem>Eight</ListBoxItem></ListBox>
              <TreeView Margin="5" Grid.Column="1"><TreeViewItem Header="Root" IsExpanded="True"><TreeViewItem Header="Child" IsSelected="True"/><TreeViewItem Header="Other"><TreeViewItem Header="Deep"/></TreeViewItem></TreeViewItem></TreeView>
              <TabControl Margin="5" Grid.Row="1"><TabItem Header="First">Content of the first</TabItem><TabItem Header="Second"/></TabControl>
              <GroupBox Margin="5" Grid.Row="1" Grid.Column="1" Header="Group"><StackPanel><Expander Header="More" IsExpanded="True"><TextBlock Text="Inside"/></Expander><Separator/><ScrollBar Orientation="Horizontal" Maximum="10" ViewportSize="3" Value="2"/></StackPanel></GroupBox>
            </Grid>
            """),
        ["menus"] = () => Markup("""
            <DockPanel Width="400" Height="120" Background="White">
              <Menu DockPanel.Dock="Top"><MenuItem Header="_File"/><MenuItem Header="_Edit" IsEnabled="False"/><MenuItem Header="_Help"/></Menu>
              <ToolBarTray DockPanel.Dock="Top"><ToolBar><Button Content="New"/><Separator/><ToggleButton Content="On" IsChecked="True"/><ComboBox Width="80"/></ToolBar></ToolBarTray>
              <StatusBar DockPanel.Dock="Bottom"><StatusBarItem Content="Ready"/><Separator/><StatusBarItem Content="Line 1"/></StatusBar>
              <Grid><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/><ColumnDefinition/></Grid.ColumnDefinitions><TextBlock Text="Left"/><GridSplitter Grid.Column="1" Width="5" HorizontalAlignment="Center" VerticalAlignment="Stretch"/><TextBlock Grid.Column="2" Text="Right"/></Grid>
            </DockPanel>
            """),
        ["table"] = Table,
        ["effects"] = () => Markup("""
            <Canvas Width="300" Height="120" Background="White">
              <Border Canvas.Left="20" Canvas.Top="20" Width="80" Height="60" Background="Orange"><Border.Effect><DropShadowEffect BlurRadius="8" ShadowDepth="5"/></Border.Effect></Border>
              <TextBlock Canvas.Left="120" Canvas.Top="30" FontSize="24" Text="Blurred"><TextBlock.Effect><BlurEffect Radius="4"/></TextBlock.Effect></TextBlock>
              <Rectangle Canvas.Left="220" Canvas.Top="20" Width="60" Height="60" Fill="DodgerBlue"><Rectangle.OpacityMask><LinearGradientBrush><GradientStop Color="Black" Offset="0"/><GradientStop Color="Transparent" Offset="1"/></LinearGradientBrush></Rectangle.OpacityMask></Rectangle>
              <Border Canvas.Left="20" Canvas.Top="95" Width="200" Height="20" Background="LightGray"><Border.Clip><EllipseGeometry Center="100,10" RadiusX="90" RadiusY="10"/></Border.Clip></Border>
            </Canvas>
            """),
        ["calendar"] = () => Markup("""<Calendar DisplayDate="2026-12-16" SelectedDate="2026-12-16" Language="en-US"/>"""),
        ["flow"] = () => Markup("""
            <FlowDocumentScrollViewer Width="420" Height="300" Background="White" VerticalScrollBarVisibility="Hidden"><FlowDocument FontFamily="Segoe UI" FontSize="13" PagePadding="10">
              <Paragraph FontSize="20" FontWeight="Bold">A heading</Paragraph>
              <Paragraph>The quick brown fox jumps over the lazy dog, and then it goes <Italic>home</Italic> to sleep until the next morning.</Paragraph>
              <List><ListItem><Paragraph>One</Paragraph></ListItem><ListItem><Paragraph>Two</Paragraph></ListItem></List>
              <Table CellSpacing="0"><Table.Columns><TableColumn/><TableColumn/></Table.Columns><TableRowGroup><TableRow><TableCell BorderBrush="Gray" BorderThickness="1"><Paragraph>a</Paragraph></TableCell><TableCell BorderBrush="Gray" BorderThickness="1"><Paragraph>b</Paragraph></TableCell></TableRow></TableRowGroup></Table>
            </FlowDocument></FlowDocumentScrollViewer>
            """),
    };

    static FrameworkElement Markup(string xaml)
    {
        var context = new ParserContext();
        context.XmlnsDictionary.Add("", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
        context.XmlnsDictionary.Add("x", "http://schemas.microsoft.com/winfx/2006/xaml");
        return (FrameworkElement)XamlReader.Parse(xaml, context);
    }

    static Visual Drawing()
    {
        var v = new DrawingVisual();
        using var d = v.RenderOpen();
        d.DrawRectangle(Brushes.White, null, new(0, 0, 400, 200));
        d.DrawRoundedRectangle(new LinearGradientBrush(Colors.SkyBlue, Colors.SteelBlue, 90), new Pen(Brushes.Navy, 2), new(20, 20, 160, 60), 12, 12);
        d.DrawEllipse(Brushes.Orange, new Pen(Brushes.Brown, 1) { DashStyle = DashStyles.Dash }, new(280, 50), 50, 30);
        d.DrawGeometry(Brushes.LightGreen, new Pen(Brushes.Green, 1.5), Geometry.Parse("M20,120 C40,80 80,80 100,120 A20,20 0 0 1 60,160 Z"));
        d.DrawText(Formatted("Hello, World! Привет, мир", 20), new(120, 110));
        d.DrawImage(Picture(), new(340, 10, 48, 48));
        d.PushOpacity(0.5);
        d.PushTransform(new RotateTransform(-10, 200, 170));
        d.DrawText(Formatted("turned", 24), new(160, 150));
        d.Pop();
        d.Pop();
        d.PushClip(new EllipseGeometry(new(330, 160), 40, 25));
        d.DrawRectangle(Brushes.Violet, null, new(300, 140, 80, 60));
        return v;
    }

    static ImageSource Picture()
    {
        var points = new byte[8 * 8 * 4];
        for (var i = 0; i < 64; i++) (points[i * 4], points[i * 4 + 1], points[i * 4 + 2], points[i * 4 + 3]) = ((byte)(i * 4), (byte)(255 - i * 4), (byte)((i & 7) * 36), 255);
        return System.Windows.Media.Imaging.BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, points, 32);
    }

#pragma warning disable CS0618
    static FormattedText Formatted(string text, double size) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, Brushes.Black);

    static Visual Text()
    {
        var v = new DrawingVisual();
        using var d = v.RenderOpen();
        d.DrawRectangle(Brushes.White, null, new(0, 0, 420, 260));
        var y = 5.0;
        foreach (var font in (string[])["Segoe UI", "Times New Roman", "Consolas", "Arial", "Calibri", "Verdana", "Georgia"])
        {
            var t = new FormattedText($"{font}: fi ffl AVATAR Съешь 0123 €", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font), 16, Brushes.Black);
            d.DrawText(t, new(5, y));
            y += t.Height;
        }
        var many = Formatted("中文 日本語 한국어 العربية ไทย 😀 → ∑", 16);
        d.DrawText(many, new(5, y));
        y += many.Height;
        var styled = new FormattedText("bold italic underlined struck", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 16, Brushes.DarkBlue);
        styled.SetFontWeight(FontWeights.Bold, 0, 4);
        styled.SetFontStyle(FontStyles.Italic, 5, 6);
        styled.SetTextDecorations(TextDecorations.Underline, 12, 10);
        styled.SetTextDecorations(TextDecorations.Strikethrough, 23, 6);
        d.DrawText(styled, new(5, y));
        return v;
    }

    public record Row(string Name, int Count, bool On);
    static Visual Table()
    {
        var g = (DataGrid)Markup("""
            <DataGrid Width="400" Height="150" AutoGenerateColumns="False" HeadersVisibility="All">
              <DataGrid.Columns><DataGridTextColumn Header="Name" Binding="{Binding Name, Mode=OneWay}" Width="120"/><DataGridTextColumn Header="Count" Binding="{Binding Count, Mode=OneWay}"/><DataGridCheckBoxColumn Header="On" Binding="{Binding On, Mode=OneWay}"/></DataGrid.Columns>
            </DataGrid>
            """);
        g.CanUserAddRows = false;
        g.ItemsSource = new List<Row> { new("First", 1, true), new("Second", 22, false), new("Third", 333, true) };
        g.SelectedIndex = 1;
        return g;
    }

    /// <summary>The same controls in each of the themes that an app may ask for by name.</summary>
    private static Visual Themes(params string[] names)
    {
        var all = new WrapPanel { Width = 660, Background = Brushes.White };
        foreach (var name in names)
        {
            var one = (StackPanel)Markup("""
                <StackPanel Width="200" Margin="8">
                  <Button Content="Button" Margin="2"/><CheckBox Content="Check" IsChecked="True" Margin="2"/><RadioButton Content="Radio" IsChecked="True" Margin="2"/>
                  <TextBox Text="Text" Margin="2"/><ComboBox SelectedIndex="0" Margin="2"><ComboBoxItem>First</ComboBoxItem></ComboBox><Slider Value="4" Margin="2"/><ProgressBar Value="40" Height="12" Margin="2"/>
                  <TabControl Margin="2"><TabItem Header="One"><ScrollBar Orientation="Horizontal" Maximum="10" ViewportSize="4"/></TabItem><TabItem Header="Two"/></TabControl>
                </StackPanel>
                """);
            one.Resources.Source = new($"/PresentationFramework.{char.ToUpperInvariant(name[0])}{name.Split('.')[0][1..].Replace("lite", "Lite")};component/themes/{name}.xaml", UriKind.Relative);
            one.Children.Insert(0, new TextBlock { Text = name });
            all.Children.Add(one);
        }
        return all;
    }
}
