using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Quick = WorkBench.Extended.QuickMenu;

namespace SixSeven.Host.Tests;

// The quick menu of the library, with lines that are made up.
public sealed partial class WindowTests
{
    private const int UpKey = 0x26, PageUpKey = 0x21, PageDownKey = 0x22, BackKey = 8;

    /// <summary>What is seen: the headings with a colon, and the chosen line with a star.</summary>
    private static string[] LinesOf(Quick q)
    {
        q.Finish();
        return [.. q.Rows.Select(r => (r == q.Chosen ? "*" : "") + (r.IsHead ? $"{r.Head}:{(r.All > 0 ? $" all {r.All}" : "")}" : r.Line!.Name))];
    }

    private static string ChosenOf(Quick q) { q.Finish(); return q.Chosen?.Line?.Name ?? q.Chosen?.Head + ":"; }

    /// <summary>A field over a page with a button and a text box, which has the keyboard.</summary>
    private static void OverPage(Action<Quick, TextBox, List<string>> test)
    {
        var (quick, box, done) = (new Quick(), new TextBox { Text = "a page", Width = 200, HorizontalAlignment = HorizontalAlignment.Left }, new List<string>());
        Beside(new Grid { Children = { new StackPanel { Children = { box, new Button { Content = "A button" } } }, quick } }, 800, 600, w =>
        {
            w.Activate();
            box.Focus();
            Settle();
            Assert.Equal(Visibility.Collapsed, quick.Visibility);
            test(quick, box, done);
        });
    }

    private static readonly string[] Fruit = ["Apple", "Apricot", "Banana", "Blackberry", "Blueberry", "Cherry", "Grape", "Lemon", "Lime", "Mango", "Melon", "Orange", "Papaya", "Peach", "Pear", "Pineapple", "Plum"];

    private static QuickStep Shop(List<string> done)
    {
        QuickStep More(string fruit) => new(fruit, new QuickGroup("What to do", [new QuickLine("Eat", () => done.Add($"eat {fruit}")), new QuickLine("Peel", () => done.Add($"peel {fruit}")), new QuickLine("Throw away") { Off = "It is too good for that" }]) { Does = "do it" }) { Hint = "What to do with it" };
        return new("", () =>
        [
            new("Used last", [new QuickLine("Banana again", () => done.Add("again"))]) { When = QuickWhen.Empty },
            new("Tools", [new QuickLine("Knife", () => done.Add("knife")) { Details = "sharp", Note = "Ctrl+K" }, new QuickLine("Spoon", () => done.Add("spoon")) { Also = "ladle" }, new QuickLine("Pick a colour") { Next = () => new("Colour", new QuickGroup("Colours", [new QuickLine("Red", () => done.Add("red")), new QuickLine("Green", () => done.Add("green"))])) }]),
            new("Fruit", [.. Fruit.Select(f => new Words(f))], i => new(Fruit[i], () => done.Add(Fruit[i])) { Next = () => More(Fruit[i]) }) { When = QuickWhen.Typed },
            new("New", t => t.StartsWith("new ", StringComparison.Ordinal) ? [new($"Plant “{t[4..]}”", () => done.Add($"plant {t[4..]}"))] : []) { Weight = 1.5, Does = "plant it" },
            new("Elsewhere", t => [new($"Ask the market for “{t}”", () => done.Add($"ask {t}"))]) { When = QuickWhen.Nothing }
        ]) { Hint = "Find anything", Help = "" };
    }

    [Fact]
    public void Quick_lines_that_only_tell_something_are_read_and_not_chosen() => With(() => OverPage((quick, box, done) =>
    {
        const string why = "The market is closed today, for there was nothing to sell. It opens again tomorrow in the morning, and then there will be apples, pears and a few other things.";
        var isOpen = false;
        quick.Open(new("Market", () => [new("", _ => isOpen ? [new("Apple", () => done.Add("apple"))]
            : [new(why) { IsText = true }, new("Wait", () => done.Add("wait")) { Icon = Icons.Refresh }, new("Go home", () => done.Add("home"))])]));
        Settle();
        Assert.Equal([why, "*Wait", "Go home"], LinesOf(quick));
        // All of it is there, in several lines, and it is not pale.
        TextBlock Shown(string text) => Below(quick).OfType<TextBlock>().Single(t => t.Text == text);
        Assert.True(Shown(why).ActualHeight > 1.8 * Shown("Wait").ActualHeight);
        Assert.Equal($"{Shown("Wait").Foreground}", $"{Shown(why).Foreground}");
        CaptureDemo(Window.GetWindow(quick), "quick-text");
        // Neither the keys nor the mouse get to it.
        foreach (var (key, name) in new[] { (UpKey, "Go home"), (DownKey, "Wait"), (DownKey, "Go home"), (PageUpKey, "Wait"), (PageDownKey, "Go home") })
        {
            Press(key);
            Assert.Equal(name, ChosenOf(quick));
        }
        Click(Shown(why));
        Settle();
        Assert.Equal((true, "Go home"), (quick.IsOpen, ChosenOf(quick)));
        Assert.Empty(done);
        // What takes its place is for Enter.
        quick.Close();
        quick.Open(new("Market", () => [new("", _ => isOpen ? [new("Apple", () => done.Add("apple"))] : [new(why) { IsText = true }])]));
        Settle();
        Assert.Equal([why], LinesOf(quick));
        Assert.Equal("Esc  close", quick.Keys);
        Press(Enter);
        Assert.True(quick.IsOpen);
        isOpen = true;
        quick.Refresh();
        Settle();
        Assert.Equal(["*Apple"], LinesOf(quick));
        Press(Enter);
        Assert.Equal(["apple"], done);
    }));

