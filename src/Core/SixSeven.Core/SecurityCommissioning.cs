using System.Buffers.Binary;
using System.Globalization;
using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>What the security object of a device gets, as Resources has it in 6.3.</summary>
/// <param name="GroupKeys">18 bytes each: the place of the group address in the table of the device, from 1, and its key.</param>
/// <param name="Senders">8 bytes each: the address of a device and the last sequence number it has used.</param>
/// <param name="Flags">One byte for each group object, by its number from 1: 3 when it is signed and encrypted.</param>
public sealed record SecurityTables(byte[] GroupKeys, byte[] Senders, byte[] Flags);

/// <summary>The KNX Data Secure configuration of a device in the project.</summary>
/// <param name="ToolKey">The key that the project has for the device; without one it is not secured.</param>
/// <param name="Fdsk">The key that the device was made with, from its certificate.</param>
/// <param name="GroupKeys">The keys of the group addresses that it is linked to.</param>
/// <param name="Senders">The other devices with one of them, in their order.</param>
public sealed record SecurityPlan(
    ushort Address,
    byte[]? ToolKey,
    byte[]? Fdsk,
    IReadOnlyDictionary<ushort, byte[]> GroupKeys,
    IReadOnlyList<ushort> Senders)
{
    /// <summary>Whether the project wants the device to be secured.</summary>
    public bool IsSecure => ToolKey != null;

    /// <summary>The keys that the device may have: the one of the project first.</summary>
    public IReadOnlyList<byte[]> Keys => [.. new[] { ToolKey, Fdsk }.OfType<byte[]>()];

    /// <summary>The tables for the device, with its group addresses and objects as they are loaded.</summary>
    /// <param name="last">Tells the last sequence number of a device, 0 when it is not known.</param>
    public SecurityTables Tables(DeviceImage image, Func<ushort, ulong>? last = null)
    {
        var keys = new List<byte>();
        for (var i = 0; i < image.Addresses.Count; i++)
            if (GroupKeys.TryGetValue(image.Addresses[i], out var key)) keys.AddRange([(byte)(i + 1 >> 8), (byte)(i + 1), .. key]);
        var senders = new byte[Senders.Count * 8];
        for (var i = 0; i < Senders.Count; i++)
        {
            BinaryPrimitives.WriteUInt64BigEndian(senders.AsSpan(i * 8), last?.Invoke(Senders[i]) ?? 0);
            BinaryPrimitives.WriteUInt16BigEndian(senders.AsSpan(i * 8), Senders[i]);
        }
        // All that there are, so that nothing old stays with one that has no group address any more.
        var flags = new byte[image.Objects.Select(o => o.Number).DefaultIfEmpty(0).Max()];
        foreach (var o in image.Objects) if (o.IsUsed && o.Number > 0 && o.Groups.Any(GroupKeys.ContainsKey)) flags[o.Number - 1] = 3;
        return new([.. keys], senders, flags);
    }

    /// <summary>The key that a device was made with, when the project has its certificate.</summary>
    public static byte[]? FdskOf(KnxProject file, byte[] serial) => FdskOf(file, Convert.ToBase64String(serial));
    private static byte[]? FdskOf(KnxProject file, string serial) => FdsksOf(file).GetValueOrDefault(serial);

    /// <summary>The keys that devices were made with, by their serial numbers in Base64, as far as the project has the certificates.</summary>
    /// <remarks>The certificates are among what is told of the project, and not among its devices: an app puts them there through the SDK.</remarks>
    public static IReadOnlyDictionary<string, byte[]> FdsksOf(KnxProject file)
    {
        var (all, ns) = (new Dictionary<string, byte[]>(StringComparer.Ordinal), file.Information.Name.Namespace);
        foreach (var c in file.Information.Elements(ns + "DeviceCertificates").Elements(ns + "DeviceCertificate"))
            if ((string?)c.Attribute("SerialNumber") is { Length: > 0 } serial && TryKey((string?)c.Attribute("FDSK")) is { } key) all.TryAdd(serial, key);
        return all;
    }

    /// <summary>Whether a device that was loaded by the other plan would get the same keys and the same senders by this one.</summary>
    internal bool IsLike(SecurityPlan other) => Senders.SequenceEqual(other.Senders) && GroupKeys.Count == other.GroupKeys.Count
        && GroupKeys.All(g => other.GroupKeys.TryGetValue(g.Key, out var key) && key.AsSpan().SequenceEqual(g.Value));

    /// <summary>Whether the project has a key for a device.</summary>
    internal static bool IsSecured(KnxProject file, XElement device) => TryKey((string?)device.Element(file.Ns + "Security")?.Attribute("ToolKey")) != null;

    /// <summary>Builds the security plan for a device from the project XML.</summary>
    public static SecurityPlan Of(KnxProject file, XElement device) => Of(file, [device])[device];

    /// <summary>The same for several devices, with one look at the others.</summary>
    public static Dictionary<XElement, SecurityPlan> Of(KnxProject file, IReadOnlyCollection<XElement> devices)
    {
        var ns = file.Ns;
        static int? Number(XElement? e) => (int?)e?.Attribute("Address");
        ushort? AddressOf(XElement device) => Number(device.Ancestors(ns + "Area").FirstOrDefault()) is { } a
            && Number(device.Ancestors(ns + "Line").FirstOrDefault()) is { } l
            && Number(device) is { } d
            ? (ushort)(a << 12 | l << 8 | d) : null;

        // Map GroupAddress Id -> (Address, Key) for secured group addresses.
        var groupById = new Dictionary<string, (ushort Address, byte[] Key)>(StringComparer.Ordinal);
        foreach (var ga in file.Data.Descendants(ns + "GroupAddress"))
            if ((string?)ga.Attribute("Id") is { Length: > 0 } id
                && ushort.TryParse((string?)ga.Attribute("Address"), CultureInfo.InvariantCulture, out var num)
                && TryKey((string?)ga.Attribute("Key")) is { } key)
                groupById[id] = (num, key);

        static IEnumerable<string> LinksOf(XElement co) => (string?)co.Attribute("Links") is { } links
            ? links.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : co.Elements().Where(c => c.Name.LocalName == "Connectors").Elements()
                .Where(c => c.Name.LocalName is "Send" or "Receive")
                .Select(c => (string?)c.Attribute("GroupAddressRefId")).OfType<string>();

        // Many devices are linked with the same ones, and it takes time to look for each.
        var ids = new Dictionary<string, string?>(StringComparer.Ordinal);
        string? ResolveId(string refId) => groupById.ContainsKey(refId) ? refId : ids.TryGetValue(refId, out var id) ? id : ids[refId] = (string?)file.Find(refId)?.Attribute("Id");

        // The secured group addresses that a device is linked with.
        HashSet<string> GroupsOf(XElement device) => [.. (device.Element(ns + "ComObjectInstanceRefs")?.Elements(ns + "ComObjectInstanceRef") ?? []).SelectMany(LinksOf).Select(ResolveId).OfType<string>().Where(groupById.ContainsKey)];

        // Who has them too. Without any there is nothing to look for.
        var groups = devices.ToDictionary(d => d, d => groupById.Count == 0 ? [] : GroupsOf(d));
        var members = groups.Values.SelectMany(g => g).Distinct().ToDictionary(id => id, _ => new List<(XElement Device, ushort Address)>(), StringComparer.Ordinal);
        if (members.Count > 0)
            foreach (var other in file.Data.Descendants(ns + "DeviceInstance"))
                if (AddressOf(other) is { } address)
                    foreach (var id in groups.GetValueOrDefault(other) ?? GroupsOf(other)) if (members.TryGetValue(id, out var of)) of.Add((other, address));

        var certificates = FdsksOf(file);
        return devices.ToDictionary(d => d, device => new SecurityPlan(AddressOf(device) ?? 0, TryKey((string?)device.Element(ns + "Security")?.Attribute("ToolKey")),
            (string?)device.Attribute("SerialNumber") is { Length: > 0 } serial ? certificates.GetValueOrDefault(serial) : null,
            groups[device].Select(id => groupById[id]).DistinctBy(g => g.Address).ToDictionary(g => g.Address, g => g.Key),
            [.. groups[device].SelectMany(id => members[id]).Where(m => m.Device != device).Select(m => m.Address).Distinct().Order()]));
    }

    private static byte[]? TryKey(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try { return Convert.FromBase64String(base64) is { Length: 16 } k ? k : null; }
        catch (FormatException) { return null; }
    }
}

