using System.Text;

namespace SixSeven.Scripting.Binding;

/// <summary>Finds what somebody may have meant.</summary>
internal static class Near
{
    public static string Short(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

    /// <summary>The text as the beginning of a sentence.</summary>
    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>" Did you mean name or names?", or nothing when nothing is like it.</summary>
    public static string Suggest(string name, IEnumerable<string> known)
    {
        var best = Like(name, known, 3).ToList();
        return best.Count == 0 ? "" : $" Did you mean {string.Join(" or ", best)}?";
    }

    public static IEnumerable<string> Like(string name, IEnumerable<string> known, int count)
    {
        var wanted = name.ToUpperInvariant();
        return known.Distinct().Select(k => (Name: k, Upper: k.ToUpperInvariant()))
            .Select(k => (k.Name, Distance: k.Upper.Length > 2 && wanted.Length > 2 && (k.Upper.Contains(wanted, StringComparison.Ordinal) || wanted.Contains(k.Upper, StringComparison.Ordinal)) ? 1 : Distance(wanted, k.Upper)))
            .Where(k => k.Distance <= Math.Max(1, wanted.Length / 3)).OrderBy(k => k.Distance).Take(count).Select(k => k.Name);
    }

    /// <summary>How many letters have to be changed, added, left out or swapped with the next.</summary>
    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 8) return int.MaxValue;
        int[] last = [], row = [.. Enumerable.Range(0, b.Length + 1)];
        for (var i = 1; i <= a.Length; i++)
        {
            var next = new int[b.Length + 1];
            next[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                next[j] = Math.Min(Math.Min(row[j], next[j - 1]) + 1, row[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) next[j] = Math.Min(next[j], last[j - 2] + 1);
            }
            (last, row) = (row, next);
        }
        return row[^1];
    }

    /// <summary>A list for a message: the first ones, and how many more there are.</summary>
    public static string Some(IEnumerable<string> all, int count = 6)
    {
        var list = all.ToList();
        var to = new StringBuilder(string.Join(", ", list.Take(count)));
        return list.Count > count ? to.Append(" and ").Append(list.Count - count).Append(" more").ToString() : to.ToString();
    }
}
