#nullable enable
using System.Linq;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using SkiaSharp;

namespace Portable.Composition;

/// <summary>What the instructions of a drawing are carried out on. Every push is undone by one pop.</summary>
internal abstract class Surface
{
    public abstract void Line(Point a, Point b, Pen pen);
    public abstract void Rectangle(Rect r, double radiusX, double radiusY, Brush? fill, Pen? pen);
    public abstract void Ellipse(Point center, double radiusX, double radiusY, Brush? fill, Pen? pen);
    public abstract void Geometry(Geometry g, Brush? fill, Pen? pen);
    public abstract void Image(ImageSource image, Rect to);
    public abstract void Glyphs(GlyphRun run, Brush brush);
    public virtual void Scene(Viewport3D scene, Rect to) { }

    public abstract void PushTransform(Matrix m);
    public abstract void PushClip(Geometry? g);
    public abstract void PushClip(Rect r);
    public abstract void PushOpacity(double opacity);
    public abstract void PushMask(Brush? mask, Rect bounds, double opacity = 1);
    public abstract void PushEffect(Effect? effect);
    /// <summary>Pairs are a line and how far from it another one lies: both move to whole points, and so does the way between them.</summary>
    public virtual void PushGuidelines(double[] x, double[] y, bool pairs = false) => PushNothing();
    public virtual void PushOptions(Options o) => PushNothing();
    protected abstract void PushNothing();
    public abstract void Pop();
}

/// <summary>Draws nothing, but knows how far it would reach.</summary>
internal sealed class Bounder : Surface
{
    private readonly record struct Level(Matrix Matrix, Rect? Clip, Effect? Effect, Rect Outside);

    private readonly Stack<Level> _levels = [];
    private Matrix _matrix = Matrix.Identity;
    private Rect? _clip;

    public Rect Bounds { get; private set; } = Rect.Empty;

    public static Rect Of(Resource content)
    {
        switch (content)
        {
            case ImageSource { Drawing: { } d }: return d.Bounds;
            case ImageSource i: return new(i.Size);
            case Drawing d: return d.Bounds;
            case Visual2D v:
                var b = new Bounder();
                v.DrawInside(b);
                return b.Bounds;
            default: return Rect.Empty;
        }
    }

    private void Add(Rect r)
    {
        if (r.IsEmpty) return;
        r.Transform(_matrix);
        if (_clip is { } c) r.Intersect(c);
        if (!r.IsEmpty) Bounds = Rect.Union(Bounds, r);
    }

    private void Add(Outline o, Brush? fill, Pen? pen)
    {
        var r = o.Bounds();
        if (fill != null) Add(r);
        if (pen?.Brush == null || pen.Nib.Thickness == 0) return;
        using var path = o.StrokeDiffers ? o.Stroke() : o.Fill();
        using var wide = pen.Nib.Widen(path);
        var b = wide.TightBounds;
        if (!wide.IsEmpty) Add(new(b.Left, b.Top, b.Width, b.Height));
    }

    public override void Line(Point a, Point b, Pen pen) => Add(Outline.Line(a, b), null, pen);
    public override void Rectangle(Rect r, double radiusX, double radiusY, Brush? fill, Pen? pen)
    {
        if (r.IsEmpty) return;
        if (pen?.Brush != null) r.Inflate(Math.Abs(pen.Nib.Thickness) / 2, Math.Abs(pen.Nib.Thickness) / 2);
        if (fill != null || pen?.Brush != null) Add(r);
    }
    public override void Ellipse(Point center, double radiusX, double radiusY, Brush? fill, Pen? pen)
    {
        (radiusX, radiusY) = (Math.Abs(radiusX), Math.Abs(radiusY));
        Rectangle(new(center.X - radiusX, center.Y - radiusY, 2 * radiusX, 2 * radiusY), 0, 0, fill, pen);
    }
    public override void Geometry(Geometry g, Brush? fill, Pen? pen) => Add(g.Outline, fill, pen);
    public override void Image(ImageSource image, Rect to) => Add(to);
    public override void Glyphs(GlyphRun run, Brush brush) => Add(run.Bounds);
    public override void Scene(Viewport3D scene, Rect to) => Add(to);

