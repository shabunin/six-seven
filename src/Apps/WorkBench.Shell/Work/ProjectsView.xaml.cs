using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace SixSeven.Host;

/// <summary>A project in the archive, as its card shows it.</summary>
internal sealed record ArchivedProject(ProjectArchive.Entry Entry)
{
    public string Name => Entry.Name;
    public string Source => Entry.Source;
    public string Copies => Entry.Copies.Count == 1 ? "1 copy" : $"{Entry.Copies.Count} copies";
    public string Newest => string.Create(CultureInfo.CurrentCulture, $"Archived: {Entry.Newest.Time:g}") + (Entry.Newest.Comment.Length > 0 ? $"  {Entry.Newest.Comment}" : "");
    internal bool Matches(string[] words) => words.All(w => Entry.Source.Contains(w, StringComparison.CurrentCultureIgnoreCase) || Entry.Copies.Any(c => c.Comment.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
}

/// <summary>The projects of the user: those that are open, those that were used here, and those in the archive. It is the start page, and it lies over a project as the overview.</summary>
public sealed partial class ProjectsView : UserControl
{
    private enum Only { All, Local, Archive }

    /// <summary>So many cards are shown of the local projects before the user asks for all.</summary>
    private const int First = 12;

    private readonly ItemsPanelTemplate _asCards, _asRows;
    private Only _only;
    private bool _isReady;

    public ProjectsView()
    {
        InitializeComponent();
        _asCards = Opened.ItemsPanel;
        _asRows = (ItemsPanelTemplate)XamlReader.Parse("<ItemsPanelTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><StackPanel /></ItemsPanelTemplate>");
        ReturnButton.Visibility = OpenedPart.Visibility = Visibility.Collapsed;
        Loaded += (_, _) => { if (IsVisible) Renew(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Renew(); };
        _isReady = true;
    }

    /// <summary>The project tab that this belongs to: it does what the buttons say.</summary>
    internal ProjectView? Host { get; set; }

    private bool _isOver;
    /// <summary>It lies over a project that is open.</summary>
    internal bool IsOver
    {
        get => _isOver;
        set
        {
            _isOver = value;
            ReturnButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            // The catalog and the bus are pages of the project under it.
            Tools.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>Begins again with all parts and without a search.</summary>
    internal void Reset()
    {
        _only = Only.All;
        Query.Clear();
        Renew();
    }

    /// <summary>Shows what there is now.</summary>
    internal void Renew()
    {
        if (!_isReady || Host is not { } host) return;
        var settings = Preferences.Current;
        var words = Query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var open = IsOver ? host.OpenCards() : [];
        Opened.ItemsSource = open;
        OpenedPart.Visibility = open.Count > 0 && _only == Only.All ? Visibility.Visible : Visibility.Collapsed;

        // The archive is on a disk, and may be a large folder in a network: it is only read while it can be seen.
        var archive = IsVisible ? host.Archived() : null;
        var projects = host.LocalProjects();
        foreach (var p in projects) p.IsArchived = archive?.Any(a => a.Copies.Count > 0 && ProjectView.IsSamePath(a.Source, p.Path)) == true;
        var found = projects.Where(p => p.Matches(words));
        found = settings.ProjectOrder switch
        {
            "Name" => found.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase),
            "Modified" => found.OrderByDescending(p => p.Written),
            _ => found
        };
        var local = found.ToArray();
        var seen = _only == Only.All && words.Length == 0 ? local.Take(First).ToArray() : local;
        Local.ItemTemplate = (DataTemplate)Resources[settings.ProjectRows ? "ProjectRow" : "ProjectCard"];
        Local.ItemsPanel = settings.ProjectRows ? _asRows : _asCards;
        Local.Margin = settings.ProjectRows ? new(4, 0, 0, 18) : new(4, 0, 0, 0);
        (CardsButton.IsOn, RowsButton.IsOn) = (!settings.ProjectRows, settings.ProjectRows);
        Local.ItemsSource = seen;
        LocalPart.Visibility = _only == Only.Archive ? Visibility.Collapsed : Visibility.Visible;
        LocalCount.Text = $"{local.Length}";
        NoLocal.Text = words.Length > 0 ? "No matching projects." : "Open a KNX project or create a new project.";
        NoLocal.Visibility = local.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        MoreLocal.Content = $"Show all {local.Length} projects";
        MoreLocal.Visibility = seen.Length < local.Length ? Visibility.Visible : Visibility.Collapsed;
        ForgetButton.IsEnabled = projects.Count > 0;
        foreach (ComboBoxItem item in Order.Items) if ((string)item.Tag == settings.ProjectOrder && Order.SelectedItem != item) Order.SelectedItem = item;
        Order.SelectedItem ??= Order.Items[0];

        ArchivePart.Visibility = _only == Only.Local ? Visibility.Collapsed : Visibility.Visible;
        if (archive != null)
        {
            var kept = archive.Select(a => new ArchivedProject(a)).Where(a => a.Matches(words)).ToArray();
            Archived.ItemsSource = kept;
            ArchiveCount.Text = $"{kept.Length}";
            NoArchive.Text = words.Length > 0 ? "No matching projects." : "Nothing is in the archive. The menu of a project card puts a copy there, with a comment if you like.";
            NoArchive.Visibility = kept.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        (LocalTitle.ToolTip, ArchiveTitle.ToolTip) = _only == Only.All ? ("Show all local projects", "Show all archived projects") : ("Show all parts again", "Show all parts again");
    }

    private void Show(Only only) { _only = _only == only ? Only.All : only; Renew(); }
    private void OnlyLocal(object sender, RoutedEventArgs e) => Show(Only.Local);
    private void OnlyArchive(object sender, RoutedEventArgs e) => Show(Only.Archive);

    private void Search(object sender, TextChangedEventArgs e) => Renew();
    private void Refresh(object sender, RoutedEventArgs e) => Renew();

    private void Sort(object sender, SelectionChangedEventArgs e)
    {
        if (!_isReady || Host == null || Order.SelectedItem is not ComboBoxItem { Tag: string order } || order == Preferences.Current.ProjectOrder) return;
        Preferences.Current.ProjectOrder = order;
        Preferences.Current.Save();
        Renew();
    }

    private void AsCards(object sender, RoutedEventArgs e) => SetRows(false);
    private void AsRows(object sender, RoutedEventArgs e) => SetRows(true);
    private void SetRows(bool rows)
    {
        if (Preferences.Current.ProjectRows == rows) return;
        Preferences.Current.ProjectRows = rows;
        Preferences.Current.Save();
        Renew();
    }

    // ------------------------------------------------------------ what the buttons do

    private static T Of<T>(object sender) => (T)((FrameworkElement)sender).DataContext;

    // The right button and the menu key open the menu of a card. It is made when the card comes into sight.
    // The list may have been filled anew by then, and the card has no project any more.
    private void CardLoaded(object sender, RoutedEventArgs e) { if (sender is FrameworkElement { DataContext: ProjectView.RecentProject p } card) card.ContextMenu = Host?.CardMenu(p); }
    private void ShowCardMenu(object sender, RoutedEventArgs e)
    {
        if (Host?.CardMenu(Of<ProjectView.RecentProject>(sender)) is not { } menu) return;
        (menu.PlacementTarget, menu.Placement) = ((UIElement)sender, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        menu.IsOpen = true;
    }

    private void Open(object sender, RoutedEventArgs e) => Host?.OpenRecent(Of<ProjectView.RecentProject>(sender), false);
    private void EditTags(object sender, RoutedEventArgs e) => Host?.AskForTags(Of<ProjectView.RecentProject>(sender));
    private void ShowDetails(object sender, RoutedEventArgs e) => Host?.ShowDetails(Of<ProjectView.RecentProject>(sender).Path);
    private void Export(object sender, RoutedEventArgs e) => Host?.ExportProject(Of<ProjectView.RecentProject>(sender));
    private void ShowArchived(object sender, RoutedEventArgs e) => Host?.ShowDetails(Of<ArchivedProject>(sender).Source);
    private void RestoreArchived(object sender, RoutedEventArgs e) { var a = Of<ArchivedProject>(sender).Entry; Host?.Restore(a, a.Newest); }
    private void GoToOpen(object sender, RoutedEventArgs e) => Host?.GoToOpen(Of<ProjectView.OpenCard>(sender).Tab);

    private void New(object sender, RoutedEventArgs e) => Host?.NewProject(sender, e);
    private void OpenFile(object sender, RoutedEventArgs e) => Host?.OpenProject(sender, e);
    private void OpenCopy(object sender, RoutedEventArgs e) => Host?.OpenProjectCopy(sender, e);
    private void Forget(object sender, RoutedEventArgs e) => Host?.ClearRecent();
    private void GoToCatalog(object sender, RoutedEventArgs e) => Host?.ShowCatalog(sender, e);
    private void GoToBus(object sender, RoutedEventArgs e) => Host?.ShowBus(sender, e);
    private void GoToSettings(object sender, RoutedEventArgs e) => Host?.ShowSettings();
    private void Return(object sender, RoutedEventArgs e) => Host?.SetOverview(false);
}
