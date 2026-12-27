using System.Globalization;
using System.Xml.Linq;

namespace SixSeven.Core;

// New projects, and products that are brought into a project.
public sealed partial class KnxProject
{
    // ------------------------------------------------------------ a new project

    /// <param name="master">The file knx_master.xml: it belongs to KNX, so it has to come from another project or a product database.</param>
    /// <param name="style">ThreeLevel, TwoLevel or Free.</param>
    /// <param name="backbone">The medium of the backbone line: MT-5 is IP, MT-0 is twisted pair.</param>
    /// <param name="line">The medium of the line 1.1, or null for a project with the backbone only.</param>
    public static KnxProject Create(string name, byte[] master, string style = "ThreeLevel", string backbone = "MT-5", string? line = "MT-0")
    {
        using var reader = new MemoryStream(master);
        var root = XDocument.Load(reader).Root!;
        if (root.Element(root.Name.Namespace + "MasterData") == null) throw new InvalidDataException("The file contains no KNX master data.");
        var archive = KnxArchive.New();
        archive.Write("knx_master.xml", master);
        var p = Empty(archive, root.Name.Namespace, name, style);
        var ns = p.Ns;
        var installation = p.Data.Descendants(ns + "Installation").First();
        p.History.Quietly(() =>
        {
            // ETS begins with a backbone and one line too.
            var topology = p.Container(installation, "Topology");
            foreach (var (address, type) in new[] { (0, backbone), (1, line) })
            {
                if (type == null) continue;
                XElement New(string element, string kind, params object?[] content) => new(ns + element, new XAttribute("Id", p.NewId(installation, kind)), content, p.NumberOfNew());
                var area = New("Area", "A", new XAttribute("Address", address), new XAttribute("Name", address == 0 ? "Backbone area" : "New area"));
                var first = New("Line", "L", new XAttribute("Address", address), new XAttribute("Name", address == 0 ? "Backbone line" : "New line"));
                topology.Add(area);
                area.Add(first);
                if (p.SchemaVersion >= 21) first.Add(New("Segment", "S", new XAttribute("Number", "0"), new XAttribute("MediumTypeRefId", type)));
                else first.SetAttributeValue("MediumTypeRefId", type);
            }
        });
        return p;
    }

    /// <summary>The products of a file, as if a project had them that has nothing else. It is not meant to be saved.</summary>
    public static KnxProject Around(KnxArchive products)
    {
        if (products.Names.Any(n => n.StartsWith("P-", StringComparison.OrdinalIgnoreCase) && n.EndsWith("/0.xml", StringComparison.OrdinalIgnoreCase))) return new KnxProject(products);
        var root = products.Document("knx_master.xml")?.Root ?? throw new InvalidDataException("The file contains no KNX master data.");
        return Empty(products, root.Name.Namespace, "Products", "ThreeLevel");
    }

    private static KnxProject Empty(KnxArchive archive, XNamespace ns, string name, string style)
    {
        var id = "P-" + Random.Shared.Next(1, 0x10000).ToString("X4", CultureInfo.InvariantCulture);
        var now = Now;
        XDocument File(params object?[] content) => new(new XDeclaration("1.0", "utf-8", null), new XElement(ns + "KNX",
            new XAttribute(XNamespace.Xmlns + "xsi", "http://www.w3.org/2001/XMLSchema-instance"), new XAttribute(XNamespace.Xmlns + "xsd", "http://www.w3.org/2001/XMLSchema"),
            new XAttribute("CreatedBy", "SixSeven"), new XAttribute("ToolVersion", "1.0"), new XElement(ns + "Project", new XAttribute("Id", id), content)));
        archive.Write(id + "/0.xml", File(new XElement(ns + "Installations", new XElement(ns + "Installation", new XAttribute("Name", ""), new XAttribute("BCUKey", "4294967295"), new XAttribute("IPRoutingLatencyTolerance", "2000"),
            new XElement(ns + "Topology"), new XElement(ns + "Locations"), new XElement(ns + "GroupAddresses", new XElement(ns + "GroupRanges"))))));
        archive.Write(id + "/project.xml", File(new XElement(ns + "ProjectInformation", new XAttribute("Name", name), new XAttribute("GroupAddressStyle", style), new XAttribute("LastModified", now),
            new XAttribute("ProjectStart", now), new XAttribute("Comment", ""), new XAttribute("LastUsedPuid", "0"), new XAttribute("Guid", Guid.NewGuid()))));
        return new KnxProject(archive);
    }

