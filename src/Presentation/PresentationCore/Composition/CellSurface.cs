#nullable enable
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Portable.Fonts;
using Portable.Windows;
using SkiaSharp;

namespace Portable.Composition;

/// <summary>
/// Draws into the cells of a terminal. Letters stay letters, what is filled becomes the ground of the cells, thin lines become
/// those of a box, small shapes a sign that looks like them, and everything else is put together of quarters of cells.
/// </summary>
internal sealed class CellSurface(CellSheet sheet) : Surface
{
    private readonly record struct Level(Matrix Matrix, Box Clip, double Opacity, Options Options);

    private readonly Stack<Level> _levels = [];
    private Matrix _matrix = Matrix.Identity;
    private Box _clip = sheet.Bounds;
    private double _opacity = 1;
    private Options _options;
    private int _step, _nested;
    // Lines between two rows. Whether there is room for them is known when all is drawn.
    private readonly List<(int Row, int From, int To, SKColor Color, int Step)> _between = [];

    private static bool IsThin(double cells) => cells < .5;

    private SKColor Seen(SKColor c, bool exact = false)
    {
        if (!exact) c = Cells.ColorOf(c);
        return _opacity >= 1 ? c : c.WithAlpha((byte)Math.Round(c.Alpha * _opacity));
    }

    public void Clear(SKColor c) => Fill(new Rect(0, 0, sheet.Width, sheet.Height), c);

    // Fills and lines, in cells.

    private static int Round(double v) => (int)Math.Floor(Math.Clamp(v, -1e6, 1e6) + .5);

    private Rect Place(Rect r)
    {
        r.Transform(_matrix);
        return r;
    }

    private void Fill(Rect cells, SKColor c)
    {
        c = Seen(c);
        if (c.Alpha == 0 || cells.IsEmpty) return;
        if (IsThin(cells.Height) && Round(cells.Top) == Round(cells.Bottom) || IsThin(cells.Height) && cells.Width >= 3) { Across(cells.Left, cells.Right, (cells.Top + cells.Bottom) / 2, c); return; }
        if (IsThin(cells.Width) && (Round(cells.Left) == Round(cells.Right) || cells.Height >= 2)) { Down(cells.Top, cells.Bottom, (cells.Left + cells.Right) / 2, c); return; }
        var step = ++_step;
        for (var y = Math.Max(Round(cells.Top), _clip.Top); y < Math.Min(Round(cells.Bottom), _clip.Bottom); y++)
            for (var x = Math.Max(Round(cells.Left), _clip.Left); x < Math.Min(Round(cells.Right), _clip.Right); x++) sheet.Fill(x, y, c, step);
    }

    /// <summary>A line from the left to the right. One below letters belongs to them, and one between two rows needs a free one.</summary>
    private void Across(double from, double to, double at, SKColor c, bool isEdge = false)
    {
        // One point of 16 is little: a whole sign for it has to be fainter.
        if (!isEdge) c = c.WithAlpha((byte)(c.Alpha * .55));
        int x0 = Round(from), x1 = Round(to), row = (int)Math.Floor(at);
        if (x1 <= x0 || row < _clip.Top - 1 || row > _clip.Bottom) return;
        var part = at - row;
        if (!isEdge && part is < .08 or > .93)
        {
            if (part < .5) row--;
            _between.Add((row, Math.Max(x0, _clip.Left), Math.Min(x1, _clip.Right), c, ++_step));
            return;
        }
        if (row < _clip.Top || row >= _clip.Bottom) return;
        for (var x = Math.Max(x0, _clip.Left); x < Math.Min(x1, _clip.Right); x++)
        {
            ref var cell = ref sheet[x, row];
            if (!isEdge && part > .72)
            {
                cell.Look |= CellLook.Underlined;
                if (cell.Sign == 0) cell.Ink = c;
            }
            else if (cell.Sign is not 0 and not ' ' && !isEdge) { if (part is > .35 and < .7) cell.Look |= CellLook.Struck; }
            else (cell.Lines, cell.Ink, cell.Sign) = ((byte)(cell.Lines | (isEdge && x == x0 ? 2 : isEdge && x == x1 - 1 ? 1 : 3)), CellSheet.Over(cell.Ground, c), 0);
        }
    }

