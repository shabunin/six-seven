using System.Text.Json.Nodes;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Scripts.Tests;

[Collection("Environment")]
public sealed class CommandTests : IDisposable
{
    private readonly Workshop _shop = new();
    public void Dispose() => _shop.Dispose();

    private const string Rename = "project.address('0/0/1').name = params.name ?? 'New';";
    private const string Name = "project.address('0/0/1').name";

    [Fact]
    public void A_try_changes_nothing()
    {
        var before = File.ReadAllBytes(_shop.Project);
        var r = _shop.Run(_shop.Script("rename.js", Rename), _shop.Project);
        Assert.Equal(0, r.Code);
        Assert.Contains("Try only, no changes were applied.", r.Out);
        Assert.Contains("change GroupAddress 0/0/1", r.Out);
        Assert.Equal(before, File.ReadAllBytes(_shop.Project));
    }

    [Fact]
    public void Applying_keeps_a_copy()
    {
        var before = File.ReadAllBytes(_shop.Project);
        var script = _shop.Script("rename.js", "/** @param {string} name - The name */\n" + Rename);
        var r = _shop.Run(script, _shop.Project, "--apply", "--param", "name=A = B");
        Assert.Equal(0, r.Code);
        Assert.Equal("A = B", _shop.Ask("house.knxproj", Name));
        var kept = Assert.Single(Directory.GetFiles(_shop.Folder, "house.before-*.knxproj"));
        Assert.Contains(kept, r.Out);
        Assert.Equal(before, File.ReadAllBytes(kept));
        // The copy is all that there is to go back to. An undo step needs a session.
        Assert.Contains("1 change applied.\n", r.Out);

        // Once more there is nothing to do, and so nothing is written.
        var written = File.GetLastWriteTimeUtc(_shop.Project);
        Assert.Contains("No changes.", _shop.Run(script, _shop.Project, "--apply", "--param", "name=A = B").Out);
        Assert.Equal(written, File.GetLastWriteTimeUtc(_shop.Project));
        Assert.Single(Directory.GetFiles(_shop.Folder, "house.before-*.knxproj"));
    }

    [Fact]
    public void Another_file_can_be_written()
    {
        var before = File.ReadAllBytes(_shop.Project);
        var script = _shop.Script("rename.js", Rename);
        Assert.Equal(0, _shop.Run(script, _shop.Project, "--to", _shop.PathOf("other.knxproj")).Code);
        Assert.Equal("New", _shop.Ask("other.knxproj", Name));
        Assert.Equal(before, File.ReadAllBytes(_shop.Project));
        Assert.Contains("other.knxproj already", Assert.Throws<Scripting.Binding.ScriptMistake>(() => _shop.Run(script, _shop.Project, "--to", _shop.PathOf("other.knxproj"))).Message);
        Assert.Equal(0, _shop.Run(script, _shop.Project, "--to", _shop.PathOf("other.knxproj"), "--replace").Code);
    }

    [Fact]
    public void Checking_tells_whether_something_would_change()
    {
        Assert.Equal(3, _shop.Run(_shop.Script("rename.js", Rename), _shop.Project, "--check").Code);
        Assert.Equal(0, _shop.Run(_shop.Script("look.js", "return project.devices.length"), _shop.Project, "--check").Code);
    }

    [Fact]
    public void A_failure_says_where_and_writes_nothing()
    {
        var before = File.ReadAllBytes(_shop.Project);
        var r = _shop.Run(_shop.Script("wrong.js", Rename + "\nsave('a.txt', 'a');\nproject.device('7.7.7');"), _shop.Project, "--apply", "--out", _shop.PathOf("out"));
        Assert.Equal(1, r.Code);
        Assert.Contains("Device 7.7.7 and line 7.7 do not exist.", r.Errors);
        Assert.Contains("(line 3)", r.Errors);
        Assert.Contains("1 change undone.", r.Errors);
        Assert.Equal(before, File.ReadAllBytes(_shop.Project));
        Assert.False(Directory.Exists(_shop.PathOf("out")));
    }

