using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>
/// What of a download was never tried on real devices. It is the same list as in docs/loading.md: whoever tries one of
/// them on hardware takes it out in both places.
/// </summary>
public static class UntriedLoading
{
    /// <summary>What the project tells of it before the download begins. The device is not asked.</summary>
    /// <param name="way">What the connection goes over.</param>
    public static IReadOnlyList<string> Of(DeviceJob job, BusKind? way)
    {
        const string untried = "was tested with virtual devices only";
        var all = new List<string>();
        if (job.HasNothingToDo) return all;
        if (job.Plan is { } plan)
        {
            var mask = plan.Options.Mask;
            if (mask >> 8 == 9 || mask == 0x2920) all.Add($"Loading of couplers {untried}.");
            else if (plan.Image.Model == "Bcu1") all.Add($"Loading of BCU 1 devices {untried}.");
            else if (plan.Image.Model == "Bcu2") all.Add($"Loading of BCU 2 devices {untried}.");
            else if (mask == 0x0705) all.Add($"Loading of devices with mask version 0705 {untried}.");
            if (plan.Ip != null) all.Add($"Loading of IP settings {untried}.");
        }
        if (job.IsSecure) all.Add($"Loading of KNX Data Secure devices {untried}.");
        if (way == BusKind.Routing) all.Add($"Loading over KNXnet/IP Routing {untried}.");
        return all;
    }
}
