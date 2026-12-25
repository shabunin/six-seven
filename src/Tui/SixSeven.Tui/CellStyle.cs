using System.Buffers;

namespace SixSeven.Tui;

public enum CellColorKind : byte
{
    /// <summary>The colour that the terminal uses when it is told none.</summary>
    Default,

    /// <summary>One of the 16 colours that the user's scheme defines.</summary>
    Basic,

    /// <summary>One of the palette of 256.</summary>
    Ansi256,

    Rgb,
}

/// <summary>A colour of a cell, in four bytes.</summary>
public readonly record struct CellColor
{
    private readonly uint _value; // the kind, then r, g, b; the index of a palette is in r

    private CellColor(CellColorKind kind, byte r, byte g, byte b) => _value = (uint)kind << 24 | (uint)r << 16 | (uint)g << 8 | b;

    public static CellColor Default => default;

    public static CellColor Ansi256(byte index) => new(CellColorKind.Ansi256, index, 0, 0);

    public static CellColor Rgb(byte r, byte g, byte b) => new(CellColorKind.Rgb, r, g, b);

    /// <summary>
    /// A colour by its SGR code: 30..37, 90..97, or 40..47, 100..107. Which of the two does not
    /// matter: 31 and 41 are the same red, for text and for what is behind it.
    /// </summary>
    public static CellColor Basic(int sgr) => sgr switch
    {
        >= 30 and <= 37 => new(CellColorKind.Basic, (byte)(sgr - 30), 0, 0),
        >= 40 and <= 47 => new(CellColorKind.Basic, (byte)(sgr - 40), 0, 0),
        >= 90 and <= 97 => new(CellColorKind.Basic, (byte)(sgr - 90 + 8), 0, 0),
        >= 100 and <= 107 => new(CellColorKind.Basic, (byte)(sgr - 100 + 8), 0, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(sgr), sgr, "not an SGR code of a colour"),
    };

    public CellColorKind Kind => (CellColorKind)(_value >> 24);

    public bool IsDefault => _value == 0;

    /// <summary>The index in the palette of 16 or of 256.</summary>
    public byte Index => R;

    public byte R => (byte)(_value >> 16);
    public byte G => (byte)(_value >> 8);
    public byte B => (byte)_value;
}

[Flags]
public enum CellAttributes : uint
{
    None = 0,
    Bold = 1,
    Dim = 2,
    Italic = 4,
    Underlined = 8,
    Reverse = 16,

    /// <summary>The underline is wavy. It is drawn straight where <see cref="Ansi.Undercurl"/> is off.</summary>
    Wavy = 32,
}

/// <summary>How a cell is drawn.</summary>
public record struct CellStyle
{
    public CellStyle(CellColor fg, CellColor bg = default, CellAttributes attributes = default)
    {
        Fg = fg;
        Bg = bg;
        Attributes = attributes;
    }

    public CellColor Fg { get; set; }
    public CellColor Bg { get; set; }

    /// <summary>The colour of the underline, where it is not that of the text.</summary>
    public CellColor Underline { get; set; }

    public CellAttributes Attributes { get; set; }

    public bool Bold { readonly get => Has(CellAttributes.Bold); set => Set(CellAttributes.Bold, value); }
    public bool Dim { readonly get => Has(CellAttributes.Dim); set => Set(CellAttributes.Dim, value); }
    public bool Italic { readonly get => Has(CellAttributes.Italic); set => Set(CellAttributes.Italic, value); }
    public bool Reverse { readonly get => Has(CellAttributes.Reverse); set => Set(CellAttributes.Reverse, value); }

    public bool Underlined
    {
        readonly get => Has(CellAttributes.Underlined);
        set => Set(value ? CellAttributes.Underlined : CellAttributes.Underlined | CellAttributes.Wavy, value);
    }

    /// <summary>A wavy underline: setting it underlines the text too.</summary>
    public bool Wavy
    {
        readonly get => Has(CellAttributes.Wavy);
        set => Set(value ? CellAttributes.Underlined | CellAttributes.Wavy : CellAttributes.Wavy, value);
    }

    private readonly bool Has(CellAttributes a) => (Attributes & a) != 0;

    private void Set(CellAttributes a, bool on) => Attributes = on ? Attributes | a : Attributes & ~a;

    /// <summary>The style that the SGR sequences in a text add up to. The rest of the text is passed over.</summary>
    public static CellStyle Parse(ReadOnlySpan<char> ansi)
    {
        var style = default(CellStyle);
        for (int i = 0; i < ansi.Length; i++)
        {
            if (!Ansi.IsEscape(ansi, i))
                continue;
            int end = Ansi.SkipEscape(ansi, i);
            if (ansi[end - 1] == 'm')
                style.Apply(ansi[(i + 2)..(end - 1)]);
            i = end - 1;
        }
        return style;
    }

