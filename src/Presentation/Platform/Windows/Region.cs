using SkiaSharp;

namespace Portable.Windows;

/// <summary>The part of a window that is there: what lies outside of it is not drawn and does not feel the mouse.</summary>
public sealed class Region(SKPath shape)
{
    public SKPath Shape { get; } = shape;

    public static nint Rectangle(int left, int top, int right, int bottom)
    {
        var p = new SKPath();
        p.AddRect(new(left, top, right, bottom));
        return Handles.Add(new Region(p));
    }
    /// <summary>The last point on the right and at the bottom does not belong to it, as in Windows.</summary>
    public static nint Round(int left, int top, int right, int bottom, int width, int height)
    {
        var p = new SKPath();
        p.AddRoundRect(new SKRect(left, top, right - 1, bottom - 1), width / 2f, height / 2f);
        return Handles.Add(new Region(p));
    }
    /// <summary>Puts into the first what the other two make together: 1 and, 2 or, 3 xor, 4 without, 5 the first as it is.</summary>
    public static int Combine(nint to, nint a, nint b, int how)
    {
        if (Handles.Find<Region>(to) is not { } target || Handles.Find<Region>(a) is not { } first) return 0;
        var second = Handles.Find<Region>(b);
        using var made = how == 5 || second == null ? new SKPath(first.Shape) : first.Shape.Op(second.Shape, how switch { 1 => SKPathOp.Intersect, 2 => SKPathOp.Union, 3 => SKPathOp.Xor, _ => SKPathOp.Difference });
        target.Shape.Reset();
        target.Shape.AddPath(made);
        return made.IsEmpty ? 1 : made.IsRect ? 2 : 3;
    }
}

public sealed partial class Window
{
    /// <summary>What the program cut the window to, from the corner of its frame.</summary>
    public Region? Region { get; private set; }

    public void SetRegion(nint region, bool redraw)
    {
        Region = region == 0 ? null : Handles.Find<Region>(region);
        Host?.SetRegion(Region);
        if (redraw) Root.Redraw();
    }
}
