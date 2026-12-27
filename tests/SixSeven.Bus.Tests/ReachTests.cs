namespace SixSeven.Bus.Tests;

/// <summary>Devices that are talked to with the key that the project has for them, whether they have got it or not.</summary>
public class ReachTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static byte[] Key(byte seed) => [.. Enumerable.Range(0, 16).Select(i => (byte)(seed + i))];
    private static readonly byte[] Serial = [0, 0xFA, 1, 2, 3, 4];

    /// <summary>A way to 1.1.9 for somebody whose project has a key for it.</summary>
    private static (VirtualBus Bus, VirtualLink Link) WayTo(VirtualDevice device, int maxApdu = 55, bool isRouting = false)
    {
        var bus = new VirtualBus { Devices = { device } };
        var link = new VirtualLink(bus, maxApdu) { IsRouting = isRouting, Security = new() };
        link.Security!.SetToolKey(0x1109, Key(0x40));
        return (bus, link);
    }

    /// <summary>With the key it is reached as before: over one connection, and nothing goes out in the open.</summary>
    [Fact]
    public async Task Reaches_a_device_with_its_key()
    {
        var device = new VirtualDevice(0x1109) { ToolKey = Key(0x40) }.Empty(Serial);
        var (bus, link) = WayTo(device);
        await using var _ = link;
        await using var d = await link.Reach(0x1109, Cancel);
        Assert.Equal((true, (ushort)0x07B0), (d.IsSecure, await d.Descriptor(Cancel)));
        Assert.Equal(1, device.Connections);
        Assert.All(bus.Said, t => Assert.True(t.Service is null or Service.Secure));
    }

    /// <summary>The project has a key that the device does not have, so it answers only without one. That is found out once, for it takes seconds.</summary>
    [Fact]
    public async Task Reaches_a_device_that_has_not_got_the_key_of_the_project_yet()
    {
        async Task Try(VirtualDevice device, int maxApdu, bool isRouting = false)
        {
            var (bus, link) = WayTo(device, maxApdu, isRouting);
            await using var _ = link;
            for (var i = 0; i < 2; i++)
            {
                await using var d = await link.Reach(0x1109, Cancel);
                Assert.Equal((false, device.Mask), (d.IsSecure, await d.Descriptor(Cancel)));
                // An interface without long telegrams cannot even ask with the key.
                Assert.Equal(maxApdu < 24 ? 0 : 1, bus.Said.Count(t => t.Service == Service.Secure));
            }
        }
        await Task.WhenAll(
            Try(new VirtualDevice(0x1109).Empty(Serial), 55), Try(new VirtualDevice(0x1109).Empty(Serial), 55, isRouting: true), Try(new VirtualDevice(0x1109).Empty(Serial), 15),
            // As its maker sends it out: it has a key of its own, and is not secured yet.
            Try(new VirtualDevice(0x1109) { ToolKey = Key(0x70), IsSecured = false }.Empty(Serial), 55),
            // Another device has the address, one that cannot be secured. It knows no properties.
            Try(new VirtualDevice(0x1109) { Mask = 0x0012, HasNoProperties = true }, 55));
    }

    [Fact]
    public async Task A_device_that_has_got_its_key_is_reached_with_it()
    {
        var device = new VirtualDevice(0x1109).Empty(Serial);
        var (_, link) = WayTo(device);
        await using var _ = link;
        // The scan has found it without its key, and it was loaded then.
        await link.Ping(0x1109, Cancel);
        Assert.Equal([0x1109], link.WithoutKey.Keys);
        device.ToolKey = Key(0x40);
        await using var d = await link.Reach(0x1109, Cancel);
        Assert.Equal((true, (ushort)0x07B0), (d.IsSecure, await d.Descriptor(Cancel)));
        Assert.Empty(link.WithoutKey);
    }

    /// <summary>A device of somebody else is secured with another key. Nothing is told to it without one, also when it says what it is.</summary>
    [Fact]
    public async Task Does_not_reach_a_device_with_another_key()
    {
        async Task Try(bool tellsItsMask)
        {
            var (bus, link) = WayTo(new VirtualDevice(0x1109) { ToolKey = Key(0x70), TellsItsMask = tellsItsMask }.Empty(Serial));
            await using var _ = link;
            Assert.Equal(tellsItsMask ? (ushort)0x07B0 : null, (await link.Ping(0x1109, Cancel))!.Mask);
            Assert.Contains("The tool key may not match", (await Assert.ThrowsAsync<BusException>(() => link.Reach(0x1109, Cancel))).Message);
            // What is secured with the wrong key cannot do anything there.
            Assert.DoesNotContain(bus.Changes, t => t.Service != Service.Secure);
        }
        await Task.WhenAll(Try(false), Try(true));
    }

    [Fact]
    public async Task Does_not_look_for_a_key_where_nobody_is()
    {
        var (bus, link) = WayTo(new VirtualDevice(0x1101));
        await using var _ = link;
        await Assert.ThrowsAsync<SilentException>(() => link.Reach(0x1109, Cancel));
        Assert.Equal(TransportKind.Connect, Assert.Single(bus.Said).Kind);
        // Without a key there is nothing to find out, so it is only asked when somebody has a question.
        await using var d = await link.Reach(0x1101, Cancel);
        Assert.Single(bus.Said);
    }
}