    /// <summary>The sequence that sets this style on a terminal whose style is the default; "" for the default.</summary>
    public readonly string ToAnsi()
    {
        var w = new SgrWriter(stackalloc char[SgrWriter.MaxLength]);
        w.Style(this);
        return w.Length == 0 ? "" : $"\e[{w.Params}m";
    }

    /// <summary>Takes the parameters of one SGR sequence: what is between ESC [ and m.</summary>
    internal void Apply(ReadOnlySpan<char> p)
    {
        if (p.IsEmpty)
        {
            this = default;
            return;
        }
        if (p[0] is '<' or '=' or '>' or '?')
            return; // a private sequence that also ends in m
        while (!p.IsEmpty)
        {
            var token = Next(ref p);
            if (token.Contains(':'))
            {
                ApplyParts(token);
                continue;
            }
            if (!TryNumber(token, out int n))
                continue;
            switch (n)
            {
                case 0: this = default; break;
                case 1: Bold = true; break;
                case 2: Dim = true; break;
                case 3: Italic = true; break;
                case 4: Wavy = false; Underlined = true; break;
                case 7: Reverse = true; break;
                case 22: Bold = Dim = false; break;
                case 23: Italic = false; break;
                case 24: Underlined = false; break;
                case 27: Reverse = false; break;
                case (>= 30 and <= 37) or (>= 90 and <= 97): Fg = CellColor.Basic(n); break;
                case (>= 40 and <= 47) or (>= 100 and <= 107): Bg = CellColor.Basic(n); break;
                case 39: Fg = default; break;
                case 49: Bg = default; break;
                case 59: Underline = default; break;
                case 38 or 48 or 58:
                    if (ReadColor(ref p) is { } color)
                        SetColor(n, color);
                    break;
            }
        }
    }

    private void SetColor(int sgr, CellColor color)
    {
        switch (sgr)
        {
            case 38: Fg = color; break;
            case 48: Bg = color; break;
            default: Underline = color; break;
        }
    }

    // A parameter with parts of its own: 4:3 is a wavy underline, 58:2::255:0:0 its colour.
    private void ApplyParts(ReadOnlySpan<char> token)
    {
        Span<int> parts = stackalloc int[8];
        int count = 0;
        foreach (var range in token.Split(':'))
        {
            if (count == parts.Length)
                return;
            parts[count++] = TryNumber(token[range], out int n) ? n : -1; // a part may be left empty
        }
        parts = parts[..count];
        switch (parts[0])
        {
            case 4 when parts[1] == 0: Underlined = false; break;
            case 4 when parts[1] == 3: Wavy = true; break;
            case 4: Wavy = false; Underlined = true; break;
            case 38 or 48 or 58:
                if (parts is [_, 5, >= 0 and <= 255])
                    SetColor(parts[0], CellColor.Ansi256((byte)parts[2]));
                else if (parts is [_, 2, _, _, ..] && parts.Length >= 5 && parts[^3] >= 0 && parts[^2] >= 0 && parts[^1] >= 0)
                    SetColor(parts[0], CellColor.Rgb(ToByte(parts[^3]), ToByte(parts[^2]), ToByte(parts[^1])));
                break;
        }
    }

    private static CellColor? ReadColor(ref ReadOnlySpan<char> p)
    {
        if (!TryNumber(Next(ref p), out int kind))
            return null;
        switch (kind)
        {
            case 5:
                return TryNumber(Next(ref p), out int index) && index <= 255 ? CellColor.Ansi256((byte)index) : null;
            case 2:
                bool ok = TryNumber(Next(ref p), out int r) & TryNumber(Next(ref p), out int g) & TryNumber(Next(ref p), out int b);
                return ok ? CellColor.Rgb(ToByte(r), ToByte(g), ToByte(b)) : null;
            default:
                return null;
        }
    }

    private static ReadOnlySpan<char> Next(ref ReadOnlySpan<char> p)
    {
        int i = p.IndexOf(';');
        var token = i < 0 ? p : p[..i];
        p = i < 0 ? default : p[(i + 1)..];
        return token;
    }

    private static bool TryNumber(ReadOnlySpan<char> s, out int value)
    {
        value = 0;
        foreach (char c in s)
        {
            if (!char.IsAsciiDigit(c))
                return false;
            value = Math.Min(value * 10 + (c - '0'), 1_000_000);
        }
        return !s.IsEmpty;
    }

    private static byte ToByte(int v) => (byte)Math.Clamp(v, 0, 255);

