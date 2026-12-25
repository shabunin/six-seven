using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;

namespace SixSeven.TryApps;

/// <summary>
/// A bus that is only in this process, with the devices of the project on it: apps can look for them, ask them and
/// write to them, and nothing real is changed.
/// </summary>
internal sealed class Lab : IDisposable
{
    private readonly VirtualBus _bus = new();
    private readonly VirtualInterface _interface;
    private readonly Timer? _talk;

    public Lab(Project project)
    {
        uint serial = 0x01020300;
        foreach (var device in project.Installations.Of<Installation>().SelectMany(i => i.AllDevices.Of<Device>()).Where(d => d.IndividualAddress.HasValue))
        {
            serial++;
            _bus.Devices.Add(new VirtualDevice((ushort)device.IndividualAddress!)
            {
                Mask = device.Hardware2Program?.ApplicationProgram?.MaskVersion?.Version ?? 0x07B0,
            }.Empty(0, 0xFA, (byte)(serial >> 24), (byte)(serial >> 16), (byte)(serial >> 8), (byte)serial));
        }
        _interface = new(_bus);
        if (_bus.Devices.Count == 0) return;

        // All groups have something to say, and one after the other says it.
        var groups = project.Installations.Of<Installation>().SelectMany(i => i.AllGroupAddresses.Of<GroupAddress>()).Select(g => (g.Address, Size: SizeOf(g))).ToList();
        foreach (var (g, size) in groups) _bus.Devices[g % _bus.Devices.Count].Groups[g] = new byte[Math.Max(1, (size + 7) / 8)];
        var n = 0;
        if (groups.Count > 0) _talk = new(_ =>
        {
            var (g, size) = groups[n % groups.Count];
            var value = new byte[Math.Max(1, (size + 7) / 8)];
            value[^1] = (byte)(n++ / groups.Count & 1);
            try { _interface.Tell(Telegram.ToGroup(Service.GroupValueWrite, g, value, size < 7).AsSent(_bus.Devices[g % _bus.Devices.Count].Address, false).ToFrame(Telegram.Indication)).Wait(500); }
            // Nobody is there yet.
            catch (Exception e) when (e is NullReferenceException or AggregateException or ObjectDisposedException) { }
        }, null, 1000, 1000);
    }

    public int Devices => _bus.Devices.Count;
    public BusWay Way => new(BusKind.Tunnel, "Lab") { Host = "127.0.0.1", Port = _interface.Port };

    private static int SizeOf(GroupAddress g) => g.ObjectSize is { } size ? (int)size < 7 ? (int)size + 1 : ((int)size - 6) * 8 : 1;

    public void Dispose() { _talk?.Dispose(); _interface.Dispose(); }
}
