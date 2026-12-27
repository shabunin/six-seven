using System.Globalization;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>A device cannot be loaded, with the reason for the user.</summary>
public sealed class DownloadException(string message) : Exception(message);

/// <summary>A piece of the memory of a device that its program asks for.</summary>
public sealed class ImagePart
{
    internal ImagePart(XElement segment, bool isRelative)
    {
        string? Read(string name) => (string?)segment.Attribute(name);
        static uint Number(string? s) => uint.TryParse(s, CultureInfo.InvariantCulture, out var n) ? n : 0;
        (Id, Name, IsRelative) = (Read("Id") ?? "", Read("Name") ?? "", isRelative);
        Address = Number(Read(isRelative ? "Offset" : "Address"));
        Machine = isRelative ? (byte)Number(Read("LoadStateMachine")) : (byte)0;
        Data = new byte[Number(Read("Size"))];
        (Known, IsParameter) = (new bool[Data.Length], new bool[Data.Length]);
        byte[]? Bytes(string name) => segment.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } s ? Convert.FromBase64String(s) : null;
        var (data, mask) = (Bytes("Data"), Bytes("Mask"));
        if (data == null) return;
        if (data.Length > Data.Length) throw new DownloadException($"The data of the application program exceeds the size of {Id}.");
        data.CopyTo(Data, 0);
        HasData = true;
        // The mask tells which of the data the manufacturer means; the rest is not told, or comes from the project.
        for (var i = 0; i < data.Length; i++) Known[i] = mask == null || i < mask.Length && mask[i] != 0;
    }

    public string Id { get; }
    public string Name { get; }
    /// <summary>Whether the device decides where it is.</summary>
    public bool IsRelative { get; }
    /// <summary>The place in the memory, or within what the device gives.</summary>
    public uint Address { get; }
    /// <summary>The load state machine that it belongs to; for absolute ones the procedure tells it.</summary>
    public byte Machine { get; }
    public byte[] Data { get; }
    /// <summary>Which of the bytes are told: by the manufacturer, by a parameter, by a table.</summary>
    public bool[] Known { get; }
    /// <summary>Where the program has its parameters; the rest is of the program itself, such as its code.</summary>
    public bool[] IsParameter { get; }
    public bool HasData { get; }
    /// <summary>Where the parameters end.</summary>
    public int ParameterEnd { get; internal set; }
    public bool HasTable { get; internal set; }
    /// <summary>Nothing is told of it: the device only has to have the room.</summary>
    public bool IsEmpty => !HasData && !HasTable && ParameterEnd == 0;

    /// <summary>Leaves something as it is in the device.</summary>
    internal void Leave(int at, int count) => Known.AsSpan(at, count).Clear();

    internal void Put(int at, ReadOnlySpan<byte> bytes)
    {
        if (at + bytes.Length > Data.Length) throw new DownloadException($"{bytes.Length} bytes do not fit at {at} of {Id}.");
        bytes.CopyTo(Data.AsSpan(at));
        Known.AsSpan(at, bytes.Length).Fill(true);
    }

    /// <summary>Puts bits in, the highest first.</summary>
    internal void Put(int bit, int size, ulong value)
    {
        if (size is < 1 or > 64 || bit < 0 || bit + size > Data.Length * 8) throw new DownloadException($"{size} bits do not fit at {bit / 8} of {Id}.");
        for (var i = 0; i < size; i++)
        {
            var (at, mask) = ((bit + i) / 8, (byte)(0x80 >> (bit + i) % 8));
            if ((value >> (size - 1 - i) & 1) != 0) Data[at] |= mask; else Data[at] &= (byte)~mask;
            Known[at] = true;
        }
    }
}

/// <summary>A value that a parameter has got in the memory.</summary>
/// <param name="Bit">Where it begins, counted in bits.</param>
/// <param name="Reference">The reference of the parameter, as the project knows it.</param>
public sealed record ImageParameter(ImagePart Part, int Bit, int Size, string Reference, XElement? Type);

/// <summary>A group object as the device has it.</summary>
/// <param name="IsUsed">Whether the parameters bring it up.</param>
/// <param name="Groups">The group addresses, the sending one first.</param>
public sealed record ImageObject(int Number, bool IsUsed, IReadOnlyList<ushort> Groups, string Size, string Priority, GroupFlags Flags);

[Flags]
public enum GroupFlags { None = 0, Communication = 4, Read = 8, Write = 16, ReadOnInit = 32, Transmit = 64, Update = 128 }

/// <summary>A value that a property has to have before a device is loaded, or gets with it.</summary>
/// <param name="IsCheck">True to compare only: the program is for this hardware and for no other.</param>
public sealed record ImageProperty(byte Object, byte Property, byte[] Data, string Name, bool IsCheck)
{
    /// <summary>The bits that parameters tell, where they do not tell all of them; the others are 0 in the data.</summary>
    public byte[]? Mask { get; init; }
    /// <summary>What the property gets, when it would be something else without the parameters.</summary>
    internal byte[] Over(byte[]? usual)
    {
        if (Mask == null || usual == null) return Data;
        var all = new byte[Math.Max(Data.Length, usual.Length)];
        usual.CopyTo(all, 0);
        for (var i = 0; i < Data.Length; i++) all[i] = (byte)(all[i] & ~Mask[i] | Data[i]);
        return all;
    }

