using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Scripting.Api;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts;

/// <summary>What is going to be done with one device.</summary>
/// <param name="From">The address that it has now, when it gets another.</param>
internal sealed record PlannedDevice(Device Dom, ushort Address, string Name, DeviceTask Task, ushort? From)
{
    public string Text => KnxAddress.Individual(Address);
    /// <summary>What will be loaded, in words.</summary>
    public string What { get; init; } = "";
    public bool IsCoupler { get; init; }
    /// <summary>The mask version that its program is for.</summary>
    public ushort? Mask { get; init; }
    public bool HasSerial { get; init; }
    public IReadOnlyList<string> Changed { get; init; } = [];
    public List<string> Warnings { get; init; } = [];
    /// <summary>Those of the warnings that tell what was never tried on real devices.</summary>
    public IReadOnlyList<string> Untried { get; init; } = [];
    /// <summary>What stands against it. All of it, so that not each try shows another reason.</summary>
    public List<string> Blockers { get; init; } = [];
    /// <summary>What would go into it, to see whether that is still the same later.</summary>
    public string? Content { get; init; }
    /// <summary>Its key in the project. The connection has it only for the address that the device is going to have.</summary>
    public byte[]? Key { get; init; }
    public string Answer { get; set; } = "not asked";
}

/// <summary>What is loaded into devices, in which order, and how it is done.</summary>
internal static class Loading
{
    private static readonly DeviceTask[] Tasks = [DeviceTask.Partial, DeviceTask.All, DeviceTask.Program, DeviceTask.Parameters, DeviceTask.Groups, DeviceTask.Address, DeviceTask.AddressBySerial, DeviceTask.Overwrite, DeviceTask.Unload, DeviceTask.UnloadAll];

