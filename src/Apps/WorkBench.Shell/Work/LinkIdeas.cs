using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

/// <summary>
/// The group address that a group object probably belongs to, and the other way round. Mostly the addresses are there before the
/// devices, with names such as "Kitchen, ceiling light", or the channels of a device are linked one after the other.
/// </summary>
internal static class LinkIdeas
{
    /// <summary>What a word counts that both have. A function such as "Switch" alone says nothing: half of all addresses have it.</summary>
    private const int Own = 3, Around = 1, Enough = 3;

    /// <param name="fitting">The addresses that the objects can be linked with, and are not yet.</param>
    /// <param name="words">The words of each of them.</param>
    /// <param name="last">The address that was linked before this one.</param>
    /// <param name="recent">Those that were linked before, the last one first.</param>
    public static IReadOnlyList<GroupAddress> For(IReadOnlyList<ComObjectInstanceRef> objects, IReadOnlyList<GroupAddress> fitting, IReadOnlyList<Words> words, GroupAddress? last, IEnumerable<GroupAddress> recent, int most)
    {
        var wanted = new Dictionary<string, int>();
        foreach (var o in objects)
        {
            Add(wanted, o.Description, Own);
            Add(wanted, Workbench.NameFor(o), Around);
            var d = o.Parent;
            Add(wanted, d.Description, Own);
            Add(wanted, d.Name, Own);
            // The room of the device says much, and the house nearly nothing.
            for (var (part, score) = (d.Building, Own); part != null; (part, score) = (part.ParentBuildingPart, Around)) Add(wanted, part.Name, score);
        }
        // The next one after the last, when nobody has it yet: so one goes on with the next channel.
        var next = last == null ? null : fitting.Where(g => g.Address > last.Address && g.Parent == last.Parent).MinBy(g => g.Address);
        if (next is { IsConnected: true }) next = null;
        var alike = Best(fitting.Select((g, i) => (g, ScoreOf(wanted, words[i]), g.IsConnected)), 3);
        var there = fitting.ToHashSet();
        return [.. new[] { next }.OfType<GroupAddress>().Concat(alike).Concat(recent.Where(there.Contains)).Distinct().Take(most)];
    }

    /// <param name="fitting">The objects that it can be linked with, and is not yet, each with its words and those of its device.</param>
    public static IReadOnlyList<ComObjectInstanceRef> For(GroupAddress address, IReadOnlyList<(ComObjectInstanceRef Object, Words Words, Words? Device)> fitting, int most)
    {
        var wanted = new Dictionary<string, int>();
        Add(wanted, address.Name, Own);
        Add(wanted, address.Description, Own);
        for (var range = address.Parent; range != null; range = range.ParentRange) Add(wanted, range.Name, Around);
        return Best(fitting.Select(f => (f.Object, ScoreOf(wanted, f.Words, f.Device), f.Object.Connectors.Count > 0)), most);
    }

    /// <summary>Those that have enough in common. One that has no link yet waits for one, so it comes first.</summary>
    private static IReadOnlyList<T> Best<T>(IEnumerable<(T Thing, int Score, bool IsLinked)> all, int most) =>
        [.. all.Where(a => a.Score >= Enough).OrderByDescending(a => a.Score * 2 + (a.IsLinked ? 0 : 1)).Take(most).Select(a => a.Thing)];

    private static int ScoreOf(Dictionary<string, int> wanted, Words words, Words? more = null)
    {
        var score = 0;
        foreach (var (word, counts) in wanted) if (Has(words, word) || more != null && Has(more, word)) score += counts;
        return score;
    }

    /// <summary>Takes the words of a text that say something. "1" and "of" do not.</summary>
    private static void Add(Dictionary<string, int> to, string? text, int score)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (var word in new Words(text).Plain.Split([' ', ',', '.', ';', ':', '/', '-', '_', '(', ')', '+', '\n'], StringSplitOptions.RemoveEmptyEntries))
            if (word.Length > 2 && !word.All(char.IsDigit)) to[word] = Math.Max(to.GetValueOrDefault(word), score);
    }

    /// <summary>A word of the name, or its beginning: "kitch" is in "Kitchen", and "all" is not in "Hall".</summary>
    private static bool Has(Words words, string word)
    {
        for (var at = words.Plain.IndexOf(word, StringComparison.Ordinal); at >= 0; at = words.Plain.IndexOf(word, at + 1, StringComparison.Ordinal)) if (words.IsStart(at)) return true;
        return false;
    }
}
