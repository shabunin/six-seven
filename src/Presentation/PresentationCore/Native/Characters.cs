#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using MS.Internal;

namespace Portable.Text;

/// <summary>
/// What the text code wants to know about every character. Microsoft keeps the tables in a library that is
/// not open, so they are made here from what .NET and HarfBuzz know of Unicode.
/// </summary>
internal static unsafe class Characters
{
    public static readonly nint Classes, Attributes;

    static Characters()
    {
        var known = new Dictionary<(ScriptID, ItemClass, CharacterAttributeFlags, DirectionClass), int>();
        var list = new List<CharacterAttribute>();
        int ClassOf(int c)
        {
            var a = Of(c);
            if (known.TryGetValue(a, out var n)) return n;
            list.Add(new() { Script = (byte)a.Item1, ItemClass = (byte)a.Item2, Flags = (ushort)a.Item3, BiDi = a.Item4 });
            return known[a] = list.Count - 1;
        }

        // Planes, pages, characters. Where all below is of one class, its number stands in place of the address.
        var planes = (nint*)NativeMemory.AllocZeroed(17, (nuint)sizeof(nint));
        var row = stackalloc short[256];
        for (var plane = 0; plane < 17; plane++)
        {
            if (plane is > 3 and < 14 or > 14)
            {
                // Nothing is there but room for private use.
                planes[plane] = ClassOf(plane << 16);
                continue;
            }
            var pages = (nint*)NativeMemory.AllocZeroed(256, (nuint)sizeof(nint));
            planes[plane] = (nint)pages;
            for (var page = 0; page < 256; page++)
            {
                var same = true;
                for (var i = 0; i < 256; i++)
                {
                    row[i] = (short)ClassOf(plane << 16 | page << 8 | i);
                    same &= row[i] == row[0];
                }
                if (same) { pages[page] = row[0]; continue; }
                var own = (short*)NativeMemory.Alloc(512);
                new ReadOnlySpan<short>(row, 256).CopyTo(new(own, 256));
                pages[page] = (nint)own;
            }
        }
        if (list.Count > (int)UnicodeClass.Max) throw new InvalidOperationException("Too many kinds of characters: " + list.Count);
        var all = (CharacterAttribute*)NativeMemory.AllocZeroed((nuint)UnicodeClass.Max, (nuint)sizeof(CharacterAttribute));
        CollectionsMarshal.AsSpan(list).CopyTo(new(all, list.Count));
        (Classes, Attributes) = ((nint)planes, (nint)all);
    }

    private static (ScriptID, ItemClass, CharacterAttributeFlags, DirectionClass) Of(int c)
    {
        var category = CharUnicodeInfo.GetUnicodeCategory(c);
        var d = DirectionOf(c, category);
        var script = ScriptOf(c, category);
        var isLetter = category is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber;
        var isMark = category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
        var isComplex = NeedsShaping(script);

        ItemClass item;
        if (c is 0x200C or 0x200D) item = ItemClass.JoinerClass;
        else if (isMark) item = isComplex ? ItemClass.ComplexMarkClass : ItemClass.SimpleMarkClass;
        else if (c == '#') item = ItemClass.NumberSignClass;
        else item = d switch
        {
            DirectionClass.EuropeanNumber => ItemClass.DigitClass,
            DirectionClass.ArabicNumber => ItemClass.ANClass,
            DirectionClass.CommonSeparator => ItemClass.CSClass,
            DirectionClass.EuropeanSeparator => ItemClass.ESClass,
            DirectionClass.EuropeanTerminator => ItemClass.ETClass,
            DirectionClass.Left or DirectionClass.Right or DirectionClass.ArabicLetter => ItemClass.StrongClass,
            DirectionClass.BoundaryNeutral or DirectionClass.ParagraphSeparator or DirectionClass.SegmentSeparator or (>= DirectionClass.LeftToRightEmbedding and <= DirectionClass.PopDirectionalFormat) => ItemClass.ControlClass,
            _ => ItemClass.WeakClass
        };

        CharacterAttributeFlags f = 0;
        if (isComplex || WantsShaping(c)) f |= CharacterAttributeFlags.CharacterComplex;
        if (d is DirectionClass.Right or DirectionClass.ArabicLetter or DirectionClass.ArabicNumber or DirectionClass.RightToLeftEmbedding or DirectionClass.RightToLeftOverride or DirectionClass.LeftToRightEmbedding or DirectionClass.LeftToRightOverride or DirectionClass.PopDirectionalFormat ||
            IsHalfOfRightToLeft(c) || c is >= 0x0600 and <= 0x06FF && !isMark) f |= CharacterAttributeFlags.CharacterRTL;
        if (c is '\n' or '\r' or 0x0B or 0x0C or 0x85 or 0x2028) f |= CharacterAttributeFlags.CharacterLineBreak;
        if (c == 0x2029) f |= CharacterAttributeFlags.CharacterParaBreak;
        if (c is '\n' or '\r') f |= CharacterAttributeFlags.CharacterCRLF;
        if (c is 0xFFFB or 0xFFF9 or 0xFFFA or 0xFFFC) f |= CharacterAttributeFlags.CharacterFormatAnchor;
        if (c > 0xFFFF) f |= CharacterAttributeFlags.CharacterExtended;
        if (d == DirectionClass.WhiteSpace && category == UnicodeCategory.SpaceSeparator && c is not (0x1680 or 0x2000 or 0x2007 or 0x3000)) f |= CharacterAttributeFlags.CharacterSpace;
        if (c is >= '0' and <= '9' or '%') f |= CharacterAttributeFlags.CharacterDigit;
        if (isLetter) f |= CharacterAttributeFlags.CharacterLetter;
        // These may go one after another where the font has nothing to say about them; of the rest the whole font is asked.
        if (c is >= 0x20 and <= 0x7E or >= 0xA1 and <= 0xFF and not 0xAD or >= 0x180 and <= 0x24F or >= 0x1E00 and <= 0x1EFF or >= 0x3040 and <= 0x30FF and not (0x3099 or 0x309A)) f |= CharacterAttributeFlags.CharacterFastText;
        if (c is >= 0x3400 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF) f |= CharacterAttributeFlags.CharacterIdeo;
        return (script, item, f, d);
    }

