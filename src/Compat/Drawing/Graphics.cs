using SkiaSharp;

namespace Portable.Drawing;

/// <summary>What draws on a picture. Without one it only measures.</summary>
internal sealed class GpGraphics
{
    public const int Pixel = 2;

    private sealed class State
    {
        /// <summary>From the page to the points: in a container it is what was outside.</summary>
        public SKMatrix Base = SKMatrix.Identity, World = SKMatrix.Identity;
        public int PageUnit = 1, Smoothing, Interpolation = 3, Offset, TextHint, Contrast = 4, Compositing, CompositingQuality;
        public float PageScale = 1;
        /// <summary>In points of the picture, so it stays where it is when the world moves.</summary>
        public GpRegion Clip = new(), Outside = new();
        public SKPointI Origin;
        public State Clone() { var s = (State)MemberwiseClone(); (s.Clip, s.Outside) = (Clip.Clone(), Outside.Clone()); return s; }
    }

    public IGround? Target { get; }
    private State _now = new();
    private readonly List<(int Number, State State)> _kept = [];
    private int _last;

    public GpGraphics(GpBitmap? target)
    {
        Target = target;
        _ = target?.Canvas;
    }
    public GpGraphics(Dc dc)
    {
        Target = dc.Ground;
        _now.Base = SKMatrix.CreateTranslation(dc.Origin.X, dc.Origin.Y);
        _now.Outside = dc.Clip.Clone();
    }

    // A screen gives its own number and no other: a picture says what it was made for.
    public float DpiX => (float)(Target?.DpiX ?? 96);
    public float DpiY => (float)(Target?.DpiY ?? 96);

    /// <summary>What belongs to no unit is a point on a screen, and a hundredth of an inch on paper.</summary>
    private float PerInchHere(int unit, float dpi) => unit == 1 && Target is Pages ? dpi / 100 : PerInch(unit, dpi);
    public static float PerInch(int unit, float dpi) => unit switch { 3 => dpi / 72, 4 => dpi, 5 => dpi / 300, 6 => dpi / 25.4f, _ => 1 };
    private SKMatrix Page => SKMatrix.CreateScale(PerInchHere(_now.PageUnit, DpiX) * _now.PageScale, PerInchHere(_now.PageUnit, DpiY) * _now.PageScale);
    private SKMatrix Device => SKMatrix.Concat(_now.Base, Page);
    private SKMatrix Total => SKMatrix.Concat(Device, _now.World);

    /// <summary>The height of a font in the units of the world.</summary>
    public float EmOf(GpFont font) => font.Unit == 0 ? font.Size : font.Pixels(DpiY) / (PerInchHere(_now.PageUnit, DpiY) * _now.PageScale);

    public int PageUnit { get => _now.PageUnit; set => _now.PageUnit = value is >= 1 and <= 6 ? value : throw Maths.Wrong(); }
    public float PageScale { get => _now.PageScale; set => _now.PageScale = value > 0 ? value : throw Maths.Wrong(); }
    public int Smoothing { get => _now.Smoothing; set => _now.Smoothing = value is >= 0 and <= 5 ? value : throw Maths.Wrong(); }
    public int Interpolation { get => _now.Interpolation; set => _now.Interpolation = value is >= 0 and <= 7 ? value switch { 0 or 1 => 3, 2 => 7, _ => value } : throw Maths.Wrong(); }
    public int Offset { get => _now.Offset; set => _now.Offset = value is >= 0 and <= 4 ? value : throw Maths.Wrong(); }
    public int TextHint { get => _now.TextHint; set => _now.TextHint = value; }
    public int Contrast { get => _now.Contrast; set => _now.Contrast = value; }
    public int Compositing { get => _now.Compositing; set => _now.Compositing = value; }
    public int CompositingQuality { get => _now.CompositingQuality; set => _now.CompositingQuality = value; }
    public SKPointI Origin { get => _now.Origin; set => _now.Origin = value; }
    public SKMatrix World { get => _now.World; set => _now.World = value; }

    private bool IsSmooth => _now.Smoothing is 2 or 4 or 5;
    // The middle of a point is where its number is, unless the program wants it half a point further.
    private float Half => _now.Offset is 2 or 4 ? 0 : .5f;
    private float HalfHard => Half == 0 ? -1 / 64f : .5f - 1 / 64f;

