using System.Collections.Concurrent;
using System.Globalization;
using HarfBuzzSharp;

namespace Portable.Fonts;

/// <summary>A font as a family offers it: where there is no bold or slanted one, it is made from the plain one when it is drawn.</summary>
public sealed record FamilyFont(Family Family, Face Face, bool MadeBold, bool MadeOblique)
{
    public Cut Cut => new(Face, MadeBold, MadeOblique);
    /// <summary>What the layer above keeps for the font.</summary>
    public object? Tag { get; set; }
    public int Weight => MadeBold ? 700 : Face.Weight;
    public int Stretch => Face.Stretch;
    /// <summary>0 upright, 1 oblique, 2 italic.</summary>
    public int Style => MadeOblique || Face.IsOblique ? 1 : Face.IsItalic ? 2 : 0;
}

public sealed class Family
{
    private FamilyFont[]? _fonts;
    internal readonly List<Face> Faces = [];
    internal bool ByOldName { get; init; }

    public required string Name { get; init; }
    public Dictionary<CultureInfo, string> Names
    {
        get
        {
            var first = Faces[0];
            var all = ByOldName ? first.NamesOf(1) : first.NamesOf(16) is { Count: > 0 } n ? n : first.NamesOf(1);
            if (all.Count == 0) all[CultureInfo.GetCultureInfo("en-US")] = Name;
            return all;
        }
    }

    public IReadOnlyList<FamilyFont> Fonts => _fonts ??= Make();

    private FamilyFont[] Make()
    {
        var all = Faces.Select(f => new FamilyFont(this, f, false, false)).ToList();
        foreach (var group in Faces.GroupBy(f => f.Stretch))
        {
            var slanted = group.Any(f => f.IsItalic || f.IsOblique);
            var bold = group.Any(f => f.Weight >= 600);
            foreach (var f in group)
            {
                if (!bold && f.Weight is >= 400 and < 600) all.Add(new(this, f, true, false));
                if (slanted) continue;
                all.Add(new(this, f, false, true));
                if (!bold && f.Weight is >= 400 and < 600) all.Add(new(this, f, true, true));
            }
        }
        return [.. all.DistinctBy(f => (f.Weight, f.Stretch, f.Style)).OrderBy(f => f.Stretch).ThenBy(f => f.Weight).ThenBy(f => f.Style)];
    }

    /// <summary>All fonts of the family, the one that is nearest to what is asked for first.</summary>
    public IEnumerable<FamilyFont> Matching(int weight, int stretch, int style) =>
        Fonts.OrderBy(f => Far(f.Stretch, stretch, stretch <= 5)).ThenBy(f => f.Style == style ? 0 : f.Style != 0 && style != 0 ? 1 : 2).ThenBy(f => FarWeight(f.Weight, weight));

    private static int Far(int is_, int wanted, bool lessFirst) => is_ == wanted ? 0 : Math.Abs(is_ - wanted) * 2 + (is_ < wanted == lessFirst ? 0 : 1);

    private static int FarWeight(int is_, int wanted)
    {
        if (is_ == wanted) return 0;
        // From normal one goes to medium first, then lighter, then bolder; a bold one is looked for upwards first.
        if (wanted is >= 400 and <= 500) return is_ is > 400 and <= 500 && is_ > wanted ? 1 : is_ < wanted ? 1000 + wanted - is_ : 2000 + is_ - wanted;
        return wanted < 400 ? is_ < wanted ? wanted - is_ : 1000 + is_ - wanted : is_ > wanted ? is_ - wanted : 1000 + wanted - is_;
    }
}

/// <summary>The fonts of the system, or of a folder of an app.</summary>
public sealed class FontSet
{
    private static readonly Lazy<FontSet> System_ = new(() => Windows.Cells.On ? new(CellFont.Known) : new(InstalledFiles(), true));
    private static IEnumerable<Func<FontBytes>> InstalledFiles() => SystemFiles().Select(f => (Func<FontBytes>)(() => new FontBytes(f, new Uri(f).AbsoluteUri)));
    private static readonly string[] Endings = [".ttf", ".ttc", ".otf", ".otc"];
    private readonly Dictionary<string, Family> _byName = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<(int, string), Family?> _covering = [];

    private bool IsSystem { get; }
    public static FontSet System => System_.Value;
    /// <summary>The fonts that are there, also where the program itself has only those of a terminal.</summary>
    public static FontSet Installed => Windows.Cells.On ? Installed_.Value : System_.Value;
    private static readonly Lazy<FontSet> Installed_ = new(() => new(InstalledFiles(), true, false));
    private volatile IReadOnlyList<Family> _families;
    public IReadOnlyList<Family> Families => _families;
    private readonly ConcurrentDictionary<string, Family> _private = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Make a family available to this process without installing it on the computer.</summary>
    public static void RegisterFile(string path)
    {
        path = Path.GetFullPath(path);
        var uri = new Uri(path).AbsoluteUri;
        var app = new FontSet([() => new FontBytes(path, uri)], false, false);
        if (app.Families.Count == 0) throw new InvalidDataException($"No font family in {path}.");
        var fonts = Installed;
        lock (fonts._private)
        {
            // DirectWrite keeps family indices. Never move or replace a family already in use.
            var add = app.Families.Where(f => fonts.Find(f.Name) == null).ToArray();
            if (add.Length == 0) return;
            fonts._families = [.. fonts.Families, .. add];
            foreach (var (name, family) in app._byName)
                if (add.Contains(family)) fonts._private.TryAdd(name, family);
        }
    }

