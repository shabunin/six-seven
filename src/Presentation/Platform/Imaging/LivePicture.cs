using Portable.Windows;
using SkiaSharp;

namespace Portable.Imaging;

/// <summary>A picture that becomes another one while it is shown. It is kept as it was drawn, not as points, so that it stays sharp.</summary>
public sealed unsafe class LivePicture : Picture
{
    /// <summary>What it is at one moment: drawn, or in a terminal the cells. Nothing of both as long as nothing was drawn.</summary>
    public sealed record State(SKPicture? Drawn, CellSheet? Cells, int Width, int Height);
    private volatile State _now = new(null, null, 1, 1);

    public State Now => _now;
    public override int Width => _now.Width;
    public override int Height => _now.Height;
    public override PixelLayout Layout => PixelLayout.Pbgra32;

    internal void Set(SKPicture? drawn, CellSheet? cells, int width, int height) => _now = new(drawn, cells, width, height);
    /// <summary>Told, on whichever thread it is, when there is another one.</summary>
    public event Action? Changed;
    internal void Tell() => Changed?.Invoke();

    public override void Copy(Area part, int stride, byte* to)
    {
        using var s = SKSurface.Create(new SKImageInfo(part.Width, part.Height, SKColorType.Bgra8888, SKAlphaType.Premul), (nint)to, stride);
        s.Canvas.Clear();
        s.Canvas.Translate(-part.X, -part.Y);
        if (_now.Drawn is { } p) s.Canvas.DrawPicture(p);
        s.Flush();
    }
}
