using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace SixSeven.Host;

/// <summary>
/// The looks of the whole program. All windows, panels and apps ask the application for colours, shapes and fonts by their
/// names, so another theme needs no new window and nothing has to be closed for it.
/// </summary>
internal static class Theme
{
    private static ResourceDictionary? _now;
    private static Taste? _taste;
    private static bool _isDark, _isWatched;
    private static Preferences? _from;

    internal static Skin Skin { get; private set; } = Skin.All[0];
    /// <summary>Whether the windows are dark now.</summary>
    internal static bool IsDark => _isDark;
    /// <summary>The colours of now.</summary>
    internal static Dictionary<string, Color> Colours { get; private set; } = [];

    /// <summary>Takes what the user has set, and follows it from now on.</summary>
    internal static void Use(Preferences from)
    {
        if (!_isWatched)
        {
            _isWatched = true;
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((w, _) => Dress((Window)w)));
            Portable.Windows.Host.Current.LookChanged += () => Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => { if (_from?.Shade == Taste.AsSystem) Follow(); });
        }
        if (_from != from)
        {
            if (_from != null) _from.Changed -= Follow;
            (_from = from).Changed += Follow;
        }
        Follow();
    }

    private static void Follow() => Set(new(_from!.Theme, _from.Shade, _from.Accent, _from.Font, _from.CodeFont, _from.TextSize));

    private const string Numerals = Palette.Prefix + "Numerals", Kerning = Palette.Prefix + "NumeralKerning";
    private static readonly Dictionary<string, bool> Even = [];

    /// <summary>
    /// Whether all digits of a font are equally wide, also when some of them stand closer together, as 11 does in some. Each weight
    /// is a font of its own: Segoe UI has a narrow 1 only in the weight between the normal one and bold, which the addresses have.
    /// </summary>
    internal static bool HasEvenDigits(FontFamily font)
    {
        lock (Even) if (Even.TryGetValue(font.Source, out var known)) return known;
        double Wide(int digit, FontWeight weight) => new FormattedText(new((char)digit, 8), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new(font, FontStyles.Normal, weight, FontStretches.Normal), 100, Brushes.Black, 1).Width;
        var isEven = new[] { FontWeights.Normal, FontWeights.SemiBold, FontWeights.Bold }.All(weight =>
        {
            var wide = Enumerable.Range('0', 10).Select(c => Wide(c, weight)).ToList();
            return wide.Max() - wide.Min() < 1;
        });
        lock (Even) return Even[font.Source] = isEven;
    }

    /// <summary>A colour as the user writes it: #RRGGBB, with or without the sign.</summary>
    internal static Color? Read(string text) =>
        text.Trim().TrimStart('#') is { Length: 6 } six && uint.TryParse(six, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v) : null;
    internal static string Write(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Gives the whole program these looks.</summary>
    internal static void Set(Taste taste)
    {
        if (Application.Current is not { } program) return;
        var skin = Skin.By(taste.Skin);
        var isDark = taste.Shade == Taste.Dark || taste.Shade == Taste.AsSystem && Portable.Look.IsSystemDark;
        var isThere = _now != null && program.Resources.MergedDictionaries.Contains(_now);
        if (isThere && _taste == taste && _isDark == isDark) return;
        (Skin, _taste, _isDark) = (skin, taste, isDark);
        Colours = skin.Colours(isDark, Read(taste.Accent));
        // In a terminal there are no shapes and no fonts, only colours.
        var isTerminal = Looks.InCells = Portable.Windows.Cells.On;
        var look = skin.Look(Colours, isDark, taste);
        Portable.Look.Set(isTerminal ? new Portable.Look { IsLight = !isDark, Colours = look.Colours } : look);
        EngineeringRuntime.Recolour(Colours, isDark);
        Icons.Use(name => Colours[name], name => Bright().Named[name], Colours["OnMark"], Colours["OnPageTabOn"], Colours["Lens"]);
        var made = Put(program, _now);
        _now = made;
        Looks.Set(made, isTerminal ? 1 : taste.Scale, isDark);
    }

    /// <summary>Puts the theme of now among the resources of a program, in place of the one before.</summary>
    private static ResourceDictionary Put(Application program, ResourceDictionary? before)
    {
        var made = new ResourceDictionary();
        PutInto(made, Colours, _isDark);
        if (Portable.Windows.Cells.On) Skin.PutCells(made, Colours, isUsual: Skin == Skin.All[0] && !_isDark && Colours["Accent"] == Skin.Orange);
        // All at once, for each change is told to every element of every window.
        var all = program.Resources.MergedDictionaries;
        if (before != null && all.IndexOf(before) is >= 0 and var at) all[at] = made; else all.Insert(0, made);
        return made;
    }

    [ThreadStatic] private static ResourceDictionary? _here;
    /// <summary>
    /// The same for the thread that asks, where an app of an agent runs. It has a program of its own for WPF. Whoever has begun the
    /// thread asks again there after each change.
    /// </summary>
    internal static void TakeHere()
    {
        _here = Put(Application.Current, _here);
        EngineeringRuntime.Recolour(Colours, _isDark);
    }

    /// <summary>Puts all names of the theme of now into a dictionary, with these colours.</summary>
    internal static void PutInto(ResourceDictionary to, Dictionary<string, Color> colours, bool isDark)
    {
        var isTerminal = Portable.Windows.Cells.On;
        var scale = isTerminal ? 1 : _taste!.Scale;
        Palette.Put(to, colours);
        if (!isTerminal) Skin.GroundsOf(colours, isDark).PutInto(to);
        Letters.Put(to, scale, _taste!.Font, _taste.CodeFont);
        // Numbers stand below each other in the tables. Most fonts have digits of one width from the start, and then all stays
        // as it is, since plain text is drawn faster.
        (to[Numerals], to[Kerning]) = isTerminal || HasEvenDigits((FontFamily)to[Letters.Font]) ? (FontNumeralAlignment.Normal, true) : (FontNumeralAlignment.Tabular, false);
        // A terminal has the plain shapes, whatever the theme is.
        (isTerminal ? Skin.All[0] : Skin).PutShapes(to, scale);
        // A line beside a tab would take a whole column there.
        if (isTerminal) to[Palette.Prefix + "TopTabEdges"] = default(Thickness);
        to[Palette.Prefix + "IsMarkStrong"] = Skin.IsStrong(colours);
        to[Palette.Prefix + "IsTabStrong"] = !isTerminal && Skin.IsTabStrong(colours, isDark);
        Looks.Complete(to);
    }

    /// <summary>The colours that this theme has in light, for what stays light in a dark program: the named ones, and those of the system by their numbers.</summary>
    internal static (Dictionary<string, Color> Named, Func<int, Color> System) Bright()
    {
        var named = Skin.Colours(false, Read(_taste?.Accent ?? ""));
        var own = Skin.Look(named, false, _taste ?? new("", "", "", "", "", "")).Colours;
        return (named, n =>
        {
            var c = own.TryGetValue(n, out var v) ? v : Portable.Windows.Metrics.UsualColor(n);
            return Color.FromRgb((byte)c, (byte)(c >> 8), (byte)(c >> 16));
        });
    }

    /// <summary>Gives a window the font of the program, unless it has one of its own. WPF asks the system only once for it.</summary>
    private static void Dress(Window window)
    {
        LightApps.Put(window);
        void Give(DependencyProperty what, string name) { if (DependencyPropertyHelper.GetValueSource(window, what).BaseValueSource <= BaseValueSource.Inherited) window.SetResourceReference(what, name); }
        Give(System.Windows.Controls.Control.FontFamilyProperty, Letters.Font);
        Give(System.Windows.Controls.Control.FontSizeProperty, Letters.BodySize);
    }
}
