using System.Collections;
using System.IO;
using System.Runtime.Serialization;
using System.Threading;

namespace System.Printing.IndexedProperties;

/// <summary>Something that is known about a printer, a server or a job, with its name.</summary>
public abstract class PrintProperty(string attributeName) : IDisposable, IDeserializationCallback
{
    public virtual string Name { get; } = attributeName ?? throw new ArgumentNullException(nameof(attributeName));
    public abstract object Value { get; set; }
    protected bool IsDisposed { get; set; }
    protected internal bool IsInitialized { get; protected set; }

    private protected object _value;
    private protected void Take<T>(object value)
    {
        if (value is PrintProperty p) value = p.Value;
        if (value is not (T or null)) throw new ArgumentException($"{Name} is of the type {typeof(T).Name}.", nameof(value));
        (_value, IsInitialized) = (value, true);
    }
    /// <summary>The value, or what stands for nothing said.</summary>
    private protected T Give<T>() => _value is T v ? v : default!;

    public virtual void OnDeserialization(object sender) { }
    protected virtual void InternalDispose(bool disposing) => (IsDisposed, _value) = (true, null);
    protected virtual void Dispose(bool A_0) => InternalDispose(A_0);
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}

public sealed class PrintBooleanProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintBooleanProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<bool>(); set => Take<bool>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator bool(PrintBooleanProperty attribRef) => attribRef.Give<bool>();
}

public sealed class PrintByteArrayProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintByteArrayProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<byte[]>(); set => Take<byte[]>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator byte[](PrintByteArrayProperty attribRef) => attribRef.Give<byte[]>();
}

public sealed class PrintDateTimeProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintDateTimeProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<DateTime>(); set => Take<DateTime>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator ValueType(PrintDateTimeProperty attribRef) => attribRef.Give<DateTime>();
}

public sealed class PrintDriverProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintDriverProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintDriver>(); set => Take<PrintDriver>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintDriver(PrintDriverProperty attribRef) => attribRef.Give<PrintDriver>();
}

public sealed class PrintInt32Property(string attributeName) : PrintProperty(attributeName)
{
    public PrintInt32Property(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<int>(); set => Take<int>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator int(PrintInt32Property attribRef) => attribRef.Give<int>();
}

public sealed class PrintJobPriorityProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintJobPriorityProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintJobPriority>(); set => Take<PrintJobPriority>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintJobPriority(PrintJobPriorityProperty attribRef) => attribRef.Give<PrintJobPriority>();
}

public sealed class PrintJobStatusProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintJobStatusProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintJobStatus>(); set => Take<PrintJobStatus>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintJobStatus(PrintJobStatusProperty attribRef) => attribRef.Give<PrintJobStatus>();
}

public sealed class PrintPortProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintPortProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintPort>(); set => Take<PrintPort>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintPort(PrintPortProperty attribRef) => attribRef.Give<PrintPort>();
}

public sealed class PrintProcessorProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintProcessorProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintProcessor>(); set => Take<PrintProcessor>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintProcessor(PrintProcessorProperty attribRef) => attribRef.Give<PrintProcessor>();
}

public sealed class PrintQueueAttributeProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintQueueAttributeProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintQueueAttributes>(); set => Take<PrintQueueAttributes>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintQueueAttributes(PrintQueueAttributeProperty attributeRef) => attributeRef.Give<PrintQueueAttributes>();
}

public sealed class PrintQueueProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintQueueProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintQueue>(); set => Take<PrintQueue>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintQueue(PrintQueueProperty attribRef) => attribRef.Give<PrintQueue>();
}

public sealed class PrintQueueStatusProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintQueueStatusProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintQueueStatus>(); set => Take<PrintQueueStatus>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintQueueStatus(PrintQueueStatusProperty attributeRef) => attributeRef.Give<PrintQueueStatus>();
}

public sealed class PrintServerLoggingProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintServerLoggingProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintServerEventLoggingTypes>(); set => Take<PrintServerEventLoggingTypes>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintServerEventLoggingTypes(PrintServerLoggingProperty attribRef) => attribRef.Give<PrintServerEventLoggingTypes>();
}

public sealed class PrintServerProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintServerProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintServer>(); set => Take<PrintServer>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintServer(PrintServerProperty attribRef) => attribRef.Give<PrintServer>();
}

public sealed class PrintStreamProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintStreamProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<Stream>(); set => Take<Stream>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator Stream(PrintStreamProperty attributeRef) => attributeRef.Give<Stream>();
}

public sealed class PrintStringProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintStringProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<string>(); set => Take<string>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator string(PrintStringProperty attributeRef) => attributeRef.Give<string>();
}

public sealed class PrintSystemTypeProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintSystemTypeProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<Type>(); set => Take<Type>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator Type(PrintSystemTypeProperty attribRef) => attribRef.Give<Type>();
}

public sealed class PrintThreadPriorityProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintThreadPriorityProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<ThreadPriority>(); set => Take<ThreadPriority>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator ThreadPriority(PrintThreadPriorityProperty attribRef) => attribRef.Give<ThreadPriority>();
}

public sealed class PrintTicketProperty(string attributeName) : PrintProperty(attributeName)
{
    public PrintTicketProperty(string attributeName, object attributeValue) : this(attributeName) => Value = attributeValue;
    public override object Value { get => Give<PrintTicket>(); set => Take<PrintTicket>(value); }
    protected sealed override void InternalDispose(bool disposing) => base.InternalDispose(disposing);
    public static implicit operator PrintTicket(PrintTicketProperty attribRef) => attribRef.Give<PrintTicket>();
}

/// <summary>All that is known about one object, by name.</summary>
public class PrintPropertyDictionary : Hashtable, IDisposable, IDeserializationCallback, ISerializable
{
    public PrintPropertyDictionary() { }
    protected PrintPropertyDictionary(SerializationInfo info, StreamingContext context) : base(info, context) { }

    public void Add(PrintProperty attributeValue) => base.Add(attributeValue.Name, attributeValue);
    [System.Runtime.CompilerServices.IndexerName("Property")]
    public PrintProperty this[string attribName] { get => GetProperty(attribName); set => SetProperty(attribName, value); }
    public PrintProperty GetProperty(string attribName) => (PrintProperty)base[attribName];
    public void SetProperty(string attribName, PrintProperty attribValue) => base[attribName] = attribValue;
    public override void GetObjectData(SerializationInfo info, StreamingContext context) => base.GetObjectData(info, context);
    public override void OnDeserialization(object sender) => base.OnDeserialization(sender);

    protected virtual void Dispose(bool A_0)
    {
        foreach (PrintProperty p in Values) p?.Dispose();
        Clear();
    }
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
