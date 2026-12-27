using SixSeven.Bus;
using SixSeven.Host;
using SixSeven.Sdk.Tests;

namespace SixSeven.Terminal.Tests;

/// <summary>The interfaces to the bus, chosen in the terminal.</summary>
public sealed class Interfaces(Terminal terminal) : InSession(terminal, () => Sample.Open())
{
    [Fact]
    public void AnInterfaceIsChosenBelowTheButtonOfTheBus()
    {
        BusChoice lab = new(new(BusKind.Tunnel, "Lab") { Host = "10.0.0.7" }, "Lab", "10.0.0.7:3671", "1.1.0", "Tunnels");
        _terminal.Do(() => _frame.Current.SearchInterfaces = (_, _) => Task.FromResult<IReadOnlyList<BusChoice>>([lab]));
        _terminal.Click("Bus offline");
        var rows = _terminal.Until(all => all.Any(r => r.TrimEnd().EndsWith("Lab                    10.0.0.7:3671", StringComparison.Ordinal)), "The interface");
        var at = Array.FindIndex(rows, r => r.Contains("10.0.0.7:3671", StringComparison.Ordinal));
        Assert.Contains("Listen only", rows[at + 2]);
        Assert.Contains("⚙  Connection settings…", rows[at + 4]);

        // The window with the settings has its place in the smallest terminal.
        _terminal.Click("Connection settings…");
        _terminal.Until("Tunnel user");
        _terminal.Screen.Resize(80, 24);
        rows = _terminal.Until(all => all.Length == 24 && all[0].StartsWith(" Connections", StringComparison.Ordinal) && all.Any(r => r.Contains("Close", StringComparison.Ordinal)), "The window");
        foreach (var part in new[] { "Lab                         10.0.0.7:3671     1.1.0    Tunnels", "New", "Search again   1 found", "IP tunnelling (UDP)", "Backbone key", "Test", "Connect" }) Assert.Contains(rows, r => r.Contains(part, StringComparison.Ordinal));
    }
}
