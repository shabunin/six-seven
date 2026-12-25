using System.Text.RegularExpressions;
using System.Xml.Linq;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>
/// How ETS writes its files, learned from files that it has written: which attributes an element has, which of them are
/// always there, what their values look like, and in which order elements stand. It says what is different in a file of ours.
/// </summary>
internal sealed partial class EtsHabits
{
    private static SortedDictionary<string, int>? Strange(EtsHabits? habits, KnxArchive a)
    {
        if (habits?.Check(a) is not { } all) return null;
        foreach (var (what, count) in Products.Check(a)) all[what] = count;
        return all;
    }

    private sealed class Known
    {
        public int Count;
        public readonly Dictionary<string, (int Count, HashSet<string> Shapes)> Attributes = [];
        public readonly HashSet<string> Children = [];
        public readonly HashSet<(string, string)> Before = [];
        public bool HasText;
    }

    /// <summary>What people write themselves, and may leave out.</summary>
    private static readonly HashSet<string> Free = ["Name", "Text", "Description", "Comment", "Value"];
    /// <summary>What these projects always have only because of how they were made.</summary>
    private static readonly HashSet<string> Optional = ["Links", "DefaultLine", "DatapointType", "GroupObjectInstances"];
    /// <summary>Usual parts of a project that a small one may do without.</summary>
    private static readonly HashSet<string> Usual = ["Space/DeviceInstanceRef", "Space/Space", "Buildings/BuildingPart", "BuildingPart/BuildingPart", "BuildingPart/DeviceInstanceRef", "ProjectInformation/AddinData"];
    /// <summary>Many product files have it, and few projects have such a product.</summary>
    private static readonly HashSet<string> Rare = ["Tp256"];
    private const int Many = 30;

    private readonly Dictionary<string, Known> _all = [];
    public int Files { get; private set; }

    private static readonly Dictionary<int, EtsHabits> Learned = [];
    /// <summary>What manufacturers have written goes from one version to another, so it is learned from all of them, and only what there may be.</summary>
    private static readonly EtsHabits Products = new() { _isOfProducts = true };
    private bool _isOfProducts;
    private static readonly Dictionary<string, (SortedDictionary<string, int>? Strange, SortedDictionary<string, int> Loose)> Before = [];

