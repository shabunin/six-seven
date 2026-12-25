using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Portable.Drawing;

/// <summary>Whether System.Drawing goes to the functions here or to those of Windows.</summary>
public static class Own
{
    /// <summary>On Windows those of Windows are taken. SIXSEVEN_DRAWING=own is for comparing the two.</summary>
    public static bool IsOn { get; } = !OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("SIXSEVEN_DRAWING") == "own";

    /// <summary>Only Windows says when its colors change. Elsewhere .NET throws when somebody wants to hear of it: once for the first brush in such a color.</summary>
    public static void Hear(Microsoft.Win32.UserPreferenceChangedEventHandler told) { if (OperatingSystem.IsWindows()) Microsoft.Win32.SystemEvents.UserPreferenceChanged += told; }

    /// <summary>Nobody has written that one yet. The number says so to System.Drawing.</summary>
    public static int Missing(string function)
    {
        _ = Portable.Missing.Call("gdiplus", function);
        return (int)Status.NotImplemented;
    }
}

/// <summary>What the functions of GDI+ answer. Most of ours throw what System.Drawing would make of it instead.</summary>
internal enum Status { Ok = 0, InvalidParameter = 2, OutOfMemory = 3, InsufficientBuffer = 5, NotImplemented = 6, FontFamilyNotFound = 14, NotTrueTypeFont = 16, PropertyNotFound = 19 }

[StructLayout(LayoutKind.Sequential)]
public struct RectF(float x, float y, float width, float height)
{
    public float X = x, Y = y, Width = width, Height = height;
    public static implicit operator SKRect(RectF r) => new(r.X, r.Y, r.X + r.Width, r.Y + r.Height);
    public static implicit operator RectF(SKRect r) => new(r.Left, r.Top, r.Width, r.Height);
}

[StructLayout(LayoutKind.Sequential)]
public struct RectI
{
    public int X, Y, Width, Height;
    public static implicit operator SKRect(RectI r) => new(r.X, r.Y, r.X + r.Width, r.Y + r.Height);
    public static implicit operator RectF(RectI r) => new(r.X, r.Y, r.Width, r.Height);
}

/// <summary>In GDI+ a matrix is a thing of its own with a number.</summary>
internal sealed class GpMatrix(SKMatrix value) { public SKMatrix M = value; }

internal static unsafe class Maths
{
    public const int Prepend = 0;

    /// <summary>x' = x·a + y·c + dx, y' = x·b + y·d + dy.</summary>
    public static SKMatrix Matrix(float a, float b, float c, float d, float dx, float dy) => new(a, c, dx, b, d, dy, 0, 0, 1);
    public static SKMatrix Join(this SKMatrix m, SKMatrix with, int order) => order == Prepend ? SKMatrix.Concat(m, with) : SKMatrix.Concat(with, m);
    public static SKMatrix Moved(this SKMatrix m, float x, float y, int order) => m.Join(SKMatrix.CreateTranslation(x, y), order);
    public static SKMatrix Scaled(this SKMatrix m, float x, float y, int order) => m.Join(SKMatrix.CreateScale(x, y), order);
    public static SKMatrix Turned(this SKMatrix m, float degrees, int order) => m.Join(Turn(degrees), order);
    /// <summary>With the sharp corners exact: the sine of 180 degrees is not quite 0 otherwise.</summary>
    public static SKMatrix Turn(float degrees)
    {
        var (s, c) = (degrees % 360) switch
        {
            0 => (0.0, 1.0), 90 or -270 => (1, 0), 180 or -180 => (0, -1), 270 or -90 => (-1, 0),
            var d => Math.SinCos(d * Math.PI / 180),
        };
        return Matrix((float)c, (float)s, (float)-s, (float)c, 0, 0);
    }
    public static SKMatrix Inverse(this SKMatrix m) => m.TryInvert(out var i) ? i : throw Wrong();
    public static bool CanInvert(this SKMatrix m) => m.TryInvert(out _) && Math.Abs((double)m.ScaleX * m.ScaleY - (double)m.SkewX * m.SkewY) > 1e-30;
    /// <summary>How much longer things get, on average.</summary>
    public static float Growth(this SKMatrix m) => (float)Math.Sqrt(Math.Abs((double)m.ScaleX * m.ScaleY - (double)m.SkewX * m.SkewY));
    public static bool IsUpright(this SKMatrix m) => m is { SkewX: 0, SkewY: 0 } or { ScaleX: 0, ScaleY: 0 };

    /// <summary>What System.Drawing throws for a wrong parameter.</summary>
    public static ArgumentException Wrong() => new("Parameter is not valid.");

    public static SKPoint[] Points(SKPointI* p, int count)
    {
        var to = new SKPoint[Math.Max(count, 0)];
        for (var i = 0; i < to.Length; i++) to[i] = p[i];
        return to;
    }
    public static SKPoint[] Points(SKPoint* p, int count) => new ReadOnlySpan<SKPoint>(p, Math.Max(count, 0)).ToArray();

    public static SKColor Mix(SKColor a, SKColor b, float t)
    {
        byte One(byte x, byte y) => (byte)Math.Clamp(x + (y - x) * t + .5f, 0, 255);
        return new(One(a.Red, b.Red), One(a.Green, b.Green), One(a.Blue, b.Blue), One(a.Alpha, b.Alpha));
    }
}

