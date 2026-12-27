using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using SixSeven.Tui;
using WorkBench.Extended;
using Key = SixSeven.Tui.Key;

namespace SixSeven.Terminal.Tests;

/// <summary>Our own library has a form of its own for some elements in a terminal.</summary>
public class Library(Terminal terminal)
{
    [Fact]
    public void TheQuickMenuHasARowForEachLine()
    {
        var (taken, menu) = ("", (QuickMenu)null!);
        var was = terminal.Get(() => Looks.InCells);
        var w = terminal.Show(() =>
        {
            Looks.InCells = true;
            menu = new();
            return new Grid { Children = { new TextBlock { Text = "What is below", VerticalAlignment = VerticalAlignment.Bottom }, menu } };
        });
        try
        {
            var before = InkOf("What is below");
            terminal.Do(() => menu.Open(new("",
                new("Fruit", [new QuickLine("Apple", () => taken = "Apple") { Icon = Icons.Add, Details = "red" }, new QuickLine("Pear", () => taken = "Pear") { Next = () => new("Pear", new QuickGroup("Kinds", [new QuickLine("Conference")])) }]),
                new("Trees", [new QuickLine("Oak", () => taken = "Oak") { Note = "old" }])) { Hint = "What do you want" }));
            var rows = terminal.Until("What do you want");
            var top = Array.FindIndex(rows, r => r.Contains("What do you want"));
            // Icons are letters. A free row stands before each heading, and everything else is one row high.
            Assert.Equal(["Fruit", "+  Apple red", "Pear", "", "Trees", "Oak"], rows.Skip(top + 2).Take(6).Select(r => r.Replace("old", "").Trim(' ', '›')));
            Assert.EndsWith("›", rows[top + 4].TrimEnd());
            Assert.EndsWith("old", rows[top + 7].TrimEnd());
            Assert.Equal("↑ ↓ select   Enter open   Esc close", rows[top + 9].Trim());
            // What is below is still seen, but it stands back.
            Assert.True(InkOf("What is below") < before / 2);

            terminal.Press(Key.Down);
            terminal.Press(Key.Right);
            terminal.Until("Conference");
            terminal.Press(Key.Escape);
            terminal.Until("Apple");
            terminal.Press(Key.Enter);
            terminal.Gone("Apple");
            Assert.Equal("Pear", terminal.Get(() => taken));

            terminal.Do(() => menu.Open(new("", new QuickGroup("", [new QuickLine("Apple", () => taken = "Apple"), new QuickLine("Oak", () => taken = "Oak")]))));
            terminal.Click("Oak");
            terminal.Gone("Apple");
            Assert.Equal("Oak", terminal.Get(() => taken));
        }
        finally
        {
            // The other tests have the same program, and it may have been like this before.
            terminal.Do(() => Looks.InCells = was);
            terminal.Close(w);
        }
    }

    /// <summary>An app says which letter stands for an icon that it has drawn itself.</summary>
    [Fact]
    public void AnIconOfAnAppIsItsLetter()
    {
        var was = terminal.Get(() => Looks.InCells);
        var w = terminal.Show(() =>
        {
            Looks.InCells = true;
            static StackPanel Row(System.Windows.Media.ImageSource icon, string text) => new() { Orientation = Orientation.Horizontal, Children = { new Glyph { Source = icon }, new TextBlock { Text = text } } };
            return new StackPanel { Children = { Row(Icons.Draw("M2,11 L8,5 L14,11", null, "▲"), "Brighter"), Row(Icons.Draw("M2,5 L8,11 L14,5"), "Darker") } };
        });
        try
        {
            var rows = terminal.Until("Darker");
            Assert.Equal(["▲Brighter", "•Darker"], rows.Where(r => r.Contains("er")).Select(r => r.Replace(" ", "")));
        }
        finally
        {
            terminal.Do(() => Looks.InCells = was);
            terminal.Close(w);
        }
    }

