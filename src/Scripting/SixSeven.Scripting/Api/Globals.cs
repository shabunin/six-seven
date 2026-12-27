using System.Globalization;
using System.Text;
using Jint;
using Jint.Native;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting.Api;

/// <summary>What a script can use without any object before it.</summary>
[Doc("Objects and functions that are available everywhere in a script.")]
internal sealed class GlobalsApi(Scope scope, ScriptRunner.Work run) : ApiObject(scope)
{
    [Doc("Current project.")]
    public ProjectApi Project => Scope.Project;
    [Doc("Objects selected in the program, for example devices or group addresses.", Type = "any[]")]
    public ApiObject[] Selection => run.Selection;
    [Doc("Values of the script parameters, declared with @param in the header.", Type = "{ [name: string]: any }")]
    public JsValue Params => run.Parameters;
    [Doc("True in a trial run. All changes are undone at its end.")]
    public bool IsTrial => run.IsTrial;
    [Doc("KNX bus. Requires bus access for the script.")]
    public BusApi Bus => _bus ??= new(Scope, run);
    private BusApi? _bus;
    [Doc("Reads and writes CSV tables.")]
    public CsvApi Csv { get; } = new(scope, run);

    [Doc("Log, with the function names of the JavaScript console.")]
    public ConsoleApi Console { get; } = new(scope, run);

    [Doc("Writes values to the log.")]
    public void Log(params JsValue[] values) => run.Write(LineKind.Info, values);
    [Doc("Writes a warning to the log.")]
    public void Warn(params JsValue[] values) => run.Write(LineKind.Warning, values);
    [Doc("Writes a list of objects to the log as a table. Default columns: the properties of the objects.")]
    public void Table([Accepts("any[]")] JsValue rows, [Accepts("string[]")] string[]? columns = null) => run.Write(LineKind.Info, Tables.Text(run.Converter, rows, columns, run.IsShort));
    [Doc("Creates a file for the user: a text as it is, any other value as JSON. The file is offered for saving after the script has finished.")]
    public void Save(string name, [Accepts("any")] JsValue content) => run.Save(name, content);
    [Doc("Waits for the given number of seconds (maximum 3600), for example wait(0.5).")]
    public void Wait(double seconds)
    {
        if (seconds is not (>= 0 and <= 3600)) throw new ScriptMistake("The time of wait() must be between 0 and 3600 seconds.");
        run.Wait(async c => { await Task.Delay(TimeSpan.FromSeconds(seconds), c); return true; });
    }
    [Doc("Stops the script with an error message. All changes of the script are undone.")]
    public void Fail(string message) => throw new ScriptMistake(message);
    public override string ToString() => "globals";
}

[Doc("Log, with the function names of the JavaScript console.")]
internal sealed class ConsoleApi(Scope scope, ScriptRunner.Work run) : ApiObject(scope)
{
    public override string ToString() => "console";

    [Doc("Writes values to the log.")]
    public void Log(params JsValue[] values) => run.Write(LineKind.Info, values);
    [Doc("Same as log().")]
    public void Info(params JsValue[] values) => Log(values);
    [Doc("Same as log().")]
    public void Debug(params JsValue[] values) => Log(values);
    [Doc("Writes a warning to the log.")]
    public void Warn(params JsValue[] values) => run.Write(LineKind.Warning, values);
    [Doc("Writes an error to the log. The script continues.")]
    public void Error(params JsValue[] values) => run.Write(LineKind.Error, values);
    [Doc("Writes a list of objects to the log as a table. Default columns: the properties of the objects.")]
    public void Table([Accepts("any[]")] JsValue rows, [Accepts("string[]")] string[]? columns = null) => run.Write(LineKind.Info, Tables.Text(run.Converter, rows, columns, run.IsShort));
    [Doc("Clears the log.")]
    public void Clear() => run.Clear();
}

[Doc("Reads and writes CSV tables.")]
internal sealed class CsvApi(Scope scope, ScriptRunner.Work run) : ApiObject(scope)
{
    public override string ToString() => "csv";

    [Doc("Reads a CSV table. The first line contains the column names, each further line becomes an object with text values. Without a separator, semicolon, tab or comma is detected.", Type = "{ [column: string]: string }[]")]
    public Dictionary<string, object?>[] Parse(string text, string? separator = null)
    {
        var lines = Tables.Read(text, separator is { Length: > 0 } s ? s[0] : null);
        if (lines.Count == 0) return [];
        var names = lines[0].Select(n => n.Trim()).ToList();
        return [.. lines.Skip(1).Where(l => l.Any(c => c.Length > 0)).Select(l => names.Select((n, i) => (n, i)).Where(n => n.n.Length > 0).DistinctBy(n => n.n).ToDictionary(n => n.n, n => (object?)(n.i < l.Count ? l[n.i] : "")))];
    }

    [Doc("Converts a list of objects to a CSV table. Default columns: the properties of the objects. Default separator: comma.")]
    public string Stringify([Accepts("any[]")] JsValue rows, [Accepts("string[]")] string[]? columns = null, string separator = ",")
    {
        var (names, cells) = Tables.Cells(run.Converter, rows, columns);
        string Quoted(string s) => s.Contains(separator, StringComparison.Ordinal) || s.AsSpan().IndexOfAny('"', '\n', '\r') >= 0 ? $"\"{s.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : s;
        return string.Concat(cells.Prepend(names).Select(r => string.Join(separator, r.Select(Quoted)) + "\r\n"));
    }
}

