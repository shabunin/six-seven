using SkiaSharp;

namespace Portable.Drawing;

/// <summary>A path as GDI+ keeps it: points, and beside each what it is. Apps read both.</summary>
internal sealed class GpPath
{
    public const byte Start = 0, Line = 1, Curve = 3, Kind = 7, Marker = 0x20, Close = 0x80;
    private const float Tolerance = .25f;

    public readonly List<SKPoint> Points = [];
    public readonly List<byte> Types = [];
    /// <summary>0: every other one that overlaps is a hole, 1: the way round counts.</summary>
    public int FillMode;
    private bool _next = true;

    public GpPath(int fillMode = 0) => FillMode = fillMode;
    public GpPath(IEnumerable<SKPoint> points, IEnumerable<byte> types, int fillMode)
    {
        (Points, Types, FillMode, _next) = ([.. points], [.. types], fillMode, false);
        if (Types.Count > 0) Types[0] = (byte)(Types[0] & ~Kind);
    }
    public GpPath Clone() => new(Points, Types, FillMode) { _next = _next };

    private void Add(SKPoint p, byte type) { Points.Add(p); Types.Add(type); }
    private void To(SKPoint p)
    {
        if (_next || Points.Count == 0) { Add(p, Start); _next = false; }
        else if (Points[^1] != p) Add(p, Line);
    }

    public void Lines(ReadOnlySpan<SKPoint> p)
    {
        if (p.Length == 0) return;
        To(p[0]);
        foreach (var q in p[1..]) Add(q, Line);
    }
    /// <summary>The first point, then three for each curve.</summary>
    public void Curves(ReadOnlySpan<SKPoint> p)
    {
        if (p.Length == 0) return;
        To(p[0]);
        foreach (var q in p[1..]) Add(q, Curve);
    }
    public void Polygon(ReadOnlySpan<SKPoint> p)
    {
        if (p.Length < 3) throw Maths.Wrong();
        _next = true;
        Lines(p);
        // The way back to the first point is made by closing it.
        if (p.Length > 3 && p[^1] == p[0]) { Points.RemoveAt(Points.Count - 1); Types.RemoveAt(Types.Count - 1); }
        CloseFigure();
    }
    public void Rectangle(RectF r)
    {
        if (r.Width == 0 || r.Height == 0) return;
        Polygon([new(r.X, r.Y), new(r.X + r.Width, r.Y), new(r.X + r.Width, r.Y + r.Height), new(r.X, r.Y + r.Height)]);
    }
    public void Ellipse(RectF r)
    {
        _next = true;
        var p = ArcOf(r, 0, 360);
        p[^1] = p[0];
        Curves(p);
        CloseFigure();
    }
    public void Arc(RectF r, float start, float sweep) => Curves(ArcOf(r, start, sweep));
    public void Pie(RectF r, float start, float sweep)
    {
        _next = true;
        if (Math.Abs(sweep) < 360) To(new(r.X + r.Width / 2, r.Y + r.Height / 2));
        Curves(ArcOf(r, start, sweep));
        CloseFigure();
    }
    public void Spline(ReadOnlySpan<SKPoint> p, float tension, bool closed) => Spline(p, 0, closed ? p.Length : p.Length - 1, tension, closed);
    public void Spline(ReadOnlySpan<SKPoint> p, int from, int count, float tension, bool closed = false)
    {
        if (p.Length < (closed ? 3 : 2) || from < 0 || count < 1 || from + count > (closed ? p.Length : p.Length - 1)) throw Maths.Wrong();
        if (closed) _next = true;
        Curves(SplineOf(p, from, count, tension, closed));
        if (closed) CloseFigure();
    }

