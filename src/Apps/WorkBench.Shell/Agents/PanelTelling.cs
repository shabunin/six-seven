using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace SixSeven.Host;

/// <summary>What an agent has been told of the windows of an app: first all of it, and afterwards only what has changed.</summary>
internal sealed class PanelTelling(PanelIds ids)
{
    /// <summary>More than that is told only when it is asked for.</summary>
    internal const int MostLetters = 6000;
    /// <summary>In longer lists nobody looks which rows are new.</summary>
    private const int MostItems = 5000;

    private sealed class Known(PanelPage page)
    {
        public string Name { get; } = page.ToString();
        public bool IsPopup { get; } = page.IsPopup;
        public Dictionary<int, string> Lines { get; } = [];
        /// <summary>What was in the lists. A row that only comes into view is no news.</summary>
        public Dictionary<ItemsControl, HashSet<object>> Items { get; set; } = [];
    }
    private readonly Dictionary<HwndSource, Known> _known = [];

    /// <summary>All that is to be seen.</summary>
    /// <param name="after">Only what comes after the thing with this number. 0 for all.</param>
    public string All(IReadOnlyList<PanelPage> pages, int after = 0)
    {
        var text = new Text();
        foreach (var page in pages)
        {
            var lines = page.Lines.ToList();
            if (after > 0)
            {
                var at = lines.FindIndex(l => l.Id == after);
                if (at < 0) continue;
                (lines, after) = (lines[(at + 1)..], 0);
            }
            else Head(text, page, pages);
            foreach (var l in lines) text.Add(l);
        }
        Keep(pages);
        return text.ToString();
    }

    /// <summary>What is different now from what was told before. Empty when nothing is.</summary>
    public string Changes(IReadOnlyList<PanelPage> pages)
    {
        var text = new Text();
        foreach (var (source, its) in _known.ToList())
        {
            if (source is { IsDisposed: false, RootVisual: UIElement { IsVisible: true } }) continue;
            _known.Remove(source);
            if (!its.IsPopup) text.Add($"{its.Name} is closed.");
        }
        foreach (var page in pages)
        {
            var lines = page.Lines.ToList();
            if (!_known.TryGetValue(page.Source, out var known))
            {
                Head(text, page, pages);
                foreach (var l in lines) text.Add(l);
                continue;
            }
            var news = ItsThread.On(page.Source, () => lines.Where(l => !IsKnown(l, known)).ToList()) ?? lines;
            var now = lines.Select(l => l.Id).ToHashSet();
            var gone = known.Lines.Where(l => !now.Contains(l.Key) && !ids.IsScrolledAway(l.Key)).ToList();
            if (news.Count == 0 && gone.Count == 0) continue;
            // Another page has come up in it. All of it is told then, so that nobody has to put it together.
            var isOther = news.Count >= 8 && news.Count > lines.Count * 0.6;
            if (isOther) { news = lines; text.Add($"{page} is another one now:"); }
            else if (pages.Count > 1 || !page.IsPanel) text.Add($"{page}:");
            foreach (var l in news) text.Add(l);
            if (!isOther) text.Add(Gone(gone, now));
            foreach (var g in gone) known.Lines.Remove(g.Key);
        }
        Keep(pages);
        return text.ToString();
    }

    private static void Head(Text text, PanelPage page, IReadOnlyList<PanelPage> pages)
    {
        // The panel alone needs no heading.
        if (page.IsPanel) { if (pages.Count > 1) text.Add($"{page}:"); return; }
        text.Add($"{page}{(!page.IsPopup && !pages.Any(p => p.IsPanel) ? ", to be answered before the app goes on" : "")}:");
    }

    private static bool IsKnown(PanelThing line, Known known) => known.Lines.TryGetValue(line.Id, out var told) ? told == line.Same
        : line is { Kind: "row", List.Element: ItemsControl list } && known.Items.TryGetValue(list, out var items) && items.Contains(list.ItemContainerGenerator.ItemFromContainer(line.Element));

    private void Keep(IReadOnlyList<PanelPage> pages)
    {
        foreach (var page in pages)
        {
            if (!_known.TryGetValue(page.Source, out var known)) _known[page.Source] = known = new(page);
            foreach (var l in page.Lines) known.Lines[l.Id] = l.Same;
            known.Items = ItsThread.On(page.Source, () => page.Things.Where(t => t is { Kind: "list", Count: <= MostItems, Element: ItemsControl }).DistinctBy(t => t.Element)
                .ToDictionary(t => (ItemsControl)t.Element, t => ((ItemsControl)t.Element).Items.Cast<object>().ToHashSet())) ?? known.Items;
        }
    }

    /// <summary>The numbers of what is gone, those that follow each other as one, and a few of the texts.</summary>
    private static string Gone(List<KeyValuePair<int, string>> gone, HashSet<int> now)
    {
        var parts = new List<string>();
        foreach (var id in gone.Select(g => g.Key).Where(id => id > 0).Order())
        {
            if (parts.Count > 0 && parts[^1].Split(' ') is var last && int.Parse(last[^1]) is var before && !Enumerable.Range(before, id - before).Any(now.Contains)) parts[^1] = $"{last[0]} to {id}";
            else parts.Add($"{id}");
        }
        const int most = 5;
        var texts = gone.Where(g => g.Key < 0).Select(g => g.Value[2..]).ToList();
        parts.AddRange(texts.Take(most).Select(t => $"\"{(t.Length > 60 ? t[..60] + "…" : t)}\""));
        if (texts.Count > most) parts.Add($"{texts.Count - most} more texts");
        return parts.Count == 0 ? "" : $"Gone: {string.Join(", ", parts)}";
    }

    /// <summary>Lines, up to as many letters as may be told at once.</summary>
    private sealed class Text
    {
        private readonly StringBuilder _all = new();
        private int _last, _more;

        public void Add(string line) { if (line.Length > 0 && _more == 0) _all.Append(line).Append('\n'); }
        public void Add(PanelThing line)
        {
            var text = line.Line;
            // It goes on behind something with a number, for nothing else can be named.
            if (_more > 0 || _last > 0 && _all.Length + text.Length > MostLetters) { _more++; return; }
            _all.Append(text).Append('\n');
            if (line.Id > 0) _last = line.Id;
        }
        public override string ToString() => $"{_all}{(_more > 0 ? $"- {_more} more, read \"after {_last}\"" : "")}".TrimEnd('\n');
    }
}
