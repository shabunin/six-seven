namespace SixSeven.Virtual.Tests;

/// <summary>Programming buttons are pressed without anybody, when it is known which one is meant.</summary>
public sealed class AutomaticButtonTests
{
    private const ushort Other = 0x11FD;
    private readonly Bench _bench = new();
    private readonly VirtualDevice _one, _two;
    private readonly AutomaticButton _button;

    public AutomaticButtonTests()
    {
        (_one, _two) = (New(1), New(2));
        _button = new(_bench.Line) { IsOn = true };
    }

    private VirtualDevice New(byte n) => new(_bench.Line, new() { Name = $"Device {n}", Address = (ushort)(0x1100 | n) }, [0, 0xFA, 0, 0, 0, n]);
    private string Lit => string.Join(", ", new[] { _one, _two }.Where(d => d.IsProgramming).Select(d => d.Info.Name));
    private void Go(double seconds) => _bench.Clock.Go(seconds);
    /// <summary>Asks who is in programming mode.</summary>
    /// <returns>How many answer.</returns>
    private int Ask(ushort by = Bench.Me)
    {
        _bench.Heard();
        _bench.Line.Say(new(by, 0, true, Frame.Pack(Service.AddressRead, 0)), _bench);
        return _bench.Heard().Count;
    }
    /// <summary>Looks whether somebody has this address, as programs do before they give it away.</summary>
    private void Look(ushort address, ushort by = Bench.Me) => _bench.Line.Say(new(by, address, false, Frame.Control(Transport.Connect)), _bench);
    /// <summary>The same, when somebody has it. It is asked what kind of device it is, and the connection stays open.</summary>
    private void LookAt(ushort address)
    {
        _bench.Connect(address);
        Assert.NotNull(_bench.Ask(Service.DescriptorRead, 0, [], address));
    }
    private void HangUp(ushort address) => _bench.Say(Frame.Control(Transport.Disconnect), address);
    /// <summary>Switches the light of a device on or off over the line, and hangs up.</summary>
    private void Switch(ushort address, bool isOn)
    {
        LookAt(address);
        Assert.NotNull(_bench.Ask(Service.PropertyWrite, 0, [0, 54, 0x10, 1, (byte)(isOn ? 1 : 0)], address));
        Assert.NotNull(_bench.Ask(Service.PropertyRead, 0, [0, 54, 0x10, 1], address));
        HangUp(address);
    }
    /// <summary>Reads the serial number of a device, as the first thing of a download.</summary>
    private void Begin(ushort address)
    {
        LookAt(address);
        Assert.NotNull(_bench.Ask(Service.PropertyRead, 0, [0, 11, 0x10, 1], address));
    }
    /// <summary>Another program says something to a device.</summary>
    private void Say(ushort address, byte[] content) => _bench.Line.Say(new(Other, address, false, content), _bench);
    /// <summary>Gives a device the address that the project has for it, or another one.</summary>
    private void Move(VirtualDevice d, ushort? to = null) => _bench.SayToAll(Service.SerialWrite, [.. d.Serial, (byte)((to ?? d.Info.Address) >> 8), (byte)(to ?? d.Info.Address), 0, 0, 0, 0]);

