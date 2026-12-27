using System.Buffers;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace SixSeven.Tui;

/// <summary>
/// Linux and macOS, by way of libc. System.Console is kept out of it: it changes the modes of the
/// terminal on its own, and reads whole lines.
/// </summary>
internal sealed unsafe partial class UnixBackend : TerminalBackend
{
    private const int StdIn = 0, StdOut = 1;

    // A byte in it ends a wait for input.
    private readonly AnonymousPipeServerStream _wake = new(PipeDirection.Out, HandleInheritability.None);

    private readonly byte[] _original = new byte[Termios.BufferSize];
    private Termios? _layout; // of the modes in _original
    private string? _sttyState; // the modes, where there is no _layout

    public override string? WhyNotInteractive()
    {
        if (isatty(StdIn) == 0)
            return "The standard input is not a terminal.";
        if (isatty(StdOut) == 0)
            return "The standard output is not a terminal.";
        return Environment.GetEnvironmentVariable("TERM") == "dumb" ? "The terminal does not support escape sequences (TERM=dumb)." : null;
    }

    public override (int Cols, int Rows) GetSize()
    {
        ushort* size = stackalloc ushort[4]; // struct winsize: rows, columns, and both in pixels
        foreach (int fd in new[] { StdOut, StdIn })
        {
            if (WindowSize(fd, size) == 0 && size[0] > 0 && size[1] > 0)
                return (size[1], size[0]);
        }
        return Stty("size")?.Split(' ') is [var rows, var cols] && int.TryParse(rows, out int r) && int.TryParse(cols, out int c) && r > 0 && c > 0
            ? (c, r)
            : DefaultSize;
    }

    private static int WindowSize(int fd, ushort* size)
    {
        bool linux = OperatingSystem.IsLinux();
        nuint request = linux ? 0x5413u : 0x40087468u; // TIOCGWINSZ
        // ioctl takes a variable number of arguments. On Apple's arm64 these are passed on the
        // stack and not in registers: six that mean nothing take the registers that are left.
        return !linux && RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? ioctl_stack(fd, request, 0, 0, 0, 0, 0, 0, size)
            : ioctl(fd, request, size);
    }

    public override void EnterRawMode()
    {
        if (Termios.Current is { } layout)
        {
            fixed (byte* original = _original)
            {
                // After a signal to continue the modes may not be those of the beginning any more.
                if (_layout is null && tcgetattr(StdIn, original) != 0)
                    throw new InvalidOperationException(WhyNotInteractive() ?? $"tcgetattr failed: {Marshal.GetLastPInvokeErrorMessage()}");
            }
            _layout = layout;
            Span<byte> raw = stackalloc byte[Termios.BufferSize];
            _original.CopyTo(raw);
            layout.MakeRaw(raw);
            fixed (byte* p = raw)
            {
                if (SetAttributes(SetNow, p) != 0)
                    throw new InvalidOperationException($"tcsetattr failed: {Marshal.GetLastPInvokeErrorMessage()}");
            }
            return;
        }
        _sttyState ??= Stty("-g") ?? throw new InvalidOperationException(WhyNotInteractive() ?? "The modes of the terminal cannot be read (stty).");
        Stty("raw", "-echo");
    }

    public override void RestoreMode()
    {
        if (_layout is not null)
        {
            fixed (byte* original = _original)
                _ = SetAttributes(SetAfterFlush, original);
            _layout = null;
        }
        else if (_sttyState is { } state)
        {
            Stty(state);
            _sttyState = null;
        }
    }

    private static int SetAttributes(int when, byte* termios)
    {
        int result;
        do
            result = tcsetattr(StdIn, when, termios);
        while (result != 0 && Marshal.GetLastPInvokeError() == Interrupted);
        return result;
    }

