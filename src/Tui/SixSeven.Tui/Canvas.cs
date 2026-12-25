using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

namespace SixSeven.Tui;

/// <summary>A cell of a <see cref="Canvas"/>.</summary>
// Every field is of four bytes or a multiple of it: with no padding between them, rows can be compared as bytes.
public readonly struct CanvasCell : IEquatable<CanvasCell>
{
    private readonly int _rune;
    private readonly int _mark;
    private readonly int _width;

    internal CanvasCell(int rune, int width, in CellStyle style, int mark = 0)
    {
        _rune = rune;
        _mark = mark;
        _width = width;
        Style = style;
    }

    public CellStyle Style { get; }

    /// <summary>The character, or U+0000 in the second half of a wide one.</summary>
    public Rune Rune => new(_rune);

    /// <summary>A combining mark that is drawn over the character, such as the accent of an "e" that U+0301 follows; U+0000 for none.</summary>
    public Rune Mark => new(_mark);

    /// <summary>1, or 2 for a wide character and 0 for the cell after it, which belongs to it.</summary>
    public int Width => _width;

    /// <summary>The style as far as it can be seen: that of the letter is not, where there is none.</summary>
    internal CellStyle Drawn
    {
        get
        {
            var s = Style;
            if (!s.Underlined)
            {
                s.Underline = default;
                if (_rune == ' ' && _mark == 0 && !s.Reverse)
                    return new CellStyle(default, s.Bg);
            }
            return s;
        }
    }

    /// <summary>Whether the cell looks as it should when the terminal writes its character in a style.</summary>
    internal bool IsDrawnBy(in CellStyle style)
    {
        var s = Drawn;
        return s == style
            || _rune == ' ' && _mark == 0 && s.Bg == style.Bg && !s.Underlined && !s.Reverse && !style.Underlined && !style.Reverse;
    }

    internal bool IsBlank => _rune == ' ' && _mark == 0 && Drawn == default;

    internal bool IsAscii => _rune is >= ' ' and < 0x7f && _mark == 0;

    internal CanvasCell WithMark(int mark) => new(_rune, _width, Style, mark);

    public bool Equals(CanvasCell other) =>
        _rune == other._rune && _mark == other._mark && _width == other._width && Style == other.Style;

    public override bool Equals(object? obj) => obj is CanvasCell other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(_rune, _mark, _width, Style);

    public static bool operator ==(CanvasCell a, CanvasCell b) => a.Equals(b);

    public static bool operator !=(CanvasCell a, CanvasCell b) => !a.Equals(b);
}

/// <summary>
/// A frame of the terminal, cell by cell, that is put together before any of it is shown. What is
/// drawn stays inside the cells that it is given, whatever escape sequences and wide characters
/// it holds, and <see cref="Diff"/> tells how to turn one frame into the next.
/// </summary>
public sealed class Canvas
{
    private CanvasCell[] _cells = [];
    private Rect _clip;
    private readonly Stack<Rect> _clips = new();

    /// <summary>A canvas of blank cells. It has one column and one row at the least.</summary>
    public Canvas(int cols, int rows) => Reset(cols, rows);

    public int Cols { get; private set; }

    public int Rows { get; private set; }

    /// <summary>What can be drawn on now: the whole canvas, or what <see cref="PushClip"/> has left of it.</summary>
    public Rect Clip => _clip;

    /// <summary>Makes every cell blank, changes the size and forgets the clip rectangles. The memory is used again where it suffices.</summary>
    public void Reset(int cols, int rows)
    {
        Resize(cols, rows);
        _clips.Clear();
        _clip = new Rect(0, 0, Cols, Rows);
        _cells.AsSpan(0, Cols * Rows).Fill(Blank(default));
    }

    private void Resize(int cols, int rows)
    {
        Cols = Math.Max(1, cols);
        Rows = Math.Max(1, rows);
        if (_cells.Length < Cols * Rows)
            _cells = new CanvasCell[Cols * Rows];
    }

