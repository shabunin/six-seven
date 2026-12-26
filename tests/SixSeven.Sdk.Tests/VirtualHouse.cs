using System.Xml.Linq;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>The devices of a project as they are in a house. What was loaded into them can be compared with what the project says of it.</summary>
internal sealed class VirtualHouse
{
    private const string Address = "IndividualAddressLoaded", Program = "ApplicationProgramLoaded", Parameters = "ParametersLoaded", Groups = "CommunicationPartLoaded";
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public VirtualHouse() => Link = new(Bus);

    public VirtualBus Bus { get; } = new();
    public VirtualLink Link { get; }

    /// <summary>The device at an address. Somebody puts a new one there when there is none.</summary>
    public VirtualDevice At(ushort address)
    {
        if (Bus.Devices.Find(d => d.Address == address) is { } known) return known;
        var made = new VirtualDevice(address).Empty(0, 0, 0, 0, 0, 0);
        Bus.Devices.Add(made);
        return made;
    }

    public static bool Has(XElement device, string mark) => (string?)device.Attribute(mark) == "true";
    /// <summary>The marks of the address, the program, the parameters and the group addresses.</summary>
    public static bool IsMark(XAttribute a) => a.Name.LocalName is Address or Program or Parameters or Groups;
    public static string Marks(XElement device) => string.Concat(new[] { (Address, 'A'), (Program, 'P'), (Parameters, 'p'), (Groups, 'g') }.Select(m => Has(device, m.Item1) ? m.Item2 : '-'));
    /// <summary>What the usual download does.</summary>
    public static DeviceTask Usual(XElement device) => Has(device, Address) ? DeviceTask.Partial : DeviceTask.Program;

    /// <summary>Loads a device, and notes it in the project.</summary>
    /// <param name="until">It is stopped after so many telegrams that write into the memory.</param>
    /// <param name="meanwhile">What is done to the project while the device is loaded.</param>
    public async Task Load(KnxProject file, XElement device, DeviceTask? task = null, int until = int.MaxValue, Action? meanwhile = null)
    {
        var job = new DeviceJob(file, device, task ?? Usual(device));
        At(job.Address);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        void Count(Telegram t) { if (t.Service == Service.MemoryWrite && --until <= 0) stop.Cancel(); }
        Link.Received += Count;
        meanwhile?.Invoke();
        try { await job.Run(Link, cancel: stop.Token); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { Link.Received -= Count; job.Note(); }
    }

    /// <summary>Puts a device back to what it was when it was made. It has no address then.</summary>
    public void Reset(KnxProject file, XElement device)
    {
        var address = new DeviceJob(file, device, DeviceTask.Compare).Address;
        Bus.Devices.RemoveAll(d => d.Address == address);
        DeviceJob.NoteReset(file, device);
    }

    /// <summary>Compares a device with the project.</summary>
    public async Task<DeviceComparison> Compare(KnxProject file, XElement device)
    {
        var job = new DeviceJob(file, device, DeviceTask.Compare);
        At(job.Address);
        await job.Run(Link, cancel: Cancel);
        return job.Comparison();
    }

    /// <summary>The results of comparing that nobody has noted yet.</summary>
    private readonly List<(KnxProject File, DeviceComparison Found)> _found = [];

    /// <summary>What was stopped halfway does not run, even if all of its memory is right.</summary>
    private static bool Runs(VirtualDevice device, byte part) => device.Properties[(part, 5)].Data[0] == 1;

    /// <summary>The devices that have something else than the project says, and that the usual download would not put right.</summary>
    public async Task<IReadOnlyList<string>> Wrong(KnxProject file)
    {
        var wrong = new List<string>();
        foreach (var d in file.Data.Descendants(file.Ns + "DeviceInstance").Where(d => Has(d, Address) && d.Ancestors(file.Ns + "Line").Any() && d.Attribute("Address") != null).ToList())
        {
            var job = new DeviceJob(file, d, DeviceTask.Compare);
            var who = $"{(string?)d.Attribute("Id")} at {KnxAddress.Individual(job.Address)} with {Marks(d)}";
            if (Bus.Devices.Find(v => v.Address == job.Address) is not { } device) { wrong.Add($"{who}: nobody is there"); continue; }
            await job.Run(Link, cancel: Cancel);
            // What was stopped halfway does not run. The usual download sees that, and loads all of the program then.
            var parts = job.Differences.Select(x => x.Part is { IsState: true, Object: 4 } ? DeviceParts.Parameters : DownloadPlan.PartOf(x.Part)).ToHashSet();
            for (byte i = 1; i <= 4; i++) if (!Runs(device, i)) Assert.Contains(job.Differences, x => x.Part.IsState && x.Part.Object == i);
            if (Marks(d).Contains('-', StringComparison.Ordinal))
                parts.ExceptWith(new DeviceJob(file, d, DeviceTask.Partial).Plan!.Kind switch
                {
                    DownloadKind.Full => Enum.GetValues<DeviceParts>(),
                    DownloadKind.Groups => [DeviceParts.Groups],
                    DownloadKind.Parameters => [DeviceParts.Parameters],
                    _ => [DeviceParts.Parameters, DeviceParts.Groups],
                });
            if (parts.Count > 0) wrong.Add($"{who}: it has other {string.Join(", ", parts)}");
        }
        return wrong;
    }

    /// <summary>Somebody goes through the house, and does something to a device.</summary>
    /// <param name="meanwhile">What may be done to the project while a device is loaded.</param>
    /// <returns>What it was.</returns>
    public async Task<string> Visit(KnxProject file, Whims whims, Action meanwhile)
    {
        bool HasAddress(XElement d) => d.Document != null && d.Ancestors(file.Ns + "Line").Any() && d.Attribute("Address") != null;
        var all = file.Data.Descendants(file.Ns + "DeviceInstance").Where(HasAddress).ToList();
        if (all.Count == 0) return "nothing";
        var d = all[whims.Next(all.Count)];
        var what = whims.Next(11);
        var at = KnxAddress.Individual(new DeviceJob(file, d, DeviceTask.Compare).Address);
        switch (what)
        {
            // Others may take one out until it is its turn.
            case 0: foreach (var one in all) if (HasAddress(one)) await Load(file, one); break;
            case 1: await Load(file, d, until: 1 + whims.Next(5)); break;
            case 2: await Load(file, d, meanwhile: meanwhile); break;
            case 3: await Load(file, d, until: 1 + whims.Next(5), meanwhile: meanwhile); break;
            // A part goes only into a device that has the rest.
            case 4 when Has(d, Address) && Has(d, Program): await Load(file, d, DeviceTask.Parameters); break;
            case 5 when Has(d, Address) && Has(d, Program): await Load(file, d, DeviceTask.Groups); break;
            case 6: await Load(file, d, DeviceTask.Unload); break;
            case 7: Reset(file, d); break;
            // Comparing looks at the memory only.
            case 8 when Bus.Devices.Find(v => v.Address == new DeviceJob(file, d, DeviceTask.Compare).Address) is { } known && Enumerable.Range(1, 4).All(i => Runs(known, (byte)i)):
                var found = await Compare(file, d);
                if (whims.Next(2) == 0) found.Note(); else _found.Add((file, found));
                break;
            // Another one that was compared some time ago is noted now.
            case 10 when _found.FindIndex(f => f.File == file) is >= 0 and var n: _found[n].Found.Note(); _found.RemoveAt(n); break;
            default: await Load(file, d); break;
        }
        return $"{what} {(string?)d.Attribute("Id")} at {at} {Marks(d)}";
    }
}