    /// <summary>Through all points; how they bend there comes from the two neighbours.</summary>
    private static SKPoint[] SplineOf(ReadOnlySpan<SKPoint> p, int from, int count, float tension, bool closed)
    {
        var n = p.Length;
        var to = new SKPoint[1 + 3 * count];
        SKPoint At(ReadOnlySpan<SKPoint> q, int i) => closed ? q[(i + n) % n] : q[Math.Clamp(i, 0, n - 1)];
        var c = tension / 3;
        to[0] = p[from];
        for (var k = 0; k < count; k++)
        {
            var i = from + k;
            var (a, b, d, e) = (At(p, i - 1), At(p, i), At(p, i + 1), At(p, i + 2));
            to[3 * k + 1] = new(b.X + c * (d.X - a.X), b.Y + c * (d.Y - a.Y));
            to[3 * k + 2] = new(d.X - c * (e.X - b.X), d.Y - c * (e.Y - b.Y));
            to[3 * k + 3] = d;
        }
        return to;
    }

    /// <summary>The angles are those that one sees from the middle, also where it is wider than high.</summary>
    private static SKPoint[] ArcOf(RectF r, float start, float sweep)
    {
        sweep = Math.Clamp(sweep, -360, 360);
        double rx = r.Width / 2, ry = r.Height / 2, cx = r.X + rx, cy = r.Y + ry;
        double Seen(double degrees)
        {
            var quarter = Math.Floor(degrees / 90 + .5) * 90;
            if (Math.Abs(degrees - quarter) < 1e-9 || rx == ry) return degrees * Math.PI / 180;
            var a = degrees * Math.PI / 180;
            var (s, c) = Math.SinCos(a);
            var b = Math.Atan2(rx * s, ry * c);
            return b + Math.Round((a - b) / (2 * Math.PI)) * 2 * Math.PI;
        }
        var pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / 90 - 1e-6));
        var to = new SKPoint[1 + 3 * pieces];
        for (var i = 0; i < pieces; i++)
        {
            var (a, b) = (Seen(start + Math.Sign(sweep) * 90.0 * i), Seen(i == pieces - 1 ? (double)start + sweep : start + Math.Sign(sweep) * 90.0 * (i + 1)));
            var k = 4.0 / 3 * Math.Tan((b - a) / 4);
            var ((sa, ca), (sb, cb)) = (Math.SinCos(a), Math.SinCos(b));
            to[3 * i] = new((float)(cx + rx * ca), (float)(cy + ry * sa));
            to[3 * i + 1] = new((float)(cx + rx * (ca - k * sa)), (float)(cy + ry * (sa + k * ca)));
            to[3 * i + 2] = new((float)(cx + rx * (cb + k * sb)), (float)(cy + ry * (sb - k * cb)));
            to[3 * i + 3] = new((float)(cx + rx * cb), (float)(cy + ry * sb));
        }
        return to;
    }

    public void StartFigure() => _next = true;
    public void CloseFigure()
    {
        if (Types.Count > 0) Types[^1] |= Close;
        _next = true;
    }
    public void CloseAll()
    {
        for (var i = 1; i < Types.Count; i++) if ((Types[i] & Kind) == Start) Types[i - 1] |= Close;
        CloseFigure();
    }
    public void SetMarker() { if (Types.Count > 0) Types[^1] |= Marker; }
    public void ClearMarkers() { for (var i = 0; i < Types.Count; i++) Types[i] = (byte)(Types[i] & ~Marker); }
    public void Reset() { Points.Clear(); Types.Clear(); (_next, FillMode) = (true, 0); }

    public void Append(GpPath other, bool connect)
    {
        if (other.Points.Count == 0) return;
        var first = Points.Count;
        Points.AddRange(other.Points);
        Types.AddRange(other.Types);
        if (connect && first > 0 && !_next)
        {
            if (Points[first - 1] == Points[first]) { Points.RemoveAt(first); Types.RemoveAt(first); }
            else Types[first] = (byte)(Types[first] & ~Kind | Line);
        }
        _next = other._next || (Types[^1] & Close) != 0;
    }
    public void Append(SKPath path)
    {
        using var all = path.CreateRawIterator();
        var p = new SKPoint[4];
        for (SKPathVerb v; (v = all.Next(p)) != SKPathVerb.Done;)
            switch (v)
            {
                case SKPathVerb.Move: _next = true; To(p[0]); break;
                case SKPathVerb.Line: To(p[0]); Add(p[1], Line); break;
                case SKPathVerb.Quad: Quad(p[0], p[1], p[2]); break;
                case SKPathVerb.Conic:
                    var q = SKPath.ConvertConicToQuads(p[0], p[1], p[2], all.ConicWeight(), 2);
                    for (var i = 0; i + 2 < q.Length; i += 2) Quad(q[i], q[i + 1], q[i + 2]);
                    break;
                case SKPathVerb.Cubic: Curves(p); break;
                case SKPathVerb.Close: CloseFigure(); break;
            }
        // A place where nothing begins any more.
        while (Types.Count > 0 && Types[^1] == Start) { Types.RemoveAt(Types.Count - 1); Points.RemoveAt(Points.Count - 1); }
    }
    private void Quad(SKPoint a, SKPoint b, SKPoint c) => Curves([a, new((a.X + 2 * b.X) / 3, (a.Y + 2 * b.Y) / 3), new((c.X + 2 * b.X) / 3, (c.Y + 2 * b.Y) / 3), c]);

    public void Transform(SKMatrix m) { for (var i = 0; i < Points.Count; i++) Points[i] = m.MapPoint(Points[i]); }

    public SKPath ToSkia()
    {
        var to = new SKPath { FillType = FillMode == 0 ? SKPathFillType.EvenOdd : SKPathFillType.Winding };
        for (var i = 0; i < Points.Count; i++)
        {
            var kind = Types[i] & Kind;
            if (kind == Start) to.MoveTo(Points[i]);
            else if (kind == Curve && i + 2 < Points.Count) { to.CubicTo(Points[i], Points[i + 1], Points[i + 2]); i += 2; }
            else to.LineTo(Points[i]);
            if ((Types[i] & Close) != 0) to.Close();
        }
        return to;
    }
    public static GpPath Of(SKPath path)
    {
        var p = new GpPath(path.FillType is SKPathFillType.EvenOdd or SKPathFillType.InverseEvenOdd ? 0 : 1);
        p.Append(path);
        return p;
    }

    /// <summary>With short lines for the curves.</summary>
    public void Flatten(SKMatrix? by, float tolerance)
    {
        if (by is { } m) Transform(m);
        if (!Types.Exists(t => (t & Kind) == Curve)) return;
        if (tolerance <= 0) tolerance = Tolerance;
        var (points, types) = (Points.ToArray(), Types.ToArray());
        Points.Clear();
        Types.Clear();
        for (var i = 0; i < points.Length; i++)
        {
            if ((types[i] & Kind) != Curve || i == 0 || i + 2 >= points.Length) { Add(points[i], types[i]); continue; }
            Split(points[i - 1], points[i], points[i + 1], points[i + 2], tolerance, 0);
            Types[^1] = (byte)(Types[^1] | types[i + 2] & ~Kind);
            i += 2;
        }
    }
    private void Split(SKPoint a, SKPoint b, SKPoint c, SKPoint d, float tolerance, int depth)
    {
        static SKPoint Mid(SKPoint p, SKPoint q) => new((p.X + q.X) / 2, (p.Y + q.Y) / 2);
        // How far the two that pull are from where they would lie on a straight line.
        var off = Math.Max(Math.Abs(a.X - 2 * b.X + c.X) + Math.Abs(a.Y - 2 * b.Y + c.Y), Math.Abs(b.X - 2 * c.X + d.X) + Math.Abs(b.Y - 2 * c.Y + d.Y));
        if (depth >= 10 || off * .75f <= tolerance) { Add(d, Line); return; }
        var (ab, bc, cd) = (Mid(a, b), Mid(b, c), Mid(c, d));
        var (abc, bcd) = (Mid(ab, bc), Mid(bc, cd));
        var mid = Mid(abc, bcd);
        Split(a, ab, abc, mid, tolerance, depth + 1);
        Split(mid, bcd, cd, d, tolerance, depth + 1);
    }

    /// <summary>Puts what lies in a rectangle between four points, or three for a parallelogram.</summary>
    public void Warp(SKMatrix? by, ReadOnlySpan<SKPoint> to, RectF from, int mode, float tolerance)
    {
        Flatten(by, tolerance);
        if (from.Width == 0 || from.Height == 0) throw Maths.Wrong();
        var (a, b, c) = (to[0], to[1], to[2]);
        var d = to.Length > 3 ? to[3] : new SKPoint(b.X + c.X - a.X, b.Y + c.Y - a.Y);
        // As one would see it: the sides of the four corners run to one point each.
        double dx1 = b.X - d.X, dx2 = c.X - d.X, dx3 = a.X - b.X + d.X - c.X, dy1 = b.Y - d.Y, dy2 = c.Y - d.Y, dy3 = a.Y - b.Y + d.Y - c.Y, det = dx1 * dy2 - dx2 * dy1;
        var (g, h) = mode != 0 || det == 0 ? (0.0, 0.0) : ((dx3 * dy2 - dx2 * dy3) / det, (dx1 * dy3 - dx3 * dy1) / det);
        for (var i = 0; i < Points.Count; i++)
        {
            double u = (Points[i].X - from.X) / from.Width, v = (Points[i].Y - from.Y) / from.Height;
            if (mode != 0) Points[i] = new((float)((1 - v) * ((1 - u) * a.X + u * b.X) + v * ((1 - u) * c.X + u * d.X)), (float)((1 - v) * ((1 - u) * a.Y + u * b.Y) + v * ((1 - u) * c.Y + u * d.Y)));
            else
            {
                var w = g * u + h * v + 1;
                Points[i] = new((float)(((b.X - a.X + g * b.X) * u + (c.X - a.X + h * c.X) * v + a.X) / w), (float)(((b.Y - a.Y + g * b.Y) * u + (c.Y - a.Y + h * c.Y) * v + a.Y) / w));
            }
        }
    }

    public void Replace(SKPath with)
    {
        Points.Clear();
        Types.Clear();
        _next = true;
        FillMode = with.FillType == SKPathFillType.EvenOdd ? 0 : 1;
        Append(with);
    }

    public void Reverse()
    {
        var (points, types) = (new List<SKPoint>(), new List<byte>());
        for (var end = Points.Count; end > 0;)
        {
            var start = end - 1;
            while (start > 0 && (Types[start] & Kind) != Start) start--;
            for (var i = end - 1; i >= start; i--)
            {
                points.Add(Points[i]);
                // The kind belongs to the way that leads to the point, and that is now the one that led away from it.
                types.Add(i == end - 1 ? Start : (byte)(Types[i + 1] & Kind));
            }
            if ((Types[end - 1] & Close) != 0) types[^1] |= Close;
            end = start;
        }
        Points.Clear();
        Types.Clear();
        Points.AddRange(points);
        Types.AddRange(types);
    }

    public RectF Bounds
    {
        get
        {
            if (Points.Count == 0) return default;
            using var p = ToSkia();
            return p.GetTightBounds(out var r) ? r : p.Bounds;
        }
    }

    /// <summary>Where the pieces begin and end, both with their points.</summary>
    public IEnumerable<(int From, int To, bool IsClosed)> Figures()
    {
        for (var i = 0; i < Points.Count;)
        {
            var from = i++;
            while (i < Points.Count && (Types[i] & Kind) != Start) i++;
            yield return (from, i - 1, (Types[i - 1] & Close) != 0);
        }
    }
}

