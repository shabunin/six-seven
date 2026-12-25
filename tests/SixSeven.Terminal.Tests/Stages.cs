using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Key = SixSeven.Tui.Key;

namespace SixSeven.Terminal.Tests;

/// <summary>Windows on a desktop of their own that are seen in a page, in a terminal.</summary>
public class Stages(Terminal terminal)
{
    [Fact]
    public void AStageIsSeenInAPageAndTakenOver()
    {
        TextBox box = null!, own = null!;
        Portable.StageView view = null!;
        var stage = new Portable.StageThread("Play", 60, 15);
        stage.Dispatcher.Invoke(() =>
        {
            var button = new Button { Content = "Clear", HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (_, _) => { if (MessageBox.Show("Remove all lamps?", "Gateway", MessageBoxButton.YesNo) == MessageBoxResult.Yes) box.Clear(); };
            new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                Content = new StackPanel { Children = { new TextBlock { Text = "Lamps of the office" }, (box = new TextBox { Text = "five" }), button } },
            }.Show();
        });
        var w = terminal.Show(() =>
        {
            view = new Portable.StageView(stage.Stage);
            DockPanel.SetDock(own = new TextBox { Text = "mine" }, Dock.Top);
            return new DockPanel { Children = { own, view } };
        });
        try
        {
            terminal.Until("Lamps of the office");
            var (x, y) = terminal.Find("Lamps of the office");
            Assert.Equal((0, terminal.Find("mine").Y + 1), (x, y));
            // Looking on, the mouse of the user does nothing there.
            terminal.Click("Clear");
            // Somebody works there.
            var at = stage.Dispatcher.Invoke(() => box.PointToScreen(new(3 * 8, 0)));
            stage.Stage.PressMouse(0, true, (int)at.X, (int)at.Y);
            stage.Stage.PressMouse(0, false, (int)at.X, (int)at.Y);
            stage.Stage.Type("ty-");
            terminal.Until(rows => rows.Any(static r => r.Contains("ty-")), "What was typed there");
            Assert.False(terminal.Get(() => view.IsForUser));
            // Taken over, it is a page as any other.
            terminal.Do(() => view.IsForUser = true);
            terminal.Click("Clear");
            terminal.Until("Remove all lamps?");
            terminal.Click("No");
            terminal.Gone("Remove all lamps?");
            terminal.Click("Clear");
            terminal.Until("Remove all lamps?");
            terminal.Click("Yes");
            terminal.Gone("ty-");
            var (bx, by) = terminal.Find("Lamps of the office");
            terminal.Click(bx + 2, by + 1);
            terminal.Until(_ => terminal.Screen.Cursor == (bx, by + 1), "The cursor");
            terminal.Type("six");
            terminal.Until("six");
            terminal.Until(_ => terminal.Screen.Cursor == (bx + 3, by + 1), "The cursor behind it");
            terminal.Press(Key.Backspace);
            terminal.Gone("six");
            Assert.Equal("si", stage.Dispatcher.Invoke(() => box.Text));
            // It goes with the keys.
            terminal.Click("mine");
            terminal.Until(_ => terminal.Screen.Cursor is (_, var line) && line == by - 1, "The cursor in the other field");
            // Its place gets other measures.
            terminal.Do(() => DockPanel.SetDock(own, Dock.Left));
            terminal.Until(rows => Array.FindIndex(rows, static r => r.Contains("Lamps of the office")) is var row and >= 0 && rows[row].Contains("mine"), "Both beside each other");
        }
        finally
        {
            terminal.Close(w);
            stage.End();
        }
        Assert.True(SpinWait.SpinUntil(() => stage.Over.IsCompleted, 5000));
    }

    /// <summary>Letters cannot be made smaller. So the part of a large window is shown where somebody is at work.</summary>
    [Fact]
    public void OfALargeWindowThePartWithTheMouseIsSeen()
    {
        var stage = new Portable.StageThread("Play", 50, 12);
        Button near = null!, far = null!;
        stage.Dispatcher.Invoke(() =>
        {
            near = new Button { Content = "Near", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            far = new Button { Content = "Far", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Content = new Grid { Children = { near, far } } }.Show();
        });
        Assert.True(stage.Stage.Enlarge(110, 40));
        stage.Stage.ShowsMouse = true;
        var w = terminal.Show(() => new Portable.StageView(stage.Stage), 50, 12);
        void Go(Button to)
        {
            var at = stage.Dispatcher.Invoke(() => to.PointToScreen(new(8, 0)));
            stage.Stage.MoveMouse((int)at.X, (int)at.Y);
        }
        try
        {
            Go(near);
            terminal.Until("Near");
            Assert.DoesNotContain("Far", terminal.Screen.Text);
            Go(far);
            terminal.Until("Far");
            terminal.Gone("Near");
            Go(near);
            terminal.Until("Near");
        }
        finally
        {
            terminal.Close(w);
            stage.End();
        }
        Assert.True(SpinWait.SpinUntil(() => stage.Over.IsCompleted, 5000));
    }
}
