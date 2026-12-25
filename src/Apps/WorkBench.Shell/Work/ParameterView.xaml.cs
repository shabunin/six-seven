using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;
using Knx.Ets.Sdk.Project;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A page in the list of pages.</summary>
public sealed class PageNode(string id) : Observable
{
    private string _title = "";
    private bool _isSelected, _isExpanded = true, _isChannel;

    public string Id { get; } = id;
    public string Title { get => _title; set => Set(ref _title, value); }
    public bool IsChannel { get => _isChannel; set { if (Set(ref _isChannel, value)) Raise(nameof(Weight)); } }
    public FontWeight Weight => IsChannel ? FontWeights.SemiBold : FontWeights.Normal;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    public ObservableCollection<PageNode> Children { get; } = [];
    internal ParameterPage Page { get; private set; } = null!;
    internal IEnumerable<PageNode> All => Children.SelectMany(c => c.All).Prepend(this);

    internal static void Fit(ObservableCollection<PageNode> have, IReadOnlyList<ParameterPage> wanted)
    {
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = i;
            while (at < have.Count && have[at].Id != wanted[i].Id) at++;
            if (at == have.Count) have.Insert(i, new PageNode(wanted[i].Id)); else while (at-- > i) have.RemoveAt(i);
            (have[i].Title, have[i].IsChannel, have[i].Page) = (wanted[i].Title, wanted[i].IsChannel, wanted[i]);
            Fit(have[i].Children, wanted[i].Pages);
        }
        while (have.Count > wanted.Count) have.RemoveAt(have.Count - 1);
    }
}

/// <summary>The parameters of a device: the pages of its program, and what is on the chosen one.</summary>
public sealed partial class ParameterView : UserControl
{
    private readonly ObservableCollection<PageNode> _pages = [];
    private readonly ObservableCollection<FormLine> _lines = [];
    // The page that was looked at last, for each program: the next device with it begins there.
    private readonly Dictionary<string, string> _last = [];
    private readonly Dictionary<string, BitmapImage?> _pictures = [];
    private DeviceConfiguration? _device;
    private KnxProject? _file;
    private ParameterHelp? _help;
    private GridLength _helpHeight = new(96);
    private string _program = "";
    private bool _highlightChanges;
    private bool _helpVisible = true;

