namespace SixSeven.Core;

/// <summary>The folder of an agent. Only what is in it is read and written for the agent.</summary>
public sealed class AgentFolder(string folder)
{
    private static readonly StringComparison Names = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    /// <summary>So many links are followed from one to the next.</summary>
    private const int MostLinks = 20;

    public string Folder { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>The whole path of something in the folder, whether it is there already or not. Null when it lies elsewhere.</summary>
    public string? Find(string name) => Find(Path.GetFullPath(name, Folder), 0);

    private string? Find(string path, int links)
    {
        if (string.Equals(Path.TrimEndingDirectorySeparator(path), Folder, Names)) return Folder;
        if (!IsInside(path) || links > MostLinks) return null;
        // A link in the folder may lead out of it, also to something that is not there yet, and also over another link.
        for (var at = path; at != null && at.Length > Folder.Length; at = Path.GetDirectoryName(at))
            if (new FileInfo(at) is { LinkTarget: not null } link && !(TargetOf(link) is { } real && Find(real, links + 1) != null)) return null;
        return path;
    }

    private static string? TargetOf(FileInfo link)
    {
        try { return link.ResolveLinkTarget(false)?.FullName; }
        catch (IOException) { return null; }
    }

    /// <summary>Whether a file or a folder lies in it.</summary>
    public bool Holds(string path) => Find(path) != null;

    private bool IsInside(string path) => path.StartsWith(Folder.EndsWith(Path.DirectorySeparatorChar) ? Folder : Folder + Path.DirectorySeparatorChar, Names);
}