    private void Push(Effect? effect = null)
    {
        _levels.Push(new(_matrix, _clip, effect, Bounds));
        if (effect != null) Bounds = Rect.Empty;
    }
    protected override void PushNothing() => Push();
    public override void PushOpacity(double opacity) => Push();
    public override void PushMask(Brush? mask, Rect bounds, double opacity = 1) => Push();
    public override void PushEffect(Effect? effect) => Push(effect);
    public override void PushTransform(Matrix m)
    {
        Push();
        _matrix.Prepend(m);
    }
    public override void PushClip(Geometry? g)
    {
        Push();
        if (g != null) Clip(g.Outline.Bounds());
    }
    public override void PushClip(Rect r)
    {
        Push();
        Clip(r);
    }
    private void Clip(Rect r)
    {
        if (!r.IsEmpty) r.Transform(_matrix);
        if (_clip is { } c) r.Intersect(c);
        _clip = r;
    }

    public override void Pop()
    {
        var l = _levels.Pop();
        if (l.Effect != null) Bounds = Rect.Union(l.Outside, l.Effect.Grow(Bounds));
        (_matrix, _clip) = (l.Matrix, l.Clip);
    }
}

/// <summary>What the look of a visual depends on beside the visual itself: how it is turned and scaled, where it lies between two points, and the options. Whole points further it looks the same.</summary>
internal readonly record struct View(double M11, double M12, double M21, double M22, double X, double Y, Options Options, bool CanSmoothText);

/// <summary>Draws with Skia.</summary>
/// <param name="isPaper">There are no points that lines and letters would have to keep to.</param>
internal sealed class SkiaSurface(SKCanvas canvas, bool canSmoothText, bool isPaper = false) : Surface
{
    /// <summary>Lines that have to lie between points of the screen. Each has its place in the units of the drawing and the way it is moved.</summary>
    private sealed record Grid((double At, double By)[] X, (double At, double By)[] Y)
    {
        public static double Move((double At, double By)[] lines, double v)
        {
            if (lines.Length == 0) return v;
            var best = lines[0];
            foreach (var l in lines)
                if (Math.Abs(l.At - v) < Math.Abs(best.At - v)) best = l;
            return v + best.By;
        }
        public Rect Move(Rect r)
        {
            var (left, top, right, bottom) = (Move(X, r.Left), Move(Y, r.Top), Move(X, r.Right), Move(Y, r.Bottom));
            return new(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }
        public SKPath Move(SKPath path)
        {
            var moved = new SKPath { FillType = path.FillType };
            var o = Outline.Of(path);
            Point M(Point p) => new(Move(X, p.X), Move(Y, p.Y));
            foreach (var f in o.Figures)
            {
                moved.MoveTo(S(M(f.Start)));
                foreach (var p in f.Pieces)
                    if (p.IsCurve) moved.CubicTo(S(M(p.P1)), S(M(p.P2)), S(M(p.P3)));
                    else moved.LineTo(S(M(p.P1)));
                if (f.IsClosed) moved.Close();
            }
            return moved;
        }
    }

    private readonly record struct Level(Matrix Matrix, Grid? Grid, Options Options, int Saves, Brush? Mask, Rect MaskBounds);

    private readonly Stack<Level> _levels = [];
    private Matrix _matrix = Of(canvas.TotalMatrix);
    private Grid? _grid;
    private Options _options;
    private int _nested;
    // How often the state of the canvas was saved for the levels. The canvas knows it too, but asking it takes longer.
    private int _saves;

    /// <summary>Whether visuals that do not change are drawn from the pictures they keep. So it is where the same ones are drawn again and again.</summary>
    public bool Keeps { get; init; }

    public View View => new(_matrix.M11, _matrix.M12, _matrix.M21, _matrix.M22, _matrix.OffsetX - Math.Floor(_matrix.OffsetX), _matrix.OffsetY - Math.Floor(_matrix.OffsetY), _options, canSmoothText);

