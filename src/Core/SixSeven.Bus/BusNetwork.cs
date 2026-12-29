using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace SixSeven.Bus;

/// <summary>A device that has answered. Without a mask it was there, but did not tell what it is.</summary>
/// <param name="Hops">How many couplers its answer could still have gone through: 6 in the line of the interface, and one less for each coupler between them.</param>
public sealed record FoundDevice(ushort Address, ushort? Mask, string? Error = null, int? Hops = null);

/// <summary>The one device whose programming button is pressed.</summary>
/// <param name="Address">The address that it has now.</param>
/// <param name="IsTaken">Another device has the address already that this one is to get.</param>
public sealed record PressedDevice(ushort Address, bool IsTaken);

/// <summary>What is asked of the whole bus, and not of one device.</summary>
public static class BusNetwork
{
    private static readonly TimeSpan GroupTime = TimeSpan.FromMilliseconds(2300);

    /// <summary>Asks for the value of a group address.</summary>
    /// <returns>The answer, null when nobody has given one.</returns>
    public static async Task<Telegram?> ReadGroup(this BusLink link, ushort address, int hops = 6, CancellationToken cancel = default)
    {
        var answer = new TaskCompletionSource<Telegram>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Hear(Telegram t) { if (!t.IsOwn && t.IsGroupValue && t.Destination == address && t.Service == Service.GroupValueResponse) answer.TrySetResult(t); }
        link.Received += Hear;
        try
        {
            await link.Send(Hopping(Telegram.ToGroup(Service.GroupValueRead, address), hops), cancel);
            return await answer.Task.WaitAsync(GroupTime, cancel);
        }
        catch (TimeoutException) { return null; }
        finally { link.Received -= Hear; }
    }

    public static Telegram Hopping(Telegram t, int hops) => new() { Destination = t.Destination, IsGroup = t.IsGroup, Priority = t.Priority, Hops = (byte)Math.Clamp(hops, 0, 7), Content = t.Content, Who = t.Who };

    /// <summary>Asks everyone, and gathers what is answered in a time.</summary>
    public static async Task<IReadOnlyList<Telegram>> AskAll(this BusLink link, Telegram question, Func<Telegram, bool> isAnswer, TimeSpan time, bool isOne = false, CancellationToken cancel = default)
    {
        var all = new ConcurrentQueue<Telegram>();
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        void Hear(Telegram t) { if (!t.IsOwn && isAnswer(t)) { all.Enqueue(t); if (isOne) enough.Cancel(); } }
        link.Received += Hear;
        try
        {
            await link.Send(question, cancel);
            try { await Task.Delay(time, enough.Token); } catch (OperationCanceledException) { cancel.ThrowIfCancellationRequested(); }
        }
        finally { link.Received -= Hear; }
        return [.. all];
    }

    /// <summary>The devices whose programming button is pressed. New ones have all the same address: then it is there several times.</summary>
    /// <param name="hops">How many couplers the question may go through: 0 for the line of the interface only.</param>
    public static async Task<IReadOnlyList<ushort>> Programming(this BusLink link, CancellationToken cancel = default, int hops = 6) => [.. (await link.InProgrammingMode(hops, cancel)).Select(d => d.Address)];

    /// <summary>The same, and with each how many couplers its answer could still have gone through, see <see cref="FoundDevice"/>.</summary>
    public static Task<IReadOnlyList<(ushort Address, int Hops)>> InProgrammingMode(this BusLink link, int hops, CancellationToken cancel = default) => link.InProgrammingMode(hops, null, cancel);

