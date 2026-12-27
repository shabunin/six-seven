using System.Collections.Concurrent;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core.Sessions;

namespace SixSeven.Scripts.Tests;

/// <summary>The connection of a session to the bus, as an agent sees and changes it. There is one for all who are in the session.</summary>
public sealed class ConnectionTests : IDisposable
{
    private readonly House _house = new();
    private readonly VirtualBus _bus = new();
    private readonly VirtualInterface _way;
    public ConnectionTests() => _way = new(_bus);
    public void Dispose() { _house.Dispose(); _way.Dispose(); }
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private SessionClient Anna => _house.Anna;
    private string Here => $"127.0.0.1:{_way.Port}";
    private static object To(string to) => new { action = "connect", to };
    private static readonly object Off = new { action = "disconnect" };

    [Fact]
    public async Task Is_opened_replaced_and_closed()
    {
        using var other = new VirtualInterface(_bus);
        await using var a = await _house.Invite(AgentLevel.Full);
        Assert.Equal("Not connected.", await a.Do("connection"));
        Assert.Contains("No connection to the bus", await a.Fail("ask_devices", new { what = "scan", devices = new[] { "1.1.1" } }));
        Assert.Contains("There is no interface if-7", await a.Fail("connection", To("if-7")));
        Assert.Contains("Say in to what to connect to.", await a.Fail("connection", new { action = "connect" }));
        Assert.Contains("There is no action \"open\"", await a.Fail("connection", new { action = "open" }));

        const string on = "Connected over 127.0.0.1 with the address 1.1.250, opened by Claude (Anna).";
        Assert.Equal(on, await a.Do("connection", To(Here)));
        Assert.Equal($"It is connected already. {on}", await a.Do("connection", To(Here)));
        await _house.Until(() => Anna.Bus.Info is { IsOn: true, By: "Claude (Anna)" });
        Assert.Equal(on, await a.Do("connection", To($"127.0.0.1:{other.Port}")));
        await _house.Until(() => Anna.Bus.Info.Way?.Port == other.Port);
        Assert.Contains("127.0.0.1", await a.Fail("connection", To("tcp:127.0.0.1:1")));

        await a.Do("connection", To(Here));
        // Nobody takes the connection away while devices are loaded.
        using (await Anna.Bus.Begin(BusDeed.Load, "something", Cancel))
        {
            Assert.Contains("Devices are in use by Anna: something", await a.Fail("connection", Off));
            Assert.Contains("Devices are in use by Anna: something", await a.Fail("connection", To($"127.0.0.1:{other.Port}")));
            Assert.Contains("Devices are in use by Anna: something", await a.Do("connection"));
        }
        // The session hears of it from Anna, and not from the agent.
        while ((await a.Do("connection")).EndsWith("\nDevices are in use by Anna: something. Wait until this operation is finished.", StringComparison.Ordinal)) await Task.Delay(10, Cancel);
        Assert.Equal(on, await a.Do("connection"));
        Assert.Equal("Not connected.", await a.Do("connection", Off));
        Assert.Equal("Not connected.", await a.Do("connection", Off));
        await _house.Until(() => Anna.Bus.Info.State == BusState.Off);
        Assert.Contains("\"tool\":\"connection\"", _house.Shop.Journal);
    }

    [Fact]
    public async Task Shows_what_was_found()
    {
        BusChoice plain = new(new(BusKind.Tunnel, "Attic") { Host = "127.0.0.1", Port = _way.Port }, "Attic", Here, "1.1.250", "Tunnels, 2 of 4 free") { Tunnels = 4, FreeTunnels = 2 };
        BusChoice secure = new(new(BusKind.Tunnel, "Cellar") { Host = "127.0.0.2" }, "Cellar", "127.0.0.2:3671", "1.1.251", "Secure tunnels") { IsSecure = true };
        IReadOnlyList<BusChoice> found = [secure, plain];
        _house.Shop.Server(House.Name).Search = () => Task.FromResult(found);
        await using var a = await _house.Invite(AgentLevel.Full);
        Assert.Equal($"if-1: Cellar, 127.0.0.2:3671, 1.1.251 – Secure tunnels. Only the user can connect it\nif-2: Attic, {Here}, 1.1.250 – Tunnels, 2 of 4 free", await a.Do("connection", new { action = "find" }));
        // The names stay when something else is found.
        found = [plain];
        Assert.StartsWith("if-2: Attic", await a.Do("connection", new { action = "find" }));
        // Nobody asks the user for a password in the chat.
        Assert.Equal("Cellar is secured, and needs a password or a key. Only the user can connect it, with Connect in the menu Bus of the program. Do not ask them for the password.", await a.Fail("connection", To("if-1")));
        Assert.Contains("There is no KNX interface at a USB port.", await a.Fail("connection", To("usb")));
        Assert.StartsWith("Connected over Attic", await a.Do("connection", To("if-2")));
        found = [];
        Assert.StartsWith("No KNX interface was found.", await a.Do("connection", new { action = "find" }));
    }

