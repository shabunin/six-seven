using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.Project;

namespace GatewayApp;

/// <summary>The lamps on the line of a gateway. No parameter holds them, so the app keeps them in the project as data of its own.</summary>
internal sealed class Line
{
    // Where the gateway answers questions about its lamps, and what it can be asked.
    private const byte Object = 5, Property = 200, Who = 1, Blinks = 2;
    // A lamp with a group is told apart only when the gateway works in groups.
    private const uint InGroups = 1;
    private static readonly string[] Kinds = ["Fluorescent", "Emergency", "", "", "", "", "LED"];

    private readonly App _app;
    private readonly Device _device;

    public Line(App app, Device device)
    {
        (_app, _device) = (app, device);
        if (Kept is { } kept) Take(Encoding.UTF8.GetString(kept.Data));
    }

    public ObservableCollection<Lamp> Lamps { get; } = [];
    /// <summary>A lamp has come, has gone, or is in another group.</summary>
    public event Action? Changed;

    public ParameterInstanceRef Setting(string name) => _device.ParameterInstanceRefs.FindByName(name);

    private string DataName => $"lamps-{_device.IndividualAddressString}";
    private AddinData? Kept => _app.Context.Project.AddinData.Cast<AddinData>().FirstOrDefault(d => d.Name == DataName);

    /// <summary>What a file has, and the data in the project too: a line for each lamp.</summary>
    public string All => string.Join('\n', Lamps.OrderBy(l => l.Number).Select(l => $"{l.Number};{l.Kind};{l.Group};{l.Name}"));

    private void Take(string all)
    {
        Lamps.Clear();
        foreach (var part in all.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split(';', 4)))
            Add(part.Length == 4 ? new() { Number = int.Parse(part[0]), Kind = part[1], Group = int.Parse(part[2]), Name = part[3] } : throw new InvalidDataException("This is no list of lamps."));
    }

    private void Add(Lamp lamp)
    {
        lamp.PropertyChanged += (_, _) => Keep();
        Lamps.Add(lamp);
    }

    /// <summary>Writes the lamps into the project. How many there are goes to its parameter a little later, and from another thread.</summary>
    private void Keep()
    {
        var data = Encoding.UTF8.GetBytes(All);
        if (Kept is { } kept) kept.Data = data; else _app.Context.Project.AddinData.Add(DataName, data);
        Changed?.Invoke();
        var count = (byte)Lamps.Count;
        if (Convert.ToInt32(Setting("lamps").Value) != count) Task.Run(async () => { await Task.Delay(300); Setting("lamps").Value = count; });
    }

    public void Import(string file) { Take(File.ReadAllText(file)); Keep(); }
    public void Export(string file) => File.WriteAllText(file, All);
    public void Clear() { Lamps.Clear(); Keep(); }
    public void Remove(Lamp lamp) { Lamps.Remove(lamp); Keep(); }

    /// <summary>Does something with the gateway, or tells why that is not possible.</summary>
    /// <returns>What there is to say about it.</returns>
    private static async Task<string> With(Device device, Func<DeviceManagement, Task<string>> work, CancellationToken stop = default)
    {
        try
        {
            if (await ((Root)device.Root).CreateDeviceManagementAsync(device, false) is not { } gateway) return "There is no connection to the bus";
            await using (gateway)
            {
                await gateway.ConnectAsync(stop);
                // Somebody may have put another device there.
                var hardware = await gateway.ReadPropertyAsync(0, InterfaceObjectPropertyIds.PID_HARDWARE_TYPE, PropType.PDT_GENERIC_06, 1, 1, null!, stop);
                return hardware.SequenceEqual(device.Hardware2Program.ApplicationProgram.HardwareType) ? await work(gateway) : $"This is another device: {Convert.ToHexString(hardware)}";
            }
        }
        catch (OnlineManagementException e) { return $"The gateway does not answer: {e.Message}"; }
    }

    /// <summary>Asks the gateway for one lamp after the other.</summary>
    /// <param name="at">Told before each one, with its number.</param>
    public async Task<string> Search(Action<int> at, CancellationToken stop)
    {
        // The value of a choice is the number of what is chosen.
        var isInGroups = Setting("operation").Value is InGroups;
        try
        {
            return await With(_device, async gateway =>
            {
                Lamps.Clear();
                for (byte n = 0; n < 64; n++)
                {
                    stop.ThrowIfCancellationRequested();
                    at(n);
                    var (code, answer) = await gateway.InvokeFunctionPropertyAsync(Object, Property, [0, Who, n]);
                    if (code == 0 && answer is [var kind, var group, ..])
                        Add(new() { Number = n, Kind = Kinds.ElementAtOrDefault(kind) ?? "Unknown", Name = _app.AreNamesShort ? $"L{n}" : $"Lamp {n}", Group = isInGroups ? group : 0 });
                }
                at(64);
                Keep();
                return $"{Lamps.Count} lamps found";
            }, stop);
        }
        catch (OperationCanceledException) { Keep(); return $"Stopped, {Lamps.Count} lamps found"; }
    }

    /// <summary>Lets the lamps of a group blink.</summary>
    public Task<string> Blink(int group) => With(_device, async gateway =>
        (await gateway.InvokeFunctionPropertyAsync(Object, Property, [0, Blinks, (byte)group])).Item1 == 0 ? $"Group {group} blinks" : $"Group {group} has no lamps");

    /// <summary>Asks another gateway of the project how many lamps it has. That is not what this panel is for.</summary>
    public Task<string> AskOther()
    {
        var other = _app.Context.Project.DefaultInstallation.AllDevices.Cast<Device>().FirstOrDefault(d => d != _device && d.Hardware2Program?.ApplicationProgram == _device.Hardware2Program.ApplicationProgram);
        return other == null ? Task.FromResult("There is no other gateway") : With(other, async gateway =>
        {
            var count = 0;
            for (byte n = 0; n < 64; n++) if ((await gateway.InvokeFunctionPropertyAsync(Object, Property, [0, Who, n])).Item1 == 0) count++;
            return $"{other.IndividualAddressString} has {count} lamps";
        });
    }
}
