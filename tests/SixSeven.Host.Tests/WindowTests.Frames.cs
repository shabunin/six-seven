using System.Windows;
using System.Windows.Controls;
using SixSeven.Bus;
using SixSeven.Bus.Tests;

namespace SixSeven.Host.Tests;

// What each byte of a telegram means, below the table of a monitor.
public sealed partial class WindowTests
{
    private FrameView Details => Telegrams.Details;
    private static string[] LayersOf(FrameView v) => [.. v.Layers.Select(l => l.Title)];
    private const int HomeKey = 0x24, EndKey = 0x23;
    private FrameNode Field(string name) => Details.All.First(n => n.Field.Name == name);

    /// <summary>Opens the monitor in a window that has room for the details, with a few telegrams in it.</summary>
    private void HearWithDetails(VirtualInterface at)
    {
        (_frame.Width, _frame.Height) = (1500, 1250);
        HearSome(at);
        Assert.True(Details.IsVisible);
    }

    private void ChooseLine(BusLine line) { Telegrams.Telegrams.SelectedItem = line; Settle(); }

    [Fact]
    public void A_telegram_is_taken_apart_below_the_table() => WithBus((bus, at) =>
    {
        HearWithDetails(at);
        Assert.Empty(Details.Layers);
        Assert.Contains("Select a telegram", Text);

        ChooseLine(Telegrams.Lines[0]);
        Assert.Equal(["cEMI: L_Data.ind", "Data link layer: 1.1.2 → 0/0/1, low priority", "Transport layer: T_Data_Group", "Application layer: Write: On"], LayersOf(Details));
        // What is said is seen at once. How it came is one click away.
        Assert.Equal([false, false, false, true], Details.Layers.Select(l => l.IsOpen));
        Assert.True(Sees("Value: $01 | On"));
        Assert.StartsWith("1.001", Field("Data type").Field.Value);
        Assert.Equal("0000  29 00 BC E0 11 02 00 01", Details.Bytes.Text[..29]);

        // A click on a byte finds the field that it belongs to, and that has a name in the project.
        ClickAt(Details.Bytes.PointToScreen(Details.Bytes.PlaceOf(5)));
        Settle();
        Assert.True(Details.Layers[1].IsOpen);
        Assert.True(Sees("Source: 1.1.2 Two channels"));
        Assert.Equal(("Source", (4, 2)), (Details.Chosen!.Field.Name, Details.Bytes.Marked));
        // And a click on a field finds its bytes.
        Click("Destination: 0/0/1 Kitchen");
        Settle();
        Assert.Equal((6, 2), Details.Bytes.Marked);
        CaptureDemo(_frame, "monitor-details");
        Details.Layers[1].IsOpen = false;
        Settle();
        Click("Transport layer: T_Data_Group");
        Settle();
        Assert.Equal((9, 1), Details.Bytes.Marked);

        // Several telegrams have no details.
        Telegrams.Telegrams.SelectAll();
        Settle();
        Assert.Empty(Details.Layers);
        Assert.Contains("Select a telegram", Text);
    });

    /// <summary>Whoever compares telegrams looks at the same place in each of them.</summary>
    [Fact]
    public void What_is_open_and_chosen_in_a_telegram_stays_so_for_the_next() => WithBus((bus, at) =>
    {
        HearWithDetails(at);
        ChooseLine(Telegrams.Lines[0]);
        Details.Layers[1].IsOpen = true;
        Details.Layers[3].IsOpen = false;
        Settle();
        Click("Source: 1.1.2 Two channels");
        ChooseLine(Telegrams.Lines[1]);
        Assert.Equal([false, true, false, false], Details.Layers.Select(l => l.IsOpen));
        Assert.Equal(("Source: 1.1.9", (4, 2)), (Details.Chosen!.Title, Details.Bytes.Marked));
        // The keys go on in the table.
        Click(Telegrams.Telegrams.ItemContainerGenerator.ContainerFromItem(Telegrams.Lines[1]) as UIElement ?? throw new InvalidOperationException());
        Press(Down);
        Assert.Equal("Source: 1.1.2 Two channels", Details.Chosen!.Title);
        Assert.Contains("Write: Off", LayersOf(Details)[^1]);
    });

