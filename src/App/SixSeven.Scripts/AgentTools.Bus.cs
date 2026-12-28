using System.ComponentModel;
using System.Text;
using Knx.Ets.Sdk.Project;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using SixSeven.Scripting.Api;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts;

/// <summary>The connection to the bus, what devices are asked, and what is changed in them. All of it goes through the session, which says whether it may be done.</summary>
internal sealed partial class AgentTools
{
    /// <summary>More addresses are not looked at in one go, and no more devices are asked for all that they tell.</summary>
    private const int MostScanned = 1024, MostAsked = 40;

    // ------------------------------------------------------------ the connection

    /// <summary>What was found from a session, by names that stay the same as long as this program runs.</summary>
    private readonly Dictionary<(string Session, BusKind, string, int), (string Id, BusChoice Choice)> _choices = [];

    [McpServerTool(Name = "connection", Title = "Connection to the bus", ReadOnly = false, Destructive = false, OpenWorld = true)]
    [Description("The connection of the session to the KNX bus, which all who are in it share. status: how it stands, and who works with devices. find: looks for interfaces. connect and disconnect change it.")]
    public Task<CallToolResult> Connection(string action = "status", [Description("For connect: an id from find, or \"192.168.1.5\", \"192.168.1.5:3671\", \"tcp:192.168.1.5\", \"routing\", \"usb\".")] string? to = null, [Description(OfProject)] string? project = null,
        IProgress<ProgressNotificationValue>? progress = null, CancellationToken cancel = default) => Reply(async () =>
    {
        var p = await projects.GetItself(project, cancel);
        var bus = (SessionBus)p.Bus!;
        switch (action.Trim().ToLowerInvariant())
        {
            case "status": return (Status(p) + await News(p), true);
            case "find":
                var found = await Find(p, bus, cancel);
                return (found.Count == 0 ? "No KNX interface was found. If the user knows its address, connect with that."
                    : string.Join('\n', found.Select(f => $"{f.Id}: {f.Choice.Name}, {f.Choice.Where}{(f.Choice.Address.Length > 0 ? $", {f.Choice.Address}" : "")} – {f.Choice.About}{(f.Choice.IsSecure ? ". Only the user can connect it" : "")}")), true);
            case "connect":
                May(p, BusDeed.Connect);
                if (string.IsNullOrWhiteSpace(to)) throw new ScriptMistake("Say in to what to connect to.");
                var way = await WayTo(to.Trim(), p, bus, cancel);
                if (bus.Info is { IsOn: true, Way: { } now } && (now.Kind, now.Host, now.Port, now.Path) == (way.Kind, way.Host, way.Port, way.Path)) return ($"It is connected already. {Status(p)}", true);
                return await Follow(projects.Jobs.Begin($"Connect over {way.Name}", p, bus, [], async job =>
                {
                    string? why = null;
                    try { await bus.Connect(way, job.WaitForAnswer, job.Soon); }
                    catch (BusException e) { why = e.Message; throw; }
                    finally { projects.Journal.Note("connection", p, way.Name, bus.Info.IsOn && why == null ? $"connected as {KnxAddress.Individual(bus.Info.Address)}" : why ?? "not connected"); }
                    return Status(p);
                }), progress, cancel);
            case "disconnect":
                May(p, BusDeed.Connect);
                if (bus.Info.State == BusState.Off) return (Status(p), true);
                return await Follow(projects.Jobs.Begin($"Disconnect from {bus.Info.Way?.Name}", p, bus, [], async job =>
                {
                    var name = bus.Info.Way?.Name;
                    await bus.Disconnect(job.WaitForAnswer, job.Soon);
                    projects.Journal.Note("connection", p, name, "disconnected");
                    return Status(p);
                }), progress, cancel);
            default: throw new ScriptMistake($"There is no action \"{action}\". It is status, find, connect or disconnect.");
        }
    });

