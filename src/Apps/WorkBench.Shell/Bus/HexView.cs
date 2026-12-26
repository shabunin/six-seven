using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace SixSeven.Host;

/// <summary>
/// Bytes in rows: where a row begins, its bytes in hexadecimal, and the same as letters. Some of them can be marked. A click or the arrow
/// keys choose a byte, and whoever shows them marks what belongs to it.
/// </summary>
internal sealed class HexView : FrameworkElement
{
    // How many letters stand before the first byte.
    private const int Before = 6;

    private byte[] _bytes = [];
    private IReadOnlySet<int> _hidden = new HashSet<int>();
    private int _inRow = 16;
    private bool _hasLetters = true;
    private Size _letter;

    static HexView() => FocusableProperty.OverrideMetadata(typeof(HexView), new FrameworkPropertyMetadata(true));

    public HexView()
    {
        AutomationProperties.SetName(this, "Bytes");
        Looks.Follow(this, _ => { _letter = default; InvalidateMeasure(); InvalidateVisual(); });
    }

    /// <summary>Told which byte the user has chosen.</summary>
    internal Action<int>? Chosen { get; set; }

    /// <summary>The first of the bytes that are marked, and how many they are.</summary>
    internal (int Start, int Length) Marked { get; private set; }

    /// <param name="hidden">The places of bytes that nobody is to see. There are points for them.</param>
    internal void Show(byte[] bytes, IReadOnlySet<int> hidden)
    {
        (_bytes, _hidden, Marked) = (bytes, hidden, default);
        InvalidateMeasure();
        InvalidateVisual();
    }

    internal void Mark(int start, int length)
    {
        if (Marked == (start, length)) return;
        Marked = (start, length);
        InvalidateVisual();
        // A long frame may have it further down.
        if (length > 0 && _letter.Height > 0) BringIntoView(new(0, start / _inRow * _letter.Height, 1, ((start + length - 1) / _inRow - start / _inRow + 1) * _letter.Height));
    }

    /// <summary>All of it as it stands there.</summary>
    internal string Text => string.Join(Environment.NewLine, Enumerable.Range(0, Rows).Select(r => Row(r).TrimEnd()));

    private int Rows => (_bytes.Length + _inRow - 1) / _inRow;
    /// <summary>In a long row there is a gap in the middle.</summary>
    private int ColumnOf(int i) => Before + 3 * i + i / 8;
    private int Letters => ColumnOf(_inRow - 1) + 4;

    private string Row(int row)
    {
        var (hex, letters) = (new StringBuilder($"{row * _inRow:X4}".PadRight(Before)), new StringBuilder());
        for (var i = 0; i < _inRow && row * _inRow + i is var n && n < _bytes.Length; i++)
        {
            var isHidden = _hidden.Contains(n);
            hex.Append(' ', ColumnOf(i) - hex.Length).Append(isHidden ? "••" : $"{_bytes[n]:X2}");
            if (_hasLetters) letters.Append(isHidden ? '•' : _bytes[n] is >= 0x20 and < 0x7F ? (char)_bytes[n] : '·');
        }
        return letters.Length == 0 ? $"{hex}" : $"{hex.Append(' ', Letters - hex.Length)}{letters}";
    }

    /// <summary>The middle of a byte.</summary>
    internal Point PlaceOf(int index) => new((ColumnOf(index % _inRow) + 1) * _letter.Width, (index / _inRow + .5) * _letter.Height);

    /// <returns>-1 where there is none.</returns>
    private int At(Point p)
    {
        var column = (int)(p.X / _letter.Width);
        var i = column >= Letters ? _hasLetters ? column - Letters : -1 : column < Before ? -1 : Enumerable.Range(0, _inRow).Last(b => ColumnOf(b) <= column);
        return i >= 0 && i < _inRow && (int)(p.Y / _letter.Height) * _inRow + i is var n && n < _bytes.Length ? n : -1;
    }

    // ------------------------------------------------------------ how it looks

    private FormattedText Write(string text) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new((FontFamily)Looks.Of(this, "CodeFont")!, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        (double)Looks.Of(this, "CodeText.Size")!, Looks.Of(this, "Text") as Brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override Size MeasureOverride(Size room)
    {
        if (_letter == default)
        {
            var ten = Write("0000000000");
            _letter = new(ten.WidthIncludingTrailingWhitespace / 10, Math.Ceiling(ten.Height));
        }
        // When there is little room, half of them stand in a row, and then without the letters.
        double Wide() => (_hasLetters ? Letters + _inRow : Letters - 2) * _letter.Width;
        (_inRow, _hasLetters) = (16, true);
        if (room.Width < Wide()) _inRow = 8;
        if (room.Width < Wide()) _hasLetters = false;
        InvalidateVisual();
        return new(Wide(), Rows * _letter.Height);
    }

    protected override void OnRender(DrawingContext d)
    {
        // The mouse finds it between the letters too.
        d.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        if (_letter == default) return;
        Brush? Ink(string name) => Looks.Of(this, name) as Brush;
        var (start, end) = (Marked.Start, Marked.Start + Marked.Length);
        for (var row = 0; row < Rows; row++)
        {
            var (text, top) = (Write(Row(row)), row * _letter.Height);
            text.SetForegroundBrush(Ink("Dim"), 0, Before);
            if (_hasLetters) text.SetForegroundBrush(Ink("TextSoft"), Letters, text.Text.Length - Letters);
            var (from, to) = (Math.Max(start - row * _inRow, 0), Math.Min(end - row * _inRow, _inRow));
            void Mark(int column, int count)
            {
                d.DrawRectangle(Ink("Mark"), null, new(column * _letter.Width, top, count * _letter.Width, _letter.Height));
                text.SetForegroundBrush(Ink("OnMark"), column, count);
            }
            if (from < to)
            {
                Mark(ColumnOf(from), ColumnOf(to - 1) + 2 - ColumnOf(from));
                if (_hasLetters) Mark(Letters + from, to - from);
            }
            d.DrawText(text, new(0, top));
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    // ------------------------------------------------------------ what the user does

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (At(e.GetPosition(this)) is >= 0 and var n) Chosen?.Invoke(n);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // From the field that is marked to the one beside it, or a row up or down.
        int? to = e.Key switch
        {
            Key.Left => Marked.Start - 1,
            Key.Right => Marked.Start + Marked.Length,
            Key.Up => Marked.Start - _inRow,
            Key.Down => Marked.Start + _inRow,
            Key.Home => 0,
            Key.End => _bytes.Length - 1,
            _ => null,
        };
        if (to is not { } n) return;
        // At the end of it the keys stay here.
        e.Handled = true;
        if (n >= 0 && n < _bytes.Length) Chosen?.Invoke(n);
    }
}
