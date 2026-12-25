using System.Runtime.InteropServices;

namespace SixSeven.Host;

public static class Desktop
{
    /// <summary>Whether windows can be opened here: not over ssh, and not on a server without a screen.</summary>
    public static bool IsThere => OperatingSystem.IsWindows() ? Environment.UserInteractive
        : OperatingSystem.IsMacOS() ? HasScreen
        : !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

    // For .NET everybody on macOS sits in front of the computer. The system knows better which programs of a user have the screen.
    private static bool HasScreen => SessionGetInfo(OwnSession, out _, out var has) != 0 || (has & GraphicAccess) != 0;
    private const int OwnSession = -1;
    private const uint GraphicAccess = 0x10;

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    private static extern int SessionGetInfo(int session, out uint id, out uint attributes);
}
