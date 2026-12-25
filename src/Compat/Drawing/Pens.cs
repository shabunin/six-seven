using SkiaSharp;

namespace Portable.Drawing;

/// <summary>The end of a line as an app makes it: a shape to fill or to draw, in widths of the line; up is the way the line goes.</summary>
internal class GpCap
{
    public GpPath? Filled, Drawn;
    public int Base;
    public float Inset, Scale = 1;
    public int StrokeStart, StrokeEnd, StrokeJoin;
    public virtual GpCap Clone() => (GpCap)MemberwiseClone();

    /// <summary>How far before its end the line stops.</summary>
    public virtual float Short => Inset;

    public virtual SKPath Shape()
    {
        var to = new SKPath { FillType = SKPathFillType.Winding };
        if (Filled != null) { using var f = Filled.ToSkia(); to.AddPath(f); }
        if (Drawn != null)
        {
            using var d = Drawn.ToSkia();
            using var paint = new SKPaint { IsStroke = true, StrokeWidth = 1, StrokeCap = GpPen.CapOf(StrokeEnd), StrokeJoin = GpPen.JoinOf(StrokeJoin) };
            using var wide = new SKPath();
            paint.GetFillPath(d, wide);
            to.AddPath(wide);
        }
        return to;
    }
}

internal sealed class GpArrow : GpCap
{
    public float Height, Width, Middle;
    public bool IsFilled;

    public override float Short => IsFilled ? Math.Max(0, Height - Middle) : 0;
    public override SKPath Shape()
    {
        var to = new SKPath { FillType = SKPathFillType.Winding };
        to.MoveTo(-Width / 2, -Height);
        to.LineTo(0, 0);
        to.LineTo(Width / 2, -Height);
        if (IsFilled) { to.LineTo(0, -Height + Middle); to.Close(); return to; }
        using var paint = new SKPaint { IsStroke = true, StrokeWidth = 1, StrokeJoin = GpPen.JoinOf(StrokeJoin) };
        var wide = new SKPath();
        paint.GetFillPath(to, wide);
        to.Dispose();
        return wide;
    }
}

internal sealed class GpPen
{
    public GpBrush Brush;
    public float Width;
    public int Unit, Alignment, StartCap, EndCap, DashCap, Join, DashStyle;
    public float Miter = 10, DashOffset;
    public float[] Dash = [], Compound = [];
    public GpCap? OwnStart, OwnEnd;
    public SKMatrix Transform = SKMatrix.Identity;

    private const int Custom = 0xFF;

    public GpPen(GpBrush brush, float width, int unit) => (Brush, Width, Unit) = (brush, width, unit);
    public GpPen Clone()
    {
        var p = (GpPen)MemberwiseClone();
        (p.Brush, p.OwnStart, p.OwnEnd) = (Brush.Clone(), OwnStart?.Clone(), OwnEnd?.Clone());
        return p;
    }

    public static SKStrokeCap CapOf(int cap) => cap switch { 1 => SKStrokeCap.Square, 2 => SKStrokeCap.Round, _ => SKStrokeCap.Butt };
    public static SKStrokeJoin JoinOf(int join) => join switch { 1 => SKStrokeJoin.Bevel, 2 => SKStrokeJoin.Round, _ => SKStrokeJoin.Miter };

    public float[] Pattern => DashStyle switch { 0 => [], 1 => [3, 1], 2 => [1, 1], 3 => [3, 1, 1, 1], 4 => [3, 1, 1, 1, 1, 1], _ => Dash };

    public SKPathEffect? Dashes(float width)
    {
        var p = Pattern;
        if (p.Length == 0) return null;
        if (p.Length % 2 != 0) p = [.. p, .. p];
        return SKPathEffect.CreateDash([.. p.Select(d => Math.Max(d * width, 1e-3f))], DashOffset * width);
    }

    private bool HasEnds => StartCap != 0 || EndCap != 0;

