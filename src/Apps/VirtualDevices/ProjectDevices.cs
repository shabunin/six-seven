using System.Xml;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using Knx.Ets.Sdk.Reconstruction;
using SixSeven.Virtual;

namespace VirtualDevices;

/// <summary>
/// Reads from a project what a virtual device has to know of itself. It uses nothing but the names of the ETS SDK. What it has read of a
/// program it keeps, because many devices have the same one.
/// </summary>
internal sealed class ProjectDevices
{
    /// <summary>What does not depend on a device.</summary>
    /// <param name="Channels">In which channel each group object and parameter stands, by their identifiers.</param>
    private sealed record Known(Dictionary<string, string> Channels, Dictionary<(int Object, int Property), byte[]> Expected);

    private readonly Dictionary<string, Known> _programs = [];

    /// <summary>What something in the project is known by here. A project of ETS 4 has no numbers but the one that ends each identifier.</summary>
    public static int NumberOf(ProjectRelatedObjectWithPuid o) => o.Puid is > 0 and var n ? n : int.TryParse(o.Id[(o.Id.LastIndexOf('-') + 1)..], out var last) ? last : 0;

    /// <summary>Whether such a device can be here. Null when it can, and else its mask, which is empty for one without a program.</summary>
    public static string? Hindrance(Device d) => d.Hardware2Program?.ApplicationProgram?.MaskVersion?.Version is not { } mask ? "" : mask == VirtualDevice.Mask ? null : $"{mask:X4}";

    /// <summary>Null for a device that cannot be here.</summary>
    public DeviceInfo? Read(Device d)
    {
        if (Hindrance(d) != null) return null;
        var program = d.Hardware2Program.ApplicationProgram;
        if (!_programs.TryGetValue(program.Id, out var known)) _programs[program.Id] = known = new(ChannelsIn(program), ExpectedBy(program));
        var maker = program.Manufacturer.KnxManufacturerId;
        byte[] who = [(byte)(maker >> 8), (byte)maker];
        var objects = d.ActiveComObjectInstanceRefs.Cast<ComObjectInstanceRef>().ToList();
        // In older programs only the text of an object tells which part of the device it belongs to.
        string ChannelOf(ComObjectInstanceRef o) => PartOf(o.ParentModuleInstance, o.ComObjectRef.Id, known) ?? o.Text;
        return new()
        {
            Id = NumberOf(d),
            Name = d.Name is { Length: > 0 } name ? name : d.Product?.Text ?? "",
            Address = d.IndividualAddress ?? VirtualDevice.NoAddress,
            Serial = d.SerialNumber ?? [],
            Order = d.Product?.OrderNumber ?? "",
            Program = [.. who, (byte)(program.ApplicationNumber >> 8), (byte)program.ApplicationNumber, program.ApplicationVersion],
            Expected = known.Expected,
            Objects = [.. objects.Select(o => new ObjectInfo((int)o.Number, ChannelOf(o), TextOf(o), TypeOf(o)))],
            // Those of modules are only there.
            Parameters = [.. d.ActiveParameterInstanceRefs.Cast<ParameterInstanceRef>().Concat(d.ModuleInstances.Cast<ModuleInstance>().SelectMany(m => m.ActiveParameterInstanceRefs.Cast<ParameterInstanceRef>())).Select(p => Read(p, known)).OfType<ParameterInfo>()],
            Channels = objects.GroupBy(ChannelOf).ToDictionary(g => g.Key, g => NamesOf(g.Key, d, [.. g.Select(TextOf)])),
            Parts = PartsOf(d, program),
        };
    }

    private static string TextOf(ComObjectInstanceRef o) => $"{o.Text} {o.FunctionText}".Trim();

    private static Dictionary<string, string> ChannelsIn(ApplicationProgram program)
    {
        var all = new Dictionary<string, string>();
        foreach (var e in program.Dynamic.GetElementsByTagName("*").Cast<XmlElement>().Where(e => e.LocalName is "ComObjectRefRef" or "ParameterRefRef"))
            for (var up = e.ParentNode as XmlElement; up != null; up = up.ParentNode as XmlElement)
                if (up.LocalName == "Channel") { all[e.GetAttribute("RefId")] = up.GetAttribute("Id"); break; }
        return all;
    }

    /// <summary>The part of the device that something belongs to: a module, of which there is one for each channel, or a channel of the program.</summary>
    private static string? PartOf(ModuleInstance? module, string id, Known known) => module?.Id ?? known.Channels.GetValueOrDefault(id);

    private static ChannelInfo NamesOf(string part, Device d, string[] texts)
    {
        var channel = d.ActiveChannelInstances.Cast<ChannelInstance>().FirstOrDefault(c => c.ApplicationProgramChannelId == part);
        // Channels of modules may have no name here. The texts of its objects begin with it then.
        var alike = texts[0].Length;
        foreach (var t in texts) while (!t.StartsWith(texts[0][..alike], StringComparison.Ordinal)) alike--;
        return new(channel?.Name ?? "", new[] { channel?.Text, texts[0][..alike].Trim(' ', ':', '-', ',') }.FirstOrDefault(t => !string.IsNullOrEmpty(t)) ?? part);
    }

