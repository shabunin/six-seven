using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>Whether a device that answers is the one of the project.</summary>
public class DeviceIdentityTests
{
    private const string Mask = "it has the mask version 0012, and its program in the project is for 07B0", Serial = "it has the serial number 0001:09090909, and the one in the project 00FA:01020304";

    [Theory]
    [InlineData(0x07B0, "00FA01020304", "00FA01020304", "")]
    [InlineData(0x0012, "00FA01020304", "00FA01020304", Mask)]
    [InlineData(0x07B0, "000109090909", "00FA01020304", Serial)]
    [InlineData(0x0012, "000109090909", "00FA01020304", Mask + "; " + Serial)]
    // An old device tells no number, and the project may not know it. That does not make it another one.
    [InlineData(0x07B0, null, "00FA01020304", "")]
    [InlineData(0x07B0, "000000000000", "00FA01020304", "")]
    [InlineData(0x07B0, "000109090909", null, "")]
    [InlineData(0x07B0, "000109090909", "000000000000", "")]
    public async Task Another_device_is_known_by_its_mask_and_its_serial_number(int mask, string? told, string? known, string differences)
    {
        using var file = KnxProject.Open(Sample.Zip());
        var one = file.Data.Descendants(file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "1");
        one.SetAttributeValue("SerialNumber", known == null ? null : Convert.ToBase64String(Convert.FromHexString(known)));
        var there = new VirtualDevice(0x1101) { Mask = (ushort)mask };
        if (told != null) there.Empty(Convert.FromHexString(told));
        var bus = new VirtualBus { Devices = { there } };
        await using var d = new BusDevice(new VirtualLink(bus), 0x1101);
        Assert.Equal(differences, string.Join("; ", DeviceIdentity.Of(file, one).Differences(await DeviceIdentity.Ask(d, TestContext.Current.CancellationToken))));
        // It only looks.
        Assert.Empty(bus.Changes);
    }
}
