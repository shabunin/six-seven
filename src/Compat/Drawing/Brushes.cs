using SkiaSharp;

namespace Portable.Drawing;

/// <summary>Where a brush is used: how the world lies on the points of the picture.</summary>
internal readonly record struct Place(SKMatrix ToPoints, SKPointI Origin, float Shift, SKSamplingOptions Sampling);

internal abstract class GpBrush
{
    public abstract void Into(SKPaint paint, in Place at);
    public abstract GpBrush Clone();

    protected static (SKShaderTileMode, SKShaderTileMode) Tiles(int wrap) => wrap switch
    {
        0 => (SKShaderTileMode.Repeat, SKShaderTileMode.Repeat),
        1 => (SKShaderTileMode.Mirror, SKShaderTileMode.Repeat),
        2 => (SKShaderTileMode.Repeat, SKShaderTileMode.Mirror),
        3 => (SKShaderTileMode.Mirror, SKShaderTileMode.Mirror),
        _ => (SKShaderTileMode.Decal, SKShaderTileMode.Decal),
    };
}

internal sealed class SolidBrush(uint color) : GpBrush
{
    public uint Color = color;
    public override void Into(SKPaint paint, in Place at) => paint.Color = Color;
    public override GpBrush Clone() => new SolidBrush(Color);
}

internal sealed class HatchBrush(int style, uint fore, uint back) : GpBrush
{
    public int Style => style;
    public uint Fore => fore;
    public uint Back => back;

    /// <summary>Eight rows of eight points each, the upper left one first.</summary>
    private static readonly ulong[] Patterns =
    [
        0xFF00000000000000, 0x8080808080808080, 0x8040201008040201, 0x0102040810204080, 0xFF80808080808080, 0x8142241818244281, 0x8000000008000000, 0x8000080080000800,
        0x8800220088002200, 0x8822882288228822, 0xAA44AA11AA44AA11, 0xAA55AA51AA55AA15, 0xAA55AA55AA55AA55, 0xEE55BB55EE55BB55, 0x77DD77DD77DD77DD, 0x77FFDDFF77FFDDFF,
        0xEFFFFEFFEFFFFEFF, 0xFFFFFFF7FFFFFF7F, 0x8844221188442211, 0x1122448811224488, 0xCC663399CC663399, 0x3366CC993366CC99, 0xC1E070381C0E0783, 0x83070E1C3870E0C1,
        0x8888888888888888, 0xFF000000FF000000, 0x5555555555555555, 0xFF00FF00FF00FF00, 0xCCCCCCCCCCCCCCCC, 0xFFFF0000FFFF0000, 0x0000884422110000, 0x0000112244880000,
        0xF00000000F000000, 0x8080808008080808, 0x8008400210012004, 0xB130031BD8C00C8D, 0x8142241881422418, 0x001825C0001825C0, 0x0102040818244281, 0xFF808080FF080808,
        0x8854224588142251, 0xAA55AA55F0F0F0F0, 0x0010081000800180, 0xAA00800080008000, 0x8000220008002200, 0x038448300C020101, 0xFF66FF99FF66FF99, 0x77898F8F7798F8F8,
        0xFF888888FF888888, 0x9966669999666699, 0xF0F0F0F00F0F0F0F, 0x8244281028448201, 0x10387CFE7C381000,
    ];

    public override unsafe void Into(SKPaint paint, in Place at)
    {
        using var tile = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Premul));
        var p = (uint*)tile.GetPixels();
        var (f, b) = (Imaging.PixelLayouts.Premultiply(fore), Imaging.PixelLayouts.Premultiply(back));
        for (var i = 0; i < 64; i++) p[i] = (Patterns[style] >> 63 - i & 1) != 0 ? f : b;
        tile.SetImmutable();
        using var image = SKImage.FromBitmap(tile);
        // It does not move or grow with what is drawn.
        var place = at.ToPoints.CanInvert() ? at.ToPoints.Inverse().Moved(at.Origin.X, at.Origin.Y, Maths.Prepend) : SKMatrix.Identity;
        using var shader = image.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, SKSamplingOptions.Default, place);
        paint.Shader = shader;
    }
    public override GpBrush Clone() => new HatchBrush(style, fore, back);
}

