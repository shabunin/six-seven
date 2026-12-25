using System.ComponentModel;

namespace SixSeven.Toolkits.Tests;

/// <summary>What the pages with the Extended WPF Toolkit do, in an old and in a newer version of it.</summary>
public abstract class ExtendedToolkit(string assembly) : Pages(assembly)
{
    protected static object? Get(object? o, string property) => o!.GetType().GetProperty(property)!.GetValue(o);
    protected static void Set(object? o, string property, object? value) => o!.GetType().GetProperty(property)!.SetValue(o, value);

    [Fact]
    public void Fields() => On(() =>
    {
        var w = Show("Fields");
        // The sign between depends on the country, and the toolkit keeps the first one that it has seen.
        Assert.Matches("12[.,]30", Text);
        Assert.Contains("spin me", Text);
    });

    [Fact]
    public void NumbersAreSpunAndTyped() => On(() =>
    {
        var w = Show("Fields");
        var whole = Named<Control>(w, "Whole");
        var model = ((FrameworkElement)w.Content!).DataContext;
        Click(Part(whole, "PART_IncreaseButton"));
        Assert.Equal(4, Get(model, "Count"));
        Click(Part(whole, "PART_DecreaseButton"));
        Click(Part(whole, "PART_DecreaseButton"));
        Assert.Equal(2, Get(whole, "Value"));
        var box = Parts<TextBox>(whole).First();
        Click(box);
        box.SelectAll();
        Type("7");
        Press(Enter);
        Assert.Equal(7, Get(model, "Count"));
        // More than its maximum it does not take.
        for (var i = 0; i < 5; i++) Click(Part(whole, "PART_IncreaseButton"));
        Assert.Equal(10, Get(model, "Count"));
    });

    [Fact]
    public void AnEmptyFieldSaysWhatItIsFor() => On(() =>
    {
        var w = Show("Fields");
        Assert.True(Sees("Type a name"));
        var hint = Named<TextBox>(w, "Hint");
        Click(hint);
        Type("Pump");
        Assert.Equal("Pump", hint.Text);
        Assert.False(Sees("Type a name"));
    });

    [Fact]
    public void AMaskTakesOnlyWhatFits() => On(() =>
    {
        var w = Show("Fields");
        var box = Named<TextBox>(w, "Address");
        Click(box);
        box.CaretIndex = 0;
        Type("12a34");
        // The sign between the parts of a date is another one in some countries.
        Assert.Equal("12/34/___".Replace("/", System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.DateSeparator), box.Text);
    });

    [Fact]
    public void Choices() => On(() =>
    {
        var w = Show("Choices");
        // The newer one drops what is selected before there is something to choose from, with the WPF of Windows as well.
        Assert.Equal(IsOld, Text.Contains("Line,Device"));
        Assert.Equal(["Area", "Line", "Device"], Parts<TextBlock>(Named<Control>(w, "Listed")).Select(t => t.Text));
    });

    [Fact]
    public void ListsWithChecks() => On(() =>
    {
        var w = Show("Choices");
        var list = Named<Control>(w, "Listed");
        UIElement Item(string text) => Parts<TextBlock>(list).First(t => t.Text == text);
        Click(Item("Line"));
        Assert.Equal("Line", Get(list, "SelectedValue"));
        Click(Item("Area"));
        Assert.Equal(["Line", "Area"], ((System.Collections.IList)Get(list, "SelectedItems")!).Cast<string>());
        Click(Item("Line"));
        Assert.Equal("Area", Get(list, "SelectedValue"));
    });

    [Fact]
    public void ButtonsWithMoreBelow() => On(() =>
    {
        var w = Show("Choices");
        Assert.DoesNotContain("Second thing", Text);
        Click("More");
        Assert.True(Sees("Second thing"));
        Click("Choices");
        Assert.DoesNotContain("Second thing", Text);
        var split = Named<Control>(w, "Split");
        Click(Part(split, "PART_ToggleButton"));
        Assert.True(Sees("or this"));
    });

