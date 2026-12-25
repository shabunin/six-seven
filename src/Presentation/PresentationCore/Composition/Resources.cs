#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using System.Windows.Media.Effects;
using Portable.Fonts;
using Portable.Imaging;
using Portable.Windows;
using SkiaSharp;
using D = System.Windows.Media.Composition.DUCE;
using T = System.Windows.Media.Composition.DUCE.ResourceType;

namespace Portable.Composition;

/// <summary>Something the renderer keeps between the frames: a brush, a visual, a value that moves. It tells those that use it when it changes.</summary>
internal abstract unsafe class Resource
{
    private readonly List<Resource> _users = [];
    private int _handles = 1;
    private bool _busy;

    public Resource AddRef() { _handles++; return this; }
    /// <summary>The last handle is gone. Those that use it may still hold it.</summary>
    public void Release() { if (--_handles == 0) Gone(); }
    protected virtual void Gone() { }

    /// <summary>Takes a command that was sent to this resource.</summary>
    public abstract void Take(MILCMD kind, byte* command, int size, Channel channel, object? with);

    protected void Use<TUsed>(ref TUsed? now, TUsed? next) where TUsed : Resource
    {
        if (ReferenceEquals(now, next)) return;
        now?._users.Remove(this);
        next?._users.Add(this);
        now = next;
    }
    protected void Use<TUsed>(ref TUsed[] now, TUsed[] next) where TUsed : Resource
    {
        foreach (var r in now) r._users.Remove(this);
        foreach (var r in next) r._users.Add(this);
        now = next;
    }

    public void Changed()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            OnChanged();
            for (var i = _users.Count - 1; i >= 0; i--)
                if (i < _users.Count) _users[i].Changed();
        }
        finally { _busy = false; }
    }
    protected virtual void OnChanged() { }

    protected static TFound[] List<TFound>(byte* from, uint bytes, Channel channel) where TFound : Resource
    {
        var all = new List<TFound>();
        for (var i = 0; i < bytes / 4; i++)
            if (channel.Find<TFound>(((uint*)from)[i]) is { } r) all.Add(r);
        return [.. all];
    }

    public static Resource Make(T kind) => kind switch
    {
        T.TYPE_VISUAL => new Visual2D(),
        T.TYPE_VIEWPORT3DVISUAL => new Viewport3D(),
        T.TYPE_VISUAL3D => new Visual3DNode(),
        T.TYPE_RENDERDATA => new RenderData(),
        T.TYPE_HWNDRENDERTARGET => new WindowTarget(),
        T.TYPE_GENERICRENDERTARGET => new BitmapTarget(),
        T.TYPE_GLYPHRUN => new GlyphRun(),
        T.TYPE_DOUBLERESOURCE or T.TYPE_COLORRESOURCE or T.TYPE_POINTRESOURCE or T.TYPE_RECTRESOURCE or T.TYPE_SIZERESOURCE or T.TYPE_MATRIXRESOURCE or T.TYPE_POINT3DRESOURCE or T.TYPE_VECTOR3DRESOURCE or T.TYPE_QUATERNIONRESOURCE => new Value(),
        T.TYPE_TRANSFORMGROUP or T.TYPE_TRANSLATETRANSFORM or T.TYPE_SCALETRANSFORM or T.TYPE_SKEWTRANSFORM or T.TYPE_ROTATETRANSFORM or T.TYPE_MATRIXTRANSFORM => new Transform(),
        T.TYPE_LINEGEOMETRY or T.TYPE_RECTANGLEGEOMETRY or T.TYPE_ELLIPSEGEOMETRY or T.TYPE_GEOMETRYGROUP or T.TYPE_COMBINEDGEOMETRY or T.TYPE_PATHGEOMETRY => new Geometry(),
        T.TYPE_SOLIDCOLORBRUSH => new SolidBrush(),
        T.TYPE_LINEARGRADIENTBRUSH or T.TYPE_RADIALGRADIENTBRUSH => new GradientBrush(),
        T.TYPE_IMAGEBRUSH or T.TYPE_DRAWINGBRUSH or T.TYPE_VISUALBRUSH => new TileBrush(),
        T.TYPE_BITMAPCACHEBRUSH => new TileBrush(),
        T.TYPE_DASHSTYLE => new Dashes(),
        T.TYPE_PEN => new Pen(),
        T.TYPE_GEOMETRYDRAWING or T.TYPE_GLYPHRUNDRAWING or T.TYPE_IMAGEDRAWING or T.TYPE_VIDEODRAWING or T.TYPE_DRAWINGGROUP => new Drawing(),
        T.TYPE_GUIDELINESET => new Guidelines(),
        T.TYPE_BITMAPSOURCE or T.TYPE_DOUBLEBUFFEREDBITMAP or T.TYPE_DRAWINGIMAGE or T.TYPE_D3DIMAGE => new ImageSource(),
        T.TYPE_BLUREFFECT or T.TYPE_DROPSHADOWEFFECT or T.TYPE_SHADEREFFECT => new Effect(),
        T.TYPE_IMPLICITINPUTBRUSH => new SolidBrush(),
        >= T.TYPE_ROTATION3D and <= T.TYPE_MATRIXTRANSFORM3D => new Part3D(kind),
        _ => new Unknown(),
    };

    protected static SKColor Of(in MilColorF c)
    {
        var s = Color.FromScRgb(c.a, c.r, c.g, c.b);
        return new(s.R, s.G, s.B, s.A);
    }
}

/// <summary>A resource that nothing is drawn from, such as a sound.</summary>
internal sealed unsafe class Unknown : Resource
{
    public override void Take(MILCMD kind, byte* command, int size, Channel channel, object? with) { }
}

/// <summary>A value that moves, sent anew for every frame.</summary>
internal sealed unsafe class Value : Resource
{
    public double Double;
    public MilColorF Color;
    public Point Point;
    public Rect Rect;
    public Size Size;
    public Matrix Matrix;
    public MilPoint3F Point3;
    public MilQuaternionF Quaternion;

    public override void Take(MILCMD kind, byte* command, int size, Channel channel, object? with)
    {
        var at = command + 8;
        switch (kind)
        {
            case MILCMD.MilCmdDoubleResource: Double = *(double*)at; break;
            case MILCMD.MilCmdColorResource: Color = *(MilColorF*)at; break;
            case MILCMD.MilCmdPointResource: Point = *(Point*)at; break;
            case MILCMD.MilCmdRectResource: Rect = *(Rect*)at; break;
            case MILCMD.MilCmdSizeResource: Size = *(Size*)at; break;
            case MILCMD.MilCmdMatrixResource: Matrix = Transform.Of(*(MilMatrix3x2D*)at); break;
            case MILCMD.MilCmdPoint3DResource or MILCMD.MilCmdVector3DResource: Point3 = *(MilPoint3F*)at; break;
            case MILCMD.MilCmdQuaternionResource: Quaternion = *(MilQuaternionF*)at; break;
        }
        Changed();
    }
}

internal sealed unsafe class Transform : Resource
{
    private Func<Matrix>? _make;
    private Value[] _values = [];
    private Transform[] _children = [];
    private Matrix? _matrix;

    public Matrix Matrix => _matrix ??= _make?.Invoke() ?? Matrix.Identity;
    protected override void OnChanged() => _matrix = null;