    private SKSamplingOptions Sampling(float growth) => _now.Interpolation switch
    {
        5 => new(SKFilterMode.Nearest),
        7 or 4 when growth >= 1 => new(SKCubicResampler.CatmullRom),
        4 or 6 or 7 => new(SKFilterMode.Linear, SKMipmapMode.Linear),
        _ => new(SKFilterMode.Linear),
    };

    // What was set is kept and comes back.

    public int Keep() { _kept.Add((++_last, _now.Clone())); return _last; }
    public void Back(int number)
    {
        var at = _kept.FindIndex(k => k.Number == number);
        if (at < 0) return;
        _now = _kept[at].State;
        _kept.RemoveRange(at, _kept.Count - at);
    }
    public int Open(SKMatrix between)
    {
        var n = Keep();
        var inside = Outer;
        _now = new() { Base = SKMatrix.Concat(Total, between), PageUnit = Pixel, Outside = inside };
        return n;
    }

    // Where it may draw.

    private GpRegion Outer { get { var r = _now.Clip.Clone(); r.Combine(_now.Outside, GpRegion.Intersect); return r; } }

    public void Clip(GpRegion with, int how) { var r = with.Clone(); r.Transform(Total); _now.Clip.Combine(r, how); }
    public void ClipAs(GpGraphics other, int how) => _now.Clip.Combine(other._now.Clip, how);
    public void ClipOff() => _now.Clip = new();
    public void ClipMove(float x, float y) { var v = Total.MapVector(x, y); _now.Clip.Transform(SKMatrix.CreateTranslation(v.X, v.Y)); }
    public GpRegion ClipNow => InWorld(_now.Clip.Clone());
    private GpRegion InWorld(GpRegion r) { r.Transform(Total.Inverse()); return r; }
    public GpRegion Visible
    {
        get
        {
            var r = Outer;
            r.Combine(new(Target == null ? new SKRect(0, 0, Gui.Screen.Width, Gui.Screen.Height) : new SKRect(0, 0, Target.Width, Target.Height)), GpRegion.Intersect);
            return InWorld(r);
        }
    }

    /// <summary>0 is the world, 1 the page, 2 the points.</summary>
    public SKMatrix Between(int to, int from)
    {
        SKMatrix Of(int space) => space switch { 0 => Total, 1 => Device, 2 => SKMatrix.Identity, _ => throw Maths.Wrong() };
        return SKMatrix.Concat(Of(to).Inverse(), Of(from));
    }

    // Drawing.

    private void On(SKMatrix matrix, Action<SKCanvas> draw)
    {
        if (Target?.Canvas is not { } c) return;
        c.Save();
        try
        {
            foreach (var r in (ReadOnlySpan<GpRegion>)[_now.Outside, _now.Clip])
            {
                if (r.Shape is not { } shape) continue;
                c.SetMatrix(SKMatrix.CreateTranslation(HalfHard, HalfHard));
                if (shape.IsRect) c.ClipRect(shape.Bounds); else c.ClipPath(shape);
            }
            c.SetMatrix(matrix);
            draw(c);
        }
        finally { c.Restore(); }
        Target.Drawn();
    }

    private SKPaint PaintOf(GpBrush? brush, SKMatrix matrix, float half, bool smooth)
    {
        var p = new SKPaint { IsAntialias = smooth, BlendMode = _now.Compositing == 1 ? SKBlendMode.Src : SKBlendMode.SrcOver };
        var growth = matrix.Growth();
        brush?.Into(p, new(matrix, _now.Origin, growth > 0 ? half / growth : 0, Sampling(growth)));
        return p;
    }

    public void Clear(uint color) => On(SKMatrix.Identity, c =>
    {
        using var p = new SKPaint { Color = color, BlendMode = SKBlendMode.Src };
        c.DrawPaint(p);
    });

    public void Fill(SKPath path, GpBrush brush, bool hard = false)
    {
        var half = IsSmooth && !hard ? Half : HalfHard;
        var m = Total.Moved(half, half, 1);
        On(m, c =>
        {
            using var p = PaintOf(brush, m, half, IsSmooth && !hard);
            if (path.IsRect) c.DrawRect(path.Bounds, p); else c.DrawPath(path, p);
        });
    }
    public void Fill(GpRegion region, GpBrush brush)
    {
        if (region.Shape is { } s) { Fill(s, brush, true); return; }
        On(Total, c => { using var p = PaintOf(brush, Total, 0, false); c.DrawPaint(p); });
    }

