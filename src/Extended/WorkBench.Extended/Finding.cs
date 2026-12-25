using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WorkBench.Extended;

/// <summary>
/// The words that a thing is found by: its name, and what else somebody may know of it. They are made ready once, for all of them are
/// looked at after each typed letter, and there may be a hundred thousand.
/// </summary>
public sealed class Words
{
    private const char Between = '\n';

    /// <summary>All parts one after the other, in small letters without accents. Each letter stands where it is in the text itself.</summary>
    internal readonly string Plain;
    /// <summary>The first part, as it is compared.</summary>
    internal string Name => _parts.Length == 0 ? "" : Plain.Substring(0, _parts[0] >> 8);
    /// <summary>A bit for each place where a word begins.</summary>
    private readonly ulong[] _starts;
    /// <summary>For each part where it ends, and how much it counts, in hundredths.</summary>
    private readonly int[] _parts;
    /// <summary>A bit for each letter that there is. What has not all letters that are looked for is out at once.</summary>
    internal readonly ulong Letters;

    public Words(string name) : this(name, Array.Empty<(string?, double)>()) { }

    /// <param name="name">The name counts most, and a short name that fits more than a long one.</param>
    /// <param name="more">What else it is found by, and how much that counts: 1 for another name, such as an address, and less for the rest.</param>
    public Words(string name, params (string? Text, double Weight)[] more)
    {
        var all = new StringBuilder(name.Length + 16);
        var parts = new List<int>(1 + more.Length);
        void Add(string? text, double weight)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (all.Length > 0) all.Append(Between);
            // A line within a part would look like the end of it.
            all.Append(Whole(text!).Replace(Between, ' ').Trim());
            parts.Add(all.Length << 8 | Math.Max(1, Math.Min(100, (int)Math.Round(weight * 100))));
        }
        Add(name, 1);
        foreach (var (text, weight) in more) Add(text, weight);
        _parts = parts.ToArray();
        _starts = new ulong[(all.Length >> 6) + 1];
        for (var i = 0; i < all.Length; i++) if (IsStart(all, i)) _starts[i >> 6] |= 1UL << (i & 63);
        for (var i = 0; i < all.Length; i++) Letters |= BitOf(all[i] = ToPlain(all[i]));
        Plain = all.ToString();
    }

    /// <summary>The same text with each accent in one letter with what it stands on. So the letters of the text and of its plain form are at the same places.</summary>
    internal static string Whole(string text)
    {
        // Half of a sign that needs two of them is not allowed there.
        try { return text.IsNormalized() ? text : text.Normalize(); }
        catch (ArgumentException) { return text; }
    }

    /// <summary>A word begins after a sign, and also in the middle of what is written together: "DaliGateway", "DA4", "IPRouter".</summary>
    private static bool IsStart(StringBuilder text, int at)
    {
        var c = text[at];
        if (!char.IsLetterOrDigit(c)) return false;
        if (at == 0) return true;
        var before = text[at - 1];
        if (!char.IsLetterOrDigit(before) || char.IsDigit(c) != char.IsDigit(before)) return true;
        // There are no spaces in Chinese and Japanese.
        if (c >= 0x2E80) return true;
        return char.IsUpper(c) && (char.IsLower(before) || at + 1 < text.Length && char.IsLower(text[at + 1]) && char.IsUpper(before));
    }

    internal bool IsStart(int at) => (_starts[at >> 6] >> (at & 63) & 1) != 0;
    internal bool IsEnd(int at) => at >= Plain.Length || IsStart(at) || !char.IsLetterOrDigit(Plain[at]);
    internal int EndOfWord(int at) { do at++; while (!IsEnd(at)); return at; }

    internal int Parts => _parts.Length;
    internal (int From, int To, double Weight) Part(int index) => (index == 0 ? 0 : (_parts[index - 1] >> 8) + 1, _parts[index] >> 8, (_parts[index] & 0xFF) / 100.0);
    internal (int From, int To, double Weight) PartAt(int at)
    {
        var i = 0;
        while (_parts[i] >> 8 <= at) i++;
        return Part(i);
    }

    // ------------------------------------------------------------ letters

    private static readonly char[] Known = new char[0x10000];

    /// <summary>A letter without its accent, and small. "Ё" is "е" and "Ł" is "l".</summary>
    internal static char ToPlain(char c)
    {
        // A second one that asks meanwhile finds out the same.
        if (Known[c] is var known && known != 0) return known;
        var plain = c;
        if (c is >= '\u00C0' and < '\u2000')
        {
            foreach (var d in c.ToString().Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(d) != UnicodeCategory.NonSpacingMark) { plain = d; break; }
            plain = char.ToLowerInvariant(plain);
            plain = plain switch { 'ß' => 's', 'ø' => 'o', 'œ' => 'o', 'æ' => 'a', 'ł' => 'l', 'đ' => 'd', 'ð' => 'd', 'þ' => 't', 'ı' => 'i', 'ς' => 'σ', _ => plain };
        }
        else if (char.IsWhiteSpace(c) && c != Between) plain = ' ';
        else plain = char.ToLowerInvariant(plain);
        return Known[c] = plain == 0 ? ' ' : plain;
    }

    internal static ulong BitOf(char plain) => plain switch
    {
        >= 'a' and <= 'z' => 1UL << plain - 'a',
        >= '0' and <= '9' => 1UL << 26 + plain - '0',
        // The other alphabets share what is left.
        _ => char.IsLetterOrDigit(plain) ? 1UL << 36 + plain % 28 : 0
    };
}

