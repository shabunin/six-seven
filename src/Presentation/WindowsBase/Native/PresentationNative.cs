#nullable enable
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using MS.Win32;
using Portable.Windows;
using N = MS.Win32.NativeMethods;

namespace Portable.Native;

/// <summary>What the helper library of WPF has around the functions for windows, and what it says about the version of Windows.</summary>
internal static unsafe class PresentationNative
{
    private static nint H(Window? w) => w?.Handle ?? 0;

    public static bool EnableWindowWrapper(HandleRef h, bool on) => Window.Find(h.Handle)?.Enable(on) ?? false;
    public static IntPtr SetFocusWrapper(HandleRef h) => H(h.Handle == 0 ? Window.SetFocus(null) : Window.Find(h.Handle)?.Focus());

    public static IntPtr GetAncestorWrapper(IntPtr h, int which)
    {
        if (Window.Find(h) is not { } w) return 0;
        if (which == 1) return w.Parent != null ? w.Parent.Handle : 2;
        w = w.Root;
        while (which == 3 && w.Owner != null) w = w.Owner.Root;
        return w.Handle;
    }
    public static IntPtr GetParentWrapper(HandleRef h) => Window.Find(h.Handle) is { } w ? H(w.IsChild ? w.Parent : w.Owner) : 0;
    public static IntPtr GetWindowWrapper(IntPtr h, int which)
    {
        if (Window.Find(h) is not { } w) return 0;
        if (which == 4) return H(w.Owner);
        if (which == 5) return H(w.Children.FirstOrDefault());
        var beside = w.Parent != null ? w.Parent.Children.ToArray() : Window.Standing;
        var at = Array.IndexOf(beside, w);
        return which switch
        {
            0 => H(beside.FirstOrDefault()),
            1 => H(beside.LastOrDefault()),
            2 => at >= 0 && at + 1 < beside.Length ? beside[at + 1].Handle : 0,
            3 => at > 0 ? beside[at - 1].Handle : 0,
            _ => 0,
        };
    }

    public static int GetKeyboardLayoutListWrapper(int size, IntPtr[] to)
    {
        if (size > 0 && to is { Length: > 0 }) to[0] = 0x04090409;
        return 1;
    }
    public static int GetWindowTextLengthWrapper(HandleRef h) => (int)(Window.Find(h.Handle)?.Send(WM.GetTextLength, 0, 0) ?? 0);
    public static int GetWindowTextWrapper(HandleRef h, StringBuilder to, int most)
    {
        var text = Window.Find(h.Handle)?.Text ?? "";
        if (text.Length >= most) text = text[..Math.Max(0, most - 1)];
        to.Append(text);
        return text.Length;
    }
    public static int MapWindowPointsWrapper(HandleRef from, HandleRef to, ref N.RECT r, int count)
    {
        var (ax, ay) = Window.Find(from.Handle)?.Origin ?? (0, 0);
        var (bx, by) = Window.Find(to.Handle)?.Origin ?? (0, 0);
        fixed (N.RECT* all = &r)
            for (var i = 0; i < count; i++)
            {
                var p = (int*)all + 2 * i;
                (p[0], p[1]) = (p[0] + ax - bx, p[1] + ay - by);
            }
        return (int)Window.Pair(ax - bx, ay - by);
    }

    // What is kept with a window under a number.

    private const int Proc = -4, Parent = -8, Id = -12, Style = -16, ExStyle = -20, User = -21;

    private static nint Get(nint h, int what) => Window.Find(h) is not { } w ? 0 : what switch
    {
        Proc => Procedures.Number(w.ProcedureGiven),
        Parent => H(w.IsChild ? w.Parent : w.Owner),
        Style => w.Style,
        ExStyle => w.ExStyle,
        User => w.UserData,
        _ => 0,
    };
    private static nint Set(nint h, int what, nint to)
    {
        if (Window.Find(h) is not { } w) return 0;
        var old = Get(h, what);
        switch (what)
        {
            case Proc:
            {
                var p = Procedures.Of(to);
                w.SetProcedure(p, Procedures.Call(p));
                break;
            }
            case Parent:
                if (w.IsChild) w.SetParent(Window.Find(to));
                else w.SetOwner(Window.Find(to)?.Root);
                break;
            case User: w.UserData = to; break;
            case Style or ExStyle:
            {
                var change = new N.STYLESTRUCT { styleOld = (int)old, styleNew = (int)to };
                w.Send(0x7C, what, (nint)(&change));
                if (what == Style) w.Style = change.styleNew;
                else w.ExStyle = change.styleNew;
                w.StyleChanged();
                w.Send(0x7D, what, (nint)(&change));
                break;
            }
        }
        return old;
    }

    public static Procedure GetWindowLongPtrWrapper(HandleRef h, int what) => new(what == Proc ? Window.Find(h.Handle)?.ProcedureGiven : null, Get(h.Handle, what));
    public static IntPtr GetWindowLongPtrWrapper(IntPtr h, int what) => Get(h, what);
    public static Procedure GetWindowLongWrapper(HandleRef h, int what) => GetWindowLongPtrWrapper(h, what);
    public static int GetWindowLongWrapper(IntPtr h, int what) => (int)Get(h, what);
    public static IntPtr SetWindowLongPtrWrapper(HandleRef h, int what, IntPtr to) => Set(h.Handle, what, to);
    public static IntPtr SetWindowLongPtrWrapper(HandleRef h, int what, N.WndProc to)
    {
        if (Window.Find(h.Handle) is not { } w) return 0;
        var old = Procedures.Number(w.ProcedureGiven);
        w.SetProcedure(to, Procedures.Call(to));
        return old;
    }
    public static IntPtr SetWindowLongPtrWrapper(IntPtr h, int what, IntPtr to) => Set(h, what, to);
    public static int SetWindowLongWrapper(HandleRef h, int what, int to) => (int)Set(h.Handle, what, to);
    public static int SetWindowLongWrapper(HandleRef h, int what, N.WndProc to) => (int)SetWindowLongPtrWrapper(h, what, to);
    public static int SetWindowLongWrapper(IntPtr h, int what, int to) => (int)Set(h, what, to);

    // To the code above it is always a Windows 10, whatever it runs on.

    /// <summary>Characters without a picture never join with others here anyway.</summary>
    public static void LsDisableSpecialCharacterLigature(bool off) { }

    public static bool IsWindowsXPOrGreater() => true;
    public static bool IsWindowsXPSP1OrGreater() => true;
    public static bool IsWindowsXPSP2OrGreater() => true;
    public static bool IsWindowsXPSP3OrGreater() => true;
    public static bool IsWindowsVistaOrGreater() => true;
    public static bool IsWindowsVistaSP1OrGreater() => true;
    public static bool IsWindowsVistaSP2OrGreater() => true;
    public static bool IsWindows7OrGreater() => true;
    public static bool IsWindows7SP1OrGreater() => true;
    public static bool IsWindows8OrGreater() => true;
    public static bool IsWindows8Point1OrGreater() => true;
    public static bool IsWindows10OrGreater() => true;
    public static bool IsWindows10TH1OrGreater() => true;
    public static bool IsWindows10TH2OrGreater() => true;
    public static bool IsWindows10RS1OrGreater() => true;
    public static bool IsWindows10RS2OrGreater() => true;
    public static bool IsWindows10RS3OrGreater() => true;
    public static bool IsWindows10RS4OrGreater() => true;
    public static bool IsWindows10RS5OrGreater() => true;
    public static bool IsWindowsServer() => false;
}
