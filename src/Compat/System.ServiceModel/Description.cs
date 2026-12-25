using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.ServiceModel.Channels;
using System.ServiceModel.Dispatcher;

// What a service is made of. Microsoft's packages for .NET have this for clients only.
namespace System.ServiceModel
{
    /// <summary>How a service works with its callers. Names that are here without an effect say so.</summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class ServiceBehaviorAttribute : Attribute, Description.IServiceBehavior
    {
        public InstanceContextMode InstanceContextMode { get; set; } = InstanceContextMode.PerSession;
        public ConcurrencyMode ConcurrencyMode { get; set; } = ConcurrencyMode.Single;
        public bool IncludeExceptionDetailInFaults { get; set; }
        /// <summary>The operations run where the host was opened, as in the thread of a window.</summary>
        public bool UseSynchronizationContext { get; set; } = true;
        public string? Name { get; set; }
        public string? Namespace { get; set; }
        public string? ConfigurationName { get; set; }
        // Without an effect.
        public AddressFilterMode AddressFilterMode { get; set; }
        public bool AutomaticSessionShutdown { get; set; } = true;
        public bool EnsureOrderedDispatch { get; set; }
        public bool IgnoreExtensionDataObject { get; set; }
        public int MaxItemsInObjectGraph { get; set; } = int.MaxValue;
        public bool ReleaseServiceInstanceOnTransactionComplete { get; set; } = true;
        public bool TransactionAutoCompleteOnSessionClose { get; set; }
        public string? TransactionTimeout { get; set; }
        public bool ValidateMustUnderstand { get; set; } = true;

        void Description.IServiceBehavior.Validate(Description.ServiceDescription serviceDescription, ServiceHostBase serviceHostBase) { }
        void Description.IServiceBehavior.AddBindingParameters(Description.ServiceDescription serviceDescription, ServiceHostBase serviceHostBase, Collection<Description.ServiceEndpoint> endpoints, BindingParameterCollection bindingParameters) { }
        void Description.IServiceBehavior.ApplyDispatchBehavior(Description.ServiceDescription serviceDescription, ServiceHostBase serviceHostBase) { }
    }

    public enum AddressFilterMode { Exact, Prefix, Any }
}

namespace System.ServiceModel.Description
{
    public interface IServiceBehavior
    {
        void Validate(ServiceDescription serviceDescription, ServiceHostBase serviceHostBase);
        void AddBindingParameters(ServiceDescription serviceDescription, ServiceHostBase serviceHostBase, Collection<ServiceEndpoint> endpoints, BindingParameterCollection bindingParameters);
        void ApplyDispatchBehavior(ServiceDescription serviceDescription, ServiceHostBase serviceHostBase);
    }

    public class ServiceDebugBehavior : IServiceBehavior
    {
        public bool IncludeExceptionDetailInFaults { get; set; }
        /// <summary>The page that a browser gets.</summary>
        public bool HttpHelpPageEnabled { get; set; } = true;
        public bool HttpsHelpPageEnabled { get; set; } = true;
        public Uri? HttpHelpPageUrl { get; set; }
        public Uri? HttpsHelpPageUrl { get; set; }
        void IServiceBehavior.Validate(ServiceDescription serviceDescription, ServiceHostBase serviceHostBase) { }
        void IServiceBehavior.AddBindingParameters(ServiceDescription serviceDescription, ServiceHostBase serviceHostBase, Collection<ServiceEndpoint> endpoints, BindingParameterCollection bindingParameters) { }
        void IServiceBehavior.ApplyDispatchBehavior(ServiceDescription serviceDescription, ServiceHostBase serviceHostBase) { }
    }

    public class ServiceEndpointCollection : Collection<ServiceEndpoint>
    {
        internal ServiceEndpointCollection() { }
        public ServiceEndpoint? Find(Type contractType) => this.FirstOrDefault(e => e.Contract.ContractType == contractType);
        public ServiceEndpoint? Find(Uri address) => this.FirstOrDefault(e => e.Address?.Uri == address);
        public Collection<ServiceEndpoint> FindAll(Type contractType) => new([.. this.Where(e => e.Contract.ContractType == contractType)]);
    }

    public class ServiceDescription
    {
        public ServiceDescription() { }
        public ServiceDescription(IEnumerable<ServiceEndpoint> endpoints) { foreach (var e in endpoints) Endpoints.Add(e); }

        public string Name { get; set; } = "";
        public string Namespace { get; set; } = "http://tempuri.org/";
        public string ConfigurationName { get; set; } = "";
        public Type? ServiceType { get; set; }
        public KeyedByTypeCollection<IServiceBehavior> Behaviors { get; } = [];
        public ServiceEndpointCollection Endpoints { get; } = [];

        public static ServiceDescription GetService(Type serviceType)
        {
            ArgumentNullException.ThrowIfNull(serviceType);
            if (!serviceType.IsClass) throw new ArgumentException($"{serviceType} is no class.", nameof(serviceType));
            var d = new ServiceDescription { ServiceType = serviceType, Name = serviceType.Name, ConfigurationName = serviceType.FullName ?? serviceType.Name };
            // First what the class says of itself, then what each service has.
            foreach (var b in serviceType.GetCustomAttributes(true).OfType<IServiceBehavior>()) d.Behaviors.Add(b);
            if (d.Behaviors.Find<ServiceBehaviorAttribute>() is not { } own) d.Behaviors.Insert(0, own = new());
            if (!d.Behaviors.Contains(typeof(ServiceDebugBehavior))) d.Behaviors.Add(new ServiceDebugBehavior());
            (d.Name, d.Namespace, d.ConfigurationName) = (own.Name ?? d.Name, own.Namespace ?? d.Namespace, own.ConfigurationName ?? d.ConfigurationName);
            return d;
        }

        public static ServiceDescription GetService(object serviceImplementation) => GetService((serviceImplementation ?? throw new ArgumentNullException(nameof(serviceImplementation))).GetType());
    }
}

namespace System.ServiceModel.Dispatcher
{
    public class ChannelDispatcherCollection : SynchronizedCollection<ChannelDispatcherBase>
    {
        internal ChannelDispatcherCollection() { }
    }
}
