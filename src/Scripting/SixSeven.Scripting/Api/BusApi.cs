using System.Diagnostics;
using System.Globalization;
using Jint;
using Jint.Native;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

[Doc("KNX bus, through the connection of the program. All functions wait for their result. In a trial run no values are sent and no devices are changed; the commands are only listed.")]
internal sealed class BusApi(Scope scope, ScriptRunner.Work run) : ApiObject(scope)
{
    private readonly ValueReader _values = new(scope);
    public override string ToString() => Connection ?? "no connection";

    // ------------------------------------------------------------ the connection

    private IBusStation? Station => Inside.Bus(Scope.Dom);

    [Doc("True if the program is connected and the script has bus access.")]
    public bool IsConnected => run.Bus != BusAccess.None && Station is { Info.IsOn: true, Link: not null };
    [Doc("Name of the interface, or null without a connection.")]
    public string? Connection => Station is { Info: { IsOn: true } info } ? info.Way?.Name ?? "" : null;
    [Doc("Individual address used as source address, or null.")]
    public string? Address => Station is { Info: { IsOn: true } info } ? KnxAddress.Individual(info.Address) : null;

    private IBusStation On
    {
        get
        {
            if (run.Bus == BusAccess.None) throw new ScriptMistake(run.WhyNoBus ?? "The script has no access to the bus. The user can allow it with the switch \"Bus\" above the editor, or with the option --bus read.");
            return Station is { Info.IsOn: true, Link: not null } s ? s : throw new ScriptMistake("No connection to the bus. Connect the program first.");
        }
    }
    private BusLink Link { get { _ = On; return BusQuestions.Sending(Station); } }
    /// <summary>The connection for asking devices, which waits for those who load them.</summary>
    private BusLink ForDevices { get { var link = Link; BusQuestions.NotNow(Station); return link; } }

    /// <summary>Notes what is to be done on the bus, and asks whether it may be when that is needed.</summary>
    /// <param name="thing">What it is done to, as the list of changes has it.</param>
    /// <param name="what">All of it in one line, for whoever is asked.</param>
    /// <returns>Whether it is really to be done.</returns>
    private bool May(BusDeed deed, string thing, BusPart part, string what)
    {
        var station = On;
        if (run.Bus < BusAccess.Write && !run.IsTrial) throw new ScriptMistake("The script has read-only access to the bus. The user can allow writing with the switch \"Bus\" above the editor, or with the option --bus write.");
        var wish = new BusWish(deed, part);
        Scope.Sent(thing, wish);
        if (run.IsTrial) return false;
        run.Ask(station, wish, what);
        return true;
    }

    /// <summary>
    /// Asks a device something. When it is protected nobody else can see that it is only asked, so somebody who has to ask before
    /// each change has to ask here too.
    /// </summary>
    private T Look<T>(ushort n, Func<CancellationToken, Task<T>> what)
    {
        if (!run.HasToAsk || Station?.Security.ToolKey(n) == null) return run.Wait(what);
        var (station, words) = (On, $"Read {Named(n)} (KNX Data Secure)");
        run.Ask(station, new(BusDeed.Look, PartOf(n, "read only")), words);
        return run.Wait(async c => { using var turn = await station.Begin(BusDeed.Look, words, [n], c); return await what(c); });
    }

    // ------------------------------------------------------------ names and values

    private (ushort Number, GroupAddressApi? Known) GroupOf(JsValue v)
    {
        if (v is Face { Target: GroupAddressApi g }) return ((ushort)g.Number, g);
        if (!v.IsString()) throw new ScriptMistake($"A group address is required, not {Shown.Text(v)}.");
        return Scope.AddressOf(v.AsString()) is { } n ? (n, Known(n)) : Scope.Project.Address(v.AsString()) is var named ? ((ushort)named.Number, named) : default;
    }
    private GroupAddressApi? Known(ushort n) => _values.GroupAt(n);
    private DeviceApi? DeviceAt(ushort n) => _values.DeviceAt(n);

