using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Common.Types.Exceptions;
using Knx.Ets.Sdk;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>
/// One line of a form: what can be set of an object, a parameter of a device, a question of a dialog. Lines stay the
/// same objects for as long as they are wanted, so that the user keeps the place where he writes.
/// </summary>
public abstract class FormLine(string key) : Observable
{
    private string _label = "";
    private int _indent;

    public string Key { get; } = key;
    public string Label { get => _label; set => Set(ref _label, value); }
    public int Indent { get => _indent; set { if (Set(ref _indent, value)) Raise(nameof(Margin)); } }
    public Thickness Margin => new(16 * Indent, Above, 0, Below);
    /// <summary>How far it stays away from its neighbours.</summary>
    public double Above { get; set; }
    public double Below { get; set; }
    /// <summary>What the manufacturer says about it.</summary>
    public string? Help { get; set; }
    /// <summary>In a table the place tells what a value is, and there is no label.</summary>
    public bool IsBare { get; init; }
    /// <summary>A text in a column without a width would go on forever, sign by sign.</summary>
    public Visibility LabelVisibility => IsBare ? Visibility.Collapsed : Visibility.Visible;
    public GridLength LabelWidth => IsBare ? new GridLength(0) : new GridLength(4, GridUnitType.Star);
    /// <summary>In a narrow panel the label stands over the value and not before it.</summary>
    public bool IsStacked { get; set; }
    public int ValueRow => IsStacked ? 1 : 0;
    public int ValueColumn => IsStacked ? 0 : 1;
    public int ValueSpan => IsStacked ? 2 : 1;
    public FontWeight LabelWeight => IsStacked ? FontWeights.SemiBold : FontWeights.Normal;
    public Thickness LabelMargin => IsStacked ? new(1, 7, 0, 3) : new(2, 0, 8, 0);
    /// <summary>The place in a table, from 1 on.</summary>
    public int Row { get; init; }
    public int Column { get; init; }

    /// <summary>Takes over how another line for the same thing looks now.</summary>
    internal virtual void Take(FormLine wanted) => (Label, Indent, Help) = (wanted.Label, wanted.Indent, wanted.Help);

    /// <summary>Makes the lines be as wanted.</summary>
    internal static void Fit(ObservableCollection<FormLine> lines, IReadOnlyList<FormLine> wanted)
    {
        HashSet<string>? keys = null;
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = i;
            while (at < lines.Count && !IsSame(lines[at], wanted[i])) at++;
            if (at == lines.Count)
            {
                // A new line takes the place of one that is not wanted any more. The view keeps what it has made for
                // that place and shows the other line in it, which is much less work than making it all again.
                if (i < lines.Count && CanGivePlace(lines[i]) && !(keys ??= [.. wanted.Select(w => w.Key)]).Contains(lines[i].Key)) lines[i] = wanted[i];
                else lines.Insert(i, wanted[i]);
                continue;
            }
            // Those in between are gone, or come later; then they are put in anew.
            while (at-- > i) lines.RemoveAt(i);
            lines[i].Take(wanted[i]);
        }
        while (lines.Count > wanted.Count) lines.RemoveAt(lines.Count - 1);
    }

    /// <summary>The box of a password is not bound to its line, so it would keep what was typed for the line before.</summary>
    private static bool CanGivePlace(FormLine line) => line is not SecretLine;

    private static bool IsSame(FormLine a, FormLine b) => a.Key == b.Key && a.GetType() == b.GetType() && (a is not ChoiceLine c || c.Choices == ((ChoiceLine)b).Choices || c.Choices.SequenceEqual(((ChoiceLine)b).Choices));
}

/// <summary>A line with a value.</summary>
public abstract class ValueLine(string key) : FormLine(key)
{
    private string _unit = "", _value = "";
    private string? _error, _hint;
    private bool _isReadOnly, _isSpecial, _highlight;