    /// <summary>
    /// Others can ask the same at the same time, such as a page of the program that shows it, or ETS. Each device answers to all of them. So it is
    /// counted for each question by itself how many devices there are at an address.
    /// </summary>
    /// <param name="heard">Is told each answer at once. Others are still waited for then.</param>
    private static async Task<IReadOnlyList<(ushort Address, int Hops)>> InProgrammingMode(this BusLink link, int hops, Action<ushort>? heard, CancellationToken cancel)
    {
        var (questions, answers, seen) = (0, new ConcurrentQueue<(int Question, Telegram Telegram)>(), new HashSet<ushort>());
        void Count(Telegram t) { if (t.Service == Service.IndividualAddressRead) questions++; }
        bool IsAnswer(Telegram t)
        {
            if (t.Service != Service.IndividualAddressResponse) return false;
            // What comes before the first question is an answer to that one, too: an interface can pass on the first answer before it has confirmed the question.
            answers.Enqueue((Math.Max(questions, 1), t));
            heard?.Invoke(t.Source);
            return true;
        }
        var question = Telegram.ToAll(Service.IndividualAddressRead, hops: (byte)Math.Clamp(hops, 0, 7));
        // What is answered until then is for the question before.
        await link.BeforeQuestion(question, cancel);
        link.Received += Count;
        try { await link.AskAll(question, IsAnswer, TimeSpan.FromSeconds(3), cancel: cancel); }
        finally { link.Received -= Count; }
        return [.. answers.Where(a => seen.Add(a.Telegram.Source) || !a.Telegram.IsRepeated).GroupBy(a => a.Telegram.Source)
            .SelectMany(d => d.GroupBy(a => a.Question).MaxBy(q => q.Count())!).Select(a => (a.Telegram.Source, (int)a.Telegram.Hops)).OrderBy(d => d.Source)];
    }

    /// <summary>How many couplers a telegram goes through from the line of one address to that of another. Lines hang on the main line of their area, and the main lines on the backbone.</summary>
    public static int CouplersBetween(ushort from, ushort to)
    {
        if (from >> 8 == to >> 8) return 0;
        // The way up to the main line, and from there to the backbone.
        static (int ToMain, int ToBackbone) Up(ushort a) => ((a >> 8 & 15) != 0 ? 1 : 0, a >> 12 != 0 ? 1 : 0);
        var (one, two) = (Up(from), Up(to));
        return one.ToMain + two.ToMain + (from >> 12 == to >> 12 ? 0 : one.ToBackbone + two.ToBackbone);
    }

    /// <summary>The address of a device that was never given one, or that has lost it.</summary>
    public const ushort NoAddress = 0xFFFF;

    /// <summary>Gives an address to the one device whose programming button is pressed, and waits until it is.</summary>
    /// <param name="tell">Is told what the user has to do.</param>
    /// <exception cref="BusException">The address is taken already, or the device does not take it.</exception>
    public static async Task GiveAddress(this BusLink link, ushort address, Action<string>? tell = null, CancellationToken cancel = default) => await link.GivePressed(address, await link.Pressed(address, tell, cancel), cancel);

    /// <summary>Gives an address to the one device whose programming button is pressed already.</summary>
    /// <exception cref="BusException">The address is taken already, or the device does not take it.</exception>
    public static async Task GivePressed(this BusLink link, ushort address, PressedDevice device, CancellationToken cancel = default)
    {
        if (device.Address == address) return;
        // There was only one, so the first answer from the new address is enough.
        async Task<ushort?> Ask() => (await link.AskAll(Telegram.ToAll(Service.IndividualAddressRead), t => t.Service == Service.IndividualAddressResponse && t.Source == address, TimeSpan.FromSeconds(3), isOne: true, cancel)).Count > 0 ? address : null;
        await Write(link, device.Address, address, device.IsTaken, () => Telegram.ToAll(Service.IndividualAddressWrite, [(byte)(address >> 8), (byte)address]), Ask, cancel);
    }

