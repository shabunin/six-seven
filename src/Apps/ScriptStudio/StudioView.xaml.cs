using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using Knx.Ets.Common.Types.Interfaces;
using ICSharpCode.AvalonEdit.Search;
using Microsoft.Win32;
using SixSeven.Scripting;
using SixSeven.Scripting.Binding;

namespace ScriptStudio;

/// <summary>Where scripts are written, tried and applied.</summary>
public partial class StudioView : UserControl
{
    /// <summary>A line of the reference, under its heading.</summary>
    private sealed record Known(string Group, string Name, string Signature, string Text);

    private readonly Project _project;
    private readonly SavedScripts _scripts;
    private readonly ScriptRunner _runner;
    private readonly Code _code, _input;
    private readonly ScriptConsole _console;
    private readonly ObservableCollection<ConsoleRow> _rows = [];
    private readonly ObservableCollection<OpenScript> _open = [];
    private readonly DispatcherTimer _headers = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private CancellationTokenSource? _running;
    private IUndoMarker? _last;
    private readonly SearchPanel _find;

    public StudioView(Project project, ScriptLibrary? library = null)
    {
        library ??= new();
        (_project, _scripts, _shelves) = (project, new(project, library), Shelves(library.Folder));
        (_runner, _console) = (new(project, library), new(project, library));
        InitializeComponent();
        _code = new(Editor);
        _code.Margin.Breaks = () => Current?.Breaks ?? [];
        _code.Margin.Clicked = SwitchBreak;
        _code.Margin.Asked = AskBreak;
        _input = new(ConsoleInput, false) { Before = () => _pause == null ? _console.Before : Editor.Document.GetText(0, Editor.Document.GetLineByNumber(Math.Min(_pause.Line, Editor.Document.LineCount)).Offset) };
        Dress();
        Looks.Follow(this, _ => Dress());
        ConsoleInput.PreviewKeyDown += ConsoleKey;
        ConsoleInput.TextChanged += (_, _) => ConsoleHint.Visibility = ConsoleInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ConsoleList.ItemsSource = _rows;
        Tabs.ItemsSource = _open;
        ReferenceList.ItemsSource = Grouped(TypeScript.Types.Prepend(TypeScript.Globals).SelectMany(t => t.Members.Select(m => new Known(t == TypeScript.Globals ? "Everywhere" : t.Name, m.Name, m.Signature, m.Text))));
        _headers.Tick += (_, _) => { _headers.Stop(); Current?.ReadHeader(); ShowInputs(); };
        Editor.TextChanged += (_, _) => { _headers.Stop(); _headers.Start(); };
        _find = SearchPanel.Install(Editor);
        // Its frame takes the system colour for text, which is too strong in dark. Some themes use the same name for real text, and that keeps its colour.
        _find.SetResourceReference(BorderBrushProperty, Looks.Key("Edge"));
        var frame = new SolidColorBrush();
        BindingOperations.SetBinding(frame, SolidColorBrush.ColorProperty, new Binding("BorderBrush.Color") { Source = _find });
        _find.Resources[SystemColors.WindowTextBrushKey] = frame;
        foreach (var type in new[] { typeof(TextBox), typeof(CheckBox) })
            _find.Resources[type] = new Style(type) { Setters = { new Setter(ForegroundProperty, new DynamicResourceExtension(SystemColors.ControlTextBrushKey)), new Setter(VerticalContentAlignmentProperty, VerticalAlignment.Center) } };
        PreviewKeyDown += Keys;
        KeyDown += KeepUndo;
        SizeChanged += (_, _) => Arrange();
        Parts.SizeChanged += (_, _) => ShareHeight();
        Open(null);
        Refresh();
        _watch = _scripts.Watch(Ask);
        // The files of the global ones may have changed while somebody was somewhere else.
        IsKeyboardFocusWithinChanged += (_, _) => { if (IsKeyboardFocusWithin) Ask(); };
    }

    /// <summary>What is selected in the program, for scripts that ask.</summary>
    public IReadOnlyList<DomObject> Selected { get; set; } = [];
    private OpenScript? Current => Tabs.SelectedItem as OpenScript;

