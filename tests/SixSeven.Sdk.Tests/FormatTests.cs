using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Product;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>Whether files that we have changed are still like those of ETS.</summary>
public sealed class FormatTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("six-format-").FullName;
    public void Dispose() => Directory.Delete(_folder, true);
    private string At(string name) => Path.Combine(_folder, name);

    public static TheoryData<string> Files() => LocalProjects.Files();
    private static Device FirstOf(Model m) => m.Project.DefaultInstallation.AllDevices.Of<Device>().First();

    /// <summary>SIXSEVEN_PROJECTS names the folder of projects that ETS has written. They are what is learned from.</summary>
    [Theory, MemberData(nameof(Files))]
    public void A_changed_project_is_like_one_of_ETS(string path)
    {
        Assert.SkipWhen(path.Length == 0, "SIXSEVEN_PROJECTS is not set.");
        var (said, brought) = (new SortedSet<string>(StringComparer.Ordinal), 0);
        for (var seed = 1; seed <= 3; seed++)
        {
            using var p = KnxProject.Open(path);
            var (model, whims) = (new Model(p), new Whims(seed));
            for (var n = 0; n < 200; n++) whims.Do(model);
            // Products that the project does not have yet, from the other projects, and devices of them.
            foreach (var other in Directory.GetFiles(Path.GetDirectoryName(path)!, "*.knxproj").Order(StringComparer.Ordinal).Where(f => f != path).Skip(seed - 1).Where((_, n) => n % 3 == 0))
            {
                using var products = ProductDatabase.Open(other);
                var item = products.Entries().Select(e => e.Id).FirstOrDefault(e => model.Find(e) == null && products.Entries().First(x => x.Id == e).Program.Length > 0);
                if (item == null) continue;
                p.Import(products.Archive, item);
                brought++;
                model.Project.DefaultInstallation.AllDevices.Add(model.Project.DefaultInstallation.Areas.Of<Area>().First().Lines.Of<Line>().First(), (CatalogItem)model.Find(item)!, 2, AddressAllocations.FirstFree);
            }
            p.Save(At("saved.knxproj"));
            using var again = KnxProject.Open(At("saved.knxproj"));
            said.UnionWith(EtsHabits.New(again, path));
            // What nobody has touched is the same to the last byte.
            using var before = KnxArchive.Open(path);
            foreach (var name in before.Names.Where(n => n.Contains("_A-", StringComparison.Ordinal) || n.Contains("/Baggages/", StringComparison.Ordinal))) Assert.True(before.Read(name).AsSpan().SequenceEqual(again.Archive.Read(name)), $"{name} is not the same any more.");
        }
        output.WriteLine($"{brought} products from other projects");
        foreach (var s in said) output.WriteLine(s);
        Assert.Empty(said);
    }

    /// <summary>
    /// Writes files that somebody can try in ETS, for only ETS knows what it takes. SIXSEVEN_ETS_SET names the folder for them,
    /// SIXSEVEN_ETS_FROM a project of ETS 6, one of ETS 5, a usual product and an old one, with ; between them.
    /// </summary>
    [Fact]
    public void Files_to_try_in_ETS()
    {
        if (Environment.GetEnvironmentVariable("SIXSEVEN_ETS_SET") is not { Length: > 0 } to || Environment.GetEnvironmentVariable("SIXSEVEN_ETS_FROM")?.Split(';') is not [var six, var five, var usual, var old]) { Assert.Skip("SIXSEVEN_ETS_SET and SIXSEVEN_ETS_FROM are not set."); return; }
        Directory.CreateDirectory(to);
        void Make(string name, string from, Action<Model> work, string? password = null)
        {
            using var p = KnxProject.Open(from);
            Finish(name, new(p), work, password);
        }
        void Finish(string name, Model m, Action<Model> work, string? password = null)
        {
            work(m);
            m.Project.Name = "SixSeven " + name;
            // It is another project for ETS, so that it does not go over the real one.
            m.File.Information.SetAttributeValue("Guid", Guid.NewGuid());
            m.File.Password = password;
            var path = Path.Combine(to, name + ".knxproj");
            m.File.Save(path);
            using var again = KnxProject.Open(path, password);
            Assert.Empty(EtsHabits.Loose(again));
            output.WriteLine($"{name}: schema {again.SchemaVersion}, {again.Data.Descendants().Count(e => e.Name.LocalName == "DeviceInstance")} devices, {new FileInfo(path).Length / 1024} kB");
        }
        static void Edit(Model m)
        {
            var i = m.Project.DefaultInstallation;
            var d = i.AllDevices.Of<Device>().First(x => x.ActiveComObjectInstanceRefs.Count > 0 && x.Address != null);
            d.Description = "Changed by SixSeven";
            var g = i.AllGroupAddresses.Of<GroupAddress>().First().GroupRange.GroupAddresses.Add("SixSeven new address", 1).First();
            d.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First().Link((GroupAddress)g);
            i.AllDevices.Copy([d], 1).First().Name = "SixSeven copy";
            i.Areas.Of<Area>().First().Lines.Add("SixSeven new line", 1);
        }
        static void Bring(Model m, string file)
        {
            using var products = ProductDatabase.Open(file);
            var item = products.Entries().First().Id;
            m.File.Import(products.Archive, item);
            m.Project.DefaultInstallation.AllDevices.Add(m.Project.DefaultInstallation.Areas.Of<Area>().First().Lines.Of<Line>().First(), (CatalogItem)m.Find(item)!, 1, AddressAllocations.FirstFree).First().Name = "SixSeven new product";
        }
        Make("1 ETS 6, only the name", six, _ => { });
        Make("2 ETS 6, edited", six, Edit);
        Make("3 ETS 6, with a new product", six, m => { Edit(m); Bring(m, usual); });
        Make("4 ETS 6, with an old product", six, m => Bring(m, old));
        Make("5 ETS 6, with a password", six, Edit, "net");
        Make("6 ETS 5, edited", five, Edit);
        Make("7 ETS 5, with a new product", five, m => Bring(m, old));
        using var master = KnxArchive.Open(six);
        using var made = KnxProject.Create("New", master.Read("knx_master.xml")!);
        Finish("8 made here", new(made), m => Bring(m, usual));
    }

    /// <summary>The check would be worth nothing if it did not see such things.</summary>
    [Fact]
    public void What_does_not_hold_together_is_seen()
    {
        Assert.Empty(EtsHabits.Loose(Sample.Open().File));
        void Seen(string what, Action<XElement> harm)
        {
            var file = Sample.Open().File;
            harm(file.Data);
            Assert.Contains(what, string.Join('\n', EtsHabits.Loose(file).Keys));
        }
        XElement One(XElement all, string name, int n = 0) => all.Descendants().Where(e => e.Name.LocalName == name).ElementAt(n);
        Seen("two have the same Puid", d => One(d, "DeviceInstance", 1).SetAttributeValue("Puid", "4"));
        Seen("above LastUsedPuid", d => One(d, "DeviceInstance").SetAttributeValue("Puid", "9999"));
        Seen("two have the same Id", d => One(d, "GroupAddress", 1).SetAttributeValue("Id", "P-0001-0_GA-1"));
        Seen("Links names something that is not there", d => One(d, "ComObjectInstanceRef").SetAttributeValue("Links", "GA-1 GA-77"));
        Seen("RefId names something that is not there", d => One(d, "DeviceInstanceRef").SetAttributeValue("RefId", "P-0001-0_DI-77"));
        Seen("names a product that is not there", d => One(d, "DeviceInstance").SetAttributeValue("ProductRefId", "M-00FA_H-9-1_P-X"));
        Seen("Two devices of a line have the same address", d => One(d, "DeviceInstance", 1).SetAttributeValue("Address", "1"));
        Seen("Two group addresses are the same", d => One(d, "GroupAddress", 1).SetAttributeValue("Address", "1"));
        Seen("outside of its range", d => One(d, "GroupAddress", 1).SetAttributeValue("Address", "3000"));
    }

    /// <summary>One such sign in one name made a project impossible to save. Tables bring them: a new line inside of a cell is one.</summary>
    [Fact]
    public void Signs_that_XML_cannot_hold_do_not_stop_the_saving()
    {
        var m = Sample.Open();
        FirstOf(m).Name = "Kitchen\vwest\u0001\uFFFF";
        Assert.Equal("Kitchen west", FirstOf(m).Name);
        FirstOf(m).Description = "half \uD83D, whole \uD83D\uDE00, line\r\nand\ttab";
        // Not everything that is written goes through the objects.
        FirstOf(m).Xml.SetAttributeValue("Comment", "a\u0001b\uDE00");
        m.File.Archive.Snapshot()(At("copy.knxproj"));
        m.File.Save(At("saved.knxproj"));
        foreach (var name in new[] { "copy.knxproj", "saved.knxproj" })
        {
            using var again = KnxProject.Open(At(name));
            var d = FirstOf(new(again));
            Assert.Equal(("Kitchen west", "half , whole \uD83D\uDE00, line\r\nand\ttab", "ab"), (d.Name, d.Description, d.Comment));
        }
    }

    [Fact]
    public void Lines_end_as_in_the_files_of_ETS_and_texts_stay()
    {
        var text = "one\r\ntwo\nthree\rfour";
        var to = new MemoryStream();
        KnxArchive.Write(new XDocument(new XElement("a", new XAttribute("x", text), new XElement("b", text))), to);
        var written = Encoding.UTF8.GetString(to.ToArray());
        Assert.StartsWith("\uFEFF<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<a ", written);
        to.Position = 0;
        var again = XDocument.Load(to).Root!;
        Assert.Equal((text, text), ((string)again.Attribute("x")!, again.Element("b")!.Value));
    }

    /// <summary>ETS 6 shows this file to those who have not given a password yet.</summary>
    [Fact]
    public void The_note_beside_the_project_follows_it()
    {
        var m = Sample.Open();
        m.File.Archive.Write("P-0001.info", Encoding.UTF8.GetBytes("{\r\n  \"ProjectGuid\": \"5b3a\",\r\n  \"ProjectName\": \"Sample\",\r\n  \"IsPasswordProtected\": false\r\n}"));
        m.Project.Name = "Дом & Büro";
        m.File.Password = "secret";
        m.File.Save(At("a.knxproj"));
        string Note(string file) { using var a = KnxArchive.Open(At(file), "secret"); return Encoding.UTF8.GetString(a.Read("P-0001.info")!); }
        Assert.Equal("{\r\n  \"ProjectGuid\": \"5b3a0d0e-9b52-4b38-8f0e-0d8f3a1c2b11\",\r\n  \"ProjectName\": \"Дом & Büro\",\r\n  \"IsPasswordProtected\": true\r\n}", Note("a.knxproj"));
        // One of another form is not ours to change.
        foreach (var other in new[] { "[1]", "no note", "{\"ProjectName\":[2]}" })
        {
            m.File.Archive.Write("P-0001.info", Encoding.UTF8.GetBytes(other));
            m.Project.Name += "x";
            m.File.Save(At("b.knxproj"));
            Assert.Equal(other, Note("b.knxproj"));
        }
    }

    /// <summary>ETS 4 knew no numbers of parts and no notes of group objects.</summary>
    [Fact]
    public void A_project_of_ETS_4_gets_nothing_that_ETS_4_does_not_know()
    {
        var m = Sample.Old(11);
        var i = m.Project.DefaultInstallation;
        var line = i.Areas.Of<Area>().First().Lines.Of<Line>().First();
        var made = i.AllDevices.Add(line, m.Root.Manufacturers.Of<Manufacturer>().SelectMany(x => x.AllCatalogItems).First(), 1, AddressAllocations.FirstFree).Single();
        made.ParameterInstanceRefs.FindByName("channels").Value = 2;
        i.AllDevices.Copy([made], 1);
        i.Areas.Add("New", 1);
        i.AllGroupAddresses.Of<GroupAddress>().First().GroupRange.GroupAddresses.Add("New", 1);
        m.File.Save(At("four.knxproj"));
        using var again = KnxProject.Open(At("four.knxproj"));
        var all = again.Data.Document!.Descendants().Concat(again.Information.AncestorsAndSelf()).ToList();
        Assert.DoesNotContain(all.Attributes(), a => a.Name.LocalName is "Puid" or "LastUsedPuid" or "IsActivityCalculated");
        Assert.DoesNotContain(all, e => e.Name.LocalName == "GroupObjectTree");
        Assert.Empty(EtsHabits.Loose(again));
    }

    [Theory]
    [InlineData(11, "1", "0")]
    [InlineData(12, "true", "false")]
    [InlineData(14, "true", "false")]
    public void Before_ETS_5_7_each_group_object_says_whether_it_is_there(int schema, string yes, string no)
    {
        var m = Sample.Old(schema);
        var i = m.Project.DefaultInstallation;
        var line = i.Areas.Of<Area>().First().Lines.Of<Line>().First();
        // What is after the devices of a line stays there, and so do devices without a line.
        line.Xml.Add(new XElement(m.Ns + "BusAccess", new XAttribute("Name", "USB")));
        m.Container(line.Xml.Parent!.Parent!, "UnassignedDevices");
        var made = i.AllDevices.Add(line, m.Root.Manufacturers.Of<Manufacturer>().SelectMany(x => x.AllCatalogItems).First(), 1, AddressAllocations.FirstFree).Single();
        Dictionary<string, string> Noted() => made.Xml.Element(m.Ns + "ComObjectInstanceRefs")!.Elements().ToDictionary(e => (string)e.Attribute("RefId")!, e => (string)e.Attribute("IsActive")!);
        Assert.Equal(yes, (string?)made.Xml.Attribute("IsCommunicationObjectVisibilityCalculated"));
        Assert.Null(made.Xml.Attribute("IsActivityCalculated"));
        var few = Noted();
        Assert.Equal(made.ActiveComObjectInstanceRefs.Count, few.Count);
        Assert.All(few.Values, v => Assert.Equal(yes, v));
        made.ParameterInstanceRefs.FindByName("channels").Value = 2;
        var more = Noted();
        Assert.True(more.Count > few.Count);
        Assert.Equal(made.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Select(o => o.RefId).Order(), more.Where(o => o.Value == yes).Select(o => o.Key).Order());
        // One that is gone stays with its settings, and says so.
        made.ParameterInstanceRefs.FindByName("channels").Value = 1;
        var less = Noted();
        Assert.Equal(more.Count, less.Count);
        Assert.Contains(no, less.Values);
        Assert.Equal(few.Keys.Order(), less.Where(o => o.Value == yes).Select(o => o.Key).Order());
        i.Areas.Add("New", 1);
        Assert.Equal("BusAccess", line.Xml.Elements().Last().Name.LocalName);
        Assert.Equal("UnassignedDevices", line.Xml.Parent!.Parent!.Elements().Last().Name.LocalName);
        while (m.File.History.Undoable.Count > 0) m.File.History.Undo();
        m.File.Dispose();
    }

    /// <summary>ETS has named the data of plug-ins after the device, or with a GUID. The file with the data has the same name.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Data_of_a_plugin_are_copied_and_those_of_the_first_device_stay(bool isGuid)
    {
        var m = Sample.Old(12);
        var devices = m.Project.DefaultInstallation.AllDevices;
        var d = devices.Of<Device>().First();
        var id = isGuid ? "5b3a0d0e-9b52-4b38-8f0e-0d8f3a1c2b11" : d.Id + "_Plugin";
        m.Container(d.Xml, "BinaryData").Add(new XElement(m.Ns + "BinaryData", new XAttribute("Id", id), new XAttribute("Name", "Plugin")));
        m.File.SetFile(m.File.BinaryFile(id), [1, 2, 3]);
        var copy = devices.Copy([d], 1).Single();
        var now = (string)copy.Xml.Descendants().Last(e => e.Name.LocalName == "BinaryData").Attribute("Id")!;
        Assert.NotEqual(id, now);
        Assert.Equal(isGuid, Guid.TryParse(now, out _));
        Assert.Equal([1, 2, 3], m.File.Archive.Read(m.File.BinaryFile(now))!);
        Assert.Empty(EtsHabits.Loose(m.File));
        copy.Edit("Delete", () => m.Remove([copy.Xml]));
        Assert.Null(m.File.Archive.Read(m.File.BinaryFile(now)));
        Assert.Equal([1, 2, 3], m.File.Archive.Read(m.File.BinaryFile(id))!);
        // Files that were made before this was right have two devices with the same data.
        copy = devices.Copy([d], 1).Single();
        copy.Xml.Descendants().Last(e => e.Name.LocalName == "BinaryData").SetAttributeValue("Id", id);
        copy.Edit("Delete", () => m.Remove([copy.Xml]));
        Assert.Equal([1, 2, 3], m.File.Archive.Read(m.File.BinaryFile(id))!);
        m.File.Dispose();
    }
}
