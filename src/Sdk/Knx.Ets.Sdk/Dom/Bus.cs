using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.PlugIn;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using Priority = Knx.Ets.Common.Types.Enumerations.Priority;

// What apps do with the bus. They use the one connection of the program, so what they send is seen in the
// monitor.

namespace Knx.Ets.Sdk
{
    public sealed partial class Root
    {
        private IBusStation? Bus => Host?.Bus is { Info.IsOn: true, Link: not null } bus ? bus : null;

        public bool IsConnectionAvailable(Device device) => Bus != null;

        // There is one connection for all lines.
        public KnxCommunicationSync CreateSyncKnxGroupCommunication() => Bus is { } bus ? new(bus) : null!;
        public KnxCommunicationSync CreateSyncKnxGroupCommunication(Line line) => CreateSyncKnxGroupCommunication();
        public KnxCommunicationAsync CreateAsyncKnxGroupCommunication() => Bus is { } bus ? new(bus) : null!;
        public KnxCommunicationAsync CreateAsyncKnxGroupCommunication(Line line) => CreateAsyncKnxGroupCommunication();
        public Task<KnxCommunicationSync> CreateGroupCommunicationAsync(Segment segment) => Task.FromResult(CreateSyncKnxGroupCommunication());

        public NetworkManagement CreateNetworkManagement(Line line) => Bus is { } bus ? new(Model, bus) : null!;
        public Task<NetworkManagement> CreateNetworkManagementAsync(Segment segment) => Task.FromResult(CreateNetworkManagement(null!));

        public DeviceManagement CreateDeviceManagement(Device device, bool connectionless)
        {
            ArgumentNullException.ThrowIfNull(device);
            if (device.IndividualAddress is not { } address) return null!;
            var toolKey = device.ToolKey is { Length: 16 } k ? k : Bus?.Security.ToolKey((ushort)address);
            return CreateDeviceManagement((ushort)address, Model.Project.DefaultInstallation.BcuKey, connectionless, toolKey);
        }
        public DeviceManagement CreateDeviceManagement(ushort individualAddress, uint accessKey, bool connectionless) => CreateDeviceManagement(individualAddress, accessKey, connectionless, Bus?.Security.ToolKey(individualAddress));
        private DeviceManagement CreateDeviceManagement(ushort individualAddress, uint accessKey, bool connectionless, byte[]? toolKey) => Bus is { } bus ? new(Model, bus, individualAddress, accessKey, connectionless, toolKey) : null!;
        public Task<DeviceManagement> CreateDeviceManagementAsync(Device device, bool connectionless) => Task.FromResult(CreateDeviceManagement(device, connectionless));
        public Task<DeviceManagement> CreateDeviceManagementAsync(ushort individualAddress, uint accessKey, bool connectionless) => Task.FromResult(CreateDeviceManagement(individualAddress, accessKey, connectionless));
        public Task<DeviceManagement> CreateDeviceManagementAsync(ushort individualAddress, byte[] toolKey, uint accessKey, bool connectionless) => Task.FromResult(CreateDeviceManagement(individualAddress, accessKey, connectionless, toolKey));
        public Task<DeviceManagement> CreateDeviceManagementAsync(ushort individualAddress, byte[] toolKey, uint accessKey, bool connectionless, KnxRFMode? rfMode) => Task.FromResult(CreateDeviceManagement(individualAddress, accessKey, connectionless, toolKey));

        public bool ReadDeviceInfo(Device device, bool includeGroupCommunication) => Operate(device, OnlineOperationType.DeviceInfo, includeGroupCommunication);
        public void ResetDevice(Device device) => Operate(device, OnlineOperationType.ResetDevice, false);
        public bool StartDownload(Device device, LoadDeviceOptions downloadType) => (DeviceTask?)(downloadType switch
        {
            LoadDeviceOptions.All => DeviceTask.All,
            LoadDeviceOptions.Partial => DeviceTask.Partial,
            LoadDeviceOptions.LoadApplicationProgram => DeviceTask.Program,
            LoadDeviceOptions.LoadNetworkConfiguration => DeviceTask.Address,
            LoadDeviceOptions.ProgramNetworkConfigurationBySerialNumber => DeviceTask.AddressBySerial,
            _ => null,
        }) is { } task && Operate(device, OnlineOperationType.LoadDevice, false, task);
        public bool StartUnload(Device device, bool fullUnload) => Operate(device, OnlineOperationType.UnloadDevice, false, fullUnload ? DeviceTask.UnloadAll : DeviceTask.Unload);
        public bool StartOverwritingIndividualAddress(Device device, ushort currentAddress) => Operate(device, OnlineOperationType.LoadDevice, false, DeviceTask.Overwrite, currentAddress);
        public void CancelPendingOperations() => Host?.CancelOperations();

        /// <summary>Puts something that the program does with a device behind what it does already, and tells how it goes on.</summary>
        private bool Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task = null, ushort? from = null)
        {
            ArgumentNullException.ThrowIfNull(device);
            if (Host is not { } host || Bus is not { } bus || !device.IndividualAddress.HasValue) return false;
            var by = bus.Info.Way?.Name ?? "";
            host.Operate(device, type, isWithGroups, task, from,
                (state, error) => Model.Project.Tell(device, new OnlineOperationStateChangedEventArgs { Device = device, OperationType = type, BusConnectionInfo = by, State = state, ErrorMessage = error }),
                percent => Model.Project.Tell(device, new OnlineOperationProgressChangedEventArgs { Device = device, OperationType = type, BusConnectionInfo = by, ProgressInPercent = percent }));
            return true;
        }

        public Task DisplayMonitorFileAsync(string fileName, bool reusePanel, bool replace)
        {
            ArgumentNullException.ThrowIfNull(fileName);
            Host?.ShowTelegrams(fileName, reusePanel, replace);
            return Task.CompletedTask;
        }
    }

    internal partial interface IHost
    {
        /// <summary>The connection of the program to the bus.</summary>
        IBusStation? Bus { get; }
        /// <summary>Does one thing after the other with devices. What is told comes from the thread of the windows.</summary>
        /// <param name="task">What is to be loaded, when it is that.</param>
        /// <param name="from">The address that the device has now, when it gets another.</param>
        void Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from, Action<OnlineOperationState, string?> state, Action<uint> percent);
        void CancelOperations();
        void ShowTelegrams(string path, bool isReused, bool isReplaced);
    }
}

namespace Knx.Ets.Sdk.Project
{
    public sealed partial class Project
    {
        internal void Tell(Device device, OnlineOperationEventArgs e) => OnOnlineOperationsEvent?.Invoke(device, e);
    }

