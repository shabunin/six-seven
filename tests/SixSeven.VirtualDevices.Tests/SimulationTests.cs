using SixSeven.Virtual;
using SixSeven.Virtual.Tests;
using static SixSeven.Virtual.Tests.Bench;
using Frame = SixSeven.Virtual.Frame;

namespace VirtualDevices.Tests;

/// <summary>What the window gets to know of the line, and what comes of what a person does.</summary>
public sealed class SimulationTests
{
    private readonly HandClock _clock = new();
    private readonly DeviceStore _store = DeviceStore.InMemory();
    private readonly List<News> _news = [];
    private Simulation _line;

    public SimulationTests() => _line = New();
    private Simulation New() => new(_clock, _store, _news.Add);

    /// <summary>A device that was loaded some other time.</summary>
    private DeviceInfo Loaded(int id, params Obj[] objects)
    {
        var bench = new Bench();
        var d = bench.Load(objects, address: (ushort)(0x1100 + id));
        _store.Write(id, "T1", d.Save());
        return d.Info;
    }

    /// <summary>Lets the time go, and takes the news as the window does.</summary>
    private void Go(double seconds = 0.2)
    {
        for (var end = _clock.Now.TotalSeconds + seconds; _clock.Now.TotalSeconds < end;) { _line.Next(); _clock.Go(0.02); }
    }

    private DevicePicture Last(int id) => _news.SelectMany(n => n.Devices).Last(d => d.Id == id);
    private string Said => string.Join(" ", _news.SelectMany(n => n.Telegrams).Select(t => $"{Address.Individual(t.From)}>{Address.Group(t.To)}={Convert.ToHexString(t.Value)}{(t.IsHeard ? "" : "!")}"));

    [Fact]
    public void A_button_is_pressed_and_the_lamp_goes_on()
    {
        _line.Put(1, Loaded(1, new(1, "T", Switch, G1), new(2, "W", Percent, G3)));
        _line.Put(2, Loaded(2, new(1, "W", Switch, G1), new(2, "W", Percent, G2), new(3, "RT", Percent, G3)));
        Go();
        Assert.Equal((Look.Button, true, false), (Last(1).Things[0].Look, Last(1).IsRunning, Last(1).Things[0].IsLit));
        Assert.Equal((Look.Lamp, 0.0, true), (Last(2).Things[0].Look, Last(2).Things[0].Level, Last(2).Things[0].IsDimmable));
        _line.Press(1, "A", true);
        Go();
        _line.Release(1, "A");
        Go();
        Assert.Equal((1.0, 1), (Last(2).Things[0].Level, Last(2).Things[0].Heard));
        // The light of the button tells what the lamp has said.
        Assert.Equal((true, 1), (Last(1).Things[0].IsLit, Last(1).Things[0].Heard));
        Assert.Equal("1.1.1>1/1/1=01 1.1.2>1/1/3=FF", Said);
        // A button of a lamp there is not, and somebody who presses it does no harm.
        _line.Press(2, "A", true);
        _line.Press(7, "A", true);
        Go();
    }

    [Fact]
    public void A_state_that_makes_no_sense_is_told_and_the_device_is_new()
    {
        var info = Loaded(1, new Obj(1, "W", Switch, G1));
        _store.Write(1, info.Order, new() { Keys = null! });
        var said = new List<string>();
        _line.Failed += said.Add;
        _line.Put(1, info);
        Go();
        Assert.Equal((false, 0xFFFF), (Last(1).IsRunning, Last(1).Address));
        Assert.StartsWith("The state of a device cannot be read: ", Assert.Single(said));
        // It is there once, and can be loaded.
        Assert.Single(_line.Line.Devices);
    }

    [Fact]
    public void News_come_not_more_often_than_they_are_shown()
    {
        _line.Put(1, Loaded(1, new Obj(1, "W", UpDown, G1)));
        Go();
        _news.Clear();
        // Whoever shows them is busy with the first ones.
        _line.SetPace(1);
        for (var i = 0; i < 100; i++) { _line.PressProgrammingButton(1); _clock.Go(0.02); }
        Assert.Single(_news);
        _line.Next();
        _clock.Go(0.02);
        // It is told once more, with what it is like then.
        Assert.Equal((2, false), (_news.Count, Last(1).IsProgramming));
        _line.Next();
        _clock.Go(1);
        Assert.Equal(2, _news.Count);
    }

