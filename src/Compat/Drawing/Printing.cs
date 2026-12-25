using System.Runtime.InteropServices;
using Portable.Printing;
using SkiaSharp;

namespace Portable.Drawing;

/// <summary>What can be drawn on: a picture, or a page for a printer.</summary>
internal interface IGround
{
    SKCanvas? Canvas { get; }
    double DpiX { get; }
    double DpiY { get; }
    int Width { get; }
    int Height { get; }
    void Drawn();
    void Sync();
}

/// <summary>What is being printed. It is drawn in the points of the printer, from the corner where it can begin.</summary>
internal sealed class Pages(Printer printer, DeviceMode mode) : IGround, IDisposable
{
    private PrinterSheet _sheet = new(printer, mode);
    private PrintWork? _work;
    private SKPictureRecorder? _page;

    public Printer Printer => printer;
    public int Say(int what) => _sheet.Say(what);
    public double DpiX => Say(88);
    public double DpiY => Say(90);
    public int Width => Math.Max(1, Say(8));
    public int Height => Math.Max(1, Say(10));
    public void Drawn() { }
    public void Sync() { }

    /// <summary>Programs take what draws before they say that the page begins. Between documents there is nothing to draw on.</summary>
    public SKCanvas? Canvas => _work == null ? null : _page?.RecordingCanvas ?? (_page = new()).BeginRecording(new(0, 0, Say(110), Say(111)));

    public void Change(DeviceMode to) => _sheet = new(printer, to);

    public bool Begin(string name, string? file)
    {
        var work = new PrintWork(name.Length > 0 ? name : "Document") { File = file };
        if (!printer.Prepare(work)) return false;
        _work = work;
        return true;
    }

    public bool EndPage()
    {
        if (_work == null) return false;
        _ = Canvas;
        using var drawn = _page!.EndRecording();
        _page.Dispose();
        _page = null;
        var unit = 96f / Say(88);
        var (w, h) = (Say(110) * unit, Say(111) * unit);
        using var whole = new SKPictureRecorder();
        var c = whole.BeginRecording(new(0, 0, w, h));
        c.Scale(unit);
        c.Translate(Say(112), Say(113));
        c.DrawPicture(drawn);
        if (_work.Sheets.Count == 0)
        {
            var m = _sheet.Mode;
            (_work.Paper, _work.IsLandscape, _work.Copies, _work.IsCollated, _work.Sides, _work.IsGrey) =
                (m.PaperOf(printer), m.IsLandscape, Math.Max((short)1, m.Copies), m.IsCollated, m.Sides, printer.HasColor && !m.HasColor);
        }
        _work.Sheets.Add(new(whole.EndRecording(), w, h));
        return true;
    }

    public bool End()
    {
        if (_work is not { } work) return false;
        Stop();
        return work.Sheets.Count == 0 || printer.Print(work) != null;
    }
    public void Stop() { _page?.Dispose(); (_page, _work) = (null, null); }
    public void Dispose() => Stop();
}

public static unsafe partial class Flat
{
    private static Pages? PagesOf(nint dc) => Handles.Find<Dc>(dc)?.Pages;

    private static int Fails(int error, int result = 0)
    {
        // Some of the callers take the error from the system themselves.
        Marshal.SetLastSystemError(error);
        Marshal.SetLastPInvokeError(error);
        return result;
    }

    private static nint PrinterDc(char* device, void* mode) =>
        device == null || Printers.Find(new string(device)) is not { } p ? New(new Dc(null)) : New(new Dc(null) { Pages = new(p, mode == null ? DeviceMode.Of(p) : DeviceMode.At((byte*)mode)) });
    public static nint CreateDCW(char* driver, char* device, char* port, void* mode) => PrinterDc(device, mode);
    public static nint CreateICW(char* driver, char* device, char* port, void* mode) => PrinterDc(device, mode);

    public struct DocInfo { internal int Size; internal char* Name, Output, Kind; internal uint How; }
    public static int StartDocW(nint dc, DocInfo* about)
    {
        if (PagesOf(dc) is not { } p) return Fails(6, -1);
        // "FILE:" is how a program says that Windows shall ask.
        var file = about->Output == null ? null : new string(about->Output);
        return p.Begin(about->Name == null ? "" : new string(about->Name), file is { Length: > 0 } && !file.EndsWith(':') ? file : null) ? 1 : Fails(Spooler.Cancelled, -1);
    }
    public static int StartPage(nint dc) => PagesOf(dc) is { Canvas: not null } ? 1 : Fails(6, -1);
    public static int EndPage(nint dc) => PagesOf(dc)?.EndPage() == true ? 1 : Fails(6, -1);
    public static int EndDoc(nint dc)
    {
        if (PagesOf(dc) is not { } p) return Fails(6, -1);
        try { return p.End() ? 1 : Fails(Spooler.Cancelled, -1); }
        catch (PrinterException) { return Fails(3008, -1); } // there is no such connection to a printer
    }
    public static int AbortDoc(nint dc) { PagesOf(dc)?.Stop(); return 1; }
    public static nint ResetDCW(nint dc, void* mode)
    {
        if (PagesOf(dc) is not { } p) return 0;
        if (mode != null) p.Change(DeviceMode.At((byte*)mode));
        return dc;
    }
    public static int ExtEscape(nint dc, int what, int size, byte* given, int room, byte* to) => 0;

