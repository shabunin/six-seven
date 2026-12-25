using System.Windows.Controls;
using Knx.Ets.Sdk.Project;
using SixSeven.Sdk.Tests;

namespace SixSeven.Host.Tests;

public sealed partial class WindowTests
{
    [Fact]
    public void Group_addresses_are_shown_before_they_are_imported() => With(() =>
    {
        Assert.True(_window.Open(Save("House.knxproj")));
        var i = _window.Model!.Project.DefaultInstallation;
        var path = Path.Combine(_folder, "groups.csv");
        File.WriteAllText(path, "Group name;Address\nBlinds;3/-/-\nSouth;3/1/7\nCooking;0/0/1\nBad;99/1/1\n");
        InWindow<GroupImportWindow>(() => _window.ImportGroups(path), w =>
        {
            Assert.Equal("1 new, 1 to change, 0 without a change, 1 left out. Nothing is deleted.", w.Summary.Text);
            Assert.Contains("Line 5", Text);
            Assert.Equal(3, i.AllGroupAddresses.Count);
            CaptureDemo(w, "import-groups");
            Press(27);
        });
        Assert.Equal(3, i.AllGroupAddresses.Count);
        InWindow<GroupImportWindow>(() => _window.ImportGroups(path), w => w.Accept());
        Assert.Equal(4, i.AllGroupAddresses.Count);
        Assert.Equal("Cooking", i.GroupAddressesByNumber()[1].Name);
        Assert.Contains("2 group addresses imported", Text);
        _window.ExportGroups(Path.Combine(_folder, "out.xml"));
        Assert.Contains("Name=\"South\" Address=\"3/1/7\"", File.ReadAllText(Path.Combine(_folder, "out.xml")));
        _window.UndoItem.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(3, i.AllGroupAddresses.Count);
    });
}
