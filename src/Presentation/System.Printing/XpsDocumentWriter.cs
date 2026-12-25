using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Printing;
using System.Windows.Documents;
using System.Windows.Documents.Serialization;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Xps.Packaging;
using System.Windows.Xps.Serialization;

namespace System.Windows.Xps;

/// <summary>Writes pages to an XPS document, or draws them for a printer.</summary>
public partial class XpsDocumentWriter : SerializerWriter
{
    private enum At { Ready, Batch, Done, Cancelled }

    private readonly PrintQueue _queue;
    private readonly XpsDocument _document;
    private readonly PrintSystemDispatcherObject _thread = new();
    private readonly int[] _asked = [0, 1, 1, 1], _done = [0, 1, 1, 1];
    private At _at;
    private PrintTicket _ticket;
    private PrintTicketLevel _level;
    private object _state;
    private PackageSerializationManager _manager;
    /// <summary>An XPS document that is printed page by page brings its own tickets.</summary>
    private (XpsDocument Document, IXpsFixedDocumentSequenceReader Reader)? _source;
    private bool _stop;

    internal XpsDocumentWriter(PrintQueue printQueue) => _queue = printQueue ?? throw new ArgumentNullException(nameof(printQueue));
    internal XpsDocumentWriter(XpsDocument document) => _document = document ?? throw new ArgumentNullException(nameof(document));

    internal PrintSystemJobInfo Job { get; init; }

    public override event WritingPrintTicketRequiredEventHandler WritingPrintTicketRequired;
    public override event WritingProgressChangedEventHandler WritingProgressChanged;
    public override event WritingCompletedEventHandler WritingCompleted;
    public override event WritingCancelledEventHandler WritingCancelled;
    public virtual void raise_WritingPrintTicketRequired(object sender, WritingPrintTicketRequiredEventArgs e) => WritingPrintTicketRequired?.Invoke(sender, e);
    public virtual void raise_WritingProgressChanged(object sender, WritingProgressChangedEventArgs e) => WritingProgressChanged?.Invoke(sender, e);
    public virtual void raise_WritingCompleted(object sender, WritingCompletedEventArgs e) => WritingCompleted?.Invoke(sender, e);
    public virtual void raise_WritingCancelled(object sender, WritingCancelledEventArgs args) => WritingCancelled?.Invoke(sender, args);

    public override void Write(DocumentPaginator documentPaginator) => Save(documentPaginator, null, PrintTicketLevel.None);
    public override void Write(DocumentPaginator documentPaginator, PrintTicket printTicket) => Save(documentPaginator, printTicket, PrintTicketLevel.FixedDocumentPrintTicket);
    public override void WriteAsync(DocumentPaginator documentPaginator) => SaveAsync(documentPaginator, null, PrintTicketLevel.None, _state);
    public override void WriteAsync(DocumentPaginator documentPaginator, object userSuppliedState) => SaveAsync(documentPaginator, null, PrintTicketLevel.None, userSuppliedState);
    public override void WriteAsync(DocumentPaginator documentPaginator, PrintTicket printTicket) => SaveAsync(documentPaginator, printTicket, PrintTicketLevel.FixedDocumentPrintTicket, _state);
    public override void WriteAsync(DocumentPaginator documentPaginator, PrintTicket printTicket, object userSuppliedState) => SaveAsync(documentPaginator, printTicket, PrintTicketLevel.FixedDocumentPrintTicket, userSuppliedState);

    public override void Write(FixedDocument fixedDocument) => Save(fixedDocument, null, PrintTicketLevel.None);
    public override void Write(FixedDocument fixedDocument, PrintTicket printTicket) => Save(fixedDocument, printTicket, PrintTicketLevel.FixedDocumentPrintTicket);
    public override void WriteAsync(FixedDocument fixedDocument) => SaveAsync(fixedDocument, null, PrintTicketLevel.None, _state);
    public override void WriteAsync(FixedDocument fixedDocument, object userSuppliedState) => SaveAsync(fixedDocument, null, PrintTicketLevel.None, userSuppliedState);
    public override void WriteAsync(FixedDocument fixedDocument, PrintTicket printTicket) => SaveAsync(fixedDocument, printTicket, PrintTicketLevel.FixedDocumentPrintTicket, _state);
    public override void WriteAsync(FixedDocument fixedDocument, PrintTicket printTicket, object userSuppliedState) => SaveAsync(fixedDocument, printTicket, PrintTicketLevel.FixedDocumentPrintTicket, userSuppliedState);

