namespace Portable.Printing;

/// <summary>What programs ask Windows about a printer, answered for the printers of every system. The numbers are those of Windows.</summary>
public static unsafe class Spooler
{
    public const int NoSuchPrinter = 1801, TooSmall = 122, Cancelled = 1223;
    /// <summary>For <see cref="Settle"/>: give the settings, and take those that are given into account.</summary>
    public const uint Out = 2, In = 8;

    /// <summary>DocumentProperties: the settings that a printer makes of those it is given, and how many bytes they have.</summary>
    public static int Settle(Printer p, byte* to, byte* from, uint how)
    {
        if (how == 0) return DeviceMode.Size;
        var d = DeviceMode.Of(p);
        if ((how & In) != 0 && from != null)
        {
            // Only what is said to be set is taken over.
            var given = DeviceMode.At(from);
            var f = given.Fields;
            if ((f & DeviceMode.Field.Orientation) != 0) d.IsLandscape = given.IsLandscape;
            if ((f & (DeviceMode.Field.PaperSize | DeviceMode.Field.PaperWidth)) != 0)
            {
                d.Fields &= ~(DeviceMode.Field.PaperSize | DeviceMode.Field.PaperWidth | DeviceMode.Field.PaperLength);
                if ((f & DeviceMode.Field.PaperSize) != 0) d.PaperNumber = given.PaperNumber;
                if ((f & DeviceMode.Field.PaperWidth) != 0) d.PaperWidth = given.PaperWidth;
                if ((f & DeviceMode.Field.PaperLength) != 0) d.PaperLength = given.PaperLength;
            }
            if ((f & DeviceMode.Field.Copies) != 0) d.Copies = given.Copies;
            if ((f & DeviceMode.Field.Color) != 0) d.HasColor = given.HasColor;
            if ((f & DeviceMode.Field.Duplex) != 0) d.Sides = given.Sides;
            if ((f & DeviceMode.Field.Collate) != 0) d.IsCollated = given.IsCollated;
            d.Fit(p);
        }
        if ((how & Out) != 0 && to != null) d.Bytes.CopyTo(new Span<byte>(to, DeviceMode.Size));
        return 1;
    }

    private static readonly uint[] OnOneSide = [1, 2, 4, 6, 9, 16];

    /// <summary>DeviceCapabilities: a number, or a list whose length is the answer.</summary>
    public static uint Able(Printer p, int what, byte* to)
    {
        uint List<T>(IReadOnlyCollection<T> all, int size, Action<T, nint> put)
        {
            if (to != null)
            {
                var at = (nint)to;
                foreach (var x in all) { put(x, at); at += size; }
            }
            return (uint)all.Count;
        }
        static void Text(string text, nint at, int most)
        {
            var place = new Span<char>((void*)at, most);
            place.Clear();
            text.AsSpan(0, Math.Min(text.Length, most - 1)).CopyTo(place);
        }
        static uint Size(int width, int height) => (uint)(Math.Min(width, short.MaxValue) | Math.Min(height, short.MaxValue) << 16);

        var papers = p.Papers;
        return what switch
        {
            1 => (uint)DeviceMode.Known,
            2 => List(papers, 2, static (x, at) => *(short*)at = x.Number),
            3 => List(papers, 8, static (x, at) => (((int*)at)[0], ((int*)at)[1]) = (x.Width, x.Height)),
            4 => Size(papers.Min(static x => x.Width), papers.Min(static x => x.Height)),
            5 => Size(papers.Max(static x => x.Width), papers.Max(static x => x.Height)),
            6 => List([(short)7], 2, static (x, at) => *(short*)at = x), // the tray that the printer chooses
            7 => p.HasTwoSides ? 1u : 0,
            8 => DeviceMode.Size,
            12 => List(["Automatic"], 48, static (x, at) => Text(x, at, 24)),
            13 => List([p.Resolution], 8, static (x, at) => (((int*)at)[0], ((int*)at)[1]) = (x, x)),
            16 => List(papers, 128, static (x, at) => Text(x.Name, at, 64)),
            17 => 90, // how far a page is turned that lies
            18 => (uint)p.MostCopies,
            22 => p.MostCopies > 1 ? 1u : 0,
            32 => p.HasColor ? 1u : 0,
            33 => List(OnOneSide, 4, static (x, at) => *(uint*)at = x),
            _ => 0,
        };
    }
}

/// <summary>The sheet that a printer would print on with these settings.</summary>
public sealed class PrinterSheet(Printer printer, DeviceMode mode)
{
    public Printer Printer => printer;
    public DeviceMode Mode => mode;

    /// <summary>GetDeviceCaps.</summary>
    public int Say(int what)
    {
        var dpi = printer.Resolution;
        var p = mode.PaperOf(printer);
        var e = printer.Edge;
        var ((w, h), (left, top, right, bottom)) = mode.IsLandscape ? ((p.Height, p.Width), (e.Bottom, e.Left, e.Top, e.Right)) : ((p.Width, p.Height), e);
        int Points(int tenths) => (int)Math.Round(tenths * (double)dpi / 254);
        return what switch
        {
            2 => 2, // prints points
            4 => (w - left - right) / 10,
            6 => (h - top - bottom) / 10,
            8 => Points(w - left - right),
            10 => Points(h - top - bottom),
            12 => printer.HasColor && mode.HasColor ? 24 : 8,
            14 => 1,
            24 => -1,
            38 => 0x7E99,
            88 or 90 => dpi,
            110 => Points(w),
            111 => Points(h),
            112 => Points(left),
            113 => Points(top),
            _ => 0,
        };
    }
}
