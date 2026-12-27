using System.Xml.Linq;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>What is told before a download because it was never tried on real devices.</summary>
public sealed class UntriedLoadingTests : IDisposable
{
    private const string Untried = "was never tried on real devices, only on virtual ones.";

    private readonly KnxProject _file = KnxProject.Open(Sample.Zip());
    private XElement Two => _file.Data.Descendants(_file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");

    public void Dispose() => _file.Dispose();

    private string Of(DeviceTask task, BusKind way = BusKind.Tunnel) => string.Join("\n", UntriedLoading.Of(new DeviceJob(_file, Two, task, 0x1105), way));

    /// <summary>All of a usual device was loaded in the lab: with its code, and with the programming button.</summary>
    [Fact]
    public void Of_a_usual_device_nothing_is_named() =>
        Assert.All([DeviceTask.All, DeviceTask.Program, DeviceTask.Partial, DeviceTask.Parameters, DeviceTask.Groups, DeviceTask.Address, DeviceTask.Overwrite, DeviceTask.Unload], t => Assert.Equal("", Of(t)));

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