    public override void Write(FixedDocumentSequence fixedDocumentSequence) => Save(fixedDocumentSequence, null, PrintTicketLevel.None);
    public override void Write(FixedDocumentSequence fixedDocumentSequence, PrintTicket printTicket) => Save(fixedDocumentSequence, printTicket, PrintTicketLevel.FixedDocumentSequencePrintTicket);
    public override void WriteAsync(FixedDocumentSequence fixedDocumentSequence) => SaveAsync(fixedDocumentSequence, null, PrintTicketLevel.None, _state);
    public override void WriteAsync(FixedDocumentSequence fixedDocumentSequence, object userSuppliedState) => SaveAsync(fixedDocumentSequence, null, PrintTicketLevel.None, userSuppliedState);
    public override void WriteAsync(FixedDocumentSequence fixedDocumentSequence, PrintTicket printTicket) => SaveAsync(fixedDocumentSequence, printTicket, PrintTicketLevel.FixedDocumentSequencePrintTicket, _state);
    public override void WriteAsync(FixedDocumentSequence fixedDocumentSequence, PrintTicket printTicket, object userSuppliedState) => SaveAsync(fixedDocumentSequence, printTicket, PrintTicketLevel.FixedDocumentSequencePrintTicket, userSuppliedState);

    public override void Write(FixedPage fixedPage) => Save(fixedPage, null, PrintTicketLevel.None);
    public override void Write(FixedPage fixedPage, PrintTicket printTicket) => Save(fixedPage, printTicket, PrintTicketLevel.FixedPagePrintTicket);
    public override void WriteAsync(FixedPage fixedPage) => SaveAsync(fixedPage, null, PrintTicketLevel.None, _state);
    public override void WriteAsync(FixedPage fixedPage, object userSuppliedState) => SaveAsync(fixedPage, null, PrintTicketLevel.None, userSuppliedState);
    public override void WriteAsync(FixedPage fixedPage, PrintTicket printTicket) => SaveAsync(fixedPage, printTicket, PrintTicketLevel.FixedPagePrintTicket, _state);
    public override void WriteAsync(FixedPage fixedPage, PrintTicket printTicket, object userSuppliedState) => SaveAsync(fixedPage, printTicket, PrintTicketLevel.FixedPagePrintTicket, userSuppliedState);

    public override void Write(Visual visual) => Save(visual, null, PrintTicketLevel.None);
    public override void Write(Visual visual, PrintTicket printTicket) => Save(visual, printTicket, PrintTicketLevel.FixedPagePrintTicket);
    public override void WriteAsync(Visual visual) => SaveAsync(visual, null, PrintTicketLevel.None, _state);
    public override void WriteAsync(Visual visual, object userSuppliedState) => SaveAsync(visual, null, PrintTicketLevel.None, userSuppliedState);
    public override void WriteAsync(Visual visual, PrintTicket printTicket) => SaveAsync(visual, printTicket, PrintTicketLevel.FixedPagePrintTicket, _state);
    public override void WriteAsync(Visual visual, PrintTicket printTicket, object userSuppliedState) => SaveAsync(visual, printTicket, PrintTicketLevel.FixedPagePrintTicket, userSuppliedState);

    public void Write(string documentPath) => Write(documentPath, XpsDocumentNotificationLevel.ReceiveNotificationEnabled);
    public void Write(string documentPath, XpsDocumentNotificationLevel notificationLevel)
    {
        _thread.VerifyThreadLocality();
        if (notificationLevel != XpsDocumentNotificationLevel.ReceiveNotificationEnabled)
        {
            if (_queue == null) throw new NotSupportedException();
            _queue.AddJob(_queue.CurrentJobSettings.Description, documentPath, true);
            return;
        }
        var what = Read(documentPath);
        try { Write(what); }
        finally { CloseSource(); }
    }
    public void WriteAsync(string documentPath) => WriteAsync(documentPath, XpsDocumentNotificationLevel.ReceiveNotificationEnabled);
    public void WriteAsync(string documentPath, XpsDocumentNotificationLevel notificationLevel)
    {
        _thread.VerifyThreadLocality();
        if (notificationLevel != XpsDocumentNotificationLevel.ReceiveNotificationEnabled) Write(documentPath, notificationLevel);
        else WriteAsync(Read(documentPath));
    }

