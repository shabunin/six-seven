using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

// The keys of KNX Data Secure that the connection of the window has. They follow the project.
public sealed partial class WindowTests
{
    private static byte[] KeyOf(byte seed) => [.. Enumerable.Range(0, 16).Select(i => (byte)(seed + i))];
    /// <summary>The devices of the line 1.1 that the connection has a key for, with the first byte of it.</summary>
    private string KeysNow => Keys(_window.Bus);
    private static string Keys(IBusStation bus) => string.Join(", ", Enumerable.Range(0x1101, 30).Select(a => ((ushort)a, Key: bus.Security.ToolKey((ushort)a))).Where(d => d.Key != null).Select(d => $"{KnxAddress.Individual(d.Item1)} {d.Key![0]:X2}"));
    private static Device DeviceAt(Model m, int number) => m.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.Address == number);

    private static void GiveKey(Model m, int device, byte key) => DeviceAt(m, device).Xml.Add(new XElement(m.File.Ns + "Security", new XAttribute("ToolKey", Convert.ToBase64String(KeyOf(key)))));

    /// <summary>A project that is opened with a key for its device 1.1.2.</summary>
    private void WithKey(Action<VirtualBus, Model> test) => WithBus((bus, at) =>
    {
        // Secured telegrams are long.
        at.MaxApdu = 55;
        var m = Sample.Open();
        GiveKey(m, 2, 0x20);
        _window.Show(ProjectWorkspace.Of(m));
        Settle();
        Connect();
        (_window.StartSession, _window.Person) = (Serve, "Anna");
        Assert.Equal("1.1.2 20", KeysNow);
        try { test(bus, m); }
        finally { _server?.Dispose(); }
    }, isOpen: false);

    private void Restart(VirtualBus bus, string address, int number)
    {
        Select(address);
        Answer(true, () => { Menu("Download", "_Restart Device"); UntilOver(number); });
        Assert.Equal("Device restarted", _window.Jobs.Lines[number - 1].State);
        Assert.Equal(1, bus.Devices[^1].Restarts);
    }

    /// <summary>A device keeps its key when it gets another address, and is asked with it there at once.</summary>
    [Fact]
    public void A_secured_device_is_reached_at_its_new_address() => WithKey((bus, m) =>
    {
        DeviceAt(m, 2).Address = 3;
        Settle();
        bus.Devices.Add(new VirtualDevice(0x1103) { ToolKey = KeyOf(0x20) }.Empty(0, 0xFA, 5, 6, 7, 8));
        Restart(bus, "1.1.3", 1);
        Assert.Equal("1.1.3 20", KeysNow);
        // It is where it was before.
        Press('Z', true);
        Settle();
        bus.Devices.Add(new VirtualDevice(0x1102) { ToolKey = KeyOf(0x20) }.Empty(0, 0xFA, 5, 6, 7, 8));
        Restart(bus, "1.1.2", 2);
        Assert.Equal("1.1.2 20", KeysNow);
    });

    /// <summary>A copy is another device, so it gets a key of its own.</summary>
    [Fact]
    public void A_copy_of_a_secured_device_is_reached_with_its_own_key() => WithKey((bus, m) =>
    {
        Select("1.1.2");
        Click("1.1.2  Two channels");
        Press('C', true);
        Press('V', true);
        var key = DeviceAt(m, 3).ToolKey;
        Assert.NotEqual(KeyOf(0x20), key);
        bus.Devices.Add(new VirtualDevice(0x1103) { ToolKey = key }.Empty(0, 0xFA, 5, 6, 7, 8));
        Restart(bus, "1.1.3", 1);
        Assert.Equal($"1.1.2 20, 1.1.3 {key![0]:X2}", KeysNow);
    });

    /// <summary>The connection stays when another project is opened, and has nothing more to do with the one before.</summary>
    [Fact]
    public void The_keys_of_a_closed_project_are_gone() => WithKey((_, m) =>
    {
        m.File.Mark(false, null);
        Assert.True(_window.CloseProject());
        var next = Sample.Open();
        GiveKey(next, 1, 0x50);
        _window.Show(ProjectWorkspace.Of(next));
        Settle();
        Assert.Equal("1.1.1 50", KeysNow);
        DeviceAt(m, 2).Address = 3;
        Assert.Equal("1.1.1 50", KeysNow);
        DeviceAt(next, 1).Address = 4;
        Assert.Equal("1.1.4 50", KeysNow);
    });

    /// <summary>The connection of a session is another one, and it is for the same project.</summary>
    [Fact]
    public void The_keys_go_into_the_session_and_out_of_it() => WithKey((bus, m) =>
    {
        // Somebody has read this one from a keyring.
        _window.Bus.Security.SetToolKey(0x1109, KeyOf(0x90));
        _window.BeginSession("sample");
        Until(() => _window.Bus == _window.Session!.Bus && _window.Bus.Info.IsOn);
        Assert.Equal("1.1.2 20, 1.1.9 90", KeysNow);
        DeviceAt(m, 2).Address = 3;
        Settle();
        Assert.Equal("1.1.3 20, 1.1.9 90", KeysNow);
        bus.Devices.Add(new VirtualDevice(0x1103) { ToolKey = KeyOf(0x20) }.Empty(0, 0xFA, 5, 6, 7, 8));
        Restart(bus, "1.1.3", 1);
        _window.Bus.Security.SetToolKey(0x110A, KeyOf(0xA0));

        _window.EndSession();
        Settle();
        Assert.Null(_window.Session);
        Assert.Equal("1.1.3 20, 1.1.9 90, 1.1.10 A0", KeysNow);
    });

    /// <summary>What somebody else changes in the session holds here as well.</summary>
    [Fact]
    public void The_keys_follow_what_others_do_in_the_session() => WithKey((bus, m) =>
    {
        _window.BeginSession("sample");
        using var other = Join("sample");
        DeviceAt(new Model(other.File), 2).Address = 4;
        Until(() => m.Project.DefaultInstallation.AllDevices.Of<Device>().Any(d => d.Address == 4));
        Assert.Equal("1.1.4 20", KeysNow);
        Assert.Equal("1.1.4 20", Keys(other.Bus));
    });
}
