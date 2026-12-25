using System.Collections.Immutable;

namespace Portable.Windows;

/// <summary>
/// What the windows of a thread have in common: the order in which they lie, the mouse, the keyboard, and the host that gives them
/// a place. All threads of the program are on one desktop. A thread can have one of its own, see <see cref="Stage"/>: what is done
/// there takes neither the mouse nor the keyboard from the user, and a dialog there keeps nobody else waiting.
/// </summary>
public sealed class Desktop
{
    /// <summary>The one that the user works on.</summary>
    public static Desktop Main { get; } = new(new HiddenHost());
    [ThreadStatic] private static Desktop? _own;
    private static ImmutableArray<Desktop> _others = [];

    internal Desktop(Host host) => Host = host;

    /// <summary>That of this thread.</summary>
    public static Desktop Current => _own ?? Main;
    /// <summary>Whether there is only the one of the program.</summary>
    public static bool IsAlone => _others.IsEmpty;

    /// <summary>
    /// That of whoever asks. A thread without windows belongs to none, but the app that is at work there may be on one of its own.
    /// </summary>
    public static Desktop Asking => _own ?? (IsAlone ? Main : Copies.Asking()?.Desktop is { } its && _others.Contains(its) ? its : Main);

    /// <summary>
    /// The stage that this is asked from, when somebody else than the user works there. Nothing that is done there may come to the
    /// screen, the clipboard or the printer of the user.
    /// </summary>
    public static Stage? Apart => !IsAlone && Asking.Host is Stage { IsForUser: false } stage ? stage : null;

    /// <summary>This thread belongs to it from now on. Nothing may have been done with windows here before.</summary>
    public void Take() => _own = this;

    /// <summary>What a thread gets that begins to work with windows. One of the pool goes on to others afterwards and belongs to nobody.</summary>
    internal static Desktop ForNewQueue()
    {
        if (_own != null) return _own;
        var asking = Asking;
        if (asking == Main || Thread.CurrentThread.IsThreadPoolThread) return Main;
        return _own = asking;
    }

    /// <summary>Does something on the desktop of whoever asks, such as showing a message from a thread that has no windows.</summary>
    public static T ForCaller<T>(Func<T> work)
    {
        if (_own != null || Asking is var its && its == Main) return work();
        var queue = MessageQueue.Current;
        var before = queue.Desktop;
        (_own, queue.Desktop) = (its, its);
        try { return work(); }
        finally { (_own, queue.Desktop) = (null, before); }
    }

    internal void Open() => ImmutableInterlocked.Update(ref _others, static (all, d) => all.Add(d), this);
    internal void Close() => ImmutableInterlocked.Update(ref _others, static (all, d) => all.Remove(d), this);

    public Host Host { get; internal set; }
    /// <summary>The application of WPF that belongs to it. Nothing for the one of the program, which WPF keeps itself.</summary>
    public object? Application { get; set; }
    /// <summary>The clipboard, where it is not the one of the system.</summary>
    internal string? Copied;
    /// <summary>What WPF has put there besides the text.</summary>
    public object? CopiedData { get; set; }
    /// <summary>Whether what is being dragged may be let go where the mouse is. Null while nothing is dragged.</summary>
    public bool? MayDrop { get; set; }

    // The windows.

    /// <summary>Those that stand by themselves, the uppermost first.</summary>
    internal readonly List<Window> Order = [];
    internal Window? Active, Focused;

    // The keyboard and the mouse, see Keys and Mouse.

    internal readonly byte[] Heard = new byte[256], Real = new byte[256];
    internal (int X, int Y) MouseAt;
    internal Window? Captured, Over, LeaveFor;
    internal (int Button, int Time, int X, int Y, Window? W, int Count) Click;
    internal nint Cursor;
    internal int CursorShown;
}
