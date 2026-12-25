using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A device in the window with the results of comparing.</summary>
internal sealed class CompareRow(Device device) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public Device Device { get; } = device;
    public string Address { get; } = device.IndividualAddressString;
    public string Name { get; } = ProjectTree.NameOf(device);
    public string Product { get; } = device.Product?.Text ?? "";
    /// <summary>What has come out; nothing as long as it has not been its turn.</summary>
    public DeviceComparison? Result { get; private set; }
    public string State { get; private set; } = "Waits";
    /// <summary>What the project would note of the device.</summary>
    public string Changes => Result?.Changes ?? "";
    public object Ink => Result?.Match switch { DeviceMatch.Same => Palette.Good, DeviceMatch.Different => Palette.Error, DeviceMatch.Doubtful => Palette.Warning, DeviceMatch.Missing or DeviceMatch.Failed => Palette.Dim, _ => Palette.Faint };
    public ImageSource? Icon => Result?.Match switch { DeviceMatch.Same => Icons.Check, null => null, _ => Icons.Info };

    /// <summary>The differences with the names of the group objects.</summary>
    public IReadOnlyList<CompareLine> Lines { get; private set; } = [];

    public void Show(string state) { State = state; PropertyChanged?.Invoke(this, new("")); }

    public void Show(DeviceComparison result)
    {
        Result = result;
        State = result.Match == DeviceMatch.Doubtful ? result.Text + "?" : result.Text;
        var objects = result.Findings.Any(f => f.Object != null) && Device.Element().Document != null ? Device.ComObjectInstanceRefs.Of<ComObjectInstanceRef>().DistinctBy(o => o.Number).ToDictionary(o => (int)o.Number) : [];
        string NameOf(int n) => objects.TryGetValue(n, out var o) && string.Join(" – ", new[] { o.Text, o.FunctionText }.Where(t => !string.IsNullOrEmpty(t))) is { Length: > 0 } text ? $"Object {n}: {text}" : $"Object {n}";
        Lines = [.. result.Findings.Select(f => new CompareLine(f.Object is { } n ? NameOf(n) : f.Part switch { DeviceParts.Address => "Device", DeviceParts.Program => "Program", DeviceParts.Parameters => "Parameters", DeviceParts.Groups => "Coupler", _ => "IP settings" }, f.Name, f.Wanted, f.Got))];
        PropertyChanged?.Invoke(this, new(""));
    }

    public void Renew() => PropertyChanged?.Invoke(this, new(""));
}

internal sealed record CompareLine(string Of, string What, string Wanted, string Got);

