using System.Globalization;
using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>What can be done with a device of the project.</summary>
public enum DeviceTask
{
    /// <summary>Its address, when it does not have it yet, and then its program.</summary>
    All,
    /// <summary>The whole program with its parameters and the group addresses.</summary>
    Program,
    /// <summary>What has changed since the last time.</summary>
    Partial,
    Parameters,
    Groups,
    /// <summary>Its address: the user presses the button of the device.</summary>
    Address,
    /// <summary>Its address: the device is found by the serial number that the project has.</summary>
    AddressBySerial,
    /// <summary>Its address: the device is found by the address that it has now.</summary>
    Overwrite,
    /// <summary>Takes the program out of it.</summary>
    Unload,
    /// <summary>Takes the address from it too.</summary>
    UnloadAll,
    /// <summary>Looks what it has otherwise than the project. Nothing is changed.</summary>
    Compare,
}

/// <summary>
/// Something that is done with a device of the project. It is made where the project may be read; the work itself may
/// be done elsewhere; and in the end what has become of the device is noted in the project, there again.
/// </summary>
public sealed class DeviceJob
{
    private readonly KnxProject _file;
    private readonly ushort? _from;
    private readonly DownloadPlan? _plan, _whole;
    private readonly (IReadOnlyList<LoadStep> Steps, LoaderOptions Options)? _unload;
    private readonly string? _modified;
    /// <summary>When all this was taken from the project.</summary>
    private readonly long _taken;
    private readonly byte[]? _serial;
    private readonly SecurityPlan _security;
    // The project may be changed by others while the device is loaded, so all that is needed of it is taken before.
    private readonly IReadOnlyDictionary<string, byte[]> _certificates;
    private readonly ushort? _mask;
    private readonly XElement _master;
    /// <summary>The key that a secured device has answered to.</summary>
    private byte[]? _key;
    private bool _hasGivenAddress, _hasLostAddress, _hasBegun, _isDone;
    /// <summary>It was sent an address. Whether it has taken it is not known when that breaks off.</summary>
    private bool _mayHaveAddress;
    private DownloadKind _loaded;
    private byte[]? _found;
    private readonly DownloadException? _noWhole;
    /// <summary>IP settings that the device has not taken.</summary>
    private IReadOnlyList<string> _refused = [];

    /// <param name="from">The address that the device has now, to overwrite it.</param>
    /// <exception cref="DownloadException">This cannot be done with the device, with the reason.</exception>
    public DeviceJob(KnxProject file, XElement device, DeviceTask task, ushort? from = null)
    {
        (_file, Device, Task, _from, _taken) = (file, device, task, from, file.Marks.Take());
        bool Is(string flag) => (string?)device.Attribute(flag) is "true" or "1";
        Address = Now ?? throw new DownloadException("The device has no individual address in the project.");
        _modified = (string?)device.Attribute("LastModified");
        var who = DeviceIdentity.Of(file, device);
        (_mask, _serial) = (who.Mask, who.Serial);
        _security = SecurityPlan.Of(file, device);
        _certificates = _security.IsSecure ? SecurityPlan.FdsksOf(file) : new Dictionary<string, byte[]>();
        _master = file.Master;
        HasProgram = Is("ApplicationProgramLoaded");
        if (task == DeviceTask.AddressBySerial && _serial == null) throw new DownloadException("The serial number of the device is missing in the project.");
        if (task is DeviceTask.Unload or DeviceTask.UnloadAll) _unload = DownloadPlan.Unload(file, device);
        if (task is DeviceTask.Address or DeviceTask.AddressBySerial or DeviceTask.Overwrite or DeviceTask.Unload or DeviceTask.UnloadAll) return;
        // The IP settings go with the parameters. When those bring other group objects, the mark of the groups is off too.
        var (parameters, groups) = (!Is("ParametersLoaded") || !Is("MediumConfigLoaded") && IpSettings.IsFor(file, device), !Is("CommunicationPartLoaded"));
        // Nobody knows what a device has that nobody has loaded at this address. So it is not up to date, and gets both parts.
        var isKnown = Is("IndividualAddressLoaded");
        HasNothingToDo = task == DeviceTask.Partial && HasProgram && !parameters && !groups && isKnown;
        var kind = task switch
        {
            DeviceTask.Parameters => DownloadKind.Parameters,
            DeviceTask.Groups => DownloadKind.Groups,
            DeviceTask.Partial when HasProgram => parameters == groups || !isKnown ? DownloadKind.ParametersAndGroups : parameters ? DownloadKind.Parameters : DownloadKind.Groups,
            _ => DownloadKind.Full,
        };
        _plan = DownloadPlan.Of(file, device, kind);
        // When it does not have the rest, or its memory has moved, a part is not enough.
        if (_plan.Kind == DownloadKind.Full) return;
        try { _whole = DownloadPlan.Of(file, _plan.Image, DownloadKind.Full, _plan.Filter); }
        // What is wrong with the rest matters only when the rest is needed.
        catch (DownloadException e) { _noWhole = e; }
    }

