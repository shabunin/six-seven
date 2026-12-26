using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

// Loading devices: what the user wants of them, and how it goes on.
public sealed partial class ProjectView
{
    private Act?[] _loading = [];

    // The names and the keys are those that people know from other KNX tools. The first one is what the button
    // of the toolbar does.
    private Act _download = null!, _check = null!;

    private Act?[] Loading()
    {
        return
        [
            _download = With("_Download", LoadNeeded, "Ctrl+D", Key.D, ModifierKeys.Control, Icons.Download, "program load write"),
            With("Download _All", d => Load(DeviceTask.All, d), "Ctrl+Shift+L", Key.L, ModifierKeys.Control | ModifierKeys.Shift),
            With("Download _Partial", d => Load(DeviceTask.Partial, d), "Ctrl+Shift+D", Key.D, ModifierKeys.Control | ModifierKeys.Shift),
            With("Download _Individual Address", d => Load(DeviceTask.Address, d), "Ctrl+Shift+I", Key.I, ModifierKeys.Control | ModifierKeys.Shift, also: "program button", isLoaded: d => d.IndividualAddressLoaded),
            With("Individual Address by _Serial Number", d => Load(DeviceTask.AddressBySerial, d), also: "download", lacks: d => d.All(o => o.SerialNumber is { Length: 6 }) ? null : "The serial number is not known"),
            With("_Overwrite Individual Address…", Overwrite, "Ctrl+Shift+Alt+I", Key.I, ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt, also: "change", lacks: d => d.Count == 1 ? null : "Only for one device at a time"),
            With("Download Applica_tion", d => Load(DeviceTask.Program, d), "Ctrl+Shift+Alt+D", Key.D, ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt, also: "program", isLoaded: d => d.ApplicationProgramLoaded),
            With("Download Para_meters", d => Load(DeviceTask.Parameters, d), isLoaded: d => d.ParametersLoaded),
            With("Download _Group Addresses", d => Load(DeviceTask.Groups, d), isLoaded: d => d.CommunicationPartLoaded),
            null,
            With("_Unload Application…", d => Load(DeviceTask.Unload, d), also: "erase remove program"),
            With("Unload Application a_nd Address…", d => Load(DeviceTask.UnloadAll, d), "Ctrl+U", Key.U, ModifierKeys.Control, also: "erase remove program"),
            With("Master R_eset…", MasterReset, also: "factory"),
            null,
            With("_Restart Device", d => { foreach (var one in d) Begin(new(one, OnlineOperationType.ResetDevice)); }, "Ctrl+R", Key.R, ModifierKeys.Control, also: "reset reboot"),
            With("_Compare Device", d => Load(DeviceTask.Compare, d), also: "verify difference", deed: BusDeed.Look),
            null,
            _check = new("Chec_k Devices…", ShowReview)
            {
                Icon = Icons.Check, Of = Thing.WithDevices | Thing.GroupObject | Thing.Topology | Thing.WithoutLine | Thing.DeviceFolder, Wants = "a device, line or room", Also = "review ready",
                Lacks = c => c.Devices.Count == 0 ? "There is no device in it" : null, Tells = c => TellOf(c.Devices, c),
            },
        ];

        // All of them are for devices with an address, wherever these are.
        Act With(string header, Action<IReadOnlyList<Device>> work, string gesture = "", Key key = Key.None, ModifierKeys modifiers = ModifierKeys.None,
            System.Windows.Media.ImageSource? icon = null, string? also = null, Func<IReadOnlyList<Device>, string?>? lacks = null, Func<Device, bool>? isLoaded = null, BusDeed deed = BusDeed.Load) =>
            new(header, c => work(ToLoad(c)), gesture, key, modifiers)
            {
                Icon = icon, Of = Thing.WithDevices | Thing.GroupObject, Wants = "a device", Also = also, IsLoaded = isLoaded,
                Lacks = c => NoBusFor(deed) ?? (c.Devices.Count == 0 ? "There is no device in it" : ToLoad(c) is { Count: > 0 } some ? lacks?.Invoke(some) : c.Devices.Count == 1 ? "The device has no address yet" : "The devices have no address yet"),
                Tells = c => TellOf(ToLoad(c), c),
            };
    }

