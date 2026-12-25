using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>The settings of a router or another device in an IP network that belong to the project, and not to the program of the device.</summary>
public static class IpSettings
{
    private const string Flag = "MediumConfigLoaded";
    public static readonly IPAddress UsualMulticast = IPAddress.Parse("224.0.23.12");
    private const byte UsualTtl = 16;

    private static string? Read(XElement? e, string name) => (string?)e?.Attribute(name);

    /// <summary>Whether a device gets its IP settings from the project. The product tells it; some manufacturers do it with parameters of their own.</summary>
    public static bool IsFor(KnxProject file, XElement device) =>
        HasNetwork(file, device) && file.ProgramOf(device)?.Xml is { } program && Read(program, "IPConfig") != "Custom"
        // BCU 1 has no properties.
        && Read(program, "MaskVersion") is not ("MV-0010" or "MV-0011" or "MV-0012" or "MV-0013");

    private static bool HasNetwork(KnxProject file, XElement device) =>
        file.FindProduct(Read(device, "ProductRefId"))?.Ancestors().FirstOrDefault(e => e.Name.LocalName == "Hardware") is { } hardware && Read(hardware, "IsIPEnabled") is "true" or "1";

    /// <summary>How many tunnels of the device have an address of their own.</summary>
    public static int Tunnels(KnxProject file, XElement device) => int.TryParse(Read(file.ProgramOf(device)?.Xml, "AdditionalAddressesCount"), CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>What the device should have, in the order in which it is written; null for a device without IP settings.</summary>
    /// <exception cref="DownloadException">The project tells something that cannot be.</exception>
    public static IReadOnlyList<IpSetting>? Of(KnxProject file, XElement device)
    {
        if (!IsFor(file, device)) return null;
        var ns = file.Ns;
        var all = new List<IpSetting>();
        if (NumberOf(file, device) is { } number) all.Add(new("the number of the project", IpSetting.Installation, number));

        var (multicast, ttl) = Routing(file, device);
        if (multicast.GetAddressBytes()[0] >> 4 != 14) throw new DownloadException($"{multicast} is not an address for routing: these are between 224.0.0.0 and 239.255.255.255.");
        all.Add(new("the routing address", IpSetting.Multicast, multicast.GetAddressBytes()) { NeedsRestart = true, IsNeeded = !multicast.Equals(UsualMulticast) });
        all.Add(new("the reach of routing", IpSetting.Ttl, [ttl]) { NeedsRestart = true });

        var name = Read(device, "Name") is { Length: > 0 } own ? own : Read(file.FindProduct(Read(device, "ProductRefId")), "Text") ?? "";
        var text = new byte[30];
        Encoding.Latin1.GetBytes(name.Length > 30 ? name[..30] : name).CopyTo(text, 0);
        if (name.Length > 0) all.Add(new("the name in the network", IpSetting.FriendlyName, text, text.Length));

        var more = (device.Element(ns + "AdditionalAddresses")?.Elements(ns + "Address") ?? []).Select(a => ushort.TryParse(Read(a, "Address"), CultureInfo.InvariantCulture, out var n) ? n : (ushort)0).ToList();
        if (more.Count > 0 && Read(file.ProgramOf(device)?.Xml, "AdditionalAddressesCount") is not null && Tunnels(file, device) is var most && more.Count > most)
            throw new DownloadException($"The device has {most} tunnels, and the project has {more.Count} addresses for them.");
        // Those in the file have only the last part of the address.
        if (more.Count > 0) all.Add(new("the addresses of the tunnels", IpSetting.MoreAddresses, [.. more.Select(a => Full(device, a)).SelectMany(a => new[] { (byte)(a >> 8), (byte)a })], more.Count) { IsNeeded = true });

        var ip = device.Element(ns + "IPConfig");
        if (Read(ip, "Assign") != "Fixed")
        {
            all.Add(new("where the IP address comes from", IpSetting.Method, [4]) { IsAutomatic = true, NeedsRestart = true });
            return [.. all, .. SecureRouting(file, device, multicast)];
        }
        IPAddress? Address(string what) => IPAddress.TryParse(Read(ip, what), out var a) && a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.None) ? a : null;
        var (address, mask, gateway) = (Address("IPAddress"), Address("SubnetMask"), Address("DefaultGateway"));
        Check(address, mask, gateway);
        void Fixed(string what, byte property, IPAddress? value) => all.Add(new(what, property, (value ?? IPAddress.Any).GetAddressBytes()) { NeedsRestart = true, IsNeeded = value != null });
        all.Add(new("where the IP address comes from", IpSetting.Method, [1]) { NeedsRestart = true, IsNeeded = true });
        Fixed("the IP address", IpSetting.Address, address);
        Fixed("the subnet mask", IpSetting.Mask, mask);
        Fixed("the gateway", IpSetting.Gateway, gateway);
        return [.. all, .. SecureRouting(file, device, multicast)];
    }

    // ------------------------------------------------------------ secure routing

