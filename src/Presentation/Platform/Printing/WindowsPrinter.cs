using System.ComponentModel;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Portable.Printing;

/// <summary>
/// A printer of Windows. The pages reach it as pictures: its driver may be any, and all of them take those.
/// </summary>
public sealed unsafe partial class WindowsPrinter : Printer
{
    private readonly Lazy<(string Driver, string Port, string Comment, string Location)> _about;
    private readonly Lazy<(byte[] Mode, IReadOnlyList<Paper> Papers, Paper? Usual)> _usual;
    private readonly Lazy<(int Dpi, (int, int, int, int) Edge)> _sizes;

    private WindowsPrinter(string name) : base(name)
    {
        _about = new(About);
        _usual = new(() =>
        {
            var mode = ModeOf();
            var papers = PapersOf();
            return (mode, papers, new DeviceMode(mode).PaperNumber is var n && papers.FirstOrDefault(p => p.Number == n) is { } p ? p : null);
        });
        _sizes = new(SizesOf);
    }

    public override string Driver => _about.Value.Driver;
    public override string Port => _about.Value.Port;
    public override string Comment => _about.Value.Comment;
    public override string Location => _about.Value.Location;
    public override IReadOnlyList<Paper> Papers => _usual.Value.Papers;
    public override Paper Usual => _usual.Value.Usual ?? base.Usual;
    public override bool HasColor => Can(32) == 1;
    public override bool HasTwoSides => Can(7) == 1;
    public override int MostCopies => Math.Max(1, Can(18));
    public override int Resolution => _sizes.Value.Dpi;
    public override (int, int, int, int) Edge => _sizes.Value.Edge;

    private int Can(ushort what, void* to = null) => DeviceCapabilitiesW(Name, Port, what, to, null);

    private (string, string, string, string) About()
    {
        if (!OpenPrinterW(Name, out var h, 0)) return (base.Driver, "", "", "");
        try
        {
            GetPrinterW(h, 2, null, 0, out var size);
            if (size <= 0) return (base.Driver, "", "", "");
            var all = new byte[size];
            fixed (byte* b = all)
            {
                if (!GetPrinterW(h, 2, b, size, out _)) return (base.Driver, "", "", "");
                var p = (char**)b;
                static string S(char* c) => c == null ? "" : new(c);
                return (S(p[4]), S(p[3]), S(p[5]), S(p[6]));
            }
        }
        finally { ClosePrinter(h); }
    }

    /// <summary>What the user has set for it, as its driver tells it.</summary>
    private byte[] ModeOf()
    {
        if (!OpenPrinterW(Name, out var h, 0)) throw new PrinterException(new Win32Exception().Message);
        try
        {
            var size = DocumentPropertiesW(0, h, Name, null, null, 0);
            if (size <= 0) throw new PrinterException(new Win32Exception().Message);
            var mode = new byte[Math.Max(size, DeviceMode.Size)];
            fixed (byte* m = mode) if (DocumentPropertiesW(0, h, Name, m, null, 2) < 0) throw new PrinterException(new Win32Exception().Message);
            return mode;
        }
        finally { ClosePrinter(h); }
    }

    private IReadOnlyList<Paper> PapersOf()
    {
        var n = Can(2);
        if (n <= 0) return Paper.Known;
        var (numbers, sizes, names) = (new short[n], new int[2 * n], new char[64 * n]);
        fixed (short* a = numbers) fixed (int* b = sizes) fixed (char* c = names)
            if (Can(2, a) != n || Can(3, b) != n || Can(16, c) != n) return Paper.Known;
        return [.. Enumerable.Range(0, n).Select(i => new Paper(numbers[i], new string(names, 64 * i, 64).Split('\0')[0], Math.Min(sizes[2 * i], sizes[2 * i + 1]), Math.Max(sizes[2 * i], sizes[2 * i + 1])))
            .Where(static p => p.Width > 0).DistinctBy(static p => p.Number)];
    }

