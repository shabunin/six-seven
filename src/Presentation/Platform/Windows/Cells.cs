using SkiaSharp;

namespace Portable.Windows;

/// <summary>
/// A screen whose points are the cells of a terminal. The elements above count in their units as ever, and one point of the
/// screen is 8 of them wide and 16 high: so they round their places to whole cells by themselves, and a line of text is one row.
/// </summary>
public static class Cells
{
    public const int Width = 8, Height = 16;
    /// <summary>The size of all letters, for a terminal has only one. A letter is half as wide, and a line of them as high as a cell.</summary>
    public const double FontSize = 16;

    /// <summary>Decided once, before the first window is made.</summary>
    public static bool On { get; private set; }
    /// <summary>How many cells the terminal takes for a character: 0, 1 or 2.</summary>
    public static Func<int, int> WidthOf { get; private set; } = static _ => 1;
    /// <summary>What becomes of the colours that the elements ask for. Pictures keep theirs.</summary>
    public static Func<SKColor, SKColor> ColorOf { get; private set; } = static c => c;

    public static void Use(Func<int, int> widthOf, Func<SKColor, SKColor> colorOf) => (On, WidthOf, ColorOf) = (true, widthOf, colorOf);
}

[Flags]
public enum CellLook : byte { None = 0, Bold = 1, Italic = 2, Underlined = 4, Struck = 8, /* The right half of the wide sign before it. */ Tail = 16 }

public struct Cell
{
    public SKColor Ground, Ink;
    /// <summary>The character, 0 for none, and one that is written over it.</summary>
    public int Sign, Mark;
    public CellLook Look;
    /// <summary>Lines from the middle to the left, the right, the top and the bottom: 1, 2, 4 and 8. They are shown where no sign is.</summary>
    public byte Lines;
    /// <summary>Which of the fills was the last one to cover it.</summary>
    public int Covered;
}

/// <summary>What is seen in a window, cell by cell.</summary>
public sealed class CellSheet(int width, int height)
{
    private readonly Cell[] _cells = new Cell[width * height];

    public int Width { get; } = width;
    public int Height { get; } = height;
    public ref Cell this[int x, int y] => ref _cells[y * Width + x];
    public Box Bounds => new(0, 0, Width, Height);

    /// <summary>Colour over colour, both as they are.</summary>
    public static SKColor Over(SKColor below, SKColor above)
    {
        if (above.Alpha == 255 || below.Alpha == 0) return above;
        if (above.Alpha == 0) return below;
        double a = above.Alpha / 255.0, b = below.Alpha / 255.0 * (1 - a), all = a + b;
        byte Mix(byte x, byte y) => (byte)Math.Round((x * a + y * b) / all);
        return new(Mix(above.Red, below.Red), Mix(above.Green, below.Green), Mix(above.Blue, below.Blue), (byte)Math.Round(all * 255));
    }

    /// <summary>Lays a colour over a cell and all that is in it.</summary>
    public void Fill(int x, int y, SKColor c, int step = 0)
    {
        if (c.Alpha == 0) return;
        ref var cell = ref this[x, y];
        cell.Ground = Over(cell.Ground, c);
        if (c.Alpha >= 250)
        {
            Cut(x, y);
            (cell.Sign, cell.Mark, cell.Look, cell.Lines, cell.Covered) = (0, 0, 0, 0, step);
        }
        else if (cell.Sign != 0 || cell.Lines != 0) cell.Ink = Over(cell.Ink, c);
    }

    public void Write(int x, int y, int sign, int width, SKColor ink, CellLook look = 0)
    {
        ref var cell = ref this[x, y];
        Cut(x, y);
        (cell.Sign, cell.Mark, cell.Ink, cell.Look, cell.Lines) = (sign, 0, Over(cell.Ground, ink), look, 0);
        if (width < 2 || x + 1 >= Width) return;
        Cut(x + 1, y);
        ref var tail = ref this[x + 1, y];
        (tail.Sign, tail.Mark, tail.Look, tail.Lines) = (0, 0, CellLook.Tail, 0);
    }

    /// <summary>A wide sign is gone as a whole when one half of it is written over.</summary>
    private void Cut(int x, int y)
    {
        if ((this[x, y].Look & CellLook.Tail) != 0 && x > 0) (this[x - 1, y].Sign, this[x - 1, y].Mark) = (0, 0);
        else if (x + 1 < Width && (this[x + 1, y].Look & CellLook.Tail) != 0) this[x + 1, y].Look = 0;
    }

    /// <summary>Puts another sheet on this one, as far as it fits. Where it has nothing this one is seen.</summary>
    public void Put(CellSheet other, int left, int top, Box clip)
    {
        for (var y = Math.Max(0, Math.Max(clip.Top, top)); y < Math.Min(Math.Min(Height, clip.Bottom), top + other.Height); y++)
            for (var x = Math.Max(0, Math.Max(clip.Left, left)); x < Math.Min(Math.Min(Width, clip.Right), left + other.Width); x++)
            {
                ref var from = ref other[x - left, y - top];
                if (from.Ground.Alpha > 0) Fill(x, y, from.Ground);
                if (from.Sign == 0 && from.Lines == 0 && (from.Look & CellLook.Tail) == 0) continue;
                ref var to = ref this[x, y];
                Cut(x, y);
                (to.Sign, to.Mark, to.Ink, to.Look, to.Lines) = (from.Sign, from.Mark, from.Ink, from.Look, from.Lines);
            }
    }

    public CellSheet Copy()
    {
        var c = new CellSheet(Width, Height);
        _cells.CopyTo(c._cells, 0);
        return c;
    }
}
