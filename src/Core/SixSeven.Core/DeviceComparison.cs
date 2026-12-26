using System.Buffers.Binary;
using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>The parts of a device that are loaded for themselves. The project keeps for each whether that is done.</summary>
[Flags]
public enum DeviceParts { None = 0, Address = 1, Program = 2, Parameters = 4, Groups = 8, Settings = 16 }

public enum DeviceMatch
{
    /// <summary>The device has what the project has.</summary>
    Same,
    Different,
    /// <summary>Only parameters are different, and the manufacturer does not say that these may be compared: the device may have changed them itself.</summary>
    Doubtful,
    /// <summary>Nobody has answered at the address.</summary>
    Missing,
    /// <summary>The device could not be read.</summary>
    Failed,
}

/// <summary>Something that a device has otherwise than the project.</summary>
/// <param name="Object">The number of the group object that it is about.</param>
public sealed record DeviceFinding(DeviceParts Part, string Name, string Wanted, string Got, int? Object = null);

/// <summary>What has come out when a device was compared with the project.</summary>
public sealed class DeviceComparison
{
    private static readonly (DeviceParts Part, string Flag, string Name)[] Flags =
    [
        (DeviceParts.Address, "IndividualAddressLoaded", "Adr"), (DeviceParts.Program, "ApplicationProgramLoaded", "Prg"), (DeviceParts.Parameters, "ParametersLoaded", "Par"),
        (DeviceParts.Groups, "CommunicationPartLoaded", "Grp"), (DeviceParts.Settings, "MediumConfigLoaded", "Cfg"),
    ];

    private readonly KnxProject _file;
    private readonly XElement _device;
    private readonly string? _modified;
    private readonly long _taken;
    private readonly FilterTable? _filter;

    /// <param name="modified">When the device was changed the last time before it was compared.</param>
    /// <param name="taken">When that was, by the clock of the marks.</param>
    internal DeviceComparison(KnxProject file, XElement device, string? modified, long taken, FilterTable? filter, DeviceMatch match, string? error, IReadOnlyList<DeviceFinding> findings, DeviceParts known, DeviceParts loaded) =>
        (_file, _device, _modified, _taken, _filter, Match, Error, Findings, Known, Loaded) = (file, device, modified, taken, filter, match, error, findings, known, loaded);

    /// <summary>One that was not compared at all.</summary>
    public static DeviceComparison Failed(KnxProject file, XElement device, string why) => new(file, device, null, 0, null, DeviceMatch.Failed, why, [], DeviceParts.None, DeviceParts.None);

    public DeviceMatch Match { get; }
    /// <summary>Why the device could not be compared.</summary>
    public string? Error { get; }
    public IReadOnlyList<DeviceFinding> Findings { get; }
    /// <summary>The parts of which it is known now whether the device has them.</summary>
    public DeviceParts Known { get; }
    /// <summary>The parts that the device has as the project has them.</summary>
    public DeviceParts Loaded { get; }

    public string Text => Match switch
    {
        DeviceMatch.Same => "It has what the project has",
        DeviceMatch.Missing => "It was not found",
        DeviceMatch.Failed => Error ?? "It could not be compared",
        _ => $"{(Findings.Count == 1 ? "1 difference" : $"{Findings.Count} differences")}: {string.Join(", ", Findings.Select(f => NameOf(f.Part)).Distinct())}",
    };

    private static string NameOf(DeviceParts part) => part switch { DeviceParts.Address => "serial number", DeviceParts.Program => "program", DeviceParts.Parameters => "parameters", DeviceParts.Groups => "group addresses", _ => "IP settings" };

    private bool Has(string flag) => (string?)_device.Attribute(flag) is "true" or "1";

    /// <summary>What the project thinks otherwise of the parts, such as “+Prg -Grp”.</summary>
    public string Changes => string.Join(' ', Flags.Where(f => Known.HasFlag(f.Part) && Has(f.Flag) != Loaded.HasFlag(f.Part)).Select(f => (Loaded.HasFlag(f.Part) ? "+" : "-") + f.Name));

    /// <summary>Whether the device and the project are still what was compared.</summary>
    public bool IsCurrent => _device.Document != null && (string?)_device.Attribute("LastModified") == _modified && !_file.Marks.IsWritten(_device, _taken)
        && !Flags.Any(f => Known.HasFlag(f.Part) && _file.Marks.IsOther(_device, f.Flag, _taken)) && (_filter == null || FilterTable.Of(_file, _device).Bits.AsSpan().SequenceEqual(_filter.Bits));