/// <summary>
/// What somebody typed, made ready to be looked for. Each word of it has to be somewhere in the thing, in any order: whole, as the
/// beginning of a word, as the first letters of several, within a word, or with letters left out.
/// </summary>
public sealed class Typed
{
    /// <summary>One word, what is left of it without signs such as "-", and the bits of its letters.</summary>
    private readonly struct Part
    {
        public readonly string Text, Letters;
        public readonly ulong Bits;
        public Part(string text)
        {
            Text = text;
            Bits = 0;
            foreach (var c in text) Bits |= Words.BitOf(c);
            Letters = text;
            if (text.All(char.IsLetterOrDigit)) return;
            // "KS-4" is found as "KS4" too, but "1.1" is not "11".
            var isAddress = false;
            for (var i = 1; i < text.Length - 1; i++) isAddress |= !char.IsLetterOrDigit(text[i]) && char.IsDigit(text[i - 1]) && char.IsDigit(text[i + 1]);
            Letters = isAddress ? "" : new string(text.Where(char.IsLetterOrDigit).ToArray());
        }
    }

    /// <summary>A word with so many letters may have a mistake.</summary>
    private const int Forgiven = 4;

    private readonly Part[] _parts;
    private readonly string _all;
    private readonly int _length;
    private readonly bool _forgives;

    private Typed(string text, bool forgives)
    {
        Text = text;
        _forgives = forgives;
        var plain = new StringBuilder(Words.Whole(text));
        for (var i = 0; i < plain.Length; i++) plain[i] = plain[i] is ',' or ';' ? ' ' : Words.ToPlain(plain[i]);
        var words = plain.ToString().Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        _all = string.Join(" ", words);
        _parts = words.Distinct().Select(p => new Part(p)).ToArray();
        _length = _parts.Sum(p => p.Text.Length);
    }

    public Typed(string text) : this(text, false) { }

    public string Text { get; }
    /// <summary>There is nothing to look for.</summary>
    public bool IsEmpty => _parts.Length == 0;

    /// <summary>The same, but with one wrong, missing or swapped letter in each longer word.</summary>
    internal Typed Forgiving => new(Text, true);

    // ------------------------------------------------------------ how well it fits

