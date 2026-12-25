namespace Portable.Fonts;

/// <summary>
/// The fonts of Windows in which letters are signs. Elsewhere they are made of a font that has the same signs at their places
/// in Unicode: those that apps use most, not all of them.
/// </summary>
internal static class Signs
{
    // By turns a character of the font and the sign that it stands for.
    private const string Wingdings =
        "!✏\"✂(☎*✉6⌛?✍A✌E☜F☞G☝H☟J☺L☹N☠R☼T❄X✠Y✡l●m❍n■o□p❐q❑r❒s◆t◆u◆v❖w◆x⌧z⌘{❀|✿\u0080⓪\u0081①\u0082②\u0083③\u0084④\u0085⑤\u0086⑥\u0087⑦\u0088⑧\u0089⑨\u008A⑩"
        + "\u008B⓿\u008C❶\u008D❷\u008E❸\u008F❹\u0090❺\u0091❻\u0092❼\u0093❽\u0094❾\u0095❿\u009E·\u009F• ▪¡○¢○¤◉¥◎§▪¨□ª✦«★¬✶­✴®✹µ✪¶✰"
        + "Õ⌫Ö⌦Ø➢Ü➲ß←à→á↑â↓ã↖ä↗å↙æ↘ç←è➔é↑ê↓ï⇦ð⇨ñ⇧ò⇩ó⬄ô⇳û✗ü✓ý☒þ☑";
    private const string Webdings = "3◀4▶5▲6▼7⏪8⏩9⏮:⏭;⏸<⏹=⏺?✎L⌕Y♥a✓c□g■i❶n●q↻r✕s?x☒y⊘~⚡";
    private const string Marlett = "0_1□2❐3◂4▸5▴6▾8▶a✓b✓g■h●i●n●r✕t▴u▾v▾w◂x▸";
    private const string Symbol =
        "AΑBΒCΧDΔEΕFΦGΓHΗIΙJϑKΚLΛMΜNΝOΟPΠQΘRΡSΣTΤUΥVςWΩXΞYΨZΖaαbβcχdδeεfφgγhηiιjϕkκlλmμnνoοpπqθrρsσtτuυvϖwωxξyψzζ"
        + "00112233445566778899++--==,,..(())[[]]//<<>>  £≤¥∞«↔¬←­↑®→¯↓°°±±³≥´×¶∂·•¸÷¹≠º≡»≈¼…Å⊕Æ∅Ç∩È∪Î∈Ð∠Ñ∇Õ∏Ö√Û⇔Ü⇐Ý⇑Þ⇒ß⇓å∑ò∫";
    private const string Icons =
        "☰⌔⌄⌃✎+✕…⚙▣✉☺☎⚲⚑■⚯▽⌕⌕→←↻↗⚿"
        + "☆★−□☑■▪✓□⤢⤢⤡⎙↑↓⌫⤓↵♪▶⏸‹›⊕☺⚠▦↷↶⚠"
        + "⌂⚠◷✕↻⤓?⤒▤↗▱✕❐⌦▭▱✓⚒●◑−□❐✓ⓘⓘ♥⌃⌄‹›"
        + "⌃⌄‹›?⊗○●▨✓▸▴◂▸▴▾●✕✓✕✓";

    // What will do as well where the font does not have the sign.
    private const string Alike = "⌄▾▾▼▼v⌃▴▴▲▲^‹◂◂◀◀<›▸▸▶▶>✕✖✖××x✓✔✔√●•○◦■▪□▫▭□▱□⌕○↻⟳⟳○−-⚲○⎙▤▤□⤓↓⤒↑⌫✕";

    private static readonly (string[] Names, string Pairs)[] All =
        [(["Wingdings"], Wingdings), (["Webdings"], Webdings), (["Marlett"], Marlett), (["Symbol"], Symbol), (["Segoe MDL2 Assets", "Segoe Fluent Icons"], Icons)];
    private static readonly string[] From = ["DejaVu Sans", "Noto Sans Symbols 2", "Noto Sans Symbols", "Noto Sans Math", "Apple Symbols", "Arial Unicode MS", "FreeSerif", "FreeSans", "Noto Sans"];

    private static int In(Face font, int sign)
    {
        var now = sign;
        // The chains stand in their order, so once through is enough.
        for (var at = 0; !font.Has(now) && at + 1 < Alike.Length; at += 2)
            if (Alike[at] == now) now = Alike[at + 1];
        return font.Has(now) ? now : sign;
    }

    /// <summary>The signs of a font that has nothing but signs; null for every other one.</summary>
    public static Dictionary<int, int>? Of(string name)
    {
        foreach (var (names, pairs) in All)
        {
            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            var signs = new Dictionary<int, int>();
            for (var i = 0; i + 1 < pairs.Length; i += 2) signs[pairs[i]] = pairs[i + 1];
            return signs;
        }
        return null;
    }

    /// <summary>The families that are not there, each made of the font that has the most of its signs.</summary>
    public static IEnumerable<Family> Missing(Func<string, Family?> find)
    {
        var from = From.Select(find).OfType<Family>().Select(f => f.Faces.OrderBy(x => Math.Abs(x.Weight - 400)).First()).ToList();
        foreach (var (names, pairs) in All)
        {
            var signs = new Dictionary<int, int>();
            for (var i = 0; i + 1 < pairs.Length; i += 2) signs[pairs[i]] = pairs[i + 1];
            foreach (var name in names)
            {
                if (find(name) != null || from.MaxBy(f => signs.Values.Count(f.Has)) is not { } best) continue;
                var family = new Family { Name = name };
                family.Faces.Add(new Face(best, name, signs.ToDictionary(s => s.Key, s => In(best, s.Value))));
                yield return family;
            }
        }
    }
}
