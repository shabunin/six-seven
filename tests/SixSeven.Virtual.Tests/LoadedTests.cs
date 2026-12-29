using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Sdk.Tests;
using VirtualDevices;

namespace SixSeven.Virtual.Tests;

/// <summary>A virtual device of a project is loaded with that project over the network, as a real one is.</summary>
public abstract class WithProject : IDisposable
{
    protected const ushort Two = 0x1102;
    protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    protected readonly KnxProject _file;
    private protected readonly ProjectDevices _project = new();
    protected readonly Device _source;
    private readonly LiveClock _clock = new();
    protected readonly VirtualLine _line;
    private readonly IpInterface _door;
    protected readonly VirtualDevice _device;
    private readonly List<Exception> _failed = [];

    /// <param name="program">Another program than the usual one of the tests.</param>
    protected WithProject(string? program = null)
    {
        _file = KnxProject.Open(Sample.Zip(body: program));
        _clock.Failed += _failed.Add;
        _line = new(_clock);
        _source = new Model(_file).Project.Installations.Cast<Installation>().SelectMany(i => i.AllDevices.Cast<Device>()).Single(d => d.IndividualAddress == Two);
        _device = new(_line, _project.Read(_source)!);
        _door = new(_line, [0x11FE, 0x11FD], port: 0);
    }

    public void Dispose()
    {
        _door.Dispose();
        _clock.Dispose();
        _file.Dispose();
        Assert.Empty(_failed);
    }

    protected XElement Element => _file.Data.Descendants(_file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");

    private protected Task<TunnelLink> Open(bool isBusMonitor = false) => TunnelLink.Open(new("127.0.0.1", _door.Port) { IsBusMonitor = isBusMonitor }, Cancel);

    private protected async Task<string> Do(TunnelLink link, DeviceTask task)
    {
        var job = new DeviceJob(_file, Element, task, null);
        try { return await job.Run(link, new Progress<LoadProgress>(), Cancel); }
        finally { job.Note(); }
    }

    /// <summary>Whether the device has what the project has.</summary>
    private protected async Task<DeviceMatch> Compare(TunnelLink link)
    {
        var job = new DeviceJob(_file, Element, DeviceTask.Compare, null);
        await job.Run(link, new Progress<LoadProgress>(), Cancel);
        return job.Comparison().Match;
    }

    /// <summary>Asks for something on the thread of the line.</summary>
    protected async Task<T> See<T>(Func<T> what)
    {
        var seen = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _clock.Post(() => { try { seen.SetResult(what()); } catch (Exception e) { seen.SetException(e); } });
        return await seen.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancel);
    }

    /// <summary>In what the device is otherwise than the project is now.</summary>
    protected Task<Difference> Differences()
    {
        var now = _project.Read(_source)!;
        return See(() => { _device.Learn(now); return _device.Differences; });
    }

    /// <summary>Gives a device an address at once. Looking for a pressed button takes some seconds.</summary>
    protected Task Move(VirtualDevice d, ushort to) =>
        See(() => { _line.Say(new(0, 0, true, Frame.Pack(Service.SerialWrite, 0, [.. d.Serial, (byte)(to >> 8), (byte)to, 0, 0, 0, 0])), new Somebody()); return true; });

    /// <summary>Loads the program into the device. It has its address already.</summary>
    private protected async Task Load(TunnelLink link)
    {
        await Move(_device, Two);
        await Do(link, DeviceTask.Program);
        Assert.True(await See(() => _device.IsRunning));
    }

    private sealed class Somebody : IOnTheLine
    {
        public bool IsMeant(Frame f) => false;
        public void Hear(Frame f) { }
    }
}

