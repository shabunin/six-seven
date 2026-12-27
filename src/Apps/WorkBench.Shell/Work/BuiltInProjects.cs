using System.Text.Json;

namespace SixSeven.Host;

/// <summary>
/// The projects that come with the program. They lie beside it, where a user may not be allowed to write. So a fresh installation
/// gets copies of them, which are the user's own.
/// </summary>
internal static class BuiltInProjects
{
    /// <param name="Devices">How many devices it has, for its card on the start page.</param>
    /// <param name="Workspace">The views that it opens with the first time, as they are saved with a project.</param>
    internal sealed record BuiltIn(string File, int Devices, JsonElement Workspace);

    internal static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "projects");

    /// <summary>The projects of a folder, from the list that lies there.</summary>
    internal static BuiltIn[] In(string folder) => Path.Combine(folder, "projects.json") is var list && File.Exists(list) ? JsonSerializer.Deserialize<BuiltIn[]>(File.ReadAllText(list)) ?? [] : [];

    /// <summary>Puts them on the start page when it was never filled. Whoever takes them off does not get them again.</summary>
    /// <param name="settings">The folder with the settings of the user. The copies go into a folder beside it.</param>
    /// <param name="from">Where the projects are: usually beside the program.</param>
    internal static void Put(string settings, string? from = null)
    {
        var recent = Path.Combine(settings, ProjectView.RecentName);
        if (File.Exists(recent)) return;
        from ??= Folder;
        try
        {
            var devices = new Dictionary<string, int>();
            foreach (var project in In(from))
            {
                var file = Path.GetFullPath(Path.Combine(settings, "..", "projects", project.File));
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                // When only the settings have gone, this is the project as the user has left it. A copy by the system could not be
                // written to, if the one beside the program cannot.
                if (!File.Exists(file)) File.WriteAllBytes(file, File.ReadAllBytes(Path.Combine(from, project.File)));
                var layout = ProjectView.LayoutOf(settings, file);
                Directory.CreateDirectory(Path.GetDirectoryName(layout)!);
                if (!File.Exists(layout)) File.WriteAllText(layout, project.Workspace.GetRawText());
                devices[file] = project.Devices;
            }
            if (devices.Count == 0) return;
            File.WriteAllText(Path.Combine(settings, ProjectView.DevicesName), JsonSerializer.Serialize(devices));
            File.WriteAllText(recent, JsonSerializer.Serialize(devices.Keys));
        }
        // The program is of use without them.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Write("Projects", "WARN", $"Built-in projects not available: {e.Message}"); }
    }
}