    /// <summary>Writes what turns the style of the terminal from one into another, the shorter of two ways: the changes alone, or all anew.</summary>
    internal static void WriteTransition(ArrayBufferWriter<char> o, in CellStyle from, in CellStyle to)
    {
        if (from == to)
            return;
        var anew = new SgrWriter(stackalloc char[SgrWriter.MaxLength]);
        anew.Number(0);
        anew.Style(to);
        var changes = new SgrWriter(stackalloc char[SgrWriter.MaxLength]);
        changes.Change(from, to);
        if (changes.Length == 0)
            return; // they differ in what this terminal does not draw
        o.Write("\e[");
        o.Write(changes.Length < anew.Length ? changes.Params : anew.Params);
        o.Write("m");
    }
}

/// <summary>Puts together the parameters of an SGR sequence.</summary>
internal ref struct SgrWriter(Span<char> buffer)
{
    /// <summary>More than the longest style takes: a reset, every attribute ended and set, and three colours of 24 bits.</summary>
    public const int MaxLength = 128;

    private readonly Span<char> _buffer = buffer;

    public int Length { get; private set; }

    public readonly ReadOnlySpan<char> Params => _buffer[..Length];

    private void Raw(ReadOnlySpan<char> s)
    {
        s.CopyTo(_buffer[Length..]);
        Length += s.Length;
    }

    private void Digits(int n)
    {
        n.TryFormat(_buffer[Length..], out int written);
        Length += written;
    }

    private void Separate()
    {
        if (Length > 0)
            Raw(";");
    }

    public void Number(int n)
    {
        Separate();
        Digits(n);
    }

    public void Style(in CellStyle s)
    {
        if (s.Bold)
            Number(1);
        if (s.Dim)
            Number(2);
        if (s.Italic)
            Number(3);
        if (s.Underlined)
            UnderlineShape(s);
        if (s.Reverse)
            Number(7);
        if (!s.Fg.IsDefault)
            Color(s.Fg, 30);
        if (!s.Bg.IsDefault)
            Color(s.Bg, 40);
        if (s.Underlined && !s.Underline.IsDefault)
            UnderlineColor(s.Underline);
    }

    public void Change(in CellStyle from, in CellStyle to)
    {
        var f = from;
        if (f.Bold && !to.Bold || f.Dim && !to.Dim)
        {
            Number(22);
            f.Bold = f.Dim = false;
        }
        if (to.Bold && !f.Bold)
            Number(1);
        if (to.Dim && !f.Dim)
            Number(2);
        if (f.Italic != to.Italic)
            Number(to.Italic ? 3 : 23);
        if (f.Underlined && !to.Underlined)
            Number(24);
        else if (to.Underlined && (!f.Underlined || Ansi.Undercurl && f.Wavy != to.Wavy))
            UnderlineShape(to);
        if (f.Reverse != to.Reverse)
            Number(to.Reverse ? 7 : 27);
        if (f.Fg != to.Fg)
            ColorOrNone(to.Fg, 30);
        if (f.Bg != to.Bg)
            ColorOrNone(to.Bg, 40);
        if (Ansi.Undercurl && f.Underline != to.Underline)
        {
            if (to.Underline.IsDefault)
                Number(59);
            else
                UnderlineColor(to.Underline);
        }
    }

    private void UnderlineShape(in CellStyle s)
    {
        Number(4);
        if (s.Wavy && Ansi.Undercurl)
            Raw(":3");
    }

    private void ColorOrNone(CellColor c, int first)
    {
        if (c.IsDefault)
            Number(first + 9);
        else
            Color(c, first);
    }

    // first is 30 for text and 40 for what is behind it.
    private void Color(CellColor c, int first)
    {
        switch (c.Kind)
        {
            case CellColorKind.Basic:
                Number(c.Index < 8 ? first + c.Index : first + 60 + c.Index - 8);
                break;
            case CellColorKind.Ansi256:
                Number(first + 8);
                Number(5);
                Number(c.Index);
                break;
            case CellColorKind.Rgb:
                Number(first + 8);
                Number(2);
                Number(c.R);
                Number(c.G);
                Number(c.B);
                break;
        }
    }

    private void UnderlineColor(CellColor c)
    {
        if (!Ansi.Undercurl)
            return;
        // With colons, so that a terminal that does not know it drops the whole of it.
        Separate();
        if (c.Kind == CellColorKind.Rgb)
        {
            Raw("58:2::");
            Digits(c.R);
            Raw(":");
            Digits(c.G);
            Raw(":");
            Digits(c.B);
        }
        else
        {
            Raw("58:5:");
            Digits(c.Index);
        }
    }
}
