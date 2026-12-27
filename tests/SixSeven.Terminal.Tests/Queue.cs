using SixSeven.Host;
using SixSeven.Sdk.Tests;
using SixSeven.Tui;

namespace SixSeven.Terminal.Tests;

/// <summary>What waits for a device, put into another order in the terminal.</summary>
public sealed class Queue(Terminal terminal) : InSession(terminal, () => Sample.Open())
{
    [Fact]
    public void ACardIsDraggedToAnotherPlace()
    {
        _terminal.Do(() =>
        {
            var jobs = _frame.Current.Jobs;
            // Nothing is on a bus here, so the list alone is put into order.
            jobs.Arrange = jobs.Follow;
            foreach (var name in new[] { "Hall", "Kitchen", "Cellar" }) jobs.Add(new($"1.1.{name.Length}", name, "Download all"));
        });
        _terminal.Click("Pending Operations");
        _terminal.Until("Active (3)");
        _terminal.Until("Cellar");
        var (x, y) = _terminal.Find("Cellar");
        var top = _terminal.Find("Hall").Y;
        Assert.Contains("⋮", _terminal.Screen.Text.Split('\n')[y]);
        _terminal.Screen.Send(new MouseEvent(MouseKind.Down, x, y, MouseButton.Left));
        _terminal.Screen.Send(new MouseEvent(MouseKind.Drag, x, top, MouseButton.Left));
        _terminal.Screen.Send(new MouseEvent(MouseKind.Up, x, top, MouseButton.Left));
        _terminal.Until(_ => _terminal.Find("Cellar").Y == top, "The last one is the first");
        Assert.Equal(["Cellar", "Hall", "Kitchen"], _terminal.Get(() => _frame.Current.Jobs.Lines.Select(l => l.Name).ToArray()));
        // The keyboard has gone with it.
        _terminal.Press(Key.Down, KeyMods.Ctrl);
        _terminal.Until(_ => _terminal.Find("Hall").Y == top, "One place down");
        Assert.Equal(["Hall", "Cellar", "Kitchen"], _terminal.Get(() => _frame.Current.Jobs.Lines.Select(l => l.Name).ToArray()));
    }
}
