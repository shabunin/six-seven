using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.Serialization;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.ServiceModel.Dispatcher;
using System.Threading;
using System.Threading.Tasks;

namespace OldApp
{
    [DataContract] public class Shape { [DataMember] public string Name { get; set; } }
    [DataContract] public class Circle : Shape { [DataMember] public double Radius { get; set; } }
    [DataContract] public class TooBig { [DataMember] public int Most { get; set; } }

    [ServiceContract(Namespace = "http://example.org/shapes", SessionMode = SessionMode.Allowed)]
    [ServiceKnownType(typeof(Circle))]
    public interface IShapes
    {
        [OperationContract] string Add(Shape shape, int times);
        [OperationContract] Shape[] All();
        [OperationContract] bool Find(string name, out Shape found, ref int asked);
        [OperationContract, FaultContract(typeof(TooBig))] void Grow(double radius);
        [OperationContract] void Break();
        [OperationContract(IsOneWay = true)] void Tell(string what);
        [OperationContract] string Heard();
        [OperationContract] Task<int> Later(int n);
        [OperationContract] byte[] Data(int size);
        [OperationContract] int Count();
    }

    [ServiceBehavior(InstanceContextMode = InstanceContextMode.Single, ConcurrencyMode = ConcurrencyMode.Multiple, UseSynchronizationContext = false)]
    public class Shapes : IShapes
    {
        private readonly List<Shape> _all = new List<Shape>();
        private readonly ManualResetEvent _told = new ManualResetEvent(false);
        private string _heard;
        private int _count;

        public string Add(Shape shape, int times)
        {
            lock (_all) for (var i = 0; i < times; i++) _all.Add(shape);
            return shape.GetType().Name + " " + shape.Name;
        }
        public Shape[] All() { lock (_all) return _all.ToArray(); }
        public bool Find(string name, out Shape found, ref int asked) { asked++; lock (_all) found = _all.FirstOrDefault(s => s.Name == name); return found != null; }
        public void Grow(double radius) { if (radius > 5) throw new FaultException<TooBig>(new TooBig { Most = 5 }, "too big"); }
        public void Break() { throw new InvalidOperationException("broken inside"); }
        public void Tell(string what) { _heard = what; _told.Set(); }
        public string Heard() { _told.WaitOne(10000); return _heard; }
        public async Task<int> Later(int n) { await Task.Delay(20); return n * 2; }
        public byte[] Data(int size) { return new byte[size]; }
        public int Count() { return Interlocked.Increment(ref _count); }
    }

    /// <summary>One for each session.</summary>
    [ServiceBehavior(InstanceContextMode = InstanceContextMode.PerSession, IncludeExceptionDetailInFaults = true)]
    public class OwnShapes : Shapes { }
    [ServiceBehavior(InstanceContextMode = InstanceContextMode.PerCall)]
    public class ShortShapes : Shapes { }

    /// <summary>Gets to know of the errors, and says what the caller is told.</summary>
    public class Seen : IErrorHandler, IServiceBehavior
    {
        private readonly bool _isKept;
        public Seen(bool isKept) { _isKept = isKept; }
        public string Last = "";
        public bool HandleError(Exception error) { Last = error.Message; return _isKept; }
        public void ProvideFault(Exception error, MessageVersion version, ref Message fault)
        {
            if (_isKept) fault = Message.CreateMessage(version, new FaultException("in other words").CreateMessageFault(), "http://example.org/other");
        }
        public void Validate(ServiceDescription description, ServiceHostBase host) { }
        public void AddBindingParameters(ServiceDescription description, ServiceHostBase host, Collection<ServiceEndpoint> endpoints, BindingParameterCollection parameters) { }
        public void ApplyDispatchBehavior(ServiceDescription description, ServiceHostBase host) { foreach (ChannelDispatcher d in host.ChannelDispatchers) d.ErrorHandlers.Add(this); }
    }

    /// <summary>A service and its caller, as apps have them that talk to each other.</summary>
    public static class Service
    {
        private static Binding Make(string kind)
        {
            switch (kind)
            {
                case "pipe": return new NetNamedPipeBinding { MaxBufferSize = 1 << 20, MaxReceivedMessageSize = 1 << 20, ReaderQuotas = { MaxArrayLength = 1 << 20 } };
                case "open pipe": return new NetNamedPipeBinding(NetNamedPipeSecurityMode.None) { MaxBufferSize = 1 << 20, MaxReceivedMessageSize = 1 << 20, ReaderQuotas = { MaxArrayLength = 1 << 20 } };
                case "tcp": return new NetTcpBinding(SecurityMode.None) { MaxBufferSize = 1 << 20, MaxReceivedMessageSize = 1 << 20, ReaderQuotas = { MaxArrayLength = 1 << 20 } };
                case "safe tcp": return new NetTcpBinding { MaxBufferSize = 1 << 20, MaxReceivedMessageSize = 1 << 20, ReaderQuotas = { MaxArrayLength = 1 << 20 } };
                case "once": return new CustomBinding(new BinaryMessageEncodingBindingElement { ReaderQuotas = { MaxArrayLength = 1 << 20 } }, new TcpTransportBindingElement { TransferMode = TransferMode.Streamed, MaxReceivedMessageSize = 1 << 20 });
                case "new http": return new WSHttpBinding(SecurityMode.None) { MaxReceivedMessageSize = 1 << 20, ReaderQuotas = { MaxArrayLength = 1 << 20 } };
                default: return new BasicHttpBinding { MaxReceivedMessageSize = 1 << 20, MaxBufferSize = 1 << 20, ReaderQuotas = { MaxArrayLength = 1 << 20 } };
            }
        }

