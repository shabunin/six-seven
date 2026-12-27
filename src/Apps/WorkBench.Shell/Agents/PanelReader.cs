using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Calendar = System.Windows.Controls.Calendar;
using Readable = Portable.Readable;

namespace SixSeven.Host;

/// <summary>
/// Reads a window of an app as text, for an agent: each thing that a person sees there, with its name and its value. It looks at the
/// elements of WPF and not at a picture. What says something only as a picture is named, and what lies under something else is left out.
/// </summary>
internal sealed partial class PanelReader
{
    /// <summary>So many rows of a list are told at once, and so many lines of a tree.</summary>
    internal const int MostRows = 25, MostBranches = 60;
    private const int MostName = 160, MostText = 600, MostValue = 300, MostChoices = 6;
    /// <summary>So much is told of a long text in a row that people do not see all of either.</summary>
    private const int MostInRow = 80;

    private readonly UIElement _root;
    private readonly List<PanelThing> _things = [];
    private readonly List<PanelThing> _nameless = [];
    private readonly List<PanelThing> _labels = [];
    private readonly Dictionary<ItemsControl, PanelThing> _lists = [];
    /// <summary>The one thing that is read by itself. Null when a window or the rows of a list are read.</summary>
    private readonly DependencyObject? _wanted;
    /// <summary>The way through the elements is in that thing now, so nothing is cut off.</summary>
    private bool _isWhole;
    /// <summary>What was found in it.</summary>
    private readonly HashSet<PanelThing> _found = [];

    private PanelReader(UIElement root, DependencyObject? wanted = null) => (_root, _wanted) = (root, wanted);

    /// <summary>Reads a window. Null for one that only says something about what the mouse is on.</summary>
    /// <param name="panel">The window that the panel of the app is in.</param>
    public static PanelPage? Read(HwndSource source, PanelIds ids, Window? panel = null)
    {
        if (source is not { IsDisposed: false, RootVisual: UIElement { IsVisible: true } root }) return null;
        // A menu that is closed fades out for a moment.
        if (LogicalTreeHelper.GetParent(root) is Popup { IsOpen: false }) return null;
        var title = (root as Window)?.Title;
        if (title == null)
        {
            var first = Below(root).OfType<FrameworkElement>().Take(12).ToList();
            if (first.Any(e => e is ToolTip)) return null;
            title = first.Any(e => e is ContextMenu || e.TemplatedParent is MenuItem) ? "Menu" : first.Any(e => e.TemplatedParent is ComboBox) ? "Choices" : "Popup";
        }
        var r = new PanelReader(root);
        r.Go(root, default);
        return new(source, title, r.Finish(ids)) { IsPanel = root == panel, IsPopup = root is not Window };
    }

    /// <summary>Reads rows of a list, also those that are not in view. The list is scrolled for that.</summary>
    /// <param name="from">The first of them, counted from one.</param>
    public static IReadOnlyList<PanelThing> Rows(ItemsControl list, int from, PanelIds ids)
    {
        if (RootOf(list) is not { } root) return [];
        var r = new PanelReader(root);
        r.ListOf(list, default);
        for (var i = from - 1; i < Math.Min(list.Items.Count, from - 1 + MostRows); i++)
            if (Bring(list, i) is { } row) r.Go(row, default);
        // Those that went out of view again meanwhile keep their numbers, for these belong to the items.
        return r.Finish(ids, false);
    }

    /// <summary>
    /// Reads one thing with all that is in it, and all of its value. Its window is read as always for that, and only this
    /// thing is not cut off. For what stands around a thing says what it is called and whether it is for the user alone:
    /// a text beside it, or what stands over its column. So a thing is the same by itself as on its page.
    /// </summary>
    public static IReadOnlyList<PanelThing> Whole(DependencyObject element, PanelIds ids)
    {
        if (RootOf(element) is not { } root) return [];
        // A window does not tell all of a long list or tree at once. What is further down has its line around it, or nothing.
        foreach (var from in new[] { root, LineOf(element), element })
        {
            if (from == null) continue;
            var r = new PanelReader(root, element);
            r.Go(from, default);
            // Nothing is told of a row that a window leaves out, though the way comes by it.
            if (r._found.Count > 0) return r.Finish(ids, from == root);
        }
        return [];
    }

    /// <summary>What one thing says when it is asked for by itself. A box tells its choices as well.</summary>
    /// <param name="thing">As its page has it.</param>
    public static string Alone(PanelThing thing, PanelIds ids)
    {
        // The page does not tell the choices of a box that is for the user alone. Neither does the box itself.
        if (thing.Element is ComboBox box) return thing.IsForUser ? thing.Line : $"{thing.Line}\n{AllChoices(box)}";
        return string.Join('\n', Lines(Whole(thing.Element, ids)));
    }

    /// <summary>The lines of what was read by itself. Each thing has its own, but for what stands in a line that is among them.</summary>
    public static IEnumerable<string> Lines(IReadOnlyList<PanelThing> things)
    {
        var all = things.ToHashSet();
        return things.Where(t => t.IsLine || !t.IsLabel && (t.Row == null || !all.Contains(t.Row))).Select(t => t.Line);
    }

    private static string AllChoices(ComboBox box)
    {
        var words = box.Items.Cast<object>().Select(i => WordsOrSign(Readable.WordsOf(box, i))).ToList();
        return words.TrueForAll(w => w.Length == 0) || !SaysWhatIsSeen(box) ? "Its choices can be read when it is open." : string.Join('\n', words.Select(w => $"- {w}"));
    }

    private static UIElement? RootOf(DependencyObject e) => PresentationSource.FromDependencyObject(e)?.RootVisual as UIElement;

    /// <summary>The row of a list or the line of a tree that something stands in. Null for what stands in none, and for such a line itself.</summary>
    private static DependencyObject? LineOf(DependencyObject element)
    {
        static bool IsLine(DependencyObject d) => d is DataGridRow or ListBoxItem or TreeViewItem || IsOwnLine(d);
        static DependencyObject? Above(DependencyObject d) => d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        if (IsLine(element)) return null;
        for (var d = Above(element); d != null; d = Above(d))
            if (IsLine(d)) return d;
        return null;
    }

    // ------------------------------------------------------------ the way through the elements

