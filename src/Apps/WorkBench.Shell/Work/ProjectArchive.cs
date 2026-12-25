using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SixSeven.Host;

/// <summary>
/// Copies of project files, several of each. The archive of the user is one, and what files were before they were
/// saved is another. Each project has a folder of its own there, with the copies and a list of them, so that they can
/// also be found without the program.
/// </summary>
/// <param name="most">So many of the last copies of a project are kept, and some older ones: see <see cref="Staying"/>. Those that the user wrote something about stay, and are not counted.</param>
internal sealed class ProjectArchive(string folder, int most)
{
    internal sealed record Copy(string File, DateTime Time, string Comment, long Size, int Devices = 0);

    /// <summary>A project that has copies.</summary>
    internal sealed record Entry(string Name, string Source, List<Copy> Copies)
    {
        [System.Text.Json.Serialization.JsonIgnore] public string Folder { get; init; } = "";
        [System.Text.Json.Serialization.JsonIgnore] public Copy Newest => Copies[^1];
        public string PathOf(Copy copy) => Path.Combine(Folder, copy.File);
    }

    private const string List = "archive.json";
    private static readonly JsonSerializerOptions Look = new() { WriteIndented = true };

    public string Folder { get; } = folder;

    /// <summary>All projects with copies, the one that got the last copy first.</summary>
    public IReadOnlyList<Entry> Projects()
    {
        try
        {
            return !Directory.Exists(Folder) ? [] : [.. Directory.EnumerateDirectories(Folder).Select(Read).OfType<Entry>().OrderByDescending(e => e.Newest.Time)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("Archive", "WARN", $"{Folder}: {e.Message}");
            return [];
        }
    }

    public Entry? Find(string source) => Read(PlaceOf(source));

    /// <summary>The folder of a project: its name, and something that tells it from another of the same name.</summary>
    private string PlaceOf(string source)
    {
        source = Path.GetFullPath(source);
        var same = OperatingSystem.IsWindows() ? source.ToUpperInvariant() : source;
        var name = string.Concat(Path.GetFileNameWithoutExtension(source).Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '.' ? '_' : c));
        return Path.Combine(Folder, $"{(name.Length > 60 ? name[..60] : name)}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(same)))[..8]}");
    }

    /// <returns>Null when there is nothing that can be read.</returns>
    private static Entry? Read(string place)
    {
        var list = Path.Combine(place, List);
        if (!File.Exists(list)) return null;
        try
        {
            if (JsonSerializer.Deserialize<Entry>(File.ReadAllText(list)) is not { Copies: not null } e) return null;
            // A list from somewhere else must not lead out of its folder, and a file may have been taken away by hand.
            e.Copies.RemoveAll(c => c.File != Path.GetFileName(c.File) || !File.Exists(Path.Combine(place, c.File)));
            return e.Copies.Count == 0 ? null : e with { Folder = place };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write("Archive", "WARN", $"{list}: {e.Message}");
            return null;
        }
    }

    private static void Write(Entry entry)
    {
        var list = Path.Combine(entry.Folder, List);
        File.WriteAllText(list + ".new", JsonSerializer.Serialize(entry, Look));
        File.Move(list + ".new", list, true);
    }

    /// <summary>Copies a project file as it is now.</summary>
    /// <returns>The copy; the last one when nothing has changed since and there is nothing to say about it.</returns>
    public Copy Keep(string source, string comment = "", int devices = 0)
    {
        source = Path.GetFullPath(source);
        var place = PlaceOf(source);
        var entry = Read(place) ?? new Entry(Path.GetFileNameWithoutExtension(source), source, []) { Folder = place };
        if (comment.Length == 0 && entry.Copies.Count > 0 && Same(source, entry.PathOf(entry.Newest))) return entry.Newest;
        Directory.CreateDirectory(place);
        var now = DateTime.Now;
        var stem = now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
        var name = stem + ".knxproj";
        for (var n = 2; File.Exists(Path.Combine(place, name)); n++) name = $"{stem} ({n}).knxproj";
        // Half a copy would be worse than none.
        var file = Path.Combine(place, name);
        File.Copy(source, file + ".new", true);
        File.Move(file + ".new", file);
        var copy = new Copy(name, now, comment, new FileInfo(file).Length, devices);
        entry.Copies.Add(copy);
        List<Copy> silent = [.. entry.Copies.Where(c => c.Comment.Length == 0)];
        var old = silent.Except(Staying(silent, most)).ToList();
        entry.Copies.RemoveAll(old.Contains);
        Write(entry);
        foreach (var o in old) File.Delete(entry.PathOf(o));
        return copy;
    }

    /// <summary>
    /// What stays of the copies that nobody wrote something about. A mistake may be seen only days later, and who saves often
    /// has the last ones all from the same hour. So besides them the last copy of each of the last 7 days stays, and that of
    /// each of the last 4 weeks before them. Days and weeks without a copy are not counted: then a project that was left alone
    /// for months does not lose its old states when the work goes on.
    /// </summary>
    internal static IReadOnlySet<Copy> Staying(IReadOnlyList<Copy> copies, int most)
    {
        static DateTime Monday(DateTime t) => t.Date.AddDays(-(((int)t.DayOfWeek + 6) % 7));
        var days = copies.GroupBy(c => c.Time.Date).OrderBy(d => d.Key).Select(d => d.Last()).TakeLast(7).ToList();
        // The week in which these days begin has its last copy among them.
        var weeks = copies.GroupBy(c => Monday(c.Time)).OrderBy(w => w.Key).TakeWhile(w => w.Key < Monday(days[0].Time)).Select(w => w.Last()).TakeLast(4);
        return new HashSet<Copy>([.. copies.TakeLast(most), .. days, .. weeks]);
    }

    private static bool Same(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using Stream x = File.OpenRead(a), y = File.OpenRead(b);
        return SHA256.HashData(x).AsSpan().SequenceEqual(SHA256.HashData(y));
    }

    /// <summary>Takes a copy away; with the last one the project goes from here too.</summary>
    public static void Delete(Entry entry, Copy copy)
    {
        entry.Copies.Remove(copy);
        if (entry.Copies.Count > 0) Write(entry); else File.Delete(Path.Combine(entry.Folder, List));
        File.Delete(entry.PathOf(copy));
        // Something else may lie there: then the folder stays.
        if (entry.Copies.Count == 0 && !Directory.EnumerateFileSystemEntries(entry.Folder).Any()) Directory.Delete(entry.Folder);
    }

    /// <summary>Takes all copies of a project away.</summary>
    public static void Delete(Entry entry) { foreach (var c in entry.Copies.ToList()) Delete(entry, c); }

    internal static string SizeOf(long bytes) => bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024):N0} KB" : $"{bytes / 1048576.0:N1} MB";
}
