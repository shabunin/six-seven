using System.Text;
using System.Windows.Documents;
using System.Windows.Input;
using SixSeven.Host.Help;
using SixSeven.Toolkits.Tests;

namespace SixSeven.Host.Tests;

/// <summary>The help that apps bring as .chm files.</summary>
public sealed class HelpTests : Desk
{
    private static readonly Encoding Russian = CodePagesEncodingProvider.Instance.GetEncoding(1251)!;

    internal static byte[] Sample(int seed = 1)
    {
        var random = new Random(seed);
        var letters = new byte[200_000];
        random.NextBytes(letters);
        var text = string.Concat(Enumerable.Range(0, 12_000).Select(i => $"line {random.Next(40)} of {i / 100}; "));
        return HelpMaker.Make(new Dictionary<string, byte[]>
        {
            ["start.htm"] = Russian.GetBytes("<html><head><title>Начало</title><link rel=stylesheet href='css/look.css'></head><body><p>Привет <a href='more/second%20page.htm#end'>дальше</a> <a href='mk:@MSITStore:other.chm::/start.htm'>сюда</a></body></html>"),
            ["css/look.css"] = "p { color: green }"u8.ToArray(),
            ["more/second page.htm"] = Encoding.UTF8.GetBytes("<meta charset=utf-8><p>Вторая страница с <b>реле</b>" + string.Concat(Enumerable.Repeat("<p>x", 80)) + "<p id=end>конец"),
            ["list.hhc"] = Russian.GetBytes("""
                <HTML><BODY><OBJECT type="text/site properties"><param name="Window Styles" value="0x800025"></OBJECT>
                <UL>
                  <LI> <OBJECT type="text/sitemap"><param name="Name" value="Глава &quot;1&quot;"><param name="Local" value="start.htm"></OBJECT>
                  <UL><LI><OBJECT type="text/sitemap"><param name="Name" value="Вторая"><param name="Local" value="more/second%20page.htm"><param name="ImageNumber" value="11"></OBJECT></UL>
                  <LI> <OBJECT type="text/sitemap"><param name="Name" value="Пусто"></OBJECT>
                </UL></BODY></HTML>
                """),
            ["letters.bin"] = letters, ["text.txt"] = Encoding.ASCII.GetBytes(text), ["empty.txt"] = [],
        }, "Справка", "start.htm", "list.hhc", 0x419, seed);
    }

    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6)]
    public void Unpacks_everything(int seed)
    {
        var file = new HelpFile(Sample(seed));
        var random = new Random(seed);
        var letters = new byte[200_000];
        random.NextBytes(letters);
        Assert.Equal(letters, file.Read("letters.bin"));
        Assert.Equal(string.Concat(Enumerable.Range(0, 12_000).Select(i => $"line {random.Next(40)} of {i / 100}; ")), Encoding.ASCII.GetString(file.Read("/TEXT.txt")!));
        Assert.Equal([], file.Read("empty.txt")!);
        Assert.Null(file.Read("none.txt"));
    }

    [Fact]
    public void Says_what_is_in_it()
    {
        var file = new HelpFile(Sample());
        Assert.Equal(("Справка", "start.htm", "windows-1251"), (file.Title, file.Home, file.Charset));
        Assert.Equal(["Глава \"1\" start.htm", "Вторая more/second page.htm", "Пусто "], file.Topics.SelectMany(t => t.All).Select(t => $"{t.Title} {t.Page}"));
        Assert.Equal([1, 0], file.Topics.Select(t => t.Topics.Count));
        Assert.Equal(["/more/second page.htm", "/start.htm"], file.Pages);
    }

    [Fact]
    public void Relative_topic_links_find_the_page_in_the_archive()
    {
        var file = new HelpFile(Sample());
        var page = HelpWindow.NameOf(@"./more\./second page.htm#end");
        Assert.Equal("more/second page.htm", page);
        Assert.NotNull(file.Read(page));
    }

    [Fact]
    public void Damaged_files_are_told_apart()
    {
        Assert.Throws<InvalidDataException>(() => new HelpFile([]));
        Assert.Throws<InvalidDataException>(() => new HelpFile(new byte[5000]));
        var good = Sample();
        // Whatever is wrong in it, it is said in one way.
        var random = new Random(7);
        for (var i = 0; i < 300; i++)
        {
            var bad = (byte[])good.Clone();
            for (var n = 0; n < 4; n++) bad[random.Next(i % 2 == 0 ? 0x1200 : bad.Length)] = (byte)random.Next(256);
            try { var f = new HelpFile(bad); foreach (var name in f.Names) f.Read(name); }
            catch (InvalidDataException) { }
        }
    }

    [Fact]
    public void Leads_from_page_to_page() => On(() =>
    {
        var window = new HelpWindow(new HelpFile(Sample()), "Help");
        window.Show();
        try
        {
            void Wait(string text) { for (var i = 0; i < 100 && !Text().Contains(text); i++) { Settle(); Thread.Sleep(10); } Assert.Contains(text, Text()); }
            string Text() => new TextRange(window.Page.Viewer.Document.ContentStart, window.Page.Viewer.Document.ContentEnd).Text;
            string? Selected() => (window.Contents.SelectedItem as TopicItem)?.Title;
            Hyperlink Link(string text) => window.Page.Viewer.Document.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Hyperlink>()).First(h => new TextRange(h.ContentStart, h.ContentEnd).Text == text);

            Wait("Привет дальше сюда");
            Settle();
            Assert.Equal("Глава \"1\"", Selected());
            Assert.Equal(System.Windows.Media.Colors.Green, ((System.Windows.Media.SolidColorBrush)((Run)((Paragraph)window.Page.Viewer.Document.Blocks.FirstBlock).Inlines.FirstInline).Foreground).Color);

            Link("дальше").DoClick();
            Wait("Вторая страница");
            Settle();
            Assert.Equal("Вторая", Selected());
            NavigationCommands.BrowseBack.Execute(null, window);
            Wait("Привет");
            Link("сюда").DoClick();
            Wait("Привет");

            window.Search("РЕЛЕ страница");
            Settle();
            Assert.Equal("Вторая", Assert.Single(window.Contents.Items.Cast<TopicItem>()).Title);
            Assert.Equal("1 page", window.Count.Text);
            window.Search("чего нет");
            Assert.Equal("nothing", window.Count.Text);
            window.Search("");
            Settle();
            Assert.Equal(2, window.Contents.Items.Count);
        }
        finally { window.Close(); }
    });

    /// <summary>The help of real apps, which are not part of this repository.</summary>
    [Fact]
    public void Real_ones_can_be_read()
    {
        var folder = Environment.GetEnvironmentVariable("SIXSEVEN_APPS");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "SIXSEVEN_APPS is not set.");
        var count = 0;
        foreach (var app in Directory.GetFiles(folder!, "*.etsapp"))
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(app);
            // One app has only something like an empty file there.
            foreach (var entry in zip.Entries.Where(e => e.Name.EndsWith(".chm", StringComparison.OrdinalIgnoreCase) && e.Length > 100))
            {
                var all = new MemoryStream();
                using (var s = entry.Open()) s.CopyTo(all);
                HelpFile file;
                try { file = new HelpFile(all.ToArray()); }
                catch (InvalidDataException e) { Assert.Fail($"{Path.GetFileName(app)} {entry.FullName}, {all.Length} bytes: {e}"); return; }
                foreach (var name in file.Names) Assert.NotNull(file.Read(name) ?? (name.StartsWith('/') ? null : []));
                foreach (var t in file.Topics.SelectMany(t => t.All).Where(t => t.Page != null && !t.Page.Contains(':'))) Assert.True(file.Read(HelpWindow.NameOf(t.Page!)) != null, $"{Path.GetFileName(app)} {entry.Name}: no {t.Page}");
                count++;
            }
        }
        Assert.True(count > 0);
    }
}
