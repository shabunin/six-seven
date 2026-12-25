using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>Scripts that are kept in a project. They are data of an app for everybody else.</summary>
public sealed class ProjectScriptTests : SeveralPeople
{
    private static void Put(KnxProject file, string name, string code, string? was = null) => file.History.Do($"Save {name}", () => ProjectScripts.Put(file, new(name, code, default), was));
    private static void Remove(KnxProject file, string name) => file.History.Do($"Delete {name}", () => ProjectScripts.Remove(file, name));
    private static string In(KnxProject file) => string.Join(", ", ProjectScripts.In(file).Select(s => $"{s.Name}: {s.Code}"));

    [Theory, InlineData("rooms"), InlineData("Rooms with lights (2)"), InlineData("Räume und Lampen"), InlineData("Комнаты со светом"), InlineData("a name with more letters than the data of an app may have in theirs - eighty of it")]
    public void They_have_any_name(string name)
    {
        var model = Sample.Open();
        var before = model.File.Information.ToString();
        Put(model.File, name, "log('ä → я');\n");
        // An app that looks at all data finds a name as it knows them.
        var data = Assert.Single(model.Project.AddinData.Of<AddinData>());
        Assert.Matches("^[0-9A-Za-z._-]{1,50}$", data.Name);
        Assert.Equal((ProjectScripts.App, $"{name}: log('ä → я');\n"), (data.AddinId, In(model.File)));
        // Capital letters make no other script.
        Put(model.File, name.ToUpperInvariant(), "log(2);");
        Assert.Equal($"{name.ToUpperInvariant()}: log(2);", In(model.File));

        var saved = new MemoryStream();
        model.File.Archive.Save(saved, System.IO.Compression.CompressionLevel.Fastest);
        using (var again = KnxProject.Open(new MemoryStream(saved.ToArray()))) Assert.Equal(In(model.File), In(again));
        Remove(model.File, name);
        Assert.Equal(before, model.File.Information.ToString());
        model.File.History.Undo();
        model.File.History.Undo();
        Assert.Equal($"{name}: log('ä → я');\n", In(model.File));
        model.File.History.Undo();
        Assert.Equal(before, model.File.Information.ToString());
        model.File.Dispose();
    }

    [Fact]
    public void What_cannot_be_read_is_no_script()
    {
        var file = Sample.Open().File;
        AppData.Add(file, ProjectScripts.App, "script.rooms", "bm90aGluZw==");
        AppData.Add(file, ProjectScripts.App, "script.halls", "?");
        AppData.Add(file, "TEST-1", "script.doors", Convert.ToBase64String("""{"Name":"Doors","Code":"1","Changed":"2026-01-01T00:00:00Z"}"""u8));
        Assert.Equal("", In(file));
        // A good one takes its place, and is not beside it.
        Put(file, "Rooms", "1");
        Assert.Equal(("Rooms: 1", 3), (In(file), AppData.In(file).Count()));
        file.Dispose();
    }

    private (Someone A, Someone B) Two()
    {
        Serve();
        var (a, b) = (Begin(), Attach());
        InOrder(a, b);
        return (a, b);
    }

    [Fact]
    public void Steps_and_the_log_say_what_was_done()
    {
        var (a, b) = Two();
        a.File.Tracing.Level = TraceLevel.Detailed;
        static string[] Report(Someone s) => [.. s.Client.Steps.Last(t => t.Description.Length > 0).Report(out _).Select(t => t.Text)];
        (string Step, string Log) After(Action work)
        {
            work();
            Same(a, b);
            // Whoever has done it reads the same as the others.
            Assert.Equal(Report(a), Report(b));
            return (string.Join(" | ", Report(b)), a.File.Tracing.Entries[^1].Detail);
        }
        Assert.Equal(("New: Script Rooms", "New: Script Rooms"), After(() => Put(a.File, "Rooms", "let a = 1;\nlog(a);\n")));
        Assert.Equal(("Script Rooms: Code: 1 line changed, 1 new", "Script Rooms: Code changed"), After(() => Put(a.File, "Rooms", "let a = 2;\nlog(a);\nlog(a);\n")));
        Assert.Equal(("Script Halls: Name: Rooms → Halls", "Script Halls: Code changed"), After(() => Put(a.File, "Halls", "let a = 2;\nlog(a);\nlog(a);\n", "Rooms")));
        Assert.Equal(("Gone: Script Halls", "Gone: Script Halls"), After(() => Remove(a.File, "Halls")));
        a.Model.CurrentApp = "TEST-1";
        Assert.Equal(("New: Data of app TEST-1 Note", "New: Data of app TEST-1 Note"), After(() => a.Model.Project.AddinData.Add("Note", [1])));
        Assert.Equal(("Gone: Data of app TEST-1 Note", "Gone: Data of app TEST-1 Note"), After(() => a.Model.Project.AddinData.Delete(a.Model.Project.AddinData.Of<AddinData>().Single())));
        // Notes of the program itself are no work of anybody.
        Assert.Equal(("Device 1.1.1 Lamp: Name: nothing → Lamp", "Device 1.1.1 Lamp: Name = Lamp"), After(() => a.File.History.Do("Take over", () =>
        {
            AppData.Add(a.File, AppData.Notes, "Taken-1", "AAAA");
            a.Device(0).Name = "Lamp";
        })));
        Assert.Equal(("Device 1.1.1 Light: Name: Lamp → Light", "Device 1.1.1 Light: Name = Light"), After(() => a.File.History.Do("Take over", () =>
        {
            AppData.Remove(AppData.In(a.File).Single());
            a.Device(0).Name = "Light";
        })));
    }

