using System.Diagnostics;
using System.Text.Json;
using SixSeven.Sdk.Tests;

namespace SixSeven.Program.Tests;

/// <summary>What the programs read from another program and write for one is UTF-8, whatever the console or the system has.</summary>
public sealed class EncodingTests : SeveralPeople
{
    /// <summary>No old code page has all of it: some have the word, others the letter, and the arrow is a control character in them.</summary>
    private const string Name = "Жалюзи ä →";

    public EncodingTests()
    {
        var model = Sample.Open();
        using var file = model.File;
        model.Project.DefaultInstallation.AllDevices.Of<Knx.Ets.Sdk.Project.Device>().First().Name = Name;
        file.Save(House);
        Directory.CreateDirectory(At("scripts"));
        File.WriteAllText(At("scripts/blinds.js"), $"""
            /** @name {Name} */
            const blinds = project.device('1.1.1');
            blinds.comment = '{Name}';
            log('Half of a letter: \uD83D');
            return blinds.name;
            """);
    }

    private string House => At("house.knxproj");

    private static Task<(int Code, string Output, string Errors)> Run(ProcessStartInfo how, string input = "")
    {
        // This is for Linux and macOS what the code page of the console is on Windows.
        how.Environment["LC_ALL"] = "en_US.ISO-8859-1";
        return BuiltProgram.Run(how, input);
    }

    private Task<(int Code, string Output, string Errors)> Scripts(params string[] arguments) => From("", arguments);
    private Task<(int Code, string Output, string Errors)> From(string input, params string[] arguments) =>
        Run(BuiltProgram.How(BuiltProgram.Scripts, [.. arguments, "--scripts", At("scripts"), "--sessions-in", _store.Folder]), input);
    private Task<(int Code, string Output, string Errors)> Window(params string[] arguments) => Run(BuiltProgram.How(BuiltProgram.Window, [.. arguments, "--data", _folder]));

    [Fact]
    public async Task The_json_has_all_letters()
    {
        var (code, output, errors) = await Scripts("run", "blinds", House, "--json");
        Assert.Equal((0, ""), (code, errors));
        var said = JsonDocument.Parse(output).RootElement;
        var change = said.GetProperty("changes")[0];
        Assert.Equal((Name, $"Device 1.1.1 {Name}", $"comment: \"\" → \"{Name}\""), (said.GetProperty("value").GetString(), change.GetProperty("what").GetString(), change.GetProperty("detail").GetString()));
    }

    [Fact]
    public async Task The_words_have_all_letters_too()
    {
        var (code, output, errors) = await Scripts("run", "blinds", House);
        Assert.Equal((0, ""), (code, errors));
        Assert.Contains($"Device 1.1.1 {Name}: comment: \"\" → \"{Name}\"", output);
        // A script can cut a letter in two. That is no reason to fail.
        Assert.Contains("Half of a letter: \uFFFD\n", output);
        File.WriteAllText(At("fail.js"), $"fail('{Name}')");
        (code, output, errors) = await Scripts("run", At("fail.js"), House);
        Assert.Equal((1, ""), (code, output));
        Assert.Contains(Name, errors);
    }

    /// <summary>It may begin with a BOM, as a file may.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_script_from_the_standard_input_has_all_letters(bool hasMark)
    {
        var (code, output, errors) = await From($"{(hasMark ? "\uFEFF" : "")}return ['Жалюзи'.length, 'ä→'.length, project.device('1.1.1').name === '{Name}'];", "run", "-", House, "--json");
        Assert.Equal((0, ""), (code, errors));
        Assert.Equal("[6,2,true]", JsonSerializer.Serialize(JsonDocument.Parse(output).RootElement.GetProperty("value")));
    }

    [Fact]
    public async Task Lists_have_all_letters()
    {
        ServeWhenNeeded();
        var a = Begin("Жанна");
        a.Client.BeginDraft(Name);
        Same(a);
        var all = await Task.WhenAll(Scripts("list"), Scripts("show", "blinds"), Scripts("api"), Scripts("sessions"), Window("--sessions"), Window("--session", "Жалюзи"));
        Assert.Equal([0, 0, 0, 0, 0, 1], all.Select(r => r.Code));
        Assert.Contains($"blinds – {Name}\n", all[0].Output);
        Assert.Equal(File.ReadAllText(At("scripts/blinds.js")) + "\n", all[1].Output);
        Assert.Contains("declare const project: Project;", all[2].Output);
        foreach (var (_, output, _) in all[3..5])
        {
            Assert.Contains("with Жанна", output);
            Assert.Contains($"draft “{Name}” of Жанна", output);
        }
        Assert.Equal("Session Жалюзи does not exist. See --sessions.\n", all[5].Errors);
    }

    /// <summary>It belongs to all that run in the console, before the program and after it.</summary>
    [Fact]
    public async Task The_console_keeps_its_code_page()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("Only the console of Windows has a code page."); return; }
        var how = BuiltProgram.How(BuiltProgram.Scripts);
        // The number stands behind words in the language of the system.
        how.Arguments = $"""
            /d /s /c "chcp 866 >nul & "{how.FileName}" show blinds --scripts "{At("scripts")}" & for /f "tokens=2 delims=:." %a in ('chcp') do @echo%a"
            """;
        how.FileName = "cmd.exe";
        Assert.Equal((0, File.ReadAllText(At("scripts/blinds.js")) + "\n866\n", ""), await Run(how));
    }
}