    /// <param name="Row">The line that it stands in.</param>
    /// <param name="IsNamed">Its text is told already. Only what can be used in there is of interest.</param>
    /// <param name="Level">How deep it is in a tree.</param>
    private readonly record struct At(PanelThing? Row, int Column, bool IsNamed, int Level);

    private void All(DependencyObject d, At at)
    {
        var count = VisualTreeHelper.GetChildrenCount(d);
        // In the order in which they were put there. WPF gives them in the order in which they lie on each other, and an open tab comes last then.
        var own = d is Panel { Children: var all } && all.Count == count ? all : null;
        for (var i = 0; i < count; i++) Go(own?[i] ?? VisualTreeHelper.GetChild(d, i), at);
    }

    private void Go(DependencyObject d, At at)
    {
        if (d != _wanted || _isWhole) { Walk(d, at); return; }
        // The one thing that is asked for. A line of a tree begins at the left edge then, as it does when nothing is above it.
        _isWhole = true;
        try { Walk(d, at with { Level = 0 }); }
        finally { _isWhole = false; }
    }

    private void Walk(DependencyObject d, At at)
    {
        if (d is UIElement { IsVisible: false } or UIElement { Opacity: < 0.02 }) return;
        if (d is UIElement { RenderSize: { Width: < 0.5 } or { Height: < 0.5 } } and not Panel and not Decorator) return;
        if (IsWeb(d)) { Add(d, "web page", at); return; }
        if (IsSign(d)) return;
        switch (d)
        {
            case PasswordBox p:
            {
                using var secret = p.SecurePassword;
                Add(p, "password", at, notes: [secret.Length > 0 ? "filled" : "empty"]);
                return;
            }
            case TextBox t: Field(t, t.Text, t.IsReadOnly, at); return;
            case RichTextBox t: Field(t, new TextRange(t.Document.ContentStart, t.Document.ContentEnd).Text, t.IsReadOnly, at); return;
            case FlowDocumentScrollViewer { Document: { } text }: Say(d, new TextRange(text.ContentStart, text.ContentEnd).Text, at); return;
            case FlowDocumentReader { Document: { } text }: Say(d, new TextRange(text.ContentStart, text.ContentEnd).Text, at); return;
            case ComboBox c when Readable.IsOnlyShown(c) || !c.IsHitTestVisible: Say(c, Chosen(c), at); return;
            case ComboBox c: Add(c, "choice", at, value: Chosen(c), notes: [Choices(c)]); return;
            case DatePicker p: Add(p, "date", at, value: p.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""); return;
            case Calendar c: Add(c, "calendar", at, value: c.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""); return;
            case Slider s: Add(s, "slider", at, value: Number(s.Value), notes: [$"{Number(s.Minimum)} to {Number(s.Maximum)}"]); return;
            case ProgressBar b: Add(b, "progress", at, value: b.IsIndeterminate ? "busy" : $"{Number(b.Value)} of {Number(b.Maximum)}"); return;
            // Rows are brought into view when they are wanted.
            case ScrollBar or GridSplitter or Thumb or Separator: return;
            // The arrow of a branch, of an expander or of a box: its line has the same.
            case ToggleButton { TemplatedParent: TreeViewItem or ComboBox }: return;
            case ToggleButton { TemplatedParent: HeaderedItemsControl line } when IsOwnLine(line): return;
            case ToggleButton { TemplatedParent: ToolBar, IsEnabled: false }: return;
            case ToggleButton { TemplatedParent: Expander e } b: Add(b, "expander", at, TextOf(b), notes: [e.IsExpanded ? "open" : "closed"]); return;
            // In a table that is not being edited it only shows its value.
            case CheckBox { IsHitTestVisible: false } c when at.Row != null: Say(c, OnOff(c.IsChecked), at); return;
            case CheckBox c: Add(c, "check", at, TextOf(c), notes: [OnOff(c.IsChecked)]); return;
            case RadioButton c: Add(c, "radio", at, TextOf(c), notes: [c.IsChecked == true ? "on" : null]); return;
            case ToggleButton b: Add(b, "toggle", at, TextOf(b), notes: [OnOff(b.IsChecked)]); return;
            // What stands over the columns is told with the list.
            case DataGridColumnHeader or GridViewColumnHeader or DataGridColumnHeadersPresenter or GridViewHeaderRowPresenter or DataGridRowHeader: return;
            // The corner of a table, which selects all of it.
            case ButtonBase { Command: { } all } when all == DataGrid.SelectAllCommand: return;
            case ButtonBase b: Add(b, "button", at, TextOf(b)); return;
            case TabItem t: Add(t, "tab", at, TextOf(t), notes: [t.IsSelected ? "open" : null]); All(t, at with { IsNamed = true }); return;
            case TreeViewItem or HeaderedItemsControl when d is TreeViewItem || IsOwnLine(d): Branch((HeaderedItemsControl)d, at); return;
            case DataGridRow or ListBoxItem: Row((FrameworkElement)d, at); return;
            // Some have a field among the lines of a menu.
            case MenuItem m when Below(m).Any(x => x is TextBox { IsVisible: true } or ComboBox { IsVisible: true }): All(m, at); return;
            case MenuItem m: Add(m, "menu", at, TextOf(m), notes: [m.HasItems ? "has more" : null, m.IsChecked ? "on" : null]); return;
            case TextBlock t:
                if (!at.IsNamed) Say(t, t.Text, at);
                foreach (var h in Links(t)) Add(h, "link", at, Clean(new TextRange(h.ContentStart, h.ContentEnd).Text));
                // Something that stands in the middle of a text.
                All(t, at with { IsNamed = true });
                return;
            case AccessText t: if (!at.IsNamed) Say(t, WithoutKeys(t.Text), at); return;
            case Image { Source: { } from } i: Picture(i, from, at); return;
            case ItemsControl list when list is ListBox or DataGrid or TreeView: ListOf(list, at); All(list, at); return;
        }
        if (d is Control { Focusable: true } own && !IsOfWpf(own) && !Below(own).Any(x => x is TextBoxBase or ButtonBase or Selector or RangeBase)
            && UIElementAutomationPeer.CreatePeerForElement(own)?.GetPattern(PatternInterface.Value) is IValueProvider text0)
        {
            // An editor of another maker. It says itself what is in it.
            Field(own, text0.Value, text0.IsReadOnly, at);
            return;
        }
        // Something else that listens to the mouse. But not a whole part of the panel: what is in there is told one by one.
        if (!at.IsNamed && at.Row == null && d is FrameworkElement { IsEnabled: true } any and not (Window or ScrollViewer or UserControl) && Readable.IsPressed(any) && IsOneThing(any))
        {
            Add(any, "area", at, Short(TextOf(any), MostName));
            All(any, at with { IsNamed = true });
            return;
        }
        if (d is FrameworkElement drawn && !IsOfWpf(drawn)) Drawing(drawn, at);
        All(d, at);
    }

