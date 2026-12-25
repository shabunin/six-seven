using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SixSeven.Core;
using SixSeven.Host;
using SixSeven.Sdk.Tests;
using SixSeven.Tui;
using Key = SixSeven.Tui.Key;

namespace SixSeven.Terminal.Tests;

/// <summary>The app Scripts in a terminal, as it comes with the program.</summary>
public sealed class ScriptsApp : IDisposable
{
    /// <summary>Where Scripts keeps what is the user's own. This is what --data does.</summary>
    private const string Place = "SixSeven.Scripts";

    private readonly Terminal _terminal;
    private readonly string _folder = Directory.CreateTempSubdirectory("six-terminal-").FullName;
    private readonly object? _before = AppContext.GetData(Place);
    private readonly TraceListener[] _listeners = [.. Trace.Listeners.Cast<TraceListener>()];
    private readonly MainWindow _frame;

    public ScriptsApp(Terminal terminal)
    {
        _terminal = terminal;
        AppContext.SetData(Place, Path.Combine(_folder, "scripts"));
        // As the program does it. The editor does one thing that a debug build of WPF finds odd.
        Doubts.Listen();
        terminal.Screen.Resize(140, 44);
        _frame = terminal.Get(() =>
        {
            var frame = new MainWindow(new Settings(Path.Combine(_folder, "settings")), Path.Combine(_folder, "cache")) { WindowState = WindowState.Maximized };
            frame.Show();
            frame.Current.Show(ProjectWorkspace.Of(Sample.Open()));
            frame.Current.Start(frame.Current.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../ScriptStudio/debug/ScriptStudio.etsapp")))!);
            return frame;
        });
    }

    public void Dispose()
    {
        _terminal.Do(() =>
        {
            foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w != _frame).ToList()) w.Close();
            // Nobody is there to be asked about it.
            _frame.Current.Model!.File.Save(Path.Combine(_folder, "sample.knxproj"));
            _frame.Close();
        });
        AppContext.SetData(Place, _before);
        Trace.Listeners.Clear();
        Trace.Listeners.AddRange(_listeners);
        _terminal.Screen.Resize(Terminal.Columns, Terminal.Rows);
        Directory.Delete(_folder, true);
    }

    private string InProject => _terminal.Get(() => string.Join(", ", ProjectScripts.In(_frame.Current.Model!.File).Select(s => $"{s.Name}: {s.Code}")));

    private void Wait(string begin, string end)
    {
        bool IsThere(string all) => begin.Length == 0 ? all.Length == 0 : all.StartsWith(begin, StringComparison.Ordinal) && all.EndsWith(end, StringComparison.Ordinal);
        for (var i = 0; i < 250 && !IsThere(InProject); i++) Thread.Sleep(20);
        Assert.True(IsThere(InProject), InProject);
    }
    /// <summary>A person types when the field is there. A test has to wait for it.</summary>
    private void WaitForField()
    {
        for (var i = 0; i < 250 && !_terminal.Get(() => Keyboard.FocusedElement is TextBox); i++) Thread.Sleep(20);
        Assert.IsAssignableFrom<TextBox>(_terminal.Get(() => Keyboard.FocusedElement));
    }
    private void Control(string letter) => _terminal.Screen.Send(new KeyEvent(Key.Char, letter, KeyMods.Ctrl));

    [Fact]
    public void A_script_of_the_project_is_written_and_renamed()
    {
        // There is not room for all of it at once, and the code comes first.
        _terminal.Click("◧");
        _terminal.Until("○  Global Scripts");
        var (x, y) = _terminal.Find("▤  Project Scripts");
        var row = _terminal.Screen.Text.Split('\n')[y];
        Assert.True(row.IndexOf('+', x) is var plus && plus > x, _terminal.Screen.Text);
        _terminal.Click(plus, y);
        _terminal.Until("▤  Project script ⌄");
        _terminal.Press(Key.End, KeyMods.Ctrl);
        _terminal.Type("log(1);");
        _terminal.Until("log(1);");
        Control("s");
        Wait("New script: /**\n * @name New script\n", "log(1);");
        _terminal.Gone("None yet. They go with");

        // The name is written in the list, and the one in the text goes along.
        _terminal.Click("<> New script");
        _terminal.Press(Key.F2);
        WaitForField();
        _terminal.Type("Rooms");
        _terminal.Press(Key.Enter);
        Wait("Rooms: /**\n * @name Rooms\n", "log(1);");
        _terminal.Until("▤  Rooms ×");
        _terminal.Click("<> Rooms");
        _terminal.Press(Key.Delete);
        Wait("", "");
        _terminal.Until("None yet. They go with");
    }
}