    /// <summary>
    /// Waits until the programming button of one device is pressed, and of no other. When one has answered, others still have
    /// some time to do so, and in that time it is looked whether the address is free.
    /// </summary>
    /// <param name="address">The address that the device is to get.</param>
    public static async Task<PressedDevice> Pressed(this BusLink link, ushort address, Action<string>? tell = null, CancellationToken cancel = default)
    {
        var (press, told) = ($"Press the programming button of device {KnxAddress.Individual(address)}", "");
        void Say(string text) { if (told != text) tell?.Invoke(told = text); }
        Say(press);
        while (true)
        {
            Task<bool>? isTaken = null;
            try
            {
                var now = await link.InProgrammingMode(6, one =>
                {
                    // Who has pressed a button sees at once that it was noticed. Otherwise they may press it again, and that turns it off.
                    if (told == press) Say("1 device in programming mode");
                    if (one != address) isTaken ??= Task.Run(() => link.IsTaken(address, cancel), cancel);
                }, cancel);
                if (now is [var (one, _)]) return new(one, one != address && await (isTaken ?? link.IsTaken(address, cancel)));
                // It is told until it is no longer so.
                Say(now.Count > 1 ? $"{now.Count} devices in programming mode, only one is allowed" : press);
            }
            // Nothing goes on after this, whatever has come of it.
            finally { if (isTaken != null) await ((Task)isTaken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); }
        }
    }

    /// <summary>Whether there is a device at an address that is to be given to another.</summary>
    public static async Task<bool> IsTaken(this BusLink link, ushort address, CancellationToken cancel = default) => address != NoAddress && address != link.Address && await link.Ping(address, cancel) != null;

    /// <summary>Why such an address is not given.</summary>
    public static BusException Taken(ushort address) => new($"Individual address {KnxAddress.Individual(address)} is already in use by another device.");

    /// <summary>Gives an address to the device with a serial number; nobody has to press anything.</summary>
    /// <returns>False when there is no such device, or when it does not know this.</returns>
    public static async Task<bool> GiveAddress(this BusLink link, ushort address, byte[] serial, CancellationToken cancel = default)
    {
        if (await link.BySerialNumber(serial, cancel) is not { } one) return false;
        // Four bytes are kept for later.
        if (one != address) await Write(link, one, address, await link.IsTaken(address, cancel), () => Telegram.ToAll(Service.IndividualAddressSerialNumberWrite, [.. serial, (byte)(address >> 8), (byte)address, 0, 0, 0, 0]), () => link.BySerialNumber(serial, cancel), cancel);
        return true;
    }

    /// <summary>
    /// Gives an address to a device that talks with KNX Data Secure: once that is on, it takes one only with its tool key.
    /// It is found by its serial number, and the first of the keys that it answers to is used.
    /// </summary>
    /// <returns>The key it has answered to, null when it has the address already; and false when there is no such device.</returns>
    /// <exception cref="BusException">It has none of the keys.</exception>
    public static async Task<(bool IsThere, byte[]? Key)> GiveAddress(this BusLink link, ushort address, byte[] serial, IReadOnlyList<byte[]> keys, CancellationToken cancel = default)
    {
        if (await link.BySerialNumber(serial, cancel) is not { } one) return (false, null);
        if (one == address) return (true, null);
        var ring = link.Security ?? new SecurityRing();
        foreach (var key in keys)
        {
            if (!await link.Sync(one, serial, key, ring, cancel)) continue;
            // It is the same device under both.
            link.NoteSync(address);
            var plain = Telegram.ToAll(Service.IndividualAddressSerialNumberWrite, [.. serial, (byte)(address >> 8), (byte)address, 0, 0, 0, 0]);
            var from = new Telegram { Source = link.Address, IsGroup = true, Priority = plain.Priority, Hops = plain.Hops, Content = plain.Content };
            await Write(link, one, address, await link.IsTaken(address, cancel), () => DataSecure.Seal(key, from, ring.NextSequence(), isTool: true), () => link.BySerialNumber(serial, cancel), cancel);
            return (true, key);
        }
        throw new BusException($"The device with serial number {Convert.ToHexString(serial)} accepts neither the tool key of the project nor the FDSK of its certificate. If it belongs to another project, a factory reset is required.");
    }

