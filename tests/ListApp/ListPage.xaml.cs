using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Common.Types;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.Project;

namespace ListApp;

public partial class ListPage : UserControl
{
    private readonly App _app;
    private readonly List<Row> _rows;
    private IReadOnlyList<Device> _devices = [];

    public ListPage(App app)
    {
        InitializeComponent();
        _app = app;
        var project = app.Context.Project;
        Table.ItemsSource = _rows = [.. project.DefaultInstallation.AllGroupAddresses.Cast<GroupAddress>().Select(g => new Row(g))];
        Heading.Text = $"{_rows.Count} group addresses in {project.Name}";
    }

    private Root Root => (Root)_app.Context.Project.Root;

    /// <summary>Something else is selected in the project now.</summary>
    internal void Take(IEnumerable<DomObject> selected)
    {
        _devices = [.. selected.OfType<Device>()];
        Chosen.Text = _devices.Count == 0 ? "No device" : string.Join(", ", _devices.Select(d => $"{d.IndividualAddressString} {d.Name}".TrimEnd()));
    }

    /// <summary>A button of the bar above, or a line of its menu.</summary>
    internal async void Do(string button) => Status.Text = button switch
    {
        "Read" => await Read(),
        "On" => await Switch(true),
        "Off" => await Switch(false),
        "Show" => Table.SelectedItem is Row row ? Root.NavigateToGroupAddress(row.Group) ? $"{row.Address} is shown" : "It cannot be shown" : "No address is chosen",
        _ => "",
    };

    private void Filter(object sender, TextChangedEventArgs e) => Table.ItemsSource = _rows.Where(r => $"{r.Address} {r.Name}".Contains(FilterBox.Text, StringComparison.CurrentCultureIgnoreCase)).ToList();
    private void Choose(object sender, SelectionChangedEventArgs e) => _app.Context.HostNotification.SelectionChanged(e.AddedItems.Cast<object>());

    private const string NoBus = "There is no connection to the bus";

    private async Task<string> Read()
    {
        if (Root.CreateSyncKnxGroupCommunication() is not { } bus) return NoBus;
        var count = 0;
        using (bus)
            foreach (var row in _rows)
                if (await bus.ReadGroupValueAsync(row.Group.Address) is { } value) (row.Value, count) = (Convert.ToHexString(value), count + 1);
        return $"{count} of {_rows.Count} have a value";
    }

    private async Task<string> Switch(bool isOn)
    {
        if (Table.SelectedItem is not Row row) return "No address is chosen";
        if (Root.CreateSyncKnxGroupCommunication() is not { } bus) return $"{row.Address} was not sent. {NoBus}";
        using (bus)
            try { return await bus.WriteGroupValueAsync(row.Group.Address, true, [isOn ? (byte)1 : (byte)0]) ? $"{row.Address} is {(isOn ? "on" : "off")}" : $"Nobody has heard {row.Address}"; }
            catch (OnlineManagementException e) { return $"{row.Address} was not sent: {e.Message}"; }
    }

    private async void Ask(object sender, RoutedEventArgs e)
    {
        var all = new List<string>();
        foreach (var device in _devices)
            try
            {
                if (await Root.CreateDeviceManagementAsync(device, true) is not { } it) { Status.Text = NoBus; return; }
                await using (it) all.Add($"{device.IndividualAddressString} is {(await it.GetDeviceDescriptorAsync()).MaskVersionId}");
            }
            catch (OnlineManagementException e2) { all.Add($"{device.IndividualAddressString} does not answer: {e2.Message}"); }
        Status.Text = all.Count == 0 ? "No device is selected" : string.Join("; ", all);
    }

    private void Comment(object sender, RoutedEventArgs e)
    {
        using var step = _app.Context.Project.UndoManager.OpenMarker("Write comments");
        foreach (var device in _devices) device.Comment = CommentBox.Text;
        step.Commit();
        Status.Text = $"Written to {_devices.Count} devices";
    }
}
