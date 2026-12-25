using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SixSeven.Core.Sessions;

/// <summary>Starts the process of a session. It has no window, and stays when the one that has started it goes.</summary>
public static partial class SessionStarter
{
    /// <summary>The option of the program that makes it the process of a session.</summary>
    public const string Option = "--serve";
    /// <summary>The program with the windows. Others that can work in a session lie beside it.</summary>
    private const string Own = "SixSeven";

    /// <summary>Where the program is. The tests have it somewhere else.</summary>
    internal static string Folder { get; set; } = AppContext.BaseDirectory;

    /// <summary>Starts the process of a session, unless it runs, and waits until it can be reached.</summary>
    public static void Start(SessionStore store, string name)
    {
        if (!SessionStore.CanBe(name)) throw new IOException($"{name} cannot be the name of a session: letters, digits, '-', '_' and '.' can.");
        if (store.IsRunning(name)) return;
        var (program, first) = Program;
        string[] arguments = [.. first, Option, name, "--in", store.Folder];
        if (store.Reported(name) != null) store.ForgetReport(name);
        if (OperatingSystem.IsWindows()) StartOnWindows(program, arguments); else StartOnUnix(program, arguments);
        for (var time = Stopwatch.StartNew(); !store.IsRunning(name); Thread.Sleep(30))
        {
            if (store.Reported(name) is { } why) throw new IOException($"The session {name} does not start: {why}");
            if (time.Elapsed > TimeSpan.FromSeconds(20)) throw new IOException($"The session {name} does not start.");
        }
    }

    /// <summary>When the program was put on the disk that lies there now.</summary>
    internal static DateTime Renewed()
    {
        try { return Directory.EnumerateFiles(Folder, Own + "*.dll").Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max(); }
        // It may lie somewhere else by now.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; }
    }

    /// <summary>The program with the windows, and what its command line has to begin with.</summary>
    /// <exception cref="IOException">It is not where it should be.</exception>
    internal static (string File, string[] First) Program
    {
        get
        {
            var program = Environment.ProcessPath ?? throw new IOException("It is not known where the program is.");
            var kind = OperatingSystem.IsWindows() ? ".exe" : "";
            var file = Path.GetFileName(program);
            if (Is("dotnet")) return (program, [Beside(".dll")]);
            // It is the program for scripts and agents, or something that has the program in it, as the tools for looking at it do.
            return (Is(Own) ? program : Beside(kind), []);

            bool Is(string other) => string.Equals(file, other + kind, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            static string Beside(string kind) => Path.Combine(Folder, Own + kind) is var path && File.Exists(path) ? path
                : throw new IOException($"The program that keeps the session, {Own}{kind}, is not in {Folder}");
        }
    }

    private static void StartOnUnix(string program, string[] arguments)
    {
        var how = new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = "/" };
        using var p = Process.Start(how) ?? throw new IOException("The process of the session does not start.");
        p.StandardInput.Close();
        p.StandardOutput.Close();
        p.StandardError.Close();
    }

    // ------------------------------------------------------------ Windows

    // Process.Start would give it the output of this process too, and whoever reads that would wait for the end of the session.
    private static void StartOnWindows(string program, string[] arguments)
    {
        static string Quoted(string s) => s.Contains(' ') || s.Length == 0 ? $"\"{s.TrimEnd('\\')}\"" : s;
        const uint Detached = 0x8, NewGroup = 0x200, LeaveJob = 0x01000000;
        var line = string.Join(' ', arguments.Prepend(program).Select(Quoted));
        var about = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        // A terminal or an ssh server may end all that was started in it. Not all of them let one leave.
        if (!CreateProcessW(program, (line + '\0').ToCharArray(), 0, 0, false, Detached | NewGroup | LeaveJob, 0, null, about, out var made)
            && !CreateProcessW(program, (line + '\0').ToCharArray(), 0, 0, false, Detached | NewGroup, 0, null, about, out made))
            throw new IOException($"The process of the session does not start: {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
        CloseHandle(made.Process);
        CloseHandle(made.Thread);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, More;
        public nint MoreData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Made { public nint Process, Thread; public int ProcessId, ThreadId; }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessW(string program, [In, Out] char[] line, nint process, nint thread, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint how, nint environment, string? folder, in StartupInfo about, out Made made);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