    public void Draw(SKPath path, GpPen pen)
    {
        var (total, half) = (Total, Half);
        var growth = total.Growth();
        if (growth <= 0) return;
        // Nothing gets thinner than a point.
        var width = Math.Max(pen.Width, 1 / growth);
        var m = total.Moved(half, half, 1);
        // The thinnest lines of Skia begin with the point after the half, so short pieces have to begin with the whole.
        if (!IsSmooth && pen.DashStyle != 0 && width * growth <= 1.5f) m = total.Moved(1 / 64f, 1 / 64f, 1);
        var thin = Target is not Pages && !IsSmooth && width * growth <= 1.5f && pen is { OwnStart: null, OwnEnd: null, StartCap: < 3, EndCap: < 3 };
        On(m, c =>
        {
            if (thin)
            {
                using var p = PaintOf(pen.Brush, m, half, false);
                using var dashes = pen.Dashes(width);
                (p.Style, p.StrokeWidth, p.StrokeCap, p.PathEffect) = (SKPaintStyle.Stroke, 0, dashes == null ? SKStrokeCap.Square : SKStrokeCap.Butt, dashes);
                c.DrawPath(path, p);
                return;
            }
            using var outline = pen.Outline(path, growth, width);
            using var f = PaintOf(pen.Brush, m, half, IsSmooth);
            if (!IsSmooth) c.Translate(-1 / 64f / growth, -1 / 64f / growth);
            c.DrawPath(outline, f);
        });
    }

    public void Text(string text, GpFont font, RectF box, GpFormat format, GpBrush brush)
    {
        if (text.Length == 0) return;
        var vertical = (format.Flags & GpFormat.Vertical) != 0;
        var inside = vertical ? new RectF(0, 0, box.Height, box.Width) : box;
        var layout = new TextLayout(text, font, EmOf(font), inside, format);
        // Downwards: the lines begin on the right.
        var m = vertical ? SKMatrix.Concat(Total, SKMatrix.Concat(SKMatrix.CreateTranslation(box.X + (box.Width > 0 ? box.Width : layout.Box.Height), box.Y), Maths.Turn(90))) : Total;
        On(m, c =>
        {
            if ((format.Flags & GpFormat.NoClip) == 0 && box is { Width: > 0 } or { Height: > 0 })
                c.ClipRect(new(inside.Width > 0 ? inside.X : -1e6f, inside.Height > 0 ? inside.Y : -1e6f, inside.Width > 0 ? inside.X + inside.Width : 1e6f, inside.Height > 0 ? inside.Y + inside.Height : 1e6f));
            using var p = PaintOf(brush, m, 0, true);
            layout.Draw(c, p, _now.TextHint is 1 or 2 ? SKFontEdging.Alias : SKFontEdging.Antialias);
        });
    }

    /// <summary>Single signs, each at a place that the program says.</summary>
    public void Signs(string text, GpFont font, SKPoint[] at, GpBrush brush, SKMatrix turned)
    {
        var f = font.Family.Of(font.Style);
        var m = SKMatrix.Concat(Total, turned);
        On(m, c =>
        {
            using var p = PaintOf(brush, m, 0, true);
            using var s = new SKFont(f.Face.Typeface, EmOf(font)) { Subpixel = true, Embolden = f.MadeBold, SkewX = f.MadeOblique ? -.25f : 0, Edging = _now.TextHint is 1 or 2 ? SKFontEdging.Alias : SKFontEdging.Antialias };
            for (var i = 0; i < text.Length && i < at.Length; i++) c.DrawText(text.Substring(i, 1), at[i].X, at[i].Y, SKTextAlign.Left, s, p);
        });
    }

    // Pictures.

    /// <summary>How large a picture is when nobody says it: as it was on the device that it was made for.</summary>
    public (float Width, float Height) SizeOf(GpBitmap image, float width, float height)
    {
        var p = Page;
        return (width * DpiX / (float)image.DpiX / p.ScaleX, height * DpiY / (float)image.DpiY / p.ScaleY);
    }
    public static RectF PartOf(GpBitmap image, RectF part, int unit) =>
        unit is Pixel or 0 or 1 ? part : new(part.X * PerInch(unit, (float)image.DpiX), part.Y * PerInch(unit, (float)image.DpiY), part.Width * PerInch(unit, (float)image.DpiX), part.Height * PerInch(unit, (float)image.DpiY));

