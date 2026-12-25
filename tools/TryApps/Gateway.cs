using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using Portable.Windows;

namespace SixSeven.TryApps;

internal sealed partial class OneApp
{
    private const string Gateway = "DALI export / ECG name";
    private string Exchange => Path.Combine(_folder, "exchange");

    private static string? CardName(FrameworkElement ui)
    {
        var cards = PanelControls.Tree(ui).OfType<ItemsControl>().FirstOrDefault(t => t.Name == "ItemsControlCard");
        if (cards?.ItemContainerGenerator.ContainerFromIndex(0) is not FrameworkElement item) return null;
        return PanelControls.Tree(item).OfType<TextBlock>().Select(t => t.Text)
            .FirstOrDefault(t => t.StartsWith("ECG", StringComparison.Ordinal) || t is "Test" or "Room");
    }

    private void ExportCards(Button button)
    {
        Directory.CreateDirectory(Exchange);
        HiddenHost.Picker = ask => ask.Folder ? [Exchange] : null;
        ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
        _readyAt = Environment.TickCount64 + 10000;
        _ready = () => Directory.GetFiles(Exchange, "*.zip").Length == 1;
    }

    private void ImportCards(FrameworkElement ui, string value)
    {
        const string file = "DeviceConfiguration.json";
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(Exchange, file)))!.AsArray();
        if (json[0]?["EcgName"]?.GetValue<string>() != CardName(ui)) throw new InvalidDataException("ECG card and export disagree.");
        json[0]!["EcgName"] = value;
        json[0]!["EcgDescription"] = value;
        json[0]!["IsEcgOpenDcaConfig"] = true;
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "import")).FullName, file);
        File.WriteAllText(path, json.ToJsonString());
        HiddenHost.Picker = ask =>
        {
            if (ask.Save || ask.Folder) return null;
            HiddenHost.Picker = null;
            return [path];
        };
        var menu = PanelControls.Tree(ui).OfType<MenuItem>().First(m => m.Name == "DeviceInfoImport");
        ((IInvokeProvider)new MenuItemAutomationPeer(menu)).Invoke();
        _readyAt = Environment.TickCount64 + 3000;
        _ready = () => CardName(ui) == value;
    }
}
