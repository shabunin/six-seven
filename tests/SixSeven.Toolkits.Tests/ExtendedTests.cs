using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SixSeven.Toolkits.Tests;

/// <summary>
/// Our own library in an app for .NET Framework that has a copy of it in its package, as an app for ETS does. This program has no theme
/// here, so the elements have the plain and light looks that they have in ETS.
/// </summary>
public sealed class ExtendedTests() : Pages("ExtendedPages")
{
    private static object? Get(object o, string property) => o.GetType().GetProperty(property)!.GetValue(o);

    [Fact]
    public void The_app_gets_the_library_of_the_program() => On(() =>
    {
        var page = PageType("Everything");
        var button = Show("Everything");
        // The copy in the package is for ETS. Here all apps share one, or a new theme would not reach them.
        Assert.Same(typeof(WorkBench.Extended.PushButton), Named<Button>(button, "Ok").GetType());
        Assert.Equal(typeof(WorkBench.Extended.PushButton).Assembly.Location, page.GetProperty("Library")!.GetValue(null));
    });

    [Fact]
    public void All_elements_are_seen_without_a_theme() => On(() =>
    {
        var w = Show("Everything");
        foreach (var text in new[] { "Head of a panel", "Try", "Mode", "Delete", "A heading within a page", "What is going on", "Settings", "Living room", "Hall", "12", "Fields", "Table", "4", "Title", "Heading",
            "1/0/2", "OK", "Save", "Button of WPF", "Ticked", "This one", "Second", "More of it", "Together" })
            Assert.True(Sees(text), $"\"{text}\" is not seen.\n{Text}");
        // The field itself lies over these.
        Assert.Contains("Find something", Text);
        Assert.Contains("Nothing written yet", Text);
        var ground = Assert.IsType<SolidColorBrush>(((Control)w.Content!).Background).Color;
        Assert.Equal(Colors.White, ground);
        Click("Table");
        Settle(100);
        Picture(w, "Everything.Table");
        foreach (var text in new[] { "Address", "Links", "1/0/1", "Brightness", "5.001 percentage" }) Assert.True(Sees(text), $"\"{text}\" is not seen.");
        // The name of the tab is bold, and the page below it is not.
        FontWeight Weight(string text) => Parts<TextBlock>(w).First(t => t.IsVisible && t.Text == text).FontWeight;
        Assert.Equal((FontWeights.SemiBold, FontWeights.Normal, FontWeights.Normal), (Weight("Table"), Weight("Fields"), Weight("Brightness")));
    });

    [Fact]
    public void Elements_do_what_they_are_for() => On(() =>
    {
        var w = Show("Everything");
        var count = Named<FrameworkElement>(w, "Count");
        var box = Parts<TextBox>(count).Single();
        Click(box);
        Press(0x26);
        Assert.Equal(4, Get(count, "Value"));
        box.SelectAll();
        Type("99");
        // More than its maximum it does not take, and says so by its colour.
        Assert.Equal(false, Get(count, "IsNumber"));
        box.SelectAll();
        Type("7");
        Click("Try");
        Assert.True(Sees("Tried with 7"));
        var mode = Named<Button>(w, "Mode");
        Assert.Equal(true, Get(mode, "IsOn"));
        Click(mode);
        Assert.Equal(false, Get(mode, "IsOn"));
        var find = Named<TextBox>(w, "Find");
        Click(find);
        Type("lamp");
        Assert.Equal("lamp", find.Text);
        Assert.DoesNotContain("Find something", Text);
        Click("Table");
        var table = Named<DataGrid>(w, "Table");
        Click("Dimmer");
        Assert.Equal(2, table.SelectedIndex);
        Assert.True(table.IsReadOnly);
        // Everything can be found by a few letters of its name, and a line leads on to what can be done with it.
        Click("Quick");
        Settle(100);
        Picture(w, "Everything.Quick");
        foreach (var text in new[] { "Lines", "Ceiling", "1/0/1 · 1.001 switch", "Commands", "Ctrl+0", "Nothing can be deleted here" }) Assert.True(Sees(text), $"\"{text}\" is not seen.");
        Type("brig");
        Settle(300);
        Press(0x0D);
        Settle(100);
        Assert.Equal(3, table.SelectedIndex);
        Click("Quick");
        Type("ceil");
        Settle(300);
        Press(0x27);
        Settle(100);
        Assert.True(Sees("Count its links"));
        Press(0x0D);
        Settle(100);
        Assert.Equal(3, Get(count, "Value"));
        Assert.False(Sees("Count its links"));
        // A tab that is off cannot be opened.
        var pages = Named<TabControl>(w, "Pages");
        Click((UIElement)pages.Items[2]!);
        Assert.Equal(1, pages.SelectedIndex);
    });

    /// <summary>A notice can be answered, and most of them go when that is done. One with a time goes by itself.</summary>
    [Fact]
    public void Notices_come_and_go() => On(() =>
    {
        var w = Show("Everything");
        var (bar, said) = (Named<Control>(w, "Notices"), Named<TextBlock>(w, "Said"));
        Assert.False(bar.IsVisible);
        Click("Notices");
        Settle(100);
        Assert.True(bar.IsVisible);
        double Top(string text) => Parts<TextBlock>(bar).Single(t => t.IsVisible && t.Text.StartsWith(text, StringComparison.Ordinal)).TranslatePoint(default, w).Y;
        // The newest is the first.
        Assert.True(Top("Anna has set") < Top("All has arrived") && Top("All has arrived") < Top("The file") && Top("The file") < Top("The line to the house"));
        // Nobody is with the mouse on them.
        for (var i = 0; i < 100 && Sees("All has arrived."); i++) Settle(50);
        Assert.False(Sees("All has arrived."));
        Click("Try Again");
        Assert.Equal("Tried again", said.Text);
        Assert.True(Sees("The file could not be written."));
        Click("Take Theirs");
        Assert.Equal("Hall", said.Text);
        Assert.False(Sees("Take Theirs"));
        Click("Save As…");
        Assert.Equal("Saved", said.Text);
        // Only the long one is left. It has a cross.
        Click(Parts<ButtonBase>(bar).Single(b => b.IsVisible));
        Assert.False(bar.IsVisible);
    });
}