    /// <summary>
    /// All that is more than one sign after another: marks, scripts that join and turn, halves of pairs, controls. What
    /// has come to Unicode late, and is in few fonts, goes the long way too.
    /// </summary>
    private static bool WantsShaping(int c) => c is < 0x20 or >= 0x7F and <= 0xA0 or 0xAD or >= 0x300 and <= 0x36F or >= 0x483 and <= 0x489 or >= 0x590 and <= 0x109F or >= 0x1100 and <= 0x167F or >= 0x1700 and <= 0x1DFF or
        >= 0x200B and <= 0x200F or >= 0x2028 and <= 0x202E or >= 0x2060 and <= 0x206F or 0x20AA or >= 0x20D0 and <= 0x20FF or >= 0x2B00 and <= 0x2E7F or 0x3006 or 0x3007 or >= 0x3021 and <= 0x302F or >= 0x3031 and <= 0x3035 or
        >= 0x3038 and <= 0x303A or 0x3099 or 0x309A or >= 0x3100 and <= 0x318F or >= 0x31A0 and <= 0x31EF or >= 0x3200 and <= 0x321F or >= 0x3260 and <= 0x327F or >= 0x32C0 and <= 0x3357 or >= 0x3371 and <= 0x3376 or >= 0x3380 and <= 0x33DF or
        >= 0xA000 and <= 0xF8FF or >= 0xFB1D and <= 0xFE2F or 0xFE69 or >= 0xFE70 and <= 0xFF00 or 0xFF04 or >= 0xFFA0 and <= 0xFFDF or 0xFFE1 or >= 0xFFE5 and <= 0xFFE7 or >= 0xFFEF and not 0xFFFC and not 0xFFFD;

    private static bool IsHalfOfRightToLeft(int c) => c is 0xD802 or 0xD803 or 0xD83A or 0xD83B;

    private static bool NeedsShaping(ScriptID s) => s is ScriptID.Arabic or ScriptID.Bengali or ScriptID.Buginese or ScriptID.Devanagari or ScriptID.Gujarati or ScriptID.Gurmukhi or ScriptID.Hebrew or
        ScriptID.Kannada or ScriptID.Kharoshthi or ScriptID.Khmer or ScriptID.Lao or ScriptID.Limbu or ScriptID.Malayalam or ScriptID.Mongolian or ScriptID.Myanmar or ScriptID.NewTaiLue or ScriptID.Oriya or
        ScriptID.Sinhala or ScriptID.SylotiNagri or ScriptID.Syriac or ScriptID.Tamil or ScriptID.Telugu or ScriptID.Thaana or ScriptID.Thai or ScriptID.Tibetan or ScriptID.Buhid or ScriptID.Hanunoo or ScriptID.Tagalog or ScriptID.Tagbanwa;