    // ------------------------------------------------------------ products

    /// <summary>Brings a product with all that belongs to it into the project, unless it is there already.</summary>
    /// <param name="item">The identifier of the element CatalogItem.</param>
    public void Import(KnxArchive from, string item)
    {
        if (FindProduct(item) is { } known && FindProduct((string?)known.Attribute("ProductRefId")) != null && ProgramsOf((string?)known.Attribute("Hardware2ProgramRefId")).All(p => Archive.Has(FileOf(p)))) return;
        var id = item.Split('_')[0];
        XDocument Other(string name) => from.Document($"{id}/{name}") ?? throw new InvalidDataException($"The file {name} is missing in the product database.");
        var (catalog, hardware) = (Other("Catalog.xml"), Other("Hardware.xml"));
        var wanted = catalog.Descendants().FirstOrDefault(e => e.Name.LocalName == "CatalogItem" && (string?)e.Attribute("Id") == item) ?? throw new InvalidDataException($"{item} is missing in the product database.");
        XElement Part(string attribute) => hardware.Descendants().FirstOrDefault(e => (string?)e.Attribute("Id") == (string?)wanted.Attribute(attribute)) ?? throw new InvalidDataException($"The hardware of {item} is missing in the product database.");
        var parts = new List<XElement> { Part("ProductRefId") };
        if (wanted.Attribute("Hardware2ProgramRefId") != null) parts.Add(Part("Hardware2ProgramRefId"));
        Import(from, id, catalog, hardware, [wanted], parts);
    }

    /// <summary>Brings all products with the same hardware into the project, with what the catalog has of them.</summary>
    /// <param name="hardware">The identifier of the element Hardware.</param>
    public void ImportHardware(KnxArchive from, string hardware)
    {
        var id = hardware.Split('_')[0];
        var all = from.Document($"{id}/Hardware.xml");
        var parts = all?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Hardware" && (string?)e.Attribute("Id") == hardware)?.Descendants().Where(e => e.Name.LocalName is "Product" or "Hardware2Program").ToList();
        if (parts is not { Count: > 0 }) throw new InvalidDataException($"Hardware {hardware} does not exist.");
        if (parts.All(p => FindProduct((string?)p.Attribute("Id")) != null)) return;
        var ids = parts.Select(p => (string?)p.Attribute("Id")).ToHashSet();
        var catalog = from.Document($"{id}/Catalog.xml");
        Import(from, id, catalog, all!, catalog?.Descendants().Where(e => e.Name.LocalName == "CatalogItem" && ids.Contains((string?)e.Attribute("ProductRefId"))).ToList() ?? [], parts);
    }

    private void Import(KnxArchive from, string id, XDocument? catalog, XDocument hardware, List<XElement> items, List<XElement> parts)
    {
        var programs = parts.Descendants().Where(e => e.Name.LocalName == "ApplicationProgramRef").Select(e => (string)e.Attribute("RefId")!).ToList();

        History.Do("Import", () =>
        {
            var languages = Languages();
            var files = new List<(string Name, XDocument Data)>();
            foreach (var p in programs.Where(p => !Archive.Has(FileOf(p)))) files.Add((FileOf(p), Own(from.Document(FileOf(p)) ?? throw new InvalidDataException($"The program {p} is missing in the product database."), languages)));
            NeedMaster(from, id, files.Select(f => (string?)f.Data.Descendants().FirstOrDefault(e => e.Name.LocalName == "ApplicationProgram")?.Attribute("MaskVersion")).OfType<string>());
            var pictures = parts.Concat(items).SelectMany(e => e.DescendantsAndSelf()).Concat(files.SelectMany(f => f.Data.Descendants())).SelectMany(e => e.Attributes()).Select(a => a.Value)
                .Where(v => v.StartsWith("M-", StringComparison.Ordinal) && v.Contains("_BG-", StringComparison.Ordinal) && !v.Contains(' ')).Distinct().ToList();
            foreach (var group in pictures.GroupBy(p => p.Split('_')[0])) ImportBaggages(from, group.Key, [.. group], languages);
            foreach (var (name, data) in files) SetFile(name, Bytes(data));
            Merge($"{id}/Hardware.xml", hardware, parts, languages);
            if (items.Count > 0) Merge($"{id}/Catalog.xml", catalog!, items, languages);
        });
    }