    private (int, (int, int, int, int)) SizesOf()
    {
        nint dc;
        fixed (byte* m = _usual.Value.Mode) dc = CreateICW(Driver, Name, null, m);
        if (dc == 0) return (600, (0, 0, 0, 0));
        try
        {
            var (x, y) = (Math.Max(1, GetDeviceCaps(dc, 88)), Math.Max(1, GetDeviceCaps(dc, 90)));
            int T(int points, int dpi) => (int)Math.Ceiling(Math.Max(0, points) * 254.0 / dpi);
            var (left, top) = (GetDeviceCaps(dc, 112), GetDeviceCaps(dc, 113));
            return (x, (T(left, x), T(top, y), T(GetDeviceCaps(dc, 110) - GetDeviceCaps(dc, 8) - left, x), T(GetDeviceCaps(dc, 111) - GetDeviceCaps(dc, 10) - top, y)));
        }
        finally { DeleteDC(dc); }
    }

    public override int? Print(PrintWork work)
    {
        var mode = (byte[])_usual.Value.Mode.Clone();
        var d = new DeviceMode(mode) { IsLandscape = work.IsLandscape, Copies = (short)Math.Clamp(work.Copies, 1, MostCopies), IsCollated = work.IsCollated };
        if (work.Paper is { } p)
        {
            d.Fields &= ~(DeviceMode.Field.PaperSize | DeviceMode.Field.PaperLength | DeviceMode.Field.PaperWidth | DeviceMode.Field.Form);
            if (p.Number < 256 || Papers.Contains(p)) d.PaperNumber = p.Number;
            else (d.PaperWidth, d.PaperLength) = ((short)p.Width, (short)p.Height);
        }
        if (HasTwoSides) d.Sides = work.Sides;
        if (HasColor) d.HasColor = !work.IsGrey;

        nint dc;
        fixed (byte* m = mode)
        {
            // The driver puts right what does not go together.
            if (OpenPrinterW(Name, out var h, 0)) { DocumentPropertiesW(0, h, Name, m, m, 2 | 8); ClosePrinter(h); }
            dc = CreateDCW(Driver, Name, null, m);
        }
        if (dc == 0) throw new PrinterException(new Win32Exception().Message);
        try
        {
            int job;
            fixed (char* name = work.Name) fixed (char* file = work.File)
            {
                var about = new About_ { Size = sizeof(About_), Name = name, Output = file };
                if ((job = StartDocW(dc, &about)) <= 0)
                    // A printer that writes a file asks for its name itself, and the user may have changed their mind.
                    return Marshal.GetLastPInvokeError() is 1223 or 0 ? null : throw new PrinterException(new Win32Exception().Message);
            }
            foreach (var s in work.Sheets)
            {
                if (StartPage(dc) <= 0) throw new PrinterException(new Win32Exception().Message);
                // All sheets lie as the first one does, so those that lie otherwise are turned.
                var isTurned = s.Width != s.Height && s.Width > s.Height != work.IsLandscape;
                Draw(dc, isTurned ? Turned(s) : s);
                EndPage(dc);
            }
            EndDoc(dc);
            return job;
        }
        catch { AbortDoc(dc); throw; }
        finally { DeleteDC(dc); }
    }

    private static Sheet Turned(Sheet s)
    {
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(new(0, 0, (float)s.Height, (float)s.Width));
        canvas.Translate((float)s.Height, 0);
        canvas.RotateDegrees(90);
        canvas.DrawPicture(s.Picture);
        return new(recorder.EndRecording(), s.Height, s.Width);
    }

