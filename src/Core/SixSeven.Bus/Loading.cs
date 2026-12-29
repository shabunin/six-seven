using System.Buffers.Binary;

namespace SixSeven.Bus;

/// <summary>What a load state machine of a device is told.</summary>
public enum LoadEvent : byte { Load = 1, Completed = 2, Additional = 3, Unload = 4 }

/// <summary>One step of loading a device. What has to be written is known already.</summary>
public abstract record LoadStep
{
    /// <summary>The step is about something that many devices do not have; then it goes on without it.</summary>
    public bool IsOptional { get; init; }
    /// <summary>What the manufacturer wants the user to hear when it fails.</summary>
    public string? Message { get; init; }
    /// <summary>The same, when the device does not have what the step is about.</summary>
    public string? Missing { get; init; }
    /// <summary>The kind of the object, where the program does not tell its place. The place is looked up in the device then.</summary>
    public ushort? Kind { get; init; }
    /// <summary>Which one of the objects of this kind, counted from 1.</summary>
    public int Occurrence { get; init; } = 1;
    private protected string Of(byte index) => Kind is { } k ? $"object type {k}" : $"object {index}";
    public virtual int Size => 8;
    public abstract string Text { get; }
}

public sealed record ConnectStep : LoadStep { public override string Text => "Connect"; }
public sealed record DisconnectStep : LoadStep { public override string Text => "Disconnect"; }
public sealed record RestartStep : LoadStep { public override string Text => "Restart"; }
public sealed record DelayStep(TimeSpan Time) : LoadStep { public override string Text => "Wait"; }
/// <summary>Something that the manufacturer wants the user to read now.</summary>
public sealed record NoteStep(string Note) : LoadStep { public override string Text => Note; }
/// <summary>Has the device do something.</summary>
public sealed record FunctionStep(byte Object, byte Property, byte[] Data) : LoadStep { public override string Text => $"Call function {Property} of {Of(Object)}"; }

/// <summary>Something for a load state machine.</summary>
/// <param name="Data">What follows the event, for one that says more: its type and its fields.</param>
public sealed record MachineStep(byte Machine, LoadEvent Event, byte[] Data) : LoadStep
{
    /// <summary>What the machine is there for.</summary>
    public string Name { get; init; } = LoadPart.NameOf(Machine);
    public override string Text => $"{Event switch { LoadEvent.Load => "Start loading", LoadEvent.Completed => "Finish loading", LoadEvent.Unload => "Unload", _ => "Allocate memory for" }} {Name}";
}

/// <summary>Writes memory, within the room of an object or at an address of the device.</summary>
/// <param name="Object">The object whose room it is; null for an address.</param>
public sealed record MemoryStep(byte? Object, uint Address, byte[] Data, bool IsChecked, string Name) : LoadStep
{
    /// <summary>It belongs to the program itself, and is left out when the device has this version of it.</summary>
    public bool IsProgram { get; init; }
    /// <summary>What the device has put everywhere in this place itself, so that it needs no writing. Null when it has not.</summary>
    public byte? Fill { get; init; }
    public override int Size => Data.Length;
    public override string Text => $"Write {Name}";
}

/// <summary>Has a coupler forget all group addresses that it lets through.</summary>
public sealed record ClearFilterStep : LoadStep
{
    /// <summary>It was done before, but the table has got its room only since then: now the coupler is asked whether it is empty.</summary>
    public bool IsAgain { get; init; }
    public override string Text => "Clear the filter table";
}
/// <summary>Puts the device back to what it was when it was made, or a part of that.</summary>
public sealed record ResetStep(byte What, byte Channel) : LoadStep { public override string Text => "Reset"; }

/// <summary>Writes a coupler filter table or router slave memory.</summary>
public sealed record RouterMemoryStep(bool IsFilter, ushort Address, byte[] Data, bool IsChecked, string Name) : LoadStep
{
    public override int Size => Data.Length;
    public override string Text => $"Write {Name}";
}

