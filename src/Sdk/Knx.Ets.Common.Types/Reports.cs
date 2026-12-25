using System.Globalization;
using Knx.Ets.Common.Types.Enumerations;

// What the plug-ins of older versions hand to ETS.
namespace Knx.Ets.Common.Types
{
    public partial class CheckProjectReportEntry
    {
        public CheckProjectReportEntry(object? causingObject, ProjectCheckSeverity severity, string text) => (CausingObject, Severity, Text) = (causingObject, severity, text);
        public CheckProjectReportEntry(object? causingObject, ProjectCheckSeverity severity, string format, params object?[] args) : this(causingObject, severity, string.Format(CultureInfo.CurrentCulture, format, args)) { }
        public object? CausingObject { get; }
        public ProjectCheckSeverity Severity { get; }
        public string Text { get; } = "";
    }

    public partial class ContextMenuItemInfo
    {
        public ContextMenuItemInfo(string label, string uniqueIdentifier, string? toolTipText = null, Uri? menuIconUri = null) =>
            (Label, UniqueIdentifier, ToolTipText, MenuIconUri) = (label, uniqueIdentifier, toolTipText, menuIconUri);
        public string Label { get; } = "";
        public string UniqueIdentifier { get; } = "";
        public string? ToolTipText { get; }
        public Uri? MenuIconUri { get; }
    }

    public partial class CustomDeviceReportParameterInfo
    {
        public CustomDeviceReportParameterInfo(InfoTypes infoType, string label, object? value) : this(infoType, label, value, "") { }
        public CustomDeviceReportParameterInfo(InfoTypes infoType, string label, object? value, string suffixText) => (InfoType, Label, Value, SuffixText) = (infoType, label, value, suffixText);
        public static CustomDeviceReportParameterInfo CreateChannelHeader(string label) => new(InfoTypes.ChannelHeader, label, null);
        public static CustomDeviceReportParameterInfo CreatePageHeader(string label) => new(InfoTypes.PageHeader, label, null);
        public static CustomDeviceReportParameterInfo CreateLabelValue(string label, object? value) => new(InfoTypes.LabelValue, label, value);
        public static CustomDeviceReportParameterInfo CreateLabelValue(string label, object? value, string suffixText) => new(InfoTypes.LabelValue, label, value, suffixText);
        public InfoTypes InfoType { get; }
        public bool IsChannelHeader => InfoType == InfoTypes.ChannelHeader;
        public bool IsPageHeader => InfoType == InfoTypes.PageHeader;
        public string Label { get; } = "";
        public string SuffixText { get; } = "";
        public object? Value { get; }
        public string ValueAsString => Convert.ToString(Value, CultureInfo.CurrentCulture) ?? "";
    }
}