    /// <summary>A line of a tree, with what stands in it. The lines below it follow.</summary>
    private void Branch(HeaderedItemsControl d, At at)
    {
        var top = d;
        while (ItemsControl.ItemsControlFromItemContainer(top) is HeaderedItemsControl above && (above is TreeViewItem || IsOwnLine(above))) top = above;
        var list = ItemsControl.ItemsControlFromItemContainer(top) is { } tree ? ListOf(tree, at) : null;
        if (list != null && ++list.Last > MostBranches && !_isWhole) return;
        var parts = OwnParts(d);
        var isOpen = d is TreeViewItem i ? i.IsExpanded : Flag(d, "IsExpanded");
        // What a field in there holds is told with the field, and would give the line another name after each change.
        string Words(bool isWithFields) => string.Join(' ', parts.Where(p => p is not (ToggleButton or TextBoxBase or ComboBox or PasswordBox)).Select(p => TextOf(p, isWithFields)).Where(t => t.Length > 0));
        var text = Words(false) is { Length: > 0 } own ? own : Words(true);
        var line = Add(d, "branch", at with { Row = null }, Short(text, MostName), notes: [d.HasItems ? isOpen ? "open" : $"closed, {d.Items.Count} in it" : null, (d is TreeViewItem t ? t.IsSelected : Flag(d, "IsSelected")) ? "chosen" : null], list: list);
        foreach (var p in parts) Go(p, at with { Row = line, IsNamed = true });
        // Some leave an empty line between two others.
        if (line is { Name: "", Tip: "", Parts.Count: 0 } && !d.HasItems && !Below(d).Any(x => x is Image or Shape and not Rectangle)) { _things.Remove(line); _nameless.Remove(line); }
        if (isOpen && Below(d).OfType<ItemsPresenter>().FirstOrDefault() is { } below) All(below, at with { Level = at.Level + 1 });
    }

    private void Row(FrameworkElement d, At at)
    {
        var list = ItemsControl.ItemsControlFromItemContainer(d) is { } owner ? ListOf(owner, at) : null;
        if (list != null)
        {
            var number = ((ItemsControl)list.Element).ItemContainerGenerator.IndexFromContainer(d) + 1;
            if (list.First > 0 && number >= list.First + MostRows || list.Last - list.First >= MostRows - 1 && list.First > 0) return;
            if (list.First == 0) list.First = number;
            list.Last = number;
        }
        // One that is switched off and says nothing only keeps a place.
        if (!d.IsEnabled && TextOf(d).Length == 0 && Tip(d).Length == 0) return;
        var row = Add(d, "row", at with { Row = null }, notes: [d is DataGridRow { IsSelected: true } or ListBoxItem { IsSelected: true } ? "chosen" : null], list: list);
        if (CellsOf(d) is { } cells)
        {
            for (var i = 0; i < cells.Count; i++) if (cells[i] is { } cell) Go(cell, at with { Row = row, Column = i, IsNamed = false });
            foreach (var more in Below(d).OfType<DataGridDetailsPresenter>().Where(p => p.IsVisible).Take(1)) All(more, at with { Row = null });
        }
        else All(d, at with { Row = row, Column = 0, IsNamed = false });
    }

    private PanelThing ListOf(ItemsControl list, At at)
    {
        if (_lists.TryGetValue(list, out var known)) return known;
        return _lists[list] = Add(list, "list", at, heads: [.. ColumnsOf(list).Select(c => c.Head)], count: list.Items.Count);
    }

    // ------------------------------------------------------------ tables

