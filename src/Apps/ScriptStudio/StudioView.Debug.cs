using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SixSeven.Scripting;

namespace ScriptStudio;

/// <summary>Stopping in a script, and the console.</summary>
public partial class StudioView
{
    private readonly HashSet<string> _opened = [];
    private readonly List<string> _watched = [], _history = [];
    private ScriptDebug? _breaks;
    private ScriptPause? _pause;
    private DispatcherFrame? _frame;
    private ScriptStep _step;
    private OpenScript? _ran;
    private int _back;

    // ------------------------------------------------------------ where it stops

    private void SwitchBreak(int line)
    {
        Current?.Switch(line);
        BreaksChanged(this, null);
    }

    /// <summary>The breaks of the script that runs, and of others that are open and that it may import.</summary>
    private List<ScriptBreak> Breaks(OpenScript run) => [.. _open.Where(o => o == run || o.Origin != null).SelectMany(o => o.Breaks.Where(b => b is { IsOn: true, Line: > 0 }).Select(b => new ScriptBreak(b.Line, o == run ? null : o.Origin, b.Condition, b.Message)))];

    private void BreaksChanged(object sender, RoutedEventArgs? e)
    {
        _code.Margin.InvalidateVisual();
        if (_breaks != null && _ran != null) _breaks.Breaks = Breaks(_ran);
    }

