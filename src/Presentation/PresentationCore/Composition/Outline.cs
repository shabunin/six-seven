#nullable enable
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using SkiaSharp;

namespace Portable.Composition;

/// <summary>A line from the point before, or a curve over two points more.</summary>
internal readonly record struct Piece(Point P1, Point P2, Point P3, bool IsCurve, bool IsGap, bool IsSmooth)
{
    public Point End => IsCurve ? P3 : P1;
}

internal sealed class Figure(Point start)
{
    public Point Start = start;
    public bool IsClosed, IsFilled = true;
    public readonly List<Piece> Pieces = [];

    public void Line(Point p, bool gap = false, bool smooth = false) => Pieces.Add(new(p, default, default, false, gap, smooth));
    public void Curve(Point a, Point b, Point c, bool gap = false, bool smooth = false) => Pieces.Add(new(a, b, c, true, gap, smooth));
}

/// <summary>A geometry as figures of lines and curves, with the exactness the layout above needs. The renderer gets it as paths.</summary>
internal sealed unsafe class Outline
{
    public readonly List<Figure> Figures = [];
    public FillRule Rule;

    private Figure Start(Point p)
    {
        var f = new Figure(p);
        Figures.Add(f);
        return f;
    }

    // Where it comes from.

    /// <summary>Reads the form in which the code above hands over a path.</summary>
    public static Outline Of(byte* data, uint size, FillRule rule)
    {
        var o = new Outline { Rule = rule };
        if (data == null || size < sizeof(MIL_PATHGEOMETRY)) return o;
        var head = (MIL_PATHGEOMETRY*)data;
        var at = data + sizeof(MIL_PATHGEOMETRY);
        for (var i = 0; i < head->FigureCount && at + sizeof(MIL_PATHFIGURE) <= data + size; i++)
        {
            var figure = (MIL_PATHFIGURE*)at;
            var f = o.Start(figure->StartPoint);
            f.IsClosed = (figure->Flags & MilPathFigureFlags.IsClosed) != 0;
            f.IsFilled = (figure->Flags & MilPathFigureFlags.IsFillable) != 0;
            var last = figure->StartPoint;
            at += sizeof(MIL_PATHFIGURE);
            for (var s = 0; s < figure->Count; s++)
            {
                var segment = (MIL_SEGMENT*)at;
                var gap = (segment->Flags & MILCoreSegFlags.SegIsAGap) != 0;
                var smooth = (segment->Flags & MILCoreSegFlags.SegSmoothJoin) != 0;
                void Quadratic(Point a, Point b) => f.Curve(last + (a - last) * (2.0 / 3), b + (a - b) * (2.0 / 3), b, gap, smooth);
                switch (segment->Type)
                {
                    case MIL_SEGMENT_TYPE.MilSegmentLine:
                        f.Line(last = ((MIL_SEGMENT_LINE*)at)->Point, gap, smooth);
                        at += sizeof(MIL_SEGMENT_LINE);
                        break;
                    case MIL_SEGMENT_TYPE.MilSegmentBezier:
                    {
                        var b = (MIL_SEGMENT_BEZIER*)at;
                        f.Curve(b->Point1, b->Point2, last = b->Point3, gap, smooth);
                        at += sizeof(MIL_SEGMENT_BEZIER);
                        break;
                    }
                    case MIL_SEGMENT_TYPE.MilSegmentQuadraticBezier:
                    {
                        var b = (MIL_SEGMENT_QUADRATICBEZIER*)at;
                        Quadratic(b->Point1, b->Point2);
                        last = b->Point2;
                        at += sizeof(MIL_SEGMENT_QUADRATICBEZIER);
                        break;
                    }
                    case MIL_SEGMENT_TYPE.MilSegmentArc:
                    {
                        var a = (MIL_SEGMENT_ARC*)at;
                        Span<Point> p = stackalloc Point[12];
                        var n = Arc(last, a->Size, a->XRotation, a->LargeArc != 0, a->Sweep != 0, a->Point, p);
                        if (n == 0) f.Line(a->Point, gap, smooth);
                        for (var k = 0; k < n; k++) f.Curve(p[3 * k], p[3 * k + 1], p[3 * k + 2], gap, smooth || k < n - 1);
                        last = a->Point;
                        at += sizeof(MIL_SEGMENT_ARC);
                        break;
                    }
                    default:
                    {
                        var poly = (MIL_SEGMENT_POLY*)at;
                        var p = (Point*)(at + sizeof(MIL_SEGMENT_POLY));
                        var n = (int)poly->Count;
                        if (segment->Type == MIL_SEGMENT_TYPE.MilSegmentPolyLine)
                            for (var k = 0; k < n; k++) f.Line(p[k], gap, smooth);
                        else if (segment->Type == MIL_SEGMENT_TYPE.MilSegmentPolyBezier)
                            for (var k = 0; k + 2 < n; k += 3) f.Curve(p[k], p[k + 1], p[k + 2], gap, smooth);
                        else
                            for (var k = 0; k + 1 < n; k += 2) { Quadratic(p[k], p[k + 1]); last = p[k + 1]; }
                        if (n > 0) last = p[n - 1];
                        at += sizeof(MIL_SEGMENT_POLY) + n * sizeof(Point);
                        break;
                    }
                }
            }
        }
        return o;
    }

