using System.Xml.Linq;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Sdk.Tests;

/// <summary>What a device of a project is loaded with, and how it gets there.</summary>
public sealed class LoadTests : IDisposable
{
    private static readonly byte[] Serial = [0, 0xFA, 1, 2, 3, 4];
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly KnxProject _file = KnxProject.Open(Sample.Zip());
    private readonly VirtualBus _bus = new();
    private readonly VirtualDevice _device = new VirtualDevice(0x1102).Empty(Serial);
    private readonly VirtualLink _link;
    private readonly List<string> _told = [];

    public LoadTests()
    {
        _bus.Devices.Add(_device);
        _link = new(_bus);
    }

    public void Dispose() => _file.Dispose();

    /// <summary>The second one, with two channels: its second object has the group address 0/0/2.</summary>
    private XElement Two => _file.Data.Descendants(_file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");
    private string Flags => string.Concat(new[] { ("IndividualAddressLoaded", 'A'), ("ApplicationProgramLoaded", 'P'), ("ParametersLoaded", 'p'), ("CommunicationPartLoaded", 'g') }.Select(f => (string?)Two.Attribute(f.Item1) == "true" ? f.Item2 : '-'));
    private void SetDelay(string value) => _file.Configuration(Two)!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", value)]);

    private sealed class Telling(List<string> to) : IProgress<LoadProgress> { public void Report(LoadProgress p) { lock (to) if (to.Count == 0 || to[^1] != p.Text) to.Add(p.Text); } }

    private async Task<string> Do(DeviceTask task, ushort? from = null, CancellationToken? cancel = null)
    {
        _told.Clear();
        var job = new DeviceJob(_file, Two, task, from);
        try { return await job.Run(_link, new Telling(_told), cancel ?? Cancel); }
        finally { job.Note(); }
    }

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes);

