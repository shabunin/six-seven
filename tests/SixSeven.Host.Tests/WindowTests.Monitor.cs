using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;
using SixSeven.Core.Sessions;

namespace SixSeven.Host.Tests;

// The pages of the diagnostics: the monitor with its tools, and what can be asked of devices.
public sealed partial class WindowTests
{
    private static byte[] Group(ushort source, ushort group, params byte[] content) =>
        new Telegram { Source = source, Destination = group, IsGroup = true, Content = content }.ToFrame(Telegram.Indication);

    private void HearSome(VirtualInterface at)
    {
        Watch();
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        // Nobody in the project has this address, nor this group address.
        at.Tell(Group(0x1109, 0x3105, 0, 0x80, 0x0C, 0x1A)).Wait();
        at.Tell(Group(0x1102, 1, 0, 0x80)).Wait();
        Until(() => Telegrams.Lines.Count == 3);
    }

    [Fact]
    public void The_monitor_shows_what_a_telegram_is_and_who_is_unknown() => WithBus((bus, at) =>
    {
        HearSome(at);
        var lines = Telegrams.Lines;
        Assert.Equal(["#", "Time", "Service", "Flags", "Prio", "Source", "Source Name", "Destination", "Destination Name", "Function", "Building Part", "Hops", "Type", "Data Type", "Info"],
            HeadsOf(Telegrams));
        Assert.Equal(("from bus", "1.1.2", "0/0/1", "$01 | On"), (lines[0].Direction, lines[0].From, lines[0].To, lines[0].Info));
        Assert.StartsWith("1.001", lines[0].DataType);
        Assert.Empty(lines[0].Marks);
        Assert.Equal([LineMark.UnknownSource, LineMark.UnknownDestination], lines[1].Marks);
        Assert.NotNull(lines[1].Colour);
        CaptureDemo(_frame, "monitor-groups");

        // The chosen telegram stands in the properties, and goes from there with the page. Where the recording begins is none.
        Telegrams.Telegrams.SelectedIndex = 0;
        Settle();
        Assert.DoesNotContain("Telegram", _window.PropertiesTitle.Text);
        Telegrams.Telegrams.SelectedIndex = 1;
        Settle();
        Assert.Equal("Telegram 2", _window.PropertiesTitle.Text);
        var details = _window.Properties.Items.OfType<TextLine>().ToDictionary(l => l.Label, l => l.Value);
        Assert.Equal(("1.1.2", "Two channels", "Kitchen", "On", "No"), (details["Source address"], details["Source name"], details["Destination name"], details["Value"], details["Repeated"]));
        _window.FocusPanel(null);
        Settle();
        Assert.DoesNotContain("Telegram", _window.PropertiesTitle.Text);

        // Columns are chosen as in the other tables.
        var set = new ColumnSet("Telegrams", BusLine.Columns);
        Preferences.Current.Show(set, BusLine.Columns.Single(c => c.Header == "Raw Data"), true);
        Preferences.Current.Show(set, BusLine.Columns.Single(c => c.Header == "Prio"), false);
        Watch();
        Assert.Contains("Raw Data", Telegrams.Telegrams.Columns.Select(c => $"{c.Header}"));
        Assert.DoesNotContain("Prio", Telegrams.Telegrams.Columns.Select(c => $"{c.Header}"));
        Preferences.Current.Reset(set);
    });

    /// <summary>The names of the services are longer than Read and Write, and a new device has the longest address.</summary>
    [Fact]
    public void The_monitor_has_room_for_the_name_of_a_service() => WithBus((bus, at) =>
    {
        _frame.Width = 1800;
        Watch();
        at.Tell(Group(0xFFFF, 0, 0x01, 0x40)).Wait();
        Until(() => Telegrams.Lines.Count == 1);
        Settle();
        foreach (var text in new[] { "15.15.255", "Individual address response" })
        {
            var seen = Below(Telegrams.Telegrams).OfType<TextBlock>().First(t => t.Text == text);
            var whole = new TextBlock { Text = text, FontFamily = seen.FontFamily, FontSize = seen.FontSize };
            whole.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            Assert.InRange(LayoutInformation.GetLayoutSlot(seen).Width, whole.DesiredSize.Width, 400);
        }
    });

    /// <summary>The project does not have the interface of this program. What the devices answer to it is no surprise all the same.</summary>
    [Fact]
    public void A_telegram_to_this_program_is_not_for_an_unknown_device() => WithBus((bus, at) =>
    {
        HearSome(at);
        Select("1.1.1");
        _window.Tree.Focus();
        Press('I', true);
        UntilOver(1);
        Settle(300);
        var answers = Telegrams.Lines.Where(l => l.To == "1.1.250").ToList();
        Assert.NotEmpty(answers);
        Assert.All(answers, l => Assert.Equal(("(this connection)", ""), (l.ToName, string.Join(", ", l.Marks))));
        // This one is not in the project either, but it is another device.
        Hear(at, Between(0x1101, 0x1163, 3, 0));
        Assert.Equal([LineMark.UnknownDestination], Telegrams.Lines[^1].Marks);
        // It is the same in a file, and in a window for this connection.
        var file = Path.Combine(_folder, "asked.xml");
        BusRecord.Save(file, _window.Monitors[MonitorMode.Groups].ForFile(Telegrams.Lines));
        var record = _window.ShowTelegrams(file);
        Settle();
        Assert.Equal(answers.Count, ((BusView)record.Content).Lines.Count(l => l.ToName == "(this connection)" && !l.Marks.Any()));
        record.Close();
        Assert.Contains(new Conversation(_window.Monitors[MonitorMode.Groups], answers[0]).Lines, l => l.ToName == "(this connection)" && !l.Marks.Any());
    });

    private static IEnumerable<string> HeadsOf(BusView view) => view.Telegrams.Columns.Select(c => c.Header is TextBlock t ? t.Text : $"{c.Header}");

    /// <summary>All rows of the monitor that is seen, as the columns Service and Info tell them.</summary>
    private string[] Rows => [.. Telegrams.Telegrams.Items.Cast<BusLine>().Select(l => $"{l.Direction} {l.Info}".TrimEnd())];

    /// <summary>Clicks a page in the list on the left. The rows of a monitor may have the same words.</summary>
    private void GoToPage(string name)
    {
        Click(Below(Diagnosis).OfType<ToolButton>().First(b => b.IsVisible && b.Content is string s && s.EndsWith(name, StringComparison.Ordinal)));
        Settle();
    }

    /// <summary>A telegram to a group address as it is on the line, the way a bus monitor passes it on.</summary>
    private static byte[] OnTheLine(ushort source, ushort group, byte value)
    {
        byte[] frame = [0xBC, (byte)(source >> 8), (byte)source, (byte)(group >> 8), (byte)group, 0xE1, 0, (byte)(0x80 | value)];
        return [0x2B, 7, 3, 1, 0, 4, 2, 0x10, 0x20, .. frame, (byte)~frame.Aggregate((a, b) => (byte)(a ^ b))];
    }
    /// <summary>What the devices answer to it.</summary>
    private static readonly byte[] Acknowledged = [0x2B, 7, 3, 1, 1, 4, 2, 0x10, 0x25, 0xCC];

