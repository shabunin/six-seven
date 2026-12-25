using System.Reflection;
using System.Runtime.InteropServices;

namespace Portable.Windows;

/// <summary>
/// The functions of Windows that do something where there is no Windows, as C has them. Their names are those of Windows; the ones with
/// text have a second name with W, and some a third with A, for outside Windows .NET looks for exactly the name it was told.
/// </summary>
internal static unsafe class Functions
{
    private static readonly Dictionary<string, Type> Libraries = new(StringComparer.OrdinalIgnoreCase) { ["user32"] = typeof(User), ["kernel32"] = typeof(Kernel), ["gdi32"] = typeof(Gdi), ["dwmapi"] = typeof(Dwm), ["imm32"] = typeof(Imm) };

    internal static (Type User, Type Gdi)? Drawing { get; set; }

    /// <summary>Names and where the code is.</summary>
    public static IReadOnlyDictionary<string, nint> Of(string library)
    {
        var all = new Dictionary<string, nint>(StringComparer.Ordinal);
        if (!Libraries.TryGetValue(library, out var t)) return all;
        foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var code = m.MethodHandle.GetFunctionPointer();
            all[m.Name] = code;
            if (m.GetCustomAttribute<AlsoAttribute>() is { } also) foreach (var n in also.Names) all[n] = code;
        }
        if (Drawing is { } api && (t == typeof(User) || t == typeof(Gdi)))
        {
            var extra = t == typeof(User) ? api.User : api.Gdi;
            foreach (var m in extra.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
                if (m.IsDefined(typeof(UnmanagedCallersOnlyAttribute))) all[m.Name] = m.MethodHandle.GetFunctionPointer();
        }
        return all;
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class AlsoAttribute(params string[] names) : Attribute { public string[] Names => names; }

    [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X, Y; }

    private static nint H(Window? w) => w?.Handle ?? 0;
    private static int Put(Box* to, Box box) { if (to == null) return 0; *to = box; return 1; }

    /// <summary>Ways to type that need more than keys. The system outside takes care of them, so there is none of Windows here.</summary>
    private static class Imm
    {
        [UnmanagedCallersOnly] public static nint ImmGetContext(nint h) => 0;
        [UnmanagedCallersOnly] public static int ImmReleaseContext(nint h, nint context) => 1;
        [UnmanagedCallersOnly] public static nint ImmAssociateContext(nint h, nint context) => 0;
        [UnmanagedCallersOnly] public static nint ImmGetDefaultIMEWnd(nint h) => 0;
        [UnmanagedCallersOnly] public static int ImmNotifyIME(nint context, uint action, uint index, uint value) => 0;
        [UnmanagedCallersOnly] public static int ImmSetCompositionWindow(nint context, nint place) => 0;
        [UnmanagedCallersOnly, Also("ImmGetCompositionFontW", "ImmGetCompositionFontA")] public static int ImmGetCompositionFont(nint context, nint font) => 0;
        [UnmanagedCallersOnly, Also("ImmSetCompositionFontW", "ImmSetCompositionFontA")] public static int ImmSetCompositionFont(nint context, nint font) => 0;
    }

    private static class User
    {
        [UnmanagedCallersOnly, Also("DestroyCursor")] public static int DestroyIcon(nint h) { Handles.Release(h); return 1; }

        // Text fields that draw their caret themselves tell Windows where it is, for programs that read the screen aloud.
        [UnmanagedCallersOnly] public static int CreateCaret(nint h, nint picture, int width, int height) => 1;
        [UnmanagedCallersOnly] public static int DestroyCaret() => 1;
        [UnmanagedCallersOnly] public static int SetCaretPos(int x, int y) => 1;
        [UnmanagedCallersOnly] public static int ShowCaret(nint h) => 1;
        [UnmanagedCallersOnly] public static int HideCaret(nint h) => 1;
        [UnmanagedCallersOnly] public static uint GetCaretBlinkTime() => Metrics.CaretBlinkTime;

        // What is kept with a window under a number.
        private const int Parent = -8, Style = -16, ExStyle = -20, Data = -21;

        private static nint Get(nint h, int what) => Window.Find(h) is not { } w ? 0 : what switch
        {
            Parent => H(w.IsChild ? w.Parent : w.Owner),
            Style => w.Style,
            ExStyle => w.ExStyle,
            Data => w.UserData,
            _ => 0,
        };
        private static nint Set(nint h, int what, nint to)
        {
            if (Window.Find(h) is not { } w) return 0;
            var old = Get(h, what);
            switch (what)
            {
                case Style: w.Style = (int)to; w.StyleChanged(); break;
                case ExStyle: w.ExStyle = (int)to; w.StyleChanged(); break;
                case Data: w.UserData = to; break;
            }
            return old;
        }
        [UnmanagedCallersOnly, Also("GetWindowLongW", "GetWindowLongA")] public static int GetWindowLong(nint h, int what) => (int)Get(h, what);
        [UnmanagedCallersOnly, Also("SetWindowLongW", "SetWindowLongA")] public static int SetWindowLong(nint h, int what, int to) => (int)Set(h, what, to);
        [UnmanagedCallersOnly, Also("GetWindowLongPtrW", "GetWindowLongPtrA")] public static nint GetWindowLongPtr(nint h, int what) => Get(h, what);
        [UnmanagedCallersOnly, Also("SetWindowLongPtrW", "SetWindowLongPtrA")] public static nint SetWindowLongPtr(nint h, int what, nint to) => Set(h, what, to);

        [UnmanagedCallersOnly, Also("SendMessageW", "SendMessageA")] public static nint SendMessage(nint h, int m, nint w, nint l) => Window.Find(h)?.Send(m, w, l) ?? 0;
        [UnmanagedCallersOnly, Also("PostMessageW", "PostMessageA")] public static int PostMessage(nint h, int m, nint w, nint l) { if (Window.Find(h) is not { } to) return 0; to.Post(m, w, l); return 1; }

        [UnmanagedCallersOnly] public static int GetWindowRect(nint h, Box* to) => Window.Find(h) is { } w ? Put(to, w.OnScreen) : 0;
        [UnmanagedCallersOnly] public static int GetClientRect(nint h, Box* to) => Window.Find(h) is { } w ? Put(to, w.Client) : 0;
        [UnmanagedCallersOnly] public static int ClientToScreen(nint h, Point* p) => Shift(h, p, 1);
        [UnmanagedCallersOnly] public static int ScreenToClient(nint h, Point* p) => Shift(h, p, -1);
        private static int Shift(nint h, Point* p, int way)
        {
            if (p == null || Window.Find(h) is not { } w) return 0;
            var (x, y) = w.Origin;
            (p->X, p->Y) = (p->X + way * x, p->Y + way * y);
            return 1;
        }
        [UnmanagedCallersOnly] public static int SetWindowPos(nint h, nint after, int x, int y, int width, int height, int flags) => Window.Find(h)?.SetPlace(after, x, y, width, height, flags) == true ? 1 : 0;
        [UnmanagedCallersOnly] public static int MoveWindow(nint h, int x, int y, int width, int height, int draw) => Window.Find(h)?.SetPlace(0, x, y, width, height, SWP.NoZOrder | SWP.NoActivate) == true ? 1 : 0;
        [UnmanagedCallersOnly] public static int ShowWindow(nint h, int how) => Window.Find(h)?.Show(how) == true ? 1 : 0;
        [UnmanagedCallersOnly] public static int EnableWindow(nint h, int on) => Window.Find(h)?.Enable(on != 0) == true ? 1 : 0;

        [UnmanagedCallersOnly] public static int IsWindow(nint h) => Window.Find(h) is { IsDestroyed: false } ? 1 : 0;
        [UnmanagedCallersOnly] public static int IsWindowVisible(nint h) => Window.Find(h)?.IsVisible == true ? 1 : 0;
        [UnmanagedCallersOnly] public static int IsWindowEnabled(nint h) => Window.Find(h)?.IsEnabled == true ? 1 : 0;
        [UnmanagedCallersOnly] public static int IsIconic(nint h) => Window.Find(h)?.IsMinimized == true ? 1 : 0;
        [UnmanagedCallersOnly] public static int IsZoomed(nint h) => Window.Find(h)?.IsMaximized == true ? 1 : 0;

        [UnmanagedCallersOnly] public static nint GetActiveWindow() => H(Window.Active);
        [UnmanagedCallersOnly] public static nint GetForegroundWindow() => H(Window.Active);
        [UnmanagedCallersOnly] public static nint GetFocus() => H(Window.Focused);
        [UnmanagedCallersOnly] public static int SetForegroundWindow(nint h) => Window.Find(h)?.Activate() == true ? 1 : 0;
        [UnmanagedCallersOnly] public static nint GetParent(nint h) => Get(h, Parent);
        [UnmanagedCallersOnly] public static nint GetDesktopWindow() => 2;

        [UnmanagedCallersOnly] public static int GetCursorPos(Point* to) { if (to == null) return 0; (to->X, to->Y) = Mouse.Position; return 1; }
        // The pointer belongs to the user here, and no program moves it.
        [UnmanagedCallersOnly] public static int SetCursorPos(int x, int y) => 0;
        [UnmanagedCallersOnly] public static short GetKeyState(int key) => Keys.Get(key);
        [UnmanagedCallersOnly] public static short GetAsyncKeyState(int key) => (short)(Keys.IsReallyDown(key) ? 0x8000 : 0);
        [UnmanagedCallersOnly] public static int GetSystemMetrics(int what) => Metrics.Get(what);
        [UnmanagedCallersOnly] public static int MessageBeep(int kind) { Host.Current.Beep(); return 1; }
        [UnmanagedCallersOnly] public static int InvalidateRect(nint h, nint r, int erase) => 1;
        [UnmanagedCallersOnly] public static int UpdateWindow(nint h) => 1;
        [UnmanagedCallersOnly] public static nint GetDC(nint h) => 1;
        [UnmanagedCallersOnly] public static int ReleaseDC(nint h, nint dc) => 1;
    }

    private static class Kernel
    {
        private sealed record Module(string Name, IReadOnlyDictionary<string, nint> Exports);

        private static nint Load(string? name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            // Only expose the libraries implemented here. Never search the app's working directory.
            if (!Libraries.ContainsKey(name))
            {
                WindowsLibraries.MissingExport(name, "LoadLibrary");
                Marshal.SetLastSystemError(126);
                return 0;
            }
            return Handles.Add(new Module(name, Of(name)));
        }

        [UnmanagedCallersOnly, Also("LoadLibraryA")]
        public static nint LoadLibrary(nint name) => Load(Marshal.PtrToStringUTF8(name));

        [UnmanagedCallersOnly]
        public static nint LoadLibraryW(nint name) => Load(Marshal.PtrToStringUni(name));

        [UnmanagedCallersOnly]
        public static nint GetProcAddress(nint library, nint name)
        {
            if (Handles.Find<Module>(library) is not { } module) { Marshal.SetLastSystemError(6); return 0; }
            if ((nuint)name > ushort.MaxValue && Marshal.PtrToStringUTF8(name) is { } symbol)
            {
                if (module.Exports.TryGetValue(symbol, out var address)) return address;
                WindowsLibraries.MissingExport(module.Name, symbol);
            }
            Marshal.SetLastSystemError(127);
            return 0;
        }

        [UnmanagedCallersOnly]
        public static int FreeLibrary(nint library)
        {
            if (Handles.Find<Module>(library) == null) { Marshal.SetLastSystemError(6); return 0; }
            Handles.Release(library);
            return 1;
        }

        [UnmanagedCallersOnly] public static int GetCurrentProcessId() => Environment.ProcessId;
        [UnmanagedCallersOnly] public static int GetCurrentThreadId() => Environment.CurrentManagedThreadId;
        [UnmanagedCallersOnly] public static int GetTickCount() => Environment.TickCount;
        [UnmanagedCallersOnly] public static long GetTickCount64() => Environment.TickCount64;
        [UnmanagedCallersOnly] public static int QueryPerformanceCounter(long* to) { *to = System.Diagnostics.Stopwatch.GetTimestamp(); return 1; }
        [UnmanagedCallersOnly] public static int QueryPerformanceFrequency(long* to) { *to = System.Diagnostics.Stopwatch.Frequency; return 1; }
        [UnmanagedCallersOnly] public static void Sleep(int milliseconds) => Thread.Sleep(milliseconds);
        [UnmanagedCallersOnly] public static void SetLastError(int to) => Marshal.SetLastSystemError(to);
        [UnmanagedCallersOnly] public static int GetLastError() => Marshal.GetLastSystemError();
        [UnmanagedCallersOnly] public static int CloseHandle(nint handle) => 1;
        [UnmanagedCallersOnly, Also("OutputDebugStringW")] public static void OutputDebugString(char* text) { if (text != null) System.Diagnostics.Debug.WriteLine(new string(text)); }
        [UnmanagedCallersOnly] public static void OutputDebugStringA(byte* text) { if (text != null) System.Diagnostics.Debug.WriteLine(Marshal.PtrToStringUTF8((nint)text)); }

        // The file of the program: the libraries of apps have no numbers of modules here. As on Windows, a name that is too long is cut, and says so.
        [UnmanagedCallersOnly, Also("GetModuleFileNameW")] public static int GetModuleFileName(nint module, char* to, int size) => FileName(Environment.ProcessPath ?? "", size, (i, c) => to[i] = c);
        [UnmanagedCallersOnly] public static int GetModuleFileNameA(nint module, byte* to, int size) => FileName(Environment.ProcessPath ?? "", size, (i, c) => to[i] = (byte)(c < 128 ? c : '?'));
        private static int FileName(string name, int size, Action<int, char> put)
        {
            if (size <= 0) return 0;
            var n = Math.Min(name.Length, size - 1);
            for (var i = 0; i < n; i++) put(i, name[i]);
            put(n, '\0');
            if (n == name.Length) return n;
            Marshal.SetLastSystemError(122);
            return size;
        }

        [UnmanagedCallersOnly] public static int VirtualProtect(nint address, nint size, int protection, int* old) => Memory.Protect(address, size, protection, old) ? 1 : 0;
        /// <summary>
        /// What Windows says about an open file, from the system: its handle here is the descriptor. Volume and index are the device
        /// and the inode, so that two handles of one file say the same, as on Windows.
        /// </summary>
        [UnmanagedCallersOnly] public static int GetFileInformationByHandle(nint file, int* to) => Files.Information(file, to) ? 1 : 0;

        /// <summary>-1 says that there is no such file, 0 would be one.</summary>
        [UnmanagedCallersOnly, Also("CreateFileW", "CreateFileA")] public static nint CreateFile(nint name, int access, int share, nint security, int how, int flags, nint like) { Marshal.SetLastSystemError(2); return -1; }
    }

    private static class Gdi
    {
        // What System.Drawing has given out as a number.
        [UnmanagedCallersOnly] public static int DeleteObject(nint h) { Handles.Release(h); return 1; }
    }

    private static class Dwm
    {
        /// <summary>The glass of Windows 7 is there since Windows 8, but nothing shines through here.</summary>
        [UnmanagedCallersOnly] public static int DwmIsCompositionEnabled(int* on) { if (on != null) *on = 0; return 0; }
    }
}