    private ushort DeviceOf(JsValue v)
    {
        var text = v is Face { Target: DeviceApi d } ? d.Address ?? throw new ScriptMistake($"{d.Label} has no individual address.") : v.IsString() ? v.AsString() : throw new ScriptMistake($"A device is required, not {Shown.Text(v)}.");
        return KnxAddress.TryIndividual(text, out var a) ? a : DeviceOf(Scope.Project.Device(text).Face as JsValue ?? run.Converter.FaceOf(Scope.Project.Device(text)));
    }

    // ------------------------------------------------------------ group addresses

    [Doc("Reads the value of a group address: boolean, number or text, according to its datapoint type. Null if there is no response.", Type = "boolean | number | string | null")]
    public object? Read([Accepts("GroupAddress | string")] JsValue address)
    {
        var (n, known) = GroupOf(address);
        var link = Link;
        // The question of an agent goes out protected too, and only the address can be seen of it.
        if (run.HasToAsk && Station?.Security.GroupKey(n) != null) run.Ask(On, new(BusDeed.Write, new(n, true, known?.Name ?? "", "read only")), $"Read the value of {known?.ToString() ?? Scope.Text(n)} (KNX Data Secure)");
        return run.Wait(c => link.ReadGroup(n, cancel: c)) is { } answer ? _values.ValueOf(answer).Value : null;
    }

    [Doc("Sends a value to a group address. dpt is only required if the address has no datapoint type in the project. In a trial run nothing is sent.")]
    public void Write([Accepts("GroupAddress | string")] JsValue address, [Accepts("boolean | number | string")] JsValue value, string? dpt = null)
    {
        var (n, known) = GroupOf(address);
        var text = value.IsBoolean() ? value.AsBoolean() ? "1" : "0" : value.IsNumber() ? value.AsNumber().ToString("R", CultureInfo.InvariantCulture) : value.IsString() ? value.AsString() : throw new ScriptMistake($"The value must be true or false, a number or a text, not {Shown.Text(value)}.");
        var type = dpt == null ? _values.TypeOf(known) : Scope.TypeOf(dpt).Id;
        (byte[] Bytes, bool IsShort) made;
        try { made = _values.Read(v => v.Value(type, text)); }
        catch (ValueException e) { throw new ScriptMistake($"{Shown.Text(value)} is not a valid value for {known?.ToString() ?? Scope.Text(n)}: {e.Message}{(type == null ? " Specify the data type as the third argument, for example \"9.001\"." : "")}"); }
        var part = new BusPart(n, true, known?.Name ?? "", _values.Read(v => v.Text(type, made.Bytes, made.IsShort))) { Value = made.Bytes, IsShort = made.IsShort };
        if (!May(BusDeed.Write, $"GroupAddress {known?.ToString() ?? Scope.Text(n)}", part, $"Send {part.Text} to {known?.ToString() ?? Scope.Text(n)}")) return;
        var link = Link;
        if (!run.Wait(c => link.Send(Telegram.ToGroup(Service.GroupValueWrite, n, made.Bytes, made.IsShort), c))) throw new ScriptMistake($"The telegram to {Scope.Text(n)} was not acknowledged.");
    }

    [Doc("Receives telegrams for the given number of seconds (maximum 3600) and returns them. The callback is called for every telegram and can return false to stop.")]
    public TelegramApi[] Listen(double seconds, [Accepts("(telegram: Telegram) => any")] JsValue? each = null)
    {
        if (each is { } f && !f.IsNull() && !f.IsCallable()) throw new ScriptMistake("The second argument of listen() must be a function, for example bus.listen(10, t => log(t)).");
        if (seconds is not (> 0 and <= 3600)) throw new ScriptMistake("The time of listen() must be between 0 and 3600 seconds.");
        var all = new List<TelegramApi>();
        Hear(seconds, t =>
        {
            all.Add(t);
            return each == null || each.IsNull() || each.Call(run.Converter.FaceOf(t)) is not { } r || !r.IsBoolean() || r.AsBoolean();
        });
        return [.. all];
    }

