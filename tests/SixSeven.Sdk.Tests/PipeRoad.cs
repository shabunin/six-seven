using System.IO.Pipes;
using SixSeven.Core.Sessions;

namespace SixSeven.Sdk.Tests;

/// <summary>
/// The way to the sessions of another folder, as if that was another computer. What is said goes through the same program as over
/// ssh, but in two pipes and without ssh.
/// </summary>
internal sealed class PipeRoad(SessionStore there)
{
    /// <summary>The only computer that there is.</summary>
    public const string There = "there";

    /// <summary>Why it cannot be reached. Null when it can.</summary>
    public string? Trouble { get; set; }
    /// <summary>Whoever calls waits as long as this is not set.</summary>
    public ManualResetEventSlim IsNear { get; } = new(true);
    /// <summary>How often it was called.</summary>
    public int Calls => _calls;
    private int _calls;

    public Line Call(string computer, CancellationToken cancel)
    {
        Interlocked.Increment(ref _calls);
        IsNear.Wait(cancel);
        if (Trouble != null) throw new IOException(Trouble);
        if (computer != There) throw new IOException($"{computer} cannot be reached.");
        var (to, from) = (new AnonymousPipeServerStream(PipeDirection.Out), new AnonymousPipeServerStream(PipeDirection.In));
        var (its, answers) = (new AnonymousPipeClientStream(PipeDirection.In, to.ClientSafePipeHandle), new AnonymousPipeClientStream(PipeDirection.Out, from.ClientSafePipeHandle));
        new Thread(() =>
        {
            using (its)
            using (answers)
            {
                // A shell may have something to say before the program begins.
                answers.Write("Welcome to there!\nYou have mail. "u8);
                try { SessionRelay.Run(there, its, answers); } catch (IOException) { }
            }
        }) { IsBackground = true, Name = "The program there" }.Start();
        if (OtherComputer.Greeting(from) != SessionRelay.Version) throw new InvalidOperationException("The program there says something else.");
        return new(from, to, to.Dispose, to.Dispose);
    }
}
