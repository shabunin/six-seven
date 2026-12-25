using SkiaSharp;

namespace Portable.Windows;

/// <summary>Where a window with transparent places has something, in squares of some points: elsewhere the mouse belongs to what lies below, as in Windows.</summary>
public sealed class Solid
{
    public const int Square = 4;
    private readonly int _width, _height;
    private readonly bool[] _is;

    public Solid(SKPicture picture, int width, int height)
    {
        (_width, _height) = ((Math.Max(1, width) + Square - 1) / Square, (Math.Max(1, height) + Square - 1) / Square);
        using var small = new SKBitmap(new SKImageInfo(_width, _height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(small))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(1f / Square);
            canvas.DrawPicture(picture);
        }
        _is = new bool[_width * _height];
        var points = small.GetPixelSpan();
        for (var i = 0; i < _is.Length; i++) _is[i] = points[i * 4 + 3] != 0;
    }

    public bool At(int x, int y) => x >= 0 && y >= 0 && x / Square < _width && y / Square < _height && _is[y / Square * _width + x / Square];
    public bool IsSameAs(Solid? other) => other != null && other._width == _width && other._is.AsSpan().SequenceEqual(_is);

    /// <summary>The same as rectangles, row by row; rows that are alike are one.</summary>
    public List<(int X, int Y, int Width, int Height)> Rectangles()
    {
        var all = new List<(int X, int Y, int Width, int Height)>();
        for (var y = 0; y < _height;)
        {
            var row = _is.AsSpan(y * _width, _width);
            var next = y + 1;
            while (next < _height && _is.AsSpan(next * _width, _width).SequenceEqual(row)) next++;
            for (var x = 0; x < _width; x++)
                if (row[x])
                {
                    var from = x;
                    while (x < _width && row[x]) x++;
                    all.Add((from * Square, y * Square, (x - from) * Square, (next - y) * Square));
                }
            y = next;
        }
        return all;
    }
}
