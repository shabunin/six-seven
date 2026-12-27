using static SixSeven.Virtual.Tests.Bench;

namespace SixSeven.Virtual.Tests;

/// <summary>Somebody waits for a programming button, and it is noticed whose it is.</summary>
public sealed class ButtonRequestTests
{
    private readonly Bench _bench = new();
    private readonly VirtualDevice _one, _two;
    private readonly ButtonRequest _request;
    private readonly List<string> _seen = [];

    public ButtonRequestTests()
    {
        (_one, _two) = (New(1), New(2));
        _request = new(_bench.Line);
        _request.Changed += () => _seen.Add(Now);
    }

    private VirtualDevice New(byte n) => new(_bench.Line, new() { Name = $"Device {n}", Address = (ushort)(0x1100 | n), Serial = [0, 0xFA, 0, 0, 0, n] });
    private string Now => !_request.IsOn ? "off" : _request.Device?.Info.Name ?? "somebody";
    private void Go(double seconds) => _bench.Clock.Go(seconds);
    private int Ask() => _bench.SayToAll(Service.AddressRead).Count;
    /// <summary>Looks whether somebody has this address, as programs do before they give it away.</summary>
    private void Look(ushort address) => _bench.Say(Frame.Control(Transport.Connect), address);

    [Fact]
    public void Who_was_looked_for_before_the_question_is_the_one()
    {
        Look(0x1102);
        Assert.Equal("off", Now);
        Assert.Equal(0, Ask());
        Assert.Equal("Device 2", Now);
        Go(3);
        Ask();
        Go(3);
        Assert.Equal("Device 2", Now);
        // Somebody presses it, and at the next question the device responds.
        _two.PressProgrammingButton();
        Assert.Equal("off", Now);
        Assert.Equal(1, Ask());
        _bench.SayToAll(Service.AddressWrite, 0x11, 2);
        _two.Restart();
        Assert.Equal("off", Now);
        // The next one in the same queue.
        Look(0x1101);
        Ask();
        Assert.Equal("Device 1", Now);
    }

    [Fact]
    public void It_is_over_when_nobody_asks_any_more()
    {
        Look(0x1101);
        Ask();
        Go(4.9);
        Assert.Equal("Device 1", Now);
        Go(0.2);
        Assert.Equal("off", Now);
        Assert.Equal(["Device 1", "off"], _seen);
        // It does not remember for whom the last request was.
        Ask();
        Assert.Equal("off", Now);
    }

    [Fact]
    public void One_question_alone_only_looks_whether_somebody_is_in_programming_mode()
    {
        Ask();
        Go(4);
        Assert.Equal("off", Now);
        Ask();
        Assert.Equal("somebody", Now);
        // Whoever knows more can tell it.
        _request.Expect(_two);
        Assert.Equal("Device 2", Now);
        Go(6);
        Assert.Equal(["somebody", "Device 2", "off"], _seen);
    }

    [Fact]
    public void A_device_that_has_its_address_already_is_not_the_one()
    {
        _bench.SayToAll(Service.SerialWrite, [.. _one.Info.Serial, 0x11, 1, 0, 0, 0, 0]);
        Look(0x1101);
        Ask();
        Assert.Equal("off", Now);
        // Nor is one that somebody has looked for long ago.
        Look(0x1102);
        Go(6);
        Ask();
        Assert.Equal("off", Now);
    }

    [Fact]
    public void Who_is_expected_is_shown_when_somebody_asks()
    {
        _request.Expect(_one);
        Assert.Equal("off", Now);
        Ask();
        Assert.Equal("Device 1", Now);
    }

    [Fact]
    public void The_button_can_press_itself()
    {
        _request.IsAutomatic = true;
        // Nobody knows which one.
        Ask();
        Ask();
        Assert.Equal((false, false), (_one.IsProgramming, _two.IsProgramming));
        Go(6);
        // It is pressed so soon that the first question gets its response.
        Look(0x1102);
        Assert.Equal(1, Ask());
        Assert.Equal((false, true, "off"), (_one.IsProgramming, _two.IsProgramming, Now));
        // The second one is asked for already when somebody switches it on.
        _two.Restart();
        _request.IsAutomatic = false;
        Look(0x1101);
        Assert.Equal(0, Ask());
        Assert.False(_one.IsProgramming);
        _request.IsAutomatic = true;
        Assert.Equal((true, "off"), (_one.IsProgramming, Now));
    }
}
