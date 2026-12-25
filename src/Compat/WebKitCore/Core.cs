using System.Diagnostics;
using System.Text.Json;

namespace Microsoft.Web.WebView2.Core;

// Preview only. The test host provides a local folder and captures the real WebKit page.
public sealed class CoreWebView2EnvironmentOptions;
public sealed class CoreWebView2Environment
{
    public static Task<CoreWebView2Environment> CreateAsync(string? browserExecutableFolder = null, string? userDataFolder = null,
        CoreWebView2EnvironmentOptions? options = null) => Task.FromResult(new CoreWebView2Environment());
}

public enum CoreWebView2HostResourceAccessKind { Deny, Allow, DenyCors }

public sealed class CoreWebView2Settings
{
    public bool AreDefaultContextMenusEnabled { get; set; }
    public bool AreDevToolsEnabled { get; set; }
    public bool IsStatusBarEnabled { get; set; }
}

public sealed class CoreWebView2WebMessageReceivedEventArgs(string data) : EventArgs
{
    public string WebMessageAsJson => data;
}

public sealed class CoreWebView2(Action<byte[]> picture, Action<string> failure) : IDisposable
{
    private readonly Dictionary<string, string> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _scripts = [];
    private readonly SynchronizationContext _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("No UI context.");
    private Process? _renderer;
    public CoreWebView2Settings Settings { get; } = new();
    public event EventHandler<CoreWebView2WebMessageReceivedEventArgs>? WebMessageReceived;
    public void SetVirtualHostNameToFolderMapping(string name, string folder, CoreWebView2HostResourceAccessKind kind) =>
        _folders[name] = Path.GetFullPath(folder.Replace('\\', '/'));

    public Task<string> AddScriptToExecuteOnDocumentCreatedAsync(string script)
    {
        _scripts.Add(script);
        return Task.FromResult(_scripts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public void PostWebMessageAsJson(string message)
    {
        using var data = JsonDocument.Parse(message);
        _renderer?.StandardInput.WriteLine(JsonSerializer.Serialize(data.RootElement));
    }

    public void Navigate(string url)
    {
        var uri = new Uri(url);
        if (uri.Scheme is not ("https" or "http") || !_folders.TryGetValue(uri.Host, out var root) || !Directory.Exists(root))
            throw new NotSupportedException($"No local browser mapping for {uri.Host}.");
        Dispose();
        var start = new ProcessStartInfo("/usr/bin/xvfb-run")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            ArgumentList = { "-a", "/usr/bin/python3", "-I", "-u", Path.Combine(AppContext.BaseDirectory, "webkit", "preview.py") }
        };
        var process = _renderer = Process.Start(start) ?? throw new IOException("Could not start WebKitGTK.");
        process.StandardInput.WriteLine(JsonSerializer.Serialize(new { root, url, scripts = _scripts }));
        _ = Receive(process);
    }

    private async Task Receive(Process process)
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                _ui.Post(_ =>
                {
                    if (_renderer != process) return;
                    if (line.StartsWith("image ")) picture(Convert.FromBase64String(line[6..]));
                    else if (line.StartsWith("message ")) WebMessageReceived?.Invoke(this, new(line[8..]));
                    else if (line.StartsWith("error ")) failure(line[6..]);
                }, null);
            }
            if (_renderer == process) _ui.Post(_ => { if (_renderer == process) failure("WebKit preview exited."); }, null);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            if (_renderer == process) _ui.Post(_ => failure(e.Message), null);
        }
    }

    public void Dispose()
    {
        if (_renderer is not { } process) return;
        _renderer = null;
        process.StandardInput.Close();
        if (!process.WaitForExit(1500)) process.Kill(true);
        process.Dispose();
    }
}
