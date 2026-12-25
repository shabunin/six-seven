using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Printing.IndexedProperties;

namespace System.Printing;

/// <summary>A printer, a server of printers, a job: whatever has a name and properties.</summary>
public abstract class PrintSystemObject : IDisposable
{
    private string _name = "";

    protected PrintSystemObject() { }
    protected PrintSystemObject(PrintSystemObjectLoadMode mode) { }

    public virtual string Name { get => _name; internal set => _name = value; }
    public virtual PrintSystemObject Parent => null;
    public PrintPropertyDictionary PropertiesCollection { get { field ??= Known(); return field; } private protected set; }
    protected bool IsDisposed { get; set; }

    /// <summary>What <see cref="PropertiesCollection"/> begins with.</summary>
    private protected virtual PrintPropertyDictionary Known() => new() { new PrintStringProperty("Name", Name) };

    protected static string[] BaseAttributeNames() => ["Name"];
    protected void Initialize() { }
    public abstract void Commit();
    public abstract void Refresh();

    protected virtual void InternalDispose(bool disposing) => IsDisposed = true;
    protected virtual void Dispose(bool A_0) => InternalDispose(A_0);
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Windows would change the printer itself here. That is left to the system that it belongs to.</summary>
    private protected static Exception Denied(string what, string name) => new PrintQueueException(PrinterHResult.HResultFromWin32(5), what, name);
}

public abstract class PrintSystemObjects : IDisposable
{
    protected PrintSystemObjects() { }
    protected virtual void Dispose(bool A_0) { }
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}

public class PrintSystemObjectPropertyChangedEventArgs(string eventName) : EventArgs, IDisposable
{
    public string PropertyName { get; } = eventName;
    protected virtual void Dispose(bool A_0) { }
    public void Dispose() => Dispose(true);
}

public class PrintSystemObjectPropertiesChangedEventArgs(StringCollection events) : EventArgs, IDisposable
{
    public StringCollection PropertiesNames { get; } = events;
    protected virtual void Dispose(bool A_0) { }
    public void Dispose() => Dispose(true);
}

public abstract class PrintFilter : PrintSystemObject
{
    internal PrintFilter(string name) => Name = name;
    protected override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
}

public sealed class PrintDriver : PrintFilter
{
    internal PrintDriver(string name) : base(name) { }
    public sealed override void Commit() { }
    public sealed override void Refresh() { }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
}

public sealed class PrintProcessor : PrintFilter
{
    internal PrintProcessor(string name) : base(name) { }
    public sealed override void Commit() { }
    public sealed override void Refresh() { }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
}

public sealed class PrintPort : PrintSystemObject
{
    internal PrintPort(string name) => Name = name;
    public sealed override void Commit() { }
    public sealed override void Refresh() { }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
}

public class PrintQueueStringProperty
{
    public string Name { get; set; }
    public PrintQueueStringPropertyType Type { get; set; }
}

public class PrintQueueCollection : PrintSystemObjects, IEnumerable<PrintQueue>
{
    private readonly List<PrintQueue> _all = [];

    public PrintQueueCollection() { }
    public PrintQueueCollection(PrintServer printServer, string[] propertyFilter) : this(printServer, propertyFilter, [EnumeratedPrintQueueTypes.Local]) { }
    public PrintQueueCollection(PrintServer printServer, string[] propertyFilter, EnumeratedPrintQueueTypes[] enumerationFlag) => _all.AddRange(Portable.Printing.Printers.All.Select(p => new PrintQueue(printServer, p)));

    public static object SyncRoot { get; } = new();
    public void Add(PrintQueue printObject) => _all.Add(printObject);
    public virtual IEnumerator<PrintQueue> GetEnumerator() => _all.GetEnumerator();
    public virtual IEnumerator GetNonGenericEnumerator() => _all.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetNonGenericEnumerator();
    protected override void Dispose(bool A_0) => base.Dispose(A_0);
}

public class PrintJobInfoCollection : PrintSystemObjects, IEnumerable<PrintSystemJobInfo>
{
    private readonly List<PrintSystemJobInfo> _all;

    public PrintJobInfoCollection(PrintQueue printQueue, string[] propertyFilter) => _all = [.. printQueue.Jobs];

    public void Add(PrintSystemJobInfo printObject) => _all.Add(printObject);
    public virtual IEnumerator<PrintSystemJobInfo> GetEnumerator() => _all.GetEnumerator();
    public virtual IEnumerator GetNonGenericEnumerator() => _all.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetNonGenericEnumerator();
    protected override void Dispose(bool A_0) => base.Dispose(A_0);
}

/// <summary>The paper, and the part of it that can be printed on, in units of 1/96 inch.</summary>
public class PrintDocumentImageableArea
{
    internal PrintDocumentImageableArea() { }
    public double OriginWidth { get; internal init; }
    public double OriginHeight { get; internal init; }
    public double ExtentWidth { get; internal init; }
    public double ExtentHeight { get; internal init; }
    public double MediaSizeWidth { get; internal init; }
    public double MediaSizeHeight { get; internal init; }
}

public class PrintJobSettings
{
    internal PrintJobSettings(PrintTicket ticket) => CurrentPrintTicket = ticket;
    public PrintTicket CurrentPrintTicket { get; set; }
    public string Description { get; set; } = "Document";
}
