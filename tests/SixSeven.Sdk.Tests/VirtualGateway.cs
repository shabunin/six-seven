using SixSeven.Bus.Tests;

namespace SixSeven.Sdk.Tests;

/// <summary>The gateway of <see cref="GatewaySample"/> on the virtual bus. It tells its app which lamps are on its line.</summary>
internal static class VirtualGateway
{
    public static VirtualDevice At(ushort address, params (byte Number, byte Kind, byte Group)[] lamps)
    {
        var gateway = new VirtualDevice(address).Empty(0, 0xFA, 0, 0, 0, (byte)address);
        // The kind of device it is. The program is for this one only.
        gateway.Set(0, 78, 22, 6, 0, 0, 0, 0, 0x20, 0xDA);
        // The app asks for one lamp after the other: 0, what it wants, the number of the lamp. An answer begins with 0 when there is one.
        // With a 2 it lets a group blink.
        gateway.Functions[(5, 200)] = asked => asked switch
        {
            [0, 1, var number] when lamps.Any(l => l.Number == number) => [0, .. lamps.Where(l => l.Number == number).SelectMany(l => new[] { l.Kind, l.Group })],
            [0, 2, var group] when lamps.Any(l => l.Group == group) => [0],
            _ => [1],
        };
        return gateway;
    }
}
