#nullable enable
namespace Portable.Automation;

internal static class Uiautomationcore
{
    private static readonly object NotSupported = new(), Mixed = new();
    public static int UiaGetReservedNotSupportedValue(out object value) { value = NotSupported; return 0; }
    public static int UiaGetReservedMixedAttributeValue(out object value) { value = Mixed; return 0; }
}
