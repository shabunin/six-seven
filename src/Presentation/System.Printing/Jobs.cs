using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Xps.Packaging;
using Portable.Printing;

namespace System.Printing;

/// <summary>Something that was given to a printer by this program. What others print is not seen here.</summary>
public partial class PrintSystemJobInfo : PrintSystemObject
{
    internal PrintSystemJobInfo(PrintQueue queue, string name, PrintJobStatus status) => (HostingPrintQueue, JobName, JobStatus, JobIdentifier) = (queue, name, status, queue.Jobs.Count + 1);

    public PrintQueue HostingPrintQueue { get; }
    public PrintServer HostingPrintServer => HostingPrintQueue.HostingPrintServer;
    public override PrintSystemObject Parent => HostingPrintQueue;
    public int JobIdentifier { get; internal set; }
    public string JobName { get => Name; set => Name = value ?? ""; }
    public int JobSize { get; internal set; }
    public PrintJobStatus JobStatus { get; internal set; }
    public Stream JobStream { get; internal set; }
    public int NumberOfPages { get; internal set; }
    public int NumberOfPagesPrinted { get; internal set; }
    public int PositionInPrintQueue => 1;
    public PrintJobPriority Priority => PrintJobPriority.Default;
    public int StartTimeOfDay => 0;
    public int UntilTimeOfDay => 0;
    public string Submitter => Environment.UserName;
    public DateTime TimeJobSubmitted { get; } = DateTime.UtcNow;
    public int TimeSinceStartedPrinting => (int)(DateTime.UtcNow - TimeJobSubmitted).TotalMilliseconds;

    public static PrintSystemJobInfo Get(PrintQueue printQueue, int jobIdentifier) => printQueue.GetJob(jobIdentifier);
    public override void Commit() { }
    public override void Refresh() { }
    public void Cancel() => throw Denied("PrintSystemException.PrintSystemJobInfo.Generic", JobName);
    public void Pause() => throw Denied("PrintSystemException.PrintSystemJobInfo.Generic", JobName);
    public void Restart() => throw Denied("PrintSystemException.PrintSystemJobInfo.Generic", JobName);
    public void Resume() => throw Denied("PrintSystemException.PrintSystemJobInfo.Generic", JobName);
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
}

/// <summary>Takes a document as bytes, and prints it when it is closed.</summary>
public class PrintQueueStream : Stream
{
    private readonly PrintQueue _queue;
    private readonly bool _prints;
    private readonly PrintTicket _ticket;
    private readonly PrintSystemJobInfo _job;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"print-{Guid.NewGuid():N}");
    private FileStream _file;

    public PrintQueueStream(PrintQueue printQueue, string printJobName) : this(printQueue, printJobName, true) { }
    public PrintQueueStream(PrintQueue printQueue, string printJobName, bool commitDataOnClose) : this(printQueue, printJobName, commitDataOnClose, null) { }
    public PrintQueueStream(PrintQueue printQueue, string printJobName, bool commitDataOnClose, PrintTicket printTicket) : this(printQueue, printJobName, commitDataOnClose, printTicket, null) { }
    internal PrintQueueStream(PrintQueue queue, string name, bool prints, PrintTicket ticket, PrintSystemJobInfo job)
    {
        (_queue, _prints, _ticket) = (queue, prints, ticket);
        if (job == null) queue.Jobs.Add(job = new(queue, name, PrintJobStatus.Spooling));
        _job = job;
        _file = new(_path, FileMode.CreateNew, FileAccess.ReadWrite);
    }

    private FileStream Open => _file ?? throw new ObjectDisposedException(nameof(PrintQueueStream));
    public int JobIdentifier => _job.JobIdentifier;
    public override bool CanRead => false;
    public override bool CanSeek => _file != null;
    public override bool CanWrite => _file != null;
    public override long Length => Open.Length;
    public override long Position { get => Open.Position; set => Open.Position = value; }
    public override void Flush() => Open.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => Open.Seek(offset, origin);
    public override void SetLength(long value) => Open.SetLength(value);
    public override void Write(byte[] buffer, int offset, int count) => Open.Write(buffer, offset, count);
    public override IAsyncResult BeginWrite(byte[] buffer, int offset, int count, AsyncCallback callback, object state) => Open.BeginWrite(buffer, offset, count, callback, state);
    public override void EndWrite(IAsyncResult asyncResult) => Open.EndWrite(asyncResult);
    public void HandlePackagingProgressEvent(object sender, PackagingProgressEventArgs e) { }

    public override void Close() => base.Close();
    protected override void Dispose(bool A_0)
    {
        if (Interlocked.Exchange(ref _file, null) is { } file)
        {
            _job.JobSize = (int)Math.Min(file.Length, int.MaxValue);
            file.Dispose();
            try { if (A_0 && _prints && _job.JobSize > 0) _queue.PrintFile(_job, _path, _ticket); }
            finally { File.Delete(_path); }
        }
        base.Dispose(A_0);
    }
}