    private async Task<IReadOnlyList<(string Id, BusChoice Choice)>> Find(OpenProject p, SessionBus bus, CancellationToken cancel)
    {
        var found = await bus.Search(cancel);
        lock (_choices)
            return [.. found.Select(c =>
            {
                var key = (p.Session!, c.Way.Kind, c.Way.Kind == BusKind.Usb ? c.Way.Path : c.Way.Host, c.Way.Port);
                return _choices[key] = (_choices.TryGetValue(key, out var known) ? known.Id : $"if-{_choices.Count + 1}", c);
            })];
    }

    private async Task<BusWay> WayTo(string to, OpenProject p, SessionBus bus, CancellationToken cancel)
    {
        BusChoice? choice;
        lock (_choices) choice = _choices.FirstOrDefault(c => c.Key.Session == p.Session && c.Value.Id == to).Value.Choice;
        if (choice == null && to.StartsWith("if-", StringComparison.Ordinal)) throw new ScriptMistake($"There is no interface {to}. The action find shows those that there are.");
        // It is plugged into the computer of the session, and that may be another one.
        if (choice == null && to == "usb") choice = (await bus.Search(cancel)).FirstOrDefault(c => c.Way.Kind == BusKind.Usb) ?? throw new ScriptMistake("There is no KNX interface at a USB port.");
        if (choice is { IsSecure: true }) throw new ScriptMistake($"{choice.Name} is secured, and needs a password or a key. Only the user can connect it, with Connect in the menu Bus of the program. Do not ask them for the password.");
        return choice?.Way ?? Settings.WayTo(to);
    }

    private static string Status(OpenProject p)
    {
        var (i, work) = (p.Bus!.Info, p.Bus.Work);
        // While there is a connection, an error is only why somebody could not change it. They were told that when it was so.
        var text = (i.State switch
        {
            BusState.On => $"Connected over {i.Way?.Name}{(i.IsBusMonitor ? "" : $" with the address {KnxAddress.Individual(i.Address)}")}",
            BusState.Connecting => $"Connecting to {i.Way?.Name}",
            BusState.Lost => $"The connection to {i.Way?.Name} is lost, and the session tries to get it again",
            _ => "Not connected",
        }) + (i.State != BusState.Off && i.By != null ? $", opened by {i.By}" : "") + (i is { IsOn: false, Error: { } error } ? $" ({error.TrimEnd('.')})" : "") + ".";
        if (i.IsBusMonitor && i.IsOn) text += "\nIt is a bus monitor: it hears everything, but nothing can be sent and no device can be asked over it.";
        else if (i.ListensOnly) text += "\nThe user has set it to listen only: nothing can be sent and no device can be asked. Only they can change that, with Listen only in the menu Bus of the program.";
        if (work != null) text += $"\n{work}";
        if (p.ForbiddenOnBus(BusDeed.Look) is { } why) text += $"\n{why}{MoreRights(p)}";
        return text;
    }

    // ------------------------------------------------------------ what may be done

    /// <summary>Stops at once what this one may not do in the session.</summary>
    private static void May(OpenProject p, BusDeed deed) { if (p.ForbiddenOnBus(deed) is { } why) throw new ScriptMistake(why + MoreRights(p)); }

    /// <summary>The project that devices belong to. They know nothing of proposals.</summary>
    private Task<OpenProject> ForDevices(string? name, CancellationToken cancel) => name != null && SessionStore.SessionOf(name.Trim()) is { } main
        ? throw new ScriptMistake($"Devices get what is in the project itself. Nothing of {name} is there before the user has accepted it. For the project itself name {main}.") : projects.GetItself(name, cancel);

    /// <summary>Asks whoever decides, when that is needed.</summary>
    private static async Task AskFirst(Job job, BusDeed deed, IReadOnlyList<BusPart> parts, string? note = null)
    {
        try { await job.Project.Bus!.Ask(deed, job.Title, parts, note, () => job.WaitForAnswer(true), job.Soon); }
        finally { job.WaitForAnswer(false); }
    }

    // ------------------------------------------------------------ asking devices