    /// <summary>Which devices it is done with, when they are not simply what is chosen: "12 devices" of a line.</summary>
    private static string? TellOf(IReadOnlyList<Device> devices, Chosen c) =>
        devices.Count == 0 || devices.Count == c.Things.Count && c.Kinds == Thing.Device ? null : devices.Count == 1 ? Chosen.NameOf(devices[0]) : Chosen.Count(devices);

    /// <summary>What a download is still needed for, in a few words, or null. The usual one tells all that waits.</summary>
    private string? Waits(Act a, Chosen c)
    {
        var devices = ToLoad(c);
        if (devices.Count == 0) return null;
        if (a == _download)
        {
            if (devices is [var one])
                return string.Join(", ", _loading.OfType<Act>().Where(l => l.IsLoaded?.Invoke(one) == false).Select(l => l.Name["Download ".Length..].ToLowerInvariant())) is { Length: > 0 } parts ? $"not loaded: {parts}" : ProjectTree.NeedsDownload(one) ? "not loaded" : "all is loaded";
            return Some(ProjectTree.NeedsDownload) ?? "all is loaded";
        }
        return a.IsLoaded is { } isLoaded ? Some(d => !isLoaded(d)) : null;
        string? Some(Func<Device, bool> waits) => devices.Count(waits) switch { 0 => null, var n when n == devices.Count => "not loaded", var n => $"{n} of {devices.Count} not loaded" };
    }

    /// <summary>The usual download: a device that never got its address gets it and all the rest, the others get what has changed.</summary>
    private void LoadNeeded(IReadOnlyList<Device> devices) => Load(DeviceTask.Partial, devices, each: d => d.IndividualAddressLoaded ? DeviceTask.Partial : DeviceTask.All);

    /// <summary>What is done with devices, for the panel and the sidebar.</summary>
    internal JobList Jobs { get; } = new();

    private void BeginLoading()
    {
        FillMenu(LoadMenu.Items, _loading);
        LoadMenu.SubmenuOpened += (_, e) => { if (e.OriginalSource == LoadMenu) Check(LoadMenu.Items, Here); };
        (Jobs.Stop, Jobs.Open) = (Stop, ShowAnswer);
        SidebarOperations.SerialWanted = UseSerial;
        SidebarOperations.Show(Jobs);
    }

    private static IReadOnlyList<Device> ToLoad(Chosen c) => [.. c.Devices.Where(d => d.IndividualAddress != null)];

    private void UpdateCheckButton()
    {
        if (CheckQuick != null) CheckQuick.IsEnabled = _model != null && (Here.Kinds & _check.Of) != Thing.None;
    }

    private void ShowReview(object sender, RoutedEventArgs e) => ShowReview(Here);

    // A review includes devices without an address. That of the topology is for the devices that the table shows.
    private void ShowReview(Chosen c)
    {
        if (_model is not { } model) return;
        if (c.Devices.Count == 0) { Word.Text = "Select a device, line or room containing devices."; return; }
        ReviewDevices(model, c.Devices);
    }

    private void ReviewDevices(ProjectWorkspace model, IReadOnlyList<Device> devices)
    {
        if (_model != model || devices.Count == 0) return;
        var review = new DeviceReview(Frame, model, Bus, devices);
        if (review.ShowDialog() == true && review.Requested is { } task)
            Load(task, devices, review: review);
    }

    private static string NameOf(DeviceTask task) => task switch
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

    private static OnlineOperationType TypeOf(DeviceTask task) => task switch
    {
        DeviceTask.Unload or DeviceTask.UnloadAll => OnlineOperationType.UnloadDevice,
        DeviceTask.Compare => OnlineOperationType.CompareDevice,
        _ => OnlineOperationType.LoadDevice,
    };

