using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>
/// Says of a row that it is chosen. Some themes fill such a row with a strong colour, and then all that is written in it has one other
/// colour, whatever its own is, and so have the icons. In a theme with a pale tint there nothing changes.
/// </summary>
public static class Marked
{
    /// <summary>The colours of text that give way on such a row.</summary>
    internal static readonly string[] Inks = { "Text", "TextSoft", "Dim", "Faint", "Off", "AccentText", "AccentDeep", "AccentLine", "Error", "Good", "Warning", "Own", "Added", "Changed", "Removed", "Linked", "NoteText",
        "Keyword", "String", "Comment", "Digits", "Ours", "Call" };

    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached("IsOn", typeof(bool), typeof(Marked), new PropertyMetadata(false, Changed));
    public static bool GetIsOn(DependencyObject of) => (bool)of.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject of, bool value) => of.SetValue(IsOnProperty, value);

    /// <summary>The same for the name and the icon on the tab of the page that is seen. That tab is dark in some themes.</summary>
    public static readonly DependencyProperty IsTabOnProperty = DependencyProperty.RegisterAttached("IsTabOn", typeof(bool), typeof(Marked), new PropertyMetadata(false, Changed));
    public static bool GetIsTabOn(DependencyObject of) => (bool)of.GetValue(IsTabOnProperty);
    public static void SetIsTabOn(DependencyObject of, bool value) => of.SetValue(IsTabOnProperty, value);

    private static void Changed(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not FrameworkElement who) return;
        if (!(bool)who.GetValue(IsKeptProperty))
        {
            who.SetValue(IsKeptProperty, true);
            Looks.Keep(who, Dress);
        }
        Dress(who);
    }

    /// <summary>A row of a tree that is chosen together with others. WPF knows only one that is selected.</summary>
    public static readonly DependencyProperty IsChosenProperty = DependencyProperty.RegisterAttached("IsChosen", typeof(bool), typeof(Marked), new PropertyMetadata(false));
    public static bool GetIsChosen(DependencyObject of) => (bool)of.GetValue(IsChosenProperty);
    public static void SetIsChosen(DependencyObject of, bool value) => of.SetValue(IsChosenProperty, value);

    /// <summary>
    /// A list that is led from somewhere else, such as the box with its search. The row that is chosen there looks the same without the
    /// keyboard, for that is what Enter takes.
    /// </summary>
    public static readonly DependencyProperty IsLedProperty = DependencyProperty.RegisterAttached("IsLed", typeof(bool), typeof(Marked), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetIsLed(DependencyObject of) => (bool)of.GetValue(IsLedProperty);
    public static void SetIsLed(DependencyObject of, bool value) => of.SetValue(IsLedProperty, value);

    private static readonly DependencyProperty IsKeptProperty = DependencyProperty.RegisterAttached("IsKept", typeof(bool), typeof(Marked), new PropertyMetadata(false));

    /// <summary>An element is in a row that is marked strongly now.</summary>
    internal static readonly DependencyProperty IsWithinProperty = DependencyProperty.RegisterAttached("IsWithin", typeof(bool), typeof(Marked), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, (o, _) =>
    {
        if (o is Glyph glyph) glyph.Show();
        else if (o is RowNote note) note.Dress();
        else if (o is FoldSign sign) sign.InvalidateVisual();
        else if (o is FrameworkElement who) Kept.Reink(who);
    }));
    internal static bool IsWithin(DependencyObject what) => (bool)what.GetValue(IsWithinProperty);

    private static readonly DependencyProperty IsInkedProperty = DependencyProperty.RegisterAttached("IsInked", typeof(bool), typeof(Marked), new PropertyMetadata(false));

    private static void Dress(FrameworkElement who)
    {
        var isTab = GetIsTabOn(who);
        var inks = GetIsOn(who) || isTab ? Looks.Named(isTab ? "TabInks" : "MarkInks") as ResourceDictionary : null;
        Dress(who, inks, isTab);
        // Content that is an element of its own belongs to the row, and takes its colours from there and not from this part of its template. Of a tab only the name does, for its content is the page.
        var own = who.TemplatedParent switch { HeaderedItemsControl of => of.Header, HeaderedContentControl tab => tab.Header, ContentControl of => of.Content, _ => null };
        if (own is FrameworkElement content) Dress(content, inks, isTab);
    }

    private static void Dress(FrameworkElement who, ResourceDictionary? inks, bool isTab)
    {
        var now = who.Resources.MergedDictionaries;
        for (var i = now.Count - 1; i >= 0; i--)
        {
            if (now[i] is not InkSet) continue;
            if (now[i] == inks) return;
            now.RemoveAt(i);
        }
        if (inks != null)
        {
            now.Add(inks);
            if (isTab) Glyph.SetLook(who, GlyphLook.OnTab); else who.SetValue(IsWithinProperty, true);
        }
        else
        {
            who.ClearValue(IsWithinProperty);
            Glyph.EndLook(who, GlyphLook.OnTab);
        }
        // Text without a colour of its own has that of the row, which does not know of the mark.
        var isInked = (bool)who.GetValue(IsInkedProperty);
        if (inks?[Palette.Prefix + Inks[0]] is Brush ink)
        {
            if (Kept.GetInk(who) != null || !isInked && who.ReadLocalValue(TextElement.ForegroundProperty) != DependencyProperty.UnsetValue) return;
            who.SetValue(TextElement.ForegroundProperty, ink);
            who.SetValue(IsInkedProperty, true);
        }
        else if (isInked)
        {
            who.ClearValue(TextElement.ForegroundProperty);
            who.ClearValue(IsInkedProperty);
        }
    }

    private sealed class InkSet : ResourceDictionary { }

    /// <summary>Answers all names of inks with the one of a marked row or of a dark tab, or null when the theme has a pale tint there.</summary>
    internal static ResourceDictionary? InksOf(ResourceDictionary theme, string isStrong, string of)
    {
        if (theme[Palette.Prefix + isStrong] is not true || theme[Palette.Prefix + of] is not Brush ink) return null;
        var all = new InkSet();
        foreach (var name in Inks) all[Palette.Prefix + name] = ink;
        Looks.Double(all);
        return all;
    }
}
