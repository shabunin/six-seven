using System.Globalization;
using System.Text;

namespace SixSeven.Tui;

/// <summary>Measures and cuts text with ANSI escape sequences in it, by the cells it takes in a terminal.</summary>
public static class Ansi
{
    public const string Reset = "\e[0m";

    /// <summary>
    /// The terminal draws a wavy underline, and one of a colour of its own. Where it does not, a
    /// wavy underline is written as a straight one, in the colour of the text.
    /// </summary>
    public static bool Undercurl { get; set; }

    /// <summary>
    /// The terminal draws colours of 24 bits. The themes that are named after a palette then have
    /// its colours as they are, not the nearest of the 256. Nothing converts a
    /// <see cref="CellColor.Rgb"/> where this is off: ask before using one.
    /// </summary>
    public static bool TrueColor { get; set; }

    /// <summary>Sets <see cref="Undercurl"/> and <see cref="TrueColor"/> from the environment. <see cref="Terminal.Start"/> does it.</summary>
    public static void DetectCapabilities()
    {
        Undercurl = DrawsUndercurl(Environment.GetEnvironmentVariable);
        TrueColor = DrawsTrueColor(Environment.GetEnvironmentVariable);
    }

    private static readonly string[] UndercurlPrograms = ["WezTerm", "ghostty", "iTerm.app", "kitty", "contour", "rio"];
    private static readonly string[] UndercurlTerms = ["xterm-kitty", "foot", "alacritty", "wezterm", "xterm-ghostty", "contour", "rio"];