/// <summary>Goes through the pieces of a path.</summary>
internal sealed class GpPathIterator(GpPath? path)
{
    public readonly GpPath Path = path?.Clone() ?? new();
    private int _figure, _marker, _kind, _to = -1;

    public void Rewind() => (_figure, _marker, _kind, _to) = (0, 0, 0, -1);

    public (int Count, int From, int To, bool IsClosed) NextFigure()
    {
        var f = Path.Figures().Skip(_figure).Take(1).ToList();
        if (f.Count == 0) return default;
        _figure++;
        (_kind, _to) = (f[0].From, f[0].To);
        return (_to - _kind + 1, _kind, _to, f[0].IsClosed);
    }
    public (int Count, int From, int To) NextMarker()
    {
        if (_marker >= Path.Points.Count) return default;
        var from = _marker;
        var to = from;
        while (to < Path.Points.Count - 1 && (Path.Types[to] & GpPath.Marker) == 0) to++;
        _marker = to + 1;
        return (to - from + 1, from, to);
    }
    /// <summary>The next points of one kind within the figure that was asked for last.</summary>
    public (int Count, byte Kind, int From, int To) NextKind()
    {
        if (_to < 0 || _kind >= _to) return default;
        var from = _kind;
        var kind = (byte)(Path.Types[from + 1] & GpPath.Kind);
        var to = from + 1;
        while (to < _to && (Path.Types[to + 1] & GpPath.Kind) == kind) to++;
        _kind = to;
        return (to - from + 1, kind, from, to);
    }
}

