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

    private VirtualDevice New(byte n) => new(_bench.Line, new() { Id = n, Name = $"Device {n}", Address = (ushort)(0x1100 | n) }, [0, 0xFA, 0, 0, 0, n]);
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
    /// <summary>Gives the address to the one that is in programming mode.</summary>
    private void Give(ushort address, ushort by) => _bench.Line.Say(new(by, 0, true, Frame.Pack(Service.AddressWrite, 0, (byte)(address >> 8), (byte)address)), _bench);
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
    /// <summary>A program says that it waits for the button of this device.</summary>
    private void Expect(VirtualDevice d) => _button.Expect(d.Info.Id);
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

    /// <summary>The address has arrived, and the next one of the queue has its own already. It begins at once.</summary>
    [Fact]
    public void The_next_device_is_known_also_right_after_an_address_was_given()
    {
        Move(_two);
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        _one.Restart();
        HangUp(0x1101);
        Go(1);
        LookAt(0x1102);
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
    /// <param name="isBegun">It has worked with the one before.</param>
    [Theory, InlineData(false), InlineData(true)]
    public void One_that_has_its_address_is_known_while_somebody_is_connected_with_it(bool isBegun)
    {
        Move(_one);
        Move(_two);
        // It hangs up with the one before, and somebody else hangs up with this one.
        if (isBegun) Begin(0x1102); else LookAt(0x1102);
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

    /// <summary>ETS asks while it looks who is there. Now and then the question comes a little later than usual, and ETS has hung up already.</summary>
    [Fact]
    public void One_that_has_its_address_is_known_also_when_the_question_comes_a_little_later()
    {
        Move(_one);
        Move(_two);
        // It was loaded some time ago, without its button, and another program has read something of it just now.
        Begin(0x1101);
        HangUp(0x1101);
        Go(20);
        Say(0x1101, Frame.Control(Transport.Connect));
        Say(0x1101, Frame.Numbered(Frame.Pack(Service.PropertyRead, 0, 0, 11, 0x10, 1), 0));
        Say(0x1101, Frame.Control(Transport.Disconnect));
        LookAt(0x1101);
        Go(.02);
        HangUp(0x1101);
        Go(.03);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        // It is loaded. The next one of the queue comes a moment after that.
        Go(3);
        Begin(0x1101);
        _one.Restart();
        HangUp(0x1101);
        Go(.25);
        LookAt(0x1102);
        HangUp(0x1102);
        Go(.05);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        // That was the last one of the queue. Somebody loads the same device once more.
        Go(3);
        Begin(0x1102);
        _two.Restart();
        HangUp(0x1102);
        _bench.Line.Remove(_bench);
        _bench.Line.Add(_bench);
        Go(1);
        LookAt(0x1102);
        HangUp(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>Somebody can be at work with one device, and look for the address of another one.</summary>
    [Theory, InlineData(0), InlineData(.5)]
    public void Of_two_the_one_that_nobody_has_is_the_one(double between)
    {
        Move(_one);
        LookAt(0x1101);
        Go(between);
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        // The first one is taken out of use, and gets its address again at once. Nobody has it then.
        Go(6);
        Begin(0x1101);
        HangUp(0x1101);
        Move(_one, VirtualDevice.NoAddress);
        Look(0x1101);
        HangUp(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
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
        // A person presses one more button. Before the download goes on, the same program also shows who is in programming mode, and asks for that.
        void GoesOnWaiting()
        {
            _two.PressProgrammingButton();
            Go(2.9);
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
        // It reads something of this one, but nobody has pressed the button yet, or two have answered.
        foreach (var isPressed in new[] { false, true })
        {
            Go(20);
            _button.IsOn = false;
            Expect(_one);
            if (isPressed) { _one.PressProgrammingButton(); _two.PressProgrammingButton(); }
            Assert.Equal(isPressed ? 2 : 0, Ask());
            Begin(0x1101);
            _button.IsOn = true;
            Assert.Equal("Device 1", Lit);
        }
    }

    /// <summary>Programs are connected with devices for many reasons, and most of them have nothing to do with a button.</summary>
    [Fact]
    public void One_that_has_its_address_is_not_known_by_anything_else()
    {
        void IsNotKnown() { Assert.Equal((0, ""), (Ask(), Lit)); Go(6); }
        Move(_one);
        Move(_two);
        // SixSeven looks whether the one that it has loaded is back, and asks for the next one after that. Another program has hung up meanwhile.
        var other = new Somebody(Other);
        _bench.Line.Add(other);
        Begin(0x1101);
        Begin(0x1102);
        HangUp(0x1101);
        _bench.Line.Remove(other);
        Go(9);
        LookAt(0x1101);
        HangUp(0x1101);
        IsNotKnown();
        Go(5);
        // Somebody has looked whether this one is there, and that was all.
        LookAt(0x1102);
        HangUp(0x1102);
        Go(.1);
        IsNotKnown();
        // Somebody looks which devices there are, one after the other.
        LookAt(0x1101);
        HangUp(0x1101);
        Go(.5);
        LookAt(0x1102);
        HangUp(0x1102);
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
    private VirtualDevice Another() => new(_bench.Line, new() { Id = 3, Name = "Another product", Address = 0x1103, Program = [0, 0xFA, 0, 2, 0x10] }, [0, 0xFA, 0, 0, 0, 3]);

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
        // On a slow computer the rest comes a little later. Meanwhile the same program can show who is in programming mode, and another one
        // switches another light off, looks for a device that is not here, and hangs up.
        Go(.5);
        Assert.Equal((2, "Device 2", true), (Ask(), Lit, old.IsProgramming));
        Say(0x1108, Frame.Control(Transport.Connect));
        Say(0x1108, Frame.Numbered(Frame.Pack(Service.PropertyWrite, 0, 0, 54, 0x10, 1, 0), 0));
        Say(0x1108, Frame.Control(Transport.Disconnect));
        Look(0x1109, Other);
        Ask(Other);
        _bench.Line.Remove(other);
        Go(1);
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

    /// <summary>
    /// New devices all have the same address, and all of them have heard that they are to switch the light on. ETS would give the new address
    /// to all of them. The one that the project has for this address is the one that is meant.
    /// </summary>
    /// <param name="isPressed">The other one was pressed for a download just before, and that does not make it the one.</param>
    [Theory, InlineData(false), InlineData(true)]
    public void Of_several_lights_that_were_switched_on_over_the_line_the_right_one_stays_on(bool isPressed)
    {
        if (isPressed)
        {
            Look(0x1102);
            Assert.Equal((1, "Device 2"), (Ask(), Lit));
        }
        Switch(VirtualDevice.NoAddress, true);
        Assert.Equal("Device 1, Device 2", Lit);
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Go(3);
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        Assert.Equal((0x1101, VirtualDevice.NoAddress), (_one.Address, _two.Address));
    }

    /// <summary>The project has another device for the new address, or none. It is for a person to tell which one is meant.</summary>
    /// <param name="address">Another one was looked for, too, when this is that of the first one.</param>
    [Theory, InlineData(0x1103), InlineData(0x1108), InlineData(0x1101)]
    public void Several_lights_that_were_switched_on_over_the_line_stay_on_when_none_is_the_right_one(int address)
    {
        Move(Another());
        foreach (var d in new[] { _one, _two }) Move(d, 0x1109);
        Switch(0x1109, true);
        Look((ushort)address);
        if (address == 0x1101) Look(0x1102);
        Assert.Equal((2, "Device 1, Device 2"), (Ask(), Lit));
    }

    /// <summary>The new address is in use, so none is given. The next one of the queue has nothing to do with that light.</summary>
    [Fact]
    public void A_light_that_was_switched_on_over_the_line_is_for_one_thing()
    {
        var old = Another();
        Move(old);
        Move(_one);
        Switch(0x1103, true);
        LookAt(0x1101);
        Assert.Equal((1, "", true), (Ask(), Lit, old.IsProgramming));
        HangUp(0x1101);
        Go(3.7);
        Look(0x1102);
        Assert.Equal((1, "Device 2", false), (Ask(), Lit, old.IsProgramming));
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
    public void A_light_that_was_switched_on_over_the_line_for_something_else_goes_off_like_any_other()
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
        foreach (byte[] other in new byte[][] { [1, 5, 0x10, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0], [1, 54, 0x10, 1, 1], [0, 55, 0x10, 1, 1] })
        {
            LookAt(0x1103);
            Assert.NotNull(_bench.Ask(Service.PropertyWrite, 0, other, 0x1103));
            HangUp(0x1103);
            old.PressProgrammingButton();
            IsUsual();
        }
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
        Expect(_one);
        Assert.Equal("Device 1", Lit);
        Assert.Equal(1, Ask());
        Expect(_two);
        Assert.Equal("Device 2", Lit);
    }

    /// <summary>Another program shows who is in programming mode, and asks for that too. It is not the one who waits.</summary>
    [Fact]
    public void A_program_that_has_said_it_goes_on_waiting_when_another_one_asks_too()
    {
        // The other one was quicker with its question, and asks no more after that.
        _button.IsOn = false;
        Expect(_one);
        Ask(Other);
        for (var i = 0; i < 5; i++, Go(3)) Ask();
        _button.IsOn = true;
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        // It asks in between, and the one who waits scans the line meanwhile.
        _button.Expect(null);
        Go(20);
        Expect(_one);
        Ask();
        Go(1.5);
        Ask(Other);
        Go(1.45);
        Look(0x1102);
        Go(.05);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }

    /// <summary>The download is over, or somebody has canceled it. Then the light answers no more, whoever asks.</summary>
    [Fact]
    public void A_program_says_also_when_it_waits_no_more()
    {
        Expect(_one);
        _button.Expect(null);
        Assert.Equal("", Lit);
        Expect(_one);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        _button.Expect(null);
        // The page with the devices in programming mode asks on.
        for (var i = 0; i < 3; i++, Go(3)) Assert.Equal((0, ""), (Ask(), Lit));
        // Another program has begun to wait before that is said, and goes on.
        Go(6);
        Expect(_one);
        Ask();
        Look(0x1102, Other);
        Assert.Equal((1, "Device 2"), (Ask(Other), Lit));
        _button.Expect(null);
        Go(3);
        Assert.Equal((1, "Device 2"), (Ask(Other), Lit));
        _two.PressProgrammingButton();
        _button.IsOn = true;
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
        // What was looked for some time before does not count.
        Go(6);
        Look(0x1102);
        Go(2);
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }

    /// <summary>It can be of a kind that cannot be simulated.</summary>
    [Fact]
    public void Nothing_is_pressed_for_a_device_that_is_not_here()
    {
        // The one before did not respond, and the question comes before it is said whom it is for.
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        _button.Expect(9);
        Assert.Equal((0, ""), (Ask(), Lit));
        _button.Expect(null);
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
        // The question comes again after three seconds, and somebody looks just before that.
        void GoesOnWaiting()
        {
            Go(2.95);
            Look(0x1102);
            _button.IsOn = true;
            Go(.05);
            Assert.Equal((1, "Device 1"), (Ask(), Lit));
            _button.IsOn = false;
        }
        // Another program has asked before, and that was long ago.
        Look(0x1109, Other);
        Ask(Other);
        Go(6);
        _button.IsOn = false;
        Expect(_one);
        Ask();
        GoesOnWaiting();
        _button.Expect(null);
        // The question comes before it is said whom it is for, and the one before answers to that.
        Go(6);
        _button.IsOn = true;
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        _button.IsOn = false;
        Expect(_one);
        GoesOnWaiting();
        // Nor is it when nobody has said whom they wait for.
        _button.IsOn = true;
        _button.Expect(null);
        Go(6);
        Ask();
        Go(2.9);
        Look(0x1102);
        Go(.1);
        Assert.Equal((0, ""), (Ask(), Lit));
        // Whoever scans the line looks for one after the other.
        Go(6);
        _button.IsOn = false;
        Look(0x1101);
        Ask();
        Go(2.5);
        Look(0x1109);
        Go(.45);
        Look(0x1102);
        Go(.05);
        Ask();
        _button.IsOn = true;
        Assert.Equal("Device 1", Lit);
    }

    /// <summary>A page of the same program shows who is in programming mode, and asks for that right after somebody has looked for another device.</summary>
    [Fact]
    public void Who_is_looked_for_is_not_the_one_when_the_program_has_said_whom_it_waits_for()
    {
        Expect(_one);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Go(1.5);
        Look(0x1102);
        Go(.2);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        // Another program shows the same. The one before is missing, and this one is told right after that.
        Go(20);
        Ask(Other);
        Go(3.9);
        Look(0x1109);
        Expect(_one);
        Go(.2);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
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
        Assert.Equal((1, "Device 2"), (Ask(Other), Lit));
    }

    /// <summary>
    /// ETS waits for a button. In SixSeven somebody checks another device meanwhile or scans the line, and a page there shows who is in programming
    /// mode. That page wants no button, and leaves some time between the look and its question.
    /// </summary>
    /// <param name="isTold">The one who waits has said whom it waits for.</param>
    [Theory, InlineData(false, .5, 0x1103), InlineData(false, .5, 0x1108, 0x1109), InlineData(false, .1, 0x1108, 0x1109), InlineData(true, .5, 0x1103), InlineData(true, .1, 0x1108, 0x1109)]
    public void Who_only_looks_and_watches_takes_the_light_from_nobody(bool isTold, double after, params int[] addresses)
    {
        var third = Another();
        if (isTold) Expect(_one); else Look(0x1101, Other);
        Assert.Equal((1, "Device 1"), (Ask(Other), Lit));
        Go(1);
        foreach (var a in addresses) Look((ushort)a);
        Go(after);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Go(1.5);
        Give(0x1101, Other);
        Assert.Equal((0x1101, VirtualDevice.NoAddress), (_one.Address, third.Address));
    }

    /// <summary>Somebody checks a device that nobody has loaded yet. A person has pressed the button of another one, and a page shows that.</summary>
    [Fact]
    public void Who_looks_for_a_missing_device_and_asks_later_does_not_want_its_button()
    {
        _two.PressProgrammingButton();
        Look(0x1101);
        Go(.5);
        for (var i = 0; i < 3; i++, Go(3)) Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>The line is scanned while ETS gives an address. It asks at once whether that has arrived, and gives up when nobody answers.</summary>
    [Fact]
    public void Who_has_got_an_address_answers_also_while_somebody_scans_the_line()
    {
        Look(0x1101, Other);
        Assert.Equal((1, "Device 1"), (Ask(Other), Lit));
        Go(3);
        Give(0x1101, Other);
        Look(0x1109);
        Go(.1);
        Assert.Equal((1, "Device 1"), (Ask(Other), Lit));
    }

    /// <summary>One reads the device before it asks whether the address has arrived. Somebody else wants another device meanwhile.</summary>
    [Fact]
    public void Who_has_got_an_address_answers_also_when_it_is_read_first()
    {
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        Give(0x1102, Bench.Me);
        Begin(0x1102);
        Look(0x1101, Other);
        Ask(Other);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>The program has looked whether the address is free, and then somebody cancels the download. A page of it goes on asking.</summary>
    [Fact]
    public void The_light_stays_off_after_a_cancel()
    {
        Expect(_one);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Look(0x1101);
        Go(.05);
        _button.Expect(null);
        Go(.2);
        for (var i = 0; i < 3; i++, Go(3)) Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>One of a queue may be missing here. Who waits for its button gives up some time, and goes on with the next one.</summary>
    [Fact]
    public void The_next_device_is_known_also_when_the_one_before_was_given_up()
    {
        Look(0x1109);
        for (var i = 0; i < 3; i++, Go(3)) Assert.Equal((0, ""), (Ask(), Lit));
        Ask();
        Go(2);
        Look(0x1102);
        // On a slow computer the question comes a little later.
        Go(.2);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        // This one is given up too, and the next one is missing. Its address would go to the one with the light.
        Go(1);
        Look(0x1109);
        Assert.Equal((0, ""), (Ask(), Lit));
        // Somebody is quick to give that up, too.
        Go(.4);
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        Go(1);
        Look(0x1109);
        Assert.Equal((0, ""), (Ask(), Lit));
        // It is given up just before the question would come again. ETS does not hang up between two things of one queue.
        Go(3);
        Ask();
        Go(2.9);
        Look(0x1102);
        Go(.04);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>A person presses two buttons. Both answer, and the program goes on waiting for the same device.</summary>
    /// <param name="isTold">The program has said whom it waits for. Otherwise it has only looked for the address before.</param>
    /// <param name="isOff">The person has turned both lights off again.</param>
    [Theory, InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public void Two_lights_are_put_right(bool isTold, bool isOff)
    {
        _button.IsOn = false;
        if (isTold) Expect(_one); else Look(0x1101);
        Ask();
        void PressBoth() { _one.PressProgrammingButton(); _two.PressProgrammingButton(); }
        PressBoth();
        for (var i = 0; i < 3; i++)
        {
            Go(3.7);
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
        Go(.2);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        // The same once more, and the next one is to be taken out of use. ETS says nothing before it asks, and the light would answer for that one.
        Go(3.7);
        Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>
    /// The address is in use, and nothing is given. ETS does something else after that, and then the next one of the queue is to be taken out of
    /// use. It says nothing before it asks, and the light would answer for that one.
    /// </summary>
    /// <param name="isAgain">The button was pressed late, and ETS has looked once more whether the address is free.</param>
    [Theory, InlineData(false), InlineData(true)]
    public void The_light_does_not_answer_for_a_device_that_comes_later(bool isAgain)
    {
        Move(_two);
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Go(3);
        if (isAgain)
        {
            Look(0x1101);
            Go(3);
        }
        Begin(0x1102);
        HangUp(0x1102);
        // Another program looks for that address, too, and that means nothing.
        Look(0x1101, Other);
        Go(1.8);
        Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>ETS looks once more whether the address is free, and it is not. The next one of the queue is not here, or is to be taken out of use a while later.</summary>
    [Fact]
    public void The_light_does_not_answer_for_the_next_device_when_the_address_is_in_use_after_all()
    {
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Go(3);
        Look(0x1101);
        Go(1.2);
        Look(0x1109);
        Assert.Equal((0, ""), (Ask(), Lit));
        Go(6);
        Move(Another(), 0x1101);
        LookAt(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        HangUp(0x1101);
        Go(3);
        LookAt(0x1101);
        HangUp(0x1101);
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        Go(3.6);
        Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>ETS has given up, and does something else. Meanwhile somebody shows who is in programming mode, and asks for that all the time.</summary>
    [Theory, InlineData(3), InlineData(6.2)]
    public void Who_only_watches_keeps_no_light_on(double every)
    {
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        for (var i = 0; i < 4; i++)
        {
            Go(every);
            Ask(Other);
        }
        Assert.Equal("", Lit);
        // It has looked once more whether the address is free, and gives up only then.
        Go(20);
        Look(0x1101);
        Ask();
        Go(3);
        Look(0x1101);
        Go(1.5);
        Assert.Equal((1, "Device 1"), (Ask(Other), Lit));
        for (var i = 0; i < 4; i++)
        {
            Go(every);
            Ask(Other);
        }
        Assert.Equal("", Lit);
        // What a person switches on stays.
        _two.PressProgrammingButton();
        for (var i = 0; i < 4; i++)
        {
            Go(every);
            Assert.Equal((1, "Device 2"), (Ask(Other), Lit));
        }
    }

    /// <summary>The button is pressed once for each time that somebody waits for it. After that a person can do what they like.</summary>
    /// <param name="isTold">The program has said whom it waits for. Otherwise it has only looked for the address before.</param>
    [Theory, InlineData(false), InlineData(true)]
    public void What_a_person_does_after_that_counts(bool isTold)
    {
        if (isTold) Expect(_one); else Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        _one.PressProgrammingButton();
        Go(3);
        Assert.Equal((0, ""), (Ask(), Lit));
        _two.PressProgrammingButton();
        Go(3);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        // They switch the mode off and on again.
        _button.IsOn = false;
        _button.IsOn = true;
        Assert.Equal("Device 1", Lit);
        // They have pressed it themselves before somebody waits for it.
        Go(20);
        _one.PressProgrammingButton();
        if (isTold) Expect(_one); else Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        _one.PressProgrammingButton();
        Go(3);
        Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>A large project is read for some seconds, and its devices come on the line one after the other. One that somebody has changed can come anew.</summary>
    /// <param name="isTold">The program has said whom it waits for. Otherwise it has only looked for the address before.</param>
    [Theory, InlineData(false), InlineData(true)]
    public void A_device_that_comes_on_the_line_after_the_question_is_pressed_too(bool isTold)
    {
        if (isTold) _button.Expect(3); else Look(0x1103);
        Assert.Equal((0, ""), (Ask(), Lit));
        for (var i = 0; i < 2; i++)
        {
            var late = Another();
            Go(3);
            Assert.Equal((1, true), (Ask(), late.IsProgramming));
            late.Remove();
        }
    }

    /// <summary>The answer can get lost on its way. Then the question comes again, and on a busy computer it is somewhat late.</summary>
    [Fact]
    public void The_light_stays_on_when_the_question_comes_again()
    {
        Look(0x1101);
        for (var i = 0; i < 4; i++, Go(3.3)) Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }

    /// <summary>
    /// Somebody presses the button of the next one, or switches the mode on, when ETS has asked for some time. Then it looks once more whether
    /// the address is free, and that takes three seconds. Meanwhile it can show who is in programming mode.
    /// </summary>
    /// <param name="after">When it asks for that, after the address was looked for.</param>
    /// <param name="watches">Another program can show it, too.</param>
    [Theory, InlineData(.2, Bench.Me), InlineData(.9, Bench.Me), InlineData(1.5, Bench.Me), InlineData(2.9, Bench.Me), InlineData(.2, Other), InlineData(.9, Other), InlineData(1.5, Other)]
    public void The_light_stays_on_until_the_address_is_given(double after, ushort watches)
    {
        _button.IsOn = false;
        Look(0x1101);
        Ask();
        _button.IsOn = true;
        Go(3);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Go(3);
        Look(0x1101);
        Go(after);
        Assert.Equal((1, "Device 1"), (Ask(watches), Lit));
        Go(3 - after);
        HangUp(0x1101);
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        Assert.Equal(0x1101, _one.Address);
    }

    /// <summary>Somebody shows who is in programming mode, and asks for that just before the address is given.</summary>
    [Fact]
    public void A_light_answers_also_to_who_only_watches()
    {
        // It is another program, and this one is slow.
        Look(0x1101);
        Ask();
        Go(3.7);
        Assert.Equal((1, "Device 1"), (Ask(Other), Lit));
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        Assert.Equal((0x1101, 1), (_one.Address, Ask()));
        _one.Restart();
        Move(_one, VirtualDevice.NoAddress);
        // It is the same program.
        Go(6);
        Look(0x1101);
        Ask();
        Go(2.95);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Go(.05);
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        Assert.Equal(0x1101, _one.Address);
        // It looks whether the address has arrived, and another program is a moment quicker with its question.
        Assert.Equal(1, Ask(Other));
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        // SixSeven has said whom it waits for, and needs somewhat longer.
        Expect(_two);
        Ask();
        Go(6);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>A program tells whom it waits for. Another one may have waited until it can begin, and may be quicker than the word that the first one has given up.</summary>
    [Fact]
    public void Another_program_goes_on_when_the_first_one_has_given_up()
    {
        Ask();
        Expect(_one);
        _one.PressProgrammingButton();
        Go(2.7);
        Look(0x1102, Other);
        Go(.2);
        Assert.Equal((1, "Device 2"), (Ask(Other), Lit));
        // The same, and the first one goes on itself. It was just about to look whether the address is free.
        Go(20);
        Ask();
        Expect(_one);
        Look(0x1101);
        Go(.5);
        Expect(_two);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        // It scans the line while it waits for one that is missing here.
        Go(20);
        Ask();
        _button.Expect(9);
        Go(2.9);
        Look(0x1102);
        Go(.1);
        Assert.Equal((0, ""), (Ask(), Lit));
    }

    /// <summary>ETS connects when a queue begins, hangs up when that is empty, and is called the same on the line each time.</summary>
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
        // The mode is switched on when it has hung up already.
        Go(6);
        _button.IsOn = false;
        Look(0x1101);
        Ask();
        ComeAgain();
        _button.IsOn = true;
        Assert.Equal("", Lit);
        // It has given an address, and has not looked whether that has arrived. The next one has its address already.
        Go(6);
        Move(_two);
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        ComeAgain();
        Go(.3);
        LookAt(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        ComeAgain();
        Move(_two, VirtualDevice.NoAddress);
        // SixSeven has said what it waits for, and hangs up. Then ETS gets its address on the line.
        Go(6);
        Expect(_one);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        Go(3);
        _button.Expect(null);
        ComeAgain();
        Look(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
        ComeAgain();
        // Another one has said what it waits for, and that was long ago. This one has not.
        Expect(_one);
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
        Expect(_one);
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

    /// <summary>It can read something of the device before it looks whether the address has arrived. The light still answers to that.</summary>
    [Fact]
    public void The_light_stays_on_until_it_is_known_that_the_address_has_arrived()
    {
        Look(0x1101);
        Ask();
        Go(3);
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        Begin(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }

    /// <summary>Not everybody looks whether an address has arrived. The next question is for something else then.</summary>
    [Fact]
    public void The_question_that_comes_long_after_an_address_is_like_any_other()
    {
        Move(_two);
        Look(0x1101);
        Ask();
        Go(6);
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        _one.Restart();
        Go(6);
        LookAt(0x1102);
        Assert.Equal((1, "Device 2"), (Ask(), Lit));
    }

    /// <summary>Nobody else would switch it off, and the next address would go to this device.</summary>
    [Fact]
    public void A_light_that_it_has_switched_on_goes_off_when_nobody_asks_any_more()
    {
        Expect(_one);
        Ask();
        for (var i = 0; i < 5; i++) { Go(3); Ask(); }
        Go(9);
        Assert.Equal("Device 1", Lit);
        Go(2);
        Assert.Equal("", Lit);
        // It was switched on while somebody waited, and they have given up without another question.
        _button.IsOn = false;
        Look(0x1102);
        Ask();
        Go(1);
        _button.IsOn = true;
        Assert.Equal("Device 2", Lit);
        Go(11);
        Assert.Equal("", Lit);
        // What a person has switched on stays, also when it was this one before.
        Expect(_one);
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
        // Nor does anybody when the device has got its address by its serial number.
        _button.IsOn = false;
        Look(0x1102);
        Ask();
        Move(_two);
        _button.IsOn = true;
        Assert.Equal("", Lit);
        // Nor when somebody has pressed it by hand, and it has got its address.
        _button.IsOn = false;
        Look(0x1101);
        Ask();
        _one.PressProgrammingButton();
        _bench.SayToAll(Service.AddressWrite, 0x11, 1);
        _one.Restart();
        _button.IsOn = true;
        Assert.Equal("", Lit);
        Move(_one, VirtualDevice.NoAddress);
        Ask();
        // What was pressed already stays so when the mode is switched off.
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
        _button.IsOn = false;
        Go(1);
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }
}
