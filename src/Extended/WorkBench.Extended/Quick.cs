using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace WorkBench.Extended;

/// <summary>One line of a <see cref="QuickMenu"/>: something to go to, or something to do.</summary>
public sealed class QuickLine
{
    public QuickLine(string name, Action? act = null) => (Name, Act) = (name, act);

    public string Name { get; }
    public ImageSource? Icon { get; set; }
    /// <summary>Pale text behind the name, such as where the thing is.</summary>
    public string? Details { get; set; }
    /// <summary>What stands at the right end: the keys that do the same, or what kind of thing it is.</summary>
    public string? Note { get; set; }
    /// <summary>Other words that it is found by. They are not shown.</summary>
    public string? Also { get; set; }
    /// <summary>What Enter does. Without it Enter goes on to <see cref="Next"/>.</summary>
    public Action? Act { get; set; }
    /// <summary>Makes the step that follows: what has to be chosen next, or what else can be done with this thing.</summary>
    public Func<QuickStep>? Next { get; set; }
    /// <summary>Why it cannot be done now. The line is pale then, and Enter does nothing.</summary>
    public string? Off { get; set; }
    /// <summary>The line only tells something, such as why there is nothing to choose. All of it is there to be read, however long it is, and nobody can choose it.</summary>
    public bool IsText { get; set; }
    /// <summary>Shows what it would be like as soon as the line is chosen, before Enter. <see cref="QuickStep.Left"/> takes it back.</summary>
    public Action? Preview { get; set; }

    internal Words Words => new(Name, (Also, 0.8), (Details, 0.6));
}

/// <summary>When the lines of a group are there.</summary>
public enum QuickWhen
{
    Always,
    /// <summary>Only when something is typed that fits them. This is for what there is very much of.</summary>
    Typed,
    /// <summary>Only as long as nothing is typed.</summary>
    Empty,
    /// <summary>Only when no other line fits what is typed.</summary>
    Nothing
}

/// <summary>Lines of one kind, with a heading.</summary>
public sealed class QuickGroup
{
    private readonly Func<int, QuickLine>? _line;
    private readonly QuickLine[]? _few;

    /// <summary>Very many things. Only their words are looked at, and a line is made for one when it is seen.</summary>
    /// <param name="things">They are read by another thread, so nobody may change this list. After a change give another one, and call <see cref="QuickMenu.Refresh"/>.</param>
    public QuickGroup(string name, IReadOnlyList<Words> things, Func<int, QuickLine> line) => (Name, Things, _line) = (name, things, line);

    /// <summary>A few lines, found by their name, their details and the other words for them.</summary>
    public QuickGroup(string name, IEnumerable<QuickLine> lines)
    {
        var all = _few = lines.ToArray();
        (Name, Things, _line) = (name, all.Select(l => l.Words).ToArray(), i => all[i]);
    }

    /// <summary>
    /// Lines that are made of the typed text itself, such as "New room “Cellar”". They stand among the other groups as if they fitted
    /// as well as <see cref="Weight"/> says: with 1 before all others, and with 0 after them.
    /// </summary>
    public QuickGroup(string name, Func<string, IEnumerable<QuickLine>> lines) => (Name, Things, Made) = (name, Array.Empty<Words>(), lines);

    /// <summary>The heading. A group without a name has none.</summary>
    public string Name { get; }
    /// <summary>What Enter does with one of them, in a word or two for the line with the keys.</summary>
    public string Does { get; set; } = "open";
    /// <summary>How much this kind counts against the others: 1 is usual, and less for what there is very much of.</summary>
    public double Weight { get; set; } = 1;
    /// <summary>What a thing gets on top of how well it fits, by its number: up to 0.2 for what is used often, and less than 0 for what cannot be done. Another thread asks for it.</summary>
    public Func<int, double>? Lift { get; set; }
    public QuickWhen When { get; set; }
    /// <summary>How many lines are shown as long as there are other groups. The heading leads to the rest.</summary>
    public int Most { get; set; } = 5;
    /// <summary>The line that holds now, by its number, such as the theme that is on. The step begins with this one and not with its first.</summary>
    public int Now { get; set; } = -1;

    internal IReadOnlyList<Words> Things { get; }
    internal Func<string, IEnumerable<QuickLine>>? Made { get; }
    internal QuickLine LineOf(int thing) => _line!(thing);
    /// <summary>Of very many things no line is made only to know that.</summary>
    internal bool IsText(int thing) => _few?[thing].IsText == true;
}

/// <summary>One question of a <see cref="QuickMenu"/>, and the lines that answer it.</summary>
public sealed class QuickStep
{
    private readonly Func<IEnumerable<QuickGroup>> _groups;

    /// <param name="name">Stands before the text, so one sees what the field is for now. The step that everything begins with needs none.</param>
    /// <param name="groups">Asked when the step is opened, and again by <see cref="QuickMenu.Refresh"/>.</param>
    public QuickStep(string name, Func<IEnumerable<QuickGroup>> groups) => (Name, _groups) = (name, groups);
    public QuickStep(string name, params QuickGroup[] groups) : this(name, () => groups) { }

    public string Name { get; }
    /// <summary>Stands in the field as long as it is empty.</summary>
    public string Hint { get; set; } = "";
    /// <summary>What is in the field when the step begins. It is marked, so typing takes its place.</summary>
    public string Text { get; set; } = "";
    /// <summary>What else can be typed here, for the line with the keys.</summary>
    public string? Help { get; set; }
    /// <summary>Takes the part out of the typed text that is searched for, when there is more in it: "dim" of "3x dim".</summary>
    public Func<string, string>? Reads { get; set; }
    /// <summary>Called when the step goes and none of its lines was taken: puts back what <see cref="QuickLine.Preview"/> has changed.</summary>
    public Action? Left { get; set; }

    internal IReadOnlyList<QuickGroup> Ask() => _groups().ToArray();
}
