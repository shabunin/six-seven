using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

// The things of the project in the quick menu: they are found, shown, and lead on to what they are linked with.
public sealed partial class WindowTests
{
    /// <summary>Types something into the quick menu, and opens it before when it is closed.</summary>
    private string[] Look(string text)
    {
        if (!QuickNow.IsOpen) Press(32, true);
        Until(() => _window.Words is null or { IsReady: true });
        Press(A, true);
        Type(text);
        return LinesOf(QuickNow);
    }

    private static string DetailsNow(global::WorkBench.Extended.QuickMenu q) => q.Chosen!.Line!.Details ?? "";

    [Fact]
    public void Quick_finds_what_is_in_the_project() => With(() =>
    {
        Open();
        Select("1.1.1");
        foreach (var (text, head, name, details) in new[]
        {
            ("1.1.2", "Devices", "1.1.2  Two channels", "Switch 2-fold · SW2"),
            ("two", "Devices", "1.1.2  Two channels", "Switch 2-fold · SW2"),
            // By its order number, and by its room.
            ("sw2", "Devices", "1.1.1  Switch 2-fold", "House / Kitchen · SW2"),
            ("switch kit", "Devices", "1.1.1  Switch 2-fold", "House / Kitchen · SW2"),
            ("1.1", "Areas and lines", "1.1  Living", "Ground floor · 2 devices"),
            ("line living", "Areas and lines", "1.1  Living", "Ground floor · 2 devices"),
            ("ground", "Areas and lines", "1  Ground floor", "1 line"),
            ("0/0/1", "Group addresses", "0/0/1  Kitchen", "Light / Switching · 1.001 switch"),
            ("light hall", "Group addresses", "0/0/2  Hall", "Light / Switching"),
            ("everything", "Group addresses", "2/1/1  Everything off", "Central / All"),
            ("0/0", "Main and middle groups", "0/0  Switching", "Light · 2 group addresses"),
            ("central", "Main and middle groups", "2  Central", "1 middle group"),
            ("house room", "Buildings and trades", "Kitchen", "House · 1 device"),
            ("channel b", "Group objects", "2: Channel B, Switch too", "1.1.2 Two channels · 0/0/2"),
            ("channels", "Parameters of 1.1.1", "Channels", "General"),
            // The wrong keyboard, and a wrong letter.
            ("щту 1.1.2", "", "", ""), ("ерфдд", "", "", ""),
            ("hsll", "Group addresses", "0/0/2  Hall", "Light / Switching"),
        }.Where(t => t.Item2.Length > 0))
        {
            var lines = Look(text);
            Assert.Equal((text, head + ":", "*" + name, details), (text, lines[0], lines[1], DetailsNow(QuickNow)));
        }
        // What is parked is found by its name. It has no address.
        Press(EscapeKey);
        Workbench.Paste([Second], new Place(Second.Installation, Part.WithoutLine), true);
        Settle();
        Assert.Equal(["Devices:"], Look("two channels").Take(1));
        Assert.Contains("Two channels", ChosenOf(QuickNow));
    });

