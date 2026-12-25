using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Text.RegularExpressions;

namespace SixSeven.TryApps;

/// <summary>Only edit offline fields in the vendor's visual tree. Never invoke arbitrary commands or accept prompts.</summary>
internal static class PanelControls
{
    internal sealed record Field(string Key, Control Control, DependencyProperty Property, string Value, string Label);

    internal static IEnumerable<FrameworkElement> Tree(DependencyObject root)
    {
        if (root is UIElement { IsVisible: false }) yield break;
        if (root is FrameworkElement element) yield return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Tree(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static string Caption(FrameworkElement element) =>
        (element is ContentControl { Content: string label } ? label :
            element is ButtonBase ? Tree(element).OfType<TextBlock>().Select(t => t.Text).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? element.Name :
            element.Name).ReplaceLineEndings(" ").Trim();

    internal static string[] Actions(FrameworkElement panel) => Tree(panel).OfType<Button>()
        .Where(b => b.IsEnabled).Select(Caption).Where(s => s.Length is > 0 and < 70).Distinct().Take(28).ToArray();

    internal static bool Browser(FrameworkElement panel) => Tree(panel).OfType<Image>()
        .Any(i => i.Source != null && i.Parent?.GetType().FullName == "Microsoft.Web.WebView2.Wpf.WebView2");

    internal static string? SelectPage(FrameworkElement panel, string? desired = null)
    {
        if (desired == "Motor settings")
        {
            foreach (var e in Tree(panel).OfType<Expander>().ToArray()) e.IsExpanded = true;
            return desired;
        }
        if (desired is "Configured DALI devices" or "Commissioning")
        {
            var button = Tree(panel).OfType<Button>().FirstOrDefault(b => b.IsEnabled && Caption(b) == (desired == "Commissioning" ? "Commissioning" : "To DALI device commissioning"));
            if (button == null) return null;
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(button)).Invoke();
            return desired;
        }
        foreach (var item in Tree(panel).OfType<TabItem>().Where(t => t.IsEnabled).ToArray())
        {
            if (desired == "tabItemMotorListEts" && item.Name == desired)
            {
                item.SetCurrentValue(TabItem.IsSelectedProperty, true);
                return desired;
            }
            string? label = item.Header as string ?? (item.Header as TextBlock)?.Text;
            if (label == null || (desired != null ? label != desired : item.IsSelected ||
                !Matches(label, "^(General|Settings|Configuration|Parameters|Properties|Einstellungen|Allgemein|Parameter|Konfiguration)$"))) continue;
            item.SetCurrentValue(TabItem.IsSelectedProperty, true);
            return label;
        }
        return null;
    }

    internal static string? Apply(FrameworkElement panel, string package)
    {
        if (!package.StartsWith("DetectorSensorDCA_", StringComparison.OrdinalIgnoreCase)) return null;
        var button = Tree(panel).OfType<Button>().FirstOrDefault(b => b.IsEnabled && Matches(Caption(b), "^(Apply|Apply changes|Ãœbernehmen|Save changes)$"));
        if (button == null) return null;
        var name = Caption(button);
        button.BringIntoView();
        var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(button);
        ((System.Windows.Automation.Provider.IInvokeProvider)peer).Invoke();
        return name;
    }

    internal static IEnumerable<Field> Fields(FrameworkElement panel)
    {
        Dictionary<string, int> counts = [];
        foreach (var item in Tree(panel).OfType<Control>())
        {
            if (!item.IsEnabled || !item.IsHitTestVisible || item.ActualWidth <= 0 || item.ActualHeight <= 0) continue;
            DependencyProperty property;
            string value;
            switch (item)
            {
                case TextBox { IsReadOnly: false, AcceptsReturn: false } box when box.Name != "PART_EditableTextBox":
                    property = TextBox.TextProperty;
                    value = box.Text;
                    break;
                case CheckBox { IsThreeState: false, IsChecked: bool current } check:
                    property = ToggleButton.IsCheckedProperty;
                    value = current.ToString();
                    break;
                case ComboBox { Items.Count: > 1, SelectedIndex: >= 0 } list:
                    property = BindingOperations.IsDataBound(list, Selector.SelectedValueProperty) ? Selector.SelectedValueProperty
                        : BindingOperations.IsDataBound(list, Selector.SelectedItemProperty) ? Selector.SelectedItemProperty : Selector.SelectedIndexProperty;
                    value = list.SelectedIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                default: continue;
            }
            var binding = item.GetBindingExpression(property)?.ParentBinding;
            if (binding?.Mode is BindingMode.OneTime or BindingMode.OneWay) continue;
            string label = string.Join(" ", new[] { item.Name, binding?.Path?.Path, Caption(item) }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
            string key = $"{item.GetType().Name} {label}".Trim();
            int index = counts.GetValueOrDefault(key);
            counts[key] = index + 1;
            yield return new Field($"{key} #{index + 1}", item, property, value, label);
        }
    }

    private static bool Matches(string label, string pattern) => Regex.IsMatch(label, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool Safe(Field f, string package)
    {
        if (Matches(f.Label, "agree|accept|licen|terms|password|token|key|admin|busaddress|email|address|host|user|filter|search|url|network|server|portnumber|serial|connection|download|upload|firmware|online|credential|login|register|diagnos|privacy|eula|consent")) return false;
        // These panels use a generic field name for the first general parameter.
        if (Matches(package, @"^(ABB|BJE)\.(FTS|IPTouchEx|Touch|SmartTouch)") && f.Key == "ComboBox Value #1") return true;
        if (package.StartsWith("DetectorSensorDCA_", StringComparison.OrdinalIgnoreCase) && f.Control is ComboBox &&
            (Matches(f.Label, "hcl") || f.Key.EndsWith("#1", StringComparison.Ordinal))) return true;
        if (package.StartsWith("JAX-DCA-", StringComparison.OrdinalIgnoreCase))
            return f.Key == "TextBox FormattedValue #1" && f.Value is "950" or "960";
        if (package == "UGWConfigurator.etsapp") return f.Key == "TextBox Text #1";
        if (package.StartsWith("WAGO-KNX-DCA-", StringComparison.OrdinalIgnoreCase) && f.Key == "TextBox ModuleIndex #1") return true;
        if (f.Control is CheckBox && f.Label.StartsWith("Device.OverwriteCustomerAdjustableParameters ", StringComparison.Ordinal)) return true;
        return f.Control switch
        {
            TextBox => Matches(f.Label, "name|description|designation|comment|caption|label|room|location|bezeichnung|beschreibung|benennung") && f.Value.Length < 64 && !f.Value.Contains("://"),
            ComboBox => Matches(f.Label, "brightness|temperature|colou?r|delay|dimm|duration|orientation|unit|channeltype|functiontype|fade|direction|polarity|behaviou?r|displaymode"),
            CheckBox => Matches(f.Label, "invert|dimm|feedback|brightness|daylight|temperature|autolock|sunprotection|staircase|doubleclick|statusled|sendstatus|nightmode"),
            _ => false
        };
    }

    internal static void Change(Field field)
    {
        field.Control.BringIntoView();
        field.Control.Focus();
        switch (field.Control)
        {
            case TextBox box:
                box.SelectAll();
                string text = field.Key switch
                {
                    "TextBox ModuleIndex #1" => field.Value == "1" ? "2" : "1",
                    "TextBox FormattedValue #1" => field.Value == "960" ? "950" : "960",
                    _ => field.Value == "Test" ? "Room" : "Test"
                };
                box.SelectedText = text;
                if (field.Value == box.Text) box.SetCurrentValue(TextBox.TextProperty, text);
                if (field.Key == "TextBox FormattedValue #1")
                {
                    Portable.Windows.Window.Key(13, true);
                    Portable.Windows.Window.Key(13, false);
                }
                break;
            case CheckBox check: check.SetCurrentValue(ToggleButton.IsCheckedProperty, check.IsChecked != true); break;
            case ComboBox combo: combo.SetCurrentValue(Selector.SelectedIndexProperty, (combo.SelectedIndex + 1) % combo.Items.Count); break;
            default: throw new InvalidOperationException("No edit for this control.");
        }
        field.Control.GetBindingExpression(field.Property)?.UpdateSource();
        field.Control.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
    }
}
