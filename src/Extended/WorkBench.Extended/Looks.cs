using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]

namespace WorkBench.Extended;

/// <summary>
/// The colours, shapes and sizes of now by their names, such as "Soft" or "RowHeight". In the program they are those of its theme and
/// change when the user takes another one. Everywhere else they are plain and light, and stay as they are.
/// </summary>
public static class Looks
{
    private static readonly object Lock = new();
    private static ResourceDictionary? _now, _plain;

    private static ResourceDictionary Now => _now ?? (_plain ??= new PlainLook());

    /// <summary>How much larger the text is than the normal one, and all that has to grow with it.</summary>
    public static double Scale { get; private set; } = 1;
    /// <summary>A width or height beside text of the normal size, as large as it has to be now.</summary>
    public static double Grow(double size) => Math.Round(size * Scale);
    /// <summary>Whether the windows are dark now.</summary>
    public static bool IsDark { get; private set; }
    /// <summary>The program runs in a terminal: a point of the screen is a letter, and there are no thin lines.</summary>
    internal static bool InCells { get; set; }
    /// <summary>Told after all windows have the new looks. True when the sizes are others too.</summary>
    internal static event Action<bool>? Changed;

    /// <summary>What a colour, a shape or a size is asked for with, by SetResourceReference for example. Markup writes {e:Theme Soft}.</summary>
    public static ResourceKey Key(string name) => new ComponentResourceKey(typeof(Looks), name.StartsWith(Palette.Prefix, StringComparison.Ordinal) ? name.Substring(Palette.Prefix.Length) : name);

    /// <summary>What there is now under a name, for what is drawn or made in code. Who keeps it has to ask again after a change: see <see cref="Follow"/>.</summary>
    /// <param name="at">Where it is wanted. An app may be kept light alone in a dark program, and has other colours then.</param>
    public static object? Of(FrameworkElement at, string name) => at.TryFindResource(Key(name)) ?? Named(name);
    /// <summary>The same for the whole program.</summary>
    internal static object? Named(string name) => Now[Palette.Prefix + name];
    internal static double Size(string name) => Named(name) is double size ? size : 0;

    /// <summary>Takes the looks of a theme for the whole program. The dictionary is among the resources of the program already.</summary>
    internal static void Set(ResourceDictionary? now, double scale, bool isDark)
    {
        var isResized = Scale != scale;
        (_now, Scale, IsDark) = (now, scale, isDark);
        if (isResized) SizeExtension.Told();
        // A copy, for an element that changes may make others.
        (WeakReference<FrameworkElement> Who, Action<FrameworkElement> Dress)[] all;
        lock (Lock) all = Kept.ToArray();
        foreach (var (who, dress) in all)
        {
            if (!who.TryGetTarget(out var e)) continue;
            // An app may have windows with a thread of their own.
            if (e.CheckAccess()) dress(e); else e.Dispatcher.BeginInvoke(dress, e);
        }
        Changed?.Invoke(isResized);
        Tell();
    }

    /// <summary>
    /// Adds what comes from the other names: the edges of all frames, the inks of a row that is marked strongly and of a dark tab, and all of it once more
    /// under the keys that this library asks with. WPF looks for such keys in the library itself when nobody else has them.
    /// </summary>
    internal static void Complete(ResourceDictionary all)
    {
        all[Palette.Prefix + "Edges"] = Edges.From(all);
        all[Palette.Prefix + "MarkInks"] = Marked.InksOf(all, "IsMarkStrong", "OnMark");
        all[Palette.Prefix + "TabInks"] = Marked.InksOf(all, "IsTabStrong", "OnPageTabOn");
        Double(all);
    }

    internal static void Double(ResourceDictionary all)
    {
        foreach (var name in all.Keys.OfType<string>().Where(n => n.StartsWith(Palette.Prefix, StringComparison.Ordinal)).ToArray()) all[Key(name)] = all[name];
    }

    private static readonly List<(WeakReference<FrameworkElement> Who, Action<FrameworkElement> Dress)> Kept = new();
    private static int _most = 4096;

    /// <summary>
    /// Dresses an element anew after each change of the looks, also while it is not seen, and does not keep it alive. This is
    /// for what there are very many of. WPF looks up a DynamicResource again each time when an element comes into a tree or leaves it.
    /// </summary>
    internal static void Keep(FrameworkElement who, Action<FrameworkElement> dress)
    {
        lock (Lock)
        {
            if (Kept.Count >= _most)
            {
                Kept.RemoveAll(k => !k.Who.TryGetTarget(out _));
                _most = Math.Max(4096, Kept.Count * 2);
            }
            Kept.Add((new(who), dress));
        }
    }

    private static event Action? Told;
    /// <summary>All that follow look whether they have other looks now.</summary>
    internal static void Tell() => Told?.Invoke();

    /// <summary>
    /// Tells an element of every new look as long as it is seen, and of one that it missed: for what is drawn by hand, and for what is
    /// measured once. Markup with {e:Theme …} follows by itself.
    /// </summary>
    /// <param name="tell">Is told whether the sizes are others too.</param>
    public static void Follow(FrameworkElement who, Action<bool> tell)
    {
        // Each look comes with edges of its own, also when the colours are the same.
        var (seen, scale, isOn) = (Of(who, "Edges"), Scale, false);
        void Look()
        {
            if (!who.CheckAccess()) { who.Dispatcher.BeginInvoke(new Action(Look)); return; }
            var (now, isResized) = (Of(who, "Edges"), scale != Scale);
            if (now == seen && !isResized) return;
            (seen, scale) = (now, Scale);
            tell(isResized);
        }
        who.Loaded += (_, _) =>
        {
            if (!isOn) { isOn = true; Told += Look; }
            Look();
        };
        who.Unloaded += (_, _) => { isOn = false; Told -= Look; };
    }

    /// <summary>How wide a word is in bold letters, for the heading of a column. Kept, for each new table asks for the same words.</summary>
    internal static double WidthOf(string text)
    {
        var font = Named("Font") as FontFamily ?? SystemFonts.MessageFontFamily;
        lock (Widths)
        {
            if (Widths.TryGetValue((text, font.Source, Scale), out var known)) return known;
            var words = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), Math.Round(12 * Scale * 2) / 2, Brushes.Black, 1);
            return Widths[(text, font.Source, Scale)] = Math.Ceiling(words.WidthIncludingTrailingWhitespace);
        }
    }
    private static readonly Dictionary<(string Text, string Font, double Scale), double> Widths = new();
}
