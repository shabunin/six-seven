using static SixSeven.Virtual.Tests.Bench;

namespace SixSeven.Virtual.Tests;

/// <summary>What a virtual device says and does on the line, whatever its program is for.</summary>
public sealed class DeviceTests
{
    private readonly Bench _bench = new();

    private void Go(double seconds) => _bench.Clock.Go(seconds);
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static string Hex(byte[]? data) => data == null ? "nothing" : BitConverter.ToString(data).Replace('-', ' ');

    // ------------------------------------------------------------ groups

    [Fact]
    public void An_object_does_only_what_its_flags_allow()
    {
        var d = _bench.Load([new(1, "RW", Percent, G1), new(2, "W", Percent, G2), new(3, "RT", Percent, G3), new(4, "U", Percent, G4)]);
        string Values() => string.Join(" ", d.Objects.Select(o => o.Value[0]));
        _bench.WriteBytes(G1, 10);
        _bench.WriteBytes(G2, 20);
        _bench.WriteBytes(G3, 30);
        _bench.WriteBytes(G4, 40);
        Assert.Equal("10 20 0 0", Values());
        foreach (var g in new[] { G1, G2, G3, G4 }) _bench.AnswerBytes(g, 50);
        Assert.Equal("10 20 0 50", Values());
        _bench.Said.Clear();
        foreach (var g in new[] { G1, G2, G3, G4 }) _bench.Read(g);
        Assert.Equal(["0.00 1/1/1 ?", "0.00 1/1/1 = 0A", "0.00 1/1/2 ?", "0.00 1/1/3 ?", "0.00 1/1/3 = 00", "0.00 1/1/4 ?"], _bench.Said);
        // Only one that sends does so when the device gives it a value.
        _bench.Said.Clear();
        foreach (var o in d.Objects) o.Send(60);
        Assert.Equal(["0.00 1/1/3 3C"], _bench.Said);
    }

    [Fact]
    public void An_object_without_a_group_address_is_quiet()
    {
        var d = _bench.Load([new(1, "RWTIU", Percent), new(2, "W", Percent, G1)]);
        d.Objects.First().Send(1);
        Assert.Empty(_bench.Said);
    }

    [Fact]
    public void An_object_sends_to_its_first_group_address_and_hears_all()
    {
        var d = _bench.Load([new(1, "WT", Percent, G2, G1)]);
        d.Objects.Single().Send(1);
        Assert.Equal(["0.00 1/1/2 01"], _bench.Said);
        _bench.WriteBytes(G1, 5);
        Assert.Equal("Object 1: 2 %", d.Objects.Single().ToString()[2..]);
    }

    [Fact]
    public void A_value_of_another_size_is_not_taken()
    {
        var d = _bench.Load([new(1, "W", Percent, G1), new(2, "W", Switch, G2)]);
        _bench.WriteBytes(G1, 1, 2);
        _bench.Write(G1, 1);
        _bench.WriteBytes(G2, 1);
        Assert.All(d.Objects, o => Assert.Equal([0], o.Value));
    }

    [Fact]
    public void A_device_asks_for_values_when_it_starts()
    {
        var d = _bench.Load([new(1, "WIU", Percent, G1), new(2, "W", Percent, G2)]);
        Assert.Equal(["0.00 1/1/1 ?"], _bench.Said);
        _bench.AnswerBytes(G1, 7);
        Assert.Equal([7], d.Objects.First().Value);
        // After a restart it has forgotten what it had, and asks again.
        d.Restart();
        Assert.Equal([0], d.Objects.First().Value);
        Assert.Equal("0.00 1/1/1 ?", _bench.Said[^1]);
    }

    [Fact]
    public void While_something_is_loaded_the_program_stands_still()
    {
        var d = _bench.Load([new(1, "RW", Percent, G1)]);
        var changes = 0;
        d.Changed += _ => changes++;
        _bench.Connect();
        Assert.Equal(LoadState.Loading, _bench.Load(4, [1]));
        Assert.Equal((false, 1), (d.IsRunning, changes));
        _bench.Read(G1);
        Assert.Equal(["0.00 1/1/1 ?"], _bench.Said);
        // It goes on only after a restart.
        Assert.Equal(LoadState.Loaded, _bench.Load(4, [2]));
        Assert.False(d.IsRunning);
        _bench.Ask(Service.Restart, 0, []);
        Assert.True(d.IsRunning);
    }