    /// <summary>What it is for whoever decides on it. A yes to all downloads is none to taking something out of a device.</summary>
    public static BusDeed DeedOf(DeviceTask task) => task switch
    {
        DeviceTask.Compare => BusDeed.Look,
        DeviceTask.Unload or DeviceTask.UnloadAll => BusDeed.Reset,
        _ => BusDeed.Load,
    };

    public XElement Device { get; }
    public DeviceTask Task { get; }
    /// <summary>The address that the device has in the project.</summary>
    public ushort Address { get; }
    /// <summary>The one that it has there by now.</summary>
    private ushort? Now
    {
        get
        {
            int? Of(string around) => (int?)Device.Ancestors(_file.Ns + around).FirstOrDefault()?.Attribute("Address");
            return Of("Area") is { } area && Of("Line") is { } line && (int?)Device.Attribute("Address") is { } number ? (ushort)(area << 12 | line << 8 | number) : null;
        }
    }
    /// <summary>Keys that the user has told, for a device that does not take that of the project.</summary>
    public IReadOnlyList<uint> Keys { get; init; } = [];
    private LoaderOptions WithKeys(LoaderOptions o) => o with { OtherKeys = Keys };
    /// <summary>What was found to be otherwise, by comparing.</summary>
    public IReadOnlyList<LoadDifference> Differences { get; private set; } = [];
    public DownloadPlan? Plan => _plan;
    private bool _isMissing, _isCompared;
    private string? _error;
    private IReadOnlyList<(int Object, IReadOnlyList<ushort> Addresses)>? _groups;