    private void Overwrite(IReadOnlyList<Device> devices)
    {
        var device = devices[0];
        AskFor($"Overwrite an address with {device.IndividualAddressString}", "Overwrite", "Address that the device has now", "", "15.15.255 for one that never had another. Nobody has to press its button.",
            t => Load(DeviceTask.Overwrite, [device], KnxAddress.TryIndividual(t, out var a) ? a : throw new ValueException($"{t} is no address of a device, like 1.1.5.")));
    }

    /// <param name="each">What is done with each device, when it is not the same for all of them.</param>
    private async void Load(DeviceTask task, IReadOnlyList<Device> devices, ushort? from = null, DeviceReview? review = null, Func<Device, DeviceTask>? each = null)
    {
        if (devices.Count == 0 || _looksThrough) return;
        var (link, workspace, isUnload) = (Bus.Link, _model, task is DeviceTask.Unload or DeviceTask.UnloadAll);
        bool Current() => link != null && Bus.Link == link && Bus.Info is { CanSend: true } &&
            workspace != null && _model == workspace && review?.Current(_model, Bus) != false;
        // Nothing for one device of which there is nothing to say: it starts at once.
        async Task<(string Text, MessageBoxImage Image)?> Question()
        {
            if (task == DeviceTask.Compare) return null;
            var (isOne, what) = devices is [var one] ? (true, $"{one.IndividualAddressString} {ProjectTree.NameOf(one)}".TrimEnd()) : (false, $"{devices.Count} devices, {devices[0].IndividualAddressString} – {devices[^1].IndividualAddressString}");
            var twins = Twins(devices);
            if (isUnload) return ($"{what}: {(isOne ? "it does" : "they do")} nothing any more until {(isOne ? "it is" : "they are")} loaded again{(task == DeviceTask.UnloadAll ? ", and the address is gone too" : "")}.{twins}", MessageBoxImage.Warning);
            var untried = twins + await Untried(workspace!.File, devices, d => each?.Invoke(d) ?? task, from);
            if (isOne && review == null && untried == "") return null;
            return ($"{what}: what the project has is written into {(isOne ? "it" : "them")}, and {(isOne ? "it starts" : "they start")} again.{untried}", untried == "" ? MessageBoxImage.Question : MessageBoxImage.Warning);
        }
        if (!Current()) { Word.Text = "Project or connection changed. Check the selection again."; return; }
        for ((string, MessageBoxImage)? asked = null; ;)
        {
            var version = workspace!.Version;
            var question = await Question();
            if (!Current()) { Word.Text = "Project or connection changed. Check the selection again."; return; }
            if (question is not { } now || question == asked) break;
            if (MessageBox.Show(Frame, now.Text, each == null ? NameOf(task) : "Download", MessageBoxButton.OKCancel, now.Image) != MessageBoxResult.OK) return;
            if (!Current()) { Word.Text = "Project or connection changed. Download canceled."; return; }
            // Another download that ends meanwhile changes the project too, and so do others in a session. The answer holds as long as the question is the same.
            if (workspace.Version == version) break;
            asked = question;
        }
        ShowProgress();
        var compared = task == DeviceTask.Compare ? ShowCompared(devices) : null;
        foreach (var d in devices)
        {
            var its = each?.Invoke(d) ?? task;
            Begin(new(d, TypeOf(its)) { Task = its, From = from, Compared = compared });
        }
    }

    /// <summary>The devices of a download are looked through just now, and it begins after that.</summary>
    private bool _looksThrough;

