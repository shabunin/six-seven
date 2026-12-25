using System.Diagnostics;
using System.IO.Pipelines;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SixSeven.Core.Sessions;

namespace SixSeven.Scripts.Tests;

/// <summary>An agent that is connected to the server, both in this process.</summary>
internal sealed partial class Agent : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Projects _projects = null!;
    private Task _serving = null!;
    public McpClient Client { get; private set; } = null!;
    public Projects Projects => _projects;
    /// <summary>All that the server has ever answered.</summary>
    public List<string> Told { get; } = [];

    /// <param name="starting">Starts sessions and drafts.</param>
    /// <param name="client">What its program calls itself.</param>
    /// <param name="version">The version of the protocol. Without it that is the newest one.</param>
    public static async Task<Agent> Start(string[] args, Action<SessionStore, string> starting, Implementation? client = null, string? version = null)
    {
        var a = new Agent();
        var settings = Settings.Read(["mcp", .. args]);
        a._projects = new(settings, Projects.Me) { Starting = starting };
        var (up, down) = (new Pipe(), new Pipe());
        var server = McpServer.Create(new StreamServerTransport(up.Reader.AsStream(), down.Writer.AsStream(), "test"), AgentServer.Options(settings, a._projects));
        a._serving = server.RunAsync(a._stop.Token);
        a.Client = await McpClient.CreateAsync(new StreamClientTransport(up.Writer.AsStream(), down.Reader.AsStream()), new() { ClientInfo = client ?? new() { Name = "test", Title = Projects.Me, Version = "1" }, ProtocolVersion = version }, cancellationToken: TestContext.Current.CancellationToken);
        return a;
    }

    public async Task<(string Text, bool IsOk)> Call(string tool, object? with = null)
    {
        var arguments = with?.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(with));
        var r = await Client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(r.Content)).Text;
        // The text says all. Nobody pays for the same thing twice.
        Assert.Null(r.StructuredContent);
        lock (Told) Told.Add($"{tool}: {text}");
        return (text, r.IsError != true);
    }

    /// <summary>The answer to something that has to go well.</summary>
    public async Task<string> Do(string tool, object? with = null)
    {
        var (text, isOk) = await Call(tool, with);
        Assert.True(isOk, text);
        return text;
    }

    /// <summary>The answer to something that must not go well.</summary>
    public async Task<string> Fail(string tool, object? with = null)
    {
        var (text, isOk) = await Call(tool, with);
        Assert.False(isOk, text);
        return text;
    }

    // ------------------------------------------------------------ what is done most

    /// <summary>Changes a project with a script, or proposes it.</summary>
    public Task<string> Apply(string code, string? project = null) => Do("run_script", new { code, mode = "apply", project });

    /// <summary>What a script says about a project, without changing it.</summary>
    public async Task<string> Look(string code, string? project = null) => ResultOf().Match(await Do("run_script", new { code = $"return {code}", project })).Groups[1].Value;
    [GeneratedRegex(@"^Result: (.*)$", RegexOptions.Multiline)]
    private static partial Regex ResultOf();

    /// <summary>Waits until an answer has some words in it.</summary>
    public async Task<string> Hear(string words, Func<Task<string>>? ask = null)
    {
        for (var time = Stopwatch.StartNew(); ; await Task.Delay(20, TestContext.Current.CancellationToken))
        {
            // Where a proposal has just come to its end, there is an error first.
            var text = ask != null ? await ask() : (await Call("run_script", new { code = "1" })).Text;
            if (text.Contains(words, StringComparison.Ordinal)) return text;
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(15), string.Join('\n', Told.TakeLast(5)));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _stop.CancelAsync();
        try { await _serving; } catch (OperationCanceledException) { }
        await _projects.DisposeAsync();
        _stop.Dispose();
    }
}
