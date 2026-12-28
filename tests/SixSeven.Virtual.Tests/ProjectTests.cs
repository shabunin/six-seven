using static SixSeven.Virtual.Tests.Bench;

namespace SixSeven.Virtual.Tests;

/// <summary>What a device has to do with its project: before a download, after one, and when the project becomes another one.</summary>
public sealed class ProjectTests
{
    private readonly Bench _bench = new();

    private VirtualDevice New(DeviceInfo info) => new(_bench.Line, info);
    private static string Shown(IEnumerable<Thing> things) => string.Join(", ", things.Select(t => $"{t.GetType().Name} {t.Name}"));

    [Fact]
    public void Before_a_download_it_is_seen_what_the_device_will_be()
    {
        var d = New(Info([new(1, "W", UpDown, G1), new(2, "T", Switch, G2) { Channel = "B" }]));
        Assert.Equal(("", "Blind Channel A, Button Channel B"), (Shown(d.Things), Shown(d.Planned)));
        Assert.Equal([G2], d.Planned[1].Channel.Objects[0].Addresses);
        // It does nothing yet.
        ((Button)d.Planned[1]).Press(true);
        Assert.Empty(_bench.Said);
        _bench.Load(d);
        Assert.Equal("Blind Channel A, Button Channel B", Shown(d.Things));
        ((Button)d.Things[1]).Press(true);
        Assert.Equal(["0.00 1/1/2 01"], _bench.Said);
        // Without the tables nobody knows.
        Assert.Empty(New(new() { Address = 0x1103 }).Planned);
    }

    [Fact]
    public void Names_follow_the_project_at_once_and_all_others_follow_a_download()
    {
        var d = _bench.Load([new(1, "W", Switch, G1), new(2, "W", Switch, G2) { Channel = "B" }]);
        var changes = 0;
        d.Changed += _ => changes++;
        var now = Info([new(1, "W", Switch, G1) { Text = "On and off" }, new(2, "W", UpDown, G2) { Channel = "B", Text = "Up and down" }]);
        now = new() { Name = "Hall", Address = now.Address, Serial = now.Serial, Program = now.Program, Objects = now.Objects, Parts = now.Parts, Channels = new Dictionary<string, ChannelInfo> { ["A"] = new("Ceiling", "Channel A"), ["B"] = new("", "Channel B") } };
        d.Learn(now);
        Assert.Equal((1, "Hall", "Lamp Ceiling, Lamp Channel B"), (changes, d.Info.Name, Shown(d.Things)));
        Assert.Equal(("Ceiling", "Channel A", ""), (d.Things[0].Channel.OwnName, d.Things[0].Channel.Text, d.Things[1].Channel.OwnName));
        // The second object is for something else in the project now, so that name is not for the one that is loaded.
        Assert.Equal(["On and off", "Object 2"], d.Objects.Select(o => o.Text));
        Assert.Equal("Lamp Ceiling, Blind Channel B", Shown(d.Planned));
        // A restart does not make the project true.
        d.Restart();
        Assert.Equal("Lamp Ceiling, Lamp Channel B", Shown(d.Things));
        _bench.Load(d);
        Assert.Equal("Lamp Ceiling, Blind Channel B", Shown(d.Things));
        Assert.Equal(["On and off", "Up and down"], d.Objects.Select(o => o.Text));
    }

    /// <summary>Another device was loaded in its place, and the project has noted the number of that one.</summary>
    [Fact]
    public void The_serial_number_belongs_to_the_device_and_not_to_the_project()
    {
        var d = _bench.Load([new(1, "W", Switch, G1)]);
        var own = d.Serial;
        d.Learn(new() { Address = Device, Order = "T1", Serial = [0, 0xFA, 0, 0, 0, 9] });
        Assert.Equal(own, d.Serial);
        Assert.Empty(_bench.SayToAll(Service.SerialRead, 0, 0xFA, 0, 0, 0, 9));
        Assert.Equal(Device, _bench.SayToAll(Service.SerialRead, own).Single().From);
        Assert.Equal(own, d.Save().Serial);
    }