    /// <summary>The value as it is written down, not as the user sees it.</summary>
    public string Value { get => _value; set { if (Set(ref _value, value)) Shown(); } }
    public string Unit { get => _unit; set => Set(ref _unit, value); }
    public string? Hint { get => _hint; set => Set(ref _hint, value); }
    public bool IsReadOnly { get => _isReadOnly; set { if (Set(ref _isReadOnly, value)) { Raise(nameof(CanEdit)); Raise(nameof(EditVisibility)); Raise(nameof(ReadVisibility)); } } }
    public bool CanEdit => !IsReadOnly;
    public Visibility EditVisibility => CanEdit ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ReadVisibility => CanEdit ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>Not the value that it has by itself.</summary>
    public bool IsSpecial { get => _isSpecial; set { if (Set(ref _isSpecial, value)) { Raise(nameof(Weight)); Raise(nameof(RowBackground)); } } }
    public bool Highlight { get => _highlight; set { if (Set(ref _highlight, value)) Raise(nameof(RowBackground)); } }
    public object RowBackground => Highlight && IsSpecial ? Palette.Hover : Palette.None;
    public FontWeight Weight => IsSpecial ? FontWeights.SemiBold : FontWeights.Normal;
    public string? Error { get => _error; private set { if (Set(ref _error, value)) Raise(nameof(ErrorVisibility)); } }
    public Visibility ErrorVisibility => Error == null ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>What is done with a new value. It may refuse it with an exception.</summary>
    public Action<string>? Changed { get; set; }
    /// <summary>What in a project the value belongs to.</summary>
    internal DomObject? Of { get; set; }

    /// <summary>The value has changed, and so has what the user sees.</summary>
    protected abstract void Shown();

    protected void Send(string value)
    {
        Error = null;
        if (value == Value || IsReadOnly) { Shown(); return; }
        try
        {
            Do(() => Changed?.Invoke(value));
            Value = value;
            Shown();
        }
        catch (Exception e) when (IsRefusal(e)) { Refuse(e.Message); }
    }

    private protected virtual void Do(Action change) => change();

    protected void Refuse(string why) { Error = why; Shown(); }

    /// <summary>Errors that tell the user what is wrong with a value.</summary>
    public static bool IsRefusal(Exception e) => e is ValueException or ScriptException or ObjectModelException or ArgumentException or FormatException or OverflowException or InvalidOperationException or NotSupportedException;

    internal override void Take(FormLine wanted)
    {
        base.Take(wanted);
        var w = (ValueLine)wanted;
        (Unit, IsReadOnly, IsSpecial, Hint, Changed, Of) = (w.Unit, w.IsReadOnly, w.IsSpecial, w.Hint, w.Changed, w.Of);
        if (Value != w.Value) Error = null;
        Value = w.Value;
    }
}

public sealed class TextLine(string key) : ValueLine(key)
{
    /// <summary>How the value is shown and read, where that is not the value itself.</summary>
    public ValueFormat? Format { get; init; }
    /// <summary>Several lines of text.</summary>
    public bool IsLong { get; init; }
    public TextWrapping Wrapping => IsLong ? TextWrapping.Wrap : TextWrapping.NoWrap;
    public string Text
    {
        get => Format?.Show(Value) ?? Value;
        set
        {
            if (value == Text) return;
            if (Format == null) { Send(value); return; }
            try { Send(Format.Read(value)); }
            catch (ValueException e) { Refuse(e.Message); }
        }
    }

    protected override void Shown()
    {
        if (_isTyped) return;
        if (_box is { } box && box.DataContext == this) Renew(box, () => Raise(nameof(Text))); else Raise(nameof(Text));
    }

    // ------------------------------------------------------------ while somebody writes

    private TextBox? _box;
    private bool _isTyped;
    private long _since;
    private History? History => Of?.Workspace().File.History;

    /// <summary>The keyboard has come into the field.</summary>
    internal void Open(TextBox box)
    {
        // It may have been in another window for a moment, and what was typed is still there.
        if (_box == box && box.Text != Text) return;
        (_box, _since) = (box, History?.Time ?? 0);
    }

    /// <summary>Somebody goes on with something else.</summary>
    internal void Close() => _box = null;

    /// <summary>What is typed stays while others work. A binding would put the new value over it.</summary>
    internal override void Take(FormLine wanted)
    {
        _isTyped = _box is { } box && box.DataContext == this && box.Text != Text && ((ValueLine)wanted).Of == Of;
        try { base.Take(wanted); } finally { if (!_isTyped) _since = History?.Time ?? 0; _isTyped = false; }
    }

