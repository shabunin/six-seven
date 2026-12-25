#nullable enable
using System.Collections.Generic;
using System.Threading;

namespace System.Runtime.Remoting.Messaging;

/// <summary>Values that go along with a call: the logical ones into other threads too, the others stay in this one.</summary>
public sealed class CallContext
{
    private static readonly AsyncLocal<Dictionary<string, object?>?> Logical = new();
    [ThreadStatic] private static Dictionary<string, object?>? _here;

    private CallContext() { }

    public static object? LogicalGetData(string name) => Logical.Value?.GetValueOrDefault(name);
    // A new one each time: a call that has gone its own way keeps what it had.
    public static void LogicalSetData(string name, object? data) => Logical.Value = new(Logical.Value ?? []) { [name] = data };
    public static object? GetData(string name) => _here != null && _here.TryGetValue(name, out var v) ? v : LogicalGetData(name);

    public static void SetData(string name, object? data)
    {
        if (data is ILogicalThreadAffinative) { LogicalSetData(name, data); return; }
        (_here ??= [])[name] = data;
    }

    public static void FreeNamedDataSlot(string name)
    {
        _here?.Remove(name);
        if (Logical.Value is not { } all || !all.ContainsKey(name)) return;
        var left = new Dictionary<string, object?>(all);
        left.Remove(name);
        Logical.Value = left;
    }
}

public interface ILogicalThreadAffinative;