    public static Matrix Of(in MilMatrix3x2D m) => new(m.S_11, m.S_12, m.S_21, m.S_22, m.DX, m.DY);

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        var values = new List<Value>();
        Func<double> Double(double still, D.ResourceHandle moving)
        {
            if (ch.Find<Value>((uint)moving) is not { } v) return () => still;
            values.Add(v);
            return () => v.Double;
        }
        switch (kind)
        {
            case MILCMD.MilCmdMatrixTransform:
            {
                var c = *(D.MILCMD_MATRIXTRANSFORM*)command;
                var m = Of(c.Matrix);
                if (ch.Find<Value>((uint)c.hMatrixAnimations) is { } v) { values.Add(v); _make = () => v.Matrix; }
                else _make = () => m;
                break;
            }
            case MILCMD.MilCmdTranslateTransform:
            {
                var c = *(D.MILCMD_TRANSLATETRANSFORM*)command;
                var (x, y) = (Double(c.X, c.hXAnimations), Double(c.Y, c.hYAnimations));
                _make = () => new(1, 0, 0, 1, x(), y());
                break;
            }
            case MILCMD.MilCmdScaleTransform:
            {
                var c = *(D.MILCMD_SCALETRANSFORM*)command;
                var (x, y, cx, cy) = (Double(c.ScaleX, c.hScaleXAnimations), Double(c.ScaleY, c.hScaleYAnimations), Double(c.CenterX, c.hCenterXAnimations), Double(c.CenterY, c.hCenterYAnimations));
                _make = () => { var m = Matrix.Identity; m.ScaleAt(x(), y(), cx(), cy()); return m; };
                break;
            }
            case MILCMD.MilCmdSkewTransform:
            {
                var c = *(D.MILCMD_SKEWTRANSFORM*)command;
                var (x, y, cx, cy) = (Double(c.AngleX, c.hAngleXAnimations), Double(c.AngleY, c.hAngleYAnimations), Double(c.CenterX, c.hCenterXAnimations), Double(c.CenterY, c.hCenterYAnimations));
                _make = () => { var m = Matrix.Identity; m.Translate(-cx(), -cy()); m.Skew(x(), y()); m.Translate(cx(), cy()); return m; };
                break;
            }
            case MILCMD.MilCmdRotateTransform:
            {
                var c = *(D.MILCMD_ROTATETRANSFORM*)command;
                var (a, cx, cy) = (Double(c.Angle, c.hAngleAnimations), Double(c.CenterX, c.hCenterXAnimations), Double(c.CenterY, c.hCenterYAnimations));
                _make = () => { var m = Matrix.Identity; m.RotateAt(a(), cx(), cy()); return m; };
                break;
            }
            case MILCMD.MilCmdTransformGroup:
                Use(ref _children, List<Transform>(command + sizeof(D.MILCMD_TRANSFORMGROUP), ((D.MILCMD_TRANSFORMGROUP*)command)->ChildrenSize, ch));
                _make = () => { var m = Matrix.Identity; foreach (var t in _children) m.Append(t.Matrix); return m; };
                break;
        }
        Use(ref _values, [.. values]);
        Changed();
    }
}

internal sealed unsafe class Geometry : Resource
{
    private Func<Outline>? _make;
    private Value[] _values = [];
    private Geometry[] _children = [];
    private Transform? _transform;
    private Outline? _outline;
    private SKPath? _fill, _stroke;

    public Outline Outline => _outline ??= (_make?.Invoke() ?? new Outline()).With(_transform?.Matrix ?? Matrix.Identity);
    public SKPath Fill => _fill ??= Outline.Fill();
    public SKPath Stroke => _stroke ??= Outline.StrokeDiffers ? Outline.Stroke() : Fill;

    protected override void OnChanged()
    {
        _outline = null;
        _fill = _stroke = null;
    }

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        var values = new List<Value>();
        Func<double> Double(double still, D.ResourceHandle moving)
        {
            if (ch.Find<Value>((uint)moving) is not { } v) return () => still;
            values.Add(v);
            return () => v.Double;
        }
        Func<Point> Point(Point still, D.ResourceHandle moving)
        {
            if (ch.Find<Value>((uint)moving) is not { } v) return () => still;
            values.Add(v);
            return () => v.Point;
        }
        D.ResourceHandle transform = default;
        switch (kind)
        {
            case MILCMD.MilCmdLineGeometry:
            {
                var c = *(D.MILCMD_LINEGEOMETRY*)command;
                var (a, b) = (Point(c.StartPoint, c.hStartPointAnimations), Point(c.EndPoint, c.hEndPointAnimations));
                (_make, transform) = (() => Outline.Line(a(), b()), c.hTransform);
                break;
            }
            case MILCMD.MilCmdRectangleGeometry:
            {
                var c = *(D.MILCMD_RECTANGLEGEOMETRY*)command;
                var (x, y, still, moving) = (Double(c.RadiusX, c.hRadiusXAnimations), Double(c.RadiusY, c.hRadiusYAnimations), c.Rect, ch.Find<Value>((uint)c.hRectAnimations));
                if (moving != null) values.Add(moving);
                (_make, transform) = (() => Outline.Rectangle(moving?.Rect ?? still, x(), y()), c.hTransform);
                break;
            }
            case MILCMD.MilCmdEllipseGeometry:
            {
                var c = *(D.MILCMD_ELLIPSEGEOMETRY*)command;
                var (x, y, at) = (Double(c.RadiusX, c.hRadiusXAnimations), Double(c.RadiusY, c.hRadiusYAnimations), Point(c.Center, c.hCenterAnimations));
                (_make, transform) = (() => Outline.Ellipse(at(), x(), y()), c.hTransform);
                break;
            }
            case MILCMD.MilCmdPathGeometry:
            {
                var c = (D.MILCMD_PATHGEOMETRY*)command;
                var o = Outline.Of(command + sizeof(D.MILCMD_PATHGEOMETRY), c->FiguresSize, c->FillRule);
                (_make, transform) = (() => o, c->hTransform);
                break;
            }
            case MILCMD.MilCmdGeometryGroup:
            {
                var c = (D.MILCMD_GEOMETRYGROUP*)command;
                var rule = c->FillRule;
                Use(ref _children, List<Geometry>(command + sizeof(D.MILCMD_GEOMETRYGROUP), c->ChildrenSize, ch));
                _make = () =>
                {
                    var o = new Outline { Rule = rule };
                    foreach (var g in _children) o.Figures.AddRange(g.Outline.Figures);
                    return o;
                };
                transform = c->hTransform;
                break;
            }
            case MILCMD.MilCmdCombinedGeometry:
            {
                var c = *(D.MILCMD_COMBINEDGEOMETRY*)command;
                var (a, b, how) = (ch.Find<Geometry>((uint)c.hGeometry1), ch.Find<Geometry>((uint)c.hGeometry2), c.GeometryCombineMode);
                Use(ref _children, a == null ? b == null ? [] : [b] : b == null ? [a] : [a, b]);
                _make = () =>
                {
                    using var empty = new SKPath();
                    using var path = Combine(a?.Fill ?? empty, b?.Fill ?? empty, how);
                    return Outline.Of(path);
                };
                transform = c.hTransform;
                break;
            }
        }
        Use(ref _values, [.. values]);
        Use(ref _transform, ch.Find<Transform>((uint)transform));
        Changed();
    }

    public static SKPath Combine(SKPath a, SKPath b, GeometryCombineMode how) => a.Op(b, how switch
    {
        GeometryCombineMode.Union => SKPathOp.Union,
        GeometryCombineMode.Intersect => SKPathOp.Intersect,
        GeometryCombineMode.Xor => SKPathOp.Xor,
        _ => SKPathOp.Difference,
    }) ?? new SKPath();
}

// Brushes and pens.

internal abstract unsafe class Brush : Resource
{
    private double _opacity = 1;
    private Value? _moving;
    private Transform? _transform, _relative;

    public double Opacity => Math.Clamp(_moving?.Double ?? _opacity, 0, 1);

    protected void Common(double opacity, D.ResourceHandle moving, D.ResourceHandle transform, D.ResourceHandle relative, Channel ch)
    {
        _opacity = opacity;
        Use(ref _moving, ch.Find<Value>((uint)moving));
        Use(ref _transform, ch.Find<Transform>((uint)transform));
        Use(ref _relative, ch.Find<Transform>((uint)relative));
    }

    /// <summary>The transform of the brush for something of this size.</summary>
    public Matrix TransformFor(Rect bounds)
    {
        var m = Matrix.Identity;
        if (_relative != null && !_relative.Matrix.IsIdentity && bounds is { IsEmpty: false, Width: > 0, Height: > 0 })
        {
            m.Translate(-bounds.X, -bounds.Y);
            m.Scale(1 / bounds.Width, 1 / bounds.Height);
            m.Append(_relative.Matrix);
            m.Scale(bounds.Width, bounds.Height);
            m.Translate(bounds.X, bounds.Y);
        }
        if (_transform != null) m.Append(_transform.Matrix);
        return m;
    }
}

