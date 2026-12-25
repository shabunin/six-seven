using System.Text.Json;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>
/// What the quick menu was used for, so that it comes first the next time. This stays on this computer: what is for all projects
/// lies with the settings, and what is in a project lies beside its view, and not in its file.
/// </summary>
/// <param name="file">Where it is written down. Without a file it is only known until the program ends.</param>
internal sealed class Habits(string? file, TimeProvider? clock = null)
{
    /// <summary>One thing that was used.</summary>
    /// <param name="Score">How often, where each time counts half as much after two weeks.</param>
    internal sealed record Use(double Score, DateTime Last);

    /// <summary>So many are kept. Those that were not used for the longest time go.</summary>
    private const int Most = 300;
    private const double HalfAfterDays = 14;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private Dictionary<string, Use> _uses = Read(file) ?? [];

    public string? File => file;

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;
    private double ScoreOf(Use use) => use.Score * Math.Pow(0.5, Math.Max(0, (Now - use.Last).TotalDays) / HalfAfterDays);

    /// <summary>How much further up this comes, from 0 for what was never used to nearly 0.15. A line that fits the typed letters much better stays before it.</summary>
    public double Lift(string key) => _uses.TryGetValue(key, out var use) ? 0.15 * (1 - 1 / (1 + ScoreOf(use))) : 0;

    /// <summary>What was used and when, the last one first.</summary>
    public IEnumerable<(string Key, DateTime At)> Uses => _uses.OrderByDescending(u => u.Value.Last).Select(u => (u.Key, u.Value.Last));
    public IEnumerable<string> Last => Uses.Select(u => u.Key);

    /// <summary>Reads again what was written: another window may have been used meanwhile.</summary>
    public void Renew() { if (Read(file) is { } now) _uses = now; }

    public void Note(string key)
    {
        Renew();
        _uses[key] = new((_uses.TryGetValue(key, out var use) ? ScoreOf(use) : 0) + 1, Now);
        foreach (var old in Last.Skip(Most).ToList()) _uses.Remove(old);
        if (file == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            System.IO.File.WriteAllText(file, JsonSerializer.Serialize(_uses));
        }
        // It is of use only until then, and nothing is lost.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Quick menu", "WARN", $"{file} cannot be written: {e.Message}"); }
    }

    private static Dictionary<string, Use>? Read(string? file)
    {
        if (file == null || !System.IO.File.Exists(file)) return null;
        try { return JsonSerializer.Deserialize<Dictionary<string, Use>>(System.IO.File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write("Quick menu", "WARN", $"{file} cannot be read: {e.Message}");
            return null;
        }
    }
}
