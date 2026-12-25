using System.Globalization;
using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>Who a device is: as the project has it, or as it tells itself.</summary>
/// <param name="mask">The mask version, that is the kind of its system; null when the project has no program for it.</param>
/// <param name="serial">The serial number; null when it is not known. Old devices have none.</param>
public sealed class DeviceIdentity(ushort? mask, byte[]? serial)
{
    public ushort? Mask => mask;
    public byte[]? Serial => serial;

    /// <summary>The one that the project has.</summary>
    public static DeviceIdentity Of(KnxProject file, XElement device)
    {
        byte[]? serial = null;
        try { serial = (string?)device.Attribute("SerialNumber") is { Length: > 0 } s && Convert.FromBase64String(s) is { Length: 6 } b && b.Any(x => x != 0) ? b : null; } catch (FormatException) { }
        return new((string?)file.ProgramOf(device)?.Xml.Attribute("MaskVersion") is ['M', 'V', '-', .. var id] && ushort.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var m) ? m : null, serial);
    }

    /// <summary>Asks a device itself. Nothing is changed in it.</summary>
    public static async Task<DeviceIdentity> Ask(BusDevice device, CancellationToken cancel = default) => new(await device.Descriptor(cancel), await SerialOf(device, cancel));

    internal static async Task<byte[]?> SerialOf(BusDevice device, CancellationToken cancel)
    {
        // Old ones do not have one.
        try { return await device.TryProperty(0, 11, 1, 1, cancel) is { Length: 6 } s && s.Any(x => x != 0) ? s : null; }
        catch (BusException e) when (!e.IsNoBus && device.IsOpen) { return null; }
    }

    /// <summary>What shows that the device that was found is another one than this one of the project. What one of them does not know shows nothing.</summary>
    public IReadOnlyList<string> Differences(DeviceIdentity found)
    {
        var all = new List<string>();
        if (mask is { } wanted && found.Mask is { } other && other != wanted) all.Add($"it has the mask version {other:X4}, and its program in the project is for {wanted:X4}");
        if (serial is { } known && found.Serial is { } told && !told.AsSpan().SequenceEqual(known)) all.Add($"it has the serial number {Text(told)}, and the one in the project {Text(known)}");
        return all;
    }

    /// <summary>A serial number as it is printed on devices: 00FA:01020304.</summary>
    internal static string Text(byte[] serial) => $"{Convert.ToHexString(serial.AsSpan(0, 2))}:{Convert.ToHexString(serial.AsSpan(2))}";
}