    /// <summary>A picture of something as it looks at this place.</summary>
    public SKPicture Record(Action<Surface> draw)
    {
        using var r = new SKPictureRecorder();
        // Its size says nothing: what is clipped is clipped by those around it.
        draw(new SkiaSurface(r.BeginRecording(new(-Far, -Far, Far, Far)), canSmoothText, isPaper) { _matrix = _matrix, _options = _options, _nested = _nested });
        return r.EndRecording();
    }
    private const float Far = 1 << 20;

    public void Draw(SKPicture picture) => canvas.DrawPicture(picture);

    public static SKMatrix Of(in Matrix m) => new((float)m.M11, (float)m.M21, (float)m.OffsetX, (float)m.M12, (float)m.M22, (float)m.OffsetY, 0, 0, 1);
    private static Matrix Of(in SKMatrix m) => new(m.ScaleX, m.SkewY, m.SkewX, m.ScaleY, m.TransX, m.TransY);
    private static SKPoint S(Point p) => new((float)p.X, (float)p.Y);
    private static SKRect S(Rect r) => new((float)r.Left, (float)r.Top, (float)r.Right, (float)r.Bottom);
    private static Rect D(SKRect r) => new(r.Left, r.Top, Math.Max(r.Width, 0), Math.Max(r.Height, 0));

    private bool IsSmooth => _options.Edges != EdgeMode.Aliased;

    private SKSamplingOptions Sampling => _options.Scaling == BitmapScalingMode.NearestNeighbor ? new(SKFilterMode.Nearest) : new(SKFilterMode.Linear, SKMipmapMode.Linear);

    // Shapes.

    public override void Line(Point a, Point b, Pen pen)
    {
        using var path = new SKPath();
        path.MoveTo(S(a));
        path.LineTo(S(b));
        Stroke(path, pen);
    }

    public override void Rectangle(Rect r, double radiusX, double radiusY, Brush? fill, Pen? pen)
    {
        if (r.IsEmpty || double.IsNaN(r.Width + r.Height + r.X + r.Y)) return;
        if (radiusX != 0 && radiusY != 0)
        {
            using var path = Outline.Rectangle(r, radiusX, radiusY).Fill();
            Fill(path, fill);
            Stroke(path, pen);
            return;
        }
        if (fill != null)
        {
            var to = _grid?.Move(r) ?? r;
            if (fill is SolidBrush { Color: var c })
            {
                if (c.Alpha > 0)
                {
                    using var paint = new SKPaint { Color = c, IsAntialias = IsSmooth };
                    canvas.DrawRect(S(to), paint);
                }
            }
            else
            {
                using var path = new SKPath();
                path.AddRect(S(to));
                FillMoved(path, fill, r);
            }
        }
        if (pen?.Brush == null) return;
        using var border = new SKPath();
        border.AddRect(S(r));
        Stroke(border, pen);
    }

    public override void Ellipse(Point center, double radiusX, double radiusY, Brush? fill, Pen? pen)
    {
        if (double.IsNaN(radiusX + radiusY)) return;
        using var path = new SKPath();
        path.AddOval(S(new Rect(center.X - Math.Abs(radiusX), center.Y - Math.Abs(radiusY), 2 * Math.Abs(radiusX), 2 * Math.Abs(radiusY))));
        Fill(path, fill);
        Stroke(path, pen);
    }

    public override void Geometry(Geometry g, Brush? fill, Pen? pen)
    {
        if (fill != null) Fill(g.Fill, fill);
        if (pen?.Brush != null) Stroke(g.Stroke, pen);
    }

    internal void Fill(SKPath path, Brush? brush)
    {
        if (brush == null || path.IsEmpty) return;
        var bounds = D(path.TightBounds);
        if (_grid == null) FillMoved(path, brush, bounds);
        else using (var moved = _grid.Move(path)) FillMoved(moved, brush, bounds);
    }

