using System.Globalization;
using System.Xml.Linq;
using SixSeven.Bus;

namespace SixSeven.Core;

/// <summary>What of a device is loaded.</summary>
public enum DownloadKind
{
    /// <summary>The program with its parameters and the group addresses.</summary>
    Full,
    Parameters,
    Groups,
    ParametersAndGroups,
}

/// <summary>
/// The steps that load a device. For System B they are those of its mask version in the data of KNX, with what the
/// program adds to them; for System 7 and BCU 2 the program has all of them; BCU 1 has those of its mask version only.
/// Couplers go like System B, and get a filter table instead of tables of group objects.
/// </summary>
public sealed class DownloadPlan
{
    private static readonly string[] Tables = ["", "the group addresses", "the links", "the group objects"];
    private readonly List<LoadStep> _steps = [];

    private DownloadPlan(DeviceImage image, XElement set, DownloadKind kind, LoaderOptions options) => (Image, _set, Kind, Options) = (image, set, kind, options);

    /// <summary>The procedures and features of the mask version that go with the program.</summary>
    private readonly XElement _set;

    public DeviceImage Image { get; }
    /// <summary>What is loaded: a full download where there is no other.</summary>
    public DownloadKind Kind { get; }
    public LoaderOptions Options { get; }
    public IReadOnlyList<LoadStep> Steps => _steps;
    /// <summary>The computed filter table when this device is a line or area coupler, null otherwise.</summary>
    public FilterTable? Filter { get; private set; }
    /// <summary>What the device has to have afterwards, for comparing.</summary>
    public IReadOnlyList<LoadPart> Parts => _parts ??= [.. FindParts(), // The key cannot be read.
        .. (Ip ?? []).Where(s => s.Property != IpSetting.BackboneKey).Select(s => new LoadPart(s.Name, null, s.Property, 0, s.Data) { Kind = IpSetting.Parameters, Setting = s })];
    private IReadOnlyList<LoadPart>? _parts;

    /// <summary>The steps for a device of the project.</summary>
    /// <exception cref="DownloadException">Such a device cannot be loaded, with the reason.</exception>
    public static DownloadPlan Of(KnxProject file, XElement device, DownloadKind kind = DownloadKind.Full) =>
        Of(file, new DeviceImage(file, device), kind, FilterTable.IsCoupler(file, device) ? FilterTable.Of(file, device) : null);

    /// <param name="filter">What a coupler lets through; without it the coupler would let nothing through, so it has to be told.</param>
    public static DownloadPlan Of(KnxProject file, DeviceImage image, DownloadKind kind, FilterTable? filter)
    {
        // What such a program does to the device is known to nobody else, and half of the settings may be in its own data.
        if (image.Program.HasDownloadPlugin) throw new DownloadException("This device can only be loaded with ETS: it requires a plug-in of the manufacturer.");
        var (set, isCoupler) = (SetOf(image.MaskVersion, image.Mask, image.Program.Xml), IsCoupler(image.Mask));
        // Only System B and couplers have procedures for a part, and not all couplers have all of them.
        if (image.Model != "SystemB" && !isCoupler || !HasOwnPart(image, kind) || isCoupler && !IsOwn(image) && Procedure(set, "Load", NameOf(kind)) == null) kind = DownloadKind.Full;
        var options = OptionsOf(file, set, image.Mask) with { HasExtendedMemory = image.HasExtendedMemory, Version = image.Version };
        // The old way of loading a coupler knows no load state that would tell whether it has the rest.
        var plan = new DownloadPlan(image, set, kind, options with { IsPartial = kind != DownloadKind.Full && (!isCoupler || options.FilterObject != null) }) { Filter = isCoupler ? filter : null };
        switch (image.Model)
        {
            case var _ when isCoupler: plan.Merge("Load"); break;
            case "SystemB": plan.Merge("Load"); break;
            case "BimM112" or "Bcu2" when Read(image.Program.Xml, "LoadProcedureStyle") == "ProductProcedure": plan.TakeOwn(); Rename(plan._steps); break;
            case "Bcu1" when image.Mask < 0x100 && Read(image.Program.Xml, "LoadProcedureStyle") is null or "DefaultProcedure": plan.Direct(); break;
            default: throw new DownloadException($"Loading devices with mask version {image.Mask:X4} ({Read(image.MaskVersion, "Name")}) is not supported yet.");
        }
        plan.AddIp();
        return plan;
    }

    /// <summary>The IP settings of the project, for a device that has some. The group addresses alone go without them.</summary>
    public IReadOnlyList<IpSetting>? Ip { get; private set; }

    /// <summary>They come last: with another IP address the device may not be reached any more in the same way.</summary>
    private void AddIp()
    {
        if (Kind == DownloadKind.Groups || (Ip = Image.IpSettings) == null) return;
        var at = _steps.FindIndex(s => s is RestartStep);
        if (at < 0) at = _steps.FindLastIndex(s => s is DisconnectStep);
        if (at < 0) { at = _steps.Count; _steps.Add(new DisconnectStep()); }
        _steps.Insert(at, new IpStep(Ip));
    }

    /// <summary>Line and area couplers, and IP routers of the older kind.</summary>
    private static bool IsCoupler(ushort mask) => mask >> 8 == 9 || mask == 0x2920;

    /// <summary>What the master data have for a mask version. The couplers 0912 and 091A have it twice, and the program tells by which one it is loaded.</summary>
    private static XElement SetOf(XElement mask, ushort version, XElement program)
    {
        var all = mask.Elements().Where(e => e.Name.LocalName == "HawkConfigurationData").ToList();
        if (all.Count < 2) return mask;
        var options = program.Elements().FirstOrDefault(e => e.Name.LocalName == "Static")?.Elements().FirstOrDefault(e => e.Name.LocalName == "Options");
        var isOld = version >> 8 == 9 && (options == null || !Is(options, "LineCoupler0912NewProgrammingStyle"));
        return all.Find(e => Is(e, "LegacyVersion") == isOld) ?? all[0];
    }