    [McpServerTool(Name = "ask_devices", Title = "Ask devices", ReadOnly = true, OpenWorld = true)]
    [Description("Asks real devices on the bus, and changes nothing. scan: which ones answer, and which ones the project does not have. info: what they are, their state and errors. groups: also the group addresses that are in them. compare: what is different from the project.")]
    public Task<CallToolResult> AskDevices([Description("scan, info, groups or compare.")] string what, [Description("As [\"1.1.5\"], [\"1.1.1-1.1.20\"], or a line, as [\"1.1\"].")] string[] devices, [Description(OfProject)] string? project = null,
        IProgress<ProgressNotificationValue>? progress = null, CancellationToken cancel = default) => Reply(async () =>
    {
        what = what.Trim().ToLowerInvariant();
        if (what is not ("scan" or "info" or "groups" or "compare")) throw new ScriptMistake($"\"{what}\" is not possible for what. It is scan, info, groups or compare.");
        if (devices.Length == 0) throw new ScriptMistake("Say in devices which ones, as [\"1.1.5\"] or [\"1.1\"].");
        var p = await ForDevices(project, cancel);
        May(p, BusDeed.Look);
        BusQuestions.Sending(p.Bus);
        var names = string.Join(", ", devices);
        if (what == "scan")
        {
            List<ushort> all = [.. devices.SelectMany(Loading.AddressesOf).Distinct()];
            if (all.Count > MostScanned) throw new ScriptMistake($"These are {all.Count} addresses. Look at no more than {MostScanned} in one go, which are {MostScanned / 256} lines.");
            return await Follow(projects.Jobs.Begin($"Scan {names}", p, p.Bus, [], job => Scan(job, names, all)), progress, cancel);
        }
        var those = await p.Use((dom, _) => Loading.Asked(dom, devices, what == "compare"), cancel);
        if (what != "compare" && those.Count > MostAsked) throw new ScriptMistake($"These are {those.Count} devices. Ask no more than {MostAsked} in one go.");
        // What stands against it is told at once.
        if (what == "compare" && those is [{ Dom: { } only }]) await p.Use((_, _) => Inside.Compare(only), cancel);
        return await Follow(projects.Jobs.Begin($"{(what == "compare" ? "Compare" : "Read")} {names}", p, p.Bus, [], job => Ask(job, what, those)), progress, cancel);
    });

    private async Task<string> Scan(Job job, string names, IReadOnlyList<ushort> all)
    {
        var (p, link, seen) = (job.Project, BusQuestions.Sending(job.Project.Bus), 0);
        using var turn = await Loading.Turn(job, BusDeed.Look, job.Title, all, true);
        job.Tell(0, "0 devices found");
        var found = await link.Scan(all, _ => job.Tell(job.Percent, $"{Count(Interlocked.Increment(ref seen), "device")} found"), new Telling<int>(n => job.Tell(n * 100 / all.Count, job.Step)), job.Soon);
        var asked = all.ToHashSet();
        var (known, masks) = await p.Use((dom, _) => (Loading.All(dom).Where(d => d.IndividualAddress is { } a && asked.Contains((ushort)a)).GroupBy(d => (ushort)d.IndividualAddress!).ToDictionary(g => g.Key, g => string.Join(" / ", g.Select(Loading.NameOf))),
            found.Select(f => f.Mask).OfType<ushort>().Distinct().ToDictionary(m => m, m => Inside.MaskName(dom, m))));
        string Mask(FoundDevice f) => f.Mask is { } m ? masks.GetValueOrDefault(m, $"mask version {m:X4}") : f.Error ?? "is there";
        var own = link.Address;
        var silent = known.Where(k => k.Key != own && found.All(f => f.Address != k.Key)).OrderBy(k => k.Key).ToList();
        var b = new StringBuilder($"{Count(found.Count, "device")} {(found.Count == 1 ? "answers" : "answer")} at {Count(all.Count, "address")}.");
        // Most of a line are of the same kind, so that is told once for all of them.
        void Add(string title, IEnumerable<FoundDevice> those, Func<FoundDevice, string> shown)
        {
            foreach (var g in those.GroupBy(Mask)) b.Append($"\n{title}, {g.Key}: {string.Join("; ", g.Take(MostShown).Select(shown))}{(g.Count() > MostShown ? $"; and {g.Count() - MostShown} more" : "")}");
        }
        Add("In the project", found.Where(f => known.ContainsKey(f.Address)), f => $"{KnxAddress.Individual(f.Address)} {known[f.Address]}".TrimEnd());
        Add("NOT in the project", found.Where(f => !known.ContainsKey(f.Address)), f => KnxAddress.Individual(f.Address));
        if (silent.Count > 0) b.Append($"\nIn the project, but does not answer: {string.Join("; ", silent.Take(MostShown).Select(s => $"{KnxAddress.Individual(s.Key)} {s.Value}".TrimEnd()))}{(silent.Count > MostShown ? $"; and {silent.Count - MostShown} more" : "")}");
        if (asked.Contains(own)) b.Append($"\n{KnxAddress.Individual(own)} is the interface itself and was not asked.");
        projects.Journal.Note("ask_devices", p, names, $"scan: {Count(found.Count, "device")} found");
        return b.ToString();
    }