    /// <summary>The kind of the object, where the program does not tell its place.</summary>
    public ushort? Kind { get; init; }
    /// <summary>Which one of this kind, counted from 1. The files of KNX count from 0.</summary>
    public int Occurrence { get; init; } = 1;
}

/// <summary>
/// What a device has to have in its memory to be what the project says: the tables of the group addresses and the
/// parameters. How it is made was found out with tiny-knx-go, from what ETS had loaded into devices.
/// </summary>
public sealed class DeviceImage
{
    private readonly KnxProject _file;
    private readonly XElement _device;
    private readonly Dictionary<string, ImagePart> _parts = [];
    private readonly bool _isLittleEndian, _hasHidden;
    private readonly DeviceValues _values;

    /// <summary>What of the device belongs to the IP network; null when it has nothing of that.</summary>
    public IReadOnlyList<Bus.IpSetting>? IpSettings => Core.IpSettings.Of(_file, _device);

    /// <summary>What a device has to have.</summary>
    /// <exception cref="DownloadException">Something is missing or is not known yet.</exception>
    public DeviceImage(KnxProject file, XElement device)
    {
        (_file, _device) = (file, device);
        Program = file.ProgramOf(device) ?? throw new DownloadException("The application program of the device is missing in the project.");
        string? Read(string name) => (string?)Program.Xml.Attribute(name);
        MaskId = Read("MaskVersion") ?? "";
        MaskVersion = file.FindMaster(MaskId) ?? throw new DownloadException($"{MaskId} is missing in the master data of the project.");
        Mask = ushort.Parse((string)MaskVersion.Attribute("MaskVersion")!, CultureInfo.InvariantCulture);
        Model = (string?)MaskVersion.Attribute("ManagementModel") ?? "";
        ushort Number(string name) => ushort.TryParse(Read(name), CultureInfo.InvariantCulture, out var n) ? n : (ushort)0;
        // The manufacturer of the program, which may be another one than that of the device.
        var maker = Convert.ToUInt16(Program.Id[2..6], 16);
        var (number, version) = (Number("ApplicationNumber"), Number("ApplicationVersion"));
        Version = [(byte)(maker >> 8), (byte)maker, (byte)(number >> 8), (byte)number, (byte)version];
        PeiType = (byte)Number("PeiType");

        var ns = Program.Xml.Name.Namespace;
        Static = Program.Xml.Element(ns + "Static") ?? throw new DownloadException("The application program has no static section.");
        var options = Static.Element(ns + "Options");
        bool Is(string name) => (string?)options?.Attribute(name) is "true" or "1";
        _isLittleEndian = (string?)options?.Attribute("ParameterByteOrder") == "LittleEndian";
        HasExtendedMemory = Is("SupportsExtendedMemoryServices");
        // What becomes of parameters that nobody sees: they get their usual values, or what the manufacturer has there stays. Programs from before ETS 5 do not tell.
        _hasHidden = (string?)options?.Attribute("DownloadInvisibleParameters") is null or "DefaultValue" && double.TryParse(Read("MinEtsVersion")?[..1], CultureInfo.InvariantCulture, out var ets) && ets >= 5;
        foreach (var s in Static.Element(ns + "Code")?.Elements() ?? [])
            if (s.Name.LocalName is "AbsoluteSegment" or "RelativeSegment" && (string?)s.Attribute("Id") is { } id) _parts[id] = new ImagePart(s, s.Name.LocalName == "RelativeSegment");

        var configuration = new DeviceConfiguration(file, device, Program);
        var values = _values = configuration.Values();
        var shown = Program.Dynamic.Evaluate(values);
        if (shown.Modules.FirstOrDefault(m => !_device.Descendants(_file.Ns + "ModuleInstance").Any(i => Program.Full((string?)i.Attribute("Id") ?? "") == m.Name)) is { } missing)
            throw new DownloadException($"The memory location of module {Program.Short(missing.Name)} is missing in the project. Open the parameters of the device once.");
        Objects = ReadObjects(shown);
        Addresses = [.. Objects.Where(o => o.IsUsed).SelectMany(o => o.Groups).Distinct().Order()];
        Associations = Associate();
        ReadParameters(shown, values);
        // Couplers are BCU 1 too, without such tables.
        if (Model == "BimM112" || Model is "Bcu1" or "Bcu2" && Place("AddressTable") != null) PutTables();
    }

