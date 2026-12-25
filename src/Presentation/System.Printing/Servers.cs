using System.Linq;
using System.Printing.IndexedProperties;
using System.Threading;
using Portable.Printing;

namespace System.Printing;

/// <summary>What has the printers. It is always this computer here; those of others are in its list when it knows them.</summary>
public class PrintServer : PrintSystemObject
{
    public PrintServer() : this(null, PrintSystemDesiredAccess.EnumerateServer) { }
    public PrintServer(PrintSystemDesiredAccess desiredAccess) : this(null, desiredAccess) { }
    public PrintServer(string path) : this(path, PrintSystemDesiredAccess.EnumerateServer) { }
    public PrintServer(string path, PrintServerIndexedProperty[] propertiesFilter) : this(path) { }
    public PrintServer(string path, PrintServerIndexedProperty[] propertiesFilter, PrintSystemDesiredAccess desiredAccess) : this(path, desiredAccess) { }
    public PrintServer(string path, string[] propertiesFilter) : this(path) { }
    public PrintServer(string path, string[] propertiesFilter, PrintSystemDesiredAccess desiredAccess) : this(path, desiredAccess) { }
    public PrintServer(string path, PrintSystemDesiredAccess desiredAccess)
    {
        if (path?.TrimStart('\\') is { Length: > 0 } other && !other.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase) && other is not ("localhost" or "127.0.0.1"))
            throw new PrintServerException(PrinterHResult.HResultFromWin32(1801), "PrintSystemException.PrintServer.Generic", path);
        base.Name = @"\\" + Environment.MachineName;
    }

    public sealed override string Name => base.Name;
    public bool BeepEnabled { get; set; }
    public ThreadPriority DefaultPortThreadPriority => ThreadPriority.Normal;
    public ThreadPriority DefaultSchedulerPriority => ThreadPriority.Normal;
    public string DefaultSpoolDirectory { get; set; } = IO.Path.GetTempPath();
    public PrintServerEventLoggingTypes EventLog { get; set; }
    protected bool IsDelayInitialized { get; set; }
    public int MajorVersion => 3;
    public int MinorVersion => 0;
    public bool NetPopup { get; set; }
    public ThreadPriority PortThreadPriority { get; set; } = ThreadPriority.Normal;
    public bool RestartJobOnPoolEnabled { get; set; }
    public int RestartJobOnPoolTimeout { get; set; }
    public ThreadPriority SchedulerPriority { get; set; } = ThreadPriority.Normal;
    public byte SubSystemVersion => 0;

    public override void Commit() { }
    public override void Refresh() { }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);

    public PrintQueue GetPrintQueue(string printQueueName) => new(this, printQueueName);
    public PrintQueue GetPrintQueue(string printQueueName, string[] propertiesFilter) => new(this, printQueueName);
    public PrintQueueCollection GetPrintQueues() => new(this, null);
    public PrintQueueCollection GetPrintQueues(EnumeratedPrintQueueTypes[] enumerationFlag) => new(this, null, enumerationFlag);
    public PrintQueueCollection GetPrintQueues(PrintQueueIndexedProperty[] propertiesFilter) => new(this, null);
    public PrintQueueCollection GetPrintQueues(PrintQueueIndexedProperty[] propertiesFilter, EnumeratedPrintQueueTypes[] enumerationFlag) => new(this, null, enumerationFlag);
    public PrintQueueCollection GetPrintQueues(string[] propertiesFilter) => new(this, propertiesFilter);
    public PrintQueueCollection GetPrintQueues(string[] propertiesFilter, EnumeratedPrintQueueTypes[] enumerationFlag) => new(this, propertiesFilter, enumerationFlag);

    private const string Install = "PrintSystemException.PrintServer.InstallPrintQueue", Remove = "PrintSystemException.PrintServer.DeletePrintQueue";
    public PrintQueue InstallPrintQueue(string printQueueName, string driverName, string[] portNames, string printProcessorName, PrintPropertyDictionary initialParameters) => throw Denied(Install, printQueueName);
    public PrintQueue InstallPrintQueue(string printQueueName, string driverName, string[] portNames, string printProcessorName, PrintQueueAttributes printQueueAttributes) => throw Denied(Install, printQueueName);
    public PrintQueue InstallPrintQueue(string printQueueName, string driverName, string[] portNames, string printProcessorName, PrintQueueAttributes printQueueAttributes, PrintQueueStringProperty printQueueProperty, int printQueuePriority, int printQueueDefaultPriority) => throw Denied(Install, printQueueName);
    public PrintQueue InstallPrintQueue(string printQueueName, string driverName, string[] portNames, string printProcessorName, PrintQueueAttributes printQueueAttributes, string printQueueShareName, string printQueueComment, string printQueueLocation, string printQueueSeparatorFile, int printQueuePriority, int printQueueDefaultPriority) => throw Denied(Install, printQueueName);
    public static bool DeletePrintQueue(PrintQueue printQueue) => DeletePrintQueue(printQueue.FullName);
    public static bool DeletePrintQueue(string printQueueName) => throw Denied(Remove, printQueueName);
}

public sealed class LocalPrintServer : PrintServer
{
    private PrintQueue _default;

    public LocalPrintServer() { }
    public LocalPrintServer(LocalPrintServerIndexedProperty[] propertiesFilter) { }
    public LocalPrintServer(LocalPrintServerIndexedProperty[] propertiesFilter, PrintSystemDesiredAccess desiredAccess) { }
    public LocalPrintServer(PrintSystemDesiredAccess desiredAccess) { }
    public LocalPrintServer(string[] propertiesFilter) { }
    public LocalPrintServer(string[] propertiesFilter, PrintSystemDesiredAccess desiredAccess) { }

    public PrintQueue DefaultPrintQueue { get => _default ??= new(this, Printers.Default); set => _default = value; }
    public static PrintQueue GetDefaultPrintQueue() => new LocalPrintServer().DefaultPrintQueue;

    public sealed override void Commit()
    {
        if (_default != null && _default.FullName != Printers.Default.Name) throw Denied("PrintSystemException.PrintServer.SetDefaultPrinter", _default.FullName);
    }
    public sealed override void Refresh() => _default = null;

    public bool ConnectToPrintQueue(PrintQueue printer) => ConnectToPrintQueue(printer.FullName);
    public bool ConnectToPrintQueue(string printQueuePath) => Printers.Find(printQueuePath) != null;
    public bool DisconnectFromPrintQueue(PrintQueue printer) => false;
    public bool DisconnectFromPrintQueue(string printQueuePath) => false;
}