    [Fact]
    public void Only_the_last_telegrams_are_kept_while_nobody_looks()
    {
        _line.Put(1, Loaded(1, new Obj(1, "RT", Temperature, G1)));
        Go();
        _clock.Go(1);
        for (var i = 0; i <= Simulation.MostTelegrams + 5; i++) { _line.Set(1, "A", 1, Two(i)); _clock.Go(0.001); }
        _news.Clear();
        Go();
        var all = _news.SelectMany(n => n.Telegrams).ToList();
        Assert.Equal((Simulation.MostTelegrams, Simulation.MostTelegrams + 5), (all.Count, all[^1].Value[0] << 8 | all[^1].Value[1]));
        // Nobody has acknowledged them.
        Assert.All(all, t => Assert.Equal((false, false, Service.GroupWrite), (t.IsHeard, t.IsShort, t.Service)));
    }

    [Fact]
    public void What_a_sensor_has_can_be_given_by_hand_and_all_others_cannot()
    {
        _line.Put(1, Loaded(1, new Obj(1, "RT", Temperature, G1), new Obj(2, "W", Temperature, G2)));
        Go();
        var t = Last(1).Things[0];
        Assert.Equal((Look.Values, "CRT", "CW"), (t.Look, t.Objects[0].Flags, t.Objects[1].Flags));
        Assert.Equal((true, false), (t.Objects[0].IsGiven, t.Objects[1].IsGiven));
        _line.Set(1, "A", 1, [0x0C, 0x1A]);
        Go();
        Assert.Equal(("21 °C", "1.1.1>1/1/1=0C1A!"), (Last(1).Things[0].Objects[0].Shown, Said));
    }

    [Fact]
    public void What_is_loaded_is_written_down_when_it_has_come_to_rest()
    {
        _line.Put(1, Loaded(1, new Obj(1, "W", Switch, G1)));
        _line.PressProgrammingButton(1);
        Go();
        _store.Write(1, "T1", new());
        Go(1);
        _line.PressProgrammingButton(1);
        Go(1.5);
        Assert.Equal(VirtualDevice.NoAddress, _store.Read(1, "T1")!.Address);
        Go(1);
        Assert.Equal(0x1101, _store.Read(1, "T1")!.Address);
        // Who closes the window does not wait for that.
        _store.Write(1, "T1", new());
        _line.PressProgrammingButton(1);
        _line.Dispose();
        Assert.Equal(0x1101, _store.Read(1, "T1")!.Address);
    }

    [Fact]
    public void A_device_that_is_deleted_comes_back_as_it_was_and_another_product_is_new()
    {
        var info = Loaded(1, new Obj(1, "W", Switch, G1));
        _line.Put(1, info);
        Go();
        _line.Remove(1);
        _line.Remove(1);
        _news.Clear();
        Go();
        Assert.DoesNotContain(_news, n => n.Devices.Count > 0);
        _line.Put(1, info);
        Go();
        Assert.True(Last(1).IsRunning);
        _line.Put(1, new() { Address = info.Address, Serial = info.Serial, Program = info.Program, Order = "T2", Objects = info.Objects, Parts = info.Parts, Channels = info.Channels });
        Go();
        Assert.Equal((false, VirtualDevice.NoAddress), (Last(1).IsRunning, Last(1).Address));
        // It shows what it will be.
        Assert.Equal(Look.Lamp, Assert.Single(Last(1).Things).Look);
    }

    [Fact]
    public void Somebody_waits_for_a_programming_button_and_it_is_pressed_by_itself()
    {
        _line.Put(1, Loaded(1, new Obj(1, "W", Switch, G1)));
        Go();
        // SixSeven tells whose button it is going to need, and then it asks who is in programming mode.
        _line.Expect(1);
        Go();
        Assert.False(_news[^1].Line.IsAsked);
        _line.Line.Say(new(Me, 0, true, Frame.Pack(Service.AddressRead, 0)), new Bench());
        Go();
        Assert.Equal((true, 1, false), (_news[^1].Line.IsAsked, _news[^1].Line.Asked, Last(1).IsProgramming));
        _line.SetAutomatic(true);
        Go();
        Assert.Equal((false, true, true), (_news[^1].Line.IsAsked, _news[^1].Line.IsAutomatic, Last(1).IsProgramming));
    }

    [Fact]
    public void The_interface_is_told_with_its_port_and_its_clients()
    {
        _line.Open([0x11FE], 0);
        Go();
        Assert.True(_news[^1].Line is { Port: > 0, IsFound: false, Clients: 0, Pace: 1 });
        _line.Dispose();
    }
}
