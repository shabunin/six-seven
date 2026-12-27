using System.Text.Json;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A device with its settings that is kept for other projects.</summary>
/// <param name="Entry">It as the catalog shows it: with its own name, and the file that it is in.</param>
internal sealed record DeviceTemplate(CatalogEntry Entry, string Note, DateTime Saved)
{
    /// <summary>By this a template is told from a product.</summary>
    public const string Mark = "Template:";
    public string File => Entry.File;
    public string Name => Entry.Name;
    public static bool Is(CatalogEntry e) => e.Id.StartsWith(Mark, StringComparison.Ordinal);
}

/// <summary>
/// The devices that the user keeps for other projects. Each is a small project of its own with this one device and
/// its product, so that it can be given to someone else, or opened like any other project.
/// </summary>
internal sealed class TemplateLibrary
{
    private sealed record Known(long Size, DateTime Time, DeviceTemplate Template);
    private const string Kind = ".knxproj";
    // What a device is called and what is said about it. Where it is and what is loaded into it is not kept.
    private static readonly string[] Words = ["Name", "Description", "Comment", "InstallationHints"];

    private readonly string _folder;
    private readonly Lock _lock = new();
    private Dictionary<string, Known> _known;

    public TemplateLibrary(string folder)
    {
        _folder = folder;
        try { _known = JsonSerializer.Deserialize<Dictionary<string, Known>>(File.ReadAllBytes(NotesFile)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { _known = []; }
    }

    public string Folder => _folder;
    private string NotesFile => Path.Combine(_folder, "templates.json");

    /// <summary>Raised when there are others now.</summary>
    public event Action? Changed;

    /// <summary>All templates by their names. Files that someone has put into the folder count too.</summary>
    public IReadOnlyList<DeviceTemplate> All
    {
        get
        {
            lock (_lock)
            {
                var files = Directory.Exists(_folder) ? new DirectoryInfo(_folder).GetFiles("*" + Kind) : [];
                var now = new Dictionary<string, Known>();
                foreach (var f in files)
                    try { now[f.Name] = _known.TryGetValue(f.Name, out var k) && k.Size == f.Length && k.Time == f.LastWriteTimeUtc && k.Template.File == f.FullName ? k : new(f.Length, f.LastWriteTimeUtc, Read(f.FullName)); }
                    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or PasswordException or ValueException) { Log.Write("Templates", "WARN", $"{f.Name}: {e.Message}"); }
                if (now.Count != _known.Count || now.Any(n => !_known.TryGetValue(n.Key, out var k) || k != n.Value))
                {
                    _known = now;
                    try { File.WriteAllBytes(NotesFile, JsonSerializer.SerializeToUtf8Bytes(_known)); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Templates", "WARN", e.Message); }
                }
                return [.. now.Values.Select(k => k.Template).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
            }
        }
    }

    private static DeviceTemplate Read(string file)
    {
        using var source = DeviceSource.Open(file);
        var (p, d) = (source.Model.File, source.Device);
        var item = DeviceSettings.Import(p, p, d.Element());
        var entry = new ProductDatabase(p.Archive).Entries().FirstOrDefault(e => e.Id == item)
            ?? new("", "", (p.FindMaster(((string)d.Element().Attribute("ProductRefId")!).Split('_')[0])?.Attribute("Name")?.Value) ?? "", "", "", "", d.Product?.OrderNumber ?? "", d.Product?.Text ?? "", "", "", []);
        var note = (string?)p.Information.Attribute("Comment") ?? "";
        return new(entry with { Id = DeviceTemplate.Mark + file, Name = p.Name, Description = note, File = file, Sections = [] }, note, File.GetLastWriteTime(file));
    }

    public static string NameFor(Device d) => d.Name is { Length: > 0 } own ? own : d.Product?.Text is { Length: > 0 } product ? product : "Device";

    /// <summary>Keeps a device with its settings.</summary>
    public void Add(Device device, string name, string note)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ValueException("A name is required.");
        var m = DeviceSource.Empty(device.Workspace(), name);
        try
        {
            var (from, xml) = (device.Workspace().File, device.Element());
            m.Edit("Template", () =>
            {
                m.File.Information.SetAttributeValue("Comment", note);
                DeviceSettings.Import(m.File, from, xml);
                // It has no place in a building or on a line.
                var installation = m.Project.DefaultInstallation.Element();
                var e = new XElement(m.Ns + "DeviceInstance", new XAttribute("Id", m.File.NewId(installation, "DI")), xml.Attribute("ProductRefId"), xml.Attribute("Hardware2ProgramRefId"),
                    m.File.NewDevice(), m.File.NumberOfNew());
                m.Container(installation, "Topology/UnassignedDevices").Add(e);
                Fill(m, e, from, xml);
            });
            Directory.CreateDirectory(_folder);
            m.File.Save(FreeName(name));
        }
        finally { m.File.Dispose(); }
        Changed?.Invoke();
    }

    private static void Fill(ProjectWorkspace m, XElement to, KnxProject from, XElement source)
    {
        DeviceSettings.Copy(m, to, from, source);
        foreach (var name in Words) if ((string?)source.Attribute(name) is { Length: > 0 } text) to.SetAttributeValue(name, text);
    }

    private string FreeName(string name)
    {
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' ? '_' : c)).Trim(' ', '.');
        if (safe.Length == 0) safe = "Device";
        if (safe.Length > 80) safe = safe[..80];
        for (var n = 1; ; n++)
            if (Path.Combine(_folder, (n == 1 ? safe : $"{safe} ({n})") + Kind) is var path && !File.Exists(path)) return path;
    }

    /// <summary>Gives a template another name and another note.</summary>
    public void Rename(DeviceTemplate t, string name, string note)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ValueException("A name is required.");
        using (var p = KnxProject.Open(t.File))
        {
            p.History.Quietly(() => { p.Information.SetAttributeValue("Name", name); p.Information.SetAttributeValue("Comment", note); });
            p.Save();
        }
        Changed?.Invoke();
    }

    public void Delete(DeviceTemplate t)
    {
        File.Delete(t.File);
        Changed?.Invoke();
    }

    /// <summary>Adds devices like a template to what is selected.</summary>
    public static IReadOnlyList<Device> AddDevices(ProjectWorkspace m, string file, object? target, int count, int from = 0) => m.Edit("Add device from template", () =>
    {
        using var source = DeviceSource.Open(file);
        var (own, xml) = (source.Model.File, source.Device.Element());
        DeviceSettings.Import(m.File, own, xml);
        var product = m.Find((string)xml.Attribute("ProductRefId")!) as Product ?? throw new ValueException("The product of the template is missing in its file.");
        var program = m.Find((string?)xml.Attribute("Hardware2ProgramRefId")) as Hardware2Program ?? throw new ValueException("The application program of the template is missing in its file.");
        var made = Workbench.AddDevices(m, target, (all, segment) => all.Add(segment, product, program, (ushort)count, from > 0 ? AddressAllocations.StartWith : AddressAllocations.FirstFree, (ushort)from));
        foreach (var d in made) Fill(m, d.Element(), own, xml);
        return made;
    });
}
