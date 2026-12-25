using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.ServiceModel.Dispatcher;
using System.Threading;
using System.Threading.Tasks;

// A small host for services: for contracts with data contracts, over named pipes, TCP and HTTP, with the security of
// Windows or without any. There are no callbacks, message contracts, transactions, metadata and settings from app.config.
namespace System.ServiceModel
{
    public abstract class ServiceHostBase : CommunicationObject, IExtensibleObject<ServiceHostBase>, IDisposable
    {
        private readonly List<Listening> _listening = [];
        private IDictionary<string, ContractDescription> _contracts = new Dictionary<string, ContractDescription>();
        private UriSchemeKeyedCollection _base = new();
        private SynchronizationContext? _context;

        protected ServiceHostBase() => Extensions = new ExtensionCollection<ServiceHostBase>(this);

        public ReadOnlyCollection<Uri> BaseAddresses => new([.. _base]);
        public ChannelDispatcherCollection ChannelDispatchers { get; } = [];
        public ServiceDescription? Description { get; private set; }
        public IExtensionCollection<ServiceHostBase> Extensions { get; }
        public TimeSpan OpenTimeout { get; set; } = TimeSpan.FromMinutes(1);
        public TimeSpan CloseTimeout { get; set; } = TimeSpan.FromSeconds(10);
        protected override TimeSpan DefaultOpenTimeout => OpenTimeout;
        protected override TimeSpan DefaultCloseTimeout => CloseTimeout;
        protected internal IDictionary<string, ContractDescription> ImplementedContracts => _contracts;
        public event EventHandler<UnknownMessageReceivedEventArgs>? UnknownMessageReceived;
        internal void Unknown(Message message)
        {
            if (UnknownMessageReceived is { } heard && typeof(UnknownMessageReceivedEventArgs).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, [typeof(Message)]) is { } make)
                heard(this, (UnknownMessageReceivedEventArgs)make.Invoke([message]));
        }

        // ------------------------------------------------------------ what it has

        protected abstract ServiceDescription CreateDescription(out IDictionary<string, ContractDescription> implementedContracts);
        internal abstract object? Single { get; }

        protected void InitializeDescription(UriSchemeKeyedCollection baseAddresses)
        {
            foreach (var a in baseAddresses) AddBaseAddress(a);
            Description = CreateDescription(out _contracts);
            ApplyConfiguration();
        }

        /// <summary>The settings of a service are in the file of a program, and an app has none.</summary>
        protected virtual void ApplyConfiguration() { }

        protected void AddBaseAddress(Uri baseAddress)
        {
            if (!baseAddress.IsAbsoluteUri) throw new ArgumentException($"{baseAddress} is no whole address.", nameof(baseAddress));
            _base.Add(baseAddress);
        }

        public ServiceEndpoint AddServiceEndpoint(string implementedContract, Binding binding, string address) => AddServiceEndpoint(implementedContract, binding, new Uri(address, UriKind.RelativeOrAbsolute));
        public ServiceEndpoint AddServiceEndpoint(string implementedContract, Binding binding, Uri address) => AddServiceEndpoint(implementedContract, binding, address, null);
        public ServiceEndpoint AddServiceEndpoint(string implementedContract, Binding binding, string address, Uri? listenUri) => AddServiceEndpoint(implementedContract, binding, new Uri(address, UriKind.RelativeOrAbsolute), listenUri);
        public ServiceEndpoint AddServiceEndpoint(string implementedContract, Binding binding, Uri address, Uri? listenUri)
        {
            ArgumentNullException.ThrowIfNull(implementedContract);
            ArgumentNullException.ThrowIfNull(binding);
            ArgumentNullException.ThrowIfNull(address);
            if (State is not (CommunicationState.Created or CommunicationState.Opening)) throw new InvalidOperationException("The service is open already.");
            if (!_contracts.TryGetValue(implementedContract, out var contract)) throw new InvalidOperationException($"The service {Description?.Name} does not implement the contract {implementedContract}.");
            var endpoint = new ServiceEndpoint(contract, binding, new EndpointAddress(Whole(address, binding))) { ListenUri = Whole(listenUri ?? address, binding) };
            Description!.Endpoints.Add(endpoint);
            return endpoint;
        }

        public virtual void AddServiceEndpoint(ServiceEndpoint endpoint) => (Description ?? throw new InvalidOperationException("The service has no description yet.")).Endpoints.Add(endpoint);

        private Uri Whole(Uri address, Binding binding)
        {
            if (address.IsAbsoluteUri) return address;
            if (!_base.Contains(binding.Scheme)) throw new InvalidOperationException($"The service has no address that begins with {binding.Scheme}, as {binding.Name} needs it.");
            var b = _base[binding.Scheme];
            return address.OriginalString.Length == 0 ? b : new Uri(b.AbsoluteUri.TrimEnd('/') + "/" + address.OriginalString.TrimStart('/'));
        }

        /// <summary>One for every contract at every address, with the usual binding.</summary>
        public virtual ReadOnlyCollection<ServiceEndpoint> AddDefaultEndpoints() => new([..
            from a in _base
            let binding = a.Scheme switch { "http" => new BasicHttpBinding(), "net.tcp" => new NetTcpBinding(), "net.pipe" => (Binding)new NetNamedPipeBinding(), _ => null }
            where binding != null
            from c in _contracts.Keys
            select AddServiceEndpoint(c, binding, "")]);

        // ------------------------------------------------------------ open and closed

