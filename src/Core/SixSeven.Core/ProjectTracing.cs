using System.Globalization;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>How much of what is done to a project is written into its log.</summary>
public enum TraceLevel
{
    None,
    /// <summary>What was done, and when.</summary>
    Operations,
    /// <summary>Also what it was done to, and the new values.</summary>
    Detailed,
}

/// <summary>An entry of the log of a project.</summary>
/// <param name="IsForeign">The program that wrote it has made it unreadable for others. Only its time and user are known.</param>
public sealed record TraceEntry(DateTime Time, string User, string Text, string Detail, bool IsForeign);

/// <summary>
/// Writes down in the project itself what is done to it: each edit, each time that one is taken back, and what is done
/// to devices on the bus. The log is no part of what can be undone.
/// </summary>
public sealed class ProjectTracing
{
    private const string LevelName = "ProjectTracingLevel";
    private const int MostOwners = 40, MostParts = 12;
    // What changes along with everything else, and tells nobody anything.
    internal static readonly HashSet<string> Silent = ["LastModified", "Puid", "LastUsedPuid", "Id", "IsActivityCalculated", "LastUsedAPDULength", "ReadMaxAPDULength", "ReadMaxRoutingAPDULength", "LoadedImage", "CheckSums", "ToolKey", "SequenceNumber", "LastDownload", LevelName,
        "ApplicationProgramLoaded", "CommunicationPartLoaded", "IndividualAddressLoaded", "MediumConfigLoaded", "ParametersLoaded"];
    // What lets somebody into a device or onto the line: the FDSK is the key that a device was made with, and a device
    // takes what is made of a password in place of the password itself.
    private static readonly string[] Secrets = ["Password", "Key", "AuthenticationCode", "FDSK", "Hash"];
    private static readonly HashSet<string> Owners = ["DeviceInstance", "GroupAddress", "GroupRange", "Segment", "Line", "Area", "Space", "BuildingPart", "Function", "Trade", "ToDoItem", "UserFile", "ProjectInformation", "Installation"];

    /// <summary>Whether something is a thing of its own for the user. What is in it is told as a part of it.</summary>
    internal static bool IsOwner(XElement e) => Owners.Contains(e.Name.LocalName) || AppData.Is(e) && !AppData.IsNote(e);

    private sealed class Touched { public bool IsNew, IsGone; public string? Name; public readonly HashSet<(XElement Part, string Attribute)> Parts = []; }

    private readonly KnxProject _file;
    private readonly Dictionary<XElement, Touched> _touched = [];
    private readonly List<XElement> _order = [];

    internal ProjectTracing(KnxProject file)
    {
        _file = file;
        file.History.Edited += Edited;
        file.History.Told += Told;
        file.History.Closed += Forget;
        file.History.Discarded += Forget;
    }

    /// <summary>Raised when there is another entry, or another level.</summary>
    public event Action? Changed;

    public TraceLevel Level
    {
        // The names are those that other KNX tools write.
        get => (string?)_file.Information.Attribute(LevelName) switch { "Detailed" => TraceLevel.Detailed, "OperationUsed" => TraceLevel.Operations, _ => TraceLevel.None };
        set
        {
            if (value == Level) return;
            if (value == TraceLevel.None) Note("The log was turned off", "");
            _file.History.Quietly(() => _file.Information.SetAttributeValue(LevelName, value switch { TraceLevel.Detailed => "Detailed", TraceLevel.Operations => "OperationUsed", _ => null }));
            if (value != TraceLevel.None) Note(value == TraceLevel.Detailed ? "The log is on, with details" : "The log is on, without details", "");
            Changed?.Invoke();
        }
    }