    /// <summary>The steps that take the program out of a device again.</summary>
    public static (IReadOnlyList<LoadStep> Steps, LoaderOptions Options) Unload(KnxProject file, XElement device)
    {
        var program = file.ProgramOf(device)?.Xml;
        var id = Read(program, "MaskVersion") ?? throw new DownloadException("The application program of the device is missing in the project.");
        var mask = file.FindMaster(id) ?? throw new DownloadException($"{id} is missing in the master data of the project.");
        var version = ushort.Parse(Read(mask, "MaskVersion")!, CultureInfo.InvariantCulture);
        var set = SetOf(mask, version, program!);
        var options = OptionsOf(file, set, version);
        var model = Read(mask, "ManagementModel");
        if (!(model is "SystemB" or "BimM112" or "Bcu2" or "Bcu1") || Procedure(set, "Unload", "all") is not { } procedure)
            throw new DownloadException($"Unloading devices with mask version {options.Mask:X4} is not supported yet.");
        if (IsCoupler(version))
        {
            // It gets the usual settings before, and the program may have steps for that too.
            var plan = new DownloadPlan(new DeviceImage(file, device), set, DownloadKind.Full, options);
            plan.Merge("Unload");
            return (plan.Steps, options);
        }
        var steps = new List<LoadStep>();
        foreach (var e in procedure.Elements())
            switch (e.Name.LocalName)
            {
                case "LdCtrlConnect": steps.Add(new ConnectStep()); break;
                // Not every device has all the parts.
                case "LdCtrlUnload" when Number(e, "ObjType") is > 0 and var kind: steps.Add(new MachineStep(0, LoadEvent.Unload, []) { Kind = (ushort)kind, Occurrence = (int)Number(e, "Occurrence") + 1, IsOptional = true, Name = $"object type {kind}" }); break;
                case "LdCtrlUnload": var n = (byte)Number(e, "LsmIdx"); steps.Add(new MachineStep(n, LoadEvent.Unload, []) { IsOptional = n > 3 }); break;
                case "LdCtrlDelay": steps.Add(new DelayStep(Time(e))); break;
                case "LdCtrlDisconnect": steps.Add(new DisconnectStep()); break;
                case "LdCtrlMapError" or "LdCtrlSetControlVariable": break;
                // BCU 1 is told in its memory that it has no program.
                case "LdCtrlWriteMem" when Inline(e) is { } data: steps.Add(new MemoryStep(null, Number(e, "Address"), data, Is(e, "Verify"), "its state")); break;
                case var other: throw new DownloadException($"Step {other} of the load procedure is not supported yet.");
            }
        if (Read(mask, "ManagementModel") != "SystemB") Rename(steps);
        return (steps, options);
    }

    /// <summary>In the older systems the group objects belong to the program, and behind it is another.</summary>
    private static void Rename(List<LoadStep> steps)
    {
        for (var i = 0; i < steps.Count; i++) if (steps[i] is MachineStep { Machine: >= 3 } m) steps[i] = m with { Name = m.Machine == 3 ? "the program" : "the second program" };
    }

    private static LoaderOptions OptionsOf(KnxProject file, XElement mask, ushort version)
    {
        string? Feature(string name) => Read(mask.Descendants().FirstOrDefault(e => e.Name.LocalName == "Feature" && Read(e, "Name") == name), "Value");
        // A coupler of the new kind has a router object for each side, and the table is in that of the lower side.
        int? table = version == 0x2920 ? 2 : IsCoupler(version) && Feature("PropertyMappedLsms") == "1" ? 1 : null;
        var key = file.Data.Descendants(file.Ns + "Installation").Select(i => Read(i, "BCUKey")).OfType<string>().FirstOrDefault();
        return new(version) { Key = uint.TryParse(key, CultureInfo.InvariantCulture, out var k) && k != uint.MaxValue ? k : null, IsMemoryMapped = Feature("PropertyMappedLsms") == "0", CanVerify = Feature("VerifyMode") == "1", FilterObject = table, LastLevel = int.TryParse(Feature("AuthorizeLevels"), CultureInfo.InvariantCulture, out var levels) && levels > 0 ? levels - 1 : 15 };
    }

    private static string? Read(XElement? e, string name) => (string?)e?.Attribute(name);
    private static uint Number(XElement e, string name) => Read(e, name) is not { Length: > 0 } s ? 0 : uint.TryParse(s, CultureInfo.InvariantCulture, out var n) ? n : throw new DownloadException($"{e.Name.LocalName}: {name}=“{s}” is not valid.");
    private static bool Is(XElement e, string name) => Read(e, name) is "true" or "1";
    private static byte[]? Inline(XElement e, string name = "InlineData") => Read(e, name) is { Length: > 0 } s ? Convert.FromHexString(s) : null;
    private static TimeSpan Time(XElement e) => TimeSpan.FromMilliseconds(Number(e, "MilliSeconds") + Number(e, "DelayTime"));
    private static XElement? Procedure(XElement mask, string type, string part) => mask.Descendants().FirstOrDefault(e => e.Name.LocalName == "Procedure" && Read(e, "ProcedureType") == type && Read(e, "ProcedureSubType") == part);

    // ------------------------------------------------------------ System B and couplers

    private static string NameOf(DownloadKind kind) => kind switch { DownloadKind.Full => "all", DownloadKind.Parameters => "par", DownloadKind.Groups => "grp", _ => "par,grp" };