    /// <summary>What the pen covers when it goes along a path.</summary>
    /// <param name="detail">How much larger it is going to be drawn: round things need more pieces then.</param>
    /// <param name="width">Not what the pen says: in the units of the path, and at least a point wide.</param>
    public SKPath Outline(SKPath path, float detail, float? width = null)
    {
        var w = width ?? Math.Max(Width, 1e-3f);
        var nib = Transform;
        (nib.TransX, nib.TransY) = (0, 0);
        if (!nib.IsIdentity && nib.CanInvert())
        {
            // The pen is drawn out or turned, and not the way it goes.
            using var other = new SKPath();
            path.Transform(nib.Inverse(), other);
            var plain = new GpPen(Brush, Width, Unit) { Alignment = Alignment, StartCap = StartCap, EndCap = EndCap, DashCap = DashCap, Join = Join, DashStyle = DashStyle, Miter = Miter, DashOffset = DashOffset, Dash = Dash, Compound = Compound, OwnStart = OwnStart, OwnEnd = OwnEnd };
            using var made = plain.Outline(other, detail * nib.Growth(), w);
            var back = new SKPath();
            made.Transform(nib, back);
            return back;
        }
        if (Alignment == 1 && IsClosed(path))
        {
            // Inside: twice as wide, and cut off at the edge.
            using var wide = Stroke(path, 2 * w, detail);
            return wide.Op(path, SKPathOp.Intersect) ?? new SKPath(wide);
        }
        if (!HasEnds) return Lines(path, w, detail);

        var to = new SKPath { FillType = SKPathFillType.Winding };
        using var rest = new SKPath();
        using var pieces = new SKPathMeasure(path, false, detail);
        do
        {
            var length = pieces.Length;
            if (length <= 0) continue;
            if (pieces.IsClosed) { pieces.GetSegment(0, length, rest, true); rest.Close(); continue; }
            var (a, b) = (End(to, pieces, StartCap, OwnStart, w, true), End(to, pieces, EndCap, OwnEnd, w, false));
            if (a + b < length) pieces.GetSegment(a, length - b, rest, true);
        } while (pieces.NextContour());
        using var body = Lines(rest, w, detail);
        to.AddPath(body);
        return to;
    }
    private static bool IsClosed(SKPath p) { using var m = new SKPathMeasure(p); return m.IsClosed; }

    /// <summary>Puts an end on a piece, and tells how much shorter that has to become.</summary>
    private static float End(SKPath to, SKPathMeasure piece, int cap, GpCap? own, float w, bool isStart)
    {
        if (cap == 0 || !piece.GetPositionAndTangent(isStart ? 0 : piece.Length, out var p, out var t)) return 0;
        if (isStart) t = new(-t.X, -t.Y);
        // Up in the shape is the way out of the line.
        var scale = cap == Custom ? w * (own?.Scale ?? 1) : w;
        var place = Maths.Matrix(t.Y * scale, -t.X * scale, t.X * scale, t.Y * scale, p.X, p.Y);
        using var s = new SKPath { FillType = SKPathFillType.Winding };
        var shorter = 0f;
        switch (cap)
        {
            case 1: s.AddRect(new(-.5f, -.01f, .5f, .5f)); break;
            case 2: s.AddCircle(0, 0, .5f); break;
            case 3: s.AddPoly([new(-.5f, 0), new(0, .5f), new(.5f, 0)]); break;
            case 0x11: s.AddRect(new(-.7071f, -.7071f, .7071f, .7071f)); break;
            case 0x12: s.AddCircle(0, 0, 1); break;
            case 0x13: s.AddPoly([new(0, -1), new(1, 0), new(0, 1), new(-1, 0)]); break;
            case 0x14: s.AddPoly([new(-1, -1.732f), new(0, 0), new(1, -1.732f)]); shorter = 1 * w; break;
            case Custom when own != null:
                using (var shape = own.Shape()) s.AddPath(shape);
                shorter = own.Short * scale;
                break;
        }
        s.Transform(place);
        to.AddPath(s);
        return shorter;
    }

    private SKPath Lines(SKPath path, float w, float detail)
    {
        if (Compound.Length < 2) return Stroke(path, w, detail);
        // Several lines beside each other, the same on both sides: each pair is a wide one without its middle.
        var to = new SKPath();
        for (var i = 0; i + 1 < Compound.Length; i += 2)
        {
            var (a, b) = (Compound[i], Compound[i + 1]);
            if (a >= .5f) break;
            using var outer = Stroke(path, w * (1 - 2 * a), detail);
            using var inner = b < .5f ? Stroke(path, w * (1 - 2 * b), detail) : null;
            using var ring = inner == null ? new SKPath(outer) : outer.Op(inner, SKPathOp.Difference);
            if (ring != null) to.AddPath(ring);
        }
        return to;
    }
    private SKPath Stroke(SKPath path, float w, float detail)
    {
        using var effect = Dashes(w);
        using var paint = new SKPaint { IsStroke = true, StrokeWidth = w, StrokeJoin = JoinOf(Join), StrokeMiter = Math.Max(Miter, 1), StrokeCap = effect == null ? SKStrokeCap.Butt : CapOf(DashCap), PathEffect = effect };
        var to = new SKPath();
        paint.GetFillPath(path, to, Math.Max(detail, .01f));
        return to;
    }
}