    [Theory]
    // What it has kept, and what it gets then. What the project has noted belongs to another device, which may be a real one.
    [InlineData("00FA00000007", "00FA00000007")]
    [InlineData("", "00FA00020304")]
    [InlineData("000000000000", "00FA00020304")]
    // No two devices have the same number.
    [InlineData("00FA00000001", "00FA00020304")]
    [InlineData("00FA00000002", "00FA01020304")]
    public void Each_device_has_a_serial_number_of_its_own(string kept, string expected)
    {
        VirtualDevice With(string serial) => new(_bench.Line, new() { Id = 0x020304, Program = [0, 0xFA, 0, 1, 0x10], Serial = [0, 0xFA, 0, 0, 0, 8] }, Convert.FromHexString(serial));
        _ = With("00FA00000001");
        if (kept == "00FA00000002") foreach (var other in new[] { kept, "00FA00020304" }) _ = With(other);
        var d = With(kept);
        Assert.Equal((expected, expected == "00FA00020304"), (Convert.ToHexString(d.Serial), d.HasUsualNumber));
    }

    // ------------------------------------------------------------ whichever button somebody presses

    private static Obj[] Lamp => [new(1, "W", Switch, G1)];
    private static Obj[] Push => [new(1, "T", Switch, G2)];

    /// <summary>A device of a project that nobody has loaded yet.</summary>
    /// <param name="program">The number of its program.</param>
    private VirtualDevice New(int id, string order, Obj[] objects, byte program = 1)
    {
        var info = Info(objects, address: (ushort)(0x1100 + id));
        return New(new() { Id = id, Name = $"Device {id}", Address = info.Address, Order = order, Program = [0, 0xFA, 0, program, 0x10], Objects = info.Objects, Channels = info.Channels, Parts = info.Parts });
    }

    private void Give(VirtualDevice d, int address)
    {
        d.PressProgrammingButton();
        _bench.SayToAll(Service.AddressWrite, Two(address));
        d.PressProgrammingButton();
    }

    private static string Whose(params VirtualDevice[] all) => string.Join(", ", all.Select(d => $"{d.Serial[5]}: {d.Info.Name}{(d.Address == VirtualDevice.NoAddress ? "" : $" at {Address.Individual(d.Address)}")}"));

    /// <summary>Two push buttons of the same kind come out of their boxes, and it does not matter which one is taken for which place.</summary>
    [Fact]
    public void The_device_that_gets_an_address_is_the_one_that_the_project_has_there()
    {
        var (one, two, lamp) = (New(1, "T1", Push), New(2, "T1", [new(1, "T", Switch, G3)]), New(3, "T2", Lamp, program: 2));
        Give(two, 0x1101);
        Assert.Equal("1: Device 2, 2: Device 1 at 1.1.1, 3: Device 3", Whose(one, two, lamp));
        _bench.Load(two);
        Assert.Equal((Difference.None, "Button Channel A"), (two.Differences, Shown(two.Things)));
        Give(one, 0x1102);
        Assert.Equal("1: Device 2 at 1.1.2, 2: Device 1 at 1.1.1, 3: Device 3", Whose(one, two, lamp));
        // It goes back when somebody tells it to do so, by its serial number.
        _bench.SayToAll(Service.SerialWrite, [.. one.Serial, 0x11, 9, 0, 0, 0, 0]);
        _bench.SayToAll(Service.SerialWrite, [.. two.Serial, 0x11, 2, 0, 0, 0, 0]);
        Assert.Equal("1: Device 1 at 1.1.9, 2: Device 2 at 1.1.2, 3: Device 3", Whose(one, two, lamp));
        // It still has what was loaded for the other place.
        Assert.Equal((true, Difference.Groups), (two.IsRunning, two.Differences));
        Assert.Equal((true, true, true), (one.HasUsualNumber, two.HasUsualNumber, lamp.HasUsualNumber));
        Give(one, 0x1102);
        // Now both are at that address, and the first one has not lost its place.
        Assert.Equal("1: Device 1 at 1.1.2, 2: Device 2 at 1.1.2, 3: Device 3", Whose(one, two, lamp));
    }