internal sealed unsafe class SolidBrush : Brush
{
    private MilColorF _color;
    private Value? _moving;

    public SKColor Color
    {
        get
        {
            var c = Of(_moving?.Color ?? _color);
            return Opacity is var o and < 1 ? c.WithAlpha((byte)Math.Round(c.Alpha * o)) : c;
        }
    }

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        if (kind == MILCMD.MilCmdSolidColorBrush)
        {
            var c = (D.MILCMD_SOLIDCOLORBRUSH*)command;
            Common(c->Opacity, c->hOpacityAnimations, c->hTransform, c->hRelativeTransform, ch);
            _color = c->Color;
            Use(ref _moving, ch.Find<Value>((uint)c->hColorAnimations));
        }
        Changed();
    }
}

internal sealed unsafe class GradientBrush : Brush
{
    private bool _isRadial, _isRelative, _isLinear;
    private GradientSpreadMethod _spread;
    private Point _a, _b;
    private double _rx, _ry;
    private Value? _movingA, _movingB, _movingX, _movingY;
    private SKColor[] _colors = [];
    private float[] _at = [];

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        if (kind == MILCMD.MilCmdLinearGradientBrush)
        {
            var c = (D.MILCMD_LINEARGRADIENTBRUSH*)command;
            Common(c->Opacity, c->hOpacityAnimations, c->hTransform, c->hRelativeTransform, ch);
            (_isRadial, _a, _b) = (false, c->StartPoint, c->EndPoint);
            Use(ref _movingA, ch.Find<Value>((uint)c->hStartPointAnimations));
            Use(ref _movingB, ch.Find<Value>((uint)c->hEndPointAnimations));
            (_isRelative, _spread, _isLinear) = (c->MappingMode == BrushMappingMode.RelativeToBoundingBox, c->SpreadMethod, c->ColorInterpolationMode == ColorInterpolationMode.ScRgbLinearInterpolation);
            Stops((D.MIL_GRADIENTSTOP*)(command + sizeof(D.MILCMD_LINEARGRADIENTBRUSH)), c->GradientStopsSize);
        }
        else if (kind == MILCMD.MilCmdRadialGradientBrush)
        {
            var c = (D.MILCMD_RADIALGRADIENTBRUSH*)command;
            Common(c->Opacity, c->hOpacityAnimations, c->hTransform, c->hRelativeTransform, ch);
            (_isRadial, _a, _b, _rx, _ry) = (true, c->Center, c->GradientOrigin, c->RadiusX, c->RadiusY);
            Use(ref _movingA, ch.Find<Value>((uint)c->hCenterAnimations));
            Use(ref _movingB, ch.Find<Value>((uint)c->hGradientOriginAnimations));
            Use(ref _movingX, ch.Find<Value>((uint)c->hRadiusXAnimations));
            Use(ref _movingY, ch.Find<Value>((uint)c->hRadiusYAnimations));
            (_isRelative, _spread, _isLinear) = (c->MappingMode == BrushMappingMode.RelativeToBoundingBox, c->SpreadMethod, c->ColorInterpolationMode == ColorInterpolationMode.ScRgbLinearInterpolation);
            Stops((D.MIL_GRADIENTSTOP*)(command + sizeof(D.MILCMD_RADIALGRADIENTBRUSH)), c->GradientStopsSize);
        }
        Changed();
    }

    private void Stops(D.MIL_GRADIENTSTOP* from, uint bytes)
    {
        var n = (int)(bytes / sizeof(D.MIL_GRADIENTSTOP));
        var all = new List<(double At, SKColor Color)>();
        for (var i = 0; i < n; i++)
        {
            var s = (from[i].Position, Of(from[i].Color));
            var to = all.Count;
            while (to > 0 && all[to - 1].At > s.Position) to--;
            all.Insert(to, s);
        }
        // The colours at 0 and 1, where stops lie beyond them.
        SKColor Between(double t)
        {
            for (var i = 1; i < all.Count; i++)
                if (all[i].At >= t && all[i - 1].At <= t)
                {
                    var (a, b) = (all[i - 1], all[i]);
                    var f = b.At > a.At ? (t - a.At) / (b.At - a.At) : 1;
                    byte Mix(byte x, byte y) => (byte)Math.Round(x + (y - x) * f);
                    return new(Mix(a.Color.Red, b.Color.Red), Mix(a.Color.Green, b.Color.Green), Mix(a.Color.Blue, b.Color.Blue), Mix(a.Color.Alpha, b.Color.Alpha));
                }
            return t < all[0].At ? all[0].Color : all[^1].Color;
        }
        if (all.Count > 1 && (all[0].At < 0 || all[^1].At > 1))
        {
            var (first, last) = (Between(0), Between(1));
            all.RemoveAll(static s => s.At is < 0 or > 1);
            all.Insert(0, (0, first));
            all.Add((1, last));
        }
        _colors = [.. all.ConvertAll(static s => s.Color)];
        _at = [.. all.ConvertAll(static s => (float)s.At)];
    }

    public SKColor? Single => _colors.Length switch { 0 => SKColors.Transparent, 1 => _colors[0], _ => null };

    /// <summary>Null when it paints nothing.</summary>
    public SKShader? ShaderFor(Rect bounds)
    {
        var (a, b) = (_movingA?.Point ?? _a, _movingB?.Point ?? _b);
        var (rx, ry) = (_movingX?.Double ?? _rx, _movingY?.Double ?? _ry);
        if (_isRelative)
        {
            if (bounds.IsEmpty) return null;
            a = new(bounds.X + a.X * bounds.Width, bounds.Y + a.Y * bounds.Height);
            b = new(bounds.X + b.X * bounds.Width, bounds.Y + b.Y * bounds.Height);
            (rx, ry) = (rx * bounds.Width, ry * bounds.Height);
        }
        var tile = _spread switch { GradientSpreadMethod.Reflect => SKShaderTileMode.Mirror, GradientSpreadMethod.Repeat => SKShaderTileMode.Repeat, _ => SKShaderTileMode.Clamp };
        var m = TransformFor(bounds);
        if (!_isRadial)
        {
            if (a == b) return SKShader.CreateColor(_colors[^1]);
            return SKShader.CreateLinearGradient(new((float)a.X, (float)a.Y), new((float)b.X, (float)b.Y), _colors, _at, tile, SkiaSurface.Of(m));
        }
        (rx, ry) = (Math.Abs(rx), Math.Abs(ry));
        if (rx == 0 || ry == 0) return SKShader.CreateColor(_colors[^1]);
        var circle = new Matrix(rx, 0, 0, ry, a.X, a.Y);
        circle.Append(m);
        var from = new SKPoint((float)((b.X - a.X) / rx), (float)((b.Y - a.Y) / ry));
        // Beyond the edge the gradient is a cone, which looks different here than in WPF. It stays inside by a hair.
        if (from.Length > .999f) from = new(from.X / from.Length * .999f, from.Y / from.Length * .999f);
        return SKShader.CreateTwoPointConicalGradient(from, 0, default, 1, _colors, _at, tile, SkiaSurface.Of(circle));
    }
}

internal sealed unsafe class TileBrush : Brush
{
    private Rect _viewport, _viewbox;
    private Value? _movingPort, _movingBox;
    private BrushMappingMode _portUnits, _boxUnits;
    private Stretch _stretch;
    private AlignmentX _x;
    private AlignmentY _y;
    private Resource? _content;