    public void Image(GpBitmap image, RectF from, SKPoint a, SKPoint b, SKPoint d, GpAttributes? changes = null)
    {
        if (from.Width == 0 || from.Height == 0) return;
        // Both may be written from the right to the left: then it is turned over.
        var upright = new SKRect(Math.Min(from.X, from.X + from.Width), Math.Min(from.Y, from.Y + from.Height), Math.Max(from.X, from.X + from.Width), Math.Max(from.Y, from.Y + from.Height));
        var place = Flat.Between(from, a, b, d);
        var m = SKMatrix.Concat(Total, place);
        if (!m.CanInvert()) return;
        var changed = changes?.Apply(image, ImageAdjust.Bitmap) ?? image;
        try
        {
            using var picture = changed.ToImage();
            var whole = new SKRect(0, 0, picture.Width, picture.Height);
            On(m, c =>
            {
                using var p = PaintOf(null, m, 0, IsSmooth);
                var exact = m is { SkewX: 0, SkewY: 0, ScaleX: 1, ScaleY: 1 } && m.TransX == MathF.Round(m.TransX) && m.TransY == MathF.Round(m.TransY);
                if (exact && whole.Contains(upright)) { c.DrawImage(picture, upright, upright, SKSamplingOptions.Default, p); return; }
                var (across, down) = changes?.Wrap switch { 0 => (SKShaderTileMode.Repeat, SKShaderTileMode.Repeat), 1 => (SKShaderTileMode.Mirror, SKShaderTileMode.Repeat), 2 => (SKShaderTileMode.Repeat, SKShaderTileMode.Mirror), 3 => (SKShaderTileMode.Mirror, SKShaderTileMode.Mirror), _ => (SKShaderTileMode.Decal, SKShaderTileMode.Decal) };
                // The middles of the points lie on each other, not their corners: a picture that grows moves up and to the left by that.
                var put = m.Moved(HalfHard, HalfHard, 1);
                var grown = Half == 0 ? m : m.Moved(Half, Half, 1).Moved(-Half, -Half, Maths.Prepend);
                using var shader = picture.ToShader(across, down, Sampling(m.Growth()), SKMatrix.Concat(put.Inverse(), grown));
                p.Shader = shader;
                c.SetMatrix(put);
                c.DrawRect(upright, p);
            });
        }
        finally { if (changed != image) changed.Dispose(); }
    }
    public void Image(GpBitmap image, RectF from, RectF to, GpAttributes? changes = null) => Image(image, from, new(to.X, to.Y), new(to.X + to.Width, to.Y), new(to.X, to.Y + to.Height), changes);
    public void Image(GpBitmap image, float x, float y, RectF from)
    {
        var (w, h) = SizeOf(image, from.Width, from.Height);
        Image(image, from, new(x, y, w, h));
    }
}

public static unsafe partial class Flat
{
    private static GpGraphics Canvas(nint g) => Of<GpGraphics>(g);

    public static void GdipGetImageGraphicsContext(nint image, nint* to) => Put(to, new GpGraphics(Bits(image)));
    public static void GdipCreateFromHDC(nint dc, nint* to) => Put(to, Handles.Find<Dc>(dc) is { } d ? new GpGraphics(d) : new GpGraphics((GpBitmap?)null));
    public static void GdipCreateFromHDC2(nint dc, nint device, nint* to) => GdipCreateFromHDC(dc, to);
    public static void GdipCreateFromHWND(nint window, nint* to) => Put(to, new GpGraphics((GpBitmap?)null));
    public static void GdipDeleteGraphics(nint g) => Handles.Release(g);
    public static void GdipFlush(nint g, int how) => Canvas(g).Target?.Sync();
    public static void GdipGetDC(nint g, nint* to) => Put(to, Canvas(g).Target is Pages p ? new Dc(null) { Pages = p } : new Dc(Canvas(g).Target as GpBitmap));
    public static void GdipReleaseDC(nint g, nint dc) { Canvas(g); Handles.Release(dc); }

    // How it draws.