    private void Merge(string type)
    {
        _isUnloading = type == "Unload";
        _isOwn = IsOwn(Image) && !_isUnloading;
        if (_isOwn)
        {
            var told = new HashSet<(uint, uint)>();
            foreach (var e in Own()) Add(e, told);
            StayWhereItIs();
            AddProperties();
            return;
        }
        var part = NameOf(Kind);
        // A program of two parts has a fifth machine.
        if (Kind == DownloadKind.Full && !IsCoupler(Image.Mask) && !Image.Parts.Any(p => p.Machine == 5)) part = "ap1";
        var procedure = Procedure(_set, type, part) ?? throw new DownloadException($"Load procedure “{part}” for {Image.MaskId} is missing in the master data.");
        var own = Read(Image.Program.Xml, "LoadProcedureStyle") switch
        {
            "MergedProcedure" => Image.Static.Elements().Where(e => e.Name.LocalName == "LoadProcedures").Elements().ToLookup(e => Read(e, "MergeId") ?? ""),
            null or "DefaultProcedure" => Enumerable.Empty<XElement>().ToLookup(e => ""),
            // Its own steps are for loading.
            _ when _isUnloading => Enumerable.Empty<XElement>().ToLookup(e => ""),
            var other => throw new DownloadException($"Load procedure style {other} is not supported for this system."),
        };
        var kept = new HashSet<(uint, uint)>();
        foreach (var e in procedure.Elements())
        {
            if (e.Name.LocalName != "LdCtrlMerge") { Add(e, kept); continue; }
            foreach (var s in Chosen(own[Read(e, "MergeId") ?? ""].Elements())) Add(s, kept);
        }
        if (_isUnloading) return;
        if (IsCoupler(Image.Mask) && Kind == DownloadKind.Full) FindForgotten();
        AddProperties();
    }

    private void FindForgotten()
    {
        if (Image.Parts.FirstOrDefault(p => !p.IsEmpty && !_written.Contains(p)) is { } forgotten) throw new DownloadException($"The application program does not define how {forgotten.Id} is loaded.");
    }

    // ------------------------------------------------------------ couplers

    private const ushort Router = 6;
    private const byte HopCount = 61, FilterTableUse = 67;
    /// <summary>The usual settings are written, and not those of the project.</summary>
    private bool _isUnloading;
    /// <summary>The coupler has forgotten all group addresses, so that only those have to be written that it lets through.</summary>
    private bool _isCleared;
    private LoadPart? _table;

    /// <summary>A repeater has no filter table, and a program may do without.</summary>
    private bool HasTable => Filter != null && !Image.Properties.Any(p => p is { Kind: Router, Property: FilterTableUse } && p.Data.All(b => b == 0));

    /// <summary>The filter table, or what of it has something in it.</summary>
    private IEnumerable<(uint Address, byte[] Data)> FilterRanges(uint size)
    {
        if (!HasTable) yield break;
        var bits = Filter!.Bits.AsMemory(0, (int)Math.Min(size, FilterTable.Size));
        if (!_isCleared) { yield return (0, bits.ToArray()); yield break; }
        // A few empty bytes between others are not worth telegrams of their own.
        const int few = 12;
        for (var at = 0; at < bits.Length; at++)
        {
            if (bits.Span[at] == 0) continue;
            var (begin, last) = (at, at);
            for (; at < bits.Length && at - last <= few; at++) if (bits.Span[at] != 0) last = at;
            at = last;
            yield return ((uint)begin, bits[begin..(last + 1)].ToArray());
        }
    }

    /// <summary>The filter table, as the device has it afterwards.</summary>
    private void Remember(uint size, LoadPart where) => _table = !HasTable ? null : where with { Data = Filter!.Bits[..(int)Math.Min(size, FilterTable.Size)] };

    /// <summary>Whether the program has all the steps itself, and needs none of the master data.</summary>
    private static bool IsOwn(DeviceImage image) => Read(image.Program.Xml, "LoadProcedureStyle") == "ProductProcedure";
    private bool _isOwn;

    private static string[] Marks(DownloadKind kind) => kind switch { DownloadKind.Full => ["full"], DownloadKind.Parameters => ["par"], DownloadKind.Groups => ["grp"], _ => ["par", "grp"] };

    /// <summary>Whether a program with all the steps has some for this part of a download.</summary>
    private static bool HasOwnPart(DeviceImage image, DownloadKind kind)
    {
        if (!IsOwn(image)) return true;
        var all = image.Static.Elements().Where(e => e.Name.LocalName == "LoadProcedures").Descendants().Select(e => Read(e, "AppliesTo")).OfType<string>().SelectMany(a => a.Split(',', ' ')).ToHashSet();
        return Marks(kind).All(all.Contains);
    }

    /// <summary>The steps that count for this download and with these parameters.</summary>
    private IEnumerable<XElement> Chosen(IEnumerable<XElement> steps)
    {
        foreach (var e in steps)
            if (e.Name.LocalName != "choose")
            {
                if (Read(e, "AppliesTo") is null or "auto" || Read(e, "AppliesTo")!.Split(',', ' ') is var to && (to.Contains("all") || Marks(Kind).Any(to.Contains))) yield return e;
            }
            else
            {
                var value = Image.ValueOf(Read(e, "ParamRefId") ?? "");
                var whens = e.Elements().Where(w => w.Name.LocalName == "when").ToList();
                var active = whens.Where(w => Read(w, "test") is { Length: > 0 } test && DynamicPart.Matches(test, value)).ToList();
                if (active.Count == 0) active = whens.FindAll(w => Read(w, "test") is null or "" && Is(w, "default"));
                foreach (var s in Chosen(active.Elements())) yield return s;
            }
    }

    private IEnumerable<XElement> Own() => Chosen(Image.Static.Elements().Where(e => e.Name.LocalName == "LoadProcedures").Elements().Elements());

    /// <summary>The parameters alone may be loaded only when the memory of the device stays where it is. The master data see to it, but not every program.</summary>
    private void StayWhereItIs()
    {
        if (Kind is not (DownloadKind.Parameters or DownloadKind.ParametersAndGroups)) return;
        var room = _steps.FindIndex(s => s is MachineStep { Machine: 4, Event: LoadEvent.Additional });
        if (room < 0) return;
        _steps.Insert(room + 1, new ComparePropertyStep(4, 7, 1, null));
        _steps.Insert(_steps.FindIndex(s => s is ConnectStep) + 1, new KeepStep(4, 7, 1, 1));
    }