    [Fact]
    public void The_arrow_keys_go_from_field_to_field_in_the_bytes() => WithBus((bus, at) =>
    {
        HearWithDetails(at);
        ChooseLine(Telegrams.Lines[0]);
        ClickAt(Details.Bytes.PointToScreen(Details.Bytes.PlaceOf(4)));
        Settle();
        string After(int key) { Press(key); return Details.Chosen!.Field.Name; }
        Assert.Equal(["Destination", "Length", "Destination", "Source", "Control field 2"], [After(RightKey), After(RightKey), After(LeftKey), After(LeftKey), After(LeftKey)]);
        Assert.Equal(["Message code", "Message code", "Value"], [After(HomeKey), After(LeftKey), After(EndKey)]);
        // Beside the bytes is nothing to click.
        ClickAt(Details.Bytes.PointToScreen(new(2, 2)));
        Assert.Equal("Value", Details.Chosen!.Field.Name);
    });

    /// <summary>The tree of WPF would go back to the field that was chosen before, and away from the one that was opened.</summary>
    [Fact]
    public void A_field_that_is_opened_stays_in_sight() => WithBus((bus, at) =>
    {
        HearWithDetails(at);
        _frame.Height = 1050;
        ChooseLine(Telegrams.Lines[0]);
        ClickAt(Details.Bytes.PointToScreen(Details.Bytes.PlaceOf(4)));
        Settle();
        Assert.True(Sees("Source: 1.1.2 Two channels"));
        var row = Below(Details.Fields).OfType<TreeViewItem>().First(i => i.DataContext == Field("Control field 1"));
        Click((UIElement)row.Template.FindName("Expander", row));
        Settle();
        Assert.True(Field("Control field 1").IsOpen);
        Assert.True(Sees("Control field 1: $BC"));
        Assert.True(Sees("Frame type: standard"));
    });

    [Fact]
    public void The_details_are_shown_when_there_is_room_or_somebody_wants_them() => WithBus((bus, at) =>
    {
        // In a low panel the table needs all of it.
        (_frame.Width, _frame.Height) = (1320, 780);
        HearSome(at);
        ChooseLine(Telegrams.Lines[0]);
        Assert.False(Details.IsVisible);
        Assert.False(Telegrams.DetailsButton.IsOn);
        _frame.Height = 1100;
        Settle();
        Assert.True(Details.IsVisible);
        Assert.True(Telegrams.DetailsButton.IsOn);
        Assert.Equal(4, Details.Layers.Count);

        // Whoever does not want them does not see them anywhere, also after the next start.
        Click(Telegrams.DetailsButton);
        Settle();
        Assert.False(Details.IsVisible);
        Assert.False(Preferences.Current.MonitorDetails);
        GoToPage("Bus Activity");
        Assert.False(Details.IsVisible);
        GoToPage("Group Monitor");
        _frame.Height = 780;
        Settle();
        Click(Telegrams.DetailsButton);
        Settle();
        Assert.True(Details.IsVisible);
        Assert.Equal(4, Details.Layers.Count);
        // The table still has a few rows.
        Assert.True(Telegrams.Telegrams.ActualHeight >= 60);
    });

    [Fact]
    public void What_is_answered_on_the_line_comes_into_the_details() => WithBus((bus, at) =>
    {
        (_frame.Width, _frame.Height) = (1500, 1100);
        _window.ShowDiagnostics(DiagnosticsView.BusMonitor);
        Settle();
        Click("Start");
        Until(() => _window.Bus.Info is { IsOn: true, IsBusMonitor: true });
        TellFrames(at, OnTheLine(0x1102, 1, 1));
        Until(() => Telegrams.Lines.Count == 1);
        ChooseLine(Telegrams.Lines[0]);
        Assert.Equal(["cEMI: L_Busmon.ind", "Data link layer: 1.1.2 → 0/0/1, low priority", "Transport layer: T_Data_Group", "Application layer: Write: On"], LayersOf(Details));
        Details.Layers[1].IsOpen = true;
        Settle();
        Assert.Contains("Checksum: ", Text);
        at.Tell([.. Acknowledged[..4], 1, .. Acknowledged[5..]]).Wait();
        Until(() => Telegrams.Lines[0].Ack == "Ack");
        Settle();
        Assert.Equal("Acknowledgement: Ack", LayersOf(Details)[^1]);
        Assert.True(Details.Layers[1].IsOpen);
        CaptureDemo(_frame, "monitor-details-frames");
    });