    [Fact]
    public void Quick_shows_what_was_found() => With(() =>
    {
        Open();
        Select("Buildings");
        void Go(string text)
        {
            Look(text);
            Press(EnterKey);
            Settle();
            Assert.False(QuickNow.IsOpen);
        }
        foreach (var (text, name) in new[] { ("1.1.2", "1.1.2 Two channels"), ("0/0/2", "0/0/2 Hall"), ("0/0", "0/0 Switching"), ("house room", "Kitchen"), ("1.1", "1.1 Living") })
        {
            Go(text);
            Assert.Equal(name, Chosen.NameOf(Assert.Single(_window.Selection)));
            // One goes on with the arrows from there.
            Assert.True(_window.Tree.IsKeyboardFocusWithin);
        }
        // A group object is shown in the table of its device.
        Go("channel b");
        Assert.Equal((2, "1.1.2"), Assert.IsType<ComObjectInstanceRef>(Assert.Single(_window.Selection)) is var o ? ((int)o.Number, o.Parent.IndividualAddressString) : default);
        Assert.True(_window.Table.IsKeyboardFocusWithin);
        // A parameter gets the keyboard, so that its value can be written at once.
        Select("1.1.2");
        Go("delay");
        Assert.True(_window.ParametersPage.IsSelected);
        var box = Assert.IsType<TextBox>(Keyboard.FocusedElement);
        Assert.Equal(("5", "5"), (box.Text, box.SelectedText));
        Type("7");
        Press(EnterKey);
        Assert.Equal("7", Parameter("Delay").Item.Value);
        // The panel of the project comes back when it was closed.
        _window.ShowTool("Group Addresses");
        _window.RemovePanel(_window.ProjectPanel);
        Settle();
        Go("1.1.1");
        Assert.True(_window.ProjectPanel.IsOpen);
        Assert.Equal("1.1.1", Assert.IsType<Device>(Assert.Single(_window.Selection)).IndividualAddressString);
        // And it comes from the overview of the projects.
        _window.SetOverview(true);
        Settle();
        Go("0/0/1");
        Assert.True(_window.Tree.IsVisible);
        Assert.IsType<GroupAddress>(Assert.Single(_window.Selection));
    });

    private PlacedParameter Parameter(string label) => ProjectWords.ParametersOf(Second).Single(p => p.Item.Label == label);

    [Fact]
    public void Quick_goes_on_from_one_thing_to_the_next() => With(() =>
    {
        Open();
        Look("1.1.1");
        Press(TabKey);
        var lines = LinesOf(QuickNow);
        Assert.Equal(("Actions: all", "*Edit Parameters"), (lines[0][..12], lines[1]));
        Assert.Equal(["1: Channel A, Switch"], Under("Group objects", lines));
        Assert.Equal(["0/0/1  Kitchen", "2/1/1  Everything off"], Under("Group addresses", lines));
        Assert.Equal(["1.1  Living", "Kitchen"], Under("Where it is", lines));
        // Page Down goes over the actions to what is in it, and what is typed looks in all of it.
        Press(PageDownKey);
        Assert.Equal(("1: Channel A, Switch", "0/0/1 Kitchen, 2/1/1 Everything off"), (ChosenOf(QuickNow), DetailsNow(QuickNow)));
        Press(TabKey);
        lines = LinesOf(QuickNow);
        Assert.Equal(["0/0/1  Kitchen", "2/1/1  Everything off"], Under("Linked with", lines));
        Assert.Equal(["1.1.1  Switch 2-fold"], Under("Where it is", lines));
        Type("every");
        Assert.Equal("2/1/1  Everything off", ChosenOf(QuickNow));
        Press(TabKey);
        // The other end of it: all devices that this group address reaches.
        Assert.Equal(["1.1.1 Switch 2-fold"], Under("Linked with", LinesOf(QuickNow)));
        Assert.Equal(["", "1.1.1 Switch 2-fold", "1: Channel A, Switch", "2/1/1 Everything off"], QuickNow.Steps);
        Press(EscapeKey);
        Assert.Equal(("every", "2/1/1  Everything off"), (QuickNow.Field.Text, ChosenOf(QuickNow)));
        Press(EscapeKey);
        Press(EscapeKey);
        Press(EscapeKey);
        Assert.False(QuickNow.IsOpen);
        // A room and a line have their devices, and a group what is below it.
        foreach (var (text, head, first) in new[] { ("house room", "Devices", "1.1.1  Switch 2-fold"), ("1.1", "Devices", "1.1.1  Switch 2-fold"), ("central", "Middle groups", "2/1  All"), ("central", "Group addresses", "2/1/1  Everything off"), ("0/0", "Where it is", "0  Light") })
        {
            Look(text);
            Press(TabKey);
            Assert.Equal(first, Under(head, LinesOf(QuickNow)).First());
            Press(EscapeKey);
        }
        // The actions are for the thing that was found, and not for what is chosen in the tree.
        Look("0/0/2");
        Press(TabKey);
        Type("delete");
        Answer(true, () => Press(EnterKey));
        Settle();
        Assert.DoesNotContain(_window.Model!.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>(), g => g.Name == "Hall");
    });