    private Break? _asked;
    private void AskBreak(int line)
    {
        if (Current is not { } s || ScriptRunner.BreakLine(s.Document.Text, line) is not { } at) return;
        _asked = s.Breaks.FirstOrDefault(b => b.Line == at) ?? s.Switch(at);
        BreaksChanged(this, null);
        (BreakTitle.Text, BreakWhen.Text, BreakTells.Text) = ($"Line {at}", _asked?.Condition ?? "", _asked?.Message ?? "");
        BreakPopup.IsOpen = true;
        BreakWhen.Focus();
    }
    private void BreakKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) BreakDone(sender, e); else if (e.Key == Key.Escape) BreakPopup.IsOpen = false; }
    private void BreakDone(object sender, RoutedEventArgs e)
    {
        static string? Given(TextBox b) => b.Text.Trim() is { Length: > 0 } t ? t : null;
        if (_asked != null) (_asked.Condition, _asked.Message) = (Given(BreakWhen), Given(BreakTells));
        BreakPopup.IsOpen = false;
        BreaksChanged(this, null);
    }

    // ------------------------------------------------------------ while it has stopped

    /// <summary>Called by the script when it stops. It waits in here, and the window lives on.</summary>
    private ScriptStep Paused(ScriptPause p)
    {
        (_pause, _frame, _step) = (p, new(), ScriptStep.Continue);
        (RunCommands.Visibility, StepCommands.Visibility) = (Visibility.Collapsed, Visibility.Visible);
        Side.SelectedIndex = 2;
        _isLibraryFirst = false;
        Arrange();
        FrameList.ItemsSource = p.Frames;
        FrameList.SelectedIndex = 0;
        ShowPause();
        ShowResult();
        try { Dispatcher.PushFrame(_frame); }
        finally
        {
            (_pause, _frame) = (null, null);
            (RunCommands.Visibility, StepCommands.Visibility) = (Visibility.Visible, Visibility.Collapsed);
            (FrameList.ItemsSource, VariableTree.ItemsSource, WatchTree.ItemsSource) = (null, null, null);
            DebugHint.Visibility = Visibility.Visible;
            Arrange();
            ShowPlace();
        }
        return _step;
    }

    private void Go(ScriptStep step)
    {
        KeysToEditor();
        if (_frame == null) return;
        _step = step;
        _frame.Continue = false;
    }
    private void Continue(object sender, RoutedEventArgs e) => Go(ScriptStep.Continue);
    private void StepOver(object sender, RoutedEventArgs e) => Go(ScriptStep.Over);
    private void StepInto(object sender, RoutedEventArgs e) => Go(ScriptStep.Into);
    private void StepOut(object sender, RoutedEventArgs e) => Go(ScriptStep.Out);

    private int Frame => Math.Max(0, FrameList.SelectedIndex);
    private void ShowFrame(object sender, SelectionChangedEventArgs e) { if (_pause != null && FrameList.SelectedIndex >= 0) ShowPause(); }

    private void ShowPause()
    {
        if (_pause is not { } p) return;
        DebugHint.Visibility = Visibility.Collapsed;
        var at = p.Frames[Frame];
        if (at.File == null) Tabs.SelectedItem = _ran; else Open(_scripts.At(at.File));
        var scopes = p.Scopes(Frame).Select(s => new ValueNode(s.Name, s.Variables, _opened));
        VariableTree.ItemsSource = p.Returned is { } r && Frame == 0 ? scopes.Prepend(new("Return value", [r], _opened)).ToList() : scopes.ToList();
        Look();
        ShowPlace();
    }

    private void Look() => WatchTree.ItemsSource = _pause == null ? null : _watched.Select(w => new ValueNode(_pause.Evaluate(w), _opened, "watch", w)).ToList();
    private void AddWatch(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || WatchBox.Text.Trim() is not { Length: > 0 } text) return;
        _watched.Add(text);
        WatchBox.Text = "";
        Look();
    }
    private void WatchKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || WatchTree.SelectedItem is not ValueNode n) return;
        _watched.Remove(n.Name);
        Look();
    }

    /// <summary>Marks the line where the script has stopped, when that script is the one in the editor.</summary>
    private void ShowPlace()
    {
        var at = _pause?.Frames[Frame];
        var isHere = at != null && (at.File == null ? Current == _ran : Current?.Origin == at.File);
        _code.Ask = isHere && Frame == 0 ? e => _pause?.Evaluate(e) : null;
        _code.Stop(isHere ? at!.Line : null, isHere ? Beside(at!.Line) : null);
    }

    /// <summary>The values of the variables, by the lines where they got their names.</summary>
    private Dictionary<int, string> Beside(int line)
    {
        var found = new Dictionary<int, string>();
        var seen = new HashSet<string>();
        foreach (var v in _pause!.Scopes(Frame).SelectMany(s => s.Variables))
        {
            if (v.Kind is ValueKind.Function || v.Text == "not initialized" || !seen.Add(v.Name)) continue;
            var name = $@"(?<![\w$.]){Regex.Escape(v.Name)}(?![\w$])";
            var made = new Regex($@"\b(?:const|let|var)\s+(?:{name}|[\[{{][^=]*{name})|{name}\s*=>|\([^()]*{name}[^()]*\)\s*=>|\bfunction\b[^()]*\([^()]*{name}", RegexOptions.None, TimeSpan.FromMilliseconds(200));
            for (var i = Math.Min(line, Editor.Document.LineCount); i > 0; i--)
            {
                if (!made.IsMatch(Editor.Document.GetText(Editor.Document.GetLineByNumber(i)))) continue;
                found[i] = found.TryGetValue(i, out var others) ? $"{others}   {v}" : v.ToString();
                break;
            }
        }
        return found;
    }

    // ------------------------------------------------------------ the console

    private void Tell(RowKind kind, string text, ScriptValue? value = null)
    {
        _rows.Add(new(kind, text, value));
        if (_rows.Count > 5000) _rows.RemoveAt(0);
        ConsoleList.ScrollIntoView(_rows[^1]);
    }
    private void Tell(ScriptLine l) => Tell(l.Kind switch { LineKind.Warning => RowKind.Warning, LineKind.Error => RowKind.Error, _ => RowKind.Info }, l.Text);

    private void ConsoleKey(object sender, KeyEventArgs e)
    {
        // The list of what can be written has the keys first. A name that is there as a whole needs no list, though.
        if (_input.IsOffering && !(e.Key == Key.Enter && _input.IsWritten())) return;
        switch (e.Key, Keyboard.Modifiers)
        {
            case (Key.Enter, ModifierKeys.None): RunLine(ConsoleInput.Text); break;
            case (Key.Up, ModifierKeys.None) when ConsoleInput.TextArea.Caret.Line == 1 && _back < _history.Count: Recall(_back + 1); break;
            case (Key.Down, ModifierKeys.None) when ConsoleInput.TextArea.Caret.Line == ConsoleInput.LineCount && _back > 0: Recall(_back - 1); break;
            case (Key.L, ModifierKeys.Control): _rows.Clear(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Recall(int back)
    {
        _back = back;
        ConsoleInput.Text = back == 0 ? "" : _history[^back];
        ConsoleInput.CaretOffset = ConsoleInput.Text.Length;
    }

    /// <summary>Runs a line: at the place where a script has stopped, or for itself.</summary>
    public void RunLine(string line)
    {
        line = line.Trim();
        if (line.Length == 0 || _running != null && _pause == null) return;
        Recall(0);
        if (_history.LastOrDefault() != line) _history.Add(line);
        Tell(RowKind.Input, line);
        if (_pause != null)
        {
            var v = _pause.Evaluate(line);
            Tell(v.Kind == ValueKind.Error ? RowKind.Error : RowKind.Result, v.Text, v);
            // It may have changed something.
            ShowPause();
            ShowResult();
            return;
        }
        ScriptResult r;
        using (_running = new())
        using (new Lock(this, Refused, End))
        {
            StopButton.IsEnabled = true;
            try { r = _console.Run(new(line) { Selection = Selected, Cancellation = _running.Token, Pulse = Breathe, Written = l => Tell(l), Cleared = _rows.Clear, Bus = Access }); }
            finally { (_running, StopButton.IsEnabled) = (null, false); }
        }
        if (_isStale) Refresh();
        if (r.Error is { } e) Tell(RowKind.Error, e.Message);
        else if (r.Object is { Text: not "undefined" } value) Tell(RowKind.Result, value.Text, value);
        if (!r.IsApplied) return;
        foreach (var c in r.Changes.Take(5)) Tell(RowKind.Change, c.ToString());
        if (r.ChangeCount > 5) Tell(RowKind.Change, $"and {r.ChangeCount - 5} more");
        _last = _project.UndoManager.UndoMarkers.FirstOrDefault();
        UndoButton.IsEnabled = IsLastStep;
    }
}
