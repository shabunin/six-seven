using System.Globalization;
using System.Xml.Linq;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>What the project says to be loaded has to be in the devices, whatever is taken back or done again after a download.</summary>
public sealed class LoadedMarksTests(ITestOutputHelper output) : IDisposable
{
    private readonly Model _model = Sample.Noted();
    private readonly VirtualHouse _house = new();

    public void Dispose() => _model.File.Dispose();

    private KnxProject File => _model.File;
    private History History => File.History;
    private Installation All => _model.Project.DefaultInstallation;
    /// <summary>The first one has one channel and the group addresses 0/0/1 and 2/1/1, and the second one two channels and 0/0/2.</summary>
    private Device One => All.AllDevices.Of<Device>().Single(d => d.Id.EndsWith("DI-1", StringComparison.Ordinal));
    private Device Two => All.AllDevices.Of<Device>().Single(d => d.Id.EndsWith("DI-2", StringComparison.Ordinal));
    private GroupAddress Address(int number) => All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Id.EndsWith($"GA-{number}", StringComparison.Ordinal));

    private void SetDelay(string value) => File.Configuration(Two.Xml)!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", value)]);
    private static void Link(Device device, GroupAddress address) => device.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First().Link(address);
    private void Delete(DomObject what) => what.Edit("Delete", () => _model.Remove([what.Xml]));
    private Task Load(Device device, DeviceTask? task = null, int until = int.MaxValue, Action? meanwhile = null) => _house.Load(File, device.Xml, task, until, meanwhile);

    /// <summary>What the project says of a device now. Whatever that is, the usual download has to be enough to put all right.</summary>
    private async Task Is(string marks, Device device)
    {
        Assert.Equal(marks, VirtualHouse.Marks(device.Xml));
        Assert.Empty(await _house.Wrong(File));
    }

    [Fact]
    public async Task Without_a_download_all_is_as_it_was()
    {
        await Load(Two);
        SetDelay("7");
        await Is("AP-g", Two);
        Link(Two, Address(3));
        await Is("AP--", Two);
        Two.Address = 9;
        await Is("-P--", Two);
        History.Undo();
        await Is("AP--", Two);
        History.UndoTo(History.Undoable[0]);
        await Is("APpg", Two);
        History.RedoTo(History.Redoable[1]);
        await Is("AP--", Two);
        Delete(Two);
        History.Undo();
        await Is("AP--", Two);
    }

    /// <summary>The parameters tell which group objects there are, and the table of these is loaded with the links.</summary>
    [Theory]
    [InlineData(23)]
    [InlineData(14)]
    [InlineData(11)]
    public async Task Parameters_bring_other_group_objects(int schema)
    {
        using var file = (schema == 23 ? Sample.Open() : Sample.Old(schema)).File;
        var two = file.Find("P-0001-0_DI-2")!;
        void Channels(string number) => file.Configuration(two)!.Set([new("M-00FA_A-0001-10-ABCD_P-1_R-1", number)]);
        Task Load(DeviceTask? task = null) => _house.Load(file, two, task);
        async Task Is(string marks)
        {
            Assert.Equal(marks, VirtualHouse.Marks(two));
            Assert.Empty(await _house.Wrong(file));
        }
        await Load();
        Channels("1");
        await Is("AP--");
        await Load(DeviceTask.Parameters);
        await Is("APp-");
        await Load();
        await Is("APpg");
        file.History.Undo();
        await Is("AP--");
        await Load();
        // Now the mark is off before, so the step has none to take off.
        file.History.Do("Turn the mark off", () => KnxProject.Changed(two, "CommunicationPartLoaded"));
        Channels("1");
        await Load();
        file.History.Undo();
        await Is("AP--");
        await Load(DeviceTask.Parameters);
        await Is("APp-");
    }

    /// <summary>It is still in the memory of the devices. Older projects have the links in elements of their own.</summary>
    [Theory]
    [InlineData(23)]
    [InlineData(14)]
    [InlineData(11)]
    public async Task A_group_address_is_deleted(int schema)
    {
        var model = schema == 23 ? Sample.Open() : Sample.Old(schema);
        using var file = model.File;
        var all = model.Project.DefaultInstallation;
        var two = all.AllDevices.Of<Device>().Single(d => d.Id.EndsWith("DI-2", StringComparison.Ordinal));
        var address = all.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Id.EndsWith("GA-3", StringComparison.Ordinal));
        async Task Is(string marks)
        {
            Assert.Equal(marks, VirtualHouse.Marks(two.Xml));
            Assert.Empty(await _house.Wrong(file));
        }
        Link(two, address);
        Assert.Equal(schema < 20, two.Xml.Descendants(file.Ns + "Connectors").Any());
        await _house.Load(file, two.Xml);
        address.Edit("Delete", () => model.Remove([address.Xml]));
        await Is("APp-");
        await _house.Load(file, two.Xml);
        await Is("APpg");
        file.History.Undo();
        await Is("APp-");
    }

    /// <summary>The number of a line, or of a group of addresses, is a part of what the devices have in their memory.</summary>
    [Theory]
    [InlineData("the group address", "APp-"), InlineData("the middle group", "APp-"), InlineData("the main group", "APp-"), InlineData("another middle group", "APp-"), InlineData("the middle group goes", "APp-")]
    [InlineData("the line", "-Ppg"), InlineData("the area", "-Ppg"), InlineData("another area", "-Ppg"), InlineData("another line", "-Ppg")]
    [InlineData("the name of the line", "APpg"), InlineData("the name of the group", "APpg"), InlineData("the same number", "APpg")]
    public async Task Another_number_has_to_be_loaded(string what, string marks)
    {
        await Load(One);
        await Load(Two);
        var (hall, group, main, line) = (Address(2), Address(2).GroupRange, (GroupRange)Address(2).GroupRange.Parent, Two.Line);
        var steps = History.Undoable.Count;
        void Do()
        {
            switch (what)
            {
                case "the group address": hall.Address = 9; break;
                case "the middle group": group.Address = 5; break;
                case "the main group": main.Address = 7; break;
                case "another middle group": main.GroupRanges.Add("Other", 1).Single().Move(hall, AddressAllocations.FirstFree); break;
                case "the middle group goes": All.GroupRanges.Add("Other", 1).Single().Move(group, AddressAllocations.FirstFree); break;
                case "the line": line.Address = 9; break;
                case "the area": line.Area.Address = 9; break;
                case "another area": All.Areas.Add("Other", 1).Single().Move(line, AddressAllocations.FirstFree); break;
                case "the name of the line": line.Name = "Other"; break;
                case "the name of the group": group.Name = "Other"; break;
                case "the same number": (line.Address, hall.Address, group.Address) = (line.Address, hall.Address, group.Address); break;
            }
        }
        if (what == "another line")
        {
            // Only a second segment can go to another line.
            var other = (Segment)line.Segments.Add(["More"], 1).Single();
            other.Link([Two]);
            await Load(Two);
            steps = History.Undoable.Count;
            All.Edit("Move", () => line.Area.Lines.Add("Other", 1).Single().Move([other]));
        }
        else All.Edit("Do", Do);
        await Is(marks, Two);
        if (what == "the area") await Is(marks, One);
        // All of it is one step, and nothing was loaded since.
        Assert.Equal(steps + (what == "the same number" ? 0 : 1), History.Undoable.Count);
        if (what == "the same number") return;
        History.Undo();
        await Is("APpg", Two);
        // It is one step for an app too, that sets only this.
        if (what is not ("the group address" or "the line" or "the middle group")) return;
        Do();
        Assert.Equal(steps + 1, History.Undoable.Count);
        await Is(marks, Two);
        History.Undo();
        await Is("APpg", Two);
    }

    [Fact]
    public async Task A_download_since_then_counts()
    {
        await Load(Two);
        SetDelay("7");
        await Load(Two);
        await Is("APpg", Two);
        History.Undo();
        // The project has 5 again, and the device still 7.
        await Is("AP-g", Two);
        await Load(Two);
        await Is("APpg", Two);
        History.Redo();
        await Is("AP-g", Two);
        // Nothing was loaded since that step was done again.
        History.Undo();
        History.Redo();
        Assert.DoesNotContain('p', VirtualHouse.Marks(Two.Xml));
    }

    /// <summary>Such a step has taken no mark off, so it does not show by itself that it has to do with one.</summary>
    [Fact]
    public async Task A_step_may_have_found_the_mark_off()
    {
        SetDelay("7");
        Link(Two, Address(3));
        await Load(Two);
        await Is("APpg", Two);
        History.Undo();
        await Is("APp-", Two);
        History.Undo();
        await Is("AP--", Two);
    }

    [Theory, InlineData(DeviceTask.Parameters), InlineData(DeviceTask.Partial)]
    public async Task A_download_counts_too_that_broke_off(DeviceTask task)
    {
        await Load(Two);
        SetDelay("7");
        // The mark is off already, so nothing changes in the project.
        await Load(Two, task, until: 1);
        var marks = VirtualHouse.Marks(Two.Xml);
        Assert.StartsWith("AP-", marks, StringComparison.Ordinal);
        History.Undo();
        await Is(marks, Two);
    }

    [Fact]
    public async Task Only_what_the_step_was_about_has_to_be_loaded_again()
    {
        async Task Check(string marks, Action what)
        {
            await Load(Two);
            what();
            await Load(Two);
            History.Undo();
            await Is(marks, Two);
            await Load(Two);
            History.Redo();
            await Is(marks, Two);
        }
        await Check("APpg", () => Two.Name = "Another name");
        await Check("APpg", () => Address(1).Description = "Another text");
        await Check("APp-", () => Link(Two, Address(3)));
        await Check("AP-g", () => SetDelay("8"));
        await Check("-Ppg", () => Two.Address = 9);
        // Nobody links it, but the first device does.
        await Load(One);
        await Check("APpg", () => Address(1).Edit("Number", () => Address(1).Address = 9));
        await Is("APp-", One);
        await Check("APp-", () => Address(2).Edit("Number", () => Address(2).Address = 10));
        await Check("APp-", () => Delete(Address(2)));
    }

    [Fact]
    public async Task A_device_that_comes_back_was_left_alone_or_not()
    {
        await Load(Two);
        var two = Two;
        Delete(two);
        await Load(One);
        History.Undo();
        await Is("APpg", Two);
        // Another one gets its address, and is loaded.
        History.Redo();
        One.Address = 2;
        await Load(One);
        History.UndoTo(History.Undoable[^2]);
        await Is("----", Two);
        await Is("-Ppg", One);

        // Or somebody deletes it while it is loaded.
        await Load(Two);
        await Load(Two, DeviceTask.Program, meanwhile: () => Delete(Two));
        History.Undo();
        await Is("----", Two);
        // One that was reset has nothing either.
        await Load(Two);
        SetDelay("7");
        _house.Reset(File, Two.Xml);
        History.Undo();
        await Is("----", Two);
    }

    [Fact]
    public async Task A_device_may_go_with_the_step_that_made_it()
    {
        var made = All.AllDevices.Copy([Two], 1).Single();
        Device Made() => All.AllDevices.Of<Device>().Single(d => d.Id == made.Id);
        made.Address = 9;
        File.Configuration(made.Xml)!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", "7")]);
        Address(2).Edit("Number", () => Address(2).Address = 10);
        await Load(made);
        await Is("APpg", made);
        // Taken back at once, all but its making are of before the download, and it is not there to be looked at.
        History.UndoTo(History.Undoable[0]);
        Assert.Empty(await _house.Wrong(File));
        History.Redo();
        await Is("-P--", Made());
        History.RedoTo(History.Redoable[0]);
        Assert.Empty(await _house.Wrong(File));
    }

    [Fact]
    public async Task What_is_changed_during_a_download_is_not_in_the_device()
    {
        await Load(Two);
        Two.Address = 9;
        SetDelay("7");
        // It is 2 again in the project, and was loaded as 9.
        await Load(Two, meanwhile: () => History.UndoTo(History.Undoable[^2]));
        await Is("-P--", Two);
        await Load(Two);
        await Is("APpg", Two);
        // Another program, or none that is known.
        await Load(Two, DeviceTask.Program, meanwhile: () => Two.Xml.SetAttributeValue("Hardware2ProgramRefId", "M-00FA_H-1-1_HP-0001-11-ABCD"));
        Assert.Equal("A---", VirtualHouse.Marks(Two.Xml));
    }

    /// <summary>With it ETS would write only what is different from something that is not in the device any more.</summary>
    [Fact]
    public async Task What_ETS_has_kept_of_its_download_does_not_come_back_either()
    {
        string? Kept() => (string?)Two.Xml.Attribute("LoadedImage");
        await Load(Two);
        History.Quietly(() => Two.Xml.SetAttributeValue("LoadedImage", "of ETS"));
        History.Do("Another program", () => Two.Xml.SetAttributeValue("LoadedImage", null));
        // There is nothing to load, so the device is still what ETS has made of it.
        await Load(Two);
        History.Undo();
        Assert.Equal("of ETS", Kept());
        History.Redo();
        await Load(Two, DeviceTask.Program);
        History.Undo();
        Assert.Null(Kept());
    }

    [Fact]
    public async Task A_step_that_is_given_up_takes_no_download_back()
    {
        await Load(Two);
        var step = History.Begin("Long work");
        SetDelay("7");
        await Load(Two);
        History.Discard(step);
        await Is("AP-g", Two);
        await Load(Two);
        // Without one it leaves everything as it was.
        step = History.Begin("Long work");
        SetDelay("7");
        History.Discard(step);
        await Is("APpg", Two);
    }

    /// <summary>The results of comparing stay on the screen, and may be noted much later.</summary>
    [Fact]
    public async Task What_was_found_before_a_download_is_not_noted_after_it()
    {
        await Load(Two);
        History.Quietly(() => Two.Xml.SetAttributeValue("ParametersLoaded", null));
        var found = await _house.Compare(File, Two.Xml);
        Assert.Equal(("+Par", true), (found.Changes, found.IsCurrent));
        SetDelay("7");
        await Load(Two);
        History.Undo();
        Assert.Equal(("+Par", false), (found.Changes, found.Note()));
        await Is("AP-g", Two);
        // The same without any change in the project.
        await Load(Two);
        found = await _house.Compare(File, Two.Xml);
        _house.Reset(File, Two.Xml);
        Assert.False(found.Note());
        await Is("----", Two);
    }

    /// <summary>There are such files, and two people may give one address at the same moment.</summary>
    [Fact]
    public async Task Of_two_devices_with_one_address_only_the_last_one_is_loaded()
    {
        History.Quietly(() => One.Xml.SetAttributeValue("Address", 2));
        await Load(One);
        await Is("APpg", One);
        await Load(Two);
        await Is("APpg", Two);
        Assert.Equal("----", VirtualHouse.Marks(One.Xml));
        _house.Reset(File, One.Xml);
        await Is("----", Two);
    }

    /// <summary>The environment variable SIXSEVEN_SEEDS asks for more of them.</summary>
    public static TheoryData<int> Seeds() => new(Enumerable.Range(1, int.TryParse(Environment.GetEnvironmentVariable("SIXSEVEN_SEEDS"), CultureInfo.InvariantCulture, out var n) ? n : 10));

    /// <summary>Somebody does whatever comes into their mind, takes some of it back, and loads devices in between, some of them only halfway.</summary>
    [Theory, MemberData(nameof(Seeds))]
    public async Task Whatever_is_taken_back_the_project_knows_what_has_to_be_loaded(int seed)
    {
        var whims = new Whims(seed);
        var done = new List<string>();
        for (var n = 1; n <= 150; n++)
        {
            done.Add(whims.Next(4) == 0 ? await _house.Visit(File, whims, () => done.Add($"meanwhile {whims.Do(_model)}")) : whims.Do(_model));
            if (await _house.Wrong(File) is not { Count: > 0 } wrong) continue;
            output.WriteLine(string.Join("; ", done.TakeLast(50)));
            Assert.Fail($"{n}: {string.Join("; ", wrong)}");
        }
    }
}
