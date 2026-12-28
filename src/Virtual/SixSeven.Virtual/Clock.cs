using System.Diagnostics;

namespace SixSeven.Virtual;

/// <summary>
/// Does what is to be done on a line, one thing after another. So no device has to lock anything. Whoever is outside, such as a
/// window, asks for something with <see cref="Post"/>.
/// </summary>
public abstract class Clock
{
    /// <summary>Something that is to be done. Whoever does not want it any more disposes of it.</summary>
    private protected sealed class Due(TimeSpan at, Action work) : IDisposable
    {
        public TimeSpan At => at;
        public Action? Work { get; private set; } = work;
        public void Dispose() => Work = null;
    }

    private protected List<Due> Waiting { get; } = [];

    /// <summary>How long it is running.</summary>
    public abstract TimeSpan Now { get; }
    /// <summary>Something went wrong in what was done. The clock goes on.</summary>
    public event Action<Exception>? Failed;

    public void Post(Action work) => After(TimeSpan.Zero, work);

    /// <summary>Does something after a while, unless it is disposed of before.</summary>
    public IDisposable After(TimeSpan delay, Action work)
    {
        lock (Waiting)
        {
            var due = new Due(Now + delay, work);
            var i = Waiting.Count;
            while (i > 0 && Waiting[i - 1].At > due.At) i--;
            Waiting.Insert(i, due);
            Monitor.PulseAll(Waiting);
            return due;
        }
    }

    private protected void Do(Due due) => Try(() => due.Work?.Invoke());

    /// <summary>Does something at once, on the thread of whoever asks. What goes wrong is told, and nothing else ends with it.</summary>
    internal void Try(Action work)
    {
        try { work(); }
        catch (Exception e) { Failed?.Invoke(e); }
    }
}

/// <summary>The real time. It has a thread of its own.</summary>
public sealed class LiveClock : Clock, IDisposable
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly Thread _thread;
    // Only its own thread knows it.
    private bool _isOver;

    public LiveClock()
    {
        _thread = new(Work) { IsBackground = true, Name = "Virtual line" };
        _thread.Start();
    }

    public override TimeSpan Now => _watch.Elapsed;

    private void Work()
    {
        while (!_isOver)
        {
            Due next;
            lock (Waiting)
            {
                while (Waiting.Count == 0 || Waiting[0].At > Now)
                    if (Waiting.Count == 0) Monitor.Wait(Waiting);
                    // It does not wait for less than a millisecond, and must not come too early.
                    else Monitor.Wait(Waiting, TimeSpan.FromMilliseconds(Math.Ceiling(Math.Max(0, (Waiting[0].At - Now).TotalMilliseconds))));
                next = Waiting[0];
                Waiting.RemoveAt(0);
            }
            Do(next);
        }
    }

    /// <summary>Ends it. What was asked for until now is still done, and what is to come later is not.</summary>
    public void Dispose()
    {
        Post(() => _isOver = true);
        // It does not wait for ever: what is done there may be waiting for the one who is here.
        if (Thread.CurrentThread != _thread) _thread.Join(1000);
    }
}

/// <summary>A time that stands still until somebody turns it on. Tests need no patience with it.</summary>
public sealed class HandClock : Clock
{
    private TimeSpan _now;
    public override TimeSpan Now => _now;

    /// <summary>Lets the time go, with all that is to be done until then.</summary>
    public void Go(double seconds = 0)
    {
        var end = _now + TimeSpan.FromSeconds(seconds);
        while (true)
        {
            Due next;
            lock (Waiting)
            {
                if (Waiting.Count == 0 || Waiting[0].At > end) break;
                next = Waiting[0];
                Waiting.RemoveAt(0);
            }
            if (next.At > _now) _now = next.At;
            Do(next);
        }
        _now = end;
    }
}