    private static XElement InstallationOf(KnxProject file, XElement device) => device.Ancestors(file.Ns + "Installation").First();
    private static bool HasToolKey(KnxProject file, XElement device) => Read(device.Element(file.Ns + "Security"), "ToolKey") is { Length: > 0 };

    /// <summary>The key that all routers of an installation share.</summary>
    public static byte[]? KeyOf(XElement installation)
    {
        var key = new byte[16];
        return Convert.TryFromBase64String(Read(installation, "IPRoutingBackboneKey") ?? "", key, out var n) && n == key.Length ? key : null;
    }

    /// <summary>Whether a device passes telegrams on over the IP network, or listens to these: a router, or a device on an IP line.</summary>
    private static bool Routes(KnxProject file, XElement device) => HasNetwork(file, device) && Read(file.ProgramOf(device)?.Xml, "MaskVersion") is { } mask
        && (mask.StartsWith("MV-5", StringComparison.Ordinal) || (mask.StartsWith("MV-09", StringComparison.Ordinal) || mask == "MV-2920") && FilterTable.IsCoupler(file, device));

    /// <summary>
    /// Whether the routers of an installation talk secured with each other. When the project leaves it open, they do once
    /// all of them can: a single one without the key would be cut off.
    /// </summary>
    public static bool IsRoutingSecured(KnxProject file, XElement installation)
    {
        if (KeyOf(installation) == null || Read(installation, "IPRoutingBackboneSecurity") == "Off") return false;
        if (Read(installation, "IPRoutingBackboneSecurity") == "On") return true;
        var common = Common(installation);
        var all = installation.Descendants(file.Ns + "DeviceInstance").Where(d => Routes(file, d) && Routing(file, d).Address.Equals(common)).ToList();
        return all.Count > 0 && all.All(d => HasToolKey(file, d));
    }

    private static IPAddress Common(XElement installation) => IPAddress.TryParse(Read(installation, "IPRoutingMulticastAddress"), out var a) ? a : UsualMulticast;

    private static List<IpSetting> SecureRouting(KnxProject file, XElement device, IPAddress multicast)
    {
        if (!Routes(file, device)) return [];
        var installation = InstallationOf(file, device);
        // A key belongs to one routing address. With the same key on two of them telegrams could be replayed from one to the other.
        var isCommon = multicast.Equals(Common(installation));
        if (isCommon && Read(installation, "IPRoutingBackboneSecurity") == "On")
        {
            if (KeyOf(installation) == null) throw new DownloadException("Routing should be secured, but the project has no key for it.");
            if (!HasToolKey(file, device)) throw new DownloadException("Routing is secured in this project, and this device is not. It would hear none of the others.");
        }
        // One that is not secured itself takes no key, and has none.
        if (!HasToolKey(file, device)) return [];
        const string what = "whether routing is secured";
        if (!isCommon || !IsRoutingSecured(file, installation)) return [new(what, IpSetting.SecuredServices, [0])];
        var latency = ushort.TryParse(Read(installation, "IPRoutingLatencyTolerance"), CultureInfo.InvariantCulture, out var ms) && ms > 0 ? ms : (ushort)2000;
        return
        [
            new("the key for secure routing", IpSetting.BackboneKey, KeyOf(installation)!) { IsNeeded = true },
            new("how late a secured telegram may come", IpSetting.Latency, [(byte)(latency >> 8), (byte)latency]),
            new(what, IpSetting.SecuredServices, [1]) { IsNeeded = true },
        ];
    }

