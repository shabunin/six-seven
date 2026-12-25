using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>
/// The ground of a row in a list. A list can be wider than what is seen of it. Where a theme has round rows, the mark goes over the
/// part that is in sight, so that both of its ends are seen.
/// </summary>
public class RowGround : Border
{
    /// <summary>The rows with something to draw. They have to be drawn again when their list is scrolled to the side.</summary>
    [ThreadStatic] private static List<WeakReference>? _all;
    [ThreadStatic] private static int _limit;
    private bool _isKnown, _isMarked;

    static RowGround() => EventManager.RegisterClassHandler(typeof(ScrollViewer), ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Moved), true);

    protected override void OnRender(DrawingContext dc)
    {
        var round = CornerRadius.TopLeft;
        var (ground, edge, line) = (Background, BorderBrush, BorderThickness.Left);
        _isMarked = round > 0 && !Looks.InCells && (IsSeen(ground) || line > 0 && IsSeen(edge));
        if (!_isMarked) { base.OnRender(dc); return; }
        Remember();
        // The mouse finds the row beside the round ends too.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var (left, right) = (0.0, RenderSize.Width);
        // Only a row that is as wide as the list can lie partly out of sight.
        if (List() is { } list && list.ExtentWidth > list.ViewportWidth + 0.5 && list.ViewportWidth > 2 * round && right + Margin.Left + Margin.Right > list.ExtentWidth - 1)
        {
            left = Math.Max(left, list.HorizontalOffset);
            right = Math.Min(right, list.HorizontalOffset + list.ViewportWidth - Margin.Left - Margin.Right);
        }
        var (wide, high) = (right - left, RenderSize.Height);
        if (wide <= 2 * line || high <= 2 * line) return;
        // As in a usual frame the ground is inside of the line.
        dc.DrawRoundedRectangle(ground, null, new Rect(left + line, line, wide - 2 * line, high - 2 * line), round - line, round - line);
        if (line <= 0 || !IsSeen(edge)) return;
        var pen = new Pen(edge, line);
        if (pen.CanFreeze) pen.Freeze();
        dc.DrawRoundedRectangle(null, pen, new Rect(left + line / 2, line / 2, wide - line, high - line), round, round);
    }

    private static bool IsSeen(Brush? brush) => brush != null && brush is not SolidColorBrush { Color.A: 0 };

    private ScrollViewer? List()
    {
        DependencyObject? up = this;
        while (up != null && up is not ScrollViewer) up = VisualTreeHelper.GetParent(up);
        return up as ScrollViewer;
    }

    private void Remember()
    {
        if (_isKnown) return;
        _isKnown = true;
        _all ??= new List<WeakReference>();
        // Lists make rows and let them go again, so those that are gone are taken out from time to time.
        if (_all.Count >= Math.Max(_limit, 64))
        {
            _all.RemoveAll(w => !w.IsAlive);
            _limit = 2 * _all.Count;
        }
        _all.Add(new WeakReference(this));
    }

    private static void Moved(object sender, ScrollChangedEventArgs e)
    {
        if (_all == null || _all.Count == 0 || e.OriginalSource != sender || e.HorizontalChange == 0 && e.ViewportWidthChange == 0 && e.ExtentWidthChange == 0) return;
        for (var i = _all.Count - 1; i >= 0; i--)
        {
            if (_all[i].Target is RowGround row)
            {
                if (row._isMarked) { if (row.IsDescendantOf((ScrollViewer)sender)) row.InvalidateVisual(); continue; }
                row._isKnown = false;
            }
            _all.RemoveAt(i);
        }
    }
}