    public TileMode Tile { get; private set; }
    public Resource? Content => _content;

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        if (kind is MILCMD.MilCmdImageBrush or MILCMD.MilCmdDrawingBrush or MILCMD.MilCmdVisualBrush)
        {
            // The three commands have the same form.
            var c = (D.MILCMD_IMAGEBRUSH*)command;
            Common(c->Opacity, c->hOpacityAnimations, c->hTransform, c->hRelativeTransform, ch);
            (_viewport, _viewbox, _portUnits, _boxUnits, _stretch, Tile, _x, _y) = (c->Viewport, c->Viewbox, c->ViewportUnits, c->ViewboxUnits, c->Stretch, c->TileMode, c->AlignmentX, c->AlignmentY);
            Use(ref _movingPort, ch.Find<Value>((uint)c->hViewportAnimations));
            Use(ref _movingBox, ch.Find<Value>((uint)c->hViewboxAnimations));
            Use(ref _content, ch.Find<Resource>((uint)c->hImageSource));
        }
        else if (kind == MILCMD.MilCmdBitmapCacheBrush)
        {
            var c = (D.MILCMD_BITMAPCACHEBRUSH*)command;
            Common(c->Opacity, c->hOpacityAnimations, c->hTransform, c->hRelativeTransform, ch);
            (_viewport, _viewbox, _portUnits, _boxUnits, _stretch) = (new(0, 0, 1, 1), new(0, 0, 1, 1), BrushMappingMode.RelativeToBoundingBox, BrushMappingMode.RelativeToBoundingBox, Stretch.Fill);
            Use(ref _content, ch.Find<Resource>((uint)c->hInternalTarget));
        }
        Changed();
    }

    /// <summary>Where the content goes: first into the viewport, then with it onto the surface. False when nothing is to be seen.</summary>
    public bool Map(Rect bounds, out Matrix toViewport, out Rect viewport, out Matrix toWorld)
    {
        (toViewport, toWorld) = (Matrix.Identity, Matrix.Identity);
        viewport = _movingPort?.Rect ?? _viewport;
        var viewbox = _movingBox?.Rect ?? _viewbox;
        if (_content == null || bounds.IsEmpty) return false;
        if (_portUnits == BrushMappingMode.RelativeToBoundingBox) viewport = Within(viewport, bounds);
        if (_boxUnits == BrushMappingMode.RelativeToBoundingBox) viewbox = Within(viewbox, Bounder.Of(_content));
        if (viewport.IsEmpty || viewbox.IsEmpty || !(viewport.Width > 0) || !(viewport.Height > 0) || !(viewbox.Width > 0) || !(viewbox.Height > 0)) return false;
        toViewport = Fit(viewport, viewbox, _stretch, _x, _y);
        toWorld = TransformFor(bounds);
        return toWorld.HasInverse;
    }

    public static Rect Within(Rect part, Rect of) => part.IsEmpty || of.IsEmpty ? Rect.Empty : new(of.X + part.X * of.Width, of.Y + part.Y * of.Height, part.Width * of.Width, part.Height * of.Height);

    public static Matrix Fit(Rect port, Rect box, Stretch stretch, AlignmentX x, AlignmentY y)
    {
        double sx = 1, sy = 1;
        if (stretch != Stretch.None)
        {
            (sx, sy) = (port.Width / box.Width, port.Height / box.Height);
            if (stretch == Stretch.Uniform) sx = sy = Math.Min(sx, sy);
            else if (stretch == Stretch.UniformToFill) sx = sy = Math.Max(sx, sy);
        }
        var (fx, fy) = ((int)x / 2.0, (int)y / 2.0);
        return new(sx, 0, 0, sy, port.X + fx * port.Width - (box.X + fx * box.Width) * sx, port.Y + fy * port.Height - (box.Y + fy * box.Height) * sy);
    }
}

internal sealed unsafe class Dashes : Resource
{
    private double _offset;
    private Value? _moving;
    public double Offset => _moving?.Double ?? _offset;
    public double[] Lengths { get; private set; } = [];

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        var c = (D.MILCMD_DASHSTYLE*)command;
        _offset = c->Offset;
        Use(ref _moving, ch.Find<Value>((uint)c->hOffsetAnimations));
        Lengths = new ReadOnlySpan<double>(command + sizeof(D.MILCMD_DASHSTYLE), (int)c->DashesSize / sizeof(double)).ToArray();
        Changed();
    }
}

internal sealed unsafe class Pen : Resource
{
    private double _thickness;
    private Value? _moving;
    private Brush? _brush;
    private Dashes? _dashes;
    private Nib _nib;

    public Brush? Brush => _brush;
    public Nib Nib => _nib with { Thickness = _moving?.Double ?? _thickness, Dashes = _dashes?.Lengths, DashOffset = _dashes?.Offset ?? 0 };

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        var c = (D.MILCMD_PEN*)command;
        _thickness = c->Thickness;
        _nib = new(c->Thickness, c->MiterLimit, c->StartLineCap, c->EndLineCap, c->DashCap, c->LineJoin, null, 0);
        Use(ref _moving, ch.Find<Value>((uint)c->hThicknessAnimations));
        Use(ref _brush, ch.Find<Brush>((uint)c->hBrush));
        Use(ref _dashes, ch.Find<Dashes>((uint)c->hDashStyle));
        Changed();
    }
}

internal sealed unsafe class Guidelines : Resource
{
    public double[] X { get; private set; } = [];
    public double[] Y { get; private set; } = [];
    public bool IsDynamic { get; private set; }

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        var c = (D.MILCMD_GUIDELINESET*)command;
        var at = command + sizeof(D.MILCMD_GUIDELINESET);
        X = new ReadOnlySpan<double>(at, (int)c->GuidelinesXSize / sizeof(double)).ToArray();
        Y = new ReadOnlySpan<double>(at + c->GuidelinesXSize, (int)c->GuidelinesYSize / sizeof(double)).ToArray();
        IsDynamic = c->IsDynamic != 0;
        Changed();
    }
}

internal sealed unsafe class Effect : Resource
{
    private MILCMD _kind;
    private double _radius, _depth, _direction, _opacity = 1;
    private MilColorF _color;
    private Value? _movingRadius, _movingDepth, _movingDirection, _movingOpacity, _movingColor;

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        _kind = kind;
        if (kind == MILCMD.MilCmdBlurEffect)
        {
            var c = (D.MILCMD_BLUREFFECT*)command;
            _radius = c->Radius;
            Use(ref _movingRadius, ch.Find<Value>((uint)c->hRadiusAnimations));
        }
        else if (kind == MILCMD.MilCmdDropShadowEffect)
        {
            var c = (D.MILCMD_DROPSHADOWEFFECT*)command;
            (_radius, _depth, _direction, _opacity, _color) = (c->BlurRadius, c->ShadowDepth, c->Direction, c->Opacity, c->Color);
            Use(ref _movingRadius, ch.Find<Value>((uint)c->hBlurRadiusAnimations));
            Use(ref _movingDepth, ch.Find<Value>((uint)c->hShadowDepthAnimations));
            Use(ref _movingDirection, ch.Find<Value>((uint)c->hDirectionAnimations));
            Use(ref _movingOpacity, ch.Find<Value>((uint)c->hOpacityAnimations));
            Use(ref _movingColor, ch.Find<Value>((uint)c->hColorAnimations));
        }
        Changed();
    }

    private float Sigma => (float)Math.Max(0, _movingRadius?.Double ?? _radius) / 3;

    public SKImageFilter? Filter()
    {
        if (_kind == MILCMD.MilCmdBlurEffect) return Sigma > 0 ? SKImageFilter.CreateBlur(Sigma, Sigma) : null;
        if (_kind != MILCMD.MilCmdDropShadowEffect) return null;
        var (sin, cos) = Math.SinCos((_movingDirection?.Double ?? _direction) * Math.PI / 180);
        var depth = _movingDepth?.Double ?? _depth;
        var color = Of(_movingColor?.Color ?? _color);
        color = color.WithAlpha((byte)Math.Round(color.Alpha * Math.Clamp(_movingOpacity?.Double ?? _opacity, 0, 1)));
        return SKImageFilter.CreateDropShadow((float)(depth * cos), (float)(-depth * sin), Sigma, Sigma, color);
    }

    public Rect Grow(Rect r)
    {
        if (r.IsEmpty) return r;
        var by = 3 * Sigma;
        if (_kind == MILCMD.MilCmdDropShadowEffect)
        {
            var (sin, cos) = Math.SinCos((_movingDirection?.Double ?? _direction) * Math.PI / 180);
            var depth = _movingDepth?.Double ?? _depth;
            var s = Rect.Offset(r, depth * cos, -depth * sin);
            s.Inflate(by, by);
            r.Union(s);
        }
        else r.Inflate(by, by);
        return r;
    }
}