    /// <summary>A file of another program may have what was handed to its interface. The properties call it what its first byte says, as the details below the table do. Nobody has confirmed it.</summary>
    [Theory]
    [InlineData(Telegram.Request, "L_Data.req", null)]
    [InlineData(Telegram.Indication, "L_Data.ind", null)]
    [InlineData(Telegram.Confirmation, "L_Data.con", "Yes")]
    public void The_message_code_of_a_telegram_is_that_of_its_frame(byte code, string name, string? confirmed)
    {
        Assert.True(Telegram.TryRead(new Telegram { Source = 0x1102, Destination = 1, IsGroup = true, Content = [0, 0x81] }.ToFrame(code), out var t));
        var line = new BusLine(new(1, new(2026, 1, 2, 3, 4, 5), t!), new());
        string? Of(string what) => line.Details.FirstOrDefault(d => d.Name == what).Value;
        Assert.Equal((name, confirmed), (Of("Message code"), Of("Confirmed")));
    }

    /// <summary>The key of a device goes over the line for everybody to read. It does not have to stand on the screen too.</summary>
    [Fact]
    public void The_bytes_of_a_key_are_points() => WithBus((bus, at) =>
    {
        HearWithDetails(at);
        at.Tell(new Telegram { Source = 0x1109, Destination = 0x1102, Content = [0x43, 0xD1, 0, 0x12, 0x34, 0x56, 0x78] }.ToFrame(Telegram.Indication)).Wait();
        Until(() => Telegrams.Lines.Count == 4);
        var line = Telegrams.Lines[3];
        ChooseLine(line);
        Assert.True(Sees("Key: hidden"));
        Assert.Contains("43 D1 00 •• •• •• ••", Details.Bytes.Text.Replace("  ", " ", StringComparison.Ordinal));
        Assert.DoesNotContain("4V", Details.Bytes.Text);
        Assert.EndsWith("43D100••••••••", line.Frame);
        Assert.Equal("00••••••••", line.Raw);
        Assert.DoesNotContain("12345678", string.Concat(line.Details.Select(d => d.Value)) + string.Concat(line.Cells) + Details.AsText);
        // A file is for programs, and has the telegram as it was.
        var file = Path.Combine(_folder, "key.xml");
        BusRecord.Save(file, [line.Heard]);
        Assert.Contains("43D10012345678", File.ReadAllText(file));
    });

    [Fact]
    public void Fields_and_bytes_can_be_copied() => WithBus((bus, at) =>
    {
        HearWithDetails(at);
        ChooseLine(Telegrams.Lines[0]);
        string Copied(string entry)
        {
            Clipboard.Clear();
            Click(Details.Fields, button: 1);
            Settle();
            Click(entry);
            Settle();
            return Clipboard.GetText().ReplaceLineEndings("\n");
        }
        Details.Layers[1].IsOpen = true;
        Settle();
        Click("Source: 1.1.2 Two channels");
        Settle();
        Press('C', true);
        Assert.Equal("Source: 1.1.2 Two channels", Clipboard.GetText());
        Assert.Equal("2900BCE011020001010081", Copied("Copy _bytes"));
        var all = Copied("Copy _all");
        Assert.Contains("\nData link layer: 1.1.2 → 0/0/1, low priority\n  Control field 1: $BC\n    1... .... Frame type: standard\n", all);
        Assert.EndsWith(Details.Bytes.Text.ReplaceLineEndings("\n"), all);
    });
}
