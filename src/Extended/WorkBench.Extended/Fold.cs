using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>The sign before something that opens and closes, such as a row of a tree or a group of rows. It is checked while that is open.</summary>
public class Fold : ToggleButton
{
    static Fold() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Fold), new FrameworkPropertyMetadata(typeof(Fold)));
}

/// <summary>Draws that sign as the theme has it: an angle, a triangle, or a box with a plus.</summary>
// A tree has very many of these, so it asks for no resources: see Glyph.
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class FoldSign : Decorator
{
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(FoldSign), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (o, _) => ((FoldSign)o).ShowCell()));
    public static readonly DependencyProperty IsLitProperty = DependencyProperty.Register(nameof(IsLit), typeof(bool), typeof(FoldSign), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool IsOpen { get => (bool)GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
    /// <summary>The mouse is over it.</summary>
    public bool IsLit { get => (bool)GetValue(IsLitProperty); set => SetValue(IsLitProperty, value); }

    public FoldSign()
    {
        ShowCell();
        if (!Looks.InCells) Looks.Keep(this, static s => { s.InvalidateMeasure(); s.InvalidateVisual(); });
    }

    /// <summary>A terminal has letters for it.</summary>
    private void ShowCell()
    {
        if (Looks.InCells) Child = new Glyph { Source = IsOpen ? Icons.ChevronDown : Icons.ChevronRight, Width = 10, Height = 10 };
    }

    private static double Side => Math.Round(9 * Looks.Scale / 2) * 2 + 1;

    protected override Size MeasureOverride(Size constraint) => Looks.InCells ? base.MeasureOverride(constraint) : new(Side, Side);

    protected override void OnRender(DrawingContext d)
    {
        if (Looks.InCells) return;
        Brush Of(string name) => Looks.Of(this, Marked.IsWithin(this) ? "OnMark" : name) as Brush ?? Brushes.Gray;
        // Whole pixels, for the lines are thin.
        var (left, top, s) = (Math.Floor((ActualWidth - Side) / 2), Math.Floor((ActualHeight - Side) / 2), Side);
        var middle = Math.Floor(s / 2);
        var ink = Of(IsLit ? "AccentLine" : "Dim");
        switch (Looks.Named("FoldForm") as FoldForm? ?? FoldForm.Chevron)
        {
            case FoldForm.Box:
                var paper = Marked.IsWithin(this) ? null : Looks.Of(this, "Field") as Brush;
                d.DrawRectangle(paper, new Pen(Of("EdgeStrong"), 1), new(left + 0.5, top + 0.5, s - 1, s - 1));
                d.DrawRectangle(Of("Text"), null, new(left + 2, top + middle, s - 4, 1));
                if (!IsOpen) d.DrawRectangle(Of("Text"), null, new(left + middle, top + 2, 1, s - 4));
                break;
            case FoldForm.Triangle:
                var t = s * 0.36;
                d.DrawGeometry(ink, null, IsOpen ? Shape(true, (left + middle - t + 0.5, top + s * 0.28), (left + middle + t + 0.5, top + s * 0.28), (left + middle + 0.5, top + s * 0.78)) : Shape(true, (left + s * 0.28, top + middle - t + 0.5), (left + s * 0.78, top + middle + 0.5), (left + s * 0.28, top + middle + t + 0.5)));
                break;
            default:
                var (a, b) = (s * 0.3, s * 0.4);
                var pen = new Pen(ink, 1.25 * Looks.Scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                var (x, y) = (left + s / 2, top + s / 2);
                d.DrawGeometry(null, pen, IsOpen ? Shape(false, (x - b, y - a / 2), (x, y + a), (x + b, y - a / 2)) : Shape(false, (x - a / 2, y - b), (x + a, y), (x - a / 2, y + b)));
                break;
        }
        // The mouse has to find it between the lines too.
        d.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));
    }

    private static StreamGeometry Shape(bool isFilled, (double X, double Y) a, (double X, double Y) b, (double X, double Y) c)
    {
        var g = new StreamGeometry();
        using (var to = g.Open())
        {
            to.BeginFigure(new(a.X, a.Y), isFilled, isFilled);
            to.LineTo(new(b.X, b.Y), true, false);
            to.LineTo(new(c.X, c.Y), true, false);
        }
        g.Freeze();
        return g;
    }
}
