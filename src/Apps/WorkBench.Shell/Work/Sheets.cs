using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Portable.Printing;

namespace SixSeven.Host;

/// <summary>A document in the making. Headings, text and tables look the same in all reports.</summary>
internal class Sheets
{
    protected static readonly Brush Faint = Frozen(0xC8), Grey = Frozen(0x60), Shade = Frozen(0xF0);
    private static Brush Frozen(byte grey) { var b = new SolidColorBrush(Color.FromRgb(grey, grey, grey)); b.Freeze(); return b; }

    public Sheets(Size page) => Document = new FlowDocument
    {
        FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Foreground = Brushes.Black, Background = Brushes.White, TextAlignment = TextAlignment.Left,
        // One column however wide the page is, and at the bottom there is room for the number of the page.
        PageWidth = page.Width, PageHeight = page.Height, ColumnWidth = double.PositiveInfinity, PagePadding = new Thickness(56, 48, 48, 72),
    };

    public FlowDocument Document { get; }

    public void Head(string text, int level) => Document.Blocks.Add(new Paragraph(new Run(text.Trim()))
    {
        FontSize = level switch { 0 => 24, 1 => 18, 2 => 14, _ => 12 }, FontWeight = FontWeights.SemiBold, KeepWithNext = true,
        Margin = new Thickness(0, level switch { 0 => 0, 1 => 20, 2 => 14, _ => 8 }, 0, 4),
    });

    public void Text(string text, Brush? color = null) => Document.Blocks.Add(new Paragraph(new Run(text)) { Margin = new Thickness(0, 0, 0, 4), Foreground = color ?? Brushes.Black });

    /// <summary>Small cards beside each other, each with a big first line, to be cut out.</summary>
    public void Cells(int columns, IEnumerable<(string Big, string[] Lines)> cards)
    {
        var t = new System.Windows.Documents.Table { CellSpacing = 0, FontSize = 10.5, Margin = new Thickness(0) };
        for (var i = 0; i < columns; i++) t.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        var g = new TableRowGroup();
        foreach (var some in cards.Chunk(columns))
        {
            var row = new TableRow();
            foreach (var (big, lines) in some)
            {
                var text = new Paragraph { Margin = new Thickness(0) };
                text.Inlines.Add(new Run(big) { FontSize = 17, FontWeight = FontWeights.SemiBold });
                foreach (var l in lines) { text.Inlines.Add(new LineBreak()); text.Inlines.Add(new Run(l)); }
                row.Cells.Add(new TableCell(text) { Padding = new Thickness(8, 6, 8, 8), BorderBrush = Faint, BorderThickness = new Thickness(.75) });
            }
            g.Rows.Add(row);
        }
        t.RowGroups.Add(g);
        Document.Blocks.Add(t);
    }

    public void Table(double[] widths, string[]? heads, IEnumerable<string[]> rows, Func<string[], bool>? isHead = null)
    {
        var t = new System.Windows.Documents.Table { CellSpacing = 0, FontSize = 11, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var w in widths) t.Columns.Add(new TableColumn { Width = new GridLength(w, GridUnitType.Star) });
        var g = new TableRowGroup();
        void Add(string[] cells, bool head)
        {
            var row = new TableRow();
            foreach (var c in cells)
                row.Cells.Add(new TableCell(new Paragraph(new Run(c)) { Margin = new Thickness(0) })
                {
                    Padding = new Thickness(3, 1, 5, 2), BorderBrush = Faint, BorderThickness = new Thickness(0, 0, 0, .75), FontWeight = head ? FontWeights.SemiBold : FontWeights.Normal, Background = head ? Shade : null,
                });
            g.Rows.Add(row);
        }
        if (heads != null) Add(heads, true);
        foreach (var r in rows) Add(r, isHead?.Invoke(r) == true);
        t.RowGroups.Add(g);
        Document.Blocks.Add(t);
    }
}

/// <summary>The pages of a report with their numbers, or some of them.</summary>
internal sealed class ReportPages : DocumentPaginator
{
    private readonly FlowDocument _document;
    private readonly DocumentPaginator _pages;
    private readonly string _name;
    private readonly int _from, _to;

    public ReportPages(FlowDocument document, string name, int from = 1, int to = int.MaxValue)
    {
        (_document, _name) = (document, name);
        _pages = ((IDocumentPaginatorSource)document).DocumentPaginator;
        _pages.PageSize = new Size(document.PageWidth, document.PageHeight);
        _pages.ComputePageCount();
        (_from, _to) = (Math.Max(1, from), Math.Min(to, _pages.PageCount));
    }