    public static void GdipGetDpiX(nint g, float* to) => *to = Canvas(g).DpiX;
    public static void GdipGetDpiY(nint g, float* to) => *to = Canvas(g).DpiY;
    public static void GdipGetPageUnit(nint g, int* to) => *to = Canvas(g).PageUnit;
    public static void GdipSetPageUnit(nint g, int to) => Canvas(g).PageUnit = to;
    public static void GdipGetPageScale(nint g, float* to) => *to = Canvas(g).PageScale;
    public static void GdipSetPageScale(nint g, float to) => Canvas(g).PageScale = to;
    public static void GdipGetSmoothingMode(nint g, int* to) => *to = Canvas(g).Smoothing switch { 2 or 5 => 4, 0 or 1 => 3, var s => s };
    public static void GdipSetSmoothingMode(nint g, int to) => Canvas(g).Smoothing = to;
    public static void GdipGetInterpolationMode(nint g, int* to) => *to = Canvas(g).Interpolation;
    public static void GdipSetInterpolationMode(nint g, int to) => Canvas(g).Interpolation = to;
    public static void GdipGetPixelOffsetMode(nint g, int* to) => *to = Canvas(g).Offset;
    public static void GdipSetPixelOffsetMode(nint g, int to) => Canvas(g).Offset = to;
    public static void GdipGetTextRenderingHint(nint g, int* to) => *to = Canvas(g).TextHint;
    public static void GdipSetTextRenderingHint(nint g, int to) => Canvas(g).TextHint = to;
    public static void GdipGetTextContrast(nint g, uint* to) => *to = (uint)Canvas(g).Contrast;
    public static void GdipSetTextContrast(nint g, uint to) => Canvas(g).Contrast = (int)to;
    public static void GdipGetCompositingMode(nint g, int* to) => *to = Canvas(g).Compositing;
    public static void GdipSetCompositingMode(nint g, int to) => Canvas(g).Compositing = to;
    public static void GdipGetCompositingQuality(nint g, int* to) => *to = Canvas(g).CompositingQuality;
    public static void GdipSetCompositingQuality(nint g, int to) => Canvas(g).CompositingQuality = to;
    public static void GdipGetRenderingOrigin(nint g, int* x, int* y) => (*x, *y) = (Canvas(g).Origin.X, Canvas(g).Origin.Y);
    public static void GdipSetRenderingOrigin(nint g, int x, int y) => Canvas(g).Origin = new(x, y);
    public static void GdipGetNearestColor(nint g, uint* color) => Canvas(g);

    public static void GdipGetWorldTransform(nint g, nint m) => Mat(m) = Canvas(g).World;
    public static void GdipSetWorldTransform(nint g, nint m) => Canvas(g).World = Mat(m).CanInvert() ? Mat(m) : throw Maths.Wrong();
    public static void GdipResetWorldTransform(nint g) => Canvas(g).World = SKMatrix.Identity;
    public static void GdipMultiplyWorldTransform(nint g, nint m, int order) => Canvas(g).World = Canvas(g).World.Join(Mat(m), order);
    public static void GdipTranslateWorldTransform(nint g, float x, float y, int order) => Canvas(g).World = Canvas(g).World.Moved(x, y, order);
    public static void GdipScaleWorldTransform(nint g, float x, float y, int order) => Canvas(g).World = x != 0 && y != 0 ? Canvas(g).World.Scaled(x, y, order) : throw Maths.Wrong();
    public static void GdipRotateWorldTransform(nint g, float angle, int order) => Canvas(g).World = Canvas(g).World.Turned(angle, order);
    public static void GdipTransformPoints(nint g, int to, int from, SKPoint* p, int count) { var m = Canvas(g).Between(to, from); for (var i = 0; i < count; i++) p[i] = m.MapPoint(p[i]); }
    public static void GdipTransformPointsI(nint g, int to, int from, SKPointI* p, int count) { var m = Canvas(g).Between(to, from); for (var i = 0; i < count; i++) p[i] = SKPointI.Round(m.MapPoint(p[i])); }

    public static void GdipSaveGraphics(nint g, uint* to) => *to = (uint)Canvas(g).Keep();
    public static void GdipRestoreGraphics(nint g, uint to) => Canvas(g).Back((int)to);
    public static void GdipBeginContainer(nint g, RectF* to, RectF* from, int unit, uint* state) =>
        *state = (uint)Canvas(g).Open(Between(new(from->X * GpGraphics.PerInch(unit, Canvas(g).DpiX), from->Y * GpGraphics.PerInch(unit, Canvas(g).DpiY), from->Width * GpGraphics.PerInch(unit, Canvas(g).DpiX), from->Height * GpGraphics.PerInch(unit, Canvas(g).DpiY)),
            new(to->X, to->Y), new(to->X + to->Width, to->Y), new(to->X, to->Y + to->Height)));
    public static void GdipBeginContainer2(nint g, uint* state) => *state = (uint)Canvas(g).Open(SKMatrix.Identity);
    public static void GdipEndContainer(nint g, uint state) => Canvas(g).Back((int)state);