public sealed class LoadedTests : WithProject
{
    [Fact]
    public async Task What_is_said_to_its_groups_moves_what_people_see()
    {
        await using var link = await Open();
        await Load(link);
        var lamps = await See(() => _device.Things.Cast<Lamp>().ToArray());
        Assert.Equal(["Channel A", "Channel B"], lamps.Select(l => l.Name));
        // Only the second one is linked, with 0/0/2.
        Assert.True(await link.Send(Bus.Telegram.ToGroup(Bus.Service.GroupValueWrite, 2, [1], isShort: true), Cancel));
        Assert.Equal("Off On", await See(() => string.Join(" ", lamps.Select(l => l.State))));
        // Nobody has this one.
        Assert.False(await link.Send(Bus.Telegram.ToGroup(Bus.Service.GroupValueWrite, 1, [1], isShort: true), Cancel));
    }

    [Fact]
    public async Task A_changed_parameter_and_a_changed_link_are_loaded_alone()
    {
        await using var link = await Open();
        await Load(link);
        var written = new List<int>();
        // Object 5 is a second program and has nothing.
        _line.Said += (f, _) => { if (f.Service == Service.PropertyWrite && f.Data is [var part, 5, _, _, 1, ..]) written.Add(part); };
        Element.Element(_file.Ns + "ParameterInstanceRefs")!.Add(new XElement(_file.Ns + "ParameterInstanceRef", new XAttribute("RefId", "M-00FA_A-0001-10-ABCD_P-2_R-2"), new XAttribute("Value", "9")));
        Assert.NotEqual(DeviceMatch.Same, await Compare(link));
        Assert.Equal(Difference.Parameters, await Differences());
        await Do(link, DeviceTask.Parameters);
        Assert.Equal(DeviceMatch.Same, await Compare(link));
        Assert.Equal(Difference.None, await Differences());
        Assert.Equal("4", await See(() => string.Join(" ", written)));
        written.Clear();
        Element.Descendants(_file.Ns + "ComObjectInstanceRef").Single().SetAttributeValue("Links", "GA-1 GA-2");
        Assert.Equal(Difference.Groups, await Differences());
        await Do(link, DeviceTask.Groups);
        Assert.Equal(Difference.None, await Differences());
        Assert.Equal(DeviceMatch.Same, await Compare(link));
        Assert.Equal("1 2 3", await See(() => string.Join(" ", written.Order())));
        Assert.Equal("0/0/1 0/0/2", await See(() => string.Join(" ", _device.Objects.Last().Addresses.Select(a => Address.Group(a)))));
    }

    [Fact]
    public void The_project_tells_what_the_device_is()
    {
        var info = _device.Info;
        Assert.Equal(("Two channels", Two, "SW2", "00FA000110"), (info.Name, info.Address, info.Order, Convert.ToHexString(info.Program)));
        // The project knows no serial number of it, so it has one of its manufacturer that is always the same.
        Assert.Equal((5, 0, "00FA00000005"), (info.Id, info.Serial.Length, Convert.ToHexString(_device.Serial)));
        Assert.Equal([(1, "Channel A Switch", new DataType(1, 1)), (2, "Channel B Switch too", new DataType(1, 1))], info.Objects.Select(o => (o.Number, o.Text, o.Type)));
        Assert.Equal([(0, 8), (8, 8)], info.Parameters.Select(p => (p.Bit, p.Size)));
        Assert.Equal("two", info.Parameters[0].Choices![2]);
        // The second parameter and the second object are in the same channel.
        Assert.Equal(info.Objects[1].Channel, info.Parameters[1].Channel);
        // Nobody has given them names of their own.
        Assert.Equal([new("", "Channel A"), new("", "Channel B")], info.Objects.Select(o => info.Channels[o.Channel]));
        // Only the second one is linked, and both are there already before anything is loaded.
        Assert.Equal(["Channel A", "Channel B 0/0/2"], _device.Planned.Select(t => $"{t.Name} {string.Join(" ", t.Channel.Objects.SelectMany(o => o.Addresses).Select(a => Address.Group(a)))}".Trim()));
        Assert.Equal([1, 2, 3, 4], info.Parts.Keys.Order());
    }

