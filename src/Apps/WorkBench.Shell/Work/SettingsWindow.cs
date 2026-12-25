using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A key and what it does, for the list of the settings.</summary>
internal sealed record KeyLine(string Group, string What, string Keys);

/// <summary>What the settings window needs from the workplace.</summary>
internal interface ISettingsSource
{
    /// <summary>The folder with everything that the program keeps.</summary>
    string DataFolder { get; }
    string ArchiveFolder { get; }
    Passwords Passwords { get; }
    IReadOnlyList<AppPackage> Apps { get; }
    IReadOnlyList<string> ProductPlaces { get; }
    IReadOnlyList<KeyLine> Keys { get; }
    void InstallApp();
    /// <summary>The app is not loaded any more at the next start.</summary>
    void ForgetApp(AppPackage app);
}

/// <summary>The settings of the program, a page for each kind. A change counts at once.</summary>
internal sealed class SettingsWindow : DialogWindow
{
    private readonly ISettingsSource _source;
    private readonly ContentControl _page = new() { Focusable = false };
    private readonly (string Name, ImageSource Icon, Func<UIElement> Make)[] _pages;
    private static Preferences P => Preferences.Current;

    public SettingsWindow(Window? owner, ISettingsSource source)
    {
        _source = source;
        Resources.MergedDictionaries.Add(ListLooks.Framed);
        Sections.ItemContainerStyle = (Style)FindResource("PageName");
        (Title, Owner, Width, Height, MinWidth, MinHeight, WindowStartupLocation, ShowInTaskbar) = ("Settings", owner, Looks.Grow(800), Looks.Grow(560), Looks.Grow(560), Looks.Grow(360), WindowStartupLocation.CenterOwner, false);
        _pages =
        [
            ("Presentation", Icons.Home, Presentation), ("Appearance", Icons.Highlight, Appearance), ("Downloads", Icons.Download, Downloads), ("Data Storage", Icons.Archive, Storage), ("Passwords", Icons.Shield, Remembered),
            ("Diagnostics", Icons.Bus, Diagnostics), ("Apps", Icons.Catalog, Apps), ("Shortcuts", Icons.Rows, Shortcuts), ("About", Icons.Info, About)
        ];
        foreach (var (name, icon, _) in _pages)
            Sections.Items.Add(new ListBoxItem
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Glyph { Source = icon, Width = 16, Height = 16, Margin = new(0, 0, 9, 0) }, new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center } } }
            });
        Sections.SelectionChanged += (_, _) => { if (Sections.SelectedIndex >= 0) _page.Content = _pages[Sections.SelectedIndex].Make(); };
        var close = new PushButton { Content = "Close", IsCancel = true, IsDefault = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(12) };
        var all = new DockPanel();
        DockPanel.SetDock(Sections, Dock.Left);
        DockPanel.SetDock(close, Dock.Bottom);
        all.Children.Add(Sections);
        all.Children.Add(close);
        all.Children.Add(_page);
        Content = all;
        Sections.SetResourceReference(BorderThicknessProperty, Looks.Key("SideEdges"));
        Sections.SelectedIndex = 0;
        // Larger text needs a larger window, and the page is made for one size of the text.
        void Follow(bool isResized)
        {
            if (!isResized) return;
            (MinWidth, MinHeight, Sections.Width) = (Looks.Grow(560), Looks.Grow(360), Looks.Grow(170));
            (Width, Height) = (Math.Max(Width, Looks.Grow(800)), Math.Max(Height, Looks.Grow(560)));
        }
        Looks.Changed += Follow;
        Closed += (_, _) => Looks.Changed -= Follow;
        Loaded += (_, _) => (Sections.SelectedItem as ListBoxItem)?.Focus();
    }

    internal ListBox Sections { get; } = new() { Width = Looks.Grow(170), Rim = Palette.SideLine, Ground = Palette.Side, Padding = new(0, 8, 0, 0) };
    /// <summary>What the page has now, for those who press its buttons.</summary>
    internal UIElement? Page => _page.Content as UIElement;

    /// <summary>Goes to a page by its name.</summary>
    internal void Show(string page) => Sections.SelectedIndex = Array.FindIndex(_pages, p => p.Name == page);

    // ------------------------------------------------------------ parts of a page

    private static ScrollViewer Pack(params UIElement[] parts)
    {
        var all = new StackPanel { Margin = new(20, 14, 20, 14) };
        foreach (var p in parts) all.Children.Add(p);
        return new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all };
    }

    private static TextBlock Title_(string text) => new() { Text = text, Look = Letters.Heading, Margin = new(0, 8, 0, 6) };
    private static TextBlock Say(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Ink = Palette.Dim, Margin = new(0, 2, 0, 8) };

    private static CheckBox Check(string text, bool value, Action<bool> set, string? help = null)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value, Margin = new(0, 4, 0, 4), ToolTip = help };
        box.Click += (_, _) => { set(box.IsChecked == true); P.Save(); };
        return box;
    }

    private static DockPanel Row(string label, UIElement value, double width = 260)
    {
        var row = new DockPanel { Margin = new(0, 4, 0, 4), LastChildFill = true };
        var name = new TextBlock { Text = label, Width = Looks.Grow(width), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(name, Dock.Left);
        row.Children.Add(name);
        row.Children.Add(value);
        return row;
    }

    private static ComboBox Choose(IReadOnlyList<Choice> all, string value, Action<string> set)
    {
        var box = new ComboBox { ItemsSource = all, DisplayMemberPath = nameof(Choice.Text), SelectedItem = all.FirstOrDefault(c => c.Value == value) ?? all[0], HorizontalAlignment = HorizontalAlignment.Left, MinWidth = Looks.Grow(200) };
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is Choice c) { set(c.Value); P.Save(); } };
        return box;
    }

    private static StackPanel Buttons(params (string Text, Action Do)[] all)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 6, 0, 6) };
        foreach (var (text, work) in all)
        {
            var b = new PushButton { Content = text, Margin = new(0, 0, 8, 0) };
            b.Click += (_, _) => work();
            row.Children.Add(b);
        }
        return row;
    }

    private static Choice[] Numbers(params int[] all) => [.. all.Select(n => new Choice($"{n}", $"{n}"))];
    /// <summary>The numbers to choose from, and the one that is set, which may come from the file.</summary>
    private static ComboBox Number(int[] all, int value, Action<int> set) => Choose(Numbers([.. all.Append(value).Distinct().Order()]), $"{value}", v => set(int.Parse(v, CultureInfo.InvariantCulture)));

    /// <summary>Shows the page again, after something on it has changed the rest.</summary>
    private void Again() => _page.Content = _pages[Sections.SelectedIndex].Make();

    private void Open(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException)
        {
            MessageBox.Show(this, $"The folder is {folder}", "Open the folder", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    // ------------------------------------------------------------ the pages

    private ScrollViewer Presentation() => Pack(
        Title_("At the start"),
        Check("Open the projects again that were open last", P.ReopenLast, v => P.ReopenLast = v),
        Row("Order of the projects in the overview", Choose([new("", "Last used"), new("Name", "Name"), new("Modified", "Modified")], P.ProjectOrder, v => P.ProjectOrder = v)),
        Row("Show the projects as", Choose([new("", "Cards"), new("rows", "A list")], P.ProjectRows ? "rows" : "", v => P.ProjectRows = v.Length > 0)),
        Title_("In a project"),
        Check("Ask before several things are deleted at once", P.WarnOnDelete, v => P.WarnOnDelete = v, "Undo brings back what was deleted, with the question or without"),
        Check("Show the main and the middle group of linked addresses", P.ShowGroupsOfLinks, v => P.ShowGroupsOfLinks = v, "In the column \"Linked with\" of the group objects"),
        Title_("Tables"),
        Say(P.Columns.Count == 0 ? "All tables have their usual columns. A right click on the head of a table changes them." : $"{P.Columns.Count} {(P.Columns.Count == 1 ? "table has" : "tables have")} other columns than usual."),
        Buttons(("Usual Columns for All Tables", () => { P.Columns.Clear(); P.Save(); Again(); })));

    // ------------------------------------------------------------ how it looks

    /// <summary>Changes something of the looks, and shows the page in the new ones.</summary>
    private void Look(Action change)
    {
        change();
        P.Save();
        // After the list or the button that was used has done its own work.
        Dispatcher.BeginInvoke(() =>
        {
            if (Sections.SelectedIndex < 0 || _pages[Sections.SelectedIndex].Name != "Appearance") return;
            var at = (_page.Content as ScrollViewer)?.VerticalOffset ?? 0;
            var had = (Keyboard.FocusedElement as FrameworkElement)?.Name;
            Again();
            UpdateLayout();
            (_page.Content as ScrollViewer)?.ScrollToVerticalOffset(at);
            if (!string.IsNullOrEmpty(had)) (Named(_page, had) as IInputElement)?.Focus();
        });
    }

    private static FrameworkElement? Named(DependencyObject under, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
        {
            var child = VisualTreeHelper.GetChild(under, i);
            if (child is FrameworkElement e && e.Name == name) return e;
            if (Named(child, name) is { } deeper) return deeper;
        }
        return null;
    }

    private ComboBox Looks_(string name, IReadOnlyList<Choice> all, string value, Action<string> set)
    {
        var box = new ComboBox { Name = name, ItemsSource = all, DisplayMemberPath = nameof(Choice.Text), SelectedItem = all.FirstOrDefault(c => c.Value == value) ?? all[0], HorizontalAlignment = HorizontalAlignment.Left, MinWidth = Looks.Grow(220) };
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is Choice c) Look(() => set(c.Value)); };
        return box;
    }

    /// <summary>The names of the installed fonts, without those that macOS keeps for itself: their names begin with a dot. Those for code are as wide for an i as for an M.</summary>
    private static Choice[] Fonts(bool forCode, string now)
    {
        static bool IsEven(FontFamily f)
        {
            try
            {
                return f.GetTypefaces().FirstOrDefault() is { } t && t.TryGetGlyphTypeface(out var g) && g.CharacterToGlyphMap.TryGetValue('i', out var i) && g.CharacterToGlyphMap.TryGetValue('M', out var m) &&
                    Math.Abs(g.AdvanceWidths[i] - g.AdvanceWidths[m]) < 0.001 && g.AdvanceWidths[m] > 0;
            }
            // A font that cannot be read is no choice.
            catch (Exception e) when (e is IOException or NotSupportedException or ArgumentException or InvalidOperationException) { return false; }
        }
        var names = System.Windows.Media.Fonts.SystemFontFamilies.Where(f => !f.Source.StartsWith('.') && (!forCode || IsEven(f))).Select(f => f.Source).Append(now).Where(n => n.Length > 0).Distinct().Order(StringComparer.CurrentCultureIgnoreCase);
        return [new("", "Usual"), .. names.Select(n => new Choice(n, n))];
    }

    /// <summary>All fonts are looked up only when the list is opened.</summary>
    private ComboBox FontBox(string name, bool forCode, string value, Action<string> set)
    {
        Choice[] first = value.Length == 0 ? [new("", "Usual")] : [new("", "Usual"), new(value, value)];
        var box = Looks_(name, first, value, set);
        var isFilled = false;
        box.PreviewMouseDown += (_, _) => Fill();
        box.PreviewKeyDown += (_, _) => Fill();
        void Fill()
        {
            if (isFilled) return;
            isFilled = true;
            // The same choice again is no change.
            var all = Fonts(forCode, value);
            all[0] = first[0];
            if (value.Length > 0) all[Array.FindIndex(all, c => c.Value == value)] = first[1];
            box.ItemsSource = all;
        }
        return box;
    }

    private ScrollViewer Appearance()
    {
        var skin = Skin.By(P.Theme);
        var themes = new ListBox { Name = "Themes", BorderThickness = new(0), Background = Brushes.Transparent, Margin = new(-4, 0, 0, 4) };
        ScrollViewer.SetHorizontalScrollBarVisibility(themes, ScrollBarVisibility.Disabled);
        themes.ItemContainerStyle = (Style)FindResource("Tile");
        themes.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        foreach (var s in Skin.All)
            themes.Items.Add(new ListBoxItem
            {
                Tag = s.Id, ToolTip = s.About, IsSelected = s == skin,
                Content = new StackPanel { Children = { s.Sample(Theme.IsDark, Theme.Read(P.Accent)), new TextBlock { Text = s.Name, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 5, 0, 0) } } }
            });
        System.Windows.Automation.AutomationProperties.SetName(themes, "Theme");
        themes.SelectionChanged += (_, _) => { if (themes.SelectedItem is ListBoxItem { Tag: string id }) Look(() => P.Theme = id); };

        var accents = new WrapPanel();
        var now = Theme.Read(P.Accent) ?? skin.OwnAccent;
        foreach (var (name, color) in skin.Choices)
        {
            var isNow = now == color;
            var says = color == skin.OwnAccent ? "The own colour of " + skin.Name : name;
            var b = new Button
            {
                Name = "Accent" + name.Replace(" ", ""), ToolTip = says, Width = Looks.Grow(30), Height = Looks.Grow(24), Margin = new(0, 0, 5, 4), Padding = new(0),
                Content = new Border
                {
                    Background = new SolidColorBrush(color), Width = Looks.Grow(24), Height = Looks.Grow(18),
                    // The one of now has a tick, so that nobody has to compare colours.
                    Child = isNow ? new TextBlock { Text = "✓", Foreground = new SolidColorBrush(Skin.On(color)), FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null
                }
            };
            // As round as the button around it.
            ((Border)b.Content).SetResourceReference(Border.CornerRadiusProperty, Looks.Key("Radius"));
            System.Windows.Automation.AutomationProperties.SetName(b, says);
            b.Click += (_, _) => Look(() => P.Accent = color == skin.OwnAccent ? "" : Theme.Write(color));
            accents.Children.Add(b);
        }
        var own = new TextBox { Name = "OwnAccent", Text = Theme.Write(now), Width = Looks.Grow(80), VerticalContentAlignment = VerticalAlignment.Center, Margin = new(0, 0, 0, 4), MaxLength = 7, ToolTip = "A colour of your own, as #RRGGBB. Enter takes it" };
        own.SetResourceReference(FontFamilyProperty, Letters.CodeFont);
        var wrong = new TextBlock { Name = "WrongAccent", Text = "⚠ Six digits are needed, such as #1F66B5", Ink = Palette.Error, Margin = new(8, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        void Take()
        {
            if (Theme.Read(own.Text) is not { } mine) { own.Rim = Palette.Error; wrong.Visibility = Visibility.Visible; return; }
            if (mine != now) Look(() => P.Accent = mine == skin.OwnAccent ? "" : Theme.Write(mine));
        }
        own.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Take(); } };
        own.LostKeyboardFocus += (_, _) => { if (Theme.Read(own.Text) != null) Take(); };
        accents.Children.Add(own);
        accents.Children.Add(wrong);

        var parts = new List<UIElement>
        {
            Title_("Theme"), themes, Say(skin.About + "."),
            Row("Light or dark", Looks_("Shade", Taste.Shades, P.Shade, v => P.Shade = v)),
            Row("Accent colour", accents),
            Title_("Text"),
            Row("Size", Looks_("TextSize", Taste.Sizes, P.TextSize, v => P.TextSize = v)),
            Row("Font", FontBox("FontOfAll", false, P.Font, v => P.Font = v)),
            Row("Font for code, telegrams and hex", FontBox("FontOfCode", true, P.CodeFont, v => P.CodeFont = v)),
            Say("Letters that a font lacks are taken from the usual fonts.")
        };
        if (_source.Apps.Count > 0)
        {
            parts.Add(Title_("Apps that stay light"));
            parts.Add(Say("An app may have set colours of its own that cannot be read on a dark ground. It can stay light then."));
            foreach (var app in _source.Apps.DistinctBy(a => a.AppId))
                parts.Add(Check(app.Name, P.LightApps.Contains(app.AppId), v => { if (v) P.LightApps.Add(app.AppId); else P.LightApps.Remove(app.AppId); }));
        }
        return Pack([.. parts]);
    }

    private static ScrollViewer Downloads() => Pack(
        Title_("Individual address"),
        Check("Find a device by its serial number first", P.UseSerialNumbers, v => P.UseSerialNumbers = v),
        Say("When the project knows the serial number of a device, nobody has to press its programming button. The button is asked for when no device with this number answers."));

    private ScrollViewer Storage() => Pack(
        Title_("Changes that are not saved"),
        Check("Keep a copy of them while you work", P.KeepUnsaved, v => P.KeepUnsaved = v),
        Row("Every so many minutes", Number([1, 2, 5, 10], P.KeepEvery, v => P.KeepEvery = v)),
        Say("The project file is not touched. When the program ends before you have saved, the next start offers the copy."),
        Title_("The signature of ETS"),
        Check("Ask before a project loses it", P.WarnOnSignature, v => P.WarnOnSignature = v, "The program cannot sign projects, and ETS may refuse to import one without a signature"),
        Title_("Restore points"),
        Check("Keep what a project file was before it is saved", P.KeepRestorePoints, v => P.KeepRestorePoints = v),
        Row("So many of the last ones for each project", Number([4, 8, 16, 32], P.RestorePoints, v => P.RestorePoints = v)),
        Say("Besides these, the last one of each of the last 7 days stays, and of each of the last 4 weeks before them. All are in the details of a project on the start page. From there an older state can be opened or written back."),
        Title_("Archive"),
        Row("Folder", new TextBox { Text = _source.ArchiveFolder, IsReadOnly = true, TextWrapping = TextWrapping.Wrap }, 90),
        Buttons(("Choose…", ChooseArchive), ("Usual Folder", () => { P.ArchiveFolder = ""; P.Save(); Again(); }), ("Open Folder", () => Open(_source.ArchiveFolder))),
        Check("Put an archived project into the archive again when it is closed", P.ArchiveOnClose, v => P.ArchiveOnClose = v, "Only when the file has changed"),
        Row("So many of the last copies of each project", Number([5, 10, 20, 50], P.ArchiveVersions, v => P.ArchiveVersions = v)),
        Say("Older ones stay for the same days and weeks as restore points. Copies with a comment stay and are not counted. Files in a folder that was used before are not moved."),
        Title_("Product databases"),
        Say(_source.ProductPlaces.Count == 0 ? "None were added yet. The catalog has a menu for them." : string.Join("\n", _source.ProductPlaces)),
        Title_("All other data"),
        Row("Folder", new TextBox { Text = _source.DataFolder, IsReadOnly = true, TextWrapping = TextWrapping.Wrap }, 90),
        Buttons(("Open Folder", () => Open(_source.DataFolder))));

    /// <summary>The projects whose password the system keeps for the user.</summary>
    private ScrollViewer Remembered()
    {
        var all = _source.Passwords;
        var list = new ListView { MinHeight = 120, MaxHeight = 260, SelectionMode = SelectionMode.Extended, ItemsSource = all.All.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), Margin = new(0, 4, 0, 4) };
        var view = new GridView();
        foreach (var (head, path, width) in new[] { ("Project", nameof(RememberedPassword.Name), 170.0), ("File", nameof(RememberedPassword.Path), 260), ("Since", nameof(RememberedPassword.Since), 110) })
            view.Columns.Add(new() { Header = head, Width = Looks.Grow(width), DisplayMemberBinding = new Binding(path) { ConverterCulture = CultureInfo.CurrentCulture } });
        list.View = view;
        void Forget(IEnumerable<RememberedPassword> some)
        {
            try { foreach (var p in some.ToList()) all.Forget(p); }
            catch (IOException e) { MessageBox.Show(this, e.Message, "Still remembered", MessageBoxButton.OK, MessageBoxImage.Warning); }
            Again();
        }
        return Pack(
            Title_("Passwords of projects"),
            Say(all.Vault.IsAvailable
                ? $"When a protected project is opened, its password can be remembered. {char.ToUpperInvariant(all.Vault.Name[0])}{all.Vault.Name[1..]} keeps it, for you on this computer only. Whoever can use your account can open these projects."
                : OperatingSystem.IsWindows() ? "Passwords cannot be remembered here. Windows keeps and gives them only for somebody who has signed in at the computer itself, and not over ssh."
                : "Passwords cannot be remembered here: the system has no place for them that we can use. On Linux the program secret-tool is needed."),
            list,
            Buttons(("Forget", () => Forget(list.SelectedItems.Cast<RememberedPassword>())), ("Forget All", () => Forget(all.All))),
            Say("Forgetting a password does not change the project. It is asked for again the next time."));
    }

    private void ChooseArchive()
    {
        var ask = new OpenFolderDialog { Title = "Choose the folder of the archive" };
        if (ask.ShowDialog(this) != true) return;
        P.ArchiveFolder = Path.GetFullPath(ask.FolderName);
        P.Save();
        Again();
    }

    private ScrollViewer Diagnostics() => Pack(
        Title_("Monitor"),
        Row("Time of a telegram", Choose([new("Time", "The time"), new("Date", "The date and the time"), new("First", "Since the first telegram"), new("Before", "Since the telegram before")], P.MonitorTime, v => P.MonitorTime = v)),
        Check("Ask before telegrams are cleared that are in no file", P.WarnOnClear, v => P.WarnOnClear = v),
        Title_("Record"),
        Say(P.RecordFolder.Length == 0 ? "What is heard is not written down. The options of the monitor begin a record." : $"All that is heard is written to {P.RecordFolder}"));

    private sealed record AppLine(AppPackage App)
    {
        public string Name => App.Name;
        public string Source => App.Source;
        public string AtStart => P.Apps.Contains(App.Source) ? "Yes" : "";
    }

    private DockPanel Apps()
    {
        var view = new GridView();
        foreach (var (header, property, width) in new[] { ("App", nameof(AppLine.Name), 210.0), ("At the start", nameof(AppLine.AtStart), 80), ("From", nameof(AppLine.Source), 250) })
            view.Columns.Add(new() { Header = header, Width = Looks.Grow(width), DisplayMemberBinding = new Binding(property) });
        var list = new ListView { View = view, SelectionMode = SelectionMode.Single, ItemsSource = _source.Apps.Select(a => new AppLine(a)).ToArray() };
        return Pack("Apps", "Installed apps are loaded again each time the program starts. An app that is removed goes at the next start.",
            Buttons(("Install App…", () => { _source.InstallApp(); Again(); }), ("Remove", () => { if (list.SelectedItem is AppLine a) { _source.ForgetApp(a.App); Again(); } })), list);
    }

    /// <summary>A page with a list that takes all the room.</summary>
    private static DockPanel Pack(string title, string text, UIElement top, UIElement list)
    {
        var all = new DockPanel { Margin = new(20, 14, 20, 0) };
        foreach (var part in new[] { Title_(title), Say(text), top })
        {
            DockPanel.SetDock(part, Dock.Top);
            all.Children.Add(part);
        }
        all.Children.Add(list);
        return all;
    }

    private DockPanel Shortcuts()
    {
        var all = _source.Keys;
        var view = new GridView();
        foreach (var (header, property, width) in new[] { ("Where", nameof(KeyLine.Group), 120.0), ("What it does", nameof(KeyLine.What), 270), ("Keys", nameof(KeyLine.Keys), 150) })
            view.Columns.Add(new() { Header = header, Width = Looks.Grow(width), DisplayMemberBinding = new Binding(property) });
        var list = new ListView { View = view, ItemsSource = all };
        var search = new SearchBox { Hint = "Search shortcuts", MinHeight = Looks.Grow(28), Margin = new(0, 0, 0, 8) };
        search.TextChanged += (_, _) =>
        {
            var words = search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            list.ItemsSource = all.Where(k => words.All(w => $"{k.Group} {k.What} {k.Keys}".Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        };
        return Pack("Shortcuts", "The keys are fixed.", search, list);
    }

    private static ScrollViewer About() => Pack([.. AboutWindow.Parts(), Buttons(("Copy", () => Clipboard.SetText(AboutWindow.Facts)))]);
}
