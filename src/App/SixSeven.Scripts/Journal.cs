using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SixSeven.Scripts;

/// <summary>
/// Writes down what was done on the bus, so that a person can look later: a line of JSON for each, and a file for each
/// month. Several servers may write into the same one.
/// </summary>
/// <param name="who">The agent that does it, by the name that it has at the moment.</param>
internal sealed class Journal(string? folder, Func<string?> who)
{
    private static readonly JsonSerializerOptions Format = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly Lock _lock = new();

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "journal");
    public string Folder { get; } = folder ?? DefaultFolder;

    /// <param name="project">The session that the agent works in, and by the name that it has there.</param>
    /// <param name="device">What it was done to: a device, a line, a group address or an interface.</param>
    public void Note(string tool, OpenProject project, string? device, string result)
    {
        var now = DateTimeOffset.Now;
        var line = JsonSerializer.Serialize(new { time = now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture), who = project.Me ?? who(), tool, project = project.Session, device, result = result.ReplaceLineEndings(" ") }, Format) + "\n";
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(Folder);
                using var f = new FileStream(Path.Combine(Folder, $"bus-{now:yyyy-MM}.jsonl"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                f.Write(Encoding.UTF8.GetBytes(line));
            }
        }
        // What was done is done. The user of the server sees that it is not written down.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"The journal cannot be written: {e.Message}"); }
    }
}