    private static string FileOf(string program) => $"{program.Split('_')[0]}/{program}.xml";
    private IEnumerable<string> ProgramsOf(string? hardware2Program) => FindProduct(hardware2Program)?.Elements().Where(e => e.Name.LocalName == "ApplicationProgramRef").Select(e => (string)e.Attribute("RefId")!) ?? [];

    /// <summary>The languages that products are brought in with: those that the project has already, that of the user, and English.</summary>
    private HashSet<string> Languages()
    {
        var all = ManufacturerIds.Select(m => Archive.Document(m + "/Hardware.xml")).OfType<XDocument>().SelectMany(d => d.Descendants()).Where(e => e.Name.LocalName == "Language").Select(e => (string?)e.Attribute("Identifier") ?? "").ToHashSet();
        // The first product may have had fewer than the next one has.
        all.UnionWith([Language.Name, "en-US"]);
        return all;
    }

    /// <summary>A file of another archive as this project has its files: with its version of the schema and its languages.</summary>
    private XDocument Own(XDocument d, HashSet<string> languages)
    {
        var copy = new XDocument(d);
        copy.Root!.ReplaceAttributes(Data.Document!.Root!.Attributes());
        foreach (var e in copy.Descendants()) e.Name = Ns + e.Name.LocalName;
        // The manufacturer may have written for another country with the same language.
        copy.Descendants(Ns + "Language").Where(l => (string?)l.Attribute("Identifier") is var i && !languages.Any(own => Translations.IsSame(own, i ?? ""))).Remove();
        // ETS leaves these out as well.
        foreach (var e in copy.Descendants(Ns + "Product")) e.SetAttributeValue("VisibleDescription", null);
        return copy;
    }

    private static byte[] Bytes(XDocument d)
    {
        var m = new MemoryStream();
        KnxArchive.Write(d, m);
        return m.ToArray();
    }

    /// <summary>A file that comes into the archive, changes or goes, as a part of the history.</summary>
    public void SetFile(string name, byte[]? data)
    {
        var old = Archive.Read(name);
        if (data == null) Archive.Delete(name); else Archive.Write(name, data);
        IsChanged = true;
        History.Add("", new FileEdit(name, old, data));
    }

    /// <summary>Where the data lie that an app keeps with a device.</summary>
    /// <param name="id">The identifier of their element.</param>
    public string BinaryFile(string id) => $"{Id}/BinaryData/{id}.dat";

    /// <summary>The identifier of the element that a file with such data belongs to; null for any other file.</summary>
    internal string? DataOf(string file) => BinaryFile("|").Split('|') is [var first, var last] && file.StartsWith(first, StringComparison.OrdinalIgnoreCase) && file.EndsWith(last, StringComparison.OrdinalIgnoreCase) ? file[first.Length..^last.Length] : null;

    /// <summary>Whether a file belongs to the products, or to KNX itself, and not to the project.</summary>
    internal static bool IsOfProducts(string file) => file.StartsWith("M-", StringComparison.OrdinalIgnoreCase) || file == "knx_master.xml";

    /// <summary>Whether a file is the project itself, as P-0001/0.xml. Such a one changes by its parts, and never as a whole. What a user has added lies deeper.</summary>
    internal static bool IsOfProject(string file) => file.StartsWith("P-", StringComparison.OrdinalIgnoreCase) && file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && file.AsSpan().Count('/') == 1;

