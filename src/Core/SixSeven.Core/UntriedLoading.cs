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
    /// <param name="usesSerials">A device whose serial number is known is looked for by that, before somebody has to press its button.</param>
    public static IReadOnlyList<string> Of(DeviceJob job, BusKind? way, bool usesSerials = false)
    {
        const string untried = "was never tried on real devices, only on virtual ones";
        var all = new List<string>();
        if (job.HasNothingToDo) return all;
        if (job.Plan is { } plan)
        {
            var mask = plan.Options.Mask;
            if (mask >> 8 == 9 || mask == 0x2920) all.Add($"Loading a coupler {untried}.");
            else if (plan.Image.Model == "Bcu1") all.Add($"Loading a device with BCU 1 {untried}.");
            else if (plan.Image.Model == "Bcu2") all.Add($"Loading a device with BCU 2 {untried}.");
            else if (mask == 0x0705) all.Add($"Loading a device with the mask version 0705 {untried}.");
            if (plan.Ip != null) all.Add($"Loading the IP settings {untried}.");
            if (plan.Kind == DownloadKind.Full && !job.HasProgram) all.Add($"If the device has another version of its program now, the code of the program is written too, and that {untried}.");
        }
        if (job.IsSecure) all.Add($"Loading a device with KNX Data Secure {untried}.");
        // All of it goes into the device with the known serial number, and without one into the one whose button is pressed.
        if (job.Task == DeviceTask.All && !job.KnowsSerial || job.Task == DeviceTask.Address && !(usesSerials && job.KnowsSerial)) all.Add($"Waiting for the programming button {untried}.");
        if (way == BusKind.Routing) all.Add($"Loading over routing {untried}.");
        return all;
    }
}
