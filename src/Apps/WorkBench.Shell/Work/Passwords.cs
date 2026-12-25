using System.IO;
using System.Text.Json;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A project whose password is remembered. The password itself is not in here.</summary>
/// <param name="Key">The name under which the system keeps the password.</param>
/// <param name="Project">The identifier of the project, by which copies of the file are known too.</param>
internal sealed record RememberedPassword(string Key, string Name, string Path, string Project, DateTime Since);

/// <summary>
/// The passwords of projects that the user wants to enter only once. The system keeps them, for this user on this
/// computer; a file of ours only says for which projects there is one.
/// </summary>
internal sealed class Passwords
{
    private readonly string _file;
    public Passwords(string file, IPasswordVault? vault = null)
    {
        (_file, Vault) = (file, vault ?? Default);
    }

    /// <summary>Tests put another one here.</summary>
    internal static IPasswordVault Default { get; set; } = PasswordVault.System;
    public IPasswordVault Vault { get; }
    /// <summary>They are read each time: other tabs and windows have the same ones.</summary>
    public IReadOnlyList<RememberedPassword> All
    {
        get
        {
            try { return JsonSerializer.Deserialize<List<RememberedPassword>>(File.ReadAllBytes(_file)) ?? []; }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
        }
    }
    public bool Has(string? path) => path != null && All.Any(a => IsAt(a, path));

    private static bool IsAt(RememberedPassword a, string path) => string.Equals(a.Path, Path.GetFullPath(path), OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string ProjectOf(string path)
    {
        try { return KnxArchive.ProtectedProject(path) ?? ""; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Why the system did not give a password the last time, although it is remembered.</summary>
    public string? Refusal { get; private set; }

    /// <summary>The passwords that may open a file: that of the file itself, and those of copies of the same project.</summary>
    public IEnumerable<string> For(string path)
    {
        Refusal = null;
        var all = All;
        if (all.Count == 0) yield break;
        var project = ProjectOf(path);
        foreach (var a in all.Where(a => IsAt(a, path) || project.Length > 0 && a.Project == project).OrderByDescending(a => IsAt(a, path)).ThenByDescending(a => a.Since).ToList())
        {
            string? password;
            try { password = Vault.Read(a.Key); }
            // It is still remembered. The user would be asked to open the place once more for each of the others.
            catch (IOException e) { Refusal = e.Message; Log.Write("Passwords", "WARN", e.Message); yield break; }
            if (password != null) yield return password;
            // The user has deleted it in the system.
            else Write(All.Where(x => x.Key != a.Key));
        }
    }

    /// <summary>Keeps the password of a file. It takes the place of the one before.</summary>
    public void Remember(string path, string password)
    {
        path = Path.GetFullPath(path);
        var old = All.FirstOrDefault(a => IsAt(a, path));
        var entry = new RememberedPassword(old?.Key ?? $"{Guid.NewGuid():N}", Path.GetFileNameWithoutExtension(path), path, ProjectOf(path), DateTime.Now);
        Vault.Write(entry.Key, $"Password of the KNX project {entry.Name}", password);
        Write(All.Where(a => a.Key != entry.Key).Append(entry));
    }

    /// <exception cref="IOException">The system still has it, and so it stays in the list.</exception>
    public void Forget(RememberedPassword entry)
    {
        Vault.Delete(entry.Key);
        Write(All.Where(a => a.Key != entry.Key));
    }

    /// <summary>A file was saved. When its password is remembered, or is to be, it is the present one that counts.</summary>
    public void Saved(string path, string? password, bool isWanted)
    {
        var known = All.FirstOrDefault(a => IsAt(a, path));
        if (password == null) { if (known != null) Forget(known); }
        else if (known == null ? isWanted : Vault.Read(known.Key) != password) Remember(path, password);
    }

    private void Write(IEnumerable<RememberedPassword> all)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllBytes(_file, JsonSerializer.SerializeToUtf8Bytes(all.ToList()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Passwords", "WARN", e.Message); }
    }
}