// What is drawn.

internal sealed unsafe class ImageSource : Resource
{
    private Picture? _picture;
    private DoubleBuffered? _double;
    private Drawing? _drawing;
    private SKImage? _image;
    private LivePicture? _live;

    public Drawing? Drawing => _drawing;
    /// <summary>What it is now, if it changes by itself while it is shown.</summary>
    public LivePicture.State? Live => _live?.Now;
    public Size Size => _picture is { } p ? new(p.Width * 96 / Dpi(p.DpiX), p.Height * 96 / Dpi(p.DpiY)) : default;
    private static double Dpi(double d) => d > 0 ? d : 96;

    public SKImage? Image
    {
        get
        {
            if (_image != null || _picture == null) return _image;
            try { return _image = _picture.ToImage(); }
            catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException) { return null; }
        }
    }

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        switch (kind)
        {
            case MILCMD.MilCmdBitmapSource:
                Set(with as Picture);
                break;
            case MILCMD.MilCmdDoubleBufferedBitmap:
            {
                var c = (D.MILCMD_DOUBLEBUFFEREDBITMAP*)command;
                var d = Handles.Find<DoubleBuffered>((nint)c->SwDoubleBufferedBitmap);
                // Whoever sent it counted one more user for us.
                Handles.Release((nint)c->SwDoubleBufferedBitmap);
                Set(c->UseBackBuffer != 0 ? d?.Back : d?.Front);
                _double = d;
                break;
            }
            case MILCMD.MilCmdDoubleBufferedBitmapCopyForward:
                _double?.CopyForward();
                _image = null;
                if (((D.MILCMD_DOUBLEBUFFEREDBITMAP_COPYFORWARD*)command)->CopyCompletedEvent is var e and not 0) Portable.Windows.Waits.Set((nint)e);
                break;
            case MILCMD.MilCmdBitmapInvalidate:
                _image = null;
                break;
            case MILCMD.MilCmdDrawingImage:
                Use(ref _drawing, ch.Find<Drawing>((uint)((D.MILCMD_DRAWINGIMAGE*)command)->hDrawing));
                break;
        }
        Changed();
    }

    private void Set(Picture? picture)
    {
        (_picture, _image, _double) = (picture, null, null);
        Follow(picture as LivePicture);
    }
    protected override void Gone() => Follow(null);

    private void Follow(LivePicture? live)
    {
        if (_live == live) return;
        if (_live != null) _live.Changed -= Again;
        _live = live;
        if (_live != null) _live.Changed += Again;
    }
    /// <summary>Whoever changed the picture draws the windows that show it as well: their own thread may be busy.</summary>
    private void Again()
    {
        lock (Engine.Lock) Changed();
        Engine.Show();
    }
}

/// <summary>A picture that is written by the program while the renderer shows an older state of it.</summary>
internal sealed unsafe class DoubleBuffered(Bitmap back)
{
    private readonly List<Area> _dirty = [];
    public Bitmap Back { get; } = back;
    public Bitmap Front { get; } = new(back.Width, back.Height, back.Layout) { Resolution = back.Resolution, Colors = back.Colors };

    public void Add(Area a) { lock (_dirty) _dirty.Add(a); }
    public void CopyForward()
    {
        lock (_dirty)
        {
            if (_dirty.Count > 0) Buffer.MemoryCopy(Back.Bits, Front.Bits, Front.Size, Back.Size);
            _dirty.Clear();
        }
    }
}

internal sealed unsafe class GlyphRun : Resource
{
    private ushort[] _glyphs = [];
    private SKPoint[] _points = [];
    private Cut? _cut;
    private SKTextBlob?[] _blobs = new SKTextBlob?[4];

    public Point Origin { get; private set; }
    public Rect Bounds { get; private set; }
    public float Size { get; private set; }
    /// <summary>Whether every letter stands on whole points of the screen.</summary>
    public bool IsSnapped { get; private set; }

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        var c = (D.MILCMD_GLYPHRUN_CREATE*)command;
        (Origin, Size, Bounds) = (new(c->Origin.X, c->Origin.Y), c->MuSize, c->ManagedBounds);
        IsSnapped = c->DWriteTextMeasuringMethod != 0;
        _cut = Cut.Find((nint)c->pIDWriteFont);
        int n = c->GlyphCount;
        var at = command + sizeof(D.MILCMD_GLYPHRUN_CREATE);
        _glyphs = new ReadOnlySpan<ushort>(at, n).ToArray();
        _points = new SKPoint[n];
        _blobs = new SKTextBlob?[4];
        // The numbers of the glyphs may leave the rest on an odd address.
        var advances = new float[n];
        new ReadOnlySpan<byte>(at + 2 * n, 4 * n).CopyTo(MemoryMarshal.AsBytes(advances.AsSpan()));
        var offsets = (c->GlyphRunFlags & (ushort)MilGlyphRun.HasOffsets) != 0 ? new float[2 * n] : null;
        if (offsets != null) new ReadOnlySpan<byte>(at + 6 * n, 8 * n).CopyTo(MemoryMarshal.AsBytes(offsets.AsSpan()));
        var backwards = c->BidiLevel % 2 == 1;
        float x = 0;
        for (var i = 0; i < n; i++)
        {
            if (backwards) x -= advances[i];
            var (dx, dy) = offsets != null ? (offsets[2 * i], offsets[2 * i + 1]) : (0f, 0f);
            _points[i] = new(x + (backwards ? -dx : dx), -dy);
            if (!backwards) x += advances[i];
        }
        Changed();
    }

    public Cut? Cut => _cut;
    public int Count => _glyphs.Length;
    public (ushort Glyph, SKPoint At) this[int i] => (_glyphs[i], _points[i]);

    /// <summary>The run from its origin on, with the edges asked for.</summary>
    public SKTextBlob? Text(SKFontEdging edging)
    {
        if (_cut is { Face.IsCells: true }) return null;
        if (_cut == null || _glyphs.Length == 0 || !(Size > 0)) return null;
        ref var blob = ref _blobs[(int)edging];
        if (blob != null) return blob;
        using var font = Font(edging);
        using var b = new SKTextBlobBuilder();
        b.AddPositionedRun(_glyphs, font, _points);
        return blob = b.Build();
    }

    private SKFont Font(SKFontEdging edging) => new(_cut!.Face.Typeface, Size)
    {
        Edging = edging,
        Subpixel = !IsSnapped,
        Hinting = IsSnapped ? SKFontHinting.Full : SKFontHinting.Slight,
        LinearMetrics = !IsSnapped,
        Embolden = _cut.Bold,
        SkewX = _cut.Oblique ? -1f / 3 : 0,
    };

    /// <summary>The letters as shapes, for brushes that paint with more than colour.</summary>
    public SKPath Path()
    {
        var all = new SKPath();
        if (_cut is null or { Face.IsCells: true }) return all;
        using var font = Font(SKFontEdging.Antialias);
        for (var i = 0; i < _glyphs.Length; i++)
            if (font.GetGlyphPath(_glyphs[i]) is { } p)
                using (p) all.AddPath(p, SKMatrix.CreateTranslation(_points[i].X, _points[i].Y));
        return all;
    }
}

internal sealed unsafe class Drawing : Resource
{
    private MILCMD _kind;
    private Brush? _brush, _mask;
    private Pen? _pen;
    private Geometry? _geometry;
    private GlyphRun? _run;
    private ImageSource? _image;
    private Rect _rect;
    private Value? _movingRect, _movingOpacity;
    private Drawing[] _children = [];
    private double _opacity = 1;
    private Transform? _transform;
    private Guidelines? _guidelines;
    private Options _options;
    private Rect? _bounds;

