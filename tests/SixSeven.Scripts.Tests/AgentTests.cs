using System.Text.RegularExpressions;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Scripts.Tests;

/// <summary>What an agent does with a project that it may change.</summary>
public sealed partial class AgentTests : IDisposable
{
    private readonly House _house = new();
    public void Dispose() => _house.Dispose();
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private Workshop Shop => _house.Shop;

    private const string Rename = "project.address('0/0/1').name = 'New';";
    private const string Name = "project.address('0/0/1').name";
    private Task<Agent> Start() => _house.Invite(AgentLevel.ProjectOnly);

    [Fact]
    public async Task Tries_applies_undoes_and_saves()
    {
        await using var a = await Start();
        var about = await a.Do("describe_project");
        Assert.Contains("Lines:", about);
        Assert.Contains("This is the session house. All is saved. Also here: Anna.\nYou are Claude (Anna). Your level is “Project”", about);
        var before = await a.Look(Name);

        Assert.Contains("It would make these changes:\n  change GroupAddress 0/0/1", await a.Do("run_script", new { code = Rename }));
        Assert.Equal(before, await a.Look(Name));

        Assert.Contains("1 change made", await a.Apply("/** @name Rename */\n" + Rename, "house"));
        Assert.Equal("New", await a.Look(Name));
        Assert.Contains("undo takes back, the newest first: Script: Rename", await a.Do("describe_project"));
        Assert.Equal("Taken back: Script: Rename", await a.Do("undo"));
        Assert.Equal("There is no step of yours to take back.", await a.Do("undo"));

        await a.Do("run_script", new { code = Rename, mode = "apply", about = "A better name" });
        Assert.Contains("house.before-", await a.Do("save_project"));
        Assert.Equal("New", Shop.Ask("house.knxproj", Name));
        await _house.Until(() => !_house.Anna.File.IsChanged);
        Assert.Contains("All is saved.", await a.Do("describe_project"));
        // What was in the file at first is kept once.
        await a.Apply("project.address('0/0/1').name = 'Newer'");
        Assert.Equal($"Saved: {Shop.Project}", await a.Do("save_project"));

        // It belongs to another file from now on, for all who are there.
        Directory.CreateDirectory(Shop.PathOf("copies"));
        await a.Do("save_project", new { file = "copies/new" });
        Assert.Equal("Newer", Shop.Ask("copies/new.knxproj", Name));
        await _house.Until(() => _house.Anna.FilePath == Shop.PathOf("copies/new.knxproj"));
        // Nothing is written over that belongs to somebody else.
        var there = await File.ReadAllBytesAsync(Shop.Project, Cancel);
        Assert.Contains("house.knxproj", await a.Fail("save_project", new { file = "house" }));
        Assert.Equal(there, await File.ReadAllBytesAsync(Shop.Project, Cancel));
    }

    [Fact]
    public async Task Is_told_what_went_wrong()
    {
        await using var a = await Start();
        var says = await a.Fail("run_script", new { code = Rename + "\nconst n = 1;\nproject.device('7.7.7');", mode = "apply" });
        Assert.Contains("Device 7.7.7 and line 7.7 do not exist.", says);
        Assert.Contains("(line 3)", says);
        Assert.Contains("taken back", says);
        Assert.Contains("(line 2)", await a.Fail("run_script", new { code = "let a = 1;\nlet = ;" }));
        Assert.Contains("Give either code", await a.Fail("run_script"));
        Assert.Contains("Give either code", await a.Fail("run_script", new { code = "1", script = "rooms" }));
        Assert.Contains("It is try, apply or propose", await a.Fail("run_script", new { code = "1", mode = "do" }));
        Assert.Contains("There is no saved script \"nothing\"", await a.Fail("run_script", new { script = "nothing" }));
        Assert.Contains("There is no type Devise", await a.Fail("script_api", new { types = new[] { "Devise" } }));
        Assert.Contains("There is no job 77", await a.Fail("job", new { id = 77 }));
        Assert.Equal("Only the session house can be used here.", await a.Fail("describe_project", new { project = "other" }));
        Assert.Equal("Only the session house can be used here.", await a.Fail("describe_project", new { project = "house.knxproj" }));
        Assert.Equal("Only the session house can be used here, so there can be no new project.", await a.Fail("create_project", new { name = "Mine" }));
    }