    /// <summary>Brings a file of the products again, after somebody else may have brought it too. What is there stays.</summary>
    internal void Bring(string file, byte[] data)
    {
        if (!Archive.Has(file)) { SetFile(file, data); return; }
        var isMaster = file == "knx_master.xml";
        // A program or a picture never changes.
        if (!isMaster && file.Split('/')[^1] is not ("Hardware.xml" or "Catalog.xml" or "Baggages.xml")) return;
        using var s = new MemoryStream(data, false);
        var root = KnxArchive.Read(s).Root!;
        if (!isMaster)
        {
            var there = Archive.Document(file)!;
            Watch(there);
            Join(there.Root!, root);
        }
        else if ((int?)root.Elements().First().Attribute("Version") > (int?)Master.Attribute("Version")) SetFile(file, data);
    }

    /// <summary>Brings some elements of a file into that of this project, with what is around them and with their translations.</summary>
    private void Merge(string name, XDocument from, List<XElement> parts, HashSet<string> languages)
    {
        var around = parts.SelectMany(p => p.Ancestors()).ToHashSet();
        var ids = parts.SelectMany(p => p.DescendantsAndSelf()).Concat(around).Select(e => (string?)e.Attribute("Id")).OfType<string>().ToHashSet();
        bool IsMeant(XElement e) => ids.Contains((string?)e.Attribute("RefId") ?? "");
        XElement? Copy(XElement e) => e.Name.LocalName switch
        {
            _ when parts.Contains(e) => new(e),
            _ when around.Contains(e) => new(e.Name, e.Attributes(), e.Elements().Select(Copy)),
            "Languages" or "Language" => new(e.Name, e.Attributes(), e.Elements().Select(Copy)),
            "TranslationUnit" when e.Elements().Any(IsMeant) => new(e.Name, e.Attributes(), e.Elements().Where(IsMeant)),
            _ => null,
        };
        var copy = new XDocument(Copy(from.Root!));
        var own = Own(copy, languages);
        if (Archive.Document(name) is not { } to) { SetFile(name, Bytes(own)); return; }
        Watch(to);
        Join(to.Root!, own.Root!);
    }

    /// <summary>Adds what is missing; elements with the same name and identifier are the same.</summary>
    internal static void Join(XElement to, XElement from)
    {
        static string Key(XElement e) => e.Name.LocalName + "|" + ProjectParts.ProductKey(e);
        var known = to.Elements().GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var e in from.Elements()) if (known.TryGetValue(Key(e), out var same)) Join(same, e); else ProjectParts.Place(to, new XElement(e));
    }

    private void ImportBaggages(KnxArchive from, string manufacturer, List<string> ids, HashSet<string> languages)
    {
        var name = manufacturer + "/Baggages.xml";
        if (from.Document(name) is not { } all) return;
        var wanted = all.Descendants().Where(e => e.Name.LocalName == "Baggage" && ids.Contains((string?)e.Attribute("Id") ?? "")).ToList();
        if (wanted.Count == 0) return;
        foreach (var b in wanted)
        {
            var file = string.Join('/', new[] { manufacturer, "Baggages", ((string?)b.Attribute("TargetPath") ?? "").Replace('\\', '/').Trim('/'), (string?)b.Attribute("Name") }.Where(p => !string.IsNullOrEmpty(p)));
            if (!Archive.Has(file) && from.Read(file) is { } data) SetFile(file, data);
        }
        Merge(name, all, wanted, languages);
    }

    /// <summary>Products may be newer than the master data of the project. Then those of the product database are taken over.</summary>
    private void NeedMaster(KnxArchive from, string manufacturer, IEnumerable<string> masks)
    {
        var missing = masks.Append(manufacturer).Where(i => FindMaster(i) == null).ToList();
        if (missing.Count == 0) return;
        if (from.Document("knx_master.xml") is not { } other || !missing.All(i => other.Descendants().Any(e => (string?)e.Attribute("Id") == i)) || (int?)other.Root!.Elements().First().Attribute("Version") <= (int?)Master.Attribute("Version"))
            throw new InvalidDataException($"Missing in the master data of the project: {string.Join(", ", missing)}.");
        var renamed = new XDocument(other);
        foreach (var e in renamed.Descendants()) e.Name = Ns + e.Name.LocalName;
        SetFile("knx_master.xml", Bytes(renamed));
    }
}
