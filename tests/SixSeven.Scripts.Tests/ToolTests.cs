using System.Text.RegularExpressions;
using ModelContextProtocol.Client;
using SixSeven.Core.Sessions;

namespace SixSeven.Scripts.Tests;

/// <summary>What an agent has before it all the time: the tools and the instructions. It pays for each word of them with every question that it is asked.</summary>
public sealed partial class ToolTests : IDisposable
{
    private readonly House _house = new();
    public void Dispose() => _house.Dispose();
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly string[] All =
        ["ask_devices", "change_devices", "changes", "connection", "create_project", "describe_project", "job", "products", "run_script", "save_project", "saved_scripts", "script_api", "telegrams", "undo", "use_app"];
    private static readonly string[] OnlyLook = ["ask_devices", "changes", "describe_project", "products", "script_api", "telegrams"];

    /// <summary>All that the program of an agent tells about a tool.</summary>
    private static string Text(McpClientTool t) => $"{t.Name}\n{t.Description}\n{t.JsonSchema.GetRawText()}";

    [Fact]
    public async Task They_are_few_and_short()
    {
        await using var a = await _house.Enter();
        var tools = await a.Client.ListToolsAsync(cancellationToken: Cancel);
        Assert.Equal(All, tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.Equal(OnlyLook, tools.Where(t => t.ProtocolTool.Annotations!.ReadOnlyHint == true).Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, t => Assert.True(t is { Description.Length: > 0, Title.Length: > 0, ProtocolTool.OutputSchema: null }, t.Name));
        // It was 22,093 and 3,011 letters when there were 32 of them. Whoever adds something has to look what can go.
        Assert.InRange(tools.Sum(t => Text(t).Length), 5_000, 11_000);
        Assert.InRange(a.Client.ServerInstructions!.Length, 500, 1_700);
    }

    /// <summary>What an agent may do can change at any time, and most of their programs ask only once for the tools.</summary>
    [Fact]
    public async Task They_are_the_same_at_each_level()
    {
        async Task<string> Of(AgentLevel level)
        {
            await using var a = await _house.Invite(level);
            return a.Client.ServerInstructions + string.Join('\n', (await a.Client.ListToolsAsync(cancellationToken: Cancel)).Select(Text));
        }
        Assert.Equal(await Of(AgentLevel.Minimal), await Of(AgentLevel.Full));
    }

    [GeneratedRegex("[a-z]+(?:_[a-z]+)+")]
    private static partial Regex Names();

    [Fact]
    public async Task The_texts_name_only_what_there_is()
    {
        await using var a = await _house.Enter();
        var tools = await a.Client.ListToolsAsync(cancellationToken: Cancel);
        var known = All.Concat(tools.SelectMany(t => t.JsonSchema.GetProperty("properties").EnumerateObject().Select(p => p.Name))).Concat(["address_by_serial", "unload_all", "master_reset"]).ToHashSet();
        var text = string.Join('\n', tools.Select(t => $"{t.Description}\n{t.JsonSchema.GetRawText()}").Append(a.Client.ServerInstructions).Append(await a.Do("script_api")));
        Assert.All(Names().Matches(text).Select(m => m.Value).Distinct(), n => Assert.Contains(n, known));
    }
}
