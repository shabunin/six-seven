using System.Text.Json;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A group object on either side of a replacement.</summary>
/// <param name="Id">Its reference within the program.</param>
/// <param name="Groups">The group addresses that it has, for the present device.</param>
internal sealed record ReplacedObject(string Id, uint Number, string Name, string Text, string Function, ObjectSize Size, IReadOnlyList<string> Groups)
{
    public string Title => $"{Number}: {string.Join(" – ", new[] { Text, Function }.Where(t => t.Length > 0))}".TrimEnd(' ', ':');
    public string SizeText => $"{Size}".TrimStart('_').Replace("_", " ", StringComparison.Ordinal);
}

/// <summary>How sure it is that an object takes the place of another.</summary>
internal enum ReplacementMatch { None, Guessed, Sure, Chosen }

/// <summary>What the new device has in common with the present one.</summary>
internal enum ReplacementKind
{
    /// <summary>The same program: only the product is another one, and all settings stay.</summary>
    SameProgram,
    /// <summary>Another version of the program, which the parameters are taken over into.</summary>
    OtherVersion,
    /// <summary>Another program, or a device that is taken with all its settings. It brings its parameters, and the group objects are assigned.</summary>
    OtherProgram,
}

/// <summary>
/// Puts another product in the place of devices. They keep their addresses, names, rooms and the links of their group
/// objects, as far as the new product has objects for them. All of it is one step of the history.
/// </summary>
internal sealed class DeviceReplacement : IDisposable
{
    // What a user sets for a group object. The rest is told by the program.
    private static readonly string[] Settings = ["Description", "DatapointType", "Priority", "ReadFlag", "WriteFlag", "CommunicationFlag", "TransmitFlag", "UpdateFlag", "ReadOnInitFlag"];

    private readonly ProjectWorkspace _model;
    private readonly CatalogEntry? _entry;
    private readonly DeviceSource _source;
    private readonly Dictionary<string, (string New, ReplacementMatch How)> _map = [];

    /// <param name="entry">The product, when it is taken from the catalog.</param>
    /// <param name="source">The device that the settings come from.</param>
    private DeviceReplacement(ProjectWorkspace model, IReadOnlyList<Device> devices, CatalogEntry? entry, DeviceSource source, ReplacementKind kind)
    {
        (_model, Devices, _entry, _source, Kind) = (model, devices, entry, source, kind);
        Present = [.. devices.SelectMany(d => ObjectsOf(d).Where(o => o.Groups.Count > 0)).GroupBy(o => o.Id).Select(g => g.First() with { Groups = [.. g.SelectMany(o => o.Groups).Distinct()] }).OrderBy(o => o.Number)];
        Available = [.. ObjectsOf(source.Device, true).OrderBy(o => o.Number)];
        var isSame = ProgramOf(source.Device) == ProgramOf(devices[0]);
        Guess(isSame);
        IsClear = kind != ReplacementKind.OtherProgram || isSame && Present.All(p => Of(p)?.Id == p.Id);
    }

    private static string? ProgramOf(Device d) => d.Hardware2Program?.ApplicationProgram?.Id;

    /// <summary>Devices can be replaced together when they have the same program.</summary>
    public static bool CanReplace(IReadOnlyList<DomObject> all) => ProgramUpdate.CanUpdate(all);

    /// <summary>A replacement by a product of the catalog. When it is the same program, or a version of it, the settings stay.</summary>
    public static DeviceReplacement By(ProjectWorkspace model, IReadOnlyList<Device> devices, CatalogEntry entry)
    {
        var (present, source) = (ProgramOf(devices[0])!, DeviceSource.Of(model, entry));
        var program = ProgramOf(source.Device) ?? "";
        var kind = program == present ? ReplacementKind.SameProgram
            : program.Split('_')[0] == present.Split('_')[0] && ProgramUpdate.VersionOf(program).Number == ProgramUpdate.VersionOf(present).Number ? ReplacementKind.OtherVersion : ReplacementKind.OtherProgram;
        return new(model, devices, entry, source, kind);
    }

    /// <summary>A replacement by another device, with all its settings. It may be one of the project or of the template library.</summary>
    public static DeviceReplacement By(ProjectWorkspace model, IReadOnlyList<Device> devices, DeviceSource source) => new(model, devices, null, source, ReplacementKind.OtherProgram);

    public void Dispose() => _source.Dispose();