    // ------------------------------------------------------------ a connection

    [Fact]
    public void What_comes_twice_is_done_once()
    {
        _bench.Load([new(1, "W", Percent, G1)]);
        _bench.Connect();
        var question = Frame.Numbered(Frame.Pack(Service.DescriptorRead, 0), 0);
        Assert.Equal([Transport.Ack, Transport.Numbered], _bench.Say(question).Select(f => f.Transport));
        // The acknowledgement was lost, so it says that once more, but does nothing.
        Assert.Equal([Transport.Ack], _bench.Say(question).Select(f => f.Transport));
        // One that is out of order is refused.
        Assert.Equal((Transport.Nak, 5), _bench.Say(Frame.Numbered(Frame.Pack(Service.DescriptorRead, 0), 5)).Select(f => (f.Transport, f.Number)).Single());
    }

    [Fact]
    public void An_answer_that_nobody_acknowledges_is_said_four_times()
    {
        _bench.Load([new(1, "W", Percent, G1)]);
        _bench.Connect();
        _bench.Acknowledges = false;
        Assert.NotNull(_bench.Ask(Service.DescriptorRead, 0, []));
        Go(8.9);
        Assert.Equal([Transport.Numbered, Transport.Numbered], _bench.Heard().Select(f => f.Transport));
        Go(10);
        Assert.Equal([Transport.Numbered, Transport.Disconnect], _bench.Heard().Select(f => f.Transport));
    }

    [Fact]
    public void A_device_talks_with_one_only_and_not_for_ever()
    {
        _bench.Load([new(1, "W", Percent, G1)]);
        _bench.Connect();
        var other = new Listener();
        _bench.Line.Add(other);
        _bench.Line.Say(new(0x11FD, Device, false, Frame.Control(Transport.Connect)), other);
        Assert.Equal(Transport.Disconnect, Assert.Single(other.Heard, f => f.To == 0x11FD).Transport);
        Assert.NotNull(_bench.Ask(Service.DescriptorRead, 0, []));
        // Who says nothing for six seconds has gone.
        _bench.Heard();
        Go(5.9);
        Assert.Empty(_bench.Heard());
        Go(0.2);
        Assert.Equal(Transport.Disconnect, Assert.Single(_bench.Heard()).Transport);
        Assert.Null(_bench.Ask(Service.DescriptorRead, 0, []));
        other.Heard.Clear();
        _bench.Line.Say(new(0x11FD, Device, false, Frame.Control(Transport.Connect)), other);
        Assert.Empty(other.Heard);
    }

    private sealed class Listener : IOnTheLine
    {
        public List<Frame> Heard { get; } = [];
        public bool IsMeant(Frame f) => !f.IsGroup && f.To == 0x11FD;
        public void Hear(Frame f) => Heard.Add(f);
    }

    // ------------------------------------------------------------ what it lets others do

    [Fact]
    public void Where_a_key_was_given_nobody_writes_without_it()
    {
        var d = _bench.Load([new(1, "W", Percent, G1)]);
        // The answer to a write is what it has then, and without a value when it was refused.
        bool IsTaken(byte[]? answer) => answer?.Length > 4;
        byte[] light = [0, 54, 0x10, 1, 0];
        _bench.Connect();
        Assert.True(IsTaken(_bench.Ask(Service.PropertyWrite, 0, light)));
        foreach (byte level in new byte[] { 2, 1, 0 }) Assert.Equal($"{level:X2}", Hex(_bench.Ask(Service.KeyWrite, 0, [level, 1, 2, 3, 4])));
        _bench.Connect();
        Assert.False(IsTaken(_bench.Ask(Service.PropertyWrite, 0, light)));
        Assert.Equal([3], _bench.Ask(Service.Authorize, 0, [0, 9, 9, 9, 9]));
        Assert.False(IsTaken(_bench.Ask(Service.PropertyWrite, 0, light)));
        // Nor can such a one give a key.
        Assert.Equal([0xFF], _bench.Ask(Service.KeyWrite, 0, [1, 9, 9, 9, 9]));
        // Everybody may read.
        Assert.NotNull(_bench.Ask(Service.PropertyRead, 0, [0, 11, 0x10, 1]));
        Assert.Equal([0], _bench.Ask(Service.Authorize, 0, [0, 1, 2, 3, 4]));
        Assert.True(IsTaken(_bench.Ask(Service.PropertyWrite, 0, light)));
        // What is allowed in the connection is not allowed beside it.
        Assert.False(IsTaken(_bench.Say(Frame.Pack(Service.PropertyWrite, 0, 0, 54, 0x10, 1, 1)).Single(f => f.Transport == Transport.Data).Data));
        Assert.False(d.IsProgramming);
        Assert.True(IsTaken(_bench.Ask(Service.PropertyWrite, 0, light)));
    }