internal sealed class TextureBrush(GpBitmap image, int wrap, SKRectI part) : GpBrush
{
    public GpBitmap Image => image;
    public int Wrap = wrap;
    public SKMatrix Transform = SKMatrix.Identity;

    public override void Into(SKPaint paint, in Place at)
    {
        using var all = image.ToImage();
        using var cut = part == new SKRectI(0, 0, all.Width, all.Height) ? null : all.Subset(part);
        var (x, y) = Tiles(Wrap);
        using var shader = (cut ?? all).ToShader(x, y, at.Sampling, Transform.Moved(-at.Shift, -at.Shift, 1));
        paint.Shader = shader;
    }
    public override GpBrush Clone() => new TextureBrush((GpBitmap)image.Clone(), Wrap, part) { Transform = Transform };
}

/// <summary>How far the second color has come at places between 0 and 1; or colors of its own there.</summary>
internal sealed class Blend
{
    public float[] Factors = [1], Positions = [0];
    public SKColor[]? Colors;
    public float[] ColorPositions = [];
    public Blend Clone() => (Blend)MemberwiseClone();

    public void Set(float[] factors, float[] positions)
    {
        if (factors.Length > 1 && (positions[0] != 0 || positions[^1] != 1)) throw Maths.Wrong();
        (Factors, Positions, Colors) = (factors, positions, null);
    }
    public void Set(SKColor[] colors, float[] positions)
    {
        if (colors.Length < 2 || positions[0] != 0 || positions[^1] != 1) throw Maths.Wrong();
        (Colors, ColorPositions) = (colors, positions);
    }
    public void Triangle(float focus, float scale)
    {
        if (focus is < 0 or > 1 || scale is < 0 or > 1) throw Maths.Wrong();
        if (focus == 0) Set([scale, 0], [0, 1]);
        else if (focus == 1) Set([0, scale], [0, 1]);
        else Set([0, scale, 0], [0, focus, 1]);
    }
    /// <summary>Rises and falls as the sum of a bell does, which is cut off at twice its width.</summary>
    public void Bell(float focus, float scale)
    {
        if (focus is < 0 or > 1 || scale is < 0 or > 1) throw Maths.Wrong();
        const int steps = 255;
        static double Sum(double x)
        {
            // The sum under the bell up to x, after Abramowitz and Stegun.
            var t = 1 / (1 + .2316419 * Math.Abs(x));
            var rest = Math.Exp(-x * x / 2) / Math.Sqrt(2 * Math.PI) * t * (.319381530 + t * (-.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
            return x >= 0 ? 1 - rest : rest;
        }
        var (low, high) = (Sum(-2), Sum(2));
        float At(int i) => i == 0 ? 0 : i == steps ? scale : (float)((Sum((i / (double)steps - .5) * 4) - low) / (high - low) * scale);
        var (f, p) = (new List<float>(), new List<float>());
        if (focus > 0) for (var i = 0; i <= steps; i++) { f.Add(At(i)); p.Add(focus * i / steps); }
        if (focus < 1) for (var i = focus > 0 ? 1 : 0; i <= steps; i++) { f.Add(At(steps - i)); p.Add(i == steps ? 1 : focus + (1 - focus) * i / steps); }
        Set([.. f], [.. p]);
    }

    /// <summary>The colors between two with the factors, or those that were given.</summary>
    public (SKColor[] Colors, float[] Positions) Between(SKColor a, SKColor b) => Colors != null ? (Colors, ColorPositions)
        : Factors.Length < 2 ? ([a, b], [0, 1]) : ([.. Factors.Select(f => Maths.Mix(a, b, f))], Positions);
}

internal sealed class LinearBrush : GpBrush
{
    /// <summary>The colors run from the left of this to its right; the matrix turns it as it should be.</summary>
    public readonly RectF Rect;
    public SKMatrix Transform;
    public uint First, Second;
    public int Wrap;
    public bool Gamma;
    public Blend Blend = new();

    public LinearBrush(RectF rect, SKMatrix transform, uint first, uint second, int wrap) => (Rect, Transform, First, Second, Wrap) = (rect, transform, first, second, wrap);

    public static LinearBrush Between(SKPoint a, SKPoint b, uint first, uint second, int wrap)
    {
        if (a == b) throw new OutOfMemoryException();
        var d = b - a;
        var r = new RectF(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(d.X), Math.Abs(d.Y));
        if (r.Height == 0) (r.Height, r.Y) = (r.Width, r.Y - r.Width / 2);
        if (r.Width == 0) (r.Width, r.X) = (r.Height, r.X - r.Height / 2);
        var length = d.Length;
        var (c, s) = (d.X / length, d.Y / length);
        return new(r, Lying(r, new((a.X + b.X) / 2, (a.Y + b.Y) / 2), new(d.X, d.Y), Across(r, c, s)), first, second, wrap);
    }
    public static LinearBrush Turned(RectF r, float angle, bool scaled, uint first, uint second, int wrap)
    {
        if (r.Width == 0 || r.Height == 0) throw Maths.Wrong();
        var m = Maths.Turn(angle);
        var (c, s) = (m.ScaleX, m.SkewY);
        var middle = new SKPoint(r.X + r.Width / 2, r.Y + r.Height / 2);
        if (!scaled)
        {
            var along = Math.Abs(r.Width * c) + Math.Abs(r.Height * s);
            return new(r, Lying(r, middle, new(along * c, along * s), Across(r, c, s)), first, second, wrap);
        }
        // Turned in a square, which then becomes the rectangle.
        var l = Math.Abs(c) + Math.Abs(s);
        return new(r, Lying(r, middle, new(l * c * r.Width, l * s * r.Height), new(-l * s * r.Width, l * c * r.Height)), first, second, wrap);
    }
    private static SKPoint Across(RectF r, float c, float s) { var l = Math.Abs(r.Width * s) + Math.Abs(r.Height * c); return new(-l * s, l * c); }
    private static SKMatrix Lying(RectF r, SKPoint middle, SKPoint along, SKPoint across) =>
        Maths.Matrix(along.X / r.Width, along.Y / r.Width, across.X / r.Height, across.Y / r.Height, middle.X, middle.Y).Moved(-(r.X + r.Width / 2), -(r.Y + r.Height / 2), Maths.Prepend);

    public override void Into(SKPaint paint, in Place at)
    {
        var (colors, positions) = Blend.Between(First, Second);
        using var shader = SKShader.CreateLinearGradient(new(Rect.X, 0), new(Rect.X + Rect.Width, 0), colors, positions, Wrap is 1 or 3 ? SKShaderTileMode.Mirror : SKShaderTileMode.Repeat, Transform);
        paint.Shader = shader;
        paint.IsDither = false;
    }
    public override GpBrush Clone() => new LinearBrush(Rect, Transform, First, Second, Wrap) { Gamma = Gamma, Blend = Blend.Clone() };
}

/// <summary>From a point in the middle to the edge of a shape.</summary>
internal sealed class PathBrush : GpBrush
{
    public readonly GpPath Path;
    public SKMatrix Transform = SKMatrix.Identity;
    public SKPoint Center;
    public uint CenterColor = 0xFF000000;
    public uint[] Around = [0xFFFFFFFF];
    public int Wrap;
    public (float X, float Y) Focus;
    public Blend Blend = new();
    public RectF Bounds => Path.Bounds;

    public PathBrush(GpPath path, int wrap)
    {
        if (path.Points.Count < 2) throw new OutOfMemoryException();
        (Path, Wrap) = (path, wrap);
        var corners = path.Clone();
        corners.Flatten(null, 0);
        Center = new(corners.Points.Average(p => p.X), corners.Points.Average(p => p.Y));
    }
    private PathBrush(PathBrush from) => (Path, Transform, Center, CenterColor, Around, Wrap, Focus, Blend) =
        (from.Path.Clone(), from.Transform, from.Center, from.CenterColor, from.Around, from.Wrap, from.Focus, from.Blend.Clone());
    public override GpBrush Clone() => new PathBrush(this);

    public override void Into(SKPaint paint, in Place at)
    {
        var flat = Path.Clone();
        flat.Flatten(null, .1f);
        var n = flat.Points.Count;
        // What was given for the points of the path. Between two of them the color runs from one to the other.
        var given = Path.Points.Count == n ? null : Path.Points;
        SKColor Edge(int i) => Around.Length == 1 ? Around[0] : Around[Math.Min(given == null ? i % n : Nearest(given, flat.Points[i % n]), Around.Length - 1)];
        var (positions, rings) = Blend.Colors != null ? (Blend.ColorPositions, Blend.ColorPositions.Length) : Blend.Factors.Length < 2 ? ([0f, 1f], 2) : (Blend.Positions, Blend.Positions.Length);
        SKColor At(int i, int ring) => Blend.Colors != null ? Blend.Colors[ring] : Maths.Mix(Edge(i), CenterColor, Blend.Factors.Length < 2 ? positions[ring] : Blend.Factors[ring]);
        // The innermost ring is not a point when there is a focus.
        SKPoint Spot(int i, int ring)
        {
            var (p, t) = (flat.Points[i % n], positions[ring]);
            return new(p.X + (Center.X - p.X) * t * (1 - Focus.X), p.Y + (Center.Y - p.Y) * t * (1 - Focus.Y));
        }
        var (points, colors) = (new List<SKPoint>(), new List<SKColor>());
        void Corner(int i, int ring) { points.Add(Spot(i, ring)); colors.Add(At(i, ring)); }
        for (var i = 0; i < n; i++)
        {
            for (var ring = 0; ring + 1 < rings; ring++)
            {
                Corner(i, ring); Corner(i + 1, ring); Corner(i, ring + 1);
                Corner(i + 1, ring); Corner(i + 1, ring + 1); Corner(i, ring + 1);
            }
            if (Focus != default)
            {
                Corner(i, rings - 1); Corner(i + 1, rings - 1);
                points.Add(Center);
                colors.Add(At(i, rings - 1));
            }
        }
        SKRect box = Bounds;
        using var recorder = new SKPictureRecorder();
        // A picture as a brush always begins at 0.
        var all = new SKRect(0, 0, box.Width, box.Height);
        var canvas = recorder.BeginRecording(all);
        canvas.Translate(-box.Left, -box.Top);
        using (var vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, [.. points], null, [.. colors]))
        using (var plain = new SKPaint { Color = SKColors.White, IsAntialias = false }) canvas.DrawVertices(vertices, SKBlendMode.Modulate, plain);
        using var picture = recorder.EndRecording();
        var (x, y) = Tiles(Wrap);
        using var shader = SKShader.CreatePicture(picture, x, y, SKFilterMode.Nearest, Transform.Moved(box.Left, box.Top, Maths.Prepend), all);
        paint.Shader = shader;
    }
    private static int Nearest(List<SKPoint> all, SKPoint p)
    {
        var (best, at) = (float.MaxValue, 0);
        for (var i = 0; i < all.Count; i++) if (SKPoint.DistanceSquared(all[i], p) is var d && d < best) (best, at) = (d, i);
        return at;
    }
}

public static unsafe partial class Flat
{
    private static GpBrush Brush(nint b) => Of<GpBrush>(b);
    private static LinearBrush Line(nint b) => Of<LinearBrush>(b);
    private static PathBrush Radial(nint b) => Of<PathBrush>(b);
    private static TextureBrush Texture(nint b) => Of<TextureBrush>(b);
    private static float[] Floats(float* p, int count) => new ReadOnlySpan<float>(p, count).ToArray();
    private static SKColor[] Colors(uint* p, int count) => [.. new ReadOnlySpan<uint>(p, count).ToArray().Select(c => (SKColor)c)];