    private async Task<string> Ask(Job job, string what, IReadOnlyList<(ushort Address, string? Name, Device? Dom)> devices)
    {
        var p = job.Project;
        var (link, ring) = (BusQuestions.Sending(p.Bus), p.Bus!.Security);
        // Nobody else can see that a protected device is only asked.
        var secured = await p.Use((_, _) => devices.Where(d => ring.ToolKey(d.Address) != null || d.Dom is { } dom && Inside.IsThere(dom) && Inside.IsSecure(dom)).ToList());
        if (secured.Count > 0) await AskFirst(job, BusDeed.Look, [.. secured.Select(d => new BusPart(d.Address, false, d.Name ?? "", "read only"))], "The telegrams are encrypted (KNX Data Secure). The session cannot check what is read.");
        var (told, same, failed) = (new List<string>(), new List<string>(), 0);
        for (var i = 0; i < devices.Count; i++)
        {
            var (address, name, dom) = devices[i];
            var (text, at, count) = (KnxAddress.Individual(address), i, devices.Count);
            job.Soon.ThrowIfCancellationRequested();
            job.Tell(i * 100 / count, text);
            using var turn = await Loading.Turn(job, BusDeed.Look, job.Title, [address], i == 0);
            try
            {
                if (what != "compare") told.Add($"{text} {name ?? "is not in the project"}: {await Facts(job, link, address, what == "groups")}");
                else if (await Compare(job, link, dom!, text, name!, s => job.Tell(at * 100 / count, count > 1 ? $"{text}: {s}" : s)) is { } others) told.Add(others);
                else same.Add(text);
            }
            catch (Exception e) when (Jobs.IsExpected(e) && !(e is BusException { IsNoBus: true }))
            {
                var why = e is SilentException ? "does not respond" : e.Message;
                projects.Journal.Note("ask_devices", p, text, $"{what}: {why}");
                if (devices.Count == 1) throw new ScriptMistake(e is SilentException ? $"{text} does not answer. Check the connection and the address; scan shows which devices are there." : e.Message);
                failed++;
                told.Add($"{text} {name}: {why}");
            }
        }
        if (same.Count > 0) told.Insert(0, $"The same as in the project: {string.Join(", ", same)}");
        return failed == devices.Count ? throw new ScriptMistake(string.Join('\n', told)) : string.Join('\n', told);
    }

    private async Task<string> Facts(Job job, BusLink link, ushort address, bool isWithGroups)
    {
        var p = job.Project;
        var (dom, key) = await p.Use((d, _) => (d, Inside.Key(d.DefaultInstallation)));
        var r = await BusQuestions.With(link, address, key, (d, c) => Inside.Report(dom, d, isWithGroups, c), job.Soon);
        projects.Journal.Note("ask_devices", p, KnxAddress.Individual(address), "read");
        var b = new StringBuilder(string.Join("; ", r.Facts.DistinctBy(f => f.Name).Select(f => $"{f.Name}: {f.Value}")));
        if (!isWithGroups) return b.ToString();
        if (r.Groups == null) return b.Append("\n  Its group addresses cannot be read.").ToString();
        var its = await p.Use((d, _) => { var scope = new Scope(d); return r.Groups.Select(g => $"{g.Object}: {string.Join(", ", g.Addresses.Select(a => scope.Text(a)))}").ToList(); });
        return b.Append(its.Count == 0 ? "\n  It has no group addresses." : $"\n  Group addresses by the number of the object – {string.Join("; ", its)}").ToString();
    }

