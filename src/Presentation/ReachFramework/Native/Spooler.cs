#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using MS.Internal.Printing.Configuration;
using MS.Internal.PrintWin32Thunk;
using Portable;
using Portable.Printing;

/// <summary>What the print tickets ask of Windows about a printer, answered for the printers of every system.</summary>
internal static unsafe class Winspool
{
    public static bool OpenPrinterW(string pPrinterName, out SafeWinSpoolPrinterHandle printer, HandleRef pDefault)
    {
        printer = (SafeWinSpoolPrinterHandle)Activator.CreateInstance(typeof(SafeWinSpoolPrinterHandle), true)!;
        if (Printers.Find(pPrinterName) is not { } p) return Missing.Fail(Spooler.NoSuchPrinter, false);
        Marshal.InitHandle(printer, Handles.Add(p));
        return true;
    }

    public static bool ClosePrinter(IntPtr hPrinter)
    {
        Handles.Release(hPrinter);
        return true;
    }

    /// <summary>The second kind says all about a printer, the eighth and the ninth only what is set for it.</summary>
    public static bool GetPrinterW(SafeWinSpoolPrinterHandle printer, uint dwLevel, SafeMemoryHandle pPrinter, uint dwBuf, ref uint dwNeeded)
    {
        var p = Handles.Get<Printer>(printer.DangerousGetHandle());
        var mode = DeviceMode.Of(p).Bytes;
        string[] texts = dwLevel == 2 ? ["", p.Name, "", p.Port, p.Driver, p.Comment, p.Location, "", "winprint", "RAW", ""] : [];
        var head = dwLevel == 2 ? 13 * sizeof(nint) + 8 * sizeof(int) : sizeof(nint);
        head += head % 8;
        dwNeeded = (uint)(head + mode.Length + 4 + texts.Sum(static t => 2 * (t.Length + 1)));
        if (dwBuf < dwNeeded || pPrinter.IsInvalid) return Missing.Fail(Spooler.TooSmall, false);

        var to = (byte*)pPrinter.DangerousGetHandle();
        new Span<byte>(to, (int)dwNeeded).Clear();
        var fields = (nint*)to;
        var next = to + head;
        mode.CopyTo(new Span<byte>(next, mode.Length));
        fields[dwLevel == 2 ? 7 : 0] = (nint)next;
        next += mode.Length;
        for (var i = 0; i < texts.Length; i++)
        {
            // The settings stand between the place and the page that separates jobs.
            var field = i < 7 ? i : i + 1;
            if (texts[i].Length == 0 && i is 0 or 2 or 7) continue;
            texts[i].CopyTo(new Span<char>(next, texts[i].Length));
            fields[field] = (nint)next;
            next += 2 * (texts[i].Length + 1);
        }
        return true;
    }

    public static int DocumentPropertiesW(HandleRef hWnd, SafeWinSpoolPrinterHandle printer, string deviceName, SafeMemoryHandle devModeOutput, SafeMemoryHandle devModeInput, DocumentPropertiesFlags mode) =>
        Spooler.Settle(Handles.Get<Printer>(printer.DangerousGetHandle()), At(devModeOutput), At(devModeInput), (uint)mode);

    public static uint DeviceCapabilitiesW(string pDevice, string pPort, DeviceCapability fwCapabilities, SafeMemoryHandle pOutput, SafeMemoryHandle pDevMode) =>
        Printers.Find(pDevice) is { } p ? Spooler.Able(p, (int)fwCapabilities, At(pOutput)) : Missing.Fail(Spooler.NoSuchPrinter, uint.MaxValue);

    private static byte* At(SafeMemoryHandle? h) => h is { IsInvalid: false } ? (byte*)h.DangerousGetHandle() : null;
}

internal static unsafe class Gdi32
{
    public static IntPtr CreateICW(string lpszDriver, string lpszDevice, string lpszOutput, SafeMemoryHandle devmodePtr)
    {
        if (Printers.Find(lpszDevice) is not { } p) return Missing.Fail(Spooler.NoSuchPrinter, (nint)0);
        var mode = devmodePtr is { IsInvalid: false } ? DeviceMode.At((byte*)devmodePtr.DangerousGetHandle()) : DeviceMode.Of(p);
        return Handles.Add(new PrinterSheet(p, mode));
    }
    public static int GetDeviceCaps(HandleRef hdc, DeviceCap capability) => Handles.Get<PrinterSheet>(hdc.Handle).Say((int)capability);
    public static bool DeleteDC(HandleRef hdc)
    {
        Handles.Release(hdc.Handle);
        return true;
    }
}