    /// <summary>What has come into a project of ETS that ETS would not write, or that does not hold together. All projects in the same folder are what is learned from.</summary>
    /// <param name="path">The file as ETS has written it.</param>
    public static List<string> New(KnxProject now, string path)
    {
        lock (Learned)
        {
            if (Learned.Count == 0)
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(path))!, "*.knxproj"))
                    try
                    {
                        using var p = KnxProject.Open(f);
                        if (!IsByEts(p.Archive)) continue;
                        if (!Learned.TryGetValue(p.SchemaVersion, out var h)) Learned[p.SchemaVersion] = h = new();
                        h.Learn(p.Archive);
                        Products.Learn(p.Archive);
                    }
                    catch (PasswordException) { }
            if (!Learned.TryGetValue(now.SchemaVersion, out var habits)) habits = null;
            if (!Before.TryGetValue(path, out var before))
            {
                using var p = KnxProject.Open(path);
                Before[path] = before = (IsByEts(p.Archive) ? Strange(habits, p.Archive) : null, Loose(p));
            }
            // A file that somebody else has written says nothing about ETS.
            if (before.Strange == null) habits = null;
            return [.. Loose(now).Where(l => l.Value > before.Loose.GetValueOrDefault(l.Key)).Select(l => $"LOOSE {l.Key} ({l.Value}x)"),
                .. (Strange(habits, now.Archive) ?? []).Where(l => l.Value > before.Strange!.GetValueOrDefault(l.Key)).Select(l => $"{l.Key} ({l.Value}x, learned from {habits!.Files} files)")];
        }
    }

    /// <summary>The files that change with the work: those of the project, or those of the products in it. Programs are taken over as they are.</summary>
    private static IEnumerable<string> Of(KnxArchive a, bool products) => a.Names.Where(n => n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && n.Contains('/') &&
        (products ? n.Split('/')[1] is "Hardware.xml" or "Catalog.xml" or "Baggages.xml" : n.StartsWith("P-", StringComparison.Ordinal)));

    public static bool IsByEts(KnxArchive a) => a.Names.Where(n => n.StartsWith("P-", StringComparison.Ordinal) && n.EndsWith("/project.xml", StringComparison.OrdinalIgnoreCase)).Any(n => ((string?)a.Document(n)!.Root!.Attribute("CreatedBy"))?.StartsWith("ETS", StringComparison.Ordinal) == true);

    private static string Key(XElement e) => $"{e.Parent?.Name.LocalName}/{e.Name.LocalName}";
    private static IEnumerable<XAttribute> Plain(XElement e) => e.Attributes().Where(a => !a.IsNamespaceDeclaration);

    public void Learn(KnxArchive a)
    {
        Files++;
        foreach (var e in Of(a, _isOfProducts).SelectMany(n => a.Document(n)!.Root!.DescendantsAndSelf()))
        {
            if (!_all.TryGetValue(Key(e), out var k)) _all[Key(e)] = k = new();
            k.Count++;
            k.HasText |= HasText(e);
            foreach (var x in Plain(e))
            {
                var was = k.Attributes.GetValueOrDefault(x.Name.LocalName, (0, []));
                was.Shapes.Add(Shape(x.Value));
                k.Attributes[x.Name.LocalName] = (was.Count + 1, was.Shapes);
            }
            k.Before.UnionWith(Order(e));
            k.Children.UnionWith(e.Elements().Select(c => c.Name.LocalName));
        }
    }

    private static bool HasText(XElement e) => !e.HasElements && e.Value.Length > 0;

    private static IEnumerable<(string, string)> Order(XElement e)
    {
        var names = new List<string>();
        foreach (var c in e.Elements()) if (names.Count == 0 || names[^1] != c.Name.LocalName) names.Add(c.Name.LocalName);
        if (names.Count > 40) yield break;
        for (var i = 0; i < names.Count; i++) for (var j = i + 1; j < names.Count; j++) if (names[i] != names[j]) yield return (names[i], names[j]);
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?(Z|[+-]\d\d:\d\d)?$")] private static partial Regex Time();
    [GeneratedRegex(@"^[MP]-[0-9A-F]{4}|^(GA|DI|O|P|L|A|S|BP|F|T|MD|UP|TA|CH|PT|SU|MT|MV|FT|DPS?T)-", RegexOptions.CultureInvariant)] private static partial Regex Id();
    [GeneratedRegex("[0-9A-Fa-f]*[0-9][0-9A-Fa-f]*")] private static partial Regex Number();

    /// <summary>What a value looks like, without what it says.</summary>
    internal static string Shape(string v)
    {
        if (v.Length == 0) return "empty";
        if (v is "true" or "false") return "true or false";
        if (v.All(char.IsAsciiDigit)) return "number";
        if (Time().Match(v) is { Success: true }) return "time";
        if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) return "decimal";
        if (Id().IsMatch(v)) return "id " + string.Join('_', v.Split(' ')[0].Split('_').Select(p => p.Split('-')[0] is var kind && kind == "UP" ? "P" : kind.Length <= 3 ? kind : "x")) ;
        if (v.All(c => char.IsAsciiLetterOrDigit(c)) && v.Length <= 32) return "word " + v;
        return "text";
    }

    /// <summary>What ETS would write in another way.</summary>
    public SortedDictionary<string, int> Check(KnxArchive a)
    {
        var said = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Say(string what) => said[what] = said.GetValueOrDefault(what) + 1;
        foreach (var e in Of(a, _isOfProducts).SelectMany(n => a.Document(n)!.Root!.DescendantsAndSelf()))
        {
            var key = Key(e);
            // What stands inside of something unknown is not told again.
            if (!_all.TryGetValue(key, out var k)) { if (!Usual.Contains(key) && (e.Parent == null || _all.ContainsKey(Key(e.Parent)))) Say($"{key}: ETS has no such element here"); continue; }
            foreach (var x in Plain(e).Where(x => !Free.Contains(x.Name.LocalName)))
                if (!k.Attributes.TryGetValue(x.Name.LocalName, out var known)) { if (!Rare.Contains(x.Name.LocalName)) Say($"{key}: ETS has no attribute {x.Name.LocalName}, here it is a {Shape(x.Value)}"); }
                else if (!_isOfProducts && Shape(x.Value) is var s && !known.Shapes.Contains(s) && !(s == "true or false" && known.Shapes.Contains("number")) && !known.Shapes.Contains("text") && known.Shapes.Count(w => w.StartsWith("word ", StringComparison.Ordinal)) < 12)
                    Say($"{key}: {x.Name.LocalName} is {s}, with ETS {string.Join(" or ", known.Shapes.Order().Take(8))} ({known.Count})");
            foreach (var (name, (count, _)) in k.Attributes) if (!_isOfProducts && count == k.Count && count >= Many && !Optional.Contains(name) && e.Attribute(name) == null) Say($"{key}: {name} is missing, ETS writes it each time ({count})");
            // The data of an app are its text, and an app that ETS has saved may have had none yet.
            if (HasText(e) && !k.HasText && key != "AddinData/AddinData") Say($"{key}: ETS has no text here");
            foreach (var (x, y) in Order(e)) if (!k.Before.Contains((x, y)) && k.Before.Contains((y, x))) Say($"{key}: {x} stands before {y}, ETS has it the other way");
        }
        return said;
    }

    /// <summary>What does not hold together in a project, whoever has written it.</summary>
    public static SortedDictionary<string, int> Loose(KnxProject p)
    {
        var said = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Say(string what) => said[what] = said.GetValueOrDefault(what) + 1;
        var a = p.Archive;
        var own = a.Names.Where(n => n.StartsWith("P-", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal)).Select(n => a.Document(n)!).ToList();
        var ids = new HashSet<string>();
        foreach (var e in own.SelectMany(d => d.Descendants()).Where(e => e.Name.LocalName is not ("Project" or "ProjectInformation"))) if ((string?)e.Attribute("Id") is { } id && !ids.Add(id)) Say($"{Key(e)}: two have the same Id");
        var products = a.Names.Where(n => n.StartsWith("M-", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal)).SelectMany(n => a.Document(n)!.Descendants()).Select(e => (string?)e.Attribute("Id")).OfType<string>().ToHashSet();
        products.UnionWith(a.Document("knx_master.xml")!.Descendants().Select(e => (string?)e.Attribute("Id")).OfType<string>());
        foreach (var d in own.Where(d => d.Descendants().Any(e => e.Name.LocalName == "Installation")))
        {
            foreach (var installation in d.Descendants().Where(e => e.Name.LocalName == "Installation"))
            {
                var prefix = ids.FirstOrDefault(i => i.StartsWith(p.Id + "-", StringComparison.Ordinal) && installation.Descendants().Any(e => (string?)e.Attribute("Id") == i))?.Split('_')[0];
                foreach (var e in installation.DescendantsAndSelf())
                    foreach (var x in Plain(e).Where(x => x.Name.LocalName != "Id"))
                        foreach (var word in x.Value.Split(' '))
                            if (word.StartsWith(p.Id + "-", StringComparison.Ordinal) ? !ids.Contains(word) : x.Name.LocalName is "Links" or "GroupAddressRefId" && word.StartsWith("GA-", StringComparison.Ordinal) && !ids.Contains($"{prefix}_{word}"))
                                Say($"{Key(e)}: {x.Name.LocalName} names something that is not there");
                            else if (word.StartsWith("M-", StringComparison.Ordinal) && x.Name.LocalName is "RefId" or "ProductRefId" or "Hardware2ProgramRefId" && word.StartsWith("M-", StringComparison.Ordinal) && !word.Contains("_MD-", StringComparison.Ordinal) && !products.Contains(word))
                                Say($"{Key(e)}: {x.Name.LocalName} names a product that is not there");
                foreach (var line in installation.Descendants().Where(e => e.Name.LocalName == "Line"))
                    foreach (var _ in line.Descendants().Where(e => e.Name.LocalName == "DeviceInstance" && e.Attribute("Address") != null).GroupBy(e => (string)e.Attribute("Address")!).Where(g => g.Count() > 1)) Say("Two devices of a line have the same address");
                foreach (var g in installation.Descendants().Where(e => e.Name.LocalName == "GroupAddress"))
                {
                    var n = (int)g.Attribute("Address")!;
                    foreach (var r in g.Ancestors().Where(e => e.Name.LocalName == "GroupRange")) if (n < (int)r.Attribute("RangeStart")! || n > (int)r.Attribute("RangeEnd")!) Say("A group address is outside of its range");
                }
                foreach (var _ in installation.Descendants().Where(e => e.Name.LocalName == "GroupAddress").GroupBy(e => (int)e.Attribute("Address")!).Where(g => g.Count() > 1)) Say("Two group addresses are the same");
            }
        }
        var last = own.SelectMany(d => d.Descendants()).Select(e => (int?)e.Attribute("LastUsedPuid")).FirstOrDefault(v => v != null);
        var puids = own.SelectMany(d => d.Descendants()).Select(e => (E: e, P: (int?)e.Attribute("Puid"))).Where(e => e.P is > 0).ToList();
        foreach (var g in puids.GroupBy(e => e.P).Where(g => g.Count() > 1)) Say($"{Key(g.Last().E)}: two have the same Puid");
        if (last != null) foreach (var e in puids.Where(e => e.P > last)) Say($"{Key(e.E)}: Puid is above LastUsedPuid");
        return said;
    }
}
