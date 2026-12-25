using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents.Serialization;
using System.Windows.Media;
using System.Windows.Xps;
using System.Windows.Xps.Serialization;
using Portable.Printing;
using SkiaSharp;

namespace System.Printing;

/// <summary>Pages on their way to a printer. They are drawn at once, as the document may be gone when they are printed.</summary>
internal sealed class Printout(XpsDocumentWriter writer, PrintQueue queue, Func<PrintTicketLevel, PrintTicket> ask = null)
{
    private readonly List<(SKPicture Picture, Size Size, Size Paper, double Scale)> _pages = [];
    private readonly PrintTicket _base = queue.CurrentJobSettings.CurrentPrintTicket ?? queue.UserPrintTicket;
    private PrintTicket _sequence, _document;
    private bool _hasBegun;
    private (PrintTicket Sequence, PrintTicket Document, PrintTicket Page, Settings All)? _last;
    private Settings _job;

    private PrintTicket Ask(PrintTicketLevel level) => ask != null ? ask(level) : writer.Ask(level);

    /// <summary>All the pages of something, with a stop after each.</summary>
    public IEnumerable<bool> Take(object what)
    {
        var (ticket, parts) = Pages.Of(what);
        _sequence = Ask(PrintTicketLevel.FixedDocumentSequencePrintTicket) ?? ticket;
        foreach (var part in parts)
        {
            _document = Ask(PrintTicketLevel.FixedDocumentPrintTicket) ?? part.Ticket;
            foreach (var (draw, own) in part.Pages)
            {
                Draw(draw(), Ask(PrintTicketLevel.FixedPagePrintTicket) ?? own);
                yield return true;
            }
            writer.Tell(WritingProgressChangeLevel.FixedDocumentWritingProgress, 100);
        }
        writer.Tell(WritingProgressChangeLevel.FixedDocumentSequenceWritingProgress, 100);
    }

    /// <summary>One page of those that come one by one.</summary>
    public void Add(Visual visual)
    {
        if (!_hasBegun)
        {
            _hasBegun = true;
            _sequence = Ask(PrintTicketLevel.FixedDocumentSequencePrintTicket);
            _document = Ask(PrintTicketLevel.FixedDocumentPrintTicket);
        }
        Draw(new(visual, Size.Empty), Ask(PrintTicketLevel.FixedPagePrintTicket));
    }
    public void End()
    {
        writer.Tell(WritingProgressChangeLevel.FixedDocumentWritingProgress, 100);
        writer.Tell(WritingProgressChangeLevel.FixedDocumentSequenceWritingProgress, 100);
    }

    private sealed record Settings(PrintTicket Ticket, DeviceMode Mode, bool HasPaper, bool HasWay);

    private Settings All(PrintTicket page)
    {
        if (_last is { } l && l.Sequence == _sequence && l.Document == _document && l.Page == page) return l.All;
        PrintTicket[] said = [_sequence, _document, page];
        var ticket = _base;
        foreach (var t in said) if (t != null && t != _base) ticket = queue.MergeAndValidatePrintTicket(ticket, t).ValidatedPrintTicket;
        var mode = queue.ModeOf(ticket);
        // What nobody has asked for is free to follow the page.
        var all = new Settings(ticket, mode,
            said.Any(static t => t?.PageMediaSize != null) || mode.PaperOf(queue.Printer) != queue.Printer.Usual,
            said.Any(static t => t?.PageOrientation != null) || mode.IsLandscape);
        _last = (_sequence, _document, page, all);
        return all;
    }

    private void Draw(Page page, PrintTicket ticket)
    {
        using var _ = page.Held;
        var all = All(ticket);
        _job ??= all;
        var paper = PaperOf(all, page.Size);
        var lies = all.HasWay || page.Size.IsEmpty ? all.Mode.IsLandscape : page.Size.Width > page.Size.Height;
        var (w, h) = (Paper.ToUnits(paper.Width), Paper.ToUnits(paper.Height));
        var sheet = lies ? new Size(h, w) : new Size(w, h);
        var scale = all.Ticket.PageScalingFactor is > 0 and not 100 and var f ? f / 100.0 : 1;
        _pages.Add((Drawn.Of(page.Visual, new(sheet.Width / scale, sheet.Height / scale)), page.Size, sheet, scale));
        writer.Tell(WritingProgressChangeLevel.FixedPageWritingProgress, 100);
    }

    private Paper PaperOf(Settings all, Size page)
    {
        var set = all.Mode.PaperOf(queue.Printer);
        if (all.HasPaper || page.IsEmpty || page.Width < 10 || page.Height < 10 || page.Width > 100_000 || page.Height > 100_000) return set;
        var (w, h) = (Paper.FromUnits(page.Width), Paper.FromUnits(page.Height));
        if (Paper.Of([set], w, h) != null) return set;
        return Paper.Of(queue.Printer.Papers, w, h) ?? (queue.Printer is PdfPrinter ? new(256, "Custom", (int)Math.Round(Math.Min(w, h)), (int)Math.Round(Math.Max(w, h))) : set);
    }

    public void Print(PrintSystemJobInfo job)
    {
        if (_pages.Count == 0) return;
        var (ticket, mode) = (_job.Ticket, _job.Mode);
        var work = new PrintWork(queue.CurrentJobSettings.Description is { Length: > 0 } name ? name : "Document")
        {
            Copies = Math.Max((short)1, mode.Copies), IsCollated = mode.IsCollated, Sides = mode.Sides, IsGrey = queue.Printer.HasColor && !mode.HasColor,
        };
        work.Sheets.AddRange(Pages.Arrange(_pages, ticket.PagesPerSheet ?? 1, ticket.PagesPerSheetDirection ?? PagesPerSheetDirection.RightBottom));
        var first = work.Sheets[0];
        work.IsLandscape = first.Width > first.Height;
        work.Paper = Paper.Of(queue.Printer.Papers, Paper.FromUnits(first.Width), Paper.FromUnits(first.Height)) ?? mode.PaperOf(queue.Printer);
        queue.Print(work, job);
    }
}
