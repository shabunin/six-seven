using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace SixSeven.Presentation.Tests;

/// <summary>A WebBrowser without Internet Explorer: the windows of these tests are on no screen, so it is like this on every system.</summary>
public class PageTests
{
    private static string Show(BlockCollection blocks) => string.Join(" | ", blocks.Select(Show));
    private static string Show(Block b) => b switch
    {
        Paragraph p => string.Concat(p.Inlines.Select(Show)),
        List l => $"{l.MarkerStyle}[{string.Join(" | ", l.ListItems.Select(i => Show(i.Blocks)))}]",
        Table t => $"table[{string.Join(" / ", t.RowGroups.SelectMany(g => g.Rows).Select(r => string.Join(" , ", r.Cells.Select(c => (c.ColumnSpan > 1 ? c.ColumnSpan + "x" : "") + Show(c.Blocks)))))}]",
        Section s => $"({Show(s.Blocks)})",
        BlockUIContainer => "---",
        _ => b.GetType().Name,
    };
    private static string Show(Inline i) => i switch
    {
        Run r => (r.FontWeight.ToOpenTypeWeight() >= 600 ? "*" : "") + (r.FontStyle == FontStyles.Italic ? "/" : "") + r.Text,
        LineBreak => "\\",
        Hyperlink h => $"<{string.Concat(h.Inlines.Select(Show))}>",
        InlineUIContainer c => $"{{{c.Child.GetType().Name}}}",
        _ => i.GetType().Name,
    };

    private static (WebBrowser Browser, Robot Robot) Open()
    {
        var b = new WebBrowser();
        return (b, new Robot(b));
    }
    private static FlowDocumentScrollViewer Viewer(WebBrowser b) => (FlowDocumentScrollViewer)VisualTreeHelper.GetChild(b, 0);

    [Theory]
    [InlineData("<p>One  <b>two\n three</b><p>four&nbsp;&auml;&#8364;", "One *two three | four ä€")]
    [InlineData("loose <div>block <span>x</span></div> tail<br>end", "loose | block x | tail\\end")]
    [InlineData("<ul><li>a<li>b<ol><li>c</ol></ul><ol type=a start=3><li>d", "Disc[a | b | Decimal[c]] | LowerLatin[d]")]
    [InlineData("<table border=1><tr><th>h<th>i<tr><td colspan=2>wide</table>after", "table[*h , *i / 2xwide] | after")]
    [InlineData("<table><tr><td><table><tr><td>in</table><td>out</table>", "table[table[in] , out]")]
    [InlineData("<h1>T</h1><hr><pre>a\n  b</pre>", "*T | --- | a\\  b")]
    [InlineData("a <a href=#x>link <i>here</i></a>, b", "a <link /here>, b")]
    [InlineData("<script>if (a < b) x('<p>');</script><style>p{}</style><!-- <p>no --><title>T</title>1 < 2", "1 < 2")]
    [InlineData("<style>.hid{display:none} div.x b{font-weight:normal} /* p */ P EM, i {font-style:normal} @media print{p{display:none}}</style><p class=hid>no</p><div class='x y'><b>thin</b></div><p><em>e</em><i>i</i>", "thin | ei")]
    [InlineData("<div style='border:1px solid red;padding:4px'><p>a<p>b</div>", "(a | b)")]
    [InlineData("<input value=x><input type=hidden><button>go</button><select><option>1<option selected>2</select>", "{TextBox}{Button}{ComboBox}")]
    [InlineData("<b>a<p>b</b>c</p></font></table>d", "*a | *b | c | d")]
    [InlineData("", "")]
    [InlineData("<", "<")]
    [InlineData("<a", "")]
    [InlineData("<p a='", "")]
    public void Reads_pages(string html, string expected) => Program.Do(() =>
    {
        var (b, robot) = Open();
        using var _ = robot;
        b.NavigateToStream(new MemoryStream(Encoding.UTF8.GetBytes(html)));
        Robot.Wait();
        Assert.Equal(expected, Show(Viewer(b).Document.Blocks));
    });

