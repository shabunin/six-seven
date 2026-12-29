using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;

namespace SixSeven.Host.Tests;

// The telegrams of one connection or of one group address, in a window of their own.
public sealed partial class WindowTests
{
    private static byte[] Between(ushort source, ushort destination, params byte[] content) =>
        new Telegram { Source = source, Destination = destination, Priority = Priority.System, Content = content }.ToFrame(Telegram.Indication);

    /// <summary>One device asks another in a connection what it is.</summary>
    private static readonly byte[][] Asking =
    [
        Between(0x1102, 0x1101, 0x80), Between(0x1102, 0x1101, 0x43, 0), Between(0x1101, 0x1102, 0xC2),
        Between(0x1101, 0x1102, 0x43, 0x40, 0x07, 0xB0), Between(0x1102, 0x1101, 0xC2), Between(0x1102, 0x1101, 0x81),
    ];

    private void Hear(VirtualInterface at, params byte[][] all)
    {
        var wanted = Telegrams.Lines.Count + all.Length;
        foreach (var frame in all) at.Tell(frame).Wait();
        Until(() => Telegrams.Lines.Count == wanted);
    }

    /// <summary>What stands in some columns of the rows that are seen.</summary>
    private static string[] Seen(BusView view, params string[] columns)
    {
        var heads = HeadsOf(view).ToList();
        return [.. view.Telegrams.Items.Cast<object>().Select(i => string.Join(" | ", columns.Select(c => (view.Telegrams.Columns[heads.IndexOf(c)].GetCellContent(i) as TextBlock)?.Text)))];
    }

    private static List<Window> FollowWindows => [.. Application.Current.Windows.OfType<Window>().Where(w => w is not MainWindow && w.Content is BusView)];

    /// <summary>Opens the menu of a telegram and takes an entry of it.</summary>
    private void FromMenu(BusView view, BusLine line, string entry)
    {
        view.Telegrams.ScrollIntoView(line);
        Settle();
        view.Telegrams.SelectedItem = line;
        Settle();
        Click((UIElement)view.Telegrams.ItemContainerGenerator.ContainerFromItem(line), button: 1);
        Settle(300);
        Click(entry);
        Settle();
    }

    /// <summary>Where the last window has opened.</summary>
    private Point _followed;

    /// <returns>The window that has opened, and what is in it.</returns>
    private (Window Window, BusView View) Follow(BusView view, BusLine line, string entry)
    {
        var before = FollowWindows;
        FromMenu(view, line, entry);
        var window = Assert.Single(FollowWindows.Except(before));
        // It must not lie over the monitor, for that is clicked next.
        _followed = new(window.Left, window.Top);
        (window.Left, window.Top) = (3000, 100);
        Settle();
        return (window, (BusView)window.Content);
    }

    [Fact]
    public void A_connection_is_followed_from_its_beginning_to_its_end() => WithBus((bus, at) =>
    {
        HearSome(at);
        // The same two had a connection before that, and have another one after it. What is said between them without one is not of it either.
        Hear(at, [Asking[0], Asking[5], .. Asking[..3], Between(0x1109, 0x1101, 0x80), Between(0x1102, 0x1101, 3, 0), Group(0x1102, 1, 0, 0x81), .. Asking[3..], Asking[0]]);
        var (window, view) = Follow(Telegrams, Telegrams.Lines[11], "_Follow connection");
        var place = _followed;
        const string title = "Connection 1.1.2 Two channels ↔ 1.1.1 Switch 2-fold";
        Assert.Equal(title, window.Title);
        // Both have their place in the row, and the telegrams have the numbers that they have in the monitor. The first row there is its start.
        Assert.Equal(["#", "Time", "Flags", "Direction", "Seq", "Type", "Info"], HeadsOf(view));
        Assert.Equal(
        [
            "7 | 1.1.2 → 1.1.1 |  | Connect | ", "8 | 1.1.2 → 1.1.1 | 0 | Device descriptor read | type 0", "9 | 1.1.2 ← 1.1.1 | 0 | Ack 0 | ",
            "13 | 1.1.2 ← 1.1.1 | 0 | Device descriptor response | mask 07B0", "14 | 1.1.2 → 1.1.1 | 0 | Ack 0 | ", "15 | 1.1.2 → 1.1.1 |  | Disconnect | ",
        ], Seen(view, "#", "Direction", "Seq", "Type", "Info"));
        Assert.Matches(@"^Closed by 1\.1\.2, duration 0[.,]\d{3} s$", view.State.Text);
        Assert.Equal("6 telegrams", view.Count.Text);
        // It is opened at the telegram that was chosen, and the keys go on from there.
        Assert.Equal(13, Assert.Single(view.Selected).Number);
        Assert.Contains("Device descriptor response", LayersOf(view.Details)[^1]);
        Press(Down);
        Assert.Equal(14, Assert.Single(view.Selected).Number);
        CaptureDemo(window, "follow-connection");
        // It is over.
        Hear(at, Asking[1..]);
        Assert.Equal(6, view.Lines.Count);

        // The same once more goes to the window that is there.
        FromMenu(Telegrams, Telegrams.Lines[6], "_Follow connection");
        Assert.Same(window, Assert.Single(FollowWindows));
        Assert.Equal(8, Assert.Single(view.Selected).Number);
        InWindow<SheetsWindow>(() => Click(view.PrintButton), w => Assert.Equal(title, w.Title));
        // The next one has a window of its own, and one does not hide the other.
        var (second, next) = Follow(Telegrams, Telegrams.Lines[^1], "_Follow connection");
        Assert.Equal(new Vector(32, 32), _followed - place);
        Assert.Equal(["Connect", "Device descriptor read", "Ack 0", "Device descriptor response", "Ack 0", "Disconnect"], Seen(next, "Type"));
        second.Close();
        window.Close();
    });