    /// <summary>Does it.</summary>
    /// <param name="progress">Is told what is done now; without a size it is something to wait for, or that the user has to do.</param>
    /// <returns>What has been done, in a few words.</returns>
    public async Task<string> Run(BusLink link, IProgress<LoadProgress>? progress = null, CancellationToken cancel = default)
    {
        if (HasNothingToDo) return "Nothing has changed since the last download";
        void Tell(string text) => progress?.Report(new(0, 0, text));
        var who = KnxAddress.Individual(Address);
        if (Task is DeviceTask.Address or DeviceTask.AddressBySerial or DeviceTask.Overwrite || Task == DeviceTask.All && !await IsThere(link, Tell, cancel))
        {
            switch (Task)
            {
                case DeviceTask.Overwrite: await Overwrite(link, _from ?? throw new BusException("The current individual address of the device is missing."), Address, Tell, cancel); break;
                case DeviceTask.AddressBySerial:
                    Tell($"Searching for serial number {DeviceIdentity.Text(_serial!)}");
                    if (!await GiveBySerial(link, Address, _serial!, cancel)) throw new BusException($"No device with serial number {DeviceIdentity.Text(_serial!)} responds.");
                    break;
                default: await GiveAddress(link, Tell, cancel); break;
            }
            _hasGivenAddress = true;
            Tell($"Individual address {who} assigned, restarting the device");
            await Settle(link, cancel);
            if (Task != DeviceTask.All) return $"Individual address {who} assigned";
        }
        if (Task == DeviceTask.Compare) return await Compare(link, progress, cancel);
        await using var device = await Reach(link, Address, cancel);
        await Authenticate(device, cancel);
        if (_unload is { } unload)
        {
            await CheckSerial(device, cancel);
            // Nothing starts it again, and that is what else would end its programming mode.
            var unloader = new Loader(device, WithKeys(unload.Options)) { BeforeLeaving = c => new DeviceReader(_master, device, unload.Options.Mask).SetProgramming(false, c) };
            try { await unloader.Run(unload.Steps, progress, cancel); } finally { _hasBegun = unloader.HasBegun; }
            if (Task == DeviceTask.Unload) { _isDone = true; return "Application unloaded"; }
            await TakeAddress(link, Tell, cancel);
            _hasLostAddress = _isDone = true;
            return "Application and individual address unloaded";
        }
        var plan = _plan!;
        await CheckSerial(device, cancel);
        var (isNew, hasKeys) = (false, false);
        if (_security.IsSecure)
        {
            // Its keys are written before all the rest, and the loader would look only after that.
            await Loader.CheckMask(device, plan.Options.Mask, cancel);
            isNew = await SecurityCommissioning.Enable(device, _security, progress, cancel);
            _key = _security.ToolKey;
        }
        for (; ; plan = _whole!)
        {
            var loader = new Loader(device, WithKeys(plan.Options));
            try
            {
                _loaded = plan.Kind;
                // The parameters alone change nothing of who talks to whom.
                if (_security.IsSecure && !hasKeys && (isNew || plan.Kind != DownloadKind.Parameters))
                {
                    _hasBegun = true;
                    await SecurityCommissioning.Load(device, _security.Tables(plan.Image, link.Security is { } ring ? ring.PeerSequence : null), progress, cancel);
                    hasKeys = true;
                }
                await loader.Run(plan.Steps, progress, cancel);
                _isDone = _hasBegun = true;
                _refused = loader.Refused;
                return (plan.Kind switch
                {
                    DownloadKind.Full when plan != _plan => "Loaded completely, a partial download was not possible",
                    DownloadKind.Full => "Loaded",
                    DownloadKind.Parameters => "Parameters loaded",
                    DownloadKind.Groups => "Group addresses loaded",
                    _ => "Parameters and group addresses loaded",
                }) + (_refused.Count > 0 ? $", not accepted by the device: {string.Join(", ", _refused)}" : "");
            }
            // Somebody may have pressed the button of another one, and a device does not say why it refuses something. A mark of the project tells nothing here: it may be of the device that was there before.
            catch (BusException e) when (e.IsLoadError && plan.Kind == DownloadKind.Full) { throw new BusException($"{e.Message} The device may be a different product than in the project."); }
            catch (MovedException) when (_whole != null && plan != _whole) { }
            catch (MovedException) when (_noWhole != null) { throw new DownloadException($"A complete download is required, but not possible. {_noWhole.Message}"); }
            finally { _hasBegun |= loader.HasBegun; }
        }
    }

    // ------------------------------------------------------------ comparing

    private async Task<string> Compare(BusLink link, IProgress<LoadProgress>? progress, CancellationToken cancel)
    {
        try
        {
            await using (var device = await Reach(link, Address, cancel))
            {
                await Authenticate(device, cancel);
                _found = await DeviceIdentity.SerialOf(device, cancel);
                Differences = await new Loader(device, WithKeys(_plan!.Options)).Compare(_plan.Parts, progress, cancel);
            }
            _isCompared = true;
            if (Differences.Any(d => d is { Error: null, Part.IsState: false } && !DownloadPlan.IsFilter(d.Part) && DownloadPlan.PartOf(d.Part) == DeviceParts.Groups))
                try
                {
                    progress?.Report(new(0, 0, "Read the group addresses"));
                    await using var again = await Reach(link, Address, cancel);
                    await Authenticate(again, cancel);
                    _groups = await new DeviceReader(_master, again, _plan.Options.Mask).Groups(cancel);
                }
                // Then the bytes have to do.
                catch (BusException e) when (!e.IsNoBus) { }
        }
        catch (BusException e) when (!e.IsNoBus && e is not NotSentException { IsBusy: false })
        {
            var there = await link.Ping(Address, cancel, _key);
            _isMissing = there == null;
            // One that only confirms the telegrams is there all the same, and nobody has to look for it.
            _error = there is { Mask: null } && e is SilentException ? "The device acknowledges telegrams but does not respond" : e.Message;
            throw;
        }
        var error = Differences.FirstOrDefault(d => d.Error != null)?.Error;
        var unloaded = Differences.Where(d => d.Part.IsState).Select(d => d.Part.Name).ToList();
        if (Differences.Count == 0) return "No differences";
        if (error != null) return error;
        if (unloaded.Count > 0) return $"Not loaded: {string.Join(", ", unloaded)}";
        var bytes = Differences.Sum(d => d.Places.Count());
        return $"{(bytes == 1 ? "1 byte differs" : $"{bytes} bytes differ")}: {string.Join(", ", Differences.Select(d => d.Part.Name).Distinct())}";
    }