public static unsafe partial class Flat
{
    private static GpPath Path(nint p) => Of<GpPath>(p);
    private static GpPathIterator Iter(nint p) => Of<GpPathIterator>(p);

    public static void GdipCreatePath(int mode, nint* to) => Put(to, new GpPath(mode));
    public static void GdipCreatePath2(SKPoint* p, byte* types, int count, int mode, nint* to) => Put(to, new GpPath(Maths.Points(p, count), new ReadOnlySpan<byte>(types, count).ToArray(), mode));
    public static void GdipCreatePath2I(SKPointI* p, byte* types, int count, int mode, nint* to) => Put(to, new GpPath(Maths.Points(p, count), new ReadOnlySpan<byte>(types, count).ToArray(), mode));
    public static void GdipClonePath(nint p, nint* to) => Put(to, Path(p).Clone());
    public static void GdipDeletePath(nint p) => Handles.Release(p);
    public static void GdipResetPath(nint p) => Path(p).Reset();
    public static void GdipGetPointCount(nint p, int* to) => *to = Path(p).Points.Count;
    public static void GdipGetPathTypes(nint p, byte* to, int count) => Fill(to, Path(p).Types, count);
    public static void GdipGetPathPoints(nint p, SKPoint* to, int count) => Fill(to, Path(p).Points, count);
    public static void GdipGetPathData(nint p, PathData* to) { Fill(to->Points, Path(p).Points, to->Count); Fill(to->Types, Path(p).Types, to->Count); }
    public struct PathData { internal int Count; internal SKPoint* Points; internal byte* Types; }
    public static void GdipGetPathFillMode(nint p, int* to) => *to = Path(p).FillMode;
    public static void GdipSetPathFillMode(nint p, int to) => Path(p).FillMode = to;
    public static void GdipStartPathFigure(nint p) => Path(p).StartFigure();
    public static void GdipClosePathFigure(nint p) => Path(p).CloseFigure();
    public static void GdipClosePathFigures(nint p) => Path(p).CloseAll();
    public static void GdipSetPathMarker(nint p) => Path(p).SetMarker();
    public static void GdipClearPathMarkers(nint p) => Path(p).ClearMarkers();
    public static void GdipReversePath(nint p) => Path(p).Reverse();
    public static void GdipGetPathLastPoint(nint p, SKPoint* to) => *to = Path(p).Points is { Count: > 0 } all ? all[^1] : throw Maths.Wrong();

