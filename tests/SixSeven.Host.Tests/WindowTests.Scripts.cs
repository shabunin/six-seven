using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using SixSeven.Core;
using Portable.Windows;
using Window = System.Windows.Window;

namespace SixSeven.Host.Tests;

// The app Scripts as it comes with the program: in its panel, with its own keys.
public sealed partial class WindowTests
{
    private const int F5Key = 0x74, F9Key = 0x78;

    /// <summary>Starts Scripts. What it saves goes into the folder of the test, and not to the scripts of the user.</summary>
    private void WithScripts(Action<ProjectView.WorkPanel, FrameworkElement> test) => WithScriptsFolder(() => With(() =>
    {
        Open();
        var page = _window.Start(AddScripts())!;
        Settle();
        Assert.False(page.HasFailed, string.Join("\n", Logged));
        var editor = (FrameworkElement)page.UI!.FindName("Editor");
        ClickAt(editor.PointToScreen(new Point(200, 60)));
        Settle();
        Assert.True(editor.IsKeyboardFocusWithin);
        test(page.Panel!, editor);
        Assert.DoesNotContain(Logged, l => l.StartsWith("WARN", StringComparison.Ordinal) || l.StartsWith("ERROR", StringComparison.Ordinal));
    }));

    /// <summary>The global scripts are in the folder of the test and not in that of the user.</summary>
    private void WithScriptsFolder(Action test)
    {
        const string folder = "SixSeven.Scripts";
        var before = AppContext.GetData(folder);
        var listeners = Trace.Listeners.Cast<TraceListener>().ToArray();
        // This is what --data does.
        AppContext.SetData(folder, Path.Combine(_folder, "scripts"));
        // As the program does it. The editor does one thing that a debug build of WPF finds odd.
        Doubts.Listen();
        try { test(); }
        finally
        {
            AppContext.SetData(folder, before);
            Trace.Listeners.Clear();
            Trace.Listeners.AddRange(listeners);
        }
    }

    private AppPackage AddScripts() => _window.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../ScriptStudio/debug/ScriptStudio.etsapp")))!;

    private static string TextOf(FrameworkElement editor) => (string)editor.GetType().GetProperty("Text")!.GetValue(editor)!;
    private static void Write(FrameworkElement editor, string text) { editor.GetType().GetProperty("Text")!.SetValue(editor, text); Settle(); }
    private string[] Scripts => Directory.Exists(Path.Combine(_folder, "scripts")) ? Directory.GetFiles(Path.Combine(_folder, "scripts"), "*.js", SearchOption.AllDirectories) : [];

