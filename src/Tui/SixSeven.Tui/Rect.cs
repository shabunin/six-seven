namespace SixSeven.Tui;

/// <summary>A region of the terminal, in cells, counted from 0.</summary>
public readonly record struct Rect(int X, int Y, int W, int H)
{
    /// <summary>The column after the last one.</summary>
    public int Right => X + W;

    /// <summary>The row after the last one.</summary>
    public int Bottom => Y + H;

    public bool IsEmpty => W <= 0 || H <= 0;

    public bool Contains(int col, int row) => col >= X && col < Right && row >= Y && row < Bottom;

    /// <summary>The part that both have; of no width and height where there is none.</summary>
    public Rect Intersect(Rect other)
    {
        int x = Math.Max(X, other.X), y = Math.Max(Y, other.Y);
        int w = Math.Min(Right, other.Right) - x, h = Math.Min(Bottom, other.Bottom) - y;
        return w <= 0 || h <= 0 ? new Rect(x, y, 0, 0) : new Rect(x, y, w, h);
    }

    /// <summary>The rectangle without <paramref name="dx"/> columns at each side and <paramref name="dy"/> rows above and below.</summary>
    public Rect Inset(int dx, int dy) => new(X + dx, Y + dy, Math.Max(0, W - 2 * dx), Math.Max(0, H - 2 * dy));
}