    private static ScriptID ScriptOf(int c, UnicodeCategory category)
    {
        if (c is >= '0' and <= '9') return ScriptID.Digit;
        if (category is UnicodeCategory.Control or UnicodeCategory.Format) return ScriptID.Control;
        if (c is >= 0xD800 and < 0xE000) return ScriptID.Default;
        var tag = Portable.Fonts.Shaping.ScriptOf(c);
        Span<char> name = [(char)(tag >> 24), (char)(tag >> 16 & 255), (char)(tag >> 8 & 255), (char)(tag & 255)];
        return name switch
        {
            "Arab" => ScriptID.Arabic, "Armn" => ScriptID.Armenian, "Beng" => ScriptID.Bengali, "Bopo" => ScriptID.Bopomofo, "Brai" => ScriptID.Braille, "Bugi" => ScriptID.Buginese, "Buhd" => ScriptID.Buhid,
            "Cans" => ScriptID.CanadianSyllabics, "Cher" => ScriptID.Cherokee, "Hani" => ScriptID.CJKIdeographic, "Copt" => ScriptID.Coptic, "Cprt" => ScriptID.CypriotSyllabary, "Cyrl" => ScriptID.Cyrillic,
            "Dsrt" => ScriptID.Deseret, "Deva" => ScriptID.Devanagari, "Ethi" => ScriptID.Ethiopic, "Geor" => ScriptID.Georgian, "Glag" => ScriptID.Glagolitic, "Goth" => ScriptID.Gothic, "Grek" => ScriptID.Greek,
            "Gujr" => ScriptID.Gujarati, "Guru" => ScriptID.Gurmukhi, "Hang" => ScriptID.Hangul, "Hano" => ScriptID.Hanunoo, "Hebr" => ScriptID.Hebrew, "Knda" => ScriptID.Kannada, "Hira" or "Kana" => ScriptID.Kana,
            "Khar" => ScriptID.Kharoshthi, "Khmr" => ScriptID.Khmer, "Laoo" => ScriptID.Lao, "Latn" => ScriptID.Latin, "Limb" => ScriptID.Limbu, "Linb" => ScriptID.LinearB, "Mlym" => ScriptID.Malayalam,
            "Mong" => ScriptID.Mongolian, "Mymr" => ScriptID.Myanmar, "Talu" => ScriptID.NewTaiLue, "Ogam" => ScriptID.Ogham, "Ital" => ScriptID.OldItalic, "Xpeo" => ScriptID.OldPersianCuneiform, "Orya" => ScriptID.Oriya,
            "Osma" => ScriptID.Osmanya, "Runr" => ScriptID.Runic, "Shaw" => ScriptID.Shavian, "Sinh" => ScriptID.Sinhala, "Sylo" => ScriptID.SylotiNagri, "Syrc" => ScriptID.Syriac, "Tglg" => ScriptID.Tagalog,
            "Tagb" => ScriptID.Tagbanwa, "Tale" => ScriptID.TaiLe, "Taml" => ScriptID.Tamil, "Telu" => ScriptID.Telugu, "Thaa" => ScriptID.Thaana, "Thai" => ScriptID.Thai, "Tibt" => ScriptID.Tibetan,
            "Tfng" => ScriptID.Tifinagh, "Ugar" => ScriptID.UgariticCuneiform, "Yiii" => ScriptID.Yi,
            _ => c is >= 0x1D400 and < 0x1D800 ? ScriptID.MathematicalAlphanumericSymbols : c is >= 0x1D100 and < 0x1D200 ? ScriptID.MusicalSymbols : ScriptID.Default
        };
    }

