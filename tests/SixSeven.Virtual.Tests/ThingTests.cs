using static SixSeven.Virtual.Tests.Bench;

namespace SixSeven.Virtual.Tests;

/// <summary>What people see of virtual devices: lamps, blinds and buttons.</summary>
public sealed class ThingTests
{
    private readonly Bench _bench = new();

    private void Go(double seconds) => _bench.Clock.Go(seconds);

    // ------------------------------------------------------------ lamps

    [Fact]
    public void A_lamp_tells_its_state_a_moment_after_each_order_also_when_nothing_has_changed()
    {
        var lamp = _bench.See<Lamp>(new(1, "W", Switch, G1), new(2, "RT", Switch, G2));
        _bench.Write(G1, 1);
        Assert.True(lamp.IsOn);
        Go(1);
        _bench.Write(G1, 1);
        Go(1);
        _bench.Write(G1, 0);
        Assert.False(lamp.IsOn);
        Go(1);
        Assert.Equal(["0.00 1/1/1 01", "0.06 1/1/2 01", "1.00 1/1/1 01", "1.06 1/1/2 01", "2.00 1/1/1 00", "2.06 1/1/2 00"], _bench.Said);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, 10)]
    [InlineData(2, 300)]
    public void The_light_of_a_staircase_goes_out_by_itself(byte chosen, int? seconds)
    {
        var time = new ParameterInfo("A", "Staircase light", 8, 8, new Dictionary<long, string> { [0] = "off", [1] = "10 seconds", [2] = "5 min" });
        var lamp = (Lamp)Assert.Single(_bench.Load([new(1, "W", Switch, G1), new(2, "T", Switch, G2)], [0xFF, chosen], [time]).Things);
        Assert.Equal(seconds, (int?)lamp.OffAfter?.TotalSeconds);
        _bench.Write(G1, 1);
        Go((seconds ?? 1000) - 1);
        // Who presses again gets the whole time again.
        _bench.Write(G1, 1);
        Go((seconds ?? 1000) - 1);
        Assert.True(lamp.IsOn);
        Go(2);
        Assert.Equal(seconds == null, lamp.IsOn);
        Assert.EndsWith(seconds == null ? "1/1/2 01" : "1/1/2 00", _bench.Said[^1]);
    }

    [Fact]
    public void A_lamp_is_dimmed_until_it_is_told_to_stop()
    {
        var lamp = _bench.See<Lamp>(new(1, "W", Switch, G1), new(2, "W", Dim, G2), new(3, "RT", Percent, G3));
        _bench.Write(G2, 0b1101);
        Go(1);
        _bench.Write(G2, 0);
        Go(1);
        Assert.Equal(0.25, lamp.Level, 0.01);
        Assert.Equal(["0.00 1/1/2 0D", "1.00 1/1/2 00", "1.06 1/1/3 40"], _bench.Said);
        // Dimmed down it stays a little on, and nobody has to stop it there.
        _bench.Write(G2, 0b0101);
        Go(10);
        Assert.Equal((true, "1 %"), (lamp.IsOn, lamp.State));
        Assert.EndsWith("1/1/3 03", _bench.Said[^1]);
    }

    [Fact]
    public void A_lamp_that_keeps_to_the_standard_stops_after_its_step()
    {
        var lamp = _bench.See<Lamp>(new(1, "W", Switch, G1), new(2, "W", Dim, G2), new(3, "RT", Percent, G3));
        lamp.GoesOn = false;
        // A quarter of the way, twice.
        _bench.Write(G2, 0b1011);
        Go(2);
        Assert.Equal(0.25, lamp.Level, 0.001);
        _bench.Write(G2, 0b1011);
        Go(2);
        Assert.Equal(0.5, lamp.Level, 0.001);
        Assert.EndsWith("1/1/3 80", _bench.Said[^1]);
    }

    [Fact]
    public void A_level_is_shown_as_it_is_in_the_telegram()
    {
        var lamp = _bench.See<Lamp>(new(1, "W", Switch, G1), new(2, "W", Dim, G2), new(3, "RT", Percent, G3));
        for (var i = 1; i <= 200; i++)
        {
            lamp.Set(i / 200.0);
            Go(1);
            Assert.Equal(lamp.Channel.Objects[^1].Shown, lamp.State);
        }
    }

    // ------------------------------------------------------------ blinds

    [Fact]
    public void The_place_of_a_blind_is_shown_as_it_is_in_the_telegram()
    {
        var blind = _bench.See<Blind>(new(1, "W", UpDown, G1), new(2, "W", Step, G2), new(3, "RT", Percent, G3));
        for (var i = 0; i < 80; i++)
        {
            _bench.Write(G1, 1);
            Go(0.1);
            _bench.Write(G2, 1);
            Go(1);
            Assert.StartsWith(blind.Channel.Objects[^1].Shown, blind.State);
        }
    }

    private Blind WithSlats() => _bench.See<Blind>(new(1, "W", UpDown, G1), new(2, "W", Step, G2), new(3, "RT", Percent, G3), new(4, "W", Percent, G4));

    [Fact]
    public void A_blind_turns_its_slats_first_and_then_goes_down()
    {
        var blind = WithSlats();
        _bench.Write(G1, 1);
        Go(1.5);
        Assert.Equal((0, 1), (blind.Position, blind.Direction));
        Assert.Equal(1, blind.Slats, 0.03);
        Go(8);
        Assert.Equal(0.5, blind.Position, 0.01);
        // While it goes, a step in any direction stops it.
        _bench.Write(G2, 1);
        Go(1);
        Assert.Equal((0.5, 0), (Math.Round(blind.Position, 2), blind.Direction));
        Assert.Equal(["0.00 1/1/1 01", "9.50 1/1/2 01", "9.56 1/1/3 7F"], _bench.Said);
        // When it stands, a step only turns the slats.
        _bench.Write(G2, 0);
        Go(1);
        Assert.Equal((0.5, 0.8), (Math.Round(blind.Position, 2), Math.Round(blind.Slats, 2)));
    }

    [Fact]
    public void At_its_end_a_blind_still_turns_its_slats()
    {
        var blind = WithSlats();
        _bench.Write(G1, 1);
        Go(30);
        Assert.Equal((1, 1, 0), (blind.Position, blind.Slats, blind.Direction));
        for (var i = 0; i < 2; i++) { _bench.Write(G2, 0); Go(1); }
        Assert.Equal((1, 0.6), (blind.Position, Math.Round(blind.Slats, 2)));
        _bench.Write(G1, 1);
        Go(2);
        Assert.Equal((1, 1, 0), (blind.Position, blind.Slats, blind.Direction));
    }

    [Fact]
    public void A_blind_goes_to_where_it_is_told()
    {
        var blind = WithSlats();
        _bench.WriteBytes(G4, 0x80);
        Go(20);
        Assert.Equal((0.5, 1, 0), (Math.Round(blind.Position, 2), blind.Slats, blind.Direction));
        _bench.WriteBytes(G4, 0x40);
        Go(20);
        Assert.Equal((0.25, 0, 0), (Math.Round(blind.Position, 2), blind.Slats, blind.Direction));
        Assert.EndsWith("1/1/3 40", _bench.Said[^1]);
    }

    [Fact]
    public void In_a_faster_house_telegrams_and_people_keep_their_time()
    {
        var blind = WithSlats();
        var button = Assert.IsType<Button>(Assert.Single(_bench.Load([new(1, "T", UpDown, G1), new(2, "T", Step, G2)], address: 0x1103).Things));
        _bench.Line.Pace = 10;
        // A short press is still a short one.
        button.Press(false);
        Go(0.4);
        button.Release();
        Go(1);
        Assert.Equal(0, blind.Position);
        Assert.Equal(["0.40 1/1/2 01", "0.50 1/1/3 00"], _bench.Said);
        _bench.Said.Clear();
        _bench.Write(G1, 1);
        Go(1.8);
        Assert.Equal(1, blind.Position);
        Go(1);
        Assert.Equal(["1.40 1/1/1 01", "3.18 1/1/3 FF"], _bench.Said);
    }

    // ------------------------------------------------------------ buttons

    [Fact]
    public void A_short_press_switches_and_a_long_one_dims()
    {
        var button = _bench.See<Button>(new(1, "T", Switch, G1), new(2, "T", Dim, G2), new(3, "W", Percent, G3));
        button.Press(true);
        Go(0.2);
        Assert.Empty(_bench.Said);
        button.Release();
        Go(0.8);
        button.Press(false);
        Go(2);
        button.Release();
        Go(1);
        Assert.Equal(["0.20 1/1/1 01", "1.50 1/1/2 01", "3.00 1/1/2 00"], _bench.Said);
        // Its light shows what the lamp tells.
        Assert.False(button.IsLit);
        _bench.WriteBytes(G3, 0x80);
        Assert.Equal((true, "50 %"), (button.IsLit, button.State));
    }

    [Fact]
    public void A_button_for_blinds_moves_them_with_a_long_press_and_stops_them_with_a_short_one()
    {
        var button = _bench.See<Button>(new(1, "T", UpDown, G1), new(2, "T", Step, G2));
        button.Press(false);
        Go(1);
        button.Release();
        Go(1);
        button.Press(true);
        button.Release();
        // Nobody can press the other side meanwhile, or release what is not pressed.
        button.Release();
        Assert.Equal(["0.50 1/1/1 01", "2.00 1/1/2 00"], _bench.Said);
    }

    [Fact]
    public void A_button_that_hears_of_the_lamp_too_always_changes_it()
    {
        var button = _bench.See<Button>(new Obj(1, "WT", Switch, G1, G2));
        button.Press(true);
        button.Release();
        Assert.True(button.IsLit);
        // Somebody else has switched it off.
        _bench.Write(G2, 0);
        Assert.False(button.IsLit);
        button.Press(true);
        button.Release();
        button.Press(true);
        button.Release();
        Assert.Equal(["0.00 1/1/1 01", "0.00 1/1/2 00", "0.00 1/1/1 01", "0.00 1/1/1 00"], _bench.Said);
    }

    [Fact]
    public void A_scene_is_called_with_a_short_press_and_kept_with_a_long_one()
    {
        var button = _bench.See<Button>(new Obj(1, "T", Scene, G1));
        button.Scene = 5;
        button.Press(true);
        button.Release();
        button.Press(true);
        Go(1);
        button.Release();
        Assert.Equal(["0.00 1/1/1 04", "0.50 1/1/1 84"], _bench.Said);
    }

    // ------------------------------------------------------------ all others

    [Fact]
    public void What_measures_is_given_its_values_by_hand()
    {
        var values = _bench.See<Values>(new Obj(1, "RT", Temperature, G1));
        values.Set(values.Channel.Objects[0], DataType.OfDouble(21.5));
        Assert.Equal(["0.00 1/1/1 0C33"], _bench.Said);
        Assert.Equal("Object 1 21.5 °C", values.State);
        Assert.Throws<ArgumentException>(() => values.Set(values.Channel.Objects[0], 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5.5)]
    [InlineData(21.52)]
    [InlineData(-273)]
    [InlineData(670433.28)]
    [InlineData(-671088.64)]
    public void Numbers_of_two_bytes_come_back_as_they_were(double value) => Assert.Equal(value, DataType.ToDouble(DataType.OfDouble(value)), Math.Max(0.005, Math.Abs(value) / 2000));

    public static TheoryData<string, string[]> Channels => new()
    {
        { "Lamp", ["1.001 W", "1.001 RT"] },
        { "Lamp", ["1.003 W", "1.001 W", "1.011 RT"] },
        { "Lamp", ["18.001 W", "1.001 W", "5.001 W"] },
        { "Blind", ["1.007 W", "1.008 W"] },
        { "Button", ["1.001 T"] },
        { "Button", ["1.001 WT"] },
        { "Button", ["1.003 W", "1.001 WT"] },
        { "Button", ["1.001 RT", "3.007 RT"] },
        { "Button", ["18.001 T"] },
        // They only tell how something is.
        { "Values", ["1.001 RT"] },
        { "Values", ["17.001 RT"] },
        // A detector, a contact and a valve.
        { "Values", ["1.002 T", "1.003 W"] },
        { "Values", ["1.009 T"] },
        { "Values", ["5.001 T"] },
        // It is told a scene, and tells lamps what to do then.
        { "Values", ["18.001 W", "1.001 T", "5.001 T", "1.001 W", "5.001 W"] },
        { "Values", ["17.001 W"] },
        { "Values", ["9.001 RT", "9.004 RT"] },
    };

    [Theory, MemberData(nameof(Channels))]
    public void The_objects_of_a_channel_tell_what_it_is(string kind, string[] objects) => Assert.Equal(kind, With(objects).GetType().Name);

    /// <summary>The thing with these objects, each with a type and flags as in "1.001 WT".</summary>
    private Thing With(string[] objects) =>
        Assert.Single(_bench.Load([.. objects.Select((o, i) => o.Split('.', ' ') is [var main, var sub, var flags] ? new Obj(i + 1, flags, new(int.Parse(main), int.Parse(sub)), (ushort)(G1 + i)) : throw new FormatException(o))]).Things);

    [Theory]
    [InlineData(true, false, "1.001 T")]
    // One value for each side, and one long press for each side
    [InlineData(true, false, "1.001 WT", "1.001 WT")]
    [InlineData(true, false, "1.001 WT", "3.007 T")]
    [InlineData(true, false, "1.008 T", "1.007 T")]
    [InlineData(true, false, "1.008 T", "18.001 T")]
    // It only changes over.
    [InlineData(false, false, "1.001 WT")]
    [InlineData(false, true, "18.001 T")]
    [InlineData(false, true, "1.001 T", "18.001 T")]
    public void A_button_tells_whether_its_sides_do_something_else(bool hasSides, bool isForScenes, params string[] objects)
    {
        var button = Assert.IsType<Button>(With(objects));
        Assert.Equal((hasSides, isForScenes), (button.HasSides, button.IsForScenes));
    }

    [Fact]
    public void Each_channel_of_a_device_is_a_thing_of_its_own()
    {
        var d = _bench.Load([new(1, "T", Switch, G1), new(2, "W", Switch, G1) { Channel = "B" }, new(3, "W", UpDown, G2) { Channel = "C" }, new(4, "RT", Temperature, G3) { Channel = "D" }]);
        Assert.Equal([typeof(Button), typeof(Lamp), typeof(Blind), typeof(Values)], d.Things.Select(t => t.GetType()));
        // They hear each other, though they are in one device.
        ((Button)d.Things[0]).Press(true);
        Assert.True(((Lamp)d.Things[1]).IsOn);
    }
}
