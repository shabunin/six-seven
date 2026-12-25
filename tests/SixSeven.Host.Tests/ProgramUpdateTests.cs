using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>Devices get another version of their program, and keep what they can.</summary>
public sealed class ProgramUpdateTests : IDisposable
{
    internal const string New = "M-00FA_A-0001-11-BCDE";
    private readonly Model _model = Sample.Open();
    private readonly string _folder = Directory.CreateTempSubdirectory("six-update-").FullName;
    private readonly string _before;

    public ProgramUpdateTests() => _before = _model.File.Data.ToString();
    public void Dispose() { _model.File.Dispose(); Directory.Delete(_folder, true); }

    /// <summary>A product database with version 1.1 of the program of the sample.</summary>
    internal static string Database(string folder, params (string Old, string New)[] edits)
    {
        var body = Sample.Program.Replace("ApplicationVersion=\"16\"", "ApplicationVersion=\"17\" ReplacesVersions=\"16\"", StringComparison.Ordinal);
        foreach (var (old, now) in edits)
        {
            Assert.Contains(old, body);
            body = body.Replace(old, now, StringComparison.Ordinal);
        }
        var path = Path.Combine(folder, "new.knxprod");
        File.WriteAllBytes(path, Sample.Zip("0001-11-BCDE", body: body).ToArray());
        // The link between the hardware and the program is named after the program too.
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update);
        foreach (var file in zip.Entries.Where(e => e.Name is "Hardware.xml" or "Catalog.xml").ToList())
        {
            var (name, text) = (file.FullName, "");
            using (var r = new StreamReader(file.Open())) text = r.ReadToEnd();
            file.Delete();
            using var w = new StreamWriter(zip.CreateEntry(name).Open());
            w.Write(text.Replace("HP-0001-10-ABCD", "HP-0001-11-BCDE", StringComparison.Ordinal));
        }
        return path;
    }

    private Device Device(int n) => _model.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == $"1.1.{n}");

    private ProgramReport Update(int device, params (string, string)[] edits)
    {
        using var db = ProductDatabase.Open(Database(_folder, edits));
        var library = db.Entries().ToList();
        var choice = Assert.Single(new ProgramUpdate(ProjectWorkspace.Of(_model)).Choices(Device(device), library));
        Assert.Equal(("1.1", true, true), (choice.Entry.Version, choice.IsSameProduct, choice.IsMeant));
        return Assert.Single(new ProgramUpdate(ProjectWorkspace.Of(_model)).Do([Device(device)], choice.Entry));
    }

    private static string[] Links(Device d) => [.. d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => $"{o.Number}: {Workbench.LinksOf(o)}")];
    private static string Value(Device d, string name) => d.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Single(p => p.InternalName == name).Value!.ToString()!;

    [Fact]
    public void The_same_settings_stay_and_one_undo_takes_it_back()
    {
        var d = Device(2);
        d.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Single(p => p.InternalName == "delay").Value = 33;
        var o = d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Last();
        (o.Description, o.ReadFlag) = ("The lamp by the door", true);
        d.Element().SetAttributeValue("SerialNumber", "AAECAwQF");
        d.Element().SetAttributeValue("ApplicationProgramLoaded", "true");
        var (before, steps, links) = (_model.File.Data.ToString(), _model.File.History.Undoable.Count, Links(d));

        var report = Update(2);
        Assert.Empty(report.Lost);
        Assert.Empty(report.Added);
        Assert.Equal((2, 1), (report.Parameters, report.Links));
        Assert.Equal(New, d.Hardware2Program.ApplicationProgram.Id);
        Assert.Equal("33", Value(d, "delay"));
        Assert.Equal(links, Links(d));
        o = d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Last();
        Assert.Equal(("The lamp by the door", true), (o.Description, o.ReadFlag));
        Assert.False(d.ApplicationProgramLoaded);
        Assert.Equal("AAECAwQF", (string?)d.Element().Attribute("SerialNumber"));
        Assert.DoesNotContain("0001-10-ABCD", d.Element().ToString());
        // The other device has the old one still.
        Assert.Contains("0001-10-ABCD", Device(1).Hardware2Program.ApplicationProgram.Id);
        // All of the new program is needed, whatever is asked for.
        Assert.Equal(DownloadKind.Full, new DeviceJob(_model.File, d.Element(), DeviceTask.Partial).Plan!.Kind);

        Assert.Equal(steps + 1, _model.File.History.Undoable.Count);
        _model.File.History.Undo();
        Assert.Equal(before, _model.File.Data.ToString());
        Assert.Equal(links, Links(d));
        _model.File.History.Redo();
        Assert.Equal("33", Value(d, "delay"));
        Assert.Equal(links, Links(d));
    }

    [Fact]
    public void Renumbered_parts_are_found_by_their_names()
    {
        Device(2).ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Single(p => p.InternalName == "delay").Value = 33;
        var report = Update(2, ("_P-2", "_P-7"), ("_O-2", "_O-9"), ("Number=\"2\" FunctionText", "Number=\"9\" FunctionText"));
        Assert.Empty(report.Lost);
        Assert.Equal("33", Value(Device(2), "delay"));
        Assert.Equal(["1: ", "9: 0/0/2"], Links(Device(2)));
    }

    [Fact]
    public void What_does_not_fit_is_told()
    {
        Device(2).ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Single(p => p.InternalName == "delay").Value = 33;
        // Another number for the choice, less room for the number, and an object of another size.
        var report = Update(2, ("Text=\"two\" Value=\"2\"", "Text=\"two\" Value=\"3\""), ("test=\"2\"", "test=\"3\""), ("maxInclusive=\"60\"", "maxInclusive=\"20\""),
            ("Number=\"2\" FunctionText=\"Switch\" ObjectSize=\"1 Bit\"", "Number=\"2\" FunctionText=\"Switch\" ObjectSize=\"1 Byte\""));
        Assert.Equal("3", Value(Device(2), "channels"));
        Assert.Equal("5", Value(Device(2), "delay"));
        Assert.Equal(["1: ", "2: "], Links(Device(2)));
        Assert.Collection(report.Lost, l => Assert.StartsWith("Parameter Delay: 33", l), l => Assert.Contains("its links are gone: 0/0/2", l));
        Assert.Equal((1, 0), (report.Parameters, report.Links));
    }

    [Fact]
    public void Another_default_does_not_change_the_device_and_new_parameters_are_named()
    {
        var more = "<Parameter Id=\"M-00FA_A-0001-10-ABCD_P-3\" Name=\"extra\" ParameterType=\"M-00FA_A-0001-10-ABCD_PT-Delay\" Text=\"Extra time\" Value=\"9\" />";
        var report = Update(2, ("SuffixText=\"s\" Value=\"5\"", "SuffixText=\"s\" Value=\"8\""), ("</Parameters>", more + "</Parameters>"),
            ("</ParameterRefs>", "<ParameterRef Id=\"M-00FA_A-0001-10-ABCD_P-3_R-3\" RefId=\"M-00FA_A-0001-10-ABCD_P-3\" /></ParameterRefs>"),
            ("<ParameterRefRef RefId=\"M-00FA_A-0001-10-ABCD_P-1_R-1\" />", "<ParameterRefRef RefId=\"M-00FA_A-0001-10-ABCD_P-1_R-1\" /><ParameterRefRef RefId=\"M-00FA_A-0001-10-ABCD_P-3_R-3\" />"));
        Assert.Empty(report.Lost);
        Assert.Equal("5", Value(Device(2), "delay"));
        Assert.Equal("Extra time: 9", Assert.Single(report.Added));
    }

    [Fact]
    public void Several_devices_go_together_and_back_again()
    {
        using var db = ProductDatabase.Open(Database(_folder));
        var all = _model.Project.DefaultInstallation.AllDevices.Of<Device>().ToList();
        Assert.True(ProgramUpdate.CanUpdate(all));
        var links = all.Select(Links).ToList();
        Assert.Equal(all.Count, new ProgramUpdate(ProjectWorkspace.Of(_model)).Do(all, db.Entries().Single()).Count);
        Assert.Single(_model.File.History.Undoable);
        Assert.Equal(links, all.Select(Links));
        // The old version is in the project, so it can be chosen again.
        var old = Assert.Single(new ProgramUpdate(ProjectWorkspace.Of(_model)).Choices(all[0], []));
        Assert.Equal(("1.0", false), (old.Entry.Version, old.IsMeant));
        new ProgramUpdate(ProjectWorkspace.Of(_model)).Do([all[0]], old.Entry);
        Assert.False(ProgramUpdate.CanUpdate(all));
        Assert.Equal(links, all.Select(Links));
        _model.File.History.Undo();
        _model.File.History.Undo();
        Assert.Equal(_before, _model.File.Data.ToString());
    }

    [Fact]
    public void A_secure_device_does_not_get_a_program_without_security()
    {
        Device(2).Element().SetAttributeValue("IsSecureMode", "true");
        var before = _model.File.Data.ToString();
        Assert.Contains("Data Secure", Assert.Throws<ValueException>(() => Update(2)).Message);
        Assert.Equal(before, _model.File.Data.ToString());
    }
}
