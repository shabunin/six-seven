using System.Collections.Concurrent;

namespace Portable;

/// <summary>
/// The code above keeps what it got from the system as plain numbers and counts references to it.
/// Here the numbers stand for objects of ours. An object that can be disposed is disposed with its last reference.
/// </summary>
public static class Handles
{
    private sealed class Entry(object target) { public object Target = target; public int Count = 1; }

    private static readonly ConcurrentDictionary<nint, Entry> All = [];
    private static long _last = 0x10000;

    public static nint Add(object target)
    {
        var n = (nint)Interlocked.Add(ref _last, 16);
        All[n] = new(target);
        return n;
    }

    public static T? Find<T>(nint handle) where T : class => All.TryGetValue(handle, out var e) ? e.Target as T : null;
    public static T Get<T>(nint handle) where T : class => Find<T>(handle) ?? throw new ArgumentException($"{handle:x} is not a {typeof(T).Name}.");

    /// <summary>From now on the number stands for another object.</summary>
    public static void Replace(nint handle, object target) { if (All.TryGetValue(handle, out var e)) e.Target = target; }

    /// <summary>The number means nothing any more. What it stood for is left as it is.</summary>
    public static void Forget(nint handle) => All.TryRemove(handle, out _);

    public static int AddRef(nint handle) => All.TryGetValue(handle, out var e) ? Interlocked.Increment(ref e.Count) : 0;
    public static int Release(nint handle)
    {
        if (!All.TryGetValue(handle, out var e)) return 0;
        var left = Interlocked.Decrement(ref e.Count);
        if (left != 0) return left;
        All.TryRemove(handle, out _);
        (e.Target as IDisposable)?.Dispose();
        return 0;
    }
}