    public static void GdipAddPathLine(nint p, float x1, float y1, float x2, float y2) => Path(p).Lines([new(x1, y1), new(x2, y2)]);
    public static void GdipAddPathLine2(nint p, SKPoint* q, int count) => Path(p).Lines(Maths.Points(q, count));
    public static void GdipAddPathLine2I(nint p, SKPointI* q, int count) => Path(p).Lines(Maths.Points(q, count));
    public static void GdipAddPathArc(nint p, float x, float y, float w, float h, float start, float sweep) => Path(p).Arc(new(x, y, w, h), start, sweep);
    public static void GdipAddPathBezier(nint p, float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4) => Path(p).Curves([new(x1, y1), new(x2, y2), new(x3, y3), new(x4, y4)]);
    private static int Triples(int count) => count % 3 == 1 ? count : throw Maths.Wrong();
    public static void GdipAddPathBeziers(nint p, SKPoint* q, int count) => Path(p).Curves(Maths.Points(q, Triples(count)));
    public static void GdipAddPathBeziersI(nint p, SKPointI* q, int count) => Path(p).Curves(Maths.Points(q, Triples(count)));
    public static void GdipAddPathCurve2(nint p, SKPoint* q, int count, float tension) => Path(p).Spline(Maths.Points(q, count), tension, false);
    public static void GdipAddPathCurve2I(nint p, SKPointI* q, int count, float tension) => Path(p).Spline(Maths.Points(q, count), tension, false);
    public static void GdipAddPathCurve3(nint p, SKPoint* q, int count, int from, int pieces, float tension) => Path(p).Spline(Maths.Points(q, count), from, pieces, tension);
    public static void GdipAddPathCurve3I(nint p, SKPointI* q, int count, int from, int pieces, float tension) => Path(p).Spline(Maths.Points(q, count), from, pieces, tension);
    public static void GdipAddPathClosedCurve2(nint p, SKPoint* q, int count, float tension) => Path(p).Spline(Maths.Points(q, count), tension, true);
    public static void GdipAddPathClosedCurve2I(nint p, SKPointI* q, int count, float tension) => Path(p).Spline(Maths.Points(q, count), tension, true);
    public static void GdipAddPathRectangle(nint p, float x, float y, float w, float h) => Path(p).Rectangle(new(x, y, w, h));
    public static void GdipAddPathRectangles(nint p, RectF* r, int count) { for (var i = 0; i < count; i++) Path(p).Rectangle(r[i]); }
    public static void GdipAddPathRectanglesI(nint p, RectI* r, int count) { for (var i = 0; i < count; i++) Path(p).Rectangle(r[i]); }
    public static void GdipAddPathEllipse(nint p, float x, float y, float w, float h) => Path(p).Ellipse(new(x, y, w, h));
    public static void GdipAddPathPie(nint p, float x, float y, float w, float h, float start, float sweep) => Path(p).Pie(new(x, y, w, h), start, sweep);
    public static void GdipAddPathPolygon(nint p, SKPoint* q, int count) => Path(p).Polygon(Maths.Points(q, count));
    public static void GdipAddPathPolygonI(nint p, SKPointI* q, int count) => Path(p).Polygon(Maths.Points(q, count));
    public static void GdipAddPathPath(nint p, nint other, int connect) => Path(p).Append(Path(other), connect != 0);