    /// <summary>What has come out, in words. It is made where the project may be read.</summary>
    public DeviceComparison Comparison()
    {
        DeviceComparison Result(DeviceMatch match, string? why, IReadOnlyList<DeviceFinding> found, DeviceParts known, DeviceParts loaded) => new(_file, Device, _modified, _taken, _plan?.Filter, match, why, found, known, loaded);
        // Nobody can say more of one that is not there than that it does not have its address.
        if (_isMissing) return Result(DeviceMatch.Missing, _error, [], DeviceParts.Address | DeviceParts.Settings, DeviceParts.None);
        if (!_isCompared) return Result(DeviceMatch.Failed, _error ?? "Not compared", [], DeviceParts.None, DeviceParts.None);
        var found = new DeviceDifferences(_file, _plan!, Differences, _groups).Findings().ToList();
        if (_serial != null && _found != null && !_found.AsSpan().SequenceEqual(_serial)) found.Insert(0, new(DeviceParts.Address, "Serial number", DeviceIdentity.Text(_serial), DeviceIdentity.Text(_found)));
        var wrong = found.Aggregate(DeviceParts.None, (all, f) => all | f.Part);
        // With another program the rest means nothing, and without IP settings of the project there is nothing to be wrong.
        if (wrong.HasFlag(DeviceParts.Program)) wrong |= DeviceParts.Parameters | DeviceParts.Settings;
        const DeviceParts all = DeviceParts.Address | DeviceParts.Program | DeviceParts.Parameters | DeviceParts.Groups | DeviceParts.Settings;
        // The keys and the senders of a secured device are not compared. So without a difference nobody knows whether it has all of its groups.
        var known = _security.IsSecure && !wrong.HasFlag(DeviceParts.Groups) ? all & ~DeviceParts.Groups : all;
        var isDoubtful = found.All(f => f.Part == DeviceParts.Parameters) && !IsComparable && Differences.All(d => d.Error == null);
        return Result(found.Count == 0 ? DeviceMatch.Same : isDoubtful ? DeviceMatch.Doubtful : DeviceMatch.Different, null, found, known, known & ~wrong);
    }

    /// <summary>Whether the manufacturer says that the memory of the device stays as it was loaded.</summary>
    public bool IsComparable => (string?)_plan?.Image.Static.Elements().FirstOrDefault(e => e.Name.LocalName == "Options")?.Attribute("Comparable") is "true" or "1";

    // ------------------------------------------------------------ the button, or the serial number

    private readonly Lock _wish = new();
    private bool _wantsSerial;
    private CancellationTokenSource? _wait;

    /// <summary>Whether the device can be found by its serial number, so that nobody has to go to it.</summary>
    public bool KnowsSerial => _serial != null;
    internal bool IsSecure => _security.IsSecure;
    /// <summary>As far as the project knows, the device has the program of the project already.</summary>
    internal bool HasProgram { get; }
    /// <summary>What has changed is to be loaded, and as far as the project knows nothing has.</summary>
    public bool HasNothingToDo { get; }

    /// <summary>Told from any thread when somebody has to press the button of the device, and when that is over.</summary>
    public event Action<bool>? WaitsForButton;

    /// <summary>Does not wait for the button, but looks for the device by its serial number. When none answers it is the button again.</summary>
    public void UseSerial()
    {
        if (_serial == null) return;
        lock (_wish) { _wantsSerial = true; _wait?.Cancel(); }
    }