    [Fact]
    public async Task Sees_variables_where_it_asks_for_them()
    {
        await using var a = await Start();
        var says = await a.Do("run_script", new { code = "for (const n of [5, 6]) {\n  const twice = n * 2;\n  log(twice);\n}", stops = new[] { 3 } });
        Assert.Contains("Line 3:\n    twice = 10\n    n = 5\n  Line 3:\n    twice = 12\n    n = 6", says);
        Assert.Contains("n = 7", await a.Do("run_script", new { code = "const n = 7;\ndebugger;\nlog(n);" }));
        Assert.Contains("70 times more", await a.Do("run_script", new { code = "for (let i = 0; i < 100; i++)\n  log(i);", stops = new[] { 2 } }));
        Assert.Contains("never came to the lines", await a.Do("run_script", new { code = "if (false)\n  log(1);", stops = new[] { 2 } }));
    }

    [Fact]
    public async Task Keeps_scripts_for_later()
    {
        await using var a = await Start();
        Assert.Contains("rooms", await a.Do("saved_scripts"));
        const string code = "/**\n * @name Rename one\n * Gives a name to an address.\n * @param {string} name - The name\n */\nproject.address('0/0/1').name = params.name;";
        Assert.Equal("Saved as \"rename\".", await a.Do("saved_scripts", new { name = "rename", code }));
        Assert.Contains("rename: Rename one (name) – of the user", await a.Do("saved_scripts"));
        Assert.Equal(code, await a.Do("saved_scripts", new { name = "rename" }));
        Assert.Contains("0/0/1", await a.Do("run_script", new { script = "rename", parameters = new { name = "By agent" } }));
        Assert.Contains("name", await a.Fail("run_script", new { script = "rename" }));
        Assert.Contains("already", await a.Fail("saved_scripts", new { name = "rename", code = "log(1)" }));
        await a.Do("saved_scripts", new { name = "rename", code = "log(1)", replace = true });
        Assert.Contains("cannot be read", await a.Fail("saved_scripts", new { name = "wrong", code = "let = ;" }));
        Assert.Contains("is not a valid script name", await a.Fail("saved_scripts", new { name = "../../wrong", code = "log(1)" }));
        Assert.Contains("There is no saved script", await a.Fail("saved_scripts", new { name = "nothing" }));
    }

    [Fact]
    public async Task Keeps_scripts_in_the_project()
    {
        await using var a = await Start();
        const string code = "/**\n * @name Rename one\n * @param {string} name - The name\n */\nproject.address('0/0/1').name = params.name;";
        Assert.Equal("Saved as \"project:rename\".", await a.Do("saved_scripts", new { name = "project:rename", code }));
        // It is a step like any other, and all who are there have it.
        await _house.Until(() => ProjectScripts.In(_house.Anna.File) is [{ Name: "rename", Code: code }]);
        Assert.Contains("undo takes back, the newest first: Add script “rename”", await a.Do("describe_project"));
        Assert.Contains("project:rename: Rename one (name)\n", await a.Do("saved_scripts"));
        Assert.Equal(code, await a.Do("saved_scripts", new { name = "project:rename" }));
        Assert.Contains("0/0/1", await a.Do("run_script", new { script = "rename", parameters = new { name = "By agent" } }));
        Assert.Contains("There is a script \"project:rename\" already.", await a.Fail("saved_scripts", new { name = "project:rename", code = "log(1)" }));
        // What is the same already is no step.
        await a.Do("saved_scripts", new { name = "project:rename", code });

        // The user may have one with this name too, and that is another one.
        await a.Do("saved_scripts", new { name = "rename", code = "log('a global one')" });
        Assert.Contains("Script \"rename\" exists in the project and as a global script.", await a.Fail("run_script", new { script = "rename" }));
        Assert.Contains("a global one", await a.Do("run_script", new { script = "global:rename" }));
        Assert.Contains("0/0/1", await a.Do("run_script", new { script = "project:rename", parameters = new { name = "By agent" } }));
        await a.Do("saved_scripts", new { name = "project:use", code = "import \"rename\";" });
        Assert.Contains("0/0/1", await a.Do("run_script", new { script = "project:use" }));

        Assert.Equal("Taken back: Add script “use”", await a.Do("undo"));
        Assert.Equal("Taken back: Add script “rename”", await a.Do("undo"));
        Assert.Contains("There is no saved script \"project:rename\"", await a.Fail("saved_scripts", new { name = "project:rename" }));
        await _house.Until(() => ProjectScripts.In(_house.Anna.File).Count == 0);
    }

