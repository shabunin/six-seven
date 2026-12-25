using System.Globalization;
using System.Text.RegularExpressions;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting;

public enum ScriptParameterType
{
    /// <summary>One line of text.</summary>
    String,
    /// <summary>Several lines of text.</summary>
    Text,
    Number,
    Boolean,
    /// <summary>One of some texts.</summary>
    Choice,
    /// <summary>The text of a file.</summary>
    File,
}

/// <summary>A value that a script asks for.</summary>
/// <param name="Default">What it is when nobody gives it; null when somebody has to.</param>
public sealed record ScriptParameter(string Name, ScriptParameterType Type, string? Default, string Text, IReadOnlyList<string> Choices)
{
    public bool IsRequired => Default == null;

    /// <summary>The value for the script: a text, a number, or true or false.</summary>
    internal object Read(object? given)
    {
        var text = given switch { null => Default ?? throw new ScriptMistake($"The script needs the parameter {Name}{(Text.Length > 0 ? $": {Text}" : ".")}"), bool b => b ? "true" : "false", _ => Convert.ToString(given, CultureInfo.InvariantCulture)! };
        switch (Type)
        {
            case ScriptParameterType.Number: return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : throw new ScriptMistake($"The parameter {Name} has to be a number, not \"{Near.Short(text, 40)}\".");
            case ScriptParameterType.Boolean:
                return text.ToLowerInvariant() switch { "true" or "yes" or "1" or "on" => true, "false" or "no" or "0" or "off" or "" => false, _ => throw new ScriptMistake($"The parameter {Name} has to be true or false, not \"{Near.Short(text, 40)}\".") };
            case ScriptParameterType.Choice: return Choices.FirstOrDefault(c => c.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? throw new ScriptMistake($"The parameter {Name} has to be one of {string.Join(", ", Choices)}, not \"{Near.Short(text, 40)}\".");
            default: return text;
        }
    }
}

/// <summary>
/// What a script says about itself in the comment at its beginning:
/// <code>
/// /**
///  * @name Rooms
///  * Makes a room with its lights.
///  * @param {number} lights=2 - How many lights
///  */
/// </code>
/// </summary>
public sealed partial record ScriptHeader(string? Name, string Description, IReadOnlyList<ScriptParameter> Parameters)
{
    [GeneratedRegex(@"\A\uFEFF?\s*(?:/\*(?<block>.*?)\*/|(?<lines>(?:[ \t]*//[^\n]*\n?)+))", RegexOptions.Singleline)] private static partial Regex Comment();
    [GeneratedRegex(@"^@param\s+(?:\{(?<type>[^}]*)\}\s*)?(?<open>\[)?\s*(?<name>[A-Za-z_$][\w$]*)\s*(?:=\s*(?<default>""[^""]*""|'[^']*'|.*?))?\s*(?(open)\])\s*(?:(?:^|\s+)-\s+(?<text>.*))?$")] private static partial Regex Parameter();

    public static ScriptHeader Read(string code)
    {
        if (Comment().Match(code) is not { Success: true } m) return new(null, "", []);
        var lines = (m.Groups["block"] is { Success: true } b ? b.Value.Split('\n').Select(l => l.Trim().TrimStart('*').Trim()) : m.Groups["lines"].Value.Split('\n').Select(l => l.Trim().TrimStart('/').Trim())).ToList();
        string? name = null;
        var (text, parameters) = (new List<string>(), new List<ScriptParameter>());
        foreach (var l in lines)
        {
            if (l.StartsWith("@name ", StringComparison.Ordinal)) name = l[6..].Trim();
            else if (l.StartsWith("@description ", StringComparison.Ordinal)) text.Add(l[13..].Trim());
            else if (l.StartsWith("@param", StringComparison.Ordinal)) { if (Of(l) is { } p && parameters.TrueForAll(o => o.Name != p.Name)) parameters.Add(p); }
            else if (!l.StartsWith('@')) text.Add(l);
        }
        return new(name, string.Join('\n', text).Trim(), parameters);
    }

    [GeneratedRegex(@"^[\s*/]*@name[ \t]+(?<name>[^\r\n]*)", RegexOptions.Multiline)] private static partial Regex Named();

    /// <summary>Where the name stands in a code. Null when its header has none.</summary>
    public static (int At, int Length)? NameIn(string code)
    {
        if (Comment().Match(code) is not { Success: true } m) return null;
        var all = m.Groups["block"] is { Success: true } b ? b : m.Groups["lines"];
        return Named().Matches(all.Value).LastOrDefault()?.Groups["name"] is { } name && name.Value.TrimEnd() is { Length: > 0 } text ? (all.Index + name.Index, text.Length) : null;
    }

    private static ScriptParameter? Of(string line)
    {
        if (Parameter().Match(line) is not { Success: true } m) return null;
        static string Bare(string s) => s.Length > 1 && s[0] is '"' or '\'' && s[^1] == s[0] ? s[1..^1] : s;
        var type = m.Groups["type"].Value.Trim();
        var choices = type.Contains('|', StringComparison.Ordinal) || type.StartsWith('"') || type.StartsWith('\'') ? type.Split('|').Select(c => Bare(c.Trim())).ToList() : [];
        var kind = choices.Count > 0 ? ScriptParameterType.Choice : type.ToLowerInvariant() switch
        {
            "number" or "integer" => ScriptParameterType.Number,
            "boolean" or "bool" => ScriptParameterType.Boolean,
            "text" => ScriptParameterType.Text,
            "file" => ScriptParameterType.File,
            _ => ScriptParameterType.String,
        };
        // JSDoc writes what may be left out as [name].
        // A text of several lines is written with \n between them.
        var given = m.Groups["default"] is { Success: true } d ? Bare(d.Value.Trim()) is var text && kind == ScriptParameterType.Text ? text.Replace("\\n", "\n", StringComparison.Ordinal) : text : m.Groups["open"].Success ? kind switch { ScriptParameterType.Number => "0", ScriptParameterType.Boolean => "false", ScriptParameterType.Choice => choices[0], _ => "" } : null;
        return new(m.Groups["name"].Value, kind, given, m.Groups["text"].Value.Trim(), choices);
    }
}
