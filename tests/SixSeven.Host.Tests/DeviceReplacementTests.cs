using System.IO.Compression;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>Devices are replaced by other products, and kept as templates for other projects.</summary>
public sealed class DeviceReplacementTests : IDisposable
{
    private readonly ProjectWorkspace _model = ProjectWorkspace.Of(Sample.Open());
    private readonly string _folder = Directory.CreateTempSubdirectory("six-replace-").FullName;
    private readonly string _before;

    public DeviceReplacementTests() => _before = _model.File.Data.ToString();
    public void Dispose() { _model.File.Dispose(); Directory.Delete(_folder, true); }

    /// <summary>A product database with another product. Its program is not a version of that of the sample, unless it has the same number.</summary>
    internal static string Database(string folder, string program = "0002-10-BCDE", params (string Old, string New)[] edits)
    {
        var body = Sample.Program;
        foreach (var (old, now) in edits)
        {
            Assert.Contains(old, body);
            body = body.Replace(old, now, StringComparison.Ordinal);
        }
        var path = Path.Combine(folder, "other.knxprod");
        File.WriteAllBytes(path, Sample.Zip(program, body: body).ToArray());
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        foreach (var file in zip.Entries.Where(e => e.Name is "Hardware.xml" or "Catalog.xml" || e.FullName.StartsWith("P-", StringComparison.Ordinal)).ToList())
        {
            var (name, text) = (file.FullName, "");
            using (var r = new StreamReader(file.Open())) text = r.ReadToEnd();
            file.Delete();
            if (name.StartsWith("P-", StringComparison.Ordinal)) continue;
            using var w = new StreamWriter(zip.CreateEntry(name).Open());
            w.Write(text.Replace("HP-0001-10-ABCD", "HP-" + program, StringComparison.Ordinal).Replace("H-1-1", "H-2-1", StringComparison.Ordinal).Replace("SW2", "REL2", StringComparison.Ordinal).Replace("Switch 2-fold", "Relay 2-fold", StringComparison.Ordinal));
        }
        return path;
    }

    private CatalogEntry Product(string program = "0002-10-BCDE", params (string, string)[] edits)
    {
        using var db = ProductDatabase.Open(Database(_folder, program, edits));
        return db.Entries().Single();
    }

