using System.Xml.Linq;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Sdk.Tests;
using DraftCopy = SixSeven.Core.Sessions.DraftCopy;

namespace SixSeven.Host.Tests;

/// <summary>A project is split, both files are worked on, and the work is brought together again.</summary>
public sealed class ProjectMergeTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("six-split-").FullName;
    private ProjectWorkspace _master = ProjectWorkspace.Of(Sample.Open());
    private readonly List<ProjectWorkspace> _open = [];

    public void Dispose()
    {
        _master.File.Dispose();
        foreach (var m in _open) m.File.Dispose();
        Directory.Delete(_folder, true);
    }

    private static T Thing<T>(ProjectWorkspace m, string id) where T : DomObject => (T)m.Find("P-0001-0_" + id)!;
    private static Device Device(ProjectWorkspace m, int n) => Thing<Device>(m, $"DI-{n}");
    private static GroupAddress Group(ProjectWorkspace m, int n) => Thing<GroupAddress>(m, $"GA-{n}");
    private static ComObjectInstanceRef Object(Device d) => d.ComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();

    /// <summary>Splits the project, and opens what has come out.</summary>
    private ProjectWorkspace Split(params string[] parts)
    {
        var path = Path.Combine(_folder, $"split{_open.Count}.knxproj");
        ProjectSplit.Make(_master, [.. parts.Select(p => _master.Find("P-0001-0_" + p)!)], $"Sample ({_open.Count + 1})", path);
        var m = new ProjectWorkspace(KnxProject.Open(path));
        _open.Add(m);
        return m;
    }

    private ProjectMerge Merge(ProjectWorkspace split)
    {
        var path = Path.Combine(_folder, "back.knxproj");
        split.File.Archive.Save(path, false);
        return new(_master, KnxProject.Open(path));
    }

    /// <summary>Saves a project and opens it again. Then nobody knows any more what was in it before.</summary>
    private ProjectWorkspace Reopen(ProjectWorkspace m)
    {
        var path = Path.Combine(_folder, $"again{_open.Count}.knxproj");
        m.File.Archive.Save(path, false);
        _open.Add(m);
        return new(KnxProject.Open(path));
    }

    private static string Text(ProjectWorkspace m) => string.Join("\n", m.File.Data.DescendantsAndSelf().Select(e => $"{e.Name.LocalName} {string.Join(' ', e.Attributes().Where(a => a.Name.LocalName is not "LastModified").OrderBy(a => a.Name.LocalName, StringComparer.Ordinal))}"));

    [Fact]
    public void A_split_project_has_everything_and_a_note()
    {
        _master.File.Password = "secret";
        var before = Text(_master);
        var path = Path.Combine(_folder, "split.knxproj");
        Assert.True(ProjectSplit.CanSplit(_master, [Thing<Line>(_master, "L-1")]));
        Assert.False(ProjectSplit.CanSplit(_master, [Thing<Line>(_master, "L-1"), Thing<BuildingPart>(_master, "BP-2")]));
        Assert.False(ProjectSplit.CanSplit(_master, [Group(_master, 1)]));
        ProjectSplit.Make(_master, [Thing<Line>(_master, "L-1")], "Sample (1)", path);
        Assert.False(ProjectSplit.IsSplit(_master.File));
        Assert.Equal("Sample", _master.File.Name);
        Assert.Throws<PasswordException>(() => KnxProject.Open(path));
        using var file = KnxProject.Open(path, "secret");
        var split = new ProjectWorkspace(file);
        Assert.Equal(before, Text(split));
        Assert.Equal("Sample (1)", file.Name);
        var note = ProjectSplit.NoteOf(file)!;
        Assert.Equal(("Sample", "Line 1.1 Living"), (note.Master, note.PartNames));
        Assert.Equal(["P-0001-0_L-1"], note.Parts);
        Assert.Equal(file.Data.Descendants().Count(), note.Before().Descendants().Count());
        // It cannot be split again, and nothing can be merged into it.
        Assert.False(ProjectSplit.CanSplit(split, [Thing<Line>(split, "L-1")]));
        Assert.Throws<ValueException>(() => new ProjectMerge(split, _master.File));
        Assert.Empty(new ProjectMerge(_master, file).Items);
    }

    [Fact]
    public void Work_of_both_comes_together()
    {
        var split = Split("L-1");
        // The one in the split project adds a light with an address of its own, the other one a blind.
        var added = split.Project.DefaultInstallation.AllDevices.Copy([Device(split, 1)], 1).Single();
        added.Name = "Lamp";
        var light = Thing<GroupRange>(split, "GR-2").GroupAddresses.Add("Lamp", 1).Single();
        Object(added).Link(light);
        Device(split, 2).Name = "Renamed there";
        Thing<BuildingPart>(split, "BP-2").Link(added);
        var blind = Thing<GroupRange>(_master, "GR-2").GroupAddresses.Add("Blind", 1).Single();
        var other = _master.Project.DefaultInstallation.AllDevices.Copy([Device(_master, 1)], 1).Single();
        other.Name = "Blind drive";
        Object(other).Link(blind);
        Device(_master, 2).Description = "Seen here";
        Assert.Equal(light.Address, blind.Address);
        Assert.Equal((string?)light.Element().Attribute("Id"), (string?)blind.Element().Attribute("Id"));
        var before = Text(_master);

        var merge = Merge(split);
        Assert.Equal([("Device 1.1.2 Renamed there", MergeKind.Changed, false, true), ("Device 1.1.3 Lamp", MergeKind.New, false, true), ("Room Kitchen", MergeKind.Changed, false, false), ("Group address 0/0/3 Lamp", MergeKind.New, true, false)],
            merge.Items.Select(i => (i.Name, i.Kind, i.IsConflict, i.IsInPart == true)).OrderBy(i => i.Name.StartsWith("Group", StringComparison.Ordinal) ? 3 : i.Name.StartsWith("Building", StringComparison.Ordinal) ? 2 : 1).ThenBy(i => i.Name, StringComparer.Ordinal));
        Assert.All(merge.Items, i => Assert.Equal(MergeTake.Theirs, i.Take));
        Assert.Contains(merge.Items, i => i.Details.Contains("Name = Renamed there") && i.Here == "Changed too");
        Assert.Contains(merge.Items, i => i.Here == "The address belongs to “Blind” here");
        var words = merge.Do();
        Assert.Equal(2, words.Count(w => w.Contains("is in use here", StringComparison.Ordinal)));

        var devices = _master.Project.DefaultInstallation.AllDevices.Of<Device>().ToDictionary(d => d.Name ?? "");
        Assert.Equal(4, devices.Count);
        Assert.Equal("Seen here", devices["Renamed there"].Description);
        Assert.Equal(("1.1.3", "1.1.4"), (devices["Blind drive"].IndividualAddressString, devices["Lamp"].IndividualAddressString));
        string Linked(string device) => string.Join(", ", Object(devices[device]).Links.Select(l => (string?)_master.File.Find(l)?.Attribute("Name")));
        Assert.EndsWith("Lamp", Linked("Lamp"), StringComparison.Ordinal);
        Assert.EndsWith("Blind", Linked("Blind drive"), StringComparison.Ordinal);
        Assert.Contains(devices["Lamp"], Thing<BuildingPart>(_master, "BP-2").Devices);
        Assert.Equal(_master.File.Data.Descendants().Count(e => e.Attribute("Puid") != null), _master.File.Data.Descendants().Select(e => (string?)e.Attribute("Puid")).OfType<string>().Distinct().Count());
        Assert.Equal(_master.File.Data.Descendants().Count(e => e.Attribute("Id") != null), _master.File.Data.Descendants().Select(e => (string?)e.Attribute("Id")).OfType<string>().Distinct().Count());

        // Once more has nothing new: what was taken is known by its new names. Only the addresses are not the same.
        var again = Merge(split);
        Assert.DoesNotContain(again.Items, i => i.Kind is MergeKind.New or MergeKind.Gone);
        Assert.All(again.Items, i => Assert.StartsWith("Address = ", Assert.Single(i.Details), StringComparison.Ordinal));

        _master.File.History.Undo();
        Assert.Equal(before, Text(_master));
        Assert.Equal(4, Merge(split).Items.Count);
    }

    /// <summary>The tunnels of a device have addresses in its line, as the devices have. After a merge none of them is there twice.</summary>
    [Fact]
    public void The_tunnels_of_a_device_get_free_addresses_as_the_device_does()
    {
        var split = Split("L-1");
        // There an interface comes in with two tunnels, and an old device gets a tunnel.
        var added = split.Project.DefaultInstallation.AllDevices.Copy([Device(split, 1)], 1).Single();
        added.Name = "Interface";
        added.AdditionalAddresses.Add([4, 11]);
        Device(split, 2).AdditionalAddresses.Add([12]);
        // Here three devices take the address of the interface and those of two of the tunnels meanwhile.
        var here = _master.Project.DefaultInstallation.AllDevices.Copy([Device(_master, 1)], 3).ToList();
        here[1].Address = 11;
        here[2].Address = 12;
        Assert.Equal(("1.1.3", "1.1.3"), (added.IndividualAddressString, here[0].IndividualAddressString));

        var words = Merge(split).Do();
        var devices = _master.Project.DefaultInstallation.AllDevices.Of<Device>().ToList();
        static string Told(Device d) => $"{d.IndividualAddressString}: {string.Join(" ", d.AdditionalAddresses)}";
        // The interface goes past its own first tunnel. A tunnel whose address a device has here gets the next free one.
        Assert.Equal("1.1.5: 4 13", Told(devices.Single(d => d.Name == "Interface")));
        Assert.Equal("1.1.2: 14", Told(Device(_master, 2)));
        Assert.Equal(3, words.Count(w => w.Contains("is in use here", StringComparison.Ordinal)));
        Assert.Contains(words, w => w.Contains("tunnel 1.1.11", StringComparison.Ordinal) && w.EndsWith("so it is 1.1.13 now.", StringComparison.Ordinal));
        var all = devices.SelectMany(d => d.AdditionalAddresses.Select(a => (int)a).Append(d.Address ?? 0)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void The_same_changed_twice_is_a_conflict()
    {
        var split = Split("BP-2");
        // The device in the room belongs to the part, the other one does not.
        foreach (var (m, name) in new[] { (split, "there"), (_master, "here") }) for (var n = 1; n < 3; n++) (Device(m, n).Name, Device(m, n).Comment) = (name, $"from {name}");
        Device(split, 1).Description = "only there";
        Device(split, 2).Description = "only there";
        var merge = Merge(split);
        Assert.Equal([(true, true, MergeTake.Theirs), (true, false, MergeTake.Ours)], merge.Items.Select(i => (i.IsConflict, i.IsInPart == true, i.Take)));
        Assert.Contains("Name = there (here: Name = here)", merge.Items[0].Details);
        Assert.Contains("Description = only there", merge.Items[0].Details);
        merge.Do();
        Assert.Equal(("there", "from there", "only there"), (Device(_master, 1).Name, Device(_master, 1).Comment, Device(_master, 1).Description));
        Assert.Equal(("here", "from here", "only there"), (Device(_master, 2).Name, Device(_master, 2).Comment, Device(_master, 2).Description));

        _master.File.History.Undo();
        merge = Merge(split);
        foreach (var i in merge.Items) i.Take = MergeTake.Nothing;
        merge.Do();
        Assert.True(string.IsNullOrEmpty(Device(_master, 1).Description));
        Assert.Equal("here", Device(_master, 1).Name);
    }

    [Fact]
    public void What_was_deleted_goes_or_comes_back()
    {
        var split = Split("L-1");
        split.Remove([Device(split, 2).Element(), Group(split, 2).Element()]);
        Device(split, 1).Name = "Still wanted";
        _master.Remove([Device(_master, 1).Element()]);
        Object(Device(_master, 2)).Link(Group(_master, 1));
        var merge = Merge(split);
        Assert.Equal([("Device 1.1.1 Still wanted", MergeKind.Back, "Deleted here"), ("Device 1.1.2 Two channels", MergeKind.Gone, "Changed here"), ("Group address 0/0/2 Hall", MergeKind.Gone, "")], merge.Items.Select(i => (i.Name, i.Kind, i.Here)));
        Assert.Equal([MergeTake.Theirs, MergeTake.Theirs, MergeTake.Theirs], merge.Items.Select(i => i.Take));
        merge.Items[1].Take = MergeTake.Nothing;
        merge.Do();
        Assert.Equal(["Still wanted", "Two channels"], _master.Project.DefaultInstallation.AllDevices.Of<Device>().Select(d => d.Name));
        // The group address that it was linked with is gone.
        Assert.Equal(["GA-1"], Object(Device(_master, 2)).Links.Select(l => l[(l.IndexOf('_') + 1)..]));
        Assert.Equal(2, Object(Device(_master, 1)).Links.Count);
    }

    /// <summary>The last device is deleted. The next time that the project is open another one is added, which gets its identifier.</summary>
    [Fact]
    public void An_identifier_that_is_used_again_is_another_thing()
    {
        Device(_master, 2).Element().SetAttributeValue("ParametersLoaded", "true");
        var split = Split("L-1");
        ProjectWorkspace Other(ProjectWorkspace m, string name)
        {
            m.Remove([Device(m, 2).Element()]);
            m = Reopen(m);
            m.Project.DefaultInstallation.AllDevices.Copy([Device(m, 1)], 1).Single().Name = name;
            Assert.Equal(name, Device(m, 2).Name);
            return m;
        }
        (split, _master) = (Other(split, "Other there"), Other(_master, "Other here"));
        _open.Add(split);
        var merge = Merge(split);
        // Copies of a device are in its room.
        Assert.Equal([("Device 1.1.2 Other there", MergeKind.New), ("Room Kitchen", MergeKind.Changed)], merge.Items.Select(i => (i.Name, i.Kind)));
        Assert.Contains("so it is Device 1.1.3 Other there now", Assert.Single(merge.Do()));
        Assert.Equal(["", "Other here", "Other there"], _master.Project.DefaultInstallation.AllDevices.Of<Device>().Select(d => d.Name ?? "").Order(StringComparer.Ordinal));
        Assert.Equal(3, Thing<BuildingPart>(_master, "BP-2").Devices.Of<Device>().Count());
    }

    [Fact]
    public void A_line_with_all_in_it_is_one_entry()
    {
        var split = Split("A-1");
        var line = Thing<Area>(split, "A-1").Lines.Copy([Thing<Line>(split, "L-1")], 1).Single();
        line.Name = "Roof";
        _master.Remove([Thing<Line>(_master, "L-1").Element()]);
        var merge = Merge(split);
        var item = Assert.Single(merge.Items);
        Assert.Equal(("Line 1.2 Roof", "New", "With 2 devices"), (item.Name, item.What, item.Summary));
        merge.Do();
        Assert.Equal(["1.2.1", "1.2.2"], _master.Project.DefaultInstallation.AllDevices.Of<Device>().Select(d => d.IndividualAddressString));

        // Now the split project has deleted a line in which the master has something new.
        var second = Split("A-1");
        var roof = _master.File.Data.Descendants().First(e => e.Name.LocalName == "Line");
        second.Remove([second.File.Data.Descendants().First(e => e.Name.LocalName == "Line")]);
        _master.Project.DefaultInstallation.AllDevices.Copy([.. _master.Project.DefaultInstallation.AllDevices.Of<Device>().Take(1)], 1);
        merge = Merge(second);
        item = Assert.Single(merge.Items);
        Assert.Equal((MergeKind.Gone, true), (item.Kind, item.IsConflict));
        Assert.Contains(merge.Do(), w => w.Contains("stays, because something else is in it", StringComparison.Ordinal));
        Assert.Equal("Roof", (string?)roof.Attribute("Name"));
        Assert.Single(_master.Project.DefaultInstallation.AllDevices.Of<Device>());
    }

    [Fact]
    public void Parameters_and_what_is_loaded_go_together()
    {
        void Mark(Device d, string when) { foreach (var a in new[] { "ParametersLoaded", "CommunicationPartLoaded", "IndividualAddressLoaded" }) d.Element().SetAttributeValue(a, "true"); d.Element().SetAttributeValue("LastDownload", when); }
        void Set(ProjectWorkspace m, int device, string parameter, string value) => m.File.Configuration(Device(m, device).Element())!.Set([KeyValuePair.Create($"M-00FA_A-0001-10-ABCD_{parameter}", value)]);
        string Marks(int device) => string.Join(",", Device(_master, device).Element().Attributes().Where(a => a.Name.LocalName.EndsWith("Loaded", StringComparison.Ordinal)).Select(a => a.Name.LocalName[..^6]).Order(StringComparer.Ordinal));
        Mark(Device(_master, 1), "2026-01-01T00:00:00Z");
        Mark(Device(_master, 2), "2026-01-01T00:00:00Z");
        var split = Split("L-1");
        // One is set and loaded there, and has another link here. The other one is only set there.
        Set(split, 1, "P-1_R-1", "2");
        Mark(Device(split, 1), "2026-02-01T00:00:00Z");
        Set(split, 2, "P-2_R-2", "33");
        Object(Device(_master, 1)).Unlink(Group(_master, 3));
        var merge = Merge(split);
        Assert.Equal([false, false], merge.Items.Select(i => i.IsConflict));
        Assert.Equal(["Channels = two", "Loaded into the device"], merge.Items[0].Details);
        merge.Do();
        Assert.Equal("2", _master.File.Configuration(Device(_master, 1).Element())!.Values()["M-00FA_A-0001-10-ABCD_P-1_R-1"]);
        Assert.Equal(2, Device(_master, 1).ComObjectInstanceRefs.Of<ComObjectInstanceRef>().Count());
        Assert.Equal("2026-02-01T00:00:00Z", (string?)Device(_master, 1).Element().Attribute("LastDownload"));
        Assert.Equal(("IndividualAddress,Parameters", "CommunicationPart,IndividualAddress"), (Marks(1), Marks(2)));
        Assert.Contains("CH-2", Device(_master, 1).Element().ToString());
    }

    /// <summary>The parameters of a device tell which group objects it has, and these are loaded with the links.</summary>
    [Fact]
    public void Parameters_with_other_group_objects_take_the_mark_of_the_links_off()
    {
        var device = Device(_master, 2).Element();
        foreach (var a in new[] { "ParametersLoaded", "CommunicationPartLoaded" }) device.SetAttributeValue(a, "true");
        var split = Split("L-1");
        split.File.Configuration(Device(split, 2).Element())!.Set([KeyValuePair.Create("M-00FA_A-0001-10-ABCD_P-1_R-1", "1")]);
        Merge(split).Do();
        // One channel is what the program has by itself, so nothing is written for it.
        Assert.Empty(_master.File.Configuration(device)!.Values());
        Assert.Equal((null, null), ((string?)device.Attribute("ParametersLoaded"), (string?)device.Attribute("CommunicationPartLoaded")));
    }

    /// <summary>The settings of two programs cannot be mixed, so such a device is taken as a whole or not at all.</summary>
    [Fact]
    public void Another_program_is_taken_as_a_whole()
    {
        var split = Split("L-1");
        using (var db = ProductDatabase.Open(ProgramUpdateTests.Database(_folder)))
        {
            var update = new ProgramUpdate(split);
            foreach (var n in new[] { 1, 2 }) update.Do([Device(split, n)], update.Choices(Device(split, n), db.Entries().ToList()).Single().Entry);
        }
        _master.File.Configuration(Device(_master, 2).Element())!.Set([KeyValuePair.Create("M-00FA_A-0001-10-ABCD_P-2_R-2", "44")]);
        Assert.Null(_master.File.FindProduct(ProgramUpdateTests.New));
        var merge = Merge(split);
        Assert.Equal([(false, 2), (true, 2)], merge.Items.Select(i => (i.IsConflict, i.Choices.Count)));
        Assert.Equal("Changed too, with another program", merge.Items[1].Here);
        merge.Do();
        Assert.NotNull(_master.File.FindProduct(ProgramUpdateTests.New));
        Assert.All(new[] { 1, 2 }, n => Assert.Equal(ProgramUpdateTests.New, Device(_master, n).Hardware2Program.ApplicationProgram.Id));
        Assert.DoesNotContain("ABCD", string.Join(" ", _master.File.Data.Descendants().Where(e => e.Name.LocalName is "ParameterInstanceRef").Select(e => (string?)e.Attribute("RefId"))));
        Assert.Equal(1, Device(_master, 2).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Sum(o => o.Links.Count));

        // Kept, it stays as it is here.
        _master.File.History.Undo();
        merge = Merge(split);
        merge.Items[1].Take = MergeTake.Nothing;
        merge.Do();
        Assert.Equal("44", _master.File.Configuration(Device(_master, 2).Element())!.Values()["M-00FA_A-0001-10-ABCD_P-2_R-2"]);
    }

    [Fact]
    public void A_new_address_that_is_taken_here_can_be_the_one_that_is_here()
    {
        var split = Split("L-1");
        Object(Device(split, 1)).Link(Thing<GroupRange>(split, "GR-2").GroupAddresses.Add("Stairs", 1).Single());
        // The same name and address is the same thing, and nobody needs to be asked.
        Object(Device(split, 2)).Link(Thing<GroupRange>(split, "GR-4").GroupAddresses.Add("All off", 1).Single());
        var stairs = Thing<GroupRange>(_master, "GR-2").GroupAddresses.Add("Staircase", 1).Single();
        var off = Thing<GroupRange>(_master, "GR-4").GroupAddresses.Add("All off", 1).Single();
        var merge = Merge(split);
        var item = Assert.Single(merge.Items, i => i.Kind == MergeKind.New);
        Assert.Equal(3, item.Choices.Count);
        item.Take = MergeTake.Ours;
        Assert.Empty(merge.Do());
        Assert.Contains(stairs, Object(Device(_master, 1)).Connectors.Of<Connector>().Select(c => c.GroupAddress));
        Assert.Contains(off, Object(Device(_master, 2)).Connectors.Of<Connector>().Select(c => c.GroupAddress));
        Assert.Equal(5, _master.File.Data.Descendants().Count(e => e.Name.LocalName == "GroupAddress"));

        // Left out, the link goes too.
        _master.File.History.Undo();
        merge = Merge(split);
        merge.Items.Single(i => i.Kind == MergeKind.New).Take = MergeTake.Nothing;
        Assert.Contains(merge.Do(), w => w.StartsWith("1 link", StringComparison.Ordinal));
        Assert.Equal(2, Object(Device(_master, 1)).Links.Count);
    }

    [Fact]
    public void A_copy_without_a_note_takes_nothing_by_itself()
    {
        var path = Path.Combine(_folder, "copy.knxproj");
        _master.File.Archive.Save(path, false);
        var copy = new ProjectWorkspace(KnxProject.Open(path));
        _open.Add(copy);
        Device(copy, 1).Name = "Other";
        copy.Remove([Device(copy, 2).Element()]);
        var merge = Merge(copy);
        Assert.Null(merge.Note);
        Assert.Equal([(MergeKind.Changed, MergeTake.Nothing), (MergeKind.Gone, MergeTake.Nothing)], merge.Items.Select(i => (i.Kind, i.Take)));
        merge.Items[0].Take = MergeTake.Theirs;
        merge.Do();
        Assert.Equal(["Other", "Two channels"], _master.Project.DefaultInstallation.AllDevices.Of<Device>().Select(d => d.Name));
    }

    /// <summary>Files that were made before copies got data of their own have two devices with the same data. One of them must not take them from the other.</summary>
    [Fact]
    public void Data_that_two_devices_have_stay_when_one_gives_them_up()
    {
        const string id = "5b3a0d0e-9b52-4b38-8f0e-0d8f3a1c2b11";
        foreach (var n in new[] { 1, 2 }) _master.Container(Device(_master, n).Element(), "BinaryData").Add(new XElement(_master.Ns + "BinaryData", new XAttribute("Id", id), new XAttribute("Name", "Plugin")));
        _master.File.SetFile(_master.File.BinaryFile(id), [1, 2, 3]);
        var split = Split("L-1");
        List<XElement> In(ProjectWorkspace m) => [.. m.File.Data.Descendants().Where(e => e.Name.LocalName == "BinaryData" && (string?)e.Attribute("Id") == id)];
        for (var left = 1; left >= 0; left--)
        {
            split.Edit("Remove", () => split.Remove([In(split)[^1]]));
            Assert.Empty(Merge(split).Do());
            Assert.Equal(left, In(_master).Count);
            Assert.Equal(left > 0, _master.File.Archive.Has(_master.File.BinaryFile(id)));
        }
    }

    // ------------------------------------------------------------ drafts

    /// <summary>A copy of the project as it is now, to be worked on, and what compares it with the project.</summary>
    /// <remarks>The core gives the draft as it was after some of its steps. Here each look counts as one more step, and what it has seen is kept.</remarks>
    private (ProjectWorkspace Draft, Func<ProjectMerge> Look) Draft()
    {
        var seen = new List<ProjectWorkspace>();
        KnxProject Copy(ProjectWorkspace m)
        {
            var file = new MemoryStream();
            m.File.Archive.Save(file, System.IO.Compression.CompressionLevel.Fastest);
            file.Position = 0;
            return KnxProject.Open(file);
        }
        var before = new ProjectWorkspace(Copy(_master));
        var draft = new ProjectWorkspace(Copy(_master));
        _open.AddRange([before, draft]);
        Core.Sessions.Draft made = new(1, "house", 1, 2, "Claude", "agent", "Blinds on the first floor", DateTime.Now) { Words = "All blinds are in." };
        return (draft, () =>
        {
            seen.Add(new(Copy(draft)));
            _open.Add(seen[^1]);
            return new(_master, new DraftCopy(made, Copy(before), Copy(draft), seen.Count - 1) { Then = [.. ProjectMerge.StepsTaken(_master.File, made).Select(n => Copy(seen[(int)n]))] });
        });
    }

    private Device[] Devices => [.. _master.Project.DefaultInstallation.AllDevices.Of<Device>()];
    private string Names => string.Join(", ", Devices.Select(d => $"{d.IndividualAddressString} {d.Name}".Trim()).Order(StringComparer.Ordinal));
    private Device Named(string name) => Devices.Single(d => d.Name == name);
    private string? OwnNotes => string.Join(" ", _master.File.Information.Descendants().Where(AppData.IsNote).Select(e => (string?)e.Attribute("Name")));

    [Fact]
    public void A_draft_is_taken_over_as_one_step_with_what_the_project_says_of_itself()
    {
        var (draft, look) = Draft();
        Assert.Empty(look().Items);
        var blind = draft.Project.DefaultInstallation.AllDevices.Copy([Device(draft, 1)], 1).Single();
        blind.Name = "Blind drive";
        Object(blind).Link(Thing<GroupRange>(draft, "GR-2").GroupAddresses.Add("Blind", 1).Single());
        draft.Project.Name = "Sample with blinds";
        draft.Project.Comment = "Made by an agent";
        draft.Project.ToDoItems.Add("Ask for the length of the cables", blind.Id, Knx.Ets.Common.Types.Enumerations.ToDoItemStatus.Open);
        draft.Project.Tags.Add("Blinds", System.Drawing.Color.Red);
        var note = Path.Combine(_folder, "blinds.txt");
        File.WriteAllText(note, "Up and down");
        draft.Project.UserFiles.Add(note);
        // Meanwhile the user has gone on, and has used the same identifiers and numbers.
        Device(_master, 2).Description = "Seen here";
        var lamp = _master.Project.DefaultInstallation.AllDevices.Copy([Device(_master, 1)], 1).Single();
        lamp.Name = "Lamp";
        Thing<GroupRange>(_master, "GR-2").GroupAddresses.Add("Lamp", 1);
        Assert.Equal(lamp.Id, blind.Id);
        var (text, steps) = (Text(_master) + _master.File.Information, _master.File.History.Undoable.Count);

        var merge = look();
        Assert.Equal("Accept “Blinds on the first floor” of Claude", merge.Step);
        Assert.EndsWith("All blinds are in.", merge.About, StringComparison.Ordinal);
        Assert.Equal([MergeKind.Changed, MergeKind.New, MergeKind.Changed, MergeKind.New], merge.Items.Select(i => i.Kind));
        Assert.Equal(["Project", "Device 1.1.3 Blind drive", "Room Kitchen", "Group address 0/0/3 Blind"], merge.Items.Select(i => i.Name));
        Assert.All(merge.Items, i => Assert.Equal((MergeTake.Theirs, null), (i.Take, i.IsInPart)));
        Assert.Contains(merge.Items[0].Details, d => d.Contains("Sample with blinds", StringComparison.Ordinal));
        Assert.Contains(merge.Items[0].Details, d => d.Contains("Ask for the length", StringComparison.Ordinal));
        Assert.Equal("all 4 changes.", merge.Told);
        Assert.Equal(2, merge.Do(true).Count);
        Assert.Equal(steps + 1, _master.File.History.Undoable.Count);

        Assert.Equal(("Sample with blinds", "Made by an agent"), (_master.Project.Name, _master.Project.Comment));
        Assert.Equal("1.1.1, 1.1.2 Two channels, 1.1.3 Lamp, 1.1.4 Blind drive", Names);
        Assert.Equal("Seen here", Named("Two channels").Description);
        // What was said of a new device is said of it here too, although it is called something else.
        Assert.Equal(Named("Blind drive").Id, Assert.Single(_master.Project.ToDoItems.Of<ToDoItem>()).ObjectPath);
        Assert.Equal("Blinds", Assert.Single(_master.Project.Tags.Of<Tag>()).Label);
        Assert.Equal("Up and down", System.Text.Encoding.UTF8.GetString(_master.File.Archive.Read($"{_master.File.Id}/UserFiles/blinds.txt")!));
        Assert.Equal("", OwnNotes);
        Assert.Equal(17, (int?)_master.File.Information.Attribute("ProjectNumber") ?? 17);
        _master.File.History.Undo();
        Assert.Equal(text, Text(_master) + _master.File.Information);
    }

    [Fact]
    public void What_was_changed_here_too_stays_when_a_draft_is_taken_over()
    {
        var (draft, look) = Draft();
        foreach (var (m, name) in new[] { (draft, "there"), (_master, "here") }) (Device(m, 1).Name, m.Project.Comment) = (name, name);
        Device(draft, 1).Description = "only there";
        draft.Project.ContractNumber = "only there";
        draft.Remove([Device(draft, 2).Element()]);
        Device(_master, 2).Description = "Still in use";

        var merge = look();
        Assert.Equal([("Project", MergeTake.Ours), ("Device 1.1.1 there", MergeTake.Ours), ("Device 1.1.2 Two channels", MergeTake.Nothing)], merge.Items.Select(i => (i.Name, i.Take)));
        Assert.All(merge.Items, i => Assert.True(i.IsConflict));
        Assert.Equal("2 of 3 changes. Not taken: Device 1.1.2 Two channels (deleted). Taken only as far as the project had not been changed there too: Project, Device 1.1.1 there.", merge.Told);
        merge.Do(true);
        Assert.Equal(("here", "only there"), (Device(_master, 1).Name, Device(_master, 1).Description));
        Assert.Equal(("here", "only there"), (_master.Project.Comment, _master.Project.ContractNumber));
        Assert.Equal(2, Devices.Length);

        _master.File.History.Undo();
        merge = look();
        foreach (var i in merge.Items) i.Take = MergeTake.Theirs;
        merge.Do(true);
        Assert.Equal(("there", "there"), (Assert.Single(Devices).Name, _master.Project.Comment));
    }

    /// <summary>A part of it is taken, the work in the draft goes on, and nothing comes twice.</summary>
    [Fact]
    public void More_of_a_draft_can_be_taken_over_later()
    {
        var (draft, look) = Draft();
        Device Make(string name)
        {
            var made = draft.Project.DefaultInstallation.AllDevices.Copy([Device(draft, 1)], 1).Single();
            made.Name = name;
            return made;
        }
        var (first, second) = (Make("First"), Make("Second"));
        // What is new here gets the names that those have there.
        _master.Project.DefaultInstallation.AllDevices.Copy([Device(_master, 1)], 1).Single().Name = "Own";
        var merge = look();
        merge.Items.Single(i => i.Name.EndsWith("Second", StringComparison.Ordinal)).Take = MergeTake.Nothing;
        Assert.StartsWith("2 of 3 changes. Not taken: Device 1.1.4 Second (new).", merge.Told, StringComparison.Ordinal);
        merge.Do();
        Assert.Equal("1.1.1, 1.1.2 Two channels, 1.1.3 Own, 1.1.4 First", Names);
        Assert.NotEqual("", OwnNotes);

        // Nothing of that is different until somebody changes it again. What was left out is still offered, and that it is in the room.
        Assert.Equal(["Device 1.1.4 Second", "Room Kitchen"], look().Items.Select(i => i.Name));
        first.Description = "Better";
        merge = look();
        Assert.Equal([("Device 1.1.3 First", MergeKind.Changed, false), ("Device 1.1.4 Second", MergeKind.New, false), ("Room Kitchen", MergeKind.Changed, false)], merge.Items.Select(i => (i.Name, i.Kind, i.IsConflict)));
        merge.Do(true);
        Assert.Equal("1.1.1, 1.1.2 Two channels, 1.1.3 Own, 1.1.4 First, 1.1.5 Second", Names);
        Assert.Equal("Better", Named("First").Description);
        Assert.Equal("", OwnNotes);
        Assert.Equal(5, Thing<BuildingPart>(_master, "BP-2").Devices.Of<Device>().Count() + 1);
    }

    /// <summary>What was taken over is not changed here, although it is not as it was at the beginning. Only what somebody does to it here afterwards goes against the draft.</summary>
    [Fact]
    public void What_was_taken_and_has_changed_again_is_no_conflict()
    {
        var (draft, look) = Draft();
        foreach (var n in new[] { 1, 2 }) Device(draft, n).Name = $"Name {n}";
        var blind = Thing<GroupRange>(draft, "GR-2").GroupAddresses.Add("Blind", 1).Single();
        draft.Project.Comment = "One";
        look().Do();
        Assert.Empty(look().Items);
        Assert.Equal(("Name 1", "Name 2", "One"), (Device(_master, 1).Name, Device(_master, 2).Name, _master.Project.Comment));

        // More of the same, and here somebody has changed one of them.
        foreach (var n in new[] { 1, 2 }) Device(draft, n).Name = $"Name {n} again";
        blind.Name = "Blind in the hall";
        draft.Project.Comment = "Two";
        Device(_master, 2).Name = "Here";
        var merge = look();
        Assert.Equal([("Project", false), ("Device 1.1.1 Name 1 again", false), ("Device 1.1.2 Name 2 again", true), ("Group address 0/0/3 Blind in the hall", false)], merge.Items.Select(i => (i.Name, i.IsConflict)));
        merge.Items[1].Take = MergeTake.Nothing;
        merge.Do();
        Assert.Equal(("Name 1", "Here", "Two", 4), (Device(_master, 1).Name, Device(_master, 2).Name, _master.Project.Comment, _master.File.Data.Descendants().Count(e => e.Name.LocalName == "GroupAddress")));

        // What is gone there now goes here too, and what was left out comes again.
        draft.Remove([blind.Element()]);
        merge = look();
        Assert.Equal([("Device 1.1.1 Name 1 again", MergeKind.Changed), ("Group address 0/0/3 Blind in the hall", MergeKind.Gone)], merge.Items.Select(i => (i.Name, i.Kind)));
        merge.Do(true);
        Assert.Equal(("Name 1 again", 3, ""), (Device(_master, 1).Name, _master.File.Data.Descendants().Count(e => e.Name.LocalName == "GroupAddress"), OwnNotes));
    }

    /// <summary>Something has changed while the user was looking at it. What they have chosen is still chosen where nothing is different.</summary>
    [Fact]
    public void What_was_chosen_holds_when_both_are_compared_again()
    {
        var (draft, look) = Draft();
        foreach (var n in new[] { 1, 2 }) Device(draft, n).Name = $"Name {n}";
        Group(draft, 1).Name = "Light";
        var first = look();
        first.Items[0].Take = first.Items[2].Take = MergeTake.Nothing;
        // Something else has changed here, and nobody has to look again.
        Device(_master, 1).Element();
        Group(_master, 2).Name = "Hall and stairs";
        var second = look();
        Assert.True(second.Follow(first));
        Assert.Equal([MergeTake.Nothing, MergeTake.Theirs, MergeTake.Nothing], second.Items.Select(i => i.Take));

        Group(_master, 1).Name = "Lamp";
        var third = look();
        Assert.False(third.Follow(second));
        Assert.Equal([MergeTake.Nothing, MergeTake.Theirs, MergeTake.Ours], third.Items.Select(i => i.Take));
        Assert.Equal([false, false, true], third.Items.Select(i => i.IsConflict));
        // Something more has come, or something is gone.
        draft.Project.Comment = "New";
        Assert.False(look().Follow(third));
        draft.File.History.Undo();
        Device(draft, 2).Name = "Two channels";
        Assert.False(look().Follow(third));
    }

    /// <summary>A line of the list says only that something is new. When something in it is another one since the user has looked, they have to look again.</summary>
    [Fact]
    public void What_has_changed_in_something_new_is_looked_at_again()
    {
        var (draft, look) = Draft();
        var made = draft.Project.DefaultInstallation.AllDevices.Copy([Device(draft, 1)], 1).Single();
        made.Name = "Lamp";
        draft.Project.Comment = new string('a', 100) + "1";
        var first = look();
        // Something else has come here, so the new one is called otherwise now. That is nothing to look at.
        _master.Project.DefaultInstallation.AllDevices.Copy([Device(_master, 2)], 1);
        var second = look();
        Assert.NotEqual(first.Items.Single(i => i.Kind == MergeKind.New).Id, second.Items.Single(i => i.Kind == MergeKind.New).Id);
        Assert.True(second.Follow(first));
        made.Description = "Other than it was";
        var third = look();
        Assert.False(third.Follow(second));
        // Of a long text the list shows only the beginning.
        draft.Project.Comment = new string('a', 100) + "2";
        Assert.False(look().Follow(third));
    }

    // ------------------------------------------------------------ data of apps

    private static void Keep(ProjectWorkspace m, string app, string name, params byte[] data)
    {
        if (m.Project.AddinData.Of<AddinData>().FirstOrDefault(d => (d.AddinId, d.Name) == (app, name)) is { } known) { known.Data = data; return; }
        m.Model.CurrentApp = app;
        try { m.Project.AddinData.Add(name, data); }
        finally { m.Model.CurrentApp = ""; }
    }
    private static string Kept(ProjectWorkspace m) => string.Join(", ", m.Project.AddinData.Of<AddinData>().Where(d => d.AddinId.StartsWith("TEST", StringComparison.Ordinal)).Select(d => $"{d.AddinId} {d.Name} {Convert.ToHexString(d.Data)}"));

    /// <summary>Nobody can read them, but each of them can be taken by itself.</summary>
    [Fact]
    public void Data_of_apps_are_taken_over_one_by_one()
    {
        Keep(_master, "TEST-1", "Settings", 1);
        Keep(_master, "TEST-1", "Old", 1);
        var (draft, look) = Draft();
        Keep(draft, "TEST-1", "Settings", 2);
        Keep(draft, "TEST-1", "Lamps", 3);
        draft.Project.AddinData.Delete(draft.Project.AddinData.Of<AddinData>().Single(d => d.Name == "Old"));
        var text = _master.File.Information.ToString();
        var merge = look();
        Assert.Equal([("Data of app TEST-1 Settings", MergeKind.Changed, "Data changed"), ("Data of app TEST-1 Lamps", MergeKind.New, ""), ("Data of app TEST-1 Old", MergeKind.Gone, "")], merge.Items.Select(i => (i.Name, i.Kind, i.Summary)));
        Assert.All(merge.Items, i => Assert.False(i.IsConflict));
        merge.Items[1].Take = MergeTake.Nothing;
        merge.Do(true);
        Assert.Equal("TEST-1 Settings 02", Kept(_master));
        _master.File.History.Undo();
        Assert.Equal(text, _master.File.Information.ToString());

        // Something else there since the user has looked is something else to look at.
        Keep(draft, "TEST-1", "Settings", 4);
        Assert.False(look().Follow(merge));
        // Both have changed the same, and nobody can put that together.
        Keep(_master, "TEST-1", "Settings", 5);
        merge = look();
        Assert.Equal([true, false, false], merge.Items.Select(i => i.IsConflict));
        merge.Do(true);
        Assert.Equal("TEST-1 Settings 05, TEST-1 Lamps 03", Kept(_master));
    }

    /// <summary>Scripts are such data too, and these can be read. So it is told which lines are others.</summary>
    [Fact]
    public void Scripts_of_the_project_are_taken_over_with_their_lines()
    {
        static void Write(ProjectWorkspace m, string name, string? code, string? was = null) =>
            m.File.History.Do("Script", () => { if (code == null) ProjectScripts.Remove(m.File, name); else ProjectScripts.Put(m.File, new(name, code, DateTime.UtcNow), was); });
        static string All(ProjectWorkspace m) => string.Join(" ", ProjectScripts.In(m.File).Select(s => $"{s.Name}:{s.Code}")).Replace("\n", "|", StringComparison.Ordinal);
        static string Told(ProjectMerge merge) => string.Join("\n", merge.Items.Select(i => $"{i.Kind} {i.Name}: {i.Summary}{(i.IsConflict ? $" ! {i.Here}" : "")}"));

        Write(_master, "Rooms", "let a = 1;\nlog(a);\n");
        Write(_master, "Halls", "log('Halls');\n");
        Write(_master, "Doors", "log('Doors');\n");
        var (draft, look) = Draft();
        Write(draft, "Rooms", "let a = 2;\nlog(a);\nlog('More');\n");
        Write(draft, "Lamps", "log('Lamps');\n");
        Write(draft, "Halls", null);
        Write(draft, "Stairs", "log('Doors');\n", "Doors");
        var merge = look();
        // Two who make a script with the same name have made the same one. So another name is another script here.
        Assert.Equal("Changed Script Rooms: 1 line changed, 1 new\nNew Script Stairs: 1 line\nNew Script Lamps: 1 line\nGone Script Halls: \nGone Script Doors: ", Told(merge));
        Assert.Equal(["- let a = 1;\n+ let a = 2;\n  log(a);\n+ log('More');", "log('Doors');\n", "log('Lamps');\n", "log('Halls');\n", "log('Doors');\n"], merge.Items.Select(i => i.Code));
        merge.Items[3].Take = MergeTake.Nothing;
        merge.Do(true);
        Assert.Equal("Halls:log('Halls');| Lamps:log('Lamps');| Rooms:let a = 2;|log(a);|log('More');| Stairs:log('Doors');|", All(_master));
        _master.File.History.Undo();
        Assert.Equal("Doors:log('Doors');| Halls:log('Halls');| Rooms:let a = 1;|log(a);|", All(_master));

        // Where both have changed the same script nothing is put together by itself, and it is told what is different now.
        Write(_master, "Rooms", "let a = 3;\nlog(a);\n");
        Write(_master, "Halls", "log('All halls');\n");
        Write(_master, "Lamps", "log('Ours');\n");
        merge = look();
        Assert.Contains("Changed Script Rooms: 1 line changed, 1 new (changed here) ! The same was changed", Told(merge));
        Assert.Contains("Changed Script Lamps: 1 line changed (changed here) ! Different", Told(merge));
        Assert.Contains("Gone Script Halls:  ! Changed here", Told(merge));
        Assert.Equal("- let a = 3;\n+ let a = 2;\n  log(a);\n+ log('More');", merge.Items.Single(i => i.Name == "Script Rooms").Code);
        merge.Do(true);
        Assert.Equal("Halls:log('All halls');| Lamps:log('Ours');| Rooms:let a = 3;|log(a);| Stairs:log('Doors');|", All(_master));
        // Whoever wants the other one can have it.
        merge = look();
        foreach (var i in merge.Items) i.Take = MergeTake.Theirs;
        merge.Do(true);
        Assert.Equal("Lamps:log('Lamps');| Rooms:let a = 2;|log(a);|log('More');| Stairs:log('Doors');|", All(_master));
        Assert.Empty(look().Items);
    }

    /// <summary>Two apps may call their data the same.</summary>
    [Fact]
    public void Data_of_one_app_are_not_taken_for_those_of_another()
    {
        var (draft, look) = Draft();
        Keep(draft, "TEST-2", "Settings", 2);
        Keep(_master, "TEST-1", "Settings", 1);
        var merge = look();
        Assert.Equal([("Data of app TEST-2 Settings", MergeKind.New, false)], merge.Items.Select(i => (i.Name, i.Kind, i.IsConflict)));
        merge.Do();
        Assert.Equal("TEST-1 Settings 01, TEST-2 Settings 02", Kept(_master));
        Assert.Empty(look().Items);
    }
}
