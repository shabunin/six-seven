using System.Runtime.Loader;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

/// <summary>
/// One app that is open twice at the same time: in two projects, or in two windows for two devices of one project. And two apps that
/// each have a library of the same name. WPF looks for all of that by name, and each copy has to get what is its own.
/// </summary>
public sealed partial class WindowTests
{
    private const string Yellow = "#FFFFCC00", Blue = "#FF0066FF";

    /// <summary>A project with two gateways, 1.1.20 and 1.1.21.</summary>
    private string GatewayFile(string name) => ExampleFile(name, Sdk.Tests.GatewaySample.Zip());

    /// <summary>The panel of the gateway app for a device.</summary>
    private AppPage Gateway(string device, string name = "Gateway")
    {
        Select(device);
        var page = _window.Start(_window.Runtime.Packages.Single(p => p.Name == name))!;
        Settle();
        Assert.True(page.IsShown && page.UI != null, $"There is no panel for {device}:\n{Text}");
        return page;
    }

    private static string CopyOf(AppPage page) => $"copy {AssemblyLoadContext.GetLoadContext(page.App.App.GetType().Assembly)!.GetHashCode()}";

    /// <summary>Lets the panel make one of each part, and looks at where they come from.</summary>
    private void ShowsItsOwnParts(AppPage page, string lamp = Yellow)
    {
        Click(Below(page.UI!).OfType<TabItem>().Single(t => t.Header as string == "Parts"));
        Press("Show the parts");
        Settle(100);
        var parts = Assert.Single(Below(page.UI!).OfType<StackPanel>(), p => p.Name == "All");
        // The part, by its name or by what is written on it, and the mark that is seen there.
        var seen = parts.Children.Cast<FrameworkElement>().SelectMany(part => Below(part).Prepend(part).OfType<TextBlock>()
            .Where(t => t.Text.StartsWith("copy ", StringComparison.Ordinal)).Select(t => $"{(part.Name is { Length: > 0 } n ? n : part.Tag ?? part.GetType().Name)}: {t.Text}")).ToArray();
        var own = CopyOf(page);
        Assert.Equal([], seen.Where(s => !s.EndsWith(": " + own, StringComparison.Ordinal)).Select(s => s + ", but it should be " + own));
        Assert.Equal(["a class of the app 1", "a class of the second library 1", "an inner class of the app 1", "a value of an inner class 1", "a converter from a dictionary 1", "a style from a dictionary 1",
            "a property in the path of a binding 1", "Level 1", "a value that is written as text 1", "a text that a binding turns into a value 1", "Frame 2", "Things 6", "Text 2",
            "Address 1", "Sign 1", "Plain 3", "Page 2"], seen.CountBy(s => s[..s.IndexOf(": copy", StringComparison.Ordinal)]).Select(p => $"{p.Key} {p.Value}"));
        // Five pictures by the address in the markup, and three by one that a binding brings.
        Assert.Equal(Enumerable.Repeat(lamp, 8), Below(parts).OfType<Image>().Select(i => ColourOf(i.Source)));
    }

