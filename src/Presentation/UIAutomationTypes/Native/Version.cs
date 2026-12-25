#nullable enable
// These assemblies do not see the functions that WindowsBase has, and ask for the version only.
namespace Portable.Automation;

internal static class PresentationNative
{
    public static bool IsWindowsXPOrGreater() => true;
    public static bool IsWindowsXPSP1OrGreater() => true;
    public static bool IsWindowsXPSP2OrGreater() => true;
    public static bool IsWindowsXPSP3OrGreater() => true;
    public static bool IsWindowsVistaOrGreater() => true;
    public static bool IsWindowsVistaSP1OrGreater() => true;
    public static bool IsWindowsVistaSP2OrGreater() => true;
    public static bool IsWindows7OrGreater() => true;
    public static bool IsWindows7SP1OrGreater() => true;
    public static bool IsWindows8OrGreater() => true;
    public static bool IsWindows8Point1OrGreater() => true;
    public static bool IsWindows10OrGreater() => true;
    public static bool IsWindows10TH1OrGreater() => true;
    public static bool IsWindows10TH2OrGreater() => true;
    public static bool IsWindows10RS1OrGreater() => true;
    public static bool IsWindows10RS2OrGreater() => true;
    public static bool IsWindows10RS3OrGreater() => true;
    public static bool IsWindows10RS4OrGreater() => true;
    public static bool IsWindows10RS5OrGreater() => true;
    public static bool IsWindowsServer() => false;
}
