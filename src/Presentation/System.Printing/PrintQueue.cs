using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Printing.IndexedProperties;
using System.Printing.Interop;
using System.Windows.Controls;
using System.Windows.Xps;
using Portable.Printing;

namespace System.Printing;

/// <summary>A printer.</summary>
public partial class PrintQueue : PrintSystemObject
{
    /// <summary>What has been set for the printers while the program runs, by name.</summary>
    private static readonly ConcurrentDictionary<string, (PrintTicket User, PrintTicket Usual)> Tickets = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, List<PrintSystemJobInfo>> AllJobs = new(StringComparer.OrdinalIgnoreCase);

    private PrintTicket _user, _usual;
    private string _changed;

    internal PrintQueue(PrintServer server, Printer printer) : base(PrintSystemObjectLoadMode.LoadInitialized)
    {
        (HostingPrintServer, Printer, base.Name) = (server, printer, printer.Name);
        (Comment, Location) = (printer.Comment, printer.Location);
        _changed = null;
    }

    private static Printer Of(string name) => Printers.Find(name) ?? (name?.Split('\\') is { Length: 4 } p && p[2].Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase) ? Printers.Find(p[3]) : null)
        ?? throw new PrintQueueException(PrinterHResult.HResultFromWin32(1801), "PrintSystemException.PrintQueue.Populate", name);

    public PrintQueue(PrintServer printServer, string printQueueName) : this(printServer, Of(printQueueName)) { }
    public PrintQueue(PrintServer printServer, string printQueueName, int printSchemaVersion) : this(printServer, printQueueName) => ClientPrintSchemaVersion = printSchemaVersion;
    public PrintQueue(PrintServer printServer, string printQueueName, int printSchemaVersion, PrintSystemDesiredAccess desiredAccess) : this(printServer, printQueueName, printSchemaVersion) { }
    public PrintQueue(PrintServer printServer, string printQueueName, PrintQueueIndexedProperty[] propertyFilter) : this(printServer, printQueueName) { }
    public PrintQueue(PrintServer printServer, string printQueueName, PrintQueueIndexedProperty[] propertyFilter, PrintSystemDesiredAccess desiredAccess) : this(printServer, printQueueName) { }
    public PrintQueue(PrintServer printServer, string printQueueName, PrintSystemDesiredAccess desiredAccess) : this(printServer, printQueueName) { }
    public PrintQueue(PrintServer printServer, string printQueueName, string[] propertyFilter) : this(printServer, printQueueName) { }
    public PrintQueue(PrintServer printServer, string printQueueName, string[] propertyFilter, PrintSystemDesiredAccess desiredAccess) : this(printServer, printQueueName) { }

    internal Printer Printer { get; }
    internal List<PrintSystemJobInfo> Jobs => AllJobs.GetOrAdd(FullName, static _ => []);

    public sealed override string Name { get => base.Name; internal set => base.Name = value; }
    public string FullName => Printer.Name;
    public virtual string Description => $"{FullName},{Printer.Driver},{Printer.Location}";
    public virtual PrintServer HostingPrintServer { get; protected set; }
    public override PrintSystemObject Parent => HostingPrintServer;
    public int ClientPrintSchemaVersion { get; } = 1;
    public static int MaxPrintSchemaVersion => 1;
    public bool InPartialTrust { get; set; }
    public bool IsXpsDevice => false;
    public bool PrintingIsCancelled { get; set; }
    public virtual int AveragePagesPerMinute => 0;
    public virtual int NumberOfJobs => Jobs.Count(static j => !j.IsCompleted);
    public PrintQueueAttributes QueueAttributes => PrintQueueAttributes.None;
    public PrintQueueStatus QueueStatus => PrintQueueStatus.None;

    private T Set<T>(string what, T value)
    {
        _changed = what;
        return value;
    }
    public virtual string Comment { get; set => field = Set(nameof(Comment), value); }
    public virtual string Location { get; set => field = Set(nameof(Location), value); }
    public virtual string ShareName { get; set => field = Set(nameof(ShareName), value); } = "";
    public virtual string SeparatorFile { get; set => field = Set(nameof(SeparatorFile), value); } = "";
    public virtual int Priority { get; set => field = Set(nameof(Priority), value); } = 1;
    public virtual int DefaultPriority { get; set => field = Set(nameof(DefaultPriority), value); }
    public virtual int StartTimeOfDay { get; set => field = Set(nameof(StartTimeOfDay), value); }
    public virtual int UntilTimeOfDay { get; set => field = Set(nameof(UntilTimeOfDay), value); }
    public virtual PrintDriver QueueDriver { get => field ??= new(Printer.Driver); set => field = Set(nameof(QueueDriver), value); }
    public virtual PrintPort QueuePort { get => field ??= new(Printer.Port); set => field = Set(nameof(QueuePort), value); }
    public virtual PrintProcessor QueuePrintProcessor { get => field ??= new("winprint"); set => field = Set(nameof(QueuePrintProcessor), value); }

    private protected override PrintPropertyDictionary Known() => new()
    {
        new PrintStringProperty(nameof(Name), Name), new PrintStringProperty(nameof(ShareName), ShareName), new PrintStringProperty(nameof(Comment), Comment), new PrintStringProperty(nameof(Location), Location),
        new PrintStringProperty(nameof(Description), Description), new PrintInt32Property(nameof(Priority), Priority), new PrintInt32Property(nameof(DefaultPriority), DefaultPriority),
        new PrintInt32Property(nameof(StartTimeOfDay), StartTimeOfDay), new PrintInt32Property(nameof(UntilTimeOfDay), UntilTimeOfDay), new PrintInt32Property(nameof(AveragePagesPerMinute), AveragePagesPerMinute),
        new PrintInt32Property(nameof(NumberOfJobs), NumberOfJobs), new PrintQueueAttributeProperty(nameof(QueueAttributes), QueueAttributes), new PrintDriverProperty(nameof(QueueDriver), QueueDriver),
        new PrintPortProperty(nameof(QueuePort), QueuePort), new PrintProcessorProperty(nameof(QueuePrintProcessor), QueuePrintProcessor), new PrintServerProperty(nameof(HostingPrintServer), HostingPrintServer),
        new PrintQueueStatusProperty(nameof(QueueStatus), QueueStatus), new PrintStringProperty(nameof(SeparatorFile), SeparatorFile), new PrintTicketProperty(nameof(UserPrintTicket), UserPrintTicket),
        new PrintTicketProperty(nameof(DefaultPrintTicket), DefaultPrintTicket),
    };

    public override void Commit()
    {
        if (_changed != null) throw Denied("PrintSystemException.PrintQueue.Commit", Name);
        var known = Tickets.GetValueOrDefault(FullName);
        if (_user != null || _usual != null) Tickets[FullName] = (_user?.Clone() ?? known.User, _usual?.Clone() ?? known.Usual);
    }
    public override void Refresh()
    {
        (_user, _usual, PropertiesCollection, _changed) = (null, null, null, null);
        (Comment, Location) = (Printer.Comment, Printer.Location);
        _changed = null;
    }
    public virtual void Pause() => throw Denied("PrintSystemException.PrintQueue.Pause", Name);
    public virtual void Resume() => throw Denied("PrintSystemException.PrintQueue.Resume", Name);
    public virtual void Purge() => throw Denied("PrintSystemException.PrintQueue.Purge", Name);
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);

    // What it can do, and how it is told to.

    public virtual PrintTicket DefaultPrintTicket { get => _usual ??= Tickets.GetValueOrDefault(FullName).Usual?.Clone() ?? FromPrinter(); set => _usual = value; }
    public virtual PrintTicket UserPrintTicket { get => _user ??= Tickets.GetValueOrDefault(FullName).User?.Clone() ?? DefaultPrintTicket.Clone(); set => _user = value; }
    public PrintJobSettings CurrentJobSettings => field ??= new(UserPrintTicket.Clone());

    private PrintTicket FromPrinter()
    {
        using var c = new PrintTicketConverter(FullName, ClientPrintSchemaVersion);
        var t = c.ConvertDevModeToPrintTicket(DeviceMode.Of(Printer).Bytes);
        Measure(t);
        return t;
    }
    /// <summary>What is on the ticket in the words of the printer: the paper, the copies and so on.</summary>
    internal DeviceMode ModeOf(PrintTicket ticket)
    {
        using var c = new PrintTicketConverter(FullName, ClientPrintSchemaVersion);
        return new(c.ConvertPrintTicketToDevMode(ticket, BaseDevModeType.UserDefault));
    }

    public PrintCapabilities GetPrintCapabilities() => GetPrintCapabilities(null);
    public PrintCapabilities GetPrintCapabilities(PrintTicket printTicket)
    {
        using var m = new PrintTicketManager(FullName, ClientPrintSchemaVersion);
        return m.GetPrintCapabilities(printTicket);
    }
    public MemoryStream GetPrintCapabilitiesAsXml() => GetPrintCapabilitiesAsXml(null);
    public MemoryStream GetPrintCapabilitiesAsXml(PrintTicket printTicket)
    {
        using var m = new PrintTicketManager(FullName, ClientPrintSchemaVersion);
        return m.GetPrintCapabilitiesAsXml(printTicket);
    }
    public ValidationResult MergeAndValidatePrintTicket(PrintTicket basePrintTicket, PrintTicket deltaPrintTicket) => MergeAndValidatePrintTicket(basePrintTicket, deltaPrintTicket, PrintTicketScope.JobScope);
    public ValidationResult MergeAndValidatePrintTicket(PrintTicket basePrintTicket, PrintTicket deltaPrintTicket, PrintTicketScope scope)
    {
        // WPF has this only for printers whose driver does it; what it falls back to forgets the first of the two.
        var t = (basePrintTicket ?? DefaultPrintTicket).Clone();
        if (deltaPrintTicket != null)
            foreach (var p in typeof(PrintTicket).GetProperties())
                if (p is { CanRead: true, CanWrite: true } && p.GetValue(deltaPrintTicket) is { } v && (v is not Enum e || Convert.ToInt32(e) != 0))
                    p.SetValue(t, v is PageMediaSize { PageMediaSizeName: PageMediaSizeName.Unknown, Width: { } w, Height: { } h } ? new PageMediaSize(w, h) : v);
        var status = Fit(t) ? ConflictStatus.ConflictResolved : ConflictStatus.NoConflict;
        return new(t.GetXmlStream(), status);
    }

    /// <summary>Whoever reads the name of a paper on a ticket wants to read its size there too.</summary>
    private void Measure(PrintTicket t)
    {
        if (t.PageMediaSize is { PageMediaSizeName: { } name, Width: null } && name != PageMediaSizeName.Unknown && GetPrintCapabilities().PageMediaSizeCapability.FirstOrDefault(s => s.PageMediaSizeName == name) is { Width: { } w, Height: { } h })
            t.PageMediaSize = new(name, w, h);
    }

    /// <summary>Takes off the ticket what this printer cannot do. True when there was something.</summary>
    private bool Fit(PrintTicket t)
    {
        var changed = false;
        if (t.CopyCount > Printer.MostCopies) (t.CopyCount, changed) = (Printer.MostCopies, true);
        if (t.Duplexing is Duplexing.TwoSidedLongEdge or Duplexing.TwoSidedShortEdge && !Printer.HasTwoSides) (t.Duplexing, changed) = (Duplexing.OneSided, true);
        if (t.OutputColor == OutputColor.Color && !Printer.HasColor) (t.OutputColor, changed) = (OutputColor.Monochrome, true);
        if (t.PageMediaSize is { } size && Printer is not PdfPrinter)
        {
            var has = GetPrintCapabilities().PageMediaSizeCapability;
            static bool Is(double? a, double? b) => a is { } x && b is { } y && Math.Abs(x - y) < 4;
            if (!has.Any(s => s.PageMediaSizeName is { } n && n != PageMediaSizeName.Unknown && n == size.PageMediaSizeName || Is(s.Width, size.Width) && Is(s.Height, size.Height)))
                (t.PageMediaSize, changed) = (DefaultPrintTicket.PageMediaSize, true);
        }
        Measure(t);
        return changed;
    }

    // Jobs.

    public PrintSystemJobInfo GetJob(int jobId) => Jobs.FindLast(j => j.JobIdentifier == jobId) ?? throw new PrintJobException(PrinterHResult.HResultFromWin32(87), "PrintSystemException.PrintJob.PopulateJobProperties", FullName, "", jobId);
    public PrintJobInfoCollection GetPrintJobInfoCollection() => new(this, null);

    public PrintSystemJobInfo AddJob() => AddJob(CurrentJobSettings.Description);
    public PrintSystemJobInfo AddJob(string jobName) => AddJob(jobName, CurrentJobSettings.CurrentPrintTicket);
    public PrintSystemJobInfo AddJob(string jobName, PrintTicket printTicket)
    {
        var job = new PrintSystemJobInfo(this, jobName, PrintJobStatus.Spooling);
        job.JobStream = new PrintQueueStream(this, jobName, true, printTicket, job);
        Jobs.Add(job);
        return job;
    }
    public PrintSystemJobInfo AddJob(string jobName, string documentPath, bool fastCopy) => AddJob(jobName, documentPath, fastCopy, null);
    public PrintSystemJobInfo AddJob(string jobName, string documentPath, bool fastCopy, PrintTicket printTicket)
    {
        var job = new PrintSystemJobInfo(this, jobName, PrintJobStatus.Printing);
        Jobs.Add(job);
        PrintFile(job, documentPath, printTicket);
        return job;
    }

    /// <summary>An XPS document is drawn; all else the printer has to understand itself.</summary>
    internal void PrintFile(PrintSystemJobInfo job, string path, PrintTicket ticket)
    {
        try
        {
            var head = new byte[4];
            using (var f = File.OpenRead(path)) _ = f.ReadAtLeast(head, 4, false);
            if (head.AsSpan().SequenceEqual("PK\x03\x04"u8))
            {
                using var document = new Windows.Xps.Packaging.XpsDocument(path, FileAccess.Read);
                CurrentJobSettings.Description = job.JobName;
                var writer = new XpsDocumentWriter(this) { Job = job };
                writer.Write(document.GetFixedDocumentSequence() ?? throw XpsWriterException.Of("XpsWriter.InvalidXps"), ticket ?? CurrentJobSettings.CurrentPrintTicket);
            }
            else (job.JobIdentifier, job.JobStatus) = (Printer.PrintFile(path, job.JobName), PrintJobStatus.Completed);
        }
        catch (PrinterException e)
        {
            job.JobStatus = PrintJobStatus.Error;
            throw new PrintJobException("PrintSystemException.PrintSystemJobInfo.Generic", e);
        }
    }

    /// <summary>The way out of every document: the pages are made, and the printer takes them.</summary>
    internal void Print(PrintWork work, PrintSystemJobInfo job)
    {
        if (job == null) Jobs.Add(job = new(this, work.Name, PrintJobStatus.Printing));
        job.NumberOfPages = work.Sheets.Count;
        try
        {
            if (Printer.Print(work) is not { } id)
            {
                job.JobStatus = PrintJobStatus.Deleted | PrintJobStatus.Completed;
                throw new PrintingCanceledException();
            }
            (job.JobIdentifier, job.NumberOfPagesPrinted, job.JobStatus) = (id > 0 ? id : Jobs.Count, work.Sheets.Count, PrintJobStatus.Printed | PrintJobStatus.Completed);
        }
        catch (PrinterException e)
        {
            job.JobStatus = PrintJobStatus.Error;
            throw new PrintQueueException("PrintSystemException.PrintQueue.Generic", e);
        }
    }

    // Writers, with and without asking the user first.

    public static XpsDocumentWriter CreateXpsDocumentWriter(PrintQueue printQueue) => new(printQueue);
    public static XpsDocumentWriter CreateXpsDocumentWriter(ref double width, ref double height)
    {
        PrintDocumentImageableArea area = null;
        var w = CreateXpsDocumentWriter(ref area);
        if (area != null) (width, height) = (area.ExtentWidth, area.ExtentHeight);
        return w;
    }
    public static XpsDocumentWriter CreateXpsDocumentWriter(ref PrintDocumentImageableArea documentImageableArea) => CreateXpsDocumentWriter(null, ref documentImageableArea);
    public static XpsDocumentWriter CreateXpsDocumentWriter(string jobDescription, ref PrintDocumentImageableArea documentImageableArea)
    {
        var (selection, range) = (PageRangeSelection.AllPages, new PageRange());
        return Ask(jobDescription, false, ref documentImageableArea, ref selection, ref range);
    }
    public static XpsDocumentWriter CreateXpsDocumentWriter(ref PrintDocumentImageableArea documentImageableArea, ref PageRangeSelection pageRangeSelection, ref PageRange pageRange) => Ask(null, true, ref documentImageableArea, ref pageRangeSelection, ref pageRange);
    public static XpsDocumentWriter CreateXpsDocumentWriter(string jobDescription, ref PrintDocumentImageableArea documentImageableArea, ref PageRangeSelection pageRangeSelection, ref PageRange pageRange) => Ask(jobDescription, true, ref documentImageableArea, ref pageRangeSelection, ref pageRange);

    private static XpsDocumentWriter Ask(string name, bool hasRanges, ref PrintDocumentImageableArea area, ref PageRangeSelection selection, ref PageRange range)
    {
        // The dialog is in the library above this one.
        dynamic dialog = Activator.CreateInstance(Type.GetType("System.Windows.Controls.PrintDialog, PresentationFramework", true)!)!;
        dialog.UserPageRangeEnabled = hasRanges;
        if ((bool?)dialog.ShowDialog() != true) return null;
        PrintQueue queue = dialog.PrintQueue;
        PrintTicket ticket = dialog.PrintTicket;
        var paper = queue.GetPrintCapabilities(ticket);
        var part = paper.PageImageableArea;
        var (width, height) = (paper.OrientedPageMediaWidth ?? 0, paper.OrientedPageMediaHeight ?? 0);
        area = new()
        {
            MediaSizeWidth = width, MediaSizeHeight = height,
            OriginWidth = part?.OriginWidth ?? 0, OriginHeight = part?.OriginHeight ?? 0, ExtentWidth = part?.ExtentWidth ?? width, ExtentHeight = part?.ExtentHeight ?? height,
        };
        (selection, range) = ((PageRangeSelection)dialog.PageRangeSelection, (PageRange)dialog.PageRange);
        if (name != null) queue.CurrentJobSettings.Description = name;
        queue.CurrentJobSettings.CurrentPrintTicket = ticket;
        return new(queue);
    }

    // For the code of WPF that prints with GDI. Nothing here asks for it.
    internal Windows.Xps.Serialization.RCW.IXpsOMPackageWriter XpsOMPackageWriter { set { } }
    internal static uint GetDpiX(ILegacyDevice legacyDevice) => 600;
    internal static uint GetDpiY(ILegacyDevice legacyDevice) => 600;
    internal ILegacyDevice GetLegacyDevice() => throw new NotSupportedException();
}
