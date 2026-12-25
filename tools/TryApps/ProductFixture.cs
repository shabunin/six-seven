using System.IO.Compression;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.MasterData;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Host;

namespace SixSeven.TryApps;

/// <summary>A catalog item whose device runs one exact program requested by a DCA.</summary>
internal sealed record ProductFixture(string File, string Item, string Program, string Medium)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Parameters { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LinkGroups { get; init; }

    public Model Create(AppPackage package, string? app = null)
    {
        if (!package.SupportsProgram(Program)) throw new InvalidDataException("This DCA does not list the selected program.");
        return CreateModel(app);
    }

    internal Model CreateModel(string? app = null)
    {
        using var db = ProductDatabase.Open(File);
        var item = db.Entries().First(e => e.Id == Item);
        var project = KnxProject.Create("DCA test", db.Archive.Read("knx_master.xml") ?? throw new InvalidDataException("Missing knx_master.xml."));
        try
        {
            var model = new Model(project);
            var line = Workbench.LineFor(null, ProjectWorkspace.Of(model));
            if (Medium.Length > 0 && line.MediumType?.Id != Medium)
                line.ChangeMediumType(model.Find(Medium) as MediumType ?? throw new InvalidDataException($"Unknown medium {Medium}."));
            var device = Workbench.AddDevices(ProjectWorkspace.Of(model), item, line, 1).Single();
            if (device.Hardware2Program?.ApplicationProgram?.Id != Program)
                throw new InvalidDataException("The imported device has a different program.");
            if (Parameters is { Count: > 0 })
            {
                var config = project.Configuration(device.Xml) ?? throw new InvalidDataException("The device has no parameter configuration.");
                config.Set(Parameters);
            }
            // Expose the first communication object in the offline UGW editor.
            if (app == "UGWConfigurator.etsapp")
                device.ParameterInstanceRefs.Of<ParameterInstanceRef>()
                    .First(p => p.ParameterRef.Parameter.Name == "PARAM_GO_1_DPT").Value = 1;
            // Some commissioning grids hide all rows until the project contains an enabled ECG.
            if (app == "DALIBOX_Tool.etsapp")
                device.ParameterInstanceRefs.Of<ParameterInstanceRef>().First(p => p.InternalName == "ecg[0].bEnable").Value = 1;
            if (app == "Zennio_DALI_Tool.etsapp")
                device.ModuleInstances.Of<ModuleInstance>().SelectMany(m => m.ParameterInstanceRefs.Of<ParameterInstanceRef>())
                    .First(p => p.InternalName == "DCA_ECG0_bEnable").Value = 1;
            // Start the BAOS importer with one complete parameter instead of validating an empty row.
            if (app?.StartsWith("Baos_Csv_Importer", StringComparison.Ordinal) == true)
            {
                var fields = device.ParameterInstanceRefs.Of<ParameterInstanceRef>();
                fields.First(p => p.InternalName.EndsWith("PAR_PARAMETER_BYTE_1", StringComparison.Ordinal)).Value = 1;
                fields.First(p => p.InternalName.EndsWith("PAR_PARAM_BYTE_DESC_1", StringComparison.Ordinal) ||
                    p.InternalName.EndsWith("PAR_PARAMETER_DESC_1", StringComparison.Ordinal)).Value = "Sample";
            }
            if (LinkGroups) LinkActiveObjects(device, model.Project.DefaultInstallation);
            return model;
        }
        catch { project.Dispose(); throw; }
    }

    // Work on a snapshot. Creating the first connector can change the live collections.
    internal static void LinkActiveObjects(Device device, Installation installation)
    {
        var objects = device.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>()
            .Where(o => o.CommunicationFlag && o.Connectors.Count == 0)
            .OrderBy(o => o.Number).ThenBy(o => o.Id, StringComparer.Ordinal).ToList();
        var used = installation.AllGroupAddresses.Of<GroupAddress>().Select(g => g.Address).ToHashSet();
        int next = 1; // Zero is reserved for broadcast.
        GroupAddress Allocate(string name)
        {
            while (next <= ushort.MaxValue && used.Contains((ushort)next)) next++;
            if (next > ushort.MaxValue) throw new InvalidDataException("No group address left for the test device.");
            return Workbench.GroupAddressOf(installation, next++, name);
        }
        foreach (var obj in objects)
        {
            var name = $"{obj.Number} {Workbench.NameFor(obj)}".Trim();
            // KNX uses the first address to send. A command/status object can also
            // listen for a separate feedback telegram on the second address.
            if (obj.TransmitFlag && (obj.WriteFlag || obj.UpdateFlag))
                Workbench.Link([obj], [Allocate(name + " (send)"), Allocate(name + " (receive)")]);
            else Workbench.Link([obj], [Allocate(name)]);
        }
    }
}

/// <summary>Read manifests and catalog data without loading any add-ins.</summary>
internal sealed class ProductPlan
{
    internal sealed record Match(string App, string[] Programs, List<ProductFixture> Fixtures);
    public List<Match> Devices { get; } = [];
    public List<string> OtherApps { get; } = [];
    public List<string> Errors { get; } = [];
    public int FilesScanned { get; private set; }