    public static void GdipSetClipGraphics(nint g, nint other, int how) => Canvas(g).ClipAs(Canvas(other), how);
    public static void GdipSetClipRect(nint g, float x, float y, float w, float h, int how) => Canvas(g).Clip(new(Upright(new(x, y, w, h))), how);
    public static void GdipSetClipPath(nint g, nint path, int how) => Canvas(g).Clip(new(Path(path).ToSkia()), how);
    public static void GdipSetClipRegion(nint g, nint region, int how) => Canvas(g).Clip(Region(region), how);
    public static void GdipResetClip(nint g) => Canvas(g).ClipOff();
    public static void GdipTranslateClip(nint g, float x, float y) => Canvas(g).ClipMove(x, y);
    public static void GdipGetClip(nint g, nint to) => Region(to).Combine(Canvas(g).ClipNow, GpRegion.Replace);
    public static void GdipGetClipBounds(nint g, RectF* to) => *to = Canvas(g).ClipNow.Bounds;
    public static void GdipIsClipEmpty(nint g, int* yes) => *yes = Told(Canvas(g).ClipNow.IsEmpty);
    public static void GdipGetVisibleClipBounds(nint g, RectF* to) => *to = Canvas(g).Visible.Bounds;
    public static void GdipIsVisibleClipEmpty(nint g, int* yes) => *yes = Told(Canvas(g).Visible.IsEmpty);
    public static void GdipIsVisiblePoint(nint g, float x, float y, int* yes) => *yes = Told(Canvas(g).Visible.Contains(x, y));
    public static void GdipIsVisibleRect(nint g, float x, float y, float w, float h, int* yes) => *yes = Told(Canvas(g).Visible.Touches(new(x, y, w, h)));

    // Lines.

    private static void Drawn(nint g, nint pen, Action<GpPath> make)
    {
        var p = new GpPath();
        make(p);
        using var s = p.ToSkia();
        Canvas(g).Draw(s, Pen(pen));
    }
    private static void Filled(nint g, nint brush, int mode, Action<GpPath> make)
    {
        var p = new GpPath(mode);
        make(p);
        using var s = p.ToSkia();
        Canvas(g).Fill(s, Brush(brush));
    }
    private static SKPoint[] Some(SKPoint[] p, int least) => p.Length >= least ? p : throw Maths.Wrong();

    public static void GdipGraphicsClear(nint g, uint color) => Canvas(g).Clear(color);
    public static void GdipDrawLine(nint g, nint pen, float x1, float y1, float x2, float y2) => Drawn(g, pen, p => p.Lines([new(x1, y1), new(x2, y2)]));
    public static void GdipDrawLines(nint g, nint pen, SKPoint* at, int count) { var a = Some(Maths.Points(at, count), 2); Drawn(g, pen, p => p.Lines(a)); }
    public static void GdipDrawLinesI(nint g, nint pen, SKPointI* at, int count) { var a = Some(Maths.Points(at, count), 2); Drawn(g, pen, p => p.Lines(a)); }
    public static void GdipDrawArc(nint g, nint pen, float x, float y, float w, float h, float start, float sweep) => Drawn(g, pen, p => p.Arc(new(x, y, w, h), start, sweep));
    public static void GdipDrawBezier(nint g, nint pen, float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4) => Drawn(g, pen, p => p.Curves([new(x1, y1), new(x2, y2), new(x3, y3), new(x4, y4)]));
    public static void GdipDrawBeziers(nint g, nint pen, SKPoint* at, int count) { var a = Some(Maths.Points(at, count), 4); Drawn(g, pen, p => p.Curves(a)); }
    public static void GdipDrawBeziersI(nint g, nint pen, SKPointI* at, int count) { var a = Some(Maths.Points(at, count), 4); Drawn(g, pen, p => p.Curves(a)); }
    public static void GdipDrawRectangle(nint g, nint pen, float x, float y, float w, float h) => Drawn(g, pen, p => p.Rectangle(new(x, y, w, h)));
    public static void GdipDrawRectangles(nint g, nint pen, RectF* r, int count) { var a = new ReadOnlySpan<RectF>(r, count).ToArray(); Drawn(g, pen, p => { foreach (var x in a) p.Rectangle(x); }); }
    public static void GdipDrawRectanglesI(nint g, nint pen, RectI* r, int count) { var a = new ReadOnlySpan<RectI>(r, count).ToArray(); Drawn(g, pen, p => { foreach (var x in a) p.Rectangle(x); }); }
    public static void GdipDrawEllipse(nint g, nint pen, float x, float y, float w, float h) => Drawn(g, pen, p => p.Ellipse(new(x, y, w, h)));
    public static void GdipDrawPie(nint g, nint pen, float x, float y, float w, float h, float start, float sweep) => Drawn(g, pen, p => p.Pie(new(x, y, w, h), start, sweep));
    public static void GdipDrawPolygon(nint g, nint pen, SKPoint* at, int count) { var a = Some(Maths.Points(at, count), 2); Drawn(g, pen, p => p.Polygon(a)); }
    public static void GdipDrawPolygonI(nint g, nint pen, SKPointI* at, int count) { var a = Some(Maths.Points(at, count), 2); Drawn(g, pen, p => p.Polygon(a)); }
    public static void GdipDrawPath(nint g, nint pen, nint path) { using var s = Path(path).ToSkia(); Canvas(g).Draw(s, Pen(pen)); }

