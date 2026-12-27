using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Sdk.Project;

namespace SixSeven.Host.Tests;

// The group addresses in the table of the group objects: each is a thing of its own.
public sealed partial class WindowTests
{
    private const int Delete = 0x2E, Escape = 0x1B, RightKey = 0x27;

    private LinkChips ChipsOf(ComObjectInstanceRef o) => Below(RowOf(o)).OfType<LinkChips>().Single();
    private LinkChip ChipOf(ComObjectInstanceRef o, string address) => ChipsOf(o).Chips.Single(c => c.Group.AddressString == address);
    private static string Shown(LinkChips c) => string.Join(", ", c.Chips.Select(l => (l.IsSending ? "*" : "") + l.Group.AddressString));
    private static Point CrossOf(LinkChip c) => c.PointToScreen(new(c.ActualWidth - 7, c.ActualHeight / 2));

    /// <summary>The first object of 1.1.1, with 0/0/1 and 2/1/1, or with others.</summary>
    private ComObjectInstanceRef Linked(string? to = null)
    {
        Open();
        Select("1.1.1  ");
        var o = ObjectsOf(1)[0];
        if (to != null) Workbench.SetLinks(o, to);
        Settle();
        return o;
    }

    [Fact]
    public void One_of_several_addresses_is_unlinked_with_its_cross() => With(() =>
    {
        var o = Linked();
        Assert.Equal(("*0/0/1, 2/1/1", "0/0/1, 2/1/1"), (Shown(ChipsOf(o)), Workbench.LinksOf(o)));
        // A click on the address alone changes nothing.
        ClickAt(ChipOf(o, "0/0/1").PointToScreen(new(10, 8)));
        Assert.Equal("0/0/1, 2/1/1", Workbench.LinksOf(o));
        Assert.Equal(o, Assert.Single(_window.Selection));
        Assert.DoesNotContain(Below(_window.Table).OfType<TextBox>(), t => t.IsKeyboardFocusWithin);

        ClickAt(CrossOf(ChipOf(o, "0/0/1")));
        Assert.Equal(("2/1/1", "2/1/1"), (Shown(ChipsOf(o)), Workbench.LinksOf(o)));
        // It is one step.
        _window.Model!.File.History.Undo();
        Settle();
        Assert.Equal(("*0/0/1, 2/1/1", "0/0/1, 2/1/1"), (Shown(ChipsOf(o)), Workbench.LinksOf(o)));
    });

    [Fact]
    public void An_address_is_dragged_to_another_place() => With(() =>
    {
        var o = Linked();
        Drag(Place(ChipOf(o, "2/1/1")), ChipOf(o, "0/0/1").PointToScreen(new(4, 8)));
        Assert.Equal(("*2/1/1, 0/0/1", "2/1/1, 0/0/1"), (Shown(ChipsOf(o)), Workbench.LinksOf(o)));
        Assert.Equal("2/1/1", o.SendingConnector.GroupAddress.AddressString);
        // Neither the row was dragged somewhere, nor was anything else linked.
        Assert.Null(Dragging.Said);
        _window.Model!.File.History.Undo();
        Settle();
        Assert.Equal("*0/0/1, 2/1/1", Shown(ChipsOf(o)));
        // To where it was already: nothing to undo.
        var steps = _window.UndoItem.IsEnabled;
        Drag(Place(ChipOf(o, "0/0/1")), Place(ChipOf(o, "0/0/1")) + new Vector(8, 0));
        Assert.Equal(("0/0/1, 2/1/1", steps), (Workbench.LinksOf(o), _window.UndoItem.IsEnabled));
    });