    [Fact]
    public void Quick_makes_a_group_address_that_is_not_there() => With(() =>
    {
        var m = Open();
        Assert.Equal(["New:", "*New group address 0/0/9 “Garden lamp”"], Look("0/0/9 Garden lamp"));
        Assert.Equal("in 0/0  Switching", DetailsNow(QuickNow));
        Press(EnterKey);
        Settle();
        var made = Assert.IsType<GroupAddress>(Assert.Single(_window.Selection));
        Assert.Equal(("0/0/9", "Garden lamp", "Switching"), (made.AddressString, made.Name, made.Parent.Name));
        m.File.History.Undo();
        Settle();
        // Its groups are made too when there are none, and all of it is one step.
        Look("5/1/3");
        Assert.Equal(("New group address 5/1/3", "with a new group for it"), (ChosenOf(QuickNow), DetailsNow(QuickNow)));
        Press(EnterKey);
        Settle();
        Assert.Equal("5/1/3", Assert.IsType<GroupAddress>(Assert.Single(_window.Selection)).AddressString);
        Assert.Single(m.File.History.Undoable);
        // What is there already is found, and what is no address of this project is not offered.
        foreach (var text in new[] { "0/0/1", "0/0", "9/9/999", "1/2/3/4", "40/1/1", "5", "a/b/c" }) Assert.DoesNotContain("New:", Look(text));
    });

    [Fact]
    public void Quick_sets_a_parameter_from_its_list() => With(() =>
    {
        Open();
        Select("1.1.2");
        Look("channels");
        Assert.Equal(("Channels", "two"), (ChosenOf(QuickNow), QuickNow.Chosen!.Line!.Note));
        Press(TabKey);
        // It begins with the one that holds now.
        Assert.Equal(["one", "*two"], LinesOf(QuickNow));
        Press(UpKey);
        Press(EnterKey);
        Settle();
        Assert.Equal("1", Parameter("Channels").Item.Value);
        // The second channel is gone with it, also from what is found.
        Assert.DoesNotContain("Group objects:", Look("channel b"));
        Assert.Single(_window.Model!.File.History.Undoable);
    });

    [Fact]
    public void Quick_follows_the_project_while_it_is_open() => With(() =>
    {
        var m = Open();
        var hall = m.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().Single(g => g.Name == "Hall");
        Look("hall");
        Assert.Equal("0/0/2  Hall", ChosenOf(QuickNow));
        // Somebody else, an app or an agent, gives it another name.
        hall.Name = "Hall ceiling";
        Settle();
        Assert.Equal("0/0/2  Hall ceiling", ChosenOf(QuickNow));
        Press(TabKey);
        Assert.Contains("*Link with…", LinesOf(QuickNow));
        Workbench.Delete([hall]);
        Settle();
        Assert.Equal(["It is not there any more."], LinesOf(QuickNow));
        Press(EnterKey);
        Assert.True(QuickNow.IsOpen);
        Press(EscapeKey);
        Assert.Equal("Nothing fits “hall”:", LinesOf(QuickNow)[0]);
        m.File.History.Undo();
        Settle();
        Assert.Equal("0/0/2  Hall ceiling", ChosenOf(QuickNow));
        // Ctrl+Enter does something and stays: one after the other.
        Look("0/0/7");
        Chord(EnterKey, ControlKey);
        Settle();
        Assert.True(QuickNow.IsOpen);
        Assert.Contains(m.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>(), g => g.AddressString == "0/0/7");
        Assert.DoesNotContain("New:", LinesOf(QuickNow));
    });

