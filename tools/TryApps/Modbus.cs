using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace SixSeven.TryApps;

internal sealed partial class OneApp
{
    private const string Modbus = "Modbus / heartbeat";
    private static TextRange? ConfigurationText(FrameworkElement ui) =>
        PanelControls.Tree(ui).OfType<RichTextBox>().FirstOrDefault() is { } box ?
            new TextRange(box.Document.ContentStart, box.Document.ContentEnd) : null;

    private static JsonObject? Configuration(FrameworkElement ui)
    {
        if (ConfigurationText(ui)?.Text.Trim() is not { Length: > 0 } text) return null;
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private void ExportSettings(FrameworkElement ui)
    {
        InvokeButton(ui, "Export data from ETS");
        _readyAt = Environment.TickCount64 + 30000;
        _ready = () => Configuration(ui)?["general_settings"]?["heartbeat"] != null &&
            PanelControls.Actions(ui).Contains("Import data to ETS");
    }

    private void EditSettings(FrameworkElement ui, PanelCheck check)
    {
        var config = Configuration(ui) ?? throw new InvalidDataException("No exported configuration.");
        var general = config["general_settings"]!.AsObject();
        check.Field = Modbus;
        check.Before = general["heartbeat"]!.ToString();
        general["heartbeat"] = check.Before switch
        {
            "disabled" => JsonValue.Create("enabled"),
            "enabled" => JsonValue.Create("disabled"),
            "true" => JsonValue.Create(false),
            "false" => JsonValue.Create(true),
            _ => throw new InvalidDataException("Unknown heartbeat format.")
        };
        var path = Path.Combine(_folder, "sample.json");
        File.WriteAllText(path, config.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Portable.Windows.HiddenHost.Picker = ask =>
        {
            if (ask.Save || ask.Folder) return null;
            Portable.Windows.HiddenHost.Picker = null;
            return [path];
        };
        InvokeButton(ui, "Load from file");
        _readyAt = Environment.TickCount64 + 10000;
        _ready = () => ReadValue(ui, Modbus) is { } updated && updated != check.Before;
    }
}
