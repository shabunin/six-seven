using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SixSeven.Host;

/// <summary>
/// What a theme has in place of plain colours: grounds that go from one colour to another, stripes, light and shadow. Each goes by the
/// name of a colour, so whoever asks for that colour gets it.
/// </summary>
/// <param name="suit">What becomes of a colour that is written here as it was mixed. Null for nothing.</param>
internal sealed class Grounds(Dictionary<string, Color> colours, bool isDark, Func<Color, Color>? suit = null)
{
    private readonly Dictionary<string, Brush> _all = [];

    internal IReadOnlyDictionary<string, Brush> All => _all;
    internal bool IsDark => isDark;
    /// <summary>A plain colour of the theme.</summary>
    internal Color this[string name] => colours[name];
    /// <summary>A colour as it was mixed, beside the accent of now.</summary>
    internal Color Suit(Color c) => suit?.Invoke(c) ?? c;

    internal static Color Rgb(uint rgb, double clear = 1) => Color.FromArgb((byte)Math.Round(255 * clear), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    internal static Color Light(double part) => Rgb(0xFFFFFF, part);
    internal static Color Shade(double part) => Rgb(0, part);
    /// <summary>The same colour, brighter above 0 and darker below.</summary>
    internal static Color Lit(Color c, double by) => Skin.Mix(c, by > 0 ? Colors.White : Colors.Black, Math.Abs(by));

    /// <summary>The same colour, but so thin that something shines through.</summary>
    internal static Color Thin(Color c, double part) => Color.FromArgb((byte)Math.Round(255 * part), c.R, c.G, c.B);

    /// <summary>A neighbour of a colour, so many degrees further around the circle of all colours.</summary>
    internal static Color Turned(Color c, double degrees)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var (most, least) = (Math.Max(r, Math.Max(g, b)), Math.Min(r, Math.Min(g, b)));
        var (wide, bright) = (most - least, (most + least) / 2);
        if (wide <= 0) return c;
        var at = most == r ? (g - b) / wide : most == g ? 2 + (b - r) / wide : 4 + (r - g) / wide;
        at = ((at + degrees / 60) % 6 + 6) % 6;
        var second = wide * (1 - Math.Abs(at % 2 - 1));
        var (x, y, z) = (int)at switch { 0 => (wide, second, 0.0), 1 => (second, wide, 0), 2 => (0, wide, second), 3 => (0, second, wide), 4 => (second, 0, wide), _ => (wide, 0, second) };
        byte One(double v) => (byte)Math.Round(255 * (v + bright - wide / 2));
        return Color.FromRgb(One(x), One(y), One(z));
    }