    [Fact]
    public void Only_what_is_being_loaded_can_be_written()
    {
        _bench.Load([new(1, "W", Percent, G1)], [1, 2, 3, 4]);
        _bench.Connect();
        var place = _bench.Place(4);
        byte[] At(int at, params byte[] data) => [.. Two(at), .. data];
        Assert.Equal(At(place + 1, 2, 3), _bench.Ask(Service.MemoryRead, 2, At(place + 1)));
        // An answer without data is a refusal.
        Assert.Equal(At(place), _bench.Ask(Service.MemoryWrite, 1, At(place, 9)));
        Assert.Equal(LoadState.Loading, _bench.Load(4, [1]));
        Assert.Equal(At(place, 9), _bench.Ask(Service.MemoryWrite, 1, At(place, 9)));
        Assert.Equal(At(place + 3), _bench.Ask(Service.MemoryWrite, 2, At(place + 3, 9, 9)));
        Assert.Equal(At(0x20), _bench.Ask(Service.MemoryRead, 1, At(0x20)));
        // More than there is room for is an error, and only unloading helps then.
        Assert.Equal(LoadState.Error, _bench.Load(4, [3, 0x0B, 0, 0x70, 0, 1, 0, 0]));
        Assert.Equal(LoadState.Error, _bench.Load(4, [1]));
        Assert.Equal(LoadState.Unloaded, _bench.Load(4, [4]));
        Assert.Equal(LoadState.Loading, _bench.Load(4, [1]));
    }

    [Fact]
    public void What_was_in_the_memory_is_still_there_until_something_else_is_written()
    {
        var d = _bench.Load([new(1, "W", Percent, G1)], [1, 2, 3, 4]);
        _bench.Connect();
        var place = _bench.Place(4);
        string Now() => Hex(_bench.Ask(Service.MemoryRead, 4, Two(place))![2..]);
        void Give(int size, byte fills, byte with = 0) { _bench.Load(4, [4]); _bench.Load(4, [1]); _bench.Load(4, [3, 0x0B, 0, 0, .. Two(size), fills, with]); }
        // A download of the parameters counts on that: it asks for the same room again, and writes nothing else.
        Give(4, 0);
        Assert.Equal("01 02 03 04", Now());
        // Some programs begin anew in the middle of it.
        _bench.Ask(Service.Restart, 1, [4, 0]);
        Go(1);
        _bench.Connect();
        Assert.Equal((LoadState.Loading, "01 02 03 04"), (d.State(4), Now()));
        // Whoever wants to have it filled says so.
        Give(4, 1, 0xAA);
        Assert.Equal("AA AA AA AA", Now());
        // As it came out of the box it has nothing.
        _bench.Ask(Service.Restart, 1, [7, 0]);
        Go(1);
        _bench.Connect();
        Give(4, 0);
        Assert.Equal("00 00 00 00", Now());
    }

