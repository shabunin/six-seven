using System.Xml.Linq;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Scripting.Tests;

/// <summary>What was added for the rest of a project: status, dates, tags, IP settings, moving and copying.</summary>
public sealed class ProjectTests : IDisposable
{
    private readonly Desk _desk = new();
    public void Dispose() => _desk.Dispose();

    /// <summary>Each changes something, tells it, and leaves nothing behind when it was a trial or is undone.</summary>
    [Theory]
    [InlineData("project.status = 'tested'; project.status", "tested")]
    [InlineData("project.type = 'hotel'; project.type", "hotel")]
    [InlineData("project.startDate = '2026-05-31'; project.startDate.slice(0, 7)", "2026-05")]
    [InlineData("project.endDate = new Date(2027, 1, 15); project.endDate.slice(0, 7)", "2027-02")]
    [InlineData("project.multicastAddress = '224.0.24.1'; project.multicastAddress", "224.0.24.1")]
    [InlineData("project.addTag('Urgent', '#FF8800'); project.addTag('Urgent'); project.tags", "[\"Urgent\"]")]
    [InlineData("project.addHistory('Checked', 'All of it'); project.history.at(-1).detail", "All of it")]
    [InlineData("const l = project.line('1.1'); l.status = 'editing'; l.extraAddresses = ['5/0/1', '5/0/2']; l.extraAddresses = ['5/0/2', '5/0/3']; l.extraAddresses", "[\"5/0/2\", \"5/0/3\"]")]
    [InlineData("const a = project.addArea(7, 'Seven'); project.line('1.1').moveTo(a, 4); project.devices.map(d => d.address)", "[\"7.4.1\", \"7.4.2\"]")]
    [InlineData("const l = project.line('1.1'); l.addSegment('Two').put('1.1.2'); l.segments[1].remove(); [l.segments.length, l.devices.map(d => d.address)]", "[1, [\"1.1.1\"]]")]
    [InlineData("project.area(1).status = 'accepted'; project.area(1).status", "accepted")]
    [InlineData("const d = project.device('1.1.1'); d.status = 'finishedDesign'; d.status", "finishedDesign")]
    [InlineData("const d = project.device('1.1.2'); d.set('delay', 7); d.set('channels', 'one'); [d.resetParameters() > 0, d.resetParameters(), d.allParameters.every(p => p.isDefault)]", "[true, 0, true]")]
    [InlineData("const d = project.device('1.1.2'), c = d.copy()[0]; d.set('channels', 'two'); d.set('delay', 9); const odd = c.copyParametersFrom(d); [odd.length, c.get('delay'), c.parameter('channels').text]", "[0, 9, \"two\"]")]
    [InlineData("const g = project.group('0/0'); g.security = 'on'; g.security", "on")]
    [InlineData("const m = project.addGroup(9, 'Nine'); project.group('0/0').moveTo(m, 3); project.address('Kitchen').address", "9/3/1")]
    [InlineData("const s = project.space('Kitchen'); s.status = 'editing'; s.line = '1.1'; s.line.address", "1.1")]
    [InlineData("const f = project.space('Kitchen').addFunction('Lamp'); f.comment = 'new'; f.status = 'editing'; f.defaultGroup = '0/0'; f.moveTo(project.ensureSpace('House/Bath')); [f.space.name, f.defaultGroup.address]", "[\"Bath\", \"0/0\"]")]
    [InlineData("const a = project.addTrade('A'), b = project.addTrade('B'); b.moveTo(a); b.comment = 'x'; b.path", "A/B")]
    public void Changes_more(string code, string value)
    {
        var before = _desk.Text;
        Assert.True(_desk.Run(code, ScriptMode.Trial) is { IsOk: true, ChangeCount: > 0 });
        Assert.Equal(before, _desk.Text);
        Assert.Equal(value, _desk.Value(code));
        Assert.NotEqual(before, _desk.Text);
        _desk.Model.Project.UndoManager.Undo();
        Assert.Equal(before, _desk.Text);
    }

    [Theory]
    [InlineData("project.device('1.1.1').needsDownload", "true")]
    [InlineData("project.device('1.1.1').ip", null)]
    [InlineData("project.device('1.1.1').interfaces.length", "0")]
    [InlineData("project.device('1.1.1').extraAddresses", "[]")]
    [InlineData("project.device('1.1.2').parameter('delay').default", "5")]
    [InlineData("project.products[0].media", "[\"TP\"]")]
    [InlineData("project.products[0].isCoupler", "false")]
    [InlineData("project.files", "[]")]
    public void Tells_more(string code, string? value) => Assert.Equal(value, _desk.Value(code));