    private static string ColourOf(System.Windows.Media.ImageSource? picture)
    {
        if (picture is not BitmapSource bitmap) return "no picture";
        var one = new byte[4];
        new FormatConvertedBitmap(bitmap, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(new(8, 6, 1, 1), one, 4, 0);
        return System.Windows.Media.Color.FromArgb(one[3], one[2], one[1], one[0]).ToString();
    }

    [Fact]
    public void An_app_in_two_projects_has_each_part_of_a_panel_from_its_own_copy() => With(() =>
    {
        _window.Add(TestApps.PackGateway(_folder));
        Assert.True(_frame.Open(GatewayFile("Office")));
        Settle();
        var office = Gateway("1.1.20");
        Assert.True(_frame.Open(GatewayFile("Garage")));
        Settle();
        var garage = Gateway("1.1.21");
        Assert.NotEqual(CopyOf(office), CopyOf(garage));
        Assert.Contains("Gateway 1.1.21 in Garage", Text);
        ShowsItsOwnParts(garage);
        // This copy needs its second library only now, when the other has one of this name already.
        Click("Office");
        Settle();
        Assert.Contains("Gateway 1.1.20 in Office", Text);
        ShowsItsOwnParts(office);
        // And now the library of the other was the last to be loaded.
        Click("Garage");
        Settle();
        ShowsItsOwnParts(garage);
    });

    [Fact]
    public void An_app_for_two_devices_of_one_project_has_each_part_of_a_panel_from_its_own_copy() => With(() =>
    {
        _window.Add(TestApps.PackGateway(_folder));
        Assert.True(_frame.Open(GatewayFile("Office")));
        _window.NewWorkTab();
        Settle();
        var main = _frame;
        var beside = Pull(_window.Work[1]);
        try
        {
            var first = Gateway("1.1.20");
            _frame = beside;
            var second = Gateway("1.1.21");
            Assert.Same(main.Current.Model, beside.Current.Model);
            Assert.NotEqual(CopyOf(first), CopyOf(second));
            Assert.Contains("Gateway 1.1.21 in Office", Text);
            ShowsItsOwnParts(second);
            _frame = main;
            Assert.Contains("Gateway 1.1.20 in Office", Text);
            ShowsItsOwnParts(first);
            _frame = beside;
            ShowsItsOwnParts(second);
        }
        finally { _frame = main; beside.Close(); }
    });

    [Fact]
    public void Two_apps_that_each_have_a_library_of_the_same_name_get_their_own() => With(() =>
    {
        _window.Add(TestApps.PackGateway(_folder));
        _window.Add(TestApps.PackGateway(_folder, "other", "TEST-3", isOther: true));
        Assert.True(_frame.Open(GatewayFile("Office")));
        Settle();
        // One window has both, each in a tab of its own.
        var gateway = Gateway("1.1.20");
        ShowsItsOwnParts(gateway, Yellow);
        var other = Gateway("1.1.20", "Other gateway");
        ShowsItsOwnParts(other, Blue);
        gateway.Tab!.IsSelected = true;
        Settle();
        ShowsItsOwnParts(gateway, Yellow);
    });

    // ------------------------------------------------------------ what two copies have of their own, and what they share

    private static T In<T>(AppPage page, Func<T, bool> which) where T : FrameworkElement => Below(page.UI!).OfType<T>().Single(e => e.IsVisible && which(e));
    private void Push(AppPage page, string text) { Click(In<ButtonBase>(page, b => b.Content as string == text)); Settle(); }
    private void Turn(AppPage page, string tab) { Click(In<TabItem>(page, t => t.Header as string == tab)); Settle(); }

    /// <summary>Lets the app read its lamps from a file: number, kind, group and name.</summary>
    private void Import(AppPage page, params string[] lamps)
    {
        var file = Path.Combine(_folder, $"{Guid.NewGuid():N}.lamps");
        File.WriteAllLines(file, lamps);
        Turn(page, "Lamps");
        Portable.Windows.HiddenHost.Picker = _ => [file];
        try { Push(page, "Import…"); }
        finally { Portable.Windows.HiddenHost.Picker = null; }
        Assert.Contains($"{lamps.Length} lamps imported", Text);
    }

    private string Export(AppPage page)
    {
        var file = Path.Combine(_folder, $"{Guid.NewGuid():N}.lamps");
        Turn(page, "Lamps");
        Portable.Windows.HiddenHost.Picker = ask => ask.Save ? [file] : null;
        try { Push(page, "Export…"); }
        finally { Portable.Windows.HiddenHost.Picker = null; }
        return File.ReadAllText(file);
    }

    private void Name(AppPage page, string name)
    {
        Turn(page, "General");
        var box = In<TextBox>(page, b => b.Name == "NameBox");
        Write(box, name);
        Click(In<ButtonBase>(page, b => b.Content as string == "More"));
        Settle();
    }

    private static object? Setting(Model m, int gateway, string name) => GatewaySample.Gateway(m, gateway).ParameterInstanceRefs.FindByName(name).Value;
    /// <summary>What the app keeps in the project.</summary>
    private static string Kept(Model m) => string.Join(" | ", m.Project.AddinData.Of<AddinData>().Select(d => $"{d.AddinId} {d.Name}: {System.Text.Encoding.UTF8.GetString(d.Data).Replace('\n', ' ')}"));

    [Fact]
    public void An_app_in_two_projects_mixes_up_neither_values_nor_data_nor_files() => With(() =>
    {
        _window.Add(TestApps.PackGateway(_folder));
        Assert.True(_frame.Open(GatewayFile("Office")));
        Settle();
        var (office, inOffice) = (Gateway("1.1.20"), _window.Model!.Model);
        Assert.True(_frame.Open(GatewayFile("Garage")));
        Settle();
        // It is even a device with the same address.
        var (garage, inGarage) = (Gateway("1.1.20"), _window.Model!.Model);
        Name(garage, "Doors");
        Import(garage, "7;LED;2;Door", "8;LED;0;Wall");
        Click("Office");
        Settle();
        Turn(office, "Lamps");
        Assert.Contains("Not searched yet", Text);
        Assert.Equal("", Kept(inOffice));
        Import(office, "5;LED;1;Desk");
        Name(office, "Desks");
        Until(() => Convert.ToInt32(Setting(inOffice, 20, "lamps")) == 1 && Convert.ToInt32(Setting(inGarage, 20, "lamps")) == 2);
        Assert.Equal(("Desks", "Doors"), (Setting(inOffice, 20, "name"), Setting(inGarage, 20, "name")));
        Assert.Equal("TEST-2 lamps-1.1.20: 5;LED;1;Desk", Kept(inOffice));
        Assert.Equal("TEST-2 lamps-1.1.20: 7;LED;2;Door 8;LED;0;Wall", Kept(inGarage));
        Assert.Equal("5;LED;1;Desk", Export(office));
        // What was done in one project is taken back there only.
        while (_window.UndoItem.IsEnabled) { _window.Model!.Project.UndoManager.Undo(); Settle(); }
        Assert.Equal(("Gateway", "Doors"), (Setting(inOffice, 20, "name"), Setting(inGarage, 20, "name")));
        Click("Garage");
        Settle();
        Assert.Equal("7;LED;2;Door\n8;LED;0;Wall", Export(garage));
    });

    [Fact]
    public void An_app_for_two_devices_of_one_project_keeps_them_apart() => With(() =>
    {
        _window.Add(TestApps.PackGateway(_folder));
        Assert.True(_frame.Open(GatewayFile("Office")));
        _window.NewWorkTab();
        Settle();
        var main = _frame;
        var beside = Pull(_window.Work[1]);
        // One lies over the other.
        void To(MainWindow window) { (_frame = window).Activate(); Settle(); }
        try
        {
            To(main);
            var first = Gateway("1.1.20");
            To(beside);
            var second = Gateway("1.1.21");
            Name(second, "Hall");
            Import(second, "7;LED;2;Door", "8;LED;0;Wall");
            To(main);
            Turn(first, "Lamps");
            Assert.Contains("Not searched yet", Text);
            Import(first, "5;LED;1;Desk");
            var m = main.Current.Model!.Model;
            Until(() => Convert.ToInt32(Setting(m, 20, "lamps")) == 1 && Convert.ToInt32(Setting(m, 21, "lamps")) == 2);
            Assert.Equal(("Gateway", "Hall"), (Setting(m, 20, "name"), Setting(m, 21, "name")));
            Assert.Equal("TEST-2 lamps-1.1.21: 7;LED;2;Door 8;LED;0;Wall | TEST-2 lamps-1.1.20: 5;LED;1;Desk", Kept(m));
            Assert.Equal("5;LED;1;Desk", Export(first));
            To(beside);
            Assert.Equal("7;LED;2;Door\n8;LED;0;Wall", Export(second));
        }
        finally { _frame = main; beside.Close(); }
    });

    [Fact]
    public void A_copy_of_an_app_that_has_changed_no_settings_leaves_those_of_the_other() => With(() =>
    {
        _window.Add(TestApps.PackGateway(_folder));
        Assert.True(_frame.Open(GatewayFile("Office")));
        Settle();
        var office = Gateway("1.1.20");
        Assert.True(_frame.Open(GatewayFile("Garage")));
        Settle();
        var garage = Gateway("1.1.20");
        bool? IsShort(AppPage page) { Turn(page, "Lamps"); return In<CheckBox>(page, c => c.Content as string == "Short names").IsChecked; }
        Assert.False(IsShort(garage));
        Push(garage, "Short names");
        _window.Close(garage.Package);
        Settle();
        // The other copy goes on with what it has, and has nothing to say about the settings when it goes.
        Click("Office");
        Settle();
        Assert.False(IsShort(office));
        _window.Close(office.Package);
        Settle();
        office = Gateway("1.1.20");
        Assert.True(IsShort(office));
        // Now it is this one that changes them, and the last that has done so counts.
        Click("Garage");
        Settle();
        garage = Gateway("1.1.21");
        Assert.True(IsShort(garage));
        Push(garage, "Short names");
        _window.Close(garage.Package);
        Settle();
        Assert.False(IsShort(Gateway("1.1.21")));
    });

    [Fact]
    public void An_app_that_makes_mistakes_when_it_goes_is_closed_all_the_same() => With(() =>
    {
        _window.Add(TestApps.PackGateway(_folder));
        Assert.True(_frame.Open(GatewayFile("Office")));
        Settle();
        for (var times = 0; times < 2; times++)
        {
            var page = Gateway("1.1.20");
            Turn(page, "Service");
            Push(page, "Fail at the end");
            if (times == 0) _window.Close(page.Package);
            else
            {
                Assert.True(_frame.Open(GatewayFile("Garage")));
                Settle();
                Assert.True(_frame.CloseTab(_frame.Tabs.Single(t => t.Model?.Project.Name == "Office")));
            }
            Settle();
            Assert.False(page.IsOpen);
            Assert.Equal((times + 1, times + 1), (Logged.Count(l => l.Contains("The page could not go.", StringComparison.Ordinal)), Logged.Count(l => l.Contains("The app could not end.", StringComparison.Ordinal))));
        }
        Assert.Equal("Garage", Assert.Single(_frame.Tabs).Model!.Project.Name);
    });
}
