using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host.Tests;

// Where the keyboard is after something was done, and what becomes of a text that is not finished.
public sealed partial class WindowTests
{
    /// <summary>Whether the keyboard is on something, or in it.</summary>
    private static bool HasKeys(UIElement at) => at.IsKeyboardFocusWithin;

    [Fact]
    public void What_is_typed_counts_when_the_project_is_saved() => With(() =>
    {
        var file = Save("Typed.knxproj");
        Assert.True(_window.Open(file));
        Select("1.1.2");
        var box = BoxOf("Description");
        box.Focus();
        // Nobody has pressed Enter, and the cursor is still in the field.
        Type("By the door");
        Press('S', true);
        Settle();
        Assert.Equal("By the door", SavedNote(file));
        Assert.False(_window.Model!.File.IsChanged);
        // The menu of the window leaves the cursor in the field too.
        box = BoxOf("Description");
        box.Focus();
        box.SelectAll();
        Type("By the window");
        Menu("File", "_Save");
        Settle();
        Assert.Equal("By the window", SavedNote(file));
    });

    private static string? SavedNote(string file) => new ProjectWorkspace(KnxProject.Open(file)).Project.DefaultInstallation.AllDevices.Of<Device>().Single(d => d.Address == 2).Description;

    /// <summary>Opens a cell to write in it, and types. Nothing ends that.</summary>
    private void WriteInCell(int row, string heading, string text)
    {
        var table = _window.Table;
        table.Focus();
        table.SelectedIndex = row;
        table.CurrentCell = new(table.Items[row], table.Columns.Single(c => Equals(c.Header, heading)));
        table.BeginEdit();
        Settle();
        ((TextBox)Keyboard.FocusedElement).SelectAll();
        Type(text);
        Assert.True(IsWriting);
    }

    private bool IsWriting => Below(_window.Table).OfType<DataGridCell>().Any(c => c.IsEditing);

    [Fact]
    public void What_is_typed_in_a_table_counts_for_what_comes_next() => With(() =>
    {
        var file = Save("Typed.knxproj");
        Assert.True(_window.Open(file));
        Select("1.1  ");
        WriteInCell(1, "Description", "By the door");
        Press('S', true);
        Settle();
        Assert.Equal("By the door", SavedNote(file));
        // A button of the toolbar takes back what was typed last, and not the step before it.
        WriteInCell(1, "Description", "By the window");
        Click(_window.UndoQuick);
        Settle();
        Assert.False(IsWriting);
        Assert.Equal("By the door", Second.Description);
        Assert.True(HasKeys(_window.Table));
        // So does the menu.
        WriteInCell(1, "Description", "By the stairs");
        Menu("Edit", "_Undo");
        Assert.False(IsWriting);
        Assert.Equal("By the door", Second.Description);
        // The menu with Cut and Paste is for the text, and the cell stays open.
        WriteInCell(1, "Description", "In the hall");
        Click((UIElement)Keyboard.FocusedElement, button: 1);
        Settle();
        Assert.IsNotType<TextBox>(Keyboard.FocusedElement);
        Assert.True(IsWriting);
        Press(EscapeKey);
        Settle();
        Assert.True(IsWriting);
        Press(Enter);
        Settle();
        Assert.Equal("In the hall", Second.Description);
    });

    [Fact]
    public void What_is_typed_counts_when_the_project_is_closed() => With(() =>
    {
        var file = Save("Typed.knxproj");
        Assert.True(_window.Open(file));
        Select("1.1.2");
        BoxOf("Description").Focus();
        Type("By the door");
        var asked = new List<string>();
        Portable.Windows.HiddenHost.Answer = text =>
        {
            asked.Add(text);
            return text.StartsWith("Save the changes", StringComparison.Ordinal) ? 6 : 1;
        };
        Assert.True(_window.CloseProject());
        Assert.StartsWith("Save the changes", asked[0]);
        Assert.Equal("By the door", SavedNote(file));
    });

    [Fact]
    public void What_is_typed_in_one_window_counts_in_the_others() => With(() =>
    {
        Open();
        Select("1.1  ");
        _window.FloatOrDock(_window.ProjectPanel);
        Settle();
        var beside = _window.ProjectPanel.Floating!;
        WriteInCell(1, "Description", "By the door");
        _frame.Activate();
        Settle();
        Assert.Equal("By the door", Second.Description);
        _window.GoTo(Second);
        Settle();
        var box = BoxOf("Description");
        box.Focus();
        box.SelectAll();
        Type("By the window");
        Assert.Equal("By the door", Second.Description);
        beside.Activate();
        Settle();
        Assert.Equal("By the window", Second.Description);
    });

