using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Interop;
using System.Windows.Threading;
using Portable.Printing;
using SkiaSharp;
using F = System.Windows.Forms;
using HiddenHost = Portable.Windows.HiddenHost;

namespace SixSeven.Toolkits.Tests;

/// <summary>What older apps print: System.Drawing.Printing. Nothing here reaches paper.</summary>
#pragma warning disable CA1416
public sealed class Printed : Desk, IDisposable
{
    private sealed class Office() : Printer("Office")
    {
        public List<PrintWork> Works { get; } = [];
        public override bool HasTwoSides => true;
        public override int MostCopies => 99;
        public override (int, int, int, int) Edge => (50, 50, 50, 50);
        public override int? Print(PrintWork work) { Works.Add(work); return Works.Count; }
    }

    private readonly Office _office = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("printed").FullName;
    /// <summary>On Windows it is Windows that prints, and it knows its own printers only.</summary>
    private static bool IsOurs => Portable.Drawing.Own.IsOn;

    public Printed() => Printers.Source = () => [_office, new PdfPrinter()];
    public void Dispose()
    {
        (Printers.Source, HiddenHost.Picker) = (null, null);
        Directory.Delete(_folder, true);
    }

    private static PrintDocument Two(List<string> said, Action<PrintPageEventArgs>? more = null)
    {
        var d = new PrintDocument { DocumentName = "Two pages", PrintController = new StandardPrintController() };
        var page = 0;
        d.BeginPrint += (_, _) => said.Add("begin");
        d.QueryPageSettings += (_, e) => e.PageSettings.Landscape = page == 1;
        d.PrintPage += (_, e) =>
        {
            page++;
            said.Add($"{page}: {e.PageBounds.Width}x{e.PageBounds.Height} {e.MarginBounds.X},{e.MarginBounds.Y}");
            e.Graphics!.FillRectangle(System.Drawing.Brushes.Red, 100, 200, 300, 100);
            using var font = new Font("Arial", 20);
            e.Graphics.DrawString("Printed", font, System.Drawing.Brushes.Black, 100, 400);
            more?.Invoke(e);
            e.HasMorePages = page < 2;
        };
        d.EndPrint += (_, _) => said.Add("end");
        return d;
    }

