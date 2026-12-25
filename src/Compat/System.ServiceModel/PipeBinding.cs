extern alias real;

using System.ServiceModel.Channels;
using System.Net.Security;
using System.Xml;

// Microsoft's binding for pipes cannot even be made outside Windows. This one can: there a service is open to the programs
// of the same user. On Windows it has the parts of Microsoft's.
namespace System.ServiceModel
{
    public class NetNamedPipeBinding : Binding
    {
        private NetNamedPipeSecurity _security;
        private XmlDictionaryReaderQuotas _quotas = new();

        public NetNamedPipeBinding() : this(NetNamedPipeSecurityMode.Transport) { }
        public NetNamedPipeBinding(NetNamedPipeSecurityMode securityMode) => _security = new() { Mode = securityMode };

        public TransferMode TransferMode { get; set; } = TransferMode.Buffered;
        public HostNameComparisonMode HostNameComparisonMode { get; set; } = HostNameComparisonMode.StrongWildcard;
        public long MaxBufferPoolSize { get; set; } = 512 * 1024;
        public int MaxBufferSize { get; set; } = 65536;
        public int MaxConnections { get; set; } = 10;
        public long MaxReceivedMessageSize { get; set; } = 65536;
        public XmlDictionaryReaderQuotas ReaderQuotas { get => _quotas; set => (value ?? throw new ArgumentNullException(nameof(value))).CopyTo(_quotas); }
        public NetNamedPipeSecurity Security { get => _security; set => _security = value ?? throw new ArgumentNullException(nameof(value)); }
        public bool TransactionFlow { get; set; }
        public EnvelopeVersion EnvelopeVersion => EnvelopeVersion.Soap12;
        public override string Scheme => "net.pipe";

        public override BindingElementCollection CreateBindingElements()
        {
            if (TransactionFlow) throw new NotSupportedException("There are no transactions here that go from one program to another.");
            if (!OperatingSystem.IsWindows())
            {
                var encoding = new BinaryMessageEncodingBindingElement();
                _quotas.CopyTo(encoding.ReaderQuotas);
                return [encoding, new PipeTransport { MaxReceivedMessageSize = MaxReceivedMessageSize, MaxBufferPoolSize = MaxBufferPoolSize }];
            }
            var theirs = new real::System.ServiceModel.NetNamedPipeBinding(Security.Mode)
            {
                Name = Name, Namespace = Namespace, OpenTimeout = OpenTimeout, CloseTimeout = CloseTimeout, SendTimeout = SendTimeout, ReceiveTimeout = ReceiveTimeout,
                TransferMode = TransferMode, MaxBufferPoolSize = MaxBufferPoolSize, MaxConnections = MaxConnections, MaxReceivedMessageSize = MaxReceivedMessageSize, MaxBufferSize = MaxBufferSize,
            };
            theirs.Security.Transport.ProtectionLevel = Security.Transport.ProtectionLevel;
            _quotas.CopyTo(theirs.ReaderQuotas);
            return theirs.CreateBindingElements();
        }
    }

    public sealed class NetNamedPipeSecurity
    {
        private NamedPipeTransportSecurity _transport = new();
        public NetNamedPipeSecurityMode Mode { get; set; } = NetNamedPipeSecurityMode.Transport;
        public NamedPipeTransportSecurity Transport { get => _transport; set => _transport = value ?? throw new ArgumentNullException(nameof(value)); }
    }

    public sealed class NamedPipeTransportSecurity
    {
        public ProtectionLevel ProtectionLevel { get; set; } = ProtectionLevel.EncryptAndSign;
    }

    /// <summary>Enough for a service. Callers are not there outside Windows: who would be called is a program for Windows.</summary>
    internal sealed class PipeTransport : TransportBindingElement
    {
        public PipeTransport() { }
        private PipeTransport(PipeTransport other) : base(other) { }
        public override string Scheme => "net.pipe";
        public override BindingElement Clone() => new PipeTransport(this);
        public override bool CanBuildChannelFactory<TChannel>(BindingContext context) => typeof(TChannel) == typeof(IDuplexSessionChannel);
        public override IChannelFactory<TChannel> BuildChannelFactory<TChannel>(BindingContext context) => throw new PlatformNotSupportedException("Services over named pipes can be called on Windows only.");
    }
}