    public ParameterView()
    {
        InitializeComponent();
        PageTree.ItemsSource = _pages;
        Lines.ItemsSource = _lines;
        Lines.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => Explain(e.NewFocus)));
        Lines.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) => Explain(e.OriginalSource)), true);
    }

    internal Device? Device { get; private set; }

    /// <summary>Shows the parameters of a device as they are now.</summary>
    internal void Show(Device? device)
    {
        if (device != Device) _pages.Clear();
        var file = device?.Workspace().File;
        if (file != _file) _pictures.Clear();
        Device = device;
        (_file, _program) = (file, device?.Hardware2Program?.ApplicationProgram?.Id ?? "");
        _device = device == null ? null : _file!.Configuration(device.Element());
        _help = device?.Hardware2Program?.ApplicationProgram is { } program && _file!.Program(program.Id) is { } part ? _file.HelpFor(part) : null;
        UpdateHelpVisibility();
        UpdateToolbar(null);
        var isElsewhere = _device != null && _file!.ProgramOf(device!.Element())?.HasOwnWindow == true;
        OwnWindowNote.Visibility = isElsewhere ? Visibility.Visible : Visibility.Collapsed;
        if (_device == null)
        {
            _pages.Clear();
            FormLine.Fit(_lines, device == null ? [] : [new NoteLine("none") { Label = "The program of this device is not in the project, so its parameters are not known." }]);
            return;
        }
        PageNode.Fit(_pages, _device.Pages());
        var all = _pages.SelectMany(p => p.All).ToList();
        if (all.Count == 0) { FormLine.Fit(_lines, isElsewhere ? [] : [new NoteLine("none") { Label = "This device has no parameters." }]); return; }
        if (all.Find(p => p.IsSelected) is { } chosen) Fill(chosen);
        else (all.Find(p => p.Id == _last.GetValueOrDefault(_program) && p.Page.Items.Count > 0) ?? all.Find(p => p.Page.Items.Count > 0) ?? all[0]).IsSelected = true;
    }

    private void PageChosen(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (PageTree.SelectedItem is not PageNode p) return;
        _lines.Clear();
        _last[_program] = p.Id;
        Scroller.ScrollToTop();
        Fill(p);
        Explain(p.Title, p.Page.Help);
    }

    // ------------------------------------------------------------ what the manufacturer says

    private void Explain(object? what) { if ((what as FrameworkElement)?.DataContext is FormLine line and not TableLine) Explain(line.Label, line.Help); }

    private void Explain(string title, string? name)
    {
        if (_help == null) return;
        HelpText.Inlines.Clear();
        var text = _help.Find(name);
        // Some texts have a headline of their own.
        if (text?.StartsWith('#') != true) HelpText.Inlines.Add(new Bold(new Run(title)));
        if (text != null)
        {
            if (HelpText.Inlines.Count > 0) HelpText.Inlines.Add(new LineBreak());
            foreach (var i in text.Split('\n').SelectMany((line, at) => at == 0 ? Formatted(line.TrimEnd()) : Formatted(line.TrimEnd()).Prepend(new LineBreak()))) HelpText.Inlines.Add(i);
        }
        HelpPane.ScrollToTop();
    }

    /// <summary>The texts know a few signs: # before a headline, * before a point of a list, and *so* is something special, **so** even more.</summary>
    private static IEnumerable<Inline> Formatted(string text) => text.StartsWith('#') ? [new Bold(new Run(text.TrimStart('#', ' ')))] : text.StartsWith("* ", StringComparison.Ordinal) ? Formatted(text[2..]).Prepend(new Run("\u2022 ")) : Marks().Split(text).Where(p => p.Length > 0).Select(p =>
        Marks().IsMatch(p) && p.Trim('*') is var inside ? p.StartsWith("**", StringComparison.Ordinal) ? (Inline)new Bold(new Run(inside)) : new Italic(new Run(inside)) : new Run(p));

    [GeneratedRegex(@"(\*\*[^*\r\n]+\*\*|\*[^*\s][^*\r\n]*\*)")] private static partial Regex Marks();

    /// <summary>Goes to the page with a parameter.</summary>
    /// <param name="withKeyboard">Its field gets the keyboard, so one can write the value at once.</param>
    internal bool GoTo(string reference, bool withKeyboard = false)
    {
        bool Has(PageItem i) => i is ParameterItem p && p.Reference == reference || i is TableItem t && t.Items.Any(Has);
        if (_pages.SelectMany(p => p.All).FirstOrDefault(p => p.Page.Items.Any(Has)) is not { } page) return false;
        page.IsSelected = true;
        if (withKeyboard) Lines.FocusLine(reference);
        return true;
    }

    private void Fill(PageNode node)
    {
        FormLine.Fit(_lines, [.. node.Page.Items.Select((item, i) => Of(item, i, false)).OfType<FormLine>()]);
        ApplyHighlight();
        UpdateToolbar(node);
    }

    private void ToggleHighlight(object sender, RoutedEventArgs e)
    {
        _highlightChanges = !_highlightChanges;
        HighlightToggle.IsOn = _highlightChanges;
        ApplyHighlight();
    }

    private void ToggleHelp(object sender, RoutedEventArgs e)
    {
        _helpVisible = !_helpVisible;
        UpdateHelpVisibility();
    }

    private void UpdateHelpVisibility()
    {
        bool show = _help != null && _helpVisible;
        HelpToggle.IsEnabled = _help != null;
        HelpToggle.IsOn = show;
        HelpPane.Visibility = HelpSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) { if (HelpRow.Height.Value > 0) (_helpHeight, HelpRow.Height) = (HelpRow.Height, new GridLength(0)); }
        else if (HelpRow.Height.Value == 0) HelpRow.Height = _helpHeight;
    }

    private void ApplyHighlight()
    {
        int changed = 0;
        void Walk(IEnumerable<FormLine> items)
        {
            foreach (var item in items)
            {
                if (item is ValueLine v)
                {
                    v.Highlight = _highlightChanges;
                    if (v.IsSpecial) changed++;
                }
                else if (item is TableLine t) Walk(t.Cells);
            }
        }
        Walk(_lines);
        ModifiedCount.Text = changed == 0 ? "" : $"{changed} modified";
    }

    private void UpdateToolbar(PageNode? node)
    {
        var prefix = Device == null ? "" : $"{Device.IndividualAddressString} {ProjectTree.NameOf(Device)}";
        PagePath.Text = node == null ? prefix : string.IsNullOrEmpty(prefix) ? node.Title : $"{prefix}  ›  {node.Title}";
    }

    private FormLine? Of(PageItem item, int number, bool isBare)
    {
        var line = Make(item, number, isBare);
        if (line != null) line.Help = item.Help;
        return line;
    }

    private FormLine? Make(PageItem item, int number, bool isBare)
    {
        switch (item)
        {
            case ParameterItem p:
                ValueLine line = p.Format.Kind == ValueKind.Choice ? new ChoiceLine(p.Reference) { Choices = p.Format.Choices, IsBare = isBare, Row = p.Row, Column = p.Column }
                    : p.Format.IsCheckBox ? new CheckLine(p.Reference) { On = "1", Off = "0", IsBare = isBare, Row = p.Row, Column = p.Column }
                    : new TextLine(p.Reference) { Format = p.Format, IsBare = isBare, Row = p.Row, Column = p.Column };
                (line.Label, line.Unit, line.Value, line.IsReadOnly, line.IsSpecial, line.Indent) = (p.Label, p.Unit, p.Value, p.IsReadOnly || _file?.Forbidden != null, !p.IsDefault, p.Indent);
                if (p.Format.Minimum is { } least && p.Format.Maximum is { } most) line.Hint = $"{least} … {most}";
                var config = _device!;
                (line.Changed, line.Of) = (v => config.Set([new(p.Reference, v)]), Device);
                return line;
            case TextItem { Kind: TextKind.Ruler }: return new RulerLine($"ruler {number}") { Row = item.Row, Column = item.Column };
            case TextItem t: return new NoteLine($"text {number}") { Label = t.Text, Kind = t.Kind, Indent = t.Indent, Row = t.Row, Column = t.Column };
            case ButtonItem b:
                var device = _device!;
                return new ButtonLine($"button {b.Node.Id}") { Label = b.Text, Indent = b.Indent, Row = b.Row, Column = b.Column, Pressed = () => Press(device, b), CanPress = _file?.Forbidden == null };
            case PictureItem f: return Picture(f.File) is { } picture ? new PictureLine($"picture {f.File} {number}") { Picture = picture, Indent = f.Indent, Row = f.Row, Column = f.Column } : null;
            case TableItem t: return new TableLine($"table {number}") { Columns = t.Columns, Rows = t.Rows, Widths = t.Widths, Indent = t.Indent, Row = t.Row, Column = t.Column, Cells = [.. t.Items.Select((c, i) => Of(c, i, true)).OfType<FormLine>()] };
            default: return null;
        }
    }

    private void Press(DeviceConfiguration device, ButtonItem b)
    {
        try { device.Press(b.Node); }
        catch (Exception e) when (ValueLine.IsRefusal(e)) { MessageBox.Show(Window.GetWindow(this)!, e.Message, b.Text, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private BitmapImage? Picture(string file)
    {
        if (_pictures.TryGetValue(file, out var known)) return known;
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.StreamSource = new MemoryStream(_file!.Archive.Read(file)!);
            picture.EndInit();
            return _pictures[file] = picture;
        }
        // Some are in forms that nobody reads any more.
        catch (Exception e) when (e is NotSupportedException or IOException or ArgumentException or InvalidOperationException) { return _pictures[file] = null; }
    }
}