    /// <summary>The same numbers on every system: on Windows they come from Windows.</summary>
    [Fact]
    public void Prints_into_a_file()
    {
        var name = IsOurs ? "PDF file" : "Microsoft Print to PDF";
        if (!PrinterSettings.InstalledPrinters.Cast<string>().Contains(name)) return;
        var path = Path.Combine(_folder, "two.pdf");
        var said = new List<string>();
        var (unit, dpi, width) = (GraphicsUnit.World, 0f, 0f);
        using (var d = Two(said, e => { using var f = new Font("Arial", 20); (unit, dpi, width) = (e.Graphics!.PageUnit, e.Graphics.DpiX, e.Graphics.MeasureString("Printed", f).Width); }))
        {
            d.PrinterSettings.PrinterName = name;
            Assert.True(d.PrinterSettings.IsValid);
            d.DefaultPageSettings.PaperSize = d.PrinterSettings.PaperSizes.Cast<PaperSize>().First(p => p.Kind == PaperKind.A4);
            (d.PrinterSettings.PrintToFile, d.PrinterSettings.PrintFileName) = (true, path);
            d.Print();
        }
        Assert.Equal(["begin", "1: 827x1169 100,100", "2: 1169x827 100,100", "end"], said);
        Assert.Equal((GraphicsUnit.Display, true), (unit, dpi >= 300));
        // In hundredths of an inch: a word of 20 points has some 90 of them.
        Assert.InRange(width, 85, 120);

        var text = "";
        for (var i = 0; i < 100 && !text.Contains("%%EOF", StringComparison.Ordinal); i++)
        {
            try { text = Encoding.Latin1.GetString(File.ReadAllBytes(path)); } catch (IOException) { }
            if (!text.Contains("%%EOF", StringComparison.Ordinal)) Thread.Sleep(100);
        }
        Assert.Equal(["595x842", "842x595"], Regex.Matches(text, @"/MediaBox\s*\[\s*\S+ \S+ (\S+) ([\d.]+)").Select(m => $"{Number(m, 1):0}x{Number(m, 2):0}"));
        static double Number(Match m, int group) => double.Parse(m.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Prints_on_a_printer()
    {
        if (!IsOurs) return;
        Assert.Equal(["Office", "PDF file"], PrinterSettings.InstalledPrinters.Cast<string>());
        var said = new List<string>();
        using var d = Two(said);
        Assert.Equal("PDF file", d.PrinterSettings.PrinterName);
        d.PrinterSettings.PrinterName = "Office";
        Assert.Equal((true, true, 99), (d.PrinterSettings.CanDuplex, d.PrinterSettings.SupportsColor, d.PrinterSettings.MaximumCopies));
        (d.PrinterSettings.Copies, d.PrinterSettings.Duplex) = (3, Duplex.Vertical);
        Assert.Equal(50 / 2.54, d.DefaultPageSettings.HardMarginX, 1.0);
        d.Print();

        var work = Assert.Single(_office.Works);
        Assert.Equal(("Two pages", 3, Sides.LongEdge, 2, false), (work.Name, work.Copies, work.Sides, work.Sheets.Count, work.IsLandscape));
        Assert.True(work.Sheets[1].Width > work.Sheets[1].Height);

        // Half a centimetre from the edge it begins; an inch has 96 points here, and the program counts a hundred.
        using var b = new SKBitmap((int)work.Sheets[0].Width, (int)work.Sheets[0].Height);
        using (var c = new SKCanvas(b)) { c.Clear(SKColors.White); c.DrawPicture(work.Sheets[0].Picture); }
        const int edge = 19;
        Assert.Equal(SKColors.Red, b.GetPixel(edge + 98, edge + 194));
        Assert.Equal(SKColors.White, b.GetPixel(edge + 94, edge + 194));
        Assert.Equal(SKColors.Red, b.GetPixel(edge + 382, edge + 286));
        Assert.Equal(SKColors.White, b.GetPixel(edge + 386, edge + 286));
        Assert.Contains(Enumerable.Range(edge + 96, 80).SelectMany(x => Enumerable.Range(edge + 384, 30).Select(y => b.GetPixel(x, y))), p => p == SKColors.Black);
    }

    /// <summary>
    /// A page goes to the printer after the program has drawn all of it. Most programs put a bitmap away as soon as it
    /// is drawn, and the page has it all the same, also one whose colours were changed on the way.
    /// </summary>
    [Fact]
    public void A_bitmap_that_is_gone_is_printed_all_the_same()
    {
        if (!IsOurs) return;
        static Bitmap Filled(Color with)
        {
            var b = new Bitmap(16, 16);
            using var g = Graphics.FromImage(b);
            g.Clear(with);
            return b;
        }
        var others = new List<Bitmap>();
        try
        {
            using var d = Two([], e =>
            {
                if (others.Count > 0) return;
                using (var b = Filled(Color.Blue)) e.Graphics!.DrawImage(b, 500, 200);
                // What was blue comes out green.
                using var turned = new System.Drawing.Imaging.ImageAttributes();
                turned.SetColorMatrix(new([[1, 0, 0, 0, 0], [0, 1, 0, 0, 0], [0, 1, 0, 0, 0], [0, 0, 0, 1, 0], [0, 0, 0, 0, 1]]));
                using (var b = Filled(Color.Blue)) e.Graphics!.DrawImage(b, new Rectangle(600, 200, 16, 16), 0, 0, 16, 16, GraphicsUnit.Pixel, turned);
                // Others come after them. They are as large, so some of them get the memory that those had.
                using var all = new Bitmap(16, 16);
                using var g = Graphics.FromImage(all);
                for (var i = 0; i < 300; i++)
                {
                    others.Add(Filled(Color.Black));
                    g.DrawImage(others[^1], 0, 0);
                }
            });
            d.PrinterSettings.PrinterName = "Office";
            d.Print();

            var sheet = Assert.Single(_office.Works).Sheets[0];
            using var paper = new SKBitmap((int)sheet.Width, (int)sheet.Height);
            using (var c = new SKCanvas(paper)) { c.Clear(SKColors.White); c.DrawPicture(sheet.Picture); }
            // An inch has 96 points here, and the program counts a hundred. The bitmaps have 96 points to the inch.
            const int edge = 19;
            Assert.Equal(SKColors.Blue, paper.GetPixel(edge + 480 + 8, edge + 192 + 8));
            Assert.Equal(new SKColor(0, 255, 0), paper.GetPixel(edge + 576 + 8, edge + 192 + 8));
        }
        finally { others.ForEach(o => o.Dispose()); }
    }

    [Fact]
    public void Prints_nothing_when_the_user_changes_their_mind()
    {
        if (!IsOurs) return;
        HiddenHost.Picker = _ => null;
        var said = new List<string>();
        using var d = Two(said);
        d.Print();
        Assert.Equal(["begin", "end"], said);
        d.PrinterSettings.PrinterName = "None of this name";
        Assert.False(d.PrinterSettings.IsValid);
        Assert.Throws<InvalidPrinterException>(d.Print);
    }

    [Fact]
    public void Asks_with_a_dialog() => On(() =>
    {
        if (!IsOurs) return;
        using var d = Two([]);
        (d.PrinterSettings.PrinterName, d.PrinterSettings.MaximumPage) = ("Office", 9);
        var ask = new F.PrintDialog { Document = d, AllowSomePages = true };
        F.DialogResult Answer(Action<Window> use)
        {
            Exception? failed = null;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var w = PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<Window>().Single(w => w.Title == "Print");
                try { use(w); } catch (Exception e) { failed = e; }
                if (w.IsVisible) w.Close();
            });
            var answer = ask.ShowDialog();
            return failed == null ? answer : throw new InvalidOperationException(failed.Message, failed);
        }
        static T Find<T>(Window w, string name) where T : FrameworkElement => Below(w).OfType<T>().Single(e => e.Name == name);

        Assert.Equal(F.DialogResult.Cancel, Answer(w => Assert.Equal("Office", Find<ComboBox>(w, "Printers").SelectedItem.ToString())));
        Assert.Equal((short)1, d.PrinterSettings.Copies);
        Assert.Equal(F.DialogResult.OK, Answer(w =>
        {
            (Find<TextBox>(w, "Copies").Text, Find<ComboBox>(w, "Orientation").SelectedIndex) = ("2", 1);
            var papers = Find<ComboBox>(w, "Papers");
            papers.SelectedItem = papers.Items.Cast<object>().Single(p => p.ToString()!.StartsWith("A5 ", StringComparison.Ordinal));
            Find<TextBox>(w, "Range").Text = "2-3";
            Below(w).OfType<RadioButton>().Single(r => r.Content is "_Pages").IsChecked = true;
            Find<Button>(w, "Accept").RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }));
        var s = d.PrinterSettings;
        Assert.Equal((2, PrintRange.SomePages, 2, 3), (s.Copies, s.PrintRange, s.FromPage, s.ToPage));
        Assert.Equal((true, PaperKind.A5), (d.DefaultPageSettings.Landscape, d.DefaultPageSettings.PaperSize.Kind));
    });
}
