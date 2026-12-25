using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>What a split project knows of where it comes from.</summary>
/// <param name="Cookie">Tells this split from all others.</param>
/// <param name="Master">The name of the project that it was split from.</param>
/// <param name="Parts">The identifiers of the parts that are worked on in it.</param>
/// <param name="PartNames">These parts for the user.</param>
/// <param name="Files">A hash of each file that apps keep with devices.</param>
/// <param name="Base">The data of the project at the time of the split, compressed.</param>
internal sealed record SplitNote(Guid Cookie, string Master, string User, DateTime Time, string[] Parts, string PartNames, Dictionary<string, string> Files, byte[] Base)
{
    /// <summary>The element Project as it was when both files were still the same.</summary>
    public XElement Before()
    {
        using var from = new BrotliStream(new MemoryStream(Base), CompressionMode.Decompress);
        return XElement.Load(from);
    }
}

/// <summary>A project keeps this as long as more may be taken over from a draft.</summary>
/// <param name="Times">When something was taken over from it, the last time first. Those that tell nothing any more are left out.</param>
/// <param name="Names">What new things of the draft are called in the project.</param>
internal sealed record TakenNote(IReadOnlyList<TakenTime> Times, Dictionary<string, string> Names);

/// <summary>Something was taken over from a draft. All identifiers are those of the draft.</summary>
/// <param name="Steps">How many steps the draft had then.</param>
/// <param name="Left">What was not taken. It is offered again.</param>
/// <param name="Without">What was taken without something that it refers to, for that was left out: the one, a space, and the other.</param>
internal sealed record TakenTime(long Steps, IReadOnlyList<string> Left, IReadOnlyList<string> Without);

/// <summary>
/// Makes a second file of a project, for somebody who works on a part of it. The second file has everything, so that
/// it can be opened and loaded into devices like any other, and also the state that both had in common. With this the
/// merge can tell later who has changed what.
/// </summary>
internal static class ProjectSplit
{
    private const string SplitName = "Split", MergedName = "Merged-", TakenName = "Taken-";

    private static XElement? Find(KnxProject file, string name) => AppData.Find(file, AppData.Notes, name);

    private static void Put(KnxProject file, string name, byte[] data)
    {
        Find(file, name)?.Remove();
        AppData.Add(file, AppData.Notes, name, Convert.ToBase64String(data));
    }

    private static T? Read<T>(KnxProject file, string name) where T : class
    {
        try { return Find(file, name) is { } e ? JsonSerializer.Deserialize<T>(Convert.FromBase64String(e.Value)) : null; }
        catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }

    public static bool IsSplit(KnxProject file) => Find(file, SplitName) != null;
    public static SplitNote? NoteOf(KnxProject file) => Read<SplitNote>(file, SplitName);

    /// <summary>What new things of a split were called when it was merged the last time.</summary>
    public static Dictionary<string, string> Merged(KnxProject master, Guid split) => Read<Dictionary<string, string>>(master, $"{MergedName}{split:N}") ?? [];
    public static void SetMerged(KnxProject master, Guid split, Dictionary<string, string> names) => Put(master, $"{MergedName}{split:N}", JsonSerializer.SerializeToUtf8Bytes(names));

    /// <summary>What was taken over from a draft until now. Null when that is nothing.</summary>
    public static TakenNote? TakenOf(KnxProject project, Guid draft) => Read<TakenNote>(project, $"{TakenName}{draft:N}");
    /// <param name="note">Null when nothing more comes from the draft.</param>
    public static void SetTaken(KnxProject project, Guid draft, TakenNote? note)
    {
        if (note == null) { if (Find(project, $"{TakenName}{draft:N}") is { } old) AppData.Remove(old); }
        else Put(project, $"{TakenName}{draft:N}", JsonSerializer.SerializeToUtf8Bytes(note));
    }

    /// <summary>Only a whole project can be split, by its lines, its rooms or its trades.</summary>
    public static bool CanSplit(ProjectWorkspace? m, IReadOnlyList<DomObject> parts) => m != null && AreAlike(parts) && !IsSplit(m.File);
    public static bool AreAlike(IReadOnlyList<DomObject> parts) => parts.Count > 0 && (parts.All(p => p is Area or Line or Segment) || parts.All(p => p is BuildingPart) || parts.All(p => p is Trade));

    /// <summary>The name of the project and a number that no file in its folder has yet.</summary>
    public static string NameFor(KnxProject master)
    {
        var folder = Path.GetDirectoryName(master.Path);
        for (var n = 1; ; n++) if (folder == null || !File.Exists(Path.Combine(folder, $"{master.Name} ({n}).knxproj"))) return $"{master.Name} ({n})";
    }

    public static string NamesOf(IReadOnlyList<DomObject> parts) => string.Join(", ", parts.Select(p => p.Workspace().File.Tracing.NameOf(p.Element())));

    internal static string HashOf(byte[] data) => Convert.ToHexString(SHA256.HashData(data), 0, 8);

    /// <summary>Writes the split project. The project itself is not touched, saved or not.</summary>
    public static void Make(ProjectWorkspace m, IReadOnlyList<DomObject> parts, string name, string path)
    {
        if (!CanSplit(m, parts)) throw new ValueException("Choose lines, rooms or trades of a project that is not split itself.");
        if (string.IsNullOrWhiteSpace(name)) throw new ValueException("The split project needs a name.");
        var memory = new MemoryStream();
        m.File.Archive.Save(memory, CompressionLevel.Fastest);
        memory.Position = 0;
        using var file = KnxProject.Open(memory, m.File.Password);
        var before = new MemoryStream();
        using (var to = new BrotliStream(before, CompressionLevel.Optimal, true)) file.Data.Save(to, SaveOptions.DisableFormatting);
        var files = file.Data.Descendants().Where(e => e.Name.LocalName == "BinaryData").Select(e => (string?)e.Attribute("Id")).OfType<string>().Distinct()
            .Select(id => (Id: id, Data: file.Archive.Read(file.BinaryFile(id)))).Where(f => f.Data != null).ToDictionary(f => f.Id, f => HashOf(f.Data!));
        var note = new SplitNote(Guid.NewGuid(), m.File.Name, Environment.UserName, DateTime.UtcNow, [.. parts.Select(p => (string)p.Element().Attribute("Id")!)], NamesOf(parts), files, before.ToArray());
        file.History.Quietly(() =>
        {
            file.Information.SetAttributeValue("Name", name.Trim());
            Put(file, SplitName, JsonSerializer.SerializeToUtf8Bytes(note));
        });
        file.Save(path);
        m.File.Tracing.Note("Split project", $"{name.Trim()}: {note.PartNames}");
    }
}
