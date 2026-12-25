using System.Diagnostics;

namespace SixSeven.Host.Tests;

/// <summary>The search of the quick menu, without a window.</summary>
public sealed class FinderTests
{
    private static readonly string[] Rooms = ["Kitchen", "Living room", "Hall", "Bedroom", "Garage", "Küche", "Büro", "Кухня", "Ёлка", "Κουζίνα"];
    private static readonly (string Name, string Menu)[] Commands =
    [
        ("Add device", "Add"), ("Add group address", "Add"), ("Save project", "File"), ("Save project as…", "File"), ("Open project…", "File"), ("Group monitor", "Diagnostics"), ("Bus monitor", "Diagnostics"),
        ("Group Addresses", "Panels"), ("Topology", "Panels"), ("Catalog", "Panels"), ("Undo", "Edit"), ("Settings…", "Tools"), ("Theme", "Settings"), ("Download", "Commissioning"), ("Device Info…", "Commissioning"), ("Replace device…", "Edit")
    ];

    private readonly List<string> _names = [];
    private readonly List<Findable> _places = [];

    public FinderTests()
    {
        void Place(string kind, double weight, IEnumerable<(string Name, Words Words)> things)
        {
            var all = things.ToList();
            _places.Add(new([.. all.Select(t => t.Words)]) { Weight = weight });
            _names.AddRange(all.Select((t, i) => $"{_places.Count - 1}:{i}={kind} {t.Name}"));
        }
        Place("command", 1, Commands.Select(c => (c.Name, new Words(c.Name, (c.Menu, 0.6)))));
        (string, Words) Device(string address, string name, string room, string product, string order) => ($"{address} {name}", new(address, (name, 1), (room, 0.6), (order, 0.8), (product, 0.6)));
        Place("device", 1, [Device("1.1.1", "Lights of the house", "House / Cabinet", "Switch actuator 8-fold 16 A", "SA8"), Device("1.1.2", "Blinds of the house", "House / Cabinet", "Shutter actuator 4-fold", "JA/S 4.1"),
            .. Rooms.Select((r, i) => Device($"1.1.{10 + i}", $"Button {r}", $"House / Ground floor / {r}", "Push button 4-fold", "PB4"))]);
        (string, Words) Group(string address, string name, string range, string type) => ($"{address} {name}", new(address, (name, 1), (range, 0.6), (type, 0.5)));
        Place("group", 1, Rooms.SelectMany((r, i) => new[] { Group($"0/0/{i + 1}", $"{r} ceiling", "Lights / Switch", "1.001 switch"), Group($"1/0/{i + 1}", $"{r} blind", "Blinds / Up and down", "1.008 up/down") }));
        Place("product", 0.8, new[] { ("Dimming actuator 4-fold", "DA4"), ("Dimmer 4 x 210 W", "U-410"), ("DaliGateway IPS64", "IPS64"), ("Kit for switch sensors", "KS-4") }.Select(p => (p.Item1, new Words(p.Item1, (p.Item2, 1), ("Sample maker", 0.7)))));
    }

    private string[] Find(string text, int most = 5) =>
        [.. Finder.Find(text, _places, most, CancellationToken.None, out _).SelectMany(f => f.Things.Select(t => _names.First(n => n.StartsWith($"{f.Place}:{t}=", StringComparison.Ordinal)).Split('=', 2)[1]))];