    /// <summary>Points with the kind of each piece, the short form used for simple shapes.</summary>
    public static Outline Of(Point* points, byte* types, uint pointCount, uint pieceCount)
    {
        var o = new Outline();
        if (pointCount == 0) return o;
        var f = o.Start(points[0]);
        for (uint i = 0, p = 1; i < pieceCount; i++)
        {
            var type = (MILCoreSegFlags)types[i];
            var gap = (type & MILCoreSegFlags.SegIsAGap) != 0;
            var smooth = (type & MILCoreSegFlags.SegSmoothJoin) != 0;
            if ((type & MILCoreSegFlags.SegTypeMask) == MILCoreSegFlags.SegTypeBezier && p + 2 < pointCount) { f.Curve(points[p], points[p + 1], points[p + 2], gap, smooth); p += 3; }
            else if (p < pointCount) f.Line(points[p++], gap, smooth);
            if ((type & MILCoreSegFlags.SegClosed) != 0) f.IsClosed = true;
        }
        return o;
    }

    /// <summary>The path in the form in which the code above reads it.</summary>
    public byte[] Write()
    {
        var size = sizeof(MIL_PATHGEOMETRY);
        foreach (var f in Figures)
        {
            size += sizeof(MIL_PATHFIGURE);
            foreach (var p in f.Pieces) size += p.IsCurve ? sizeof(MIL_SEGMENT_BEZIER) : sizeof(MIL_SEGMENT_LINE);
        }
        var all = new byte[size];
        fixed (byte* to = all)
        {
            var head = (MIL_PATHGEOMETRY*)to;
            (head->Size, head->FigureCount) = ((uint)size, (uint)Figures.Count);
            var at = to + sizeof(MIL_PATHGEOMETRY);
            uint back = 0;
            foreach (var f in Figures)
            {
                var figure = (MIL_PATHFIGURE*)at;
                (figure->BackSize, figure->Count, figure->StartPoint) = (back, (uint)f.Pieces.Count, f.Start);
                figure->Flags = (f.IsClosed ? MilPathFigureFlags.IsClosed : 0) | (f.IsFilled ? MilPathFigureFlags.IsFillable : 0);
                at += sizeof(MIL_PATHFIGURE);
                uint last = 0;
                foreach (var p in f.Pieces)
                {
                    var segment = (MIL_SEGMENT*)at;
                    figure->OffsetToLastSegment = (uint)(at - (byte*)figure);
                    segment->Flags = (p.IsGap ? MILCoreSegFlags.SegIsAGap : 0) | (p.IsSmooth ? MILCoreSegFlags.SegSmoothJoin : 0);
                    segment->BackSize = last;
                    if (p.IsCurve)
                    {
                        segment->Type = MIL_SEGMENT_TYPE.MilSegmentBezier;
                        segment->Flags |= MILCoreSegFlags.SegIsCurved;
                        figure->Flags |= MilPathFigureFlags.HasCurves;
                        head->Flags |= MilPathGeometryFlags.HasCurves;
                        var b = (MIL_SEGMENT_BEZIER*)at;
                        (b->Point1, b->Point2, b->Point3) = (p.P1, p.P2, p.P3);
                    }
                    else
                    {
                        segment->Type = MIL_SEGMENT_TYPE.MilSegmentLine;
                        ((MIL_SEGMENT_LINE*)at)->Point = p.P1;
                    }
                    at += last = (uint)(p.IsCurve ? sizeof(MIL_SEGMENT_BEZIER) : sizeof(MIL_SEGMENT_LINE));
                }
                figure->Size = back = (uint)(at - (byte*)figure);
            }
        }
        return all;
    }

