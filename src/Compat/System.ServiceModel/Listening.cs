using System.Collections.Generic;
using System.Linq;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;

namespace System.ServiceModel
{
    /// <summary>The place where a service is reached.</summary>
    internal abstract class Listening : IDisposable
    {
        protected Listening(ServiceEndpoint endpoint, Operations operations)
        {
            (Address, Operations) = (endpoint.ListenUri ?? endpoint.Address.Uri, operations);
            Elements = endpoint.Binding.CreateBindingElements();
            if (Elements.Find<MessageEncodingBindingElement>() is not { } encoding) throw new NotSupportedException($"{endpoint.Binding.Name} does not say how messages are written.");
            Encoders = encoding.CreateMessageEncoderFactory();
            var most = Elements.Find<TransportBindingElement>()?.MaxReceivedMessageSize ?? 65536;
            Most = (int)Math.Min(most, int.MaxValue);
            if (Elements.Any(e => e is SecurityBindingElement)) throw new NotSupportedException($"{endpoint.Binding.Name} protects each message. Services here know only the security of the connection.");
        }

        public Uri Address { get; }
        public Operations Operations { get; }
        protected BindingElementCollection Elements { get; }
        public MessageEncoderFactory Encoders { get; }
        /// <summary>The greatest message that is taken, in bytes.</summary>
        public int Most { get; }

        public static Listening For(ServiceEndpoint e, Operations o) => e.Binding.Scheme switch
        {
            "http" => new OverHttp(e, o),
            "net.tcp" => new OverTcp(e, o),
            "net.pipe" => new OverPipe(e, o),
            var other => throw new NotSupportedException($"Services at {other}: are not possible here."),
        };

        public abstract void Start();
        public abstract void Dispose();
    }
}