    private async Task GiveAddress(BusLink link, Action<string> tell, CancellationToken cancel)
    {
        for (var before = ""; ;)
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            bool bySerial;
            lock (_wish) { (bySerial, _wantsSerial) = (_wantsSerial, false); if (!bySerial) _wait = wait; }
            if (bySerial)
            {
                tell($"Searching for serial number {DeviceIdentity.Text(_serial!)}");
                if (await GiveBySerial(link, Address, _serial!, cancel)) return;
                before = $"No device with serial number {DeviceIdentity.Text(_serial!)} responds. ";
                continue;
            }
            WaitsForButton?.Invoke(true);
            try
            {
                var was = await link.Pressed(Address, t => tell(before + t), wait.Token);
                _mayHaveAddress = true;
                if (!_security.IsSecure) { await link.GivePressed(Address, was, wait.Token); return; }
                // One that is secured already takes no address without its key, and that needs its serial number.
                if (await SerialOfPressed(link, wait.Token) is not { } serial) throw new BusException($"{KnxAddress.Individual(was.Address)} does not match the device in the project: it reports no serial number, which KNX Data Secure requires.");
                _found = serial;
                if (await GiveBySerial(link, Address, serial, wait.Token)) return;
                throw new BusException($"No device with serial number {DeviceIdentity.Text(serial)} responds.");
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
            finally { lock (_wish) _wait = null; WaitsForButton?.Invoke(false); }
        }
    }

    /// <summary>Gives an address to the device with a serial number; when it is to be secured, with one of its keys.</summary>
    /// <returns>False when there is no such device.</returns>
    private async Task<bool> GiveBySerial(BusLink link, ushort address, byte[] serial, CancellationToken cancel)
    {
        var before = _mayHaveAddress;
        _mayHaveAddress = true;
        var (isThere, key) = _security.IsSecure ? await link.GiveAddress(address, serial, KeysOf(serial), cancel) : (await link.GiveAddress(address, serial, cancel), null);
        // When there was nobody, nobody has got it.
        if (isThere) _found = serial; else _mayHaveAddress = before;
        _key = key ?? _key;
        return isThere;
    }

    /// <summary>The keys that a device may have. It may be another than the one the project knows: then its certificate is another too.</summary>
    private IReadOnlyList<byte[]> KeysOf(byte[]? serial) => serial == null ? _security.Keys : (_security with { Fdsk = _certificates.GetValueOrDefault(Convert.ToBase64String(serial)) }).Keys;

    /// <summary>The serial number of the one device whose programming button is pressed.</summary>
    private static async Task<byte[]?> SerialOfPressed(BusLink link, CancellationToken cancel) =>
        await link.NetworkParameter(true, 6, TimeSpan.FromSeconds(3), 0, 11, [1], cancel) is [(_, { Length: >= 6 } data)] ? data[^6..] : null;

    /// <summary>The device at an address. One that is to be secured is asked for its key next. For another one there may be a key in a keyring.</summary>
    private async Task<BusDevice> Reach(BusLink link, ushort address, CancellationToken cancel) => _security.IsSecure ? new(link, address) : await link.Reach(address, cancel);

    /// <summary>Finds out which key a device has, if it is to be secured.</summary>
    private async Task Authenticate(BusDevice device, CancellationToken cancel)
    {
        if (!_security.IsSecure) return;
        await SecurityCommissioning.Authenticate(device, _key is { } known ? [known] : KeysOf(_found ?? _serial), cancel);
        _key = device.ToolKey;
    }

    /// <summary>Whether the very device of the project has its address already.</summary>
    private async Task<bool> IsThere(BusLink link, Action<string> tell, CancellationToken cancel)
    {
        if (_serial == null) return false;
        tell($"Searching for serial number {DeviceIdentity.Text(_serial)}");
        if (await link.BySerialNumber(_serial, cancel) is not { } at) return false;
        if (at == Address) return true;
        try { if (!await GiveBySerial(link, Address, _serial, cancel)) return false; }
        // It does not know this way, and somebody has to go to it.
        catch (BusException e) when (!e.IsNoBus) { if (await link.BySerialNumber(_serial, cancel) == at && await link.Ping(Address, cancel) == null) return false; throw; }
        _hasGivenAddress = true;
        await Settle(link, cancel);
        return true;
    }

    /// <summary>Starts a device again that has got its address just now, which ends its programming mode, and asks who it is.</summary>
    private async Task Settle(BusLink link, CancellationToken cancel)
    {
        await using (var d = new BusDevice(link, Address))
        {
            await Authenticate(d, cancel);
            _found = await DeviceIdentity.SerialOf(d, cancel);
            await d.Restart(cancel);
        }
        // The link waits as long as most devices need to start. Some need longer.
        for (var i = 0; i < 10; i++)
        {
            if (await link.Ping(Address, cancel, _key) != null) return;
            await System.Threading.Tasks.Task.Delay(1000, cancel);
        }
        throw new BusException($"{KnxAddress.Individual(Address)} does not respond after the restart.");
    }