internal static class Kernel32
{
    public static SafeModuleHandle LoadLibraryExW(string lpFileName, IntPtr hFile, LoadLibraryExFlags dwFlags)
    {
        var handle = (SafeModuleHandle)Activator.CreateInstance(typeof(SafeModuleHandle), true)!;
        Marshal.InitHandle(handle, 1);
        return handle;
    }
    public static bool FreeLibrary(IntPtr hModule) => true;

    public static int FormatMessageW(int a, IntPtr b, int c, int d, StringBuilder e, int f, IntPtr g)
    {
        e.Clear().Append(c switch
        {
            5 => "Access is denied.",
            1223 => "The operation was canceled by the user.",
            1801 => "The printer name is invalid.",
            _ => Marshal.GetPInvokeErrorMessage(c),
        });
        return e.Length;
    }
}

/// <summary>The words of the library with the print dialogs of Windows.</summary>
internal static class User32
{
    private static readonly Dictionary<uint, string> Words = new()
    {
        [COMPSTUISR.IDS_CPSUI_NO] = "No", [COMPSTUISR.IDS_CPSUI_YES] = "Yes", [COMPSTUISR.IDS_CPSUI_NONE] = "None",
        [COMPSTUISR.IDS_CPSUI_ORIENTATION] = "Orientation", [COMPSTUISR.IDS_CPSUI_SCALING] = "Scaling", [COMPSTUISR.IDS_CPSUI_NUM_OF_COPIES] = "Copies", [COMPSTUISR.IDS_CPSUI_SOURCE] = "Paper source",
        [COMPSTUISR.IDS_CPSUI_PRINTQUALITY] = "Print quality", [COMPSTUISR.IDS_CPSUI_RESOLUTION] = "Resolution", [COMPSTUISR.IDS_CPSUI_COLOR_APPERANCE] = "Color", [COMPSTUISR.IDS_CPSUI_DUPLEX] = "Both sides",
        [COMPSTUISR.IDS_CPSUI_TTOPTION] = "TrueType fonts", [COMPSTUISR.IDS_CPSUI_FORMNAME] = "Paper size", [COMPSTUISR.IDS_CPSUI_ICMMETHOD] = "Color management", [COMPSTUISR.IDS_CPSUI_ICMINTENT] = "Color intent",
        [COMPSTUISR.IDS_CPSUI_MEDIA] = "Paper", [COMPSTUISR.IDS_CPSUI_PORTRAIT] = "Portrait", [COMPSTUISR.IDS_CPSUI_LANDSCAPE] = "Landscape", [COMPSTUISR.IDS_CPSUI_ROT_LAND] = "Landscape, turned",
        [COMPSTUISR.IDS_CPSUI_COLLATE] = "Collate", [COMPSTUISR.IDS_CPSUI_COLLATED] = "Collated", [COMPSTUISR.IDS_CPSUI_COLOR] = "Color", [COMPSTUISR.IDS_CPSUI_MONOCHROME] = "Black and white",
        [COMPSTUISR.IDS_CPSUI_SIMPLEX] = "One side", [COMPSTUISR.IDS_CPSUI_HORIZONTAL] = "Both sides, turned over the short edge", [COMPSTUISR.IDS_CPSUI_VERTICAL] = "Both sides, turned over the long edge",
        [COMPSTUISR.IDS_CPSUI_DEFAULT_TRAY] = "Automatic", [COMPSTUISR.IDS_CPSUI_MANUALFEED] = "Manual feed", [COMPSTUISR.IDS_CPSUI_NUP] = "Pages on one side",
    };

    public static int LoadStringW(SafeModuleHandle hInstance, uint uID, StringBuilder lpBuffer, int nBufferMax)
    {
        lpBuffer.Clear().Append(Words.GetValueOrDefault(uID, ""));
        return lpBuffer.Length;
    }
}
