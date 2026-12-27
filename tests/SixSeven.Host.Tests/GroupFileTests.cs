using System.Text;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>Group addresses go into files and come back.</summary>
public sealed class GroupFileTests : IDisposable
{
    private readonly Model _model = Sample.Open();
    private readonly string _folder = Directory.CreateTempSubdirectory("six-groups-").FullName;
    private readonly string _before;

    public GroupFileTests() => _before = _model.File.Data.ToString();
    public void Dispose() { _model.File.Dispose(); Directory.Delete(_folder, true); }

    private Installation All => _model.Project.DefaultInstallation;
    private GroupAddress Group(string address) => All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.AddressString == address);
    private string At(string name) => Path.Combine(_folder, name);
    private GroupImport Import(string text, string name = "a.csv", Encoding? letters = null)
    {
        File.WriteAllText(At(name), text, letters ?? new UTF8Encoding(false));
        return new(GroupFile.Read(At(name)), All);
    }
    private void TakeBack()
    {
        Assert.Single(_model.File.History.Undoable);
        _model.File.History.Undo();
        Assert.Equal(_before, _model.File.Data.ToString());
    }

    [Theory]
    [InlineData("a.xml")]
    [InlineData("a.csv")]
    public void What_was_written_comes_back_the_same(string name)
    {
        var hall = Group("0/0/2");
        (hall.Name, hall.Description, hall.Unfiltered, hall.SecurityMode) = ("Hall; \"big\", Привет", "Two\nlines", true, SecurityMode.Off);
        GroupFile.Of(All).Save(At(name), GroupAddressStyle.ThreeLevel);
        var same = new GroupImport(GroupFile.Read(At(name)), All);
        Assert.Empty(same.Problems);
        Assert.All(same.Groups, g => Assert.Equal((GroupChange.Same, ""), (g.Change, g.What)));
        Assert.False(same.HasNewRanges || same.HasOldRanges);

        // Into a project without them.
        var wanted = GroupFile.Of(All);
        using var other = Sample.Open().File;
        var into = new Model(other).Project.DefaultInstallation;
        Workbench.Delete([.. into.GroupRanges.Of<GroupRange>()]);
        Assert.Equal(0, into.AllGroupAddresses.Count);
        new GroupImport(GroupFile.Read(At(name)), into).Do(false);
        var got = GroupFile.Of(into);
        Assert.Equal(wanted.Groups, got.Groups);
        Assert.Equal(wanted.Ranges, got.Ranges);
    }

    [Fact]
    public void The_xml_has_the_form_that_others_read()
    {
        GroupFile.Of(All).Save(At("a.xml"), GroupAddressStyle.ThreeLevel);
        var root = XDocument.Load(At("a.xml")).Root!;
        XNamespace ns = "http://knx.org/xml/ga-export/01";
        Assert.Equal(ns + "GroupAddress-Export", root.Name);
        var main = root.Elements(ns + "GroupRange").First();
        Assert.Equal(("Light", "1", "2047"), ((string?)main.Attribute("Name"), (string?)main.Attribute("RangeStart"), (string?)main.Attribute("RangeEnd")));
        var first = main.Element(ns + "GroupRange")!.Elements(ns + "GroupAddress").First();
        Assert.Equal(("Kitchen", "0/0/1", "DPST-1-1"), ((string?)first.Attribute("Name"), (string?)first.Attribute("Address"), (string?)first.Attribute("DPTs")));
    }

    [Fact]
    public void New_addresses_bring_their_groups_and_one_undo_takes_them_back()
    {
        var import = Import("\"Group name\"\t\"Address\"\t\"Central\"\t\"Unfiltered\"\t\"Description\"\t\"DatapointType\"\t\"Security\"\r\n"
            + "\"Blinds\"\t\"3/-/-\"\t\"\"\t\"\"\t\"\"\t\"\"\t\"Auto\"\r\n\"Move\"\t\"3/1/-\"\t\"\"\t\"\"\t\"\"\t\"\"\t\"Auto\"\r\n\"South\"\t\"3/1/7\"\t\"\"\t\"true\"\t\"Upstairs\"\t\"DPST-1-1\"\t\"On\"\r\n");
        Assert.Equal(GroupChange.New, Assert.Single(import.Groups).Change);
        Assert.Single(import.Do(true));
        var g = Group("3/1/7");
        Assert.Equal(("South", "Upstairs", "DPST-1-1", true, SecurityMode.On), (g.Name, g.Description, g.DatapointTypeObject.Id, g.Unfiltered, g.SecurityMode));
        Assert.Equal(("Move", "Blinds"), (g.Parent.Name, g.Parent.ParentRange.Name));
        TakeBack();
    }

    [Theory]
    [InlineData("Main,Middle,Sub,Address\nBlinds,,,3/-/-\n,Move,,3/1/-\n,,South,3/1/7\n")]
    [InlineData("Main;Middle;Sub;Main;Middle;Sub\nBlinds;;;3;;\n;Move;;3;1;\n;;South;3;1;7\n")]
    [InlineData("Group name;Main;Middle;Sub\nBlinds;3;;\nMove;3;1;\nSouth;3;1;7\n")]
    [InlineData("Gruppenname;Adresse\nBlinds;3/-/-\nMove;3/1/-\nSouth;3/1/7\n")]
    [InlineData("Blinds;3/-/-\nMove;3/1/-\nSouth;3/1/7")]
    public void Tables_have_several_forms(string text)
    {
        var import = Import(text);
        Assert.Empty(import.Problems);
        import.Do(true);
        var g = Group("3/1/7");
        Assert.Equal(("South", "Move", "Blinds"), (g.Name, g.Parent.Name, g.Parent.ParentRange.Name));
    }

    [Fact]
    public void What_is_there_changes_only_when_wanted_and_keeps_its_links()
    {
        const string text = "Group name;Address;Description;DatapointType\nCooking;0/0/1;;DPT-5\nHall;0/0/2;;\nNew one;0/0/9;;1.001\nAgain;0/0/9;;\nBad;0/0/999;;\n";
        var import = Import(text);
        Assert.Equal([GroupChange.Changed, GroupChange.Same, GroupChange.New, GroupChange.Refused], import.Groups.Select(g => g.Change));
        Assert.Contains("Name (current: “Kitchen”)", import.Groups[0].What);
        Assert.Contains("does not match the size of the linked objects", import.Groups[0].What);
        Assert.Contains("Line 6", Assert.Single(import.Problems));
        var links = Group("0/0/1").Connectors.Count;
        Assert.True(links > 0);
        import.Do(false);
        Assert.Equal("Kitchen", Group("0/0/1").Name);
        Assert.Equal("DPST-1-1", Group("0/0/9").DatapointTypeObject.Id);
        TakeBack();
        Import(text).Do(true);
        Assert.Equal(("Cooking", "DPST-1-1", links), (Group("0/0/1").Name, Group("0/0/1").DatapointTypeObject.Id, Group("0/0/1").Connectors.Count));
    }

    [Fact]
    public void Old_tables_with_western_letters_are_read()
    {
        Import("Küche – Süd;0/0/9\n", letters: System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1252)).Do(true);
        Assert.Equal("Küche – Süd", Group("0/0/9").Name);
    }

    [Theory]
    [InlineData("a.xml", "<Other/>", "not a group address export")]
    [InlineData("a.xml", "<GroupAddress-Export>", "not valid XML")]
    [InlineData("a.csv", "one;two\nthree;four", "no column with group addresses")]
    [InlineData("a.csv", "", "contains no group addresses")]
    [InlineData("a.csv", "\"open;0/0/1", "Closing quotation mark missing")]
    public void Other_files_are_refused(string name, string text, string why) => Assert.Contains(why, Assert.Throws<InvalidDataException>(() => Import(text, name)).Message);

    [Fact]
    public void Free_and_two_level_projects_keep_their_ranges()
    {
        foreach (var style in new[] { GroupAddressStyle.TwoLevel, GroupAddressStyle.Free })
        {
            using var file = Core.KnxProject.Open(Styled(style));
            var i = new Model(file).Project.DefaultInstallation;
            Assert.Equal(style, i.Parent.GroupAddressStyle);
            Workbench.Delete([.. i.GroupRanges.Of<GroupRange>()]);
            var text = style == GroupAddressStyle.Free
                ? "<GroupAddress-Export xmlns=\"http://knx.org/xml/ga-export/01\"><GroupRange Name=\"Outer\" RangeStart=\"100\" RangeEnd=\"900\"><GroupRange Name=\"Inner\" RangeStart=\"200\" RangeEnd=\"300\"><GroupAddress Name=\"Lamp\" Address=\"250\"/></GroupRange></GroupRange></GroupAddress-Export>"
                : "<GroupAddress-Export xmlns=\"http://knx.org/xml/ga-export/01\"><GroupRange Name=\"Inner\" RangeStart=\"2048\" RangeEnd=\"4095\"><GroupAddress Name=\"Lamp\" Address=\"1/250\"/></GroupRange></GroupAddress-Export>";
            File.WriteAllText(At("f.xml"), text);
            new GroupImport(GroupFile.Read(At("f.xml")), i).Do(true);
            var g = i.AllGroupAddresses.Of<GroupAddress>().Single();
            Assert.Equal((style, "Lamp", "Inner"), (style, g.Name, g.Parent.Name));
            GroupFile.Of(i).Save(At("g.xml"), style);
            Assert.Equal(GroupFile.Read(At("f.xml")).Ranges, GroupFile.Read(At("g.xml")).Ranges);
            GroupFile.Of(i).Save(At("g.csv"), style);
            Assert.Equal(g.Address, Assert.Single(GroupFile.Read(At("g.csv")).Groups).Address);
        }
    }

    /// <summary>The sample with another form of group addresses.</summary>
    private static MemoryStream Styled(GroupAddressStyle style)
    {
        var to = new MemoryStream();
        Sample.Zip().CopyTo(to);
        using (var zip = new System.IO.Compression.ZipArchive(to, System.IO.Compression.ZipArchiveMode.Update, true))
        {
            var entry = zip.Entries.Single(e => e.Name.Equals("project.xml", StringComparison.OrdinalIgnoreCase));
            var (name, text) = (entry.FullName, "");
            using (var r = new StreamReader(entry.Open())) text = r.ReadToEnd();
            entry.Delete();
            using var w = new StreamWriter(zip.CreateEntry(name).Open());
            w.Write(text.Replace("ThreeLevel", $"{style}", StringComparison.Ordinal));
        }
        to.Position = 0;
        return to;
    }

    [Fact]
    public void Thousands_of_addresses_come_in_soon()
    {
        var time = System.Diagnostics.Stopwatch.StartNew();
        Import(string.Join('\n', Enumerable.Range(0, 10000).Select(n => $"Lamp {n};{5 + n / 2048}/{n / 256 % 8}/{n % 256}"))).Do(true);
        Assert.Equal(10003, All.AllGroupAddresses.Count);
        Assert.Equal("Lamp 9999", Group("9/7/15").Name);
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(8), $"{time.Elapsed}");
    }
}
