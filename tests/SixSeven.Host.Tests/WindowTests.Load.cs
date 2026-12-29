using System.Windows;
using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.PlugIn;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Bus.Tests;

namespace SixSeven.Host.Tests;

// Loading devices from the window.
public sealed partial class WindowTests
{
    private Device Second => _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.Address == 2);
    private string Jobs => string.Join("\n", _window.Jobs.Lines.Select(l => $"{l.Address} {l.Name} | {l.What} | {l.Percent} | {l.State}"));
    // Programming mode is asked for three seconds at a time.
    private void UntilOver(int count) => Until(() => _window.Jobs.Lines.Count(l => l.IsOver) == count, 3000);

    [Fact]
    public void Nothing_is_loaded_while_somebody_else_works_with_devices() => WithBus((bus, at) =>
    {
        bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8));
        Select("1.1.2");
        // An agent, for example, that works in the same session.
        using (_window.Bus.Begin(BusDeed.Load, "Download 1.1.5").GetAwaiter().GetResult())
        {
            Menu("Download", "Download Applica_tion");
            UntilOver(1);
            Assert.Contains(": Download 1.1.5. Wait until", Jobs);
            Assert.Empty(bus.Changes);
        }
        Menu("Download", "Download Applica_tion");
        UntilOver(2);
        Assert.Equal("Loaded", _window.Jobs.Lines[1].State);
        // And it gives them back.
        Assert.Null(_window.Bus.Work);
    });

    [Fact]
    public void Devices_are_loaded() => WithBus((bus, at) =>
    {
        // There is nothing to load yet, and then no connection is needed to see why.
        bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8));
        Select("1.1.2");
        Menu("Download", "Download Applica_tion");
        UntilOver(1);
        Assert.Equal("1.1.2 Two channels | Download application | 100 | Loaded", Jobs);
        Settle();
        // The sidebar tells how it ended. The table is as it was, and the whole list has a panel.
        Assert.True(_window.TablePage.IsSelected && _window.SidebarOperations.IsVisible);
        Assert.Equal("History (1)", _window.SidebarOperations.HistoryButton.Content);
        Assert.Equal("Loaded", ((JobLine)Assert.Single(_window.SidebarOperations.Cards.Items)!).State);
        Assert.Empty(_window.WorkPanels);
        Menu("View", "Pending O_perations");
        Assert.Contains("1 finished", Text);
        Page("Properties");
        Assert.Contains("address, application, parameters, group addresses", Text);
        Assert.Equal("0001", Convert.ToHexString(bus.Devices[2].Loaded(1, 2)));
        Assert.Equal((true, true, true), (Second.ApplicationProgramLoaded, Second.ParametersLoaded, Second.CommunicationPartLoaded));

        // What is different is told with the names of the parameters.
        _window.Model!.File.Configuration(Second.Xml)!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", "9")]);
        Settle();
        Menu("Download", "_Compare Device");
        UntilOver(2);
        var found = Application.Current.Windows.OfType<CompareWindow>().Single();
        Settle();
        Assert.Equal("1 difference: parameters?", found.Rows.Single().State);
        Assert.Equal([new("Parameters", "Delay", "9", "5")], found.Rows.Single().Lines);
        // The project knows already that they are not loaded.
        Assert.Equal("", found.Rows.Single().Changes);
        found.Close();

        // The key of the usual download: this device has its address, so it gets only what has changed.
        Select("1.1.2");
        _window.Tree.Focus();
        // For one device of which there is nothing to say nothing is asked.
        Assert.Equal("", Answer(false, () => { Press('D', true); UntilOver(3); }));
        Assert.Equal("Download partial", _window.Jobs.Lines[2].What);
        Assert.Equal("Parameters loaded", _window.Jobs.Lines[2].State);
        Assert.Equal(9, bus.Devices[2].Loaded(4, 2)[1]);
        Assert.True(Second.ParametersLoaded);

        // It fails for one that is not there, and the next is done all the same.
        bus.Devices.RemoveAt(0);
        Select("1.1  ");
        Assert.Contains("2 devices, 1.1.1 – 1.1.2", Answer(true, () => { Menu("Download", "Download _Group Addresses"); UntilOver(5); }));
        Assert.Contains("1.1.1 Switch 2-fold | Download group addresses | 0 | 1.1.1 does not respond", Jobs);
        Assert.Equal("Group addresses loaded", _window.Jobs.Lines[4].State);
        Click("C_lear");
        Assert.Empty(_window.Jobs.Lines);
    });

    private const string Untried = "Loading of KNX Data Secure devices was tested with virtual devices only.", Written = "1.1.2 Two channels: the project data will be written and the device restarted.";

    /// <summary>The project has a key for the device, or none any more.</summary>
    private void Secure(Device device, bool isSo) => _window.Model!.File.History.Quietly(() =>
    {
        var ns = _window.Model.File.Ns;
        if (isSo) device.Xml.Add(new System.Xml.Linq.XElement(ns + "Security", new System.Xml.Linq.XAttribute("ToolKey", Convert.ToBase64String(new byte[16]))));
        else device.Xml.Element(ns + "Security")?.Remove();
    });

    /// <summary>The user is told the same as an agent.</summary>
    [Fact]
    public void What_was_never_tried_is_told_before_the_download_of_one_device() => WithBus((bus, at) =>
    {
        var two = new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8);
        bus.Devices.Add(two);
        Secure(Second, true);
        Select("1.1.2");
        lock (bus.All) bus.All.Clear();
        foreach (var way in new[] { "Download Applica_tion", "Download _Group Addresses", "Download _All" })
            Assert.Equal($"{Written}\n\n{Untried}", Answer(false, () => Menu("Download", way)));
        Assert.Equal($"{Written}\n\n{Untried}", Answer(false, () => Click(_window.DownloadQuick)));
        // All that comes from the project. Without a yes nothing is sent, and nothing begins.
        Assert.Empty(bus.Said);
        Assert.Empty(_window.Jobs.Lines);

        // A usual device was loaded in the lab in every way, so its download begins at once, as in ETS.
        Secure(Second, false);
        Assert.Equal("", Answer(false, () => { Menu("Download", "Download Applica_tion"); UntilOver(1); }));
        Assert.Equal("Loaded", _window.Jobs.Lines[0].State);
        Assert.Equal("", Answer(false, () => { Menu("Download", "Download _Group Addresses"); UntilOver(2); }));
        (two.IsProgramming, bus.Devices[0].IsProgramming) = (true, false);
        Assert.Equal("", Answer(false, () => { Menu("Download", "Download _Individual Address"); UntilOver(3); }));
        Assert.DoesNotContain(_window.Jobs.Lines, l => l.IsFailed);
    });

    /// <summary>Nobody can tell from the outside which of the two is there, so the user has to know of it.</summary>
    [Fact]
    public void A_second_device_with_the_same_address_is_told_before_a_download() => WithBus((bus, at) =>
    {
        const string twin = "Another device of the project has the same address.";
        bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8));
        Select("1.1.2");
        Assert.Equal("", Answer(false, () => { Menu("Download", "Download Applica_tion"); UntilOver(1); }));
        Assert.Equal("", Answer(false, () => { Menu("Download", "Download _Group Addresses"); UntilOver(2); }));
        // Such a project comes from somewhere else. Here nobody can give an address twice.
        var (own, other) = (Second, _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.IndividualAddressString == "1.1.1"));
        _window.Model.File.History.Quietly(() => other.Xml.SetAttributeValue("Address", "2"));
        lock (bus.All) bus.All.Clear();
        Assert.Equal($"{Written}\n\n{twin}", Answer(false, () => Menu("Download", "Download _Group Addresses")));
        // The serial number came with the download. Without it nothing tells the two apart.
        _window.Model.File.History.Quietly(() => own.Xml.SetAttributeValue("SerialNumber", null));
        Assert.Equal($"{Written}\n\n{twin} The device that responds will be loaded.", Answer(false, () => Menu("Download", "Download _Group Addresses")));
        foreach (var way in new[] { "_Unload Application…", "Unload Application a_nd Address…" })
            Assert.EndsWith($"\n\n{twin} The device that responds will be unloaded.", Answer(false, () => Menu("Download", way)), StringComparison.Ordinal);
        Assert.Empty(bus.Said);
        Assert.Equal(2, _window.Jobs.Lines.Count);
    });

    [Fact]
    public void Of_several_devices_is_told_which_ones_were_never_tried() => WithBus((bus, at) =>
    {
        bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8));
        const string both = "2 devices, 1.1.1 – 1.1.2: the project data will be written and the devices restarted.";
        var first = _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.Address == 1);
        Secure(first, true);
        Secure(Second, true);
        Select("1.1  ");
        Assert.Equal($"{both}\n\n{Untried}", Answer(false, () => Menu("Download", "Download Applica_tion")));
        Secure(first, false);
        Assert.Equal($"{both}\n\n1.1.2: {Untried}", Answer(false, () => Menu("Download", "Download Applica_tion")));
        // There is one question for several, also when there is nothing to say.
        Secure(Second, false);
        Assert.Equal(both, Answer(false, () => Menu("Download", "Download Applica_tion")));
        Assert.Empty(_window.Jobs.Lines);
    });

    /// <summary>Another download that ends meanwhile, and others in a session, change the project all the time.</summary>
    [Fact]
    public void A_change_of_the_project_asks_again_only_when_it_is_about_the_download() => WithBus((bus, at) =>
    {
        bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8));
        var second = Second;
        Select("1.1  ");
        Assert.Single(Answer(_ => { second.Description = "Changed"; return true; }, () => { Menu("Download", "Download _Group Addresses"); UntilOver(2); }));

        // Somebody gives a device another address, in the project and on the bus.
        Select("1.1  ");
        var asked = Answer(_ => { if (second.Address == 2) { Workbench.SetAddress(second, "1.1.3"); bus.Devices[2] = new VirtualDevice(0x1103).Empty(0, 0xFA, 5, 6, 7, 8); } return true; }, () => { Menu("Download", "Download _Group Addresses"); UntilOver(4); });
        const string both = "2 devices, 1.1.1 – 1.1.2: the project data will be written and the devices restarted.";
        Assert.Equal([both, both.Replace("1.1.2", "1.1.3", StringComparison.Ordinal)], asked);
        Assert.Equal("1.1.3", _window.Jobs.Lines[3].Address);
    });

    [Fact]
    public void A_master_reset_takes_all_out_of_a_device_and_the_project_knows_it() => WithBus((bus, at) =>
    {
        var two = new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8);
        bus.Devices.Add(two);
        Select("1.1.2");
        Menu("Download", "Download Applica_tion");
        UntilOver(1);
        (bool, bool, bool, bool) Loaded() => (Second.IndividualAddressLoaded, Second.ApplicationProgramLoaded, Second.ParametersLoaded, Second.CommunicationPartLoaded);
        Assert.Equal((true, true, true, true), Loaded());

        // Without a yes nothing is sent.
        Assert.Contains("1.1.2 Two channels: reset to the ex-factory state.", Answer(false, () => Menu("Download", "Master R_eset…")));
        Assert.Equal((0, 0), two.LastReset);
        Answer(true, () => { Menu("Download", "Master R_eset…"); UntilOver(2); });
        // A factory reset. 1 would only start it again.
        Assert.Equal((2, 0), two.LastReset);
        Assert.Equal("Reset to the ex-factory state, takes up to 5 s", _window.Jobs.Lines[1].State);
        Assert.Equal((false, false, false, false), Loaded());

        // So the usual download is a whole one, with the address.
        Select("1.1.2");
        two.IsProgramming = true;
        bus.Devices[0].IsProgramming = false;
        Click(_window.DownloadQuick);
        UntilOver(3);
        Assert.Equal(("Download all", "Loaded"), (_window.Jobs.Lines[2].What, _window.Jobs.Lines[2].State));
        Assert.Equal((true, true, true, true), Loaded());

        // The interface that the program itself uses is left alone.
        var second = Second;
        second.Address = (byte)_window.Bus.Info.Address;
        Settle();
        Select(second.IndividualAddressString);
        Answer(true, () => { Menu("Download", "Master R_eset…"); UntilOver(4); });
        Assert.Contains("is the address of the interface and cannot be reset", _window.Jobs.Lines[3].State);
    });

    /// <summary>The program may be connected to another building, where other devices have the addresses of the project.</summary>
    [Fact]
    public void Another_device_than_that_of_the_project_is_reset_only_after_a_second_question() => WithBus((bus, at) =>
    {
        var other = new VirtualDevice(0x1102) { Mask = 0x0012 }.Empty(0, 0x01, 9, 9, 9, 9);
        bus.Devices.Add(other);
        // The number of 1.1.1 is that of the device, and the one of 1.1.2 is not.
        var devices = _window.Model!.Project.DefaultInstallation.AllDevices.Of<Device>().ToList();
        devices.Single(d => d.Address == 1).Xml.SetAttributeValue("SerialNumber", Convert.ToBase64String([0, 0xFA, 1, 2, 3, 4]));
        Second.Xml.SetAttributeValue("SerialNumber", Convert.ToBase64String([0, 0xFA, 5, 6, 7, 8]));
        const string differences = "1.1.2 Two channels: mask version 0012 instead of 07B0; serial number 0001:09090909 instead of 00FA:05060708.";
        void Reset(int count) { count += _window.Jobs.Lines.Count; Menu("Download", "Master R_eset…"); UntilOver(count); }
        string Ends(int count) => string.Join(" | ", _window.Jobs.Lines.TakeLast(count).Select(l => $"{l.Address} {l.State}"));

        Select("1.1.2");
        var asked = Answer(text => !text.Contains("another installation"), () => Reset(1));
        Assert.Equal(2, asked.Count);
        Assert.Equal($"The device does not match the project.\n{differences}\n\nIt may belong to another installation. Reset it anyway?", asked[1]);
        Assert.Equal((0, "1.1.2 Stopped"), (other.LastReset.What, Ends(1)));

        // For several devices there is one question, before anything is done with the first of them.
        Select("1.1  ");
        asked = Answer(text => !text.Contains("another installation"), () => Reset(2));
        Assert.Equal($"1 of 2 devices do not match the project.\n{differences}\n\nThey may belong to another installation. Reset all 2 devices anyway? Cancel resets none of them.", asked[1]);
        Assert.Equal((2, 0, 0, "1.1.1 Stopped | 1.1.2 Not started"), (asked.Count, bus.Devices[0].LastReset.What, other.LastReset.What, Ends(2)));

        // It is still possible, for somebody may want just that.
        asked = Answer(_ => true, () => Reset(2));
        Assert.Equal((2, 2, 2), (asked.Count, bus.Devices[0].LastReset.What, other.LastReset.What));
        Assert.Equal(2, _window.Jobs.Lines.Count(l => l.State.StartsWith("Reset to the ex-factory state", StringComparison.Ordinal)));
    });

    /// <summary>The first of a round asks for the others too. When it is stopped before that, the next one does it.</summary>
    [Fact]
    public void Another_device_is_asked_about_also_when_the_first_one_is_stopped() => WithBus((bus, at) =>
    {
        var other = new VirtualDevice(0x1102) { Mask = 0x0012 };
        // The last one keeps it waiting.
        var last = new VirtualDevice(0x1103) { IsMute = true };
        bus.Devices.AddRange([other, last]);
        var third = new System.Xml.Linq.XElement(Second.Xml);
        third.SetAttributeValue("Id", "P-0001-0_DI-103");
        third.SetAttributeValue("Address", 3);
        Second.Xml.AddAfterSelf(third);
        Settle();
        Select("1.1  ");
        var asked = Answer(text => !text.Contains("another installation"), () =>
        {
            Menu("Download", "Master R_eset…");
            Until(() => _window.Jobs.Lines[0].State == "Identifying 1.1.3…");
            _window.Jobs.Stop!(_window.Jobs.Lines[0]);
            UntilOver(3);
        });
        Assert.StartsWith("1 of 2 devices do not match the project.\n1.1.2 Two channels: mask version 0012 instead of 07B0", asked[1]);
        Assert.Equal(["Stopped", "Stopped", "Not started"], _window.Jobs.Lines.Select(l => l.State));
        Assert.Equal((0, 0, 0), (bus.Devices[0].LastReset.What, other.LastReset.What, last.LastReset.What));
    });

    /// <summary>One that does not answer does not keep the others from it.</summary>
    [Fact]
    public void Devices_that_are_those_of_the_project_are_reset_after_one_question() => WithBus((bus, at) =>
    {
        // It tells no number, and the project does not know it either.
        var two = new VirtualDevice(0x1102);
        bus.Devices.Add(two);
        bus.Devices.RemoveAt(0);
        Select("1.1  ");
        Assert.Contains("2 devices, 1.1.1 – 1.1.2: reset to the ex-factory state.", Assert.Single(Answer(_ => true, () => { Menu("Download", "Master R_eset…"); UntilOver(2); })));
        Assert.Contains("1.1.1 does not respond", _window.Jobs.Lines[0].State);
        Assert.Equal((2, "Reset to the ex-factory state, takes up to 5 s"), (two.LastReset.What, _window.Jobs.Lines[1].State));
    });

    /// <summary>The project has a key for it that was not loaded yet, and it answers only without one.</summary>
    [Theory]
    [InlineData("Edit", "Device I_nfo", "Finished", 0)]
    [InlineData("Download", "_Restart Device", "Device restarted", 1)]
    [InlineData("Download", "Master R_eset…", "Reset to the ex-factory state, takes up to 5 s", 1)]
    public void A_device_that_has_not_got_its_key_yet_is_reached_without_it(string menu, string item, string end, int restarts) => WithBus((bus, at) =>
    {
        _window.Bus.Security.SetToolKey(0x1101, new byte[16]);
        Select("1.1.1");
        Answer(true, () => { Menu(menu, item); UntilOver(1); });
        Assert.Equal((end, restarts), (_window.Jobs.Lines[0].State, bus.Devices[0].Restarts));
    });

    /// <summary>The device keeps what it was loaded with, and the project has something else again.</summary>
    [Fact]
    public void Taking_back_what_was_loaded_asks_for_a_download() => WithBus((bus, at) =>
    {
        var device = new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8);
        bus.Devices.Add(device);
        var file = _window.Model!.File;
        void Load(char key, int count) { Select("1.1.2"); _window.Tree.Focus(); Press(key, true); UntilOver(count); Settle(); }
        Select("1.1.2");
        Menu("Download", "Download Applica_tion");
        UntilOver(1);
        file.History.Do("Parameter", () => file.Configuration(Second.Xml)!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", "9")]));
        Settle();
        Load('D', 2);
        Assert.Equal((9, false), (device.Loaded(4, 2)[1], ProjectTree.NeedsDownload(Second)));

        Press('Z', true);
        Settle();
        Assert.Equal((9, true, false), (device.Loaded(4, 2)[1], ProjectTree.NeedsDownload(Second), Second.ParametersLoaded));
        Load('D', 3);
        // The first change of a parameter has brought the tree of the group objects into the project, so they count as changed too.
        Assert.Equal("Parameters and group addresses loaded", _window.Jobs.Lines[2].State);
        Assert.Equal((5, false), (device.Loaded(4, 2)[1], ProjectTree.NeedsDownload(Second)));
        // Now the device has what the project has.
        Load('D', 4);
        Assert.Equal("Nothing has changed since the last download", _window.Jobs.Lines[3].State);
    });

    /// <summary>The key may be in another project, or on a piece of paper.</summary>
    [Fact]
    public void The_key_of_a_closed_device_is_asked_for() => WithBus((bus, at) =>
    {
        bus.Devices.Add(new VirtualDevice(0x1102) { Key = 0x11223344, LastLevel = 3 }.Empty(0, 0xFA, 5, 6, 7, 8));
        Select("1.1.2");
        void Load(int count, Action<FormWindow> answer) => InWindow(() => { Menu("Download", "Download Applica_tion"); UntilOver(count); }, answer);
        void Enter(string key) { Press('A', true); Type(key); Press(EnterKey); Settle(); }

        Load(1, w => { Assert.Contains("1.1.2 is protected with a BCU key", Text); CaptureDemo(w, "bcu-key"); Click("Cancel"); });
        Assert.Equal((true, "1.1.2 is protected with a BCU key that is not in the project."), (_window.Jobs.Lines[0].IsFailed, _window.Jobs.Lines[0].State));
        Assert.Empty(bus.Changes);

        Load(2, _ =>
        {
            Enter("1234567");
            Assert.Contains("1234567 is not a valid BCU key", Text);
            Enter("11223344");
        });
        Assert.Equal("Loaded", _window.Jobs.Lines[1].State);
        // It is known now, as long as the project is open.
        Menu("Download", "Download Applica_tion");
        UntilOver(3);
        Assert.Equal("Loaded", _window.Jobs.Lines[2].State);

        // The next project may be of another house. Nothing is tried there that was typed for this one.
        Portable.Windows.HiddenHost.Answer = _ => 7;
        try { Assert.True(_window.CloseProject()); Settle(); }
        finally { Portable.Windows.HiddenHost.Answer = null; }
        Open();
        Select("1.1.2");
        Load(1, _ => { Assert.Contains("1.1.2 is protected with a BCU key", Text); Click("Cancel"); });
        Assert.Equal("1.1.2 is protected with a BCU key that is not in the project.", _window.Jobs.Lines[0].State);
    });

    [Fact]
    public void Loading_can_be_stopped() => WithBus((bus, at) =>
    {
        bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8));
        Select("1.1.2");
        Answer(true, () => { Menu("Download", "Download Applica_tion"); UntilOver(1); });
        Assert.True(Second.ApplicationProgramLoaded);
        // It waits for somebody who presses the button, and the other waits for this.
        bus.Devices[0].IsProgramming = false;
        Menu("View", "Pending O_perations");
        Menu("Download", "Download _Individual Address");
        Menu("Download", "Download Applica_tion");
        Until(() => Jobs.Contains("Press the programming button of device 1.1.2", StringComparison.Ordinal));
        Assert.Contains("1.1.2 Two channels | Download application | 0 | Waiting", Jobs);
        Click("Stop _all");
        UntilOver(3);
        Assert.EndsWith("Download individual address | 0 | Stopped\n1.1.2 Two channels | Download application | 0 | Not started", Jobs);

        // The user wanted them to end. Nothing has failed.
        Assert.Equal("1 finished, 2 canceled", Assert.Single(_window.WorkPanels, p => p.Kind == "Pending Operations").Jobs!.About.Text);
        Assert.DoesNotContain(_window.Jobs.Lines, l => l.IsFailed);

        // The project is not closed in the middle without a question.
        Menu("Download", "Download _Individual Address");
        Until(() => _window.Jobs.Lines[^1].IsRunning);
        Assert.Equal("1.1.2: Download individual address is not finished. If it is canceled, the device may not work until the next download.", Answer(false, () => Assert.False(_window.CloseProject())));
        Until(() => _window.Jobs.Lines[^1].State.StartsWith("Press", StringComparison.Ordinal));
        Answer(true, () => Click("Stop"));
        UntilOver(4);
        Assert.True(Second.ApplicationProgramLoaded);
    });

    [Fact]
    public void The_download_button_gives_a_device_what_it_needs() => WithBus((bus, at) =>
    {
        // A device as it comes out of its box: it has another address, and its button is pressed.
        bus.Devices[0].IsProgramming = false;
        var fresh = new VirtualDevice(0x1103).Empty(0, 0xFA, 5, 6, 7, 8);
        fresh.IsProgramming = true;
        bus.Devices.Add(fresh);
        Select("1.1.2");
        Assert.False(Second.IndividualAddressLoaded);
        Assert.True(_window.DownloadQuick.IsEnabled);
        // It never got its address, so all of it is loaded.
        Click(_window.DownloadQuick);
        UntilOver(1);
        Assert.Equal("1.1.2 Two channels | Download all | 100 | Loaded", Jobs);
        Assert.Equal(0x1102, fresh.Address);
        Assert.True(Second.IndividualAddressLoaded);

        // From then on the button loads what has changed.
        _window.Model!.File.Configuration(Second.Xml)!.Set([new("M-00FA_A-0001-10-ABCD_P-2_R-2", "9")]);
        Settle();
        Select("1.1.2");
        Click(_window.DownloadQuick);
        UntilOver(2);
        Assert.Equal("Download partial", _window.Jobs.Lines[1].What);
        Assert.Equal("Parameters loaded", _window.Jobs.Lines[1].State);

        // How they ended stands in the sidebar. The menu splits the window for a panel with the same list.
        Assert.True(_window.SidebarOperations.IsVisible);
        Assert.Equal("Parameters loaded", ((JobLine)_window.SidebarOperations.Cards.Items[0]).State);
        Assert.Empty(_window.WorkPanels);
        Assert.True(_window.TablePage.IsSelected);
        Menu("View", "Pending O_perations");
        var list = Assert.Single(_window.WorkPanels).Jobs!;
        Assert.True(list.IsVisible);
        Assert.True(_window.Table.IsVisible);
        Assert.Equal(2, list.Jobs.Items.Count);
        Assert.Equal("2 finished", list.About.Text);
        Click(list.ClearButton);
        Assert.Empty(_window.Jobs.Lines);
        Assert.Equal("No operations", list.About.Text);
        Click(_window.TablePage);

        // The arrow beside it has the whole list, with the keys that other KNX tools have.
        Click(_window.DownloadList);
        Settle(300);
        Assert.Contains("Download _All", Text);
        Assert.Contains("Ctrl+Shift+L", Text);
        Assert.Contains("_Unload Application…", Text);
        Press(27);
    });

    /// <summary>An app may have a device that nobody can touch. It hears of the button also when the user has begun the download.</summary>
    [Fact]
    public void Apps_hear_whose_programming_button_is_wanted() => WithBus((bus, at) =>
    {
        bus.Devices[0].IsProgramming = false;
        var (events, wanted) = (new List<string>(), new List<string>());
        _window.Model!.ButtonWanted += d => wanted.Add(d?.IndividualAddressString ?? "none");
        _window.Model.Project.OnOnlineOperationsEvent += (sender, e) => { Assert.Same(sender, e.Device); events.Add($"{e.GetType().Name} {e.OperationType} {e.Device.IndividualAddressString} {(e.BusConnectionInfo.Length > 0 ? "on a connection" : "")}"); };
        Select("1.1.2");
        Menu("Download", "Download _Individual Address");
        Until(() => events.Count > 0);
        Assert.Equal(["OnlineOperationProgModeEventArgs LoadDevice 1.1.2 on a connection"], events);
        Assert.Equal(["1.1.2"], wanted);
        Assert.True(_window.Jobs.Lines[0].WaitsForButton);
        _window.Jobs.Stop!(_window.Jobs.Lines[0]);
        UntilOver(1);
        Assert.Single(events);
        // The SDK does not tell its apps that nobody waits any more. Our own app needs that, or its button stays pressed.
        Until(() => wanted.Count > 1);
        Assert.Equal(["1.1.2", "none"], wanted);
    });

    /// <summary>Apps load devices as the user does, and hear how it goes on.</summary>
    [Fact]
    public void Apps_load_devices() => WithBus((bus, at) =>
    {
        bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8));
        var (root, events) = (_window.Model!.Root, new List<string>());
        _window.Model.Project.OnOnlineOperationsEvent += (_, e) => events.Add(e is OnlineOperationStateChangedEventArgs s ? $"{s.OperationType} {s.State} {s.ErrorMessage}".TrimEnd() : "%");
        Assert.True(root.StartDownload(Second, LoadDeviceOptions.LoadApplicationProgram));
        Assert.True(root.StartOverwritingIndividualAddress(Second, 0x1107));
        Assert.True(root.StartUnload(Second, false));
        UntilOver(3);
        Assert.Contains("LoadDevice Waiting", events);
        Assert.Contains("LoadDevice Running", events);
        Assert.Equal(["LoadDevice Finished", "LoadDevice Failed Already in programming mode: 1.1.1. Turn programming mode off there first.", "UnloadDevice Finished"], events.Where(e => e.Contains("ed", StringComparison.Ordinal) && e.Contains(" F", StringComparison.Ordinal)));
        Assert.Contains("%", events);
        Assert.False(Second.ApplicationProgramLoaded);
    });
}