    [Fact]
    public void Quick_remembers_the_things_of_each_project() => With(() =>
    {
        var file = ExampleFile("Garage");
        Assert.True(_window.Open(file));
        Settle();
        string[] Last()
        {
            Press(32, true);
            var last = Under("Used last", LinesOf(QuickNow));
            Press(EscapeKey);
            return last;
        }
        void Go(string text) { Look(text); Press(EnterKey); Settle(); }
        Assert.Empty(Last());
        Go("0/0/2");
        Go("channel b");
        Go("mess");
        Go("house room");
        Select("Trades");
        Assert.Equal(["Kitchen", "Messages", "2: Channel B, Switch too", "0/0/2  Hall"], Last());
        // What is chosen now is what the menu begins with, and it is not told twice.
        Select("0/0/2");
        Assert.DoesNotContain("0/0/2  Hall", Last());
        // It is kept beside the view of the project, with nothing in it but its own names, and the project knows nothing of it.
        Assert.False(_window.Model!.File.IsChanged);
        var kept = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "settings"), "*.used.json", SearchOption.AllDirectories));
        Assert.DoesNotContain("Kitchen", File.ReadAllText(kept));
        Assert.DoesNotContain("used", File.ReadAllText(Path.Combine(_folder, "settings", "quick.json")));
        // Another project has its own, and this one still has it when it is opened again.
        Assert.True(_window.CloseProject());
        Assert.True(_frame.Open(ExampleFile("Office")));
        Settle();
        Select("Trades");
        Assert.Equal(["Messages"], Last());
        Assert.True(_frame.Current!.CloseProject());
        Assert.True(_frame.Open(file));
        Settle();
        Select("Trades");
        Assert.Equal(["Kitchen", "Messages", "2: Channel B, Switch too", "0/0/2  Hall"], Last());
    });

    // ------------------------------------------------------------ a very large project

    /// <summary>A made-up project of any size.</summary>
    private string HugeFile(int devices, int groups)
    {
        var path = Path.Combine(_folder, "Huge.knxproj");
        using var project = KnxProject.Open(SixSeven.Sdk.Tests.Sample.Zip());
        var (ns, random, puid) = (project.Ns, new Random(1), 1000);
        string[] rooms = ["Kitchen", "Living room", "Hall", "Bedroom", "Bathroom", "Study", "Terrace", "Garage", "Küche", "Кухня"], things = ["ceiling", "wall lamp", "blind left", "blind right", "socket", "setpoint", "status", "scene"];
        string Any(string[] all) => all[random.Next(all.Length)];
        XElement Made(string kind, string id, int number, params object[] more) => new(ns + kind, new XAttribute("Id", $"P-0001-0_{id}-{number}"), new XAttribute("Puid", ++puid), more);
        XElement One(Dictionary<int, XElement> all, int number, XElement into, Func<XElement> make)
        {
            if (!all.TryGetValue(number, out var e)) into.Add(all[number] = e = make());
            return e;
        }
        var (topology, house, ranges) = (project.Data.Descendants(ns + "Topology").First(), project.Data.Descendants(ns + "Space").First(), project.Data.Descendants(ns + "GroupRanges").First());
        var like = project.Data.Descendants(ns + "DeviceInstance").Last();
        Dictionary<int, XElement> areas = [], segments = [], parts = [], mains = [], middles = [];
        for (var n = 0; n < devices; n++)
        {
            var (area, line) = (2 + n / 3840, 1 + n / 256 % 15);
            var a = One(areas, area, topology, () => Made("Area", "A", area, new XAttribute("Address", area), new XAttribute("Name", $"Building {area}")));
            var segment = One(segments, area * 100 + line, new("none"), () =>
            {
                var s = Made("Segment", "S", area * 100 + line, new XAttribute("Number", 0), new XAttribute("MediumTypeRefId", "MT-0"));
                a.Add(Made("Line", "L", area * 100 + line, new XAttribute("Address", line), new XAttribute("Name", $"Floor {line}"), s));
                return s;
            });
            // The one above has put it into nothing.
            var device = new XElement(like);
            device.SetAttributeValue("Id", $"P-0001-0_DI-{100 + n}");
            device.SetAttributeValue("Address", n % 256);
            device.SetAttributeValue("Name", $"{Any(rooms)} {Any(things)}");
            device.SetAttributeValue("Puid", ++puid);
            segment.Add(device);
            One(parts, n / 10, house, () => Made("Space", "BP", 100 + n, new XAttribute("Type", "Room"), new XAttribute("Name", $"Room {n / 10}"))).Add(new XElement(ns + "DeviceInstanceRef", new XAttribute("RefId", $"P-0001-0_DI-{100 + n}")));
        }
        ranges.RemoveNodes();
        for (var n = 1; n <= groups; n++)
        {
            XElement Range(int id, int from, int to, string name) => Made("GroupRange", "GR", id, new XAttribute("RangeStart", Math.Max(1, from)), new XAttribute("RangeEnd", to), new XAttribute("Name", name));
            var main = One(mains, n >> 11, ranges, () => Range(1000 + (n >> 11), n >> 11 << 11, (n >> 11 << 11) + 2047, Any(things)));
            var middle = One(middles, n >> 8, main, () => Range(2000 + (n >> 8), n >> 8 << 8, (n >> 8 << 8) + 255, Any(rooms)));
            middle.Add(Made("GroupAddress", "GA", n, new XAttribute("Address", n), new XAttribute("Name", $"{Any(rooms)} {n % 97} {Any(things)}"), new XAttribute("DatapointType", "DPST-1-1")));
        }
        project.Information.SetAttributeValue("LastUsedPuid", puid);
        project.Save(path);
        return path;
    }

    [Fact]
    public void Quick_is_quick_in_a_very_large_project() => With(() =>
    {
        Assert.True(_window.OpenCopy(HugeFile(5_000, 50_000)));
        Settle();
        var i = _window.Model!.Project.DefaultInstallation;
        Assert.Equal((5_002, 50_000), (i.AllDevices.Count, i.AllGroupAddresses.Count));
        Select("2.1.0");
        var clock = Stopwatch.StartNew();
        double Took() { var t = clock.Elapsed.TotalMilliseconds; clock.Restart(); return t; }
        // It is there long before all words are, and they follow while somebody types. The limits are wide, for other tests run beside it.
        var words = _window.Words!;
        words.Renew(null, TimeSpan.FromMilliseconds(40));
        Assert.False(words.IsReady);
        Assert.InRange(Took(), 0, 500);
        Look("kit ceil");
        Assert.Equal((5_002, 50_000), (words[ShelfOf.Devices].Things.Count, words[ShelfOf.GroupAddresses].Things.Count));
        foreach (var (text, first) in new[] { ("3.2.7", "3.2.7  "), ("24/3/80", "24/3/80  "), ("room 77", "Room 77"), ("kitchn", "") })
        {
            Press(A, true);
            Type(text);
            Took();
            QuickNow.Finish();
            Assert.InRange(Took(), 0, 1000);
            Assert.StartsWith(first, ChosenOf(QuickNow));
        }
        // After a change only the words of what was changed are made again.
        var (devices, groups) = (words[ShelfOf.Devices], words[ShelfOf.GroupAddresses]);
        i.AllDevices.Of<Device>().Last().Name = "Quite another one";
        Assert.Equal(["Devices:", "*3.5.135  Quite another one"], Look("quite another"));
        Assert.Same(groups, words[ShelfOf.GroupAddresses]);
        Assert.Equal(1, words[ShelfOf.Devices].Words.Zip(devices.Words).Count(w => w.First != w.Second));
    });
}
