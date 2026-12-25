using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Native = Portable.Windows.Window;

namespace SixSeven.TryApps;

/// <summary>
/// Goes through all that a user could press: each button, tab, entry of a menu, the first lines of lists, and the same
/// in the windows that come up. The mouse does it where it can get there, so that covered and dead places are noticed, too.
/// </summary>
internal sealed class Tour(Func<UIElement?> page, Action<string, Window?> picture, Action<string> say)
{
    private readonly HashSet<Window> _shown = [];
    private const int MostOfAList = 2;
    private readonly Dictionary<string, int> _done = [];
    private readonly HashSet<Window> _left = [];
    private int _seen;

    /// <summary>How many things were pressed.</summary>
    public int Acts { get; private set; }
    /// <summary>Those that the mouse could not get at.</summary>
    public List<string> Hidden { get; } = [];

    private sealed record Place(UIElement Element, string Key, string Label, int Times, bool IsLast);

    /// <summary>The window on top, if the app has opened one.</summary>
    public Window? Top => Application.Current.Windows.Cast<Window>().LastOrDefault(w => w.IsVisible && w != Application.Current.MainWindow && !_left.Contains(w));

    /// <summary>What to do next, and how it is called. Null when all is done.</summary>
    public (string Label, Action Act)? Next()
    {
        var top = Top;
        UIElement? root = top ?? page();
        if (root == null) return null;
        var start = top == null ? "" : $"[{top.Title}]";
        // What has come up last is nearer to the user.
        var popups = Popups().ToList();
        foreach (var p in popups)
            if (Choose(Places(p, start + "^")) is { } inside) return Of(inside);
        if (popups.Count > 0 && _done.TryAdd("escape " + Acts, 1)) return ("Escape", () => { Native.Key(27, true); Native.Key(27, false); });
        if (Choose(Places(root, start)) is { } next) return Of(next);
        if (top == null) return null;
        return ($"close the window \"{top.Title}\"", () => { if (_done.TryGetValue("close " + top.GetHashCode(), out var n) && n > 1) _left.Add(top); _done["close " + top.GetHashCode()] = n + 1; top.Close(); });
    }

    private Place? Choose(IEnumerable<Place> all) => all.Where(p => _done.GetValueOrDefault(p.Key) < p.Times).OrderBy(p => p.IsLast).FirstOrDefault();

    private (string, Action) Of(Place p) => (p.Label, () =>
    {
        _done[p.Key] = _done.GetValueOrDefault(p.Key) + 1;
        Acts++;
        Do(p);
    });

    /// <summary>A picture, if there is much that was not there before.</summary>
    public void Look(string label)
    {
        var root = Top ?? page();
        if (root == null) return;
        if (Top is { } shown && _shown.Add(shown)) say($"{shown.Title}: {string.Join(" | ", Texts(shown).Take(12))}");
        var text = new HashSet<string>(Texts(root).Concat(Popups().SelectMany(Texts)));
        var hash = text.Aggregate(0, (h, t) => h ^ t.GetHashCode(StringComparison.Ordinal));
        if (hash == _seen) return;
        _seen = hash;
        picture($" {Acts:000} {(label.Length > 40 ? label[..40] : label)}", Top);
    }

    // ------------------------------------------------------------ what there is

    private static IEnumerable<UIElement> Popups() => PresentationSource.CurrentSources.OfType<HwndSource>()
        .Where(s => !s.IsDisposed && s.RootVisual is UIElement { IsVisible: true } r && r.GetType().Name == "PopupRoot").Select(s => (UIElement)s.RootVisual).Reverse();

    private static IEnumerable<Place> Places(UIElement root, string key) => Below(root, key, []);

