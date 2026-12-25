using System.Runtime.InteropServices;

namespace Portable.Windows.On;

/// <summary>What has to be said to an X server that Avalonia does not say for its windows.</summary>
internal static unsafe partial class X11
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Attributes
    {
        public nuint BackgroundPixmap, BackgroundPixel, BorderPixmap, BorderPixel;
        public int BitGravity, WindowGravity, BackingStore;
        public nuint BackingPlanes, BackingPixel;
        public int SaveUnder;
        public nint EventMask, DoNotPropagate;
        public int OverrideRedirect;
        public nuint Colormap, Cursor;
    }

    [LibraryImport("libX11.so.6")] private static partial nint XOpenDisplay(nint name);
    [LibraryImport("libX11.so.6")] private static partial int XChangeWindowAttributes(nint display, nint window, nuint which, Attributes* to);
    [LibraryImport("libX11.so.6")] private static partial int XSync(nint display, int discard);
    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)] private static partial nuint XInternAtom(nint display, string name, int onlyIfThere);
    [LibraryImport("libX11.so.6")] private static partial nuint XGetSelectionOwner(nint display, nuint selection);
    [LibraryImport("libX11.so.6")] private static partial int XDefaultScreen(nint display);
    [LibraryImport("libXext.so.6")] private static partial void XShapeCombineRectangles(nint display, nint window, int kind, int x, int y, Rectangle* rectangles, int count, int operation, int order);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle
    {
        public short X, Y;
        public ushort Width, Height;
    }

    /// <summary>Takes the mouse only where there is something. Without a program that mixes the windows nothing can be transparent: there the window itself is no bigger than that.</summary>
    public static void Shape(global::Avalonia.Platform.IPlatformHandle? window, Solid solid)
    {
        if (window is not { HandleDescriptor: "XID" } || Display.Value == 0) return;
        var all = solid.Rectangles().Select(r => new Rectangle { X = (short)r.X, Y = (short)r.Y, Width = (ushort)r.Width, Height = (ushort)r.Height }).ToArray();
        var isMixed = XGetSelectionOwner(Display.Value, XInternAtom(Display.Value, $"_NET_WM_CM_S{XDefaultScreen(Display.Value)}", 0)) != 0;
        const int bounding = 0, input = 2, set = 0, ordered = 3;
        fixed (Rectangle* first = all)
        {
            XShapeCombineRectangles(Display.Value, window.Handle, input, 0, 0, first, all.Length, set, ordered);
            if (!isMixed) XShapeCombineRectangles(Display.Value, window.Handle, bounding, 0, 0, first, all.Length, set, ordered);
        }
        XSync(Display.Value, 0);
    }

    [LibraryImport("libX11.so.6")] private static partial int XChangeProperty(nint display, nint window, nuint name, nuint type, int bits, int mode, nint* data, int count);

    /// <summary>
    /// The window draws its title and its edges itself, and no shadow around them. Some managers of windows take a window without a
    /// frame that is as large as the screen for one that wants to be over all else, with the panels of the desktop hidden. This tells them better.
    /// </summary>
    public static void DrawsFrame(global::Avalonia.Platform.IPlatformHandle? window)
    {
        if (window is not { HandleDescriptor: "XID" } || Display.Value == 0) return;
        const nuint cardinal = 6;
        var none = stackalloc nint[4];
        new Span<nint>(none, 4).Clear();
        XChangeProperty(Display.Value, window.Handle, XInternAtom(Display.Value, "_GTK_FRAME_EXTENTS", 0), cardinal, 32, 0, none, 4);
        XSync(Display.Value, 0);
    }

    [LibraryImport("libX11.so.6")] private static partial nint XDefaultRootWindow(nint display);
    [LibraryImport("libX11.so.6")] private static partial int XQueryPointer(nint display, nint window, out nint root, out nint child, out int rootX, out int rootY, out int x, out int y, out uint pressed);

    /// <summary>Where the mouse is on the screen. Null when it is on another screen.</summary>
    public static (int X, int Y)? Pointer() =>
        Display.Value != 0 && XQueryPointer(Display.Value, XDefaultRootWindow(Display.Value), out _, out _, out var x, out var y, out _, out _, out _) != 0 ? (x, y) : null;

    private const nuint OverrideRedirect = 1 << 9;
    private static readonly Lazy<nint> Display = new(static () => XOpenDisplay(0));

    /// <summary>A menu or a tip stays where it is put and takes no keyboard: the manager of the windows keeps its hands off. To be said before the window is shown.</summary>
    public static void LeaveAlone(global::Avalonia.Platform.IPlatformHandle? window)
    {
        if (window is not { HandleDescriptor: "XID" } || Display.Value == 0) return;
        var a = new Attributes { OverrideRedirect = 1 };
        XChangeWindowAttributes(Display.Value, window.Handle, OverrideRedirect, &a);
        XSync(Display.Value, 0);
    }
}