/// <summary>
/// Secures a device: which of its keys it has, the security mode, its tool key and the tables of its security object.
/// The order is the one of the Configuration Procedures, 1.5.4.
/// </summary>
public static class SecurityCommissioning
{
    public const byte PidLoadControl = 5;
    public const byte PidSecurityMode = 51;
    public const byte PidGroupKeyTable = 53;
    public const byte PidIndividualAddressTable = 54;
    public const byte PidToolKey = 56;
    public const byte PidSequenceNumber = 59;
    public const byte PidGoSecurityFlags = 61;
    private const ushort Security = BusDevice.SecurityObject;

    /// <summary>Finds out which of the keys the device has, and goes on with it.</summary>
    /// <exception cref="BusException">It has none of them.</exception>
    public static async Task Authenticate(BusDevice device, IReadOnlyList<byte[]> keys, CancellationToken cancel = default)
    {
        for (var i = 0; i < keys.Count; i++)
        {
            device.ToolKey = keys[i];
            try { await device.Sync(cancel); return; }
            catch (BusException e) when (!e.IsNoBus && i + 1 < keys.Count) { await device.Close(); }
        }
    }

    /// <summary>
    /// Turns the security mode on and gives the device the tool key of the project, if it does not have them yet.
    /// It has to be authenticated.
    /// </summary>
    /// <returns>True when something was changed: the device has started again then, and needs its tables.</returns>
    public static async Task<bool> Enable(BusDevice device, SecurityPlan plan, IProgress<LoadProgress>? progress = null, CancellationToken cancel = default)
    {
        if (plan.ToolKey is not { } toolKey) return false;
        var who = KnxAddress.Individual(device.Address);
        var isNew = !device.ToolKey.AsSpan().SequenceEqual(toolKey);
        var isOn = await device.FunctionState(Security, 1, PidSecurityMode, [0, 0], cancel) is (0, [0, 1, ..]);
        if (!isNew && isOn) return false;

        progress?.Report(new(0, 0, "Activate the security mode"));
        if (!isOn && await device.Function(Security, 1, PidSecurityMode, [0, 0, 1], cancel) is var (code, _) && code != 0)
            throw new RefusedException($"{who} did not activate its security mode{(code is { } c ? $" (error {c:X2})" : "")}.");
        if (isNew)
        {
            // It begins with a small number, also after a reset. The others know a higher one from before.
            if (device.PeerSequence < SecurityRing.Now)
            {
                var now = new byte[8];
                BinaryPrimitives.WriteUInt64BigEndian(now, SecurityRing.Now);
                // Not every device lets it be written. It goes on with its own then.
                try { await device.WritePropertyOf(Security, 1, PidSequenceNumber, 1, 1, now[2..], cancel); } catch (RefusedException) { }
            }
            progress?.Report(new(0, 0, "Write the tool key"));
            await device.ChangeToolKey(toolKey, cancel);
        }
        var time = await device.Reset(1, 0, cancel);
        progress?.Report(new(0, 0, "Restart"));
        await Task.Delay(time < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : time, cancel);
        for (var i = 0; ; i++)
            try { await device.Sync(cancel); return true; }
            // Until it has started it does not answer.
            catch (BusException e) when (!e.IsNoBus && i < 10) { await device.Close(); await Task.Delay(1000, cancel); }
    }