    /// <summary>How well it fits: 0 is not at all, and 1 is the name itself.</summary>
    public double Fits(Words words)
    {
        if (_parts.Length == 0) return 0;
        // Most things are out here.
        if (!_forgives) foreach (var p in _parts) if ((p.Bits & ~words.Letters) != 0) return 0;
        var (sum, filled, before, isInOrder) = (0.0, 0.0, -1, true);
        foreach (var p in _parts)
        {
            var fit = Best(p, words, out var at);
            if (fit == 0) return 0;
            sum += fit * p.Text.Length;
            var (from, to, weight) = words.PartAt(at);
            if (weight == 1) filled += (double)p.Text.Length / (to - from);
            isInOrder &= weight == 1 && at > before;
            before = at;
        }
        // The rest decides between those that fit the same: "kit" is rather "Kitchen" than "Kitchen ceiling", and the words are typed in the
        // order of the name. Whether it is all of the name, a good part or little of it is enough to know. Smaller differences do not count,
        // so things stay in the order that they have.
        return Math.Round(0.9 * sum / _length + (filled > 0.95 ? 0.07 : filled >= 0.25 ? 0.03 : 0) + (isInOrder ? 0.03 : 0), 2);
    }

    /// <summary>It is all of the name, or of another name such as an address. The "…" of a command need not be typed.</summary>
    internal bool IsNameOf(Words words)
    {
        for (var i = 0; i < words.Parts; i++)
        {
            var (from, to, weight) = words.Part(i);
            if (weight < 1) continue;
            while (to - from > _all.Length && words.Plain[to - 1] is '…' or '.' or ' ') to--;
            if (to - from == _all.Length && string.CompareOrdinal(words.Plain, from, _all, 0, _all.Length) == 0) return true;
        }
        return false;
    }

    private double Best(in Part part, Words words, out int at)
    {
        at = -1;
        var (text, plain) = (part.Text, words.Plain);
        var best = 0.0;
        for (var i = plain.IndexOf(text, StringComparison.Ordinal); i >= 0; i = plain.IndexOf(text, i + 1, StringComparison.Ordinal))
        {
            var (from, to, weight) = words.PartAt(i);
            var end = i + text.Length;
            // A sign such as "/" can be looked for too, but then it is not the beginning of anything.
            var isStart = words.IsStart(i) || !char.IsLetterOrDigit(text[0]);
            // One letter is nearly everywhere.
            if (!isStart && text.Length < 2) continue;
            var fit = isStart && words.IsEnd(end) ? i == from && end == to ? 1 : 0.95
                : isStart ? 0.72 + 0.15 * text.Length / (words.EndOfWord(end - 1) - i)
                : 0.42 + 0.1 * text.Length / (words.EndOfWord(end - 1) - i + 1);
            // The first word of a name is the one that people remember.
            if (isStart && i == from && fit < 1) fit += 0.02;
            if (fit * weight <= best) continue;
            (best, at) = (fit * weight, i);
            if (best >= 0.99) return best;
        }
        if (best >= 0.6 || part.Letters.Length < 2) return best;
        for (var i = 0; i < words.Parts; i++)
        {
            var (from, to, weight) = words.Part(i);
            if (0.86 * weight <= best) continue;
            var fit = weight * Spread(part.Letters, words, from, to);
            if (fit > best) (best, at) = (fit, from);
        }
        if (best > 0 || !_forgives || part.Letters.Length < Forgiven) return best;
        for (var i = 0; i < words.Parts; i++)
        {
            var (from, to, weight) = words.Part(i);
            for (var w = from; w < to; w++)
            {
                if (!words.IsStart(w) || 0.35 * weight <= best || !IsNearly(part.Letters, plain, w, to)) continue;
                (best, at) = (0.35 * weight, w);
            }
        }
        return best;
    }

