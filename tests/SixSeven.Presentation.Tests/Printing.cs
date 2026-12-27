using System.IO;
using System.IO.Compression;
using System.IO.Packaging;
using System.Printing;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Documents.Serialization;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Xps;
using System.Windows.Xps.Packaging;
using Portable.Printing;
using HiddenHost = Portable.Windows.HiddenHost;
using Pick = Portable.Windows.Pick;

namespace SixSeven.Presentation.Tests;

/// <summary>Printing, up to the point where the paper would come out.</summary>
public sealed partial class PrintingTests : IDisposable
{
    private sealed class Desk(string name, bool isPlain = false) : Printer(name)
    {
        public List<PrintWork> Works { get; } = [];
        public override bool HasColor => !isPlain;
        public override bool HasTwoSides => !isPlain;
        public override int MostCopies => isPlain ? 1 : 99;
        public override Paper Usual => Papers[0];
        public override (int Left, int Top, int Right, int Bottom) Edge => (50, 40, 30, 60);
        public override int? Print(PrintWork work)
        {
            Works.Add(work);
            return Works.Count;
        }
    }

    private readonly Desk _office = new("Office"), _plain = new("Plain", true);
    private readonly string _folder = Directory.CreateTempSubdirectory("printing").FullName;

    public PrintingTests() => Printers.Source = () => [_plain, _office, new PdfPrinter(), _office];
    public void Dispose()
    {
        Printers.Source = null;
        HiddenHost.Picker = null;
        Directory.Delete(_folder, true);
    }

    private static PrintQueue Queue(string name) => new LocalPrintServer().GetPrintQueue(name);

    private static FlowDocument Text(int paragraphs)
    {
        var d = new FlowDocument { PagePadding = new Thickness(60), ColumnWidth = double.PositiveInfinity, FontFamily = new FontFamily("Arial"), FontSize = 16 };
        for (var i = 1; i <= paragraphs; i++) d.Blocks.Add(new Paragraph(new Run($"Paragraph {i}: schön, 5 €")));
        return d;
    }
    private static DocumentPaginator Paginator(FlowDocument d, double width, double height)
    {
        var p = ((IDocumentPaginatorSource)d).DocumentPaginator;
        p.PageSize = new(width, height);
        return p;
    }