    /// <summary>The interface passes on these frames, and counts them from 0 to 7.</summary>
    private static void TellFrames(VirtualInterface at, params byte[][] all)
    {
        foreach (var (n, frame) in all.Index()) at.Tell([.. frame[..4], (byte)(n & 7), .. frame[5..]]).Wait();
    }

    [Fact]
    public void A_monitor_that_is_stopped_records_nothing() => WithBus((bus, at) =>
    {
        HearSome(at);
        Assert.Equal("Start Connected to Lab as 1.1.250", Rows[0]);
        Click("Stop");
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => _window.Bus.Last.Count == 4);
        Settle();
        Assert.Equal(3, Telegrams.Lines.Count);
        Assert.Equal("Stop By user", Rows[^1]);
        Assert.Contains("3 telegrams", Text);
        Click("Start");
        at.Tell(Group(0x1102, 1, 0, 0x80)).Wait();
        Until(() => Telegrams.Lines.Count == 4);
        // Nobody has to wonder where the one in between is: the rows tell when it was stopped and started.
        Assert.Equal(["Stop By user", "Start Connected to Lab as 1.1.250", "from bus $00 | Off"], Rows[^3..]);
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7"], Telegrams.Telegrams.Items.Cast<BusLine>().Select(l => $"{l.Number}"));

        // What is in no file is not thrown away without a question.
        Assert.Contains("4 telegrams are not saved", Answer(false, () => Click("Clear")));
        Assert.Equal(4, Telegrams.Lines.Count);
        Answer(true, () => Click("Clear"));
        Assert.Empty(Rows);
        // It still runs.
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => Telegrams.Lines.Count == 1);
    });

    /// <summary>The recording goes on without its page. When the page is opened, or comes back, it stands at the end as if it had been there.</summary>
    [Fact]
    public void A_page_of_a_monitor_opens_at_the_last_telegram() => WithBus((bus, at) =>
    {
        void Hear(int all)
        {
            var recording = _window.Monitors[MonitorMode.Groups];
            while (recording.Count < all) { at.Tell(Group(0x1102, 1, 0, 0x81)).Wait(); var n = recording.Count; Until(() => recording.Count > n); }
        }
        ScrollViewer Rolled() => Below(Telegrams.Telegrams).OfType<ScrollViewer>().First();
        Hear(80);
        Watch();
        Assert.Equal(80, Telegrams.Lines.Count);
        Assert.True(Rolled().ScrollableHeight > 0);
        Assert.Equal(Rolled().ScrollableHeight, Rolled().VerticalOffset);

        GoToPage("Bus Monitor");
        Hear(120);
        GoToPage("Group Monitor");
        Assert.Equal(120, Telegrams.Lines.Count);
        Assert.Equal(Rolled().ScrollableHeight, Rolled().VerticalOffset);

        // Who looks at an old one finds it where it was.
        Click(Telegrams.AutoScroll);
        Telegrams.Telegrams.ScrollIntoView(Telegrams.Telegrams.Items[0]);
        Settle();
        GoToPage("Bus Monitor");
        Hear(130);
        GoToPage("Group Monitor");
        Assert.Equal(0, Rolled().VerticalOffset);
    });

    /// <summary>There are three as in ETS: for what the interface passes on, for the frames of the line, and for what the program does itself.</summary>
    [Fact]
    public void Each_monitor_records_for_itself() => WithBus((bus, at) =>
    {
        HearSome(at);
        // What one device says to another is there too, and not only what goes to group addresses.
        at.Tell(new Telegram { Source = 0x1102, Destination = 0x1101, Content = [3, 0] }.ToFrame(Telegram.Indication)).Wait();
        Until(() => Telegrams.Lines.Count == 4);
        Assert.Equal("1.1.1", Telegrams.Lines[3].To);
        Assert.True(Telegrams.One.IsVisible);

        // It was not started yet, and the others do not lend it their telegrams.
        GoToPage("Bus Monitor");
        Assert.Empty(Rows);
        Assert.False(Telegrams.One.IsVisible);
        CaptureDemo(_frame, "monitor-bus");

        GoToPage("Bus Activity");
        Assert.Empty(Telegrams.Lines);
        _window.ShowDiagnostics(DiagnosticsView.GroupMonitor);
        Settle();
        Telegrams.Address.Text = "0/0/1";
        Settle();
        Click("Read");
        Until(() => Text.Contains("0/0/1 Kitchen: On", StringComparison.Ordinal));
        // One of them is stopped, and the others go on.
        Click("Stop");
        GoToPage("Bus Activity");
        Assert.Equal("Read", Assert.Single(Telegrams.Lines).What);
        Assert.Contains("Connected", Text);
        Assert.Equal([1], Task.Run(() => _window.Bus.Link!.ReadGroup(1)).Result!.Value!);
        Until(() => Telegrams.Lines.Count == 2);
        CaptureDemo(_frame, "monitor-activity");
        GoToPage("Group Monitor");
        Assert.Equal(6, Telegrams.Lines.Count);
    });

    [Fact]
    public void The_bus_monitor_takes_the_interface_and_gives_it_back() => WithBus((bus, at) =>
    {
        HearSome(at);
        GoToPage("Bus Monitor");
        Click("Start");
        Until(() => _window.BusQuick.Content is "Bus monitor");
        Assert.Equal((0x80, true), (at.Layer, _window.Bus.Info is { IsOn: true, IsBusMonitor: true }));
        TellFrames(at, OnTheLine(0x1102, 1, 1), Acknowledged);
        Until(() => Telegrams.Lines is [{ Ack: "Ack" }]);
        Assert.Equal("Start Connected to Lab", Rows[0]);
        Assert.Equal(("1.1.2", "0/0/1", "$01 | On"), (Telegrams.Lines[0].From, Telegrams.Lines[0].To, Telegrams.Lines[0].Info));
        CaptureDemo(_frame, "monitor-frames");

        // The interface does nothing else in that time. The other monitor says so, and cannot be started.
        GoToPage("Group Monitor");
        Assert.Equal(3, Telegrams.Lines.Count);
        Assert.Equal("Stop Interface in bus monitor mode", Rows[^1]);
        Assert.Contains("Stop the Bus Monitor first", Answer(true, () => Click("Start")));
        Assert.True(_window.Bus.Info.IsBusMonitor);

        // When it is stopped, everything is as before, and what ran goes on.
        GoToPage("Bus Monitor");
        Click("Stop");
        Until(() => _window.BusQuick.Content is "Bus connected");
        Assert.Equal((0x02, true), (at.Layer, _window.Bus.Info is { IsOn: true, IsBusMonitor: false }));
        Assert.StartsWith("Stop", Rows[^1]);
        GoToPage("Group Monitor");
        Assert.Equal("Start Connected to Lab as 1.1.250", Rows[^1]);
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => Telegrams.Lines.Count == 4);
        GoToPage("Bus Monitor");
        Assert.Single(Telegrams.Lines);
    });

    /// <summary>One row for each telegram, and in it what the devices have answered, as in ETS.</summary>
    [Fact]
    public void An_acknowledgement_stands_beside_its_telegram() => WithBus((bus, at) =>
    {
        _window.ShowDiagnostics(DiagnosticsView.BusMonitor);
        Settle();
        Click("Start");
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: true });
        // The last answer is for a frame that the interface has missed: it has left out a number.
        TellFrames(at, OnTheLine(0x1102, 1, 1), Acknowledged, OnTheLine(0x1102, 1, 0), [.. Acknowledged[..^1], 0x0C], OnTheLine(0x1102, 2, 1), OnTheLine(0x1101, 1, 1));
        at.Tell([.. Acknowledged[..4], 7, .. Acknowledged[5..]]).Wait();
        Until(() => Telegrams.Lines.Count == 5);
        Assert.Contains("Ack", HeadsOf(Telegrams));
        Assert.Equal(["Write Ack ", "Write Nack ", "Write none N", "Write none N", "Ack  "], Telegrams.Lines.Select(l => $"{l.What} {l.Ack} {l.Flags}"));
        Assert.Equal([[], [LineMark.Refused], [LineMark.NotConfirmed], [LineMark.NotConfirmed], []], Telegrams.Lines.Select(l => l.Marks.ToArray()));
        Assert.Matches("^Bus load [0-9]+ %$", Telegrams.Load.Text);
        Assert.Equal(3, new BusStatistics(Telegrams.Lines, Telegrams.Names).Bad);
        Telegrams.Telegrams.SelectedItem = Telegrams.Lines[1];
        Settle();
        var details = _window.Properties.Items.OfType<TextLine>().ToDictionary(l => l.Label, l => l.Value);
        Assert.Equal(("Nack", "2"), (details["Acknowledged"], details["Frame number"]));
        CaptureDemo(_frame, "monitor-frames");

        // A search finds them by it, also when it was typed before they came.
        Telegrams.Filter.Text = "nack";
        TellFrames(at, OnTheLine(0x1102, 1, 0), [.. Acknowledged[..^1], 0x0C]);
        Until(() => Telegrams.Lines.Count == 2);
        Telegrams.Filter.Text = "";

        // A file has the frames one by one as they were on the line, and is shown in the same way.
        var file = Path.Combine(_folder, "frames.xml");
        Portable.Windows.HiddenHost.Picker = _ => [file];
        try { Click("Save…"); } finally { Portable.Windows.HiddenHost.Picker = null; }
        Assert.Equal(["RecordStart", .. Enumerable.Repeat("Telegram", 9)], System.Xml.Linq.XDocument.Load(file).Root!.Elements().Select(e => e.Name.LocalName));
        var record = _window.ShowTelegrams(file);
        Settle();
        var view = (BusView)record.Content;
        Assert.Contains("Ack", HeadsOf(view));
        Assert.Equal(["Connected to Lab", .. Telegrams.Lines.Select(l => $"{l.To} {l.Ack}")], view.Telegrams.Items.Cast<BusLine>().Select(l => l.Cut?.Why ?? $"{l.To} {l.Ack}"));
        record.Close();
        // What is saved needs no question any more.
        Click("Clear");
        Assert.Empty(Rows);
    });

    [Fact]
    public void Only_the_chosen_telegrams_are_saved_when_that_is_wanted() => WithBus((bus, at) =>
    {
        HearSome(at);
        Click("Stop");
        var file = Path.Combine(_folder, "some.xml");
        string[] Saved(int answer)
        {
            File.Delete(file);
            Portable.Windows.HiddenHost.Answer = text => { Assert.Contains("only the 2 selected telegrams", text); return answer; };
            Portable.Windows.HiddenHost.Picker = _ => [file];
            try { Click("Save…"); } finally { (Portable.Windows.HiddenHost.Answer, Portable.Windows.HiddenHost.Picker) = (null, null); }
            return File.Exists(file) ? [.. BusRecord.Read(file).Select(e => e.Cut is { } c ? c.IsStart ? $"Start {c.Connection}" : "Stop" : KnxAddress.Individual(e.Heard!.Telegram.Source))] : [];
        }
        foreach (var l in Telegrams.Lines.Take(2)) Telegrams.Telegrams.SelectedItems.Add(l);
        Assert.Equal(["Start Lab", "1.1.2", "1.1.9", "Stop"], Saved(6));
        Assert.Equal(3, Telegrams.Lines.Count(l => l.Cut == null));
        Assert.Empty(Saved(2));
        Assert.Equal(["Start Lab", "1.1.2", "1.1.9", "1.1.2", "Stop"], Saved(7));
    });

    /// <summary>The recording goes on while the user looks for a place for the file. What is in the file is saved then, and only what has come since is asked about.</summary>
    [Fact]
    public void Telegrams_are_saved_when_more_come_while_the_file_is_chosen() => WithBus((bus, at) =>
    {
        HearSome(at);
        var file = Path.Combine(_folder, "meanwhile.xml");
        void Hear(int all) { at.Tell(Group(0x1102, 1, 0, 0x81)).Wait(); Until(() => Telegrams.Lines.Count == all); }
        void SaveWhile(Action what)
        {
            File.Delete(file);
            Portable.Windows.HiddenHost.Picker = _ => { what(); return [file]; };
            try { Click("Save…"); } finally { Portable.Windows.HiddenHost.Picker = null; }
        }
        SaveWhile(() => Hear(4));
        Assert.Equal(3, BusRecord.Load(file).Count);
        Assert.Contains("1 telegram is not saved", Answer(false, () => Click("Clear")));

        // In another window of the project it can be cleared meanwhile. Then the numbers begin at 1 again, and what has come since is in no file.
        SaveWhile(() => { _window.Monitors[MonitorMode.Groups].Clear(); Hear(1); });
        Assert.Contains("1 telegram is not saved", Answer(false, () => Click("Clear")));
    });

    /// <summary>A full monitor loses its first telegram with each new one. Those that were chosen before the question are in the file all the same.</summary>
    [Fact]
    public void Chosen_telegrams_are_saved_when_a_full_monitor_loses_them_meanwhile() => WithBus((bus, at) =>
    {
        var number = 100_000;
        void Hear(int count) { while (count-- > 0) _window.Monitors[MonitorMode.Groups].Add(new Heard(++number, DateTime.Now, new Telegram { Source = 0x1102, Destination = 1, IsGroup = true, Content = [0, 0x81] })); }
        Hear(BusMemory.Most);
        Watch();
        foreach (var l in Telegrams.Lines.Take(2)) Telegrams.Telegrams.SelectedItems.Add(l);
        var file = Path.Combine(_folder, "first.xml");
        Portable.Windows.HiddenHost.Answer = _ => { Hear(5); return 6; };
        Portable.Windows.HiddenHost.Picker = _ => [file];
        try { Click("Save…"); } finally { (Portable.Windows.HiddenHost.Answer, Portable.Windows.HiddenHost.Picker) = (null, null); }
        Assert.Equal(2, BusRecord.Load(file).Count);
    });

    /// <summary>Whoever has started the Bus Monitor wants to know something, and it is not thrown away without a word.</summary>
    [Fact]
    public void Closing_the_project_asks_about_frames_that_are_in_no_file() => WithBus((bus, at) =>
    {
        // The Group Monitor records all the time. Nobody has to be asked about that.
        HearSome(at);
        GoToPage("Bus Monitor");
        Click("Start");
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: true });
        TellFrames(at, OnTheLine(0x1102, 1, 1), Acknowledged);
        Until(() => Telegrams.Lines is [{ Ack: "Ack" }]);
        var asked = Answer(text => !text.Contains("of the Bus Monitor"), () => Assert.False(_window.CloseProject()));
        Assert.Contains(asked, q => q.StartsWith("1 telegram of the Bus Monitor is not saved", StringComparison.Ordinal));
        Assert.NotNull(_window.Model);
        Click("Clear");
        Assert.DoesNotContain(Answer(_ => true, () => Assert.True(_window.CloseProject())), q => q.Contains("of the Bus Monitor"));
    });

    /// <summary>What was recorded goes with the project, as the question says, also when the window goes on with its connection. The next project begins with empty monitors that record.</summary>
    [Fact]
    public void The_recordings_go_with_the_project() => WithBus((bus, at) =>
    {
        HearSome(at);
        Click("Stop");
        GoToPage("Bus Monitor");
        Click("Start");
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: true });
        TellFrames(at, OnTheLine(0x1102, 1, 1), Acknowledged);
        Until(() => Telegrams.Lines.Count == 1);
        Click("Stop");
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: false });
        // One more telegram has come, and the window has not looked at it yet.
        using var hasCome = new ManualResetEventSlim();
        _window.Bus.Heard += _ => hasCome.Set();
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Assert.True(hasCome.Wait(TimeSpan.FromSeconds(10)));
        Assert.Contains(Answer(_ => true, () => Assert.True(_window.CloseProject())), q => q.Contains("of the Bus Monitor is not saved and will be deleted", StringComparison.Ordinal));
        Settle();
        Assert.All(new[] { MonitorMode.Bus, MonitorMode.Groups, MonitorMode.Own }, m => Assert.Empty(_window.Monitors[m].Lines));
        // The Group Monitor was stopped for the project that is closed now.
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => Telegrams.Lines.Count == 1);
    });

    /// <summary>The page that the window has without a project shows that its monitor records again.</summary>
    [Fact]
    public void A_monitor_that_was_stopped_records_again_after_the_project() => WithBus((bus, at) =>
    {
        _window.Diagnosis.Show(DiagnosticsView.GroupMonitor);
        HearSome(at);
        Click("Stop");
        Settle();
        var page = _window.Diagnosis.Monitor;
        Assert.Equal((true, false), (page.StartButton.IsEnabled, page.StopButton.IsEnabled));
        Assert.True(_window.CloseProject());
        Settle();
        Assert.Equal((false, true, "0 telegrams"), (page.StartButton.IsEnabled, page.StopButton.IsEnabled, page.Count.Text));
    });

    /// <summary>A line can carry about 50 of the shortest telegrams in a second, and then it is full.</summary>
    [Fact]
    public void The_load_of_the_line_is_that_of_the_last_seconds()
    {
        static BusmonFrame Of(byte[] cemi) => BusmonFrame.TryRead(cemi, out var f) ? f : throw new InvalidOperationException();
        var (load, time) = (new BusLoad(), new DateTime(2026, 1, 2, 3, 4, 5));
        load.Begin(time);
        Assert.Equal(0, load.At(time));
        for (var i = 0; i < 20; i++) { load.Add(time.AddMilliseconds(100 * i), Of(OnTheLine(0x1102, 1, 1))); load.Add(time.AddMilliseconds(100 * i + 20), Of(Acknowledged)); }
        // 20 telegrams of 20 ms each.
        Assert.Equal(20, Math.Round(100 * load.At(time.AddSeconds(2))));
        Assert.Equal(4, Math.Round(100 * load.At(time.AddSeconds(10))));
        Assert.Equal(0, load.At(time.AddSeconds(20)));
    }

    [Fact]
    public void The_bus_monitor_does_not_cut_off_who_needs_the_interface() => WithBus((bus, at) =>
    {
        _window.ShowDiagnostics(DiagnosticsView.BusMonitor);
        Settle();
        using (_window.Bus.Begin(BusDeed.Load, "Download 1.1.5").Result)
        {
            Assert.Contains("Download 1.1.5", Answer(true, () => Click("Start")));
            Assert.Equal((true, false), (_window.Bus.Info.IsOn, _window.Bus.Info.IsBusMonitor));
        }
        // A page that goes on until it is stopped needs it too.
        _window.ShowDiagnostics(DiagnosticsView.Programming);
        Settle();
        var page = Diagnosis.Answers!;
        Click(ButtonOf(page, "Start"));
        Until(() => page.IsBusy);
        GoToPage("Bus Monitor");
        Assert.Contains("Programming Mode", Answer(true, () => Click("Start")));
        Assert.True(page.IsBusy);
        Assert.False(_window.Bus.Info.IsBusMonitor);
        page.Cancel();
        Until(() => !page.IsBusy);
        // And so does a window that waits for answers.
        Select("0/0 ");
        _window.FocusPanel(null);
        Chord('R', ControlKey, ShiftKey);
        var values = Application.Current.Windows.OfType<BusWindow>().Single();
        Assert.Contains("Group values", Answer(true, () => Click(Telegrams.StartButton)));
        Assert.False(_window.Bus.Info.IsBusMonitor);
        values.Close();
        Settle();
        Click("Start");
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: true });

        // And while it runs, whoever wants to ask something is told what to do first.
        Select("1.1.1");
        Asked(DiagnosticsView.Check, "Check");
        Assert.Contains("Not possible in bus monitor mode", Diagnosis.Answers!.State);
    });

    [Fact]
    public void An_interface_without_a_bus_monitor_goes_on_as_before() => WithBus((bus, at) =>
    {
        at.HasBusMonitor = false;
        HearSome(at);
        GoToPage("Bus Monitor");
        var told = Answer(true, () =>
        {
            Click("Start");
            for (var i = 0; i < 300 && at.Layer != 0x80; i++) Settle(10);
            Settle(100);
        });
        Assert.Contains("The interface does not support bus monitor mode", told);
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: false });
        GoToPage("Group Monitor");
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => Telegrams.Lines.Count == 4);
    });

    /// <summary>On another page nobody sees what is chosen in the monitor. So the menu saves all of it, and does not ask.</summary>
    [Fact]
    public void The_menu_saves_all_of_a_monitor_that_is_not_seen() => WithBus((bus, at) =>
    {
        Connect();
        HearSome(at);
        foreach (var l in Telegrams.Lines.Take(2)) Telegrams.Telegrams.SelectedItems.Add(l);
        GoToPage("Device Info");
        Assert.Equal(["1.1.2", "1.1.9", "1.1.2"], SavedByMenu());
        // Nor does anybody see there what it searches for.
        GoToPage("Group Monitor");
        Telegrams.Filter.Text = "1.1.9";
        Settle();
        Assert.Equal(["1.1.9"], SavedByMenu());
        GoToPage("Device Info");
        Assert.Equal(["1.1.2", "1.1.9", "1.1.2"], SavedByMenu());
    }, isOpen: false);

    /// <summary>Nobody has to connect first: whoever starts a monitor wants to see the bus.</summary>
    [Fact]
    public void A_monitor_connects_by_itself() => WithBus((bus, at) =>
    {
        // It does not know yet which interface is meant.
        _window.ShowDiagnostics(DiagnosticsView.GroupMonitor);
        Settle();
        InWindow<ConnectWindow>(() => Click("Start"), w =>
        {
            for (var i = 0; i < 100 && w.Found.Items.Count == 0; i++) { Thread.Sleep(5); Settle(); }
            Press(Enter);
        });
        Until(() => _window.Bus.Info.IsOn);
        HearSome(at);
        _window.Bus.Close();
        Until(() => Rows[^1] == "Stop Disconnected");
        // From then on it takes the last one.
        Click("Start");
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: false });
        Until(() => Rows[^1] == "Start Connected to Lab as 1.1.250");
        _window.Bus.Close();
        Until(() => _window.Bus.Info.State == BusState.Off);

        // The Bus Monitor leaves no connection behind when there was none.
        GoToPage("Bus Monitor");
        Click("Start");
        // The page hears of it a little later than the station knows it. Until then it has no row for it, and nothing to stop.
        Until(() => Rows is [.., "Start Connected to Lab"]);
        Click("Stop");
        Until(() => Rows is [.., "Stop Disconnected"]);
        Assert.Equal(BusState.Off, _window.Bus.Info.State);
    }, isOpen: false);

    /// <summary>What "Save telegrams…" in the menu writes into a file: the senders of all telegrams in it.</summary>
    private string[] SavedByMenu()
    {
        var file = Path.Combine(_folder, "menu.xml");
        File.Delete(file);
        Portable.Windows.HiddenHost.Picker = _ => [file];
        try { Menu("Bus", "_Save telegrams…"); } finally { Portable.Windows.HiddenHost.Picker = null; }
        return [.. BusRecord.Load(file).Select(h => KnxAddress.Individual(h.Telegram.Source))];
    }

    /// <summary>The menu saves the monitor that the user sees, and of that only what its search lets through. The page that the window has without a project is not meant.</summary>
    [Fact]
    public void The_menu_saves_the_monitor_that_is_seen() => WithBus((bus, at) =>
    {
        HearSome(at);
        Telegrams.Filter.Text = "1.1.9";
        Settle();
        Assert.Equal(["1.1.9"], SavedByMenu());
        // It is still the one that is seen when the user works in the project beside it.
        _window.FocusPanel(null);
        Settle();
        Assert.True(Telegrams.IsVisible);
        Assert.Equal(["1.1.9"], SavedByMenu());
        GoToPage("Bus Monitor");
        Click(Telegrams.StartButton);
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: true });
        TellFrames(at, OnTheLine(0x1101, 1, 1));
        Until(() => Telegrams.Lines.Count == 1);
        Assert.Equal(["1.1.1"], SavedByMenu());
        // When no monitor is open it is the one that was seen last, or else the first that has telegrams.
        _window.RemovePanel(_window.WorkPanels.Single(p => p.Diagnostics != null));
        Settle();
        Assert.Equal(["1.1.1"], SavedByMenu());
        _window.Monitors[MonitorMode.Bus].Clear();
        Assert.Equal(["1.1.2", "1.1.9", "1.1.2"], SavedByMenu());
    });

    /// <summary>A panel only shows what is recorded. Whoever closes it has not stopped anything.</summary>
    [Fact]
    public void A_recording_outlives_the_panel_that_shows_it() => WithBus((bus, at) =>
    {
        HearSome(at);
        Click("Stop");
        _window.RemovePanel(_window.WorkPanels.Single(p => p.Diagnostics != null));
        Settle();
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => _window.Bus.Last.Count == 4);
        Watch();
        Assert.Equal((3, "Stop By user"), (Telegrams.Lines.Count, Rows[^1]));

        // It is one recording, however many panels there are.
        var first = Telegrams;
        _window.OpenPanel("Diagnostics", Dock.Bottom);
        Settle();
        Assert.NotSame(first, Telegrams);
        Assert.Equal(3, Telegrams.Lines.Count);
        Click(Telegrams.StartButton);
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => Telegrams.Lines.Count == 4 && first.Lines.Count == 4);
        // Each panel has its own filter.
        Telegrams.Filter.Text = "1.1.9";
        Settle();
        Assert.Equal((1, 4), (Telegrams.Lines.Count, first.Lines.Count));
    });

    /// <summary>A table has in the column Ack what the monitor shows there. It is not worked out anew from the few frames that are in the file.</summary>
    [Fact]
    public void A_table_has_the_acknowledgements_that_the_monitor_shows() => WithBus((bus, at) =>
    {
        _window.ShowDiagnostics(DiagnosticsView.BusMonitor);
        Settle();
        Click("Start");
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: true });
        var file = Path.Combine(_folder, "frames.csv");
        string[] Saved()
        {
            File.Delete(file);
            Portable.Windows.HiddenHost.Answer = _ => 6;
            Portable.Windows.HiddenHost.Picker = _ => [file];
            try { Click("Save…"); } finally { (Portable.Windows.HiddenHost.Answer, Portable.Windows.HiddenHost.Picker) = (null, null); }
            return [.. File.ReadAllLines(file).Skip(1).Select(l => l.Split(';')[^1])];
        }
        // Nobody has acknowledged the second frame. What has followed it on the line is not in the file.
        TellFrames(at, OnTheLine(0x1102, 1, 1), Acknowledged, OnTheLine(0x1102, 1, 0), OnTheLine(0x1102, 1, 1));
        Until(() => Telegrams.Lines.Count == 3);
        foreach (var l in Telegrams.Lines.Take(2)) Telegrams.Telegrams.SelectedItems.Add(l);
        Assert.Equal(["Ack", "none"], Saved());

        // The recording was cut off after the third one, so nobody knows what was answered to it.
        var frames = _window.Monitors[MonitorMode.Bus];
        frames.End(DateTime.Now, "Connection lost");
        frames.Begin(DateTime.Now, "Lab", "Connected to Lab");
        TellFrames(at, OnTheLine(0x1102, 1, 0));
        Until(() => Telegrams.Lines.Count == 4);
        Telegrams.Telegrams.UnselectAll();
        Assert.Equal(["Ack", "none", "", ""], Saved());
    });

    /// <summary>Everyone in a session has the same interface. When one of them starts the Bus Monitor, the others see why nothing else works.</summary>
    [Fact]
    public void All_in_a_session_see_the_bus_monitor() => WithBus((bus, at) =>
    {
        HearSome(at);
        SessionServer? server = null;
        _window.StartSession = (store, name) => server ??= new(store, name);
        _window.Person = "Anna";
        _window.BeginSession("sample");
        using (server)
        using (var other = Join("sample"))
        {
            Until(() => other.Bus.Info.IsOn && _window.Bus == _window.Session!.Bus && _window.Bus.Info.IsOn);
            other.Bus.Open(other.Bus.Info.Way! with { IsBusMonitor = true });
            Until(() => _window.BusQuick.Content is "Bus monitor");
            Assert.Equal("Stop Interface in bus monitor mode", Rows[^1]);
            GoToPage("Bus Monitor");
            at.Tell(OnTheLine(0x1102, 1, 1)).Wait();
            Until(() => Telegrams.Lines.Count == 1);
            // Whoever may connect can end it for all.
            Click("Stop");
            Until(() => other.Bus.Info is { IsOn: true, IsBusMonitor: false } && _window.Bus.Info is { IsOn: true, IsBusMonitor: false });
            Assert.Equal([1], Task.Run(() => other.Bus.Link!.ReadGroup(1)).Result!.Value!);
            Assert.True(_window.CloseProject());
            Settle();
        }
    });

    [Fact]
    public void A_value_can_be_given_in_bytes_and_sent_again_and_again() => WithBus((bus, at) =>
    {
        HearSome(at);
        var m = Telegrams;
        m.Address.Text = "0/0/1";
        Settle();
        Assert.Equal("1.001 switch", ((Choice)m.Type.SelectedItem).Text);
        Assert.StartsWith("Last received: Off (", m.LastValue.Text);
        m.Value.Text = "On";
        Click("Hexadecimal");
        Settle();
        Assert.Equal("01", m.Value.Text);
        Assert.StartsWith("Last received: $00 (", m.LastValue.Text);

        // Another type is only for looking at the value, and the project keeps its own.
        m.Type.SelectedItem = m.Type.Items.Cast<Choice>().First(c => c.Text.StartsWith("1.008", StringComparison.Ordinal));
        Click("Hexadecimal");
        Settle();
        Assert.StartsWith("Last received: 0 (", m.LastValue.Text);
        Assert.Equal("1", m.Value.Text);
        m.Address.Text = "";
        m.Address.Text = "0/0/1";
        Settle();
        Assert.Equal("1.001 switch", ((Choice)m.Type.SelectedItem).Text);

        m.Value.Text = "On";
        Click("Send cyclically");
        // Once a second at most: a mistake must not fill the bus.
        Assert.Contains("at least 1 second", Answer(true, () => Click("Write")));
        Assert.DoesNotContain(bus.All, t => t.Service == Service.GroupValueWrite && t.Source == 0x11FA);
        m.Delay.Text = "1";
        Click("Write");
        Until(() => bus.All.Count(t => t.Service == Service.GroupValueWrite && t.Source == 0x11FA) >= 2);
        Assert.Contains("0/0/1 Kitchen: On (every 1 s", Text);
        // It ends with the connection.
        _window.Bus.Close();
        Until(() => m.About.Text.Contains("(stopped)", StringComparison.Ordinal));
        Assert.Equal("_Write", m.WriteButton.Content);
    });

    /// <summary>The error says already that the connection was lost. When it cannot be made again, the error says why.</summary>
    [Fact]
    public void A_lost_connection_is_told_once()
    {
        static string Told(string? error) => BusView.TextOf(new(BusState.Lost, new(BusKind.Tunnel, "Office"), Error: error));
        Assert.Equal("Connection to Office lost: no response. Reconnecting…", Told("Connection to Office lost: no response."));
        Assert.Equal("The interface has no free connection. Reconnecting…", Told("The interface has no free connection."));
        Assert.Equal("Connection to Office lost. Reconnecting…", Told(null));
    }

    [Fact]
    public void Telegrams_are_counted_replayed_and_recorded() => WithBus((bus, at) =>
    {
        var folder = Path.Combine(_folder, "records");
        var form = BusView.OptionsForm();
        ((TextLine)form.Lines.Single(l => l.Label == "Recording folder")).Value = folder;
        ((ChoiceLine)form.Lines.Single(l => l.Label == "Repeated")).Value = "#CFE4FA";
        form.Do();
        Assert.Equal("#CFE4FA", BusLine.ColourOf(LineMark.Repeated));
        try
        {
            HearSome(at);
            // The file is whole after each telegram, and tells what the connection was.
            var file = Assert.Single(Directory.GetFiles(folder));
            string[] Written() => [.. BusRecord.Read(file).Select(e => e.Cut is { } c ? c.IsStart ? $"Start {c.Connection}" : "Stop" : "Telegram")];
            Assert.Equal(["Start Lab", "Telegram", "Telegram", "Telegram"], Written());
            Preferences.Current.RecordFolder = "";
            _window.Monitors.CheckFile();
            Assert.Equal(["Start Lab", "Telegram", "Telegram", "Telegram", "Stop"], Written());
        }
        finally { (Preferences.Current.RecordFolder, Preferences.Current.MonitorColours) = ("", []); Preferences.Current.Save(); }

        var s = new BusStatistics(Telegrams.Lines, Telegrams.Names);
        Assert.Equal((3, 0), (s.Total, s.Bad));
        Assert.Equal(new("1.1.2", "Two channels", 2), s.Senders[0]);
        Assert.Equal(("0/0/1", 0, 2, 0), (s.Talks[0].Address, s.Talks[0].Reads, s.Talks[0].Writes, s.Talks[0].Responses));
        Assert.NotNull(s.Talks[0].Mean);
        Assert.Contains(s.Silent, a => a.Address == "2/1/1");
        Assert.Equal(["1.1.1"], s.SilentDevices.Select(d => d.Address));
        InWindow<SheetsWindow>(() => Click("Statistics…"), w =>
        {
            CaptureDemo(w, "monitor-statistics");
            var all = ((System.Windows.Documents.FlowDocument)w.View.Document!) is var d ? new System.Windows.Documents.TextRange(d.ContentStart, d.ContentEnd).Text : "";
            Assert.Contains("Devices without telegrams (1)", all);
            w.Close();
        });

        // There is a question first.
        Answer(false, () => Click("Replay…"));
        Assert.DoesNotContain(bus.All, t => t.Source == 0x11FA);
        Assert.Contains("3 telegrams will be sent to the bus", Answer(true, () => Click("Replay…")));
        Until(() => bus.All.Count(t => t.Source == 0x11FA) == 3 && Telegrams.ReplayButton.IsEnabled);
        Assert.Equal([0], bus.Devices[0].Groups[1]);
    });

    /// <summary>Somebody closes the last window while a value is on its way. Then there is nobody left who could be told what has become of it.</summary>
    [Fact]
    public void The_window_is_closed_while_a_value_is_sent() => WithBus((bus, at) =>
    {
        // The interface sends it, and does not confirm it.
        at.Confirming = f => [0x29, .. f[1..]];
        _window.ShowDiagnostics("Group Monitor");
        Settle();
        (Telegrams.Address.Text, Telegrams.Value.Text) = ("0/0/1", "On");
        Click(Telegrams.WriteButton);
        Until(() => bus.All.Any(t => t is { Source: 0x11FA, Destination: 1 }));
        Leave(_frame);
        Assert.Empty(_frame.Desk.Windows);
        // Longer than a confirmation is waited for.
        Settle(3500);
    });

    private static Button ButtonOf(DiagnosticPage p, string text) => Below(p).OfType<Button>().Single(b => Equals(b.Content, text));

    /// <summary>Presses a button of a page, and waits until the answer is there.</summary>
    private DiagnosticPage Asked(string page, string button)
    {
        _window.ShowDiagnostics(page);
        Settle();
        var p = Diagnosis.Answers!;
        Click(ButtonOf(p, button));
        Until(() => !p.IsBusy);
        Settle();
        return p;
    }

    /// <summary>The project has a key for it that was not loaded yet, and it answers only without one.</summary>
    [Fact]
    public void The_lamp_of_a_device_that_has_not_got_its_key_yet_is_reached_without_it() => WithBus((bus, at) =>
    {
        _window.Bus.Security.SetToolKey(0x1101, new byte[16]);
        Select("1.1.1");
        // The project of the tests does not tell where such a device has its lamp. That is said only of one that has told what it is.
        Assert.Equal("The programming mode of this device cannot be switched over the bus.", Asked("Address Check", "On").State);
    });

    [Fact]
    public void Devices_are_asked_on_a_page_of_the_diagnostics() => WithBus((bus, at) =>
    {
        Select("1.1.1");
        var info = Asked("Device Info", "Read");
        // What it has told has a page of its own, below that where it was asked.
        string[] Entries() => [.. Below(Diagnosis).OfType<ToolButton>().Where(b => b.IsVisible && b.Style == b.TryFindResource(Looks.Key("ListButton"))).Select(b => b.Content is TextBlock t ? t.Text : (string)b.Content).SkipWhile(e => e != "Device Info").TakeWhile(e => e != "Programming Mode")];
        Assert.Equal(["Device Info", "1.1.1 Switch 2-fold"], Entries());
        var told = Diagnosis.Told!;
        Assert.Equal(["Device info of 1.1.1 Switch 2-fold", "General", "Individual address\t1.1.1", "Mask version\t07B0 (7.B0)"], told.AsText.Split(Environment.NewLine)[..4]);
        Assert.Contains("Object 9\t0/0/2  (in the project: none)", told.AsText);
        Assert.EndsWith("2 group objects differ from the project", told.AsText.TrimEnd());
        // A layout still remembers the page, for the answer is gone with the project.
        Assert.Equal("Device Info", Diagnosis.Page);
        CaptureDemo(_frame, "diagnostics-device");

        // Another device gets another entry. A second answer of the same one takes the place of the first.
        ((TextBox)info.Tag).Text = "1.1.7";
        Asked("Device Info", "Read");
        ((CheckBox)Below(info).OfType<CheckBox>().Single()).IsChecked = false;
        ((TextBox)info.Tag).Text = "1.1.1";
        Asked("Device Info", "Read");
        Assert.Equal(["Device Info", "1.1.1 Switch 2-fold", "1.1.7"], Entries());
        Assert.DoesNotContain("Object 9", Diagnosis.Told!.AsText);
        // One can go back to the others, and take them away.
        Click(Below(Diagnosis).OfType<ToolButton>().Single(b => b.Content is TextBlock { Text: "1.1.7" }));
        Settle();
        Assert.StartsWith("Device info of 1.1.7", Diagnosis.Told!.AsText);
        Click(Below(Diagnosis).OfType<ToolButton>().Single(b => Equals(b.Content, "_Close")));
        Settle();
        Assert.Equal(["Device Info", "1.1.1 Switch 2-fold"], Entries());
        Assert.Same(info, Diagnosis.Answers);

        // Why there is no answer is said where it was asked.
        ((TextBox)info.Tag).Text = "1.1.2";
        Asked("Device Info", "Read");
        Assert.Equal("1.1.2 does not respond. The device is not connected, has no power or has another individual address.", info.State);
        Assert.Equal(["Device Info", "1.1.1 Switch 2-fold"], Entries());
        CaptureDemo(_frame, "diagnostics-device-silent");

        var check = Asked("Address Check", "Check");
        Assert.Equal("Device found: 07B0 (7.B0)", check.State);
        Assert.Empty(bus.Changes);
        // The project of the tests does not tell where such a device has its lamp.
        Asked("Address Check", "On");
        Assert.Equal("The programming mode of this device cannot be switched over the bus.", check.State);
        ((TextBox)check.Tag).Text = "1.1.99";
        Asked("Address Check", "Check");
        Assert.Equal("No response", check.State);
        Assert.Equal(2, check.Lines.Count);
        ((TextBox)check.Tag).Text = "kitchen";
        Asked("Address Check", "Check");
        Assert.Equal("kitchen is not a valid individual address.", check.State);

        // The list of devices in programming mode goes on until it is stopped.
        _window.ShowDiagnostics("Programming Mode");
        Settle();
        var programming = Diagnosis.Answers!;
        Click(ButtonOf(programming, "Start"));
        // The program listens for three seconds before it tells what it has heard. So this waits by the clock: how long a
        // number of rounds takes depends on the machine.
        for (var waited = System.Diagnostics.Stopwatch.StartNew(); waited.Elapsed < TimeSpan.FromSeconds(10) && !programming.State.StartsWith("1 device", StringComparison.Ordinal);) { Thread.Sleep(5); Settle(); }
        Assert.StartsWith("1 device", programming.State);
        Assert.Single(programming.Lines);
        Assert.Equal(("1.1.1", "Switch 2-fold", "6"), (programming.Lines[0][0], programming.Lines[0][1], programming.Lines[0][2]));
        CaptureDemo(_frame, "diagnostics-programming");
        Click(ButtonOf(programming, "Stop"));
        Until(() => !programming.IsBusy);
        Assert.Equal("Stopped", programming.State);

        // The scan of a line is the tool that is there already.
        _window.ShowDiagnostics("Line Scan");
        Settle();
        Assert.True(Diagnosis.Scanner!.IsVisible);
        var pages = Diagnosis;
        var seen = pages.Monitor.Lines.Count;
        Assert.True(_window.CloseProject());
        Settle();
        Assert.Null(pages.Scanner);
        Assert.Empty(pages.AllTold);
        // What comes now is shown in the window, and the panel that is gone does not hear of it.
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => Telegrams.Lines.Count == 1);
        Assert.NotSame(pages, Diagnosis);
        Assert.Equal(seen, pages.Monitor.Lines.Count);
    });

    /// <summary>Whoever goes to another page still sees that this one works.</summary>
    [Fact]
    public void Devices_in_programming_mode_are_watched_from_the_menu() => WithBus((bus, at) =>
    {
        string Marked() => string.Join(", ", Below(Diagnosis).OfType<ToolButton>().Where(b => b.Sign == Icons.Refresh).Select(b => b.Content));
        byte Hops() { byte Last() => bus.Said.LastOrDefault(t => t.Service == Service.IndividualAddressRead)?.Hops ?? 99; Until(() => Last() != 99); return Last(); }
        _window.Model!.Project.DefaultInstallation.Areas.Of<Area>().Single().Lines.Add("Garden", 1);
        Settle();
        Menu("Bus", "Devices in _programming mode…");
        Settle();
        var page = Diagnosis.Answers!;
        // It has begun already, and looks everywhere.
        Assert.Equal((DiagnosticsView.Programming, true, "Programming Mode"), (Diagnosis.Page, page.IsBusy, Marked()));
        Assert.Equal(6, Hops());
        CaptureDemo(_frame, "programming-mode");
        GoToPage("Group Monitor");
        Assert.Equal("Programming Mode", Marked());
        // Whoever asks for it again gets the same page, which goes on.
        Menu("Bus", "Devices in _programming mode…");
        Settle();
        Assert.Same(page, Diagnosis.Answers);
        Click(ButtonOf(page, "Stop"));
        Until(() => !page.IsBusy);
        Assert.Equal("", Marked());

        // A question need not go through the whole house.
        var where = (ComboBox)page.Tag;
        where.IsDropDownOpen = true;
        Settle();
        Assert.Equal(["Entire installation", "Line of the interface", "Up to line 1.1 Living", "Up to line 1.2 Garden"], where.Items.Cast<string>());
        where.IsDropDownOpen = false;
        foreach (var (at2, hops) in new[] { (1, 0), (3, 2) })
        {
            lock (bus.All) bus.All.Clear();
            where.SelectedIndex = at2;
            Click(ButtonOf(page, "Start"));
            Assert.Equal(hops, Hops());
            Click(ButtonOf(page, "Stop"));
            Until(() => !page.IsBusy);
        }
        // The lines are those of the project, and go with it.
        Portable.Windows.HiddenHost.Answer = _ => 7;
        try { Assert.True(_window.CloseProject()); Settle(); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        _window.ShowDiagnostics(DiagnosticsView.Programming);
        Settle();
        Assert.Equal(["Entire installation", "Line of the interface"], ((ComboBox)Diagnosis.Answers!.Tag).Items.Cast<string>());
    });

    /// <summary>They look at the bus, and not at what is selected: so they are no page beside the parameters.</summary>
    [Fact]
    public void Diagnostics_have_a_panel_of_their_own() => WithBus((bus, at) =>
    {
        // To connect does not take anyone away from their work.
        Select("1.1.2");
        Tool(_window.ParametersPage);
        TabItem[] Tabs() => [.. _window.Pages.Items.OfType<TabItem>().Where(t => t.IsVisible)];
        var tabs = Tabs();
        Assert.Empty(_window.WorkPanels);

        // Whatever is chosen, it is one panel that shows it. The device keeps its pages, and the one that was open.
        (Action Open, string Page)[] ways =
        [
            (() => Menu("View", "Line Scan"), DiagnosticsView.Scan), (() => Menu("View", "Group Values"), DiagnosticsView.Values),
            (() => _window.ShowDiagnostics(DiagnosticsView.Check), DiagnosticsView.Check), (() => Chord('M', ControlKey, ShiftKey), DiagnosticsView.GroupMonitor),
            (() => Press('M', true), DiagnosticsView.BusMonitor), (() => Press('B', true), DiagnosticsView.BusMonitor),
        ];
        foreach (var (open, page) in ways)
        {
            _window.FocusPanel(null);
            open();
            Settle();
            var one = Assert.Single(_window.WorkPanels);
            Assert.Equal(("Diagnostics", page), (one.Kind, one.Diagnostics!.Page));
            Assert.True(one.Body.IsKeyboardFocusWithin, page);
            Assert.True(_window.ParametersPage.IsSelected && _window.Explorer.IsVisible);
            Assert.Equal(tabs, Tabs());
            if (page == DiagnosticsView.Scan) CaptureDemo(_frame, "diagnostics-scan");
        }

        // The group editor has one too, and it is not opened twice.
        Menu("View", "Group Editor");
        _window.FocusPanel(null);
        Menu("View", "Group Editor");
        Assert.Equal(["Diagnostics", "Group Editor"], _window.WorkPanels.Select(p => p.Kind));
        Assert.Equal(tabs, Tabs());

        // Someone who has opened a panel with just one of the tools goes to that.
        _window.ResetPanels();
        var scan = _window.OpenPanel("Line Scan", Dock.Bottom);
        _window.FocusPanel(null);
        Assert.Same(scan, _window.ShowDiagnostics(DiagnosticsView.Scan));
        Assert.Same(scan, Assert.Single(_window.WorkPanels));
    });

    [Fact]
    public void Diagnostics_come_back_with_the_page_that_was_open() => With(() =>
    {
        var path = ExampleFile("Garage");
        Assert.True(_window.Open(path));
        Settle();
        _window.ShowDiagnostics(DiagnosticsView.Scan);
        Settle();
        Assert.True(_window.CloseProject());
        Assert.True(_window.Open(path));
        Settle();
        var panel = Assert.Single(_window.WorkPanels);
        Assert.Equal(("Diagnostics", DiagnosticsView.Scan), (panel.Kind, panel.Diagnostics!.Page));
        Assert.True(panel.Diagnostics.Scanner!.IsVisible);
    });

    /// <summary>Who has no project open can watch the bus all the same.</summary>
    [Fact]
    public void Without_a_project_the_diagnostics_have_the_window() => WithBus((bus, at) =>
    {
        Connect();
        Settle();
        Assert.True(_window.BusPage.IsSelected);
        HearSome(at);
        Open();
        // The project has its own table to begin with, and what was heard is still there.
        Assert.True(_window.TablePage.IsSelected);
        Assert.False(_window.BusPage.IsVisible);
        Press('B', true);
        Settle();
        Assert.Single(_window.WorkPanels);
        Until(() => Telegrams.Lines.Count == 3);
    }, isOpen: false);

    [Fact]
    public void Group_values_know_what_came_before_and_what_is_watched() => WithBus((bus, at) =>
    {
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => _window.LiveTool.Latest(1) == "On");
        var values = _window.ShowDiagnostics(DiagnosticsView.Values)!;
        Settle();
        var live = values.Diagnostics!.Live!;
        Assert.Equal("On", live.Latest(1));
        live.Watch(_window.Model!.Project.DefaultInstallation.GroupAddressesByNumber()[1]);
        _window.RemovePanel(values);
        live = _window.ShowDiagnostics(DiagnosticsView.Values)!.Diagnostics!.Live!;
        Settle();
        Assert.Equal(3, live.Groups.Items.Count);
        live.Watched.IsChecked = true;
        Settle();
        Assert.Equal(1, Assert.IsType<LiveRow>(Assert.Single(live.Groups.Items)).Number);
    });

    [Fact]
    public void Diagnostics_open_in_their_panel_when_there_is_one() => WithBus((bus, at) =>
    {
        Tool(_window.TablePage);
        var panel = _window.OpenPanel("Diagnostics", Dock.Bottom);
        Settle();
        _window.ShowDiagnostics(DiagnosticsView.BusMonitor);
        Settle();
        Assert.True(_window.TablePage.IsSelected);
        Assert.Equal(DiagnosticsView.BusMonitor, panel.Diagnostics!.Page);
        _window.ShowDiagnostics(DiagnosticsView.GroupMonitor);
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => panel.Monitor!.Lines.Count == 1);
        panel.Monitor!.Telegrams.SelectedIndex = 1;
        Settle();
        Assert.Equal("Telegram 2", _window.PropertiesTitle.Text);
        panel.Diagnostics.Show(DiagnosticsView.Values);
        Settle();
        Assert.True(panel.Diagnostics.Live!.IsVisible);
        CaptureDemo(_frame, "diagnostics-panel");
        _window.RemovePanel(panel);
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => _window.Diagnosis.Monitor.Lines.Count == 2);
        Assert.Single(panel.Monitor.Lines);
    });
}
