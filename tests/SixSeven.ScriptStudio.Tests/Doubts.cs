using System.Diagnostics;

namespace SixSeven.ScriptStudio.Tests;

/// <summary>
/// AvalonEdit changes a sealed object when it starts. The debug build of WPF has doubts about that, and the program only writes
/// them down. Here this one is let through, and every other one lets the test fail.
/// </summary>
internal sealed class Doubts : TraceListener
{
    public static void Listen()
    {
        if (Trace.Listeners is [Doubts]) return;
        Trace.Listeners.Clear();
        Trace.Listeners.Add(new Doubts());
    }

    public override void Write(string? message) { }
    public override void WriteLine(string? message) { }
    public override void Fail(string? message) => Fail(message, null);
    public override void Fail(string? message, string? detailMessage)
    {
        if (message != "A Sealed DO cannot be modified") throw new InvalidOperationException($"WPF doubts: {message} {detailMessage}");
    }
}