    [Fact]
    public void When_only_the_project_gets_other_addresses_the_devices_stay_what_they_are_until_somebody_loads_them()
    {
        var (one, two) = (New(1, "T1", Push), New(2, "T1", [new(1, "T", Switch, G3)]));
        foreach (var d in new[] { one, two }) _bench.Load(d);
        DeviceInfo At(VirtualDevice d, ushort address) => new() { Id = d.Info.Id, Name = d.Info.Name, Address = address, Order = d.Info.Order, Program = d.Info.Program, Objects = d.Info.Objects, Channels = d.Info.Channels, Parts = d.Info.Parts };
        one.Learn(At(one, 0x1102));
        two.Learn(At(two, 0x1101));
        Assert.Equal("1: Device 1 at 1.1.1, 2: Device 2 at 1.1.2", Whose(one, two));
        Assert.Equal((Difference.Address, Difference.Address), (one.Differences, two.Differences));
        // Who loads it need not give it an address that it has already.
        _bench.Connect(0x1102);
        _bench.Load(2, [0], 0x1102);
        Assert.Equal("1: Device 1 at 1.1.1, 2: Device 2 at 1.1.2", Whose(one, two));
        _bench.Load(2, [1], 0x1102);
        Assert.Equal("1: Device 2 at 1.1.1, 2: Device 1 at 1.1.2", Whose(one, two));
        Assert.Equal((false, false), (one.HasUsualNumber, two.HasUsualNumber));
        // The first one still has the program that was made for the other place.
        Assert.Equal((true, Difference.Groups), (one.IsRunning, one.Differences));
    }

    /// <summary>A product in another colour has another order number, and the same program. A product can also have several programs.</summary>
    [Theory]
    [InlineData("T9", 1, true)]
    [InlineData("T1", 7, true)]
    [InlineData("T9", 7, false)]
    public void What_can_have_the_program_of_a_place_can_be_there(string order, byte program, bool isLike)
    {
        var (one, other) = (New(1, "T1", Push), New(2, order, Lamp, program));
        Give(other, 0x1101);
        Assert.Equal(isLike ? "1: Device 2, 2: Device 1 at 1.1.1" : "1: Device 1, 2: Device 2 at 1.1.1", Whose(one, other));
        // The program is taken by the same rule.
        _bench.Connect(0x1101);
        _bench.Load(4, [1], 0x1101);
        _bench.Ask(Service.PropertyWrite, 0, [4, 13, 0x10, 1, 0, 0xFA, 0, 1, 0x10], 0x1101);
        Assert.Equal(isLike ? LoadState.Loaded : LoadState.Error, _bench.Load(4, [2], 0x1101));
        Assert.Equal(isLike ? Difference.None : Difference.Address | Difference.Program, other.Differences);
    }

    [Fact]
    public void Another_product_does_not_become_what_the_project_has_there()
    {
        var (one, lamp) = (New(1, "T1", Push), New(3, "T2", Lamp, program: 2));
        Give(lamp, 0x1101);
        Assert.Equal("1: Device 1, 3: Device 3 at 1.1.1", Whose(one, lamp));
        // Nothing works in it, and still it is known that something is wrong.
        Assert.Equal((false, Difference.Address, Difference.None), (lamp.IsRunning, lamp.Differences, one.Differences));
        // Nor does one that comes to an address that a device of its kind has already.
        var two = New(2, "T1", Push);
        Give(two, 0x1102);
        one.PressProgrammingButton();
        Give(two, 0x1102);
        Assert.Equal("1: Device 1 at 1.1.2, 2: Device 2 at 1.1.2", Whose(one, two));
    }