    [Fact]
    public void Files_go_into_a_folder()
    {
        string Go(string text, params string[] more)
        {
            Assert.Equal(0, _shop.Run([_shop.Script("save.js", $"save('table.csv', '{text}')"), _shop.Project, "--out", _shop.PathOf("out"), .. more]).Code);
            return string.Join(" ", Directory.GetFiles(_shop.PathOf("out")).Select(f => $"{Path.GetFileName(f)}={File.ReadAllText(f)}").Order());
        }
        Assert.Equal("table.csv=ä", Go("ä"));
        // The same text again needs no other file.
        Assert.Equal("table.csv=ä", Go("ä"));
        Assert.Equal("table (2).csv=b table.csv=ä", Go("b"));
        Assert.Equal("table (2).csv=b table.csv=c", Go("c", "--replace"));
        // A script gives names, and no paths.
        Assert.Equal(1, _shop.Run(_shop.Script("save.js", "save('../table.csv', 'x')"), _shop.Project, "--out", _shop.PathOf("out")).Code);
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(_shop.PathOf("out/table.csv"))[..3]);
    }

    [Fact]
    public void Programs_get_json()
    {
        var r = _shop.Run(_shop.Script("json.js", Rename + "log('a'); warn('b'); return { n: 1, list: ['x'] };"), _shop.Project, "--json");
        var json = JsonNode.Parse(r.Out)!;
        Assert.Equal((true, "try", 1, "x", 1), ((bool)json["ok"]!, (string)json["mode"]!, (int)json["value"]!["n"]!, (string)json["value"]!["list"]![0]!, (int)json["changeCount"]!));
        Assert.Equal(["info a", "warning b"], json["log"]!.AsArray().Select(l => $"{l!["kind"]} {l["text"]}"));
        Assert.Equal("", r.Errors);
        json = JsonNode.Parse(_shop.Run(_shop.Script("json.js", "\nfail('no')"), _shop.Project, "--json").Out)!;
        Assert.Equal((false, "no", 2), ((bool)json["ok"]!, (string)json["error"]!["message"]!, (int)json["error"]!["line"]!));
    }

    [Theory]
    [InlineData("requires a script and a project file", "a.js")]
    [InlineData("Unknown option --aply", "a.js", "b.knxproj", "--aply")]
    [InlineData("--param requires a name and a value", "a.js", "b.knxproj", "--param", "x")]
    [InlineData("--time requires a value", "a.js", "b.knxproj", "--time")]
    [InlineData("--time must be a number of seconds greater than 0", "a.js", "b.knxproj", "--time", "0")]
    [InlineData("--bus requires --interface", "a.js", "b.knxproj", "--bus", "read")]
    [InlineData("--bus must be read or write, not full", "a.js", "b.knxproj", "--bus", "full", "--interface", "usb")]
    [InlineData("--bus and --interface require a project file", "a.js", "--session", "x", "--bus", "read")]
    [InlineData("--bus and --interface require a project file", "a.js", "--session", "x", "--interface", "usb")]
    [InlineData("--invitation requires --session", "a.js", "b.knxproj", "--invitation", "x")]
    [InlineData("is not a valid interface address", "a.js", "b.knxproj", "--interface", "1.2.3.4:x")]
    [InlineData("--check cannot be combined", "a.js", "b.knxproj", "--check", "--apply")]
    [InlineData("requires a script and no project file", "a.js", "b.knxproj", "--session", "x")]
    public void A_wrong_command_line_is_explained(string says, params string[] args)
    {
        try { _ = Settings.Read(["run", .. args]); }
        catch (UsageException e) { Assert.Contains(says, e.Message); return; }
        var r = _shop.Run(args);
        Assert.Equal(2, r.Code);
        Assert.Contains(says, r.Errors);
    }

    /// <summary>What a command writes.</summary>
    private string Say(params string[] args)
    {
        var to = new StringWriter();
        var s = Settings.Read([.. args, .. _shop.Own]);
        Assert.Equal(0, (s.Command == "list" ? Program.List(s, to, CancellationToken.None) : Program.Show(s, to, CancellationToken.None)).GetAwaiter().GetResult());
        return to.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void Scripts_that_are_kept_in_the_project_are_there_too()
    {
        using (var file = KnxProject.Open(_shop.Project))
        {
            file.History.Do("Scripts", () =>
            {
                ProjectScripts.Put(file, new("lamps", "/** @name All lamps */\nlog('In the project');", default));
                ProjectScripts.Put(file, new("use", "import \"lamps\";", default));
            });
            file.Save(_shop.Project);
        }
        var before = File.ReadAllBytes(_shop.Project);
        Assert.Contains("In the project", _shop.Run("lamps", _shop.Project).Out);
        Assert.Contains("In the project", _shop.Run("project:use", _shop.Project).Out);
        // One that comes with the program is no other one that could be meant.
        Assert.Contains("bus-values", Say("list", _shop.Project));
        Assert.StartsWith("project:lamps – All lamps\nproject:use\n", Say("list", _shop.Project));
        Assert.DoesNotContain("project:", Say("list"));
        Assert.EndsWith("log('In the project');\n", Say("show", "lamps", _shop.Project));
        Assert.Contains("Script lamps does not exist.", Assert.Throws<Scripting.Binding.ScriptMistake>(() => Say("show", "lamps")).Message);
        Assert.Contains("Script halls does not exist, neither as a saved script nor as a file.", Assert.Throws<Scripting.Binding.ScriptMistake>(() => _shop.Run("halls", _shop.Project)).Message);

        // The user has one too. Those of the project still get their own.
        Directory.CreateDirectory(_shop.PathOf("scripts"));
        File.WriteAllText(_shop.PathOf("scripts/lamps.js"), "log('In the folder');");
        Assert.Contains("Script \"lamps\" exists in the project and as a global script.", Assert.Throws<Scripting.Binding.ScriptMistake>(() => _shop.Run("lamps", _shop.Project)).Message);
        Assert.Contains("In the folder", _shop.Run("global:lamps", _shop.Project).Out);
        Assert.Contains("In the project", _shop.Run("project:lamps", _shop.Project).Out);
        Assert.Contains("In the project", _shop.Run("use", _shop.Project).Out);
        Assert.Contains("lamps\n", Say("list"));
        Assert.Equal(before, File.ReadAllBytes(_shop.Project));

        // And with a session in place of the file.
        _shop.Serve(_shop.Sessions, "house");
        using var anna = SixSeven.Core.Sessions.SessionClient.Begin(_shop.Sessions, "house", KnxProject.Open(_shop.Project), "Anna", "window", _ => { });
        Assert.StartsWith("project:lamps – All lamps\nproject:use\n", Say("list", "--session", "house"));
        Assert.EndsWith("log('In the project');\n", Say("show", "project:lamps", "--session", "house"));
        Assert.Throws<UsageException>(() => Say("list", _shop.Project, "--session", "house"));
        Assert.Throws<UsageException>(() => Say("list", "a", "b"));
        Assert.Throws<UsageException>(() => Say("show"));
    }

    /// <summary>Who starts a script by hand says what it may do, and connects it to the bus.</summary>
    [Fact]
    public void A_script_for_a_file_can_use_the_bus()
    {
        var bus = new VirtualBus();
        var light = new VirtualDevice(0x1101).Empty(0, 0xFA, 1, 2, 3, 4);
        light.Groups[0x0001] = [1];
        bus.Devices.Add(light);
        using var way = new VirtualInterface(bus);
        string[] connected = ["--interface", $"127.0.0.1:{way.Port}"];
        var (read, write) = (_shop.Script("read.js", "return bus.read('0/0/1')"), _shop.Script("write.js", "bus.write('0/0/1', false)"));
        Assert.Contains("bus", _shop.Run([read, _shop.Project, .. connected]).Errors);
        Assert.Contains("Result: true", _shop.Run([read, _shop.Project, "--bus", "read", .. connected]).Out);
        Assert.Contains("has read-only access to the bus", _shop.Run([write, _shop.Project, "--apply", "--bus", "read", .. connected]).Errors);
        Assert.Contains("1 command for the bus, not sent.", _shop.Run([write, _shop.Project, "--bus", "write", .. connected]).Out);
        // It changes nothing in the project, and that is what --check looks for.
        Assert.Equal(0, _shop.Run([write, _shop.Project, "--check", "--bus", "write", .. connected]).Code);
        Assert.Empty(bus.Changes);
        Assert.Contains("1 command sent to the bus.", _shop.Run([write, _shop.Project, "--apply", "--bus", "write", .. connected]).Out);
        Assert.Contains(bus.Said, t => t.Service == Service.GroupValueWrite);
        // The connection is over with the script.
        Assert.True(way.IsClosed);
    }

    /// <summary>What a script has sent cannot be taken back. So it does not begin when it is known that the project cannot be saved after it.</summary>
    [Fact]
    public void A_script_does_not_begin_when_there_is_a_file_already()
    {
        var bus = new VirtualBus();
        using var way = new VirtualInterface(bus);
        var script = _shop.Script("write.js", "bus.write('0/0/1', false)");
        var there = _shop.PathOf("there.knxproj");
        File.WriteAllText(there, "something else");
        string[] To(string file) => [script, _shop.Project, "--to", file, "--bus", "write", "--interface", $"127.0.0.1:{way.Port}"];
        Assert.Equal("File there.knxproj already exists.", Assert.Throws<Scripting.Binding.ScriptMistake>(() => _shop.Run(To(there))).Message);
        Assert.Empty(bus.Said);
        Assert.Matches("^Folder .* does not exist\\.$", Assert.Throws<Scripting.Binding.ScriptMistake>(() => _shop.Run(To(_shop.PathOf("nowhere/new.knxproj")))).Message);
        Assert.Empty(bus.Said);
        Assert.Equal("something else", File.ReadAllText(there));
        Assert.Equal(0, _shop.Run([.. To(there), "--replace"]).Code);
        Assert.Contains(bus.Said, t => t.Service == Service.GroupValueWrite);
    }

    /// <summary>No project can take the place of a folder, not with --replace either.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void Nor_does_it_when_there_is_a_folder_with_that_name(bool isReplacing)
    {
        var bus = new VirtualBus();
        using var way = new VirtualInterface(bus);
        var folder = Directory.CreateDirectory(_shop.PathOf("there")).FullName;
        string[] args = [_shop.Script("write.js", "bus.write('0/0/1', false)"), _shop.Project, "--to", folder, "--bus", "write", "--interface", $"127.0.0.1:{way.Port}"];
        if (isReplacing) args = [.. args, "--replace"];
        Assert.Equal($"{folder} is a folder.", Assert.Throws<Scripting.Binding.ScriptMistake>(() => _shop.Run(args)).Message);
        Assert.Empty(bus.Said);
    }

    /// <summary>The settings of a client from before still start the server. What they say of the bus means nothing.</summary>
    [Theory]
    [InlineData("--bus", "full")]
    [InlineData("--bus", "read", "--interface", "127.0.0.1")]
    [InlineData("--interface", "usb", "--session", "house")]
    public void Older_settings_still_start_the_server(params string[] args) => Assert.Equal((Scripting.BusAccess.None, true), (Settings.Read(["mcp", .. args]).Bus, Settings.Read(["mcp", .. args]).HasBus));

    [Fact]
    public void A_password_comes_from_the_environment()
    {
        using var shop = new Workshop("secret");
        var script = shop.Script("rename.js", Rename);
        Assert.Contains("KNX_PROJECT_PASSWORD", Assert.Throws<Scripting.Binding.ScriptMistake>(() => shop.Run(script, shop.Project)).Message);
        try
        {
            Environment.SetEnvironmentVariable("KNX_PROJECT_PASSWORD", "wrong");
            Assert.Contains("is not valid for house.knxproj", Assert.Throws<Scripting.Binding.ScriptMistake>(() => shop.Run(script, shop.Project)).Message);
            Environment.SetEnvironmentVariable("KNX_PROJECT_PASSWORD", "secret");
            Assert.Equal(0, shop.Run(script, shop.Project, "--apply").Code);
        }
        finally { Environment.SetEnvironmentVariable("KNX_PROJECT_PASSWORD", null); }
        // It is protected as before.
        Assert.Throws<PasswordException>(() => KnxProject.Open(shop.Project));
        using var file = KnxProject.Open(shop.Project, "secret");
        Assert.Contains("\"New\"", file.Data.ToString());
    }
}
