using System.IO;
using System.Windows;
using System.Windows.Input;
using Page = Portable.Html.Page;

namespace SixSeven.Host.Help;

/// <summary>An entry of the contents as it is shown.</summary>
internal sealed class TopicItem(Topic topic, TopicItem? parent = null) : Observable
{
    private bool _isOpen, _isSelected;
    private IReadOnlyList<TopicItem>? _items;
    private readonly TopicItem? _parent = parent;
    public Topic Topic => topic;
    public string Title => topic.Title;
    public IReadOnlyList<TopicItem> Items => _items ??= [.. topic.Topics.Select(t => new TopicItem(t, this))];
    public bool IsOpen { get => _isOpen; set => Set(ref _isOpen, value); }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>The way to the entry of a page, which is open then.</summary>
    public TopicItem? Find(string page)
    {
        if (topic.Page != null && HelpWindow.NameOf(topic.Page).Equals(page, StringComparison.OrdinalIgnoreCase)) { for (var p = _parent; p != null; p = p._parent) p.IsOpen = true; return this; }
        return topic.Topics.Count == 0 ? null : Items.Select(i => i.Find(page)).FirstOrDefault(f => f != null);
    }
}

/// <summary>Shows a help file: the contents on the left, the page on the right, in a window as well as in a terminal.</summary>
internal sealed partial class HelpWindow : DialogWindow
{
    // Pages of the file have addresses of their own, so that one can lead to the other.
    private const string Root = "help://file/";
    private readonly HelpFile _help;
    private readonly List<TopicItem> _contents;
    private Dictionary<string, string>? _texts;
    /// <summary>Chosen by us, as the one whose page is there already.</summary>
    private TopicItem? _shown;

    public Page Page { get; }

    public HelpWindow(HelpFile help, string title)
    {
        InitializeComponent();
        _help = help;
        Title = title;
        Page = new() { Reader = Read, Charset = help.Charset };
        Page.Loaded += _ => ShowWhere();
        Place.Child = Page.Viewer;
        _contents = [.. help.Topics.Select(t => new TopicItem(t))];
        // A book alone is opened at once.
        if (_contents is [var only]) only.IsOpen = true;
        Contents.ItemsSource = _contents;
        Loaded += (_, _) => Contents.Focus();
        if (help.Home is { } home) Go(home);
    }

    /// <summary>A window with the help in this file.</summary>
    /// <exception cref="InvalidDataException">It is no help file.</exception>
    public static HelpWindow Open(string path, string title, Window? owner)
    {
        var window = new HelpWindow(new HelpFile(path), title) { Owner = owner };
        if (owner == null) window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.Show();
        return window;
    }

    public void Go(string page) => Page.Go(AddressOf(page));

    // ------------------------------------------------------------ pages and their addresses

    private static Uri AddressOf(string page)
    {
        var place = page.IndexOf('#') is >= 0 and var at ? page[at..] : "";
        return new(Root + string.Join('/', NameOf(page).Split('/').Select(Uri.EscapeDataString)) + place);
    }

    /// <summary>The name in the file, without the place in the page.</summary>
    internal static string NameOf(string page) => HelpFile.NameOf(page);

    private (byte[] Content, Uri At)? Read(Uri uri)
    {
        // Links may name the file with its pages: ms-its:name.chm::/page.htm. They are taken for those of this file.
        var name = uri.Scheme == "help" ? Uri.UnescapeDataString(uri.AbsolutePath) : uri.OriginalString.Split("::") is [_, var inside] && uri.Scheme is "ms-its" or "its" or "mk" ? Uri.UnescapeDataString(inside) : null;
        if (name == null) return null;
        return _help.Read(NameOf(name)) is { } all ? (all, AddressOf(name)) : null;
    }

    private void ShowWhere()
    {
        CommandManager.InvalidateRequerySuggested();
        if (Contents.ItemsSource != _contents || Page.Source is not { } at) return;
        var name = NameOf(Uri.UnescapeDataString(at.AbsolutePath));
        if (Contents.SelectedItem is TopicItem { Topic.Page: { } shown } && NameOf(shown).Equals(name, StringComparison.OrdinalIgnoreCase)) return;
        if (_contents.Select(c => c.Find(name)).FirstOrDefault(f => f != null) is not { } item) return;
        // The tree may say so only when it has come to that entry.
        _shown = item;
        item.IsSelected = true;
    }

    private void TopicChosen(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TopicItem item) return;
        if (item != _shown && item.Topic.Page is { } page) Go(page);
        _shown = null;
    }
    private void CanGoBack(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = Page is { CanGoBack: true };
    private void CanGoForward(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = Page is { CanGoForward: true };
    private void GoBack(object sender, ExecutedRoutedEventArgs e) => Page.Go(-1);
    private void GoForward(object sender, ExecutedRoutedEventArgs e) => Page.Go(1);
    private void GoHome(object sender, ExecutedRoutedEventArgs e) { if (_help.Home is { } home) Go(home); }
    private void ToSearch(object sender, ExecutedRoutedEventArgs e) { Words.Focus(); Words.SelectAll(); }
    private void CloseIt(object sender, ExecutedRoutedEventArgs e) => Close();

    // ------------------------------------------------------------ search

    private void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Search(Words.Text);
    }

    /// <summary>Shows the pages with all the words instead of the contents, those with the words in the title first.</summary>
    internal void Search(string words)
    {
        var all = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (all.Length == 0)
        {
            (Contents.ItemsSource, Count.Text) = (_contents, "");
            ShowWhere();
            return;
        }
        _texts ??= TextsOf(_help);
        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in _help.Topics.SelectMany(t => t.All)) if (t.Page != null) titles.TryAdd(NameOf(t.Page), t.Title);
        string TitleOf(string page) => titles.GetValueOrDefault(page) ?? Path.GetFileNameWithoutExtension(page);
        bool Has(string text) => all.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));
        var found = _texts.Where(t => Has(t.Value + " " + TitleOf(t.Key))).Select(t => new TopicItem(new(TitleOf(t.Key), t.Key, []))).OrderBy(t => Has(t.Title) ? 0 : 1).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        Contents.ItemsSource = found;
        Count.Text = found.Count switch { 0 => "nothing", 1 => "1 page", var n => $"{n} pages" };
    }

    private static Dictionary<string, string> TextsOf(HelpFile help)
    {
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in help.Pages)
            if (help.Read(page) is { } all) texts[NameOf(page)] = Page.TextOf(all, help.Charset);
        return texts;
    }
}