    public static void GdipTransformPath(nint p, nint m) { if (m != 0) Path(p).Transform(Mat(m)); }
    public static void GdipFlattenPath(nint p, nint m, float flatness) => Path(p).Flatten(m == 0 ? null : Mat(m), flatness);
    public static void GdipWarpPath(nint p, nint m, SKPoint* q, int count, float x, float y, float w, float h, int mode, float flatness) =>
        Path(p).Warp(m == 0 ? null : Mat(m), Maths.Points(q, count is 3 or 4 ? count : throw Maths.Wrong()), new(x, y, w, h), mode, flatness);
    public static void GdipWidenPath(nint p, nint pen, nint m, float flatness)
    {
        var path = Path(p);
        if (m != 0) path.Transform(Mat(m));
        using var from = path.ToSkia();
        using var wide = Pen(pen).Outline(from, 1);
        path.Replace(wide);
        path.Flatten(null, flatness);
    }
    public static void GdipGetPathWorldBounds(nint p, RectF* to, nint m, nint pen)
    {
        var path = Path(p).Clone();
        if (m != 0) path.Transform(Mat(m));
        if (pen == 0 || path.Points.Count == 0) { *to = path.Bounds; return; }
        using var from = path.ToSkia();
        using var wide = Pen(pen).Outline(from, 1);
        *to = wide.TightBounds;
    }
    public static void GdipIsVisiblePathPoint(nint p, float x, float y, nint g, int* yes) { using var s = Path(p).ToSkia(); *yes = Told(s.Contains(x, y)); }
    public static void GdipIsOutlineVisiblePathPoint(nint p, float x, float y, nint pen, nint g, int* yes)
    {
        using var s = Path(p).ToSkia();
        using var wide = Pen(pen).Outline(s, 1);
        *yes = Told(wide.Contains(x, y));
    }