        private static string Told(Action a)
        {
            try { a(); return "nothing"; }
            catch (FaultException<TooBig> e) { return "most " + e.Detail.Most + " " + e.Message; }
            catch (FaultException<ExceptionDetail> e) { return e.Detail.Type + ": " + e.Message; }
            catch (FaultException e) { return "fault " + e.Code.Name + " " + (e.Code.SubCode ?? e.Code).Name + " " + e.Action; }
            catch (Exception e) { return e.GetType().Name; }
        }

        private static T With<T>(string kind, string address, Func<IShapes, T> work)
        {
            var factory = new ChannelFactory<IShapes>(Make(kind), new EndpointAddress(address));
            var shapes = factory.CreateChannel();
            var isFine = false;
            try { var r = work(shapes); isFine = true; return r; }
            finally { if (isFine) { ((ICommunicationObject)shapes).Close(); factory.Close(); } else factory.Abort(); }
        }

        public static string All(string kind, string address) { using (Serve(kind, address)) return Ask(kind, address); }

        /// <summary>Errors that a handler of the service has dealt with.</summary>
        public static string Handled(string kind, string address, bool isKept)
        {
            var seen = new Seen(isKept);
            using (var host = new ServiceHost(new Shapes()))
            {
                host.Description.Behaviors.Add(seen);
                host.AddServiceEndpoint(typeof(IShapes), Make(kind), address);
                host.Open();
                var told = Breaks(kind, address);
                // It may hear of it after the caller.
                for (var i = 0; seen.Last == "" && i < 100; i++) Thread.Sleep(50);
                return told + ", " + seen.Last;
            }
        }

        /// <summary>A service that is there until it is disposed of.</summary>
        public static IDisposable Serve(string kind, string address)
        {
            var host = new ServiceHost(new Shapes());
            host.Description.Behaviors.Remove<ServiceDebugBehavior>();
            host.Description.Behaviors.Add(new ServiceDebugBehavior { IncludeExceptionDetailInFaults = true });
            host.AddServiceEndpoint(typeof(IShapes), Make(kind), address);
            host.Open();
            return host;
        }

        /// <summary>The caller's side: all that it gets to know.</summary>
        public static string Ask(string kind, string address)
        {
            var all = With(kind, address, s =>
                {
                    var said = s.Add(new Circle { Name = "a", Radius = 2 }, 2) + ", " + s.Add(new Shape { Name = "b" }, 1);
                    said += ", " + string.Join(" ", s.All().Select(x => x is Circle c ? x.Name + c.Radius : x.Name));
                    Shape found; var asked = 4;
                    said += ", " + s.Find("b", out found, ref asked) + " " + found.Name + " " + asked + " " + s.Find("c", out found, ref asked) + " " + (found == null);
                    said += ", " + Told(() => s.Grow(3)) + ", " + Told(() => s.Grow(8));
                    s.Tell("hello");
                    said += ", " + s.Heard() + " " + s.Later(21).Result + " " + s.Data(200000).Length;
                    return said + ", " + string.Join(" ", Enumerable.Range(0, 20).Select(i => Task.Run(() => s.Later(i))).ToArray().Select(t => t.Result));
                });
            return all + ", " + Breaks(kind, address);
        }

        /// <summary>An error that the service does not expect ends a session. What the caller has then.</summary>
        private static string Breaks(string kind, string address)
        {
            var factory = new ChannelFactory<IShapes>(Make(kind), new EndpointAddress(address));
            var shapes = factory.CreateChannel();
            try { var told = Told(shapes.Break); Thread.Sleep(300); return told + " " + Told(() => shapes.Count()); }
            finally { ((ICommunicationObject)shapes).Abort(); factory.Abort(); }
        }

        /// <summary>How long an object of the service lives: two callers, each asks twice.</summary>
        public static string Lives(string kind, string address, bool isOwn)
        {
            using (var host = new ServiceHost(isOwn ? typeof(OwnShapes) : typeof(ShortShapes), new Uri(address)))
            {
                host.AddServiceEndpoint(typeof(IShapes), Make(kind), "shapes");
                host.Open();
                Func<IShapes, string> twice = s => s.Count() + "" + s.Count();
                return With(kind, address + "/shapes", twice) + " " + With(kind, address + "/shapes", twice) + " " + Breaks(kind, address + "/shapes") + " " + host.State + " " + host.BaseAddresses.Count;
            }
        }

        /// <summary>What goes wrong is told as it was there.</summary>
        public static string Wrong(string kind, string address)
        {
            var said = Told(() => With(kind, address, s => s.Count()));
            var host = new ServiceHost(new Shapes());
            host.AddServiceEndpoint(typeof(IShapes), Make(kind), address);
            host.Open();
            said += " " + Told(() => { var other = new ServiceHost(new Shapes()); other.AddServiceEndpoint(typeof(IShapes), Make(kind), address); other.Open(); });
            said += " " + Told(() => With(kind, address + "/elsewhere", s => s.Count()));
            host.Close();
            said += " " + host.State + " " + Told(() => With(kind, address, s => s.Count()));
            said += " " + Told(() => new ServiceHost(typeof(Old)).Open()) + " " + Told(() => new ServiceHost(typeof(Shapes)).Open()) + " " + Told(() => new ServiceHost(new OwnShapes()));
            said += " " + Told(() => { var h = new ServiceHost(new OwnShapes()); h.AddServiceEndpoint(typeof(IShapes), Make(kind), address); h.Open(); });
            return said;
        }
    }
}