    [Fact]
    public async Task It_belongs_to_all()
    {
        await _house.Connect(_way);
        await using var a = await _house.Invite(AgentLevel.ProjectAndBus);
        Assert.Contains("Connected over Attic with the address 1.1.250, opened by Anna.", await a.Do("connection"));
        // Whoever is first with the devices keeps them until the end.
        using (await Anna.Bus.Begin(BusDeed.Load, "Download 1.1.1", Cancel))
        {
            const string busy = "Devices are in use by Anna: Download 1.1.1. Wait until this operation is finished.";
            Assert.Contains(busy, await a.Fail("ask_devices", new { what = "scan", devices = new[] { "1.1.2" } }));
            Assert.Contains(busy, await a.Fail("change_devices", new { devices = new[] { "1.1.2" }, what = "program" }));
            Assert.Contains(busy, await a.Do("connection"));
        }
        // The agent may want another one, and Anna decides whether it gets it.
        using var other = new VirtualInterface(_bus);
        var connect = a.Fail("connection", To($"127.0.0.1:{other.Port}"));
        await _house.Answer("Connect: connect the session to the bus through 127.0.0.1", false, words: "I need this one.");
        Assert.Contains("Anna does not want that: I need this one.", await connect);
        Assert.Equal(_way.Port, Anna.Bus.Info.Way!.Port);
        connect = a.Do("connection", To($"127.0.0.1:{other.Port}"));
        await _house.Answer("Connect: connect the session to the bus through 127.0.0.1", true);
        await connect;
        await _house.Until(() => Anna.Bus.Info.Way?.Port == other.Port);
    }

    /// <summary>What the user has turned on, no agent turns off.</summary>
    [Fact]
    public async Task Sends_nothing_while_the_user_only_wants_to_listen()
    {
        using var other = new VirtualInterface(_bus);
        Anna.Bus.ListenOnly(true);
        await _house.Connect(_way);
        await using var a = await _house.Invite(AgentLevel.Full);
        Assert.Contains("The user has set it to listen only", await a.Hear("listen only", () => a.Do("connection")));
        Assert.Contains("Listen only is on, nothing can be sent.", await a.Fail("ask_devices", new { what = "scan", devices = new[] { "1.1.1" } }));
        Assert.Contains("Listen only is on, nothing can be sent.", await a.Fail("change_devices", new { devices = new[] { "1.1.1" }, what = "unload" }));
        Assert.Contains("Listen only is on, nothing can be sent.", await a.Fail("run_script", new { code = "bus.write('0/0/1', true)", mode = "apply" }));
        // Another connection does not change it.
        Assert.Contains("The user has set it to listen only", await a.Do("connection", To($"127.0.0.1:{other.Port}")));
        Assert.Contains("Listen only is on, nothing can be sent.", await a.Fail("ask_devices", new { what = "scan", devices = new[] { "1.1.1" } }));
        Assert.Empty(_bus.Said);
    }

    [Fact]
    public async Task A_bus_monitor_only_listens()
    {
        await _house.Connect(_way, isBusMonitor: true);
        await using var a = await _house.Invite(AgentLevel.Full);
        Assert.Contains("It is a bus monitor: it hears everything", await a.Do("connection"));
        const string told = "The connection is in bus monitor mode, which does not support sending.";
        Assert.Contains(told, await a.Fail("ask_devices", new { what = "scan", devices = new[] { "1.1" } }));
        Assert.Contains(told, await a.Fail("ask_devices", new { what = "info", devices = new[] { "1.1.1" } }));
        Assert.Contains(told, await a.Fail("change_devices", new { devices = new[] { "1.1.2" }, @try = true }));
        Assert.Contains(told, await a.Fail("change_devices", new { devices = new[] { "1.1.1" }, what = "restart" }));
        Assert.Contains(told, await a.Fail("run_script", new { code = "bus.write('0/0/1', true)", mode = "apply" }));
    }

    /// <summary>The program itself, with secrets in its environment, says none of them to anyone. It does not use those for the bus at all.</summary>
    [Fact]
    public async Task Tells_no_secret()
    {
        const string password = "a secret password", code = "another secret", project = "secret of the project";
        using var house = new House(project);
        using var secure = new VirtualInterface(_bus, password);
        var (said, errors) = (new ConcurrentBag<string>(), new ConcurrentBag<string>());
        await using (var client = await McpClient.CreateAsync(new StdioClientTransport(new()
        {
            Name = "test", Command = "dotnet", StandardErrorLines = errors.Add,
            Arguments = [Path.Combine(AppContext.BaseDirectory, "SixSeven.Scripts.dll"), "mcp", .. house.Shop.Own, "--session", "house", "--invitation", house.Anna.Invite(AgentLevel.Full), "--bus", "full"],
            EnvironmentVariables = new Dictionary<string, string?> { ["KNX_BUS_PASSWORD"] = password, ["KNX_BUS_CODE"] = code, ["KNX_PROJECT_PASSWORD"] = project },
        }), cancellationToken: Cancel))
        {
            async Task Call(string tool, params (string Name, object? Value)[] with)
            {
                var r = await client.CallToolAsync(tool, with.ToDictionary(w => w.Name, w => w.Value), cancellationToken: Cancel);
                said.Add($"{tool}: {Assert.IsType<TextContentBlock>(r.Content[0]).Text}\n{r.StructuredContent}");
            }
            await Call("describe_project");
            await Call("connection", ("action", "connect"), ("to", $"tcp:127.0.0.1:{secure.TcpPort}"));
            await Call("connection");
            await Call("ask_devices", ("what", "scan"), ("devices", new[] { "1.1.1" }));
            await Call("telegrams");
            await Call("run_script", ("code", "JSON.stringify(project)"));
        }
        Assert.Contains(said, s => s.StartsWith("describe_project: ", StringComparison.Ordinal) && s.Contains("Your level is “Full”"));
        Assert.Contains(errors, e => e.Contains("--bus and --interface mean nothing for mcp any more.", StringComparison.Ordinal));
        var all = string.Join('\n', said.Concat(errors)) + house.Shop.Journal;
        Assert.All(new[] { password, code, project }, secret => Assert.DoesNotContain(secret, all, StringComparison.OrdinalIgnoreCase));
    }
}
