using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Principal;

namespace SixSeven.Host.Tests;

/// <summary>Apps for .NET Framework that are services, or talk to one. What is expected here is what .NET Framework itself gives.</summary>
public sealed class OldServiceTests : IDisposable
{
    private const string Told = "http://schemas.microsoft.com/net/2005/12/windowscommunicationfoundation/dispatcher/fault";
    private readonly string _folder = Directory.CreateTempSubdirectory("six-service-").FullName;
    private readonly string _original = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../OldApp/debug/OldApp.dll"));
    private readonly Type _service;

    public OldServiceTests()
    {
        File.WriteAllText(Path.Combine(_folder, "AddInManifest.xml"), """<Knxapp AppId="OLD-2" AddInAssembly="OldApp.dll" />""");
        File.Copy(_original, Path.Combine(_folder, "OldApp.dll"));
        Retarget.All(_folder);
        var package = AppPackage.Open(_folder);
        OldFramework.Prepare(package);
        _service = new AppLoadContext(package).LoadFromAssemblyPath(package.Assembly).GetType("OldApp.Service", true)!;
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private object? Call(string name, params object[] args)
    {
        try { return _service.GetMethod(name)!.Invoke(null, args); }
        catch (TargetInvocationException e) { throw e.InnerException!; }
    }

    /// <summary>Somewhere nobody is yet.</summary>
    private static string Address(string kind)
    {
        if (kind.EndsWith("pipe", StringComparison.Ordinal))
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "Callers over pipes are there for Windows only.");
            return $"net.pipe://localhost/net/{Guid.NewGuid()}";
        }
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        return kind.EndsWith("http", StringComparison.Ordinal) ? $"http://localhost:{port}/net" : $"net.tcp://localhost:{port}/net";
    }

    private static void Security(string kind) => Assert.SkipWhen(kind == "safe tcp" && !OperatingSystem.IsWindows(), "Only Windows knows its users without further ado.");

    /// <summary>The original closes its pipes to all who have come through the network, and who has signed in with ssh is one of them.</summary>
    private static bool IsFromNetwork() => OperatingSystem.IsWindows()
        && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(new SecurityIdentifier(WellKnownSidType.NetworkSid, null));

    private static bool HasSession(string kind) => kind.EndsWith("pipe", StringComparison.Ordinal) || kind.EndsWith("tcp", StringComparison.Ordinal);
    private static string All(string kind) => "Circle a, Shape b, a2 a2 b, True b 5 False True, nothing, most 5 too big, hello 42 200000, "
        + string.Join(' ', Enumerable.Range(0, 20).Select(i => 2 * i)) + ", System.InvalidOperationException: broken inside " + (HasSession(kind) ? "CommunicationObjectFaultedException" : "nothing");

    [Theory]
    [InlineData("pipe")]
    [InlineData("open pipe")]
    [InlineData("tcp")]
    [InlineData("safe tcp")]
    [InlineData("once")]
    [InlineData("http")]
    [InlineData("new http")]
    public void Is_asked_and_answers(string kind)
    {
        Security(kind);
        Assert.Equal(All(kind), Call("All", kind, Address(kind)));
    }

    [Theory]
    [InlineData("pipe", true, "12 12 System.InvalidOperationException: broken inside CommunicationObjectFaultedException Opened 1")]
    [InlineData("tcp", true, "12 12 System.InvalidOperationException: broken inside CommunicationObjectFaultedException Opened 1")]
    [InlineData("tcp", false, $"11 11 fault Receiver InternalServiceFault {Told} CommunicationObjectFaultedException Opened 1")]
    [InlineData("once", true, "11 11 System.InvalidOperationException: broken inside nothing Opened 1")]
    [InlineData("once", false, $"11 11 fault Receiver InternalServiceFault {Told} nothing Opened 1")]
    [InlineData("http", false, "11 11 fault InternalServiceFault InternalServiceFault  nothing Opened 1")]
    [InlineData("new http", false, $"11 11 fault Receiver InternalServiceFault {Told} nothing Opened 1")]
    public void An_object_lives_as_long_as_the_session_or_the_call(string kind, bool isOwn, string expected) => Assert.Equal(expected, Call("Lives", kind, Address(kind), isOwn));

    [Theory]
    [InlineData("pipe")]
    [InlineData("tcp")]
    [InlineData("once")]
    [InlineData("http")]
    [InlineData("new http")]
    public void Says_what_is_wrong(string kind)
    {
        // Microsoft's caller for .NET is less exact where nobody is at a port.
        var nobody = kind.EndsWith("http", StringComparison.Ordinal) ? "CommunicationException" : "EndpointNotFoundException";
        Assert.Equal($"{nobody} InvalidOperationException EndpointNotFoundException Closed {nobody} nothing InvalidOperationException nothing InvalidOperationException", Call("Wrong", kind, Address(kind)));
    }

    [Theory]
    [InlineData("pipe", true, "fault Sender Sender http://example.org/other nothing, broken inside")]
    [InlineData("pipe", false, $"fault Receiver InternalServiceFault {Told} CommunicationObjectFaultedException, broken inside")]
    [InlineData("tcp", true, "fault Sender Sender http://example.org/other nothing, broken inside")]
    [InlineData("tcp", false, $"fault Receiver InternalServiceFault {Told} CommunicationObjectFaultedException, broken inside")]
    [InlineData("once", false, $"fault Receiver InternalServiceFault {Told} nothing, broken inside")]
    [InlineData("http", true, "fault Client Client  nothing, broken inside")]
    [InlineData("http", false, "fault InternalServiceFault InternalServiceFault  nothing, broken inside")]
    public void Lets_the_app_deal_with_errors(string kind, bool isKept, string expected) => Assert.Equal(expected, Call("Handled", kind, Address(kind), isKept));

    /// <summary>Microsoft has no pipes for other systems than Windows, so an app that is a service over one could not start there.</summary>
    [Fact]
    public async Task Outside_Windows_a_pipe_is_there_too()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has its own way.");
        using var service = (IDisposable)Call("Serve", "pipe", "net.pipe://localhost/net/a")!;
        var name = "net.pipe." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("/NET/A/"u8))[..32];
        using var caller = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
        await caller.ConnectAsync(5000, TestContext.Current.CancellationToken);
        var via = "net.pipe://localhost/net/a"u8.ToArray();
        // Version 1.0, both directions, whom it wants, binary with a session, and that is all.
        await caller.WriteAsync((byte[])[0, 1, 0, 1, 2, 2, (byte)via.Length, .. via, 3, 8, 12], TestContext.Current.CancellationToken);
        Assert.Equal(11, caller.ReadByte());
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => Task.Run(() => Call("Ask", "pipe", "net.pipe://localhost/net/a")));
    }

    // ------------------------------------------------------------ with the original on the other side

    private static Process Original(string script)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), ".NET Framework is there on Windows only.");
        return Process.Start(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", script]) { RedirectStandardOutput = true, RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
    }

    [Theory]
    [InlineData("pipe")]
    [InlineData("tcp")]
    [InlineData("safe tcp")]
    [InlineData("once")]
    [InlineData("http")]
    [InlineData("new http")]
    public async Task The_original_caller_gets_the_same(string kind)
    {
        var address = Address(kind);
        using var original = Original($"Add-Type -Path '{_original}'; [OldApp.Service]::Ask('{kind}', '{address}')");
        using ((IDisposable)Call("Serve", kind, address)!)
            Assert.Equal(All(kind), (await original.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken) + await original.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken)).Trim());
    }

    [Theory]
    [InlineData("pipe")]
    [InlineData("tcp")]
    [InlineData("safe tcp")]
    [InlineData("once")]
    public async Task The_original_service_answers(string kind)
    {
        var address = Address(kind);
        Assert.SkipWhen(kind == "pipe" && IsFromNetwork(), "The pipe of the original is closed to who has signed in with ssh.");
        using var original = Original($"Add-Type -Path '{_original}'; $s = [OldApp.Service]::Serve('{kind}', '{address}'); 'ready'; [Console]::ReadLine(); $s.Dispose()");
        Assert.Equal("ready", await original.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken));
        try { Assert.Equal(All(kind), Call("Ask", kind, address)); }
        finally { await original.StandardInput.WriteLineAsync(); }
    }
}