/// <summary>The functions by their names in Windows. Which of them there have to be, tools/DrawingPatch checks.</summary>
public static unsafe partial class Flat
{
    private static nint New(object o) => Handles.Add(o);
    private static void Put(nint* to, object o) => *to = Handles.Add(o);
    private static T Of<T>(nint h) where T : class => Handles.Find<T>(h) ?? throw Maths.Wrong();
    private static T? If<T>(nint h) where T : class => h == 0 ? null : Of<T>(h);
    private static int Told(bool yes) => yes ? 1 : 0;

    private static void Copy(float* from, float* to, int count) => Buffer.MemoryCopy(from, to, 4L * count, 4L * count);
    private static void Fill<T>(T* to, IReadOnlyList<T> from, int count) where T : unmanaged
    {
        for (var i = 0; i < count && i < from.Count; i++) to[i] = from[i];
    }

    // Matrices.

    private static ref SKMatrix Mat(nint m) => ref Of<GpMatrix>(m).M;

    public static void GdipCreateMatrix(nint* m) => Put(m, new GpMatrix(SKMatrix.Identity));
    public static void GdipCreateMatrix2(float a, float b, float c, float d, float dx, float dy, nint* m) => Put(m, new GpMatrix(Maths.Matrix(a, b, c, d, dx, dy)));
    public static void GdipCreateMatrix3(RectF* r, SKPoint* p, nint* m) => Put(m, new GpMatrix(Between(*r, p[0], p[1], p[2])));
    public static void GdipCreateMatrix3I(RectI* r, SKPointI* p, nint* m) => Put(m, new GpMatrix(Between(*r, p[0], p[1], p[2])));
    /// <summary>Puts the upper left, upper right and lower left corner of a rectangle onto three points.</summary>
    internal static SKMatrix Between(RectF r, SKPoint a, SKPoint b, SKPoint c)
    {
        if (r.Width == 0 || r.Height == 0) throw Maths.Wrong();
        return Maths.Matrix((b.X - a.X) / r.Width, (b.Y - a.Y) / r.Width, (c.X - a.X) / r.Height, (c.Y - a.Y) / r.Height, a.X, a.Y).Moved(-r.X, -r.Y, Maths.Prepend);
    }
    public static void GdipCloneMatrix(nint m, nint* to) => Put(to, new GpMatrix(Mat(m)));
    public static void GdipDeleteMatrix(nint m) => Handles.Release(m);
    public static void GdipSetMatrixElements(nint m, float a, float b, float c, float d, float dx, float dy) => Mat(m) = Maths.Matrix(a, b, c, d, dx, dy);
    public static void GdipGetMatrixElements(nint m, float* to)
    {
        var x = Mat(m);
        (to[0], to[1], to[2], to[3], to[4], to[5]) = (x.ScaleX, x.SkewY, x.SkewX, x.ScaleY, x.TransX, x.TransY);
    }
    public static void GdipMultiplyMatrix(nint m, nint with, int order) => Mat(m) = Mat(m).Join(Mat(with), order);
    public static void GdipTranslateMatrix(nint m, float x, float y, int order) => Mat(m) = Mat(m).Moved(x, y, order);
    public static void GdipScaleMatrix(nint m, float x, float y, int order) => Mat(m) = Mat(m).Scaled(x, y, order);
    public static void GdipRotateMatrix(nint m, float angle, int order) => Mat(m) = Mat(m).Turned(angle, order);
    public static void GdipShearMatrix(nint m, float x, float y, int order) => Mat(m) = Mat(m).Join(Maths.Matrix(1, y, x, 1, 0, 0), order);
    public static void GdipInvertMatrix(nint m) => Mat(m) = Mat(m).CanInvert() ? Mat(m).Inverse() : throw Maths.Wrong();
    public static void GdipTransformMatrixPoints(nint m, SKPoint* p, int count) { for (var i = 0; i < count; i++) p[i] = Mat(m).MapPoint(p[i]); }
    public static void GdipTransformMatrixPointsI(nint m, SKPointI* p, int count) { for (var i = 0; i < count; i++) p[i] = SKPointI.Round(Mat(m).MapPoint(p[i])); }
    public static void GdipVectorTransformMatrixPoints(nint m, SKPoint* p, int count) { for (var i = 0; i < count; i++) p[i] = Mat(m).MapVector(p[i]); }
    public static void GdipVectorTransformMatrixPointsI(nint m, SKPointI* p, int count) { for (var i = 0; i < count; i++) p[i] = SKPointI.Round(Mat(m).MapVector(p[i])); }
    public static void GdipIsMatrixInvertible(nint m, int* yes) => *yes = Told(Mat(m).CanInvert());
    public static void GdipIsMatrixIdentity(nint m, int* yes) => *yes = Told(Mat(m).IsIdentity);
    public static void GdipIsMatrixEqual(nint m, nint other, int* yes) => *yes = Told(Mat(m) == Mat(other));

    public static int GdiplusStartup(nint* token, void* input, void* output) { *token = 1; return 0; }
}