    /// <returns>What is different, or null when all is the same.</returns>
    private async Task<string?> Compare(Job job, BusLink link, Device device, string text, string name, Action<string> tell)
    {
        var p = job.Project;
        var work = await p.Use((_, _) => Inside.IsThere(device) ? Inside.Compare(device) : throw new BusException("The device is no longer in the project."), job.Soon);
        await Task.Run(() => work.Run(link, new Telling<LoadProgress>(at => tell(at.Text)), job.Soon), CancellationToken.None);
        var found = await p.Use((_, _) => work.Comparison());
        projects.Journal.Note("ask_devices", p, text, $"compare: {found.Text}");
        // Somebody whose changes are proposals does not write into the log of the project either.
        if (p.Forbidden == null) await Log(p, "Compare device", text, name, found.Text);
        if (found.Match == DeviceMatch.Same) return null;
        var b = new StringBuilder($"{text} {name}: {found.Text}.");
        foreach (var f in found.Findings.Take(MostShown)) b.Append($"\n  {f.Part.ToString().ToLowerInvariant()}, {f.Name}: the project has {Shown(f.Wanted)}, the device {Shown(f.Got)}");
        b.Append(More(found.Findings.Count, MostShown));
        if (found.Match == DeviceMatch.Doubtful) b.Append("\n  The manufacturer does not say that these parameters may be compared: the device may have changed them itself.");
        return b.ToString();
    }

    private static string Shown(string value) => value.Length == 0 ? "nothing" : value.Length > 80 ? $"\"{value[..80]}…\"" : $"\"{value}\"";

    /// <summary>Notes in the log of the project what was done with a device, as the window does. A project has one only when the user wants it.</summary>
    private static async Task Log(OpenProject p, string what, string address, string name, string result)
    {
        try { await p.Use((_, file) => { file.Tracing.Note($"{what}: {address} {name}".TrimEnd(), result); return 0; }); }
        // The session has ended in the meantime. The journal still has it.
        catch (ScriptMistake e) { Console.Error.WriteLine($"{address}: the result could not be saved in the project. {e.Message}"); }
    }

    // ------------------------------------------------------------ changing devices

    [McpServerTool(Name = "change_devices", Title = "Load or reset devices", ReadOnly = false, Destructive = true, OpenWorld = true)]
    [Description("""
        Changes real devices in a building. It cannot be undone, and they do not work meanwhile, so only for what the user has asked for. Look with try first, and tell the user what it says. One device comes after the other, and the first that fails ends it.
        what: partial (what has changed; the default), all (address, program, parameters and groups; the default for a device that never got its address), program, parameters, groups, address (somebody presses the programming button), address_by_serial, overwrite (the device has from_address now), unload, unload_all (its address too), restart, master_reset (all that is in it is lost).
        """)]
    public Task<CallToolResult> ChangeDevices([Description("As they are in the project: [\"1.1.5\", \"1.1.6\"], or all of a line: [\"1.1\"].")] string[] devices, string? what = null, [Description("Changes nothing. Tells what would be done, and all that stands against it.")] bool @try = false,
        string? from_address = null, [Description("For master_reset: the address of the device once more.")] string? confirm = null, [Description(OfProject)] string? project = null,
        IProgress<ProgressNotificationValue>? progress = null, CancellationToken cancel = default) => Reply(async () =>
    {
        what = what?.Trim().ToLowerInvariant();
        var isReset = what is "restart" or "master_reset";
        var task = isReset ? null : Loading.TaskOf(what, "restart", "master_reset");
        ushort? from = string.IsNullOrWhiteSpace(from_address) ? null : BusQuestions.Device(from_address);
        var p = await ForDevices(project, cancel);
        May(p, @try ? BusDeed.Look : isReset ? BusDeed.Reset : DeviceJob.DeedOf(task ?? DeviceTask.Partial));
        BusQuestions.Sending(p.Bus);
        if (isReset) return await Follow(await Reset(p, devices, what == "master_reset", confirm, @try, cancel), progress, cancel);
        var info = p.Bus!.Info;
        var all = await p.Use((dom, _) => Loading.Prepare(dom, devices, task, from, info), cancel);
        var title = all is [var one] ? $"{Loading.Title(one.Task)} {one.Text} {one.Name}".TrimEnd() : task is { } same ? $"{Loading.Title(same)}: {all.Count} devices" : $"Download {all.Count} devices";
        IReadOnlyList<JobPart> parts = @try ? [] : [.. all.Select(d => new JobPart(d.Text, d.Name))];
        return await Follow(projects.Jobs.Begin(@try ? $"Look what this would do: {title}" : title, p, p.Bus, parts, job => Load(job, title, all, @try)), progress, cancel);
    });

