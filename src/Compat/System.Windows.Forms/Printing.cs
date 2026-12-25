using System.Drawing.Printing;
using System.Printing;
using Portable.Printing;
using W = System.Windows.Controls;

namespace System.Windows.Forms;

/// <summary>Asks for a printer with the dialog of WPF, and hands the answer to System.Drawing.</summary>
public sealed class PrintDialog : CommonDialog
{
    private PrinterSettings? _settings;

    public PrintDocument? Document
    {
        get;
        set { field = value; _settings = value?.PrinterSettings; }
    }
    public PrinterSettings PrinterSettings
    {
        get => _settings ??= new();
        set => _settings = value == Document?.PrinterSettings ? value : value ?? new();
    }
    public bool AllowSomePages { get; set; }
    public bool AllowCurrentPage { get; set; }
    public bool AllowSelection { get; set; }
    public bool AllowPrintToFile { get; set; } = true;
    public bool PrintToFile { get; set; }
    public bool UseEXDialog { get; set; }
    public bool ShowHelp { get; set; }
    public bool ShowNetwork { get; set; } = true;

    public override void Reset()
    {
        (Document, _settings) = (null, null);
        (AllowSomePages, AllowCurrentPage, AllowSelection, AllowPrintToFile, PrintToFile, ShowHelp, ShowNetwork) = (false, false, false, true, false, false, true);
    }

    protected override bool RunDialog(IntPtr hwndOwner) => OnUi(() =>
    {
        var s = PrinterSettings;
        // On Windows what prints afterwards knows nothing of our printer that writes files.
        var known = PrinterSettings.InstalledPrinters.Cast<string>().ToHashSet();
        Printers.Only = p => known.Contains(p.Name);
        try
        {
            var d = new W.PrintDialog { UserPageRangeEnabled = AllowSomePages, CurrentPageEnabled = AllowCurrentPage, SelectedPagesEnabled = AllowSelection };
            if (AllowSomePages)
            {
                d.MaxPage = (uint)Math.Max(1, s.MaximumPage);
                d.MinPage = (uint)Math.Clamp(s.MinimumPage, 1, (int)d.MaxPage);
                if (s is { FromPage: > 0 } && s.ToPage >= s.FromPage) d.PageRange = new(s.FromPage, s.ToPage);
            }
            d.PageRangeSelection = s.PrintRange switch
            {
                PrintRange.SomePages when AllowSomePages => W.PageRangeSelection.UserPages,
                PrintRange.CurrentPage when AllowCurrentPage => W.PageRangeSelection.CurrentPage,
                PrintRange.Selection when AllowSelection => W.PageRangeSelection.SelectedPages,
                _ => W.PageRangeSelection.AllPages,
            };
            if (Printers.Find(s.PrinterName) is { } now) d.PrintQueue = new LocalPrintServer().GetPrintQueue(now.Name);
            d.PrintTicket = TicketOf(s);
            if (d.ShowDialog() != true) return false;
            Take(d, s);
            // It looks again at what its pages are like.
            if (Document is { } document) document.PrinterSettings = s;
            return true;
        }
        finally { Printers.Only = null; }
    });

    // System.Drawing measures paper in hundredths of an inch.

    private static PrintTicket TicketOf(PrinterSettings s)
    {
        var t = new PrintTicket { CopyCount = Math.Max((short)1, s.Copies), Collation = s.Collate ? Collation.Collated : Collation.Uncollated };
        if (s.Duplex is Duplex.Simplex or Duplex.Horizontal or Duplex.Vertical) t.Duplexing = s.Duplex switch { Duplex.Vertical => Duplexing.TwoSidedLongEdge, Duplex.Horizontal => Duplexing.TwoSidedShortEdge, _ => Duplexing.OneSided };
        if (!s.IsValid) return t;
        var page = s.DefaultPageSettings;
        t.PageOrientation = page.Landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        if (page.PaperSize is { Width: > 0, Height: > 0 } size) t.PageMediaSize = new(size.Width * .96, size.Height * .96);
        if (!page.Color) t.OutputColor = OutputColor.Monochrome;
        return t;
    }

    private static void Take(W.PrintDialog d, PrinterSettings s)
    {
        var t = d.PrintTicket;
        s.PrinterName = d.PrintQueue.FullName;
        s.Copies = (short)Math.Clamp(t.CopyCount ?? 1, 1, short.MaxValue);
        s.Collate = t.Collation != Collation.Uncollated;
        if (s.CanDuplex) s.Duplex = t.Duplexing switch { Duplexing.TwoSidedLongEdge => Duplex.Vertical, Duplexing.TwoSidedShortEdge => Duplex.Horizontal, _ => Duplex.Simplex };
        var page = s.DefaultPageSettings;
        page.Landscape = t.PageOrientation is PageOrientation.Landscape or PageOrientation.ReverseLandscape;
        page.Color = t.OutputColor is not (OutputColor.Monochrome or OutputColor.Grayscale);
        if (t.PageMediaSize is { Width: { } w, Height: { } h })
        {
            var (across, down) = ((int)Math.Round(w / .96), (int)Math.Round(h / .96));
            page.PaperSize = s.PaperSizes.Cast<PaperSize>().FirstOrDefault(p => Math.Abs(p.Width - across) <= 4 && Math.Abs(p.Height - down) <= 4) ?? new("Custom", across, down);
        }
        s.PrintRange = d.PageRangeSelection switch
        {
            W.PageRangeSelection.UserPages => PrintRange.SomePages,
            W.PageRangeSelection.CurrentPage => PrintRange.CurrentPage,
            W.PageRangeSelection.SelectedPages => PrintRange.Selection,
            _ => PrintRange.AllPages,
        };
        if (s.PrintRange == PrintRange.SomePages) (s.FromPage, s.ToPage) = (d.PageRange.PageFrom, d.PageRange.PageTo);
    }
}
