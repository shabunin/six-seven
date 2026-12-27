using System.Runtime.InteropServices;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

/// <summary>The process of a session. It has no window, and stays when the one that has started it goes.</summary>
public static partial class SessionProcess
{
    public static string StateOf(SessionInfo s) => string.Join(", ", new[]
    {
        s.IsRunning ? "running" : "stopped", s.IsBackground ? "in the background" : null, s.IsChanged ? "not saved" : null,
        (s.Waiting, s.IsBackground) switch { (0, _) => null, (1, true) => "1 proposal pending", (var n, true) => $"{n} proposals pending", (1, _) => "1 draft", var (n, _) => $"{n} drafts" },
    }.OfType<string>());

    /// <summary>Is the process of a session until it ends.</summary>
    public static int Serve(string folder, string name)
    {
        // The terminal that it was started from may close, and that is nothing to it.
        if (!OperatingSystem.IsWindows())
        {
            _ = setsid();
            DetachStdio();
        }
        using var hangup = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGHUP, c => c.Cancel = true);
        var store = new SessionStore(folder);
        using var server = Make(store, name);
        if (server == null) return 0;
        LeaveWord(store);
        // A draft is seen in its session.
        using var tray = OperatingSystem.IsWindows() && Environment.UserInteractive && SessionStore.SessionOf(name) == null ? new SessionTray(server) : null;
        using var stop = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; server.Dispose(); });
        // Nobody has brought a project: whoever has started it is gone.
        if (!server.End.Wait(TimeSpan.FromMinutes(1)) && !server.HasProject) return 1;
        server.End.Wait();
        return 0;
    }

    /// <summary>Tells whoever comes over ssh where the program is. The one that was started last counts, for an older one may be gone.</summary>
    public static void LeaveWord(SessionStore store)
    {
        // Here everything goes on without that.
        try { SessionRelay.LeaveWord(store); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Passes on what the sessions here and somebody on another computer say to each other. Whoever comes over ssh starts it.</summary>
    public static int Relay(string folder)
    {
        var store = new SessionStore(folder);
        store.Starter = name => SessionStarter.Start(store, name);
        using var from = Console.OpenStandardInput();
        using var to = Console.OpenStandardOutput();
        // Whoever has come may be gone at any moment.
        try { SessionRelay.Run(store, from, to); } catch (IOException) { }
        // What has started it would try something else after an error, and nobody is there any more to hear of it.
        return 0;
    }

    /// <returns>Null when it cannot run, or runs already: two who have lost it may both start it again.</returns>
    private static SessionServer? Make(SessionStore store, string name)
    {
        try { return new(store, name, Environment.Exit); }
        catch (IOException) when (store.IsRunning(name)) { return null; }
        // Whoever has started this waits, and has to hear why nothing comes of it.
        catch (Exception e) { store.Report(name, e); return null; }
    }

    private static void DetachStdio()
    {
        var devNull = open("/dev/null", 2); // O_RDWR
        if (devNull < 0) return;
        _ = dup2(devNull, 0);
        _ = dup2(devNull, 1);
        _ = dup2(devNull, 2);
        if (devNull > 2) _ = close(devNull);
    }

    [LibraryImport("libc")]
    private static partial int setsid();

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int open(string path, int flags);

    [LibraryImport("libc")]
    private static partial int dup2(int from, int to);

    [LibraryImport("libc")]
    private static partial int close(int fd);
}
