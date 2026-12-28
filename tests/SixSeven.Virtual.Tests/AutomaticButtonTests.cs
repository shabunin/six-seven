namespace SixSeven.Virtual.Tests;

/// <summary>Programming buttons are pressed without anybody, when it is known which one is meant.</summary>
public sealed class AutomaticButtonTests
{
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
    private int Ask() => _bench.SayToAll(Service.AddressRead).Count;
    /// <summary>Looks whether somebody has this address, as programs do before they give it away.</summary>
    private void Look(ushort address) => _bench.Say(Frame.Control(Transport.Connect), address);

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
        // The next one in the same queue.
        Look(0x1101);
        Assert.Equal((1, "Device 1"), (Ask(), Lit));
    }

    [Fact]
    public void Nothing_is_pressed_when_it_is_not_known_which_one_is_meant()
    {
        Ask();
        Go(3);
        Ask();
        Assert.Equal("", Lit);
        // Somebody has looked for this one long ago.
        Look(0x1102);
        Go(6);
        Ask();
        Assert.Equal("", Lit);
        // This one has its address already.
        _bench.SayToAll(Service.SerialWrite, [.. _one.Serial, 0x11, 1, 0, 0, 0, 0]);
        Look(0x1101);
        Ask();
        Assert.Equal("", Lit);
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
