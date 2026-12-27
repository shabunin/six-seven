using System.Globalization;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A program that a device could have instead of its present one.</summary>
/// <param name="IsSameProduct">The device itself has the order number of this product.</param>
/// <param name="IsMeant">The maker says that it takes the place of the present version.</param>
internal sealed record ProgramChoice(CatalogEntry Entry, bool IsSameProduct, bool IsMeant);

/// <summary>What has become of the settings of a device with its new program.</summary>
/// <param name="Lost">What did not find a place, or has another value now, each with the reason.</param>
/// <param name="Added">Parameters that the old program did not show. They have their default.</param>
internal sealed record ProgramReport(Device Device, int Parameters, int Links, IReadOnlyList<string> Lost, IReadOnlyList<string> Added);

/// <summary>
/// Gives devices another version of their application program, and takes over what they have: parameters, group
/// objects with their texts, flags and links. All of it is one step of the history.
/// </summary>
internal sealed class ProgramUpdate(ProjectWorkspace model)
{
    private static string? ProgramOf(Device d) => d.Hardware2Program?.ApplicationProgram?.Id;

    /// <summary>Devices can be changed together when they have the same program.</summary>
    public static bool CanUpdate(IReadOnlyList<DomObject> all) => all.Count > 0 && all.All(o => o is Device d && ProgramOf(d) != null) && all.Cast<Device>().Select(ProgramOf).Distinct().Count() == 1;