    private FixedDocumentSequence Read(string path)
    {
        var d = new XpsDocument(path, FileAccess.Read);
        if (d.GetFixedDocumentSequence() is not { } all)
        {
            d.Close();
            throw XpsWriterException.Of("XpsWriter.InvalidXps");
        }
        _source = (d, d.FixedDocumentSequenceReader);
        return all;
    }
    private void CloseSource()
    {
        _source?.Document.Close();
        _source = null;
    }

    // All of the ways above come here.

    private void Begin(PrintTicket ticket, PrintTicketLevel level)
    {
        _thread.VerifyThreadLocality();
        if (_at == At.Batch) throw XpsWriterException.Of("XPSWriter.BatchMode");
        if (_at != At.Ready) throw XpsWriterException.Of("XPSWriter.DoneWriting");
        (_ticket, _level) = (ticket, level);
    }

    private void Save(object what, PrintTicket ticket, PrintTicketLevel level)
    {
        Begin(ticket, level);
        try
        {
            if (_queue == null)
            {
                _manager = _document.CreateSerializationManager(false);
                Listen(level == PrintTicketLevel.None || ticket != null);
                try { _manager.SaveAsXaml(what); }
                finally { _document.DisposeSerializationManager(); }
            }
            else
            {
                var all = new Printout(this, _queue);
                foreach (var _ in all.Take(what)) { }
                all.Print(Job);
            }
        }
        catch (PrintingCanceledException e) when (OnCancelled(e)) { }
        _at = At.Done;
    }

    private void SaveAsync(object what, PrintTicket ticket, PrintTicketLevel level, object state)
    {
        Begin(ticket, level);
        (_state, _stop) = (state, false);
        if (_queue == null)
        {
            _manager = _document.CreateAsyncSerializationManager(false);
            Listen(level == PrintTicketLevel.None || ticket != null);
            ((XpsSerializationManagerAsync)_manager).XpsSerializationCompleted += (_, e) => Complete(e.Cancelled, e.Error);
            _manager.SaveAsXaml(what);
        }
        else
        {
            var all = new Printout(this, _queue);
            Later(all.Take(what).GetEnumerator(), all);
        }
        _at = At.Done;
    }

