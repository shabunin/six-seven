using SixSeven.Core.Sessions;

namespace SixSeven.Host.Tests;

public sealed class SessionTrayTests
{
    [Fact]
    public async Task Windows_registers_and_removes_the_session_icon()
    {
        if (!OperatingSystem.IsWindows() || !Environment.UserInteractive)
        {
            Assert.Skip("The notification area needs a Windows desktop.");
            return;
        }
        var dir = Directory.CreateTempSubdirectory("six-tray-");
        try
        {
            using var server = new SessionServer(new SessionStore(dir.FullName), "example");
            // Opening it twice also checks that the first window class was released.
            for (int i = 0; i < 2; i++)
            {
                using var tray = new SessionTray(server);
                Assert.True(await tray.Ready.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            }
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Long_session_names_fit_in_the_tray_tooltip()
    {
        if (!OperatingSystem.IsWindows()) return;
        var tip = SessionTray.FormatTip(new string('a', 80));
        Assert.Equal(63, tip.Length);
        Assert.EndsWith("…", tip, StringComparison.Ordinal);
        Assert.Equal("SixSeven: lab", SessionTray.FormatTip("lab"));
    }
}
