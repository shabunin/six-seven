using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.ServiceModel
{
    /// <summary>A service over a stream.</summary>
    internal abstract class OverStream : Listening
    {
        protected CancellationTokenSource Stopped { get; } = new();

        protected OverStream(ServiceEndpoint e, Operations o) : base(e, o)
        {
            if (Elements.Find<SslStreamSecurityBindingElement>() != null) throw new NotSupportedException($"{e.Binding.Name} wants certificates. Services here know only the security of Windows, or none.");
            Protection = Elements.Find<WindowsStreamSecurityBindingElement>()?.ProtectionLevel;
        }

        /// <summary>Null for a connection that is open to all.</summary>
        public ProtectionLevel? Protection { get; }
        protected static string PathOf(Uri u) => u.LocalPath.TrimEnd('/').ToUpperInvariant() + "/";
        public bool IsFor(Uri asked) => PathOf(asked) == PathOf(Address);
        public override void Dispose() => Stopped.Cancel();
    }

    internal sealed class OverTcp(ServiceEndpoint e, Operations o) : OverStream(e, o)
    {
        /// <summary>One port can have several services.</summary>
        private sealed class Port(List<TcpListener> listeners)
        {
            public List<TcpListener> Listeners { get; } = listeners;
            public List<OverTcp> All { get; } = [];
            public CancellationTokenSource Stopped { get; } = new();
        }

        private static readonly Dictionary<int, Port> Ports = [];
        private Port? _port;
        private int Number => Address.Port > 0 ? Address.Port : 808;

        public override void Start()
        {
            lock (Ports)
            {
                if (!Ports.TryGetValue(Number, out _port))
                {
                    // What is meant for this computer stays on it.
                    var all = new List<TcpListener>();
                    if (!Address.IsLoopback) all.Add(TcpListener.Create(Number));
                    else
                    {
                        // Callers try the new kind of address first, and would wait there for seconds.
                        if (Socket.OSSupportsIPv4) all.Add(new(IPAddress.Loopback, Number));
                        if (Socket.OSSupportsIPv6) all.Add(new(IPAddress.IPv6Loopback, Number));
                    }
                    try { foreach (var l in all) l.Start(); }
                    catch (SocketException e)
                    {
                        foreach (var l in all) l.Stop();
                        throw new CommunicationException($"The port {Number} cannot be opened: {e.Message}", e);
                    }
                    Ports[Number] = _port = new(all);
                    foreach (var l in all) _ = Accept(_port, l);
                }
                if (_port.All.Any(s => s.IsFor(Address))) throw new InvalidOperationException($"There is a service at {Address} already.");
                _port.All.Add(this);
            }
        }

        private static async Task Accept(Port port, TcpListener listener)
        {
            try
            {
                while (true)
                {
                    var client = await listener.AcceptTcpClientAsync(port.Stopped.Token).ConfigureAwait(false);
                    client.NoDelay = true;
                    _ = new Connection(client.GetStream(), via => { lock (Ports) return port.All.Find(s => s.IsFor(via)); }, port.Stopped.Token).Serve();
                }
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
        }

        public override void Dispose()
        {
            base.Dispose();
            lock (Ports)
            {
                if (_port == null) return;
                _port.All.Remove(this);
                if (_port.All.Count == 0 && Ports.Remove(Number)) { _port.Stopped.Cancel(); foreach (var l in _port.Listeners) l.Stop(); }
                _port = null;
            }
        }
    }

    /// <summary>
    /// The pipe has a name that nobody could guess. Callers find it in a piece of shared memory, whose name they make from the address.
    /// Only Windows has such memory, and only there Microsoft has clients for it: on other systems the pipe itself is named after the address.
    /// </summary>
    internal sealed class OverPipe(ServiceEndpoint e, Operations o) : OverStream(e, o)
    {
        private readonly Guid _name = Guid.NewGuid();
        private readonly List<MemoryMappedFile> _told = [];
        private string PipeName => OperatingSystem.IsWindows() ? $"{_name}" : "net.pipe." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PathOf(Address))))[..32];

        /// <summary>Long ones are told by their hash, which older and newer clients make in different ways.</summary>
        private static IEnumerable<string> NamesOf(Uri address)
        {
            var whole = Encoding.UTF8.GetBytes("net.pipe://+" + PathOf(address));
            return whole.Length < 128 ? ["Local\\net.pipe:E" + Convert.ToBase64String(whole)]
                : ["Local\\net.pipe:H" + Convert.ToBase64String(SHA256.HashData(whole)), "Local\\net.pipe:H" + Convert.ToBase64String(SHA1.HashData(whole))];
        }

        private NamedPipeServerStream Open(bool isFirst)
        {
            // Nobody else on this computer gets in, and nobody from outside.
            var how = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (isFirst ? PipeOptions.FirstPipeInstance : 0);
            return new(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, OperatingSystem.IsWindows() ? PipeTransmissionMode.Message : PipeTransmissionMode.Byte, how, 65536, 65536);
        }

        public override void Start()
        {
            NamedPipeServerStream first;
            try { first = Open(true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new InvalidOperationException($"There is a service at {Address} already.", e); }
            _ = Accept(first);
            if (!OperatingSystem.IsWindows()) return;
            foreach (var name in NamesOf(Address))
            {
                MemoryMappedFile told;
                try { told = MemoryMappedFile.CreateNew(name, 20); }
                catch (IOException e) { throw new InvalidOperationException($"There is a service at {Address} already.", e); }
                _told.Add(told);
                using var view = told.CreateViewAccessor(0, 20);
                view.WriteArray(4, _name.ToByteArray(), 0, 16);
                // Last, as it says that the rest is there.
                view.Write(0, true);
            }
        }

        private async Task Accept(NamedPipeServerStream pipe)
        {
            try
            {
                while (true)
                {
                    await pipe.WaitForConnectionAsync(Stopped.Token).ConfigureAwait(false);
                    _ = new Connection(pipe, via => IsFor(via) ? this : null, Stopped.Token).Serve();
                    pipe = Open(false);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException) { await pipe.DisposeAsync().ConfigureAwait(false); }
        }

        public override void Dispose()
        {
            foreach (var t in _told) t.Dispose();
            _told.Clear();
            base.Dispose();
        }
    }

    internal sealed class OverHttp : Listening
    {
        private readonly HttpListener _listener = new();

        public OverHttp(ServiceEndpoint e, Operations o) : base(e, o)
        {
            if (Elements.Find<HttpTransportBindingElement>() is { } t) _listener.AuthenticationSchemes = t.AuthenticationScheme;
        }

        public override void Start()
        {
            var path = Address.AbsolutePath.TrimEnd('/') + "/";
            // Windows gives whole computers only to administrators, and an address on it to everybody.
            if (!(!Address.IsLoopback && Try("+")) && !Try(Address.Host)) throw new AddressAccessDeniedException($"This user may not open {Address}. An administrator can allow it with netsh http add urlacl.");
            _ = Accept();

            bool Try(string host)
            {
                _listener.Prefixes.Clear();
                _listener.Prefixes.Add($"http://{host}:{Address.Port}{path}");
                try { _listener.Start(); return true; }
                catch (HttpListenerException e) when (e.ErrorCode == 5) { return false; }
                // Already exists. Outside Windows .NET has the number of HTTP for it.
                catch (HttpListenerException e) when (e.ErrorCode is 183 or 400) { throw new InvalidOperationException($"There is a service at {Address} already.", e); }
                catch (HttpListenerException e) { throw new CommunicationException($"{Address} cannot be opened: {e.Message}", e); }
            }
        }

        private async Task Accept()
        {
            try { while (true) _ = Serve(await _listener.GetContextAsync().ConfigureAwait(false)); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
        }

        private async Task Serve(HttpListenerContext c)
        {
            try
            {
                var (asked, answer) = (c.Request, c.Response);
                if (asked.Url?.AbsolutePath.TrimEnd('/').Equals(Address.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) != true) { answer.StatusCode = 404; answer.Close(); return; }
                if (asked.HttpMethod != "POST")
                {
                    answer.ContentType = "text/plain; charset=utf-8";
                    answer.Close(Encoding.UTF8.GetBytes($"This is the service {Operations.Name}. Programs talk to it with SOAP."), false);
                    return;
                }
                if (asked.ContentLength64 > Most || !Encoders.Encoder.IsContentTypeSupported(asked.ContentType ?? "")) { answer.StatusCode = asked.ContentLength64 > Most ? 413 : 415; answer.Close(); return; }
                var all = new MemoryStream();
                var part = new byte[8192];
                for (int n; (n = await asked.InputStream.ReadAsync(part).ConfigureAwait(false)) > 0;)
                {
                    all.Write(part, 0, n);
                    if (all.Length > Most) { answer.StatusCode = 413; answer.Close(); return; }
                }
                all.Position = 0;
                Message request;
                try { request = Encoders.Encoder.ReadMessage(all, 65536, asked.ContentType); }
                catch (Exception e) when (e is Xml.XmlException or CommunicationException or FormatException) { answer.StatusCode = 400; answer.Close(); return; }
                using (request)
                using (var reply = (await Operations.Answer(request, request.Version.Addressing == AddressingVersion.None ? asked.Headers["SOAPAction"]?.Trim('"') : null, null).ConfigureAwait(false)).Reply)
                {
                    if (reply == null) { answer.StatusCode = 202; answer.Close(); return; }
                    answer.StatusCode = reply.IsFault ? 500 : 200;
                    answer.ContentType = Encoders.Encoder.ContentType;
                    var text = new MemoryStream();
                    Encoders.Encoder.WriteMessage(reply, text);
                    answer.Close(text.ToArray(), false);
                }
            }
            // The caller is gone.
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or IOException) { }
        }

        public override void Dispose() => _listener.Close();
    }
}