    [Theory]
    [InlineData("project.startDate = 'some day'", "a date, for example \"2026-05-31\"")]
    [InlineData("project.multicastAddress = '10.0.0.1'", "is not a valid multicast address")]
    [InlineData("project.addTag('A', 'red')", "is not a valid color")]
    [InlineData("project.device('1.1.1').setIp({ address: '10.0.0.5' })", "is not an IP device")]
    [InlineData("project.device('1.1.1').secureCommissioning = true", "does not support KNX Secure")]
    [InlineData("project.group('0').moveTo('2')", "is a main group")]
    [InlineData("const t = project.addTrade('A'); t.moveTo(t)", "into itself")]
    [InlineData("project.line('1.1').extraAddresses = ['x']", "is not a valid group address")]
    [InlineData("project.line('1.1').segments[0].remove()", "")]
    [InlineData("project.device('1.1.2').moveTo(project.line('1.1'), 300)", "The device number must be between 0 and 255, not 300")]
    [InlineData("project.device('1.1.2').moveTo(project.line('1.1'), -1)", "The device number must be between 0 and 255, not -1")]
    [InlineData("project.device('1.1.2').moveTo(project.addArea(7, 'Seven').addLine(4, 'Four'), 256)", "The device number must be between 0 and 255, not 256")]
    public void Says_what_is_wrong(string code, string message)
    {
        var before = _desk.Text;
        Assert.Contains(message, _desk.Error(code));
        Assert.Equal(before, _desk.Text);
    }

    /// <summary>What a script reads as the value that the manufacturer gave is what it can write. So a parameter goes back to it, of whatever kind it is.</summary>
    [Theory]
    [InlineData("<TypeColor Space=\"RGB\" />", "#FF8000", "#0000FF")]
    [InlineData("<TypeRawData MaxSize=\"4\" />", "AQID", "0A0B")]
    [InlineData("<TypeText SizeInBit=\"64\" />", "Hall", "Bath")]
    public void A_parameter_goes_back_to_what_its_maker_gave_it(string type, string given, string other)
    {
        using var desk = new Desk(Sample.Program
            .Replace("<TypeNumber SizeInBit=\"8\" Type=\"unsignedInt\" minInclusive=\"0\" maxInclusive=\"60\" />", type, StringComparison.Ordinal)
            .Replace("SuffixText=\"s\" Value=\"5\"", $"Value=\"{given}\"", StringComparison.Ordinal));
        Assert.Equal("[true, true, true, true]", desk.Value($"""
            const d = project.device('1.1.2'), p = d.parameter('delay'), was = p.value;
            p.value = '{other}';
            const changed = !p.isDefault && p.value != was;
            p.reset();
            const back = p.isDefault && p.value == was;
            p.value = '{other}';
            [changed, back, d.resetParameters() > 0, p.isDefault && p.value == was]
            """));
        // The project holds only the values that are not those of the manufacturer.
        Assert.DoesNotContain(desk.Model.File.Data.Descendants(desk.Model.Ns + "ParameterInstanceRef"), e => ((string?)e.Attribute("RefId"))?.EndsWith("P-2_R-2", StringComparison.Ordinal) == true);
    }