    [Theory]
    // The beginnings of words, in any order.
    [InlineData("kit ceil", "group 0/0/1 Kitchen ceiling")]
    [InlineData("ceil kit", "group 0/0/1 Kitchen ceiling")]
    [InlineData("KITCHEN blind", "group 1/0/1 Kitchen blind")]
    [InlineData("but hall", "device 1.1.12 Button Hall")]
    // An address is one word, and the whole one comes first.
    [InlineData("1.1.1", "device 1.1.1 Lights of the house")]
    [InlineData("0/0/1", "group 0/0/1 Kitchen ceiling")]
    [InlineData("1.1 blind", "device 1.1.2 Blinds of the house")]
    [InlineData("1/0 hall", "group 1/0/3 Hall blind")]
    // The first letters of several words.
    [InlineData("ga", "command Group Addresses")]
    [InlineData("gm", "command Group monitor")]
    [InlineData("add dev", "command Add device")]
    // A name before what it is under, and before more of the name.
    [InlineData("save", "command Save project")]
    [InlineData("theme", "command Theme")]
    [InlineData("settings", "command Settings…")]
    // What is written together, and signs that are left out.
    [InlineData("gateway", "product DaliGateway IPS64")]
    [InlineData("ks4", "product Kit for switch sensors")]
    [InlineData("ks-4", "product Kit for switch sensors")]
    [InlineData("ja/s", "device 1.1.2 Blinds of the house")]
    [InlineData("dim 4", "product Dimmer 4 x 210 W")]
    [InlineData("dimm act 4", "product Dimming actuator 4-fold")]
    // Accents and other alphabets.
    [InlineData("kuche ceil", "group 0/0/6 Küche ceiling")]
    [InlineData("KÜCHE CEIL", "group 0/0/6 Küche ceiling")]
    [InlineData("ku\u0308che ceil", "group 0/0/6 Küche ceiling")]
    [InlineData("елка blind", "group 1/0/9 Ёлка blind")]
    [InlineData("κουζινα blind", "group 1/0/10 Κουζίνα blind")]
    // The wrong keyboard.
    [InlineData("вумшсу штащ", "command Device Info…")]
    [InlineData("re[yz", "group 0/0/8 Кухня ceiling")]
    [InlineData("ηαλλ", "group 0/0/3 Hall ceiling")]
    // Letters that are left out, wrong, or swapped.
    [InlineData("ktchn blnd", "group 1/0/1 Kitchen blind")]
    [InlineData("kicthen blind", "group 1/0/1 Kitchen blind")]
    [InlineData("kitxhen blind", "group 1/0/1 Kitchen blind")]
    [InlineData("setings", "command Settings…")]
    [InlineData("saev project", "command Save project")]
    public void The_first_is_what_was_meant(string typed, string first) => Assert.Equal(first, Find(typed).FirstOrDefault());

    [Theory]
    [InlineData("kit ceil xyz")]
    [InlineData("9.9.9")]
    [InlineData("qqqq")]
    [InlineData("")]
    [InlineData("  ")]
    public void What_is_not_there_is_not_found(string typed) => Assert.Empty(Find(typed));

    [Fact]
    public void An_address_is_not_found_by_its_digits_alone()
    {
        // "1.1" is not the 11 of 1/0/11, and 1.1 is not in 11.1.
        var words = new Words("1/0/11", ("Lamp", 1));
        Assert.Equal(0, new Typed("1.1").Fits(words));
        Assert.True(new Typed("11").Fits(words) > 0.8);
        Assert.True(new Typed("1/0").Fits(words) > new Typed("0/1").Fits(words));
    }

    [Fact]
    public void Things_that_fit_the_same_keep_their_order()
    {
        Assert.Equal(["device 1.1.1 Lights of the house", "device 1.1.2 Blinds of the house", "device 1.1.10 Button Kitchen", "device 1.1.11 Button Living room"], Find("1.1", 4));
        var all = Finder.Find("1.1", _places, 4, CancellationToken.None, out _);
        Assert.Equal((4, 12), (all[0].Things.Count, all[0].Count));
    }

    [Fact]
    public void One_more_letter_only_takes_lines_away()
    {
        // The line that is meant does not leave its place while its name is typed on.
        foreach (var (typed, first) in new[] { ("add device", "command Add device"), ("kitchen ceiling", "group 0/0/1 Kitchen ceiling"), ("group monitor", "command Group monitor"), ("topology", "command Topology") })
        {
            var isFirst = false;
            for (var n = 1; n <= typed.Length; n++)
            {
                var now = Find(typed[..n]).FirstOrDefault() == first;
                Assert.True(now || !isFirst, $"\"{typed[..n]}\" finds {Find(typed[..n]).FirstOrDefault()}");
                isFirst = now;
            }
            Assert.True(isFirst);
        }
    }