        protected virtual void InitializeRuntime()
        {
            var d = Description ?? throw new InvalidOperationException("The service has no description.");
            if (d.Endpoints.Count == 0) AddDefaultEndpoints();
            // A class without any contract was let through, whatever it may be good for.
            if (d.Endpoints.Count == 0 && _contracts.Count > 0) throw new InvalidOperationException($"The service {d.Name} has no address where it could be reached.");
            if (Single != null && d.Behaviors.Find<ServiceBehaviorAttribute>()?.InstanceContextMode != InstanceContextMode.Single)
                throw new InvalidOperationException($"The service {d.Name} is given as an object, so its InstanceContextMode has to be Single.");
            foreach (var b in d.Behaviors) b.Validate(d, this);
            foreach (var b in d.Behaviors) b.AddBindingParameters(d, this, d.Endpoints, []);
            var instances = new Instances(this, d.Behaviors.Find<ServiceBehaviorAttribute>() ?? new(), _context);
            foreach (var e in d.Endpoints)
            {
                var dispatcher = NewDispatcher();
                ChannelDispatchers.Add(dispatcher);
                _listening.Add(Listening.For(e, new Operations(this, e, dispatcher, instances)));
            }
            foreach (var b in d.Behaviors) b.ApplyDispatchBehavior(d, this);
        }

        /// <summary>Only there for its handlers of errors, which an app adds to it. Microsoft's package does not let others make one.</summary>
        private static ChannelDispatcher NewDispatcher()
        {
            var inner = typeof(ChannelDispatcher).Assembly.GetType("System.ServiceModel.Dispatcher.SharedRuntimeState", true)!;
            const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var state = inner.GetConstructor(Hidden, [typeof(bool)])!.Invoke([true]);
            return (ChannelDispatcher)typeof(ChannelDispatcher).GetConstructor(Hidden, [inner])!.Invoke([state]);
        }

        // Later it may be another thread.
        protected override void OnOpening()
        {
            base.OnOpening();
            _context = Description?.Behaviors.Find<ServiceBehaviorAttribute>()?.UseSynchronizationContext == false ? null : SynchronizationContext.Current;
        }

        protected override void OnOpen(TimeSpan timeout)
        {
            InitializeRuntime();
            try { foreach (var l in _listening) { l.Operations.Start(); l.Start(); } }
            catch { Stop(); throw; }
        }

        private void Stop()
        {
            foreach (var l in _listening) l.Dispose();
            _listening.Clear();
        }

        // Microsoft's package asks for these if the host is one of ours, and for the others if an app has made its own.
        protected override Task OnOpenAsync(TimeSpan timeout) { OnOpen(timeout); return Task.CompletedTask; }
        protected override Task OnCloseAsync(TimeSpan timeout) { OnClose(timeout); return Task.CompletedTask; }
        protected override void OnClose(TimeSpan timeout) => Stop();
        protected override void OnAbort() => Stop();
        protected override IAsyncResult OnBeginOpen(TimeSpan timeout, AsyncCallback callback, object state) => TaskToAsyncResult.Begin(Task.Run(() => OnOpen(timeout)), callback, state);
        protected override void OnEndOpen(IAsyncResult result) => TaskToAsyncResult.End(result);
        protected override IAsyncResult OnBeginClose(TimeSpan timeout, AsyncCallback callback, object state) => TaskToAsyncResult.Begin(Task.Run(() => OnClose(timeout)), callback, state);
        protected override void OnEndClose(IAsyncResult result) => TaskToAsyncResult.End(result);
        void IDisposable.Dispose() { if (State == CommunicationState.Faulted) Abort(); else Close(); }
    }

    public class ServiceHost : ServiceHostBase
    {
        private Type? _type;

        protected ServiceHost() { }
        public ServiceHost(Type serviceType, params Uri[] baseAddresses) => InitializeDescription(serviceType ?? throw new ArgumentNullException(nameof(serviceType)), new(baseAddresses));
        public ServiceHost(object singletonInstance, params Uri[] baseAddresses) => InitializeDescription(singletonInstance ?? throw new ArgumentNullException(nameof(singletonInstance)), new(baseAddresses));

        public object? SingletonInstance { get; private set; }
        internal override object? Single => SingletonInstance;

        protected void InitializeDescription(Type serviceType, UriSchemeKeyedCollection baseAddresses)
        {
            _type = serviceType;
            InitializeDescription(baseAddresses);
        }

        protected void InitializeDescription(object singletonInstance, UriSchemeKeyedCollection baseAddresses)
        {
            SingletonInstance = singletonInstance;
            InitializeDescription(singletonInstance.GetType(), baseAddresses);
        }

        protected override ServiceDescription CreateDescription(out IDictionary<string, ContractDescription> implementedContracts)
        {
            var all = _type!.GetInterfaces().Append(_type).Where(t => t.IsDefined(typeof(ServiceContractAttribute), false)).Select(t => ContractDescription.GetContract(t)).ToList();
            implementedContracts = all.ToDictionary(c => c.ConfigurationName ?? c.ContractType.FullName!);
            return ServiceDescription.GetService(_type);
        }

        private string NameOf(Type contract) => ImplementedContracts.FirstOrDefault(c => c.Value.ContractType == contract).Key ?? throw new InvalidOperationException($"The service {Description?.Name} does not implement the contract {contract}.");

        public ServiceEndpoint AddServiceEndpoint(Type implementedContract, Binding binding, string address) => AddServiceEndpoint(NameOf(implementedContract), binding, address);
        public ServiceEndpoint AddServiceEndpoint(Type implementedContract, Binding binding, Uri address) => AddServiceEndpoint(NameOf(implementedContract), binding, address);
        public ServiceEndpoint AddServiceEndpoint(Type implementedContract, Binding binding, string address, Uri? listenUri) => AddServiceEndpoint(NameOf(implementedContract), binding, address, listenUri);
        public ServiceEndpoint AddServiceEndpoint(Type implementedContract, Binding binding, Uri address, Uri? listenUri) => AddServiceEndpoint(NameOf(implementedContract), binding, address, listenUri);
    }
}