    /// <summary>Another device than the one of the project must not be loaded: it may be another installation that the bus belongs to.</summary>
    private async Task CheckSerial(BusDevice device, CancellationToken cancel)
    {
        _found ??= await DeviceIdentity.SerialOf(device, cancel);
        if (_serial != null && _found != null && !_hasGivenAddress && !_found.AsSpan().SequenceEqual(_serial))
            throw new BusException($"The serial number of {KnxAddress.Individual(Address)} does not match the project ({DeviceIdentity.Text(_found)} instead of {DeviceIdentity.Text(_serial)}). If the device was replaced, download its individual address first.");
    }

    /// <summary>Takes the address from the device: by its serial number, or in programming mode when it does not know that way.</summary>
    private async Task TakeAddress(BusLink link, Action<string> tell, CancellationToken cancel)
    {
        if (_found is { } serial)
        {
            tell($"Changing the individual address from {KnxAddress.Individual(Address)} to {KnxAddress.Individual(BusNetwork.NoAddress)}");
            // Some write down only now what they were told, and hear nothing in that time. ETS waits as long.
            await System.Threading.Tasks.Task.Delay(500, cancel);
            try { if (await GiveBySerial(link, BusNetwork.NoAddress, serial, cancel)) return; }
            // A secured one takes it in no other way.
            catch (BusException e) when (!e.IsNoBus && !_security.IsSecure) { }
        }
        await Overwrite(link, Address, BusNetwork.NoAddress, tell, cancel);
    }

    private async Task Overwrite(BusLink link, ushort from, ushort to, Action<string> tell, CancellationToken cancel)
    {
        if (from == to) return;
        tell($"Changing the individual address from {KnxAddress.Individual(from)} to {KnxAddress.Individual(to)}");
        // Both take some seconds, and before both are known nothing is changed.
        var (pressed, isTaken) = (link.Programming(cancel), link.IsTaken(to, cancel));
        await System.Threading.Tasks.Task.WhenAll(pressed, isTaken);
        if (await pressed is { Count: > 0 } others && !others.SequenceEqual([from])) throw new BusException($"Already in programming mode: {string.Join(", ", others.Select(KnxAddress.Individual))}. Turn programming mode off there first.");
        if (await isTaken) throw BusNetwork.Taken(to);
        byte[]? serial = null;
        await using (var d = await Reach(link, from, cancel))
        {
            await Authenticate(d, cancel);
            if (_security.IsSecure) serial = await DeviceIdentity.SerialOf(d, cancel) ?? throw new BusException($"{KnxAddress.Individual(from)} reports no serial number.");
            var mask = await d.Descriptor(cancel);
            if (to != BusNetwork.NoAddress && _mask is { } wanted && wanted != mask) throw new BusException($"{KnxAddress.Individual(from)} does not match the device type in the project (mask version: {mask:X4} instead of {wanted:X4}).");
            if (serial == null && !await new DeviceReader(_master, d, mask).SetProgramming(true, cancel)) throw new BusException($"Programming mode of {KnxAddress.Individual(from)} cannot be turned on remotely. Press its programming button.");
        }
        if (serial != null)
        {
            if (!await GiveBySerial(link, to, serial, cancel)) throw new BusException($"No device with serial number {DeviceIdentity.Text(serial)} responds.");
        }
        else try
        {
            // New devices all have the same address. Each of them has heard that it is to be in programming mode, and all of them would take this one.
            if (from == BusNetwork.NoAddress && await link.Programming(cancel) is { Count: > 1 } all) throw new BusException($"{all.Count} devices have the individual address {KnxAddress.Individual(from)}, only one is allowed. Use the programming button instead.");
            _mayHaveAddress = true;
            // Some answer that they are in programming mode, and take an address only a moment later.
            await System.Threading.Tasks.Task.Delay(250, cancel);
            await link.GivePressed(to, new(from, IsTaken: false), cancel);
        }
        catch (Exception e) when (e is OperationCanceledException or BusException { IsNoBus: false })
        {
            // It is not left in programming mode, for nobody has pressed its button. It can have its new address by now.
            foreach (var at in new[] { from, to }.Where(a => a != link.Address))
            {
                await using var d = new BusDevice(link, at, patience: Patience.Short);
                try { await d.Restart(CancellationToken.None); } catch (BusException) { }
            }
            throw;
        }
        if (to != BusNetwork.NoAddress) return;
        await using var gone = new BusDevice(link, to);
        await Authenticate(gone, cancel);
        await gone.Restart(cancel);
    }