    /// <summary>What a script brings in it can use at once. All of it is one step.</summary>
    [Fact]
    public async Task A_product_and_its_device_come_together()
    {
        // The same product of another manufacturer, which the project does not have.
        var file = Path.Combine(_desk.Folder, "other.knxprod");
        await File.WriteAllBytesAsync(file, Sample.Zip(maker: "M-00FB").ToArray(), TestContext.Current.CancellationToken);
        var project = _desk.Model.File;
        project.Master.Descendants(project.Ns + "Manufacturers").Single().Add(new XElement(project.Ns + "Manufacturer", new XAttribute("Id", "M-00FB"), new XAttribute("KnxManufacturerId", 251), new XAttribute("Name", "Another one")));
        using var products = ProductDatabase.Open(file);
        var all = products.Entries().Select(e => e with { File = file }).ToList();
        _desk.Model.Project.Root.Host = new Host(null, all);
        var id = all.First(e => e.OrderNumber == "SW2").Id;
        var before = _desk.Text;
        var code = $$"""
            const known = project.products.length, p = project.addProduct("{{id}}");
            const d = project.line("1.1").addDevice("{{id}}", { number: 7, name: "New" });
            d.set("channels", "two");
            d.objects.at(-1).link(project.ensureAddress("0/0/9", "Lamp", "1.001"));
            [p.orderNumber, project.products.length - known, project.addProduct("{{id}}").id === p.id, d.objects.at(-1).links.join()]
            """;
        var trial = _desk.Run(code, ScriptMode.Trial);
        Assert.True(trial.IsOk, $"{trial.Error}");
        Assert.Contains(trial.Changes, c => c.What.StartsWith("Product ", StringComparison.Ordinal));
        Assert.Equal(before, _desk.Text);
        Assert.Equal("[\"SW2\", 1, true, \"0/0/9 Lamp\"]", _desk.Value(code));
        Assert.Equal("1.1.7 New", _desk.Value($"`${{project.device('1.1.7')}}`"));
        _desk.Model.Project.UndoManager.Undo();
        Assert.Equal(before, _desk.Text);

        Assert.Contains("Product \"nothing\" is missing in the catalog", _desk.Error("project.addProduct('nothing')"));
        // Without an id it may be one of several.
        _desk.Model.Project.Root.Host = new Host(null, [.. all, all.First(e => e.Id == id) with { Id = id + "-2", Program = "Other" }]);
        Assert.Contains($"Specify the id: {id} (", _desk.Error("project.addProduct('SW2')"));
        File.Delete(file);
        Assert.Contains("other.knxprod", _desk.Error($"project.addProduct('{id}')"));
        Assert.Equal(before, _desk.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shows_no_secrets(bool isShort)
    {
        // Keys and passwords are for the program alone. Nobody can hand them to somebody else with a script.
        var all = Binding.TypeScript.Declare(isShort);
        foreach (var word in new[] { "password:", "toolKey", "bcuKey", "readonly key:", "backboneKey", "authenticationCode" }) Assert.DoesNotContain(word, all, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Agents pay for each word that they read, but nothing may be missing.</summary>
    [Fact]
    public void Tells_agents_the_same_in_fewer_words()
    {
        var (all, few) = (Binding.TypeScript.Declare(), Binding.TypeScript.Declare(true));
        Assert.True(few.Length < all.Length * 0.85, $"{few.Length} of {all.Length}");
        foreach (var type in Binding.TypeScript.Types.Prepend(Binding.TypeScript.Globals))
        {
            var text = Binding.TypeScript.Declare(type, true);
            foreach (var m in type.Members) Assert.Contains($"{m.Name}", text, StringComparison.Ordinal);
            // Which of them can be set is still to be seen.
            var fixedOnes = type.Members.Where(m => !m.IsMethod && !m.IsWritable).ToList();
            if (type != Binding.TypeScript.Globals) Assert.Equal(fixedOnes.Count > 0, text.Contains("  // cannot be set:\n", StringComparison.Ordinal));
            foreach (var m in fixedOnes.Where(_ => type != Binding.TypeScript.Globals)) Assert.True(text.IndexOf("cannot be set", StringComparison.Ordinal) < text.IndexOf($"\n  {m.Name}", StringComparison.Ordinal), m.Name);
        }
        var r = _desk.Runner.Run(new("table([{ name: 'Lamp', n: 1 }, { name: 'Blind of the kitchen' }])") { IsShort = true });
        Assert.Equal("name | n\nLamp | 1\nBlind of the kitchen |", Assert.Single(r.Lines).Text);
    }

    /// <summary>Only what the name and the type of a member say already is left out for agents.</summary>
    [Theory]
    [InlineData("Project", "device", "Device with this address, for example \"1.1.5\", or with this name if it is unique")]
    [InlineData("Project", "findDevice", null)]
    [InlineData("Project", "find", "Device, group address, group, space, line or area with this identifier, or null if it does not exist")]
    [InlineData("Bus", "findSerial", "Individual address of the device with this serial number (12 hexadecimal digits), or null if it does not respond")]
    [InlineData("Area", "lines", null)]
    [InlineData("Area", "devices", "All devices of the area")]
    [InlineData("Device", "line", null)]
    [InlineData("Device", "space", "Room, cabinet or other space of the device, or null. Set it to move the device")]
    public void Leaves_out_for_agents_what_a_name_says(string type, string member, string? text)
    {
        var all = Binding.TypeScript.Declare(Binding.TypeScript.Types.Single(t => t.Name == type), true).Split('\n');
        var line = all.Single(l => l.StartsWith($"  {member}(", StringComparison.Ordinal) || l.StartsWith($"  {member}:", StringComparison.Ordinal));
        Assert.Equal(text, line.Split(" // ") is [_, var told] ? told : null);
    }
}
