using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Knx.Ets.Common.Types.Enumerations;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>
/// Asks how an extended copy is to be made: a page for each level of what is copied. The preview shows all that
/// will come out before anything is done.
/// </summary>
internal sealed class ExtendedCopyWindow : DialogWindow
{
    private static readonly (CopyAddress How, string Text)[] Addresses = [(CopyAddress.FillUp, "Fill Up (use first free)"), (CopyAddress.Append, "Append"), (CopyAddress.StartWith, "Start With"), (CopyAddress.Fixed, "Fixed"), (CopyAddress.Offset, "Offset")];
    private static readonly (CopyRenaming How, string Text)[] Renamings = [(CopyRenaming.None, "None"), (CopyRenaming.ReplaceText, "Replace Text"), (CopyRenaming.RegularExpression, "Regular Expression")];
    private static readonly (CopySeries How, string Text)[] Series = [(CopySeries.Letters, "A, B, C, …"), (CopySeries.Numbers, "1, 2, 3, …"), (CopySeries.NumbersWithPoint, "1., 2., 3., …")];
    private const string NumberOfCopy = "{n} stands for the number of the copy. {n+10} and {n:00} are made from it.";

    private readonly TextBlock _error = new() { Ink = Palette.Error, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) };
    private readonly ContentControl _page = new() { Focusable = false };
    private readonly List<CopyLevel> _shown = [];
    private bool _isFilling;

    /// <param name="near">Where the copies are wanted, when that is known: the place itself or something in it.</param>
    public ExtendedCopyWindow(Window? owner, IReadOnlyList<DomObject> sources, object? near = null)
    {
        Copy = new(sources);
        Resources.MergedDictionaries.Add(ListLooks.Lists);
        Levels.ItemContainerStyle = (Style)FindResource("PageName");
        (Title, Owner, Width, Height, MinWidth, MinHeight, WindowStartupLocation, ShowInTaskbar) = ("Extended Copy", owner, Looks.Grow(720), Looks.Grow(640), Looks.Grow(600), Looks.Grow(480), WindowStartupLocation.CenterOwner, false);

        var names = string.Join(", ", Copy.Sources.Take(8).Select(NameOf)) + (Copy.Sources.Count > 8 ? $" and {Copy.Sources.Count - 8} more" : "");
        var top = new StackPanel { Margin = new(16, 12, 16, 10) };
        top.Children.Add(new TextBlock { Text = $"Source: {names}", Ink = Palette.Dim, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = names, Margin = new(0, 0, 0, 10) });
        var line = new DockPanel();
        void Left(UIElement e) { DockPanel.SetDock(e, Dock.Left); line.Children.Add(e); }
        Left(new Label { Content = "_Number of copies", Target = Number.Box, Padding = new(0), Margin = new(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        Left(Number);
        Left(new Label { Content = "_Into", Target = Places, Padding = new(0), Margin = new(24, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(Places);
        top.Children.Add(line);
        Number.Changed += n => Copy.Count = n;
        var places = PlacesFor(Copy.Sources);
        Places.ItemsSource = places;
        Places.DisplayMemberPath = nameof(CopyPlace.Text);
        Places.SelectionChanged += (_, _) => { Copy.Target = (Places.SelectedItem as CopyPlace)?.Target; ShowPages(); };

        var bottom = new DockPanel { Margin = new(16, 10, 16, 12) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Button Add(string text, Action? work)
        {
            var b = new PushButton { Content = text, MinWidth = 90, Margin = new(8, 0, 0, 0), IsCancel = work == null };
            if (work != null) b.Click += (_, _) => work();
            buttons.Children.Add(b);
            return b;
        }
        Add("_Preview", () => ShowPreview()?.ShowDialog());
        Add("OK", Accept).IsDefault = true;
        Add("Cancel", null);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_error);

        var middle = new DockPanel();
        DockPanel.SetDock(Levels, Dock.Left);
        middle.Children.Add(Levels);
        middle.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _page });
        var all = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        all.Children.Add(top);
        all.Children.Add(bottom);
        all.Children.Add(new Border { Rim = Palette.Line, BorderThickness = new(1), Margin = new(16, 0, 16, 0), Child = middle });
        Content = all;

        Levels.SelectionChanged += (_, _) => { if (!_isFilling && Levels.SelectedIndex >= 0) _page.Content = PageOf(_shown[Levels.SelectedIndex]); };
        // The place that the user is in, or the one around it, when copies can go there.
        Places.SelectedItem = (near is DomObject o && !sources.Contains(o) ? o.Element().AncestorsAndSelf().Select(e => places.FirstOrDefault(p => (p.Target as DomObject)?.Element() == e)).FirstOrDefault(p => p != null) : near is Place there ? places.FirstOrDefault(p => p.Target is Place t && t.Part == there.Part) : null) ?? places[0];
        Loaded += (_, _) => { Number.Box.Focus(); Number.Box.SelectAll(); };
    }

    internal ExtendedCopy Copy { get; }
    internal NumberBox Number { get; } = new(1, 1000, 1);
    internal ComboBox Places { get; } = new() { MinWidth = Looks.Grow(220) };
    internal ListBox Levels { get; } = new() { Width = Looks.Grow(168), BorderThickness = new(0, 0, 1, 0), Rim = Palette.SideLine, Ground = Palette.Side, Padding = new(0, 4, 0, 0) };
    /// <summary>What was made.</summary>
    public IReadOnlyList<DomObject> Made { get; private set; } = [];
    internal string Error => _error.Text;

    private static string NameOf(DomObject o) => o switch { Device d => $"{d.IndividualAddressString} {ProjectTree.NameOf(d)}", BuildingPart or BuildingFunction or Trade => o.Read("Name") ?? "", GroupRange { ParentRange: { } up } r => $"{up.Address}/{r}", _ => $"{o}" };

    // ------------------------------------------------------------ places

    internal sealed record CopyPlace(object? Target, string Text);

    private static IReadOnlyList<CopyPlace> PlacesFor(IReadOnlyList<DomObject> sources)
    {
        var m = sources[0].Workspace();
        var i = Workbench.InstallationOf(sources[0], m);
        IEnumerable<DomObject> Lines() => i.Areas.Of<Area>().OrderBy(a => a.Address).SelectMany(a => a.Lines.Of<Line>().OrderBy(l => l.Address));
        IEnumerable<CopyPlace> Of(IEnumerable<Choice> all) => all.Skip(1).Select(r => new CopyPlace(m.Find(r.Value), r.Text)).Where(p => p.Target != null);
        IEnumerable<CopyPlace> all = sources[0] switch
        {
            Device => Lines().SelectMany(l => ((Line)l).Segments.Count < 2 ? [new CopyPlace(l, $"Line {l}")] : ((Line)l).Segments.Of<Segment>().Select(s => new CopyPlace(s, $"Segment {s}"))).Concat(Of(Workbench.Rooms(m.Project))),
            Segment => Lines().Select(l => new CopyPlace(l, $"Line {l}")),
            Line => i.Areas.Of<Area>().OrderBy(a => a.Address).Select(a => new CopyPlace(a, $"Area {a}")),
            GroupAddress or GroupRange { ParentRange: not null } => i.AllGroupRanges.Of<GroupRange>()
                .Where(r => r.Type == GroupRange.GroupRangeType.Free || (sources[0] is GroupAddress) != (r.Type == GroupRange.GroupRangeType.ThreeLevelMainGroup)).OrderBy(r => r.RangeStart).Select(r => new CopyPlace(r, NameOf(r))),
            BuildingPart => Of(Workbench.Rooms(m.Project)).Where(p => !sources.Any(s => ((DomObject)p.Target!).Element().AncestorsAndSelf().Contains(s.Element()))).Prepend(new(new Place(i, Part.Buildings), "Buildings")),
            BuildingFunction => Of(Workbench.Rooms(m.Project)),
            _ => [],
        };
        return [new(null, "Beside the originals"), .. all.Where(p => Workbench.CanPaste(sources, p.Target))];
    }

    // ------------------------------------------------------------ pages

    private static ImageSource IconOf(CopyLevel level) => level switch
    {
        CopyLevel.Areas => Icons.Area, CopyLevel.Lines or CopyLevel.Segments => Icons.Line, CopyLevel.Devices => Icons.Device, CopyLevel.Associations => Icons.Link,
        CopyLevel.MainGroups or CopyLevel.MiddleGroups => Icons.Groups, CopyLevel.SubGroups => Icons.Address, CopyLevel.BuildingParts => Icons.Room, _ => Icons.Settings,
    };

    /// <summary>Shows the pages that there are now. New group addresses bring some more.</summary>
    private void ShowPages()
    {
        var wanted = Copy.Pages;
        var now = Levels.SelectedIndex >= 0 ? _shown[Levels.SelectedIndex] : wanted[0];
        if (!wanted.SequenceEqual(_shown))
        {
            _isFilling = true;
            _shown.Clear();
            _shown.AddRange(wanted);
            Levels.Items.Clear();
            foreach (var level in wanted)
                Levels.Items.Add(new ListBoxItem
                {
                    Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Glyph { Source = IconOf(level), Width = 16, Height = 16, Margin = new(0, 0, 9, 0) }, new TextBlock { Text = Copy.NameOf(level), VerticalAlignment = VerticalAlignment.Center } } },
                });
            _isFilling = false;
        }
        var at = Math.Max(0, _shown.IndexOf(now));
        if (Levels.SelectedIndex != at) Levels.SelectedIndex = at; else _page.Content = PageOf(_shown[at]);
    }

    /// <summary>Goes to a page.</summary>
    internal void Show(CopyLevel level) => Levels.SelectedIndex = _shown.IndexOf(level);

    private static TextBlock Head(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new(0, 14, 0, 4) };

    private static ComboBox Choose<T>(IReadOnlyList<(T Value, string Text)> all, T now, Action<T> set) where T : struct
    {
        var box = new ComboBox { ItemsSource = all.Select(a => a.Text).ToList(), SelectedIndex = Math.Max(0, all.ToList().FindIndex(a => a.Value.Equals(now))), Width = Looks.Grow(190), MinHeight = 24, HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) set(all[box.SelectedIndex].Value); };
        return box;
    }

    private static TextBox Write(string value, Action<string> set, string? tip = null)
    {
        var box = new TextBox { Text = value, MinHeight = 24, VerticalContentAlignment = VerticalAlignment.Center, Padding = new(2, 1, 2, 1), ToolTip = tip };
        box.TextChanged += (_, _) => set(box.Text);
        return box;
    }

    private static CheckBox Tick(string text, bool value, Action<bool> set, string? tip = null)
    {
        var box = new CheckBox { Content = text, IsChecked = value, Margin = new(0, 8, 0, 0), ToolTip = tip };
        box.Click += (_, _) => set(box.IsChecked == true);
        return box;
    }

    private static Grid Row(UIElement label, UIElement value)
    {
        var row = new Grid { Margin = new(0, 6, 0, 0) };
        row.ColumnDefinitions.Add(new() { Width = new(96) });
        row.ColumnDefinitions.Add(new());
        Grid.SetColumn(value, 1);
        row.Children.Add(label);
        row.Children.Add(value);
        return row;
    }

    private static TextBlock Label(string text, double indent = 0) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new(indent, 0, 8, 0) };

    private StackPanel PageOf(CopyLevel level)
    {
        var rule = Copy[level];
        var page = new StackPanel { Margin = new(18, 12, 18, 16) };
        page.Children.Add(new TextBlock { Text = Copy.NameOf(level), Letter = Letters.TitleSize, Margin = new(0, 0, 0, 8) });
        var modes = Copy.ModesOf(level);
        var mode = Choose([.. modes.Select(m => (m, m.ToString()))], Copy.ModeOf(level), m =>
        {
            rule.Mode = m;
            // Other pages come and go with it.
            Dispatcher.BeginInvoke(ShowPages);
        });
        (mode.IsEnabled, mode.ToolTip) = (modes.Count > 1, ModeTip(level));
        page.Children.Add(mode);
        var isMade = Copy.ModeOf(level) == CopyMode.Create;

        if (level == CopyLevel.Associations)
        {
            page.Children.Add(Head("Address"));
            var central = Tick("Keep Central", Copy.KeepsCentral, v => Copy.KeepsCentral = v, "Group addresses that are marked as central stay the same in the copies");
            central.IsEnabled = isMade;
            page.Children.Add(central);
            return page;
        }
        var rest = new StackPanel { IsEnabled = isMade };
        page.Children.Add(rest);
        if (ExtendedCopy.HasAddress(level)) AddAddress(rest, level, rule);
        if (level == CopyLevel.Trades && modes.Count > 1) return page;
        AddNames(rest, level, rule);
        return page;
    }

    private static string? ModeTip(CopyLevel level) => level switch
    {
        CopyLevel.Associations => "Lose: the copies have no group addresses. Keep: they have those of the originals. Create: they get new ones.",
        CopyLevel.MainGroups or CopyLevel.MiddleGroups => "Keep: the new group addresses go into the groups of the old ones. Create: into new groups.",
        CopyLevel.BuildingParts => "Lose: the copies are in no room. Keep: they are in the rooms of the originals. Create: these rooms are copied too.",
        CopyLevel.Trades => "Lose: the copies are in no trade. Keep: they are in the trades of the originals.",
        CopyLevel.Segments => "Keep: the copies go into the segment that was chosen. Create: into a copy of the segment of the originals.",
        CopyLevel.Devices => "Lose: without the devices. Create: with copies of the devices, on the same lines.",
        _ => null,
    };

    private void AddAddress(Panel to, CopyLevel level, CopyRule rule)
    {
        to.Children.Add(Head("Address"));
        var isSigned = Copy.MostOf(level);
        var number = new NumberBox(-isSigned, isSigned, rule.Number) { Margin = new(8, 0, 0, 0) };
        number.Changed += n => rule.Number = n;
        void Renew() => number.IsEnabled = rule.Address is CopyAddress.StartWith or CopyAddress.Fixed or CopyAddress.Offset;
        // Each group address is there only once, so there is no fixed one.
        var how = Choose([.. Addresses.Where(a => a.How != CopyAddress.Fixed || level != CopyLevel.SubGroups)], rule.Address, a => { rule.Address = a; Renew(); });
        how.ToolTip = "Offset: that of the original and so many more. On the topmost level it counts once more for each copy. What is in use already is never taken: the lowest free one is, and the preview shows it in orange.";
        Renew();
        to.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { how, number } });
        if (ExtendedCopy.CanReuse(level)) to.Children.Add(Tick($"Reuse existing {Copy.NameOf(level).ToLowerInvariant()}", rule.Reuses, v => rule.Reuses = v, "A group that is there already gets the copies, and no new group is made"));
    }

    private void AddNames(Panel to, CopyLevel level, CopyRule rule)
    {
        to.Children.Add(Head(level == CopyLevel.Devices ? "Renaming Name and Description" : "Renaming Name"));
        var (from, into) = (Write(rule.From, v => rule.From = v, NumberOfCopy), Write(rule.To, v => rule.To = v, NumberOfCopy));
        var text = Write(rule.Text, v => rule.Text = v, NumberOfCopy);
        var start = Write(rule.Start, v => rule.Start = v, "Empty for the first one of the series");
        var series = Choose(Series, rule.Series, v => rule.Series = v);
        var over = Copy.StartsOverIn(level) is { } what ? Tick($"Start over in every {what}", rule.StartsOver, v => rule.StartsOver = v) : null;
        var (isText, isAutomatic) = (new RadioButton { Content = "Text", GroupName = $"{level}", IsChecked = !rule.IsAutomatic, VerticalAlignment = VerticalAlignment.Center }, new RadioButton { Content = "Automatic", GroupName = $"{level}", IsChecked = rule.IsAutomatic, VerticalAlignment = VerticalAlignment.Center });
        void Renew()
        {
            from.IsEnabled = into.IsEnabled = rule.Renaming != CopyRenaming.None;
            var isExtended = rule.Extension != CopyExtension.None;
            isText.IsEnabled = isAutomatic.IsEnabled = isExtended;
            text.IsEnabled = isExtended && !rule.IsAutomatic;
            series.IsEnabled = start.IsEnabled = isExtended && rule.IsAutomatic;
            if (over != null) over.IsEnabled = isExtended && rule.IsAutomatic;
        }
        isText.Checked += (_, _) => { rule.IsAutomatic = false; Renew(); };
        isAutomatic.Checked += (_, _) => { rule.IsAutomatic = true; Renew(); };
        to.Children.Add(Choose(Renamings, rule.Renaming, v => { rule.Renaming = v; Renew(); }));
        to.Children.Add(Row(Label("From"), from));
        to.Children.Add(Row(Label("To"), into));
        to.Children.Add(Head("Extension"));
        to.Children.Add(Choose([(CopyExtension.None, "None"), (CopyExtension.Prefix, "Prefix"), (CopyExtension.Suffix, "Suffix")], rule.Extension, v => { rule.Extension = v; Renew(); }));
        to.Children.Add(Row(isText, text));
        to.Children.Add(Row(isAutomatic, series));
        to.Children.Add(Row(Label("Start Value", 18), start));
        if (over != null) { over.Margin = new(18, 8, 0, 0); to.Children.Add(over); }
        Renew();
    }

    // ------------------------------------------------------------ what is done

    private bool Try(Action work)
    {
        _error.Text = "";
        if (!Number.IsNumber) { _error.Text = $"There can be {Number.Least} to {Number.Most} copies."; return false; }
        Mouse.OverrideCursor = Cursors.Wait;
        try { work(); return true; }
        catch (Exception e) when (ValueLine.IsRefusal(e)) { _error.Text = e.Message; return false; }
        finally { Mouse.OverrideCursor = null; }
    }

    internal void Accept() { if (Try(() => Made = Copy.Make())) DialogResult = true; }

    /// <summary>The window with all that would be made; nothing when it cannot be.</summary>
    internal CopyPreviewWindow? ShowPreview()
    {
        IReadOnlyList<CopyNode> all = [];
        return Try(() => all = Copy.Plan().Preview()) ? new CopyPreviewWindow(this, all) : null;
    }
}