    [Fact]
    public void A_large_program_lies_where_other_services_reach_it()
    {
        var d = _bench.Load([new(1, "W", Percent, G1)]);
        _bench.Connect();
        _bench.Load(4, [1]);
        // 70000 bytes are too many for the place that others get.
        Assert.Equal(LoadState.Loading, _bench.Load(4, [3, 0x0B, 0, 1, 0x11, 0x70, 1, 0xAA]));
        Assert.Equal("04 07 10 01 00 10 00 00", Hex(_bench.Ask(Service.PropertyRead, 0, [4, 7, 0x10, 1])));
        // The last three bytes. An answer begins with 0 when it went well, and then has the place.
        Assert.Equal("00 11 11 6D", Hex(_bench.Ask(Service.FarMemoryWrite, 0, Hex("03 11 11 6D 01 02 03"))));
        Assert.Equal("00 11 11 6C AA 01 02 03", Hex(_bench.Ask(Service.FarMemoryRead, 0, Hex("04 11 11 6C"))));
        Assert.Equal("F1 11 11 6E", Hex(_bench.Ask(Service.FarMemoryWrite, 0, Hex("03 11 11 6E 01 02 03"))));
        Assert.Equal("F1 11 11 6E", Hex(_bench.Ask(Service.FarMemoryRead, 0, Hex("03 11 11 6E"))));
        Assert.Equal(LoadState.Loaded, _bench.Load(4, [2]));
        Assert.Equal("F1 11 11 6D", Hex(_bench.Ask(Service.FarMemoryWrite, 0, Hex("01 11 11 6D 09"))));
        _bench.Ask(Service.Restart, 0, []);
        Assert.True(d.IsRunning);
        // Whoever wants to can reach what is near this way too.
        _bench.Connect();
        Assert.Equal($"00 00 {Hex(Two(_bench.Place(1)))} 00 01 09 01", Hex(_bench.Ask(Service.FarMemoryRead, 0, [4, 0, .. Two(_bench.Place(1))])));
    }

    [Fact]
    public void It_tells_how_far_a_download_is()
    {
        var d = _bench.Load([new(1, "W", Percent, G1)], new byte[4]);
        var seen = new List<int?>();
        d.Changed += _ => seen.Add(d.Percent);
        // To be connected is not yet to be loaded.
        _bench.Connect();
        Assert.Null(d.Percent);
        // Who loads it asks for all the room first, and then writes.
        for (byte p = 1; p <= 4; p++) _bench.Load(p, [4]);
        Assert.Null(d.Percent);
        for (byte p = 1; p <= 4; p++) { _bench.Load(p, [1]); _bench.Load(p, [3, 0x0B, 0, 0, 0, 100, 1, 0]); }
        Assert.Equal(0, d.Percent);
        void Write(byte part, int at, int count) => _bench.Ask(Service.MemoryWrite, count, [.. Two(_bench.Place(part) + at), .. new byte[count]]);
        Write(4, 0, 40);
        Assert.Equal(10, d.Percent);
        // What is not written there was the same already.
        Write(4, 80, 20);
        Assert.Equal(25, d.Percent);
        for (byte p = 4; p >= 2; p--) _bench.Load(p, [2]);
        Assert.Equal(75, d.Percent);
        // Without a connection nobody loads it. Whoever comes back goes on.
        _bench.Say(Frame.Control(Transport.Disconnect));
        Assert.Null(d.Percent);
        _bench.Connect();
        Assert.Equal(75, d.Percent);
        // It is over only when the program begins.
        _bench.Load(1, [2]);
        Assert.Equal((99, false), (d.Percent, d.IsRunning));
        _bench.Ask(Service.Restart, 0, []);
        Assert.Equal((null, true), (d.Percent, d.IsRunning));
        Assert.Equal([null, 0, 10, 25, 50, 75, null, 75, 99, null, null], seen);
    }