    /// <summary>The buttons at the top are for the device in the other panel. But who types goes on with the text.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void Scripts_has_its_keys_also_when_another_panel_was_used_last(bool hasOwnWindow) => WithScripts((panel, editor) =>
    {
        _frame.Height = 1000;
        Second.Name = "Changed";
        Settle();
        var topology = _window.OpenPanel("Topology", Dock.Top);
        foreach (var n in NodesOf(topology.Project!.Outline)) n.IsExpanded = true;
        if (hasOwnWindow)
        {
            _window.FloatOrDock(topology);
            Settle();
            (topology.Floating!.Left, topology.Floating.Top) = (_frame.Left + _frame.ActualWidth, _frame.Top);
        }
        Settle();
        ClickLine(topology.Project.Outline, "1.1.2");
        ClickAt(editor.PointToScreen(new Point(160, 40)));
        Settle();
        var before = TextOf(editor);
        Type("x");
        if (hasOwnWindow)
        {
            ClickLine(topology.Project.Outline, "1.1.2");
            OpenAndCloseAList();
        }
        // This click leaves the keyboard where it is.
        else Click(Below(topology.Project.List).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>().First(h => h is { IsVisible: true, Column: not null }));
        Settle();
        Assert.Equal(("Topology", true), (_window.Breadcrumb.Text, editor.IsKeyboardFocusWithin));
        Assert.NotEqual(before, TextOf(editor));
        Press('Z', true);
        Assert.Equal((before, "Changed"), (TextOf(editor), Second.Name));
        Assert.Equal("Scripts", _window.Breadcrumb.Text);
    });

    [Fact]
    public void Scripts_has_keys_of_its_own() => WithScripts((panel, editor) =>
    {
        Second.Name = "Changed";
        Settle();
        Assert.True(_window.SaveItem.IsEnabled);
        Write(editor, "log(\"kept\");\n");
        Chord(SKey, ControlKey);
        // The script is saved, and the project is not.
        Assert.Contains("kept", File.ReadAllText(Assert.Single(Scripts)));
        Assert.True(_window.Model!.File.IsChanged);
        // Undo ends with the text, and does not go on in the project.
        Type("x");
        Assert.Contains("x", TextOf(editor));
        for (var i = 0; i < 6; i++) Chord('Z', ControlKey);
        Assert.Equal("Changed", Second.Name);
        // A new script, and no new project.
        var tabs = (PageTabs)((FrameworkElement)_window.WorkPanels.Single(p => p == panel).App!.UI!).FindName("Tabs");
        var count = tabs.Items.Count;
        Chord('N', ControlKey);
        Assert.Equal(count + 1, tabs.Items.Count);
        Assert.DoesNotContain(_frame.OwnedWindows.Cast<Window>(), w => w.IsVisible);
        CaptureDemo(_frame, "scripts-panel");
        // What Scripts does not use works as everywhere.
        Chord('T', ControlKey);
        Assert.Equal(2, _window.WorkCount);
        _window.Tree.Focus();
        Chord('Z', ControlKey);
        Assert.Equal("Two channels", Second.Name);
    });

    /// <summary>A script of the project goes with its file, and the undo of the project knows it.</summary>
    [Fact]
    public void Scripts_of_a_project_are_saved_with_it() => WithScripts((panel, editor) =>
    {
        Assert.True(Sees("Project Scripts"));
        Click(Below(panel.App!.UI!).OfType<Button>().Single(b => b.IsVisible && b.ToolTip is "New project script"));
        Write(editor, "/** @name Rooms */\nlog(\"kept in the project\");\n");
        Settle(450);
        Chord(SKey, ControlKey);
        Assert.Empty(Scripts);
        var file = _window.Model!.File;
        Assert.Equal(("Add script “Rooms”", true), (file.History.Undoable[^1].Description, file.IsChanged));
        CaptureDemo(_frame, "scripts-project");
        var path = Path.Combine(_folder, "with-scripts.knxproj");
        file.Archive.Save(path, false);
        using (var again = KnxProject.Open(path)) Assert.Contains("kept in the project", Assert.Single(ProjectScripts.In(again)).Code);
        // Outside of the editor undo takes it back, and what was written is still there.
        Select("1.1.1");
        Menu("Edit", "_Undo");
        Settle();
        Assert.Empty(ProjectScripts.In(file));
        Assert.Contains("kept in the project", TextOf(editor));
        Menu("Edit", "_Redo");
        Settle();
        Assert.Single(ProjectScripts.In(file));
    });

    [Fact]
    public void Scripts_asks_before_what_was_not_saved_is_lost() => WithScripts((panel, editor) =>
    {
        Write(editor, "log(1);\n");
        var asked = new List<string>();
        try
        {
            HiddenHost.Answer = text => { asked.Add(text); return 2; };
            Chord(WKey, ControlKey);
            Assert.Contains("is not saved", Assert.Single(asked));
            Assert.Same(panel, Assert.Single(_window.WorkPanels));
            Assert.Equal("log(1);\n", TextOf(editor).ReplaceLineEndings("\n"));
            HiddenHost.Answer = text => { asked.Add(text); return 1; };
            Chord(WKey, ControlKey);
            Assert.Equal(2, asked.Count);
            Assert.Empty(_window.WorkPanels);
            Assert.Equal(1, _window.WorkCount);
        }
        finally { HiddenHost.Answer = null; }
    });

    [Fact]
    public void A_script_in_a_floating_panel_ends_before_the_main_window() => WithScripts((panel, editor) =>
    {
        _window.FloatOrDock(panel);
        Settle();
        var window = panel.Floating!;
        Write(editor, "const g = project.addGroup(\"9\", \"Nine\");\nlog(\"after\");\n");
        ClickAt(editor.PointToScreen(new Point(200, 28)));
        Chord(F9Key);
        var strip = (TextBlock)((FrameworkElement)panel.App!.UI!).FindName("StripText");
        var (seen, during) = (false, "");
        Exception? error = null;
        editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.SystemIdle, () =>
        {
            try
            {
                during = _window.Model!.File.Data.ToString();
                _frame.Close();
                seen = _frame.IsVisible && window.IsVisible;
            }
            catch (Exception e) { error = e; }
        });
        Press(F5Key);
        Settle(300);
        Assert.Null(error);
        Assert.Contains("Nine", during);
        Assert.True(seen);
        Assert.Contains("The script was stopped.", strip.Text);
        // What it had done is taken back, and the project is as it was.
        Assert.DoesNotContain("Nine", _window.Model!.File.Data.ToString());
        Assert.True(panel.Floating!.IsVisible);
        // Now nothing keeps the window any more, but the script that was not saved.
        HiddenHost.Answer = text => text.StartsWith("Save the changes", StringComparison.Ordinal) ? 7 : 1;
        try { _frame.Close(); } finally { HiddenHost.Answer = null; }
        Assert.False(_frame.IsVisible);
        Assert.False(window.IsVisible);
    });
}
