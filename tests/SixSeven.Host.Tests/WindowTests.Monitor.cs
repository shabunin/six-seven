using System.Windows;
using System.Windows.Controls;
using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core;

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
            Telegrams.Telegrams.Columns.Select(c => c.Header is TextBlock t ? t.Text : $"{c.Header}"));
        Assert.Equal(("from bus", "1.1.2", "0/0/1", "$01 | On"), (lines[0].Direction, lines[0].From, lines[0].To, lines[0].Info));
        Assert.StartsWith("1.001", lines[0].DataType);
        Assert.Empty(lines[0].Marks);
        Assert.Equal([LineMark.UnknownSource, LineMark.UnknownDestination], lines[1].Marks);
        Assert.NotNull(lines[1].Colour);
        CaptureDemo(_frame, "monitor-groups");

        // The chosen telegram stands in the properties, and goes from there with the page.
        Telegrams.Telegrams.SelectedIndex = 0;
        Settle();
        Assert.Equal("Telegram 1", _window.PropertiesTitle.Text);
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

    [Fact]
    public void The_monitor_can_be_stopped_and_loses_nothing() => WithBus((bus, at) =>
    {
        HearSome(at);
        Click("Stop");
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => Text.Contains("3 of 4 telegrams", StringComparison.Ordinal));
        Assert.Equal(3, Telegrams.Lines.Count);
        Click("Start");
        Settle();
        Assert.Equal(4, Telegrams.Lines.Count);

        // What is in no file is not thrown away without a question.
        Assert.Contains("4 telegrams are in no file yet", Answer(false, () => Click("Clear")));
        Assert.Equal(4, Telegrams.Lines.Count);
        Answer(true, () => Click("Clear"));
        Assert.Empty(Telegrams.Lines);
    });

    [Fact]
    public void The_other_monitors_show_all_or_only_what_the_program_does() => WithBus((bus, at) =>
    {
        HearSome(at);
        at.Tell(new Telegram { Source = 0x1102, Destination = 0x1101, Content = [3, 0] }.ToFrame(Telegram.Indication)).Wait();
        Until(() => Text.Contains("3 of 4 telegrams", StringComparison.Ordinal));
        Assert.True(Telegrams.One.IsVisible);
        Click("Bus Monitor");
        Settle();
        Assert.Equal(4, Telegrams.Lines.Count);
        Assert.False(Telegrams.One.IsVisible);
        Assert.Contains("choose the bus monitor mode", Text);
        CaptureDemo(_frame, "monitor-bus");

        Click("Bus Activity");
        Settle();
        Assert.Empty(Telegrams.Lines);
        _window.ShowDiagnostics(DiagnosticsView.GroupMonitor);
        Settle();
        Telegrams.Address.Text = "0/0/1";
        Settle();
        Click("Read");
        Until(() => Text.Contains("0/0/1 Kitchen: On", StringComparison.Ordinal));
        Click("Bus Activity");
        Settle();
        Assert.Equal("Read", Assert.Single(Telegrams.Lines).What);
        Assert.Contains("Connected", Text);
        CaptureDemo(_frame, "monitor-activity");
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
        Assert.Contains("1 second or more", Answer(true, () => Click("Write")));
        Assert.DoesNotContain(bus.All, t => t.Service == Service.GroupValueWrite && t.Source == 0x11FA);
        m.Delay.Text = "1";
        Click("Write");
        Until(() => bus.All.Count(t => t.Service == Service.GroupValueWrite && t.Source == 0x11FA) >= 2);
        Assert.Contains("0/0/1 Kitchen: On is sent every 1 s", Text);
        // It ends with the connection.
        _window.Bus.Close();
        Until(() => m.About.Text.Contains("is not sent any more", StringComparison.Ordinal));
        Assert.Equal("_Write", m.WriteButton.Content);
    });

    [Fact]
    public void Telegrams_are_counted_replayed_and_recorded() => WithBus((bus, at) =>
    {
        var folder = Path.Combine(_folder, "records");
        var form = BusView.OptionsForm();
        ((TextLine)form.Lines.Single(l => l.Label == "Record into the folder")).Value = folder;
        ((ChoiceLine)form.Lines.Single(l => l.Label == "Repeated")).Value = "#CFE4FA";
        form.Do();
        Assert.Equal("#CFE4FA", BusLine.ColourOf(LineMark.Repeated));
        try
        {
            HearSome(at);
            // The file is whole after each telegram.
            Assert.Equal(3, BusRecord.Load(Assert.Single(Directory.GetFiles(folder))).Count);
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
            Assert.Contains("Devices without any telegram (1)", all);
            w.Close();
        });

        // There is a question first.
        Answer(false, () => Click("Replay…"));
        Assert.DoesNotContain(bus.All, t => t.Source == 0x11FA);
        Assert.Contains("3 telegrams are sent to the bus again", Answer(true, () => Click("Replay…")));
        Until(() => bus.All.Count(t => t.Source == 0x11FA) == 3 && Telegrams.ReplayButton.IsEnabled);
        Assert.Equal([0], bus.Devices[0].Groups[1]);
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
        Assert.EndsWith("2 group objects have other group addresses in the project", told.AsText.TrimEnd());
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
        Assert.Equal("1.1.2 does not answer: there is no such device on the bus, or it is off.", info.State);
        Assert.Equal(["Device Info", "1.1.1 Switch 2-fold"], Entries());
        CaptureDemo(_frame, "diagnostics-device-silent");

        var check = Asked("Address Check", "Check");
        Assert.Equal("It is there: 07B0 (7.B0)", check.State);
        Assert.Empty(bus.Changes);
        // The project of the tests does not tell where such a device has its lamp.
        Asked("Address Check", "On");
        Assert.Equal("This kind of device has no lamp that can be switched from the bus.", check.State);
        ((TextBox)check.Tag).Text = "1.1.99";
        Asked("Address Check", "Check");
        Assert.Equal("– no answer –", check.State);
        Assert.Equal(2, check.Lines.Count);
        ((TextBox)check.Tag).Text = "kitchen";
        Asked("Address Check", "Check");
        Assert.Equal("kitchen is no address of a device, like 1.1.5.", check.State);

        // The list of devices in programming mode goes on until it is stopped.
        _window.ShowDiagnostics("Programming Mode");
        Settle();
        var programming = Diagnosis.Answers!;
        Click(ButtonOf(programming, "Start"));
        // The program listens for three seconds before it tells what it has heard. So this waits by the clock: how long a
        // number of rounds takes depends on the machine.
        for (var waited = System.Diagnostics.Stopwatch.StartNew(); waited.Elapsed < TimeSpan.FromSeconds(10) && !programming.State.StartsWith("One device", StringComparison.Ordinal);) { Thread.Sleep(5); Settle(); }
        Assert.StartsWith("One device", programming.State);
        Assert.Single(programming.Lines);
        Assert.Equal(("1.1.1", "Switch 2-fold"), (programming.Lines[0][0], programming.Lines[0][1]));
        CaptureDemo(_frame, "diagnostics-programming");
        Click(ButtonOf(programming, "Stop"));
        Until(() => !programming.IsBusy);
        Assert.Equal("Stopped", programming.State);

        // The scan of a line is the tool that is there already.
        _window.ShowDiagnostics("Line Scan");
        Settle();
        Assert.True(Diagnosis.Scanner!.IsVisible);
        var pages = Diagnosis;
        Assert.True(_window.CloseProject());
        Settle();
        Assert.Null(pages.Scanner);
        Assert.Empty(pages.AllTold);
        Assert.Null(pages.Monitor.Station);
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
            (() => Press('M', true), DiagnosticsView.BusMonitor), (() => Press('B', true), DiagnosticsView.BusMonitor), (() => Click(_window.BusQuick), DiagnosticsView.BusMonitor),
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
        at.Tell(Group(0x1102, 1, 0, 0x81)).Wait();
        Until(() => panel.Monitor!.Lines.Count == 1);
        panel.Monitor!.Telegrams.SelectedIndex = 0;
        Settle();
        Assert.Equal("Telegram 1", _window.PropertiesTitle.Text);
        panel.Diagnostics.Show(DiagnosticsView.Values);
        Settle();
        Assert.True(panel.Diagnostics.Live!.IsVisible);
        CaptureDemo(_frame, "diagnostics-panel");
        _window.RemovePanel(panel);
        Settle();
        Assert.Null(panel.Monitor.Station);
    });
}