    [Fact]
    public void What_is_used_often_goes_up()
    {
        Assert.Equal("command Save project", Find("project")[0]);
        _places[0].Lift = i => Commands[i].Name == "Save project as…" ? 0.1 : 0;
        Assert.Equal("command Save project as…", Find("project")[0]);
        // It does not go before a thing that fits far better.
        Assert.Equal("command Undo", Find("undo")[0]);
    }

    [Theory]
    [InlineData("kit sw", "[Kit]chen ceiling", "Lights / [Sw]itch")]
    [InlineData("ceil kit", "[Kit]chen [ceil]ing", "Lights / Switch")]
    [InlineData("ktchn", "[K]i[tch]e[n] ceiling", "Lights / Switch")]
    [InlineData("kicthen", "[Kitchen] ceiling", "Lights / Switch")]
    [InlineData("kc", "[K]itchen [c]eiling", "Lights / Switch")]
    [InlineData("ls", "Kitchen ceiling", "[L]ights / [S]witch")]
    [InlineData("0/0", "Kitchen ceiling", "Lights / Switch")]
    public void The_letters_that_were_found_are_marked(string text, string name, string details)
    {
        string Plain(string s) => s.Replace("[", "").Replace("]", "");
        Finder.Find(text, [new([new(Plain(name), ("0/0/1", 1), (Plain(details), 0.6))])], 5, CancellationToken.None, out var typed);
        var marks = typed.Marks(Plain(name), Plain(details), null);
        string Marked(string s, IReadOnlyList<(int From, int Length)> all) => all.Reverse().Aggregate(s, (t, m) => t.Insert(m.From + m.Length, "]").Insert(m.From, "["));
        Assert.Equal((name, details), (Marked(Plain(name), marks[0]), Marked(Plain(details), marks[1])));
        Assert.Empty(marks[2]);
    }

    [Fact]
    public void Marks_stand_at_the_letters_of_the_text_itself()
    {
        var typed = new Typed("ü");
        Assert.Equal([(5, 1)], typed.Marks("  K. ü")[0]);
        // Half of a sign in a damaged name does no harm.
        Assert.Empty(typed.Marks("a\uD83D b")[0]);
        Assert.True(new Typed("lamp").Fits(new Words("\uD83D\uDCA1 lamp")) > 0.8);
    }

    [Fact]
    public void A_large_project_is_searched_between_two_letters()
    {
        var random = new Random(1);
        string Any(string[] of) => of[random.Next(of.Length)];
        string[] things = ["ceiling", "wall lamp", "blind left", "blind right", "socket", "setpoint", "actual value", "status", "scene", "dimmer"];
        Words[] groups = [.. Enumerable.Range(0, 50_000).Select(i => new Words($"{i >> 11}/{i >> 8 & 7}/{i & 255}", ($"{Any(Rooms)} {i % 97} {Any(things)}", 1), ($"{Any(things)} / {Any(things)}", 0.6), ("1.001 switch", 0.5)))];
        Words[] devices = [.. Enumerable.Range(0, 5_000).Select(i => new Words($"{i >> 12}.{i >> 8 & 15}.{i & 255}", ($"{Any(things)} {Any(Rooms)}", 1), ($"House / Floor {i % 9} / {Any(Rooms)}", 0.6), ("Push button 4-fold with room controller", 0.6), ($"PB{i % 500}/S 4.1", 0.8)))];
        Findable[] places = [new(groups), new(devices)];
        foreach (var typed in new[] { "k", "kit", "kit ceil", "1/2/3", "kicthen", "вумшсу", "nothing like it" })
        {
            // It takes up to 100 ms. The limit is wide, for other tests run at the same time, and the best of several counts.
            var best = Enumerable.Range(0, 5).Min(_ =>
            {
                var clock = Stopwatch.StartNew();
                Finder.Find(typed, places, 5, CancellationToken.None, out var __);
                return clock.Elapsed.TotalMilliseconds;
            });
            Assert.True(best < 1000, $"\"{typed}\" took {best:0} ms");
        }
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<Exception>(() => Finder.Find("kit", places, 5, stop.Token, out _));
    }
}
