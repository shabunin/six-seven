using System.AddIn;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.AddIns.AddInViews;
using Knx.Ets.Sdk.Project;

namespace ListApp;

[AddIn("Address list", Version = "1.0.0.0")]
public sealed class App : IEts4AddInV2
{
    private IInitializationContext? _context;
    private ListPage? _page;

    public string AppId => "TEST-4";
    internal IInitializationContext Context => _context!;

    public void Initialize(IInitializationContext initializationContext) => _context = initializationContext;
    public XmlDocument? Configuration => null;
    public XmlDocument? UserConfiguration => null;

    public FrameworkElement GetAddInUI() => _page ??= new(this);

    /// <summary>Beside the list stands which devices use the address that is chosen in it.</summary>
    public FrameworkElement? GetSidebarControl(IEnumerable<object> selectedObjects)
    {
        if (selectedObjects.OfType<Row>().FirstOrDefault() is not { } row) return null;
        var all = new StackPanel { Margin = new(8), Children = { new TextBlock { Text = $"Devices with {row.Address}" } } };
        foreach (var d in row.Group.Connectors.Cast<Connector>().Select(c => c.ParentCollection.ParentDevice).Distinct())
            all.Children.Add(new TextBlock { Text = $"{d.IndividualAddressString} {d.Name}" });
        return all;
    }
    public FrameworkElement? GetSidebarProperties(IEnumerable<object> selectedObjects) => null;

    public void Ets4SelectionChanged(IEnumerable<DomObject> selectedObjects) => _page?.Take(selectedObjects);
    public void ToolbarItemClick(string itemIdentifier) => _page?.Do(itemIdentifier);
    public bool ShowConfigurationDialog(XmlDocument configuration, XmlDocument userConfiguration) => false;
    public void OnProjectOpened(Project openedProject) { }
    public void OnProjectClosing(Project closingProject, bool changesSinceProjectOpened) { }
    public void Dispose() { }
}