    /// <summary>The keyboard goes to the button of a notice and then back to where it was.</summary>
    [Fact]
    public void ANoticeIsARowWithItsButtons()
    {
        var (said, bar, box) = ("", (NoticeBar)null!, (TextBox)null!);
        var was = terminal.Get(() => Looks.InCells);
        var w = terminal.Show(() =>
        {
            Looks.InCells = true;
            (bar, box) = (new() { Notices = [] }, new() { Text = "Hall" });
            DockPanel.SetDock(bar, Dock.Bottom);
            return new DockPanel { Children = { bar, box } };
        });
        try
        {
            terminal.Click("Hall");
            // The notice is drawn before the click is heard, and a late click would take the keyboard away from it again.
            terminal.Until(_ => terminal.Get(() => box.IsKeyboardFocused), "The keyboard in the box");
            terminal.Do(() => bar.Notices!.Tell(new("Anna has set the name too.", new NoticeAction("Take Theirs", () => said = "theirs"))));
            Assert.Contains("Take Theirs", terminal.Until("Anna has set").Single(r => r.Contains("Anna has set")));
            Assert.True(terminal.Get(() => bar.Reach()));
            terminal.Press(Key.Enter);
            terminal.Gone("Take Theirs");
            Assert.Equal(("theirs", true), terminal.Get(() => (said, box.IsKeyboardFocused)));

            // The oldest are only counted.
            terminal.Do(() => { for (var i = 1; i <= 6; i++) bar.Notices!.Tell(new($"Number {i}")); });
            var rows = terminal.Until("3 More");
            Assert.Equal(["6", "5", "4"], rows.Where(r => r.Contains("Number ")).Select(r => r[(r.IndexOf("Number ", StringComparison.Ordinal) + 7)..].Trim()[..1]));
            terminal.Click("3 More");
            terminal.Until("Number 1");
            terminal.Click("Close All");
            terminal.Gone("Number");
        }
        finally
        {
            // The other tests have the same program, and it may have been like this before.
            terminal.Do(() => Looks.InCells = was);
            terminal.Close(w);
        }
    }

    /// <summary>What comes into a table is seen whole, also when it is longer than the heading of its column, and when the column stands at the end.</summary>
    [Fact]
    public void ATableShowsWholeCells()
    {
        var was = terminal.Get(() => Looks.InCells);
        var rows = new ObservableCollection<string[]>();
        var w = terminal.Show(() =>
        {
            Looks.InCells = true;
            static DataGridTextColumn Column(string name, int at, DataGridLength width) => new() { Header = name, Binding = new Binding($"[{at}]"), Width = width };
            return new TableGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = rows,
                Columns = { Column("Time", 0, DataGridLength.SizeToCells), Column("To", 1, DataGridLength.SizeToCells), Column("Name", 2, new(1, DataGridLengthUnitType.Star)), Column("Value", 3, DataGridLength.SizeToCells) },
            };
        });
        try
        {
            terminal.Until("Value");
            foreach (var row in new string[][] { ["12:30:15", "1/1/2", "Lamp", "On"], ["12:30:16", "11/7/255", "Blind", "Down one step"] })
            {
                terminal.Do(() => rows.Insert(0, row));
                terminal.Until(r => r.Any(line => row.All(line.Contains)), string.Join(", ", row));
            }
        }
        finally
        {
            terminal.Do(() => Looks.InCells = was);
            terminal.Close(w);
        }
    }

    [Fact]
    public void SpaceWithCtrlIsAKeyAndNoLetter()
    {
        var pressed = "";
        var box = (TextBox)null!;
        var w = terminal.Show(() =>
        {
            box = new() { Text = "Hall" };
            box.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Space) pressed += Keyboard.Modifiers; };
            return box;
        });
        terminal.Click("Hall");
        terminal.Screen.Send(new KeyEvent(Key.Char, " ", KeyMods.Ctrl));
        terminal.Press(Key.End);
        terminal.Type("s");
        terminal.Until("Halls");
        Assert.Equal(("Control", "Halls"), terminal.Get(() => (pressed, box.Text)));
        terminal.Close(w);
    }

    private double InkOf(string text)
    {
        var (x, y) = terminal.Find(text);
        return Shades.Luminance(terminal.Screen.Canvas[x, y].Style.Fg);
    }
}
