using System.Globalization;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>A product as the catalog offers it.</summary>
/// <param name="Id">The identifier of the element CatalogItem.</param>
/// <param name="Sections">The sections of the catalog around it, the outermost first.</param>
public sealed record CatalogEntry(string Id, string ManufacturerId, string Manufacturer, string Name, string Number, string Description, string OrderNumber, string Product, string Program, string Medium, IReadOnlyList<string> Sections)
{
    /// <summary>The file that has it.</summary>
    public string File { get; init; } = "";
    /// <summary>Its application can use KNX Data Secure.</summary>
    public bool IsSecure { get; init; }
    [JsonIgnore] public string ProgramNumber => Program.Split(' ')[0];
    [JsonIgnore] public string Version => Program.Split(" V") is [_, var v] ? v : "";
    /// <summary>All that a search looks at.</summary>
    public bool Matches(IEnumerable<string> words) => words.All(w => new[] { Name, OrderNumber, Manufacturer, Description, Product, Program }.Concat(Sections).Any(t => t.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
}

/// <summary>The products of a file: of a product database (.knxprod), or of a project.</summary>
public sealed class ProductDatabase(KnxArchive archive, CultureInfo? language = null) : IDisposable
{
    private readonly CultureInfo _language = language ?? CultureInfo.CurrentUICulture;

    public KnxArchive Archive { get; } = archive;
    public static ProductDatabase Open(string path, CultureInfo? language = null) => new(KnxArchive.Open(path), language);
    public void Dispose() => Archive.Dispose();

    /// <summary>The names of the files that have catalogs.</summary>
    private IEnumerable<string> Catalogs => Archive.Names.Where(n => n.StartsWith("M-", StringComparison.OrdinalIgnoreCase) && n.EndsWith("/Catalog.xml", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();

    public IEnumerable<CatalogEntry> Entries()
    {
        foreach (var name in Catalogs)
        {
            var id = name.Split('/')[0];
            if (Archive.Document(name) is not { } catalog || Archive.Document(id + "/Hardware.xml") is not { } hardware) continue;
            var (texts, named) = (new Translations(catalog, _language), new Translations(hardware, _language));
            var parts = new Dictionary<string, XElement>();
            foreach (var e in hardware.Descendants().Where(e => e.Name.LocalName is "Product" or "Hardware2Program")) if ((string?)e.Attribute("Id") is { } i) parts[i] = e;
            var manufacturer = ManufacturerName(id);
            var secure = new Dictionary<string, bool>();
            bool IsSecure(XElement? program)
            {
                if (ProgramId(program) is not { } p) return false;
                if (!secure.TryGetValue(p, out var is_)) secure[p] = is_ = Archive.Attributes($"{p.Split('_')[0]}/{p}.xml", "ApplicationProgram")?.GetValueOrDefault("IsSecureEnabled") is "true" or "1";
                return is_;
            }
            foreach (var item in catalog.Descendants().Where(e => e.Name.LocalName == "CatalogItem"))
            {
                var product = parts.GetValueOrDefault((string?)item.Attribute("ProductRefId") ?? "");
                var program = parts.GetValueOrDefault((string?)item.Attribute("Hardware2ProgramRefId") ?? "");
                yield return new CatalogEntry((string?)item.Attribute("Id") ?? "", id, manufacturer, texts.Read(item, "Name") ?? "", (string?)item.Attribute("Number") ?? "", texts.Read(item, "VisibleDescription") ?? "",
                    (string?)product?.Attribute("OrderNumber") ?? "", named.Read(product, "Text") ?? "", ProgramName(program), Medium((string?)program?.Attribute("MediumTypes")),
                    [.. item.Ancestors().Where(a => a.Name.LocalName == "CatalogSection").Reverse().Select(a => texts.Read(a, "Name") ?? "")]) { File = Archive.Path ?? "", IsSecure = IsSecure(program) };
            }
        }
    }

    /// <summary>The number and the version of a program, as its identifier has them: the program itself may be large.</summary>
    private static string? ProgramId(XElement? program) => (string?)program?.Elements().FirstOrDefault(e => e.Name.LocalName == "ApplicationProgramRef")?.Attribute("RefId");

    private static string ProgramName(XElement? program)
    {
        var id = ProgramId(program);
        if (id?.Split('_')[^1].Split('-') is not ["A", var number, var version, ..] || !int.TryParse(version, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return "";
        return $"{number} V{v >> 4}.{v & 15}";
    }

    private static string Medium(string? types) => string.Join(", ", (types ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(MediumName));
    public static string MediumName(string id) => id switch { "MT-0" => "TP", "MT-1" => "PL", "MT-2" => "RF", "MT-5" => "IP", _ => id };

    private string ManufacturerName(string id) => Archive.Document("knx_master.xml")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Manufacturer" && (string?)e.Attribute("Id") == id) is { } m ? (string?)m.Attribute("Name") ?? id : id;
}
