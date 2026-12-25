using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace SixSeven.Host.Tests;

/// <summary>What gets into the messages, and how a line of them is shown.</summary>
public sealed class LogTests
{
    private static LogLine Line(string text) => new(new(2026, 1, 2, 3, 4, 5), "WPF", "WARN", text);

    [Fact]
    public void A_long_message_is_one_line_in_the_list()
    {
        var one = Line(" Loaded. ");
        Assert.Equal(("Loaded.", false), (one.Short, one.HasMore));
        var many = Line("It failed\r\n   at A()\r\n   at B()");
        Assert.Equal(("It failed …", true), (many.Short, many.HasMore));
        Assert.Equal("03:04:05", many.Clock);
    }

    [Fact]
    public void A_failure_never_says_success()
    {
        // Linux has this word for the number 0, with which a call for a window that is gone fails.
        var text = Log.Explain(new System.Reflection.TargetInvocationException(new System.ComponentModel.Win32Exception(0)));
        Assert.DoesNotContain("Success", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("failed", text, StringComparison.Ordinal);
        Assert.Equal(new System.ComponentModel.Win32Exception(5).Message, Log.Explain(new System.ComponentModel.Win32Exception(5)));
    }

    // Stands for the place in WPF: the name is what tells it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ProvideSelfAsInheritanceContext(TraceListener to) { to.Fail("A Sealed DO cannot be modified", ""); GC.KeepAlive(to); }

    [Fact]
    public void A_doubt_that_is_known_to_do_no_harm_is_not_told()
    {
        var listeners = Trace.Listeners.Cast<TraceListener>().ToArray();
        try
        {
            Doubts.Listen();
            var doubts = Assert.IsType<Doubts>(Assert.Single(Trace.Listeners.Cast<TraceListener>()));
            var before = Log.Lines.Count(l => l.Source == "WPF");
            ProvideSelfAsInheritanceContext(doubts);
            Assert.Equal(before, Log.Lines.Count(l => l.Source == "WPF"));
            // The same words from elsewhere are news, but only once.
            for (var i = 0; i < 3; i++) doubts.Fail("A Sealed DO cannot be modified", "");
            Assert.Equal(before + 1, Log.Lines.Count(l => l.Source == "WPF"));
        }
        finally
        {
            Trace.Listeners.Clear();
            Trace.Listeners.AddRange(listeners);
        }
    }
}
