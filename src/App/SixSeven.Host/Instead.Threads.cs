using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;

namespace SixSeven.Host;

/// <summary>
/// The end of a thread from outside. .NET can still do that, but offers it only for work that was started for it with
/// <see cref="ControlledExecution"/>, as a thread that is stopped anywhere may leave things behind half done. An app that was
/// made for .NET Framework has lived with that: without it, its thread would go on after its end.
/// One thing is different: a thread that waits is woken with a <see cref="ThreadInterruptedException"/> first.
/// </summary>
public static partial class Instead
{
    private static readonly MethodInfo? Stop = typeof(ControlledExecution).GetMethod("AbortThread", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly MethodInfo? Stay = typeof(ControlledExecution).GetMethod("ResetAbortThread", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly MethodInfo? Native = typeof(Thread).GetMethod("GetNativeHandle", BindingFlags.NonPublic | BindingFlags.Instance);
    private static bool IsPossible => Stop != null && Stay != null && Native != null;

    private sealed class Asked { public volatile bool ToStop; }
    // Those where somebody waits for the exception. In any other it would end the program.
    private static readonly ConditionalWeakTable<Thread, Asked> Ours = [];

    private static void Guard(Action start)
    {
        var asked = Ours.GetOrCreateValue(Thread.CurrentThread);
        try
        {
            try { start(); }
            catch (ThreadInterruptedException) when (asked.ToStop) { }
            // The exception is on its way, and has to come while there is somebody to catch it.
            for (var since = Stopwatch.StartNew(); asked.ToStop && since.ElapsedMilliseconds < 2000;) Thread.SpinWait(100);
        }
        catch (ThreadAbortException) { Stay!.Invoke(null, null); }
    }

    // Named ones with rights of access. Only Windows has those rights; elsewhere they are named ones like any other, there for the user who made them.
    [InsteadOf(typeof(Mutex), IsMade = true)]
    public static Mutex NewMutex(bool initiallyOwned, string name, out bool createdNew, System.Security.AccessControl.MutexSecurity mutexSecurity) =>
        OperatingSystem.IsWindows() ? MutexAcl.Create(initiallyOwned, name, out createdNew, mutexSecurity) : new Mutex(initiallyOwned, name, out createdNew);

    [InsteadOf(typeof(Semaphore), IsMade = true)]
    public static Semaphore NewSemaphore(int initialCount, int maximumCount, string name, out bool createdNew, System.Security.AccessControl.SemaphoreSecurity semaphoreSecurity) =>
        OperatingSystem.IsWindows() ? SemaphoreAcl.Create(initialCount, maximumCount, name, out createdNew, semaphoreSecurity) : new Semaphore(initialCount, maximumCount, name, out createdNew);

    [InsteadOf(typeof(EventWaitHandle), IsMade = true)]
    public static EventWaitHandle NewEventWaitHandle(bool initialState, EventResetMode mode, string name, out bool createdNew, System.Security.AccessControl.EventWaitHandleSecurity eventSecurity) =>
        OperatingSystem.IsWindows() ? EventWaitHandleAcl.Create(initialState, mode, name, out createdNew, eventSecurity) : new EventWaitHandle(initialState, mode, name, out createdNew);

    private static Thread Keep(Thread t) { Ours.GetOrCreateValue(t); return t; }

    [InsteadOf(typeof(Thread), IsMade = true)]
    public static Thread NewThread(ThreadStart start) => start != null && IsPossible ? Keep(new(() => Guard(() => start()))) : new(start!);

    [InsteadOf(typeof(Thread), IsMade = true)]
    public static Thread NewThread(ThreadStart start, int maxStackSize) => start != null && IsPossible ? Keep(new(() => Guard(() => start()), maxStackSize)) : new(start!, maxStackSize);

    [InsteadOf(typeof(Thread), IsMade = true)]
    public static Thread NewThread(ParameterizedThreadStart start) => start != null && IsPossible ? Keep(new(x => Guard(() => start(x)))) : new(start!);

    [InsteadOf(typeof(Thread), IsMade = true)]
    public static Thread NewThread(ParameterizedThreadStart start, int maxStackSize) => start != null && IsPossible ? Keep(new(x => Guard(() => start(x)), maxStackSize)) : new(start!, maxStackSize);

    [InsteadOf(typeof(Thread), true)]
    public static void Abort(Thread thread)
    {
        ArgumentNullException.ThrowIfNull(thread);
        if (!Ours.TryGetValue(thread, out var asked)) throw new PlatformNotSupportedException("Only a thread that the app has started itself can be stopped from outside.");
        if (!thread.IsAlive) return;
        asked.ToStop = true;
        object[] handle = [Native!.Invoke(thread, null)!];
        // This comes back when the thread has got the exception. One that waits does not get it until it is woken.
        var stop = new Thread(() => Stop!.Invoke(null, handle)) { IsBackground = true };
        stop.Start();
        // Its own end: it does not go on from here.
        for (var since = Stopwatch.StartNew(); thread == Thread.CurrentThread && since.ElapsedMilliseconds < 2000;) Thread.SpinWait(100);
        if (stop.Join(20)) return;
        for (var since = Stopwatch.StartNew(); since.ElapsedMilliseconds < 2000 && thread.IsAlive; )
        {
            if ((thread.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0) { thread.Interrupt(); stop.Join(1000); return; }
            if (stop.Join(20)) return;
        }
    }

    [InsteadOf(typeof(Thread), true)]
    public static void Abort(Thread thread, object stateInfo) => Abort(thread);

    [InsteadOf(typeof(Thread))]
    public static void ResetAbort()
    {
        if (!Ours.TryGetValue(Thread.CurrentThread, out var asked) || !asked.ToStop) throw new ThreadStateException("Nobody has asked this thread to stop.");
        asked.ToStop = false;
        Stay!.Invoke(null, null);
    }
}