    /// <summary>
    /// Whether the terminal that the environment describes is known to draw a wavy underline. One
    /// that is not known is not asked to: what it would make of it cannot be told.
    /// </summary>
    public static bool DrawsUndercurl(Func<string, string?> getenv)
    {
        string term = getenv("TERM") ?? "";
        bool IsSet(string name) => !string.IsNullOrEmpty(getenv(name));
        bool AtLeast(string name, int version) =>
            int.TryParse(getenv(name), NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v >= version;

        return IsSet("TMUX") || term.StartsWith("tmux", StringComparison.Ordinal) // tmux knows it, and writes a straight one to a terminal that does not
            || AtLeast("VTE_VERSION", 5200) // GNOME Terminal, Ptyxis, Tilix and the others on VTE
            || AtLeast("KONSOLE_VERSION", 220400)
            || IsSet("KITTY_WINDOW_ID") || IsSet("WEZTERM_EXECUTABLE") || IsSet("GHOSTTY_RESOURCES_DIR")
            || IsSet("ALACRITTY_WINDOW_ID") || IsSet("WT_SESSION")
            || UndercurlPrograms.Contains(getenv("TERM_PROGRAM"))
            || UndercurlTerms.Any(known => term.StartsWith(known, StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether the environment says that the terminal draws colours of 24 bits. Under tmux it may
    /// say so of the terminal outside: tmux then takes the nearest colour it has.
    /// </summary>
    public static bool DrawsTrueColor(Func<string, string?> getenv) =>
        getenv("COLORTERM")?.ToLowerInvariant() is "truecolor" or "24bit"
        || !string.IsNullOrEmpty(getenv("WT_SESSION")); // Windows Terminal does, and does not set COLORTERM

    /// <summary>Whether an escape sequence, ESC and [, begins at <paramref name="i"/>.</summary>
    internal static bool IsEscape(ReadOnlySpan<char> s, int i) => s[i] == '\e' && i + 1 < s.Length && s[i + 1] == '[';

    /// <summary>The index after the escape sequence that begins at <paramref name="i"/>: after its letter, or the end of the text.</summary>
    internal static int SkipEscape(ReadOnlySpan<char> s, int i)
    {
        for (i += 2; i < s.Length; i++)
        {
            if (char.IsAsciiLetter(s[i]))
                return i + 1;
        }
        return i;
    }

    /// <summary>Reads the character at <paramref name="i"/> and the cells that it takes; returns how many UTF-16 units it is.</summary>
    internal static int Read(ReadOnlySpan<char> s, int i, out Rune rune, out int width)
    {
        char c = s[i];
        if (c < 0x80)
        {
            rune = new Rune(c);
            width = c is >= ' ' and not '\x7f' ? 1 : 0;
            return 1;
        }
        Rune.DecodeFromUtf16(s[i..], out rune, out int units); // half of a pair alone is U+FFFD
        width = RuneWidth(rune);
        return units;
    }

    /// <summary>The text without its escape sequences.</summary>
    public static string Strip(string s)
    {
        if (!s.Contains('\e'))
            return s;
        var b = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length;)
        {
            if (IsEscape(s, i))
                i = SkipEscape(s, i);
            else
                b.Append(s[i++]);
        }
        return b.ToString();
    }

    /// <summary>
    /// The cells that a character takes: 0 for what has no place of its own, such as a combining
    /// mark or a control character, 2 for East Asian wide characters and emoji, or else 1.
    /// </summary>
    public static int RuneWidth(Rune rune)
    {
        int r = rune.Value;
        if (r < 0x20 || r is >= 0x7f and < 0xa0)
            return 0;
        if (r < 0x300 || r is >= 0x2500 and < 0x25a0) // the second are the lines and blocks that frames are made of
            return 1;
        if (r is 0x200d or 0xfe0e or 0xfe0f)
            return 0;
        // Format characters say something about the text and take no place: a byte order mark at
        // the head of a file, a zero-width space, a mark of direction.
        if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
            return 0;
        return r switch
        {
            >= 0x1100 and <= 0x115f
                or 0x231a or 0x231b
                or (>= 0x23e9 and <= 0x23ec)
                or 0x23f0 or 0x23f3
                or 0x25fd or 0x25fe
                or 0x2614 or 0x2615
                or (>= 0x2648 and <= 0x2653)
                or 0x267f or 0x2693 or 0x26a1
                or 0x26aa or 0x26ab
                or 0x26bd or 0x26be
                or 0x26c4 or 0x26c5
                or 0x26ce or 0x26d4 or 0x26ea
                or 0x26f2 or 0x26f3 or 0x26f5 or 0x26fa or 0x26fd
                or 0x2705 or 0x270a or 0x270b or 0x2728
                or 0x274c or 0x274e
                or (>= 0x2753 and <= 0x2755)
                or 0x2757
                or (>= 0x2795 and <= 0x2797)
                or 0x27b0 or 0x27bf
                or 0x2b1b or 0x2b1c or 0x2b50 or 0x2b55
                or (>= 0x2e80 and <= 0xa4cf and not 0x303f)
                or (>= 0xac00 and <= 0xd7a3)
                or (>= 0xf900 and <= 0xfaff)
                or (>= 0xfe10 and <= 0xfe19)
                or (>= 0xfe30 and <= 0xfe6f)
                or (>= 0xff00 and <= 0xff60)
                or (>= 0xffe0 and <= 0xffe6)
                or (>= 0x1f300 and <= 0x1faff)
                or (>= 0x20000 and <= 0x3fffd) => 2,
            _ => 1,
        };
    }

    /// <summary>The cells that a text takes, its escape sequences not counted.</summary>
    public static int VisibleWidth(ReadOnlySpan<char> s)
    {
        int width = 0;
        for (int i = 0; i < s.Length;)
        {
            if (IsEscape(s, i))
            {
                i = SkipEscape(s, i);
                continue;
            }
            i += Read(s, i, out _, out int w);
            width += w;
        }
        return width;
    }

    private static string Truncate(string s, int maxCols, out int width)
    {
        width = 0;
        if (maxCols <= 0)
            return "";
        for (int i = 0; i < s.Length;)
        {
            if (IsEscape(s, i))
            {
                i = SkipEscape(s, i);
                continue;
            }
            int units = Read(s, i, out _, out int w);
            if (width + w > maxCols)
                return string.Concat(s.AsSpan(0, i), Reset);
            width += w;
            i += units;
        }
        return s;
    }

    /// <summary>At most <paramref name="maxCols"/> cells of a text. One that is cut ends with a reset.</summary>
    public static string Truncate(string s, int maxCols) => Truncate(s, maxCols, out _);

    /// <summary>Cuts a text or adds spaces to it, to exactly <paramref name="width"/> cells.</summary>
    public static string Fit(string s, int width)
    {
        if (width <= 0)
            return "";
        string t = Truncate(s, width, out int visible);
        return visible >= width ? t : t + new string(' ', width - visible);
    }

    /// <summary>At most <paramref name="width"/> cells of a plain text, the last one "…" where it was longer.</summary>
    public static string Ellipsis(string s, int width)
    {
        if (VisibleWidth(s) <= width)
            return s;
        int visible = 0, i = 0;
        while (i < s.Length)
        {
            int units = Read(s, i, out _, out int w);
            if (visible + w > width - 1)
                break;
            visible += w;
            i += units;
        }
        return width <= 0 ? "" : string.Concat(s.AsSpan(0, i), "…");
    }

    /// <summary>
    /// The part of a text from column <paramref name="skipCols"/> on, at most
    /// <paramref name="maxCols"/> cells, in the colours that it has there.
    /// </summary>
    public static string Slice(string s, int skipCols, int maxCols)
    {
        if (skipCols <= 0)
            return Truncate(s, maxCols);
        if (maxCols <= 0)
            return "";
        var b = new StringBuilder(s.Length);
        int seen = 0, taken = 0;
        for (int i = 0; i < s.Length;)
        {
            if (IsEscape(s, i))
            {
                int end = SkipEscape(s, i);
                b.Append(s, i, end - i);
                i = end;
                continue;
            }
            int units = Read(s, i, out _, out int w);
            if (seen + w <= skipCols)
            {
                seen += w;
                i += units;
                continue;
            }
            // A wide character across the left edge leaves the half that is inside blank.
            int visible = seen < skipCols ? seen + w - skipCols : w;
            if (taken + visible > maxCols)
                break;
            if (visible < w)
                b.Append(' ', visible);
            else
                b.Append(s, i, units);
            seen += w;
            taken += visible;
            i += units;
        }
        return b.Append(Reset).ToString();
    }

    /// <summary>
    /// Breaks a plain text into lines of at most <paramref name="maxCols"/> cells, between words
    /// where it can. Lines that are empty are left out.
    /// </summary>
    public static List<string> Wrap(string s, int maxCols)
    {
        maxCols = Math.Max(1, maxCols);
        var lines = new List<string>();
        var line = new StringBuilder();
        int width = 0;

        void Flush()
        {
            if (line.Length > 0)
                lines.Add(line.ToString());
            line.Clear();
            width = 0;
        }

        foreach (string paragraph in s.Split('\n'))
        {
            foreach (string word in paragraph.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                int w = VisibleWidth(word);
                if (w <= maxCols)
                {
                    if (width > 0 && width + 1 + w > maxCols)
                        Flush();
                    if (width > 0)
                    {
                        line.Append(' ');
                        width++;
                    }
                    line.Append(word);
                    width += w;
                    continue;
                }
                Flush();
                foreach (Rune r in word.EnumerateRunes())
                {
                    int rw = RuneWidth(r);
                    if (width > 0 && width + rw > maxCols)
                        Flush();
                    line.Append(r.ToString());
                    width += rw;
                }
            }
            Flush();
        }
        return lines;
    }
}
