using System.Windows.Documents;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus.Tests;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

/// <summary>What devices have otherwise than the project.</summary>
public sealed partial class WindowTests
{
    private CompareWindow Compare(string what)
    {
        foreach (var old in Application.Current.Windows.OfType<CompareWindow>().ToList()) old.Close();
        var before = _window.Jobs.Lines.Count;
        Select(what);
        Menu("Download", "_Compare Device");
        var w = Application.Current.Windows.OfType<CompareWindow>().Single();
        UntilOver(before + w.Rows.Count);
        Settle();
        return w;
    }

    /// <summary>Whoever stops it hears nothing of the devices that are left. That is no error of theirs.</summary>
    [Fact]
    public void Devices_that_were_not_compared_are_no_errors() => WithBus((bus, at) =>
    {
        // This one waits for somebody who presses the button, and the others wait for it.
        bus.Devices[0].IsProgramming = false;
        Select("1.1.2");
        Menu("Download", "Download _Individual Address");
        Until(() => Jobs.Contains("Press the programming button of device 1.1.2", StringComparison.Ordinal));
        Select("1.1  ");
        Menu("Download", "_Compare Device");
        var w = Application.Current.Windows.OfType<CompareWindow>().Single();
        _window.Jobs.StopThemAll();
        UntilOver(3);
        Settle();
        Assert.Equal(["Not started", "Not started"], w.Rows.Select(r => r.State));
        Assert.Equal(("0 Errors", "0 of 2 compared"), (w.Failures.Content, w.Word));
        w.Close();

        // Nothing has finished and nothing has failed, but the list can be cleared.
        Menu("View", "Pending O_perations");
        var list = Assert.Single(_window.WorkPanels, p => p.Kind == "Pending Operations").Jobs!;
        Assert.Equal(("3 canceled", true), (list.About.Text, list.ClearButton.IsEnabled));
        Click(list.ClearButton);
        Assert.Empty(_window.Jobs.Lines);
    });

    [Fact]
    public void A_comparison_leaves_no_device_in_the_middle() => WithBus((bus, at) =>
    {
        // It acknowledges and does not answer, so there is time to ask.
        bus.Devices.Add(new VirtualDevice(0x1102) { IsMute = true });
        Menu("View", "Pending O_perations");
        Select("1.1.2");
        Menu("Download", "_Compare Device");
        Until(() => _window.Jobs.Lines is [{ IsRunning: true }]);
        Assert.Equal("1.1.2: Compare device is not finished.", Answer(false, () => Assert.False(_window.CloseProject())));
        Click("Stop _all");
        UntilOver(1);
    });

    [Fact]
    public void Compared_devices_are_in_one_window_and_their_states_can_be_noted() => WithBus((bus, at) =>
    {
        bus.Devices.RemoveAll(d => d.Address == 0x1101);
        bus.Devices.Add(new VirtualDevice(0x1102).Empty(0, 0xFA, 5, 6, 7, 8));
        Select("1.1.2");
        Answer(true, () => { Menu("Download", "Download Applica_tion"); UntilOver(1); });
        var m = _window.Model!;
        // Another link and another flag, which the project thinks are loaded.
        var second = Second.ActiveComObjectInstanceRefs.Of<ComObjectInstanceRef>().Single(o => o.Number == 2);
        Workbench.Link([second], [m.Project.DefaultInstallation.AllGroupAddresses.Of<GroupAddress>().Single(g => g.AddressString == "0/0/1")]);
        second.ReadFlag = true;
        m.Project.DefaultInstallation.AllDevices.Of<Device>().First().IndividualAddressLoaded = true;
        (Second.ParametersLoaded, Second.CommunicationPartLoaded) = (false, true);
        Settle();

        var w = Compare("1.1  ");
        CaptureDemo(w, "compare");
        Assert.Equal(["Device not found", "2 differences: group addresses"], w.Rows.Select(r => r.State));
        Assert.Equal(["-Adr", "+Par -Grp"], w.Rows.Select(r => r.Changes));
        Assert.Equal(["1 Difference", "0 Warnings", "1 Error", "0 Success"], new[] { w.Differences, w.Warnings, w.Failures, w.Successes }.Select(t => t.Content));
        w.List.SelectedItem = w.Rows[1];
        Settle();
        Assert.Equal([new("Object 2: Channel B – Switch too", "Group addresses", "0/0/2, 0/0/1", "0/0/2"), new("Object 2: Channel B – Switch too", "Flags", "CRW---", "C-W---")], w.Rows[1].Lines);
        Assert.Contains("0/0/2, 0/0/1", Text);
        var printed = w.Document(new(800, 1100));
        Assert.Contains("1.1.2 Two channels", new TextRange(printed.ContentStart, printed.ContentEnd).Text);

        // Only what is seen is noted.
        Click(w.Failures);
        Settle();
        Assert.Single(w.List.Items);
        var steps = m.File.History.Undoable.Count;
        Click(w.Update);
        Settle();
        Assert.Equal("1 device updated.", w.Word);
        Assert.Equal((true, false), (Second.ParametersLoaded, Second.CommunicationPartLoaded));
        Assert.True(m.Project.DefaultInstallation.AllDevices.Of<Device>().First().IndividualAddressLoaded);
        Assert.Equal(steps, m.File.History.Undoable.Count);
        Click(w.Failures);
        Click(w.Update);
        Assert.False(m.Project.DefaultInstallation.AllDevices.Of<Device>().First().IndividualAddressLoaded);
        Assert.False(w.Update.IsEnabled);

        // After an edit the result is an old one.
        w = Compare("1.1.2");
        Second.CommunicationPartLoaded = true;
        w.Renew();
        Assert.Equal("-Grp", w.Rows[0].Changes);
        Second.Name = "Edited";
        Settle();
        Click(w.Update);
        Settle();
        Assert.Contains("1 changed since the comparison", w.Word);
        w.Close();
    });
}