public sealed record PropertyStep(byte Object, byte Property, int Start, byte[] Data, bool IsChecked) : LoadStep
{
    /// <summary>How many elements the data are.</summary>
    public int Count { get; init; } = 1;
    public override string Text => $"Write property {Property} of {Of(Object)}";
}
/// <summary>Reads a property, to compare with it later.</summary>
public sealed record KeepStep(byte Object, byte Property, int Start, int Count) : LoadStep { public override string Text => $"Read property {Property} of object {Object}"; }
/// <summary>Compares a property with what it has to be.</summary>
/// <param name="Data">Null for what it was before.</param>
public sealed record ComparePropertyStep(byte Object, byte Property, int Start, byte[]? Data, byte[]? Mask = null) : LoadStep
{
    public int Count { get; init; } = 1;
    /// <summary>It has to be something else than that.</summary>
    public bool IsInverted { get; init; }
    /// <summary>How long it may take until it is so, and how often to look.</summary>
    public TimeSpan Patience { get; init; }
    public TimeSpan Pause { get; init; }
    public override string Text => Data == null ? "Check the stored value" : "Check the device type";
}
public sealed record CompareMemoryStep(uint Address, byte[] Data, byte[]? Mask = null) : LoadStep { public override string Text => "Check the device type"; }

/// <summary>A piece of what a device should have, to compare it.</summary>
/// <param name="Object">The object whose room or property it is; null for an address.</param>
/// <param name="Property">0 for memory.</param>
public sealed record LoadPart(string Name, byte? Object, byte Property, uint Address, byte[] Data)
{
    /// <summary>True when this part lives in the coupler's filter table (LCFilterMemory).</summary>
    public bool IsRouterFilter { get; init; }
    /// <summary>The kind of the object, where its place has to be looked up in the device.</summary>
    public ushort? Kind { get; init; }
    public int Occurrence { get; init; } = 1;
    /// <summary>How many elements of a property it is.</summary>
    public int Count { get; init; } = 1;
    /// <summary>What the load state machine of the object says. When it does not say that the object is loaded, the rest of it means nothing.</summary>
    public bool IsState { get; init; }
    /// <summary>For the IP settings, which are read in their own way.</summary>
    public IpSetting? Setting { get; init; }
    /// <summary>The machines have these places in every system; a fifth one is for a second program.</summary>
    public static string NameOf(byte machine) => machine switch { 0 => "the device itself", 1 => "the group addresses", 2 => "the links", 3 => "the group objects", 4 => "the program", _ => $"part {machine}" };
}

/// <summary>A piece that is something else in the device.</summary>
/// <param name="Got">What the device has, as far as it gives it.</param>
public sealed record LoadDifference(LoadPart Part, byte[] Got, string? Error)
{
    /// <summary>The places that differ.</summary>
    public IEnumerable<int> Places => Enumerable.Range(0, Part.Data.Length).Where(i => i >= Got.Length || Got[i] != Part.Data[i]);
}

/// <summary>What a device and its program need for loading.</summary>
public sealed record LoaderOptions(ushort Mask)
{
    /// <summary>The key of the project, null for one without.</summary>
    public uint? Key { get; init; }
    /// <summary>More keys to try with a device that does not take that of the project.</summary>
    public IReadOnlyList<uint> OtherKeys { get; init; } = [];
    /// <summary>The last level of access that the system of the device has. Everybody gets it, and nobody can load a device with it.</summary>
    public int LastLevel { get; init; } = 15;
    /// <summary>The load state machines are controlled in the memory, as in BIM M112.</summary>
    public bool IsMemoryMapped { get; init; }
    public bool HasExtendedMemory { get; init; }
    /// <summary>Only a part is loaded, so the device has to have the rest already.</summary>
    public bool IsPartial { get; init; }
    /// <summary>The device can tell what it has written without being asked.</summary>
    public bool CanVerify { get; init; }
    /// <summary>Manufacturer, number and version of the program.</summary>
    public byte[] Version { get; init; } = [];
    /// <summary>For a coupler: which of its router objects has the filter table, counted from 1. Its load state tells whether the coupler is loaded.</summary>
    public int? FilterObject { get; init; }
}

/// <param name="Done">How much of <paramref name="All"/> is done.</param>
public sealed record LoadProgress(long Done, long All, string Text) { public int Percent => All == 0 ? 0 : (int)(Done * 100 / All); }

/// <summary>The device is closed with a key, and none that is known opens it.</summary>
public sealed class ClosedException(string message) : BusException(message);

/// <summary>The memory of the device is not where it was: its parameters cannot be loaded alone.</summary>
public sealed class MovedException(string message) : BusException(message);