    public string MissingProducts()
    {
        var missing = Devices.Where(d => d.Fixtures.Count == 0).ToList();
        var programs = missing.SelectMany(d => d.Programs.Select(id => (Id: id, App: Path.GetFileName(d.App))))
            .GroupBy(p => p.Id).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        var text = new System.Text.StringBuilder("# Missing products").AppendLine().AppendLine();
        text.AppendLine($"{missing.Count} DCAs have no matching product. Their manifests list {programs.Count} distinct application programs. One matching program is enough to start testing a DCA.").AppendLine();
        foreach (var d in missing.Where(d => d.Programs.Length == 0))
            text.AppendLine($"- No program IDs in the manifest of {Path.GetFileName(d.App)}");
        foreach (var group in programs)
            text.AppendLine($"- `{group.Key}` — {string.Join(", ", group.Select(p => p.App))}");
        return text.ToString();
    }

    private static XElement Manifest(string path)
    {
        if (Directory.Exists(path)) return XElement.Load(Path.Combine(path, "AddInManifest.xml"));
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.Equals("AddInManifest.xml", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Missing AddInManifest.xml.");
        using var stream = entry.Open();
        return XElement.Load(stream);
    }

    private void Read(string path, Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or XmlException or NotSupportedException)
        {
            Errors.Add($"{path} — {e.Message}");
        }
    }

    public static ProductPlan Scan(IEnumerable<string> apps, IEnumerable<string> sources, Dictionary<string, string>? settings = null, bool linkGroups = false)
    {
        var plan = new ProductPlan();
        foreach (var app in apps)
            plan.Read(app, () =>
            {
                var manifest = Manifest(app);
                if (!manifest.Elements().Any(e => e.Name.LocalName == "DeviceConfiguration")) { plan.OtherApps.Add(app); return; }
                var ids = AppPackage.DevicePrograms(manifest).Distinct().Order(StringComparer.Ordinal);
                plan.Devices.Add(new(app, [.. ids], []));
            });

        var wanted = plan.Devices.SelectMany(d => d.Programs).Select(AppPackage.ProgramKey).ToHashSet(StringComparer.Ordinal);
        var found = new Dictionary<string, ProductFixture>(StringComparer.Ordinal);
        var files = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var source in sources)
            plan.Read(source, () =>
            {
                IEnumerable<string> paths = Directory.Exists(source) ? Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories) : [source];
                foreach (var path in paths)
                    if (path.EndsWith(".knxprod", StringComparison.OrdinalIgnoreCase)) files.Add(Path.GetFullPath(path));
            });
        foreach (var file in files)
        {
            plan.FilesScanned++;
            plan.Read(file, () =>
            {
                // Most catalogs are unrelated. Only read their ZIP directory.
                using var zip = ZipFile.OpenRead(file);
                var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/').TrimStart('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var makers = names.Where(n => n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    .Select(n => Path.GetFileNameWithoutExtension(n)).Where(id => wanted.Contains(AppPackage.ProgramKey(id))).Select(id => id.Split('_')[0]).Distinct().ToList();
                if (makers.Count == 0) return;
                using var db = KnxArchive.Open(file);
                if (!db.Has("knx_master.xml")) throw new InvalidDataException("Missing knx_master.xml.");
                foreach (var maker in makers)
                {
                    var hardware = db.Document($"{maker}/Hardware.xml") ?? throw new InvalidDataException("Missing Hardware.xml.");
                    var catalog = db.Document($"{maker}/Catalog.xml") ?? throw new InvalidDataException("Missing Catalog.xml.");
                    var links = hardware.Descendants().Where(e => e.Name.LocalName == "Hardware2Program" && e.Attribute("Id") != null)
                        .ToLookup(e => (string)e.Attribute("Id")!);
                    var products = hardware.Descendants().Where(e => e.Name.LocalName == "Product").Select(e => (string?)e.Attribute("Id")).OfType<string>().ToHashSet();
                    foreach (var item in catalog.Descendants().Where(e => e.Name.LocalName == "CatalogItem").OrderBy(e => (string?)e.Attribute("Id"), StringComparer.Ordinal))
                    {
                        if ((string?)item.Attribute("Id") is not { } id || !products.Contains((string?)item.Attribute("ProductRefId") ?? "")) continue;
                        var link = links[(string?)item.Attribute("Hardware2ProgramRefId") ?? ""].FirstOrDefault();
                        var program = (string?)link?.Elements().FirstOrDefault(e => e.Name.LocalName == "ApplicationProgramRef")?.Attribute("RefId");
                        if (program == null || !wanted.Contains(AppPackage.ProgramKey(program)) || found.ContainsKey(program) || !db.Has($"{maker}/{program}.xml")) continue;
                        var medium = ((string?)link!.Attribute("MediumTypes") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                        found.Add(program, new(file, id, program, medium) { Parameters = settings is { Count: > 0 } ? settings : null, LinkGroups = linkGroups });
                    }
                }
            });
        }
        var byVersion = found.Values.ToLookup(f => AppPackage.ProgramKey(f.Program));
        foreach (var device in plan.Devices)
            foreach (var program in device.Programs)
            {
                var fixture = found.GetValueOrDefault(program)
                    ?? byVersion[AppPackage.ProgramKey(program)].FirstOrDefault(f => AppPackage.MatchesProgram(program, f.Program));
                if (fixture != null && !device.Fixtures.Contains(fixture)) device.Fixtures.Add(fixture);
            }
        return plan;
    }
}