/// <summary>
/// Shows what devices have otherwise than the project: all of them in one list, with the differences of the chosen one
/// under it. What the project thinks of the devices can be put right from here.
/// </summary>
internal sealed class CompareWindow : DialogWindow
{
    private readonly TextBlock _word = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 4) };
    private readonly ListView _lines = new() { MinHeight = 60 };
    private readonly ICollectionView _shown;

    public CompareWindow(Window owner, IReadOnlyList<Device> devices)
    {
        Resources.MergedDictionaries.Add(ListLooks.Framed);
        (Title, Owner, Width, Height, MinWidth, MinHeight, WindowStartupLocation, ShowInTaskbar) = ("Compare Devices", owner, Looks.Grow(980), Looks.Grow(640), Looks.Grow(640), Looks.Grow(420), WindowStartupLocation.CenterOwner, false);
        foreach (var d in devices) Rows.Add(new(d));
        _shown = new ListCollectionView(Rows) { Filter = o => IsShown((CompareRow)o) };
        List.ItemsSource = _shown;

        var bar = new WrapPanel { Margin = new(0, 0, 0, 6) };
        foreach (var t in new[] { Differences, Warnings, Failures, Successes }) { (t.IsChecked, t.Margin, t.Padding, t.MinWidth) = (true, new(0, 0, 6, 0), new(10, 3, 10, 3), 110); t.Click += (_, _) => _shown.Refresh(); bar.Children.Add(t); }

        List.View = Columns(("Device", nameof(CompareRow.Address), 80), ("Name", nameof(CompareRow.Name), 230), ("Product", nameof(CompareRow.Product), 230), ("Result", nameof(CompareRow.State), 260), ("Program State", nameof(CompareRow.Changes), 130));
        var ink = new Style(typeof(ListViewItem), TryFindResource(typeof(ListViewItem)) as Style);
        ink.Setters.Add(new Setter(Named.TextProperty, new Binding(nameof(CompareRow.Ink))));
        List.ItemContainerStyle = ink;
        _lines.View = Columns(("", nameof(CompareLine.Of), 270), ("What", nameof(CompareLine.What), 220), ("In the Project", nameof(CompareLine.Wanted), 210), ("In the Device", nameof(CompareLine.Got), 210));
        List.SelectionChanged += (_, _) => ShowLines();

        var bottom = new DockPanel { Margin = new(0, 8, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { PrintButton, Update, CloseButton }) { (b.MinWidth, b.Margin) = (90, new(8, 0, 0, 0)); buttons.Children.Add(b); }
        CloseButton.IsCancel = true;
        CloseButton.Click += (_, _) => Close();
        PrintButton.Click += (_, _) => { try { _word.Text = Printing.Print("Compared devices", Document); } catch (Exception e) when (Printing.IsTrouble(e)) { _word.Text = e.Message; } };
        Update.Click += (_, _) => UpdateStates();
        Update.ToolTip = "Notes in the project for the devices in the list what they have, as far as the column “Program State” tells it. This cannot be taken back.";
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_word);

        var middle = new Grid();
        middle.RowDefinitions.Add(new() { Height = new(3, GridUnitType.Star), MinHeight = 90 });
        middle.RowDefinitions.Add(new() { Height = GridLength.Auto });
        middle.RowDefinitions.Add(new() { Height = new(2, GridUnitType.Star), MinHeight = 90 });
        var splitter = new Splitter { IsAcross = true, Height = 8, Background = Brushes.Transparent };
        Grid.SetRow(splitter, 1);
        var details = new DockPanel();
        DockPanel.SetDock(_note, Dock.Top);
        details.Children.Add(_note);
        details.Children.Add(_lines);
        Grid.SetRow(details, 2);
        foreach (UIElement e in new UIElement[] { List, splitter, details }) middle.Children.Add(e);

        var all = new DockPanel { Margin = new(12) };
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        foreach (UIElement e in new UIElement[] { bar, bottom, middle }) all.Children.Add(e);
        Content = all;
        Count();
        if (Rows.Count > 0) List.SelectedIndex = 0;
        // The project may have been edited or loaded from in the meantime.
        Activated += (_, _) => Renew();
    }

    internal ObservableCollection<CompareRow> Rows { get; } = [];
    internal ListView List { get; } = new() { SelectionMode = SelectionMode.Single };
    internal ToggleButton Differences { get; } = new();
    internal ToggleButton Warnings { get; } = new() { ToolTip = "Only parameters are different, and the manufacturer does not say that these can be compared: some devices change their parameters themselves." };
    internal ToggleButton Failures { get; } = new() { ToolTip = "Devices that were not found or could not be read" };
    internal ToggleButton Successes { get; } = new();
    internal Button PrintButton { get; } = new PushButton { Content = "_Print…" };
    internal Button Update { get; } = new PushButton { Content = "_Update Programming State" };
    internal Button CloseButton { get; } = new PushButton { Content = "_Close" };
    /// <summary>Raised when the states in the project have changed.</summary>
    public event Action? Updated;
    internal string Word => _word.Text;

    private static GridView Columns(params (string Head, string Path, double Width)[] all)
    {
        var view = new GridView();
        foreach (var (head, path, width) in all) view.Columns.Add(new GridViewColumn { Header = head, Width = Looks.Grow(width), DisplayMemberBinding = new Binding(path) });
        return view;
    }

    private bool IsShown(CompareRow r) => (r.Result?.Match switch { DeviceMatch.Same => Successes, DeviceMatch.Different => Differences, DeviceMatch.Doubtful => Warnings, DeviceMatch.Missing or DeviceMatch.Failed => Failures, _ => null })?.IsChecked != false;

    private IEnumerable<CompareRow> Shown => Rows.Where(IsShown);

    private void Count()
    {
        int Of(params DeviceMatch[] some) => Rows.Count(r => r.Result is { } x && some.Contains(x.Match));
        static string Some(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        Differences.Content = Some(Of(DeviceMatch.Different), "Difference", "Differences");
        Warnings.Content = Some(Of(DeviceMatch.Doubtful), "Warning", "Warnings");
        Failures.Content = Some(Of(DeviceMatch.Missing, DeviceMatch.Failed), "Error", "Errors");
        Successes.Content = $"{Of(DeviceMatch.Same)} Success";
        var open = Rows.Count(r => r.Result == null);
        _word.Text = open > 0 ? $"{Rows.Count - open} of {Rows.Count} compared" : "";
        Update.IsEnabled = Rows.Any(r => r.Changes.Length > 0);
        PrintButton.IsEnabled = Rows.Any(r => r.Result != null);
    }

    /// <summary>Tells how far it is with a device.</summary>
    public void Tell(Device device, string state) { if (Rows.FirstOrDefault(r => r.Device == device) is { Result: null } row) row.Show(state); }

    /// <summary>It is over with a device. When nothing has come out, this is why.</summary>
    public void End(Device device, string why)
    {
        if (Rows.FirstOrDefault(r => r.Device == device) is { Result: null }) Show(device, DeviceComparison.Failed(device.Workspace().File, device.Element(), why));
    }

    public void Show(Device device, DeviceComparison result)
    {
        if (Rows.FirstOrDefault(r => r.Device == device) is not { } row) return;
        row.Show(result);
        _shown.Refresh();
        // The first one that is not well is what the user wants to see.
        if (List.SelectedItem is not CompareRow { Result.Match: not DeviceMatch.Same } && result.Match != DeviceMatch.Same) List.SelectedItem = row;
        Count();
        ShowLines();
    }

    internal void Renew()
    {
        foreach (var r in Rows) r.Renew();
        Count();
    }

    private void ShowLines()
    {
        var row = List.SelectedItem as CompareRow;
        _lines.ItemsSource = row?.Lines;
        _lines.Visibility = row?.Lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _note.Text = row == null ? "" : $"{row.Address} {row.Name}".TrimEnd() + row.Result?.Match switch
        {
            null => "",
            DeviceMatch.Same => " has what the project has.",
            DeviceMatch.Doubtful => ": other parameters. The manufacturer does not say that this program can be compared, so the device may have changed them itself.",
            DeviceMatch.Missing => ": nobody has answered at this address.",
            DeviceMatch.Failed => $": {row.Result!.Error}",
            _ => " is different:",
        };
    }

    private void UpdateStates()
    {
        var wanted = Shown.Where(r => r.Changes.Length > 0).ToList();
        var old = wanted.Count(r => !r.Result!.IsCurrent);
        var done = wanted.Count(r => r.Result!.Note());
        Renew();
        _word.Text = $"{(done == 1 ? "1 device is" : $"{done} devices are")} noted in the project now.{(old > 0 ? $" {old} changed since then: compare them again." : "")}";
        if (done > 0) Updated?.Invoke();
    }

    internal FlowDocument Document(Size page)
    {
        var sheets = new Sheets(page);
        sheets.Head("Compared devices", 0);
        sheets.Text($"{Differences.Content}, {Warnings.Content}, {Failures.Content}, {Successes.Content}");
        foreach (var r in Shown.Where(r => r.Result != null))
        {
            sheets.Head($"{r.Address} {r.Name}", 2);
            sheets.Text(r.State + (r.Changes.Length > 0 ? $" ({r.Changes})" : ""));
            if (r.Lines.Count > 0) sheets.Table([1.4, 1, 1, 1], ["", "What", "In the project", "In the device"], r.Lines.Select(l => new[] { l.Of, l.What, l.Wanted, l.Got }));
        }
        return sheets.Document;
    }
}
