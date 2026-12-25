using System.Xml.Linq;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>What is told before a download because it was never tried on real devices.</summary>
public sealed class UntriedLoadingTests : IDisposable
{
    private const string Untried = "was never tried on real devices, only on virtual ones.",
        Code = $"If the device has another version of its program now, the code of the program is written too, and that {Untried}",
        Button = $"Waiting for the programming button {Untried}";

    private readonly KnxProject _file = KnxProject.Open(Sample.Zip());
    private XElement Two => _file.Data.Descendants(_file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");

    public void Dispose() => _file.Dispose();

    private static string Of(KnxProject file, XElement device, DeviceTask task, BusKind way = BusKind.Tunnel, bool usesSerials = false) =>
        string.Join("\n", UntriedLoading.Of(new DeviceJob(file, device, task, 0x1105), way, usesSerials));
    private string Of(DeviceTask task, BusKind way = BusKind.Tunnel, bool usesSerials = false) => Of(_file, Two, task, way, usesSerials);

    [Fact]
    public void The_code_of_the_program_is_named_until_the_device_has_it()
    {
        Assert.Equal((Code, Code), (Of(DeviceTask.Program), Of(DeviceTask.Partial)));
        // A part of it writes no code, and neither does an address.
        Assert.Equal(("", "", ""), (Of(DeviceTask.Parameters), Of(DeviceTask.Groups), Of(DeviceTask.Overwrite)));
        Two.SetAttributeValue("ApplicationProgramLoaded", "true");
        Assert.Equal(("", ""), (Of(DeviceTask.Program), Of(DeviceTask.Partial)));
    }

    [Theory]
    // Without a serial number somebody has to go to the device, also when it has its address already.
    [InlineData(false, false, false, true, true)]
    [InlineData(false, false, true, true, true)]
    [InlineData(true, false, false, false, true)]
    // The user wants it by the serial number.
    [InlineData(true, true, false, false, false)]
    [InlineData(false, true, false, true, true)]
    public void The_button_is_named_when_somebody_has_to_press_it(bool knowsSerial, bool usesSerials, bool hasAddress, bool forAll, bool forAddress)
    {
        Two.SetAttributeValue("ApplicationProgramLoaded", "true");
        Two.SetAttributeValue("IndividualAddressLoaded", hasAddress ? "true" : null);
        Two.SetAttributeValue("SerialNumber", knowsSerial ? Convert.ToBase64String([0, 0xFA, 1, 2, 3, 4]) : null);
        Assert.Equal((forAll ? Button : "", forAddress ? Button : ""), (Of(DeviceTask.All, usesSerials: usesSerials), Of(DeviceTask.Address, usesSerials: usesSerials)));
        Assert.Equal("", Of(DeviceTask.Program));
        if (knowsSerial) Assert.Equal("", Of(DeviceTask.AddressBySerial));
    }

    [Fact]
    public void So_are_keys_IP_settings_and_routing()
    {
        Two.SetAttributeValue("ApplicationProgramLoaded", "true");
        Assert.Equal($"Loading over routing {Untried}", Of(DeviceTask.Parameters, BusKind.Routing));
        Assert.Equal(("", ""), (Of(DeviceTask.Parameters, BusKind.Usb), Of(DeviceTask.Parameters)));
        IpSettingsTests.Allow(_file, Two);
        // The group addresses are loaded without them.
        Assert.Equal(($"Loading the IP settings {Untried}", ""), (Of(DeviceTask.Parameters), Of(DeviceTask.Groups)));
        Two.Add(new XElement(_file.Ns + "Security", new XAttribute("ToolKey", Convert.ToBase64String(new byte[16]))));
        Assert.Equal($"Loading a device with KNX Data Secure {Untried}", Of(DeviceTask.Groups));
    }
}