    [Fact]
    public void Addresses_are_worked_with_from_the_keyboard() => With(() =>
    {
        var o = Linked();
        ClickAt(ChipOf(o, "0/0/1").PointToScreen(new(10, 8)));
        Press(RightKey);
        Assert.Equal("2/1/1", Assert.IsType<LinkChip>(Keyboard.FocusedElement).Group.AddressString);
        Press(LeftKey, true);
        Assert.Equal("2/1/1, 0/0/1", Workbench.LinksOf(o));
        // The keyboard stays with the address, wherever that is now.
        Assert.Equal("2/1/1", Assert.IsType<LinkChip>(Keyboard.FocusedElement).Group.AddressString);
        Press(Delete);
        Assert.Equal("0/0/1", Workbench.LinksOf(o));
        Assert.Equal("0/0/1", Assert.IsType<LinkChip>(Keyboard.FocusedElement).Group.AddressString);
        Press(Escape);
        Assert.IsType<DataGridCell>(Keyboard.FocusedElement);
        // On the row the same key means all of them, as before.
        Press(Delete);
        Assert.Equal("", Workbench.LinksOf(o));
    });

    [Fact]
    public void The_menu_of_an_address_is_about_this_one() => With(() =>
    {
        var o = Linked();
        MenuItem Item(string text)
        {
            // A menu that closes is on the screen for a moment longer.
            Settle(400);
            Click(ChipOf(o, "2/1/1"), button: 1);
            Settle();
            return Roots().SelectMany(Below).OfType<MenuItem>().Single(i => i.IsVisible && i.Role != MenuItemRole.TopLevelHeader && ((string)i.Header).Replace("_", "", StringComparison.Ordinal) == text);
        }
        Click(Item("Set as sending address"));
        Settle();
        Assert.Equal("2/1/1, 0/0/1", Workbench.LinksOf(o));
        Assert.False(Item("Set as sending address").IsEnabled);
        Press(Escape);
        Click(Item("Unlink 2/1/1"));
        Settle();
        Assert.Equal("0/0/1", Workbench.LinksOf(o));
        Click(ChipOf(o, "0/0/1"), times: 2);
        Settle();
        Assert.Equal("0/0/1", Assert.IsType<GroupAddress>(Assert.Single(_window.Selection)).AddressString);
    });

    [Fact]
    public void What_does_not_fit_is_in_a_list() => With(() =>
    {
        var o = Linked("0/0/1, 0/0/2, 0/0/5, 0/0/6, 0/0/7, 0/0/8, 0/0/9");
        var chips = ChipsOf(o);
        Assert.Equal(7, chips.Chips.Count);
        var more = Below(chips).OfType<TextBlock>().Single(t => t.Text.StartsWith('+'));
        var seen = chips.Chips.Count(c => c.TranslatePoint(default, chips).X >= 0);
        Assert.Equal($"+{7 - seen}", more.Text);
        Assert.InRange(seen, 1, 6);
        Click(more);
        Settle();
        var all = chips.All!;
        Assert.Equal("*0/0/1, 0/0/2, 0/0/5, 0/0/6, 0/0/7, 0/0/8, 0/0/9", Shown(all));
        Assert.Contains("0/0/1  Kitchen", Text);
        ClickAt(CrossOf(all.Chips[5]));
        Assert.Equal("0/0/1, 0/0/2, 0/0/5, 0/0/6, 0/0/7, 0/0/9", Workbench.LinksOf(o));
        // It is still open, for the next one.
        Assert.Equal(6, ChipsOf(o).All!.Chips.Count);
        Press(DownKey);
        Press(0x23); // End does nothing here.
        Press(Escape);
        Assert.Null(ChipsOf(o).All);
        Assert.IsType<DataGridCell>(Keyboard.FocusedElement);
    });

    [Fact]
    public void Addresses_can_still_be_written_as_text() => With(() =>
    {
        var o = Linked();
        var cell = (DataGridCell)ChipsOf(o).Parent;
        ClickAt(cell.PointToScreen(new(cell.ActualWidth - 4, cell.ActualHeight / 2)));
        Press(0x71); // F2
        var box = Assert.IsType<TextBox>(Keyboard.FocusedElement);
        Assert.Equal("0/0/1, 2/1/1", box.Text);
        box.Text = "0/0/2, 0/0/1, 2/1/1";
        Press(Enter);
        Settle();
        Assert.Equal(("*0/0/2, 0/0/1, 2/1/1", "0/0/2, 0/0/1, 2/1/1"), (Shown(ChipsOf(o)), Workbench.LinksOf(o)));
    });
}