    /// <summary>The columns of a table that can be seen, in the order in which they stand. None for a list without columns.</summary>
    internal static IReadOnlyList<(object Column, string Head)> ColumnsOf(ItemsControl list)
    {
        IEnumerable<(object Column, object? Head)> all = list switch
        {
            DataGrid g => g.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex).Select(c => ((object)c, (object?)c.Header)),
            ListView { View: GridView v } => v.Columns.Select(c => ((object)c, (object?)c.Header)),
            _ => [],
        };
        var heads = HeadsOf(list).ToList();
        return [.. all.Select(c => (c.Column, heads.FirstOrDefault(h => ColumnOf(h) == c.Column) is { } head && TextOf(head) is { Length: > 0 } text ? Short(text, 60) : c.Head is string s ? Clean(s) : "?"))];
    }

    private static object? ColumnOf(FrameworkElement head) => head switch { DataGridColumnHeader h => h.Column, GridViewColumnHeader h => h.Column, _ => null };

    /// <summary>What stands over the columns of a table, and can be pressed to sort it.</summary>
    internal static IEnumerable<FrameworkElement> HeadsOf(ItemsControl list)
    {
        IEnumerable<FrameworkElement> In(DependencyObject d)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is DataGridColumnHeader { Column: not null } or GridViewColumnHeader { Column: not null }) yield return (FrameworkElement)c;
                // Not through all the rows.
                else if (c is not (DataGridRow or ListBoxItem)) foreach (var h in In(c)) yield return h;
            }
        }
        return list is DataGrid or ListView { View: GridView } ? In(list) : [];
    }

    /// <summary>The cells of a row, one for each column that can be seen. Null when it is no table.</summary>
    internal static IReadOnlyList<UIElement?>? CellsOf(FrameworkElement row)
    {
        if (row is DataGridRow && ItemsControl.ItemsControlFromItemContainer(row) is DataGrid grid)
        {
            var cells = Below(row).OfType<DataGridCell>().ToList();
            return [.. ColumnsOf(grid).Select(c => cells.FirstOrDefault(x => x.Column == c.Column))];
        }
        if (row is ListViewItem && ItemsControl.ItemsControlFromItemContainer(row) is ListView { View: GridView v } && Below(row).OfType<GridViewRowPresenter>().FirstOrDefault() is { } line)
            return [.. v.Columns.Select((_, i) => i < VisualTreeHelper.GetChildrenCount(line) ? VisualTreeHelper.GetChild(line, i) as UIElement : null)];
        return null;
    }

    /// <summary>The row of a list with this number. It is brought into view when it has to be. Null when it cannot be seen.</summary>
    internal static FrameworkElement? Bring(ItemsControl list, int index)
    {
        if (index < 0 || index >= list.Items.Count) return null;
        var rows = list.ItemContainerGenerator;
        if (rows.ContainerFromIndex(index) is FrameworkElement { IsVisible: true } there) return there;
        if (!list.IsGrouping && Readable.PanelOf(list) is VirtualizingPanel panel) panel.BringIndexIntoViewPublic(index);
        else if (list is DataGrid g) g.ScrollIntoView(list.Items[index]);
        else if (list is ListBox b) b.ScrollIntoView(list.Items[index]);
        list.UpdateLayout();
        return rows.ContainerFromIndex(index) as FrameworkElement;
    }

    // ------------------------------------------------------------ one thing

    private PanelThing Add(DependencyObject e, string kind, At at, string words = "", string? value = null, IEnumerable<string?>? notes = null, IReadOnlyList<string>? heads = null, int count = 0, PanelThing? list = null)
    {
        var name = Clean(words);
        if (name.Length == 0 && kind is not ("row" or "text")) name = Clean(AutomationProperties.GetName(e));
        if (name.Length == 0 && WholeOf(e) is { } whole && whole != e) name = Clean(AutomationProperties.GetName(whole));
        if (name.Length == 0 && kind is not ("row" or "text") && e is UIElement u && AutomationProperties.GetLabeledBy(u) is { } by) name = TextOf(by);
        var thing = new PanelThing
        {
            Element = e, Kind = kind, Name = Short(name, MostName), Value = value, Row = at.Row, Column = at.Column, Level = at.Level, List = list, Heads = heads ?? [], Count = count,
            IsEnabled = (e as UIElement)?.IsEnabled ?? (e as ContentElement)?.IsEnabled ?? true, Place = Where(e as UIElement ?? AboveOf(e)), Tip = Tip(e),
        };
        foreach (var note in notes ?? []) if (note != null) thing.Notes.Add(note);
        if (!thing.IsText && !thing.IsEnabled) thing.Notes.Add("disabled");
        if (e is FrameworkElement && Validation.GetHasError(e)) thing.Notes.Add($"wrong: {Short(Clean(Validation.GetErrors(e).FirstOrDefault()?.ErrorContent?.ToString()), MostName)}");
        _things.Add(thing);
        if (_isWhole) _found.Add(thing);
        at.Row?.Parts.Add(thing);
        if (thing.Name.Length == 0 && !thing.IsLine && kind != "web page") _nameless.Add(thing);
        return thing;
    }

    /// <summary>A text that can only be read.</summary>
    private void Say(DependencyObject d, string? words, At at)
    {
        var text = Clean(words);
        // In a row a sign often says what no word does.
        if (text.Length == 0 && at.Row != null && SignOf(words) is { Length: > 0 } sign) text = Tip(d) is { Length: > 0 } tip ? tip : sign;
        if (text.Length == 0) return;
        var isCut = at.Row != null && d is TextBlock { TextTrimming: not TextTrimming.None, TextWrapping: TextWrapping.NoWrap };
        var thing = Add(d, "text", at, value: Short(text, _isWhole ? int.MaxValue : isCut ? MostInRow : MostText));
        // It says all by itself. But another thing may be called by it.
        _nameless.Remove(thing);
        if (text.Length < 120 && HasWords(text)) _labels.Add(thing);
    }

    private void Field(UIElement e, string text, bool isReadOnly, At at)
    {
        // Somebody who writes gets to know where a line ends, and can write that as well.
        var value = text.TrimEnd('\r', '\n').ReplaceLineEndings("\\n").Replace('\t', ' ');
        if (!_isWhole && value.Length > MostValue) value = $"{value[..MostValue]}… ({value.Length} letters)";
        if (!isReadOnly) Add(e, "field", at, value: value);
        else if (value.Trim().Length > 0) Add(e, "text", at, value: value);
    }

    private void Picture(Image i, ImageSource from, At at)
    {
        var file = FileOf(from);
        // In a row a small one often says what no word does.
        if (at.Row != null) { if (!at.IsNamed && (Tip(i) is { Length: > 0 } tip ? tip : file) is { Length: > 0 } name) _nameless.Remove(Add(i, "picture", at, name)); return; }
        if (at.IsNamed) return;
        if (Readable.IsPressed(i)) Add(i, "area", at);
        else if (i.RenderSize is { Width: >= 48, Height: >= 48 }) Add(i, "picture", at);
    }

    /// <summary>What an element of an app draws itself. Its letters can be read, lines and pictures cannot.</summary>
    private void Drawing(FrameworkElement e, At at)
    {
        if (at.IsNamed) return;
        DrawingGroup? all;
        try { all = VisualTreeHelper.GetDrawing(e); } catch (InvalidOperationException) { return; }
        if (all == null) return;
        var (words, hasPicture) = (new List<(double Y, double X, string Text)>(), false);
        void Look(System.Windows.Media.Drawing d, Matrix to)
        {
            switch (d)
            {
                case DrawingGroup g:
                    var inner = to;
                    if (g.Transform is { } t) inner.Prepend(t.Value);
                    foreach (var c in g.Children) Look(c, inner);
                    break;
                case GlyphRunDrawing { GlyphRun: { Characters: { } letters } run }: words.Add((Math.Round(to.Transform(run.BaselineOrigin).Y / 4), to.Transform(run.BaselineOrigin).X, string.Concat(letters))); break;
                case ImageDrawing { Rect: { Width: >= 40, Height: >= 40 } }: hasPicture = true; break;
                case GeometryDrawing { Geometry: { } shape and not RectangleGeometry } when shape.Bounds is { Width: >= 40, Height: >= 20 }: hasPicture = true; break;
            }
        }
        Look(all, Matrix.Identity);
        var text = Clean(string.Join(' ', words.OrderBy(w => w.Y).ThenBy(w => w.X).Select(w => w.Text)));
        if (text.Length > 0 || hasPicture) Add(e, "drawing", at, value: text.Length > 0 ? Short(text, MostText) : null);
    }

    // ------------------------------------------------------------ names, and what is not told

    private IReadOnlyList<PanelThing> Finish(PanelIds ids, bool isAll = true)
    {
        if (isAll)
        {
            // What is asked for by itself is told also when something lies over it, and so is the line that it stands in.
            bool IsWanted(PanelThing t) => _found.Contains(t) || t.Parts.Exists(_found.Contains);
            var hidden = _things.Where(t => t.Row == null && !IsWanted(t) && t.Element is UIElement e && Reach(e) switch { "squeezed" => true, "covered" => !(t.IsText && IsSeen(e)), _ => false }).ToHashSet();
            _things.RemoveAll(t => hidden.Contains(t) || t.Row != null && hidden.Contains(t.Row));
            _nameless.RemoveAll(hidden.Contains);
            _labels.RemoveAll(hidden.Contains);
        }
        // A text that names what stands on its line is not the name of what stands under it as well.
        foreach (var t in _nameless.OrderBy(t => OnItsLine(t) == null)) NameFromAround(t);
        foreach (var t in _things) Protect(t);
        if (_things.Any(t => Terms().IsMatch(t.Value ?? "") || Terms().IsMatch(t.Name)))
            foreach (var t in _things.Where(t => t.Kind is "button" or "check" or "radio" or "toggle" or "link" && Agree().IsMatch(t.Name))) OnlyUser(t, "only the user agrees to terms");
        foreach (var t in _things) t.Id = ids.Of(t);
        if (_wanted == null) return _things;
        var whole = _things.Where(_found.Contains).ToList();
        // A line comes with its list, which says what stands over the columns.
        if (whole is [{ IsLine: true, List: { } list }, ..] && !_found.Contains(list) && _things.Contains(list)) whole.Insert(0, list);
        return whole;
    }

    private void NameFromAround(PanelThing t)
    {
        var isPressed = t.Kind is "button" or "area" or "toggle" or "drawing" or "picture" or "tab" or "menu" or "expander";
        if (isPressed && t.Tip.Length > 0) { t.Name = Short(t.Tip, MostName); return; }
        // An icon in it may have the words.
        if (isPressed && t.Element is UIElement e && Below(e).Take(12).Select(Tip).FirstOrDefault(x => x.Length > 0) is { } inner) { t.Name = Short(inner, MostName); return; }
        if (t.Row is { List: { Heads.Count: > 0 } table } && t.Column < table.Heads.Count) { t.Name = table.Heads[t.Column]; return; }
        if (Beside(t) is { } label)
        {
            // A heading with a button at its end is not the name of the button.
            if (isPressed && t.Kind != "toggle") { t.Notes.Add($"beside \"{Short(label.Value!, 40)}\""); (t.Name, t.IsInner) = (InnerNameOf(t.Element), true); return; }
            t.Name = label.Value!.TrimEnd(':', ' ');
            label.IsLabel = true;
            if (OnItsLine(t) == label) _taken.Add(label);
            return;
        }
        if (t.Tip.Length > 0) { t.Name = Short(t.Tip, MostName); return; }
        if (t.Kind == "field" && HintOf(t.Element) is { Length: > 0 } hint) { t.Name = Short(hint, MostName); return; }
        if (t.Kind != "text") (t.Name, t.IsInner) = (InnerNameOf(t.Element), true);
        // Many buttons with nothing but an icon do the same, each with another icon.
        if (isPressed && Below(t.Element).OfType<TextBlock>().Select(x => SignOf(x.Text)).FirstOrDefault(x => x.Length > 0) is { } icon) t.Notes.Add(icon);
    }

    /// <summary>Many fields say themselves what belongs there as long as they are empty. The words are there also when nobody sees them.</summary>
    private static string HintOf(DependencyObject field) => field is TextBox ? Below(field).OfType<TextBlock>().Select(t => Clean(t.Text)).FirstOrDefault(HasWords) ?? "" : "";
    private static bool HasWords(string text) => text.Any(char.IsLetterOrDigit);

    /// <summary>What is said within a list is not said of anything beside the list.</summary>
    private static bool IsInOtherList(PanelThing label, PanelThing t)
    {
        for (var d = label.Element; d != null; d = VisualTreeHelper.GetParent(d))
            if (d is ListBox or DataGrid or TreeView) return !((Visual)d).IsAncestorOf(AboveOf(t.Element) ?? t.Element);
        return false;
    }

    /// <summary>The text that says to a person what this is: right beside a box to tick, otherwise on its left or above it.</summary>
    private PanelThing? Beside(PanelThing t) => OnItsLine(t) ?? Over(t);

    /// <summary>The texts that name something on their own line.</summary>
    private readonly HashSet<PanelThing> _taken = [];
    private IEnumerable<PanelThing> Near(PanelThing t) => t.Place.IsEmpty || t.Kind is "picture" or "drawing" ? [] : _labels.Where(l => l.Row == t.Row && l != t && !l.Place.IsEmpty);

    private PanelThing? OnItsLine(PanelThing t)
    {
        if (t.Kind == "list") return null;
        var r = t.Place;
        static double Middle(Rect x) => x.Top + x.Height / 2;
        var near = Near(t).ToList();
        if (t.Kind is "check" or "radio" or "toggle" && near.Where(l => l.Place.Left >= r.Right - 6 && l.Place.Left - r.Right < 40 && Math.Abs(Middle(l.Place) - Middle(r)) < 12).MinBy(l => l.Place.Left) is { } right) return right;
        return near.Where(l => l.Place.Right <= r.Left + 6 && r.Left - l.Place.Right < 420 && Math.Abs(Middle(l.Place) - Middle(r)) < Math.Max(10, Math.Min(r.Height, 40) / 2) && !IsInOtherList(l, t)).MaxBy(l => l.Place.Right);
    }

    private PanelThing? Over(PanelThing t)
    {
        var r = t.Place;
        // In a terminal nothing is between a name and its thing, not even half a line.
        var most = Portable.Windows.Cells.On ? 8 : 26;
        // A whole sentence explains something, and is no name. Neither is what stands somewhere over a wide list, for example at the end of a row of buttons.
        bool IsOver(Rect l) => l.Bottom <= r.Top + 4 && r.Top - l.Bottom < most && l.Left < r.Right && l.Right > r.Left && (r.Width < 200 || l.Left - r.Left < 40 || Math.Abs(l.Left + l.Right - r.Left - r.Right) < 32);
        return Near(t).Where(l => !_taken.Contains(l) && l.Value!.Length <= 60 && !l.Value.EndsWith('.') && IsOver(l.Place) && !IsInOtherList(l, t)).MaxBy(l => l.Place.Bottom);
    }

    /// <summary>A password never goes to an agent, whatever sort of field it stands in.</summary>
    private void Protect(PanelThing t)
    {
        if (t.Kind == "password") { OnlyUser(t, "only the user fills it in"); return; }
        if (t.Kind is not ("field" or "choice" or "text")) return;
        var called = t.Name.Length > 0 ? t.Name : t.Row?.List?.Heads.ElementAtOrDefault(t.Column) ?? "";
        if (!Secret().IsMatch(called) && !(t.Kind == "text" && !Secret().IsMatch(t.Value ?? "") && t.Name.Length == 0 && Beside(t) is { Value: { } before } && Secret().IsMatch(before) && t.Value!.Length < 60 && !t.Value.Contains(' ', StringComparison.Ordinal))) return;
        if (t.Kind == "text") { t.Value = "(only the user sees it)"; return; }
        t.Notes.RemoveAll(n => n is not "disabled");
        t.Notes.Insert(0, t.Value is { Length: > 0 } ? "filled" : "empty");
        t.Value = null;
        OnlyUser(t, "only the user fills it in");
    }

    private static void OnlyUser(PanelThing t, string why)
    {
        t.IsForUser = true;
        t.Notes.Add(why);
    }

    // "Key" alone is not among them: a push button has keys as well.
    [GeneratedRegex(@"\b(PIN|PUK|FDSK)\b|(?i:pass(wor[dt]|phrase|code)|kennwort|mot de passe|contrase[ñn]a|wachtwoord|has[łl]o\b|парол|密码|密碼|パスワード|\bpin.?code|secret|geheim|(tool|backbone|group|encryption|access|api|device|security|licen[cs]e|product)[ -]?key\b|(netzwerk|geräte|gruppen|sicherheits|zugangs|lizenz)schlüssel|(access|door|entry|security|unlock|master)[ -]?code\b|zugangscode|\btoken\b|credential)")]
    private static partial Regex Secret();
    internal static bool IsSecret(string name) => Secret().IsMatch(name);
    [GeneratedRegex(@"licen[cs]e (agreement|terms)|end.?user licen|lizenz(bedingung|vertrag|vereinbarung)|\beula\b|terms (of use|of service|and conditions)|nutzungsbedingung|许可协议|用户协议|conditions d.utilisation|contrat de licence|condizioni d.uso|contratto di licenza", RegexOptions.IgnoreCase)]
    private static partial Regex Terms();
    [GeneratedRegex("accept|agree|akzept|zustimm|einverstanden|annehm|accett|acept|同意|接受", RegexOptions.IgnoreCase)]
    private static partial Regex Agree();

    // ------------------------------------------------------------ whether a person gets there

    /// <summary>
    /// Whether the mouse gets there: free, out of sight (it has to be scrolled to), covered by something else, or gone.
    /// Squeezed is what lies in a place without any height or width. Many pages hide a part of theirs so, and nobody sees it.
    /// </summary>
    internal static string Reach(UIElement e)
    {
        if (RootOf(e) is not { } root) return "gone";
        // Of a branch only its own line, and not those below it.
        var r = new Rect(e is TreeViewItem || IsOwnLine(e) ? new Size(e.RenderSize.Width, Math.Min(e.RenderSize.Height, 18)) : e.RenderSize);
        try
        {
            if (e != root) r = e.TransformToAncestor(root).TransformBounds(r);
            r.Intersect(RoomOf(e, root, out var least));
            if (least < 3) return "squeezed";
        }
        catch (InvalidOperationException) { return "gone"; }
        if (r.IsEmpty || r.Width < 2 || r.Height < 2) return "out of sight";
        var isFree = false;
        foreach (var (x, y) in Points)
        {
            if (HitAt(root, new(r.X + r.Width * x, r.Y + r.Height * y)) is not { } v) { isFree = true; continue; }
            if (v == e || e.IsAncestorOf(v)) return "free";
            // It does not take the mouse itself, as a text or something that is switched off, and nothing lies over it.
            // Or it lets the mouse through, and what is hit lies below it.
            if (v.IsAncestorOf(e) || !IsAbove(v, e)) isFree = true;
        }
        return isFree ? "free" : "covered";
    }

    /// <summary>The middle of a long line or a big box may be out of sight or have something else in it.</summary>
    internal static readonly (double X, double Y)[] Points = [(0.5, 0.5), (0.2, 0.5), (0.8, 0.5), (0.5, 0.2), (0.05, 0.5)];

    /// <summary>What the mouse hits there. For a piece of text it is what shows it.</summary>
    internal static Visual? HitAt(UIElement root, Point at)
    {
        var hit = root.InputHitTest(at) as DependencyObject;
        for (var i = 0; i < 40 && hit is not (null or Visual); i++) hit = AboveOf(hit);
        return hit as Visual;
    }
    private static UIElement? AboveOf(DependencyObject d)
    {
        while (d is not (null or UIElement)) d = (d is ContentElement c ? ContentOperations.GetParent(c) : null) ?? LogicalTreeHelper.GetParent(d)!;
        return d as UIElement;
    }

    /// <summary>The part of a window that is left for something by all that it lies in.</summary>
    /// <param name="least">The shortest side of all these places.</param>
    internal static Rect RoomOf(UIElement e, UIElement root, out double least)
    {
        var (room, shortest) = (new Rect(root.RenderSize), double.MaxValue);
        void Cut(UIElement p, Rect to)
        {
            shortest = Math.Min(shortest, Math.Min(to.Width, to.Height));
            room.Intersect(p.TransformToAncestor(root).TransformBounds(to));
        }
        for (var p = e; p != null && p != root; p = VisualTreeHelper.GetParent(p) as UIElement)
        {
            if (p != e && (p.ClipToBounds || p is ScrollContentPresenter)) Cut(p, new(p.RenderSize));
            if (VisualTreeHelper.GetClip(p) is { Bounds: { IsEmpty: false } clip }) Cut(p, clip);
        }
        least = shortest;
        return room;
    }

    /// <summary>Whether the eye gets there: nothing that is not clear lies over the middle of it.</summary>
    private static bool IsSeen(UIElement e)
    {
        if (RootOf(e) is not { } root) return false;
        var at = e.TransformToAncestor(root).Transform(new Point(e.RenderSize.Width / 2, e.RenderSize.Height / 2));
        bool? seen = null;
        VisualTreeHelper.HitTest(root, null, hit =>
        {
            var v = hit.VisualHit;
            if (v == e || v is Visual x && (e.IsAncestorOf(x) || x.IsAncestorOf(e) || !IsAbove(x, e))) { seen = true; return HitTestResultBehavior.Stop; }
            var brush = v switch { Border b => b.Background, Panel p => p.Background, Control c => c.Background, Shape s => s.Fill, _ => null };
            if (brush is null or SolidColorBrush { Color.A: < 100 } || brush.Opacity < 0.4) return HitTestResultBehavior.Continue;
            seen = false;
            return HitTestResultBehavior.Stop;
        }, new PointHitTestParameters(at));
        return seen ?? true;
    }

    /// <summary>Whether one is drawn after the other.</summary>
    private static bool IsAbove(Visual v, Visual e)
    {
        if (v.FindCommonVisualAncestor(e) is not { } both) return true;
        DependencyObject a = v, b = e;
        while (VisualTreeHelper.GetParent(a) is { } p && p != both) a = p;
        while (VisualTreeHelper.GetParent(b) is { } p && p != both) b = p;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(both); i++)
        {
            var c = VisualTreeHelper.GetChild(both, i);
            if (c == a) return false;
            if (c == b) return true;
        }
        return true;
    }

    // ------------------------------------------------------------ words

    private Rect Where(UIElement? e)
    {
        try { return e == null ? Rect.Empty : e == _root ? new(e.RenderSize) : e.TransformToAncestor(_root).TransformBounds(new Rect(e.RenderSize)); }
        catch (InvalidOperationException) { return Rect.Empty; }
    }

    /// <summary>The words of a text, each with one space before it. Letters of a font for icons are no words, and neither is what nobody sees.</summary>
    internal static string Clean(string? text) => string.Join(' ', string.Concat((text ?? "").Where(c => char.IsWhiteSpace(c) || !IsUnreadable(c))).Split([' ', '\r', '\n', '\t', '\u00a0'], StringSplitOptions.RemoveEmptyEntries));
    private static bool IsUnreadable(char c) => char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.PrivateUse or UnicodeCategory.Format;
    /// <summary>Tells a letter of a font for icons from another one, when there is nothing else. Empty for a text with words.</summary>
    private static string SignOf(string? text) => text?.FirstOrDefault(c => char.GetUnicodeCategory(c) == UnicodeCategory.PrivateUse) is > '\0' and var c && Clean(text).Length == 0 ? $"sign {(int)c:X4}" : "";
    internal static string WordsOrSign(string? text) => Clean(text) is { Length: > 0 } words ? words : SignOf(text);
    private static string Short(string text, int most) => text.Length > most ? text[..most] + "…" : text;
    private static string Number(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);
    private static string OnOff(bool? isOn) => isOn switch { true => "on", false => "off", _ => "partly on" };
    /// <summary>A line under a letter marks the key for it.</summary>
    private static string WithoutKeys(string text) => text.Replace("__", "\0", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace('\0', '_');

    /// <summary>In a terminal the signs of a control are letters as well: the box to tick, or the arrow of a choice.</summary>
    private static bool IsSign(DependencyObject d) => Portable.Windows.Cells.On && d is TextBlock { TemplatedParent: Control } t && Signs().IsMatch(t.Text);
    [GeneratedRegex(@"^\s*(\[.\]|\(.\)|[^\p{L}\p{N}]*)\s*$")]
    private static partial Regex Signs();

    /// <summary>All text in there that can be seen.</summary>
    /// <param name="isWithFields">Also what fields hold, and what stands on buttons.</param>
    internal static string TextOf(DependencyObject? d, bool isWithFields = true)
    {
        var all = new List<string>();
        void Look(DependencyObject x)
        {
            if (x is UIElement { IsVisible: false } || IsSign(x)) return;
            switch (x)
            {
                case TextBlock t: all.Add(Clean(t.Text)); return;
                case AccessText a: all.Add(Clean(WithoutKeys(a.Text))); return;
                case PasswordBox: return;
                case TextBoxBase or ComboBox or ButtonBase when !isWithFields: return;
                case TextBox b: all.Add(Clean(b.Text)); return;
                case ComboBox c: all.Add(Chosen(c)); return;
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(x); i++) Look(VisualTreeHelper.GetChild(x, i));
        }
        if (d is Visual) Look(d);
        return string.Join(' ', all.Where(t => t.Length > 0));
    }

    private static string Chosen(ComboBox c)
    {
        if (c.IsEditable) return Clean(c.Text);
        if (c.SelectedItem == null) return "";
        // What is shown of it, or else what it is.
        string? shown = null;
        void Look(DependencyObject x)
        {
            if (shown != null || IsSign(x)) return;
            if (x is TextBlock t && WordsOrSign(t.Text) is { Length: > 0 } text) { shown = text; return; }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(x); i++) Look(VisualTreeHelper.GetChild(x, i));
        }
        Look(c);
        return shown ?? WordsOrSign(Readable.WordsOf(c, c.SelectedItem));
    }

    /// <summary>A few choices are told with the box. Of many it is only told how many there are.</summary>
    private static string Choices(ComboBox c)
    {
        if (c.Items.Count is > 0 and <= MostChoices && SaysWhatIsSeen(c))
        {
            var all = c.Items.Cast<object>().Select(i => WordsOrSign(Readable.WordsOf(c, i))).ToList();
            if (all.All(w => w.Length > 0) && all.Sum(w => w.Length) <= 80) return string.Join(" | ", all);
        }
        return c.Items.Count == 1 ? "1 choice" : $"{c.Items.Count} choices";
    }

    /// <summary>
    /// Whether the items of a box say of themselves what people see of them. In some apps they are keys, and what is seen is their translation.
    /// The chosen one is always there to compare.
    /// </summary>
    internal static bool SaysWhatIsSeen(ComboBox c)
    {
        if (c.IsEditable || c.SelectedItem == null) return true;
        var (seen, said) = (Chosen(c).Split(' '), WordsOrSign(Readable.WordsOf(c, c.SelectedItem)).Split(' '));
        // One of them may say more than the other.
        return seen is [""] || !seen.Except(said, StringComparer.CurrentCultureIgnoreCase).Any() || !said.Except(seen, StringComparer.CurrentCultureIgnoreCase).Any();
    }

    private static string Tip(DependencyObject e) => (e as FrameworkElement)?.ToolTip switch
    {
        string s => Clean(s),
        ToolTip { Content: string s } => Clean(s),
        // One that was never open has nothing to be seen yet.
        TextBlock t => Clean(t.Text),
        ToolTip { Content: TextBlock t } => Clean(t.Text),
        DependencyObject d => TextOf(d),
        _ => "",
    };

    private static string FileOf(ImageSource from) => from.ToString() is { } s && s.LastIndexOfAny(['/', '\\']) is >= 0 and var at && s[(at + 1)..] is var name && name.Contains('.', StringComparison.Ordinal) ? Uri.UnescapeDataString(name) : "";

    /// <summary>The name that something has inside of the app. It is not made for people, but better than none.</summary>
    private static string InnerNameOf(DependencyObject d)
    {
        var e = d as FrameworkElement;
        if (e?.Name is { Length: > 0 } name) return name.StartsWith("PART_", StringComparison.Ordinal) ? name[5..] : name;
        if (WholeOf(d) is { Name: { Length: > 0 } outer }) return outer;
        string? PathOf(DependencyProperty p) => e?.GetBindingExpression(p)?.ParentBinding.Path?.Path is { Length: > 0 } path ? path : null;
        if (d switch
            {
                TextBox => PathOf(TextBox.TextProperty),
                MenuItem => PathOf(MenuItem.CommandProperty),
                ComboBox => PathOf(Selector.SelectedItemProperty) ?? PathOf(Selector.SelectedValueProperty) ?? PathOf(Selector.SelectedIndexProperty),
                ToggleButton => PathOf(ToggleButton.IsCheckedProperty) ?? PathOf(ButtonBase.CommandProperty),
                ButtonBase { Command: System.Windows.Input.RoutedCommand { Name: { Length: > 0 } command } } => command,
                ButtonBase => PathOf(ButtonBase.CommandProperty),
                RangeBase => PathOf(RangeBase.ValueProperty),
                ItemsControl => PathOf(ItemsControl.ItemsSourceProperty),
                _ => null,
            } is { } inner) return inner;
        if (e == null) return "";
        if (Below(e).OfType<Image>().Take(3).Select(i => i.Source is { } s ? FileOf(s) : "").FirstOrDefault(f => f.Length > 0) is { } file) return file;
        return e is Image { Source: { } own } ? FileOf(own) : IsOfWpf(e) ? "" : e.GetType().Name;
    }

    /// <summary>The control of another maker that something is the main part of, such as an editor around the place where its text is written. That one has the name.</summary>
    private static FrameworkElement? WholeOf(DependencyObject d)
    {
        if (d is not Control part || IsOfWpf(part)) return null;
        FrameworkElement? whole = null;
        for (var up = VisualTreeHelper.GetParent(part); up is not (null or UserControl or Window); up = VisualTreeHelper.GetParent(up))
            if (up is Control c && c.GetType().Assembly == part.GetType().Assembly && c.RenderSize.Width * c.RenderSize.Height < 2 * part.RenderSize.Width * part.RenderSize.Height) whole = c;
        return whole;
    }

    // ------------------------------------------------------------ elements

    internal static IEnumerable<DependencyObject> Below(DependencyObject d)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Below(c)) yield return x;
        }
    }

    /// <summary>Whether it is of WPF itself, or of the controls of this program.</summary>
    private static bool IsOfWpf(DependencyObject d) => d.GetType().Assembly.GetName().Name is { } a && (a.StartsWith("Presentation", StringComparison.Ordinal) || a.StartsWith("WorkBench", StringComparison.Ordinal) || a is "System.Windows.Controls.Ribbon" or "WindowsFormsIntegration" or "System.Windows.Forms");
    private static bool IsWeb(DependencyObject d) => d is WebBrowser || d.GetType().Name is { } n && (n.Contains("WebView", StringComparison.Ordinal) || n.Contains("WebBrowser", StringComparison.Ordinal) || n.Contains("Chromium", StringComparison.Ordinal));

    /// <summary>The line of a tree that an app has made itself, and not from the one of WPF.</summary>
    internal static bool IsOwnLine(DependencyObject d) => d is HeaderedItemsControl and not (MenuItem or TreeViewItem or ToolBar) && ItemsControl.ItemsControlFromItemContainer(d) is not null;
    internal static bool Flag(DependencyObject d, string name) => d.GetType().GetProperty(name)?.GetValue(d) is true;

    /// <summary>What stands in the line of a branch itself, and not in those below it.</summary>
    internal static IReadOnlyList<DependencyObject> OwnParts(DependencyObject branch)
    {
        var own = new List<DependencyObject>();
        void Take(DependencyObject x)
        {
            for (var n = 0; n < VisualTreeHelper.GetChildrenCount(x); n++)
                if (VisualTreeHelper.GetChild(x, n) is var c && c is not ItemsPresenter) { if (c is TextBlock or Image || c is Control && !HoldsLines(c)) own.Add(c); else Take(c); }
        }
        // Some apps draw a frame around a line and all that is below it.
        bool HoldsLines(DependencyObject c) => Below(c).Any(p => p is ItemsPresenter { TemplatedParent: { } its } && its == branch);
        Take(branch);
        return own;
    }

    private static IEnumerable<Hyperlink> Links(DependencyObject text) => LogicalTreeHelper.GetChildren(text).OfType<Inline>().SelectMany(i => i is Hyperlink h ? [h] : i is Span ? Links(i) : []);

    private static bool IsOneThing(FrameworkElement e)
    {
        var texts = 0;
        foreach (var x in Below(e))
        {
            if (x is TextBoxBase or PasswordBox or ButtonBase or ItemsControl or RangeBase) return false;
            if (x is TextBlock { IsVisible: true } && ++texts > 4) return false;
        }
        return true;
    }
}