    public abstract partial class OnlineOperationEventArgs
    {
        private protected string About => $"{OperationType}{(LoadUnloadType == OnlineOperationLoadUnloadType.None ? "" : $" ({LoadUnloadType})")} {(Device?.IndividualAddress is { } a ? KnxAddress.Individual((ushort)a) : "")} {Device?.Name}".TrimEnd();
        public override string ToString() => About;
    }

    public sealed partial class OnlineOperationProgModeEventArgs
    {
        public override string ToString() => $"{About}: waiting for the programming button";
    }

    public sealed partial class OnlineOperationProgressChangedEventArgs
    {
        public override string ToString() => $"{About}: {ProgressInPercent} %";
    }

    public sealed partial class OnlineOperationStateChangedEventArgs
    {
        public override string ToString() => $"{About}: {State}{(string.IsNullOrEmpty(ErrorMessage) ? "" : $", {ErrorMessage}")}";
    }
}

namespace Knx.Ets.Sdk.Network
{
    /// <summary>How the work of an app is done: apart from its thread, which may be that of the windows, and with the exceptions it knows.</summary>
    internal static class Online
    {
        public static async Task<T> Do<T>(Func<Task<T>> work)
        {
            try { return await Task.Run(work).ConfigureAwait(false); }
            catch (BusException e) { throw new OnlineManagementException(e); }
        }

        public static Task Do(Func<Task> work) => Do(async () => { await work(); return true; });
        public static T Wait<T>(Func<Task<T>> work) => Do(work).GetAwaiter().GetResult();
        public static void Wait(Func<Task> work) => Do(work).GetAwaiter().GetResult();
    }

    public partial class OnlineManagementException
    {
        internal OnlineManagementException(BusException why) => (Text, IsBusAccessException) = (why.Message, why.IsNoBus);
        internal OnlineManagementException(string why) => Text = why;
        public bool IsBusAccessException { get; }
    }

    public sealed partial class BusConnectionInfo
    {
        private const ulong None = 0;
        internal BusConnectionInfo(BusInfo of) => (ConnectionType, IndividualAddress, MediumTypeNumber) = (of.Way?.Kind switch
        {
            BusKind.Usb => "Usb",
            BusKind.Routing => "IpRouting",
            _ => "IpTunneling",
        }, of.Address, MediumOf(of));
        internal static uint MediumOf(BusInfo of) => of.Way?.Kind == BusKind.Routing ? 5u : 0;

        public string ConnectionType { get; } = "";
        public ushort IndividualAddress { get; }
        public uint MediumTypeNumber { get; }
        public ulong DomainAddress => None;
        public ulong SerialNumber => None;
        public override string ToString() => $"{ConnectionType} {KnxAddress.Individual(IndividualAddress)}";
    }

    // ------------------------------------------------------------ group addresses

    public partial class GroupMessageEventArgs
    {
        internal GroupMessageEventArgs(Telegram t)
        {
            (GroupAddress, SourceAddress, HopCount, Less7Bits, Value) = (t.Destination, t.Source, t.Hops, t.IsShortValue && t.Service != SixSeven.Bus.Service.GroupValueRead, t.Value!);
            Priority = t.Priority switch { SixSeven.Bus.Priority.Low => Priority.Low, SixSeven.Bus.Priority.Normal => Priority.High, _ => Priority.Alert };
            Service = t.Service switch { SixSeven.Bus.Service.GroupValueRead => GroupMessageService.ValueRead, SixSeven.Bus.Service.GroupValueWrite => GroupMessageService.ValueWrite, _ => GroupMessageService.ValueResponse };
        }

        public ushort GroupAddress { get; }
        public ushort SourceAddress { get; }
        public byte HopCount { get; }
        public bool Less7Bits { get; }
        public Priority Priority { get; }
        public GroupMessageService Service { get; }
        public byte[] Value { get; } = null!;
    }

    public partial class KnxCommunicationSync
    {
        private readonly IBusStation _bus = null!;
        private bool _isOver;

        internal KnxCommunicationSync(IBusStation bus)
        {
            _bus = bus;
            // The station goes on when the connection is another one.
            _bus.Heard += Listen;
        }

        private void Listen(Heard h)
        {
            if (h.Telegram is { IsOwn: false, IsGroupValue: true } t && !_isOver) Hear(t);
        }

        private protected virtual void Hear(Telegram t) => GroupMessageReceived?.Invoke(this, new GroupMessageEventArgs(t));

        public virtual void Dispose()
        {
            if (_isOver) return;
            _isOver = true;
            _bus.Heard -= Listen;
        }
        public virtual ValueTask DisposeAsync() { Dispose(); return default; }

        private BusLink Link
        {
            get
            {
                ObjectDisposedException.ThrowIf(_isOver, this);
                return _bus.Link ?? throw new BusException("No connection to the bus.") { IsNoBus = true };
            }
        }

        private static ushort Checked(ushort groupAddress) => groupAddress == 0 ? throw new ArgumentOutOfRangeException(nameof(groupAddress), "0/0/0 is not a valid group address.") : groupAddress;

        private protected async Task<bool> Send(Service service, ushort groupAddress, bool less7Bits = false, byte[]? data = null)
        {
            Checked(groupAddress);
            if (less7Bits && data is not [< 64]) throw new ArgumentException("A value of less than 7 bits must be one byte between 0 and 63.", nameof(data));
            if (service != Service.GroupValueRead && data is not { Length: > 0 }) throw new ArgumentException("A value is required.", nameof(data));
            return await Online.Do(() => Link.Send(Telegram.ToGroup(service, groupAddress, data, less7Bits)));
        }

        public Task<byte[]> ReadGroupValueAsync(ushort groupAddress)
        {
            Checked(groupAddress);
            return Online.Do(async () => (await Link.ReadGroup(groupAddress))?.Value!);
        }
        public Task<bool> RequestGroupValueAsync(ushort groupAddress) => Send(Service.GroupValueRead, groupAddress);
        public Task<bool> WriteGroupValueAsync(ushort groupAddress, bool less7Bits, byte[] data) => Send(Service.GroupValueWrite, groupAddress, less7Bits, data);
        public Task<bool> RespondGroupValueAsync(ushort groupAddress, bool less7Bits, byte[] data) => Send(Service.GroupValueResponse, groupAddress, less7Bits, data);

        public object GroupCommunicationReadSync(object groupAddress, int routingCounter) => ReadGroupValueAsync(AddressOf(groupAddress)).GetAwaiter().GetResult() ?? [];
        public void GroupCommunicationWrite(object groupAddress, int routingCounter, bool less7Bits, object data) => SendNow(Service.GroupValueWrite, groupAddress, less7Bits, data);

        private protected virtual void SendNow(Service service, object groupAddress, bool less7Bits = false, object? data = null) =>
            Send(service, AddressOf(groupAddress), less7Bits, service == Service.GroupValueRead ? null : BytesOf(data)).GetAwaiter().GetResult();