    /// <param name="others">What can be done too, and is no such task.</param>
    public static DeviceTask? TaskOf(string? text, params string[] others) => string.IsNullOrWhiteSpace(text) ? null : Tasks.Cast<DeviceTask?>().FirstOrDefault(t => string.Equals($"{t}", text.Replace("_", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase))
        ?? throw new ScriptMistake($"There is no task \"{text}\". There are {string.Join(", ", Tasks.Select(t => NameOf(t)).Concat(others))}.");

    /// <summary>address_by_serial</summary>
    public static string NameOf(DeviceTask? task) => string.Concat($"{task}".Select((c, i) => char.IsUpper(c) ? $"{(i > 0 ? "_" : "")}{char.ToLowerInvariant(c)}" : $"{c}"));

    /// <summary>What is done, as the log of a project calls it: the same words as in the window.</summary>
    public static string Title(DeviceTask task) => task switch
    {
        DeviceTask.All => "Download all",
        DeviceTask.Program => "Download application",
        DeviceTask.Partial => "Download partial",
        DeviceTask.Parameters => "Download parameters",
        DeviceTask.Groups => "Download group addresses",
        DeviceTask.Address or DeviceTask.AddressBySerial => "Download individual address",
        DeviceTask.Overwrite => "Overwrite individual address",
        DeviceTask.Unload => "Unload application",
        DeviceTask.UnloadAll => "Unload application and address",
        _ => "Compare device",
    };

    /// <summary>It finds the device in another way than by the address that it is to have.</summary>
    private static bool GivesAddress(DeviceTask task) => task is DeviceTask.All or DeviceTask.Address or DeviceTask.AddressBySerial or DeviceTask.Overwrite;

    // ------------------------------------------------------------ what is meant

    /// <summary>The name that a person knows a device by.</summary>
    public static string NameOf(Device d) => d.Name is { Length: > 0 } own ? own : d.Product?.Text is { Length: > 0 } product ? product : d.Description ?? "";

    public static IEnumerable<Device> All(Project p) => p.DefaultInstallation.AllDevices.OfType<Device>();

    /// <summary>What is meant with "1.1.5", "1.1" for a line, or "1.1.1-1.1.20".</summary>
    public static IReadOnlyList<ushort> AddressesOf(string text) => BusNetwork.Addresses(text) ?? throw new ScriptMistake($"\"{text}\" is no line and no address. Write \"1.1\", \"1.1.5\" or \"1.1.1-1.1.20\".");

    /// <summary>The device with an address. It has to be in the project.</summary>
    public static Device Find(Project p, string text)
    {
        var address = BusQuestions.Device(text);
        return All(p).Where(d => d.IndividualAddress == address).ToList() switch
        {
            [var one] => one,
            [] => throw new ScriptMistake($"There is no device {KnxAddress.Individual(address)} in the project."),
            var more => throw new ScriptMistake($"{more.Count} devices of the project have the address {KnxAddress.Individual(address)}. Give each of them its own first."),
        };
    }

    /// <summary>The devices of the project that are named, each by its address, or all of a line.</summary>
    private static List<Device> Find(Project p, IReadOnlyList<string> names)
    {
        if (names.Count == 0) throw new ScriptMistake("Name the devices by their addresses, as [\"1.1.5\", \"1.1.6\"], or a line, as [\"1.1\"].");
        var found = new List<Device>();
        foreach (var n in names)
        {
            var meant = AddressesOf(n).ToHashSet();
            var those = All(p).Where(d => d.IndividualAddress is { } a && meant.Contains((ushort)a)).ToList();
            if (those.Count == 0) throw new ScriptMistake(meant.Count > 1 ? $"The project has no devices with an address at {n}." : $"There is no device {n} in the project.");
            found.AddRange(those);
        }
        return [.. found.Distinct()];
    }

    /// <summary>Devices that something is asked from, or that start again. For that one need not be in the project when it is named by its own address.</summary>
    /// <param name="isKnown">They have to be in the project, each with an address of its own.</param>
    public static IReadOnlyList<(ushort Address, string? Name, Device? Dom)> Asked(Project p, IReadOnlyList<string> names, bool isKnown)
    {
        if (isKnown) return [.. Find(p, names).Select(d => Find(p, d.IndividualAddressString)).Select(d => ((ushort)d.IndividualAddress!, NameOf(d), d)).OrderBy(d => d.Item1)];
        var all = new SortedDictionary<ushort, (string?, Device?)>();
        foreach (var n in names)
            if (AddressesOf(n) is [var only]) all[only] = All(p).FirstOrDefault(d => d.IndividualAddress == only) is { } d ? (NameOf(d), d) : (null, null);
            else foreach (var d in Find(p, [n])) all[(ushort)d.IndividualAddress!] = (NameOf(d), d);
        return [.. all.Select(a => (a.Key, a.Value.Item1, a.Value.Item2))];
    }

    // ------------------------------------------------------------ the plan

    /// <summary>Looks what would be loaded, and what stands against it. It is done where the project may be read.</summary>
    /// <param name="own">The address that the interface has.</param>
    public static IReadOnlyList<PlannedDevice> Prepare(Project p, IReadOnlyList<string> names, DeviceTask? task, ushort? from, BusInfo info)
    {
        var devices = Find(p, names);
        if (task == DeviceTask.Overwrite && devices.Count != 1) throw new ScriptMistake("The task overwrite is for one device, since each has another address now.");
        if (from != null && task != DeviceTask.Overwrite) throw new ScriptMistake("from_address is only for the task overwrite.");
        var twins = All(p).Where(d => d.IndividualAddress != null).GroupBy(d => d.IndividualAddress).Where(g => g.Count() > 1).Select(g => (ushort)g.Key!).ToHashSet();
        // Behind a coupler that was loaded wrongly nobody can be reached, so they come first, the nearest one before the others.
        var here = LineOf(info);
        return [.. devices.Select(d => Look(d, task, from, twins, info)).OrderBy(d => d.IsCoupler ? 0 : 1).ThenBy(d => d.IsCoupler ? Distance(here, d.Address) : 0).ThenBy(d => d.Address)];
    }

    private static PlannedDevice Look(Device d, DeviceTask? wanted, ushort? from, HashSet<ushort> twins, BusInfo info)
    {
        var (address, isUnload) = ((ushort)d.IndividualAddress!, wanted is DeviceTask.Unload or DeviceTask.UnloadAll);
        // As in the window: one that never got its address gets it and all the rest.
        var task = wanted ?? (Inside.Has(d, "IndividualAddressLoaded") ? DeviceTask.Partial : DeviceTask.All);
        var (blockers, warnings) = (new List<string>(), new List<string>());
        if (twins.Contains(address)) blockers.Add("Another device of the project has the same address. Give one of them another first.");
        if (address == info.Address) blockers.Add("The interface itself has this address on the bus. Give one of them another.");
        if (task == DeviceTask.Overwrite && from == null) blockers.Add("Give in from_address the address that the device has now.");
        if (d.Hardware2Program?.ApplicationProgram == null) blockers.Add("Its application program is not in the project. Bring its product with project.addProduct.");
        var hasSerial = d.SerialNumber is { Length: 6 } s && s.Any(b => b != 0);
        DeviceJob? job = null;
        void Try(DeviceTask what)
        {
            try { var made = Inside.Job(d, what, from); if (what == task) job = made; }
            catch (Exception e) when (e is not OutOfMemoryException) { if (!blockers.Contains(e.Message)) blockers.Add(e.Message); }
        }
        Try(task);
        // The first reason may hide others, which the whole program would show.
        if (job == null && !isUnload && task != DeviceTask.Program && blockers.Count > 0) Try(DeviceTask.Program);
        var plan = job?.Plan;
        var key = Inside.ToolKey(d);
        var isSecure = key != null;
        var untried = job == null ? [] : UntriedLoading.Of(job, info.Way?.Kind).ToList();
        warnings.AddRange(untried);
        if (isSecure && !Inside.HasCertificate(d)) warnings.Add("The device certificate is missing in the project. It is required unless the device was already secured with this project.");
        string[] marks = ["ApplicationProgramLoaded", "ParametersLoaded", "CommunicationPartLoaded", "IndividualAddressLoaded"];
        string[] words = ["the program was not loaded yet", "the parameters are other ones than those loaded last", "the group addresses are other ones than those loaded last", "the address was not loaded yet"];
        List<string> changed = isUnload ? [] : [.. marks.Zip(words).Where(m => !Inside.Has(d, m.First)).Select(m => m.Second)];
        if (isUnload) warnings.Add("The device does not work until the next download.");
        if (job?.HasNothingToDo == true) warnings.Add("Nothing has changed since the last download, so nothing will be written. The task program downloads everything again.");
        return new(d, address, NameOf(d), task, from)
        {
            IsCoupler = Inside.IsCoupler(d), Mask = plan?.Options.Mask, HasSerial = hasSerial, Key = key, Changed = changed, Warnings = warnings, Untried = untried, Blockers = blockers,
            Content = job == null ? null : Content(job),
            What = task switch { DeviceTask.Unload => "application will be unloaded", DeviceTask.UnloadAll => "application and individual address will be unloaded", _ => job?.HasNothingToDo == true ? "no changes" : null } ?? (GivesAddress(task) ? "individual address" + (plan == null ? "" : ", ") : "") + plan?.Kind switch
            {
                null => "",
                DownloadKind.Full => "application, parameters, group addresses",
                DownloadKind.Parameters => "parameters",
                DownloadKind.Groups => "group addresses",
                _ => "parameters, group addresses",
            },
        };
    }

    /// <summary>Asks the device whether it is there. Nothing is written.</summary>
    /// <param name="needsYes">Nothing encrypted goes out before somebody has said yes. They are asked after this.</param>
    public static async Task Ask(BusLink link, PlannedDevice d, bool needsYes, CancellationToken cancel)
    {
        if (d.Address == link.Address) return;
        var at = d.Task == DeviceTask.Overwrite && d.From is { } from ? from : d.Address;
        if (needsYes && (d.Key ?? link.Security?.ToolKey(at)) != null)
        {
            // The download looks what is there before it writes. But whoever says yes has to know that nobody has done so yet.
            d.Answer = "not checked yet";
            d.Warnings.Add("Its telegrams are encrypted, so the device is checked only when the download starts.");
            return;
        }
        var found = await link.Ping(at, cancel, d.Key);
        var who = KnxAddress.Individual(at);
        d.Answer = found switch { null => "does not answer", { Mask: { } mask } => $"answers, mask version {mask:X4}", _ => $"is there: {found.Error}" };
        if (found == null)
        {
            if (d.Task == DeviceTask.Overwrite) d.Blockers.Add($"No device answers at {who}, the address that it is said to have now.");
            else if (!GivesAddress(d.Task)) d.Blockers.Add($"{who} does not answer. Check the connection, or load its address first with the task address.");
            else if (d.Task != DeviceTask.AddressBySerial && !d.HasSerial) d.Warnings.Add("The programming button must be pressed when the download of this device starts.");
        }
        else if (d.Mask is { } wanted && found.Mask is { } has && has != wanted) d.Blockers.Add($"{who} has the mask version {has:X4}, and its program in the project is for {wanted:X4}: it is another kind of device.");
        else if (d.Task is DeviceTask.Address or DeviceTask.All && !Inside.Has(d.Dom, "IndividualAddressLoaded")) d.Warnings.Add($"A device already responds at {who}, although this address was never downloaded from the project. It may be a different device.");
    }

    /// <summary>What would be done with each device, and what there is to say about it. Those of which the same is said are told together.</summary>
    public static string Told(IReadOnlyList<PlannedDevice> all, int most)
    {
        var b = new StringBuilder();
        foreach (var g in all.Take(most).GroupBy(d => (d.Task, d.What, d.Answer, Changed: string.Join("; ", d.Changed), Blockers: string.Join('\n', d.Blockers), Warnings: string.Join('\n', d.Warnings))))
        {
            b.Append($"\n{string.Join("; ", g.Select(d => $"{d.Text} {d.Name}".TrimEnd()))} – {NameOf(g.Key.Task)}{(g.Key.What.Length > 0 ? $": {g.Key.What}" : "")}; {g.Key.Answer}");
            if (g.Key.Changed.Length > 0) b.Append($"\n  Changed: {g.Key.Changed}");
            foreach (var t in g.First().Blockers) b.Append($"\n  STOPS IT: {t}");
            foreach (var t in g.First().Warnings) b.Append($"\n  Warning: {t}");
        }
        return all.Count > most ? b.Append($"\n… and {all.Count - most} more.").ToString() : b.ToString();
    }

    // ------------------------------------------------------------ the order

    private static (int Area, int Line) LineOf(BusInfo info) => info.Way?.Kind == BusKind.Routing ? (0, 0) : (info.Address >> 12, info.Address >> 8 & 15);

    /// <summary>How many couplers are between the interface and a coupler.</summary>
    internal static int Distance((int Area, int Line) here, ushort coupler)
    {
        var below = (coupler >> 12, coupler >> 8 & 15);
        // It is in two lines: 1.1.0 in 1.1 and in 1.0, and 1.0.0 in 1.0 and in 0.0.
        var above = below.Item2 != 0 ? (below.Item1, 0) : (0, 0);
        return Math.Min(Between(here, below), Between(here, above));
    }

    private static int Between((int, int) a, (int, int) b)
    {
        static List<(int, int)> Up((int Area, int Line) l) => [.. new[] { l, (l.Area, 0), (0, 0) }.Distinct()];
        var (one, two) = (Up(a), Up(b));
        var at = one.FindIndex(two.Contains);
        return at + two.IndexOf(one[at]);
    }

    // ------------------------------------------------------------ the work

    /// <summary>What would go into a device, to see whether that is still the same later. Null when only its address is given or something is taken away.</summary>
    private static string? Content(DeviceJob job)
    {
        if (job.Plan is not { } plan) return null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var p in plan.Parts)
        {
            hash.AppendData(Encoding.UTF8.GetBytes($"{p.Name}|{p.Object}|{p.Property}|{p.Address}|{p.Data.Length}|"));
            hash.AppendData(p.Data);
        }
        return $"{plan.Kind} {Convert.ToHexString(hash.GetHashAndReset())}";
    }