    private void Down(double from, double to, double at, SKColor c, bool isEdge = false)
    {
        int y0 = Round(from), y1 = Round(to), column = (int)Math.Floor(at);
        // A short one is a caret or the edge of something in a table.
        if (y1 - y0 < 2 || column < _clip.Left || column >= _clip.Right) return;
        for (var y = Math.Max(y0, _clip.Top); y < Math.Min(y1, _clip.Bottom); y++)
        {
            ref var cell = ref sheet[column, y];
            if (cell.Sign is not 0 and not ' ' && !isEdge) continue;
            (cell.Lines, cell.Ink, cell.Sign) = ((byte)(cell.Lines | (isEdge && y == y0 ? 8 : isEdge && y == y1 - 1 ? 4 : 12)), CellSheet.Over(cell.Ground, c), 0);
        }
    }

    private void Box(Rect cells, SKColor c)
    {
        c = Seen(c);
        int left = (int)Math.Floor(cells.Left + .01), right = (int)Math.Ceiling(cells.Right - .01), top = (int)Math.Floor(cells.Top + .01), bottom = (int)Math.Ceiling(cells.Bottom - .01);
        // There is no room for a box around one row.
        if (c.Alpha == 0 || right - left < 2 || bottom - top < 2) return;
        Across(left, right, top + .5, c, true);
        Across(left, right, bottom - .5, c, true);
        Down(top, bottom, left + .5, c, true);
        Down(top, bottom, right - .5, c, true);
    }

