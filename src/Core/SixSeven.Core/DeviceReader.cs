using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>What something is about that a device tells of itself.</summary>
public enum DevicePart { General, Program, Groups }

/// <summary>One thing that a device has told of itself.</summary>
public sealed record DeviceFact(string Name, string Value, DevicePart Part = DevicePart.General);

/// <summary>What a device has told.</summary>
/// <param name="Groups">The group addresses of each of its group objects, by the numbers of the objects.</param>
public sealed record DeviceReport(ushort Address, ushort Mask, IReadOnlyList<DeviceFact> Facts, IReadOnlyList<(int Object, IReadOnlyList<ushort> Addresses)>? Groups);

/// <summary>
/// Reads what every device has, wherever its kind of system keeps it: the master data of the project tell for
/// each mask version what is in which property or memory.
/// </summary>
public sealed class DeviceReader
{
    private readonly XElement _master;
    private readonly XNamespace _ns;
    private readonly XElement? _mask;
    private readonly BusDevice _device;
    private readonly Func<int, int, int, string?>? _programs;

    /// <param name="programs">Tells what a program is called by its manufacturer, its number and its version. Null when nobody knows.</param>
    public DeviceReader(XElement master, BusDevice device, ushort mask, Func<int, int, int, string?>? programs = null)
    {
        (_master, _ns, _device, _programs, Mask) = (master, master.Name.Namespace, device, programs, mask);
        _mask = _master.Element(_ns + "MaskVersions")?.Elements().FirstOrDefault(m => Read(m, "Id") == $"MV-{mask:X4}");
    }

    public ushort Mask { get; }

    /// <summary>The kind of system in words.</summary>
    public static string NameOf(XElement? master, ushort mask) =>
        master?.Element(master.Name.Namespace + "MaskVersions")?.Elements().FirstOrDefault(m => Read(m, "Id") == $"MV-{mask:X4}") is { } m && Read(m, "Name") is { Length: > 0 } name ? $"{mask:X4} ({name})" : $"{mask:X4}";

    private static string? Read(XElement e, string name) => (string?)e.Attribute(name);
    private static uint Number(XElement e, string name) => uint.TryParse(Read(e, name), CultureInfo.InvariantCulture, out var n) ? n : 0;

    // ------------------------------------------------------------ resources

    // A kind of device may have several sets: which of them is meant can only be told by its program. What there is in any of them is tried in order.
    private IEnumerable<XElement> Find(string name) => (_mask?.Elements(_ns + "HawkConfigurationData") ?? []).Elements(_ns + "Resources").Elements().Where(r => Read(r, "Name") == name && Read(r, "Access")?.Contains("remote") != false);

    public bool Has(string name) => Find(name).Any();

    /// <summary>What is kept under a name, null when the device has no such thing or does not give it.</summary>
    /// <param name="count">How much of it, when that is not what the master data say.</param>
    public async Task<(byte[] Data, string Flavour)?> Read(string name, int? count = null, CancellationToken cancel = default)
    {
        foreach (var r in Find(name))
            try
            {
                var (at, kind) = (r.Element(_ns + "Location")!, r.Element(_ns + "ResourceType"));
                var size = count ?? (kind == null ? 1 : (int)Number(kind, "Length"));
                if (await Read(at, size, cancel) is { Length: > 0 } data) return (data, kind == null ? "" : Read(kind, "Flavour") ?? "");
            }
            catch (RefusedException) { }
        return null;
    }