    /// <summary>How far it reaches. An icon is asked for this each time it is drawn, so it is kept until something in it changes.</summary>
    public Rect Bounds
    {
        get
        {
            if (_bounds is { } known) return known;
            var b = new Bounder();
            Draw(b);
            _bounds = b.Bounds;
            return b.Bounds;
        }
    }
    protected override void OnChanged() => _bounds = null;

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        _kind = kind;
        switch (kind)
        {
            case MILCMD.MilCmdGeometryDrawing:
            {
                var c = (D.MILCMD_GEOMETRYDRAWING*)command;
                Use(ref _brush, ch.Find<Brush>((uint)c->hBrush));
                Use(ref _pen, ch.Find<Pen>((uint)c->hPen));
                Use(ref _geometry, ch.Find<Geometry>((uint)c->hGeometry));
                break;
            }
            case MILCMD.MilCmdGlyphRunDrawing:
            {
                var c = (D.MILCMD_GLYPHRUNDRAWING*)command;
                Use(ref _run, ch.Find<GlyphRun>((uint)c->hGlyphRun));
                Use(ref _brush, ch.Find<Brush>((uint)c->hForegroundBrush));
                break;
            }
            case MILCMD.MilCmdImageDrawing:
            {
                var c = (D.MILCMD_IMAGEDRAWING*)command;
                _rect = c->Rect;
                Use(ref _image, ch.Find<ImageSource>((uint)c->hImageSource));
                Use(ref _movingRect, ch.Find<Value>((uint)c->hRectAnimations));
                break;
            }
            case MILCMD.MilCmdDrawingGroup:
            {
                var c = (D.MILCMD_DRAWINGGROUP*)command;
                _opacity = c->Opacity;
                Use(ref _movingOpacity, ch.Find<Value>((uint)c->hOpacityAnimations));
                Use(ref _children, List<Drawing>(command + sizeof(D.MILCMD_DRAWINGGROUP), c->ChildrenSize, ch));
                Use(ref _geometry, ch.Find<Geometry>((uint)c->hClipGeometry));
                Use(ref _mask, ch.Find<Brush>((uint)c->hOpacityMask));
                Use(ref _transform, ch.Find<Transform>((uint)c->hTransform));
                Use(ref _guidelines, ch.Find<Guidelines>((uint)c->hGuidelineSet));
                _options = new() { Edges = c->EdgeMode, Scaling = c->bitmapScalingMode };
                break;
            }
        }
        Changed();
    }

    public void Draw(Surface s)
    {
        switch (_kind)
        {
            case MILCMD.MilCmdGeometryDrawing when _geometry != null: s.Geometry(_geometry, _brush, _pen); break;
            case MILCMD.MilCmdGlyphRunDrawing when _run != null && _brush != null: s.Glyphs(_run, _brush); break;
            case MILCMD.MilCmdImageDrawing when _image != null: s.Image(_image, _movingRect?.Rect ?? _rect); break;
            case MILCMD.MilCmdDrawingGroup:
            {
                var n = 0;
                if (_options != default) { s.PushOptions(_options); n++; }
                if (_transform != null) { s.PushTransform(_transform.Matrix); n++; }
                if (_geometry != null) { s.PushClip(_geometry); n++; }
                if ((_movingOpacity?.Double ?? _opacity) is var o and < 1) { s.PushOpacity(o); n++; }
                if (_mask != null)
                {
                    var b = new Bounder();
                    foreach (var d in _children) d.Draw(b);
                    s.PushMask(_mask, b.Bounds);
                    n++;
                }
                if (_guidelines != null) { s.PushGuidelines(_guidelines.X, _guidelines.Y, _guidelines.IsDynamic); n++; }
                foreach (var d in _children) d.Draw(s);
                while (n-- > 0) s.Pop();
                break;
            }
        }
    }
}

/// <summary>How to draw, where somebody said it.</summary>
internal record struct Options
{
    public EdgeMode Edges;
    public BitmapScalingMode Scaling;
    public TextRenderingMode Text;
    public ClearTypeHint ClearType;

    public readonly Options Over(Options below) => new()
    {
        Edges = Edges != default ? Edges : below.Edges,
        Scaling = Scaling != default ? Scaling : below.Scaling,
        Text = Text != default ? Text : below.Text,
        ClearType = ClearType != default ? ClearType : below.ClearType,
    };
}

