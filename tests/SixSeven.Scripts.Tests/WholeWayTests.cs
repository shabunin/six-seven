using System.Text.Json;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core.Sessions;
using SixSeven.Sdk.Tests;

namespace SixSeven.Scripts.Tests;

/// <summary>An agent and a person make an installation from nothing, all of it over the protocol.</summary>
public sealed class WholeWayTests : IDisposable
{
    private readonly Workshop _shop = new(isEmpty: true);
    public void Dispose() => _shop.Dispose();
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task From_an_empty_folder_to_a_loaded_device()
    {
        var bus = new VirtualBus();
        // As it comes out of its box: without an address.
        var lamp = new VirtualDevice(0xFFFF).Empty(0, 0xFA, 1, 2, 3, 4);
        bus.Devices.Add(lamp);
        using var way = new VirtualInterface(bus);
        await using var a = await _shop.Agent();

        // The catalog.
        Assert.Contains("There is no project.", await a.Fail("describe_project"));
        Assert.Contains("Read any product file (.knxprod) with products first", await a.Fail("create_project", new { name = "My house" }));
        Directory.CreateDirectory(_shop.PathOf("products"));
        await File.WriteAllBytesAsync(_shop.PathOf("products/lamps.knxprod"), Sample.Zip().ToArray(), Cancel);
        await a.Do("products", new { read = "products" });
        var said = await a.Do("products", new { medium = "TP" });
        var product = said.Split('\n').First(l => l.Contains("SW2", StringComparison.Ordinal)).Split(", id ")[1];

        // The project. It has a session at once, and Anna comes to it and takes the agent over.
        await a.Do("create_project", new { name = "My house" });
        var session = _shop.Sessions.All().Single().Name;
        using var anna = SessionClient.Attach(_shop.Sessions, session, "Anna", "window", _ => { });
        async Task Until(Func<bool> isIt) { for (var i = 0; !isIt(); i++) { anna.Pump(); Assert.True(i < 1500, string.Join(", ", anna.People)); await Task.Delay(10, Cancel); } }
        await Until(() => anna.Others.Any());
        anna.TakeOver(anna.Others.Single());
        await Until(() => anna.Others.Single().Owner == "Anna");
        anna.Allow(anna.Others.Single(), AgentLevel.ProjectAndBus);
        await a.Hear("Your level is “Project and bus”");
        await a.Apply($$"""
            project.addProduct("{{product}}");
            const lamp = project.line("1.1").addDevice("{{product}}", { number: 2, name: "Lamp" });
            lamp.set("channels", "two");
            lamp.set("delay", 7);
            lamp.objects.at(-1).link(project.ensureAddress("0/0/2", "Lamp, switch", "1.001"));
            """);
        await a.Do("save_project", new { file = "My house" });
        // A project has a log when the user turns it on.
        anna.File.History.Do("Turn on the log", () => anna.File.Tracing.Level = Core.TraceLevel.Detailed);

        // The bus. Anna is asked before each thing that changes something there.
        async Task<string> Allowed(Task<string> what, string question)
        {
            await Until(() => anna.Questions.Count == 1);
            Assert.StartsWith(question, House.Text(anna.Questions[0]), StringComparison.Ordinal);
            anna.Answer(anna.Questions[0], true);
            await Until(() => anna.Questions.Count == 0);
            return await what;
        }
        await Allowed(a.Do("connection", new { action = "connect", to = $"127.0.0.1:{way.Port}" }), "Connect: connect the session to the bus through 127.0.0.1");
        Assert.Contains("1.1.2 Lamp – all: its address, the whole program with parameters and group addresses; does not answer", await a.Do("change_devices", new { devices = new[] { "1.1.2" }, @try = true }));
        Assert.Empty(bus.Changes);
        said = await Allowed(a.Do("change_devices", new { devices = new[] { "1.1.2" } }), "Load: Download all 1.1.2 Lamp [1.1.2 Lamp: its address, the whole program with parameters and group addresses]");
        Assert.Contains("SOMEBODY HAS TO PRESS A BUTTON: the programming button of the device that is to be 1.1.2, and of no other. Tell the user at once.", said);
        lamp.IsProgramming = true;
        var id = int.Parse(said.Split(',')[0]["Job ".Length..], System.Globalization.CultureInfo.InvariantCulture);
        Assert.StartsWith("1.1.2: Loaded.", await a.Do("job", new { id, wait_seconds = 30 }));
        Assert.Equal(0x1102, lamp.Address);
        Assert.Equal("0207", Convert.ToHexString(lamp.Loaded(4, 2)));

        Assert.Equal("The same as in the project: 1.1.2", await a.Do("ask_devices", new { what = "compare", devices = new[] { "1.1.2" } }));
        Assert.Contains("0/0/2", await a.Do("ask_devices", new { what = "groups", devices = new[] { "1.1.2" } }));

        // What is heard has the names and values of the project.
        var before = long.Parse((await a.Do("telegrams", new { limit = 1 })).Split("Last number: ")[1], System.Globalization.CultureInfo.InvariantCulture);
        await Allowed(a.Do("run_script", new { code = "bus.write('0/0/2', true)", mode = "apply", about = "Try the lamp" }), "Write: Try the lamp [0/0/2 Lamp, switch: On]");
        Assert.Contains("→ 0/0/2 Lamp, switch write On [sent by AI agent (Anna)]", await a.Do("telegrams", new { after = before, address = "0/0/2" }));

        // What was loaded is in the file, and in the log of the project.
        await a.Do("save_project");
        using var saved = Core.KnxProject.Open(_shop.PathOf("My house.knxproj"));
        var device = saved.Data.Descendants(saved.Ns + "DeviceInstance").Single();
        Assert.All(new[] { "IndividualAddressLoaded", "ApplicationProgramLoaded", "ParametersLoaded", "CommunicationPartLoaded" }, f => Assert.Equal("true", (string?)device.Attribute(f)));
        Assert.Contains(saved.Tracing.Entries, e => e.Text == "Download all: 1.1.2 Lamp" && e.Detail == "Loaded");
        var journal = _shop.Journal.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement.GetProperty("tool").GetString()).ToList();
        Assert.Equal(["connection", "change_devices", "ask_devices", "ask_devices", "run_script"], journal);
    }
}