    private async Task<byte[]?> Read(XElement at, int size, CancellationToken cancel)
    {
        var (start, id) = (Number(at, "StartAddress"), Number(at, "PropertyID"));
        var of = (ushort)Number(at, "InterfaceObjectRef");
        switch (Read(at, "AddressSpace"))
        {
            case "Constant": return [(byte)start];
            case "StandardMemory": return await _device.Memory(start, size, null, cancel);
            case "UserMemory": return await _device.UserMemory(start, size, null, cancel);
            case "LcSlaveMemory": return await _device.RouterMemory(false, (ushort)start, size, null, cancel);
            case "LcFilterMemory": return await _device.RouterMemory(true, (ushort)start, size, null, cancel);
            case "ADC": return BigEndian(await _device.Adc((int)start, 1, cancel));
            case "SystemProperty": return await Property((byte)of, (byte)id, (int)start + 1, size, cancel);
            // Here it is the kind of the object, and not its place.
            case "Property" when await _device.Locate(of, Math.Max(1, (int)Number(at, "Occurrence")), cancel) is { } index: return await Property(index, (byte)id, (int)start + 1, size, cancel);
            case "Pointer" when Read(at, "PtrResource") is { } pointer && await Read(pointer, null, cancel) is var (p, flavour):
                return await _device.Memory((uint)((flavour == "Ptr_StandardMemory100" ? 0x100 : 0) + Whole(p)), size, null, cancel);
            case "RelativeMemory": return await _device.Memory((uint)Whole(await _device.Property((byte)of, 7, cancel: cancel)) + start, size, null, cancel);
            default: return null;
        }
    }

    /// <summary>Puts the device into programming mode, as if somebody had pressed its button, or ends that.</summary>
    /// <returns>False when it has no such thing.</returns>
    public async Task<bool> SetProgramming(bool isOn, CancellationToken cancel = default)
    {
        foreach (var r in Find("ProgrammingMode"))
            try
            {
                var at = r.Element(_ns + "Location")!;
                if (await Read(at, 1, cancel) is not [var was]) continue;
                if ((was & 1) != 0 == isOn) return true;
                // In memory the highest bit makes the number of ones even.
                var now = (byte)(was ^ (Read(at, "AddressSpace") == "StandardMemory" ? 0x81 : 1));
                switch (Read(at, "AddressSpace"))
                {
                    case "StandardMemory": await _device.WriteMemory(Number(at, "StartAddress"), [now], true, null, cancel); return true;
                    case "SystemProperty": await _device.WriteProperty((byte)Number(at, "InterfaceObjectRef"), (byte)Number(at, "PropertyID"), 1, 1, [now], cancel); return true;
                    case "Property" when await _device.Locate((ushort)Number(at, "InterfaceObjectRef"), Math.Max(1, (int)Number(at, "Occurrence")), cancel) is { } index: await _device.WriteProperty(index, (byte)Number(at, "PropertyID"), 1, 1, [now], cancel); return true;
                }
            }
            catch (RefusedException) { }
        return false;
    }

    private async Task<byte[]> Property(byte index, byte id, int start, int size, CancellationToken cancel)
    {
        var first = await _device.Property(index, id, start, 1, null, cancel);
        // Some keep it as one, others letter by letter.
        return first.Length >= size || first.Length == 0 ? first : [.. first, .. await _device.Property(index, id, start + 1, (size + first.Length - 1) / first.Length - 1, null, cancel)];
    }

    private static byte[] BigEndian(int n) => [(byte)(n >> 8), (byte)n];
    private static long Whole(ReadOnlySpan<byte> data) { long n = 0; foreach (var b in data) n = n << 8 | b; return n; }

    // ------------------------------------------------------------ the report

    private static readonly string[] Loads = ["Unloaded", "Loaded", "Loading", "Error", "Unloading", "Load completing"], Runs = ["Halted", "Running", "Ready", "Terminated", "Starting", "Shutting down"];

    /// <summary>Asks for one thing after the other, and keeps what the device has told.</summary>
    private sealed class Asking(DeviceReader reader, IProgress<string>? progress, CancellationToken cancel)
    {
        public List<DeviceFact> Facts { get; } = [new("Mask version", NameOf(reader._master, reader.Mask))];

        public async Task Add(string name, string resource, Func<byte[], string, string?> text, DevicePart part = DevicePart.General)
        {
            progress?.Report(name);
            if (await reader.Read(resource, null, cancel) is var (data, flavour) && text(data, flavour) is { } value) Facts.Add(new(name, value, part));
        }