    /// <summary>Runs stty on this terminal, and returns what it says, or null if it fails.</summary>
    private static string? Stty(params string[] arguments)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("stty", arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            string said = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 ? said.Trim() : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null; // there is no stty
        }
    }

    public override ReadResult Read(Span<byte> buffer, int timeoutMs, out int count)
    {
        count = 0;
        var started = Stopwatch.StartNew();
        int wakeFd = (int)_wake.ClientSafePipeHandle.DangerousGetHandle();
        // select is used as poll does not know terminals on macOS. It takes descriptors below 1024.
        bool canWake = wakeFd < 8 * FdSetSize;
        byte* set = stackalloc byte[FdSetSize];
        long* time = stackalloc long[2]; // struct timeval: seconds and microseconds
        while (true)
        {
            new Span<byte>(set, FdSetSize).Clear();
            set[StdIn / 8] |= 1 << (StdIn % 8);
            if (canWake)
                set[wakeFd / 8] |= (byte)(1 << (wakeFd % 8));

            long left = timeoutMs < 0 ? -1 : Math.Max(0, timeoutMs - started.ElapsedMilliseconds);
            time[0] = left / 1000;
            time[1] = left % 1000 * 1000;
            int ready = select(canWake ? wakeFd + 1 : StdIn + 1, set, null, null, left < 0 ? null : time);
            if (ready < 0)
            {
                if (Marshal.GetLastPInvokeError() == Interrupted)
                    continue;
                return ReadResult.Closed;
            }
            if (ready == 0)
                return ReadResult.Timeout;
            if (canWake && (set[wakeFd / 8] & 1 << (wakeFd % 8)) != 0)
            {
                byte signal;
                _ = read(wakeFd, &signal, 1);
                return ReadResult.Woken;
            }
            fixed (byte* p = buffer)
            {
                nint n = read(StdIn, p, (nuint)buffer.Length);
                if (n > 0)
                {
                    count = (int)n;
                    return ReadResult.Data;
                }
                if (n < 0 && Marshal.GetLastPInvokeError() is Interrupted or AgainLinux or AgainMacOS)
                    continue;
                return ReadResult.Closed;
            }
        }
    }

    public override void Wake()
    {
        try
        {
            _wake.WriteByte(0);
        }
        catch (ObjectDisposedException)
        {
            // A signal came while the terminal was given back.
        }
    }

    public override void Write(ReadOnlySpan<char> text)
    {
        byte[] bytes = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(text.Length));
        try
        {
            int length = Encoding.UTF8.GetBytes(text, bytes);
            fixed (byte* p = bytes)
            {
                for (int at = 0; at < length;)
                {
                    nint n = write(StdOut, p + at, (nuint)(length - at));
                    if (n >= 0)
                    {
                        at += (int)n;
                        continue;
                    }
                    int error = Marshal.GetLastPInvokeError();
                    if (error is AgainLinux or AgainMacOS)
                        Thread.Sleep(1); // another program has made the terminal one that does not wait
                    else if (error != Interrupted)
                        throw new IOException(Marshal.GetPInvokeErrorMessage(error), error);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bytes);
        }
    }

    public override void Dispose()
    {
        _wake.ClientSafePipeHandle.Dispose();
        _wake.Dispose();
    }

    // --- libc ---

    private const int FdSetSize = 128; // bytes of an fd_set
    private const int SetNow = 0, SetAfterFlush = 2; // TCSANOW, TCSAFLUSH
    private const int Interrupted = 4, AgainLinux = 11, AgainMacOS = 35; // EINTR, EAGAIN

    [LibraryImport("libc")]
    private static partial int isatty(int fd);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int tcgetattr(int fd, byte* termios);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int tcsetattr(int fd, int when, byte* termios);

    [LibraryImport("libc")]
    private static partial int ioctl(int fd, nuint request, void* argument);

    [LibraryImport("libc", EntryPoint = "ioctl")]
    private static partial int ioctl_stack(int fd, nuint request, nint x2, nint x3, nint x4, nint x5, nint x6, nint x7, void* argument);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int select(int count, byte* read, byte* write, byte* error, long* timeout);

    [LibraryImport("libc", SetLastError = true)]
    private static partial nint read(int fd, byte* buffer, nuint count);

    [LibraryImport("libc", SetLastError = true)]
    private static partial nint write(int fd, byte* buffer, nuint count);
}
