using System.Diagnostics;

namespace SixSeven.Host;

/// <summary>What WPF finds odd in itself is for the messages, and no reason to stop the program, as .NET does it.</summary>
public sealed class Doubts : TraceListener
{
    private Doubts() { }
    private readonly HashSet<string> _told = [];

    public static void Listen()
    {
        Trace.Listeners.Clear();
        Trace.Listeners.Add(new Doubts());
    }

    /// <summary>
    /// AvalonEdit freezes its key bindings on purpose, so that they hold on to nothing, and gives them to a list then. Only the debug
    /// build of WPF looks for that, and it does no harm.
    /// </summary>
    private static bool IsKnown(string? message, StackTrace way) => message == "A Sealed DO cannot be modified" && way.GetFrames().Any(f => f.GetMethod()?.Name == "ProvideSelfAsInheritanceContext");

    public override void Write(string? message) { }
    public override void WriteLine(string? message) { }
    public override void Fail(string? message, string? detail)
    {
        var way = new StackTrace(1);
        if (IsKnown(message, way)) return;
        // One place can doubt the same thing hundreds of times. Once is enough to know of it.
        var place = message + string.Concat(way.GetFrames().Take(12).Select(f => f.GetMethod() is { } m ? $"|{m.DeclaringType}.{m.Name}" : "|"));
        lock (_told) if (!_told.Add(place)) return;
        Log.Write("WPF", "WARN", $"{message} {detail}".Trim() + Environment.NewLine + way);
    }
}