        /// <summary>Who has made it, and which one of all it is.</summary>
        public async Task AddMaker()
        {
            await Add("Manufacturer", "DeviceManufacturerId", (b, _) => reader.Manufacturer((int)Whole(b)));
            await Add("Serial number", "DeviceSerialNumber", (b, _) =>
            {
                if (b.Length < 6) return null;
                // It begins with who has made it, for those that do not tell it otherwise.
                if (Facts.All(f => f.Name != "Manufacturer")) Facts.Add(new("Manufacturer", reader.Manufacturer(b[0] << 8 | b[1])));
                return $"{Convert.ToHexString(b, 0, 2)}:{Convert.ToHexString(b, 2, 4)}";
            });
        }

        public Task AddProgram() => Add("Application program", "ApplicationId", (b, _) => reader.Program(b), DevicePart.Program);
    }

    /// <summary>Only what one needs to know a device again: who has made it, its serial number and its program. It takes a moment, where a whole report takes seconds.</summary>
    /// <param name="mask">What it has answered already to who looked for it.</param>
    public static async Task<DeviceReport> Identity(KnxProject project, BusDevice device, ushort mask, CancellationToken cancel = default)
    {
        var all = new Asking(new(project.Master, device, mask, project.NameOfProgram), null, cancel);
        await all.AddMaker();
        await all.AddProgram();
        return new(device.Address, mask, all.Facts, null);
    }

    /// <summary>All that a device tells of itself, with the names that the project knows.</summary>
    /// <param name="isWithGroups">True to read which group addresses it has too.</param>
    public static Task<DeviceReport> Report(KnxProject project, BusDevice device, bool isWithGroups, IProgress<string>? progress = null, CancellationToken cancel = default) =>
        Report(project.Master, device, isWithGroups, progress, project.NameOfProgram, cancel);

    internal static async Task<DeviceReport> Report(XElement master, BusDevice device, bool isWithGroups, IProgress<string>? progress, Func<int, int, int, string?>? programs, CancellationToken cancel)
    {
        progress?.Report("Mask version");
        var mask = await device.Descriptor(cancel);
        var r = new DeviceReader(master, device, mask, programs);
        var all = new Asking(r, progress, cancel);
        Task Add(string name, string resource, Func<byte[], string, string?> text, DevicePart part = DevicePart.General) => all.Add(name, resource, text, part);
        await all.AddMaker();
        await Add("Order number", "DeviceOrderId", (b, _) => Letters(b));
        await Add("Hardware type", "HardwareType", (b, _) => Convert.ToHexString(b));
        await Add("Firmware version", "FirmwareVersion", (b, _) => b.Length < 2 ? null : $"[{b[0] >> 3}] {(b[0] & 7) << 2 | b[1] >> 6}.{b[1] & 63}");
        await all.AddProgram();
        await Add("Application program 2", "PeiprogId", (b, _) => b.All(x => x == 0) ? null : r.Program(b), DevicePart.Program);
        await Add("Programming mode", "ProgrammingMode", (b, _) => (b[0] & 1) != 0 ? "On" : "Off");
        foreach (var (name, resource, part) in new[] { ("Address table", "GroupAddressTableLoadStatus", DevicePart.Groups), ("Association table", "GroupAssociationTableLoadStatus", DevicePart.Groups), ("Group object table", "GroupObjectTableLoadStatus", DevicePart.Groups), ("Application", "ApplicationLoadStatus", DevicePart.Program), ("Application 2", "PeiprogLoadStatus", DevicePart.Program) })
            await Add(name, resource, (b, _) => (b[0] & 15) < Loads.Length ? Loads[b[0] & 15] : $"{b[0]:X2}", part);
        foreach (var (name, resource) in new[] { ("Application state", "ApplicationRunStatus"), ("Application 2 state", "PeiprogRunStatus") })
            await Add(name, resource, (b, f) => f != "RunControl_Bcu1" && (b[0] & 15) < Runs.Length ? Runs[b[0] & 15] : null, DevicePart.Program);
        // The bits are set when all is well.
        await Add("Errors", "RunError", (b, _) => b[0] == 0xFF ? "None" : $"{(byte)~b[0]:X2}", DevicePart.Program);
        await Add("Bus voltage", "DeviceBusVoltage", (b, _) => r.IsFirst ? $"{Whole(b) * 0.15:0.0} V" : null);
        IReadOnlyList<(int, IReadOnlyList<ushort>)>? groups = null;
        if (isWithGroups)
        {
            progress?.Report("Group addresses");
            groups = await r.Groups(cancel);
        }
        return new(device.Address, mask, all.Facts, groups);
    }