    [Fact]
    public void Quick_lines_are_found_and_taken_with_the_keys() => With(() => OverPage((quick, box, done) =>
    {
        quick.Open(Shop(done));
        Settle();
        Assert.True(quick.IsOpen && quick.Field.IsKeyboardFocused);
        // What there is very much of comes only when something is typed.
        Assert.Equal(["Used last:", "*Banana again", "Tools:", "Knife", "Spoon", "Pick a colour"], LinesOf(quick));
        Type("ap");
        Settle();
        Assert.Equal(["*Apple", "Apricot", "Grape", "Papaya", "Pineapple"], LinesOf(quick).Where(l => !l.EndsWith(':')));
        CaptureDemo(Window.GetWindow(quick), "quick-typed");
        Press(DownKey);
        Assert.Equal("Apricot", ChosenOf(quick));
        // Over the first line the last one follows.
        Press(UpKey); Press(UpKey);
        Assert.Equal("Pineapple", ChosenOf(quick));
        Press(DownKey);
        Assert.Equal("Apple", ChosenOf(quick));
        Assert.Contains("Enter  open", quick.Keys);
        Assert.Contains("→  more", quick.Keys);
        // Enter counts for what was typed, also when it comes faster than the lines.
        Type("r");
        Press(Enter);
        Assert.Equal(["Apricot"], done);
        Settle();
        Assert.False(quick.IsOpen);
        Assert.Equal(Visibility.Collapsed, quick.Visibility);
        Assert.True(box.IsKeyboardFocused);
        // Other words for a line, and its details.
        quick.Open(Shop(done));
        Type("ladle");
        Assert.Equal("Spoon", ChosenOf(quick));
        Press(A, true);
        Type("sharp");
        Press(Enter);
        Assert.Equal(["Apricot", "knife"], done);
    }));

    [Fact]
    public void Quick_groups_have_headings_that_lead_to_all_lines() => With(() => OverPage((quick, box, done) =>
    {
        quick.Open(Shop(done));
        // One letter fits only where a word begins. It is a good part of a short name, and all others stay in their order.
        Type("p");
        Assert.Equal(["Fruit:", "*Pear", "Plum", "Papaya", "Peach", "Pineapple", "Tools:", "Pick a colour"], LinesOf(quick));
        Press(PageDownKey);
        Assert.Equal("Pick a colour", ChosenOf(quick));
        Press(PageUpKey);
        Assert.Equal("Pear", ChosenOf(quick));
        // With more than five the heading leads on, and the arrows stop at it.
        quick.Open(new("", new QuickGroup("Fruit", [.. Fruit.Select(f => new Words("Fruit " + f))], i => new(Fruit[i], () => done.Add(Fruit[i]))), new QuickGroup("Tools", [new QuickLine("Fruit knife", () => { })])));
        Type("fruit");
        var lines = LinesOf(quick);
        Assert.Equal(["Fruit: all 17", "Tools:"], lines.Where(l => l.Contains(':')));
        Assert.Equal(("*Apple", "Fruit knife", 8), (lines[1], lines[^1], lines.Length));
        Press(UpKey);
        Assert.Equal("Fruit:", ChosenOf(quick));
        Assert.Contains("Enter  show all", quick.Keys);
        Press(Enter);
        Settle();
        Assert.Equal(["", "Fruit"], quick.Steps);
        // What was typed is still there, and a kind that is alone needs no heading.
        Assert.Equal("fruit", quick.Field.Text);
        lines = LinesOf(quick);
        Assert.Equal(("*Apple", 17), (lines[0], lines.Length));
        Press(PageDownKey);
        Assert.Equal(quick.Rows[10], quick.Chosen);
        Press(EscapeKey);
        Assert.Equal("fruit", quick.Field.Text);
        Assert.Equal("Fruit:", ChosenOf(quick));
        Press(EscapeKey);
        Assert.False(quick.IsOpen);
        Assert.Empty(done);
    }));

