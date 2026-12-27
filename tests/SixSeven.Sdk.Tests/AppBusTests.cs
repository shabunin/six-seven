using System.Collections.Concurrent;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.PlugIn;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using BusTelegram = SixSeven.Bus.Telegram;

namespace SixSeven.Sdk.Tests;

/// <summary>The bus as apps have it.</summary>
public sealed class AppBusTests : IDisposable
{
    private sealed class Program(IBusStation bus) : IHost
    {
        public IBusStation? Bus => bus;
        public bool Navigate(DomObject to) => false;
        public List<string> Done { get; } = [];
        public void Operate(Device device, OnlineOperationType type, bool isWithGroups, DeviceTask? task, ushort? from, Action<OnlineOperationState, string?> state, Action<uint> percent)
        {
            if (task != null) Done.Add($"{type} {task} {from}".TrimEnd());
            state(OnlineOperationState.Running, null);
            percent(50);
            state(OnlineOperationState.Failed, "no luck");
        }
        public void CancelOperations() => Done.Add("cancel");
        public void ShowTelegrams(string path, bool isReused, bool isReplaced) => Done.Add(path);
        public IEnumerable<Model> Others => [];
        public IReadOnlyList<CatalogEntry> Library => [];
        public Model Products(string file) => throw new NotSupportedException();
        public bool AddProducts(IReadOnlyList<string> files) => false;
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private readonly VirtualBus _bus = new();
    private readonly VirtualDevice _device = new(0x1101) { Key = 0x12345678 };
    private readonly VirtualInterface _interface;
    private readonly BusStation _station = new();
    private readonly Model _model = Sample.Open();
    private readonly Program _program;
    private Root Root => _model.Root;