    /// <summary>Notes in the project what the device has. That is no edit that can be taken back.</summary>
    /// <returns>False when there was nothing to note, or the device was edited since.</returns>
    public bool Note()
    {
        if (Changes.Length == 0 || !IsCurrent) return false;
        _file.History.Quietly(() =>
        {
            _file.Marks.Note(_device);
            foreach (var f in Flags.Where(f => Known.HasFlag(f.Part))) _device.SetAttributeValue(f.Flag, Loaded.HasFlag(f.Part) ? "true" : null);
        });
        return true;
    }
}

/// <summary>Puts into words what a device has otherwise.</summary>
internal sealed class DeviceDifferences(KnxProject file, DownloadPlan plan, IReadOnlyList<LoadDifference> all, IReadOnlyList<(int Object, IReadOnlyList<ushort> Addresses)>? groups)
{
    private DeviceImage Image => plan.Image;

    public IReadOnlyList<DeviceFinding> Findings()
    {
        var found = new List<DeviceFinding>();
        foreach (var d in all.Where(d => DownloadPlan.PartOf(d.Part) == DeviceParts.Program)) found.Add(d.Part.IsState ? State(d, DeviceParts.Program, "Application program") : new(DeviceParts.Program, d.Part.Data.Length == 5 ? "Application program" : Name(d), d.Error != null ? "" : Program(d.Part.Data), d.Error ?? Program(d.Got)));
        // Where the program is another one, its memory means something else.
        foreach (var d in found.Count > 0 ? [] : all.Where(d => DownloadPlan.PartOf(d.Part) is DeviceParts.Parameters or DeviceParts.Settings))
        {
            var part = DownloadPlan.PartOf(d.Part);
            var known = plan.Explain(d).ToList();
            foreach (var (reference, wanted, got) in known) found.Add(new(part, Image.Program.TextOf(reference) is { Length: > 0 } text ? text : reference, wanted, got));
            if (known.Count == 0) found.Add(Bytes(d, part));
        }
        found.AddRange(Groups());
        return [.. found.Distinct()];
    }

    private static string Program(byte[] v) => v.Length < 5 || v.All(b => b == 0) || v.All(b => b == 255) ? "none" : v.Length == 5 ? $"M-{v[0]:X2}{v[1]:X2}, {v[2]:X2}{v[3]:X2} V{v[4] >> 4}.{v[4] & 15}" : Some(v, Enumerable.Range(0, v.Length));

    private static string Some(byte[] from, IEnumerable<int> places)
    {
        var list = places.ToList();
        return string.Join(' ', list.Take(8).Select(i => i < from.Length ? $"{from[i]:X2}" : "–")) + (list.Count > 8 ? " …" : "");
    }

    private static string Title(LoadPart p) => $"{char.ToUpperInvariant(p.Name[0])}{p.Name[1..]}";

    private static string Name(LoadDifference d)
    {
        var places = d.Places.ToList();
        return $"{Title(d.Part)}{(d.Error == null && places.Count > 0 ? $": {(places.Count == 1 ? "byte" : $"{places.Count} bytes from")} {d.Part.Address + places[0]}" : "")}";
    }

    private static DeviceFinding Bytes(LoadDifference d, DeviceParts part) => new(part, Name(d), d.Error == null ? Some(d.Part.Data, d.Places) : "", d.Error ?? Some(d.Got, d.Places));

    private static DeviceFinding State(LoadDifference d, DeviceParts part, string name) => new(part, name, Loader.NameOf(d.Part.Data[0]), Loader.NameOf(d.Got[0]));

    // ------------------------------------------------------------ group objects

    private IEnumerable<DeviceFinding> Groups()
    {
        var raw = all.Where(d => DownloadPlan.PartOf(d.Part) == DeviceParts.Groups).ToList();
        if (raw.Count == 0) yield break;
        var isFlags = false;
        var others = new HashSet<int>();
        if (groups != null)
        {
            var wanted = Image.Objects.Where(o => o.IsUsed && o.Groups.Count > 0).ToDictionary(o => o.Number, o => o.Groups);
            var got = groups.ToDictionary(g => g.Object, g => g.Addresses);
            foreach (var n in wanted.Keys.Union(got.Keys).Order())
            {
                var (a, b) = (wanted.GetValueOrDefault(n, []), got.GetValueOrDefault(n, []));
                // The first one is the one that it sends to; the order of the others means nothing.
                if (a.Count == b.Count && (a.Count == 0 || a[0] == b[0]) && a.ToHashSet().SetEquals(b)) continue;
                others.Add(n);
                yield return new(DeviceParts.Groups, "Group addresses", Addresses(a), Addresses(b), n);
            }
        }
        foreach (var (n, wanted, got) in Settings(raw))
        {
            isFlags = true;
            // Without a group address an object does not communicate, and that is told already.
            var mask = others.Contains(n) ? ~GroupFlags.Communication : (GroupFlags)0xFF;
            if ((wanted.Flags & mask) != (got.Flags & mask)) yield return new(DeviceParts.Groups, "Flags", Text(wanted.Flags), Text(got.Flags), n);
            if (got.Flags == GroupFlags.None && got.Size == 0) continue;
            if (wanted.Size != got.Size) yield return new(DeviceParts.Groups, "Size", DeviceImage.SizeOf(wanted.Size), DeviceImage.SizeOf(got.Size), n);
            if (wanted.Priority != got.Priority) yield return new(DeviceParts.Groups, "Priority", Priority(wanted.Priority), Priority(got.Priority), n);
        }
        // When the device does not give its tables as such, the bytes have to do.
        foreach (var d in raw) if (d.Part.IsState) yield return State(d, DeviceParts.Groups, Title(d.Part)); else if (d.Error == null && DownloadPlan.IsFilter(d.Part)) yield return Filter(d); else if (d.Error != null || groups == null && !(isFlags && d.Part.Object == 3)) yield return Bytes(d, DeviceParts.Groups);
    }