        /// <summary>A number, or a text in one of the styles.</summary>
        internal static ushort AddressOf(object address) => address switch
        {
            null => throw new ArgumentNullException(nameof(address)),
            string text => KnxAddress.TryGroup(text, out var a) ? a : throw new ArgumentException($"“{text}” is not a valid group address.", nameof(address)),
            IConvertible number => number.ToUInt16(CultureInfo.InvariantCulture),
            _ => throw new ArgumentException($"“{address}” is not a valid group address.", nameof(address)),
        };

        /// <summary>A number, an array of them, or a text with them: "12", "0x0C", "0 127 255".</summary>
        internal static byte[] BytesOf(object? data)
        {
            static byte One(object? n) => n is string s ? s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? byte.Parse(s.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) : byte.Parse(s, CultureInfo.InvariantCulture) : Convert.ToByte(n, CultureInfo.InvariantCulture);
            return data switch
            {
                null => throw new ArgumentNullException(nameof(data)),
                byte[] bytes => bytes,
                string text => [.. text.Split([' ', ',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(One)],
                IEnumerable many => [.. many.Cast<object>().Select(One)],
                _ => [One(data)],
            };
        }

        public override string ToString() => _isOver ? "Group communication, closed" : $"Group communication, {new BusConnectionInfo(_bus.Info)}";
    }

    public partial class KnxCommunicationAsync
    {
        internal KnxCommunicationAsync(IBusStation bus) : base(bus) { }

        private protected override void Hear(Telegram t)
        {
            base.Hear(t);
            var to = t.Service switch { Service.GroupValueRead => GroupDataIndicationReadEvent, Service.GroupValueWrite => GroupDataIndicationWriteEvent, _ => GroupDataIndicationResponseEvent };
            to?.Invoke(t.Destination, t.Hops, false, t.Value!);
        }

        private protected override void SendNow(Service service, object groupAddress, bool less7Bits = false, object? data = null)
        {
            var address = AddressOf(groupAddress);
            var bytes = service == Service.GroupValueRead ? null : BytesOf(data);
            var isDone = Send(service, address, less7Bits, bytes).GetAwaiter().GetResult();
            var to = service switch { Service.GroupValueRead => GroupDataConfirmationReadEvent, Service.GroupValueWrite => GroupDataConfirmationWriteEvent, _ => GroupDataConfirmationResponseEvent };
            to?.Invoke(address, 6, !isDone, bytes!);
        }

        public void GroupCommunicationRead(object groupAddress, int routingCounter) => SendNow(Service.GroupValueRead, groupAddress);
        public void GroupCommunicationSendReadResponse(object groupAddress, int routingCounter, bool less7Bits, object data) => SendNow(Service.GroupValueResponse, groupAddress, less7Bits, data);
        public override void Dispose() => base.Dispose();
        public override ValueTask DisposeAsync() => base.DisposeAsync();
    }

    // ------------------------------------------------------------ the whole bus

    public sealed partial class LocalGatewayConfiguration
    {
        internal LocalGatewayConfiguration(Model model, BusInfo of)
        {
            ApduLength = of.MaxApdu;
            IndividualAddress = of.Address;
            MediumType = model.Root.KnxMasterData.MediumTypes.Of<MediumType>().FirstOrDefault(m => m.Number == BusConnectionInfo.MediumOf(of))!;
            DomainAddressAsByteArray = of.DomainAddress is { Length: > 0 } d ? [.. d] : [];
            DomainAddress = DomainAddressAsByteArray.Length == 2 ? (DomainAddressAsByteArray[0] << 8 | DomainAddressAsByteArray[1]) : -1;
        }

        public int ApduLength { get; }
        public ushort IndividualAddress { get; }
        public MediumType MediumType { get; } = null!;
        // An interface does not tell it in the connections that there are.
        public MaskVersion MaskVersion => null!;
        public int DomainAddress { get; } = -1;
        public byte[] DomainAddressAsByteArray { get; } = [];
        public int RepeaterFlag => -1;
        public bool IsRFMulti => false;
    }

    public partial class NetworkParameterEventArguments
    {
        internal NetworkParameterEventArguments(Telegram t)
        {
            var d = t.Data;
            IsSystem = t.Service == Service.SystemNetworkParameterResponse;
            (SourceAddress, TargetAddress, ObjectType) = (t.Source, t.Destination, (ushort)(d[0] << 8 | d[1]));
            PropertyId = IsSystem ? (ushort)(d[2] << 4 | d[3] >> 4) : d[2];
            var rest = d[(IsSystem ? 4 : 3)..];
            // Where one ends and the other begins is said for each property alone; nearly always the first is one byte.
            (TestInfo, TestResult) = (rest[..Math.Min(1, rest.Length)].ToArray(), rest[Math.Min(1, rest.Length)..].ToArray());
        }

        internal static bool Is(Telegram t) => !t.IsOwn && (t.Service == Service.NetworkParameterResponse && t.Data.Length >= 3 || t.Service == Service.SystemNetworkParameterResponse && t.Data.Length >= 4);

        public bool IsSystem { get; }
        public ushort ObjectType { get; }
        public ushort PropertyId { get; }
        public ushort SourceAddress { get; }
        public ushort TargetAddress { get; }
        public byte[] TestInfo { get; } = [];
        public byte[] TestResult { get; } = [];
    }

    public sealed partial class NetworkManagement
    {
        private readonly Model _model = null!;
        private readonly IBusStation _bus = null!;
        private bool _isOver;

        internal NetworkManagement(Model model, IBusStation bus)
        {
            (_model, _bus) = (model, bus);
            _bus.Heard += Hear;
        }

        private void Hear(Heard h) { if (!_isOver && NetworkParameterEventArguments.Is(h.Telegram)) NetworkParameterReceived?.Invoke(new(h.Telegram)); }

        public void Dispose()
        {
            if (_isOver) return;
            _isOver = true;
            _bus.Heard -= Hear;
        }
        public ValueTask DisposeAsync() { Dispose(); return default; }

        private BusLink Link
        {
            get
            {
                ObjectDisposedException.ThrowIf(_isOver, this);
                return _bus.Link ?? throw new BusException("No connection to the bus.") { IsNoBus = true };
            }
        }

        public BusConnectionInfo BusConnectionInfo => new(_bus.Info);
        public LocalGatewayConfiguration LocalGatewayConfiguration => new(_model, _bus.Info);
        public KnxRFMode? RFMode { get; set; }

        public Task<bool> PingAsync(ushort individualAddress) => PingAsync(individualAddress, default);
        public Task<bool> PingAsync(ushort individualAddress, CancellationToken cancellationToken) => Online.Do(async () => await Link.Ping(individualAddress, cancellationToken) != null);
        public uint? Ping(ushort individualAddress) => PingAsync(individualAddress).GetAwaiter().GetResult() ? individualAddress : null;

        private sealed class Told(Action<int> to) : IProgress<int> { public void Report(int value) => to(value); }

        private static ushort[] Range(ushort from, ushort to) => from <= to ? [.. Enumerable.Range(from, to - from + 1).Select(a => (ushort)a)] : throw new ArgumentException("The end address is lower than the start address.", nameof(to));

        public Task<ushort[]> IndividualAddressScanRangeAsync(ushort startAddress, ushort endAddress, IProgress<int> progress, CancellationToken cancel)
        {
            var all = Range(startAddress, endAddress);
            return Online.Do(async () =>
            {
                var found = await Link.Scan(all, null, progress == null ? null : new Told(n => progress.Report(n * 100 / all.Length)), cancel);
                return found.Select(d => d.Address).ToArray();
            });
        }
        public Task<ushort[]> IndividualAddressScanRangeFastAsync(ushort startAddress, ushort endAddress, MediumType mediumType, ulong domainAddress, IProgress<int> progress, CancellationToken cancel) =>
            IndividualAddressScanRangeAsync(startAddress, endAddress, progress!, cancel);

        public IEnumerable<uint> IndividualAddressScan(string addressFilter, Func<bool> cancelCallback) => IndividualAddressScan(addressFilter, cancelCallback == null ? null! : new Func<uint, bool>(_ => cancelCallback()));
        public IEnumerable<uint> IndividualAddressScan(string addressFilter, Func<bool> cancelCallback, Line line) => IndividualAddressScan(addressFilter, cancelCallback);
        public IEnumerable<uint> IndividualAddressScan(string addressFilter, Func<uint, bool> progressAndCancelCallback, Line line = null!)
        {
            ArgumentNullException.ThrowIfNull(addressFilter);
            var all = BusNetwork.Addresses(addressFilter) ?? throw new ArgumentException($"“{addressFilter}” is not a valid address filter, for example 1.1.5, 1.1.* or 1.1.1 - 1.1.20.", nameof(addressFilter));
            var (found, percent) = (new ConcurrentBag<uint>(), 0);
            using var cancel = new CancellationTokenSource();
            var work = Online.Do(() => Link.Scan(all, d => found.Add(d.Address), new Told(n => percent = n * 100 / all.Count), cancel.Token));
            // The app is asked in its own thread.
            while (!work.IsCompleted)
            {
                if (progressAndCancelCallback?.Invoke((uint)percent) == true) cancel.Cancel();
                Task.WhenAny(work, Task.Delay(100)).GetAwaiter().GetResult();
            }
            try { work.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
            return [.. found.Order()];
        }

        private static bool IsRf(MediumType? medium, ulong domainAddress) =>
            medium?.Number == 2 || (medium == null && domainAddress > 0xFFFF);

        private static (ushort Start, ushort End) BoundsOf(Line? line)
        {
            if (line == null) return (0, 0xFFFF);
            var prefix = (ushort)(line.Area.Address << 12 | line.Address << 8);
            return (prefix, (ushort)(prefix | 0xFF));
        }

        public IEnumerable<uint> DomainAddressScan(ulong domainAddress, Func<bool> cancelCallback) =>
            DomainAddressScan(domainAddress, cancelCallback == null ? null! : new Func<uint, bool>(_ => cancelCallback()), null!);
        public IEnumerable<uint> DomainAddressScan(ulong domainAddress, Func<bool> cancelCallback, Line line) =>
            DomainAddressScan(domainAddress, cancelCallback == null ? null! : new Func<uint, bool>(_ => cancelCallback()), line);
        public IEnumerable<uint> DomainAddressScan(ulong domainAddress, Func<uint, bool> progressAndCancelCallback, Line line = null!)
        {
            var (start, end) = BoundsOf(line);
            var isRf = IsRf(line?.MediumType, domainAddress);
            var (found, percent) = (new ConcurrentBag<uint>(), 0);
            using var cancel = new CancellationTokenSource();
            var work = Online.Do(() => Link.DomainAddressScan(domainAddress, isRf, start, end, a => found.Add(a), new Told(p => percent = p), cancel: cancel.Token));
            while (!work.IsCompleted)
            {
                if (progressAndCancelCallback?.Invoke((uint)percent) == true) cancel.Cancel();
                Task.WhenAny(work, Task.Delay(100)).GetAwaiter().GetResult();
            }
            try { work.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
            return [.. found.Order()];
        }

        public async IAsyncEnumerable<ushort> DomainAddressScanAsync(MediumType mediumType, ulong domainAddress, ushort startAddress, ushort endAddress, IProgress<int> progress, [EnumeratorCancellation] CancellationToken cancel)
        {
            var isRf = IsRf(mediumType, domainAddress);
            var found = await Online.Do(() => Link.DomainAddressScan(domainAddress, isRf, startAddress, endAddress, null, progress, cancel: cancel)).ConfigureAwait(false);
            foreach (var a in found) yield return a;
        }

        private Task<IReadOnlyList<(ushort, byte[])>> Ask(bool isSystem, int hops, TimeSpan time, ushort kind, byte id, byte[] test) => Online.Do(() => Link.NetworkParameter(isSystem, hops, time, kind, id, test ?? []));
        private Task Write(bool isSystem, int hops, ushort kind, byte id, byte[] value) => Online.Do(() =>
        {
            byte[] about = isSystem ? [(byte)(kind >> 8), (byte)kind, (byte)(id >> 4), (byte)(id << 4)] : [(byte)(kind >> 8), (byte)kind, id];
            return Link.Send(Telegram.ToAll(isSystem ? Service.SystemNetworkParameterWrite : Service.NetworkParameterWrite, [.. about, .. value ?? []], (byte)Math.Clamp(hops, 0, 7)));
        });

        public async Task<(ushort, byte[])[]> RawNetworkParameterReadAsync(int hopCount, TimeSpan timeout, ushort objectType, byte propertyId, byte[] testInfo) => [.. await Ask(false, hopCount, timeout, objectType, propertyId, testInfo).ConfigureAwait(false)];
        public async Task<(ushort, byte[])[]> RawSystemNetworkParameterReadAsync(int hopCount, TimeSpan timeout, ushort objectType, byte propertyId, byte[] testInfo) => [.. await Ask(true, hopCount, timeout, objectType, propertyId, testInfo).ConfigureAwait(false)];
        public Tuple<ushort, byte[]>[] RawNetworkParameterRead(int hopCount, TimeSpan timeout, ushort objectType, byte propertyId, byte[] testInfo) => [.. Ask(false, hopCount, timeout, objectType, propertyId, testInfo).GetAwaiter().GetResult().Select(a => a.ToTuple())];
        public Tuple<ushort, byte[]>[] RawSystemNetworkParameterRead(int hopCount, TimeSpan timeout, ushort objectType, byte propertyId, byte[] testInfo) => [.. Ask(true, hopCount, timeout, objectType, propertyId, testInfo).GetAwaiter().GetResult().Select(a => a.ToTuple())];
        public Task RawNetworkParameterWriteAsync(int hopCount, ushort objectType, byte propertyId, byte[] value) => Write(false, hopCount, objectType, propertyId, value);
        public Task RawSystemNetworkParameterWriteAsync(int hopCount, ushort objectType, byte propertyId, byte[] value) => Write(true, hopCount, objectType, propertyId, value);
        public void RawNetworkParameterWrite(int hopCount, ushort objectType, byte propertyId, byte[] value) => Write(false, hopCount, objectType, propertyId, value).GetAwaiter().GetResult();
        public void RawSystemNetworkParameterWrite(int hopCount, ushort objectType, byte propertyId, byte[] value) => Write(true, hopCount, objectType, propertyId, value).GetAwaiter().GetResult();
    }

    // ------------------------------------------------------------ what is in a device

    public partial class DeviceDescriptor
    {
        internal DeviceDescriptor(Model model, ushort mask)
        {
            MaskVersionId = $"MV-{mask:X4}";
            MaskVersion = model.Root.KnxMasterData.MaskVersions.Of<MaskVersion>().FirstOrDefault(m => m.Id == MaskVersionId)!;
            BigAssociationTableFormat = (mask & 0x0FFF) is 0x07B0 or 0x0300 || MaskVersion?.ManagementModel == ManagementModels.SystemB;
        }
        public MaskVersion MaskVersion { get; } = null!;
        public string MaskVersionId { get; } = "";
        public bool BigAssociationTableFormat { get; set; }
    }

    public partial class PropertyDescriptor
    {
        public PropertyDescriptor(byte propertyId, PropType propertyType, ushort maxElements, byte access, bool writable) =>
            (PropertyId, PropertyType, MaxElements, Access, Writable) = (propertyId, propertyType, maxElements, access, writable);
        internal PropertyDescriptor(PropertyFacts of) : this(of.Id, (PropType)of.Type, (ushort)of.Most, (byte)(of.ReadLevel << 4 | of.WriteLevel), of.IsWritable) { }
        public byte PropertyId { get; }
        public PropType PropertyType { get; }
        public ushort MaxElements { get; }
        /// <summary>The level that is needed for reading in the upper half, that for writing in the lower.</summary>
        public byte Access { get; }
        public bool Writable { get; }
    }

    public partial struct ResourceLocation : IEquatable<ResourceLocation>
    {
        public ResourceAddressSpace AddressSpace { get; set; }
        public ushort InterfaceObjectRef { get; set; }
        public byte Occurrence { get; set; }
        public ushort PropertyId { get; set; }
        public uint StartAddressOrOffset { get; set; }

        private readonly (ResourceAddressSpace, ushort, byte, ushort, uint) All => (AddressSpace, InterfaceObjectRef, Occurrence, PropertyId, StartAddressOrOffset);
        public bool Equals(ResourceLocation other) => All.Equals(other.All);
        public override bool Equals(object? obj) => obj is ResourceLocation other && Equals(other);
        public override int GetHashCode() => All.GetHashCode();
        public static bool operator ==(ResourceLocation leftSide, ResourceLocation rightSide) => leftSide.Equals(rightSide);
        public static bool operator !=(ResourceLocation leftSide, ResourceLocation rightSide) => !leftSide.Equals(rightSide);
    }

    public partial class ImageSegment
    {
        public ImageSegment(ResourceLocation resourceLocation, byte[] data) : this(resourceLocation, data, null!) { }
        public ImageSegment(ResourceLocation resourceLocation, uint size) : this(resourceLocation, new byte[size], null!) { }
        public ImageSegment(ResourceLocation resourceLocation, byte[] data, byte[] mask) => (ResourceLocation, Data, Mask) = (resourceLocation, data ?? throw new ArgumentNullException(nameof(data)), mask);

        public ResourceLocation ResourceLocation { get; }
        public byte[] Data { get; } = [];
        public byte[] Mask { get; private set; } = null!;
        public uint DataSize => (uint)Data.Length;
        public void FillMask(byte fillByte) => Array.Fill(Mask ??= new byte[Data.Length], fillByte);
        public void WriteAsInfoLog(Logger logger)
        {
            if (!logger.IsInfoEnabled) return;
            logger.Info(ToString());
            for (var at = 0; at < Data.Length; at += 16) logger.Info($"{ResourceLocation.StartAddressOrOffset + at:X6}  {string.Join(' ', Data.Skip(at).Take(16).Select(b => $"{b:X2}"))}");
        }
        public override string ToString()
        {
            var l = ResourceLocation;
            return $"{l.AddressSpace} {(l.PropertyId != 0 ? $"object {l.InterfaceObjectRef}/{l.Occurrence} property {l.PropertyId} " : "")}{l.StartAddressOrOffset:X4}, {Data.Length} bytes";
        }
    }

    public partial class ImageSegments
    {
        private readonly List<ImageSegment> _all = [];
        public ImageSegments() { }
        public ImageSegments(IEnumerable<ImageSegment> imageSegments) => AddRange(imageSegments);
        public int Count => _all.Count;
        public ImageSegment this[int index] => _all[index];
        public void Add(ImageSegment imageSegment) => _all.Add(imageSegment ?? throw new ArgumentNullException(nameof(imageSegment)));
        public void AddRange(IEnumerable<ImageSegment> imageSegments) => _all.AddRange(imageSegments);
        public IEnumerator<ImageSegment> GetEnumerator() => _all.GetEnumerator();
    }

    public sealed partial class DeviceManagement
    {
        private readonly Model _model = null!;
        private readonly IBusStation _bus = null!;
        private readonly BusDevice _device = null!;
        private readonly uint _key;
        private bool _hasTriedKey, _isOver;

        internal DeviceManagement(Model model, IBusStation bus, ushort address, uint key, bool isConnectionless, byte[]? toolKey = null) =>
            (_model, _bus, _key, _device) = (model, bus, key, new(bus.Link!, address, isConnectionless, toolKey: toolKey));

        /// <summary>Does something with the device, when there still is one.</summary>
        private Task<T> Do<T>(Func<Task<T>> work)
        {
            ObjectDisposedException.ThrowIf(_isOver, this);
            return Online.Do(async () => { await Prepare(); return await work(); });
        }
        private Task Do(Func<Task> work) => Do(async () => { await work(); return true; });
        private T Wait<T>(Func<Task<T>> work) => Do(work).GetAwaiter().GetResult();
        private void Wait(Func<Task> work) => Do(work).GetAwaiter().GetResult();

        // The key of the project opens what it has closed. Without one everything is open, or nothing can be done about it.
        private async Task Prepare() { if (_key != uint.MaxValue && _device.Key == null && !_hasTriedKey) await TryKey(_key); }

        private async Task TryKey(uint key)
        {
            _hasTriedKey = true;
            // The oldest have no keys, and do not answer.
            try { await _device.Authorize(key); } catch (BusException e) when (!e.IsNoBus) { }
        }

        // ---- the connection

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(_isOver, this);
            return Online.Do(async () => { await _device.Open(cancellationToken); await Prepare(); });
        }
        public Task ConnectAsync() => ConnectAsync(default);
        public void Connect() => ConnectAsync().GetAwaiter().GetResult();
        public Task DisconnectAsync() => Online.Do(_device.Close);
        public void Disconnect() => DisconnectAsync().GetAwaiter().GetResult();
        public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
        public async ValueTask DisposeAsync()
        {
            if (_isOver) return;
            _isOver = true;
            await Online.Do(async () => await _device.DisposeAsync()).ConfigureAwait(false);
        }

        public bool IsConnected => !_isOver && _device.IsOpen;
        public bool IsDirectConnection => false;
        public BusConnectionInfo BusConnectionInfo => new(_bus.Info);
        public ReadOnlyMemory<byte>? LastReceivedMessage => _device.Last is { } last ? last.ToFrame(Telegram.Indication) : null;
        public int MaxApduLength => _device.Link.MaxApdu;
        public int MaxUsedApduLength
        {
            get => _device.IsOpen || _device.IsConnectionless ? Wait(() => _device.MaxApdu()) : _device.MostApdu ?? MaxApduLength;
            set => _device.MostApdu = value >= 15 && value <= MaxApduLength ? value : throw new ArgumentOutOfRangeException(nameof(value), $"The value must be between 15 and {MaxApduLength}.");
        }
        public override string ToString() => $"{KnxAddress.Individual(_device.Address)}{(_device.IsConnectionless ? " (connectionless)" : "")}";

        // ---- keys

        public byte AccessLevel
        {
            get
            {
                // What is open to everyone is told by the key that stands for none.
                if (_device.IsOpen && _device.Key == null && !_hasTriedKey) Wait(() => TryKey(uint.MaxValue));
                return (byte)_device.Level;
            }
        }
        public Task TryChangeAuthorizationAsync(uint newBcuKey, byte maxAccessLevel) => Do(async () => { if (_device.Key == null || _device.Level > maxAccessLevel) await _device.Authorize(newBcuKey); });
        public void TryChangeAuthorization(uint newBcuKey, byte maxAccessLevel) => TryChangeAuthorizationAsync(newBcuKey, maxAccessLevel).GetAwaiter().GetResult();
        public async Task<bool> UseToolKeyAsync(byte[]? toolKey)
        {
            if (toolKey == null) { _device.ToolKey = null; return true; }
            if (toolKey.Length != 16) return false;
            _device.ToolKey = toolKey;
            try { await _device.Sync(); return true; }
            catch (BusException) { return false; }
        }

        // ---- what it is

        public Task<DeviceDescriptor> GetDeviceDescriptorAsync() => Do(async () => new DeviceDescriptor(_model, await _device.Descriptor()));
        public DeviceDescriptor GetDeviceDescriptor() => GetDeviceDescriptorAsync().GetAwaiter().GetResult();
        public Task<byte> LocateObjectAsync(ushort objectType, byte occurrence, IProgress<int> progress, CancellationToken cancel) => Do(() => Locate(objectType, occurrence, cancel));
        public byte LocateObject(ushort objectType, byte occurrence) => Wait(() => Locate(objectType, occurrence, default));

        // Here the first is 0, on the bus it is 1.
        private async Task<byte> Locate(ushort type, int occurrence, CancellationToken cancel) =>
            await _device.Locate(type, occurrence + 1, cancel) ?? throw new OnlineManagementException($"{KnxAddress.Individual(_device.Address)} has no interface object {type}/{occurrence}.");

        // Apps ask by the number, which begins with 0, until there is nothing: that is null and no error.
        // By the id it is what the device has said, which has no elements then.
        private async Task<PropertyDescriptor> Describe(byte index, byte id, byte number) =>
            await _device.Describe(index, id, number) is { } d && (id != 0 || d.Most > 0) ? new(d) : null!;
        public Task<PropertyDescriptor> ReadPropertyDescriptorByIdAsync(byte objectIndex, byte propertyId) => Do(() => Describe(objectIndex, propertyId, 0));
        public Task<PropertyDescriptor> ReadPropertyDescriptorByIndexAsync(byte objectIndex, byte propertyIndex) => Do(() => Describe(objectIndex, 0, propertyIndex));
        public PropertyDescriptor ReadPropertyDescriptorById(byte objectIndex, byte propertyId) => Wait(() => Describe(objectIndex, propertyId, 0));
        public PropertyDescriptor ReadPropertyDescriptorByIndex(byte objectIndex, byte propertyIndex) => Wait(() => Describe(objectIndex, 0, propertyIndex));

        // ---- reading

        private static ArgumentOutOfRangeException NotThere(ResourceAddressSpace space) => new(nameof(space), $"Address space {space} is not supported by this method.");

        private async Task<byte[]> Memory(ResourceAddressSpace space, uint at, int size, IProgress<int>? progress, CancellationToken cancel) => space switch
        {
            ResourceAddressSpace.StandardMemory => await _device.Memory(at, size, progress, cancel),
            ResourceAddressSpace.UserMemory => await _device.UserMemory(at, size, progress, cancel),
            ResourceAddressSpace.LCSlaveMemory => await _device.RouterMemory(false, (ushort)at, size, progress, cancel),
            ResourceAddressSpace.LCFilterMemory => await _device.RouterMemory(true, (ushort)at, size, progress, cancel),
            _ => throw NotThere(space),
        };
        public Task<byte[]> ReadMemoryAsync(ResourceAddressSpace addressSpace, uint startAddress, uint size, IProgress<int> progress, CancellationToken cancel) => Do(() => Memory(addressSpace, startAddress, (int)size, progress, cancel));
        public byte[] ReadMemory(ResourceAddressSpace addressSpace, uint startAddress, uint size) => Wait(() => Memory(addressSpace, startAddress, (int)size, null, default));

        public Task<byte[]> ReadPropertyAsync(byte objectIndex, byte propertyId, PropType propertyType, ushort startElement, ushort count, IProgress<int> progress, CancellationToken cancel) => Do(() => _device.Property(objectIndex, propertyId, startElement, count, progress, cancel));
        public Task<byte[]> ReadPropertyAsync(ushort objectType, byte occurrence, ushort propertyId, PropType propertyType, ushort startElement, ushort count, IProgress<int> progress, CancellationToken cancel) => Do(() => _device.PropertyOf(objectType, occurrence + 1, propertyId, startElement, count, progress, cancel));
        public byte[] ReadProperty(byte objectIndex, byte propertyId, PropType propertyType, ushort startElement, ushort count, uint size) => Wait(() => _device.Property(objectIndex, propertyId, startElement, count));

        /// <summary>Where a resource is: in memory, or in a property of an object.</summary>
        private async Task<(ResourceAddressSpace Space, uint At, byte Index)> Find(ResourceLocation l, CancellationToken cancel)
        {
            async Task<uint> Table(byte index) => (await _device.Property(index, 7, cancel: cancel)).Aggregate(0u, (n, b) => n << 8 | b);
            return l.AddressSpace switch
            {
                ResourceAddressSpace.SystemProperty or ResourceAddressSpace.AppProperty => (ResourceAddressSpace.Property, l.StartAddressOrOffset, (byte)l.InterfaceObjectRef),
                ResourceAddressSpace.Property => (ResourceAddressSpace.Property, l.StartAddressOrOffset, await Locate(l.InterfaceObjectRef, l.Occurrence, cancel)),
                ResourceAddressSpace.RelativeMemory => (ResourceAddressSpace.StandardMemory, await Table((byte)l.InterfaceObjectRef) + l.StartAddressOrOffset, 0),
                ResourceAddressSpace.RelativeMemoryByObjectType => (ResourceAddressSpace.StandardMemory, await Table(await Locate(l.InterfaceObjectRef, l.Occurrence, cancel)) + l.StartAddressOrOffset, 0),
                var other => (other, l.StartAddressOrOffset, 0),
            };
        }

        private async Task<byte[]> Resource(ResourceLocation l, int count, IProgress<int>? progress, CancellationToken cancel)
        {
            var (space, at, index) = await Find(l, cancel);
            switch (space)
            {
                case ResourceAddressSpace.Constant: return [(byte)at];
                case ResourceAddressSpace.ADC: var sum = await _device.Adc((int)at, 1, cancel); return [(byte)(sum >> 8), (byte)sum];
                case ResourceAddressSpace.Property: return await Elements(index, (byte)l.PropertyId, (int)at + 1, count, progress, cancel);
                default: return await Memory(space, at, count, progress, cancel);
            }
        }
        public Task<byte[]> ReadResourceAsync(ResourceLocation resourceLocation, uint count, IProgress<int> progress, CancellationToken cancel) => Do(() => Resource(resourceLocation, (int)count, progress, cancel));
        public byte[] ReadResource(ResourceLocation resourceLocation, uint count) => Wait(() => Resource(resourceLocation, (int)count, null, default));

        /// <summary>As many elements of a property as there are bytes wanted.</summary>
        private async Task<byte[]> Elements(byte index, byte id, int start, int bytes, IProgress<int>? progress, CancellationToken cancel)
        {
            var first = await _device.Property(index, id, start, 1, null, cancel);
            return first.Length == 0 || first.Length >= bytes ? first : await _device.Property(index, id, start, (bytes + first.Length - 1) / first.Length, progress, cancel);
        }

        private static (byte, byte[]) Told((byte? Code, byte[] Data) answer, string what) => answer.Code is { } code ? (code, answer.Data) : throw new OnlineManagementException($"The device has no function property {what}.");
        public Task<(byte RetCode, byte[] Data)> ReadFunctionPropertyAsync(byte objectIndex, byte propertyId, byte[] data) => Do(async () => Told(await _device.FunctionState(objectIndex, propertyId, data ?? []), $"{objectIndex}.{propertyId}"));
        public Task<(byte RetCode, byte[] Data)> ReadFunctionPropertyExtAsync(ushort objectType, byte occurrence, ushort propertyId, byte[] data) => Do(async () => Told(await _device.FunctionState(objectType, occurrence + 1, propertyId, data ?? []), $"{objectType}/{occurrence}.{propertyId}"));
        public byte ReadFunctionProperty(byte objectIndex, byte propertyId, byte[] data, ref byte[] returnedBytes)
        {
            (var code, returnedBytes) = ReadFunctionPropertyAsync(objectIndex, propertyId, data).GetAwaiter().GetResult();
            return code;
        }

        // ---- comparing

        private static bool IsSame(byte[] has, byte[] wanted, byte[]? mask) => has.Length >= wanted.Length && !wanted.Where((b, i) => ((b ^ has[i]) & (mask == null ? 0xFF : mask[i])) != 0).Any();
        private static void Same(bool isSame, string what) { if (!isSame) throw new OnlineManagementException($"Comparison failed: the data at {what} differs."); }

        public Task<bool> CompareMemoryAsync(ResourceAddressSpace addressSpace, uint startAddress, byte[] data, byte[] mask, IProgress<int> progress, CancellationToken cancel) => Do(async () => IsSame(await Memory(addressSpace, startAddress, data.Length, progress, cancel), data, mask));
        public Task<bool> ComparePropertyAsync(byte objectIndex, byte propertyId, PropType propertyType, ushort startElement, byte[] data, byte[] mask, IProgress<int> progress, CancellationToken cancel) => Do(async () => IsSame(await Elements(objectIndex, propertyId, startElement, data.Length, progress, cancel), data, mask));
        public Task<bool> ComparePropertyAsync(ushort objectType, byte occurrence, ushort propertyId, PropType propertyType, ushort startElement, ushort count, byte[] data, byte[] mask, IProgress<int> progress, CancellationToken cancel) => Do(async () => IsSame(await _device.PropertyOf(objectType, occurrence + 1, propertyId, startElement, count, progress, cancel), data, mask));
        public void CompareMemory(ResourceAddressSpace addressSpace, uint startAddress, byte[] data, byte[] mask) => Same(CompareMemoryAsync(addressSpace, startAddress, data, mask, null!, default).GetAwaiter().GetResult(), $"{startAddress:X4}");
        public void CompareProperty(byte objectIndex, byte propertyId, PropType propertyType, ushort startElement, ushort count, byte[] data, byte[] mask) => Same(Wait(async () => IsSame(await _device.Property(objectIndex, propertyId, startElement, count), data, mask)), $"{objectIndex}.{propertyId}");

        // ---- what changes something

        private static bool IsChecked(WriteOptions options) => options is WriteOptions.AutoVerify or WriteOptions.Verify;
        private static byte[] Mixed(byte[] has, byte[] data, byte[] mask) => [.. data.Select((b, i) => (byte)(has[i] & ~mask[i] | b & mask[i]))];

        private async Task Write(ResourceAddressSpace space, uint at, byte[] data, byte[]? mask, WriteOptions options, IProgress<int>? progress, CancellationToken cancel)
        {
            if (mask != null) data = Mixed(await Memory(space, at, data.Length, null, cancel), data, mask);
            switch (space)
            {
                case ResourceAddressSpace.StandardMemory: await _device.WriteMemory(at, data, IsChecked(options), progress, cancel); break;
                case ResourceAddressSpace.UserMemory: await _device.WriteUserMemory(at, data, IsChecked(options), progress, cancel); break;
                case ResourceAddressSpace.LCSlaveMemory: await _device.WriteRouterMemory(false, (ushort)at, data, IsChecked(options), progress, cancel); break;
                case ResourceAddressSpace.LCFilterMemory: await _device.WriteRouterMemory(true, (ushort)at, data, IsChecked(options), progress, cancel); break;
                default: throw NotThere(space);
            }
        }
        public Task WriteMemoryAsync(ResourceAddressSpace addressSpace, uint startAddress, byte[] data, byte[] mask, WriteOptions writeOptions, IProgress<int> progress, CancellationToken cancel) => Do(() => Write(addressSpace, startAddress, data, mask, writeOptions, progress, cancel));
        public void WriteMemory(ResourceAddressSpace addressSpace, uint startAddress, byte[] data, byte[] mask, WriteOptions writeOptions) => Wait(() => Write(addressSpace, startAddress, data, mask, writeOptions, null, default));

        private async Task Write(byte index, byte id, int start, int count, byte[] data, byte[]? mask, WriteOptions options, IProgress<int>? progress, CancellationToken cancel)
        {
            if (count < 1 || data.Length % count != 0) throw new ArgumentException($"{data.Length} bytes cannot be divided into {count} elements.", nameof(data));
            if (mask != null) data = Mixed(await _device.Property(index, id, start, count, null, cancel), data, mask);
            var size = data.Length / count;
            var most = Math.Clamp((await _device.MaxApdu(cancel) - 5) / Math.Max(1, size), 1, 15);
            for (var at = 0; at < count; at += most)
            {
                var part = data.AsMemory(at * size, Math.Min(most, count - at) * size).ToArray();
                // The answer is what the device has then.
                var has = await _device.WriteProperty(index, id, start + at, part.Length / Math.Max(1, size), part, cancel);
                if (IsChecked(options)) Same(IsSame(has, part, null), $"{index}.{id}");
                progress?.Report(Math.Min(100, (at + most) * 100 / count));
            }
        }
        public Task WritePropertyAsync(byte objectIndex, byte propertyId, PropType propertyType, ushort startElement, ushort count, byte[] data, byte[] mask, WriteOptions writeOptions, IProgress<int> progress, CancellationToken cancel) => Do(() => Write(objectIndex, propertyId, startElement, count, data, mask, writeOptions, progress, cancel));
        public void WriteProperty(byte objectIndex, byte propertyId, PropType propertyType, ushort startElement, ushort count, byte[] data, byte[] mask, WriteOptions writeOptions) => Wait(() => Write(objectIndex, propertyId, startElement, count, data, mask, writeOptions, null, default));
        public Task WritePropertyAsync(ushort objectType, byte occurrence, ushort propertyId, PropType propertyType, ushort startElement, ushort count, byte[] data, byte[] mask, WriteOptions writeOptions, IProgress<int> progress, CancellationToken cancel) => Do(async () =>
        {
            if (mask != null) data = Mixed(await _device.PropertyOf(objectType, occurrence + 1, propertyId, startElement, count, null, cancel), data, mask);
            await _device.WritePropertyOf(objectType, occurrence + 1, propertyId, startElement, count, data, cancel);
            if (IsChecked(writeOptions)) Same(IsSame(await _device.PropertyOf(objectType, occurrence + 1, propertyId, startElement, count, null, cancel), data, null), $"{objectType}/{occurrence}.{propertyId}");
            progress?.Report(100);
        });

        private async Task Write(ResourceLocation l, byte[] data, byte[]? mask, WriteOptions options, IProgress<int>? progress, CancellationToken cancel)
        {
            var (space, at, index) = await Find(l, cancel);
            if (space != ResourceAddressSpace.Property) { await Write(space, at, data, mask, options, progress, cancel); return; }
            var size = Math.Max(1, (await _device.Property(index, (byte)l.PropertyId, (int)at + 1, 1, null, cancel)).Length);
            await Write(index, (byte)l.PropertyId, (int)at + 1, Math.Max(1, data.Length / size), data, mask, options, progress, cancel);
        }
        public Task WriteResourceAsync(ResourceLocation resourceLocation, byte[] data, byte[] mask, WriteOptions writeOptions, IProgress<int> progress, CancellationToken cancel) => Do(() => Write(resourceLocation, data, mask, writeOptions, progress, cancel));
        public void WriteResource(ResourceLocation resourceLocation, byte[] data, byte[] mask, WriteOptions writeOptions) => Wait(() => Write(resourceLocation, data, mask, writeOptions, null, default));

        public Task<byte> WriteControlPropertyAsync(byte objectIndex, byte propertyId, byte[] data) => Do(async () => (await _device.WriteProperty(objectIndex, propertyId, 1, 1, data)) is [var state, ..] ? state : (byte)0);
        public byte WriteControlProperty(byte objectIndex, byte propertyId, byte[] data) => WriteControlPropertyAsync(objectIndex, propertyId, data).GetAwaiter().GetResult();
        public Task<(byte RetCode, byte[] Data)> InvokeFunctionPropertyAsync(byte objectIndex, byte propertyId, byte[] data) => Do(async () => Told(await _device.Function(objectIndex, propertyId, data ?? []), $"{objectIndex}.{propertyId}"));
        public Task<(byte RetCode, byte[] Data)> InvokeFunctionPropertyExtAsync(ushort objectType, byte occurrence, ushort propertyId, byte[] data) => Do(async () => Told(await _device.Function(objectType, occurrence + 1, propertyId, data ?? []), $"{objectType}/{occurrence}.{propertyId}"));
        public byte InvokeFunctionProperty(byte objectIndex, byte propertyId, byte[] data, ref byte[] returnedBytes)
        {
            (var code, returnedBytes) = InvokeFunctionPropertyAsync(objectIndex, propertyId, data).GetAwaiter().GetResult();
            return code;
        }

        public Task RestartAsync() => Do(() => _device.Restart());
        public void Restart() => Wait(() => _device.Restart());
        public Task<TimeSpan> MasterResetAsync(byte eraseCode, byte channelNumber) => Do(() => _device.Reset(eraseCode, channelNumber));
    }
}