    private async Task<string> Load(Job job, string title, IReadOnlyList<PlannedDevice> all, bool isTry)
    {
        var (p, station) = (job.Project, job.Project.Bus!);
        var link = BusQuestions.Sending(station);
        BusQuestions.NotNow(station);
        for (var i = 0; i < all.Count; i++)
        {
            job.Tell(i * 100 / all.Count, $"Ask {all[i].Text}");
            await Loading.Ask(link, all[i], p.May.Bus == BusRight.Ask, job.Soon);
        }
        var bad = all.Where(d => d.Blockers.Count > 0).ToList();
        if (bad.Count > 0) throw new ScriptMistake($"{(isTry ? "" : "Nothing was done. ")}Something stands against it for {(bad.Count == all.Count ? all.Count == 1 ? "it" : "all of them" : $"{bad.Count} of {all.Count}")}. Put that right, or do the others alone.{Loading.Told(isTry ? all : bad, MostShown)}");
        if (isTry) return $"This would be done, in this order. Nothing was written yet.{Loading.Told(all, MostShown)}{(p.May.Bus == BusRight.Ask ? "\nThe user is asked in the window before it is done." : "")}";
        var said = await Loading.Run(job, title, all, projects.Journal);
        return $"{said}{(p.May.Project == Right.Work ? " What is loaded is noted in the project, and save_project keeps that." : "")}";
    }