    /// <summary>The lines between rows go where nothing else is.</summary>
    public void Finish()
    {
        // The line under a row of a table comes in pieces, one for every cell: it is one line, and has room nowhere or everywhere.
        _between.Sort(static (a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.From.CompareTo(b.From));
        for (var i = _between.Count - 1; i > 0; i--)
        {
            var (a, b) = (_between[i - 1], _between[i]);
            if (a.Row != b.Row || b.From > a.To + 1) continue;
            _between[i - 1] = a with { To = Math.Max(a.To, b.To), Step = Math.Max(a.Step, b.Step) };
            _between.RemoveAt(i);
        }
        foreach (var (row, from, to, c, step) in _between)
            foreach (var (y, sign) in new[] { (row, '▁'), (row + 1, '▔') })
            {
                if (y < 0 || y >= sheet.Height || to - from < 2) continue;
                var free = true;
                for (var x = from; x < to && free; x++)
                {
                    ref var cell = ref sheet[x, y];
                    free = cell.Covered <= step && cell.Lines == 0 && cell.Sign is 0 or ' ' && (cell.Look & CellLook.Tail) == 0;
                }
                if (!free) continue;
                for (var x = from; x < to; x++) (sheet[x, y].Sign, sheet[x, y].Ink) = (sign, CellSheet.Over(sheet[x, y].Ground, c));
                break;
            }
    }

    /// <summary>The colour that stands for the brush. Null for none, and for one that has no colour of its own.</summary>
    private static SKColor? ColorOf(Brush? brush)
    {
        switch (brush)
        {
            case SolidBrush s: return s.Color.Alpha == 0 ? null : s.Color;
            case GradientBrush { Single: { } c } g: return c.WithAlpha((byte)Math.Round(c.Alpha * g.Opacity));
            case GradientBrush { Opacity: > 0 } g:
            {
                using var b = new SKBitmap(new SKImageInfo(8, 8));
                using var canvas = new SKCanvas(b);
                using var p = new SKPaint { Shader = g.ShaderFor(new(0, 0, 8, 8)), Color = SKColors.Black.WithAlpha((byte)Math.Round(255 * g.Opacity)) };
                if (p.Shader == null) return null;
                canvas.DrawRect(0, 0, 8, 8, p);
                return Mean(b.GetPixelSpan(), 8, 0, 0, 8, 8);
            }
            default: return null;
        }
    }

    /// <summary>The mean of points whose colours are multiplied with their alpha already.</summary>
    private static SKColor Mean(ReadOnlySpan<byte> bytes, int width, int left, int top, int w, int h)
    {
        int r = 0, g = 0, b = 0, a = 0;
        for (var y = top; y < top + h; y++)
            for (var x = left; x < left + w; x++)
            {
                var at = (y * width + x) * 4;
                (b, g, r, a) = (b + bytes[at], g + bytes[at + 1], r + bytes[at + 2], a + bytes[at + 3]);
            }
        if (a == 0) return SKColors.Transparent;
        byte Part(int v) => (byte)Math.Min(255, v * 255 / a);
        return new(Part(r), Part(g), Part(b), (byte)(a / (w * h)));
    }

    // Shapes.

    private static bool IsThin(Pen pen, Matrix m) => IsThin(pen.Nib.Thickness * Math.Abs(m.M22)) && IsThin(pen.Nib.Thickness * Math.Abs(m.M11)) || pen.Nib.Thickness <= 2;
    private bool IsUpright => Math.Abs(_matrix.M12) < 1e-6 && Math.Abs(_matrix.M21) < 1e-6;

    public override void Line(Point a, Point b, Pen pen)
    {
        if (pen.Nib.Thickness == 0 || ColorOf(pen.Brush) is not { } c) return;
        Point p = _matrix.Transform(a), q = _matrix.Transform(b);
        var half = new Vector(pen.Nib.Thickness * Math.Abs(_matrix.M11) / 2, pen.Nib.Thickness * Math.Abs(_matrix.M22) / 2);
        if (Math.Abs(p.Y - q.Y) < .02) Fill(new Rect(new Point(Math.Min(p.X, q.X), p.Y - half.Y), new Point(Math.Max(p.X, q.X), p.Y + half.Y)), c);
        else if (Math.Abs(p.X - q.X) < .02) Fill(new Rect(new Point(p.X - half.X, Math.Min(p.Y, q.Y)), new Point(p.X + half.X, Math.Max(p.Y, q.Y))), c);
        else
        {
            using var path = new SKPath();
            path.MoveTo((float)a.X, (float)a.Y);
            path.LineTo((float)b.X, (float)b.Y);
            Dots(path, pen, c);
        }
    }

    public override void Rectangle(Rect r, double radiusX, double radiusY, Brush? fill, Pen? pen)
    {
        if (r.IsEmpty || double.IsNaN(r.Width + r.Height + r.X + r.Y)) return;
        if (!IsUpright) { Geometry(Outline.Rectangle(r, radiusX, radiusY).Fill(), fill, pen); return; }
        var cells = Place(r);
        if (fill is TileBrush) Paint(r, null, fill);
        else if (fill is GradientBrush { Single: null } && cells.Width * cells.Height > 4) Paint(r, null, fill);
        else if (ColorOf(fill) is { } c)
        {
            // A dot or a pill: as a ground it would be a block.
            if (radiusX > 0 && cells.Width <= 2.6 && cells.Height <= 1.1 && radiusX >= r.Width / 2 - .5) Sign(Outline.Rectangle(r, radiusX, radiusY).Fill(), c);
            else Fill(cells, c);
        }
        if (pen == null || pen.Nib.Thickness == 0 || ColorOf(pen.Brush) is not { } line) return;
        if (IsThin(pen, _matrix))
        {
            if (!pen.Nib.HasDashes) Box(cells, line);
            return;
        }
        double x = pen.Nib.Thickness / 2, y = x;
        foreach (var side in new[] { new Rect(r.X - x, r.Y - y, r.Width + 2 * x, 2 * y), new(r.X - x, r.Bottom - y, r.Width + 2 * x, 2 * y), new(r.X - x, r.Y + y, 2 * x, Math.Max(0, r.Height - 2 * y)), new(r.Right - x, r.Y + y, 2 * x, Math.Max(0, r.Height - 2 * y)) })
            Fill(Place(side), line);
    }

    public override void Ellipse(Point center, double radiusX, double radiusY, Brush? fill, Pen? pen)
    {
        if (double.IsNaN(radiusX + radiusY)) return;
        using var path = new SKPath();
        path.AddOval(new((float)(center.X - Math.Abs(radiusX)), (float)(center.Y - Math.Abs(radiusY)), (float)(center.X + Math.Abs(radiusX)), (float)(center.Y + Math.Abs(radiusY))));
        Geometry(path, fill, pen);
    }

    public override void Geometry(Geometry g, Brush? fill, Pen? pen)
    {
        if (fill != null && g.Fill is var f && f.IsRect && IsUpright) { Rectangle(D(f.Bounds), 0, 0, fill, pen); return; }
        Geometry(g.Fill, fill, null);
        if (pen?.Brush != null) Geometry(g.Stroke, null, pen);
    }

    private static Rect D(SKRect r) => new(r.Left, r.Top, Math.Max(r.Width, 0), Math.Max(r.Height, 0));

    private void Geometry(SKPath path, Brush? fill, Pen? pen)
    {
        if (path.IsEmpty) return;
        var cells = Place(D(path.TightBounds));
        var small = cells.Width <= 2.1 && cells.Height <= 1.1;
        if (fill != null)
        {
            if (small) { if (ColorOf(fill) is { } c) Sign(path, c); }
            else Paint(D(path.TightBounds), path, fill);
        }
        if (pen == null || pen.Nib.Thickness == 0 || ColorOf(pen.Brush) is not { } line) return;
        if (small)
        {
            using var wide = pen.Nib.Widen(path);
            Sign(wide, line);
        }
        else if (Straight(path) is { } lines && IsUpright) foreach (var (a, b) in lines) Line(a, b, pen);
        else if (IsThin(pen, _matrix)) Dots(path, pen, line);
        else
        {
            using var wide = pen.Nib.Widen(path);
            Paint(D(wide.TightBounds), wide, pen.Brush!);
        }
    }

    /// <summary>The pieces of a path that has only lines across and down; null for any other.</summary>
    private static List<(Point, Point)>? Straight(SKPath path)
    {
        var all = new List<(Point, Point)>();
        foreach (var f in Outline.Of(path).Figures)
        {
            var at = f.Start;
            foreach (var p in f.Pieces)
            {
                if (p.IsCurve || Math.Abs(p.P1.X - at.X) > .01 && Math.Abs(p.P1.Y - at.Y) > .01) return null;
                all.Add((at, p.P1));
                at = p.P1;
            }
            if (f.IsClosed && at != f.Start)
            {
                if (Math.Abs(f.Start.X - at.X) > .01 && Math.Abs(f.Start.Y - at.Y) > .01) return null;
                all.Add((at, f.Start));
            }
        }
        return all;
    }

    // Small shapes are known by what they look like: both are drawn 8 points wide and high and compared.

    private static readonly (char Sign, ulong Look)[] Known = [.. Templates()];

    private static IEnumerable<(char, ulong)> Templates()
    {
        (char Sign, string Path, float Pen)[] all =
        [
            ('▾', "M0,0 8,0 4,8Z", 0), ('▴', "M0,8 8,8 4,0Z", 0), ('▸', "M0,0 8,4 0,8Z", 0), ('◂', "M8,0 0,4 8,8Z", 0),
            ('▾', "M1,1 4,7 7,1", 1.6f), ('▴', "M1,7 4,1 7,7", 1.6f), ('▸', "M1,1 7,4 1,7", 1.6f), ('◂', "M7,1 1,4 7,7", 1.6f),
            ('◢', "M8,0 8,8 0,8Z", 0), ('●', "M0,4 A4,4 0 1 1 8,4 A4,4 0 1 1 0,4Z", 0), ('○', "M.8,4 A3.2,3.2 0 1 1 7.2,4 A3.2,3.2 0 1 1 .8,4Z", 1.4f),
            ('■', "M0,0H8V8H0Z", 0), ('□', "M.7,.7H7.3V7.3H.7Z", 1.4f), ('✓', "M.8,4 3,7 7.2,1", 1.6f), ('✕', "M.8,.8 7.2,7.2 M7.2,.8 .8,7.2", 1.6f), ('+', "M4,0V8 M0,4H8", 1.6f), ('◆', "M4,0 8,4 4,8 0,4Z", 0),
        ];
        foreach (var (sign, d, pen) in all)
        {
            using var path = SKPath.ParseSvgPathData(d);
            using var paint = new SKPaint { Style = pen > 0 ? SKPaintStyle.Stroke : SKPaintStyle.Fill, StrokeWidth = pen };
            using var shape = paint.GetFillPath(path) ?? new SKPath(path);
            yield return (sign, LookOf(shape));
        }
    }

    /// <summary>Which of 8 by 8 points the shape covers, when it is made as large as they are.</summary>
    private static ulong LookOf(SKPath path)
    {
        var b = path.TightBounds;
        using var bitmap = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Alpha8, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale(8 / Math.Max(b.Width, .01f), 8 / Math.Max(b.Height, .01f));
        canvas.Translate(-b.Left, -b.Top);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawPath(path, paint);
        canvas.Flush();
        ulong look = 0;
        var points = bitmap.GetPixelSpan();
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                if (points[y * bitmap.RowBytes + x] > 110) look |= 1ul << y * 8 + x;
        return look;
    }

    private void Sign(SKPath path, SKColor c)
    {
        c = Seen(c);
        using var shape = new SKPath(path);
        shape.Transform(SkiaSurface.Of(_matrix));
        var b = shape.TightBounds;
        if (c.Alpha < 24 || shape.IsEmpty) return;
        int x = (int)Math.Floor(b.MidX), y = (int)Math.Floor(b.MidY);
        if (!_clip.Has(x, y)) return;
        double w = b.Width * Cells.Width, h = b.Height * Cells.Height;
        if (w < 1.5 && h < 1.5) return;
        var sign = '▪';
        if (h * 3.5 < w) sign = '─';
        else if (w * 3.5 < h) sign = '│';
        else
        {
            var look = LookOf(shape);
            var least = 20;
            foreach (var (s, l) in Known)
                if (System.Numerics.BitOperations.PopCount(look ^ l) is var n && n < least) (least, sign) = (n, s);
        }
        // Of a sign made of several shapes the first one stays, unless it is only the frame around the others.
        if (sheet[x, y].Sign is not 0 and not ' ' and not '□' and not '○' && sign == '▪') return;
        sheet.Write(x, y, sign, 1, c);
    }

    // Everything else.

    private const int Across4 = 4, Down8 = 8;

    /// <summary>Draws with Skia, 4 by 8 points for every cell, and hands over the cells and the points.</summary>
    private (Box Cells, SKBitmap Points)? Raster(Rect bounds, Action<SkiaSurface, SKCanvas> draw)
    {
        var r = Place(bounds);
        if (r.IsEmpty) return null;
        var to = new Box(Math.Max((int)Math.Floor(r.Left + .02), _clip.Left), Math.Max((int)Math.Floor(r.Top + .02), _clip.Top), Math.Min((int)Math.Ceiling(r.Right - .02), _clip.Right), Math.Min((int)Math.Ceiling(r.Bottom - .02), _clip.Bottom));
        if (to.Width <= 0 || to.Height <= 0) return null;
        var bitmap = new SKBitmap(new SKImageInfo(to.Width * Across4, to.Height * Down8, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(Across4, Down8);
        canvas.Translate(-to.Left, -to.Top);
        canvas.Concat(SkiaSurface.Of(_matrix));
        draw(new SkiaSurface(canvas, false), canvas);
        canvas.Flush();
        return (to, bitmap);
    }

    private void Paint(Rect bounds, SKPath? path, Brush brush)
    {
        if (brush is TileBrush { Content: { } content, Tile: TileMode.None } tile && IsUpright && _nested < 8 && (path == null || path.IsRect))
        {
            // One picture only: it is drawn itself, so the letters in it stay letters.
            if (!tile.Map(bounds, out var toViewport, out var viewport, out var toWorld)) return;
            PushClip(bounds);
            _opacity *= tile.Opacity;
            PushTransform(toWorld);
            PushClip(viewport);
            PushTransform(toViewport);
            _nested++;
            switch (content)
            {
                case ImageSource i: Image(i, i.Drawing is { } inner ? Bounder.Of(inner) : new(i.Size)); break;
                case Drawing d: d.Draw(this); break;
                case Visual2D v: v.DrawInside(this); break;
            }
            _nested--;
            for (var i = 0; i < 4; i++) Pop();
            return;
        }
        if (brush.Opacity <= 0) return;
        using var shape = path == null ? new SKPath() : new SKPath(path);
        if (path == null) shape.AddRect(new((float)bounds.Left, (float)bounds.Top, (float)bounds.Right, (float)bounds.Bottom));
        if (Raster(bounds, (s, _) => s.Fill(shape, brush)) is not var (to, points)) return;
        using (points) Lay(to, points, false);
    }

    private static readonly int[] Quarters = [' ', '▘', '▝', '▀', '▖', '▌', '▞', '▛', '▗', '▚', '▐', '▜', '▄', '▙', '▟', '█'];

    private static double Far(SKColor a, SKColor b) => (a.Red - b.Red) * (a.Red - b.Red) + (a.Green - b.Green) * (a.Green - b.Green) + (a.Blue - b.Blue) * (a.Blue - b.Blue);

    /// <summary>Puts points on cells: each gets two colours at most, and the quarters that have the second.</summary>
    private void Lay(Box to, SKBitmap points, bool exact)
    {
        var bytes = points.GetPixelSpan();
        Span<SKColor> four = stackalloc SKColor[4];
        Span<int> alphas = stackalloc int[4];
        var step = ++_step;
        for (var y = to.Top; y < to.Bottom; y++)
            for (var x = to.Left; x < to.Right; x++)
            {
                ref var cell = ref sheet[x, y];
                int most = 0, least = 255;
                for (var q = 0; q < 4; q++)
                {
                    var c = Seen(Mean(bytes, points.Width, (x - to.Left) * Across4 + q % 2 * 2, (y - to.Top) * Down8 + q / 2 * 4, 2, 4), exact);
                    alphas[q] = c.Alpha;
                    (most, least) = (Math.Max(most, c.Alpha), Math.Min(least, c.Alpha));
                    four[q] = CellSheet.Over(cell.Ground, c);
                }
                if (most < 12) continue;
                SKColor MeanOf(Span<SKColor> all, int which)
                {
                    int r = 0, g = 0, b = 0, a = 0, n = 0;
                    for (var q = 0; q < 4; q++)
                        if ((which >> q & 1) != 0) (r, g, b, a, n) = (r + all[q].Red, g + all[q].Green, b + all[q].Blue, a + all[q].Alpha, n + 1);
                    return n == 0 ? default : new((byte)(r / n), (byte)(g / n), (byte)(b / n), (byte)(a / n));
                }
                var (best, error) = (0, double.MaxValue);
                for (var which = 0; which < 8; which++)
                {
                    SKColor inside = MeanOf(four, which), outside = MeanOf(four, 15 & ~which);
                    double sum = which == 0 ? 2400 : 0;
                    for (var q = 0; q < 4; q++) sum += Far(four[q], (which >> q & 1) != 0 ? inside : outside);
                    if (which == 0) sum -= 2400;
                    if (sum + (which == 0 ? 0 : 1500) < error) (best, error) = (which, sum + (which == 0 ? 0 : 1500));
                }
                if (best == 0)
                {
                    // Letters stay readable through what is mostly not there.
                    if (cell.Sign is not 0 and not ' ' && least < 128) { cell.Ground = MeanOf(four, 15); continue; }
                    var all = MeanOf(four, 15);
                    sheet.Fill(x, y, all, step);
                    continue;
                }
                // What lies lower is the ground.
                var rest = 15 & ~best;
                int AlphaOf(Span<int> a, int which) { int s = 0, n = 0; for (var q = 0; q < 4; q++) if ((which >> q & 1) != 0) (s, n) = (s + a[q], n + 1); return s / n; }
                if (AlphaOf(alphas, best) < AlphaOf(alphas, rest)) (best, rest) = (rest, best);
                SKColor ink = MeanOf(four, best), ground = MeanOf(four, rest);
                if (cell.Sign is not 0 and not ' ' && most < 128) continue;
                sheet.Write(x, y, Quarters[best], 1, ink);
                (cell.Ground, cell.Covered) = (ground, step);
            }
    }

    /// <summary>A line that is neither across nor down, out of the dots of Braille: there are 2 by 4 in a cell.</summary>
    private void Dots(SKPath path, Pen pen, SKColor c)
    {
        c = Seen(c);
        if (c.Alpha < 24) return;
        using var on = new SKPath(path);
        on.Transform(SkiaSurface.Of(_matrix));
        var b = D(on.Bounds);
        b.Inflate(.5, .25);
        var (matrix, opacity) = (_matrix, _opacity);
        _matrix = Matrix.Identity;
        var drawn = Raster(b, (_, canvas) =>
        {
            using var paint = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 0 };
            pen.Nib.Set(paint);
            using var dots = new SKPath(on);
            // As wide as one dot, which is as high as it is wide.
            dots.Transform(SKMatrix.CreateScale(Across4, Down8));
            canvas.ResetMatrix();
            canvas.Translate(-Math.Max((float)Math.Floor(b.Left + .02), _clip.Left) * Across4, -Math.Max((float)Math.Floor(b.Top + .02), _clip.Top) * Down8);
            (paint.StrokeWidth, paint.PathEffect) = (2, null);
            canvas.DrawPath(dots, paint);
        });
        _matrix = matrix;
        if (drawn is not var (to, points)) return;
        using (points)
        {
            var bytes = points.GetPixelSpan();
            for (var y = to.Top; y < to.Bottom; y++)
                for (var x = to.Left; x < to.Right; x++)
                {
                    var bits = 0;
                    for (var d = 0; d < 8; d++)
                    {
                        int dx = d % 2, dy = d / 2;
                        if (Mean(bytes, points.Width, (x - to.Left) * Across4 + dx * 2, (y - to.Top) * Down8 + dy * 2, 2, 2).Alpha > 120) bits |= dy == 3 ? dx == 0 ? 0x40 : 0x80 : 1 << dy + 3 * dx;
                    }
                    if (bits == 0) continue;
                    ref var cell = ref sheet[x, y];
                    if (cell.Sign is >= 0x2800 and < 0x2900) bits |= cell.Sign - 0x2800;
                    else if (cell.Sign is not 0 and not ' ') continue;
                    sheet.Write(x, y, 0x2800 + bits, 1, c);
                }
        }
    }

    public override void Image(ImageSource image, Rect to)
    {
        if (to.IsEmpty || to.Width <= 0 || to.Height <= 0) return;
        var cells = Place(to);
        if (image.Live is { } live)
        {
            if (live.Cells is not { } its) return;
            var (left, top, step) = (Round(cells.Left), Round(cells.Top), ++_step);
            var part = new Box(Math.Max(left, _clip.Left), Math.Max(top, _clip.Top), Math.Min(Round(cells.Right), _clip.Right), Math.Min(Round(cells.Bottom), _clip.Bottom));
            sheet.Put(its, left, top, part);
            for (var y = Math.Max(part.Top, 0); y < Math.Min(part.Bottom, sheet.Height); y++)
                for (var x = Math.Max(part.Left, 0); x < Math.Min(part.Right, sheet.Width); x++) sheet[x, y].Covered = step;
            return;
        }
        if (image.Drawing is { } drawing && (cells.Width > 6 || cells.Height > 3))
        {
            var from = Bounder.Of(drawing);
            if (from.IsEmpty || from.Width <= 0 || from.Height <= 0) return;
            PushTransform(TileBrush.Fit(to, from, Stretch.Fill, AlignmentX.Left, AlignmentY.Top));
            drawing.Draw(this);
            Pop();
            return;
        }
        if (Raster(to, (s, _) => s.Image(image, to)) is not var (box, points)) return;
        using (points)
        {
            // Small dark signs are turned around with the letters, or nobody would see them.
            var mean = Mean(points.GetPixelSpan(), points.Width, 0, 0, points.Width, points.Height);
            var dark = cells.Width <= 6 && cells.Height <= 3 && Math.Max(mean.Red, Math.Max(mean.Green, mean.Blue)) < 90;
            Lay(box, points, !dark);
        }
    }

    public override void Glyphs(GlyphRun run, Brush brush)
    {
        if (run.Cut is not { } cut || run.Count == 0 || !(run.Size > 0)) return;
        var ink = Seen(ColorOf(brush) ?? (brush.Opacity > 0 ? new SKColor(0x80, 0x80, 0x80) : SKColors.Transparent));
        if (ink.Alpha == 0) return;
        var look = (cut.Bold || cut.Face.Weight >= 600 ? CellLook.Bold : 0) | (cut.Oblique || cut.Face.IsItalic ? CellLook.Italic : 0);
        var at = _matrix.Transform(run.Origin);
        // Turned text goes down one letter a row.
        var isDown = Math.Abs(_matrix.M12) > Math.Abs(_matrix.M11) * 2;
        var isEven = !isDown && Math.Abs(_matrix.M11 * Cells.Width - 1) < .02 && Math.Abs(run.Size - Cells.FontSize) < .1;
        int row = isDown ? (int)Math.Floor(at.Y) : Round(at.Y - .75), column = Round(at.X), next = column;
        var last = -1;
        for (var i = 0; i < run.Count; i++)
        {
            var (glyph, offset) = run[i];
            var sign = CellFont.CharacterOf(glyph);
            var width = Cells.WidthOf(sign);
            int x = isDown ? column : isEven ? Round(at.X + offset.X / Cells.Width) : next, y = isDown ? row + (_matrix.M12 < 0 ? -i : i) : row;
            next = x + width;
            if (sign < ' ' || sign is >= 0x7F and < 0xA0) continue;
            if (width == 0)
            {
                if (last >= 0 && _clip.Has(last, y) && sign is not (0x200B or 0x200C or 0x200D or 0xFEFF) && sheet[last, y].Mark == 0) sheet[last, y].Mark = sign;
                continue;
            }
            last = x;
            if (!_clip.Has(x, y) || width == 2 && !_clip.Has(x + 1, y)) continue;
            // Signs of fonts that only their app knows.
            if (sign is >= 0xE000 and < 0xF900 or 0xFFFD) sign = '◆';
            var under = sheet[x, y].Look & CellLook.Underlined;
            sheet.Write(x, y, sign == 0xA0 ? ' ' : sign, width, ink, look | under);
        }
    }

    // Levels.

    private void Push() => _levels.Push(new(_matrix, _clip, _opacity, _options));
    protected override void PushNothing() => Push();
    public override void PushOptions(Options o)
    {
        Push();
        _options = o.Over(_options);
    }
    public override void PushTransform(Matrix m)
    {
        Push();
        _matrix.Prepend(m);
    }
    public override void PushClip(Rect r)
    {
        Push();
        Clip(r);
    }
    public override void PushClip(Geometry? g)
    {
        Push();
        if (g != null) Clip(g.Outline.Bounds());
    }
    private void Clip(Rect r)
    {
        if (r.IsEmpty) { _clip = default; return; }
        r = Place(r);
        _clip = new(Math.Max(_clip.Left, Round(r.Left)), Math.Max(_clip.Top, Round(r.Top)), Math.Min(_clip.Right, Round(r.Right)), Math.Min(_clip.Bottom, Round(r.Bottom)));
    }
    public override void PushOpacity(double opacity)
    {
        Push();
        _opacity *= Math.Clamp(opacity, 0, 1);
    }
    public override void PushMask(Brush? mask, Rect bounds, double opacity = 1)
    {
        Push();
        _opacity *= Math.Clamp(opacity, 0, 1) * (mask is SolidBrush or GradientBrush ? (ColorOf(mask)?.Alpha ?? 0) / 255.0 : 1);
    }
    /// <summary>Shadows and blurred edges are for screens with more points.</summary>
    public override void PushEffect(Effect? effect) => Push();
    public override void Pop() => (_matrix, _clip, _opacity, _options) = _levels.Pop();
}
