using System.Windows.Media;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

/// <summary>The window for many copies at once.</summary>
public sealed partial class WindowTests
{
    private static string[] PagesOf(ExtendedCopyWindow w) => [.. w.Levels.Items.Cast<ListBoxItem>().Select(i => Below(i).OfType<TextBlock>().First().Text)];
    private static ComboBox BoxWith(DependencyObject at, string text) => Below(at).OfType<ComboBox>().First(b => b.Items.Cast<object>().Contains(text));

    [Fact]
    public void Extended_copy_has_a_page_for_each_level() => With(() =>
    {
        var m = Open();
        Select("1.1  ");
        InWindow<ExtendedCopyWindow>(() => _window.PasteExtended(), w =>
        {
            Assert.Equal(["Lines", "Segments", "Devices", "Associations", "Building Parts", "Trades"], PagesOf(w));
            CaptureDemo(w, "copy-lines");
            Assert.False(BoxWith(w, "Create").IsEnabled);
            w.Number.Value = 2;
            // The number is only for the ways that have one.
            var number = Below(w).OfType<NumberBox>().Last();
            BoxWith(w, "Append").SelectedItem = "Append";
            Assert.False(number.IsEnabled);
            BoxWith(w, "Append").SelectedItem = "Offset";
            Assert.True(number.IsEnabled);
            number.Value = 4;
            BoxWith(w, "Suffix").SelectedItem = "Suffix";
            Below(w).OfType<RadioButton>().Single(r => r.Content is "Automatic").IsChecked = true;
            Assert.False(Below(w).OfType<RadioButton>().Single(r => r.Content is "Text").IsChecked);
            BoxWith(w, "A, B, C, …").SelectedIndex = 0;
            Settle();
            CaptureDemo(w, "copy-lines-set");
            // New group addresses have pages of their own.
            w.Show(CopyLevel.Associations);
            Settle();
            BoxWith(w, "Lose").SelectedItem = "Create";
            Settle();
            Assert.Equal(["Lines", "Segments", "Devices", "Associations", "Main Groups", "Middle Groups", "Sub Groups", "Building Parts", "Trades"], PagesOf(w));
            Assert.Equal(3, w.Levels.SelectedIndex);
            CaptureDemo(w, "copy-associations");
            w.Show(CopyLevel.SubGroups);
            Settle();
            Assert.DoesNotContain("Fixed", BoxWith(w, "Append").Items.Cast<string>());
            CaptureDemo(w, "copy-sub-groups");
            w.Show(CopyLevel.Devices);
            Settle();
            CaptureDemo(w, "copy-devices");
            var preview = w.ShowPreview()!;
            preview.Show();
            Settle();
            Assert.Contains("1.5  LivingA", preview.TextToCopy);
            Assert.Contains("0/0/3  Kitchen *", preview.TextToCopy);
            Assert.Contains(Below(preview.Tree).OfType<TextBlock>(), t => t.Text == "0/0/3  Kitchen" && t.Foreground == t.FindResource("Theme.AccentText"));
            // What the colour says is there in words too.
            Assert.Contains(Below(preview.Tree).OfType<TextBlock>(), t => t.Text == "next free one");
            CaptureDemo(preview, "copy-preview");
            preview.Close();
            w.Accept();
        });
        Settle();
        Assert.Equal(["Living", "LivingA", "LivingB"], m.Project.DefaultInstallation.Areas.At<Area>(0).Lines.Of<Line>().Select(l => l.Name));
        Assert.Equal(6, m.Project.DefaultInstallation.AllDevices.Count);
    });

    [Fact]
    public void Extended_copy_says_what_is_wrong_and_goes_into_other_lines() => With(() =>
    {
        var m = Open();
        m.Project.DefaultInstallation.Areas.At<Area>(0).Lines.Add("Bedroom", 1);
        Settle();
        Select("1.1.2");
        InWindow<ExtendedCopyWindow>(() => _window.PasteExtended(), w =>
        {
            Assert.Equal(["Devices", "Associations", "Building Parts", "Trades"], PagesOf(w));
            w.Number.Box.Text = "none";
            Assert.Null(w.ShowPreview());
            Assert.Equal("There can be 1 to 1000 copies.", w.Error);
            w.Number.Box.Text = "300";
            w.Accept();
            Assert.Contains("There is no free address left in line 1.1", w.Error);
            w.Number.Box.Text = "3";
            w.Places.SelectedItem = w.Places.Items.Cast<ExtendedCopyWindow.CopyPlace>().Single(p => p.Text.Contains("Bedroom", StringComparison.Ordinal));
            Settle();
            Assert.Equal("Segments", PagesOf(w)[0]);
            w.Copy[CopyLevel.Devices].Address = CopyAddress.FillUp;
            w.Accept();
        });
        Settle();
        Assert.Equal(["1.2.1", "1.2.2", "1.2.3"], m.Project.DefaultInstallation.Areas.At<Area>(0).Lines.At<Line>(1).AllDevicesInLine.Of<Device>().Select(d => d.IndividualAddressString));
    });
}
