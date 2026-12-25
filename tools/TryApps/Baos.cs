using System.Windows;
using System.Windows.Controls;

namespace SixSeven.TryApps;

// The BAOS importer edits a grid in memory. Both transfers use the disposable project, never a CSV on disk.
internal sealed partial class OneApp
{
    private bool IsCsvPanel => _result.File.StartsWith("Baos_Csv_Importer", StringComparison.Ordinal);

    private static DataGrid? BytesGrid(FrameworkElement panel) => PanelControls.Tree(panel).OfType<DataGrid>().FirstOrDefault(d => d.Name == "DataGridParameterBytes");

    private void Preview(FrameworkElement panel, string command)
    {
        foreach (var item in PanelControls.Tree(panel).OfType<TabItem>().ToArray())
            if (Texts(item).Contains("ParameterBytes")) item.IsSelected = true;
        panel.UpdateLayout();
        var button = PanelControls.Tree(panel).OfType<Button>().FirstOrDefault(b => b.IsEnabled && Texts(b).Contains(command))
            ?? throw new InvalidOperationException($"The {command} control is unavailable.");
        if (command == "Preview to Project")
        {
            foreach (var toggle in PanelControls.Tree(panel).OfType<CheckBox>().Where(c => Texts(c).Contains("Include group addresses")))
                toggle.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        }
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(button)).Invoke();
        // The BAOS button stays enabled during import. Its completion callback needs
        // a turn on the dispatcher before we close the panel. Wake the dispatcher at
        // normal priority if the preview timer is delaying background work.
        bool drained = command != "Preview to Project";
        long wake = Environment.TickCount64 + 2700;
        bool queued = false;
        _readyAt = Environment.TickCount64 + 120000;
        _ready = () =>
        {
            if (!button.IsEnabled || BytesGrid(panel) is not { IsEnabled: true, Items.Count: > 0 }) return false;
            if (!drained && Environment.TickCount64 >= wake)
            {
                if (!queued)
                {
                    queued = true;
                    _window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                        new Action(() => drained = true));
                }
                _window.Dispatcher.BeginInvoke(new Action(() => { }));
                wake = Environment.TickCount64 + 1000;
            }
            return drained;
        };
    }

    private static string? Cell(FrameworkElement panel, string header)
    {
        if (BytesGrid(panel) is not { Items.Count: > 0 } grid) return null;
        var column = grid.Columns.Single(c => c.Header?.ToString() == header);
        // Some catalogs group the generated rows under a collapsed header.
        foreach (var expand in PanelControls.Tree(grid).OfType<Expander>().Where(e => !e.IsExpanded).Take(1).ToArray())
            expand.SetCurrentValue(Expander.IsExpandedProperty, true);
        grid.ScrollIntoView(grid.Items[0], column);
        grid.UpdateLayout();
        return column.GetCellContent(grid.Items[0]) is TextBlock value ? value.Text : null;
    }

    private static void Put(FrameworkElement panel, string header, string value) =>
        Put(BytesGrid(panel) ?? throw new InvalidOperationException("No parameter grid."), header, value);

    private static void Put(DataGrid grid, string header, string value)
    {
        if (grid.Items.Count == 0) throw new InvalidOperationException("No parameter row.");
        var column = grid.Columns.First(c => c.Header?.ToString() == header);
        grid.ScrollIntoView(grid.Items[0], column);
        grid.CurrentCell = new DataGridCellInfo(grid.Items[0], column);
        grid.UpdateLayout();
        if (grid.Name != "DataGridParameterBytes") grid.Focus();
        if (!grid.BeginEdit() || column.GetCellContent(grid.Items[0]) is not TextBox box) throw new InvalidOperationException($"Cannot edit {header}.");
        box.SelectAll();
        box.SelectedText = value;
        if (grid.Name != "DataGridParameterBytes")
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            box.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
        }
        else if (!grid.CommitEdit(DataGridEditingUnit.Cell, true)) throw new InvalidOperationException($"The grid rejected {header}.");
    }

    private void EditBytes(FrameworkElement panel, PanelCheck check)
    {
        check.Field = "ParameterBytes / Number";
        check.Before = Cell(panel, "Number") ?? throw new InvalidOperationException("Expected a parameter row.");
        Put(panel, "Number", check.Before == "2" ? "3" : "2");
        if (!BytesGrid(panel)!.CommitEdit(DataGridEditingUnit.Row, true)) throw new InvalidOperationException("The grid rejected the row.");
    }
}