    /// <summary>A device with a wrong address could not be reached any more over the network.</summary>
    private static void Check(IPAddress? address, IPAddress? mask, IPAddress? gateway)
    {
        static uint Number(IPAddress a) => BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes());
        if (address == null) throw new DownloadException("The device should have a fixed IP address, but the project does not have one.");
        if (mask == null) throw new DownloadException("The device should have a fixed IP address, but the subnet mask is missing in the project.");
        var (a, m) = (Number(address), Number(mask));
        if ((~m & (~m + 1)) != 0) throw new DownloadException($"{mask} is not a subnet mask.");
        if (a >> 28 >= 14 || a >> 24 is 0 or 127) throw new DownloadException($"{address} cannot be the address of a device.");
        // In the smallest networks each address may be used.
        if (~m > 1 && ((a & ~m) == 0 || (a & ~m) == ~m)) throw new DownloadException($"{address} is the address of a network with the mask {mask}, and not of a device.");
        if (gateway == null) return;
        if ((Number(gateway) & m) != (a & m)) throw new DownloadException($"The gateway {gateway} is not in the network of {address} with the mask {mask}.");
        if (gateway.Equals(address)) throw new DownloadException($"The gateway cannot be the device itself: both are {address}.");
    }

    /// <summary>The number of the project and of the installation, which routers of others do not have.</summary>
    private static byte[]? NumberOf(KnxProject file, XElement device)
    {
        if (!int.TryParse(file.Id.Split('-')[^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var project) || (project & 0xFFF) == 0) return null;
        var all = file.Data.Descendants(file.Ns + "Installation").ToList();
        var number = (project & 0xFFF) << 4 | (all.Count < 2 ? 0 : all.IndexOf(device.Ancestors(file.Ns + "Installation").First()) + 1 & 15);
        return [(byte)(number >> 8), (byte)number];
    }

    /// <summary>The addresses in the file are of the line of the device, or whole ones.</summary>
    private static ushort Full(XElement device, ushort address)
    {
        if (address > 0xFF) return address;
        ushort Of(string what) => ushort.TryParse(Read(device.Ancestors().FirstOrDefault(e => e.Name.LocalName == what), "Address"), CultureInfo.InvariantCulture, out var n) ? n : (ushort)0;
        return (ushort)(Of("Area") << 12 | Of("Line") << 8 | address);
    }

    /// <summary>With which address the routers of the network talk to each other: that of the line, where it is one in the IP network, or that of the backbone.</summary>
    private static (IPAddress Address, byte Ttl) Routing(KnxProject file, XElement device)
    {
        var line = device.Ancestors().FirstOrDefault(e => e.Name.LocalName == "Line");
        // A router belongs to the line below it, and its network is the one above.
        if (line != null && Read(device, "Address") == "0")
            line = Read(line, "Address") == "0" ? null : line.Parent!.Elements().FirstOrDefault(l => l.Name.LocalName == "Line" && Read(l, "Address") == "0");
        if (line != null && !IsIp(line)) line = null;
        var installation = device.Ancestors().FirstOrDefault(e => e.Name.LocalName == "Installation");
        string? Setting(string name) => Read(line, name) is { Length: > 0 } own ? own : Read(installation, name);
        return (IPAddress.TryParse(Setting("IPRoutingMulticastAddress"), out var a) && a.AddressFamily == AddressFamily.InterNetwork ? a : UsualMulticast,
            int.TryParse(Setting("MulticastTTL"), CultureInfo.InvariantCulture, out var ttl) ? (byte)Math.Clamp(ttl, 1, 255) : UsualTtl);
    }

    /// <summary>Whether the medium of a line is the IP network.</summary>
    public static bool IsIp(XElement line) => (Read(line, "MediumTypeRefId") ?? Read(line.Elements().FirstOrDefault(e => e.Name.LocalName == "Segment"), "MediumTypeRefId")) == "MT-5";

    /// <summary>Marks the devices whose IP settings a step has changed. The mark belongs to the step, so that undo takes it back.</summary>
    internal static void Watch(KnxProject file)
    {
        var touched = new HashSet<XElement>();
        // One more router, or one secured more, may change how all of them talk.
        var secured = new List<(XElement Installation, bool IsSecured)>();
        file.History.Beginning += () => { touched.Clear(); secured = Secured(file); };
        file.History.Edited += (x, around, _) => { if (file.History.Current != null && Place(x, around) is { } place) touched.Add(place); };
        file.History.Completing += () =>
        {
            foreach (var (i, was) in secured) if (i.Document != null && IsRoutingSecured(file, i) != was) touched.Add(i);
            foreach (var t in touched.ToList()) foreach (var d in Marked(file, t)) KnxProject.Changed(d, Flag);
            touched.Clear();
        };
    }

    /// <summary>The installations that have a key for routing, and whether their routers use it.</summary>
    internal static List<(XElement Installation, bool IsSecured)> Secured(KnxProject file) =>
        [.. file.Data.Descendants(file.Ns + "Installation").Where(i => KeyOf(i) != null).Select(i => (i, IsRoutingSecured(file, i)))];

    /// <summary>The device, the line or the installation whose IP settings something is, or that it lies in; null when it is something else.</summary>
    internal static XElement? Place(XObject x, XElement? around)
    {
        var place = (x as XAttribute)?.Parent ?? around;
        var name = x switch { XAttribute a => a.Name.LocalName, XElement e => e.Name.LocalName, _ => "" };
        return place?.Name.LocalName switch
        {
            "DeviceInstance" => name is "Name" or "IPConfig" or "AdditionalAddresses",
            "IPConfig" => name is "Assign" or "IPAddress" or "SubnetMask" or "DefaultGateway",
            "AdditionalAddresses" => true,
            "Address" => place.Parent?.Name.LocalName == "AdditionalAddresses",
            "Installation" or "Line" => name is "IPRoutingMulticastAddress" or "MulticastTTL" or "IPRoutingBackboneKey" or "IPRoutingBackboneSecurity" or "IPRoutingLatencyTolerance",
            _ => false,
        } ? place : null;
    }

    /// <summary>The devices that get the settings of such a place, and are marked as if they had them.</summary>
    internal static List<XElement> Marked(KnxProject file, XElement place)
    {
        var one = place.AncestorsAndSelf(file.Ns + "DeviceInstance").FirstOrDefault();
        // The lines have their routers on other lines.
        var all = one != null ? [one] : (place.AncestorsAndSelf(file.Ns + "Installation").FirstOrDefault() ?? place).Descendants(file.Ns + "DeviceInstance");
        return [.. all.Where(d => d.Attribute(Flag) != null && IsFor(file, d))];
    }
}