    public static int DocumentPropertiesW(nint window, nint printer, char* name, void* to, void* from, uint how) =>
        name != null && Printers.Find(new string(name)) is { } p ? Spooler.Settle(p, (byte*)to, (byte*)from, how) : Fails(Spooler.NoSuchPrinter, -1);

    public static int DeviceCapabilitiesW(char* name, char* port, ushort what, char* to, void* mode) =>
        name != null && Printers.Find(new string(name)) is { } p ? (int)Spooler.Able(p, what, (byte*)to) : Fails(Spooler.NoSuchPrinter, -1);

    /// <summary>The fourth kind: the name, the server, what it is like.</summary>
    public static int EnumPrintersW(uint flags, char* name, uint level, byte* to, uint size, uint* need, uint* count)
    {
        var all = Printers.All;
        var head = level == 4 ? 3 * sizeof(nint) : level == 2 ? 21 * sizeof(nint) : 0;
        (*need, *count) = ((uint)all.Sum(p => head + 2 * (p.Name.Length + 1)), 0);
        if (head == 0) return 1;
        if (size < *need || to == null) return Fails(Spooler.TooSmall);
        new Span<byte>(to, (int)*need).Clear();
        var text = (char*)(to + head * all.Count);
        for (var i = 0; i < all.Count; i++)
        {
            ((nint*)(to + head * i))[level == 4 ? 0 : 1] = (nint)text;
            all[i].Name.CopyTo(new Span<char>(text, all[i].Name.Length));
            text += all[i].Name.Length + 1;
        }
        *count = (uint)all.Count;
        return 1;
    }

    /// <summary>System.Drawing asks it for one thing only: which printer is the usual one.</summary>
    public struct PrintDialog { internal int Size; internal nint Owner, Mode, Names, Dc; internal uint Flags; }
    public static int PrintDlgExW(PrintDialog* d)
    {
        const uint usual = 0x400;
        if ((d->Flags & usual) == 0) return unchecked((int)0x80004001);
        var p = Printers.Default;
        d->Mode = GlobalAlloc(0x42, DeviceMode.Size);
        Spooler.Settle(p, (byte*)d->Mode, null, Spooler.Out);
        string[] texts = ["winspool", p.Name, p.Port];
        // Where each of them begins, counted in letters, and whether it is the usual one.
        d->Names = GlobalAlloc(0x42, (nuint)(2 * (4 + texts.Sum(t => t.Length + 1))));
        var to = (char*)d->Names;
        var at = 4;
        for (var i = 0; i < texts.Length; at += texts[i++].Length + 1)
        {
            to[i] = (char)at;
            texts[i].CopyTo(new Span<char>(to + at, texts[i].Length));
        }
        to[3] = (char)1;
        return 0;
    }
    public static nint GetDesktopWindow() => 0;

    // Memory that is handed around by a number: here the number is its place, so that Marshal.FreeHGlobal can give it back too.

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, nuint> Sizes = [];
    public static nint GlobalAlloc(uint flags, nuint size)
    {
        var p = (nint)((flags & 0x40) != 0 ? NativeMemory.AllocZeroed(size) : NativeMemory.Alloc(size));
        Sizes[p] = size;
        return p;
    }
    public static nint GlobalReAlloc(nint h, nuint size, uint flags)
    {
        var old = GlobalSize(h);
        Sizes.TryRemove(h, out _);
        var p = (byte*)NativeMemory.Realloc((void*)h, size);
        if (size > old) NativeMemory.Clear(p + old, size - old);
        Sizes[(nint)p] = size;
        return (nint)p;
    }
    public static nint GlobalFree(nint h) { Sizes.TryRemove(h, out _); NativeMemory.Free((void*)h); return 0; }
    public static void* GlobalLock(nint h) => (void*)h;
    public static int GlobalUnlock(nint h) => 1;
    public static nuint GlobalSize(nint h) => Sizes.GetValueOrDefault(h);
}