    /// <summary>It is chosen in the panel of the project then, and the buttons at the top are for it.</summary>
    [Fact]
    public void A_telegram_leads_to_its_device_in_the_project() => WithBus((bus, at) =>
    {
        HearSome(at);
        Hear(at, Asking);
        var (window, view) = Follow(Telegrams, Telegrams.Lines[^1], "_Follow connection");
        var panel = _window.OpenPanel("Topology", Dock.Top);
        foreach (var n in NodesOf(panel.Project!.Outline)) n.IsExpanded = true;
        Settle();
        ClickLine(panel.Project.Outline, "1.1.1");
        Assert.Equal("Topology", _window.Breadcrumb.Text);
        FromMenu(view, view.Lines[0], "_Go to it in the project");
        Assert.Contains("1.1.2", _window.Breadcrumb.Text);
        Click(_window.DeleteQuick);
        Settle();
        Assert.Equal(["1.1.1"], AddressesOfDevices);
        window.Close();
    });

    /// <summary>A download has thousands of telegrams, and the chosen one has to be in sight.</summary>
    [Fact]
    public void A_long_connection_is_opened_at_the_chosen_telegram() => WithBus((bus, at) =>
    {
        HearSome(at);
        Hear(at, [Asking[0], .. Enumerable.Range(0, 60).Select(n => Between(0x1102, 0x1101, (byte)(0xC2 | n % 16 << 2))), Asking[5]]);
        var line = Telegrams.Lines[33];
        var (window, view) = Follow(Telegrams, line, "_Follow connection");
        void SeesOnly(long number)
        {
            var chosen = Assert.Single(view.Selected);
            Assert.Equal(number, chosen.Number);
            var row = Assert.IsType<DataGridRow>(view.Telegrams.ItemContainerGenerator.ContainerFromItem(chosen));
            Assert.InRange(row.TranslatePoint(new(), view.Telegrams).Y, 0, view.Telegrams.ActualHeight - row.ActualHeight);
            Assert.True(row.IsKeyboardFocusWithin);
        }
        SeesOnly(line.Number);
        Press(Down);
        SeesOnly(line.Number + 1);
        // It is far from there, and the window is there already.
        FromMenu(Telegrams, Telegrams.Lines[^4], "_Follow connection");
        SeesOnly(Telegrams.Lines[^4].Number);
        window.Close();
    });

