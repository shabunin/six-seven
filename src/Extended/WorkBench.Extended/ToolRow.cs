using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace WorkBench.Extended;

/// <summary>
/// The buttons and fields of a toolbar side by side. What is docked to the right stands at its end, as in a DockPanel. Where the room is
/// short, a box with a MaxWidth gets narrower first, down to its MinWidth, and so does a text that may be cut off. Then the rest goes into a
/// second row, and nothing is out of reach in a narrow panel.
/// </summary>
public class ToolRow : Panel
{
    /// <summary>One thing in the row: how wide it is at least, how wide it likes to be, and how wide it is.</summary>
    private sealed class Part
    {
        public UIElement What = null!;
        public double Least, Wish, Width;
        public bool IsAtEnd;
    }

    private readonly List<(Part[] Parts, double Height)> _rows = new();

    protected override Size MeasureOverride(Size room)
    {
        _rows.Clear();
        List<Part> first = new(), last = new();
        foreach (UIElement what in InternalChildren)
        {
            if (what == null || what.Visibility == Visibility.Collapsed) continue;
            what.Measure(new Size(double.PositiveInfinity, room.Height));
            var part = new Part { What = what, IsAtEnd = DockPanel.GetDock(what) == Dock.Right };
            part.Least = part.Wish = what.DesiredSize.Width;
            if (what is FrameworkElement e && double.IsNaN(e.Width))
            {
                var around = e.Margin.Left + e.Margin.Right;
                // Words that may be cut off are as wide as they are, and a box is as wide as it may be.
                if (what is TextBlock text) { if (text.TextTrimming != TextTrimming.None) part.Least = Math.Min(part.Wish, e.MinWidth + around); }
                else if (e.HorizontalAlignment == HorizontalAlignment.Stretch && !double.IsInfinity(e.MaxWidth) && e.MaxWidth > e.MinWidth) (part.Wish, part.Least) = (e.MaxWidth + around, e.MinWidth + around);
            }
            if (part.IsAtEnd) last.Insert(0, part); else first.Add(part);
        }
        var all = first.Concat(last).ToArray();
        var end = last.Sum(p => p.Least);
        var size = new Size();
        var (from, taken) = (0, 0.0);
        for (var i = 0; i <= all.Length; i++)
        {
            // What stands at the end stays together as long as one row has room for it.
            var need = i == all.Length ? 0 : i == first.Count && end <= room.Width ? end : all[i].Least;
            if (i < all.Length && (i == from || taken + need <= room.Width + 0.01)) { taken += all[i].Least; continue; }
            if (i > from) Close(all.Skip(from).Take(i - from).ToArray(), taken);
            if (i < all.Length) (from, taken) = (i, all[i].Least);
        }
        return size;

        void Close(Part[] row, double least)
        {
            // The rest of the room goes to those that like to be wider, to each the same part of what it lacks.
            var lack = row.Sum(p => p.Wish - p.Least);
            var part = lack <= 0 ? 0 : double.IsInfinity(room.Width) ? 1 : Math.Max(0, Math.Min(1, (room.Width - least) / lack));
            foreach (var p in row)
            {
                p.Width = p.Least + (p.Wish - p.Least) * part;
                // A terminal has whole letters only.
                if (Looks.InCells && part < 1) p.Width = Math.Floor(p.Width / 8) * 8;
                // What has got all the room that it asked for has been measured without a limit. With one it could not tell that it needs more later.
                if (p.Width != p.What.DesiredSize.Width) p.What.Measure(new Size(p.Width, room.Height));
            }
            var height = row.Max(p => p.What.DesiredSize.Height);
            _rows.Add((row, height));
            size = new Size(Math.Max(size.Width, row.Sum(p => p.Width)), size.Height + height);
        }
    }

    protected override Size ArrangeOverride(Size room)
    {
        var y = 0.0;
        foreach (var (parts, height) in _rows)
        {
            var x = 0.0;
            var end = room.Width - parts.Where(p => p.IsAtEnd).Sum(p => p.Width);
            foreach (var p in parts)
            {
                if (p.IsAtEnd && end > x) x = end;
                p.What.Arrange(new Rect(x, y, p.Width, height));
                x += p.Width;
                if (p.IsAtEnd) end = 0;
            }
            y += height;
        }
        return new Size(room.Width, Math.Max(y, room.Height));
    }
}
