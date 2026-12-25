using System.Windows.Controls.Primitives;
using SixSeven.Core;
using Portable.Windows;
using ScriptStudio;

namespace SixSeven.ScriptStudio.Tests;

/// <summary>Scripts of the project beside the global ones.</summary>
public sealed partial class StudioTests
{
    private const int F2 = 0x71, Delete = 0x2E, Escape = 0x1B;
    private const string NoneInProject = "None yet. They go with the project, and everybody who works on it has them.", NoneGlobal = "None yet. They are your own, for all projects.";
    private ListBox Library => Part<ListBox>("LibraryList");
    private OpenScript Current => (OpenScript)Part<PageTabs>("Tabs").SelectedItem;
    private string Where => (string)Part<Button>("PlaceButton").Content;
    private string InProject => string.Join(", ", ProjectScripts.In(_model.File).Select(s => $"{s.Name}: {s.Code}"));
    /// <summary>What the list shows above the samples.</summary>
    private string Kept => string.Join(" | ", Below(Library).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0).Select(t => t.Text).TakeWhile(t => t != "Samples"));

    /// <summary>Somebody else saves a script of the project.</summary>
    private void Put(string name, string code)
    {
        _model.File.History.Do($"Put {name}", () => ProjectScripts.Put(_model.File, new(name, code, default)));
        Settle();
    }
    private void Undo() { _model.File.History.Undo(); Settle(); }
    private void Redo() { _model.File.History.Redo(); Settle(); }

    private Button Adds(string tip) => Below(Library).OfType<Button>().Single(b => b.IsVisible && (string)b.ToolTip == tip);
    private ListBoxItem Row(string title) => Below(Library).OfType<ListBoxItem>().First(r => r.IsVisible && Below(r).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == title));
    private void Save() { Chord('S', Control); Settle(); }
    private void Choose(UIElement at, string line)
    {
        Click(at, 1, at is ListBoxItem ? 1 : 0);
        Settle();
        Click(line);
        Settle();
    }

    /// <summary>Does something, and tells what was asked meanwhile.</summary>
    private static List<string> Asked(bool isYes, Action work)
    {
        var asked = new List<string>();
        HiddenHost.Answer = text => { asked.Add(text); return isYes ? 1 : 2; };
        try { work(); } finally { HiddenHost.Answer = null; }
        return asked;
    }

    [Fact]
    public void Each_place_has_a_heading_with_a_button() => With("", () =>
    {
        Assert.Equal($"Project Scripts | {NoneInProject} | Global Scripts | {NoneGlobal}", Kept);
        Shot("places-none");
        Assert.Equal("Global script", Where);
        Click(Adds("A new script in this project"));
        Assert.Equal("Project script", Where);
        // The name may have any letters. The one that others use to get at it has fewer.
        Editor.Document.Text = "/**\n * @name Rooms: all\n */\nlog(1);\n";
        Settle(450);
        Save();
        Assert.StartsWith("Rooms all: /**", InProject);
        Assert.Empty(Saved);
        Assert.False(Current.IsChanged);
        Assert.Equal(["Add script “Rooms all”"], _model.File.History.Undoable.Select(s => s.Description));
        Assert.Equal($"Project Scripts | Rooms: all | Global Scripts | {NoneGlobal}", Kept);
        // The next new one is kept at the same place, until somebody says otherwise.
        Chord('N', Control);
        Assert.Equal("Project script", Where);
        Click(Adds("A new global script"));
        Assert.Equal("Global script", Where);
        Assert.Equal(3, Part<PageTabs>("Tabs").Items.Count);
        Editor.Document.Text = "/**\n * @name Tools\n * What others use.\n */\nexport const two = 2;\n";
        Settle(450);
        Save();
        Assert.Equal(["Tools.js"], Saved);
        Assert.Equal("Project Scripts | Rooms: all | Global Scripts | Tools | What others use.", Kept);
        Shot("places");
        // A place without a script says nothing while one looks for something.
        Part<TextBox>("LibraryFilter").Text = "others";
        Settle();
        Assert.Equal("Global Scripts | Tools | What others use.", Kept);
        Part<TextBox>("LibraryFilter").Text = "";
        Settle();
        // The list shows which one is in the editor.
        Assert.True(Row("Tools").IsSelected);
        Click(Row("Rooms: all"));
        Assert.Equal("Rooms: all", Current.Title);
        Chord('S', Control);
        Assert.Single(_model.File.History.Undoable);
    });

    [Fact]
    public void A_script_that_was_not_kept_yet_goes_where_one_says() => With("/**\n * @name Rooms\n */\n", () =>
    {
        Choose(Part<Button>("PlaceButton"), "Save to _Project Scripts");
        Assert.Equal("Project script", Where);
        Assert.StartsWith("Rooms: ", InProject);
        // From there it can go to the other place too, and that is another script then.
        Choose(Part<Button>("PlaceButton"), "Copy to _Global Scripts");
        Assert.Equal(("Global script", "Rooms.js"), (Where, Assert.Single(Saved)));
        Assert.Equal("Project Scripts | Rooms | Global Scripts | Rooms", Kept);
        Assert.Equal(2, Part<PageTabs>("Tabs").Items.Count);
        Editor.Document.Insert(Editor.Document.TextLength, "log(2);\n");
        Save();
        Assert.DoesNotContain("log(2)", InProject);
        // It is copied as it is seen, and nothing is written over without a question.
        Editor.Document.Insert(Editor.Document.TextLength, "log(3);\n");
        Assert.Contains("There is a script “Rooms” in Project Scripts already.", Assert.Single(Asked(false, () => Choose(Part<Button>("PlaceButton"), "Copy to _Project Scripts"))));
        Assert.DoesNotContain("log(2)", InProject);
        Asked(true, () => Choose(Part<Button>("PlaceButton"), "Copy to _Project Scripts"));
        Assert.EndsWith("log(2);\nlog(3);\n", InProject);
        Assert.Equal("Project script", Where);
    });

    [Fact]
    public void A_sample_becomes_a_script_of_either_place() => With("", () =>
    {
        var title = Below(Library).OfType<TextBlock>().Select(t => t.Text).SkipWhile(t => t != "Samples").First(t => t is { Length: > 0 } and not "Samples");
        Click(Row(title));
        Assert.Equal("Sample", Where);
        Choose(Part<Button>("PlaceButton"), "Save to _Project Scripts");
        Assert.Equal(("Project script", 1), (Where, ProjectScripts.In(_model.File).Count));
        // The sample is still there for the other place.
        Assert.Equal(2, Below(Library).OfType<TextBlock>().Count(t => t.IsVisible && t.Text == title));
        Save();
        Assert.Single(_model.File.History.Undoable);
    });

    [Fact]
    public void Undo_in_the_project_takes_the_text_along() => With("", () =>
    {
        Put("Rooms", "log(1);\n");
        Click(Row("Rooms"));
        Assert.Equal("log(1);\n", Editor.Text);
        Editor.Document.Text = "log(2);\n";
        Save();
        Assert.Equal("Rooms: log(2);\n", InProject);
        Undo();
        Assert.Equal(("log(1);\n", false), (Editor.Text, Current.IsChanged));
        // It is not in the project any more, but it is still here.
        Undo();
        Assert.Equal(("log(1);\n", true, "Rooms"), (Editor.Text, Current.IsChanged, Current.Title));
        Assert.StartsWith($"Project Scripts | {NoneInProject}", Kept);
        Redo();
        Redo();
        Assert.Equal(("log(2);\n", false), (Editor.Text, Current.IsChanged));
        Undo();
        Undo();
        Save();
        Assert.Equal("Rooms: log(1);\n", InProject);
        Assert.False(Current.IsChanged);
    });

    [Fact]
    public void What_somebody_else_saves_is_seen_at_once() => With("", () =>
    {
        Put("Rooms", "let a = 1;\nlog(a);\n");
        Click(Row("Rooms"));
        ClickBeside(2);
        Assert.Equal(2, Assert.Single(Current.Breaks).Line);
        Put("Rooms", "// new\nlet a = 1;\nlog(a);\n");
        Assert.Equal("// new\nlet a = 1;\nlog(a);\n", Editor.Text);
        // It stays with its line.
        Assert.Equal(3, Assert.Single(Current.Breaks).Line);
        Assert.False(Current.IsChanged);

        // What somebody has written here is not lost, and what the other one has written neither.
        Editor.Document.Insert(0, "// mine\n");
        Put("Rooms", "log(9);\n");
        Put("Rooms", "log(9);\n");
        Assert.StartsWith("// mine\n// new\n", Editor.Text);
        Assert.Single(Console, l => l.Contains("you have changes of your own in it"));
        Assert.Contains("“Rooms” was changed where it is kept", Assert.Single(Asked(false, Save)));
        Assert.Equal("Rooms: log(9);\n", InProject);
        Assert.True(Current.IsChanged);
        Assert.Single(Asked(true, Save));
        Assert.StartsWith("Rooms: // mine", InProject);
        Editor.Document.Insert(0, "// more\n");
        Assert.Empty(Asked(false, Save));
        Undo();
        Undo();
        Assert.Equal("log(9);\n", Editor.Text);
    });

    [Fact]
    public void Names_are_written_in_the_list() => With("", () =>
    {
        Put("Rooms", "/**\n * @name Rooms\n */\nlog(1);\n");
        Put("Halls", "log(2);\n");
        Click(Row("Rooms"));
        Editor.Document.Insert(Editor.Document.TextLength, "log(3);\n");
        void Name(string row, string to, int last)
        {
            Click(Row(row));
            Press(F2);
            Settle();
            Shot("name");
            Type(to);
            Press(last);
            Settle();
        }
        Name("Rooms", "Doors", Escape);
        Assert.StartsWith("Project Scripts | Halls | Rooms | ", Kept);
        // The one in the header goes along, and what is not saved stays not saved.
        Name("Rooms", "Doors & windows", Enter);
        Assert.StartsWith("Project Scripts | Doors & windows | Halls | ", Kept);
        Assert.Equal("Doors windows: /**\n * @name Doors & windows\n */\nlog(1);\n, Halls: log(2);\n", InProject);
        Click(Row("Doors & windows"));
        Assert.Equal(("/**\n * @name Doors & windows\n */\nlog(1);\nlog(3);\n", true), (Editor.Text, Current.IsChanged));
        Undo();
        // The text is not only what is kept, so nothing is changed in it.
        Assert.Equal(("/**\n * @name Doors & windows\n */\nlog(1);\nlog(3);\n", "Rooms"), (Editor.Text, Current.Kept!.Name));
        // One without a header has only the name that others use.
        Assert.Contains("cannot be the name of a script", Assert.Single(Asked(true, () => Name("Halls", "A/B", Enter))));
        Assert.Contains("There is a script \"Rooms\" already in the project.", Assert.Single(Asked(true, () => Name("Halls", "rooms", Enter))));
        Name("Halls", "Stairs", Enter);
        Assert.Equal(("Stairs", "log(2);\n"), (Current.Title, Editor.Text));
    });

    [Fact]
    public void A_name_that_is_changed_in_the_header_is_the_name_of_the_script() => With("", () =>
    {
        void Write(string name)
        {
            Editor.Document.Text = $"/**\n * @name {name}\n */\n";
            Settle(450);
            Save();
        }
        Click(Adds("A new global script"));
        Write("One");
        Assert.Equal(["One.js"], Saved);
        Write("Two");
        Assert.Equal(["Two.js"], Saved);
        Click(Adds("A new global script"));
        Write("Two");
        Assert.Equal(["Two 2.js", "Two.js"], Saved);
        Write("Three");
        Assert.Equal(["Three.js", "Two.js"], Saved);
        // One that was given its name by an agent, or by hand, keeps that.
        File.WriteAllText(Path.Combine(_folder, "short.js"), "/**\n * @name A long name\n */\n");
        _outside.Focus();
        Editor.Focus();
        Settle();
        Click(Row("A long name"));
        Write("Another long name");
        Assert.Equal(["Three.js", "Two.js", "short.js"], Saved.Order(StringComparer.Ordinal));
        Click(Adds("A new script in this project"));
        Write("Four");
        Write("Five");
        Assert.StartsWith("Five: ", InProject);
        Assert.Equal("Rename script “Four” to “Five”", _model.File.History.Undoable[^1].Description);
    });

    [Fact]
    public void Scripts_can_be_deleted() => With("", () =>
    {
        File.WriteAllText(Path.Combine(_folder, "Mine.js"), "log(1);\n");
        Put("Rooms", "log(1);\n");
        Put("Halls", "log(2);\n");
        Click(Row("Rooms"));
        // Undo brings it back, so nobody is asked.
        Assert.Empty(Asked(false, () => { Press(Delete); Settle(); }));
        Assert.Equal("Halls: log(2);\n", InProject);
        Assert.DoesNotContain(Part<PageTabs>("Tabs").Items.Cast<OpenScript>(), s => s.Title == "Rooms");
        Undo();
        Assert.StartsWith("Project Scripts | Halls | Rooms | Global Scripts | Mine", Kept);
        // With the menu it need not be opened, and what is not saved is not lost.
        Click(Row("Halls"));
        Editor.Document.Insert(0, "// mine\n");
        Click(Row("Mine"));
        Choose(Row("Halls"), "_Delete");
        Assert.Equal("Mine", Current.Title);
        Assert.Equal("// mine\nlog(2);\n", Assert.Single(Part<PageTabs>("Tabs").Items.Cast<OpenScript>(), s => s is { IsChanged: true, Title: "Halls" }).Document.Text);
        Assert.Contains("Delete the global script “Mine”?", Assert.Single(Asked(false, () => Choose(Row("Mine"), "_Delete"))));
        Assert.Equal(["Mine.js"], Saved);
        Asked(true, () => Choose(Row("Mine"), "_Delete"));
        Assert.Empty(Saved);
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, ".history"), "*.js", SearchOption.AllDirectories));
        // Samples stay.
        var sample = Below(Library).OfType<ListBoxItem>().Last(r => r.IsVisible);
        Click(sample);
        Assert.Empty(Asked(true, () => { Press(Delete); Press(F2); Settle(); }));
    });

    [Fact]
    public void Scripts_of_the_project_use_each_other() => With("", () =>
    {
        Put("half", "export const half = n => {\n  return n / 2;\n};\n");
        File.WriteAllText(Path.Combine(_folder, "half.js"), "export const half = n => 'global';\n");
        Click(Row("half"));
        Assert.Equal("Project script", Where);
        ClickBeside(2);
        Click(Adds("A new script in this project"));
        Editor.Document.Text = "import { half } from \"half\";\nlog(half(8));\n";
        During(() => { Editor.Focus(); Press(F5); }, () =>
        {
            Assert.StartsWith("Stopped at line 2 of project:half.", Strip);
            Assert.StartsWith("export const half = n => {", Editor.Text);
            // A step of its own would be one of the script now.
            Editor.Document.Insert(0, "");
            Save();
            Choose(Row("half"), "_Delete");
            Assert.Contains(Console, l => l.Contains("A script is at work"));
            Assert.Single(ProjectScripts.In(_model.File));
        });
        Assert.Empty(_model.File.History.Undoable.Skip(1));
        Part<PageTabs>("Tabs").SelectedIndex = 0;
        // A global one gets the global one.
        Editor.Document.Text = "import { half } from \"half\";\nlog(half(8));\n";
        Click(Part<Button>("TryButton"));
        Assert.Contains("Info: global", Console);
    });
}