    /// <summary>Agrees on the sequence numbers with the device that has a serial number, wherever it is.</summary>
    /// <returns>False when it does not answer to this key.</returns>
    private static async Task<bool> Sync(this BusLink link, ushort now, byte[] serial, byte[] key, SecurityRing ring, CancellationToken cancel)
    {
        if (link.MaxApdu < 24) throw new BusException("KNX Data Secure requires extended frames. The interface does not support them, or its maximum APDU length is unknown. Select it from the list of found interfaces, or select another one.");
        await link.BeforeSync(now, cancel);
        var challenge = System.Security.Cryptography.RandomNumberGenerator.GetBytes(6);
        ring.AdvanceOwnSequence(SecurityRing.Now);
        var question = DataSecure.MakeSyncRequest(key, link.Address, 0, isGroup: true, ring.OwnSequence, challenge, serial);
        IReadOnlyList<Telegram> answers = [];
        // It says nothing for a second after it has answered to somebody else, so it is asked more than once.
        for (var i = 0; i < 3 && answers.Count == 0; i++)
            answers = await link.AskAll(question, t => t.IsGroup && t.Destination == 0 && DataSecure.TryOpenSyncResponse(key, t, challenge, out _, out _), TimeSpan.FromSeconds(2), isOne: true, cancel);
        if (answers.Count == 0) return false;
        link.NoteSync(now);
        DataSecure.TryOpenSyncResponse(key, answers[0], challenge, out _, out var expected);
        ring.AdvanceOwnSequence(expected);
        return true;
    }

    private static async Task Write(BusLink link, ushort was, ushort address, bool isTaken, Func<Telegram> write, Func<Task<ushort?>> ask, CancellationToken cancel)
    {
        if (address == link.Address) throw new BusException($"{KnxAddress.Individual(address)} is the individual address of the interface.");
        if (isTaken) throw Taken(address);
        // One that was not ready for it gets it again.
        for (var i = 0; i < 3; i++)
        {
            await link.Send(write(), cancel);
            // It may have to write it down first, and hears nothing in that time.
            await Task.Delay(100, cancel);
            var now = await ask();
            if (now == address) return;
            // Some are not in programming mode any more when they have got an address, and do not answer to that question then.
            // New devices may be at 15.15.255 too. So there the old address tells it: nobody is at it any more.
            if (address == NoAddress ? now == null && await link.Ping(was, cancel) == null : await link.IsTaken(address, cancel)) return;
        }
        throw new BusException($"Device {KnxAddress.Individual(was)} did not accept the individual address {KnxAddress.Individual(address)}.");
    }

    /// <summary>The address of the device with a serial number.</summary>
    public static async Task<ushort?> BySerialNumber(this BusLink link, byte[] number, CancellationToken cancel = default) =>
        (await link.AskAll(Telegram.ToAll(Service.IndividualAddressSerialNumberRead, number), t => t.Service == Service.IndividualAddressSerialNumberResponse && t.Data.StartsWith(number), TimeSpan.FromSeconds(3), true, cancel)).FirstOrDefault()?.Source;

    /// <summary>The parameter of those devices in the network that it fits.</summary>
    public static async Task<IReadOnlyList<(ushort From, byte[] Data)>> NetworkParameter(this BusLink link, bool isSystem, int hops, TimeSpan time, ushort kind, byte id, byte[] test, CancellationToken cancel = default)
    {
        // The newer one has 12 bits for the property.
        byte[] about = isSystem ? [(byte)(kind >> 8), (byte)kind, (byte)(id >> 4), (byte)(id << 4)] : [(byte)(kind >> 8), (byte)kind, id];
        var answer = isSystem ? Service.SystemNetworkParameterResponse : Service.NetworkParameterResponse;
        var question = Telegram.ToAll(isSystem ? Service.SystemNetworkParameterRead : Service.NetworkParameterRead, [.. about, .. test], (byte)Math.Clamp(hops, 0, 7));
        return [.. (await link.AskAll(question, t => t.Service == answer && t.Data.StartsWith(about), time, cancel: cancel)).Select(t => (t.Source, t.Data[about.Length..].ToArray()))];
    }

