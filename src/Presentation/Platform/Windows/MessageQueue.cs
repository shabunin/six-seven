using System.Diagnostics;

namespace Portable.Windows;

public readonly record struct Message(nint Window, int Kind, nint W, nint L, int Time = 0, int X = 0, int Y = 0)
{
    /// <summary>The key or button behind it, negative when it went up.</summary>
    internal int Change { get; init; }
}

/// <summary>The messages that wait for one thread, with its timers.</summary>
public sealed class MessageQueue
{
    [ThreadStatic] private static MessageQueue? _current;
    public static MessageQueue Current => _current ??= new();

    private sealed class Timer { public nint Window; public nint Id; public int Every; public long Due; public Action<nint, int, nint, int>? Call; }
    /// <summary>What another thread wants done here, and waits for: mostly a message for a window, and its answer.</summary>
    /// <param name="from">The queue of that thread, if it has one.</param>
    private sealed class Sent(MessageQueue to, Func<nint> what, MessageQueue? from)
    {
        /// <summary>So often it is looked whether the other thread is still there.</summary>
        private const int EveryMs = 500;
        private readonly ManualResetEventSlim _done = new();
        private nint _answer;

        public void Carry()
        {
            try { _answer = what(); }
            finally
            {
                _done.Set();
                if (from != null) lock (from._posted) Monitor.PulseAll(from._posted);
            }
        }

        /// <summary>Meanwhile this thread answers what others send to it, as in Windows. Two that send to each other at the same time would wait for ever.</summary>
        public nint Wait()
        {
            while (!_done.IsSet && to.Thread.IsAlive)
            {
                if (from == null) { _done.Wait(EveryMs); continue; }
                from.CarrySent(true);
                lock (from._posted) if (!_done.IsSet && !from._sent.Exists(static s => s.IsAwaited)) Monitor.Wait(from._posted, EveryMs);
            }
            return _answer;
        }
    }

    private readonly LinkedList<Message> _posted = [];
    /// <summary>What comes before all messages. For some of it another thread waits.</summary>
    private readonly List<(Action What, bool IsAwaited)> _sent = [];
    private readonly List<Timer> _timers = [];
    private int _lastTimer;
    private int? _quit;

    /// <summary>Where the windows of its thread are.</summary>
    public Desktop Desktop { get; internal set; } = Desktop.ForNewQueue();
    public Thread Thread { get; } = Thread.CurrentThread;
    public int ThreadId { get; } = Environment.CurrentManagedThreadId;

    /// <summary>When and where the message came that was taken last.</summary>
    public Message Last { get; private set; }
    public nint Extra { get; set; }

    public static int Now => Environment.TickCount;

    /// <param name="at">When it happened, if that was before now.</param>
    public void Post(Message m, int? at = null)
    {
        var (x, y) = Desktop.MouseAt;
        m = m with { Time = at ?? Now, X = x, Y = y };
        lock (_posted)
        {
            // A mouse that moves on makes its older steps needless.
            if (m.Kind == WM.MouseMove && _posted.Last is { Value: { Kind: WM.MouseMove } last } && last.Window == m.Window) _posted.RemoveLast();
            _posted.AddLast(m);
            Monitor.PulseAll(_posted);
        }
        Desktop.Host.Wake(this);
    }

    public void Quit(int code)
    {
        lock (_posted) { _quit = code; Monitor.PulseAll(_posted); }
        Desktop.Host.Wake(this);
    }

    internal nint SendFromOutside(Window to, int kind, nint w, nint l) => DoFromOutside(() => to.IsDestroyed ? 0 : to.Procedure(to.Handle, kind, w, l));

    /// <summary>Does it on the thread of the queue, and waits for that. Nothing is done when the thread is gone, and the answer is 0 then.</summary>
    internal nint DoFromOutside(Func<nint> what)
    {
        if (!Thread.IsAlive) return 0;
        var s = new Sent(this, what, _current);
        Carry(s.Carry, true);
        return s.Wait();
    }

    /// <summary>Does it on the thread of the queue as soon as that looks for messages. Events of the host come this way, and the host waits for nobody.</summary>
    public void Later(Action what) => Carry(what, false);

    private void Carry(Action what, bool isAwaited)
    {
        lock (_posted) { _sent.Add((what, isAwaited)); Monitor.PulseAll(_posted); }
        Desktop.Host.Wake(this);
    }

    /// <param name="isAwaited">Only that for which another thread waits.</param>
    private void CarrySent(bool isAwaited = false)
    {
        while (true)
        {
            Action what;
            lock (_posted)
            {
                var i = _sent.FindIndex(s => s.IsAwaited || !isAwaited);
                if (i < 0) return;
                what = _sent[i].What;
                _sent.RemoveAt(i);
            }
            what();
        }
    }

