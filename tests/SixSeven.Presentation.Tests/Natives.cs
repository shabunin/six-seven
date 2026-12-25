using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SixSeven.Presentation.Tests;

/// <summary>An app calls Windows itself. Where there is none, something answers all the same.</summary>
public class Natives
{
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowLong(IntPtr h, int what);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int what, int to);
    [DllImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr h, out Box to);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetSystemMenu(IntPtr h, bool reset);
    [DllImport("uxtheme.dll", PreserveSig = false)] private static extern void SetWindowThemeAttribute(IntPtr h, int what, ref long options, uint size);
    [DllImport("dwmapi.dll", PreserveSig = false)] private static extern bool DwmIsCompositionEnabled();
    [DllImport("kernel32.dll")] private static extern uint GetTickCount();
    [DllImport("nobody.dll")] private static extern int Nothing();

    [Fact]
    public void TheFunctionsOfWindowsAnswer()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows answers itself");
        Program.Do(() =>
        {
            using var r = new Robot(new Window { Left = 40, Top = 50, Width = 300, Height = 200 });
            var h = new WindowInteropHelper(r.Window).Handle;
            Assert.True(GetWindowRect(h, out var b));
            Assert.Equal((40, 50, 340, 250), (b.Left, b.Top, b.Right, b.Bottom));
            // No button to make the window larger.
            var style = GetWindowLong(h, -16);
            Assert.Equal(0x10000, style & 0x10000);
            Assert.Equal(style, SetWindowLong(h, -16, style & ~0x10000));
            Assert.Equal(style & ~0x10000, GetWindowLong(h, -16));
            // A message goes to the window, and nobody minds one that is not known.
            var heard = 0;
            HwndSource.FromHwnd(h).AddHook((IntPtr _, int m, IntPtr w, IntPtr _, ref bool handled) => { if (m != 0x8001) return 0; heard = (int)w; handled = true; return 7; });
            Assert.Equal(7, SendMessage(h, 0x8001, 5, 0));
            Assert.Equal(5, heard);
            Assert.Equal(0, GetSystemMenu(h, false));
            long options = 0;
            SetWindowThemeAttribute(h, 1, ref options, 8);
            Assert.False(DwmIsCompositionEnabled());
            Assert.NotEqual(0u, GetTickCount());
            Assert.Throws<DllNotFoundException>(() => Nothing());
        });
    }
}