    public static void GdipCloneBrush(nint b, nint* to) => Put(to, Brush(b).Clone());
    public static void GdipDeleteBrush(nint b) => Handles.Release(b);

    public static void GdipCreateSolidFill(uint color, nint* to) => Put(to, new SolidBrush(color));
    public static void GdipGetSolidFillColor(nint b, uint* to) => *to = Of<SolidBrush>(b).Color;
    public static void GdipSetSolidFillColor(nint b, uint to) => Of<SolidBrush>(b).Color = to;

    public static void GdipCreateHatchBrush(int style, uint fore, uint back, nint* to) => Put(to, new HatchBrush(style is >= 0 and < 53 ? style : throw Maths.Wrong(), fore, back));
    public static void GdipGetHatchStyle(nint b, int* to) => *to = Of<HatchBrush>(b).Style;
    public static void GdipGetHatchForegroundColor(nint b, uint* to) => *to = Of<HatchBrush>(b).Fore;
    public static void GdipGetHatchBackgroundColor(nint b, uint* to) => *to = Of<HatchBrush>(b).Back;

    public static void GdipCreateTexture(nint image, int wrap, nint* to) => Put(to, new TextureBrush((GpBitmap)Bits(image).Clone(), wrap, new(0, 0, Bits(image).Width, Bits(image).Height)));
    public static void GdipCreateTexture2(nint image, int wrap, float x, float y, float w, float h, nint* to) => Textured(Bits(image), wrap, x, y, w, h, to);
    public static void GdipCreateTextureIA(nint image, nint attributes, float x, float y, float w, float h, nint* to) =>
        Textured(attributes == 0 ? Bits(image) : Of<GpAttributes>(attributes).Apply(Bits(image), ImageAdjust.Brush), wrap: attributes == 0 ? 0 : Of<GpAttributes>(attributes).Wrap, x, y, w, h, to);
    private static void Textured(GpBitmap image, int wrap, float x, float y, float w, float h, nint* to)
    {
        var part = new SKRectI((int)x, (int)y, (int)(x + w), (int)(y + h));
        // What System.Drawing has always said to a part that is not in the picture.
        if (part.Width <= 0 || part.Height <= 0 || part.Left < 0 || part.Top < 0 || part.Right > image.Width || part.Bottom > image.Height) throw new OutOfMemoryException();
        Put(to, new TextureBrush((GpBitmap)image.Clone(), wrap, part));
    }
    public static void GdipGetTextureImage(nint b, nint* to) => Put(to, Texture(b).Image.Clone());
    public static void GdipGetTextureWrapMode(nint b, int* to) => *to = Texture(b).Wrap;
    public static void GdipSetTextureWrapMode(nint b, int to) => Texture(b).Wrap = to;
    public static void GdipGetTextureTransform(nint b, nint m) => Mat(m) = Texture(b).Transform;
    public static void GdipSetTextureTransform(nint b, nint m) => Texture(b).Transform = Mat(m);
    public static void GdipResetTextureTransform(nint b) => Texture(b).Transform = SKMatrix.Identity;
    public static void GdipMultiplyTextureTransform(nint b, nint m, int order) => Texture(b).Transform = Texture(b).Transform.Join(Mat(m), order);
    public static void GdipTranslateTextureTransform(nint b, float x, float y, int order) => Texture(b).Transform = Texture(b).Transform.Moved(x, y, order);
    public static void GdipScaleTextureTransform(nint b, float x, float y, int order) => Texture(b).Transform = Texture(b).Transform.Scaled(x, y, order);
    public static void GdipRotateTextureTransform(nint b, float angle, int order) => Texture(b).Transform = Texture(b).Transform.Turned(angle, order);