    private static void Curve(nint g, nint pen, SKPoint[] a, int from, int count, float tension, bool closed) => Drawn(g, pen, p => p.Spline(a, from, count, tension, closed));
    public static void GdipDrawCurve(nint g, nint pen, SKPoint* at, int count) => Curve(g, pen, Some(Maths.Points(at, count), 2), 0, count - 1, .5f, false);
    public static void GdipDrawCurveI(nint g, nint pen, SKPointI* at, int count) => Curve(g, pen, Some(Maths.Points(at, count), 2), 0, count - 1, .5f, false);
    public static void GdipDrawCurve2(nint g, nint pen, SKPoint* at, int count, float tension) => Curve(g, pen, Some(Maths.Points(at, count), 2), 0, count - 1, tension, false);
    public static void GdipDrawCurve2I(nint g, nint pen, SKPointI* at, int count, float tension) => Curve(g, pen, Some(Maths.Points(at, count), 2), 0, count - 1, tension, false);
    public static void GdipDrawCurve3(nint g, nint pen, SKPoint* at, int count, int from, int segments, float tension) => Curve(g, pen, Some(Maths.Points(at, count), 2), from, segments, tension, false);
    public static void GdipDrawCurve3I(nint g, nint pen, SKPointI* at, int count, int from, int segments, float tension) => Curve(g, pen, Some(Maths.Points(at, count), 2), from, segments, tension, false);
    public static void GdipDrawClosedCurve(nint g, nint pen, SKPoint* at, int count) => Curve(g, pen, Some(Maths.Points(at, count), 3), 0, count, .5f, true);
    public static void GdipDrawClosedCurveI(nint g, nint pen, SKPointI* at, int count) => Curve(g, pen, Some(Maths.Points(at, count), 3), 0, count, .5f, true);
    public static void GdipDrawClosedCurve2(nint g, nint pen, SKPoint* at, int count, float tension) => Curve(g, pen, Some(Maths.Points(at, count), 3), 0, count, tension, true);
    public static void GdipDrawClosedCurve2I(nint g, nint pen, SKPointI* at, int count, float tension) => Curve(g, pen, Some(Maths.Points(at, count), 3), 0, count, tension, true);

    // Filled.

