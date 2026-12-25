using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SixSeven.Core.Sessions;

namespace SixSeven.Host;

// The server runs outside the desktop shell. A native window receives notification area events
// without starting WPF, loading a project, or taking a seat in the session.
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class SessionTray : IDisposable
{
    private const uint TrayEvent = 0x8001, LeftUp = 0x202, RightUp = 0x205, Close = 0x10;
    private const uint Add = 0, Delete = 2, Stop = 1;
    private readonly SessionServer _server;
    private readonly Thread _thread;
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile nint _window;
    private volatile bool _closing;
    private uint _restart;
    private IconData _icon;

    internal Task<bool> Ready => _ready.Task;

    internal static string FormatTip(string sessionName)
    {
        var full = "SixSeven: " + sessionName;
        return full.Length <= 63 ? full : full[..62] + "…";
    }

    internal SessionTray(SessionServer server)
    {
        _server = server;
        _thread = new Thread(Run) { IsBackground = true, Name = "Session tray" };
        _thread.Start();
    }

    private void Run()
    {
        var callback = new WindowProc(Message);
        var instance = GetModuleHandleW(0);
        const string name = "SixSeven.SessionTray";
        bool registered = false;
        try
        {
            fixed (char* className = name)
            {
                var cls = new WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(callback), Instance = instance, Name = className };
                registered = RegisterClassW(in cls) != 0;
            }
            if (!registered) return;
            _window = CreateWindowExW(0, name, null, 0, 0, 0, 0, 0, 0, 0, instance, 0);
            if (_window == 0) return;
            _restart = RegisterWindowMessageW("TaskbarCreated");
            _icon = new IconData
            {
                Size = (uint)sizeof(IconData), Window = _window, Id = 1, Flags = 1 | 2 | 4,
                Callback = TrayEvent, Icon = MakeIcon(instance)
            };
            if (_icon.Icon == 0) return;
            fixed (char* tip = _icon.Tip)
                FormatTip(_server.Name).AsSpan().CopyTo(new Span<char>(tip, 63));
            _ready.TrySetResult(Shell_NotifyIconW(Add, in _icon) != 0);
            while (!_closing && GetMessageW(out var message, 0, 0, 0) > 0) DispatchMessageW(in message);
        }
        finally
        {
            _ready.TrySetResult(false);
            if (_icon.Icon != 0)
            {
                Shell_NotifyIconW(Delete, in _icon);
                DestroyIcon(_icon.Icon);
            }
            if (_window != 0) DestroyWindow(_window);
            _window = 0;
            if (registered) UnregisterClassW(name, instance);
            GC.KeepAlive(callback);
        }
    }

    private nint Message(nint window, uint message, nuint w, nint l)
    {
        if (message == TrayEvent && (l == LeftUp || l == RightUp)) Menu(window);
        else if (message == _restart && _restart != 0 && _icon.Icon != 0) Shell_NotifyIconW(Add, in _icon);
        else if (message == Close) _closing = true;
        else return DefWindowProcW(window, message, w, l);
        return 0;
    }

    private void Menu(nint window)
    {
        if (GetCursorPos(out var point) == 0) return;
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            const uint disabled = 1, separator = 0x800, returnCommand = 0x100, rightButton = 2;
            AppendMenuW(menu, disabled, 0, "Session: " + _server.Name);
            AppendMenuW(menu, separator, 0, null);
            bool idle = _server.CanSuspend;
            if (!idle) AppendMenuW(menu, disabled, 0, "Detach all clients to stop the server");
            AppendMenuW(menu, idle ? 0 : disabled, Stop, "Stop server and keep session");
            SetForegroundWindow(window);
            var choice = TrackPopupMenu(menu, returnCommand | rightButton, point.X, point.Y, 0, window, 0);
            PostMessageW(window, 0, 0, 0);
            if (choice == Stop) _server.TrySuspend();
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        _closing = true;
        var window = _window;
        if (window != 0)
        {
            PostMessageW(window, 0x1F, 0, 0); // WM_CANCELMODE dismisses an open menu.
            PostMessageW(window, Close, 0, 0);
        }
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private static nint MakeIcon(nint instance)
    {
        // White topology on an orange background, like the WorkBench title bar.
        const int size = 32;
        var pixels = stackalloc uint[size * size];
        var mask = stackalloc byte[size * size / 8];
        new Span<byte>(mask, size * size / 8).Clear();
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                bool branch = x is >= 7 and <= 24 && y is >= 14 and <= 16;
                bool stem = (x is >= 6 and <= 8 or >= 23 and <= 25) && y is >= 9 and <= 15 ||
                    x is >= 14 and <= 17 && y is >= 16 and <= 23;
                bool nodes = (x is >= 3 and <= 11 or >= 20 and <= 28) && y is >= 4 and <= 11 ||
                    x is >= 11 and <= 20 && y is >= 20 and <= 28;
                pixels[y * size + x] = branch || stem || nodes ? 0xFFFFFFFF : 0xFFCA4C06;
            }
        return CreateIcon(instance, size, size, 1, 32, mask, (byte*)pixels);
    }

    private delegate nint WindowProc(nint window, uint message, nuint w, nint l);
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, Menu;
        public char* Name;
    }

    // Version 1 of NOTIFYICONDATAW includes a 64-character tooltip.
    [StructLayout(LayoutKind.Sequential)]
    private struct IconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        public fixed char Tip[64];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Msg { public nint Window; public uint Id; public nuint WParam; public nint LParam; public uint Time; public Point Point; public uint Private; }

    [LibraryImport("kernel32")] private static partial nint GetModuleHandleW(nint name);
    [LibraryImport("user32")] private static partial ushort RegisterClassW(in WindowClass cls);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)] private static partial int UnregisterClassW(string name, nint instance);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateWindowExW(uint exStyle, string cls, string? title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [LibraryImport("user32")] private static partial int DestroyWindow(nint window);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)] private static partial uint RegisterWindowMessageW(string message);
    [LibraryImport("user32")] private static partial int GetMessageW(out Msg message, nint window, uint min, uint max);
    [LibraryImport("user32")] private static partial nint DispatchMessageW(in Msg message);
    [LibraryImport("user32")] private static partial nint DefWindowProcW(nint window, uint message, nuint w, nint l);
    [LibraryImport("user32")] private static partial int PostMessageW(nint window, uint message, nuint w, nint l);
    [LibraryImport("user32")] private static partial int SetForegroundWindow(nint window);
    [LibraryImport("user32")] private static partial int GetCursorPos(out Point point);
    [LibraryImport("user32")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32")] private static partial int DestroyMenu(nint menu);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)] private static partial int AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [LibraryImport("user32")] private static partial uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint rect);
    [LibraryImport("user32")] private static partial nint CreateIcon(nint instance, int width, int height, byte planes, byte bits, byte* mask, byte* pixels);
    [LibraryImport("user32")] private static partial int DestroyIcon(nint icon);
    [LibraryImport("shell32")] private static partial int Shell_NotifyIconW(uint action, in IconData icon);
}