    /// <summary>How many bytes an element of a property has when it is written, as far as the data of KNX tell it.</summary>
    /// <param name="kind">The kind of its object, where that is known. The properties up to 50 are the same in all objects.</param>
    internal int? SizeOf(ushort? kind, uint property)
    {
        if (property > 50 && kind == null) return null;
        var types = (string?)_file.FindMaster(property > 50 ? $"PID-{kind}-{property}" : $"PID-G-{property}")?.Attribute("PDT");
        // Some have one of two types, and only the device knows which. Those without a size may be as long as they like.
        var sizes = (types ?? "").Split(' ').Select(t => int.TryParse((string?)_file.FindMaster(t)?.Attribute("Size"), CultureInfo.InvariantCulture, out var n) ? n : (int?)null).ToList();
        return sizes.Contains(null) ? null : sizes.Max();
    }

    /// <summary>What a parameter is, by its reference.</summary>
    internal string ValueOf(string reference) => Program.Dynamic.Value(Program.Full(reference), _values);

    public ProgramPart Program { get; }
    /// <summary>Such as MV-07B0.</summary>
    public string MaskId { get; }
    public ushort Mask { get; }
    internal XElement MaskVersion { get; }
    internal XElement Static { get; }
    /// <summary>How such devices are loaded: SystemB, BimM112, Bcu1, Bcu2.</summary>
    public string Model { get; }
    /// <summary>Manufacturer, number and version of the program, as the device keeps them.</summary>
    public byte[] Version { get; }
    public byte PeiType { get; }
    /// <summary>Whether the device understands the services for memory beyond 64 KB.</summary>
    public bool HasExtendedMemory { get; }

    /// <summary>All group objects of the program itself, and those of its modules that are in use, by their numbers.</summary>
    public IReadOnlyList<ImageObject> Objects { get; }
    public IReadOnlyList<ushort> Addresses { get; }
    /// <summary>Which address, counted from 1, goes with which group object.</summary>
    public IReadOnlyList<(int Address, int Object)> Associations { get; }
    public IReadOnlyCollection<ImagePart> Parts => _parts.Values;
    public IReadOnlyList<ImageProperty> Properties => _properties;
    private readonly List<ImageProperty> _properties = [];
    /// <summary>What was written for the parameters. Some lie over others, and then the last one counts.</summary>
    public IReadOnlyList<ImageParameter> Parameters => _parameters;
    private readonly List<ImageParameter> _parameters = [];

    // ------------------------------------------------------------ modules

    private int Argument(string? id, ModuleScope? scope) => id == null ? 0
        : _values.Noted.TryGetValue(scope?.In(id) ?? id, out var text) && long.TryParse(text, CultureInfo.InvariantCulture, out var v) ? (int)v
        : throw new DownloadException($"The project has no value for {Program.Short(id)}.");