    private static ICollectionView Grouped<T>(IEnumerable<T> all)
    {
        var view = new ListCollectionView(all.ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
        return view;
    }

    private void Keys(object sender, KeyEventArgs e)
    {
        Action? work = (e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers) switch
        {
            (Key.F5, ModifierKeys.None) when _frame != null => () => Go(ScriptStep.Continue),
            (Key.F10, ModifierKeys.None) when _frame != null => () => Go(ScriptStep.Over),
            (Key.F11, ModifierKeys.None) when _frame != null => () => Go(ScriptStep.Into),
            (Key.F11, ModifierKeys.Shift) => () => Go(ScriptStep.Out),
            (Key.F10 or Key.F11, ModifierKeys.None) => () => Run(ScriptMode.Trial, true),
            (Key.F9, ModifierKeys.None) => () => SwitchBreak(Editor.TextArea.Caret.Line),
            (Key.F5, ModifierKeys.None) => () => Run(ScriptMode.Trial),
            (Key.F5, ModifierKeys.Control) => () => Run(ScriptMode.Apply),
            (Key.F5, ModifierKeys.Shift) => End,
            (Key.S, ModifierKeys.Control) => () => Save(this, e),
            (Key.S, ModifierKeys.Control | ModifierKeys.Shift) => SaveAll,
            (Key.N, ModifierKeys.Control) => () => New(this, e),
            (Key.O, ModifierKeys.Control) => FindScript,
            (Key.F, ModifierKeys.Control) => Find,
            (Key.F3, ModifierKeys.None) when !_find.IsClosed => _find.FindNext,
            (Key.F3, ModifierKeys.Shift) when !_find.IsClosed => _find.FindPrevious,
            (Key.F4, ModifierKeys.Control) when Current is { } s => () => Close(s),
            (Key.PageUp, ModifierKeys.Control) => () => Turn(-1),
            (Key.PageDown, ModifierKeys.Control) => () => Turn(1),
            _ => null,
        };
        if (work == null) return;
        e.Handled = true;
        work();
    }

    /// <summary>Undo in a text ends with the text. It does not go on in the project, as it would in the rest of the program.</summary>
    private void KeepUndo(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Z or Key.Y && Keyboard.Modifiers is ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)
            && (Editor.IsKeyboardFocusWithin || ConsoleInput.IsKeyboardFocusWithin)) e.Handled = true;
    }

    private void Find()
    {
        // What is marked is what one looks for.
        if (Editor.SelectionLength > 0 && !Editor.SelectedText.Contains('\n')) _find.SearchPattern = Editor.SelectedText;
        _find.Open();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, _find.Reactivate);
    }

    private void FindScript()
    {
        if (LibraryColumn.Width.Value == 0) SwitchLibrary(this, new());
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { LibraryFilter.Focus(); LibraryFilter.SelectAll(); });
    }

    /// <summary>Goes to the script beside this one, and from the last to the first.</summary>
    private void Turn(int by)
    {
        Tabs.SelectedIndex = (Tabs.SelectedIndex + by + _open.Count) % _open.Count;
        Editor.Focus();
    }

    // ------------------------------------------------------------ the scripts that are open

    private void CloseTab(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is OpenScript s) Close(s);
    }

    private void Close(OpenScript s) { if (!s.IsChanged || IsYes("Close", $"\"{s.Title}\" is not saved. Close it all the same?")) Remove(s); }

    private void Remove(OpenScript s)
    {
        _open.Remove(s);
        if (_open.Count == 0) New(this, new()); else if (Tabs.SelectedItem == null) Tabs.SelectedIndex = 0;
    }

    /// <summary>The panel is gone, and hears of no changes any more.</summary>
    internal void Leave()
    {
        End();
        _watch.Dispose();
    }

    /// <summary>Asks before scripts are lost that were not saved.</summary>
    internal bool MayClose()
    {
        var lost = _open.Where(s => s.IsChanged).Select(s => $"\"{s.Title}\"").ToList();
        return lost.Count == 0 || MessageBox.Show($"{string.Join(", ", lost)} {(lost.Count == 1 ? "is" : "are")} not saved. Close Scripts all the same?", "Close", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
    }

    // ------------------------------------------------------------ what is seen

    private void ShowChosen(object sender, SelectionChangedEventArgs e)
    {
        if (Current is not { } s) return;
        DataContext = s;
        Editor.Document = s.Document;
        ShowWhere();
        ShowPlace();
        ShowInputs();
        ShowResult();
    }

    private void ShowInputs() => NoInputs.Visibility = InputExample.Visibility = Current?.HasInputs == true ? Visibility.Collapsed : Visibility.Visible;
    private void ShowSide(object sender, SelectionChangedEventArgs e)
    {
        if (ReferencePart == null) return;
        var parts = new FrameworkElement[] { InputsPart, ReferencePart, DebugPart };
        for (var i = 0; i < parts.Length; i++) parts[i].Visibility = i == Side.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FilterReference(object sender, TextChangedEventArgs e)
    {
        var text = ReferenceFilter.Text.Trim();
        ((ICollectionView)ReferenceList.ItemsSource).Filter = o => o is Known k && (k.Signature.Contains(text, StringComparison.OrdinalIgnoreCase) || k.Text.Contains(text, StringComparison.OrdinalIgnoreCase) || k.Group.Equals(text, StringComparison.OrdinalIgnoreCase));
    }
    private void InsertReference(object sender, MouseButtonEventArgs e) { if (ReferenceList.SelectedItem is Known k) { Editor.Document.Insert(Editor.CaretOffset, k.Name); Editor.Focus(); } }

    // ------------------------------------------------------------ room for all of it

    private (bool? Library, bool? Side) _wants;
    /// <summary>Where there is room for one of the two, the one that was asked for last has it.</summary>
    private bool _isLibraryFirst;
    private (GridLength Library, GridLength Side) _widths = (new(246), new(300));
    private void SwitchLibrary(object sender, RoutedEventArgs e) { _wants.Library = LibraryColumn.Width.Value == 0; _isLibraryFirst = _wants.Library == true; Arrange(); }
    private void SwitchSide(object sender, RoutedEventArgs e) { _wants.Side = SideColumn.Width.Value == 0; _isLibraryFirst = false; Arrange(); }

    /// <summary>In a narrow panel the code comes first: the names of the commands go, then the library, then the other side.</summary>
    private void Arrange()
    {
        var width = ActualWidth;
        foreach (var (button, name) in new[] { (NewButton, "New"), (SaveButton, "Save"), (UndoButton, "Undo in project"), (Agent, "AI agent") }) button.Content = width < 1080 ? null : name;
        foreach (var (button, name) in new[] { (OverButton, "Step"), (IntoButton, "Into"), (OutButton, "Out") }) button.Content = width < 900 ? null : name;
        // While a script has stopped, going on is what matters.
        FileCommands.Visibility = _pause != null && width < 1000 ? Visibility.Collapsed : Visibility.Visible;
        // The rest of the commands gets a line of its own.
        DockPanel.SetDock(OtherCommands, width < 700 ? Dock.Bottom : Dock.Right);
        OtherCommands.Margin = new(0, width < 700 ? 4 : 0, 0, 0);
        var (library, side) = (_wants.Library ?? width >= 940, _wants.Side ?? (width >= 640 || _pause != null && width >= 480));
        if (width < 900 && library && side) (library, side) = (_isLibraryFirst, !_isLibraryFirst);
        Fold(LibraryColumn, ref _widths.Library, library, 150);
        Fold(SideColumn, ref _widths.Side, side, 180);
        (LibraryButton.IsOn, SideButton.IsOn) = (library, side);
        ShowWhere();
        (LibrarySplitter.Visibility, SideSplitter.Visibility) = (library ? Visibility.Visible : Visibility.Collapsed, side ? Visibility.Visible : Visibility.Collapsed);
    }

    /// <summary>In a low panel the code keeps a few lines, and what comes of the script gets the rest.</summary>
    private void ShareHeight() => ResultsRow.MaxHeight = Math.Max(ResultsRow.MinHeight, Parts.ActualHeight - Tabs.ActualHeight - ResultsSplitter.ActualHeight - EditorRow.MinHeight);

    private static void Fold(ColumnDefinition c, ref GridLength kept, bool isSeen, double least)
    {
        if (isSeen == c.Width.Value > 0) return;
        if (!isSeen) kept = c.Width;
        (c.MinWidth, c.Width) = isSeen ? (least, kept) : (0, new(0));
    }

    /// <summary>The markup follows the theme of the program by itself. The editor has to be told.</summary>
    private void Dress()
    {
        Theme.PutSystem(Resources, this);
        _code.Dress();
        _input.Dress();
    }

    // ------------------------------------------------------------ running

    private void Try(object sender, RoutedEventArgs e) => Run(ScriptMode.Trial);
    private void Apply(object sender, RoutedEventArgs e) => Run(ScriptMode.Apply);
    private void Stop(object sender, RoutedEventArgs e) => End();

    /// <summary>Ends the script that runs, also when it has stopped somewhere.</summary>
    public void End()
    {
        _running?.Cancel();
        Go(ScriptStep.Continue);
    }

    private void Run(ScriptMode mode, bool isStepping = false)
    {
        if (Current is not { } s || _running != null) return;
        KeysToEditor();
        s.ReadHeader();
        // Looking after the breaks makes a script slower, so it is only done when there are some.
        _breaks = isStepping || Breaks(s).Count > 0 || s.Document.Text.Contains("debugger", StringComparison.Ordinal) ? new(Paused) { Breaks = Breaks(s), IsStepping = isStepping } : null;
        _ran = s;
        Tell(RowKind.Run, $"{s.Title} – {(mode == ScriptMode.Trial ? "only a try" : "for real")}, {DateTime.Now:HH:mm:ss}");
        using (_running = new())
        using (new Lock(this, Refused, End))
        {
            (TryButton.IsEnabled, ApplyButton.IsEnabled, StopButton.IsEnabled, Editor.IsReadOnly) = (false, false, true, true);
            try
            {
                s.Result = _runner.Run(new(s.Document.Text) { Name = s.Title, Place = s.Place, Mode = mode, Parameters = s.Parameters(), Selection = Selected, Cancellation = _running.Token, Pulse = Breathe, Debug = _breaks, Cleared = _rows.Clear, Written = l => Tell(l), Bus = Access });
                if (s.Result.IsApplied) _last = _project.UndoManager.UndoMarkers.FirstOrDefault();
            }
            finally
            {
                (_running, _breaks) = (null, null);
                (TryButton.IsEnabled, ApplyButton.IsEnabled, StopButton.IsEnabled, Editor.IsReadOnly) = (true, true, false, false);
            }
        }
        if (_isStale) Refresh();
        if (s.Result.Value is { } value) Tell(RowKind.Result, value);
        if (s.Result.Error is { } error) Tell(RowKind.Error, $"{error}\n{error.Excerpt}".TrimEnd());
        Results.SelectedIndex = s.Result switch { { IsOk: false } => 1, { } n when n.ChangeCount + n.SentCount > 0 => 0, { Files.Count: > 0 } => 2, _ => 1 };
        if (s == Current) ShowResult(); else Tabs.SelectedItem = s;
    }

    /// <summary>A button that was pressed goes away or is switched off now. The keys, F10 for one, would go nowhere then.</summary>
    private void KeysToEditor() { if (Keyboard.FocusedElement is Button b && IsAncestorOf(b)) Editor.Focus(); }

    /// <summary>What scripts may do on the bus. It is off until somebody switches it on, each time anew.</summary>
    private BusAccess Access => (BusAccess)Math.Max(0, BusMode.SelectedIndex);
    private void ShowBus(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedIndex: > 0 and var i }) Tell(RowKind.Info, i == 1 ? "Scripts may listen to the bus and ask devices now." : "Scripts may send values and restart devices now, but never in a try.");
    }

    /// <summary>Lets the window draw itself and take a click on Stop while a script runs.</summary>
    private static void Breathe() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    private void Refused()
    {
        if (_pause != null) StripText.Text = $"The script has stopped in the middle of its work, at line {_pause.Line}. Let it go on, or stop it, before you do something else.";
    }

    /// <summary>Nothing else has been done since the script. The steps are given out as new objects each time, so they are asked.</summary>
    private bool IsLastStep => _last != null && _last.Equals(_project.UndoManager.UndoMarkers.FirstOrDefault());

    private void UndoLast(object sender, RoutedEventArgs e)
    {
        KeysToEditor();
        if (IsLastStep) _project.UndoManager.Undo();
        _last = null;
        if (Current is { } s) { s.Result = null; ShowResult(); }
    }

    private void ShowResult()
    {
        var r = Current?.Result;
        var changes = _pause?.Changes ?? r?.Changes;
        ChangeList.ItemsSource = changes?.Select(c => new ChangeRow(c)).ToList();
        FileList.ItemsSource = r?.Files;
        FileList.SelectedIndex = 0;
        (ChangesTab.Header, FilesTab.Header) = ($"Changes ({_pause?.Changes.Count ?? r?.ChangeCount + r?.SentCount ?? 0})", $"Files ({r?.Files.Count ?? 0})");
        if (_pause == null) _code.Show(r?.Error);
        Strip.Visibility = r == null && _pause == null ? Visibility.Collapsed : Visibility.Visible;
        Strip.SetResourceReference(Border.BackgroundProperty, Looks.Key(_pause != null ? "Here" : r is { IsOk: false } ? "ErrorBack" : "Strip"));
        ApplyThese.Visibility = _pause == null && r is { IsOk: true, Mode: ScriptMode.Trial } && r.ChangeCount + r.SentCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.IsEnabled = IsLastStep;
        if (_pause is { } p) StripText.Text = $"Stopped at line {p.Line}{(p.File == null ? "" : $" of {p.File}")}{(p.Changes.Count > 0 ? $", after {Count(p.Changes.Count)}" : "")}. The console sees the variables of this place.";
        else if (r != null)
        {
            var (count, time) = (Count(r.ChangeCount), $"{r.Elapsed.TotalSeconds:0.00} s");
            var sent = r.SentCount == 0 ? "" : r.Mode == ScriptMode.Trial ? $" {Sent(r)} would go to the bus." : $" {Sent(r)} went to the bus, which cannot be taken back.";
            StripText.Text = (r.Error is { } e ? $"{e}{(r.ChangeCount > 0 ? $" Its {count} were taken back." : "")}"
                : r.ChangeCount == 0 ? $"Done in {time}. The project needs no changes."
                : r.IsApplied ? $"{count} made in {time}. They are one step that can be undone." : $"{count} in {time}, and none is made yet. This was only a try.") + sent;
        }
        ShowResults(this, null);
    }
    private static string Sent(ScriptResult r) => $"{r.SentCount} command{(r.SentCount == 1 ? "" : "s")}";
    private static string Count(int n) => $"{n} change{(n == 1 ? "" : "s")}";

    private void ShowResults(object sender, SelectionChangedEventArgs? e)
    {
        if (FilesPart == null) return;
        var r = Current?.Result;
        var isThere = r != null || _pause != null;
        ChangeList.Visibility = Results.SelectedIndex == 0 && isThere ? Visibility.Visible : Visibility.Collapsed;
        ConsolePart.Visibility = Results.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        FilesPart.Visibility = Results.SelectedIndex == 2 && r?.Files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Nothing.Visibility = !isThere && Results.SelectedIndex != 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------ files

    private void ShowFile(object sender, SelectionChangedEventArgs e) => FileText.Text = FileList.SelectedItem is ScriptFile f ? f.Text.Length > 200_000 ? f.Text[..200_000] : f.Text : "";

    private void SaveFile(object sender, RoutedEventArgs e)
    {
        if (FileList.SelectedItem is not ScriptFile f) return;
        var dialog = new SaveFileDialog { FileName = f.Name };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { f.SaveTo(dialog.FileName); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { MessageBox.Show(x.Message, "Save", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void PickFile(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not Input i) return;
        var dialog = new OpenFileDialog();
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { (i.Value, i.File) = (File.ReadAllText(dialog.FileName), Path.GetFileName(dialog.FileName)); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { MessageBox.Show(x.Message, "Open", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
