namespace SixSeven.Scripting.Tests;

/// <summary>What the editor offers while somebody writes. The place is where the | is.</summary>
public sealed class CodeHelpTests
{
    private static IReadOnlyList<Suggestion> At(string code, out string begun)
    {
        var at = code.IndexOf('|');
        code = code.Remove(at, 1);
        var all = CodeHelp.At(code, at, out var start);
        begun = code[start..at];
        return all;
    }

    [Theory]
    [InlineData("project.|", "devices", "addAddress")]
    [InlineData("project.dev|", "devices", "device")]
    [InlineData("project.device('1.1.1').|", "objects", "serialNumber")]
    [InlineData("project.device('1.1.1')?.space?.|", "path", "usage")]
    [InlineData("project.devices.|", "filter", "map")]
    [InlineData("project.devices[0].|", "objects")]
    [InlineData("project.devices.filter(d => d.|", "address")]
    [InlineData("project.devices.filter((d, i) => d.space && d.|", "address")]
    [InlineData("project.devices.filter(d => d.name.includes(')')).find(x => x.|", "address")]
    [InlineData("project.devices.map(d => d.space).filter(s => s.|", "usage")]
    [InlineData("project.devices.flatMap(d => d.objects).filter(o => !o.isLinked).map(o => o.|", "isLinked", "link")]
    [InlineData("const d = project.device('1.1.1');\nd.|", "objects")]
    [InlineData("const all = project.addresses.filter(a => !a.dpt);\nfor (const a of all) a.|", "dpt")]
    [InlineData("for (const o of project.device('1.1.1').objects) {\n  o.link(o.links[0]);\n  o.|", "sending")]
    [InlineData("const { devices } = project;\ndevices[0].|", "objects")]
    [InlineData("project\n  .devices\n  .|", "filter")]
    [InlineData("const name = project.name;\nname.|", "startsWith")]
    [InlineData("`${project.|", "devices")]
    [InlineData("|", "project", "log", "const")]
    [InlineData("const kitchen = 1;\nkit|", "kitchen")]
    [InlineData("project.devices.forEach(device => { dev|", "device")]
    [InlineData("project.device('1.1.1').object(1).link('1/1/1', { |", "sending")]
    [InlineData("project.device('1.1.1').copy({ count: 2, |", "links", "space")]
    [InlineData("project.addSpace(\"|", "floor", "room")]
    [InlineData("csv.|", "parse", "stringify")]
    // In a loop over a list the name before it is no new one.
    [InlineData("for (const device of project.devices) {\n  project.|", "devices", "addAddress")]
    [InlineData("for (const device of project.devices) {\n  log(device.|", "address", "name")]
    [InlineData("project.devices.filter(d => d.space).forEach(d => { project.|", "devices")]
    [InlineData("console.|", "log", "warn", "clear")]
    public void Offers(string code, params string[] names)
    {
        var all = At(code, out _).Select(s => s.Name).ToList();
        Assert.All(names, n => Assert.Contains(n, all));
        Assert.Equal(all.Distinct().Count(), all.Count);
    }

    [Fact]
    public void Tells_what_the_functions_of_lists_and_texts_do()
    {
        var filter = Assert.Single(At("project.devices.|", out _), s => s.Name == "filter");
        Assert.Equal(("filter(condition: (item, index) => boolean): item[]", "Elements that meet the condition."), (filter.Signature, filter.Text));
        var split = Assert.Single(At("project.name.|", out _), s => s.Name == "split");
        Assert.Equal(("split(separator: string | RegExp): string[]", "Splits the text at the separator."), (split.Signature, split.Text));
    }

    [Theory]
    [InlineData("// project.|")]
    [InlineData("/* project.|")]
    [InlineData("log('project.|")]
    [InlineData("unknown.|")]
    [InlineData("1.|")]
    [InlineData("project.device('1.1.1').remove().|")]
    [InlineData("const x = params.a;\nx.|")]
    public void Says_nothing_where_it_does_not_know(string code) => Assert.Empty(At(code, out _));

    [Fact]
    public void Explains_names_and_calls()
    {
        const string code = "const d = project.device('1.1.1'); d.set('Delay', 5)";
        var device = CodeHelp.About(code, code.IndexOf("device('"))!;
        Assert.Equal(("device(address: string): Device", "Device with this address, for example \"1.1.5\", or with this name if it is unique."), (device.Signature, device.Text));
        Assert.Equal("d: Device", CodeHelp.About(code, 6)!.Signature);
        Assert.Null(CodeHelp.About(code, code.IndexOf("Delay") + 1));
        var (f, n) = CodeHelp.Call(code, code.Length - 1)!.Value;
        Assert.Equal(("set", 1), (f.Name, n));
        Assert.Null(CodeHelp.Call(code, 5));
    }
}