    public IReadOnlyList<Device> Devices { get; }
    /// <summary>The device that takes their place, with the parameters that it brings.</summary>
    public Device Substitute => _source.Device;
    public ReplacementKind Kind { get; }
    /// <summary>Whether each object that has links is there again. Nobody has to look at the assignment then.</summary>
    public bool IsClear { get; }
    /// <summary>The objects of the present devices that have links.</summary>
    public IReadOnlyList<ReplacedObject> Present { get; }
    /// <summary>The objects that the new device shows with its parameters.</summary>
    public IReadOnlyList<ReplacedObject> Available { get; }

    private static IEnumerable<ReplacedObject> ObjectsOf(Device d, bool isActive = false)
    {
        var program = d.Workspace().File.ProgramOf(d.Element()) ?? throw new ValueException($"The application program of {ProjectTree.NameOf(d)} is missing in the project.");
        return (isActive ? d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>() : ProgramUpdate.ObjectsOf(d)).Select(o =>
            new ReplacedObject(program.Short(o.ReferenceId()), o.Number, o.Name, o.ComObjectRef?.Text ?? "", o.FunctionTextOf(), o.ObjectSize, [.. o.Connectors.Of<Connector>().Select(c => c.GroupAddress).Where(g => g != null).Select(g => g.AddressString)]));
    }

    // ------------------------------------------------------------ assigning

    public static bool Fits(ReplacedObject present, ReplacedObject other) => present.Size == other.Size;

