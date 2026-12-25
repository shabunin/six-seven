using System.Text.Json;

namespace SixSeven.TryApps;

/// <summary>Something that went wrong, whether the app has caught it or not.</summary>
/// <param name="Kind">missing: a name is not there; sdk: a part of the SDK is not there yet; platform: .NET has no such thing any more, or not here;
/// error: nobody has caught it; caught: the app has caught it.</param>
/// <param name="Where">The method of the app that it happened in.</param>
internal sealed record Problem(string Kind, string What, string Where);

/// <summary>What came of one app. It is written after each step, so that it is there even when the process ends all of a sudden.</summary>
internal sealed class Result
{
    public string File { get; init; } = "";
    public string Title { get; set; } = "";
    public string Stage { get; set; } = Stages.Begin;
    public Dictionary<string, int> Problems { get; init; } = [];
    public ProductFixture? Fixture { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PanelCheck? Check { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LinkedGroups { get; set; }
    public List<string> Pictures { get; set; } = [];
    /// <summary>The texts of the windows that the app has opened by itself, its messages, and the files it asked for.</summary>
    public List<string> Windows { get; init; } = [];
    public void Say(string text)
    {
        if (Now != null) text += $" (after {Now})";
        lock (Problems) if (Windows.Count < 80 && !Windows.Contains(text)) Windows.Add(text);
    }
    public int Texts { get; set; }
    /// <summary>What was pressed when something went wrong for the first time.</summary>
    public Dictionary<string, string> After { get; init; } = [];
    /// <summary>What was pressed last.</summary>
    public string? Now { get; set; }
    /// <summary>How many things were pressed, and those that the mouse did not get at.</summary>
    public int Acts { get; set; }
    public List<string> Hidden { get; set; } = [];
    /// <summary>How the process ended, when it did not end by itself.</summary>
    public string? End { get; set; }

    private const char Between = '\t';
    public void Add(Problem p)
    {
        lock (Problems)
        {
            var key = string.Join(Between, p.Kind, p.What, p.Where);
            Problems[key] = Problems.GetValueOrDefault(key) + 1;
            if (Now != null) After.TryAdd(key, Now);
        }
    }

    public IEnumerable<(Problem Problem, int Times)> All() => Problems.Select(p => (p.Key.Split(Between) is var k ? new Problem(k[0], k[1], k[2]) : null!, p.Value));
    public string? AfterWhat(Problem p) => After.GetValueOrDefault(string.Join(Between, p.Kind, p.What, p.Where));
    public bool IsOpen => Stage is Stages.Open or Stages.Done;
    internal bool HasError { get { lock (Problems) return All().Any(p => p.Problem.Kind == "error"); } }

    public void Write(string file)
    {
        string text;
        lock (Problems) text = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        System.IO.File.WriteAllText(file, text);
    }

    public static Result? Read(string file)
    {
        try { return JsonSerializer.Deserialize<Result>(System.IO.File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }
}

internal static class Stages
{
    public const string Begin = "the program starts", Project = "the project is open", Package = "the app is unpacked", Made = "the app was made", Open = "its panel is open", Done = "all was looked at";
}
