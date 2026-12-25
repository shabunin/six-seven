using System.IO.Compression;
using Knx.Ets.Sdk.Project;
using SixSeven.Sdk.Tests;
using SixSeven.TryApps;

namespace SixSeven.Host.Tests;

public sealed class DcaFixtureTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dca-").FullName;
    private const string ProgramId = "M-00FA_A-0001-10-ABCD";
    private const string OtherVersion = "M-00FA_A-0001-11-ABCD";

    public void Dispose() => Directory.Delete(_folder, true);

    private string Catalog(string name, bool brokenLink = false, bool feedback = false, bool readOnly = false)
    {
        var path = Path.Combine(_folder, name + ".knxprod");
        using var sample = new ZipArchive(Sample.Zip());
        using var product = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var e in sample.Entries.Where(e => !e.FullName.StartsWith("P-", StringComparison.Ordinal)))
        {
            using var input = e.Open();
            using var output = product.CreateEntry(e.FullName).Open();
            if (brokenLink && e.Name == "Hardware.xml")
            {
                using var reader = new StreamReader(input);
                using var writer = new StreamWriter(output);
                writer.Write(reader.ReadToEnd().Replace(ProgramId, OtherVersion, StringComparison.Ordinal));
            }
            else if ((feedback || readOnly) && e.Name == ProgramId + ".xml")
            {
                using var reader = new StreamReader(input);
                using var writer = new StreamWriter(output);
                var xml = reader.ReadToEnd();
                if (feedback) xml = xml.Replace("TransmitFlag=\"Disabled\"", "TransmitFlag=\"Enabled\"", StringComparison.Ordinal);
                if (readOnly) xml = xml.Replace("<ParameterRef ", "<ParameterRef Access=\"Read\" ", StringComparison.Ordinal);
                writer.Write(xml);
            }
            else input.CopyTo(output);
        }
        return path;
    }

    [Fact]
    public void Exact_catalog_match_creates_a_fresh_device_with_real_program_data()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var wrong = TestApps.Pack(_folder, "Wrong", TestApps.Manifest(program: OtherVersion));
        var other = TestApps.Pack(_folder, "Other", TestApps.Manifest());
        Catalog("a", brokenLink: true);
        var path = Catalog("b");
        Catalog("c");
        var before = File.ReadAllBytes(path);
        var plan = ProductPlan.Scan([app, wrong, other], [_folder, path]);
        Assert.Empty(plan.Errors);
        Assert.Equal(3, plan.FilesScanned);
        Assert.Equal(other, Assert.Single(plan.OtherApps));
        Assert.Empty(Assert.Single(plan.Devices, d => d.App == wrong).Fixtures);
        Assert.Contains(OtherVersion, plan.MissingProducts());
        Assert.DoesNotContain(ProgramId, plan.MissingProducts());
        var fixture = Assert.Single(Assert.Single(plan.Devices, d => d.App == app).Fixtures);
        Assert.Equal(path, fixture.File);
        Assert.Equal("MT-0", fixture.Medium);
        var package = AppPackage.Open(app, Path.Combine(_folder, "cache"));
        Assert.Same(package.Context(_folder), package.Context(_folder));
        Assert.NotSame(package.Context(_folder), package.Context(Path.Combine(_folder, "other")));
        Assert.Throws<InvalidDataException>(() => (fixture with { Program = OtherVersion }).Create(package));
        var model = fixture.Create(package);
        using (model.File)
        {
            var device = Assert.Single(model.Project.DefaultInstallation.AllDevices.Of<Device>());
            Assert.Equal(ProgramId, device.Hardware2Program.ApplicationProgram.Id);
            Assert.Equal("SW2", device.Product.OrderNumber);
            Assert.Equal(1, device.ActiveComObjectInstanceRefs.Count);
        }
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void Settings_apply_in_order_only_to_the_synthetic_device()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var path = Catalog("adjustable");
        var package = AppPackage.Open(app, Path.Combine(_folder, "cache"));
        var plan = ProductPlan.Scan([app], [path], new() { ["P-1_R-1"] = "2", ["P-2_R-2"] = "17" });
        var fixture = Assert.Single(Assert.Single(plan.Devices).Fixtures);
        var model = fixture.Create(package);
        using var file = model.File;
        var device = Assert.Single(model.Project.DefaultInstallation.AllDevices.Of<Device>());
        Assert.Equal(17L, device.ParameterInstanceRefs.FindByName("delay").Value);
        Assert.Equal(2, device.ActiveComObjectInstanceRefs.Count);
        var invalid = fixture with { Parameters = new() { ["P-2_R-2"] = "17" } };
        Assert.Throws<SixSeven.Core.ValueException>(() => invalid.Create(package));
        var fresh = (fixture with { Parameters = null }).Create(package);
        using var defaults = fresh.File;
        Assert.Equal(1, Assert.Single(fresh.Project.DefaultInstallation.AllDevices.Of<Device>()).ActiveComObjectInstanceRefs.Count);
    }

    [Fact]
    public void Automatic_links_follow_the_selected_mode_and_leave_other_projects_alone()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var path = Catalog("links");
        var package = AppPackage.Open(app, Path.Combine(_folder, "cache"));
        var plan = ProductPlan.Scan([app], [path], new() { ["P-1_R-1"] = "2" }, linkGroups: true);
        var fixture = Assert.Single(Assert.Single(plan.Devices).Fixtures);
        Assert.True(fixture.LinkGroups);
        var model = fixture.Create(package);
        using var file = model.File;
        var installation = model.Project.DefaultInstallation;
        var device = Assert.Single(installation.AllDevices.Of<Device>());
        var objects = device.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().ToList();
        Assert.Equal(2, objects.Count);
        Assert.Equal(2, installation.AllGroupAddresses.Count);
        for (int i = 0; i < objects.Count; i++)
        {
            var link = Assert.Single(objects[i].Connectors.Of<Connector>());
            Assert.True(link.Send);
            Assert.Same(link.GroupAddress, installation.AllGroupAddresses[(ushort)(i + 1)]);
            Assert.Same(objects[i], Assert.Single(link.GroupAddress.Connectors.Of<Connector>()).Parent);
            Assert.NotNull(link.GroupAddress.DatapointTypeObject);
        }
        var single = (fixture with { Parameters = null }).Create(package);
        using var second = single.File;
        Assert.Equal(1, single.Project.DefaultInstallation.AllGroupAddresses.Count);
        var plain = (fixture with { LinkGroups = false }).Create(package);
        using var third = plain.File;
        Assert.Equal(0, plain.Project.DefaultInstallation.AllGroupAddresses.Count);
    }

    [Fact]
    public void A_bidirectional_object_gets_a_second_address_for_feedback()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var plan = ProductPlan.Scan([app], [Catalog("status", feedback: true)], linkGroups: true);
        var model = Assert.Single(Assert.Single(plan.Devices).Fixtures).Create(AppPackage.Open(app, Path.Combine(_folder, "cache")));
        using var file = model.File;
        var device = Assert.Single(model.Project.DefaultInstallation.AllDevices.Of<Device>());
        var obj = Assert.Single(device.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>());
        var links = obj.Connectors.Of<Connector>().ToList();
        Assert.Equal(2, links.Count);
        Assert.True(links[0].Send);
        Assert.False(links[1].Send);
        Assert.Equal("0/0/1", links[0].GroupAddress.AddressString);
        Assert.Equal("0/0/2", links[1].GroupAddress.AddressString);
    }

    [Fact]
    public void Changing_a_communication_object_label_is_a_device_change()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var plan = ProductPlan.Scan([app], [Catalog("labels")], linkGroups: true);
        var model = Assert.Single(Assert.Single(plan.Devices).Fixtures).Create(AppPackage.Open(app, Path.Combine(_folder, "cache")));
        using var file = model.File;
        var device = Assert.Single(model.Project.DefaultInstallation.AllDevices.Of<Device>());
        var obj = Assert.Single(device.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>());
        var before = ProjectSnapshot.DeviceSettings(model);
        obj.Text = "Hall";
        var after = ProjectSnapshot.DeviceSettings(model);
        var key = Assert.Single(ProjectSnapshot.Changes(before, after));
        Assert.StartsWith("communication object text ", key);
        Assert.Equal("Hall", after[key]);
        obj.Text = "Room";
        Assert.Equal("Room", ProjectSnapshot.DeviceSettings(model)[key]);
    }

    [Fact]
    public void A_changed_device_reopens_with_its_values_binary_data_and_group_links()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var path = Catalog("save", feedback: true);
        var original = File.ReadAllBytes(path);
        var plan = ProductPlan.Scan([app], [path], linkGroups: true);
        var fixture = Assert.Single(Assert.Single(plan.Devices).Fixtures);
        var check = ConfigurationCheck.Check("Demo", fixture, _folder);
        Assert.Null(check.Error);
        Assert.NotNull(check.Parameter);
        Assert.NotEqual(check.Parameter.Before, check.Parameter.After);
        Assert.True(check.Addresses > 0);
        Assert.Empty(Directory.GetFiles(_folder, "*.knxproj"));
        Assert.Equal(original, File.ReadAllBytes(path));
        var invalid = fixture with { Parameters = new() { ["missing"] = "1" } };
        Assert.NotNull(ConfigurationCheck.Check("Demo", invalid, _folder).Error);
        Assert.Null(ConfigurationCheck.Check("Demo", fixture, _folder, keepFiles: true).Error);
        Assert.Single(Directory.GetFiles(_folder, "check-*.knxproj"));
    }

    [Fact]
    public void The_archive_check_detects_changes_outside_the_edited_device_fields()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var plan = ProductPlan.Scan([app], [Catalog("archive", feedback: true)], linkGroups: true);
        var model = Assert.Single(Assert.Single(plan.Devices).Fixtures).CreateModel();
        using var file = model.File;
        var device = model.Project.DefaultInstallation.AllDevices.Of<Device>().Single();
        var extra = file.Id + "/opaque.bin";
        file.SetFile(extra, [5, 6, 7]);
        var xml = new System.Xml.Linq.XElement(file.Ns + "ExtraDeviceSettings", "untouched");
        device.Xml.Add(xml);
        device.BinaryDatas.Add("custom").Data = [1, 2];
        var before = ProjectSnapshot.Take(model);
        var path = Path.Combine(_folder, "archive.knxproj");
        file.Save(path);
        using var loaded = SixSeven.Core.KnxProject.Open(path);
        var fresh = new Knx.Ets.Sdk.Model(loaded);
        var current = ProjectSnapshot.Take(fresh);
        Assert.Empty(before.Differences(current));
        Assert.Equal(before.Fingerprint(), current.Fingerprint());
        var again = fresh.Project.DefaultInstallation.AllDevices.Of<Device>().Single();
        again.Xml.Element(loaded.Ns + "ExtraDeviceSettings")!.Remove();
        again.BinaryDatas["custom"].Data = [1, 3];
        loaded.Archive.Delete(extra);
        loaded.Archive.Write("M-00FA/unknown.bin", [9]);
        var altered = ProjectSnapshot.Take(fresh);
        Assert.NotEqual(before.Fingerprint(), altered.Fingerprint());
        var differences = before.Differences(altered);
        Assert.Contains(extra, differences);
        Assert.Contains(loaded.Id + "/0.xml", differences);
        Assert.Contains(differences, x => x.StartsWith("binary ", StringComparison.Ordinal));
        Assert.Equal(["M-00FA/unknown.bin"], before.CatalogChanges(altered));
    }

    private static async Task<int> RunTryApps(int lostEdit, params string[] args)
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../TryApps/debug/TryApps.dll"));
        var start = new System.Diagnostics.ProcessStartInfo("dotnet") { UseShellExecute = false };
        start.ArgumentList.Add(path);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.Environment["SIXSEVEN_TEST_TRANSIENT"] = lostEdit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var runner = System.Diagnostics.Process.Start(start)!;
        await runner.WaitForExitAsync(TestContext.Current.CancellationToken);
        return runner.ExitCode;
    }

    [Fact]
    public async Task A_normal_run_cleans_only_its_own_successful_app()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest());
        var bad = Path.Combine(_folder, "Bad.etsapp");
        File.WriteAllText(bad, "Invalid package");
        var folder = Path.Combine(_folder, "out");
        var old = Directory.CreateDirectory(Path.Combine(folder, "files", "Demo")).FullName;
        var marker = Path.Combine(old, "previous.txt");
        File.WriteAllText(marker, "keep");
        var oldPicture = Path.Combine(folder, "DemoPlus.png");
        File.WriteAllText(oldPicture, "previous screenshot");
        var project = Path.Combine(_folder, "sample.knxproj");
        using var sample = Sample.Zip();
        var original = sample.ToArray();
        File.WriteAllBytes(project, original);
        await RunTryApps(0, "--out=" + folder, "--project=" + project, bad, app);
        Assert.Equal(original, File.ReadAllBytes(project));
        Assert.Equal("keep", File.ReadAllText(marker));
        Assert.Equal("previous screenshot", File.ReadAllText(oldPicture));
        Assert.True(File.Exists(Path.Combine(folder, "Demo.png")));
        Assert.True(File.Exists(Path.Combine(folder, "Demo.json")));
        Assert.True(File.Exists(Path.Combine(folder, "Bad.json")));
        var kept = Assert.Single(Directory.GetDirectories(folder, "work-*"));
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(kept, "files", "Bad", "sample.knxproj")));
        Assert.Contains(Path.GetFileName(kept), File.ReadAllText(Path.Combine(folder, "report.md")));
    }

    [Fact]
    public async Task A_two_process_benchmark_keeps_both_reports_and_pictures()
    {
        var app = TestApps.Pack(_folder, "Sample", TestApps.Manifest(program: ProgramId));
        var folder = Path.Combine(_folder, "out");
        int exitCode = await RunTryApps(0, "--benchmark", "--products=" + Catalog("device"), "--out=" + folder, app);
        Assert.Equal(0, exitCode);
        var dir = Path.Combine(folder, "case-0001");
        foreach (var stage in new[] { dir, Path.Combine(dir, "fresh") })
        {
            Assert.True(File.Exists(Path.Combine(stage, "Sample.json")));
            Assert.True(File.Exists(Path.Combine(stage, "Sample.png")));
            Assert.False(Directory.Exists(Path.Combine(stage, "files")));
            Assert.False(File.Exists(Path.Combine(stage, "device.knxproj")));
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public async Task Each_reader_needs_a_saved_value_even_after_an_unrelated_device_change(int lostEdit, bool keepFiles)
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var folder = Path.Combine(_folder, "out");
        List<string> args = ["--benchmark", "--cycles", "--products=" + Catalog("device"), "--out=" + folder, app];
        if (keepFiles) args.Add("--keep-files");
        int exitCode = await RunTryApps(lostEdit, [.. args]);
        using var results = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "benchmark.json")));
        var check = results.RootElement[0].GetProperty("Check");
        var reader = check.GetProperty("Fresh");
        Assert.True(check.GetProperty("SameProcess").GetBoolean(), check.GetRawText());
        Assert.True(reader.GetProperty("Integrity").GetBoolean());
        Assert.True(reader.GetProperty("Render").GetBoolean());
        Assert.Equal(lostEdit == 1 ? "" : "Test", reader.GetProperty("Value").GetString());
        Assert.Equal(lostEdit != 1, check.GetProperty("Complete").GetBoolean());
        Assert.Equal(lostEdit == 0, check.GetProperty("CycleComplete").GetBoolean());
        var dir = Path.Combine(folder, "case-0001");
        bool kept = lostEdit != 0 || keepFiles;
        Assert.True(File.Exists(Path.Combine(folder, "report.md")));
        foreach (var picture in results.RootElement[0].GetProperty("Pictures").EnumerateArray())
            Assert.True(File.Exists(Path.Combine(folder, picture.GetString()!)));
        foreach (var stage in new[] { dir, Path.Combine(dir, "fresh"), Path.Combine(dir, "restore") })
        {
            if (lostEdit == 1 && stage.EndsWith("restore", StringComparison.Ordinal)) continue;
            Assert.True(File.Exists(Path.Combine(stage, "Demo.json")));
            Assert.NotEmpty(Directory.GetFiles(stage, "*.png"));
            Assert.Equal(kept, Directory.Exists(Path.Combine(stage, "files")));
            Assert.Equal(kept, Directory.Exists(Path.Combine(stage, "profile")));
            Assert.Equal(kept, File.Exists(Path.Combine(stage, "device.knxproj")));
        }
        if (!kept)
            Assert.All(Directory.GetFiles(dir, "*", SearchOption.AllDirectories),
                file => Assert.True(Path.GetExtension(file) is ".png" or ".json", file));
        if (lostEdit != 1)
        {
            var cycle = check.GetProperty("Cycle");
            var second = cycle.GetProperty("Next");
            var restored = cycle.GetProperty("Restored");
            Assert.Equal("Room", cycle.GetProperty("NextValue").GetString());
            Assert.Equal(lostEdit == 2 ? "Test" : "Room", second.GetProperty("Value").GetString());
            Assert.Equal(lostEdit == 3 ? "Room" : "Test", restored.GetProperty("Value").GetString());
            if (lostEdit == 3) Assert.Equal("The restored panel did not show the first edit.", cycle.GetProperty("Failure").GetString());
            Assert.True(second.GetProperty("Integrity").GetBoolean());
            Assert.True(restored.GetProperty("Integrity").GetBoolean());
            Assert.Equal(3, new[] { check, reader, second }.Select(c => c.GetProperty("ProcessId").GetInt32()).Distinct().Count());
        }
        if (lostEdit != 1 && kept)
        {
            var original = File.ReadAllBytes(Path.Combine(dir, "device.knxproj"));
            Assert.Equal(original, File.ReadAllBytes(Path.Combine(dir, "fresh", "device.knxproj")));
            Assert.NotEqual(original, File.ReadAllBytes(Path.Combine(dir, "fresh", "revision.knxproj")));
            Assert.Equal(original, File.ReadAllBytes(Path.Combine(dir, "restore", "device.knxproj")));
        }
        Assert.Equal(lostEdit == 0 ? 0 : 1, exitCode);
    }

    [Fact]
    public void Read_only_parameters_allow_a_data_check_but_never_count_as_an_edit()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var plan = ProductPlan.Scan([app], [Catalog("locked", readOnly: true)], linkGroups: true);
        Assert.Equal(0, ConfigurationCheck.Run(plan, _folder, 1));
        var json = File.ReadAllText(Path.Combine(_folder, "configuration.json"));
        var result = Assert.Single(System.Text.Json.JsonSerializer.Deserialize<ConfigurationCheck.Result[]>(json)!);
        Assert.Null(result.Parameter);
        Assert.Null(result.Error);
        Assert.Equal(1, result.Addresses);
        Assert.Contains("0 edited parameters, 1 data only, 0 failures", File.ReadAllText(Path.Combine(_folder, "report.md")));
        Assert.Empty(Directory.GetFiles(_folder, "*.knxproj"));
    }

    [Fact]
    public void Missing_empty_and_edited_device_data_survive_a_save_and_a_second_edit()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var plan = ProductPlan.Scan([app], [Catalog("data")]);
        var fixture = Assert.Single(Assert.Single(plan.Devices).Fixtures);
        var path = Path.Combine(_folder, "test.knxproj");
        var model = fixture.CreateModel();
        using (model.File)
        {
            var device = Assert.Single(model.Project.DefaultInstallation.AllDevices.Of<Device>());
            Assert.Null(device.BinaryDatas.Add("new").Data);
            device.BinaryDatas.Add("empty").Data = [];
            device.BinaryDatas.Add("sample").Data = [0, 1, 255];
            model.File.Configuration(device.Xml)!.Set(new Dictionary<string, string> { ["P-1_R-1"] = "2", ["P-2_R-2"] = "17" });
            model.File.Save(path);
        }
        using (var file = SixSeven.Core.KnxProject.Open(path))
        {
            var device = Assert.Single(new Knx.Ets.Sdk.Model(file).Project.DefaultInstallation.AllDevices.Of<Device>());
            Assert.Null(device.BinaryDatas["new"].Data);
            Assert.Empty(device.BinaryDatas["empty"].Data);
            Assert.Equal([0, 1, 255], device.BinaryDatas["sample"].Data);
            var delay = device.ParameterInstanceRefs.FindByName("delay");
            Assert.Equal(17L, delay.Value);
            delay.Value = 18L;
            device.BinaryDatas["sample"].Data = [2, 0];
            file.Save(path);
        }
        using var reopened = SixSeven.Core.KnxProject.Open(path);
        var again = Assert.Single(new Knx.Ets.Sdk.Model(reopened).Project.DefaultInstallation.AllDevices.Of<Device>());
        Assert.Equal(18L, again.ParameterInstanceRefs.FindByName("delay").Value);
        Assert.Equal([2, 0], again.BinaryDatas["sample"].Data);
    }

    [Fact]
    public void Program_identity_allows_new_fingerprints_and_checks_explicit_oem_ids()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: "M-00FA_A-0001-10-0000"));
        Catalog("rebuild");
        var plan = ProductPlan.Scan([app], [_folder]);
        var match = Assert.Single(Assert.Single(plan.Devices).Fixtures);
        Assert.Equal(ProgramId, match.Program);
        var package = AppPackage.Open(app, Path.Combine(_folder, "cache"));
        using var project = match.Create(package).File;
        Assert.True(package.SupportsProgram(ProgramId + "-O0010"));
        Assert.False(package.SupportsProgram(OtherVersion));
        Assert.False(package.SupportsProgram("M-00FB_A-0001-10-ABCD"));
        Assert.False(package.SupportsProgram("M-00FA_A-0002-10-ABCD"));
        Assert.False(package.SupportsProgram(ProgramId + "-bad"));
        Assert.True(AppPackage.MatchesProgram(ProgramId + "-O0010", "M-00FA_A-0001-10-1234-O0010"));
        Assert.False(AppPackage.MatchesProgram(ProgramId + "-O0010", ProgramId + "-O0001"));
    }

    [Fact]
    public void Unreadable_files_are_reported_without_losing_valid_matches()
    {
        var app = TestApps.Pack(_folder, "Demo", TestApps.Manifest(program: ProgramId));
        var bad = Path.Combine(_folder, "bad.knxprod");
        File.WriteAllText(bad, "bad archive");
        Catalog("valid");
        var plan = ProductPlan.Scan([bad, app], [_folder]);
        Assert.Equal(2, plan.Errors.Count);
        Assert.Single(Assert.Single(plan.Devices).Fixtures);
    }
}