    // The scale of the measurement is known for these.
    private bool IsFirst => _mask != null && Read(_mask, "ManagementModel") is "Bcu1" or "Bcu2";

    private static string? Letters(byte[] b)
    {
        var text = Encoding.Latin1.GetString(b).Trim('\0', '\xFF', ' ');
        if (text.Length == 0) return null;
        // Some have a number there, and others have one behind the letters.
        var letters = new string([.. text.TakeWhile(c => c is > ' ' and <= '~')]);
        return letters.Length == text.Length || !text.Any(char.IsControl) ? text : letters.Length < 3 ? Convert.ToHexString(b) : $"{letters} ({Convert.ToHexString(b)})";
    }

    private string Manufacturer(int number) =>
        _master.Element(_ns + "Manufacturers")?.Elements().FirstOrDefault(m => Read(m, "Id") == $"M-{number:X4}") is { } m && Read(m, "Name") is { } name ? $"{name} ({number:X4})" : $"{number:X4}";

    private string? Program(byte[] b)
    {
        // The older ones have one byte for the manufacturer.
        if (b.Length < 4 || b.All(x => x == 0) || b.All(x => x == 255)) return null;
        var (maker, number, version) = b.Length > 4 ? (b[0] << 8 | b[1], b[2] << 8 | b[3], b[4]) : (b[0], b[1] << 8 | b[2], b[3]);
        var numbers = $"M-{maker:X4}, {number:X4} V{version >> 4}.{version & 15}";
        return _programs?.Invoke(maker, number, version) is { Length: > 0 } name ? $"{name} ({numbers})" : numbers;
    }

    // ------------------------------------------------------------ group addresses

    /// <summary>The group addresses in the order in which the device has them, null when it does not give them.</summary>
    public async Task<IReadOnlyList<ushort>?> Addresses(CancellationToken cancel = default)
    {
        if (await Read("GroupAddressTable", null, cancel) is not var (head, flavour)) return null;
        // The older ones count their own address as the first, and have a byte for the number.
        var isOld = flavour != "AddressTable_SystemB";
        if (!isOld && head.Length < 2) return null;
        var n = isOld ? head[0] : head[0] << 8 | head[1];
        if (n == 0 || isOld && n == 255) return [];
        if (await Read("GroupAddressTable", (isOld ? 1 : 2) + 2 * n, cancel) is not var (all, _)) return null;
        return [.. Enumerable.Range(0, n).Select(i => BinaryPrimitives.ReadUInt16BigEndian(all.AsSpan((isOld ? 1 : 2) + 2 * i))).Skip(isOld ? 1 : 0)];
    }

    /// <summary>The group addresses of each group object.</summary>
    public async Task<IReadOnlyList<(int Object, IReadOnlyList<ushort> Addresses)>?> Groups(CancellationToken cancel = default)
    {
        if (await Addresses(cancel) is not { } addresses) return null;
        if (await Read("GroupAssociationTable", null, cancel) is not var (head, flavour)) return null;
        var isNew = flavour == "AssociationTable_SystemB";
        if (isNew && head.Length < 2) return null;
        var n = isNew ? head[0] << 8 | head[1] : head[0];
        if (n == 0 || !isNew && n == 255) return [];
        var (first, size) = isNew ? (2, 4) : (1, 2);
        if (await Read("GroupAssociationTable", first + size * n, cancel) is not var (all, _)) return null;
        return [.. Enumerable.Range(0, n).Select(i => all.AsMemory(first + size * i, size).ToArray())
            .Select(e => isNew ? (Address: e[0] << 8 | e[1], Object: e[2] << 8 | e[3]) : (Address: e[0], Object: e[1]))
            .Where(e => e.Address >= 1 && e.Address <= addresses.Count)
            .GroupBy(e => e.Object, e => addresses[e.Address - 1]).OrderBy(g => g.Key).Select(g => (g.Key, (IReadOnlyList<ushort>)[.. g]))];
    }
}
