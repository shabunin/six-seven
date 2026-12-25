using System.AddIn;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.AddIns.AddInViews;
using Knx.Ets.Sdk.Project;

namespace TestApp;

[AddIn("Test", Version = "1.0.0.0")]
public sealed class App : IDeviceConfigurationAddIn, IEts5ClosableAddin, INotifyPropertyChanged
{
    private static readonly Logger Log = new(typeof(App));
    private readonly int _number = Random.Shared.Next();
    private IInitializationContext? _context;
    private int _starts;
    private static string? _transient;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string AppId => "TEST-1";
    internal IInitializationContext Context => _context!;
    public string Headline => $"{Context.Project.Name} with {Context.Project.DefaultInstallation.AllDevices.Count} devices, start {_starts}";
    public string Selected { get; private set; } = "nothing";

    public void Initialize(IInitializationContext initializationContext)
    {
        _context = initializationContext;
        _starts = 1 + int.Parse(_context.Configuration?.DocumentElement?.GetAttribute("Starts") ?? "0");
        Log.Info("Initialize");
    }

    public XmlDocument Configuration
    {
        get
        {
            var d = new XmlDocument();
            ((XmlElement)d.AppendChild(d.CreateElement("Test"))!).SetAttribute("Starts", _starts.ToString());
            return d;
        }
    }

    public XmlDocument? UserConfiguration => null;
    public FrameworkElement GetAddInUI() => new Panel(this);
    public FrameworkElement GetDcaUi(IEnumerable<Device> devices)
    {
        var selected = devices.ToList();
        var title = new TextBlock
        {
            Text = "Set up " + string.Join(", ", selected.Select(d => d.IndividualAddressString))
                + ", configuration " + Context.Configuration?.DocumentElement?.GetAttribute("Starts")
        };
        if (selected.Count != 1 || selected[0].ParameterInstanceRefs.FindByName("channels") is not { } channels)
            return title;
        var device = selected[0];
        var panel = new StackPanel();
        panel.Children.Add(title);
        var value = new TextBlock { Text = $"Stored channels {channels.Value}" };
        panel.Children.Add(value);
        var change = new Button { Content = "Set two channels" };
        change.Click += (_, _) =>
        {
            channels.Value = 2L;
            var data = device.BinaryDatas.OfType<DeviceBinaryData>().FirstOrDefault(b => b.Name == "Test panel") ?? device.BinaryDatas.Add("Test panel");
            data.Data = [2, 0, 1];
            value.Text = $"Stored channels {channels.Value}";
        };
        panel.Children.Add(change);
        // The negative control saves a different setting and keeps the text in memory only.
        var lostEdit = Environment.GetEnvironmentVariable("SIXSEVEN_TEST_TRANSIENT");
        bool transient = lostEdit == "1" || (lostEdit == "2" && device.Description == "Test");
        // A stale panel can keep showing the second revision after a correct restore.
        if (lostEdit == "3" && device.Description == "Room") _transient = device.Description;
        var editor = new TextBox { Name = "Description", Text = _transient ?? device.Description };
        editor.TextChanged += (_, _) =>
        {
            if (transient)
            {
                _transient = editor.Text;
                device.Comment = "unrelated change";
            }
            else device.Description = editor.Text;
        };
        panel.Children.Add(editor);
        return panel;
    }
    public FrameworkElement? GetSidebarControl(IEnumerable<object> selectedObjects) => selectedObjects.OfType<string>().FirstOrDefault() is { } s ? new TextBlock { Text = "Beside " + s } : null;
    public FrameworkElement? GetSidebarProperties(IEnumerable<object> selectedObjects) => null;

    public void Ets4SelectionChanged(IEnumerable<DomObject> selectedObjects)
    {
        Selected = string.Join(", ", selectedObjects);
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
    }

    public void ToolbarItemClick(string itemIdentifier)
    {
        if (itemIdentifier == "Fail") throw new InvalidOperationException("The button is broken.");
        Context.HostNotification.SetStatusbarText("Pressed", itemIdentifier);
        if (Context.HostNotification.GetToolbarItem("Second") is IAddInToolbarButton b) b.IsEnabled = !b.IsEnabled;
    }

    public bool ShowConfigurationDialog(XmlDocument configuration, XmlDocument userConfiguration) => false;
    public void OnProjectOpened(Project openedProject) => Log.Info($"Opened {openedProject.Name} {_context != null}");
    public void OnProjectClosing(Project closingProject, bool changesSinceProjectOpened) => Log.Info($"Closing {closingProject.Name} {changesSinceProjectOpened}");
    public bool OnPanelClosing() => Environment.GetEnvironmentVariable("SIXSEVEN_TEST_STAYS") != "1";
    public void Dispose() => Log.Info("Dispose");
    public override string ToString() => $"App {_number}";
}

public partial class Panel : UserControl
{
    private readonly App _app;
    public Panel(App app)
    {
        InitializeComponent();
        DataContext = _app = app;
    }

    private void Note(object sender, RoutedEventArgs e) => _app.Context.Project.AddinData.Add("Note", [1, 2, 3]);
    private void Choose(object sender, RoutedEventArgs e) => _app.Context.HostNotification.SelectionChanged(new object[] { "a thing" });
}