    [Fact]
    public void Quick_steps_go_on_and_back() => With(() => OverPage((quick, box, done) =>
    {
        quick.Open(Shop(done));
        Type("pea");
        Press(DownKey);
        Assert.Equal("Peach", ChosenOf(quick));
        Press(RightKey);
        Settle();
        Assert.Equal(["", "Peach"], quick.Steps);
        Assert.Equal(["*Eat", "Peel", "Throw away"], LinesOf(quick));
        Assert.Equal(("", "What to do with it"), (quick.Field.Text, ((HintBox)quick.Field).Hint));
        Assert.Contains("Peach", Below(quick).OfType<Chip>().SelectMany(Below).OfType<TextBlock>().Select(t => t.Text));
        CaptureDemo(Window.GetWindow(quick), "quick-step");
        // Backspace deletes letters first, and then the step.
        Type("e");
        Press(BackKey);
        Assert.Equal(2, quick.Steps.Count());
        Press(BackKey);
        Assert.Equal([""], quick.Steps);
        Assert.Equal(("pea", "Peach"), (quick.Field.Text, ChosenOf(quick)));
        // In the first step it only is an empty field.
        Press(TabKey);
        Assert.Equal(["", "Peach"], quick.Steps);
        Chord(TabKey, ShiftKey);
        Assert.Equal([""], quick.Steps);
        // Within the text the arrow moves the caret.
        Press(LeftKey);
        Press(RightKey);
        Assert.Equal([""], quick.Steps);
        Press(RightKey);
        Press(DownKey);
        Press(Enter);
        Assert.Equal(["peel Peach"], done);
        Assert.False(quick.IsOpen);
        // A line that only leads on takes Enter for that.
        quick.Open(Shop(done));
        Type("colour");
        Press(Enter);
        Assert.Equal(["", "Colour"], quick.Steps);
        Type("gr");
        Press(Enter);
        Assert.Equal(["peel Peach", "green"], done);
        // What cannot be done says why, and does nothing.
        quick.Open(Shop(done));
        Type("plum");
        Press(RightKey);
        Type("throw");
        Assert.Equal("Throw away", ChosenOf(quick));
        Settle();
        Assert.Contains("It is too good for that", Below(quick.List).OfType<TextBlock>().Select(t => t.Text));
        Press(Enter);
        Assert.True(quick.IsOpen);
        Assert.Equal(2, done.Count);
    }));

    [Fact]
    public void Quick_stays_open_for_the_next_one() => With(() => OverPage((quick, box, done) =>
    {
        quick.Open(Shop(done));
        Type("cher");
        Press(Enter, true);
        Settle();
        Assert.True(quick.IsOpen && quick.Field.IsKeyboardFocused);
        // The next word takes the place of this one.
        Type("lem");
        Press(Enter, true);
        Press(Enter);
        Assert.Equal(["Cherry", "Lemon", "Lemon"], done);
        Assert.False(quick.IsOpen);
    }));

    [Fact]
    public void Quick_lines_are_made_of_the_text_too() => With(() => OverPage((quick, box, done) =>
    {
        quick.Open(Shop(done));
        Type("new apple");
        Assert.Equal(["New:", "*Plant “apple”"], LinesOf(quick));
        Assert.Contains("Enter  plant it", quick.Keys);
        Press(Enter);
        // When nothing fits it says so, and offers what else there is.
        quick.Open(Shop(done));
        Type("zzz");
        Assert.Equal(["No matches for “zzz”:", "Elsewhere:", "*Ask the market for “zzz”"], LinesOf(quick));
        Press(Enter);
        Assert.Equal(["plant apple", "ask zzz"], done);
        // A count before the text is no part of what is searched.
        var count = 1;
        quick.Open(new("Buy", new QuickGroup("Fruit", [.. Fruit.Select(f => new Words(f))], i => new($"{count} × {Fruit[i]}", () => done.Add($"{count} {Fruit[i]}"))))
        {
            Reads = t => { var parts = t.Split('x', 2); var has = parts.Length == 2 && int.TryParse(parts[0], out count); if (!has) count = 1; return has ? parts[1] : t; }
        });
        Type("3x lem");
        Assert.Equal(["*3 × Lemon"], LinesOf(quick));
        Press(Enter);
        Assert.Equal("3 Lemon", done[^1]);
    }));