    [Fact]
    public void A_channel_can_have_a_name_of_its_own()
    {
        _source.ChannelInstances.Cast<ChannelInstance>().Single(c => c.Text == "Channel B").Name = "Ceiling";
        Assert.Equal([new("", "Channel A"), new("Ceiling", "Channel B")], _project.Read(_source)!.Channels.Values);
    }

    [Fact]
    public void The_kind_of_the_hardware_can_stand_in_a_parameter_that_nobody_sees()
    {
        const string id = "M-00FA_A-0001-10-ABCD";
        using var file = KnxProject.Open(Sample.Zip(body: Sample.Program
            .Replace("</ParameterTypes>", $"""<ParameterType Id="{id}_PT-HW" Name="hardware"><TypeRestriction Base="BinaryValue" SizeInBit="48"><Enumeration Text="hardware" Value="0" Id="{id}_PT-HW_EN-0" BinaryValue="APoAAAAB" /></TypeRestriction></ParameterType></ParameterTypes>""")
            .Replace("</Parameters>", $"""<Parameter Id="{id}_P-3" Name="hardware" ParameterType="{id}_PT-HW" Text="" Access="None" Value="0"><Property ObjectIndex="0" PropertyId="78" Offset="0" BitOffset="0" /></Parameter></Parameters>""")
            .Replace("</ParameterRefs>", $"""<ParameterRef Id="{id}_P-3_R-3" RefId="{id}_P-3" /></ParameterRefs>""")));
        var d = new Model(file).Project.Installations.Cast<Installation>().SelectMany(i => i.AllDevices.Cast<Device>()).First();
        Assert.Equal("0,78 00FA00000001", string.Join(" ", new ProjectDevices().Read(d)!.Expected.Select(e => $"{e.Key.Object},{e.Key.Property} {Convert.ToHexString(e.Value)}")));
    }

    [Fact]
    public void A_device_of_another_kind_cannot_be_here()
    {
        Assert.Null(ProjectDevices.Hindrance(_source));
        Element.Attribute("Hardware2ProgramRefId")!.Remove();
        Assert.Equal(("", null), (ProjectDevices.Hindrance(_source), _project.Read(_source)));
    }
}

/// <summary>These take the longest, so they run beside the others.</summary>
public sealed class NewTests : WithProject
{
    [Fact]
    public async Task A_new_device_gets_its_address_and_its_program()
    {
        await using var link = await Open();
        await See(() => { _device.PressProgrammingButton(); return true; });
        await Do(link, DeviceTask.All);
        Assert.Equal(Two, _device.Address);
        Assert.False(_device.IsProgramming);
        Assert.True(await See(() => _device.IsRunning));
        Assert.Equal(DeviceMatch.Same, await Compare(link));
        Assert.Equal(Difference.None, await Differences());
    }

    /// <summary>The page with the devices in programming mode asks all the time, over the same connection. The device answers to both.</summary>
    [Fact]
    public async Task A_new_device_gets_its_address_also_while_somebody_watches_the_buttons()
    {
        await using var link = await Open();
        await See(() => { _device.PressProgrammingButton(); return true; });
        using var isOver = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var watching = Task.Run(async () => { while (true) await link.InProgrammingMode(6, isOver.Token); }, Cancel);
        await Task.Delay(1000, Cancel);
        await Do(link, DeviceTask.Address).WaitAsync(TimeSpan.FromMinutes(1), Cancel);
        Assert.Equal((Two, false), await See(() => (_device.Address, _device.IsProgramming)));
        await isOver.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watching);
    }
}