    [Fact]
    public async Task Files_are_shown_in_a_try_and_written_for_real()
    {
        await using var a = await Start();
        Assert.Contains("File a.csv:\nx,y", await a.Do("run_script", new { code = "save('a.csv', 'x,y')" }));
        Assert.False(Directory.Exists(Shop.PathOf("script files")));
        Assert.Contains($"Written: {Path.Combine(Shop.PathOf("script files"), "a.csv")}", await a.Apply("save('a.csv', 'x,y')"));
        // Of very long ones there is only the beginning.
        Assert.InRange((await a.Do("run_script", new { code = "save('a.txt', 'x'.repeat(1e6)); log('y'.repeat(1e6)); return 'z'.repeat(1e6)" })).Length, 30_000, 40_000);
    }

    /// <summary>A try tells all of it. What was done the agent knows already.</summary>
    [Fact]
    public async Task What_was_done_is_told_in_few_words()
    {
        await using var a = await Start();
        const string code = "for (let i = 1; i <= 40; i++) project.ensureAddress(`0/0/${100 + i}`, `Lamp ${i}`)";
        var (trial, real) = (await a.Do("run_script", new { code }), await a.Apply(code));
        Assert.Contains("  add GroupAddress 0/0/140", trial);
        Assert.DoesNotContain("  add GroupAddress 0/0/140", real);
        Assert.Contains("40 changes made, as one step that can be undone.", real);
        Assert.Contains("… and 30 more", real);
    }

    // ------------------------------------------------------------ the guide

