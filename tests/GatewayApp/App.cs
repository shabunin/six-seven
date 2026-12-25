using System.AddIn;
using System.Windows;
using System.Windows.Threading;
using System.Xml;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.AddIns.AddInViews;
using Knx.Ets.Sdk.Project;

namespace GatewayApp;

[AddIn("Gateway", Version = "1.0.0.0")]
public sealed class App : IDeviceConfigurationAddIn
{
    private IInitializationContext? _context;

    public string AppId => "TEST-2";
    internal IInitializationContext Context => _context!;
    /// <summary>New lamps are called "L5", and not "Lamp 5". The user has said so, and it is kept.</summary>
    internal bool AreNamesShort { get; set; }
    /// <summary>The app makes a mistake when its panel goes, and another one when it ends.</summary>
    internal bool FailsAtEnd { get; set; }

    public void Initialize(IInitializationContext initializationContext)
    {
        _context = initializationContext;
        AreNamesShort = _context.UserConfiguration?.DocumentElement?.GetAttribute("Names") == "short";
    }

    public XmlDocument? Configuration => null;
    public XmlDocument UserConfiguration
    {
        get
        {
            var d = new XmlDocument();
            ((XmlElement)d.AppendChild(d.CreateElement("Gateway"))!).SetAttribute("Names", AreNamesShort ? "short" : "long");
            return d;
        }
    }

    public FrameworkElement? GetAddInUI() => null;
    public FrameworkElement GetDcaUi(IEnumerable<Device> devices)
    {
        // Not every app takes just any collection.
        var device = ((List<Device>)devices)[0];
        if (device.Comment == "new")
        {
            var asks = new MountWindow();
            if (asks.ShowDialog() != true) throw new InvalidOperationException("Nobody has said how the gateway is mounted.");
            device.Comment = asks.How;
        }
        var page = new MainPage(this, device);
        if (device.Comment != "slow") return page;
        // Many apps read their data first, and nothing can be used until then.
        page.IsEnabled = false;
        var ready = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        ready.Tick += (_, _) => { ready.Stop(); page.IsEnabled = true; };
        ready.Start();
        return page;
    }
    public FrameworkElement? GetSidebarControl(IEnumerable<object> selectedObjects) => null;
    public FrameworkElement? GetSidebarProperties(IEnumerable<object> selectedObjects) => null;
    public void Ets4SelectionChanged(IEnumerable<DomObject> selectedObjects) { }
    public void ToolbarItemClick(string itemIdentifier) { }
    public bool ShowConfigurationDialog(XmlDocument configuration, XmlDocument userConfiguration) => false;
    public void OnProjectOpened(Project openedProject) { }
    public void OnProjectClosing(Project closingProject, bool changesSinceProjectOpened) { }
    public void Dispose() { if (FailsAtEnd) throw new InvalidOperationException("The app could not end."); }
}