public sealed class WatchedTests : WithProject
{
    [Fact]
    public async Task A_bus_monitor_shows_every_telegram_of_a_download()
    {
        await using var link = await Open();
        await using var monitor = await Open(isBusMonitor: true);
        var (sent, seen) = (new List<Telegram>(), new List<BusmonFrame>());
        link.Received += t => { lock (sent) sent.Add(t); };
        monitor.Monitored += f => { lock (seen) seen.Add(f); };
        await See(() => { _device.PressProgrammingButton(); return true; });
        await Do(link, DeviceTask.All);
        Assert.True(await See(() => _device.IsRunning));
        // The last ones are on their way.
        await Task.Delay(300, Cancel);
        Assert.All(seen, f => Assert.False(f.HasError));
        // Each telegram is there once and then its acknowledgement, or it is there four times.
        var all = new List<string>();
        for (var i = 0; i < seen.Count; i++)
        {
            var t = seen[i].Telegram!;
            all.Add($"{t}");
            if (seen[i + 1].Ack == BusmonAck.Ack) { i++; continue; }
            Assert.All(seen[(i + 1)..(i + 4)], f => Assert.Equal((true, $"{t}"), (f.Telegram!.IsRepeated, $"{f.Telegram}")));
            i += 3;
        }
        Assert.Equal(sent.Select(t => $"{t}"), all);
        Assert.Contains(sent, t => t.Service == Bus.Service.MemoryWrite);
    }
}

public sealed class UnloadedTests : WithProject
{
    [Fact]
    public async Task A_master_reset_is_confirmed_before_the_address_is_gone()
    {
        await using var link = await Open();
        await Load(link);
        await using (var d = new BusDevice(link, Two)) await d.Reset(BusDevice.FactoryReset, 0, Cancel);
        Assert.Equal((VirtualDevice.NoAddress, false), await See(() => (_device.Address, _device.IsRunning)));
    }

    [Fact]
    public async Task An_unloaded_device_is_as_it_was_in_its_box()
    {
        await using var link = await Open();
        await Load(link);
        await Do(link, DeviceTask.Unload);
        Assert.Equal((Two, false, LoadState.Unloaded), await See(() => (_device.Address, _device.IsRunning, _device.State(4))));
        await Do(link, DeviceTask.UnloadAll);
        Assert.Equal((VirtualDevice.NoAddress, false), await See(() => (_device.Address, _device.IsProgramming)));
        await See(() => { _device.PressProgrammingButton(); return true; });
        await Do(link, DeviceTask.All);
        Assert.Equal((Two, true), await See(() => (_device.Address, _device.IsRunning)));
    }
}

/// <summary>The programming buttons are pressed without anybody. The project has another device for the new address, and nobody waits for the button of that one.</summary>
public sealed class OverwrittenTests : WithProject
{
    private const ushort Before = 0x1109;

    private async Task<VirtualDevice> Old()
    {
        var old = await See(() => new VirtualDevice(_line, new() { Name = "Another product", Address = Before }, [0, 0xFA, 0, 0, 0, 9]));
        await Move(old, Before);
        await See(() => new AutomaticButton(_line) { IsOn = true });
        return old;
    }

    /// <summary>SixSeven asks first who is in programming mode, and looks then whether the new address is free.</summary>
    [Fact]
    public async Task The_device_that_was_named_gets_the_address()
    {
        var old = await Old();
        await using var link = await Open();
        await new DeviceJob(_file, Element, DeviceTask.Overwrite, Before).Run(link, new Progress<LoadProgress>(), Cancel);
        Assert.Equal((Two, false, VirtualDevice.NoAddress, false), await See(() => (old.Address, old.IsProgramming, _device.Address, _device.IsProgramming)));
    }

    /// <summary>ETS switches the light on first. Then it looks whether the new address is free, and asks at once.</summary>
    [Fact]
    public async Task The_device_whose_light_was_switched_on_gets_the_address()
    {
        var old = await Old();
        await using var link = await Open();
        await using (var d = new BusDevice(link, Before))
        {
            await d.Descriptor(Cancel);
            await d.WriteProperty(0, 54, 1, 1, [1], Cancel);
        }
        var isTaken = link.IsTaken(Two, Cancel);
        Assert.Equal([Before], await link.Programming(Cancel));
        Assert.False(await isTaken);
        await link.Send(Telegram.ToAll(Bus.Service.IndividualAddressWrite, [Two >> 8, Two & 0xFF]), Cancel);
        Assert.Equal((Two, VirtualDevice.NoAddress), await See(() => (old.Address, _device.Address)));
    }

