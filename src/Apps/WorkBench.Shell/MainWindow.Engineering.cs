using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host;

public sealed partial class ProjectView
{
    private Installation? _site;
    /// <summary>The last values of all group addresses. No one sees it: the tables of the project and the pages with values take from it.</summary>
    internal LiveDiagnostics LiveTool { get; } = new();
    /// <summary>The group addresses that the user watches. They stay when the page with them is closed.</summary>
    private readonly HashSet<string> _watched = [];
    private readonly Dictionary<ushort, GroupAddressRow> _visibleGroups = [];

    private void BeginEngineering()
    {
        BeginPanels();
        Monitor.Received += LiveTool.Observe;
        LiveTool.ShowValue = (address, value) =>
        {
            foreach (var panel in _panels) panel.Project?.UpdateValue(address, value);
            if (_visibleGroups.TryGetValue(address, out var row)) row.Live = value;
        };
        Closed += (_, _) => EndEngineering();
    }

    private void ShowGroupEditor(object sender, RoutedEventArgs e) => ShowTool("Group Editor");
    private void ShowLineScan(object sender, RoutedEventArgs e) => ShowDiagnostics(DiagnosticsView.Scan);
    private void ShowGroupValues(object sender, RoutedEventArgs e) => ShowDiagnostics(DiagnosticsView.Values);

    /// <summary>The panel works with one installation of the project, and not with what is selected.</summary>
    private static bool IsTool(WorkPanel p) => p.Diagnostics != null || p.Editor != null || p.Scan != null || p.Live != null;

    /// <summary>Goes to the panel of this kind, and splits the window for one if there is none.</summary>
    internal WorkPanel ShowTool(string kind)
    {
        SetOverview(false);
        if (_panels.LastOrDefault(p => p.Kind == kind) is not { } panel) return OpenPanel(kind);
        FocusPanel(panel);
        return panel;
    }

    /// <summary>Shows the values with this address among those that are watched.</summary>
    private void WatchGroup(GroupAddress group)
    {
        var panel = ShowDiagnostics(DiagnosticsView.Values);
        (panel?.Live ?? panel?.Diagnostics?.Live)?.Watch(group);
    }

    private void StartEngineering(ProjectWorkspace model)
    {
        Site.ItemsSource = model.Project.Installations.Of<Installation>().ToArray();
        Site.SelectedItem = model.Project.DefaultInstallation;
        UpdateConnection();
    }

    private void EndEngineering()
    {
        ClearWorkTabs();
        _site = null;
        _visibleGroups.Clear();
        Site.ItemsSource = null;
        LiveTool.Clear();
        Diagnosis.Clear();
        _watched.Clear();
        ShowSite();
    }

    /// <summary>The tools work with one installation. When there are more, it is chosen while a tool is used.</summary>
    private void ShowSite() => Site.Visibility = Site.Items.Count > 1 && _activePanel is { } p && IsTool(p) ? Visibility.Visible : Visibility.Collapsed;

    private void SiteChanged(object sender, SelectionChangedEventArgs e)
    {
        _site = Site.SelectedItem as Installation;
        if (_site == null) return;
        LiveTool.Clear();
        foreach (var panel in _panels)
        {
            panel.Editor?.Clear();
            panel.Scan?.Clear();
            panel.Live?.Clear();
        }
        foreach (var d in _diagnostics)
        {
            // Its tools are made again for this installation, and the user stays where they are.
            var page = d.Page;
            d.Clear();
            if (d.Page != page) d.Show(page);
        }
        UpdateEngineering();
        UpdateConnection();
    }

    private void UpdateEngineering()
    {
        if (_model is not { } m || _site == null) return;
        AddMenu.IsEnabled = OnProject;
        ShowSite();
        LiveTool.Bind(m, _site, false);
        RefreshPanels();
        UpdateLiveTable();
    }

    private void UpdateConnection()
    {
        if (_site == null) return;
        ConnectPanels();
        LiveTool.Connection(Bus);
        if (Bus.Info.IsOn && _model is { } model) LiveTool.Bind(model, _site, false);
        foreach (var panel in _panels) panel.Project?.RefreshValues();
        UpdateLiveTable();
    }

    private void UpdateLiveTable()
    {
        _visibleGroups.Clear();
        if (_site == null || Table.Items.Count == 0 || Table.Items[0] is not GroupAddressRow) return;
        foreach (var row in Table.Items.OfType<GroupAddressRow>())
        {
            var group = (GroupAddress)row.Of;
            if (Workbench.InstallationOf(group, _model!) != _site) { row.Live = ""; continue; }
            _visibleGroups[group.Address] = row;
            row.Live = LiveTool.Latest(group.Address);
        }
    }
}