    [Doc("Waits for a value sent to a group address and returns the telegram, or null if none is received in this time (default: 60 seconds).")]
    public TelegramApi? WaitFor([Accepts("GroupAddress | string")] JsValue address, double seconds = 60)
    {
        var (n, _) = GroupOf(address);
        TelegramApi? found = null;
        Hear(seconds, t => { if (t.Heard.Telegram is { IsGroup: true, Value: not null } h && h.Destination == n) found = t; return found == null; });
        return found;
    }

    private void Hear(double seconds, Func<TelegramApi, bool> each)
    {
        var station = On;
        var heard = System.Threading.Channels.Channel.CreateUnbounded<Heard>();
        void Take(Heard h) => heard.Writer.TryWrite(h);
        station.Heard += Take;
        try
        {
            for (var time = Stopwatch.StartNew(); seconds * 1000 - time.ElapsedMilliseconds is > 0 and var rest;)
            {
                var next = run.Wait(async c =>
                {
                    using var over = CancellationTokenSource.CreateLinkedTokenSource(c);
                    over.CancelAfter((int)Math.Ceiling(rest));
                    try { return await heard.Reader.ReadAsync(over.Token); }
                    catch (OperationCanceledException) when (!c.IsCancellationRequested) { return null; }
                });
                if (next != null && !each(new(_values, next))) return;
                if (next == null && !station.Info.IsOn) throw new ScriptMistake("Bus connection lost.");
            }
        }
        finally { station.Heard -= Take; }
    }

    [Doc("Last telegrams recorded by the program. Default count: 1000. Maximum: 10000.")]
    public TelegramApi[] History(int count = 1000) => [.. On.Last.TakeLast(Math.Max(0, count)).Select(h => new TelegramApi(_values, h))];

    // ------------------------------------------------------------ devices

    [Doc("Checks whether a device responds at this address. Returns its data, or null.", Type = "{ address: string; mask: string | null; device: Device | null } | null")]
    public Dictionary<string, object?>? Ping([Accepts("Device | string")] JsValue device)
    {
        var (n, link) = (DeviceOf(device), Link);
        return Look(n, c => link.Ping(n, c, link.Security?.ToolKey(n))) is { } found ? Found(found) : null;
    }
    private Dictionary<string, object?> Found(FoundDevice f) => new() { ["address"] = KnxAddress.Individual(f.Address), ["mask"] = f.Mask is { } m ? Inside.MaskName(Scope.Dom, m) : null, ["device"] = DeviceAt(f.Address) };

    [Doc("Searches for devices on a line, for example \"1.1\", or at the given addresses. Scanning a complete line takes some time.", Type = "{ address: string; mask: string | null; device: Device | null }[]")]
    public Dictionary<string, object?>[] Scan([Accepts("Line | string | string[]")] JsValue line)
    {
        IReadOnlyList<ushort> all = line.IsArray() ? [.. line.AsArray().Select(v => v is Face { Target: DeviceApi d } ? DeviceOf(v) : BusQuestions.Device(Shown.Text(v)))]
            : BusQuestions.Line(line is Face { Target: LineApi l } ? l.Address : Shown.Text(line));
        var link = Link;
        return [.. run.Wait(c => link.Scan(all, cancel: c)).Select(Found)];
    }

    [Doc("Individual addresses of the devices in programming mode.")]
    public string[] ProgrammingMode() { var link = Link; return [.. run.Wait(c => link.Programming(c)).Select(KnxAddress.Individual)]; }

    [Doc("Individual address of the device with this serial number (12 hexadecimal digits), or null if it does not respond.")]
    public string? FindSerial(string serial)
    {
        byte[] number;
        try { number = Convert.FromHexString(serial.Replace(":", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal)); }
        catch (FormatException) { number = []; }
        if (number.Length != 6) throw new ScriptMistake($"\"{serial}\" is not a valid serial number (12 hexadecimal digits).");
        var link = Link;
        return run.Wait(c => link.BySerialNumber(number, c)) is { } a ? KnxAddress.Individual(a) : null;
    }

