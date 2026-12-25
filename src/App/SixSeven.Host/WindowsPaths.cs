namespace SixSeven.Host;

/// <summary>
/// Names of files as apps put them together, on a system that is not Windows: \ between the folders, large and small letters as it
/// comes, and drives. <see cref="Retarget"/> sends every name of a file through here that an app gives to .NET.
/// </summary>
public static class WindowsPaths
{
    // Set only in a disposable, single-app test process.
    internal static string? TestProfile { get; set; }
    /// <summary>Where apps lie. One is added when it is opened.</summary>
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Apps = new(StringComparer.Ordinal);
    private static string Drives => Path.Combine(TestProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "drives");

    public static string? Here(string? path)
    {
        // "file://" and "pack://" are no names of files.
        if (string.IsNullOrEmpty(path) || path.Contains("://", StringComparison.Ordinal)) return path;
        // A few older apps use a literal placeholder instead of the current user's data folder.
        const string data = "C:/User/AppData";
        if (path.Length >= data.Length && path[..data.Length].Replace('\\', '/').Equals(data, StringComparison.OrdinalIgnoreCase)
            && (path.Length == data.Length || path[data.Length] is '/' or '\\'))
            return PrivatePath(Path.Combine(Drives, "c", "User", "AppData"), path[data.Length..]);
        if (OperatingSystem.IsWindows()) return path;
        if (path.Length > 1 && path[1] == ':' && char.IsAsciiLetter(path[0])) path = $"{Drives}/{char.ToLowerInvariant(path[0])}/{path[2..].TrimStart('\\', '/')}";
        path = path.Replace('\\', '/');
        // Many apps cut "file:///" off the address of their library. On Windows a drive is left, here the first / is gone with it.
        if (path[0] != '/' && Apps.Keys.Any(a => path.StartsWith(a[1..], StringComparison.Ordinal))) path = "/" + path;
        return AsItIs(path);
    }

    internal static string PrivatePath(string root, string suffix)
    {
        var relative = suffix.Replace('\\', '/').TrimStart('/');
        if (relative.Split('/').Any(s => s == ".." || s.Contains(':')))
            throw new IOException("Invalid application data path.");
        return Path.GetFullPath(Path.Combine(root, relative));
    }

    /// <summary>
    /// Folders that Windows has for all users. Elsewhere .NET gives folders of the system there, where a user may not write: apps keep their
    /// catalogs and settings in them, so they get the folders that the same names on drive C: have here.
    /// </summary>
    public static string Folder(Environment.SpecialFolder folder, Environment.SpecialFolderOption option = Environment.SpecialFolderOption.None)
    {
        if (TestProfile is { } profile && folder is Environment.SpecialFolder.ApplicationData or Environment.SpecialFolder.LocalApplicationData
            or Environment.SpecialFolder.CommonApplicationData or Environment.SpecialFolder.UserProfile)
            return Directory.CreateDirectory(Path.Combine(profile, folder.ToString())).FullName;
        var windows = OperatingSystem.IsWindows() ? null : folder switch
        {
            Environment.SpecialFolder.CommonApplicationData => @"C:\ProgramData",
            Environment.SpecialFolder.CommonDocuments => @"C:\Users\Public\Documents",
            Environment.SpecialFolder.CommonDesktopDirectory => @"C:\Users\Public\Desktop",
            Environment.SpecialFolder.CommonTemplates => @"C:\ProgramData\Microsoft\Windows\Templates",
            _ => null,
        };
        if (windows == null) return Environment.GetFolderPath(folder, option);
        // Windows has them all the time.
        return Directory.CreateDirectory(Here(windows)!).FullName;
    }

    /// <summary>The name with the letters that it has on the disk. What is not there yet stays as the app says it.</summary>
    internal static string AsItIs(string path)
    {
        if (path[0] != '/' || File.Exists(path) || Directory.Exists(path)) return path;
        var (at, parts) = ("/", path.Split('/', StringSplitOptions.RemoveEmptyEntries));
        for (var i = 0; i < parts.Length; i++)
        {
            var next = Path.Combine(at, parts[i]);
            if (!File.Exists(next) && !Directory.Exists(next))
            {
                string? alike = null;
                try { if (Directory.Exists(at)) alike = Directory.EnumerateFileSystemEntries(at).FirstOrDefault(e => Path.GetFileName(e).Equals(parts[i], StringComparison.OrdinalIgnoreCase)); }
                catch (UnauthorizedAccessException) { }
                if (alike == null) return Path.Combine(at, string.Join('/', parts[i..])) + (path.EndsWith('/') ? "/" : "");
                next = alike;
            }
            at = next;
        }
        return at;
    }
}
