using System.Buffers;
using System.Text;

namespace SixSeven.Tui;

/// <summary>
/// Turns the bytes that a terminal sends into events. It knows nothing of time: whoever reads the
/// terminal calls <see cref="Flush"/> when nothing has come for a while and <see cref="Waiting"/>
/// is true, for then an Esc was a key, and not the beginning of a sequence.
/// </summary>
/// <remarks>Alt with a key comes as Esc and the key do. They are one key with <see cref="KeyMods.Alt"/> when there is no pause between them.</remarks>
public sealed class InputDecoder
{
    private readonly InputTokenizer _tokens = new();

    /// <summary>A sequence, or a paste, has begun and not ended.</summary>
    public bool Waiting => _tokens.Waiting;

    /// <summary>A paste has begun and not ended. It may take longer to come than a sequence.</summary>
    public bool Pasting => _tokens.Pasting;

    /// <summary>Takes bytes, and returns the events that are complete with them.</summary>
    public List<InputEvent> Feed(ReadOnlySpan<byte> bytes)
    {
        var events = new List<InputEvent>();
        _tokens.Feed(bytes, (token, isPaste) => Add(events, token, isPaste));
        return events;
    }

    /// <summary>Ends what was waited for: returns Esc if that was all that came, and a paste as far as it did.</summary>
    public List<InputEvent> Flush()
    {
        var events = new List<InputEvent>();
        _tokens.Flush((token, isPaste) => Add(events, token, isPaste));
        return events;
    }

    private static void Add(List<InputEvent> events, ReadOnlySpan<byte> token, bool isPaste)
    {
        if (isPaste)
            events.Add(new PasteEvent(Encoding.UTF8.GetString(token).Replace("\r\n", "\n").Replace('\r', '\n')));
        else if (Decode(token) is { } ev)
            events.Add(ev);
    }

    // A sequence that is not known is no event.
    private static InputEvent? Decode(ReadOnlySpan<byte> token)
    {
        if (token[0] != 0x1b)
            return Typed(token, KeyMods.None);
        if (token.Length == 1)
            return new KeyEvent(Key.Escape);
        if (token.Length == 2)
            return Typed(token[1..], KeyMods.Alt);
        return token[1] switch
        {
            (byte)'[' => Sequence(token[2..]),
            (byte)'O' => Application(token[2]),
            _ => Typed(token[1..], KeyMods.Alt),
        };
    }

    private static KeyEvent? Typed(ReadOnlySpan<byte> utf8, KeyMods mods) =>
        Rune.DecodeFromUtf8(utf8, out var rune, out int length) == OperationStatus.Done && length == utf8.Length
            ? Typed(rune, mods)
            : null;

    private static KeyEvent? Typed(Rune rune, KeyMods mods)
    {
        int c = rune.Value;
        return c switch
        {
            '\r' or '\n' => new KeyEvent(Key.Enter, "", mods),
            '\t' => new KeyEvent(Key.Tab, "", mods),
            0x1b => new KeyEvent(Key.Escape, "", mods),
            0x7f or 0x08 => new KeyEvent(Key.Backspace, "", mods),
            0 => new KeyEvent(Key.Char, " ", mods | KeyMods.Ctrl),
            < 0x1b => new KeyEvent(Key.Char, ((char)(c + 'a' - 1)).ToString(), mods | KeyMods.Ctrl),
            < 0x20 => new KeyEvent(Key.Char, ((char)(c + '@')).ToString(), mods | KeyMods.Ctrl), // \ ] ^ _
            >= 0x80 and < 0xa0 => null,
            _ => new KeyEvent(Key.Char, rune.ToString(), mods),
        };
    }

    // What follows ESC [: the arguments and a letter.
    private static InputEvent? Sequence(ReadOnlySpan<byte> s)
    {
        byte final = s[^1];
        var body = s[..^1];
        if (body is [(byte)'[']) // F1..F5 of the Linux console
            return final is >= (byte)'A' and <= (byte)'E' ? new KeyEvent(Key.F1 + (final - 'A')) : null;
        if (body is [(byte)'<', ..])
            return final is (byte)'M' or (byte)'m' ? Mouse(body[1..], final == 'M') : null;

        Span<int> args = stackalloc int[3];
        int count = Numbers(body, args);
        if (count < 0)
            return null;
        var mods = Mods(args[1]);
        switch (final)
        {
            case (byte)'~' when args[0] == 27 && count == 3: // a key with modifiers, as xterm may be told to send it
                return Rune.TryCreate(args[2], out var modified) ? Typed(modified, mods) : null;
            case (byte)'~':
                return args[0] switch
                {
                    1 or 7 => new KeyEvent(Key.Home, "", mods),
                    2 => new KeyEvent(Key.Insert, "", mods),
                    3 => new KeyEvent(Key.Delete, "", mods),
                    4 or 8 => new KeyEvent(Key.End, "", mods),
                    5 => new KeyEvent(Key.PageUp, "", mods),
                    6 => new KeyEvent(Key.PageDown, "", mods),
                    >= 11 and <= 15 => new KeyEvent(Key.F1 + (args[0] - 11), "", mods),
                    >= 17 and <= 21 => new KeyEvent(Key.F6 + (args[0] - 17), "", mods),
                    23 or 24 => new KeyEvent(Key.F11 + (args[0] - 23), "", mods),
                    _ => null,
                };
            case (byte)'u':
                if (!Rune.TryCreate(args[0], out var rune))
                    return null;
                return rune.Value == '\t' && mods.HasFlag(KeyMods.Shift)
                    ? new KeyEvent(Key.BackTab, "", mods & ~KeyMods.Shift)
                    : Typed(rune, mods);
            case (byte)'Z':
                return new KeyEvent(Key.BackTab, "", mods & ~KeyMods.Shift);
            default:
                return Letter(final) is { } key ? new KeyEvent(key, "", mods) : null;
        }
    }