    /// <summary>What people see of a device does not go away in the middle of a download, and does not come back when somebody only asks it something.</summary>
    [Fact]
    public void It_tells_whether_a_download_goes_on()
    {
        var d = _bench.Load([new(1, "W", Percent, G1)]);
        void Go(double seconds) => _bench.Clock.Go(seconds);
        var seen = 0;
        d.Changed += _ => seen++;
        _bench.Connect();
        _bench.Place(4);
        Assert.False(d.IsBeingLoaded);
        // It begins with taking out what there is.
        _bench.Load(4, [4]);
        Assert.Equal((true, 1), (d.IsBeingLoaded, seen));
        _bench.Load(4, [1]);
        // Whoever loads it may have to come back.
        _bench.Say(Frame.Control(Transport.Disconnect));
        Go(5);
        Assert.True(d.IsBeingLoaded);
        _bench.Connect();
        Go(5);
        Assert.Equal((true, 0), (d.IsBeingLoaded, d.Percent));
        // Nobody has come back, and who only looks at it a while later loads nothing.
        _bench.Say(Frame.Control(Transport.Disconnect));
        seen = 0;
        Go(6);
        Assert.Equal((false, 1), (d.IsBeingLoaded, seen));
        _bench.Connect();
        Assert.Equal((false, null, LoadState.Loading), (d.IsBeingLoaded, d.Percent, d.State(4)));
        // When all is taken out of it, nothing comes after that.
        for (byte p = 1; p <= 4; p++) _bench.Load(p, [4]);
        Assert.True(d.IsBeingLoaded);
        _bench.Say(Frame.Control(Transport.Disconnect));
        Assert.False(d.IsBeingLoaded);
        // And when the program works, it is over too.
        _bench.Load(d);
        Assert.Equal((false, true), (d.IsBeingLoaded, d.IsRunning));
        // One that is taken off the line in the middle of it says nothing any more.
        _bench.Connect();
        _bench.Load(4, [4]);
        d.Remove();
        seen = 0;
        Go(10);
        Assert.Equal(0, seen);
    }

    [Fact]
    public void A_device_gets_its_address_by_its_button_or_by_its_serial_number()
    {
        var d = new VirtualDevice(_bench.Line, new() { Serial = Hex("00FA 0000 0007") });
        Assert.Empty(_bench.SayToAll(Service.AddressRead));
        Assert.Empty(_bench.SayToAll(Service.AddressWrite, 0x11, 7));
        d.PressProgrammingButton();
        Assert.Equal(VirtualDevice.NoAddress, _bench.SayToAll(Service.AddressRead).Single().From);
        // Whose button was pressed? It is asked for its serial number, and only the light has to be on for that.
        Assert.Equal("00 00 00 B0 01 00 FA 00 00 00 07", Hex(_bench.SayToAll(Service.SystemParameterRead, 0, 0, 0, 0xB0, 1).Single().Data));
        _bench.SayToAll(Service.AddressWrite, 0x11, 7);
        Assert.Equal(0x1107, _bench.SayToAll(Service.AddressRead).Single().From);
        d.PressProgrammingButton();
        Assert.Empty(_bench.SayToAll(Service.SystemParameterRead, 0, 0, 0, 0xB0, 1));
        Assert.Equal((0x1107, "00 FA 00 00 00 07 00 00 00 00"), _bench.SayToAll(Service.SerialRead, Hex("00FA 0000 0007")).Select(f => (f.From, Hex(f.Data))).Single());
        Assert.Empty(_bench.SayToAll(Service.SerialRead, Hex("00FA 0000 0008")));
        _bench.SayToAll(Service.SerialWrite, Hex("00FA 0000 0008 1109 00000000"));
        Assert.Equal(0x1107, d.Address);
        _bench.SayToAll(Service.SerialWrite, Hex("00FA 0000 0007 1109 00000000"));
        Assert.Equal(0x1109, d.Address);
    }

