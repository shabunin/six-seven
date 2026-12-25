using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SixSeven.Core;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts;

/// <summary>The products of manufacturers, and new projects. None of it needs the bus.</summary>
internal sealed partial class AgentTools
{
    /// <summary>How many files that cannot be read are named.</summary>
    private const int MostFailed = 20;

    [McpServerTool(Name = "products", Title = "Products of manufacturers", ReadOnly = true, OpenWorld = false)]
    [Description("Searches the catalog of the program. In a script, project.addProduct(id) brings a product into the project, and then line.addDevice(id) makes a device of it.")]
    public Task<CallToolResult> FindProducts([Description("Words that must all be there: in the name, number, manufacturer, program, description.")] string? search = null, string? manufacturer = null, [Description("Or how it begins.")] string? order_number = null,
        [Description("TP, IP, RF or PL.")] string? medium = null, [Description("Reads a product file (.knxprod) first, or a folder with some, inside the folder of the projects: \"lamps.knxprod\", or \".\" for all.")] string? read = null, int limit = 25, CancellationToken cancel = default) => Reply(async () =>
    {
        var b = new StringBuilder();
        var isOk = true;
        if (!string.IsNullOrWhiteSpace(read))
        {
            var full = projects.Within(read);
            if (!File.Exists(full) && !Directory.Exists(full)) throw new ScriptMistake($"There is no file or folder {read} in {projects.Folder}.");
            var news = await projects.Read(full, cancel);
            isOk = news.Files > news.Failed.Count;
            b.AddLine(news.Files == 0 ? $"There are no product files (.knxprod) in {(full == projects.Folder ? "the folder" : read)}." : $"Read: {Count(news.Products, "product")} from {Count(news.Files - news.Failed.Count, "file")}.");
            if (news.Failed.Count > 0) b.AddLine($"{Count(news.Failed.Count, "file")} cannot be read:{string.Concat(news.Failed.Take(MostFailed).Select(f => $"\n  {Path.GetFileName(f.File)}: {f.Why}"))}{More(news.Failed.Count, MostFailed)}");
            if (new[] { search, manufacturer, order_number, medium }.All(string.IsNullOrWhiteSpace)) return (b.ToString().TrimEnd(), isOk);
        }
        limit = Math.Clamp(limit, 1, 200);
        static bool Has(string all, string? part) => string.IsNullOrWhiteSpace(part) || all.Contains(part.Trim(), StringComparison.CurrentCultureIgnoreCase);
        static string Plain(string number) => number.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var all = projects.Products;
        var found = all.Where(e => e.Matches(words) && Has(e.Manufacturer, manufacturer) && (string.IsNullOrWhiteSpace(medium) || MediaOf(e).Contains(medium.Trim(), StringComparer.OrdinalIgnoreCase))
                && (string.IsNullOrWhiteSpace(order_number) || Plain(e.OrderNumber).StartsWith(Plain(order_number), StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(e => e.Id).OrderBy(e => e.Manufacturer, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.OrderNumber, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (found.Count == 0) b.Append(all.Count == 0 ? "The catalog is empty. Read a product file (.knxprod) of the manufacturer first." : "No product fits. Search with fewer words, or read the product file (.knxprod) of the manufacturer.");
        // The manufacturer stands above its products, and not at each of them.
        foreach (var g in found.Take(limit).GroupBy(e => e.Manufacturer))
        {
            b.AddLine($"{g.Key}:");
            foreach (var e in g) b.AddLine($"  {e.OrderNumber} {e.Name}, program {e.Program}, {string.Join('/', MediaOf(e))}{(e.IsSecure ? ", KNX Data Secure" : "")}, id {e.Id}");
        }
        return (b.ToString().TrimEnd() + More(found.Count, limit, "Search with more words."), isOk);
    });

    private static string[] MediaOf(CatalogEntry e) => [.. e.Medium.Split([' ', ',', '/'], StringSplitOptions.RemoveEmptyEntries).Select(ProductDatabase.MediumName)];

    [McpServerTool(Name = "create_project", Title = "Create a project", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Makes a new project with a backbone and the line 1.1, in a session of its own. It gets a file with save_project. The master data of KNX come out of any product file, so read one with products first when it asks for that.")]
    public Task<CallToolResult> CreateProject(string name, [Description("ip or tp.")] string backbone = "ip", [Description("tp, ip, rf, or none for no line.")] string first_line = "tp", [Description("Levels: three (1/2/3), two (1/515) or free (2563).")] string group_addresses = "three", CancellationToken cancel = default) => Answer(async () =>
    {
        static string One(string what, string given, params (string Word, string Value)[] all) => all.FirstOrDefault(a => a.Word.Equals(given.Trim(), StringComparison.OrdinalIgnoreCase)).Value
            ?? throw new ScriptMistake($"\"{given}\" is not possible for {what}. It is {string.Join(" or ", all.Select(a => a.Word))}.");
        name = name.Trim();
        if (name.Length == 0) throw new ScriptMistake("The project needs a name.");
        var (spine, line) = (One("backbone", backbone, ("ip", "MT-5"), ("tp", "MT-0")), One("first_line", first_line, ("tp", "MT-0"), ("ip", "MT-5"), ("rf", "MT-2"), ("none", "")));
        var style = One("group_addresses", group_addresses, ("three", "ThreeLevel"), ("two", "TwoLevel"), ("free", "Free"));
        var p = await projects.Create(name, style, spine, line.Length == 0 ? null : line, cancel);
        return $"The project {name} is made, and is open in the session {p.Session}. You are {p.Me} there. {p.Level}{MoreRights(p)}";
    });
}