    private static readonly int[] Weights = [300, 400, 600, 700];

    private readonly bool _cells;

    /// <summary>The fonts of a terminal.</summary>
    private FontSet(IEnumerable<Family> all) => (_cells, IsSystem, _families) = (true, true, [.. all]);

    public FontSet(IEnumerable<Func<FontBytes>> files, bool installed = false) : this(files, installed, Windows.Cells.On) { }
    /// <param name="cells">Whether all of them look like the one of the terminal.</param>
    public FontSet(IEnumerable<Func<FontBytes>> files, bool installed, bool cells)
    {
        IsSystem = installed;
        _cells = cells;
        var faces = new ConcurrentBag<(int Order, Face Face)>();
        Parallel.ForEach(files.Select((f, i) => (f, i)), x =>
        {
            try
            {
                var bytes = x.f();
                for (var i = 0; i < bytes.Count; i++)
                {
                    var one = new Face(bytes, i);
                    // DirectWrite takes such fonts apart by itself.
                    if (OperatingSystem.IsWindows() || !installed || one.Weights is not var (from, to)) { faces.Add((x.i * 100 + i, one)); continue; }
                    var weights = Weights.Where(w => w >= from && w <= to).DefaultIfEmpty(0);
                    foreach (var w in weights) faces.Add((x.i * 100 + i, new Face(bytes, i, w)));
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or OverflowException) { /* Not a font, or a broken one: the others are still there. */ }
        });
        var families = new List<Family>();
        var ordered = faces.OrderBy(f => f.Order).ThenBy(f => f.Face.Weight).Select(f => f.Face).ToList();
        foreach (var face in ordered)
        {
            var name = face.NameOf(16) ?? face.NameOf(1);
            if (name == null) continue;
            if (!_byName.TryGetValue(name, out var family)) families.Add(_byName[name] = family = new Family { Name = name });
            family.Faces.Add(face);
        }
        foreach (var family in families)
            foreach (var other in family.Names.Values) _byName.TryAdd(other, family);
        // Windows knows "Arial Narrow" and "Segoe UI Light" as families too, and apps ask for them by these names.
        foreach (var group in ordered.Where(f => f.NameOf(16) != null && f.NameOf(1) is { } old && !_byName.ContainsKey(old)).GroupBy(f => f.NameOf(1)!, StringComparer.OrdinalIgnoreCase).ToList())
        {
            var family = new Family { Name = group.Key, ByOldName = true };
            family.Faces.AddRange(group);
            _byName[group.Key] = family;
        }
        if (installed && !OperatingSystem.IsWindows())
            foreach (var f in Signs.Missing(_byName.GetValueOrDefault).ToList()) families.Add(_byName[f.Name] = f);
        if (_cells) families = [.. families.Select(f => CellFont.Named(f.Name))];
        _families = [.. families.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>What stands in for the fonts that only Windows has.</summary>
    private static readonly Dictionary<string, string[]> Instead = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Segoe UI"] = ["Selawik", "Open Sans", "Noto Sans", "Inter", "Ubuntu", "Cantarell", "Helvetica Neue", "DejaVu Sans", "Liberation Sans", "Arial"],
        ["Segoe UI Semibold"] = ["Selawik Semibold", "Open Sans SemiBold", "Noto Sans SemiBold", "Segoe UI"],
        ["Segoe UI Light"] = ["Selawik Light", "Open Sans Light", "Noto Sans Light", "Segoe UI"],
        ["Segoe UI Symbol"] = ["Noto Sans Symbols 2", "Noto Sans Symbols2", "Noto Sans Symbols", "Apple Symbols", "DejaVu Sans"],
        ["Segoe UI Emoji"] = ["Noto Color Emoji", "Apple Color Emoji", "Noto Emoji", "Segoe UI Symbol"],
        ["Arial"] = ["Liberation Sans", "Arimo", "Helvetica", "Nimbus Sans", "DejaVu Sans", "Noto Sans"],
        ["Microsoft Sans Serif"] = ["Arial"], ["MS Sans Serif"] = ["Arial"], ["MS Shell Dlg"] = ["Arial"], ["MS Shell Dlg 2"] = ["Tahoma"], ["Helvetica"] = ["Arial"],
        ["Tahoma"] = ["DejaVu Sans Condensed", "Verdana", "DejaVu Sans", "Segoe UI"],
        ["Verdana"] = ["DejaVu Sans", "Segoe UI"], ["Trebuchet MS"] = ["Fira Sans", "Segoe UI"],
        ["Calibri"] = ["Carlito", "Segoe UI"], ["Candara"] = ["Calibri"], ["Corbel"] = ["Calibri"], ["Cambria"] = ["Caladea", "Times New Roman"], ["Constantia"] = ["Cambria"],
        ["Times New Roman"] = ["Liberation Serif", "Tinos", "Nimbus Roman", "Times", "DejaVu Serif", "Noto Serif"], ["Georgia"] = ["Gelasio", "DejaVu Serif", "Times New Roman"],
        ["Courier New"] = ["Liberation Mono", "Cousine", "Nimbus Mono PS", "Courier", "DejaVu Sans Mono", "Noto Sans Mono"],
        ["Consolas"] = ["Inconsolata", "Menlo", "DejaVu Sans Mono", "Ubuntu Mono", "Courier New"], ["Lucida Console"] = ["Consolas"], ["Cascadia Mono"] = ["Consolas"], ["Cascadia Code"] = ["Consolas"],
    };

    public Family? Find(string name) => Find(name, 0);

    private Family? Find(string name, int depth)
    {
        if (_cells) return IsSystem || _byName.ContainsKey(name) ? CellFont.Named(name) : null;
        if (_byName.TryGetValue(name, out var f)) return f;
        if (IsSystem && _private.TryGetValue(name, out f)) return f;
        if (!IsSystem || depth > 4 || !Instead.TryGetValue(name, out var others)) return null;
        foreach (var other in others)
            if (Find(other, depth + 1) is { } found) return found;
        return null;
    }

    /// <summary>The family to take for a character that none of those has that were asked for; null where no font has it.</summary>
    public Family? Covering(int character, CultureInfo culture)
    {
        if (_cells) return CellFont.Named("Segoe UI");
        var script = Shaping.ScriptOf(character);
        var eastern = script == Script.Han || script == Script.Hiragana || script == Script.Katakana || script == Script.Hangul || script == Script.Bopomofo;
        return _covering.GetOrAdd((character, eastern ? Region(culture) ?? Region(CultureInfo.CurrentUICulture) ?? "SC" : ""), static (k, fonts) =>
            fonts.Families.Where(f => f.Faces[0].Signs == null).Select(f => (Family: f, Rank: Rank(f.Name, k.Item2))).OrderBy(f => f.Rank).ThenBy(f => f.Family.Name.Length).ThenBy(f => f.Family.Name, StringComparer.Ordinal)
                .Select(f => f.Family).FirstOrDefault(f => f.Faces[0].Has(k.Item1)), this);
    }

    /// <summary>Chinese, Japanese and Korean write the same signs in their own ways.</summary>
    private static string? Region(CultureInfo culture) => culture.TwoLetterISOLanguageName switch
    {
        "ja" => "JP", "ko" => "KR",
        "zh" => culture.Name.Contains("Hant") || culture.Name is ['z', 'h', '-', .. "TW" or "HK" or "MO"] ? "TC" : "SC",
        _ => null,
    };

    private static int Rank(string name, string region)
    {
        bool Has(string s) => name.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("Mono") || Has("Math") || Has("Emoji") || Has("Awesome") || Has("Braille") || Has("Display") || name.StartsWith('.')) return 8;
        var eastern = Has("CJK") || name.EndsWith(" SC") || name.EndsWith(" TC") || name.EndsWith(" HK") || name.EndsWith(" JP") || name.EndsWith(" KR") || Has("Fallback");
        if (region.Length > 0) return Has("Serif") ? 4 : name.EndsWith(" " + region) ? 0 : region switch { "JP" => Has("Hiragino"), "KR" => Has("Gothic Neo"), _ => Has("PingFang") } ? 1 : eastern ? 2 : 5;
        if (Has("Serif")) return 5;
        if (eastern) return 6;
        return name.StartsWith("Noto Sans") ? 1 : Has("Sans") || Has("Symbols") || Has("Arial") ? 2 : 4;
    }

    public static bool IsFont(string path) => Endings.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<string> FilesIn(string folder)
    {
        try { return [.. Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(IsFont).Order()]; }
        catch (IOException) { return []; }
    }

    private static IEnumerable<string> SystemFiles()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] folders =
            OperatingSystem.IsWindows() ? [Environment.GetFolderPath(Environment.SpecialFolder.Fonts), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts")]
            : OperatingSystem.IsMacOS() ? ["/System/Library/Fonts", "/Library/Fonts", Path.Combine(home, "Library", "Fonts")]
            : ["/usr/share/fonts", "/usr/local/share/fonts", Path.Combine(home, ".fonts"), Path.Combine(Environment.GetEnvironmentVariable("XDG_DATA_HOME") ?? Path.Combine(home, ".local", "share"), "fonts")];
        return folders.Where(Directory.Exists).SelectMany(FilesIn);
    }
}