    /// <summary>
    /// The letters that were found, in the texts that are shown of a thing. A word that is in one of them as it was typed is not looked for
    /// letter by letter in the others.
    /// </summary>
    /// <returns>For each text the places to mark, from left to right.</returns>
    public IReadOnlyList<(int From, int Length)>[] Marks(params string?[] texts)
    {
        var words = texts.Select(t => string.IsNullOrWhiteSpace(t) ? null : new Words(Words.Whole(t!).TrimStart())).ToArray();
        var marks = texts.Select(t => new bool[t == null ? 0 : Words.Whole(t).Length]).ToArray();
        foreach (var p in _parts)
        {
            var isThere = false;
            // First what was typed, then what it was meant to be, and then its letters.
            for (var round = 0; round < 3 && !isThere; round++)
                for (var t = 0; t < texts.Length; t++)
                {
                    if (words[t] is not { } w) continue;
                    var shift = marks[t].Length - Words.Whole(texts[t]!).TrimStart().Length;
                    if (round == 0)
                    {
                        if (Place(p, w) is not (>= 0 and var at)) continue;
                        for (var i = 0; i < p.Text.Length; i++) marks[t][shift + at + i] = true;
                        isThere = true;
                    }
                    else if (round == 1 && _forgives && p.Letters.Length >= Forgiven)
                    {
                        for (var i = 0; i < w.Plain.Length && !isThere; i++)
                        {
                            if (!w.IsStart(i) || !IsNearly(p.Letters, w.Plain, i, w.Plain.Length)) continue;
                            for (var j = i; j < Math.Min(w.EndOfWord(i), i + p.Letters.Length); j++) marks[t][shift + j] = true;
                            isThere = true;
                        }
                        if (isThere) break;
                    }
                    else if (round == 2 && p.Letters.Length > 1)
                    {
                        var places = new int[p.Letters.Length];
                        if (Spread(p.Letters, w, 0, w.Part(0).To, places) == 0) continue;
                        foreach (var one in places) marks[t][shift + one] = true;
                        isThere = true;
                        break;
                    }
                }
        }
        return marks.Select(Ranges).ToArray();
    }

    private static IReadOnlyList<(int From, int Length)> Ranges(bool[] marks)
    {
        var all = new List<(int, int)>();
        for (var i = 0; i < marks.Length; i++)
        {
            if (!marks[i]) continue;
            var from = i;
            while (i < marks.Length && marks[i]) i++;
            all.Add((from, i - from));
        }
        return all;
    }

    /// <summary>Where a word stands as it was typed, rather at the beginning of a word than within one.</summary>
    private static int Place(in Part part, Words words)
    {
        var within = -1;
        for (var i = words.Plain.IndexOf(part.Text, StringComparison.Ordinal); i >= 0; i = words.Plain.IndexOf(part.Text, i + 1, StringComparison.Ordinal))
        {
            if (words.IsStart(i) || !char.IsLetterOrDigit(part.Text[0])) return i;
            if (within < 0 && part.Text.Length > 1) within = i;
        }
        return within;
    }

    // ------------------------------------------------------------ letters with others between them

    private const int Longest = 400;
    [ThreadStatic] private static double[]? _sums;

    /// <summary>
    /// How well the letters are spread over a part: 0 when they are not there in this order, or too thinly. The first one has to begin a
    /// word. Letters that begin words are as good as those that follow each other, so "ga" is "Group Addresses" rather than "Garage".
    /// </summary>
    /// <param name="places">Gets the place of each letter, when somebody wants to know.</param>
    private static double Spread(string letters, Words words, int from, int to, int[]? places = null)
    {
        var (length, plain) = (to - from, words.Plain);
        if (length < letters.Length || length > Longest || letters.Length > Longest) return 0;
        // For each letter and each place the best sum of the letters up to this one when it stands there. The last row is enough for the sum.
        var rows = places == null ? 2 : letters.Length;
        var sums = rows == 2 ? _sums ??= new double[2 * Longest] : new double[rows * length];
        for (var i = 0; i < length; i++) sums[i] = words.IsStart(from + i) && plain[from + i] == letters[0] ? 1 : 0;
        for (var l = 1; l < letters.Length; l++)
        {
            var (last, now, before, any) = ((l - 1) % rows * length, l % rows * length, 0.0, false);
            for (var i = 0; i < length; i++)
            {
                var sum = 0.0;
                if (before > 0 && plain[from + i] == letters[l])
                {
                    sum = before + (words.IsStart(from + i) ? 0.93 : 0.3);
                    if (sums[last + i - 1] is > 0 and var next && next + 1 > sum) sum = next + 1;
                    any = true;
                }
                before = Math.Max(before, sums[last + i]);
                sums[now + i] = sum;
            }
            if (!any) return 0;
        }
        var (end, best) = ((letters.Length - 1) % rows * length, 0);
        for (var i = 1; i < length; i++) if (sums[end + i] > sums[end + best]) best = i;
        var even = sums[end + best] / letters.Length;
        if (even < 0.6) return 0;
        for (var (l, i) = (letters.Length - 1, best); places != null && l >= 0; l--)
        {
            places[l] = from + i;
            if (l == 0) break;
            var (row, was) = ((l - 1) * length, sums[l * length + i]);
            if (sums[row + i - 1] > 0 && Math.Abs(sums[row + i - 1] + 1 - was) < 1e-9) { i--; continue; }
            var farther = i - 1;
            for (var j = i - 1; j >= 0; j--) if (sums[row + j] > sums[row + farther]) farther = j;
            i = farther;
        }
        // "gm" is all of "Group monitor".
        if (letters.Length > 1 && even > 0.9)
        {
            var (l, isAll) = (0, true);
            for (var i = from; i < to && isAll; i++) if (words.IsStart(i)) isAll = l < letters.Length && plain[i] == letters[l++];
            if (isAll && l == letters.Length) return 0.86;
        }
        return 0.2 + 0.48 * (even - 0.6) / 0.4;
    }