/// <summary>The drawing instructions of one visual.</summary>
internal sealed unsafe class RenderData : Resource
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Head { public int Size; public MILCMD Id; }

    private byte[] _data = [];
    private Resource[] _uses = [];

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        var bytes = (int)((D.MILCMD_RENDERDATA*)command)->cbData;
        _data = new ReadOnlySpan<byte>(command + sizeof(D.MILCMD_RENDERDATA), bytes).ToArray();
        // From here on a handle is the place of its resource in our own list.
        var uses = new List<Resource>();
        fixed (byte* all = _data)
            for (var at = 0; at + sizeof(Head) <= bytes;)
            {
                var h = (Head*)(all + at);
                if (h->Size <= 0) break;
                var p = all + at + sizeof(Head);
                void Link(int offset, int count = 1)
                {
                    for (var i = 0; i < count; i++)
                    {
                        ref var handle = ref *(uint*)(p + offset + 4 * i);
                        if (handle == 0) continue;
                        if (ch.Find<Resource>(handle) is { } r) { uses.Add(r); handle = (uint)uses.Count; }
                        else handle = 0;
                    }
                }
                switch (h->Id)
                {
                    case MILCMD.MilDrawLine: Link(32); break;
                    case MILCMD.MilDrawLineAnimate: Link(32, 3); break;
                    case MILCMD.MilDrawRectangle: Link(32, 2); break;
                    case MILCMD.MilDrawRectangleAnimate: Link(32, 3); break;
                    case MILCMD.MilDrawRoundedRectangle: Link(48, 2); break;
                    case MILCMD.MilDrawRoundedRectangleAnimate: Link(48, 5); break;
                    case MILCMD.MilDrawEllipse: Link(32, 2); break;
                    case MILCMD.MilDrawEllipseAnimate: Link(32, 5); break;
                    case MILCMD.MilDrawGeometry: Link(0, 3); break;
                    case MILCMD.MilDrawImage or MILCMD.MilDrawVideo: Link(32); break;
                    case MILCMD.MilDrawImageAnimate or MILCMD.MilDrawVideoAnimate: Link(32, 2); break;
                    case MILCMD.MilDrawGlyphRun or MILCMD.MilPushEffect: Link(0, 2); break;
                    case MILCMD.MilDrawDrawing or MILCMD.MilPushClip or MILCMD.MilPushTransform or MILCMD.MilPushGuidelineSet: Link(0); break;
                    case MILCMD.MilPushOpacityMask: Link(16); break;
                    case MILCMD.MilPushOpacityAnimate: Link(8); break;
                }
                at += h->Size;
            }
        Use(ref _uses, [.. uses]);
        Changed();
    }

    private TFound? Get<TFound>(uint n) where TFound : Resource => n == 0 ? null : _uses[n - 1] as TFound;

    public void Draw(Surface s)
    {
        var depth = 0;
        fixed (byte* all = _data)
            for (var at = 0; at + sizeof(Head) <= _data.Length;)
            {
                var h = (Head*)(all + at);
                if (h->Size <= 0) break;
                var p = all + at + sizeof(Head);
                at += h->Size;
                switch (h->Id)
                {
                    case MILCMD.MilDrawLine:
                    {
                        var c = (MILCMD_DRAW_LINE*)p;
                        if (Get<Pen>(c->hPen) is { } pen) s.Line(c->point0, c->point1, pen);
                        break;
                    }
                    case MILCMD.MilDrawLineAnimate:
                    {
                        var c = (MILCMD_DRAW_LINE_ANIMATE*)p;
                        if (Get<Pen>(c->hPen) is { } pen) s.Line(Get<Value>(c->hPoint0Animations)?.Point ?? c->point0, Get<Value>(c->hPoint1Animations)?.Point ?? c->point1, pen);
                        break;
                    }
                    case MILCMD.MilDrawRectangle:
                    {
                        var c = (MILCMD_DRAW_RECTANGLE*)p;
                        s.Rectangle(c->rectangle, 0, 0, Get<Brush>(c->hBrush), Get<Pen>(c->hPen));
                        break;
                    }
                    case MILCMD.MilDrawRectangleAnimate:
                    {
                        var c = (MILCMD_DRAW_RECTANGLE_ANIMATE*)p;
                        s.Rectangle(Get<Value>(c->hRectangleAnimations)?.Rect ?? c->rectangle, 0, 0, Get<Brush>(c->hBrush), Get<Pen>(c->hPen));
                        break;
                    }
                    case MILCMD.MilDrawRoundedRectangle:
                    {
                        var c = (MILCMD_DRAW_ROUNDED_RECTANGLE*)p;
                        s.Rectangle(c->rectangle, c->radiusX, c->radiusY, Get<Brush>(c->hBrush), Get<Pen>(c->hPen));
                        break;
                    }
                    case MILCMD.MilDrawRoundedRectangleAnimate:
                    {
                        var c = (MILCMD_DRAW_ROUNDED_RECTANGLE_ANIMATE*)p;
                        s.Rectangle(Get<Value>(c->hRectangleAnimations)?.Rect ?? c->rectangle, Get<Value>(c->hRadiusXAnimations)?.Double ?? c->radiusX, Get<Value>(c->hRadiusYAnimations)?.Double ?? c->radiusY, Get<Brush>(c->hBrush), Get<Pen>(c->hPen));
                        break;
                    }
                    case MILCMD.MilDrawEllipse:
                    {
                        var c = (MILCMD_DRAW_ELLIPSE*)p;
                        s.Ellipse(c->center, c->radiusX, c->radiusY, Get<Brush>(c->hBrush), Get<Pen>(c->hPen));
                        break;
                    }
                    case MILCMD.MilDrawEllipseAnimate:
                    {
                        var c = (MILCMD_DRAW_ELLIPSE_ANIMATE*)p;
                        s.Ellipse(Get<Value>(c->hCenterAnimations)?.Point ?? c->center, Get<Value>(c->hRadiusXAnimations)?.Double ?? c->radiusX, Get<Value>(c->hRadiusYAnimations)?.Double ?? c->radiusY, Get<Brush>(c->hBrush), Get<Pen>(c->hPen));
                        break;
                    }
                    case MILCMD.MilDrawGeometry:
                    {
                        var c = (MILCMD_DRAW_GEOMETRY*)p;
                        if (Get<Geometry>(c->hGeometry) is { } g) s.Geometry(g, Get<Brush>(c->hBrush), Get<Pen>(c->hPen));
                        break;
                    }
                    case MILCMD.MilDrawImage:
                    {
                        var c = (MILCMD_DRAW_IMAGE*)p;
                        if (Get<ImageSource>(c->hImageSource) is { } i) s.Image(i, c->rectangle);
                        break;
                    }
                    case MILCMD.MilDrawImageAnimate:
                    {
                        var c = (MILCMD_DRAW_IMAGE_ANIMATE*)p;
                        if (Get<ImageSource>(c->hImageSource) is { } i) s.Image(i, Get<Value>(c->hRectangleAnimations)?.Rect ?? c->rectangle);
                        break;
                    }
                    case MILCMD.MilDrawGlyphRun:
                    {
                        var c = (MILCMD_DRAW_GLYPH_RUN*)p;
                        if (Get<GlyphRun>(c->hGlyphRun) is { } r && Get<Brush>(c->hForegroundBrush) is { } b) s.Glyphs(r, b);
                        break;
                    }
                    case MILCMD.MilDrawDrawing:
                        Get<Drawing>(*(uint*)p)?.Draw(s);
                        break;
                    case MILCMD.MilPushClip: s.PushClip(Get<Geometry>(*(uint*)p)); depth++; break;
                    case MILCMD.MilPushOpacityMask:
                    {
                        var c = (MILCMD_PUSH_OPACITY_MASK*)p;
                        var b = c->boundingBoxCacheLocalSpace;
                        s.PushMask(Get<Brush>(c->hOpacityMask), b._right >= b._left && b._bottom >= b._top ? new Rect(b._left, b._top, b._right - b._left, b._bottom - b._top) : Rect.Empty);
                        depth++;
                        break;
                    }
                    case MILCMD.MilPushOpacity: s.PushOpacity(*(double*)p); depth++; break;
                    case MILCMD.MilPushOpacityAnimate: s.PushOpacity(Get<Value>(((uint*)p)[2])?.Double ?? *(double*)p); depth++; break;
                    case MILCMD.MilPushTransform: s.PushTransform(Get<Transform>(*(uint*)p)?.Matrix ?? Matrix.Identity); depth++; break;
                    case MILCMD.MilPushGuidelineSet:
                    {
                        var g = Get<Guidelines>(*(uint*)p);
                        s.PushGuidelines(g?.X ?? [], g?.Y ?? [], g?.IsDynamic ?? false);
                        depth++;
                        break;
                    }
                    case MILCMD.MilPushGuidelineY1: s.PushGuidelines([], [*(double*)p]); depth++; break;
                    case MILCMD.MilPushGuidelineY2: s.PushGuidelines([], [*(double*)p, ((double*)p)[1]], pairs: true); depth++; break;
                    case MILCMD.MilPushEffect: s.PushEffect(Get<Effect>(*(uint*)p)); depth++; break;
                    case MILCMD.MilPop: if (depth > 0) { s.Pop(); depth--; } break;
                }
            }
        while (depth-- > 0) s.Pop();
    }
}

internal unsafe class Visual2D : Resource
{
    private Vector _offset;
    private Transform? _transform;
    private Effect? _effect;
    private Geometry? _clip;
    private Resource? _content;
    private Brush? _mask;
    private double _alpha = 1;
    private Options _options;
    private double[]? _x, _y;
    private Rect? _scroll;
    private readonly List<Visual2D> _children = [];
    // How it was seen when it was drawn last, and what it looks like so. Both are gone when something in it changes.
    private View? _seen;
    private SKPicture? _picture;