    [Fact]
    public void Takes_looks_from_the_page() => Program.Do(() =>
    {
        var (b, robot) = Open();
        using var _ = robot;
        b.NavigateToString("""
            <html><head><style>body { background: #ffeecc; color: navy; font: 12px/1.5 Arial, sans-serif } .big { font-size: 200% } h2 { color: rgb(255, 0, 0); text-align: center }</style></head>
            <body><p>a</p><p class="big">b<small>c</small></p><h2>d</h2><font color=green size=5 face=Verdana>e</font><table width="100%"><tr bgcolor=silver><td width=100>f<td>g</table></body></html>
            """);
        Robot.Wait();
        var d = Viewer(b).Document;
        Assert.Equal(Color.FromRgb(255, 238, 204), ((SolidColorBrush)d.Background).Color);
        Run Of(string text) => d.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).First(r => r.Text == text);
        Assert.Equal((12, Colors.Navy, "Arial, Arial"), (Of("a").FontSize, ((SolidColorBrush)Of("a").Foreground).Color, Of("a").FontFamily.Source));
        Assert.Equal((24, 20), (Of("b").FontSize, Of("c").FontSize));
        Assert.Equal((Colors.Red, TextAlignment.Center), (((SolidColorBrush)Of("d").Foreground).Color, ((Paragraph)Of("d").Parent).TextAlignment));
        Assert.Equal((24, Colors.Green, "Verdana"), (Of("e").FontSize, ((SolidColorBrush)Of("e").Foreground).Color, Of("e").FontFamily.Source));
        var t = d.Blocks.OfType<Table>().Single();
        Assert.Equal((new GridLength(100), GridUnitType.Star), (t.Columns[0].Width, t.Columns[1].Width.GridUnitType));
        Assert.Equal(100, t.Columns[1].Width.Value);
        Assert.Equal(Colors.Silver, ((SolidColorBrush)t.RowGroups[0].Rows[0].Background).Color);
        // It is there to be seen.
        Assert.Equal(Color.FromRgb(255, 238, 204), robot.At(b, b.ActualWidth / 2, b.ActualHeight - 30));
    });

    [Theory]
    // As wide as the text, all there is, shares, and numbers that are too big for the window.
    [InlineData("<table><tr><td>a<td>b", 40, 40)]
    [InlineData("<table width=100%><tr><td>a<td>b", 220, 220)]
    [InlineData("<table width=100%><tr><td width=20%>a<td width=80%>b", 90, 360)]
    [InlineData("<table><tr><td width=200>a<td width=600>b", 110, 340)]
    public void Tables_share_the_width(string html, double first, double second) => Program.Do(() =>
    {
        var (b, robot) = Open();
        using var _ = robot;
        b.NavigateToString(html);
        Robot.Wait();
        var cells = Viewer(b).Document.Blocks.OfType<Table>().Single().RowGroups[0].Rows[0].Cells;
        Rect Of(TableCell c) => c.Blocks.FirstBlock.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        var (left, middle) = (Of(cells[0]).Left, Of(cells[1]).Left);
        Assert.InRange(middle - left, first * .85, first * 1.15);
        // The second ends where the page does, as far as it is not one of those that are as wide as their text.
        if (second > 40) Assert.InRange(b.ActualWidth - middle, second * .85, second * 1.15);
    });

    [Fact]
    public void Goes_from_page_to_page() => Program.Do(() =>
    {
        var folder = Directory.CreateTempSubdirectory("six-pages-").FullName;
        try
        {
            var one = new Uri(Path.Combine(folder, "one.html"));
            var two = new Uri(Path.Combine(folder, "two.html"));
            File.WriteAllText(one.LocalPath, "<p>one <a href='two.html#end'>to two</a>");
            File.WriteAllText(two.LocalPath, "<p>two<div style='height:10px'></div>" + string.Concat(Enumerable.Repeat("<p>line", 60)) + "<p id=end>end <img width=3 height=2 src='a.png'>");
            var (b, robot) = Open();
            using var _ = robot;
            var said = new List<string>();
            string Name(Uri? u) => u == null ? "-" : Path.GetFileName(u.LocalPath);
            b.Navigating += (_, e) => { said.Add("to " + Name(e.Uri)); e.Cancel = e.Uri?.Host == "elsewhere"; };
            b.Navigated += (_, e) => said.Add("at " + Name(e.Uri));
            b.LoadCompleted += (_, e) => said.Add("has " + Name(e.Uri));

            b.Navigate(one);
            Assert.Equal(["to one.html"], said);
            Robot.Wait(200);
            Assert.Equal(one, b.Source);
            robot.Click(robot.First<FrameworkElement>(e => e.GetType().Name == "TextBlock" || e is FlowDocumentScrollViewer));
            var link = Viewer(b).Document.Blocks.OfType<Paragraph>().First().Inlines.OfType<Hyperlink>().Single();
            link.DoClick();
            Robot.Wait(300);
            Assert.Equal(["to one.html", "at one.html", "has one.html", "to two.html", "at two.html", "has two.html"], said);
            Assert.StartsWith("two | ", Show(Viewer(b).Document.Blocks));
            // The place that the link led to is in sight.
            Assert.True(Robot.All<ScrollViewer>(b).First().VerticalOffset > 100);

            Assert.True(b.CanGoBack);
            b.GoBack();
            Robot.Wait(200);
            Assert.Equal((one, false, true), (b.Source, b.CanGoBack, b.CanGoForward));
            Assert.Throws<COMException>(b.GoBack);
            b.GoForward();
            Robot.Wait(200);
            Assert.Equal("two.html", Name(b.Source));

            b.Navigate("http://elsewhere/");
            Robot.Wait(100);
            Assert.Equal("two.html", Name(b.Source));
            b.Navigate(new Uri(Path.Combine(folder, "none.html")));
            Robot.Wait(200);
            Assert.Contains("cannot be shown", Show(Viewer(b).Document.Blocks));
            b.NavigateToString("<p>own");
            Robot.Wait();
            Assert.Null(b.Source);
            Assert.Equal("own", Show(Viewer(b).Document.Blocks));
            Assert.Throws<COMException>(() => b.InvokeScript("f"));
        }
        finally { Directory.Delete(folder, true); }
    });

    [Fact]
    public void Gets_pages_from_the_net() => Program.Do(() =>
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        using var server = new HttpListener { Prefixes = { $"http://localhost:{port}/" } };
        server.Start();
        var serving = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                var c = await server.GetContextAsync();
                // A letter of Windows, and only the head says which.
                (c.Response.ContentType, var body) = c.Request.Url!.AbsolutePath == "/a" ? ("text/html; charset=windows-1251", new byte[] { (byte)'<', (byte)'p', (byte)'>', 0xC4, 0xE0 }) : ("text/plain", "a <b>"u8.ToArray());
                c.Response.Close(body, false);
            }
        }, TestContext.Current.CancellationToken);
        var (b, robot) = Open();
        using var _ = robot;
        foreach (var (path, expected) in new[] { ("a", "Да"), ("b", "a <b>") })
        {
            b.Source = new Uri($"http://localhost:{port}/{path}");
            for (var i = 0; i < 100 && Show(Viewer(b).Document.Blocks) != expected; i++) Robot.Wait(50);
            Assert.Equal(expected, Show(Viewer(b).Document.Blocks));
        }
        server.Stop();
    });

    [Fact]
    public void Shows_pictures_in_the_page() => Program.Do(() =>
    {
        var (b, robot) = Open();
        using var _ = robot;
        var red = new System.Windows.Media.Imaging.PngBitmapEncoder();
        red.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255 }, 4)));
        var file = new MemoryStream();
        red.Save(file);
        b.NavigateToString($"<body style='margin:0'><img width=80 height=60 src='data:image/png;base64,{Convert.ToBase64String(file.ToArray())}'><img src='none.png'>");
        Robot.Wait(100);
        Assert.Equal(Colors.Red, robot.At(b, 40, 30));
        Assert.NotEqual(Colors.Red, robot.At(b, 100, 30));
    });
}
