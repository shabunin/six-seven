namespace Portable.Printing;

/// <summary>A size of paper, upright, in tenths of a millimetre.</summary>
/// <param name="Number">What Windows calls it; from 256 on they are ours.</param>
/// <param name="Key">What the system of the printer calls it, where that is another name.</param>
public sealed record Paper(short Number, string Name, int Width, int Height, string Key = "")
{
    public static readonly IReadOnlyList<Paper> Known =
    [
        new(9, "A4", 2100, 2970), new(8, "A3", 2970, 4200), new(11, "A5", 1480, 2100), new(70, "A6", 1050, 1480), new(66, "A2", 4200, 5940), new(257, "A1", 5940, 8410), new(258, "A0", 8410, 11890),
        new(1, "Letter", 2159, 2794), new(5, "Legal", 2159, 3556), new(3, "Tabloid", 2794, 4318), new(7, "Executive", 1842, 2667), new(6, "Statement", 1397, 2159),
        new(13, "B5 (JIS)", 1820, 2570), new(12, "B4 (JIS)", 2570, 3640), new(27, "Envelope DL", 1100, 2200), new(28, "Envelope C5", 1620, 2290), new(20, "Envelope #10", 1048, 2413),
    ];

    /// <summary>The one that fits, whichever way it lies. A printer may be a little off.</summary>
    public static Paper? Of(IEnumerable<Paper> all, double width, double height)
    {
        var (w, h) = width > height ? (height, width) : (width, height);
        return all.Where(p => Math.Abs(p.Width - w) <= 10 && Math.Abs(p.Height - h) <= 10).MinBy(p => Math.Abs(p.Width - w) + Math.Abs(p.Height - h));
    }

    /// <summary>In units of WPF, 96 to the inch.</summary>
    public static double ToUnits(double tenths) => tenths / 254 * 96;
    public static double FromUnits(double units) => units / 96 * 254;
}