    [Fact]
    public void Panels() => On(() =>
    {
        var w = Show("Panels");
        Assert.Contains("Actuator", Text);
        Assert.Contains("plain words", Text);
    });

    [Fact]
    public void PropertiesOfAnObjectAreShownAndChanged() => On(() =>
    {
        var w = Show("Panels");
        var thing = Get(((FrameworkElement)w.Content!).DataContext, "Thing")!;
        foreach (var t in new[] { "Names", "Kind of thing", "Numbers", "Channels" }) Assert.Contains(t, Text);
        Click("Actuator", nth: Text.Split("Actuator").Length - 2);
        Press(A, control: true);
        Type("Pump");
        Press(Enter);
        Assert.Equal("Pump", Get(thing, "Name"));
        Click(Parts<CheckBox>(w).First());
        Assert.Equal(false, Get(thing, "IsSecure"));
    });

    [Fact]
    public void AWaitingPartCannotBeUsed() => On(() =>
    {
        var w = Show("Panels");
        var model = ((FrameworkElement)w.Content!).DataContext;
        Assert.False(Sees("One moment"));
        Assert.True(Sees("Under the indicator"));
        Set(model, "IsBusy", true);
        Settle();
        Assert.True(Sees("One moment"));
        Set(model, "IsBusy", false);
        Settle();
        Assert.False(Sees("One moment"));
    });

    [Fact]
    public void Guide() => On(() =>
    {
        var w = Show("Guide");
        Assert.True(Sees("Welcome"));
        Assert.True(Sees("Intro text"));
        Click("Next");
        Assert.True(Sees("This is the second page"));
        Assert.DoesNotContain("Intro text", Text);
        Click("Next");
        Assert.True(Sees("Last page"));
        Click("Back");
        Assert.True(Sees("Agreed"));
    });
}

public sealed class OldToolkit() : ExtendedToolkit("OldToolkits");

public sealed class NewToolkit() : ExtendedToolkit("NewToolkits")
{
    [Fact]
    public void Wizard() => On(() =>
    {
        Show("Wizard");
        Assert.True(Sees("First step"));
        Assert.True(Sees("Step one"));
        Click("Next");
        Assert.True(Sees("some text"));
    });

    [Fact]
    public void Behaviors() => On(() =>
    {
        var w = Show("Behaviors");
        Assert.True(Sees("nothing yet"));
        Click("Say it");
        Assert.True(Sees("said"));
        Assert.True(Sees("5"));
        Assert.True(Sees("many"));
        var moved = Named<Border>(w, "Moved");
        var from = Place(moved);
        Drag(from, from + new Vector(40, 0));
        Assert.Equal(from.X + 40, Place(moved).X, 1.0);
    });

    [Fact]
    public void Dragging() => On(() =>
    {
        var w = Show("Dragging");
        var lists = ((FrameworkElement)w.Content!).DataContext;
        Drag(Find("1.1.2"), Find("1.2.1"));
        Assert.Equal(["1.1.1", "1.1.3"], (IEnumerable<string>)Get(lists, "Left")!);
        Assert.Contains("1.1.2", (IEnumerable<string>)Get(lists, "Right")!);
    });

    [Fact]
    public void Charts() => On(() =>
    {
        var w = Show("Charts");
        foreach (var t in new[] { "Telegrams", "Errors", "Three", "Heat", "42" }) Assert.Contains(t, Text);
    });

    [Fact]
    public void Languages() => On(() =>
    {
        Show("Languages");
        Assert.True(Sees("Good day"));
        PageType("Languages").GetMethod("Speak")!.Invoke(null, ["de"]);
        Settle();
        Assert.True(Sees("Guten Tag"));
        PageType("Languages").GetMethod("Speak")!.Invoke(null, ["en"]);
    });
}
