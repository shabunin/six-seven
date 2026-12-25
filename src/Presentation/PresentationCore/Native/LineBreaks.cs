#nullable enable
using System;
using System.Globalization;

namespace Portable.Text;

/// <summary>
/// Where a line may end. Two neighbours decide that, each by its kind; the table was read off from what WPF does with
/// every pair of signs (tools/WpfProbe, "pairs").
/// </summary>
internal static class LineBreaks
{
    private enum Kind : byte
    {
        Letter, Number, Space, Glue, Tab, Hyphen, Slash, Quote, Infix, Exclamation, Open, Close, Postfix, Prefix, After, Before, SoftHyphen, Mark, EmDash, Inseparable, NonStarter,
        ZeroWidthSpace, Joiner, Around, NarrowGlue, WordJoiner, NoBreak, Thai, ThaiMark, WideSpace, Ideograph, Hangul, Jamo,
    }

    // What stands before has the row, what follows the column. "_" a line may begin between them, "%" only after a space
    // between them, "^" not even then, "*" only without a space.
    private const string Pairs =
        "%%^^_%^%^^_^__%_%^_%%^^^%^^%^^___" + // Letter
        "%%^^_%^%^^_^%_%_%^_%%^^^%^^%^^___" + // Number
        "__^^__^_^^_^_____^___^^^^_^_^^___" + // Space
        "^^^^_^^^^^^^^^^^^^^^^^^^^^^^^^^^^" + // Glue
        "%%^^_%^%^^%^%%%%%^%%%^^^^%^%^^%%%" + // Tab
        "_%^^_%^%^^_^__%_%^__%^^^%^^_^^___" + // Hyphen
        "_%^^_%^%^^_^__%_%^__%^^^%^^_^^___" + // Slash
        "%%^^_%^%^^^^%%%%%^%%%^^^%^^%^^%%%" + // Quote
        "%%^^_%^%^^_^__%_%^__%^^^%^^%^^___" + // Infix
        "__^^_%^%^^_^__%_%^__%^^^%^^_^^___" + // Exclamation
        "^^^^_^^^^^^^^^^^^^^^^^^^^^^^^^^^^" + // Open
        "__^^_%^%^^_^%_%_%^__^^^^%^^_^^___" + // Close
        "__^^_%^%^^_^__%_%^__%^^^%^^_^^___" + // Postfix
        "%%^^_%^%^^%^__%_%^__%^^^%^^%^^%%%" + // Prefix
        "__^^_%^%^^_^__%_%^__%^^^%^^_^^___" + // After
        "%%^^_%^%^^%^%%%%%^%%%^^^%^^%^^%%%" + // Before
        "%%^^_%^%^^%^%%%%%^%%%^^^^%^%^^%%%" + // SoftHyphen
        "%%^^_%^%^^_^__%_%^_%%^^^%^^%^^___" + // Mark
        "__^^_%^%^^_^__%_%^^_%^^^%^^_^^___" + // EmDash
        "__^^_%^%^^_^__%_%^_%%^^^%^^_^^___" + // Inseparable
        "__^^_%^%^^_^__%_%^__%^^^%^^_^^___" + // NonStarter
        "__^^____________%^___^^^_%^_^^___" + // ZeroWidthSpace
        "%%^^_%^%^^_^__%_%^_%%^^^%^^%^^___" + // Joiner
        "__^^__^_^^_^_____*___^^^^_^_^^___" + // Around
        "%%^^_%^%^^%^%%%%%^%%%^^^%^^%^^%%%" + // NarrowGlue
        "%%^^_%^%^^%^%%%%%^%%%^^^%^^%^^%%%" + // WordJoiner
        "%%^^_%^%^^%^%%%%%^%%%^^^%^^%^^%%%" + // NoBreak
        "%%^^_%^%^^_^__%_%%_%%^^^%^^%^^___" + // Thai
        "%%^^_%^%^^_^__%_%%_%%^^^%^^%^^___" + // ThaiMark
        "__^^__^_^^_^_____*___^*^^_^_^^___" + // WideSpace
        "__^^_%^%^^_^%_%_%^_%%^^^%^^_^^___" + // Ideograph
        "__^^_%^%^^_^%_%_%%_%%^^^%^^_^^___" + // Hangul
        "__^^_%^%^^_^%_%_%%_%%^^^%^^_^^_%%"; // Jamo

    /// <summary>Stands for something that is not text.</summary>
    public const char Object = '\uFFFC';

