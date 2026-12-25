using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SixSeven.Tui;
using Key = SixSeven.Tui.Key;

namespace SixSeven.Terminal.Tests;

public sealed class Windows(Terminal terminal)
{
    [Fact]
    public void AWindowIsDraggedByItsTitle()
    {
        var w = terminal.Show(static () => new TextBlock { Text = "Inside" }, 30, 8);
        Assert.Equal((1, 1), terminal.Find("Inside"));
        terminal.Screen.Send(new MouseEvent(MouseKind.Down, 5, 0, MouseButton.Left));
        terminal.Screen.Send(new MouseEvent(MouseKind.Drag, 15, 4, MouseButton.Left));
        terminal.Screen.Send(new MouseEvent(MouseKind.Up, 15, 4, MouseButton.Left));
        terminal.Until(_ => terminal.Find("Inside") == (11, 5), "The window at its new place");
        Assert.Equal((80d, 64d), terminal.Get(() => (w.Left, w.Top)));
        // The corner makes it bigger.
        terminal.Screen.Send(new MouseEvent(MouseKind.Down, 39, 11, MouseButton.Left));
        terminal.Screen.Send(new MouseEvent(MouseKind.Drag, 49, 13, MouseButton.Left));
        terminal.Screen.Send(new MouseEvent(MouseKind.Up, 49, 13, MouseButton.Left));
        terminal.Until(static rows => rows[13].EndsWith('┘') && rows[13].Length == 50, "The bigger window");
        Assert.Equal((320d, 160d), terminal.Get(() => (w.ActualWidth, w.ActualHeight)));
        // The cross closes it.
        terminal.Click(47, 4);
        terminal.Gone("Inside");
    }

    [Fact]
    public async Task ADialogIsAnswered()
    {
        var w = terminal.Show(static () => new TextBlock { Text = "Below" });
        terminal.Until("Below");
        var answer = terminal.Program.InvokeAsync(() => MessageBox.Show(w, "Replace it?", "File", MessageBoxButton.YesNo, MessageBoxImage.Question));
        terminal.Until("Replace it?");
        terminal.Click("No");
        terminal.Gone("Replace it?");
        Assert.Equal(MessageBoxResult.No, await answer.Task);
        answer = terminal.Program.InvokeAsync(() => MessageBox.Show(w, "Once more?", "File", MessageBoxButton.YesNo, MessageBoxImage.Question));
        terminal.Until("Once more?");
        terminal.Press(Key.Enter);
        Assert.Equal(MessageBoxResult.Yes, await answer.Task);
        terminal.Close(w);
    }

    [Fact]
    public async Task FilesAreChosenInAWindow()
    {
        var folder = Directory.CreateTempSubdirectory("six-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "houses"));
            File.WriteAllText(Path.Combine(folder, "houses", "one.knxproj"), "");
            File.WriteAllText(Path.Combine(folder, "houses", "other.txt"), "");
            var w = terminal.Show(static () => new TextBlock { Text = "Below" });
            var open = new OpenFileDialogCall(w, folder);
            var chosen = terminal.Program.InvokeAsync(open.Show);
            terminal.Click("houses");
            terminal.Press(Key.Enter);
            terminal.Until("one.knxproj");
            Assert.DoesNotContain("other.txt", terminal.Screen.Text);
            terminal.Click("one.knxproj");
            terminal.Press(Key.Enter);
            Assert.Equal(Path.Combine(folder, "houses", "one.knxproj"), await chosen.Task);

            // Saving gives the name its ending and asks before it replaces a file.
            var save = terminal.Program.InvokeAsync(() =>
            {
                var d = new SaveFileDialog { InitialDirectory = folder, FileName = "list", DefaultExt = "csv", Filter = "CSV|*.csv" };
                return d.ShowDialog(w) == true ? d.FileName : "";
            });
            terminal.Until("Save");
            terminal.Press(Key.Enter);
            Assert.Equal(Path.Combine(folder, "list.csv"), await save.Task);
            terminal.Close(w);
        }
        finally { Directory.Delete(folder, true); }
    }

    private sealed record OpenFileDialogCall(Window Owner, string Folder)
    {
        public string Show()
        {
            var d = new OpenFileDialog { InitialDirectory = Folder, Filter = "ETS projects|*.knxproj|All files|*.*" };
            return d.ShowDialog(Owner) == true ? d.FileName : "";
        }
    }

    [Fact]
    public void AWindowFollowsTheTerminal()
    {
        var w = terminal.Show(static () => new TextBlock { Text = "Right", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom });
        Assert.Equal((75, 23), terminal.Find("Right"));
        terminal.Screen.Resize(60, 20);
        terminal.Until(_ => terminal.Find("Right") == (55, 19), "The smaller window");
        terminal.Screen.Resize(Terminal.Columns, Terminal.Rows);
        terminal.Until(_ => terminal.Find("Right") == (75, 23), "The window as it was");
        terminal.Close(w);
    }
}
