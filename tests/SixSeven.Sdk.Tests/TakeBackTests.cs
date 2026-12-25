using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Common.Types.Strategies;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Core.Sessions;
using Line = Knx.Ets.Sdk.Project.Line;

namespace SixSeven.Sdk.Tests;

/// <summary>Someone takes back what somebody else has done, or a step of their own that is not the last one.</summary>
public sealed class TakeBackTests : SeveralPeople
{
    private static Line NewLine(Someone s, string name) => (Line)s.All.Areas.Of<Area>().First().Lines.Add(name, 1).Single();
    private static Line? Line(Someone s, string name) => s.All.Areas.Of<Area>().SelectMany(a => a.Lines.Of<Line>()).SingleOrDefault(l => l.Name == name);
    private static Device Two(Someone s) => s.All.AllDevices.Of<Device>().Single(d => d.Id == "P-0001-0_DI-2");
    private static string[] Told(Someone s) => [.. s.Heard.Where(h => h.StartsWith("gone ", StringComparison.Ordinal) || h.StartsWith("met ", StringComparison.Ordinal))];
    /// <summary>The last steps with a name, the oldest first.</summary>
    private static SessionStep[] Last(Someone s, int count) => [.. s.Client.Steps.Where(t => t.Description.Length > 0).TakeLast(count)];
    /// <summary>What was done, and who has taken it back.</summary>
    private static string[] Steps(Someone s) => [.. s.Client.Steps.Where(t => t.Description.Length > 0).Select(t => t.TakenBackBy is { } by ? $"{t.Description} ({by})" : t.Description)];