    /// <summary>Encodes a KNX domain address big-endian as 2 bytes (PL110) or 6 bytes (RF).</summary>
    public static byte[] DomainBytes(ulong domainAddress, bool isRf)
    {
        if (!isRf) return [(byte)(domainAddress >> 8), (byte)domainAddress];
        var b = new byte[6];
        for (var i = 0; i < 6; i++) b[i] = (byte)(domainAddress >> ((5 - i) * 8));
        return b;
    }

    /// <summary>
    /// Scans PL110 (2-byte domain) or RF (6-byte domain) devices matching <paramref name="domainAddress"/>
    /// in [<paramref name="startAddress"/> .. <paramref name="endAddress"/>] via A_DomainAddressSelective_Read (0x3E3).
    /// </summary>
    public static async Task<IReadOnlyList<ushort>> DomainAddressScan(
        this BusLink link,
        ulong domainAddress,
        bool isRf,
        ushort startAddress = 0,
        ushort endAddress = 0xFFFF,
        Action<ushort>? found = null,
        IProgress<int>? progress = null,
        TimeSpan? window = null,
        CancellationToken cancel = default)
    {
        if (startAddress > endAddress) throw new ArgumentException("The end address is lower than the start address.", nameof(endAddress));
        var domain = DomainBytes(domainAddress, isRf);
        var wait = window ?? TimeSpan.FromMilliseconds(1500);
        var seen = new SortedSet<ushort>();
        var total = endAddress - startAddress + 1;
        var done = 0;

        for (int at = startAddress; at <= endAddress;)
        {
            cancel.ThrowIfCancellationRequested();
            var span = Math.Min(255, endAddress - at);
            // PL110: [dom(2), start(2), range(1)]; RF: [0x00, dom(6), start(2), range(1)]
            byte[] payload = isRf
                ? [0x00, .. domain, (byte)(at >> 8), (byte)at, (byte)span]
                : [.. domain, (byte)(at >> 8), (byte)at, (byte)span];
            var responses = await link.AskAll(
                Telegram.ToAll(Service.DomainAddressSelectiveRead, payload),
                t => t.Service == Service.DomainAddressResponse && t.Data.SequenceEqual(domain) && t.Source >= at && t.Source <= at + span,
                wait,
                cancel: cancel);
            foreach (var r in responses)
                if (seen.Add(r.Source)) found?.Invoke(r.Source);

            done += span + 1;
            progress?.Report(Math.Min(100, done * 100 / total));
            at += span + 1;
        }
        return [.. seen];
    }

    /// <summary>So long it is waited until somebody else has done with a device. Whoever talks to one longer has its answers, so it is there.</summary>
    private static readonly TimeSpan MostBusy = TimeSpan.FromSeconds(8);

    /// <summary>Finds out whether there is a device at an address, and what it is.</summary>
    /// <returns>Null when there is none.</returns>
    /// <exception cref="BusException">The bus cannot be reached, or nothing may be sent there. That does not mean that there is no device.</exception>
    public static async Task<FoundDevice?> Ping(this BusLink link, ushort address, CancellationToken cancel = default, byte[]? toolKey = null)
    {
        for (var time = Stopwatch.StartNew(); ; await Task.Delay(100, cancel))
            try { return await PingNow(link, address, toolKey, cancel); }
            catch (NotSentException e) when (e.IsBusy) { if (time.Elapsed > MostBusy) return new(address, null, e.Message); }
    }