    /// <summary>Nobody has the new address yet, and the project has a new device for it. A page shows meanwhile who is in programming mode, and asks at any time.</summary>
    [Theory, InlineData(100), InlineData(500), InlineData(900)]
    public async Task The_device_that_was_named_gets_the_address_also_while_somebody_watches_the_buttons(int after)
    {
        var old = await Old();
        await using var link = await Open();
        using var isOver = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var job = new DeviceJob(_file, Element, DeviceTask.Overwrite, Before).Run(link, new Progress<LoadProgress>(), Cancel);
        await Task.Delay(after, Cancel);
        var watching = Task.Run(async () => { while (true) await link.InProgrammingMode(6, isOver.Token); }, Cancel);
        await job;
        await isOver.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watching);
        Assert.Equal((Two, false, VirtualDevice.NoAddress, false), await See(() => (old.Address, old.IsProgramming, _device.Address, _device.IsProgramming)));
    }

    /// <summary>A script looks whether a device is there, and then who is in programming mode. Nobody waits for the button of that device.</summary>
    /// <param name="isThere">Somebody has the address already.</param>
    [Theory, InlineData(true), InlineData(false)]
    public async Task Who_only_looks_for_a_device_does_not_want_its_button(bool isThere)
    {
        var old = await Old();
        if (isThere) await Move(_device, Two);
        await See(() => { old.PressProgrammingButton(); return true; });
        await using var link = await Open();
        Assert.Equal(isThere, await link.Ping(Two, Cancel) != null);
        Assert.Equal([Before], await link.Programming(Cancel));
        Assert.Equal((true, false), await See(() => (old.IsProgramming, _device.IsProgramming)));
    }
}

/// <summary>
/// The memory of this program has more in it than parameters, and the device begins anew in the middle of each download. Many real
/// programs are like that.
/// </summary>
public sealed class ProgramWithMoreThanParametersTests() : WithProject(Sample.Program
    .Replace("Size=\"8\" LoadStateMachine=\"4\" />", "Size=\"8\" LoadStateMachine=\"4\"><Data>AQX///////8=</Data></RelativeSegment>", StringComparison.Ordinal)
    .Replace("AppliesTo=\"par\" /></LoadProcedure>", "AppliesTo=\"par\" /><LdCtrlMasterReset EraseCode=\"4\" ChannelNumber=\"0\" /></LoadProcedure>", StringComparison.Ordinal))
{
    [Fact]
    public async Task A_download_of_the_parameters_leaves_the_rest_as_it_is()
    {
        await using var link = await Open();
        await Load(link);
        Assert.Equal(Difference.None, await Differences());
        var written = new List<int>();
        _line.Said += (f, _) => { if (f.Service == Service.MemoryWrite) written.Add(f.Content[1] & 15); };
        Element.Element(_file.Ns + "ParameterInstanceRefs")!.Add(new XElement(_file.Ns + "ParameterInstanceRef", new XAttribute("RefId", "M-00FA_A-0001-10-ABCD_P-2_R-2"), new XAttribute("Value", "9")));
        Assert.Equal(Difference.Parameters, await Differences());
        Assert.Equal("Parameters loaded", await Do(link, DeviceTask.Parameters));
        // The two bytes with the parameters were written, as ETS does it too.
        Assert.Equal("2", await See(() => string.Join(" ", written)));
        Assert.Equal(DeviceMatch.Same, await Compare(link));
        Assert.Equal(Difference.None, await Differences());
        Assert.True(await See(() => _device.IsRunning));
    }
}