    [Fact]
    public void A_connection_that_is_open_is_followed_while_it_goes_on() => WithBus((bus, at) =>
    {
        HearSome(at);
        Hear(at, Asking[..2]);
        var (window, view) = Follow(Telegrams, Telegrams.Lines[^1], "_Follow connection");
        Assert.Equal(["Connect", "Device descriptor read"], Seen(view, "Type"));
        Assert.Equal("Connection open", view.State.Text);
        Assert.Empty(view.Selected);
        Press(UpKey);
        Assert.Equal("Connect", Assert.Single(view.Selected).What);
        Hear(at, [Group(0x1102, 1, 0, 0x81), Asking[2], Asking[3]]);
        Assert.Equal(["Connect", "Device descriptor read", "Ack 0", "Device descriptor response"], Seen(view, "Type"));
        Assert.Equal("4 telegrams", view.Count.Text);
        // The device has closed it, and the other one does so too.
        Hear(at, Between(0x1101, 0x1102, 0x81), Asking[5]);
        Assert.StartsWith("Closed by 1.1.1, duration ", view.State.Text);
        Hear(at, Asking);
        Assert.Equal(["Disconnect", "Disconnect"], Seen(view, "Type")[4..]);
        window.Close();

        // Nobody has closed the last one before the next has begun.
        Hear(at, Asking[0], Asking[1], Asking[0]);
        (window, view) = Follow(Telegrams, Telegrams.Lines[^2], "_Follow connection");
        Assert.Equal(("No T_Disconnect", 2), (view.State.Text, view.Lines.Count));
        window.Close();
    });

    [Fact]
    public void A_group_address_is_followed_while_its_telegrams_come() => WithBus((bus, at) =>
    {
        HearSome(at);
        var (window, view) = Follow(Telegrams, Telegrams.Lines[0], "_Follow group address");
        Assert.Equal("Group address 0/0/1 Kitchen", window.Title);
        // What is the same in all rows does not have to stand in each.
        Assert.Equal(["#", "Time", "Service", "Flags", "Prio", "Source", "Source Name", "Hops", "Type", "Info"], HeadsOf(view));
        Assert.Equal(["2 | 1.1.2 | $01 | On", "4 | 1.1.2 | $00 | Off"], Seen(view, "#", "Source", "Info"));
        Assert.Equal("Recording", view.State.Text);
        Hear(at, Group(0x1109, 0x3105, 0, 0x80, 0x0C, 0x1A), Group(0x1101, 1, 0, 0x41));
        Assert.Equal(["2 | 1.1.2 | Write", "4 | 1.1.2 | Write", "6 | 1.1.1 | Response"], Seen(view, "#", "Source", "Type"));
        CaptureDemo(window, "follow-group");

        // The project calls it something else by now.
        _window.Model!.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().First().Name = "Pantry";
        Settle();
        Assert.Equal("Group address 0/0/1 Pantry", window.Title);

        // When the monitor is stopped, that is seen here. What is thrown away there stays here, and the numbers go on.
        Click(Telegrams.StopButton);
        Settle();
        Assert.Equal("Recording stopped", view.State.Text);
        Assert.Equal("Stop | By user", Seen(view, "Service", "Info")[^1]);
        Answer(true, () => Click(Telegrams.ClearButton));
        Assert.Empty(Telegrams.Lines);
        Click(Telegrams.StartButton);
        Hear(at, Group(0x1102, 1, 0, 0x80));
        Assert.Equal(["Stop", "Start", "from bus"], Seen(view, "Service")[^3..]);
        Assert.Equal(4, view.Lines.Count);
        Assert.Equal(view.Telegrams.Items.Cast<BusLine>().Select(l => l.Number).Order().Distinct(), view.Telegrams.Items.Cast<BusLine>().Select(l => l.Number));

        // It belongs to the project, and goes with it.
        const int no = 7;
        Portable.Windows.HiddenHost.Answer = _ => no;
        try { Assert.True(_window.CloseProject()); } finally { Portable.Windows.HiddenHost.Answer = null; }
        Settle();
        Assert.Empty(FollowWindows);
    });

