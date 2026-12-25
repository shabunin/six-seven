using Knx.Ets.Sdk.Project;

namespace SixSeven.Scripting;

/// <summary>
/// Runs one line after the other, and keeps the variables between them. What a line changes in the project is one step that
/// can be undone.
/// </summary>
public sealed class ScriptConsole(Project project, ScriptLibrary? library = null)
{
    private readonly ScriptRunner.Work _work = new(project, library, new("") { Mode = ScriptMode.Apply });
    private readonly List<string> _lines = [];

    /// <summary>The lines that went well, for those who help to write the next one.</summary>
    public string Before => string.Concat(_lines.Select(l => l + "\n"));

    /// <summary>Runs a line. The value of the last one is kept in _.</summary>
    public ScriptResult Run(ScriptRequest line)
    {
        var made = _work.Line(line with { Mode = ScriptMode.Apply });
        if (made.IsOk) _lines.Add(line.Code);
        return made;
    }
}