    public static Outline Line(Point a, Point b)
    {
        var o = new Outline();
        o.Start(a).Line(b);
        return o;
    }

    public static Outline Rectangle(Rect r, double radiusX = 0, double radiusY = 0)
    {
        var o = new Outline();
        if (r.IsEmpty) return o;
        (radiusX, radiusY) = (Math.Min(Math.Abs(radiusX), r.Width / 2), Math.Min(Math.Abs(radiusY), r.Height / 2));
        Figure f;
        if (radiusX <= 0 || radiusY <= 0)
        {
            f = o.Start(r.TopLeft);
            f.Line(r.TopRight);
            f.Line(r.BottomRight);
            f.Line(r.BottomLeft);
        }
        else
        {
            var (kx, ky) = (radiusX * (1 - Bend), radiusY * (1 - Bend));
            f = o.Start(new(r.Left + radiusX, r.Top));
            f.Line(new(r.Right - radiusX, r.Top), smooth: true);
            f.Curve(new(r.Right - kx, r.Top), new(r.Right, r.Top + ky), new(r.Right, r.Top + radiusY), smooth: true);
            f.Line(new(r.Right, r.Bottom - radiusY), smooth: true);
            f.Curve(new(r.Right, r.Bottom - ky), new(r.Right - kx, r.Bottom), new(r.Right - radiusX, r.Bottom), smooth: true);
            f.Line(new(r.Left + radiusX, r.Bottom), smooth: true);
            f.Curve(new(r.Left + kx, r.Bottom), new(r.Left, r.Bottom - ky), new(r.Left, r.Bottom - radiusY), smooth: true);
            f.Line(new(r.Left, r.Top + radiusY), smooth: true);
            f.Curve(new(r.Left, r.Top + ky), new(r.Left + kx, r.Top), f.Start, smooth: true);
        }
        f.IsClosed = true;
        return o;
    }

    private const double Bend = 0.5522847498307933;

    public static Outline Ellipse(Point c, double rx, double ry)
    {
        var o = new Outline();
        (rx, ry) = (Math.Abs(rx), Math.Abs(ry));
        var (kx, ky) = (rx * Bend, ry * Bend);
        var f = o.Start(new(c.X + rx, c.Y));
        f.Curve(new(c.X + rx, c.Y + ky), new(c.X + kx, c.Y + ry), new(c.X, c.Y + ry), smooth: true);
        f.Curve(new(c.X - kx, c.Y + ry), new(c.X - rx, c.Y + ky), new(c.X - rx, c.Y), smooth: true);
        f.Curve(new(c.X - rx, c.Y - ky), new(c.X - kx, c.Y - ry), new(c.X, c.Y - ry), smooth: true);
        f.Curve(new(c.X + kx, c.Y - ry), new(c.X + rx, c.Y - ky), f.Start, smooth: true);
        f.IsClosed = true;
        return o;
    }

    public static Outline Of(SKPath path)
    {
        var o = new Outline { Rule = path.FillType is SKPathFillType.EvenOdd or SKPathFillType.InverseEvenOdd ? FillRule.EvenOdd : FillRule.Nonzero };
        using var i = path.CreateRawIterator();
        Span<SKPoint> p = stackalloc SKPoint[4];
        Figure? f = null;
        static Point D(SKPoint p) => new(p.X, p.Y);
        for (SKPathVerb v; (v = i.Next(p)) != SKPathVerb.Done;)
        {
            if (v != SKPathVerb.Move && v != SKPathVerb.Close && f == null) f = o.Start(D(p[0]));
            switch (v)
            {
                case SKPathVerb.Move: f = o.Start(D(p[0])); break;
                case SKPathVerb.Line: f!.Line(D(p[1])); break;
                case SKPathVerb.Quad: Quad(f!, D(p[0]), D(p[1]), D(p[2])); break;
                case SKPathVerb.Conic:
                {
                    var q = SKPath.ConvertConicToQuads(p[0], p[1], p[2], i.ConicWeight(), 2);
                    for (var k = 0; k + 2 < q.Length; k += 2) Quad(f!, D(q[k]), D(q[k + 1]), D(q[k + 2]));
                    break;
                }
                case SKPathVerb.Cubic: f!.Curve(D(p[1]), D(p[2]), D(p[3])); break;
                case SKPathVerb.Close:
                    if (f != null) f.IsClosed = true;
                    f = null;
                    break;
            }
        }
        o.Figures.RemoveAll(static x => x.Pieces.Count == 0);
        return o;
        static void Quad(Figure f, Point a, Point b, Point c) => f.Curve(a + (b - a) * (2.0 / 3), c + (b - c) * (2.0 / 3), c);
    }