    public nint SetTimer(nint window, nint id, int every, Action<nint, int, nint, int>? call)
    {
        nint got;
        lock (_posted)
        {
            var t = window != 0 || id != 0 ? _timers.Find(t => t.Window == window && t.Id == id) : null;
            if (t == null) _timers.Add(t = new() { Window = window, Id = window != 0 ? id : ++_lastTimer });
            (t.Every, t.Call) = (Math.Max(every, 1), call);
            t.Due = Stopwatch.GetTimestamp() + t.Every * Stopwatch.Frequency / 1000;
            Monitor.PulseAll(_posted);
            got = window != 0 && id == 0 ? 1 : t.Id;
        }
        // It may be waiting for longer than this.
        if (Thread != Thread.CurrentThread) Desktop.Host.Wake(this);
        return got;
    }
    public bool KillTimer(nint window, nint id) { lock (_posted) return _timers.RemoveAll(t => t.Window == window && t.Id == id) > 0; }

    internal void Forget(Window w)
    {
        lock (_posted)
        {
            _timers.RemoveAll(t => t.Window == w.Handle);
            for (var n = _posted.First; n != null;)
            {
                var next = n.Next;
                if (n.Value.Window == w.Handle) { Keys.Hear(n.Value.Change); _posted.Remove(n); }
                n = next;
            }
        }
    }

    private static bool Fits(in Message m, nint window, int from, int to) =>
        (window == 0 || m.Window == window || window == -1 && m.Window == 0 || Window.Find(m.Window) is { } w && Window.Find(window) is { } over && w.IsWithin(over))
        && (from == 0 && to == 0 || m.Kind >= from && m.Kind <= to);

    /// <summary>What the user does, and what comes of it at once. All of this keeps its order.</summary>
    private static bool IsOfUser(int kind) => kind is >= WM.NcMouseMove and <= 0xAD or WM.KeyDown or WM.KeyUp or WM.SysKeyDown or WM.SysKeyUp or WM.HostText or WM.SysCommand
        or >= WM.MouseMove and <= WM.MouseHWheel or WM.MouseLeave;

    /// <summary>
    /// The next message, if there is one. What a program has posted to itself comes before what the user does, as in Windows. WPF needs
    /// that: it lays out what a click has changed before it hears of the next one, however quickly that comes.
    /// </summary>
    public bool Peek(out Message m, nint window, int from, int to, bool take)
    {
        CarrySent();
        lock (_posted)
        {
            if (Find(out m, window, from, to, take, false) || Find(out m, window, from, to, take, true)) return true;
            if (_quit is { } code)
            {
                m = new(0, WM.Quit, code, 0, Now);
                if (take) _quit = null;
                return true;
            }
            if (_timers.Count > 0)
            {
                var now = Stopwatch.GetTimestamp();
                foreach (var t in _timers)
                {
                    m = new(t.Window, WM.Timer, t.Id, 0, Now);
                    if (t.Due > now || !Fits(m, window, from, to)) continue;
                    if (take)
                    {
                        t.Due = now + t.Every * Stopwatch.Frequency / 1000;
                        Last = m;
                        _call = t.Call;
                    }
                    return true;
                }
            }
        }
        m = default;
        return false;
    }

    private bool Find(out Message m, nint window, int from, int to, bool take, bool ofUser)
    {
        var isFirst = true;
        for (var n = _posted.First; n != null;)
        {
            var next = n.Next;
            if (IsOfUser(n.Value.Kind) != ofUser) { n = next; continue; }
            if (n.Value.Kind == WM.HostText && (isFirst || take))
            {
                // Who looks for something else only must not lose it.
                if (!Fits(n.Value with { Kind = WM.Char }, window, from, to)) { n = next; continue; }
                // Text belongs to the key before it. If that key did something else, nobody is to get the text.
                if (_keyWasUsed) { _posted.Remove(n); n = next; continue; }
                n.Value = n.Value with { Kind = WM.Char };
            }
            isFirst = false;
            if (!Fits(n.Value, window, from, to)) { n = next; continue; }
            m = n.Value;
            if (take)
            {
                _posted.Remove(n);
                Keys.Hear(m.Change);
                Last = m;
                if (m.Kind is WM.KeyDown or WM.SysKeyDown) _keyWasUsed = true;
                else if (m.Kind is WM.KeyUp or WM.SysKeyUp) _keyWasUsed = false;
            }
            return true;
        }
        m = default;
        return false;
    }
    private Action<nint, int, nint, int>? _call;
    private bool _keyWasUsed;