    private Device Device(int n) => _model.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == $"1.1.{n}");
    private static string[] Links(Device d) => [.. d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => $"{o.Number}: {Workbench.LinksOf(o)}")];
    private static string Value(Device d, string name) => d.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Single(p => p.InternalName == name).Value!.ToString()!;

    [Fact]
    public void Links_go_to_the_objects_that_are_alike()
    {
        var d = Device(1);
        d.Element().SetAttributeValue("SerialNumber", "AAECAwQF");
        d.Element().SetAttributeValue("ApplicationProgramLoaded", "true");
        var o = d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
        (o.Description, o.ReadFlag) = ("The lamp by the door", true);
        // Undo puts attributes back at the end.
        string Text() => string.Join("\n", _model.File.Data.DescendantsAndSelf().Select(e => $"{e.Name.LocalName} {string.Join(" ", e.Attributes().Select(a => a.ToString()).Order())}"));
        var before = Text();
        var room = _model.Project.DefaultInstallation.Element().Descendants(_model.Ns + "DeviceInstanceRef").Single().ToString();
        using var r = DeviceReplacement.By(_model, [d], Product(edits: ("Number=\"1\" FunctionText", "Number=\"11\" FunctionText")));
        Assert.Equal(ReplacementKind.OtherProgram, r.Kind);
        var present = Assert.Single(r.Present);
        Assert.Equal(["2/1/1", "0/0/1"], present.Groups.OrderDescending());
        // The number is another one, but the texts are the same.
        Assert.Equal((11u, ReplacementMatch.Guessed), (r.Of(present)!.Number, r.HowSure(present)));
        Assert.Empty(r.Lost);
        // Nothing has been done yet.
        Assert.Equal(before, Text());

        var steps = _model.File.History.Undoable.Count;
        Assert.Empty(r.Do());
        Assert.Equal("Relay 2-fold", d.Product.Text);
        Assert.Equal("M-00FA_A-0002-10-BCDE", d.Hardware2Program.ApplicationProgram.Id);
        Assert.Equal(["11: 0/0/1, 2/1/1"], Links(d));
        o = d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
        Assert.Equal(("The lamp by the door", true), (o.Description, o.ReadFlag));
        // It is another device at the same place.
        Assert.Equal("1.1.1", d.IndividualAddressString);
        Assert.Equal(room, _model.Project.DefaultInstallation.Element().Descendants(_model.Ns + "DeviceInstanceRef").Single().ToString());
        Assert.Null(d.Element().Attribute("SerialNumber"));
        Assert.False(d.ApplicationProgramLoaded);
        Assert.Contains("0001-10-ABCD", Device(2).Hardware2Program.ApplicationProgram.Id);

        Assert.Equal(steps + 1, _model.File.History.Undoable.Count);
        _model.File.History.Undo();
        Assert.Equal(before, Text());
        Assert.Equal(["1: 0/0/1, 2/1/1"], Links(d));
    }

    [Fact]
    public void What_does_not_fit_is_assigned_by_hand_or_lost()
    {
        var d = Device(2);
        // The new product has a switch with a byte, and the one for channel B is called otherwise.
        using var r = DeviceReplacement.By(_model, [d], Product(edits: [("Text=\"Channel B\"", "Text=\"Output\""), ("Name=\"switch B\"", "Name=\"output\""), ("FunctionText=\"Switch too\"", "FunctionText=\"On and off\""),
            ("Number=\"2\" FunctionText", "Number=\"7\" FunctionText"), ("Value=\"1\"><Memory", "Value=\"2\"><Memory")]));
        var present = Assert.Single(r.Present);
        Assert.Equal(["1: Channel A – Switch", "7: Output – On and off"], r.Available.Select(a => a.Title));
        Assert.Equal([present], r.Lost);
        r.Assign(present, r.Available[1]);
        Assert.Empty(r.Lost);
        Assert.Equal(ReplacementMatch.Chosen, r.HowSure(present));
        var saved = r.Save();
        r.Assign(present, null);
        Assert.Equal([present], r.Lost);
        Assert.Equal(1, r.Load(saved));
        Assert.Throws<ValueException>(() => r.Load("{}"));
        Assert.Throws<ValueException>(() => r.Load(saved.Replace("M-00FA_A-0002", "M-00FA_A-0003", StringComparison.Ordinal)));
        r.Do();
        Assert.Equal(["1: ", "7: 0/0/2"], Links(d));

        _model.File.History.Undo();
        using var other = DeviceReplacement.By(_model, [d], Product(edits: ("ObjectSize=\"1 Bit\"", "ObjectSize=\"1 Byte\"")));
        Assert.Throws<ValueException>(() => other.Assign(other.Present[0], other.Available[0]));
        Assert.Single(other.Lost);
        other.Do();
        Assert.DoesNotContain("Links", d.Element().ToString());
    }

    [Fact]
    public void Another_product_with_the_same_program_keeps_everything()
    {
        var d = Device(2);
        var (values, links) = (Value(d, "channels"), Links(d));
        using var same = DeviceReplacement.By(_model, [d], Product("0001-10-ABCD"));
        Assert.Equal(ReplacementKind.SameProgram, same.Kind);
        same.Do();
        Assert.Equal(("Relay 2-fold", "REL2"), (d.Product.Text, d.Product.OrderNumber));
        Assert.Equal(values, Value(d, "channels"));
        Assert.Equal(links, Links(d));
        Assert.Contains("0001-10-ABCD", d.Hardware2Program.ApplicationProgram.Id);

        using var newer = DeviceReplacement.By(_model, [d], Product("0001-11-CDEF"));
        Assert.Equal(ReplacementKind.OtherVersion, newer.Kind);
        Assert.Empty(Assert.Single(newer.Do()).Lost);
        Assert.Equal(values, Value(d, "channels"));
        Assert.Equal(links, Links(d));
        Assert.Equal("M-00FA_A-0001-11-CDEF", d.Hardware2Program.ApplicationProgram.Id);
        _model.File.History.Undo();
        _model.File.History.Undo();
        Assert.Equal(_before, _model.File.Data.ToString());
    }

    [Fact]
    public void A_device_can_take_the_place_of_another_with_its_parameters()
    {
        Device(2).ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Single(p => p.InternalName == "delay").Value = 44;
        using var r = DeviceReplacement.By(_model, [Device(1)], DeviceSource.Of(Device(2)));
        Assert.Equal(ReplacementMatch.Sure, r.HowSure(r.Present[0]));
        r.Do();
        Assert.Equal(("2", "44"), (Value(Device(1), "channels"), Value(Device(1), "delay")));
        // The links are its own, and those of the other device are no part of it.
        Assert.Equal(["1: 0/0/1, 2/1/1", "2: "], Links(Device(1)));
        Assert.Equal(["1: ", "2: 0/0/2"], Links(Device(2)));
    }

    [Fact]
    public void Templates_are_kept_for_other_projects()
    {
        var library = new TemplateLibrary(Path.Combine(_folder, "templates"));
        Assert.Empty(library.All);
        var changes = 0;
        library.Changed += () => changes++;
        var d = Device(2);
        d.ActiveParameterInstanceRefs.Of<ParameterInstanceRef>().Single(p => p.InternalName == "delay").Value = 21;
        d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Last().ReadFlag = true;
        d.Element().SetAttributeValue("SerialNumber", "AAECAwQF");
        library.Add(d, "Living: lights", "For the usual flat");
        var t = Assert.Single(library.All);
        Assert.Equal(("Living: lights", "For the usual flat", "SW2", "Test maker", 1), (t.Name, t.Note, t.Entry.OrderNumber, t.Entry.Manufacturer, changes));
        Assert.True(DeviceTemplate.Is(t.Entry));
        // It is a project with one device. What belongs to the old place is not in it.
        using (var p = KnxProject.Open(t.File))
        {
            var kept = Assert.Single(p.Data.Descendants(p.Ns + "DeviceInstance"));
            Assert.Null(kept.Attribute("SerialNumber"));
            Assert.Null(kept.Attribute("Address"));
            Assert.DoesNotContain("Links", kept.ToString());
        }
        Assert.Throws<ValueException>(() => library.Add(d, " ", ""));

        // Another project, which does not have the product.
        var other = new ProjectWorkspace(KnxProject.Create("Other", _model.File.Archive.Read("knx_master.xml")!));
        var made = TemplateLibrary.AddDevices(other, t.File, null, 2);
        Assert.Equal(["1.1.1", "1.1.2"], made.Select(x => x.IndividualAddressString));
        Assert.All(made, x => Assert.Equal(("Two channels", "2", "21"), (x.Name, Value(x, "channels"), Value(x, "delay"))));
        Assert.True(made[1].ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Last().ReadFlag);
        Assert.Single(other.File.History.Undoable);
        other.File.History.Undo();
        Assert.Empty(other.File.Data.Descendants(other.Ns + "DeviceInstance"));
        other.File.Dispose();

        library.Add(d, "Living: lights", "");
        Assert.Equal(2, library.All.Count);
        library.Rename(library.All[0], "Another name", "Note");
        // Someone else reads the same folder.
        Assert.Equal(["Another name", "Living: lights"], new TemplateLibrary(library.Folder).All.Select(x => x.Name));
        library.Delete(library.All[0]);
        Assert.Equal("Living: lights", Assert.Single(library.All).Name);
    }

    /// <summary>Old plug-ins of ETS name their data with a GUID and not after the device. A copy in another project needs them too, under a name of its own.</summary>
    [Fact]
    public void Data_of_old_plugins_go_to_other_projects()
    {
        const string id = "5b3a0d0e-9b52-4b38-8f0e-0d8f3a1c2b11";
        var d = Device(2);
        _model.Container(d.Element(), "BinaryData").Add(new System.Xml.Linq.XElement(_model.Ns + "BinaryData", new System.Xml.Linq.XAttribute("Id", id), new System.Xml.Linq.XAttribute("Name", "Plugin")));
        _model.File.SetFile(_model.File.BinaryFile(id), [1, 2, 3]);
        var library = new TemplateLibrary(Path.Combine(_folder, "templates"));
        library.Add(d, "Panel", "");
        using var other = KnxProject.Create("Other", _model.File.Archive.Read("knx_master.xml")!);
        var made = TemplateLibrary.AddDevices(new ProjectWorkspace(other), library.All.Single().File, null, 2);
        var ids = made.Select(x => (string)x.Element().Descendants().Last(e => e.Name.LocalName == "BinaryData").Attribute("Id")!).ToList();
        Assert.Equal(2, ids.Append(id).Distinct().Count() - 1);
        Assert.All(ids, i => Assert.Equal([1, 2, 3], other.Archive.Read(other.BinaryFile(i))!));
    }
}
