using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SixSeven.Scripts;

/// <summary>Tells in words what a script has done.</summary>
/// <param name="Most">How many letters a part may have. An agent has no use for a million of them.</param>
/// <param name="MostChanges">How many changes are shown of a try. That is what it is for.</param>
/// <param name="MostMade">How many of those that were made. Whoever has made them knows what they were.</param>
internal sealed record Report(int Most = 12_000, int MostChanges = 150, int MostMade = 10)
{
    public static readonly Report Full = new(int.MaxValue, int.MaxValue, int.MaxValue);

    /// <param name="isFile">Whether the project is a file that only this script works in. Nobody can undo a step there; a copy of the file is kept.</param>
    public string Of(ScriptResult r, IEnumerable<string>? written = null, bool isWithLog = true, bool isFile = false)
    {
        var b = new StringBuilder();
        var time = r.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture);
        if (r.Error is { } e)
        {
            b.AddLine($"FAILED after {time} s: {e}");
            if (e.Excerpt.Length > 0) b.AddLine(e.Excerpt);
            b.AddLine(r.ChangeCount > 0 ? $"{Count(r.ChangeCount, "change")} undone." : "The project was not changed.");
        }
        else b.AddLine(r.Mode == ScriptMode.Trial ? $"Done in {time} s. Try only, no changes were applied."
            : r.ChangeCount == 0 ? $"Done in {time} s. No changes." : $"Done in {time} s. {Count(r.ChangeCount, "change")} applied{(isFile ? "" : " as one undo step")}.");
        if (r.SentCount > 0) b.AddLine(r.Mode == ScriptMode.Trial ? $"{Count(r.SentCount, "command")} for the bus, not sent." : $"{Count(r.SentCount, "command")} sent to the bus. This cannot be undone.");
        if (r.Value is { } value) b.AddLine($"\nResult: {Short(value)}");
        if (isWithLog && r.Lines.Count > 0) b.AddLine("\nLog:").AddLine(Short(string.Join('\n', r.Lines.Select(Line))));
        if (r.IsOk && r.Changes.Count > 0)
        {
            b.AddLine($"\n{(r.Mode == ScriptMode.Trial ? "Planned changes" : "Changes")}:");
            var few = r.Changes.Take(r.Mode == ScriptMode.Trial ? MostChanges : MostMade).ToList();
            foreach (var c in few) b.AddLine($"  {c}");
            if (r.ChangeCount + r.SentCount - few.Count is > 0 and var rest) b.AddLine($"  … and {rest} more");
        }
        if (written != null) foreach (var path in written) b.AddLine($"\nWritten: {path}");
        else foreach (var f in r.Files) b.AddLine($"\nFile {f.Name}:").AddLine(Short(f.Text));
        return b.ToString().TrimEnd();
    }

    public static string Line(ScriptLine l) => l.Kind switch { LineKind.Warning => $"Warning: {l.Text}", LineKind.Error => $"Error: {l.Text}", _ => l.Text };
    private static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";
    private string Short(string text) => text.Length <= Most ? text : $"{text[..Most]}\n… {text.Length - Most} more letters are left out.";

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>All of it for other programs.</summary>
    public static string Json(ScriptResult r, IEnumerable<string> written) => new JsonObject
    {
        ["ok"] = r.IsOk,
        ["mode"] = r.Mode == ScriptMode.Trial ? "try" : "apply",
        ["error"] = r.Error is { } e ? new JsonObject { ["kind"] = e.Kind.ToString().ToLowerInvariant(), ["message"] = e.Message, ["file"] = e.File, ["line"] = e.Line, ["column"] = e.Column } : null,
        ["value"] = r.Json is { } json ? JsonNode.Parse(json) : null,
        ["changeCount"] = r.ChangeCount,
        ["sentCount"] = r.SentCount,
        ["changes"] = new JsonArray([.. r.Changes.Select(c => new JsonObject { ["kind"] = c.Kind.ToString().ToLowerInvariant(), ["what"] = c.What, ["detail"] = c.Detail })]),
        ["log"] = new JsonArray([.. r.Lines.Select(l => new JsonObject { ["kind"] = l.Kind.ToString().ToLowerInvariant(), ["text"] = l.Text })]),
        ["files"] = new JsonArray([.. written.Select(w => (JsonNode)w)]),
        ["seconds"] = Math.Round(r.Elapsed.TotalSeconds, 3),
    }.ToJsonString(Format);

    /// <summary>Writes the files of a script into a folder.</summary>
    /// <param name="isReplacing">Whether files that are there may be written over. If not, the new one gets a number.</param>
    public static IReadOnlyList<string> Write(ScriptResult r, string folder, bool isReplacing)
    {
        var all = new List<string>();
        foreach (var f in r.Files)
        {
            Directory.CreateDirectory(folder);
            // The script has given only a name, and not a path; this is for the case that it did.
            var name = Path.GetFileName(f.Name);
            var path = Path.Combine(folder, name);
            for (var n = 2; !isReplacing && File.Exists(path) && File.ReadAllText(path) != f.Text; n++) path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}");
            f.SaveTo(path);
            all.Add(path);
        }
        return all;
    }
}

internal static class Lines
{
    /// <summary>Adds a line that ends in the same way on every system. AppendLine has another end on Windows, and an agent would get both kinds in one answer.</summary>
    public static StringBuilder AddLine(this StringBuilder to, string line) => to.Append(line).Append('\n');
}