    /// <summary>Not every telegram is of a connection or for a group address.</summary>
    [Fact]
    public void The_entry_says_what_is_followed() => WithBus((bus, at) =>
    {
        HearSome(at);
        Hear(at, Between(0x1102, 0x1101, 3, 0), Asking[0], Between(0x1101, 0x1102, 3, 0x40, 0x07, 0xB0), new Telegram { Source = 0x1109, IsGroup = true, Content = [1, 0] }.ToFrame(Telegram.Indication));
        var (window, view) = Follow(Telegrams, Telegrams.Lines[3], "_Follow connectionless communication");
        Assert.Equal("Connectionless communication 1.1.2 Two channels ↔ 1.1.1 Switch 2-fold", window.Title);
        Assert.Equal(["1.1.2 → 1.1.1 | Device descriptor read", "1.1.2 ← 1.1.1 | Device descriptor response"], Seen(view, "Direction", "Type"));
        Assert.DoesNotContain("Seq", HeadsOf(view));
        window.Close();
        (window, view) = Follow(Telegrams, Telegrams.Lines[^1], "_Follow broadcast communication");
        Assert.Equal(("Broadcast communication", "1.1.9 | Individual address read"), (window.Title, Assert.Single(Seen(view, "Source", "Type"))));
        // There is nothing else in it to follow, and nothing to send.
        Assert.DoesNotContain(view.Telegrams.ContextMenu!.Items.OfType<MenuItem>(), i => $"{i.Header}".Contains("Follow", StringComparison.Ordinal));
        Assert.False(view.StartButton.IsVisible || view.ClearButton.IsVisible || view.ReplayButton.IsVisible || view.InterfaceButton.IsVisible);
        window.Close();
        // Several telegrams, or the place where the recording has begun, have nothing in common.
        MenuItem Entry() => Telegrams.Telegrams.ContextMenu!.Items.OfType<MenuItem>().Single(i => $"{i.Header}".Contains("Follow", StringComparison.Ordinal));
        foreach (var some in new Action[] { Telegrams.Telegrams.SelectAll, () => Telegrams.Telegrams.SelectedIndex = 0 })
        {
            some();
            Settle();
            Telegrams.Telegrams.ContextMenu!.IsOpen = true;
            Settle();
            Assert.Equal(("_Follow", false), (Entry().Header, Entry().IsEnabled));
            Telegrams.Telegrams.ContextMenu!.IsOpen = false;
            Settle();
        }
    });

