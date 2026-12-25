using System.IO.Compression;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using Line = Knx.Ets.Sdk.Project.Line;

namespace SixSeven.Sdk.Tests;

/// <summary>Two people set the same value at the same moment. The last one counts, both hear of it, and either can have the other one.</summary>
public sealed class SameValueTests : SeveralPeople
{
    private const string Channels = "M-00FA_A-0001-10-ABCD_P-1_R-1", Delay = "M-00FA_A-0001-10-ABCD_P-2_R-2";

    private readonly Dictionary<Someone, List<SameValues>> _same = [];

    private Someone[] Start(Model? model = null, params string[] others)
    {
        Serve();
        Someone[] all = [Begin(model: model), Attach(), .. others.Select(o => Attach(o))];
        foreach (var s in all) { _same[s] = []; s.Client.Crossed += _same[s].Add; }
        if (all.Length == 2) InOrder(all);
        return all;
    }

    private static string Told(SameValues s) => $"{s.Other}{(s.IsOwn ? "" : " wins")}: {string.Join("; ", s.Values.Select(v => $"{v.What}, own {v.Own}, other {v.Other}"))}";
    private string[] Told(Someone s) => [.. _same[s].Select(Told)];
    private static void Set(Someone s, int device, string parameter, string value) => s.File.Configuration(s.Device(device).Xml)!.Set([new(parameter, value)], true);
    private static string Value(Someone s, int device, string parameter) => s.File.Configuration(s.Device(device).Xml)!.Values().FirstOrDefault(v => v.Key == parameter).Value ?? "as usual";

