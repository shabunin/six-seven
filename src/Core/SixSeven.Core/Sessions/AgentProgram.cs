using System.Text.Encodings.Web;
using System.Text.Json;

namespace SixSeven.Core.Sessions;

/// <summary>
/// The program that AI agents come through. A program for agents starts it, and talks with it over its standard input and
/// output. Here is what the user copies, so that the other program knows of it.
/// </summary>
public static class AgentProgram
{
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>It lies beside the program with the windows.</summary>
    public static string File => Path.Combine(AppContext.BaseDirectory, "SixSeven.Scripts" + (OperatingSystem.IsWindows() ? ".exe" : ""));

    /// <summary>What most programs for agents take into their settings.</summary>
    /// <param name="with">The command line of our program.</param>
    public static string Settings(IEnumerable<string> with) => JsonSerializer.Serialize(new { mcpServers = new { knx = new { command = File, args = with } } }, Format);

    /// <summary>The line that starts Claude Code with such settings out of a file. It keeps nothing of them for later.</summary>
    public static string Line(string settings) => $"claude --mcp-config {Quoted(settings)}";

    /// <summary>A part of a command line.</summary>
    public static string Quoted(string s)
    {
        // Some shells of Windows take a backslash for more than a backslash when it is not in quotes.
        if (OperatingSystem.IsWindows()) return s.All(c => char.IsLetterOrDigit(c) || c is '/' or ':' or '.' or '-' or '_' or '+') ? s : $"\"{s}\"";
        return s.All(c => char.IsLetterOrDigit(c) || c is '/' or ':' or '.' or '-' or '_' or '+') ? s : $"'{s.Replace("'", "'\\''", StringComparison.Ordinal)}'";
    }
}