    // ------------------------------------------------------------ mistakes

    /// <summary>Whether a word begins like this but for one letter that is wrong, missing, too much, or swapped with the next one.</summary>
    private static bool IsNearly(string letters, string plain, int at, int to)
    {
        var same = 0;
        while (same < letters.Length && at + same < to && plain[at + same] == letters[same]) same++;
        if (same == letters.Length) return true;
        // A wrong first letter is rare, and would let in very much.
        if (same == 0) return false;
        bool Goes(int l, int p)
        {
            for (; l < letters.Length; l++, p++) if (p >= to || plain[p] != letters[l]) return false;
            return true;
        }
        var place = at + same;
        return Goes(same + 1, place + 1) || Goes(same, place + 1) || Goes(same + 1, place)
            || same + 1 < letters.Length && place + 1 < to && letters[same] == plain[place + 1] && letters[same + 1] == plain[place] && Goes(same + 2, place + 2);
    }
}

/// <summary>A place to look in: many things of one kind.</summary>
public sealed class Findable
{
    public Findable(IReadOnlyList<Words> things) => Things = things;
    public IReadOnlyList<Words> Things { get; }
    /// <summary>How much this kind counts against the others.</summary>
    public double Weight { get; set; } = 1;
    /// <summary>What a thing gets on top of how well it fits, by its number: for what is used often, or belongs to what somebody works on. From 0 to 0.2.</summary>
    public Func<int, double>? Lift { get; set; }
}

/// <summary>What was found in one place, the best first.</summary>
public sealed class Finding
{
    internal Finding(int place, IReadOnlyList<int> things, int count, double best) => (Place, Things, Count, Best) = (place, things, count, best);
    /// <summary>The number of the place.</summary>
    public int Place { get; }
    /// <summary>The numbers of the things. There are not more than were asked for.</summary>
    public IReadOnlyList<int> Things { get; }
    /// <summary>How many there are in all.</summary>
    public int Count { get; }
    internal double Best { get; }
}

/// <summary>Looks in many places at once. What is typed for another keyboard or with a mistake is tried when nothing fits it as it is.</summary>
public static class Finder
{
    /// <summary>Less than this is only letters that happen to be there.</summary>
    private const double Good = 0.5;
    /// <summary>Who has typed a whole name wants this one, also when another one that begins like it is used often.</summary>
    private const double Named = 0.25;

    /// <param name="most">How many of each place are wanted.</param>
    /// <param name="typed">What it was found by in the end, to mark the letters.</param>
    /// <returns>The places where something was found, the one with the best first.</returns>
    public static IReadOnlyList<Finding> Find(string text, IReadOnlyList<Findable> places, int most, CancellationToken stop, out Typed typed)
    {
        typed = new(text);
        var found = Find(typed, places, most, stop);
        if (typed.IsEmpty || Best(found) >= Good) return found;
        foreach (var other in OtherKeyboards(text))
        {
            var again = new Typed(other);
            if (Find(again, places, most, stop) is var better && Best(better) > Math.Max(Best(found), Good)) (typed, found) = (again, better);
        }
        if (found.Count > 0) return found;
        foreach (var reading in OtherKeyboards(text).Prepend(text))
        {
            var again = new Typed(reading).Forgiving;
            if (Find(again, places, most, stop) is { Count: > 0 } better) { typed = again; return better; }
        }
        return found;
    }