    public static void GdipCreatePathIter(nint* to, nint p) => Put(to, new GpPathIterator(If<GpPath>(p)));
    public static void GdipDeletePathIter(nint i) => Handles.Release(i);
    public static void GdipPathIterRewind(nint i) => Iter(i).Rewind();
    public static void GdipPathIterGetCount(nint i, int* to) => *to = Iter(i).Path.Points.Count;
    public static void GdipPathIterGetSubpathCount(nint i, int* to) => *to = Iter(i).Path.Figures().Count();
    public static void GdipPathIterHasCurve(nint i, int* yes) => *yes = Told(Iter(i).Path.Types.Exists(t => (t & GpPath.Kind) == GpPath.Curve));
    public static void GdipPathIterIsValid(nint i, int* yes) => *yes = 1;
    public static void GdipPathIterNextSubpath(nint i, int* count, int* from, int* to, int* closed) { (*count, *from, *to, var c) = Iter(i).NextFigure(); *closed = Told(c); }
    public static void GdipPathIterNextSubpathPath(nint i, int* count, nint path, int* closed) { (*count, var from, var to, var c) = Iter(i).NextFigure(); *closed = Told(c); Give(Iter(i), path, *count, from, to); }
    public static void GdipPathIterNextMarker(nint i, int* count, int* from, int* to) => (*count, *from, *to) = Iter(i).NextMarker();
    public static void GdipPathIterNextMarkerPath(nint i, int* count, nint path) { (*count, var from, var to) = Iter(i).NextMarker(); Give(Iter(i), path, *count, from, to); }
    public static void GdipPathIterNextPathType(nint i, int* count, byte* kind, int* from, int* to) => (*count, *kind, *from, *to) = Iter(i).NextKind();
    private static void Give(GpPathIterator i, nint path, int count, int from, int to)
    {
        if (path == 0) return;
        var p = Path(path);
        p.Reset();
        if (count > 0) p.Append(new GpPath(i.Path.Points[from..(to + 1)], i.Path.Types[from..(to + 1)], i.Path.FillMode), false);
    }
    public static void GdipPathIterEnumerate(nint i, int* done, SKPoint* points, byte* types, int count)
    {
        var p = Iter(i).Path;
        Fill(points, p.Points, count);
        Fill(types, p.Types, count);
        *done = Math.Min(count, p.Points.Count);
    }
    public static void GdipPathIterCopyData(nint i, int* done, SKPoint* points, byte* types, int from, int to)
    {
        var p = Iter(i).Path;
        *done = 0;
        if (from < 0 || to >= p.Points.Count || to < from) return;
        Fill(points, p.Points[from..(to + 1)], to - from + 1);
        Fill(types, p.Types[from..(to + 1)], to - from + 1);
        *done = to - from + 1;
    }
}
