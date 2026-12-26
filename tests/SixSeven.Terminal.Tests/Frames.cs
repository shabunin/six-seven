using System.IO;
using System.Windows;
using SixSeven.Bus;
using SixSeven.Host;
using SixSeven.Sdk.Tests;
using SixSeven.Tui;

namespace SixSeven.Terminal.Tests;

/// <summary>What the bytes of a telegram mean, in the terminal.</summary>
public sealed class Frames(Terminal terminal) : InSession(terminal, () => Sample.Open())
{
    /// <summary>A telegram as it comes from the bus.</summary>
    private static Heard Told(long number, Telegram t) =>
        new(number, new DateTime(2026, 1, 2, 3, 4, 5).AddMilliseconds(20 * number), Telegram.TryRead(t.ToFrame(Telegram.Indication), out var read) ? read : throw new InvalidOperationException());

    [Fact]
    public void AConnectionHasAWindowOfItsOwn()
    {
        var file = Path.Combine(_folder, "some.xml");
        BusRecord.Save(file,
        [
            Told(1, new() { Source = 0x1102, Destination = 0x1101, Content = [0x80] }), Told(2, new() { Source = 0x1105, Destination = 1, IsGroup = true, Content = [0, 0x81] }),
            Told(3, new() { Source = 0x1102, Destination = 0x1101, Content = [0x43, 0] }), Told(4, new() { Source = 0x1101, Destination = 0x1102, Content = [0xC2] }),
            Told(5, new() { Source = 0x1102, Destination = 0x1101, Content = [0x81] }),
        ]);
        var window = _terminal.Get(() => _frame.Current.ShowTelegrams(file));
        _terminal.Until("1.1.2");
        var (x, y) = _terminal.Find("1.1.2");
        _terminal.Click(x, y, MouseButton.Right);
        _terminal.Click("Follow connection");
        _terminal.Until("Closed by 1.1.2, duration 0.080 s");
        _terminal.Until("1.1.2 ← 1.1.1");
        _terminal.Until("4 telegrams");
        if (Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS") is { Length: > 0 } dir) File.WriteAllText(Path.Combine(dir, "follow-terminal.txt"), _terminal.Screen.Text);
    }

    [Fact]
    public void ATelegramIsTakenApart()
    {
        var file = Path.Combine(_folder, "some.xml");
        var t = new Telegram { Source = 0x1105, Destination = 0x0801, IsGroup = true, Content = [0, 0x80, 0x0C, 0x1A] };
        Assert.True(Telegram.TryRead(t.ToFrame(Telegram.Indication), out var read));
        BusRecord.Save(file, new[] { new Heard(1, new(2026, 1, 2, 3, 4, 5), read!) });
        var window = _terminal.Get(() => _frame.Current.ShowTelegrams(file));
        _terminal.Click("from bus");
        _terminal.Until("Application layer: Write: $0C1A");
        _terminal.Until("0000  29 00 BC E0 11 05 08 01  )·······");
        // A byte leads to its field, and the field to its bytes.
        _terminal.Click("11 05");
        _terminal.Until("Source: 1.1.5");
        Assert.Equal((4, 2), _terminal.Get(() => ((BusView)window.Content).Details.Bytes.Marked));
        _terminal.Press(Key.Right);
        _terminal.Until(_ => _terminal.Get(() => ((BusView)window.Content).Details.Chosen?.Title) == "Destination: 1/0/1", "The next field");
        _terminal.Click("Control field 1", -2);
        _terminal.Until("1... .... Frame type: standard");
        if (Environment.GetEnvironmentVariable("SIXSEVEN_WORKBENCH_SHOTS") is { Length: > 0 } dir) File.WriteAllText(Path.Combine(dir, "details-terminal.txt"), _terminal.Screen.Text);
    }
}