    private T With<T>(JsValue device, Func<BusDevice, CancellationToken, Task<T>> what)
    {
        var (n, link, key) = (DeviceOf(device), ForDevices, Inside.Key(Scope.Installation));
        return Look(n, c => BusQuestions.With(link, n, key, what, c));
    }

    /// <summary>Changes something in a device, and has all devices for itself in that time.</summary>
    /// <param name="detail">What becomes of it: "restart".</param>
    /// <returns>False when the device does not let that be done. In a trial it is not tried.</returns>
    private bool Change(JsValue device, string detail, string what, Func<BusDevice, CancellationToken, Task<bool>> work)
    {
        var n = DeviceOf(device);
        var words = $"{what} {Named(n)}";
        if (!May(BusDeed.Reset, $"Device {Named(n)}", PartOf(n, detail), words)) return true;
        var (station, link, key) = (On, ForDevices, Inside.Key(Scope.Installation));
        return run.Wait(async c => { using var turn = await station.Begin(BusDeed.Reset, words, [n], c); return await BusQuestions.With(link, n, key, work, c); });
    }

    [Doc("Reads device information: manufacturer, serial number, application program, state, errors. With groups, also the group addresses by group object number.", Type = "{ address: string; facts: { [name: string]: string }; groups?: { object: number; addresses: string[] }[] | null }")]
    public Dictionary<string, object?> Info([Accepts("Device | string")] JsValue device, bool groups = false)
    {
        var r = With(device, (d, c) => Inside.Report(Scope.Dom, d, groups, c));
        var all = new Dictionary<string, object?> { ["address"] = KnxAddress.Individual(r.Address), ["facts"] = r.Facts.DistinctBy(f => f.Name).ToDictionary(f => f.Name, f => (object?)f.Value) };
        if (groups) all["groups"] = r.Groups?.Select(g => new Dictionary<string, object?> { ["object"] = g.Object, ["addresses"] = g.Addresses.Select(a => Scope.Text(a)).ToArray() }).ToArray();
        return all;
    }

    [Doc("Compares the data in the device with the project. Nothing is changed.", Type = "{ isSame: boolean; text: string; differences: { part: string; name: string; wanted: string; found: string }[] }")]
    public Dictionary<string, object?> Compare(DeviceApi device)
    {
        var link = ForDevices;
        DeviceJob job;
        try { job = Inside.Compare(device.Dom); }
        catch (DownloadException e) { throw new ScriptMistake($"{device} cannot be compared: {e.Message}"); }
        var text = Look(job.Address, c => job.Run(link, null, c));
        var found = job.Comparison();
        return new()
        {
            ["isSame"] = found.Match == DeviceMatch.Same, ["text"] = text,
            ["differences"] = found.Findings.Select(f => new Dictionary<string, object?> { ["part"] = f.Part.ToString(), ["name"] = f.Name, ["wanted"] = f.Wanted, ["found"] = f.Got }).ToArray(),
        };
    }

    [Doc("Reads a property of an interface object as hexadecimal digits, or null if it does not exist. index is the object index, id the property ID.")]
    public string? ReadProperty([Accepts("Device | string")] JsValue device, int index, int id, int start = 1, int count = 1)
    {
        if (index is < 0 or > 255 || id is < 0 or > 255 || start is < 0 or > 4095 || count is < 1 or > 4095) throw new ScriptMistake("index and id must be between 0 and 255, start between 0 and 4095, count between 1 and 4095.");
        return With(device, (d, c) => d.TryProperty((byte)index, (byte)id, start, count, c)) is { } b ? Convert.ToHexString(b) : null;
    }
    [Doc("Reads the memory of a device as hexadecimal digits. count is the number of bytes.")]
    public string ReadMemory([Accepts("Device | string")] JsValue device, int address, int count)
    {
        if (address < 0 || count is < 1 or > 65536) throw new ScriptMistake("count must be between 1 and 65536.");
        return Convert.ToHexString(With(device, (d, c) => d.Memory((uint)address, count, null, c)));
    }

