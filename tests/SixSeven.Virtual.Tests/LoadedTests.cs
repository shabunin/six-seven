using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Sdk.Tests;
using SixSeven.TryDevices;

namespace SixSeven.Virtual.Tests;

/// <summary>A virtual device of a project is loaded with that project over the network, as a real one is.</summary>
public sealed class LoadedTests : IDisposable
{
    private const ushort Two = 0x1102;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly KnxProject _file = KnxProject.Open(Sample.Zip());
    private readonly LiveClock _clock = new();
    private readonly VirtualLine _line;
    private readonly IpInterface _door;
    private readonly VirtualDevice _device;
    private readonly List<Exception> _failed = [];

    public LoadedTests()
    {
        _clock.Failed += _failed.Add;
        _line = new(_clock);
        var d = new Model(_file).Project.Installations.Cast<Installation>().SelectMany(i => i.AllDevices.Cast<Device>()).Single(d => d.IndividualAddress == Two);
        _device = new(_line, ProjectDevices.Read(d)!);
        _door = new(_line, [0x11FE, 0x11FD], port: 0);
    }

    public void Dispose()
    {
        _door.Dispose();
        _clock.Dispose();
        _file.Dispose();
        Assert.Empty(_failed);
    }

    private XElement Element => _file.Data.Descendants(_file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");

    private Task<TunnelLink> Open() => TunnelLink.Open(new("127.0.0.1", _door.Port), Cancel);

    private async Task<string> Do(TunnelLink link, DeviceTask task)
    {
        var job = new DeviceJob(_file, Element, task, null);
        try { return await job.Run(link, new Progress<LoadProgress>(), Cancel); }
        finally { job.Note(); }
    }

    /// <summary>Whether the device has what the project has.</summary>
    private async Task<DeviceMatch> Compare(TunnelLink link)
    {
        var job = new DeviceJob(_file, Element, DeviceTask.Compare, null);
        await job.Run(link, new Progress<LoadProgress>(), Cancel);
        return job.Comparison().Match;
    }

    /// <summary>Asks for something on the thread of the line.</summary>
    private async Task<T> See<T>(Func<T> what)
    {
        var seen = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _clock.Post(() => { try { seen.SetResult(what()); } catch (Exception e) { seen.SetException(e); } });
        return await seen.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancel);
    }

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
    }

    /// <summary>Loads the program into the device. It has its address already, because looking for a pressed button takes some seconds.</summary>
    private async Task Load(TunnelLink link)
    {
        await See(() => { _line.Say(new(0, 0, true, Frame.Pack(Service.SerialWrite, 0, [.. _device.Info.Serial, 0x11, 2, 0, 0, 0, 0])), new Somebody()); return true; });
        await Do(link, DeviceTask.Program);
        Assert.True(await See(() => _device.IsRunning));
    }

    private sealed class Somebody : IOnTheLine
    {
        public bool IsMeant(Frame f) => false;
        public void Hear(Frame f) { }
    }

    [Fact]
    public async Task What_is_said_to_its_groups_moves_what_people_see()
    {
        await using var link = await Open();
        await Load(link);
        var lamps = await See(() => _device.Things.Cast<Lamp>().ToArray());
        Assert.Equal(["Channel A", "Channel B"], lamps.Select(l => l.Name));
        // Only the second one is linked, with 0/0/2.
        Assert.True(await link.Send(Bus.Telegram.ToGroup(Bus.Service.GroupValueWrite, 2, [1], isShort: true), Cancel));
        Assert.Equal("off on", await See(() => string.Join(" ", lamps.Select(l => l.State))));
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
        await Do(link, DeviceTask.Parameters);
        Assert.Equal(DeviceMatch.Same, await Compare(link));
        Assert.Equal("4", await See(() => string.Join(" ", written)));
        written.Clear();
        Element.Descendants(_file.Ns + "ComObjectInstanceRef").Single().SetAttributeValue("Links", "GA-1 GA-2");
        await Do(link, DeviceTask.Groups);
        Assert.Equal(DeviceMatch.Same, await Compare(link));
        Assert.Equal("1 2 3", await See(() => string.Join(" ", written.Order())));
        Assert.Equal("0/0/1 0/0/2", await See(() => string.Join(" ", _device.Objects.Last().Addresses.Select(a => Address.Group(a)))));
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

    [Fact]
    public void The_project_tells_what_the_device_is()
    {
        var info = _device.Info;
        Assert.Equal(("Two channels", Two, "SW2", "00FA000110"), (info.Name, info.Address, info.Order, Convert.ToHexString(info.Program)));
        // The project knows no serial number of it, so it has one of its manufacturer that is always the same.
        Assert.Equal("00FA00000005", Convert.ToHexString(info.Serial));
        Assert.Equal([(1, "Channel A Switch", new DataType(1, 1)), (2, "Channel B Switch too", new DataType(1, 1))], info.Objects.Select(o => (o.Number, o.Text, o.Type)));
        Assert.Equal([(0, 8), (8, 8)], info.Parameters.Select(p => (p.Bit, p.Size)));
        Assert.Equal("two", info.Parameters[0].Choices![2]);
        // The second parameter and the second object are in the same channel.
        Assert.Equal(info.Objects[1].Channel, info.Parameters[1].Channel);
        Assert.Equal(["Channel A", "Channel B"], info.Objects.Select(o => info.Channels[o.Channel]));
    }
}