    public static void GdipCreateLineBrush(SKPoint* a, SKPoint* b, uint first, uint second, int wrap, nint* to) => Put(to, LinearBrush.Between(*a, *b, first, second, Lasting(wrap)));
    public static void GdipCreateLineBrushFromRect(RectF* r, uint first, uint second, int mode, int wrap, nint* to) => Put(to, LinearBrush.Turned(*r, mode switch { 0 => 0, 1 => 90, 2 => 45, _ => 135 }, true, first, second, Lasting(wrap)));
    public static void GdipCreateLineBrushFromRectWithAngle(RectF* r, uint first, uint second, float angle, int scaled, int wrap, nint* to) => Put(to, LinearBrush.Turned(*r, angle, scaled != 0, first, second, Lasting(wrap)));
    /// <summary>Colors that run along a line have to go on behind its end.</summary>
    private static int Lasting(int wrap) => wrap is >= 0 and < 4 ? wrap : throw Maths.Wrong();
    public static void GdipGetLineRect(nint b, RectF* to) => *to = Line(b).Rect;
    public static void GdipGetLineColors(nint b, uint* to) => (to[0], to[1]) = (Line(b).First, Line(b).Second);
    public static void GdipSetLineColors(nint b, uint first, uint second) => (Line(b).First, Line(b).Second) = (first, second);
    public static void GdipGetLineGammaCorrection(nint b, int* to) => *to = Told(Line(b).Gamma);
    public static void GdipSetLineGammaCorrection(nint b, int to) => Line(b).Gamma = to != 0;
    public static void GdipGetLineWrapMode(nint b, int* to) => *to = Line(b).Wrap;
    public static void GdipSetLineWrapMode(nint b, int to) => Line(b).Wrap = Lasting(to);
    public static void GdipGetLineBlendCount(nint b, int* to) => *to = Line(b).Blend.Factors.Length;
    public static void GdipGetLineBlend(nint b, float* f, float* p, int count) { Fill(f, Line(b).Blend.Factors, count); Fill(p, Line(b).Blend.Positions, count); }
    public static void GdipSetLineBlend(nint b, float* f, float* p, int count) => Line(b).Blend.Set(Floats(f, count), Floats(p, count));
    public static void GdipGetLinePresetBlendCount(nint b, int* to) => *to = Line(b).Blend.Colors?.Length ?? 0;
    public static void GdipGetLinePresetBlend(nint b, uint* c, float* p, int count) => Give(Line(b).Blend, c, p, count);
    public static void GdipSetLinePresetBlend(nint b, uint* c, float* p, int count) => Line(b).Blend.Set(Colors(c, count), Floats(p, count));
    public static void GdipSetLineLinearBlend(nint b, float focus, float scale) => Line(b).Blend.Triangle(focus, scale);
    public static void GdipSetLineSigmaBlend(nint b, float focus, float scale) => Line(b).Blend.Bell(focus, scale);
    private static void Give(Blend b, uint* c, float* p, int count)
    {
        if (b.Colors == null) throw Maths.Wrong();
        for (var i = 0; i < count && i < b.Colors.Length; i++) (c[i], p[i]) = ((uint)b.Colors[i], b.ColorPositions[i]);
    }
    public static void GdipGetLineTransform(nint b, nint m) => Mat(m) = Line(b).Transform;
    public static void GdipSetLineTransform(nint b, nint m) => Line(b).Transform = Mat(m);
    public static void GdipResetLineTransform(nint b) => Line(b).Transform = SKMatrix.Identity;
    public static void GdipMultiplyLineTransform(nint b, nint m, int order) => Line(b).Transform = Line(b).Transform.Join(Mat(m), order);
    public static void GdipTranslateLineTransform(nint b, float x, float y, int order) => Line(b).Transform = Line(b).Transform.Moved(x, y, order);
    public static void GdipScaleLineTransform(nint b, float x, float y, int order) => Line(b).Transform = Line(b).Transform.Scaled(x, y, order);
    public static void GdipRotateLineTransform(nint b, float angle, int order) => Line(b).Transform = Line(b).Transform.Turned(angle, order);

