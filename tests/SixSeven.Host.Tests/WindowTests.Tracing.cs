using System.Windows.Controls;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

/// <summary>The panel with the log of the project.</summary>
public sealed partial class WindowTests
{
    [Fact]
    public void The_log_of_a_project_has_a_panel() => With(() =>
    {
        var m = Open();
        var panel = _window.OpenPanel("Project Tracing", Dock.Bottom);
        var view = panel.Tracing!;
        Settle();
        Assert.Equal(0, view.Level.SelectedIndex);
        Assert.False(view.ExportButton.IsEnabled);
        view.Level.SelectedIndex = 2;
        var d = m.Project.DefaultInstallation.AllDevices.Of<Device>().First();
        m.Edit("Rename device", () => d.Name = "Lamp, \"left\"");
        m.Edit("Delete", () => m.Remove([m.Project.DefaultInstallation.AllDevices.Of<Device>().Last().Element()]));
        m.File.History.Undo();
        Settle(300);
        Assert.Equal(["Undo Delete", "Delete", "Rename device", "The log is on, with details"], view.List.Items.Cast<TracingLine>().Select(l => l.Text));
        CaptureDemo(System.Windows.Window.GetWindow(_window)!, "tracing");
        view.Search.Text = "lamp";
        Settle();
        Assert.Equal("Rename device", Assert.Single(view.List.Items.Cast<TracingLine>()).Text);
        Assert.Contains("Rename device,\"Device 1.1.1 Lamp, \"\"left\"\": Name = Lamp, \"\"left\"\"\"\r\n", view.Table());
        // A whole lot at once, as in projects that are years old.
        view.Search.Text = "";
        for (var i = 0; i < 300; i++) m.File.Tracing.Note($"Note {i}", "");
        Settle(300);
        Assert.Equal(304, view.List.Items.Count);
        Assert.Equal("Note 299", ((TracingLine)view.List.Items[0]!).Text);
        m.File.Tracing.Clear();
        Settle(300);
        Assert.Equal("The log was emptied", Assert.Single(view.List.Items.Cast<TracingLine>()).Text);
        _window.RemovePanel(panel);
        m.Edit("Rename device", () => d.Name = "Another");
    });

    [Fact]
    public void Downloads_are_in_the_log() => WithBus((bus, at) =>
    {
        var m = _window.Model!;
        m.File.Tracing.Level = TraceLevel.Detailed;
        Select("1.1.2  ");
        Menu("Download", "_Compare Device");
        UntilOver(1);
        foreach (var w in System.Windows.Application.Current.Windows.OfType<CompareWindow>().ToList()) w.Close();
        var last = m.File.Tracing.Entries[^1];
        Assert.Equal("Compare device: 1.1.2 Two channels", last.Text);
        Assert.Equal(_window.Jobs.Lines[0].State, last.Detail);
    });
}
