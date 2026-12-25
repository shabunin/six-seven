using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Controls;
using Xunit;

namespace SixSeven.Presentation.Tests;

/// <summary>The program as those see it who ask for its elements, from another thread as they do.</summary>
public class Automations
{
    private static System.Windows.Automation.Condition Is(AutomationProperty property, object value) => new PropertyCondition(property, value);
    private static void Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) Thread.Sleep(20);
        Assert.True(done());
    }

    [Fact]
    public void ElementsAreFoundAndUsed()
    {
        Robot r = null!;
        Button go = null!;
        TextBox field = null!;
        ListBox list = null!;
        ComboBox box = null!;
        var clicks = 0;
        Program.Do(() =>
        {
            go = new Button { Content = "Go", Name = "go" };
            go.Click += (_, _) => clicks++;
            field = new TextBox { Name = "field", Text = "one two" };
            list = new ListBox { Name = "list", ItemsSource = new[] { "a", "b", "c" } };
            box = new ComboBox { Name = "box", ItemsSource = new[] { "x", "y" } };
            r = new Robot(new StackPanel { Children = { go, new CheckBox { Content = "Check" }, field, list, box, new Slider { Name = "slider", Maximum = 10 } } });
            r.Window.Title = "Asked";
        });
        try
        {
            var window = AutomationElement.RootElement.FindFirst(TreeScope.Children, Is(AutomationElement.NameProperty, "Asked"));
            Assert.NotNull(window);
            Assert.Equal(ControlType.Window, window.Current.ControlType);
            Assert.NotEqual(0, window.Current.NativeWindowHandle);
            Assert.Equal(Environment.ProcessId, window.Current.ProcessId);
            Assert.Equal(window, AutomationElement.FromHandle(window.Current.NativeWindowHandle));
            Assert.Equal(AutomationElement.RootElement, TreeWalker.ControlViewWalker.GetParent(window));

            var button = window.FindFirst(TreeScope.Descendants, new AndCondition(Is(AutomationElement.ControlTypeProperty, ControlType.Button), Is(AutomationElement.NameProperty, "Go")));
            Assert.Equal("go", button.Current.AutomationId);
            Assert.False(button.Current.BoundingRectangle.IsEmpty);
            var clicked = 0;
            AutomationEventHandler heard = (_, e) => { if (e.EventId == InvokePattern.InvokedEvent) clicked++; };
            Automation.AddAutomationEventHandler(InvokePattern.InvokedEvent, window, TreeScope.Descendants, heard);
            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Until(() => clicks == 1 && clicked == 1);
            Automation.RemoveAutomationEventHandler(InvokePattern.InvokedEvent, window, heard);

            var check = window.FindFirst(TreeScope.Descendants, Is(AutomationElement.IsTogglePatternAvailableProperty, true));
            var toggle = (TogglePattern)check.GetCurrentPattern(TogglePattern.Pattern);
            toggle.Toggle();
            Assert.Equal(ToggleState.On, toggle.Current.ToggleState);

            var text = window.FindFirst(TreeScope.Descendants, Is(AutomationElement.AutomationIdProperty, "field"));
            var value = (ValuePattern)text.GetCurrentPattern(ValuePattern.Pattern);
            Assert.Equal("one two", value.Current.Value);
            var document = (TextPattern)text.GetCurrentPattern(TextPattern.Pattern);
            document.DocumentRange.FindText("two", false, false).Select();
            Assert.Equal("two", document.GetSelection()[0].GetText(-1));
            value.SetValue("three");
            Assert.Equal("three", Program.Get(() => field.Text));

            // Everything at once, as a list.
            var request = new CacheRequest { TreeScope = TreeScope.Subtree };
            request.Add(AutomationElement.NameProperty);
            request.Add(SelectionItemPattern.Pattern);
            using (request.Activate())
            {
                var rows = window.FindFirst(TreeScope.Descendants, Is(AutomationElement.AutomationIdProperty, "list"));
                Assert.Equal(["a", "b", "c"], rows.CachedChildren.Cast<AutomationElement>().Select(c => c.Cached.Name));
                ((SelectionItemPattern)rows.CachedChildren[1].GetCachedPattern(SelectionItemPattern.Pattern)).Select();
            }
            Assert.Equal("b", Program.Get(() => list.SelectedItem));

            var combo = window.FindFirst(TreeScope.Descendants, Is(AutomationElement.AutomationIdProperty, "box"));
            var open = (ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            open.Expand();
            Until(() => open.Current.ExpandCollapseState == ExpandCollapseState.Expanded);
            Assert.Equal(2, combo.FindAll(TreeScope.Descendants, Is(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Count);
            open.Collapse();

            var slider = window.FindFirst(TreeScope.Descendants, Is(AutomationElement.AutomationIdProperty, "slider"));
            ((RangeValuePattern)slider.GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(7);
            Assert.Equal(7.0, slider.GetCurrentPropertyValue(RangeValuePattern.ValueProperty));

            var focus = 0;
            AutomationFocusChangedEventHandler moved = (_, _) => focus++;
            Automation.AddAutomationFocusChangedEventHandler(moved);
            text.SetFocus();
            button.SetFocus();
            Until(() => focus > 0);
            Assert.Equal(button, AutomationElement.FocusedElement);
            var place = button.Current.BoundingRectangle;
            var there = AutomationElement.FromPoint(new(place.X + 3, place.Y + 3));
            Assert.Equal(button, there.Current.ControlType == ControlType.Text ? TreeWalker.ControlViewWalker.GetParent(there) : there);
            Automation.RemoveAllEventHandlers();

            ((TransformPattern)window.GetCurrentPattern(TransformPattern.Pattern)).Move(50, 60);
            Assert.Equal((50, 60), Program.Get(() => (r.Window.Left, r.Window.Top)));
            var frame = (WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern);
            frame.SetWindowVisualState(WindowVisualState.Maximized);
            Assert.Equal(WindowState.Maximized, Program.Get(() => r.Window.WindowState));
            frame.Close();
            Until(() => AutomationElement.RootElement.FindFirst(TreeScope.Children, Is(AutomationElement.NameProperty, "Asked")) == null);
        }
        finally { Program.Do(() => r.Dispose()); }
    }
}
