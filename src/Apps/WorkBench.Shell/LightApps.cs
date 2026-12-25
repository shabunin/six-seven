using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace SixSeven.Host;

/// <summary>
/// An app may set some colours itself, such as black text, and count on a light window for the others. In a dark theme it
/// can be kept light alone: all that its elements ask for by name is answered with the light colours.
/// </summary>
internal static class LightApps
{
    // What is in them belongs to the thread that has made it, and an app of an agent has a thread of its own.
    [ThreadStatic] private static ResourceDictionary? _light;
    [ThreadStatic] private static Dictionary<string, Color>? _madeFor;

    /// <summary>The colours of the system, by the names that WPF has for them, with their numbers in Windows.</summary>
    private static readonly (int Number, ResourceKey Brush, ResourceKey Color)[] OfSystem =
    [
        (0, SystemColors.ScrollBarBrushKey, SystemColors.ScrollBarColorKey), (4, SystemColors.MenuBrushKey, SystemColors.MenuColorKey), (5, SystemColors.WindowBrushKey, SystemColors.WindowColorKey),
        (6, SystemColors.WindowFrameBrushKey, SystemColors.WindowFrameColorKey), (7, SystemColors.MenuTextBrushKey, SystemColors.MenuTextColorKey), (8, SystemColors.WindowTextBrushKey, SystemColors.WindowTextColorKey),
        (10, SystemColors.ActiveBorderBrushKey, SystemColors.ActiveBorderColorKey), (11, SystemColors.InactiveBorderBrushKey, SystemColors.InactiveBorderColorKey), (12, SystemColors.AppWorkspaceBrushKey, SystemColors.AppWorkspaceColorKey),
        (13, SystemColors.HighlightBrushKey, SystemColors.HighlightColorKey), (14, SystemColors.HighlightTextBrushKey, SystemColors.HighlightTextColorKey), (15, SystemColors.ControlBrushKey, SystemColors.ControlColorKey),
        (15, SystemColors.InactiveSelectionHighlightBrushKey, SystemColors.ControlColorKey), (18, SystemColors.InactiveSelectionHighlightTextBrushKey, SystemColors.ControlTextColorKey),
        (16, SystemColors.ControlDarkBrushKey, SystemColors.ControlDarkColorKey), (17, SystemColors.GrayTextBrushKey, SystemColors.GrayTextColorKey), (18, SystemColors.ControlTextBrushKey, SystemColors.ControlTextColorKey),
        (20, SystemColors.ControlLightLightBrushKey, SystemColors.ControlLightLightColorKey), (21, SystemColors.ControlDarkDarkBrushKey, SystemColors.ControlDarkDarkColorKey), (22, SystemColors.ControlLightBrushKey, SystemColors.ControlLightColorKey),
        (23, SystemColors.InfoTextBrushKey, SystemColors.InfoTextColorKey), (24, SystemColors.InfoBrushKey, SystemColors.InfoColorKey), (26, SystemColors.HotTrackBrushKey, SystemColors.HotTrackColorKey),
        (29, SystemColors.MenuHighlightBrushKey, SystemColors.MenuHighlightColorKey), (30, SystemColors.MenuBarBrushKey, SystemColors.MenuBarColorKey),
    ];

    internal static bool IsKept(string appId) => Theme.IsDark && Preferences.Current.LightApps.Contains(appId);

    /// <summary>Keeps an element of an app light with all that is in it, or lets it go with the others.</summary>
    internal static void Put(FrameworkElement on, string appId)
    {
        var all = on.Resources.MergedDictionaries;
        var now = all.FirstOrDefault(d => d is LightSet);
        if (!IsKept(appId))
        {
            if (now == null) return;
            all.Remove(now);
            on.ClearValue(TextElement.ForegroundProperty);
            on.ClearValue(on is Control ? Control.BackgroundProperty : Panel.BackgroundProperty);
            Glyph.SetLook(on, GlyphLook.Usual);
            Looks.Tell();
            return;
        }
        var light = Light();
        if (now == light) return;
        if (now != null) all[all.IndexOf(now)] = light; else all.Add(light);
        // The text would come down from the dark window otherwise.
        on.Ink = SystemColors.WindowTextBrushKey;
        on.Ground = SystemColors.WindowBrushKey;
        Glyph.SetLook(on, GlyphLook.Light);
        Looks.Tell();
    }

    /// <summary>The same for a window that an app has opened by itself.</summary>
    internal static void Put(Window window)
    {
        if ((EngineeringRuntime.AppOf(window) ?? EngineeringRuntime.AppOf(window.Content) ?? EngineeringRuntime.AppOf(window.DataContext)) is { } app) Put(window, app);
    }

    private sealed class LightSet : ResourceDictionary;

    private static ResourceDictionary Light()
    {
        if (_light != null && _madeFor == Theme.Colours) return _light;
        var (colours, system) = Theme.Bright();
        var made = new LightSet();
        Theme.PutInto(made, colours, false);
        foreach (var (number, brush, color) in OfSystem)
        {
            var c = system(number);
            var one = new SolidColorBrush(c);
            one.Freeze();
            (made[brush], made[color]) = (one, c);
        }
        (_light, _madeFor) = (made, Theme.Colours);
        return made;
    }
}