    /// <summary>Loads the keys of the group addresses, those who may send, and what is secured of the group objects.</summary>
    public static async Task Load(BusDevice device, SecurityTables tables, IProgress<LoadProgress>? progress = null, CancellationToken cancel = default)
    {
        progress?.Report(new(0, 3, "Write the group keys"));
        await Tell(device, LoadEvent.Unload, 0, cancel);
        await Tell(device, LoadEvent.Load, 2, cancel);
        await Write(device, PidGroupKeyTable, 18, tables.GroupKeys, cancel);
        progress?.Report(new(1, 3, "Write the security individual address table"));
        await Write(device, PidIndividualAddressTable, 8, tables.Senders, cancel);
        progress?.Report(new(2, 3, "Write the security flags of the group objects"));
        await Write(device, PidGoSecurityFlags, 1, tables.Flags, cancel);
        await Tell(device, LoadEvent.Completed, 1, cancel);
        progress?.Report(new(3, 3, "Security keys loaded"));
    }

    private static async Task Write(BusDevice device, byte property, int size, byte[] data, CancellationToken cancel)
    {
        // Element 0 is how many there are. What it had must not stay behind the new ones; some have forgotten it already.
        try { await device.WritePropertyOf(Security, 1, property, 0, 1, [0, 0], cancel); } catch (RefusedException) { }
        var most = Math.Min((await device.MaxApdu(cancel) - 9) / size, 255);
        if (most < 1) throw new BusException($"The security keys require extended frames. {KnxAddress.Individual(device.Address)} or the interface does not support them.");
        for (var at = 0; at < data.Length / size; at += most)
        {
            var n = Math.Min(most, data.Length / size - at);
            await device.WritePropertyOf(Security, 1, property, at + 1, n, data[(at * size)..((at + n) * size)], cancel);
        }
    }

    /// <summary>The tables count only while the object is loaded.</summary>
    private static async Task Tell(BusDevice device, LoadEvent what, byte wanted, CancellationToken cancel)
    {
        // A control may be told as a function or as a property (Application Layer, 3.4.8.4). Devices are used to the function.
        byte[] data = [(byte)what, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        bool isFunction;
        try
        {
            var (code, now) = await device.Function(Security, 1, PidLoadControl, data, cancel);
            // It tells the new state at once.
            if (code < 0x80 && now is [var at, ..] && at == wanted) return;
            isFunction = code < 0x80;
        }
        catch (RefusedException) { isFunction = false; }
        if (!isFunction) await device.WritePropertyOf(Security, 1, PidLoadControl, 1, 1, data, cancel);
        // It may take 30 seconds; but an error stays one.
        for (var until = Environment.TickCount64 + 30_000; ;)
        {
            var state = isFunction && await device.FunctionState(Security, 1, PidLoadControl, [], cancel) is ( < 0x80, [var told, ..])
                ? told : (await device.PropertyOf(Security, 1, PidLoadControl, cancel: cancel))[0];
            if (state == wanted) return;
            if (state == 3 || Environment.TickCount64 > until) throw new BusException($"{KnxAddress.Individual(device.Address)}: load state of the security object is “{Loader.NameOf(state)}” instead of “{Loader.NameOf(wanted)}”.");
            await Task.Delay(200, cancel);
        }
    }
}