    /// <summary>Which of them share their address with another device of the project, for the question before something is written.</summary>
    private static string Twins(IReadOnlyList<Device> devices)
    {
        var chosen = devices.ToHashSet();
        var some = devices.Select(d => d.Workspace()).Distinct().SelectMany(w => w.Project.Installations.Of<Installation>()).SelectMany(i =>
        {
            var all = i.AllDevices.Of<Device>().ToList();
            var twice = SearchHit.Duplicates(all);
            return all.Where(d => chosen.Contains(d) && d.IndividualAddress is { } a && twice.Contains(a));
        }).ToList();
        if (some.Count == 0) return "";
        // A device with another serial number than in the project is not touched.
        var isKnown = some.All(d => d.SerialNumber is { Length: 6 });
        return $"\n\n{(devices.Count == 1 ? "" : List([.. some.Select(d => d.IndividualAddressString).Distinct()]) + ": ")}Another device of the project has the same address.{(isKnown ? "" : " The one that answers there is taken.")}";
    }

    /// <summary>The first ones by their names, and how many more there are.</summary>
    private static string List(IReadOnlyList<string> some)
    {
        const int most = 12;
        return $"{string.Join(", ", some.Take(most))}{(some.Count > most ? $" and {some.Count - most} more" : "")}";
    }

    /// <summary>What of a download was never tried on real devices, for the question before it. Only the project is looked at, and not the bus.</summary>
    private async Task<string> Untried(KnxProject file, IReadOnlyList<Device> devices, Func<Device, DeviceTask> task, ushort? from)
    {
        var all = new List<(string Address, IReadOnlyList<string> Reasons)>();
        var isOne = devices.Count == 1;
        _looksThrough = true;
        try
        {
            if (!isOne) Word.Text = $"Look through {devices.Count} devices…";
            foreach (var d in devices)
            {
                // Many of them take some seconds, and the window goes on meanwhile.
                if (!isOne) await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                try { all.Add((d.IndividualAddressString, UntriedLoading.Of(new DeviceJob(file, d.Element(), task(d), from), Bus.Info.Way?.Kind, Preferences.Current.UseSerialNumbers || _wantsSerials))); }
                // Why it cannot be loaded is told when its turn comes.
                catch (Exception e) when (e is not OutOfMemoryException) { }
            }
            if (!isOne) Word.Text = "";
        }
        finally { _looksThrough = false; }
        return string.Concat(all.SelectMany(d => d.Reasons, (d, reason) => (d.Address, reason)).GroupBy(d => d.reason, d => d.Address).Select((g, i) =>
        {
            var some = g.ToList();
            var which = some.Count == devices.Count ? "" : $"{List(some)}: ";
            return $"{(i == 0 ? "\n\n" : "\n")}{which}{g.Key}";
        }));
    }

