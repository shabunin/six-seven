using SixSeven.Core.Sessions;
using SixSeven.Sdk.Tests;

namespace SixSeven.Scripts.Tests;

/// <summary>The products of manufacturers and new projects, as an agent uses them.</summary>
public sealed class CatalogTests : IDisposable
{
    private readonly Workshop _shop = new();
    public void Dispose() => _shop.Dispose();
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private void Put(string name, string maker = "M-00FA")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_shop.PathOf(name))!);
        File.WriteAllBytes(_shop.PathOf(name), Sample.Zip(maker: maker).ToArray());
    }

    /// <summary>The identifiers of all products that are shown.</summary>
    private static string[] Ids(string said) => [.. said.Split('\n').Where(l => l.Contains(", id ", StringComparison.Ordinal)).Select(l => l[(l.LastIndexOf(", id ", StringComparison.Ordinal) + 5)..])];

    [Fact]
    public async Task Reads_files_and_says_which_cannot_be_read()
    {
        Put("products/a.knxprod");
        Put("products/b.knxprod", "M-00FB");
        await File.WriteAllTextAsync(_shop.PathOf("products/bad.knxprod"), "This is no product.", Cancel);
        await using var a = await _shop.Agent();
        Assert.StartsWith("The catalog is empty.", await a.Do("products"));
        Assert.Contains("is not in the folder", await a.Fail("products", new { read = "/etc" }));
        Assert.Contains("is not in the folder", await a.Fail("products", new { read = "../other" }));
        Assert.Contains("There is no file or folder nothing", await a.Fail("products", new { read = "nothing" }));

        var news = await a.Do("products", new { read = "products" });
        Assert.Matches(@"^Read: \d+ products from 2 files\.\n1 file cannot be read:\n  bad\.knxprod: ", news);
        var all = await a.Do("products");
        var count = Ids(all).Length;
        Assert.True(count >= 2, all);
        // The manufacturer stands once above its products. Here two have the same name.
        Assert.Single(all.Split('\n'), l => !l.StartsWith(' '));
        Assert.Equal(["M-00FA", "M-00FB"], Ids(all).Select(i => i[..6]).Distinct().Order());
        var one = await a.Do("products", new { limit = 1 });
        Assert.Single(Ids(one));
        Assert.EndsWith($"\n… and {count - 1} more. Search with more words.", one);
        Assert.StartsWith("No product fits.", await a.Do("products", new { search = "no such thing" }));
        Assert.StartsWith("No product fits.", await a.Do("products", new { medium = "RF" }));
        Assert.NotEmpty(Ids(await a.Do("products", new { order_number = "sw-2", medium = "tp" })));
        // It can be read and looked at in one call.
        Assert.Contains(", id M-00FA_", await a.Do("products", new { read = "products/a.knxprod", search = "2-fold" }));
        // What the user has in the program stays as it is.
        Assert.False(File.Exists(_shop.PathOf("catalog/products.json")));
    }

    /// <summary>Project files have products in them too. But a project is opened by its session only.</summary>
    [Fact]
    public async Task Takes_no_products_out_of_project_files()
    {
        await using var a = await _shop.Agent();
        Assert.Equal("There are no product files (.knxprod) in the folder.", await a.Fail("products", new { read = "." }));
        Assert.Equal("There are no product files (.knxprod) in house.knxproj.", await a.Fail("products", new { read = "house.knxproj" }));
        Put("a.knxprod");
        Assert.Matches(@"^Read: \d+ products? from 1 file\.$", await a.Do("products", new { read = "." }));
    }

    [Fact]
    public async Task A_new_project_has_a_session_and_no_file()
    {
        await using var a = await _shop.Agent();
        Assert.Contains("There are no master data of KNX yet", await a.Fail("create_project", new { name = "X" }));
        Put("a.knxprod");
        await a.Do("products", new { read = "a.knxprod" });
        Assert.Contains("\"wifi\" is not possible for backbone. It is ip or tp.", await a.Fail("create_project", new { name = "X", backbone = "wifi" }));
        Assert.Contains("needs a name", await a.Fail("create_project", new { name = " " }));

        var said = await a.Do("create_project", new { name = "X/Y", first_line = "none", group_addresses = "free" });
        var session = _shop.Sessions.All().Single(s => s.Project == "X/Y").Name;
        Assert.StartsWith($"The project X/Y is made, and is open in the session {session}. You are AI agent (no owner) there. Your level is “Minimal”", said);
        Assert.Equal("X/Y 0", await a.Look("`${project.name} ${project.devices.length}`", session));
        Assert.Equal(["a.knxprod", "house.knxproj"], Directory.GetFiles(_shop.Folder).Select(Path.GetFileName).Order());
        Assert.Contains("It has no file yet.", await a.Do("describe_project", new { project = session }));
        // Both can be meant now.
        Assert.Contains($"{session} – session of X/Y, not saved, with AI agent (no owner)\nhouse.knxproj", await a.Do("describe_project"));
        Assert.Contains($"Say which project is meant: {session}, house.knxproj.", await a.Fail("run_script", new { code = "1" }));

        // Somebody comes, takes the agent over, and it saves the project where it is told to.
        using var anna = SessionClient.Attach(_shop.Sessions, session, "Anna", "window", _ => { });
        while (anna.People.Count < 2) { anna.Pump(); await Task.Delay(5, Cancel); }
        anna.TakeOver(anna.Others.Single());
        while (anna.Others.Single().Owner == null) { anna.Pump(); await Task.Delay(5, Cancel); }
        anna.Allow(anna.Others.Single(), AgentLevel.ProjectOnly);
        await a.Hear("Your level is “Project”", () => a.Do("describe_project", new { project = session }));
        Assert.Contains("has no file yet", await a.Fail("save_project", new { project = session }));
        Assert.StartsWith($"Saved: {_shop.PathOf("mine.knxproj")}", await a.Do("save_project", new { project = session, file = "mine" }));
        Assert.Equal("X/Y", _shop.Ask("mine.knxproj", "project.name"));
        Assert.Contains("is not in the folder", await a.Fail("save_project", new { project = session, file = "../mine" }));
    }

    /// <summary>A product, its device and the links are one script and one step.</summary>
    [Fact]
    public async Task Products_come_with_the_script_that_uses_them()
    {
        Put("a.knxprod", "M-00FB");
        await using var a = await _shop.Agent();
        await a.Do("products", new { read = "a.knxprod" });
        await a.Do("create_project", new { name = "New" });
        var project = _shop.Sessions.All().Single(s => s.Project == "New").Name;
        using var anna = SessionClient.Attach(_shop.Sessions, project, "Anna", "window", _ => { });
        await using var b = await _shop.Agent("--session", project, "--invitation", anna.Invite(AgentLevel.ProjectOnly));
        // Each program reads the files that it needs.
        await b.Do("products", new { read = "." });
        var id = Ids(await b.Do("products", new { order_number = "SW2" })).First(i => i.StartsWith("M-00FB", StringComparison.Ordinal));
        Assert.Contains("There is no product \"nothing\" in the catalog", await b.Fail("run_script", new { code = "project.addProduct('nothing')", mode = "apply" }));
        var said = await b.Apply($"project.addProduct('{id}'); project.line('1.1').addDevice('{id}', {{ number: 77, name: 'Lamp' }}).objects[0].link(project.ensureAddress('0/0/1', 'Kitchen', '1.001'))");
        Assert.Contains("add Product ", said);
        var file = anna.File;
        while (file.Data.Descendants(file.Ns + "DeviceInstance").All(d => (string?)d.Attribute("Address") != "77")) { anna.Pump(); await Task.Delay(5, Cancel); }
        Assert.NotNull(file.FindProduct(id));
        Assert.Single(anna.Steps);
        Assert.StartsWith("Taken back: ", await b.Do("undo"));
        // In a session a product stays: somebody else may use it by now.
        Assert.Equal("1 0 0", await b.Look("`${project.products.length} ${project.devices.length} ${project.addresses.length}`"));
    }
}
