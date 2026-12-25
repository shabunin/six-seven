using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>A part of the catalog in the tree beside the products: a manufacturer, one of its sections, or products that were used.</summary>
public sealed class CatalogPart(string key, string name, System.Windows.Media.ImageSource icon) : Observable
{
    private bool _isExpanded, _isSelected;
    /// <summary>The way to it from the top, by which it is found again when the tree is made anew.</summary>
    public string Key { get; } = key;
    public string Name { get; } = name;
    public System.Windows.Media.ImageSource Icon { get; } = icon;
    public List<CatalogEntry> Products { get; } = [];
    public List<CatalogPart> Parts { get; } = [];
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    internal IEnumerable<CatalogPart> All => Parts.SelectMany(p => p.All).Prepend(this);
}

/// <summary>The products that can be added to a project: those that are in it already, and those of the product databases of the user.</summary>
public sealed partial class CatalogView : UserControl
{
    private const string All = "all", Own = "own", Before = "before", Kept = "templates", Makers = "makers";
    private ProductLibrary _library = null!;
    private bool _isRead;
    private IReadOnlyList<CatalogEntry> _own = [];
    private int _left;

    public CatalogView() => InitializeComponent();

    internal ProductLibrary Library
    {
        get => _library;
        set
        {
            _library = value;
            _library.Changed += LibraryChanged;
            Fill();
        }
    }

    /// <summary>The devices that the user keeps with their parameters. They are read when someone looks into the catalog.</summary>
    internal TemplateLibrary? Templates
    {
        get => _templates;
        set
        {
            _templates = value;
            if (value != null) value.Changed += TemplatesChanged;
        }
    }

    private void LibraryChanged(int left) => Dispatcher.BeginInvoke(() => { _left = left; Fill(); });
    private void TemplatesChanged() { _kept = _templates!.All; Fill(); }

    /// <summary>Nobody looks at it any more. The library and the templates stay with the window.</summary>
    internal void Close()
    {
        _library.Changed -= LibraryChanged;
        if (_templates != null) _templates.Changed -= TemplatesChanged;
    }

    /// <summary>Shows a part of the catalog, by its key, and looks for something in it.</summary>
    internal void Find(string text, string? part)
    {
        _wanted = part;
        Fill();
        Search.Text = text;
    }
    /// <summary>The part to show as soon as it is there: those of the project come later than the view.</summary>
    private string? _wanted;

    /// <summary>Shows one product among all others.</summary>
    internal void Show(CatalogEntry product)
    {
        (_product, _wanted) = (product.Id, DeviceTemplate.Is(product) ? Kept : All);
        Search.Text = "";
        Fill();
    }
    /// <summary>The product to choose as soon as it is there.</summary>
    private string? _product;
    private TemplateLibrary? _templates;
    private IReadOnlyList<DeviceTemplate>? _kept;
    private DeviceTemplate? ChosenTemplate => Products.SelectedItem is CatalogEntry e && DeviceTemplate.Is(e) ? _kept?.FirstOrDefault(t => t.Entry == e) : null;

    private void AskTemplate(object sender, ContextMenuEventArgs e)
    {
        if (ChosenTemplate == null) { e.Handled = true; return; }
        AddItem.IsEnabled = AddButton.IsEnabled;
    }

    private void RenameTemplate(object sender, RoutedEventArgs e) { if (ChosenTemplate is { } t) new FormWindow(Window.GetWindow(this), Forms.Rename(t, _templates!)).ShowDialog(); }