    private static void Draw(nint dc, Sheet s)
    {
        var (dpiX, dpiY, left, top) = (GetDeviceCaps(dc, 88), GetDeviceCaps(dc, 90), GetDeviceCaps(dc, 112), GetDeviceCaps(dc, 113));
        // Finer than this nobody sees, and it would take long.
        var dpi = Math.Min(400, Math.Min(dpiX, dpiY));
        var scale = dpi / 96.0;
        var (width, height) = (Math.Max(1, (int)Math.Round(s.Width * scale)), Math.Max(1, (int)Math.Round(s.Height * scale)));
        const int strip = 1024;
        using var bitmap = new SKBitmap(new SKImageInfo(width, Math.Min(strip, height), SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        for (var y = 0; y < height; y += strip)
        {
            var h = Math.Min(strip, height - y);
            canvas.Clear(SKColors.White);
            canvas.Save();
            canvas.Translate(0, -y);
            canvas.Scale((float)scale);
            canvas.DrawPicture(s.Picture);
            canvas.Restore();
            canvas.Flush();
            var form = new Form { Size = sizeof(Form), Width = width, Height = -h, Planes = 1, Bits = 32 };
            int X(double v) => (int)Math.Round(v * dpiX / dpi) - left;
            int Y(double v) => (int)Math.Round(v * dpiY / dpi) - top;
            // Strips meet without a gap, as each ends where the next begins.
            StretchDIBits(dc, X(0), Y(y), X(width) - X(0), Y(y + h) - Y(y), 0, 0, width, h, (void*)bitmap.GetPixels(), &form, 0, 0x00CC0020);
        }
    }

    public static IReadOnlyList<Printer> All(out string? usual)
    {
        var length = 0;
        GetDefaultPrinterW(null, ref length);
        usual = null;
        if (length > 0)
        {
            var name = new char[length];
            fixed (char* n = name) if (GetDefaultPrinterW(n, ref length)) usual = new string(name).TrimEnd('\0');
        }
        // Those of this computer, and those that it is connected to.
        EnumPrintersW(2 | 4, null, 4, null, 0, out var size, out _);
        if (size == 0) return [];
        var all = new byte[size];
        fixed (byte* b = all)
        {
            if (!EnumPrintersW(2 | 4, null, 4, b, size, out _, out var count)) return [];
            var found = new List<Printer>();
            for (var i = 0; i < count; i++) found.Add(new WindowsPrinter(new string(*(char**)(b + i * 3 * sizeof(nint)))));
            return found;
        }
    }

    private struct About_ { public int Size; public char* Name, Output, Type; public int Kind; }
    private struct Form { public int Size, Width, Height; public short Planes, Bits; public int Compression, Bytes, X, Y, Used, Important; }

    [LibraryImport("winspool.drv", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenPrinterW(string name, out nint printer, nint usual);
    [LibraryImport("winspool.drv")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ClosePrinter(nint printer);
    [LibraryImport("winspool.drv", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetPrinterW(nint printer, int level, byte* to, int size, out int needed);
    [LibraryImport("winspool.drv")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetDefaultPrinterW(char* name, ref int length);
    [LibraryImport("winspool.drv", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumPrintersW(int which, string? of, int level, byte* to, int size, out int needed, out int count);
    [LibraryImport("winspool.drv", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial int DeviceCapabilitiesW(string name, string port, ushort what, void* to, byte* mode);
    [LibraryImport("winspool.drv", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial int DocumentPropertiesW(nint owner, nint printer, string name, byte* to, byte* from, int how);
    [LibraryImport("gdi32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateDCW(string driver, string name, string? port, byte* mode);
    [LibraryImport("gdi32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateICW(string driver, string name, string? port, byte* mode);
    [LibraryImport("gdi32")] private static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32")] private static partial int GetDeviceCaps(nint dc, int what);
    [LibraryImport("gdi32", SetLastError = true)] private static partial int StartDocW(nint dc, About_* about);
    [LibraryImport("gdi32", SetLastError = true)] private static partial int StartPage(nint dc);
    [LibraryImport("gdi32")] private static partial int EndPage(nint dc);
    [LibraryImport("gdi32")] private static partial int EndDoc(nint dc);
    [LibraryImport("gdi32")] private static partial int AbortDoc(nint dc);
    [LibraryImport("gdi32")] private static partial int StretchDIBits(nint dc, int x, int y, int width, int height, int fromX, int fromY, int fromWidth, int fromHeight, void* bits, Form* form, int colors, uint how);
}
