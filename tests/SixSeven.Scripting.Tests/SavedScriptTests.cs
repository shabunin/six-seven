using SixSeven.Core;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Tests;

/// <summary>Scripts of a project beside those of the user.</summary>
public sealed class SavedScriptTests : IDisposable
{
    private readonly Desk _desk = new();
    private readonly SavedScripts _scripts;
    public SavedScriptTests() => _scripts = new(_desk.Model.Project, _desk.Library);
    public void Dispose() => _desk.Dispose();

    private IReadOnlyList<HistoryStep> Steps => _desk.Model.File.History.Undoable;
    private string Own => string.Join(", ", _scripts.All().Where(s => !s.IsSample).Select(s => s.Key));

    [Fact]
    public void Both_places_keep_scripts()
    {
        var text = _desk.Text;
        var rooms = _scripts.Save(ScriptPlace.Project, "Rooms", "log(1);", false);
        _scripts.Save(ScriptPlace.Global, "Tools", "log(2);", false);
        Assert.Equal((ScriptPlace.Project, "project:Rooms", null), (rooms.Place, rooms.Key, rooms.Path));
        Assert.True((DateTime.UtcNow - rooms.Changed).Duration() < TimeSpan.FromMinutes(1));
        Assert.Equal("project:Rooms, Tools", Own);
        Assert.Equal("Tools", Assert.Single(new ScriptLibrary(_desk.Folder).All(), s => !s.IsSample).Name);

        // The same once more is nothing new, and another one needs a yes.
        _scripts.Save(ScriptPlace.Project, "rooms", "log(1);", false);
        Assert.Equal("There is a script \"Rooms\" already in the project.", Assert.Throws<ScriptMistake>(() => _scripts.Save(ScriptPlace.Project, "rooms", "log(3);", false)).Message);
        Assert.Equal("Rooms", _scripts.Save(ScriptPlace.Project, "rooms.js", "log(3);", true).Name);
        Assert.Throws<ScriptMistake>(() => _scripts.Save(ScriptPlace.Project, "a/b", "", false));
        _scripts.Save(ScriptPlace.Project, "Halls", "log(4);", false);
        Assert.Equal("There is a script \"Halls\" already in the project.", Assert.Throws<ScriptMistake>(() => _scripts.Rename(rooms, "halls")).Message);
        Assert.Equal("project:Many rooms", _scripts.Rename(rooms, "Many rooms").Key);
        Assert.Equal("log(3);", _scripts.Find("many rooms")!.Code);
        var halls = _scripts.Find("Halls")!;
        _scripts.Delete(halls);
        Assert.Equal("There is no script \"Halls\" in the project any more.", Assert.Throws<ScriptMistake>(() => _scripts.Delete(halls)).Message);
        Assert.Equal("project:Many rooms, Tools", Own);

        // Those of the project are steps, and those of the user are files.
        Assert.Equal(["Add script “Rooms”", "Change script “Rooms”", "Add script “Halls”", "Rename script “Rooms” to “Many rooms”", "Delete script “Halls”"], Steps.Select(s => s.Description));
        while (Steps.Count > 0) _desk.Model.File.History.Undo();
        Assert.Equal((text, "Tools"), (_desk.Text, Own));
    }

