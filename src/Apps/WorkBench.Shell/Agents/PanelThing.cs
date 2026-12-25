using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace SixSeven.Host;

/// <summary>One thing that is to be seen in a window of an app: a button, a field, the row of a list, a text.</summary>
internal sealed class PanelThing
{
    public required DependencyObject Element { get; init; }
    /// <summary>What it is, in one or two words.</summary>
    public required string Kind { get; init; }
    /// <summary>The number by which an agent calls it. Below zero for what can only be read.</summary>
    public int Id { get; set; }
    /// <summary>What a person calls it, from its own words or from those that stand beside it.</summary>
    public string Name { get; set; } = "";
    /// <summary>Nobody sees the name: it is the one that the app has for it inside.</summary>
    public bool IsInner { get; set; }
    public string? Value { get; set; }
    /// <summary>What stands in brackets after it: that it is on, open, chosen or cannot be used.</summary>
    public List<string> Notes { get; } = [];
    public bool IsEnabled { get; init; } = true;
    /// <summary>Only a person may do something with it: a password, or the terms of a maker.</summary>
    public bool IsForUser { get; set; }
    /// <summary>Where it is in its window.</summary>
    public Rect Place { get; init; }
    /// <summary>The line of a list or a tree that it lies in, and in which column.</summary>
    public PanelThing? Row { get; init; }
    public int Column { get; init; }
    /// <summary>For a line: what stands in it. How far it is indented in a tree.</summary>
    public List<PanelThing> Parts { get; } = [];
    public int Level { get; init; }
    /// <summary>For a line: the list that it belongs to.</summary>
    public PanelThing? List { get; init; }

    // For a list.
    /// <summary>What stands over its columns, if it has some.</summary>
    public IReadOnlyList<string> Heads { get; init; } = [];
    public int Count { get; init; }
    /// <summary>Which of its rows are told, counted from one.</summary>
    public int First { get; set; }
    public int Last { get; set; }

    /// <summary>It gives another thing its name, so it does not have to be told once more.</summary>
    public bool IsLabel { get; set; }
    /// <summary>What a tooltip says about it.</summary>
    public string Tip { get; init; } = "";

    public bool IsText => Kind is "text" or "picture" or "drawing" or "progress" or "web page";
    public bool IsLine => Kind is "row" or "branch";

    /// <summary>Its line in what an agent reads.</summary>
    public string Line => Write(true);
    /// <summary>The same without what changes when somebody only scrolls.</summary>
    public string Same => Write(false);

    private string Named => Name.Length == 0 ? "" : IsInner ? $" ({Name})" : $" \"{Name}\"";
    private string Noted => Notes.Count == 0 ? "" : $" ({string.Join(", ", Notes)})";

    private string Write(bool hasRange) => Kind switch
    {
        "text" => "- " + Words,
        "picture" or "drawing" or "progress" or "web page" => $"- {Words}",
        "list" => $"{Id} list{Named}, {(Count == 0 ? "no rows" : Count == 1 ? "1 row" : $"{Count} rows")}{(hasRange && First > 0 && (First > 1 || Last < Count) ? $", {First} to {Last} here" : "")}{(Heads.Count > 0 ? ": " + string.Join(" | ", Heads) : "")}{Noted}",
        "row" => $"{Id} row{(Cells is { Length: > 0 } cells ? " " + cells : "")}{Noted}",
        "branch" => $"{new string(' ', 2 * Level)}{Id} branch{Named}{Noted}{string.Concat(Parts.Where(p => p is { IsText: false, IsLabel: false }).Select(p => $" | {p.Within}"))}",
        _ => $"{Id} {Kind}{Named}{(Value != null ? $" = {Value}" : "")}{Noted}",
    };

    /// <summary>For what can only be read: what it says.</summary>
    private string Words => Kind switch
    {
        "text" => Name.Length > 0 ? $"{Name}: {Value}" : Value ?? "",
        "progress" => $"progress{(IsInner ? "" : Named)} {Value}",
        "drawing" when Value != null => $"drawing{Named}: {Value}",
        _ => $"{Kind}{Named}",
    };

    /// <summary>How it is told in the middle of a row. Over a column its name stands already.</summary>
    private string Within => IsText ? Kind == "picture" ? $"({Name})" : Words : List == null && Row?.List?.Heads.ElementAtOrDefault(Column) == Name ? $"{Id} {Kind}{(Value != null ? $" = {Value}" : "")}{Noted}" : Line;

    /// <summary>For a row: its cells, or what else stands in it.</summary>
    private string Cells => List is { Heads.Count: > 0 and var columns }
        ? string.Join(" | ", Enumerable.Range(0, columns).Select(i => string.Join(' ', Parts.Where(p => p.Column == i && !p.IsLabel).Select(p => p.Within)) is { Length: > 0 } cell ? cell : "-"))
        : string.Join(" | ", Parts.Where(p => !p.IsLabel).Select(p => p.Within).Where(w => w.Length > 0));

    /// <summary>All words that stand in a line.</summary>
    public string Said => Name.Length > 0 ? Name : string.Join(' ', Parts.Where(p => p.Kind == "text").Select(p => p.Value));

    /// <summary>Whether somebody means this one who says these words.</summary>
    public bool Is(string words) => !IsInner && IsSame(Name, words) || Kind == "row" && Parts.Any(p => p.Kind == "text" && IsSame(p.Value ?? "", words));
    /// <summary>The same words, whoever writes them: no matter how large the letters are, or whether dots or a colon follow.</summary>
    internal static bool IsSame(string a, string b) => string.Equals(Bare(a), Bare(b), StringComparison.CurrentCultureIgnoreCase);
    private static string Bare(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('…', '.', ':', ' ');
}

/// <summary>What is to be seen in one window of an app.</summary>
/// <param name="Source">The window.</param>
/// <param name="Title">What stands over it.</param>
internal sealed record PanelPage(HwndSource Source, string Title, IReadOnlyList<PanelThing> Things)
{
    /// <summary>What has a line of its own. All others stand in one of these.</summary>
    public IEnumerable<PanelThing> Lines => Things.Where(t => t is { Row: null, IsLabel: false } || t.IsLine);
    /// <summary>It is the panel of the app itself, which fills the whole view.</summary>
    public bool IsPanel { get; init; }
    /// <summary>It is a menu or the choices of a box, and goes away with a press beside it.</summary>
    public bool IsPopup { get; init; }

    public override string ToString() => IsPanel ? "The panel" : IsPopup ? Title : Title.Length > 0 ? $"Window \"{Title}\"" : "Window without a title";
}