    private static IEnumerable<Place> Below(UIElement e, string key, Dictionary<string, int> names)
    {
        if (!e.IsVisible) yield break;
        var f = e as FrameworkElement;
        // What has a name or can be pressed makes the path; the rest would only make it long.
        if (f is { Name.Length: > 0 } || e is Control)
        {
            var own = f is { Name.Length: > 0 } ? f.Name : e.GetType().Name;
            if (e is ContentControl or HeaderedItemsControl && Caption(e) is { Length: > 0 } c) own += ":" + c;
            var n = names.GetValueOrDefault(own);
            names[own] = n + 1;
            key += "/" + own + (n > 0 ? $"#{n}" : "");
            names = [];
            if (Of(e, key, n) is { } place) yield return place;
        }
        if (f?.ContextMenu is { Items.Count: > 0 } menu && e.IsEnabled) yield return new(e, key + " menu", $"the context menu of {Describe(e)}", Math.Min(menu.Items.Count, 12), false);
        if (e is TextBlock t)
            foreach (var link in Links(t.Inlines)) yield return new(e, key + " link " + new TextRange(link.ContentStart, link.ContentEnd).Text, $"the link \"{new TextRange(link.ContentStart, link.ContentEnd).Text}\"", 1, false);
        if (e is ScrollBar or ComboBox or Slider) yield break;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(e); i++)
            if (VisualTreeHelper.GetChild(e, i) is UIElement child)
                foreach (var p in Below(child, key, names)) yield return p;
    }

    private static IEnumerable<Hyperlink> Links(InlineCollection all) => all.SelectMany(i => i is Hyperlink h ? [h] : i is Span s ? Links(s.Inlines) : []);

    private static Place? Of(UIElement e, string key, int number)
    {
        if (!e.IsEnabled || e.RenderSize is { Width: < 1 } or { Height: < 1 }) return null;
        var label = Describe(e);
        return e switch
        {
            TabItem t => t.IsSelected ? null : new(e, key, label, 1, false),
            MenuItem m => new(e, key, label, m.HasItems ? Math.Min(m.Items.Count, 12) : 1, false),
            // The part of a tree that opens a branch; the line itself is pressed as well.
            ToggleButton { TemplatedParent: TreeViewItem } => null,
            Button b => new(e, key, label, 1, b.IsCancel || b.IsDefault || IsEnd(label)),
            ButtonBase => new(e, key, label, 1, false),
            ComboBox { Items.Count: > 0 } => new(e, key, label, 2, false),
            TreeViewItem or ListBoxItem or DataGridRow when number < MostOfAList => new(e, key, label, 2, false),
            TextBox { IsReadOnly: false } or Slider or DatePicker => new(e, key, label, 1, false),
            _ => null,
        };
    }

    private static bool IsEnd(string label) => new[] { "close", "cancel", "ok\"", "exit", "quit", "abbrechen", "schlie", "beenden", "\"x\"" }.Any(w => label.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static string Caption(UIElement e) => (e switch { HeaderedItemsControl h => h.Header, HeaderedContentControl h => h.Header, ContentControl c => c.Content, _ => null }) is string s ? s.Trim() : "";

    private static string Describe(UIElement e)
    {
        var text = Caption(e);
        if (text.Length == 0 && e is ButtonBase or ListBoxItem or TreeViewItem or DataGridRow or MenuItem or TabItem) text = string.Join(' ', Texts(e).Take(3));
        if (text.Length == 0 && e is FrameworkElement { ToolTip: { } tip }) text = tip as string ?? (tip as ContentControl)?.Content as string ?? "";
        if (text.Length == 0 && e is FrameworkElement { Name: { Length: > 0 } name }) text = name;
        return $"{e.GetType().Name} \"{(text.Length > 60 ? text[..60] + "â€¦" : text).ReplaceLineEndings(" ")}\"";
    }

    public static IEnumerable<string> Texts(UIElement e)
    {
        if (!e.IsVisible) yield break;
        var own = e switch { TextBlock t => new TextRange(t.ContentStart, t.ContentEnd).Text, TextBox b => b.Text, _ => "" };
        if (!string.IsNullOrWhiteSpace(own)) yield return own.Trim();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(e); i++)
            if (VisualTreeHelper.GetChild(e, i) is UIElement c)
                foreach (var t in Texts(c)) yield return t;
    }

    // ------------------------------------------------------------ what is done

    private void Do(Place p)
    {
        var (e, turn) = (p.Element, _done[p.Key]);
        if (p.Key.Contains(" link ", StringComparison.Ordinal) && e is TextBlock t)
        {
            Links(t.Inlines).FirstOrDefault(l => p.Key.EndsWith(" link " + new TextRange(l.ContentStart, l.ContentEnd).Text, StringComparison.Ordinal))?.DoClick();
            return;
        }
        (e as FrameworkElement)?.BringIntoView();
        e.UpdateLayout();
        switch (e)
        {
            case ComboBox c when turn == 1: c.IsDropDownOpen = true; return;
            case ComboBox c: c.SelectedIndex = (c.SelectedIndex + 1) % c.Items.Count; c.IsDropDownOpen = false; return;
        }
        if (Reach(e) is not { } at)
        {
            Hidden.Add(p.Label);
            // The user would not get there either, but what is behind it is of interest.
            if (e is ButtonBase b) typeof(ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(b, null);
            return;
        }
        Click(at, p.Key.EndsWith(" menu", StringComparison.Ordinal) ? 1 : 0, turn == 2 && e is not MenuItem ? 2 : 1);
        if (e is TreeViewItem i && turn == 1) i.IsExpanded = true;
        if (e is TextBox)
        {
            // As it was before, but written.
            Native.Key('7', true);
            Native.Type("7");
            Native.Key('7', false);
            Native.Key(8, true);
            Native.Key(8, false);
        }
    }

    /// <summary>A point on the screen where the element can be pressed.</summary>
    internal static Point? Reach(UIElement e)
    {
        if (PresentationSource.FromVisual(e) is not HwndSource { RootVisual: UIElement root } source) return null;
        // The middle of a long line or a big box may be out of sight or have something else in it.
        var size = e.RenderSize;
        var part = e is TreeViewItem && VisualTreeHelper.GetChildrenCount(e) > 0 ? Math.Min(size.Height, 18) : size.Height;
        foreach (var (x, y) in new[] { (0.5, 0.5), (0.2, 0.5), (0.8, 0.5), (0.5, 0.2), (0.05, 0.5) })
        {
            var at = e.PointToScreen(new Point(size.Width * x, part * y));
            if (Native.At((int)at.X, (int)at.Y)?.Root?.Handle != source.Handle) continue;
            if (root.InputHitTest(root.PointFromScreen(at)) is not DependencyObject hit) continue;
            if (hit is ContentElement c && ContentOperations.GetParent(c) is { } text) hit = text;
            if (hit == e || hit is Visual v && e.IsAncestorOf(v)) return at;
        }
        return null;
    }

    internal static void Click(Point at, int button, int times)
    {
        if (Native.At((int)at.X, (int)at.Y)?.Root is not { } w) return;
        Portable.Windows.Mouse.Move(w, (int)at.X, (int)at.Y);
        for (var i = 0; i < times * 2; i++) Portable.Windows.Mouse.Press(w, button, i % 2 == 0, (int)at.X, (int)at.Y);
    }
}