    /// <summary>One page after the other, with time in between for the windows.</summary>
    private void Later(IEnumerator<bool> steps, Printout all) => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        try
        {
            if (_stop) Complete(true, null);
            else if (steps.MoveNext())
            {
                Later(steps, all);
                return;
            }
            else
            {
                all.Print(Job);
                Complete(false, null);
            }
        }
        catch (PrintingCanceledException e) { Complete(true, e); }
        catch (Exception e) when (WritingCompleted != null) { Complete(false, e); }
        steps.Dispose();
    });

    private void Complete(bool cancelled, Exception error)
    {
        if (_queue == null) _document.DisposeSerializationManager();
        CloseSource();
        raise_WritingCompleted(this, new(cancelled || error is PrintingCanceledException, _state, error));
    }

    public override void CancelAsync()
    {
        _thread.VerifyThreadLocality();
        if (_at == At.Batch) throw XpsWriterException.Of("XPSWriter.BatchMode");
        if (_at == At.Ready) throw XpsWriterException.Of("XPSWriter.WriteNotCalled");
        if (_at == At.Cancelled) throw XpsWriterException.Of("XPSWriter.Cancelled");
        Stop();
        _at = At.Cancelled;
    }
    private void Stop()
    {
        _stop = true;
        (_manager as XpsSerializationManagerAsync)?.CancelAsync();
    }

    /// <returns>Whether there is anybody who wants to know.</returns>
    private bool OnCancelled(Exception e)
    {
        if (WritingCancelled == null) return false;
        raise_WritingCancelled(this, new(e));
        return true;
    }

    // Tickets and progress.

    private void Listen(bool asksForTickets)
    {
        if (_manager is XpsSerializationManager now)
        {
            if (asksForTickets) now.XpsSerializationPrintTicketRequired += (_, e) => e.PrintTicket = Ask(e.PrintTicketLevel);
            now.XpsSerializationProgressChanged += (_, e) => Tell((WritingProgressChangeLevel)(int)e.WritingLevel, e.ProgressPercentage);
        }
        else if (_manager is XpsSerializationManagerAsync later)
        {
            if (asksForTickets) later.XpsSerializationPrintTicketRequired += (_, e) => e.PrintTicket = Ask(e.PrintTicketLevel);
            later.XpsSerializationProgressChanged += (_, e) => Tell((WritingProgressChangeLevel)(int)e.WritingLevel, e.ProgressPercentage);
        }
    }

    /// <summary>The ticket for the next document or page: the one that came with the call, of the document that is copied, or from whoever listens.</summary>
    internal PrintTicket Ask(PrintTicketLevel level)
    {
        if (_level == level && level != PrintTicketLevel.None) return _ticket;
        var number = _asked[(int)level]++;
        for (var below = (int)level + 1; below < _asked.Length; below++) _asked[below] = 1;
        if (_source is { } s)
            return level switch
            {
                PrintTicketLevel.FixedDocumentSequencePrintTicket => s.Reader.PrintTicket,
                PrintTicketLevel.FixedDocumentPrintTicket => s.Reader.FixedDocuments[number - 1].PrintTicket,
                PrintTicketLevel.FixedPagePrintTicket => s.Reader.FixedDocuments[_asked[(int)PrintTicketLevel.FixedDocumentPrintTicket] - 2].FixedPages[number - 1].PrintTicket,
                _ => null,
            };
        var e = new WritingPrintTicketRequiredEventArgs(level, number);
        raise_WritingPrintTicketRequired(this, e);
        return e.CurrentPrintTicket;
    }

    internal void Tell(WritingProgressChangeLevel level, int percent)
    {
        var number = _done[(int)level]++;
        for (var below = (int)level + 1; below < _done.Length; below++) _done[below] = 1;
        raise_WritingProgressChanged(this, new(level, number, percent, _state));
    }

    // Pages one by one.

    public override SerializerWriterCollator CreateVisualsCollator() => CreateVisualsCollator(null, null);
    public override SerializerWriterCollator CreateVisualsCollator(PrintTicket documentSequencePrintTicket, PrintTicket documentPrintTicket)
    {
        Begin(null, PrintTicketLevel.None);
        _at = At.Batch;
        return new VisualsToXpsDocument(this, documentSequencePrintTicket, documentPrintTicket);
    }

    /// <summary>What a collator does with its pages, whichever way they go.</summary>
    internal sealed class Batch(XpsDocumentWriter writer, PrintTicket sequence, PrintTicket document)
    {
        private Printout _pages;
        private PrintTicket _page;
        public bool HasBegun { get; private set; }
        public bool IsLater { get; private set; }

        private PrintTicket Ask(PrintTicketLevel level) => level switch
        {
            PrintTicketLevel.FixedDocumentSequencePrintTicket when sequence != null => sequence,
            PrintTicketLevel.FixedDocumentPrintTicket when document != null => document,
            PrintTicketLevel.FixedPagePrintTicket when _page != null => _page,
            _ => writer.Ask(level),
        };

        private void Begin(bool later)
        {
            if (HasBegun) return;
            (HasBegun, IsLater) = (true, later);
            if (writer._queue != null)
            {
                _pages = new(writer, writer._queue, Ask);
                return;
            }
            writer._manager = later ? writer._document.CreateAsyncSerializationManager(true) : writer._document.CreateSerializationManager(true);
            if (writer._manager is XpsSerializationManager now)
            {
                now.XpsSerializationPrintTicketRequired += (_, e) => e.PrintTicket = Ask(e.PrintTicketLevel);
                writer.Listen(false);
            }
            else if (writer._manager is XpsSerializationManagerAsync async)
            {
                async.XpsSerializationPrintTicketRequired += (_, e) => e.PrintTicket = Ask(e.PrintTicketLevel);
                async.XpsSerializationCompleted += (_, e) => writer.Complete(e.Cancelled, e.Error);
                writer.Listen(false);
            }
        }

        public void Add(Visual visual, PrintTicket ticket, bool later, object state)
        {
            Begin(later);
            (_page, writer._state) = (ticket, state ?? writer._state);
            if (_pages != null) _pages.Add(visual);
            else writer._manager.SaveAsXaml(visual);
        }

        public void End()
        {
            writer._at = At.Done;
            if (!HasBegun) throw XpsWriterException.Of("XpsWriter.WriteNotCalledEndBatchWrite");
            if (_pages != null)
            {
                try
                {
                    _pages.End();
                    _pages.Print(writer.Job);
                    if (IsLater) writer.Complete(false, null);
                }
                catch (PrintingCanceledException e) when (IsLater) { writer.Complete(true, e); }
                catch (PrintingCanceledException e) when (writer.OnCancelled(e)) { }
                return;
            }
            (writer._manager as XpsSerializationManager)?.Commit();
            (writer._manager as XpsSerializationManagerAsync)?.Commit();
            if (!IsLater) writer._document.DisposeSerializationManager();
        }

        public void Cancel()
        {
            writer.Stop();
            writer._at = At.Cancelled;
            if (_pages != null && IsLater) writer.Complete(true, null);
        }
    }
}