    /// <summary>All that a person has to see who is asked whether it may be done.</summary>
    private static IEnumerable<BusPart> PartsOf(PlannedDevice d)
    {
        yield return new(d.Address, false, d.Name, d.What);
        if (d.From is { } from) yield return new(from, false, d.Name, $"new individual address {d.Text}");
    }

    /// <summary>
    /// Asks whether it may be done, when that is needed, and then works on the devices one after the other. Each one is a turn of
    /// its own. So the session can say before each of them whether it may still be done, and nothing is left half done. It stops
    /// at the first that fails.
    /// </summary>
    /// <param name="what">All of it in a few words.</param>
    public static async Task<string> Run(Job job, string what, IReadOnlyList<PlannedDevice> devices, Journal journal)
    {
        var station = job.Project.Bus!;
        var link = BusQuestions.Sending(station);
        // Whoever decides has to know that too, and so has the agent when nobody is asked.
        var warnings = devices.SelectMany(d => d.Warnings.Select(w => (Text: w, d))).GroupBy(w => w.Text).Select(g => devices.Count == 1 ? g.Key : $"{string.Join(", ", g.Take(10).Select(w => w.d.Text))}{(g.Count() > 10 ? ", …" : "")}: {g.Key}").ToList();
        var wasAsked = false;
        // Waiting takes no turn: nobody else has to wait for the answer.
        try { await station.Ask(DeviceJob.DeedOf(devices[0].Task), what, [.. devices.SelectMany(PartsOf)], warnings.Count == 0 ? null : string.Join('\n', warnings), () => { wasAsked = true; job.WaitForAnswer(true); }, job.Soon); }
        finally { job.WaitForAnswer(false); }
        for (var i = 0; i < devices.Count; i++)
        {
            job.Soon.ThrowIfCancellationRequested();
            var at = i;
            var result = await Load(job, devices[i], link, i == 0, wasAsked, p => job.Tell(at, p), () => job.Set(at, "at work"), journal);
            job.Set(i, result.Error == null ? "done" : "failed", result.Text);
            if (result.Error == null) continue;
            var left = devices.Count - i - 1;
            throw new BusException($"{devices[i].Text}: {result.Error}{(left == 0 ? "" : $" The {(left == 1 ? "other one was" : $"other {left} were")} not begun.")}");
        }
        return (devices is [_] ? $"{devices[0].Text}: {job.Parts[0].Result}." : $"All {devices.Count} devices are done.") + string.Concat(warnings.Select(w => $"\nWarning: {w}")) + (warnings.Count > 0 ? "\n" : "");
    }