    /// <summary>The streams of a PDF without their packing, and around them all that is said about pages and fonts.</summary>
    private static (string Plain, string Streams) Read(byte[] pdf)
    {
        var all = Encoding.Latin1.GetString(pdf);
        var streams = new StringBuilder();
        foreach (Match m in Stream().Matches(all))
        {
            var at = m.Index + m.Length;
            try
            {
                using var z = new ZLibStream(new MemoryStream(pdf, at, pdf.Length - at), CompressionMode.Decompress);
                var bytes = new MemoryStream();
                z.CopyTo(bytes);
                streams.Append(Encoding.Latin1.GetString(bytes.ToArray())).Append('\n');
            }
            catch (InvalidDataException) { }
        }
        return (Stream().Replace(all, "\n"), streams.ToString());
    }
    private static void Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) Robot.Wait(20);
        Assert.True(done());
    }

    [GeneratedRegex(@"stream\r?\n")]
    private static partial Regex Stream();

    [Fact]
    public void Tells_what_the_printers_can_do() => Program.Do(() =>
    {
        var all = new LocalPrintServer().GetPrintQueues().Select(static q => q.Name).ToArray();
        Assert.Equal(["Plain", "Office", "PDF file", "Office"], all);
        Assert.Equal("Office", LocalPrintServer.GetDefaultPrintQueue().FullName);

        var q = Queue("Office");
        var can = q.GetPrintCapabilities();
        Assert.Contains(can.PageMediaSizeCapability, static s => s.PageMediaSizeName == PageMediaSizeName.ISOA4 && Math.Abs(s.Width!.Value - 793.7) < 1 && Math.Abs(s.Height!.Value - 1122.5) < 1);
        Assert.Contains(can.PageMediaSizeCapability, static s => s.PageMediaSizeName == PageMediaSizeName.NorthAmericaLetter);
        Assert.Equal([PageOrientation.Landscape, PageOrientation.Portrait], can.PageOrientationCapability.Where(static o => o is PageOrientation.Landscape or PageOrientation.Portrait).Order());
        Assert.Contains(Duplexing.TwoSidedLongEdge, can.DuplexingCapability);
        Assert.Contains(OutputColor.Color, can.OutputColorCapability);
        Assert.Equal(99, can.MaxCopyCount);
        Assert.Equal(793.7, can.OrientedPageMediaWidth!.Value, 0);
        // The edge that stays white, as it was said above in tenths of a millimetre.
        Assert.Equal(50 / 254.0 * 96, can.PageImageableArea.OriginWidth, 0);
        Assert.Equal(40 / 254.0 * 96, can.PageImageableArea.OriginHeight, 0);
        Assert.Equal((2100 - 80) / 254.0 * 96, can.PageImageableArea.ExtentWidth, 0.5);
        Assert.DoesNotContain(Duplexing.TwoSidedLongEdge, Queue("Plain").GetPrintCapabilities().DuplexingCapability);

        var lying = q.GetPrintCapabilities(new PrintTicket { PageOrientation = PageOrientation.Landscape, PageMediaSize = new(PageMediaSizeName.ISOA3) });
        Assert.Equal((1587, 1122), ((int)lying.OrientedPageMediaWidth!, (int)lying.OrientedPageMediaHeight!));

        Assert.Throws<PrintQueueException>(() => Queue("Nobody"));
    });

    [Fact]
    public void Puts_tickets_together() => Program.Do(() =>
    {
        var q = Queue("Office");
        var usual = q.DefaultPrintTicket;
        Assert.Equal((PageMediaSizeName.ISOA4, PageOrientation.Portrait, 1), (usual.PageMediaSize.PageMediaSizeName, usual.PageOrientation, usual.CopyCount));
        Assert.Equal((794, 1123), ((int)Math.Round(usual.PageMediaSize.Width!.Value), (int)Math.Round(usual.PageMediaSize.Height!.Value)));
        var t = q.MergeAndValidatePrintTicket(usual, new PrintTicket { CopyCount = 3, PageOrientation = PageOrientation.Landscape, Duplexing = Duplexing.TwoSidedShortEdge }).ValidatedPrintTicket;
        Assert.Equal((PageMediaSizeName.ISOA4, PageOrientation.Landscape, 3, Duplexing.TwoSidedShortEdge), (t.PageMediaSize.PageMediaSizeName, t.PageOrientation, t.CopyCount, t.Duplexing));
        // A size without a name stays one.
        var own = q.MergeAndValidatePrintTicket(usual, new PrintTicket { PageMediaSize = new(PageMediaSizeName.ISOA5) }).ValidatedPrintTicket.PageMediaSize;
        Assert.Equal((PageMediaSizeName.ISOA5, 559), (own.PageMediaSizeName, (int)own.Width!.Value));
        // This one prints once, and on one side.
        var plain = Queue("Plain").MergeAndValidatePrintTicket(usual, t).ValidatedPrintTicket;
        Assert.Equal((1, OutputColor.Monochrome), (plain.CopyCount ?? 1, plain.OutputColor ?? OutputColor.Monochrome));
    });

    [Fact]
    public void Prints_a_document_with_what_is_on_the_tickets() => Program.Do(() =>
    {
        var q = Queue("Office");
        q.CurrentJobSettings.Description = "Report";
        var writer = PrintQueue.CreateXpsDocumentWriter(q);
        var (asked, told) = (new List<string>(), new List<string>());
        writer.WritingPrintTicketRequired += (_, e) =>
        {
            asked.Add($"{e.CurrentPrintTicketLevel.ToString()[5..^11]} {e.Sequence}");
            if (e.CurrentPrintTicketLevel == System.Windows.Xps.Serialization.PrintTicketLevel.FixedDocumentSequencePrintTicket)
                e.CurrentPrintTicket = new() { CopyCount = 2, Duplexing = Duplexing.TwoSidedLongEdge, OutputColor = OutputColor.Monochrome, Collation = Collation.Uncollated };
        };
        writer.WritingProgressChanged += (_, e) => told.Add($"{e.WritingLevel.ToString()[5..^15]} {e.Number}");
        writer.Write(Paginator(Text(40), 793.7, 1122.5));

        var work = Assert.Single(_office.Works);
        Assert.Equal(("Report", 2, Sides.LongEdge, true, false, false, "A4"), (work.Name, work.Copies, work.Sides, work.IsGrey, work.IsCollated, work.IsLandscape, work.Paper!.Name));
        Assert.Equal(2, work.Sheets.Count);
        Assert.Equal(["DocumentSequence 1", "Document 1", "Page 1", "Page 2"], asked);
        Assert.Equal(["Page 1", "Page 2", "Document 1", "DocumentSequence 1"], told);
        Assert.Throws<XpsWriterException>(() => writer.Write(new Canvas()));
        Assert.Equal((2, 2, true), (q.GetJob(1).NumberOfPages, q.GetJob(1).NumberOfPagesPrinted, q.GetJob(1).IsCompleted));
    });

    [Fact]
    public void Follows_the_page_when_nobody_says_how_it_lies() => Program.Do(() =>
    {
        PrintQueue.CreateXpsDocumentWriter(Queue("Office")).Write(Paginator(Text(1), 1122.5, 793.7));
        PrintQueue.CreateXpsDocumentWriter(Queue("Office")).Write(Paginator(Text(1), 816, 1056));
        PrintQueue.CreateXpsDocumentWriter(Queue("Office")).Write(Paginator(Text(1), 1122.5, 793.7), new PrintTicket { PageOrientation = PageOrientation.Portrait, PageMediaSize = new(PageMediaSizeName.ISOA3) });
        Assert.Equal([("A4", true), ("Letter", false), ("A3", false)], _office.Works.Select(static w => (w.Paper!.Name, w.IsLandscape)));
    });

    [Fact]
    public void Puts_several_pages_on_one_side() => Program.Do(() =>
    {
        var pages = new FixedDocument();
        for (var i = 0; i < 5; i++)
        {
            var page = new FixedPage { Width = 793.7, Height = 1122.5, Children = { new Rectangle { Width = 793.7, Height = 1122.5, Fill = i == 0 ? Brushes.Red : Brushes.Blue } } };
            var content = new PageContent();
            ((System.Windows.Markup.IAddChild)content).AddChild(page);
            pages.Pages.Add(content);
        }
        PrintQueue.CreateXpsDocumentWriter(Queue("Office")).Write(pages, new PrintTicket { PagesPerSheet = 2, PagesPerSheetDirection = PagesPerSheetDirection.RightBottom });
        var work = Assert.Single(_office.Works);
        Assert.Equal((3, true), (work.Sheets.Count, work.IsLandscape));
        using var picture = new SkiaSharp.SKBitmap((int)work.Sheets[0].Width, (int)work.Sheets[0].Height);
        using (var c = new SkiaSharp.SKCanvas(picture)) c.DrawPicture(work.Sheets[0].Picture);
        Assert.Equal(SkiaSharp.SKColors.Red, picture.GetPixel(picture.Width / 4, picture.Height / 2));
        Assert.Equal(SkiaSharp.SKColors.Blue, picture.GetPixel(picture.Width * 3 / 4, picture.Height / 2));
    });

    [Fact]
    public void Writes_a_pdf_with_letters_in_it() => Program.Do(() =>
    {
        var path = System.IO.Path.Combine(_folder, "out.pdf");
        Pick? asked = null;
        HiddenHost.Picker = p => { asked = p; return [path]; };
        var q = Queue("PDF file");
        q.CurrentJobSettings.Description = "Plan 1/2";
        PrintQueue.CreateXpsDocumentWriter(q).Write(Paginator(Text(40), 793.7, 1122.5));
        Assert.Equal((true, "Plan 1_2", "pdf"), (asked!.Save, asked.Name, asked.Extension));
        var (plain, streams) = Read(File.ReadAllBytes(path));
        Assert.StartsWith("%PDF-", plain);
        Assert.Equal(2, Regex.Count(plain, @"/Type /Page\b(?!s)"));
        Assert.Contains("/MediaBox [0 0 595", plain);
        Assert.Contains("/BaseFont", plain);
        // The letters are known by their numbers in Unicode: an "ö" and a "€" are among them.
        Assert.Matches("(?i)<00F6>", streams);
        Assert.Matches("(?i)<20AC>", streams);
        Assert.DoesNotContain("/Subtype /Image", plain);

        // Whoever thinks better of it has printed nothing, and hears about it when they want to.
        HiddenHost.Picker = static _ => [];
        Assert.Throws<PrintingCanceledException>(() => PrintQueue.CreateXpsDocumentWriter(q).Write(new Canvas { Width = 10, Height = 10 }));
        var w = PrintQueue.CreateXpsDocumentWriter(q);
        var cancelled = 0;
        w.WritingCancelled += (_, _) => cancelled++;
        w.Write(new Canvas { Width = 10, Height = 10 });
        Assert.Equal(1, cancelled);
    });

    [Fact]
    public void Writes_an_xps_document_and_reads_it_again() => Program.Do(() =>
    {
        var path = System.IO.Path.Combine(_folder, "out.xps");
        using (var document = new XpsDocument(path, FileAccess.ReadWrite))
        {
            var writer = XpsDocument.CreateXpsDocumentWriter(document);
            Assert.NotNull(writer);
            var pages = 0;
            writer.WritingProgressChanged += (_, e) => pages += e.WritingLevel == WritingProgressChangeLevel.FixedPageWritingProgress ? 1 : 0;
            writer.Write(Paginator(Text(40), 793.7, 1122.5));
            Assert.Equal(2, pages);
        }
        using (var document = new XpsDocument(path, FileAccess.Read))
        {
            var all = document.GetFixedDocumentSequence();
            Assert.Equal(2, all.DocumentPaginator.PageCount);
            var page = (FixedPage)all.References[0].GetDocument(false).Pages[0].GetPageRoot(false);
            var text = string.Concat(Glyphs(page).Select(static g => g.UnicodeString));
            Assert.Contains("Paragraph 1: schön, 5 €", text);

            // And from there to a printer, page by page.
            PrintQueue.CreateXpsDocumentWriter(Queue("Office")).Write(all);
            Assert.Equal((2, "A4"), (Assert.Single(_office.Works).Sheets.Count, _office.Works[0].Paper!.Name));
        }
        Queue("Office").AddJob("From a file", path, false);
        Assert.Equal(("From a file", 2), (_office.Works[1].Name, _office.Works[1].Sheets.Count));
        var job = Queue("Office").AddJob("From a stream");
        using (var from = File.OpenRead(path)) from.CopyTo(job.JobStream);
        job.JobStream.Close();
        Assert.Equal(("From a stream", 2), (_office.Works[2].Name, _office.Works[2].Sheets.Count));
    });

    [Fact]
    public void Takes_a_paper_of_any_size_for_a_file() => Program.Do(() =>
    {
        var path = System.IO.Path.Combine(_folder, "label.pdf");
        HiddenHost.Picker = _ => [path];
        PrintQueue.CreateXpsDocumentWriter(Queue("PDF file")).Write(new Border { Width = 50, Height = 20 }, new PrintTicket { PageMediaSize = new(384, 192), PageOrientation = PageOrientation.Landscape });
        if (Environment.GetEnvironmentVariable("SIXSEVEN_KEEP") is { } keep) File.Copy(path, System.IO.Path.Combine(keep, "label.pdf"), true);
        // Four by two inches, with 72 points each.
        Assert.Matches(@"/MediaBox \[0 0 28[78](\.\d+)? 14[34](\.\d+)?\]", Read(File.ReadAllBytes(path)).Plain);
    });

    private static IEnumerable<Glyphs> Glyphs(DependencyObject o)
    {
        if (o is Glyphs g) yield return g;
        foreach (var child in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) foreach (var x in Glyphs(child)) yield return x;
    }

    [Fact]
    public void Keeps_pictures_and_brushes_in_an_xps_document() => Program.Do(() =>
    {
        var picture = new System.Windows.Media.Imaging.WriteableBitmap(4, 4, 96, 96, PixelFormats.Bgr32, null);
        picture.WritePixels(new(0, 0, 4, 4), Enumerable.Repeat(0x00FF00, 16).ToArray(), 16, 0);
        var page = new Canvas
        {
            Width = 200, Height = 200,
            Children =
            {
                new Ellipse { Width = 80, Height = 80, Fill = new LinearGradientBrush(Colors.Red, Colors.Yellow, 0), Stroke = Brushes.Black },
                new Image { Source = picture, Width = 40, Height = 40, Margin = new Thickness(100, 0, 0, 0) },
                new TextBlock { Text = "x", FontFamily = new FontFamily("Arial"), Margin = new Thickness(0, 100, 0, 0) },
            },
        };
        page.Measure(new(200, 200));
        page.Arrange(new(0, 0, 200, 200));
        var stream = new MemoryStream();
        using (var package = Package.Open(stream, FileMode.Create, FileAccess.ReadWrite))
        using (var document = new XpsDocument(package))
        {
            var pages = XpsDocument.CreateXpsDocumentWriter(document).CreateVisualsCollator();
            pages.BeginBatchWrite();
            pages.Write(page);
            pages.Write(page, new PrintTicket { PageOrientation = PageOrientation.Landscape });
            pages.EndBatchWrite();
        }
        using var again = Package.Open(new MemoryStream(stream.ToArray()), FileMode.Open, FileAccess.Read);
        var parts = again.GetParts().Select(static p => p.ContentType).ToList();
        Assert.Equal(2, parts.Count(static p => p.EndsWith("fixedpage+xml", StringComparison.Ordinal)));
        Assert.Contains(parts, static p => p.StartsWith("image/", StringComparison.Ordinal));
        Assert.Contains(parts, static p => p.Contains("opentype", StringComparison.Ordinal));
        Assert.Contains(parts, static p => p.Contains("printticket", StringComparison.Ordinal));
    });

    [Fact]
    public void Prints_while_the_windows_go_on() => Program.Do(() =>
    {
        WritingCompletedEventArgs? done = null;
        var writer = PrintQueue.CreateXpsDocumentWriter(Queue("Office"));
        writer.WritingCompleted += (_, e) => done = e;
        writer.WriteAsync(Paginator(Text(40), 793.7, 1122.5), "state");
        Assert.Null(done);
        Until(() => done != null);
        Assert.Equal((false, "state", null), (done!.Cancelled, (string)done.UserState!, done.Error));
        Assert.Equal(2, Assert.Single(_office.Works).Sheets.Count);

        done = null;
        writer = PrintQueue.CreateXpsDocumentWriter(Queue("Office"));
        writer.WritingCompleted += (_, e) => done = e;
        writer.WriteAsync(Paginator(Text(40), 793.7, 1122.5));
        writer.CancelAsync();
        Until(() => done != null);
        Assert.True(done!.Cancelled);
        Assert.Single(_office.Works);
    });

    [Fact]
    public void Asks_before_it_prints() => Program.Do(() =>
    {
        var dialog = new PrintDialog { UserPageRangeEnabled = true, MinPage = 1, MaxPage = 9 };
        Assert.Equal(793.7, dialog.PrintableAreaWidth, 0);

        PrintDialogWith(dialog, w =>
        {
            Choose(w, "Printers", 0);
            Assert.False(Find<TextBox>(w, "Copies").IsEnabled);
            Choose(w, "Printers", 1);
            Find<TextBox>(w, "Copies").Text = "3";
            Choose(w, "Orientation", 1);
            Choose(w, "Papers", 1);
            Assert.Equal(["One-sided", "Two-sided, long edge", "Two-sided, short edge"], Find<ComboBox>(w, "Sides").Items.Cast<object>().Select(static s => s.ToString()));
            Choose(w, "Sides", 2);
            Find<RadioButton>(w, null, "_Pages").IsChecked = true;
            Find<TextBox>(w, "Range").Text = "8-12";
            Assert.Equal(["Enter a page or a page range between 1 and 9, for example 1-9."], Robot.Said(() => Find<Button>(w, "Accept").RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
            Assert.True(w.IsVisible);
            Find<TextBox>(w, "Range").Text = "2-4";
        }, true);
        Assert.Equal(("Office", 3, PageOrientation.Landscape, PageMediaSizeName.ISOA3, Duplexing.TwoSidedShortEdge),
            (dialog.PrintQueue.FullName, dialog.PrintTicket.CopyCount, dialog.PrintTicket.PageOrientation, dialog.PrintTicket.PageMediaSize.PageMediaSizeName, dialog.PrintTicket.Duplexing));
        Assert.Equal((PageRangeSelection.UserPages, 2, 4), (dialog.PageRangeSelection, dialog.PageRange.PageFrom, dialog.PageRange.PageTo));
        Assert.Equal(1587.4, dialog.PrintableAreaWidth, 0);

        dialog.PrintVisual(new Border { Width = 100, Height = 100, Background = Brushes.Green }, "Green");
        var work = Assert.Single(_office.Works);
        Assert.Equal(("Green", 3, true, "A3", Sides.ShortEdge), (work.Name, work.Copies, work.IsLandscape, work.Paper!.Name, work.Sides));

        // What was chosen is there again, and a change of mind changes nothing.
        PrintDialogWith(dialog, w =>
        {
            Assert.Equal("3", Find<TextBox>(w, "Copies").Text);
            Assert.Equal(1, Find<ComboBox>(w, "Papers").SelectedIndex);
            Find<TextBox>(w, "Copies").Text = "7";
        }, false);
        Assert.Equal(3, dialog.PrintTicket.CopyCount);
    });

    [Fact]
    public void Understands_what_cups_says_of_a_printer()
    {
        var said = CupsPrinter.Options("Ink/Grayscale: *COLOR MONO\nPageSize/Media Size: *A4 4X6FULL A6 ENV10 Letter 210x99mm iso_a3_297x420mm Custom.WIDTHxHEIGHT\nDuplex/2-Sided: None *DuplexNoTumble\n");
        var (papers, usual) = CupsPrinter.PapersOf(said["PageSize"]);
        Assert.Equal("A4, A6, Envelope #10, Letter, 210x99mm, A3", string.Join(", ", papers.Select(static p => p.Name)));
        Assert.Equal(("A4", 9), (usual!.Name, usual.Number));
        Assert.Equal((990, 2100), (papers[4].Width, papers[4].Height));
        Assert.Equal(3, said.Count);

        var work = new PrintWork("A plan") { Copies = 2, IsCollated = false, Sides = Sides.ShortEdge, IsGrey = true, Paper = papers[5] };
        Assert.Equal("-d|Desk|-t|A plan|-n|2|-o|media=iso_a3_297x420mm|-o|collate=false|-o|sides=two-sided-short-edge|-o|print-color-mode=monochrome|--|/x.pdf", string.Join('|', CupsPrinter.Arguments("Desk", work, "/x.pdf")));
    }

    /// <summary>The programs of CUPS are played by scripts here: no printer of this computer is ever asked.</summary>
    [Fact]
    public void Prints_with_cups() => Program.Do(() =>
    {
        if (OperatingSystem.IsWindows()) return;
        void Script(string name, string text)
        {
            var path = System.IO.Path.Combine(_folder, name);
            File.WriteAllText(path, "#!/bin/sh\n" + text);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        Script("lpstat", "case $1 in -e) echo Hall; echo Desk;; -d) echo 'system default destination: Desk';; *) echo '  Description: By the window';; esac\n");
        Script("lpoptions", "echo 'PageSize/Media Size: Letter *A4'; echo 'Duplex/Both: *None DuplexTumble'\n");
        Script("lp", $"for a in \"$@\"; do printf '%s\\n' \"$a\"; last=$a; done > {_folder}/said; cp \"$last\" {_folder}/printed.pdf; echo 'request id is Desk-17 (1 file(s))'\n");
        var before = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", _folder + ":" + before);
            var all = CupsPrinter.All(out var usual);
            Printers.Source = () => all;
            Assert.Equal(("Desk", "Hall", "Desk"), (usual, all[0].Name, all[1].Name));
            var q = Queue("Desk");
            Assert.Equal(("By the window", PageMediaSizeName.ISOA4), (q.Comment, q.DefaultPrintTicket.PageMediaSize.PageMediaSizeName));
            q.CurrentJobSettings.Description = "Two pages";
            PrintQueue.CreateXpsDocumentWriter(q).Write(Paginator(Text(40), 793.7, 1122.5), new PrintTicket { CopyCount = 2 });
            Assert.Equal(17, q.GetJob(17).JobIdentifier);
            Assert.StartsWith("-d|Desk|-t|Two pages|-n|2|-o|media=A4", string.Join('|', File.ReadAllLines(System.IO.Path.Combine(_folder, "said"))));
            Assert.Equal(2, Regex.Count(Read(File.ReadAllBytes(System.IO.Path.Combine(_folder, "printed.pdf"))).Plain, @"/Type /Page\b(?!s)"));
        }
        finally { Environment.SetEnvironmentVariable("PATH", before); }
    });

    /// <summary>Windows brings a printer that writes a file, so its whole way can be gone without any paper.</summary>
    [Fact]
    public void Prints_with_windows()
    {
        if (!OperatingSystem.IsWindows()) return;
        var file = WindowsPrinter.All(out _).FirstOrDefault(static p => p.Name == "Microsoft Print to PDF");
        if (file == null) return;
        Assert.Contains(file.Papers, static p => p is { Number: 9, Width: 2100, Height: 2970 });
        Assert.True(file.Resolution >= 300);
        var work = new PrintWork("Test of a program") { Paper = file.Papers.First(static p => p.Number == 11), File = System.IO.Path.Combine(_folder, "windows.pdf") };
        for (var i = 0; i < 2; i++)
        {
            using var r = new SkiaSharp.SKPictureRecorder();
            using var p = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Green };
            r.BeginRecording(new(0, 0, 559, 794)).DrawCircle(280, 400, 200, p);
            work.Sheets.Add(new(r.EndRecording(), 559.4, 793.7));
        }
        // One that lies: it is turned, and its left side comes to the top.
        using (var r = new SkiaSharp.SKPictureRecorder())
        {
            using var p = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Red };
            r.BeginRecording(new(0, 0, 794, 559)).DrawRect(40, 40, 100, 479, p);
            work.Sheets.Add(new(r.EndRecording(), 793.7, 559.4));
        }
        Assert.True(file.Print(work) > 0);
        // It is written by the spooler, which goes on after the program has finished.
        var all = Array.Empty<byte>();
        for (var i = 0; i < 100 && !(all.Length > 0 && Encoding.Latin1.GetString(all).Contains("%%EOF", StringComparison.Ordinal)); i++)
        {
            Thread.Sleep(100);
            try { all = File.ReadAllBytes(work.File); } catch (IOException) { }
        }
        var plain = Encoding.Latin1.GetString(all);
        Assert.StartsWith("%PDF-", plain);
        if (Environment.GetEnvironmentVariable("SIXSEVEN_KEEP") is { } keep) File.Copy(work.File, System.IO.Path.Combine(keep, "windows.pdf"), true);
        Assert.Matches(@"/MediaBox\s*\[\s*0(\.0)? 0(\.0)? (419|420)(\.\d+)? (595|596)", plain);
    }

    private static void PrintDialogWith(PrintDialog dialog, Action<Window> use, bool accept)
    {
        Exception? failed = null;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            var w = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(static s => s.RootVisual).OfType<Window>().Single(static w => w.Title == "Print");
            try
            {
                use(w);
                if (accept) Find<Button>(w, "Accept").RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            catch (Exception e) { failed = e; }
            if (w.IsVisible) w.Close();
        });
        var answer = dialog.ShowDialog();
        if (failed != null) throw new InvalidOperationException(failed.Message, failed);
        Assert.Equal(accept, answer);
    }
    private static void Choose(Window w, string name, int index) => Find<ComboBox>(w, name).SelectedIndex = index;
    private static T Find<T>(DependencyObject o, string? name, string? content = null) where T : FrameworkElement
    {
        IEnumerable<T> All(DependencyObject o) => LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(All).Concat(o is T t ? [t] : []);
        return All(o).Single(e => name != null ? e.Name == name : content!.Equals((e as ContentControl)?.Content));
    }
}
