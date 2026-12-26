using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using SixSeven.Virtual;

namespace SixSeven.TryDevices;

/// <summary>
/// Reads from a project what a virtual device has to know of itself. It uses nothing but the SDK of ETS and what .NET Framework has
/// too, so an app can take this file as it is.
/// </summary>
internal static class ProjectDevices
{
    /// <summary>Null for a device that cannot be here: one without a program, or one of another kind.</summary>
    public static DeviceInfo? Read(Device d)
    {
        if (d.Hardware2Program?.ApplicationProgram is not { } program || program.MaskVersion?.Version != VirtualDevice.Mask) return null;
        var maker = program.Manufacturer.KnxManufacturerId;
        byte[] who = [(byte)(maker >> 8), (byte)maker];
        var places = PlacesIn(program);
        var objects = d.ActiveComObjectInstanceRefs.Cast<ComObjectInstanceRef>().ToList();
        // In older programs only the text of an object tells which part of the device it belongs to.
        string ChannelOf(ComObjectInstanceRef o) => PartOf(o.ParentModuleInstance, o.ComObjectRef.Id, places) ?? o.Text;
        return new()
        {
            Name = d.Name is { Length: > 0 } name ? name : d.Product?.Text ?? "",
            Address = d.IndividualAddress ?? VirtualDevice.NoAddress,
            // A project knows the number of a device that was loaded once. Another one gets a number that is always the same.
            Serial = d.SerialNumber is { Length: 6 } serial && serial.Any(b => b != 0) ? serial : [.. who, .. Four(d.Puid)],
            Order = d.Product?.OrderNumber ?? "",
            Program = [.. who, (byte)(program.ApplicationNumber >> 8), (byte)program.ApplicationNumber, program.ApplicationVersion],
            Expected = ExpectedBy(program),
            Objects = [.. objects.Select(o => new ObjectInfo((int)o.Number, ChannelOf(o), TextOf(o), TypeOf(o)))],
            // Those of modules are only there.
            Parameters = [.. d.ActiveParameterInstanceRefs.Cast<ParameterInstanceRef>().Concat(d.ModuleInstances.Cast<ModuleInstance>().SelectMany(m => m.ActiveParameterInstanceRefs.Cast<ParameterInstanceRef>())).Select(p => Read(p, places)).OfType<ParameterInfo>()],
            Channels = objects.GroupBy(ChannelOf).ToDictionary(g => g.Key, g => NameOf(g.Key, d, [.. g.Select(TextOf)])),
        };
    }

    private static string TextOf(ComObjectInstanceRef o) => $"{o.Text} {o.FunctionText}".Trim();
    private static byte[] Four(long n) => [(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n];

    /// <summary>In which channel each group object and parameter of a program stands, by their identifiers.</summary>
    private static Dictionary<string, string> PlacesIn(ApplicationProgram program)
    {
        var all = new Dictionary<string, string>();
        foreach (var e in program.Dynamic.GetElementsByTagName("*").Cast<XmlElement>().Where(e => e.LocalName is "ComObjectRefRef" or "ParameterRefRef"))
            for (var up = e.ParentNode as XmlElement; up != null; up = up.ParentNode as XmlElement)
                if (up.LocalName == "Channel") { all[e.GetAttribute("RefId")] = up.GetAttribute("Id"); break; }
        return all;
    }

    /// <summary>The part of the device that something belongs to: a module, of which there is one for each channel, or a channel of the program.</summary>
    private static string? PartOf(ModuleInstance? module, string id, Dictionary<string, string> places) => module?.Id ?? (places.TryGetValue(id, out var channel) ? channel : null);

    private static string NameOf(string part, Device d, string[] texts)
    {
        var channel = d.ActiveChannelInstances.Cast<ChannelInstance>().FirstOrDefault(c => c.ApplicationProgramChannelId == part);
        // Channels of modules may have no name here. The texts of its objects begin with it then.
        var alike = texts[0].Length;
        foreach (var t in texts) while (!t.StartsWith(texts[0].Substring(0, alike), StringComparison.Ordinal)) alike--;
        return new[] { channel?.Name, channel?.Text, texts[0].Substring(0, alike).Trim(' ', ':', '-', ',') }.FirstOrDefault(t => !string.IsNullOrEmpty(t)) ?? part;
    }

    private static DataType TypeOf(ComObjectInstanceRef o) => o.DatapointTypes.Cast<object>().FirstOrDefault() switch
    {
        DatapointSubtype s => new((int)s.Parent.Number, (int)s.Number),
        DatapointType t => new((int)t.Number),
        _ => default,
    };

    /// <summary>Before a device is loaded, it is asked whether it is the right one, such as for its kind of hardware. It says what it is expected to say.</summary>
    private static Dictionary<(int Object, int Property), byte[]> ExpectedBy(ApplicationProgram program)
    {
        var all = new Dictionary<(int, int), byte[]>();
        foreach (var e in program.LoadProcedures.GetElementsByTagName("LdCtrlCompareProp").Cast<XmlElement>())
            if (e.GetAttribute("InlineData") is { Length: > 0 } data && int.TryParse(e.GetAttribute("ObjIdx"), out var o) && int.TryParse(e.GetAttribute("PropId"), out var p))
                all[(o, p)] = Enumerable.Range(0, data.Length / 2).Select(i => Convert.ToByte(data.Substring(2 * i, 2), 16)).ToArray();
        return all;
    }

    /// <summary>Null for one that is not in the memory of the program. A device cannot know such a one.</summary>
    private static ParameterInfo? Read(ParameterInstanceRef p, Dictionary<string, string> places)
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
        return size == 0 ? null : new(PartOf(module, p.ParameterRef.Id, places) ?? "", $"{p.InternalName} {p.Name}", (int)(8 * at) + bit, size, choices);
    }
}
