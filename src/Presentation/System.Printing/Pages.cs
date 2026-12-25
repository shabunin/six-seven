using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Portable.Printing;
using SkiaSharp;

namespace System.Printing;

/// <summary>One page before it is on a sheet. The size is empty when nobody has said it.</summary>
internal sealed record Page(Visual Visual, Size Size, IDisposable? Held = null);

/// <summary>A document with its pages. Both may bring a ticket of their own.</summary>
internal sealed record Part(PrintTicket? Ticket, IEnumerable<(Func<Page> Draw, PrintTicket? Ticket)> Pages);

/// <summary>
/// Turns what WPF can print into sheets. The classes for documents are in the library above this one, so it knows of them only what
/// they are called.
/// </summary>
internal static class Pages
{
    public static (PrintTicket? Ticket, IEnumerable<Part> Parts) Of(object what) => what switch
    {
        FixedDocumentSequence s => (TicketOf(s), ((IEnumerable)((dynamic)s).References).Cast<object>().Select(static r => Document((object)((dynamic)r).GetDocument(false)))),
        FixedDocument d => (null, [Document(d)]),
        FixedPage p => (null, [new(null, [(() => Fixed(p), TicketOf(p))])]),
        DocumentPaginator p => (null, [new(null, Of(p))]),
        Visual v => (null, [new(null, [(() => new(v, Size.Empty), null)])]),
        _ => throw new NotSupportedException(what?.GetType().FullName),
    };

    private static PrintTicket? TicketOf(object of) => ((dynamic)of).PrintTicket as PrintTicket;

    private static Part Document(object document) => new(TicketOf(document), ((IEnumerable)((dynamic)document).Pages).Cast<object>().Select(static content =>
    {
        Visual page = ((dynamic)content).GetPageRoot(false);
        return ((Func<Page>)(() => Fixed(page)), TicketOf(page));
    }));

    private static Page Fixed(object page)
    {
        dynamic p = page;
        double width = p.Width, height = p.Height;
        var size = new Size(double.IsNaN(width) ? 793.7 : width, double.IsNaN(height) ? 1122.5 : height);
        var e = (UIElement)page;
        if (!e.IsArrangeValid || !e.IsMeasureValid || e.RenderSize == default)
        {
            e.Measure(size);
            e.Arrange(new Rect(size));
            e.UpdateLayout();
        }
        return new((Visual)page, size);
    }

    private static IEnumerable<(Func<Page>, PrintTicket?)> Of(DocumentPaginator p)
    {
        // A document that does not know yet how long it is finds out while its pages are made.
        for (var i = 0; !p.IsPageCountValid || i < p.PageCount; i++)
        {
            var page = p.GetPage(i);
            if (page == DocumentPage.Missing) yield break;
            yield return (() => new(page.Visual, page.Size, page), null);
        }
    }

    /// <summary>How many pages go beside and above each other.</summary>
    private static (int Across, int Down) Grid(int n) => n switch { <= 1 => (1, 1), 2 => (2, 1), <= 4 => (2, 2), <= 6 => (3, 2), <= 9 => (3, 3), _ => (4, 4) };

    /// <summary>Puts the pages on sheets of a size, one on each or several in little.</summary>
    public static IEnumerable<Sheet> Arrange(IReadOnlyList<(SKPicture Picture, Size Size, Size Paper, double Scale)> pages, int onOne, PagesPerSheetDirection direction)
    {
        if (onOne <= 1)
        {
            foreach (var p in pages) yield return p.Scale == 1 ? new(p.Picture, p.Paper.Width, p.Paper.Height) : Draw(p.Paper, c => { c.Scale((float)p.Scale); c.DrawPicture(p.Picture); });
            yield break;
        }
        var (across, down) = Grid(onOne);
        foreach (var some in pages.Chunk(across * down))
        {
            var paper = some[0].Paper;
            var (a, d) = (across, down);
            // Two upright pages stand beside each other on a sheet that lies.
            if (a != d && paper.Height > paper.Width) paper = new(paper.Height, paper.Width);
            else if (a != d) (a, d) = (d, a);
            yield return Draw(paper, c =>
            {
                var (w, h) = (paper.Width / a, paper.Height / d);
                for (var i = 0; i < some.Length; i++)
                {
                    var (x, y) = Place(i, a, d, direction);
                    var scale = Math.Min(w / some[i].Paper.Width, h / some[i].Paper.Height);
                    c.Save();
                    c.Translate((float)(x * w + (w - some[i].Paper.Width * scale) / 2), (float)(y * h + (h - some[i].Paper.Height * scale) / 2));
                    c.Scale((float)scale);
                    c.ClipRect(new(0, 0, (float)some[i].Paper.Width, (float)some[i].Paper.Height));
                    c.DrawPicture(some[i].Picture);
                    c.Restore();
                }
            });
        }
    }

    private static (int, int) Place(int i, int across, int down, PagesPerSheetDirection direction)
    {
        var downFirst = direction is PagesPerSheetDirection.BottomLeft or PagesPerSheetDirection.BottomRight or PagesPerSheetDirection.TopLeft or PagesPerSheetDirection.TopRight;
        var (x, y) = downFirst ? (i / down, i % down) : (i % across, i / across);
        if (direction is PagesPerSheetDirection.LeftBottom or PagesPerSheetDirection.LeftTop or PagesPerSheetDirection.BottomLeft or PagesPerSheetDirection.TopLeft) x = across - 1 - x;
        if (direction is PagesPerSheetDirection.RightTop or PagesPerSheetDirection.LeftTop or PagesPerSheetDirection.TopRight or PagesPerSheetDirection.TopLeft) y = down - 1 - y;
        return (x, y);
    }

    private static Sheet Draw(Size paper, Action<SKCanvas> draw)
    {
        using var r = new SKPictureRecorder();
        draw(r.BeginRecording(new(0, 0, (float)paper.Width, (float)paper.Height)));
        return new(r.EndRecording(), paper.Width, paper.Height);
    }
}