    private void Guess(bool isSame)
    {
        var free = Available.ToList();
        void Try(ReplacementMatch how, Func<ReplacedObject, ReplacedObject, bool> isLike)
        {
            foreach (var p in Present.Where(p => !_map.ContainsKey(p.Id)))
                if (free.Where(a => Fits(p, a) && isLike(p, a)).Take(2).ToList() is [var one] && !Present.Any(o => o != p && !_map.ContainsKey(o.Id) && Fits(o, one) && isLike(o, one)))
                {
                    _map[p.Id] = (one.Id, how);
                    free.Remove(one);
                }
        }
        static bool Has(string a, string b) => a.Length > 0 && string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);
        if (isSame) Try(ReplacementMatch.Sure, (p, a) => p.Id == a.Id);
        // The sure ones first, so that no guess takes the place of one.
        Try(ReplacementMatch.Sure, (p, a) => p.Number == a.Number && Has(p.Text, a.Text) && p.Function == a.Function);
        Try(ReplacementMatch.Sure, (p, a) => p.Number == a.Number && Has(p.Name, a.Name) && p.Function == a.Function);
        Try(ReplacementMatch.Guessed, (p, a) => Has(p.Text, a.Text) && Has(p.Function, a.Function));
        Try(ReplacementMatch.Guessed, (p, a) => p.Number == a.Number && (Has(p.Function, a.Function) || Has(p.Text, a.Text)));
    }

    public ReplacedObject? Of(ReplacedObject present) => _map.TryGetValue(present.Id, out var to) ? Available.FirstOrDefault(a => a.Id == to.New) : null;
    public ReplacementMatch HowSure(ReplacedObject present) => _map.TryGetValue(present.Id, out var to) ? to.How : ReplacementMatch.None;

    /// <summary>Assigns an object. Another that had it before loses it.</summary>
    public void Assign(ReplacedObject present, ReplacedObject? to)
    {
        _map.Remove(present.Id);
        if (to == null) return;
        if (!Fits(present, to)) throw new ValueException($"Size mismatch: {to.Title} has {to.SizeText}, {present.Title} has {present.SizeText}.");
        foreach (var other in _map.Where(m => m.Value.New == to.Id).Select(m => m.Key).ToList()) _map.Remove(other);
        _map[present.Id] = (to.Id, ReplacementMatch.Chosen);
    }

    /// <summary>The objects that have nobody to take their links.</summary>
    public IReadOnlyList<ReplacedObject> Lost => Kind == ReplacementKind.OtherProgram ? [.. Present.Where(p => Of(p) == null)] : [];

    private sealed record Saved(string From, string To, Dictionary<string, string> Objects);

    /// <summary>The assignment as a text, for the same replacement in another project.</summary>
    public string Save() => JsonSerializer.Serialize(new Saved(ProgramOf(Devices[0])!, ProgramOf(_source.Device)!, _map.ToDictionary(m => m.Key, m => m.Value.New)), Tidy);
    private static readonly JsonSerializerOptions Tidy = new() { WriteIndented = true };

    /// <returns>How many objects are assigned by it.</returns>
    public int Load(string text)
    {
        Saved? all;
        try { all = JsonSerializer.Deserialize<Saved>(text); } catch (JsonException) { all = null; }
        if (all is not { Objects: { } pairs, From: { } from, To: { } to }) throw new ValueException("The file contains no assignment.");
        static string Kind(string? program) => program is { Length: > 0 } p && p.Contains("_A-", StringComparison.Ordinal) ? $"{p.Split('_')[0]} {ProgramUpdate.VersionOf(p).Number}" : "";
        if (Kind(from) != Kind(ProgramOf(Devices[0])) || Kind(to) != Kind(ProgramOf(_source.Device))) throw new ValueException("The assignment belongs to other products.");
        var count = 0;
        foreach (var p in Present)
            if (pairs.TryGetValue(p.Id, out var id) && Available.FirstOrDefault(a => a.Id == id && Fits(p, a)) is { } a) { Assign(p, a); count++; }
        return count;
    }

    // ------------------------------------------------------------ replacing

    /// <summary>Replaces the devices.</summary>
    /// <returns>What the program update has to say, when that was what was needed.</returns>
    public IReadOnlyList<ProgramReport> Do()
    {
        return _model.Edit("Replace device", () =>
        {
            var reports = Kind == ReplacementKind.OtherVersion ? new ProgramUpdate(_model).Do(Devices, _entry!) : [];
            foreach (var d in Devices)
            {
                if (Kind == ReplacementKind.SameProgram)
                {
                    DeviceSettings.Import(_model.File, _source.Model.File, _source.Device.Element());
                    foreach (var name in new[] { "ProductRefId", "Hardware2ProgramRefId" }) d.Element().SetAttributeValue(name, (string?)_source.Device.Element().Attribute(name));
                }
                else if (Kind == ReplacementKind.OtherProgram) Replace(d);
                Renew(d);
            }
            return reports;
        });
    }

    /// <summary>It is another device now: nothing is loaded into it, and it has another serial number.</summary>
    private void Renew(Device d)
    {
        var (file, xml) = (_model.File, d.Element());
        _model.Forget(xml);
        var most = IpSettings.Tunnels(file, xml);
        var more = xml.Elements().FirstOrDefault(e => e.Name.LocalName == "AdditionalAddresses");
        if (most == 0) more?.Remove(); else more?.Elements().Skip(most).Remove();
        if (!IpSettings.IsFor(file, xml)) xml.Elements().Where(e => e.Name.LocalName == "IPConfig").Remove();
        KnxProject.Changed(xml, "ParametersLoaded");
    }

    private void Replace(Device d)
    {
        var (file, xml) = (_model.File, d.Element());
        var old = file.ProgramOf(xml)!;
        var links = ProgramUpdate.ObjectsOf(d).Where(o => o.Connectors.Count > 0).Select(o => (Id: old.Short(o.ReferenceId()), Xml: new XElement(o.Element()))).ToList();
        var isSecure = d.DeviceSecurityMode;
        DeviceSettings.Copy(_model, xml, _source.Model.File, _source.Device.Element());
        if (isSecure && !d.IsSecureEnabled) throw new ValueException($"{d.IndividualAddressString} uses Data Secure, which the new product does not support. Turn off Data Secure first.");
        var program = file.ProgramOf(xml) ?? throw new ValueException("The new application program is missing in the project.");
        var place = _model.Container(xml, "ComObjectInstanceRefs");
        foreach (var (id, was) in links)
        {
            if (!_map.TryGetValue(id, out var to)) continue;
            var o = place.Elements().FirstOrDefault(e => program.Short(program.Full((string)e.Attribute("RefId")!)) == to.New);
            // The files of older versions write the whole reference.
            if (o == null) place.Add(o = new XElement(_model.Ns + "ComObjectInstanceRef", new XAttribute("RefId", ((string)was.Attribute("RefId")!).StartsWith("M-", StringComparison.Ordinal) ? program.Full(to.New) : to.New)));
            foreach (var a in was.Attributes().Where(a => a.Name.LocalName == "Links" || Settings.Contains(a.Name.LocalName))) o.SetAttributeValue(a.Name, a.Value);
            o.Add(was.Elements().Where(e => e.Name.LocalName == "Connectors"));
        }
        if (!place.HasElements) place.Remove();
        file.Configuration(xml)?.NoteActive();
    }
}