    [Theory]
    // The program of another product, a newer one of its own, one that nobody knows, and none.
    [InlineData("00FA000210", LoadState.Error)]
    [InlineData("00FA000220", LoadState.Error)]
    [InlineData("00FA000120", LoadState.Loaded)]
    [InlineData("00FA000910", LoadState.Loaded)]
    [InlineData("0000000000", LoadState.Loaded)]
    // Two products have this one, and it is one of them.
    [InlineData("00FA000310", LoadState.Loaded)]
    public void The_program_of_another_product_is_not_taken(string program, LoadState expected)
    {
        var d = New(1, "T1", Push);
        foreach (var (order, number) in new[] { ("T2", 2), ("T3", 3), ("T1", 3) }) _ = New(number, order, Lamp, (byte)number);
        Give(d, Device);
        _bench.Connect();
        LoadState Load(byte part, byte[] data, string? what = null)
        {
            _bench.Load(part, [1]);
            _bench.Load(part, [3, 0x0B, 0, 0, .. Two(data.Length), 1, 0]);
            _bench.Ask(Service.MemoryWrite, data.Length, [.. Two(_bench.Place(part)), .. data]);
            if (what != null) _bench.Ask(Service.PropertyWrite, 0, [part, 13, 0x10, 1, .. Convert.FromHexString(what)]);
            return _bench.Load(part, [2]);
        }
        for (byte p = 1; p < 4; p++) Assert.Equal(LoadState.Loaded, Load(p, d.Info.Parts[p].Data));
        Assert.Equal(expected, Load(4, [0], program));
        _bench.Ask(Service.Restart, 0, []);
        Assert.Equal(expected == LoadState.Loaded, d.IsRunning);
        // The right one can be loaded after that.
        _bench.Connect();
        _bench.Load(4, [4]);
        Assert.Equal(LoadState.Loaded, Load(4, [0], "00FA000110"));
        _bench.Ask(Service.Restart, 0, []);
        Assert.True(d.IsRunning);
    }

