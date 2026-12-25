using System.AddIn;
using System.Reflection;
using System.Windows;
using System.Xml;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.AddIns.AddInViews;
using Knx.Ets.Sdk.Project;

namespace ScriptStudio;

[AddIn("Scripts", Version = "1.0.0.0")]
public sealed class App : IEts4AddIn, IEts5ClosableAddin
{
    private IInitializationContext? _context;
    private StudioView? _view;

    public string AppId => typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "AppId").Value!;
    public void Initialize(IInitializationContext initializationContext) => _context = initializationContext;
    public FrameworkElement GetAddInUI() => _view ??= new StudioView(_context!.Project);
    public void Ets4SelectionChanged(IEnumerable<DomObject> selectedObjects) { if (_view != null) _view.Selected = [.. selectedObjects ?? []]; }
    /// <summary>The panel is to be closed, or the project with it.</summary>
    public bool OnPanelClosing() => _view?.MayClose() ?? true;
    public void Dispose()
    {
        _view?.Leave();
        (_view, _context) = (null, null);
    }

    public FrameworkElement? GetSidebarControl(IEnumerable<object> selectedObjects) => null;
    public XmlDocument? Configuration => null;
    public XmlDocument? UserConfiguration => null;
    public bool ShowConfigurationDialog(XmlDocument configuration, XmlDocument userConfiguration) => false;
    public void ToolbarItemClick(string itemIdentifier) { }
    public void OnProjectOpened(Project openedProject) { }
    public void OnProjectClosing(Project closingProject, bool changesSinceProjectOpened) { }
}