    private static DataType TypeOf(ComObjectInstanceRef o) => TypeOf(o.DatapointTypes.Cast<object>().FirstOrDefault());
    public static DataType TypeOf(object? type) => type switch
    {
        DatapointSubtype s => new((int)s.Parent.Number, (int)s.Number),
        DatapointType t => new((int)t.Number),
        _ => default,
    };

    /// <summary>What a download will put into the tables and into the memory of the program. Nothing for a project that cannot be loaded as it is.</summary>
    private static Dictionary<int, PartInfo> PartsOf(Device d, ApplicationProgram program)
    {
        try
        {
            return d.Root.ReconstructionSupport.ConstructDeviceImage(d, program.MaskVersion, null!, default, null!).Cast<ImageSegment>()
                .Where(s => s.ResourceLocation.AddressSpace == ResourceAddressSpace.RelativeMemory)
                .GroupBy(s => (int)s.ResourceLocation.InterfaceObjectRef).ToDictionary(g => g.Key, g => new PartInfo(g.First().Data, g.First().Mask?.Select(b => b != 0).ToArray()));
        }
        catch (ReconstructionException) { return []; }
    }

    /// <summary>
    /// Before a device is loaded, it is asked whether it is the right one, such as for its kind of hardware. It says what it is expected to
    /// say. That stands in the load procedures of the program, or in parameters that nobody can see.
    /// </summary>
    private static Dictionary<(int Object, int Property), byte[]> ExpectedBy(ApplicationProgram program)
    {
        var all = new Dictionary<(int, int), byte[]>();
        foreach (var e in program.LoadProcedures.GetElementsByTagName("LdCtrlCompareProp").Cast<XmlElement>())
            if (e.GetAttribute("InlineData") is { Length: > 0 } data && int.TryParse(e.GetAttribute("ObjIdx"), out var o) && int.TryParse(e.GetAttribute("PropId"), out var p))
                all[(o, p)] = Convert.FromHexString(data);
        foreach (var r in program.ParameterRefs)
            if (r is { Parameter: PropertyParameter { ObjectIndex: { } o } p, Value: { } value } && (r.Access == Access.None || p.Access == Access.None) && BytesOf(p.ParameterType, value) is { } bytes)
                all[(o, p.PropertyId)] = bytes;
        return all;
    }

    /// <summary>A value as a property has it. Null for a type that is not known here.</summary>
    private static byte[]? BytesOf(ParameterType type, object value)
    {
        if (type is ParameterTypeRestriction { BaseType: BaseTypes.BinaryValue } known) return known.Enumerations.Cast<TypeRestrictionEnumeration>().FirstOrDefault(e => e.Value == Convert.ToInt64(value))?.BinaryValue;
        var size = type switch { ParameterTypeRestriction r => r.SizeInBit, ParameterTypeNumber n => n.SizeInBit, _ => 0 } / 8;
        return size == 0 ? null : [.. Enumerable.Range(0, (int)size).Select(i => (byte)(Convert.ToInt64(value) >> (int)(8 * (size - 1 - i))))];
    }

    /// <summary>Null for one that is not in the memory of the program. A device cannot know such a one.</summary>
    private static ParameterInfo? Read(ParameterInstanceRef p, Known known)
    {
        var module = p.ParentModuleInstance;
        long Argument(string id) => string.IsNullOrEmpty(id) || module == null ? 0
            : module.ModuleArguments.Cast<ModuleArgument>().Where(a => id.EndsWith(a.RefId, StringComparison.Ordinal)).Select(a => Convert.ToInt64(a.Value)).FirstOrDefault();
        var (at, bit) = p.ParameterRef?.Parameter switch
        {
            MemoryParameter m => (m.Offset + Argument(m.BaseOffset), m.BitOffset),
            UnionMemoryParameter u => (u.Offset + u.UnionOffset + Argument(u.BaseOffset), u.BitOffset + u.UnionBitOffset),
            _ => (-1L, 0),
        };
        if (at < 0) return null;
        var (size, choices) = p.ParameterRef!.Parameter.ParameterType switch
        {
            ParameterTypeRestriction r => ((int)r.SizeInBit, r.Enumerations.Cast<TypeRestrictionEnumeration>().GroupBy(e => (long)e.Value).ToDictionary(g => g.Key, g => g.First().Text)),
            ParameterTypeNumber n => ((int)n.SizeInBit, null),
            _ => (0, null),
        };
        return size == 0 ? null : new(PartOf(module, p.ParameterRef.Id, known) ?? "", $"{p.InternalName} {p.Name}", (int)(8 * at) + bit, size, choices);
    }
}
