namespace SixSeven.Bus;

/// <summary>A way to the bus that can be chosen.</summary>
public sealed record BusChoice(BusWay Way, string Name, string Where, string Address, string About)
{
    /// <summary>It takes a password or a key.</summary>
    public bool IsSecure { get; init; }
    /// <summary>How many tunnels it has, and how many of them nobody uses; 0 when it does not tell.</summary>
    public int Tunnels { get; init; }
    public int FreeTunnels { get; init; }

    public static IEnumerable<BusChoice> Of(IpInterface i) => BusWay.To(i).Select(w => new BusChoice(w, w.Kind == BusKind.Routing ? $"{i.Name} ({w.Name})" : w.Name, $"{i.Endpoint}", KnxAddress.Individual(i.Address),
        w.Kind == BusKind.Routing ? (i.Secured.Contains(5) ? "Secure routing" : "Routing") : string.Join(", ", new[] { i.IsSecure ? "Secure tunnels" : "Tunnels", i.Tunnels.Count > 0 ? $"{i.Tunnels.Count(t => t.IsFree)} of {i.Tunnels.Count} are free" : "" }.Where(t => t.Length > 0)))
    {
        IsSecure = w.Kind == BusKind.Routing ? i.Secured.Contains(5) : i.IsSecure,
        Tunnels = w.Kind == BusKind.Tunnel ? i.Tunnels.Count : 0, FreeTunnels = w.Kind == BusKind.Tunnel ? i.Tunnels.Count(t => t.IsFree) : 0,
    });
    public static BusChoice Of(UsbInterface u) => new(BusWay.To(u), u.Name, "USB", "", $"USB {u.Vendor:X4}:{u.Product:X4}");
    public static BusChoice Before(BusWay w) => new(w, w.Name, w.Kind == BusKind.Usb ? "USB" : $"{w.Host}:{w.Port}", w.Address is { } a ? KnxAddress.Individual(a) : "", w.IsBusMonitor ? "Used before (bus monitor)" : "Used before");
    /// <summary>Two ways to the same interface.</summary>
    public bool IsLike(BusChoice other) => (Way.Kind, Way.Kind == BusKind.Usb ? Way.Path : Way.Host, Way.Port) == (other.Way.Kind, other.Way.Kind == BusKind.Usb ? other.Way.Path : other.Way.Host, other.Way.Port);

    /// <summary>Looks what can be reached from this computer: what is plugged in, and what answers in the network.</summary>
    /// <param name="told">Is told what stands in the way, as a USB port that this user may not use.</param>
    public static async Task<IReadOnlyList<BusChoice>> Search(TimeSpan? time = null, Action<string>? told = null, CancellationToken cancel = default)
    {
        IReadOnlyList<UsbInterface> usb = [];
        try { usb = UsbInterface.All(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { told?.Invoke(e.Message); }
        return [.. usb.Select(Of), .. (await IpInterface.Search(time ?? TimeSpan.FromSeconds(3), cancel)).SelectMany(Of).DistinctBy(c => (c.Way.Kind, c.Way.Host, c.Way.Port))];
    }
}