/// <summary>Loads a device, step by step, or compares it with what it should have.</summary>
public sealed partial class Loader(BusDevice device, LoaderOptions options)
{
    private const byte StateControl = 5, TableReference = 7, ProgramVersion = 13, RouteTableControl = 56;
    private const ushort Router = 6;
    /// <summary>How long a load state machine may take. The specification gives the same.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    // The load control of BIM M112 in its memory, and where it tells the states.
    private const uint Control = 0x0104, States = 0xB6EA;
    private readonly Dictionary<(byte, byte), byte[]?> _kept = [];
    private readonly Dictionary<(ushort, int), byte> _places = [];
    /// <summary>Where the rooms of the objects are, as long as nothing is told to a load state machine.</summary>
    private readonly Dictionary<byte, uint> _rooms = [];
    private bool _isConnected, _isLeft, _isStarting;
    private bool? _hasProgram;
    private bool _needsProgram;
    /// <summary>True since something in the device was changed: from then on it is not what it was, and not yet what it should be.</summary>
    public bool HasBegun { get; private set; }
    /// <summary>What else is done with the device before the program hangs up. It goes on without it when that fails.</summary>
    public Func<CancellationToken, Task>? BeforeLeaving { get; init; }

    private string Who => KnxAddress.Individual(device.Address);

    /// <summary>Does all the steps.</summary>
    /// <exception cref="BusException">A step has failed. The device is what the steps before have made of it.</exception>
    public async Task Run(IReadOnlyList<LoadStep> steps, IProgress<LoadProgress>? progress = null, CancellationToken cancel = default)
    {
        _needsProgram = steps.Any(s => s is MemoryStep { IsProgram: true });
        long done = 0;
        foreach (var step in steps)
        {
            // What the device has already takes no time.
            long Size(LoadStep s) => s is MemoryStep { IsProgram: true } && _hasProgram == true ? 0 : s.Size;
            var all = steps.Sum(Size);
            cancel.ThrowIfCancellationRequested();
            progress?.Report(new(done, all, step.Text));
            var (before, size) = (done, Size(step));
            try { await Do(step, new Part(p => progress?.Report(new(before + size * p / 100, all, step.Text))), cancel); }
            // It does not have it, and need not.
            catch (RefusedException) when (step.IsOptional) { }
            catch (RefusedException e) when (step.Missing != null) { throw new BusException($"{step.Missing} ({e.Message})"); }
            catch (BusException e) when (step.Message != null && !e.IsNoBus && e is not MovedException) { throw new BusException($"{step.Message} ({e.Message})"); }
            done += Size(step);
        }
        progress?.Report(new(1, 1, "Done"));
    }

    private sealed class Part(Action<int> tell) : IProgress<int> { public void Report(int value) => tell(value); }