    /// <summary>An arc as up to four curves, the way WPF cuts it. Returns their number, 0 for a straight line, -1 for nothing at all.</summary>
    public static int Arc(Point start, Size radius, double rotation, bool large, bool clockwise, Point end, Span<Point> to)
    {
        const double fuzz = 1e-6;
        var (x, y) = ((end.X - start.X) / 2, (end.Y - start.Y) / 2);
        var half = x * x + y * y;
        if (half < fuzz * fuzz) return -1;
        var (rx, ry) = (Math.Abs(radius.Width), Math.Abs(radius.Height));
        if (rx * rx <= half * fuzz * fuzz || ry * ry <= half * fuzz * fuzz) return 0;
        var (sin, cos) = Math.SinCos(-rotation * Math.PI / 180);
        (x, y) = ((x * cos - y * sin) / rx, (x * sin + y * cos) / ry);
        half = x * x + y * y;
        double cx = 0, cy = 0;
        if (half > 1)
        {
            var by = Math.Sqrt(half);
            (rx, ry, x, y) = (rx * by, ry * by, x / by, y / by);
        }
        else
        {
            var by = Math.Sqrt((1 - half) / half);
            (cx, cy) = large != clockwise ? (-by * y, by * x) : (by * y, -by * x);
        }
        var (a, b) = (new Point(-x - cx, -y - cy), new Point(x - cx, y - cy));
        var m = new Matrix(cos * rx, -sin * rx, sin * ry, cos * ry, (end.X + start.X) / 2, (end.Y + start.Y) / 2);
        m.TranslatePrepend(cx, cy);

        var angle = Math.Atan2(a.X * b.Y - a.Y * b.X, a.X * b.X + a.Y * b.Y);
        if (clockwise && angle < 0) angle += 2 * Math.PI;
        else if (!clockwise && angle > 0) angle -= 2 * Math.PI;
        // Half a turn can come out on the wrong side by a hair.
        if (large && Math.Abs(angle) < fuzz) angle = clockwise ? 2 * Math.PI : -2 * Math.PI;
        var pieces = Math.Clamp((int)Math.Ceiling(Math.Abs(angle) / (Math.PI / 2) - 1e-5), 1, 4);
        var step = angle / pieces;
        var (s, c) = Math.SinCos(step);
        var bend = 4.0 / 3 * Math.Tan(step / 4);
        for (var i = 0; i < pieces; i++)
        {
            var next = i == pieces - 1 ? b : new Point(a.X * c - a.Y * s, a.X * s + a.Y * c);
            to[3 * i] = m.Transform(new Point(a.X - bend * a.Y, a.Y + bend * a.X));
            to[3 * i + 1] = m.Transform(new Point(next.X + bend * next.Y, next.Y - bend * next.X));
            to[3 * i + 2] = i == pieces - 1 ? end : m.Transform(next);
            a = next;
        }
        return pieces;
    }

    public Outline With(Matrix m)
    {
        if (m.IsIdentity) return this;
        var o = new Outline { Rule = Rule };
        foreach (var f in Figures)
        {
            var g = o.Start(m.Transform(f.Start));
            (g.IsClosed, g.IsFilled) = (f.IsClosed, f.IsFilled);
            foreach (var p in f.Pieces) g.Pieces.Add(p with { P1 = m.Transform(p.P1), P2 = m.Transform(p.P2), P3 = m.Transform(p.P3) });
        }
        return o;
    }

    // Where it goes.

    private static SKPoint S(Point p) => new((float)p.X, (float)p.Y);

    /// <summary>What is filled of it.</summary>
    public SKPath Fill()
    {
        var path = new SKPath { FillType = Rule == FillRule.Nonzero ? SKPathFillType.Winding : SKPathFillType.EvenOdd };
        foreach (var f in Figures)
        {
            if (!f.IsFilled) continue;
            path.MoveTo(S(f.Start));
            foreach (var p in f.Pieces)
                if (p.IsCurve) path.CubicTo(S(p.P1), S(p.P2), S(p.P3));
                else path.LineTo(S(p.P1));
            path.Close();
        }
        return path;
    }

    /// <summary>Whether a pen leaves anything out, or goes where nothing is filled.</summary>
    public bool StrokeDiffers => Figures.Exists(static f => !f.IsFilled || !f.IsClosed || f.Pieces.Exists(static p => p.IsGap));

