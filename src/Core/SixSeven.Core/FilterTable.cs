using System.Globalization;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>
/// Computes the 8192-byte KNX group address filter table (65536 bits, 1 bit per group address)
/// for a line coupler (A.L.0) or area/backbone coupler (A.0.0) in a project.
/// </summary>
public sealed class FilterTable
{
    public const int Size = 8192;

    private FilterTable(ushort couplerAddress, byte[] bits, IReadOnlyList<ushort> routed) =>
        (CouplerAddress, Bits, RoutedAddresses) = (couplerAddress, bits, routed);

    /// <summary>The individual address of the coupler (A.L.0 or A.0.0).</summary>
    public ushort CouplerAddress { get; }
    /// <summary>8192-byte bitmask: bit (ga &amp; 7) of Bits[ga &gt;&gt; 3] is 1 when group address ga passes through this coupler.</summary>
    public byte[] Bits { get; }
    /// <summary>The sorted list of group addresses routed by this coupler.</summary>
    public IReadOnlyList<ushort> RoutedAddresses { get; }

    public bool Routes(ushort groupAddress) => (Bits[groupAddress >> 3] & (1 << (groupAddress & 7))) != 0;

    /// <summary>Returns the minimal prefix of the 8192-byte table containing all set bits (at least 1 byte if any bit is set, or 64 bytes minimum).</summary>
    public byte[] Compact(int minLength = 64)
    {
        var last = Bits.Length - 1;
        while (last >= 0 && Bits[last] == 0) last--;
        var length = Math.Max(minLength, last + 1);
        return Bits[..Math.Min(length, Size)];
    }

    /// <summary>True when a device element is a line coupler (A.L.0) or backbone/area coupler (A.0.0).</summary>
    public static bool IsCoupler(KnxProject file, XElement device)
    {
        var ns = file.Ns;
        var a = (int?)device.Ancestors(ns + "Area").FirstOrDefault()?.Attribute("Address");
        var l = (int?)device.Ancestors(ns + "Line").FirstOrDefault()?.Attribute("Address");
        var d = (int?)device.Attribute("Address");
        return a is > 0 && l is >= 0 && d == 0;
    }

    /// <summary>Calculates the KNX filter table for a coupler device in the project.</summary>
    public static FilterTable Of(KnxProject file, XElement coupler) => Of(file, [coupler])[coupler];

    /// <summary>The same for several couplers, with one look at the devices.</summary>
    public static Dictionary<XElement, FilterTable> Of(KnxProject file, IReadOnlyCollection<XElement> couplers)
    {
        var all = new Dictionary<XElement, FilterTable>();
        // Each installation of a project has its own addresses.
        foreach (var some in couplers.GroupBy(c => c.Ancestors(file.Ns + "Installation").FirstOrDefault() ?? file.Data))
        {
            var used = new Usage(file, some.Key);
            foreach (var c in some) all[c] = Of(file, c, used);
        }
        return all;
    }

    /// <summary>The group addresses of an installation, and which devices use them where.</summary>
    private sealed class Usage
    {
        /// <summary>By the identifier: the number, and whether every coupler lets it through.</summary>
        public Dictionary<string, (ushort Address, bool Unfiltered)> Groups { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<(XElement Device, int Area, int Line)>> Places { get; } = new(StringComparer.Ordinal);

        public Usage(KnxProject file, XElement installation)
        {
            var ns = file.Ns;
            foreach (var ga in installation.Descendants(ns + "GroupAddress"))
            {
                if ((string?)ga.Attribute("Id") is not { Length: > 0 } id) continue;
                if (!ushort.TryParse((string?)ga.Attribute("Address"), CultureInfo.InvariantCulture, out var num)) continue;
                Groups[id] = (num, (string?)ga.Attribute("Unfiltered") is "true" or "1");
            }

            static IEnumerable<string> LinksOf(XElement co) => (string?)co.Attribute("Links") is { } links
                ? links.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                : co.Elements().Where(c => c.Name.LocalName == "Connectors").Elements()
                    .Where(c => c.Name.LocalName is "Send" or "Receive")
                    .Select(c => (string?)c.Attribute("GroupAddressRefId")).OfType<string>();
            string? ResolveId(string refId) => Groups.ContainsKey(refId) ? refId : (string?)file.Find(refId)?.Attribute("Id");

            foreach (var dev in installation.Descendants(ns + "DeviceInstance"))
            {
                var da = Number(dev.Ancestors(ns + "Area").FirstOrDefault());
                var dl = Number(dev.Ancestors(ns + "Line").FirstOrDefault());
                if (da == null || dl == null || Number(dev) == null) continue;
                foreach (var co in dev.Element(ns + "ComObjectInstanceRefs")?.Elements(ns + "ComObjectInstanceRef") ?? [])
                    foreach (var rawRef in LinksOf(co))
                        if (ResolveId(rawRef) is { Length: > 0 } refId && Groups.ContainsKey(refId))
                        {
                            if (!Places.TryGetValue(refId, out var at)) Places[refId] = at = [];
                            at.Add((dev, da.Value, dl.Value));
                        }
            }
        }
    }

    private static int? Number(XElement? e) => (int?)e?.Attribute("Address");

    private static FilterTable Of(KnxProject file, XElement coupler, Usage used)
    {
        var ns = file.Ns;
        var area = Number(coupler.Ancestors(ns + "Area").FirstOrDefault()) ?? 0;
        var line = Number(coupler.Ancestors(ns + "Line").FirstOrDefault()) ?? 0;
        var addr = Number(coupler) ?? 0;
        var couplerAddress = (ushort)(area << 12 | line << 8 | addr);
        var isAreaCoupler = area > 0 && line == 0;
        // Behind an area coupler is the whole area: its main line A.0.x as well as the lines below it.
        bool IsIn((XElement Device, int Area, int Line) p) => p.Area == area && (isAreaCoupler || p.Line == line);
        // What is used on both sides has to go through.
        bool IsOnBoth(string id) => used.Places.TryGetValue(id, out var at) && at.Any(p => p.Device != coupler && IsIn(p)) && at.Any(p => p.Device != coupler && !IsIn(p));

        // Manually added group addresses on the line (AdditionalGroupAddresses / GroupAddressRef).
        var forced = new HashSet<string>(StringComparer.Ordinal);
        if (coupler.Ancestors(ns + "Line").FirstOrDefault()?.Element(ns + "AdditionalGroupAddresses") is { } add)
            foreach (var r in add.Elements(ns + "GroupAddress"))
                if ((string?)r.Attribute("Address") is { Length: > 0 } aText && ushort.TryParse(aText, CultureInfo.InvariantCulture, out var manualGa))
                    forced.Add($"#MANUAL:{manualGa}");

        var bits = new byte[Size];
        var routed = new SortedSet<ushort>();
        foreach (var (id, (num, unfiltered)) in used.Groups)
        {
            if (unfiltered || IsOnBoth(id))
            {
                bits[num >> 3] |= (byte)(1 << (num & 7));
                routed.Add(num);
            }
        }
        foreach (var m in forced)
        {
            var num = ushort.Parse(m["#MANUAL:".Length..], CultureInfo.InvariantCulture);
            bits[num >> 3] |= (byte)(1 << (num & 7));
            routed.Add(num);
        }

        return new(couplerAddress, bits, [.. routed]);
    }
}
