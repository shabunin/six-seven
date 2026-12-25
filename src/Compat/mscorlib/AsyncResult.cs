#nullable enable
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.Remoting.Messaging;

/// <summary>
/// What BeginInvoke of a delegate gives back. The delegates of .NET have that method still, but it only says that it does
/// nothing any more, so the calls in an app are sent here instead.
/// </summary>
public class AsyncResult : IAsyncResult
{
    private readonly Lock _lock = new();
    private ManualResetEvent? _done;
    private object?[] _arguments = [];
    private object? _result;
    private ExceptionDispatchInfo? _error;

    internal AsyncResult(Delegate what, object? state) => (AsyncDelegate, AsyncState) = (what, state);

    public virtual object AsyncDelegate { get; }
    public virtual object? AsyncState { get; }
    public virtual bool CompletedSynchronously => false;
    public virtual bool IsCompleted { get; private set; }
    public bool EndInvokeCalled { get; set; }
    public virtual WaitHandle AsyncWaitHandle { get { lock (_lock) return _done ??= new ManualResetEvent(IsCompleted); } }

    private void Run(AsyncCallback? callback)
    {
        try { _result = ((Delegate)AsyncDelegate).DynamicInvoke(_arguments); }
        // Whoever asks for the end gets it.
        catch (TargetInvocationException e) when (e.InnerException != null) { _error = ExceptionDispatchInfo.Capture(e.InnerException); }
        catch (Exception e) { _error = ExceptionDispatchInfo.Capture(e); }
        lock (_lock)
        {
            IsCompleted = true;
            _done?.Set();
        }
        callback?.Invoke(this);
    }

    /// <summary>Calls a delegate on another thread.</summary>
    public static IAsyncResult Begin(Delegate what, object?[] arguments, AsyncCallback? callback, object? state)
    {
        if (what == null) throw new NullReferenceException();
        if (what.GetInvocationList().Length > 1) throw new ArgumentException("The delegate must have only one target.");
        var r = new AsyncResult(what, state) { _arguments = arguments };
        ThreadPool.QueueUserWorkItem(_ => r.Run(callback));
        return r;
    }

    /// <summary>Waits for the end of the call.</summary>
    /// <param name="arguments">Those that the delegate may change, as they are now.</param>
    public static object? End(Delegate what, IAsyncResult result, out object?[] arguments)
    {
        if (what == null) throw new NullReferenceException();
        if (result is not AsyncResult r || !Equals(r.AsyncDelegate, what)) throw new InvalidOperationException("The IAsyncResult object provided does not match this delegate.");
        lock (r._lock)
        {
            if (r.EndInvokeCalled) throw new InvalidOperationException("EndInvoke can only be called once for each asynchronous operation.");
            r.EndInvokeCalled = true;
        }
        r.AsyncWaitHandle.WaitOne();
        r._error?.Throw();
        arguments = [.. Changed(what, r._arguments)];
        return r._result;
    }

    private static System.Collections.Generic.IEnumerable<object?> Changed(Delegate what, object?[] all)
    {
        foreach (var p in what.GetType().GetMethod("Invoke")!.GetParameters()) if (p.ParameterType.IsByRef) yield return all[p.Position];
    }
}