    [Theory]
    [InlineData("the serial number", "00 0B 10 01", "00 0B 10 01 00 FA 00 00 00 02")]
    [InlineData("its manufacturer", "00 0C 10 01", "00 0C 10 01 00 FA")]
    [InlineData("the order number", "00 0F 10 01", "00 0F 10 01 54 31 00 00 00 00 00 00 00 00")]
    [InlineData("how long telegrams may be", "00 38 10 01", "00 38 10 01 00 FE")]
    [InlineData("how many elements there are", "00 0B 10 00", "00 0B 10 00 00 01")]
    [InlineData("the kind of an object", "03 01 10 01", "03 01 10 01 00 09")]
    [InlineData("whether something is loaded", "04 05 10 01", "04 05 10 01 01")]
    [InlineData("its program", "04 0D 10 01", "04 0D 10 01 00 FA 00 01 10")]
    [InlineData("two group addresses", "01 17 20 01", "01 17 20 01 09 01 09 02")]
    [InlineData("one more than there are", "01 17 20 02", "01 17 00 02")]
    [InlineData("a property that is not there", "00 C8 10 01", "00 C8 00 01")]
    [InlineData("an object that is not there", "09 01 10 01", "09 01 00 01")]
    public void It_tells_what_it_is(string what, string question, string answer)
    {
        _bench.Load([new(1, "W", Percent, G1, G2)]);
        _bench.Connect();
        Assert.Equal((what, answer), (what, Hex(_bench.Ask(Service.PropertyRead, 0, Hex(question)))));
    }

    [Fact]
    public void It_tells_what_it_was_expected_to_tell()
    {
        // A program looks at some properties before it lets itself be loaded. Whatever they are, this device is the right one.
        _ = new VirtualDevice(_bench.Line, new() { Serial = Hex("00FA 0000 0007"), Expected = new Dictionary<(int, int), byte[]> { [(0, 78)] = Hex("0000 0000 0154"), [(0, 201)] = [7] } });
        _bench.SayToAll(Service.SerialWrite, Hex("00FA 0000 0007 1102 00000000"));
        _bench.Connect();
        Assert.Equal("00 4E 10 01 00 00 00 00 01 54", Hex(_bench.Ask(Service.PropertyRead, 0, [0, 78, 0x10, 1])));
        Assert.Equal("00 C9 10 01 07", Hex(_bench.Ask(Service.PropertyRead, 0, [0, 201, 0x10, 1])));
    }

    [Fact]
    public void It_describes_its_properties()
    {
        _bench.Load([new(1, "W", Percent, G1)]);
        _bench.Connect();
        // By the number of the property, and by its place among those of the object. The type has a mark when it can be written.
        Assert.Equal("04 05 01 80 00 01 32", Hex(_bench.Ask(Service.DescriptionRead, 0, [4, 5, 0])));
        Assert.Equal("04 05 01 80 00 01 32", Hex(_bench.Ask(Service.DescriptionRead, 0, [4, 0, 1])));
        // How many links there can be, and not how many there are.
        Assert.Equal("02 17 03 14 0F FF 32", Hex(_bench.Ask(Service.DescriptionRead, 0, [2, 23, 0])));
        Assert.Equal("04 C8 00 00 00 00 00", Hex(_bench.Ask(Service.DescriptionRead, 0, [4, 200, 0])));
    }

    [Theory]
    [InlineData(1, true, true, true)]
    [InlineData(2, false, false, false)]
    [InlineData(3, false, true, true)]
    [InlineData(4, true, true, false)]
    [InlineData(7, true, false, false)]
    public void A_reset_takes_what_it_is_for(byte what, bool hasAddress, bool isLoaded, bool hasParameters)
    {
        var d = _bench.Load([new(1, "W", Percent, G1)], [0xAB]);
        _bench.Connect();
        var place = _bench.Place(4);
        Assert.Equal("00 00 00", Hex(_bench.Ask(Service.Restart, 1, [what, 0])));
        Go(0.1);
        Assert.Equal((hasAddress, isLoaded), (d.Address != VirtualDevice.NoAddress, d.IsRunning));
        if (!hasAddress) _bench.SayToAll(Service.SerialWrite, [.. d.Serial, .. Two(Device), 0, 0, 0, 0]);
        _bench.Connect();
        Assert.Equal(hasParameters ? "AB" : isLoaded ? "00" : "", Hex([.. _bench.Ask(Service.MemoryRead, 1, Two(place))!.Skip(2)]));
    }

    [Fact]
    public void A_reset_that_it_does_not_know_does_nothing()
    {
        var d = _bench.Load([new(1, "W", Percent, G1)]);
        _bench.Connect();
        Assert.Equal("02 00 00", Hex(_bench.Ask(Service.Restart, 1, [99, 0])));
        Go(0.1);
        Assert.True(d.IsRunning);
    }
}
