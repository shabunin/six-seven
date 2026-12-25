using System.Reflection;
using System.Text;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting;

/// <summary>A script that is kept under a name.</summary>
/// <param name="Path">The file; null when it has none of its own.</param>
public sealed record SavedScript(string Name, string Code, ScriptPlace Place, string? Path, DateTime Changed)
{
    /// <summary>It comes with the program. Saving one under its name puts the user's own in its place.</summary>
    public bool IsSample => Place == ScriptPlace.Sample;
    /// <summary>The name that means this one and no other, wherever it is asked for in the program: for one of a project it has the place before it.</summary>
    public string Key => Place == ScriptPlace.Project ? SavedScripts.InProject + Name : Name;
    public ScriptHeader Header => field ??= ScriptHeader.Read(Code);
    /// <summary>What it is in the project.</summary>
    internal object? Thing { get; init; }
    /// <summary>Whether this is the same script. One of a project stays the same when it gets another name.</summary>
    public bool Is(SavedScript other) => Place == other.Place && (Thing != null ? Thing == other.Thing : Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase));
    /// <summary>The name in its header, or that of the file.</summary>
    public string Title => Header.Name ?? Name;
}

/// <summary>The saved scripts of the user: one file for each in a folder, and the samples of the program. Of what is written over or deleted the earlier versions stay in a folder below.</summary>
public sealed class ScriptLibrary(string? folder = null)
{
    private const string Ending = ".js";
    private static readonly IReadOnlyList<SavedScript> Samples = [.. Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.EndsWith(Ending, StringComparison.Ordinal) && n != "ets5jint.js")
        .Select(n => new SavedScript(n[..^Ending.Length], Resource(n), ScriptPlace.Sample, null, default)).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The name in <see cref="AppContext"/> of the folder that the program was told to use. Script Studio is loaded as an app of its own, and this reaches it there.</summary>
    public const string FolderSetting = "SixSeven.Scripts";

    /// <summary>Where they are when nobody says otherwise.</summary>
    /// <remarks>A new account may have no such folder yet. Unless it is asked not to look, .NET has no path then, and all would go where the program was started.</remarks>
    public static string DefaultFolder => AppContext.GetData(FolderSetting) as string ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "scripts");
    public string Folder { get; } = folder ?? DefaultFolder;
    private string History => Path.Combine(Folder, ".history");

    internal static string Resource(string name)
    {
        using var s = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
        return s.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>The name without "./" and ".js".</summary>
    internal static string Bare(string name)
    {
        if (name.StartsWith("./", StringComparison.Ordinal)) name = name[2..];
        return name.EndsWith(Ending, StringComparison.OrdinalIgnoreCase) ? name[..^Ending.Length] : name;
    }

    /// <summary>Whether a script can have this name: one that each system can have as a name of a file.</summary>
    public static bool IsName(string name) => name.Length is > 0 and <= 80 && name.Trim() == name && !name.StartsWith('.') && !name.EndsWith('.') && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')');

    /// <summary>A name that a script can have, made of the one in its header. That may have any letters.</summary>
    public static string NameFor(string title)
    {
        var name = string.Join(' ', new string([.. title.Where(c => IsName($"a{c}a"))]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return name[..Math.Min(name.Length, 80)].Trim(' ', '.') is { Length: > 0 } n ? n : "Script";
    }

    internal static string Checked(string name) => Bare(name) is var n && IsName(n) ? n : throw new ScriptMistake($"\"{name}\" cannot be the name of a script. Use letters, digits, spaces, '-', '_' and '.', at most 80 of them.");
    private string FileOf(string name) => Path.Combine(Folder, name + Ending);

    /// <summary>The scripts of the user, and the samples that they have none of their own for.</summary>
    public IReadOnlyList<SavedScript> All()
    {
        var own = Directory.Exists(Folder) ? new DirectoryInfo(Folder).EnumerateFiles("*" + Ending).Where(f => IsName(f.Name[..^Ending.Length])).Select(Read).OfType<SavedScript>().OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList() : [];
        return [.. own, .. Samples.Where(s => !own.Exists(o => o.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase)))];
    }

    private static SavedScript? Read(FileInfo f)
    {
        try { return new(f.Name[..^Ending.Length], File.ReadAllText(f.FullName), ScriptPlace.Global, f.FullName, f.LastWriteTimeUtc); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public SavedScript? Find(string name)
    {
        name = Bare(name);
        if (!IsName(name)) return null;
        // The file system may tell capital letters from small ones, and people do not.
        return All().FirstOrDefault(s => s.Name == name) ?? All().FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Saves a script.</summary>
    /// <param name="replace">Whether one with this name may be written over. It goes into the history then.</param>
    public SavedScript Save(string name, string code, bool replace)
    {
        name = Checked(name);
        var before = Find(name);
        if (before is { IsSample: false })
        {
            if (before.Code == code) return before;
            if (!replace) throw new ScriptMistake($"There is a script \"{before.Name}\" already.");
            name = before.Name;
            Keep(before);
        }
        Directory.CreateDirectory(Folder);
        // First beside it, so that a full disk does not take the old one away.
        var (file, beside) = (FileOf(name), FileOf(name) + ".new");
        File.WriteAllText(beside, code, new UTF8Encoding(false));
        File.Move(beside, file, true);
        return Read(new(file))!;
    }

    /// <summary>Takes a script out of the library. It stays in the history.</summary>
    public void Delete(string name)
    {
        if (Find(name) is not { } s) throw new ScriptMistake($"There is no script \"{name}\".");
        if (s.IsSample) throw new ScriptMistake($"\"{s.Name}\" comes with the program and cannot be deleted.");
        Keep(s);
        File.Delete(s.Path!);
    }

    public SavedScript Rename(string name, string to)
    {
        if (Find(name) is not { IsSample: false } s) throw new ScriptMistake($"There is no script \"{name}\" of your own.");
        to = Checked(to);
        if (Find(to) is { IsSample: false } taken && taken.Name != s.Name) throw new ScriptMistake($"There is a script \"{taken.Name}\" already.");
        File.Move(s.Path!, FileOf(to));
        return Find(to)!;
    }

    private void Keep(SavedScript s)
    {
        var to = Path.Combine(History, s.Name);
        Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(to, $"{DateTime.UtcNow:yyyy-MM-dd'T'HH-mm-ss-fff}{Ending}"), s.Code, new UTF8Encoding(false));
    }

    /// <summary>The earlier versions of a script, the newest first.</summary>
    public IReadOnlyList<SavedScript> Versions(string name)
    {
        name = Checked(name);
        var from = Path.Combine(History, Find(name)?.Name ?? name);
        return Directory.Exists(from) ? [.. new DirectoryInfo(from).EnumerateFiles("*" + Ending).OrderByDescending(f => f.Name, StringComparer.Ordinal).Select(Read).OfType<SavedScript>()] : [];
    }
}