    /// <summary>Others may have changed the same while it was typed.</summary>
    private protected override void Do(Action change)
    {
        if (_box != null && History is { } h) h.Late(_since, change); else change();
        _since = History?.Time ?? 0;
    }

    /// <summary>Another text comes into a field that somebody is in. When all of it was marked, so that the next letter takes its place, it is again.</summary>
    internal static void Renew(TextBox box, Action tell)
    {
        var (before, at, isAll) = (box.Text, box.CaretIndex, box.SelectionLength > 0 && box.SelectionLength == box.Text.Length);
        tell();
        if (box.Text == before) return;
        if (isAll) box.SelectAll(); else box.CaretIndex = Math.Min(at, box.Text.Length);
    }
}

/// <summary>A password: nobody can read it over the shoulder.</summary>
public sealed class SecretLine(string key) : ValueLine(key)
{
    protected override void Shown() { }
}

public sealed class ChoiceLine(string key) : ValueLine(key)
{
    public required IReadOnlyList<Choice> Choices { get; init; }
    public Choice? Chosen { get => Choices.FirstOrDefault(c => c.Value == Value); set { if (value != null) Send(value.Value); } }
    protected override void Shown() => Raise(nameof(Chosen));
}

public sealed class CheckLine(string key) : ValueLine(key)
{
    /// <summary>The values for set and not set.</summary>
    public string On { get; init; } = "true";
    public string Off { get; init; } = "false";
    public bool? IsChecked { get => Value == On ? true : Value == Off ? false : null; set { if (value is { } v) Send(v ? On : Off); } }
    protected override void Shown() => Raise(nameof(IsChecked));
}

/// <summary>Text that stands between the others.</summary>
public sealed class NoteLine(string key) : FormLine(key)
{
    public TextKind Kind { get; init; }
    public FontWeight Weight => Kind == TextKind.Headline ? FontWeights.Bold : FontWeights.Normal;
    public object Ink => Kind == TextKind.Error ? Palette.Error : SystemColors.ControlTextBrushKey;
}

public sealed class RulerLine(string key) : FormLine(key);

public sealed class ButtonLine(string key) : FormLine(key)
{
    private bool _canPress = true;

    public Action? Pressed { get; set; }
    public bool CanPress { get => _canPress; set => Set(ref _canPress, value); }
    internal override void Take(FormLine wanted) { base.Take(wanted); (Pressed, CanPress) = (((ButtonLine)wanted).Pressed, ((ButtonLine)wanted).CanPress); }
}

public sealed class PictureLine(string key) : FormLine(key)
{
    public required ImageSource Picture { get; init; }
}

/// <summary>Lines in rows and columns.</summary>
public sealed class TableLine(string key) : FormLine(key)
{
    public IReadOnlyList<string> Columns { get; init; } = [];
    public IReadOnlyList<string> Rows { get; init; } = [];
    /// <summary>In percent, see <see cref="TableItem"/>.</summary>
    public IReadOnlyList<double> Widths { get; init; } = [];
    public required ObservableCollection<FormLine> Cells { get; init; }

    internal override void Take(FormLine wanted)
    {
        base.Take(wanted);
        var before = Cells.ToArray();
        Fit(Cells, ((TableLine)wanted).Cells);
        if (!before.SequenceEqual(Cells)) Raise(nameof(Cells));
    }
}

