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

    /// <summary>What stands at a place of the list.</summary>
    private DevicePicture Last(int place) => _news.SelectMany(n => n.Devices).Last(d => d.Place == place);
    private string Said => string.Join(" ", _news.SelectMany(n => n.Telegrams).Select(t => $"{Address.Individual(t.From)}>{Address.Group(t.To)}={Convert.ToHexString(t.Value)}{(t.IsHeard ? "" : "!")}"));

    [Fact]
    public void A_button_is_pressed_and_the_lamp_goes_on()
    {
        _line.Put(Loaded(1, new(1, "T", Switch, G1), new(2, "W", Percent, G3)));
        _line.Put(Loaded(2, new(1, "W", Switch, G1), new(2, "W", Percent, G2), new(3, "RT", Percent, G3)));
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
        _line.Put(info);
        Go();
        Assert.Equal((false, 0xFFFF), (Last(1).IsRunning, Last(1).Address));
        Assert.StartsWith("The state of a device cannot be read: ", Assert.Single(said));
        // It is there once, and can be loaded.
        Assert.Single(_line.Line.Devices);
    }

    [Fact]
    public void News_come_not_more_often_than_they_are_shown()
    {
        _line.Put(Loaded(1, new Obj(1, "W", UpDown, G1)));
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
        _line.Put(Loaded(1, new Obj(1, "RT", Temperature, G1)));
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
        _line.Put(Loaded(1, new Obj(1, "RT", Temperature, G1), new Obj(2, "W", Temperature, G2)));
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
        _line.Put(Loaded(1, new Obj(1, "W", Switch, G1)));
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
        _line.Put(info);
        Go();
        _line.Remove(1);
        _line.Remove(1);
        _news.Clear();
        Go();
        Assert.DoesNotContain(_news, n => n.Devices.Count > 0);
        _line.Put(info);
        Go();
        Assert.True(Last(1).IsRunning);
        _line.Put(new() { Id = 1, Address = info.Address, Program = info.Program, Order = "T2", Objects = info.Objects, Parts = info.Parts, Channels = info.Channels });
        Go();
        Assert.Equal((false, VirtualDevice.NoAddress), (Last(1).IsRunning, Last(1).Address));
        // It is known what it will be, and nothing of that is there yet.
        Assert.Equal((Look.Lamp, false), (Assert.Single(Last(1).Things).Look, Last(1).IsSeen));
    }

    [Fact]
    public void A_programming_button_is_pressed_by_itself_only_when_somebody_wants_that()
    {
        foreach (var id in new[] { 1, 2 }) _line.Put(New(id));
        // SixSeven tells whose button it waits for.
        _line.Expect(1);
        Go();
        Assert.Equal((false, false), (_news[^1].Line.IsAutomatic, Last(1).IsProgramming));
        _line.SetAutomatic(true);
        Go();
        Assert.Equal((true, true), (_news[^1].Line.IsAutomatic, Last(1).IsProgramming));
        // The one that stands at its place may have become another one, and it is not the place that counts.
        Give(1, 2);
        _line.Expect(1);
        Go();
        Assert.Equal((false, true), (Last(1).IsProgramming, Last(2).IsProgramming));
        // It waits no more.
        _line.Expect(null);
        Go();
        Assert.Equal((false, false), (Last(1).IsProgramming, Last(2).IsProgramming));
    }

    /// <summary>Somebody loads a device right after a large project was opened. It is read after some others.</summary>
    [Fact]
    public void A_programming_button_is_pressed_also_when_the_device_comes_later()
    {
        _line.SetAutomatic(true);
        _line.Expect(1);
        Go();
        foreach (var id in new[] { 2, 1 }) _line.Put(New(id));
        Go();
        new Bench(_clock, _line.Line).SayToAll(Service.AddressRead);
        Go();
        Assert.Equal((false, true), (Last(2).IsProgramming, Last(1).IsProgramming));
    }

    // ------------------------------------------------------------ new devices

    /// <summary>What the project tells of a push button that nobody has loaded yet. All of them are of the same product.</summary>
    private static DeviceInfo New(int id) => Info([new(1, "T", Switch, (ushort)(G1 + id))], address: (ushort)(0x1100 + id));

    /// <summary>Somebody presses the button of what stands at a place, and gives it the address of a device of the project.</summary>
    private Bench Give(int place, int id)
    {
        Go();
        if (!Last(place).IsProgramming) _line.PressProgrammingButton(place);
        Go();
        var somebody = new Bench(_clock, _line.Line);
        somebody.SayToAll(Service.AddressWrite, 0x11, (byte)id);
        _line.PressProgrammingButton(place);
        Go();
        return somebody;
    }

    /// <summary>What stands at the first places: which device it is by its serial number, and which one of the project it is now.</summary>
    private string Whose(int count = 2) => string.Join(", ", Enumerable.Range(1, count).Select(Last).Select(p => $"{p.Serial[5]} is {p.Id}{(p.Address == VirtualDevice.NoAddress ? "" : $" at {Address.Individual(p.Address)}")}"));

    /// <summary>The project is opened anew.</summary>
    private void Again(params int[] ids)
    {
        _line.Dispose();
        _news.Clear();
        _line = New();
        foreach (var id in ids) _line.Put(New(id));
        Go();
    }

    [Fact]
    public void Whichever_button_is_pressed_its_device_stays_where_it_stands()
    {
        foreach (var id in new[] { 1, 2, 3 }) _line.Put(New(id));
        Give(2, 1);
        Assert.Equal("1 is 2, 2 is 1 at 1.1.1, 3 is 3", Whose(3));
        // What the project tells goes to the device that it is now.
        var other = New(1);
        _line.Put(new() { Id = 1, Name = "Hall", Address = other.Address, Order = other.Order, Program = other.Program, Objects = other.Objects, Parts = other.Parts });
        Go();
        Assert.Equal(("Test", "Hall"), (_line.Line.Devices.First().Info.Name, _line.Line.Devices.ElementAt(1).Info.Name));
        // The next time each one stands where the project has it. The one that nobody has loaded has its number still, whichever comes first.
        Again(1, 2, 3);
        Assert.Equal("2 is 1 at 1.1.1, 1 is 2, 3 is 3", Whose(3));
        Again(3, 2, 1);
        Assert.Equal("2 is 1 at 1.1.1, 1 is 2, 3 is 3", Whose(3));
    }

    [Fact]
    public void A_device_that_has_changed_its_place_can_be_deleted_and_comes_back()
    {
        foreach (var id in new[] { 1, 2 }) _line.Put(New(id));
        Give(2, 1);
        // The one that nobody has loaded goes. The other one is still there, at the place that the project has still.
        _line.Remove(2);
        Go();
        Assert.Equal("2 is 1 at 1.1.1", Whose(1));
        Assert.Single(_line.Line.Devices);
        _line.Put(New(2));
        Go();
        Assert.Equal("2 is 1 at 1.1.1, 1 is 2", Whose());
        // The same with the one that has an address.
        Give(2, 1);
        Assert.Equal("2 is 1 at 1.1.1, 1 is 2 at 1.1.1", Whose());
        Again(1, 2);
        Give(1, 2);
        Give(2, 1);
        Assert.Equal("2 is 2 at 1.1.2, 1 is 1 at 1.1.1", Whose());
        _line.Remove(1);
        Go();
        _line.Put(New(1));
        Go();
        Assert.Equal("1 is 1 at 1.1.1, 2 is 2 at 1.1.2", Whose());
    }

    /// <summary>The first packages of version 0.0.3, of 28 December 2026, gave a device the number that the project had noted, and did not write it down.</summary>
    [Fact]
    public void What_an_older_version_has_kept_still_has_the_number_that_the_project_knows()
    {
        var bench = new Bench();
        var state = bench.Load([new(1, "T", Switch, G2)], address: 0x1101).Save();
        _store.Write(1, "T1", new() { Address = state.Address, Keys = state.Keys, Parts = state.Parts, Objects = state.Objects, Channels = state.Channels });
        var info = New(1);
        _line.Put(new() { Id = 1, Address = info.Address, Serial = [0, 0xFA, 0, 0, 0, 77], Order = info.Order, Program = info.Program, Objects = info.Objects, Parts = info.Parts });
        // A new one comes with a number of its own, whatever the project says.
        info = New(2);
        _line.Put(new() { Id = 2, Address = info.Address, Serial = [0, 0xFA, 0, 0, 0, 78], Order = info.Order, Program = info.Program, Objects = info.Objects, Parts = info.Parts });
        Go();
        Assert.Equal("77 is 1 at 1.1.1, 2 is 2", Whose());
        Assert.True(Last(1).IsRunning);
    }

    [Fact]
    public void What_people_see_of_a_device_stays_while_it_is_loaded_anew()
    {
        var info = Loaded(1, new Obj(1, "W", Switch, G1));
        _line.Put(info);
        Go();
        var somebody = new Bench(_clock, _line.Line);
        void Is(bool isRunning, bool isSeen, bool isRefused = false)
        {
            Go();
            Assert.Equal((isRunning, isSeen, isRefused, Look.Lamp), (Last(1).IsRunning, Last(1).IsSeen, Last(1).IsRefused, Last(1).Things[0].Look));
        }
        Is(true, true);
        somebody.Connect(0x1101);
        somebody.Load(4, [4], 0x1101);
        Is(false, true);
        somebody.Load(4, [1], 0x1101);
        Is(false, true);
        Assert.Equal(0, Last(1).Percent);
        // It is over, and nothing more has come.
        Go(13);
        Is(false, false);
        somebody.Load(_line.Line.Devices.Single());
        Is(true, true);
        // Nothing is left when somebody unloads it.
        somebody.Connect(0x1101);
        for (byte p = 1; p <= 4; p++) somebody.Load(p, [4], 0x1101);
        Is(false, true);
        somebody.Say(Frame.Control(Transport.Disconnect), 0x1101);
        Is(false, false);
        // It refuses what comes without an announcement.
        somebody.Connect(0x1101);
        somebody.Load(4, [2], 0x1101);
        somebody.Say(Frame.Control(Transport.Disconnect), 0x1101);
        Is(false, false, isRefused: true);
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
