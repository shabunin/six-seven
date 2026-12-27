using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SixSeven.Bus;

namespace SixSeven.Host;

/// <summary>A field of a frame as a row of the tree.</summary>
internal sealed class FrameNode : Observable
{
    private bool _isOpen, _isSelected;
    private readonly FrameNode? _in;

    public FrameNode(FrameField field, byte[] frame, FrameNode? parent = null)
    {
        (Field, _in, Bits) = (field, parent, field.BitsIn(frame));
        Items = [.. field.Parts.Select(p => new FrameNode(p, frame, this))];
    }

    public FrameField Field { get; }
    /// <summary>The bits that it has, when it does not have the whole bytes.</summary>
    public string Bits { get; }
    public string Title => $"{Field.Name}: {Field.Value}";
    public IReadOnlyList<FrameNode> Items { get; }
    public bool IsOpen { get => _isOpen; set => Set(ref _isOpen, value); }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>Where it stands, by names. The same field of another telegram has the same.</summary>
    internal string Path => _in == null ? Field.Name : $"{_in.Path}/{Field.Name}";
    /// <summary>This one and all that are in it.</summary>
    internal IEnumerable<FrameNode> All => Items.SelectMany(i => i.All).Prepend(this);

    /// <summary>Chooses it, and opens what it is in.</summary>
    internal void Choose()
    {
        for (var up = _in; up != null; up = up._in) up.IsOpen = true;
        IsSelected = true;
    }

    internal void Write(StringBuilder to, int depth = 0)
    {
        to.Append(' ', 2 * depth).Append(Bits).Append(Bits.Length > 0 ? " " : "").AppendLine(Title);
        foreach (var i in Items) i.Write(to, depth + 1);
    }
}

/// <summary>What each byte of a telegram means: its fields as a tree, and its bytes beside them. What is chosen on one side is marked on the other.</summary>
internal sealed partial class FrameView : UserControl
{
    // What is open and what is chosen is the same in the next telegram.
    private readonly HashSet<string> _open = ["Application layer", "Data Secure"];
    private string _chosen = "";
    private BusLine? _line;

    public FrameView()
    {
        InitializeComponent();
        Bytes.Chosen = n => { if (Dissector.At([.. Layers.Select(l => l.Field)], n) is { } f) All.First(a => a.Field == f).Choose(); };
        var menu = new ContextMenu();
        foreach (var (header, deed) in new (string, Action)[] { ("_Copy", CopyField), ("Copy _bytes", () => Clipboard.SetText(BusLine.HexOf(_line!.Heard))), ("Copy _all", () => Clipboard.SetText(AsText)) })
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => deed();
            menu.Items.Add(item);
        }
        Parts.ContextMenu = menu;
    }

    /// <summary>The layers of the telegram that is shown, empty when there is none.</summary>
    internal IReadOnlyList<FrameNode> Layers { get; private set; } = [];
    /// <summary>The layers with all that is in them.</summary>
    internal IEnumerable<FrameNode> All => Layers.SelectMany(l => l.All);
    internal FrameNode? Chosen => Fields.SelectedItem as FrameNode;

    /// <param name="line">Null when there is none, or more than one.</param>
    internal void Show(BusLine? line, BusNames names)
    {
        foreach (var n in All) if (n.Items.Count == 0) continue; else if (n.IsOpen) _open.Add(n.Path); else _open.Remove(n.Path);
        _line = line is { Cut: null } ? line : null;
        (Hint.Visibility, Parts.Visibility) = _line == null ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        var chosen = _chosen;
        if (_line == null) Layers = [];
        else
        {
            var h = _line.Heard;
            List<FrameField> fields = [.. Dissector.Of(h, names)];
            if (_line.Ack is { Length: > 0 } answer) fields.Add(new("Acknowledgement", answer));
            Layers = [.. fields.Select(f => new FrameNode(f, h.Frame))];
            foreach (var n in All) n.IsOpen = _open.Contains(n.Path);
            Bytes.Show(h.Frame, Dissector.SecretsOf(h));
        }
        Fields.ItemsSource = Layers;
        // The old ones have gone, and what was chosen with them.
        if (All.FirstOrDefault(n => n.Path == chosen) is { } same) same.IsSelected = true;
        _chosen = chosen;
    }

    private void FieldChosen(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not FrameNode n) { Bytes.Mark(0, 0); return; }
        _chosen = n.Path;
        Bytes.Mark(n.Field.Start, n.Field.Length);
    }

    // What is clicked is in sight already. The tree would go to the field that was chosen before, and away from what was opened.
    private void StayInPlace(object sender, RequestBringIntoViewEventArgs e) => e.Handled |= Mouse.LeftButton == MouseButtonState.Pressed;

    // Only its own row, and not what is below it.
    private void ShowField(object sender, RoutedEventArgs e) => (e.OriginalSource as TreeViewItem)?.BringIntoView(new(0, 0, 1, Looks.Grow(20)));

    private void ChooseField(object sender, MouseButtonEventArgs e) => TableGrid.Around<TreeViewItem>(e.OriginalSource)?.Focus();

    // ------------------------------------------------------------ to take with one

    /// <summary>All fields of the telegram, and its bytes.</summary>
    internal string AsText
    {
        get
        {
            if (_line == null) return "";
            var all = new StringBuilder($"Telegram {_line.Number}, {_line.Heard.Time:yyyy-MM-dd HH:mm:ss.fff}").AppendLine();
            foreach (var l in Layers) l.Write(all);
            return all.AppendLine().Append(Bytes.Text).ToString();
        }
    }

    private void Copy(object sender, ExecutedRoutedEventArgs e)
    {
        if (!Bytes.IsKeyboardFocused || _line == null) { CopyField(); return; }
        var (start, length) = Bytes.Marked.Length > 0 ? Bytes.Marked : (0, _line.Heard.Frame.Length);
        Clipboard.SetText(BusLine.HexOf(_line.Heard).Substring(2 * start, 2 * length));
    }

    private void CopyField() { if (Chosen is { } n) Clipboard.SetText(n.Title); }
}