    [GeneratedRegex(@"```js\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex Examples();

    [Fact]
    public async Task Examples_in_the_guide_work()
    {
        await using var a = await Start();
        var guide = await a.Do("script_api");
        var all = Examples().Matches(guide).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(3, all.Count);
        foreach (var code in all) await a.Apply(code);
        Assert.Contains("Kitchen light, switch", await a.Look("project.device('1.1.1').objects[0].links.join()"));
        Assert.Contains("interface Device", await a.Do("script_api", new { types = new[] { "Device" } }));
        Assert.True((await a.Do("script_api", new { types = new[] { "all" } })).Length > 25_000);
        // What there is besides is named, so that nobody has to guess.
        Assert.Contains("Other types: ", guide);
        Assert.InRange(guide.Length, 4_000, 9_500);
    }

    // ------------------------------------------------------------ with others

    [Fact]
    public async Task Works_with_others_in_a_session()
    {
        var (anna, heard) = (_house.Anna, new List<string>());
        anna.Changed += step => heard.Add($"{step.By}: {step.Description}");
        string? NameSeen() => (string?)anna.File.Data.Descendants(anna.File.Ns + "GroupAddress").First(g => (string?)g.Attribute("Address") == "1").Attribute("Name");
        var before = NameSeen();
        await using var a = await Start();

        // A try is nothing that others see.
        await a.Do("run_script", new { code = Rename });
        await a.Apply("/** @name Rename */" + Rename);
        await _house.Until(() => heard.Count > 0);
        Assert.Equal(["Claude (Anna): Script: Rename"], heard);
        Assert.Equal("New", NameSeen());

        // That Anna has done something is told with the next answer, and what it was when the agent asks for it.
        Assert.StartsWith("No steps are new.", await a.Do("changes"));
        anna.File.History.Do("Add a comment", () => anna.File.Information.SetAttributeValue("Comment", "Hello"));
        var says = await a.Hear("News: ");
        Assert.EndsWith("News: Changes by Anna: step 2, Add a comment.", says);
        Assert.DoesNotContain("News", await a.Do("run_script", new { code = "1" }));
        Assert.StartsWith("2 Anna: Add a comment (", await a.Do("changes"));
        Assert.StartsWith("No steps are new.", await a.Do("changes"));
        Assert.StartsWith("1 You: Script: Rename (", await a.Do("changes", new { since = 1 }));

        // The agent cannot take it back.
        Assert.Equal("Taken back: Script: Rename", await a.Do("undo"));
        Assert.Equal("There is no step of yours to take back.", await a.Do("undo"));
        await _house.Until(() => NameSeen() == before);

        // It can also wait for it.
        var waits = a.Do("changes", new { wait_seconds = 30 });
        await Task.Delay(100, Cancel);
        Assert.False(waits.IsCompleted);
        anna.File.History.Do("Another comment", () => anna.File.Information.SetAttributeValue("Comment", "Hello again"));
        await _house.Until(() => waits.IsCompleted);
        Assert.Contains(" Anna: Another comment (", await waits);

        anna.End();
        // It may hear of it while it is still in there, and then it is told who has done that.
        Assert.StartsWith("The session house has ended.", await a.Hear("has ended", async () => (await a.Call("undo")).Text));
    }

    /// <summary>Somebody says "this one" and means what is selected in the window.</summary>
    [Fact]
    public async Task Knows_what_the_user_has_selected()
    {
        await using var a = await Start();
        Assert.DoesNotContain("The user has selected", await a.Do("describe_project"));
        _house.Anna.Look([(string)_house.Anna.File.Data.Descendants(_house.Anna.File.Ns + "DeviceInstance").First().Attribute("Id")!, "nothing that is there"], "Topology");
        Assert.Contains("The user has selected: Device 1.1.1", await a.Hear("The user has selected", () => a.Do("describe_project")));
        Assert.Equal("1.1.1", await a.Look("selection.map(s => s.address).join()"));
        Assert.Contains("The user has selected: Device 1.1.1", await a.Do("changes"));
        // A group object is not in the file under a name of its own, so it is found through its device.
        var one = new Model(_house.Anna.File).Project.DefaultInstallation.AllDevices.OfType<Device>().First().ComObjectInstanceRefs.OfType<ComObjectInstanceRef>().First();
        _house.Anna.Look([one.Id], "Topology");
        Assert.Contains("The user has selected: GroupObject 1.1.1 1", await a.Hear("GroupObject", () => a.Do("describe_project")));
        Assert.Equal("1.1.1 1", await a.Look("selection.map(o => o.device.address + ' ' + o.number).join()"));
        _house.Anna.Look([(string)_house.Anna.File.Data.Descendants(_house.Anna.File.Ns + "DeviceInstance").First().Attribute("Id")!], "Topology");
        await a.Hear("Device 1.1.1", () => a.Do("describe_project"));
        // Another person has something else before them.
        var boris = _house.Window("Boris");
        boris.Look([(string)boris.File.Data.Descendants(boris.File.Ns + "DeviceInstance").ElementAt(1).Attribute("Id")!], "Topology");
        await _house.Until(() => _house.Anna.People.Any(p => p.Name == "Boris" && p.Selected.Count == 1));
        Assert.Equal("1.1.1", await a.Look("selection.map(s => s.address).join()"));
    }

    [Fact]
    public async Task Says_when_something_cannot_come_back()
    {
        var file = _house.Anna.File;
        await using var a = await Start();
        await a.Apply("/** @name Remove */project.address('0/0/1').remove()");
        await _house.Until(() => file.Find("GA-1") == null);
        // Anna takes something over from another project, and it has the same identifier there.
        file.History.Do("Merge", () => file.Find("GR-2")!.Add(new XElement(file.Ns + "GroupAddress", new XAttribute("Id", "P-0001-0_GA-1"), new XAttribute("Address", 9), new XAttribute("Name", "From elsewhere"))));
        await a.Hear("Merge", () => a.Do("changes"));
        var says = await a.Do("undo");
        Assert.True(says.StartsWith("Not taken back: Script: Remove", StringComparison.Ordinal), says);
        Assert.Contains("The identifier P-0001-0_GA-1 is already in use.", says);
        Assert.Contains("the newest first: Script: Remove", await a.Do("describe_project"));
        Assert.Equal("From elsewhere", (string?)Assert.Single(file.Data.Descendants(), e => (string?)e.Attribute("Id") == "P-0001-0_GA-1").Attribute("Name"));
    }

    // ------------------------------------------------------------ the program itself

    [Fact]
    public async Task The_program_speaks_the_protocol()
    {
        await using var client = await McpClient.CreateAsync(new StdioClientTransport(new()
        {
            Name = "test", Command = "dotnet",
            // Settings from before still start it.
            Arguments = [Path.Combine(AppContext.BaseDirectory, "SixSeven.Scripts.dll"), "mcp", .. Shop.Own, "--session", "house", "--bus", "full", "--interface", "127.0.0.1"],
        }), cancellationToken: Cancel);
        var said = new List<string?>();
        var r = await client.CallToolAsync("run_script", new Dictionary<string, object?> { ["code"] = "for (let i = 0; i < 3; i++) { log(`step ${i}`); wait(0.6); } return project.devices.length" }, new Said(said), cancellationToken: Cancel);
        Assert.Contains("Result: 2", Assert.IsType<TextContentBlock>(r.Content[0]).Text);
        lock (said) Assert.Contains("step 2", said);
    }

    private sealed class Said(List<string?> all) : IProgress<ModelContextProtocol.ProgressNotificationValue>
    {
        public void Report(ModelContextProtocol.ProgressNotificationValue value) { lock (all) all.Add(value.Message); }
    }
}
