using System.AddIn;
using System.Reflection;
using System.Windows;
using System.Xml;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.AddIns.AddInViews;
using Knx.Ets.Sdk.Project;

namespace VirtualDevices;

[AddIn("Virtual devices", Version = "1.0.0.0")]
public sealed class App : IEts4AddIn
{
    private IInitializationContext? _context;
    private DevicesView? _view;
    private ViewSettings _settings = new();

    public string AppId => typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "AppId").Value!;
    public void Initialize(IInitializationContext initializationContext) => (_context, _settings) = (initializationContext, ViewSettings.Read(initializationContext.UserConfiguration));
    public FrameworkElement GetAddInUI() => _view ??= new DevicesView(_context!.Project, _settings);
    public XmlDocument UserConfiguration => _settings.Write();
    public void Dispose()
    {
        _view?.Leave();
        (_view, _context) = (null, null);
    }

    public void Ets4SelectionChanged(IEnumerable<DomObject> selectedObjects) { }
    public FrameworkElement? GetSidebarControl(IEnumerable<object> selectedObjects) => null;
    public XmlDocument? Configuration => null;
    public bool ShowConfigurationDialog(XmlDocument configuration, XmlDocument userConfiguration) => false;
    public void ToolbarItemClick(string itemIdentifier) { }
    public void OnProjectOpened(Project openedProject) { }
    public void OnProjectClosing(Project closingProject, bool changesSinceProjectOpened) { }
}
