namespace SixSeven.Tui;

/// <summary>Counts with colours: what a terminal can show of them, which can be read on which, and how light ones become dark.</summary>
public static class Shades
{
    private static readonly CellColor Dark = CellColor.Ansi256(16), Light = CellColor.Ansi256(231);

    /// <summary>A colour as it is, or the nearest one that the terminal has.</summary>
    public static CellColor Exact(byte r, byte g, byte b) => Ansi.TrueColor ? CellColor.Rgb(r, g, b) : Nearest(r, g, b);

    /// <summary>
    /// The colour turned around in lightness, while it keeps its hue: black becomes nearly white, and a light yellow a dark one.
    /// So what was made for dark letters on a light ground can be shown on a dark one.
    /// </summary>
    public static (byte R, byte G, byte B) Turn(byte r, byte g, byte b)
    {
        var (h, s, l) = ToHsl(r / 255.0, g / 255.0, b / 255.0);
        // Colours next to white or black count as saturated though they are nearly grey: what stays is how far they are from grey.
        var far = s * (1 - Math.Abs(2 * l - 1));
        l = .11 + .82 * (1 - l);
        var (x, y, z) = FromHsl(h, Math.Min(1, far / Math.Max(.01, 1 - Math.Abs(2 * l - 1))), l);
        static byte Whole(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);
        return (Whole(x), Whole(y), Whole(z));
    }

    public static double Luminance(byte r, byte g, byte b)
    {
        static double Part(byte x) => x / 255.0 is var v && v <= .03928 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
        return .2126 * Part(r) + .7152 * Part(g) + .0722 * Part(b);
    }
    public static double Luminance(CellColor c) => Rgb(c) is var (r, g, b) ? Luminance(r, g, b) : 0;

    /// <summary>How far two colours are apart for the eye: 1 for the same, 21 for black and white.</summary>
    public static double Contrast(double one, double other) => (Math.Max(one, other) + .05) / (Math.Min(one, other) + .05);

    /// <summary>
    /// Letters in a colour that can be read on a ground. Where the two are too near, the letters go towards black or white, and no
    /// further than is needed: what is pale stays paler than the rest.
    /// </summary>
    public static CellColor Readable(CellColor letters, CellColor ground, double least = 3)
    {
        const int Steps = 10;
        var on = Luminance(ground);
        if (Contrast(on, Luminance(letters)) >= least) return letters;
        var last = on > .25 ? Dark : Light;
        var (from, to) = (Rgb(letters), Rgb(last));
        for (var step = 1; step < Steps; step++)
        {
            var c = Exact(Between(from.R, to.R, step), Between(from.G, to.G, step), Between(from.B, to.B, step));
            if (Contrast(on, Luminance(c)) >= least) return c;
        }
        return last;
        static byte Between(byte a, byte b, int step) => (byte)(a + (b - a) * step / Steps);
    }

    private static readonly byte[] Steps = [0, 95, 135, 175, 215, 255];
    private static readonly (byte, byte, byte)[] First =
    [
        (12, 12, 12), (197, 15, 31), (19, 161, 14), (193, 156, 0), (0, 55, 218), (136, 23, 152), (58, 150, 221), (204, 204, 204),
        (118, 118, 118), (231, 72, 86), (22, 198, 12), (249, 241, 165), (59, 120, 255), (180, 0, 158), (97, 214, 214), (242, 242, 242),
    ];

    public static (byte R, byte G, byte B) Rgb(CellColor c)
    {
        if (c.Kind != CellColorKind.Ansi256) return c.IsDefault ? ((byte)204, (byte)204, (byte)204) : (c.R, c.G, c.B);
        var i = c.Index;
        if (i < 16) return First[i];
        if (i >= 232) return ((byte)(8 + 10 * (i - 232)), (byte)(8 + 10 * (i - 232)), (byte)(8 + 10 * (i - 232)));
        i -= 16;
        return (Steps[i / 36], Steps[i / 6 % 6], Steps[i % 6]);
    }

    private static CellColor Nearest(byte r, byte g, byte b)
    {
        static int Step(byte x) => x < 48 ? 0 : x < 115 ? 1 : (x - 35) / 40;
        int sr = Step(r), sg = Step(g), sb = Step(b), mean = (r + g + b) / 3;
        var grey = Math.Clamp((mean - 3) / 10, 0, 23);
        int Far(int x, int y, int z) => (x - r) * (x - r) + (y - g) * (y - g) + (z - b) * (z - b);
        var level = 8 + 10 * grey;
        return Far(level, level, level) < Far(Steps[sr], Steps[sg], Steps[sb])
            ? CellColor.Ansi256((byte)(232 + grey)) : CellColor.Ansi256((byte)(16 + 36 * sr + 6 * sg + sb));
    }

    private static (double H, double S, double L) ToHsl(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d == 0) return (0, 0, l);
        var s = l > .5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h / 6, s, l);
    }

    private static (double R, double G, double B) FromHsl(double h, double s, double l)
    {
        if (s == 0) return (l, l, l);
        double q = l < .5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        double Part(double t)
        {
            t -= Math.Floor(t);
            return t < 1 / 6.0 ? p + (q - p) * 6 * t : t < .5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p;
        }
        return (Part(h + 1 / 3.0), Part(h), Part(h - 1 / 3.0));
    }
}