    /// <summary>Whether the program uses a load state machine at all.</summary>
    private bool Uses(uint machine) => machine is >= 1 and <= 4 || Image.Parts.Any(p => p.Machine == machine);

    private void Add(XElement e, HashSet<(uint, uint)> kept)
    {
        var errors = e.Elements().Where(c => c.Name.LocalName == "OnError").Select(c => (Cause: Read(c, "Cause"), Text: MessageOf(Read(c, "MessageRef")), IsIgnored: Is(c, "Ignore"))).ToList();
        var missing = errors.Find(c => c.Cause == "ResourceNotFound");
        var message = errors.Find(c => c.Text != null && c.Cause != "ResourceNotFound").Text ?? missing.Text;
        void Step(LoadStep s) => _steps.Add(s with { Message = message, Missing = missing.Text, IsOptional = s.IsOptional || missing.IsIgnored });
        // The device itself is the first of its objects.
        ushort? type = Number(e, "ObjType") is > 0 and var o ? (ushort)o : null;
        // The first one of a kind has the number 0 in the files.
        void Place(LoadStep s) => Step(s with { Kind = type, Occurrence = (int)Number(e, "Occurrence") + 1 });
        void Machine(LoadEvent what, params byte[] data) => Place(new MachineStep(0, what, data) { Name = type == Router ? "the filter table" : $"object type {type}" });
        // The new couplers have a load state for the device as a whole.
        bool IsTold(uint machine) => Uses(machine) || machine == 0 && IsCoupler(Image.Mask) && Read(e, "LsmIdx") != null;
        static byte[] Room(uint size, byte mode, byte fill) => [0x0B, (byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size, mode, fill];
        byte Byte(string name) => (byte)Number(e, name);
        var start = (int)Math.Max(1, Number(e, "StartElement"));
        uint machine = Number(e, "LsmIdx"), index = Number(e, "ObjIdx");
        switch (e.Name.LocalName)
        {
            case "LdCtrlConnect": Step(new ConnectStep()); break;
            case "LdCtrlDisconnect": Step(new DisconnectStep()); break;
            case "LdCtrlRestart": Step(new RestartStep()); break;
            case "LdCtrlDelay": Step(new DelayStep(Time(e))); break;
            // It tells which parts a device may be without; that is known here.
            case "LdCtrlMapError" or "LdCtrlSetControlVariable": break;
            case "LdCtrlProgressText": if (MessageOf(Read(e, "MessageRef")) is { } note) Step(new NoteStep(note)); break;
            // How long an element is: a device would tell it when asked.
            case "LdCtrlDeclarePropDesc": if (Read(e, "PropType") is { } t && t.StartsWith("PDT_GENERIC_", StringComparison.Ordinal)) _sizes[(type, index, Number(e, "PropId"))] = int.Parse(t[12..], CultureInfo.InvariantCulture); break;
            case "LdCtrlUnload" when type != null: Machine(LoadEvent.Unload); break;
            case "LdCtrlLoad" when type != null: Machine(LoadEvent.Load); break;
            case "LdCtrlLoadCompleted" when type != null: Machine(LoadEvent.Completed); break;
            case "LdCtrlRelSegment" when type != null:
                Machine(LoadEvent.Additional, Room(Number(e, "Size"), Byte("Mode"), Byte("Fill")));
                if (type == Router && _isCleared) Step(new ClearFilterStep { IsAgain = true });
                break;
            case "LdCtrlMasterReset":
                Step(new ResetStep(Byte("EraseCode"), Byte("ChannelNumber")));
                // It may have lost its program with that, whatever it had before.
                if (Byte("EraseCode") == BusDevice.ConfirmedRestart) break;
                _isReset = true;
                _fills.Clear();
                break;
            case "LdCtrlClearLCFilterTable" when Is(e, "UseFunctionProp"):
                Step(new ClearFilterStep());
                _isCleared = true;
                break;
            // Those without this function get the whole table, also where it is empty.
            case "LdCtrlClearLCFilterTable": break;
            case "LdCtrlWriteRelMem" when type == Router && Read(e, "InlineData") == null:
                foreach (var r in FilterRanges(Number(e, "Size"))) Place(new MemoryStep(0, Number(e, "Offset") + r.Address, r.Data, Is(e, "Verify"), "the filter table"));
                Remember(Number(e, "Size"), new("the filter table", 0, 0, Number(e, "Offset"), []) { Kind = type, Occurrence = (int)Number(e, "Occurrence") + 1 });
                break;
            case "LdCtrlWriteRelMem" when type != null && Inline(e) is { } bytes: Place(new MemoryStep(0, Number(e, "Offset"), bytes, Is(e, "Verify"), "the program")); break;
            case "LdCtrlWriteMem" when Read(e, "AddressSpace") == "LcFilter" && Read(e, "InlineData") == null:
                foreach (var r in FilterRanges(Number(e, "Size"))) Step(new RouterMemoryStep(true, (ushort)(Number(e, "Address") + r.Address), r.Data, Is(e, "Verify"), "the filter table"));
                Remember(Number(e, "Size"), new("the filter table", null, 0, Number(e, "Address"), []) { IsRouterFilter = true });
                break;
            case "LdCtrlWriteMem" when Read(e, "AddressSpace") is "LcFilter" or "LcSlave" && Inline(e) is { } bytes: Step(new RouterMemoryStep(Read(e, "AddressSpace") == "LcFilter", (ushort)Number(e, "Address"), bytes, Is(e, "Verify"), "its state")); break;
            case "LdCtrlUnload": Step(new MachineStep((byte)machine, LoadEvent.Unload, []) { IsOptional = !IsTold(machine) }); break;
            case "LdCtrlLoad" when IsTold(machine): Step(new MachineStep((byte)machine, LoadEvent.Load, [])); break;
            case "LdCtrlLoadCompleted" when IsTold(machine): Step(new MachineStep((byte)machine, LoadEvent.Completed, [])); break;
            case "LdCtrlRelSegment":
                // How much the tables need is not known to the manufacturer.
                var size = machine <= 3 ? TableRoom((int)machine, Number(e, "Size")) : PartOf(machine) is var p && p.Data.Length <= Number(e, "Size") ? Number(e, "Size")
                    : throw new DownloadException($"The application program allocates {Number(e, "Size")} bytes for {p.Data.Length} bytes of data.");
                _rooms[machine] = size;
                Step(new MachineStep((byte)machine, LoadEvent.Additional, Room(size, Byte("Mode"), Byte("Fill"))));
                // What the device has is gone then, also what belongs to the program.
                if (machine > 3 && Byte("Mode") != 0) _fills[machine] = Byte("Fill");
                break;
            case "LdCtrlWriteRelMem" when Inline(e) is { } bytes:
                // Some do this when the project has errors, so that the download breaks off. That is better done before the device is changed.
                if (Number(e, "Offset") + bytes.Length > _rooms.GetValueOrDefault(index)) throw new DownloadException(message ?? $"The application program writes outside of the memory of part {index} (offset {Number(e, "Offset")}).");
                Step(new MemoryStep((byte)index, Number(e, "Offset"), bytes, Is(e, "Verify"), "the program"));
                break;
            case "LdCtrlWriteMem" when Inline(e) is { } bytes: Step(new MemoryStep(null, Number(e, "Address"), Number(e, "Size") is > 0 and var n && n < bytes.Length ? bytes[..(int)n] : bytes, Is(e, "Verify"), "its state")); break;
            case "LdCtrlWriteMem" when IsCoupler(Image.Mask): WriteImage(e); break;
            case "LdCtrlWriteRelMem" when index <= 3: Step(new MemoryStep((byte)index, Number(e, "Offset"), Image.Table((int)index), Is(e, "Verify"), Tables[index])); break;
            case "LdCtrlWriteRelMem":
                byte? fill = _fills.TryGetValue(index, out var f) ? f : null;
                var before = _steps.OfType<MemoryStep>().Where(s => s.Object == index).ToList();
                foreach (var r in Ranges(PartOf(index), Number(e, "Offset"), Number(e, "Size"), Kind == DownloadKind.Full, fill))
                    Step(new MemoryStep((byte)index, r.Address, r.Data, Is(e, "Verify"), r.IsProgram ? "the program" : "the parameters")
                    {
                        IsProgram = r.IsProgram && fill == null && !_isReset,
                        Fill = before.Any(s => s.Address < r.Address + r.Data.Length && r.Address < s.Address + s.Data.Length) ? null : fill
                    });
                break;
            // The version of the program has only a place in the master data.
            case "LdCtrlWriteProp" when Number(e, "PropId") == 13 && type == null && index is 4 or 5 && Uses(index): Step(new PropertyStep((byte)index, 13, start, Image.Version, Is(e, "Verify"))); break;
            case "LdCtrlWriteProp" when type != null || HasObject(index):
                // Without data there is nothing to write: the program leaves it to the device.
                if (DataOf(e, type, index, start) is { Length: > 0 } value)
                    Place(new PropertyStep((byte)index, Byte("PropId"), start, value, Is(e, "Verify")) { Count = SizeOf(e, type, index) is { } one ? Math.Clamp(value.Length / one, 1, CountOf(e)) : CountOf(e) });
                break;
            case "LdCtrlInvokeFunctionProp" when type != null || HasObject(index): Place(new FunctionStep((byte)index, Byte("PropId"), Inline(e) ?? [])); break;
            case "LdCtrlLoadImageProp" when type != null: Place(new KeepStep(0, Byte("PropId"), start, (int)Math.Max(1, Number(e, "Count")))); break;
            case "LdCtrlLoadImageProp" when Uses(index):
                kept.Add((index, Number(e, "PropId")));
                Step(new KeepStep((byte)index, Byte("PropId"), start, (int)Math.Max(1, Number(e, "Count"))));
                break;
            case "LdCtrlCompareProp" when type == null && kept.Contains((index, Number(e, "PropId"))): Step(new ComparePropertyStep((byte)index, Byte("PropId"), start, null)); break;
            case "LdCtrlCompareProp" when type != null || HasObject(index):
                if (DataOf(e, type, index, start) is not { Length: > 0 } wanted) break;
                var patience = TimeSpan.FromMilliseconds(Number(e, "TimeOut"));
                Place(new ComparePropertyStep((byte)index, Byte("PropId"), start, wanted, Inline(e, "Mask"))
                {
                    Count = (int)Math.Max(1, Number(e, "Count")), IsInverted = Is(e, "Invert"), Pause = TimeSpan.FromMilliseconds(Math.Max(100, Number(e, "RetryInterval"))),
                    // The time is told, but not its unit. Waiting longer than a program wants does no harm.
                    Patience = patience == TimeSpan.Zero || patience > Enough ? patience : Enough,
                });
                break;
            case "LdCtrlCompareMem": CompareMemory(e, message); break;
            case "LdCtrlLoad" or "LdCtrlLoadCompleted" or "LdCtrlWriteProp" or "LdCtrlLoadImageProp" or "LdCtrlCompareProp" or "LdCtrlInvokeFunctionProp": break;
            case var other: throw new DownloadException($"Step {other} of the application program is not supported yet.");
        }
    }

    private static readonly TimeSpan Enough = TimeSpan.FromSeconds(30);
    private readonly Dictionary<(ushort?, uint, uint), int> _sizes = [];
    private readonly Dictionary<uint, uint> _rooms = [];

    /// <summary>Whether a device with this program has an object: those behind the load state machines are its own.</summary>
    private bool HasObject(uint index) => index is 0 or > 5 || Uses(index);

    /// <summary>The room for a table. In the master data there is only a number that stands for it, but a program with all the steps means what it says.</summary>
    private uint TableRoom(int table, uint told)
    {
        var needed = (uint)Image.Table(table).Length;
        // Some programs count only the group objects outside their modules here, so that table may be larger. A device without the room says so.
        return !_isOwn ? needed : needed <= told ? told : table == 3 ? needed : throw new DownloadException($"Not enough memory for {Tables[table]}: {needed} bytes required, {told} available.");
    }

    private static bool IsFor(ImageProperty p, ushort? type, uint index, XElement e) => p.Property == Number(e, "PropId") && p.Kind == type && (type != null ? p.Occurrence == Number(e, "Occurrence") + 1 : p.Object == index);

    /// <summary>What a step writes or compares: that of a parameter if there is one for this property, or else its own data.</summary>
    private byte[]? DataOf(XElement e, ushort? type, uint index, int start)
    {
        var own = Inline(e);
        // Some programs have more bytes than the property has. ETS leaves out the rest, and a device takes nothing of it at all.
        if (own != null && SizeOf(e, type, index) * CountOf(e) is { } room && own.Length > room) own = own[..room];
        // An area coupler is one step nearer to the backbone, and what it sends there needs one step less.
        if (type == Router && Number(e, "PropId") == HopCount && own is [0, 5] && Filter is { } f && (f.CouplerAddress & 0xFFF) == 0) own = [0, 4];
        if (_isUnloading || Image.Properties.FirstOrDefault(p => IsFor(p, type, index, e)) is not { } from) return own;
        _used.Add(from);
        if (from.Mask != null && start == 1 && !_sizes.ContainsKey((type, index, Number(e, "PropId")))) return from.Over(own);
        if (!_sizes.TryGetValue((type, index, Number(e, "PropId")), out var size)) return start == 1 && (own == null || own.Length == from.Data.Length) ? from.Data : own ?? throw new DownloadException($"The application program does not define how {from.Name} is written to its property.");
        // Several steps share it, an element each.
        var data = from.Data.Skip((start - 1) * size).Take((int)Math.Max(1, Number(e, "Count")) * size).ToArray();
        if (data.Length % size != 0) Array.Resize(ref data, (data.Length / size + 1) * size);
        return data;
    }

    private static int CountOf(XElement e) => (int)Math.Max(1, Number(e, "Count"));

    /// <summary>How many bytes an element of the property has that a step is about. For its own properties the program tells it.</summary>
    private int? SizeOf(XElement e, ushort? type, uint index) =>
        _sizes.TryGetValue((type, index, Number(e, "PropId")), out var told) ? told : Image.SizeOf(type ?? (index == 0 ? (ushort)0 : null), Number(e, "PropId"));

    /// <summary>Whether the program has a step for a property that a parameter is in.</summary>
    private bool HasStep(ImageProperty p) => Image.Static.Elements().Where(e => e.Name.LocalName == "LoadProcedures").Descendants()
        .Any(e => e.Name.LocalName is "LdCtrlWriteProp" or "LdCtrlCompareProp" && IsFor(p, Number(e, "ObjType") is > 0 and var o ? (ushort)o : null, Number(e, "ObjIdx"), e));

    /// <summary>The properties that some step has written already.</summary>
    private readonly HashSet<ImageProperty> _used = new(ReferenceEqualityComparer.Instance);

    /// <summary>What the device has put everywhere in a part of the program as it made the room for it.</summary>
    private readonly Dictionary<uint, byte> _fills = [];
    /// <summary>The device was put back to an earlier state before that.</summary>
    private bool _isReset;

    private void CompareMemory(XElement e, string? message)
    {
        var data = Inline(e) ?? [];
        // It may have more data than it means.
        if (Number(e, "Size") is > 0 and var size && size < data.Length) data = data[..(int)size];
        _steps.Add(new CompareMemoryStep(Number(e, "Address"), data, Inline(e, "Mask")) { Message = message });
    }

    private string? MessageOf(string? id) => id == null ? null : Read(Image.Program.Xml.Descendants().FirstOrDefault(m => m.Name.LocalName == "Message" && Read(m, "Id") == id), "Text");
    private ImagePart PartOf(uint machine) => Image.Parts.FirstOrDefault(p => p.IsRelative && p.Machine == machine) ?? throw new DownloadException($"The application program has no data for part {machine}.");

    /// <summary>What is told of a piece of memory, as ranges without gaps.</summary>
    /// <param name="isAll">False for the parameters only.</param>
    /// <param name="fill">What the device has where nothing is told.</param>
    private static IEnumerable<(uint Address, byte[] Data, bool IsProgram)> Ranges(ImagePart part, uint from, uint size, bool isAll, byte? fill = null)
    {
        // A few bytes between the parameters are not worth telegrams of their own.
        const int few = 12;
        var end = (int)Math.Min(part.Data.Length, from + (long)size);
        for (var at = (int)from; at < end;)
        {
            if (!part.Known[at] || !isAll && !part.IsParameter[at]) { at++; continue; }
            var (begin, isParameter) = (at, part.IsParameter[at]);
            int last = at;
            for (; at < end && (part.Known[at] || fill != null && at - last <= few); at++)
                if (part.Known[at] && part.IsParameter[at] == isParameter) last = at; else if (part.Known[at] && !isParameter || at - last > few) break;
            at = last + 1;
            var data = part.Data[begin..at];
            for (var i = begin; i < at; i++) if (!part.Known[i]) data[i - begin] = fill!.Value;
            yield return ((uint)begin, data, !isParameter);
        }
    }

    /// <summary>What has to be in properties, and what tells whether it is the device that the program is for.</summary>
    private void AddProperties()
    {
        if (Kind == DownloadKind.Groups) return;
        var all = Image.Properties.Where(p => p.Data.Length > 0 && !_used.Contains(p) && !HasStep(p)).ToList();
        _steps.InsertRange(_steps.FindIndex(s => s is ConnectStep) + 1, all.Where(p => p.IsCheck).Select(p => new ComparePropertyStep(p.Object, p.Property, 1, p.Data, p.Mask) { Kind = p.Kind, Occurrence = p.Occurrence }));
        var end = _steps.FindIndex(s => s is MachineStep { Event: LoadEvent.Completed });
        _steps.InsertRange(end < 0 ? _steps.Count : end, all.Where(p => !p.IsCheck).Select(p => new PropertyStep(p.Object, p.Property, 1, p.Data, true) { Kind = p.Kind, Occurrence = p.Occurrence }));
    }

    // ------------------------------------------------------------ System 7: the program has all the steps

    private void TakeOwn()
    {
        var (rooms, loading, kept) = (new Dictionary<uint, List<(uint Address, uint Size, uint Memory)>>(), new HashSet<uint>(), new HashSet<(uint, uint)>());
        var written = new HashSet<ImagePart>();
        foreach (var e in Own())
        {
            var name = e.Name.LocalName;
            var machine = Number(e, "LsmIdx");
            static byte[] Words(params uint[] all) => [.. all.SelectMany(w => new[] { (byte)(w >> 8), (byte)w })];
            void More(byte type, byte[] fields) { if (loading.Contains(machine)) _steps.Add(new MachineStep((byte)machine, LoadEvent.Additional, [type, .. fields, .. new byte[Math.Max(0, 8 - fields.Length)]])); }
            // Some name a machine that was never begun, which was for other devices.
            switch (name)
            {
                case "LdCtrlLoad": if (machine <= 4 && _steps.LastOrDefault() is not RestartStep) { loading.Add(machine); _steps.Add(new MachineStep((byte)machine, LoadEvent.Load, [])); } break;
                case "LdCtrlAbsSegment":
                    var (address, size, memory) = (Number(e, "Address"), Number(e, "Size"), Number(e, "MemType"));
                    if (address + size > 0x10000) throw new DownloadException($"The application program allocates {size} bytes at {address:X4}, outside of the memory of the device.");
                    if (!rooms.TryGetValue(machine, out var all)) rooms[machine] = all = [];
                    all.Add((address, size, memory));
                    More((byte)Number(e, "SegType"), [.. Words(address, size), (byte)Number(e, "Access"), (byte)memory, (byte)Number(e, "SegFlags")]);
                    break;
                case "LdCtrlTaskSegment": More(2, [.. Words(Number(e, "Address")), Image.PeiType, .. Image.Version]); break;
                case "LdCtrlTaskPtr": More(3, Words(Number(e, "InitPtr"), Number(e, "SavePtr"), Number(e, "SerialPtr"))); break;
                case "LdCtrlTaskCtrl1": More(4, [.. Words(Number(e, "Address")), (byte)Number(e, "Count")]); break;
                case "LdCtrlTaskCtrl2": More(5, Words(Number(e, "Callback"), Number(e, "Address"), Number(e, "Seg0"), Number(e, "Seg1"))); break;
                case "LdCtrlLoadCompleted" when loading.Contains(machine):
                    foreach (var part in Image.Parts.Where(p => !p.IsRelative && !p.IsEmpty))
                        if (rooms.GetValueOrDefault(machine)?.FindIndex(r => part.Address >= r.Address && part.Address + part.Data.Length <= r.Address + r.Size) is >= 0 and var i)
                        {
                            written.Add(part);
                            // What is in memory that forgets is changed by the device itself.
                            if (rooms[machine][i].Memory == 3) _lasting.Add(part);
                            foreach (var r in Ranges(part, 0, uint.MaxValue, true)) _steps.Add(new MemoryStep(null, part.Address + r.Address, r.Data, true, part.HasTable && r.IsProgram ? "the tables" : r.IsProgram ? "the program" : "the parameters"));
                        }
                    _steps.Add(new MachineStep((byte)machine, LoadEvent.Completed, []));
                    break;
                case "LdCtrlLoadCompleted": break;
                case "LdCtrlCompareMem" or "LdCtrlLoadImageProp" or "LdCtrlCompareProp" or "LdCtrlWriteProp" or "LdCtrlUnload" or "LdCtrlConnect" or "LdCtrlDisconnect" or "LdCtrlRestart" or "LdCtrlDelay" or "LdCtrlMapError"
                    or "LdCtrlWriteMem" or "LdCtrlInvokeFunctionProp" or "LdCtrlProgressText" or "LdCtrlDeclarePropDesc": Add(e, kept); break;
                default: throw new DownloadException($"Step {name} of the application program is not supported yet.");
            }
        }
        if (Image.Parts.FirstOrDefault(p => !p.IsEmpty && !written.Contains(p)) is { } forgotten) throw new DownloadException($"The application program does not define how {forgotten.Id} is loaded.");
        AddProperties();
    }

    private readonly HashSet<ImagePart> _lasting = [];

    // ------------------------------------------------------------ BCU 1: the memory is written directly

    private void Direct()
    {
        var procedure = Procedure(_set, "Load", "all") ?? throw new DownloadException($"The load procedure for {Image.MaskId} is missing in the master data.");
        var kept = new HashSet<(uint, uint)>();
        foreach (var e in procedure.Elements())
        {
            var (address, size) = (Number(e, "Address"), Number(e, "Size"));
            switch (e.Name.LocalName)
            {
                // What the device is told while it is loaded: that its program stops, that it has no group addresses yet.
                case "LdCtrlWriteMem" when Inline(e) is { } data: _steps.Add(new MemoryStep(null, address, data.Length > size && size > 0 ? data[..(int)size] : data, Is(e, "Verify"), "its state")); break;
                case "LdCtrlWriteMem": WriteImage(e); break;
                // It would read what the image does not tell; the image of a program tells all that is written.
                case "LdCtrlLoadImageMem":
                    if (Image.Parts.Where(p => !p.IsRelative).Any(p => Enumerable.Range(0, (int)size).Select(i => address + i).Any(a => a >= p.Address && a < p.Address + p.Data.Length && !p.Known[a - p.Address])))
                        throw new DownloadException($"The load procedure for {Image.MaskId} keeps the data of the device at {address:X4}. This is not supported yet.");
                    break;
                case "LdCtrlCompareMem": CompareMemory(e, null); break;
                default: Add(e, kept); break;
            }
        }
        FindForgotten();
        AddProperties();
    }

    /// <summary>Writes what the program has at an address. The old couplers have two processors, and get it twice.</summary>
    private void WriteImage(XElement e)
    {
        var (address, size, isSlave) = (Number(e, "Address"), Number(e, "Size"), Read(e, "AddressSpace") == "LcSlave");
        foreach (var part in Image.Parts.Where(p => !p.IsRelative && p.Address < address + size && address < p.Address + p.Data.Length))
        {
            _written.Add(part);
            var from = Math.Max(address, part.Address);
            foreach (var r in Ranges(part, from - part.Address, Math.Min(address + size, part.Address + (uint)part.Data.Length) - from, true))
            {
                var (at, name) = (part.Address + r.Address, part.HasTable && r.IsProgram ? "the tables" : r.IsProgram ? "the program" : "the parameters");
                _steps.Add(isSlave ? new RouterMemoryStep(false, (ushort)at, r.Data, Is(e, "Verify"), name) : new MemoryStep(null, at, r.Data, Is(e, "Verify"), name));
                if (!isSlave) _direct.Add(new(name, null, 0, at, r.Data));
            }
        }
    }

    /// <summary>What was written at an address, which BCU 1 and couplers have to have afterwards.</summary>
    private readonly List<LoadPart> _direct = [];
    private readonly HashSet<ImagePart> _written = [];

    // ------------------------------------------------------------ comparing

    /// <summary>A piece with what a coupler lets through, a bit for each group address.</summary>
    internal static bool IsFilter(LoadPart part) => part.IsRouterFilter || part.Name == "the filter table";

    /// <summary>What of the device a piece belongs to.</summary>
    public static DeviceParts PartOf(LoadPart part) => part switch
    {
        { Setting: not null } => DeviceParts.Settings,
        _ when IsFilter(part) => DeviceParts.Groups,
        { Name: "the tables" } => DeviceParts.Groups,
        { Name: "the program" or "the version of the program" } => DeviceParts.Program,
        _ => Array.IndexOf(Tables, part.Name) > 0 ? DeviceParts.Groups : DeviceParts.Parameters,
    };

    /// <summary>The parameters in a piece that is something else in the device, with what they are in the project and there.</summary>
    public IEnumerable<(string Reference, string Wanted, string Got)> Explain(LoadDifference difference)
    {
        var (piece, got) = (difference.Part, difference.Got);
        if (piece.Setting is { } setting && difference.Error == null)
        {
            yield return ($"{char.ToUpperInvariant(setting.Name[0])}{setting.Name[1..]}", setting.Show(setting.Data), setting.Show(got));
            yield break;
        }
        if (difference.Error != null || piece.Property != 0 || piece.IsRouterFilter || piece.Kind != null) yield break;
        foreach (var of in Image.Parameters.GroupBy(p => p.Part))
        {
            var start = of.Key.IsRelative ? piece.Object == of.Key.Machine ? piece.Address : -1 : piece.Object == null ? (long)piece.Address - of.Key.Address : -1;
            if (start < 0 || start + piece.Data.Length > of.Key.Data.Length) continue;
            var there = (byte[])of.Key.Data.Clone();
            got.AsSpan(0, Math.Min(got.Length, piece.Data.Length)).CopyTo(there.AsSpan((int)start));
            foreach (var p in of.Where(p => p.Bit / 8 < start + piece.Data.Length && p.Bit + p.Size > start * 8))
                if (Image.Show(p, of.Key.Data) is var wanted && Image.Show(p, there) is var now && wanted != now) yield return (p.Reference, wanted, now);
        }
    }

    private IEnumerable<LoadPart> FindParts()
    {
        if (IsCoupler(Image.Mask))
        {
            foreach (var p in _direct) yield return p;
            foreach (var s in _steps.OfType<PropertyStep>().Where(s => s.IsChecked && s.Start == 1))
                yield return new(s.Kind == Router ? "the routing settings" : "the parameters", s.Object, s.Property, 0, s.Data) { Kind = s.Kind, Occurrence = s.Occurrence, Count = s.Count };
            if (_table != null) yield return _table;
        }
        else if (Image.Model == "SystemB")
        {
            // What was not completed does not run, even if all of its memory is right.
            static LoadPart State(string name, byte index) => new(name, index, 5, 0, [Loader.Loaded]) { IsState = true };
            for (byte i = 1; i <= 3 && Kind != DownloadKind.Parameters; i++)
            {
                yield return State(Tables[i], i);
                yield return new(Tables[i], i, 0, 0, Image.Table(i));
            }
            if (Kind == DownloadKind.Groups) yield break;
            yield return State("the program", 4);
            foreach (var p in Image.Parts.Where(p => p.IsRelative))
                // The code of a program is long, and the version tells enough of it.
                foreach (var r in Ranges(p, 0, uint.MaxValue, false)) yield return new("the parameters", p.Machine, 0, r.Address, r.Data);
            foreach (var p in Image.Properties.Where(p => p is { IsCheck: false, Mask: null, Data.Length: > 0 })) yield return new("the parameters", p.Object, p.Property, 0, p.Data) { Kind = p.Kind, Occurrence = p.Occurrence };
            yield return new("the version of the program", 4, 13, 0, Image.Version);
        }
        else if (_direct.Count > 0)
            foreach (var p in _direct) yield return p;
        else
            foreach (var p in _lasting)
                foreach (var r in Ranges(p, 0, uint.MaxValue, true)) yield return new(p.HasTable && r.IsProgram ? "the tables" : r.IsProgram ? "the program" : "the parameters", null, 0, p.Address + r.Address, r.Data);
    }
}