    private void Stroke(SKPath path, Pen? pen)
    {
        if (pen?.Brush is not { } brush || path.IsEmpty) return;
        var nib = pen.Nib;
        if (nib.Thickness == 0 || double.IsNaN(nib.Thickness)) return;
        if (_grid == null && brush is SolidBrush { Color: var c })
        {
            if (c.Alpha == 0) return;
            using var paint = new SKPaint { Color = c, IsAntialias = IsSmooth };
            nib.Set(paint);
            canvas.DrawPath(path, paint);
            paint.PathEffect?.Dispose();
            return;
        }
        var scale = (float)Math.Max(1, Math.Sqrt(Math.Abs(_matrix.Determinant)));
        using var wide = nib.Widen(path, scale);
        wide.FillType = SKPathFillType.Winding;
        Fill(wide, brush);
    }

    /// <summary>Fills a path that has its final place already.</summary>
    private void FillMoved(SKPath path, Brush brush, Rect bounds)
    {
        if (brush.Opacity <= 0) return;
        if (brush is TileBrush { Tile: TileMode.None } tile)
        {
            // One picture only: it is drawn itself, cut to the shape, and keeps its sharpness.
            if (!tile.Map(bounds, out var toViewport, out var viewport, out var toWorld)) return;
            canvas.Save();
            canvas.ClipPath(path, SKClipOperation.Intersect, IsSmooth && !path.IsRect);
            if (tile.Opacity < 1) using (var paint = new SKPaint { Color = SKColors.Black.WithAlpha((byte)Math.Round(255 * tile.Opacity)) }) canvas.SaveLayer(S(bounds), paint);
            canvas.Concat(Of(toWorld));
            canvas.ClipRect(S(viewport), SKClipOperation.Intersect, true);
            canvas.Concat(Of(toViewport));
            Content(tile.Content!);
            canvas.RestoreToCount(canvas.SaveCount - (tile.Opacity < 1 ? 2 : 1));
            return;
        }
        using var p = new SKPaint { IsAntialias = IsSmooth };
        if (Set(p, brush, bounds)) canvas.DrawPath(path, p);
        p.Shader?.Dispose();
    }

    /// <summary>Gives the paint the colours of the brush. False when there is nothing to paint.</summary>
    private bool Set(SKPaint paint, Brush brush, Rect bounds)
    {
        switch (brush)
        {
            case SolidBrush { Color: var c }:
                paint.Color = c;
                return c.Alpha > 0;
            case GradientBrush { Single: { } c } g:
                paint.Color = c.WithAlpha((byte)Math.Round(c.Alpha * g.Opacity));
                return paint.Color.Alpha > 0;
            case GradientBrush g:
                paint.Color = SKColors.Black.WithAlpha((byte)Math.Round(255 * g.Opacity));
                paint.Shader = g.ShaderFor(bounds);
                return paint.Shader != null;
            case TileBrush t:
            {
                if (!t.Map(bounds, out var toViewport, out var viewport, out var toWorld)) return false;
                using var r = new SKPictureRecorder();
                var c = r.BeginRecording(S(viewport));
                c.ClipRect(S(viewport));
                c.Concat(Of(toViewport));
                new SkiaSurface(c, false, isPaper) { _nested = _nested + 1, _options = _options }.Content(t.Content!);
                using var picture = r.EndRecording();
                var (x, y) = t.Tile switch
                {
                    TileMode.Tile => (SKShaderTileMode.Repeat, SKShaderTileMode.Repeat),
                    TileMode.FlipX => (SKShaderTileMode.Mirror, SKShaderTileMode.Repeat),
                    TileMode.FlipY => (SKShaderTileMode.Repeat, SKShaderTileMode.Mirror),
                    TileMode.FlipXY => (SKShaderTileMode.Mirror, SKShaderTileMode.Mirror),
                    _ => (SKShaderTileMode.Decal, SKShaderTileMode.Decal),
                };
                paint.Color = SKColors.Black.WithAlpha((byte)Math.Round(255 * t.Opacity));
                paint.Shader = picture.ToShader(x, y, _options.Scaling == BitmapScalingMode.NearestNeighbor ? SKFilterMode.Nearest : SKFilterMode.Linear, Of(toWorld), S(viewport));
                return true;
            }
            default:
                return false;
        }
    }