    /// <summary>
    /// Tells before which characters a line may begin. Of the first one it says nothing, and before a space it never may:
    /// those stay at the end. What is said of a thing that is not text holds only as long as it has no wishes of its own.
    /// </summary>
    public static void Find(ReadOnlySpan<char> text, Span<bool> before)
    {
        if (text.IsEmpty) return;
        var (last, spaces) = (Of(text[0]), false);
        for (var i = 1; i < text.Length; i++)
        {
            if (char.IsLowSurrogate(text[i]) && char.IsHighSurrogate(text[i - 1])) continue;
            var k = Of(text, i);
            if (k == Kind.Space) { spaces = true; continue; }
            before[i] = May(last, spaces, k);
            (last, spaces) = (k, false);
        }
    }

    private static bool May(Kind a, bool spaces, Kind b) => Pairs[(int)a * (int)(Kind.Jamo + 1) + (int)b] switch { '_' => true, '%' => spaces, '*' => !spaces, _ => false };

    /// <summary>
    /// May a line begin with a thing that stands after this text? <paramref name="gladly"/> if the thing likes to,
    /// <paramref name="never"/> if it does not want to: only a soft hyphen does not ask.
    /// </summary>
    public static bool BeforeObject(ReadOnlySpan<char> text, bool gladly, bool never)
    {
        if (text[^1] == '\u00AD') return true;
        if (never) return false;
        var end = text.Length;
        while (end > 0 && text[end - 1] == ' ') end--;
        if (end == 0) return text.Length > 0;
        var last = Of(text[end - 1]);
        return last is not (Kind.Glue or Kind.Open) && (gladly || end < text.Length || last is Kind.Around or Kind.WideSpace);
    }

    /// <summary>May a line begin with this after a thing?</summary>
    public static bool AfterObject(ReadOnlySpan<char> text, int at, bool spaces) => Of(text, at) switch
    {
        Kind.Glue or Kind.Slash or Kind.Infix or Kind.Exclamation or Kind.Close or Kind.ZeroWidthSpace => false,
        Kind.SoftHyphen or Kind.NarrowGlue or Kind.WordJoiner or Kind.NoBreak => spaces,
        Kind.Mark or Kind.Joiner => !spaces,
        Kind.Space => false,
        _ => true,
    };

    private static Kind Of(ReadOnlySpan<char> text, int i) =>
        char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? Of(char.ConvertToUtf32(text[i], text[i + 1])) : Of(text[i]);