    /// <summary>Takes the size and the cells of another canvas.</summary>
    public void CopyFrom(Canvas other)
    {
        Resize(other.Cols, other.Rows);
        _clips.Clear();
        _clip = new Rect(0, 0, Cols, Rows);
        other._cells.AsSpan(0, Cols * Rows).CopyTo(_cells);
    }

    /// <summary>Has all that is drawn until <see cref="PopClip"/> stay inside a rectangle, and inside those pushed before it.</summary>
    public void PushClip(Rect r)
    {
        _clips.Push(_clip);
        _clip = _clip.Intersect(r);
    }

    public void PopClip()
    {
        if (!_clips.TryPop(out var previous))
            throw new InvalidOperationException("PopClip without a PushClip");
        _clip = previous;
    }

    public CanvasCell this[int x, int y]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(x);
            ArgumentOutOfRangeException.ThrowIfNegative(y);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(x, Cols);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Rows);
            return _cells[y * Cols + x];
        }
    }

    public CanvasCell GetCell(int x, int y) => this[x, y];

    private static CanvasCell Blank(in CellStyle style) => new(' ', 1, style);

    // Writes a cell that is on the canvas. Half of a wide character cannot be drawn: where one half
    // is written over, the other becomes a space.
    private void Set(int index, int x, in CanvasCell cell)
    {
        int width = _cells[index].Width;
        if (width == 0 && x > 0)
            _cells[index - 1] = Blank(_cells[index - 1].Style);
        else if (width == 2 && x + 1 < Cols)
            _cells[index + 1] = Blank(_cells[index + 1].Style);
        _cells[index] = cell;
    }

    /// <summary>Draws a character, in a row that is inside the clip. Returns the index of its cell, or -1 if it is not all inside.</summary>
    private int Place(int x, int y, int rune, int width, in CellStyle style)
    {
        bool inside = x >= _clip.X && x < _clip.Right;
        int index = y * Cols + x;
        if (width == 1)
        {
            if (!inside)
                return -1;
            Set(index, x, new CanvasCell(rune, 1, style));
            return index;
        }
        bool restInside = x + 1 >= _clip.X && x + 1 < _clip.Right;
        if (inside && restInside)
        {
            Set(index, x, new CanvasCell(rune, 2, style));
            Set(index + 1, x + 1, new CanvasCell(0, 0, style));
            return index;
        }
        if (inside)
            Set(index, x, Blank(style));
        else if (restInside)
            Set(index + 1, x + 1, Blank(style));
        return -1;
    }

    /// <summary>Fills a rectangle with spaces.</summary>
    public void FillRect(Rect r, CellStyle style)
    {
        r = r.Intersect(_clip);
        var blank = Blank(style);
        for (int y = r.Y; y < r.Bottom; y++)
        {
            // Only at the edges can a wide character be cut in two.
            int row = y * Cols;
            Set(row + r.X, r.X, blank);
            Set(row + r.Right - 1, r.Right - 1, blank);
            _cells.AsSpan(row + r.X, r.W).Fill(blank);
        }
    }

    /// <summary>Fills a rectangle with spaces, in the style of an escape sequence such as "\e[48;5;234m".</summary>
    public void FillRect(Rect r, string? ansi) => FillRect(r, CellStyle.Parse(ansi));

    /// <summary>
    /// Draws a line of text with SGR sequences in it on exactly <paramref name="maxWidth"/> cells:
    /// what is longer is cut, and what is left is filled with spaces. Other escape sequences are
    /// dropped.
    /// </summary>
    /// <param name="defaultBgAnsi">The style of cells that the text gives none. A cell whose style has no background takes the one of this.</param>
    public void Blit(int x, int y, int maxWidth, string styled, string? defaultBgAnsi = null) =>
        Blit(x, y, maxWidth, styled, CellStyle.Parse(defaultBgAnsi));

    /// <inheritdoc cref="Blit(int, int, int, string, string?)"/>
    public void Blit(int x, int y, int maxWidth, ReadOnlySpan<char> styled, CellStyle baseStyle)
    {
        if (y < _clip.Y || y >= _clip.Bottom)
            return;
        var style = baseStyle;
        int col = 0;
        int last = -1; // the cell of the character drawn last, which a combining mark belongs to
        for (int i = 0; i < styled.Length && col < maxWidth && x + col < _clip.Right;)
        {
            if (Ansi.IsEscape(styled, i))
            {
                int end = Ansi.SkipEscape(styled, i);
                if (styled[end - 1] == 'm')
                {
                    style.Apply(styled[(i + 2)..(end - 1)]);
                    if (style.Bg.IsDefault)
                        style.Bg = baseStyle.Bg;
                }
                i = end;
                continue;
            }
            i += Ansi.Read(styled, i, out var rune, out int width);
            if (width == 0)
            {
                AddMark(last, rune);
                continue;
            }
            if (col + width > maxWidth)
                break;
            last = Place(x + col, y, rune.Value, width, style);
            col += width;
        }
        FillRect(new Rect(x + col, y, Math.Min(maxWidth, _clip.Right - x) - col, 1), baseStyle);
    }

    /// <summary>Draws lines of styled text on a rectangle, all of which they cover.</summary>
    public void Blit(Rect r, IReadOnlyList<string> lines, string? defaultBgAnsi = null)
    {
        var baseStyle = CellStyle.Parse(defaultBgAnsi);
        for (int row = 0; row < r.H; row++)
            Blit(r.X, r.Y + row, r.W, row < lines.Count ? lines[row] : "", baseStyle);
    }

    /// <summary>
    /// Writes plain text, all in one style. Control characters in it are left out.
    /// </summary>
    /// <returns>
    /// The cells written, so that more text can follow at x plus that. Text ends at the right edge
    /// of the clip; what is hidden to the left of it counts.
    /// </returns>
    public int Put(int x, int y, ReadOnlySpan<char> plainText, CellStyle style, int maxWidth = int.MaxValue)
    {
        bool visible = y >= _clip.Y && y < _clip.Bottom;
        int col = 0, last = -1;
        for (int i = 0; i < plainText.Length && col < maxWidth && x + col < _clip.Right;)
        {
            i += Ansi.Read(plainText, i, out var rune, out int width);
            if (width == 0)
            {
                AddMark(last, rune);
                continue;
            }
            if (col + width > maxWidth)
                break;
            if (visible)
                last = Place(x + col, y, rune.Value, width, style);
            col += Math.Min(width, _clip.Right - x - col);
        }
        return col;
    }

    // A letter takes one mark; another over it is left out.
    private void AddMark(int index, Rune mark)
    {
        if (index >= 0 && _cells[index].Mark.Value == 0
            && Rune.GetUnicodeCategory(mark) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.EnclosingMark)
            _cells[index] = _cells[index].WithMark(mark.Value);
    }

    private ReadOnlySpan<CanvasCell> Row(int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Rows);
        return _cells.AsSpan(y * Cols, Cols);
    }

    /// <summary>The characters of a row, its spaces at the end among them.</summary>
    public string RowText(int y)
    {
        var o = new ArrayBufferWriter<char>(Cols + 1);
        foreach (ref readonly var cell in Row(y))
            Write(o, cell);
        return new string(o.WrittenSpan);
    }

    /// <summary>Every row as a text with SGR sequences, for what takes lines of text. Each row begins and ends in the default style.</summary>
    public string[] ToAnsiRows()
    {
        var rows = new string[Rows];
        var o = new ArrayBufferWriter<char>(Cols * 2);
        for (int y = 0; y < Rows; y++)
        {
            o.ResetWrittenCount();
            var style = default(CellStyle);
            foreach (ref readonly var cell in Row(y))
            {
                if (cell.Width == 0)
                    continue;
                if (cell.Style != style)
                {
                    if (style != default)
                        o.Write(Ansi.Reset);
                    style = cell.Style;
                    o.Write(style.ToAnsi());
                }
                Write(o, cell);
            }
            if (style != default)
                o.Write(Ansi.Reset);
            rows[y] = new string(o.WrittenSpan);
        }
        return rows;
    }

    /// <summary>
    /// What to write to a terminal that shows <paramref name="previous"/> for it to show this one:
    /// only the cells that differ, and "" if none does. Without a previous frame, or with one of
    /// another size, the terminal is cleared first. The style of the terminal is to be the default
    /// before it, and is so after it; the cursor may be anywhere.
    /// </summary>
    public string Diff(Canvas? previous)
    {
        var o = new ArrayBufferWriter<char>(256);
        WriteDiff(o, previous);
        return new string(o.WrittenSpan);
    }

    internal void WriteDiff(ArrayBufferWriter<char> o, Canvas? previous)
    {
        var blank = Blank(default);
        bool clear = previous is null || previous.Cols != Cols || previous.Rows != Rows;
        if (clear)
            o.Write("\e[0m\e[2J");

        var style = default(CellStyle);
        int cursorX = -1, cursorY = -1; // where the cursor of the terminal is, once that is known
        for (int y = 0; y < Rows; y++)
        {
            var row = Row(y);
            var old = clear ? default : previous!.Row(y);
            if (!clear && MemoryMarshal.AsBytes(row).SequenceEqual(MemoryMarshal.AsBytes(old)))
                continue;

            int end = Cols; // after the last cell that differs
            while (end > 0 && Same(row, old, end - 1, blank))
                end--;
            int blanks = Cols; // from here to the end of the row there is nothing
            while (blanks > 0 && row[blanks - 1].IsBlank)
                blanks--;

            for (int x = 0; x < end;)
            {
                ref readonly var cell = ref row[x];
                // The second half of a wide character never differs alone.
                if (cell.Width == 0 || Same(row, old, x, blank))
                {
                    x++;
                    continue;
                }
                if (y != cursorY || x != cursorX)
                {
                    if (y != cursorY || !WriteGap(o, row[cursorX..x], style))
                        MoveTo(o, x, y, y == cursorY ? x - cursorX : 0);
                }
                cursorY = y;
                cursorX = x;
                if (x >= blanks && end - x > 3)
                {
                    CellStyle.WriteTransition(o, style, default);
                    style = default;
                    o.Write("\e[K");
                    break;
                }
                if (!cell.IsDrawnBy(style))
                {
                    CellStyle.WriteTransition(o, style, cell.Drawn);
                    style = cell.Drawn;
                }
                Write(o, cell);
                x += cell.Width;
                cursorX = x;
            }
        }
        CellStyle.WriteTransition(o, style, default);
    }

    private static bool Same(ReadOnlySpan<CanvasCell> row, ReadOnlySpan<CanvasCell> old, int x, in CanvasCell blank)
    {
        ref readonly var a = ref row[x];
        ref readonly var b = ref old.IsEmpty ? ref blank : ref old[x];
        return a == b || a.Rune == b.Rune && a.Mark == b.Mark && a.Width == b.Width && a.Drawn == b.Drawn;
    }

    // Up to three cells that have not changed are written again, if it takes nothing but their
    // characters: that is shorter than to move the cursor over them.
    private static bool WriteGap(ArrayBufferWriter<char> o, ReadOnlySpan<CanvasCell> gap, in CellStyle style)
    {
        if (gap.Length > 3)
            return false;
        foreach (ref readonly var cell in gap)
        {
            if (!cell.IsAscii || !cell.IsDrawnBy(style))
                return false;
        }
        foreach (ref readonly var cell in gap)
            Write(o, cell);
        return true;
    }

    private static void MoveTo(ArrayBufferWriter<char> o, int x, int y, int right)
    {
        o.Write("\e[");
        if (right > 0)
        {
            if (right > 1)
                Write(o, right);
            o.Write("C");
            return;
        }
        Write(o, y + 1);
        o.Write(";");
        Write(o, x + 1);
        o.Write("H");
    }

    internal static void Write(ArrayBufferWriter<char> o, int number)
    {
        number.TryFormat(o.GetSpan(11), out int written);
        o.Advance(written);
    }

    private static void Write(ArrayBufferWriter<char> o, in CanvasCell cell)
    {
        if (cell.Width == 0)
            return;
        var span = o.GetSpan(4);
        int written = cell.Rune.EncodeToUtf16(span);
        if (cell.Mark.Value != 0)
            written += cell.Mark.EncodeToUtf16(span[written..]);
        o.Advance(written);
    }
}