    /// <summary>People see the name in the header. It may have any letters, and scripts get at each other with fewer.</summary>
    [Theory, InlineData(ScriptPlace.Project, "project:"), InlineData(ScriptPlace.Global, "")]
    public void The_name_in_the_header_goes_along(ScriptPlace place, string key)
    {
        const string text = "/**\n * Makes rooms.\n * @name {0}\n */\nlog('@name Rooms');\n";
        string Code(string name) => text.Replace("{0}", name, StringComparison.Ordinal);
        var s = _scripts.Save(place, "Rooms", Code("Rooms  "), false);
        s = _scripts.Rename(s, " Doors & windows: all ");
        Assert.Equal(($"{key}Doors windows all", "Doors & windows: all", Code("Doors & windows: all  ")), (s.Key, s.Title, s.Code));
        Assert.Equal($"{key}Doors windows all", Own);
        Assert.Equal("A script needs a name.", Assert.Throws<ScriptMistake>(() => _scripts.Rename(s, "  ")).Message);
        // It can be another name for people, and the same for scripts.
        Assert.Equal(($"{key}Doors windows all", "Doors, windows: all"), (_scripts.Rename(s, "Doors, windows: all") is var o ? (o.Key, o.Title) : default));
        // Without a header there is only the one for scripts.
        var bare = _scripts.Save(place, "Halls", "log(1);", false);
        Assert.Throws<ScriptMistake>(() => _scripts.Rename(bare, "a:b"));
        bare = _scripts.Rename(bare, "More halls");
        Assert.Equal(($"{key}More halls", "More halls", "log(1);"), (bare.Key, bare.Title, bare.Code));
        // Neither takes the place of another one.
        Assert.StartsWith("There is a script \"More halls\" already", Assert.Throws<ScriptMistake>(() => _scripts.Rename(_scripts.At(place, "Doors windows all")!, "More: halls")).Message);
    }

    [Fact]
    public void One_that_is_known_is_saved_with_another_name()
    {
        foreach (var place in new[] { ScriptPlace.Project, ScriptPlace.Global })
        {
            var s = _scripts.Save(place, "Rooms", "log(1);", false);
            s = _scripts.Save(place, "Halls", "log(2);", false, s);
            Assert.Equal(("Halls", "log(2);"), (s.Name, s.Code));
            _scripts.Save(place, "Doors", "log(3);", false);
            Assert.StartsWith("There is a script \"Doors\" already", Assert.Throws<ScriptMistake>(() => _scripts.Save(place, "Doors", "log(2);", false, s)).Message);
        }
        Assert.Equal("project:Doors, project:Halls, Doors, Halls", Own);
        Assert.Equal(["Add script “Rooms”", "Rename script “Rooms” to “Halls”", "Add script “Doors”"], Steps.Select(s => s.Description));
    }

    [Theory]
    [InlineData("Rooms", "Rooms")]
    [InlineData("  Räume/Flure: 1. Stock ", "RäumeFlure 1. Stock")]
    [InlineData("Lights & blinds", "Lights blinds")]
    [InlineData("..", "Script")]
    [InlineData("\u0416\u0430\u043B\u044E\u0437\u0438!", "\u0416\u0430\u043B\u044E\u0437\u0438")]
    public void Any_title_makes_a_name(string title, string name)
    {
        Assert.Equal(name, ScriptLibrary.NameFor(title));
        Assert.True(ScriptLibrary.IsName(ScriptLibrary.NameFor(new string('a', 79) + ". b")));
    }

    [Fact]
    public void Somebody_hears_of_a_change()
    {
        var n = 0;
        using (_scripts.Watch(() => n++))
        {
            _desk.Model.Project.Comment = "Nothing";
            Assert.Equal(0, n);
            void Changes(Action work) { var before = n; work(); Assert.True(n > before); }
            Changes(() => _scripts.Save(ScriptPlace.Project, "Rooms", "1", false));
            Changes(() => _scripts.Save(ScriptPlace.Project, "Rooms", "2", true));
            Changes(_desk.Model.File.History.Undo);
            Changes(() => _scripts.Delete(_scripts.Find("Rooms")!));
        }
        var last = n;
        _scripts.Save(ScriptPlace.Project, "Rooms", "3", false);
        Assert.Equal(last, n);
    }

    // ------------------------------------------------------------ who gets which

    private string Import(string name, ScriptPlace? place)
    {
        var r = _desk.Runner.Run(new($"import {{ where }} from \"{name}\";\nexport default where;") { Place = place });
        return r.IsOk ? r.Value! : r.Error!.Message;
    }

    private void Keep(ScriptPlace place, string name, string code) => _scripts.Save(place, name, code, true);