    private void DeleteTemplate(object sender, RoutedEventArgs e)
    {
        if (ChosenTemplate is not { } t || MessageBox.Show(Window.GetWindow(this)!, $"Delete the template “{t.Name}”? The devices in projects that were made from it stay as they are.", "Device Templates", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try { _templates!.Delete(t); }
        catch (Exception x) when (x is System.IO.IOException or UnauthorizedAccessException) { Found.Text = x.Message; }
    }

    /// <summary>A product is wanted so many times.</summary>
    internal event Action<CatalogEntry, int>? Wanted;

    /// <summary>Tells what is in the project, and where new devices go.</summary>
    internal void Set(IReadOnlyList<CatalogEntry> own, string? target)
    {
        // The first time that someone looks: there may be new files, or the program was closed before all were read.
        if (!_isRead && _library.Places.Count > 0) _ = _library.Refresh();
        _isRead = true;
        // Another tab may have added some.
        if (_templates?.All is { } kept && (_kept == null || !kept.SequenceEqual(_kept))) { _kept = kept; Fill(); }
        AddButton.Content = target == null ? "_Add" : $"_Add to {target.Replace("_", "__")}";
        _hasProject = target != null;
        if (!_own.SequenceEqual(own, ById.Instance)) { _own = own; Fill(); } else Chosen(this, null);
    }
    private bool _hasProject;

    private sealed class ById : IEqualityComparer<CatalogEntry>
    {
        public static readonly ById Instance = new();
        public bool Equals(CatalogEntry? a, CatalogEntry? b) => a?.Id == b?.Id;
        public int GetHashCode(CatalogEntry e) => e.Id.GetHashCode(StringComparison.Ordinal);
    }

    private void Fill()
    {
        // The product may be in the project only, when its file is not in the library.
        _all = [.. _own.Concat(_library.Entries).DistinctBy(e => e.Id).OrderBy(e => e.Manufacturer, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];
        var (open, was) = (_parts.SelectMany(p => p.All).Where(p => p.IsExpanded).Select(p => p.Key).ToHashSet(), Part?.Key ?? All);
        var known = _all.ToDictionary(e => e.Id);
        var (all, own, before, makers) = (new CatalogPart(All, "All Products", Icons.Catalog), new CatalogPart(Own, "In this Project", Icons.Project),
            new CatalogPart(Before, "Used Before", Icons.History), new CatalogPart(Makers, "Manufacturers", Icons.Folder) { IsExpanded = true });
        all.Products.AddRange(_all);
        own.Products.AddRange(_own);
        before.Products.AddRange(_library.Used.Select(known.GetValueOrDefault).OfType<CatalogEntry>());
        makers.Products.AddRange(_all);
        var kept = new CatalogPart(Kept, "Device Templates", Icons.Device);
        kept.Products.AddRange((_kept ?? []).Select(t => t.Entry));
        var made = new Dictionary<string, CatalogPart>();
        foreach (var e in _all)
        {
            var (above, key) = (makers, e.ManufacturerId);
            foreach (var name in e.Sections.Prepend(e.Manufacturer))
            {
                if (above != makers) key += "\n" + name;
                if (!made.TryGetValue(key, out var part)) above.Parts.Add(made[key] = part = new(key, name, above == makers ? Icons.Catalog : Icons.Folder));
                part.Products.Add(e);
                above = part;
            }
        }
        foreach (var part in made.Values.Append(makers)) part.IsExpanded = part == makers && open.Count == 0 || open.Contains(part.Key);
        _parts = [.. new[] { all, own, before, kept, makers }.Where(p => p != before && p != kept || p.Products.Count > 0)];
        _isFilling = true;
        var every = _parts.SelectMany(p => p.All).ToList();
        var chosen = every.Find(p => p.Key == _wanted) ?? every.Find(p => p.Key == was) ?? all;
        if (chosen.Key == _wanted) _wanted = null;
        chosen.IsSelected = true;
        Parts.ItemsSource = _parts;
        _isFilling = false;
        Find();
    }
    private IReadOnlyList<CatalogEntry> _all = [];
    private IReadOnlyList<CatalogPart> _parts = [];
    private bool _isFilling;
    /// <summary>What is chosen in the tree.</summary>
    internal CatalogPart? Part => _parts.SelectMany(p => p.All).FirstOrDefault(p => p.IsSelected);

    private void Find()
    {
        var words = Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var from = Part?.Products ?? _all;
        var was = _product ?? (Products.SelectedItem as CatalogEntry)?.Id;
        var found = from.Where(e => e.Matches(words)).ToList();
        Products.ItemsSource = found;
        Products.SelectedItem = found.Find(e => e.Id == was) ?? (words.Length > 0 ? found.FirstOrDefault() : null);
        if (_product == null || (Products.SelectedItem as CatalogEntry)?.Id != _product) return;
        _product = null;
        Products.ScrollIntoView(Products.SelectedItem!);
        Chosen(this, null);
    }

    private void Filter(object sender, TextChangedEventArgs e) { if (_library != null) Find(); }
    private void PartChosen(object sender, RoutedPropertyChangedEventArgs<object> e) { if (_library == null || _isFilling) return; _wanted = null; Find(); }

    private void Chosen(object sender, SelectionChangedEventArgs? e)
    {
        var chosen = Products.SelectedItem as CatalogEntry;
        AddButton.IsEnabled = chosen != null && _hasProject;
        Found.Text = _left > 0 ? $"{_left} files are still to be read"
            : chosen != null && DeviceTemplate.Is(chosen) ? (chosen.Description.Length > 0 ? $"{chosen.Product} – {chosen.Description}" : chosen.Product)
            : chosen != null ? string.Join(" › ", chosen.Sections) is { Length: > 0 } way ? way : chosen.Product
            : _all.Count == 0 ? "No products yet: add .knxprod files, or a folder with them, with Sources" : $"{Products.Items.Count} of {_all.Count} products";
        Found.ToolTip = chosen?.Description is { Length: > 0 } d ? d : null;
    }

    private void Add(object sender, RoutedEventArgs e)
    {
        if (Products.SelectedItem is not CatalogEntry p) return;
        Wanted?.Invoke(p, Amount);
        Used(p);
    }

    /// <summary>How many devices the user wants at once.</summary>
    internal int Amount => int.TryParse(Count.Text, out var n) && n is > 0 and <= 255 ? n : 1;

    /// <summary>A product was added to a project, so it is among those that were used.</summary>
    internal void Used(CatalogEntry product)
    {
        if (!DeviceTemplate.Is(product)) _library.NoteUse(product.Id);
        Fill();
    }

    private void AddByMouse(object sender, MouseButtonEventArgs e) { if (AddButton.IsEnabled && (e.OriginalSource as FrameworkElement)?.DataContext is CatalogEntry) Add(sender, e); }

    private void ShowSources(object sender, RoutedEventArgs e)
    {
        var menu = SourcesButton.ContextMenu;
        (menu.PlacementTarget, menu.Placement, menu.IsOpen) = (SourcesButton, System.Windows.Controls.Primitives.PlacementMode.Bottom, true);
    }

    private void AddFiles(object sender, RoutedEventArgs e)
    {
        var ask = new OpenFileDialog { Filter = "Product databases and projects (*.knxprod, *.knxproj)|*.knxprod;*.knxproj", Multiselect = true };
        if (ask.ShowDialog(Window.GetWindow(this)) == true) _ = _library.Add(ask.FileNames);
    }

    private void AddFolder(object sender, RoutedEventArgs e)
    {
        var ask = new OpenFolderDialog { Title = "Choose a folder with product databases" };
        if (ask.ShowDialog(Window.GetWindow(this)) == true) _ = _library.Add([ask.FolderName]);
    }

    private void ReadAgain(object sender, RoutedEventArgs e) => _ = _library.Refresh();
    private void Forget(object sender, RoutedEventArgs e) => _ = _library.Forget();
}