    private void Content(Resource content)
    {
        // A visual can stand in a brush that paints itself.
        if (_nested > 8) return;
        var s = new SkiaSurface(canvas, false, isPaper) { _nested = _nested + 1, _options = _options };
        switch (content)
        {
            case ImageSource { Drawing: { } d }: d.Draw(s); break;
            case ImageSource i: s.Image(i, new(i.Size)); break;
            case Drawing d: d.Draw(s); break;
            case Visual2D v: v.DrawInside(s); break;
        }
    }

    public override void Image(ImageSource image, Rect to)
    {
        if (to.IsEmpty || to.Width <= 0 || to.Height <= 0) return;
        if (image.Drawing is { } d)
        {
            var from = d.Bounds;
            if (from.IsEmpty || from.Width <= 0 || from.Height <= 0) return;
            PushTransform(TileBrush.Fit(to, from, Stretch.Fill, AlignmentX.Left, AlignmentY.Top));
            d.Draw(this);
            Pop();
            return;
        }
        if (_grid != null) to = _grid.Move(to);
        if (image.Live is { } live)
        {
            if (live.Drawn is not { } drawn) return;
            canvas.Save();
            canvas.ClipRect(S(to));
            canvas.Translate((float)to.X, (float)to.Y);
            canvas.Scale((float)(to.Width / live.Width), (float)(to.Height / live.Height));
            canvas.DrawPicture(drawn);
            canvas.Restore();
            return;
        }
        if (image.Image is not { } i) return;
        using var paint = new SKPaint { IsAntialias = IsSmooth };
        canvas.DrawImage(i, new SKRect(0, 0, i.Width, i.Height), S(to), Sampling, paint);
    }

    /// <summary>Letters are drawn a little stronger than they cover the points: k + 1 times at the thin end, with k = 0.5 as DirectWrite has it.</summary>
    private static readonly SKMaskFilter Contrast = SKMaskFilter.CreateTable([.. Enumerable.Range(0, 256).Select(static i => (byte)(i * 1.5 / (i / 255.0 * 0.5 + 1) + 0.5))]);

    public override void Glyphs(GlyphRun run, Brush brush)
    {
        if (brush.Opacity <= 0) return;
        var at = run.Origin;
        if (_grid != null) at = new(at.X, Grid.Move(_grid.Y, at.Y));
        var turned = Math.Abs(_matrix.M12) > 1e-6 || Math.Abs(_matrix.M21) > 1e-6;
        if (!turned && !isPaper && _matrix.M22 != 0)
        {
            // The line the letters stand on is always a whole one, or they would blur.
            at.Y = (Math.Round(at.Y * _matrix.M22 + _matrix.OffsetY) - _matrix.OffsetY) / _matrix.M22;
        }
        if (brush is TileBrush)
        {
            using var shape = run.Path();
            shape.Transform(SKMatrix.CreateTranslation((float)at.X, (float)at.Y));
            FillMoved(shape, brush, run.Bounds);
            return;
        }
        var edging = _options.Text == TextRenderingMode.Aliased ? SKFontEdging.Alias :
            canSmoothText && _options.Text != TextRenderingMode.Grayscale ? SKFontEdging.SubpixelAntialias : SKFontEdging.Antialias;
        if (run.Text(edging) is not { } text) return;
        using var paint = new SKPaint { IsAntialias = edging != SKFontEdging.Alias, MaskFilter = edging == SKFontEdging.Antialias && !isPaper ? Contrast : null };
        if (Set(paint, brush, run.Bounds))
        {
            if (paint.Shader == null) canvas.DrawText(text, (float)at.X, (float)at.Y, paint);
            else
            {
                canvas.Save();
                canvas.Translate((float)at.X, (float)at.Y);
                var moved = paint.Shader.WithLocalMatrix(SKMatrix.CreateTranslation(-(float)at.X, -(float)at.Y));
                paint.Shader.Dispose();
                paint.Shader = moved;
                canvas.DrawText(text, 0, 0, paint);
                canvas.Restore();
            }
        }
        paint.Shader?.Dispose();
    }

    public override void Scene(Viewport3D scene, Rect to) => scene.Draw(canvas, to);

    // Layers.