    [Fact]
    public void Two_names_for_one_device()
    {
        var all = Start();
        var (a, b) = (all[0], all[1]);
        a.Device(1).Name = "Lamp";
        b.Device(1).Name = "Light";
        // What else is done at the same moment has nothing to do with it.
        b.Device(1).Description = "Of Boris";
        a.Device(0).Name = "Another one";
        Same(a, b);
        Assert.Equal("Light", a.Device(1).Name);
        Assert.Equal(["Boris wins: Name of Device 1.1.2, own Lamp, other Light"], Told(a));
        Assert.Equal(["Anna: Name of Device 1.1.2, own Light, other Lamp"], Told(b));
        Assert.Equal("P-0001-0_DI-2", _same[a][0].Values[0].Id);
        // Whoever has changed it afterwards knew what was there.
        a.Device(1).Name = "Lantern";
        Same(a, b);
        Assert.Equal((1, 1), (_same[a].Count, _same[b].Count));
        // And it is too late then to have the old one back.
        Assert.False(_same[b][0].Turn());
        Assert.False(_same[a][0].Turn());
        Same(a, b);
        Assert.Equal("Lantern", b.Device(1).Name);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Either_can_have_the_other_one(bool isFirst)
    {
        var all = Start();
        var (a, b) = (all[0], all[1]);
        a.Device(1).Name = "Lamp";
        b.Device(1).Edit("Rename", () => { b.Device(1).Name = "Light"; b.Device(1).Description = "Of Boris"; });
        Same(a, b);
        Assert.True((isFirst ? _same[a] : _same[b])[0].Turn());
        Same(a, b);
        // The rest of the step stays.
        Assert.Equal(("Lamp", "Of Boris"), (b.Device(1).Name, a.Device(1).Description));
        var own = (isFirst ? a : b).File.History;
        Assert.Equal(isFirst ? "Put own value back" : "Take value of Anna", own.Undoable[^1].Description);
        // The step that it was taken from still counts as one that was not taken back.
        Assert.All(a.Client.Steps, s => Assert.Null(s.TakenBackBy));
        own.Undo();
        Same(a, b);
        Assert.Equal("Light", a.Device(1).Name);
        Assert.Equal((1, 1), (_same[a].Count, _same[b].Count));
    }

    /// <summary>To type a text takes a while, and somebody else may have set the same in the meantime. It is told as if both had done it at once.</summary>
    [Theory, InlineData(true, false), InlineData(false, false), InlineData(true, true), InlineData(false, true)]
    public void Who_was_typing_has_not_seen_what_came(bool isFirst, bool isAgain)
    {
        var all = Start();
        var (a, b) = (all[0], all[1]);
        var since = a.File.History.Time;
        b.Device(1).Edit("Describe", () => { b.Device(1).Description = "Of Boris"; b.Device(1).Comment = "Of Boris"; });
        Same(a, b);
        // Something else comes from him just then, so the step is done once more on top of that.
        if (isAgain) b.Device(0).Name = "Another one";
        a.File.History.Late(since, () => a.Device(1).Description = "By the door");
        Assert.Equal(["Boris: Description of Device 1.1.2 Two channels, own By the door, other Of Boris"], Told(a));
        Same(a, b);
        Assert.Equal(["Anna wins: Description of Device 1.1.2 Two channels, own Of Boris, other By the door"], Told(b));
        Assert.Equal((1, "By the door", "Of Boris"), (_same[a].Count, b.Device(1).Description, a.Device(1).Comment));
        Assert.True((isFirst ? _same[a] : _same[b])[0].Turn());
        Same(a, b);
        Assert.Equal(("Of Boris", "Of Boris"), (a.Device(1).Description, b.Device(1).Description));
        (isFirst ? a : b).File.History.Undo();
        Same(a, b);
        Assert.Equal("By the door", b.Device(1).Description);
        Assert.Equal((1, 1), (_same[a].Count, _same[b].Count));
    }

    [Fact]
    public void What_was_seen_before_the_typing_is_not_told()
    {
        var all = Start();
        var (a, b) = (all[0], all[1]);
        var since = a.File.History.Time;
        b.Device(1).Name = "Lamp";
        b.Device(1).Description = "Of Boris";
        Same(a, b);
        // It is another value of the same thing, or it was seen, or it is one's own.
        a.File.History.Late(since, () => a.Device(1).Comment = "To do");
        a.File.History.Late(a.File.History.Time, () => a.Device(1).Name = "Light");
        a.File.History.Late(since, () => a.Device(1).Name = "Lantern");
        // Nothing is changed by it.
        a.File.History.Late(since, () => a.Device(1).Description = "Of Boris");
        Same(a, b);
        Assert.Empty(_same[a]);
        Assert.Empty(_same[b]);
        // Alone nobody else has set anything.
        var alone = Sample.Open();
        alone.File.History.Late(0, () => alone.Project.Name = "Mine");
        Assert.Equal("Mine", alone.Project.Name);
    }

    /// <summary>A value that is as usual is not in the file at all.</summary>
    [Theory, InlineData("9", "7"), InlineData("5", "7"), InlineData("9", "5")]
    public void A_parameter_was_typed_while_somebody_has_set_it(string theirs, string typed)
    {
        var all = Start();
        var (a, b) = (all[0], all[1]);
        Set(a, 1, Delay, "3");
        Same(a, b);
        var since = a.File.History.Time;
        Set(b, 1, Delay, theirs);
        Same(a, b);
        a.File.History.Late(since, () => Set(a, 1, Delay, typed));
        Same(a, b);
        Assert.Equal([$"Boris: Delay of Device 1.1.2 Two channels, own {typed} s, other {theirs} s"], Told(a));
        Assert.Equal([$"Anna wins: Delay of Device 1.1.2 Two channels, own {theirs} s, other {typed} s"], Told(b));
        Assert.True(_same[a][0].Turn());
        Same(a, b);
        Assert.Equal(theirs == "5" ? "as usual" : theirs, Value(b, 1, Delay));
    }

    private void Type(Someone s, string parameter, string value) => s.File.History.Late(s.File.History.Time, () => Set(s, 0, parameter, value));

    /// <summary>What was typed can be taken back and done again like everything else, also when somebody works on something else meanwhile.</summary>
    [Theory, InlineData("1", "2"), InlineData("2", "1"), InlineData("3", "2"), InlineData("2", "3")]
    public void A_typed_parameter_is_taken_back(string before, string typed)
    {
        var all = Start(ThreeChoices());
        var (a, b) = (all[0], all[1]);
        var n = 0;
        void Look(string value)
        {
            b.Device(1).Name = $"Lamp {++n}";
            Same(a, b);
            Assert.Equal(value == "1" ? "as usual" : value, Value(b, 0, Channels));
        }
        if (before != "1") Set(a, 0, Channels, before);
        Look(before);
        Type(a, Channels, typed);
        Look(typed);
        for (var i = 0; i < 2; i++)
        {
            a.File.History.Undo();
            Look(before);
            a.File.History.Redo();
            Look(typed);
        }
        // It does not matter who does it.
        a.Device(1).Description = "Of Anna";
        Assert.True(b.Client.TakeBack([b.Client.Steps.Last(s => s.Description.Contains("parameters", StringComparison.Ordinal))]));
        Same(a, b);
        Assert.Equal(before == "1" ? "as usual" : before, Value(a, 0, Channels));
        a.Device(1).Description = "Of Anna too";
        b.File.History.Undo();
        Look(typed);
    }

    /// <summary>What was typed over something that is taken back later was taken back before, so that shows which was there first.</summary>
    [Theory, InlineData("1"), InlineData("3")]
    public void What_was_before_a_typed_parameter_shows_again(string typed)
    {
        var all = Start(ThreeChoices());
        var (a, b) = (all[0], all[1]);
        void Look(string value)
        {
            Same(a, b);
            Assert.Equal(value == "1" ? "as usual" : value, Value(b, 0, Channels));
        }
        Set(a, 0, Channels, "2");
        Same(a, b);
        // The step has something else in it that can be taken back.
        a.Device(0).Edit("Both", () => { a.Device(0).Name = "Lamp"; Type(a, Channels, typed); });
        Look(typed);
        var other = typed == "1" ? "3" : "1";
        Set(b, 0, Channels, other);
        Look(other);
        Assert.True(b.Client.TakeBack([b.Client.Steps.Single(s => s.Description == "Both")]));
        Look(other);
        Assert.True(a.Client.TakeBack([a.Client.Steps.Single(s => s.By == "Boris" && s.Description == "Change parameters of device")]));
        Look("2");
    }

    /// <summary>Somebody has taken a parameter back to its usual value, and what was there before is of no use any more.</summary>
    [Fact]
    public void Nothing_is_left_of_a_parameter_that_cannot_come_back()
    {
        var all = Start(ThreeChoices());
        var (a, b) = (all[0], all[1]);
        Set(a, 0, Channels, "2");
        Set(b, 0, Channels, "3");
        Same(a, b);
        Set(b, 0, Channels, "1");
        Same(a, b);
        Assert.False(_same[a][0].Turn());
        Same(a, b);
        Assert.Equal("as usual", Value(a, 0, Channels));
    }

    /// <summary>One of the choices of a parameter brings a group object, so what follows from it has to change with it.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void A_parameter_with_what_follows_from_it(bool isFirst)
    {
        var all = Start(ThreeChoices());
        var (a, b) = (all[0], all[1]);
        Assert.Equal(1, a.Device(0).ActiveComObjectInstanceRefs.Count);
        Set(a, 0, Channels, "2");
        Set(b, 0, Channels, "3");
        Same(a, b);
        Assert.Equal(("3", 1), (Value(a, 0, Channels), a.Device(0).ActiveComObjectInstanceRefs.Count));
        Assert.Equal(["Boris wins: Channels of Device 1.1.1 Switch 2-fold, own two, other three"], Told(a));
        Assert.Equal(["Anna: Channels of Device 1.1.1 Switch 2-fold, own three, other two"], Told(b));
        Assert.True((isFirst ? _same[a] : _same[b])[0].Turn());
        Same(a, b);
        Assert.Equal(("2", 2, 2), (Value(b, 0, Channels), a.Device(0).ActiveComObjectInstanceRefs.Count, b.Device(0).ActiveComObjectInstanceRefs.Count));
        (isFirst ? a : b).File.History.Undo();
        Same(a, b);
        Assert.Equal(("3", 1), (Value(b, 0, Channels), a.Device(0).ActiveComObjectInstanceRefs.Count));
    }

    /// <summary>A value that is as usual is not in the file at all.</summary>
    [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public void One_of_them_gives_the_usual_value(bool isUsualLast, bool isFirst)
    {
        var all = Start();
        var (a, b) = (all[0], all[1]);
        Set(a, 1, Delay, "7");
        Same(a, b);
        Set(a, 1, Delay, isUsualLast ? "9" : "5");
        Set(b, 1, Delay, isUsualLast ? "5" : "9");
        Same(a, b);
        Assert.Equal(isUsualLast ? "as usual" : "9", Value(a, 1, Delay));
        var (own, other) = isUsualLast ? ("9 s", "5 s") : ("5 s", "9 s");
        Assert.Equal([$"Boris wins: Delay of Device 1.1.2 Two channels, own {own}, other {other}"], Told(a));
        Assert.Equal([$"Anna: Delay of Device 1.1.2 Two channels, own {other}, other {own}"], Told(b));
        Assert.True((isFirst ? _same[a] : _same[b])[0].Turn());
        Same(a, b);
        Assert.Equal(isUsualLast ? "9" : "as usual", Value(b, 1, Delay));
    }

    /// <summary>The line was broken, and in the meantime others have set the same. Only those who have are told.</summary>
    [Fact]
    public void After_a_broken_line()
    {
        var all = Start(null, "Clara");
        var (a, b, c) = (all[0], all[1], all[2]);
        a.Client.Cut();
        a.Client.Pump();
        a.Device(1).Edit("Rename", () => { a.Device(1).Name = "Of Anna"; a.Device(1).Description = "Of Anna"; a.Device(1).Comment = "Of Anna"; });
        // It was set twice here, and the last one counts.
        a.Device(1).Name = "Of Anna too";
        b.Device(1).Name = "Of Boris";
        Same(b, c);
        c.Device(1).Description = "Of Clara";
        Same(a, b, c);
        Assert.Equal(("Of Anna too", "Of Anna"), (c.Device(1).Name, b.Device(1).Description));
        Assert.Equal(["Anna wins: Name of Device 1.1.2, own Of Boris, other Of Anna"], Told(b));
        Assert.Equal(["Anna wins: Description of Device 1.1.2 Of Anna, own Of Clara, other Of Anna"], Told(c));
        Assert.Equal(["Boris: Name of Device 1.1.2, own Of Anna, other Of Boris", "Clara: Description of Device 1.1.2 Of Anna, own Of Anna, other Of Clara"], Told(a).Order());
        Assert.True(_same[c][0].Turn());
        // The name was set once more, so there is no way back to that of Boris by itself.
        Assert.False(_same[b][0].Turn());
        Same(a, b, c);
        Assert.Equal(("Of Anna too", "Of Clara", "Of Anna"), (a.Device(1).Name, a.Device(1).Description, b.Device(1).Comment));
    }

    /// <summary>Nobody is asked about something where there was no choice.</summary>
    [Fact]
    public void What_is_put_together_is_not_told()
    {
        var all = Start();
        var (a, b) = (all[0], all[1]);
        foreach (var (s, name) in new[] { (a, "Hall"), (b, "Everything off") })
        {
            var address = s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == name);
            s.Device(1).ComObjectInstanceRefs.Of<ComObjectInstanceRef>().First().Link(address);
            s.Device(0).Comment = "The same";
            Set(s, 0, Channels, "2");
        }
        Same(a, b);
        Assert.Empty(Told(a).Concat(Told(b)));
    }

    // ------------------------------------------------------------ what a step has done

    private static string[] Report(Someone s) => [.. s.Client.Steps.Last(t => t.Description.Length > 0).Report(out _).Select(t => t.Text)];

    [Fact]
    public void A_step_tells_what_it_has_changed()
    {
        var all = Start();
        var (a, b) = (all[0], all[1]);
        string[] After(Action work)
        {
            work();
            Same(a, b);
            // Whoever has done it reads the same as the others.
            Assert.Equal(Report(a), Report(b));
            return Report(b);
        }
        var (one, two) = (a.Device(0), a.Device(1));
        var object1 = one.ComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
        GroupAddress Address(string name) => a.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == name);
        var area = a.All.Areas.Of<Area>().First();

        Assert.Equal(["Device 1.1.1 Lamp: Name: nothing → Lamp"], After(() => one.Name = "Lamp"));
        Assert.Equal("Change name of device", a.File.History.Undoable[^1].Description);
        Assert.Equal(["Device 1.1.1 Light: Name: Lamp → Light; Comment: nothing → Here"], After(() => one.Edit("Two values", () => { one.Name = "Light"; one.Comment = "Here"; })));
        Assert.Equal(["Device 1.1.2 Two channels: Delay: 5 s → 7 s"], After(() => Set(a, 1, Delay, "7")));
        Assert.Equal(["Device 1.1.1 Light: Object 1 links: 0/0/1, 2/1/1 → 0/0/1, 2/1/1, 0/0/2"], After(() => object1.Link(Address("Hall"))));
        Assert.Equal(["New: Line 1.2 Upstairs"], After(() => area.Lines.Add("Upstairs", 1)));
        var line = area.Lines.Of<Line>().Last();
        Assert.Equal(["Device 1.2.2 Two channels: Moved from Line 1.1 Living to Line 1.2 Upstairs"], After(() => line.Link([two])));
        Assert.Equal(["Device 1.1.1 Light: Taken out of Room Kitchen"], After(() => Workplace(a, "Kitchen").Unlink([one])));
        Assert.Equal(["Device 1.1.1 Light: Put into Room Kitchen"], After(() => Workplace(a, "Kitchen").Link([one])));
        Assert.Equal(["Gone: Group address 0/0/2 Hall", "Device 1.1.1 Light: Object 1 links: 0/0/1, 2/1/1, 0/0/2 → 0/0/1, 2/1/1", "Device 1.2.2 Two channels: Object 2 links: 0/0/2 → nothing"], After(() => a.Delete(Address("Hall"))));
        Assert.Equal(["Gone: Line 1.2 Upstairs"], After(() => a.Delete(line)));
        Assert.True(a.Client.TakeBack([a.Client.Steps.Last(s => s.CanTakeBack)]));
        Same(a, b);
        Assert.Equal(["New: Line 1.2 Upstairs"], Report(b));
        // What was deleted by others can be found by whoever had it in front of them.
        a.Delete(a.Device(0));
        Same(a, b);
        Assert.Equal("Delete", b.Client.WhoHasDeleted("P-0001-0_DI-1")?.Description);
        Assert.Null(a.Client.WhoHasDeleted("P-0001-0_DI-1"));
        Assert.Null(b.Client.WhoHasDeleted("P-0001-0_DI-2"));
    }

