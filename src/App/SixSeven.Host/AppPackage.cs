using System.Collections.Frozen;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A button of an app in its toolbar, or a button that opens a menu with entries.</summary>
/// <param name="Id">What the app is told when it is pressed; a button with a menu has none.</param>
public sealed record AppButton(string Id, string Text, string? Icon, IReadOnlyList<AppButton> Menu);

/// <summary>An app of ETS as it is handed out: an .etsapp file, or a folder with what such a file holds.</summary>
public sealed class AppPackage
{
    private readonly Dictionary<string, string> _files;
    private readonly XElement _manifest;
    // WPF caches templates and dependency properties by type. Reusing the package's
    // assemblies keeps those types identical when a new panel opens in the same profile.
    private readonly Dictionary<string, AppLoadContext> _contexts = new(StringComparer.Ordinal);

    internal AppLoadContext Context(string profile)
    {
        lock (_contexts)
        {
            if (!_contexts.TryGetValue(profile, out var context))
                _contexts[profile] = context = new AppLoadContext(this, profile);
            return context;
        }
    }

    private AppPackage(string folder, string source)
    {
        Folder = folder;
        Source = source;
        WindowsPaths.Apps[folder] = true;
        // The names in a manifest are those of Windows: \ between folders, and small and capital letters mixed.
        _files = new(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) _files.TryAdd(Path.GetRelativePath(folder, f).Replace('\\', '/'), f);
        var manifest = File("AddInManifest.xml") ?? throw new InvalidDataException($"{source} is not a valid ETS app: AddInManifest.xml is missing.");
        _manifest = XDocument.Load(manifest).Root!;
        AppId = (string?)_manifest.Attribute("AppId") ?? throw new InvalidDataException($"AppId is missing in the manifest of {source}.");
        Programs = DevicePrograms(_manifest).ToFrozenSet(StringComparer.Ordinal);
    }

    /// <param name="cache">Where the files of packages are unpacked to: a place of the user, where nobody else can put a library.</param>
    public static AppPackage Open(string path, string? cache = null) => Load(path, cache, false);