/// <summary>Collects pages that are drawn one by one into one document.</summary>
public class VisualsToXpsDocument : SerializerWriterCollator
{
    private readonly PrintSystemDispatcherObject _thread = new();
    private readonly XpsDocumentWriter.Batch _batch;
    private bool _isDone;

    internal VisualsToXpsDocument(XpsDocumentWriter writer, PrintTicket sequence, PrintTicket document) => _batch = new(writer, sequence, document);

    private void Add(Visual visual, PrintTicket ticket, bool later, object state)
    {
        _thread.VerifyThreadLocality();
        if (_isDone) throw XpsWriterException.Of("XPSWriter.BatchDoneWriting");
        if (_batch.HasBegun && _batch.IsLater != later) throw XpsWriterException.Of(later ? "XPSWriter.BatchSync" : "XPSWriter.BatchAsync");
        _batch.Add(visual, ticket, later, state);
    }
    private void Stop(bool later)
    {
        _thread.VerifyThreadLocality();
        if (_isDone) throw XpsWriterException.Of("XPSWriter.BatchDoneWriting");
        if (_batch.HasBegun && _batch.IsLater != later) throw XpsWriterException.Of("XPSWriter.BatchSync");
        _isDone = true;
        _batch.Cancel();
    }

    public override void BeginBatchWrite() => _thread.VerifyThreadLocality();
    public override void EndBatchWrite()
    {
        _thread.VerifyThreadLocality();
        _isDone = true;
        _batch.End();
    }
    public override void Cancel() => Stop(false);
    public override void CancelAsync() => Stop(true);
    public override void Write(Visual visual) => Add(visual, null, false, null);
    public override void Write(Visual visual, PrintTicket printTicket) => Add(visual, printTicket, false, null);
    public override void WriteAsync(Visual visual) => Add(visual, null, true, null);
    public override void WriteAsync(Visual visual, object userSuppliedState) => Add(visual, null, true, userSuppliedState);
    public override void WriteAsync(Visual visual, PrintTicket printTicket) => Add(visual, printTicket, true, null);
    public override void WriteAsync(Visual visual, PrintTicket printTicket, object userSuppliedState) => Add(visual, printTicket, true, userSuppliedState);
}

public class XpsWriterException : Exception
{
    private static readonly global::System.Resources.ResourceManager Texts = new("System.Printing", typeof(PrintSystemException).Assembly);

    public XpsWriterException() { }
    public XpsWriterException(string message) : base(message) { }
    public XpsWriterException(string message, Exception innerException) : base(message, innerException) { }
    protected XpsWriterException(Runtime.Serialization.SerializationInfo info, Runtime.Serialization.StreamingContext context) : base(info, context) { }

    internal static XpsWriterException Of(string name) => new(Texts.GetString(name) ?? name);
}