    private static async Task<FoundDevice?> PingNow(BusLink link, ushort address, byte[]? toolKey, CancellationToken cancel)
    {
        var (wasConnected, hasAnswered) = (false, false);
        // The project may have a key that the device has not got yet. It answers only to a question without one then.
        byte[]?[] keys = (toolKey ?? link.Security?.ToolKey(address)) is not { } known ? [null] : link.WithoutKey.ContainsKey(address) ? [null, known] : [known, null];
        foreach (var key in keys)
        {
            await using var d = new BusDevice(link, address, patience: Patience.Short, toolKey: key) { Security = link.Security };
            try
            {
                var mask = await d.Descriptor(cancel);
                if (key == null && keys.Length > 1) link.WithoutKey[address] = true;
                return new(address, mask, Hops: d.Last?.Hops);
            }
            // It has said something: it is there.
            catch (RefusedException e) { return new(address, null, e.Message, d.Last?.Hops); }
            catch (BusException e) when (!e.IsNoBus && e is not NotSentException)
            {
                if (d.Last is { } last) return new(address, null, e.Message, last.Hops);
                // Nobody has acknowledged T_Connect, so nobody would hear the next question either.
                if (!d.WasConnected) break;
                (wasConnected, hasAnswered) = (true, hasAnswered || d.HasAnswered);
            }
        }
        // It has acknowledged the question, or T_Connect on Layer 2 (e.g. a Data Secure device without key): it is there too.
        return hasAnswered || link.IsConfirming && wasConnected && !await AcknowledgesAll(link, address, cancel)
            ? new(address, null, "Present on the bus, no response to the device descriptor read (Data Secure or locked).") : null;
    }

    /// <summary>
    /// A device to talk to, with the key that is known for its address. It may not have got that key yet, or not have it any more.
    /// Then it answers only to what comes without a key, and is talked to so.
    /// </summary>
    /// <returns>With a key the connection to it is there already. Without one it is made when something is asked.</returns>
    /// <exception cref="BusException">A key is known for it, and it answers neither to that nor without one.</exception>
    public static async Task<BusDevice> Reach(this BusLink link, ushort address, CancellationToken cancel = default)
    {
        if (link.Security?.ToolKey(address) is not { } key) return new(link, address);
        // One that had not got it the last time may have it by now.
        bool? isOpen = link.WithoutKey.ContainsKey(address) ? await IsOpen(link, address, cancel) : null;
        if (isOpen == true) return new(link, address);
        var d = new BusDevice(link, address, toolKey: key);
        try { await d.Open(cancel); return d; }
        catch (Exception e)
        {
            await d.DisposeAsync();
            // Nobody has acknowledged T_Connect, so nobody would hear the next question either.
            if (isOpen == null && d.WasConnected && e is BusException { IsNoBus: false } and not NotSentException && await IsOpen(link, address, cancel)) return new(link, address);
            throw;
        }
    }

    /// <summary>
    /// Whether a device takes what comes without a key. One that is secured may still tell its mask to everybody, but its serial number
    /// only to those who have its key. The master data of KNX have such an access policy for each property.
    /// </summary>
    private static async Task<bool> IsOpen(BusLink link, ushort address, CancellationToken cancel)
    {
        await using var d = new BusDevice(link, address, patience: Patience.Short);
        try
        {
            // BCU 1 and BCU 2 cannot be secured, and the first of them know no properties.
            if ((await d.Descriptor(cancel) & 0xF00) != 0 && await d.TryProperty(0, 11, 1, 1, cancel) == null) return false;
            return link.WithoutKey[address] = true;
        }
        catch (BusException e) when (!e.IsNoBus && e is not NotSentException) { return false; }
    }

    /// <summary>
    /// Whether an acknowledgement tells nothing in the line of an address. A coupler acknowledges all that it takes to the
    /// line behind it, and some interfaces confirm everything. Then other addresses are acknowledged too where nobody answers.
    /// </summary>
    private static async Task<bool> AcknowledgesAll(BusLink link, ushort address, CancellationToken cancel)
    {
        var line = (byte)(address >> 8);
        if (link.AcknowledgesAll.TryGetValue(line, out var known)) return known;
        var others = Enumerable.Range(1, 255).Select(n => (ushort)(line << 8 | n)).Where(a => a != address && a != link.Address).ToArray();
        Random.Shared.Shuffle(others);
        var silent = 0;
        // Each is waited for as long as a device may think, so they are asked at the same time. For one that says nothing of the line there is another.
        for (var (at, count) = (0, 3); at < 9 && count > 0; (at, count) = (at + count, 3 - silent))
        {
            var told = await Task.WhenAll(others[at..(at + count)].Select(a => IsAcknowledgedOnly(link, a, cancel)));
            if (told.Contains(false)) return link.AcknowledgesAll[line] = false;
            silent += told.Count(t => t == true);
        }
        return link.AcknowledgesAll[line] = silent >= 3;
    }