    public static void GdipFillRectangle(nint g, nint brush, float x, float y, float w, float h) { if (w > 0 && h > 0) Filled(g, brush, 0, p => p.Rectangle(new(x, y, w, h))); }
    public static void GdipFillRectangles(nint g, nint brush, RectF* r, int count) { for (var i = 0; i < count; i++) GdipFillRectangle(g, brush, r[i].X, r[i].Y, r[i].Width, r[i].Height); }
    public static void GdipFillRectanglesI(nint g, nint brush, RectI* r, int count) { for (var i = 0; i < count; i++) GdipFillRectangle(g, brush, r[i].X, r[i].Y, r[i].Width, r[i].Height); }
    public static void GdipFillEllipse(nint g, nint brush, float x, float y, float w, float h) => Filled(g, brush, 0, p => p.Ellipse(new(x, y, w, h)));
    public static void GdipFillPie(nint g, nint brush, float x, float y, float w, float h, float start, float sweep) => Filled(g, brush, 0, p => p.Pie(new(x, y, w, h), start, sweep));
    public static void GdipFillPolygon(nint g, nint brush, SKPoint* at, int count, int mode) { var a = Some(Maths.Points(at, count), 3); Filled(g, brush, mode, p => p.Polygon(a)); }
    public static void GdipFillPolygonI(nint g, nint brush, SKPointI* at, int count, int mode) { var a = Some(Maths.Points(at, count), 3); Filled(g, brush, mode, p => p.Polygon(a)); }
    public static void GdipFillPath(nint g, nint brush, nint path) { using var s = Path(path).ToSkia(); Canvas(g).Fill(s, Brush(brush)); }
    public static void GdipFillRegion(nint g, nint brush, nint region) => Canvas(g).Fill(Region(region), Brush(brush));
    private static void Curved(nint g, nint brush, SKPoint[] a, float tension, int mode) => Filled(g, brush, mode, p => p.Spline(a, tension, true));
    public static void GdipFillClosedCurve(nint g, nint brush, SKPoint* at, int count) => Curved(g, brush, Some(Maths.Points(at, count), 3), .5f, 0);
    public static void GdipFillClosedCurveI(nint g, nint brush, SKPointI* at, int count) => Curved(g, brush, Some(Maths.Points(at, count), 3), .5f, 0);
    public static void GdipFillClosedCurve2(nint g, nint brush, SKPoint* at, int count, float tension, int mode) => Curved(g, brush, Some(Maths.Points(at, count), 3), tension, mode);
    public static void GdipFillClosedCurve2I(nint g, nint brush, SKPointI* at, int count, float tension, int mode) => Curved(g, brush, Some(Maths.Points(at, count), 3), tension, mode);

    // Pictures.

    private static RectF Whole(nint image) => new(0, 0, Bits(image).Width, Bits(image).Height);
    private static void Put(nint g, nint image, SKPoint[] p, RectF from, int unit, nint changes)
    {
        if (p.Length == 4) throw new NotImplementedException();
        if (p.Length != 3) throw Maths.Wrong();
        Canvas(g).Image(Bits(image), GpGraphics.PartOf(Bits(image), from, unit), p[0], p[1], p[2], If<GpAttributes>(changes));
    }
    public static void GdipDrawImage(nint g, nint image, float x, float y) => Canvas(g).Image(Bits(image), x, y, Whole(image));
    public static void GdipDrawImagePointRect(nint g, nint image, float x, float y, float sx, float sy, float sw, float sh, int unit) => Canvas(g).Image(Bits(image), x, y, GpGraphics.PartOf(Bits(image), new(sx, sy, sw, sh), unit));
    public static void GdipDrawImageRect(nint g, nint image, float x, float y, float w, float h) => Canvas(g).Image(Bits(image), Whole(image), new RectF(x, y, w, h));
    public static void GdipDrawImageRectRect(nint g, nint image, float x, float y, float w, float h, float sx, float sy, float sw, float sh, int unit, nint changes, nint asked, void* data) =>
        Canvas(g).Image(Bits(image), GpGraphics.PartOf(Bits(image), new(sx, sy, sw, sh), unit), new RectF(x, y, w, h), If<GpAttributes>(changes));
    public static void GdipDrawImagePoints(nint g, nint image, SKPoint* p, int count) => Put(g, image, Maths.Points(p, count), Whole(image), GpGraphics.Pixel, 0);
    public static void GdipDrawImagePointsI(nint g, nint image, SKPointI* p, int count) => Put(g, image, Maths.Points(p, count), Whole(image), GpGraphics.Pixel, 0);
    public static void GdipDrawImagePointsRect(nint g, nint image, SKPoint* p, int count, float x, float y, float w, float h, int unit, nint changes, nint asked, void* data) => Put(g, image, Maths.Points(p, count), new(x, y, w, h), unit, changes);
    public static void GdipDrawImagePointsRectI(nint g, nint image, SKPointI* p, int count, int x, int y, int w, int h, int unit, nint changes, nint asked, void* data) => Put(g, image, Maths.Points(p, count), new(x, y, w, h), unit, changes);
    public static void GdipDrawCachedBitmap(nint g, nint image, int x, int y) => Canvas(g).Image(Bits(image), Whole(image), new RectF(x, y, Bits(image).Width, Bits(image).Height));
}
