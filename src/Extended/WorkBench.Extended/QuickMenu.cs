using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WorkBench.Extended;

/// <summary>
/// One field to go anywhere and to do anything. After a few letters the lines are there that fit best, and a line may ask the next
/// question in the same field. It is the last child of the grid that fills a window or a panel, and is not seen before <see cref="Open"/>.
/// </summary>
[TemplatePart(Name = "PART_Text", Type = typeof(TextBox))]
[TemplatePart(Name = "PART_Lines", Type = typeof(ListBox))]
[TemplatePart(Name = "PART_Steps", Type = typeof(Panel))]
[TemplatePart(Name = "PART_Back", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_Veil", Type = typeof(UIElement))]
[TemplatePart(Name = "PART_Keys", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_Count", Type = typeof(TextBlock))]
public class QuickMenu : Control
{
    /// <summary>So many lines are shown of a group that is alone. Nobody reads more, one types on.</summary>
    private const int MostAlone = 500;

    /// <summary>A step that is open, or that was left for the next one and comes back.</summary>
    private sealed class Stage
    {
        public Stage(QuickStep step, string text) => (Step, Text) = (step, text);
        public readonly QuickStep Step;
        public string Text;
        /// <summary>The row that is chosen again when one comes back, and where it stood.</summary>
        public QuickRow? Was;
        public int Row = -1;
        public IReadOnlyList<QuickGroup> Groups = Array.Empty<QuickGroup>();
        /// <summary>It shows one group of the step before, which is there now whatever is typed.</summary>
        public bool IsOneGroup;
        public bool Has(QuickGroup group, QuickWhen when) => IsOneGroup || group.When == QuickWhen.Always || group.When == when;
        /// <summary>One of its lines was taken, so what a preview has shown stays.</summary>
        public bool IsTaken;
    }

    private readonly List<Stage> _stages = new();
    private readonly DispatcherTimer _wait;
    private TextBox? _text;
    private ListBox? _lines;
    private Panel? _steps;
    private ButtonBase? _back;
    private UIElement? _veil;
    private TextBlock? _keys, _count;
    private IInputElement? _before, _last;
    private QuickRow? _pressed;
    private bool _isWriting;

    static QuickMenu() => DefaultStyleKeyProperty.OverrideMetadata(typeof(QuickMenu), new FrameworkPropertyMetadata(typeof(QuickMenu)));

    public QuickMenu()
    {
        if (Looks.InCells) DefaultStyleKey = Looks.Key("QuickMenuInCells");
        // Who goes down the list with the key held does not want to see each of them.
        _wait = new(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(120) };
        _wait.Tick += (_, _) => { _wait.Stop(); if (IsOpen) Chosen?.Line?.Preview?.Invoke(); };
    }

    private static readonly DependencyPropertyKey IsOpenKey = DependencyProperty.RegisterReadOnly(nameof(IsOpen), typeof(bool), typeof(QuickMenu), new PropertyMetadata(false));
    public static readonly DependencyProperty IsOpenProperty = IsOpenKey.DependencyProperty;
    public bool IsOpen => (bool)GetValue(IsOpenProperty);
    public event EventHandler? Closed;

    private Stage Now => _stages[_stages.Count - 1];
    internal IReadOnlyList<QuickRow> Rows { get; private set; } = Array.Empty<QuickRow>();
    internal QuickRow? Chosen => _lines?.SelectedItem as QuickRow;
    internal IEnumerable<string> Steps => _stages.Select(s => s.Step.Name);
    internal TextBox Field => _text!;
    internal ListBox List => _lines!;
    internal string Keys => _keys?.Text ?? "";

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_text != null) _text.TextChanged -= Typed;
        if (_back != null) _back.Click -= GoBack;
        if (_veil != null) _veil.MouseDown -= PressBeside;
        if (_lines != null)
        {
            _lines.SelectionChanged -= Choice;
            _lines.PreviewMouseDown -= Press;
            _lines.PreviewMouseUp -= Release;
        }
        (_text, _lines, _steps) = (GetTemplateChild("PART_Text") as TextBox, GetTemplateChild("PART_Lines") as ListBox, GetTemplateChild("PART_Steps") as Panel);
        (_back, _veil) = (GetTemplateChild("PART_Back") as ButtonBase, GetTemplateChild("PART_Veil") as UIElement);
        (_keys, _count) = (GetTemplateChild("PART_Keys") as TextBlock, GetTemplateChild("PART_Count") as TextBlock);
        if (_text != null) _text.TextChanged += Typed;
        if (_back != null) _back.Click += GoBack;
        if (_veil != null) _veil.MouseDown += PressBeside;
        if (_lines == null) return;
        _lines.ItemTemplate = new() { VisualTree = new(typeof(QuickRowView)) };
        _lines.SelectionChanged += Choice;
        _lines.PreviewMouseDown += Press;
        _lines.PreviewMouseUp += Release;
    }

    // ------------------------------------------------------------ open and closed

    /// <summary>Opens it with a step. When it is open already, this step comes in place of all others.</summary>
    public void Open(QuickStep step)
    {
        if (!IsOpen)
        {
            (_before, _last) = (Keyboard.FocusedElement, FocusManager.GetFocusScope(this) is { } scope ? FocusManager.GetFocusedElement(scope) : null);
            SetValue(IsOpenKey, true);
            SetCurrentValue(VisibilityProperty, Visibility.Visible);
            // It was never measured before, and the field has to be there now.
            ApplyTemplate();
            UpdateLayout();
        }
        else Leave(0);
        _stages.Clear();
        Go(new(step, step.Text));
        _text?.SelectAll();
    }

    /// <summary>Closes it, and the keyboard goes back to where it was.</summary>
    public void Close()
    {
        if (!IsOpen) return;
        _wait.Stop();
        Stop();
        SetValue(IsOpenKey, false);
        GiveBack();
        SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        Leave(0);
        _stages.Clear();
        Rows = Array.Empty<QuickRow>();
        if (_lines != null) _lines.ItemsSource = null;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gives the keyboard back. The window also remembers which element in it had the keyboard last, and gives it to that one when a
    /// dialog is closed. This must not be the field that nobody sees any more.
    /// </summary>
    private void GiveBack()
    {
        static bool IsThere(IInputElement? e) => e is UIElement { IsVisible: true, IsEnabled: true } or ContentElement;
        var isHere = IsKeyboardFocusWithin;
        if (FocusManager.GetFocusScope(this) is { } scope && FocusManager.GetFocusedElement(scope) is Visual last && IsAncestorOf(last)) FocusManager.SetFocusedElement(scope, IsThere(_last) ? _last : null);
        if (isHere && (!IsThere(_before) || Keyboard.Focus(_before) != _before)) Keyboard.Focus(Window.GetWindow(this));
        (_before, _last) = (null, null);
    }

    /// <summary>Tells the steps from this one on that they are gone.</summary>
    private void Leave(int from)
    {
        for (var i = _stages.Count - 1; i >= from; i--) if (!_stages[i].IsTaken) _stages[i].Step.Left?.Invoke();
    }

    /// <summary>Asks for the groups again and looks once more, when the things have changed that are searched.</summary>
    public void Refresh()
    {
        if (!IsOpen) return;
        Mark();
        Now.Groups = Now.Step.Ask();
        Search();
    }

    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        // What is below may take the keyboard for a reason of its own, such as a table whose rows are made anew.
        if (IsOpen && !IsKeyboardFocusWithin) Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsOpen && !IsKeyboardFocusWithin && Window.GetWindow(this) is null or { IsActive: true }) _text?.Focus();
        }));
    }

    // ------------------------------------------------------------ the steps

    /// <summary>Remembers which line is chosen.</summary>
    private void Mark() => (Now.Was, Now.Row) = (Chosen, _lines?.SelectedIndex ?? -1);

    private void Go(Stage to)
    {
        if (_stages.Count > 0) Mark();
        _stages.Add(to);
        to.Groups = to.Step.Ask();
        Enter();
    }

    /// <summary>One step back, or closes it in the first one.</summary>
    private void Back()
    {
        if (_stages.Count < 2) Close(); else BackTo(_stages.Count - 2);
    }

    private void BackTo(int stage)
    {
        if (stage >= _stages.Count - 1) { _text?.Focus(); return; }
        _wait.Stop();
        Leave(stage + 1);
        _stages.RemoveRange(stage + 1, _stages.Count - stage - 1);
        // What was done in the steps after it may have changed the things.
        Now.Groups = Now.Step.Ask();
        Enter();
    }

    /// <summary>Shows the last step as it is.</summary>
    private void Enter()
    {
        if (_text == null) return;
        ShowSteps();
        if (_text is HintBox hint) hint.Hint = Now.Step.Hint;
        AutomationProperties.SetName(_text, Now.Step.Hint.Length > 0 ? Now.Step.Hint : Now.Step.Name);
        _isWriting = true;
        _text.Text = Now.Text;
        _isWriting = false;
        _text.CaretIndex = _text.Text.Length;
        _text.Focus();
        // The lines of the step before would be there until the new ones are found.
        if (_lines != null) _lines.ItemsSource = Rows = Array.Empty<QuickRow>();
        Search();
        Finish();
    }

    private void ShowSteps()
    {
        if (_back != null) _back.IsEnabled = _stages.Count > 1;
        if (_steps == null) return;
        _steps.Children.Clear();
        for (var i = Math.Max(0, _stages.Count - 3); i < _stages.Count; i++)
        {
            if (_stages[i].Step.Name.Length == 0) continue;
            var (stage, isLast) = (i, i == _stages.Count - 1);
            var name = new TextBlock { Text = _stages[i].Step.Name, TextTrimming = TextTrimming.CharacterEllipsis };
            SizeExtension.Set(name, MaxWidthProperty, Looks.InCells ? 320 : 210);
            SizeExtension.Set(name, TextBlock.FontSizeProperty, 13);
            var chip = new Chip { Child = name, Margin = new(0, 0, 8, 0), Padding = Looks.InCells ? new(8, 0, 8, 0) : new(8, 2, 8, 3), ToolTip = isLast ? null : "Back to this step" };
            if (!isLast) chip.Cursor = Cursors.Hand;
            chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; BackTo(stage); };
            _steps.Children.Add(chip);
        }
    }

    // ------------------------------------------------------------ the search

    private CancellationTokenSource? _stop;
    private Task<(IReadOnlyList<Finding> Found, Typed Typed)>? _running;
    private Action? _show;

    private void Typed(object sender, TextChangedEventArgs e)
    {
        if (!IsOpen || _isWriting || _stages.Count == 0) return;
        Now.Text = _text!.Text;
        Now.Row = -1;
        Search();
    }

    private void Stop()
    {
        _stop?.Cancel();
        (_stop, _running, _show) = (null, null, null);
    }

    /// <summary>Looks beside the window, so that a letter is seen at once. A new letter stops the search for the one before.</summary>
    private void Search()
    {
        Stop();
        var stage = Now;
        var text = stage.Step.Reads?.Invoke(stage.Text) ?? stage.Text;
        if (new Typed(text).IsEmpty)
        {
            var first = stage.Groups.Where(g => stage.Has(g, QuickWhen.Empty)).ToArray();
            Show(first.Select((g, i) =>
            {
                var made = g.Made?.Invoke(text).ToArray();
                var count = made?.Length ?? g.Things.Count;
                // After the last group there is nothing that a long one could hide.
                return new Group(g, made, Enumerable.Range(0, Math.Min(count, i == first.Length - 1 ? MostAlone : g.Most)).ToArray(), count);
            }), null, text);
            return;
        }
        var groups = stage.Groups.Where(g => g.Made == null && stage.Has(g, QuickWhen.Typed)).ToArray();
        var places = groups.Select(g => new Findable(g.Things) { Weight = g.Weight, Lift = g.Lift }).ToArray();
        var most = groups.Length == 1 ? MostAlone : groups.Select(g => g.Most).DefaultIfEmpty(1).Max();
        var stop = _stop = new();
        var running = _running = Task.Run(() =>
        {
            var found = Finder.Find(text, places, most, stop.Token, out var typed);
            // One kind alone has room for more lines.
            if (found.Count == 1 && found[0].Count > found[0].Things.Count && most < MostAlone)
            {
                var alone = Finder.Find(text, new[] { places[found[0].Place] }, MostAlone, stop.Token, out typed);
                if (alone.Count == 1) found = new[] { new Finding(found[0].Place, alone[0].Things, alone[0].Count, alone[0].Best) };
            }
            return (found, typed);
        }, stop.Token);
        _show = () =>
        {
            var (found, typed) = running.Result;
            var all = found.Select(f => (f.Best, Of: new Group(groups[f.Place], null, f.Things, f.Count))).ToList();
            foreach (var g in stage.Groups.Where(g => g.Made != null && stage.Has(g, QuickWhen.Typed)))
                if (g.Made!(text).ToArray() is { Length: > 0 } made) all.Add((g.Weight >= 1 ? g.Weight + 1 : g.Weight, new(g, made, Enumerable.Range(0, made.Length).ToArray(), made.Length)));
            Show(all.OrderByDescending(g => g.Best).Select(g => g.Of), typed, text);
        };
        running.ContinueWith(_ => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (_running == running) Finish(); })), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    /// <summary>What was typed counts, also when Enter comes faster than the lines.</summary>
    internal void Finish()
    {
        if (_show is not { } show) return;
        // This waits, and tells of an error in what somebody gave.
        _running!.GetAwaiter().GetResult();
        Stop();
        show();
    }

    private readonly struct Group
    {
        public Group(QuickGroup of, QuickLine[]? made, IReadOnlyList<int> things, int count) => (Of, Made, Things, Count) = (of, made, things, count);
        public readonly QuickGroup Of;
        public readonly QuickLine[]? Made;
        public readonly IReadOnlyList<int> Things;
        public readonly int Count;
    }

    private void Show(IEnumerable<Group> found, Typed? typed, string text)
    {
        var (stage, rows, total) = (Now, new List<QuickRow>(), 0);
        void Add(IReadOnlyList<Group> groups)
        {
            foreach (var g in groups)
            {
                if (g.Things.Count == 0) continue;
                var most = groups.Count == 1 || typed == null && g.Of == groups[groups.Count - 1].Of ? MostAlone : g.Of.Most;
                total += g.Count;
                // A step with one kind has said its name already.
                if (stage.Groups.Count > 1 && g.Of.Name.Length > 0) rows.Add(new(g.Of, g.Of.Name, g.Count > most ? g.Count : 0));
                rows.AddRange(g.Things.Take(most).Select(t => new QuickRow(g.Of, t, g.Made?[t], typed)));
            }
        }
        Add(found.ToArray());
        if (rows.Count == 0 && text.Trim().Length > 0)
        {
            rows.Add(new(null, $"Nothing fits “{text.Trim()}”", 0));
            Add(stage.Groups.Where(g => g.When == QuickWhen.Nothing).Select(g =>
            {
                var made = g.Made?.Invoke(text).ToArray();
                var count = made?.Length ?? g.Things.Count;
                return new Group(g, made, Enumerable.Range(0, count).ToArray(), count);
            }).ToArray());
            total = 0;
        }
        // Those that are seen first tell whether this is a list with icons. Then the names of all lines stand below each other.
        if (rows.Where(r => !r.IsHead).Take(12).Any(r => r.Line!.Icon != null)) foreach (var r in rows) r.HasIcons = true;
        if (rows.Count > 0) rows[0].IsFirst = true;
        Rows = rows;
        if (_count != null) _count.Text = typed == null || total == 0 ? "" : total.ToString("N0", CultureInfo.CurrentCulture) + " found";
        if (_lines == null) return;
        _lines.ItemsSource = rows;
        // One that nobody could take was only there to tell something, such as what is waited for. Nobody has chosen it.
        if (stage.Was is { Line: { Off: not null } } && !rows.Any(stage.Was.IsSame)) (stage.Was, stage.Row) = (null, -1);
        // The same line stays the chosen one, also when others have come before it. When it is gone, the next one is in its place.
        var row = stage.Was is { } was && rows.FindIndex(was.IsSame) is >= 0 and var same ? same
            : stage.Row >= 0 && rows.Count > 0 ? Math.Min(stage.Row, rows.Count - 1) : typed == null ? Math.Max(0, Usual(rows)) : 0;
        while (row < rows.Count && !(rows[row].CanChoose && (stage.Row >= 0 || !rows[row].IsHead))) row++;
        (stage.Was, stage.Row) = (null, -1);
        _told = string.Join(" ", rows.Where(r => r.IsText).Select(r => r.Line!.Name));
        if (row < rows.Count) Choose(row); else ShowKeys();
        if (_told.Length > 0) Say("");
    }

    // ------------------------------------------------------------ which line

    /// <summary>What Enter takes as long as nothing is typed: the line that holds now, or else the first that can be done. What was typed is another matter: it means the line that fits best, and that one says why it cannot be done.</summary>
    private static int Usual(List<QuickRow> rows) => rows.FindIndex(r => r.IsNow) is >= 0 and var now ? now : rows.FindIndex(r => !r.IsHead && r.CanChoose && r.Line!.Off == null);

    private void Choose(int row)
    {
        _lines!.SelectedIndex = row;
        // The first line of a group is seen with its heading.
        if (row > 0 && Rows[row - 1].IsHead) _lines.ScrollIntoView(Rows[row - 1]);
        _lines.ScrollIntoView(Rows[row]);
    }

    private void Move(int by)
    {
        Finish();
        var row = _lines!.SelectedIndex < 0 && by < 0 ? 0 : _lines.SelectedIndex;
        for (var n = 0; n < Rows.Count; n++)
        {
            row = (row + by + Rows.Count) % Rows.Count;
            if (!Rows[row].CanChoose) continue;
            Choose(row);
            return;
        }
    }

    /// <summary>To the first line of the next group, or of this one and then of the one before. In one long group so many lines further as are seen.</summary>
    private void Jump(int by)
    {
        Finish();
        var heads = new List<int>();
        var isNew = false;
        for (var i = 0; i < Rows.Count; i++)
            if (Rows[i].IsHead) isNew = true;
            else if (isNew && Rows[i].CanChoose) { heads.Add(i); isNew = false; }
        var row = _lines!.SelectedIndex;
        if (heads.Count > 1) row = by > 0 ? heads.FirstOrDefault(h => h > row) : heads.LastOrDefault(h => h < row);
        else row = Math.Max(0, Math.Min(Rows.Count - 1, row + by * 10));
        if (row == 0 && heads.Count > 1) row = by > 0 ? Rows.Count - 1 : heads[0];
        // At both ends there may be something that is only there to be read.
        while (row >= 0 && row < Rows.Count && !Rows[row].CanChoose) row -= by;
        if (row >= 0 && row < Rows.Count) Choose(row);
    }

    private void Choice(object sender, SelectionChangedEventArgs e)
    {
        _wait.Stop();
        ShowKeys();
        if (Chosen is not { } row) return;
        if (row.Line?.Preview != null) _wait.Start();
        if (!IsHeard) return;
        // Who hears the lines and does not see them stays in the field, and is told which one Enter would take.
        var said = row.IsHead ? $"All {row.All} of {row.Head}" : string.Join(", ", new[] { row.Line!.Name, row.Line.Off ?? row.Line.Details, row.Line.Note, row.Group!.Name }.Where(s => !string.IsNullOrEmpty(s)));
        Say($"{said}. {Rows.Take(_lines!.SelectedIndex + 1).Count(IsLine)} of {Rows.Count(IsLine)}");

        static bool IsLine(QuickRow r) => !r.IsHead && !r.IsText;
    }

    /// <summary>What is there to be read, and was not said yet.</summary>
    private string _told = "";
    private static bool IsHeard => AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged);

    private void Say(string what)
    {
        (what, _told) = ($"{_told} {what}".Trim(), "");
        if (_keys == null || !IsHeard) return;
        AutomationProperties.SetName(_keys, what);
        (UIElementAutomationPeer.FromElement(_keys) ?? UIElementAutomationPeer.CreatePeerForElement(_keys))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>The keys that do something now.</summary>
    private void ShowKeys()
    {
        if (_keys == null || _stages.Count == 0) return;
        var all = new List<string>();
        var line = Chosen?.Line;
        if (Rows.Count(r => r.CanChoose) > 1) all.Add("↑ ↓  choose");
        if (Chosen is { IsHead: true }) all.Add("Enter  show all");
        else if (line is { Off: null })
        {
            var does = line.Act == null ? "go on" : Chosen!.Group!.Does;
            all.Add($"Enter  {does}");
            if (line is { Act: not null, Next: not null }) all.Add("→  what else");
            if (line.Act != null && Now.Step.Help != null) all.Add("Ctrl+Enter  and stay");
        }
        if (Now.Step.Help is { Length: > 0 } help) all.Add(help);
        all.Add(_stages.Count > 1 ? "Esc  back" : "Esc  close");
        // A terminal has only one size of letters, so there is less room.
        _keys.Text = Looks.InCells ? string.Join("   ", all.Select(k => k.Replace("  ", " "))) : string.Join("     ", all);
    }

    // ------------------------------------------------------------ what a line does

    private void Take(bool stays)
    {
        Finish();
        if (Chosen is not { } row) return;
        if (row.Line is not { Act: { } act } line) { Further(); return; }
        if (line.Off != null) return;
        _wait.Stop();
        Now.IsTaken = true;
        if (!stays)
        {
            // The keyboard goes back first, for what the line does may give it to something else.
            Close();
            act();
            return;
        }
        act();
        if (!IsOpen) return;
        // What is new may have taken the keyboard, and then it goes back to there in the end.
        if (!IsKeyboardFocusWithin && Keyboard.FocusedElement is { } now and not Window) (_before, _last) = (now, now);
        _text!.Focus();
        _text.SelectAll();
        Refresh();
    }

    /// <summary>On to the next question, or to all lines of a group.</summary>
    private bool Further()
    {
        Finish();
        if (Chosen is not { } row) return false;
        if (row.IsHead)
        {
            if (row.Group is not { } group) return false;
            // The things may change while they are shown, and then the step before knows the new ones.
            var (from, isFirst) = (Now.Step, true);
            IEnumerable<QuickGroup> Same()
            {
                var now = isFirst ? new[] { group } : from.Ask().Where(g => g.Name == group.Name).Take(1);
                isFirst = false;
                return now;
            }
            Go(new(new(group.Name, Same) { Reads = from.Reads, Help = from.Help }, Now.Text) { IsOneGroup = true });
            return true;
        }
        if (row.Line is not { Off: null, Next: { } next }) return false;
        var step = next();
        Go(new(step, step.Text));
        _text!.SelectAll();
        return true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || !IsOpen || _text == null || _lines == null || _stages.Count == 0) return;
        var (key, keys) = (e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        var (isPlain, isEmpty) = (keys == ModifierKeys.None, _text.Text.Length == 0);
        e.Handled = true;
        switch (key)
        {
            case Key.Escape: Back(); break;
            case Key.Enter: Take(keys == ModifierKeys.Control); break;
            case Key.Down when isPlain: Move(1); break;
            case Key.Up when isPlain: Move(-1); break;
            case Key.PageDown when isPlain: Jump(1); break;
            case Key.PageUp when isPlain: Jump(-1); break;
            case Key.Tab when isPlain: Further(); break;
            case Key.Tab when keys == ModifierKeys.Shift: case Key.Left or Key.Back when isPlain && isEmpty:
                if (_stages.Count > 1) Back();
                break;
            case Key.Right when isPlain && _text.SelectionLength == 0 && _text.CaretIndex == _text.Text.Length: Further(); break;
            default: e.Handled = false; break;
        }
    }

    // ------------------------------------------------------------ the mouse

    private void GoBack(object sender, RoutedEventArgs e) => Back();
    private void PressBeside(object sender, MouseButtonEventArgs e) { e.Handled = true; Close(); }

    private QuickRowView? At(RoutedEventArgs e) => e.OriginalSource is DependencyObject at && ItemsControl.ContainerFromElement(_lines, at) is ListBoxItem { DataContext: QuickRow } item ? QuickRowView.In(item) : null;

    private void Press(object sender, MouseButtonEventArgs e) => _pressed = At(e)?.Row;

    /// <summary>The left button does what the line says, and on the sign at its end it goes on, as the right button does everywhere.</summary>
    private void Release(object sender, MouseButtonEventArgs e)
    {
        var (pressed, at) = (_pressed, At(e));
        _pressed = null;
        if (at?.Row is not { CanChoose: true } row || row != pressed || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        e.Handled = true;
        Choose(Rows.ToList().IndexOf(row));
        if (e.ChangedButton == MouseButton.Right || at.IsOnSign(e)) Further(); else Take(Keyboard.Modifiers == ModifierKeys.Control);
    }
}
