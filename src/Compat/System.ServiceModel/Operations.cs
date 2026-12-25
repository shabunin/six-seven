using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.ServiceModel.Dispatcher;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace System.ServiceModel
{
    /// <summary>The objects that do the work: one for all, one for each session or one for each call.</summary>
    internal sealed class Instances(ServiceHostBase host, ServiceBehaviorAttribute how, SynchronizationContext? context)
    {
        internal sealed class Instance(object service) : IDisposable
        {
            public object Service { get; } = service;
            public SemaphoreSlim Turn { get; } = new(1, 1);
            public void Dispose() { (Service as IDisposable)?.Dispose(); Turn.Dispose(); }
        }

        private Instance? _single;
        private readonly Lock _lock = new();
        private Type Type => host.Description!.ServiceType!;
        public bool IsAlone => how.ConcurrencyMode != ConcurrencyMode.Multiple;
        public bool TellsAll => how.IncludeExceptionDetailInFaults || host.Description!.Behaviors.Find<ServiceDebugBehavior>()?.IncludeExceptionDetailInFaults == true;

        private Instance Make() => new(Activator.CreateInstance(Type, true)!);

        /// <param name="session">What the session has had so far; stays null where there are no sessions.</param>
        public async Task<T> With<T>(Session? session, Func<object, Task<T>> work)
        {
            var isOnce = false;
            Instance i;
            lock (_lock)
                if (how.InstanceContextMode == InstanceContextMode.Single) i = _single ??= host.Single is { } given ? new(given) : Make();
                else if (how.InstanceContextMode == InstanceContextMode.PerSession && session != null) i = session.Instance ??= Make();
                else (i, isOnce) = (Make(), true);
            if (IsAlone) await i.Turn.WaitAsync().ConfigureAwait(false);
            try { return await Run(() => work(i.Service)).ConfigureAwait(false); }
            finally
            {
                if (IsAlone) i.Turn.Release();
                if (isOnce) i.Dispose();
            }
        }

        private Task<T> Run<T>(Func<Task<T>> work)
        {
            if (context == null) return Task.Run(work);
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            context.Post(async _ =>
            {
                try { done.SetResult(await work()); }
                catch (Exception e) { done.SetException(e); }
            }, null);
            return done.Task;
        }
    }

    /// <summary>One caller who stays connected.</summary>
    internal sealed class Session : IDisposable
    {
        public Instances.Instance? Instance { get; set; }
        public void Dispose() => Instance?.Dispose();
    }

    /// <param name="Reply">Null when nobody waits for one.</param>
    /// <param name="IsOver">After an error that nobody has expected the service has nothing more to do with the session.</param>
    internal readonly record struct Outcome(Message? Reply, bool IsOver = false);

    /// <summary>Turns the messages that come to an address into calls of the service, and what comes out of these into answers.</summary>
    internal sealed class Operations
    {
        private const string Inner = "http://schemas.microsoft.com/net/2005/12/windowscommunicationfoundation/dispatcher";
        private readonly ServiceHostBase _host;
        private readonly ChannelDispatcher _dispatcher;
        private readonly Instances _instances;
        private IErrorHandler[] _handlers = [];
        private readonly Dictionary<string, Operation> _all = new(StringComparer.Ordinal);

        public Operations(ServiceHostBase host, ServiceEndpoint endpoint, ChannelDispatcher dispatcher, Instances instances)
        {
            (_host, _dispatcher, _instances) = (host, dispatcher, instances);
            if (endpoint.Contract.CallbackContractType != null) throw new NotSupportedException($"The contract {endpoint.Contract.Name} calls its callers back. Services here cannot do that.");
            foreach (var o in endpoint.Contract.Operations) _all[o.Messages[0].Action] = new(o);
        }

        public string Name => _host.Description!.Name;

        /// <summary>Handlers of errors that are added later have no effect, as it was.</summary>
        public void Start() => _handlers = [.. _dispatcher.ErrorHandlers];

        /// <param name="action">What the request wants, where its transport says so and not the message.</param>
        public async Task<Outcome> Answer(Message request, string? action, Session? session)
        {
            action ??= request.Headers.Action ?? "";
            if (!_all.TryGetValue(action, out var o) && !_all.TryGetValue("*", out o))
            {
                _host.Unknown(request);
                return new(Reply(request, Fault(request, new FaultCode("ActionNotSupported", "http://www.w3.org/2005/08/addressing"), $"The service has no operation for {action}."), null));
            }
            try
            {
                object?[] given;
                try { given = o.Read(request); }
                catch (Exception e) when (e is SerializationException or XmlException or FormatException)
                {
                    return o.IsOneWay ? default : new(Reply(request, Fault(request, new FaultCode("DeserializationFailed", Inner), $"What came for {o.Name} cannot be read: {e.Message}"), Inner + "/fault"));
                }
                var (result, others) = await _instances.With(session, s => o.Call(s, given)).ConfigureAwait(false);
                if (o.IsOneWay) return default;
                return new(Reply(request, o.IsUntyped && result is Message own ? own : Message.CreateMessage(request.Version, o.ReplyAction, o.Write(result, others)), null));
            }
            catch (Exception e) { return Failed(request, o, e); }
        }

        private Outcome Failed(Message request, Operation o, Exception e)
        {
            Message? fault = null;
            foreach (var h in _handlers) h.ProvideFault(e, request.Version, ref fault!);
            var known = e as FaultException;
            var isOver = !_handlers.Any(h => h.HandleError(e)) && known == null;
            if (o.IsOneWay) return new(null, isOver);
            if (fault != null) return new(Reply(request, fault, null), isOver);
            if (known != null) return new(Reply(request, Message.CreateMessage(request.Version, known.CreateMessageFault(), known.Action ?? o.FaultAction(known) ?? "http://www.w3.org/2005/08/addressing/soap/fault"), null));
            var code = FaultCode.CreateReceiverFaultCode("InternalServiceFault", Inner);
            return new(Reply(request, Message.CreateMessage(request.Version, _instances.TellsAll
                ? MessageFault.CreateFault(code, new FaultReason(e.Message), new ExceptionDetail(e))
                : MessageFault.CreateFault(code, $"The operation {o.Name} failed. The service does not say why: IncludeExceptionDetailInFaults is off."), Inner + "/fault"), null), isOver);
        }

        private static Message Fault(Message request, FaultCode code, string reason) =>
            Message.CreateMessage(request.Version, MessageFault.CreateFault(FaultCode.CreateSenderFaultCode(code), reason), "http://www.w3.org/2005/08/addressing/fault");

        /// <summary>The caller knows by the header which of its questions this is for.</summary>
        private static Message Reply(Message request, Message reply, string? action)
        {
            if (reply.Version.Addressing == AddressingVersion.None)
            {
                // The answer to a question over HTTP needs no address, and the old form of SOAP has no place for one.
                (reply.Headers.Action, reply.Headers.To) = (null, null);
                return reply;
            }
            if (action != null) reply.Headers.Action = action;
            if (reply.Headers.RelatesTo == null && request.Headers.MessageId is { } id) reply.Headers.RelatesTo = id;
            if (reply.Headers.To == null && request.Headers.ReplyTo is { IsAnonymous: false } to) reply.Headers.To = to.Uri;
            return reply;
        }

        // ------------------------------------------------------------ one operation

        private sealed class Operation
        {
            private readonly OperationDescription _of;
            private readonly MethodInfo _method;
            private readonly MethodInfo? _end;
            private readonly MessageDescription _request;
            private readonly MessageDescription? _reply;
            private readonly Dictionary<MessagePartDescription, XmlObjectSerializer> _serializers = [];

            public Operation(OperationDescription of)
            {
                _of = of;
                _method = of.SyncMethod ?? of.TaskMethod ?? of.BeginMethod;
                _end = _method == of.BeginMethod ? of.EndMethod : null;
                _request = of.Messages[0];
                _reply = of.Messages.Count > 1 ? of.Messages[1] : null;
                if (of.Messages.Any(m => m.MessageType != null)) throw new NotSupportedException($"The operation {of.Name} has a message contract. Services here know only data contracts.");
                if (of.Behaviors.Contains(typeof(XmlSerializerOperationBehavior))) throw new NotSupportedException($"The operation {of.Name} uses the XmlSerializer. Services here know only data contracts.");
            }

            public string Name => _of.Name;
            public bool IsOneWay => _reply == null;
            public string ReplyAction => _reply!.Action;
            public bool IsUntyped => _reply?.Body.ReturnValue?.Type == typeof(Message);
            private bool TakesMessage => _request.Body.Parts.Count == 1 && _request.Body.Parts[0].Type == typeof(Message);
            public string? FaultAction(FaultException e) => e.GetType() is { IsGenericType: true } t ? _of.Faults.FirstOrDefault(f => f.DetailType == t.GetGenericArguments()[0])?.Action : null;

            private XmlObjectSerializer Serializer(MessagePartDescription p)
            {
                lock (_serializers)
                    return _serializers.TryGetValue(p, out var s) ? s : _serializers[p] = _of.Behaviors.Find<DataContractSerializerOperationBehavior>() is { } b
                        ? b.CreateSerializer(p.Type, p.Name, p.Namespace, _of.KnownTypes) : new DataContractSerializer(p.Type, p.Name, p.Namespace, _of.KnownTypes);
            }

            /// <summary>What the operation is called with. Something that the caller left out is as if it was never set.</summary>
            public object?[] Read(Message request)
            {
                if (TakesMessage) return [request];
                var parts = _request.Body.Parts;
                var all = parts.ToDictionary(p => p, p => p.Type.IsValueType ? Activator.CreateInstance(p.Type) : null);
                if (!request.IsEmpty)
                {
                    using var r = request.GetReaderAtBodyContents();
                    var isWrapped = _request.Body.WrapperName != null;
                    if (isWrapped)
                    {
                        var isEmpty = r.IsEmptyElement;
                        r.ReadStartElement(_request.Body.WrapperName!, _request.Body.WrapperNamespace);
                        if (isEmpty) return [.. parts.OrderBy(p => p.Index).Select(p => all[p])];
                    }
                    while (r.MoveToContent() == XmlNodeType.Element)
                    {
                        if (parts.FirstOrDefault(p => p.Name == r.LocalName && p.Namespace == r.NamespaceURI) is { } part) all[part] = Serializer(part).ReadObject(r, false);
                        else r.Skip();
                    }
                }
                return [.. parts.OrderBy(p => p.Index).Select(p => all[p])];
            }

            /// <summary>Calls the method, whichever of the three forms it has.</summary>
            public async Task<(object? Result, object?[] Others)> Call(object service, object?[] given)
            {
                const BindingFlags AsItIs = BindingFlags.DoNotWrapExceptions;
                var parameters = _method.GetParameters();
                if (_end != null) parameters = parameters[..^2];
                var arguments = new object?[parameters.Length + (_end == null ? 0 : 2)];
                var next = 0;
                for (var i = 0; i < parameters.Length; i++) if (!parameters[i].IsOut || !parameters[i].ParameterType.IsByRef) arguments[i] = next < given.Length ? given[next++] : null;
                if (_end != null)
                {
                    var done = new TaskCompletionSource<IAsyncResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                    arguments[^2] = new AsyncCallback(r => done.TrySetResult(r));
                    _method.Invoke(service, AsItIs, null, arguments, null);
                    var results = _end.GetParameters();
                    var ended = new object?[results.Length];
                    ended[^1] = await done.Task;
                    return (_end.Invoke(service, AsItIs, null, ended, null), [.. ended[..^1].Where((_, i) => results[i].ParameterType.IsByRef)]);
                }
                var result = _method.Invoke(service, AsItIs, null, arguments, null);
                if (result is Task task)
                {
                    await task;
                    var kind = _method.ReturnType;
                    return (kind.IsGenericType ? kind.GetProperty("Result")!.GetValue(task) : null, []);
                }
                return (result, [.. arguments.Where((_, i) => parameters[i].ParameterType.IsByRef)]);
            }

            public BodyWriter Write(object? result, object?[] others) => new Answered(this, result, others);

            private sealed class Answered(Operation of, object? result, object?[] others) : BodyWriter(true)
            {
                protected override void OnWriteBodyContents(XmlDictionaryWriter writer)
                {
                    var body = of._reply!.Body;
                    if (body.WrapperName != null) writer.WriteStartElement(body.WrapperName, body.WrapperNamespace);
                    if (body.ReturnValue is { } value && value.Type != typeof(void)) of.Serializer(value).WriteObject(writer, result);
                    foreach (var p in body.Parts.OrderBy(p => p.Index)) of.Serializer(p).WriteObject(writer, p.Index < others.Length ? others[p.Index] : null);
                    if (body.WrapperName != null) writer.WriteEndElement();
                }
            }
        }
    }
}