    /// <summary>Where a pen goes along it.</summary>
    public SKPath Stroke()
    {
        var path = new SKPath { FillType = Rule == FillRule.Nonzero ? SKPathFillType.Winding : SKPathFillType.EvenOdd };
        foreach (var f in Figures)
        {
            // A figure with gaps falls apart, and it is never closed: what goes round the corner at its start belongs to its end.
            var gaps = f.Pieces.Exists(static p => p.IsGap);
            var first = gaps && f.IsClosed ? f.Pieces.FindIndex(static p => p.IsGap) + 1 : 0;
            var down = false;
            for (var i = 0; i < f.Pieces.Count; i++)
            {
                var n = (first + i) % f.Pieces.Count;
                var p = f.Pieces[n];
                var from = n == 0 ? f.Start : f.Pieces[n - 1].End;
                if (gaps && f.IsClosed && n == 0 && i > 0 && f.Pieces[^1].End is var last && last != f.Start)
                {
                    if (!down) path.MoveTo(S(last));
                    path.LineTo(S(f.Start));
                    down = true;
                }
                if (p.IsGap) { down = false; continue; }
                if (!down) path.MoveTo(S(from));
                down = true;
                if (p.IsCurve) path.CubicTo(S(p.P1), S(p.P2), S(p.P3));
                else path.LineTo(S(p.P1));
            }
            if (f.IsClosed && !gaps && f.Pieces.Count > 0) path.Close();
        }
        return path;
    }

    // What can be asked about it.

    public bool IsEmpty => Figures.TrueForAll(static f => f.Pieces.Count == 0);

    public Rect Bounds()
    {
        double left = double.PositiveInfinity, top = left, right = double.NegativeInfinity, bottom = right;
        void Take(Point p)
        {
            if (p.X < left) left = p.X;
            if (p.X > right) right = p.X;
            if (p.Y < top) top = p.Y;
            if (p.Y > bottom) bottom = p.Y;
        }
        foreach (var f in Figures)
        {
            if (f.Pieces.Count == 0) continue;
            Take(f.Start);
            var last = f.Start;
            foreach (var p in f.Pieces)
            {
                if (p.IsCurve)
                {
                    Span<double> t = stackalloc double[4];
                    var n = Turns(last.X, p.P1.X, p.P2.X, p.P3.X, t, 0);
                    n = Turns(last.Y, p.P1.Y, p.P2.Y, p.P3.Y, t, n);
                    for (var i = 0; i < n; i++) Take(At(last, p, t[i]));
                }
                Take(last = p.End);
            }
        }
        return left > right ? Rect.Empty : new(left, top, right - left, bottom - top);
    }

    private static int Turns(double a, double b, double c, double d, Span<double> to, int n)
    {
        var (p, q, r) = (-a + 3 * b - 3 * c + d, 2 * (a - 2 * b + c), b - a);
        if (Math.Abs(p) < 1e-12)
        {
            if (Math.Abs(q) > 1e-12 && -r / q is > 0 and < 1 and var t) to[n++] = t;
            return n;
        }
        var root = q * q - 4 * p * r;
        if (root < 0) return n;
        root = Math.Sqrt(root);
        if ((-q + root) / (2 * p) is > 0 and < 1 and var u) to[n++] = u;
        if ((-q - root) / (2 * p) is > 0 and < 1 and var v) to[n++] = v;
        return n;
    }

    private static Point At(Point from, in Piece p, double t)
    {
        var s = 1 - t;
        var (a, b, c, d) = (s * s * s, 3 * s * s * t, 3 * s * t * t, t * t * t);
        return new(a * from.X + b * p.P1.X + c * p.P2.X + d * p.P3.X, a * from.Y + b * p.P1.Y + c * p.P2.Y + d * p.P3.Y);
    }

    /// <summary>The same with straight lines only, none further from the curve than allowed.</summary>
    public Outline Flat(double tolerance)
    {
        var o = new Outline { Rule = Rule };
        foreach (var f in Figures)
        {
            var g = o.Start(f.Start);
            (g.IsClosed, g.IsFilled) = (f.IsClosed, f.IsFilled);
            var last = f.Start;
            foreach (var p in f.Pieces)
            {
                if (!p.IsCurve) g.Pieces.Add(p);
                else
                {
                    var bend = Math.Max((last - 2 * (Vector)p.P1 + (Vector)p.P2 - default(Point)).Length, ((Vector)p.P1 - 2 * (Vector)p.P2 + (Vector)p.P3).Length);
                    var n = Math.Clamp((int)Math.Ceiling(Math.Sqrt(bend * .75 / tolerance)), 1, 500);
                    for (var i = 1; i <= n; i++) g.Line(i == n ? p.P3 : At(last, p, (double)i / n), p.IsGap, i < n || p.IsSmooth);
                }
                last = p.End;
            }
        }
        return o;
    }