/// <summary>Shows what an extended copy will make. It can be kept as a file, copied or printed.</summary>
internal sealed class CopyPreviewWindow : DialogWindow
{
    private readonly TextBlock _word = new() { Ink = Palette.Error, VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0) };
    private readonly IReadOnlyList<CopyNode> _all;

    public CopyPreviewWindow(Window? owner, IReadOnlyList<CopyNode> all)
    {
        _all = all;
        Resources.MergedDictionaries.Add(ListLooks.Lists);
        (Title, Owner, Width, Height, WindowStartupLocation, ShowInTaskbar) = ("Extended Copy – Preview", owner, Looks.Grow(900), Looks.Grow(720), WindowStartupLocation.CenterOwner, false);
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        void Add(string text, ImageSource icon, Action work)
        {
            var b = new ToolButton { Icon = icon, Content = text, Margin = new(0, 0, 4, 0) };
            b.Click += (_, _) => { _word.Text = ""; try { work(); } catch (Exception e) when (Printing.IsTrouble(e)) { _word.Text = e.Message; } };
            bar.Children.Add(b);
        }
        Add("_Save…", Icons.Save, Save);
        Add("_Copy Selection to Clipboard", Icons.Rows, () => Clipboard.SetText(TextToCopy));
        Add("_Print…", Icons.Print, () => _word.Text = Printing.Print("Extended copy", Document));
        Add("C_lose", Icons.Close, Close);
        bar.Children.Add(_word);

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(CopyNode.Text)));
        text.SetBinding(Named.TextProperty, new Binding(nameof(CopyNode.Ink)));
        text.SetBinding(ToolTipProperty, new Binding(nameof(CopyNode.Tip)));
        text.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var icon = new FrameworkElementFactory(typeof(Glyph));
        icon.SetBinding(Glyph.SourceProperty, new Binding(nameof(CopyNode.Icon)));
        icon.SetValue(WidthProperty, 15d);
        icon.SetValue(HeightProperty, 15d);
        icon.SetValue(MarginProperty, new Thickness(0, 1, 6, 1));
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.AppendChild(icon);
        row.AppendChild(text);
        var mark = new FrameworkElementFactory(typeof(TextBlock));
        mark.SetBinding(TextBlock.TextProperty, new Binding(nameof(CopyNode.Mark)));
        mark.SetResourceReference(TextBlock.ForegroundProperty, Palette.Dim);
        mark.SetResourceReference(TextBlock.FontSizeProperty, Letters.CaptionSize);
        mark.SetValue(MarginProperty, new Thickness(8, 0, 0, 0));
        mark.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        row.AppendChild(mark);
        Tree.ItemTemplate = new HierarchicalDataTemplate(typeof(CopyNode)) { ItemsSource = new Binding(nameof(CopyNode.Items)), VisualTree = row };
        // A long preview opens at once when only what is seen is made.
        VirtualizingPanel.SetIsVirtualizing(Tree, true);
        VirtualizingPanel.SetVirtualizationMode(Tree, VirtualizationMode.Recycling);
        var style = new Style(typeof(TreeViewItem), (Style)FindResource(Looks.Key("TreeRow")));
        style.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty, new Binding(nameof(CopyNode.IsExpanded)) { Mode = BindingMode.TwoWay }));
        Tree.ItemContainerStyle = style;
        Tree.ItemsSource = all;

        var panel = new DockPanel();
        var band = new Band { Kind = BandKind.Tools, Padding = new(6, 3, 6, 3), Child = bar };
        DockPanel.SetDock(band, Dock.Top);
        panel.Children.Add(band);
        panel.Children.Add(Tree);
        Content = panel;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => Tree.Focus();
    }

    internal TreeView Tree { get; } = new() { BorderThickness = new(0), Padding = new(2, 6, 6, 6) };
    /// <summary>The selected branch as text, or all of it.</summary>
    internal string TextToCopy => CopyPreview.TextOf(Tree.SelectedItem is CopyNode one ? [one] : _all);

    private void Save()
    {
        var ask = new SaveFileDialog { FileName = "Extended copy.txt", Filter = "Text|*.txt", DefaultExt = ".txt" };
        if (ask.ShowDialog(this) == true) File.WriteAllText(ask.FileName, CopyPreview.TextOf(_all));
    }

    private FlowDocument Document(Size page)
    {
        var sheets = new Sheets(page);
        sheets.Head("Extended copy", 0);
        foreach (var section in _all)
        {
            sheets.Head(section.Text, 1);
            foreach (var n in section.Items) Add(n, 0);
        }
        return sheets.Document;
        void Add(CopyNode n, int depth)
        {
            sheets.Document.Blocks.Add(new Paragraph(new Run(n.Mark.Length == 0 ? n.Text : $"{n.Text}  ({n.Mark})")) { Margin = new(depth * 16, 0, 0, 1), FontSize = 11, Foreground = n.PrintInk });
            foreach (var c in n.Items) Add(c, depth + 1);
        }
    }
}
