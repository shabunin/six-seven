using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>
/// How the icons in an element are shown: as they are, in light colours in a dark program, on a row that is marked strongly, on a
/// dark tab, as the lens in a box for a search, or on the title of a window.
/// </summary>
internal enum GlyphLook { Usual, Light, OnMark, OnTab, Lens, OnTop }

/// <summary>
/// An icon. Those of <see cref="Icons"/> have the colours of the theme, and any other picture stays as it is. It grows with the text:
/// who uses it gives the size that it has beside text of the normal size.
/// </summary>
// Trees and tables have very many of these. So they ask for no resources, which would be looked up again whenever a row comes or goes.
public sealed class Glyph : Decorator
{
    private static readonly DependencyProperty LookProperty = DependencyProperty.RegisterAttached("Look", typeof(GlyphLook), typeof(Glyph),
        new FrameworkPropertyMetadata(GlyphLook.Usual, FrameworkPropertyMetadataOptions.Inherits, Changed));
    /// <summary>How all icons in an element are shown.</summary>
    internal static void SetLook(DependencyObject target, GlyphLook value) => target.SetValue(LookProperty, value);
    /// <summary>Takes one look back, and leaves any other as it is.</summary>
    internal static void EndLook(DependencyObject target, GlyphLook value) { if (target.ReadLocalValue(LookProperty) is GlyphLook now && now == value) target.ClearValue(LookProperty); }

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(Glyph), new PropertyMetadata(null, Changed));
    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    static Glyph()
    {
        // A letter in a terminal needs its place, however small the icon is.
        static object Grow(DependencyObject o, object size) => size is not double one || double.IsNaN(one) ? size : Looks.InCells ? Math.Max(10, one) : Math.Round(one * Looks.Scale);
        WidthProperty.OverrideMetadata(typeof(Glyph), new FrameworkPropertyMetadata(null, Grow));
        HeightProperty.OverrideMetadata(typeof(Glyph), new FrameworkPropertyMetadata(null, Grow));
    }

    public Glyph() => Looks.Keep(this, static g =>
    {
        g.CoerceValue(WidthProperty);
        g.CoerceValue(HeightProperty);
        ((Glyph)g).Show();
    });

    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs e) => (target as Glyph)?.Show();

    internal void Show()
    {
        if (Source is not { } image) { Child = null; return; }
        // A terminal has letters for them.
        if (Looks.InCells) { Child = new TextBlock { Text = Icons.Cell(image), VerticalAlignment = VerticalAlignment.Center }; return; }
        var seen = Icons.Seen(image, Marked.IsWithin(this) ? GlyphLook.OnMark : (GlyphLook)GetValue(LookProperty));
        if (Child is Image shown) shown.Source = seen; else Child = new Image { Source = seen };
    }
}