    public (Point At, Vector Along) AtLength(double fraction)
    {
        var flat = Flat(Math.Max(Size(Bounds()) * 1e-5, 1e-9));
        double all = 0;
        foreach (var (a, b) in flat.Lines(false)) all += (b - a).Length;
        var left = Math.Clamp(fraction, 0, 1) * all;
        (Point, Vector) last = flat.Figures.Count > 0 ? (flat.Figures[0].Start, new(1, 0)) : (default, new(1, 0));
        foreach (var (a, b) in flat.Lines(false))
        {
            var along = b - a;
            var length = along.Length;
            if (length == 0) continue;
            along /= length;
            if (left <= length) return (a + along * left, along);
            last = (b, along);
            left -= length;
        }
        return last;
    }

    private static double Size(Rect r) => r.IsEmpty ? 0 : r.Width + r.Height;

    private IEnumerable<(Point, Point)> Lines(bool closeAll)
    {
        foreach (var f in Figures)
        {
            var last = f.Start;
            foreach (var p in f.Pieces) { yield return (last, p.End); last = p.End; }
            if ((closeAll || f.IsClosed) && last != f.Start) yield return (last, f.Start);
        }
    }

    /// <summary>The area that is filled. Skia takes the parts that overlap out first.</summary>
    public double Area(double tolerance)
    {
        using var path = Fill();
        using var simple = path.Simplify();
        double sum = 0;
        foreach (var (a, b) in Of(simple ?? path).Flat(tolerance).Lines(true)) sum += a.X * b.Y - a.Y * b.X;
        return Math.Abs(sum / 2);
    }
}

/// <summary>A pen without its colour.</summary>
internal readonly record struct Nib(double Thickness, double MiterLimit, PenLineCap Start, PenLineCap End, PenLineCap DashCap, PenLineJoin Join, double[]? Dashes, double DashOffset)
{
    public static unsafe Nib Of(MIL_PEN_DATA* p, double* dashes) => new(p->Thickness, p->MiterLimit, (PenLineCap)p->StartLineCap, (PenLineCap)p->EndLineCap, (PenLineCap)p->DashCap, (PenLineJoin)p->LineJoin,
        p->DashArraySize > 0 && dashes != null ? new ReadOnlySpan<double>(dashes, (int)(p->DashArraySize / sizeof(double))).ToArray() : null, p->DashOffset);

    public bool HasDashes => Dashes is { Length: > 0 } && Array.Exists(Dashes, static d => d > 0);

    /// <summary>Sets up a paint for it. Skia knows one sort of ends only, and no pointed ones.</summary>
    public void Set(SKPaint paint)
    {
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = (float)Math.Abs(Thickness);
        paint.StrokeMiter = (float)Math.Max(MiterLimit, 1);
        paint.StrokeJoin = Join switch { PenLineJoin.Bevel => SKStrokeJoin.Bevel, PenLineJoin.Round => SKStrokeJoin.Round, _ => SKStrokeJoin.Miter };
        paint.StrokeCap = Cap(HasDashes ? DashCap : Start);
        if (!HasDashes) return;
        var all = new float[Dashes!.Length % 2 == 0 ? Dashes.Length : 2 * Dashes.Length];
        for (var i = 0; i < all.Length; i++) all[i] = (float)Math.Max(0, Dashes[i % Dashes.Length] * Math.Abs(Thickness));
        paint.PathEffect = SKPathEffect.CreateDash(all, (float)(DashOffset * Math.Abs(Thickness)));
    }

    private static SKStrokeCap Cap(PenLineCap c) => c switch { PenLineCap.Square => SKStrokeCap.Square, PenLineCap.Round or PenLineCap.Triangle => SKStrokeCap.Round, _ => SKStrokeCap.Butt };

    /// <summary>The ground a pen covers on its way along the path.</summary>
    public SKPath Widen(SKPath along, float scale = 1)
    {
        using var paint = new SKPaint();
        Set(paint);
        var to = new SKPath();
        if (!paint.GetFillPath(along, to, scale)) to.Reset();
        paint.PathEffect?.Dispose();
        return to;
    }
}