    private static async Task<(string Text, string? Error)> Load(Job job, PlannedDevice d, BusLink link, bool isFirst, bool wasAsked, Action<LoadProgress> tell, Action begun, Journal journal)
    {
        var (project, station, title) = (job.Project, job.Project.Bus!, $"{Title(d.Task)}: {d.Text} {d.Name}".TrimEnd());
        IDisposable turn;
        try { turn = await Turn(job, DeviceJob.DeedOf(d.Task), title, d.From is { } from ? [d.Address, from] : [d.Address], isFirst); }
        catch (BusException e) { return (e.Message, $"it was not begun. {e.Message}"); }
        using (turn)
        {
            begun();
            DeviceJob? work = null;
            string? text = null, error = null;
            try
            {
                work = await project.Use((_, _) =>
                {
                    if (!Inside.IsThere(d.Dom) || d.Dom.IndividualAddress != d.Address) throw new BusException("The device is no longer in the project, or its individual address has changed.");
                    var made = Inside.Job(d.Dom, d.Task, d.From);
                    // Nobody has said yes to that.
                    return !wasAsked || Content(made) == d.Content ? made : throw new BusException("The project was changed after the request. The permission does not cover the new data. Try again.");
                }, job.Now);
                if (station.Link != link) throw new BusException("The bus connection has changed. Try again.");
                work.WaitsForButton += isSo => job.WaitForButton(isSo ? d.Text : null);
                text = await Task.Run(() => work.Run(link, new Telling<LoadProgress>(tell), job.Now), CancellationToken.None);
            }
            catch (OperationCanceledException) when (job.Now.IsCancellationRequested) { text = "Stopped"; throw; }
            catch (Exception e) when (e is not OutOfMemoryException) { error = e is SilentException ? $"{e.Message.TrimEnd('.')}. Check the connection, or download the individual address first (task address)." : Jobs.IsExpected(e) || e is OperationCanceledException ? e.Message : Jobs.Unexpected(e); }
            finally
            {
                // Also when it has stopped halfway: the device is not what it was. The session knows it before the turn is over.
                await Note(project, d, work, title, error ?? text ?? "");
                journal.Note("change_devices", project, d.Text, $"{Title(d.Task)}: {error ?? text}");
            }
            return (error ?? text ?? "", error);
        }
    }