    private void Forget()
    {
        _picture?.Dispose();
        (_picture, _seen) = (null, null);
    }
    protected override void OnChanged() => Forget();
    protected override void Gone() => Forget();

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        var first = size >= 12 ? ((uint*)command)[2] : 0;
        switch (kind)
        {
            case MILCMD.MilCmdVisualSetOffset: _offset = new(((D.MILCMD_VISUAL_SETOFFSET*)command)->offsetX, ((D.MILCMD_VISUAL_SETOFFSET*)command)->offsetY); break;
            case MILCMD.MilCmdVisualSetTransform: Use(ref _transform, ch.Find<Transform>(first)); break;
            case MILCMD.MilCmdVisualSetEffect: Use(ref _effect, ch.Find<Effect>(first)); break;
            case MILCMD.MilCmdVisualSetClip: Use(ref _clip, ch.Find<Geometry>(first)); break;
            case MILCMD.MilCmdVisualSetAlpha: _alpha = ((D.MILCMD_VISUAL_SETALPHA*)command)->alpha; break;
            case MILCMD.MilCmdVisualSetContent: Use(ref _content, ch.Find<Resource>(first)); break;
            case MILCMD.MilCmdVisualSetAlphaMask: Use(ref _mask, ch.Find<Brush>(first)); break;
            case MILCMD.MilCmdVisualSetRenderOptions:
            {
                var o = ((D.MILCMD_VISUAL_SETRENDEROPTIONS*)command)->renderOptions;
                if ((o.Flags & MilRenderOptionFlags.EdgeMode) != 0) _options.Edges = o.EdgeMode;
                if ((o.Flags & MilRenderOptionFlags.BitmapScalingMode) != 0) _options.Scaling = o.BitmapScalingMode;
                if ((o.Flags & MilRenderOptionFlags.TextRenderingMode) != 0) _options.Text = o.TextRenderingMode;
                if ((o.Flags & MilRenderOptionFlags.ClearTypeHint) != 0) _options.ClearType = o.ClearTypeHint;
                break;
            }
            case MILCMD.MilCmdVisualSetGuidelineCollection:
            {
                var c = (D.MILCMD_VISUAL_SETGUIDELINECOLLECTION*)command;
                var at = (float*)(command + sizeof(D.MILCMD_VISUAL_SETGUIDELINECOLLECTION));
                double[] Take(int from, int n) { var all = new double[n]; for (var i = 0; i < n; i++) all[i] = at[from + i]; return all; }
                (_x, _y) = c->countX + c->countY == 0 ? (null, null) : (Take(0, c->countX), Take(c->countX, c->countY));
                break;
            }
            case MILCMD.MilCmdVisualSetScrollableAreaClip:
            {
                var c = (D.MILCMD_VISUAL_SETSCROLLABLEAREACLIP*)command;
                _scroll = c->IsEnabled != 0 ? c->Clip : null;
                break;
            }
            case MILCMD.MilCmdVisualInsertChildAt:
                if (ch.Find<Visual2D>(first) is { } child)
                {
                    Visual2D? no = null;
                    Use(ref no, child);
                    _children.Insert(Math.Min((int)((D.MILCMD_VISUAL_INSERTCHILDAT*)command)->index, _children.Count), child);
                }
                break;
            case MILCMD.MilCmdVisualRemoveChild:
                if (ch.Find<Visual2D>(first) is { } gone && _children.Remove(gone)) Use(ref gone!, null);
                break;
            case MILCMD.MilCmdVisualRemoveAllChildren:
                foreach (var c in _children)
                {
                    var one = c;
                    Use(ref one!, null);
                }
                _children.Clear();
                break;
        }
        Changed();
    }

    /// <summary>Draws the visual where its parent has it.</summary>
    public void Draw(Surface s)
    {
        if (_alpha <= 0) return;
        if (s is not SkiaSurface { Keeps: true, View: var view } skia)
        {
            DrawNow(s);
            return;
        }
        // Most of a window stays as it is from one frame to the next. What is drawn a second time and has not changed is
        // kept as a picture, all that is below it with it. What changes in every frame is never kept.
        if (_seen != view)
        {
            Forget();
            _seen = view;
            DrawNow(s);
            return;
        }
        skia.Draw(_picture ??= skia.Record(DrawNow));
    }

    private void DrawNow(Surface s)
    {
        var n = 0;
        if (_options != default) { s.PushOptions(_options); n++; }
        if (_scroll is { } scroll) { s.PushClip(scroll); n++; }
        if (_offset != default) { s.PushTransform(new(1, 0, 0, 1, _offset.X, _offset.Y)); n++; }
        if (_transform != null) { s.PushTransform(_transform.Matrix); n++; }
        if (_clip != null) { s.PushClip(_clip); n++; }
        if (_effect != null) { s.PushEffect(_effect); n++; }
        if (_mask != null)
        {
            var b = new Bounder();
            DrawInside(b);
            s.PushMask(_mask, b.Bounds, Math.Min(_alpha, 1));
            n++;
        }
        else if (_alpha < 1) { s.PushOpacity(_alpha); n++; }
        s.PushGuidelines(_x ?? [], _y ?? []);
        DrawInside(s, true);
        while (n-- > 0) s.Pop();
    }

    /// <summary>The content and the children, as a visual brush shows them.</summary>
    public void DrawInside(Surface s, bool popGuidelines = false)
    {
        DrawContent(s);
        if (popGuidelines) s.Pop();
        foreach (var c in _children) c.Draw(s);
    }

    protected virtual void DrawContent(Surface s)
    {
        if (_content is RenderData d) d.Draw(s);
        else if (_content is Drawing g) g.Draw(s);
    }
}

// Where it is drawn to.

internal abstract unsafe class Target : Resource
{
    private Visual2D? _root;
    protected SKColor Back = SKColors.Transparent;
    protected Visual2D? Root => _root;

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        if (kind == MILCMD.MilCmdTargetSetRoot) Use(ref _root, ch.Find<Visual2D>((uint)((D.MILCMD_TARGET_SETROOT*)command)->hRoot));
        else if (kind == MILCMD.MilCmdTargetSetClearColor) Back = Of(((D.MILCMD_TARGET_SETCLEARCOLOR*)command)->clearColor);
        Changed();
    }

    protected override void OnChanged() => Engine.Dirty.Add(this);
    protected override void Gone()
    {
        Use(ref _root, null);
        Engine.Dirty.Remove(this);
    }
}

internal sealed unsafe class BitmapTarget : Target
{
    private nint _handle;

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        if (kind == MILCMD.MilCmdGenericTargetCreate) _handle = (nint)((D.MILCMD_GENERICTARGET_CREATE*)command)->pRenderTarget;
        base.Take(kind, command, size, ch, with);
    }

    public void Draw()
    {
        if (Root == null) return;
        if (Handles.Find<Printing.Drawn>(_handle) is { } paper) { paper.Take(c => Root.Draw(new SkiaSurface(c, false, true))); return; }
        if (Handles.Find<Bitmap>(_handle) is not { } b) return;
        using var s = SKSurface.Create(new SKImageInfo(b.Width, b.Height, SKColorType.Bgra8888, SKAlphaType.Premul), (nint)b.Bits, b.Stride);
        if (s == null) return;
        Root.Draw(new SkiaSurface(s.Canvas, false));
        s.Flush();
        GC.KeepAlive(b);
    }
}

internal sealed unsafe class WindowTarget : Target
{
    private nint _window;
    private bool _isClear;
    // Two threads may draw it at the same time. Then the newer picture stays, whoever is ready first.
    private readonly object _handing = new();
    private long _drawn, _handed;

    private void Hand(long number, Action picture)
    {
        lock (_handing)
        {
            if (number < _handed) return;
            _handed = number;
            picture();
        }
    }

    public override void Take(MILCMD kind, byte* command, int size, Channel ch, object? with)
    {
        switch (kind)
        {
            case MILCMD.MilCmdHwndTargetCreate:
            {
                var c = (D.MILCMD_HWNDTARGET_CREATE*)command;
                (_window, Back) = ((nint)c->hwnd, Of(c->clearColor));
                break;
            }
            case MILCMD.MilCmdTargetUpdateWindowSettings:
                _isClear = (((D.MILCMD_TARGET_UPDATEWINDOWSETTINGS*)command)->transparencyMode & MILTransparencyFlags.PerPixelAlpha) != 0;
                break;
        }
        base.Take(kind, command, size, ch, with);
    }

    /// <summary>Hands the window a picture of its content, which it may draw as often as it likes.</summary>
    public void Show()
    {
        if (_window == 0 || Root == null || Portable.Windows.Window.Find(_window) is not { } w) return;
        long number;
        if (Cells.On)
        {
            var sheet = new CellSheet(Math.Max(w.Client.Width, 1), Math.Max(w.Client.Height, 1));
            lock (Engine.Lock)
            {
                number = ++_drawn;
                if (Root == null) return;
                var s = new CellSurface(sheet);
                if (Back.Alpha > 0) s.Clear(Back);
                Root.Draw(s);
                s.Finish();
            }
            Hand(number, () => w.Show(sheet));
            return;
        }
        SKPicture picture;
        lock (Engine.Lock)
        {
            number = ++_drawn;
            if (Root == null) return;
            using var r = new SKPictureRecorder();
            var canvas = r.BeginRecording(new SKRect(0, 0, Math.Max(w.Client.Width, 1), Math.Max(w.Client.Height, 1)));
            if (Back.Alpha > 0) canvas.Clear(Back);
            Root.Draw(new SkiaSurface(canvas, !_isClear && Back.Alpha == 255) { Keeps = true });
            picture = r.EndRecording();
        }
        Hand(number, () => w.Show(picture));
    }
}