    public static TheoryData<string, Difference> Changes => new()
    {
        { "nothing", Difference.None },
        { "the address", Difference.Address },
        { "the program", Difference.Program },
        { "the program and the address", Difference.Program | Difference.Address },
        { "a parameter", Difference.Parameters },
        { "a parameter that is unknown", Difference.None },
        { "a link", Difference.Groups },
        { "the first of the links", Difference.Groups },
        { "the order of the other links", Difference.None },
        { "a flag", Difference.Groups },
        { "a flag of an object without links", Difference.None },
        { "an object without links", Difference.None },
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void It_tells_in_what_it_is_otherwise_than_the_project(string what, Difference expected)
    {
        Obj[] objects = [new(1, "W", Percent, G1, G2, G3), new(2, "RT", Percent, G4), new(3, "W", Percent)];
        byte[] memory = [1, 2, 3];
        var d = _bench.Load(objects, memory);
        Assert.Equal(Difference.None, d.Differences);
        var changed = Info(what switch
        {
            "a link" => [objects[0] with { Groups = [G1, G2] }, .. objects[1..]],
            "the first of the links" => [objects[0] with { Groups = [G2, G1, G3] }, .. objects[1..]],
            "the order of the other links" => [objects[0] with { Groups = [G1, G3, G2] }, .. objects[1..]],
            "a flag" => [objects[0], objects[1] with { Flags = "T" }, objects[2]],
            "a flag of an object without links" => [.. objects[..2], objects[2] with { Flags = "RW" }],
            "an object without links" => objects[..2],
            _ => objects,
        }, memory, address: what.EndsWith("the address", StringComparison.Ordinal) ? (ushort)0x1107 : Device);
        var parts = changed.Parts.ToDictionary();
        if (what == "a parameter") parts[4] = new([1, 9, 3]);
        if (what == "a parameter that is unknown") parts[4] = new([1, 9, 3], [true, false, true]);
        d.Learn(new() { Address = changed.Address, Serial = changed.Serial, Program = what.StartsWith("the program", StringComparison.Ordinal) ? [0, 0xFA, 0, 1, 0x11] : changed.Program, Objects = changed.Objects, Parts = parts });
        Assert.Equal((what, expected), (what, d.Differences));
        // One without a program can only have a wrong address.
        _bench.Connect();
        _bench.Load(4, [4]);
        Assert.Equal(expected & Difference.Address, d.Differences);
    }

    [Fact]
    public void An_address_that_the_project_does_not_have_is_told_at_once()
    {
        var d = _bench.Load([new(1, "W", Switch, G1)]);
        Assert.Equal(Difference.None, d.Differences);
        _bench.SayToAll(Service.SerialWrite, [.. d.Serial, 0x11, 9, 0, 0, 0, 0]);
        Assert.Equal((0x1109, Difference.Address), (d.Address, d.Differences));
    }

    [Fact]
    public void What_was_loaded_is_there_again_after_the_power_was_off()
    {
        var time = new ParameterInfo("A", "Staircase light", 8, 8, new Dictionary<long, string> { [1] = "10 seconds" });
        var before = _bench.Load([new(1, "W", Switch, G1), new(2, "T", Switch, G2)], [0, 1], [time, new("A", "Something", 0, 8)]);
        _bench.Connect();
        _bench.Ask(Service.KeyWrite, 0, [0, 1, 2, 3, 4]);
        var kept = before.Save();
        // Only what somebody asks for is kept of the parameters.
        Assert.Equal([time.Name], kept.Parameters.Select(p => p.Name));
        before.Remove();
        // The project has become another one meanwhile.
        var after = New(new() { Address = 0x1107, Serial = before.Info.Serial, Program = before.Info.Program });
        Assert.True(after.Restore(kept));
        Assert.Equal((Device, true, "Lamp Channel A", Difference.Address), (after.Address, after.IsRunning, Shown(after.Things), after.Differences));
        Assert.Equal(TimeSpan.FromSeconds(10), ((Lamp)after.Things[0]).OffAfter);
        _bench.Write(G1, 1);
        Assert.True(((Lamp)after.Things[0]).IsOn);
        // It still has its key.
        _bench.Connect();
        Assert.Equal([3], _bench.Ask(Service.Authorize, 0, [0, 9, 9, 9, 9]));
        // What was kept does not change with the device.
        _bench.Ask(Service.Authorize, 0, [0, 1, 2, 3, 4]);
        _bench.Load(4, [4]);
        Assert.Equal((LoadState.Loaded, 2), (kept.Parts[3].State, kept.Parts[3].Data.Length));
    }

    [Fact]
    public void A_device_that_nobody_has_loaded_can_be_kept_too()
    {
        var after = New(Info([new(1, "W", Switch, G1)]));
        Assert.True(after.Restore(New(after.Info).Save()));
        Assert.Equal((VirtualDevice.NoAddress, false), (after.Address, after.IsRunning));
        _bench.Load(after);
        Assert.Equal("Lamp Channel A", Shown(after.Things));
    }

    [Fact]
    public void A_broken_state_is_not_taken()
    {
        var d = New(Info([new(1, "W", Switch, G1)]));
        var good = d.Save();
        Assert.False(d.Restore(new()));
        Assert.False(d.Restore(new() { Keys = good.Keys, Parts = [.. good.Parts[..4], new(LoadState.Loaded, [], [])] }));
        Assert.False(d.Restore(new() { Keys = good.Keys, Parts = [new(LoadState.Loaded, new byte[5], new byte[0x2001]), .. good.Parts[1..]] }));
        Assert.Equal(VirtualDevice.NoAddress, d.Address);
    }
}