    /// <summary>What a coupler lets through that it should not, and the other way round.</summary>
    private DeviceFinding Filter(LoadDifference d)
    {
        var (a, b) = (new List<ushort>(), new List<ushort>());
        foreach (var i in d.Places)
            for (var bit = 0; bit < 8; bit++)
            {
                var (wanted, got) = (d.Part.Data[i] >> bit & 1, i < d.Got.Length ? d.Got[i] >> bit & 1 : 0);
                if (wanted != got) (wanted != 0 ? a : b).Add((ushort)(i * 8 + bit));
            }
        string Only(List<ushort> all) => all.Count == 0 ? "" : $"only here: {string.Join(", ", all.Take(6).Select(Address))}{(all.Count > 6 ? $" and {all.Count - 6} more" : "")}";
        return new(DeviceParts.Groups, "Filter table", Only(a), Only(b));
    }

    private string Addresses(IReadOnlyList<ushort> all) => all.Count == 0 ? "none" : string.Join(", ", all.Select(Address));

    private string Address(ushort a) => (string?)file.Information.Attribute("GroupAddressStyle") switch { "Free" => $"{a}", "TwoLevel" => $"{a >> 11}/{a & 0x7FF}", _ => KnxAddress.Group(a) };

    /// <summary>The flags in the order of the tables, and a line for each that is off.</summary>
    private static string Text(GroupFlags f) => string.Concat(new[] { (GroupFlags.Communication, 'C'), (GroupFlags.Read, 'R'), (GroupFlags.Write, 'W'), (GroupFlags.Transmit, 'T'), (GroupFlags.Update, 'U'), (GroupFlags.ReadOnInit, 'I') }.Select(x => f.HasFlag(x.Item1) ? x.Item2 : '-'));

    private static string Priority(int bits) => bits switch { 0 => "System", 1 => "High", 2 => "Alert", _ => "Low" };

    private readonly record struct Setting(GroupFlags Flags, int Priority, int Size);

    private IEnumerable<(int Object, Setting Wanted, Setting Got)> Settings(List<LoadDifference> raw)
    {
        if (Image.Model == "SystemB")
        {
            if (raw.Find(d => d is { Error: null, Part: { Object: 3, Property: 0 } }) is not { } table) yield break;
            Setting Of(byte[] from, int n) => 2 * n + 2 > from.Length || n > BinaryPrimitives.ReadUInt16BigEndian(from) ? default : new((GroupFlags)(from[2 * n] & 0xFC), from[2 * n] & 3, from[2 * n + 1]);
            for (var n = 1; 2 * n + 2 <= table.Part.Data.Length; n++)
                if (Of(table.Part.Data, n) is var a && Of(table.Got, n) is var b && a != b) yield return (n, a, b);
            yield break;
        }
        if (Image.Place("ComObjectTable") is not var (part, at, _) || part.IsRelative) yield break;
        var there = (byte[])part.Data.Clone();
        foreach (var d in raw.Where(d => d.Error == null && d.Part is { Object: null, Property: 0 } p && p.Address >= part.Address && p.Address + p.Data.Length <= part.Address + part.Data.Length))
            d.Got.AsSpan(0, Math.Min(d.Got.Length, d.Part.Data.Length)).CopyTo(there.AsSpan((int)(d.Part.Address - part.Address)));
        var pointer = Image.Model == "BimM112" ? 2 : 1;
        foreach (var o in Image.Objects)
        {
            var i = at + 1 + pointer + (pointer + 2) * o.Number + pointer;
            if (i + 1 >= part.Data.Length) continue;
            // One of the bits tells what kind of memory the value is in.
            Setting Of(byte[] from) => new((GroupFlags)(from[i] & 0xDC), from[i] & 3, from[i + 1]);
            if (Of(part.Data) is var a && Of(there) is var b && a != b) yield return (o.Number, a, b);
        }
    }
}