    /// <summary>The colour that light has after it went through something of this colour: a little nearer to yellow, cyan or magenta, whichever is next.</summary>
    internal static Color Through(Color c, double degrees)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var (most, least) = (Math.Max(r, Math.Max(g, b)), Math.Min(r, Math.Min(g, b)));
        if (most <= least) return c;
        // From the pure colour before one of those three it goes further around the circle, and from the one behind it goes back, but not past it.
        var isBefore = most == r ? g >= b : most == g ? b >= r : r >= g;
        degrees = Math.Min(degrees, 60 * (1 - (r + g + b - most - 2 * least) / (most - least)));
        return Turned(c, isBefore ? degrees : -degrees);
    }

    /// <summary>How bright the eye takes a colour to be, from 0 to 255.</summary>
    private static double Seen(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;

    /// <summary>The same colour with a part of grey in it, as bright as before.</summary>
    internal static Color Grey(Color c, double part)
    {
        var v = (byte)Math.Round(Seen(c));
        return Skin.Mix(c, Color.FromRgb(v, v, v), part);
    }

    /// <summary>
    /// What a colour that was mixed for one accent is with another accent: turned as far as that one is, paler where that one is paler, and
    /// as bright as before, so that text can be read on it as well.
    /// </summary>
    internal static Color Dyed(Color c, Color from, Color to)
    {
        if (from == to) return c;
        var (own, other) = (Tone(from), Tone(to));
        var bright = Skin.Bright(c);
        var turned = AsBright(Turned(c, other.At - own.At), bright);
        return AsBright(Grey(turned, own.Strong > 0 ? Math.Max(0, 1 - other.Strong / own.Strong) : 0), bright);
    }

    /// <summary>The same colour with as much white or black in it as makes it so bright, and not less.</summary>
    private static Color AsBright(Color c, double bright)
    {
        var isDarker = Skin.Bright(c) < bright;
        var (to, least, most) = (isDarker ? Colors.White : Colors.Black, 0.0, 1.0);
        for (var i = 0; i < 10; i++)
        {
            var part = (least + most) / 2;
            if (Skin.Bright(Skin.Mix(c, to, part)) < bright == isDarker) least = part; else most = part;
        }
        return Skin.Mix(c, to, most);
    }

    /// <summary>Where a colour stands on the circle of all colours in degrees, how strong it is, how bright, and how far from grey, all from 0 to 1.</summary>
    private static (double At, double Strong, double Bright, double Wide) Tone(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var (most, least) = (Math.Max(r, Math.Max(g, b)), Math.Min(r, Math.Min(g, b)));
        var (wide, bright) = (most - least, (most + least) / 2);
        if (wide <= 0) return (0, 0, bright, 0);
        return (60 * (most == r ? (g - b) / wide : most == g ? 2 + (b - r) / wide : 4 + (r - g) / wide), wide / (1 - Math.Abs(most + least - 1)), bright, wide);
    }

    /// <summary>
    /// The same for what is as strong as the accent itself, such as the bar at the top. It stands to the new accent as it stood to the old
    /// one: as much darker or brighter, and as much stronger as far as the new one has the strength for that.
    /// </summary>
    internal static Color Moved(Color c, Color from, Color to)
    {
        if (from == to) return c;
        var (own, other, now) = (Tone(from), Tone(to), Tone(c));
        var keeps = own.Strong > 0 ? Math.Min(1, other.Strong / own.Strong) : 0;
        var strong = Math.Clamp(other.Strong + (now.Strong - own.Strong) * keeps * keeps, 0, 1);
        var bright = now.Bright > own.Bright ? 1 - (1 - other.Bright) * (1 - now.Bright) / (1 - own.Bright) : own.Bright > 0 ? other.Bright * now.Bright / own.Bright : 0;
        // Red of this strength, turned to its place.
        var half = strong * (1 - Math.Abs(2 * bright - 1)) / 2;
        byte One(double v) => (byte)Math.Round(255 * Math.Clamp(v, 0, 1));
        return Turned(Color.FromRgb(One(bright + half), One(bright - half), One(bright - half)), now.At + other.At - own.At);
    }

    /// <summary>
    /// A colour of a theme beside another accent than the one it was mixed for. What is near the old accent on the circle of all colours goes with
    /// the new one. A beige ground, an orange line and a red button stay what they are.
    /// </summary>
    /// <param name="cools">The beige becomes a cool grey beside an accent that is nearly grey itself.</param>
    internal static Color Suited(Color c, Color from, Color to, bool cools = false)
    {
        if (from == to) return c;
        var (own, other, now) = (Tone(from), Tone(to), Tone(c));
        if (now.Wide < 0.004) return c;
        var far = Math.Abs(((now.At - own.At) % 360 + 540) % 360 - 180);
        Color made;
        if (far > 45)
        {
            var cold = cools && now.Wide < 0.103 ? Math.Clamp((0.26 - other.Strong) / 0.1, 0, 1) : 0;
            if (cold <= 0) return c;
            made = Skin.Mix(c, Grey(Turned(c, 180), 0.55), cold);
        }
        else
        {
            // Text stands on the pale ones, so they stay as bright as they are. The strong ones keep how they stand to the accent.
            var part = own.Wide > 0 ? Math.Clamp((now.Wide / own.Wide - 0.35) / 0.4, 0, 1) : 0;
            made = part <= 0 ? Dyed(c, from, to) : part >= 1 ? Moved(c, from, to) : Skin.Mix(Dyed(c, from, to), Moved(c, from, to), part);
        }
        // A ground for white text stays one, however bright the accent is, and so does one for black text: the theme has its inks for that.
        var ink = Skin.On(c);
        var least = Math.Min(Skin.Readable + 0.1, Skin.Contrast(ink, c));
        if (Skin.Contrast(ink, made) < least) made = AsBright(made, ink == Colors.White ? 1.05 / least - 0.05 : 0.05 * least - 0.05);
        return made with { A = c.A };
    }

    /// <summary>From top to bottom: "FAF9F5@0 EBE7E0@.5 C0C0A8@1". Without places the colours stand at equal distances. Eight digits begin with how clear it is.</summary>
    /// <param name="by">Changes each of these colours before it is used. As for the whole theme where nothing is said.</param>
    internal void Down(string names, string way, Func<Color, Color>? by = null) => Put(names, Way(way, new(0, 0), new(0, 1), by ?? suit));
    /// <summary>From left to right.</summary>
    internal void Across(string names, string way) => Put(names, Way(way, new(0, 0), new(1, 0), suit));
    internal void Slant(string names, string way) => Put(names, Way(way, new(0, 0), new(1, 1), suit));
    internal void Down(string names, params (double At, Color Color)[] way) => Put(names, Way(way, new(0, 0), new(0, 1)));
    internal void Across(string names, params (double At, Color Color)[] way) => Put(names, Way(way, new(0, 0), new(1, 0)));
    internal void Slant(string names, params (double At, Color Color)[] way) => Put(names, Way(way, new(0, 0), new(1, 1)));
    internal void Plain(string names, Color color) => Put(names, new SolidColorBrush(color));

    /// <summary>A shadow that comes down from the upper edge, so many pixels deep.</summary>
    internal void Dip(string names, double depth, Color color) => Put(names, new LinearGradientBrush
    {
        MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), EndPoint = new(0, depth), GradientStops = { new(color, 0), new(Color.FromArgb(0, color.R, color.G, color.B), 1) }
    });

    /// <summary>The same with more colours. What is below has the last one.</summary>
    internal void Dip(string names, double depth, string way)
    {
        var brush = Way(way, new(0, 0), new(0, depth), suit);
        brush.MappingMode = BrushMappingMode.Absolute;
        Put(names, brush);
    }

    /// <summary>Thin lines one below the other, each two pixels high.</summary>
    internal void Lines(string names, Color a, Color b) => Put(names, new LinearGradientBrush
    {
        MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), EndPoint = new(0, 4), SpreadMethod = GradientSpreadMethod.Repeat, GradientStops = { new(a, 0), new(a, 0.5), new(b, 0.5), new(b, 1) }
    });
    /// <summary>Upright lines, so many pixels from one to the next, with nothing between them.</summary>
    internal void Cuts(string names, double every, double wide, Color color) => Put(names, new LinearGradientBrush
    {
        MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), EndPoint = new(every, 0), SpreadMethod = GradientSpreadMethod.Repeat,
        GradientStops = { new(Thin(color, 0), 0), new(Thin(color, 0), 1 - wide / every), new(color, 1 - wide / every), new(color, 1) }
    });
    /// <summary>Two colours in turn from pixel to pixel, which the eye takes for one between them.</summary>
    internal void Dots(string names, Color a, Color b) => Tile(names, 2, a, b, new GeometryGroup { Children = { new RectangleGeometry(new(0, 0, 1, 1)), new RectangleGeometry(new(1, 1, 1, 1)) } });

    private void Tile(string names, double size, Color ground, Color over, Geometry what)
    {
        var all = new Rect(0, 0, size, size);
        var picture = new DrawingGroup { Children = { new GeometryDrawing(new SolidColorBrush(ground), null, new RectangleGeometry(all)), new GeometryDrawing(new SolidColorBrush(over), null, what) } };
        Put(names, new DrawingBrush(picture) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = all, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all, Stretch = Stretch.None });
    }

    private static LinearGradientBrush Way(string way, Point from, Point to, Func<Color, Color>? by = null)
    {
        var all = way.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Way([.. all.Select((one, i) =>
        {
            var parts = one.Split('@');
            var v = uint.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var at = parts.Length > 1 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : all.Length < 2 ? 0 : (double)i / (all.Length - 1);
            var color = parts[0].Length > 6 ? Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v) : Rgb(v);
            return (at, by == null ? color : by(color));
        })], from, to);
    }

    private static LinearGradientBrush Way((double At, Color Color)[] way, Point from, Point to)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        foreach (var (at, color) in way) brush.GradientStops.Add(new(color, at));
        return brush;
    }

    private void Put(string names, Brush brush)
    {
        brush.Freeze();
        foreach (var name in names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!colours.ContainsKey(name)) throw new ArgumentException($"No colour has the name {name}", nameof(names));
            _all[name] = brush;
        }
    }

    // Parts that few themes tell apart: a box that one can type in from one to choose from, the bars from other tracks, and a button that is off from one that is not.
    private static readonly (string Name, string From)[] Twins =
    [
        ("EntryOpener", "Opener"), ("EntryOpenerOver", "OpenerOver"), ("EntryOpenerEdge", "OpenerEdge"), ("GroupEdge", "Edge"), ("SliderTrack", "Track"), ("SliderEdge", "Edge"), ("Gauge", "Track"), ("GaugeEdge", "Edge"),
        ("ButtonOffEdge", "ButtonEdge"), ("ScrollButtonOver", "ScrollButton")
    ];

    /// <summary>Such a part looks like its twin, unless the theme has said something about it.</summary>
    internal void Follow()
    {
        foreach (var (name, from) in Twins)
            if (!_all.ContainsKey(name) && colours[name] == colours[from] && _all.TryGetValue(from, out var brush)) _all[name] = brush;
    }

    internal void PutInto(ResourceDictionary to)
    {
        foreach (var (name, brush) in _all) to[Palette.Prefix + name] = brush;
    }
}
