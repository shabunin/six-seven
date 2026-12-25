using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SixSeven.Host;

/// <summary>
/// Colours by their names, for what is made in code: new TextBlock { Text = "…", Ink = Palette.Error }. They are asked for
/// like {DynamicResource} in markup, so they change with the theme.
/// </summary>
internal static class Named
{
    extension(FrameworkElement of)
    {
        /// <summary>The name of the colour of the text.</summary>
        public object Ink { set => of.SetResourceReference(TextElement.ForegroundProperty, value); }
        /// <summary>The name of the colour that it stands on.</summary>
        public object Ground { set => of.SetResourceReference(Panel.BackgroundProperty, value); }
        /// <summary>The name of the colour of its frame.</summary>
        public object Rim { set => of.SetResourceReference(Border.BorderBrushProperty, value); }
        /// <summary>The name of the colour of the lines of a shape.</summary>
        public object Lines { set => of.SetResourceReference(Shape.StrokeProperty, value); }
        /// <summary>The name of the size of its text.</summary>
        public object Letter { set => of.SetResourceReference(TextElement.FontSizeProperty, value); }
        /// <summary>The name of its style, such as that of a heading.</summary>
        public object Look { set => of.SetResourceReference(FrameworkElement.StyleProperty, value); }
    }

    /// <summary>For the setter of a style.</summary>
    internal static DynamicResourceExtension By(object name) => new(name);

    /// <summary>The colour of now, for what is drawn by hand. Who draws has to draw again when the theme changes.</summary>
    internal static Brush Brush(FrameworkElement at, object name) => (Brush)at.FindResource(name);

    // What a row says about itself comes by a binding, and that brings the name.
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(object), typeof(Named), new(null, (o, e) => Set(o, TextElement.ForegroundProperty, e.NewValue)));
    public static object? GetText(DependencyObject of) => of.GetValue(TextProperty);
    public static void SetText(DependencyObject of, object? name) => of.SetValue(TextProperty, name);

    public static readonly DependencyProperty BackProperty = DependencyProperty.RegisterAttached("Back", typeof(object), typeof(Named), new(null, (o, e) => Set(o, Panel.BackgroundProperty, e.NewValue)));
    public static object? GetBack(DependencyObject of) => of.GetValue(BackProperty);
    public static void SetBack(DependencyObject of, object? name) => of.SetValue(BackProperty, name);

    private static void Set(DependencyObject of, DependencyProperty what, object? name)
    {
        if (of is not FrameworkElement e) return;
        if (name == null) e.ClearValue(what); else e.SetResourceReference(what, name);
    }
}