    private void Push(Brush? mask = null, Rect bounds = default) => _levels.Push(new(_matrix, _grid, _options, _saves, mask, bounds));
    private void Save()
    {
        canvas.Save();
        _saves++;
    }
    private void SaveLayer(SKPaint paint)
    {
        canvas.SaveLayer(paint);
        _saves++;
    }
    protected override void PushNothing() => Push();

    public override void PushOptions(Options o)
    {
        Push();
        _options = o.Over(_options);
    }

    public override void PushTransform(Matrix m)
    {
        Push();
        Save();
        canvas.Concat(Of(m));
        _matrix.Prepend(m);
        // Lines of a grid are told in the units outside.
        if (_grid == null || m.IsIdentity) return;
        if (m.M12 != 0 || m.M21 != 0 || m.M11 == 0 || m.M22 == 0) { _grid = null; return; }
        _grid = new(Array.ConvertAll(_grid.X, l => ((l.At - m.OffsetX) / m.M11, l.By / m.M11)), Array.ConvertAll(_grid.Y, l => ((l.At - m.OffsetY) / m.M22, l.By / m.M22)));
    }

    public override void PushGuidelines(double[] x, double[] y, bool pairs = false)
    {
        Push();
        if (isPaper || x.Length + y.Length == 0 || Math.Abs(_matrix.M12) > 1e-6 || Math.Abs(_matrix.M21) > 1e-6 || _matrix.M11 == 0 || _matrix.M22 == 0)
        {
            _grid = null;
            return;
        }
        static double Whole(double v) => Math.Floor(v + .5) - v;
        static (double, double) Line(double at, double scale, double offset) => (at, Whole(at * scale + offset) / scale);
        (double, double)[] Lines(double[] all, double scale, double offset) =>
            !pairs ? Array.ConvertAll(all, v => Line(v, scale, offset)) :
            [.. Enumerable.Range(0, all.Length / 2).Select(i => (all[2 * i] + all[2 * i + 1], (Whole(all[2 * i] * scale + offset) + Whole(all[2 * i + 1] * scale)) / scale))];
        _grid = new(Lines(x, _matrix.M11, _matrix.OffsetX), Lines(y, _matrix.M22, _matrix.OffsetY));
    }

    public override void PushClip(Rect r)
    {
        Push();
        Save();
        canvas.ClipRect(S(r));
    }

    public override void PushClip(Geometry? g)
    {
        Push();
        if (g == null) return;
        Save();
        var path = g.Fill;
        if (_grid != null) path = _grid.Move(path);
        if (path.IsEmpty) canvas.ClipRect(SKRect.Empty);
        else if (path.IsRect && Math.Abs(_matrix.M12) < 1e-6 && Math.Abs(_matrix.M21) < 1e-6) canvas.ClipRect(path.Bounds);
        else canvas.ClipPath(path, SKClipOperation.Intersect, IsSmooth);
    }

    public override void PushOpacity(double opacity)
    {
        Push();
        if (opacity >= 1) return;
        using var paint = new SKPaint { Color = SKColors.Black.WithAlpha((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1))) };
        SaveLayer(paint);
    }

    public override void PushMask(Brush? mask, Rect bounds, double opacity = 1)
    {
        Push(mask, bounds);
        using var paint = new SKPaint { Color = SKColors.Black.WithAlpha((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1))) };
        SaveLayer(paint);
    }

    public override void PushEffect(Effect? effect)
    {
        Push();
        if (effect?.Filter() is not { } filter) return;
        using var paint = new SKPaint { ImageFilter = filter };
        SaveLayer(paint);
        filter.Dispose();
    }

    public override void Pop()
    {
        var l = _levels.Pop();
        if (l.Mask != null)
        {
            // What is under the mask stays as far as the mask covers it.
            using var paint = new SKPaint { BlendMode = SKBlendMode.DstIn };
            canvas.SaveLayer(paint);
            if (!l.MaskBounds.IsEmpty)
            {
                using var path = new SKPath();
                path.AddRect(S(l.MaskBounds));
                FillMoved(path, l.Mask, l.MaskBounds);
            }
            canvas.Restore();
        }
        for (; _saves > l.Saves; _saves--) canvas.Restore();
        (_matrix, _grid, _options) = (l.Matrix, l.Grid, l.Options);
    }
}