/// <summary>Shows lines below each other. The Enter key takes what was written, and Escape drops it.</summary>
public sealed class LinesView : ItemsControl
{
    public LinesView()
    {
        IsTabStop = false;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/WorkBench.Shell;component/Work/Lines.xaml", UriKind.Relative) });
        // The box of a password has nothing that a binding could take.
        AddHandler(PasswordBox.PasswordChangedEvent, new RoutedEventHandler((_, e) => { if (e.OriginalSource is PasswordBox { DataContext: SecretLine line } box) line.Value = box.Password; }));
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => { if (e.NewFocus is TextBox { DataContext: TextLine line } box) line.Open(box); }));
        // By now the binding has taken what was typed.
        AddHandler(LostFocusEvent, new RoutedEventHandler((_, e) => { if (e.OriginalSource is TextBox { DataContext: TextLine line }) line.Close(); }));
        AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is ButtonLine b) b.Pressed?.Invoke(); }));
    }

    /// <summary>In a form the Enter key also presses the button.</summary>
    public bool IsForm { get; init; }

    /// <summary>Puts the cursor into the first line that can be written in.</summary>
    internal void FocusFirst()
    {
        MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        // What is there is a suggestion: typing takes its place.
        if (Keyboard.FocusedElement is TextBox { AcceptsReturn: false } box) box.SelectAll();
    }

    /// <summary>Brings the line for one thing into sight, and puts the cursor into it when it can be written in.</summary>
    internal void FocusLine(string key)
    {
        UpdateLayout();
        FrameworkElement? shown = null;
        if (Field(this) is not { } field) { shown?.BringIntoView(); return; }
        field.BringIntoView();
        field.Focus();
        if (field is TextBox { AcceptsReturn: false } box) box.SelectAll();

        Control? Field(DependencyObject at)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                var child = VisualTreeHelper.GetChild(at, i);
                if (child is FrameworkElement { DataContext: ValueLine line } e && line.Key == key)
                {
                    shown ??= e;
                    if (e is Control { Focusable: true, IsEnabled: true, IsVisible: true } field) return field;
                }
                if (Field(child) is { } found) return found;
            }
            return null;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox { AcceptsReturn: false } box && box.GetBindingExpression(TextBox.TextProperty) is { } binding)
        {
            var line = box.DataContext as TextLine;
            switch (e.Key)
            {
                case Key.Enter: binding.UpdateSource(); box.SelectAll(); e.Handled = !IsForm; break;
                // What others have set meanwhile is seen now.
                case Key.Escape when box.Text != line?.Text: binding.UpdateTarget(); line?.Open(box); e.Handled = true; break;
            }
        }
        base.OnPreviewKeyDown(e);
    }
}

/// <summary>Puts the cells of a table into a grid.</summary>
public sealed class TableView : Grid
{
    public static readonly DependencyProperty TableProperty = DependencyProperty.Register(nameof(Table), typeof(TableLine), typeof(TableView), new PropertyMetadata(null, (d, e) => ((TableView)d).Follow((TableLine?)e.OldValue, (TableLine?)e.NewValue)));
    public TableLine? Table { get => (TableLine?)GetValue(TableProperty); set => SetValue(TableProperty, value); }

    private void Follow(TableLine? old, TableLine? now)
    {
        if (old != null) old.PropertyChanged -= Changed;
        if (now != null) now.PropertyChanged += Changed;
        Build();
    }

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(TableLine.Cells)) Build(); }

    private void Build()
    {
        Children.Clear();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        if (Table is not { } t) return;
        var rows = Math.Max(t.Rows.Count, t.Cells.Select(c => c.Row).DefaultIfEmpty().Max());
        var columns = Math.Max(t.Columns.Count, t.Cells.Select(c => c.Column).DefaultIfEmpty().Max());
        bool hasHeads = t.Columns.Any(c => c.Length > 0), hasNames = t.Rows.Any(r => r.Length > 0);
        for (var i = 0; i <= rows; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // Columns without a width share what the others leave.
        var rest = Enumerable.Range(0, columns).Count(i => t.Widths.ElementAtOrDefault(i) <= 0);
        var share = rest == columns ? 1 : Math.Max(100 - t.Widths.Sum(), 5 * rest) / Math.Max(rest, 1);
        for (var i = 0; i <= columns; i++)
            ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0 ? GridLength.Auto : new GridLength(t.Widths.ElementAtOrDefault(i - 1) is > 0 and var w ? w : share, GridUnitType.Star) });
        void Put(UIElement e, int row, int column) { SetRow(e, row); SetColumn(e, column); Children.Add(e); }
        static TextBlock Head(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        for (var i = 0; hasHeads && i < t.Columns.Count; i++) Put(Head(t.Columns[i]), 0, i + 1);
        for (var i = 0; hasNames && i < t.Rows.Count; i++) Put(Head(t.Rows[i]), i + 1, 0);
        foreach (var c in t.Cells) Put(new ContentPresenter { Content = c, Margin = new Thickness(0, 0, 8, 0) }, Math.Clamp(c.Row, 0, rows), Math.Clamp(c.Column, 0, columns));
    }
}