    /// <summary>A key was not used for anything else and becomes text. What it writes on its own comes from here, the rest from the host.</summary>
    public bool Translate(in Message m)
    {
        if (m.Kind is not (WM.KeyDown or WM.SysKeyDown)) return false;
        _keyWasUsed = false;
        var key = (int)m.W;
        var control = Keys.IsDown(0x11);
        var alt = Keys.IsDown(0x12);
        char? c = key switch
        {
            0x08 => control ? '\x7F' : '\b',
            0x09 => '\t',
            0x0D => control ? '\n' : '\r',
            0x1B => '\x1B',
            >= 0x41 and <= 0x5A when control && !alt => (char)(key - 0x40),
            >= 0x41 and <= 0x5A when alt && !control => (char)(key + 0x20),
            >= 0x30 and <= 0x39 when alt && !control => (char)key,
            0x20 when alt && !control => ' ',
            _ => null,
        };
        if (c == null) return false;
        lock (_posted) _posted.AddFirst(new Message(m.Window, m.Kind == WM.SysKeyDown ? WM.SysChar : WM.Char, c.Value, m.L, m.Time, m.X, m.Y));
        return true;
    }
    /// <summary>Whether the user did something that still waits.</summary>
    public bool HasInput { get { lock (_posted) return _posted.Count > 0 || _sent.Count > 0; } }

    /// <summary>Waits for the next message. False when the loop should end.</summary>
    public bool Get(out Message m, nint window, int from, int to)
    {
        while (!Peek(out m, window, from, to, true)) Wait(-1);
        return m.Kind != WM.Quit;
    }

    public bool HasWork { get { lock (_posted) return _posted.Count > 0 || _sent.Count > 0 || _quit != null || _timers.Exists(static t => t.Due <= Stopwatch.GetTimestamp()); } }

    /// <summary>How long until a timer is due, -1 for never.</summary>
    public int UntilTimer
    {
        get
        {
            lock (_posted)
            {
                if (_timers.Count == 0) return -1;
                var left = _timers.Min(static t => t.Due) - Stopwatch.GetTimestamp();
                return left <= 0 ? 0 : (int)Math.Min(int.MaxValue, left * 1000 / Stopwatch.Frequency + 1);
            }
        }
    }

    /// <summary>Waits until there is something to do or the time is over, -1 for as long as it takes.</summary>
    public void Wait(int most)
    {
        var until = UntilTimer;
        if (until >= 0 && (most < 0 || until < most)) most = until;
        if (HasWork) return;
        if (Desktop.Host.Serves(this)) Desktop.Host.Wait(this, most);
        else
            lock (_posted)
                if (_posted.Count == 0 && _sent.Count == 0 && _quit == null) Monitor.Wait(_posted, most);
    }

    /// <summary>Goes on with the messages until something elsewhere is done, as a dialog of the system does.</summary>
    public void WaitFor(Task task)
    {
        task.ContinueWith(_ => Later(static () => { }), TaskScheduler.Default);
        while (!task.IsCompleted)
        {
            if (!Peek(out var m, 0, 0, 0, true)) { Wait(-1); continue; }
            if (m.Kind == WM.Quit)
            {
                // The program ends: whoever runs the outer loop has to hear of it.
                task.Wait();
                Quit((int)m.W);
                return;
            }
            Translate(m);
            Dispatch(m);
        }
    }

    public nint Dispatch(in Message m)
    {
        if (m.Kind == WM.Timer && _call is { } call)
        {
            _call = null;
            call(m.Window, m.Kind, m.W, Now);
            return 0;
        }
        return Window.Find(m.Window) is { } w ? w.Procedure(m.Window, m.Kind, m.W, m.L) : 0;
    }
}

/// <summary>Things others wait for, known by number as well.</summary>
public static class Waits
{
    /// <summary>A number for the event, under which it stays alive until it is set.</summary>
    public static nint Share(Microsoft.Win32.SafeHandles.SafeWaitHandle e)
    {
        var held = false;
        e.DangerousAddRef(ref held);
        return Handles.Add(e);
    }
    /// <summary>Lets go whoever waits for the event with this number, and forgets the number.</summary>
    public static void Set(nint number)
    {
        if (Handles.Find<Microsoft.Win32.SafeHandles.SafeWaitHandle>(number) is not { } e) return;
        Set(e);
        e.DangerousRelease();
        Handles.Forget(number);
    }
    public static void Set(Microsoft.Win32.SafeHandles.SafeWaitHandle e)
    {
        var any = new EventWaitHandle(false, EventResetMode.AutoReset);
        var own = any.SafeWaitHandle;
        any.SafeWaitHandle = e;
        own.Dispose();
        any.Set();
    }

    /// <summary>Waits for things that are known by the numbers of the system, and lets nobody in meanwhile.</summary>
    public static int For(nint[] handles, bool all, int milliseconds)
    {
        var old = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var waits = Array.ConvertAll(handles, static h =>
            {
                var e = new ManualResetEvent(false);
                var own = e.SafeWaitHandle;
                e.SafeWaitHandle = new(h, false);
                own.Dispose();
                return (WaitHandle)e;
            });
            if (all) return WaitHandle.WaitAll(waits, milliseconds) ? 0 : WaitHandle.WaitTimeout;
            return WaitHandle.WaitAny(waits, milliseconds);
        }
        catch (AbandonedMutexException e) { return 0x80 + Math.Max(e.MutexIndex, 0); }
        finally { SynchronizationContext.SetSynchronizationContext(old); }
    }
}
