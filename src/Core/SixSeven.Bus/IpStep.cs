using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace SixSeven.Bus;

/// <summary>A property of the object for KNXnet/IP that the project tells, and not the program of the device.</summary>
/// <param name="Property">Its number in the object.</param>
/// <param name="Count">How many elements the data are.</param>
public sealed record IpSetting(string Name, byte Property, byte[] Data, int Count = 1)
{
    /// <summary>The kind of the object that has them.</summary>
    public const ushort Parameters = 11;
    public const byte Installation = 51, MoreAddresses = 53, Method = 55, Capabilities = 56, Address = 60, Mask = 61, Gateway = 62, Multicast = 66, Ttl = 67, FriendlyName = 76;
    /// <summary>For secure routing: the key, which nobody can read again, whether routing has to be secured, and how late a telegram may come.</summary>
    public const byte BackboneKey = 91, SecuredServices = 94, Latency = 95;
    /// <summary>The family of the KNXnet/IP services for routing.</summary>
    internal const byte Routing = 5;

    /// <summary>The user has asked for it: when the device does not take it, that has to be said.</summary>
    public bool IsNeeded { get; init; }
    /// <summary>The device gets its address from the network, in whichever way it can.</summary>
    public bool IsAutomatic { get; init; }
    /// <summary>It counts only after a restart.</summary>
    public bool NeedsRestart { get; init; }

    public bool IsSame(byte[] got) => IsAutomatic ? got is [var how, ..] && (how & 1) == 0 && how != 0
        // Some give a name only as far as it goes.
        : Property == FriendlyName ? got.AsSpan().TrimEnd((byte)0).SequenceEqual(Data.AsSpan().TrimEnd((byte)0)) : got.AsSpan().SequenceEqual(Data);

    /// <summary>A value of it for people.</summary>
    public string Show(byte[] value) => Property switch
    {
        _ when value.Length == 0 => "–",
        MoreAddresses => string.Join(", ", value.Chunk(2).Where(c => c.Length == 2).Select(c => KnxAddress.Individual(BinaryPrimitives.ReadUInt16BigEndian(c)))),
        Method => value[0] == 1 ? "fixed" : "from the network",
        Address or Mask or Gateway or Multicast when value.Length == 4 => $"{new IPAddress(value)}",
        Ttl => $"{value[0]}",
        BackboneKey => "–",
        SecuredServices => value[0] == 0 ? "open" : "secured",
        Latency when value.Length == 2 => $"{BinaryPrimitives.ReadUInt16BigEndian(value)} ms",
        FriendlyName => Encoding.Latin1.GetString(value).TrimEnd('\0'),
        _ => Convert.ToHexString(value),
    };
}

/// <summary>Writes what of the IP settings is something else in the device.</summary>
public sealed record IpStep(IReadOnlyList<IpSetting> Settings) : LoadStep { public override string Text => "Write the IP settings"; }

public sealed partial class Loader
{
    private readonly List<string> _refused = [];
    private bool _needsRestart;
    /// <summary>The IP settings of the project that the device has not taken.</summary>
    public IReadOnlyList<string> Refused => _refused;

    private byte? _ipObject;
    private bool _hasLooked;
    private async Task<byte?> IpObject(CancellationToken cancel)
    {
        if (!_hasLooked) (_ipObject, _hasLooked) = (await device.Locate(IpSetting.Parameters, 1, cancel), true);
        return _ipObject;
    }

    /// <summary>What the device has for a setting; null when it does not know it.</summary>
    private async Task<byte[]?> Read(byte at, IpSetting s, CancellationToken cancel)
    {
        // This one is asked as a function: one service family at a time.
        if (s.Property == IpSetting.SecuredServices)
            return await device.FunctionState(IpSetting.Parameters, 1, s.Property, [0, 0, IpSetting.Routing], cancel) is (0, [0, IpSetting.Routing, var version, ..]) ? [version] : null;
        if (s.Count == 1) return await device.TryProperty(at, s.Property, 1, 1, cancel);
        // A list tells first how many there are in it.
        var count = await device.TryProperty(at, s.Property, 0, 1, cancel) is [.., var high, var low] ? high << 8 | low : s.Count;
        if (count == 0) return [];
        try { return await device.Property(at, s.Property, 1, Math.Min(count, s.Count), null, cancel); } catch (RefusedException) { return null; }
    }

    private async Task Write(IpStep step, CancellationToken cancel)
    {
        if (await IpObject(cancel) is not { } at) { _refused.AddRange(step.Settings.Where(s => s.IsNeeded).Select(s => s.Name)); return; }
        var hasKey = false;
        foreach (var s in step.Settings)
        {
            if (s.Property == IpSetting.BackboneKey)
            {
                HasBegun = true;
                // It must not be heard by others, and the device does not tell the one that it has.
                if (device.ToolKey != null)
                    try { await device.WritePropertyOf(IpSetting.Parameters, 1, s.Property, 1, 1, s.Data, cancel); hasKey = true; } catch (RefusedException) { }
                if (!hasKey) _refused.Add(s.Name);
                continue;
            }
            // Secured without the key it would hear nobody.
            if (s.Property == IpSetting.SecuredServices && s.Data[0] != 0 && !hasKey) { _refused.Add(s.Name); continue; }
            var got = await Read(at, s, cancel);
            if (got != null && s.IsSame(got)) continue;
            var isTaken = got != null;
            if (isTaken)
                try { isTaken = await Write(at, s, got!, cancel); } catch (RefusedException) { isTaken = false; }
            if (isTaken) _needsRestart |= s.NeedsRestart;
            else if (s.IsNeeded) _refused.Add(s.Name);
        }
    }

    private async Task<bool> Write(byte at, IpSetting s, byte[] got, CancellationToken cancel)
    {
        HasBegun = true;
        var data = s.Data;
        if (s.Property == IpSetting.SecuredServices) return await device.Function(IpSetting.Parameters, 1, s.Property, [0, 0, IpSetting.Routing, .. data], cancel) is (0, _);
        // All the ways that it has: BootP, DHCP and to choose one itself. Each of them has DHCP or BootP.
        if (s.IsAutomatic) data = [await device.TryProperty(at, IpSetting.Capabilities, 1, 1, cancel) is [var can, ..] && (can & 7) != 0 ? (byte)((can & 7) << 1) : (byte)4];
        var size = data.Length / s.Count;
        // Tunnels are told one by one: each may be in use.
        var most = s.Property == IpSetting.MoreAddresses ? 1 : Math.Clamp((await device.MaxApdu(cancel) - 5) / size, 1, 15);
        for (var i = 0; i < s.Count; i += most)
        {
            var n = Math.Min(most, s.Count - i);
            var piece = data[(i * size)..((i + n) * size)];
            if (got.Length >= (i + n) * size && got.AsSpan(i * size, n * size).SequenceEqual(piece)) continue;
            if (!(await device.WriteProperty(at, s.Property, i + 1, n, piece, cancel)).AsSpan().SequenceEqual(piece)) return false;
        }
        return true;
    }

    /// <summary>What of a setting the device has otherwise; null when it is right, or when the device need not have it.</summary>
    private async Task<LoadDifference?> Compare(LoadPart part, IpSetting s, CancellationToken cancel)
    {
        var got = await IpObject(cancel) is { } at ? await Read(at, s, cancel) : null;
        if (got == null) return s.IsNeeded ? new(part, [], $"{Who} does not have this setting: {s.Name}.") : null;
        return s.IsSame(got) ? null : new(part, got, null);
    }
}