    /// <summary>All entries, the oldest first.</summary>
    public IReadOnlyList<TraceEntry> Entries => EntriesFrom(0);
    /// <summary>The entries from one on, for those who have seen the ones before.</summary>
    public IReadOnlyList<TraceEntry> EntriesFrom(int first) => [.. (_file.Information.Element(_file.Information.Name.Namespace + "ProjectTraces")?.Elements() ?? []).Skip(first).Select(e => new TraceEntry(
        DateTime.TryParse((string?)e.Attribute("Date"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t.ToLocalTime() : default,
        (string?)e.Attribute("UserName") ?? "", (string?)e.Attribute("Comment") ?? "", e.Value, IsForeign((string?)e.Attribute("Comment") ?? "")))];

    // Some programs write their entries so that only they can read them. That is theirs to decide, so we only say that there is something.
    private static bool IsForeign(string text) => text.Contains("): ", StringComparison.Ordinal) && text[(text.LastIndexOf(' ') + 1)..] is { Length: >= 24 } last && last.Length % 4 == 0 && !text[..^last.Length].Any(char.IsAsciiLetter) && last.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=');

    /// <summary>Writes something down, when the project has a log.</summary>
    public void Note(string text, string detail)
    {
        if (Level == TraceLevel.None || text.Length == 0) return;
        _file.History.Quietly(() => _file.Container(_file.Information, "ProjectTraces").Add(new XElement(_file.Information.Name.Namespace + "ProjectTrace",
            new XAttribute("Date", KnxProject.Now), new XAttribute("UserName", Environment.UserName), new XAttribute("Comment", text), Level == TraceLevel.Detailed && detail.Length > 0 ? detail : null)));
        Changed?.Invoke();
    }

    /// <summary>Empties the log.</summary>
    public void Clear()
    {
        _file.History.Quietly(() => _file.Information.Element(_file.Information.Name.Namespace + "ProjectTraces")?.Remove());
        Note("The log was emptied", "");
        Changed?.Invoke();
    }

    // ------------------------------------------------------------ what happens

    private void Told(string description)
    {
        if (Level == TraceLevel.None) { Forget(); return; }
        var detail = Level == TraceLevel.Detailed ? Detail() : "";
        var isAny = _order.Count > 0;
        Forget();
        if (description.Length == 0 && !isAny) return;
        Note(description.Length > 0 ? description : "Change", detail);
    }

    private void Forget() { _touched.Clear(); _order.Clear(); }

    private void Edited(XObject x, XElement? around, XObjectChange change)
    {
        if (!_file.History.IsRecording || Level != TraceLevel.Detailed) return;
        var e = x as XElement ?? around;
        if (e == null || x is XAttribute { IsNamespaceDeclaration: true }) return;
        // The tree of the group objects follows from the parameters.
        if (e.AncestorsAndSelf().Concat(around?.AncestorsAndSelf() ?? []).Any(a => a.Name.LocalName == "GroupObjectTree")) return;
        // What is taken away has nothing around it any more.
        var chain = e.AncestorsAndSelf().Concat(x == e && change == XObjectChange.Remove ? around?.AncestorsAndSelf() ?? [] : []);
        if (chain.FirstOrDefault(a => IsOwner(a) || AppData.IsNote(a)) is not { } owner || AppData.IsNote(owner)) return;
        if (!_touched.TryGetValue(owner, out var t)) { _touched[owner] = t = new(); _order.Add(owner); }
        if (owner == x)
        {
            if (change == XObjectChange.Remove) (t.IsGone, t.Name) = (true, NameOf(owner, around));
            else if (change == XObjectChange.Add) { if (t.IsGone) (t.IsGone, t.Name) = (false, null); else t.IsNew = true; }
        }
        else if (x is XAttribute a) { if (!Silent.Contains(a.Name.LocalName)) t.Parts.Add((e, a.Name.LocalName)); }
        else if (x is XText) t.Parts.Add((e, ""));
        else if (x is XElement part) foreach (var p in part.DescendantsAndSelf()) foreach (var pa in p.Attributes()) if (pa.Name.LocalName != "RefId" && !Silent.Contains(pa.Name.LocalName)) t.Parts.Add((p, pa.Name.LocalName));
    }

    private string Detail()
    {
        var lines = new List<string>();
        foreach (var owner in _order)
        {
            var t = _touched[owner];
            if (t.IsNew && t.IsGone || !t.IsNew && !t.IsGone && t.Parts.Count == 0) continue;
            // What is in a thing that is new or gone goes without saying.
            if (owner.Ancestors().Any(a => _touched.TryGetValue(a, out var above) && above.IsNew != above.IsGone)) continue;
            var name = t.Name ?? NameOf(owner, null);
            if (t.IsNew) lines.Add($"New: {name}");
            else if (t.IsGone) lines.Add($"Gone: {name}");
            else
            {
                var parts = t.Parts.Select(p => Said(owner, p.Part, p.Attribute)).Where(s => s.Length > 0).Distinct().ToList();
                if (parts.Count == 0) continue;
                lines.Add($"{name}: {string.Join("; ", parts.Take(MostParts))}{(parts.Count > MostParts ? $"; and {parts.Count - MostParts} more" : "")}");
            }
        }
        return string.Join("\n", lines.Take(MostOwners)) + (lines.Count > MostOwners ? $"\nand {lines.Count - MostOwners} more" : "");
    }

    // ------------------------------------------------------------ words

    /// <summary>A thing of the project for the user, such as Device 1.1.5 Lamp.</summary>
    public string NameOf(XElement e) => NameOf(e, null);

    /// <summary>Whether a value is one that nobody may read: a password, a key, or what is made of one. Its name ends with what it is.</summary>
    internal static bool IsSecret(string attribute) => Array.Exists(Secrets, s => attribute.EndsWith(s, StringComparison.Ordinal));

    /// <summary>The value that a part of a thing has now, in words. Passwords and keys are not told.</summary>
    /// <param name="attribute">Empty for the text in it.</param>
    public string Said(XElement owner, XElement part, string attribute)
    {
        if (Called(owner, part, attribute) is not { } called) return "";
        if (called.Show == null) return $"{called.What} changed";
        var value = called.Show(part != owner && part.Document == null ? null : (string?)part.Attribute(attribute));
        return attribute == "Links" ? $"{called.What} linked with {(value.Length > 0 ? value : "nothing")}" : $"{called.What} = {(value.Length > 0 ? value : "none")}";
    }

    /// <summary>The thing that a part belongs to, also when it was taken out of it. Null for what only follows from something else.</summary>
    internal static XElement? OwnerOf(XElement part)
    {
        XElement? owner = null;
        for (var e = part; e != null; e = ProjectParts.HomeOf(e))
        {
            if (e.Name.LocalName == ProjectParts.Tree || AppData.IsNote(e)) return null;
            if (owner == null && IsOwner(e)) owner = e;
        }
        return owner;
    }

    /// <summary>What a value of a thing is called, and how it is shown; null when it tells nobody anything.</summary>
    /// <param name="find">Finds group addresses that are not there any more.</param>
    /// <returns>Without a way to show it when nobody may see it. Where there is no value nothing is shown.</returns>
    internal (string What, Func<string?, string>? Show)? Called(XElement owner, XElement part, string attribute, Func<string, XElement?>? find = null)
    {
        // Only the app knows what its data say.
        if (attribute.Length == 0) return (part != owner ? Words(part.Name.LocalName) : ProjectScripts.Is(owner) ? "Code" : "Data", null);
        // That follows from the name of the script.
        if (part == owner && ProjectScripts.Is(owner)) return null;
        if (IsSecret(attribute)) return (Words(attribute), null);
        if (owner.Name.LocalName == "DeviceInstance" && part != owner && (string?)part.Attribute("RefId") is { } reference)
            try
            {
                var program = _file.ProgramOf(owner);
                if (program != null && part.Name.LocalName == "ParameterInstanceRef")
                {
                    if (attribute != "Value") return null;
                    var full = program.Full(program.Short(reference));
                    var (format, suffix) = (program.Format(full), program.SuffixOf(full));
                    return (program.PlainTextOf(full) ?? "Parameter", v => format.Show(v ?? program.Dynamic.Default(full, new([], program.ArgumentsOf(owner)))) is { Length: > 0 } text ? Brief(suffix.Length > 0 ? $"{text} {suffix}" : text) : "");
                }
                if (part.Name.LocalName == "ComObjectInstanceRef")
                {
                    // The number of an object of a module is only known when the whole device is worked out.
                    var o = program == null || reference.Contains("MD-", StringComparison.Ordinal) ? null : _file.FindProduct((string?)_file.FindProduct(program.Full(program.Short(reference)))?.Attribute("RefId"));
                    var name = o == null ? "Object" : $"Object {(string?)o.Attribute("Number")}";
                    return attribute == "Links" ? (name, v => string.Join(", ", (v ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(id => (_file.Find(id) ?? find?.Invoke(id)) is { } g ? AddressOf(g) : "one that is gone")))
                        : ($"{name} {Words(attribute)}", v => v ?? "as usual");
                }
                if (part.Name.LocalName is "Send" or "Receive") return ("Links", null);
            }
            catch (Exception e) when (e is InvalidDataException or KeyNotFoundException or ValueException or InvalidOperationException) { return null; }
        if (part != owner) return ($"{Words(part.Name.LocalName)} {Words(attribute)}", Plain);
        if (attribute == "Address" && owner.Name.LocalName == "GroupAddress") return (Words(attribute), v => int.TryParse(v, CultureInfo.InvariantCulture, out var a) ? AddressOf(a) : v ?? "");
        return (Words(attribute), Plain);

        static string Plain(string? value) => Brief(value ?? "");
    }

    /// <summary>A value for a line of a list.</summary>
    private static string Brief(string value)
    {
        const int Most = 80;
        // Other KNX tools write comments with fonts and colours.
        if (value.StartsWith(@"{\rtf", StringComparison.Ordinal)) return "a text with formats";
        if (value.Contains('\n') || value.Contains('\r')) value = string.Join(" ", value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        return value.Length > Most ? value[..(Most - 1)] + "…" : value;
    }

    /// <summary>GroupAddressStyle as Group address style.</summary>
    private static string Words(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]) ? $" {char.ToLowerInvariant(c)}" : $"{c}"));

    private string AddressOf(XElement group) => (int?)group.Attribute("Address") is not { } a ? "" : AddressOf(a);
    private string AddressOf(int a) => (string?)_file.Information.Attribute("GroupAddressStyle") switch { "Free" => $"{a}", "TwoLevel" => $"{a >> 11}/{a & 0x7FF}", _ => $"{a >> 11}/{a >> 8 & 7}/{a & 255}" };

    /// <param name="around">What it was in, when it was taken away.</param>
    internal string NameOf(XElement e, XElement? around)
    {
        var (kind, address, name) = PartsOf(e, around);
        return string.Join(" ", new[] { kind, address, name }.Where(t => t.Length > 0));
    }

    /// <summary>What a thing is, without the name that somebody has given it: Device 1.1.5, or a room.</summary>
    internal string KindOf(XElement e)
    {
        var (kind, address, _) = PartsOf(e, null);
        if (address.Length > 0) return $"{kind} {address}";
        kind = char.ToLowerInvariant(kind[0]) + kind[1..];
        return kind == "project" ? "the project" : $"{(kind[0] is 'a' or 'e' or 'i' or 'o' ? "an" : "a")} {kind}";
    }

    private (string Kind, string Address, string Name) PartsOf(XElement e, XElement? around)
    {
        var name = (string?)e.Attribute("Name") ?? "";
        if (AppData.Is(e)) return ProjectScripts.Of(e) is { } script ? ("Script", "", script.Name) : ("Data of app", AppData.AppOf(e), name);
        string? At(string level) => (string?)(around?.AncestorsAndSelf().Prepend(e) ?? e.AncestorsAndSelf()).FirstOrDefault(a => a.Name.LocalName == level)?.Attribute("Address");
        var address = e.Name.LocalName switch
        {
            "DeviceInstance" => At("Area") is { } area ? $"{area}.{At("Line")}.{(string?)e.Attribute("Address") ?? "-"}" : "",
            "Line" => $"{At("Area")}.{(string?)e.Attribute("Address")}",
            "Area" => (string?)e.Attribute("Address") ?? "",
            "GroupAddress" => AddressOf(e),
            _ => "",
        };
        if (e.Name.LocalName == "DeviceInstance" && name.Length == 0) name = (string?)_file.FindProduct((string?)e.Attribute("ProductRefId"))?.Attribute("Text") ?? "";
        var kind = e.Name.LocalName switch { "DeviceInstance" => "Device", "GroupAddress" => "Group address", "GroupRange" => "Group range", "Space" or "BuildingPart" => Words((string?)e.Attribute("Type") ?? "BuildingPart"), "ToDoItem" => "Todo item", "UserFile" => "File", "ProjectInformation" or "Installation" => "Project", var other => other };
        return (kind, address, e.Name.LocalName == "ProjectInformation" ? "" : name);
    }
}