    [Fact]
    public void What_somebody_else_has_done_is_taken_back()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        b.Device(0).Edit("Rename", () => { b.Device(0).Name = "From Boris"; b.Device(0).Description = "This too"; });
        Same(a, b);
        a.Device(0).Comment = "From Anna";
        // It does not matter whether they are still there.
        b.Client.Dispose();
        Assert.Equal(["Rename", "Boris"], [Last(a, 2)[0].Description, Last(a, 2)[0].By]);
        Assert.True(a.Client.TakeBack([Last(a, 2)[0]]));
        Assert.Empty(Told(a));
        var c = Attach("Clara");
        Same(a, c);
        Assert.Equal(("", "", "From Anna"), (c.Device(0).Name, c.Device(0).Description ?? "", c.Device(0).Comment));
        Assert.Equal(["Rename (Anna)", "Change comment of device", "Take back “Rename” of Boris"], Steps(c));
        Assert.Equal("Rename (Anna)", Steps(a)[0]);
        // It is a step of the one who has done it.
        a.File.History.Undo();
        Same(a, c);
        Assert.Equal(("From Boris", "This too"), (c.Device(0).Name, c.Device(0).Description));
        Assert.Equal(["Rename", "Change comment of device", "Take back “Rename” of Boris (Anna)", "Undo Take back “Rename” of Boris"], Steps(c));
        a.File.History.Redo();
        Same(a, c);
        Assert.Equal("", c.Device(0).Name);
        Assert.Equal(["Rename (Anna)", "Change comment of device", "Take back “Rename” of Boris (Anna)", "Undo Take back “Rename” of Boris", "Redo Take back “Rename” of Boris"], Steps(c));
    }

    [Fact]
    public void What_was_built_on_it_stays()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        NewLine(b, "First");
        Same(a, b);
        Line(a, "First")!.Link([Two(a)]);
        Assert.False(a.Client.TakeBack([a.Client.Steps.Single(s => s.By == "Boris" && s.CanTakeBack)]));
        Assert.Equal(["gone Take back “Add line” of Boris: Line 1.2 First stays. You have worked on it since."], Told(a));
        Same(a, b);
        Assert.Equal("First", Two(b).Line.Name);
        // The same for a third one.
        var c = Attach("Clara");
        Assert.False(c.Client.TakeBack([c.Client.Steps.Single(s => s.By == "Boris" && s.CanTakeBack)]));
        Assert.Equal(["gone Take back “Add line” of Boris: Line 1.2 First stays. Anna has worked on it since."], Told(c));
        // Together with what was built on it, it goes.
        Assert.True(c.Client.TakeBack(Last(c, 2)));
        Same(a, b, c);
        Assert.Equal((null, "Living"), (Line(a, "First"), Two(b).Line.Name));
        Assert.Equal("Take back 2 steps", c.File.History.Undoable[^1].Description);
        c.File.History.Undo();
        Same(a, b, c);
        Assert.Equal("First", Two(a).Line.Name);
    }

    /// <summary>
    /// One step puts a device into a line or into a house, and takes that away. The way back leads through the place that was
    /// taken away, also when others were faster: the device is where it was before the step.
    /// </summary>
    [Theory, InlineData(true, false), InlineData(true, true), InlineData(false, false), InlineData(false, true)]
    public async Task The_way_back_leads_through_what_is_gone(bool isLine, bool isMet)
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        BuildingPart? House(Someone s, string name) => s.All.Buildings.Of<BuildingPart>().SingleOrDefault(p => p.Name == name);
        string Place(Someone s) => s.All.AllDevices.Of<Device>().SingleOrDefault(d => d.Id == "P-0001-0_DI-2") is not { } d ? "gone"
            : $"{d.Line?.Name} {string.Join(", ", s.All.Buildings.Of<BuildingPart>().Where(p => p.Devices.Of<Device>().Contains(d)).Select(p => p.Name))} {VirtualHouse.Marks(d.Xml)}";
        // Something comes from Anna while the last step of Boris is on its way.
        void Meet(string name)
        {
            if (!isMet) return;
            a.Device(0).Name = name;
            b.Wait(() => b.Device(0).Name == name);
            b.Client.IsSlow = false;
        }
        NewLine(a, "First");
        a.All.Buildings.Add("Garage", BuildingPartType.Building);
        a.All.Buildings.Add("Shed", BuildingPartType.Building);
        House(a, "Garage")!.Link(Two(a));
        await house.Load(a.File, Two(a).Xml);
        Same(a, b);
        Assert.Equal("Living Garage APpg", Place(b));

        b.Client.IsSlow = isMet;
        b.All.Edit("Move and delete", () =>
        {
            if (isLine) Line(b, "First")!.Link([Two(b)]); else House(b, "Shed")!.Link(Two(b));
            b.Model.Remove([isLine ? Line(b, "First")!.Xml : House(b, "Shed")!.Xml]);
        });
        Meet("One");
        Same(a, b);
        Assert.Equal(isLine ? "gone" : "Living  APpg", Place(a));
        // Its mark went off before it went.
        if (isLine) Assert.Contains(b.File.History.Undoable[^1].Edits, e => e is ValueEdit { Name.LocalName: "IndividualAddressLoaded", To: null });
        b.Client.IsSlow = isMet;
        b.File.History.Undo();
        Meet("Two");
        Same(a, b);
        Assert.Empty(Told(b));
        Assert.Equal(("Living Garage", true), (Place(a)[..^5], Line(a, "First") != null && House(a, "Shed") != null));
        Assert.Empty(await house.Wrong(a.File));
        b.Client.IsSlow = isMet;
        b.File.History.Redo();
        Meet("Three");
        Same(a, b);
        Assert.Empty(Told(b));
        Assert.Equal(isLine ? "gone" : "Living ", isLine ? Place(a) : Place(a)[..^5]);
    }

    /// <summary>All that somebody has done goes at once, and what others have done in the meantime does not.</summary>
    [Fact]
    public void All_steps_of_one_go()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach("Agent"));
        var before = a.Contents;
        NewLine(b, "First");
        Line(b, "First")!.Description = "Of the agent";
        Line(b, "First")!.Link([Two(b)]);
        NewLine(b, "Second");
        b.Group.GroupAddresses.Add("New", 2);
        Same(a, b);
        b.Client.Dispose();
        a.Client.Pump();
        var steps = a.Client.Steps.Where(s => s.By == "Agent").ToList();
        Assert.True(a.Client.TakeBack(steps));
        Assert.Empty(Told(a));
        Assert.Equal((1, "Living", 3), (a.All.Areas.Of<Area>().First().Lines.Count, Two(a).Line.Name, a.Groups.Count()));
        Assert.Equal("Take back 5 steps of Agent", a.File.History.Undoable[^1].Description);
        Assert.All(steps, s => Assert.False(s.CanTakeBack));
        a.File.History.Undo();
        // It is as before. Now somebody works on one of them.
        Line(a, "Second")!.Name = "Mine";
        Assert.True(a.Client.TakeBack(steps));
        Assert.Equal(["met Take back 5 steps of Agent: Line 1.3 Mine stays. You have worked on it since."], Told(a));
        var c = Attach("Clara");
        Same(a, c);
        // Only that one is still there, and nothing of the others.
        Assert.Equal([false, false, false, true, false], c.Client.Steps.Where(s => s.By == "Agent").Select(s => s.TakenBackBy == null));
        Assert.Equal(["Living", "Mine"], a.All.Areas.Of<Area>().First().Lines.Of<Line>().Select(l => l.Name));
        Assert.NotEqual(before, a.Contents);
    }

    /// <summary>Of three steps of the same one the first and the last go. What is between them stays, and what it needs.</summary>
    [Fact]
    public void What_is_between_them_stays()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        NewLine(b, "First");
        Line(b, "First")!.Description = "This stays";
        Line(b, "First")!.Name = "This goes";
        Same(a, b);
        var steps = Last(a, 3);
        Assert.True(a.Client.TakeBack([steps[0], steps[2]]));
        Assert.Equal(["met Take back 2 steps of Boris: Line 1.2 First stays. Boris has worked on it since."], Told(a));
        Same(a, b);
        Assert.Equal("This stays", Line(b, "First")!.Description);
    }

    [Fact]
    public void An_own_step_that_is_not_the_last()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.Device(0).Name = "One";
        a.Device(1).Name = "Two";
        Same(a, b);
        Assert.True(a.Client.TakeBack([Last(a, 2)[0]]));
        Same(a, b);
        Assert.Equal(("", "Two"), (b.Device(0).Name, b.Device(1).Name));
        // All goes back in order.
        a.File.History.UndoTo(a.File.History.Undoable[0]);
        Same(a, b);
        Assert.Equal(("", "Two channels"), (b.Device(0).Name, b.Device(1).Name));
    }

    /// <summary>What somebody has taken back comes again.</summary>
    [Fact]
    public void Taking_back_can_be_taken_back()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.Device(0).Name = "One";
        Same(a, b);
        Assert.True(b.Client.TakeBack(Last(b, 1)));
        Same(a, b);
        Assert.Equal("", a.Device(0).Name);
        Assert.True(a.Client.TakeBack(Last(a, 1)));
        Same(a, b);
        Assert.Equal("One", b.Device(0).Name);
        Assert.Equal(["Change name of device", "Take back “Change name of device” of Anna (Anna)", "Take back “Take back “Change name of device” of Anna” of Boris"], Steps(b));
        a.File.History.Undo();
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("", b.Device(0).Name);
        Assert.Equal(["Change name of device (Anna)", "Take back “Change name of device” of Anna", "Take back “Take back “Change name of device” of Anna” of Boris (Anna)"], Steps(b)[..3]);
    }

    /// <summary>An agent has worked at night, has saved and is gone. In the morning somebody looks at what it has done.</summary>
    [Fact]
    public void Steps_outlive_a_save()
    {
        var path = Path.Combine(_folder, "house.knxproj");
        using (var server = Serve())
        {
            var agent = Begin("Agent");
            agent.Device(0).Name = "First";
            agent.Client.Save(path);
            agent.Device(1).Name = "Second";
            agent.Client.Save(path);
            agent.Client.Dispose();
            Assert.False(_store.Find("house")!.IsChanged);
        }
        Assert.False(_store.Find("house")!.IsChanged);
        using var again = Serve();
        var a = Attach("Anna");
        Assert.False(a.File.IsChanged);
        Assert.Equal(["Change name of device", "Change name of device"], Steps(a));
        Assert.True(a.Client.TakeBack([Last(a, 2)[0]]));
        Same(a, Attach("Boris"));
        Assert.Equal(("", "Second"), (a.Device(0).Name, a.Device(1).Name));
        Assert.True(_store.Find("house")!.IsChanged);
        a.Client.Save(path);
        Assert.Equal(["", "Second"], new Model(KnxProject.Open(path)).Project.DefaultInstallation.AllDevices.Of<Device>().Select(d => d.Name));
    }

    /// <summary>What somebody has undone is no work, for nobody. The own steps count as before too.</summary>
    [Fact]
    public void What_was_undone_does_not_hold_anything()
    {
        using var server = Serve();
        var (a, b, c) = (Begin(), Attach(), Attach("Clara"));
        NewLine(a, "First");
        Same(a, b, c);
        Line(b, "First")!.Description = "Of Boris";
        b.File.History.Undo();
        Line(c, "First")!.Link([Two(c)]);
        c.File.History.Undo();
        c.File.History.Redo();
        c.File.History.Undo();
        Same(a, b, c);
        // Anna can undo it, although the others have been there.
        a.File.History.Undo();
        Assert.Empty(Told(a));
        a.File.History.Redo();
        Same(a, b, c);
        Assert.True(c.Client.TakeBack([c.Client.Steps.Last(s => s.CanTakeBack && s.By == "Anna")]));
        Assert.Empty(Told(c));
        Same(a, b, c);
        Assert.Null(Line(b, "First"));
        // What was done again after that counts.
        c.File.History.Undo();
        Same(a, b, c);
        Line(b, "First")!.Description = "Of Boris";
        b.File.History.Undo();
        b.File.History.Redo();
        Same(a, b, c);
        a.File.History.Undo();
        Assert.Equal(["gone Undo Add line: Line 1.2 First stays. Boris has worked on it since."], Told(a));
    }

    /// <summary>
    /// A device was moved, changed and deleted, and all of that is taken back at once. So it comes back, is changed, and goes to
    /// its old line. When somebody else was faster that is done once more in one piece, and what lies between must not get lost.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public void What_is_changed_on_the_way_counts_too(bool isMet)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        string Now(Someone s) => $"{Two(s).Name}, {Two(s).Line.Name}, {Two(s).Description}, {string.Join(" ", s.File.Configuration(Two(s).Xml)!.Values().Order())}, {Two(s).ActiveComObjectInstanceRefs.Count} objects";
        NewLine(a, "Second");
        var before = Now(a);
        Line(a, "Second")!.Link([Two(a)]);
        Two(a).Edit("Change", () =>
        {
            (Two(a).Name, Two(a).Description) = ("Another", "One channel");
            a.File.Configuration(Two(a).Xml)!.Set([new("M-00FA_A-0001-10-ABCD_P-1_R-1", "1")]);
        });
        Assert.NotEqual(before.Split(", ")[^1], Now(a).Split(", ")[^1]);
        a.Delete(Two(a));
        Same(a, b);
        b.Client.IsSlow = isMet;
        Assert.True(b.Client.TakeBack(Last(b, 3)));
        Assert.Equal(before, Now(b));
        if (isMet)
        {
            a.Device(0).Name = "Something else";
            b.Wait(() => b.Device(0).Name == "Something else");
            Assert.Equal(before, Now(b));
        }
        Same(a, b);
        Assert.Equal(before, Now(a));
        // The way back from that leads through the same.
        b.Client.IsSlow = isMet;
        b.File.History.Undo();
        if (isMet) { a.Device(0).Name = "And once more"; b.Wait(() => b.Device(0).Name == "And once more"); }
        Same(a, b);
        Assert.DoesNotContain(a.All.AllDevices.Of<Device>(), d => d.Id == "P-0001-0_DI-2");
        Assert.Empty(Told(b));
    }

    /// <summary>The same, and the place where it comes to is on its way itself: a line goes on to another area, and a room into another house.</summary>
    [Theory, InlineData(true, false), InlineData(true, true), InlineData(false, false), InlineData(false, true)]
    public void A_place_may_be_on_its_way_too(bool isLine, bool isMet)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        BuildingPart? House(Someone s, string name) => s.All.Buildings.Of<BuildingPart>().SelectMany(p => p.BuildingParts.Of<BuildingPart>().Append(p)).SingleOrDefault(p => p.Name == name);
        string Now(Someone s) => isLine ? $"{Line(s, "Second")?.Area.Name}: {string.Join(", ", Line(s, "Second")?.AllDevicesInLine.Of<Device>().Select(d => d.Id) ?? [])}"
            : $"{(House(s, "Garage")?.Xml.Parent is { Name.LocalName: "Space" or "BuildingPart" } p ? (string?)p.Attribute("Name") : "nowhere")}: {string.Join(", ", House(s, "Garage")?.Devices.Of<Device>().Select(d => d.Id) ?? [])}";
        if (isLine)
        {
            a.All.Areas.Add("Other", 1);
            NewLine(a, "Second").Link([Two(a)]);
        }
        else
        {
            foreach (var name in new[] { "One", "Other", "Garage" }) a.All.Buildings.Add(name, BuildingPartType.Building);
            House(a, "One")!.Move(House(a, "Garage")!);
            House(a, "Garage")!.Link(Two(a));
        }
        var before = Now(a);
        if (isLine)
        {
            a.All.Areas.Of<Area>().Single(x => x.Name == "Other").Move(Line(a, "Second")!, AddressAllocations.FirstFree);
            a.Delete(Two(a));
            a.Delete(Line(a, "Second")!);
        }
        else
        {
            House(a, "Other")!.Move(House(a, "Garage")!);
            House(a, "Garage")!.Unlink(Two(a));
            a.Delete(House(a, "Garage")!);
        }
        Same(a, b);
        Assert.NotEqual(before, Now(b));
        b.Client.IsSlow = isMet;
        Assert.True(b.Client.TakeBack(Last(b, 3)));
        Assert.Equal(before, Now(b));
        if (isMet)
        {
            a.Device(0).Name = "Something else";
            b.Wait(() => b.Device(0).Name == "Something else");
        }
        Same(a, b);
        Assert.Empty(Told(b));
        Assert.Equal(before, Now(a));
    }

    /// <summary>
    /// A device was taken out of its room and put into a new line. All of that is taken back at once: the line goes, and the device is
    /// not in it any more then. So it comes back into its room.
    /// </summary>
    /// <summary>
    /// What others have changed since a step stays when the step is taken back. That is so as well when they do it at the same
    /// moment and are faster: then it is taken back once more, after them.
    /// </summary>
    [Theory, InlineData("name"), InlineData("line"), InlineData("room"), InlineData("link")]
    public void What_somebody_changes_at_the_same_moment_stays(string what)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        void Change(Someone s, string to)
        {
            var (device, isFirst) = (Two(s), to == "First");
            if (what == "name") device.Name = to;
            if (what == "line") Line(s, to)!.Link([device]);
            if (what == "room") Room(s, to).Link([device]);
            if (what == "link")
            {
                var o = device.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
                var groups = s.All.AllGroupAddresses.Of<GroupAddress>().ToDictionary(g => g.Name);
                o.Edit("Link", () => { foreach (var c in o.Connectors.Of<Connector>().ToList()) o.Unlink((GroupAddress)c.GroupAddress); o.Link(groups[isFirst ? "Kitchen" : "Everything off"]); });
            }
        }
        string Now(Someone s) => what switch
        {
            "name" => Two(s).Name,
            "line" => Two(s).Line.Name,
            "room" => Two(s).Building?.Name ?? "",
            _ => string.Join(" ", Two(s).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First().Connectors.Of<Connector>().Select(c => ((GroupAddress)c.GroupAddress).Name)),
        };
        BuildingPart Room(Someone s, string name) => s.All.Buildings.At<BuildingPart>(0).BuildingParts.Of<BuildingPart>().Single(r => r.Name == name);
        foreach (var name in new[] { "First", "Second" }) { NewLine(a, name); a.All.Buildings.At<BuildingPart>(0).BuildingParts.Add(name, 1, BuildingPartType.Room); }
        Same(a, b);
        var before = Now(a);
        Change(a, "First");
        Same(a, b);
        var first = Now(a);
        Assert.NotEqual(before, first);
        b.Client.IsSlow = true;
        Assert.True(b.Client.TakeBack(Last(b, 1)));
        Assert.Equal(before, Now(b));
        Change(a, "Second");
        a.Client.Arrive();
        var second = Now(a);
        Assert.NotEqual(first, second);
        Same(a, b);
        Assert.Equal((second, second), (Now(a), Now(b)));
        // Nobody has to choose one of two values: only one of them was set by somebody.
        Assert.Empty(a.Crossed);
        Assert.Empty(b.Crossed);
    }

    [Theory, InlineData(false), InlineData(true)]
    public void A_device_leaves_a_line_that_goes_and_comes_back_into_its_room(bool isMet)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Device One(Someone s) => (Device)s.Model.Find("P-0001-0_DI-1")!;
        string Now(Someone s) => $"{One(s).Line.Name}, {One(s).Building?.Name}, {(Line(s, "Second") == null ? "no" : "one")} line more";
        var before = Now(a);
        Assert.Contains("Kitchen, no line", before, StringComparison.Ordinal);
        One(a).Building.Unlink(One(a));
        NewLine(a, "Second");
        Line(a, "Second")!.Link([One(a)]);
        var after = Now(a);
        Assert.Equal("Second, , one line more", after);
        Same(a, b);
        b.Client.IsSlow = isMet;
        Assert.True(b.Client.TakeBack(Last(b, 3)));
        Assert.Equal(before, Now(b));
        if (isMet) { a.Newest.Name = "Something else"; b.Wait(() => b.Newest.Name == "Something else"); }
        Same(a, b);
        Assert.Equal(before, Now(a));
        b.Client.IsSlow = isMet;
        b.File.History.Undo();
        Assert.Equal(after, Now(b));
        if (isMet) { a.Newest.Name = "And once more"; b.Wait(() => b.Newest.Name == "And once more"); }
        Same(a, b);
        Assert.Equal(after, Now(a));
    }

    /// <summary>A floor was in a house, and shall have the house in it now. When that has to be done once more, the one waits for the other. Nothing may get lost then.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void Two_that_change_places(bool isMet)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        IEnumerable<BuildingPart> Under(BuildingPart p) => p.BuildingParts.Of<BuildingPart>().SelectMany(Under).Prepend(p);
        string Now(Someone s) => string.Join(", ", s.All.Buildings.Of<BuildingPart>().SelectMany(Under).Where(p => p.Name is "One" or "Other" or "House" or "Floor")
            .Select(p => $"{p.Name} in {(p.Xml.Parent is { Name.LocalName: "Space" or "BuildingPart" } up ? (string?)up.Attribute("Name") : "nothing")}").Order());
        BuildingPart Of(string name) => a.All.Buildings.Of<BuildingPart>().SelectMany(Under).Single(p => p.Name == name);
        foreach (var name in new[] { "One", "Other", "House", "Floor" }) a.All.Buildings.Add(name, BuildingPartType.Building);
        Of("Other").Move(Of("Floor"));
        Of("Floor").Move(Of("House"));
        var before = Now(a);
        Assert.Equal("Floor in Other, House in Floor, One in nothing, Other in nothing", before);
        Of("Other").Move(Of("House"));
        Of("House").Move(Of("Floor"));
        Of("One").Move(Of("House"));
        var after = Now(a);
        Assert.Equal("Floor in House, House in One, One in nothing, Other in nothing", after);
        Same(a, b);
        b.Client.IsSlow = isMet;
        Assert.True(b.Client.TakeBack(Last(b, 3)));
        Assert.Equal(before, Now(b));
        if (isMet) { a.Device(0).Name = "Something else"; b.Wait(() => b.Device(0).Name == "Something else"); }
        Same(a, b);
        Assert.Equal(before, Now(a));
        Assert.Empty(Told(b));
        // And once more the other way round.
        b.Client.IsSlow = isMet;
        b.File.History.Undo();
        Assert.Equal(after, Now(b));
        if (isMet) { a.Device(0).Name = "And once more"; b.Wait(() => b.Device(0).Name == "And once more"); }
        Same(a, b);
        Assert.Equal(after, Now(a));
    }

    /// <summary>There are only so many numbers for lines. When all are in use a line cannot come back, and nothing of the step is done.</summary>
    [Fact]
    public void What_cannot_be_done_is_told()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        NewLine(a, "Second").Link([Two(a)]);
        a.Device(0).Edit("Delete", () => { a.Device(0).Name = "Changed too"; a.Model.Remove([Line(a, "Second")!.Xml]); });
        Same(a, b);
        var lines = b.All.Areas.Of<Area>().First().Lines;
        b.Device(0).Edit("Fill", () =>
        {
            lines.Add("Another", (ushort)(15 - lines.Count));
            lines.Of<Line>().Last().Address = 0;
            lines.Add("Another", 1);
        });
        Same(a, b);
        var before = a.Contents;
        Assert.False(a.Client.TakeBack([Last(a, 2)[0]]));
        Assert.Equal(["gone Take back “Delete” of Anna: There is no free number for Line 1.2 Second any more."], Told(a));
        Assert.Equal(before, a.Contents);
        // When there is one it can be done.
        b.File.History.Undo();
        Same(a, b);
        Assert.True(a.Client.TakeBack([a.Client.Steps.Single(s => s.Description == "Delete")]));
        Same(a, b);
        Assert.Equal(("Second", ""), (Two(b).Line.Name, b.Device(0).Name));
    }

    /// <summary>
    /// A house has gone with a floor in it, and shall come back into that floor. In between it would be where it was then, and that
    /// place is not there any more. But the floor has another place, and in the end the house has one too.
    /// </summary>
    [Fact]
    public void A_house_comes_back_into_its_own_floor()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        IEnumerable<BuildingPart> Under(BuildingPart p) => p.BuildingParts.Of<BuildingPart>().SelectMany(Under).Prepend(p);
        string Now(Someone s) => string.Join(", ", s.All.Buildings.Of<BuildingPart>().SelectMany(Under).Where(p => p.Name is "One" or "Other" or "House" or "Floor")
            .Select(p => $"{p.Name} in {(p.Xml.Parent is { Name.LocalName: "Space" or "BuildingPart" } up ? (string?)up.Attribute("Name") : "nothing")}").Order());
        BuildingPart Of(string name) => a.All.Buildings.Of<BuildingPart>().SelectMany(Under).Single(p => p.Name == name);
        foreach (var name in new[] { "One", "Other", "House", "Floor" }) a.All.Buildings.Add(name, BuildingPartType.Building);
        Of("Other").Move(Of("Floor"));
        Of("Floor").Move(Of("House"));
        var before = Now(a);
        Of("One").Move(Of("House"));
        Of("House").Move(Of("Floor"));
        a.Delete(Of("House"));
        Same(a, b);
        b.Client.IsSlow = true;
        Assert.True(b.Client.TakeBack(Last(b, 3)));
        Assert.Equal(before, Now(b));
        a.Delete(Of("One"));
        b.Wait(() => !Now(b).Contains("One in", StringComparison.Ordinal));
        Same(a, b);
        Assert.Equal(before.Replace("One in nothing, ", "", StringComparison.Ordinal), Now(a));
        Assert.Empty(Told(b));
    }

    /// <summary>Two take back that a device was deleted. One of them takes more back with it, and that counts too.</summary>
    [Fact]
    public void Two_bring_the_same_back()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        var at = Two(a).Line.Name;
        NewLine(a, "Second");
        Line(a, "Second")!.Link([Two(a)]);
        Two(a).Name = "Another";
        a.Delete(Two(a));
        Same(a, b);
        b.Client.IsSlow = true;
        Assert.True(b.Client.TakeBack(Last(b, 3)));
        Assert.Equal((at, ""), (Two(b).Line.Name, Two(b).Name.Replace("Two channels", "", StringComparison.Ordinal)));
        a.File.History.Undo();
        a.Client.Arrive();
        Assert.Equal("Second", Two(a).Line.Name);
        Same(a, b);
        Assert.Equal((at, "Two channels"), (Two(a).Line.Name, Two(a).Name));
        Assert.Empty(Told(b));
    }

    /// <summary>
    /// What is taken back moves a device and changes the number of its group address. In the end it cannot be moved, for its line is
    /// gone. But it has another group address, and it was loaded with the one before.
    /// </summary>
    [Fact]
    public async Task A_mark_goes_off_for_the_part_that_is_taken_back()
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        GroupAddress Hall(Someone s) => s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == "Hall");
        NewLine(a, "Second");
        Hall(a).Address = 9;
        var first = a.File.History.Undoable[^1];
        Line(a, "Second")!.Link([Two(a)]);
        a.File.History.UndoTo(first);
        await house.Load(a.File, Two(a).Xml);
        Same(a, b);
        Assert.Equal((2, "Living", "APpg"), (Hall(b).Address, Two(b).Line.Name, VirtualHouse.Marks(Two(b).Xml)));
        b.Client.IsSlow = true;
        Assert.True(b.Client.TakeBack(Last(b, 1)));
        Assert.Equal((9, "Second", "----"), (Hall(b).Address, Two(b).Line.Name, VirtualHouse.Marks(Two(b).Xml)));
        a.Delete(Line(a, "Second")!);
        b.Wait(() => Line(b, "Second") == null);
        Same(a, b);
        Assert.Equal((9, "Living"), (Hall(a).Address, Two(a).Line.Name));
        Assert.Empty(await house.Wrong(a.File));
        Assert.Equal("APp-", VirtualHouse.Marks(Two(a).Xml));
    }

    /// <summary>
    /// A device was moved into a new line, and that was undone. Both the undo and the new line are taken back at once. Then the
    /// device is in the line again, so that one has to stay. It would take the device with it.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public void What_counts_again_holds_what_it_needs(bool isMet)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        NewLine(a, "Second");
        Line(a, "Second")!.Link([Two(a)]);
        a.File.History.Undo();
        Same(a, b);
        Assert.Equal("Living", Two(b).Line.Name);
        b.Client.IsSlow = isMet;
        var all = Last(b, 3);
        Assert.Equal(["Add line", "Move devices to line", "Undo Move devices to line"], all.Select(s => s.Description));
        Assert.True(b.Client.TakeBack([all[0], all[2]]));
        Assert.Equal("Second", Two(b).Line.Name);
        if (isMet) a.Device(0).Name = "From Anna";
        Same(a, b);
        Assert.Equal(("Second", "Second"), (Two(a).Line.Name, Two(b).Line.Name));
        Assert.Equal(["met Take back 2 steps of Anna: Line 1.2 Second stays. Anna has worked on it since."], Told(b).Distinct());
        Assert.Equal(["Add line", "Move devices to line", "Undo Move devices to line (Boris)"], Steps(a).Take(3));
        // Nothing is in the way when the move goes too.
        b.Client.IsSlow = false;
        Assert.True(b.Client.TakeBack(Last(b, 9).Where(s => s.Description is "Add line" or "Move devices to line")));
        Same(a, b);
        Assert.Equal((null, "Living"), (Line(a, "Second"), Two(a).Line.Name));
    }

    /// <summary>A line came back with a device in it, the device was moved, and the line deleted. Without all that there is no device, also when others were faster.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void What_was_not_there_before_goes(bool isMet)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        NewLine(a, "Second").Link([Two(a)]);
        a.Delete(Line(a, "Second")!);
        a.File.History.Undo();
        a.All.Areas.Of<Area>().First().Lines.Of<Line>().First().Link([Two(a)]);
        a.Delete(Line(a, "Second")!);
        Same(a, b);
        Assert.NotNull(b.File.Find("P-0001-0_DI-2"));
        b.Client.IsSlow = isMet;
        var before = b.Contents;
        Assert.True(b.Client.TakeBack(Last(b, 3)));
        Assert.Equal((null, null), (b.File.Find("P-0001-0_DI-2"), Line(b, "Second")));
        if (isMet) a.Device(0).Description = "From Anna";
        Same(a, b);
        Assert.Equal((null, null), (a.File.Find("P-0001-0_DI-2"), Line(a, "Second")));
        Assert.Empty(Told(b));
        if (!isMet)
        {
            b.File.History.Undo();
            Same(a, b);
            Assert.Equal(before, a.Contents);
        }
    }

    /// <summary>
    /// Boris has moved a device twice, or has deleted it in the end, or has deleted what it was in. Anna deletes the place in between,
    /// and takes back all that Boris has done. The device was somewhere else before, and that is where it belongs.
    /// </summary>
    [Theory]
    [InlineData("moved", false), InlineData("moved", true), InlineData("deleted", false), InlineData("deleted", true), InlineData("gone with it", false), InlineData("gone with it", true)]
    [InlineData("a room", false), InlineData("a room", true), InlineData("new", false), InlineData("new", true)]
    public void A_place_in_between_does_not_matter(string what, bool isMet)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Area Other(Someone s) => s.All.Areas.Of<Area>().Single(x => x.Name == "Other");
        BuildingPart House(Someone s, string name) => s.All.Buildings.Of<BuildingPart>().Single(p => p.Name == name);
        a.All.Areas.Add("Other", 1);
        ((Line)Other(a).Lines.Add("Second", 1).Single()).Name = "Second";
        NewLine(a, "Third");
        foreach (var name in new[] { "One", "Two" }) a.All.Buildings.Add(name, BuildingPartType.Building);
        House(a, "One").Link(Two(a));
        Same(a, b);
        var count = b.Client.Steps.Count;
        string? id = null;
        if (what == "a room")
        {
            House(b, "Two").Link(Two(b));
            b.All.Buildings.Add("Three", BuildingPartType.Building);
            House(b, "Three").Link(Two(b));
        }
        else if (what == "new")
        {
            b.All.AllDevices.Copy([Two(b)], 1);
            id = b.All.AllDevices.Of<Device>().Select(d => d.Id).Except(["P-0001-0_DI-1", "P-0001-0_DI-2"]).Single();
            Line(b, "Second")!.Link([(Device)b.Model.Find(id)!]);
            Line(b, "Third")!.Link([(Device)b.Model.Find(id)!]);
        }
        else
        {
            Line(b, "Second")!.Link([Two(b)]);
            Two(b).Address = 77;
            if (what == "moved") Line(b, "Third")!.Link([Two(b)]);
            if (what == "deleted") b.Delete(Two(b));
            if (what == "gone with it") b.Delete(Line(b, "Second")!);
        }
        Same(a, b);
        void Gone() { if (what == "a room") a.Delete(House(a, "Two")); else a.Delete(Other(a)); }
        var all = a.Client.Steps.Skip(count).ToList();
        if (!isMet) Gone();
        else
        {
            // Anna deletes it, and somebody else is faster with taking back.
            Same(a, b);
            b.Client.IsSlow = true;
            Assert.True(b.Client.TakeBack(b.Client.Steps.Skip(count)));
            Assert.Equal("2 in Living, One", $"{Two(b).Address} in {Two(b).Line.Name}, {Two(b).Building!.Name}");
            Gone();
            b.Wait(() => b.Heard.Contains("Anna: Delete"));
        }
        if (!isMet) Assert.True(a.Client.TakeBack(all));
        Same(a, b);
        Assert.Equal("2 in Living, One", $"{Two(a).Address} in {Two(a).Line.Name}, {Two(a).Building!.Name}");
        if (id != null) Assert.Null(a.File.Find(id));
        // The line itself has no place any more.
        Assert.Equal(what == "gone with it" ? 1 : 0, Told(a).Concat(Told(b)).Count());
        // And the way back, after somebody else has done something.
        var (one, other) = isMet ? (b, a) : (a, b);
        one.Client.IsSlow = false;
        other.Device(0).Description = "In between";
        Same(a, b);
        one.File.History.Undo();
        Same(a, b);
        if (what == "a room") Assert.Equal("Three", Two(a).Building!.Name);
        else if (what == "new") Assert.Equal("Third", ((Device)a.Model.Find(id!)!).Line.Name);
        else if (what == "moved") Assert.Equal(("Third", "One"), (Two(a).Line.Name, Two(a).Building!.Name));
        else Assert.Null(a.File.Find("P-0001-0_DI-2"));
    }

    /// <summary>
    /// A step was taken back while a later one covered some of it: with another value, another place, or because the thing was
    /// deleted. When the later one is taken back too, what comes to light is not from the first one.
    /// </summary>
    [Theory, InlineData("a value", false), InlineData("a value", true), InlineData("a line", false), InlineData("a line", true), InlineData("a room", false), InlineData("a room", true),
     InlineData("deleted", false), InlineData("deleted", true), InlineData("a link", false), InlineData("a link", true)]
    public void What_was_taken_back_stays_gone(string what, bool isAll)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        BuildingPart House(Someone s, string name) => s.All.Buildings.Of<BuildingPart>().Single(p => p.Name == name);
        ComObjectInstanceRef Object(Someone s) => Two(s).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
        GroupAddress Address(Someone s, string name) => s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == name);
        string Links(Someone s) => string.Join(" ", Object(s).Connectors.Of<Connector>().Select(c => c.GroupAddress.Name).Order());
        foreach (var name in new[] { "Second", "Third" }) NewLine(a, name);
        foreach (var name in new[] { "One", "Two", "Three" }) a.All.Buildings.Add(name, BuildingPartType.Building);
        House(a, "One").Link(Two(a));
        Same(a, b);
        string Now(Someone s) => $"{Two(s).Name} in {Two(s).Line.Name}, {Two(s).Building!.Name}, {Links(s)}, {Two(s).Xml.Element(s.File.Ns + "ParameterInstanceRefs")}, {Two(s).ActiveComObjectInstanceRefs.Count}";
        var before = Now(a);
        // The first step does something else too, so there is something to take back.
        b.Device(0).Edit("First", () =>
        {
            b.Device(0).Description = "From Boris";
            var two = Two(b);
            two.Name = "Two channels, first";
            Line(b, "Second")!.Link([two]);
            House(b, "Two").Link(two);
            Object(b).Link(Address(b, "Kitchen"));
            // There is only one channel then, and other group objects.
            b.File.Configuration(two.Xml)!.Set([new("M-00FA_A-0001-10-ABCD_P-1_R-1", "1")]);
        });
        Same(a, b);
        // This has nothing to do with it.
        Two(a).Description = "From Anna";
        Same(a, b);
        var count = a.Client.Steps.Count - 2;
        switch (what)
        {
            case "a value": Two(b).Name = "Two channels, then"; break;
            case "a line": Line(b, "Third")!.Link([Two(b)]); break;
            case "a room": House(b, "Three").Link(Two(b)); break;
            case "a link": Object(b).Unlink(Address(b, "Kitchen")); break;
            default: b.Delete(Two(b)); break;
        }
        Same(a, b);
        var (first, then) = (a.Client.Steps[count], a.Client.Steps[count + 2]);
        Assert.True(a.Client.TakeBack([first]));
        Same(a, b);
        Assert.Equal("", b.Device(0).Description);
        Assert.NotNull(first.TakenBackBy);
        Assert.True(a.Client.TakeBack(isAll ? [then, first] : [then]));
        Same(a, b);
        Assert.Equal(before, Now(b));
        // The way back and forth.
        foreach (var _ in new[] { 1, 2 }) a.File.History.Undo();
        Same(a, b);
        Assert.Equal("From Boris", b.Device(0).Description);
        foreach (var _ in new[] { 1, 2 }) a.File.History.Redo();
        Same(a, b);
        Assert.Equal(before, Now(b));
    }

    /// <summary>What was taken back in several rounds comes again as a whole, and goes again as a whole. Somebody else was faster each time.</summary>
    [Fact]
    public void Back_and_forth_in_several_rounds()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.Device(0).Name = "First";
        NewLine(a, "Second");
        a.Delete(a.Device(1));
        a.Device(0).Description = "Then";
        Same(a, b);
        string Now(Someone s) => $"{s.Device(0).Name}/{s.Device(0).Description}, {Line(s, "Second") != null}, {s.All.AllDevices.Count}";
        b.Client.IsSlow = true;
        Assert.True(b.Client.TakeBack(Last(b, 4)));
        Assert.Equal("/, False, 2", Now(b));
        b.File.History.Undo();
        Assert.Equal("First/Then, True, 1", Now(b));
        b.File.History.Redo();
        b.File.History.Undo();
        b.File.History.Redo();
        a.Newest.Name = "Another";
        a.Client.Arrive();
        b.Wait(() => b.Newest.Name == "Another");
        Assert.Equal("/, False, 2", Now(b));
        b.File.History.Undo();
        Assert.Equal("First/Then, True, 1", Now(b));
        Same(a, b);
        Assert.Equal("First/Then, True, 1", Now(a));
        b.File.History.Redo();
        Same(a, b);
        Assert.Equal("/, False, 2", Now(a));
    }

    /// <summary>One undo of several steps takes a thing away for a moment and brings it back. What names it now is not in any of these steps.</summary>
    [Theory, InlineData("a room", true), InlineData("a room", false), InlineData("a link", true), InlineData("a link", false)]
    public void What_is_gone_for_a_moment_keeps_its_room_and_its_links(string what, bool isUndo)
    {
        using var server = Serve();
        var (a, b) = Places();
        a.Device(0).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First().Link(a.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == "Hall"));
        Same(a, b);
        string Now(Someone s) => what == "a room" ? Two(s).Building?.Name ?? "nowhere"
            : string.Join(", ", s.Device(0).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First().Connectors.Of<Connector>().Select(c => c.GroupAddress.Name));
        var before = Now(b);
        // First goes where it is named, and then the thing itself.
        b.Delete(what == "a room" ? b.All.Buildings.Of<BuildingPart>().Single(p => p.Name == "One") : b.Device(0));
        b.Delete(what == "a room" ? Two(b) : b.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == "Hall"));
        Same(a, b);
        Assert.True(b.Client.TakeBack(Last(b, 1)));
        Same(a, b);
        Assert.True(a.Client.TakeBack([Last(a, 3)[0]]));
        Same(a, b);
        Assert.Equal(before, Now(b));
        // The thing goes with the one, and comes with the other.
        if (isUndo) b.File.History.UndoTo(b.File.History.Undoable[^2]);
        else _ = b.Client.TakeBack(Last(b, 3)[..2]);
        Same(a, b);
        Assert.Equal(before, Now(a));
    }

    /// <summary>But what somebody has made of it on purpose since then stays.</summary>
    [Theory, InlineData("a value"), InlineData("a line"), InlineData("a room"), InlineData("a link"), InlineData("a parameter")]
    public void What_was_wanted_once_more_stays(string what)
    {
        using var server = Serve();
        var (a, b) = Places();
        b.Device(0).Edit("First", () => { b.Device(0).Description = "Both"; Make(b, what, "Second"); });
        Same(a, b);
        var wanted = Made(a, what);
        Assert.True(a.Client.TakeBack(Last(a, 1)));
        Assert.NotEqual(wanted, Made(a, what));
        Make(a, what, "Second");
        Same(a, b);
        Make(b, what, "Third");
        Same(a, b);
        Assert.NotEqual(wanted, Made(a, what));
        Assert.True(a.Client.TakeBack(Last(a, 1)));
        Same(a, b);
        Assert.Equal((wanted, ""), (Made(b, what), b.Device(0).Description));
    }

    /// <summary>One has made something, and somebody else has made another thing of it and then the same again. That is what they want now, also when the first step is taken back. When they have only undone their own work, it goes.</summary>
    [Theory, InlineData("a value", false), InlineData("a line", false), InlineData("a room", false), InlineData("a link", false), InlineData("a parameter", false),
     InlineData("a value", true), InlineData("a line", true), InlineData("a room", true), InlineData("a link", true), InlineData("a parameter", true)]
    public void What_others_have_made_the_same_again_stays(string what, bool isUndone)
    {
        using var server = Serve();
        var (a, b) = Places();
        var before = Made(a, what);
        b.Device(0).Edit("First", () => { b.Device(0).Description = "Both"; Make(b, what, "Second"); });
        Same(a, b);
        var (first, wanted) = (Last(a, 1), Made(a, what));
        Make(a, what, "Third");
        Same(a, b);
        if (isUndone) a.File.History.Undo(); else Make(a, what, "Second");
        Same(a, b);
        Assert.Equal(wanted, Made(b, what));
        Assert.True(b.Client.TakeBack([b.Client.Steps.Single(s => s.Number == first[0].Number)]));
        Same(a, b);
        Assert.Equal((isUndone ? before : wanted, ""), (Made(a, what), a.Device(0).Description));
    }

    /// <summary>A house was put into a room, and then the room was deleted with the house in it. That stands when only the move is taken back, whatever else goes with it. The same comes out when somebody else was faster.</summary>
    [Theory, InlineData(false, false), InlineData(true, false), InlineData(false, true), InlineData(true, true)]
    public void What_was_deleted_with_its_place_stays_deleted(bool isMore, bool isAround)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        BuildingPart? Part(Someone s, string name) => (BuildingPart?)s.File.Data.Descendants(s.File.Ns + "Space").Where(e => (string?)e.Attribute("Name") == name).Select(e => s.Model.Find((string)e.Attribute("Id")!)).FirstOrDefault();
        string Now(Someone s) => string.Join(" ", s.File.Data.Descendants(s.File.Ns + "Space").Select(e => (string?)e.Attribute("Name")));
        b.All.Buildings.Add("New", BuildingPartType.Building);
        Same(a, b);
        var count = b.Client.Steps.Count;
        b.Delete(Part(b, "Kitchen")!);
        b.File.History.Undo();
        b.Device(0).Name = "First";
        Part(b, "Kitchen")!.Move(Part(b, "New")!);
        Same(a, b);
        b.Delete(Part(b, "Kitchen")!);
        if (isAround) b.Delete(Part(b, "House")!);
        Same(a, b);
        var before = Now(b);
        b.Client.IsSlow = true;
        var steps = b.Client.Steps.Skip(count).ToList();
        Assert.Equal(["Delete", "Undo Delete", "Change name of device", "Move rooms", "Delete"], steps.Take(5).Select(s => s.Description));
        Assert.True(b.Client.TakeBack(isMore ? [steps[0], steps[2], steps[3]] : [steps[2], steps[3]]));
        Assert.Equal((before, ""), (Now(b), b.Device(0).Name));
        a.Newest.Name = "Another";
        a.Client.Arrive();
        b.Wait(() => b.Newest.Name == "Another");
        Assert.Equal((before, ""), (Now(b), b.Device(0).Name));
        Same(a, b);
        Assert.Equal((before, ""), (Now(a), a.Device(0).Name));
    }

    /// <summary>Two people, with places where the second device can go.</summary>
    private (Someone, Someone) Places()
    {
        var (a, b) = (Begin(), Attach());
        foreach (var name in new[] { "Second", "Third" }) NewLine(a, name);
        foreach (var name in new[] { "One", "Second", "Third" }) a.All.Buildings.Add(name, BuildingPartType.Building);
        a.All.Buildings.Of<BuildingPart>().Single(p => p.Name == "One").Link(Two(a));
        Same(a, b);
        return (a, b);
    }

    private static ComObjectInstanceRef FirstObject(Someone s) => Two(s).ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().First();
    private static string LinksOf(Someone s) => string.Join(", ", FirstObject(s).Connectors.Of<Connector>().Select(c => c.GroupAddress.Name).Order());

    /// <summary>Makes something of the second device: one thing first, and another then.</summary>
    private void Make(Someone s, string what, string of)
    {
        var isFirst = of == "Second";
        GroupAddress Address(string name) => s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == name);
        switch (what)
        {
            case "a value": Two(s).Name = of; break;
            case "a line": Line(s, of)!.Link([Two(s)]); break;
            case "a room": s.All.Buildings.Of<BuildingPart>().Single(p => p.Name == of).Link(Two(s)); break;
            case "a link": if (isFirst) FirstObject(s).Link(Address("Kitchen")); else FirstObject(s).Unlink(Address("Kitchen")); break;
            default: s.File.Configuration(Two(s).Xml)!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", isFirst ? "7" : "9")]); break;
        }
    }

    private static string Made(Someone s, string what) => what switch
    {
        "a value" => Two(s).Name, "a line" => Two(s).Line.Name, "a room" => Two(s).Building!.Name, "a link" => LinksOf(s),
        _ => (string?)Two(s).Xml.Descendants(s.File.Ns + "ParameterInstanceRef").SingleOrDefault(p => ((string)p.Attribute("RefId")!).EndsWith("P-2_R-2"))?.Attribute("Value") ?? "",
    };

    /// <summary>A step has linked several group addresses, and only one of them was covered. Just that one shows again and goes. What somebody else has linked meanwhile stays.</summary>
    [Fact]
    public void Links_that_show_again_go_one_by_one()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        GroupAddress Address(Someone s, string name) => s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == name);
        foreach (var name in new[] { "Hall", "Kitchen", "Everything off" }) if (LinksOf(b).Contains(name)) FirstObject(b).Unlink(Address(b, name));
        b.Group.GroupAddresses.Add("Garden", 1);
        Same(a, b);
        Assert.Equal("", LinksOf(a));
        b.Device(0).Edit("First", () => { foreach (var name in new[] { "Hall", "Kitchen" }) FirstObject(b).Link(Address(b, name)); });
        Same(a, b);
        var first = Last(a, 1);
        FirstObject(b).Unlink(Address(b, "Kitchen"));
        Same(a, b);
        var then = Last(a, 1);
        Assert.True(a.Client.TakeBack(first));
        Assert.Equal("", LinksOf(a));
        Same(a, b);
        FirstObject(b).Link(Address(b, "Garden"));
        Same(a, b);
        Assert.True(a.Client.TakeBack(then));
        Same(a, b);
        Assert.Equal("Garden", LinksOf(b));
    }

    /// <summary>Something was made and deleted again, and only that it was made is taken back in between. It comes when only the deletion is taken back, for somebody wants it. But when all goes, it is not left over.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void What_was_made_and_deleted(bool isAll)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        var count = a.Client.Steps.Count;
        b.Device(0).Edit("First", () => { b.Device(0).Name = "First"; b.Group.GroupAddresses.Add("New", 1); });
        b.Delete(b.Newest);
        Same(a, b);
        var (first, then) = (a.Client.Steps[count], a.Client.Steps[count + 1]);
        Assert.True(a.Client.TakeBack([first]));
        Same(a, b);
        Assert.True(a.Client.TakeBack(isAll ? [then, first] : [then]));
        Same(a, b);
        Assert.Equal(("Anna", "Anna"), (first.TakenBackBy, then.TakenBackBy));
        Assert.Equal(!isAll, b.Groups.Contains("New"));
        Assert.Equal("", b.Device(0).Name);
    }

    /// <summary>One has deleted something and brought it back, and then somebody else has deleted it. That stands when all of the first one is taken back.</summary>
    [Theory, InlineData("a group address"), InlineData("a device out of a room")]
    public void What_somebody_else_has_deleted_does_not_come_back(string what)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        Same(a, b);
        void Out(Someone s) { if (what == "a group address") s.Delete(s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == "Hall")); else s.Device(0).Building!.Unlink(s.Device(0)); }
        bool IsThere(Someone s) => what == "a group address" ? s.Groups.Contains("Hall") : s.Device(0).Building != null;
        b.Device(1).Description = "From Boris";
        Out(b);
        b.File.History.Undo();
        Same(a, b);
        Assert.True(IsThere(a));
        Out(a);
        Same(a, b);
        Assert.True(a.Client.TakeBack(a.Client.Steps.Where(s => s.By == "Boris")));
        Same(a, b);
        Assert.False(IsThere(b));
        Assert.Equal("", b.Device(1).Description);
    }

    /// <summary>Somebody else has taken back that a place has come back. It comes with the rest, and what goes there waits for it.</summary>
    [Theory, InlineData("a room"), InlineData("a line")]
    public void A_place_comes_later(string what)
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        BuildingPart? House(Someone s, string name) => s.All.Buildings.Of<BuildingPart>().SingleOrDefault(p => p.Name == name);
        foreach (var name in new[] { "Second", "Third" }) NewLine(a, name);
        foreach (var name in new[] { "One", "Two" }) a.All.Buildings.Add(name, BuildingPartType.Building);
        House(a, "One")!.Link(Two(a));
        Line(a, "Second")!.Link([Two(a)]);
        Same(a, b);
        var count = a.Client.Steps.Count;
        bool IsThere(Someone s) => what == "a room" ? House(s, "One") != null : Line(s, "Second") != null;
        b.Delete(what == "a room" ? House(b, "One")! : Line(b, "Second")!);
        b.File.History.Undo();
        if (what == "a room") House(b, "Two")!.Link(Two(b)); else Line(b, "Third")!.Link([Two(b)]);
        Same(a, b);
        Assert.True(a.Client.TakeBack([a.Client.Steps[count + 1]]));
        Same(a, b);
        Assert.False(IsThere(b));
        Assert.True(a.Client.TakeBack(a.Client.Steps.Skip(count).Where(s => s.By == "Boris")));
        Same(a, b);
        Assert.Equal("Second, One", $"{Two(b).Line.Name}, {Two(b).Building!.Name}");
        Assert.Empty(Told(a));
    }

    /// <summary>What had taken something back is taken back together with it. In the end it is gone all the same, and everyone knows.</summary>
    [Fact]
    public void What_took_it_back_goes_too()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.Device(0).Name = "One";
        Same(a, b);
        Assert.True(b.Client.TakeBack(Last(b, 1)));
        b.Device(1).Name = "Another";
        Same(a, b);
        Assert.True(b.Client.TakeBack([Last(b, 2)[0]]));
        Same(a, b);
        Assert.Equal(["Change name of device", "Take back “Change name of device” of Anna (Boris)", "Change name of device", "Take back “Take back “Change name of device” of Anna” of Boris"], Steps(a));
        Assert.Equal("One", a.Device(0).Name);
    }

    /// <summary>
    /// A device was deleted. It comes back later, and then its line is moved. When all of that has to be done once more, the
    /// deletion still counts for what was done before the device came back.
    /// </summary>
    [Fact]
    public void What_has_moved_later_was_deleted_all_the_same()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        a.All.Areas.Add("Upstairs", 1);
        Same(a, b);
        var id = Copy(b);
        Same(a, b);
        Assert.True(b.Client.TakeBack(Last(b, 1)));
        b.Device(0).Name = "One";
        Same(a, b);
        // The copy comes back, and is deleted. That it had been taken back counts again after that.
        Assert.True(b.Client.TakeBack(Last(b, 2)));
        b.Delete(b.All.AllDevices.Of<Device>().Single(d => d.Id == id));
        Same(a, b);
        Assert.True(b.Client.TakeBack([Last(b, 2)[0]]));
        b.Device(0).Description = "This too";
        Same(a, b);
        var (steps, count) = (b.Client.Steps, b.Client.Steps.Count);
        var (gone, deleted) = (steps.Single(s => s.Description == "Take back “Copy device” of Boris"), steps.Single(s => s.Description == "Delete"));
        b.Client.IsSlow = true;
        Assert.True(b.Client.TakeBack([gone, Last(b, 1)[0]]));
        Assert.Null(b.File.Find(id));
        Assert.True(b.Client.TakeBack([deleted]));
        Assert.NotNull(b.File.Find(id));
        b.All.Areas.Of<Area>().Last().Move(b.All.Areas.Of<Area>().First().Lines.Of<Line>().Single(), AddressAllocations.FirstFree);
        a.Device(1).Comment = "From Anna";
        a.Client.Arrive();
        b.Client.IsSlow = false;
        Same(a, b);
        Assert.Equal(["Change comment of device", "Take back 2 steps of Boris", "Take back “Delete” of Boris", "Move lines"], b.Client.Steps.Skip(count).Select(s => s.Description));
        Assert.DoesNotContain(Told(b), t => t.StartsWith("gone ", StringComparison.Ordinal));
        Assert.Equal("Upstairs", a.All.AllDevices.Of<Device>().Single(d => d.Id == id).Line.Area.Name);
    }

    private static string Copy(Someone s)
    {
        s.All.AllDevices.Copy([Two(s)], 1);
        return s.All.AllDevices.Of<Device>().Select(d => d.Id).Single(id => id is not ("P-0001-0_DI-1" or "P-0001-0_DI-2"));
    }

    /// <summary>A room was deleted, and its device in another step. The room comes back alone and goes again. When both come back at last, the device is in its room.</summary>
    [Fact]
    public void What_comes_back_after_its_room_was_there_without_it()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        BuildingPart? Kitchen(Someone s) => s.All.Buildings.Of<BuildingPart>().SelectMany(h => h.BuildingParts.Of<BuildingPart>()).SingleOrDefault(p => p.Name == "Kitchen");
        b.Delete(b.Device(0));
        b.File.History.Undo();
        b.Delete(Kitchen(b)!);
        Same(a, b);
        var all = Last(a, 3);
        // That the device was brought back is taken back.
        Assert.True(a.Client.TakeBack([all[1]]));
        Same(a, b);
        Assert.Null(b.File.Find("P-0001-0_DI-1"));
        Assert.True(a.Client.TakeBack([all[2]]));
        Same(a, b);
        Assert.Empty(Kitchen(b)!.Devices);
        Assert.True(a.Client.TakeBack(Last(a, 1)));
        Same(a, b);
        Assert.Null(Kitchen(b));
        Assert.True(a.Client.TakeBack([all[2], a.Client.Steps.Single(s => s.Description == "Take back “Undo Delete” of Boris")]));
        Same(a, b);
        Assert.Equal("P-0001-0_DI-1", Kitchen(b)!.Devices.Of<Device>().Single().Id);
        Assert.Empty(Told(a));
    }

    /// <summary>A group was moved and deleted. That it was moved is taken back while it is not there. Then it comes back as it was, and that it was moved can still be taken back.</summary>
    [Fact]
    public void What_was_not_there_can_go_later()
    {
        using var server = Serve();
        var (a, b) = (Begin(), Attach());
        GroupRange Main(Someone s, int n) => s.All.GroupRanges.Of<GroupRange>().ElementAt(n);
        GroupRange Off(Someone s) => (GroupRange)s.All.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == "Everything off").GroupRange;
        Main(b, 0).Move(Off(b), AddressAllocations.FirstFree);
        b.Device(0).Name = "One";
        Same(a, b);
        Assert.Equal(Main(a, 0), Off(a).Parent);
        b.Delete(Off(b));
        Same(a, b);
        Assert.True(a.Client.TakeBack(Last(a, 3)[..2]));
        Same(a, b);
        b.File.History.Undo();
        Same(a, b);
        Assert.Equal(Main(a, 0), Off(a).Parent);
        Off(a).GroupAddresses.Add("Of Anna", 1);
        Same(a, b);
        Assert.True(a.Client.TakeBack(a.Client.Steps.Where(s => s.By == "Boris")));
        Same(a, b);
        Assert.Equal(Main(b, 1), Off(b).Parent);
        Assert.Equal(["Everything off 2/1/1", "Of Anna 2/1/0"], Off(b).GroupAddresses.Of<GroupAddress>().Select(g => $"{g.Name} {g.Address >> 11}/{g.Address >> 8 & 7}/{g.Address & 255}").Order());
    }

    /// <summary>Nobody knows what was loaded between a step and the way back. So the device counts as not loaded.</summary>
    [Fact]
    public async Task Marks_go_off()
    {
        using var server = Serve();
        var (a, b, house) = (Begin(model: Sample.Noted()), Attach(), new VirtualHouse());
        void SetDelay(Someone s, string value) => s.File.Configuration(Two(s).Xml)!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", value)]);
        await house.Load(a.File, Two(a).Xml);
        SetDelay(b, "7");
        Same(a, b);
        await house.Load(a.File, Two(a).Xml);
        a.Device(1).Description = "Loaded with 7";
        Assert.Equal("APpg", VirtualHouse.Marks(Two(a).Xml));
        Assert.True(a.Client.TakeBack([a.Client.Steps.Last(s => s.By == "Boris" && s.CanTakeBack)]));
        Same(a, b);
        Assert.Equal("AP-g", VirtualHouse.Marks(Two(b).Xml));
        Assert.Empty(await house.Wrong(b.File));
    }

    /// <summary>A group has got another number, and somebody else has taken the old one. So it cannot come back, and the device does not count as loaded.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_mark_does_not_come_back_without_the_number(bool isUndo)
    {
        using var server = Serve();
        var (a, b, house) = (Begin(), Attach(), new VirtualHouse());
        await house.Load(b.File, Two(b).Xml);
        Same(a, b);
        b.Group.Address = 3;
        Same(a, b);
        Assert.Equal("APp-", VirtualHouse.Marks(Two(a).Xml));
        ((GroupRange)a.All.GroupRanges.At<GroupRange>(0).GroupRanges.Add("Another", 1).Single()).Address = 0;
        Same(a, b);
        if (isUndo) b.File.History.Undo(); else b.Client.TakeBack([b.Client.Steps.Last(s => s.By == "Boris")]);
        Same(a, b);
        Assert.Contains("keeps its number 0/3. The other one is taken.", Assert.Single(Told(b)));
        Assert.Equal(["0 Another", "3 Group"], a.All.GroupRanges.At<GroupRange>(0).GroupRanges.Of<GroupRange>().Select(g => $"{g.Address} {(g.Name == "Another" ? g.Name : "Group")}").Order());
        Assert.Equal("APp-", VirtualHouse.Marks(Two(a).Xml));
        Assert.Empty(await house.Wrong(a.File));
    }
}
