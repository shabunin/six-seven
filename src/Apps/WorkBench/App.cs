using System;
using System.AddIn;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Xml;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.AddIns.AddInViews;
using Knx.Ets.Sdk.Project;

namespace WorkBench;

[AddIn("WorkBench", Version = "1.0.0.0")]
public sealed class App : IEts4AddIn
{
    private IInitializationContext? _context;
    private WorkbenchView? _view;

    public string AppId => typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "AppId").Value!;
    public void Initialize(IInitializationContext initializationContext) => _context = initializationContext;
    public FrameworkElement GetAddInUI() => _view ??= new WorkbenchView(_context!);
    public void Ets4SelectionChanged(IEnumerable<DomObject> selectedObjects) => _view?.Follow(selectedObjects?.FirstOrDefault());
    public void Dispose() => (_view, _context) = (null, null);

    public FrameworkElement? GetSidebarControl(IEnumerable<object> selectedObjects) => null;
    public XmlDocument? Configuration => null;
    public XmlDocument? UserConfiguration => null;
    public bool ShowConfigurationDialog(XmlDocument configuration, XmlDocument userConfiguration) => false;
    public void ToolbarItemClick(string itemIdentifier)
    {
        if (itemIdentifier == "Refresh") _view?.ProjectChanged();
    }
    public void OnProjectOpened(Project openedProject) { }
    public void OnProjectClosing(Project closingProject, bool changesSinceProjectOpened) { }
}