public static unsafe partial class Flat
{
    private static GpPen Pen(nint p) => Of<GpPen>(p);
    private static GpCap Cap(nint c) => Of<GpCap>(c);
    private static GpArrow Arrow(nint c) => Of<GpArrow>(c);

    public static void GdipCreatePen1(uint color, float width, int unit, nint* to) => Put(to, new GpPen(new SolidBrush(color), width, unit));
    public static void GdipCreatePen2(nint brush, float width, int unit, nint* to) => Put(to, new GpPen(Brush(brush).Clone(), width, unit));
    public static void GdipClonePen(nint p, nint* to) => Put(to, Pen(p).Clone());
    public static void GdipDeletePen(nint p) => Handles.Release(p);
    public static void GdipGetPenWidth(nint p, float* to) => *to = Pen(p).Width;
    public static void GdipSetPenWidth(nint p, float to) => Pen(p).Width = to;
    public static void GdipGetPenMode(nint p, int* to) => *to = Pen(p).Alignment;
    public static void GdipSetPenMode(nint p, int to) => Pen(p).Alignment = to;
    public static void GdipGetPenColor(nint p, uint* to) => *to = Pen(p).Brush is SolidBrush b ? b.Color : throw Maths.Wrong();
    public static void GdipSetPenColor(nint p, uint to) => Pen(p).Brush = new SolidBrush(to);
    public static void GdipGetPenBrushFill(nint p, nint* to) => Put(to, Pen(p).Brush.Clone());
    public static void GdipSetPenBrushFill(nint p, nint to) => Pen(p).Brush = Brush(to).Clone();
    public static void GdipGetPenFillType(nint p, int* to) => *to = Pen(p).Brush switch { SolidBrush => 0, HatchBrush => 1, TextureBrush => 2, PathBrush => 3, _ => 4 };
    public static void GdipGetPenMiterLimit(nint p, float* to) => *to = Pen(p).Miter;
    public static void GdipSetPenMiterLimit(nint p, float to) => Pen(p).Miter = Math.Max(to, 1);
    public static void GdipGetPenLineJoin(nint p, int* to) => *to = Pen(p).Join;
    public static void GdipSetPenLineJoin(nint p, int to) => Pen(p).Join = to;
    public static void GdipGetPenStartCap(nint p, int* to) => *to = Pen(p).StartCap;
    public static void GdipSetPenStartCap(nint p, int to) => Pen(p).StartCap = to;
    public static void GdipGetPenEndCap(nint p, int* to) => *to = Pen(p).EndCap;
    public static void GdipSetPenEndCap(nint p, int to) => Pen(p).EndCap = to;
    public static void GdipSetPenLineCap197819(nint p, int start, int end, int dash) => (Pen(p).StartCap, Pen(p).EndCap, Pen(p).DashCap) = (start, end, dash);
    public static void GdipGetPenCustomStartCap(nint p, nint* to) => Put(to, Pen(p).OwnStart?.Clone() ?? throw Maths.Wrong());
    public static void GdipSetPenCustomStartCap(nint p, nint to) => (Pen(p).OwnStart, Pen(p).StartCap) = (If<GpCap>(to)?.Clone(), to == 0 ? 0 : 0xFF);
    public static void GdipGetPenCustomEndCap(nint p, nint* to) => Put(to, Pen(p).OwnEnd?.Clone() ?? throw Maths.Wrong());
    public static void GdipSetPenCustomEndCap(nint p, nint to) => (Pen(p).OwnEnd, Pen(p).EndCap) = (If<GpCap>(to)?.Clone(), to == 0 ? 0 : 0xFF);
    public static void GdipGetPenDashStyle(nint p, int* to) => *to = Pen(p).DashStyle;
    public static void GdipSetPenDashStyle(nint p, int to) => Pen(p).DashStyle = to;
    public static void GdipGetPenDashCap197819(nint p, int* to) => *to = Pen(p).DashCap;
    public static void GdipSetPenDashCap197819(nint p, int to) => Pen(p).DashCap = to;
    public static void GdipGetPenDashOffset(nint p, float* to) => *to = Pen(p).DashOffset;
    public static void GdipSetPenDashOffset(nint p, float to) => Pen(p).DashOffset = to;
    public static void GdipGetPenDashCount(nint p, int* to) => *to = Pen(p).Pattern.Length;
    public static void GdipGetPenDashArray(nint p, float* to, int count) => Fill(to, Pen(p).Pattern, count);
    public static void GdipSetPenDashArray(nint p, float* from, int count) =>
        (Pen(p).Dash, Pen(p).DashStyle) = (Floats(from, count) is { Length: > 0 } d && Array.TrueForAll(d, x => x > 0) ? d : throw Maths.Wrong(), 5);
    public static void GdipGetPenCompoundCount(nint p, int* to) => *to = Pen(p).Compound.Length;
    public static void GdipGetPenCompoundArray(nint p, float* to, int count) => Fill(to, Pen(p).Compound, count);
    public static void GdipSetPenCompoundArray(nint p, float* from, int count) => Pen(p).Compound = count > 0 && count % 2 == 0 ? Floats(from, count) : throw Maths.Wrong();
    public static void GdipGetPenTransform(nint p, nint m) => Mat(m) = Pen(p).Transform;
    public static void GdipSetPenTransform(nint p, nint m) => Pen(p).Transform = Mat(m);
    public static void GdipResetPenTransform(nint p) => Pen(p).Transform = SKMatrix.Identity;
    public static void GdipMultiplyPenTransform(nint p, nint m, int order) => Pen(p).Transform = Pen(p).Transform.Join(Mat(m), order);
    public static void GdipTranslatePenTransform(nint p, float x, float y, int order) => Pen(p).Transform = Pen(p).Transform.Moved(x, y, order);
    public static void GdipScalePenTransform(nint p, float x, float y, int order) => Pen(p).Transform = Pen(p).Transform.Scaled(x, y, order);
    public static void GdipRotatePenTransform(nint p, float angle, int order) => Pen(p).Transform = Pen(p).Transform.Turned(angle, order);

