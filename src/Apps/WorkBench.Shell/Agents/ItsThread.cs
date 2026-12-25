using System.Diagnostics;
using System.Windows.Interop;
using System.Windows.Threading;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>
/// An app may have windows on other threads too, such as a message at the end of long work. What is in a window can be looked at and
/// used only on its own thread.
/// </summary>
internal static class ItsThread
{
    /// <summary>So long a window may be busy before it is left out.</summary>
    private static readonly TimeSpan MostBusy = TimeSpan.FromSeconds(1);

    /// <summary>Asks something on the thread of what is asked about.</summary>
    /// <returns>Nothing when the thread does not answer, or has come to its end.</returns>
    public static T? On<T>(DispatcherObject its, Func<T?> ask)
    {
        if (its.CheckAccess()) return ask();
        try { return its.Dispatcher.Invoke(ask, DispatcherPriority.Loaded, CancellationToken.None, MostBusy); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException) { return default; }
    }

    /// <summary>Does something on the thread of a window, and waits until it is done. When the window is closed by that, its thread may have come to its end.</summary>
    /// <exception cref="ValueException">The window does not answer.</exception>
    public static async Task Do(HwndSource window, Func<Task> work, TimeSpan patience)
    {
        var thread = window.Dispatcher;
        Task Knock() => thread.InvokeAsync(static () => { }, DispatcherPriority.Send).Task;
        var (done, heard, silent) = (thread.InvokeAsync(work).Task.Unwrap(), Knock(), Stopwatch.StartNew());
        while (await Task.WhenAny(done, Task.Delay(20)) != done)
        {
            if (window.IsDisposed || thread.HasShutdownStarted)
            {
                if (await Task.WhenAny(done, Task.Delay(100)) == done) break;
                return;
            }
            if (heard.IsCompleted) { heard = Knock(); silent.Restart(); }
            else if (silent.Elapsed > patience) throw new ValueException($"This window does not answer since {patience.TotalSeconds:0} seconds. It is busy, or it hangs.");
        }
        await done;
    }
}
