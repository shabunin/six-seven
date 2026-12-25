using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SixSeven.Tui;

[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WindowsBackend : TerminalBackend
{
    private readonly nint _in = GetStdHandle(StdInputHandle);
    private readonly nint _out = GetStdHandle(StdOutputHandle);
    private readonly AutoResetEvent _wake = new(false);
    private uint _originalIn, _originalOut;
    private bool _raw;

    // The events of the console are read rather than its text: among them are the changes of its
    // size, and in its text Ctrl+Z is the end.
    private readonly InputRecord[] _events = new InputRecord[512];
    private readonly ArrayBufferWriter<byte> _typed = new();
    private int _typedRead;
    private char _highSurrogate;
    private bool _resized;
    private (int, int) _size;

    public override string? WhyNotInteractive()
    {
        if (!GetConsoleMode(_in, out _))
            return IsMsysPipe()
                ? "this window is not a console of Windows, and keeps the keys to itself: start the program with winpty, or in Windows Terminal"
                : "the input does not come from a console";
        return GetConsoleMode(_out, out _) ? null : "the output does not go to a console";
    }

    /// <summary>The window of Git Bash may be one that gives a program whole lines, by way of a pipe, and no keys.</summary>
    private bool IsMsysPipe()
    {
        const int FileTypePipe = 3, FileNameInfo = 2;
        if (GetFileType(_in) != FileTypePipe)
            return false;
        byte* info = stackalloc byte[4 + 2 * 260];
        if (!GetFileInformationByHandleEx(_in, FileNameInfo, info, 4 + 2 * 260))
            return false;
        var name = new ReadOnlySpan<char>(info + 4, Math.Min(*(int*)info / 2, 260));
        return name.Contains("-pty", StringComparison.Ordinal) && (name.StartsWith(@"\msys-") || name.StartsWith(@"\cygwin-"));
    }

    public override (int Cols, int Rows) GetSize()
    {
        if (GetConsoleScreenBufferInfo(_out, out var info))
        {
            int cols = info.Right - info.Left + 1, rows = info.Bottom - info.Top + 1;
            if (cols > 0 && rows > 0)
                return (cols, rows);
        }
        return DefaultSize;
    }

    public override void EnterRawMode()
    {
        if (!GetConsoleMode(_in, out _originalIn) || !GetConsoleMode(_out, out _originalOut))
            throw new InvalidOperationException(WhyNotInteractive() ?? "no console");
        _raw = true;
        _size = GetSize();

        // Quick edit would have the mouse mark text of the window rather than tell us of it.
        uint mode = _originalIn & ~(EnableEchoInput | EnableLineInput | EnableProcessedInput | EnableQuickEdit)
            | EnableVirtualTerminalInput | EnableWindowInput | EnableExtendedFlags;
        uint output = _originalOut | EnableProcessedOutput | EnableVirtualTerminalProcessing;
        if (!SetConsoleMode(_in, mode)
            || !SetConsoleMode(_out, output | DisableNewlineAutoReturn) && !SetConsoleMode(_out, output))
        {
            RestoreMode();
            throw new PlatformNotSupportedException("this console does not know escape sequences: Windows 10 of 2016 or a later one is needed");
        }
    }

    public override void RestoreMode()
    {
        if (!_raw)
            return;
        _raw = false;
        FlushConsoleInputBuffer(_in);
        SetConsoleMode(_in, _originalIn | EnableExtendedFlags);
        SetConsoleMode(_out, _originalOut);
    }

    public override ReadResult Read(Span<byte> buffer, int timeoutMs, out int count)
    {
        count = 0;
        var started = Stopwatch.StartNew();
        nint* handles = stackalloc nint[] { _in, _wake.SafeWaitHandle.DangerousGetHandle() };
        while (true)
        {
            if (_typedRead < _typed.WrittenCount)
            {
                var rest = _typed.WrittenSpan[_typedRead..];
                count = Math.Min(rest.Length, buffer.Length);
                rest[..count].CopyTo(buffer);
                _typedRead += count;
                return ReadResult.Data;
            }
            _typed.ResetWrittenCount();
            _typedRead = 0;
            if (_resized)
            {
                _resized = false;
                return ReadResult.Resized;
            }

            // Not every console tells of its size: it is looked at every second.
            long left = timeoutMs < 0 ? long.MaxValue : timeoutMs - started.ElapsedMilliseconds;
            uint wait = (uint)Math.Clamp(left, 0, 1000);
            switch (WaitForMultipleObjects(2, handles, false, wait))
            {
                case 0:
                    if (!ReadEvents())
                        return ReadResult.Closed;
                    break;
                case 1:
                    return ReadResult.Woken;
                case WaitTimeout:
                    if (GetSize() is var size && size != _size)
                    {
                        _size = size;
                        return ReadResult.Resized;
                    }
                    if (left <= wait)
                        return ReadResult.Timeout;
                    break;
                default:
                    return ReadResult.Closed;
            }
        }
    }

    private bool ReadEvents()
    {
        const ushort KeyEventType = 1, BufferSizeEventType = 4;
        uint n;
        fixed (InputRecord* events = _events)
        {
            if (!ReadConsoleInputW(_in, events, (uint)_events.Length, out n))
                return false;
        }
        foreach (ref readonly var e in _events.AsSpan(0, (int)n))
        {
            if (e.EventType == KeyEventType)
                AddKey(e);
            else if (e.EventType == BufferSizeEventType)
                _resized = true;
        }
        return true;
    }

    /// <summary>
    /// Adds what a key has typed. A key that stands for no character comes as an escape sequence,
    /// each character of which is an event with no key.
    /// </summary>
    private void AddKey(in InputRecord e)
    {
        const ushort AltKey = 0x12;
        bool typed = e.KeyDown != 0 && (e.Char != 0 || WindowsKeys.TypeZero(e.VirtualKey, e.ControlKeys))
            || e.KeyDown == 0 && e.VirtualKey == AltKey && e.Char != 0; // Alt is let go after the number of a character
        if (!typed)
            return;
        char c = (char)e.Char;
        if (char.IsHighSurrogate(c))
        {
            _highSurrogate = c;
            return;
        }
        if (!Rune.TryCreate(_highSurrogate, c, out var rune) && !Rune.TryCreate(c, out rune))
            rune = Rune.ReplacementChar;
        _highSurrogate = '\0';
        for (int i = Math.Max((ushort)1, e.Repeat); i > 0; i--)
            _typed.Advance(rune.EncodeToUtf8(_typed.GetSpan(4)));
    }

    public override void Wake() => _wake.Set();

    public override void Write(ReadOnlySpan<char> text)
    {
        // Older consoles take no more than 64 KiB at once.
        const int MaxWrite = 16 * 1024;
        while (!text.IsEmpty)
        {
            int n = Math.Min(text.Length, MaxWrite);
            if (n < text.Length && char.IsHighSurrogate(text[n - 1]))
                n--;
            fixed (char* p = text)
            {
                if (!WriteConsoleW(_out, p, (uint)n, out uint written, 0) || written == 0)
                    throw new IOException("the console does not take output", Marshal.GetLastPInvokeError());
                text = text[(int)written..];
            }
        }
    }

    public override void Dispose() => _wake.Dispose();

    // --- kernel32 ---

    private const int StdInputHandle = -10, StdOutputHandle = -11;
    private const uint WaitTimeout = 0x102;

    private const uint EnableProcessedInput = 0x0001;
    private const uint EnableLineInput = 0x0002;
    private const uint EnableEchoInput = 0x0004;
    private const uint EnableWindowInput = 0x0008;
    private const uint EnableQuickEdit = 0x0040;
    private const uint EnableExtendedFlags = 0x0080;
    private const uint EnableVirtualTerminalInput = 0x0200;

    private const uint EnableProcessedOutput = 0x0001;
    private const uint EnableVirtualTerminalProcessing = 0x0004;
    private const uint DisableNewlineAutoReturn = 0x0008;

    /// <summary>An event of the console. What it holds besides its type is that of a key, which is the longest.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct InputRecord
    {
        public ushort EventType;
        private readonly ushort _padding;
        public int KeyDown;
        public ushort Repeat;
        public ushort VirtualKey;
        public ushort ScanCode;
        public ushort Char;
        public uint ControlKeys;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenBufferInfo
    {
        public short SizeX, SizeY, CursorX, CursorY;
        public ushort Attributes;
        public short Left, Top, Right, Bottom;
        public short MaxX, MaxY;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int which);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint handle, uint mode);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleScreenBufferInfo(nint handle, out ScreenBufferInfo info);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadConsoleInputW(nint handle, InputRecord* events, uint length, out uint read);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlushConsoleInputBuffer(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteConsoleW(nint handle, char* text, uint length, out uint written, nint reserved);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForMultipleObjects(uint count, nint* handles, [MarshalAs(UnmanagedType.Bool)] bool all, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    private static partial int GetFileType(nint handle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(nint handle, int kind, void* info, uint size);
}

internal static class WindowsKeys
{
    /// <summary>
    /// Whether an event of the console without a character types a zero, as Ctrl+Space does. There is no key with it, or the one
    /// that would type a zero on the keyboard: that is 2 on most of them, and 0xFF where none does. All other keys without a
    /// character, such as Ctrl by itself, type nothing.
    /// </summary>
    internal static bool TypeZero(ushort key, uint held)
    {
        const uint AnyCtrl = 0x4 | 0x8;
        return key == 0 || (held & AnyCtrl) != 0 && key is ' ' or '2' or 0xFF;
    }
}