    [Fact]
    public void What_is_refused_stops_what_was_wanted_next() => With(() =>
    {
        var file = Save("Typed.knxproj");
        Assert.True(_window.Open(file));
        Select("1.1.2");
        var box = BoxOf("Address");
        box.Focus();
        box.SelectAll();
        // Another device has it.
        Type("1.1.1");
        Press(32, true);
        Settle();
        Assert.False(QuickNow.IsOpen);
        var line = (TextLine)box.DataContext;
        Assert.NotNull(line.Error);
        Assert.Equal("1.1.2", Second.IndividualAddressString);
        // The field has the old address again, so nothing is in the way any more.
        Press(32, true);
        Settle();
        Assert.True(QuickNow.IsOpen);
        CloseQuick();
        // All the rest is saved in any case.
        Second.Description = "By the door";
        box.Focus();
        box.SelectAll();
        Type("1.1.1");
        Press('S', true);
        Settle();
        Assert.Equal("By the door", SavedNote(file));
    });

    [Fact]
    public void Buttons_give_the_keyboard_back() => With(() =>
    {
        Open();
        Select("1.1.2");
        _window.Tree.Focus();
        Settle();
        var line = Keyboard.FocusedElement;
        Assert.IsType<TreeViewItem>(line);
        // A button of the title and one of the toolbar. The keys go on in the tree afterwards.
        Click(_window.MenuButton);
        Settle();
        Assert.Same(line, Keyboard.FocusedElement);
        Click(_window.MenuButton);
        Settle();
        Assert.Same(line, Keyboard.FocusedElement);
        Click(_window.Quick);
        Settle();
        Assert.True(QuickNow.IsOpen);
        Press(EscapeKey);
        Settle();
        Assert.Same(line, Keyboard.FocusedElement);
        // Whoever has come to a button with the keyboard stays there.
        _window.MenuButton.Focus();
        Press(32);
        Settle();
        Assert.Same(_window.MenuButton, Keyboard.FocusedElement);
        Press(32);
    });

    [Fact]
    public void The_keyboard_follows_what_is_new() => With(() =>
    {
        Open();
        // In the tree: the new area, and the arrows go on from there.
        Select("Topology");
        _window.Tree.Focus();
        Settle();
        StepTo("Add area…");
        Now("Garden");
        Take();
        Settle();
        Assert.Equal("Garden", Assert.IsType<Area>(Assert.Single(_window.Selection)).Name);
        Assert.Equal("2  Garden", ((ProjectNode)((TreeViewItem)Keyboard.FocusedElement).DataContext).Text);
        Press(UpKey);
        Settle();
        Assert.Equal("Living", Assert.IsType<Line>(Assert.Single(_window.Selection)).Name);
        // In the table: the new device is a row there, and the keyboard is on it.
        StepTo("Add device…");
        Take();
        Settle();
        Assert.Equal("1.1.3", Assert.IsType<Device>(Assert.Single(_window.Selection)).IndividualAddressString);
        Assert.True(HasKeys(_window.Table));
        Press(UpKey);
        Settle();
        Assert.Equal("1.1.2", Assert.IsType<Device>(Assert.Single(_window.Selection)).IndividualAddressString);
        // One after the other, with the menu open all the time. The keyboard is on the last one afterwards.
        Select("1.1  ");
        _window.Tree.Focus();
        Settle();
        StepTo("Add device…");
        Take(true);
        Take(true);
        CloseQuick();
        Assert.Equal("1.1.5", Assert.IsType<Device>(Assert.Single(_window.Selection)).IndividualAddressString);
        Assert.True(HasKeys(_window.Table));
        // Several at once are all chosen.
        StepTo("Add device…");
        Now("3x sw");
        Take();
        Settle();
        Assert.Equal(["1.1.6", "1.1.7", "1.1.8"], _window.Selection.Cast<Device>().Select(d => d.IndividualAddressString));
        Assert.True(HasKeys(_window.Table));
    });

    [Fact]
    public void Who_adds_from_the_catalog_stays_there() => With(() =>
    {
        Open();
        Select("1.1  ");
        _window.Tree.Focus();
        Settle();
        Press('K', true);
        Settle();
        var catalog = Catalog;
        Assert.True(HasKeys(catalog));
        catalog.Products.SelectedIndex = 0;
        // What is added goes into the line that is chosen, and so does the next.
        foreach (var address in new[] { "1.1.3", "1.1.4" })
        {
            Click(catalog.AddButton);
            Settle();
            Assert.Contains(address, AddressesOfDevices);
            Assert.Equal("Living", Assert.IsType<Line>(Assert.Single(_window.Selection)).Name);
            Assert.True(HasKeys(catalog));
        }
    });
}
