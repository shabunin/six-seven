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
    // What it has kept, what the project knows, and what it gets then.
    [InlineData("00FA00000007", "00FA00000008", "00FA00000007")]
    [InlineData(null, "00FA00000008", "00FA00000008")]
    [InlineData(null, "", "00FA00020304")]
    // No two devices have the same number.
    [InlineData("00FA00000001", "00FA00000008", "00FA00000008")]
    [InlineData("00FA00000001", "00FA00000001", "00FA00020304")]
    [InlineData("00FA00000002", "00FA00000002", "00FA01020304")]
    public void Each_device_has_a_serial_number_of_its_own(string? kept, string known, string expected)
    {
        DeviceInfo Known(string serial) => new() { Id = 0x020304, Program = [0, 0xFA, 0, 1, 0x10], Serial = Convert.FromHexString(serial) };
        _ = New(Known("00FA00000001"));
        if (kept == "00FA00000002") foreach (var other in new[] { kept, "00FA00020304" }) _ = New(Known(other));
        var d = new VirtualDevice(_bench.Line, Known(known), kept == null ? null : Convert.FromHexString(kept));
        Assert.Equal(expected, Convert.ToHexString(d.Serial));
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
        // One that has nothing is not compared.
        _bench.Connect();
        _bench.Load(4, [4]);
        Assert.Equal(Difference.None, d.Differences);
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