    /// <summary>Notes in the project what has become of the device, also when it was not finished. That is no edit that can be taken back.</summary>
    public void Note() => _file.History.Quietly(() =>
    {
        if (_mayHaveAddress || _hasGivenAddress || _hasLostAddress || _hasBegun)
            _file.Marks.Note(Device, KnxAddress.Individual(Address), _from is { } from ? KnxAddress.Individual(from) : null, _found == null ? null : Convert.ToBase64String(_found));
        // Somebody has taken it out of the project. When it comes back, nothing counts as loaded.
        if (Device.Document == null) return;
        void Set(string flag, bool isLoaded) => Device.SetAttributeValue(flag, isLoaded && !_file.Marks.IsOther(Device, flag, _taken) ? "true" : null);
        // Somebody may have given it another address or another program in the meantime, or may have taken such a change back.
        var (hasAddress, hasProgram) = (Now == Address, _plan == null || _file.ProgramOf(Device)?.Xml == _plan.Image.Program.Xml);
        if (_hasGivenAddress)
        {
            // Another one is there now, and what the project has noted was loaded into the one before.
            if (_serial != null && !_serial.AsSpan().SequenceEqual(_found)) TakeMarks(Device);
            Set("IndividualAddressLoaded", hasAddress);
            if (_found != null) Device.SetAttributeValue("SerialNumber", Convert.ToBase64String(_found));
        }
        if (_hasLostAddress)
        {
            Set("IndividualAddressLoaded", false);
            // It is free for any place now, also in another house. Nobody should fetch it from there by its number.
            Device.SetAttributeValue("SerialNumber", null);
        }
        if (_hasBegun)
        {
            // It is not what it was. What ETS has kept of it would only lead it astray.
            var (hasParameters, hasGroups) = (_loaded != DownloadKind.Groups, _loaded != DownloadKind.Parameters);
            foreach (var old in new[] { "LoadedImage", "CheckSums" }) Device.SetAttributeValue(old, null);
            // Somebody may have changed it in the meantime.
            var isSame = _isDone && _unload == null && hasProgram && (string?)Device.Attribute("LastModified") == _modified;
            // Or something on the lines around a coupler.
            if (_plan?.Filter is { } filter && !FilterTable.Of(_file, Device).Bits.AsSpan().SequenceEqual(filter.Bits)) isSame = false;
            if (_unload != null || _loaded == DownloadKind.Full) foreach (var all in new[] { "ApplicationProgramLoaded", "MediumConfigLoaded" }) Set(all, _isDone && _unload == null && hasProgram);
            if (_unload != null || hasParameters) Set("ParametersLoaded", isSame);
            if (_unload == null && hasParameters && (_whole ?? _plan)?.Ip != null) Set("MediumConfigLoaded", isSame && _refused.Count == 0);
            // Others may have come to the group addresses of a secured one.
            if (_unload != null || hasGroups) Set("CommunicationPartLoaded", isSame && (!_security.IsSecure || _security.IsLike(SecurityPlan.Of(_file, Device))));
            if (_isDone && _unload == null)
            {
                Set("IndividualAddressLoaded", hasAddress);
                if (_found != null && _serial == null) Device.SetAttributeValue("SerialNumber", Convert.ToBase64String(_found));
            }
        }
        if (_hasGivenAddress || _hasBegun && _isDone) Device.SetAttributeValue("LastDownload", KnxProject.Now);
    });

    /// <summary>
    /// Notes in the project that a device was put back to what it was when it was made. Its address is gone then. What else
    /// went is up to the device, so nothing counts as loaded any more. That is no edit that can be taken back.
    /// </summary>
    public static void NoteReset(KnxProject file, XElement device) => file.History.Quietly(() =>
    {
        file.Marks.Note(device);
        TakeMarks(device);
    });

    /// <summary>Nothing counts as loaded any more.</summary>
    private static void TakeMarks(XElement device)
    {
        foreach (var name in new[] { "IndividualAddressLoaded", "ApplicationProgramLoaded", "MediumConfigLoaded", "ParametersLoaded", "CommunicationPartLoaded", "LoadedImage", "CheckSums" })
            device.SetAttributeValue(name, null);
    }
}