    [Fact]
    public void A_device_with_a_download_plugin_is_not_loaded()
    {
        // No bytes are better than wrong ones: what the plug-in would do is not known.
        var body = Sample.Program.Replace("</Static>", "<Extension EtsDownloadPlugin=\"{5B3A0D0E-9B52-4B38-8F0E-0D8F3A1C2B11}\" EtsUiPlugin=\"\" /></Static>", StringComparison.Ordinal);
        using var file = KnxProject.Open(Sample.Zip(body: body));
        var device = file.Data.Descendants(file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");
        foreach (var kind in Enum.GetValues<DownloadKind>()) Assert.Contains("only be loaded with ETS", Assert.Throws<DownloadException>(() => DownloadPlan.Of(file, device, kind)).Message, StringComparison.Ordinal);
        Assert.True(file.ProgramOf(device)!.HasDownloadPlugin);
        Assert.False(file.ProgramOf(device)!.HasOwnWindow);
        Assert.False(_file.ProgramOf(Two)!.HasDownloadPlugin);
    }

    [Fact]
    public void Raw_data_preserves_the_full_length_in_the_device_image()
    {
        var body = Sample.Program
            .Replace("Offset=\"0\" Size=\"8\"", "Offset=\"0\" Size=\"65541\"", StringComparison.Ordinal)
            .Replace("<TypeNumber SizeInBit=\"8\" Type=\"unsignedInt\" minInclusive=\"0\" maxInclusive=\"60\" />",
                "<TypeRawData MaxSize=\"65536\" />", StringComparison.Ordinal)
            .Replace("SuffixText=\"s\" Value=\"5\"", "Value=\"\"", StringComparison.Ordinal);
        using var file = KnxProject.Open(Sample.Zip(body: body));
        var device = file.Data.Descendants(file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");
        var bytes = new byte[65536];
        bytes[^1] = 123;
        file.Configuration(device)!.Set([new("P-2_R-2", Convert.ToBase64String(bytes))]);
        var part = Assert.Single(new DeviceImage(file, device).Parts);
        Assert.Equal("0200010000", Hex(part.Data.AsSpan(0, 5)));
        Assert.Equal(bytes, part.Data[5..]);
    }

    /// <summary>The sample with room for 32 bytes, where the delay of the second channel is a parameter of another type. It begins with the second byte.</summary>
    /// <param name="value">What the program has there when the project says nothing.</param>
    private static KnxProject With(string type, string value, string options = "") => KnxProject.Open(Sample.Zip(body: Sample.Program
        .Replace("Offset=\"0\" Size=\"8\"", "Offset=\"0\" Size=\"32\"", StringComparison.Ordinal)
        .Replace("<TypeNumber SizeInBit=\"8\" Type=\"unsignedInt\" minInclusive=\"0\" maxInclusive=\"60\" />", type, StringComparison.Ordinal)
        .Replace("SuffixText=\"s\" Value=\"5\"", $"Value=\"{value}\"", StringComparison.Ordinal)
        .Replace("<LoadProcedures>", $"<Options {options} /><LoadProcedures>", StringComparison.Ordinal)));

    private static XElement TwoOf(KnxProject file) => file.Data.Descendants(file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "2");

    /// <summary>A program says how the texts of its parameters are written. How long one may be is counted in the same way.</summary>
    [Fact]
    public void A_text_is_as_long_as_it_is_written()
    {
        using var file = With("<TypeText SizeInBit=\"40\" />", "", "TextParameterEncoding=\"iso-8859-1\"");
        // Five letters are five bytes there. As UTF-8 they would be six.
        file.Configuration(TwoOf(file))!.Set([new("P-2_R-2", "Küche")]);
        Assert.Equal("4BFC636865", Hex(Assert.Single(new DeviceImage(file, TwoOf(file)).Parts).Data.AsSpan(1, 5)));
        Assert.Throws<ValueException>(() => file.Configuration(TwoOf(file))!.Set([new("P-2_R-2", "Küchen")]));
        // A program that says nothing gets UTF-8.
        using var usual = With("<TypeText SizeInBit=\"40\" />", "");
        Assert.Throws<ValueException>(() => usual.Configuration(TwoOf(usual))!.Set([new("P-2_R-2", "Küche")]));
        usual.Configuration(TwoOf(usual))!.Set([new("P-2_R-2", "Kühe")]);
        Assert.Equal("4BC3BC6865", Hex(Assert.Single(new DeviceImage(usual, TwoOf(usual)).Parts).Data.AsSpan(1, 5)));
    }

    /// <summary>What a device has in its memory is read as it was written there. Else a text would look different though it is the same.</summary>
    [Fact]
    public void A_text_is_read_as_it_is_written()
    {
        using var file = With("<TypeText SizeInBit=\"40\" />", "Küche", "TextParameterEncoding=\"iso-8859-1\"");
        var image = new DeviceImage(file, TwoOf(file));
        var part = Assert.Single(image.Parts);
        Assert.Equal("Küche", image.Show(image.Parameters.Single(p => p.Reference.EndsWith("P-2_R-2", StringComparison.Ordinal)), part.Data));
    }

    /// <summary>The program names the way, and it does not matter what else this process has had to do with ways of writing. One that nobody knows is told, and nothing is loaded.</summary>
    [Fact]
    public void A_text_is_written_in_any_way_that_is_known()
    {
        // The sign of the euro is one byte there.
        using var file = With("<TypeText SizeInBit=\"40\" />", "5 €", "TextParameterEncoding=\"iso-8859-15\"");
        Assert.Equal("3520A40000", Hex(Assert.Single(new DeviceImage(file, TwoOf(file)).Parts).Data.AsSpan(1, 5)));
        using var odd = With("<TypeText SizeInBit=\"40\" />", "5", "TextParameterEncoding=\"no-such-one\"");
        Assert.Contains("no-such-one", Assert.Throws<DownloadException>(() => new DeviceImage(odd, TwoOf(odd))).Message, StringComparison.Ordinal);
    }

    /// <summary>An address has four bytes in a device, as it has four numbers. One of the newer kind has sixteen, and would lie over what comes after it.</summary>
    [Theory, InlineData("::1"), InlineData("fe80::1"), InlineData("192.168.1")]
    public void An_address_of_the_network_has_four_numbers(string other)
    {
        using var file = With("<TypeIPAddress AddressType=\"HostAddress\" Version=\"IPv4\" />", "192.168.1.20");
        Assert.Equal("C0A80114", Hex(Assert.Single(new DeviceImage(file, TwoOf(file)).Parts).Data.AsSpan(1, 4)));
        Assert.Throws<ValueException>(() => file.Configuration(TwoOf(file))!.Set([new("P-2_R-2", other)]));
        // A file may have it all the same. Then nothing is loaded.
        using var odd = With("<TypeIPAddress AddressType=\"HostAddress\" />", other);
        Assert.Contains("not a valid IPv4 address", Assert.Throws<DownloadException>(() => new DeviceImage(odd, TwoOf(odd))).Message, StringComparison.Ordinal);
    }

    /// <summary>A program may want an address of the newer kind, and the project can have one. How a device keeps it is not known, so it is not loaded.</summary>
    [Fact]
    public void An_address_of_the_newer_kind_is_not_loaded()
    {
        using var file = With("<TypeIPAddress AddressType=\"HostAddress\" Version=\"IPv6\" />", "fe80::1");
        file.Configuration(TwoOf(file))!.Set([new("P-2_R-2", "fe80::2")]);
        Assert.Throws<ValueException>(() => file.Configuration(TwoOf(file))!.Set([new("P-2_R-2", "192.168.1.20")]));
        Assert.Contains("IPv6", Assert.Throws<DownloadException>(() => new DeviceImage(file, TwoOf(file))).Message, StringComparison.Ordinal);
    }

    /// <summary>A colour has three bytes. More of them would lie over what comes after it, and with fewer the rest would stay as it was in the device.</summary>
    [Theory, InlineData("FF80"), InlineData("FF800000FF"), InlineData(""), InlineData("red")]
    public void A_colour_has_three_bytes(string other)
    {
        using var file = With("<TypeColor Space=\"RGB\" />", "FF8000");
        Assert.Throws<ValueException>(() => file.Configuration(TwoOf(file))!.Set([new("P-2_R-2", other)]));
        // A file may have it all the same. Then nothing is loaded, whatever the device wants the colour as.
        using var odd = With("<TypeColor Space=\"HSV\" />", other);
        Assert.Contains("colour", Assert.Throws<DownloadException>(() => new DeviceImage(odd, TwoOf(odd))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_colour_is_written_as_its_space_wants_it()
    {
        using var file = With("<TypeColor Space=\"RGB\" />", "FF8000");
        Assert.Equal("FF8000", Hex(Assert.Single(new DeviceImage(file, TwoOf(file)).Parts).Data.AsSpan(1, 3)));
        // As the SDK writes it.
        file.Configuration(TwoOf(file))!.Set([new("P-2_R-2", "#0080FF")]);
        Assert.Equal("0080FF", Hex(Assert.Single(new DeviceImage(file, TwoOf(file)).Parts).Data.AsSpan(1, 3)));
        // The file has red, green and blue, and the device gets hue, saturation and value.
        using var other = With("<TypeColor Space=\"HSV\" />", "FF0000");
        Assert.Equal("00FFFF", Hex(Assert.Single(new DeviceImage(other, TwoOf(other)).Parts).Data.AsSpan(1, 3)));
        // Of a space that is not known here it is not known either how many bytes it has. It is taken as it comes.
        using var four = With("<TypeColor Space=\"RGBW\" />", "FF800040");
        Assert.Equal("FF800040", Hex(Assert.Single(new DeviceImage(four, TwoOf(four)).Parts).Data.AsSpan(1, 4)));
    }

    [Fact]
    public void The_image_has_what_the_device_needs()
    {
        var image = new DeviceImage(_file, Two);
        Assert.Equal((0x07B0, "00FA000110"), (image.Mask, Hex(image.Version)));
        Assert.Equal("00010002", Hex(image.Table(1)));
        Assert.Equal("000100010002", Hex(image.Table(2)));
        // The first object has no group address, so it does not communicate.
        Assert.Equal([false, true], image.Objects.Select(o => o.Groups.Count > 0));
        var part = Assert.Single(image.Parts);
        Assert.Equal(("0205", 2, 4), (Hex(part.Data.AsSpan(0, 2)), part.ParameterEnd, part.Machine));
        Assert.Equal([true, true, false, false, false, false, false, false], part.Known);
        // With one channel there is no delay, and a program that does not say that it wants such values gets what the manufacturer has there.
        Assert.Equal("0100", Hex(new DeviceImage(_file, Two.Parent!.Elements().First()).Parts.Single().Data.AsSpan(0, 2)));
    }

    /// <summary>Nothing in a project can speak of a parameter without a reference. ETS leaves there what the manufacturer has, or what the device has when the manufacturer tells nothing.</summary>
    [Fact]
    public async Task A_parameter_without_a_reference_is_not_written()
    {
        static KnxProject With(string data) => KnxProject.Open(Sample.Zip(body: Sample.Program
            .Replace("Size=\"8\" LoadStateMachine=\"4\" />", $"Size=\"8\" LoadStateMachine=\"4\">{data}</RelativeSegment>", StringComparison.Ordinal)
            .Replace("</Parameters>", "<Parameter Id=\"M-00FA_A-0001-10-ABCD_P-3\" Name=\"colour\" ParameterType=\"M-00FA_A-0001-10-ABCD_PT-Delay\" Text=\"Colour\" Value=\"7\"><Memory CodeSegment=\"M-00FA_A-0001-10-ABCD_RS-04-00000\" Offset=\"2\" BitOffset=\"0\" /></Parameter></Parameters>", StringComparison.Ordinal)));
        using var told = With($"<Data>{Convert.ToBase64String([9, 9, 9, 9, 9, 9, 9, 9])}</Data>");
        var part = Assert.Single(new DeviceImage(told, TwoOf(told)).Parts);
        Assert.Equal("0205090909090909", Hex(part.Data));
        // It is not one of the parameters then: it does not go out with them, and is not compared with them.
        Assert.Equal([true, true, false, false, false, false, false, false], part.IsParameter);
        using var silent = With("");
        part = Assert.Single(new DeviceImage(silent, TwoOf(silent)).Parts);
        Assert.Equal([true, true, false, false, false, false, false, false], part.Known);
        // The device has made room, and that is what stays there.
        Assert.Equal("Loaded", await new DeviceJob(silent, TwoOf(silent), DeviceTask.Program).Run(_link, cancel: Cancel));
        Assert.Equal("0205FFFFFFFFFFFF", Hex(_device.Loaded(4, 8)));
        Assert.Equal("No differences", await new DeviceJob(silent, TwoOf(silent), DeviceTask.Compare).Run(_link, cancel: Cancel));
    }

    [Fact]
    public async Task A_device_is_loaded_completely()
    {
        Assert.Equal("Individual address 1.1.2 assigned", await Do(DeviceTask.Address, cancel: await Press()));
        Assert.Equal(("A---", Convert.ToBase64String(Serial)), (Flags, (string?)Two.Attribute("SerialNumber")));
        _file.History.Quietly(() => Two.SetAttributeValue("LoadedImage", "old"));

        Assert.Equal("Loaded", await Do(DeviceTask.All));
        Assert.Equal(["Searching for serial number 00FA:01020304", "Connect", "Unload the program"], _told[..3]);
        Assert.Equal("Done", _told[^1]);
        Assert.Equal(("00010002", "000100010002", "0205FFFFFFFFFFFF"), (Hex(_device.Loaded(1, 4)), Hex(_device.Loaded(2, 6)), Hex(_device.Loaded(4, 8))));
        Assert.Equal("00FA000110", Hex(_device.Properties[(4, 13)].Data));
        Assert.All(Enumerable.Range(1, 4), i => Assert.Equal(1, _device.Properties[((byte)i, 5)].Data[0]));
        Assert.Equal(2, _device.Restarts);
        // It answered to each telegram with what it has, so nothing had to be read again.
        Assert.DoesNotContain(_bus.All, t => t.Service == Service.MemoryRead);
        Assert.Equal("APpg", Flags);
        Assert.Null(Two.Attribute("LoadedImage"));
        Assert.StartsWith($"{DateTime.UtcNow:yyyy}", (string)Two.Attribute("LastDownload")!, StringComparison.Ordinal);
        // That is no edit, and nothing to take back.
        Assert.Empty(_file.History.Undoable);
        Assert.Equal("No differences", await Do(DeviceTask.Compare));
    }

    /// <summary>Somebody has pressed the button.</summary>
    private Task<CancellationToken> Press() { _device.IsProgramming = true; return Task.FromResult(Cancel); }

    [Fact]
    public async Task Only_what_has_changed_is_loaded()
    {
        await Do(DeviceTask.Program);
        SetDelay("7");
        Assert.Equal("AP-g", Flags);

        _bus.All.Clear();
        var job = new DeviceJob(_file, Two, DeviceTask.Compare);
        Assert.Equal("1 byte differs: the parameters", await job.Run(_link, cancel: Cancel));
        Assert.Equal([("M-00FA_A-0001-10-ABCD_P-2_R-2", "7", "5")], job.Plan!.Explain(job.Differences.Single()));
        Assert.NotEmpty(_bus.All);
        Assert.Empty(_bus.Changes);

        Assert.Equal("Parameters loaded", await Do(DeviceTask.Partial));
        Assert.Equal(("0207FFFFFFFFFFFF", "APpg"), (Hex(_device.Loaded(4, 8)), Flags));
        // The group addresses are right, so their tables are not touched.
        Assert.DoesNotContain(_bus.All, t => t.Service == Service.PropertyValueWrite && t.Data[0] is 1 or 2 or 3);

        var link = Two.Descendants(_file.Ns + "ComObjectInstanceRef").Single();
        _file.History.Do("Link", () => { link.SetAttributeValue("Links", "GA-2 GA-1"); KnxProject.Changed(Two, "CommunicationPartLoaded"); });
        _bus.All.Clear();
        Assert.Equal("Group addresses loaded", await Do(DeviceTask.Partial));
        // The one that it sends to comes first.
        Assert.Equal(("000200010002", "0002000200010002", "APpg"), (Hex(_device.Loaded(1, 6)), Hex(_device.Loaded(2, 10)[2..]), Flags));
        Assert.DoesNotContain(_bus.All, t => t.Service == Service.PropertyValueWrite && t.Data[0] == 4);

        SetDelay("8");
        _file.History.Do("Link", () => { link.SetAttributeValue("Links", "GA-1"); KnxProject.Changed(Two, "CommunicationPartLoaded"); });
        Assert.Equal("Parameters and group addresses loaded", await Do(DeviceTask.Partial));
        Assert.Equal(("0208FFFFFFFFFFFF", "00010001", "APpg"), (Hex(_device.Loaded(4, 8)), Hex(_device.Loaded(1, 4)), Flags));

        // Then there is nothing left, and the device goes on with its work.
        _bus.All.Clear();
        job = new DeviceJob(_file, Two, DeviceTask.Partial);
        Assert.True(job.HasNothingToDo);
        Assert.Equal("Nothing has changed since the last download", await Do(DeviceTask.Partial));
        Assert.Empty(_bus.All);
        Assert.Equal("APpg", Flags);
        // Who wants it all the same gets it.
        Assert.Equal("Parameters loaded", await Do(DeviceTask.Parameters));
    }

    /// <summary>Somebody gives a loaded device another address in the project. Nothing else has changed, but nobody knows who is at that address, so the device is not up to date.</summary>
    [Fact]
    public async Task A_device_with_a_new_address_is_not_up_to_date()
    {
        await Do(DeviceTask.Program);
        var two = Two;
        _file.History.Do("Address", () => { two.SetAttributeValue("Address", "3"); KnxProject.Changed(two, "IndividualAddressLoaded"); });
        async Task<string> Partial()
        {
            var job = new DeviceJob(_file, two, DeviceTask.Partial);
            try { return await job.Run(_link, cancel: Cancel); } finally { job.Note(); }
        }
        // Nobody is there yet.
        Assert.Contains("1.1.3 does not respond", (await Assert.ThrowsAnyAsync<BusException>(() => Partial())).Message, StringComparison.Ordinal);
        Assert.Null(two.Attribute("IndividualAddressLoaded"));

        // Another program has given it the address. It gets what may be different there, and is known at its place again.
        Assert.True(await _link.GiveAddress(0x1103, Serial, Cancel));
        Assert.Equal("Parameters and group addresses loaded", await Partial());
        Assert.Equal("true", (string?)two.Attribute("IndividualAddressLoaded"));
        Assert.Equal("Nothing has changed since the last download", await Partial());

        // It gets both parts also when only one of them has changed besides the address.
        _file.History.Do("Address", () => { KnxProject.Changed(two, "IndividualAddressLoaded"); KnxProject.Changed(two, "ParametersLoaded"); });
        Assert.Equal("Parameters and group addresses loaded", await Partial());
    }

    [Fact]
    public async Task All_is_loaded_where_a_part_is_not_enough()
    {
        // There is nothing in it yet.
        Assert.Equal("Loaded completely, a partial download was not possible", await Do(DeviceTask.Parameters));
        Assert.Equal("APpg", Flags);
        SetDelay("8");
        _device.IsMoving = true;
        Assert.Equal("Loaded completely, a partial download was not possible", await Do(DeviceTask.Parameters));
        Assert.Equal(("0208FFFFFFFFFFFF", "APpg"), (Hex(_device.Loaded(4, 8)), Flags));
    }

    [Fact]
    public async Task What_stops_halfway_is_not_loaded()
    {
        await Do(DeviceTask.Program);
        _device.IsBroken = true;
        Assert.Contains("is “error” instead of “unloaded”", (await Assert.ThrowsAsync<BusException>(() => Do(DeviceTask.Program))).Message, StringComparison.Ordinal);
        // The address stays.
        Assert.Equal("A---", Flags);
        await Do(DeviceTask.Program);
        Assert.Equal("APpg", Flags);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        _link.Received += t => { if (t.Service == Service.MemoryWrite) stop.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Do(DeviceTask.Parameters, cancel: stop.Token));
        Assert.Equal("AP-g", Flags);
    }

    [Fact]
    public async Task Another_device_is_left_alone()
    {
        Two.SetAttributeValue("SerialNumber", Convert.ToBase64String([0, 0xFA, 9, 9, 9, 9]));
        var e = await Assert.ThrowsAsync<BusException>(() => Do(DeviceTask.Program));
        Assert.Equal("The serial number of 1.1.2 does not match the project (00FA:01020304 instead of 00FA:09090909). If the device was replaced, download its individual address first.", e.Message);
        Two.SetAttributeValue("SerialNumber", null);

        _bus.Devices[0] = new VirtualDevice(0x1102) { Mask = 0x0705 }.Empty(Serial);
        Assert.Contains("does not match the device type in the project", (await Assert.ThrowsAsync<BusException>(() => Do(DeviceTask.Program))).Message, StringComparison.Ordinal);
        Assert.Equal("----", Flags);
        Assert.DoesNotContain(_bus.All, t => t.Service is Service.MemoryWrite or Service.PropertyValueWrite);
    }

    /// <summary>
    /// A key may be known for the address of a device that has none in the project: from a keyring, or from another device that
    /// had the address before. The device may have it or not.
    /// </summary>
    [Theory]
    [InlineData(DeviceTask.Program, true, "Loaded")] [InlineData(DeviceTask.Program, false, "Loaded")]
    [InlineData(DeviceTask.Compare, true, "Not loaded: ")] [InlineData(DeviceTask.Compare, false, "Not loaded: ")]
    [InlineData(DeviceTask.Overwrite, false, "Individual address 1.1.2 assigned")]
    public async Task A_key_that_the_project_does_not_have_is_no_obstacle(DeviceTask task, bool hasKey, string end)
    {
        var (key, at) = (new byte[16], (ushort)(task == DeviceTask.Overwrite ? 0x1105 : 0x1102));
        _bus.Devices[0] = new VirtualDevice(at) { ToolKey = hasKey ? key : null }.Empty(Serial);
        // Secured telegrams are long.
        await using var link = new VirtualLink(_bus, hasKey ? 55 : 15) { Security = new() };
        link.Security!.SetToolKey(at, key);
        Assert.StartsWith(end, await new DeviceJob(_file, Two, task, task == DeviceTask.Overwrite ? at : null).Run(link, cancel: Cancel), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Addresses_are_given_without_anybody_at_the_device()
    {
        var other = new VirtualDevice(0x1105).Empty(0, 0xFA, 7, 7, 7, 7);
        _bus.Devices[0] = other;
        Assert.Equal("Individual address 1.1.2 assigned", await Do(DeviceTask.Overwrite, 0x1105));
        Assert.Equal((0x1102, false, "A---"), (other.Address, other.IsProgramming, Flags));

        // Nobody else may have the address, and nothing is left in programming mode.
        var third = new VirtualDevice(0x1106).Empty(0, 0xFA, 8, 8, 8, 8);
        _bus.Devices.Add(third);
        Assert.Equal("Individual address 1.1.2 is already in use by another device.", (await Assert.ThrowsAsync<BusException>(() => Do(DeviceTask.Overwrite, 0x1106))).Message);
        Assert.Equal((0x1106, false), (third.Address, third.IsProgramming));
        _bus.Devices.Remove(third);

        // It is known by its serial number from now on.
        await using (var d = new BusDevice(_link, 0x1102)) await d.WriteProperty(0, 54, 1, 1, [1], Cancel);
        await _link.GiveAddress(0x1107, tell: null, cancel: Cancel);
        Assert.Equal((0x1107, true), (other.Address, other.IsProgramming));
        Assert.Equal("Individual address 1.1.2 assigned", await Do(DeviceTask.AddressBySerial));
        Assert.Equal((0x1102, false), (other.Address, other.IsProgramming));
        other.Set(0, 11, 22, 6, 1, 1, 1, 1, 1, 1);
        Assert.Equal("No device with serial number 00FA:07070707 responds.", (await Assert.ThrowsAsync<BusException>(() => Do(DeviceTask.AddressBySerial))).Message);
    }

    /// <summary>Others that answer are waited for, and it is looked whether the address is free. Both take seconds, so both are done at the same time.</summary>
    [Theory, InlineData(DeviceTask.Address), InlineData(DeviceTask.Overwrite)]
    public async Task Whoever_gives_an_address_waits_only_once(DeviceTask task)
    {
        // With such an interface an address is free when nobody has answered for a while.
        _bus.AcknowledgesAll = true;
        var device = new VirtualDevice(0x1105) { IsProgramming = task == DeviceTask.Address }.Empty(Serial);
        _bus.Devices[0] = device;
        var time = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("Individual address 1.1.2 assigned", await Do(task, 0x1105));
        Assert.Equal((0x1102, false, "A---"), (device.Address, device.IsProgramming, Flags));
        Assert.InRange(time.Elapsed.TotalSeconds, 3, 7);
    }

    /// <summary>Some need a moment after their programming mode was turned on, some a long one, and some are not in it any more when they have their address.</summary>
    [Theory, InlineData(50, false, 1), InlineData(1000, false, 2), InlineData(0, true, 1)]
    public async Task Not_every_device_takes_an_address_at_once(int time, bool isOnce, int writes)
    {
        var device = new VirtualDevice(0x1105) { ProgrammingTime = time, IsProgrammedOnce = isOnce }.Empty(Serial);
        _bus.Devices[0] = device;
        Assert.Equal("Individual address 1.1.2 assigned", await Do(DeviceTask.Overwrite, 0x1105));
        Assert.Equal((0x1102, false, "A---"), (device.Address, device.IsProgramming, Flags));
        Assert.Equal(writes, _bus.All.Count(t => t.Service == Service.IndividualAddressWrite));
    }

    /// <summary>The address counts as taken only when it is so at the end: a broken device may be taken off while its successor is waited for.</summary>
    [Fact]
    public async Task A_device_can_be_replaced_while_the_button_is_waited_for()
    {
        var next = new VirtualDevice(0xFFFF) { IsProgramming = true }.Empty(0, 0xFA, 9, 9, 9, 9);
        _bus.Devices.Add(next);
        Assert.Equal("Individual address 1.1.2 is already in use by another device.", (await Assert.ThrowsAsync<BusException>(() => Do(DeviceTask.Address))).Message);
        Assert.Equal((0xFFFF, "----"), (next.Address, Flags));

        next.IsProgramming = false;
        var work = Do(DeviceTask.Address);
        await Task.Delay(500, Cancel);
        lock (_bus) { _bus.Devices.Remove(_device); next.IsProgramming = true; }
        Assert.Equal("Individual address 1.1.2 assigned", await work);
        Assert.Equal((0x1102, "A---"), (next.Address, Flags));
    }

    /// <summary>What the project has noted was loaded into the device before. The next one has nothing of it, so a part is not enough for it.</summary>
    [Theory, InlineData(DeviceTask.Address, false), InlineData(DeviceTask.Overwrite, false), InlineData(DeviceTask.All, true)]
    public async Task Nothing_counts_as_loaded_in_a_device_that_comes_in_the_place_of_another(DeviceTask task, bool isStopped)
    {
        await Do(DeviceTask.Program);
        // The very same one keeps what it has when it gets its address once more.
        Assert.Equal("Individual address 1.1.2 assigned", await Do(DeviceTask.Address, cancel: await Press()));
        Assert.Equal("APpg", Flags);
        _file.History.Quietly(() => Two.SetAttributeValue("LoadedImage", "old"));

        var next = new VirtualDevice(0xFFFF) { IsProgramming = task != DeviceTask.Overwrite }.Empty(0, 0xFA, 9, 9, 9, 9);
        lock (_bus) { _bus.Devices.Remove(_device); _bus.Devices.Add(next); }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        // It has its address, and starts again.
        if (isStopped) _link.Received += t => { if (t.Service == Service.Restart) stop.Cancel(); };
        var work = Do(task, 0xFFFF, stop.Token);
        if (isStopped) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
        else Assert.Equal("Individual address 1.1.2 assigned", await work);
        Assert.Equal((0x1102, "A---", null), (next.Address, Flags, (string?)Two.Attribute("LoadedImage")));
        Assert.Equal("Loaded", await Do(DeviceTask.Partial));
        Assert.Equal("APpg", Flags);
    }

    /// <summary>That is told for as long as it is so, for otherwise nobody would see it. And who has pressed one button sees at once that it was noticed.</summary>
    [Fact]
    public async Task Two_devices_in_programming_mode_wait_until_only_one_is()
    {
        var (one, two) = (new VirtualDevice(0xFFFF).Empty(0, 0xFA, 8, 8, 8, 8), new VirtualDevice(0xFFFF) { IsProgramming = true }.Empty(0, 0xFA, 9, 9, 9, 9));
        lock (_bus) { _bus.Devices.Clear(); _bus.Devices.AddRange([one, two]); one.IsProgramming = true; }
        const string Press = "Press the programming button of device 1.1.2", Both = "2 devices in programming mode, only one is allowed";
        string[] Told() { lock (_told) return [.. _told]; }
        var work = Do(DeviceTask.Address);
        // This is the second time that it asks.
        await Task.Delay(4500, Cancel);
        Assert.Equal([Press, "1 device in programming mode", Both], Told());
        lock (_bus) one.IsProgramming = false;
        Assert.Equal("Individual address 1.1.2 assigned", await work);
        Assert.Equal((0xFFFF, 0x1102), (one.Address, two.Address));
        Assert.Equal([Press, "1 device in programming mode", Both, "Individual address 1.1.2 assigned, restarting the device"], Told());
    }

    /// <summary>New devices are all at the same address. Who talks to one of them talks to all of them, and all would get the address.</summary>
    [Fact]
    public async Task One_of_several_new_devices_gets_its_address_only_with_its_button()
    {
        VirtualDevice[] some = [new VirtualDevice(0xFFFF).Empty(0, 0xFA, 8, 8, 8, 8), new VirtualDevice(0xFFFF).Empty(0, 0xFA, 9, 9, 9, 9)];
        _bus.Devices.Clear();
        _bus.Devices.AddRange(some);
        Assert.Equal("2 devices have the individual address 15.15.255, only one is allowed. Use the programming button instead.", (await Assert.ThrowsAsync<BusException>(() => Do(DeviceTask.Overwrite, 0xFFFF))).Message);
        Assert.All(some, d => Assert.Equal((0xFFFF, false), (d.Address, d.IsProgramming)));
        Assert.Equal("----", Flags);
        _bus.Devices.Remove(some[1]);
        Assert.Equal("Individual address 1.1.2 assigned", await Do(DeviceTask.Overwrite, 0xFFFF));
        Assert.Equal((0x1102, false), (some[0].Address, some[0].IsProgramming));
    }

    /// <summary>Nobody has pressed its button. If its programming mode stayed on, it would take the next address that is given to a device.</summary>
    /// <param name="isLate">The device has its address already, and has not said so yet.</param>
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_new_device_is_not_left_in_programming_mode_when_its_address_is_stopped(bool isLate)
    {
        var fresh = new VirtualDevice(0xFFFF).Empty(0, 0xFA, 8, 8, 8, 8);
        lock (_bus) { _bus.Devices.Clear(); _bus.Devices.Add(fresh); }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var work = new DeviceJob(_file, Two, DeviceTask.Overwrite, 0xFFFF).Run(new VirtualLink(_bus) { AnswerTime = TimeSpan.FromSeconds(0.5) }, new Telling(_told), stop.Token);
        while (!(isLate ? fresh.Address != 0xFFFF : fresh.IsProgramming) && !work.IsCompleted) await Task.Delay(20, Cancel);
        if (!isLate) await Task.Delay(1000, Cancel);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
        Assert.Equal((isLate ? 0x1102 : 0xFFFF, false), (fresh.Address, fresh.IsProgramming));
    }

    /// <summary>Somebody may have pressed the button of another product, and a device that refuses a program does not say why.</summary>
    [Fact]
    public async Task A_device_that_refuses_its_program_may_be_another_product()
    {
        const string Hint = " The device may be a different product than in the project.";
        async Task<string> Refused(DeviceTask task, VirtualDevice by, CancellationToken? cancel = null) =>
            (await Assert.ThrowsAsync<BusException>(() => { by.IsBroken = true; return Do(task, cancel: cancel); })).Message;
        Assert.Equal($"1.1.2: load state of the program is “error” instead of “unloaded”.{Hint}", await Refused(DeviceTask.Program, _device));
        await Do(DeviceTask.Program);
        // This one has shown already that it can do that.
        Assert.DoesNotContain(Hint, await Refused(DeviceTask.Parameters, _device), StringComparison.Ordinal);
        Assert.DoesNotContain(Hint, await Refused(DeviceTask.Unload, _device), StringComparison.Ordinal);

        // The project was loaded, but into another device. This one comes in its place.
        await Do(DeviceTask.Program);
        Assert.Equal("APpg", Flags);
        var next = new VirtualDevice(0xFFFF) { IsProgramming = true }.Empty(0, 0xFA, 9, 9, 9, 9);
        lock (_bus) { _bus.Devices.Remove(_device); _bus.Devices.Add(next); }
        Assert.EndsWith(Hint, await Refused(DeviceTask.All, next), StringComparison.Ordinal);
        Assert.Equal(0x1102, next.Address);
    }

    [Fact]
    public async Task A_device_can_be_unloaded()
    {
        await Do(DeviceTask.Program);
        Assert.Equal("Application unloaded", await Do(DeviceTask.Unload));
        Assert.All(Enumerable.Range(1, 4), i => Assert.Equal(0, _device.Properties[((byte)i, 5)].Data[0]));
        Assert.Equal(("A---", 0x1102), (Flags, _device.Address));
        Assert.Equal("Application and individual address unloaded", await Do(DeviceTask.UnloadAll));
        // It is free for any other place now, so nothing looks for it by its number any more.
        Assert.Equal(("----", 0xFFFF, null), (Flags, _device.Address, SerialOf(Two)));
        Assert.False(new DeviceJob(_file, Two, DeviceTask.All).KnowsSerial);
        Assert.Equal("Loaded", await Do(DeviceTask.All, cancel: await Press()));
        Assert.Equal(("APpg", 0x1102, Convert.ToBase64String(Serial)), (Flags, _device.Address, SerialOf(Two)));
    }

    private static string? SerialOf(XElement device) => (string?)device.Attribute("SerialNumber");

    /// <summary>Somebody takes a device off and builds it in at another place of the project.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_device_has_one_place_in_the_project(bool isDeleted)
    {
        await Do(DeviceTask.Program);
        Assert.Equal(("APpg", Convert.ToBase64String(Serial)), (Flags, SerialOf(Two)));
        if (isDeleted) _file.History.Do("Delete", () => Two.Remove());
        var one = _file.Data.Descendants(_file.Ns + "DeviceInstance").Single(d => (string?)d.Attribute("Address") == "1");
        var job = new DeviceJob(_file, one, DeviceTask.Address);
        Assert.Equal("Individual address 1.1.1 assigned", await job.Run(_link, cancel: await Press()));
        job.Note();
        if (isDeleted) _file.History.Undo();
        Assert.Equal((0x1101, Convert.ToBase64String(Serial)), (_device.Address, SerialOf(one)));
        // Otherwise a download of the other one would fetch it from there without a word.
        Assert.Equal(("----", null), (Flags, SerialOf(Two)));
    }

    /// <summary>Some lose their address only by their serial number, and others do not know that way. Of these some need a moment, and some are not in programming mode any more afterwards, so that nobody answers for the new address.</summary>
    [Theory, InlineData(true, false, 0), InlineData(false, false, 0), InlineData(false, true, 0), InlineData(false, true, 1000)]
    public async Task The_address_is_taken_in_the_way_that_the_device_knows(bool bySerial, bool isOnce, int time)
    {
        (_device.KeepsAnAddress, _device.IgnoresItsSerial, _device.IsProgrammedOnce, _device.ProgrammingTime) = (bySerial, !bySerial, isOnce, time);
        await Do(DeviceTask.Program);
        Assert.Equal("Application and individual address unloaded", await Do(DeviceTask.UnloadAll));
        Assert.Equal(("----", 0xFFFF, false), (Flags, _device.Address, _device.IsProgramming));
    }

    /// <summary>There are such devices. Nobody answers to the serial number then, and the other way takes three times as long.</summary>
    [Fact]
    public async Task A_device_may_hear_nothing_for_a_moment_after_it_was_unloaded()
    {
        await Do(DeviceTask.Program);
        (_device.RestTime, var before) = (150, _bus.All.Count);
        Assert.Equal("Application and individual address unloaded", await Do(DeviceTask.UnloadAll));
        Assert.Equal(("----", 0xFFFF), (Flags, _device.Address));
        Assert.DoesNotContain(_bus.All.Skip(before), t => t.Service is Service.IndividualAddressRead or Service.IndividualAddressWrite);
    }

    /// <summary>The master data tell how many levels of access a system has. Whoever gets the last one may only use the device.</summary>
    [Theory, InlineData(3), InlineData(15)]
    public async Task A_device_that_is_closed_with_a_key_is_told_and_left_alone(int lastLevel)
    {
        _bus.Devices[0] = new VirtualDevice(0x1102) { Key = 0x11223344, LastLevel = lastLevel }.Empty(Serial);
        async Task<string> Load(string? key, DeviceTask task = DeviceTask.Program)
        {
            _file.Data.Descendants(_file.Ns + "Installation").First().SetAttributeValue("BCUKey", key);
            try { return await Do(task); } catch (BusException e) { return e.Message; }
        }
        Assert.Equal("1.1.2 is protected with a BCU key that is not in the project.", await Load(null));
        Assert.Equal("1.1.2 refused the BCU key of the project.", await Load("1"));
        Assert.Empty(_bus.Changes);
        Assert.Equal("Loaded", await Load($"{0x11223344}"));
        Assert.Equal("No differences", await Load($"{0x11223344}", DeviceTask.Compare));
        Assert.Equal("1.1.2 is protected with a BCU key that is not in the project.", await Load(null, DeviceTask.Compare));
        // Some let everybody read, and that is enough to compare them.
        _bus.Devices[0] = new VirtualDevice(0x1102) { Key = 0x11223344, LastLevel = lastLevel, IsReadable = true }.Empty(Serial);
        Assert.Equal("Loaded", await Load($"{0x11223344}"));
        Assert.Equal("No differences", await Load(null, DeviceTask.Compare));
    }

    /// <summary>Somebody has pressed its button. There is no restart that would end that.</summary>
    [Fact]
    public async Task A_device_does_not_stay_in_programming_mode_when_it_is_unloaded()
    {
        await Do(DeviceTask.Program);
        var before = _device.Restarts;
        await Press();
        _device.Properties[(0, 54)].Data[0] = 1;
        await Do(DeviceTask.Unload);
        Assert.Equal((false, before), (_device.IsProgramming, _device.Restarts));
    }
}