    // A native shell targets this runtime. Its assemblies must never be retargeted.
    internal static AppPackage Load(string path, string? cache, bool shell)
    {
        if (Directory.Exists(path)) return new(Path.GetFullPath(path), path);
        string hash;
        using (var s = System.IO.File.OpenRead(path)) hash = Convert.ToHexStringLower(SHA256.HashData([.. SHA256.HashData(s), .. Encoding.UTF8.GetBytes("ZIP names 2\n" + (shell ? "native-shell-v1" : Retarget.Rules))]))[..20];
        var folder = Path.Combine(cache ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "SixSeven", "packages"), $"{Path.GetFileNameWithoutExtension(path)}-{hash}");
        if (!Directory.Exists(folder)) Unpack(path, folder, shell);
        return new(folder, path);
    }

    // Some packages use the original ZIP character set for unflagged names.
    // Decode the directory before writing files. Substituting replacement
    // characters can merge names or yield a path the file system rejects.
    private static ZipArchive OpenArchive(string path)
    {
        var archive = ZipFile.Open(path, ZipArchiveMode.Read, new UTF8Encoding(false, true));
        try
        {
            _ = archive.Entries;
            return archive;
        }
        catch (DecoderFallbackException)
        {
            archive.Dispose();
            return ZipFile.Open(path, ZipArchiveMode.Read, CodePagesEncodingProvider.Instance.GetEncoding(437));
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    private static void Unpack(string path, string folder, bool shell)
    {
        var temporary = $"{folder}.{Environment.ProcessId}";
        if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
        Directory.CreateDirectory(temporary);
        var root = Path.GetFullPath(temporary) + Path.DirectorySeparatorChar;
        try
        {
            using (var zip = OpenArchive(path))
                foreach (var e in zip.Entries)
                {
                    var name = e.FullName.Replace('\\', '/');
                    if (name.EndsWith('/')) continue;
                    var to = Path.GetFullPath(Path.Combine(temporary, name));
                    if (!to.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException($"{path} contains an entry outside of its folder: {name}");
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    // Some Windows ZIPs have DOS attributes in the Unix mode field. Extracting
                    // with those bits can make a new library unreadable even by its owner.
                    using var input = e.Open();
                    using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    input.CopyTo(output);
                }
            if (!shell) Retarget.All(temporary);
            // From here on it is there for good, and nobody looks at it again. So all of it has to be right.
            SharedFile.MoveFolder(temporary, folder);
        }
        catch (Exception e)
        {
            // Half of it is of no use to anybody.
            Directory.Delete(temporary, true);
            // Somebody else was faster with the same file.
            if (e is not IOException || !Directory.Exists(folder)) throw;
        }
    }

    /// <summary>What was opened.</summary>
    public string Source { get; }
    public string Folder { get; }
    public string AppId { get; }

    /// <summary>A file of the app by the name that the manifest has for it.</summary>
    public string? File(string? name) => name == null ? null : _files.GetValueOrDefault(name.Replace('\\', '/').TrimStart('/'));

    public string Assembly => File((string?)_manifest.Attribute("AddInAssembly")) ?? throw new FileNotFoundException($"The assembly {_manifest.Attribute("AddInAssembly")?.Value} is missing in {Source}.");
    public string? Icon => File((string?)_manifest.Attribute("Icon"));

    private static IEnumerable<XElement> All(XElement? e, string name) => e?.Elements().Where(c => c.Name.LocalName == name) ?? [];
    private XElement? Part(string name) => All(_manifest, name).FirstOrDefault();
    private bool Flag(string name) => (string?)Part("Configuration")?.Attribute(name) is { } v && v.Equals("true", StringComparison.OrdinalIgnoreCase);

    public bool IsSingleInstance => Flag("IsSingleInstanceAddIn");
    public bool HasConfigurationDialog => Flag("HasConfigurationDialog");
    public bool WantsProjectOpened => Flag("SubscribeToProjectOpenedEvent");
    public bool WantsProjectClosing => Flag("SubscribeToProjectClosingEvent");

    /// <summary>The entry for the language of the user, for one like it, for English, or the first.</summary>
    private static XElement? Best(IEnumerable<XElement> all)
    {
        var wanted = CultureInfo.CurrentUICulture;
        string Of(XElement e) => (string?)e.Attribute("LanguageId") ?? "";
        var list = all.ToList();
        return list.Find(e => Of(e).Equals(wanted.Name, StringComparison.OrdinalIgnoreCase)) ?? list.Find(e => Of(e).StartsWith(wanted.TwoLetterISOLanguageName + "-", StringComparison.OrdinalIgnoreCase))
            ?? list.Find(e => Of(e).StartsWith("en", StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault();
    }

    private static string? NameOf(XElement? names, string entry) => (string?)Best(All(names, entry))?.Attribute("Name");

    public string Name => NameOf(Part("DisplayNames"), "DisplayName") ?? AppId;
    public string? HelpFile => Best(All(Part("HelpFiles"), "HelpFile")) is { } h ? File(((string?)h.Attribute("Path") is { Length: > 0 } p ? p.TrimEnd('\\', '/') + "/" : "") + (string?)h.Attribute("Name")) : null;

    public IReadOnlyList<AppButton> Buttons => [.. (Part("AddInToolbarButtons")?.Elements() ?? []).Select(b =>
        new AppButton((string?)b.Attribute("ButtonId") ?? "", NameOf(All(b, "ButtonNames").FirstOrDefault(), "ButtonName") ?? (string?)b.Attribute("ButtonId") ?? "", File((string?)b.Attribute("Icon")),
            [.. All(All(b, "MenuItems").FirstOrDefault(), "MenuItem").Select(m =>
                new AppButton((string?)m.Attribute("MenuItemId") ?? "", NameOf(All(m, "MenuItemNames").FirstOrDefault(), "MenuItemName") ?? (string?)m.Attribute("MenuItemId") ?? "", File((string?)m.Attribute("Icon")), []))]))];

    /// <summary>The application programs whose devices the app sets up itself; none for an ordinary app.</summary>
    public IReadOnlySet<string> Programs { get; }
    internal static IEnumerable<string> DevicePrograms(XElement manifest) =>
        All(All(manifest, "DeviceConfiguration").FirstOrDefault(), "ApplicationProgram")
            .Select(p => (string?)p.Attribute("Id")).OfType<string>().Where(id => id.Length > 0);

    public bool SupportsProgram(string id) => Programs.Contains(id) || Programs.Any(request => MatchesProgram(request, id));

    // The DCA manifest identifies an application by manufacturer, number and version.
    // A rebuild can change the fingerprint. Preserve an explicit OEM restriction.
    private static readonly Regex ProgramId = new(
        @"\A(?<key>M-[0-9A-F]{4}_A-[0-9A-F]{4}-[0-9A-F]{2})-[0-9A-F]{4}(?<oem>-O[0-9A-F]{4})?\z");

    internal static string ProgramKey(string id) => ProgramId.Match(id) is { Success: true } match ? match.Groups["key"].Value : id;

    internal static bool MatchesProgram(string request, string actual)
    {
        if (request == actual) return true;
        var wanted = ProgramId.Match(request);
        var found = ProgramId.Match(actual);
        return wanted.Success && found.Success && wanted.Groups["key"].Value == found.Groups["key"].Value
            && (!wanted.Groups["oem"].Success || wanted.Groups["oem"].Value == found.Groups["oem"].Value);
    }

    public bool IsForDevices => Part("DeviceConfiguration") != null;

    public override string ToString() => $"{Name} ({AppId})";
}