    /// <summary>Whichever telegram is chosen, and whether they are all there or still come: a conversation is always the same.</summary>
    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5)]
    public void A_telegram_belongs_to_one_conversation(int seed)
    {
        var random = new Random(seed);
        var all = new Recording(MonitorMode.Groups, new());
        var live = new List<(BusLine Line, Conversation Talk)>();
        var time = new DateTime(2026, 1, 2, 3, 4, 5);
        ushort Someone() => (ushort)(0x1101 + random.Next(3));
        for (var n = 1; n <= 400; n++)
        {
            time = time.AddMilliseconds(random.Next(100));
            if (random.Next(20) == 0) { if (all.IsRunning) all.End(time, "By user"); else all.Begin(time, "Lab", "Connected"); continue; }
            var (one, other) = (Someone(), Someone());
            if (one == other) continue;
            all.Add(new Heard(n, time, random.Next(12) switch
            {
                0 or 1 => new Telegram { Source = one, Destination = other, Content = [0x80] },
                2 => new Telegram { Source = one, Destination = other, Content = [0x80], IsRepeated = true },
                3 or 4 => new Telegram { Source = one, Destination = other, Content = [0x81] },
                5 or 6 => new Telegram { Source = one, Destination = other, Content = [0x43, 0] },
                7 => new Telegram { Source = one, Destination = other, Content = [0xC2] },
                8 or 9 => new Telegram { Source = one, Destination = other, Content = [3, 0] },
                10 => new Telegram { Source = one, Destination = (ushort)(1 + random.Next(2)), IsGroup = true, Content = [0, 0x81] },
                _ => new Telegram { Source = one, IsGroup = true, Content = [1, 0] },
            }));
            if (random.Next(5) == 0) live.Add((all.Lines.Last(), new(all, all.Lines.Last())));
        }
        static long[] Rows(Conversation c) => [.. c.Lines.Select(l => l.Of!.Number)];
        static long[] Telegrams(Conversation c) => [.. c.Lines.Where(l => l.Cut == null).Select(l => l.Of!.Number)];
        var seen = new Dictionary<long, long[]>();
        foreach (var line in all.Lines.Where(l => l.Cut == null))
        {
            var mine = Telegrams(new(all, line));
            Assert.Contains(line.Number, mine);
            Assert.Equal(mine.Order(), mine);
            // All of them are of the same, and none is in two of them.
            foreach (var n in mine) if (!seen.TryAdd(n, mine)) Assert.Equal(seen[n], mine);
        }
        foreach (var (line, talk) in live)
        {
            var later = new Conversation(all, line);
            Assert.Equal(Rows(later), Rows(talk));
            Assert.Equal((later.State, later.Count), (talk.State, talk.Count));
            Assert.True(talk.Covers(later) && later.Covers(talk));
        }
    }

    /// <summary>What the devices have answered on the line stands beside its telegram there too, also when it comes later.</summary>
    [Fact]
    public void A_connection_is_followed_on_the_line() => WithBus((bus, at) =>
    {
        static byte[] Frame(byte[] cemi)
        {
            var t = Telegram.TryRead(cemi, out var read) ? read : throw new InvalidOperationException();
            byte[] frame = [0xB0, (byte)(t.Source >> 8), (byte)t.Source, (byte)(t.Destination >> 8), (byte)t.Destination, (byte)(0x60 | t.Content.Length - 1), .. t.Content];
            return [0x2B, 7, 3, 1, 0, 4, 2, 0x10, 0x20, .. frame, (byte)~frame.Aggregate((a, b) => (byte)(a ^ b))];
        }
        _window.ShowDiagnostics(DiagnosticsView.BusMonitor);
        Settle();
        Click("Start");
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: true });
        TellFrames(at, Frame(Asking[0]), Acknowledged, Frame(Asking[1]));
        Until(() => Telegrams.Lines.Count == 2);
        var (window, view) = Follow(Telegrams, Telegrams.Lines[0], "_Follow connection");
        Assert.Equal(["Connect | Ack", "Device descriptor read | "], Seen(view, "Type", "Ack"));
        at.Tell([.. Acknowledged[..4], 3, .. Acknowledged[5..]]).Wait();
        Until(() => Telegrams.Lines[1].Ack == "Ack");
        Assert.Equal(["Connect | Ack", "Device descriptor read | Ack"], Seen(view, "Type", "Ack"));
        // Nobody has taken the next one: something else is on the line already.
        TellFrames(at, Frame(Asking[2]), OnTheLine(0x1102, 1, 1));
        Until(() => Telegrams.Lines.Count == 4);
        Assert.Equal("Ack 0 | none", Seen(view, "Type", "Ack")[^1]);
        Click(Telegrams.StopButton);
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: false });
        Assert.Equal("Recording stopped", view.State.Text);
        window.Close();
    });

    [Fact]
    public void Telegrams_of_a_file_are_followed_too() => WithBus((bus, at) =>
    {
        HearSome(at);
        Hear(at, Asking);
        var (first, second) = (Path.Combine(_folder, "all.xml"), Path.Combine(_folder, "one.xml"));
        BusRecord.Save(first, _window.Monitors[MonitorMode.Groups].ForFile(Telegrams.Lines));
        var record = _window.ShowTelegrams(first);
        Settle();
        var all = (BusView)record.Content;
        var (window, view) = Follow(all, all.Lines[^2], "_Follow connection");
        Assert.Equal(6, view.Lines.Count);
        Assert.StartsWith("Closed by 1.1.2, duration ", view.State.Text);
        // A file with one connection tells too where it was recorded.
        Portable.Windows.HiddenHost.Picker = _ => [second];
        try { Click(view.SaveButton); } finally { Portable.Windows.HiddenHost.Picker = null; }
        Assert.Equal(["Start Lab", .. Enumerable.Repeat("telegram", 6)], BusRecord.Read(second).Select(e => e.Cut is { } c ? $"{(c.IsStart ? "Start" : "Stop")} {c.Connection}" : "telegram"));
        window.Close();
        // An app may put another file after the first.
        (window, view) = Follow(all, all.Lines[0], "_Follow group address");
        Assert.Equal(("Group address 0/0/1 Kitchen", "", "2 telegrams"), (window.Title, view.State.Text, view.Count.Text));
        all.ShowRecord(BusRecord.Read(first), _window.Model);
        Settle();
        Assert.Equal("4 telegrams", view.Count.Text);
        // It has what it needs without the other window, and without the project.
        record.Close();
        Assert.Equal([" | $01 | On", " | $00 | Off", "Start | Connected to Lab", " | $01 | On", " | $00 | Off"], Seen(view, "Service", "Info").Select(r => r.Replace("from bus", "", StringComparison.Ordinal)));
        Assert.True(_window.CloseProject());
        Assert.Same(window, Assert.Single(FollowWindows));
        window.Close();
    });
}