/// <summary>Lists of objects as tables.</summary>
internal static class Tables
{
    public static (string[] Names, List<string[]> Cells) Cells(Converter converter, JsValue rows, string[]? columns)
    {
        if (!rows.IsArray()) throw new ScriptMistake("A table requires a list, for example [{ name: \"A\" }, { name: \"B\" }].");
        var all = rows.AsArray().Select(r => r switch
        {
            Face f => Converter.Fields(f.Target).ToDictionary(p => p.Key, p => converter.ToJs(p.Value)),
            _ when r.IsArray() => r.AsArray().Select((v, i) => (v, i)).ToDictionary(c => $"{c.i}", c => c.v),
            _ when r.IsObject() => r.AsObject().GetOwnProperties().ToDictionary(p => p.Key.ToString(), p => r.AsObject().Get(p.Key)),
            _ => new() { ["value"] = r },
        }).ToList();
        var names = columns ?? [.. all.SelectMany(r => r.Keys).Distinct()];
        return (names, [.. all.Select((r, i) => names.Select(n => r.TryGetValue(n, out var v) || rows.AsArray()[(uint)i] is Face f && ApiType.Of(f.Target.GetType()).Find(n) != null && (v = f.Get(n)) != null ? Shown.Cell(v) : "").ToArray())]);
    }

    /// <param name="isShort">The cells have a mark between them in place of straight columns.</param>
    public static string Text(Converter converter, JsValue rows, string[]? columns, bool isShort = false)
    {
        var (names, cells) = Cells(converter, rows, columns);
        if (names.Length == 0) return "(empty table)";
        string[] Flat(string[] row) => [.. row.Select(c => Near.Short(c.ReplaceLineEndings(" "), 60))];
        var all = cells.Select(Flat).ToList();
        if (isShort) return string.Join('\n', all.Prepend(names).Select(r => string.Join(" | ", r).TrimEnd()));
        var widths = names.Select((n, i) => all.Select(r => r[i].Length).Append(n.Length).Max()).ToArray();
        string Line(string[] row) => string.Join("  ", row.Select((c, i) => c.PadRight(widths[i]))).TrimEnd();
        return string.Join('\n', all.Select(Line).Prepend(string.Join("  ", widths.Select(w => new string('─', w)))).Prepend(Line(names)));
    }

    /// <summary>The lines of a table, with quoted cells that may go over several lines.</summary>
    public static List<List<string>> Read(string text, char? separator)
    {
        text = text.TrimStart('\uFEFF');
        var first = text.Split('\n', 2)[0];
        var by = separator ?? ";\t,".MaxBy(c => first.Count(f => f == c));
        var (all, line, cell, isQuoted) = (new List<List<string>>(), new List<string>(), new StringBuilder(), false);
        void Cell() { line.Add(cell.ToString()); cell.Clear(); }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (isQuoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else isQuoted = false;
            }
            else if (c == '"' && cell.Length == 0) isQuoted = true;
            else if (c == by) Cell();
            else if (c == '\n') { Cell(); all.Add(line); line = []; }
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || line.Count > 0) { Cell(); all.Add(line); }
        return all;
    }
}

/// <summary>Values of JavaScript as people read them.</summary>
internal static class Shown
{
    public static string Cell(JsValue v) => v.IsNull() || v.IsUndefined() ? "" : v.IsArray() ? string.Join(", ", v.AsArray().Select(Cell)) : v is Face f ? f.Target.ToString()! : v.IsObject() ? Text(v) : v.ToString();

    /// <summary>Texts as they are, objects of the project by their names, and the rest like JSON.</summary>
    public static string Text(JsValue v)
    {
        if (v.IsString()) return v.AsString();
        var to = new StringBuilder();
        Write(to, v, 0, []);
        return to.ToString();
    }

    private static void Write(StringBuilder to, JsValue v, int depth, HashSet<JsValue> around)
    {
        if (to.Length > 200_000) return;
        if (v is Face f) { to.Append(f.Target.Label); return; }
        if (v.IsString()) { to.Append(ApiObject.Show(v.AsString())); return; }
        if (v.IsCallable()) { to.Append("function"); return; }
        if (v is Jint.Native.Error.ErrorInstance || v.IsDate() || v.IsRegExp() || v.IsSymbol() || !v.IsObject()) { to.Append(v.IsNumber() ? v.AsNumber().ToString("R", CultureInfo.InvariantCulture) : v.ToString()); return; }
        if (depth > 6 || !around.Add(v)) { to.Append('…'); return; }
        var isList = v.IsArray();
        var parts = isList ? v.AsArray().Select(e => Part(null, e)).ToList()
            : v.AsObject().GetOwnProperties().Where(p => p.Value.Enumerable && p.Key.IsString()).Select(p => Part(p.Key.AsString(), v.AsObject().Get(p.Key))).ToList();
        around.Remove(v);
        if (parts.Count == 0) { to.Append(isList ? "[]" : v is JsSet or JsMap ? v.ToString() : "{}"); return; }
        var isShort = parts.Sum(p => p.Length + 2) < 100 && !parts.Any(p => p.Contains('\n', StringComparison.Ordinal));
        var indent = new string(' ', depth * 2 + 2);
        to.Append(isList ? '[' : '{').Append(isShort ? isList ? "" : " " : "\n" + indent)
            .AppendJoin(isShort ? ", " : ",\n" + indent, parts).Append(isShort ? isList ? "" : " " : "\n" + indent[2..]).Append(isList ? ']' : '}');

        string Part(string? name, JsValue value)
        {
            var one = new StringBuilder(name == null ? "" : name + ": ");
            Write(one, value, depth + 1, around);
            return one.ToString();
        }
    }
}