    private async Task<Job> Reset(OpenProject p, string[] names, bool isMaster, string? confirm, bool isTry, CancellationToken cancel)
    {
        var those = await p.Use((dom, _) => Loading.Asked(dom, names, isMaster), cancel);
        if (isMaster && those.Count != 1) throw new ScriptMistake("A master reset is for one device in each call.");
        // Full access takes the questions away, and not this.
        if (isMaster && !isTry && (string.IsNullOrWhiteSpace(confirm) || BusQuestions.Device(confirm) != those[0].Address)) throw new ScriptMistake($"A master reset takes everything out of the device. Give its address in confirm too, \"{KnxAddress.Individual(those[0].Address)}\", when the user really wants that.");
        if (those.FirstOrDefault(d => d.Address == p.Bus!.Info.Address) is { Address: > 0 } own) throw new ScriptMistake($"{KnxAddress.Individual(own.Address)} is the address of the interface itself. It is not touched.");
        var (what, detail) = isMaster ? ("Master reset", "individual address, application, parameters and keys will be deleted") : ("Restart", "restart");
        var title = $"{what} {(those.Count > 5 ? $"{those.Count} devices" : string.Join(", ", those.Select(d => KnxAddress.Individual(d.Address))))}";
        return projects.Jobs.Begin(title, p, p.Bus, isTry ? [] : [.. those.Select(d => new JobPart(KnxAddress.Individual(d.Address), d.Name ?? ""))], async job =>
        {
            var link = BusQuestions.Sending(p.Bus);
            if (isTry) return $"This would be done. Nothing was sent yet.{string.Concat(those.Select(d => $"\n{KnxAddress.Individual(d.Address)} {d.Name ?? "(not in the project)"}: {detail}"))}";
            await AskFirst(job, BusDeed.Reset, [.. those.Select(d => new BusPart(d.Address, false, d.Name ?? "not in the project", detail))]);
            for (var i = 0; i < those.Count; i++)
            {
                job.Soon.ThrowIfCancellationRequested();
                using var turn = await Loading.Turn(job, BusDeed.Reset, title, [those[i].Address], i == 0);
                if (p.Bus!.Link != link) throw new BusException("The connection to the bus is another one now. Nothing more was sent.");
                job.Set(i, "at work");
                var (text, said) = (KnxAddress.Individual(those[i].Address), "Stopped");
                try
                {
                    said = isMaster ? await MasterReset(p, link, those[i], job.Now) : await BusQuestions.With(link, those[i].Address, await p.Use((dom, _) => Inside.Key(dom.DefaultInstallation)), async (d, c) => { await d.Restart(c); return "Device restarted"; }, job.Now);
                    job.Set(i, "done", said);
                }
                catch (SilentException) { throw Failed($"{text} does not respond. Check the connection and the address. ask_devices with scan lists the devices that respond."); }
                catch (Exception e) when (e is BusException or ScriptMistake) { throw Failed(e.Message); }
                finally
                {
                    projects.Journal.Note("change_devices", p, text, $"{what}: {said}");
                    // It belongs to the work with the device, so it is noted before the turn is over.
                    await Log(p, what, text, those[i].Name ?? "", said);
                }
                BusException Failed(string why) { said = why; job.Set(i, "failed", why); return new(why); }
            }
            return those.Count == 1 ? $"{job.Parts[0].Address}: {job.Parts[0].Result}." : $"All {those.Count} devices start again.";
        });
    }

    /// <summary>Puts a device back to how it was made, when it is surely the one that is meant.</summary>
    private static async Task<string> MasterReset(OpenProject p, BusLink link, (ushort Address, string? Name, Device? Dom) device, CancellationToken cancel)
    {
        var text = KnxAddress.Individual(device.Address);
        var (key, wanted) = await p.Use((dom, _) => (Inside.Key(dom.DefaultInstallation), Inside.Identity(Loading.Find(dom, text))));
        var said = await BusQuestions.With(link, device.Address, key, async (d, c) =>
        {
            if (Doubt(wanted, await DeviceIdentity.Ask(d, c)) is { } doubt) throw new BusException($"{doubt}. {text} was not reset. Only the user can reset it anyway, with Master Reset in the menu Download.");
            var wait = await d.Reset(BusDevice.FactoryReset, 0, c);
            return $"Reset to the ex-factory state{(wait > TimeSpan.Zero ? $", takes up to {(int)wait.TotalSeconds} s" : "")}. The individual address and the application must be downloaded again (task all)";
        }, cancel);
        try { await p.Use((dom, _) => { if (Loading.All(dom).FirstOrDefault(d => d.IndividualAddress == device.Address) is { } d) Inside.NoteReset(d); return 0; }, CancellationToken.None); }
        // The session has ended in the meantime. The journal still has it.
        catch (ScriptMistake e) { Console.Error.WriteLine($"{text}: the result could not be saved in the project. {e.Message}"); }
        return said;
    }

    /// <summary>
    /// Why it is not sure that the device of the project has answered. The user can look at a device before it is reset, and an
    /// agent cannot. So a number that is missing is a doubt here, for the mask is the same in many devices.
    /// </summary>
    private static string? Doubt(DeviceIdentity wanted, DeviceIdentity found) => wanted.Differences(found) is { Count: > 0 } others ? $"The device does not match the project: {string.Join("; ", others)}"
        : wanted.Serial == null ? "The serial number of the device is missing in the project, so it may be a different device"
        : found.Serial == null ? "The device does not report its serial number, so it may be a different device" : null;
}