    private static Kind Of(int c)
    {
        switch (c)
        {
            case ' ': return Kind.Space;
            case '\t': return Kind.Tab;
            case 0xA0 or 0x2011: return Kind.Glue;
            case 0x202F or 0x2007 or 0x180E or 0x0F08 or 0x0F0C or 0x0F12: return Kind.NarrowGlue;
            case 0x200B: return Kind.ZeroWidthSpace;
            case 0x200C or 0x200D: return Kind.Joiner;
            case 0x2060 or 0x034F or >= 0x035D and <= 0x0362: return Kind.WordJoiner;
            case 0xFEFF: return Kind.NoBreak;
            case '-': return Kind.Hyphen;
            case 0xAD: return Kind.SoftHyphen;
            case 0x2002 or 0x2003 or 0x2009: return Kind.Around;
            case 0x3000: return Kind.WideSpace;
            case '|' or 0x2027 or 0x2056 or >= 0x2058 and <= 0x205B or 0x205D or 0x205E or >= 0x2CF9 and <= 0x2CFC or 0x2CFE or 0x2CFF or 0x2E0E or 0x2E0F or >= 0x2E10 and <= 0x2E15 or 0x2E17 or 0x2010 or 0x2012 or 0x2013 or 0x058A or 0x0964 or 0x0965 or 0x1361 or 0x1680 or >= 0x16EB and <= 0x16ED or 0x2000 or 0x2001 or >= 0x2004 and <= 0x2006 or 0x2008 or 0x200A or 0x205F or
                0x1802 or 0x1803 or 0x1804 or 0x1805 or 0x1808 or 0x1809 or 0x1A1E or 0x0E5A or 0x0E5B or 0x0F0B or 0x0F34 or 0x0F7F or 0x0F85 or 0x0FBE or 0x0FBF or 0x104A or 0x104B or 0x17D4 or 0x17D5 or 0x17D8 or 0x17DA: return Kind.After;
            case 0x2014: return Kind.EmDash;
            case 0xB4 or 0x02C8 or 0x02CC or >= 0x0F01 and <= 0x0F07 or 0x0F09 or 0x0F0A or 0x0FD0 or 0x0FD1 or 0x1806: return Kind.Before;
            case 0xFD3E: return Kind.Open;
            case 0xFD3F or 0xFE11 or 0xFE12: return Kind.Close;
            case '!' or '?' or 0x061B or 0x061E or 0x061F or 0x06D4 or 0xFE15 or 0xFE16 or 0x060C or 0x05C6 or 0x066A or >= 0x0F0D and <= 0x0F11 or 0x0F14 or 0x1944 or 0x1945 or 0x2762 or 0x2763 or 0xFE56 or 0xFE57 or 0xFF01 or 0xFF1F: return Kind.Exclamation;
            case ',' or '.' or ':' or ';' or 0x037E or 0x0589 or 0x060D or 0x2044 or 0xFE10 or 0xFE13 or 0xFE14: return Kind.Infix;
            case '/': return Kind.Slash;
            case '%' or 0x060B or 0xFDFC or 0xFE6A or 0xA2 or 0xB0 or >= 0x2030 and <= 0x2037 or 0x20A7 or 0x2103 or 0x2109 or 0xFF05 or 0xFFE0: return Kind.Postfix;
            case '$' or '+' or '\\' or >= 0xA3 and <= 0xA5 or 0xB1 or 0x09F2 or 0x09F3 or 0x0AF1 or 0x0BF9 or 0x0E3F or 0x17DB or >= 0x20A0 and <= 0x20B5 or 0x2116 or 0x2212 or 0x2213 or 0xFE69 or 0xFF04 or 0xFFE1 or 0xFFE5 or 0xFFE6: return Kind.Prefix;
            case '"' or '\'' or 0xAB or 0xBB or >= 0x2018 and <= 0x201F and not (0x201A or 0x201E) or 0x2039 or 0x203A or 0x23B6 or >= 0x275B and <= 0x275E or >= 0x2E00 and <= 0x2E0D or 0x2E1C or 0x2E1D: return Kind.Quote;
            case 0x2024 or 0x2025 or 0x2026 or 0xFE19: return Kind.Inseparable;
            case 0x23B4: return Kind.Open;
            case 0x3001 or 0x3002 or 0x23B5 or 0xFF0C or 0xFF0E or 0xFF61 or 0xFF64 or 0xFE50 or 0xFE52: return Kind.Close;
            // Small kana and the like hold on to what they change.
            case >= 0x31F0 and <= 0x31FF or 0xA015 or 0xFE54 or 0xFE55 or >= 0xFF67 and <= 0xFF6F or 0x203C or 0x203D or >= 0x2047 and <= 0x2049 or 0x3005 or 0x301C or 0x303B or 0x303C or 0x3041 or 0x3043 or 0x3045 or 0x3047 or 0x3049 or 0x3063 or 0x3083 or 0x3085 or 0x3087 or 0x308E or 0x3095 or 0x3096 or >= 0x309B and <= 0x309E or
                0x30A0 or 0x30A1 or 0x30A3 or 0x30A5 or 0x30A7 or 0x30A9 or 0x30C3 or 0x30E3 or 0x30E5 or 0x30E7 or 0x30EE or 0x30F5 or 0x30F6 or >= 0x30FB and <= 0x30FE or 0xFF1A or 0xFF1B or 0xFF65 or 0xFF70 or 0xFF9E or 0xFF9F or 0x17D6 or 0x17D7 or 0x17D9: return Kind.NonStarter;
            case 0x066B or 0x066C: return Kind.Number;
            case >= 0x1100 and <= 0x1159 or 0x115F: return Kind.Jamo;
            case >= 0xAC00 and < 0xD7A4 or >= 0x1160 and <= 0x11A2: return Kind.Hangul;
        }
        switch (CharUnicodeInfo.GetUnicodeCategory(c))
        {
            case UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark: return Kind.Mark;
            case UnicodeCategory.OpenPunctuation: return Kind.Open;
            case UnicodeCategory.ClosePunctuation: return Kind.Close;
            case UnicodeCategory.DecimalDigitNumber: return c is >= 0xFF10 and <= 0xFF19 ? Kind.Ideograph : Kind.Number;
        }
        return c switch
        {
            >= 0xFB1D and < 0xFB50 => Kind.Letter,
            >= 0x2E80 and < 0xA4D0 or >= 0xE000 and < 0xFB00 or >= 0xFE30 and < 0xFE70 or >= 0xFF00 and < 0xFFE7 or >= 0x20000 and < 0x40000 => Kind.Ideograph,
            _ => Kind.Letter,
        };
    }
}