    /// <summary>The static parts with what they are in: the program itself, and every instance of a module.</summary>
    private IEnumerable<(XElement Static, ModuleScope? Scope)> Statics(Shown shown)
    {
        yield return (Static, null);
        foreach (var m in shown.Modules)
            if (Program.Xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "ModuleDef" && (string?)e.Attribute("Id") == m.Definition)?.Elements().FirstOrDefault(e => e.Name.LocalName == "Static") is { } s) yield return (s, m);
    }

    // ------------------------------------------------------------ group objects

    internal static IEnumerable<string> Links(XElement e) => (string?)e.Attribute("Links") is { } links ? links.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        : e.Elements().Where(c => c.Name.LocalName == "Connectors").Elements().Where(c => c.Name.LocalName is "Send" or "Receive").OrderBy(c => c.Name.LocalName == "Send" ? 0 : 1).Select(c => (string?)c.Attribute("GroupAddressRefId")).OfType<string>();

    private List<ImageObject> ReadObjects(Shown shown)
    {
        var instances = new Dictionary<string, XElement>();
        foreach (var e in _device.Element(_file.Ns + "ComObjectInstanceRefs")?.Elements() ?? []) if ((string?)e.Attribute("RefId") is { } id) instances[Program.Full(id)] = e;
        var all = new List<ImageObject>();
        // Some programs do not tell which objects are in use: then all are.
        var isTold = Program.Xml.Descendants().Any(e => e.Name.LocalName == "ComObjectRefRef");
        foreach (var (part, scope) in Statics(shown))
        {
            var references = part.Elements().Where(e => e.Name.LocalName == "ComObjectRefs").Elements().ToLookup(e => (string?)e.Attribute("RefId") ?? "");
            foreach (var o in part.Elements().Where(e => e.Name.LocalName is "ComObjectTable" or "ComObjects").Elements().Where(e => e.Name.LocalName == "ComObject"))
            {
                string Id(XElement e) => scope?.In((string)e.Attribute("Id")!) ?? (string)e.Attribute("Id")!;
                var own = references[(string)o.Attribute("Id")!].ToList();
                var reference = isTold ? own.Find(r => shown.ObjectSet.Contains(Id(r))) : own.Find(r => instances.ContainsKey(Id(r))) ?? own.FirstOrDefault();
                // Those of a module that are not in use do not count at all, not even for the size of the table.
                if (reference == null && scope != null) continue;
                var instance = reference == null ? null : instances.GetValueOrDefault(Id(reference));
                string Read(string name) => (string?)instance?.Attribute(name) ?? (string?)reference?.Attribute(name) ?? (string?)o.Attribute(name) ?? "";
                var flags = GroupFlags.None;
                foreach (var f in new[] { GroupFlags.Communication, GroupFlags.Read, GroupFlags.Write, GroupFlags.Transmit, GroupFlags.Update }) if (Read(f + "Flag") == "Enabled") flags |= f;
                if (Read("ReadOnInitFlag") == "Enabled") flags |= GroupFlags.ReadOnInit;
                var groups = instance == null ? [] : Links(instance).Select(_file.Find).OfType<XElement>().Select(g => ushort.Parse((string)g.Attribute("Address")!, CultureInfo.InvariantCulture)).Distinct().ToList();
                var number = int.Parse((string)o.Attribute("Number")!, CultureInfo.InvariantCulture) + Argument((string?)o.Attribute("BaseNumber"), scope);
                all.Add(new(number, reference != null, groups, Read("ObjectSize"), Read("Priority"), flags));
            }
        }
        // Several objects may have the same number, when only one of them can be in use.
        return [.. all.GroupBy(o => o.Number).OrderBy(g => g.Key).Select(g => g.FirstOrDefault(o => o.IsUsed) ?? g.First())];
    }

    /// <summary>The sending address of each object comes first, in the order of the objects, and then all the others.</summary>
    private List<(int, int)> Associate()
    {
        var places = Addresses.Select((a, i) => (a, i)).ToDictionary(p => p.a, p => p.i + 1);
        var used = Objects.Where(o => o.IsUsed && o.Groups.Count > 0).ToList();
        return [.. used.Select(o => (places[o.Groups[0]], o.Number)), .. used.SelectMany(o => o.Groups.Skip(1).Select(g => places[g]).Order().Select(p => (p, o.Number)))];
    }

    private static readonly byte[] ByteSizes = [7, 8, 9, 10, 15, 11, 16, 12, 17, 13, 18, 19, 20, 14];

    /// <summary>The size of a group object for what is told in the tables.</summary>
    public static string SizeOf(int code) => code < 7 ? $"{code + 1} Bit" : code > 20 ? $"{code - 6} Bytes" : Array.IndexOf(ByteSizes, (byte)code) + 1 is var n && n == 1 ? "1 Byte" : $"{n} Bytes";

    /// <summary>How the size of a group object is told in the tables.</summary>
    public static byte SizeCode(string size)
    {
        var words = size.Split(' ');
        if (words.Length == 2 && int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n))
        {
            if (words[1].StartsWith("Bit", StringComparison.Ordinal) && n is >= 1 and <= 7) return (byte)(n - 1);
            if (words[1].StartsWith("Byte", StringComparison.Ordinal))
                switch (n)
                {
                    case >= 1 and <= 14: return ByteSizes[n - 1];
                    case >= 15 and <= 248: return (byte)(n + 6);
                }
        }
        throw new DownloadException($"Unknown size “{size}” of a group object.");
    }

    private static int PriorityBits(string priority) => priority switch { "" or "Low" => 3, "High" => 1, "Alert" => 2, "System" => 0, _ => throw new DownloadException($"Unknown priority “{priority}” of a group object.") };

    /// <summary>A table as System B has it: 1 addresses, 2 associations, 3 group objects.</summary>
    public byte[] Table(int number)
    {
        ushort[] words = number switch
        {
            1 => [(ushort)Addresses.Count, .. Addresses],
            2 => [(ushort)Associations.Count, .. Associations.SelectMany(a => new[] { (ushort)a.Address, (ushort)a.Object })],
            3 => ObjectTable(),
            _ => throw new ArgumentOutOfRangeException(nameof(number)),
        };
        return [.. words.SelectMany(w => new[] { (byte)(w >> 8), (byte)w })];
    }

    private ushort[] ObjectTable()
    {
        var table = new ushort[(Objects.Count == 0 ? 0 : Objects[^1].Number) + 1];
        table[0] = (ushort)(table.Length - 1);
        foreach (var o in Objects)
        {
            if (!o.IsUsed) continue;
            if (o.Number < 1) throw new DownloadException("The application program has a group object with the number 0.");
            var bits = PriorityBits(o.Priority) << 8 | SizeCode(o.Size);
            // An object without a group address has nobody to talk to.
            if (o.Flags.HasFlag(GroupFlags.Communication) && o.Groups.Count > 0) bits |= 1 << 10;
            foreach (var (f, bit) in new[] { (GroupFlags.Read, 11), (GroupFlags.Write, 12), (GroupFlags.ReadOnInit, 13), (GroupFlags.Transmit, 14), (GroupFlags.Update, 15) })
                if (o.Flags.HasFlag(f)) bits |= 1 << bit;
            table[o.Number] = (ushort)bits;
        }
        return table;
    }

    // ------------------------------------------------------------ tables in the memory of the program (System 7, BCU 1 and BCU 2)

    /// <summary>The place of a table of the program, with how much it may hold.</summary>
    internal (ImagePart Part, int At, int Most)? Place(string table)
    {
        var e = Static.Elements().FirstOrDefault(e => e.Name.LocalName == table);
        if ((string?)e?.Attribute("CodeSegment") is not { } id || !_parts.TryGetValue(id, out var part)) return null;
        return (part, (int?)e!.Attribute("Offset") ?? 0, (int?)e.Attribute("MaxEntries") ?? int.MaxValue);
    }

    private void PutTables()
    {
        if (Place("AddressTable") is not { } addresses || Place("AssociationTable") is not { } links || Place("ComObjectTable") is not { } objects) throw new DownloadException("The application program does not define the location of its tables.");
        if (Addresses.Count > Math.Min(addresses.Most, 254)) throw new DownloadException($"Too many group addresses: {Addresses.Count}, maximum {Math.Min(addresses.Most, 254)}.");
        if (Associations.Count > Math.Min(links.Most, 255)) throw new DownloadException($"Too many links to group addresses: {Associations.Count}, maximum {Math.Min(links.Most, 255)}.");
        // The individual address is counted too; it comes behind the number, and stays as it is.
        addresses.Part.Put(addresses.At, [(byte)(Addresses.Count + 1)]);
        addresses.Part.Leave(addresses.At + 1, 2);
        addresses.Part.Put(addresses.At + 3, [.. Addresses.SelectMany(a => new[] { (byte)(a >> 8), (byte)a })]);
        links.Part.Put(links.At, [(byte)Associations.Count, .. Associations.SelectMany(a => new[] { (byte)a.Address, (byte)a.Object })]);
        // What lies behind the last entry of a table does not matter to anyone, up to the end of the table. Where that is, only a
        // program tells that says how much the table may hold. Without it the bytes behind may be anything, and they stay.
        void End((ImagePart Part, int At, int Most) table, int head, int count)
        {
            if (table.Most == int.MaxValue) return;
            var (from, to) = (table.At + head + 2 * count, Math.Min(table.Part.Data.Length, table.At + head + 2 * table.Most));
            if (to > from) table.Part.Leave(from, to - from);
        }
        End(addresses, 3, Addresses.Count);
        End(links, 1, Associations.Count);
        foreach (var (part, _, _) in new[] { addresses, links, objects }) part.HasTable = true;
        // The number, a pointer to the flags, and for each object a pointer to its value, its settings and its size. BIM M112 has pointers of two bytes, the older ones of one.
        var pointer = Model == "BimM112" ? 2 : 1;
        var known = Objects.ToDictionary(o => o.Number);
        var count = Math.Max(objects.Part.Data[objects.At], Objects.Count == 0 ? 0 : Objects[^1].Number + 1);
        for (var n = 0; n < count; n++)
        {
            var at = objects.At + 1 + pointer + (pointer + 2) * n + pointer;
            if (at >= objects.Part.Data.Length) throw new DownloadException($"No memory for group object {n}.");
            var was = objects.Part.Data[at];
            // The table may have places for objects that the program does not tell of.
            var o = known.GetValueOrDefault(n) ?? new(n, false, [], "", "", GroupFlags.None);
            var bits = o.IsUsed ? was & 0x20 | PriorityBits(o.Priority) | (int)(o.Flags & ~GroupFlags.ReadOnInit) : was;
            // An object without a group address has nobody to talk to.
            if (o.Groups.Count == 0) bits &= ~(int)GroupFlags.Communication;
            objects.Part.Put(at, o.IsUsed ? [(byte)bits, SizeCode(o.Size)] : [(byte)bits]);
        }
    }

    // ------------------------------------------------------------ parameters

    private void ReadParameters(Shown shown, DeviceValues values)
    {
        var types = Program.Xml.Descendants().Where(e => e.Name.LocalName == "ParameterType").ToDictionary(e => (string)e.Attribute("Id")!, e => e.Elements().FirstOrDefault());
        // Some overlap: they come in the order of the numbers of their references, and the last one counts.
        var puts = new List<(int Order, Action Put)>();
        foreach (var (part, scope) in Statics(shown))
        {
            string In(string id) => scope?.In(id) ?? id;
            var references = part.Elements().Where(e => e.Name.LocalName == "ParameterRefs").Elements().ToLookup(e => (string?)e.Attribute("RefId") ?? "", e => (string)e.Attribute("Id")!);
            (string Value, bool IsUsed, bool IsHidden, int Order, string Reference) Of(XElement p)
            {
                var own = references[(string)p.Attribute("Id")!].ToList();
                var used = own.Find(r => shown.ParameterSet.Contains(In(r))) ?? own.Find(r => shown.Given.Contains(In(r)));
                // Nobody has thought of it: not the user, not the program. Then what the manufacturer has there stays.
                var isHidden = used == null && !_hasHidden && (own.Exists(Program.Dynamic.IsEverShown) || own.Exists(Program.Dynamic.IsAssigned) && !own.Exists(r => values.ContainsKey(In(r)))) && (string?)p.Attribute("LegacyPatchAlways") is not ("true" or "1");
                var reference = used ?? own.Find(r => values.ContainsKey(In(r))) ?? own.Find(r => Program.Dynamic.Reference(r)?.Attribute("Value") != null) ?? own.FirstOrDefault();
                return (reference == null ? (string?)p.Attribute("Value") ?? "" : Program.Dynamic.Value(In(reference), values), used != null, isHidden,
                    reference != null && int.TryParse(reference[(reference.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture, out var order) ? order : 0, reference == null ? "" : In(reference));
            }
            // ETS goes by the references. A parameter without one stays what the manufacturer has there, or what the device has.
            bool IsTold(XElement p) => references.Contains((string)p.Attribute("Id")!) || (string?)p.Attribute("LegacyPatchAlways") is "true" or "1";
            // Many a device learns from such a number which of its channels the module is for. It must not be a wrong one.
            void Know(XElement p, string reference)
            {
                if ((string?)p.Attribute("BaseValue") is not { } argument || values.ContainsKey(reference)) return;
                Argument(argument, scope);
                if (!Program.Dynamic.IsArgument(reference)) throw new DownloadException("a module argument is added to a value that is not the minimum of its type. This is not supported.");
            }
            void Put(XElement p, XElement memory, int bit, string value, bool isWritten, string reference)
            {
                var id = (string?)memory.Attribute("CodeSegment") ?? "";
                if (!_parts.TryGetValue(id, out var to)) throw new DownloadException($"Parameter {Program.Short((string)p.Attribute("Id")!)} is in {id}, which is missing in the application program.");
                int Number(string name) => (int?)memory.Attribute(name) ?? 0;
                var at = (Number("Offset") + Argument((string?)memory.Attribute("BaseOffset"), scope)) * 8 + Number("BitOffset") + bit;
                var type = types.GetValueOrDefault((string?)p.Attribute("ParameterType") ?? "");
                try
                {
                    if (isWritten) Know(p, reference);
                    var size = Write(to, at, type, value, isWritten);
                    if (isWritten && size > 0) _parameters.Add(new(to, at, size, reference, type));
                    var end = (at + size + 7) / 8;
                    to.ParameterEnd = Math.Max(to.ParameterEnd, end);
                    if (end > to.Data.Length) throw new DownloadException($"exceeds the size of {to.Id} at {at / 8}.");
                    to.IsParameter.AsSpan(at / 8, end - at / 8).Fill(true);
                }
                catch (Exception e) when (e is FormatException or OverflowException or DownloadException) { throw About(p, value, e); }
            }
            foreach (var e in part.Elements().Where(e => e.Name.LocalName == "Parameters").Elements())
            {
                var memory = e.Elements().FirstOrDefault(c => c.Name.LocalName == "Memory");
                if (e.Name.LocalName == "Parameter")
                {
                    var (value, _, isHidden, order, reference) = Of(e);
                    if (memory != null) { if (IsTold(e)) puts.Add((order, () => Put(e, memory, 0, value, !isHidden, reference))); }
                    else if (e.Elements().FirstOrDefault(c => c.Name.LocalName == "Property") is { } property)
                    {
                        try
                        {
                            if (!isHidden) Know(e, reference);
                            Property(e, property, value, types.GetValueOrDefault((string?)e.Attribute("ParameterType") ?? ""), isHidden);
                        }
                        catch (Exception x) when (x is FormatException or OverflowException or DownloadException) { throw About(e, value, x); }
                    }
                }
                else if (e.Name.LocalName == "Union" && memory != null)
                {
                    // Of the parameters that share the same place those in use are written, or else the usual one.
                    var all = e.Elements().Where(c => c.Name.LocalName == "Parameter" && IsTold(c)).Select(p => (Parameter: p, Of: Of(p))).ToList();
                    var isUsed = all.Exists(p => p.Of.IsUsed);
                    var usual = isUsed ? default : all.Find(p => (string?)p.Parameter.Attribute("DefaultUnionParameter") is "true" or "1");
                    if (usual.Parameter == null && all.Count == 1 && !isUsed) usual = all[0];
                    foreach (var (p, of) in all) puts.Add((of.Order, () => Put(p, memory, ((int?)p.Attribute("Offset") ?? 0) * 8 + ((int?)p.Attribute("BitOffset") ?? 0), of.Value, of.IsUsed || p == usual.Parameter && !of.IsHidden, of.Reference)));
                }
            }
        }
        foreach (var (_, put) in puts.OrderBy(p => p.Order)) put();
    }

    /// <summary>What is wrong with a parameter, with its name and its value.</summary>
    private DownloadException About(XElement p, string value, Exception e) => new($"Parameter {Program.Short((string)p.Attribute("Id")!)} ({(string?)p.Attribute("Name")}), value “{value}”: {e.Message}");

    /// <summary>Writes a value, or only tells how many bits it would take.</summary>
    private int Write(ImagePart to, int at, XElement? type, string value, bool isWritten)
    {
        string? Read(string name) => (string?)type?.Attribute(name);
        var size = int.TryParse(Read("SizeInBit"), CultureInfo.InvariantCulture, out var s) ? s : 0;
        static ulong Whole(string text) => text.StartsWith('-') ? unchecked((ulong)long.Parse(text, CultureInfo.InvariantCulture)) : ulong.Parse(text, CultureInfo.InvariantCulture);
        void Number(ulong v)
        {
            if (!isWritten) return;
            if (_isLittleEndian && size > 8 && size % 8 == 0)
                for (var i = 0; i < size; i += 8) to.Put(at + i, 8, v >> i & 0xFF);
            else to.Put(at, size, v);
        }
        void Bytes(byte[] bytes)
        {
            if (!isWritten) return;
            if (at % 8 != 0) throw new DownloadException("not aligned to a byte.");
            to.Put(at / 8, bytes);
        }
        switch (type?.Name.LocalName)
        {
            case "TypeNumber" or "TypeTime": Number(Whole(value)); return size;
            case "TypeRestriction":
                if (Read("Base") == "BinaryValue") Bytes(Binary(type, value)); else Number(Whole(value));
                return size;
            case "TypeText":
                var text = (Program.TextEncoding ?? throw new DownloadException($"text encoding {Program.TextEncodingName} is not supported.")).GetBytes(value);
                if (text.Length > size / 8) throw new DownloadException($"longer than {size / 8} bytes.");
                Array.Resize(ref text, size / 8);
                Bytes(text);
                return size;
            case "TypeFloat":
                var number = double.Parse(value, CultureInfo.InvariantCulture);
                (size, var bits) = Read("Encoding") switch
                {
                    "DPT 9" => (16, Float16(number)),
                    "IEEE-754 Single" => (32, BitConverter.SingleToUInt32Bits((float)number)),
                    "IEEE-754 Double" => (64, BitConverter.DoubleToUInt64Bits(number)),
                    var other => throw new DownloadException($"number format {other} is not supported."),
                };
                Number(bits);
                return size;
            case "TypeIPAddress":
                // Such an address has sixteen bytes. In which order a device keeps them is not known here.
                if (Read("Version") == "IPv6") return isWritten ? throw new DownloadException("IPv6 addresses are not supported.") : 128;
                // One with more or fewer than four bytes would lie over what comes after it, or leave a part of it as it was.
                if (isWritten) Bytes(ValueFormat.Address(value) ?? throw new DownloadException("not a valid IPv4 address."));
                return 32;
            case "TypeColor":
                var color = ValueFormat.Color(value, Read("Space")) ?? throw new DownloadException("not a valid colour, for example FF8000.");
                if (Read("Space") == "HSV") color = Hsv(color);
                Bytes(color);
                return color.Length * 8;
            case "TypeRawData" or "TypeRaw":
                // How many bytes there are comes first.
                var raw = Convert.FromBase64String(value);
                raw = [(byte)(raw.Length >> 24), (byte)(raw.Length >> 16), (byte)(raw.Length >> 8), (byte)raw.Length, .. raw];
                Bytes(raw);
                return raw.Length * 8;
            case "TypeDate":
                var day = DateOnly.Parse(value, CultureInfo.InvariantCulture);
                Bytes([(byte)day.Day, (byte)day.Month, (byte)(day.Year % 100)]);
                return 24;
            case "TypeNone" or "TypePicture" or null: return 0;
            case var other: throw new DownloadException($"value type {other} is not supported.");
        }
    }

    /// <summary>What a parameter is with the bytes of a device, in words.</summary>
    /// <param name="memory">The whole part of the memory as it is there.</param>
    public string Show(ImageParameter p, ReadOnlySpan<byte> memory)
    {
        var bytes = memory[(p.Bit / 8)..((p.Bit + p.Size + 7) / 8)];
        var format = p.Reference.Length == 0 ? null : Program.Format(p.Reference);
        switch (p.Type?.Name.LocalName)
        {
            case "TypeNumber" or "TypeTime" or "TypeRestriction" when (string?)p.Type.Attribute("Base") != "BinaryValue" && p.Size <= 64:
                ulong n = 0;
                if (_isLittleEndian && p.Size > 8 && p.Size % 8 == 0) for (var i = bytes.Length - 1; i >= 0; i--) n = n << 8 | bytes[i];
                else for (var i = 0; i < p.Size; i++) n = n << 1 | (uint)(memory[(p.Bit + i) / 8] >> 7 - (p.Bit + i) % 8 & 1);
                var isSigned = (string?)p.Type.Attribute("Type") == "signedInt" && p.Size < 64 && (n >> p.Size - 1 & 1) != 0;
                var value = isSigned ? ((long)n - (1L << p.Size)).ToString(CultureInfo.InvariantCulture) : n.ToString(CultureInfo.InvariantCulture);
                return format?.Choices.FirstOrDefault(c => c.Value == value)?.Text ?? (format?.Kind == ValueKind.Choice ? value : format?.Show(value) ?? value);
            case "TypeText": return (Program.TextEncoding ?? System.Text.Encoding.UTF8).GetString(bytes).TrimEnd('\0');
            case "TypeIPAddress": return string.Join('.', bytes.ToArray());
            default: return Convert.ToHexString(bytes);
        }
    }

    private static byte[] Binary(XElement type, string value) =>
        Convert.FromBase64String((string?)type.Elements().FirstOrDefault(e => (string?)e.Attribute("Value") == value)?.Attribute("BinaryValue") ?? throw new DownloadException("the application program has no binary value for it."));

    /// <summary>The number with two bytes that datapoint type 9 has: the smallest exponent that will do.</summary>
    private static ulong Float16(double v)
    {
        if (!(v is >= -671088.64 and <= 670760.96)) throw new DownloadException("outside of the range from -671088.64 to 670760.96.");
        var e = 0;
        var m = Math.Round(v * 100, MidpointRounding.AwayFromZero);
        while (m is > 2047 or < -2048) m = Math.Round(v * 100 / (1 << ++e), MidpointRounding.AwayFromZero);
        return (ulong)(e << 11 | (int)m & 0x87FF);
    }

    private static byte[] Hsv(byte[] rgb)
    {
        var (r, g, b) = (rgb[0] / 255.0, rgb[1] / 255.0, rgb[2] / 255.0);
        var (max, min) = (Math.Max(r, Math.Max(g, b)), Math.Min(r, Math.Min(g, b)));
        var d = max - min;
        var h = d == 0 ? 0 : max == r ? ((g - b) / d + 6) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        static byte Scale(double v) => (byte)Math.Round(v * 255);
        return [Scale(h / 6), Scale(max == 0 ? 0 : d / max), Scale(max)];
    }

    private void Property(XElement p, XElement property, string value, XElement? type, bool isHidden)
    {
        int Number(string name) => (int?)property.Attribute(name) ?? 0;
        var name = (string?)p.Attribute("Name") ?? "";
        var isCheck = Program.Access((string?)p.Attribute("Id") ?? "") == "None" || (string?)p.Attribute("Access") == "None";
        if (isHidden) return;
        byte[] data;
        int? count = null;
        if (type?.Name.LocalName == "TypeRestriction" && (string?)type.Attribute("Base") == "BinaryValue") data = Binary(type, value);
        // Here nobody tells how many bytes there are.
        else if (type?.Name.LocalName is "TypeRawData" or "TypeRaw") data = Convert.FromBase64String(value);
        else
        {
            count = (int?)type?.Attribute("SizeInBit") ?? 0;
            var size = (count + 7) / 8 ?? 0;
            if (type?.Name.LocalName is not ("TypeNumber" or "TypeRestriction") || size == 0) throw new DownloadException($"a parameter of type {type?.Name.LocalName} in a property is not supported yet.");
            var n = long.Parse(value, CultureInfo.InvariantCulture);
            data = [.. Enumerable.Range(0, size).Select(i => (byte)(n >> 8 * (size - 1 - i)))];
        }
        // The device itself is the only one of its kind, and always the first.
        ushort? kind = (int?)property.Attribute("ObjectType") is { } k and not 0 ? (ushort)k : null;
        var (first, bits) = (Number("Offset") * 8 + Number("BitOffset"), count ?? data.Length * 8);
        var (all, mask) = (new byte[(first + bits + 7) / 8], new byte[(first + bits + 7) / 8]);
        for (var i = 0; i < bits; i++)
        {
            var (from, to) = (data.Length * 8 - bits + i, first + i);
            mask[to / 8] |= (byte)(0x80 >> to % 8);
            if ((data[from / 8] & 0x80 >> from % 8) != 0) all[to / 8] |= (byte)(0x80 >> to % 8);
        }
        var isPart = Array.Exists(mask, m => m != 0xFF);
        var own = new ImageProperty((byte)Number("ObjectIndex"), (byte)Number("PropertyId"), all, name, isCheck) { Kind = kind, Occurrence = Number("Occurrence") + 1, Mask = isPart ? mask : null };
        // Several parameters may share a property, each with some of the bits.
        var at = _properties.FindLastIndex(p => (p.Object, p.Property, p.Kind, p.Occurrence, p.IsCheck) == (own.Object, own.Property, own.Kind, own.Occurrence, own.IsCheck));
        if (at < 0 || !isPart && _properties[at].Mask == null) { _properties.Add(own); return; }
        var before = _properties[at];
        var known = new byte[Math.Max(before.Data.Length, all.Length)];
        (before.Mask ?? [.. before.Data.Select(_ => (byte)0xFF)]).CopyTo(known, 0);
        for (var i = 0; i < mask.Length; i++) known[i] |= mask[i];
        _properties[at] = own with { Data = (own with { Mask = mask }).Over(before.Data), Mask = Array.Exists(known, m => m != 0xFF) ? known : null, Name = $"{before.Name}, {name}" };
    }
}