    private void MasterReset(IReadOnlyList<Device> devices)
    {
        var isOne = devices.Count == 1;
        var what = isOne ? $"{devices[0].IndividualAddressString} {ProjectTree.NameOf(devices[0])}".TrimEnd() : $"{devices.Count} devices, {devices[0].IndividualAddressString} – {devices[^1].IndividualAddressString}";
        if (MessageBox.Show(Frame, $"{what}: {(isOne ? "it goes" : "they go")} back to the state of a new device. The address, the program, the parameters and the keys in {(isOne ? "it" : "them")} are lost, and that cannot be undone. {(isOne ? "It does" : "They do")} nothing any more until everything is loaded again, the address too.",
            "Master reset", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        ShowProgress();
        Dictionary<Device, (DeviceIdentity?, string?)> round = [];
        foreach (var d in devices) Begin(new(d, OnlineOperationType.ResetDevice) { Round = round });
    }

    private async Task<string> Reset(Operation o, BusLink link, ushort address)
    {
        if (address == link.Address) throw new BusException($"{KnxAddress.Individual(address)} is the address of the interface itself. It is not touched.");
        var device = o.Device!;
        if (!o.Round!.ContainsKey(device))
        {
            await LookThrough(o, link);
            ValidateTarget(o);
        }
        var (who, error) = o.Round[device];
        if (error != null) throw new BusException(error);
        o.Line!.State = "Resets it";
        await using var d = new BusDevice(link, address, toolKey: link.Security?.ToolKey(address));
        // Some time may have gone since then.
        if (who!.Differences(await DeviceIdentity.Ask(d, o.Over.Token)).Count > 0) throw new BusException($"Another device answers at {KnxAddress.Individual(address)} now than a moment ago. It was not reset.");
        var model = _model;
        if (model != null && KeyOf(model) is { } key) await d.Authorize(key, o.Over.Token);
        var wait = await d.Reset(BusDevice.FactoryReset, 0, o.Over.Token);
        if (model != null && _model == model)
        {
            DeviceJob.NoteReset(model.File, device.Element());
            Refresh();
        }
        return $"It resets itself{(wait > TimeSpan.Zero ? $", which takes up to {(int)wait.TotalSeconds} s" : "")}. Nothing is loaded in it any more";
    }

    /// <summary>
    /// Asks all devices of a round who they are, before the first of them is reset. The program may be connected to another
    /// building, where other devices have these addresses. Who wants to reset one of them all the same says so once more.
    /// </summary>
    private async Task LookThrough(Operation first, BusLink link)
    {
        // The first begins before the others are in the queue.
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        List<Operation> all = [first, .. _operations.Where(o => o.Round == first.Round)];
        var found = new Dictionary<Device, (DeviceIdentity? Who, string? Error)>();
        foreach (var o in all)
        {
            // It may be stopped in the meantime. What else stands against it is told when its turn comes.
            if (o.Line!.IsOver || o.Device is not { } device || o.Destination is not { } address || address == link.Address) continue;
            first.Line!.State = $"Asks {o.Line.Address} who it is";
            try
            {
                await using var d = new BusDevice(link, address, toolKey: link.Security?.ToolKey(address));
                found[device] = (await DeviceIdentity.Ask(d, first.Over.Token), null);
            }
            catch (BusException e) when (!e.IsNoBus) { found[device] = (null, e.Message); }
        }
        all.RemoveAll(o => o.Line!.IsOver);
        var others = new List<string>();
        foreach (var o in all)
            if (o.Device is { } device && device.Element().Document != null && found.GetValueOrDefault(device).Who is { } who
                && DeviceIdentity.Of(device.Workspace().File, device.Element()).Differences(who) is { Count: > 0 } what)
                others.Add($"{o.Line!.Address} {o.Line.Name}".TrimEnd() + $": {string.Join("; ", what)}.");
        const int most = 12;
        var names = string.Join("\n", others.Take(most)) + (others.Count > most ? $"\nand {others.Count - most} more" : "");
        if (others.Count > 0 && MessageBox.Show(Frame, all.Count == 1 ? $"Another device than the one of the project has answered.\n{names}\n\nIt may belong to another building. Reset it all the same?"
            : $"{others.Count} of {all.Count} devices are others than those of the project.\n{names}\n\nThey may belong to another building. Reset all {all.Count} devices all the same? With Cancel none of them is reset.",
            "Master reset", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
        {
            foreach (var o in _operations.Where(o => o.Round == first.Round).ToList()) Stop(o.Line!);
            throw new OperationCanceledException();
        }
        // Not before the question: when the first is stopped, the next one has to ask it.
        foreach (var (device, what) in found) first.Round![device] = what;
    }

    /// <summary>
    /// How far an operation is and how it ends is to be seen: in the panel for that when there is one, and else in the sidebar.
    /// The user goes on where they are, so no panel is opened for it and none is made the active one.
    /// </summary>
    private void ShowProgress()
    {
        if (_panels.LastOrDefault(p => p.Kind == JobsKind) is not { } panel) { EnsureSidebarExpanded(SidebarSection.Operations); return; }
        // In a tab group with the panel that is used it would cover that one.
        if (panel.Body.IsVisible || PanelDock.Group(panel.Body) is { } group && ActivePanel is { } used && PanelDock.Group(used.Body) == group) return;
        var active = _activePanel;
        PanelDock.Select(panel.Body);
        ActivatePanel(active);
    }

    /// <summary>Puts something behind what is to do already.</summary>
    private void Begin(Operation o)
    {
        TellOfInterface();
        o.Connection = Bus.Link;
        if (o.Device is { } device) o.Destination = device.IndividualAddress;
        o.Line = new(o.Destination is { } at ? KnxAddress.Individual(at) : o.Device?.IndividualAddressString ?? "", o.Device is { } known ? ProjectTree.NameOf(known) : "",
            o.Task is { } task ? NameOf(task) : o.Round != null ? "Master reset" : o.Type == OnlineOperationType.ResetDevice ? "Restart device" : "Device info")
        {
            Connection = Bus.Info is { IsOn: true } info ? $"{KnxAddress.Individual(info.Address)} {info.Way?.Name}".TrimEnd() : "",
        };
        Jobs.Add(o.Line);
        _operations.Add(o);
        o.Tell(OnlineOperationState.Waiting);
        if (_operating == null) RunOperations();
    }

    private void UseSerial(JobLine line)
    {
        // For all devices that are still to come the serial number is tried first.
        if (_operating is not { } now || now.Line != line) return;
        _wantsSerials |= line.IsForAll;
        now.UseSerial?.Invoke();
    }

    private void Stop(JobLine line)
    {
        if (_operating is { } now && now.Line == line) { Stop(now); return; }
        if (_operations.Find(o => o.Line == line) is not { } waiting) return;
        _operations.Remove(waiting);
        End(waiting, OnlineOperationState.Canceled, "Not begun");
    }

    private static void Stop(Operation o)
    {
        if (o.Over.IsCancellationRequested) return;
        o.Line!.State = "Stops…";
        o.Tell(OnlineOperationState.Canceling);
        o.Over.Cancel();
    }

    private static void End(Operation o, OnlineOperationState state, string text, string? error = null)
    {
        var line = o.Line!;
        // What was done to a device belongs to the log of its project, however it ended. To look at one is no work on the project.
        if (!o.IsOnlyLooking && o.Device is { } device && device.Element().Document != null) device.Workspace().File.Tracing.Note($"{line.What}: {line.Address} {line.Name}".TrimEnd(), text);
        (line.IsRunning, line.IsFailed, line.State) = (false, state != OnlineOperationState.Finished, text);
        if (state == OnlineOperationState.Finished) { line.Percent = 100; o.Percent?.Invoke(100); }
        (line.WaitsForButton, line.IsSerialPossible) = (false, false);
        line.IsOver = true;
        o.Compared?.End(o.Device!, text);
        o.Tell(state, error);
    }

    /// <summary>Asks for the key when the device is closed with one, and tries it again.</summary>
    private async Task<string> RunOpened(Operation o, DeviceTask task)
    {
        for (uint? tried = null; ;)
            try { return await Run(o, task); }
            catch (ClosedException e)
            {
                if (AskForKey(tried is { } wrong ? $"{wrong:X8} does not open {o.Line!.Address}." : e.Message) is not { } key) throw;
                o.Over.Token.ThrowIfCancellationRequested();
                tried = key;
                if (!_together.Keys.Contains(key)) _together.Keys.Add(key);
            }
    }

    private uint? AskForKey(string why)
    {
        uint? key = null;
        AskFor("BCU key", "Use", "Key", "", $"{why} Enter its eight digits, as ETS shows them. The key is also tried with the other devices of this project. It is not stored.", t => key = Read(t), t => Read(t));
        return key;
        static uint Read(string t) => t.Length == 8 && uint.TryParse(t, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out var k) ? k : throw new ValueException($"{t} is no key: it has eight digits, 0 to 9 and A to F.");
    }

    /// <summary>Does what is to do with a device, and notes in the project what has become of it.</summary>
    private async Task<string> Run(Operation o, DeviceTask task)
    {
        var link = Bus.Link ?? throw new BusException("There is no connection to the bus.");
        if (_model is not { } model || o.Device is not { } device || device.Workspace() != model || device.Element().Document == null) throw new BusException("The device is not in the project any more.");
        var line = o.Line!;
        line.State = "Prepares";
        // It is seen before the program is looked through, which may take a moment.
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        o.Over.Token.ThrowIfCancellationRequested();
        ValidateTarget(o);
        o.Compared?.Tell(device, "Compares");
        var job = new DeviceJob(model.File, device.Element(), task, o.From) { Keys = [.. _together.Keys] };
        job.WaitsForButton += isSo => Dispatcher.BeginInvoke(() => (line.WaitsForButton, line.IsSerialPossible) = (isSo && !line.IsOver, isSo && !line.IsOver && job.KnowsSerial));
        o.UseSerial = job.UseSerial;
        // Where the project knows the number, nobody has to go to the device.
        if ((Preferences.Current.UseSerialNumbers || _wantsSerials) && job.KnowsSerial) job.UseSerial();
        var percent = -1;
        var progress = new Doing(p => Dispatcher.BeginInvoke(() =>
        {
            if (line.IsOver || o.Over.IsCancellationRequested) return;
            (line.State, line.Percent) = (p.Text, p.Percent);
            if (percent != (percent = p.Percent)) Tell(() => o.Percent?.Invoke((uint)p.Percent));
        }));
        try
        {
            var text = await Task.Run(() => job.Run(link, progress, o.Over.Token));
            if (task != DeviceTask.Compare) return text;
            var result = job.Comparison();
            // An app may have wanted it. Its users see what is different too.
            if (o.Compared == null && result.Match != DeviceMatch.Same) o.Compared = ShowCompared([device]);
            o.Compared?.Show(device, result);
            return result.Text;
        }
        catch (BusException) when (o.Compared != null) { o.Compared.Show(device, job.Comparison()); throw; }
        finally
        {
            // Also when it has stopped halfway, or was taken out of the project meanwhile: the device is not what it was.
            if (_model == model && task != DeviceTask.Compare) { job.Note(); Refresh(); }
        }
    }

    /// <summary>Opens the window that the results of comparing go into.</summary>
    private CompareWindow ShowCompared(IReadOnlyList<Device> devices)
    {
        var window = new CompareWindow(Frame, devices);
        window.Updated += Refresh;
        window.Show();
        return window;
    }

    private sealed class Doing(Action<LoadProgress> tell) : IProgress<LoadProgress> { public void Report(LoadProgress value) => tell(value); }

    /// <summary>The project is not shown here any more, and the next one begins with a list of its own.</summary>
    /// <param name="goesOn">Another window has the project too. What is not over is seen there from now on.</param>
    private void LeaveJobs(bool goesOn)
    {
        // What a download does was asked for by then, see below. A device that is only looked at needs no question.
        if (!goesOn) ((IShellCallbacks)this).CancelOperations();
        else foreach (var line in Jobs.Lines.Where(l => !l.IsOver).ToList()) Beside.First().Jobs.Add(line);
        Jobs.Lines.Clear();
    }

    /// <summary>A device that is loaded just now must not be forgotten in the middle.</summary>
    /// <returns>False: the user wants it to go on.</returns>
    private bool MayEndLoading()
    {
        if (_operating is not { Task: not null } now || _together.Operator != this) return true;
        if (MessageBox.Show(Frame, $"{now.Line!.Address}: {now.Line.What}. This is not over yet, and if it stops now, the device has to be loaded again.", "Stop it?", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return false;
        ((IShellCallbacks)this).CancelOperations();
        // The project still has to hear of it.
        var until = DateTime.UtcNow.AddSeconds(5);
        while (_operating != null && DateTime.UtcNow < until) Dispatcher.Invoke(() => Thread.Sleep(10), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (_operating == null) return true;
        Word.Text = "Waiting for the operation to stop. Close the project once it has stopped.";
        return false;
    }
}