    // ------------------------------------------------------------ two people

    [Theory, InlineData(true), InlineData(false)]
    public void Two_people_keep_their_first_ones(bool isAtOnce)
    {
        var (a, b) = Two();
        Put(a.File, "One", "1");
        if (!isAtOnce) Same(a, b);
        Put(b.File, "Two", "2");
        Same(a, b);
        Assert.Equal("One: 1, Two: 2", In(a.File));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("Two: 2", In(b.File));
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal("", In(a.File));
        a.File.History.Redo();
        b.File.History.Redo();
        Same(a, b);
        Assert.Equal("One: 1, Two: 2", In(b.File));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void The_last_one_goes_and_another_one_comes(bool isAtOnce)
    {
        var (a, b) = Two();
        Put(a.File, "Old", "0");
        Same(a, b);
        Remove(a.File, "Old");
        if (!isAtOnce) Same(a, b);
        Put(b.File, "New", "1");
        Same(a, b);
        Assert.Equal("New: 1", In(a.File));
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("New: 1, Old: 0", In(b.File));
        b.File.History.Undo();
        a.File.History.Redo();
        Same(a, b);
        Assert.Equal("", In(b.File));
    }

    /// <summary>Two texts are never mixed: that would be code that nobody has written.</summary>
    [Fact]
    public void Two_people_write_the_same_one()
    {
        var (a, b) = Two();
        // Both make it at the same moment, and it is one script.
        Put(a.File, "Rooms", "a1");
        Put(b.File, "rooms", "b1");
        Same(a, b);
        Assert.Equal("rooms: b1", In(a.File));
        Put(b.File, "rooms", "b2");
        Put(a.File, "rooms", "a2");
        Same(a, b);
        Assert.Equal("rooms: a2", In(b.File));
        // Nothing of the other one goes when somebody takes back their own.
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal("rooms: a2", In(b.File));
    }

    // ------------------------------------------------------------ texts

    [Theory]
    [InlineData("", "", "only the ends of lines are different", "")]
    [InlineData("a\nb", "a\r\nb\n", "only the ends of lines are different", "")]
    [InlineData("", "a\nb\n", "2 lines new", "+ a\n+ b")]
    [InlineData("a\nb\n", "b\n", "1 line gone", "- a\n  b")]
    [InlineData("a\nb\nc\nd\ne\nf\ng", "a\nb\nc\nD\ne\nf\ng", "1 line changed", "…\n  b\n  c\n- d\n+ D\n  e\n  f\n…")]
    [InlineData("a\nb\nc\nd\ne\nf\ng\nh", "x\na\nb\nc\nd\ne\nf\ng", "1 line changed", "+ x\n  a\n  b\n…\n  f\n  g\n- h")]
    [InlineData("one\ntwo\n", "one\n\ntwo\nthree\n", "2 lines new", "  one\n+\n  two\n+ three")]
    [InlineData("a\nb\nc", "x\ny", "2 lines changed, 1 gone", "- a\n- b\n- c\n+ x\n+ y")]
    public void Two_texts_are_compared_line_by_line(string before, string after, string words, string text) => Assert.Equal((words, text), (LineDifference.Of(before, after).Words, LineDifference.Of(before, after).Text));
}
