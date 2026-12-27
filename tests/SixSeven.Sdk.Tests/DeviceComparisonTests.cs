using System.Xml.Linq;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>What is told of a device that has something else than the project, and what the project notes of it.</summary>
public sealed class DeviceComparisonTests : IDisposable
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private readonly KnxProject _file = KnxProject.Open(Sample.Zip(body: Sample.Program.Replace("<LoadProcedures>", "<Options Comparable=\"true\" /><LoadProcedures>", StringComparison.Ordinal)));
    private readonly VirtualBus _bus = new();
    private readonly VirtualDevice _device = new VirtualDevice(0x1102).Empty(0, 0xFA, 1, 2, 3, 4);
    private readonly VirtualLink _link;

    public DeviceComparisonTests() { _bus.Devices.Add(_device); _link = new(_bus); }
    public void Dispose() => _file.Dispose();

    private XElement Two => _file.Data.Descendants(_file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");
    private bool Is(string flag) => (string?)Two.Attribute(flag + "Loaded") == "true";

    private async Task Load() { var job = new DeviceJob(_file, Two, DeviceTask.Program); await job.Run(_link, cancel: Cancel); job.Note(); }

    private async Task<DeviceComparison> Compare()
    {
        _bus.All.Clear();
        var job = new DeviceJob(_file, Two, DeviceTask.Compare);
        try { await job.Run(_link, cancel: Cancel); } catch (BusException) { }
        // It only looks.
        Assert.Empty(_bus.Changes);
        return job.Comparison();
    }

    private static string Lines(DeviceComparison c) => string.Join("; ", c.Findings.Select(f => $"{(f.Object is { } n ? $"{n} " : "")}{f.Name}: {f.Wanted} | {f.Got}"));

    [Fact]
    public async Task The_same_program_is_noted_as_loaded()
    {
        await Load();
        _file.History.Quietly(() => { foreach (var flag in new[] { "IndividualAddress", "ApplicationProgram", "Parameters", "CommunicationPart", "MediumConfig" }) Two.SetAttributeValue(flag + "Loaded", null); });
        var c = await Compare();
        Assert.Equal((DeviceMatch.Same, "", "+Adr +Prg +Par +Grp +Cfg"), (c.Match, Lines(c), c.Changes));
        Assert.True(c.Note());
        Assert.True(Is("IndividualAddress") && Is("ApplicationProgram") && Is("Parameters") && Is("CommunicationPart") && Is("MediumConfig"));
        Assert.Empty(_file.History.Undoable);
        Assert.Equal("", c.Changes);
        Assert.False(c.Note());
    }

    /// <summary>A download may have stopped when all was written, and before the device was told that it is complete. Then it does not run.</summary>
    [Fact]
    public async Task What_is_not_loaded_is_told_even_if_the_memory_is_right()
    {
        await Load();
        _device.Properties[(3, 5)].Data[0] = 2;
        var c = await Compare();
        Assert.Equal((DeviceMatch.Different, "The group objects: loaded | loading", "-Grp"), (c.Match, Lines(c), c.Changes));
        Assert.Equal("1 difference: group addresses", c.Text);

        // Without the program nothing else counts.
        _device.Properties[(4, 5)].Data[0] = 3;
        c = await Compare();
        Assert.Equal((DeviceMatch.Different, "Application program: loaded | error; The group objects: loaded | loading", "-Prg -Par -Grp -Cfg"), (c.Match, Lines(c), c.Changes));

        // One that was unloaded has no room for anything. That is told once, and not for each piece.
        var job = new DeviceJob(_file, Two, DeviceTask.Unload);
        await job.Run(_link, cancel: Cancel);
        job.Note();
        c = await Compare();
        Assert.Equal((DeviceMatch.Different, "Application program: loaded | unloaded; The group addresses: loaded | unloaded; The links: loaded | unloaded; The group objects: loaded | unloaded", ""), (c.Match, Lines(c), c.Changes));
        Assert.DoesNotContain(_bus.Said, t => t.Service == Service.MemoryRead);
        Assert.Equal("Not loaded: the group addresses, the links, the group objects, the program", await new DeviceJob(_file, Two, DeviceTask.Compare).Run(_link, cancel: Cancel));
    }

    [Fact]
    public async Task Group_objects_are_told_by_their_numbers()
    {
        await Load();
        // Object 1 has the first address of the device now, object 2 is a byte with other flags and priority.
        _device.Loaded(2, 6)[5] = 1;
        var table = _device.Loaded(3, 6);
        (table[4], table[5]) = (0x0D, 7);
        var c = await Compare();
        Assert.Equal((DeviceMatch.Different, "-Grp"), (c.Match, c.Changes));
        Assert.Equal("1 Group addresses: none | 0/0/2; 2 Group addresses: 0/0/2 | none; 2 Flags: C-W--- | CR----; 2 Size: 1 Bit | 1 Byte; 2 Priority: Low | High", Lines(c));
        Assert.Equal("5 differences: group addresses", c.Text);
        c.Note();
        Assert.False(Is("CommunicationPart"));
        Assert.True(Is("Parameters"));
    }

    [Fact]
    public async Task Another_program_makes_the_rest_mean_nothing()
    {
        await Load();
        _device.Properties[(4, 13)].Data[4] = 0x21;
        _device.Loaded(4, 2)[1] = 9;
        var c = await Compare();
        Assert.Equal("Application program: M-00FA, 0001 V1.0 | M-00FA, 0001 V2.1", Lines(c));
        Assert.Equal("-Prg -Par -Cfg", c.Changes);
    }

    [Fact]
    public async Task Parameters_are_a_doubt_when_the_manufacturer_says_nothing()
    {
        await Load();
        _device.Loaded(4, 2)[1] = 9;
        var c = await Compare();
        Assert.Equal((DeviceMatch.Different, "Delay: 5 | 9", "-Par"), (c.Match, Lines(c), c.Changes));
        _file.ProgramOf(Two)!.Xml.Descendants().Single(e => e.Name.LocalName == "Options").SetAttributeValue("Comparable", null);
        c = await Compare();
        Assert.Equal((DeviceMatch.Doubtful, "Delay: 5 | 9"), (c.Match, Lines(c)));
        // Another serial number is no doubt: somebody has put another device there.
        _device.Properties[(0, 11)].Data[5] = 9;
        c = await Compare();
        Assert.Equal((DeviceMatch.Different, "Serial number: 00FA:01020304 | 00FA:01020309; Delay: 5 | 9", "-Adr -Par"), (c.Match, Lines(c), c.Changes));
    }

    [Fact]
    public async Task One_that_does_not_answer_has_lost_its_address_only()
    {
        await Load();
        _bus.Devices.Clear();
        var c = await Compare();
        Assert.Equal((DeviceMatch.Missing, "-Adr -Cfg", "Device not found"), (c.Match, c.Changes, c.Text));
        // It is there and says nothing: then nobody has to look for it, and nothing is known.
        _bus.Devices.Add(new VirtualDevice(0x1102) { IsMute = true });
        c = await Compare();
        Assert.Equal((DeviceMatch.Failed, "", "The device acknowledges telegrams but does not respond"), (c.Match, c.Changes, c.Text));
        _bus.Devices.Clear();
        // Another kind of device is there: nothing is known of the one in the project.
        _bus.Devices.Add(new VirtualDevice(0x1102) { Mask = 0x0705 });
        c = await Compare();
        Assert.Equal((DeviceMatch.Failed, ""), (c.Match, c.Changes));
        Assert.Contains("does not match the device type in the project", c.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1 Bit")]
    [InlineData("7 Bit")]
    [InlineData("1 Byte")]
    [InlineData("4 Bytes")]
    [InlineData("14 Bytes")]
    [InlineData("15 Bytes")]
    [InlineData("248 Bytes")]
    public void Sizes_are_read_as_they_are_written(string size) => Assert.Equal(size, DeviceImage.SizeOf(DeviceImage.SizeCode(size)));
}