    /// <summary>The version in an identifier such as M-00FA_A-0001-12-ABCD, as people write it: 1.2.</summary>
    public static (string Number, int Version) VersionOf(string program) => program[(program.IndexOf("_A-", StringComparison.Ordinal) + 3)..].Split('-') is [var number, var version, ..]
        && int.TryParse(version, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? (number, v) : ("", -1);
    public static string Text(int version) => $"{version >> 4}.{version & 15}";

    /// <summary>The other versions that are in the project or in the library, the newest first.</summary>
    public IReadOnlyList<ProgramChoice> Choices(Device device, IEnumerable<CatalogEntry> library)
    {
        var present = ProgramOf(device)!;
        var (maker, (number, version)) = (present.Split('_')[0], VersionOf(present));
        var order = device.Product?.OrderNumber;
        // The archive of the project stays open: it is not ours to close.
        var own = new ProductDatabase(model.File.Archive, model.Language).Entries().Select(e => e with { File = "" });
        var found = own.Concat(library).Where(e => e.ManufacturerId == maker && e.ProgramNumber == number && e.Version.Length > 0 && e.Version != Text(version)).DistinctBy(e => e.Id).ToList();
        var meant = new Dictionary<(string, string), bool>();
        bool IsMeant(CatalogEntry e)
        {
            if (meant.TryGetValue((e.File, e.Version), out var known)) return known;
            try
            {
                using var other = e.File.Length > 0 ? KnxArchive.Open(e.File) : null;
                var from = other ?? model.File.Archive;
                var name = from.Names.FirstOrDefault(n => n.StartsWith($"{maker}/{maker}_A-{number}-", StringComparison.OrdinalIgnoreCase) && Text(VersionOf(n.Split('/')[1]).Version) == e.Version);
                var replaces = name == null ? null : from.Attributes(name, "ApplicationProgram")?.GetValueOrDefault("ReplacesVersions");
                return meant[(e.File, e.Version)] = replaces?.Split(' ').Contains($"{version}") == true;
            }
            catch (Exception x) when (x is IOException or InvalidDataException or UnauthorizedAccessException) { return meant[(e.File, e.Version)] = false; }
        }
        static int Order(CatalogEntry e) => e.Version.Split('.') is [var a, var b] && int.TryParse(a, out var x) && int.TryParse(b, out var y) ? x * 16 + y : 0;
        return [.. found.Select(e => new ProgramChoice(e, e.OrderNumber == order, IsMeant(e))).OrderByDescending(c => c.IsSameProduct).ThenByDescending(c => Order(c.Entry)).ThenBy(c => c.Entry.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Changes the program of the devices.</summary>
    /// <exception cref="ValueException">It cannot be done; nothing has been changed then.</exception>
    public IReadOnlyList<ProgramReport> Do(IReadOnlyList<Device> devices, CatalogEntry to) => model.Edit("Update application program", () =>
    {
        if (to.File.Length > 0) { using var from = KnxArchive.Open(to.File); model.File.Import(from, to.Id); }
        var item = model.File.FindProduct(to.Id) ?? throw new ValueException($"The product {to.Name} is no longer in the file.");
        var (product, program) = ((string)item.Attribute("ProductRefId")!, (string?)item.Attribute("Hardware2ProgramRefId") ?? throw new ValueException($"{to.Name} has no application program."));
        return (IReadOnlyList<ProgramReport>)[.. devices.Select(d => Do(d, product, program))];
    });

    // ------------------------------------------------------------ one device

    /// <summary>What a group object was, as far as it helps to find it again.</summary>
    private sealed record Had(XElement Xml, string Short, uint Number, string Name, string Text, string Function, ObjectSize Size, bool IsActive, IReadOnlyList<string> Groups);

    private ProgramReport Do(Device d, string product, string hardware2Program)
    {
        var (file, ns, xml) = (model.File, model.Ns, d.Element());
        var old = file.ProgramOf(xml) ?? throw new ValueException($"The application program of {d.IndividualAddressString} is missing in the project.");
        var before = new DeviceConfiguration(file, xml, old);
        var (values, shown) = (before.Values(), before.Shown());
        var objects = ObjectsOf(d).Where(o => o.IsActive || o.Element().Parent != null).Select(o => new Had(new XElement(o.Element()), old.Short(o.ReferenceId()), o.Number, o.Name,
            o.ComObjectRef?.Text ?? "", o.ComObjectRef?.FunctionText ?? "", o.ObjectSize, o.IsActive, [.. o.Connectors.Of<Connector>().Select(c => c.GroupAddress.AddressString)])).ToList();
        var mask = (string?)old.Xml.Attribute("MaskVersion");
        var isSecure = d.DeviceSecurityMode;

        xml.SetAttributeValue("ProductRefId", product);
        xml.SetAttributeValue("Hardware2ProgramRefId", hardware2Program);
        var program = file.ProgramOf(xml) ?? throw new ValueException("The new application program is missing in the project.");
        if (program.Id == old.Id) throw new ValueException($"{d.IndividualAddressString} already has this application program.");
        if (isSecure && !d.IsSecureEnabled) throw new ValueException($"{d.IndividualAddressString} uses Data Secure, which the new program does not support. Turn off Data Secure first.");
        // What follows from the parameters is made again. What an app keeps with the device stays, and so do its keys.
        foreach (var part in new[] { "ParameterInstanceRefs", "ComObjectInstanceRefs", "ModuleInstances", "GroupObjectTree" }) xml.Element(ns + part)?.Remove();
        Channels(xml, old, program);

        var (lost, added) = (new List<string>(), new List<string>());
        if ((string?)program.Xml.Attribute("MaskVersion") is var now && now != mask) lost.Add($"Different mask version: {now?[3..]} instead of {mask?[3..]}. Check the compatibility before the download.");
        var (kept, others) = Parameters(d, old, program, values, shown, lost);
        var configuration = new DeviceConfiguration(file, xml, program);
        var (after, present) = (configuration.Shown(), configuration.Values());
        foreach (var p in after.Parameters.Distinct().Where(p => !others.Contains(p) && program.Access(p) == "ReadWrite" && program.TextOf(p) is { Length: > 0 }))
            added.Add($"{program.TextOf(p)}: {program.Format(p).Show(program.Dynamic.Value(p, present))}");
        var links = Objects(d, old, program, objects, lost);
        configuration.NoteActive();

        foreach (var flag in new[] { "ApplicationProgramLoaded", "MediumConfigLoaded", "CommunicationPartLoaded", "LoadedImage", "CheckSums" }) xml.SetAttributeValue(flag, null);
        KnxProject.Changed(xml, "ParametersLoaded");
        return new(d, kept, links, lost, added);
    }

    private static void Channels(XElement device, ProgramPart old, ProgramPart program)
    {
        var known = program.Xml.Descendants().Where(e => e.Name.LocalName == "Channel").Select(e => (string?)e.Attribute("Id")).ToHashSet();
        foreach (var c in device.Elements().Where(e => e.Name.LocalName == "ChannelInstances").Elements().ToList())
        {
            var id = (string?)c.Attribute("RefId") ?? "";
            var now = program.Full(old.Short(id));
            if (!known.Contains(DynamicPart.Definition(now))) c.Remove();
            else if (id.StartsWith(old.Id, StringComparison.Ordinal)) c.SetAttributeValue("RefId", now);
        }
    }

    // ------------------------------------------------------------ parameters

    private (int Kept, HashSet<string> Known) Parameters(Device d, ProgramPart old, ProgramPart program, DeviceValues values, Shown shown, List<string> lost)
    {
        var (file, xml) = (model.File, d.Element());
        static string Name(ProgramPart p, string reference) => (string?)p.Dynamic.Parameter(reference)?.Attribute("Name") ?? "";
        ILookup<string, string>? named = null;

        string? Find(string reference)
        {
            // Makers keep the numbers of what they do not change. The name or the text must say that it is the same.
            var same = program.Full(old.Short(reference));
            if (program.Dynamic.Knows(same) && (Name(old, reference) == Name(program, same) || old.TextOf(reference) is { Length: > 0 } text && text == program.TextOf(same))) return same;
            if (DynamicPart.Definition(reference) != reference || Name(old, reference) is not { Length: > 0 } name) return null;
            named ??= program.Xml.Descendants().Where(e => e.Name.LocalName == "ParameterRef").Select(e => (string)e.Attribute("Id")!).Where(id => !id.Contains("_MD-", StringComparison.Ordinal)).ToLookup(id => Name(program, id));
            var found = named[name].ToList();
            if (found.Count > 1) found = [.. found.Where(id => program.TextOf(id) == old.TextOf(reference))];
            return found.Count == 1 ? found[0] : null;
        }

        var (wanted, known) = (new Dictionary<string, string>(), new HashSet<string>());
        var from = new Dictionary<string, (string Reference, string Value)>();
        foreach (var reference in shown.Parameters.Concat(values.Keys).Distinct())
        {
            var isSeen = shown.ParameterSet.Contains(reference);
            // What the program works out for itself, the new one does too.
            if (!old.Dynamic.Knows(reference) || old.Access(reference) != "ReadWrite") continue;
            var value = old.Dynamic.Value(reference, values);
            // Hidden values are only worth a word when the user has changed them; and then they are kept silently.
            var isOwn = isSeen && !old.IsSame(reference, value, old.Dynamic.Default(reference));
            string Said() => $"{old.TextOf(reference) ?? Name(old, reference)}: {old.Format(reference).Show(value)}";
            if (Find(reference) is not { } to) { if (isOwn) lost.Add($"Parameter {Said()} – not available in the new program"); continue; }
            known.Add(to);
            if (Fit(old, reference, value, program, to) is not { } fits) { if (isSeen) lost.Add($"Parameter {Said()} – value not allowed in the new program"); continue; }
            if (from.TryAdd(to, (reference, value))) wanted[to] = fits;
        }

        // First all of them at once: one may bring up others, and a check may look at several.
        foreach (var (to, value) in wanted)
            if (!program.IsSame(to, value, program.Dynamic.Default(to)))
                file.Container(xml, "ParameterInstanceRefs").Add(new XElement(file.Ns + "ParameterInstanceRef", new XAttribute("RefId", to), new XAttribute("Value", value)));
        d.Begin();
        // The program may have set some of them itself as they came into view. The user's value counts.
        var configuration = new DeviceConfiguration(file, xml, program);
        var (last, seen) = (configuration.Values(), configuration.Shown());
        for (var round = 0; round < 2; round++)
            foreach (var (to, value) in wanted)
            {
                if (!seen.ParameterSet.Contains(to) || program.IsSame(to, program.Dynamic.Value(to, last), value)) continue;
                try { configuration.Set([new(to, value)], true); }
                catch (ValueException) { continue; }
                (last, seen) = (configuration.Values(), configuration.Shown());
            }
        var kept = 0;
        foreach (var (to, value) in wanted.Where(w => shown.ParameterSet.Contains(from[w.Key].Reference)))
        {
            var (reference, was) = from[to];
            var isDefault = old.IsSame(reference, was, old.Dynamic.Default(reference));
            if (!seen.ParameterSet.Contains(to)) { if (!isDefault) lost.Add($"Parameter {old.TextOf(reference) ?? Name(old, reference)}: {old.Format(reference).Show(was)} – hidden in the new program with these settings"); }
            else if (program.IsSame(to, program.Dynamic.Value(to, last), value)) kept++;
            else lost.Add($"Parameter {program.TextOf(to) ?? Name(program, to)}: {old.Format(reference).Show(was)} – set to {program.Format(to).Show(program.Dynamic.Value(to, last))} by the new program");
        }
        return (kept, known);
    }

    /// <summary>The value for the new program: of a choice the one with the same text, or else the same value if it is allowed.</summary>
    private static string? Fit(ProgramPart old, string reference, string value, ProgramPart program, string to)
    {
        var (was, now) = (old.Format(reference), program.Format(to));
        if (was.Kind == ValueKind.Choice && now.Kind == ValueKind.Choice)
        {
            var text = was.Choices.FirstOrDefault(c => c.Value == value)?.Text;
            if (now.Choices.Any(c => c.Value == value && c.Text == text)) return value;
            if (text != null && now.Choices.Where(c => c.Text == text).ToList() is [var one]) return one.Value;
            // The same number with a text that the old one had for another number means something else.
            if (now.Choices.FirstOrDefault(c => c.Value == value) is not { } other || was.Choices.Any(c => c.Text == other.Text)) return null;
        }
        try { return now.Check(value); }
        catch (ValueException) { return null; }
    }

    // ------------------------------------------------------------ group objects

    /// <summary>All group objects, also those of modules, which the list of the device leaves out.</summary>
    internal static IEnumerable<ComObjectInstanceRef> ObjectsOf(Device d) => d.ComObjectInstanceRefs.Of<ComObjectInstanceRef>()
        .Concat(d.ModuleInstances.Of<ModuleInstance>().SelectMany(m => m.ComObjectInstanceRefs.Of<ComObjectInstanceRef>()))
        .Concat(d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>()).DistinctBy(o => o.ReferenceId());

    private int Objects(Device d, ProgramPart old, ProgramPart program, List<Had> objects, List<string> lost)
    {
        var all = ObjectsOf(d).ToList();
        var active = all.Where(o => o.IsActive).ToList();
        var taken = new HashSet<string>();
        var links = 0;
        static string Named(ComObjectInstanceRef o) => o.Name;
        ComObjectInstanceRef? Only(IEnumerable<ComObjectInstanceRef> some) => some.Where(o => !taken.Contains(o.ReferenceId())).Take(2).ToList() is [var one] ? one : null;
        bool IsLike(Had h, ComObjectInstanceRef o) => h.Name.Length > 0 && Named(o) == h.Name || (o.ComObjectRef?.Text ?? "") == h.Text && (o.ComObjectRef?.FunctionText ?? "") == h.Function;

        var found = new Dictionary<Had, ComObjectInstanceRef>();
        void Try(Func<Had, ComObjectInstanceRef?> how)
        {
            foreach (var h in objects.Where(h => !found.ContainsKey(h)).ToList())
                if (how(h) is { } o && taken.Add(o.ReferenceId())) found[h] = o;
        }
        // The sure ones first, so that no guess takes the place of one.
        Try(h => (h.IsActive ? active : all).FirstOrDefault(o => program.Short(o.ReferenceId()) == h.Short && o.ObjectSize == h.Size && (IsLike(h, o) || o.Number == h.Number && (o.FunctionTextOf() == h.Function || h.Text.Length > 0 && o.ComObjectRef?.Text == h.Text))));
        Try(h => !h.IsActive ? null : Only(active.Where(o => o.Number == h.Number && o.ObjectSize == h.Size && (IsLike(h, o) || o.FunctionTextOf() == h.Function))));
        Try(h => !h.IsActive ? null : Only(active.Where(o => o.ObjectSize == h.Size && h.Name.Length > 0 && Named(o) == h.Name && (o.ComObjectRef?.Text ?? "") == h.Text && o.FunctionTextOf() == h.Function)));

        foreach (var h in objects)
        {
            if (!found.TryGetValue(h, out var o))
            {
                if (h.Groups.Count > 0) lost.Add($"Object {h.Number} {h.Text} {h.Function}".TrimEnd() + $" – not available, links removed: {string.Join(", ", h.Groups)}");
                continue;
            }
            links += h.Groups.Count;
            // Only what the project has of its own: the rest is told by the program.
            if (h.Xml.Attributes().All(a => a.Name.LocalName == "RefId") && !h.Xml.HasElements) continue;
            var e = new XElement(h.Xml);
            e.SetAttributeValue("RefId", ((string)h.Xml.Attribute("RefId")!).StartsWith("M-", StringComparison.Ordinal) ? o.ReferenceId() : program.Short(o.ReferenceId()));
            model.Container(d.Element(), "ComObjectInstanceRefs").Add(e);
        }
        return links;
    }
}

internal static class ProgramUpdateParts
{
    /// <summary>What the program says that the object does, not what the user has written.</summary>
    public static string FunctionTextOf(this ComObjectInstanceRef o) => o.ComObjectRef?.FunctionText ?? "";
}