    [Fact]
    public void Who_was_looked_for_before_the_question_is_the_one()
    {
        Look(0x1102);
        Assert.Equal("", Lit);
        // It is pressed so soon that the first question gets its answer.
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        _bench.SayToAll(Service.AddressWrite, 0x11, 2);
        _two.Restart();
        // Whether it has worked is asked too, and that is no reason to press it again.
        Assert.Equal((0, ""), (Ask(), Lit));
        // The next one in the same queue. Nobody has that address, and the connection may be closed before the question.
        Look(0x1101);
        HangUp(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }

    /// <summary>ETS asks once more whether the address has arrived. Others go on with the next device at once.</summary>
    [Fact]
    public void The_next_device_is_known_also_when_nobody_has_asked_in_between()
    {
        Look(0x1101);
        Ask();
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        _one.Restart();
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    [Fact]
    public void Nothing_is_pressed_when_it_is_not_known_which_one_is_meant()
    {
        Ask();
        Go(3);
        Ask();
        Assert.Equal("", Lit);
        Go(6);
        // Somebody has looked for this one long ago.
        Look(0x1102);
        Go(6);
        Ask();
        Assert.Equal("", Lit);
    }

    /// <summary>ETS wants the button also of a device that has its address already. It looks who is there, and asks before it hangs up.</summary>
    [Fact]
    public void One_that_has_its_address_is_known_while_somebody_is_connected_with_it()
    {
        Move(_one);
        Move(_two);
        // It hangs up with the one before, and somebody else hangs up with this one.
        LookAt(0x1102);
        LookAt(0x1101);
        HangUp(0x1102);
        Say(0x1101, Frame.Control(Transport.Disconnect));
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        HangUp(0x1101);
        // It gets no other address, and is loaded at once. Then comes the next one of the queue.
        Go(3);
        Begin(0x1101);
        _one.Restart();
        HangUp(0x1101);
        LookAt(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>Somebody can be at work with one device, and look for the address of another one.</summary>
    [Fact]
    public void Of_two_the_one_that_nobody_has_is_the_one()
    {
        Move(_one);
        LookAt(0x1101);
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>One that has its address gets no other one, so nothing but the download tells that nobody waits for its button any more.</summary>
    /// <param name="watches">Who shows meanwhile which devices are in programming mode, and asks for that all the time.</param>
    [Theory, InlineData(Other), InlineData(Bench.Me)]
    public void One_that_has_its_address_is_pressed_only_once(ushort watches)
    {
        Move(_one);
        Move(_two);
        LookAt(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        HangUp(0x1101);
        Go(1.5);
        Assert.Equal((1, "Device 1"), (Ask(watches), Lit));
        Go(1.5);
        Begin(0x1101);
        _one.Restart();
        HangUp(0x1101);
        Go(1.5);
        Assert.Equal((0, ""), (Ask(watches), Lit));
        Go(2);
        LookAt(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>Only the one who waits can go on, and only with the device that has answered.</summary>
    [Fact]
    public void Somebody_waits_until_the_download_goes_on()
    {
        Move(_one);
        Move(_two);
        // A person presses one more button. So two answer, and the question comes again.
        void GoesOnWaiting()
        {
            _two.PressProgrammingButton();
            Go(3);
            Assert.Equal((1, "Device 1"), (Ask(), Lit));
        }
        LookAt(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        HangUp(0x1101);
        // Another program reads something of the same device.
        Say(0x1101, Frame.Control(Transport.Connect));
        Say(0x1101, Frame.Numbered(Frame.Pack(Service.PropertyRead, 0, 0, 11, 0x10, 1), 0));
        Say(0x1101, Frame.Control(Transport.Disconnect));
        GoesOnWaiting();
        // The same one reads something of another device.
        Begin(0x1102);
        HangUp(0x1102);
        GoesOnWaiting();
        // It reads something of this one, but nobody has pressed the button yet.
        Go(20);
        _button.IsOn = false;
        _button.Expect(_one);
        Ask();
        Begin(0x1101);
        _button.IsOn = true;
        Assert.Equal("Device 1", Lit);
    }

    /// <summary>Programs are connected with devices for many reasons, and most of them have nothing to do with a button.</summary>
    [Fact]
    public void One_that_has_its_address_is_not_known_by_anything_else()
    {
        void IsNotKnown() { Assert.Equal((0, ""), (Ask(), Lit)); Go(6); }
        Move(_one);
        Move(_two);
        // SixSeven looks whether the one that it has loaded is back, and asks for the next one after that.
        LookAt(0x1101);
        HangUp(0x1101);
        IsNotKnown();
        // It is loaded, and somebody watches meanwhile who is in programming mode.
        Begin(0x1101);
        IsNotKnown();
        // It has got its address just now, and the question only looks whether that has worked.
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        LookAt(0x1101);
        IsNotKnown();
        LookAt(0x1101);
        Go(2);
        IsNotKnown();
        Look(0x1101, Other);
        IsNotKnown();
        LookAt(0x1101);
        LookAt(0x1102);
        IsNotKnown();
    }

    /// <summary>Whoever asks can only tell that the address is in use when the right one answers.</summary>
    [Fact]
    public void One_whose_address_another_one_has_is_known_too()
    {
        var wrong = Another();
        Move(wrong, 0x1101);
        LookAt(0x1101);
        Assert.Equal((1, "Device 1", false), (Ask(), Lit, wrong.IsProgramming));
    }

    /// <summary>A device of another product. When it gets an address, it does not become the one that the project has there.</summary>
    private VirtualDevice Another() => new(_bench.Line, new() { Name = "Another product", Address = 0x1103, Program = [0, 0xFA, 0, 2, 0x10] }, [0, 0xFA, 0, 0, 0, 3]);

    /// <summary>So ETS overwrites an address: it switches the light on over the line, looks for the new address, and asks. The project has another device for that address.</summary>
    [Fact]
    public void One_whose_light_was_switched_on_over_the_line_gets_the_address()
    {
        var old = Another();
        Move(old);
        // It was loaded just now, with its button.
        LookAt(0x1103);
        Assert.Equal((1, true), (Ask(), old.IsProgramming));
        Begin(0x1103);
        old.Restart();
        HangUp(0x1103);
        // A person has left the light of another one on, and that one would take the address, too.
        _two.PressProgrammingButton();
        var other = new Somebody(Other);
        _bench.Line.Add(other);
        Switch(0x1103, true);
        // Somebody else hangs up. On a slow computer the rest comes a little later.
        _bench.Line.Remove(other);
        Go(1.5);
        Look(0x1101);
        Assert.Equal((1, "", true), (Ask(), Lit, old.IsProgramming));
        Go(3);
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        Assert.Equal((0x1101, VirtualDevice.NoAddress), (old.Address, _one.Address));
        Ask();
        old.Restart();
        // After that a download is what it always is.
        Look(0x1102);
        Assert.Equal((1, "Device 2", false), (Ask(), Lit, old.IsProgramming));
    }

    /// <summary>New devices all have the same address, and all of them have heard that. It is for a person to tell which one is meant.</summary>
    [Fact]
    public void Nothing_is_pressed_when_several_lights_were_switched_on_over_the_line()
    {
        // This one is pressed for a download, and that does not make it the one.
        Look(0x1102);
        Ask();
        Switch(VirtualDevice.NoAddress, true);
        Assert.Equal("Device 1, Device 2", Lit);
        Look(0x1101);
        Assert.Equal((2, "Device 1, Device 2"), (Ask(), Lit));
    }

    /// <summary>The address is given, and the light has done its work. The next one that has no address yet is another device.</summary>
    [Fact]
    public void A_light_that_was_switched_on_over_the_line_is_for_one_address()
    {
        Move(_one);
        Switch(VirtualDevice.NoAddress, true);
        Look(0x1109);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        _bench.SayToAll(Service.AddressWrite, 0x11, 9);
        _two.Restart();
        Move(_one, VirtualDevice.NoAddress);
        var next = Another();
        _one.PressProgrammingButton();
        Look(0x1103);
        Assert.Equal((1, "", true), (Ask(), Lit, next.IsProgramming));
    }

    /// <summary>Somebody can switch a light on over the line to see where a device is. That has nothing to do with the next download.</summary>
    [Fact]
    public void A_light_that_was_switched_on_over_the_line_for_something_else_is_left_on_like_any_other()
    {
        var old = Another();
        Move(old);
        void IsUsual()
        {
            Look(0x1101);
            Assert.Equal((1, "Device 1", false), (Ask(), Lit, old.IsProgramming));
            _one.PressProgrammingButton();
            Go(6);
        }
        // It is switched off again, and then a person presses the button.
        Switch(0x1103, true);
        Switch(0x1103, false);
        old.PressProgrammingButton();
        IsUsual();
        // A person switches it off.
        Switch(0x1103, true);
        old.PressProgrammingButton();
        IsUsual();
        // That was long ago.
        Switch(0x1103, true);
        Go(5);
        IsUsual();
        // Something else was written, and a person has pressed the button.
        LookAt(0x1103);
        Assert.NotNull(_bench.Ask(Service.PropertyWrite, 0, [1, 5, 0x10, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0], 0x1103));
        HangUp(0x1103);
        old.PressProgrammingButton();
        IsUsual();
        // ETS has hung up in between.
        Switch(0x1103, true);
        _bench.Line.Remove(_bench);
        _bench.Line.Add(_bench);
        IsUsual();
        // Another program has done that.
        Say(0x1103, Frame.Control(Transport.Connect));
        Say(0x1103, Frame.Numbered(Frame.Pack(Service.PropertyWrite, 0, 0, 54, 0x10, 1, 1), 0));
        Assert.True(old.IsProgramming);
        IsUsual();
    }

    /// <summary>Whoever only watches the buttons waits for none, and all lights stay as they are.</summary>
    [Fact]
    public void Nothing_goes_off_when_somebody_watches_the_buttons()
    {
        Move(_one);
        _two.PressProgrammingButton();
        Switch(0x1101, true);
        for (var i = 0; i < 3; i++, Go(3)) Assert.Equal((2, "Device 1, Device 2"), (Ask(), Lit));
    }

    [Fact]
    public void A_program_can_say_whose_button_it_waits_for()
    {
        _button.Expect(_one);
        Assert.Equal("Device 1", Lit);
        Assert.Equal(1, Ask());
        _button.Expect(_two);
        Assert.Equal("Device 2", Lit);
    }

    /// <summary>An agent looks for all the devices that it is going to load before it begins with the first one, and a scan looks for all that there are.</summary>
    [Fact]
    public void Nothing_is_pressed_when_several_were_looked_for()
    {
        Look(0x1101);
        Look(0x1102);
        for (var i = 0; i < 3; i++, Go(3)) Assert.Equal((0, ""), (Ask(), Lit));
        // A little later somebody loads one of them alone.
        Go(6);
        Look(0x1102);
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>It can be of a kind that cannot be simulated.</summary>
    [Fact]
    public void Nothing_is_pressed_for_a_device_that_is_not_here()
    {
        // The one before did not respond, and the question comes before it is said whom it is for.
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        _button.Expect(null);
        Assert.Equal((0, ""), (Ask(), Lit));
        // Another program does not say it.
        Go(6);
        Look(0x1102);
        Look(0x1109);
        Assert.Equal((0, ""), (Ask(), Lit));
        // The question comes at once. After a while it has nothing to do with that.
        Go(6);
        Look(0x1102);
        Go(2);
        Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>Somebody scans the line, or looks whether an address is free. That has nothing to do with the download.</summary>
    [Fact]
    public void Who_is_looked_for_while_somebody_waits_is_not_the_one()
    {
        _button.IsOn = false;
        _button.Expect(_one);
        Ask();
        // The question comes again after three seconds, and somebody looks just before that.
        Go(2.9);
        Look(0x1102);
        _button.IsOn = true;
        Go(.1);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        // Nor is it when nobody has said whom they wait for.
        _one.PressProgrammingButton();
        Go(6);
        Ask();
        Go(2.9);
        Look(0x1102);
        Go(.1);
        Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>Two programs can be at work at the same time.</summary>
    [Fact]
    public void Who_is_looked_for_by_somebody_else_is_not_the_one()
    {
        Look(0x1102, Other);
        Assert.Equal((0, ""), (Ask(), Lit));
        Go(6);
        Look(0x1101);
        Look(0x1102, Other);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }

    /// <summary>One of a queue may be missing here. Who waits for its button gives up some time, and goes on with the next one.</summary>
    [Fact]
    public void The_next_device_is_known_also_when_the_one_before_was_given_up()
    {
        Look(0x1109);
        for (var i = 0; i < 3; i++, Go(3)) Assert.Equal((0, ""), (Ask(), Lit));
        Ask();
        Go(1);
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        // This one is given up too, and the next one is missing. Its address would go to the one with the light.
        Go(1);
        Look(0x1109);
        Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>A person presses two buttons. Both answer, and the program goes on waiting for the same device.</summary>
    /// <param name="isTold">The program has said whom it waits for. Otherwise it has only looked for the address before.</param>
    /// <param name="isOff">The person has turned both lights off again.</param>
    [Theory, InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public void Two_lights_are_put_right(bool isTold, bool isOff)
    {
        _button.IsOn = false;
        if (isTold) _button.Expect(_one); else Look(0x1101);
        Ask();
        void PressBoth() { _one.PressProgrammingButton(); _two.PressProgrammingButton(); }
        PressBoth();
        for (var i = 0; i < 3; i++)
        {
            Go(3);
            Assert.Equal(2, Ask());
            // Somebody can have the address that it is going to give.
            Look(0x1101);
        }
        if (isOff)
        {
            PressBoth();
            Go(3);
            Assert.Equal((0, ""), (Ask(), Lit));
        }
        Go(1);
        _button.IsOn = true;
        Assert.Equal("Device 1", Lit);
        // The other one is pressed once more, and that is put right with the next question.
        _two.PressProgrammingButton();
        Go(2);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }

    /// <summary>It has answered, but its address is in use. So nothing is given, and the next one of the queue may be asked for when the question would come again.</summary>
    [Fact]
    public void The_next_device_is_known_also_when_the_address_of_the_one_before_was_in_use()
    {
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Go(3);
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>A program tells whom it waits for, but not that it has given up. Another one may have waited until it can begin.</summary>
    [Fact]
    public void Another_program_goes_on_when_the_first_one_has_given_up()
    {
        Ask();
        _button.Expect(_one);
        Go(1);
        Look(0x1102, Other);
        Assert.Equal((1, "Device 2"), (Ask(Other), Lit));
        // The same, and the first one goes on itself. It was just about to look whether the address is free.
        Go(20);
        Ask();
        _button.Expect(_one);
        Look(0x1101);
        Go(.5);
        _button.Expect(_two);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        // It scans the line while it waits for one that is missing here.
        Go(20);
        Ask();
        _button.Expect(null);
        Go(2.9);
        Look(0x1102);
        Go(.1);
        Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>ETS connects anew for each thing that it does, and is called the same on the line each time.</summary>
    [Fact]
    public void Who_has_hung_up_waits_for_nothing_any_more()
    {
        void ComeAgain() { _bench.Line.Remove(_bench); _bench.Line.Add(_bench); }
        // It takes a device out of use, and does not say which one. Somebody cancels that, and the next thing begins at once.
        Ask();
        Go(3);
        ComeAgain();
        Go(.3);
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        // The address is in use, so this is over, too. The light would answer to a question that is not about this one.
        Go(3);
        ComeAgain();
        Assert.Equal("", Lit);
        Go(.3);
        Assert.Equal((0, ""), (Ask(), Lit));
        // What it has looked for was for something else, too.
        Go(6);
        Look(0x1101);
        ComeAgain();
        Assert.Equal((0, ""), (Ask(), Lit));
        // Another one has said what it waits for, and that was long ago. This one has not.
        _button.Expect(_one);
        Ask();
        Go(20);
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        ComeAgain();
        Assert.Equal("", Lit);
    }

    /// <summary>Two programs wait at the same time. The one that stays has said itself what it waits for.</summary>
    [Fact]
    public void Who_hangs_up_takes_nothing_from_another_one()
    {
        var other = new Somebody(Other);
        _bench.Line.Add(other);
        Look(0x1102, Other);
        Assert.Equal((1, "Device 2"), (Ask(Other), Lit));
        _button.Expect(_one);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Look(0x1101);
        _bench.Line.Remove(other);
        Go(3);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        // It does not hang up between two things that it does.
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        _one.Restart();
        _bench.Line.Add(other);
        Look(0x1102);
        _bench.Line.Remove(other);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        _bench.Line.Add(other);
        _bench.Line.Remove(other);
        Assert.Equal("Device 2", Lit);
    }

    private sealed class Somebody(ushort address) : IOnTheLine
    {
        public bool IsMeant(Frame f) => !f.IsGroup && f.To == address;
        public void Hear(Frame f) { }
    }

    /// <summary>It only looks whether the address has arrived. Nobody waits for a button then.</summary>
    [Fact]
    public void The_question_after_an_address_presses_nothing()
    {
        Ask();
        // Somebody presses the button of the other one, and with the address that becomes the first one.
        _two.PressProgrammingButton();
        Assert.Equal(1, Ask());
        Look(0x1101);
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        Assert.Equal((1, "Device 1", true), (Ask(), Lit, _two.IsProgramming));
    }

    /// <summary>Nobody else would switch it off, and the next address would go to this device.</summary>
    [Fact]
    public void A_light_that_it_has_switched_on_goes_off_when_nobody_asks_any_more()
    {
        _button.Expect(_one);
        Ask();
        for (var i = 0; i < 5; i++) { Go(3); Ask(); }
        Go(9);
        Assert.Equal("Device 1", Lit);
        Go(2);
        Assert.Equal("", Lit);
        // What a person has switched on stays, also when it was this one before.
        _button.Expect(_one);
        Ask();
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        _one.Restart();
        _one.PressProgrammingButton();
        Go(20);
        Assert.Equal("Device 1", Lit);
    }

    /// <summary>Otherwise two would answer, or only the wrong one.</summary>
    [Fact]
    public void The_light_that_somebody_has_left_on_goes_off()
    {
        _two.PressProgrammingButton();
        Look(0x1101);
        Assert.Equal("Device 2", Lit);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }

    [Fact]
    public void It_can_be_switched_on_while_somebody_waits()
    {
        _button.IsOn = false;
        Look(0x1102);
        for (var i = 0; i < 4; i++) { Ask(); Go(3); }
        Assert.Equal("", Lit);
        _button.IsOn = true;
        Assert.Equal("Device 2", Lit);
        _two.PressProgrammingButton();
        // Nobody waits any more after that.
        Go(6);
        _button.IsOn = false;
        _button.IsOn = true;
        Assert.Equal("", Lit);
    }
}