    /// <summary>So long it is waited for somebody else who has come in between two devices.</summary>
    private static readonly TimeSpan MostWaiting = TimeSpan.FromMinutes(2);

    /// <summary>Takes the devices. When a job has done something already, it waits for somebody who works with others now.</summary>
    /// <param name="isFirst">The job has done nothing yet. Then it does not wait: whoever has begun it is told who is at work.</param>
    /// <exception cref="BusException">Somebody else has them, or this may not be done any more.</exception>
    public static async Task<IDisposable> Turn(Job job, BusDeed deed, string what, IReadOnlyList<ushort> devices, bool isFirst)
    {
        var station = job.Project.Bus!;
        for (var time = Stopwatch.StartNew(); ; await Task.Delay(200, job.Soon))
            try { return await station.Begin(deed, what, devices, job.Soon); }
            catch (BusException) when (!isFirst && station.Work is { } other && time.Elapsed < MostWaiting) { job.Tell(job.Percent, $"{other}"); }
    }

    private static async Task Note(OpenProject project, PlannedDevice d, DeviceJob? work, string title, string result)
    {
        try
        {
            await project.Use((_, file) =>
            {
                work?.Note();
                if (Inside.IsThere(d.Dom)) file.Tracing.Note(title, result);
                return true;
            });
        }
        // The session has ended in the meantime. The journal still has it.
        catch (ScriptMistake e) { Console.Error.WriteLine($"{d.Text}: the result could not be saved in the project. {e.Message}"); }
    }
}

/// <summary>Tells at once, on the thread that it comes from. The one of .NET may tell things in another order.</summary>
internal sealed class Telling<T>(Action<T> tell) : IProgress<T> { public void Report(T value) => tell(value); }