    /// <summary>Whether telegrams to an address are acknowledged while nobody answers there.</summary>
    /// <returns>Null when it cannot be told: there is a device.</returns>
    private static async Task<bool?> IsAcknowledgedOnly(BusLink link, ushort address, CancellationToken cancel)
    {
        await using var d = new BusDevice(link, address, patience: Patience.Short);
        try { await d.Descriptor(cancel); }
        // This one is there.
        catch (RefusedException) { }
        // Somebody else talks to this one, and it says nothing of the others.
        catch (NotSentException e) when (e.IsBusy) { }
        catch (BusException e) when (!e.IsNoBus && e is not NotSentException) { return !d.WasConnected ? false : d.Last == null ? true : null; }
        return null;
    }

    /// <summary>Looks which of the addresses are in use.</summary>
    /// <param name="found">Is told each at once.</param>
    /// <param name="progress">Is told how many of the addresses are done.</param>
    public static async Task<IReadOnlyList<FoundDevice>> Scan(this BusLink link, IReadOnlyList<ushort> addresses, Action<FoundDevice>? found = null, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        var (all, done) = (new ConcurrentBag<FoundDevice>(), 0);
        foreach (var line in addresses.GroupBy(a => a >> 8))
        {
            // Where nobody acknowledges for an address without a device, that is known at once: then one after the other is best, for the line is slow.
            // Among routers, and where a coupler or an interface acknowledges everything, each has to be waited for. There several are asked at the same time.
            var hasToWait = !link.IsConfirming || line.Count() > 8 && await AcknowledgesAll(link, line.First(), cancel);
            await Parallel.ForEachAsync(line, new ParallelOptions { MaxDegreeOfParallelism = hasToWait ? 8 : 1, CancellationToken = cancel }, async (a, c) =>
            {
                if (a != link.Address && await link.Ping(a, c) is { } d) { all.Add(d); found?.Invoke(d); }
                progress?.Report(Interlocked.Increment(ref done));
            });
        }
        return [.. all.OrderBy(d => d.Address)];
    }

    /// <summary>The addresses that are meant: 1.1.5, 1.1.* or 1.1 for a line, 1.*.* or 1 for an area, *.*.* for all, 1.1.1 - 1.1.20 for some.</summary>
    /// <returns>Null when it is none of them.</returns>
    public static IReadOnlyList<ushort>? Addresses(string text)
    {
        if (text.Split('-') is [var from, var to]) return KnxAddress.TryIndividual(from, out var a) && KnxAddress.TryIndividual(to, out var b) && a <= b ? [.. Enumerable.Range(a, b - a + 1).Select(n => (ushort)n)] : null;
        var parts = text.Trim().Split('.');
        if (parts.Length > 3) return null;
        var (first, count) = (0, 1);
        for (var i = 0; i < 3; i++)
        {
            var most = i < 2 ? 16 : 256;
            (first, count) = (first * most, count * (count > 1 ? most : 1));
            if (i >= parts.Length || parts[i] == "*") { if (count == 1) count = most; }
            else if (count > 1 || !int.TryParse(parts[i], out var n) || n < 0 || n >= most) return null;
            else first += n;
        }
        return [.. Enumerable.Range(first, count).Select(n => (ushort)n)];
    }

    public static IReadOnlyList<ushort> Line(int area, int line) => [.. Enumerable.Range(0, 256).Select(d => (ushort)(area << 12 | line << 8 | d))];
}