    [Fact]
    public void A_script_gets_those_of_its_own_place_first()
    {
        Keep(ScriptPlace.Project, "names", "export const where = 'project';");
        Keep(ScriptPlace.Global, "names", "export const where = 'global';");
        Assert.Equal("project", Import("names", ScriptPlace.Project));
        Assert.Equal("global", Import("./names.js", ScriptPlace.Global));
        // Whoever is at neither place has to say what is meant.
        Assert.Equal("There are two scripts \"names\", one in the project and a global one. Say which one is meant: \"project:names\" or \"global:names\".", Import("names", null));
        foreach (var place in new ScriptPlace?[] { null, ScriptPlace.Global, ScriptPlace.Project, ScriptPlace.Sample })
        {
            Assert.Equal("project", Import("project:names", place));
            Assert.Equal("global", Import("global:names", place));
        }
    }

    /// <summary>A project may come from anybody. Its scripts do not slip into those of the user.</summary>
    [Fact]
    public void A_global_script_gets_nothing_of_the_project_unasked()
    {
        Keep(ScriptPlace.Project, "names", "export const where = 'project';");
        Assert.Equal("There is no saved script \"names\" to import. The project has one. A global script has to say that it means that: \"project:names\".", Import("names", ScriptPlace.Global));
        Assert.Equal("project", Import("names", null));
        // The other way round there is nothing to be careful about, and samples are there for all.
        Keep(ScriptPlace.Global, "tools", "export const where = 'global';");
        Assert.Equal("global", Import("tools", ScriptPlace.Project));
        Assert.Equal("There is no saved script \"project:tool\" to import. Did you mean tools?", Import("project:tool", ScriptPlace.Project));
        Assert.Equal("There is no saved script \"tool\" to import. Did you mean tools?", Import("tool", ScriptPlace.Project));
        // Not the one that was started decides that, but the one that asks.
        Keep(ScriptPlace.Project, "tools", "export const where = 'project';");
        Keep(ScriptPlace.Project, "inside", "export { where } from 'tools';");
        Keep(ScriptPlace.Global, "outside", "export { where } from 'tools';");
        Assert.Equal("project", Import("project:inside", ScriptPlace.Global));
        Assert.Equal("global", Import("outside", ScriptPlace.Project));
    }

    [Fact]
    public void Errors_and_stops_say_which_one_it_is()
    {
        Keep(ScriptPlace.Global, "half", "export const half = n => {\n  return n / 2;\n};");
        Keep(ScriptPlace.Project, "half", "export const half = n => {\n  const h = n / 2;\n  return hh;\n};");
        var error = _desk.Runner.Run(new("import { half } from \"half\";\nhalf(4);") { Place = ScriptPlace.Project }).Error!;
        Assert.Equal(("project:half", 3, "  return hh;\n         ^"), (error.File, error.Line, error.Excerpt));
        Assert.Equal("ReferenceError: hh is not defined (project:half, line 3)", error.ToString());
        var at = new List<string>();
        var debug = new ScriptDebug(p => { at.Add($"{p.File}:{p.Line}"); return ScriptStep.Continue; }) { Breaks = [new(2) { File = "half" }, new(2) { File = "project:half" }] };
        _desk.Runner.Run(new("import { half } from \"project:half\";\nimport { half as other } from \"global:half\";\nother(4);\nhalf(4);") { Debug = debug });
        Assert.Equal(["half:2", "project:half:2"], at);
    }

    /// <summary>The console keeps what it has got, and gets the same as a script that is kept nowhere.</summary>
    [Fact]
    public void Scripts_of_a_project_are_there_without_a_library()
    {
        Keep(ScriptPlace.Project, "names", "export const where = 'project';");
        var r = new ScriptRunner(_desk.Model.Project).Run(new("import { where } from \"names\";\nexport default where;"));
        Assert.Equal((null, "project"), (r.Error, r.Value));
        Assert.Equal("There is no saved script \"other\" to import.", new ScriptRunner(_desk.Model.Project).Run(new("import { where } from \"other\";")).Error!.Message);
        Assert.Throws<ScriptMistake>(() => new SavedScripts(_desk.Model.Project, null).Save(ScriptPlace.Global, "x", "1", false));
    }
}