    private async Task Do(LoadStep step, IProgress<int> progress, CancellationToken cancel)
    {
        if (step is ConnectStep)
        {
            await Connect(cancel);
            // Asked now, before it is unloaded.
            if (_needsProgram || options.IsPartial) _hasProgram ??= await HasProgram(cancel);
            if (options.IsPartial && _hasProgram != true) throw new MovedException($"{Who} is not loaded with this application program. A complete download is required.");
            await Verify(cancel);
            return;
        }
        if (step is DelayStep wait) { await Task.Delay(wait.Time, cancel); return; }
        if (step is NoteStep) return;
        // The program may hang up and go on later, or reset the device and go on.
        if (_isLeft && step is not DisconnectStep and not RestartStep) await Return(cancel);
        // Some have steps behind the restart that were for other devices.
        if (!_isConnected) return;
        if (step.Kind is { } kind) step = At(step, await Place(kind, step.Occurrence, cancel));
        switch (step)
        {
            case DisconnectStep when _needsRestart: await Do(new RestartStep(), progress, cancel); break;
            case DisconnectStep:
                if (BeforeLeaving is { } last) try { await last(cancel); } catch (BusException e) when (!e.IsNoBus) { }
                try { await device.Verify(false, cancel); } catch (BusException e) when (!e.IsNoBus) { }
                await device.Close();
                (_isConnected, _isLeft) = (false, true);
                break;
            case IpStep s: await Write(s, cancel); break;
            case RestartStep:
                _needsRestart = false;
                // It may be gone before it can say so.
                try { await device.Restart(cancel); } catch (BusException e) when (!e.IsNoBus) { }
                await device.Close();
                _isConnected = false;
                break;
            case MachineStep s:
                HasBegun = true;
                _rooms.Clear();
                await Tell(s, cancel);
                break;
            case MemoryStep { IsProgram: true } when _hasProgram == true: break;
            case MemoryStep s:
                HasBegun = true;
                var start = (s.Object is { } o ? await Room(o, cancel) : 0) + s.Address;
                if (s.Fill is { } fill) await device.WriteFilled(start, s.Data, fill, s.IsChecked, progress, cancel);
                else await device.WriteMemory(start, s.Data, s.IsChecked, progress, cancel);
                break;
            case ClearFilterStep s:
                HasBegun = true;
                // The first byte is reserved, and 1 is to clear it.
                var router = await Place(Router, options.FilterObject ?? 1, cancel);
                if (s.IsAgain && (await device.FunctionState(router, RouteTableControl, [0, 1], cancel)).Code == 0) break;
                var cleared = (await device.Function(router, RouteTableControl, [0, 1], cancel)).Code;
                if (cleared != 0) throw new BusException($"{Who} did not clear its filter table{(cleared is { } code ? $" (error {code:X2})" : "")}.");
                break;
            case ResetStep s:
                HasBegun = true;
                _rooms.Clear();
                await device.Reset(s.What, s.Channel, cancel);
                // It starts again for that, so the steps behind it need another connection.
                (_isConnected, _isLeft, _isStarting) = (false, true, true);
                break;
            case RouterMemoryStep s: HasBegun = true; await device.WriteRouterMemory(s.IsFilter, s.Address, s.Data, s.IsChecked, progress, cancel); break;
            case PropertyStep s:
                HasBegun = true;
                try
                {
                    var got = await device.WriteProperty(s.Object, s.Property, s.Start, s.Count, s.Data, cancel);
                    if (s.IsChecked && !got.AsSpan().SequenceEqual(s.Data)) throw new BusException($"Verification failed: property {s.Property} of object {s.Object} of {Who} is {Convert.ToHexString(got)} instead of {Convert.ToHexString(s.Data)}.");
                }
                // Some answer so when they have taken it, and the manufacturer does not want to know.
                catch (RefusedException) when (!s.IsChecked && s.Missing == null) { }
                break;
            case KeepStep s:
                try { _kept[(s.Object, s.Property)] = await device.Property(s.Object, s.Property, s.Start, s.Count, null, cancel); }
                // What cannot be read is not compared either.
                catch (RefusedException) { _kept[(s.Object, s.Property)] = null; }
                break;
            case ComparePropertyStep { Data: null } s:
                if (_kept.GetValueOrDefault((s.Object, s.Property)) is { } was && !(await device.Property(s.Object, s.Property, s.Start, 1, null, cancel)).AsSpan().SequenceEqual(was))
                    throw new MovedException($"The memory allocation of {Who} has changed. A complete download is required.");
                break;
            case ComparePropertyStep s: await Compare(s, cancel); break;
            case FunctionStep s:
                HasBegun = true;
                // What the code means only the manufacturer knows; a device without the function gives none.
                if ((await device.Function(s.Object, s.Property, s.Data, cancel)).Code == null) throw new RefusedException($"{Who} has no function {s.Property} in object {s.Object}.");
                break;
            case CompareMemoryStep s: Compare(await device.Memory(s.Address, s.Data.Length, null, cancel), s.Data, s.Mask, $"memory at {s.Address:X4}"); break;
            default: throw new BusException($"{step.Text}: not supported yet.");
        }
    }

    private static bool IsSame(byte[] got, byte[] wanted, byte[]? mask)
    {
        var isSame = got.Length >= wanted.Length || mask != null;
        for (var i = 0; isSame && i < wanted.Length && i < got.Length; i++) isSame = ((got[i] ^ wanted[i]) & (i < mask?.Length ? mask[i] : 0xFF)) == 0;
        return isSame;
    }

    private void Compare(byte[] got, byte[] wanted, byte[]? mask, string where)
    {
        if (!IsSame(got, wanted, mask)) throw new BusException($"{Who} does not match the device type in the project ({where}: {Convert.ToHexString(got)} instead of {Convert.ToHexString(wanted)}).");
    }

