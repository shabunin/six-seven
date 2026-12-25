using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace SixSeven.Core;

/// <summary>A script that is kept in a project.</summary>
/// <param name="Changed">When somebody has saved it.</param>
public sealed record ProjectScript(string Name, string Code, DateTime Changed)
{
    /// <summary>Where it stands in the project. That stays the same when it gets another name.</summary>
    [JsonIgnore] public XElement? Data { get; init; }
}

/// <summary>
/// The scripts that are kept in a project and go with its file. Each of them is a piece of data of an app, so programs that
/// do not know them leave them as they are.
/// </summary>
public static class ProjectScripts
{
    /// <summary>The app that they are data of.</summary>
    public const string App = "LOCAL-ScriptStudio";
    private const string Prefix = "script.";
    /// <summary>The name of a piece of data has no more letters than this, and only the simple ones.</summary>
    private const int Most = 50;
    // Letters of other alphabets need less room like this.
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>All of them, in the order of their names.</summary>
    public static IReadOnlyList<ProjectScript> In(KnxProject file) =>
        [.. AppData.In(file).Select(Of).OfType<ProjectScript>().DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];

    public static bool Is(XElement e) => AppData.Is(e) && AppData.AppOf(e) == App && AppData.NameOf(e).StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The script that is in a piece of data. Null when that is something else, or cannot be read.</summary>
    public static ProjectScript? Of(XElement e) => Is(e) && Read(e.Value) is { } s ? s with { Data = e } : null;

    /// <summary>Whether a change may have to do with a script, see <see cref="History.Edited"/>.</summary>
    public static bool IsTouched(XObject x, XElement? around) => (x as XElement ?? around ?? x.Parent) is { } e && (Is(e) || AppData.IsHolder(e));

    /// <summary>The same for the text of such a piece.</summary>
    internal static ProjectScript? Read(string text)
    {
        try { return JsonSerializer.Deserialize<ProjectScript>(Convert.FromBase64String(text)) is { Name.Length: > 0, Code: not null } s ? s : null; }
        catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }

    /// <summary>Puts a script in. When there is one with its name, that one gets the code.</summary>
    /// <param name="was">The name of the one that becomes this one, when that is another name.</param>
    public static void Put(KnxProject file, ProjectScript script, string? was = null)
    {
        var (key, text) = (KeyOf(script.Name), Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(script, Plain)));
        // One that cannot be read may have its place already.
        if ((Find(file, was ?? script.Name) ?? AppData.Find(file, App, key)) is not { } known) { AppData.Add(file, App, key, text); return; }
        // It is changed where it stands. So it is one change for the others too, and not one that goes and one that comes.
        if (known.Value != text) known.Value = text;
        if (AppData.NameOf(known) != key) known.SetAttributeValue("Name", key);
    }

    public static void Remove(KnxProject file, string name) { if (Find(file, name) is { } data) AppData.Remove(data); }

    private static XElement? Find(KnxProject file, string name) => AppData.In(file).FirstOrDefault(e => Of(e)?.Name.Equals(name, StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>What the piece with a script is called. That follows from its name: two people who make a script with the same name have made the same one.</summary>
    private static string KeyOf(string name)
    {
        name = name.ToLowerInvariant();
        return name.Length <= Most - Prefix.Length && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') ? Prefix + name
            // The name of a script never begins with a point, so no other script has this.
            : $"{Prefix}.{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)).AsSpan(0, 16))}";
    }
}