    // What follows ESC O: a key while the terminal is in its application mode, which .NET's own
    // Console may have set.
    private static KeyEvent? Application(byte c)
    {
        if (Letter(c) is { } key)
            return new KeyEvent(key);
        return c switch
        {
            (byte)'M' => new KeyEvent(Key.Enter),
            (byte)'X' => new KeyEvent(Key.Char, "="),
            >= (byte)'j' and <= (byte)'y' => new KeyEvent(Key.Char, ((char)(c - 'j' + '*')).ToString()), // the keypad: *+,-./0..9
            _ => null,
        };
    }

    private static Key? Letter(byte c) => c switch
    {
        (byte)'A' => Key.Up,
        (byte)'B' => Key.Down,
        (byte)'C' => Key.Right,
        (byte)'D' => Key.Left,
        (byte)'H' => Key.Home,
        (byte)'F' => Key.End,
        >= (byte)'P' and <= (byte)'S' => Key.F1 + (c - 'P'),
        _ => null,
    };

    // The second argument of a key is one more than the sum of 1 for Shift, 2 Alt, 4 Ctrl, 8 Meta.
    private static KeyMods Mods(int argument)
    {
        int bits = Math.Max(0, argument - 1);
        var mods = KeyMods.None;
        if ((bits & 1) != 0)
            mods |= KeyMods.Shift;
        if ((bits & (2 | 8)) != 0)
            mods |= KeyMods.Alt;
        if ((bits & 4) != 0)
            mods |= KeyMods.Ctrl;
        return mods;
    }

    private static MouseEvent? Mouse(ReadOnlySpan<byte> body, bool pressed)
    {
        Span<int> args = stackalloc int[3];
        if (Numbers(body, args) != 3)
            return null;
        int code = args[0], x = args[1] - 1, y = args[2] - 1;
        var mods = KeyMods.None;
        if ((code & 4) != 0)
            mods |= KeyMods.Shift;
        if ((code & 8) != 0)
            mods |= KeyMods.Alt;
        if ((code & 16) != 0)
            mods |= KeyMods.Ctrl;

        if ((code & 64) != 0)
        {
            if ((code & 2) != 0)
                mods |= KeyMods.Shift; // to the left and to the right
            return new MouseEvent(MouseKind.Wheel, x, y, MouseButton.None, mods, (code & 1) == 0 ? 1 : -1);
        }
        var button = (code & (128 | 3)) switch
        {
            0 => MouseButton.Left,
            1 => MouseButton.Middle,
            2 => MouseButton.Right,
            128 => MouseButton.Back,
            129 => MouseButton.Forward,
            _ => MouseButton.None,
        };
        if ((code & 32) != 0)
            return new MouseEvent(button == MouseButton.None ? MouseKind.Move : MouseKind.Drag, x, y, button, mods);
        return new MouseEvent(pressed ? MouseKind.Down : MouseKind.Up, x, y, button, mods);
    }

    /// <summary>Reads numbers between semicolons, as many as there is room for. One that is left out is 0. Returns how many there are, or -1 if it is something else.</summary>
    private static int Numbers(ReadOnlySpan<byte> s, Span<int> numbers)
    {
        numbers.Clear();
        if (s.IsEmpty)
            return 0;
        int count = 1;
        bool skip = false; // what follows a colon is more about the same number
        foreach (byte b in s)
        {
            if (b == ';')
            {
                count++;
                skip = false;
            }
            else if (b == ':')
            {
                skip = true;
            }
            else if (b is >= (byte)'0' and <= (byte)'9')
            {
                if (!skip && count <= numbers.Length)
                    numbers[count - 1] = Math.Min(numbers[count - 1] * 10 + (b - '0'), 10_000_000);
            }
            else
            {
                return -1;
            }
        }
        return count;
    }
}
