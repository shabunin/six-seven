using System.Text;

namespace SixSeven.Core;

/// <summary>What is not the same in two texts, line by line.</summary>
/// <param name="More">So many lines are only in the second one.</param>
/// <param name="Less">So many are only in the first one.</param>
/// <param name="Text">The places with the lines around them. What has come begins with a plus, and what has gone with a minus.</param>
public sealed record LineDifference(int More, int Less, string Text)
{
    /// <summary>So many lines that are the same are shown before and after each place.</summary>
    private const int Around = 2;
    /// <summary>Texts with more lines than this are not looked at so closely.</summary>
    private const int Most = 2000;

    /// <summary>How much that is, in a few words. A line that was changed is one that has gone and one that has come.</summary>
    public string Words
    {
        get
        {
            var changed = Math.Min(More, Less);
            var all = new List<string>();
            foreach (var (n, how) in new[] { (changed, "changed"), (More - changed, "new"), (Less - changed, "gone") }) if (n > 0) all.Add($"{n}{(all.Count > 0 ? "" : n == 1 ? " line" : " lines")} {how}");
            return all.Count > 0 ? string.Join(", ", all) : "only the ends of lines are different";
        }
    }

    public static LineDifference Of(string before, string after)
    {
        var (a, b) = (Lines(before), Lines(after));
        var (start, endA, endB) = (0, a.Length, b.Length);
        while (start < endA && start < endB && a[start] == b[start]) start++;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; }

        var all = new List<(char Sign, string Line)>();
        for (var i = 0; i < start; i++) all.Add((' ', a[i]));
        if (endA - start <= Most && endB - start <= Most) Between(); else { for (var i = start; i < endA; i++) all.Add(('-', a[i])); for (var i = start; i < endB; i++) all.Add(('+', b[i])); }
        for (var i = endA; i < a.Length; i++) all.Add((' ', a[i]));
        return new(all.Count(l => l.Sign == '+'), all.Count(l => l.Sign == '-'), Shown(all));

        void Between()
        {
            // How many lines the rests of both have in common, from each place on.
            var common = new int[endA - start + 1, endB - start + 1];
            for (var i = endA - 1; i >= start; i--)
                for (var j = endB - 1; j >= start; j--) common[i - start, j - start] = a[i] == b[j] ? common[i - start + 1, j - start + 1] + 1 : Math.Max(common[i - start + 1, j - start], common[i - start, j - start + 1]);
            var (x, y) = (start, start);
            while (x < endA || y < endB)
                if (x < endA && y < endB && a[x] == b[y]) { all.Add((' ', a[x++])); y++; }
                else if (y == endB || x < endA && common[x - start + 1, y - start] >= common[x - start, y - start + 1]) all.Add(('-', a[x++]));
                else all.Add(('+', b[y++]));
        }
    }

    /// <summary>A line end at the very end begins no other line.</summary>
    private static string[] Lines(string text) => text.ReplaceLineEndings("\n") is { Length: > 0 } t ? (t[^1] == '\n' ? t[..^1] : t).Split('\n') : [];

    private static string Shown(List<(char Sign, string Line)> all)
    {
        var (b, last) = (new StringBuilder(), -1);
        for (var i = 0; i < all.Count; i++)
        {
            if (!Enumerable.Range(Math.Max(0, i - Around), Math.Min(all.Count, i + Around + 1) - Math.Max(0, i - Around)).Any(n => all[n].Sign != ' ')) continue;
            if (i > last + 1) b.Append("…\n");
            b.Append($"{all[i].Sign} {all[i].Line}".TrimEnd()).Append('\n');
            last = i;
        }
        if (last >= 0 && last < all.Count - 1) b.Append('…');
        return b.ToString().TrimEnd('\n');
    }
}