    [Doc("Restarts a device. In a trial run nothing is sent.")]
    public void Restart([Accepts("Device | string")] JsValue device) => Change(device, "restart", "Restart", async (d, c) => { await d.Restart(c); return true; });
    [Doc("Turns the programming mode of a device on or off. In a trial run nothing is sent.")]
    public void SetProgrammingMode([Accepts("Device | string")] JsValue device, bool on)
    {
        var state = $"programming mode {(on ? "on" : "off")}";
        if (!Change(device, state, $"Turn {(on ? "on" : "off")} programming mode of", async (d, c) => await Inside.Reader(Scope.Dom, d, await d.Descriptor(c)).SetProgramming(on, c))) throw new ScriptMistake($"Programming mode of {Named(DeviceOf(device))} cannot be changed remotely.");
    }
    private string Named(ushort n) => DeviceAt(n)?.ToString() ?? KnxAddress.Individual(n);
    /// <summary>The device for whoever is asked. One without a name is called what its product is called.</summary>
    private BusPart PartOf(ushort n, string what) => new(n, false, Named(n)[KnxAddress.Individual(n).Length..].Trim(), what);
}

/// <summary>What a telegram is for.</summary>
public enum TelegramKind { Write, Read, Answer, Other }

[Doc("Telegram on the bus.")]
internal sealed class TelegramApi(ValueReader values, Heard heard) : ApiObject(values.Scope)
{
    internal Heard Heard => heard;
    private Telegram T => heard.Telegram;
    private (object? Value, string Text)? _value;
    private (object? Value, string Text) Content => _value ??= values.ValueOf(T);
    public override string ToString() => $"{heard.Time.ToLocalTime():HH:mm:ss.fff} {Source} → {Destination} {Kind.ToString().ToLowerInvariant()} {Text}".TrimEnd();
    internal override string Label => ToString();

    [Doc("Time of the telegram.")]
    public DateTime Time => heard.Time;
    [Doc("Service: write, read or answer (response) of a group value; other for all other telegrams.")]
    public TelegramKind Kind => KindOf(T);
    internal static TelegramKind KindOf(Telegram t) => !t.IsGroupValue ? TelegramKind.Other : t.Service switch { Service.GroupValueRead => TelegramKind.Read, Service.GroupValueResponse => TelegramKind.Answer, _ => TelegramKind.Write };
    [Doc("Individual address of the sender.")]
    public string Source => KnxAddress.Individual(T.Source);
    [Doc("Destination: group address or individual address, \"all\" for a broadcast.")]
    public string Destination => T.IsBroadcast ? "all" : T.IsGroup ? Scope.Text(T.Destination) : KnxAddress.Individual(T.Destination);
    [Doc("Value according to the datapoint type of the group address, or null.", Type = "boolean | number | string | null")]
    public object? Value => Content.Value;
    [Doc("Formatted value, for example \"21.5 °C\". For other telegrams the name of the service.")]
    public string Text => T.IsGroupValue ? Content.Text : T.Text;
    [Doc("Transport and application layer (TPDU) as hexadecimal digits.")]
    public string Raw => T.Raw;
    [Doc("True if the telegram was sent with KNX Data Secure.")]
    public bool IsSecure => T.IsSecure;
    [Doc("True if the telegram was sent by this program.")]
    public bool IsOwn => T.IsOwn;
    [Doc("Device of the sender in the project, or null.")]
    public DeviceApi? Device => values.DeviceAt(T.Source);
    [Doc("Destination group address in the project, or null.")]
    public GroupAddressApi? Address => T.IsGroup ? values.GroupAt(T.Destination) : null;
}