    public AppBusTests()
    {
        _device.Set(0, 1, 4, 2, 0, 0);
        _device.Set(0, 11, 22, 6, 0, 0xFA, 1, 2, 3, 4);
        _device.Set(1, 1, 4, 2, 0, 1);
        _device.Set(1, 7, 9, 4, 0, 0, 0x40, 0);
        _device.Set(2, 1, 4, 2, 0, 9);
        _device.Set(3, 1, 4, 2, 0, 9);
        _device.Set(3, 51, 17, 1, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20);
        _device.Functions[(3, 60)] = d => [0, .. d, 0xEE];
        for (var i = 0; i < 100; i++) _device.Memory[0x4000 + i] = (byte)i;
        _device.Groups[0x0801] = [1];
        _device.Groups[0x0802] = [0x0C, 0x1A];
        _bus.Devices.AddRange([_device, new(0x1109)]);
        _interface = new(_bus);
        _program = new(_station);
        Root.Host = _program;
        _station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = _interface.Port });
        Assert.True(SpinWait.SpinUntil(() => _station.Info.IsOn, 5000));
    }

    public void Dispose()
    {
        Task.Run(async () => await _station.DisposeAsync()).Wait(3000, Cancel);
        _interface.Dispose();
    }

    private Task Say(ushort from, Service service, ushort group, byte[] value, bool isShort = false) =>
        _interface.Tell(new BusTelegram { Source = from, Destination = group, IsGroup = true, Hops = 5, Priority = SixSeven.Bus.Priority.Urgent, Content = BusTelegram.ToGroup(service, group, value, isShort).Content }.ToFrame(BusTelegram.Indication));

    [Fact]
    public async Task Values_of_groups_are_read_and_heard()
    {
        Assert.True(Root.IsConnectionAvailable(null!));
        await using var group = await Root.CreateGroupCommunicationAsync(null!);
        var heard = new ConcurrentQueue<GroupMessageEventArgs>();
        group.GroupMessageReceived += (_, e) => heard.Enqueue(e);
        Assert.Equal([0x0C, 0x1A], await group.ReadGroupValueAsync(0x0802));
        Assert.Null(await group.ReadGroupValueAsync(0x0803));
        Assert.True(await group.RequestGroupValueAsync(0x0801));
        // The device answers in its own time: only then comes the next telegram.
        Assert.True(SpinWait.SpinUntil(() => heard.Count == 2, 3000));
        await Say(0x1105, Service.GroupValueWrite, 0x0A05, [1], true);
        Assert.True(SpinWait.SpinUntil(() => heard.Count == 3, 3000));
        var all = heard.ToArray();
        Assert.Equal((0x0801, GroupMessageService.ValueResponse, true, 0x1101), (all[1].GroupAddress, all[1].Service, all[1].Less7Bits, all[1].SourceAddress));
        Assert.Equal((0x0A05, GroupMessageService.ValueWrite, true, 0x1105, 5, Knx.Ets.Common.Types.Enumerations.Priority.Alert), (all[2].GroupAddress, all[2].Service, all[2].Less7Bits, all[2].SourceAddress, all[2].HopCount, all[2].Priority));
        Assert.Equal([1], all[2].Value);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => group.RequestGroupValueAsync(0));
        await Assert.ThrowsAsync<ArgumentException>(() => group.WriteGroupValueAsync(1, true, [64]));
        Assert.Equal("IpTunneling 1.1.250", new BusConnectionInfo(_station.Info).ToString());
        await group.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => group.ReadGroupValueAsync(0x0802));
    }

    [Fact]
    public async Task An_app_hears_all_and_sends_nothing_while_the_program_only_listens()
    {
        _station.ListenOnly(true);
        await using var group = await Root.CreateGroupCommunicationAsync(null!);
        var heard = 0;
        group.GroupMessageReceived += (_, _) => Interlocked.Increment(ref heard);
        await Say(0x1105, Service.GroupValueWrite, 0x0A05, [1], true);
        Assert.True(SpinWait.SpinUntil(() => heard == 1, 3000));
        var why = await Assert.ThrowsAsync<OnlineManagementException>(() => group.WriteGroupValueAsync(0x0801, true, [0]));
        Assert.True(why.IsBusAccessException);
        await using var device = await Root.CreateDeviceManagementAsync(0x1101, 0xFFFFFFFF, false);
        await Assert.ThrowsAsync<OnlineManagementException>(() => device.ReadPropertyAsync((byte)0, 11, PropType.PDT_GENERIC_06, 1, 1, null!, Cancel));
        Assert.Empty(_bus.Said);
    }

    /// <summary>As apps for ETS 5 do it.</summary>
    [Fact]
    public async Task The_older_way_works_too()
    {
        using var group = Root.CreateAsyncKnxGroupCommunication();
        var events = new ConcurrentQueue<string>();
        KnxCommunicationAsync.GroupDataHandler On(string name) => (address, hops, error, data) => events.Enqueue($"{name} {address} {hops} {error} {(data is byte[] b ? Convert.ToHexString(b) : "-")}");
        group.GroupDataConfirmationReadEvent += On("read con");
        group.GroupDataConfirmationWriteEvent += On("write con");
        group.GroupDataIndicationResponseEvent += On("response");
        group.GroupDataIndicationWriteEvent += On("write");
        Assert.Equal([1], Assert.IsType<byte[]>(group.GroupCommunicationReadSync("1/0/1", 6)));
        Assert.Empty(Assert.IsType<byte[]>(group.GroupCommunicationReadSync(0x0803, 6)));
        group.GroupCommunicationRead("1/2", 6);
        await Say(0x1105, Service.GroupValueWrite, 0x0801, [0], true);
        Assert.True(SpinWait.SpinUntil(() => events.Count == 4, 3000));
        Assert.Equal(["read con 2050 6 False -", "response 2049 6 False 01", "response 2050 6 False 0C1A", "write 2049 5 False 00"], events.Order(StringComparer.Ordinal));

        group.GroupCommunicationWrite("1/0/1", 6, true, 0);
        group.GroupCommunicationWrite(0x0802, 6, false, "0x0D 26");
        Assert.Equal("00 0D1A", $"{Convert.ToHexString(_device.Groups[0x0801])} {Convert.ToHexString(_device.Groups[0x0802])}");
        Assert.Contains("write con 2050 6 False 0D1A", events);
    }

    [Fact]
    public void What_is_to_be_sent_may_be_given_in_several_ways()
    {
        Assert.Equal([12], KnxCommunicationSync.BytesOf("12"));
        Assert.Equal([12], KnxCommunicationSync.BytesOf(12));
        Assert.Equal([0, 127, 255], KnxCommunicationSync.BytesOf("0 0x7F 255"));
        Assert.Equal([1, 2], KnxCommunicationSync.BytesOf(new object[] { 1, "2" }));
        Assert.Throws<OverflowException>(() => KnxCommunicationSync.BytesOf(256));
        Assert.Equal(0x0801, KnxCommunicationSync.AddressOf("1/0/1"));
        Assert.Equal(0x0801, KnxCommunicationSync.AddressOf("1/1"));
        Assert.Equal(0x0801, KnxCommunicationSync.AddressOf((ushort)0x0801));
        Assert.Throws<ArgumentException>(() => KnxCommunicationSync.AddressOf("Kitchen"));
    }

    [Fact]
    public async Task A_device_is_read()
    {
        var percent = new ConcurrentQueue<int>();
        var told = new Told(percent.Enqueue);
        await using var d = await Root.CreateDeviceManagementAsync(0x1101, 0x12345678, false);
        Assert.False(d.IsConnected);
        await d.ConnectAsync(Cancel);
        Assert.Equal((true, (byte)0, 15, 15, false), (d.IsConnected, d.AccessLevel, d.MaxApduLength, d.MaxUsedApduLength, d.IsDirectConnection));
        var what = await d.GetDeviceDescriptorAsync();
        Assert.Equal(("MV-07B0", "7.B0"), (what.MaskVersionId, what.MaskVersion.Name));
        Assert.Equal(Enumerable.Range(0, 100).Select(i => (byte)i), await d.ReadMemoryAsync(ResourceAddressSpace.StandardMemory, 0x4000, 100, told, Cancel));
        Assert.Equal(100, percent.Last());

        var p = await d.ReadPropertyDescriptorByIdAsync(3, 51);
        Assert.Equal((51, PropType.PDT_GENERIC_01, 20), (p.PropertyId, p.PropertyType, p.MaxElements));
        Assert.Equal(11, (await d.ReadPropertyDescriptorByIndexAsync(0, 1)).PropertyId);
        // Where the properties or the objects end there is nothing, and no error: apps go on until then.
        Assert.Null(await d.ReadPropertyDescriptorByIndexAsync(0, 99));
        Assert.Null(d.ReadPropertyDescriptorByIndex(99, 1));
        Assert.Equal((99, 0), ((await d.ReadPropertyDescriptorByIdAsync(3, 99)).PropertyId, (int)d.ReadPropertyDescriptorById(3, 99).MaxElements));
        Assert.Equal(Enumerable.Range(1, 20).Select(i => (byte)i), await d.ReadPropertyAsync(3, 51, p.PropertyType, 1, p.MaxElements, told, Cancel));
        Assert.Equal([0, 0xFA, 1, 2, 3, 4], await d.ReadPropertyAsync((byte)0, 11, PropType.PDT_GENERIC_06, 1, 1, null!, Cancel));
        // The second object of a kind is number 1.
        Assert.Equal((2, 3), (await d.LocateObjectAsync(9, 0, null!, Cancel), await d.LocateObjectAsync(9, 1, null!, Cancel)));
        var (code, more) = await d.ReadFunctionPropertyAsync(3, 60, [9, 1]);
        Assert.Equal((0, "0901EE"), (code, Convert.ToHexString(more)));

        ResourceLocation At(ResourceAddressSpace space, ushort of, byte id, uint at) => new() { AddressSpace = space, InterfaceObjectRef = of, PropertyId = id, StartAddressOrOffset = at };
        Assert.Equal([3, 4], await d.ReadResourceAsync(At(ResourceAddressSpace.SystemProperty, 3, 51, 2), 2, null!, Cancel));
        Assert.Equal([0, 0, 0x40, 0], await d.ReadResourceAsync(At(ResourceAddressSpace.Property, 1, 7, 0), 4, null!, Cancel));
        Assert.Equal([16, 17], await d.ReadResourceAsync(At(ResourceAddressSpace.RelativeMemory, 1, 7, 16), 2, null!, Cancel));
        Assert.Equal([16, 17], await d.ReadResourceAsync(At(ResourceAddressSpace.RelativeMemoryByObjectType, 1, 7, 16), 2, null!, Cancel));
        Assert.True(At(ResourceAddressSpace.ADC, 1, 2, 3) == At(ResourceAddressSpace.ADC, 1, 2, 3));

        Assert.True(await d.CompareMemoryAsync(ResourceAddressSpace.StandardMemory, 0x4001, [1, 2, 99], [255, 255, 0], null!, Cancel));
        Assert.False(await d.CompareMemoryAsync(ResourceAddressSpace.StandardMemory, 0x4001, [1, 2, 99], null!, null!, Cancel));
        Assert.True(await d.ComparePropertyAsync(3, 51, p.PropertyType, 2, [2, 3, 4], null!, null!, Cancel));
        Assert.NotNull(d.LastReceivedMessage);
        await d.DisconnectAsync();
        Assert.False(d.IsConnected);
    }

    /// <summary>The way of older apps, from a thread that must not be waited for.</summary>
    [Fact]
    public void A_device_is_read_without_tasks()
    {
        using var d = Root.CreateDeviceManagement(0x1101, 0x12345678, false);
        d.Connect();
        Assert.Equal("MV-07B0", d.GetDeviceDescriptor().MaskVersionId);
        Assert.Equal([5, 6], d.ReadMemory(ResourceAddressSpace.StandardMemory, 0x4005, 2));
        Assert.Equal([2, 3], d.ReadProperty(3, 51, PropType.PDT_GENERIC_01, 2, 2, 2));
        Assert.Equal(3, d.LocateObject(9, 1));
        byte[] more = [];
        Assert.Equal((0, 2), (d.ReadFunctionProperty(3, 60, [7], ref more), more.Length));
        d.CompareProperty(3, 51, PropType.PDT_GENERIC_01, 1, 2, [1, 2], null!);
        Assert.Contains("3.51", Assert.Throws<OnlineManagementException>(() => d.CompareProperty(3, 51, PropType.PDT_GENERIC_01, 1, 2, [1, 3], null!)).Message);
        var gone = Assert.Throws<OnlineManagementException>(() => d.ReadProperty(3, 99, PropType.PDT_GENERIC_01, 1, 1, 1));
        Assert.Equal(("1.1.1 refused read access to property 99 of object 3.", false), (gone.Message, gone.IsBusAccessException));
        Assert.Throws<OnlineManagementException>(() => d.LocateObject(77, 0));
        d.Disconnect();
        Assert.Empty(_bus.Changes);
    }

    [Fact]
    public async Task A_device_is_changed()
    {
        await using var d = await Root.CreateDeviceManagementAsync(0x1101, 0x12345678, false);
        await d.ConnectAsync(Cancel);
        Func<Task>[] changes =
        [
            () => d.WriteMemoryAsync(ResourceAddressSpace.StandardMemory, 0x4000, [0xF0, 0xF1], null!, WriteOptions.Verify, null!, Cancel),
            () => d.WriteMemoryAsync(ResourceAddressSpace.UserMemory, 0x12345, [7, 8], null!, WriteOptions.AutoVerify, null!, Cancel),
            () => d.WritePropertyAsync((byte)3, 51, PropType.PDT_GENERIC_01, 1, 12, [.. Enumerable.Repeat((byte)0xAA, 12)], null!, WriteOptions.AutoVerify, null!, Cancel),
            () => d.WriteResourceAsync(new() { AddressSpace = ResourceAddressSpace.RelativeMemory, InterfaceObjectRef = 1, StartAddressOrOffset = 4 }, [0xFF], [0x0F], WriteOptions.Verify, null!, Cancel),
            () => d.InvokeFunctionPropertyAsync(3, 60, [1]),
            () => d.RestartAsync(),
        ];
        foreach (var c in changes) await c();
        Assert.Equal((0xF0, 0xF1, 0x0F, 7, 8), (_device.Memory[0x4000], _device.Memory[0x4001], _device.Memory[0x4004], _device.UserMemory[0x12345], _device.UserMemory[0x12346]));
        Assert.Equal([0xAA, 0xAA, 13], _device.Properties[(3, 51)].Data[10..13]);
        Assert.Equal(1, _device.Restarts);
        Assert.Equal(TimeSpan.FromSeconds(5), await d.MasterResetAsync(1, 0));
    }

    [Fact]
    public async Task Without_the_key_a_device_is_closed()
    {
        // The project has no key.
        await using var d = await Root.CreateDeviceManagementAsync(_model.Project.DefaultInstallation.AllDevices.Of<Device>().First(x => x.IndividualAddress == 0x1101), false);
        await d.ConnectAsync(Cancel);
        Assert.Equal(15, d.AccessLevel);
        await Assert.ThrowsAsync<OnlineManagementException>(() => d.ReadMemoryAsync(ResourceAddressSpace.StandardMemory, 0x4000, 4, null!, Cancel));
        await d.TryChangeAuthorizationAsync(0x12345678, 0);
        Assert.Equal((byte)0, d.AccessLevel);
        Assert.Equal([0, 1], await d.ReadMemoryAsync(ResourceAddressSpace.StandardMemory, 0x4000, 2, null!, Cancel));
    }

    [Fact]
    public async Task Devices_are_found()
    {
        await using var net = await Root.CreateNetworkManagementAsync(null!);
        Assert.Equal((true, false), (await net.PingAsync(0x1109, Cancel), await net.PingAsync(0x1133, Cancel)));
        Assert.Equal(((uint?)0x1109, null), (net.Ping(0x1109), net.Ping(0x1133)));
        var percent = new ConcurrentQueue<int>();
        Assert.Equal([0x1101, 0x1109], await net.IndividualAddressScanRangeAsync(0x1100, 0x1110, new Told(percent.Enqueue), Cancel));
        Assert.Contains(100, percent);
        Assert.Equal([0x1101u, 0x1109], net.IndividualAddressScan("1.1.1 - 1.1.20", (Func<bool>)null!));
        Assert.Throws<ArgumentException>(() => net.IndividualAddressScan("everything", (Func<bool>)null!));
        // It stops when the app says so, and gives what it has.
        var asked = 0;
        Assert.True(net.IndividualAddressScan("*.*.*", _ => ++asked > 1).Count() <= 2);

        var answers = await net.RawNetworkParameterReadAsync(6, TimeSpan.FromMilliseconds(300), 0, 11, [1]);
        Assert.Equal((0x1101, "0101"), (answers.Single().Item1, Convert.ToHexString(answers.Single().Item2)));
        var local = net.LocalGatewayConfiguration;
        Assert.Equal((0x11FA, 15, -1, -1, false), (local.IndividualAddress, local.ApduLength, local.DomainAddress, local.RepeaterFlag, local.IsRFMulti));
        Assert.Empty(_bus.Changes);
        net.RawNetworkParameterWrite(6, 0, 11, [1]);
        Assert.Equal(Service.NetworkParameterWrite, Assert.Single(_bus.Changes).Service);
    }

    [Fact]
    public void Nothing_is_given_without_a_connection()
    {
        _station.Close();
        Assert.False(Root.IsConnectionAvailable(null!));
        Assert.Null(Root.CreateSyncKnxGroupCommunication());
        Assert.Null(Root.CreateNetworkManagement(null!));
        Assert.Null(Root.CreateDeviceManagement(0x1101, 0, false));
        Assert.False(Root.ReadDeviceInfo(_model.Project.DefaultInstallation.AllDevices.Of<Device>().First(), false));
    }

    [Fact]
    public void What_the_program_does_with_a_device_is_told()
    {
        var events = new List<string>();
        var device = _model.Project.DefaultInstallation.AllDevices.Of<Device>().First(d => d.IndividualAddress == 0x1102);
        _model.Project.OnOnlineOperationsEvent += (sender, e) => { Assert.Same(device, sender); events.Add(e.ToString()); };
        Assert.True(Root.ReadDeviceInfo(device, true));
        Assert.Equal(["DeviceInfo 1.1.2 Two channels: Running", "DeviceInfo 1.1.2 Two channels: 50 %", "DeviceInfo 1.1.2 Two channels: Failed, no luck"], events);
        Root.CancelPendingOperations();
        Assert.Equal(["cancel"], _program.Done);
        _program.Done.Clear();
        Assert.All(new[] { LoadDeviceOptions.All, LoadDeviceOptions.Partial, LoadDeviceOptions.LoadApplicationProgram, LoadDeviceOptions.LoadNetworkConfiguration, LoadDeviceOptions.ProgramNetworkConfigurationBySerialNumber }, o => Assert.True(Root.StartDownload(device, o)));
        // ETS knows no others here.
        Assert.False(Root.StartDownload(device, LoadDeviceOptions.LockDevice));
        Assert.True(Root.StartUnload(device, false) && Root.StartUnload(device, true) && Root.StartOverwritingIndividualAddress(device, 0x1105));
        Assert.Equal(["LoadDevice All", "LoadDevice Partial", "LoadDevice Program", "LoadDevice Address", "LoadDevice AddressBySerial", "UnloadDevice Unload", "UnloadDevice UnloadAll", "LoadDevice Overwrite 4357"], _program.Done);
    }

    [Fact]
    public async Task Apps_talk_to_data_secure_devices_with_tool_key()
    {
        byte[] toolKey = [.. Enumerable.Range(1, 16).Select(i => (byte)i)];
        var secure = new VirtualDevice(0x110A) { ToolKey = toolKey };
        secure.Set(0, 11, 22, 6, 0, 0xFA, 9, 8, 7, 6);
        _bus.Devices.Add(secure);
        // Secured telegrams are long: an interface that takes only short ones is of no use, and says so.
        await using (var dm = await Root.CreateDeviceManagementAsync(0x110A, toolKey, uint.MaxValue, false))
            Assert.Contains("extended frames", (await Assert.ThrowsAsync<OnlineManagementException>(() => dm.ConnectAsync(Cancel))).Message);
        _station.Open(new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = _interface.Port, MaxApdu = 220 });
        Assert.True(SpinWait.SpinUntil(() => _station.Info is { IsOn: true, MaxApdu: 220 }, 5000));

        await using (var dm = await Root.CreateDeviceManagementAsync(0x110A, toolKey, uint.MaxValue, false))
        {
            await dm.ConnectAsync(Cancel);
            var desc = await dm.GetDeviceDescriptorAsync();
            Assert.Equal("MV-07B0", desc.MaskVersionId);
            Assert.Equal([0, 0xFA, 9, 8, 7, 6], await dm.ReadPropertyAsync((byte)0, 11, PropType.PDT_GENERIC_06, 1, 1, null!, Cancel));
        }

        // Switching tool key at run time via UseToolKeyAsync.
        await using (var dm = await Root.CreateDeviceManagementAsync(0x110A, uint.MaxValue, false))
        {
            Assert.True(await dm.UseToolKeyAsync(toolKey));
            Assert.Equal("MV-07B0", (await dm.GetDeviceDescriptorAsync()).MaskVersionId);
        }

        // Extracting project keys into a SecurityRing.
        var dev = _model.Project.DefaultInstallation.AllDevices.Of<Device>().First();
        dev.Xml.Add(new System.Xml.Linq.XElement(_model.Ns + "Security", new System.Xml.Linq.XAttribute("ToolKey", Convert.ToBase64String(toolKey))));
        var ring = SecurityKeys.FromProject(_model.File).ToSecurityRing();
        Assert.Equal(toolKey, ring.ToolKey((ushort)dev.IndividualAddress!.Value));
    }

    private sealed class Told(Action<int> to) : IProgress<int> { public void Report(int value) => to(value); }
}
