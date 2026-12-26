using Knx.Ets.Common.Types;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>What the addresses on the bus are called in the project, and what the values are there.</summary>
internal sealed class BusNames : IFrameNames
{
    private ProjectWorkspace? _model;
    private int _version;
    private Dictionary<ushort, Device> _devices = [];
    private readonly Dictionary<ushort, string?> _types = [];

    /// <summary>The values as the open project describes them.</summary>
    public BusValues? Values { get; private set; }

    /// <summary>Takes the names of this project from now on.</summary>
    /// <returns>True when something may be called something else now.</returns>
    public bool Use(ProjectWorkspace? model)
    {
        if (_model == model && _version == (model?.Version ?? 0)) return false;
        if (_model != model) Values = model == null ? null : new(model.File.Master);
        (_model, _version) = (model, model?.Version ?? 0);
        _types.Clear();
        _devices = [];
        foreach (var d in model?.Project.DefaultInstallation.AllDevices.Of<Device>() ?? []) if (d.IndividualAddress is { } a) _devices.TryAdd((ushort)a, d);
        return true;
    }

    /// <summary>Whether there is a project that could know the addresses.</summary>
    public bool HasProject => _model != null;
    public ProjectWorkspace? Model => _model;

    public Device? Device(ushort address) => _devices.GetValueOrDefault(address);
    public GroupAddress? Group(ushort address) => _model?.Project.DefaultInstallation.GroupAddressesByNumber().GetValueOrDefault(address);
    public IEnumerable<ushort> Devices => _devices.Keys;
    public IEnumerable<ushort> Groups => _model?.Project.DefaultInstallation.GroupAddressesByNumber().Keys ?? Enumerable.Empty<ushort>();

    public string NameOfDevice(ushort address) => Device(address) is { } d ? ProjectTree.NameOf(d) : "";
    public string NameOfGroup(ushort address) => Group(address)?.Name ?? "";
    public string TitleOfDevice(ushort address) => $"{KnxAddress.Individual(address)} {NameOfDevice(address)}".TrimEnd();
    /// <summary>A group address with its name.</summary>
    public string Title(ushort group) => $"{Text(group)} {NameOfGroup(group)}".TrimEnd();

    /// <summary>The address in the style of the project.</summary>
    public string Text(ushort group) => new GroupAddressValue(group).FormatAddress(_model?.Project.GroupAddressStyle ?? GroupAddressStyle.ThreeLevel);

    /// <summary>The datapoint type of a group address, or else of a group object that has it.</summary>
    public string? TypeOf(ushort group)
    {
        if (_types.TryGetValue(group, out var known)) return known;
        var g = Group(group);
        return _types[group] = g == null ? null : g.DatapointTypeObject?.Id ?? g.Connectors.Of<Connector>().SelectMany(c => c.Parent.DatapointTypes.Of<DomObject>() ?? []).FirstOrDefault()?.Id;
    }

    /// <summary>The datapoint type in words.</summary>
    public string NameOfType(string? type) => string.IsNullOrEmpty(type) || _model == null ? "" : Tables.NameOf(_model.Find(type));

    public string TypeOfValue(ushort group) => NameOfType(TypeOf(group));

    /// <summary>A value that was read or written.</summary>
    public string Value(Telegram t) => Value(t, TypeOf(t.Destination));
    /// <summary>The same value as if it were of another type.</summary>
    public string Value(Telegram t, string? type) => t.Value is not { } v ? "" : (Values ?? Raw).Text(type, v, t.IsShortValue);

    /// <summary>Reads a group address on the bus, and tells the answer in words.</summary>
    /// <param name="type">What the value is to be read as. Without it, as the project says.</param>
    public async Task<string> Read(BusLink link, ushort group, string? type = null)
    {
        var answer = await Task.Run(() => link.ReadGroup(group));
        return $"{Title(group)}: {(answer == null ? "no response" : Value(answer, type ?? TypeOf(group)))}";
    }

    internal static readonly BusValues Raw = new(new System.Xml.Linq.XElement("MasterData"));
}