    private static double Best(IReadOnlyList<Finding> found) => found.Count == 0 ? 0 : found[0].Best;

    private static IReadOnlyList<Finding> Find(Typed typed, IReadOnlyList<Findable> places, int most, CancellationToken stop)
    {
        var all = new List<(int Thing, double Fit)>[places.Count];
        var best = 0.0;
        for (var p = 0; p < places.Count; p++)
        {
            var (place, here) = (places[p], all[p] = new());
            // The parts of a large one are looked at side by side.
            const int Part = 8192;
            var parts = new List<(int, double)>[(place.Things.Count + Part - 1) / Part];
            var bests = new double[parts.Length];
            void Look(int part)
            {
                stop.ThrowIfCancellationRequested();
                var mine = parts[part] = new();
                for (var i = part * Part; i < Math.Min(place.Things.Count, (part + 1) * Part); i++)
                {
                    if (typed.Fits(place.Things[i]) is not (> 0 and var fit)) continue;
                    var isName = fit > 0.9 && typed.IsNameOf(place.Things[i]);
                    fit = fit * place.Weight + (place.Lift?.Invoke(i) ?? 0);
                    // A name that was typed in full takes nothing away from what fits as well as it would without that.
                    bests[part] = Math.Max(bests[part], fit);
                    mine.Add((i, isName ? fit + Named : fit));
                }
            }
            if (parts.Length > 1) Parallel.For(0, parts.Length, Look); else if (parts.Length == 1) Look(0);
            foreach (var part in parts) here.AddRange(part);
            foreach (var fit in bests) best = Math.Max(best, fit);
        }
        var found = new List<Finding>();
        for (var p = 0; p < places.Count; p++)
        {
            // What fits much worse than something else is not what was meant.
            var good = all[p].Where(h => h.Fit >= 0.55 * best).ToList();
            if (good.Count == 0) continue;
            var first = good.Count <= most ? good : Largest(good, most);
            found.Add(new(p, first.OrderByDescending(h => h.Fit).ThenBy(h => h.Thing).Select(h => h.Thing).ToArray(), good.Count, first.Max(h => h.Fit)));
        }
        return found.OrderByDescending(f => f.Best).ThenBy(f => f.Place).ToArray();
    }

    private static List<(int Thing, double Fit)> Largest(List<(int Thing, double Fit)> all, int most)
    {
        // Sorting all is not worth it: mostly five are wanted of thousands.
        var limit = all.Select(h => h.Fit).OrderByDescending(f => f).Skip(most - 1).First();
        var (above, same) = (all.Where(h => h.Fit > limit).ToList(), all.Where(h => h.Fit == limit));
        above.AddRange(same.Take(most - above.Count));
        return above;
    }

    // ------------------------------------------------------------ keyboards

    /// <summary>What the same keys write in different languages.</summary>
    private static readonly string[] Keyboards =
    {
        "`qwertyuiop[]asdfghjkl;'zxcvbnm,./",
        "ёйцукенгшщзхъфывапролджэячсмитьбю.",
        "ґйцукенгшщзхїфівапролджєячсмитьбю.",
        "`;ςερτυθιοπ[]ασδφγηξκλ΄'ζχψωβνμ,./"
    };

    /// <summary>What somebody meant who did not look at the language of the keyboard.</summary>
    internal static IEnumerable<string> OtherKeyboards(string text)
    {
        text = text.ToLowerInvariant();
        foreach (var from in Keyboards)
        {
            if (!text.Any(char.IsLetter) || text.Any(c => char.IsLetter(c) && from.IndexOf(c) < 0)) continue;
            foreach (var to in Keyboards)
            {
                var other = new string(text.Select(c => from.IndexOf(c) is >= 0 and var key ? to[key] : c).ToArray());
                if (to != from && other != text) yield return other;
            }
            yield break;
        }
    }
}
