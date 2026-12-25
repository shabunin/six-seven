using System.Text;

namespace SixSeven.Tui.Tests;

/// <summary>
/// A terminal that knows what <see cref="Canvas.Diff"/> writes and nothing else: it fails on the
/// rest. It is written apart from the parser of the library, so that the two do not agree on a mistake.
/// </summary>
internal sealed class TinyTerminal(int cols, int rows)
{
    public record struct Cell(string Text, CellStyle Style);

    private readonly Cell[,] _cells = Blank(cols, rows);
    private CellStyle _style;
    private int _x, _y;

    public CellStyle Style => _style;

    private static Cell[,] Blank(int cols, int rows)
    {
        var cells = new Cell[rows, cols];
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
                cells[y, x] = new Cell(" ", default);
        }
        return cells;
    }

    public void Write(string s)
    {
        for (int i = 0; i < s.Length;)
        {
            if (s[i] == '\e')
            {
                Assert.Equal('[', s[i + 1]);
                int end = i + 2;
                while (!char.IsAsciiLetter(s[end]))
                    end++;
                Control(s[(i + 2)..end], s[end]);
                i = end + 1;
                continue;
            }
            var rune = Rune.GetRuneAt(s, i);
            i += rune.Utf16SequenceLength;
            int width = Ansi.RuneWidth(rune);
            if (width == 0)
            {
                int at = _cells[_y, _x - 1].Text == "" ? _x - 2 : _x - 1;
                _cells[_y, at].Text += rune;
                continue;
            }
            Assert.InRange(_x + width, 1, cols); // nothing may be written past the edge
            Erase(_x);
            if (width == 2)
                Erase(_x + 1);
            _cells[_y, _x] = new Cell(rune.ToString(), _style);
            if (width == 2)
                _cells[_y, _x + 1] = new Cell("", _style);
            _x += width;
        }
    }

    // Half of a wide character that is written over takes the other with it.
    private void Erase(int x)
    {
        if (_cells[_y, x].Text == "")
            _cells[_y, x - 1].Text = " ";
        if (x + 1 < cols && _cells[_y, x + 1].Text == "")
            _cells[_y, x + 1].Text = " ";
    }

    private void Control(string args, char final)
    {
        int[] n = final == 'm' ? [] : [.. args.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];
        switch (final)
        {
            case 'H':
                (_y, _x) = (n[0] - 1, n[1] - 1);
                Assert.InRange(_y, 0, rows - 1);
                Assert.InRange(_x, 0, cols - 1);
                break;
            case 'C':
                _x += n.Length == 0 ? 1 : n[0];
                Assert.InRange(_x, 0, cols - 1);
                break;
            case 'J':
                Assert.Equal([2], n);
                for (int y = 0; y < rows; y++)
                {
                    for (int x = 0; x < cols; x++)
                        _cells[y, x] = new Cell(" ", new CellStyle(default, _style.Bg));
                }
                break;
            case 'K':
                Assert.Empty(n);
                for (int x = _x; x < cols; x++)
                {
                    Erase(x);
                    _cells[_y, x] = new Cell(" ", new CellStyle(default, _style.Bg));
                }
                break;
            case 'm':
                Sgr(args);
                break;
            default:
                Assert.Fail($"ESC [ {args} {final}");
                break;
        }
    }

    private void Sgr(string args)
    {
        var queue = new Queue<string>(args.Split(';'));
        while (queue.TryDequeue(out string? a))
        {
            switch (a)
            {
                case "0": _style = default; break;
                case "1": _style.Bold = true; break;
                case "2": _style.Dim = true; break;
                case "3": _style.Italic = true; break;
                case "4": _style.Attributes = _style.Attributes & ~CellAttributes.Wavy | CellAttributes.Underlined; break;
                case "4:3": _style.Attributes |= CellAttributes.Wavy | CellAttributes.Underlined; break;
                case "7": _style.Reverse = true; break;
                case "22": _style.Bold = _style.Dim = false; break;
                case "23": _style.Italic = false; break;
                case "24": _style.Attributes &= ~(CellAttributes.Wavy | CellAttributes.Underlined); break;
                case "27": _style.Reverse = false; break;
                case "39": _style.Fg = default; break;
                case "49": _style.Bg = default; break;
                case "59": _style.Underline = default; break;
                case "38": _style.Fg = Color(queue); break;
                case "48": _style.Bg = Color(queue); break;
                case ['5', '8', ':', '5', ':', .. var index]: _style.Underline = CellColor.Ansi256(byte.Parse(index)); break;
                case ['5', '8', ':', '2', ':', ':', .. var rgb]:
                    byte[] c = [.. rgb.Split(':').Select(byte.Parse)];
                    _style.Underline = CellColor.Rgb(c[0], c[1], c[2]);
                    break;
                default:
                    int n = int.Parse(a);
                    if (n is >= 30 and <= 37 or >= 90 and <= 97)
                        _style.Fg = CellColor.Basic(n);
                    else if (n is >= 40 and <= 47 or >= 100 and <= 107)
                        _style.Bg = CellColor.Basic(n);
                    else
                        Assert.Fail($"SGR {a} in {args}");
                    break;
            }
        }
    }

    private static CellColor Color(Queue<string> q) => q.Dequeue() == "5"
        ? CellColor.Ansi256(byte.Parse(q.Dequeue()))
        : CellColor.Rgb(byte.Parse(q.Dequeue()), byte.Parse(q.Dequeue()), byte.Parse(q.Dequeue()));

    /// <summary>Checks that this looks as the canvas does: the style of a letter that is not there cannot be seen.</summary>
    public void AssertShows(Canvas canvas)
    {
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                var want = canvas[x, y];
                string text = want.Width == 0 ? "" : want.Rune + (want.Mark.Value == 0 ? "" : want.Mark.ToString());
                var got = _cells[y, x];
                Assert.True(text == got.Text && Seen(text, want.Style) == Seen(got.Text, got.Style),
                    $"cell {x},{y}: want \"{text}\" {want.Style}, got \"{got.Text}\" {got.Style}");
            }
        }
    }

    private static CellStyle Seen(string text, CellStyle s)
    {
        if (!s.Underlined)
            s.Underline = default;
        if (!Ansi.Undercurl)
        {
            s.Wavy = false;
            s.Underline = default;
        }
        return text == " " && !s.Underlined && !s.Reverse ? new CellStyle(default, s.Bg) : s;
    }
}
