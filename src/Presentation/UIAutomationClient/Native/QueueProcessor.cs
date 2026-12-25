#nullable enable
using System.Collections.Concurrent;
using System.Threading;

namespace MS.Internal.Automation;

internal abstract class QueueItem
{
    internal abstract void Process();
}

/// <summary>A thread for what those are told who listen: they may ask back, and must not hold up the one who tells.</summary>
internal sealed class QueueProcessor
{
    private readonly BlockingCollection<QueueItem> _items = [];

    internal void StartOnThread() => new Thread(() => { foreach (var i in _items.GetConsumingEnumerable()) i.Process(); }) { IsBackground = true, Name = "UIAutomation" }.Start();

    internal bool PostWorkItem(QueueItem item)
    {
        try { _items.Add(item); return true; }
        catch (System.InvalidOperationException) { return false; } // It has been ended.
    }

    internal bool PostSyncWorkItem(QueueItem item)
    {
        using var done = new ManualResetEventSlim();
        if (!PostWorkItem(new Waited(item, done))) return false;
        return done.Wait(10000);
    }

    internal void PostQuit() => _items.CompleteAdding();

    private sealed class Waited(QueueItem item, ManualResetEventSlim done) : QueueItem
    {
        internal override void Process() { try { item.Process(); } finally { done.Set(); } }
    }
}
