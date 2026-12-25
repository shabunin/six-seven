using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

// A project is split in the window, and the work is brought back.
public sealed partial class WindowTests
{
    [Fact]
    public void A_project_is_split_and_merged() => With(() =>
    {
        var path = Save("House.knxproj");
        Assert.True(_window.Open(path));
        Settle();
        var master = _window;
        Select("1.1 ");
        Settle();
        // What is asked before a file is chosen.
        InWindow<FormWindow>(() => { Menu("Edit", "Sp_lit Project…"); }, w =>
        {
            Assert.Contains("Line 1.1 Living", Text);
            Assert.Equal("Sample (1)", w.Lines.Items.OfType<TextLine>().Single().Value);
            CaptureDemo(w, "split");
        });
        var split = Path.Combine(_folder, "House (1).knxproj");
        master.Split([master.Model!.Find("P-0001-0_L-1")!], "Sample (1)", split, true);
        Settle();
        Assert.NotSame(master, _window);
        Assert.Contains("Split project", Text);
        Assert.Equal((true, false), (master.MergeItem.IsEnabled, _window.MergeItem.IsEnabled));
        var there = _window.Model!;
        ((Device)there.Find("P-0001-0_DI-1")!).Name = "Lamp there";
        ((Device)there.Find("P-0001-0_DI-2")!).Name = "Both";
        // It has to be saved first.
        _frame.Switch(master);
        master.Merge(split);
        Settle();
        Assert.Empty(Application.Current.Windows.OfType<MergeWindow>());
        there.File.Save();
        ((Device)master.Model.Find("P-0001-0_DI-2")!).Name = "Here";
        InWindow<MergeWindow>(() => master.Merge(split), w =>
        {
            Assert.Contains("was split from “Sample”", Text);
            Assert.Equal(["Lamp there", "Both"], w.Merge.Items.Select(i => i.Name.Split(' ', 3)[2]));
            Assert.Equal("Both", ((MergeItem)w.List.SelectedItem).Name.Split(' ', 3)[2]);
            CaptureDemo(w, "merge");
            w.Conflicts.IsChecked = true;
            Settle();
            Assert.Single(w.List.Items);
            Assert.Contains("2 of 2 will be taken over", Text);
            ((MergeItem)w.List.SelectedItem).Take = MergeTake.Nothing;
            Settle();
            Assert.Contains("1 of 2 will be taken over", Text);
            Click(w.Ok);
        });
        Settle();
        Assert.Equal(["Lamp there", "Here"], new[] { 1, 2 }.Select(n => ((Device)master.Model.Find($"P-0001-0_DI-{n}")!).Name));
        Assert.Contains("1 change taken over from Sample (1)", Text);
        Menu("Edit", "_Undo");
        Settle();
        Assert.NotEqual("Lamp there", ((Device)master.Model.Find("P-0001-0_DI-1")!).Name);
    });
}
