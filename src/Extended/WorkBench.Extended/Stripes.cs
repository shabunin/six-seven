using System.Windows;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>
/// Slanted stripes over a ground, for a bar that only shows that something goes on. Who shows them moves them to the right by the
/// width of one stripe and the gap after it, and begins again. Without a colour for the stripes nothing is drawn.
/// </summary>
public sealed class Stripes : FrameworkElement
{
    /// <summary>How wide a stripe is, and the gap after it.</summary>
    private const double Wide = 16;

    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(nameof(Background), typeof(Brush), typeof(Stripes), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(Stripes), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>What is seen between the stripes.</summary>
    public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnRender(DrawingContext d)
    {
        var (w, h) = (ActualWidth, ActualHeight);
        if (w <= 0 || h <= 0 || Fill is null or SolidColorBrush { Color.A: 0 }) return;
        // They begin so far to the left that nothing is missing there after the whole way to the right.
        d.DrawRectangle(Background, null, new(-2 * Wide, 0, w + 2 * Wide, h));
        var all = new StreamGeometry();
        using (var to = all.Open())
            for (var x = -2 * Wide - h; x < w; x += 2 * Wide)
            {
                to.BeginFigure(new(x, 0), true, true);
                to.PolyLineTo(new Point[] { new(x + Wide, 0), new(x + Wide + h, h), new(x + h, h) }, false, false);
            }
        all.Freeze();
        d.DrawGeometry(Fill, null, all);
    }
}