    /// <summary>The class of a character in the rules for text that runs both ways.</summary>
    public static DirectionClass DirectionOf(int c, UnicodeCategory category)
    {
        switch (c)
        {
            // The end of a line is not a mere space here: what stands before it goes with the paragraph.
            case '\n' or '\r' or >= 0x1C and <= 0x1E or 0x85 or 0x2028 or 0x2029: return DirectionClass.ParagraphSeparator;
            case '\t' or 0x0B or 0x1F: return DirectionClass.SegmentSeparator;
            case 0x0C: return DirectionClass.WhiteSpace;
            case 0x202A: return DirectionClass.LeftToRightEmbedding;
            case 0x202B: return DirectionClass.RightToLeftEmbedding;
            case 0x202C: return DirectionClass.PopDirectionalFormat;
            case 0x202D: return DirectionClass.LeftToRightOverride;
            case 0x202E: return DirectionClass.RightToLeftOverride;
            case 0x200E: return DirectionClass.Left;
            case 0x200F: return DirectionClass.Right;
            case 0x061C: return DirectionClass.ArabicLetter;
            case 0x0CBF or 0x0CC6: return DirectionClass.Left;
            case '+' or '-' or 0x207A or 0x207B or 0x208A or 0x208B or 0x2212 or 0xFB29 or 0xFE62 or 0xFE63 or 0xFF0B or 0xFF0D: return DirectionClass.EuropeanSeparator;
            case ',' or '.' or '/' or ':' or 0xA0 or 0x060C or 0x202F or 0x2044 or 0xFE50 or 0xFE52 or 0xFE55 or 0xFF0C or 0xFF0E or 0xFF0F or 0xFF1A: return DirectionClass.CommonSeparator;
            case '#' or '%' or 0xB0 or 0xB1 or 0x0609 or 0x060A or 0x066A or >= 0x2030 and <= 0x2034 or 0x212E or 0x2213 or 0xFE5F or 0xFE6A or 0xFF03 or 0xFF05: return DirectionClass.EuropeanTerminator;
            case >= 0x0600 and <= 0x0605 or >= 0x0660 and <= 0x0669 or 0x066B or 0x066C or 0x06DD or 0x08E2 or 0x0890 or 0x0891 or >= 0x10E60 and <= 0x10E7E or >= 0x10D30 and <= 0x10D39: return DirectionClass.ArabicNumber;
            case >= '0' and <= '9' or >= 0x06F0 and <= 0x06F9 or 0xB2 or 0xB3 or 0xB9 or 0x2070 or >= 0x2074 and <= 0x2079 or >= 0x2080 and <= 0x2089 or >= 0x2488 and <= 0x249B or >= 0xFF10 and <= 0xFF19 or
                >= 0x1D7CE and <= 0x1D7FF or >= 0x1F100 and <= 0x1F10A: return DirectionClass.EuropeanNumber;
            // Letters by kind, but with no way of their own.
            case 0x02B9 or 0x02BA or >= 0x02C2 and <= 0x02CF or >= 0x02D2 and <= 0x02DF or >= 0x02E5 and <= 0x02ED or >= 0x02EF and <= 0x02FF or 0x0374 or 0x0375 or 0xA788 or >= 0xA700 and <= 0xA721: return DirectionClass.OtherNeutral;
        }
        switch (category)
        {
            case UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark: return DirectionClass.NonSpacingMark;
            case UnicodeCategory.Control or UnicodeCategory.Format: return DirectionClass.BoundaryNeutral;
            case UnicodeCategory.SpaceSeparator: return DirectionClass.WhiteSpace;
            case UnicodeCategory.CurrencySymbol when c is < 0x0590 or > 0x08FF and not 0xFDFC: return DirectionClass.EuropeanTerminator;
        }
        var isNeutral = category is UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation or
            UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation or UnicodeCategory.MathSymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.OtherSymbol;
        if (c is >= 0x0600 and < 0x07C0 or >= 0x0860 and < 0x0900 or >= 0xFB50 and < 0xFE00 or >= 0xFE70 and < 0xFF00 or >= 0x10D00 and < 0x10D40 or >= 0x10F30 and < 0x10F70 or >= 0x1EC70 and < 0x1ECC0 or >= 0x1ED00 and < 0x1ED50 or >= 0x1EE00 and < 0x1EF00)
            return c is 0x0606 or 0x0607 or 0x060E or 0x060F or 0x06DE or 0x06E9 or 0xFD3E or 0xFD3F or 0xFDFD ? DirectionClass.OtherNeutral : DirectionClass.ArabicLetter;
        if (c is >= 0x0590 and < 0x0600 or >= 0x07C0 and < 0x0860 or >= 0xFB1D and < 0xFB50 or >= 0x10800 and < 0x11000 or >= 0x1E800 and < 0x1F000)
            return c is >= 0x07F6 and <= 0x07F9 or 0x1091F ? DirectionClass.OtherNeutral : DirectionClass.Right;
        // Numbers in circles and parts of a whole are signs.
        if (c is >= 0xBC and <= 0xBE or >= 0x2150 and <= 0x215F or 0x2189 or >= 0x2460 and <= 0x2487 or >= 0x24EA and <= 0x24FF or >= 0x2776 and <= 0x2793 or 0x2CFD or >= 0x3251 and <= 0x325F or >= 0x32B1 and <= 0x32BF) return DirectionClass.OtherNeutral;
        // Signs of the scripts that run from the left go with their letters.
        if (isNeutral && c is 0x0482 or >= 0x055A and <= 0x0589 or >= 0x0900 and < 0x1390 or 0x166D or 0x166E or >= 0x16EB and <= 0x16ED or >= 0x1735 and <= 0x17DA and not 0x17DB or >= 0x1A00 and < 0x1B80 or >= 0x3190 and <= 0x319F or >= 0x3200 and < 0x3400 or 0x10100 or 0x10102 or >= 0x10137 and <= 0x1013F && isNeutral || c is >= 0x2336 and <= 0x237A or 0x2395 or >= 0x249C and <= 0x24E9 or 0x26AC or >= 0x2800 and <= 0x28FF) return DirectionClass.Left;
        return isNeutral ? DirectionClass.OtherNeutral : DirectionClass.Left;
    }
}

internal static unsafe partial class PresentationNative
{
    public static void MILGetClassificationTables(out Classification.RawClassificationTables to) =>
        to = new() { UnicodeClasses = Characters.Classes, CharacterAttributes = Characters.Attributes };
}