    private static BuildingPart Workplace(Someone s, string name) => s.All.Buildings.Of<BuildingPart>().SelectMany(p => p.BuildingParts.Of<BuildingPart>().Prepend(p)).Single(p => p.Name == name);

    [Theory]
    [InlineData("LineCollection.Add", "Add line")]
    [InlineData("GroupAddressCollection.Copy", "Copy group address")]
    [InlineData("Device.IpConfig", "Change IP config of device")]
    [InlineData("Project.GroupAddressStyle", "Change group address style of project")]
    [InlineData("ComObjectInstanceRef.Unlink", "Unlink group object")]
    [InlineData("Segment.Link", "Move devices to line")]
    [InlineData("Import", "Import")]
    [InlineData("Set all of v1.2", "Set all of v1.2")]
    public void Steps_without_a_name_get_one(string name, string wanted) => Assert.Equal(wanted, StepNames.Of(name));

    /// <summary>The project of the tests, and its program has a third choice.</summary>
    private static Model ThreeChoices()
    {
        var zip = Sample.Zip();
        var all = new MemoryStream();
        zip.CopyTo(all);
        using (var archive = new ZipArchive(all, ZipArchiveMode.Update, true))
            foreach (var entry in archive.Entries.Where(e => e.FullName.EndsWith("_A-0001-10-ABCD.xml", StringComparison.Ordinal)).ToList())
            {
                string text;
                using (var r = new StreamReader(entry.Open())) text = r.ReadToEnd();
                const string Two = """<Enumeration Text="two" Value="2" Id="M-00FA_A-0001-10-ABCD_PT-Channels_EN-2" />""";
                Assert.Contains(Two, text, StringComparison.Ordinal);
                var name = entry.FullName;
                entry.Delete();
                using var w = new StreamWriter(archive.CreateEntry(name).Open());
                w.Write(text.Replace(Two, Two + Two.Replace("two", "three", StringComparison.Ordinal).Replace("\"2\"", "\"3\"", StringComparison.Ordinal).Replace("EN-2", "EN-3", StringComparison.Ordinal), StringComparison.Ordinal));
            }
        all.Position = 0;
        return new(KnxProject.Open(all)) { Language = new("en-US") };
    }
}
