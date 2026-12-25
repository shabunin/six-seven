using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace ScriptStudio;

/// <summary>The place beside the numbers of the lines. A click there makes the script stop at the line.</summary>
internal sealed class BreakMargin(TextEditor editor) : AbstractMargin
{
    private int? _under;

    public Func<IEnumerable<Break>> Breaks { get; set; } = () => [];
    public Action<int> Clicked { get; set; } = _ => { };
    /// <summary>The other button of the mouse: it asks when to stop.</summary>
    public Action<int> Asked { get; set; } = _ => { };
    public int? Here { get; set; }
    public Brush Dot { get; set; } = Brushes.Red;
    public Brush Arrow { get; set; } = Brushes.Orange;
    public Brush Edge { get; set; } = Brushes.Black;
    public Brush Back { get; set; } = Brushes.White;

    protected override Size MeasureOverride(Size available) => new(18, 0);
    protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
    {
        if (oldTextView != null) oldTextView.VisualLinesChanged -= Again;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView != null) newTextView.VisualLinesChanged += Again;
    }
    private void Again(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext d)
    {
        d.DrawRectangle(Back, null, new(RenderSize));
        if (TextView is not { VisualLinesValid: true } view) return;
        var all = Breaks().ToList();
        foreach (var line in view.VisualLines)
        {
            var number = line.FirstDocumentLine.LineNumber;
            var middle = new Point(10, line.VisualTop - view.VerticalOffset + line.Height / 2);
            if (all.FirstOrDefault(b => b.Line == number) is { } b)
            {
                // One that only tells something is a diamond, and one that is off is empty.
                var (fill, pen) = (b.IsOn ? Dot : Brushes.Transparent, new Pen(Dot, 1.3));
                if (b.Message != null)
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open()) { c.BeginFigure(new(middle.X, middle.Y - 5.5), true, true); c.PolyLineTo([new(middle.X + 5.5, middle.Y), new(middle.X, middle.Y + 5.5), new(middle.X - 5.5, middle.Y)], true, true); }
                    d.DrawGeometry(fill, pen, g);
                }
                else d.DrawEllipse(fill, pen, middle, 4.8, 4.8);
                if (b.Condition != null && b.IsOn) { d.DrawRectangle(Back, null, new(middle.X - 2.5, middle.Y - 1.8, 5, 1.2)); d.DrawRectangle(Back, null, new(middle.X - 2.5, middle.Y + .8, 5, 1.2)); }
            }
            else if (_under == number)
            {
                d.PushOpacity(.35);
                d.DrawEllipse(Dot, null, middle, 4.8, 4.8);
                d.Pop();
            }
            if (Here != number) continue;
            var arrow = new StreamGeometry();
            using (var c = arrow.Open()) { c.BeginFigure(new(middle.X - 5, middle.Y - 2), true, true); c.PolyLineTo([new(middle.X, middle.Y - 2), new(middle.X, middle.Y - 5), new(middle.X + 6, middle.Y), new(middle.X, middle.Y + 5), new(middle.X, middle.Y + 2), new(middle.X - 5, middle.Y + 2)], true, true); }
            d.DrawGeometry(Arrow, new Pen(Edge, 1), arrow);
        }
    }

    private int? LineAt(MouseEventArgs e) => TextView.GetVisualLineFromVisualTop(e.GetPosition(TextView).Y + TextView.VerticalOffset)?.FirstDocumentLine.LineNumber;
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = Cursors.Hand; if (LineAt(e) is var l && l != _under) { _under = l; InvalidateVisual(); } }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _under = null; InvalidateVisual(); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; if (LineAt(e) is { } l) Clicked(l); editor.Focus(); }
    // What opens when the button goes down is closed again when it comes up.
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) => e.Handled = true;
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { e.Handled = true; if (LineAt(e) is { } l) Asked(l); }
}