    private async Task Compare(ComparePropertyStep s, CancellationToken cancel)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var got = await device.Property(s.Object, s.Property, s.Start, s.Count, null, cancel);
            if (IsSame(got, s.Data!, s.Mask) != s.IsInverted) return;
            if (watch.Elapsed >= s.Patience)
            {
                if (s.Patience > TimeSpan.Zero || s.IsInverted) throw new BusException($"Property {s.Property} of object {s.Object} of {Who} is still {Convert.ToHexString(got)}.");
                Compare(got, s.Data!, s.Mask, $"property {s.Property} of object {s.Object}");
            }
            await Task.Delay(s.Pause, cancel);
        }
    }

    /// <summary>Where an object of a kind is.</summary>
    private async Task<byte> Place(ushort kind, int occurrence, CancellationToken cancel)
    {
        if (!_places.TryGetValue((kind, occurrence), out var at))
            _places[(kind, occurrence)] = at = await device.Locate(kind, occurrence, cancel) ?? throw new RefusedException($"{Who} has no object of type {kind}.");
        return at;
    }

    private static LoadStep At(LoadStep step, byte index) => step switch
    {
        PropertyStep s => s with { Object = index },
        ComparePropertyStep s => s with { Object = index },
        KeepStep s => s with { Object = index },
        FunctionStep s => s with { Object = index },
        MachineStep s => s with { Machine = index },
        MemoryStep s => s with { Object = index },
        _ => step,
    };

    /// <summary>Connects once more. A device that was reset may need longer than it has told.</summary>
    private async Task Return(CancellationToken cancel)
    {
        for (var watch = System.Diagnostics.Stopwatch.StartNew(); ; await Task.Delay(1000, cancel))
            try { await Connect(cancel); break; }
            catch (SilentException) when (_isStarting && watch.Elapsed < Patience) { }
        _isStarting = false;
        await Verify(cancel);
    }

    /// <summary>Lets the device tell what it has whenever something is written, where it can.</summary>
    private async Task Verify(CancellationToken cancel)
    {
        if (options.CanVerify && !options.HasExtendedMemory) try { await device.Verify(true, cancel); } catch (RefusedException) { }
    }

    /// <summary>Why the device takes nothing from us, when it is closed with a key.</summary>
    private string? _closed;

    /// <summary>Looks whether the device is of the kind that the program in the project is for.</summary>
    /// <exception cref="BusException">It is of another kind, and nothing may be written there.</exception>
    public static async Task CheckMask(BusDevice device, ushort mask, CancellationToken cancel = default)
    {
        if (await device.Descriptor(cancel) is var has && has != mask) throw new BusException($"{KnxAddress.Individual(device.Address)} does not match the device type in the project (mask version: {has:X4} instead of {mask:X4}).");
    }

    /// <param name="isToWrite">Without the key a device can still be read, or it says what it does not tell.</param>
    private async Task Connect(CancellationToken cancel, bool isToWrite = true)
    {
        await device.Open(cancel);
        (_isConnected, _isLeft) = (true, false);
        await CheckMask(device, options.Mask, cancel);
        foreach (var key in options.OtherKeys.Prepend(options.Key ?? uint.MaxValue))
        {
            int? level = null;
            // Those that know no keys do not answer, or say so.
            try { level = await device.Authorize(key, cancel); } catch (BusException e) when (!e.IsNoBus) { }
            _closed = !(level > 3) && level != options.LastLevel ? null : options.Key == null ? $"{Who} is protected with a BCU key that is not in the project." : $"{Who} refused the BCU key of the project.";
            if (_closed == null) break;
        }
        if (isToWrite && _closed != null) throw new ClosedException(_closed);
        device.HasExtendedMemory = options.HasExtendedMemory;
    }

    /// <summary>Whether the device has this very version of the program, and not only a part of it.</summary>
    private async Task<bool> HasProgram(CancellationToken cancel) => options.FilterObject is { } router ? await FilterState(router, cancel) == 1 : options.Version.Length > 0 && await device.TryProperty(4, StateControl, 1, 1, cancel) is [1, ..] && (await device.TryProperty(4, ProgramVersion, 1, 1, cancel)).AsSpan().SequenceEqual(options.Version);

    /// <summary>The load state of the filter table; null for a coupler that has none.</summary>
    private async Task<byte?> FilterState(int router, CancellationToken cancel) => await device.Locate(Router, router, cancel) is { } at && await device.TryProperty(at, StateControl, 1, 1, cancel) is [var state, ..] ? state : null;

    /// <summary>Where the room of an object is.</summary>
    private async Task<uint> Room(byte index, CancellationToken cancel)
    {
        if (_rooms.TryGetValue(index, out var known)) return known;
        var at = (await device.Property(index, TableReference, 1, 1, null, cancel)).Aggregate(0u, (n, b) => n << 8 | b);
        return _rooms[index] = at != 0 ? at : throw new BusException($"{Who} has no memory allocated for {LoadPart.NameOf(index)}.");
    }

    // ------------------------------------------------------------ the load state machines

    /// <summary>The state in which an object is used.</summary>
    public const byte Loaded = 1;
    private static readonly string[] Names = ["unloaded", "loaded", "loading", "error", "unloading", "load completing"];
    /// <summary>What a load state machine says, in words.</summary>
    public static string NameOf(byte state) => state < Names.Length ? Names[state] : $"{state}";

    private async Task Tell(MachineStep s, CancellationToken cancel)
    {
        byte wanted = s.Event switch { LoadEvent.Unload => 0, LoadEvent.Completed => 1, _ => 2 };
        byte state;
        if (options.IsMemoryMapped)
        {
            if (s.Machine is < 1 or > 4) throw new RefusedException($"{Who} has no load state machine {s.Machine}.");
            // Which machine and what, the type, one that is not used, and the fields.
            var record = new byte[11];
            record[0] = (byte)(s.Machine << 4 | (int)s.Event);
            if (s.Data.Length > 0) { record[1] = s.Data[0]; s.Data.AsSpan(1).CopyTo(record.AsSpan(3)); }
            await device.WriteMemory(Control, record, false, null, cancel);
            state = await State();
        }
        else
        {
            var data = new byte[10];
            data[0] = (byte)s.Event;
            s.Data.CopyTo(data, 1);
            state = await device.WriteProperty(s.Machine, StateControl, 1, 1, data, cancel) is { Length: > 0 } got ? got[0] : await State();
        }
        // It may take its time; but an error stays one.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var pause = 100; watch.Elapsed < Patience && state != wanted && state != 3; pause = Math.Min(pause + 100, 1000))
        {
            await Task.Delay(pause, cancel);
            state = await State();
        }
        if (state != wanted) throw new BusException($"{Who}: load state of {s.Name} is “{NameOf(state)}” instead of “{NameOf(wanted)}”.") { IsLoadError = state == 3 };

        async Task<byte> State() => options.IsMemoryMapped ? (await device.Memory(States + s.Machine - 1, 1, null, cancel))[0] : (await device.Property(s.Machine, StateControl, 1, 1, null, cancel))[0];
    }

    // ------------------------------------------------------------ comparing

    /// <summary>Looks what of it the device has otherwise. Nothing is changed.</summary>
    public async Task<IReadOnlyList<LoadDifference>> Compare(IReadOnlyList<LoadPart> parts, IProgress<LoadProgress>? progress = null, CancellationToken cancel = default)
    {
        await Connect(cancel, isToWrite: false);
        var all = new List<LoadDifference>();
        long done = 0, size = parts.Sum(p => (long)p.Data.Length);
        var unloaded = new HashSet<byte>();
        foreach (var part in parts)
        {
            var (p, before) = (part, done);
            progress?.Report(new(done, size, $"Read {p.Name}"));
            try
            {
                if (p.Setting is { } setting)
                {
                    if (await Compare(p, setting, cancel) is { } other) all.Add(other);
                    done += p.Data.Length;
                    continue;
                }
                if (p.Kind is { } kind) p = p with { Object = await Place(kind, p.Occurrence, cancel) };
                if (p.IsState)
                {
                    // One that does not tell it is not judged by it.
                    if (await device.TryProperty(p.Object!.Value, StateControl, 1, 1, cancel) is [not Loaded and var now, ..] && unloaded.Add(p.Object.Value)) all.Add(new(p, [now], null));
                    done += p.Data.Length;
                    continue;
                }
                if (p.Object is { } o && unloaded.Contains(o)) { done += p.Data.Length; continue; }
                // Reading begins with opening it, and that alone would make an unloaded one a loaded one.
                if (p.IsRouterFilter && await FilterState(options.FilterObject ?? 1, cancel) is { } state and not Loaded) throw new RefusedException($"{Who} has no valid filter table (load state: {NameOf(state)}).");
                var got = p.IsRouterFilter ? await device.RouterMemory(true, (ushort)p.Address, p.Data.Length, new Part(n => progress?.Report(new(before + (long)p.Data.Length * n / 100, size, $"Read {p.Name}"))), cancel)
                    : p.Property != 0 ? await device.Property(p.Object!.Value, p.Property, 1, p.Count, null, cancel)
                    : await device.Memory((p.Object is { } i ? await Room(i, cancel) : 0) + p.Address, p.Data.Length, new Part(n => progress?.Report(new(before + (long)p.Data.Length * n / 100, size, $"Read {p.Name}"))), cancel);
                if (!got.AsSpan().SequenceEqual(p.Data)) all.Add(new(p, got, null));
            }
            catch (BusException e) when (!e.IsNoBus && device.IsOpen) { all.Add(new(p, [], e is RefusedException && _closed != null ? _closed : e.Message)); }
            done += p.Data.Length;
        }
        await device.Close();
        return all;
    }
}