    public override bool IsPageCountValid => true;
    public override int PageCount => Math.Max(0, _to - _from + 1);
    public override Size PageSize { get => _pages.PageSize; set { } }
    public override IDocumentPaginatorSource Source => _document;

    public override DocumentPage GetPage(int pageNumber)
    {
        var number = pageNumber + _from;
        var page = _pages.GetPage(number - 1);
        var all = new ContainerVisual();
        all.Children.Add(page.Visual);
        var foot = new DrawingVisual();
        using (var dc = foot.RenderOpen())
        {
            FormattedText Line(string text) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(_document.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 10, Brushes.DimGray, 1);
            var (left, right, y) = (_document.PagePadding.Left, PageSize.Width - _document.PagePadding.Right, PageSize.Height - 48);
            dc.DrawLine(new Pen(Brushes.Gray, .75), new Point(left, y - 4), new Point(right, y - 4));
            dc.DrawText(Line(_name), new Point(left, y));
            var count = Line($"{number} / {_pages.PageCount}");
            dc.DrawText(count, new Point(right - count.Width, y));
        }
        all.Children.Add(foot);
        return new DocumentPage(all, PageSize, new Rect(PageSize), new Rect(PageSize));
    }
}

/// <summary>Brings a document to a printer or into a file.</summary>
internal static class Printing
{
    /// <summary>The paper that is usual here.</summary>
    public static Size Usual => new PdfPrinter().Usual is var p ? new(Paper.ToUnits(p.Width), Paper.ToUnits(p.Height)) : default;

    /// <summary>What may go wrong, and has to be told and no more.</summary>
    public static bool IsTrouble(Exception e) => e is PrintSystemException or PrinterException or IOException or UnauthorizedAccessException;

    /// <param name="make">Makes the document for the paper that was chosen.</param>
    /// <returns>Why nothing was printed, or nothing.</returns>
    public static string Print(string name, Func<Size, FlowDocument> make)
    {
        var ask = new PrintDialog { UserPageRangeEnabled = true };
        if (ask.ShowDialog() != true) return "";
        var some = ask.PageRangeSelection == PageRangeSelection.UserPages;
        var pages = new ReportPages(make(new(ask.PrintableAreaWidth, ask.PrintableAreaHeight)), name, some ? ask.PageRange.PageFrom : 1, some ? ask.PageRange.PageTo : int.MaxValue);
        if (pages.PageCount == 0) return "There are no such pages.";
        ask.PrintDocument(pages, name);
        return "";
    }

    /// <summary>The printer that writes files asks for the name itself.</summary>
    public static void Save(string name, FlowDocument document)
    {
        var q = new LocalPrintServer().GetPrintQueue("PDF file");
        q.CurrentJobSettings.Description = name;
        PrintQueue.CreateXpsDocumentWriter(q).Write(new ReportPages(document, name));
    }
}

/// <summary>Shows a document as it will be printed.</summary>
internal sealed class SheetsWindow : DialogWindow
{
    private readonly TextBlock _word = new() { Ink = Palette.Error, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

    public SheetsWindow(Window? owner, string name, Func<Size, FlowDocument> make)
    {
        (Title, Owner, Width, Height, WindowStartupLocation, ShowInTaskbar) = (name, owner, Looks.Grow(860), Looks.Grow(760), WindowStartupLocation.CenterOwner, false);
        if (Looks.InCells) View.Ground = Palette.Desk; else View.Look = Looks.Key("PageViewer");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        void Add(string text, Action? work)
        {
            var b = new PushButton { Content = text, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0), IsCancel = work == null };
            b.Click += (_, _) =>
            {
                _word.Text = "";
                if (work == null) { Close(); return; }
                try { work(); } catch (Exception e) when (Printing.IsTrouble(e)) { _word.Text = e.Message; }
            };
            buttons.Children.Add(b);
        }
        Add("_Print…", () => _word.Text = Printing.Print(name, make));
        Add("Save as P_DF…", () => Printing.Save(name, make(Printing.Usual)));
        Add("C_opy", () => { var all = View.Document is FlowDocument d ? new TextRange(d.ContentStart, d.ContentEnd).Text : ""; if (all.Length > 0) Clipboard.SetText(all); });
        Add("_Close", null);
        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_word);
        var all = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        all.Children.Add(bottom);
        all.Children.Add(View);
        Content = all;
        View.Document = make(Printing.Usual);
    }

    public FlowDocumentPageViewer View { get; } = new();
}