    public static void GdipCreateCustomLineCap(nint filled, nint drawn, int cap, float inset, nint* to) =>
        Put(to, new GpCap { Filled = If<GpPath>(filled)?.Clone(), Drawn = If<GpPath>(drawn)?.Clone(), Base = cap, Inset = inset });
    public static void GdipCloneCustomLineCap(nint c, nint* to) => Put(to, Cap(c).Clone());
    public static void GdipDeleteCustomLineCap(nint c) => Handles.Release(c);
    public static void GdipGetCustomLineCapType(nint c, int* to) => *to = Told(Cap(c) is GpArrow);
    public static void GdipGetCustomLineCapBaseCap(nint c, int* to) => *to = Cap(c).Base;
    public static void GdipSetCustomLineCapBaseCap(nint c, int to) => Cap(c).Base = to;
    public static void GdipGetCustomLineCapBaseInset(nint c, float* to) => *to = Cap(c).Inset;
    public static void GdipSetCustomLineCapBaseInset(nint c, float to) => Cap(c).Inset = to;
    public static void GdipGetCustomLineCapWidthScale(nint c, float* to) => *to = Cap(c).Scale;
    public static void GdipSetCustomLineCapWidthScale(nint c, float to) => Cap(c).Scale = to;
    public static void GdipGetCustomLineCapStrokeJoin(nint c, int* to) => *to = Cap(c).StrokeJoin;
    public static void GdipSetCustomLineCapStrokeJoin(nint c, int to) => Cap(c).StrokeJoin = to;
    public static void GdipGetCustomLineCapStrokeCaps(nint c, int* start, int* end) => (*start, *end) = (Cap(c).StrokeStart, Cap(c).StrokeEnd);
    public static void GdipSetCustomLineCapStrokeCaps(nint c, int start, int end) => (Cap(c).StrokeStart, Cap(c).StrokeEnd) = (start, end);
    public static void GdipCreateAdjustableArrowCap(float height, float width, int filled, nint* to) => Put(to, new GpArrow { Height = height, Width = width, IsFilled = filled != 0, Base = 3 });
    public static void GdipGetAdjustableArrowCapHeight(nint c, float* to) => *to = Arrow(c).Height;
    public static void GdipSetAdjustableArrowCapHeight(nint c, float to) => Arrow(c).Height = to;
    public static void GdipGetAdjustableArrowCapWidth(nint c, float* to) => *to = Arrow(c).Width;
    public static void GdipSetAdjustableArrowCapWidth(nint c, float to) => Arrow(c).Width = to;
    public static void GdipGetAdjustableArrowCapMiddleInset(nint c, float* to) => *to = Arrow(c).Middle;
    public static void GdipSetAdjustableArrowCapMiddleInset(nint c, float to) => Arrow(c).Middle = to;
    public static void GdipGetAdjustableArrowCapFillState(nint c, int* to) => *to = Told(Arrow(c).IsFilled);
    public static void GdipSetAdjustableArrowCapFillState(nint c, int to) => Arrow(c).IsFilled = to != 0;
}
