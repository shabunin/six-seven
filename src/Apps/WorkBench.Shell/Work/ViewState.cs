using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Knx.Ets.Sdk;

namespace SixSeven.Host;

internal sealed record ViewState(PanelState Project, string Page, bool Properties,
    double TreeWidth, double PropertyWidth);
internal sealed record ProjectLayouts(SavedWorkspace[] Views, int Active);

internal sealed record Offset(double X, double Y)
{
    private static ScrollViewer? Scroller(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Scroller(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        return null;
    }

    internal static Offset? Of(FrameworkElement element) =>
        Scroller(element) is { } viewer ? new(viewer.HorizontalOffset, viewer.VerticalOffset) : null;

    internal void Apply(FrameworkElement element, Func<bool> current)
    {
        void Restore()
        {
            if (!current() || Scroller(element) is not { } viewer) return;
            viewer.ScrollToHorizontalOffset(X);
            viewer.ScrollToVerticalOffset(Y);
        }
        if (element.IsVisible) element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Restore);
        else
        {
            void WhenVisible(object sender, DependencyPropertyChangedEventArgs e)
            {
                if (!element.IsVisible) return;
                element.IsVisibleChanged -= WhenVisible;
                element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Restore);
            }
            element.IsVisibleChanged += WhenVisible;
        }
    }
}

internal sealed record PanelState(string Filter, string? Node = null, string? RowId = null,
    Offset? TreeScroll = null, Offset? ListScroll = null, string? Other = null, bool Parameters = false)
{
    internal static string? Key(ProjectNode? node) => node?.Key switch
    {
        Place p => $"{p.Installation.Id}/{p.Part}",
        SearchFolder f => $"Folder/{f.Kind}",
        DomObject obj => $"{obj.GetType().Name}/{obj.Id}",
        _ => null
    };

    internal static PanelState Capture(TreeView tree, DataGrid table, TextBox filter) =>
        new(filter.Text, Key(tree.SelectedItem as ProjectNode), (table.SelectedItem as Row)?.Of.Id,
            Offset.Of(tree), Offset.Of(table));

    internal void RestoreRows(TreeView tree, DataGrid table, TextBox filter, Func<bool> current)
    {
        filter.Text = Filter ?? "";
        table.SelectedItem = RowId == null ? null : table.Items.OfType<Row>().FirstOrDefault(r => r.Of.Id == RowId);
        TreeScroll?.Apply(tree, current);
        ListScroll?.Apply(table, current);
    }
}

public sealed partial class ProjectView
{
    private ViewState CaptureView() => new(PanelState.Capture(Tree, Table, FindRows),
        (Pages.SelectedItem as TabItem)?.Name ?? "",
        PropertiesPanel.Visibility == Visibility.Visible,
        TreeColumn.ActualWidth, PropertiesColumn.ActualWidth);

    private int _restoreVersion;
    private void ApplyView(ViewState? state)
    {
        var version = ++_restoreVersion;
        if (state == null) return;
        if (state.Properties != (PropertiesPanel.Visibility == Visibility.Visible)) ToggleProperties(this, new());
        if (state.TreeWidth >= 80) TreeColumn.Width = new(state.TreeWidth);
        if (state.Properties && state.PropertyWidth > 0) PropertiesColumn.Width = new(state.PropertyWidth);
        if (state.Project?.Node is { } key) SelectNode(n => PanelState.Key(n) == key);
        state.Project?.RestoreRows(Tree, Table, FindRows, () => _restoreVersion == version);
        if (Table.SelectedItem is Row) Use(true);
        // Older layouts name the catalog, the search and others here, which have panels now. Those are not seen in a project.
        var page = Pages.Items.OfType<TabItem>().FirstOrDefault(t => t.Name.Length > 0 && t.Name == state.Page);
        Pages.SelectedItem = page?.Visibility == Visibility.Visible ? page : TablePage;
    }

    private static PanelState? CapturePanel(WorkPanel panel)
    {
        if (panel.Project is { } p)
            return panel.PendingState ?? PanelState.Capture(p.Outline, p.List, p.Query) with { Parameters = p.ParametersPage.IsSelected };
        if (panel.Editor is { } editor) return new(editor.FindAddress.Text, Other: editor.FindObject.Text);
        if (panel.Diagnostics is { } d) return new(d.Monitor.Filter.Text, Other: d.Page);
        if (panel.Catalog is { } catalog) return new(catalog.Search.Text, Other: catalog.Part?.Key);
        if (panel.Search is { } search) return new(search.Query.Text, Other: search.Scope.SelectedIndex.ToString(CultureInfo.InvariantCulture));
        var filter = panel.Live?.Find ?? panel.Scan?.Find;
        return filter == null ? null : new(filter.Text);
    }

    private static void ApplyPanel(WorkPanel panel, PanelState? state)
    {
        if (state == null) return;
        if (panel.Project is { } p)
        {
            // An unselected TabItem has no tree containers yet. Keep the saved
            // selection even if the user exits without visiting this tab.
            if (!p.IsVisible)
            {
                p.Query.Text = state.Filter;
                panel.PendingState = state;
                p.IsVisibleChanged += Shown;
                return;
            }
            void Shown(object sender, DependencyPropertyChangedEventArgs e)
            {
                if (!p.IsVisible) return;
                p.IsVisibleChanged -= Shown;
                p.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ApplyPanel(panel, panel.PendingState));
            }
            panel.PendingState = null;
            if (state.Node != null)
            {
                var node = p.Outline.Items.Cast<ProjectNode>().OrderBy(r => r.Key is SearchFolders).SelectMany(r => r.All).FirstOrDefault(n => PanelState.Key(n) == state.Node);
                if (node != null)
                {
                    foreach (var root in p.Outline.Items.Cast<ProjectNode>()) Reveal(root);
                    node.IsSelected = true;
                    p.Outline.UpdateLayout();
                }
                bool Reveal(ProjectNode n)
                {
                    if (n == node) return true;
                    if (!n.Children.Any(Reveal)) return false;
                    n.IsExpanded = true;
                    return true;
                }
            }
            state.RestoreRows(p.Outline, p.List, p.Query, () => true);
            if (state.Parameters && p.ParametersPage.Visibility == Visibility.Visible) p.ParametersPage.IsSelected = true;
        }
        else if (panel.Editor is { } editor)
        {
            editor.FindAddress.Text = state.Filter;
            editor.FindObject.Text = state.Other ?? "";
        }
        else if (panel.Diagnostics is { } d)
        {
            if (d.Has(state.Other)) d.Show(state.Other!);
            // Each monitor has a filter of its own. This one is for that which is seen, or was seen last.
            d.Monitor.Filter.Text = state.Filter;
        }
        else if (panel.Catalog is { } catalog) catalog.Find(state.Filter, state.Other);
        else if (panel.Search is { } search) search.Find(state.Filter, int.TryParse(state.Other, CultureInfo.InvariantCulture, out var scope) ? scope : SearchView.Everything);
        else if ((panel.Live?.Find ?? panel.Scan?.Find) is { } filter)
            filter.Text = state.Filter;
    }
}
