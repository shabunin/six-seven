using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using ICSharpCode.AvalonEdit.Rendering;
using SixSeven.Scripting;
using SixSeven.Scripting.Binding;

namespace ScriptStudio;

/// <summary>What the editor shows besides the letters: colours, the place of an error, and what can be written.</summary>
internal sealed class Code
{
    private readonly TextEditor _editor;
    private readonly Mistake _mistake;
    private readonly Beside _beside;
    private readonly BreakMargin? _margin;
    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
    private CompletionWindow? _offers;
    private OverloadInsightWindow? _call;

    /// <param name="hasBreaks">There is a margin where one can say that the script shall stop.</param>
    public Code(TextEditor editor, bool hasBreaks = true)
    {
        _editor = editor;
        (_mistake, _beside) = (new(editor), new(editor));
        editor.TextArea.TextView.BackgroundRenderers.Add(_beside);
        editor.TextArea.TextView.BackgroundRenderers.Add(_mistake);
        if (hasBreaks) editor.TextArea.LeftMargins.Insert(0, _margin = new(editor));
        editor.Options.IndentationSize = 2;
        editor.Options.ConvertTabsToSpaces = true;
        editor.Options.HighlightCurrentLine = hasBreaks;
        editor.Options.EnableHyperlinks = editor.Options.EnableEmailHyperlinks = false;
        editor.TextArea.SelectionCornerRadius = 0;
        editor.MouseHover += (_, e) => Tell(e);
        editor.MouseHoverStopped += (_, _) => _tip.IsOpen = false;
        // Air between the numbers and the code, where there is a dotted line else.
        foreach (var line in editor.TextArea.LeftMargins.OfType<System.Windows.Shapes.Line>()) (line.Stroke, line.Margin) = (Brushes.Transparent, new(5, 0, 7, 0));
        editor.TextArea.TextEntered += Entered;
        // What ends a name only closes the list. It does not know every name, so what was typed stays: Enter, Tab and a click take from it.
        editor.TextArea.TextEntering += (_, e) => { if (e.Text.Length > 0 && !char.IsLetterOrDigit(e.Text[0]) && e.Text[0] is not ('_' or '$' or '-' or ' ')) _offers?.Close(); };
        editor.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.Control) return;
            Offer();
            e.Handled = true;
        };
    }

    /// <summary>What has been written before the text in the editor, for a line that goes on with it.</summary>
    public Func<string> Before { get; init; } = () => "";
    /// <summary>The list of what can be written is open. The keys are for it then.</summary>
    public bool IsOffering => _offers != null;
    /// <summary>Closes that list when what it would write is there already, or when it has nothing for this.</summary>
    public bool IsWritten()
    {
        if (_offers is not { } o) return true;
        if (o.CompletionList.SelectedItem is { } item && item.Text != _editor.Document.GetText(o.StartOffset, Math.Max(0, o.EndOffset - o.StartOffset))) return false;
        o.Close();
        return true;
    }
    /// <summary>Tells the value of an expression while the script has stopped.</summary>
    public Func<string, ScriptValue?>? Ask { get; set; }
    public BreakMargin Margin => _margin!;

    /// <summary>Shows the line where the script has stopped, and the values beside the lines that they come from.</summary>
    public void Stop(int? line, IReadOnlyDictionary<int, string>? values = null)
    {
        (_beside.Here, _beside.Values) = (line, values ?? new Dictionary<int, string>());
        if (_margin != null) { _margin.Here = line; _margin.InvalidateVisual(); _editor.Options.HighlightCurrentLine = line == null; }
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        if (line is not { } l || l > _editor.Document.LineCount) return;
        _editor.TextArea.Caret.Position = new(l, 1);
        _editor.ScrollTo(l, 1);
    }

    /// <summary>Takes the colours that the program has now.</summary>
    public void Dress()
    {
        var area = _editor.TextArea;
        Brush Of(string name) => Theme.Brush(_editor, name);
        (_editor.Background, _editor.Foreground, _editor.LineNumbersForeground) = (Of("Page"), Of("Code"), Of("Number"));
        (area.SelectionBrush, area.SelectionForeground, area.SelectionBorder, area.Caret.CaretBrush) = (Of("Selection"), null, null, Of("Code"));
        (area.TextView.CurrentLineBackground, area.TextView.CurrentLineBorder) = (Of("CodeRow"), new Pen(Brushes.Transparent, 0));
        _mistake.Brush = Of("Removed");
        (_beside.Row, _beside.Words) = (Of("Here"), Of("Beside"));
        if (_margin != null) { (_margin.Dot, _margin.Arrow, _margin.Edge, _margin.Back) = (Of("Dot"), Of("Arrow"), Of("ArrowEdge"), Of("Page")); _margin.InvalidateVisual(); }
        _editor.SyntaxHighlighting = Highlighting(_editor);
        Theme.PutSystem(_colours, _editor);
        area.TextView.Redraw();
    }

    private static IHighlightingDefinition Highlighting(FrameworkElement at)
    {
        using var s = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("JavaScript.xshd")!);
        var text = s.ReadToEnd().Replace("$Globals", string.Join('|', TypeScript.Globals.Members.Select(m => m.Name)));
        foreach (var name in new[] { "Comment", "String", "Code", "Digits", "Keyword", "Ours", "Call" }) text = text.Replace($"\"${name}\"", $"\"{((SolidColorBrush)Theme.Brush(at, name)).Color.ToString().Remove(1, 2)}\"");
        using var r = XmlReader.Create(new StringReader(text));
        return HighlightingLoader.Load(r, HighlightingManager.Instance);
    }

    // ------------------------------------------------------------ errors

    public void Show(ScriptError? error)
    {
        _mistake.At = error is { File: null, Line: > 0 } && error.Line <= _editor.Document.LineCount ? error : null;
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        if (_mistake.At == null) return;
        _editor.ScrollTo(error!.Line, error.Column);
        _editor.TextArea.Caret.Position = new(error.Line, Math.Max(1, error.Column));
    }

    /// <summary>The line and the wavy line below what is wrong.</summary>
    private sealed class Mistake(TextEditor editor) : IBackgroundRenderer
    {
        public ScriptError? At { get; set; }
        public Brush Brush { get; set; } = Brushes.Red;
        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView view, DrawingContext d)
        {
            if (At is not { } e || !view.VisualLinesValid || e.Line > editor.Document.LineCount) return;
            var line = editor.Document.GetLineByNumber(e.Line);
            var from = Math.Min(line.Offset + Math.Max(0, e.Column - 1), line.EndOffset);
            var to = from;
            while (to < line.EndOffset && (char.IsLetterOrDigit(editor.Document.GetCharAt(to)) || editor.Document.GetCharAt(to) is '_' or '.')) to++;
            var pen = new Pen(Brush, 1.3);
            foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = from, EndOffset = Math.Max(to, Math.Min(from + 1, line.EndOffset)) }))
            {
                var wave = new StreamGeometry();
                using (var g = wave.Open())
                {
                    g.BeginFigure(new(r.Left, r.Bottom - 1), false, false);
                    for (var x = 2.0; x < Math.Max(8, r.Width); x += 2) g.LineTo(new(r.Left + x, r.Bottom - (x % 4 == 0 ? 1 : 3)), true, true);
                }
                d.DrawGeometry(null, pen, wave);
            }
        }
    }

    /// <summary>The line where the script has stopped, and values behind the ends of the lines.</summary>
    private sealed class Beside(TextEditor editor) : IBackgroundRenderer
    {
        public int? Here { get; set; }
        public IReadOnlyDictionary<int, string> Values { get; set; } = new Dictionary<int, string>();
        public Brush Row { get; set; } = Brushes.Yellow;
        public Brush Words { get; set; } = Brushes.Gray;
        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView view, DrawingContext d)
        {
            if (!view.VisualLinesValid || Here == null) return;
            foreach (var line in view.VisualLines)
            {
                var number = line.FirstDocumentLine.LineNumber;
                var top = line.VisualTop - view.VerticalOffset;
                if (number == Here) d.DrawRectangle(Row, null, new(0, top, view.ActualWidth, line.Height));
                if (!Values.TryGetValue(number, out var text)) continue;
                var x = line.GetVisualPosition(line.VisualLength, VisualYPosition.TextTop).X - view.HorizontalOffset + 24;
                var words = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(editor.FontFamily, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), editor.FontSize - 1, Words, VisualTreeHelper.GetDpi(view).PixelsPerDip) { MaxTextWidth = 460, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                d.DrawText(words, new(x, top + (line.Height - words.Height) / 2));
            }
        }
    }

    // ------------------------------------------------------------ what something is

    /// <summary>Tells about the name below the mouse: its value when the script has stopped, and else what it is for.</summary>
    private void Tell(MouseEventArgs e)
    {
        // While something is written the list has that place.
        if (_offers != null || _call != null || _editor.GetPositionFromPoint(e.GetPosition(_editor)) is not { } at) return;
        var offset = _editor.Document.GetOffset(at.Location);
        object? about = null;
        if (Ask != null && Path(offset) is { } path && Ask(path) is { Kind: not ValueKind.Error } value) about = new Explanation(new(path, SuggestionKind.Variable, $"{path} = {value.Text}"), _editor);
        else if (CodeHelp.About(_editor.Text, offset) is { } known) about = new Explanation(known, _editor);
        if (about == null) return;
        (_tip.PlacementTarget, _tip.Content, _tip.IsOpen) = (_editor, about, true);
        e.Handled = true;
    }

    /// <summary>The names with dots up to the one at a place: device.space.name. Functions are not called by looking.</summary>
    private string? Path(int offset)
    {
        var text = _editor.Text;
        bool Is(int i) => i >= 0 && i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '$');
        if (!Is(offset)) return null;
        var (from, to) = (offset, offset);
        while (Is(to)) to++;
        while (Is(from - 1) || from > 1 && text[from - 1] == '.' && Is(from - 2)) from--;
        return char.IsDigit(text[from]) || to < text.Length && text[to] == '(' ? null : text[from..to];
    }

    // ------------------------------------------------------------ what can be written

    private readonly ResourceDictionary _colours = [];

    private void Entered(object sender, TextCompositionEventArgs e)
    {
        if (_offers == null)
        {
            if (e.Text is "\"" or "'") Offer(true);
            else if (e.Text == "." || e.Text.Length == 1 && char.IsLetter(e.Text[0]) && IsBegun()) Offer();
        }
        if (e.Text is "(" or ",") Explain();
        else if (e.Text == ")") _call?.Close();
    }

    /// <summary>The letter that was typed is the first one of a name.</summary>
    private bool IsBegun() => _editor.CaretOffset < 2 || _editor.Document.GetCharAt(_editor.CaretOffset - 2) is var c && !char.IsLetterOrDigit(c) && c is not ('_' or '$' or '.');

    /// <param name="onlyValues">Only what a text can be one of. After the mark that ends a text there is nothing to list.</param>
    public void Offer(bool onlyValues = false)
    {
        var before = Before();
        var all = CodeHelp.At(before + _editor.Text, before.Length + _editor.CaretOffset, out var start);
        if (all.Count == 0 || onlyValues && all[0].Kind != SuggestionKind.Value) return;
        _tip.IsOpen = false;
        start = Math.Max(0, start - before.Length);
        _offers = new(_editor.TextArea) { StartOffset = start, Width = 300, MaxHeight = 260, CloseWhenCaretAtBeginning = false, Background = Theme.Brush(_editor, "Popup"), Foreground = Theme.Brush(_editor, "Text"), BorderBrush = Theme.Brush(_editor, "PopupEdge") };
        (_offers.BorderThickness, _offers.UseLayoutRounding) = (new(1), true);
        _offers.Resources.MergedDictionaries.Add(_colours);
        foreach (var s in all.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)) _offers.CompletionList.CompletionData.Add(new Offered(s, _editor));
        _offers.CompletionList.ListBox.Background = _offers.Background;
        _offers.CompletionList.ListBox.Foreground = _offers.Foreground;
        _offers.CompletionList.ListBox.BorderThickness = default;
        var list = _offers.CompletionList;
        // The keyboard stays with the editor, and Enter takes the row that is chosen here.
        Marked.SetIsLed(list.ListBox, true);
        list.ListBox.ItemContainerStyle = new(typeof(ListBoxItem), (Style)_editor.FindResource(Looks.Key("ListRow"))) { Setters = { new Setter(Control.PaddingProperty, new Thickness(6, 1, 6, 1)) } };
        void Follow(object? sender, EventArgs e) => _editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => (list.SelectedItem as Offered)?.Follow());
        _offers.SizeChanged += Follow;
        _offers.LocationChanged += Follow;
        _offers.Closed += (_, _) => _offers = null;
        _offers.CompletionList.SelectItem(_editor.Document.GetText(start, _editor.CaretOffset - start));
        _offers.Show();
    }

    private void Explain()
    {
        _call?.Close();
        var before = Before();
        if (CodeHelp.Call(before + _editor.Text, before.Length + _editor.CaretOffset) is not var (f, _)) return;
        _call = new(_editor.TextArea) { Provider = new OneCall(f), Background = Theme.Brush(_editor, "Tip"), Foreground = Theme.Brush(_editor, "Text"), BorderBrush = Theme.Brush(_editor, "PopupEdge") };
        _call.UseLayoutRounding = true;
        _call.Closed += (_, _) => _call = null;
        _call.Show();
    }

    private sealed class OneCall(Suggestion f) : IOverloadProvider
    {
        public int SelectedIndex { get; set; }
        public int Count => 1;
        public string CurrentIndexText => "";
        public object CurrentHeader => f.Signature;
        public object CurrentContent => f.Text;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
    }
}

/// <summary>A line of the list of what can be written.</summary>
internal sealed class Offered(Suggestion s, FrameworkElement at) : ICompletionData
{
    public ImageSource? Image => null;
    public string Text => s.Name;
    public object Content => new Offer(s);
    public object? Description => _shown = s.Signature.Length + s.Text.Length == 0 ? null : new Explanation(s, at);
    private Explanation? _shown;

    /// <summary>The list has become shorter or longer, or it is somewhere else now: what is told about this line goes with it.</summary>
    public void Follow()
    {
        if (_shown == null || LogicalTreeHelper.GetParent(_shown) is not ToolTip { IsOpen: true } tip) return;
        // A tip looks for its place again when it is asked to stand elsewhere.
        tip.HorizontalOffset++;
        tip.HorizontalOffset--;
    }
    public double Priority => s.Kind switch { SuggestionKind.Variable => 3, SuggestionKind.Keyword => 0, _ => 1 };
    public void Complete(TextArea area, ISegment segment, EventArgs how) => area.Document.Replace(segment, s.Name);
}
