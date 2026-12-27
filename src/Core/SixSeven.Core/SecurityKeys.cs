using System.Globalization;
using System.Net;
using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>Extracts KNX Secure keys from an open ETS project (.knxproj) into a Keyring or SecurityRing.</summary>
public static class SecurityKeys
{
    /// <summary>Reads backbone key, group address keys, device tool keys, and device FDSKs from the project.</summary>
    public static Keyring FromProject(KnxProject file)
    {
        var ns = file.Ns;
        var installations = file.Data.Elements(ns + "Installations").Elements(ns + "Installation").ToList();
        var installation = installations.FirstOrDefault();

        KeyringBackbone? backbone = null;
        if (installation != null && TryKey((string?)installation.Attribute("IPRoutingBackboneKey")) is { } bk)
        {
            var multicast = IPAddress.TryParse((string?)installation.Attribute("IPRoutingMulticastAddress"), out var ip) ? ip : IPAddress.Parse("224.0.23.12");
            var latency = int.TryParse((string?)installation.Attribute("IPRoutingLatencyTolerance"), CultureInfo.InvariantCulture, out var l) ? l : 2000;
            backbone = new(multicast, bk, latency);
        }

        var groups = new Dictionary<ushort, byte[]>();
        foreach (var g in installations.Elements(ns + "GroupAddresses").Descendants(ns + "GroupAddress"))
            if (ushort.TryParse((string?)g.Attribute("Address"), CultureInfo.InvariantCulture, out var ga) && TryKey((string?)g.Attribute("Key")) is { } key)
                groups[ga] = key;

        // Map serial number (Base64) -> FDSK from project certificates.
        var fdskBySerial = SecurityPlan.FdsksOf(file);

        var devices = new List<KeyringDevice>();
        foreach (var area in installations.Elements(ns + "Topology").Elements(ns + "Area"))
        {
            if (!byte.TryParse((string?)area.Attribute("Address"), CultureInfo.InvariantCulture, out var a)) continue;
            foreach (var line in area.Elements(ns + "Line"))
            {
                if (!byte.TryParse((string?)line.Attribute("Address"), CultureInfo.InvariantCulture, out var l)) continue;
                // What is in the devices is most of a project, and it is read after each change that has to do with keys.
                foreach (var dev in line.Elements(ns + "Segment").Prepend(line).Elements(ns + "DeviceInstance"))
                {
                    if (!byte.TryParse((string?)dev.Attribute("Address"), CultureInfo.InvariantCulture, out var d)) continue;
                    var sec = dev.Element(ns + "Security");
                    var toolKey = TryKey((string?)sec?.Attribute("ToolKey"));
                    var fdsk = (string?)dev.Attribute("SerialNumber") is { Length: > 0 } sn && fdskBySerial.TryGetValue(sn, out var f) ? f : null;
                    var mgmtPw = (string?)sec?.Attribute("DeviceManagementPassword");
                    var authCode = (string?)sec?.Attribute("DeviceAuthenticationCode");
                    if (toolKey == null && fdsk == null && string.IsNullOrEmpty(mgmtPw) && string.IsNullOrEmpty(authCode)) continue;
                    var addr = (ushort)(a << 12 | l << 8 | d);
                    devices.Add(new(addr, toolKey, fdsk, string.IsNullOrEmpty(mgmtPw) ? null : mgmtPw, string.IsNullOrEmpty(authCode) ? null : authCode));
                }
            }
        }

        return new Keyring
        {
            Project = file.Name,
            Backbone = backbone,
            GroupAddresses = groups,
            Devices = devices,
        };
    }

    private static byte[]? TryKey(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try { return Convert.FromBase64String(base64) is { Length: 16 } key ? key : null; }
        catch (FormatException) { return null; }
    }
}