    public static void GdipCreatePathGradient(SKPoint* p, int count, int wrap, nint* to) => Put(to, Around(Maths.Points(p, count), wrap));
    public static void GdipCreatePathGradientI(SKPointI* p, int count, int wrap, nint* to) => Put(to, Around(Maths.Points(p, count), wrap));
    public static void GdipCreatePathGradientFromPath(nint p, nint* to) => Put(to, new PathBrush(Path(p).Clone(), 4));
    private static PathBrush Around(SKPoint[] points, int wrap) { var p = new GpPath(); p.Lines(points); p.CloseFigure(); return new(p, wrap); }
    public static void GdipGetPathGradientRect(nint b, RectF* to) => *to = Radial(b).Bounds;
    public static void GdipGetPathGradientCenterPoint(nint b, SKPoint* to) => *to = Radial(b).Center;
    public static void GdipSetPathGradientCenterPoint(nint b, SKPoint* to) => Radial(b).Center = *to;
    public static void GdipGetPathGradientCenterColor(nint b, uint* to) => *to = Radial(b).CenterColor;
    public static void GdipSetPathGradientCenterColor(nint b, uint to) => Radial(b).CenterColor = to;
    public static void GdipGetPathGradientSurroundColorCount(nint b, int* to) => *to = Radial(b).Path.Points.Count;
    public static void GdipGetPathGradientSurroundColorsWithCount(nint b, uint* to, int* count)
    {
        var all = Radial(b).Around;
        for (var i = 0; i < *count; i++) to[i] = all[Math.Min(i, all.Length - 1)];
        *count = all.Length;
    }
    public static void GdipSetPathGradientSurroundColorsWithCount(nint b, uint* from, int* count) =>
        Radial(b).Around = *count > 0 && *count <= Radial(b).Path.Points.Count ? new ReadOnlySpan<uint>(from, *count).ToArray() : throw Maths.Wrong();
    public static void GdipGetPathGradientWrapMode(nint b, int* to) => *to = Radial(b).Wrap;
    public static void GdipSetPathGradientWrapMode(nint b, int to) => Radial(b).Wrap = to;
    public static void GdipGetPathGradientFocusScales(nint b, float* x, float* y) => (*x, *y) = Radial(b).Focus;
    public static void GdipSetPathGradientFocusScales(nint b, float x, float y) => Radial(b).Focus = (x, y);
    public static void GdipGetPathGradientBlendCount(nint b, int* to) => *to = Radial(b).Blend.Factors.Length;
    public static void GdipGetPathGradientBlend(nint b, float* f, float* p, int count) { Fill(f, Radial(b).Blend.Factors, count); Fill(p, Radial(b).Blend.Positions, count); }
    public static void GdipSetPathGradientBlend(nint b, float* f, float* p, int count) => Radial(b).Blend.Set(Floats(f, count), Floats(p, count));
    public static void GdipGetPathGradientPresetBlendCount(nint b, int* to) => *to = Radial(b).Blend.Colors?.Length ?? 0;
    public static void GdipGetPathGradientPresetBlend(nint b, uint* c, float* p, int count) => Give(Radial(b).Blend, c, p, count);
    public static void GdipSetPathGradientPresetBlend(nint b, uint* c, float* p, int count) => Radial(b).Blend.Set(Colors(c, count), Floats(p, count));
    public static void GdipSetPathGradientLinearBlend(nint b, float focus, float scale) => Radial(b).Blend.Triangle(focus, scale);
    public static void GdipSetPathGradientSigmaBlend(nint b, float focus, float scale) => Radial(b).Blend.Bell(focus, scale);
    public static void GdipGetPathGradientTransform(nint b, nint m) => Mat(m) = Radial(b).Transform;
    public static void GdipSetPathGradientTransform(nint b, nint m) => Radial(b).Transform = Mat(m);
    public static void GdipResetPathGradientTransform(nint b) => Radial(b).Transform = SKMatrix.Identity;
    public static void GdipMultiplyPathGradientTransform(nint b, nint m, int order) => Radial(b).Transform = Radial(b).Transform.Join(Mat(m), order);
    public static void GdipTranslatePathGradientTransform(nint b, float x, float y, int order) => Radial(b).Transform = Radial(b).Transform.Moved(x, y, order);
    public static void GdipScalePathGradientTransform(nint b, float x, float y, int order) => Radial(b).Transform = Radial(b).Transform.Scaled(x, y, order);
    public static void GdipRotatePathGradientTransform(nint b, float angle, int order) => Radial(b).Transform = Radial(b).Transform.Turned(angle, order);
}