    [Fact]
    public void Quick_shows_what_it_would_be_like_and_takes_it_back() => With(() => OverPage((quick, box, done) =>
    {
        QuickStep Colours() => new("Colour", new QuickGroup("Colours", new[] { "Red", "Green", "Blue" }.Select(c => new QuickLine(c, () => done.Add("take " + c)) { Preview = () => done.Add("see " + c) }))) { Left = () => done.Add("back") };
        quick.Open(Colours());
        Settle(200);
        Assert.Equal(["see Red"], done);
        // Who hurries down the list sees only where it ends.
        Press(DownKey); Press(DownKey);
        Settle(200);
        Assert.Equal(["see Red", "see Blue"], done);
        Press(EscapeKey);
        Assert.Equal("back", done[^1]);
        done.Clear();
        quick.Open(Colours());
        Press(DownKey);
        Settle(200);
        Press(Enter);
        Settle(200);
        Assert.Equal(["see Green", "take Green"], done);
    }));

    [Fact]
    public void Quick_does_all_of_it_with_the_mouse() => With(() => OverPage((quick, box, done) =>
    {
        ListBoxItem Line(string name) => Below(quick.List).OfType<ListBoxItem>().Single(i => i.DataContext is QuickRow { Line.Name: var n } && n == name);
        quick.Open(Shop(done));
        Type("pea");
        quick.Finish();
        Settle();
        Click(Line("Pear"));
        Assert.Equal(["Pear"], done);
        Assert.False(quick.IsOpen);
        // The sign at the end goes on, and so does the right button.
        quick.Open(Shop(done));
        Type("pea");
        quick.Finish();
        Settle();
        var sign = Below(Line("Peach")).OfType<Glyph>().Last();
        Click(sign);
        Settle();
        Assert.Equal(["", "Peach"], quick.Steps);
        Click(Below(quick).OfType<ToolButton>().First());
        Settle();
        Assert.Equal([""], quick.Steps);
        Click(Line("Pear"), button: 1);
        Settle();
        Assert.Equal(["", "Pear"], quick.Steps);
        Assert.True(quick.Field.IsKeyboardFocused);
        // A press beside it closes it, and does nothing to what is there.
        ClickAt(box.PointToScreen(new(60, 5)));
        Settle();
        Assert.False(quick.IsOpen);
        Assert.True(box.IsKeyboardFocused);
        Assert.Single(done);
    }));

    [Fact]
    public void Quick_keeps_the_keyboard_and_gives_it_back() => With(() => OverPage((quick, box, done) =>
    {
        quick.Open(Shop(done));
        // Something below wants the keyboard for a reason of its own.
        box.Focus();
        Settle();
        Assert.True(quick.Field.IsKeyboardFocused);
        Press(EscapeKey);
        Settle();
        Assert.True(box.IsKeyboardFocused);
        // What had it is gone meanwhile.
        quick.Open(Shop(done));
        ((Panel)box.Parent).Children.Remove(box);
        Press(EscapeKey);
        Settle();
        Assert.NotNull(Keyboard.FocusedElement);
        Assert.False(quick.IsKeyboardFocusWithin);
        // A second one in the place of the first.
        var closed = 0;
        quick.Closed += (_, _) => closed++;
        quick.Open(Shop(done));
        Type("pea");
        var shop = Shop(done);
        shop.Text = "lemon";
        quick.Open(shop);
        Assert.Equal(("lemon", "Lemon"), (quick.Field.SelectedText, ChosenOf(quick)));
        Assert.Single(quick.Steps);
        quick.Close();
        quick.Close();
        Assert.Equal(1, closed);
    }));

    [Fact]
    public void Quick_finds_in_very_many_things_and_makes_only_the_lines_that_are_seen() => With(() => OverPage((quick, box, done) =>
    {
        var made = new HashSet<int>();
        Words[] many = [.. Enumerable.Range(0, 60_000).Select(i => new Words($"Thing {i}"))];
        quick.Open(new("", new QuickGroup("Things", many, i => { made.Add(i); return new($"Thing {i}", () => done.Add($"{i}")); }) { When = QuickWhen.Typed }));
        Type("thing");
        // The menu looks for them beside the window, and shows them by itself when it is done.
        Until(() => quick.Rows.Count > 0, 2000);
        Assert.Equal(500, quick.Rows.Count);
        Assert.InRange(made.Count, 5, 60);
        Assert.Contains("60", Below(quick).OfType<TextBlock>().Single(t => t.Name == "PART_Count").Text);
        Type(" 4711");
        Press(Enter);
        Assert.Equal(["4711"], done);
    }));
}
